// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 388: the planted flag's collider (a pole and a base, not a 1 m sphere), a jump that is the same push on every body, and walking speed that is the same on every body and after
/// control has gone away and come back.
/// </summary>
public class EvaFlagAndJump388Tests
{
    private readonly ITestOutputHelper _output;

    public EvaFlagAndJump388Tests(ITestOutputHelper output) => _output = output;

    private const double HomeMu = 3.5316e12, HomeRadius = 600_000.0;
    private const double LowMu = 6.5138e10, LowRadius = 200_000.0; // surface gravity 1.63 m/s^2

    private static void Run(DemoFreePlaySession session, double seconds, EvaInput? hold = null)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
        {
            if (hold is { } input)
                session.SetEvaInputOverride(input, 1);
            session.Step(0.02);
        }
    }

    private static DemoFreePlaySession Outside(double mu, double radius)
    {
        var session = EvaSessionTests.CreatePodOnTheGround(mu, radius);
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        Run(session, 1.0);
        Assert.True(session.EvaOnGround);
        Run(session, 1.5, new EvaInput(Forward: -1));
        Run(session, 0.5);
        return session;
    }

    private static double Altitude(DemoFreePlaySession session, double radius)
    {
        session.TryPrimaryPhys(out var phys, out _);
        return phys.Position.Magnitude - radius;
    }

    /// <summary>The peak height of one jump, and how long it lasted, s.</summary>
    private static (double Peak, double Airtime) Jump(DemoFreePlaySession session, double radius)
    {
        var start = Altitude(session, radius);
        var peak = 0.0;
        Run(session, 0.02, new EvaInput(Jump: 1));
        var t = 0.02;
        while (!session.EvaOnGround && t < 30)
        {
            session.Step(0.02);
            t += 0.02;
            peak = System.Math.Max(peak, Altitude(session, radius) - start);
        }
        return (peak, t);
    }

    private static double WalkedMetres(DemoFreePlaySession session, double seconds, EvaInput input)
    {
        session.TryPrimaryPhys(out var start, out var body);
        Run(session, seconds, input);
        session.TryPrimaryPhys(out var end, out _);
        var a = BodyFixedFrame.FromInertial(start.Position, body.RotationAngleAt(start.UniversalTime));
        var b = BodyFixedFrame.FromInertial(end.Position, body.RotationAngleAt(end.UniversalTime));
        return (b - a).Magnitude;
    }

    [Fact]
    public void A_jump_is_the_same_push_on_a_weak_body_so_it_goes_much_higher_and_lasts_longer()
    {
        var home = Jump(Outside(HomeMu, HomeRadius), HomeRadius);
        var low = Jump(Outside(LowMu, LowRadius), LowRadius);
        _output.WriteLine($"home: peak {home.Peak:F2} m, {home.Airtime:F2} s; low gravity (1.63 m/s^2): peak {low.Peak:F2} m, {low.Airtime:F2} s");
        var v = EvaMotion.JumpSpeedMetresPerSecond(EvaMotion.MassKg(EvaMotion.PropellantCapacityUnits));
        Assert.InRange(home.Peak, v * v / (2 * 9.81) * 0.9, v * v / (2 * 9.81) * 1.1);
        Assert.InRange(low.Peak, v * v / (2 * 1.63) * 0.9, v * v / (2 * 1.63) * 1.1);
        Assert.True(low.Peak > home.Peak * 5.0);
        Assert.True(low.Airtime > home.Airtime * 5.0);
    }

    [Fact]
    public void Walking_speed_is_the_constant_on_every_body_and_after_control_leaves_and_returns()
    {
        var home = WalkedMetres(Outside(HomeMu, HomeRadius), 4.0, new EvaInput(Forward: -1)) / 4.0;
        var low = Outside(LowMu, LowRadius);
        var first = WalkedMetres(low, 4.0, new EvaInput(Forward: -1)) / 4.0;

        // Board and step out again (the control switches the space-centre round trip does too), then walk.
        Assert.Null(low.SwitchControlTo(1)); // the pod
        Run(low, 1.0);
        Assert.Null(low.SwitchControlTo(1)); // the person again
        Assert.Equal(VesselKind.Eva, low.PrimaryKind);
        Run(low, 1.0);
        var again = WalkedMetres(low, 4.0, new EvaInput(Forward: -1)) / 4.0;
        _output.WriteLine($"walk m/s: home {home:F3}, low gravity {first:F3}, low after board and out again {again:F3}");
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, home, 0.05);
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, first, 0.05);
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, again, 0.05);
    }

    [Fact]
    public void A_planted_flag_collides_by_its_pole_and_base_not_a_one_metre_sphere()
    {
        var session = Outside(HomeMu, HomeRadius);
        Assert.Null(session.PlantFlag("Flag 1"));
        var index = session.World.Vessels.Count - 1;
        // The flag's age: none for the craft or the person, 0 when planted, and the age of the time since.
        Assert.Null(session.FlagPlantAgeSeconds(0));
        Assert.InRange(session.FlagPlantAgeSeconds(index) ?? -1.0, 0.0, 1e-6);
        Run(session, 2.0);
        var age = session.FlagPlantAgeSeconds(index);
        Assert.NotNull(age);
        Assert.InRange(age!.Value, 1.9, 2.1);
        Assert.Null(session.FlagPlantAgeSeconds(index - 1));
        Assert.Null(session.FlagPlantAgeSeconds(index + 1));
        var boxes = session.PartBoxesOf(index);
        Assert.NotEmpty(boxes);
        foreach (var b in boxes)
        {
            Assert.True(b.Box.HalfExtents.X <= 0.2 && b.Box.HalfExtents.Z <= 0.2, "no box wider than the pole's capsule");
            Assert.True(b.Box.HalfExtents.Y <= 0.5 + 1e-9, "no taller than the install's pole collider (1.0 m)");
        }
        Assert.Contains(boxes, b => b.Box.HalfExtents.Y > 0.4 && b.Box.HalfExtents.X <= DemoFreePlaySession.FlagPoleHalfWidthMetres + 1e-9);

        // The flag stands a metre ahead of where they planted it: walking at it, they stop at the pole (0.1 + 0.35 m), not 1.35 m from it.
        var flagFoot = session.World.Vessels[index].LandedBodyFixed!.Value;
        Run(session, 3.0, new EvaInput(Forward: 1));
        session.TryPrimaryPhys(out var phys, out var body);
        var gap = (BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime)) - flagFoot).Magnitude;
        _output.WriteLine($"person to flag foot after walking at it: {gap:F2} m");
        Assert.InRange(gap, 0.3, 0.7);
    }

    [Theory]
    [InlineData(HomeMu, HomeRadius)]
    [InlineData(LowMu, LowRadius)]
    public void Walking_up_a_steep_slope_stays_a_walk_at_the_constant_speed(double mu, double radius)
    {
        // A 30 degree slope under a person walking at it: the rise (1 m/s) is the ground's, not a launch. Plan 358's standing test read the speed along the radial up, so
        // anything steeper than about 14 degrees made walking a ballistic hop, gliding at walk speed with no control for as long as gravity took (long on a weak body).
        var session = Outside(mu, radius);
        session.TryPrimaryPhys(out var a, out var body);
        Run(session, 0.5, new EvaInput(Forward: -1));
        session.TryPrimaryPhys(out var b, out _);
        var bodyFixedA = BodyFixedFrame.FromInertial(a.Position, body.RotationAngleAt(a.UniversalTime));
        var bodyFixedB = BodyFixedFrame.FromInertial(b.Position, body.RotationAngleAt(b.UniversalTime));
        var up = bodyFixedB.Normalized;
        var facing = (bodyFixedB - bodyFixedA);
        facing = (facing - up * Vec3.Dot(facing, up)).Normalized;
        var tilt = System.Math.PI / 6;
        var normal = up * System.Math.Cos(tilt) - facing * System.Math.Sin(tilt);
        session.SetEvaGroundProbeOverride(new PlaneGroundProbe(bodyFixedB - up * EvaMotion.RadiusMetres, normal));

        var airborne = 0;
        var start = BodyFixedFrame.FromInertial(b.Position, body.RotationAngleAt(b.UniversalTime));
        var t0 = b.UniversalTime;
        for (var i = 0; i < 150; i++)
        {
            session.SetEvaInputOverride(new EvaInput(Forward: -1), 1);
            session.Step(0.02);
            if (!session.EvaOnGround)
            {
                airborne++;
            }
        }
        session.TryPrimaryPhys(out var c, out _);
        var end = BodyFixedFrame.FromInertial(c.Position, body.RotationAngleAt(c.UniversalTime));
        var speed = (end - start).Magnitude / (c.UniversalTime - t0);
        _output.WriteLine($"slope walk: speed {speed:F3} m/s, airborne steps {airborne} of 150");
        Assert.Equal(0, airborne);
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, speed, 0.1);
    }
}
