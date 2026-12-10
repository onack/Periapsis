// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Mods;
using Periapsis.Data.Settings;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2029: a bundled mod is on unless the player switched it off on the Mods page. The switch is saved as a list of the switched-off ids; the rule that turns a
/// list of mods into the enabled ones, the saved text and the head-assembly rule are pure, so they are tested here without an install.
/// </summary>
public sealed class BundledModsTests
{
    /// <summary>A stand-in mod: a bundled one or an install-only one, with its id.</summary>
    private sealed class FakeMod : IPeriapsisMod
    {
        public FakeMod(string id, bool bundled)
        {
            Id = id;
            Bundled = bundled;
        }

        public string Name => Id;

        public string Id { get; }

        public bool Bundled { get; }
    }

    [Fact]
    public void A_bundled_mod_is_on_unless_its_id_is_switched_off()
    {
        var mods = new IPeriapsisMod[] { new FakeMod("AlarmClock", bundled: true), new FakeMod("Readouts", bundled: true), new FakeMod("DMagic", bundled: false) };

        var enabled = ModPlugins.EnabledOf(mods, new HashSet<string>(new[] { "readouts" }, StringComparer.OrdinalIgnoreCase));

        Assert.Equal(new[] { "AlarmClock", "DMagic" }, enabled.Select(m => m.Id).ToArray());
    }

    /// <summary>Plan 2030: the scan map is a bundled mod, on by default, under the id its saved switch names; switched off, it is not enabled.</summary>
    [Fact]
    public void The_scan_map_is_a_bundled_mod_that_a_switched_off_list_removes()
    {
        var scanMap = new Periapsis.Mod.ScanMap.ScanMapMod();
        Assert.True(scanMap.Bundled);
        Assert.Equal("ScanMap", scanMap.Id);
        var mods = new IPeriapsisMod[] { scanMap, new FakeMod("Readouts", bundled: true) };

        Assert.Equal(new[] { "ScanMap", "Readouts" }, ModPlugins.EnabledOf(mods, new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Select(m => m.Id).ToArray());
        Assert.Equal(new[] { "Readouts" }, ModPlugins.EnabledOf(mods, new HashSet<string>(new[] { "scanmap" }, StringComparer.OrdinalIgnoreCase)).Select(m => m.Id).ToArray());
    }

    [Fact]
    public void An_install_only_mod_is_not_switched_by_the_bundled_list()
    {
        // A mod that is not bundled stays enabled whatever the bundled list says: its switch is its install folder (the Mods page's folder rows).
        var mods = new IPeriapsisMod[] { new FakeMod("DMagic", bundled: false) };

        var enabled = ModPlugins.EnabledOf(mods, new HashSet<string>(new[] { "DMagic" }, StringComparer.OrdinalIgnoreCase));

        Assert.Single(enabled);
    }

    [Fact]
    public void No_saved_list_means_every_bundled_mod_is_on()
    {
        var read = BundledModsSettings.Read(GameSettingsFile.Default);

        Assert.Empty(read);
    }

    [Fact]
    public void The_switched_off_list_round_trips_through_the_settings_file()
    {
        var file = BundledModsSettings.Write(GameSettingsFile.Default, new[] { "Readouts", "AlarmClock" });

        var read = BundledModsSettings.Read(file);

        Assert.Equal(new[] { "AlarmClock", "Readouts" }, read.OrderBy(id => id, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void An_empty_list_is_saved_and_reads_back_empty()
    {
        // Every bundled mod switched back on is saved as an empty list: the key stays, and nothing is switched off.
        var file = BundledModsSettings.Write(GameSettingsFile.Default, Array.Empty<string>());

        Assert.Empty(BundledModsSettings.Read(file));
    }

    [Theory]
    [InlineData(" Readouts , AlarmClock,,readouts ", 2)]
    [InlineData(null, 0)]
    public void The_saved_text_drops_blanks_and_repeats_without_case(string? text, int count)
    {
        // A hand-edited file may hold spaces or a repeated id; the set is what the ids say, compared without case.
        Assert.Equal(count, BundledModsSettings.Parse(text).Count);
    }

    [Fact]
    public void The_saved_text_is_the_same_for_the_same_set_in_any_order()
    {
        Assert.Equal(
            BundledModsSettings.Format(new[] { "Readouts", "AlarmClock" }),
            BundledModsSettings.Format(new[] { "AlarmClock", "Readouts" }));
    }

    [Fact]
    public void A_head_assembly_follows_its_mod_and_other_assemblies_are_on()
    {
        // The head of a mod that is not found is on (the mod has no Sim project to switch); an assembly that is not a head is on.
        Assert.True(ModPlugins.IsEnabledHeadAssembly("Periapsis.Mod.NoSuchMod.Head"));
        Assert.True(ModPlugins.IsEnabledHeadAssembly("Periapsis.Data"));
    }

    [Fact]
    public void Plan2048_a_switch_differing_from_the_loaded_one_is_a_difference_and_the_same_is_not()
    {
        var ids = new[] { "AlarmClock", "ScanMap" };
        var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ScanMap" };
        Assert.False(BundledModsSettings.Differs(ids, loaded, new HashSet<string>(loaded, StringComparer.OrdinalIgnoreCase)));
        Assert.True(BundledModsSettings.Differs(ids, loaded, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
        Assert.True(BundledModsSettings.Differs(ids, null, new HashSet<string>(new[] { "alarmclock" }, StringComparer.OrdinalIgnoreCase)));
        Assert.False(BundledModsSettings.Differs(ids, null, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
        // A switched-off id that is not in the list shown is not compared.
        Assert.False(BundledModsSettings.Differs(Array.Empty<string>(), loaded, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
    }
}
