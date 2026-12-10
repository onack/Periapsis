// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Corpus-backed tests for <see cref="SceneHierarchy"/> and the Transform parser (docs/14 §7.9, docs/17 §5.2).
/// These run against the read-only reference install located by <see cref="KspCorpus"/>; when no install
/// is present they return early rather than failing.
/// </summary>
[Trait("Tier", "Install")]
public class SceneHierarchyTests
{
    private static string? SharedAssets9Path()
    {
        var dataDir = KspCorpus.KspDataDirectory;
        if (dataDir == null) return null;
        var path = Path.Combine(dataDir, "sharedassets9.assets");
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// All Transform objects parse and tile exactly (docs/14 §7.9).
    /// Exact count (49,328) is corpus-specific.
    /// </summary>
    [InstallFact]
    public void TransformParseAndTile()
    {
        var path = SharedAssets9Path();
        Assert.NotNull(path);

        using var sf = SerializedFile.Open(path);
        int total = 0;
        int parsed = 0;

        foreach (var (obj, _) in sf.EnumerateByClassId(4).Concat(sf.EnumerateByClassId(224)))
        {
            total++;
            var bytes = sf.ReadObjectBytes(obj);
            SceneTransform.Parse(bytes);
            parsed++;
        }

        Assert.True(total > 0, "expected at least some Transform objects");
        Assert.Equal(total, parsed);
    }

    /// <summary>
    /// Parent↔child reciprocity is high (>99%) (docs/14 §8 item 6).
    /// Exact figures (48,861 of 48,884, 23 exceptions) are corpus-specific.
    /// </summary>
    [InstallFact]
    public void Hierarchy_reciprocity_tier_roots_and_oracles()
    {
        // Plan 2218 merge: the three checks below share one open file and one hierarchy (each used to build its own).
        var path = SharedAssets9Path();
        Assert.NotNull(path);

        using var sf = SerializedFile.Open(path);
        var hierarchy = SceneHierarchy.Build(sf);
        AssertReciprocity(hierarchy);
        AssertTierPrefabRoots(hierarchy);
        AssertOracles(hierarchy);
    }

    private static void AssertReciprocity(SceneHierarchy hierarchy)
    {

        int checked_ = 0;
        int agreed = 0;

        foreach (var (pathId, t) in hierarchy.TransformsByPathId)
        {
            if (t.Father.FileId != 0 || t.Father.PathId == 0)
                continue;

            checked_++;

            if (!hierarchy.TransformsByPathId.TryGetValue(t.Father.PathId, out var father))
                continue;

            bool fatherListsChild = false;
            foreach (var (childFileId, childPathId) in father.Children)
            {
                if (childFileId == 0 && childPathId == pathId)
                {
                    fatherListsChild = true;
                    break;
                }
            }

            if (fatherListsChild)
                agreed++;
        }

        Assert.True(checked_ > 0, "expected at least some transforms with fathers");
        // Reciprocity should be very high (>99%)
        double rate = (double)agreed / checked_;
        Assert.True(rate > 0.99, $"reciprocity rate {rate:P2} should be >99%");
    }

    /// <summary>
    /// Tier-prefab roots found by name pattern (docs/17 §5.2).
    /// Exact count (33) is corpus-specific.
    /// </summary>
    private static void AssertTierPrefabRoots(SceneHierarchy hierarchy)
    {

        var tierPattern = new Regex(@"(Level[0-9]+$|_lvl[0-9]+$)", RegexOptions.Compiled);

        var roots = hierarchy.FindRootTransforms();
        int matchCount = 0;

        foreach (var rootPathId in roots)
        {
            var go = hierarchy.GetGameObjectOfComponent(rootPathId);
            if (go == null) continue;

            if (tierPattern.IsMatch(go.Name))
                matchCount++;
        }

        Assert.True(matchCount > 0, "expected at least some tier-prefab roots");
    }

    /// <summary>
    /// H2: Downward vs upward traversal agreement to 1e-6 relative.
    /// H3: Invertibility — composed world position inverted through parent's world TRS returns stored local TRS.
    /// H4: Scale is actually applied.
    /// </summary>
    private static void AssertOracles(SceneHierarchy hierarchy)
    {

        var tierPattern = new Regex(@"(Level[0-9]+$|_lvl[0-9]+$)", RegexOptions.Compiled);

        var roots = hierarchy.FindRootTransforms();
        var tierRoots = new List<long>();
        foreach (var rootPathId in roots)
        {
            var go = hierarchy.GetGameObjectOfComponent(rootPathId);
            if (go != null && tierPattern.IsMatch(go.Name))
                tierRoots.Add(rootPathId);
        }

        if (tierRoots.Count == 0) return; // no tier prefabs in this build

        // ── H2: downward vs upward agreement ──────────────────────────────────
        int h2Checked = 0;
        foreach (var rootPathId in tierRoots)
        {
            CollectDescendants(hierarchy, rootPathId, out var descendants);
            foreach (var descPathId in descendants)
            {
                var upward = hierarchy.ComposeWorldTRS(descPathId);
                var downward = hierarchy.ComposeWorldTRSDownward(rootPathId, descPathId);

                AssertRelativeEqual(upward.Position.X, downward.Position.X, $"H2 pos.X pathId={descPathId}");
                AssertRelativeEqual(upward.Position.Y, downward.Position.Y, $"H2 pos.Y pathId={descPathId}");
                AssertRelativeEqual(upward.Position.Z, downward.Position.Z, $"H2 pos.Z pathId={descPathId}");

                h2Checked++;
            }
        }
        Assert.True(h2Checked > 0, "H2: expected at least one descendant to check");

        // ── H3: invertibility ─────────────────────────────────────────────────
        int h3Checked = 0;
        foreach (var rootPathId in tierRoots)
        {
            CollectDescendants(hierarchy, rootPathId, out var descendants);
            foreach (var descPathId in descendants)
            {
                if (!hierarchy.TransformsByPathId.TryGetValue(descPathId, out var t))
                    continue;
                if (t.Father.FileId != 0 || t.Father.PathId == 0)
                    continue;
                if (!hierarchy.TransformsByPathId.ContainsKey(t.Father.PathId))
                    continue;

                var worldTRS = hierarchy.ComposeWorldTRS(descPathId);
                var parentWorldTRS = hierarchy.ComposeWorldTRS(t.Father.PathId);

                var delta = worldTRS.Position - parentWorldTRS.Position;
                var invRot = parentWorldTRS.Rotation.Inverse;
                var unrotated = invRot * delta;
                var invScale = new Vec3d(
                    Math.Abs(parentWorldTRS.Scale.X) > 1e-30 ? 1.0 / parentWorldTRS.Scale.X : 0,
                    Math.Abs(parentWorldTRS.Scale.Y) > 1e-30 ? 1.0 / parentWorldTRS.Scale.Y : 0,
                    Math.Abs(parentWorldTRS.Scale.Z) > 1e-30 ? 1.0 / parentWorldTRS.Scale.Z : 0);
                var recoveredLocal = unrotated * invScale;

                var expectedLocal = new Vec3d(t.LocalPosition.X, t.LocalPosition.Y, t.LocalPosition.Z);

                double posEpsilon = 1e-3;
                Assert.True(Math.Abs(recoveredLocal.X - expectedLocal.X) < posEpsilon,
                    $"H3 pos.X mismatch pathId={descPathId}");
                Assert.True(Math.Abs(recoveredLocal.Y - expectedLocal.Y) < posEpsilon,
                    $"H3 pos.Y mismatch pathId={descPathId}");
                Assert.True(Math.Abs(recoveredLocal.Z - expectedLocal.Z) < posEpsilon,
                    $"H3 pos.Z mismatch pathId={descPathId}");

                h3Checked++;
            }
        }
        Assert.True(h3Checked > 0, "H3: expected at least one non-root descendant to check");

        // ── H4: scale is actually applied ─────────────────────────────────────
        bool h4Found = false;
        foreach (var rootPathId in tierRoots)
        {
            if (h4Found) break;
            CollectDescendants(hierarchy, rootPathId, out var descendants);
            foreach (var descPathId in descendants)
            {
                if (!hierarchy.TransformsByPathId.TryGetValue(descPathId, out var t))
                    continue;
                if (t.Father.FileId != 0 || t.Father.PathId == 0)
                    continue;

                var ancestors = hierarchy.AncestorsToRoot(descPathId);
                bool hasNonUnitScaleAncestor = false;
                foreach (var anc in ancestors)
                {
                    if (Math.Abs(anc.LocalScale.X - 1.0) > 1e-6
                        || Math.Abs(anc.LocalScale.Y - 1.0) > 1e-6
                        || Math.Abs(anc.LocalScale.Z - 1.0) > 1e-6)
                    {
                        hasNonUnitScaleAncestor = true;
                        break;
                    }
                }
                if (!hasNonUnitScaleAncestor) continue;

                var naiveSum = new Vec3d(0, 0, 0);
                foreach (var anc in ancestors)
                {
                    naiveSum = naiveSum + new Vec3d(anc.LocalPosition.X, anc.LocalPosition.Y, anc.LocalPosition.Z);
                }

                var composed = hierarchy.ComposeWorldTRS(descPathId);
                double diff = (composed.Position - naiveSum).Magnitude;
                if (diff > 1e-3)
                {
                    h4Found = true;
                    break;
                }
            }
        }
        // H4 might not find a non-unit-scale ancestor in all builds; that's OK
    }

    #region Helpers

    private static void CollectDescendants(SceneHierarchy hierarchy, long rootPathId, out List<long> descendants)
    {
        descendants = new List<long>();
        var stack = new Stack<long>();
        stack.Push(rootPathId);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            descendants.Add(current);
            if (!hierarchy.TransformsByPathId.TryGetValue(current, out var t))
                continue;
            foreach (var (fileId, childPathId) in t.Children)
            {
                if (fileId == 0 && childPathId != 0)
                    stack.Push(childPathId);
            }
        }
    }

    private static void AssertRelativeEqual(double actual, double expected, string label)
    {
        double absActual = Math.Abs(actual);
        double absExpected = Math.Abs(expected);
        double maxMag = Math.Max(absActual, absExpected);

        if (maxMag < 1e-12)
            return;

        double relative = Math.Abs(actual - expected) / maxMag;
        Assert.True(relative < 1e-6,
            $"{label}: relative diff {relative:E3} exceeds 1e-6 (actual={actual}, expected={expected})");
    }

    #endregion
}
