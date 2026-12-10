// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 070 Block 2: thermal keys reader tests.
/// </summary>
public class PartThermalTests
{
    private readonly ITestOutputHelper _out;

    public PartThermalTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Reads_maxTemp_from_part_node()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                maxTemp = 2500
            }
            """);

        var thermal = PartThermal.Read(def);
        Assert.Equal(2500.0, thermal.LimitKelvin);
        Assert.False(thermal.LimitIsFallback);
    }

    [Fact]
    public void Missing_unparseable_or_negative_maxTemp_returns_fallback()
    {
        var missing = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
            }
            """);
        var thermal = PartThermal.Read(missing);
        Assert.Equal(PartThermal.FallbackLimitKelvin, thermal.LimitKelvin);
        Assert.True(thermal.LimitIsFallback);

        var unparseable = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                maxTemp = abc
            }
            """);
        thermal = PartThermal.Read(unparseable);
        Assert.Equal(PartThermal.FallbackLimitKelvin, thermal.LimitKelvin);
        Assert.True(thermal.LimitIsFallback);

        var negative = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                maxTemp = -100
            }
            """);
        thermal = PartThermal.Read(negative);
        Assert.Equal(PartThermal.FallbackLimitKelvin, thermal.LimitKelvin);
        Assert.True(thermal.LimitIsFallback);
    }

    [Fact]
    public void Limit_is_the_lower_of_maxTemp_and_skinMaxTemp_and_skinMaxTemp_alone_when_maxTemp_is_missing()
    {
        var skinLower = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                maxTemp = 3000
                skinMaxTemp = 2000
            }
            """);
        var thermal = PartThermal.Read(skinLower);
        Assert.Equal(2000.0, thermal.LimitKelvin);
        Assert.False(thermal.LimitIsFallback);

        var maxLower = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                maxTemp = 2000
                skinMaxTemp = 3000
            }
            """);
        thermal = PartThermal.Read(maxLower);
        Assert.Equal(2000.0, thermal.LimitKelvin);
        Assert.False(thermal.LimitIsFallback);

        var skinOnly = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                skinMaxTemp = 2500
            }
            """);
        thermal = PartThermal.Read(skinOnly);
        Assert.Equal(2500.0, thermal.LimitKelvin);
        Assert.False(thermal.LimitIsFallback);
    }

    [Fact]
    public void Reads_emissiveConstant_and_falls_back_when_missing()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                emissiveConstant = 0.6
            }
            """);
        Assert.Equal(0.6, PartThermal.Read(def).Emissivity);

        var missing = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
            }
            """);
        Assert.Equal(PartThermal.FallbackEmissivity, PartThermal.Read(missing).Emissivity);
    }

    [Fact]
    public void Reads_thermalMassModifier_and_falls_back_when_missing()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                thermalMassModifier = 2.5
            }
            """);
        Assert.Equal(2.5, PartThermal.Read(def).ThermalMassModifier);

        var missing = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
            }
            """);
        Assert.Equal(PartThermal.FallbackThermalMassModifier, PartThermal.Read(missing).ThermalMassModifier);
    }

    [Fact]
    public void Reads_heatConductivity_and_falls_back_when_missing()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                heatConductivity = 0.06
            }
            """);
        Assert.Equal(0.06, PartThermal.Read(def).Conductivity);

        var missing = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
            }
            """);
        Assert.Equal(PartThermal.FallbackConductivity, PartThermal.Read(missing).Conductivity);
    }

    [Fact]
    public void Reads_heatProduction_from_the_first_engine_module_and_clamps_a_negative_one()
    {
        var engines = PartDefinition.Parse("""
            PART
            {
                name = testEngine
                mass = 0.8
                MODULE
                {
                    name = ModuleEngines
                    heatProduction = 200
                }
            }
            """);
        Assert.Equal(200.0, PartThermal.Read(engines).HeatProduction);

        var fx = PartDefinition.Parse("""
            PART
            {
                name = testEngine
                mass = 0.8
                MODULE
                {
                    name = ModuleEnginesFX
                    heatProduction = 150
                }
            }
            """);
        Assert.Equal(150.0, PartThermal.Read(fx).HeatProduction);

        var first = PartDefinition.Parse("""
            PART
            {
                name = testEngine
                mass = 0.8
                MODULE
                {
                    name = ModuleEngines
                    heatProduction = 100
                }
                MODULE
                {
                    name = ModuleEnginesFX
                    heatProduction = 200
                }
            }
            """);
        Assert.Equal(100.0, PartThermal.Read(first).HeatProduction);

        var negative = PartDefinition.Parse("""
            PART
            {
                name = testEngine
                mass = 0.8
                MODULE
                {
                    name = ModuleEngines
                    heatProduction = -50
                }
            }
            """);
        Assert.Equal(0.0, PartThermal.Read(negative).HeatProduction);
    }

    [Fact]
    public void HeatProduction_absent_in_a_non_engine_module_or_unparseable_returns_fallback()
    {
        var absent = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
            }
            """);
        Assert.Equal(PartThermal.FallbackHeatProduction, PartThermal.Read(absent).HeatProduction);

        var otherModule = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                MODULE
                {
                    name = ModuleSomeOtherModule
                    heatProduction = 200
                }
            }
            """);
        Assert.Equal(PartThermal.FallbackHeatProduction, PartThermal.Read(otherModule).HeatProduction);

        var unparseable = PartDefinition.Parse("""
            PART
            {
                name = testEngine
                mass = 0.8
                MODULE
                {
                    name = ModuleEngines
                    heatProduction = abc
                }
            }
            """);
        Assert.Equal(PartThermal.FallbackHeatProduction, PartThermal.Read(unparseable).HeatProduction);
    }

    [Fact]
    public void Null_definition_returns_all_fallbacks()
    {
        var thermal = PartThermal.Read(null!);
        Assert.Equal(PartThermal.FallbackLimitKelvin, thermal.LimitKelvin);
        Assert.True(thermal.LimitIsFallback);
        Assert.Equal(PartThermal.FallbackEmissivity, thermal.Emissivity);
        Assert.Equal(PartThermal.FallbackThermalMassModifier, thermal.ThermalMassModifier);
        Assert.Equal(PartThermal.FallbackConductivity, thermal.Conductivity);
        Assert.Equal(PartThermal.FallbackHeatProduction, thermal.HeatProduction);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Catalogue_denominator_reports_fallback_count()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));

        var total = catalogue.Parts.Count;
        var fallbackCount = 0;
        foreach (var part in catalogue.Parts)
        {
            var thermal = PartThermal.Read(part);
            if (thermal.LimitIsFallback)
                fallbackCount++;
        }

        _out.WriteLine($"maxTemp fallback: {fallbackCount} of {total}");
        // The corpus is expected to have ~9 of ~565 PART nodes lacking maxTemp (flags and EVA prefabs).
        Assert.True(total > 0, "catalogue should not be empty");
    }
}
