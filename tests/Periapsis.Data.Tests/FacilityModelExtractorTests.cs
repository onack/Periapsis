// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for <see cref="FacilityModelExtractor"/>: walks the 33 tier-prefab Transform trees
/// in sharedassets9.assets and verifies the docs/17 §6 mesh-reference accounting.
/// Corpus-backed: skips when no install is present.
/// </summary>
public class FacilityModelExtractorTests
{
    /// <summary>
    /// Regex matching the 33 tier-prefab root names (docs/17 §5.2).
    /// Names end with <c>Level&lt;digit&gt;</c> or <c>_lvl&lt;digit&gt;</c>.
    /// </summary>
    private static readonly Regex TierPrefabNamePattern = new(
        @"(Level\d+|_lvl\d+)$", RegexOptions.Compiled);

    /// <summary>
    /// Over the 33 tier prefabs, the raw corpus accounting is 578 internal + 37 external
    /// + 1 null = 616 MeshFilters (docs/17 §6). This extractor is a loader, so it applies
    /// §7.19.8's consequence — iterate renderers, not filters — and, per the current
    /// rendering milestone, excludes GOs named with "decal" (they draw opaque over the
    /// real terrain and z-fight). Plan 042 now also includes collider-only GOs (MeshFilter +
    /// MeshCollider, no MeshRenderer) flagged as collision, adding 9 filters beyond the
    /// rendered set: 566 internal + 34 external + 1 null = 601 total.
    /// One pass over the 33 tier prefabs also checks the distinct mesh names (330 once decal GOs
    /// are excluded, 346 with the plan 2148 collider-only meshes), that every tier root is found and extracts
    /// a root node with meshes, and that at least one known-inactive wreck node (docs/17 §8.4) round-trips as IsActive == false.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Tier_prefabs_mesh_accounting_distinct_names_roots_and_inactive_wreck_nodes()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var (extractor, tierRootGoPathIds) = Setup(dataDir);
        Assert.NotNull(extractor);
        Assert.Equal(33, tierRootGoPathIds.Count);

        int totalInternal = 0, totalExternal = 0, totalNull = 0, totalDangling = 0, totalFilters = 0;
        var allNames = new HashSet<string>();
        int nodesWithMeshes = 0;
        int inactiveNodeCount = 0;
        foreach (var goPathId in tierRootGoPathIds)
        {
            var result = extractor.Extract(goPathId);
            totalInternal += result.InternalCount;
            totalExternal += result.ExternalCount;
            totalNull += result.NullCount;
            totalDangling += result.DanglingCount;
            totalFilters += result.MeshFilterCount;
            foreach (var name in result.DistinctMeshNames)
                allNames.Add(name);

            Assert.NotNull(result.RootNode);
            nodesWithMeshes += CountNodesWithMeshes(result.RootNode);
            inactiveNodeCount += CountInactiveNodes(result.RootNode);
        }

        Assert.Equal(612, totalFilters);
        // Plan 2148: a node with a MeshCollider and no MeshFilter now gives its collider's own mesh across the tier prefabs
        // (4 more internal, 9 more external, 3 more with no mesh; the MeshFilter count is unchanged).
        Assert.Equal(593, totalInternal);
        Assert.Equal(43, totalExternal);
        Assert.Equal(4, totalNull);
        Assert.Equal(0, totalDangling);
        // Plan 2148: the 4 collider-only meshes (a MeshCollider with no MeshFilter) add 4 names.
        Assert.Equal(346, allNames.Count);

        Assert.True(nodesWithMeshes > 0, "expected at least some nodes with meshes");
        // Per docs/17 §8.4, there are wreck nodes that are inactive.
        Assert.True(inactiveNodeCount > 0, $"expected at least 1 inactive node, found {inactiveNodeCount}");
    }

    /// <summary>
    /// Plan 287: every <c>SkinnedMeshRenderer</c> in the facility scene file parses. The parser read a script-component header where a renderer has a
    /// 64-byte prefix and returned null for all of them. Each has a mesh and bones.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void SkinnedMeshRenderers_AllParse()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;
        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var sf = SerializedFile.Open(path);
        int total = 0, parsed = 0, withBones = 0;
        foreach (var (obj, _) in sf.EnumerateByClassId(137))
        {
            total++;
            var smr = SceneSkinnedMeshRenderer.Parse(sf.ReadObjectBytes(obj));
            if (smr == null) continue;
            parsed++;
            if (smr.Bones.Count > 0 && smr.Mesh.PathId != 0) withBones++;
        }

        Assert.True(total > 0);
        Assert.Equal(total, parsed);
        Assert.Equal(total, withBones);
    }

    /// <summary>
    /// Materials from SceneMeshRenderer.m_Materials are parsed and stored in
    /// FacilityModelResult.MaterialsByGoName. At least some tier prefabs yield materials
    /// (the VAB has a multi-material renderer with _MainTex / _BumpMap etc.).
    /// Over the facility materials every texture property carries 4 floats; the non-unit texture scales are reported.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void MaterialsCollected_FromMeshRendererComponents_and_texture_scales_carried()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var (extractor, tierRootGoPathIds) = Setup(dataDir);
        Assert.NotNull(extractor);

        int totalMaterials = 0;
        int gosWithMaterials = 0;
        int texProps = 0, nonUnit = 0, materials = 0, materialsNonUnit = 0;
        var dist = new SortedDictionary<string, int>();

        foreach (var goPathId in tierRootGoPathIds)
        {
            var result = extractor.Extract(goPathId);
            Assert.NotNull(result.MaterialsByGoName);
            if (result.MaterialsByGoName.Count > 0)
                gosWithMaterials++;
            foreach (var (_, matArray) in result.MaterialsByGoName)
                totalMaterials += matArray.Length;

            foreach (var (_, mats) in result.MaterialsByGoName)
            {
                foreach (var m in mats)
                {
                    materials++;
                    bool any = false;
                    foreach (var p in m.Material.Properties)
                    {
                        if (p.Kind != MaterialPropertyKind.Texture) continue;
                        texProps++;
                        Assert.True(p.Floats is { Length: 4 }, $"{m.Material.Name}.{p.Name} has no 4 floats");
                        if (p.Floats![0] != 1f || p.Floats[1] != 1f)
                        {
                            nonUnit++;
                            any = true;
                            var key = $"{p.Floats[0]:0.###} x {p.Floats[1]:0.###}";
                            dist[key] = dist.GetValueOrDefault(key) + 1;
                        }
                    }
                    if (any) materialsNonUnit++;
                }
            }
        }

        // The tier prefabs contain MeshRenderer components with real Material PPtrs.
        Assert.True(gosWithMaterials > 0, $"expected >0 GameObjects with materials, got {gosWithMaterials}");
        Assert.True(totalMaterials >= 5, $"expected >=5 total material entries, got {totalMaterials}");

        Console.WriteLine($"Facility texture scales: {nonUnit} of {texProps} texture properties non-(1,1); {materialsNonUnit} of {materials} materials have one.");
        foreach (var (k, v) in dist) Console.WriteLine($"  scale {k}: {v}");
        Assert.True(texProps > 0);
        Assert.True(nonUnit > 0, "expected at least one non-unit texture scale");
    }

    /// <summary>
    /// Shared set-up: open sharedassets9.assets, find the 33 tier-prefab root GameObjects,
    /// create a FacilityModelExtractor with an AssetWorkspace.
    /// Returns (null, empty) when the corpus is not available.
    /// </summary>
    // Plan 759: the scene hierarchy of the 526 MB asset file was rebuilt by every test of the class; once per class now (the tests of a class run one after another).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<(FacilityModelExtractor? Extractor, List<long> TierRootGoPathIds)>> SetupMemo = new();

    private static (FacilityModelExtractor? Extractor, List<long> TierRootGoPathIds) Setup(string dataDir) =>
        SetupMemo.GetOrAdd(dataDir, d => new(() => SetupUncached(d))).Value;

    private static (FacilityModelExtractor? Extractor, List<long> TierRootGoPathIds) SetupUncached(string dataDir)
    {
        var path = Path.Combine(dataDir, "sharedassets9.assets");
        if (!File.Exists(path)) return (null, new List<long>());

        var sf = SerializedFile.Open(path);
        var hierarchy = SceneHierarchy.Build(sf);
        var workspace = new AssetWorkspace(dataDir);

        // Build component → GameObject reverse map.
        var componentToGo = new Dictionary<long, long>();
        foreach (var (goPathId, go) in hierarchy.GameObjectsByPathId)
        {
            foreach (var (fileId, pathId) in go.Components)
            {
                if (fileId == 0 && pathId != 0)
                    componentToGo[pathId] = goPathId;
            }
        }

        // Build GameObject → Transform reverse map.
        var goToTransform = new Dictionary<long, long>();
        foreach (var (tPathId, t) in hierarchy.TransformsByPathId)
        {
            if (t.GameObject.FileId == 0 && t.GameObject.PathId != 0)
                goToTransform[t.GameObject.PathId] = tPathId;
        }

        // Identify the 33 tier-prefab root GameObjects by name pattern (docs/17 §5.2).
        var tierRootGoPathIds = new List<long>();
        foreach (var (goPathId, go) in hierarchy.GameObjectsByPathId)
        {
            if (!TierPrefabNamePattern.IsMatch(go.Name)) continue;

            // Verify this is a scene root (its Transform has no father).
            if (goToTransform.TryGetValue(goPathId, out var transformPathId)
                && hierarchy.TransformsByPathId.TryGetValue(transformPathId, out var t)
                && (t.Father.FileId != 0 || t.Father.PathId == 0))
            {
                tierRootGoPathIds.Add(goPathId);
            }
        }

        var extractor = new FacilityModelExtractor(dataDir, path, sf, workspace);
        return (extractor, tierRootGoPathIds);
    }

    /// <summary>Count ObjectNodes in the tree that are inactive (IsActive == false).</summary>
    private static int CountInactiveNodes(ObjectNode node)
    {
        int count = !node.IsActive ? 1 : 0;
        foreach (var child in node.Children)
            count += CountInactiveNodes(child);
        return count;
    }

    /// <summary>Count ObjectNodes in the tree that have at least one mesh.</summary>
    private static int CountNodesWithMeshes(ObjectNode node)
    {
        int count = node.Meshes.Count > 0 ? 1 : 0;
        foreach (var child in node.Children)
            count += CountNodesWithMeshes(child);
        return count;
    }

    /// <summary>Plan 222: texture properties carry [scaleX, scaleY, offsetX, offsetY].</summary>
    [Fact]
    public void ToMaterialData_TexturePropertiesCarryScaleAndOffset()
    {
        var m = new SceneMaterial
        {
            TextureEnvironments = new[]
            {
                new SceneTexEnv { PropertyName = "_MainTex", Scale = (4f, 5f), Offset = (0.25f, 0.5f) },
                new SceneTexEnv { PropertyName = "_BumpMap", Scale = (1f, 1f), Offset = (0f, 0f) },
            },
        };
        var props = m.ToMaterialData("t").Properties;
        Assert.Equal(new[] { 4f, 5f, 0.25f, 0.5f }, props[0].Floats);
        Assert.Equal(0, props[0].TextureIndex);
        Assert.Equal(new[] { 1f, 1f, 0f, 0f }, props[1].Floats);
        Assert.Equal(1, props[1].TextureIndex);
    }
}
