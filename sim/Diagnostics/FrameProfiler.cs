// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Periapsis.Sim.Diagnostics;

/// <summary>
/// Plan 391: a per-scope time accumulator for finding what a frame costs (the harness's <c>profileMsPerFrame</c>). Off (the default) a scope is one static flag test; on, it adds its
/// elapsed time to a total by name. Single-threaded by contract: only the thread that called <see cref="Enable"/> is recorded.
/// </summary>
public static class FrameProfiler
{
    /// <summary>Frames dropped from the totals at the start (loading, JIT).</summary>
    public const int WarmupFrames = 150;

    private static readonly Dictionary<string, (double Ms, int Calls)> Totals = new();
    private static int _thread = -1;
    private static int _frames;

    /// <summary>True while scopes are being recorded.</summary>
    public static bool Enabled { get; private set; }

    /// <summary>Starts recording on the calling thread.</summary>
    public static void Enable(bool allocations = false)
    {
        _thread = Environment.CurrentManagedThreadId;
        AllocationMode = allocations;
        Enabled = true;
    }

    /// <summary>Stops recording and forgets what was recorded (tests; a run that profiles never turns it off).</summary>
    public static void Disable()
    {
        Enabled = false;
        AllocationMode = false;
        _thread = -1;
        _frames = 0;
        Totals.Clear();
        Cumulative.Clear();
        FrameSum.Clear();
        Worst.Clear();
        Hitches.Clear();
        Presses.Clear();
        _lastEnd = 0;
    }

    /// <summary>When true the scopes measure the KiB allocated on this thread instead of milliseconds (<c>PERIAPSIS_FRAME_PROF=alloc</c>).</summary>
    public static bool AllocationMode { get; private set; }

    private static long Now() => AllocationMode ? GC.GetAllocatedBytesForCurrentThread() + 1 : Stopwatch.GetTimestamp();

    /// <summary>The time (ms) or allocation (KiB, in allocation mode) since a <see cref="Mark"/>.</summary>
    public static double ElapsedSince(long mark) => Elapsed(mark);

    private static double Elapsed(long since) =>
        AllocationMode ? (GC.GetAllocatedBytesForCurrentThread() + 1 - since) / 1024.0 : (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;

    /// <summary>Times a piece of work: <c>using (FrameProfiler.Begin("thermal")) { ... }</c>.</summary>
    public static Scope Begin(string name) => Enabled && Environment.CurrentManagedThreadId == _thread ? new Scope(name) : default;

    /// <summary>A timestamp for <see cref="Lap"/> (0 while profiling is off).</summary>
    public static long Mark() => Enabled && Environment.CurrentManagedThreadId == _thread ? Now() : 0;

    /// <summary>Adds the time since <paramref name="since"/> to <paramref name="name"/> and restarts the lap (a no-op while profiling is off).</summary>
    public static void Lap(string name, ref long since)
    {
        if (since == 0)
            return;
        Add(name, Elapsed(since));
        since = Now();
    }

    /// <summary>Adds <paramref name="ms"/> to the scope called <paramref name="name"/>.</summary>
    public static void Add(string name, double ms) => Add(name, ms, 1);

    /// <summary>Adds <paramref name="ms"/> (the sum of <paramref name="calls"/> calls) to the scope called <paramref name="name"/>.</summary>
    public static void Add(string name, double ms, int calls)
    {
        // Plan 2255: the same thread rule as Begin, Mark and Lap. A LapSet flushes from whichever session ran the frame, so a session on another
        // thread (a parallel test, a worker) would write these dictionaries while the recording thread reads them.
        if (!Enabled || Environment.CurrentManagedThreadId != _thread)
            return;
        Totals.TryGetValue(name, out var t);
        Totals[name] = (t.Ms + ms, t.Calls + calls);
        Cumulative.TryGetValue(name, out var c);
        Cumulative[name] = (c.Ms + ms, c.Calls + calls);
        FrameSum.TryGetValue(name, out var f);
        FrameSum[name] = f + ms;
    }

    /// <summary>The current timestamp (bytes allocated in allocation mode) for <see cref="LapSet"/>; only meaningful while profiling is on.</summary>
    internal static long Stamp() => Now();

    /// <summary>The milliseconds (KiB in allocation mode) between two <see cref="Stamp"/> values.</summary>
    internal static double Between(long from, long to) =>
        AllocationMode ? (to - from) / 1024.0 : (to - from) * 1000.0 / Stopwatch.Frequency;

    private static readonly Dictionary<string, double> FrameSum = new();
    private static long _lastEnd;

    /// <summary>Wall time (ms) from which a frame is logged in <see cref="Hitches"/> with its fourteen largest scopes (plan 401).</summary>
    public static double HitchMs { get; set; } = 50;

    /// <summary>The frames after the warm-up that took at least <see cref="HitchMs"/>, with what took the time (at most 40).</summary>
    public static List<string> Hitches { get; } = new();
    private static readonly Dictionary<string, double> Worst = new();

    /// <summary>Plan 468: the frames that fired a stage (after the warm-up), one line each: the wall time and the press scopes below.</summary>
    public static List<string> Presses { get; } = new();

    private static readonly string[] PressScopes =
    {
        "session-step", "stage.split", "split.world-split", "pw.classify", "pw.drag-occlusion", "pw.live-mass", "pw.live-mass-surface-hold", "sh.ground-contact", "gc.inertia", "gc.probes",
        "gc.solve", "gc.wheel-states", "gc.write-result", "gc.impact-check", "pw.thruster-groups", "pw.nearby",
        "pw.electrical-rails", "pw.advance-powered", "pose-nodes", "vessel-layout", "vl.shrink", "vl.rebuild", "vl.stash", "rb.take", "vn.handovers", "vn.part-transform",
        "vessel-update", "hud-update", "hud.stage-stack", "ss.fuel-fractions", "others-update", "sound", "snd.inputs", "snd.step", "snd.loops", "snd.shots", "jit.methods-this-frame", "jit.compile-ms-this-frame", "gc.pause-ms-of-last-collection",
    };

    private static readonly Dictionary<string, (double Ms, int Calls)> Cumulative = new();

    /// <summary>Total milliseconds and calls of each scope over the whole run, warm-up included (loading and rebuilds happen in the first frames), largest first.</summary>
    public static Dictionary<string, double[]> ReportCumulative() =>
        Cumulative.OrderByDescending(p => p.Value.Ms).ToDictionary(p => p.Key, p => new[] { System.Math.Round(p.Value.Ms, 2), (double)p.Value.Calls });

    /// <summary>
    /// Plan 1508: starts a new measuring window now: the totals, the worst frames and the hitches so far are dropped, and the next <paramref name="skipFrames"/> frames count as warm-up
    /// (a scene calls it once its loading is over, so the report holds steady frames only).
    /// </summary>
    public static void RestartWindow(int skipFrames)
    {
        Totals.Clear();
        Worst.Clear();
        Hitches.Clear();
        FrameSum.Clear();
        _frames = System.Math.Max(0, WarmupFrames - skipFrames);
    }

    /// <summary>Plan 1669: the frame number the hitch lines carry (a harness places a hitch on its own timeline with it).</summary>
    public static int FrameIndex => _frames;

    /// <summary>One frame is over; the warm-up frames' totals are dropped.</summary>
    public static void EndFrame()
    {
        if (!Enabled)
            return;
        ++_frames;
        var nowTs = Stopwatch.GetTimestamp();
        if (_frames > WarmupFrames && _lastEnd != 0 && !AllocationMode)
        {
            var wall = (nowTs - _lastEnd) * 1000.0 / Stopwatch.Frequency;
            if (wall >= HitchMs && Hitches.Count < 40)
            {
                var top = FrameSum.Where(p => !p.Key.StartsWith("alloc.", StringComparison.Ordinal) && !p.Key.StartsWith("engine.", StringComparison.Ordinal)).OrderByDescending(p => p.Value).Take(34).Select(p => $"{p.Key}={p.Value:0.0}");
                Hitches.Add($"frame {_frames}: {wall:0.0} ms wall; " + string.Join(", ", top));
            }
            // Plan 468: every frame that fired a stage, whatever it took, with the scopes of the press (the per-part work a stage press repeats) in a fixed order.
            if (FrameSum.ContainsKey("stage.split") && Presses.Count < 60)
                Presses.Add($"frame {_frames}: {wall:0.0} ms wall; " + string.Join(", ", PressScopes.Where(FrameSum.ContainsKey).Select(k => $"{k}={FrameSum[k]:0.00}")));
        }
        _lastEnd = nowTs;
        if (_frames == WarmupFrames)
        {
            Totals.Clear();
            Worst.Clear();
        }
        else if (_frames > WarmupFrames)
        {
            // The worst single frame of each scope (its total in that frame), which is what a hitch is.
            foreach (var (name, sum) in FrameSum)
            {
                if (!Worst.TryGetValue(name, out var w) || sum > w)
                    Worst[name] = sum;
            }
        }
        FrameSum.Clear();
    }

    /// <summary>Milliseconds per frame and calls per frame of each scope since the warm-up, largest first.</summary>
    public static Dictionary<string, double[]> Report()
    {
        var frames = System.Math.Max(1, _frames - WarmupFrames);
        return Totals.OrderByDescending(p => p.Value.Ms).ToDictionary(p => p.Key, p => new[] { System.Math.Round(p.Value.Ms / frames, 4), System.Math.Round((double)p.Value.Calls / frames, 2), System.Math.Round(Worst.TryGetValue(p.Key, out var w) ? w : 0, 3) });
    }

    /// <summary>One timed piece of work.</summary>
    public readonly struct Scope : IDisposable
    {
        private readonly string? _name;
        private readonly long _started;

        internal Scope(string name)
        {
            _name = name;
            _started = Now();
        }

        public void Dispose()
        {
            if (_name is not null)
                Add(_name, Elapsed(_started));
        }
    }
}
