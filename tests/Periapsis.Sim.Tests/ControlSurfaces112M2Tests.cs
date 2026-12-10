// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 112 M2: control surfaces deflect. Four layers, each asserting a sign against geometry:
/// the sampler (a deflected surface lifts like the angle of attack plus the deflection), the measured authority
/// (which axes each surface takes part in, with which sign), the control law (stick answered directly, no double
/// counting with the wheels) and flight through <see cref="FlightSession.AdvancePowered"/> (a surface behind the
/// centre of mass pitches the craft nose-up for a nose-up command, and does nothing without airspeed).
/// <para>
/// Frame, used throughout: body frame, +Z forward, +Y up, +X right, torque about +X is positive pitch and takes the
/// nose DOWN (<see cref="FlightControls"/>). A part with identity rotation has its lift normal on assembly +Z, which the
/// body basis maps to body -Y. The sampler's angle of attack is <c>-asin(v̂·n̂)</c> for the vessel's velocity v̂ relative
/// to the air; a vessel moving along +Z with velocity component +Y therefore flies at POSITIVE sampler angle of attack
/// against a normal of -Y.
/// </para>
/// </summary>
public class ControlSurfaces112M2Tests
{
    private const double Deg = System.Math.PI / 180.0;
    private readonly ITestOutputHelper _output;

    public ControlSurfaces112M2Tests(ITestOutputHelper output) => _output = output;

    // Plan 170: lift now carries liftMultiplier (0.036 in the fixture), so 2.0 / 0.036 keeps the effective 2 m2 these tests were tuned for.
    internal static LiftingSurfaceEntry Elevon(double area = 2.0 / 0.036, double range = 20, double fraction = 1.0, double speed = 40,
        char axis = 'Z', int sign = 1) =>
        new("surface", area, "Default", axis, sign,
            ControlRangeDegrees: range, ControlAreaFraction: fraction, ActuatorSpeedDegreesPerSecond: speed,
            ControlTransformName: "surface");

    private static void Near(double expected, double actual, double tolerance) =>
        Assert.True(System.Math.Abs(expected - actual) <= tolerance, $"expected {expected:E5} +/- {tolerance:E2}, got {actual:E5}");

    internal static CraftAssemblyPart Part(string id, string name, Vec3 position, double? mass = null) =>
        new(id, name, new Pose(position, Quat.Identity), mass);

    // -----------------------------------------------------------------------------------------------------
    // Sampler
    // -----------------------------------------------------------------------------------------------------

    /// <summary>Velocity (vessel frame) of a vessel moving forward (+Z) with +Y component: positive sampler AoA against n = -Y.</summary>
    internal static Vec3 PositiveAoaVelocity(double speed, double aoaDegrees) =>
        speed * new Vec3(0, System.Math.Sin(aoaDegrees * Deg), System.Math.Cos(aoaDegrees * Deg));

    private static VesselAeroResult SampleSurface(
        LiftingSurfaceEntry entry, Vec3 position, Vec3 velocity, double deflectionRadians)
    {
        var physics = DragCubeSamplerTests.Fixture();
        var parts = new List<CraftAssemblyPart> { Part("s_1", "surface", position) };
        var occlusion = new VesselDragOcclusion(
            new Dictionary<string, double[]>(), new Dictionary<string, string>(),
            ControlSurfaceDeflections: new Dictionary<string, double> { ["s_1"] = deflectionRadians });
        return VesselAeroSampler.Sample(
            Quat.Identity, velocity, 0.3, 1.2, parts, new Dictionary<string, PartDragCubes>(), physics,
            liftingSurfacesByPartName: new Dictionary<string, LiftingSurfaceEntry> { ["surface"] = entry },
            dragOcclusion: occlusion);
    }

    [Fact]
    public void Full_area_deflection_flies_at_the_angle_of_attack_plus_the_deflection()
    {
        // A surface whose whole area deflects, at 4 degrees plus 6 degrees of deflection, makes the force of a wing at 10
        // degrees: lift and induced drag are orthogonal, so the force magnitude only depends on alpha and area.
        var entry = Elevon(fraction: 1.0);
        var wing = new LiftingSurfaceEntry("surface", entry.Area, "Default");
        var position = new Vec3(0, 0, -4);

        var deflected = SampleSurface(entry, position, PositiveAoaVelocity(150, 4), 6 * Deg);
        var wingAt10 = SampleSurface(wing, position, PositiveAoaVelocity(150, 10), 0);
        var neutral = SampleSurface(entry, position, PositiveAoaVelocity(150, 4), 0);

        _output.WriteLine(
            $"|F| deflected(4+6 deg)={deflected.NetForce.Magnitude:F3} N, wing at 10 deg={wingAt10.NetForce.Magnitude:F3} N, " +
            $"neutral at 4 deg={neutral.NetForce.Magnitude:F3} N");
        Assert.True(neutral.NetForce.Magnitude > 1.0);
        Assert.True(deflected.NetForce.Magnitude > neutral.NetForce.Magnitude * 1.5,
            "positive deflection must raise the lift of a surface at positive angle of attack");
        Assert.Equal(wingAt10.NetForce.Magnitude, deflected.NetForce.Magnitude, 6);
    }

    [Fact]
    public void Only_the_control_fraction_of_the_area_follows_the_deflection()
    {
        // Fraction 0.25 deflecting 6 degrees at alpha = 4: lift = lift(0.75 A, 4 deg) + lift(0.25 A, 10 deg), straight from
        // the lifting-surface sampler. The force is perpendicular to the flow here by construction (lift) plus induced drag
        // along it; compare both components.
        const double area = 2.0;
        var entry = Elevon(area: area, fraction: 0.25);
        var velocity = PositiveAoaVelocity(150, 4);
        var physics = DragCubeSamplerTests.Fixture();
        var curves = physics.LiftingSurfaceCurves["Default"];
        var speed = velocity.Magnitude;

        var fixedPart = LiftingSurfaceSampler.Sample(curves, 4 * Deg, speed, 0.3, 1.2, area * 0.75, physics);
        var movingPart = LiftingSurfaceSampler.Sample(curves, 10 * Deg, speed, 0.3, 1.2, area * 0.25, physics);
        // Plan 171: lift is a normal force: flow-lift L cos(alpha), drag = curve drag + |L| sin(alpha).
        var expectedLift = fixedPart.Lift * System.Math.Cos(4 * Deg) + movingPart.Lift * System.Math.Cos(10 * Deg);
        var expectedDrag = fixedPart.InducedDrag + movingPart.InducedDrag
            + fixedPart.Lift * System.Math.Sin(4 * Deg) + movingPart.Lift * System.Math.Sin(10 * Deg);

        var result = SampleSurface(entry, new Vec3(0, 0, -4), velocity, 6 * Deg);
        var liftAlong = Vec3.Dot(result.LiftForce, LiftingSurfaceSampler.LiftDirection(velocity, new Vec3(0, -1, 0)));
        var dragAlong = -Vec3.Dot(result.LiftForce, velocity.Normalized);
        _output.WriteLine($"lift {liftAlong:F3} N (expected {expectedLift:F3}), induced drag {dragAlong:F3} N (expected {expectedDrag:F3})");
        Assert.Equal(expectedLift, liftAlong, 6);
        Assert.Equal(expectedDrag, dragAlong, 6);
    }

    [Fact]
    public void Zero_deflection_is_exactly_the_passive_surface_and_a_wing_ignores_a_deflection()
    {
        var entry = Elevon(fraction: 0.4);
        var wing = new LiftingSurfaceEntry("surface", entry.Area, "Default");
        var velocity = PositiveAoaVelocity(120, 7);
        var position = new Vec3(1, 0, -3);

        var passive = SampleSurface(wing, position, velocity, 0);
        var zero = SampleSurface(entry, position, velocity, 0);
        var wingDeflected = SampleSurface(wing, position, velocity, 12 * Deg); // no control range: ignored

        Assert.Equal(passive.NetForce.X, zero.NetForce.X, 9);
        Assert.Equal(passive.NetForce.Y, zero.NetForce.Y, 9);
        Assert.Equal(passive.NetForce.Z, zero.NetForce.Z, 9);
        Assert.Equal(passive.NetTorque.X, wingDeflected.NetTorque.X, 9);
        Assert.Equal(passive.NetTorque.Y, wingDeflected.NetTorque.Y, 9);
        Assert.Equal(passive.NetTorque.Z, wingDeflected.NetTorque.Z, 9);
    }

    [Fact]
    public void Positive_deflection_of_a_surface_behind_the_centre_of_mass_makes_nose_up_torque()
    {
        // Flow along +Z (angle of attack 0), normal -Y. Positive deflection raises alpha, so lift acts along the normal's
        // lift direction (-Y): a downward force at z = -4. torque = r x F = (0,0,-4) x (0,-F,0) = (-4F, 0, 0): about -X,
        // the nose-up sense (+X takes the nose down).
        var result = SampleSurface(Elevon(), new Vec3(0, 0, -4), PositiveAoaVelocity(150, 0), 8 * Deg);
        _output.WriteLine($"force {result.LiftForce}, torque {result.LiftTorque}");
        Assert.True(result.LiftForce.Y < -100.0, $"expected a downward (-Y) force, got {result.LiftForce.Y}");
        Assert.True(result.LiftTorque.X < -100.0, $"expected nose-up (-X) torque, got {result.LiftTorque.X}");
        Assert.Equal(0.0, result.LiftTorque.Y, 6);

        var negative = SampleSurface(Elevon(), new Vec3(0, 0, -4), PositiveAoaVelocity(150, 0), -8 * Deg);
        Assert.True(negative.LiftTorque.X > 100.0, "negative deflection is the opposite sense");
        Assert.Equal(-result.LiftTorque.X, negative.LiftTorque.X, 6);
    }

    // -----------------------------------------------------------------------------------------------------
    // Measured authority: which axes, which sign
    // -----------------------------------------------------------------------------------------------------

    internal static (IReadOnlyList<CraftAssemblyPart> Parts, IReadOnlyDictionary<string, LiftingSurfaceEntry> Entries) Tail()
    {
        // Two elevons behind the centre of mass, left and right, and a rudder on the centreline at CoM height.
        var parts = new List<CraftAssemblyPart>
        {
            Part("elevonL_1", "elevon", new Vec3(-3, 0, -4)),
            Part("elevonR_1", "elevon", new Vec3(3, 0, -4)),
            Part("rudder_1", "rudder", new Vec3(0, 0, -4)),
        };
        // The rudder's normal is the part's own X axis, which is the craft's right as built: it maps to body -X (plan 281).
        var entries = new Dictionary<string, LiftingSurfaceEntry>
        {
            ["elevon"] = Elevon(),
            ["rudder"] = Elevon(area: 1.0, axis: 'X'),
        };
        return (parts, entries);
    }

    [Fact]
    public void Elevons_take_part_in_pitch_with_one_sign_and_in_roll_with_opposite_signs_and_a_rudder_in_yaw_only()
    {
        var (parts, entries) = Tail();
        var surfaces = ControlSurfaces.Find(parts, entries);
        Assert.Equal(3, surfaces.Count);

        var physics = DragCubeSamplerTests.Fixture();
        var authority = ControlSurfaces.Measure(
            surfaces, parts, Quat.Identity, PositiveAoaVelocity(150, 0), 0.3, 1.2, physics);
        for (var i = 0; i < surfaces.Count; i++)
            _output.WriteLine($"{surfaces[i].PartInstanceId}: response {authority.Responses[i]} signs {authority.Signs[i]}");
        _output.WriteLine($"authority {authority.Authority}");

        var left = authority.Signs[0];
        var right = authority.Signs[1];
        var rudder = authority.Signs[2];

        // Pitch: both behind the CoM, full positive deflection is nose-up (-X): sign -1 on X for both.
        Assert.Equal(-1.0, left.X);
        Assert.Equal(-1.0, right.X);
        // Roll (about Z): x * F_y with F_y = -F: left (x = -3) +, right (x = +3) -. Opposite, and neither zero.
        Assert.Equal(1.0, left.Z);
        Assert.Equal(-1.0, right.Z);
        // Plan 171: the lift term is a normal force, so deflecting an elevon also changes its tilt drag along the flow; with
        // the elevons at x = -/+3 that drag has a yaw arm, opposite for the two sides (before plan 171: no yaw, 0 / 0). Plan 176: that drag is even in the deflection and now cancels: 0 / 0 again.
        Assert.Equal(-left.Y, right.Y);

        // The rudder: side force along X at z = -4, torque (0,0,-4) x (F,0,0) = (0, -4F, 0): yaw only. Its normal is the part's X axis, the body's -X
        // (plan 281), so the deflection that lifts toward +X(part) pushes along body -X and the sign is +1 (it was -1 when the part's X read as body +X).
        Assert.Equal(0.0, rudder.X);
        Assert.Equal(1.0, rudder.Y);
        Assert.Equal(0.0, rudder.Z);

        Assert.True(authority.Authority.X > 100 && authority.Authority.Y > 100 && authority.Authority.Z > 100);
    }

    [Fact]
    public void No_airspeed_means_no_authority_no_axis_and_no_surface_motion()
    {
        var (parts, entries) = Tail();
        var surfaces = ControlSurfaces.Find(parts, entries);
        var authority = ControlSurfaces.Measure(
            surfaces, parts, Quat.Identity, Vec3.Zero, 0, 1.2, DragCubeSamplerTests.Fixture());
        Assert.Equal(0.0, authority.Authority.SqrMagnitude);
        foreach (var sign in authority.Signs)
            Assert.Equal(0.0, sign.SqrMagnitude);

        // Flown: without airspeed the surfaces do not move and make no torque. Not exactly zero over the step (gravity
        // gives 0.2 m/s and the fin lifts passively at it, measured 1.6e-7 rad/s); the stick makes nothing.
        var still = Fly(pitchRate: -0.7854, speed: 0, steps: 1);
        _output.WriteLine($"no airspeed: omega={still.Attitude.AngularVelocity}, deflection={still.Surfaces.DeflectionOf("fin_1")}");
        Assert.Equal(0.0, still.Surfaces.DeflectionOf("fin_1"), 9);
        Assert.True(still.Attitude.AngularVelocity.Magnitude < 1e-5);
    }

    [Fact]
    public void Authority_is_reported_in_the_control_frame()
    {
        // The same tail seen from a control frame K (90 degrees about X, the SPH cockpit's): every response is K^-1 times the
        // body-frame response, and the signs follow the rotated components.
        var (parts, entries) = Tail();
        var surfaces = ControlSurfaces.Find(parts, entries);
        var physics = DragCubeSamplerTests.Fixture();
        var velocity = PositiveAoaVelocity(150, 0);
        var k = Quat.FromAxisAngle(Vec3.UnitX, 90 * Deg);

        var identity = ControlSurfaces.Measure(surfaces, parts, Quat.Identity, velocity, 0.3, 1.2, physics);
        var rotated = ControlSurfaces.Measure(surfaces, parts, k, velocity, 0.3, 1.2, physics);
        for (var i = 0; i < surfaces.Count; i++)
        {
            var expected = k.Inverse.Rotate(identity.Responses[i]);
            Assert.Equal(expected.X, rotated.Responses[i].X, 6);
            Assert.Equal(expected.Y, rotated.Responses[i].Y, 6);
            Assert.Equal(expected.Z, rotated.Responses[i].Z, 6);
        }
        // Rotating by 90 degrees about X swaps Y and Z (with a sign): the elevons' pitch stays on X, and their roll
        // (body Z) shows up on control Y.
        Assert.Equal(identity.Signs[0].X, rotated.Signs[0].X);
        Assert.Equal(0.0, rotated.Signs[0].Z); // plan 176: the even tilt drag no longer adds a yaw sign (plan 171 had added one); back to 0
        Assert.NotEqual(0.0, rotated.Signs[0].Y);
    }

    // -----------------------------------------------------------------------------------------------------
    // Actuator
    // -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_surface_follows_its_target_as_a_lag_at_the_actuator_rate_and_stops_at_the_range()
    {
        var parts = new List<CraftAssemblyPart> { Part("e_1", "elevon", new Vec3(0, 0, -4)) };
        var entries = new Dictionary<string, LiftingSurfaceEntry> { ["elevon"] = Elevon(range: 20, speed: 40) };
        var surfaces = ControlSurfaces.Find(parts, entries);
        var authority = ControlSurfaces.Measure(
            surfaces, parts, Quat.Identity, PositiveAoaVelocity(150, 0), 0.3, 1.2, DragCubeSamplerTests.Fixture());
        var state = new ControlSurfaceState();

        // Full nose-up command on X; the surface's X sign is -1, so its target is +range. Plan 355 [H]: the deflection closes
        // 1 - exp(-actuatorSpeed x dt) of the gap each step (a lerp), not 40 degrees per second.
        var command = new Vec3(-1, 0, 0);
        ControlSurfaces.Advance(state, surfaces, authority, command, 0.05);
        Assert.Equal(20.0 * Deg * (1.0 - System.Math.Exp(-2.0)), state.DeflectionOf("e_1"), 9);

        for (var i = 0; i < 40; i++)
            ControlSurfaces.Advance(state, surfaces, authority, command, 0.05);
        Assert.Equal(20.0 * Deg, state.DeflectionOf("e_1"), 6);

        // Half command: target 10 degrees, reached from above.
        for (var i = 0; i < 40; i++)
            ControlSurfaces.Advance(state, surfaces, authority, new Vec3(-0.5, 0, 0), 0.05);
        Assert.Equal(10.0 * Deg, state.DeflectionOf("e_1"), 6);

        // Never past the target, whatever the step: a lag cannot overshoot.
        var big = new ControlSurfaceState();
        ControlSurfaces.Advance(big, surfaces, authority, command, 10.0);
        Assert.InRange(big.DeflectionOf("e_1"), 0.0, 20.0 * Deg + 1e-12);

        // No airflow measured: neutral.
        for (var i = 0; i < 40; i++)
            ControlSurfaces.Advance(state, surfaces, null, command, 0.05);
        Assert.Equal(0.0, state.DeflectionOf("e_1"), 6);
    }

    // -----------------------------------------------------------------------------------------------------
    // Control law
    // -----------------------------------------------------------------------------------------------------

    private static FlightControls.ControlTorqueResult Law(
        FlightControls controls, Vec3 angularVelocity, Vec3 authority, bool assist, double wheel = 0)
    {
        return FlightControls.ControlTorque(
            controls,
            new AttitudeState(Quat.Identity, angularVelocity),
            momentOfInertia: 1000.0,
            new Data.Parts.ReactionWheelData.TorquePerAxis(wheel, wheel, wheel),
            rcsThrusters: null,
            rcsEnabled: false,
            stabilityAssist: assist,
            surfaceAuthority: authority);
    }

    [Fact]
    public void The_stick_is_the_surface_command_and_the_surfaces_torque_is_never_added_to_the_result()
    {
        // Full nose-up stick = PitchRate -0.7854 (the civility ceiling, 45 deg/s): command -1 on X, authority 5000 N.m.
        var full = Law(new FlightControls(0, Quat.Identity, PitchRate: -0.7854), Vec3.Zero, new Vec3(5000, 0, 0), assist: false);
        var half = Law(new FlightControls(0, Quat.Identity, PitchRate: -0.39270), Vec3.Zero, new Vec3(5000, 0, 0), assist: false);
        _output.WriteLine($"full stick: command {full.SurfaceCommand}, credit {full.SurfaceTorque}, torque {full.Torque}");

        Assert.Equal(-1.0, full.SurfaceCommand.X, 6);
        Assert.Equal(-0.5, half.SurfaceCommand.X, 4);
        Assert.Equal(0.0, full.SurfaceCommand.Y);
        Assert.Equal(0.0, full.SurfaceCommand.Z);
        // The demand is I * 0.7854 / 0.25 = 3141.6 N.m nose-up; the surfaces are credited with it (their 5000 N.m covers it).
        Assert.Equal(-3141.6, full.SurfaceTorque.X, 1);
        // No wheels, RCS or gimbal here, and the surfaces' torque is not part of the control torque: it comes from the lift.
        Assert.Equal(0.0, full.Torque.X);
    }

    [Fact]
    public void Wheels_are_asked_only_for_what_the_surfaces_do_not_cover()
    {
        // Same demand, big wheels: with authority the wheels idle, without it they supply the demand. Surfaces + wheels
        // always add up to the demand, never to more.
        var controls = new FlightControls(0, Quat.Identity, PitchRate: -0.7854);
        var withoutSurfaces = Law(controls, Vec3.Zero, default, assist: false, wheel: 1e9);
        var covered = Law(controls, Vec3.Zero, new Vec3(1e6, 0, 0), assist: false, wheel: 1e9);
        var partial = Law(controls, Vec3.Zero, new Vec3(1000, 0, 0), assist: false, wheel: 1e9);
        _output.WriteLine(
            $"no surfaces: wheels {withoutSurfaces.ReactionWheelTorque.X:F1}; covered: surfaces {covered.SurfaceTorque.X:F1} wheels {covered.ReactionWheelTorque.X:F1}; " +
            $"partial: surfaces {partial.SurfaceTorque.X:F1} wheels {partial.ReactionWheelTorque.X:F1}");

        Assert.Equal(-3141.6, withoutSurfaces.ReactionWheelTorque.X, 1);
        Assert.Equal(0.0, withoutSurfaces.SurfaceTorque.X);
        Assert.Equal(-3141.6, covered.SurfaceTorque.X + covered.ReactionWheelTorque.X, 1);
        Assert.Equal(-3141.6, partial.SurfaceTorque.X + partial.ReactionWheelTorque.X, 1);
        // Authority 1000 N.m with the stick at full: the surfaces are credited their 1000, the wheels the other 2141.6.
        Assert.Equal(-1000.0, partial.SurfaceTorque.X, 1);
    }

    [Fact]
    public void An_uncommanded_axis_gets_no_surface_command_without_assist_and_the_shortfall_with_it()
    {
        // Spinning at +0.1 rad/s about X with the stick centred: assist demands -I*0.1/0.25 = -400 N.m to null it.
        var spin = new Vec3(0.1, 0, 0);
        var controls = new FlightControls(0, Quat.Identity);
        var off = Law(controls, spin, new Vec3(2000, 0, 0), assist: false);
        var on = Law(controls, spin, new Vec3(2000, 0, 0), assist: true);
        _output.WriteLine($"assist off: command {off.SurfaceCommand}; assist on: command {on.SurfaceCommand}, credit {on.SurfaceTorque}");

        Assert.Equal(0.0, off.SurfaceCommand.X);
        Assert.Equal(-400.0 / 2000.0, on.SurfaceCommand.X, 6); // the shortfall over the authority
        Assert.Equal(-400.0, on.SurfaceTorque.X, 6);

        // Without authority the law is unchanged: no surface command and no surface torque.
        var plainControls = new FlightControls(0, Quat.Identity, PitchRate: -0.5, YawRate: 0.2);
        var plain = Law(plainControls, new Vec3(0.05, 0, 0), default, assist: true, wheel: 5000);
        Assert.Equal(0.0, plain.SurfaceCommand.SqrMagnitude);
        Assert.Equal(0.0, plain.SurfaceTorque.SqrMagnitude);
    }

    // -----------------------------------------------------------------------------------------------------
    // Flight: a surface behind the CoM pitches the craft for a pitch command
    // -----------------------------------------------------------------------------------------------------

    private const double BodyRadius = 600_000.0;
    private const double BodyMu = 3.5316e12;

    /// <summary>A tail-only craft: core (no aero) at z = +0.2 and one aft elevon at z = -4, centre of mass at the origin.</summary>
    private static (List<CraftAssemblyPart> Parts, double MomentOfInertia, ResourceInventory Inventory) TailCraft(Quat? frame = null)
    {
        var rot = frame ?? Quat.Identity;
        var raw = new List<CraftAssemblyPart>
        {
            Part("core_1", "core", rot.Rotate(new Vec3(0, 0, 0.2)), 1000),
            Part("fin_1", "elevon", rot.Rotate(new Vec3(0, 0, -4)), 50),
        };
        var com = new Vec3(0, 0, 0);
        var inertia = MomentOfInertia.Compute(raw, com);
        return (raw, inertia, new ResourceInventory(1050));
    }

    private (AttitudeState Attitude, ControlSurfaceState Surfaces, FlightSession Session) Fly(
        double pitchRate, double speed, int steps, bool withSurfaceState = true, bool sphFrame = false)
    {
        var (parts, inertia, inventory) = TailCraft(sphFrame ? Quat.FromAxisAngle(Vec3.UnitX, 90 * Deg) : null);
        // Surface normal: body -Y for the plain craft (identity rotation, assembly Z). For the SPH-style craft the whole
        // vessel is turned 90 degrees about X: forward is body -Y, and the normal becomes body -Z (assembly Y, sign -1).
        var entry = sphFrame ? Elevon(axis: 'Y', sign: -1) : Elevon();
        var entries = new Dictionary<string, LiftingSurfaceEntry> { ["elevon"] = entry };
        var k = sphFrame ? Quat.FromAxisAngle(Vec3.UnitX, 90 * Deg) : Quat.Identity;

        var bodies = new[] { new BodyRecord(1, BodyMu, 1e12, null) };
        var positions = new Dictionary<int, Vec3> { [1] = Vec3.Zero };
        var atmosphere = AtmosphereSource.FromExponential(ExponentialAtmosphere.Create(1.2, 5600, 70_000, BodyRadius));

        // World: flying along +Y at 1 km, radial up is +X. Body forward (control forward) points along the velocity.
        var worldAttitude = FlightControls.LookRotation(new Vec3(0, 1, 0), new Vec3(1, 0, 0));
        var orientation = sphFrame ? (worldAttitude * k.Inverse).Normalized : worldAttitude;
        var attitude = new AttitudeState(orientation, Vec3.Zero);
        var state = new PhysicsState(1, new Vec3(BodyRadius + 1000, 0, 0), new Vec3(0, speed, 0), 0, 1050);
        var session = FlightSession.FromPhysics(state, HandoffPolicy.Default, "tail", attitude);
        var surfaceState = new ControlSurfaceState();
        var controls = new FlightControls(0, orientation, PitchRate: pitchRate);

        // The surfaces' lift normal in body frame is -Y (plain) or -Z (SPH-style); both are in the lift plane of a flow along
        // the control forward.
        for (var i = 0; i < steps; i++)
        {
            (session, inventory) = session.AdvancePowered(
                0.05, 0.05, bodies, positions, inventory, thruster: null, throttle: 0,
                tryRailsHandoffWhenCoasting: false, atmosphere: atmosphere,
                attitude: session.Attitude, bodyFrameParts: parts,
                dragCubesByPartName: new Dictionary<string, PartDragCubes>(),
                vesselPhysics: DragCubeSamplerTests.Fixture(), momentOfInertia: inertia, controls: controls,
                liftingSurfacesByPartName: entries,
                // Zero wheels, no RCS, no gimbal: the real-capacity law runs and the surfaces are the only authority.
                reactionWheelTorque: new Data.Parts.ReactionWheelData.TorquePerAxis(0, 0, 0),
                controlFrame: k,
                controlSurfaces: withSurfaceState ? surfaceState : null);
        }
        return (session.Attitude!.Value, surfaceState, session);
    }

    [Fact]
    public void A_nose_up_command_deflects_the_tail_surface_and_pitches_the_nose_up()
    {
        // Control law sign: pitch rate is about +X, positive takes the nose DOWN; a nose-up command is negative.
        // Plan 355: the surface follows its command as a lag (17.3 degrees of the 20 after one 0.05 s step), and this tail-only craft
        // (840 kg m2, a fin 4 m aft) weathercocks within a quarter second, so the response is read after two steps.
        var up = Fly(pitchRate: -0.7854, speed: 150, steps: 2);
        var down = Fly(pitchRate: +0.7854, speed: 150, steps: 2);
        var none = Fly(pitchRate: -0.7854, speed: 150, steps: 2, withSurfaceState: false);
        _output.WriteLine(
            $"nose-up stick: omega.X={up.Attitude.AngularVelocity.X:E4}, deflection={up.Surfaces.DeflectionOf("fin_1") / Deg:F2} deg; " +
            $"nose-down stick: omega.X={down.Attitude.AngularVelocity.X:E4}, deflection={down.Surfaces.DeflectionOf("fin_1") / Deg:F2} deg; " +
            $"nose-up stick, no surface state: omega.X={none.Attitude.AngularVelocity.X:E4}");

        // The aft surface needs positive deflection for nose-up (response about X is negative: sign -1 times a -1 command).
        Assert.True(up.Surfaces.DeflectionOf("fin_1") > 0.0, "nose-up command: positive deflection on an aft surface");
        Assert.True(up.Attitude.AngularVelocity.X < 0.0, "nose-up command: angular velocity about +X is negative (nose-up)");
        Assert.True(down.Surfaces.DeflectionOf("fin_1") < 0.0);
        Assert.True(down.Attitude.AngularVelocity.X > 0.0);
        // The two senses are mirror images up to gravity, which bends the velocity toward body -Y. Equal within 25 %.
        Near(-up.Attitude.AngularVelocity.X, down.Attitude.AngularVelocity.X, System.Math.Abs(up.Attitude.AngularVelocity.X) * 0.25);
        // Two 0.05 s steps of a lag at 40 per second: 20 degrees x (1 - exp(-40 x 0.1)) = 19.63 degrees, inside the 20 degree range.
        Assert.Equal(20.0 * Deg * (1.0 - System.Math.Exp(-4.0)), up.Surfaces.DeflectionOf("fin_1"), 6);
        // Without the surface state the same stick barely turns the craft: the fin still lifts passively at the 1 degree angle of
        // attack gravity gives it, but nothing answers the stick.
        Assert.True(System.Math.Abs(none.Attitude.AngularVelocity.X) < 0.1 * System.Math.Abs(up.Attitude.AngularVelocity.X));
    }

    [Fact]
    public void A_vessel_with_a_turned_control_frame_pitches_the_same_way_about_the_control_axes()
    {
        // The identical craft turned 90 degrees about X so forward is body -Y (the SPH cockpit's control frame K). Pitch is
        // about the control frame's X, which is still body X, so the same stick gives the same body-X angular velocity.
        var plain = Fly(pitchRate: -0.7854, speed: 150, steps: 2);
        var turned = Fly(pitchRate: -0.7854, speed: 150, steps: 2, sphFrame: true);
        _output.WriteLine(
            $"plain: omega={plain.Attitude.AngularVelocity}, deflection {plain.Surfaces.DeflectionOf("fin_1") / Deg:F2} deg; " +
            $"turned frame: omega={turned.Attitude.AngularVelocity}, deflection {turned.Surfaces.DeflectionOf("fin_1") / Deg:F2} deg");
        Assert.True(turned.Surfaces.DeflectionOf("fin_1") > 0.0);
        Assert.True(turned.Attitude.AngularVelocity.X < 0.0);
        Near(plain.Attitude.AngularVelocity.X, turned.Attitude.AngularVelocity.X, System.Math.Abs(plain.Attitude.AngularVelocity.X) * 0.01);
    }
}
