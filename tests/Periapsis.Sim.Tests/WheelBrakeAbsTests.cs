// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 802: anti-lock wheel brakes. A braked wheel keeps part of its grip for holding sideways, so a craft braking from landing speed stops straight and keeps steering.</summary>
public class WheelBrakeAbsTests
{
    private const double G = 9.81;
    private readonly ITestOutputHelper _out;
    public WheelBrakeAbsTests(ITestOutputHelper o) => _out = o;

    private static ContactElement Wheel(string id, Vec3 anchor, bool brakes) =>
        new(id, WheelKind.Free, anchor, new Vec3(0, -1, 0), new Vec3(0, 0, 1), 0.3, 0.18, 500_000, 30_000,
            brakes, brakes ? 1e6 : 0.0, 0, 0, ContactElement.WheelFrictionCoefficient, 1e6);

    private static ContactElement[] PlaneGear() => new[]
    {
        Wheel("N", new Vec3(0, -1.0, 3.0), false),
        Wheel("L", new Vec3(-2.0, -1.0, -1.0), true),
        Wheel("R", new Vec3(2.0, -1.0, -1.0), true),
    };

    /// <summary>Settles a 19 t plane on a level runway, gives it 60 m/s along its nose turned yawDeg off its heading (a crab), brakes, runs to a stop.</summary>
    private (double Distance, double HeadingChangeDeg, double Seconds) Brake(bool antiLock, double yawDeg)
    {
        const double mass = 19_000, inertia = 200_000, dt = 0.02;
        var elements = PlaneGear();
        var states = new ContactElementState[elements.Length];
        var probe = new PlaneGroundProbe(Vec3.Zero, Vec3.UnitY);
        var state = new GroundContactState(new Vec3(0, 1.1, 0), Vec3.Zero, Quat.Identity, Vec3.Zero);
        for (var i = 0; i < 150; i++)
            (state, _) = GroundContactDynamics.Step(state, mass, inertia, new Vec3(0, -G, 0), elements, states, probe, DriveCommand.None, dt);

        var yaw = yawDeg * System.Math.PI / 180;
        state = state with { Velocity = new Vec3(60 * System.Math.Sin(yaw), 0, 60 * System.Math.Cos(yaw)) };
        var start = state.Position;
        var heading0 = Heading(state);
        var command = new DriveCommand(0, 0, true, null, AntiLockOff: !antiLock);
        var t = 0.0;
        while (state.Velocity.Magnitude > 0.5 && t < 60)
        {
            (state, _) = GroundContactDynamics.Step(state, mass, inertia, new Vec3(0, -G, 0), elements, states, probe, command, dt);
            t += dt;
        }

        var distance = (state.Position - start).Magnitude;
        var change = System.Math.Abs(System.Math.IEEERemainder(Heading(state) - heading0, 2 * System.Math.PI)) * 180 / System.Math.PI;
        return (distance, change, t);
    }

    private static double Heading(GroundContactState s)
    {
        var f = s.Attitude.Rotate(Vec3.UnitZ);
        return System.Math.Atan2(f.X, f.Z);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(3.0)]
    public void Braking_from_landing_speed_with_and_without_anti_lock(double yawDeg)
    {
        var locked = Brake(false, yawDeg);
        var abs = Brake(true, yawDeg);
        _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "crab {0} deg: locked {1:F1} m in {2:F1} s, heading change {3:F2} deg; anti-lock {4:F1} m in {5:F1} s, heading change {6:F2} deg",
            yawDeg, locked.Distance, locked.Seconds, locked.HeadingChangeDeg, abs.Distance, abs.Seconds, abs.HeadingChangeDeg));
        // A crabbed craft turns to follow its track (3 deg of it, with some overshoot); locked wheels let it spin right round.
        Assert.True(abs.HeadingChangeDeg < 2.0 + 3.0 * yawDeg, $"anti-lock swung {abs.HeadingChangeDeg:F2} deg");
        // A crabbed locked craft spins and stops short by sliding broadside, so the fair baseline is locked wheels braking straight.
        var baseline = yawDeg > 0 ? Brake(false, 0.0).Distance : locked.Distance;
        Assert.True(abs.Distance < baseline * 1.25 + 1.0, $"anti-lock {abs.Distance:F1} m against locked straight {baseline:F1} m");
        if (yawDeg > 0)
            Assert.True(abs.HeadingChangeDeg * 5 < locked.HeadingChangeDeg);
    }

    [Fact]
    public void Anti_lock_only_takes_torque_away_a_weak_brake_stays_weak()
    {
        var weak = new[] { Wheel("L", new Vec3(-2, -1, -1), true) with { BrakeForceLimitNewtons = 5_000 } };
        var load = new[] { weak[0], Wheel("R", new Vec3(2, -1, -1), false), Wheel("N", new Vec3(0, -1, 3), false) };
        var states = new ContactElementState[3];
        var probe = new PlaneGroundProbe(Vec3.Zero, Vec3.UnitY);
        var state = new GroundContactState(new Vec3(0, 1.1, 0), new Vec3(0, 0, 20), Quat.Identity, Vec3.Zero);
        var brake = new DriveCommand(0, 0, true);
        for (var i = 0; i < 100; i++)
            (state, _) = GroundContactDynamics.Step(state, 19_000, 200_000, new Vec3(0, -G, 0), load, states, probe, brake, 0.02);
        var withAbs = state.Velocity.Z;

        state = new GroundContactState(new Vec3(0, 1.1, 0), new Vec3(0, 0, 20), Quat.Identity, Vec3.Zero);
        states = new ContactElementState[3];
        for (var i = 0; i < 100; i++)
            (state, _) = GroundContactDynamics.Step(state, 19_000, 200_000, new Vec3(0, -G, 0), load, states, probe, brake with { AntiLockOff = true }, 0.02);
        _out.WriteLine($"weak brake: speed after 2 s {withAbs:F3} (anti-lock) against {state.Velocity.Z:F3} (locked)");
        Assert.True(System.Math.Abs(withAbs - state.Velocity.Z) < 0.05);
    }

    [InstallFact]
    [Trait("Tier", "Install")]
    public void The_stock_plane_brakes_straight_on_the_runway_with_anti_lock()
    {
        var abs = RunwayBrake(true);
        var locked = RunwayBrake(false);
        if (abs is null || locked is null)
            return;
        _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "Aeris 4A runway, 60 m/s: locked {0:F1} m, heading change {1:F2} deg; anti-lock {2:F1} m, heading change {3:F2} deg",
            locked.Value.Distance, locked.Value.HeadingChangeDeg, abs.Value.Distance, abs.Value.HeadingChangeDeg));
        Assert.True(abs.Value.HeadingChangeDeg < 3.0);
        Assert.True(abs.Value.Distance < locked.Value.Distance * 1.25 + 2.0);
    }

    private (double Distance, double HeadingChangeDeg)? RunwayBrake(bool antiLock)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft");
        if (!File.Exists(craft)) return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft,
            RequestRunway = true, SpawnOnPad = true,
        });
        var s = r.Session;
        s.AntiLockBrakes = antiLock;
        s.StabilityAssistEnabled = false;
        for (var i = 0; i < 150; i++) s.Step(0.02);
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var up = phys.Position.Normalized;
        var theta = body.RotationAngleAt(s.UniversalTime);
        var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
        var forward = (nose - up * Vec3.Dot(nose, up)).Normalized;
        var surface = Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
        s.SetPrimaryPhysicsOnGround(phys with { Velocity = surface + forward * 60.0 });
        s.BrakeLatched = true;
        var p0 = phys.Position;
        var h0 = HeadingOf(s, up);
        for (var i = 0; i < 60 * 50 && SurfaceSpeed(s) > 0.5; i++) s.Step(0.02);
        Assert.True(s.TryPrimaryPhys(out var end, out _));
        _ = theta;
        return ((end.Position - p0).Magnitude, System.Math.Abs(System.Math.IEEERemainder(HeadingOf(s, up) - h0, 2 * System.Math.PI)) * 180 / System.Math.PI);
    }

    private static double SurfaceSpeed(DemoFreePlaySession s)
    {
        s.TryPrimaryPhys(out var p, out var body);
        return (p.Velocity - Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(p.Position, body.RotationPeriod)).Magnitude;
    }

    private static double HeadingOf(DemoFreePlaySession s, Vec3 up)
    {
        var f = s.ControlAttitude.Rotate(Vec3.UnitZ);
        f -= up * Vec3.Dot(f, up);
        var east = Vec3.Cross(Vec3.UnitZ, up).Normalized;
        var north = Vec3.Cross(up, east).Normalized;
        return System.Math.Atan2(Vec3.Dot(f, east), Vec3.Dot(f, north));
    }
}
