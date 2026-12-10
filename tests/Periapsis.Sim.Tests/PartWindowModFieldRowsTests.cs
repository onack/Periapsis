// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2111: the rows of a mod's part-window fields: a float range snaps to its step increment, an option field steps through its options.</summary>
public class PartWindowModFieldRowsTests
{
    private static PartWindowSliderRow Row(double min, double max, double step, IReadOnlyList<double>? stops = null) =>
        new("id", "Label", min, min, max, "", Stops: stops, Step: step);

    [Theory]
    [InlineData(0.0, 1.0, 0.25, 0.30, 0.25)]
    [InlineData(0.0, 1.0, 0.25, 2.00, 1.00)]
    [InlineData(0.0, 1.0, 0.25, -1.0, 0.00)]
    [InlineData(10.0, 20.0, 5.0, 12.4, 10.0)]
    [InlineData(0.0, 1.0, 0.3, 0.95, 0.9)]
    public void Float_range_snaps_to_its_step_from_the_minimum(double min, double max, double step, double value, double expected) =>
        Assert.True(System.Math.Abs(Row(min, max, step).Snap(value) - expected) < 1e-9);

    [Fact]
    public void Row_with_no_step_keeps_the_value_and_clamps_it_and_row_with_stops_is_left_to_the_stops_not_the_step()
    {
        Assert.True(System.Math.Abs(Row(0, 1, 0).Snap(0.123456) - 0.123456) < 1e-12);
        Assert.True(System.Math.Abs(Row(0, 1, 0).Snap(5) - 1.0) < 1e-12);
        Assert.True(System.Math.Abs(Row(0, 1, 0.25, new[] { 0.0, 0.7, 1.0 }).Snap(0.3) - 0.3) < 1e-12);
    }

    [Fact]
    public void Option_row_names_the_current_option_steps_round_the_ends_and_changes_the_structure_key()
    {
        var row = new PartWindowChoiceRow("id", "Texture", new[] { "Original", "Tiles", "Mu" }, 0);
        Assert.Equal("Original", row.Current);
        Assert.Equal(1, row.Stepped(1));
        Assert.Equal(2, row.Stepped(-1));
        Assert.Equal(0, (row with { Index = 2 }).Stepped(1));
        Assert.Equal("", (row with { Index = 7 }).Current);

        // Option rows change the structure key so the window redraws.
        var a = new PartWindowModel();
        a.Choices.Add(new PartWindowChoiceRow("id", "Texture", new[] { "A", "B" }, 0));
        var b = new PartWindowModel();
        b.Choices.Add(new PartWindowChoiceRow("id", "Texture", new[] { "A", "B" }, 1));
        Assert.NotEqual(a.StructureKey(), b.StructureKey());
    }
}
