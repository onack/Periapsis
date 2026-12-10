// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 274: the catalogue panel's category, search and order rules, on parts written inline.</summary>
public class PartCatalogueQueryTests
{
    private static PartDefinition Part(string name, string? category, string? title = null) =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n{(category is null ? "" : $" category = {category}\n")}{(title is null ? "" : $" title = {title}\n")}}}\n");

    private static string Display(PartDefinition p) => p.Title ?? p.Name;

    [Fact]
    public void A_part_is_listed_under_its_category_and_Propulsion_folds_into_FuelTank()
    {
        Assert.Equal("Engine", PartCatalogueQuery.CategoryOf(Part("a", "Engine")));
        Assert.Equal("FuelTank", PartCatalogueQuery.CategoryOf(Part("b", "FuelTank")));
        Assert.Equal("FuelTank", PartCatalogueQuery.CategoryOf(Part("c", "Propulsion")));
    }

    [Theory]
    [InlineData("ModuleEngines")]
    [InlineData("ModuleEnginesFX")]
    public void A_Propulsion_part_with_an_engine_module_is_an_engine_not_a_tank(string module)
    {
        var engine = PartDefinition.Parse("PART\n{\n name = ion\n category = Propulsion\n MODULE\n {\n  name = " + module + "\n }\n}\n");
        Assert.Equal("Engine", PartCatalogueQuery.CategoryOf(engine));
        var tank = PartDefinition.Parse("PART\n{\n name = tank\n category = Propulsion\n MODULE\n {\n  name = ModuleCargoBay\n }\n RESOURCE\n {\n  name = XenonGas\n  maxAmount = 10\n }\n}\n");
        Assert.Equal("FuelTank", PartCatalogueQuery.CategoryOf(tank));
    }

    [Theory]
    [InlineData("2", "Structural")]
    [InlineData(" 7 ", "FuelTank")]
    [InlineData("8", "Engine")]
    [InlineData("11", "Ground")]
    [InlineData("0", "FuelTank")]
    [InlineData("99", "Other")]
    public void A_numeric_category_is_the_enum_value_it_stands_for(string declared, string expected) =>
        Assert.Equal(expected, PartCatalogueQuery.CategoryOf(Part("n", declared)));

    [Fact]
    public void A_part_with_no_or_an_unknown_category_goes_to_Other()
    {
        Assert.Equal("Other", PartCatalogueQuery.CategoryOf(Part("a", null)));
        Assert.Equal("Other", PartCatalogueQuery.CategoryOf(Part("b", "Mystery")));
        Assert.Equal("Other", PartCatalogueQuery.CategoryOf(Part("c", "engine"))); // category keys are exact
        // Merged from A_part_whose_config_category_is_odd_stays_where_the_config_puts_it: a part with a module that is not an engine keeps its own category.
        var gear = PartDefinition.Parse("PART\n{\n name = g\n category = Utility\n MODULE\n {\n  name = ModuleWheelSuspension\n }\n}\n");
        Assert.Equal("Utility", PartCatalogueQuery.CategoryOf(gear));
        // Merged from Robotics_is_its_own_category_and_is_not_hidden: Robotics is its own category and is listed.
        var robot = Part("hinge", "Robotics");
        Assert.Equal("Robotics", PartCatalogueQuery.CategoryOf(robot));
        Assert.False(robot.HiddenFromCatalogue);
    }

    [Fact]
    public void Parts_the_original_never_lists_are_hidden_from_the_catalogue_but_still_resolve()
    {
        Assert.True(Part("a", "none").HiddenFromCatalogue);
        Assert.True(Part("b", "-1").HiddenFromCatalogue);
        Assert.True(Part("c", null).HiddenFromCatalogue);
        Assert.True(PartDefinition.Parse("PART\n{\n name = d\n category = Engine\n TechHidden = True\n}\n").HiddenFromCatalogue);
        Assert.False(Part("e", "Engine").HiddenFromCatalogue);
        var cat = new PartCatalogue(new[] { Part("a", "none"), Part("e", "Engine") });
        Assert.Equal(new[] { "e" }, cat.ListedParts.Select(p => p.Name));
        Assert.True(cat.TryGet("a", out _));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_grid_has_no_Other_section_and_hides_what_the_original_hides()
    {
        var root = KspCorpus.InstallRootRequired;
        var (cat, _) = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData"));
        Assert.DoesNotContain("Other", PartCatalogueQuery.CategoriesWithParts(cat.ListedParts));
        Assert.Equal(22, cat.ListedParts.Count(p => PartCatalogueQuery.CategoryOf(p) == "Robotics"));
        foreach (var hidden in new[] { "kerbalEVA", "flag", "liquidEngine", "liquidEngine2", "spotLight1", "PotatoRoid", "HighGainAntenna5", "mk2LanderCabin" })
        {
            Assert.True(cat.TryGet(hidden, out _), hidden + " still resolves by name");
            Assert.DoesNotContain(cat.ListedParts, p => p.Name == hidden);
        }
        // Every node that unlocked a part still lists one (or is a hideEmpty leaf).
        Assert.DoesNotContain(cat.ListedParts, p => p.HiddenFromCatalogue);
        // Plan 681 (merged from Install_the_deprecated_parts_are_unlisted_and_unsearchable_but_still_resolve, same catalogue):
        // the 76 parts under zDeprecated (absent from the original's patch cache, plan 669) are not listed or found by search, yet resolve by name.
        var deprecated = cat.Parts.Where(p => cat.IsDeprecated(p.Name)).ToList();
        // 76 definitions sit under zDeprecated; 43 share a name with a current part (the current one wins, never a second row), 33 resolve only there.
        Assert.Equal(33, deprecated.Count);
        var listedNames = new HashSet<string>(cat.ListedParts.Select(p => p.Name));
        foreach (var d in deprecated)
        {
            Assert.True(cat.TryGet(d.Name, out var found) && ReferenceEquals(found, d), d.Name + " resolves");
            Assert.DoesNotContain(d.Name, listedNames);
            Assert.DoesNotContain(PartCatalogueQuery.Filter(cat.ListedParts, p => p.Name, d.Name), p => ReferenceEquals(p, d));
        }
        Assert.Equal(cat.Parts.Count - deprecated.Count, cat.ListedParts.Count + cat.Parts.Count(p => !cat.IsDeprecated(p.Name) && p.HiddenFromCatalogue));
    }

    [Fact]
    public void Parts_in_a_category_are_sorted_by_display_name_ignoring_case_then_by_part_name()
    {
        // Merged from Categories_with_parts_come_in_the_fixed_order_with_Other_last.
        var categoryParts = new[] { Part("x", "Control"), Part("y", null), Part("z", "Aero"), Part("w", "Pods"), Part("v", "Engine") };
        Assert.Equal(new[] { "Aero", "Engine", "Pods", "Control", "Other" }, PartCatalogueQuery.CategoriesWithParts(categoryParts));
        Assert.Equal(16, PartCatalogueQuery.FixedCategories.Count);

        var parts = new[]
        {
            Part("p3", "Engine", "bravo"), Part("p1", "Engine", "Alpha"), Part("p2", "Engine", "alpha"), Part("p4", "Aero", "Zulu"),
        };
        var groups = PartCatalogueQuery.GroupByCategory(parts, Display);
        Assert.Equal(new[] { "p1", "p2", "p3" }, groups["Engine"].Select(p => p.Name));
        Assert.Equal(new[] { "p4" }, groups["Aero"].Select(p => p.Name));
        // The order does not depend on the input's.
        var reversed = PartCatalogueQuery.GroupByCategory(parts.Reverse(), Display);
        Assert.Equal(groups["Engine"].Select(p => p.Name), reversed["Engine"].Select(p => p.Name));
    }

    [Fact]
    public void Search_needs_every_term_in_the_name_title_or_category_and_can_be_limited_to_a_category()
    {
        var parts = new[]
        {
            Part("liquidEngine", "Engine", "Reliant Engine"), Part("solidBooster", "Engine", "Flea Booster"),
            Part("fuelTank", "FuelTank", "FL-T400 Tank"), Part("mk1pod", "Pods", "Command Pod"),
        };
        Assert.Equal(new[] { "liquidEngine" }, PartCatalogueQuery.Filter(parts, Display, "reliant").Select(p => p.Name));
        Assert.Equal(new[] { "solidBooster" }, PartCatalogueQuery.Filter(parts, Display, "booster engine").Select(p => p.Name));
        Assert.Equal(new[] { "fuelTank" }, PartCatalogueQuery.Filter(parts, Display, "FUELTANK").Select(p => p.Name));
        Assert.Equal(4, PartCatalogueQuery.Filter(parts, Display, "  ").Count);
        Assert.Equal(2, PartCatalogueQuery.Filter(parts, Display, null, "Engine").Count);
        Assert.Empty(PartCatalogueQuery.Filter(parts, Display, "reliant", "Pods"));
        Assert.Empty(PartCatalogueQuery.Filter(parts, Display, "nothing like it"));
    }

    /// <summary>Plan 2074: an engine part with the given max thrust (kN) and vacuum Isp (s); a null leaves that value out of the part.</summary>
    private static PartDefinition Engine(string name, double? thrustKn, double? vacuumIsp)
    {
        var text = "PART\n{\n name = " + name + "\n category = Engine\n MODULE\n {\n  name = ModuleEngines\n";
        if (thrustKn is { } thrust)
            text += "  maxThrust = " + thrust.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n";
        if (vacuumIsp is { } isp)
            text += "  atmosphereCurve\n  {\n   key = 0 " + isp.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n   key = 1 80\n  }\n";
        return PartDefinition.Parse(text + " }\n}\n");
    }

    private static string[] Order(IEnumerable<PartDefinition> parts) => parts.Select(p => p.Name).ToArray();

    [Fact]
    public void Engine_sort_by_thrust_and_by_vacuum_Isp_run_both_ways_and_put_the_parts_with_no_value_last()
    {
        // Merged from Engine_sort_by_thrust_... and Engine_sort_by_vacuum_Isp_...: the same five parts, sorted by each key.
        var parts = new[]
        {
            Engine("a", 200, 300), Engine("b", 50, 350), Engine("c", 120, 250), Engine("d", null, 400), Part("s", "Structural"),
        };
        Assert.Equal(new[] { "b", "c", "a", "d", "s" }, Order(PartCatalogueQuery.SortBy(parts, Display, PartSortKey.Thrust, false)));
        Assert.Equal(new[] { "a", "c", "b", "d", "s" }, Order(PartCatalogueQuery.SortBy(parts, Display, PartSortKey.Thrust, true)));
        Assert.Equal(new[] { "c", "a", "b", "d", "s" }, Order(PartCatalogueQuery.SortBy(parts, Display, PartSortKey.Isp, false)));
        Assert.Equal(new[] { "d", "b", "a", "c", "s" }, Order(PartCatalogueQuery.SortBy(parts, Display, PartSortKey.Isp, true)));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_stock_engines_sort_by_thrust_and_by_vacuum_Isp_both_ways()
    {
        var root = KspCorpus.InstallRootRequired;
        var (cat, _) = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData"));
        var engines = cat.ListedParts.Where(p => PartCatalogueQuery.CategoryOf(p) == "Engine").ToList();
        foreach (var (key, value) in new (PartSortKey Key, Func<PartDefinition, double?> Value)[]
                 { (PartSortKey.Thrust, PartInfoLines.EngineMaxThrustKn), (PartSortKey.Isp, PartInfoLines.EngineVacuumIsp) })
        {
            var valued = engines.Count(p => value(p) is not null);
            Assert.True(valued >= 10, $"{key}: {valued} stock engines state the value");
            var up = PartCatalogueQuery.SortBy(engines, Display, key, false);
            var down = PartCatalogueQuery.SortBy(engines, Display, key, true);
            Assert.Equal(engines.Count, up.Count);
            Assert.Equal(up.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal), engines.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
            for (var i = 0; i < up.Count; i++)
            {
                if (i >= valued)
                {
                    Assert.Null(value(up[i]));
                    Assert.Null(value(down[i]));
                    continue;
                }
                if (i > 0)
                {
                    Assert.True(value(up[i - 1])!.Value <= value(up[i])!.Value + 1e-9, $"{key} ascending at {up[i].Name}");
                    Assert.True(value(down[i])!.Value <= value(down[i - 1])!.Value + 1e-9, $"{key} descending at {down[i].Name}");
                }
            }
            Assert.Equal(up.Take(valued).Select(p => p.Name).Reverse(), down.Take(valued).Select(p => p.Name));
        }
    }
}
