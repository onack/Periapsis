// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

namespace Periapsis.ModHost.Native.Tests;

/// <summary>A module field's text with the part window's formats, the game's SI format (<c>S4</c>) included.</summary>
public sealed class FieldFormatTests
{
    [Fact]
    public void Si_format_is_the_value_with_a_prefix_and_its_significant_digits()
    {
        // Negative control: .NET's own formatting rejects the format, which is what ended a part description before.
        Assert.Throws<FormatException>(() => 1234.5f.ToString("S4", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("1.235 k", FieldFormat.Text(1234.6f, "S4"));
        Assert.Equal("12.5 ", FieldFormat.Text(12.5, "S3"));
        Assert.Equal("250 m", FieldFormat.Text(0.25f, "S3"));
        Assert.Equal("0 ", FieldFormat.Text(0f, "S4"));
    }

    [Fact]
    public void Number_formats_pass_through_and_an_unknown_one_shows_the_plain_value()
    {
        Assert.Equal("1.50", FieldFormat.Text(1.5f, "F2"));
        Assert.Equal("1.5", FieldFormat.Text(1.5f, null));
        Assert.Equal("1.5", FieldFormat.Text(1.5f, "Z2"));
    }
}
