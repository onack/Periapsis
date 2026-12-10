// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 115: wheels and legs ride building roofs. A roof is reported to the session as a plane
/// (<see cref="DemoFreePlaySession.ReportRoofPlane"/>), 20 m above a bare-sphere terrain here, followed under the
/// craft each step the way the probe's per-frame ray report follows it in the game.
/// </summary>
public sealed class RoofWheels115Tests
{
    private const double Radius = 600_000.0;
    private const double RoofHeight = 20.0;

    private const string BodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    private const string RoverParts = """

        PART
        {
            name = roof.core
            title = Roof Rover Core
            category = Pods
            mass = 0.2
        }

        PART
        {
            name = roof.wheel
            title = Roof Wheel
            category = Wheel
            mass = 0.05
            MODULE
            {
                name = ModuleWheelBase
                wheelType = MOTORIZED
                radius = 0.5
                wheelTransformName = Wheel
            }
            MODULE
            {
                name = ModuleWheelSuspension
                springRatio = 28
                damperRatio = 2.0
                suspensionDistance = 0.2
                maximumLoad = 10.0
            }
            MODULE
            {
                name = ModuleWheelMotor
                wheelSpeedMax = 20
            }
            MODULE
            {
                name = ModuleWheelBrakes
                maxBrakeTorque = 2.0
            }
            MODULE
            {
                name = ModuleWheelSteering
                steeringRange = 25
            }
        }
        """;

    private const string RoverCraft = """
        ship = Roof Rover
        version = periapsis-test
        type = VAB
        description = Synthetic four-wheeled rover for plan 115 (not stock).

        PART
        {
            part = roof.core_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = roof.wheel_2
        }

        PART
        {
            part = roof.wheel_2
            pos = 1,-0.5,1
            rot = 0,0,0,1
            link = roof.core_1
        }

        PART
        {
            part = roof.wheel_3
            pos = -1,-0.5,1
            rot = 0,0,0,1
            link = roof.core_1
        }

        PART
        {
            part = roof.wheel_4
            pos = 1,-0.5,-1
            rot = 0,0,0,1
            link = roof.core_1
        }

        PART
        {
            part = roof.wheel_5
            pos = -1,-0.5,-1
            rot = 0,0,0,1
            link = roof.core_1
        }
        """;

    // A wheel-less capsule (pod on a thin shield) with drag-cube extents, so it has hull points.
    private const string CapsuleParts = """

        PART
        {
            name = roofcap.pod
            title = Roof Cap Pod
            category = Pods
            mass = 0.8
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,1,1.25
            }
        }

        PART
        {
            name = roofcap.shield
            title = Roof Cap Shield
            category = Utility
            mass = 0.1
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,0.3,1.25
            }
        }
        """;

    private const string CapsuleCraft = """
        ship = Roof Capsule
        version = periapsis-test
        type = VAB
        description = Synthetic legless capsule for plan 115 (not stock).

        PART
        {
            part = roofcap.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = roofcap.shield_2
        }

        PART
        {
            part = roofcap.shield_2
            pos = 0,-0.65,0
            rot = 0,0,0,1
            link = roofcap.pod_1
        }
        """;

    /// <summary>Plan 544: the rover with a slim body box that stays above its wheels, so it drives, and a collision sphere to brush a wall with.</summary>
    internal static DemoFreePlaySession CreateSlimBodyRover(double heightAboveTerrain) =>
        Create(RoverParts.Replace("name = roof.core", "name = roof.core_plain") + LowBodyCore.Replace("1.25,2.4,1.25", "1.25,0.8,1.25"),
            RoverCraft, heightAboveTerrain, Upright);

    private static DemoFreePlaySession Create(string partsText, string craftText, double heightAboveTerrain, Quat attitude)
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + partsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-roof115-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "roof.craft");
        File.WriteAllText(craftPath, craftText);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());

        var position = new Vec3(Radius + heightAboveTerrain, 0, 0);
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1.0;
        session.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600), session.UniversalTime, mass));
        session.SetPrimaryAttitude(attitude);
        return session;
    }

    // Nose (body +Z) along local up (+X): standing on its wheels.
    private static readonly Quat Upright = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2);

    internal static DemoFreePlaySession CreateRover(double heightAboveTerrain) =>
        Create(RoverParts, RoverCraft, heightAboveTerrain, Upright);

    /// <summary>A legless capsule standing upright (plan 263 reuses this fixture: it has hull points).</summary>
    internal static DemoFreePlaySession CreateCapsule(double heightAboveTerrain) =>
        Create(CapsuleParts, CapsuleCraft, heightAboveTerrain, Upright);

    private const string LowBodyCore = """

        PART
        {
            name = roof.core
            title = Roof Rover Core
            category = Pods
            mass = 0.2
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,2.4,1.25
            }
        }
        """;

    // The same rover with a body box that reaches below its wheels, so a fast touchdown hits the hull and the
    // impact check has something to read (the wheels alone absorb a fall on the toy suspension).
    internal static DemoFreePlaySession CreateLowBodyRover(double heightAboveTerrain) =>
        Create(RoverParts.Replace("name = roof.core", "name = roof.core_plain") + LowBodyCore,
            RoverCraft, heightAboveTerrain, Upright);

    private static Vec3 UpOf(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out var body);
        return BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime)).Normalized;
    }

    /// <summary>Report the roof plane under the craft (radial normal at <see cref="RoofHeight"/>), then step.</summary>
    private static void StepOnRoof(DemoFreePlaySession session, int steps)
    {
        for (var i = 0; i < steps; i++)
        {
            var up = UpOf(session);
            session.ReportRoofPlane(new ContactSurfaceHit(up * (Radius + RoofHeight), up, "test-roof"));
            session.Step(0.02);
        }
    }

    private static double Altitude(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out _);
        return phys.Position.Magnitude - Radius;
    }

    private static double TotalLoad(DemoFreePlaySession session) => session.ContactReadouts.Sum(c => c.LoadNewtons);

    [Fact]
    public void Wheeled_craft_with_a_roof_plane_stands_on_its_wheels_with_the_load_of_its_weight()
    {
        var baseline = CreateRover(0.6);
        for (var i = 0; i < 150; i++)
            baseline.Step(0.02);
        Assert.True(baseline.IsLanded);

        var session = CreateRover(RoofHeight + 0.6);
        StepOnRoof(session, 150);

        Assert.False(session.IsCrashed);
        Assert.True(session.IsLanded, $"not landed; decision {session.LastContactDecision}");
        Assert.True(session.IsStandingOnRoofPlane);
        Assert.Equal("test-roof", session.RoofPlaneSource);
        Assert.Equal(4, session.LastContactSummary.LoadedContactCount);
        Assert.All(session.ContactReadouts, c => Assert.Equal("test-roof", c.SurfaceSource));
        Assert.InRange(Altitude(session) - Altitude(baseline), RoofHeight - 0.05, RoofHeight + 0.05);
        Assert.InRange(TotalLoad(session) / TotalLoad(baseline), 0.97, 1.03);
        Assert.True(TotalLoad(session) > 0);
    }

    [Fact]
    public void Wheeled_craft_on_a_roof_drives_forward_with_grip_and_stays_at_roof_height()
    {
        var session = CreateRover(RoofHeight + 0.6);
        StepOnRoof(session, 150);
        Assert.True(session.IsLanded);
        Assert.True(session.IsDrivable);
        var restAltitude = Altitude(session);

        session.SetControls(session.CurrentControls with { PitchRate = 0.6 });
        StepOnRoof(session, 250);

        session.TryGetPrimaryViewSpeed(out var speed, out _);
        Assert.True(speed > 0.5, $"drove at {speed} m/s");
        Assert.False(session.IsCrashed);
        Assert.True(session.IsLanded);
        Assert.InRange(Altitude(session) - restAltitude, -0.1, 0.1);
        Assert.Equal(4, session.LastContactSummary.LoadedContactCount);
    }

    [Fact]
    public void A_cleared_roof_report_releases_the_craft()
    {
        var session = CreateRover(RoofHeight + 0.6);
        StepOnRoof(session, 150);
        Assert.True(session.IsLanded);

        session.ReportRoofPlane(null);
        Assert.False(session.IsStandingOnRoofPlane);
        for (var i = 0; i < 100; i++)
            session.Step(0.02);
        Assert.True(Altitude(session) < RoofHeight - 5.0, $"still at {Altitude(session):F2} m after the roof was cleared");
    }

    [Fact]
    public void Hull_points_rest_on_the_roof_plane_instead_of_the_terrain_below()
    {
        // A legless capsule tilted 20 degrees comes down on the roof plane (as the 106 capsule does on the terrain)
        // and no support surface is reported: only the hull points, through the roof plane, hold it.
        var tilt = Quat.FromAxisAngle(Vec3.UnitZ, 20.0 * System.Math.PI / 180.0) * Upright;
        var session = Create(CapsuleParts, CapsuleCraft, RoofHeight + 0.9, tilt);
        Assert.Empty(session.ContactReadouts);

        var minAltitude = double.MaxValue;
        for (var i = 0; i < 20 * 50; i++)
        {
            StepOnRoof(session, 1);
            minAltitude = System.Math.Min(minAltitude, Altitude(session));
        }

        Assert.True(session.HullPointCount >= 8);
        Assert.False(session.IsCrashed);
        Assert.True(session.IsLanded);
        Assert.InRange(Altitude(session) - RoofHeight, 0.4, 1.0);
        Assert.True(minAltitude - RoofHeight > 0.3, $"sank to {minAltitude - RoofHeight:F2} m above the roof");
    }

    [Fact]
    public void Craft_with_no_wheel_on_a_roof_still_rests_rigidly()
    {
        // Plan 044 path: no roof plane (no wheel stands on it), only the support cast's resting surface.
        var session = Create(CapsuleParts, CapsuleCraft, RoofHeight + 0.9, Upright);
        for (var i = 0; i < 150; i++)
        {
            session.ReportSupportingSurface(Radius + RoofHeight);
            session.Step(0.02);
        }

        Assert.False(session.IsStandingOnRoofPlane);
        Assert.False(session.IsCrashed);
        Assert.True(session.RestingFacilitySurfaceRadiusMetres > Radius + RoofHeight - 0.01);
        Assert.InRange(Altitude(session) - RoofHeight, 0.0, 1.5);
    }

    [Fact]
    public void Rover_whose_roof_report_clears_100_m_up_falls_under_gravity_and_lands_with_an_impact()
    {
        const double high = 100.0;
        var session = CreateLowBodyRover(high + 1.2);
        for (var i = 0; i < 150; i++)
        {
            var up = UpOf(session);
            session.ReportRoofPlane(new ContactSurfaceHit(up * (Radius + high), up, "test-roof"));
            session.Step(0.02);
        }
        Assert.True(session.IsLanded);
        var restAltitude = Altitude(session);

        // The wheels leave the roof: the probe reports null every frame from here on.
        var previous = restAltitude;
        var largestDrop = 0.0;
        var landedAfterThreeSteps = true;
        var steps = 0;
        var impactSpeed = 0.0;
        while (steps < 1000 && !session.IsCrashed && Altitude(session) > 5.0)
        {
            session.ReportRoofPlane(null);
            session.Step(0.02);
            steps++;
            var now = Altitude(session);
            largestDrop = System.Math.Max(largestDrop, previous - now);
            previous = now;
            if (steps == 3)
                landedAfterThreeSteps = session.IsLanded;
        }

        Assert.False(landedAfterThreeSteps, "still landed three steps after the roof report cleared");
        // About g (9.8 m/s2) from rest: the first second drops ~4.9 m in total, and no single step may jump.
        Assert.True(largestDrop < 1.5, $"one step dropped {largestDrop:F2} m: the craft was snapped, not dropped");
        Assert.True(steps * 0.02 > 3.5, $"reached {Altitude(session):F1} m after only {steps * 0.02:F2} s of a {restAltitude:F0} m fall");

        // Let it land.
        for (var i = 0; i < 400 && !session.IsCrashed; i++)
        {
            session.ReportRoofPlane(null);
            session.Step(0.02);
        }
        if (session.LastImpact is { } impact)
            impactSpeed = impact.Speed;
        Assert.True(session.IsCrashed || impactSpeed > 10.0, $"landed with impact speed {impactSpeed:F1} m/s, crashed {session.IsCrashed}, landed {session.IsLanded}, alt {Altitude(session):F2}, decision {session.LastContactDecision}, bottom {session.LastContactSummary.AnyBottomedOut} {session.LastContactSummary.PeakBottomOutClosingSpeed:F1}");
        Assert.True(impactSpeed > 10.0, $"impact speed {impactSpeed:F1} m/s");
    }

    [Fact]
    public void Wheelless_craft_resting_on_a_roof_falls_when_the_support_report_clears()
    {
        const double high = 100.0;
        var session = Create(CapsuleParts, CapsuleCraft, high + 0.9, Upright);
        for (var i = 0; i < 150; i++)
        {
            session.ReportSupportingSurface(Radius + high);
            session.Step(0.02);
        }
        Assert.True(session.RestingFacilitySurfaceRadiusMetres > 0);

        var largestDrop = 0.0;
        var previous = Altitude(session);
        var landedAfterThreeSteps = true;
        for (var i = 1; i <= 100; i++)
        {
            session.ReportSupportingSurface(null);
            session.Step(0.02);
            var now = Altitude(session);
            largestDrop = System.Math.Max(largestDrop, previous - now);
            previous = now;
            if (i == 3)
                landedAfterThreeSteps = session.IsLanded;
        }

        Assert.False(landedAfterThreeSteps, "still landed three steps after the support report cleared");
        Assert.True(largestDrop < 1.5, $"one step dropped {largestDrop:F2} m: snapped, not dropped");
        Assert.True(Altitude(session) > 80.0, $"at {Altitude(session):F1} m after 2 s, expected about 80 m");
    }
}
