// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Collision;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 734: a craft under a thin overhead structure (the research building's walkway bridge) is not held up by it. A hull point's surface ray starts
/// <see cref="FacilityContactProbe.ContactRayLiftMetres"/> above the point so a point that has sunk into a roof still finds it; the walkway's top chord, within that lift above
/// a tall craft, was taken for such a roof: the craft stood on a ground plane above its own hull and was lifted into the truss. The expected numbers are the geometry's.
/// </summary>
public class OverheadWalkway734Tests
{
    private readonly ITestOutputHelper _out;

    public OverheadWalkway734Tests(ITestOutputHelper output) => _out = output;

    private static (DemoFreePlaySession Session, Vec3 Position, Vec3 Up, Quat Attitude) Setup()
    {
        var session = RoofWheels115Tests.CreateCapsule(0.9);
        session.Step(0.02); // the hull points are built by the first step
        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var theta = body.RotationAngleAt(session.UniversalTime);
        var position = BodyFixedFrame.FromInertial(phys.Position, theta);
        var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * session.EffectiveAttitude).Normalized;
        return (session, position, position.Normalized, attitude);
    }

    private static (Vec3 U, Vec3 V) Perpendiculars(Vec3 up)
    {
        var seed = System.Math.Abs(up.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY;
        var u = Vec3.Cross(up, seed).Normalized;
        return (u, Vec3.Cross(up, u));
    }

    [Fact]
    public void A_thin_deck_above_the_craft_is_not_ground_under_its_hull_points()
    {
        var (session, pos, up, attitude) = Setup();
        var (u, v) = Perpendiculars(up);
        var highest = session.HullPointsVesselFrame.Max(p => Vec3.Dot(attitude.Rotate(p), up));
        // A deck 0.2 m thick whose underside is 0.3 m over the highest hull point: its top is 0.5 m over it, inside the ray's 1 m lift.
        var underside = pos.Magnitude + highest + 0.3;
        var world = new FacilityCollisionWorld();
        world.AddBox("walkway", false, 5, "ResearchAndDevelopment", up * (underside + 0.1), u, v, up, new Vec3(200, 200, 0.1));
        var probe = new FacilityContactProbe(world);

        var result = probe.Measure(session, 1.0 / 60.0);

        Assert.NotNull(result.HullHits);
        Assert.All(result.HullHits!, hit => Assert.Null(hit));
        Assert.DoesNotContain("ResearchAndDevelopment", result.TouchedFacilities);
    }

    [Fact]
    public void A_roof_a_hull_point_has_sunk_into_is_still_its_ground()
    {
        var (session, pos, up, attitude) = Setup();
        var (u, v) = Perpendiculars(up);
        var points = session.HullPointsVesselFrame;
        var lowestIndex = 0;
        for (var i = 1; i < points.Count; i++)
        {
            if (Vec3.Dot(attitude.Rotate(points[i]), up) < Vec3.Dot(attitude.Rotate(points[lowestIndex]), up))
                lowestIndex = i;
        }
        var lowest = Vec3.Dot(attitude.Rotate(points[lowestIndex]), up);
        // A solid roof 1 m thick whose top is 0.3 m over the lowest hull point: the point is 0.3 m inside it, nothing faces down between the point and the top.
        var topRadius = pos.Magnitude + lowest + 0.3;
        var world = new FacilityCollisionWorld();
        world.AddBox("roof", false, 4, "Hall", up * (topRadius - 0.5), u, v, up, new Vec3(200, 200, 0.5));
        var probe = new FacilityContactProbe(world);

        var result = probe.Measure(session, 1.0 / 60.0);

        Assert.NotNull(result.HullHits);
        var hit = result.HullHits![lowestIndex];
        Assert.NotNull(hit);
        Assert.True(hit!.Value.IsRoof);
        Assert.True(System.Math.Abs(hit.Value.PointBodyFixed.Magnitude - topRadius) < 0.01, $"the roof hit is at {hit.Value.PointBodyFixed.Magnitude}, its top at {topRadius}");
    }

    [Fact]
    public void A_roof_the_craft_stands_on_is_found_with_no_overhang_check_needed()
    {
        // The hull point resting on the roof (a surface within the lift but no higher than the point itself) is the ordinary case: unchanged.
        var (session, pos, up, attitude) = Setup();
        var (u, v) = Perpendiculars(up);
        var lowest = session.HullPointsVesselFrame.Min(p => Vec3.Dot(attitude.Rotate(p), up));
        var topRadius = pos.Magnitude + lowest - 0.3;
        var world = new FacilityCollisionWorld();
        world.AddBox("roof", false, 4, "Hall", up * (topRadius - 0.5), u, v, up, new Vec3(200, 200, 0.5));
        var probe = new FacilityContactProbe(world);

        var result = probe.Measure(session, 1.0 / 60.0);

        var hits = result.HullHits!.Where(h => h is not null).ToList();
        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.True(h!.Value.IsRoof));
    }

    /// <summary>The level-2 research building's world (its walkway bridge's underside is 3.76 m over the ground).</summary>
    private static (FacilityCollisionWorld World, SpaceCentreSiteFrame Frame)? BuildLevelTwoWorld(DemoFreePlaySession session)
    {
        if (KspCorpus.InstallRoot == null)
            return null;
        var source = FacilitySiteSource.Open(KspCorpus.InstallRoot);
        if (source == null)
            return null;
        var stockPad = session.PadBodyFixedPosition;
        var frame = SpaceCentreSiteFrame.Create(new GVec(stockPad.X, stockPad.Y, stockPad.Z), (447.36, 29.70, 0.0));
        var world = new FacilityCollisionWorld();
        var builder = new FacilityCollisionWorldBuilder(world, frame);
        var index = 0;
        foreach (var node in FacilitySelection.PadFirstOrder(source.Catalogue.Nodes))
        {
            var prefab = node.Tiers is not null ? FacilitySelection.ChosenTierRef(node, 2) : node.PlacedConnectorRef;
            if (prefab is not { } p)
                continue;
            var result = source.Extract(p);
            if (result.RootNode is not null)
                builder.AddRosterNode(node, index++, result.RootNode);
        }
        return (world, frame);
    }

    private static DemoFreePlaySession? CreateStockPlane()
    {
        var root = KspCorpus.InstallRoot;
        var craft = root is null ? null : System.IO.Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft");
        if (craft is null || !System.IO.File.Exists(craft))
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root!, Data = Periapsis.Sim.Tests.SharedElevation.Data(root!),
            ElevationCatalog = Plane355.SharedElevation.Value,
            CraftPath = craft,
            RequestRunway = false,
            SpawnOnPad = true,
            AltitudeMetres = 100_000,
        });
        for (var i = 0; i < 20; i++)
            result.Session.Step(1.0 / 60);
        return result.Session;
    }

    /// <summary>Rests the stock plane on the ground at a site-local point and returns its centre of mass height (site-local y) and the hull ray roof hits it saw.</summary>
    private static (double Y, int RoofHits) RestAt(double x, double z, SpaceCentreSiteFrame frame, FacilityCollisionWorld world, DemoFreePlaySession? reuse = null)
    {
        var session = reuse ?? CreateStockPlane()!;
        session.AttachFacilityCollision(world);
        var at = frame.LocalToBodyFixed(((float)x, 24.9f, (float)z));
        var (latitude, longitude, _) = BodyFixedFrame.ToSpherical(new Vec3(at.X, at.Y, at.Z));
        Assert.True(session.DebugLandOnSurface(session.PadBodyId, latitude * 180.0 / System.Math.PI, longitude * 180.0 / System.Math.PI, out var message), message);
        var roofHits = 0;
        var y = double.NaN;
        for (var i = 0; i < 150; i++)
        {
            session.Step(0.02);
            roofHits = System.Math.Max(roofHits, session.HullRoofHitCount);
        }
        session.TryPrimaryPhys(out var phys, out var body);
        var fixedPosition = BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(session.UniversalTime));
        y = frame.BodyFixedToLocal(new GVec(fixedPosition.X, fixedPosition.Y, fixedPosition.Z)).Y;
        return (y, roofHits);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_plane_rests_at_the_same_height_under_the_level_two_walkway_bridge_as_in_the_open()
    {
        var plane = CreateStockPlane();
        if (plane is null || BuildLevelTwoWorld(plane) is not { } built)
            return;
        var (world, frame) = built;
        // The open ground south of the building (control), then points under the bridge (its footprint in site-local metres: x -474..-455, z -200..-169, underside 3.76 m over the ground).
        var control = RestAt(-455, -240, frame, world, plane);
        _out.WriteLine($"open ground: COM {control.Y:F3} m, hull roof hits {control.RoofHits}");
        foreach (var (x, z) in new[] { (-467.0, -178.0), (-463.0, -184.0), (-460.0, -188.0), (-470.0, -172.0) })
        {
            var under = RestAt(x, z, frame, world);
            _out.WriteLine($"under the bridge ({x}, {z}): COM {under.Y:F3} m, hull roof hits {under.RoofHits}");
            Assert.True(System.Math.Abs(under.Y - control.Y) < 0.1, $"under the bridge at ({x}, {z}) the plane rests {under.Y - control.Y:F2} m off its open-ground height");
            Assert.Equal(0, under.RoofHits);
        }
    }
}
