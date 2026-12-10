// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using Xunit;
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

/// <summary>Plans 1485 and 1494: the two physics tick rates (high and low) and the rule that low never exceeds high.</summary>
public class PhysicsSettingsTests
{
    [Theory]
    [InlineData(0.0, 30.0)]
    [InlineData(double.NaN, 30.0)]
    [InlineData(1000.0, 120.0)]
    [InlineData(1.0, 5.0)]
    [InlineData(60.0, 60.0)]
    public void High_rate_is_clamped_and_never_throws(double given, double expected)
    {
        var settings = new PhysicsSettings();
        settings.SetTickHighHz(given);
        Assert.Equal(expected, settings.TickHighHz, 1e-9);
        Assert.InRange(settings.TickLowHz, PhysicsSettings.MinTickHz, settings.TickHighHz);
    }

    [Theory]
    [InlineData(double.NaN, 10.0)]
    [InlineData(1.0, 5.0)]
    [InlineData(20.0, 20.0)]
    public void Low_rate_is_clamped_and_never_throws(double given, double expected)
    {
        var settings = new PhysicsSettings();
        settings.SetTickLowHz(given);
        Assert.Equal(expected, settings.TickLowHz, 1e-9);
        Assert.True(settings.TickLowHz <= settings.TickHighHz);
    }

    [Fact]
    public void Defaults_are_30_high_and_10_low_and_the_options_cover_the_range()
    {
        var settings = new PhysicsSettings();
        Assert.Equal(30.0, settings.TickHighHz, 1e-9);
        Assert.Equal(10.0, settings.TickLowHz, 1e-9);
        Assert.False(settings.IsFixed);
        Assert.Equal(new[] { 5.0, 10.0, 15.0, 20.0, 30.0, 50.0, 60.0, 100.0, 120.0 }, PhysicsSettings.TickHzOptions);
        foreach (var option in PhysicsSettings.TickHzOptions)
            Assert.InRange(option, PhysicsSettings.MinTickHz, PhysicsSettings.MaxTickHz);
        Assert.Equal(5.0, PhysicsSettings.MinTickHz, 1e-9);
        Assert.Equal(120.0, PhysicsSettings.MaxTickHz, 1e-9);
    }

    [Fact]
    public void Moving_one_rate_past_the_other_drags_the_other_with_it()
    {
        // Merged from Raising_low_past_high_moves_high_up_with_it and Lowering_high_below_low_moves_low_down_with_it.
        var settings = new PhysicsSettings();
        settings.SetTickLowHz(60.0);
        Assert.Equal(60.0, settings.TickLowHz, 1e-9);
        Assert.Equal(60.0, settings.TickHighHz, 1e-9);
        Assert.True(settings.IsFixed);
        settings.SetTickHighHz(5.0);
        Assert.Equal(5.0, settings.TickHighHz, 1e-9);
        Assert.Equal(5.0, settings.TickLowHz, 1e-9);
        // The other direction leaves the other value alone: raising high does not raise low.
        settings.SetTickHighHz(50.0);
        Assert.Equal(50.0, settings.TickHighHz, 1e-9);
        Assert.Equal(5.0, settings.TickLowHz, 1e-9);
    }

    [Theory]
    [InlineData(30.0, 10.0, 30.0, 10.0)]
    [InlineData(10.0, 30.0, 10.0, 10.0)]
    [InlineData(5.0, 120.0, 5.0, 5.0)]
    [InlineData(50.0, 50.0, 50.0, 50.0)]
    public void Of_never_gives_low_above_high(double high, double low, double expectedHigh, double expectedLow)
    {
        var settings = PhysicsSettings.Of(high, low);
        Assert.Equal(expectedHigh, settings.TickHighHz, 1e-9);
        Assert.Equal(expectedLow, settings.TickLowHz, 1e-9);
    }

    [Fact]
    public void Round_trip_carries_both_rates_and_other_categories()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-physics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var file = GameSettingsFile.Default.WithUi(new UiSettings { UiScale = 1.25 }).WithPhysics(PhysicsSettings.Of(100.0, 15.0));
            GameSettingsStore.Save(file, path);
            var back = GameSettingsStore.Load(path);
            Assert.Equal(100.0, back.Physics!.TickHighHz, 1e-9);
            Assert.Equal(15.0, back.Physics!.TickLowHz, 1e-9);
            Assert.Equal(1.25, back.Ui!.UiScale, 1e-9);
            // Another category's write carries the rates across.
            GameSettingsStore.Save(back.WithUi(new UiSettings { UiScale = 1.5 }), path);
            Assert.Equal(100.0, GameSettingsStore.Load(path).Physics!.TickHighHz, 1e-9);
            Assert.Equal(15.0, GameSettingsStore.Load(path).Physics!.TickLowHz, 1e-9);
            // The defaults are not written, so a file nobody changed keeps its shape, and reads back as the defaults.
            GameSettingsStore.Save(back.WithPhysics(new PhysicsSettings()), path);
            Assert.DoesNotContain("TickHighHz", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("TickLowHz", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
            var defaults = GameSettingsStore.Load(path).Physics!;
            Assert.Equal(30.0, defaults.TickHighHz, 1e-9);
            Assert.Equal(10.0, defaults.TickLowHz, 1e-9);
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        // Merged from The_landing_margins_round_trip_and_sanitise (plan 1551): the suicide-burn cue's margins round-trip, are not written at their defaults, and a bad value reads as the default or a clamp.
        var landingDir = Path.Combine(TestTemp.Root, "periapsis-landing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(landingDir);
        try
        {
            var landingPath = Path.Combine(landingDir, "settings.json");
            var landingFile = GameSettingsFile.Default.WithPhysics(PhysicsSettings.Of(100.0, 15.0)).WithLanding(LandingAidSettings.Of(25.0, 1.5));
            GameSettingsStore.Save(landingFile, landingPath);
            var landingBack = GameSettingsStore.Load(landingPath);
            Assert.Equal(25.0, landingBack.Landing!.StopMarginMetres, 1e-9);
            Assert.Equal(1.5, landingBack.Landing!.ReactionSeconds, 1e-9);
            Assert.Equal(100.0, landingBack.Physics!.TickHighHz, 1e-9);
            GameSettingsStore.Save(landingBack.WithUi(new UiSettings { UiScale = 1.5 }), landingPath);
            Assert.Equal(25.0, GameSettingsStore.Load(landingPath).Landing!.StopMarginMetres, 1e-9);
            GameSettingsStore.Save(landingBack.WithLanding(LandingAidSettings.Of(LandingAidSettings.DefaultStopMarginMetres, LandingAidSettings.DefaultReactionSeconds)), landingPath);
            Assert.DoesNotContain("StopMarginMetres", File.ReadAllText(landingPath), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(LandingAidSettings.DefaultStopMarginMetres, GameSettingsStore.Load(landingPath).Landing!.StopMarginMetres, 1e-9);
            File.WriteAllText(landingPath, "{\"Landing\":{\"StopMarginMetres\":-3,\"ReactionSeconds\":9000}}");
            var bad = GameSettingsStore.Load(landingPath).Landing!;
            Assert.Equal(LandingAidSettings.DefaultStopMarginMetres, bad.StopMarginMetres, 1e-9);
            Assert.Equal(LandingAidSettings.MaxReactionSeconds, bad.ReactionSeconds, 1e-9);
        }
        finally
        {
            Directory.Delete(landingDir, true);
        }
    }

    [Fact]
    public void A_bad_value_in_the_file_reads_as_the_default_or_a_clamp_and_low_stays_under_high()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-physics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\"Physics\":{\"TickHighHz\":-3,\"TickLowHz\":2}}");
            var bad = GameSettingsStore.Load(path).Physics!;
            Assert.Equal(30.0, bad.TickHighHz, 1e-9);
            Assert.Equal(5.0, bad.TickLowHz, 1e-9);
            File.WriteAllText(path, "{\"Physics\":{\"TickHighHz\":5000}}");
            Assert.Equal(120.0, GameSettingsStore.Load(path).Physics!.TickHighHz, 1e-9);
            // A hand-edited file with low above high is read with low lowered to high.
            File.WriteAllText(path, "{\"Physics\":{\"TickHighHz\":20,\"TickLowHz\":60}}");
            var crossed = GameSettingsStore.Load(path).Physics!;
            Assert.Equal(20.0, crossed.TickHighHz, 1e-9);
            Assert.Equal(20.0, crossed.TickLowHz, 1e-9);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
