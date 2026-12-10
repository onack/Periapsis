// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Hand-value cases for the shared overheat indicator rules (plan 268; the thresholds are those of plan 070 section G).</summary>
public class HeatWarningTests
{
    [Theory]
    [InlineData(0.0, HeatWarningLevel.Hidden)]
    [InlineData(0.69, HeatWarningLevel.Hidden)]
    [InlineData(0.7, HeatWarningLevel.Warning)]
    [InlineData(0.8, HeatWarningLevel.Danger)]
    [InlineData(1.3, HeatWarningLevel.Danger)]
    public void Level_by_ratio(double ratio, HeatWarningLevel expected)
    {
        Assert.Equal(expected, HeatWarning.Level(ratio));
    }

    [Fact]
    public void Text_by_hand_and_names_the_skin_when_it_is_the_critical_node()
    {
        // 1700 K of 2000 K is 85 %: percentage, title and kelvin, no thousands separator.
        Assert.Equal("Heat 85 %  Mk1 Pod 1700 K", HeatWarning.Text("Mk1 Pod", 1700.0, 0.85));
        Assert.Equal("Heat 70 %  Tank 1400 K", HeatWarning.Text("Tank", 1400.0, 0.7));

        // Plan 582: interior 413 / 1200 = 34 %, skin 1560 / 2000 = 78 %: the line states the skin's numbers, the ones the percentage is.
        var skinHot = new PartThermalReadout("a", "Barometer", 413.0, 1200.0, 1.0, 1.0, 0, 0, 1560.0, 2000.0);
        Assert.True(skinHot.CriticalIsSkin);
        Assert.Equal("Heat 78 %  Barometer skin 1560 K / 2000 K", HeatWarning.Text(skinHot));
        var interiorHot = new PartThermalReadout("b", "Pod", 1100.0, 1200.0, 1.0, 1.0, 0, 0, 500.0, 2000.0);
        Assert.Equal("Heat 92 %  Pod interior 1100 K / 1200 K", HeatWarning.Text(interiorHot));
    }

    [Fact]
    public void Describe_shows_the_hottest_part_and_hides_a_crashed_vessel()
    {
        var hot = new PartThermalReadout("a", "Engine", 1700.0, 2000.0, 1.0, 1.0);
        var cool = new PartThermalReadout("b", "Tank", 600.0, 2000.0, 1.0, 1.0);
        var readouts = new[] { hot, cool };

        var (level, text) = HeatWarning.Describe(readouts, crashed: false);
        Assert.Equal(HeatWarningLevel.Danger, level);
        Assert.Equal("Heat 85 %  Engine 1700 K / 2000 K", text);

        Assert.Equal((HeatWarningLevel.Hidden, (string?)null), HeatWarning.Describe(readouts, crashed: true));
        Assert.Equal((HeatWarningLevel.Hidden, (string?)null), HeatWarning.Describe(System.Array.Empty<PartThermalReadout>(), crashed: false));
        // Hottest part below the threshold: hidden, no text.
        Assert.Equal((HeatWarningLevel.Hidden, (string?)null), HeatWarning.Describe(new[] { cool }, crashed: false));
    }
}
