// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 563: a craft without a real name is not saved.</summary>
public class UntitledCraftSaveTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Untitled Ship")]
    [InlineData("  Untitled Space Craft ")]
    public void Placeholder_names_are_refused(string? name) => Assert.True(EditorCraftFiles.IsUntitled(name));

    [Theory]
    [InlineData("Aeris 4A")]
    [InlineData("Untitled Ship 2")]
    public void Real_names_are_saved(string name) => Assert.False(EditorCraftFiles.IsUntitled(name));

    [Theory]
    [InlineData("Untitled Space Craft", true)]
    [InlineData("Untitled Ship", false)] // only the default of a new craft clears (plan 1483)
    [InlineData("Aeris 4A", false)]
    [InlineData(null, false)]
    public void Only_the_default_name_clears_on_click(string? text, bool clears) => Assert.Equal(clears, EditorCraftFiles.ClearsOnClick(text));

    [Theory]
    [InlineData("Untitled Space Craft", "", false, "Untitled Space Craft")] // left without typing
    [InlineData("Untitled Space Craft", "Rocket", true, "Rocket")] // typed and left, or Enter
    [InlineData("Untitled Space Craft", "  ", true, "Untitled Space Craft")] // typed then emptied
    [InlineData("Aeris 4A", "Aeris 4A", false, "Aeris 4A")]
    public void Leaving_the_name_field_keeps_typing_and_restores_otherwise(string previous, string current, bool typed, string expected) =>
        Assert.Equal(expected, EditorCraftFiles.NameAfterLeaving(previous, current, typed));
}
