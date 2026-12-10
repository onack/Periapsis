// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Settings;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1488: the default UI scale from the display, and that a stored choice is told apart from none.</summary>
public class UiScaleDefaultsTests
{
    [Theory]
    [InlineData(null, 96.0, 1.0)]
    [InlineData(null, 72.0, 1.0)]
    [InlineData(null, 120.0, 1.25)]
    [InlineData(null, 144.0, 1.5)]
    [InlineData(null, 192.0, 1.5)]
    [InlineData(1.0, 96.0, 1.0)]
    [InlineData(1.25, 96.0, 1.25)]
    [InlineData(2.0, 72.0, 1.5)]
    [InlineData(3.0, null, 1.5)]
    [InlineData(1.1, null, 1.0)]
    [InlineData(1.2, null, 1.25)]
    [InlineData(null, null, 1.0)]
    [InlineData(double.NaN, double.NaN, 1.0)]
    public void The_scale_follows_the_os_factor_else_the_dpi_rounded_and_held_to_100_to_150_percent(double? os, double? dpi, double expected) =>
        Assert.Equal(expected, UiScaleDefaults.ForDisplay(os, dpi), 9);

    [Fact]
    public void A_stored_scale_is_chosen_also_at_100_percent_and_an_absent_one_is_not()
    {
        var path = Path.Combine(TestTemp.Root, "uiscale1488-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            GameSettingsStore.Save(GameSettingsFile.Default.WithUi(new UiSettings { OpenFlightToolId = "x" }), path);
            Assert.False(GameSettingsStore.Load(path).Ui!.UiScaleChosen);
            GameSettingsStore.Save(GameSettingsFile.Default.WithUi(new UiSettings { UiScale = 1.0 }), path);
            var back = GameSettingsStore.Load(path).Ui!;
            Assert.True(back.UiScaleChosen);
            Assert.Equal(1.0, back.UiScale, 9);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
