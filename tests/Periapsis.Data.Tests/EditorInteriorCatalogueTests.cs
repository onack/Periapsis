// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for <see cref="EditorInteriorCatalogue"/>: extracts the six interior scenes
/// (level12..level17) with crew subtrees and baked lighting excluded, verifies cross-file
/// mesh resolution, and validates the static-batch data is carried through.
/// Corpus-backed: skips when no install is present.
/// </summary>
[Trait("Tier", "Install")]
public class EditorInteriorCatalogueTests
{
    /// <summary>
    /// An excluded subtree's CONTENTS must not be present. The excluded node itself may still appear
    /// as a childless stub: the walker declines to descend into it but still emits the node, which is
    /// what "husk" means everywhere else in this milestone. Asserting its total absence is stricter
    /// than the contract and fails on the stub.
    /// </summary>
    private static void AssertSubtreeNotDescended(ObjectNode node, string name)
    {
        if (string.Equals(node.Name, name, StringComparison.Ordinal))
        {
            Assert.True(node.Children.Count == 0,
                $"excluded subtree \"{name}\" was descended into: {node.Children.Count} children");
            Assert.True(node.Meshes.Count == 0,
                $"excluded subtree \"{name}\" carries {node.Meshes.Count} meshes");
        }

        foreach (var child in node.Children)
            AssertSubtreeNotDescended(child, name);
    }

    /// <summary>
    /// The crew subtree is excluded — the surviving node count should be much smaller
    /// than the ~5,500 unfiltered count. For each scene, the interior geometry should be
    /// under 300 nodes (confirmed by block 4 measurement).
    /// </summary>
    [InstallFact]
    public void CrewSubtree_IsExcluded()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var facilities = new[] { EditorFacility.VAB, EditorFacility.SPH };
        var tiers = new[] { 1, 2, 3 };

        foreach (var facility in facilities)
        {
            foreach (var tier in tiers)
            {
                var result = EditorInteriorCatalogue.ExtractInterior(dataDir, facility, tier);
                if (result.RootNode == null) continue;

                int nodeCount = CountNodes(result.RootNode);

                // The crew subtree is 5,334-5,476 nodes on its own and the whole scene is
                // 5,440-5,765, so an extraction that still contained it could not come in under a
                // thousand. The bound was 300 until Light (classId 108) was decoded and the
                // baked-light groups stopped being excluded — VAB tier 2 alone carries 386 light
                // nodes, so 300 was asserting "no crew AND no lights", which is not this test's job.
                Assert.True(nodeCount < 1000,
                    $"{facility} tier {tier}: {nodeCount} nodes — the crew subtree alone is ~5,400, so this looks unpruned");

                // Say it directly as well, so the bound above cannot drift into meaninglessness.
                AssertSubtreeNotDescended(result.RootNode, "VABCrew");
                AssertSubtreeNotDescended(result.RootNode, "SPHCrew");
            }
        }
    }

    /// <summary>
    /// The prefab extractor path (Extract with GameObject pathId) still works
    /// and produces the same result as before the refactor, using sharedassets9.assets.
    /// This validates Block 1 is non-regressive.
    /// </summary>
    [InstallFact]
    public void PrefabExtractor_StillWorks()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var sf = SerializedFile.Open(path);
        var hierarchy = SceneHierarchy.Build(sf);
        var workspace = new AssetWorkspace(dataDir);

        // Find one tier-prefab root GameObject to test.
        long? tierRootGoPathId = null;
        foreach (var (goPathId, go) in hierarchy.GameObjectsByPathId)
        {
            if (go.Name.EndsWith("Level1", StringComparison.Ordinal) ||
                go.Name.EndsWith("_lvl1", StringComparison.Ordinal))
            {
                // Verify it's a scene root.
                var transform = hierarchy.GetTransformOfGameObject(goPathId);
                if (transform != null && (transform.Father.FileId != 0 || transform.Father.PathId == 0))
                {
                    tierRootGoPathId = goPathId;
                    break;
                }
            }
        }

        Assert.NotNull(tierRootGoPathId);

        // Extract using the original path (GameObject pathId).
        var extractor = new FacilityModelExtractor(dataDir, path, sf, workspace);
        var result = extractor.Extract(tierRootGoPathId.Value);

        // Should produce a valid result with meshes resolved.
        Assert.NotNull(result.RootNode);
        Assert.True(result.MeshFilterCount > 0);
        Assert.True(result.InternalCount + result.ExternalCount + result.NullCount > 0);
    }

    /// <summary>
    /// Count the total number of nodes in a tree (for validating crew exclusion).
    /// </summary>
    private static int CountNodes(ObjectNode node)
    {
        int count = 1;
        foreach (var child in node.Children)
            count += CountNodes(child);
        return count;
    }

    /// <summary>
    /// Count renderers with StaticBatchWindow set (non-zero submesh count).
    /// </summary>
    private static int CountBatchedRenderers(ObjectNode node)
    {
        int count = node.StaticBatchWindow != null && node.StaticBatchWindow.SubMeshCount != 0 ? 1 : 0;
        foreach (var child in node.Children)
            count += CountBatchedRenderers(child);
        return count;
    }

    /// <summary>
    /// Block 3: Verify that all six interior scenes produce the exact baseline statistics.
    /// </summary>
    [InstallFact]
    public void Block3_AllSixInteriors_MatchBaselineStatistics()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        // Each tuple: (facility, tier, nodes, meshFilters, internal, external, null, dangling,
        //              distinctMeshObjects, distinctMeshNames, batched)
        // Baseline: docs/plans/038-editor-interiors.md "038a measurement", as revised by 038e.
        //
        // The two VAB rows dropped when the lens-flare billboards were excluded (038e): VAB tier 1
        // loses SpotlightFlares' 12 quads (36 -> 24 nodes, 18 -> 6 MeshFilters) and VAB tier 3 loses
        // lamp_flare1's single quad (199 -> 198, 76 -> 75). Corpus MeshFilter total 186 -> 173. The
        // invariants that matter did not move: 0 null, 0 dangling, and 51 batched renderers.
        //
        // The node counts then rose again (038f) when Light (classId 108) was decoded and the
        // baked-light groups stopped being excluded, since those nodes now reach the tree and get
        // built: SPH 48->62 / 61->107, VAB 24->94 / 45->428 / 198->330. Enabled lights reached:
        // 15, 4, 52, 75, 386, 134 — 666 in total. MeshFilters, batched, null and dangling are
        // untouched by that change, which is the point of asserting them separately.
        //
        // Two distinct-mesh columns, because they are different quantities and conflating them
        // once already produced a false "the baseline is wrong" report. 038a's column counts
        // distinct mesh *objects* (MeshesByPathId, keyed by source file + pathId); several of
        // those objects share a name, so the distinct *name* count is lower. Both are asserted
        // so neither can drift unnoticed.
        // Plan 287: rows SPH 1-3 and VAB 1-2 each gained the interior's decal object(s), which the extractor no longer skips (corpus filters 173 -> 179).
        var cases = new[]
        {
            (EditorFacility.SPH, 1, 62, 27, 24, 3, 0, 0, 4, 4, 24),
            (EditorFacility.SPH, 2, 31, 18, 15, 3, 0, 0, 4, 4, 15),
            (EditorFacility.SPH, 3, 107, 25, 0, 25, 0, 0, 25, 18, 0),
            (EditorFacility.VAB, 1, 94, 7, 2, 5, 0, 0, 6, 6, 2),
            (EditorFacility.VAB, 2, 428, 27, 8, 19, 0, 0, 8, 8, 8),
            // Plan 559: the mesh cache's key named the path id but not the file, so seven of VAB 3's external meshes took the mesh of an earlier file's same path id (67 distinct -> 74, 46 names -> 47; the elevator truck drew a 58 by 72 m strip pattern).
            (EditorFacility.VAB, 3, 330, 75, 2, 73, 0, 0, 74, 47, 2),
        };

        int totalFilters = 0;
        int totalBatched = 0;
        int totalNull = 0;
        int totalDangling = 0;

        foreach (var tc in cases)
        {
            var facility = tc.Item1;
            var tier = tc.Item2;
            var expNodes = tc.Item3;
            var expFilters = tc.Item4;
            var expInternal = tc.Item5;
            var expExternal = tc.Item6;
            var expNull = tc.Item7;
            var expDangling = tc.Item8;
            var expDistinctMeshes = tc.Item9;
            var expDistinctNames = tc.Item10;
            var expBatched = tc.Item11;

            var result = EditorInteriorCatalogue.ExtractInterior(dataDir, facility, tier);
            Assert.NotNull(result.RootNode);

            int actualNodes = CountNodes(result.RootNode);
            int actualBatched = CountBatchedRenderers(result.RootNode);

            Assert.Equal(expFilters, result.MeshFilterCount);
            Assert.Equal(expInternal, result.InternalCount);
            Assert.Equal(expExternal, result.ExternalCount);
            Assert.Equal(expNull, result.NullCount);
            Assert.Equal(expDangling, result.DanglingCount);
            Assert.Equal(expDistinctMeshes, result.MeshesByPathId.Count);
            Assert.Equal(expDistinctNames, result.DistinctMeshNames.Count);
            Assert.Equal(expBatched, actualBatched);

            totalFilters += result.MeshFilterCount;
            totalNull += result.NullCount;
            totalDangling += result.DanglingCount;
            totalBatched += actualBatched;
        }

        // Cross-check totals against 038a
        Assert.Equal(179, totalFilters);
        Assert.Equal(0, totalNull);
        Assert.Equal(0, totalDangling);
        Assert.Equal(51, totalBatched);
    }

    /// <summary>
    /// Block 4: Verify level12's static-batch windows tile the shared mesh.
    /// Each submesh of the combined mesh should be claimed by at most one renderer.
    /// </summary>
    [InstallFact]
    public void Block4_Level12_StaticBatchWindows_TileTheSharedMesh()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var result = EditorInteriorCatalogue.ExtractInterior(dataDir, EditorFacility.SPH, 1);
        Assert.NotNull(result.RootNode);

        // Collect all windows from the tree
        var windows = new List<(ushort first, ushort count)>();
        CollectBatchWindows(result.RootNode, windows);

        Assert.Equal(24, windows.Count);

        // Sort by firstSubMesh
        windows.Sort((a, b) => a.first.CompareTo(b.first));

        // Find the total submesh count
        ushort maxSubmesh = 0;
        foreach (var w in windows)
            if (w.first + w.count > maxSubmesh)
                maxSubmesh = (ushort)(w.first + w.count);

        // Verify tiling: each submesh is covered exactly once
        var coverage = new bool[maxSubmesh];
        foreach (var w in windows)
        {
            for (ushort i = 0; i < w.count; i++)
            {
                int idx = w.first + i;
                Assert.False(coverage[idx], $"Submesh {idx}: double-coverage (windows overlap)");
                coverage[idx] = true;
            }
        }

        // All submeshes should be covered
        for (int i = 0; i < maxSubmesh; i++)
            Assert.True(coverage[i], $"Submesh {i}: not covered by any window");
    }

    /// <summary>
    /// Collect all static-batch windows from a node tree.
    /// </summary>
    private static void CollectBatchWindows(ObjectNode node, List<(ushort first, ushort count)> windows)
    {
        if (node.StaticBatchWindow != null && node.StaticBatchWindow.SubMeshCount != 0)
            windows.Add((node.StaticBatchWindow.FirstSubMesh, node.StaticBatchWindow.SubMeshCount));
        foreach (var child in node.Children)
            CollectBatchWindows(child, windows);
    }

}
