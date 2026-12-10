// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 261: the selection, LRU and skirt rules that moved out of the Unity renderer. A fake mesh handle stands in for the head's
/// meshes; the real build queue runs, and the tests drain it between updates.
/// </summary>
[Trait("Tier", "Slow")]
public class TerrainChunkSchedulerTests
{
    private const double R = 600_000;
    private const int MaxLevel = 5;

    private sealed class FakeMesh
    {
        public FakeMesh(TerrainQuadtreeKey key) => Key = key;
        public TerrainQuadtreeKey Key { get; }
        public bool Released { get; set; }
        public bool Drawn { get; set; }
    }

    /// <summary>A scheduler with a fake handle that records every callback.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly List<FakeMesh> Released = new();
        public readonly HashSet<TerrainQuadtreeKey> Shown = new();
        public readonly TerrainChunkScheduler<FakeMesh> Scheduler;

        public Rig(int capacity = 512, int maxLevel = MaxLevel)
        {
            Scheduler = new TerrainChunkScheduler<FakeMesh>(
                R,
                (lat, lon) => 800.0 * Math.Sin(lat * 7) * Math.Cos(lon * 5),
                result => new FakeMesh(result.Key),
                mesh =>
                {
                    Assert.False(mesh.Released, $"{mesh.Key} released twice");
                    Assert.False(mesh.Drawn, $"{mesh.Key} released while drawn");
                    mesh.Released = true;
                    Released.Add(mesh);
                },
                (key, mesh) =>
                {
                    Assert.True(Shown.Add(key), $"{key} shown twice");
                    mesh.Drawn = true;
                },
                (key, mesh) =>
                {
                    Assert.True(Shown.Remove(key), $"{key} hidden but not shown");
                    mesh.Drawn = false;
                },
                maxLevel: maxLevel,
                workerCount: 2)
            {
                UploadBudgetMs = 1000.0,
                MeshCacheCapacity = capacity,
            };
        }

        public void Dispose() => Scheduler.Dispose();

        /// <summary>One update with the invariants that must hold at every step.</summary>
        public void Step(Vec3d camera)
        {
            Scheduler.Update(camera);
            AssertNoDrawnKeyUnderDrawnAncestor();
            Assert.True(Shown.SetEquals(Scheduler.DrawnKeys), "show/hide callbacks disagree with the drawn set");
            Assert.True(Scheduler.CachedChunkCount <= Scheduler.MeshCacheCapacity, "LRU over capacity");
        }

        /// <summary>Updates until nothing is pending, no result waits and the drawn set stops changing.</summary>
        public void Settle(Vec3d camera)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            int stable = 0;
            while (stable < 3)
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException("terrain builds did not finish");
                var before = Scheduler.ActiveChunkCount;
                Step(camera);
                bool quiet = Scheduler.Queue.IsIdle && Scheduler.ActiveChunkCount == before;
                stable = quiet ? stable + 1 : 0;
                if (!quiet)
                    Thread.Sleep(1);
            }
        }

        public void AssertNoDrawnKeyUnderDrawnAncestor()
        {
            var drawn = new HashSet<TerrainQuadtreeKey>(Scheduler.DrawnKeys);
            foreach (var key in drawn)
            {
                var k = key;
                while (!k.IsRoot)
                {
                    k = k.Parent;
                    Assert.False(drawn.Contains(k), $"{key} is drawn under drawn ancestor {k}");
                }
            }
        }

        /// <summary>Sum of drawn key areas in units where one cube face is 1 (a level-L key is 4^-L).</summary>
        public double DrawnFaceArea()
        {
            double sum = 0;
            foreach (var key in Scheduler.DrawnKeys)
                sum += Math.Pow(0.25, key.Level);
            return sum;
        }
    }

    /// <summary>Camera positions in body-fixed metres: far out, down to the ground, across it, and up again.</summary>
    private static IEnumerable<Vec3d> CameraPath()
    {
        // Out in space, then straight down over one face point.
        foreach (var altitude in new[] { 5_000_000.0, 600_000.0, 150_000.0, 40_000.0, 8_000.0, 1_500.0, 300.0 })
            yield return new Vec3d(R + altitude, 0, 0);
        // Across the ground, over a cube-face edge and a corner region (the face-0/face-4 edge is at lat 45).
        for (int i = 0; i <= 8; i++)
        {
            double angle = Math.PI / 4 * (0.6 + i * 0.1);
            yield return new Vec3d((R + 300) * Math.Cos(angle), 0, (R + 300) * Math.Sin(angle));
        }
        // Back up.
        foreach (var altitude in new[] { 5_000.0, 90_000.0, 900_000.0 })
            yield return new Vec3d(R + altitude, 0, 0);
    }

    [Fact]
    public void ScriptedCameraPath_NoDrawnKeyUnderDrawnAncestor_AtAnyStep()
    {
        using var rig = new Rig();
        foreach (var camera in CameraPath())
        {
            // Every step, including the ones while builds are still in flight: no key under a drawn ancestor.
            for (int i = 0; i < 3; i++)
            {
                rig.Step(camera);
                Thread.Sleep(1);
            }
        }
    }

    [Fact]
    public void ScriptedCameraPath_DrawnKeysCoverTheCubeFacesExactlyOnce_OnceBuildsFinish()
    {
        using var rig = new Rig();
        foreach (var camera in CameraPath())
        {
            rig.Settle(camera);
            // Six faces, each of area 1: every drawn key counted once, none under another.
            Assert.InRange(rig.DrawnFaceArea(), 6.0 - 1e-9, 6.0 + 1e-9);
            // The drawn set is exactly the quadtree's leaves once every build has finished.
            Assert.True(rig.Scheduler.Quadtree.Leaves.ToHashSet().SetEquals(rig.Scheduler.DrawnKeys),
                $"drawn set differs from the leaves at {camera}");
            Assert.Equal(0, rig.Scheduler.PendingChunkCount);
        }
    }

    [Fact]
    public void ScriptedCameraPath_DrawnAreaNeverExceedsTheSphere()
    {
        // While builds are in flight the surface may briefly have holes (first frames), but never overlap: area <= 6.
        using var rig = new Rig();
        foreach (var camera in CameraPath())
        {
            rig.Step(camera);
            Assert.True(rig.DrawnFaceArea() <= 6.0 + 1e-9, $"area {rig.DrawnFaceArea()} over 6 at {camera}");
        }
    }

    [Fact]
    public void MeshCache_NeverExceedsCapacity_AndEvictsOldestFirst()
    {
        const int capacity = 6;
        using var rig = new Rig(capacity);
        var releasedSeen = 0;
        // Plan 2218: the path is flown again while nothing has been evicted yet. One pass (76 updates a millisecond apart) was over before the
        // below-normal workers had built anything when other test projects filled every core, and the cache then never filled. The clock is
        // a guard against a hang only.
        var guard = System.Diagnostics.Stopwatch.StartNew();
        for (var pass = 0; pass == 0 || (rig.Released.Count == 0 && guard.Elapsed.TotalMinutes < 10); pass++)
        foreach (var camera in CameraPath())
        {
            for (int i = 0; i < 4; i++)
            {
                var before = rig.Scheduler.CachedKeysOldestFirst.ToList();
                rig.Step(camera);
                var evicted = rig.Released.Skip(releasedSeen).Select(m => m.Key).ToList();
                releasedSeen = rig.Released.Count;

                // Every eviction in one update happens before any chunk is shown, so the keys that were already cached
                // leave as a prefix of the old order (oldest first); the others were added during this very update.
                // A key evicted early in the update can be rebuilt by a late worker result, cached again at the end and
                // evicted a second time in the same update (worker timing), so each key counts once, at its first eviction.
                var fromBefore = evicted.Where(before.Contains).Distinct().ToList();
                Assert.Equal(before.Take(fromBefore.Count).ToList(), fromBefore);
                Assert.True(rig.Scheduler.CachedChunkCount <= capacity);
                Thread.Sleep(1);
            }
        }
        Assert.True(rig.Released.Count > 0, "the path never filled the LRU, so the test checked nothing");
    }

    [Theory]
    [InlineData(0, 6_000.0)]          // edge 2 → arc 2R, capped at 1 % of R
    [InlineData(3, 6_000.0)]          // edge 0.25 → arc 150 km, capped
    [InlineData(8, 4_687.5)]          // edge 2/256 → 600000 × 2/256
    [InlineData(10, 1_171.875)]       // edge 2/1024 → 600000 × 2/1024
    public void SkirtDepth_ByLevel_MatchesHandValues(int level, double expectedMetres)
    {
        var key = new TerrainQuadtreeKey(0, level, 0, 0);
        Assert.Equal(expectedMetres, TerrainChunkScheduler<object>.SkirtDepthMetres(key, R), 6);
    }

    [Theory]
    [InlineData(3, 6_000.0)]
    [InlineData(10, 1_171.875)]
    public void BuiltChunkSkirt_DropsBySkirtDepth(int level, double expectedDepth)
    {
        using var rig = new Rig(maxLevel: 10);
        var key = new TerrainQuadtreeKey(0, level, 1, 1);
        var data = rig.Scheduler.Queue.BuildNow(key).Terrain;
        var centre = data.CentreWorld;
        // South skirt row (edge 0) sits under grid row 0, vertex for vertex.
        for (int k = 0; k < TerrainChunk.VertsPerSide; k++)
        {
            var main = (data.PositionsLocal[k] + centre).Length;
            var skirt = (data.PositionsLocal[TerrainChunk.GridVertexCount + k] + centre).Length;
            Assert.Equal(expectedDepth, main - skirt, 3);
        }
    }

    [Theory]
    [InlineData(1.0, 600_000.0, true)]
    [InlineData(700_000.0, 600_000.0, true)]
    [InlineData(701_999.0, 600_000.0, true)]
    [InlineData(702_001.0, 600_000.0, false)]
    [InlineData(5_000_000.0, 600_000.0, false)]
    public void DisplayRule_DefaultMultiplierIsAbout100KmOnTheHomeBody(double distance, double radius, bool wants)
    {
        Assert.Equal(wants, TerrainDisplayRule.WantsTerrain(distance, radius));
    }

    // Plan 345: requests start where the camera looks.

    [Fact]
    public void RequestScore_IsTheDistanceAheadAndFourTimesItBehind()
    {
        var camera = new Vec3d(0, 0, 0);
        var forward = new Vec3d(0, 0, 1);
        var ahead = TerrainChunkScheduler<FakeMesh>.RequestScore(camera, new Vec3d(0, 0, 100), forward);
        var behind = TerrainChunkScheduler<FakeMesh>.RequestScore(camera, new Vec3d(0, 0, -100), forward);
        var beside = TerrainChunkScheduler<FakeMesh>.RequestScore(camera, new Vec3d(100, 0, 0), forward);
        Assert.InRange(ahead, 99.999, 100.001);
        Assert.InRange(behind, 399.99, 400.01);
        Assert.InRange(beside, 249.9, 250.1);
        Assert.True(ahead < beside && beside < behind);
    }

    [Fact]
    public void RequestScore_WithoutAForwardIsTheDistance()
    {
        var score = TerrainChunkScheduler<FakeMesh>.RequestScore(new Vec3d(0, 0, 0), new Vec3d(3, 4, 0), null);
        Assert.InRange(score, 4.999, 5.001);
        Assert.InRange(TerrainChunkScheduler<FakeMesh>.RequestScore(new Vec3d(1, 1, 1), new Vec3d(1, 1, 1), new Vec3d(0, 0, 1)), -1e-9, 1e-9);
    }

    [Fact]
    public void LookingAtTheGround_StillCoversTheSurfaceWithNoHolesAndNoOverlap()
    {
        using var rig = new Rig();
        var camera = new Vec3d(0, 0, R + 20_000);
        foreach (var forward in new[] { new Vec3d(0, 0, -1), new Vec3d(1, 0, 0), new Vec3d(0, 0, 1) })
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            var stable = 0;
            while (stable < 3)
            {
                Assert.True(DateTime.UtcNow < deadline, "terrain builds did not finish");
                var before = rig.Scheduler.ActiveChunkCount;
                rig.Scheduler.Update(camera, forward);
                rig.AssertNoDrawnKeyUnderDrawnAncestor();
                stable = rig.Scheduler.Queue.IsIdle && rig.Scheduler.ActiveChunkCount == before ? stable + 1 : 0;
                Thread.Sleep(1);
            }
            Assert.InRange(rig.DrawnFaceArea(), 5.999, 6.001);
        }
    }

    [Fact]
    public void ReleaseAll_HidesWhatIsDrawnAndReleasesEveryMeshOnce()
    {
        using var rig = new Rig();
        var camera = new Vec3d(0, 0, R + 5_000);
        rig.Settle(camera);
        var drawnBefore = rig.Scheduler.ActiveChunkCount;
        var cachedBefore = rig.Scheduler.CachedChunkCount;
        Assert.True(drawnBefore > 0);

        rig.Scheduler.ReleaseAll();

        Assert.Empty(rig.Shown);
        Assert.Equal(0, rig.Scheduler.ActiveChunkCount);
        Assert.Equal(0, rig.Scheduler.CachedChunkCount);
        Assert.Equal(drawnBefore + cachedBefore, rig.Released.Count);
        Assert.Equal(rig.Released.Count, rig.Released.Select(m => m.Key).Distinct().Count());
    }
}
