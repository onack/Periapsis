// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Robotics;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Robotics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// plan 458, robotics step 6 in a flight session on hand-built parts: a rotor spins up and down, its blades lift the craft in still air, the motor's reaction turns the base with the vessel's angular momentum
/// conserved (gyroscopic effect included), the brake stops it, a motor draws charge, a rotor engine burns fuel and intake air and throttles down short of either, a spinning rotor saves and resumes bit for bit,
/// and a craft with blades and no rotor is untouched.
/// </summary>
public class RotorFlight458Tests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public RotorFlight458Tests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private const int P = DemoFreePlaySession.PrimaryVesselIndex;
    private const string Rotor = "demoRotor_2";
    private static readonly string[] Blades = { "demoBlade_3", "demoBlade_4", "demoBlade_5", "demoBlade_6" };

    private const string Body = """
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

    private const string BodyWithAir = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
            atmRho0 = 1.225
            atmScaleHeight = 8500
            atmTop = 70000
        }
        """;

    private const string Cfg = """
        dragMultiplier = 1
        dragCubeMultiplier = 1
        angularDragMultiplier = 1
        liftMultiplier = 1
        liftDragMultiplier = 1
        bodyLiftMultiplier = 1
        partRBMassMin = 1
        DRAG_TIP { }
        DRAG_SURFACE { }
        DRAG_TAIL { }
        DRAG_MULTIPLIER { }
        DRAG_CD { }
        DRAG_CD_POWER { }
        DRAG_PSEUDOREYNOLDS { }
        LIFTING_SURFACE_CURVES
        {
            LIFTING_SURFACE
            {
                name = Default
                lift { key = 0 0 1 1
                       key = 1 1 1 1 }
                liftMach { key = 0 1 0 0 }
                drag { key = 0 0.1 0 0 }
                dragMach { key = 0 1 0 0 }
            }
        }
        """;

    private const string Resources = """
        RESOURCE_DEFINITION { name = LiquidFuel
            density = 0.000005 }
        RESOURCE_DEFINITION { name = IntakeAir
            density = 0.000005 }
        RESOURCE_DEFINITION { name = ElectricCharge
            density = 0 }
        """;

    private static string Parts(double charge = 100, double fuel = 50, double air = 50) => $$"""
        PART
        {
            name = flightPod
            title = Pod
            mass = 0.5
            node_stack_top = 0, 0.5, 0, 0, 1, 0, 1
            RESOURCE
            {
                name = ElectricCharge
                amount = {{Num(charge)}}
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
        }
        PART
        {
            name = demoRotor
            mass = 0.2
            node_stack_bottom = 0, -0.5, 0, 0, -1, 0, 1
            node_stack_top = 0, 0.5, 0, 0, 1, 0, 1
            MODULE
            {
                name = ModuleRoboticServoRotor
                servoTransformName = TopJoint
                servoAttachNodes = top
                traverseVelocityLimits = 0, 460
                rpmLimit = 460
                maxMotorOutput = 400
                brakeTorque = 1200
                rotorSpoolTime = 150
                rotationMatch = 0.009
                efficiency = 0.75
                baseResourceConsumptionRate = 0.06
                referenceConsumptionVelocity = 460
                RESOURCE { name = ElectricCharge
                    rate = 1 }
                mainAxis = Y
            }
            MODULE
            {
                name = ModuleResourceAutoShiftState
                affectedResourceName = ElectricCharge
                affectedModuleName = ModuleRoboticServoRotor
                resourceShutOffStartUpUsePercent = true
                resourceShutOffPercent = 0
                resourceStartUpPercent = 5
            }
        }
        PART
        {
            name = demoRotorEngine
            mass = 0.3
            node_stack_bottom = 0, -0.5, 0, 0, -1, 0, 1
            node_stack_top = 0, 0.5, 0, 0, 1, 0, 1
            RESOURCE
            {
                name = LiquidFuel
                amount = {{Num(fuel)}}
                maxAmount = 50
                flowMode = ALL_VESSEL
            }
            RESOURCE
            {
                name = IntakeAir
                amount = {{Num(air)}}
                maxAmount = 50
                flowMode = ALL_VESSEL
            }
            MODULE
            {
                name = ModuleRoboticServoRotor
                servoTransformName = TopJoint
                servoAttachNodes = top
                traverseVelocityLimits = 0, 460
                rpmLimit = 460
                maxMotorOutput = 20
                brakeTorque = 450
                rotorSpoolTime = 150
                rotationMatch = 0.009
                efficiency = 0.4
                RESOURCE { name = LiquidFuel
                    rate = 0.01
                    FlowMode = STAGE_STACK_FLOW_BALANCE }
                RESOURCE { name = IntakeAir
                    rate = 0.5 }
                mainAxis = Y
            }
        }
        PART
        {
            name = demoBlade
            mass = 0.05
            MODULE
            {
                name = ModuleControlSurface
                deflectionLiftCoeff = 0.004
                ctrlSurfaceRange = 15
                ctrlSurfaceArea = 1
                actuatorSpeed = 30
                transformDir = Y
                displaceVelocity = True
            }
        }
        """;

    private static string Num(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static string CraftText(string rotorPart, bool blades = true, bool rotor = true)
    {
        var text = $$"""
            ship = Spinner
            version = periapsis-test
            type = VAB

            PART
            {
                part = flightPod_1
                pos = 0,-1,0
                rot = 0,0,0,1
                link = {{rotorPart}}_2
            }
            """;
        if (rotor)
        {
            text += $$"""

                PART
                {
                    part = {{rotorPart}}_2
                    pos = 0,0,0
                    rot = 0,0,0,1
                    link = demoBlade_3
                    link = demoBlade_4
                    link = demoBlade_5
                    link = demoBlade_6
                }
                """;
        }
        if (blades)
        {
            var places = new[] { "2,0.3,0", "-2,0.3,0", "0,0.3,2", "0,0.3,-2" };
            for (var i = 0; i < 4; i++)
            {
                text += $$"""

                    PART
                    {
                        part = demoBlade_{{3 + i}}
                        pos = {{places[i]}}
                        rot = 0,0,0,1
                    }
                    """;
            }
        }
        return text;
    }

    private static IReadOnlyDictionary<string, RoboticJointGeometry> Geometry() => new Dictionary<string, RoboticJointGeometry>(StringComparer.Ordinal)
    {
        ["demoRotor"] = Rotor0("demoRotor"),
        ["demoRotorEngine"] = Rotor0("demoRotorEngine"),
    };

    private static RoboticJointGeometry Rotor0(string name) => new()
    {
        PartName = name,
        Pivot = new RoboticVector(0, 0, 0),
        Axis = new RoboticVector(0, 1, 0),
        MovingBoxes = new[] { new RoboticBox(new RoboticVector(-0.3, 0, -0.3), new RoboticVector(0.3, 0.5, 0.3)) },
    };

    private static DemoFreePlaySession Create(bool air, string rotorPart = "demoRotor", double heightMetres = 500, double charge = 100, double fuel = 50, double intakeAir = 50, bool blades = true, bool rotor = true, bool geometry = true)
    {
        var catalogue = PartCatalogue.FromText(Parts(charge, fuel, intakeAir));
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(Resources));
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-453-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "spinner.craft");
        System.IO.File.WriteAllText(craftPath, CraftText(rotorPart, blades, rotor));
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: air ? BodyWithAir : Body, spawnOnPad: false, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities, physicsConfig: PhysicsConfig.Parse(Cfg));
        if (geometry)
            s.RoboticGeometryByPartName = Geometry();
        s.StabilityAssistEnabled = false;
        var position = new Vec3(600_000.0 + heightMetres, 0, 0);
        s.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600), s.UniversalTime, s.PrimaryInventory?.TotalMassKg ?? 800));
        // The nose (assembly +Y, the rotor's axis) points up.
        s.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        return s;
    }

    private static string RotorId(string rotorPart) => rotorPart + "_2";

    private static void Spin(DemoFreePlaySession s, double rpm, string id = Rotor, double pitch = double.NaN)
    {
        Assert.Null(s.ChangeServoSettings(P, id, r => r with { Target = rpm, Pitch = double.IsNaN(pitch) ? r.Pitch : pitch }));
    }

    /// <summary>Puts the rotor at <paramref name="rpm"/> at once (a state written as a save would).</summary>
    private static void SetSpin(DemoFreePlaySession s, double rpm, string id = Rotor)
    {
        s.TryGetServoState(P, id, out var state, out _);
        var map = new Dictionary<string, ServoState>(s.World.Vessels[P].ServoStates ?? new Dictionary<string, ServoState>(), StringComparer.Ordinal)
        {
            [id] = state with { Omega = rpm * RotorConstants.RpmToRadPerSecond },
        };
        s.World.SetServoStates(P, map);
    }

    private static RotorInfo Info(DemoFreePlaySession s, string id = Rotor) => s.GetRotorInfo(P, id)!.Value;

    private static double Radial(DemoFreePlaySession s)
    {
        var phys = s.PrimaryPhysics!.Value;
        var vRel = phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, 21600);
        return Vec3.Dot(vRel, phys.Position.Normalized);
    }

    private static double Fuel(DemoFreePlaySession s, string name) =>
        s.World.Vessels[P].Inventory!.Tanks.Where(t => t.Definition.Name == name).Sum(t => t.Amount);

    // ── Spin and lift ─────────────────────────────────────────────────────────────────

    [Fact]
    public void A_rotor_spins_up_to_its_target_at_the_spool_rate_and_down_again_with_the_motor_off()
    {
        var s = Create(air: false);
        Spin(s, 300);
        var seconds = 0.0;
        while (Info(s).Rpm < 0.9 * 300 && seconds < 20)
        {
            s.Step(0.02);
            seconds += 0.02;
        }
        // 90 % of 300 rpm at 150 rpm per second: 1.8 s (the rotor's inertia is small against the motor).
        Assert.Equal(0.9 * 300.0 / 150.0, seconds, 0.08);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        Assert.Equal(300.0, Info(s).Rpm, 1e-6);
        Assert.Equal(4, Info(s).Blades);
        // With the motor off the rotor coasts (no air here: it keeps its spin); the brake stops it at once.
        Assert.Null(s.ChangeServoSettings(P, Rotor, r => r with { MotorOn = false }));
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        Assert.Equal(300.0, Info(s).Rpm, 1e-6);
        Assert.Null(s.ExecuteAction(P, Rotor, DemoFreePlaySession.ActionServoToggleLock));
        s.Step(0.02);
        s.Step(0.02);
        Assert.Equal(0.0, Info(s).Rpm, 1e-9);
        Assert.True(Info(s).Braked);
        // Releasing the brake and engaging the motor spins it again.
        Assert.Null(s.ExecuteAction(P, Rotor, DemoFreePlaySession.ActionServoToggleLock));
        Assert.Null(s.ExecuteAction(P, Rotor, DemoFreePlaySession.ActionServoMoveToTarget));
        for (var i = 0; i < 200; i++)
            s.Step(0.02);
        Assert.Equal(300.0, Info(s).Rpm, 1e-6);
    }

    [Fact]
    public void Blades_in_still_air_make_thrust_along_the_axis_that_goes_as_the_spin_squared_and_lift_the_craft()
    {
        var s = Create(air: true);
        Spin(s, 300);
        SetSpin(s, 300);
        s.Step(0.02);
        Assert.Equal(4, Info(s).Blades);
        var thrust300 = Info(s).Thrust;
        Assert.True(thrust300 > 0.0, $"thrust {thrust300}");
        Assert.True(Info(s).AxisTorque < 0.0, "the blades resist the spin");
        Assert.NotNull(s.RotorAeroForStep);

        var s150 = Create(air: true);
        Spin(s150, 150);
        SetSpin(s150, 150);
        s150.Step(0.02);
        var thrust150 = Info(s150).Thrust;
        Assert.InRange(thrust300 / thrust150, 3.9, 4.1);

        // At full spin and full pitch the four blades out-lift the 0.9 t craft's weight: it rises (until the inflow of its own climb takes the thrust back down to its weight: a rotor's hover).
        var climb = Create(air: true);
        Spin(climb, 460, pitch: 1.0);
        var top = 0.0;
        var peak = 0.0;
        var thrustMax = 0.0;
        for (var i = 0; i < 600; i++)
        {
            climb.Step(0.02);
            top = System.Math.Max(top, Radial(climb));
            peak = System.Math.Max(peak, climb.PrimaryPhysics!.Value.Position.Magnitude - 600_000.0);
            thrustMax = System.Math.Max(thrustMax, Info(climb).Thrust);
            if (i % 50 == 0)
                _output.WriteLine($"t={i * 0.02:0.0} rpm {Info(climb).Rpm:0} thrust {Info(climb).Thrust:0} radial {Radial(climb):0.00} altitude {climb.PrimaryPhysics!.Value.Position.Magnitude - 600_000.0:0.00} landed {climb.IsLanded}");
        }
        var weight = climb.PrimaryInventory!.TotalMassKg * 9.8;
        Assert.True(thrustMax > weight, $"thrust {thrustMax} against weight {weight}");
        // The craft falls while the rotor spins up (3 s), then the thrust catches it and carries it up: after 12 s it climbs at several m/s.
        Assert.True(Radial(climb) > 2.0, $"radial speed {Radial(climb)} m/s (best {top}, peak altitude {peak})");
    }

    [Fact]
    public void The_pitch_setting_scales_the_thrust_and_a_reversed_pitch_pushes_down()
    {
        double Thrust(double pitch)
        {
            var s = Create(air: true);
            Spin(s, 300, pitch: pitch);
            SetSpin(s, 300);
            s.Step(0.02);
            return Info(s).Thrust;
        }
        var half = Thrust(0.5);
        var full = Thrust(1.0);
        Assert.True(full > 1.8 * half && full < 2.2 * half, $"{half} {full}");
        Assert.True(Thrust(-0.5) < 0.0);
        // The pitch actions move the setting by the step.
        var s2 = Create(air: true);
        Assert.Null(s2.ExecuteAction(P, Rotor, DemoFreePlaySession.ActionRotorPitchUp));
        s2.TryGetServoState(P, Rotor, out var state, out _);
        Assert.Equal(RotorConstants.DefaultPitch + DemoFreePlaySession.RotorPitchActionStep, state.Settings.Pitch!.Value, 1e-12);
        Assert.Contains(s2.GetAvailableActions(P, Rotor).Select(a => a.ActionId), id => id == DemoFreePlaySession.ActionRotorPitchDown);
    }

    // ── The base ──────────────────────────────────────────────────────────────────────

    private static (Vec3 L, Vec3 H) Momentum(DemoFreePlaySession s)
    {
        var parts = s.World.Vessels[P].AssemblyParts!;
        var mass = parts.Sum(p => p.MassKg ?? 0);
        var com = parts.Aggregate(Vec3.Zero, (sum, p) => sum + p.MassPoint * (p.MassKg ?? 0)) / mass;
        var inertia = parts.Sum(p => (p.MassKg ?? 0) * (p.MassPoint - com).SqrMagnitude);
        // The rotor's inertia about its axis through its origin: four 50 kg blades 2 m out, and the hub 1/2 m r^2 (200 kg, r = 0.25).
        const double rotorInertia = 4 * 50.0 * 4.0 + 0.5 * 200.0 * 0.25 * 0.25;
        var omega = Info(s).Rpm * RotorConstants.RpmToRadPerSecond;
        var h = CraftAssembly.AssemblyAxialToBody(Vec3.UnitY * (rotorInertia * omega));
        return (s.EffectiveAttitude.Rotate(s.AngularVelocity * inertia + h), h);
    }

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(0.2, 0.1, 0.0)]
    public void A_spinning_up_rotor_turns_the_base_the_other_way_and_the_vessels_angular_momentum_is_conserved_with_the_precession(double wx, double wy, double wz)
    {
        var s = Create(air: false, heightMetres: 20_000);
        // The gyroscopic term is off in the game (the stock rotors measure 0.01 against 0.10); this test turns it on: the whole balance, precession included, conserves the inertial angular momentum.
        s.RotorGyroscopic = true;
        s.SetPrimaryAngularVelocity(new Vec3(wx, wy, wz));
        Spin(s, 300);
        var (l0, _) = Momentum(s);
        var scale = System.Math.Max(l0.Magnitude, 1.0);
        var drift = 0.0;
        var h300 = 0.0;
        for (var i = 0; i < 400; i++)
        {
            s.Step(0.02);
            var (l, h) = Momentum(s);
            scale = System.Math.Max(scale, System.Math.Max(l.Magnitude, h.Magnitude));
            drift = System.Math.Max(drift, (l - l0).Magnitude);
            h300 = h.Magnitude;
            // The base is pushed against the rotor while it speeds up.
            if (i == 20 && wx == 0.0)
                Assert.True(Vec3.Dot(s.AngularVelocity, h) < 0.0, "the base turns against the rotor");
        }
        Assert.True(h300 > 10_000.0, $"the rotor carries momentum: {h300}");
        Assert.True(drift / scale < 1e-9, $"drift {drift} of {scale} = {drift / scale}");
        Assert.Equal(300.0, Info(s).Rpm, 1e-6);
    }

    [Fact]
    public void A_craft_with_blades_and_no_rotor_or_a_rotor_nobody_recognises_never_builds_a_rotor_set_and_a_stopped_rotor_holds_its_blades_at_the_pitch()
    {
        // Blades with no rotor, and a rotor whose model geometry is missing (no install): the blades stay the plain lifting surfaces of the stock craft, bit for bit the same two runs.
        var noRotor = Create(air: true, rotor: false);
        var noGeometry = Create(air: true, geometry: false);
        for (var i = 0; i < 50; i++)
        {
            noRotor.Step(0.02);
            noGeometry.Step(0.02);
        }
        Assert.Null(noRotor.RotorAeroForStep);
        Assert.Null(noGeometry.RotorAeroForStep);
        Assert.Null(noRotor.GetRotorInfo(P, Rotor));
        Assert.Null(noGeometry.GetRotorInfo(P, Rotor));

        // A stopped rotor still holds its blades at the pitch, and its rotor aero set is built every physics step.
        var s = Create(air: true);
        s.Step(0.02);
        Assert.NotNull(s.RotorAeroForStep);
        Assert.Single(s.RotorAeroForStep!.Rotors);
        Assert.Equal(0.0, s.RotorAeroForStep.Rotors[0].Omega, 1e-15);
        Assert.Equal(RotorConstants.DefaultPitch, s.RotorAeroForStep.Rotors[0].PitchFraction, 1e-12);
        Assert.Equal(4, s.RotorAeroForStep.Rotors[0].BladeIds.Count);
    }

    // ── Charge, fuel and air ──────────────────────────────────────────────────────────

    [Fact]
    public void A_motor_draws_charge_while_it_spins_nothing_at_rest_and_stops_when_the_pool_runs_dry()
    {
        var s = Create(air: false);
        s.Step(0.02);
        Assert.Equal(0.0, s.LastServoDrawRate, 1e-12);
        Spin(s, 460);
        for (var i = 0; i < 400; i++)
            s.Step(0.02);
        Assert.Equal(460.0, Info(s).Rpm, 1e-6);
        // 460 rpm at the reference speed: rate / efficiency plus the base rate, at the share of the load (no air: the drive holds the spin with no torque).
        var spec = s.ServoParts.TryGetRotor("demoRotor", out var part) ? part.Spec : throw new InvalidOperationException();
        Assert.Equal(spec.ElectricChargeRate(460.0) * RotorConstants.IdleDrawShare, s.LastServoDrawRate, 1e-9);
        Assert.Equal(s.LastServoDrawRate, Info(s).EcPerSecond, 1e-12);
        var before = s.PrimaryInventory!.PoolElectricCharge;
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        Assert.True(s.PrimaryInventory!.PoolElectricCharge < before, "the pool paid for it");

        // A pool that is empty cuts the motor (the auto-shift rule); the rotor then does not spin.
        var dry = Create(air: false, charge: 0.0);
        Spin(dry, 460);
        for (var i = 0; i < 100; i++)
            dry.Step(0.02);
        Assert.Equal(0.0, Info(dry).Rpm, 1e-12);
        Assert.True(Info(dry).PowerCut);
    }

    [Fact]
    public void A_rotor_engine_burns_fuel_and_intake_air_at_its_output_and_throttles_down_when_either_is_short()
    {
        var s = Create(air: true, rotorPart: "demoRotorEngine", heightMetres: 100);
        var id = RotorId("demoRotorEngine");
        Assert.True(RotorDynamics.IsEngine(s.ServoParts.TryGetRotor("demoRotorEngine", out var part) ? part.Spec : throw new InvalidOperationException()));
        Spin(s, 300, id);
        var fuel0 = Fuel(s, "LiquidFuel");
        var air0 = Fuel(s, "IntakeAir");
        var expectedFuel = 0.0;
        var expectedAir = 0.0;
        for (var i = 0; i < 300; i++)
        {
            s.Step(0.02);
            var info = Info(s, id);
            expectedFuel += 0.01 * info.Output * 0.02;
            expectedAir += 0.5 * info.Output * 0.02;
        }
        Assert.True(Info(s, id).Rpm > 100.0, $"the engine spins: {Info(s, id).Rpm}");
        Assert.True(expectedFuel > 0.0);
        // The fuel and the air it took are the configured rate times its output, to rounding.
        Assert.Equal(expectedFuel, fuel0 - Fuel(s, "LiquidFuel"), 1e-9);
        Assert.Equal(expectedAir, air0 - Fuel(s, "IntakeAir"), 1e-9);

        // Short of air the output falls: with no air at all the motor cannot run and the rotor does not turn.
        var starved = Create(air: true, rotorPart: "demoRotorEngine", heightMetres: 100, intakeAir: 0.0);
        Spin(starved, 300, id);
        for (var i = 0; i < 100; i++)
            starved.Step(0.02);
        // (The blades may free-wheel a hair in the air the falling craft makes: a few millionths of a rpm.)
        Assert.True(System.Math.Abs(Info(starved, id).Rpm) < 0.01, $"{Info(starved, id).Rpm} rpm");
        Assert.True(Info(starved, id).Starved);
        // A little air: it runs until it is used up, then the output falls to nothing and the spin decays.
        var thin = Create(air: true, rotorPart: "demoRotorEngine", heightMetres: 100, intakeAir: 0.005);
        Spin(thin, 300, id);
        for (var i = 0; i < 600; i++)
            thin.Step(0.02);
        Assert.True(Fuel(thin, "IntakeAir") < 1e-4, $"{Fuel(thin, "IntakeAir")} units of air left");
        Assert.True(Info(thin, id).Starved);
        Assert.True(Info(thin, id).Rpm < 300.0);
    }

    // ── Save and resume, rails ────────────────────────────────────────────────────────

    [Fact]
    public void A_rotor_saved_in_mid_spin_resumes_to_the_bit_and_a_step_on_rails_goes_to_the_target()
    {
        var straight = Create(air: true);
        var resumed = Create(air: true);
        foreach (var s in new[] { straight, resumed })
            Spin(s, 400);
        for (var i = 0; i < 100; i++)
        {
            straight.Step(0.02);
            resumed.Step(0.02);
        }
        // Through the flight save's own codec, in the middle of the spool.
        var states = resumed.World.Vessels[P].ServoStates!;
        Assert.True(states[Rotor].Omega > 1.0);
        var node = RoboticModuleCodec.WriteStates(states)!;
        resumed.World.SetServoStates(P, RoboticModuleCodec.ReadStates(node)!);
        for (var i = 0; i < 100; i++)
        {
            straight.Step(0.02);
            resumed.Step(0.02);
        }
        straight.TryGetServoState(P, Rotor, out var a, out _);
        resumed.TryGetServoState(P, Rotor, out var b, out _);
        Assert.Equal(a, b);
        Assert.Equal(straight.PrimaryPhysics!.Value.Position, resumed.PrimaryPhysics!.Value.Position);

        // On rails (warp) no air is sampled and the rotor goes to its target at the spool rate.
        var rails = Create(air: false);
        Spin(rails, 460);
        rails.Step(5.0, 100.0);
        Assert.Equal(460.0, Info(rails).Rpm, 1e-6);
        Assert.Null(rails.RotorAeroForStep);
    }

    // ── plan 463: the stick steers a rotor's blades ───────────────────────────────────

    [Fact]
    public void The_stick_steers_the_blades_of_a_turning_rotor_through_the_control_law_and_with_the_stick_centred_nothing_moves()
    {
        double Tilt(double stick)
        {
            var s = Create(air: true, heightMetres: 2000);
            // The test pod has no command module: the sandbox flag gives it control authority.
            s.UnlimitedPropellant = true;
            Spin(s, 300, pitch: 0.5);
            SetSpin(s, 300);
            for (var i = 0; i < 100; i++)
            {
                // The stick is consumed by each step: held means set again before every one.
                s.SetControls(s.CurrentControls with { PitchRate = stick });
                s.Step(0.02);
            }
            _output.WriteLine($"stick {stick}: readout {s.RotorSteeringReadout.Command} / {s.RotorSteeringReadout.AuthorityNewtonMetres}, omega {s.AngularVelocity}, assist {s.StabilityAssistEnabled}, controls {s.CurrentControls}, dynamics {s.AttitudeDynamicsActive}, surfaces {s.ControlSurfaceReadout}");
            // The rate across the rotor's axis (the body's Z here): the spin about the axis is the motor's reaction, steady in both runs.
            var w = s.AngularVelocity;
            return System.Math.Sqrt(w.X * w.X + w.Y * w.Y);
        }
        var centred = Tilt(0.0);
        var pushed = Tilt(1.0);
        _output.WriteLine($"centred {centred}, pushed {pushed}");
        Assert.True(centred < 1e-3, $"centred {centred} rad/s");
        Assert.True(pushed > 0.5, $"pushed {pushed} rad/s across the axis");
    }

    // ── plan 463: a rotor engine on rails ─────────────────────────────────────────────

    [Fact]
    public void A_running_rotor_engine_on_rails_keeps_its_spin_and_burns_what_it_was_burning_and_falls_to_rest_when_the_tank_runs_dry()
    {
        var s = Create(air: true, rotorPart: "demoRotorEngine", heightMetres: 100);
        var id = RotorId("demoRotorEngine");
        Spin(s, 300, id);
        for (var i = 0; i < 300; i++)
            s.Step(0.02);
        var before = Info(s, id);
        Assert.True(before.Rpm > 100.0 && before.Output > 0.0, $"{before.Rpm} rpm, output {before.Output}");
        var fuel0 = Fuel(s, "LiquidFuel");
        var air0 = Fuel(s, "IntakeAir");
        // 10 s of warp (0.1 s step at 100x): no air is sampled, the spin holds and the burn goes on at the last output.
        s.Step(0.1, 100.0);
        var after = Info(s, id);
        Assert.Equal(before.Rpm, after.Rpm, 1e-6);
        Assert.False(after.Starved);
        Assert.Equal(0.01 * before.Output * 10.0, fuel0 - Fuel(s, "LiquidFuel"), 1e-9);
        Assert.Equal(0.5 * before.Output * 10.0, air0 - Fuel(s, "IntakeAir"), 1e-9);

        // A tank that cannot last the warp: the spin holds for as long as the fuel does and falls to rest for the rest of it.
        var dry = Create(air: true, rotorPart: "demoRotorEngine", heightMetres: 100, fuel: 0.2);
        Spin(dry, 300, id);
        for (var i = 0; i < 300; i++)
            dry.Step(0.02);
        var dryBefore = Info(dry, id);
        Assert.True(dryBefore.Rpm > 100.0, $"{dryBefore.Rpm}");
        dry.Step(0.1, 1000.0);
        Assert.True(Fuel(dry, "LiquidFuel") < 1e-9, $"{Fuel(dry, "LiquidFuel")}");
        Assert.True(Info(dry, id).Starved);
        Assert.True(System.Math.Abs(Info(dry, id).Rpm) < 1e-6, $"{Info(dry, id).Rpm} rpm");
    }
}

