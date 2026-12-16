// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 085: a stage row's <c>FuelFraction</c> covers the tank group that drops next, while
/// <c>FeedFuelFraction</c> covers the whole feed set and decides the dry engine icon.
/// </summary>
public class StageStackFuelFractionTests
{
    private const string PartsText = """
        PART
        {
            name = eng
            title = Test Engine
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
            name = tank
            title = Test Tank
            category = FuelTank
            mass = 0.002
        }
        """;

    private static readonly ResourceDefinition Lf = ResourceDefinition.Create("LiquidFuel", 5.0);

    // One engine (stage 1) under a tank part that owns two LiquidFuel tanks with different tank stages.
    private static IReadOnlyList<StageStackRow> Build(double topStageFuel, double lowerStageFuel, out ResourceInventory inv, string? partsText = null)
    {
        var parts = new[]
        {
            new CraftAssemblyPart("pod", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0),
            new CraftAssemblyPart("tankA", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "pod"),
            new CraftAssemblyPart("engA", "eng", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 1, ParentInstanceId: "tankA"),
        };
        inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, topStageFuel, 100, stage: 6, ownerPartInstanceId: "tankA"),
            ResourceTank.Create(Lf, lowerStageFuel, 100, stage: 3, ownerPartInstanceId: "tankA"),
        });
        var set = new HashSet<string>(StringComparer.Ordinal) { "engA" };
        return StageStack.BuildStageStack(
            parts, set, burningPartIds: null, PartCatalogue.FromText(partsText ?? PartsText).ByName,
            decouplerPartNames: new HashSet<string>(StringComparer.Ordinal),
            parachutePartNames: new HashSet<string>(StringComparer.Ordinal),
            inv, nextStageToFire: 1);
    }

    [Fact]
    public void Row_fuel_covers_the_top_tank_stage_and_feed_fuel_covers_both()
    {
        var rows = Build(topStageFuel: 50, lowerStageFuel: 100, out _);

        var row = Assert.Single(rows);
        Assert.Equal(0.5, row.FuelFraction, precision: 9);
        Assert.Equal(0.75, row.FeedFuelFraction, precision: 9);
    }

    [Fact]
    public void Empty_top_group_zeroes_the_bar_but_the_engine_icon_is_not_dry_while_the_lower_stage_has_fuel()
    {
        var rows = Build(topStageFuel: 0, lowerStageFuel: 100, out _);

        var row = Assert.Single(rows);
        Assert.True(System.Math.Abs(row.FuelFraction) < 1e-12);
        Assert.Equal(0.5, row.FeedFuelFraction, precision: 9);
        var engine = Assert.Single(row.IconGroups);
        Assert.Equal(EngineIconState.FiredIdle, engine.EngineState);
    }

    // Plan 2373 B: a flamed-out hosted engine reports a max thrust of 0, which gave it no thruster group and so no feed: its stage read 0 with the tank full.
    private static readonly string FlamedOutPartsText = PartsText.Replace("maxThrust = 250", "maxThrust = 0", StringComparison.Ordinal);

    [Fact]
    public void Flamed_out_engine_with_a_full_tank_reads_a_full_bar_and_is_not_dry()
    {
        var rows = Build(topStageFuel: 100, lowerStageFuel: 100, out _, FlamedOutPartsText);

        var row = Assert.Single(rows);
        Assert.Equal(1.0, row.FuelFraction, precision: 9);
        Assert.Equal(1.0, row.FeedFuelFraction, precision: 9);
        Assert.NotEqual(EngineIconState.Dry, Assert.Single(row.IconGroups).EngineState);
    }

    [Fact]
    public void Flamed_out_engine_with_half_its_fuel_reads_half_the_bar()
    {
        var rows = Build(topStageFuel: 50, lowerStageFuel: 50, out _, FlamedOutPartsText);

        var row = Assert.Single(rows);
        Assert.Equal(0.5, row.FuelFraction, precision: 9);
        Assert.Equal(0.5, row.FeedFuelFraction, precision: 9);
    }

    [Fact]
    public void Engine_icon_is_dry_only_when_the_whole_feed_set_is_empty()
    {
        var rows = Build(topStageFuel: 0, lowerStageFuel: 0, out _);

        var row = Assert.Single(rows);
        Assert.True(System.Math.Abs(row.FuelFraction) < 1e-12);
        Assert.True(System.Math.Abs(row.FeedFuelFraction) < 1e-12);
        Assert.Equal(EngineIconState.Dry, Assert.Single(row.IconGroups).EngineState);
    }
}
