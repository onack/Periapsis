// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Linq;
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 412: the parts grid's size chips and filter, on parts written inline and on the install's own parts.</summary>
public class PartSizeRulesTests
{
    private static PartDefinition Part(string name, string? profiles) =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n{(profiles is null ? "" : $" bulkheadProfiles = {profiles}\n")}}}\n");

    [Fact]
    public void Chips_come_known_first_in_size_order_then_other_ids_and_count_the_parts()
    {
        // Merged from A_part_lists_its_profiles_trimmed_without_repeats: profiles are trimmed and de-duplicated.
        Assert.Equal(new[] { "size1", "srf" }, PartSizeRules.ProfilesOf(Part("a", "size1,  srf ,size1")));
        Assert.Empty(PartSizeRules.ProfilesOf(Part("b", null)));

        var parts = new[] { Part("a", "srf, size1"), Part("b", "size2"), Part("c", "size1"), Part("d", "zeta"), Part("e", "alpha, size0"), Part("f", null) };
        var chips = PartSizeRules.ChipsFor(parts);
        Assert.Equal(new[] { "size0", "size1", "size2", "srf", "alpha", "zeta" }, chips.Select(c => c.Id));
        Assert.Equal(new[] { "0.625 m", "1.25 m", "2.5 m", "Radial", "alpha", "zeta" }, chips.Select(c => c.Label));
        Assert.Equal(2, chips.Single(c => c.Id == "size1").Count);

        // Merged from Several_chips_show_the_parts_with_any_of_them_and_none_is_no_filter.
        var filterParts = new[] { Part("a", "size1, srf"), Part("b", "size2"), Part("c", "size3"), Part("d", null) };
        Assert.Equal(4, PartSizeRules.Filter(filterParts, Array.Empty<string>()).Count);
        Assert.Equal(new[] { "a" }, PartSizeRules.Filter(filterParts, new[] { "srf" }).Select(p => p.Name));
        Assert.Equal(new[] { "a", "b" }, PartSizeRules.Filter(filterParts, new[] { "size1", "size2" }).Select(p => p.Name));
        Assert.Empty(PartSizeRules.Filter(filterParts, new[] { "mk3" }));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_profile_in_the_install_gets_a_chip_and_the_stock_sizes_are_all_there()
    {
        if (KspCorpus.InstallRoot is not { } root)
            return;
        var catalogue = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData")).Catalogue;
        var chips = PartSizeRules.ChipsFor(catalogue.ListedParts);
        var withProfiles = catalogue.ListedParts.Count(p => PartSizeRules.ProfilesOf(p).Count > 0);
        Console.WriteLine($"[plan 412] {withProfiles} of {catalogue.ListedParts.Count} listed parts state bulkheadProfiles; chips: " + string.Join(", ", chips.Select(c => $"{c.Id}={c.Count}")));
        foreach (var id in new[] { "size0", "size1", "size1p5", "size2", "size3", "size4", "mk2", "mk3", "srf" })
            Assert.Contains(chips, c => c.Id == id);
        foreach (var part in catalogue.ListedParts)
            foreach (var id in PartSizeRules.ProfilesOf(part))
                Assert.Contains(chips, c => c.Id == id);
    }
}
