// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

/// <summary>Plan 373: the "Maximum active lights" setting, its default per preset, and how it sits in the Godot head's settings section.</summary>
public class MaxLights373Tests
{
    [Theory]
    [InlineData(GraphicsQualityRules.Low, 8)]
    [InlineData(GraphicsQualityRules.Medium, 16)]
    [InlineData(GraphicsQualityRules.High, 32)]
    public void Each_preset_has_its_number_of_real_lights(int preset, int expected) =>
        Assert.Equal(expected, GraphicsQualityRules.Profile(preset).MaxLights);

    [Theory]
    [InlineData(GraphicsQualityRules.Low, 8)]
    [InlineData(GraphicsQualityRules.Medium, 16)]
    [InlineData(GraphicsQualityRules.High, 32)]
    public void Choosing_a_preset_writes_its_number_and_the_player_can_change_it_after(int preset, int expected)
    {
        var chosen = GodotGraphicsSettings.CreateDefault().WithQuality(preset);
        Assert.Equal(expected, chosen.MaxActiveLights);
        var changed = chosen.WithMaxActiveLights(64);
        Assert.Equal(64, changed.MaxActiveLights);
        Assert.Equal(preset, changed.Quality);
    }

    [Fact]
    public void The_number_round_trips_through_the_file()
    {
        var settings = GodotGraphicsSettings.CreateDefault().WithQuality(GraphicsQualityRules.Low).WithMaxActiveLights(4);
        var again = GodotGraphicsSettings.FromHead(settings.ToHead(null));
        Assert.Equal(4, again.MaxActiveLights);
        Assert.Equal(GraphicsQualityRules.Low, again.Quality);
    }

    [Fact]
    public void A_file_written_before_the_setting_takes_the_stored_presets_number()
    {
        // The section as plan 345 wrote it: a preset, no light count.
        var old = HeadSettings.Empty.With("quality", GraphicsQualityRules.Medium.ToString());
        Assert.Equal(16, GodotGraphicsSettings.FromHead(old).MaxActiveLights);
        // A game that never chose a preset keeps the full count.
        Assert.Equal(32, GodotGraphicsSettings.FromHead(HeadSettings.Empty).MaxActiveLights);
        Assert.Equal(32, GodotGraphicsSettings.CreateDefault().MaxActiveLights);
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(8, 8)]
    [InlineData(20, 16)]
    [InlineData(500, 64)]
    public void A_hand_edited_number_is_the_nearest_option_not_above(int stored, int expected) =>
        Assert.Equal(expected, GodotGraphicsSettings.ClampMaxLights(stored));
}
