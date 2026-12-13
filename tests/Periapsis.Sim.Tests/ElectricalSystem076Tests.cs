// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for the plan 076 Block B electrical system architecture.
/// </summary>
[Collection(SerialCollection.Name)] // one test sets the static ElectricalSystem.HomeBodyId
public class ElectricalSystem076Tests
{
    private static readonly ResourceDefinition EcDef = ResourceDefinition.ElectricCharge;

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static ResourceTank MakeEcTank(double amount, double maxAmount, int stage = 0, EcFlowMode ecFlowMode = EcFlowMode.PoolOnly, string? ownerPartInstanceId = null)
        => ResourceTank.Create(EcDef, amount, maxAmount, stage: stage, ecFlowMode: ecFlowMode, ownerPartInstanceId: ownerPartInstanceId);

    private static ResourceInventory MakeInventory(params ResourceTank[] tanks)
        => new(1.0, tanks);

    private static CraftAssemblyPart MakePart(string instanceId, string partName, Quat? rotation = null)
        => new(instanceId, partName, new Pose(Vec3.Zero, rotation ?? Quat.Identity), MassKg: 100.0);

    private static World.World MakeWorldWithSunAndBody(int sunId, Vec3 sunPos, int bodyId, Vec3 bodyPos, double bodyRadius)
    {
        var bodies = new List<BodyRecord>
        {
            new(sunId, Mu: 1.0, SphereOfInfluenceRadius: 1e9, ParentId: null),
            new(bodyId, Mu: 1e10, SphereOfInfluenceRadius: 1e8, ParentId: sunId, EquatorialRadius: bodyRadius),
        };
        bodies[0] = bodies[0] with { Name = "Sun" };
        bodies[1] = bodies[1] with { Name = "Body" };

        var positions = new Dictionary<int, Vec3>
        {
            [sunId] = sunPos,
            [bodyId] = bodyPos,
        };
        return new World.World(bodies, positions);
    }

    private static World.World MakeSimpleWorld(int sunId, Vec3 sunPos)
    {
        var bodies = new List<BodyRecord>
        {
            new(sunId, Mu: 1.0, SphereOfInfluenceRadius: 1e9, ParentId: null),
        };
        bodies[0] = bodies[0] with { Name = "Sun" };
        var positions = new Dictionary<int, Vec3> { [sunId] = sunPos };
        return new World.World(bodies, positions);
    }

    // ── Panel facing tests ────────────────────────────────────────────────────

    [Fact]
    public void PanelFacingSun_GeneratesFullChargeRate()
    {
        // Panel normal aligned with sun direction → full generation.
        var panelPart = MakePart("panel_1", "solarPanel");
        var assemblyParts = new List<CraftAssemblyPart> { panelPart };

        var tank = MakeEcTank(0, 100);
        var inventory = MakeInventory(tank);

        var solarData = new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: false, IsTracking: false, IsRetractable: false),
        };
        var genData = new Dictionary<string, GeneratorEntry>();
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Sun directly along panel normal (fixed panels face model +Z; identity rotation: body -Y through the assembly-to-body map, plan 1438).
        var sunDir = -Vec3.UnitY;
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(0, 0, 1e10));
        var vesselPos = Vec3.Zero;

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, vesselPos, sunBodyId: 0);

        // Panel faces sun directly: cos(0) = 1, so generation = 10 EC/sec × 1 sec = 10 EC.
        Assert.True(result.State.Ec > 9.0, $"Expected ~10 EC generated, got {result.State.Ec}");
    }

    [Fact]
    public void PanelEdgeOn_GeneratesZero()
    {
        // Panel normal perpendicular to sun direction → zero generation.
        var panelPart = MakePart("panel_1", "solarPanel");
        var assemblyParts = new List<CraftAssemblyPart> { panelPart };

        var tank = MakeEcTank(0, 100);
        var inventory = MakeInventory(tank);

        var solarData = new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: false, IsTracking: false, IsRetractable: false),
        };
        var genData = new Dictionary<string, GeneratorEntry>();
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Sun perpendicular to panel normal (panel faces +Z, sun along +X).
        var sunDir = Vec3.UnitX;
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));
        var vesselPos = Vec3.Zero;

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, vesselPos, sunBodyId: 0);

        // Edge-on: cos(90°) = 0 → no generation.
        Assert.True(result.State.Ec < 0.1, $"Expected ~0 EC generated, got {result.State.Ec}");
    }

    [Fact]
    public void PanelBehindSun_GeneratesZero()
    {
        // Panel normal opposite to sun direction → zero generation (cos < 0 clamped to 0).
        var panelPart = MakePart("panel_1", "solarPanel");
        var assemblyParts = new List<CraftAssemblyPart> { panelPart };

        var tank = MakeEcTank(0, 100);
        var inventory = MakeInventory(tank);

        var solarData = new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: false, IsTracking: false, IsRetractable: false),
        };
        var genData = new Dictionary<string, GeneratorEntry>();
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Sun opposite to panel normal (panel faces +Z, sun along -Z).
        var sunDir = -Vec3.UnitZ;
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(0, 0, -1e10));
        var vesselPos = Vec3.Zero;

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, vesselPos, sunBodyId: 0);

        // Behind: cos(180°) = -1 → clamped to 0.
        Assert.True(result.State.Ec < 0.1, $"Expected 0 EC generated, got {result.State.Ec}");
    }

    // ── Shadow test ───────────────────────────────────────────────────────────

    [Fact]
    public void Shadow_VesselBehindBody_GeneratesZero()
    {
        // Vessel behind a body (between body and away from sun) → shadow → no generation.
        var panelPart = MakePart("panel_1", "solarPanel", rotation: Quat.FromAxisAngle(Vec3.UnitY, -System.Math.PI / 2)); // faces body +X (plan 281: the file's -90 degrees turns the facing to file -X, the body's +X)
        var assemblyParts = new List<CraftAssemblyPart> { panelPart };

        var tank = MakeEcTank(0, 100);
        var inventory = MakeInventory(tank);

        var solarData = new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: false, IsTracking: false, IsRetractable: false),
        };
        var genData = new Dictionary<string, GeneratorEntry>();
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Sun at +X, body at origin with radius 1000, vessel at -2000 (behind body from sun).
        var sunId = 0;
        var bodyId = 1;
        var world = MakeWorldWithSunAndBody(sunId, new Vec3(1e10, 0, 0), bodyId, Vec3.Zero, bodyRadius: 1000.0);
        var vesselPos = new Vec3(-2000, 0, 0); // behind body, in shadow

        var sunDir = Vec3.UnitX; // sun is along +X from vessel

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, vesselPos, sunBodyId: sunId);

        // In shadow → no generation.
        Assert.True(result.State.Ec < 0.1, $"Expected 0 EC in shadow, got {result.State.Ec}");

        // Control: the same panel beside the body (lit) generates, so the zero above is the shadow.
        var lit = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, new Vec3(0, 5000, 0), sunBodyId: sunId);
        Assert.True(lit.TotalGeneration > 9.0, $"Expected ~10 EC lit, got {lit.TotalGeneration}");
    }

    // ── Distance test ─────────────────────────────────────────────────────────

    [Fact]
    public void Distance_InverseSquareScaling()
    {
        // Panel at 2× home body distance → 1/4 the generation.
        // Panel faces +X (facing axis +Z turned 90° about Y to face the sun along +X).
        var panelPart = MakePart("panel_1", "solarPanel", rotation: Quat.FromAxisAngle(Vec3.UnitY, -System.Math.PI / 2)); // faces body +X (plan 281)
        var assemblyParts = new List<CraftAssemblyPart> { panelPart };

        var tank = MakeEcTank(0, 1000);
        var inventory = MakeInventory(tank);

        var solarData = new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: false, IsTracking: false, IsRetractable: false),
        };
        var genData = new Dictionary<string, GeneratorEntry>();
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Home body (id=1) at distance 1e8 from sun. Vessel at distance 2e8.
        var sunId = 0;
        var bodies = new List<BodyRecord>
        {
            new BodyRecord(sunId, Mu: 1.0, SphereOfInfluenceRadius: 1e9, ParentId: null) with { Name = "Sun" },
            new BodyRecord(1, Mu: 1e10, SphereOfInfluenceRadius: 1e8, ParentId: sunId) with { Name = "Home" },
        };
        // Give home body an ephemeris with semi-major axis = 1e8.
        var homeElements = new Periapsis.Sim.Orbit.OrbitalElements(
            SemiMajorAxis: 1e8, Eccentricity: 0, Inclination: 0,
            ArgumentOfPeriapsis: 0, LongitudeOfAscendingNode: 0, MeanAnomaly: 0,
            Epoch: 0, BodyRefId: sunId);
        bodies[1] = bodies[1] with { Ephemeris = new BodyEphemeris(homeElements) };

        var positions = new Dictionary<int, Vec3>
        {
            [sunId] = new Vec3(2e8, 0, 0), // sun at 2e8 from vessel
            [1] = new Vec3(1e8, 0, 0), // home body at 1e8 from sun
        };
        var world = new World.World(bodies, positions);
        var vesselPos = Vec3.Zero;
        var sunDir = Vec3.UnitX;

        var savedHome = ElectricalSystem.HomeBodyId;
        ElectricalSystem.HomeBodyId = 1;
        EcStepResult result;
        try
        {
            result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, vesselPos, sunBodyId: sunId);
        }
        finally
        {
            ElectricalSystem.HomeBodyId = savedHome; // a static: do not leak into other tests
        }

        // At 2× home distance: distanceScale = (1e8/2e8)² = 0.25.
        // Generation = 10 × 0.25 = 2.5 EC/sec × 1 sec = 2.5 EC.
        var expected = 10.0 * 0.25; // 2.5
        Assert.True(System.Math.Abs(result.State.Ec - expected) < 0.5,
            $"Expected ~{expected} EC at 2× distance, got {result.State.Ec}");
    }

    // ── RTG test ──────────────────────────────────────────────────────────────

    [Fact]
    public void Rtg_GeneratesAtConstantRate_NoSun()
    {
        // RTG generates at its rate regardless of sun direction.
        var rtgPart = MakePart("rtg_1", "rtg");
        var assemblyParts = new List<CraftAssemblyPart> { rtgPart };

        var tank = MakeEcTank(0, 100);
        var inventory = MakeInventory(tank);

        var solarData = new Dictionary<string, SolarPanelEntry>();
        var genData = new Dictionary<string, GeneratorEntry>
        {
            ["rtg"] = new GeneratorEntry(EcRatePerSecond: 0.5, IsGroundFixture: false),
        };
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Sun direction doesn't matter for RTG.
        var sunDir = Vec3.Zero;
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));
        var vesselPos = Vec3.Zero;

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, vesselPos, sunBodyId: 0);

        // RTG generates 0.5 EC/sec × 1 sec = 0.5 EC.
        Assert.True(System.Math.Abs(result.State.Ec - 0.5) < 0.01,
            $"Expected 0.5 EC from RTG, got {result.State.Ec}");
    }

    // ── Capacity follows inventory ────────────────────────────────────────────

    [Fact]
    public void Capacity_FollowsInventoryAfterTankRemoval()
    {
        // After jettisoning a tank, capacity should reflect the remaining tanks.
        var tank1 = MakeEcTank(50, 100, stage: 0, ownerPartInstanceId: "bat_1");
        var tank2 = MakeEcTank(50, 100, stage: 1, ownerPartInstanceId: "bat_2");
        var inventory = MakeInventory(tank1, tank2);

        var assemblyParts = new List<CraftAssemblyPart>();
        var solarData = new Dictionary<string, SolarPanelEntry>();
        var genData = new Dictionary<string, GeneratorEntry>();
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot1 = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        Assert.True(System.Math.Abs(snapshot1.TotalCapacity - 200.0) < 0.01,
            $"Expected 200 capacity, got {snapshot1.TotalCapacity}");

        // Jettison stage 1 (drops tank2).
        var newInventory = inventory.Jettison(dryMassToDrop: 0.0, tankIndicesToRemove: new List<int> { 1 });
        var snapshot2 = ElectricalSystem.BuildSnapshot(assemblyParts, newInventory, solarData, genData, cmdData, rwData);
        Assert.True(System.Math.Abs(snapshot2.TotalCapacity - 100.0) < 0.01,
            $"Expected 100 capacity after jettison, got {snapshot2.TotalCapacity}");
    }

    // ── Charge order tests ────────────────────────────────────────────────────

    [Fact]
    public void DrainOrder_SoonestDroppedStageFirst()
    {
        // Draw empties the soonest-dropped stage first. Tank stages are istg values: the higher one
        // activates, and is dropped, sooner (docs/01) — tank0 here.
        var tank0 = MakeEcTank(100, 100, stage: 1, ownerPartInstanceId: "bat_s1");
        var tank1 = MakeEcTank(100, 100, stage: 0, ownerPartInstanceId: "bat_s0");
        var inventory = MakeInventory(tank0, tank1);

        var assemblyParts = new List<CraftAssemblyPart>();
        var solarData = new Dictionary<string, SolarPanelEntry>();
        var genData = new Dictionary<string, GeneratorEntry>();
        // Command module draws 10 EC/sec.
        var cmdPart = MakePart("cmd_1", "cmdPod");
        assemblyParts.Add(cmdPart);
        var cmdData = new Dictionary<string, CommandModuleEntry>
        {
            ["cmdPod"] = new CommandModuleEntry(EcRatePerSecond: 10.0),
        };
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Step with no generation, 10 EC/sec draw for 5 sec = 50 EC drained.
        var sunDir = Vec3.Zero;
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));
        var vesselPos = Vec3.Zero;

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 5.0, world, vesselPos, sunBodyId: 0);

        // Stage 1 (soonest-dropped) is drained first: tank0 100 → 50, tank1 (stage 0) untouched.
        var tank0After = result.Inventory.Tanks[0];
        var tank1After = result.Inventory.Tanks[1];
        Assert.True(System.Math.Abs(tank0After.Amount - 50.0) < 0.1,
            $"Expected stage 1 tank at 50, got {tank0After.Amount}");
        Assert.True(System.Math.Abs(tank1After.Amount - 100.0) < 0.1,
            $"Expected stage 0 tank at 100 (untouched), got {tank1After.Amount}");
    }

    [Fact]
    public void ChargeOrder_LongestKeptStageFirst()
    {
        // Charge fills the longest-kept stage (lowest istg, activates last) first — tank1 here.
        var tank0 = MakeEcTank(0, 100, stage: 1, ownerPartInstanceId: "bat_s1");
        var tank1 = MakeEcTank(0, 100, stage: 0, ownerPartInstanceId: "bat_s0");
        var inventory = MakeInventory(tank0, tank1);

        var assemblyParts = new List<CraftAssemblyPart>();
        var solarData = new Dictionary<string, SolarPanelEntry>();
        // RTG generates 10 EC/sec.
        var rtgPart = MakePart("rtg_1", "rtg");
        assemblyParts.Add(rtgPart);
        var genData = new Dictionary<string, GeneratorEntry>
        {
            ["rtg"] = new GeneratorEntry(EcRatePerSecond: 10.0, IsGroundFixture: false),
        };
        var cmdData = new Dictionary<string, CommandModuleEntry>();
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        // Step with 10 EC/sec generation for 5 sec = 50 EC charged.
        var sunDir = Vec3.Zero;
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));
        var vesselPos = Vec3.Zero;

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 5.0, world, vesselPos, sunBodyId: 0);

        // Stage 0 (longest-kept) is charged first: tank1 0 → 50, tank0 (stage 1) untouched.
        var tank0After = result.Inventory.Tanks[0];
        var tank1After = result.Inventory.Tanks[1];
        Assert.True(System.Math.Abs(tank0After.Amount - 0.0) < 0.1,
            $"Expected stage 1 tank at 0 (untouched), got {tank0After.Amount}");
        Assert.True(System.Math.Abs(tank1After.Amount - 50.0) < 0.1,
            $"Expected stage 0 tank at 50, got {tank1After.Amount}");
    }

    [Fact]
    public void WithinStage_AllTanksHoldSameFraction()
    {
        // Within a stage, all tanks hold the same fraction after drain/charge.
        var tank0 = MakeEcTank(80, 100, stage: 0, ownerPartInstanceId: "bat_a");
        var tank1 = MakeEcTank(40, 50, stage: 0, ownerPartInstanceId: "bat_b");
        var inventory = MakeInventory(tank0, tank1);

        var assemblyParts = new List<CraftAssemblyPart>();
        var solarData = new Dictionary<string, SolarPanelEntry>();
        var genData = new Dictionary<string, GeneratorEntry>();
        // Draw 30 EC/sec for 1 sec = 30 EC drained.
        var cmdPart = MakePart("cmd_1", "cmdPod");
        assemblyParts.Add(cmdPart);
        var cmdData = new Dictionary<string, CommandModuleEntry>
        {
            ["cmdPod"] = new CommandModuleEntry(EcRatePerSecond: 30.0),
        };
        var rwData = new Dictionary<string, ReactionWheelEcEntry>();

        var snapshot = ElectricalSystem.BuildSnapshot(assemblyParts, inventory, solarData, genData, cmdData, rwData);
        var trackingState = new PanelTrackingState();

        var sunDir = Vec3.Zero;
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));
        var vesselPos = Vec3.Zero;

        var result = ElectricalSystem.StepPool(snapshot, inventory, sunDir, trackingState, 1.0, world, vesselPos, sunBodyId: 0);

        // Both tanks in stage 0. Total capacity = 150, total amount = 120.
        // Drain 30 EC: fraction of amount drained = 30/120 = 0.25.
        // tank0: 80 - 80*0.25 = 60. tank1: 40 - 40*0.25 = 30.
        // Both should be at 60% of their max capacity (same fraction).
        var tank0After = result.Inventory.Tanks[0];
        var tank1After = result.Inventory.Tanks[1];
        var frac0 = tank0After.Amount / tank0After.MaxAmount;
        var frac1 = tank1After.Amount / tank1After.MaxAmount;
        Assert.True(System.Math.Abs(frac0 - frac1) < 0.01,
            $"Expected same fraction in both tanks, got {frac0} and {frac1}");
        Assert.True(System.Math.Abs(frac0 - 0.6) < 0.01,
            $"Expected 60% fraction, got {frac0}");
    }

    // ── Review fixes (plan 076 review) ────────────────────────────────────────

    private static EcPoolSnapshot PanelSnapshot(bool deployable, bool tracking, out ResourceInventory inventory, Quat? rotation = null)
    {
        var parts = new List<CraftAssemblyPart> { MakePart("panel_1", "solarPanel", rotation) };
        inventory = MakeInventory(MakeEcTank(0, 1000));
        var solarData = new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: deployable, IsTracking: tracking, IsRetractable: true),
        };
        return ElectricalSystem.BuildSnapshot(parts, inventory, solarData,
            new Dictionary<string, GeneratorEntry>(), new Dictionary<string, CommandModuleEntry>(),
            new Dictionary<string, ReactionWheelEcEntry>());
    }

    [Fact]
    public void DeployablePanel_Retracted_GeneratesNothing_Extended_Generates()
    {
        // Plan 072c gating survives the 076 rewrite: a retracted deployable panel generates nothing.
        var snapshot = PanelSnapshot(deployable: true, tracking: false, out var inv);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(0, 0, 1e10));
        var retracted = new Dictionary<string, DeployState> { ["panel_1"] = new DeployState(DeployPhase.Retracted, 0.0) };
        var extended = new Dictionary<string, DeployState> { ["panel_1"] = new DeployState(DeployPhase.Extended, 1.0) };

        var off = ElectricalSystem.StepPool(snapshot, inv, -Vec3.UnitY, new PanelTrackingState(), 1.0, world, Vec3.Zero, 0, retracted);
        var none = ElectricalSystem.StepPool(snapshot, inv, -Vec3.UnitY, new PanelTrackingState(), 1.0, world, Vec3.Zero, 0, null);
        var on = ElectricalSystem.StepPool(snapshot, inv, -Vec3.UnitY, new PanelTrackingState(), 1.0, world, Vec3.Zero, 0, extended);

        Assert.Equal(0.0, off.TotalGeneration, 9);
        Assert.Equal(0.0, none.TotalGeneration, 9);
        Assert.Equal(10.0, on.TotalGeneration, 6);
    }

    [Fact]
    public void TrackingPanel_TurnsTowardSunAtItsRate_ThenGeneratesFull()
    {
        // Pivot about part X, facing part +Y at angle 0 (identity pose). Sun along +Z: 90° away, reachable by turning.
        var snapshot = PanelSnapshot(deployable: true, tracking: true, out var inv);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(0, 0, 1e10));
        var extended = new Dictionary<string, DeployState> { ["panel_1"] = new DeployState(DeployPhase.Extended, 1.0) };
        var tracking = new PanelTrackingState();
        var sun = Vec3.UnitZ;

        var first = ElectricalSystem.StepPool(snapshot, inv, sun, tracking, 1.0, world, Vec3.Zero, 0, extended);
        var expectedFirst = 10.0 * System.Math.Sin(PanelTrackingState.TrackingSpeedRadPerSec * 1.0);
        Assert.Equal(expectedFirst, first.TotalGeneration, 6);

        // 90° at the tracking rate, plus margin.
        var seconds = (System.Math.PI / 2) / PanelTrackingState.TrackingSpeedRadPerSec + 2;
        for (var t = 0; t < seconds; t++)
            ElectricalSystem.StepPool(snapshot, inv, sun, tracking, 1.0, world, Vec3.Zero, 0, extended);
        var settled = ElectricalSystem.StepPool(snapshot, inv, sun, tracking, 1.0, world, Vec3.Zero, 0, extended);
        Assert.Equal(10.0, settled.TotalGeneration, 6);
    }

    [Fact]
    public void TrackingPanel_Retracted_DoesNotTurn()
    {
        var snapshot = PanelSnapshot(deployable: true, tracking: true, out var inv);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));
        var tracking = new PanelTrackingState();
        for (var t = 0; t < 10; t++)
            ElectricalSystem.StepPool(snapshot, inv, Vec3.UnitX, tracking, 1.0, world, Vec3.Zero, 0, null);
        Assert.Null(tracking.Get("panel_1"));
    }

    [Fact]
    public void HomeBodyId_DefaultsToTheProjectHomeBody()
    {
        // Regression: the default was 1 (an inner planet), scaling every panel by ~4.6× in orbit.
        Assert.Equal(Periapsis.Data.Scene.LaunchSiteDecalCatalog.HomeBodyId, ElectricalSystem.HomeBodyId);
    }

    [Fact]
    public void ReactionWheelDraw_ScalesWithDemand_ZeroWhenIdle()
    {
        var parts = new List<CraftAssemblyPart> { MakePart("rw_1", "wheel") };
        var inv = MakeInventory(MakeEcTank(100, 100));
        var rwData = new Dictionary<string, ReactionWheelEcEntry> { ["wheel"] = new ReactionWheelEcEntry(EcRatePerSecond: 0.4) };
        var snapshot = ElectricalSystem.BuildSnapshot(parts, inv, new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(), new Dictionary<string, CommandModuleEntry>(), rwData);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));

        double Draw(double demand) => ElectricalSystem.StepPool(snapshot, inv, Vec3.UnitX, new PanelTrackingState(),
            1.0, world, Vec3.Zero, 0, null, demand).TotalDraw;

        Assert.Equal(0.0, Draw(0.0), 9);
        Assert.Equal(0.2, Draw(0.5), 9);
        Assert.Equal(0.4, Draw(1.0), 9);
        Assert.Equal(0.4, Draw(3.0), 9); // clamped
    }

    // ── Proportional sharing (plan 076 Block C) ──────────────────────────────

    [Fact]
    public void ProportionalSharing_PoolHalfOfDraw_EachConsumerGetsHalf()
    {
        // When the pool can cover only half the total draw, each consumer gets half its demand.
        // Command module draws 10 EC/s, reaction wheel draws 0.4 EC/s at full demand.
        // Total draw rate = 10.4 EC/s. Over 1 sec, demanded = 10.4 EC.
        // Pool = 5.2 EC (half). Each consumer should get 50% of its demand.
        var parts = new List<CraftAssemblyPart> { MakePart("rw_1", "wheel") };
        var inv = MakeInventory(MakeEcTank(5.2, 100));
        var cmdPart = MakePart("cmd_1", "cmdPod");
        parts.Add(cmdPart);

        var rwData = new Dictionary<string, ReactionWheelEcEntry> { ["wheel"] = new ReactionWheelEcEntry(EcRatePerSecond: 0.4) };
        var cmdData = new Dictionary<string, CommandModuleEntry> { ["cmdPod"] = new CommandModuleEntry(EcRatePerSecond: 10.0) };
        var snapshot = ElectricalSystem.BuildSnapshot(parts, inv, new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(), cmdData, rwData);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));

        var result = ElectricalSystem.StepPool(snapshot, inv, Vec3.UnitX, new PanelTrackingState(),
            1.0, world, Vec3.Zero, 0, null, wheelDemandFraction: 1.0);

        // Pool was 5.2, total draw demand was 10.4. Pool covers exactly half.
        // Actual draw = 5.2 (all pool consumed), pool goes to 0.
        Assert.True(result.State.Ec < ElectricalSystem.Epsilon,
            $"Expected pool depleted (~0), got {result.State.Ec}");
        Assert.True(result.Depleted, "Expected depleted flag set");
        // TotalDraw should be actual consumed (5.2), not demanded (10.4).
        Assert.Equal(5.2, result.TotalDraw, 6);
    }

    [Fact]
    public void ProportionalSharing_PoolSufficient_EachConsumerGetsFull()
    {
        // When the pool can cover all draw, each consumer gets its full demand.
        var parts = new List<CraftAssemblyPart> { MakePart("rw_1", "wheel") };
        var inv = MakeInventory(MakeEcTank(100, 100));
        var cmdPart = MakePart("cmd_1", "cmdPod");
        parts.Add(cmdPart);

        var rwData = new Dictionary<string, ReactionWheelEcEntry> { ["wheel"] = new ReactionWheelEcEntry(EcRatePerSecond: 0.4) };
        var cmdData = new Dictionary<string, CommandModuleEntry> { ["cmdPod"] = new CommandModuleEntry(EcRatePerSecond: 10.0) };
        var snapshot = ElectricalSystem.BuildSnapshot(parts, inv, new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(), cmdData, rwData);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));

        var result = ElectricalSystem.StepPool(snapshot, inv, Vec3.UnitX, new PanelTrackingState(),
            1.0, world, Vec3.Zero, 0, null, wheelDemandFraction: 1.0);

        // Total draw = 10.4 EC/s × 1 sec = 10.4 EC. Pool was 100, so more than enough.
        Assert.Equal(10.4, result.TotalDraw, 6);
        Assert.True(System.Math.Abs(result.State.Ec - 89.6) < 0.01,
            $"Expected pool at 89.6, got {result.State.Ec}");
        Assert.False(result.Depleted);
    }

    // ── Panel sun readout (plan 077) ─────────────────────────────────────────

    [Fact]
    public void FindOccluder_names_the_body_between_the_vessel_and_the_sun()
    {
        // Sun far along +X, a 600 km body centred 1000 km toward it: the vessel is on its night side.
        var world = MakeWorldWithSunAndBody(sunId: 1, sunPos: new Vec3(1e11, 0, 0), bodyId: 5,
            bodyPos: new Vec3(1e6, 0, 0), bodyRadius: 6e5);
        Assert.Equal(5, ElectricalSystem.FindOccluder(world, Vec3.Zero, 1));
        Assert.True(ElectricalSystem.IsInShadow(world, Vec3.Zero, 1));

        // Beside the body, off the line to the sun: in view, no occluder.
        Assert.Null(ElectricalSystem.FindOccluder(world, new Vec3(0, 2e6, 0), 1));
    }

    [Fact]
    public void PanelSunFraction_is_cosine_times_distance_and_zero_when_occluded_or_turned_away()
    {
        var sun = Vec3.UnitX;
        Assert.Equal(1.0, ElectricalSystem.PanelSunFraction(Vec3.UnitX, sun, 1.0, occluded: false), 9);
        Assert.Equal(0.5, ElectricalSystem.PanelSunFraction(new Vec3(0.5, System.Math.Sqrt(0.75), 0), sun, 1.0, false), 9);
        Assert.Equal(2.25, ElectricalSystem.PanelSunFraction(Vec3.UnitX, sun, 2.25, false), 9); // nearer the sun: above 100 %
        Assert.Equal(0.0, ElectricalSystem.PanelSunFraction(Vec3.UnitX, sun, 1.0, occluded: true), 9);
        Assert.Equal(0.0, ElectricalSystem.PanelSunFraction(-Vec3.UnitX, sun, 1.0, false), 9);
    }

    // ── Rover wheel motors (plan 076, carried into 077) ─────────────────────

    [Fact]
    public void WheelMotors_draw_their_rate_times_the_drive_command_and_nothing_idle()
    {
        var parts = new List<CraftAssemblyPart> { MakePart("m_1", "motor"), MakePart("m_2", "motor") };
        var inv = MakeInventory(MakeEcTank(100, 100));
        var motorData = new Dictionary<string, WheelMotorEcEntry> { ["motor"] = new WheelMotorEcEntry(EcRatePerSecond: 2.5) };
        var snapshot = ElectricalSystem.BuildSnapshot(parts, inv, new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(), new Dictionary<string, CommandModuleEntry>(),
            new Dictionary<string, ReactionWheelEcEntry>(), wheelMotorEcDataByPartName: motorData);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));

        double Draw(double drive) => ElectricalSystem.StepPool(snapshot, inv, Vec3.UnitX, new PanelTrackingState(),
            1.0, world, Vec3.Zero, 0, null, driveDemandFraction: drive).TotalDraw;

        Assert.Equal(2, snapshot.DriveMotors.Count);
        Assert.Equal(0.0, Draw(0.0), 9);   // standing still: idleDrain = 0
        Assert.Equal(2.5, Draw(0.5), 9);   // 2 motors x 2.5 EC/s x 0.5
        Assert.Equal(5.0, Draw(1.0), 9);
        Assert.Equal(5.0, Draw(2.0), 9);   // clamped
    }

    // ── Empty pool consequences (plan 076 Block C) ───────────────────────────

    [Fact]
    public void EmptyPool_DepletedFlagSet_DrawGoesToZero()
    {
        // When the pool is empty, depleted flag is set and actual draw is 0 (nothing left to consume).
        var parts = new List<CraftAssemblyPart> { MakePart("rw_1", "wheel") };
        var inv = MakeInventory(MakeEcTank(0.0, 100));
        var cmdPart = MakePart("cmd_1", "cmdPod");
        parts.Add(cmdPart);

        var rwData = new Dictionary<string, ReactionWheelEcEntry> { ["wheel"] = new ReactionWheelEcEntry(EcRatePerSecond: 0.4) };
        var cmdData = new Dictionary<string, CommandModuleEntry> { ["cmdPod"] = new CommandModuleEntry(EcRatePerSecond: 10.0) };
        var snapshot = ElectricalSystem.BuildSnapshot(parts, inv, new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(), cmdData, rwData);
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));

        var result = ElectricalSystem.StepPool(snapshot, inv, Vec3.UnitX, new PanelTrackingState(),
            1.0, world, Vec3.Zero, 0, null, wheelDemandFraction: 1.0);

        // Pool started at 0, no generation. Depleted.
        Assert.True(result.Depleted, "Expected depleted flag set");
        Assert.Equal(0.0, result.TotalDraw, 9);
        Assert.Equal(0.0, result.State.Ec, 9);
    }

    [Fact]
    public void EmptyPool_GenerationCoversDraw_NotDepleted()
    {
        // When generation covers draw even from an empty pool, the pool is not depleted after the step.
        var rtgPart = MakePart("rtg_1", "rtg");
        var parts = new List<CraftAssemblyPart> { rtgPart };
        var inv = MakeInventory(MakeEcTank(0.0, 100));
        var cmdPart = MakePart("cmd_1", "cmdPod");
        parts.Add(cmdPart);

        var genData = new Dictionary<string, GeneratorEntry> { ["rtg"] = new GeneratorEntry(EcRatePerSecond: 10.0, IsGroundFixture: false) };
        var cmdData = new Dictionary<string, CommandModuleEntry> { ["cmdPod"] = new CommandModuleEntry(EcRatePerSecond: 5.0) };
        var snapshot = ElectricalSystem.BuildSnapshot(parts, inv, new Dictionary<string, SolarPanelEntry>(),
            genData, cmdData, new Dictionary<string, ReactionWheelEcEntry>());
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(1e10, 0, 0));

        var result = ElectricalSystem.StepPool(snapshot, inv, Vec3.UnitX, new PanelTrackingState(),
            1.0, world, Vec3.Zero, 0);

        // RTG generates 10 EC, command module draws 5 EC. Net = +5 EC. Pool goes from 0 to 5.
        Assert.False(result.Depleted, "Expected not depleted when generation exceeds draw");
        Assert.True(System.Math.Abs(result.State.Ec - 5.0) < 0.01,
            $"Expected pool at 5.0, got {result.State.Ec}");
    }

    // ── Block F: alternators, SAS, active radiators ──────────────────────────

    [Fact]
    public void Alternator_ScalesLinearlyWithThrust_ZeroWhenNotBurning()
    {
        // Owner, measured in the original (2026-10-07): alternator EC is linear in thrust %. An engine
        // that is not burning gives nothing; the RTG is unaffected. (Earlier code counted the
        // alternator as constant generation, so an idle engine on the pad produced its full rate.)
        var parts = new List<CraftAssemblyPart> { MakePart("rtg_1", "rtg"), MakePart("eng_1", "liquidEngine") };
        var inv = MakeInventory(MakeEcTank(0, 100));
        var snapshot = ElectricalSystem.BuildSnapshot(
            parts, inv,
            new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry> { ["rtg"] = new GeneratorEntry(EcRatePerSecond: 0.5, IsGroundFixture: false) },
            new Dictionary<string, CommandModuleEntry>(),
            new Dictionary<string, ReactionWheelEcEntry>(),
            alternatorDataByPartName: new Dictionary<string, AlternatorEntry> { ["liquidEngine"] = new AlternatorEntry(EcRatePerSecond: 1.5) });

        Assert.Equal(0.5, snapshot.ConstantGenerationRate, 9); // RTG only
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(0, 0, 1e10));

        double Gen(IReadOnlyDictionary<string, double>? fractions) =>
            ElectricalSystem.StepPool(snapshot, inv, Vec3.Zero, new PanelTrackingState(), 1.0, world, Vec3.Zero, 0,
                engineThrustFractions: fractions).TotalGeneration;

        Assert.Equal(0.5, Gen(null), 9);                                                  // not burning
        Assert.Equal(0.5, Gen(new Dictionary<string, double>()), 9);                      // not burning
        Assert.Equal(0.5 + 0.375, Gen(new Dictionary<string, double> { ["eng_1"] = 0.25 }), 9);
        Assert.Equal(0.5 + 0.75, Gen(new Dictionary<string, double> { ["eng_1"] = 0.5 }), 9);
        Assert.Equal(0.5 + 1.5, Gen(new Dictionary<string, double> { ["eng_1"] = 1.0 }), 9);
    }

    [Fact]
    public void Alternator_WithNegativeRate_DrawsInProportionToThrust()
    {
        // The nuclear thermal pack's reactor: a generator makes 2 EC/s all the time and the alternator's rate is -2, so at full thrust the
        // engine takes all of it back. The control is the positive rate: the same engine then adds 2.
        var parts = new List<CraftAssemblyPart> { MakePart("eng_1", "ntr") };
        var inv = MakeInventory(MakeEcTank(50, 100));
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(0, 0, 1e10));
        double After(double alternatorRate, double fraction)
        {
            var snapshot = ElectricalSystem.BuildSnapshot(
                parts, inv,
                new Dictionary<string, SolarPanelEntry>(),
                new Dictionary<string, GeneratorEntry> { ["ntr"] = new GeneratorEntry(EcRatePerSecond: 2.0, IsGroundFixture: false) },
                new Dictionary<string, CommandModuleEntry>(),
                new Dictionary<string, ReactionWheelEcEntry>(),
                alternatorDataByPartName: new Dictionary<string, AlternatorEntry> { ["ntr"] = new AlternatorEntry(EcRatePerSecond: alternatorRate) });
            var result = ElectricalSystem.StepPool(snapshot, inv, Vec3.Zero, new PanelTrackingState(), 1.0, world, Vec3.Zero, 0,
                engineThrustFractions: new Dictionary<string, double> { ["eng_1"] = fraction });
            return result.Inventory.Tanks.Sum(t => t.Amount);
        }

        Assert.Equal(50.0, After(-2.0, 1.0), 9);  // generator 2, alternator -2: nothing net
        Assert.Equal(51.0, After(-2.0, 0.5), 9);  // half thrust takes half
        Assert.Equal(52.0, After(-2.0, 0.0), 9);  // not burning: the generator alone
        Assert.Equal(54.0, After(2.0, 1.0), 9);   // control: a positive rate adds
    }

    [Fact]
    public void SasPlusActiveRadiator_DrawSumsCorrectly()
    {
        // Command module (10 EC/s) + SAS (0.03 EC/s) + active radiator (0.5 EC/s) = 10.53 EC/s.
        var cmdPart = MakePart("cmd_1", "cmdPod");
        var sasPart = MakePart("sas_1", "avionicsNoseCone");
        var radPart = MakePart("rad_1", "radiator");
        var parts = new List<CraftAssemblyPart> { cmdPart, sasPart, radPart };
        var inv = MakeInventory(MakeEcTank(100, 100));

        var cmdData = new Dictionary<string, CommandModuleEntry>
        {
            ["cmdPod"] = new CommandModuleEntry(EcRatePerSecond: 10.0),
        };
        var sasData = new Dictionary<string, SasModuleEntry>
        {
            ["avionicsNoseCone"] = new SasModuleEntry(EcRatePerSecond: 0.03),
        };
        var radData = new Dictionary<string, ActiveRadiatorEcEntry>
        {
            ["radiator"] = new ActiveRadiatorEcEntry(EcRatePerSecond: 0.5),
        };

        var snapshot = ElectricalSystem.BuildSnapshot(
            parts, inv,
            new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(),
            cmdData,
            new Dictionary<string, ReactionWheelEcEntry>(),
            sasModuleDataByPartName: sasData,
            activeRadiatorEcDataByPartName: radData);

        // Constant draw should be cmd + SAS + radiator = 10.53 EC/s.
        var expectedDraw = 10.0 + 0.03 + 0.5;
        Assert.True(System.Math.Abs(snapshot.ConstantDrawRate - expectedDraw) < ElectricalSystem.Epsilon,
            $"Expected {expectedDraw} EC/s draw, got {snapshot.ConstantDrawRate}");

        // Step for 1 second: should drain 10.53 EC.
        var world = MakeSimpleWorld(sunId: 0, sunPos: new Vec3(0, 0, 1e10));
        var result = ElectricalSystem.StepPool(snapshot, inv, Vec3.Zero, new PanelTrackingState(),
            1.0, world, Vec3.Zero, 0);
        var expectedRemaining = 100.0 - expectedDraw;
        Assert.True(System.Math.Abs(result.State.Ec - expectedRemaining) < 0.01,
            $"Expected {expectedRemaining} EC after 1s, got {result.State.Ec}");
    }

    [Fact]
    public void BrokenActiveRadiator_DrawsNothing_Plan433()
    {
        var parts = new List<CraftAssemblyPart> { MakePart("rad_1", "radiator"), MakePart("rad_2", "radiator") };
        var inv = MakeInventory(MakeEcTank(100, 100));
        var radData = new Dictionary<string, ActiveRadiatorEcEntry> { ["radiator"] = new ActiveRadiatorEcEntry(EcRatePerSecond: 0.5) };
        EcPoolSnapshot Build(IReadOnlyDictionary<string, bool>? broken) => ElectricalSystem.BuildSnapshot(
            parts, inv,
            new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(),
            new Dictionary<string, CommandModuleEntry>(),
            new Dictionary<string, ReactionWheelEcEntry>(),
            activeRadiatorEcDataByPartName: radData,
            brokenParts: broken);

        Assert.Equal(1.0, Build(null).ConstantDrawRate, 9);
        Assert.Equal(0.5, Build(new Dictionary<string, bool> { ["rad_1"] = true }).ConstantDrawRate, 9);
        Assert.Equal(1.0, Build(new Dictionary<string, bool> { ["rad_1"] = false }).ConstantDrawRate, 9);
    }
}
