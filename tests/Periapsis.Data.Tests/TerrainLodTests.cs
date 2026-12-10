// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1499: the screen-space split rule, the horizon test and the coarser water grid.</summary>
public class TerrainLodTests
{
    private const double R = 600_000;

    private static Vec3d Camera(double heightMetres, double latDegrees = -29.5, double lonDegrees = 22.5)
    {
        var lat = latDegrees * Math.PI / 180.0;
        var lon = lonDegrees * Math.PI / 180.0;
        return new Vec3d(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), Math.Cos(lat) * Math.Cos(lon)) * (R + heightMetres);
    }

    private static TerrainQuadtree Tree(double target, double fovDegrees = 75, double heightPixels = 1080, int maxLevel = 12)
    {
        var tree = new TerrainQuadtree(R, maxLevel)
        {
            TargetSpacingPixels = target,
            ProjectionScalePixels = target > 0 ? TerrainLodRules.ProjectionScalePixels(fovDegrees, heightPixels) : 0,
        };
        return tree;
    }

    private static int Count(TerrainQuadtree tree, Vec3d camera)
    {
        tree.Update(camera);
        return tree.Leaves.Count;
    }

    private static void Presets_AreLow40_Medium32_High24()
    {
        Assert.Equal(40.0, TerrainLodRules.TargetSpacingPixels(0));
        Assert.Equal(32.0, TerrainLodRules.TargetSpacingPixels(1));
        Assert.Equal(24.0, TerrainLodRules.TargetSpacingPixels(2));
        Assert.Equal(24.0, TerrainLodRules.TargetSpacingPixels(7));
        Assert.Equal(40.0, TerrainLodRules.TargetSpacingPixels(-3));
    }

    [Fact]
    public void ProjectionScale_IsHeightOverTwiceTanHalfFov_and_the_presets()
    {
        // Plan 2218 merge: the preset table (was Presets_AreLow40_Medium32_High24) runs here.
        Presets_AreLow40_Medium32_High24();

        Assert.Equal(540.0, TerrainLodRules.ProjectionScalePixels(90, 1080), 6);
    }

    [Theory]
    [InlineData(300.0)]
    [InlineData(10_000.0)]
    [InlineData(100_000.0)]
    public void PixelRule_NoLeafBeyondTheNearDiscIsOverTheTarget(double height)
    {
        foreach (var target in new[] { 24.0, 32.0, 40.0 })
        {
            var tree = Tree(target);
            var camera = Camera(height);
            tree.Update(camera);
            var scale = TerrainLodRules.ProjectionScalePixels(75, 1080);
            foreach (var leaf in tree.Leaves)
            {
                if (leaf.Level >= 12)
                    continue;
                var spacing = TerrainQuadtree.SpacingPixels(leaf, R, (camera - tree.NodeCentre(leaf)).Length, scale);
                // A leaf the camera does not look at on the far side stays coarse (the horizon rule), so only the nodes facing the camera count.
                if (tree.NodeCentre(leaf).Dot(camera) <= 0)
                    continue;
                Assert.True(spacing <= target * 1.0001, $"level {leaf.Level} spacing {spacing:F1} over target {target} at {height} m");
            }
        }
    }

    [Theory]
    [InlineData(300.0)]
    [InlineData(10_000.0)]
    public void PixelRule_HasFewerLeavesThanLegacyAtMediumAndLow_AndKeepsMoreAtHigh(double height)
    {
        var camera = Camera(height);
        var legacy = Count(Tree(0), camera);
        var low = Count(Tree(40), camera);
        var medium = Count(Tree(32), camera);
        var high = Count(Tree(24), camera);
        // The 2:1 balance grades every ring from the finest leaves near the camera outwards, so the leaf count barely depends on the target: Low and Medium never have more than the
        // legacy rule's, High more (the savings are the chunks' index steps, not fewer chunks).
        Assert.True(low <= medium, $"low {low} medium {medium}");
        Assert.True(medium <= legacy, $"medium {medium} legacy {legacy}");
        Assert.True(legacy < high, $"legacy {legacy} high {high}");
    }

    [Fact]
    public void LegacyRule_IsUnchangedWhenNoTargetIsSet()
    {
        var a = new TerrainQuadtree(R, 12);
        var b = new TerrainQuadtree(R, 12) { ProjectionScalePixels = 700 };
        var camera = Camera(800);
        a.Update(camera);
        b.Update(camera);
        Assert.True(a.Leaves.ToHashSet().SetEquals(b.Leaves));
    }

    [Fact]
    public void NearGuard_LeavesWithinOneKilometreAreNeverCoarserThanLegacy()
    {
        var camera = Camera(300);
        var legacy = Tree(0);
        legacy.Update(camera);
        var low = Tree(40);
        low.Update(camera);
        var newLeaves = low.Leaves.ToHashSet();
        int checkedLeaves = 0;
        foreach (var leaf in legacy.Leaves)
        {
            if ((camera - legacy.NodeCentre(leaf)).Length >= 1000.0)
                continue;
            checkedLeaves++;
            // No leaf of the new tree is this leaf's strict ancestor (that would be a coarser cover).
            var k = leaf;
            while (!k.IsRoot)
            {
                k = k.Parent;
                Assert.False(newLeaves.Contains(k), $"{leaf.Level} covered by a coarser leaf {k.Level}");
            }
        }
        Assert.True(checkedLeaves > 3);
    }

    [Fact]
    public void ZoomingInAndABiggerViewportSplitMore()
    {
        var camera = Camera(3_000);
        var normal = Count(Tree(32, 75, 1080), camera);
        var zoomed = Count(Tree(32, 20, 1080), camera);
        var tall = Count(Tree(32, 75, 2160), camera);
        Assert.True(zoomed > normal, $"zoomed {zoomed} normal {normal}");
        Assert.True(tall > normal, $"tall {tall} normal {normal}");
    }

    [Fact]
    public void Balance_NoLeafBordersOneMoreThanOneLevelCoarser()
    {
        foreach (var height in new[] { 300.0, 5_000.0, 60_000.0 })
        {
            var tree = Tree(40);
            tree.Update(Camera(height));
            var leaves = tree.Leaves.ToHashSet();
            foreach (var leaf in leaves)
            {
                if (leaf.Level < 2)
                    continue;
                foreach (var n in leaf.AllNeighbours())
                {
                    var k = n;
                    while (!leaves.Contains(k) && !k.IsRoot)
                        k = k.Parent;
                    if (leaves.Contains(k))
                        Assert.True(k.Level >= leaf.Level - 1, $"{leaf.Level} beside {k.Level}");
                }
            }
        }
    }

    [Fact]
    public void Hysteresis_AKeepsItsSplitWhileTheCameraBacksOffByUnderTwentyPercent()
    {
        var withHysteresis = Tree(32);
        var fresh = Tree(32);
        var strictlyMore = 0;
        foreach (var height in new[] { 600.0, 1_500.0, 4_000.0, 12_000.0 })
        {
            var near = Camera(height);
            var far = Camera(height * 1.12);
            withHysteresis.Update(near);
            withHysteresis.Update(far);
            var held = withHysteresis.Leaves.Count;
            fresh = Tree(32);
            var freshCount = Count(fresh, far);
            Assert.True(held >= freshCount, $"held {held} fresh {freshCount} at {height}");
            if (held > freshCount)
                strictlyMore++;
            // Going back reaches the same tree as a fresh one at the near position.
            withHysteresis.Update(near);
            var again = Count(Tree(32), near);
            Assert.True(withHysteresis.Leaves.Count >= again);
        }
        Assert.True(strictlyMore > 0);
        // Plan 2218 merge: the drift check (was Hysteresis_ADriftOfTenPercent...) runs after the back-off check.
        Hysteresis_ADriftOfTenPercentBuildsNoNewLeavesAfterTheFirstPass();
    }

    private static void Hysteresis_ADriftOfTenPercentBuildsNoNewLeavesAfterTheFirstPass()
    {
        var tree = Tree(32);
        var heights = new[] { 3_000.0, 3_150.0, 3_300.0, 3_150.0, 3_000.0, 3_150.0, 3_300.0, 3_150.0 };
        HashSet<TerrainQuadtreeKey>? afterFirstCycle = null;
        var changes = 0;
        for (var i = 0; i < heights.Length; i++)
        {
            tree.Update(Camera(heights[i]));
            var set = tree.Leaves.ToHashSet();
            if (i == 4)
                afterFirstCycle = set;
            if (i > 4)
                changes += set.Except(afterFirstCycle!).Count();
        }
        Assert.Equal(0, changes);
    }

    [Fact]
    public void HorizonHidden_ChunkOnTheFarSideIsHidden_NearOneIsNot()
    {
        var camera = Camera(300);
        var occluder = R - 3_000;
        Assert.True(TerrainHorizon.IsHidden(camera, camera.Normalized() * -R, 20_000, occluder));
        Assert.False(TerrainHorizon.IsHidden(camera, camera.Normalized() * R, 20_000, occluder));
        // A chunk well inside the visible cap, and one a little past the plain horizon (visible over the ground's height).
        var up = camera.Normalized();
        var side = new Vec3d(0, 1, 0).Cross(up).Normalized();
        var horizon = Math.Acos(occluder / camera.Length) + Math.Acos(occluder / (R + 1_000));
        Assert.False(TerrainHorizon.IsHidden(camera, (up * Math.Cos(horizon * 0.9) + side * Math.Sin(horizon * 0.9)) * R, 1_000, occluder));
        Assert.True(TerrainHorizon.IsHidden(camera, (up * Math.Cos(horizon * 1.6) + side * Math.Sin(horizon * 1.6)) * R, 1_000, occluder));
        // Plan 2218 merge: the camera-inside case (was HorizonHidden_CameraInsideTheOccluder_HidesNothing) runs here.
        HorizonHidden_CameraInsideTheOccluder_HidesNothing();
    }

    private static void HorizonHidden_CameraInsideTheOccluder_HidesNothing()
    {
        Assert.False(TerrainHorizon.IsHidden(new Vec3d(0, R - 5_000, 0), new Vec3d(0, -R, 0), 1_000, R - 3_000));
        Assert.False(TerrainHorizon.IsHidden(new Vec3d(0, R + 100, 0), new Vec3d(0, -R, 0), 1_000, 0));
    }

    [Fact]
    public void HorizonHidden_ImpliesTheBallBlocksEveryRayToEveryPointOfTheChunk()
    {
        // Brute force: for random cameras and chunk spheres, whenever the test says hidden, the segment from the camera to a random point in the sphere must meet the occluder ball.
        var rng = new Random(1499);
        var occluder = R - 2_000;
        var hidden = 0;
        for (var n = 0; n < 4_000; n++)
        {
            var camera = RandomDirection(rng) * (R + rng.NextDouble() * rng.NextDouble() * 400_000);
            var centre = RandomDirection(rng) * (R + (rng.NextDouble() * 2 - 1) * 4_000);
            var radius = rng.NextDouble() * rng.NextDouble() * 150_000;
            if (!TerrainHorizon.IsHidden(camera, centre, radius, occluder))
                continue;
            hidden++;
            for (var s = 0; s < 40; s++)
            {
                var offset = RandomDirection(rng) * (radius * Math.Cbrt(rng.NextDouble()));
                var point = centre + offset;
                Assert.True(SegmentMeetsBall(camera, point, occluder), $"point {s} of a hidden chunk is visible (camera {camera.Length - R:F0} m up, radius {radius:F0})");
            }
        }
        Assert.True(hidden > 200, $"only {hidden} hidden cases tried");
    }

    private static Vec3d RandomDirection(Random rng)
    {
        while (true)
        {
            var v = new Vec3d(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1);
            var l = v.Length;
            if (l > 0.01 && l <= 1)
                return v * (1.0 / l);
        }
    }

    private static bool SegmentMeetsBall(Vec3d from, Vec3d to, double radius)
    {
        var d = to - from;
        var t = Math.Clamp(-from.Dot(d) / d.Dot(d), 0.0, 1.0);
        var closest = from + d * t;
        return closest.Length <= radius * 1.000001;
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(6, 1)]
    [InlineData(7, 2)]
    [InlineData(8, 4)]
    [InlineData(12, 4)]
    public void WaterStep_ByLevelOnTheHomeBody(int level, int expected) =>
        Assert.Equal(expected, TerrainChunk.WaterStep(level, R, TerrainChunk.DefaultWaterSagMetres));

    [Fact]
    public void WaterStep_ZeroLimitKeepsTheFullGrid() => Assert.Equal(1, TerrainChunk.WaterStep(12, R, 0));

    [Theory]
    [InlineData(7, 17 * 17, 16 * 16 * 6)]
    [InlineData(9, 9 * 9, 8 * 8 * 6)]
    public void CoarseWater_HasTheFullGridsCornersAndOutwardTriangles(int level, int vertices, int indices)
    {
        foreach (var face in new[] { 0, 3, 5 })
        {
            var key = new TerrainQuadtreeKey(face, level, 11, 6);
            var water = TerrainChunk.GenerateWater(key, R);
            var full = TerrainChunk.GenerateWater(key, R, 0);
            Assert.Equal(vertices, water.PositionsLocal.Length);
            Assert.Equal(indices, water.Triangles.Length);
            Assert.Equal(33 * 33, full.PositionsLocal.Length);
            // The corners are the full grid's.
            var side = (int)Math.Sqrt(vertices);
            Assert.True((water.PositionsLocal[0] - full.PositionsLocal[0]).Length < 1e-6);
            Assert.True((water.PositionsLocal[side - 1] - full.PositionsLocal[32]).Length < 1e-6);
            Assert.True((water.PositionsLocal[side * (side - 1)] - full.PositionsLocal[32 * 33]).Length < 1e-6);
            Assert.True((water.PositionsLocal[side * side - 1] - full.PositionsLocal[33 * 33 - 1]).Length < 1e-6);
            // Every triangle faces away from the body.
            for (var t = 0; t < water.Triangles.Length; t += 3)
            {
                var p0 = water.PositionsLocal[water.Triangles[t]];
                var p1 = water.PositionsLocal[water.Triangles[t + 1]];
                var p2 = water.PositionsLocal[water.Triangles[t + 2]];
                var normal = (p1 - p0).Cross(p2 - p0);
                Assert.True(normal.Dot((p0 + p1 + p2) * (1.0 / 3.0) + water.CentreWorld) > 0);
            }
            foreach (var p in water.PositionsLocal)
                Assert.Equal(R, (p + water.CentreWorld).Length, 6);
        }
    }

    [Fact]
    public void CoarseWater_SagsUnderTheSphereByAtMostTheLimit()
    {
        foreach (var level in new[] { 7, 8, 10, 12 })
        {
            var key = new TerrainQuadtreeKey(2, level, 3, 5);
            var water = TerrainChunk.GenerateWater(key, R);
            var worst = 0.0;
            for (var t = 0; t < water.Triangles.Length; t += 3)
            {
                var a = water.PositionsLocal[water.Triangles[t]] + water.CentreWorld;
                var b = water.PositionsLocal[water.Triangles[t + 1]] + water.CentreWorld;
                var c = water.PositionsLocal[water.Triangles[t + 2]] + water.CentreWorld;
                // The worst place of a flat triangle is the middle of one of its edges (the diagonal's, for the right triangles of a grid).
                worst = Math.Max(worst, R - ((a + b) * 0.5).Length);
                worst = Math.Max(worst, R - ((b + c) * 0.5).Length);
                worst = Math.Max(worst, R - ((c + a) * 0.5).Length);
            }
            Assert.True(worst <= TerrainChunk.DefaultWaterSagMetres, $"level {level}: sag {worst:F3} m");
        }
    }
}

public class TerrainDecimationTests
{
    [Theory]
    [InlineData(1, 30.0, 32.0, 1)]
    [InlineData(1, 14.0, 32.0, 2)]   // 2 x 14 = 28 <= 0.9 x 32
    [InlineData(1, 7.0, 32.0, 4)]    // 4 x 7 = 28
    [InlineData(1, 16.0, 32.0, 1)]   // 2 x 16 = 32 is over 90 % of the target: stays whole
    [InlineData(2, 16.0, 32.0, 2)]   // already at 2: 32 is within the target, no band crossing
    [InlineData(2, 17.0, 32.0, 1)]   // 34 over the target: finer
    [InlineData(4, 9.0, 32.0, 2)]    // 36 over: one step finer
    public void Step_FollowsTheTargetWithABand(int current, double spacing, double target, int expected) =>
        Assert.Equal(expected, TerrainLodRules.DecimationStep(current, spacing, target, nearGuard: false));

    [Fact]
    public void Step_NearTheCameraIsAlwaysWhole() => Assert.Equal(1, TerrainLodRules.DecimationStep(4, 1.0, 32.0, nearGuard: true));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void DecimatedTriangles_AreOutwardAndUseOnlyEveryNthGridVertex(int step)
    {
        for (var face = 0; face < 6; face++)
        {
            var mesh = TerrainChunk.Generate(new TerrainQuadtreeKey(face, 3, 2, 5), 600_000, (lat, lon) => 800.0 * Math.Sin(lat * 50));
            var triangles = TerrainChunk.DecimatedTriangles(face, step);
            var quads = 32 / step;
            Assert.Equal(quads * quads * 6 + 4 * quads * 6, triangles.Length);
            for (var t = 0; t < triangles.Length; t += 3)
            {
                for (var c = 0; c < 3; c++)
                {
                    var index = triangles[t + c];
                    if (index < 33 * 33)
                        Assert.True(index % 33 % step == 0 && index / 33 % step == 0, $"vertex {index} is not on the step-{step} grid");
                }
            }
            // The grid triangles face away from the body, as the whole grid's do.
            for (var t = 0; t < quads * quads * 6; t += 3)
            {
                var p0 = mesh.PositionsLocal[triangles[t]];
                var p1 = mesh.PositionsLocal[triangles[t + 1]];
                var p2 = mesh.PositionsLocal[triangles[t + 2]];
                Assert.True((p1 - p0).Cross(p2 - p0).Dot((p0 + p1 + p2) * (1.0 / 3.0) + mesh.CentreWorld) > 0);
            }
        }
    }

    [Fact]
    public void DecimatedTriangles_StepOneIsTheSharedBuffer() =>
        Assert.Same(TerrainChunk.SharedTriangles(2, true), TerrainChunk.DecimatedTriangles(2, 1));
}
