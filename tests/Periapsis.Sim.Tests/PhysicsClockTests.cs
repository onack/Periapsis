// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Xunit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Time;

namespace Periapsis.Sim.Tests;

using Math = System.Math; // inside the namespace so it wins over the Periapsis.Sim.Math namespace

/// <summary>Plan 1485: the physics accumulator.</summary>
public class PhysicsClockTests
{
    /// <summary>The 50 Hz tick these tests were written at (plan 1485); the default is 30 Hz since plan 1494.</summary>
    private const double Tick50 = 0.02;

    private static int TicksFor(double fps, double seconds, double tickSeconds = Tick50)
    {
        var clock = new PhysicsClock(tickSeconds);
        var total = 0;
        var frames = (int)Math.Round(seconds * fps);
        for (var i = 0; i < frames; i++)
            total += clock.Advance(1.0 / fps).Ticks;
        return total;
    }

    [Theory]
    [InlineData(30.0)]
    [InlineData(60.0)]
    [InlineData(300.0)]
    public void Ten_seconds_at_any_frame_rate_is_500_ticks_within_one(double fps)
    {
        Assert.InRange(TicksFor(fps, 10.0), 499, 500);
    }

    [Fact]
    public void Jittered_frames_give_the_same_tick_count_as_steady_ones_for_the_same_real_time()
    {
        var clock = new PhysicsClock(Tick50);
        var rng = new Random(7);
        var real = 0.0;
        var ticks = 0;
        while (real < 10.0)
        {
            var delta = 0.002 + rng.NextDouble() * 0.05; // 2 to 52 ms: under the cap
            real += delta;
            var frame = clock.Advance(delta);
            ticks += frame.Ticks;
            Assert.InRange(frame.Alpha, 0.0, 1.0 - 1e-12);
            // tick count agrees with the real time within one tick at every instant
            Assert.InRange(ticks, real / Tick50 - 1.0 - 1e-6, real / Tick50 + 1e-6);
        }
    }

    [Fact]
    public void Alpha_is_the_leftover_fraction_of_a_tick()
    {
        var clock = new PhysicsClock(0.02);
        var frame = clock.Advance(0.03);
        Assert.Equal(1, frame.Ticks);
        Assert.Equal(0.5, frame.Alpha, 1e-6);
        Assert.Equal(0.5, clock.Alpha, 1e-6);
    }

    [Fact]
    public void A_three_second_stall_runs_at_most_the_cap_and_counts_the_drop()
    {
        var clock = new PhysicsClock(0.02);
        var frame = clock.Advance(3.0);
        Assert.Equal(5, frame.Ticks);
        Assert.Equal(5, clock.MaxTicksPerFrame);
        Assert.Equal(0.02, frame.TickSeconds, 1e-12);
        Assert.Equal(2.9, clock.DroppedSeconds, 1e-9);
        Assert.True(clock.Slowed);
        // the next ordinary frame is not a burst
        Assert.Equal(0, clock.Advance(0.005).Ticks);
        Assert.False(clock.Slowed);
    }

    [Fact]
    public void Zero_negative_and_nan_deltas_run_nothing()
    {
        var clock = new PhysicsClock(0.02);
        Assert.Equal(0, clock.Advance(0.0).Ticks);
        Assert.Equal(0, clock.Advance(-1.0).Ticks);
        Assert.Equal(0, clock.Advance(double.NaN).Ticks);
        Assert.Equal(0.0, clock.DroppedSeconds, 1e-12);
    }

    [Fact]
    public void Reset_empties_the_accumulator_so_a_hold_gives_no_catch_up()
    {
        var clock = new PhysicsClock(0.02);
        clock.Advance(0.015);
        Assert.True(clock.Alpha > 0.0);
        clock.Reset();
        Assert.Equal(0.0, clock.Alpha, 1e-12);
        // 5 s of hold fed as nothing (the head does not advance), then one normal frame
        Assert.Equal(0, clock.Advance(0.005).Ticks);
    }

    [Fact]
    public void The_cap_scales_with_the_tick_rate()
    {
        Assert.Equal(5, new PhysicsClock(1.0 / 50.0).MaxTicksPerFrame);
        Assert.Equal(10, new PhysicsClock(1.0 / 100.0).MaxTicksPerFrame);
        Assert.Equal(2, new PhysicsClock(1.0 / 20.0).MaxTicksPerFrame);
        Assert.Equal(12, new PhysicsClock(1.0 / 120.0).MaxTicksPerFrame);
    }

    [Fact]
    public void Warp_runs_n_times_the_ticks_while_they_fit_under_the_cap()
    {
        // 60 fps at 4x: 66.7 ms of sim per frame, 3.33 ticks of the base length, never stretched.
        var clock = new PhysicsClock(0.02);
        var total = 0;
        for (var i = 0; i < 600; i++)
        {
            var frame = clock.Advance(1.0 / 60.0, 4.0);
            total += frame.Ticks;
            Assert.Equal(0.02, frame.TickSeconds, 1e-12);
            Assert.False(clock.Stretched);
            Assert.False(clock.Slowed);
        }
        Assert.InRange(total, 1999, 2000); // 10 s real x 4 = 40 s sim... of 0.02 s ticks = 2000
    }

    [Fact]
    public void Warp_stretches_the_ticks_when_they_do_not_fit_and_drops_time_beyond_the_stretch()
    {
        // 30 fps at 5x: 166.7 ms of sim per frame = 8.3 base ticks > 5: five ticks of 33 ms (1.67x), no time lost.
        var clock = new PhysicsClock(0.02);
        var sim = 0.0;
        for (var i = 0; i < 300; i++)
        {
            var frame = clock.Advance(1.0 / 30.0, 5.0);
            sim += frame.Ticks * frame.TickSeconds;
            Assert.Equal(5, frame.Ticks);
            Assert.True(clock.Stretched);
            Assert.InRange(clock.StretchFactor, 1.0, 2.0 + 1e-9);
            Assert.False(clock.Slowed);
        }
        Assert.Equal(50.0, sim, 1e-6);
        Assert.Equal(0.0, clock.DroppedSeconds, 1e-9);

        // 15 fps at 5x: 333 ms of sim a frame; five ticks of at most 40 ms carry 200 ms: the rate falls to 3x.
        var slow = new PhysicsClock(0.02);
        var slowSim = 0.0;
        for (var i = 0; i < 150; i++)
        {
            var frame = slow.Advance(1.0 / 15.0, 5.0);
            slowSim += frame.Ticks * frame.TickSeconds;
            Assert.Equal(0.04, frame.TickSeconds, 1e-9);
            Assert.True(slow.Stretched);
            Assert.True(slow.Slowed);
        }
        Assert.Equal(30.0, slowSim, 1e-6); // 10 s real at 3x
        Assert.True(slow.DroppedSeconds > 19.0);
    }

    [Fact]
    public void A_tick_longer_than_PhysicsMaxStep_is_split_into_substeps_of_at_most_that_over_the_allowed_range()
    {
        // Plan 1494: below 20 Hz the tick is longer than the substep cap (5 Hz: 0.2 s, four substeps). The flight advance splits every step at the cap, so no substep is longer.
        var cap = Periapsis.Sim.Presentation.DemoFreePlaySession.PhysicsMaxStep;
        foreach (var hz in new[] { PhysicsTick.MinHz, 10.0, 15.0, 20.0, 30.0, 50.0, 60.0, 100.0, 120.0, PhysicsTick.MaxHz })
        {
            var substeps = Math.Ceiling(PhysicsTick.Seconds(hz) / cap - 1e-9);
            Assert.InRange(substeps, 1.0, 4.0);
            Assert.True(PhysicsTick.Seconds(hz) / substeps <= cap + 1e-12, $"{hz} Hz");
        }
    }

    [Fact]
    public void Sanitise_clamps_and_never_throws()
    {
        Assert.Equal(30.0, PhysicsTick.Sanitise(0), 1e-12);
        Assert.Equal(30.0, PhysicsTick.Sanitise(-5), 1e-12);
        Assert.Equal(30.0, PhysicsTick.Sanitise(double.NaN), 1e-12);
        Assert.Equal(120.0, PhysicsTick.Sanitise(1000), 1e-12);
        Assert.Equal(5.0, PhysicsTick.Sanitise(1), 1e-12);
        Assert.Equal(0.02, PhysicsTick.Seconds(50), 1e-12);
    }
}
