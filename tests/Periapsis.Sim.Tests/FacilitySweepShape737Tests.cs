// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Collision;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 737: the facility sweep decides a part's contact by the part's own box surface, not by its bounding sphere (which reached up to 0.7 m beyond the stock
/// plane's hull). The stock plane taxis under the level-2 research walkway bridge (underside 3.76 m over the ground, plane hull 3.2 m); a wall that cuts the
/// plane's hull still stops it.
/// </summary>
public class FacilitySweepShape737Tests
{
    private readonly ITestOutputHelper _out;

    public FacilitySweepShape737Tests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Sample_spheres_cover_the_box_surface_and_stay_inside_it()
    {
        var (points, radius) = PartSweepSamples.Build(new Vec3(1, 2, 3), Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, new Vec3(0.625, 4.0, 0.625));
        Assert.InRange(radius, 0.1, 0.3);
        Assert.InRange(points.Length, 8, 200);
        foreach (var p in points)
        {
            Assert.True(System.Math.Abs(p.X - 1) <= 0.625 - radius + 1e-9);
            Assert.True(System.Math.Abs(p.Y - 2) <= 4.0 - radius + 1e-9);
            Assert.True(System.Math.Abs(p.Z - 3) <= 0.625 - radius + 1e-9);
        }
        // The extremes along the long axis are covered by a sample whose sphere reaches the box's end.
        Assert.Contains(points, p => System.Math.Abs(p.Y - 2 - (4.0 - radius)) < 1e-9);
        Assert.Contains(points, p => System.Math.Abs(p.Y - 2 + (4.0 - radius)) < 1e-9);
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

    private static Vec3 Body(SpaceCentreSiteFrame frame, double x, double y, double z)
    {
        var p = frame.LocalToBodyFixed(((float)x, (float)y, (float)z));
        return new Vec3(p.X, p.Y, p.Z);
    }

    private static void Land(DemoFreePlaySession session, SpaceCentreSiteFrame frame, double x, double z)
    {
        var at = Body(frame, x, 24.9, z);
        var (latitude, longitude, _) = BodyFixedFrame.ToSpherical(at);
        Assert.True(session.DebugLandOnSurface(session.PadBodyId, latitude * 180.0 / System.Math.PI, longitude * 180.0 / System.Math.PI, out var message), message);
    }

    /// <summary>Puts the plane down at points 0.25 m apart along z at site-local x, one probe step each, and returns the sweep hits (z, shape) it saw.</summary>
    private static List<(double Z, string Hit)> Taxi(DemoFreePlaySession session, SpaceCentreSiteFrame frame, double x, double z0, double z1)
    {
        var hits = new List<(double, string)>();
        Land(session, frame, x, z0);
        session.Step(0.02);
        session.FacilityProbe!.Reset();
        for (var z = z0; z >= z1; z -= 0.25)
        {
            Land(session, frame, x, z);
            for (var i = 0; i < 3; i++)
            {
                session.Step(0.02);
                if (session.FacilityProbe!.LastSweepHit is { } hit)
                    hits.Add((z, hit));
            }
        }
        return hits;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_plane_taxis_under_the_level_two_walkway_bridge()
    {
        var plane = CreateStockPlane();
        if (plane is null || BuildLevelTwoWorld(plane) is not { } built)
            return;
        var (world, frame) = built;
        plane.AttachFacilityCollision(world);
        // The bridge footprint is x -474..-455, z -200..-169 (site-local), underside 3.76 m over the ground.
        var hits = Taxi(plane, frame, -464, -160, -210);
        _out.WriteLine($"narrow phase: {hits.Count} sweep hits{(hits.Count > 0 ? $", first {hits[0].Hit} at z {hits[0].Z}" : "")}");
        // Only the bridge matters here: an island plant's collider near the start of the line may be touched.
        Assert.DoesNotContain(hits, h => h.Hit.Contains("bridg", StringComparison.OrdinalIgnoreCase));

        // The same walk with the bounding spheres alone (the behaviour before plan 737): reported for the record.
        Land(plane, frame, -464, -160);
        plane.Step(0.02);
        plane.FacilityProbe!.NarrowPhase = false;
        var spheres = Taxi(plane, frame, -464, -160, -210);
        plane.FacilityProbe.NarrowPhase = true;
        _out.WriteLine($"bounding spheres alone: {spheres.Count} sweep hits, {spheres.Count(h => h.Hit.Contains("bridg", StringComparison.OrdinalIgnoreCase))} on the bridge{(spheres.Count > 0 ? $", first {spheres[0].Hit} at z {spheres[0].Z}" : "")}");
        foreach (var g in hits.GroupBy(h => h.Hit.Split(' ')[0]))
            _out.WriteLine($"narrow phase shape {g.Key}: z {g.Min(h => h.Z):F2}..{g.Max(h => h.Z):F2}, parts {string.Join(",", g.Select(h => h.Hit.Split('(')[1].Split('_')[0]).Distinct())}");

        // The plane's hull: top above the ground it rests on.
        Land(plane, frame, -455, -240);
        for (var i = 0; i < 150; i++)
            plane.Step(0.02);
        Assert.True(plane.TryPrimaryPhys(out var phys, out var body));
        var theta = body.RotationAngleAt(plane.UniversalTime);
        var position = BodyFixedFrame.FromInertial(phys.Position, theta);
        var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * plane.EffectiveAttitude).Normalized;
        var heights = plane.HullPointsVesselFrame.Select(p => Vec3.Dot(attitude.Rotate(p), position.Normalized)).ToList();
        var comY = frame.BodyFixedToLocal(new GVec(position.X, position.Y, position.Z)).Y;
        _out.WriteLine($"hull: lowest {heights.Min():F3} m, highest {heights.Max():F3} m about the COM (COM at site y {comY:F3}); top at site y {comY + heights.Max():F3} against the bridge underside 28.6 and 3.76 m over the ground");
        var perPart = new List<(string Id, double Top, double Bottom)>();
        foreach (var part in plane.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!)
        {
            if (!plane.TryGetFacilitySweepSamples(part.PartInstanceId, out var samples, out var r))
                continue;
            var hs = samples.Select(s => Vec3.Dot(attitude.Rotate(Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(s)), position.Normalized)).ToList();
            perPart.Add((part.PartInstanceId, hs.Max() + r, hs.Min() - r));
        }
        _out.WriteLine("highest parts (sample spheres' top, m over the COM): " + string.Join("; ", perPart.OrderByDescending(p => p.Top).Take(6).Select(p => $"{p.Id.Split('_')[0]} {p.Top:F2}")));
        Assert.True(comY + heights.Max() < 28.6, "the hull's top is under the bridge");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_wall_across_the_road_still_stops_the_stock_plane()
    {
        var plane = CreateStockPlane();
        if (plane is null || BuildLevelTwoWorld(plane) is not { } built)
            return;
        var frame = built.Frame;
        // Open ground to the south of the buildings: rest first for the plane's own centre-of-mass height, then a wall across the road in a world of its own.
        var far = new FacilityCollisionWorld();
        far.AddBox("far", false, 5, "ResearchAndDevelopment", Body(frame, -455, 24, -900), Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, new Vec3(1, 1, 1));
        plane.AttachFacilityCollision(far);
        Land(plane, frame, -455, -240);
        for (var i = 0; i < 150; i++)
            plane.Step(0.02);
        Assert.True(plane.TryPrimaryPhys(out var phys, out var body));
        var comY = frame.BodyFixedToLocal(new GVec(BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(plane.UniversalTime)).X,
            BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(plane.UniversalTime)).Y, BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(plane.UniversalTime)).Z)).Y;
        var wallY = comY + 1.5; // the wall's centre: it spans 1.5 m under to 4.5 m over the centre of mass, so no hull point is over its top
        var centre = Body(frame, -455, wallY, -240);
        var u = (Body(frame, -454, wallY, -240) - centre).Normalized;
        var v = (Body(frame, -455, wallY + 1, -240) - centre).Normalized;
        var w = Vec3.Cross(u, v).Normalized; // right-handed, so the faces point outward
        // A hit crashes or pushes the plane, so each variant is a fresh plane.
        List<(double Z, string Hit)> Run(bool narrow)
        {
            var p = CreateStockPlane()!;
            var world = new FacilityCollisionWorld();
            world.AddBox("wall", false, 5, "ResearchAndDevelopment", centre, u, v, w, new Vec3(6, 3, 0.1));
            p.AttachFacilityCollision(world);
            p.FacilityProbe!.NarrowPhase = narrow;
            return Taxi(p, frame, -455, -215, -265);
        }
        var coarse = Run(false);
        var hits = Run(true);
        _out.WriteLine($"wall across the road: spheres only {coarse.Count} hits, narrow phase {hits.Count}{(hits.Count > 0 ? $", first {hits[0].Hit} at z {hits[0].Z}" : "")}");
        Assert.NotEmpty(hits);
    }
}
