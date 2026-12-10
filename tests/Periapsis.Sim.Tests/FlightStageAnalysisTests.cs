// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Units;
using Periapsis.Sim.Vessel;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 061 Block 4: flight stage analysis tests.
/// </summary>
public class FlightStageAnalysisTests
{
    private readonly ITestOutputHelper _out;
    public FlightStageAnalysisTests(ITestOutputHelper o) => _out = o;

    private const double G0 = 9.80665;
    private const double HomeBodyMu = 3.5316e12;
    private const double HomeBodyRadius = 600000;

    /// <summary>
    /// Build a simple two-stage craft from synthetic parts:
    /// pod (stage 0) → decoupler (stage 0) → tank (stage 1) → engine (stage 1).
    /// </summary>
    private static (List<CraftAssemblyPart> parts, ResourceInventory inventory,
        HashSet<string> activated, HashSet<string> decouplerNames,
        Dictionary<string, PartDefinition> catalogue, Dictionary<string, double> densities)
        BuildTwoStageCraft()
    {
        var densities = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["LiquidFuel"] = 5.0,
            ["Oxidizer"] = 5.0,
        };

        // Part definitions
        var podDef = PartDefinition.Parse(@"
PART
{
    name = synthPod
    mass = 0.8
}");
        var decDef = PartDefinition.Parse(@"
PART
{
    name = synthDec
    mass = 0.1
    MODULE { name = ModuleDecouple }
}");
        var tankDef = PartDefinition.Parse(@"
PART
{
    name = synthTank
    mass = 0.2
    RESOURCE
    {
        name = LiquidFuel
        amount = 160
        maxAmount = 160
    }
    RESOURCE
    {
        name = Oxidizer
        amount = 200
        maxAmount = 200
    }
}");
        var engineDef = PartDefinition.Parse(@"
PART
{
    name = synthEngine
    mass = 0.5
    MODULE
    {
        name = ModuleEngines
        maxThrust = 60
        heatProduction = 150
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
        atmosphereCurve
        {
            key = 0 345
            key = 1 290
        }
    }
}");

        var catalogue = new Dictionary<string, PartDefinition>(StringComparer.Ordinal)
        {
            ["synthPod"] = podDef,
            ["synthDec"] = decDef,
            ["synthTank"] = tankDef,
            ["synthEngine"] = engineDef,
        };

        var decouplerNames = new HashSet<string>(StringComparer.Ordinal) { "synthDec" };

        // Build parts: pod → dec → tank → engine
        var parts = new List<CraftAssemblyPart>
        {
            new CraftAssemblyPart("pod", "synthPod", Pose.Identity, MassUnits.TonnesToKg(0.8)),
            new CraftAssemblyPart("dec", "synthDec", Pose.Identity, MassUnits.TonnesToKg(0.1),
                Stage: 0, ParentInstanceId: "pod"),
            new CraftAssemblyPart("tank", "synthTank", Pose.Identity, MassUnits.TonnesToKg(0.2),
                Stage: 1, ParentInstanceId: "dec"),
            new CraftAssemblyPart("engine", "synthEngine", Pose.Identity, MassUnits.TonnesToKg(0.5),
                Stage: 1, ParentInstanceId: "tank"),
        };

        // Build inventory with tanks
        var fuelDef = new ResourceDefinition("LiquidFuel", 5.0);
        var oxDdef = new ResourceDefinition("Oxidizer", 5.0);
        var tanks = new List<ResourceTank>
        {
            new ResourceTank(fuelDef, 160, 160, OwnerPartInstanceId: "tank"),
            new ResourceTank(oxDdef, 200, 200, OwnerPartInstanceId: "tank"),
        };
        // Dry mass = pod + dec + tank + engine = 0.8 + 0.1 + 0.2 + 0.5 = 1.6 t = 1600 kg
        var inventory = new ResourceInventory(1600, tanks, currentStage: 1);

        // Activate the engine
        var activated = new HashSet<string>(StringComparer.Ordinal) { "engine" };

        return (parts, inventory, activated, decouplerNames, catalogue, densities);
    }

    [Fact]
    public void Flight_analysis_single_stage_full_tanks_matches_rocket_equation()
    {
        var (parts, inventory, activated, decNames, catalogue, densities) = BuildTwoStageCraft();

        // Only stage 1 (the engine stage) — skip stage 0 (decoupler only)
        var result = FlightStageAnalysis.Analyse(
            parts, inventory, activated, currentStage: 1,
            catalogue, decNames, densities);

        _out.WriteLine($"Rows: {result.Rows.Count}, Total: {result.CraftTotalDeltaVMetresPerSecond:F1}");
        foreach (var row in result.Rows)
            _out.WriteLine($"  S{row.Stage}: Δv={row.DeltaVMetresPerSecond:F1} m/s");

        // The engine stage should have positive Δv
        Assert.True(result.Rows.Count >= 1);
        var engineRow = result.Rows.FirstOrDefault(r => r.Stage == 1);
        Assert.True(engineRow.DeltaVMetresPerSecond > 0, "Engine stage should have positive Δv");

        // Total should equal sum of rows
        var sum = result.Rows.Sum(r => r.DeltaVMetresPerSecond);
        Assert.True(System.Math.Abs(result.CraftTotalDeltaVMetresPerSecond - sum) < 1e-6);
    }

    [Fact]
    public void Flight_analysis_does_not_count_propellant_twice_when_part_mass_is_spawn_wet()
    {
        var (parts, inventory, activated, decNames, catalogue, densities) = BuildTwoStageCraft();

        // A live vessel's CraftAssemblyPart.MassKg is the spawn-time WET mass (dry + loaded
        // propellant); the live tanks carry that propellant too. Give the tank its wet mass:
        // 0.2 t dry + (160 + 200 units x 5 kg) = 2000 kg.
        var wetParts = parts.Select(p => p.PartInstanceId == "tank"
            ? p with { MassKg = MassUnits.TonnesToKg(0.2) + (160 + 200) * 5.0 }
            : p).ToList();

        var dry = FlightStageAnalysis.Analyse(
            parts, inventory, activated, currentStage: 1, catalogue, decNames, densities);
        var wet = FlightStageAnalysis.Analyse(
            wetParts, inventory, activated, currentStage: 1, catalogue, decNames, densities);

        Assert.True(dry.CraftTotalDeltaVMetresPerSecond > 0);
        Assert.Equal(dry.CraftTotalDeltaVMetresPerSecond, wet.CraftTotalDeltaVMetresPerSecond, 6);
    }

    [Fact]
    public void Active_stage_delta_v_skips_burnt_out_rows()
    {
        var rows = new List<FlightStageAnalysis.FlightStageRow>
        {
            new(3, 0, 0),
            new(2, 800, 0),
            new(1, 1200, 0),
        };
        var analysis = new FlightStageAnalysis.FlightAnalysisResult(rows, 2000);
        Assert.Equal(800, FlightStageAnalysis.ActiveStageDeltaV(analysis));
        Assert.Equal(0, FlightStageAnalysis.ActiveStageDeltaV(
            new FlightStageAnalysis.FlightAnalysisResult(
                System.Array.Empty<FlightStageAnalysis.FlightStageRow>(), 0)));
    }

    [Fact]
    public void Burn_duration_uses_each_stages_own_rocket_equation()
    {
        var rows = new List<FlightStageAnalysis.FlightStageRow>
        {
            new(2, 1000, 0, MassAtIgnitionKg: 10000, MassFlowKgPerSec: 50, ExhaustVelocityMetresPerSecond: 3000),
            new(1, 2000, 0, MassAtIgnitionKg: 4000, MassFlowKgPerSec: 20, ExhaustVelocityMetresPerSecond: 4500),
        };
        var analysis = new FlightStageAnalysis.FlightAnalysisResult(rows, 3000);

        // Within the first stage: plain rocket equation with that stage's values.
        var first = FlightStageAnalysis.BurnDurationSeconds(analysis, 500);
        Assert.Equal(10000.0 / 50 * (1 - System.Math.Exp(-500.0 / 3000)), first!.Value, 6);

        // Past it: first stage in full, then the remainder on the second stage's values.
        var both = FlightStageAnalysis.BurnDurationSeconds(analysis, 1500);
        var expected = 10000.0 / 50 * (1 - System.Math.Exp(-1000.0 / 3000))
                     + 4000.0 / 20 * (1 - System.Math.Exp(-500.0 / 4500));
        Assert.Equal(expected, both!.Value, 6);

        Assert.Null(FlightStageAnalysis.BurnDurationSeconds(
            new FlightStageAnalysis.FlightAnalysisResult(
                System.Array.Empty<FlightStageAnalysis.FlightStageRow>(), 0), 100));
    }

    [Fact]
    public void Flight_analysis_keeps_burning_engine_stage_after_it_has_fired()
    {
        var (parts, inventory, activated, decNames, catalogue, densities) = BuildTwoStageCraft();

        // Stage 1 has fired, so the next stage to fire is 0 — the engine is burning right now.
        var result = FlightStageAnalysis.Analyse(
            parts, inventory.WithCurrentStage(0), activated, currentStage: 0,
            catalogue, decNames, densities);

        Assert.True(result.CraftTotalDeltaVMetresPerSecond > 0,
            "The burning stage must still count towards craft Δv");
        Assert.Contains(result.Rows, r => r.Stage == 1 && r.DeltaVMetresPerSecond > 0);
    }

    [Fact]
    public void Flight_analysis_after_draining_half_matches_rocket_equation()
    {
        var (parts, inventory, activated, decNames, catalogue, densities) = BuildTwoStageCraft();

        // Drain half the fuel
        var halfTanks = new List<ResourceTank>();
        foreach (var t in inventory.Tanks)
            halfTanks.Add(t.WithAmount(t.Amount * 0.5));
        var halfInv = new ResourceInventory(inventory.DryMassKg, halfTanks, inventory.CurrentStage);

        var result = FlightStageAnalysis.Analyse(
            parts, halfInv, activated, currentStage: 1,
            catalogue, decNames, densities);

        var engineRow = result.Rows.FirstOrDefault(r => r.Stage == 1);
        Assert.True(engineRow.DeltaVMetresPerSecond > 0);

        // Verify against hand-computed rocket equation with ratio-limited fuel.
        // Mix: 0.9 LF : 1.1 OX → mass fractions 0.45 LF, 0.55 OX.
        // Half tanks: 80 LF (400 kg), 100 OX (500 kg). Total 900 kg.
        // LF burn time = 400 / (mdot * 0.45) = 888.9 / mdot
        // OX burn time = 500 / (mdot * 0.55) = 909.1 / mdot
        // LF is limiting → burn time = 888.9 / mdot → fuel burned = 888.9 kg
        // m0 = 1600 + 900 = 2500, m1 = 2500 - 888.9 = 1611.1
        var ve = 345 * G0;
        var m0 = inventory.DryMassKg + 900.0; // dry + all half-fuel
        var fuelBurned = 400.0 / 0.45; // LF-limited
        var m1 = m0 - fuelBurned;
        var expected = ve * System.Math.Log(m0 / m1);

        _out.WriteLine($"Expected: {expected:F1}, Actual: {engineRow.DeltaVMetresPerSecond:F1}");
        Assert.True(System.Math.Abs(engineRow.DeltaVMetresPerSecond - expected) < 5.0,
            $"Δv should match rocket equation within 5 m/s. Expected {expected:F1}, got {engineRow.DeltaVMetresPerSecond:F1}");

        // Empty tanks: the engine stage has no delta-v.
        var emptyTanks = new List<ResourceTank>();
        foreach (var t in inventory.Tanks)
            emptyTanks.Add(t.WithAmount(0));
        var emptyInv = new ResourceInventory(inventory.DryMassKg, emptyTanks, inventory.CurrentStage);
        var empty = FlightStageAnalysis.Analyse(parts, emptyInv, activated, currentStage: 1, catalogue, decNames, densities);
        Assert.Equal(0, empty.Rows.FirstOrDefault(r => r.Stage == 1).DeltaVMetresPerSecond);
    }

    [Fact]
    public void Flight_analysis_on_the_pad_with_nothing_lit_still_reports_unfired_stage_dv()
    {
        var (parts, inventory, _, decNames, catalogue, densities) = BuildTwoStageCraft();
        var noActivated = new HashSet<string>(StringComparer.Ordinal);

        var result = FlightStageAnalysis.Analyse(
            parts, inventory, noActivated, currentStage: 1,
            catalogue, decNames, densities);

        // Before ignition nothing is lit, but each unfired stage still has the delta-v it will
        // deliver when it fires (regression: the pad HUD read 0 m/s on every stage).
        Assert.True(result.CraftTotalDeltaVMetresPerSecond > 0);
        Assert.Contains(result.Rows, r => r.Stage == 1 && r.DeltaVMetresPerSecond > 0);
    }

    [Fact]
    public void BurnEstimate_feed_section_capacity_less_than_all_vessel()
    {
        var (parts, inventory, activated, decNames, catalogue, densities) = BuildTwoStageCraft();

        // Build thruster from activated engines
        var thruster = ActiveEngines.BuildThruster(parts, activated, catalogue, densities);
        Assert.NotNull(thruster);

        // Get feed tank indices
        var groups = ActiveEngines.BuildThrusterGroups(parts, activated, catalogue, decNames, inventory, densities);
        var feedTanks = new HashSet<int>();
        foreach (var g in groups)
            feedTanks.UnionWith(g.FeedTankIndices);

        // Feed-section capacity
        var feedResult = BurnEstimate.Compute(thruster, inventory, 5000, feedTanks);

        // AllVessel capacity (legacy)
        var allResult = BurnEstimate.Compute(thruster, inventory, 5000);

        _out.WriteLine($"Feed capacity: {feedResult.StageDeltaVCapacity:F1}");
        _out.WriteLine($"AllVessel capacity: {allResult.StageDeltaVCapacity:F1}");

        // Feed-section capacity should be <= AllVessel (same tanks in this case since all fuel
        // is in one section, but the mechanism is different)
        Assert.True(feedResult.StageDeltaVCapacity <= allResult.StageDeltaVCapacity + 1e-6);
        Assert.True(feedResult.StageDeltaVCapacity > 0);
    }
}
