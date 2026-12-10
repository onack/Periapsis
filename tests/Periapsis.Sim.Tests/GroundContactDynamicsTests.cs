// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 068 Verification → Unit: <see cref="GroundContactDynamics"/> against analytic planes.
/// Vessel frame: +Y up, +Z forward, +X right. Gravity is always −Y in the ground frame; slopes are
/// made by tilting the plane, never gravity.
/// </summary>
public class GroundContactDynamicsTests
{
    private const double G = 9.81;
    private readonly ITestOutputHelper _output;

    public GroundContactDynamicsTests(ITestOutputHelper output) => _output = output;

    // ── fixtures ──────────────────────────────────────────────────────────────────────────

    private sealed class Rig
    {
        public required ContactElement[] Elements;
        public required double Mass;
        public required double Inertia;
        public required IGroundProbe Probe;
        public required Vec3 PlaneNormal;
        public GroundContactState State;
        public ContactElementState[] States = Array.Empty<ContactElementState>();
        public ContactSummary Summary;
        public double Time;

        public void Run(double seconds, DriveCommand command, double outerStep = 0.02, Action<Rig>? each = null)
        {
            var steps = (int)System.Math.Round(seconds / outerStep);
            for (var i = 0; i < steps; i++)
            {
                (State, var summary) = GroundContactDynamics.Step(
                    State, Mass, Inertia, new Vec3(0, -G, 0), Elements, States, Probe, command, outerStep);
                Summary = new ContactSummary(
                    summary.LoadedContactCount,
                    summary.AnyBottomedOut || Summary.AnyBottomedOut,
                    System.Math.Max(summary.PeakBottomOutClosingSpeed, Summary.PeakBottomOutClosingSpeed));
                Time += outerStep;
                each?.Invoke(this);
            }
        }

        public double Height => Vec3.Dot(State.Position, PlaneNormal);
        public Vec3 Up => State.Attitude.Rotate(Vec3.UnitY);
        public double TiltFromPlaneNormalDeg =>
            System.Math.Acos(System.Math.Clamp(Vec3.Dot(Up, PlaneNormal), -1, 1)) * 180 / System.Math.PI;
    }

    private static ContactElement Wheel(
        string id, Vec3 anchor, WheelKind kind = WheelKind.Free, double k = 50_000, double c = 7_000,
        double travel = 0.2, double radius = 0.35, bool brakes = true, double brakeLimit = 20_000,
        double steer = 0, double maxSpeed = 0, double mu = ContactElement.WheelFrictionCoefficient) =>
        new(id, kind, anchor, new Vec3(0, -1, 0), new Vec3(0, 0, 1), travel, radius, k, c,
            brakes, brakeLimit, steer, maxSpeed, mu, 1e5);

    /// <summary>Plane through the origin whose normal is +Y rotated by <paramref name="tilt"/>.</summary>
    private static Rig Place(ContactElement[] elements, double mass, double inertia, Quat tilt,
        double heightAbovePlane, IGroundProbe? probe = null)
    {
        var normal = tilt.Rotate(Vec3.UnitY);
        return new Rig
        {
            Elements = elements,
            Mass = mass,
            Inertia = inertia,
            Probe = probe ?? new PlaneGroundProbe(Vec3.Zero, normal),
            PlaneNormal = normal,
            State = new GroundContactState(normal * heightAbovePlane, Vec3.Zero, tilt, Vec3.Zero),
            States = new ContactElementState[elements.Length],
        };
    }

    private static ContactElement[] Rover(double halfTrack = 0.8, double front = 1.5, double rear = 1.5,
        double anchorY = -0.2, WheelKind kind = WheelKind.Free, double mu = ContactElement.WheelFrictionCoefficient,
        double maxSpeed = 0, double steer = 0) => new[]
    {
        Wheel("FL", new Vec3(-halfTrack, anchorY, front), kind, mu: mu, maxSpeed: maxSpeed, steer: steer),
        Wheel("FR", new Vec3(halfTrack, anchorY, front), kind, mu: mu, maxSpeed: maxSpeed, steer: steer),
        Wheel("RL", new Vec3(-halfTrack, anchorY, -rear), kind, mu: mu, maxSpeed: maxSpeed),
        Wheel("RR", new Vec3(halfTrack, anchorY, -rear), kind, mu: mu, maxSpeed: maxSpeed),
    };

    private const double RoverMass = 1000;
    private const double RoverInertia = 1500;

    private static double RestHeight(ContactElement e, double load, double anchorY) =>
        -anchorY + e.TravelMetres + e.RadiusMetres - load / e.SpringNPerMetre;

    // ── settle ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Settle_CentredCoM_EachWheelCarriesAQuarter()
    {
        var elements = Rover();
        var share = RoverMass * G / 4;
        var rig = Place(elements, RoverMass, RoverInertia, Quat.Identity, RestHeight(elements[0], share, -0.2) + 0.3);

        rig.Run(3.0, DriveCommand.None);
        var expected = share / elements[0].SpringNPerMetre;
        foreach (var s in rig.States)
        {
            Assert.True(s.InContact);
            Assert.InRange(s.CompressionMetres, expected * 0.98, expected * 1.02);
        }

        var lo = double.MaxValue;
        var hi = double.MinValue;
        rig.Run(1.0, DriveCommand.None, each: r => { lo = System.Math.Min(lo, r.Height); hi = System.Math.Max(hi, r.Height); });
        _output.WriteLine($"compression {rig.States[0].CompressionMetres:F4} m (predicted {expected:F4}); p2p after 3 s {(hi - lo) * 1000:F3} mm");
        Assert.True(hi - lo < 0.001, $"still moving: p2p {(hi - lo) * 1000:F3} mm");
    }

    [Fact]
    public void Settle_OffsetCoM_LoadFollowsLeverArms()
    {
        // Front axle 1.0 m ahead of the CoM, rear 1.5 m behind: the front carries 1.5/2.5 of the weight.
        var elements = Rover(front: 1.0, rear: 1.5);
        var rig = Place(elements, RoverMass, RoverInertia, Quat.Identity, RestHeight(elements[0], RoverMass * G / 4, -0.2) + 0.1);
        rig.Run(5.0, DriveCommand.None);

        var frontEach = RoverMass * G * 1.5 / 2.5 / 2;
        var rearEach = RoverMass * G * 1.0 / 2.5 / 2;
        // Rigid-body pitch moves both axles together by the same angle, so loads are within a small
        // tilt-geometry error of the statics answer.
        Assert.InRange(rig.States[0].LoadNewtons, frontEach * 0.98, frontEach * 1.02);
        Assert.InRange(rig.States[2].LoadNewtons, rearEach * 0.98, rearEach * 1.02);
        _output.WriteLine($"front {rig.States[0].LoadNewtons:F0} N (pred {frontEach:F0}), rear {rig.States[2].LoadNewtons:F0} N (pred {rearEach:F0})");
    }

    // ── wheel lift ────────────────────────────────────────────────────────────────────────

    /// <summary>A level plane with a pit, deeper than any element's reach, in the +X +Z quadrant.</summary>
    private sealed class PitProbe : IGroundProbe
    {
        private readonly PlaneGroundProbe _level = new(Vec3.Zero, Vec3.UnitY);
        private readonly PlaneGroundProbe _pit = new(new Vec3(0, -2, 0), Vec3.UnitY);

        public bool TryCast(Vec3 origin, Vec3 unitDirection, double maxLength, out GroundHit hit) =>
            origin.X > 0.5 && origin.Z > 0.5
                ? _pit.TryCast(origin, unitDirection, maxLength, out hit)
                : _level.TryCast(origin, unitDirection, maxLength, out hit);
    }

    [Fact]
    public void WheelLift_CornerOverAPit_ReportsNoContactAndOthersCarryTheWeight()
    {
        // CoM pulled towards the (−X, −Z) corner so it stays inside the remaining three-wheel triangle.
        var elements = new[]
        {
            Wheel("FL", new Vec3(-0.6, -0.2, 1.6)),
            Wheel("FR", new Vec3(1.0, -0.2, 1.6)),
            Wheel("RL", new Vec3(-0.6, -0.2, -1.0)),
            Wheel("RR", new Vec3(1.0, -0.2, -1.0)),
        };
        var rig = Place(elements, RoverMass, RoverInertia, Quat.Identity,
            RestHeight(elements[0], RoverMass * G / 3, -0.2), new PitProbe());
        rig.Run(5.0, DriveCommand.None);

        Assert.False(rig.States[1].InContact);
        Assert.Equal(0.0, rig.States[1].LoadNewtons, 9);
        var carried = rig.States[0].LoadNewtons + rig.States[2].LoadNewtons + rig.States[3].LoadNewtons;
        Assert.InRange(carried, RoverMass * G * 0.98, RoverMass * G * 1.02);
        Assert.Equal(3, rig.Summary.LoadedContactCount);
    }

    // ── tip-over ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TipOver_SidewaysSlope_TipsNearGeometricAngle()
    {
        // μ well above tan(tip angle), so the rover tips before it slides.
        const double halfTrack = 0.8;
        var level = Place(Rover(halfTrack, mu: 2.0), RoverMass, RoverInertia, Quat.Identity, 0.75);
        level.Run(4.0, new DriveCommand(0, 0, true));
        var comHeight = level.Height;
        var predicted = System.Math.Atan(halfTrack / comHeight) * 180 / System.Math.PI;

        double? tipped = null;
        double lastUpright = 0;
        for (var deg = 30.0; deg <= 75.0; deg += 1.0)
        {
            var tilt = Quat.FromAxisAngle(Vec3.UnitZ, deg * System.Math.PI / 180);
            var rig = Place(Rover(halfTrack, mu: 2.0), RoverMass, RoverInertia, tilt, comHeight + 0.01);
            rig.Run(8.0, new DriveCommand(0, 0, true));
            if (rig.TiltFromPlaneNormalDeg > 60)
            {
                tipped = deg;
                break;
            }

            lastUpright = deg;
        }

        _output.WriteLine($"CoM height {comHeight:F3} m, half track {halfTrack} m → predicted {predicted:F1}°; upright at {lastUpright}°, tipped at {tipped}°");
        Assert.NotNull(tipped);
        Assert.InRange(tipped!.Value, predicted * 0.9, predicted * 1.1);
    }

    // ── slopes ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Slope_BrakesOn_HoldsWithin5cmOver30s()
    {
        var tilt = Quat.FromAxisAngle(Vec3.UnitX, 10 * System.Math.PI / 180); // nose-down along +Z
        var rig = Place(Rover(), RoverMass, RoverInertia, tilt, 0.75);
        rig.Run(3.0, new DriveCommand(0, 0, true));
        var start = rig.State.Position;
        rig.Run(30.0, new DriveCommand(0, 0, true));
        var drift = (rig.State.Position - start).Magnitude;
        _output.WriteLine($"10° brakes on: drift {drift * 1000:F2} mm over 30 s");
        Assert.True(drift < 0.05, $"drift {drift:F4} m");
    }

    [Fact]
    public void Slope_FreeWheelsNoBrakes_RollDownAtGSinThetaLessRollingResistance_and_hold_below_the_rolling_resistance_angle()
    {
        var theta = 10 * System.Math.PI / 180;
        var tilt = Quat.FromAxisAngle(Vec3.UnitX, theta);
        var rig = Place(Rover(), RoverMass, RoverInertia, tilt, 0.75);
        rig.Run(2.0, DriveCommand.None);
        var v0 = rig.State.Velocity.Magnitude;
        rig.Run(2.0, DriveCommand.None);
        var measured = (rig.State.Velocity.Magnitude - v0) / 2.0;
        var predicted = G * (System.Math.Sin(theta) - GroundContactDynamics.RollingResistanceCoefficient * System.Math.Cos(theta));
        _output.WriteLine($"downhill accel {measured:F3} m/s² (pred {predicted:F3})");
        Assert.InRange(measured, predicted * 0.9, predicted * 1.1);

        // atan(Crr) = 1.15 deg: a coasting rover sits still on 0.5 deg, as a real one does.
        var shallow = Quat.FromAxisAngle(Vec3.UnitX, 0.5 * System.Math.PI / 180);
        var held = Place(Rover(), RoverMass, RoverInertia, shallow, 0.75);
        held.Run(3.0, DriveCommand.None);
        var start = held.State.Position;
        held.Run(30.0, DriveCommand.None);
        var drift = (held.State.Position - start).Magnitude;
        _output.WriteLine($"0.5 deg coasting: drift {drift * 1000:F3} mm over 30 s");
        Assert.True(drift < 0.005, $"drift {drift:F4} m");
    }

    // ── drive ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Drive_Motorized_ReachesSpeedLimit()
    {
        var rig = Place(Rover(kind: WheelKind.Motorized, maxSpeed: 5.0), RoverMass, RoverInertia, Quat.Identity, 0.75);
        rig.Run(2.0, DriveCommand.None);
        rig.Run(20.0, new DriveCommand(1, 0, false));
        var speed = rig.State.Velocity.Magnitude;
        _output.WriteLine($"top speed {speed:F3} m/s of 5.0; forward component {rig.State.Velocity.Z:F3}");
        Assert.InRange(speed, 4.5, 5.5);
        Assert.True(rig.State.Velocity.Z > 4.5, "drives along +Z");
    }

    [Fact]
    public void Drive_Steer_ChangesHeading()
    {
        var rig = Place(Rover(kind: WheelKind.Motorized, maxSpeed: 5.0, steer: 0.4), RoverMass, RoverInertia, Quat.Identity, 0.75);
        rig.Run(2.0, DriveCommand.None);
        rig.Run(10.0, new DriveCommand(1, 1, false));
        var forward = rig.State.Attitude.Rotate(Vec3.UnitZ);
        var heading = System.Math.Atan2(forward.X, forward.Z) * 180 / System.Math.PI;
        _output.WriteLine($"heading change {heading:F1}° after 10 s full steer; tilt {rig.TiltFromPlaneNormalDeg:F1}°");
        Assert.True(System.Math.Abs(heading) > 20);
        Assert.True(rig.TiltFromPlaneNormalDeg < 30);
    }

    /// <summary>
    /// Plan 227: a positive steer command turns the craft to the right on screen, whatever the craft's own frame. The sim
    /// frame is mirrored on screen (docs/23 1.2), so right is a positive rotation about the ground normal, the same sense
    /// as a positive yaw command. Heading here is the nose's angle about world +Y (up) from world +Z: right is positive.
    /// </summary>
    [Fact]
    public void Drive_PositiveSteer_TurnsRight_InTheRoverFrameAndTheSphFrame()
    {
        var rig = Place(Rover(kind: WheelKind.Motorized, maxSpeed: 5.0, steer: 0.4), RoverMass, RoverInertia, Quat.Identity, 0.75);
        rig.Run(2.0, DriveCommand.None);
        rig.Run(6.0, new DriveCommand(1, 1, false));
        var nose = rig.State.Attitude.Rotate(Vec3.UnitZ);
        // Plan 278: this frame is right-handed with up +Y, so a turn to the right is clockwise seen from above, a rotation about -Y. atan2(x, z) is the
        // counterclockwise angle from +Z (the plan 227 reading of it as the compass turned every steered craft left); clockwise is its negative.
        var clockwise = -System.Math.Atan2(nose.X, nose.Z) * 180 / System.Math.PI;
        _output.WriteLine($"rover frame: clockwise heading change {clockwise:F1} deg");
        Assert.True(clockwise > 20, $"clockwise turn {clockwise:F1}");

        // The same steer in the SPH layout: up is body +Z, the nose is body -Y, wheel axes point along body -Z.
        var sphQ = Quat.FromAxisAngle(Vec3.UnitX, -System.Math.PI / 2);
        ContactElement W(string id, double x, double y, double steer) =>
            new(id, WheelKind.Motorized, new Vec3(x, y, -0.2), new Vec3(0, 0, -1), new Vec3(0, -1, 0), 0.2, 0.35, 50_000, 7_000,
                true, 20_000, steer, 5.0, ContactElement.WheelFrictionCoefficient, 1e5);
        var sphElements = new[] { W("FL", -0.8, -1.5, 0.4), W("FR", 0.8, -1.5, 0.4), W("RL", -0.8, 1.5, 0), W("RR", 0.8, 1.5, 0) };
        var sphRig = new Rig
        {
            Elements = sphElements,
            Mass = RoverMass,
            Inertia = RoverInertia,
            Probe = new PlaneGroundProbe(Vec3.Zero, Vec3.UnitY),
            PlaneNormal = Vec3.UnitY,
            State = new GroundContactState(Vec3.UnitY * 0.75, Vec3.Zero, sphQ, Vec3.Zero),
            States = new ContactElementState[sphElements.Length],
        };
        sphRig.Run(2.0, DriveCommand.None);
        sphRig.Run(6.0, new DriveCommand(1, 1, false));
        var sphNose = sphRig.State.Attitude.Rotate(new Vec3(0, -1, 0));
        var sphClockwise = -System.Math.Atan2(sphNose.X, sphNose.Z) * 180 / System.Math.PI;
        _output.WriteLine($"SPH frame: clockwise heading change {sphClockwise:F1} deg");
        Assert.True(sphClockwise > 20, $"clockwise turn {sphClockwise:F1}");
    }

    [Fact]
    public void Drive_FourWheelSteerWithRearReversed_TurnsInsteadOfCrabbing()
    {
        // All four wheels steer; the rear pair carries SteerSign = -1 (autoSteeringAdjust).
        var elements = Rover(kind: WheelKind.Motorized, maxSpeed: 5.0, steer: 0.4);
        elements[2] = elements[2] with { SteerRangeRadians = 0.4, SteerSign = -1 };
        elements[3] = elements[3] with { SteerRangeRadians = 0.4, SteerSign = -1 };
        var rig = Place(elements, RoverMass, RoverInertia, Quat.Identity, 0.75);
        rig.Run(2.0, DriveCommand.None);
        rig.Run(5.0, new DriveCommand(1, 1, false));
        var forward = rig.State.Attitude.Rotate(Vec3.UnitZ);
        var heading = System.Math.Atan2(forward.X, forward.Z) * 180 / System.Math.PI;
        _output.WriteLine($"four-wheel steer: heading change {heading:F1} deg in 5 s");
        Assert.True(System.Math.Abs(heading) > 30);

        // The same with all four steering the same way crabs: little heading change.
        var crab = Rover(kind: WheelKind.Motorized, maxSpeed: 5.0, steer: 0.4);
        crab[2] = crab[2] with { SteerRangeRadians = 0.4 };
        crab[3] = crab[3] with { SteerRangeRadians = 0.4 };
        var crabRig = Place(crab, RoverMass, RoverInertia, Quat.Identity, 0.75);
        crabRig.Run(2.0, DriveCommand.None);
        crabRig.Run(5.0, new DriveCommand(1, 1, false));
        var crabForward = crabRig.State.Attitude.Rotate(Vec3.UnitZ);
        Assert.True(System.Math.Abs(System.Math.Atan2(crabForward.X, crabForward.Z) * 180 / System.Math.PI) < 5);
    }

    [Fact]
    public void Drive_FreeWheelsAndLegs_DoNotAccelerateOnThrottle()
    {
        var free = Place(Rover(kind: WheelKind.Free), RoverMass, RoverInertia, Quat.Identity, 0.75);
        free.Run(2.0, DriveCommand.None);
        free.Run(5.0, new DriveCommand(1, 0, false));
        Assert.True(free.State.Velocity.Magnitude < 0.01);

        var lander = Lander();
        lander.Run(3.0, DriveCommand.None);
        lander.Run(5.0, new DriveCommand(1, 1, false));
        Assert.True(lander.State.Velocity.Magnitude < 0.01);
    }

    // ── legs ──────────────────────────────────────────────────────────────────────────────

    private const double LanderMass = 2000;

    private static ContactElement Leg(string id, Vec3 anchor, double dampingFraction) =>
        new(id, WheelKind.Leg, anchor, new Vec3(0, -1, 0), Vec3.UnitZ, 0.5, 0.1, 40_000,
            dampingFraction * 2 * System.Math.Sqrt(40_000 * LanderMass / 4), false, 0, 0, 0,
            ContactElement.LegFrictionCoefficient, 1e5);

    private static Rig Lander(Quat? tilt = null, double height = 1.6, double dampingFraction = 1.0, double verticalSpeed = 0)
    {
        var legs = new[]
        {
            Leg("L1", new Vec3(1.5, -1.0, 1.5), dampingFraction),
            Leg("L2", new Vec3(-1.5, -1.0, 1.5), dampingFraction),
            Leg("L3", new Vec3(1.5, -1.0, -1.5), dampingFraction),
            Leg("L4", new Vec3(-1.5, -1.0, -1.5), dampingFraction),
        };
        var rig = Place(legs, LanderMass, 4000, tilt ?? Quat.Identity, height);
        rig.State = rig.State with { Velocity = rig.PlaneNormal * -verticalSpeed };
        return rig;
    }

    [Fact]
    public void Legs_SettleOnFeetAndDoNotDriftOn10Degrees()
    {
        var level = Lander();
        level.Run(4.0, DriveCommand.None);
        Assert.All(level.States, s => Assert.True(s.InContact));

        var rig = Lander(Quat.FromAxisAngle(Vec3.UnitX, 10 * System.Math.PI / 180));
        rig.Run(3.0, DriveCommand.None);
        var start = rig.State.Position;
        rig.Run(30.0, DriveCommand.None);
        var drift = (rig.State.Position - start).Magnitude;
        _output.WriteLine($"lander on 10°: drift {drift * 1000:F3} mm over 30 s");
        Assert.True(drift < 0.001, $"drift {drift * 1000:F3} mm");
    }

    [Fact]
    public void Legs_3msTouchdownAbsorbed_10msBottomsOutAndReportsClosingSpeed()
    {
        // Feet start just above the ground: reach is travel + radius = 0.6 m below anchors at −1.0.
        var soft = Lander(height: 1.61, dampingFraction: 0.5, verticalSpeed: 3);
        soft.Run(5.0, DriveCommand.None);
        Assert.False(soft.Summary.AnyBottomedOut);
        Assert.All(soft.States, s => Assert.True(s.InContact));

        var hard = Lander(height: 1.61, dampingFraction: 0.5, verticalSpeed: 10);
        hard.Run(5.0, DriveCommand.None);
        _output.WriteLine($"10 m/s touchdown: bottomed {hard.Summary.AnyBottomedOut}, closing {hard.Summary.PeakBottomOutClosingSpeed:F2} m/s");
        Assert.True(hard.Summary.AnyBottomedOut);
        Assert.InRange(hard.Summary.PeakBottomOutClosingSpeed, 1.0, 10.0);
    }

    // ── invariance ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void SettledHeight_IsTheSameForOuterSteps0p02And0p05()
    {
        var a = Place(Rover(), RoverMass, RoverInertia, Quat.Identity, 0.9);
        a.Run(5.0, DriveCommand.None, outerStep: 0.02);
        var b = Place(Rover(), RoverMass, RoverInertia, Quat.Identity, 0.9);
        b.Run(5.0, DriveCommand.None, outerStep: 0.05);
        Assert.True(System.Math.Abs(a.Height - b.Height) < 0.001, $"{a.Height:F5} vs {b.Height:F5}");
    }

    // ── §D settle sweep over the corpus ───────────────────────────────────────────────────

    [Trait("Tier", "Install")]
    [InstallFact]
    public void SpringRule_CorpusPartsAtRatedLoad_NeitherBottomOutNorFloat()
    {
        var specs = CorpusWheelSpecs();
        if (specs == null)
            return;

        _output.WriteLine($"C = {WheelSuspension.SpringNormalisingConstant}");
        _output.WriteLine("part | kind | springRatio | travel m | maxLoad t | compression/travel at rated load");
        foreach (var (name, spec) in specs)
            _output.WriteLine($"{name} | {spec.Kind} | {spec.SpringRatio} | {spec.SuspensionDistanceMetres} | {spec.MaximumLoadTonnes} | {WheelSuspension.RatedLoadCompressionFraction(spec):F3}");

        Assert.Equal(13, specs.Count);
        Assert.All(specs, p =>
        {
            var f = WheelSuspension.RatedLoadCompressionFraction(p.Spec);
            Assert.InRange(f, 0.10, 0.999);
        });
    }

    internal static List<(string Name, WheelSpec Spec)>? CorpusWheelSpecs()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var gameData = Path.Combine(root, "GameData");
        if (!Directory.Exists(gameData))
            return null;

        var index = Periapsis.Data.Parts.PartConfigIndex.BuildFromGameData(gameData, out _);
        var result = new List<(string, WheelSpec)>();
        foreach (var entry in index.Entries.Values)
        {
            if (!entry.Path.Contains(Path.Combine("Squad", "Parts"), StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var node in entry.File.Nodes)
                if (PartDefinition.TryParse(node, out var def) && def != null && WheelPartData.TryParseWheel(def, out var spec))
                    result.Add((def.JoinKey, spec));
        }

        result.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return result;
    }

    // ── site surfaces (plan 069) ──────────────────────────────────────────────────────────

    /// <summary>
    /// Plan 069 Verification: a 0.43 m step (the measured End09 to Section4 joint) approached at
    /// 20 m/s, with each element's site plane reported the way the presentation layer's lead ray does
    /// it: once the point a frame ahead of the anchor is past the edge, the slab top is that element's
    /// surface. The rover must climb: no bottom-out closing speed above the impact tolerance, no flip,
    /// and the body ends 0.43 m higher.
    /// </summary>
    [Fact]
    public void Step043_At20ms_WithLeadRayPlanes_ClimbsWithoutImpact()
    {
        const double stepHeight = 0.43;
        const double edgeZ = 10.0;
        const double speed = 20.0;
        const double frame = 0.02;
        var elements = Rover();
        var share = RoverMass * G / 4;
        var rest = RestHeight(elements[0], share, -0.2);
        var rig = Place(elements, RoverMass, RoverInertia, Quat.Identity, rest);
        rig.Run(2.0, DriveCommand.None);
        var settled = rig.Height;
        rig.State = rig.State with { Velocity = new Vec3(0, 0, speed) };

        var maxPitch = 0.0;
        var peakClosing = 0.0;
        var steps = (int)System.Math.Round(4.0 / frame);
        for (var i = 0; i < steps; i++)
        {
            var probes = new IGroundProbe?[elements.Length];
            for (var k = 0; k < elements.Length; k++)
            {
                var anchor = rig.State.Position + rig.State.Attitude.Rotate(elements[k].AnchorVesselFrame);
                var lead = anchor + rig.State.Velocity * frame;
                if (lead.Z >= edgeZ)
                    probes[k] = new BoundedPlaneGroundProbe(new Vec3(lead.X, stepHeight, lead.Z), Vec3.UnitY, 2.0);
            }
            (rig.State, var summary) = GroundContactDynamics.Step(
                rig.State, rig.Mass, rig.Inertia, new Vec3(0, -G, 0), rig.Elements, rig.States, rig.Probe,
                DriveCommand.None, frame, default, probes);
            peakClosing = System.Math.Max(peakClosing, summary.PeakBottomOutClosingSpeed);
            maxPitch = System.Math.Max(maxPitch, rig.TiltFromPlaneNormalDeg);
        }

        _output.WriteLine($"settled {settled:F3} m, after the step {rig.Height:F3} m, peak bottom-out closing {peakClosing:F2} m/s, max tilt {maxPitch:F1} deg, z {rig.State.Position.Z:F1}");
        Assert.True(rig.State.Position.Z > edgeZ + 5, "did not cross the step");
        Assert.True(peakClosing < 3.0, $"bottom-out closing {peakClosing:F2} m/s is an impact");
        Assert.True(maxPitch < 20, $"tilt {maxPitch:F1} deg");
        Assert.InRange(rig.Height - settled, stepHeight - 0.03, stepHeight + 0.03);
    }

    private const double HullCacheRadius = 6.0e5;

    private static (GroundContactState State, Vec3[] Corners) HullCacheFixture(double heightAbovePlane, double downSpeed)
    {
        var corners = new[] { new Vec3(-1, -1, -1), new Vec3(1, -1, -1), new Vec3(-1, -1, 1), new Vec3(1, -1, 1), new Vec3(0, 1, 0) };
        var state = new GroundContactState(Vec3.UnitY * (HullCacheRadius + 1.0 + heightAbovePlane), Vec3.UnitY * -downSpeed, Quat.Identity, Vec3.Zero);
        return (state, corners);
    }

    /// <summary>Plan 1481: the hull casts of a craft standing still are made once and reused for a few steps, and the settled craft ends where the uncached solve ends.</summary>
    [Fact]
    public void Resting_hull_reuses_its_casts_and_ends_where_the_uncached_solve_does()
    {
        var probe = new PlaneGroundProbe(Vec3.UnitY * HullCacheRadius, Vec3.UnitY);
        var (stateA, corners) = HullCacheFixture(0.0, 0.0);
        var stateB = stateA;
        var statesA = new ContactElementState[corners.Length];
        var statesB = new ContactElementState[corners.Length];
        var cache = new GroundContactDynamics.HullPlaneCache();
        for (var i = 0; i < 400; i++)
        {
            stateA = GroundContactDynamics.Step(stateA, 1000, 1000, new Vec3(0, -9.81, 0), Array.Empty<ContactElement>(), Array.Empty<ContactElementState>(), probe,
                DriveCommand.None, 0.02, default, null, corners, statesA, null, null, 0.0, null).State;
            stateB = GroundContactDynamics.Step(stateB, 1000, 1000, new Vec3(0, -9.81, 0), Array.Empty<ContactElement>(), Array.Empty<ContactElementState>(), probe,
                DriveCommand.None, 0.02, default, null, corners, statesB, null, null, 0.0, cache).State;
        }
        _output.WriteLine($"casts {cache.Casts}, reuses {cache.Reuses}, uncached y {stateA.Position.Y:F6}, cached y {stateB.Position.Y:F6}");
        Assert.True(cache.Reuses > 200, $"reuses {cache.Reuses}");
        Assert.True(cache.Casts < 100, $"casts {cache.Casts}");
        Assert.True((stateA.Position - stateB.Position).Magnitude < 1e-3, "cached rest position differs");
    }

    /// <summary>Plan 1481: a falling craft is never served from the cache.</summary>
    [Fact]
    public void Moving_hull_casts_every_step()
    {
        var probe = new PlaneGroundProbe(Vec3.UnitY * HullCacheRadius, Vec3.UnitY);
        var (state, corners) = HullCacheFixture(5.0, 3.0);
        var states = new ContactElementState[corners.Length];
        var cache = new GroundContactDynamics.HullPlaneCache();
        for (var i = 0; i < 10; i++)
            state = GroundContactDynamics.Step(state, 1000, 1000, new Vec3(0, -9.81, 0), Array.Empty<ContactElement>(), Array.Empty<ContactElementState>(), probe,
                DriveCommand.None, 0.02, default, null, corners, states, null, null, 0.0, cache).State;
        Assert.Equal(0, cache.Reuses);
        Assert.Equal(10, cache.Casts);
    }
}
