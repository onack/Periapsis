// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1386 [P]: an ore converter's recipe (inputs and outputs) scales by T * m, m the best engineer aboard (wiki 'Convert-O-Tron 250'); its heat does not.</summary>
public class ConverterEngineerTests
{
    private const string PartText = """
        PART
        {
            name = demo_isru
            mass = 1
            MODULE
            {
                name = ModuleResourceConverter
                ConverterName = Lf+Ox
                UseSpecialistBonus = true
                SpecialistEfficiencyFactor = 0.2
                SpecialistBonusBase = 0.05
                ExperienceEffect = ConverterSkill
                INPUT_RESOURCE
                {
                    ResourceName = Ore
                    Ratio = 0.5
                    FlowMode = STAGE_PRIORITY_FLOW
                }
                INPUT_RESOURCE
                {
                    ResourceName = ElectricCharge
                    Ratio = 30
                }
                OUTPUT_RESOURCE
                {
                    ResourceName = LiquidFuel
                    Ratio = 0.45
                    DumpExcess = false
                    FlowMode = STAGE_PRIORITY_FLOW
                }
                OUTPUT_RESOURCE
                {
                    ResourceName = Oxidizer
                    Ratio = 0.55
                    DumpExcess = false
                    FlowMode = STAGE_PRIORITY_FLOW
                }
                ThermalEfficiency
                {
                    key = 0 1
                    key = 1000 1
                }
            }
            MODULE
            {
                name = ModuleCoreHeat
                CoreTempGoal = 1000
                CoreShutdownTemp = 4000
                MaxCoolant = 200
            }
        }
        """;

    private static ResourceConverterEntry Recipe() =>
        Assert.Single(ResourceConverterData.ReadModules(PartCatalogue.FromText(PartText).ByName["demo_isru"]));

    private static ResourceInventory Inv() => new(1000, new[]
    {
        ResourceTank.Create(ResourceDefinition.Create("Ore", 10), 1000, 1000),
        ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 5), 0, 1000),
        ResourceTank.Create(ResourceDefinition.Create("Oxidizer", 5), 0, 1000),
        ResourceTank.Create(ResourceDefinition.ElectricCharge, 500, 1000),
    });

    private static ConverterStepResult ThreeRecipes(double m)
    {
        var e = Recipe();
        return ResourceConverterSystem.Step(Inv(),
            new[] { new ConverterRun("a", e, 1.0, m), new ConverterRun("b", e, 1.0, m), new ConverterRun("c", e, 1.0, m) }, 1.0);
    }

    private static double Amount(ConverterStepResult r, string name) => r.Inventory.Tanks.Single(t => t.Definition.Name == name).Amount;

    /// <summary>The recipe's rate follows the best engineer: with none it runs at five percent; a level-five engineer gives the wiki's maximum rate for three recipes.</summary>
    [Fact]
    public void With_no_crew_the_recipe_runs_at_five_percent_and_a_level_five_engineer_gives_the_wiki_maximum_rate()
    {
        var none = ThreeRecipes(StockSpecialist.Multiplier(null));
        Assert.Equal(3 * 30 * 0.05, none.ElectricChargeUsed, 9);
        Assert.Equal(3 * 0.45 * 0.05, Amount(none, "LiquidFuel"), 9);
        Assert.Equal(1000 - 3 * 0.5 * 0.05, Amount(none, "Ore"), 9);

        var r = ThreeRecipes(StockSpecialist.Multiplier(5));
        Assert.Equal(112.5, r.ElectricChargeUsed, 9);
        Assert.Equal(1.6875, Amount(r, "LiquidFuel"), 9);
        Assert.Equal(2.0625, Amount(r, "Oxidizer"), 9);
    }

    [Fact]
    public void Thermal_efficiency_scales_the_inputs_too()
    {
        var r = ResourceConverterSystem.Step(Inv(), new[] { new ConverterRun("a", Recipe(), 0.5, 1.0) }, 1.0);
        Assert.Equal(15.0, r.ElectricChargeUsed, 9);
        Assert.Equal(0.45 * 0.5, Amount(r, "LiquidFuel"), 9);
    }

    private const string FlightParts = """
        PART
        {
            name = demo.probe
            mass = 0.05
            MODULE
            {
                name = ModuleCommand
                minimumCrew = 0
            }
        }
        PART
        {
            name = demo.tank
            mass = 0.1
            RESOURCE
            {
                name = Ore
                amount = 100
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
        }
        PART
        {
            name = demo.isru
            mass = 0.5
            MODULE
            {
                name = ModuleResourceConverter
                ConverterName = Ore
                UseSpecialistBonus = true
                SpecialistEfficiencyFactor = 0.2
                SpecialistBonusBase = 0.05
                ExperienceEffect = ConverterSkill
                INPUT_RESOURCE
                {
                    ResourceName = Ore
                    Ratio = 0.5
                    FlowMode = STAGE_PRIORITY_FLOW
                }
                INPUT_RESOURCE
                {
                    ResourceName = ElectricCharge
                    Ratio = 1
                }
                OUTPUT_RESOURCE
                {
                    ResourceName = MonoPropellant
                    Ratio = 1
                    DumpExcess = true
                    FlowMode = STAGE_PRIORITY_FLOW
                }
                ThermalEfficiency
                {
                    key = 0 1
                    key = 1000 1
                }
            }
            MODULE
            {
                name = ModuleCoreHeat
                CoreTempGoal = 500
                CoreShutdownTemp = 1000
                MaxCoolant = 200
                TemperatureModifier
                {
                    key = 0 5000
                    key = 500 5000
                    key = 1000 0
                }
            }
        }
        """;

    private const string FlightResources = """
        RESOURCE_DEFINITION
        {
            name = Ore
            density = 0.01
        }
        RESOURCE_DEFINITION
        {
            name = MonoPropellant
            density = 0.004
        }
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    private static double HeatKwAt(int engineerLevel)
    {
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-1386-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "isru.craft");
        System.IO.File.WriteAllText(craftPath,
            "ship = Isru\nversion = periapsis-test\ntype = VAB\n"
            + "\nPART\n{\npart = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\nlink = demo.isru_3\n}\n"
            + "\nPART\n{\npart = demo.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = demo.probe_1\n}\n"
            + "\nPART\n{\npart = demo.isru_3\npos = 0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1\n}\n");
        var s = Periapsis.Sim.Presentation.DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: 0, bodiesConfigText: TestCraftHelper.TestBodiesText, spawnOnPad: true, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: PartCatalogue.FromText(FlightParts),
            externalResourceDensities: Periapsis.Sim.Craft.CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(FlightResources)),
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        s.EngineerLevelOverride = engineerLevel;
        Assert.Null(s.SetConverter(Periapsis.Sim.Presentation.DemoFreePlaySession.PrimaryVesselIndex, "demo.isru_3", true, 0));
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        return s.GetCoreHeatStatus(Periapsis.Sim.Presentation.DemoFreePlaySession.PrimaryVesselIndex, "demo.isru_3")!.Value.HeatKw;
    }

    [Fact]
    public void Heat_does_not_depend_on_the_engineer()
    {
        var none = HeatKwAt(0);
        var best = HeatKwAt(5);
        Assert.True(none > 0.0, $"heat {none}");
        Assert.Equal(none, best, 6);
    }
}
