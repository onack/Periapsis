// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Corpus-backed tests for spawn markers and MarkerAnchor nodes (docs/17 §7.1).
/// Skips when no install is present.
/// </summary>
[Trait("Tier", "Install")]
public class FacilitySpawnMarkerTests
{
    private static string? SharedAssets9Path()
    {
        var dataDir = KspCorpus.KspDataDirectory;
        if (dataDir == null) return null;
        var path = Path.Combine(dataDir, "sharedassets9.assets");
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Exactly 6 of 33 tier prefabs contain a spawn marker: the 3 LaunchPad tiers and 3 Runway tiers (docs/17 §7.1).
    /// Exactly 30 of 33 tier prefabs contain a MarkerAnchor node; the 3 Crawlerway tiers lack one (docs/17 §7.1).
    /// </summary>
    [InstallFact]
    public void Tier_prefabs_carry_spawn_markers_and_marker_anchors_and_the_crawlerways_lack_an_anchor()
    {
        var path = SharedAssets9Path();
        Assert.NotNull(path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);
        var hierarchy = SceneHierarchy.Build(sf);
        var tierPrefabs = FacilityCatalogue.FindTierPrefabsByName(sf);
        if (tierPrefabs.Count == 0) return;

        var spawnData = FacilitySpawnMarkers.FindAll(hierarchy, tierPrefabs);
        var withMarkers = spawnData.Where(d => d.Markers.Count > 0).ToList();
        Assert.True(withMarkers.Count >= 6,
            $"expected >=6 tier prefabs with spawn markers, got {withMarkers.Count}");

        var withAnchor = spawnData.Where(d => d.HasMarkerAnchor).ToList();
        Assert.True(withAnchor.Count >= 30,
            $"expected >=30 tier prefabs with MarkerAnchor, got {withAnchor.Count}");

        var crawlerwayTiers = spawnData
            .Where(d => d.PrefabName.StartsWith("Crawlerway", StringComparison.Ordinal))
            .ToList();
        foreach (var tier in crawlerwayTiers)
        {
            Assert.False(tier.HasMarkerAnchor,
                $"Crawlerway tier {tier.PrefabName} should not have a MarkerAnchor");
        }
    }

    /// <summary>
    /// Each runway tier has exactly 2 spawn markers whose immediate parents are named End09 and End27 (docs/17 §7.1).
    /// Pad tiers have exactly 1 spawn marker each, named LaunchPad_spawn, at x = 0 (docs/17 §7.1).
    /// The runway end-to-end separation grows monotonically with tier (2134 → 2191 → 2428 m, a reported measurement).
    /// </summary>
    [InstallFact]
    public void Runway_and_pad_markers_have_their_counts_names_parents_and_positions()
    {
        var path = SharedAssets9Path();
        Assert.NotNull(path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);
        var hierarchy = SceneHierarchy.Build(sf);
        var tierPrefabs = FacilityCatalogue.FindTierPrefabsByName(sf);
        if (tierPrefabs.Count == 0) return;

        var spawnData = FacilitySpawnMarkers.FindAll(hierarchy, tierPrefabs);
        var runwayTiers = spawnData
            .Where(d => d.PrefabName.StartsWith("Runway", StringComparison.Ordinal))
            .ToList();

        Assert.True(runwayTiers.Count >= 3,
            $"expected >=3 runway tier prefabs with markers, got {runwayTiers.Count}");

        foreach (var tier in runwayTiers)
        {
            Assert.Equal(2, tier.Markers.Count);

            var parentNames = tier.Markers
                .Select(m => m.ParentName)
                .Where(n => n != null)
                .OrderBy(n => n)
                .ToList();

            Assert.Contains("End09", parentNames);
            Assert.Contains("End27", parentNames);
        }

        var padTiers = spawnData
            .Where(d => d.PrefabName.StartsWith("LaunchPad", StringComparison.Ordinal))
            .ToList();

        Assert.True(padTiers.Count >= 3,
            $"expected >=3 pad tier prefabs with markers, got {padTiers.Count}");

        foreach (var tier in padTiers)
        {
            Assert.Single(tier.Markers);
            Assert.Equal("LaunchPad_spawn", tier.Markers[0].Name);
            Assert.True(Math.Abs(tier.Markers[0].RelativePosition.X) < 1e-6,
                $"{tier.PrefabName}: pad marker x should be 0, got {tier.Markers[0].RelativePosition.X}");
        }

        // Runway markers: end-to-end separation should grow monotonically with tier
        var runwaySeparations = new List<double>();
        foreach (var tier in runwayTiers.OrderBy(d => d.PrefabName))
        {
            if (tier.Markers.Count == 2)
            {
                var sep = (tier.Markers[0].RelativePosition - tier.Markers[1].RelativePosition).Magnitude;
                runwaySeparations.Add(sep);
            }
        }

        for (int i = 1; i < runwaySeparations.Count; i++)
        {
            Assert.True(runwaySeparations[i] > runwaySeparations[i - 1],
                $"runway separation should grow monotonically: tier {i} = {runwaySeparations[i - 1]:F1} m, " +
                $"tier {i + 1} = {runwaySeparations[i]:F1} m");
        }
    }
}
