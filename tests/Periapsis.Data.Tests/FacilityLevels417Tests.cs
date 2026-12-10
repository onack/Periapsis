// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 417 (career step 03): the per-level records of the facility component (docs/17 §5.4). Corpus-backed: skips when no install is present. The expected key lists were read from the
/// install's bytes (the tooltip text stored with each level); the prices are asserted by shape (every one of the nine buildings has three levels, a price that rises) and the exact
/// figures are printed so a reader can compare them with the specification.
/// </summary>
public class FacilityLevels417Tests
{
    private readonly ITestOutputHelper _out;

    public FacilityLevels417Tests(ITestOutputHelper output) => _out = output;

    private static readonly string[] Buildings =
    {
        "VehicleAssemblyBuilding", "SpaceplaneHangar", "LaunchPad", "Runway", "TrackingStation", "ResearchAndDevelopment", "AstronautComplex", "MissionControl", "Administration",
    };

    private static FacilityCatalogue? Open()
    {
        var dataDir = KspCorpus.KspDataDirectory;
        if (dataDir == null)
            return null;
        var path = Path.Combine(dataDir, "sharedassets9.assets");
        return File.Exists(path) ? FacilityCatalogue.Build(SerializedFile.Open(path)) : null;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void EveryBuildingHasThreeLevels_WithRisingPrices_StatKeysAreTheSameAtEveryLevel_AndConnectorsHaveNoLevelList()
    {
        if (Open() is not { } catalogue)
            return;
        foreach (var name in Buildings)
        {
            var node = catalogue.Nodes.Single(n => n.Name == name && n.Tiers is not null);
            Assert.NotNull(node.Levels);
            Assert.Equal(3, node.Levels!.Count);
            _out.WriteLine(name + ": " + string.Join(", ", node.Levels.Select(l => l.Cost.ToString("0"))) + " | " + string.Join(" ", node.Levels[0].StatKeys));
            Assert.True(node.Levels[1].Cost > 0 && node.Levels[2].Cost > node.Levels[1].Cost, name + " prices must rise");
            Assert.True(node.Levels[0].Cost < node.Levels[1].Cost, name + " base value is below the first upgrade");
            Assert.All(node.Levels, l => Assert.NotEmpty(l.StatKeys));
        }

        // The stat keys are the same at every level and name the limits the step enforces.
        var expected = new Dictionary<string, string[]>
        {
            ["VehicleAssemblyBuilding"] = new[] { "CraftParts", "ActionGroups" },
            ["SpaceplaneHangar"] = new[] { "CraftParts", "ActionGroups" },
            ["LaunchPad"] = new[] { "CraftSizeHgtDiam", "CraftMass" },
            ["Runway"] = new[] { "CraftSize", "CraftMass" },
            ["TrackingStation"] = new[] { "MapMode", "DSNRange", "UnownedObjects", "ManeuverTool" },
            ["ResearchAndDevelopment"] = new[] { "ScienceCost", "EVASrfSample", "FuelTransfer" },
            ["AstronautComplex"] = new[] { "CrewCount", "EVA", "EVAFlags" },
            ["MissionControl"] = new[] { "ContractCount", "FlightPlanning" },
            ["Administration"] = new[] { "StrategyCount", "StrategyRange" },
        };
        foreach (var (name, keys) in expected)
        {
            var node = catalogue.Nodes.Single(n => n.Name == name && n.Tiers is not null);
            foreach (var level in node.Levels!)
                Assert.Equal(keys, level.StatKeys);
        }

        // Connectors and the flag pole have no level list.
        foreach (var node in catalogue.Nodes.Where(n => !n.IsUpgradable))
            Assert.Null(node.Levels);
    }

    [Fact]
    public void LevelInfo_StatKeys_SkipLocalisationLabels()
    {
        var level = new FacilityLevelInfo(1.0, "[#autoLOC_6002236] [CrewCount] [#autoLOC_6002237]\n[EVA]\n[EVAFlags]");
        Assert.Equal(new[] { "CrewCount", "EVA", "EVAFlags" }, level.StatKeys);
    }

    // The spawn-marker probe moved to docs/analysis-tools/installprobes (plan 759 slice 2).
}
