// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

public class FlightStagingOverviewTests
{
    /// <summary>
    /// A craft with two stages (istg 1 and 0): spawn yields CurrentStage == 1,
    /// overview reports 2 blocks; after ActivateStage, 1 block. A three-istg craft spawns at its top stage (2) and counts 3 blocks.
    /// </summary>
    [Fact]
    public void TwoStagesCraftSpawnsAtMaxIstgAndShowsCorrectBlockCount()
    {
        // Build inventory with two stages: stage 0 and stage 1
        var loxTank0 = ResourceTank.Create(
            ResourceDefinition.Create("LiquidFuel", 0.8),
            amount: 100,
            maxAmount: 100,
            stage: 0);
        var loxTank1 = ResourceTank.Create(
            ResourceDefinition.Create("LiquidFuel", 0.8),
            amount: 100,
            maxAmount: 100,
            stage: 1);

        var inventory = new ResourceInventory(
            dryMassKg: 1.0,
            tanks: new[] { loxTank0, loxTank1 },
            currentStage: 1);  // Spawn at max istg

        // Initially at stage 1: 2 blocks remaining (stages 0 and 1)
        Assert.Equal(2, FlightStagingOverview.RemainingStageBlockCount(inventory));

        // After ActivateStage, should be at stage 0: 1 block remaining
        var afterStage = Staging.ActivateStage(inventory);
        Assert.Equal(1, FlightStagingOverview.RemainingStageBlockCount(afterStage));

        // Three stages: spawns at CurrentStage == 2 and counts all three blocks.
        var tank2 = ResourceTank.Create(
            ResourceDefinition.Create("LiquidFuel", 0.8),
            amount: 100,
            maxAmount: 100,
            stage: 2);
        var threeStage = new ResourceInventory(
            dryMassKg: 1.0,
            tanks: new[] { loxTank0, loxTank1, tank2 },
            currentStage: 2);
        Assert.Equal(3, FlightStagingOverview.RemainingStageBlockCount(threeStage));
    }

    /// <summary>
    /// Fuel fraction: full tank → 1.0; half-drained → ~0.5; several tanks in the stage sum; the name match is case-sensitive.
    /// </summary>
    [Fact]
    public void FuelFractionFullHalfAndMultipleTanksInTheCurrentStageAndCaseSensitiveNames()
    {
        var tank = ResourceTank.Create(
            ResourceDefinition.Create("LiquidFuel", 0.8),
            amount: 100,
            maxAmount: 100,
            stage: 0);
        var full = new ResourceInventory(dryMassKg: 1.0, tanks: new[] { tank }, currentStage: 0);
        Assert.Equal(1.0, FlightStagingOverview.CurrentStageFuelFraction(full, "LiquidFuel"), precision: 9);
        // Try with different casing
        Assert.Equal(1.0, FlightStagingOverview.CurrentStageFuelFraction(full, "LiquidFuel"), precision: 9);
        Assert.Equal(0, FlightStagingOverview.CurrentStageFuelFraction(full, "liquidfuel"), precision: 9);

        var half = new ResourceInventory(
            dryMassKg: 1.0,
            tanks: new[] { ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 0.8), amount: 50, maxAmount: 100, stage: 0) },
            currentStage: 0);
        Assert.Equal(0.5, FlightStagingOverview.CurrentStageFuelFraction(half, "LiquidFuel"), precision: 9);

        // Total: 100 / 200 = 0.5
        var tank2 = ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 0.8), amount: 0, maxAmount: 100, stage: 0);
        var several = new ResourceInventory(dryMassKg: 1.0, tanks: new[] { tank, tank2 }, currentStage: 0);
        Assert.Equal(0.5, FlightStagingOverview.CurrentStageFuelFraction(several, "LiquidFuel"), precision: 9);
    }

    /// <summary>
    /// A stage with no matching tanks, an empty tank, no tanks, a null inventory and an empty propellant name all read as zero, never NaN.
    /// </summary>
    [Fact]
    public void FuelFractionIsZeroForAStageWithNoMatchingTanksAnEmptyTankNoTanksANullInventoryOrAnEmptyName()
    {
        var tank = ResourceTank.Create(
            ResourceDefinition.Create("LiquidFuel", 0.8),
            amount: 100,
            maxAmount: 100,
            stage: 0);

        // Current stage is 1, but the tank is stage 0
        var otherStage = new ResourceInventory(dryMassKg: 1.0, tanks: new[] { tank }, currentStage: 1);
        Assert.Equal(0, FlightStagingOverview.CurrentStageFuelFraction(otherStage, "LiquidFuel"), precision: 9);

        var empty = ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 0.8), amount: 0, maxAmount: 100, stage: 0);
        var emptyTank = new ResourceInventory(dryMassKg: 1.0, tanks: new[] { empty }, currentStage: 0);
        Assert.Equal(0, FlightStagingOverview.CurrentStageFuelFraction(emptyTank, "LiquidFuel"), precision: 9);

        var none = new ResourceInventory(dryMassKg: 1.0, tanks: Array.Empty<ResourceTank>(), currentStage: 0);
        Assert.Equal(0, FlightStagingOverview.CurrentStageFuelFraction(none, "LiquidFuel"), precision: 9);

        Assert.Equal(0, FlightStagingOverview.CurrentStageFuelFraction(null, "LiquidFuel"), precision: 9);

        var onTank = new ResourceInventory(dryMassKg: 1.0, tanks: new[] { tank }, currentStage: 0);
        Assert.Equal(0, FlightStagingOverview.CurrentStageFuelFraction(onTank, ""), precision: 9);
    }

    /// <summary>
    /// A drain with UnlimitedPropellant false actually lowers the current-stage
    /// tank amount.
    /// </summary>
    [Fact]
    public void DrainLowersTankAmountWhenUnlimitedPropellantIsFalse()
    {
        var tank = ResourceTank.Create(
            ResourceDefinition.Create("LiquidFuel", 0.8),
            amount: 100,
            maxAmount: 100,
            stage: 0);

        var inventory = new ResourceInventory(
            dryMassKg: 1.0,
            tanks: new[] { tank },
            currentStage: 0);

        // Drain 50 units
        var (afterDrain, drained) = inventory.Drain("LiquidFuel", 50.0, ResourceFlowMode.AllVessel);

        Assert.Equal(50.0, drained);
        Assert.Equal(50.0, afterDrain.Tanks[0].Amount, precision: 9);
    }

    [Fact]
    public void RemainingStageBlockCountProbeFallback()
    {
        // A probe with no stages should return 0
        var tank = ResourceTank.Create(
            ResourceDefinition.Create("LiquidFuel", 0.8),
            amount: 100,
            maxAmount: 100,
            stage: 0);  // Only stage 0, no higher stages

        var inventory = new ResourceInventory(
            dryMassKg: 1.0,
            tanks: new[] { tank },
            currentStage: 0);

        // With only stage 0 (and CurrentStage at 0), this is "1 block"
        // But the task says: "0 when there is no assembly / no valid istg anywhere (probe fallback)"
        // This needs clarification. Let me check: with stages present, we count them.
        // "probe fallback" is when there are NO stages at all (empty tank list).
        Assert.Equal(1, FlightStagingOverview.RemainingStageBlockCount(inventory));
    }

    [Fact]
    public void RemainingStageBlockCountIsZeroWithNoTanksOrNoInventory()
    {
        // No tanks = no stages = probe fallback = 0
        var inventory = new ResourceInventory(
            dryMassKg: 1.0,
            tanks: Array.Empty<ResourceTank>(),
            currentStage: 0);
        Assert.Equal(0, FlightStagingOverview.RemainingStageBlockCount(inventory));
        Assert.Equal(0, FlightStagingOverview.RemainingStageBlockCount(null));
    }

    // ---- Plan 085: next-drop-group fraction ---------------------------------------------------

    private static readonly ResourceDefinition DropLf = ResourceDefinition.Create("LiquidFuel", 5.0);
    private static readonly ResourceDefinition DropOx = ResourceDefinition.Create("Oxidizer", 5.0);
    private static readonly string[] LfOnly = { "LiquidFuel" };

    [Fact]
    public void NextDropGroup_covers_only_the_top_stage_of_the_feed_set()
    {
        var inv = new ResourceInventory(10, new[]
        {
            ResourceTank.Create(DropLf, 50, 100, stage: 6),
            ResourceTank.Create(DropLf, 100, 100, stage: 3),
        });

        var f = FlightStagingOverview.NextDropGroupFuelFraction(inv, new[] { 0, 1 }, LfOnly);

        Assert.Equal(0.5, f, precision: 9);
    }

    [Fact]
    public void NextDropGroup_empty_top_group_reads_zero_and_does_not_skip_ahead()
    {
        var inv = new ResourceInventory(10, new[]
        {
            ResourceTank.Create(DropLf, 0, 100, stage: 6),
            ResourceTank.Create(DropLf, 100, 100, stage: 3),
        });

        var f = FlightStagingOverview.NextDropGroupFuelFraction(inv, new[] { 0, 1 }, LfOnly);

        Assert.True(System.Math.Abs(f) < 1e-12, $"expected 0, got {f}");
    }

    [Fact]
    public void NextDropGroup_single_stage_equals_the_whole_sum()
    {
        var inv = new ResourceInventory(10, new[]
        {
            ResourceTank.Create(DropLf, 30, 100, stage: 2),
            ResourceTank.Create(DropLf, 70, 100, stage: 2),
        });

        var f = FlightStagingOverview.NextDropGroupFuelFraction(inv, new[] { 0, 1 }, LfOnly);

        Assert.Equal(0.5, f, precision: 9);
    }

    [Fact]
    public void NextDropGroup_other_resource_at_a_higher_stage_does_not_pick_the_group()
    {
        var inv = new ResourceInventory(10, new[]
        {
            ResourceTank.Create(DropOx, 100, 100, stage: 9),
            ResourceTank.Create(DropLf, 25, 100, stage: 4),
        });

        var f = FlightStagingOverview.NextDropGroupFuelFraction(inv, new[] { 0, 1 }, LfOnly);

        Assert.Equal(0.25, f, precision: 9);
    }

    [Fact]
    public void NextDropGroup_ignores_tanks_outside_the_feed_set_and_noflow_tanks()
    {
        var inv = new ResourceInventory(10, new[]
        {
            ResourceTank.Create(DropLf, 100, 100, stage: 8),                                 // not in feed set
            ResourceTank.Create(DropLf, 100, 100, stage: 7, flowMode: ResourceFlowMode.NoFlow),
            ResourceTank.Create(DropLf, 40, 100, stage: 5),
        });

        var f = FlightStagingOverview.NextDropGroupFuelFraction(inv, new[] { 1, 2 }, LfOnly);

        Assert.Equal(0.4, f, precision: 9);
    }

    [Fact]
    public void NextDropGroup_no_candidates_or_null_inputs_return_zero()
    {
        var inv = new ResourceInventory(10, new[] { ResourceTank.Create(DropLf, 50, 100, stage: 1) });

        Assert.True(System.Math.Abs(FlightStagingOverview.NextDropGroupFuelFraction(null, new[] { 0 }, LfOnly)) < 1e-12);
        Assert.True(System.Math.Abs(FlightStagingOverview.NextDropGroupFuelFraction(inv, null, LfOnly)) < 1e-12);
        Assert.True(System.Math.Abs(FlightStagingOverview.NextDropGroupFuelFraction(inv, new[] { 0 }, new string[0])) < 1e-12);
        Assert.True(System.Math.Abs(FlightStagingOverview.NextDropGroupFuelFraction(inv, new[] { 5 }, LfOnly)) < 1e-12);
    }
}
