// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

/// <summary>Plan 345: the graphics quality presets and how they sit in the Godot head's settings section.</summary>
public class GraphicsQualityRulesTests
{
    [Fact]
    public void Presets_GetCheaperFromHighToLow()
    {
        var low = GraphicsQualityRules.Profile(GraphicsQualityRules.Low);
        var medium = GraphicsQualityRules.Profile(GraphicsQualityRules.Medium);
        var high = GraphicsQualityRules.Profile(GraphicsQualityRules.High);
        Assert.True(low.RenderScale < medium.RenderScale && medium.RenderScale < high.RenderScale);
        Assert.True(low.LodBias > medium.LodBias && medium.LodBias > high.LodBias);
        Assert.True(low.DetailQuality < medium.DetailQuality && medium.DetailQuality < high.DetailQuality);
        Assert.True(low.ShadowQuality <= medium.ShadowQuality && medium.ShadowQuality <= high.ShadowQuality);
        Assert.InRange(high.RenderScale, 0.999, 1.001);
        Assert.InRange(high.LodBias, 1.499, 1.501);
    }

    [Theory]
    [InlineData(-5, GraphicsQualityRules.Low)]
    [InlineData(1, GraphicsQualityRules.Medium)]
    [InlineData(9, GraphicsQualityRules.High)]
    public void Profile_ClampsTheLevel(int level, int expected) => Assert.Equal(expected, GraphicsQualityRules.Profile(level).Level);

    [Fact]
    public void DefaultFor_IsMediumOnAnIntegratedGpuAndWhenUnknown_HighOnADiscreteOne()
    {
        Assert.Equal(GraphicsQualityRules.Medium, GraphicsQualityRules.DefaultFor(true));
        Assert.Equal(GraphicsQualityRules.Medium, GraphicsQualityRules.DefaultFor(null));
        Assert.Equal(GraphicsQualityRules.High, GraphicsQualityRules.DefaultFor(false));
    }

    [Fact]
    public void ShaderLevels_ForAnUnchosenPreset_KeepTheFullDetail()
    {
        var levels = GraphicsQualityRules.ShaderLevels(-1);
        Assert.Equal(GraphicsQualityRules.High, levels.Level);
        Assert.InRange(levels.LodBias, 1.499, 1.501);
    }

    [Fact]
    public void WithQuality_WritesThePresetsOptionsAndRoundTripsThroughTheFile()
    {
        var chosen = GodotGraphicsSettings.CreateDefault().WithQuality(GraphicsQualityRules.Medium);
        var profile = GraphicsQualityRules.Profile(GraphicsQualityRules.Medium);
        Assert.Equal(GraphicsQualityRules.Medium, chosen.Quality);
        Assert.Equal(profile.ShadowQuality, chosen.ShadowQuality);
        Assert.InRange(chosen.RenderScale, profile.RenderScale - 1e-9, profile.RenderScale + 1e-9);

        var again = GodotGraphicsSettings.FromHead(chosen.ToHead(null));
        Assert.Equal(chosen.Quality, again.Quality);
        Assert.InRange(again.RenderScale, chosen.RenderScale - 1e-9, chosen.RenderScale + 1e-9);
    }

    [Fact]
    public void ADefaultFile_HasNoChosenPresetAndFullRenderScale()
    {
        var defaults = GodotGraphicsSettings.FromHead(null);
        Assert.Equal(-1, defaults.Quality);
        Assert.InRange(defaults.RenderScale, 0.999, 1.001);
    }

    [Fact]
    public void Upscaler_DefaultsToFsr1_RoundTripsAndIsClamped()
    {
        Assert.Equal(GodotGraphicsSettings.UpscalerFsr1, GodotGraphicsSettings.FromHead(null).Upscaler);
        var chosen = GodotGraphicsSettings.CreateDefault().WithUpscaler(GodotGraphicsSettings.UpscalerFsr2);
        Assert.Equal(GodotGraphicsSettings.UpscalerFsr2, GodotGraphicsSettings.FromHead(chosen.ToHead(null)).Upscaler);
        Assert.Equal(GodotGraphicsSettings.UpscalerFsr1, new GodotGraphicsSettings { Upscaler = 9 }.Upscaler);
        Assert.Equal(GodotGraphicsSettings.UpscalerFsr2, chosen.WithQuality(1).Upscaler);
    }

    [Theory]
    [InlineData(0.1, 0.5)]
    [InlineData(3.0, 1.0)]
    public void RenderScale_IsClamped(double given, double expected) =>
        Assert.InRange(new GodotGraphicsSettings { RenderScale = given }.RenderScale, expected - 1e-9, expected + 1e-9);
}
