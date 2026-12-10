// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 2008: the resolver that arranges the external mods (saved order, new folders, default rules, dependencies).</summary>
public sealed class ModLoadOrderTests
{
    private const string Ferram = "FerramAerospaceResearch";

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoDependencies =
        new Dictionary<string, IReadOnlyList<string>>();

    private static ModLoadOrderDefaults LastFerram() => ModLoadOrderDefaults.Parse("last " + Ferram);

    private static IReadOnlyList<string> Resolve(string[] installed, string[]? saved, ModLoadOrderDefaults? defaults = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? deps = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? asms = null) =>
        ModLoadOrder.Resolve(installed, saved, defaults ?? ModLoadOrderDefaults.None, deps ?? NoDependencies, asms);

    [Fact]
    public void A_saved_order_is_kept()
    {
        Assert.Equal(new[] { "B", "A", "C" }, Resolve(new[] { "A", "B", "C" }, new[] { "B", "A", "C" }));
    }

    [Fact]
    public void A_saved_folder_that_is_no_longer_installed_is_dropped()
    {
        Assert.Equal(new[] { "B", "A" }, Resolve(new[] { "A", "B" }, new[] { "X", "B" }));
    }

    [Fact]
    public void A_new_folder_is_placed_after_the_last_listed_folder_that_sorts_before_it()
    {
        // B is new: A is the last listed folder whose name sorts before B, so B goes right after it.
        Assert.Equal(new[] { "C", "A", "B" }, Resolve(new[] { "A", "B", "C" }, new[] { "C", "A" }));
    }

    [Fact]
    public void With_no_saved_order_the_folders_are_in_name_order()
    {
        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, Resolve(new[] { "Gamma", "Alpha", "Beta" }, null));
    }

    [Fact]
    public void FAR_is_placed_last_unless_the_player_placed_it_or_the_order_is_saved_before_it_appeared()
    {
        // Never placed: last by default.
        Assert.Equal(new[] { "Alpha", "Beta", "Zulu", Ferram },
            Resolve(new[] { Ferram, "Zulu", "Alpha", "Beta" }, null, LastFerram()));
        // Moved by the player: it stays where it was moved.
        Assert.Equal(new[] { Ferram, "Alpha", "Beta" },
            Resolve(new[] { "Alpha", "Beta", Ferram }, new[] { Ferram, "Alpha", "Beta" }, LastFerram()));
        // Newly installed, after the player placed the others: last.
        Assert.Equal(new[] { "Beta", "Alpha", Ferram },
            Resolve(new[] { "Alpha", "Beta", Ferram }, new[] { "Beta", "Alpha" }, LastFerram()));
    }

    [Fact]
    public void A_dependent_loads_after_its_library_and_a_dependency_already_before_it_moves_nothing()
    {
        var deps = new Dictionary<string, IReadOnlyList<string>> { ["Dep"] = new[] { "Lib" } };
        Assert.Equal(new[] { "Lib", "Dep", "Other" },
            Resolve(new[] { "Dep", "Other", "Lib" }, new[] { "Dep", "Other", "Lib" }, null, deps));
        Assert.Equal(new[] { "Lib", "Other", "Dep" },
            Resolve(new[] { "Lib", "Other", "Dep" }, new[] { "Lib", "Other", "Dep" }, null, deps));
    }

    [Fact]
    public void A_rule_matches_a_renamed_folder_by_the_assembly_name_it_holds()
    {
        var asms = new Dictionary<string, IReadOnlyList<string>> { ["Renamed"] = new[] { Ferram } };
        Assert.Equal(new[] { "Alpha", "Zulu", "Renamed" },
            Resolve(new[] { "Zulu", "Renamed", "Alpha" }, null, LastFerram(), NoDependencies, asms));
    }

    [Fact]
    public void Stock_folders_never_appear_in_the_order()
    {
        Assert.Equal(new[] { "A" }, Resolve(new[] { "Squad", "A", "SquadExpansion" }, new[] { "Squad", "A" }));
    }

    [Fact]
    public void Names_compare_ignoring_case_and_the_installed_spelling_is_returned()
    {
        Assert.Equal(new[] { "Beta", "Alpha" }, Resolve(new[] { "Alpha", "Beta" }, new[] { "BETA", "alpha" }));
    }

    [Fact]
    public void The_held_rows_name_the_dependency_and_the_rule()
    {
        var deps = new Dictionary<string, IReadOnlyList<string>> { ["Dep"] = new[] { "Lib" } };
        var result = ModLoadOrder.Resolution(new[] { "Dep", "Other", "Lib", Ferram }, new[] { "Dep", "Other", "Lib", Ferram },
            LastFerram(), deps);

        Assert.Equal(new[] { "Lib", "Dep", "Other", Ferram }, result.Order);
        Assert.Contains(("Dep", ModLoadOrder.ReasonNeeds + "Lib"), result.Held);
        Assert.DoesNotContain(result.Held, h => h.Folder == "Lib");
    }

    [Fact]
    public void A_folder_the_rule_placed_is_held_by_the_rule_and_a_placed_FAR_is_not_held()
    {
        var result = ModLoadOrder.Resolution(new[] { "Alpha", Ferram }, null, LastFerram(), NoDependencies);
        Assert.Contains((Ferram, ModLoadOrder.ReasonLast), result.Held);

        var placed = ModLoadOrder.Resolution(new[] { "Alpha", Ferram }, new[] { Ferram, "Alpha" }, LastFerram(), NoDependencies);
        Assert.Empty(placed.Held);
    }

    [Fact]
    public void A_cycle_of_dependencies_terminates_with_every_folder_once()
    {
        var deps = new Dictionary<string, IReadOnlyList<string>> { ["A"] = new[] { "B" }, ["B"] = new[] { "A" } };
        var order = Resolve(new[] { "A", "B" }, new[] { "A", "B" }, null, deps);
        Assert.Equal(2, order.Count);
        Assert.Equal(new[] { "A", "B" }, order.OrderBy(f => f).ToList());
    }

    [Fact]
    public void The_defaults_file_parses_first_and_last_rules_and_skips_comments_and_junk()
    {
        var rules = ModLoadOrderDefaults.Parse("# a comment\n\nlast Alpha\nFIRST  Beta\nnonsense\nlast\n  # indented comment\n");

        Assert.Equal(new[] { new ModLoadOrderRule(true, "Alpha"), new ModLoadOrderRule(false, "Beta") }, rules.Rules);
    }

    [Fact]
    public void The_embedded_defaults_file_places_FAR_last()
    {
        Assert.Contains(new ModLoadOrderRule(true, Ferram), ModLoadOrderDefaults.Default.Rules);
    }

    // Plan 2009: the index move the arrows and the drag share. Gaps are numbered as the list stands: 0 above the first row, Count below the last.

    [Fact]
    public void A_row_dropped_in_a_gap_moves_there_the_ends_first_the_gap_above_it_and_the_arrows()
    {
        // A gap below the last row goes to the end; the first gap goes to the top; a gap further down lands just above the gap.
        Assert.Equal(new[] { "B", "C", "D", "A" }, ModLoadOrder.MoveToSlot(new[] { "A", "B", "C", "D" }, 0, 4));
        Assert.Equal(new[] { "D", "A", "B", "C" }, ModLoadOrder.MoveToSlot(new[] { "A", "B", "C", "D" }, 3, 0));
        // The gap after C (slot 3) puts B between C and D.
        Assert.Equal(new[] { "A", "C", "B", "D" }, ModLoadOrder.MoveToSlot(new[] { "A", "B", "C", "D" }, 1, 3));
        // The arrows: up is the gap above the previous row (from - 1), down the gap below the next row (from + 2).
        var order = new[] { "A", "B", "C", "D" };
        Assert.Equal(new[] { "A", "C", "B", "D" }, ModLoadOrder.MoveToSlot(order, 2, 1));
        Assert.Equal(new[] { "A", "C", "B", "D" }, ModLoadOrder.MoveToSlot(order, 1, 3));
    }

    [Fact]
    public void Gaps_either_side_of_a_row_and_gaps_outside_the_list_leave_the_order_as_it_was()
    {
        var order = new[] { "A", "B", "C" };
        Assert.Equal(order, ModLoadOrder.MoveToSlot(order, 1, 1));
        Assert.Equal(order, ModLoadOrder.MoveToSlot(order, 1, 2));
        Assert.False(ModLoadOrder.ChangesOrder(3, 1, 1));
        Assert.False(ModLoadOrder.ChangesOrder(3, 1, 2));

        var two = new[] { "A", "B" };
        Assert.Equal(two, ModLoadOrder.MoveToSlot(two, -1, 0));
        Assert.Equal(two, ModLoadOrder.MoveToSlot(two, 2, 0));
        Assert.Equal(two, ModLoadOrder.MoveToSlot(two, 0, -1));
        Assert.Equal(two, ModLoadOrder.MoveToSlot(two, 0, 3));
        Assert.False(ModLoadOrder.ChangesOrder(2, 0, 3));
    }
}
