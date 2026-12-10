// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Threading;
using System.Threading.Tasks;
using Periapsis.ModHost.Native.Engine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2051: the load barrier's time bound. A mod whose task never ends must not hold the load for the whole frame cap (about 25 s on Windows).
/// </summary>
[Collection("NativeWorld")]
public sealed class ModLoadBarrierBoundTests
{
    [Fact]
    public void A_mod_that_never_goes_quiet_is_ended_by_the_time_bound_and_reported_as_capped()
    {
        var gate = new ManualResetEventSlim(false);
        var scheduler = new ModWorkScheduler("never-quiet");
        try
        {
            EngineRuntime.RunUnder(scheduler, () => Task.Factory.StartNew(() => gate.Wait()));
            Assert.True(scheduler.Outstanding > 0);
            var frames = ModLoadBarrier.RunFrames(EngineRuntime.Current, () => { }, scheduler, _ => false, out var capped, maxSeconds: 0.2);
            Assert.True(capped);
            Assert.True(frames > 0);
        }
        finally
        {
            gate.Set();
            for (var i = 0; i < 500 && scheduler.Outstanding > 0; i++)
                Thread.Sleep(2);
        }
    }

    [Fact]
    public void The_stepped_barrier_runs_the_same_frames_as_the_one_call_form_and_yields_only_after_busy_ones()
    {
        // Plan 2099: a task that ends during the fourth frame: the stepped form yields after each busy frame (three), runs four frames in all and is not capped.
        var gate = new ManualResetEventSlim(false);
        var scheduler = new ModWorkScheduler("ends-after-frames");
        try
        {
            EngineRuntime.RunUnder(scheduler, () => Task.Factory.StartNew(() => gate.Wait()));
            var ticks = 0;
            var result = new ModLoadBarrier.BarrierResult();
            using var steps = ModLoadBarrier.RunFramesSteps(EngineRuntime.Current, () =>
            {
                if (++ticks == 4)
                {
                    gate.Set();
                    for (var i = 0; i < 500 && scheduler.Outstanding > 0; i++)
                        Thread.Sleep(2);
                }
            }, scheduler, _ => false, result);
            var yields = 0;
            while (steps.MoveNext())
                yields++;
            Assert.Equal(3, yields);
            Assert.False(result.Capped);
            Assert.Equal(4, result.Frames);
            Assert.Equal(4, ticks);
        }
        finally
        {
            gate.Set();
        }
    }

    [Fact]
    public void A_quiet_mod_is_not_capped_and_takes_one_frame()
    {
        var scheduler = new ModWorkScheduler("quiet");
        var frames = ModLoadBarrier.RunFrames(EngineRuntime.Current, () => { }, scheduler, _ => false, out var capped);
        Assert.False(capped);
        Assert.Equal(1, frames);
    }
}
