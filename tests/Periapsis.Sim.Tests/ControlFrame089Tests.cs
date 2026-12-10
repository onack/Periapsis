// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 089. Block 1: thrust comes from the engines. An engine pushes along its own part +Y, so a VAB stack thrusts
/// along body +Z and an SPH plane (engine +Y turned onto assembly +Z) along body -Y. Every expected direction below
/// is stated from geometry (which way the engine points in the assembly), not recomputed from the helper's formula.
/// Block 2: control comes from the command part. Pitch, yaw and roll, the stability hold and the navball are about the
/// pilot's axes (<c>ControlFrame</c>, K), so a plane yaws about its roof and rolls about its nose.
/// </summary>
public class ControlFrame089Tests
{
    private const double Eps = 1e-9;

    // One stock-style engine part used by the pure axis tests.
    private const string EnginePartText = """
        PART
        {
            name = test.engine
            title = Test Engine
            category = Engine
            mass = 1.0
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 200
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
        """;

    private static readonly Quat AboutXPlus90 = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0);
    private static readonly Quat AboutXMinus90 = Quat.FromAxisAngle(Vec3.UnitX, -System.Math.PI / 2.0);

    private static void AssertNear(Vec3 expected, Vec3 actual, string what)
    {
        Assert.True((expected - actual).Magnitude < 1e-6, $"{what}: expected {expected}, got {actual}");
    }

    private static CraftAssemblyPart Engine(string id, Quat rotation, double z = 0.0) =>
        new(id, "test_engine", new Pose(new Vec3(0, 0, z), rotation), 1000.0);

    private static Vec3 Axis(
        IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyDictionary<string, double>? limits = null)
    {
        var catalogue = PartCatalogue.FromText(EnginePartText);
        var activated = new HashSet<string>(parts.Select(p => p.PartInstanceId), StringComparer.Ordinal);
        return ActiveEngines.ThrustAxisBody(parts, activated, catalogue.ByName, limits);
    }

    // ---- Pure thrust-axis tests -----------------------------------------------------------------------

    [Fact]
    public void Rocket_stack_engine_thrusts_along_body_plus_Z_and_an_sph_engine_turned_plus_90_about_X_along_body_minus_Y()
    {
        // A VAB engine has identity rotation: its +Y is the stack axis, which is body +Z.
        var axis = Axis(new[] { Engine("e1", Quat.Identity, z: -2) });
        AssertNear(Vec3.UnitZ, axis, "thrust axis");
        Assert.True(System.Math.Abs(axis.Magnitude - 1.0) < Eps, "unit length");

        // +90 deg about X sends the engine's +Y to assembly +Z (the plane's nose). Assembly +Z is body -Y.
        var plane = Axis(new[] { Engine("e1", AboutXPlus90, z: -4) });
        AssertNear(-Vec3.UnitY, plane, "thrust axis");
    }

    [Fact]
    public void Two_opposed_engines_fall_back_to_body_plus_Z_without_NaN()
    {
        // One pushes along assembly +Z (body -Y), the other along assembly -Z (body +Y): they cancel exactly.
        var axis = Axis(new[]
        {
            Engine("e1", AboutXPlus90, z: -4),
            Engine("e2", AboutXMinus90, z: 4),
        });
        Assert.False(double.IsNaN(axis.X) || double.IsNaN(axis.Y) || double.IsNaN(axis.Z), "no NaN");
        AssertNear(Vec3.UnitZ, axis, "degenerate sum falls back to body +Z");
    }

    [Fact]
    public void No_engine_gives_body_plus_Z()
    {
        var catalogue = PartCatalogue.FromText(EnginePartText);
        var parts = new[] { new CraftAssemblyPart("p1", "test_engine", new Pose(Vec3.Zero, AboutXPlus90), 1000.0) };
        var axis = ActiveEngines.ThrustAxisBody(
            parts, new HashSet<string>(StringComparer.Ordinal), catalogue.ByName);
        AssertNear(Vec3.UnitZ, axis, "nothing activated");
    }

    [Fact]
    public void A_thrust_limited_engine_weighs_less_in_the_axis()
    {
        // Two equal engines at right angles: e1 forward on the plane (body -Y), e2 straight up the stack (body +Z).
        // Unlimited, the axis bisects them: (0,-1,1)/sqrt2. With e2 at 50%, the weights are 2:1 in favour of
        // e1, so the axis is (0,-2,1)/sqrt5 -- tilted further toward -Y.
        var parts = new[]
        {
            Engine("e1", AboutXPlus90, z: -4),
            Engine("e2", Quat.Identity, z: -2),
        };

        var even = Axis(parts);
        AssertNear(new Vec3(0, -1, 1) / System.Math.Sqrt(2.0), even, "equal thrust");

        var limited = Axis(parts, new Dictionary<string, double> { ["e2"] = 0.5 });
        AssertNear(new Vec3(0, -2, 1) / System.Math.Sqrt(5.0), limited, "e2 limited to 50%");
        Assert.True(limited.Y < even.Y, "the limited engine pulls the axis less toward its own direction");
    }

    // ---- Session tests --------------------------------------------------------------------------------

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

    // Stock densities (0.005 t per unit = 5 kg per unit): a fixture tank needs real fuel mass (AGENTS.md).
    private const string StockResourcesText = """
        RESOURCE_DEFINITION
        {
            name = LiquidFuel
            density = 0.005
        }
        """;

    private const string PlanePartsText = """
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
                wheelType = FREE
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

    private const string PlaneRot = "0.70710678,0,0,0.70710678";

    private static string PlanePart(string name, string id, string pos, string rot, string link) =>
        "\nPART\n{\n    part = " + name + "_" + id + "\n    pos = " + pos + "\n    rot = " + rot
        + "\n    link = " + link + "\n}\n";

    // Cockpit, tank and engine each rotated +90 deg about X so their +Y is assembly +Z (nose forward), the way the
    // SPH builds a plane; four gear legs un-rotated, pointing along assembly -Y (the plane's belly).
    private static string PlaneCraft() =>
        "ship = Test Plane\nversion = periapsis-test\ntype = SPH\n"
        + PlanePart("test.cockpit", "1", "0,0,0", PlaneRot, "test.tank_2")
        + PlanePart("test.tank", "2", "0,0,-2", PlaneRot, "test.cockpit_1")
        + PlanePart("test.engine", "3", "0,0,-4", PlaneRot, "test.tank_2")
        + PlanePart("test.gear", "4", "1,-0.5,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "5", "-1,-0.5,-1", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "6", "1,-0.5,-3", "0,0,0,1", "test.cockpit_1")
        + PlanePart("test.gear", "7", "-1,-0.5,-3", "0,0,0,1", "test.cockpit_1");

    private static DemoFreePlaySession CreatePlane(Vec3? position, Vec3? nose)
    {
        var catalogue = PartCatalogue.FromText(PlanePartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(StockResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-089-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "plane.craft");
        File.WriteAllText(path, PlaneCraft());

        return DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: BodiesText,
            spawnOnPad: true,
            externalCraftPath: path,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            surfaceSpawnBodyFixed: position,
            surfaceSpawnNoseBodyFixed: nose,
            // Without a physics config the session never engages attitude dynamics (AGENTS.md).
            physicsConfig: DragCubeSamplerTests.Fixture());
    }

    // A runway point 1 km east of the pad, with the strip running east (same construction as plan 088's tests).
    private static (Vec3 Position, Vec3 Nose) Strip(DemoFreePlaySession pad)
    {
        var p = pad.PadBodyFixedPosition;
        var radialOut = p.Normalized;
        var east = Vec3.Cross(Vec3.UnitY, radialOut);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.Cross(Vec3.UnitZ, radialOut).Normalized;
        return ((p + east * 1000.0).Normalized * p.Magnitude, east);
    }

    private static (double Horizontal, double Vertical, Vec3 Velocity) Speeds(DemoFreePlaySession s)
    {
        var phys = s.PrimaryPhysics!.Value;
        var radial = phys.Position.Normalized;
        var vertical = Vec3.Dot(phys.Velocity, radial);
        return ((phys.Velocity - radial * vertical).Magnitude, vertical, phys.Velocity);
    }

    [Fact]
    public void Plane_on_the_runway_accelerates_along_its_nose_not_into_the_air()
    {
        var (position, nose) = Strip(CreatePlane(null, null));
        var session = CreatePlane(position, nose);
        Assert.True(session.AttitudeDynamicsAvailableForTests,
            "fixture sanity: a physics config was supplied");

        // The plane's nose is body -Y; the thrust axis must say so, whatever the rest of the session does.
        AssertNear(-Vec3.UnitY, session.ThrustAxisBody, "plane thrust axis in the body frame");

        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 60; i++)
            session.Step(0.05);
        Assert.True(session.AttitudeDynamicsActive, "attitude dynamics must have engaged");

        var (horizontal, vertical, velocity) = Speeds(session);
        // 60 kN on roughly 6 t gives ~10 m/s^2, so ~30 m/s after 3 s along the strip. 5 m/s is a wide floor.
        Assert.True(horizontal > 5.0, $"horizontal speed {horizontal:F2} m/s should have grown");
        Assert.True(System.Math.Abs(vertical) < 1.0, $"vertical speed {vertical:F2} m/s should stay small");
        Assert.True(Vec3.Dot(velocity.Normalized, nose.Normalized) > 0.9,
            "the velocity gained runs down the strip, the way the nose points");
    }

    [Fact]
    public void Rocket_on_the_pad_still_thrusts_along_body_plus_Z_and_climbs()
    {
        var session = TestCraftHelper.CreateSession(
            spawnOnPad: true, altitudeAboveSurface: 0, physicsConfig: DragCubeSamplerTests.Fixture());
        // The toy probe has identity rotations: its +Y is the stack axis, body +Z.
        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 20; i++)
            session.Step(0.05);
        AssertNear(Vec3.UnitZ, session.ThrustAxisBody, "rocket thrust axis");

        var (horizontal, vertical, _) = Speeds(session);
        Assert.True(vertical > 5.0, $"the rocket climbs ({vertical:F2} m/s)");
        Assert.True(horizontal < 0.5 * vertical, "and the climb is the radial direction, not sideways");
    }

    // ---- Block 2: the control frame -------------------------------------------------------------------

    private const string CommandPartsText = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 1.0
            MODULE
            {
                name = ModuleCommand
            }
        }

        PART
        {
            name = test.plainbox
            title = Plain Box
            category = Utility
            mass = 1.0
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
                maxThrust = 200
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
        """;

    private static CraftAssemblyPart Part(string id, string name, Quat rotation, double z = 0.0) =>
        new(id, name, new Pose(new Vec3(0, 0, z), rotation), 1000.0);

    private static Quat K(params CraftAssemblyPart[] parts) =>
        ControlFrames.Compute(parts, PartCatalogue.FromText(CommandPartsText).ByName);

    [Fact]
    public void Control_frame_is_identity_for_a_rocket_stack_and_ignores_a_pod_twisted_about_its_own_stack_axis()
    {
        var k = K(Part("p1", "test_pod", Quat.Identity), Part("e1", "test_engine", Quat.Identity, z: -2));
        AssertNear(Vec3.UnitZ, k.Rotate(Vec3.UnitZ), "+Z");
        AssertNear(Vec3.UnitY, k.Rotate(Vec3.UnitY), "+Y");
        AssertNear(Vec3.UnitX, k.Rotate(Vec3.UnitX), "+X");

        // Turning about the part's own +Y does not change where it points: the shortest arc ignores the twist.
        var twist = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2.0);
        var twisted = K(Part("p1", "test_pod", twist), Part("e1", "test_engine", Quat.Identity, z: -2));
        AssertNear(Vec3.UnitZ, twisted.Rotate(Vec3.UnitZ), "+Z");
        AssertNear(Vec3.UnitY, twisted.Rotate(Vec3.UnitY), "+Y");
    }

    [Fact]
    public void Control_frame_of_an_sph_cockpit_sends_nose_to_body_minus_Y_and_top_to_body_plus_Z()
    {
        // Cockpit +Y onto assembly +Z: the plane's nose is body -Y and its roof is body +Z.
        var k = K(Part("p1", "test_pod", AboutXPlus90), Part("e1", "test_engine", AboutXPlus90, z: -4));
        AssertNear(-Vec3.UnitY, k.Rotate(Vec3.UnitZ), "control nose (+Z) -> body -Y");
        AssertNear(Vec3.UnitZ, k.Rotate(Vec3.UnitY), "control top (+Y) -> body +Z");
        AssertNear(Vec3.UnitX, k.Rotate(Vec3.UnitX), "control right (+X) -> body +X");
    }

    [Fact]
    public void Control_part_is_the_first_command_part_and_falls_back_to_the_root()
    {
        // No command part anywhere: the root (part 0) decides, here a plane-style box.
        var noCommand = K(Part("b1", "test_plainbox", AboutXPlus90), Part("e1", "test_engine", Quat.Identity, z: -2));
        AssertNear(-Vec3.UnitY, noCommand.Rotate(Vec3.UnitZ), "root decides");

        // A later part has the command module: it wins over the root.
        var laterPod = K(Part("b1", "test_plainbox", AboutXPlus90), Part("p1", "test_pod", Quat.Identity, z: -2));
        AssertNear(Vec3.UnitZ, laterPod.Rotate(Vec3.UnitZ), "first command part decides");
    }

    [Fact]
    public void Control_frame_of_a_pod_pointing_straight_back_is_a_half_turn_about_body_X()
    {
        // Pod +Y onto assembly -Y = body -Z: antiparallel to +Z, so 180 degrees about body +X.
        var k = K(Part("p1", "test_pod", Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI)));
        AssertNear(-Vec3.UnitZ, k.Rotate(Vec3.UnitZ), "+Z -> -Z");
        AssertNear(-Vec3.UnitY, k.Rotate(Vec3.UnitY), "+Y -> -Y (half turn about X)");
    }

    // The plane's control frame, stated from geometry: control +Z -> body -Y, control +Y -> body +Z.
    private static readonly Quat PlaneK = AboutXPlus90;

    private static FlightControls Controls(double pitch = 0, double yaw = 0, double roll = 0) =>
        new(0.0, Quat.Identity, PitchRate: pitch, YawRate: yaw, RollRate: roll);

    private static Vec3 PlaneTorque(FlightControls controls) =>
        ControlFrames.ControlTorqueInFrame(
            PlaneK, controls, new AttitudeState(Quat.Identity, Vec3.Zero), 100.0,
            new ReactionWheelData.TorquePerAxis(5000, 5000, 5000), null, false).Torque;

    [Fact]
    public void Control_law_on_the_plane_pitches_about_the_wing_yaws_about_the_roof_and_rolls_about_the_nose()
    {
        // Positive pitch is about the control X axis, which is body +X (the wing axis).
        var pitch = PlaneTorque(Controls(pitch: 0.1));
        Assert.True(pitch.Magnitude > 1.0, "pitch input produces torque");
        AssertNear(Vec3.UnitX, pitch.Normalized, "pitch torque axis");

        // Positive yaw (a turn to the pilot's right, plan 278) is about the control Y axis turned the other way: the roof, body +Z, reversed.
        var yaw = PlaneTorque(Controls(yaw: 0.1));
        Assert.True(yaw.Magnitude > 1.0, "yaw input produces torque");
        AssertNear(-Vec3.UnitZ, yaw.Normalized, "yaw torque axis");

        // Positive roll is about the control Z axis, the nose, body -Y.
        var roll = PlaneTorque(Controls(roll: 0.1));
        Assert.True(roll.Magnitude > 1.0, "roll input produces torque");
        AssertNear(-Vec3.UnitY, roll.Normalized, "roll torque axis");
    }

    [Fact]
    public void Control_law_with_identity_frame_is_the_unwrapped_law()
    {
        var controls = Controls(pitch: 0.1, yaw: -0.2, roll: 0.3);
        var state = new AttitudeState(Quat.Identity, new Vec3(0.01, 0.02, -0.03));
        var wheels = new ReactionWheelData.TorquePerAxis(5000, 5000, 5000);
        var direct = FlightControls.ControlTorque(controls, state, 100.0, wheels, null, false);
        var wrapped = ControlFrames.ControlTorqueInFrame(Quat.Identity, controls, state, 100.0, wheels, null, false);
        AssertNear(direct.Torque, wrapped.Torque, "torque");
    }

    [Fact]
    public void Hold_is_converted_once_a_hold_equal_to_the_attitude_produces_no_torque_on_the_plane()
    {
        // A body-frame hold equal to the current orientation is zero error in any frame. Converting it twice (or not
        // at all) would turn it into a constant error and a steady torque.
        var q = (Quat.FromAxisAngle(Vec3.UnitZ, 0.5) * Quat.FromAxisAngle(Vec3.UnitX, 0.2)).Normalized;
        var result = ControlFrames.ControlTorqueInFrame(
            PlaneK, Controls(), new AttitudeState(q, Vec3.Zero), 100.0,
            new ReactionWheelData.TorquePerAxis(5000, 5000, 5000), null, false,
            stabilityAssist: true, holdAttitude: q);
        Assert.True(result.Torque.Magnitude < 1e-6, $"torque {result.Torque} should be zero");
    }

    [Fact]
    public void Hold_displaced_about_the_roof_or_the_nose_pulls_back_about_that_same_body_axis()
    {
        // The hold is 0.1 rad further round the roof (body +Z) than the craft: it must turn +Z. Likewise 0.1 rad
        // round the nose (body -Y, so +0.1 about -Y) must turn about -Y. Cross-axis leakage means a wrong frame.
        var q = Quat.FromAxisAngle(new Vec3(0.3, 0.5, 0.2), 0.7);
        var wheels = new ReactionWheelData.TorquePerAxis(5000, 5000, 5000);

        var roofHold = (q * Quat.FromAxisAngle(Vec3.UnitZ, 0.1)).Normalized;
        var roof = ControlFrames.ControlTorqueInFrame(
            PlaneK, Controls(), new AttitudeState(q, Vec3.Zero), 100.0, wheels, null, false,
            stabilityAssist: true, holdAttitude: roofHold).Torque;
        Assert.True(roof.Magnitude > 1.0, "a displaced hold produces torque");
        AssertNear(Vec3.UnitZ, roof.Normalized, "torque about the roof");

        var noseHold = (q * Quat.FromAxisAngle(-Vec3.UnitY, 0.1)).Normalized;
        var nose = ControlFrames.ControlTorqueInFrame(
            PlaneK, Controls(), new AttitudeState(q, Vec3.Zero), 100.0, wheels, null, false,
            stabilityAssist: true, holdAttitude: noseHold).Torque;
        Assert.True(nose.Magnitude > 1.0, "a displaced hold produces torque");
        AssertNear(-Vec3.UnitY, nose.Normalized, "torque about the nose");
    }

    // ---- Block 2 session fixtures ---------------------------------------------------------------------

    private const string WheelStackPartsText = """
        PART
        {
            name = test.wheelpod
            title = Test Wheel Pod
            category = Pods
            mass = 0.5
            MODULE
            {
                name = ModuleCommand
            }
            MODULE
            {
                name = ModuleReactionWheel
                PitchTorque = 5
                YawTorque = 5
                RollTorque = 5
            }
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
                amount = 100
                maxAmount = 100
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    private const string GimbalStackPartsText = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
            MODULE
            {
                name = ModuleCommand
            }
        }

        PART
        {
            name = test.gimbalengine
            title = Test Gimballed Engine
            category = Engine
            mass = 1.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 200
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
            MODULE
            {
                name = ModuleGimbal
                gimbalTransformName = gimbal
                gimbalRange = 5
            }
            RESOURCE
            {
                name = LiquidFuel
                amount = 400
                maxAmount = 400
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    // A two-part stack along the craft's own nose axis: a rocket stacks along assembly +Y (identity rotation); a plane
    // lies along assembly +Z with every part turned +90 degrees about X so its +Y is the nose. The second part is aft.
    private static string Stack(bool plane, string first, string second)
    {
        var rot = plane ? PlaneRot : "0,0,0,1";
        var aft = plane ? "0,0,-4" : "0,-4,0";
        return "ship = Test Stack\nversion = periapsis-test\ntype = " + (plane ? "SPH" : "VAB") + "\n"
            + PlanePart(first, "1", "0,0,0", rot, second + "_2")
            + PlanePart(second, "2", aft, rot, first + "_1");
    }

    private static DemoFreePlaySession CreateStack(
        string partsText, string craftText, bool withPhysicsConfig = true)
    {
        var catalogue = PartCatalogue.FromText(partsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(StockResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-089b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "stack.craft");
        File.WriteAllText(path, craftText);

        // Airborne (an orbital fixture) on purpose: no deck or wheels to take torque, so what turns the craft is
        // the control law alone. A physics config is what engages attitude dynamics (AGENTS.md).
        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodiesText,
            spawnOnPad: false,
            externalCraftPath: path,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: withPhysicsConfig ? DragCubeSamplerTests.Fixture() : null,
            // Plan 292: with PERIAPSIS_KSP_INSTALL set, Create would load the install's Physics.cfg when none is
            // given, so "no physics config" must be asked for explicitly or the kinematic fixture is not kinematic.
            allowInstallPhysicsFallback: withPhysicsConfig);
    }

    private static void Run(DemoFreePlaySession session, int steps)
    {
        for (var i = 0; i < steps; i++)
            session.Step(0.05);
    }

    private static double AngleBetween(Vec3 a, Vec3 b) =>
        System.Math.Acos(System.Math.Clamp(Vec3.Dot(a.Normalized, b.Normalized), -1.0, 1.0));

    private static DemoFreePlaySession WheelPlane() =>
        CreateStack(WheelStackPartsText, Stack(true, "test.wheelpod", "test.tank"));

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Session_control_frame_is_identity_for_the_rocket_and_the_half_turn_for_the_plane()
    {
        var rocket = CreateStack(WheelStackPartsText, Stack(false, "test.wheelpod", "test.tank"));
        AssertNear(Vec3.UnitZ, rocket.ControlFrame.Rotate(Vec3.UnitZ), "rocket K maps +Z to +Z");

        var plane = WheelPlane();
        AssertNear(-Vec3.UnitY, plane.ControlFrame.Rotate(Vec3.UnitZ), "plane K maps +Z to -Y");
        AssertNear(Vec3.UnitZ, plane.ControlFrame.Rotate(Vec3.UnitY), "plane K maps +Y to +Z");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Plane_yaw_input_turns_the_nose_about_the_roof_and_roll_input_turns_about_the_nose()
    {
        var yawPlane = WheelPlane();
        var noseBefore = yawPlane.EffectiveAttitude.Rotate(-Vec3.UnitY);
        var roofBefore = yawPlane.EffectiveAttitude.Rotate(Vec3.UnitZ);
        yawPlane.SetControls(yawPlane.CurrentControls with { YawRate = 0.5 });
        Run(yawPlane, 10);
        Assert.True(yawPlane.AttitudeDynamicsActive, "fixture: attitude dynamics must have engaged");

        var noseMoved = AngleBetween(noseBefore, yawPlane.EffectiveAttitude.Rotate(-Vec3.UnitY));
        var roofMoved = AngleBetween(roofBefore, yawPlane.EffectiveAttitude.Rotate(Vec3.UnitZ));
        Assert.True(noseMoved > 0.02, $"yaw swings the nose ({noseMoved:F4} rad)");
        Assert.True(roofMoved < 0.1 * noseMoved, $"the roof axis stays put ({roofMoved:F5} rad vs nose {noseMoved:F4})");
        var yawRate = yawPlane.AngularVelocity;
        Assert.True(
            yawRate.Z < 0 && System.Math.Abs(yawRate.X) < 0.1 * -yawRate.Z && System.Math.Abs(yawRate.Y) < 0.1 * -yawRate.Z,
            $"spin is about -roof (a right turn, plan 278), got {yawRate}");

        var rollPlane = WheelPlane();
        var noseBeforeRoll = rollPlane.EffectiveAttitude.Rotate(-Vec3.UnitY);
        var roofBeforeRoll = rollPlane.EffectiveAttitude.Rotate(Vec3.UnitZ);
        rollPlane.SetControls(rollPlane.CurrentControls with { RollRate = 0.5 });
        Run(rollPlane, 10);
        var noseMovedRoll = AngleBetween(noseBeforeRoll, rollPlane.EffectiveAttitude.Rotate(-Vec3.UnitY));
        var roofMovedRoll = AngleBetween(roofBeforeRoll, rollPlane.EffectiveAttitude.Rotate(Vec3.UnitZ));
        Assert.True(roofMovedRoll > 0.02, $"roll swings the roof round ({roofMovedRoll:F4} rad)");
        Assert.True(noseMovedRoll < 0.1 * roofMovedRoll, $"the nose axis stays put ({noseMovedRoll:F5} rad)");
        var rollRate = rollPlane.AngularVelocity;
        Assert.True(
            rollRate.Y < 0 && System.Math.Abs(rollRate.X) < 0.1 * -rollRate.Y && System.Math.Abs(rollRate.Z) < 0.1 * -rollRate.Y,
            $"spin is about the nose (body -Y), got {rollRate}");

        // The rocket's yaw stays about body Y, turned to the pilot's right (about -Y, plan 278).
        var rocket = CreateStack(WheelStackPartsText, Stack(false, "test.wheelpod", "test.tank"));
        rocket.SetControls(rocket.CurrentControls with { YawRate = 0.5 });
        Run(rocket, 10);
        var w = rocket.AngularVelocity;
        Assert.True(
            w.Y < 0 && System.Math.Abs(w.X) < 0.1 * -w.Y && System.Math.Abs(w.Z) < 0.1 * -w.Y,
            $"rocket spin stays about body Y, turned to the pilot's right (about -Y, plan 278), got {w}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Kinematic_fallback_rates_are_control_frame_rates_too()
    {
        // No physics config: the kinematic integrator turns the craft straight from the commanded rate. It must
        // rotate the rate vector by K, so the plane's yaw is about its roof, not about body +Y.
        var session = CreateStack(
            WheelStackPartsText, Stack(true, "test.wheelpod", "test.tank"), withPhysicsConfig: false);
        Assert.False(session.AttitudeDynamicsAvailableForTests, "fixture: no physics config means the kinematic path");

        var roofBefore = session.EffectiveAttitude.Rotate(Vec3.UnitZ);
        var noseBefore = session.EffectiveAttitude.Rotate(-Vec3.UnitY);
        session.SetControls(session.CurrentControls with { YawRate = 0.5 });
        Run(session, 20);

        // 20 steps of 0.05 s at 0.5 rad/s is 0.5 rad about the roof.
        var roofMoved = AngleBetween(roofBefore, session.EffectiveAttitude.Rotate(Vec3.UnitZ));
        var noseMoved = AngleBetween(noseBefore, session.EffectiveAttitude.Rotate(-Vec3.UnitY));
        Assert.True(roofMoved < 1e-6, $"the roof axis is the rotation axis ({roofMoved:E2})");
        Assert.True(System.Math.Abs(noseMoved - 0.5) < 0.05, $"the nose swung 0.5 rad, got {noseMoved:F4}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stability_hold_current_on_the_plane_holds_still()
    {
        var plane = WheelPlane();
        plane.StabilityAssistEnabled = true;
        plane.SasRuleEnforced = false;

        // A short yaw pulse leaves the craft spinning; SAS must null the spin and then hold where it stopped.
        plane.SetControls(plane.CurrentControls with { YawRate = 0.3 });
        Run(plane, 5);
        plane.SetControls(plane.CurrentControls with { YawRate = 0.0 });
        Run(plane, 60);
        Assert.True(plane.AttitudeDynamicsActive, "fixture: attitude dynamics must have engaged");

        var settled = plane.EffectiveAttitude;
        Run(plane, 100);
        var drift = AngleBetween(settled.Rotate(-Vec3.UnitY), plane.EffectiveAttitude.Rotate(-Vec3.UnitY))
            + AngleBetween(settled.Rotate(Vec3.UnitZ), plane.EffectiveAttitude.Rotate(Vec3.UnitZ));
        Assert.True(drift < System.Math.PI / 180.0, $"orientation drift {drift * 180 / System.Math.PI:F3} degrees over 5 s");
        Assert.True(plane.AngularVelocity.Magnitude < 0.01, $"angular velocity decays, got {plane.AngularVelocity.Magnitude:E3}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stability_hold_prograde_points_the_planes_nose_not_its_roof()
    {
        var plane = WheelPlane();
        plane.StabilityAssistEnabled = true;
        plane.SasRuleEnforced = false;
        plane.StabilityHoldMode = StabilityHoldMode.Prograde;
        Run(plane, 800);
        Assert.True(plane.AttitudeDynamicsActive, "fixture: attitude dynamics must have engaged");

        var snapshot = plane.BuildFlightHudSnapshot()!.Value;
        
        Assert.True(snapshot.DirectionalHoldAvailable, "fixture: prograde is defined in orbit");
        var prograde = snapshot.NavReference.Prograde;
        var noseWorld = plane.EffectiveAttitude.Rotate(-Vec3.UnitY);
        var roofWorld = plane.EffectiveAttitude.Rotate(Vec3.UnitZ);
        Assert.True(
            AngleBetween(noseWorld, prograde) < 3.0 * System.Math.PI / 180.0,
            $"nose (body -Y) is {AngleBetween(noseWorld, prograde) * 180 / System.Math.PI:F2} degrees off prograde");
        Assert.True(
            AngleBetween(roofWorld, prograde) > 60.0 * System.Math.PI / 180.0,
            "the roof (body +Z) is not what points at prograde");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Gimbal_pitch_and_yaw_signs_match_the_rocket_in_each_crafts_control_frame()
    {
        // No reaction wheels or RCS on either craft: the engine gimbal is the only torque source. The same input must
        // turn the nose toward the same side of the pilot, in each craft's own control frame (control right is body
        // +X for both; the plane's nose is body -Y, the rocket's body +Z).
        double NoseMotion(string commandAxis, bool plane)
        {
            var s = CreateStack(GimbalStackPartsText, Stack(plane, "test.pod", "test.gimbalengine"));
            var controls = s.CurrentControls with { Throttle = 1.0 };
            controls = commandAxis == "pitch" ? controls with { PitchRate = 0.1 } : controls with { YawRate = 0.1 };
            s.SetControls(controls);
            Run(s, 2);
            Assert.True(s.AttitudeDynamicsActive, "fixture: attitude dynamics must have engaged");
            var noseBody = plane ? -Vec3.UnitY : Vec3.UnitZ;
            var noseVelocity = Vec3.Cross(s.AngularVelocity, noseBody);
            // Pitch moves the nose along control +Y (nose-up positive), yaw along control +X.
            var side = commandAxis == "pitch" ? Vec3.UnitY : Vec3.UnitX;
            return Vec3.Dot(noseVelocity, s.ControlFrame.Rotate(side));
        }

        var rocketPitch = NoseMotion("pitch", plane: false);
        var planePitch = NoseMotion("pitch", plane: true);
        Assert.True(
            System.Math.Abs(rocketPitch) > 1e-6 && System.Math.Abs(planePitch) > 1e-6,
            $"both craft must pitch (rocket {rocketPitch:E2}, plane {planePitch:E2})");
        Assert.True(
            System.Math.Sign(rocketPitch) == System.Math.Sign(planePitch),
            $"pitch input moves the nose to the same side of the pilot (rocket {rocketPitch:E2}, plane {planePitch:E2})");

        var rocketYaw = NoseMotion("yaw", plane: false);
        var planeYaw = NoseMotion("yaw", plane: true);
        Assert.True(
            System.Math.Abs(rocketYaw) > 1e-6 && System.Math.Abs(planeYaw) > 1e-6,
            $"both craft must yaw (rocket {rocketYaw:E2}, plane {planeYaw:E2})");
        Assert.True(
            System.Math.Sign(rocketYaw) == System.Math.Sign(planeYaw),
            $"yaw input moves the nose to the same side of the pilot (rocket {rocketYaw:E2}, plane {planeYaw:E2})");
    }

    [Fact]
    public void Navball_pitch_is_level_on_the_runway_plane_and_vertical_on_the_pad_rocket()
    {
        var (position, nose) = Strip(CreatePlane(null, null));
        var plane = CreatePlane(position, nose);
        var planeHud = plane.BuildFlightHudSnapshot()!.Value;
        Assert.True(System.Math.Abs(planeHud.PitchDegrees) < 5.0, $"plane pitch {planeHud.PitchDegrees:F2} degrees");
        // The heading of the strip direction, from geometry: the pole axis is +Z, east = Z x radial, north = radial x east.
        // (The test body does not rotate, so body-fixed and inertial directions coincide.)
        var radial = plane.PrimaryPhysics!.Value.Position.Normalized;
        var east = Vec3.Cross(Vec3.UnitZ, radial).Normalized;
        var north = Vec3.Cross(radial, east);
        var stripHeading = System.Math.Atan2(Vec3.Dot(nose, east), Vec3.Dot(nose, north)) * 180.0 / System.Math.PI;
        stripHeading = (stripHeading + 360.0) % 360.0;
        var headingError = System.Math.Abs(planeHud.HeadingDegrees - stripHeading);
        headingError = System.Math.Min(headingError, 360.0 - headingError);
        Assert.True(headingError < 5.0, $"plane heading {planeHud.HeadingDegrees:F2}, strip heading {stripHeading:F2}");

        var rocket = TestCraftHelper.CreateSession(spawnOnPad: true, altitudeAboveSurface: 0);
        var rocketHud = rocket.BuildFlightHudSnapshot()!.Value;
        Assert.True(rocketHud.PitchDegrees > 85.0, $"rocket pitch {rocketHud.PitchDegrees:F2} degrees");
    }
}
