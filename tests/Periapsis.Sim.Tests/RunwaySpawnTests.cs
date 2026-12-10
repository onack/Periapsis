// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// A craft launched from the spaceplane hangar starts on the runway, lying level along the strip
/// — not stood on its tail on the launch pad. These pin the three things that differ from a pad
/// spawn: where it is, which way it points, and that the pad's raised deck does not claim it.
/// </summary>
public class RunwaySpawnTests
{
    private const string BodiesText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
        }
        """;

    private static DemoFreePlaySession CreateSession(
        Vec3? surfaceSpawnBodyFixed = null,
        Vec3? surfaceSpawnNose = null)
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        var dir = Path.Combine(TestTemp.Root, "periapsis-runway-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "test-craft.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);

        return DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: BodiesText,
            spawnOnPad: true,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            surfaceSpawnBodyFixed: surfaceSpawnBodyFixed,
            surfaceSpawnNoseBodyFixed: surfaceSpawnNose);
    }

    /// <summary>A point on the surface well clear of the pad, with a heading along the strip.</summary>
    private static (Vec3 Position, Vec3 Nose) RunwayFixture(DemoFreePlaySession padSession)
    {
        var pad = padSession.PadBodyFixedPosition;
        var radialOut = pad.Normalized;

        // Any direction perpendicular to radial-out is a level heading; pick one deterministically
        // and step a kilometre along it, staying at the pad's radius.
        var east = Vec3.Cross(Vec3.UnitY, radialOut);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.Cross(Vec3.UnitZ, radialOut).Normalized;
        var displaced = pad + east * 1000.0;
        return (displaced.Normalized * pad.Magnitude, east);
    }

    [Fact]
    public void PadSpawn_standsTheCraftOnItsTail_and_still_reports_resting_on_the_pad()
    {
        // Control: the existing behaviour this must not disturb. Nose (body +Z) radial-out.
        var session = CreateSession();
        var phys = session.PrimaryPhysics;
        Assert.NotNull(phys);

        var nose = session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized;
        var radialOut = phys!.Value.Position.Normalized;
        Assert.True(Vec3.Dot(nose, radialOut) > 0.999,
            $"pad spawn should point the nose radially out, got dot={Vec3.Dot(nose, radialOut):F4}");
        Assert.True(session.IsRestingOnPad,
            "the ordinary pad spawn must keep its deck behaviour");
    }

    [Fact]
    public void RunwaySpawn_laysTheCraftLevelAlongTheStrip_at_the_requested_point_and_is_not_held_by_the_pad_deck()
    {
        var pad = CreateSession();
        var (position, nose) = RunwayFixture(pad);

        var session = CreateSession(position, nose);
        var phys = session.PrimaryPhysics;
        Assert.NotNull(phys);

        var radialOut = phys!.Value.Position.Normalized;

        // Plan 088 CORRECTION: this test used to assert body +Z (assembly +Y) along the strip and body +Y
        // radial. That encoded the bug: assembly +Y is the craft's up in both buildings (a rocket's nose,
        // a plane's roof), so it stood a plane on its tail and laid a rocket on its side. The craft's own up
        // (body +Z, this toy craft has no wheels to say otherwise) is now radial-out, and its rolling
        // direction (body -Y, the plane's nose) runs along the strip.
        var upWorld = session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized;
        Assert.True(Vec3.Dot(upWorld, radialOut) > 0.999,
            $"runway spawn should stand the craft on its own up, got dot={Vec3.Dot(upWorld, radialOut):F4}");

        // Level and pointing along the strip we asked for: the craft's forward (body -Y).
        var forwardWorld = session.EffectiveAttitude.Rotate(-Vec3.UnitY).Normalized;
        Assert.True(System.Math.Abs(Vec3.Dot(forwardWorld, radialOut)) < 1e-6,
            $"runway spawn should be level, got radial component {Vec3.Dot(forwardWorld, radialOut):E3}");
        Assert.True(Vec3.Dot(forwardWorld, nose.Normalized) > 0.999,
            $"runway spawn should face along the strip, got dot={Vec3.Dot(forwardWorld, nose.Normalized):F4}");

        // Spawned where asked (a kilometre from the pad), not dragged back to it.
        var distanceFromPad = (BodyFixedOf(session, phys!.Value) - session.PadBodyFixedPosition).Magnitude;
        Assert.True(distanceFromPad > 900,
            $"runway spawn should sit clear of the pad, got {distanceFromPad:F1} m");

        // The pad deck is a raised 10 m-footprint slab at the pad. A craft on the runway is held
        // by the terrain, which is also the path wheels need — IsRestingOnPad must not claim it.
        Assert.False(session.IsRestingOnPad,
            "a runway spawn must not report resting on the pad deck");
    }

    [Fact]
    public void RunwayConstants_matchTheStripMeasuredInTheBuiltSite()
    {
        // Measured by reading the built space centre in the editor, then rotated with the site's
        // plan 059 heading correction (see DemoFreePlaySession.StockRunwayLatitudeDegrees).
        // Two things this pins:
        //
        //  1. The strip runs east-west (the two ends share a latitude), End09 at the west end —
        //     docs/17 §7.1's reading. CORRECTION: this test used to pin north-south, measured on a
        //     site that an arbitrary mesh tangent had turned 90°.
        //  2. Its length. 2427.8 m in docs/17's own table, independent of how it was located.
        var body = new Periapsis.Sim.Bodies.BodyRecord
        {
            Id = 2, Name = "Kerbin", Mu = 3.5316e12, EquatorialRadius = 600000,
        };

        var threshold = DemoFreePlaySession.ResolveRunwayBodyFixedPosition(body);
        var nose = DemoFreePlaySession.ResolveRunwayNoseBodyFixed(threshold);

        Assert.True(System.Math.Abs(
            DemoFreePlaySession.StockRunwayLatitudeDegrees
            - DemoFreePlaySession.StockRunwayFarEndLatitudeDegrees) < 1e-3,
            "the two ends share a latitude (within 0.001°, ~110 m)");
        Assert.True(DemoFreePlaySession.StockRunwayLongitudeDegrees < DemoFreePlaySession.StockRunwayFarEndLongitudeDegrees,
            "End09 (the threshold) is the west end");

        var lonSpanDegrees = System.Math.Abs(
            DemoFreePlaySession.StockRunwayFarEndLongitudeDegrees
            - DemoFreePlaySession.StockRunwayLongitudeDegrees);
        var lengthMetres = lonSpanDegrees * System.Math.PI / 180.0 * 600000.0
            * System.Math.Cos(DemoFreePlaySession.StockRunwayLatitudeDegrees * System.Math.PI / 180.0);
        Assert.True(lengthMetres > 2400 && lengthMetres < 2460,
            $"strip should be ~2427.8 m end to end (docs/17 §7.1); got {lengthMetres:F1} m");

        // The nose lies along the strip and is level.
        Assert.Equal(0, Vec3.Dot(nose, threshold.Normalized), precision: 6);
        Assert.Equal(1, nose.Magnitude, precision: 6);

        // The space centre is anchored to the pad, so the runway's height must follow the pad's
        // radius exactly. Deriving it from ground elevation put the craft ~20 m under the strip.
        var radiusBody = new Periapsis.Sim.Bodies.BodyRecord
        {
            Id = 2, Name = "Kerbin", Mu = 3.5316e12, EquatorialRadius = 600000,
        };
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(radiusBody);
        var runway = DemoFreePlaySession.ResolveRunwayBodyFixedPosition(radiusBody);
        var dropBelowPad = pad.Magnitude - runway.Magnitude;
        var expectedDrop = DemoFreePlaySession.StockRunwayDropBelowPadMetres
                           - DemoFreePlaySession.RunwaySpawnClearanceMetres;
        Assert.Equal(expectedDrop, dropBelowPad, precision: 6);
    }


    private static Vec3 BodyFixedOf(DemoFreePlaySession session, Periapsis.Sim.Physics.PhysicsState phys)
    {
        var body = session.World.Bodies.First(b => b.Id == phys.DominantBodyId);
        return Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(
            phys.Position, body.RotationAngleAt(session.UniversalTime));
    }
}
