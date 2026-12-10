// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

public class TerrainQuadtreeKeyTests
{
    [Fact]
    public void Children_AreFourAtLevelPlusOne_and_the_parent_checks()
    {
        // Plan 2218 merge: the parent and root-parent checks (were Parent_IsHalfCoordinates, RootParent_HasNegativeLevel) run here.
        Parent_IsHalfCoordinates();
        RootParent_HasNegativeLevel();
        var key = new TerrainQuadtreeKey(2, 3, 5, 7);
        var children = key.Children;

        Assert.Equal(4, children.Length);
        Assert.Equal(new TerrainQuadtreeKey(2, 4, 10, 14), children[0]);
        Assert.Equal(new TerrainQuadtreeKey(2, 4, 11, 14), children[1]);
        Assert.Equal(new TerrainQuadtreeKey(2, 4, 10, 15), children[2]);
        Assert.Equal(new TerrainQuadtreeKey(2, 4, 11, 15), children[3]);
    }

    private static void Parent_IsHalfCoordinates()
    {
        var key = new TerrainQuadtreeKey(0, 5, 17, 23);
        var parent = key.Parent;

        Assert.Equal(new TerrainQuadtreeKey(0, 4, 8, 11), parent);
    }

    private static void RootParent_HasNegativeLevel()
    {
        var root = new TerrainQuadtreeKey(3, 0, 0, 0);
        Assert.True(root.IsRoot);
        Assert.Equal(-1, root.Parent.Level);
    }

    [Fact]
    public void SameFaceNeighbours_InteriorNode_HasAllFour()
    {
        var key = new TerrainQuadtreeKey(0, 2, 1, 1);
        var (north, south, east, west) = key.SameFaceNeighbours();

        Assert.NotNull(north);
        Assert.NotNull(south);
        Assert.NotNull(east);
        Assert.NotNull(west);
        Assert.Equal(new TerrainQuadtreeKey(0, 2, 1, 2), north.Value);
        Assert.Equal(new TerrainQuadtreeKey(0, 2, 1, 0), south.Value);
        Assert.Equal(new TerrainQuadtreeKey(0, 2, 2, 1), east.Value);
        Assert.Equal(new TerrainQuadtreeKey(0, 2, 0, 1), west.Value);
    }

    [Fact]
    public void SameFaceNeighbours_CornerNode_HasTwoNulls()
    {
        var key = new TerrainQuadtreeKey(0, 1, 0, 0);
        var (north, south, east, west) = key.SameFaceNeighbours();

        Assert.NotNull(north);
        Assert.Null(south);
        Assert.NotNull(east);
        Assert.Null(west);
    }

    [Fact]
    public void GridSize_IsPowerOfTwo()
    {
        Assert.Equal(1, new TerrainQuadtreeKey(0, 0, 0, 0).GridSize);
        Assert.Equal(2, new TerrainQuadtreeKey(0, 1, 0, 0).GridSize);
        Assert.Equal(8, new TerrainQuadtreeKey(0, 3, 0, 0).GridSize);
    }
}

public class TerrainQuadtreeTests
{
    [Fact]
    public void Constructor_CreatesSixRootLeaves()
    {
        var qt = new TerrainQuadtree(600_000);
        Assert.Equal(6, qt.Leaves.Count);

        for (int face = 0; face < 6; face++)
            Assert.Contains(new TerrainQuadtreeKey(face, 0, 0, 0), qt.Leaves);
    }

    [Fact]
    public void InvalidBodyRadius_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TerrainQuadtree(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TerrainQuadtree(-1));
    }

    private static void Update_CameraVeryFar_StaysAtSixRoots()
    {
        var qt = new TerrainQuadtree(600_000);
        qt.Update(new Vec3d(0, 10_000_000, 0));

        Assert.Equal(6, qt.Leaves.Count);
        foreach (var key in qt.Leaves)
            Assert.Equal(0, key.Level);
    }

    [Fact]
    public void Update_CameraClose_SplitsMultipleLevels_and_focused_face_and_balance()
    {
        // Plan 2218 merge: the focused-face and balance checks (were separate facts) use the same close camera; run here.
        Update_FocusedFace_HasMoreLeavesThanOthers();
        Balance_NoSameFaceNeighbourDiffersByMoreThanOne();
        var qt = new TerrainQuadtree(600_000);
        // Camera 100 m above the surface — should split to level 2+ at the sub-camera point.
        qt.Update(new Vec3d(0, 600_100, 0));

        int maxLevel = qt.Leaves.Max(k => k.Level);
        Assert.True(maxLevel >= 2, $"expected at least level 2, got {maxLevel}");
    }

    private static void Update_FocusedFace_HasMoreLeavesThanOthers()
    {
        var qt = new TerrainQuadtree(600_000);
        qt.Update(new Vec3d(0, 600_100, 0));

        // The +Y face (face 2) should have the most leaves.
        int face2Count = qt.Leaves.Count(k => k.Face == 2);
        Assert.True(face2Count > 1, "expected multiple leaves on the focused face");
    }

    private static void Balance_NoSameFaceNeighbourDiffersByMoreThanOne()
    {
        var qt = new TerrainQuadtree(600_000);
        qt.Update(new Vec3d(0, 600_100, 0));

        foreach (var key in qt.Leaves)
        {
            var (north, south, east, west) = key.SameFaceNeighbours();
            foreach (var nkey in new TerrainQuadtreeKey?[] { north, south, east, west })
            {
                if (nkey == null) continue;

                int nLevel = FindLeafLevel(qt, nkey.Value);
                if (nLevel < 0) continue; // cross-face neighbour, skip

                int diff = Math.Abs(key.Level - nLevel);
                Assert.True(diff <= 1,
                    $"balance violated: {key} (level {key.Level}) neighbour at level {nLevel}, diff={diff}");
            }
        }
    }

    [Fact]
    public void NodeCentre_IsOnSphere()
    {
        const double radius = 600_000;
        var qt = new TerrainQuadtree(radius);

        foreach (var key in qt.Leaves)
        {
            var centre = qt.NodeCentre(key);
            Assert.Equal(radius, centre.Length, 3);
        }
        // Plan 2218 merge: the face-0 centre (was NodeCentre_MatchesQuadsphereProjection) runs here.
        NodeCentre_MatchesQuadsphereProjection();
    }

    private static void NodeCentre_MatchesQuadsphereProjection()
    {
        const double radius = 0.5;
        var qt = new TerrainQuadtree(radius);

        // Root node centre for face 0 (+X): should be at (0.5, 0, 0) — the face normal direction.
        var centre = qt.NodeCentre(new TerrainQuadtreeKey(0, 0, 0, 0));
        Assert.Equal(0.5, centre.X, 9);
        Assert.Equal(0.0, centre.Y, 9);
        Assert.Equal(0.0, centre.Z, 9);
    }

    [Fact]
    public void CubeToSphereDir_AllFacesProduceUnitVectors()
    {
        for (int face = 0; face < 6; face++)
        {
            for (double u = -1; u <= 1; u += 0.25)
            {
                for (double v = -1; v <= 1; v += 0.25)
                {
                    var dir = TerrainQuadtree.CubeToSphereDir(face, u, v);
                    Assert.Equal(1.0, dir.Length, 9);
                }
            }
        }
    }

    [Fact]
    public void Merge_ReturnsToRootWhenCameraMovesFar()
    {
        // Plan 2218 merge: the far-camera roots check (was Update_CameraVeryFar_StaysAtSixRoots) runs first.
        Update_CameraVeryFar_StaysAtSixRoots();
        var qt = new TerrainQuadtree(600_000, maxLevel: 3);

        // Start close — should split.
        qt.Update(new Vec3d(0, 600_100, 0));
        int splitCount = qt.Leaves.Count;
        Assert.True(splitCount > 6, $"expected >6 leaves after close update, got {splitCount}");

        // Move far away — should merge back to roots.
        qt.Update(new Vec3d(0, 10_000_000, 0));
        Assert.Equal(6, qt.Leaves.Count);
    }

    private static int FindLeafLevel(TerrainQuadtree qt, TerrainQuadtreeKey query)
    {
        var key = query;
        while (key.Level >= 0)
        {
            // Bounds check: X and Y must be in [0, gridSize).
            int n = key.GridSize;
            if (key.X < 0 || key.X >= n || key.Y < 0 || key.Y >= n)
                return -1; // cross-face neighbour, not checkable here

            if (qt.Leaves.Contains(key))
                return key.Level;
            key = key.Parent;
        }
        return -1;
    }
}

public class TerrainQuadtreeBalanceCostTests
{
    // Regression (plan 058): the first balance pass over-split to 1,854 leaves at this camera
    // position (462 m above the home body's pad region) and took 41 ms per update.
    [Fact]
    public void NearSurfaceCamera_LeafCountStaysSmall()
    {
        const double r = 600000;
        const double s = r / 0.5;
        var cam = new Vec3d(0.13355428 * s, -0.00202164473 * s, -0.48222813 * s);
        var tree = new TerrainQuadtree(r, 11);
        tree.Update(cam);
        Assert.InRange(tree.Leaves.Count, 1, 300);
    }

    [Fact]
    public void AllNeighbours_AreSymmetricAndAdjacent_AcrossFaceEdges()
    {
        const int level = 3;
        int n = 1 << level;
        int crossFace = 0;
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            var key = new TerrainQuadtreeKey(face, level, x, y);
            foreach (var nb in key.AllNeighbours())
            {
                Assert.Equal(level, nb.Level);
                Assert.Contains(key, nb.AllNeighbours());
                if (nb.Face != face)
                    crossFace++;
            }
        }
        // 12 edges × 8 cells × 2 sides.
        Assert.Equal(12 * n * 2, crossFace);
    }

    [Fact]
    public void Balance_HoldsAcrossCubeEdges()
    {
        // Camera low over the +X/+Y cube edge: both faces refine there, and must stay 2:1.
        const double radius = 600_000;
        var qt = new TerrainQuadtree(radius);
        var edgeDir = new Vec3d(1, 1, 0.3).Normalized();
        qt.Update(edgeDir * (radius + 2_000));

        int crossChecked = 0;
        foreach (var key in qt.Leaves)
        {
            foreach (var nb in key.AllNeighbours())
            {
                int nLevel = CoveringLevel(qt, nb);
                if (nLevel < 0) continue; // finer than key; checked from the other side
                if (nb.Face != key.Face) crossChecked++;
                Assert.True(key.Level - nLevel <= 1,
                    $"balance violated across {key} -> {nb}: levels {key.Level} vs {nLevel}");
            }
        }
        Assert.True(crossChecked > 0);
    }

    private static int CoveringLevel(TerrainQuadtree qt, TerrainQuadtreeKey key)
    {
        for (var k = key; k.Level >= 0; k = k.Parent)
        {
            if (qt.IsLeaf(k))
                return k.Level;
            if (k.IsRoot)
                break;
        }
        return -1;
    }
}
