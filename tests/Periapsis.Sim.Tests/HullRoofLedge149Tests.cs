// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 149: per-hull-point probes. A box rests on a building ledge found by its own hull points, with the terrain
/// 5 m below (out of the CoM gating cast's reach). Fixture as <see cref="HullContact105Tests"/>: the ledge top is the
/// plane at radius R with normal +Y, gravity is -Y, vessel +Y is the box's up axis.
/// </summary>
public sealed class HullRoofLedge149Tests
{
    private const double G = 9.81;
    private const double R = 6.0e5;
    private readonly ITestOutputHelper _out;

    public HullRoofLedge149Tests(ITestOutputHelper output) => _out = output;

    /// <summary>The ledge top: the plane at R, honoured only for x in [x0, x1] (a strip along z).</summary>
    private sealed class StripProbe : IGroundProbe
    {
        private readonly PlaneGroundProbe _plane = new(Vec3.UnitY * R, Vec3.UnitY);
        private readonly double _x0, _x1;

        public StripProbe(double x0, double x1) { _x0 = x0; _x1 = x1; }

        public bool TryCast(Vec3 origin, Vec3 unitDirection, double maxLength, out GroundHit hit)
        {
            if (_plane.TryCast(origin, unitDirection, maxLength, out hit) && hit.Point.X >= _x0 && hit.Point.X <= _x1)
                return true;
            hit = default;
            return false;
        }
    }

    private static Vec3[] Corners(double hx, double hy, double hz) =>
        (from sx in new[] { -1, 1 } from sy in new[] { -1, 1 } from sz in new[] { -1, 1 } select new Vec3(sx * hx, sy * hy, sz * hz)).ToArray();

    private static (GroundContactState State, double AngleDeg, double RateRadPerSecond, double PeakRate) Run(
        double hx, double hy, double hz, IGroundProbe terrain, Func<IGroundProbe>? pointProbe, double seconds)
    {
        var corners = Corners(hx, hy, hz);
        var hullStates = new ContactElementState[corners.Length];
        var mass = 1000.0;
        var inertia = mass * ((2 * hx) * (2 * hx) + (2 * hy) * (2 * hy)) / 12.0;
        var state = new GroundContactState(Vec3.UnitY * (R + hy), Vec3.Zero, Quat.Identity, Vec3.Zero);
        IGroundProbe?[]? probes = null;
        if (pointProbe is not null)
        {
            var shared = pointProbe();
            probes = Enumerable.Repeat<IGroundProbe?>(shared, corners.Length).ToArray();
        }
        var steps = (int)System.Math.Round(seconds / 0.02);
        var peak = 0.0;
        for (var i = 0; i < steps; i++)
        {
            (state, _) = GroundContactDynamics.Step(
                state, mass, inertia, new Vec3(0, -G, 0), Array.Empty<ContactElement>(), Array.Empty<ContactElementState>(),
                terrain, DriveCommand.None, 0.02, default, null, corners, hullStates, null, probes);
            peak = System.Math.Max(peak, state.AngularVelocity.Magnitude);
        }
        var up = state.Attitude.Rotate(Vec3.UnitY);
        var angle = System.Math.Acos(System.Math.Clamp(Vec3.Dot(up, Vec3.UnitY), -1, 1)) * 180 / System.Math.PI;
        return (state, angle, state.AngularVelocity.Magnitude, peak);
    }

    private static IGroundProbe Terrain() => new PlaneGroundProbe(Vec3.UnitY * (R - 5.0), Vec3.UnitY);

    [Fact]
    public void Box_with_its_centre_past_the_ledge_edge_rotates_and_falls()
    {
        // Ledge strip x in [-0.75, -0.25] (0.5 m wide): only the x = -0.5 corners stand on it; the CoM (x = 0) is
        // 0.25 m past its edge, 0.5 m past the support line.
        var terrain = Terrain();
        var (state, angle, rate, peak) = Run(0.5, 0.5, 1.0, terrain,
            () => new PreferredGroundProbe(new StripProbe(-0.75, -0.25), terrain, 0.15), 3.0);
        _out.WriteLine($"tip: angle {angle:F2} deg, rate {rate:F4} rad/s (peak {peak:F3}), centre height {state.Position.Y - R:F3} m, speed {state.Velocity.Magnitude:F3} m/s");

        Assert.True(angle > 20.0, $"only tipped {angle} deg");
        Assert.True(peak > 0.5, $"peak angular rate {peak} rad/s: never rotated");
        Assert.True(state.Position.Y - R < 0.0, "centre did not fall off the ledge");

        AssertBoxWithCentreOverLedgeStaysBalanced();
    }

    private void AssertBoxWithCentreOverLedgeStaysBalanced()
    {
        // Strip x in [-0.75, 0.75], centred under the CoM: every bottom corner is supported.
        var terrain = Terrain();
        var (state, angle, rate, _) = Run(0.5, 0.5, 1.0, terrain,
            () => new PreferredGroundProbe(new StripProbe(-0.75, 0.75), terrain, 0.15), 3.0);
        _out.WriteLine($"balance: angle {angle:F4} deg, rate {rate:F6} rad/s, centre height {state.Position.Y - R:F3} m");

        Assert.True(rate < 0.01, $"angular rate {rate} rad/s");
        Assert.True(angle < 1.0, $"tilted {angle} deg");
        Assert.InRange(state.Position.Y - R, 0.45, 0.55);
    }

    [Fact]
    public void A_wide_plane_under_every_point_reproduces_the_single_hull_probe_result()
    {
        var plane = new PlaneGroundProbe(Vec3.UnitY * R, Vec3.UnitY);
        // Drop from 0.5 m so the points are above, in and past the gating distance over the run.
        State Drop(IReadOnlyList<IGroundProbe?>? perPoint)
        {
            var corners = Corners(0.5, 1.0, 0.5);
            var states = new ContactElementState[corners.Length];
            var s = new GroundContactState(Vec3.UnitY * (R + 1.5),
                Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitZ, 0.3), Vec3.Zero);
            for (var i = 0; i < 150; i++)
                (s, _) = GroundContactDynamics.Step(
                    s, 1000, 400, new Vec3(0, -G, 0), Array.Empty<ContactElement>(), Array.Empty<ContactElementState>(),
                    plane, DriveCommand.None, 0.02, default, null, corners, states, null, perPoint);
            return new State(s);
        }

        var corners8 = 8;
        var wide = Enumerable.Repeat<IGroundProbe?>(
            new PreferredGroundProbe(new BoundedPlaneGroundProbe(Vec3.UnitY * R, Vec3.UnitY, 1e9), plane, 0.15), corners8).ToArray();
        var old = Drop(null);
        var now = Drop(wide);
        _out.WriteLine($"old {old.S.Position} {old.S.Attitude}; new {now.S.Position} {now.S.Attitude}");

        Assert.True((old.S.Position - now.S.Position).Magnitude < 1e-9);
        Assert.True((old.S.Velocity - now.S.Velocity).Magnitude < 1e-9);
        Assert.True((old.S.AngularVelocity - now.S.AngularVelocity).Magnitude < 1e-9);
        Assert.True((old.S.Attitude.Rotate(Vec3.UnitY) - now.S.Attitude.Rotate(Vec3.UnitY)).Magnitude < 1e-9);
    }

    private readonly record struct State(GroundContactState S);
}
