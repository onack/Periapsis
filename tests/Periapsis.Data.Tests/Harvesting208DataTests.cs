// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 208 M2: the harvester, animation-group, widened converter and abundance readers against the install's real configs,
/// with the M1 census denominators (docs/25) as literals.
/// </summary>
[Trait("Tier", "Install")]
public class Harvesting208DataTests
{
    [InstallFact]
    public void Both_drills_and_all_eight_processor_modules_and_the_fuel_cells_are_read()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        Assert.True(Directory.Exists(gameData), "missing in the install: " + gameData);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);

        // Drills: 2 of the catalogue's parts, 1 module each (docs/25 §2).
        var drills = ResourceHarvesterData.BuildByPartName(catalogue.Parts);
        Assert.Equal(2, drills.Count);
        Assert.Equal(2, drills.Values.Sum(v => v.Count));
        var mini = Assert.Single(drills["MiniDrill"]);
        Assert.Equal("Ore", mini.ResourceName);
        Assert.Equal(0.3, mini.Efficiency, 9);
        Assert.Equal(0.025, mini.HarvestThreshold, 9);
        Assert.Equal(0, mini.HarvesterType);
        Assert.True(mini.AutoShutdown);
        var miniCharge = Assert.Single(mini.Inputs);
        Assert.Equal("ElectricCharge", miniCharge.ResourceName);
        Assert.Equal(3.0, miniCharge.Ratio, 9);
        var radial = Assert.Single(drills["RadialDrill"]);
        Assert.Equal(1.5, radial.Efficiency, 9);
        Assert.Equal(0.0, radial.HarvestThreshold, 12); // absent
        Assert.Equal(15.0, Assert.Single(radial.Inputs).Ratio, 9);

        // Converters: 10 modules over 4 parts in all (docs/25 §4); the widened reader gets every one.
        var modules = ResourceConverterData.BuildModulesByPartName(catalogue.Parts);
        Assert.Equal(4, modules.Count);
        Assert.Equal(10, modules.Values.Sum(v => v.Count));
        Assert.Equal(8, modules["ISRU"].Count + modules["MiniISRU"].Count);
        Assert.Equal(new[] { 0, 1, 2, 3 }, modules["ISRU"].Select(m => m.ModuleIndex).ToArray());
        Assert.Equal(new[] { 0, 1, 2, 3 }, modules["MiniISRU"].Select(m => m.ModuleIndex).ToArray());
        Assert.All(modules["ISRU"].Concat(modules["MiniISRU"]), m =>
        {
            Assert.True(m.AutoShutdown);
            Assert.False(string.IsNullOrEmpty(m.ConverterName));
            Assert.Equal(2, m.Inputs.Count);
            Assert.Equal("ElectricCharge", m.Inputs[1].ResourceName);
            Assert.Equal(30.0, m.Inputs[1].Ratio, 9);
            Assert.All(m.Outputs, o => Assert.False(o.DumpExcess));
            Assert.Equal(ResourceConverterData.DefaultFillAmount, m.FillAmount, 12); // FillAmount is absent
        });

        // ISRU module 0 (Lf+Ox): Ore 0.5, LiquidFuel 0.45, Oxidizer 0.55. MiniISRU module 0: Ore 2.5, 0.225, 0.275.
        var isru = modules["ISRU"][0];
        Assert.Equal(0.5, isru.Inputs[0].Ratio, 9);
        Assert.Equal(new[] { "LiquidFuel", "Oxidizer" }, isru.Outputs.Select(o => o.ResourceName).ToArray());
        Assert.Equal(new[] { 0.45, 0.55 }, isru.Outputs.Select(o => o.Ratio).ToArray());
        var miniIsru = modules["MiniISRU"][0];
        Assert.Equal(2.5, miniIsru.Inputs[0].Ratio, 9);
        Assert.Equal(new[] { 0.225, 0.275 }, miniIsru.Outputs.Select(o => o.Ratio).ToArray());
        Assert.Equal("MonoPropellant", Assert.Single(modules["MiniISRU"][3].Outputs).ResourceName);

        // The fuel cells read exactly as before (the plan 195 scope is untouched; the wide reader agrees on them).
        var cells = ResourceConverterData.BuildByPartName(catalogue.Parts);
        Assert.Equal(2, cells.Count);
        foreach (var name in new[] { "FuelCell", "FuelCellArray" })
        {
            var narrow = Assert.Single(cells[name]);
            var wide = Assert.Single(modules[name]);
            Assert.Equal(narrow.Inputs, wide.Inputs);
            Assert.Equal(narrow.Outputs, wide.Outputs);
            Assert.Equal(narrow.FillAmount, wide.FillAmount, 12);
            Assert.False(wide.AutoShutdown);
        }

        // Animation groups: docs/25 §3 lists 6 parts (of its 358-part census); this catalogue also holds other folders'
        // parts that carry the module, so the count is a floor. Of them exactly the 2 drills deploy.
        var groups = AnimationGroupData.BuildByPartName(catalogue.Parts);
        foreach (var name in new[] { "ISRU", "MiniDrill", "OrbitalScanner", "RadialDrill", "SurveyScanner", "groundAnchor" })
            Assert.True(groups.ContainsKey(name), name);
        var deploy = groups.Where(kv => kv.Value.IsDrillDeploy).Select(kv => kv.Key).OrderBy(k => k).ToArray();
        Assert.Equal(new[] { "MiniDrill", "RadialDrill" }, deploy);
        Assert.Equal("Deploy", groups["MiniDrill"].DeployAnimationName);
        Assert.Equal("Drill_Deploy", groups["RadialDrill"].DeployAnimationName);
        Assert.Null(groups["ISRU"].DeployAnimationName);

        // The ore distribution gives 8 % everywhere except the two zeroed bodies.
        var table = ResourceAbundanceTable.FromDirectory(gameData);
        Assert.Equal(3, table.Count); // 1 global and 2 planetary entries name Ore (docs/25 §5)
        Assert.Equal(0.08, table.Fraction("Ore", null), 9);
        Assert.Equal(0.08, table.Fraction("Ore", "Kerbin"), 9);
        Assert.Equal(0.0, table.Fraction("Ore", "Sun"), 12);
        Assert.Equal(0.0, table.Fraction("Ore", "Jool"), 12);
    }
}
