// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for <see cref="BodyAtmosphereVisual"/> and the visual keys the catalogue loader reads (plan 240 block 1).
/// The corpus-backed test returns early when no install is located.
/// </summary>
public class BodyAtmosphereVisualTests
{
    [Fact]
    public void Create_ZeroTriple_UsesThePublishedFallbackAndSaysSo_and_a_set_triple_keeps_the_decoded_values()
    {
        var v = BodyAtmosphereVisual.Create(0, 0, 0, 70_000);

        Assert.True(v.UsedFallbackWavelengths);
        Assert.Equal(BodyAtmosphereVisual.FallbackWavelengthsMicrometres.R, v.WavelengthRMicrometres, 9);
        Assert.Equal(BodyAtmosphereVisual.FallbackWavelengthsMicrometres.G, v.WavelengthGMicrometres, 9);
        Assert.Equal(BodyAtmosphereVisual.FallbackWavelengthsMicrometres.B, v.WavelengthBMicrometres, 9);
        Assert.Equal(70_000, v.OuterAltitudeMetres, 9);

        var set = BodyAtmosphereVisual.Create(0.674510, 0.596078, 0.850980, 200_000);

        Assert.False(set.UsedFallbackWavelengths);
        Assert.Equal(0.674510, set.WavelengthRMicrometres, 9);
        Assert.Equal(0.596078, set.WavelengthGMicrometres, 9);
        Assert.Equal(0.850980, set.WavelengthBMicrometres, 9);
    }

    [Fact]
    public void Create_ProjectChosenConstants_AreThePlan240TunedValues()
    {
        var v = BodyAtmosphereVisual.Create(0.5, 0.5, 0.5, 50_000);

        Assert.Equal(0.12, v.ScaleDepthFraction, 9);
        Assert.Equal(0.02, v.Kr, 9);
        Assert.Equal(0.0005, v.Km, 9);
        Assert.Equal(10.0, v.ESun, 9);
        Assert.Equal(-0.85, v.SkyPhaseG, 9);
        Assert.Equal(-0.75, v.HazePhaseG, 9);
        Assert.Equal(5, v.Samples);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void Create_NonPositiveOuterAltitude_Throws(double outer)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BodyAtmosphereVisual.Create(0.5, 0.5, 0.5, outer));
    }

    [Fact]
    public void Create_NegativeChannelWithNonZeroTriple_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BodyAtmosphereVisual.Create(-0.5, 0.5, 0.5, 50_000));
    }

    [Fact]
    public void Parse_VisualKeysWithoutAtmTop_Throws()
    {
        const string config = """
            BODY
            {
                id = 5
                name = Test
                mu = 1e12
                radius = 600000
                soi = 1e9
                parent = 1
                atmWavelengthR = 0.5
                atmWavelengthG = 0.5
                atmWavelengthB = 0.5
            }
            """;

        Assert.Throws<InvalidOperationException>(() => BodyCatalogueConfig.Parse(config));
    }

    [Fact]
    public void Parse_VisualKeysPartlyPresent_Throws()
    {
        const string config = """
            BODY
            {
                id = 5
                name = Test
                mu = 1e12
                radius = 600000
                soi = 1e9
                parent = 1
                atmTop = 70000
                atmWavelengthR = 0.5
            }
            """;

        Assert.Throws<InvalidOperationException>(() => BodyCatalogueConfig.Parse(config));
    }

    /// <summary>
    /// The generator writes the wavelength keys for the 5 shells, and the loader gives 5 records a visual with outer
    /// altitude equal to <c>atmTop</c> (&gt; 0). The star and the airless bodies get none. Kerbin takes the fallback.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void CorpusConfig_FiveRecordsCarryAVisual_NoneForTheStarOrAirless()
    {
        var dataDirectory = Periapsis.Data.Tests.KspCorpus.KspDataDirectoryRequired;

        var catalogue = InstallCache.BodiesFromInstall(dataDirectory);
        var text = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, dataDirectory);
        var bodies = BodyCatalogueConfig.Parse(text).ToList();

        var withVisual = bodies.Where(b => b.AtmosphereVisual != null).ToList();
        Assert.Equal(5, withVisual.Count);
        Assert.Equal(
            new[] { "Duna", "Eve", "Jool", "Kerbin", "Laythe" },
            withVisual.Select(b => b.Name!).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        foreach (var b in withVisual)
        {
            Assert.True(b.AtmosphereVisual!.OuterAltitudeMetres > 0, $"{b.Name}: outer altitude must be > 0.");
            Assert.Equal(b.AtmosphereTopAltitude, b.AtmosphereVisual.OuterAltitudeMetres);
        }

        Assert.True(withVisual.Single(b => b.Name == "Kerbin").AtmosphereVisual!.UsedFallbackWavelengths);
        Assert.Equal(4, withVisual.Count(b => !b.AtmosphereVisual!.UsedFallbackWavelengths));

        Assert.Null(bodies.Single(b => b.Name == "Sun").AtmosphereVisual);
        Assert.Null(bodies.Single(b => b.Name == "Mun").AtmosphereVisual);
    }

    [Fact]
    public void DensityScaleFor_ReferenceAtmosphere_IsOne()
    {
        Assert.Equal(1.0, BodyAtmosphereVisual.DensityScaleFor(
            BodyAtmosphereVisual.ReferencePressureKPa, BodyAtmosphereVisual.ReferenceThicknessMetres), 12);
    }

    [Theory]
    [InlineData(6.75, 50_000, 0.0475)]   // thin: pressure x thickness ratio below the floor -> floor
    [InlineData(50.6625, 70_000, 0.5)]   // half the pressure, same thickness
    [InlineData(506.625, 90_000, 6.4)]   // dense: 6.4x -> ceiling
    public void DensityScaleFor_ScalesWithPressureAndThickness_Clamped(double kPa, double top, double raw)
    {
        var expected = System.Math.Clamp(raw, BodyAtmosphereVisual.MinDensityScale, BodyAtmosphereVisual.MaxDensityScale);
        Assert.Equal(expected, BodyAtmosphereVisual.DensityScaleFor(kPa, top), 3);
    }

    [Theory]
    [InlineData(0, 70_000)]
    [InlineData(double.NaN, 70_000)]
    [InlineData(101.325, 0)]
    public void DensityScaleFor_UnknownInputs_IsOne(double kPa, double top)
    {
        Assert.Equal(1.0, BodyAtmosphereVisual.DensityScaleFor(kPa, top), 12);
    }
}
