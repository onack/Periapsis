// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2191: the sea colours of the stock ocean bodies, read from their ocean materials in <c>sharedassets9.assets</c>. The expected values are the
/// install's own (the material's <c>_Color</c> and <c>_ColorFromSpace</c>), so a change in the reader or the install shows here.
/// </summary>
[Trait("Tier", "Install")]
public class OceanWaterColoursTests
{
    private const double Tolerance = 5e-4;

    private static IReadOnlyDictionary<int, SeaColours> ReadInstall()
    {
        var dir = KspCorpus.KspDataDirectory!;
        using var sf = SerializedFile.Open(Path.Combine(dir, "sharedassets9.assets"));
        return OceanWaterColours.ReadAll(sf);
    }

    [InstallFact]
    public void ReadsTheTwoStockSeasButNotTheHomeSea_and_each_is_its_own_material_colour()
    {
        // Merged from ReadsTheTwoStockSeasButNotTheHomeSea, TheVeiledWorldsSeaIsItsOwnMaterialColour and
        // TheOceanMoonsSeaIsItsOwnMaterialColour: one read of the install checks the keys and both colours.
        var seas = ReadInstall();
        Assert.Equal(new[] { 3, 12 }, seas.Keys.OrderBy(k => k).ToArray());
        AssertRgb(new[] { 0.6782, 0.5801, 0.7453 }, seas[3].Shallow);
        AssertRgb(new[] { 0.4431, 0.4118, 0.4510 }, seas[3].Deep);
        AssertRgb(new[] { 0.4138, 0.3871, 0.5149 }, seas[12].Shallow);
        AssertRgb(new[] { 0.1169, 0.1265, 0.1569 }, seas[12].Deep);
    }

    [InstallFact]
    public void ForReturnsNullForTheHomeBodyAndAnUnreadBody()
    {
        OceanWaterColours.Set(ReadInstall());
        try
        {
            Assert.Null(OceanWaterColours.For(5));
            Assert.Null(OceanWaterColours.For(4));
            Assert.NotNull(OceanWaterColours.For(3));
        }
        finally
        {
            OceanWaterColours.Set(new Dictionary<int, SeaColours>());
        }
    }

    private static void AssertRgb(double[] expected, double[] actual)
    {
        Assert.Equal(3, actual.Length);
        for (int i = 0; i < 3; i++)
            Assert.True(Math.Abs(expected[i] - actual[i]) < Tolerance, $"channel {i}: expected {expected[i]}, read {actual[i]}");
    }
}
