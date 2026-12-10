// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Diagnostics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>A profiler window restarted once a scene's loading is over holds the steady frames only.</summary>
[Collection(SerialCollection.Name)] // the frame profiler's statics
public sealed class FrameProfilerWindowTests
{
    [Fact]
    public void RestartWindow_drops_loading_frames_and_their_hitches_and_counts_only_the_frames_after_it()
    {
        FrameProfiler.Disable();
        FrameProfiler.Enable();
        try
        {
            FrameProfiler.HitchMs = 0.0001;
            // A loading phase: a large scope in every frame, and past the warm-up so that hitches are logged.
            for (var i = 0; i < FrameProfiler.WarmupFrames + 20; i++)
            {
                FrameProfiler.Add("scene.load", 40.0);
                FrameProfiler.EndFrame();
            }

            Assert.Contains("scene.load", FrameProfiler.Report().Keys);
            FrameProfiler.RestartWindow(10);
            Assert.Empty(FrameProfiler.Hitches);
            Assert.Empty(FrameProfiler.Report());

            // Ten warm-up frames carrying the old cost, then 100 steady frames at 1 ms.
            for (var i = 0; i < 10; i++)
            {
                FrameProfiler.Add("scene.pose", 30.0);
                FrameProfiler.EndFrame();
            }
            for (var i = 0; i < 100; i++)
            {
                FrameProfiler.Add("scene.pose", 1.0);
                FrameProfiler.EndFrame();
            }

            var report = FrameProfiler.Report();
            Assert.DoesNotContain("scene.load", report.Keys);
            Assert.Equal(1.0, report["scene.pose"][0], 3);
            Assert.Equal(1.0, report["scene.pose"][2], 3);
            Assert.DoesNotContain(FrameProfiler.Hitches, h => h.Contains("scene.load"));
        }
        finally
        {
            FrameProfiler.HitchMs = 50;
            FrameProfiler.Disable();
        }
    }
}
