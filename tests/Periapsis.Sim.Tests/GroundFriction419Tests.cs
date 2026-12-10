// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 419: hull (non-wheel part) friction on slopes, with the box rig of plan 105.</summary>
public sealed class GroundFriction419Tests
{
    private const double G = 9.81;
    private const double R = 6.0e5;
    private readonly ITestOutputHelper _out;

    public GroundFriction419Tests(ITestOutputHelper output) => _out = output;

    private static (GroundContactState State, ContactElementState[] Hull, Vec3[] Corners, Vec3 Normal, Vec3 Down) Setup(double degrees, double slideSpeed)
    {
        var tilt = Quat.FromAxisAngle(Vec3.UnitZ, degrees * System.Math.PI / 180.0);
        var normal = tilt.Rotate(Vec3.UnitY);
        var corners = new System.Collections.Generic.List<Vec3>();
        foreach (var sx in new[] { -1, 1 })
            foreach (var sy in new[] { -1, 1 })
                foreach (var sz in new[] { -1, 1 })
                    corners.Add(new Vec3(sx * 0.6, sy * 0.4, sz * 0.6));
        var down = (Vec3.UnitY * -1.0 - normal * Vec3.Dot(Vec3.UnitY * -1.0, normal)).Normalized;
        var state = new GroundContactState(normal * (R + 0.4), down * slideSpeed, tilt, Vec3.Zero);
        return (state, new ContactElementState[corners.Count], corners.ToArray(), normal, down);
    }

    private (double Speed, double Drift) Run(double degrees, double slideSpeed, double seconds)
    {
        var (state, hull, corners, normal, down) = Setup(degrees, slideSpeed);
        var start = state.Position;
        var probe = new PlaneGroundProbe(normal * R, normal);
        var inertia = 1000 * (1.2 * 1.2 + 0.8 * 0.8) / 12.0;
        for (var i = 0; i < (int)(seconds / 0.02); i++)
            (state, _) = GroundContactDynamics.Step(state, 1000, inertia, new Vec3(0, -G, 0),
                Array.Empty<ContactElement>(), Array.Empty<ContactElementState>(), probe, DriveCommand.None, 0.02, default, null, corners, hull);
        var speed = state.Velocity.Magnitude;
        var drift = Vec3.Dot(state.Position - start, down);
        _out.WriteLine($"{degrees} deg, start {slideSpeed} m/s: speed {speed:F4} m/s after {seconds} s, drift {drift:F3} m");
        return (speed, drift);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(45)]
    public void Pod_at_rest_holds_on_the_slope(double degrees)
    {
        var (speed, drift) = Run(degrees, 0.0, 10.0);
        Assert.True(speed < 0.05, $"speed {speed}");
        Assert.True(drift < 0.1, $"drift {drift}");
    }

    [Fact]
    public void Pod_sliding_on_a_shallow_slope_stops_quickly_and_sliding_at_2_6_ms_on_45_degrees_is_stopped_within_ten_seconds()
    {
        var (shallowSpeed, shallowDrift) = Run(20, 3.0, 3.0);
        Assert.True(shallowSpeed < 0.05, $"speed {shallowSpeed}");
        Assert.True(shallowDrift < 1.5, $"drift {shallowDrift}");

        var (steepSpeed, _) = Run(45, 2.6, 10.0);
        Assert.True(steepSpeed < 0.3, $"speed {steepSpeed}");
    }
}
