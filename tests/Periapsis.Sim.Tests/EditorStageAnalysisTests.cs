// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// 052 Block 3: editor stage analysis (Δv/TWR per stage) and empty-stage removal.
/// </summary>
public class EditorStageAnalysisTests
{
    private readonly ITestOutputHelper _out;
    public EditorStageAnalysisTests(ITestOutputHelper o) => _out = o;

    // Home-body constants (from the stock body config), for sea-level TWR
    private const double HomeBodyMu = 3.5316e12;
    private const double HomeBodyRadius = 600000;

    private static AttachmentNode Node(string key, double px, double py, double pz, double dx, double dy, double dz)
    {
        Assert.True(AttachmentNode.TryParse(key, $"{px},{py},{pz},{dx},{dy},{dz}", out var node));
        return node;
    }

    private static readonly AttachmentNode StackTop = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
    private static readonly AttachmentNode StackBottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

    [Fact]
    public void Empty_stage_removed_when_last_member_detached()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("pod");
        draft.AddStage(); // stage 0
        draft.AddStage(); // stage 1

        // Assign root to stage 0 so it stays occupied
        draft.AssignStage(rootId!, 0);

        var id = draft.Attach(
            draft.RootEntryId!, StackTop,
            "engine", StackBottom);
        draft.AssignStage(id, 1);

        Assert.Equal(2, draft.StageCount);

        // Detach the engine — stage 1 becomes empty and should be removed.
        draft.Detach(id);

        Assert.Equal(1, draft.StageCount);
    }

    [Fact]
    public void Pickup_and_putback_preserves_stage()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("pod");
        draft.AddStage(); // stage 0
        var id = draft.Attach(
            draft.RootEntryId!, StackTop,
            "engine", StackBottom);
        draft.AssignStage(id, 0);

        Assert.Equal(1, draft.StageCount);

        // Pick up the engine (detach taking)
        var taken = draft.DetachTaking(id);
        Assert.Single(taken);

        // Stage 0 is now empty → removed
        Assert.Equal(0, draft.StageCount);

        // Put it back
        draft.AddStage(); // re-create stage 0
        draft.RestoreEntries(taken);

        // The restored entry should have its original stage (0)
        Assert.True(draft.TryGetEntry(id, out var restored));
        Assert.Equal(0, restored.Stage);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stage_analysis_editor_masses_in_tonnes_and_decoupler_feed_give_hand_computed_dv()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);

        // The editor copies PartDefinition.MassTonnes (tonnes) into each entry; the analysis read it
        // as kg, reporting ~10,900 m/s for this craft. Pod -> decoupler -> small tank -> engine.
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("mk1pod_v2", catalogue.ByName["mk1pod_v2"].MassTonnes);
        draft.AddStage();
        draft.AddStage();
        var decId = draft.Attach(podId, StackBottom, "Decoupler_1", StackTop, childMassTonnes: catalogue.ByName["Decoupler_1"].MassTonnes);
        draft.AssignStage(decId, 0);
        var tankId = draft.Attach(decId, StackBottom, "fuelTankSmall", StackTop, childMassTonnes: catalogue.ByName["fuelTankSmall"].MassTonnes);
        var engineId = draft.Attach(tankId, StackBottom, "liquidEngine3_v2", StackTop, childMassTonnes: catalogue.ByName["liquidEngine3_v2"].MassTonnes);
        draft.AssignStage(engineId, 1);

        var decouplerNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in catalogue.Parts)
        {
            if (PartStagingEligibility.IsDecouplerOrClamp(def))
                decouplerNames.Add(def.Name);
        }

        // Decoupler names given: the engine must still see the tank above it (the snapshot
        // carries parent links, so the tank stays in the engine's feed section).
        var rows = EditorStageAnalysis.Analyse(
            draft, catalogue.ByName, densities, HomeBodyMu, HomeBodyRadius, decouplerNames, null);
        var engineRow = rows.Single(r => r.Stage == 1);
        _out.WriteLine($"engine stage dV={engineRow.DeltaVMetresPerSecond:F0} TWR={engineRow.ThrustToWeightRatio:F2}");

        // By hand: Isp 345 s, m0 2505 kg, m1 1505 kg -> 345 * 9.80665 * ln(2505/1505) ~ 1724 m/s.
        Assert.InRange(engineRow.DeltaVMetresPerSecond, 1650, 1800);

        // Block 1 pin (plan 061): exact values before any refactor.
        Assert.Equal(1723.7743334744928, engineRow.DeltaVMetresPerSecond, precision: 9);
        Assert.Equal(2.4415999804672, engineRow.VacuumThrustToWeightRatio, precision: 9);

        // Plan 330: the card's TWR is the sea-level one (the flight readout on the pad): the Terrier's atmosphere curve is 345 s in vacuum and 85 s at 1 atm.
        Assert.Equal(2.4415999804672 * 85.0 / 345.0, engineRow.ThrustToWeightRatio, precision: 6);
        var vac = EditorStageAnalysis.Analyse(draft, catalogue.ByName, densities, HomeBodyMu, HomeBodyRadius, decouplerNames, null, vacuumThrust: true).Single(r => r.Stage == 1);
        Assert.Equal(engineRow.VacuumThrustToWeightRatio, vac.ThrustToWeightRatio, precision: 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stage_analysis_decoupler_staged_with_next_engine_drops_spent_side_before_that_engine_burns()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        double? M(string n) => catalogue.ByName[n].MassTonnes;

        // pod -> dec(s0) -> tank -> engine(s1) -> dec(s1) -> tank -> engine(s2).
        // The lower decoupler shares stage 1 with the upper engine, as a player normally stages it.
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("mk1pod_v2", M("mk1pod_v2"));
        draft.AddStage(); draft.AddStage(); draft.AddStage();
        var decTop = draft.Attach(pod, StackBottom, "Decoupler_1", StackTop, childMassTonnes: M("Decoupler_1"));
        draft.AssignStage(decTop, 0);
        var tankTop = draft.Attach(decTop, StackBottom, "fuelTankSmall", StackTop, childMassTonnes: M("fuelTankSmall"));
        var engTop = draft.Attach(tankTop, StackBottom, "liquidEngine3_v2", StackTop, childMassTonnes: M("liquidEngine3_v2"));
        draft.AssignStage(engTop, 1);
        var decLow = draft.Attach(engTop, StackBottom, "Decoupler_1", StackTop, childMassTonnes: M("Decoupler_1"));
        draft.AssignStage(decLow, 1);
        var tankLow = draft.Attach(decLow, StackBottom, "fuelTankSmall", StackTop, childMassTonnes: M("fuelTankSmall"));
        var engLow = draft.Attach(tankLow, StackBottom, "liquidEngine2_v2", StackTop, childMassTonnes: M("liquidEngine2_v2"));
        draft.AssignStage(engLow, 2);

        var decouplerNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in catalogue.Parts)
            if (PartStagingEligibility.IsDecouplerOrClamp(def))
                decouplerNames.Add(def.Name);

        var rows = EditorStageAnalysis.Analyse(
            draft, catalogue.ByName, densities, HomeBodyMu, HomeBodyRadius, decouplerNames, null);
        foreach (var r in rows)
            _out.WriteLine($"  S{r.Stage}: dV={r.DeltaVMetresPerSecond:F0} TWR={r.ThrustToWeightRatio:F2}");

        // After the stage-1 separation the vessel is exactly the single-stage craft of the test
        // above: Isp 345 s, m0 2505 kg, m1 1505 kg -> ~1724 m/s. Before the fix the spent lower
        // stage stayed attached for this burn and the number came out far lower.
        var middle = rows.Single(r => r.Stage == 1);
        Assert.InRange(middle.DeltaVMetresPerSecond, 1650, 1800);

        // TWR at stage-1 ignition: 60 kN on 2505 kg at g = mu/R^2 (~9.81) -> ~2.44.
        var g = HomeBodyMu / (HomeBodyRadius * HomeBodyRadius);
        Assert.InRange(middle.VacuumThrustToWeightRatio, 60000.0 / (2505 * g) - 0.05, 60000.0 / (2505 * g) + 0.05);

        // Block 1 pins (plan 061): exact values before any refactor.
        var s2 = rows.Single(r => r.Stage == 2);
        Assert.Equal(674.5614906543586, s2.DeltaVMetresPerSecond, precision: 9);
        Assert.Equal(4.2391512233401745, s2.VacuumThrustToWeightRatio, precision: 9);
        Assert.Equal(1723.7743334744928, middle.DeltaVMetresPerSecond, precision: 9);
        Assert.Equal(2.4415999804672, middle.VacuumThrustToWeightRatio, precision: 9);
        Assert.Equal(0.0, rows.Single(r => r.Stage == 0).DeltaVMetresPerSecond, precision: 9);
        Assert.Equal(2398.3358241288515, EditorStageAnalysis.TotalDeltaV(rows), precision: 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stage_analysis_decoupler_only_stage_shows_twr_of_carried_core_engine()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        double? M(string n) => catalogue.ByName[n].MassTonnes;

        // pod -> tank -> core engine (stage 2, with the side engine); side decoupler (stage 1) holds a tank and an engine.
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("mk1pod_v2", M("mk1pod_v2"));
        draft.AddStage(); draft.AddStage(); draft.AddStage();
        var tank = draft.Attach(pod, StackBottom, "fuelTank", StackTop, childMassTonnes: M("fuelTank"));
        var core = draft.Attach(tank, StackBottom, "liquidEngine3_v2", StackTop, childMassTonnes: M("liquidEngine3_v2"));
        draft.AssignStage(core, 2);
        var sideNode = Node("node_stack_side", 1, 0, 0, 1, 0, 0);
        var sideDec = draft.Attach(tank, sideNode, "Decoupler_1", sideNode, childMassTonnes: M("Decoupler_1"));
        draft.AssignStage(sideDec, 1);
        var sideTank = draft.Attach(sideDec, StackBottom, "fuelTankSmall", StackTop, childMassTonnes: M("fuelTankSmall"));
        var sideEng = draft.Attach(sideTank, StackBottom, "liquidEngine3_v2", StackTop, childMassTonnes: M("liquidEngine3_v2"));
        draft.AssignStage(sideEng, 2);

        var decouplerNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in catalogue.Parts)
            if (PartStagingEligibility.IsDecouplerOrClamp(def))
                decouplerNames.Add(def.Name);

        var rows = EditorStageAnalysis.Analyse(draft, catalogue.ByName, densities, HomeBodyMu, HomeBodyRadius, decouplerNames, null);
        foreach (var r in rows)
            _out.WriteLine($"  S{r.Stage}: dV={r.DeltaVMetresPerSecond:F0} TWR={r.ThrustToWeightRatio:F2} vac={r.VacuumThrustToWeightRatio:F2}");

        var dropStage = rows.Single(r => r.Stage == 1);
        Assert.True(dropStage.VacuumThrustToWeightRatio > 0, "decoupler-only stage carries the core engine's TWR");
        Assert.True(dropStage.ThrustToWeightRatio > 0);
        Assert.True(dropStage.DeltaVMetresPerSecond > 0);
    }

    [Fact]
    public void Stage_analysis_synthetic_single_stage_no_install()
    {
        // Build a minimal craft from synthetic PartDefinitions — no KSP install needed.
        // pod → tank → engine, all on stage 0.
        var (draft, catalogue, densities) = BuildSyntheticSingleStageCraft();

        var decouplerNames = new HashSet<string>(StringComparer.Ordinal);
        var rows = EditorStageAnalysis.Analyse(
            draft, catalogue, densities, HomeBodyMu, HomeBodyRadius, decouplerNames, null);

        Assert.Single(rows);
        var row = rows[0];
        Assert.Equal(0, row.Stage);

        // Block 1 pin (plan 061): exact values for the synthetic craft.
        Assert.Equal(1494.8502102473478, row.DeltaVMetresPerSecond, precision: 9);
        Assert.Equal(2.1843599825251205, row.VacuumThrustToWeightRatio, precision: 9);
        Assert.Equal(1494.8502102473478, EditorStageAnalysis.TotalDeltaV(rows), precision: 9);
    }

    /// <summary>
    /// Build a minimal synthetic craft: pod → fuel tank → engine, all on stage 0.
    /// Uses a stock-style ModuleEngines so the editor analysis recognises it as an engine.
    /// Shared with later blocks (StageWalk, FlightStageAnalysis) for consistency.
    /// </summary>
    internal static (EditorAssemblyDraft draft, Dictionary<string, PartDefinition> catalogue, Dictionary<string, double> densities)
        BuildSyntheticSingleStageCraft()
    {
        var densities = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["LiquidFuel"] = 5.0,
            ["Oxidizer"] = 5.0,
        };

        var podDef = PartDefinition.Parse(@"
PART
{
    name = synthPod
    mass = 0.8
}");

        var tankDef = PartDefinition.Parse(@"
PART
{
    name = synthTank
    mass = 0.5
    RESOURCE
    {
        name = LiquidFuel
        amount = 100
        maxAmount = 100
    }
    RESOURCE
    {
        name = Oxidizer
        amount = 100
        maxAmount = 100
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
        atmosphereCurve
        {
            key = 0 345
            key = 1 300
        }
        PROPELLANT
        {
            name = LiquidFuel
            ratio = 1
        }
        PROPELLANT
        {
            name = Oxidizer
            ratio = 1
        }
    }
}");

        var catalogue = new Dictionary<string, PartDefinition>(StringComparer.Ordinal)
        {
            ["synthPod"] = podDef,
            ["synthTank"] = tankDef,
            ["synthEngine"] = engineDef,
        };

        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("synthPod", 0.8);
        draft.AddStage(); // stage 0
        var tankId = draft.Attach(podId, StackBottom, "synthTank", StackTop, childMassTonnes: 0.5);
        var engineId = draft.Attach(tankId, StackBottom, "synthEngine", StackTop, childMassTonnes: 0.5);
        draft.AssignStage(engineId, 0);

        return (draft, catalogue, densities);
    }
}
