// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Career;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2363 (D): a saved craft's tanks are priced and weighed by the draft's rule (<see cref="CraftPartAmounts"/>): a DLL mod's tank that the config does
/// not list counts, the file's amount is clamped to the tank, a file resource the part has no tank for is dropped. The fixtures are install-free and fill
/// the provider with a fake tank (<c>HTPB 100</c>, as a fuel mod's booster has); the census at the end reads the stock <c>Ships</c> crafts.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class CraftPartAmountsTests : IDisposable
{
    private readonly ITestOutputHelper _out;

    public CraftPartAmountsTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>A booster with no config tank and a cost of 0, so the dry cost is 0 and the cost is what its tanks hold.</summary>
    private const string BoosterText = """
        PART
        {
            name = testBooster
            mass = 1
            cost = 0
        }
        """;

    /// <summary>A stock-style tank: a config <c>LiquidFuel</c> of 100 units, no cost of its own.</summary>
    private const string TankText = """
        PART
        {
            name = testTank
            mass = 1
            cost = 0
            RESOURCE
            {
                name = LiquidFuel
                amount = 100
                maxAmount = 100
            }
        }
        """;

    private static Func<string, PartDefinition?> Lookup(params string[] texts)
    {
        var byName = texts.Select(PartDefinition.Parse).ToDictionary(d => d.Name, StringComparer.Ordinal);
        return name => byName.TryGetValue(name, out var d) ? d : null;
    }

    /// <summary>Every resource at unit cost 1, so the cost is the units held.</summary>
    private static IReadOnlyDictionary<string, double> UnitCosts(params string[] names) =>
        names.ToDictionary(n => n, _ => 1.0, StringComparer.Ordinal);

    /// <summary>A craft of one test booster with the given RESOURCE nodes (the part name is the definition's).</summary>
    private static string CraftOf(string resourceNodes) => CraftOfPart("testBooster", resourceNodes);

    /// <summary>A craft of one part with the given RESOURCE nodes (text inserted as is).</summary>
    private static string CraftOfPart(string partName, string resourceNodes) =>
        "ship = Test\nPART\n{\n\tpart = " + partName + "\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\t" + resourceNodes + "\n}\n";

    private const string Solid = "RESOURCE\n            {\n                name = SolidFuel\n                amount = 140\n                maxAmount = 140\n            }";

    /// <summary>A fake provider that gives every part an <c>HTPB 100</c> tank (what the fuel mod's booster holds in the editor).</summary>
    private sealed class TankProvider : IExternalModuleProvider
    {
        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<ConfigNode>? craftModules) =>
            new ExternalPartScale(1.0, definition.MassTonnes ?? 0.0, new Dictionary<string, double> { ["HTPB"] = 100 });
    }

    [Fact]
    public void A_file_resource_the_part_has_no_tank_for_is_dropped_and_the_DLL_tank_is_priced()
    {
        ExternalModules.Provider = new TankProvider();
        var lookup = Lookup(BoosterText);
        var units = UnitCosts("SolidFuel", "HTPB");

        // The file names SolidFuel 140 (a stock-authored craft); the part's tank is HTPB 100, so the cost is 100, not 140.
        Assert.Equal(100.0, CraftCostRules.OfCraftText(CraftOf(Solid), lookup, units).Resources, 9);
    }

    [Fact]
    public void A_file_amount_of_the_tank_is_priced_at_that_amount()
    {
        ExternalModules.Provider = new TankProvider();
        var lookup = Lookup(BoosterText);
        var units = UnitCosts("SolidFuel", "HTPB");
        var file = "RESOURCE\n            {\n                name = HTPB\n                amount = 40\n                maxAmount = 100\n            }";

        Assert.Equal(40.0, CraftCostRules.OfCraftText(CraftOf(file), lookup, units).Resources, 9);
    }

    [Fact]
    public void A_part_with_no_RESOURCE_node_is_priced_full_with_the_DLL_tank()
    {
        ExternalModules.Provider = new TankProvider();
        var lookup = Lookup(BoosterText);

        Assert.Equal(100.0, CraftCostRules.OfCraftText(CraftOf(""), lookup, UnitCosts("HTPB")).Resources, 9);
    }

    [Fact]
    public void A_file_amount_above_the_tank_is_clamped_to_the_tank()
    {
        ExternalModules.Provider = new TankProvider();
        var lookup = Lookup(BoosterText);
        var file = "RESOURCE\n            {\n                name = HTPB\n                amount = 150\n                maxAmount = 150\n            }";

        Assert.Equal(100.0, CraftCostRules.OfCraftText(CraftOf(file), lookup, UnitCosts("HTPB")).Resources, 9);
    }

    [Fact]
    public void Without_a_provider_a_stock_craft_below_capacity_is_priced_at_its_own_amounts()
    {
        ExternalModules.Provider = null;
        var lookup = Lookup(TankText);
        var file = "RESOURCE\n            {\n                name = LiquidFuel\n                amount = 60\n                maxAmount = 100\n            }";
        var craft = CraftOfPart("testTank", file);

        Assert.Equal(60.0, CraftCostRules.OfCraftText(craft, lookup, UnitCosts("LiquidFuel")).Resources, 9);
    }

    [Fact]
    public void Facility_mass_of_a_saved_craft_follows_the_DLL_tank()
    {
        ExternalModules.Provider = new TankProvider();
        var lookup = Lookup(BoosterText);
        var densities = new Dictionary<string, double> { ["HTPB"] = 1.0, ["SolidFuel"] = 1.0 };
        var file = "RESOURCE\n            {\n                name = HTPB\n                amount = 40\n                maxAmount = 100\n            }";

        // The part's own mass (1 t) plus 40 units of HTPB at 1 kg each (0.04 t); the full tank is 0.1 t.
        var stats = FacilityLimitRules.OfCraftText(CraftOf(file), lookup, densities);
        Assert.NotNull(stats);
        Assert.Equal(1.04, stats!.Value.MassTonnes, 9);
        Assert.Equal(1.1, FacilityLimitRules.OfCraftText(CraftOf(""), lookup, densities)!.Value.MassTonnes, 9);
    }

    /// <summary>
    /// The census: over the stock install's <c>Ships</c> crafts, with no provider, the cost (every resource at unit cost) and the launch mass are what the
    /// earlier rule gave. The earlier rule is reproduced here (the file's own RESOURCE amounts, the craft's instance nodes only, no clamp); a craft whose
    /// number differs is listed with its part and resource. The census reports "changed of total" and expects none.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_ships_saved_craft_cost_and_mass_are_unchanged_by_the_draft_rule()
    {
        ExternalModules.Provider = null;
        var root = KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var units = densities.Keys.ToDictionary(k => k, _ => 1.0, StringComparer.Ordinal);
        Func<string, PartDefinition?> lookup = n => catalogue.ByName.TryGetValue(n, out var d) ? d : null;
        var modules = ModuleSupport.For(catalogue);

        var total = 0;
        var changed = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "Ships"), "*.craft", SearchOption.AllDirectories))
        {
            total++;
            var text = File.ReadAllText(file);
            var document = CraftDocument.Parse(text);
            var (legacyResources, legacyMass, _) = Legacy(document, lookup, units, densities);
            var cost = CraftCostRules.OfCraftText(text, lookup, units, modules);
            var stats = FacilityLimitRules.OfCraftText(text, lookup, densities, modules);
            var mass = stats?.MassTonnes ?? double.NaN;
            var same = System.Math.Abs(cost.Resources - legacyResources) < 1e-6 && System.Math.Abs(mass - legacyMass) < 1e-9;
            if (!same)
            {
                // A changed craft must now read what the editor's draft reads for it (the point of the rule): the saved file's total = the draft's.
                var agrees = false;
                if (EditorAssemblyDraftCraftLoader.Load(document, catalogue) is EditorAssemblyDraftCraftLoader.LoadResult.Success ok)
                {
                    var draftCost = CraftCostRules.OfDraft(ok.Draft, lookup, units).Resources;
                    var draftMass = FacilityLimitRules.OfDraft(ok.Draft, lookup, densities).MassTonnes;
                    agrees = System.Math.Abs(cost.Resources - draftCost) < 0.01 && System.Math.Abs(mass - draftMass) < 0.001;
                }
                changed.Add($"{Path.GetFileName(file)}: resources {cost.Resources:0.###} (was {legacyResources:0.###}, draft {(agrees ? "agrees" : "differs")}), mass {mass:0.####} t (was {legacyMass:0.####})");
                foreach (var diff in PartDiffs(document, lookup, modules))
                    changed.Add("    " + diff);
            }
        }
        var lines = changed.Where(l => !l.StartsWith("    ", StringComparison.Ordinal)).ToList();
        _out.WriteLine($"stock census: {lines.Count} of {total} crafts changed");
        foreach (var line in changed)
            _out.WriteLine("  " + line);
        Assert.All(lines, l => Assert.Contains("draft agrees", l));
    }

    /// <summary>The tanks of a craft's parts that the earlier rule and the draft rule hold differently: part, resource, the earlier amount and the new one.</summary>
    private static IEnumerable<string> PartDiffs(CraftDocument document, Func<string, PartDefinition?> lookup, ModuleSupport modules)
    {
        foreach (var p in document.Parts)
        {
            var def = lookup(p.GetPartName());
            if (def is null)
                continue;
            var switched = def.WithB9Choices(B9PartSwitch.SavedChoices(p.ChildNodes) is { Count: > 0 } choices ? choices : null);
            IReadOnlyDictionary<string, double>? before = null;
            if (p.ChildNodes.Any(c => string.Equals(c.Name, CraftResourceBuilder.ResourceNodeName, StringComparison.Ordinal)))
                before = CraftResourceBuilder.ResourcesForInstance(p, switched).ToDictionary(s => s.Name, s => s.Amount, StringComparer.Ordinal);
            var after = CraftPartAmounts.Of(p, switched, modules).Amounts;
            if (before is null && after is null)
                continue;
            var names = (before?.Keys ?? Enumerable.Empty<string>()).Union(after?.Keys ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (var name in names)
            {
                // A resource a side does not hold counts as 0 there (a zero ElectricCharge on an engine is no change in the cost).
                var a = before is not null && before.TryGetValue(name, out var x) ? x : 0.0;
                var b = after is not null && after.TryGetValue(name, out var y) ? y : 0.0;
                if (System.Math.Abs(a - b) > 1e-9)
                    yield return $"{p.GetPartName()} {name}: was {a:0.###}, now {b:0.###}";
            }
        }
    }

    /// <summary>The earlier rule (the file's instance RESOURCE amounts, else the config's full tanks; no kept nodes, no clamp), for the census.</summary>
    private static (double Resources, double MassTonnes, int Parts) Legacy(CraftDocument document, Func<string, PartDefinition?> lookup,
        IReadOnlyDictionary<string, double> units, IReadOnlyDictionary<string, double> densities)
    {
        double resources = 0, mass = 0;
        var parts = 0;
        foreach (var p in document.Parts)
        {
            var def = lookup(p.GetPartName());
            if (def is null)
                continue;
            var b9 = B9PartSwitch.SavedChoices(p.ChildNodes) is { Count: > 0 } choices ? choices : null;
            var switched = def.WithB9Choices(b9);
            var clamp = LaunchClampData.HasClamp(switched);
            IReadOnlyDictionary<string, double>? amounts = null;
            if (p.ChildNodes.Any(c => string.Equals(c.Name, CraftResourceBuilder.ResourceNodeName, StringComparison.Ordinal)))
            {
                var map = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var spec in CraftResourceBuilder.ResourcesForInstance(p, switched))
                    map[spec.Name] = spec.Amount;
                amounts = map;
            }
            resources += amounts is null
                ? PartCostRules.FullContentValue(switched, units, null)
                : PartCostRules.ResourceValue(amounts, units);
            // The old facility mass read the unswitched definition throughout (its mass and its tanks).
            if (!clamp)
            {
                parts++;
                var tonnes = 0.0;
                foreach (var (name, amount) in amounts ?? EditorPartResources.Of(def, null).ToDictionary(s => s.Name, s => s.MaxAmount, StringComparer.Ordinal))
                    tonnes += System.Math.Max(0.0, amount) * (densities.TryGetValue(name, out var d) ? d : 0.0) / 1000.0;
                mass += (def.MassTonnes ?? 0.0) + tonnes;
            }
        }
        return (resources, mass, parts);
    }
}
