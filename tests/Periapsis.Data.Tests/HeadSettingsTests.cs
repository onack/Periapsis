// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Periapsis.Data.Settings;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 273: the shared settings file between two heads: head-specific sections, the shared UI scale, and keys one build does not know surviving a
/// save by another. Value mappings that are rules (shadow slider, byte formatting) round-trip here too.
/// </summary>
public sealed class HeadSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(TestTemp.Root, "PeriapsisTests", "HeadSettings_" + Guid.NewGuid());

    private string PathFor(string name) => Path.Combine(_dir, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void GodotSection_RoundTrips_AndLeavesTheOtherCategoriesAlone()
    {
        var path = PathFor("settings.json");
        var unityFile = GameSettingsFile.Default
            .WithGraphics(GraphicsSettings.CreateDefault().WithResolution(1920, 1080))
            .WithControls(ControlsSettings.Empty.WithBinding("flight.stage", "Enter"));
        GameSettingsStore.Save(unityFile, path);

        // The Godot head loads, changes only its own section, saves.
        var godot = GodotGraphicsSettings.FromHead(GameSettingsStore.Load(path).HeadSection(GodotGraphicsSettings.HeadName));
        Assert.Equal(GodotGraphicsSettings.WindowModeWindowed, godot.WindowMode);
        var changed = new GodotGraphicsSettings { WindowMode = GodotGraphicsSettings.WindowModeBorderless, VSync = false, Msaa = 4, ShadowQuality = GraphicsSettings.ShadowQualityHigh, ResolutionWidth = 1600, ResolutionHeight = 900 };
        GameSettingsStore.Save(GameSettingsStore.Load(path).WithHead(GodotGraphicsSettings.HeadName, changed.ToHead(null)), path);

        var reloaded = GameSettingsStore.Load(path);
        Assert.Equal(1920, reloaded.Graphics!.ResolutionWidth);
        Assert.Equal("Enter", reloaded.Controls!.Bindings["flight.stage"]);
        var back = GodotGraphicsSettings.FromHead(reloaded.HeadSection(GodotGraphicsSettings.HeadName));
        Assert.Equal(GodotGraphicsSettings.WindowModeBorderless, back.WindowMode);
        Assert.False(back.VSync);
        Assert.Equal(4, back.Msaa);
        Assert.Equal(GraphicsSettings.ShadowQualityHigh, back.ShadowQuality);
        Assert.Equal(1600, back.ResolutionWidth);
        Assert.Equal(900, back.ResolutionHeight);

        // And the Unity head saving its own category afterwards keeps the Godot section.
        GameSettingsStore.Save(reloaded.WithGraphics(GraphicsSettings.CreateDefault().WithResolution(1280, 720)), path);
        var final = GameSettingsStore.Load(path);
        Assert.Equal(1280, final.Graphics!.ResolutionWidth);
        Assert.Equal(4, GodotGraphicsSettings.FromHead(final.HeadSection(GodotGraphicsSettings.HeadName)).Msaa);
    }

    [Fact]
    public void AnotherHeadsSection_AndUnknownTopLevelKeys_SurviveASave()
    {
        var path = PathFor("settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, @"{
  ""SchemaVersion"": 1,
  ""Controls"": { ""Bindings"": { ""flight.stage"": ""Enter"" } },
  ""Heads"": { ""other"": { ""colour"": ""teal"" } },
  ""FromTheFuture"": { ""nested"": [1, 2, 3] }
}");

        var loaded = GameSettingsStore.Load(path);
        GameSettingsStore.Save(loaded.WithHead(GodotGraphicsSettings.HeadName, new GodotGraphicsSettings { Msaa = 2 }.ToHead(null)), path);

        var json = JObject.Parse(File.ReadAllText(path));
        Assert.Equal("teal", (string?)json["Heads"]!["other"]!["colour"]);
        Assert.Equal("2", (string?)json["Heads"]!["godot"]!["msaa"]);
        Assert.Equal(3, ((JArray)json["FromTheFuture"]!["nested"]!).Count);
        Assert.Equal("Enter", (string?)json["Controls"]!["Bindings"]!["flight.stage"]);
    }

    [Fact]
    public void ControlsWrittenByOneHead_AreReadByTheOther()
    {
        var path = PathFor("settings.json");
        var rebind = ControlsRules.Rebind(GameSettingsStore.Load(path).Controls, "flight.throttle_up", "Y");
        GameSettingsStore.Save(GameSettingsStore.Load(path).WithControls(rebind.Controls), path);

        var other = GameSettingsStore.Load(path);

        Assert.Equal("Y", ControlsRules.EffectiveKeyName(other.Controls, "flight.throttle_up"));
        Assert.Equal("LeftCtrl", ControlsRules.EffectiveKeyName(other.Controls, "flight.throttle_down"));
    }

    [Fact]
    public void UiScale_IsSharedClampedAndOmittedAtTheDefault()
    {
        var path = PathFor("settings.json");
        GameSettingsStore.Save(GameSettingsFile.Default.WithUi(new UiSettings { OpenFlightToolId = "resources", UiScale = 1.25 }), path);

        var loaded = GameSettingsStore.Load(path);
        Assert.Equal(1.25, loaded.Ui!.UiScale, 6);
        Assert.Equal("resources", loaded.Ui.OpenFlightToolId);

        Assert.Equal(UiSettings.MaxUiScale, UiSettings.ClampUiScale(9));
        Assert.Equal(UiSettings.MinUiScale, UiSettings.ClampUiScale(0.1));
        Assert.Equal(UiSettings.DefaultUiScale, UiSettings.ClampUiScale(double.NaN));

        GameSettingsStore.Save(GameSettingsFile.Default.WithUi(new UiSettings { OpenFlightToolId = "resources" }), path);
        Assert.DoesNotContain("UiScale", File.ReadAllText(path));
        Assert.Equal(UiSettings.DefaultUiScale, GameSettingsStore.Load(path).Ui!.UiScale, 6);
    }

    [Fact]
    public void GodotGraphicsSettings_ClampsWhatAHandEditedFileSays()
    {
        var head = HeadSettings.Empty
            .With("windowMode", "7").With("vsync", "maybe").With("msaa", "6").With("shadows", "true").With("addedByANewerBuild", "x");

        var settings = GodotGraphicsSettings.FromHead(head);

        Assert.Equal(GodotGraphicsSettings.WindowModeWindowed, settings.WindowMode);
        Assert.True(settings.VSync);
        Assert.Equal(4, settings.Msaa);
        Assert.True(settings.Shadows);
        // Writing back keeps the key it does not know.
        Assert.Equal("x", settings.ToHead(head).Get("addedByANewerBuild"));
        Assert.Equal(0, GodotGraphicsSettings.ClampMsaa(1));
        Assert.Equal(8, GodotGraphicsSettings.ClampMsaa(100));
    }

    [Fact]
    public void ShadowSlider_RoundTripsHitsItsEnds_AndEveryDistanceSnapsToMultiplesOf500()
    {
        Assert.Equal(GraphicsSettings.MinShadowDistanceMetres, GraphicsSettings.SliderToShadowDistance(0));
        Assert.Equal(GraphicsSettings.MaxShadowDistanceMetres, GraphicsSettings.SliderToShadowDistance(1));
        Assert.Equal(GraphicsSettings.MaxShadowDistanceMetres, GraphicsSettings.SliderToShadowDistance(7));
        // Halfway along the track is a quarter of the range (the track is square-root spaced): 500 + 49500 / 4 = 12875, snapped to 500 m.
        Assert.Equal(13000.0, GraphicsSettings.SliderToShadowDistance(0.5));
        foreach (var metres in new[] { 500.0, 1000.0, 2500.0, 5000.0, 20000.0, 50000.0 })
        {
            var back = GraphicsSettings.SliderToShadowDistance(GraphicsSettings.ShadowDistanceToSlider(metres));
            Assert.InRange(Math.Abs(back - metres), 0, 1e-6);
        }

        foreach (var raw in new[] { 1.0, 249.0, 251.0, 740.0, 3000.0, 3249.0, 12875.0, 49999.0, 99999.0 })
        {
            var snapped = GraphicsSettings.ClampShadowDistance(raw);
            Assert.InRange(Math.Abs(snapped / 500.0 - Math.Round(snapped / 500.0)), 0, 1e-9);
            Assert.InRange(snapped, 500.0, 50000.0);
            Assert.InRange(Math.Abs(new GraphicsSettings { ShadowDistanceMetres = raw }.ShadowDistanceMetres - snapped), 0, 1e-9);
        }
        Assert.InRange(Math.Abs(GraphicsSettings.ClampShadowDistance(3300.0) - 3500.0), 0, 1e-9);
        Assert.InRange(Math.Abs(GraphicsSettings.ClampShadowDistance(3000.0) - GraphicsSettings.DefaultShadowDistanceMetres), 0, 1e-9);
        for (var s = 0.0; s <= 1.0; s += 0.013)
        {
            var metres = GraphicsSettings.SliderToShadowDistance(s);
            Assert.InRange(Math.Abs(metres / 500.0 - Math.Round(metres / 500.0)), 0, 1e-9);
        }
    }

    [Fact]
    public void FormatBytes_UsesTheUnitsTheCacheScreenShows()
    {
        Assert.Equal("512 B", SettingsFormat.FormatBytes(512));
        Assert.Equal("2 KB", SettingsFormat.FormatBytes(2048));
        Assert.Equal("1.5 MB", SettingsFormat.FormatBytes(1572864));
        Assert.Equal("1.08 GB", SettingsFormat.FormatBytes((long)(1.08 * 1024 * 1024 * 1024)));
        Assert.Equal("600 m", SettingsFormat.FormatShadowDistance(600));
        Assert.Equal("125 %", SettingsFormat.FormatUiScale(1.25));
    }
}
