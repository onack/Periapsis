// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Units;

namespace Periapsis.Sim.Tests;

public class MassUnitsTests
{
    [Fact]
    public void TonnesToKg_converts_correctly()
    {
        Assert.Equal(840.0, MassUnits.TonnesToKg(0.84), precision: 9);
        Assert.Equal(1000.0, MassUnits.TonnesToKg(1.0), precision: 9);
        Assert.Equal(0.0, MassUnits.TonnesToKg(0.0), precision: 9);
    }

    [Fact]
    public void TonnesToKgOrNull_returns_kg_for_positive_mass()
    {
        var result = MassUnits.TonnesToKgOrNull(0.84);
        Assert.NotNull(result);
        Assert.Equal(840.0, result.Value, precision: 9);
    }

    [Fact]
    public void TonnesToKgOrNull_returns_null_for_null()
    {
        Assert.Null(MassUnits.TonnesToKgOrNull(null));
    }

    [Fact]
    public void TonnesToKgOrNull_returns_null_for_zero_or_negative()
    {
        Assert.Null(MassUnits.TonnesToKgOrNull(0.0));
        Assert.Null(MassUnits.TonnesToKgOrNull(-1.0));
    }

    [Fact]
    public void PartMassKg_returns_kg_from_part_definition()
    {
        // Multi-line format required — single-line "PART { name = x mass = 0.84 }" does not
        // reliably expose the mass key to PartDefinition.Parse.
        var part = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.84
            }
            """);
        var result = MassUnits.PartMassKg(part);
        Assert.NotNull(result);
        // 0.84 t × 1000 = 840 kg
        Assert.Equal(840.0, result.Value, precision: 9);
    }

    [Fact]
    public void PartMassKg_returns_null_for_part_without_mass()
    {
        var part = PartDefinition.Parse("PART { name = testPart }");
        Assert.Null(MassUnits.PartMassKg(part));
    }

    [Fact]
    public void PartMassKg_returns_null_for_null_definition()
    {
        Assert.Null(MassUnits.PartMassKg(null));
    }

    /// <summary>
    /// Plan 2203: the harness's mass readouts were written with the current culture, so on a machine whose decimal separator is a comma a
    /// person of 115 kg read "115,000 kg" in the report and looked like 115,000 kg. The readout is culture-invariant whatever the culture is.
    /// </summary>
    [Fact]
    public void FormatKg_writes_a_point_decimal_under_a_comma_culture_and_restores_the_culture()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("nb-NO");
            Assert.Equal("115.000 kg", MassUnits.FormatKg(115.0));
            Assert.Equal("117.000 kg", MassUnits.FormatKg(117.0));
            Assert.Equal("2.000 kg", MassUnits.FormatKg(2.0));
            Assert.Equal("0.000 kg", MassUnits.FormatKg(0.0));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }
}
