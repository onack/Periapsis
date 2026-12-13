// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1642: the autopilot mod and the flight engineer from their own DLLs, on a stock pod that the corpus's "for all" patch gives both modules
/// (MechJebAndEngineerForAll.cfg). The modules run in flight, their toolbar buttons reach the provider (one through the toolbar wrapper), a press opens
/// their windows, and the flight engineer's editor overlay draws in the editor; every mod exception is a failure. The mods write settings beside
/// themselves, so their DLLs run from a copy of their folders (<see cref="CorpusCopy"/>), never the corpus.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FlightComputerModsTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2", "KerbalEngineer" };

    internal static readonly string[] Folders = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2", "KerbalEngineer" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public FlightComputerModsTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private (NativeModuleProvider Provider, List<string> Exceptions) Provider()
    {
        var exceptions = new List<string>();
        var provider = CorpusCopy.Provider(Folders);
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
            // The autopilot catches its modules' exceptions and logs them as errors ("... threw an exception in ..."): those count too.
            else if (k == "Error" && t.Contains("threw an exception", StringComparison.Ordinal))
            {
                if (!exceptions.Any(e => e.StartsWith(t.Split('\n')[0], StringComparison.Ordinal)))
                    _out.WriteLine("[caught by the mod] " + string.Join(" / ", t.Split('\n').Take(8).Select(l => l.Trim())));
                exceptions.Add(t.Split('\n')[0]);
            }
        };
        return (provider, exceptions);
    }

    private void Dump(ExternalGuiWindow w) =>
        _out.WriteLine($"window '{w.Title}' owner={w.Owner} {w.Width:F0}x{w.Height:F0} {w.Elements.Count} elements: "
            + string.Join(" | ", w.Elements.Select(e => e.Text).Where(t => t.Length > 0).Take(16)));

    private void Report(NativeModuleProvider provider, List<string> exceptions)
    {
        foreach (var g in provider.Digest.Groups)
            _out.WriteLine($"  [exception] x{g.Count} {g.Type} at {g.Site} (mod frame {g.ModFrame})\n{g.FirstText}");
        Assert.Empty(exceptions);
    }

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2", "KerbalEngineer")]
    public void The_pod_modules_run_in_flight_and_their_toolbar_buttons_open_windows()
    {
        var (provider, exceptions) = Provider();
        Assert.True(provider.SuppliesModule("MechJebCore"));
        Assert.True(provider.SuppliesModule("FlightEngineerModule"));
        var (s, _) = NearFutureReactorTests.Fly(provider, "fuelTankSmallFlat");
        Step(s, 1.0);
        var buttons = provider.ToolbarButtons();
        foreach (var b in buttons)
            _out.WriteLine($"button {b.Key} owner={b.Owner} tex='{b.TextureName}' on={b.On}");

        // The flight engineer's readouts are up from the start (its display stack and the orbit and surface sections).
        var windows = provider.GuiWindows().Where(w => !w.Screen).ToList();
        foreach (var w in windows)
            Dump(w);
        Assert.Contains(windows, w => w.Owner.EndsWith("DisplayStack", StringComparison.Ordinal) && w.Elements.Any(e => e.Text.StartsWith("FLIGHT ENGINEER", StringComparison.Ordinal)));
        Assert.Contains(windows, w => w.Owner.EndsWith("SectionWindow", StringComparison.Ordinal) && w.Elements.Any(e => e.Text == "Apoapsis Height"));
        Assert.Contains(windows, w => w.Owner.EndsWith("SectionWindow", StringComparison.Ordinal) && w.Elements.Any(e => e.Text == "Situation"));

        // Both mods' buttons are on the toolbar. The toolbar wrapper's own owner button is not there: plan 1807 keeps its addons present but not started
        // (the owner's decision; SharedLibraryModsTests holds the same), so the plan 1642 expectation of a ToolbarControl_NS button is stale.
        Assert.Contains(buttons, b => b.Owner.EndsWith("FlightAppLauncher", StringComparison.Ordinal));
        Assert.DoesNotContain(buttons, b => b.Owner.StartsWith("ToolbarControl_NS", StringComparison.Ordinal));
        var mj = buttons.Single(b => b.Owner == "MuMech.MechJebModuleMenu");
        Assert.EndsWith("MechJeb2/Icons/MJ2", mj.TextureName, StringComparison.Ordinal);

        // The autopilot's button opens its main menu (pressed twice when the menu was already up; see After_the_editor_the_flight_autopilot_menu_opens).
        var wasUp = MenuState().Contains("stat=NORMAL", StringComparison.Ordinal) || MenuState().Contains("stat=OPENING", StringComparison.Ordinal);
        provider.ToolbarPress(mj.Key);
        StepUntilMenuSettles(s);
        if (wasUp)
        {
            provider.ToolbarPress(mj.Key);
            StepUntilMenuSettles(s);
        }
        var menu =provider.GuiWindows().Single(w => w.Owner == "MuMech.MechJebCore" && w.Title.StartsWith("MechJeb ", StringComparison.Ordinal));
        Dump(menu);
        Assert.Contains(menu.Elements, e => e.Text == "Ascent Guidance");
        Assert.Contains(menu.Elements, e => e.Text == "Maneuver Planner");

        // A readout window from the menu: its entry is a toggle; a click opens the window. Plan 1985: Orbit Info can already be open at the flight's
        // start (the first dump above lists it), and a click on an open one closes it, so the entry is one whose window is shut.
        var entry = menu.Elements.First(e => (e.Text is "Orbit Info" or "Vessel Info" or "Surface Info")
            && !provider.GuiWindows().Any(w => w.Owner == "MuMech.MechJebCore" && w.Title == e.Text));
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, entry.Key));
        Step(s, 0.2);
        var opened = provider.GuiWindows().Where(w => w.Owner == "MuMech.MechJebCore" && w.Title == entry.Text).ToList();
        foreach (var w in provider.GuiWindows().Where(w => w.Owner == "MuMech.MechJebCore"))
            Dump(w);
        Assert.Single(opened);
        Assert.NotEmpty(opened[0].Elements);
        Report(provider, exceptions);
    }

    /// <summary>
    /// A flight launched from the editor (the player's path): the editor's craft and its autopilot core go with the editor, the flight's core makes its
    /// own toolbar button, and its menu opens and draws (the editor's name cache was destroyed after the flight's cores woke, and the menu threw).
    /// </summary>
    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2", "KerbalEngineer")]
    public void After_the_editor_the_flight_autopilot_menu_opens()
    {
        var (provider, exceptions) = Provider();
        ExternalModules.Provider = provider;
        provider.EnterScene(ExternalScene.Editor);
        var catalogue = (_data = InstallDataCache.For(ModTier.RootRequired(Needs), r => BootstrapData.Fresh(r, parallel: false))).Parts.OrThrow().Value!;
        Assert.True(catalogue.TryGet("mk1pod_v2", out var pod));
        ((IExternalModuleProvider)provider).SupplyEditorCraft(new ExternalEditorCraft("Test Ship", false, new[] { new ExternalEditorCraftPart("e0", pod!, -1, null) }));
        for (var i = 0; i < 15; i++)
            provider.SceneStep(1.0 / 30.0);
        Assert.Contains(provider.ToolbarButtons(), b => b.Owner == "MuMech.MechJebModuleMenu");
        var (s, _) = NearFutureReactorTests.Fly(provider, "fuelTankSmallFlat");
        Step(s, 1.0);
        _out.WriteLine("menu " + MenuState());
        var mj = provider.ToolbarButtons().Single(b => b.Owner == "MuMech.MechJebModuleMenu");
        // The menu is sometimes already up when the flight starts (the mod's own window state; also seen in the harness [H: why]): the press then
        // closes it, and a second press opens it.
        var wasUp = MenuState().Contains("stat=NORMAL", StringComparison.Ordinal) || MenuState().Contains("stat=OPENING", StringComparison.Ordinal);
        provider.ToolbarPress(mj.Key);
        StepUntilMenuSettles(s);
        if (wasUp)
        {
            provider.ToolbarPress(mj.Key);
            StepUntilMenuSettles(s);
        }
        _out.WriteLine($"menu after press (was up: {wasUp}) " + MenuState());
        foreach (var w in provider.GuiWindows())
            Dump(w);
        Assert.Contains(provider.GuiWindows(), w => w.Owner == "MuMech.MechJebCore" && w.Elements.Any(e => e.Text == "Ascent Guidance"));
        Report(provider, exceptions);
    }

    /// <summary>
    /// Plan 1653: the flight engineer's simulation of the stock Kerbal X in the editor splits it into stages at its decouplers (before, one stage of
    /// all 73 parts: the stand-in ship had no attachment nodes, stages or decoupler modules). Its delta-v, once nonzero, must be within 10 % of ours.
    /// </summary>
    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2", "KerbalEngineer")]
    public void The_flight_engineer_stages_the_craft_like_our_staging()
    {
        var (provider, exceptions) = Provider();
        ExternalModules.Provider = provider;
        provider.SupplySceneBodies(new[]
        {
            new ExternalBody("Star", null, 2.616e8, 1.1723328e18, 432000, false, 0, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0)),
            new ExternalBody("Homeworld", "Star", 600000, 3.5316e12, 21549.425, true, 70000, 13599840256, 0, 0, 0, 0, 3.14, 0, (13599840256, 0, 0)) { Home = true },
        });
        provider.EnterScene(ExternalScene.Editor);
        var root = ModTier.RootRequired(Needs);
        var catalogue = (_data = InstallDataCache.For(root, r => BootstrapData.Fresh(r, parallel: false))).Parts.OrThrow().Value!;
        var doc = Periapsis.Data.Craft.CraftDocument.Parse(Periapsis.Data.Config.ConfigParser.ParseFile(Path.Combine(root, "Ships", "VAB", "Kerbal X.craft")).File!);
        var load = Assert.IsType<Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.LoadResult.Success>(Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.Load(doc, catalogue));
        var gameData = Path.Combine(root, "GameData");
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var decouplers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in catalogue.Parts)
            if (PartStagingEligibility.IsDecouplerOrClamp(def))
                decouplers.Add(def.JoinKey);
        var rows = Periapsis.Sim.Craft.EditorStageAnalysis.Analyse(load.Draft, catalogue.ByName, densities, 3.5316e12, 600000, decouplers, null);
        var ours = Periapsis.Sim.Craft.EditorStageAnalysis.TotalDeltaV(rows);
        if (Environment.GetEnvironmentVariable("PERIAPSIS_TEST_KER_DUMP") == "1")
            foreach (var flag in new[] { "dumpTree", "logOutput" })
                provider.Loader!.Assemblies.Single(a => a.GetName().Name == "KerbalEngineer").GetType("KerbalEngineer.VesselSimulator.SimManager", true)!
                    .GetField(flag, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.SetValue(null, true);
        ((IExternalModuleProvider)provider).SupplyEditorCraft(ExternalEditorCraft.FromDraft(load.Draft, n => catalogue.TryGet(n, out var d) ? d : null, "Kerbal X"));
        // Plan 1659: the mod simulates on a worker thread and publishes when done; on a loaded machine 60 frames were sometimes not enough (the batch
        // flake) [P]. Step until its stages hold the whole craft's mass, up to 20 s of wall time.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 60 || (EngineerStageMasses(provider).Sum() < 100 && waited.Elapsed.TotalSeconds < 20); i++)
        {
            provider.SceneStep(1.0 / 30.0);
            if (i >= 60)
                System.Threading.Thread.Sleep(20);
        }
        foreach (var part in provider.EditorShipParts.Select(h => h.Part))
            foreach (var m in part.Modules)
                if (m is ModuleEngines e)
                    _out.WriteLine($"engine {part.partInfo?.name} stage {part.inverseStage} enabled {e.isEnabled} operational {e.isOperational} flameout {e.flameout}");
        var stages = EngineerStages(provider);
        _out.WriteLine(stages);
        _out.WriteLine($"scene flags: flight {HighLogic.LoadedSceneIsFlight} editor {HighLogic.LoadedSceneIsEditor}");
        var theirs = EngineerTotalDeltaV(provider);
        _out.WriteLine($"Kerbal X vacuum delta-v: ours {ours:F1} m/s ({rows.Count} stages), the flight engineer's {theirs:F1} m/s ({theirs / ours:P1})");
        // Plan 1653: the craft splits at its decouplers. Plan 1659: its engines find their tanks (they read 0 because no engine was built: the stand-in
        // engine's thrust share list was empty), the fuel lines feed the core and the decouplers stop crossfeed: 6,638.8 against 6,662.4 m/s measured.
        Assert.True(EngineerStageMasses(provider).Count(m => m > 0.1) >= 4, "the flight engineer did not split the craft into stages");
        Assert.InRange(theirs, ours * 0.9, ours * 1.1);
        Report(provider, exceptions);
    }

    private static List<double> EngineerStageMasses(NativeModuleProvider provider)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var sim = provider.Loader!.Assemblies.Single(a => a.GetName().Name == "KerbalEngineer").GetType("KerbalEngineer.VesselSimulator.SimManager", true)!;
        var masses = new List<double>();
        if (sim.GetProperty("Stages", all)?.GetValue(null) is System.Collections.IEnumerable list)
            foreach (var st in list)
                if (st?.GetType().GetField("mass", all)?.GetValue(st) is double m)
                    masses.Add(m);
        return masses;
    }

    /// <summary>Plan 1653: the sum of the flight engineer's stage delta-v (its static simulation manager's stages).</summary>
    private static double EngineerTotalDeltaV(NativeModuleProvider provider)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var sim = provider.Loader!.Assemblies.Single(a => a.GetName().Name == "KerbalEngineer").GetType("KerbalEngineer.VesselSimulator.SimManager", true)!;
        var total = 0.0;
        if (sim.GetProperty("Stages", all)?.GetValue(null) is System.Collections.IEnumerable list)
            foreach (var st in list)
                if (st?.GetType().GetField("deltaV", all)?.GetValue(st) is double dv)
                    total += dv;
        return total;
    }

    /// <summary>Plan 1653: the flight engineer's simulated stages (reflection on the mod's own static simulation manager), one line each.</summary>
    internal static string EngineerStages(NativeModuleProvider provider)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var asm = provider.Loader!.Assemblies.Single(a => a.GetName().Name == "KerbalEngineer");
        var sim = asm.GetType("KerbalEngineer.VesselSimulator.SimManager", true)!;
        var lines = new List<string>();
        foreach (var f in sim.GetFields(all).Where(f => f.IsStatic))
        {
            var v = f.GetValue(null);
            if (v is System.Collections.IEnumerable list && v is not string)
            {
                var i = 0;
                foreach (var st in list)
                {
                    if (st is null) continue;
                    var vals = st.GetType().GetFields(all).Where(x => !x.IsStatic && (x.FieldType == typeof(double) || x.FieldType == typeof(int)))
                        .Select(x => $"{x.Name}={x.GetValue(st)}");
                    lines.Add($"{f.Name}[{i++}] {string.Join(" ", vals)}");
                }
            }
            else
                lines.Add($"{f.Name} = {v}");
            if (f.Name == "simulation" && v is not null)
                foreach (var g in v.GetType().GetFields(all).Where(g => !g.IsStatic))
                {
                    var x = g.GetValue(v);
                    if (x is System.Collections.ICollection c)
                    {
                        lines.Add($"  sim.{g.Name}: {c.Count}");
                        if (g.Name.Contains("ngine", StringComparison.Ordinal))
                            foreach (var e in c.Cast<object>().Take(3))
                                lines.Add("    " + string.Join(" ", e.GetType().GetFields(all).Where(h => !h.IsStatic).Select(h => $"{h.Name}={h.GetValue(e)}")));
                    }
                    else if (x is null || x.GetType().IsPrimitive || x is string)
                        lines.Add($"  sim.{g.Name} = {x}");
                }
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Plan 1985: the menu opens and closes by an animation (<c>windowProgr</c> runs from 0 to 1 or back, one second of <c>Time.deltaTime</c> a GUI pass),
    /// and a press while it runs does nothing (<c>ShowHideWindow</c> acts only when HIDDEN or NORMAL). A second press sent after a fixed 0.5 s was
    /// therefore sent mid-close and lost. Steps until the animation has ended (50 steps at 0.02 s; bounded at 4 s).
    /// </summary>
    private static void StepUntilMenuSettles(DemoFreePlaySession s)
    {
        for (var i = 0; i < 200 && (MenuState().Contains("stat=CLOSING", StringComparison.Ordinal) || MenuState().Contains("stat=OPENING", StringComparison.Ordinal)); i++)
            Step(s, 0.02);
    }

    /// <summary>The autopilot menu module's window state (reflection on the mod's own fields).</summary>
    private static string MenuState()
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var lines = new List<string>();
        foreach (var v in FlightGlobals.Vessels)
            foreach (var p in v.parts)
                foreach (var m in p.Modules)
                    if (m.GetType().Name == "MechJebCore" && m.GetType().GetField("_unorderedComputerModules", all)?.GetValue(m) is System.Collections.IList list)
                        foreach (var cm in list)
                            if (cm.GetType().Name == "MechJebModuleMenu")
                                lines.Add($"{v.vesselName}/{p.partInfo?.name}: stat={cm.GetType().GetField("windowStat", all)?.GetValue(cm)} button={cm.GetType().GetField("mjButton", all)?.GetValue(cm) is not null} " +
                                    $"enabled={cm.GetType().GetProperty("Enabled")?.GetValue(cm)} active={v == FlightGlobals.ActiveVessel}");
        return string.Join("; ", lines);
    }

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2", "KerbalEngineer")]
    public void The_flight_engineer_draws_its_build_overlay_in_the_editor()
    {
        var (provider, exceptions) = Provider();
        ExternalModules.Provider = provider;
        provider.SupplySceneBodies(new[]
        {
            new ExternalBody("Star", null, 2.616e8, 1.1723328e18, 432000, false, 0, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0)),
            new ExternalBody("Homeworld", "Star", 600000, 3.5316e12, 21549.425, true, 70000, 13599840256, 0, 0, 0, 0, 3.14, 0, (13599840256, 0, 0)) { Home = true },
        });
        provider.EnterScene(ExternalScene.Editor);
        var catalogue = (_data = InstallDataCache.For(ModTier.RootRequired(Needs), r => BootstrapData.Fresh(r, parallel: false))).Parts.OrThrow().Value!;
        var parts = new List<ExternalEditorCraftPart>();
        foreach (var name in new[] { "mk1pod_v2", "fuelTankSmallFlat", "liquidEngine" })
            if (catalogue.TryGet(name, out var d))
                parts.Add(new ExternalEditorCraftPart("e" + parts.Count, d, parts.Count - 1, null));
        Assert.Equal(3, parts.Count);
        ((IExternalModuleProvider)provider).SupplyEditorCraft(new ExternalEditorCraft("Test Ship", false, parts));
        for (var i = 0; i < 30; i++)
            provider.SceneStep(1.0 / 30.0);
        foreach (var b in provider.ToolbarButtons())
            _out.WriteLine($"button {b.Key} owner={b.Owner} tex='{b.TextureName}' on={b.On}");
        var ker = provider.ToolbarButtons().Single(b => b.Owner == "KerbalEngineer.Editor.BuildAppLauncher");
        provider.ToolbarPress(ker.Key);
        for (var i = 0; i < 15; i++)
            provider.SceneStep(1.0 / 30.0);
        foreach (var w in provider.GuiWindows())
            Dump(w);
        Assert.Contains(provider.GuiWindows(), w => w.Owner.StartsWith("KerbalEngineer.Editor", StringComparison.Ordinal));
        _out.WriteLine(EngineerStages(provider));
        Report(provider, exceptions);
    }
}
