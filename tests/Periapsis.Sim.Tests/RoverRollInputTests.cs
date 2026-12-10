// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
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

namespace Periapsis.Sim.Tests;

/// <summary>
/// Rover mode and the roll input (owner, 2026-11-17): on a rover Q and E (the roll actions) must still roll the craft through its
/// reaction wheels, and SAS must hold the attitude they leave. W/S drive and A/D steer the wheels; the roll keys keep their attitude role.
/// The fixture is a landed four-wheeled rover with one reaction wheel part on its core.
/// </summary>
public class RoverRollInputTests
{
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

        PART
        {
            name = test.command
            title = Test Command Pod
            category = Pods
            mass = 0.05
            MODULE
            {
                name = ModuleCommand
                minimumCrew = 0
            }
        }

        PART
        {
            name = test.battery
            title = Test Battery
            category = Electrical
            mass = 0.05
            RESOURCE
            {
                name = ElectricCharge
                amount = 50
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
        }

        PART
        {
            name = test.reactionWheel
            title = Test Reaction Wheel
            category = Control
            mass = 0.05
            MODULE
            {
                name = ModuleReactionWheel
                PitchTorque = 5
                YawTorque = 5
                RollTorque = 5
                RESOURCE
                {
                    name = ElectricCharge
                    rate = 0.1
                }
            }
        }
        """;

    private const string CraftText = """
        ship = Test Rover Roll
        version = periapsis-test
        type = VAB
        description = Synthetic four-wheeled test rover with a reaction wheel (not stock), for the rover roll input.

        PART
        {
            part = test.roverCore_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.wheel_2
            link = test.wheel_3
            link = test.wheel_4
            link = test.wheel_5
            link = test.reactionWheel_6
            link = test.battery_7
            link = test.command_8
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

        PART
        {
            part = test.reactionWheel_6
            pos = 0,0.5,0
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.battery_7
            pos = 0,0.7,0
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.command_8
            pos = 0,0.9,0
            rot = 0,0,0,1
            link = test.roverCore_1
        }
        """;

    private static DemoFreePlaySession CreateLandedRover()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        var dir = Path.Combine(TestTemp.Root, "periapsis-rover-roll-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "rover-roll-test.craft");
        File.WriteAllText(craftPath, CraftText);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            // Without a PhysicsConfig attitude dynamics never engage and the kinematic integrator turns the craft whatever its torque authority.
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());

        // Standing at rest on the ground, as RoverDrivingTests places it: the nose (body +Z) along local up (+X).
        const double radius = 600_000.0;
        var position = new Vec3(radius, 0, 0);
        var restingVelocity = BodyFixedFrame.SurfaceVelocity(position, rotationPeriodSeconds: 21600);
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1.0;
        session.SetPrimaryPhysics(new PhysicsState(2, position, restingVelocity, session.UniversalTime, mass));
        // Stand it on its wheels, as RoverDrivingTests does: the nose (body +Z, the roll axis) along local up (+X). This is the only resting pose the
        // fixture lands from; a level pose (roll axis along the ground) does not touch down within 40 s, so the roll here is a spin about the vertical.
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));

        // Forty seconds at rest with no commands: the craft settles and hands itself back to rails, as a parked rover does. The roll key is then
        // pressed on that parked craft (the case the owner reported), not on the physics session it touched down in.
        for (var i = 0; i < 2000; i++)
            session.Step(0.02, warpRate: 1.0);
        return session;
    }

    /// <summary>The angle of the rotation that takes <paramref name="a"/> to <paramref name="b"/>, in radians.</summary>
    private static double AngleBetween(Quat a, Quat b)
    {
        var between = (a.Inverse * b).Normalized;
        return 2.0 * System.Math.Atan2(new Vec3(between.X, between.Y, between.Z).Magnitude, System.Math.Abs(between.W));
    }

    private static Vec3 WheelTorque(DemoFreePlaySession session) =>
        session.CaptureFrame().Vessels[DemoFreePlaySession.PrimaryVesselIndex].ForceSnapshot?.ReactionWheelTorque ?? Vec3.Zero;

    [Fact]
    public void LandedRover_RollKey_ReachesTheReactionWheels_and_turns_the_craft_about_the_roll_axis()
    {
        var session = CreateLandedRover();
        Assert.True(session.IsLanded, "The fixture must be landed for this to test the rover's own contact path.");
        Assert.True(session.AttitudeDynamicsActive, "The fixture must run attitude dynamics, or a torque assertion measures nothing.");
        Assert.True(session.IsRover, "The fixture must be grounded and wheeled, so the rover drive split applies.");

        // Q (roll_negative) and E (roll_positive) reach the session as RollRate, the same as the flight keys set it.
        session.SetControls(session.CurrentControls with { RollRate = 0.5 });

        // The wheels answer the command (about 900 N.m of roll torque against 0.5 rad/s). Plan 2083: the key ramps up over 0.2 s and the actuators lag
        // 0.15 s, so the answer is checked over 0.3 s; the tyres then resist a spin about the vertical axis this fixture stands the rover on, so the rate
        // falls back: the response is what this checks, not a sustained turn.
        var peakWheelRoll = 0.0;
        var peakRate = 0.0;
        for (var i = 0; i < 15; i++)
        {
            session.Step(0.02, warpRate: 1.0);
            peakWheelRoll = System.Math.Max(peakWheelRoll, System.Math.Abs(WheelTorque(session).Z));
            peakRate = System.Math.Max(peakRate, System.Math.Abs(session.AngularVelocity.Z));
        }

        Assert.True(peakWheelRoll > 1e-6,
            $"A rover with a reaction wheel and a roll command must spend wheel torque on the roll axis; peak roll wheel torque was {peakWheelRoll} N.m.");
        // Plan 2083: the tyres damp the spin harder than a stiff response, and the peak with the key ramp and actuator lag is about 0.006 rad/s (was above 0.01).
        Assert.True(peakRate > 0.004,
            $"A roll command on a landed rover must turn the craft within 0.3 s; the peak rate over that window was {peakRate} rad/s.");
    }

    [Fact]
    public void LandedRover_RollDrawsElectricCharge_IdleDoesNot()
    {
        // The reaction wheels draw charge in proportion to the torque they give (plan 076): rolling must drain the pool, standing still must not.
        var session = CreateLandedRover();
        Assert.True(session.IsLanded);

        // PrimaryInventory is replaced by each step (an immutable snapshot), so the pool is read again after every step, not kept.
        static double Pool(DemoFreePlaySession s) => s.PrimaryInventory!.PoolElectricCharge;

        var start = Pool(session);
        for (var i = 0; i < 50; i++)
            session.Step(0.02, warpRate: 1.0);
        var idleDraw = start - Pool(session);

        session.SetControls(session.CurrentControls with { RollRate = 0.5 });
        var beforeRoll = Pool(session);
        for (var i = 0; i < 50; i++)
            session.Step(0.02, warpRate: 1.0);
        var rollDraw = beforeRoll - Pool(session);

        Assert.True(rollDraw > 1e-6, $"Rolling on the reaction wheels must draw charge; the pool fell by {rollDraw} EC over one second of roll.");
        Assert.True(System.Math.Abs(idleDraw) < 1e-6, $"A rover standing still draws no wheel charge; the pool fell by {idleDraw} EC over one second idle.");
    }

    [Fact]
    public void LandedRover_AfterRollRelease_SasHoldsTheNewAttitude()
    {
        var session = CreateLandedRover();
        Assert.True(session.IsLanded);
        session.StabilityAssistEnabled = true;
        var startAttitude = session.EffectiveAttitude;

        // Roll for half a second, then release the key and let SAS take over.
        session.SetControls(session.CurrentControls with { RollRate = 0.5 });
        for (var i = 0; i < 25; i++)
            session.Step(0.02, warpRate: 1.0);
        session.SetControls(session.CurrentControls with { RollRate = 0.0 });

        for (var i = 0; i < 200; i++)
            session.Step(0.02, warpRate: 1.0);

        var heldRate = session.AngularVelocity.Magnitude;
        var heldAttitude = session.EffectiveAttitude;
        for (var i = 0; i < 50; i++)
            session.Step(0.02, warpRate: 1.0);

        var moved = AngleBetween(startAttitude, heldAttitude);
        var drift = AngleBetween(heldAttitude, session.EffectiveAttitude);
        Assert.True(moved > 1e-4, $"The roll key must move the craft before SAS takes over; it moved {moved} rad.");
        Assert.True(heldRate < 0.05, $"With SAS on and no roll key, the craft's rate must settle; rate after 4 s was {heldRate} rad/s.");
        Assert.True(drift < 0.02, $"SAS must hold the attitude the roll left; it drifted {drift} rad in the next second.");
    }
}
