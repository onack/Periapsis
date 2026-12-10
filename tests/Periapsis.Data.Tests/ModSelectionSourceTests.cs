// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1941: which mod set a run loads (-mods, the native list, the enabled set) and the refusal when the two lists name different mods.</summary>
public sealed class ModSelectionSourceTests
{
    private static ModSet Enabled() => new(new[] { "EnabledMod" });

    [Fact]
    public void The_native_list_is_the_set_when_mods_is_absent()
    {
        var choice = ModSelectionSource.Choose(null, "MechJeb2,KerbalEngineer", Enabled);
        Assert.Null(choice.Error);
        Assert.Equal(new[] { "KerbalEngineer", "MechJeb2" }, choice.Set.Folders);
        Assert.Equal("PERIAPSIS_MODHOST_NATIVE_MODS (no -mods)", choice.Source);
    }

    [Fact]
    public void Mods_alone_is_the_set()
    {
        var choice = ModSelectionSource.Choose("ModB,ModA", null, Enabled);
        Assert.Null(choice.Error);
        Assert.Equal(new[] { "ModA", "ModB" }, choice.Set.Folders);
        Assert.Equal("-mods", choice.Source);
    }

    [Fact]
    public void Equal_lists_in_both_places_are_accepted_whatever_the_order_or_case()
    {
        var choice = ModSelectionSource.Choose("ModA,ModB", "modb,MODA", Enabled);
        Assert.Null(choice.Error);
        Assert.Equal(new[] { "ModA", "ModB" }, choice.Set.Folders);
        Assert.StartsWith("-mods (the same list", choice.Source);
    }

    [Fact]
    public void Different_lists_are_refused_with_both_names_in_the_text()
    {
        var choice = ModSelectionSource.Choose("ModA", "ModA,ModB", Enabled);
        Assert.NotNull(choice.Error);
        Assert.Contains("ModB", choice.Error);
        Assert.Contains("PERIAPSIS_MODHOST_NATIVE_MODS", choice.Error);
    }

    [Fact]
    public void Neither_given_or_a_blank_native_list_uses_the_enabled_set()
    {
        var choice = ModSelectionSource.Choose(null, null, Enabled);
        Assert.Null(choice.Error);
        Assert.Equal(new[] { "EnabledMod" }, choice.Set.Folders);
        Assert.Equal("the enabled set in the settings", choice.Source);

        // A blank native list is the same as unset.
        choice = ModSelectionSource.Choose(null, "   ", Enabled);
        Assert.Equal("the enabled set in the settings", choice.Source);
        var withMods = ModSelectionSource.Choose("ModA", "", Enabled);
        Assert.Null(withMods.Error);
        Assert.Equal("-mods", withMods.Source);

        // The enabled set is not read at all when a list is given.
        var read = false;
        ModSelectionSource.Choose("ModA", null, () => { read = true; return ModSet.NoneOf; });
        ModSelectionSource.Choose(null, "ModA", () => { read = true; return ModSet.NoneOf; });
        Assert.False(read);
    }

    [Fact]
    public void An_empty_mods_argument_is_an_explicit_no_mods_set()
    {
        // -mods "" names no mod; with a native list that names one, the two disagree.
        var alone = ModSelectionSource.Choose("", null, Enabled);
        Assert.Null(alone.Error);
        Assert.Empty(alone.Set.Folders);
        Assert.NotNull(ModSelectionSource.Choose("", "ModA", Enabled).Error);
    }
}
