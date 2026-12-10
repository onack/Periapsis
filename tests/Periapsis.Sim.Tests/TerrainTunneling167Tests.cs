// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 167: a craft that crosses the surface inside one step is caught, not left flying underground.</summary>
public sealed class TerrainTunneling167Tests
{
    private const double Radius = 600_000.0;
    private readonly ITestOutputHelper _out;
    public TerrainTunneling167Tests(ITestOutputHelper output) => _out = output;

    private static void SetDive(DemoFreePlaySession s, double height, double speedDown)
    {
        var pos = new Vec3(Radius + height, 0, 0);
        var vel = BodyFixedFrame.SurfaceVelocity(pos, 21600) + new Vec3(-speedDown, 0, 0);
        Assert.True(s.TryPrimaryPhys(out var p, out _));
        s.SetPrimaryPhysics(p with { Position = pos, Velocity = vel });
    }

    private double Altitude(DemoFreePlaySession s)
    {
        s.TryPrimaryPhys(out var p, out _);
        return p.Position.Magnitude - Radius;
    }

    [Theory]
    [InlineData(true, 400.0)]
    [InlineData(false, 100.0)]
    public void Fast_dive_is_stopped_at_the_surface(bool lander, double speed)
    {
        var s = lander
            ? GroundContactSessionTests.CreateLander(5.0)
            : TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2);
        SetDive(s, 5.0, speed);
        var min = double.MaxValue;
        for (var i = 0; i < 100; i++)
        {
            s.Step(0.02);
            min = System.Math.Min(min, Altitude(s));
        }
        _out.WriteLine($"lander={lander} v={speed} crashed={s.IsCrashed} landed={s.IsLanded} minAlt={min:F2} endAlt={Altitude(s):F2}");
        Assert.True(s.IsCrashed || s.IsLanded, "never stopped");
        Assert.True(min > -20.0, $"went {min:F1} m underground");
    }

    [Fact]
    public void Slow_descent_still_lands()
    {
        var s = GroundContactSessionTests.CreateLander(5.0);
        SetDive(s, 5.0, 2.0);
        for (var i = 0; i < 300; i++) s.Step(0.02);
        Assert.True(s.IsLanded);
        Assert.False(s.IsCrashed);
    }

    [Theory]
    [InlineData(false, -50.0)]
    [InlineData(true, -3.0)]
    public void Craft_already_underground_is_put_back(bool lander, double depth)
    {
        var s = lander ? GroundContactSessionTests.CreateLander(5.0) : TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2);
        SetDive(s, depth, 100.0);
        for (var i = 0; i < 20; i++) s.Step(0.02);
        _out.WriteLine($"alt={Altitude(s):F2} crashed={s.IsCrashed} landed={s.IsLanded}");
        Assert.True(Altitude(s) > -5.0);
    }
}
