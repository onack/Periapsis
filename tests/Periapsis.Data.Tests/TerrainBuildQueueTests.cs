// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

[Trait("Tier", "Slow")]
public class TerrainBuildQueueTests
{
    private const double R = 600_000;
    private static double Sampler(double lat, double lon) => 1500 * Math.Sin(lat * 9) - 200;

    private static TerrainBuildQueue NewQueue(int workers = 1, TerrainChunkCache? cache = null,
        Func<double, double, double>? sampler = null) =>
        new(workers, R, sampler ?? Sampler, cache, 1.0, _ => 50.0, buildWater: true);

    /// <summary>A sampler that blocks inside the first chunk sampled while the gate is closed,
    /// so the single worker is held on a known request.</summary>
    private sealed class GatedSampler
    {
        public readonly ManualResetEventSlim Gate = new(false);
        public readonly ManualResetEventSlim Entered = new(false);
        public double Sample(double lat, double lon)
        {
            Entered.Set();
            Gate.Wait();
            return Sampler(lat, lon);
        }
    }

    /// <summary>How long a test waits for a worker to reach a point (ms): a guard against a hang, not a budget (see <see cref="WaitForResult"/>).</summary>
    private const int HangGuardMs = 600_000;

    private static TerrainBuildQueue.Result WaitForResult(TerrainBuildQueue q)
    {
        // Plan 2218: a guard against a hang only, so it is long. The workers run below normal priority and get little time while the other test
        // projects fill every core.
        var deadline = DateTime.UtcNow.AddMinutes(10);
        while (DateTime.UtcNow < deadline)
        {
            if (q.TryDequeueResult(out var r))
                return r;
            Thread.Sleep(1);
        }
        throw new TimeoutException("no result");
    }

    [Fact]
    public void DefaultWorkerCount_LeavesOneCore()
    {
        // Pool plus the one background thread = cores − 1.
        Assert.Equal(Math.Max(1, Environment.ProcessorCount - 2), TerrainBuildQueue.DefaultWorkerCount);
    }

    [Fact]
    public void Request_DeliversSameMeshAsSynchronousGenerate()
    {
        using var q = NewQueue();
        var key = new TerrainQuadtreeKey(4, 6, 20, 33);
        Assert.True(q.Request(key));
        Assert.False(q.Request(key)); // already pending

        var r = WaitForResult(q);
        Assert.Equal(key, r.Key);
        Assert.True(q.IsPending(key)); // stays pending until Complete
        q.Complete(key);
        Assert.False(q.IsPending(key));

        var direct = TerrainChunk.Generate(key, R, Sampler, 1.0, 50.0);
        Assert.Equal(direct.PositionsLocal, r.Terrain.PositionsLocal);
        Assert.Equal(r.Terrain.MinElevationMetres < 0, r.Water.HasValue);
    }

    [Fact]
    public void CancelledBeforeStart_IsSkipped()
    {
        var gated = new GatedSampler();
        using var q = NewQueue(sampler: gated.Sample);
        var held = new TerrainQuadtreeKey(0, 3, 0, 0);
        var cancelled = new TerrainQuadtreeKey(0, 3, 1, 1);
        q.Request(held);
        Assert.True(gated.Entered.Wait(HangGuardMs));
        q.Request(cancelled);
        q.Cancel(cancelled);
        gated.Gate.Set();

        Assert.Equal(held, WaitForResult(q).Key);
        var sentinel = new TerrainQuadtreeKey(0, 3, 2, 2);
        q.Request(sentinel);
        Assert.Equal(sentinel, WaitForResult(q).Key); // the cancelled key produced nothing
        Assert.False(q.TryDequeueResult(out _));
    }

    [Fact]
    public void BackgroundJobs_WaitWhileUrgentRequestsAreQueued()
    {
        var gated = new GatedSampler();
        using var q = NewQueue(sampler: gated.Sample);
        q.Request(new TerrainQuadtreeKey(2, 2, 0, 0));
        Assert.True(gated.Entered.Wait(HangGuardMs));
        q.Request(new TerrainQuadtreeKey(2, 2, 0, 1)); // stays queued behind the held one

        var ran = new ManualResetEventSlim(false);
        q.EnqueueBackground(() => ran.Set());
        Assert.False(ran.Wait(300)); // urgent work queued: background stands aside

        gated.Gate.Set();
        Assert.True(ran.Wait(HangGuardMs));
    }

    [Fact]
    public void Prebake_RunsOnTheBackgroundThread_AndFillsTheCache()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-tbq-" + Guid.NewGuid().ToString("N"), "h");
        try
        {
            var cache = new TerrainChunkCache(dir);
            using var q = NewQueue(workers: 2, cache: cache);
            Assert.Equal(30, q.EnqueuePrebake(1));
            // Plan 2218: a guard against a hang only. The prebake thread has the lowest priority: with three test projects filling every core
            // it once took longer than the 120 s this was (2 to 12 s when the Data tests run alone).
            var deadline = DateTime.UtcNow.AddMinutes(20);
            while (!q.IsIdle && DateTime.UtcNow < deadline)
                Thread.Sleep(5);
            Assert.True(q.IsIdle);
            Assert.True(cache.Contains(new TerrainQuadtreeKey(3, 1, 1, 0)));
            Assert.Equal(0, q.EnqueuePrebake(1));

            q.Request(new TerrainQuadtreeKey(3, 1, 1, 0));
            Assert.True(WaitForResult(q).DiskHit);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(dir)!, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Dispose_StopsWorkers()
    {
        var q = NewQueue(workers: 3);
        q.Dispose();
        q.Dispose(); // idempotent
        Assert.Equal(3, q.WorkerCount);
    }
}
