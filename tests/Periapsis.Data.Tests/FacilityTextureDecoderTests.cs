// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for plan 036e's facility-texture pipeline:
/// <see cref="TextureRefKey"/> portability, the <see cref="FacilityModelExtractor.TextureReference"/>
/// → <see cref="DecodedTexture"/> split, and the material-entry texenv-index binding seam that the
/// Unity-side builder relies on (texture props bind by index into <c>TexturePPtrs</c>, not into a
/// global table).
/// Corpus-backed tests skip when no install is present.
/// </summary>
public class FacilityTextureDecoderTests
{
    /// <summary>Regex matching the 33 tier-prefab root names (docs/17 §5.2).</summary>
    private static readonly System.Text.RegularExpressions.Regex TierPrefabNamePattern = new(
        @"(Level\d+|_lvl\d+)$", System.Text.RegularExpressions.RegexOptions.Compiled);

    // ===== TextureRefKey portability =====

    [Fact]
    public void TextureRefKey_IsDeterministicAndDoesNotDependOnGetHashCode()
    {
        // The whole point of the key: the extractor emits it and the Unity builder receives it
        // through the same static formula, so the extra and the bind can never disagree about
        // which texture a given pathId means — including across the .NET 8 / Mono boundary where
        // long.GetHashCode() output differs.
        Assert.Equal(12345, FacilityModelExtractor.TextureRefKey.For(0, 12345));
        Assert.Equal(1000005, FacilityModelExtractor.TextureRefKey.For(1, 5));
        // 4299*1000000 + 27 = 4299000027, which wraps past int.MaxValue to 4032731 in unchecked arithmetic.
        // Deterministic, but the point is the wrap must reproduce identically everywhere —
        // asserting the wrapped result pins the formula.
        Assert.Equal(4032731, FacilityModelExtractor.TextureRefKey.For(4299, 27));

        // Two references that differ only in fileId must not collide.
        Assert.NotEqual(FacilityModelExtractor.TextureRefKey.For(0, 7), FacilityModelExtractor.TextureRefKey.For(1, 7));
        // Two references that differ only in pathId must not collide.
        Assert.NotEqual(FacilityModelExtractor.TextureRefKey.For(4, 7), FacilityModelExtractor.TextureRefKey.For(4, 8));
    }

    // ===== Seam: texenv ordinals must index TexturePPtrs =====

    /// <summary>
    /// Every texture property on every extracted material must index into that material's
    /// <see cref="SceneMaterialEntry.TexturePPtrs"/> (which carries SceneMaterial.TextureEnvironments
    /// order). A texture prop whose index falls outside the list, or points at a null PPtr, would
    /// bind the wrong texture — or none — at build time.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void MaterialTextureProperties_IndexIntoEntryTexturePptrs()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var (extractor, tierRootGoPathIds) = Setup(dataDir);
        Assert.NotNull(extractor);

        int totalTexturePropertySlots = 0;
        int outOfBoundsCount = 0;
        int nullPPtrCount = 0;

        foreach (var goPathId in tierRootGoPathIds)
        {
            var result = extractor.Extract(goPathId);
            foreach (var (_, entries) in result.MaterialsByGoName)
            {
                foreach (var entry in entries)
                {
                    foreach (var prop in entry.Material.Properties)
                    {
                        if (prop.Kind != MaterialPropertyKind.Texture)
                            continue;

                        totalTexturePropertySlots++;
                        if (prop.TextureIndex is not int idx
                            || idx < 0
                            || idx >= entry.TexturePPtrs.Count)
                        {
                            outOfBoundsCount++;
                            continue;
                        }

                        var (fileId, pathId) = entry.TexturePPtrs[idx];
                        if (fileId == 0 && pathId == 0)
                        {
                            // Unresolvable texture reference; decoder returns (0, 0) per
                            // FacilityModelExtractor.ResolveTextureForOwner, and Unity builder
                            // (FacilityMaterialBuilder) explicitly rejects null PPtrs (line 190).
                            nullPPtrCount++;
                        }
                    }
                }
            }
        }

        Assert.True(totalTexturePropertySlots > 0,
            $"expected at least one texture property across the tier prefabs, got {totalTexturePropertySlots}");

        Assert.Equal(0, outOfBoundsCount);
        Assert.Equal(18, nullPPtrCount); // plan 287: 10 + 8 from the eight facility decal materials, now extracted rather than skipped (their extra texture slots are empty)

        // 10 of 1859 slots are unbound, all legitimately (051 diagnosis): 9 are empty in the source
        // (raw PPtr (0,0): five _MainTex on tier-prefab GO 2513/4990/5196 materials, and the runway
        // flare materials' four _Image), and 1, pool._ReflectionTex at (0, 2452), points at ClassId 89
        // (Cubemap), not a Texture2D. No slot fails to resolve and no index is out of range.
        // No decoder defects — ResolveTextureForOwner correctly returns normalized (0,0), which the
        // Unity builder (FacilityMaterialBuilder.cs:190) explicitly rejects as "no texture".
    }

    // ===== Decode =====

    /// <summary>
    /// Decodes the union of texture references collected across all 33 tier prefabs. Most must
    /// decode; decoded dimensions must be sane; BC4/BC7 must come out software-decoded RGBA32 at
    /// exactly w·h·4 bytes, everything else raw pass-through.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Decode_ResolvesMostTierPrefabTextures()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var (extractor, tierRootGoPathIds) = Setup(dataDir);
        Assert.NotNull(extractor);

        var uniqueTextures = new Dictionary<int, FacilityModelExtractor.TextureReference>();
        foreach (var goPathId in tierRootGoPathIds)
        {
            var result = extractor.Extract(goPathId);
            foreach (var (key, texRef) in result.TextureReferences)
                uniqueTextures[key] = texRef;

            // The result's key and the formula must agree — the map is the cross-runtime contract.
            foreach (var (key, texRef) in result.TextureReferences)
                Assert.Equal(key, FacilityModelExtractor.TextureRefKey.For(texRef.PPtr.FileId, texRef.PPtr.PathId));
        }

        Assert.True(uniqueTextures.Count >= 5,
            $"expected at least 5 unique textures across the tier prefabs, got {uniqueTextures.Count}");

        int decoded = 0;
        int containers = 0;
        int withName = 0;
        foreach (var texRef in uniqueTextures.Values)
        {
            if (!string.IsNullOrEmpty(texRef.SourceFilePath))
                containers++;
            // At least one decoded reference carries Unity's m_Name (used to name Texture2D assets).
            if (!string.IsNullOrEmpty(FacilityTextureDecoder.TextureName(texRef)))
                withName++;

            var decodedTex = FacilityTextureDecoder.Decode(texRef, dataDir);
            if (decodedTex == null)
                continue;

            decoded++;
            Assert.True(decodedTex.Width > 0 && decodedTex.Height > 0,
                $"decoded dims must be positive for key {FacilityModelExtractor.TextureRefKey.For(texRef.PPtr.FileId, texRef.PPtr.PathId)}");
            Assert.True(decodedTex.PixelData.Length > 0);

            if (decodedTex.SourceFormat == UnityTextureFormat.BC4
                || decodedTex.SourceFormat == UnityTextureFormat.BC7)
            {
                Assert.Equal(DecodedFormat.RGBA32, decodedTex.Format);
                Assert.Equal(decodedTex.Width * decodedTex.Height * 4, decodedTex.PixelData.Length);
                Assert.Equal(1, decodedTex.MipCount);
            }
            else
            {
                Assert.Equal(DecodedFormat.RawBlockData, decodedTex.Format);
            }
        }

        Assert.True(containers > 0,
            "at least one texture reference should carry a real source container path (cache keying needs it)");
        Assert.True(withName > 0,
            $"expected at least one named texture across the tier prefabs, got {withName}");

        // A tier prefab's textures all live on disk in this install; a high success threshold
        // guards the pipeline while tolerating the odd unresolvable/missing-stream object.
        double successRate = uniqueTextures.Count == 0 ? 0 : (double)decoded / uniqueTextures.Count;
        Assert.True(successRate >= 0.7,
            $"decode success rate too low: {decoded}/{uniqueTextures.Count} ({successRate:P0})");
    }

    /// <summary>
    /// Shared set-up: open sharedassets9.assets, find the 33 tier-prefab root GameObjects,
    /// create a FacilityModelExtractor with an AssetWorkspace.
    /// Returns (null, empty) when the corpus is not available.
    /// </summary>
    // Plan 759: once per class (the tests of a class run one after another), not per test.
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

        var goToTransform = new Dictionary<long, long>();
        foreach (var (tPathId, t) in hierarchy.TransformsByPathId)
        {
            if (t.GameObject.FileId == 0 && t.GameObject.PathId != 0)
                goToTransform[t.GameObject.PathId] = tPathId;
        }

        var tierRootGoPathIds = new List<long>();
        foreach (var (goPathId, go) in hierarchy.GameObjectsByPathId)
        {
            if (!TierPrefabNamePattern.IsMatch(go.Name)) continue;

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
}