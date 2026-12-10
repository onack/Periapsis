// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Settings;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 2008: the player's mod order is saved in the settings file and read back at the next start.</summary>
public sealed class ModLoadOrderSettingsTests
{
    private static string TempSettings() =>
        Path.Combine(TestTemp.Root, "mod-order-" + Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void A_file_with_no_saved_order_reads_as_no_order_and_clearing_it_changes_nothing()
    {
        Assert.Null(ModLoadOrderSettings.Read(GameSettingsFile.Default));
        var file = ModLoadOrderSettings.Clear(GameSettingsFile.Default);
        Assert.Same(GameSettingsFile.Default, file);
    }

    [Fact]
    public void The_order_round_trips_through_the_settings_file()
    {
        var path = TempSettings();
        var file = ModLoadOrderSettings.Write(GameSettingsFile.Default, new[] { "ModB", "ModA" });

        GameSettingsStore.Save(file, path);
        var read = ModLoadOrderSettings.Read(GameSettingsStore.Load(path));

        Assert.Equal(new[] { "ModB", "ModA" }, read);
    }

    [Fact]
    public void An_empty_order_is_saved_and_is_not_the_same_as_no_order()
    {
        var path = TempSettings();
        GameSettingsStore.Save(ModLoadOrderSettings.Write(GameSettingsFile.Default, Array.Empty<string>()), path);

        var read = ModLoadOrderSettings.Read(GameSettingsStore.Load(path));

        Assert.NotNull(read);
        Assert.Empty(read!);
    }

    [Fact]
    public void Clearing_the_order_removes_the_key_and_keeps_the_other_values()
    {
        var path = TempSettings();
        var file = GameSettingsFile.Default.WithHead(Periapsis.Data.Settings.GodotGraphicsSettings.HeadName, HeadSettings.Empty.With("kept", "yes"));
        file = ModLoadOrderSettings.Write(file, new[] { "ModA" });

        GameSettingsStore.Save(ModLoadOrderSettings.Clear(file), path);
        var loaded = GameSettingsStore.Load(path);

        Assert.Null(ModLoadOrderSettings.Read(loaded));
        Assert.Equal("yes", loaded.HeadSection(GodotGraphicsSettings.HeadName)?.Get("kept"));
    }
}
