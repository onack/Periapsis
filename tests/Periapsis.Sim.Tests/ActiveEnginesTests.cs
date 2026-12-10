// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Phase A tests for plan 046: only activated engines burn.
/// Tests the ActiveEngines helper.
/// </summary>
public class ActiveEnginesTests
{
    private const string EnginePartsConfig = """
        PART
        {
            name = engineA
            title = Test Engine A
            category = Engine
            mass = 0.001
            MODULE
            {
                name = ModuleEngines
                maxThrust = 250
                atmosphereCurve
                {
                    key = 0 350
                    key = 1 280
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1.0
                }
            }
        }

        PART
        {
            name = engineB
            title = Test Engine B
            category = Engine
            mass = 0.001
            MODULE
            {
                name = ModuleEngines
                maxThrust = 100
                atmosphereCurve
                {
                    key = 0 250
                    key = 1 200
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 0.9
                }
                PROPELLANT
                {
                    name = Oxidizer
                    ratio = 1.1
                }
            }
        }

        PART
        {
            name = demoEng
            title = Demo Engine
            category = Engine
            mass = 0.001
            MODULE
            {
                name = demo.engine
                resource = LiquidFuel
                isp = 250
                massFlow = 0.025
            }
        }

        PART
        {
            name = fuelTank
            title = Test Tank
            category = FuelTank
            mass = 0.002
        }
        """;

    private static PartCatalogue MakeCatalogue() => PartCatalogue.FromText(EnginePartsConfig);

    [Fact]
    public void BuildThruster_null_when_no_activated_parts()
    {
        var catalogue = MakeCatalogue();
        var parts = new[]
        {
            new CraftAssemblyPart("eng1", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0),
        };
        var activated = new HashSet<string>(StringComparer.Ordinal);

        var thruster = ActiveEngines.BuildThruster(parts, activated, catalogue.ByName);
        Assert.Null(thruster);
    }

    [Fact]
    public void BuildThruster_single_stock_engine()
    {
        var catalogue = MakeCatalogue();
        var parts = new[]
        {
            new CraftAssemblyPart("eng1", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0),
        };
        var activated = new HashSet<string>(StringComparer.Ordinal) { "eng1" };

        var thruster = ActiveEngines.BuildThruster(parts, activated, catalogue.ByName);
        Assert.NotNull(thruster);
        Assert.Equal("LiquidFuel", thruster!.PropellantName);
        // Thrust = 250 kN = 250000 N
        Assert.Equal(250_000, thruster.ThrustForceNewtons, precision: 0);
        // Isp = 350 s
        Assert.Equal(350, thruster.SpecificImpulseSeconds, precision: 1);

        // Two identical engines: 2 x 250 kN = 500 kN, with the same Isp.
        var pair = new[]
        {
            new CraftAssemblyPart("eng1", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 1),
            new CraftAssemblyPart("eng2", "engineA", new Pose(new Vec3(0, -2, 0), Quat.Identity), 1.0, Stage: 1),
        };
        var both = ActiveEngines.BuildThruster(pair, new HashSet<string>(StringComparer.Ordinal) { "eng1", "eng2" }, catalogue.ByName);
        Assert.NotNull(both);
        Assert.Equal(500_000, both!.ThrustForceNewtons, precision: 0);
        Assert.Equal(350, both.SpecificImpulseSeconds, precision: 1);
    }

    [Fact]
    public void BuildThruster_mixed_engines_combine_and_non_activated_engines_are_ignored()
    {
        var catalogue = MakeCatalogue();
        var parts = new[]
        {
            new CraftAssemblyPart("eng1", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 1),
            new CraftAssemblyPart("eng2", "engineB", new Pose(new Vec3(0, -2, 0), Quat.Identity), 1.0, Stage: 1),
        };
        var activated = new HashSet<string>(StringComparer.Ordinal) { "eng1", "eng2" };

        var thruster = ActiveEngines.BuildThruster(parts, activated, catalogue.ByName);
        Assert.NotNull(thruster);
        // Total thrust = 250 + 100 = 350 kN
        Assert.Equal(350_000, thruster!.ThrustForceNewtons, precision: 0);
        // Combined Isp = F / (Σṁ · g₀) — must be between the two individual Isps
        Assert.True(thruster.SpecificImpulseSeconds > 250 && thruster.SpecificImpulseSeconds < 350,
            $"Combined Isp {thruster.SpecificImpulseSeconds} should be between 250 and 350");

        // Only eng1 activated: only its 250 kN burns.
        var onlyFirst = ActiveEngines.BuildThruster(parts, new HashSet<string>(StringComparer.Ordinal) { "eng1" }, catalogue.ByName);
        Assert.NotNull(onlyFirst);
        Assert.Equal(250_000, onlyFirst!.ThrustForceNewtons, precision: 0);
    }

    [Fact]
    public void BuildThruster_demo_engine()
    {
        var catalogue = MakeCatalogue();
        var parts = new[]
        {
            new CraftAssemblyPart("eng1", "demoEng", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0),
        };
        var activated = new HashSet<string>(StringComparer.Ordinal) { "eng1" };

        var thruster = ActiveEngines.BuildThruster(parts, activated, catalogue.ByName);
        Assert.NotNull(thruster);
        Assert.Equal("LiquidFuel", thruster!.PropellantName);
        Assert.Equal(250, thruster.SpecificImpulseSeconds, precision: 1);
        Assert.Equal(0.025, thruster.PropellantMassFlowKgPerSec, precision: 6);
    }

    [Fact]
    public void AnyEngineHasValidStage_is_true_only_when_an_engine_has_a_stage()
    {
        var catalogue = MakeCatalogue();
        var staged = new[]
        {
            new CraftAssemblyPart("eng1", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 1),
        };
        Assert.True(ActiveEngines.AnyEngineHasValidStage(staged, catalogue.ByName));

        var unstaged = new[]
        {
            new CraftAssemblyPart("eng1", "demoEng", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: null),
        };
        Assert.False(ActiveEngines.AnyEngineHasValidStage(unstaged, catalogue.ByName));
    }

    [Fact]
    public void CollectAllEnginePartIds_finds_all_engines()
    {
        var catalogue = MakeCatalogue();
        var parts = new[]
        {
            new CraftAssemblyPart("eng1", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: null),
            new CraftAssemblyPart("tank1", "fuelTank", new Pose(new Vec3(0, 2, 0), Quat.Identity), 2.0, Stage: null),
            new CraftAssemblyPart("eng2", "engineB", new Pose(new Vec3(0, -2, 0), Quat.Identity), 1.0, Stage: null),
        };

        var ids = ActiveEngines.CollectAllEnginePartIds(parts, catalogue.ByName);
        Assert.Equal(2, ids.Count);
        Assert.Contains("eng1", ids);
        Assert.Contains("eng2", ids);
    }

    // ---- Phase B: feed sections -------------------------------------------------------------
    //
    // Two-stage stack, root first:  pod → tankU → engU(stage 0) → dec → tankL → engL(stage 1).
    // The decoupler cuts the edge dec→engU, so the sections are {pod, tankU, engU} and
    // {dec, tankL, engL}. tankU and tankL each own a LiquidFuel AND an Oxidizer tank.

    private static readonly HashSet<string> Decouplers = new(StringComparer.Ordinal) { "dec" };
    private static readonly ResourceDefinition Lf = ResourceDefinition.Create("LiquidFuel", 5.0);
    private static readonly ResourceDefinition Ox = ResourceDefinition.Create("Oxidizer", 5.0);

    private static CraftAssemblyPart[] TwoStageStack() => new[]
    {
        new CraftAssemblyPart("pod", "fuelTank", new Pose(Vec3.Zero, Quat.Identity), 1.0),
        new CraftAssemblyPart("tankU", "fuelTank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "pod"),
        new CraftAssemblyPart("engU", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, ParentInstanceId: "tankU"),
        new CraftAssemblyPart("dec", "dec", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, ParentInstanceId: "engU"),
        new CraftAssemblyPart("tankL", "fuelTank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "dec"),
        new CraftAssemblyPart("engL", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 1, ParentInstanceId: "tankL"),
    };

    private static ResourceInventory TwoStageInventory(double upperFuel, double lowerFuel) => new(1000, new[]
    {
        ResourceTank.Create(Lf, upperFuel, 100, ownerPartInstanceId: "tankU"),  // 0
        ResourceTank.Create(Ox, 100, 100, ownerPartInstanceId: "tankU"),        // 1
        ResourceTank.Create(Lf, lowerFuel, 100, ownerPartInstanceId: "tankL"),  // 2
        ResourceTank.Create(Ox, 100, 100, ownerPartInstanceId: "tankL"),        // 3
    });

    [Fact]
    public void Feed_includes_every_tank_a_part_owns_and_only_its_own_section()
    {
        // Regression: owner → tank was a single-valued map, so each part kept only its LAST tank.
        var groups = ActiveEngines.BuildThrusterGroups(
            TwoStageStack(), new HashSet<string>(StringComparer.Ordinal) { "engL" },
            MakeCatalogue().ByName, Decouplers, TwoStageInventory(100, 100));

        var g = Assert.Single(groups);
        Assert.Equal(new[] { 2, 3 }, g.FeedTankIndices.OrderBy(i => i));
    }

    [Fact]
    public void Section_that_owns_no_tanks_stays_dry_instead_of_reaching_the_whole_vessel()
    {
        var parts = TwoStageStack();
        var inv = new ResourceInventory(1000, new[] { ResourceTank.Create(Lf, 100, 100, ownerPartInstanceId: "tankU") });

        var groups = ActiveEngines.BuildThrusterGroups(
            parts, new HashSet<string>(StringComparer.Ordinal) { "engL" }, MakeCatalogue().ByName, Decouplers, inv);

        Assert.Empty(Assert.Single(groups).FeedTankIndices);
        Assert.Empty(ActiveEngines.LiveGroups(groups, inv));
    }

    [Fact]
    public void Dry_section_drops_out_and_the_other_section_keeps_burning()
    {
        // Regression: t_fire was the minimum over ALL groups, so one dry section stalled every engine.
        var parts = TwoStageStack();
        var catalogue = MakeCatalogue().ByName;
        var both = new HashSet<string>(StringComparer.Ordinal) { "engU", "engL" };
        var inv = TwoStageInventory(upperFuel: 0, lowerFuel: 100);
        var groups = ActiveEngines.BuildThrusterGroups(parts, both, catalogue, Decouplers, inv);
        Assert.Equal(2, groups.Count);
        var combined = ActiveEngines.BuildThruster(parts, both, catalogue)!;
        var oneEngine = ActiveEngines.BuildThruster(
            parts, new HashSet<string>(StringComparer.Ordinal) { "engL" }, catalogue)!;

        var state = new PhysicsState(1, new Vec3(1e7, 0, 0), Vec3.Zero, 0, inv.TotalMassKg);
        const double dt = 0.01;
        var (after, invAfter, _) = PoweredPhysics.Step(
            state, inv, mu: 0, deltaTime: dt, thruster: combined, firing: true,
            thrustDirectionOverride: Vec3.UnitX, thrusterGroups: groups);

        // Only the lower engine's thrust is applied, not zero and not both engines' worth.
        var expectedDv = oneEngine.ThrustForceNewtons / inv.TotalMassKg * dt;
        Assert.True(System.Math.Abs(after.Velocity.X - expectedDv) < expectedDv * 1e-3,
            $"dv {after.Velocity.X} vs expected {expectedDv}");
        Assert.True(invAfter.Tanks[2].Amount < 100);                       // lower drains
        Assert.True(System.Math.Abs(invAfter.Tanks[0].Amount) < 1e-12);    // upper untouched (empty)
    }

    [Fact]
    public void StageStatuses_report_each_stage_with_its_own_section_fuel()
    {
        var parts = TwoStageStack();
        var inv = TwoStageInventory(upperFuel: 100, lowerFuel: 25);
        var activated = new HashSet<string>(StringComparer.Ordinal) { "engL" };
        var burning = new HashSet<string>(StringComparer.Ordinal) { "engL" };

        var rows = ActiveEngines.StageStatuses(parts, activated, burning, MakeCatalogue().ByName, Decouplers, inv);

        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows[0].Stage);                        // fires first → listed first
        Assert.Equal(1, rows[0].BurningCount);
        Assert.True(System.Math.Abs(rows[0].FuelFraction - 0.25) < 1e-9);
        Assert.Equal(0, rows[1].Stage);
        Assert.Equal(0, rows[1].ActivatedCount);
        Assert.True(System.Math.Abs(rows[1].FuelFraction - 1.0) < 1e-9);
    }
}
