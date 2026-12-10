// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 068 Verification → Session: the ground-contact path inside <see cref="DemoFreePlaySession"/>.
/// A synthetic lander (probe core with the test engine, a tank, four LEG elements) stands on a
/// bare sphere with no elevation sampler.
/// </summary>
public class GroundContactSessionTests
{
    private const double Radius = 600_000.0;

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

    private const string LegPart = """

        PART
        {
            name = test.reactionWheel
            title = Test Reaction Wheel
            category = Control
            mass = 0.001
            MODULE
            {
                name = ModuleReactionWheel
                PitchTorque = 0.5
                YawTorque = 0.5
                RollTorque = 0.5
            }
        }

        PART
        {
            name = test.leg
            title = Test Leg
            category = Ground
            mass = 0.001
            MODULE
            {
                name = ModuleWheelBase
                wheelType = LEG
                radius = 0.1
            }
            MODULE
            {
                name = ModuleWheelSuspension
                springRatio = 33
                damperRatio = 2.2
                suspensionDistance = 0.5
                maximumLoad = 0.05
            }
            MODULE
            {
                name = ModuleWheelDeployment
            }
        }
        """;

    private const string LanderCraft = """
        ship = Test Lander
        version = periapsis-test
        type = VAB
        description = Synthetic legged lander (not stock), for plan 068. Legs saved deployed.

        PART
        {
            part = demo.probeCore_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = demo.fuelTank_2
        }

        PART
        {
            part = demo.fuelTank_2
            pos = 0,1,0
            rot = 0,0,0,1
            link = demo.probeCore_1
        }

        PART
        {
            part = test.reactionWheel_7
            pos = 0,0.5,0
            rot = 0,0,0,1
            link = demo.probeCore_1
        }

        PART
        {
            part = test.leg_3
            pos = 1,-0.3,1
            rot = 0,0,0,1
            link = demo.probeCore_1
            MODULE
            {
                name = ModuleWheelDeployment
                stateString = Deployed
                position = 1
            }
        }

        PART
        {
            part = test.leg_4
            pos = -1,-0.3,1
            rot = 0,0,0,1
            link = demo.probeCore_1
            MODULE
            {
                name = ModuleWheelDeployment
                stateString = Deployed
                position = 1
            }
        }

        PART
        {
            part = test.leg_5
            pos = 1,-0.3,-1
            rot = 0,0,0,1
            link = demo.probeCore_1
            MODULE
            {
                name = ModuleWheelDeployment
                stateString = Deployed
                position = 1
            }
        }

        PART
        {
            part = test.leg_6
            pos = -1,-0.3,-1
            rot = 0,0,0,1
            link = demo.probeCore_1
            MODULE
            {
                name = ModuleWheelDeployment
                stateString = Deployed
                position = 1
            }
        }
        """;

    internal static DemoFreePlaySession CreateLander(double heightAboveSurface = 0.5, double verticalSpeed = 0, double mu = 3.5316e12)
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + LegPart);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-lander-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "lander-test.craft");
        File.WriteAllText(craftPath, LanderCraft);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: mu == 3.5316e12 ? BodyText : BodyText.Replace("3.5316e12", mu.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            // The game always has a physics config (the install is mandatory); without one the
            // session takes the kinematic attitude path and control torque never reaches the craft.
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());

        var position = new Vec3(Radius + heightAboveSurface, 0, 0);
        var velocity = BodyFixedFrame.SurfaceVelocity(position, 21600) + new Vec3(-verticalSpeed, 0, 0);
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1.0;
        session.SetPrimaryPhysics(new PhysicsState(2, position, velocity, session.UniversalTime, mass));
        // Nose (body +Z, the craft's VAB up) along local up (+X): standing on its legs.
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        return session;
    }

    private static void Run(DemoFreePlaySession session, double seconds, double warp = 1.0)
    {
        var steps = (int)System.Math.Round(seconds / 0.02);
        for (var i = 0; i < steps; i++)
            session.Step(0.02, warp);
    }

    private static double Altitude(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out _);
        return phys.Position.Magnitude - Radius;
    }

    [Fact]
    public void LandedLander_IsGroundContactButNotDrivable_AndRestsOnItsLegs()
    {
        var session = CreateLander();
        Run(session, 3.0);

        Assert.True(session.IsLanded);
        Assert.False(session.IsCrashed);
        Assert.True(session.IsGroundContactVessel);
        Assert.False(session.IsDrivable);
        Assert.NotEqual(FlightViewMode.Rover, session.EffectiveViewMode);
        Assert.Equal(4, session.LastContactSummary.LoadedContactCount);
        Assert.All(session.ContactReadouts, c => Assert.Equal(WheelKind.Leg, c.Kind));
    }

    [Fact]
    public void LandedLander_PitchInputIsAttitudeNotDrive()
    {
        var idle = CreateLander();
        Run(idle, 3.0);
        idle.Step(0.02, 1.0);
        idle.Step(0.02, 1.0);
        var idleRate = System.Math.Abs(idle.AngularVelocity.X);

        var session = CreateLander();
        Run(session, 3.0);
        session.SetControls(session.CurrentControls with { PitchRate = 1.0 });
        session.Step(0.02, 1.0);
        session.Step(0.02, 1.0);

        // The pitch command reaches the attitude dynamics as torque about the pitch axis (body X),
        // well above the idle lander's residual, and nothing reinterprets it as throttle (no
        // ground speed builds up).
        var pitchRate = System.Math.Abs(session.AngularVelocity.X);
        Assert.True(pitchRate > 10 * idleRate && pitchRate > 0, $"pitch rate {pitchRate:E2} vs idle {idleRate:E2}");
        session.TryPrimaryPhys(out var after, out var body);
        var groundSpeed = (after.Velocity - BodyFixedFrame.SurfaceVelocity(after.Position, body.RotationPeriod)).Magnitude;
        Assert.True(groundSpeed < 0.05, $"lander drove at {groundSpeed:F3} m/s");
        Assert.False(session.IsDrivable);
    }

    [Fact]
    public void LiftOffUnderThrottle_ClearsIsLanded()
    {
        var session = CreateLander();
        Run(session, 3.0);
        Assert.True(session.IsLanded);

        session.SetControls(session.CurrentControls with { Throttle = 1 });
        Run(session, 3.0);
        Assert.False(session.IsLanded, $"still landed at altitude {Altitude(session):F2} m");
        Assert.True(Altitude(session) > 2.0);
    }

    [Fact]
    public void WarpHoldAndResume_MovesTheCoMLessThan1cm()
    {
        var session = CreateLander();
        Run(session, 4.0);
        Assert.True(session.IsLanded);
        var settled = Altitude(session);

        Run(session, 60.0, warp: 100);
        var warped = Altitude(session);
        Run(session, 2.0);
        var resumed = Altitude(session);

        Assert.True(session.IsLanded);
        Assert.True(System.Math.Abs(warped - settled) < 0.01, $"warp moved CoM {warped - settled:F4} m");
        Assert.True(System.Math.Abs(resumed - settled) < 0.01, $"resume moved CoM {resumed - settled:F4} m");
    }

    [Fact]
    public void ThreeMetrePerSecondTouchdown_SettlesOnTheLegsWithoutDamage()
    {
        var session = CreateLander(heightAboveSurface: 1.2, verticalSpeed: 3);
        Run(session, 5.0);
        Assert.False(session.IsCrashed);
        Assert.True(session.IsLanded);
        Assert.Equal(4, session.LastContactSummary.LoadedContactCount);
    }

    [Fact]
    public void VesselWithNoElements_IsNotGroundContact_AndStillLands()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, bodiesConfigText: BodyText);
        var position = new Vec3(Radius + 1.0, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600),
            session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 1.0));
        Run(session, 3.0);

        Assert.False(session.IsGroundContactVessel);
        Assert.False(session.IsDrivable);
        Assert.Empty(session.ContactReadouts);
        Assert.True(session.IsLanded);
    }

    // ── site surfaces (plan 069) ──────────────────────────────────────────────────────────

    /// <summary>One site plane at <paramref name="heightAboveTerrain"/> under every element, radial normal.</summary>
    private static void ReportPlane(DemoFreePlaySession session, double heightAboveTerrain)
    {
        session.TryPrimaryPhys(out var phys, out var body);
        var up = BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime)).Normalized;
        var hits = new ContactSurfaceHit?[session.ContactReadouts.Count];
        for (var i = 0; i < hits.Length; i++)
            hits[i] = new ContactSurfaceHit(up * (Radius + heightAboveTerrain), up, "test-slab");
        session.ReportContactSurfaceHits(hits);
    }

    private static void RunReporting(DemoFreePlaySession session, double seconds, double? planeHeight)
    {
        var steps = (int)System.Math.Round(seconds / 0.02);
        for (var i = 0; i < steps; i++)
        {
            if (planeHeight is double h)
                ReportPlane(session, h);
            else
                session.ReportContactSurfaceHits(new ContactSurfaceHit?[session.ContactReadouts.Count]);
            session.Step(0.02);
        }
    }

    [Fact]
    public void SitePlaneAboveTerrain_LiftsTheLanderOntoIt()
    {
        var baseline = CreateLander();
        Run(baseline, 3.0);
        var session = CreateLander(heightAboveSurface: 0.8);
        RunReporting(session, 3.0, 0.3);

        Assert.True(session.IsLanded);
        Assert.InRange(Altitude(session) - Altitude(baseline), 0.28, 0.32);
        Assert.All(session.ContactReadouts, c => Assert.Equal("test-slab", c.SurfaceSource));
    }

    [Fact]
    public void SitePlaneBelowTerrain_IsIgnored()
    {
        var baseline = CreateLander();
        Run(baseline, 3.0);
        var session = CreateLander();
        RunReporting(session, 3.0, -0.3);

        Assert.InRange(Altitude(session) - Altitude(baseline), -0.01, 0.01);
        Assert.All(session.ContactReadouts, c => Assert.Equal("terrain", c.SurfaceSource));
    }

    [Fact]
    public void SitePlaneJustBelowTerrain_IsRidden()
    {
        // The runway measured 0.03-0.05 m under the terrain heightfield (plan 069 Outcome).
        var baseline = CreateLander();
        Run(baseline, 3.0);
        var session = CreateLander();
        RunReporting(session, 3.0, -0.05);

        Assert.InRange(Altitude(session) - Altitude(baseline), -0.06, -0.04);
        Assert.All(session.ContactReadouts, c => Assert.Equal("test-slab", c.SurfaceSource));
    }

    [Fact]
    public void NothingThere_ClearsThePreviousPlane_and_hits_not_reported_age_out_back_to_terrain()
    {
        var baseline = CreateLander();
        Run(baseline, 3.0);

        // A plane reported, then an empty report: back on the terrain.
        var session = CreateLander(heightAboveSurface: 0.8);
        RunReporting(session, 3.0, 0.3);
        RunReporting(session, 3.0, null);
        Assert.InRange(Altitude(session) - Altitude(baseline), -0.01, 0.01);

        // A plane reported, then nothing reported at all: the hits age out back to the terrain.
        var aged = CreateLander(heightAboveSurface: 0.8);
        RunReporting(aged, 3.0, 0.3);
        Run(aged, 3.0);
        Assert.InRange(Altitude(aged) - Altitude(baseline), -0.01, 0.01);
    }
}
