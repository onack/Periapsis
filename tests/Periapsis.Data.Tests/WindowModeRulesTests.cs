// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Settings;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>The window-mode rule that keeps a maximised window maximised when the settings are re-applied (plan 2229).</summary>
public sealed class WindowModeRulesTests
{
    [Theory]
    [InlineData(true, GodotGraphicsSettings.WindowModeWindowed, true)]
    [InlineData(true, GodotGraphicsSettings.WindowModeFullscreen, false)]
    [InlineData(true, GodotGraphicsSettings.WindowModeBorderless, false)]
    [InlineData(false, GodotGraphicsSettings.WindowModeWindowed, false)]
    [InlineData(false, GodotGraphicsSettings.WindowModeFullscreen, false)]
    [InlineData(false, GodotGraphicsSettings.WindowModeBorderless, false)]
    public void KeepsMaximised_OnlyForAMaximisedWindowThatIsWanted_Windowed(bool isMaximised, int wanted, bool expected) =>
        Assert.Equal(expected, WindowModeRules.KeepsMaximised(isMaximised, wanted));
}
