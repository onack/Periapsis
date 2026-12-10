// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 208 M3: surface drills mine ore, ore processors turn it into propellant, and the converter step is generalised to
/// charge inputs and propellant outputs. Every expected number is a literal from the plan's M1 census (docs/25: the stock
/// configs), not arithmetic on the code's own constants. The fuel-cell tests live unchanged in
/// <see cref="ResourceConverter195Tests"/>.
/// </summary>
public class Harvesting208Tests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    // docs/25 §2, MiniDrill: Efficiency 0.3, charge Ratio 3, HarvestThreshold 0.025. Global Ore distribution min 1, max 15.
    private const double MiniDrillEfficiency = 0.3, MiniDrillCharge = 3.0, MiniDrillThreshold = 0.025;
    private const double StockAbundance = 0.08; // (1 + 15) / 2 percent
    // docs/25 §4.2, ISRU module 0 (Lf+Ox): Ore 0.5, charge 30, LiquidFuel 0.45, Oxidizer 0.55.
    private const double IsruOre = 0.5, IsruCharge = 30.0, IsruLf = 0.45, IsruOx = 0.55;

    private const string DrillModules = """
            MODULE
            {
                name = ModuleResourceHarvester
                UseSpecialistBonus = true
                SpecialistEfficiencyFactor = 0.2
                SpecialistBonusBase = 0.05
                ExperienceEffect = DrillSkill
                HarvesterType = 0
                Efficiency = 0.3
                ResourceName = Ore
                HarvestThreshold = 0.025
                AutoShutdown = true
                GeneratesHeat = true
                INPUT_RESOURCE
                {
                    ResourceName = ElectricCharge
                    Ratio = 3
                }
            }
            MODULE
            {
                name = ModuleAnimationGroup
                deployAnimationName = Deploy
                activeAnimationName = Drill
                moduleType = Drill
            }
        """;

    private static string ProcessorModule(string name, string ore, string outputs) => $$"""
            MODULE
            {
                name = ModuleResourceConverter
                ConverterName = {{name}}
                AutoShutdown = true
                GeneratesHeat = true
                INPUT_RESOURCE
                {
                    ResourceName = Ore
                    Ratio = {{ore}}
                    FlowMode = STAGE_PRIORITY_FLOW
                }
                INPUT_RESOURCE
                {
                    ResourceName = ElectricCharge
                    Ratio = 30
                }
        {{outputs}}
            }
        """;

    private static string Output(string resource, string ratio, string dump = "false") => $$"""
                OUTPUT_RESOURCE
                {
                    ResourceName = {{resource}}
                    Ratio = {{ratio}}
                    DumpExcess = {{dump}}
                    FlowMode = STAGE_PRIORITY_FLOW
                }
        """;

    private static readonly string PartsText = $$"""
        PART
        {
            name = demo.probe
            title = Demo Probe
            category = Pods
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
            title = Demo Tank
            category = FuelTank
            mass = 0.1
            RESOURCE
            {
                name = LiquidFuel
                amount = 0
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
            RESOURCE
            {
                name = Oxidizer
                amount = 0
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
            RESOURCE
            {
                name = MonoPropellant
                amount = 0
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
            RESOURCE
            {
                name = Ore
                amount = 0
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
            RESOURCE
            {
                name = ElectricCharge
                amount = 500
                maxAmount = 1000
                flowMode = ALL_VESSEL
            }
        }
        PART
        {
            name = demo.drill
            title = Demo Drill
            mass = 0.05
        {{DrillModules}}
        }
        PART
        {
            name = demo.isru
            title = Demo Processor
            mass = 0.5
        {{ProcessorModule("Lf+Ox", "0.5", Output("LiquidFuel", "0.45") + "\n" + Output("Oxidizer", "0.55"))}}
        {{ProcessorModule("Monoprop", "0.5", Output("MonoPropellant", "1"))}}
        }
        PART
        {
            name = demo.decoupler
            title = Demo Decoupler
            category = Coupling
            mass = 0.02
            MODULE
            {
                name = ModuleDecouple
                ejectionForce = 10
            }
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION
        {
            name = LiquidFuel
            density = 0.005
        }
        RESOURCE_DEFINITION
        {
            name = Oxidizer
            density = 0.005
        }
        RESOURCE_DEFINITION
        {
            name = MonoPropellant
            density = 0.004
        }
        RESOURCE_DEFINITION
        {
            name = Ore
            density = 0.01
        }
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    private const string Drill = "demo.drill_3", Isru = "demo.isru_4";

    private static string Craft(string drillModules = "", string isruModules = "") =>
        "ship = Drill Test\nversion = periapsis-test\ntype = VAB\n"
        + "\nPART\n{\npart = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\nlink = demo.drill_3\nlink = demo.isru_4\n}\n"
        + "\nPART\n{\npart = demo.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = demo.probe_1\n}\n"
        + "\nPART\n{\npart = demo.drill_3\npos = 0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1\n" + drillModules + "}\n"
        + "\nPART\n{\npart = demo.isru_4\npos = -0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1\n" + isruModules + "}\n";

    // Upper piece: probe, tank, processor. Below the decoupler: tank and drill.
    private static readonly string SplitCraft =
        "ship = Split\nversion = periapsis-test\ntype = VAB\n"
        + "\nPART\n{\npart = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\nlink = demo.isru_4\nlink = demo.decoupler_5\n}\n"
        + "\nPART\n{\npart = demo.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = demo.probe_1\n}\n"
        + "\nPART\n{\npart = demo.isru_4\npos = -0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1\n}\n"
        + "\nPART\n{\npart = demo.decoupler_5\npos = 0,-1,0\nrot = 0,0,0,1\nlink = demo.tank_6\nistg = 0\n}\n"
        + "\nPART\n{\npart = demo.tank_6\npos = 0,-2,0\nrot = 0,0,0,1\nlink = demo.decoupler_5\nlink = demo.drill_7\n}\n"
        + "\nPART\n{\npart = demo.drill_7\npos = 0.5,-2,0\nrot = 0,0,0,1\nlink = demo.tank_6\n}\n";

    // Plan 684: the position-dependent field has no single stock value; a flat 8 % (min = max) keeps these fixtures' arithmetic exact.
    private static ResourceAbundanceTable StockOre() => ResourceAbundanceTable.Create("Ore", (8, 8));

    private static DemoFreePlaySession Session(
        string craftText, bool orbit = false, ResourceAbundanceTable? abundance = null)
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-208-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "drill208.craft");
        File.WriteAllText(craftPath, craftText);
        var s = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: orbit ? 200_000 : 0,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: !orbit,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        s.ResourceAbundance = abundance ?? StockOre();
        return s;
    }

    private static void Run(DemoFreePlaySession s, double seconds, double dt = 0.02)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / dt); i++)
            s.Step(dt);
    }

    private static double Amount(DemoFreePlaySession s, string resource) =>
        s.PrimaryInventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    private static double Pool(DemoFreePlaySession s) => s.PrimaryInventory!.PoolElectricCharge;

    private static void SetAmount(DemoFreePlaySession s, string resource, double amount)
    {
        var inv = s.PrimaryInventory!;
        var tanks = inv.Tanks.Select(t => t.Definition.Name == resource ? t.WithAmount(amount) : t).ToList();
        s.World.ReplaceInventory(P, inv.WithTanks(tanks));
    }

    private static void DeployAndStart(DemoFreePlaySession s)
    {
        Assert.Null(s.ExecuteAction(P, Drill, DemoFreePlaySession.ActionDeployDrill));
        Run(s, DemoFreePlaySession.DrillTransitionSeconds + 0.5);
        Assert.Null(s.ExecuteAction(P, Drill, DemoFreePlaySession.ActionToggleDrill));
    }

    // ── The pure step: a drill ────────────────────────────────────────────────────

    private static ResourceInventory Inventory(double ore, double oreMax, double ec, double lf = 0, double ox = 0, double mono = 0)
    {
        return new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(ResourceDefinition.Create("Ore", 10), ore, oreMax),
            ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 5), lf, 100),
            ResourceTank.Create(ResourceDefinition.Create("Oxidizer", 5), ox, 100),
            ResourceTank.Create(ResourceDefinition.Create("MonoPropellant", 4), mono, 100),
            ResourceTank.Create(ResourceDefinition.ElectricCharge, ec, 1000),
        });
    }

    private static double AmountOf(ResourceInventory inv, string name) =>
        inv.Tanks.Where(t => t.Definition.Name == name).Sum(t => t.Amount);

    private static ResourceHarvesterEntry DrillEntry() =>
        Assert.Single(ResourceHarvesterData.ReadPart(PartCatalogue.FromText(PartsText).ByName["demo_drill"]));

    private static IReadOnlyList<ResourceConverterEntry> IsruModules() =>
        ResourceConverterData.ReadModules(PartCatalogue.FromText(PartsText).ByName["demo_isru"]);

    [Fact]
    public void A_drill_makes_efficiency_times_abundance_of_ore_and_takes_its_charge_ratio()
    {
        var run = new HarvesterRun("d", DrillEntry(), StockAbundance);
        var result = ResourceConverterSystem.Step(Inventory(0, 100, 500), Array.Empty<ConverterRun>(), 1.0, new[] { run });

        Assert.Equal(0.024, AmountOf(result.Inventory, "Ore"), 9); // 0.3 x 0.08
        Assert.Equal(MiniDrillCharge, result.ElectricChargeUsed, 9);
        Assert.Equal(1.0, result.Fractions["d"], 9);
        Assert.Equal(0.0, result.ElectricChargeMade, 12);
        // The step never writes the pool tanks: the charge it took is for StepPool to draw.
        Assert.Equal(500.0, AmountOf(result.Inventory, "ElectricCharge"), 12);
    }

    [Fact]
    public void A_drill_stops_when_the_ore_tanks_are_full_is_limited_by_their_room_and_scales_by_one_fraction_when_short_of_charge()
    {
        var run = new HarvesterRun("d", DrillEntry(), StockAbundance);
        var full = ResourceConverterSystem.Step(Inventory(100, 100, 500), Array.Empty<ConverterRun>(), 1.0, new[] { run });
        Assert.Equal(0.0, full.Fractions["d"], 12);
        Assert.Equal(0.0, full.ElectricChargeUsed, 12);
        Assert.Equal(100.0, AmountOf(full.Inventory, "Ore"), 12);

        // 0.012 of room is half of one second's 0.024: f = 0.5, the tank ends exactly full.
        var near = ResourceConverterSystem.Step(Inventory(99.988, 100, 500), Array.Empty<ConverterRun>(), 1.0, new[] { run });
        Assert.Equal(0.5, near.Fractions["d"], 6);
        Assert.Equal(100.0, AmountOf(near.Inventory, "Ore"), 6);
        Assert.Equal(1.5, near.ElectricChargeUsed, 6);

        // Short of charge (1.5 of 3): the ore and the charge scale by the same one fraction.
        var lowCharge = ResourceConverterSystem.Step(Inventory(0, 100, 1.5), Array.Empty<ConverterRun>(), 1.0, new[] { run });
        Assert.Equal(0.5, lowCharge.Fractions["d"], 9);
        Assert.Equal(0.012, AmountOf(lowCharge.Inventory, "Ore"), 9);
        Assert.Equal(1.5, lowCharge.ElectricChargeUsed, 9);
    }

    [Fact]
    public void A_drill_makes_nothing_at_abundance_zero_or_below_its_threshold()
    {
        var entry = DrillEntry();
        Assert.Equal(MiniDrillThreshold, entry.HarvestThreshold, 12);
        foreach (var abundance in new[] { 0.0, 0.02, MiniDrillThreshold - 0.001 })
        {
            var result = ResourceConverterSystem.Step(
                Inventory(0, 100, 500), Array.Empty<ConverterRun>(), 1.0, new[] { new HarvesterRun("d", entry, abundance) });
            Assert.Equal(0.0, AmountOf(result.Inventory, "Ore"), 12);
            Assert.Equal(0.0, result.ElectricChargeUsed, 12);
        }
        // Just above the threshold it works.
        var above = ResourceConverterSystem.Step(
            Inventory(0, 100, 500), Array.Empty<ConverterRun>(), 1.0, new[] { new HarvesterRun("d", entry, 0.03) });
        Assert.Equal(0.3 * 0.03, AmountOf(above.Inventory, "Ore"), 9);
    }

    // ── The pure step: a processor ────────────────────────────────────────────────

    [Fact]
    public void A_processor_turns_ore_and_charge_into_the_table_outputs()
    {
        var module = IsruModules().Single(m => m.ConverterName == "Lf+Ox");
        var result = ResourceConverterSystem.Step(
            Inventory(50, 100, 500), new[] { new ConverterRun("i", module) }, 1.0);

        Assert.Equal(50 - IsruOre, AmountOf(result.Inventory, "Ore"), 9);
        Assert.Equal(IsruLf, AmountOf(result.Inventory, "LiquidFuel"), 9);
        Assert.Equal(IsruOx, AmountOf(result.Inventory, "Oxidizer"), 9);
        Assert.Equal(IsruCharge, result.ElectricChargeUsed, 9);
        Assert.Equal(0.0, result.ElectricChargeMade, 12);
        Assert.Equal(1.0, result.Fractions["i"], 9);
        Assert.Equal(1.0, result.ModuleFractions!["i"], 9); // module 0 keys as the bare part id
    }

    [Fact]
    public void A_processor_short_of_charge_or_ore_scales_everything_by_one_fraction()
    {
        var module = IsruModules().Single(m => m.ConverterName == "Lf+Ox");
        var run = new[] { new ConverterRun("i", module) };

        var noCharge = ResourceConverterSystem.Step(Inventory(50, 100, 15), run, 1.0); // half of 30
        Assert.Equal(0.5, noCharge.Fractions["i"], 9);
        Assert.Equal(IsruLf / 2, AmountOf(noCharge.Inventory, "LiquidFuel"), 9);
        Assert.Equal(50 - IsruOre / 2, AmountOf(noCharge.Inventory, "Ore"), 9);
        Assert.Equal(15.0, noCharge.ElectricChargeUsed, 9);

        var noOre = ResourceConverterSystem.Step(Inventory(0.1, 100, 500), run, 1.0); // 0.1 of 0.5
        Assert.Equal(0.2, noOre.Fractions["i"], 9);
        Assert.Equal(IsruOx * 0.2, AmountOf(noOre.Inventory, "Oxidizer"), 9);
        Assert.Equal(IsruCharge * 0.2, noOre.ElectricChargeUsed, 9);

        var dry = ResourceConverterSystem.Step(Inventory(0, 100, 500), run, 1.0);
        Assert.Equal(0.0, dry.ElectricChargeUsed, 12);
        Assert.Equal(0.0, AmountOf(dry.Inventory, "LiquidFuel"), 12);
    }

    [Fact]
    public void A_full_output_tank_stops_the_processor_at_ninety_five_percent_and_dump_excess_does_not()
    {
        var module = IsruModules().Single(m => m.ConverterName == "Lf+Ox");
        var run = new[] { new ConverterRun("i", module) };

        // LiquidFuel at 94.9 of 100: room to 95 is 0.1, f = 0.1 / 0.45; the oxidizer scales with it.
        var nearFull = ResourceConverterSystem.Step(Inventory(50, 100, 500, lf: 94.9), run, 1.0);
        Assert.Equal(0.1 / IsruLf, nearFull.Fractions["i"], 9);
        Assert.Equal(95.0, AmountOf(nearFull.Inventory, "LiquidFuel"), 9);
        Assert.Equal(IsruOx * 0.1 / IsruLf, AmountOf(nearFull.Inventory, "Oxidizer"), 9);

        var full = ResourceConverterSystem.Step(Inventory(50, 100, 500, lf: 95), run, 1.0);
        Assert.Equal(0.0, full.ElectricChargeUsed, 12);
        Assert.Equal(50.0, AmountOf(full.Inventory, "Ore"), 12);

        // The same module with its fuel output dumped keeps running at f = 1: the excess is thrown away.
        var dumped = ResourceConverterData.ReadModules(PartCatalogue.FromText(PartsText.Replace("DumpExcess = false", "DumpExcess = true"))
            .ByName["demo_isru"]).Single(m => m.ConverterName == "Lf+Ox");
        Assert.All(dumped.Outputs, o => Assert.True(o.DumpExcess));
        var dumping = ResourceConverterSystem.Step(Inventory(50, 100, 500, lf: 95, ox: 95), new[] { new ConverterRun("i", dumped) }, 1.0);
        Assert.Equal(1.0, dumping.Fractions["i"], 9);
        Assert.Equal(50 - IsruOre, AmountOf(dumping.Inventory, "Ore"), 9);
        Assert.Equal(95.0, AmountOf(dumping.Inventory, "LiquidFuel"), 9); // still at the fill line, nothing added past it
    }

    [Fact]
    public void A_processor_with_no_tank_for_its_output_burns_nothing()
    {
        var module = IsruModules().Single(m => m.ConverterName == "Monoprop");
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(ResourceDefinition.Create("Ore", 10), 50, 100),
            ResourceTank.Create(ResourceDefinition.ElectricCharge, 500, 1000),
        });
        var result = ResourceConverterSystem.Step(inv, new[] { new ConverterRun("i", module) }, 1.0);
        Assert.Equal(0.0, result.ElectricChargeUsed, 12);
        Assert.Equal(50.0, AmountOf(result.Inventory, "Ore"), 12);
    }

    // ── The data layer ────────────────────────────────────────────────────────────

    [Fact]
    public void The_processor_modules_read_with_index_name_and_flags_and_the_fuel_cell_scope_is_unchanged()
    {
        var modules = IsruModules();
        Assert.Equal(new[] { 0, 1 }, modules.Select(m => m.ModuleIndex).ToArray());
        Assert.Equal(new[] { "Lf+Ox", "Monoprop" }, modules.Select(m => m.ConverterName).ToArray());
        Assert.All(modules, m => Assert.True(m.AutoShutdown));
        Assert.All(modules, m => Assert.Equal(ResourceConverterData.DefaultFillAmount, m.FillAmount, 12)); // no FillAmount named
        var lfOx = modules[0];
        Assert.Equal(new[] { "Ore", "ElectricCharge" }, lfOx.Inputs.Select(i => i.ResourceName).ToArray());
        Assert.Equal(new[] { 0.5, 30.0 }, lfOx.Inputs.Select(i => i.Ratio).ToArray());
        Assert.Equal(new[] { "LiquidFuel", "Oxidizer" }, lfOx.Outputs.Select(o => o.ResourceName).ToArray());

        // The plan 195 scope still refuses a module with heat and a charge input.
        var cat = PartCatalogue.FromText(PartsText);
        Assert.False(ResourceConverterData.BuildByPartName(cat.Parts).ContainsKey("demo_isru"));
        Assert.True(ResourceConverterData.BuildModulesByPartName(cat.Parts).ContainsKey("demo_isru"));
    }

    [Fact]
    public void The_harvester_and_the_animation_group_read_from_a_part()
    {
        var def = PartCatalogue.FromText(PartsText).ByName["demo_drill"];
        var h = DrillEntry();
        Assert.Equal(0, h.ModuleIndex);
        Assert.Equal("Ore", h.ResourceName);
        Assert.Equal(0.3, h.Efficiency, 12);
        Assert.Equal(0, h.HarvesterType);
        Assert.True(h.AutoShutdown);
        var input = Assert.Single(h.Inputs);
        Assert.Equal("ElectricCharge", input.ResourceName);
        Assert.Equal(3.0, input.Ratio, 12);

        var group = AnimationGroupData.ReadPart(def)!;
        Assert.Equal("Deploy", group.DeployAnimationName);
        Assert.Equal("Drill", group.ActiveAnimationName);
        Assert.True(group.IsDrillDeploy);
        Assert.Null(AnimationGroupData.ReadPart(PartCatalogue.FromText(PartsText).ByName["demo_isru"]));
    }

    [Fact]
    public void The_abundance_table_is_the_midpoint_of_the_body_entry_else_the_global_one()
    {
        var table = ResourceAbundanceTable.FromText("""
            GLOBAL_RESOURCE
            {
                ResourceName = Ore
                Distribution
                {
                    MinAbundance = 1
                    MaxAbundance = 15
                }
            }
            PLANETARY_RESOURCE
            {
                ResourceName = Ore
                PlanetName = Hollow
                Distribution
                {
                    MinAbundance = 0
                    MaxAbundance = 0
                }
            }
            """);
        Assert.Equal(2, table.Count);
        Assert.Equal(StockAbundance, table.Fraction("Ore", "Earth"), 12);
        Assert.Equal(StockAbundance, table.Fraction("Ore", null), 12);
        Assert.Equal(0.0, table.Fraction("Ore", "Hollow"), 12);
        Assert.Equal(0.0, table.Fraction("Gold", "Earth"), 12);
        Assert.Equal(0.0, ResourceAbundanceTable.Empty.Fraction("Ore", "Earth"), 12);
    }

    // ── Deploy ────────────────────────────────────────────────────────────────────

    private static DragCube Cube(string label, double area)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area, 0.5, 1.0);
        return new DragCube(label, faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    [Fact]
    public void The_drill_cube_runs_from_DEPLOY_B_stowed_to_DEPLOY_A_deployed()
    {
        var set = new PartDragCubes("x/y", new[] { Cube("DEPLOY_A", 5), Cube("DEPLOY_B", 1), Cube("ACTIVE_A", 9) });
        Assert.Equal(1.0, DragCubeBlend.ForAnimationGroupFraction(set, 0.0)!.Faces[0].Area, 12);
        Assert.Equal(3.0, DragCubeBlend.ForAnimationGroupFraction(set, 0.5)!.Faces[0].Area, 12);
        Assert.Equal(5.0, DragCubeBlend.ForAnimationGroupFraction(set, 1.0)!.Faces[0].Area, 12);
        Assert.Null(DragCubeBlend.ForAnimationGroupFraction(new PartDragCubes("x/y", new[] { Cube("A", 5), Cube("B", 1) }), 0.5));
    }

    [Fact]
    public void A_drill_launches_stowed_and_deploys_and_retracts_by_action_and_a_craft_saved_deployed_launches_deployed()
    {
        var saved = Session(Craft("MODULE\n{\nname = ModuleAnimationGroup\nisDeployed = True\n}\n"));
        Assert.Equal(DeployPhase.Extended, saved.DeployStateOf(saved.World.Vessels[P], Drill).Phase);

        var s = Session(Craft());
        Assert.Equal(DeployPhase.Retracted, s.DeployStateOf(s.World.Vessels[P], Drill).Phase);
        var actions = s.GetAvailableActions(P, Drill);
        Assert.Contains(actions, a => a.ActionId == DemoFreePlaySession.ActionDeployDrill && a.Enabled);
        Assert.DoesNotContain(actions, a => a.ActionId == DemoFreePlaySession.ActionRetractDrill);
        Assert.Equal("Start", actions.Single(a => a.ActionId == DemoFreePlaySession.ActionToggleDrill).Label);

        Assert.Null(s.ExecuteAction(P, Drill, DemoFreePlaySession.ActionDeployDrill));
        Run(s, 1.0);
        Assert.Equal(DeployPhase.Extending, s.DeployStateOf(s.World.Vessels[P], Drill).Phase);
        Run(s, DemoFreePlaySession.DrillTransitionSeconds);
        Assert.Equal(DeployPhase.Extended, s.DeployStateOf(s.World.Vessels[P], Drill).Phase);
        Assert.Contains(s.GetAvailableActions(P, Drill), a => a.ActionId == DemoFreePlaySession.ActionRetractDrill);

        Assert.Null(s.ExecuteAction(P, Drill, DemoFreePlaySession.ActionRetractDrill));
        Run(s, DemoFreePlaySession.DrillTransitionSeconds + 0.5);
        Assert.Equal(DeployPhase.Retracted, s.DeployStateOf(s.World.Vessels[P], Drill).Phase);
        Assert.NotNull(s.ExecuteAction(P, Isru, DemoFreePlaySession.ActionDeployDrill)); // a processor is no drill

        // The deploy state is in the flight save already (plan 111).
        Assert.Null(s.ExecuteAction(P, Drill, DemoFreePlaySession.ActionDeployDrill));
        Run(s, DemoFreePlaySession.DrillTransitionSeconds + 0.5);
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        Assert.Equal(DeployPhase.Extended, loaded.Vessels[0].DeployStates![Drill].Phase);
    }

    // ── A drill in the session ────────────────────────────────────────────────────

    [Fact]
    public void A_deployed_started_landed_drill_fills_the_ore_tank_at_efficiency_times_abundance_and_draws_its_charge()
    {
        var s = Session(Craft());
        DeployAndStart(s);
        var ore = Amount(s, "Ore");
        var pool = Pool(s);
        Run(s, 1.0);

        // Plan 1383 [P]: these craft carry no engineer, so m = 5 % (SpecialistBonus.StockBase) scales both the ore and the charge.
        const double m = SpecialistBonus.StockBase;
        Assert.Equal(ore + 0.024 * m, Amount(s, "Ore"), 6);
        Assert.Equal(pool - MiniDrillCharge * m, Pool(s), 4);
        Assert.Equal(MiniDrillCharge * m, s.LastEcDrawRate, 6); // the draw lands in the electrical step's own accounting

        var status = s.GetDrillStatus(P, Drill)!.Value;
        Assert.True(status.On);
        Assert.True(status.Deployed);
        Assert.True(status.Landed);
        Assert.Equal(StockAbundance, status.Abundance, 9);
        Assert.Equal(1.0, status.Fraction, 6);
        Assert.Equal(0.024 * m, status.OrePerSecond, 6);
        Assert.Equal(MiniDrillCharge * m, status.EcPerSecond, 6);
        Assert.Null(s.GetDrillStatus(P, Isru));

        Assert.Null(s.ExecuteAction(P, Drill, DemoFreePlaySession.ActionToggleDrill));
        Assert.False(s.IsDrillOn(P, Drill));
        var after = Amount(s, "Ore");
        Run(s, 1.0);
        Assert.Equal(after, Amount(s, "Ore"), 12);
    }

    [Fact]
    public void A_drill_makes_nothing_stowed_off_airborne_without_a_table_where_the_body_has_none_or_with_an_empty_pool()
    {
        // Stowed and switched on.
        var stowed = Session(Craft());
        Assert.Null(stowed.ExecuteAction(P, Drill, DemoFreePlaySession.ActionToggleDrill));
        Run(stowed, 2.0);
        Assert.Equal(0.0, Amount(stowed, "Ore"), 12);
        Assert.False(stowed.GetDrillStatus(P, Drill)!.Value.Deployed);

        // Deployed but switched off.
        var off = Session(Craft());
        Assert.Null(off.ExecuteAction(P, Drill, DemoFreePlaySession.ActionDeployDrill));
        Run(off, 4.0);
        Run(off, 2.0);
        Assert.Equal(0.0, Amount(off, "Ore"), 12);

        // Deployed and on, but in orbit: not landed (the rails path).
        var orbit = Session(Craft(), orbit: true);
        DeployAndStart(orbit);
        Run(orbit, 2.0);
        Assert.Equal(0.0, Amount(orbit, "Ore"), 12);
        Assert.False(orbit.GetDrillStatus(P, Drill)!.Value.Landed);

        // No abundance table.
        var none = Session(Craft());
        none.ResourceAbundance = null;
        DeployAndStart(none);
        Run(none, 2.0);
        Assert.Equal(0.0, Amount(none, "Ore"), 12);

        // The body's own entry is zero (the global entry is ignored).
        var zero = Session(Craft(), abundance: ResourceAbundanceTable.Create(
            "Ore", (1, 15), new Dictionary<string, (double Min, double Max)> { ["Earth"] = (0, 0) }));
        DeployAndStart(zero);
        Run(zero, 2.0);
        Assert.Equal(0.0, Amount(zero, "Ore"), 12);

        // Deployed, on, and landed, but the pool is empty: no ore and no fraction.
        var empty = Session(Craft());
        DeployAndStart(empty);
        SetAmount(empty, "ElectricCharge", 0);
        Run(empty, 2.0);
        Assert.Equal(0.0, Amount(empty, "Ore"), 9);
        Assert.Equal(0.0, empty.GetDrillStatus(P, Drill)!.Value.Fraction, 9);
    }

    [Fact]
    public void A_deployed_started_drill_keeps_mining_through_catch_up()
    {
        var s = Session(Craft());
        DeployAndStart(s);
        var ore = Amount(s, "Ore");
        s.Step(0.02);
        s.World.SetLastEcAdvanceUt(P, s.World.UniversalTime - 100.0);
        s.OnVesselSwitched();
        // 100 s of the landed vessel at 0.3 x 0.08 ore/s.
        Assert.Equal(ore + 100 * 0.024 * SpecialistBonus.StockBase, Amount(s, "Ore"), 2); // no engineer aboard: m = 5 % (plan 1383)
    }

    // ── A processor in the session ────────────────────────────────────────────────

    [Fact]
    public void Each_conversion_has_its_own_start_and_stop_and_runs_at_the_table_rates()
    {
        var s = Session(Craft());
        SetAmount(s, "Ore", 50);
        var actions = s.GetAvailableActions(P, Isru).Where(a => a.ActionId.StartsWith("ToggleConverter", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "Start Lf+Ox", "Start Monoprop" }, actions.Select(a => a.Label).ToArray());

        Assert.Null(s.ExecuteAction(P, Isru, actions[0].ActionId));
        Assert.True(s.IsConverterOn(P, Isru, 0));
        Assert.False(s.IsConverterOn(P, Isru, 1));
        Assert.Contains(s.GetAvailableActions(P, Isru), a => a.Label == "Stop Lf+Ox");
        Assert.Contains(s.GetAvailableActions(P, Isru), a => a.Label == "Start Monoprop");

        Run(s, 1.0);
        Assert.Equal(50 - IsruOre, Amount(s, "Ore"), 6);
        Assert.Equal(IsruLf, Amount(s, "LiquidFuel"), 6);
        Assert.Equal(IsruOx, Amount(s, "Oxidizer"), 6);
        Assert.Equal(0.0, Amount(s, "MonoPropellant"), 12);
        Assert.Equal(IsruCharge, s.LastEcDrawRate, 6);

        var statuses = s.GetConversionStatuses(P, Isru)!;
        Assert.Equal(2, statuses.Count);
        Assert.True(statuses[0].On);
        Assert.Equal("Lf+Ox", statuses[0].Name);
        Assert.Equal(1.0, statuses[0].Fraction, 6);
        Assert.Equal(IsruLf, statuses[0].Outputs.Single(r => r.Resource == "LiquidFuel").PerSecond, 6);
        Assert.Equal(IsruOx, statuses[0].Outputs.Single(r => r.Resource == "Oxidizer").PerSecond, 6);
        Assert.Equal(IsruOre, statuses[0].Inputs.Single(r => r.Resource == "Ore").PerSecond, 6);
        Assert.False(statuses[1].On);
        Assert.Equal(0.0, statuses[1].Fraction, 12);

        // The second conversion is independent and keys as module 1.
        Assert.Null(s.ExecuteAction(P, Isru, DemoFreePlaySession.ActionToggleConverterPrefix + "1"));
        Assert.True(s.World.Vessels[P].ConverterStates![Isru + "#1"]);
        Assert.True(s.World.Vessels[P].ConverterStates![Isru]);
        Assert.Equal("unknown converter", s.ExecuteAction(P, Isru, DemoFreePlaySession.ActionToggleConverterPrefix + "x"));
        Assert.Equal("not a converter", s.ExecuteAction(P, Isru, DemoFreePlaySession.ActionToggleConverterPrefix + "7"));

        Assert.Null(s.ExecuteAction(P, Isru, actions[0].ActionId));
        Assert.False(s.IsConverterOn(P, Isru, 0));
        Assert.True(s.IsConverterOn(P, Isru, 1));
    }

    [Fact]
    public void A_processor_keeps_running_on_the_rails_and_stops_when_the_ore_runs_out()
    {
        var s = Session(Craft(), orbit: true);
        SetAmount(s, "Ore", 0.2);
        Assert.Null(s.SetConverter(P, Isru, true, 0));
        Run(s, 2.0);
        // 0.2 ore at 0.5 per second of full output: 0.4 s of work, then nothing.
        Assert.Equal(0.0, Amount(s, "Ore"), 6);
        Assert.Equal(0.2 * IsruLf / IsruOre, Amount(s, "LiquidFuel"), 6);
        Assert.Equal(0.2 * IsruOx / IsruOre, Amount(s, "Oxidizer"), 6);
    }

    // ── State: save and partition ─────────────────────────────────────────────────

    [Fact]
    public void Module_and_drill_state_survives_a_flight_save_and_a_pre_208_save_keyed_by_part_id_loads_as_module_zero()
    {
        var s = Session(Craft());
        Assert.Null(s.SetConverter(P, Isru, true, 0));
        Assert.Null(s.SetConverter(P, Isru, true, 1));
        Assert.Null(s.SetDrill(P, Drill, true));
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[0].ConverterStates!;
        Assert.True(loaded[Isru]);
        Assert.True(loaded[Isru + "#1"]);
        Assert.True(loaded[Drill + "#h0"]);
        Assert.Equal(3, loaded.Count);

        // Plan 195 wrote part id to true; module 0 is that key still.
        var old = Session(Craft());
        old.World.SetConverterStates(P, new Dictionary<string, bool> { [Isru] = true });
        var oldLoaded = SimWorld.FromFlightSave(old.World.ToFlightSaveText(), old.World.Bodies);
        old.World.SetConverterStates(P, oldLoaded.Vessels[0].ConverterStates);
        Assert.True(oldLoaded.Vessels[0].ConverterStates![Isru]);
        Assert.True(old.IsConverterOn(P, Isru));
        Assert.True(old.IsConverterOn(P, Isru, 0));
        Assert.False(old.IsConverterOn(P, Isru, 1));
        SetAmount(old, "Ore", 50);
        Run(old, 1.0);
        Assert.Equal(IsruLf, Amount(old, "LiquidFuel"), 6);
    }

    [Fact]
    public void A_split_keeps_each_switch_with_the_part_that_owns_it()
    {
        var s = Session(SplitCraft);
        Assert.Null(s.SetConverter(P, "demo.isru_4", true, 1));
        Assert.Null(s.SetDrill(P, "demo.drill_7", true));
        Assert.Null(s.ExecuteAction(P, "demo.decoupler_5", DemoFreePlaySession.ActionDecoupleHere));
        Assert.Equal(2, s.VesselCount);

        var primary = s.World.Vessels[P].ConverterStates!;
        var debris = s.World.Vessels[1].ConverterStates!;
        Assert.True(primary["demo.isru_4#1"]);
        Assert.False(primary.ContainsKey("demo.drill_7#h0"));
        Assert.True(debris["demo.drill_7#h0"]);
        Assert.False(debris.ContainsKey("demo.isru_4#1"));
    }

    [Fact]
    public void The_converter_key_names_its_owner()
    {
        Assert.Equal("a_1", ConverterKey.Converter("a_1", 0));
        Assert.Equal("a_1#2", ConverterKey.Converter("a_1", 2));
        Assert.Equal("a_1#h0", ConverterKey.Harvester("a_1", 0));
        Assert.Equal("a_1", ConverterKey.PartOf("a_1#h0"));
        Assert.Equal("a_1", ConverterKey.PartOf("a_1"));
        Assert.Equal("#2", ConverterKey.SuffixOf("a_1#2"));
    }

    // ── The craft reader ──────────────────────────────────────────────────────────

    [Fact]
    public void The_craft_reader_keys_each_converter_block_by_its_position_and_drills_as_harvesters()
    {
        var module = (string name, string on) => $"MODULE\n{{\nname = {name}\nIsActivated = {on}\n}}\n";
        var text = Craft(module("ModuleResourceHarvester", "True"),
            module("ModuleResourceConverter", "False") + module("ModuleResourceConverter", "True"));
        var states = CraftDeployStates.ReadConverterStates(Periapsis.Data.Craft.CraftDocument.Parse(text));
        Assert.Equal(2, states.Count);
        Assert.True(states[Drill + "#h0"]);
        Assert.True(states[Isru + "#1"]);
    }

    // ── Plan 684: the field at the vessel's position, the threshold, the difficulty ────────────────────

    [Fact]
    public void A_drill_below_its_threshold_makes_nothing_and_says_so_plan684()
    {
        // MiniDrill HarvestThreshold 0.025; a flat 1 % ground is below it.
        var poor = Session(Craft(), abundance: ResourceAbundanceTable.Create("Ore", (1, 1)));
        DeployAndStart(poor);
        var before = poor.Messages.Count;
        Run(poor, 2.0);
        Assert.Equal(0.0, Amount(poor, "Ore"), 12);
        var status = poor.GetDrillStatus(P, Drill)!.Value;
        Assert.Equal(0.01, status.Abundance, 9);
        Assert.Equal(MiniDrillThreshold, status.HarvestThreshold, 12);
        Assert.Contains("insufficient abundance - need at least 2.5%", PartWindowModel.DrillText(status));

        // Switching it on again posts the message (the install's text with 2.5 in it).
        Assert.Null(poor.ExecuteAction(P, Drill, DemoFreePlaySession.ActionToggleDrill)); // off
        Assert.Null(poor.ExecuteAction(P, Drill, DemoFreePlaySession.ActionToggleDrill)); // on
        Assert.True(poor.Messages.Count > before);
        Assert.Contains("2.5%", poor.Messages.NewestFirst()[0].Body);

        // 3 % is above it: ore comes at efficiency x abundance.
        var rich = Session(Craft(), abundance: ResourceAbundanceTable.Create("Ore", (3, 3)));
        DeployAndStart(rich);
        Run(rich, 1.0);
        Assert.Equal(MiniDrillEfficiency * 0.03 * SpecialistBonus.StockBase, Amount(rich, "Ore"), 6); // no engineer aboard: m = 5 % (plan 1383)
    }

    [Fact]
    public void The_difficulty_multiplier_scales_the_abundance_a_drill_finds_plan684()
    {
        var s = Session(Craft());
        Assert.Equal(StockAbundance, s.GetDrillStatus(P, Drill)!.Value.Abundance, 9);
        s.Difficulty = new Periapsis.Sim.Career.GameDifficulty { ResourceAbundance = 2.0 };
        Assert.Equal(StockAbundance * 2.0, s.GetDrillStatus(P, Drill)!.Value.Abundance, 9);
        s.Difficulty = new Periapsis.Sim.Career.GameDifficulty { ResourceAbundance = 0.0 };
        Assert.Equal(0.0, s.GetDrillStatus(P, Drill)!.Value.Abundance, 12);
    }

    [Fact]
    public void A_drill_reads_the_seeded_field_where_it_sits_plan684()
    {
        var table = ResourceAbundanceTable.Create("Ore", (1, 15));
        var a = Session(Craft(), abundance: table);
        a.SetResourceSeed(111);
        var b = Session(Craft(), abundance: table);
        b.SetResourceSeed(111);
        var c = Session(Craft(), abundance: table);
        c.SetResourceSeed(222);
        var va = a.GetDrillStatus(P, Drill)!.Value.Abundance;
        Assert.Equal(va, b.GetDrillStatus(P, Drill)!.Value.Abundance, 12); // same seed, same place, same value
        Assert.InRange(va, 0.01, 0.15);
        Assert.NotEqual(va, c.GetDrillStatus(P, Drill)!.Value.Abundance, 9); // another game, another field
    }
}
