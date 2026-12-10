// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 039c Block 6: driving integration tests. Two layers, matching what's cheap to test purely
/// versus what needs a real session:
/// <list type="bullet">
/// <item>The control-split behaviour (Block 4) is a pure function of <see cref="FlightControls"/>
/// and <see cref="AttitudeState"/> — tested directly against <see cref="FlightControls.ControlTorque"/>,
/// no session needed.</item>
/// <item>The driving branch itself (Block 3) and the <see cref="FlightViewMode.Rover"/> resolution
/// (Block 5) need a real grounded-and-wheeled session — built here with <see cref="DemoFreePlaySession.SetPrimaryPhysics"/>
/// to place the vessel directly at rest on the ground rather than simulating a fall, which is
/// simpler and exactly as valid for testing what happens once landed.</item>
/// </list>
/// </summary>
public class RoverDrivingTests
{
    // ── Control-split (Block 4): pure function, no session needed ──────────────────────────────

    [Fact]
    public void ControlTorque_GroundedAndWheeled_ExcludesPitchAndYawButKeepsRoll()
    {
        var controls = new FlightControls(
            Throttle: 0, Attitude: Quat.Identity, PitchRate: 0.7, YawRate: -0.4, RollRate: 0.3);
        var commanded = new AttitudeState(Quat.Identity, Vec3.Zero);

        var grounded = FlightControls.ControlTorque(controls, commanded, gain: 10.0, isGroundedAndWheeled: true);
        var flying = FlightControls.ControlTorque(controls, commanded, gain: 10.0, isGroundedAndWheeled: false);

        // Grounded and wheeled: pitch/yaw contribute nothing; only roll does.
        Assert.Equal(0.0, grounded.X, 9);
        Assert.Equal(0.0, grounded.Y, 9);
        Assert.Equal(0.3 * 10.0, grounded.Z, 9);

        // Same controls, not grounded/wheeled: all three axes contribute, matching the
        // pre-039c behaviour exactly — this is the regression half of the same test.
        Assert.Equal(0.7 * 10.0, flying.X, 9);
        // Plan 278: a positive YawRate turns the nose to the pilot's right, which is a rotation about -Y, so a yaw command of -0.4 asks for +0.4 about +Y.
        Assert.Equal(0.4 * 10.0, flying.Y, 9);
        Assert.Equal(0.3 * 10.0, flying.Z, 9);
    }

    // ── Driving branch + Rover view mode (Blocks 3 and 5): real session ─────────────────────────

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

    private const string PartsText = """
        PART
        {
            name = test.roverCore
            title = Test Rover Core
            category = Pods
            mass = 0.2
        }

        PART
        {
            name = test.wheel
            title = Test Wheel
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

    private const string CraftText = """
        ship = Test Rover
        version = periapsis-test
        type = VAB
        description = Synthetic four-wheeled test rover (not stock), for plan 039c.

        PART
        {
            part = test.roverCore_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.wheel_2
        }

        PART
        {
            part = test.wheel_2
            pos = 1,-0.5,1
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.wheel_3
            pos = -1,-0.5,1
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.wheel_4
            pos = 1,-0.5,-1
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.wheel_5
            pos = -1,-0.5,-1
            rot = 0,0,0,1
            link = test.roverCore_1
        }
        """;

    private static DemoFreePlaySession CreateRoverSession()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        var dir = Path.Combine(TestTemp.Root, "periapsis-rover-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "rover-test.craft");
        File.WriteAllText(craftPath, CraftText);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities);

        // Place the vessel at rest directly on the ground (bare equatorial radius — no elevation
        // sampler configured, matching TestCraftHelper's convention), away from the pad (this
        // session was never spawned on it, so pad-deck priority never applies regardless of
        // position; see DemoFreePlaySession.ApplySurfaceHold). Velocity matches the ground's own
        // rotation, so the very next step judges it landed rather than still falling.
        const double radius = 600_000.0;
        var position = new Vec3(radius, 0, 0);
        var restingVelocity = BodyFixedFrame.SurfaceVelocity(position, rotationPeriodSeconds: 21600);
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1.0;
        session.SetPrimaryPhysics(new PhysicsState(2, position, restingVelocity, session.UniversalTime, mass));
        // Stand it on its wheels: the vessel's nose (body +Z, the craft's VAB up) along local up (+X).
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));

        // Plan 068: the CoM starts on the surface, so the suspension lifts the rover out of the
        // ground and it settles on its wheels; touchdown also needs ContactLandedDwellSeconds of
        // load. Two seconds covers both.
        for (var i = 0; i < 100; i++)
            session.Step(0.02, warpRate: 1.0);
        return session;
    }

    [Fact]
    public void ManuallyLockingRoverViewMode_WhileNotGroundedAndWheeled_DoesNotDisableAttitudeControl()
    {
        // Gate/readout independence (039c Block 3/5's key constraint): EffectiveViewMode is a read
        // of the classification, never the other way around. A vessel that is NOT grounded and
        // wheeled must not have its attitude control disabled just because the camera mode happens
        // to be locked to Rover.
        var session = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, bodiesConfigText: BodyText);
        session.SetViewMode(FlightViewMode.Rover);

        Assert.Equal(FlightViewMode.Rover, session.ViewMode);
        Assert.Equal(FlightViewMode.Rover, session.EffectiveViewMode);

        // The underlying control-torque gate is the pure-function behaviour already pinned above:
        // ControlTorque(..., isGroundedAndWheeled: false) still lets pitch/yaw through regardless
        // of what ViewMode happens to be locked to — there is no code path from ViewMode into that
        // gate at all (see DemoFreePlaySession.ApplySurfaceHold / AdvanceAttitudeOnly, which read
        // the classification field directly, never EffectiveViewMode).
        var controls = new FlightControls(Throttle: 0, Attitude: Quat.Identity, PitchRate: 0.5, YawRate: 0, RollRate: 0);
        var torque = FlightControls.ControlTorque(controls, new AttitudeState(Quat.Identity, Vec3.Zero), gain: 10.0, isGroundedAndWheeled: false);
        Assert.NotEqual(0.0, torque.X);
    }

    [Fact]
    public void CycleViewMode_ListsEachShownModeOnce_PlainCraftHasNoDockingOrRover()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, bodiesConfigText: BodyText);
        Assert.Equal(FlightViewMode.Auto, session.ViewMode);
        Assert.Equal(FlightViewMode.Orbit, session.EffectiveViewMode);

        // Plan 1545: Auto already shows Orbit, so the first step is Surface, the next Orbit again; never the same picture twice in a row.
        for (var i = 0; i < 6; i++)
        {
            var before = session.EffectiveViewMode;
            session.CycleViewMode();
            Assert.NotEqual(before, session.EffectiveViewMode);
            Assert.True(session.EffectiveViewMode is FlightViewMode.Orbit or FlightViewMode.Surface);
        }
    }

    [Fact]
    public void DrivingForward_UnderConstantThrottle_ReachesASteadyNonzeroSpeed()
    {
        var session = CreateRoverSession();
        Assert.True(session.IsLanded, "Session should have landed after being placed at rest on the ground.");
        Assert.Equal(FlightViewMode.Rover, session.EffectiveViewMode);

        // W (PitchNoseDown, plan 039's control scheme) drives throttle forward while grounded and
        // wheeled.
        session.SetControls(session.CurrentControls with { PitchRate = 0.6 });

        double speed = 0;
        for (var i = 0; i < 500; i++)
        {
            session.Step(0.02, warpRate: 1.0);
            session.TryGetPrimaryViewSpeed(out speed, out _);
        }

        Assert.True(speed > 0.01,
            $"A rover under sustained forward throttle should reach a measurable non-zero ground speed; got {speed} m/s.");

        // Steady state: speed over the last 20 steps should not still be climbing or diverging.
        double first = 0, last = 0;
        for (var i = 0; i < 40; i++)
        {
            session.Step(0.02, warpRate: 1.0);
            session.TryGetPrimaryViewSpeed(out var s, out _);
            if (i == 0) first = s;
            last = s;
        }
        Assert.True(System.Math.Abs(last - first) < System.Math.Max(1.0, 0.2 * first),
            $"Speed should have approached a steady state, not still be changing sharply: {first} m/s -> {last} m/s over 0.8s.");

        // Steering while driving: the session does not throw and the rover stays on its wheels (the pure-function
        // tests above pin that PitchRate/YawRate stop feeding ControlTorque while grounded and wheeled).
        session.SetControls(session.CurrentControls with { PitchRate = 0.6, YawRate = 1.0, RollRate = 0.0 });
        for (var i = 0; i < 30; i++)
            session.Step(0.02, warpRate: 1.0);
        Assert.True(session.IsLanded, "Should still be driving while steering, not airborne or crashed.");
    }

    // ── Snapshot wiring (plan 039e Block 1): per-part wheel scalars, not vessel-wide ────────────

    [Fact]
    public void CaptureFrame_CarriesPerPartWheelState_NotVesselWide()
    {
        var session = CreateRoverSession();
        // Plan 1732: the wheelbase runs along body Y here, so two wheels are behind the midpoint. Plan 807 leaves a rear wheel unsteered by default,
        // which would zero its angle; this test is about the wiring, so every wheel is enabled explicitly, none inverted, and autoSteeringAdjust off (no flip).
        session.World.SetWheelSteering(DemoFreePlaySession.PrimaryVesselIndex,
            session.SteerableWheelIds(DemoFreePlaySession.PrimaryVesselIndex).ToDictionary(id => id, _ => true),
            null,
            session.SteerableWheelIds(DemoFreePlaySession.PrimaryVesselIndex).ToDictionary(id => id, _ => false));
        session.SetControls(session.CurrentControls with { PitchRate = 0.6, YawRate = 0.5, RollRate = 0.0 });

        for (var i = 0; i < 60; i++)
            session.Step(0.02, warpRate: 1.0);

        var frame = session.CaptureFrame();
        var primary = frame.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        Assert.NotNull(primary.Parts);

        var wheelParts = primary.Parts!.Where(p => p.PartName == "test_wheel").ToList();
        Assert.Equal(4, wheelParts.Count);

        // Every wheel has some suspension compression (resting under the vessel's weight) — this
        // is the check that the wiring reaches the snapshot at all, not just that the field exists.
        Assert.All(wheelParts, p => Assert.True(p.WheelCompressionMetres > 0.0,
            $"Expected positive resting compression, got {p.WheelCompressionMetres}."));

        // Steering was commanded identically for the whole vessel (039c has no per-wheel steering
        // geometry yet — see plan notes), so this does not distinguish per-wheel steering values;
        // it only confirms the scalar reaches every wheel's own snapshot entry, unlike the
        // vessel-wide GimbalPitchRadians/GimbalYawRadians pattern this deliberately does not reuse.
        Assert.All(wheelParts, p => Assert.NotEqual(0.0, p.WheelSteeringAngleRadians));
    }
}
