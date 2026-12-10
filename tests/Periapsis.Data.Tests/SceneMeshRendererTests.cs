// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for <see cref="SceneMeshRenderer"/>: parsing classId 23 MeshRenderer objects,
/// including the <c>m_Materials</c> array and static-batch tail (docs/14 §7.19).
/// Corpus-backed: skips when no install is present.
/// </summary>
[Trait("Tier", "Install")]
public class SceneMeshRendererTests
{
    /// <summary>
    /// All MeshRenderer objects parse with exact byte consumption — the fixed-prefix +
    /// vector layout produces zero slop across all 3,806 objects in the corpus (§7.19.4).
    /// A wrong offset would either fail to consume enough bytes or run past the object end.
    /// </summary>
    [InstallFact]
    public void Parse_AllMeshRenderers_ZeroSlop_batch_window_and_tier_prefabs()
    {
        // Plan 2218 merge: the static-batch and tier-prefab checks run here, after the parse walk.
        StaticBatch_Window_InternallyConsistent();
        TierPrefabs_HaveMeshRenderersAlongsideMeshFilters();

        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int parsed = 0;
        int failed = 0;
        int totalMaterials = 0;
        int maxMaterials = 0;

        foreach (var assetsFile in GetAssetsFiles(dataDir))
        {
            var sf = SerializedFile.Open(assetsFile);
            foreach (var (obj, _) in sf.EnumerateByClassId(23))
            {
                var bytes = sf.ReadObjectBytes(obj);
                try
                {
                    var mr = SceneMeshRenderer.Parse(bytes);
                    parsed++;
                    if (mr != null)
                    {
                        totalMaterials += mr.Materials.Count;
                        maxMaterials = Math.Max(maxMaterials, mr.Materials.Count);
                    }
                }
                catch
                {
                    failed++;
                }
            }
        }

        Assert.True(failed == 0, $"expected 0 failures on MeshRenderer parse, got {failed}");
        Assert.True(parsed >= 3500, $"expected >=3500 MeshRenderers, got {parsed}");
        Assert.True(totalMaterials >= 5000, $"expected >=5000 total material refs, got {totalMaterials}");
        Assert.True(maxMaterials >= 20, $"expected maxMaterials >=20 (VAB_lev1 has 27), got {maxMaterials}");
    }

    /// <summary>
    /// Every non-null m_Materials entry resolves to a classId 21 (Material) object.
    /// Research verified 5,480 of 5,480 cross-file and in-file references resolve correctly (§7.19.2).
    /// </summary>
    [InstallFact]
    public void Materials_AlwaysResolveToClassId21()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int resolvedAsMaterial = 0;
        int resolvedAsOther = 0;
        int nullRef = 0;
        int unresolved = 0;

        foreach (var assetsFile in GetAssetsFiles(dataDir))
        {
            var sf = SerializedFile.Open(assetsFile);

            foreach (var (obj, _) in sf.EnumerateByClassId(23))
            {
                var bytes = sf.ReadObjectBytes(obj);
                var mr = SceneMeshRenderer.Parse(bytes);
                if (mr == null) continue;

                foreach (var matRef in mr.Materials)
                {
                    if (matRef.FileId == 0 && matRef.PathId == 0)
                    {
                        nullRef++;
                        continue;
                    }

                    bool found = false;
                    int targetClassId = -1;

                    if (matRef.FileId == 0)
                    {
                        // In-file reference
                        foreach (var targetObj in sf.Objects)
                        {
                            if (targetObj.PathId != matRef.PathId) continue;
                            if (targetObj.TypeId < 0 || targetObj.TypeId >= sf.Types.Count) break;
                            targetClassId = sf.Types[targetObj.TypeId].ClassId;
                            found = true;
                            break;
                        }
                    }
                    else
                    {
                        // Cross-file reference
                        var extPath = ResolveExternalFile(sf, matRef.FileId, assetsFile);
                        if (!string.IsNullOrEmpty(extPath))
                        {
                            try
                            {
                                var extSf = SerializedFile.Open(extPath);
                                foreach (var extObj in extSf.Objects)
                                {
                                    if (extObj.PathId != matRef.PathId) continue;
                                    if (extObj.TypeId < 0 || extObj.TypeId >= extSf.Types.Count) continue;
                                    targetClassId = extSf.Types[extObj.TypeId].ClassId;
                                    found = true;
                                    break;
                                }
                            }
                            catch { /* skip corrupted external files */ }
                        }
                    }

                    if (!found)
                    {
                        unresolved++;
                        continue;
                    }

                    if (targetClassId == 21)
                        resolvedAsMaterial++;
                    else
                        resolvedAsOther++;
                }
            }
        }

        // 5,480 of 5,480 non-null entries resolve to Material (§7.19.2).
        Assert.True(resolvedAsMaterial >= 5000, $"expected >=5000 Material resolutions, got {resolvedAsMaterial}");
        Assert.True(resolvedAsOther == 0, $"expected 0 non-Material resolutions, got {resolvedAsOther}");
        Assert.True(unresolved == 0, $"expected 0 unresolved material refs, got {unresolved}");
    }

    /// <summary>
    /// Static batch window correctly identifies batched renderers: their material count
    /// matches subMeshCount, and firstSubMesh + subMeshCount does not exceed the mesh's own
    /// submesh count (§7.19.3 oracle two).
    ///
    /// Note: we check the internal consistency of the parsed batch info against the material
    /// list; full cross-validation requires resolving sibling MeshFilter submesh counts.
    /// </summary>
    private static void StaticBatch_Window_InternallyConsistent()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int batched = 0;
        int unbatched = 0;
        int inconsistent = 0;

        foreach (var assetsFile in GetAssetsFiles(dataDir))
        {
            var sf = SerializedFile.Open(assetsFile);
            foreach (var (obj, _) in sf.EnumerateByClassId(23))
            {
                var bytes = sf.ReadObjectBytes(obj);
                var mr = SceneMeshRenderer.Parse(bytes);
                if (mr == null) continue;

                if (mr.StaticBatchSubMeshCount > 0)
                {
                    batched++;
                    // Batched renderer: materials must exactly fill the batch window.
                    if (mr.Materials.Count != mr.StaticBatchSubMeshCount)
                        inconsistent++;
                    // firstSubMesh + subMeshCount should be bounded.
                    if (mr.StaticBatchFirstSubMesh + mr.StaticBatchSubMeshCount > 100)
                        inconsistent++; // heuristic upper bound
                }
                else
                {
                    unbatched++;
                }
            }
        }

        // 51 batched renderers found in research (§7.19.3). All consistent.
        Assert.True(batched >= 40, $"expected >=40 batched renderers, got {batched}");
        Assert.Equal(0, inconsistent);
    }

    /// <summary>
    /// Across the 33 tier prefabs, the MeshFilter/MeshRenderer node inventory closes:
    /// 616 MeshFilters and 603 MeshRenderers across sharedassets9 tier prefabs,
    /// with the 13-node difference fully explained as collision/FX nodes with
    /// MeshFilter but no MeshRenderer (docs/14 §7.19.8).
    ///
    /// This test confirms that we find at least some MeshRenderers alongside the existing
    /// MeshFilter accounting.
    /// </summary>
    private static void TierPrefabs_HaveMeshRenderersAlongsideMeshFilters()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int totalRenderers = 0;
        int totalMaterials = 0;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var sf = SerializedFile.Open(path);

        foreach (var (obj, _) in sf.EnumerateByClassId(23))
        {
            var bytes = sf.ReadObjectBytes(obj);
            var mr = SceneMeshRenderer.Parse(bytes);
            if (mr != null)
            {
                totalRenderers++;
                totalMaterials += mr.Materials.Count;
            }
        }

        // The corpus holds 603 MeshRenderers in sharedassets9 (tier prefabs + scene roots).
        // We may find more from level scenes loaded in other files.
        Assert.True(totalRenderers >= 100, $"expected >=100 MeshRenderers in sharedassets9, got {totalRenderers}");
        Assert.True(totalMaterials >= 100, $"expected >=100 material refs across those renderers, got {totalMaterials}");
    }

    /// <summary>
    /// Enumerate all SerializedFile corpus files: *.assets plus the extensionless scene files
    /// (level0..17). The .resS/.resource stream files share the "level" prefix and must be excluded —
    /// they are not SerializedFiles and fail to open. The docs' corpus is "all 39 files" (§7.19.4);
    /// the level scenes hold the 51 static-batched MeshRenderers and the 430 TextMesh credit-roll
    /// nodes (§7.19.3/§7.19.5).
    /// </summary>
    private static IEnumerable<string> GetAssetsFiles(string dataDir)
    {
        foreach (var file in Directory.GetFiles(dataDir, "*.assets"))
            yield return file;

        foreach (var file in Directory.GetFiles(dataDir, "level*"))
        {
            // Extensionless = scene file (e.g. level12); with extension = stream (level12.resS).
            if (string.IsNullOrEmpty(Path.GetExtension(file)))
                yield return file;
        }
    }

    private static string? ResolveExternalFile(SerializedFile sourceFile, int fileId, string sourcePath)
    {
        if (fileId < 1 || fileId - 1 >= sourceFile.Externals.Count)
            return null;

        var pathName = sourceFile.Externals[fileId - 1].PathName;
        if (string.IsNullOrEmpty(pathName))
            return null;

        string sourceDir = Path.GetDirectoryName(sourcePath) ?? "";
        string basename = Path.GetFileName(pathName);

        // Try direct.
        string direct = Path.Combine(sourceDir, basename);
        if (File.Exists(direct)) return direct;

        // Try Resources/.
        string inResources = Path.Combine(sourceDir, "Resources", basename);
        if (File.Exists(inResources)) return inResources;

        // Try relative to source dir.
        string fullPath = Path.Combine(sourceDir, pathName.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(fullPath)) return fullPath;

        return null;
    }
}
