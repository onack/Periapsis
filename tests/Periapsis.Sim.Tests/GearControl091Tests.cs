// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 091 review: a plane on free, steerable gear keeps pitch and yaw attitude control on the ground, while a vessel
/// with motorized wheels (a rover) still reads pitch and yaw as wheel throttle and steering (plan 039c). Positive pitch
/// input is nose down, so a nose-up input is negative.
/// </summary>
public class GearControl091Tests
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

    private const string StockResourcesText = """
        RESOURCE_DEFINITION
        {
            name = LiquidFuel
            density = 0.005
        }
        """;

    private const string PartsTemplate = """
        PART
        {
            name = test.cockpit
            title = Test Cockpit
            category = Pods
            mass = 1.0
            MODULE
            {
                name = ModuleCommand
            }
            @@RW@@
        }

        PART
        {
            name = test.tank
            title = Test Tank
            category = FuelTank
            mass = 0.5
            RESOURCE
            {
                name = LiquidFuel
                amount = 400
                maxAmount = 400
                flowMode = ALL_VESSEL
                stage = 0
            }
        }

        PART
        {
            name = test.engine
            title = Test Engine
            category = Engine
            mass = 1.0
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 60
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1
                }
                atmosphereCurve
                {
                    key = 0 300
                }
            }
        }

        PART
        {
            name = test.gear
            title = Test Gear
            category = Ground
            mass = 0.05
            MODULE
            {
                name = ModuleWheelBase
                wheelType = @@WHEEL@@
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
            MODULE
            {
                name = ModuleWheelSteering
                steeringRange = 25
            }
            @@EXTRA@@
        }
        """;

    // The cockpit's reaction wheel is the plane's pitch authority; without it nothing could turn the vessel.
    private const string ReactionWheel = "MODULE\n{\n    name = ModuleReactionWheel\n    PitchTorque = 50\n    YawTorque = 50\n    RollTorque = 50\n}";

    private static string PartsText(string wheelBase, string extraGearModules, bool reactionWheel = true) =>
        PartsTemplate.Replace("@@WHEEL@@", wheelBase).Replace("@@EXTRA@@", extraGearModules)
            .Replace("@@RW@@", reactionWheel ? ReactionWheel : "");

    private const string PlaneRot = "0.70710678,0,0,0.70710678";

    private static string PlanePart(string name, string id, string pos, string rot, string link) =>
        "\nPART\n{\n    part = " + name + "_" + id + "\n    pos = " + pos + "\n    rot = " + rot
        + "\n    link = " + link + "\n}\n";

    private static string PlaneCraft() =>
        "ship = Test Plane\nversion = periapsis-test\ntype = SPH\n"
        + PlanePart("test.cockpit", "1", "0,0,0", PlaneRot, "test.tank_2")
        + PlanePart("test.tank", "2", "0,0,-2", PlaneRot, "test.cockpit_1")
        + PlanePart("test.engine", "3", "0,0,-4", PlaneRot, "test.tank_2")
        + PlanePart("test.gear", "4", "1,-0.5,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "5", "-1,-0.5,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "6", "1,-0.5,-3", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "7", "-1,-0.5,-3", "0,0,0,1", "test.cockpit_1");

    private static DemoFreePlaySession Create(string partsText, Vec3? position, Vec3? nose)
    {
        var catalogue = PartCatalogue.FromText(partsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(StockResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-091g-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "plane.craft");
        File.WriteAllText(path, PlaneCraft());
        return DemoFreePlaySession.Create(
            bodyId: 2, bodiesConfigText: BodiesText, spawnOnPad: true, externalCraftPath: path,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            surfaceSpawnBodyFixed: position, surfaceSpawnNoseBodyFixed: nose,
            physicsConfig: DragCubeSamplerTests.Fixture());
    }

    // Plan 221: a spinning body with a sun, for spawns at a non-zero start time.
    private const string SpinningBodiesText = """
        BODY
        {
            id = 1
            mu = 1.1723328e18
            radius = 261600000
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 2
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 1
            sma = 13599840256
            ecc = 0.01
            inc = 0.5
            lpe = 10
            lan = 20
            mna = 3.14
            epoch = 0
            rotPeriod = 21600
            rotPhase = 1.0
        }
        """;

    [Theory]
    [InlineData(0.0, false)]
    [InlineData(11701.0, true)]
    public void A_pad_spawn_stands_whatever_the_start_time(double startUt, bool withSite)
    {
        Periapsis.Data.Scene.BodyElevationSampler? sampler = null;
        var bodiesText = SpinningBodiesText;
        if (withSite)
        {
            // A flat 67 m plateau under the pad, with the space-centre site flatten (render drop 1 m) as the host registers it.
            bodiesText = SpinningBodiesText.Replace("id = 2", "id = 5");
            var binding = new Periapsis.Data.Scene.HeightBinding(
                new Periapsis.Data.Scene.SceneMapAssetData("kerbin_height_new", "kerbin_height_new", 2, 2, 1, new byte[] { 80, 80, 80, 80 }),
                a: 5000.0, b: -1500.0);
            sampler = Periapsis.Data.Scene.BodyElevationSampler.BuildFromBindings(new[] { binding });
            sampler.AddSiteFlatten(DemoFreePlaySession.CreateSpaceCentreSiteFlatten(5, 600000));
        }
        var catalogue = PartCatalogue.FromText(PartsTemplate);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(StockResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-221-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "plane.craft");
        File.WriteAllText(path, PlaneCraft());
        var s = DemoFreePlaySession.Create(
            bodyId: withSite ? 5 : 2, bodiesConfigText: bodiesText, spawnOnPad: true, externalCraftPath: path,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture(), startUniversalTime: startUt, elevationSampler: sampler);
        for (var i = 0; i < 60; i++) s.Step(0.05);
        Assert.False(s.IsCrashed,
            $"crashed at UT {startUt} site={withSite}: {s.LastCrashSource}; impact {s.LastImpact?.Speed:F1} m/s; {s.LastContactDecision}");
    }

    private static DemoFreePlaySession Runway(string partsText)
    {
        var pad = Create(partsText, null, null).PadBodyFixedPosition;
        var radialOut = pad.Normalized;
        var east = Vec3.Cross(Vec3.UnitY, radialOut);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.Cross(Vec3.UnitZ, radialOut).Normalized;
        return Create(partsText, (pad + east * 1000.0).Normalized * pad.Magnitude, east);
    }

    // Roll along the strip, then hold a pitch input for 0.2 s and return the body-X (pitch axis) angular rate.
    private static (double PitchRate, bool Drivable, bool OnGround) PitchRateAfter(string partsText, double pitchInput)
    {
        var s = Runway(partsText);
        s.StabilityAssistEnabled = false;   // only the commanded rate acts, not the assist damping
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 100; i++)   // 5 s: well rolling, still on the gear
            s.Step(0.05);
        s.SetControls(s.CurrentControls with { PitchRate = pitchInput });
        for (var i = 0; i < 4; i++)
            s.Step(0.05);
        return (s.AngularVelocity.X, s.IsDrivable, s.IsLanded);
    }

    [Fact]
    public void A_plane_on_free_steerable_gear_pitches_on_the_ground_when_the_stick_is_pulled()
    {
        var parts = PartsText("FREE", "");
        var neutral = PitchRateAfter(parts, 0.0);
        var pullUp = PitchRateAfter(parts, -1.0);   // negative = nose up

        Assert.True(pullUp.Drivable, "fixture sanity: the steerable gear makes the vessel drivable");
        Assert.True(pullUp.OnGround, "still on the ground");
        // Nose up is a rotation about body -X for this plane (nose is body -Y, roof body +Z).
        Assert.True(neutral.PitchRate - pullUp.PitchRate > 0.01,
            $"pitch input must change the pitch rate on the ground: neutral {neutral.PitchRate:F4}, pull-up {pullUp.PitchRate:F4}");
    }

    [Fact]
    public void Only_motorized_wheels_make_a_rover_and_the_control_law_drops_pitch_and_yaw_for_it()
    {
        const string motor = "MODULE\n{\n    name = ModuleWheelMotor\n    wheelSpeedMax = 20\n}";

        var plane = Runway(PartsText("FREE", ""));
        plane.SetControls(plane.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 20; i++)
            plane.Step(0.05);
        Assert.True(plane.IsDrivable, "steerable gear still steers from yaw");
        Assert.False(plane.IsRover, "free wheels are not a rover");

        var rover = Runway(PartsText("MOTORIZED", motor));
        for (var i = 0; i < 20; i++)
            rover.Step(0.05);
        Assert.True(rover.IsDrivable);
        Assert.True(rover.IsRover);

        // The law itself, unchanged: a rover's pitch and yaw inputs are not attitude rates, roll still is.
        var controls = new Periapsis.Sim.Physics.FlightControls(
            Throttle: 0, Attitude: Quat.Identity, PitchRate: 1.0, YawRate: 1.0, RollRate: 1.0);
        var state = new Periapsis.Sim.Physics.AttitudeState(Quat.Identity, Vec3.Zero);
        var wheeled = Periapsis.Sim.Physics.FlightControls.ControlTorque(controls, state, 1.0, isGroundedAndWheeled: true);
        var free = Periapsis.Sim.Physics.FlightControls.ControlTorque(controls, state, 1.0, isGroundedAndWheeled: false);
        Assert.True(System.Math.Abs(wheeled.X) < 1e-12 && System.Math.Abs(wheeled.Y) < 1e-12);
        // Plan 278: positive yaw is a right turn, a rotation about -Y.
        Assert.True(System.Math.Abs(free.X - 1.0) < 1e-12 && System.Math.Abs(free.Y + 1.0) < 1e-12);
    }
}
