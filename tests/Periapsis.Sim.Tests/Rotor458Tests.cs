// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Robotics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Robotics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// plan 458, robotics step 6, without an install: the spin of a rotor (spool, torque limit, brake, drag), the momentum it exchanges with the base, the blades' mean force over a revolution against
/// closed forms, the link velocity in the aero flow rule, the save form of a spinning rotor.
/// </summary>
public class Rotor458Tests
{
    // ── The rotor's spin ──────────────────────────────────────────────────────────────

    private static RoboticServoSpec RotorSpec(double maxMotor = 400, double brake = 1200, double spool = 150) => new()
    {
        ModuleName = "ModuleRoboticServoRotor",
        Kind = RoboticKind.Rotor,
        TraverseMax = 460,
        RpmLimit = 460,
        MaxMotorOutput = maxMotor,
        BrakeTorque = brake,
        RotorSpoolTime = spool,
        RotationMatch = 0.009,
        Efficiency = 0.75,
        BaseResourceConsumptionRate = 0.06,
        ReferenceConsumptionVelocity = 460,
        Resources = new[] { new RoboticResourceRow("RESOURCE", "ElectricCharge", 1.0, null) },
    };

    private static (double Seconds, double Omega) SpoolTo(double fraction, RoboticServoSpec spec, double inertia, double targetRpm = 460, double dt = 0.01)
    {
        var settings = new RoboticSettings { Target = targetRpm };
        var drive = RotorDynamics.DriveOf(spec, settings);
        var target = RotorDynamics.TargetOmega(spec, settings);
        double omega = 0, angle = 0;
        for (var i = 1; i <= 20000; i++)
        {
            var r = RotorDynamics.Step(omega, angle, inertia, drive, target, motorActive: true, brakeOn: false, aeroTorque: 0.0, supply: 1.0, dt);
            omega = r.Omega;
            angle = r.Angle;
            if (omega >= fraction * target)
                return (i * dt, omega);
        }
        return (double.PositiveInfinity, omega);
    }

    [Fact]
    public void The_spool_follows_the_documented_law_a_rise_at_the_spool_rate_until_the_torque_gives_out()
    {
        // rotorSpoolTime 150 read as rpm per second [H]: 460 rpm in 3.07 s, so 90 % at 0.9 x 460 / 150 = 2.76 s.
        var (t90, _) = SpoolTo(0.9, RotorSpec(), inertia: 600.0);
        Assert.Equal(0.9 * 460.0 / 150.0, t90, 0.03);

        // A weak motor against a heavy rotor is torque limited: a = tau / I = 20 kN m / 2000 kg m^2 = 10 rad/s^2 (below the spool rate's 15.7), 90 % at 0.9 x 48.17 / 10 s.
        var (tTorque, _) = SpoolTo(0.9, RotorSpec(maxMotor: 20), inertia: 2000.0);
        Assert.Equal(0.9 * 460.0 * System.Math.PI / 30.0 / 10.0, tTorque, 0.03);

        // The torque share the player sets scales it: half the torque, twice the time.
        var half = RotorDynamics.DriveOf(RotorSpec(maxMotor: 20), new RoboticSettings { TorqueLimit = 0.5 });
        Assert.Equal(10000.0, half.MaxTorque, 1e-9);
    }

    [Fact]
    public void The_spin_reaches_the_target_and_holds_it_with_no_creeping_and_a_big_rails_step_reaches_it_too()
    {
        var spec = RotorSpec();
        var drive = RotorDynamics.DriveOf(spec, new RoboticSettings { Target = 300 });
        var target = RotorDynamics.TargetOmega(spec, new RoboticSettings { Target = 300 });
        double omega = 0, angle = 0;
        for (var i = 0; i < 1000; i++)
        {
            var r = RotorDynamics.Step(omega, angle, 600.0, drive, target, true, false, 0.0, 1.0, 0.01);
            omega = r.Omega;
            angle = r.Angle;
        }
        Assert.Equal(target, omega, 1e-9);
        Assert.InRange(angle, 0.0, 2.0 * System.Math.PI);
        // A reversed rotor spins the other way to the same speed.
        var back = RotorDynamics.TargetOmega(spec, new RoboticSettings { Target = 300, Inverted = true });
        Assert.Equal(-target, back, 1e-12);

        // A big step on rails goes to the target or to rest at the spool rate.
        var railsDrive = RotorDynamics.DriveOf(spec, new RoboticSettings { Target = 460 });
        var railsTarget = RotorDynamics.TargetOmega(spec, new RoboticSettings { Target = 460 });
        Assert.Equal(railsTarget, RotorDynamics.StepOnRails(0.0, 0.0, railsDrive, railsTarget, true, false, 10.0).Omega, 1e-9);
        var partial = RotorDynamics.StepOnRails(0.0, 0.0, railsDrive, railsTarget, true, false, 1.0).Omega;
        Assert.Equal(railsDrive.SpoolAcceleration, partial, 1e-9);
        Assert.Equal(0.0, RotorDynamics.StepOnRails(railsTarget, 0.0, railsDrive, railsTarget, false, false, 10.0).Omega, 1e-9);
        Assert.Equal(0.0, RotorDynamics.StepOnRails(railsTarget, 0.0, railsDrive, railsTarget, true, true, 10.0).Omega, 1e-9);
    }

    [Fact]
    public void The_brake_stops_a_rotor_at_the_analytic_time_never_reverses_it_and_holds_it()
    {
        var spec = RotorSpec(brake: 5.0);
        var drive = RotorDynamics.DriveOf(spec, new RoboticSettings());
        const double inertia = 500.0;
        var omega = 40.0;
        var t = 0.0;
        const double dt = 0.001;
        while (omega > 0.0 && t < 20.0)
        {
            var r = RotorDynamics.Step(omega, 0.0, inertia, drive, 0.0, motorActive: false, brakeOn: true, aeroTorque: 0.0, supply: 1.0, dt);
            Assert.True(r.Omega >= 0.0, "the brake never reverses the rotor");
            Assert.True(r.BrakeTorque <= drive.BrakeTorque + 1e-9);
            omega = r.Omega;
            t += dt;
        }
        // I w / tau_brake = 500 x 40 / 5000 = 4 s.
        Assert.Equal(4.0, t, 0.002);
        for (var i = 0; i < 1000; i++)
            Assert.Equal(0.0, RotorDynamics.Step(0.0, 0.0, inertia, drive, 0.0, false, true, 0.0, 1.0, dt).Omega, 1e-15);
    }

    [Fact]
    public void A_motor_holds_its_speed_against_the_blades_drag_and_a_weak_one_settles_where_the_torque_meets_the_drag()
    {
        // The blades' drag torque is -c w |w|; the sampler's reading is fed back every step.
        const double c = 0.5, inertia = 400.0;
        var strong = RotorSpec(maxMotor: 400);
        var settings = new RoboticSettings { Target = 400 };
        var drive = RotorDynamics.DriveOf(strong, settings);
        var target = RotorDynamics.TargetOmega(strong, settings);
        double omega = 0, angle = 0, motorAtEnd = 0;
        for (var i = 0; i < 3000; i++)
        {
            var r = RotorDynamics.Step(omega, angle, inertia, drive, target, true, false, -c * omega * System.Math.Abs(omega), 1.0, 0.01);
            omega = r.Omega;
            angle = r.Angle;
            motorAtEnd = r.MotorTorque;
        }
        Assert.Equal(target, omega, 1e-9);
        Assert.Equal(c * target * target, motorAtEnd, 1e-3);

        // A motor too weak for the drag settles where its torque meets it, tau = c w^2: 5 kN m against c = 6 holds sqrt(5000 / 6) = 28.9 rad/s, short of the 41.9 asked for.
        const double heavyDrag = 6.0;
        var weak = RotorSpec(maxMotor: 5);
        var weakDrive = RotorDynamics.DriveOf(weak, settings);
        omega = 0;
        for (var i = 0; i < 20000; i++)
            omega = RotorDynamics.Step(omega, 0.0, inertia, weakDrive, target, true, false, -heavyDrag * omega * System.Math.Abs(omega), 1.0, 0.01).Omega;
        Assert.Equal(System.Math.Sqrt(5000.0 / heavyDrag), omega, 0.05);
        Assert.True(omega < target);
    }

    [Theory]
    [InlineData(0.001)]
    [InlineData(1.0)]
    public void The_implicit_drag_never_flips_the_sign_or_gains_energy_at_any_step_size(double dt)
    {
        // A coasting rotor under drag decays monotonically to rest and never passes through it, however big the step.
        double omega = 30.0;
        var energy = 0.5 * 20.0 * omega * omega;
        for (var i = 0; i < 4000; i++)
        {
            var r = RotorDynamics.Step(omega, 0.0, 20.0, RotorDynamics.DriveOf(RotorSpec(), new RoboticSettings()), 0.0, false, false, -2.0 * omega * System.Math.Abs(omega), 1.0, dt);
            Assert.True(r.Omega >= 0.0 && r.Omega <= omega + 1e-15, $"step {i}: {omega} -> {r.Omega}");
            omega = r.Omega;
            var next = 0.5 * 20.0 * omega * omega;
            Assert.True(next <= energy * (1.0 + 1e-12));
            energy = next;
        }
    }

    [Fact]
    public void A_motor_draws_the_servo_formula_at_its_rpm_between_the_idle_share_and_all_of_it()
    {
        var spec = RotorSpec();
        var rpm460 = 460.0 * RotorConstants.RpmToRadPerSecond;
        Assert.Equal(spec.ElectricChargeRate(460.0), RotorDynamics.ElectricChargeRate(spec, rpm460, 1.0, true), 1e-12);
        Assert.Equal(spec.ElectricChargeRate(460.0) * RotorConstants.IdleDrawShare, RotorDynamics.ElectricChargeRate(spec, rpm460, 0.0, true), 1e-12);
        Assert.Equal(0.0, RotorDynamics.ElectricChargeRate(spec, rpm460, 1.0, false), 1e-15);
        Assert.Equal(0.0, RotorDynamics.ElectricChargeRate(spec, 0.0, 1.0, true), 1e-15);
        // A rotor engine's module has no charge row, so it draws nothing, and it is one by its fuel and air rows.
        var engine = RotorSpec();
        Assert.False(RotorDynamics.IsEngine(engine));
    }

    // ── The base ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_closed_system_rotor_gives_the_base_the_opposite_torque_and_the_momentum_is_conserved_to_1e_9()
    {
        const double vesselInertia = 3000.0, rotorInertia = 600.0, dt = 0.02;
        var spec = RotorSpec();
        var settings = new RoboticSettings { Target = 300 };
        var drive = RotorDynamics.DriveOf(spec, settings);
        var target = RotorDynamics.TargetOmega(spec, settings);
        var axis = new Vec3(0.3, 0.5, 0.8).Normalized;
        double omega = 0, angle = 0;
        var w = Vec3.Zero;
        var l0 = Vec3.Zero;
        for (var i = 0; i < 300; i++)
        {
            var before = axis * (rotorInertia * omega);
            var r = RotorDynamics.Step(omega, angle, rotorInertia, drive, target, true, false, 0.0, 1.0, dt);
            var after = axis * (rotorInertia * r.Omega);
            var wBefore = w;
            w = RotorReaction.Apply(w, before, after, vesselInertia, dt);
            omega = r.Omega;
            angle = r.Angle;
            if (i == 0)
            {
                // The reaction torque on the base is minus the motor's: I dw / dt = -tau, along the axis.
                Assert.Equal(-r.MotorTorque, vesselInertia * Vec3.Dot(w - wBefore, axis) / dt, 1e-9);
            }
            // The momentum I w + I_r omega a, in the body frame, with nothing outside: equal to its start (zero), the base's w parallel to the axis.
            var total = w * vesselInertia + axis * (rotorInertia * omega);
            Assert.True(total.Magnitude < 1e-9, $"step {i}: {total.Magnitude}");
        }
        Assert.Equal(target, omega, 1e-9);
        Assert.True(Vec3.Dot(w, axis) < 0, "the base turns against the rotor");
    }

    [Fact]
    public void A_turning_base_precesses_the_rotor_momentum_and_the_inertial_angular_momentum_is_kept_to_1e_9()
    {
        const double vesselInertia = 2000.0, dt = 0.02;
        var h = new Vec3(0, 0, 8000.0);
        var w = new Vec3(0.3, 0.0, 0.05);
        // The first-order gyroscopic term I dw/dt = H x w (small step).
        var small = RotorReaction.Apply(w, h, h, vesselInertia, 1e-5);
        var expected = w + Vec3.Cross(h, w) / vesselInertia * 1e-5;
        Assert.True((small - expected).Magnitude < 1e-9, $"{small} vs {expected}");

        // The body is turned by w' over every step (the attitude integrator's own rotation): the inertial L = O (I w + H) is the same at the end of 500 steps, the rotor's own momentum changing too.
        var orientation = new Quat(0.1, 0.2, 0.3, 0.9).Normalized;
        var l0 = orientation.Rotate(w * vesselInertia + h);
        var scale = l0.Magnitude;
        var drift = 0.0;
        for (var i = 0; i < 500; i++)
        {
            var after = h * (1.0 + 0.001 * System.Math.Sin(i * 0.1)) + new Vec3(0, 5.0 * System.Math.Cos(i * 0.07), 0);
            w = RotorReaction.Apply(w, h, after, vesselInertia, dt);
            orientation = (orientation * Quat.FromAxisAngle(w, w.Magnitude * dt)).Normalized;
            h = after;
            drift = System.Math.Max(drift, (orientation.Rotate(w * vesselInertia + h) - l0).Magnitude);
        }
        Assert.True(drift / scale < 1e-9, $"{drift} of {scale}");
        // The precession is real: the base's angular velocity has turned about the rotor's axis (it was 0.3 about X).
        Assert.True(System.Math.Abs(w.X - 0.3) > 0.01, $"{w}");
    }

    [Fact]
    public void Without_the_gyroscopic_term_only_the_momentum_the_rotor_gave_up_goes_to_the_base()
    {
        const double vesselInertia = 2000.0;
        var w = new Vec3(0.3, 0.1, 0.05);
        var before = new Vec3(0, 0, 8000.0);
        var after = new Vec3(0, 0, 7000.0);
        var off = RotorReaction.Apply(w, before, after, vesselInertia, 0.02, gyroscopic: false);
        Assert.True((off - (w + new Vec3(0, 0, 1000.0 / vesselInertia))).Magnitude < 1e-15, off.ToString());
        // The game leaves the term off: the stock rotors' H T / I is 0.01 or less against the step doc's 0.10 (RotorInstall458Tests).
        Assert.False(RotorConstants.Gyroscopic);
        // With it, the same exchange plus the turn of the momentum with the base.
        var on = RotorReaction.Apply(w, before, after, vesselInertia, 0.02, gyroscopic: true);
        Assert.True((on - off).Magnitude > 1e-6);
    }

    // ── The blades ────────────────────────────────────────────────────────────────────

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

    private const double Area = 2.0, Radius = 2.0, Density = 1.225;

    private static LiftingSurfaceEntry BladeEntry(double range = 15.0) =>
        new("blade", Area, "Default", NormalAxis: 'Y', NormalSign: 1, ControlRangeDegrees: range, ControlAreaFraction: 1.0, ActuatorSpeedDegreesPerSecond: 30.0, DisplaceVelocity: true);

    /// <summary>Blades in the body frame's XY plane about the origin, normals along +Z (the rotor's axis), the part rotation identity.</summary>
    private static List<CraftAssemblyPart> Ring(int n, double firstAngle = 0.0, double radius = Radius) =>
        Enumerable.Range(0, n).Select(i =>
        {
            var a = firstAngle + 2.0 * System.Math.PI * i / n;
            return new CraftAssemblyPart("b" + i, "blade", new Pose(new Vec3(radius * System.Math.Cos(a), radius * System.Math.Sin(a), 0.0), Quat.Identity), 50.0);
        }).ToList();

    private static RotorAeroSet SetOf(IReadOnlyList<CraftAssemblyPart> blades, double omega, double pitch, int samples = RotorAeroSet.DefaultAzimuthSamples) =>
        new(new[] { new RotorBladeSet("rotor", Vec3.Zero, Vec3.UnitZ, omega, pitch, blades.Select(b => b.PartInstanceId).ToArray()) }, 0.0, samples);

    private static RotorBladeResult Sample(RotorAeroSet set, IReadOnlyList<CraftAssemblyPart> parts, Vec3 velocity)
    {
        var physics = PhysicsConfig.Parse(Cfg);
        return RotorBladeAero.Sample(set, parts, velocity, Density, physics, new Dictionary<string, LiftingSurfaceEntry> { ["blade"] = BladeEntry() }, null, Vec3.Zero);
    }

    [Fact]
    public void A_ring_with_as_many_blades_as_azimuths_is_sampled_where_it_stands_and_agrees_with_the_full_sweep_plan_472()
    {
        // 12 blades, 30 degrees apart, in a crosswind and a climb: 8 azimuths take the ring as it stands (12 samples); 16 azimuths (more than blades) sweep every blade through all 16 (192 samples).
        var ring = Ring(12);
        var wind = new Vec3(12.0, 4.0, 6.0);
        foreach (var pitch in new[] { 0.0, 0.5 })
        {
            var stands = Sample(SetOf(ring, 80.0, pitch, 8), ring, wind);
            var swept = Sample(SetOf(ring, 80.0, pitch, 16), ring, wind);
            Assert.True(swept.Force.Magnitude > 1.0);
            Assert.True((stands.Force - swept.Force).Magnitude < 0.01 * swept.Force.Magnitude + 1e-6, $"pitch {pitch}: {stands.Force} vs {swept.Force}");
            Assert.True((stands.Torque - swept.Torque).Magnitude < 0.02 * swept.Torque.Magnitude + 1e-3, $"pitch {pitch}: {stands.Torque} vs {swept.Torque}");
        }
    }

    [Fact]
    public void A_ring_of_blades_in_still_air_makes_the_closed_form_thrust_and_drag_torque_with_no_side_force()
    {
        foreach (var n in new[] { 2, 3, 4, 6 })
        {
            const double omega = 30.0, pitch = 0.5;
            var blades = Ring(n);
            var result = Sample(SetOf(blades, omega, pitch), blades, Vec3.Zero);
            // Each blade meets omega r at its lift point, at the angle of the pitch (7.5 degrees): lift = sin(d) q A, thrust = lift cos d, drag = (0.1 + sin^2 d) q A.
            var d = pitch * 15.0 * System.Math.PI / 180.0;
            var q = 0.5 * Density * omega * omega * Radius * Radius;
            var thrust = n * System.Math.Sin(d) * System.Math.Cos(d) * q * Area;
            var drag = (0.1 + System.Math.Sin(d) * System.Math.Sin(d)) * q * Area;
            var reading = result.Readings[0];
            Assert.Equal(thrust, reading.Thrust, 1e-6);
            Assert.Equal(-n * Radius * drag, reading.AxisTorque, 1e-6);
            // A ring that is symmetric has no mean force across the axis and no torque about it but the drag's.
            Assert.True(new Vec3(reading.Force.X, reading.Force.Y, 0).Magnitude < 1e-6 * thrust, $"n={n}: {reading.Force}");
            Assert.Equal(reading.AxisTorque, reading.Torque.Z, 1e-6);
            Assert.True(new Vec3(reading.Torque.X, reading.Torque.Y, 0).Magnitude < 1e-6 * thrust, $"n={n}: {reading.Torque}");
        }
    }

    [Fact]
    public void Four_8_and_16_azimuth_samples_agree_within_1_percent_in_forward_flight_and_the_blade_set_is_the_ring_per_blade()
    {
        var ring = Ring(4);
        var velocity = new Vec3(20.0, 5.0, 0.0);
        var thrusts = new List<double>();
        foreach (var k in new[] { 4, 8, 16 })
            thrusts.Add(Sample(SetOf(ring, 30.0, 0.5, k), ring, velocity).Readings[0].Thrust);
        var mean = thrusts.Average();
        Assert.All(thrusts, t => Assert.True(System.Math.Abs(t - mean) / mean < 0.01, string.Join(", ", thrusts)));
        // The forward flight adds the V^2 / 2 of the advancing and retreating blades: more than the hover thrust.
        Assert.True(thrusts[1] > Sample(SetOf(ring, 30.0, 0.5), ring, Vec3.Zero).Readings[0].Thrust);

        // One blade averaged over a revolution is the ring's per-blade mean (the blades of the ring sit on the same samples), thrust and torque both.
        var single = Ring(1);
        var one = Sample(SetOf(single, 30.0, 0.5), single, velocity).Readings[0];
        var all = Sample(SetOf(ring, 30.0, 0.5), ring, velocity).Readings[0];
        Assert.Equal(all.Thrust / 4.0, one.Thrust, 1e-9);
        Assert.Equal(all.AxisTorque / 4.0, one.AxisTorque, 1e-9);
    }

    [Fact]
    public void A_stopped_rotor_samples_its_blades_where_they_stand_as_the_ordinary_surface_path_does_at_the_pitch()
    {
        var blades = Ring(3, firstAngle: 0.4);
        var physics = PhysicsConfig.Parse(Cfg);
        var entry = BladeEntry();
        var result = Sample(SetOf(blades, 0.0, 0.5), blades, new Vec3(0, 30, 10));
        var curveSet = physics.ResolveSurfaceCurveSet(entry)!;
        var expected = Vec3.Zero;
        var expectedTorque = Vec3.Zero;
        foreach (var b in blades)
        {
            var (f, t) = VesselAeroSampler.SampleLiftingSurface(b, entry, curveSet, Quat.Identity, new Vec3(0, 30, 10), new Vec3(0, 30, 10).Magnitude, 0.0, Density, physics, 7.5 * System.Math.PI / 180.0);
            expected += f;
            expectedTorque += t;
        }
        Assert.True((result.Force - expected).Magnitude < 1e-9, $"{result.Force} vs {expected}");
        Assert.True((result.Torque - expectedTorque).Magnitude < 1e-9);
    }

    [Fact]
    public void The_link_velocity_is_added_to_the_flow_and_a_link_that_does_not_move_changes_nothing()
    {
        var physics = PhysicsConfig.Parse(Cfg);
        var entry = BladeEntry();
        var curveSet = physics.ResolveSurfaceCurveSet(entry)!;
        var part = new CraftAssemblyPart("b", "blade", new Pose(new Vec3(1.5, 0.5, 0.2), Quat.FromAxisAngle(Vec3.UnitX, 0.3)), 50.0);
        var v = new Vec3(10, -4, 25);
        var plain = VesselAeroSampler.SampleLiftingSurface(part, entry, curveSet, Quat.Identity, v, v.Magnitude, 0.4, Density, physics, 0.1, null, new Vec3(0.1, 0.2, 0.3));
        var still = VesselAeroSampler.SampleLiftingSurface(part, entry, curveSet, Quat.Identity, v, v.Magnitude, 0.4, Density, physics, 0.1, null, new Vec3(0.1, 0.2, 0.3),
            new LinkMotion(Vec3.Zero, Vec3.Zero, Vec3.Zero, 0.4 / v.Magnitude));
        // A link at rest relative to the vessel is the vessel's own flow: the same bits up to the Mach rounding.
        Assert.True((plain.Force - still.Force).Magnitude < 1e-9 * plain.Force.Magnitude, $"{plain.Force} vs {still.Force}");

        // A link turning at 10 rad/s about the axis through the origin: the blade at (1.5, 0.5, 0.2) meets omega x r on top of the vessel's velocity. Equal to a vessel flying with that velocity.
        var link = new LinkMotion(new Vec3(0, 0, 10), Vec3.Zero, Vec3.Zero, 0.0);
        var moved = VesselAeroSampler.SampleLiftingSurface(part, entry, curveSet, Quat.Identity, Vec3.Zero, 0.0, 0.0, Density, physics, 0.1, null, default, link);
        var blade = Vec3.Cross(new Vec3(0, 0, 10), part.LocalPose.Position);
        var equivalent = VesselAeroSampler.SampleLiftingSurface(part, entry, curveSet, Quat.Identity, blade, blade.Magnitude, 0.0, Density, physics, 0.1);
        Assert.True((moved.Force - equivalent.Force).Magnitude < 1e-9 * equivalent.Force.Magnitude, $"{moved.Force} vs {equivalent.Force}");
        Assert.True(moved.Force.Magnitude > 0.0, "a hovering vessel's blade works");
    }

    [Fact]
    public void A_vessel_with_no_rotor_set_samples_exactly_as_before_and_a_set_with_no_blades_changes_nothing()
    {
        var physics = PhysicsConfig.Parse(Cfg);
        var parts = Ring(3);
        var surfaces = new Dictionary<string, LiftingSurfaceEntry> { ["blade"] = BladeEntry() };
        var cubes = new Dictionary<string, PartDragCubes>();
        var v = new Vec3(0, 20, 5);
        var plain = VesselAeroSampler.Sample(Quat.Identity, v, 0.2, Density, parts, cubes, physics, liftingSurfacesByPartName: surfaces,
            dragOcclusion: new VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>()));
        var empty = VesselAeroSampler.Sample(Quat.Identity, v, 0.2, Density, parts, cubes, physics, liftingSurfacesByPartName: surfaces,
            dragOcclusion: new VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>(), Rotors: new RotorAeroSet(System.Array.Empty<RotorBladeSet>(), 0.0)));
        Assert.Equal(plain, empty);
        Assert.True(plain.NetForce.Magnitude > 0.0);
        // With the blades named by a rotor, the ordinary path leaves them to it: what the sample returns is the rotor's.
        var spinning = VesselAeroSampler.Sample(Quat.Identity, v, 0.2, Density, parts, cubes, physics, liftingSurfacesByPartName: surfaces,
            dragOcclusion: new VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>(), Rotors: SetOf(parts, 25.0, 0.5)));
        var rotorOnly = Sample(SetOf(parts, 25.0, 0.5), parts, v);
        Assert.True((spinning.NetForce - rotorOnly.Force).Magnitude < 1e-9 * rotorOnly.Force.Magnitude, $"{spinning.NetForce} vs {rotorOnly.Force}");
        Assert.True((spinning.NetTorque - rotorOnly.Torque).Magnitude < 1e-6 * rotorOnly.Torque.Magnitude);
        // And it works in still air (zero airspeed), where the ordinary sample returns nothing.
        var hover = VesselAeroSampler.Sample(Quat.Identity, Vec3.Zero, 0.0, Density, parts, cubes, physics, liftingSurfacesByPartName: surfaces,
            dragOcclusion: new VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>(), Rotors: SetOf(parts, 25.0, 0.5)));
        Assert.True(hover.NetForce.Magnitude > 0.0 && hover.LiftForce.Z > 0.0);
    }

    [Fact]
    public void A_positive_pitch_pushes_along_the_axis_whichever_side_the_blades_normal_is_on()
    {
        var up = Ring(2);
        // The same blades with the normal the other way round (a mirrored or flipped blade): the sign follows the normal's side of the axis.
        var flippedEntry = BladeEntry() with { NormalSign = -1 };
        var physics = PhysicsConfig.Parse(Cfg);
        var set = SetOf(up, 30.0, 0.5);
        var a = RotorBladeAero.Sample(set, up, Vec3.Zero, Density, physics, new Dictionary<string, LiftingSurfaceEntry> { ["blade"] = BladeEntry() }, null, Vec3.Zero).Readings[0].Thrust;
        var b = RotorBladeAero.Sample(set, up, Vec3.Zero, Density, physics, new Dictionary<string, LiftingSurfaceEntry> { ["blade"] = flippedEntry }, null, Vec3.Zero).Readings[0].Thrust;
        Assert.True(a > 0.0 && b > 0.0, $"{a} {b}");
        Assert.Equal(a, b, 1e-6);
        // A reversed pitch pushes the other way.
        Assert.True(Sample(SetOf(up, 30.0, -0.5), up, Vec3.Zero).Readings[0].Thrust < 0.0);
    }

    // ── plan 463: steering blades, links in the flow rule ─────────────────────────────

    [Fact]
    public void A_steering_blade_makes_a_cyclic_moment_about_the_axis_that_follows_the_command_and_a_blade_that_ignores_all_three_axes_does_not_steer()
    {
        var physics = PhysicsConfig.Parse(Cfg);
        var blades = Ring(4);
        var surfaces = new Dictionary<string, LiftingSurfaceEntry> { ["blade"] = BladeEntry() };
        var set = SetOf(blades, 30.0, 0.5);
        var rest = RotorBladeAero.Sample(set, blades, Vec3.Zero, Density, physics, surfaces, null, Vec3.Zero);
        // No command: a symmetric ring has no moment across its axis.
        Assert.True(new Vec3(rest.Torque.X, rest.Torque.Y, 0.0).Magnitude < 1e-6, rest.Torque.ToString());
        var pitch = RotorBladeAero.Sample(set.WithSteering(new Vec3(1, 0, 0), Quat.Identity), blades, Vec3.Zero, Density, physics, surfaces, null, Vec3.Zero);
        var back = RotorBladeAero.Sample(set.WithSteering(new Vec3(-1, 0, 0), Quat.Identity), blades, Vec3.Zero, Density, physics, surfaces, null, Vec3.Zero);
        var across = new Vec3(pitch.Torque.X, pitch.Torque.Y, 0.0);
        Assert.True(across.Magnitude > 0.05 * System.Math.Abs(rest.Readings[0].Thrust) * Radius, $"moment {across} against thrust {rest.Readings[0].Thrust}");
        // Opposite command, opposite moment; the mean thrust hardly moves (a cyclic, not a collective).
        Assert.True((new Vec3(back.Torque.X, back.Torque.Y, 0.0) + across).Magnitude < 1e-6 * across.Magnitude + 1e-9, $"{back.Torque} vs {pitch.Torque}");
        Assert.InRange(pitch.Readings[0].Thrust / rest.Readings[0].Thrust, 0.8, 1.2);
        // The two cyclic axes are about 90 degrees apart.
        var yaw = RotorBladeAero.Sample(set.WithSteering(new Vec3(0, 1, 0), Quat.Identity), blades, Vec3.Zero, Density, physics, surfaces, null, Vec3.Zero);
        Assert.True(System.Math.Abs(Vec3.Dot(across.Normalized, new Vec3(yaw.Torque.X, yaw.Torque.Y, 0.0).Normalized)) < 0.2);
        // The authority it offers the control law is positive on the axes across the rotor and none along it.
        var authority = RotorBladeAero.SteeringAuthority(set, blades, Vec3.Zero, Density, physics, surfaces, null, Vec3.Zero);
        Assert.True(authority.X > 1.0 && authority.Y > 1.0, authority.ToString());

        // The propeller and fan blades ignore pitch, yaw and roll: a command changes nothing, to the bit.
        var fixedSurfaces = new Dictionary<string, LiftingSurfaceEntry> { ["blade"] = BladeEntry() with { IgnorePitch = true, IgnoreYaw = true, IgnoreRoll = true } };
        Assert.False(RotorBladeAero.Steers(fixedSurfaces["blade"]));
        Assert.True(RotorBladeAero.Steers(BladeEntry()));
        var a = RotorBladeAero.Sample(set, blades, Vec3.Zero, Density, physics, fixedSurfaces, null, Vec3.Zero);
        var b = RotorBladeAero.Sample(set.WithSteering(new Vec3(1, 1, 1), Quat.Identity), blades, Vec3.Zero, Density, physics, fixedSurfaces, null, Vec3.Zero);
        Assert.Equal(a.Force, b.Force);
        Assert.Equal(a.Torque, b.Torque);
    }

    [Fact]
    public void A_hinge_or_piston_link_in_the_part_links_adds_its_velocity_to_the_flow_of_a_wing_and_of_a_drag_cube_and_no_links_changes_nothing()
    {
        var physics = PhysicsConfig.Parse(Cfg);
        var wing = new CraftAssemblyPart("w", "blade", new Pose(new Vec3(1.5, 0.5, 0.2), Quat.Identity), 50.0);
        var surfaces = new Dictionary<string, LiftingSurfaceEntry> { ["blade"] = BladeEntry() with { ControlRangeDegrees = null } };
        var cubes = new Dictionary<string, PartDragCubes>();
        var empty = new VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>());
        var v = new Vec3(0, 20, 5);
        var plain = VesselAeroSampler.Sample(Quat.Identity, v, 0.0, Density, new[] { wing }, cubes, physics, liftingSurfacesByPartName: surfaces, dragOcclusion: empty);
        var none = VesselAeroSampler.Sample(Quat.Identity, v, 0.0, Density, new[] { wing }, cubes, physics, liftingSurfacesByPartName: surfaces,
            dragOcclusion: empty with { PartLinks = new Dictionary<string, LinkMotion>() });
        Assert.Equal(plain, none);

        // A piston carrying the wing at 3 m/s along Z: the wing meets the air of a vessel flying 3 m/s faster the other way.
        var slide = new LinkMotion(Vec3.Zero, Vec3.Zero, new Vec3(0, 0, 3), 0.0);
        var moving = VesselAeroSampler.Sample(Quat.Identity, v, 0.0, Density, new[] { wing }, cubes, physics, liftingSurfacesByPartName: surfaces,
            dragOcclusion: empty with { PartLinks = new Dictionary<string, LinkMotion> { ["w"] = slide } });
        var equivalent = VesselAeroSampler.Sample(Quat.Identity, v + new Vec3(0, 0, 3), 0.0, Density, new[] { wing }, cubes, physics, liftingSurfacesByPartName: surfaces, dragOcclusion: empty);
        Assert.True((moving.NetForce - equivalent.NetForce).Magnitude < 1e-9 * equivalent.NetForce.Magnitude, $"{moving.NetForce} vs {equivalent.NetForce}");
        Assert.True((moving.NetForce - plain.NetForce).Magnitude > 1e-3, "the link's velocity changed the force");

        // Two links on one part add (a hinge on a piston): the outer link's velocity is added at the same point.
        var hinge = new LinkMotion(new Vec3(0, 0, 2), Vec3.Zero, Vec3.Zero, 0.0, null, new[] { slide });
        var p = new Vec3(1.5, 0.5, 0.2);
        Assert.True((hinge.VelocityAt(p) - (Vec3.Cross(new Vec3(0, 0, 2), p) + new Vec3(0, 0, 3))).Magnitude < 1e-12);
    }

    // ── The save form ─────────────────────────────────────────────────────────────────

    [Fact]
    public void A_spinning_rotor_round_trips_through_the_flight_save_to_the_bit_and_an_older_save_loads_at_rest()
    {
        var state = new ServoState(new RoboticSettings { Target = 312.5, Pitch = -0.25, TorqueLimit = 0.5, Locked = true }, 312.5, Omega: 21.123456789012345, Angle: 3.9876543210987, PitchNow: 0.1234567890123);
        var node = RoboticModuleCodec.WriteStates(new Dictionary<string, ServoState> { ["r"] = state })!;
        var back = RoboticModuleCodec.ReadStates(node)!["r"];
        Assert.Equal(state, back);

        var old = new ServoState(new RoboticSettings { Target = 100 }, 100);
        var oldBack = RoboticModuleCodec.ReadStates(RoboticModuleCodec.WriteStates(new Dictionary<string, ServoState> { ["r"] = old })!)!["r"];
        Assert.Equal(0.0, oldBack.Omega, 1e-15);
        Assert.Null(oldBack.PitchNow);

        // The blade pitch is a saved setting, and the default pitch is not written.
        var spec = RotorSpec();
        Assert.True(new RoboticSettings { Pitch = RotorConstants.DefaultPitch }.NormalisedFor(spec).IsDefault);
        var pitched = RoboticModuleCodec.Write(spec, new RoboticSettings { Pitch = 0.8 })!;
        Assert.Equal(0.8, RoboticModuleCodec.Read(pitched, spec).Pitch);
        Assert.Null(RoboticModuleCodec.Write(spec, new RoboticSettings()));
    }

    [Fact]
    public void A_rotor_module_saved_with_the_installs_own_names_reads_and_writes_back_under_them()
    {
        var spec = RotorSpec();
        // What a stock craft's rotor engine saves (names and values as in the install's six rotor crafts): the player's rpm, the motor off, a tenth of the torque, counter-clockwise, and keys we keep as extras.
        var module = Periapsis.Data.Config.ConfigParser.Parse("""
            MODULE
            {
                name = ModuleRoboticServoRotor
                rpmLimit = 460
                servoMotorIsEngaged = False
                servoIsLocked = False
                servoMotorLimit = 10
                rotateCounterClockwise = True
                brakePercentage = 2
                servoMotorSize = 12
                lockPartOnPowerLoss = True
                ACTIONS
                {
                }
            }
            """).File!.Elements.OfType<Periapsis.Data.Config.ConfigNode>().First();
        var settings = RoboticModuleCodec.Read(module, spec);
        Assert.Equal(460.0, settings.Target);
        Assert.False(settings.MotorOn);
        Assert.False(settings.Locked);
        Assert.Equal(0.1, settings.TorqueLimit!.Value, 1e-12);
        Assert.True(settings.Inverted);
        Assert.Contains("brakePercentage", settings.Extra!, StringComparison.Ordinal);
        Assert.DoesNotContain("rpmLimit", settings.Extra!, StringComparison.Ordinal);
        var written = RoboticModuleCodec.Write(spec, settings)!;
        Assert.Equal(settings, RoboticModuleCodec.Read(written, spec));
        var text = Periapsis.Data.Config.ConfigWriter.WriteToString(new Periapsis.Data.Config.ConfigFile(new Periapsis.Data.Config.ConfigElement[] { written }));
        Assert.Contains("rpmLimit = 460", text, StringComparison.Ordinal);
        Assert.Contains("servoMotorLimit = 10", text, StringComparison.Ordinal);
        Assert.Contains("rotateCounterClockwise = True", text, StringComparison.Ordinal);
        Assert.DoesNotContain("targetRpm", text, StringComparison.Ordinal);
        // The names an earlier build wrote still read.
        var old = Periapsis.Data.Config.ConfigParser.Parse("MODULE\n{\n name = ModuleRoboticServoRotor\n targetRpm = 200\n torqueLimit = 0.5\n servoIsInverted = True\n}\n").File!.Elements.OfType<Periapsis.Data.Config.ConfigNode>().First();
        var older = RoboticModuleCodec.Read(old, spec);
        Assert.Equal(200.0, older.Target);
        Assert.Equal(0.5, older.TorqueLimit);
        Assert.True(older.Inverted);
    }

    [Fact]
    public void The_blade_pitch_is_a_saved_setting_and_the_default_pitch_is_not_written()
    {
        var spec = RotorSpec();
        Assert.True(new RoboticSettings { Pitch = RotorConstants.DefaultPitch }.NormalisedFor(spec).IsDefault);
        var settings = new RoboticSettings { Pitch = 0.8 };
        var node = RoboticModuleCodec.Write(spec, settings)!;
        Assert.Equal(0.8, RoboticModuleCodec.Read(node, spec).Pitch);
        Assert.Null(RoboticModuleCodec.Write(spec, new RoboticSettings()));
    }
}
