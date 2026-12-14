// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2332 (F2): an engine a provider supplies (a DLL engine such as the fuel mod's <c>ModuleEnginesRF</c>, which has no thrust in its config) burns the
/// thrust, impulse and propellants its provider reads (<see cref="ExternalEngineState"/>). A flamed-out one gives no thrust; a module the provider does not
/// read as an engine is no engine. A pad craft of one such engine and its propellant lifts off.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public class ExternalEngineTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed

    private const string EngineConfig = """
        PART
        {
            name = rfEngineTest
            title = Test RF Engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEnginesRF
                thrustVectorTransformName = thrustTransform
            }
            RESOURCE
            {
                name = SolidFuel
                amount = 400
                maxAmount = 400
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    private const string DensityText = """
        RESOURCE_DEFINITION
        {
            name = SolidFuel
            density = 0.005
        }
        """;

    /// <summary>The engine a fake provider reads: the overhaul booster's numbers (533.3418 kN, an atmosphere curve of 260 s in vacuum and 240 s at sea level).</summary>
    private sealed class RfEngine : IExternalModuleProvider
    {
        public bool FlameOut { get; set; }

        /// <summary>Plan 2332 (K): false makes <see cref="EngineState"/> (the flight part's) read nothing, so only the editor's numbers reach the draft.</summary>
        public bool ReadsFlight { get; init; } = true;

        /// <summary>Plan 2332 (K): false makes <see cref="EditorEngineState"/> read nothing (the negative control: today's editor).</summary>
        public bool ReadsEditor { get; init; } = true;

        /// <summary>Plan 2332 (L): the module's <c>throttleLocked</c> as the provider reports it (a solid booster: true).</summary>
        public bool ThrottleLocked { get; init; }

        /// <summary>Plan 2332 (L): the module's <c>allowShutdown</c> as the provider reports it (false: no shutdown).</summary>
        public bool AllowShutdown { get; init; } = true;

        /// <summary>Plan 2332 (N): the module's ignition as the provider reports it (false: the mod shut it down or refused its ignition).</summary>
        public bool Ignited { get; set; } = true;

        /// <summary>Plan 2332 (N): the module's status line as the provider reports it (what its flameout or refused ignition wrote).</summary>
        public string? Status { get; set; }

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        /// <summary>The engine a part definition runs as in the editor: the same numbers as the flight part (533.3418 kN, a fixed mass flow).</summary>
        public ExternalEngineState? EditorEngineState(PartDefinition definition, int moduleIndex) =>
            ReadsEditor && definition.Name == "rfEngineTest" && moduleIndex == 0 ? Engine() : null;

        private ExternalEngineState Engine() =>
            new(533.3418, 0, new List<(double Time, double Isp)> { (0, 260), (1, 240) },
                new List<PropellantEntry> { new("SolidFuel", 1.0) }, Ignited: Ignited, FlameOut: FlameOut, IgnitionsLeft: null,
                EngineId: "Engine", EngineType: "SolidFuel")
            {
                ThrottleLocked = ThrottleLocked,
                AllowShutdown = AllowShutdown,
                Status = Status,
            };

        public bool SuppliesModule(string moduleName) => moduleName == "ModuleEnginesRF";

        /// <summary>Plan 2332 (L2): the provider steps the session ran (the engine state changes between them, not within one).</summary>
        public int StepCalls { get; private set; }

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) => StepCalls++;

        /// <summary>Plan 2332 (L2): the session steps the flight while this is true (a provider of addons and scenarios; the native host's is true too).</summary>
        public bool WantsFlightSteps => true;

        /// <summary>Plan 2332 (L2): the flight lookups the sim made (<see cref="EngineState"/>), for the per-frame call count.</summary>
        public int EngineStateCalls { get; private set; }

        public ExternalEngineState? EngineState(string partId, int moduleIndex)
        {
            EngineStateCalls++;
            return ReadsFlight && moduleIndex == 0 ? Engine() : null;
        }
    }

    /// <summary>Plan 2332 (K): the engine of <see cref="EngineConfig"/> without its own 2 t tank, for the editor's stage analysis (the draft carries the tank).</summary>
    private const string BareEngineConfig = """
        PART
        {
            name = rfEngineTest
            title = Test RF Engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEnginesRF
                thrustVectorTransformName = thrustTransform
            }
        }
        """;

    /// <summary>Plan 2332 (K): a 2 t SolidFuel tank (400 units at 5 kg a unit) for the editor's stage analysis.</summary>
    private const string TankConfig = """
        PART
        {
            name = rfTankTest
            title = Test RF Tank
            category = Propulsion
            mass = 0.1
            RESOURCE
            {
                name = SolidFuel
                amount = 400
                maxAmount = 400
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    /// <summary>Plan 2332 (K): the one-stage editor draft of the engine (root) and a 2 t tank, a 0.1 t tank and the engine's 0.5 t: 2.6 t wet, 0.6 t dry.</summary>
    private static EditorAssemblyDraft OneStageDraft()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.InsertRoot("rfEngineTest", Pose.Identity, massTonnes: 0.5);
        var down = new Periapsis.Data.Parts.AttachmentNode("node_stack_bottom", 0, -0.3, 0, 0, -1, 0, null);
        var up = new Periapsis.Data.Parts.AttachmentNode("node_stack_top", 0, 0.3, 0, 0, 1, 0, null);
        var tankId = draft.AttachAt(rootId, down, "rfTankTest", up, new Pose(new Vec3(0, -0.6, 0), Quat.Identity), 0.1);
        draft.AddStage();
        draft.AssignStage(rootId, 0);
        draft.AssignStage(tankId, 0);
        return draft;
    }

    /// <summary>Plan 2332 (K): the stage rows of <see cref="OneStageDraft"/> in the editor, with the provider as set.</summary>
    private static IReadOnlyList<EditorStageAnalysis.StageAnalysisRow> EditorRows()
    {
        var catalogue = PartCatalogue.FromText(BareEngineConfig + "\n" + TankConfig);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(DensityText));
        return EditorStageAnalysis.Analyse(OneStageDraft(), catalogue.ByName, densities, EditorStaging.HomeBodyMu, EditorStaging.HomeBodyRadiusMetres);
    }

    [Fact]
    public void The_editor_stage_of_a_supplied_engine_has_its_delta_v_and_thrust_to_weight()
    {
        ExternalModules.Provider = new RfEngine { ReadsFlight = false };
        var row = EditorRows().Single();
        // m0 = 0.5 + 0.1 t of parts and 2 t of fuel; m1 = the dry 0.6 t; g from the launch body's gravity parameter and radius.
        var g = EditorStaging.HomeBodyMu / (EditorStaging.HomeBodyRadiusMetres * EditorStaging.HomeBodyRadiusMetres);
        var wetKg = 2600.0;
        // The readout's thrust is at 1 atm: a fixed mass flow gives the rated thrust times Isp(sea) / Isp(vacuum) (240 / 260), not the rated thrust.
        var expectedTwr = 533_341.8 * (240.0 / 260.0) / (wetKg * g);
        var expectedDeltaV = 260.0 * 9.80665 * System.Math.Log(wetKg / 600.0);
        Assert.True(System.Math.Abs(row.ThrustToWeightRatio / expectedTwr - 1.0) < 0.01, $"TWR {row.ThrustToWeightRatio}, expected {expectedTwr}");
        Assert.True(row.DeltaVMetresPerSecond > 0, $"delta-v {row.DeltaVMetresPerSecond} m/s");
        Assert.True(System.Math.Abs(row.DeltaVMetresPerSecond / expectedDeltaV - 1.0) < 0.05, $"delta-v {row.DeltaVMetresPerSecond} m/s, expected {expectedDeltaV}");
    }

    [Fact]
    public void Without_an_editor_state_a_supplied_engine_in_the_editor_has_no_delta_v()
    {
        // The negative control: neither the flight part nor the editor part reads the engine (today's behaviour before slice K).
        ExternalModules.Provider = new RfEngine { ReadsFlight = false, ReadsEditor = false };
        var row = EditorRows().Single();
        Assert.True(System.Math.Abs(row.DeltaVMetresPerSecond) < 1e-9, $"delta-v {row.DeltaVMetresPerSecond} m/s");
        Assert.True(System.Math.Abs(row.ThrustToWeightRatio) < 1e-9, $"TWR {row.ThrustToWeightRatio}");
    }

    /// <summary>Plan 2332 (L): a probe core (a <c>ModuleCommand</c> that needs no crew) for the staged craft: a lone engine has only partial control and cannot stage.</summary>
    private const string PodConfig = """
        PART
        {
            name = rfPodTest
            title = Test RF Probe Core
            category = Pods
            mass = 0.1
            MODULE
            {
                name = ModuleCommand
            }
        }
        """;

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(EngineConfig);

    /// <summary>The catalogue of a staged craft: the engine and its probe core (a catalogue that models command parts judges a craft without one as lost).</summary>
    private static PartCatalogue StagedCatalogue() => PartCatalogue.FromText(EngineConfig + "\n" + PodConfig);

    private static SimpleThruster? Burn()
    {
        var parts = new[] { new CraftAssemblyPart("rf1", "rfEngineTest", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0) };
        return ActiveEngines.BuildThruster(parts, new HashSet<string>(StringComparer.Ordinal) { "rf1" }, Catalogue().ByName);
    }

    [Fact]
    public void A_supplied_engine_burns_the_thrust_its_provider_reads()
    {
        ExternalModules.Provider = new RfEngine();
        var thruster = Burn();
        Assert.NotNull(thruster);
        // 533.3418 kN at full throttle, within 0.1 % (the thruster's own number, not the config's: the config has none).
        Assert.True(System.Math.Abs(thruster!.ThrustForceNewtons / 533_341.8 - 1.0) < 1e-3, $"thrust {thruster.ThrustForceNewtons} N");
    }

    [Fact]
    public void A_module_the_provider_does_not_read_as_an_engine_is_no_engine()
    {
        ExternalModules.Provider = null;
        var thruster = Burn();
        Assert.True(thruster is null || System.Math.Abs(thruster.ThrustForceNewtons) < 1e-9);
    }

    [Fact]
    public void A_flamed_out_supplied_engine_gives_no_thrust()
    {
        ExternalModules.Provider = new RfEngine { FlameOut = true };
        var thruster = Burn();
        Assert.True(thruster is null || System.Math.Abs(thruster.ThrustForceNewtons) < 1e-9);
    }

    [Fact]
    public void The_engine_module_is_an_engine_by_name_and_by_state()
    {
        ExternalModules.Provider = new RfEngine();
        Assert.True(EngineModuleNames.IsEngine("ModuleEnginesRF"));
        Assert.True(EngineModuleNames.IsEngine("ModuleEnginesRF", "rf1", 0));
        Assert.False(EngineModuleNames.IsEngine("ModuleEnginesRF", "rf1", 1)); // no state at that index
        Assert.True(EngineModuleNames.IsEngine("ModuleEngines"));
        Assert.False(EngineModuleNames.IsEngine("ModuleRCS"));
    }

    /// <summary>A pad session of the engine and its propellant, with the provider set.</summary>
    private static DemoFreePlaySession PadCraft(bool staged = false)
    {
        var catalogue = staged ? StagedCatalogue() : Catalogue();
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(DensityText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-2332f-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "rf.craft");
        // Plan 2332 (L): a staged part lights on a stage press (istg = 0, as the solid booster craft of plan 411 has it).
        var stage = staged ? "\tistg = 0\n\tdstg = 0\n" : "";
        // The pod is in no stage (istg = -1, as the plan 411 craft's command pod is), so the engine's stage 0 is the craft's first press.
        var pod = staged ? "\nPART\n{\n\tpart = rfPodTest_2\n\tpos = 0,1,0\n\trot = 0,0,0,1\n\tistg = -1\n}\n" : "";
        File.WriteAllText(path, "ship = Rf Test\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = rfEngineTest_1\n\tpos = 0,0,0\n\trot = 0,0,0,1\n" + stage + "}\n" + pod);
        return DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true,
            externalCraftPath: path,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            // Plan 2332 (L): a staged craft needs the attitude dynamics, which write the applied thrust (without a physics config the flat path reads zero).
            physicsConfig: staged ? DemoFreePlayRotationTests.MinimalPhysics() : null);
    }

    [Fact]
    public void A_pad_craft_of_a_supplied_engine_and_its_propellant_lifts_off()
    {
        ExternalModules.Provider = new RfEngine();
        var s = PadCraft();
        Assert.True(s.TryGetPrimaryAltitudes(out var start, out _));
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 100; i++)
            s.Step(0.05);
        Assert.True(s.TryGetPrimaryAltitudes(out var radar, out _));
        Assert.True(radar > start + 10.0, $"radar {start} -> {radar} m");
        Assert.True(s.ThrustForceNewtons > 500_000);
    }

    [Fact]
    public void A_supplied_engine_is_read_from_its_provider_once_not_every_frame_of_an_idle_craft()
    {
        // Plan 2332 (L2): the spool stamp of a supplied engine re-parsed its spec from the provider every frame. A lit engine at
        // throttle zero (a locked booster, so it is in the thruster groups) steps 60 frames; the provider's flight lookup must not
        // repeat for each of them.
        var provider = new RfEngine { ThrottleLocked = true };
        ExternalModules.Provider = provider;
        var (s, _) = StagedPadCraftAtThrottleZero();
        var before = provider.EngineStateCalls;
        var stepsBefore = provider.StepCalls;
        for (var i = 0; i < 60; i++)
            s.Step(0.05);
        var calls = provider.EngineStateCalls - before;
        var steps = provider.StepCalls - stepsBefore;
        // Two lookups of the one engine per provider step at most (the spool's, and plan 2332 (N)'s check that the mod did not shut it down), never one per
        // frame or per call: the frames of 60 steps are 60 provider steps, and the count is 2 for each.
        Assert.True(steps > 0 && calls <= 2 * steps, $"{calls} provider engine-state lookups for {steps} provider steps (one supplied engine)");
    }

    [Fact]
    public void A_flamed_out_pad_craft_stays_on_the_pad()
    {
        ExternalModules.Provider = new RfEngine { FlameOut = true };
        var s = PadCraft();
        Assert.True(s.TryGetPrimaryAltitudes(out var start, out _));
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 100; i++)
            s.Step(0.05);
        Assert.True(s.TryGetPrimaryAltitudes(out var radar, out _));
        Assert.True(System.Math.Abs(radar - start) < 0.5, $"radar {start} -> {radar} m");
    }

    /// <summary>Plan 2332 (L): the staged, locked engine's thrust with the throttle at zero, after one second (the control: the unlocked engine's).</summary>
    private static (DemoFreePlaySession Session, string Engine) StagedPadCraftAtThrottleZero()
    {
        var s = PadCraft(staged: true);
        var engine = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName == "rfEngineTest").PartInstanceId;
        s.SetControls(s.CurrentControls with { Throttle = 0.0, StageRequested = true });
        for (var i = 0; i < 20; i++)
            s.Step(0.05);
        return (s, engine);
    }

    [Fact]
    public void A_throttle_locked_supplied_engine_lights_only_when_staged_and_keeps_full_thrust_at_throttle_zero()
    {
        ExternalModules.Provider = new RfEngine { ThrottleLocked = true };
        var s = PadCraft(staged: true);
        var engine = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName == "rfEngineTest").PartInstanceId;
        // The throttle alone lights nothing: a locked engine waits for its stage press.
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 20; i++)
            s.Step(0.05);
        Assert.DoesNotContain(engine, s.BurningEnginePartIds);
        Assert.True(s.AppliedThrustNewtons < 1.0, $"thrust {s.AppliedThrustNewtons} N without staging");

        // The stage press lights it with the throttle at zero; the lock holds it at full thrust (533 kN rated, 240/260 of it at sea level).
        s.SetControls(s.CurrentControls with { Throttle = 0.0, StageRequested = true });
        for (var i = 0; i < 20; i++)
            s.Step(0.05);
        Assert.Contains(engine, s.BurningEnginePartIds);
        Assert.True(s.AppliedThrustNewtons > 400_000.0, $"thrust {s.AppliedThrustNewtons} N at throttle 0 after 1 s");
    }

    [Fact]
    public void An_unlocked_supplied_engine_staged_at_throttle_zero_gives_no_thrust()
    {
        // The negative control: the same staged engine without the lock follows the throttle, so zero throttle is zero thrust.
        ExternalModules.Provider = new RfEngine();
        var (s, _) = StagedPadCraftAtThrottleZero();
        Assert.True(s.AppliedThrustNewtons < 1.0, $"thrust {s.AppliedThrustNewtons} N at throttle 0");
    }

    [Fact]
    public void A_supplied_engine_that_cannot_shut_down_offers_no_shutdown_once_lit()
    {
        ExternalModules.Provider = new RfEngine { ThrottleLocked = true, AllowShutdown = false };
        var (s, engine) = StagedPadCraftAtThrottleZero();
        Assert.Contains(engine, s.BurningEnginePartIds);
        Assert.DoesNotContain(s.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, engine),
            a => a.ActionId == DemoFreePlaySession.ActionShutdownEngine);

        // The control: the same lit engine with allowShutdown on offers the shutdown.
        ExternalModules.Provider = new RfEngine { ThrottleLocked = true };
        var (open, openEngine) = StagedPadCraftAtThrottleZero();
        Assert.Contains(open.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, openEngine),
            a => a.ActionId == DemoFreePlaySession.ActionShutdownEngine);
    }

    /// <summary>Plan 2332 (N): the controlled vessel's activated part ids (the set the thruster is built from).</summary>
    private static bool IsActivated(DemoFreePlaySession s, string engine) =>
        s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].ActivatedPartIds?.Contains(engine) ?? false;

    /// <summary>Plan 2332 (N): how many messages the session holds with this body text.</summary>
    private static int MessagesWithBody(DemoFreePlaySession s, string body) =>
        s.Messages.NewestFirst().Count(m => m.Body == body);

    [Fact]
    public void A_supplied_engine_the_mod_shuts_down_leaves_the_activated_set_and_its_status_is_posted_once()
    {
        // The mod refused the ignition (no ignitions left) or flamed the engine out: the sim lit it on the stage press and the mod's own result stands.
        var provider = new RfEngine { ThrottleLocked = true };
        ExternalModules.Provider = provider;
        var (s, engine) = StagedPadCraftAtThrottleZero();
        Assert.Contains(engine, s.BurningEnginePartIds);
        Assert.True(s.AppliedThrustNewtons > 400_000.0, $"thrust {s.AppliedThrustNewtons} N before the mod shuts the engine down");

        provider.Ignited = false;
        provider.Status = "No ignitions";
        s.Step(0.05);
        Assert.False(IsActivated(s, engine), "the engine the mod shut down is still in the activated set");
        Assert.Equal(1, MessagesWithBody(s, "No ignitions"));

        // The thrust the physics applies follows the set from the next step (the step that found the shutdown applied the thrust it had).
        s.Step(0.05);
        Assert.True(s.AppliedThrustNewtons < 1.0, $"thrust {s.AppliedThrustNewtons} N after the mod shut the engine down");

        // Two more steps: the status is posted once per shut-down, not again.
        for (var i = 0; i < 2; i++)
            s.Step(0.05);
        Assert.Equal(1, MessagesWithBody(s, "No ignitions"));
        Assert.True(s.AppliedThrustNewtons < 1.0, $"thrust {s.AppliedThrustNewtons} N two steps later");
    }

    [Fact]
    public void A_supplied_engine_the_mod_keeps_lit_stays_lit_while_the_sim_holds_it()
    {
        // The control: the mod reports the engine lit throughout, so nothing shuts it down.
        ExternalModules.Provider = new RfEngine { ThrottleLocked = true };
        var (s, engine) = StagedPadCraftAtThrottleZero();
        for (var i = 0; i < 20; i++)
            s.Step(0.05);
        Assert.True(IsActivated(s, engine));
        Assert.True(s.AppliedThrustNewtons > 400_000.0, $"thrust {s.AppliedThrustNewtons} N");
    }

    [Fact]
    public void A_supplied_engine_the_mod_shut_down_relights_from_the_part_window_as_a_new_ignition()
    {
        var provider = new RfEngine { ThrottleLocked = true };
        ExternalModules.Provider = provider;
        var (s, engine) = StagedPadCraftAtThrottleZero();
        provider.Ignited = false;
        provider.Status = "No ignitions";
        s.Step(0.05);
        Assert.False(IsActivated(s, engine));

        // The part window's activate is a new ignition attempt: the part is back in the set and the mod is asked to light it again.
        provider.Ignited = true;
        Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, engine, DemoFreePlaySession.ActionActivatePart));
        for (var i = 0; i < 5; i++)
            s.Step(0.05);
        Assert.True(IsActivated(s, engine));
        Assert.True(s.AppliedThrustNewtons > 400_000.0, $"thrust {s.AppliedThrustNewtons} N after the relight");
    }
}
