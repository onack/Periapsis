// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using Periapsis.ModHost.Native.Engine;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2008: a fake mod behaviour. Its hook starts a task that clears and refills a list over a few milliseconds (a mod reloading its data on a worker),
/// and its coroutine enumerates the same list each frame (the loading addon that reads it).
/// </summary>
public sealed class ListWriterBehaviour : MonoBehaviour
{
    public readonly List<int> Items = new();
    public volatile bool WriterDone;
    public int Reads;

    public void StartWriter() => Task.Factory.StartNew(() =>
    {
        Items.Clear();
        for (var i = 0; i < 300; i++)
        {
            Items.Add(i);
            Thread.SpinWait(20_000); // the writer adds an item every few microseconds for milliseconds in all
        }
        WriterDone = true;
    });

    /// <summary>The writer's change, made on a worker and waited for by the caller: the same clear and refill as <see cref="StartWriter"/>, without the spin.</summary>
    public void Rewrite(int count)
    {
        Items.Clear();
        for (var i = 0; i < count; i++)
            Items.Add(i);
    }

    /// <summary>One enumeration of <see cref="Items"/> that stays open across steps: the list is changed between two of them, as a worker would.</summary>
    public IEnumerator ReadAcrossSteps()
    {
        foreach (var _ in Items)
        {
            Reads++;
            yield return null;
        }
    }

    public IEnumerator ReadEachFrame(int frames)
    {
        for (var f = 0; f < frames; f++)
        {
            long sum = 0;
            foreach (var x in Items) // one enumeration spans many writer additions: a change in between throws on the next MoveNext
            {
                sum += x;
                Thread.SpinWait(200);
            }
            Reads++;
            yield return null;
        }
    }
}

/// <summary>
/// Plan 2008: the per-mod load barrier, its task scheduler and the coroutine hold, on fake mods (no install). The race: a loader's task clears and refills a
/// collection while the mod's own coroutine enumerates it, which threw "Collection was modified" when no barrier held the coroutine.
/// </summary>
[Collection("NativeWorld")]
public sealed class ModLoadBarrierTests : IDisposable
{
    private const string CollectionModified = "Collection was modified";

    public void Dispose()
    {
        EngineRuntime.PeriapsisSchedulerOf = null;
        EngineRuntime.PeriapsisHoldRoutine = null;
    }

    /// <summary>One load of the fake mod: the reader starts, the writer's task starts in the mod's hook, and the barrier frames run until the mod is quiet.
    /// With <paramref name="barrier"/> the mod's scheduler and hold are on, as the provider sets them. Returns the collection errors logged.</summary>
    private static int RunOnce(bool barrier, int taskDelayMs, int readFrames)
    {
        var rt = EngineRuntime.Current;
        var before = CollectionErrors(rt);
        var behaviour = new GameObject("fake-mod-" + Guid.NewGuid().ToString("N")[..6]).AddComponent<ListWriterBehaviour>();
        var scheduler = new ModWorkScheduler("fake-mod") { TaskDelayMs = taskDelayMs };
        if (barrier)
        {
            EngineRuntime.PeriapsisSchedulerOf = b => ReferenceEquals(b, behaviour) ? scheduler : null;
            EngineRuntime.PeriapsisHoldRoutine = b => ReferenceEquals(b, behaviour) && scheduler.Outstanding > 0;
        }
        try
        {
            // The reader is started with the loading addon (scheduler set, so the first step is the mod's); the hook starts the writer.
            EngineRuntime.RunUnder(scheduler, () => behaviour.StartCoroutine(behaviour.ReadEachFrame(readFrames)));
            EngineRuntime.RunUnder(scheduler, behaviour.StartWriter);
            ModLoadBarrier.RunFrames(rt, () => rt.Tick(0.02f), scheduler, b => ReferenceEquals(b, behaviour), out _, quietFrames: 3);
        }
        finally
        {
            EngineRuntime.PeriapsisSchedulerOf = null;
            EngineRuntime.PeriapsisHoldRoutine = null;
        }
        return CollectionErrors(rt) - before;
    }

    private static int CollectionErrors(EngineRuntime rt) =>
        rt.Log.Count(l => l.Kind == LogKind.Exception && l.Text.Contains(CollectionModified, StringComparison.Ordinal));

    [Fact]
    public void Without_the_barrier_a_change_between_two_steps_of_a_read_throws()
    {
        // The control, forced rather than raced: the reader's enumeration stays open across a step (a yield inside the foreach), and the
        // writer's change lands between two steps. No thread or delay is involved, so it throws on every run; the barrier keeps a loader's
        // change out of that gap (the tests below).
        var rt = EngineRuntime.Current;
        var before = CollectionErrors(rt);
        var behaviour = new GameObject("control-mod-" + Guid.NewGuid().ToString("N")[..6]).AddComponent<ListWriterBehaviour>();
        behaviour.Rewrite(10);
        behaviour.StartCoroutine(behaviour.ReadAcrossSteps());
        rt.Tick(0.02f); // the reader steps into its loop and yields with the enumeration open
        behaviour.Rewrite(300); // the writer's change, finished before the reader's next step
        rt.Tick(0.02f); // the reader's next step enumerates a changed list
        Assert.True(CollectionErrors(rt) - before > 0, "the control must reproduce the race");
    }

    [Fact, Trait("Tier", "Slow")]
    public void With_the_barrier_the_reader_waits_for_the_writer_and_throws_nothing()
    {
        for (var rep = 0; rep < 3; rep++)
            Assert.Equal(0, RunOnce(barrier: true, taskDelayMs: 10, readFrames: 8));
    }

    [Fact, Trait("Tier", "Slow")]
    public void Fifty_repetitions_with_the_barrier_throw_nothing()
    {
        var withBarrier = 0;
        for (var rep = 0; rep < 50; rep++)
            withBarrier += RunOnce(barrier: true, taskDelayMs: 10, readFrames: 8);
        Assert.Equal(0, withBarrier);
    }

    [Fact]
    public void A_coroutine_started_from_a_pool_thread_first_steps_on_the_main_thread_at_the_next_frame()
    {
        // Plan 2152: the engine has one main thread. A start from another thread used to step the routine up to its first yield on that thread.
        var rt = EngineRuntime.Current;
        var behaviour = new GameObject("main-thread-" + Guid.NewGuid().ToString("N")[..6]).AddComponent<ListWriterBehaviour>();
        rt.Tick(0.02f); // this thread is the main thread now
        var mainId = Environment.CurrentManagedThreadId;
        var stepThreads = new List<int>();
        IEnumerator Body()
        {
            stepThreads.Add(Environment.CurrentManagedThreadId);
            yield return null;
            stepThreads.Add(Environment.CurrentManagedThreadId);
        }

        var starter = new Thread(() => behaviour.StartCoroutine(Body())); // a real second thread (Task.Wait may inline a queued task on this one)
        starter.Start();
        starter.Join();
        Assert.Empty(stepThreads); // nothing ran on the pool thread, nor yet on the main thread
        Assert.True(rt.PeriapsisRoutinesPendingOf(b => ReferenceEquals(b, behaviour)), "a queued start counts as pending for the barrier");
        rt.Tick(0.02f);
        Assert.Equal(new[] { mainId }, stepThreads.ToArray());
        rt.Tick(0.02f);
        Assert.Equal(new[] { mainId, mainId }, stepThreads.ToArray());
        Assert.False(rt.PeriapsisRoutinesPendingOf(b => ReferenceEquals(b, behaviour)));
    }

    [Fact]
    public void A_task_started_under_the_scheduler_is_counted_and_the_action_sees_it_as_current()
    {
        var scheduler = new ModWorkScheduler("counted");
        TaskScheduler? seen = null;
        Task? started = null;
        EngineRuntime.RunUnder(scheduler, () =>
        {
            seen = TaskScheduler.Current;
            started = Task.Factory.StartNew(() => Thread.Sleep(30));
        });
        Assert.Same(scheduler, seen);
        Assert.Equal(1, scheduler.Outstanding);
        while (!started!.IsCompleted)
            Thread.Sleep(1);
        for (var i = 0; i < 100 && scheduler.Outstanding > 0; i++)
            Thread.Sleep(1);
        Assert.Equal(0, scheduler.Outstanding);
    }

    [Fact]
    public void An_exception_in_the_action_is_rethrown_to_the_caller()
    {
        var scheduler = new ModWorkScheduler("throws");
        Assert.Throws<InvalidOperationException>(() => EngineRuntime.RunUnder(scheduler, () => throw new InvalidOperationException("broken hook")));
    }

    [Fact]
    public void A_second_mod_is_not_started_before_the_first_mods_tracked_task_ends()
    {
        var rt = EngineRuntime.Current;
        var first = new GameObject("first-mod").AddComponent<ListWriterBehaviour>();
        var second = new GameObject("second-mod").AddComponent<ListWriterBehaviour>();
        var firstScheduler = new ModWorkScheduler("first") { TaskDelayMs = 20 };
        var secondScheduler = new ModWorkScheduler("second");
        var firstDone = false;
        var secondSawFirstDone = false;
        EngineRuntime.RunUnder(firstScheduler, () => Task.Factory.StartNew(() =>
        {
            Thread.Sleep(40);
            firstDone = true;
        }));
        ModLoadBarrier.RunFrames(rt, () => rt.Tick(0.02f), firstScheduler, b => ReferenceEquals(b, first), out var capped1);
        EngineRuntime.RunUnder(secondScheduler, () => secondSawFirstDone = firstDone);
        ModLoadBarrier.RunFrames(rt, () => rt.Tick(0.02f), secondScheduler, b => ReferenceEquals(b, second), out var capped2);
        Assert.False(capped1);
        Assert.False(capped2);
        Assert.True(secondSawFirstDone);
    }

}
