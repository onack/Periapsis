// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Headless;
using Periapsis.Sim.Time;

namespace Periapsis.Sim.Tests;

public class TimeWarpTests
{
    const string TestBodies = """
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

    [Fact]
    public void EffectiveDeltaTime_scales_dt_and_rails_max_rate_still_accepts_large_values()
    {
        Assert.Equal(1.0, TimeWarp.EffectiveDeltaTime(1.0, 1.0), precision: 12);
        Assert.Equal(10.0, TimeWarp.EffectiveDeltaTime(1.0, 10.0), precision: 12);
        Assert.Equal(60.0, TimeWarp.EffectiveDeltaTime(1.0, 60.0), precision: 12);
        TimeWarp.ValidateRate(10.0);
        TimeWarp.ValidateRate(60.0);
        TimeWarp.ValidateRate(TimeWarp.MaxRate);
        Assert.Equal(1e6, TimeWarp.EffectiveDeltaTime(1.0, TimeWarp.MaxRate), precision: 6);
        // Large rails rates remain invalid for physics.
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.ValidatePhysicsRate(10.0));
    }

    [Fact]
    public void Warp_rate_rejects_below_one_and_above_max()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.ValidateRate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.ValidateRate(0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.ValidateRate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.ValidateRate(TimeWarp.MaxRate + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.EffectiveDeltaTime(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.EffectiveDeltaTime(0, 1));

        // Physics warp: above 5x and below 1x are refused.
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.ValidatePhysicsRate(6.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.EffectiveDeltaTimePhysics(1.0, 6.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.ValidatePhysicsRate(0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeWarp.EffectiveDeltaTimePhysics(0, 1.0));
    }

    [Fact]
    public void Physics_warp_rate_1_and_5_ok()
    {
        TimeWarp.ValidatePhysicsRate(1.0);
        TimeWarp.ValidatePhysicsRate(5.0);
        Assert.Equal(1.0, TimeWarp.EffectiveDeltaTimePhysics(1.0, 1.0), precision: 12);
        Assert.Equal(5.0, TimeWarp.EffectiveDeltaTimePhysics(1.0, 5.0), precision: 12);
        Assert.Equal(2.5, TimeWarp.EffectiveDeltaTimePhysics(0.5, 5.0), precision: 12);
    }

    [Fact]
    public void Steps_ladder_physics_then_rails()
    {
        Assert.Equal(new[] { 1.0, 2.0, 3.0, 4.0, 5.0, 10.0, 20.0, 50.0, 100.0, 200.0, 500.0, 1000.0, 10000.0, 100000.0 },
            TimeWarp.Steps);
        Assert.True(TimeWarp.AllowsPhysics(1));
        Assert.True(TimeWarp.AllowsPhysics(5));
        Assert.False(TimeWarp.AllowsPhysics(10));
        Assert.False(TimeWarp.AllowsPhysics(1000));
        Assert.False(TimeWarp.AllowsPhysics(0.5));
        Assert.Equal(0, TimeWarp.StepIndex(1));
        Assert.Equal(4, TimeWarp.StepIndex(5));
        Assert.Equal(5, TimeWarp.StepIndex(10));
        Assert.Equal(11, TimeWarp.StepIndex(1000));
        Assert.Equal(TimeWarp.Steps.Length - 1, TimeWarp.StepIndex(100000));
    }

    [Fact]
    public void Headless_warp_advances_ut_by_dt_times_rate_and_tags_the_line_only_when_warped()
    {
        var w1 = HeadlessSession.Create(bodiesConfigText: TestBodies, preferDemoCraft: true, warpRate: 1);
        var w10 = HeadlessSession.Create(bodiesConfigText: TestBodies, preferDemoCraft: true, warpRate: 10);
        Assert.Equal(0, w1.CurrentUniversalTime, precision: 12);
        Assert.Equal(0, w10.CurrentUniversalTime, precision: 12);

        w1.Step(1.0);
        w10.Step(1.0);
        Assert.Equal(1.0, w1.CurrentUniversalTime, precision: 9);
        Assert.Equal(10.0, w10.CurrentUniversalTime, precision: 9);

        // Circular coast: SMA stable under warp
        var a0 = w10.CurrentElements!.Value.SemiMajorAxis;
        w10.Step(1.0);
        Assert.Equal(a0, w10.CurrentElements!.Value.SemiMajorAxis, precision: 3);

        // Warp 1 (the default) carries no tag on the line; warp 10 does.
        Assert.Equal(1.0, w1.WarpRate, precision: 12);
        Assert.DoesNotContain("warp=", w1.FormatLine());
        Assert.Contains("warp=10", w10.FormatLine());

        // Ten steps at warp 60: 600 s of UT.
        var session = HeadlessSession.Create(bodiesConfigText: TestBodies, preferDemoCraft: true, warpRate: 60);
        for (var i = 0; i < 10; i++)
            session.Step(1.0);
        Assert.Equal(600.0, session.CurrentUniversalTime, precision: 6);
        Assert.Contains("warp=60", session.FormatLine());
    }

    [Fact]
    public void Physics_plus_warp_not_one_throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            HeadlessSession.Create(
                bodiesConfigText: TestBodies,
                preferDemoCraft: true,
                physicsMode: true,
                burnSeconds: 0,
                enableHandoff: false,
                warpRate: 10));
    }

    [Fact]
    public void Multi_vessel_shared_ut_under_warp()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            targetAlt: 200_000,
            targetPhaseDeg: 30,
            warpRate: 50);
        Assert.Equal(2, session.VesselCount);
        session.Step(1.0);
        Assert.Equal(50.0, session.CurrentUniversalTime, precision: 9);
        Assert.Equal(50.0, session.World.Vessels[0].Vessel.UniversalTime, precision: 9);
        Assert.Equal(50.0, session.World.Vessels[1].Vessel.UniversalTime, precision: 9);
    }
}
