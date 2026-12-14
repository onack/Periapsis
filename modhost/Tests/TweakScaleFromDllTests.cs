// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.ModHost.Native.Engine;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1750: TweakScale (part rescaling, 2.4.8.9) loaded from its own DLLs through the stand-ins. A test that needs a copy of the install with
/// <c>GameData/TweakScale/Plugins</c> (<c>PERIAPSIS_MOD_CORPUS</c>); skipped without it.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TweakScaleFromDllTests
{
    private readonly ITestOutputHelper _out;

    public TweakScaleFromDllTests(ITestOutputHelper o) => _out = o;

    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "TweakScale", "ModuleManager.4.2.3.dll" };

    /// <summary>The TweakScale copy the tests read: the first present mod set holding <see cref="Needs"/> (plan 2335).</summary>
    internal static string TweakScaleRoot() => ModTier.RootRequired(Needs);

    private static readonly string[] TweakScaleDlls = { "KSPe.Light.TweakScale.dll", "Scale.dll", "999_Scale_Redist.dll", "TweakScale.WatchDog.dll" };

    /// <summary>
    /// Plan 1753: the TweakScale folder loads through the layer's loader with every type of its assemblies loadable (the monolithic engine name is
    /// answered by its forwarder: before it, 37 types of these DLLs failed with 0x80131509, and their addons never started).
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void TweakScale_assemblies_load_every_type_through_the_layer()
    {
        var gameData = Path.Combine(TweakScaleRoot()!, "GameData");
        var loader = NativeModLoader.Load(gameData, "TweakScale");
        var names = loader.Assemblies.Select(a => a.GetName().Name).ToArray();
        foreach (var dll in TweakScaleDlls.Where(d => d != "999_Scale_Redist.dll"))
            Assert.Contains(Path.GetFileNameWithoutExtension(dll), names);
        foreach (var asm in loader.Assemblies)
            _ = asm.GetTypes(); // throws when a type fails to load
        Assert.DoesNotContain(loader.Failures, f => f.Reason.Contains("0x80131509", StringComparison.Ordinal));
        Assert.Contains(loader.Addons, t => t.Assembly.GetName().Name == "Scale");
    }

    /// <summary>
    /// Plan 2101: TweakScale's module on a stock gear (its patch gives every gear one) does not make the gear's model collider a mod wheel: the gear's wheel
    /// is the stock module's, and the layer reports no live wheel drive for it (the stand-in collider's spring of 0 left the aircraft on its hull).
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Stock_gear_with_a_TweakScale_module_is_no_collider_wheel()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var gear = data.Parts.Value!.ByName["SmallGearBay"];
            Assert.Contains(gear.SourceNode.Nodes, n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } v && v[0].Trim() == "ModuleWheelBase");
            Assert.True(provider.SuppliesModule("TweakScale"));
            Assert.Null(provider.ColliderWheelOf(gear));
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1768: a stock tank set to scale 2.5 in the editor (TweakScale's default is 1.25) reloads from its saved node at twice the size: the slider
    /// keeps 2.5 and the reported size ratio is the drawn model's (2.5 / 1.25). Mass, resources and attach nodes are not asserted (not yet applied).
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Tank_set_to_2_5_reloads_at_twice_the_drawn_size()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var def = data.Parts.Value!.ByName["fuelTank"];
            if (EditorLogic.fetch == null)
                EditorLogic.fetch = new UnityEngine.GameObject("EditorLogic").AddComponent<EditorLogic>();
            var fieldId = ExternalModules.EditorFields(def, null).Single(f => f.Name == "tweakScale").Id;
            var saved = ExternalModules.SetEditorField(def, null, fieldId, 2.5, out var error);
            Assert.Null(error);
            Assert.NotNull(saved);
            var slider = ExternalModules.EditorFields(def, saved!).Single(f => f.Name == "tweakScale");
            Assert.True(Math.Abs(slider.Value - 2.5) < 1e-6, $"slider {slider.Value}");
            var scale = ExternalModules.PartScale(def, saved);
            Assert.NotNull(scale);
            Assert.True(Math.Abs(scale!.ScaleRatio - 2.0) < 1e-6, $"ratio {scale.ScaleRatio}");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1771: a stock tank set to 2.5 holds 8x its stock capacity (TweakScale's Part exponent for resources is 3, the drawn size ratio 2.0). The
    /// capacities are the stand-in part's RESOURCE list, built from the config, which the mod scales; reported through <see cref="ExternalPartScale"/>.
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Tank_set_to_2_5_holds_eight_times_its_stock_fuel()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var def = data.Parts.Value!.ByName["fuelTank"];
            if (EditorLogic.fetch == null)
                EditorLogic.fetch = new UnityEngine.GameObject("EditorLogic").AddComponent<EditorLogic>();
            var stock = ExternalModules.PartScale(def, null);
            Assert.NotNull(stock);
            var fieldId = ExternalModules.EditorFields(def, null).Single(f => f.Name == "tweakScale").Id;
            var saved = ExternalModules.SetEditorField(def, null, fieldId, 2.5, out var error);
            Assert.Null(error);
            var scaled = ExternalModules.PartScale(def, saved);
            Assert.NotNull(scaled);
            _out.WriteLine("stock "+ string.Join(", ", stock!.ResourceMaxAmounts.Select(kv => kv.Key + "=" + kv.Value)));
            _out.WriteLine("2.5 " + string.Join(", ", scaled!.ResourceMaxAmounts.Select(kv => kv.Key + "=" + kv.Value)));
            Assert.NotEmpty(stock.ResourceMaxAmounts);
            foreach (var (name, capacity) in stock.ResourceMaxAmounts)
                Assert.True(System.Math.Abs(scaled.ResourceMaxAmounts[name] / capacity - 8.0) < 1e-3, $"{name}: {scaled.ResourceMaxAmounts[name]} vs {capacity}");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1771: a stock tank set to 2.5 weighs 8x its stock dry mass (TweakScale's Part mass exponent is 3). The mass is the module's
    /// <c>GetModuleMass</c>: <c>prefab.mass * (MassScale - 1)</c>, with <c>MassScale</c> the exponent's factor (8) written by the exponent block of the
    /// module's own key <c>TweakScale</c>.
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Tank_set_to_2_5_weighs_eight_times_its_stock_dry_mass()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var def = data.Parts.Value!.ByName["fuelTank"];
            if (EditorLogic.fetch == null)
                EditorLogic.fetch = new UnityEngine.GameObject("EditorLogic").AddComponent<EditorLogic>();
            var stock = ExternalModules.PartScale(def, null);
            Assert.NotNull(stock);
            var fieldId = ExternalModules.EditorFields(def, null).Single(f => f.Name == "tweakScale").Id;
            var saved = ExternalModules.SetEditorField(def, null, fieldId, 2.5, out var error);
            Assert.Null(error);
            var scaled = ExternalModules.PartScale(def, saved);
            Assert.NotNull(scaled);
            _out.WriteLine($"dry mass stock {stock!.MassTonnes} scaled {scaled!.MassTonnes}");
            Assert.True(System.Math.Abs(scaled.MassTonnes / stock.MassTonnes - 8.0) < 1e-3, $"mass {scaled.MassTonnes} vs {stock.MassTonnes}");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1775 and plan 1776: a stock tank set to 2.5 has every attach node at twice its stock position (TweakScale's node move: the node's position times the
    /// rescale factor), on the editor's own set and on the reload from the saved state (the stack nodes the craft kept). The node loop runs; it needed the
    /// editor scene flag, which the throwaway editor part now runs under (TweakScale's first step moves the nodes only with it).
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Tank_set_to_2_5_moves_its_attach_nodes_with_it()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var def = data.Parts.Value!.ByName["fuelTank"];
            if (EditorLogic.fetch == null)
                EditorLogic.fetch = new UnityEngine.GameObject("EditorLogic").AddComponent<EditorLogic>();
            var stock = ExternalModules.PartScale(def, null);
            Assert.NotNull(stock?.AttachNodePositions);
            var fieldId = ExternalModules.EditorFields(def, null).Single(f => f.Name == "tweakScale").Id;
            var saved = ExternalModules.SetEditorField(def, null, fieldId, 2.5, out var error);
            Assert.Null(error);
            var scaled = ExternalModules.PartScale(def, saved);
            Assert.NotNull(scaled?.AttachNodePositions);
            _out.WriteLine("stock " + string.Join(", ", stock!.AttachNodePositions!.Select(kv => $"{kv.Key}=({kv.Value.X},{kv.Value.Y},{kv.Value.Z})")));
            _out.WriteLine("2.5 " + string.Join(", ", scaled!.AttachNodePositions!.Select(kv => $"{kv.Key}=({kv.Value.X},{kv.Value.Y},{kv.Value.Z})")));
            Assert.NotEmpty(stock.AttachNodePositions!);
            foreach (var (id, p) in stock.AttachNodePositions!)
            {
                var q = scaled.AttachNodePositions![id];
                Assert.True(System.Math.Abs(q.Y - p.Y * 2.0) < 1e-3 && System.Math.Abs(q.X - p.X * 2.0) < 1e-3 && System.Math.Abs(q.Z - p.Z * 2.0) < 1e-3,
                    $"node {id}: ({q.X},{q.Y},{q.Z}) vs stock ({p.X},{p.Y},{p.Z})");
            }
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>Plan 1768: TweakScale's toolbar icon PNGs decode through the stand-in <c>LoadImage</c> (KSPe refuses a file that does not).</summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Toolbar_icon_pngs_decode_through_the_stand_in()
    {
        var dir = Path.Combine(TweakScaleRoot()!, "GameData", "TweakScale", "PluginData", "Icons");
        foreach (var file in Directory.GetFiles(dir, "*.png"))
        {
            var tex = new UnityEngine.Texture2D(1, 1);
            Assert.True(UnityEngine.ImageConversion.LoadImage(tex, File.ReadAllBytes(file)), Path.GetFileName(file));
            _out.WriteLine($"{Path.GetFileName(file)} {tex.width}x{tex.height}");
        }
    }

    /// <summary>
    /// Plan 1768: TweakScale's toolbar icon type (<c>TweakScale.GUI.Icons</c>) initialises without an exception. Its type initialiser reads KSPe's
    /// install root, which walks up from the engine assembly's location to a <c>GameData</c> folder.
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Icons_type_initialiser_runs_without_exception()
    {
        var gameData = Path.Combine(TweakScaleRoot()!, "GameData");
        // The host sets the install root when a world starts; the stand-in's location answers from it.
        using var roots = Periapsis.ModHost.Native.Game.ModWriteOverlay.Restoring(); // plan 1912: put back when the test ends
        Periapsis.ModHost.Native.Game.GameHooks.InstallRoot = Path.GetFullPath(TweakScaleRoot()!) + Path.DirectorySeparatorChar;
        var loader = NativeModLoader.Load(gameData, "TweakScale");
        var icons = loader.Assemblies.SelectMany(a => a.GetTypes()).Single(t => t.FullName == "TweakScale.GUI.Icons");
        // Plan 1789: the test keeps the run's own working folder (not the install); mod code runs in the provider's install-folder scope, as a real
        // start does. Without the scope KSPe's icon path is relative and the initialiser throws ("Invalid content while reading file
        // GameData\TweakScale\PluginData\Icons\Scale_Off", measured from the test folder).
        var provider = new NativeModuleProvider(TweakScaleRoot()!);
        var cwd = Environment.CurrentDirectory;
        Assert.NotEqual(Path.GetFullPath(TweakScaleRoot()!).TrimEnd('\\', '/'), cwd.TrimEnd('\\', '/'));
        provider.RunInInstallFolder(() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(icons.TypeHandle));
        Assert.Equal(cwd, Environment.CurrentDirectory);
    }

    /// <summary>
    /// Plan 1789: ModuleManager is listed in <c>AssemblyLoader.loadedAssemblies</c> with its name and the version of its DLL in GameData (the native layer
    /// replaces its patcher, and TweakScale's watch dog says "There's no Module Manager on this KSP installation!" without the entry). The entry's
    /// assembly is non-null (the watch dog reads its name): a null one threw a NullReferenceException in the check.
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void ModuleManager_is_listed_from_its_dll()
    {
        var root = TweakScaleRoot()!;
        using var roots = Periapsis.ModHost.Native.Game.ModWriteOverlay.Restoring(); // plan 1912: put back when the test ends
        Periapsis.ModHost.Native.Game.GameHooks.InstallRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        if (!File.Exists(Path.Combine(root, "GameData", "ModuleManager.4.2.3.dll")))
            return; // this copy has no ModuleManager (the check is for the modtest copy)
        var loader = NativeModLoader.Load(Path.Combine(root, "GameData"), "TweakScale");
        AssemblyLoader.PeriapsisSetAssemblies(loader.Assemblies.ToList());
        var mm = AssemblyLoader.loadedAssemblies.Single(a => a.name == "ModuleManager");
        Assert.NotNull(mm.assembly);
        Assert.Equal("ModuleManager", mm.assembly.GetName().Name);
        Assert.Equal(4, mm.versionMajor);
        Assert.Equal(2, mm.versionMinor);
        Assert.Equal("ModuleManager.4.2.3", mm.dllName);
    }

    /// <summary>
    /// Plan 1923: a scaled part's prefab is built in the loading scene's flags, so its TweakScale module's OnAwake does not call Setup while the module
    /// is added. Under the editor's flag that Setup read the prefab's ScaleType before SetupPrefab (in OnLoad, after the adding) had set it, and
    /// SetupFromConfig threw on the null: one NullReferenceException per part built in an editor scene (17 to 18 in the MechJeb ascent run).
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Prefab_of_a_scaled_part_is_built_without_a_setup_in_the_editor_scene()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        var editorBefore = HighLogic.LoadedSceneIsEditor;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var def = data.Parts.Value!.ByName["fuelTank"];
            HighLogic.LoadedSceneIsEditor = true;
            Assert.NotNull(ExternalModules.PartScale(def, null));
            var log = EngineRuntime.Current.Log;
            Assert.DoesNotContain(log, l => l.Text.Contains("SetupFromConfig", StringComparison.Ordinal)
                                            || l.Text.Contains("Scaletype==null", StringComparison.Ordinal));
        }
        finally
        {
            HighLogic.LoadedSceneIsEditor = editorBefore;
        }
    }

    /// <summary>
    /// Plan 2151 (the plan 1844 known bug, "OnStart and Update throw on every part and the Houston window stays up"): a scaled part in a flight scene
    /// starts and updates without a throw, its module holds a scaler (built by <c>Setup</c> in OnLoad, which needs the part's <c>partInfo</c> and the
    /// prefab's ScaleType), the prefab's module holds one too, and TweakScale's start-up check shows no "Missing DLLs" or other Show Stopper window
    /// (its log line says "was displayed"). The editor scene's throwaway part is built first, under the editor flags.
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Scaled_part_starts_and_updates_with_a_scaler_and_no_error_window()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var gameData = Path.Combine(root, "GameData");
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        var editorBefore = HighLogic.LoadedSceneIsEditor;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var definition = data.Parts.Value!.ByName["fuelTank"];
            HighLogic.LoadedSceneIsEditor = true;
            Assert.NotNull(ExternalModules.PartScale(definition, null));
            HighLogic.LoadedSceneIsEditor = false;

            // A flight part in a world of its own, with the addons started as a game start does (TweakScale's start-up check runs there).
            // KSP-Recall is part of the standard set: TweakScale's start-up check looks its version class up by name and shows a Show Stopper window
            // when it is missing (the original's behaviour; without Recall in the set that window is right).
            var loader = NativeModLoader.Load(gameData, "TweakScale", "999_KSP-Recall");
            var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
            var lines = new List<string>();
            world.Runtime.LogSink = (kind, text) =>
            {
                if (kind != LogKind.Info || text.Contains("Houston", StringComparison.Ordinal) || text.Contains("was displayed", StringComparison.Ordinal))
                    lines.Add(kind + ": " + text.Split('\n')[0].Trim());
            };
            world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
            var once = new HashSet<Type>();
            NativePartHost host = null!;
            provider.RunInInstallFolder(() => // mod code runs in the install folder, as a real start does (KSP-Recall checks its working folder)
            {
                loader.StartAddons(KSPAddon.Startup.Instantly, once);
                loader.StartAddons(KSPAddon.Startup.MainMenu, once);
                world.Tick(0.02);
                host = NativePartHost.Create(world, definition, n => loader.Resolve(n, force: true), 600, new List<(string, double)>(), PartModule.StartState.PreLaunch);
                for (var i = 0; i < 5; i++)
                    world.Tick(0.02); // Update: TweakScale's UpdateFirst runs on the first one
            });

            var module = host.Part.Modules.Cast<PartModule>().Single(m => m.GetType().Name == "TweakScale");
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (var l in lines) _out.WriteLine(l);
            Assert.NotNull(module.GetType().GetField("scaler", all)!.GetValue(module));
            var prefabModule = host.Part.partInfo.partPrefab.Modules.Cast<PartModule>().Single(m => m.GetType().Name == "TweakScale");
            Assert.NotNull(prefabModule.GetType().GetField("scaler", all)!.GetValue(prefabModule));
            Assert.DoesNotContain(lines, l => l.StartsWith("Exception", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.Contains("was displayed", StringComparison.Ordinal) || l.Contains("Houston", StringComparison.Ordinal));
            Assert.DoesNotContain(EngineRuntime.Current.Log, l => l.Kind == LogKind.Exception);
        }
        finally
        {
            HighLogic.LoadedSceneIsEditor = editorBefore;
            ExternalModules.Provider = null;
        }
    }

    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void TweakScale_dlls_are_counted_with_their_denominators()
    {
        var gameData = Path.Combine(TweakScaleRoot()!, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        // Plan 1776: the count is what is installed (the release zip carries the Scale.PartDB.* plugins too), not a fixed list of four.
        var installed = Directory.GetFiles(Path.Combine(gameData, "TweakScale"), "*.dll", SearchOption.AllDirectories)
            .Concat(File.Exists(Path.Combine(gameData, "999_Scale_Redist.dll")) ? new[] { Path.Combine(gameData, "999_Scale_Redist.dll") } : Array.Empty<string>())
            .Select(Path.GetFileName).ToList();
        Assert.Contains("KSPe.Light.TweakScale.dll", installed);
        Assert.Contains("999_Scale_Redist.dll", installed);
        var mine = rows.Where(r => installed.Contains(r.Dll, StringComparer.Ordinal)).ToList();
        _out.WriteLine(NativeLoadCensus.Format(mine, Array.Empty<NativeCensusMissing>(), 40));
        var lines = mine.Select(r => $"{r.Dll}\ttypes {r.TypesDefined - r.TypesFailed}/{r.TypesDefined}\tmethods {r.Methods - r.MethodsFailed}/{r.Methods}" +
                                     $"\tstand-in refs {r.StandInRefs - r.StandInMissing}/{r.StandInRefs}\tgame missing {r.GameMissing}\terror {r.Error ?? "none"}");
        foreach (var l in lines) _out.WriteLine(l);
        if (Environment.GetEnvironmentVariable("PERIAPSIS_CENSUS_OUT") is { Length: > 0 } file)
            File.WriteAllText(file, string.Join(Environment.NewLine, lines) + Environment.NewLine + NativeLoadCensus.Format(mine, missing, int.MaxValue));

        Assert.Equal(installed.Count, mine.Count);
        foreach (var r in mine)
            Assert.Null(r.Error);
        // Plan 1750: the IMGUI, text and input names the monolithic UnityEngine reference carries are forwarded, so none is reported missing any more.
        foreach (var name in ModAssemblyRewriter.UnityEngineForwards.Keys)
            Assert.DoesNotContain(missing, m => m.Member.StartsWith("UnityEngine!" + name, StringComparison.Ordinal)
                                                && m.Dlls.Any(d => TweakScaleDlls.Contains(d, StringComparer.Ordinal)));
    }

    /// <summary>
    /// Plan 1928: once the world is made, every entry of the loader's list has a prefab, so the coroutines that walk the list from their first frame
    /// (TweakScale's dry-cost writer and its companions' sanity checks) find no null <c>partPrefab</c>. A light prefab (made before any addon starts)
    /// has no module, so those walks count the part and write nothing; the part spawned in the test keeps its full prefab.
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Every_loaded_part_has_a_prefab_once_the_world_is_made_and_a_light_one_has_no_module()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var def = data.Parts.Value!.ByName["fuelTank"];
            ExternalModules.PartScale(def, null); // makes the world (and the light prefabs) and the fuel tank's full prefab
            var entries = PartLoader.LoadedPartsList;
            Assert.NotEmpty(entries);
            Assert.DoesNotContain(entries, a => a.partPrefab is null);
            var light = entries.Where(a => a.partPrefab is not null && NativePartHost.IsLightPrefab(a.partPrefab)).ToList();
            Assert.NotEmpty(light);
            // Plan 2360: only the game's command or person module, when the config names one (the kind of part a mod's walk asks about).
            Assert.All(light, a => Assert.All(a.partPrefab!.Modules.Cast<PartModule>(), m => Assert.True(m is ModuleCommand or KerbalEVA, m?.GetType().Name)));
            var fuelTank = PartLoader.getPartInfoByName("fuelTank")?.partPrefab;
            Assert.NotNull(fuelTank);
            Assert.False(NativePartHost.IsLightPrefab(fuelTank!), "the part spawned in the test keeps its full prefab, not a light one");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>The numbers of a stock tank set to 2.5 in one world, and the failures that world logged.</summary>
    private sealed record TankInWorld(double StockMass, double ScaledMass, double ScaleRatio, IReadOnlyList<string> Resources, IReadOnlyList<string> Problems);

    private static TankInWorld TankSetTo2_5InANewWorld()
    {
        var root = Path.GetFullPath(TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var data = BootstrapData.Fresh(root, parallel: false);
            var def = data.Parts.Value!.ByName["fuelTank"];
            if (EditorLogic.fetch == null)
                EditorLogic.fetch = new UnityEngine.GameObject("EditorLogic").AddComponent<EditorLogic>();
            var stock = ExternalModules.PartScale(def, null);
            Assert.NotNull(stock);
            var fieldId = ExternalModules.EditorFields(def, null).Single(f => f.Name == "tweakScale").Id;
            var saved = ExternalModules.SetEditorField(def, null, fieldId, 2.5, out var error);
            Assert.Null(error);
            var scaled = ExternalModules.PartScale(def, saved);
            Assert.NotNull(scaled);
            var problems = EngineRuntime.Current.Log
                .Where(l => l.Kind == LogKind.Exception || l.Text.Contains("already loaded", StringComparison.Ordinal))
                .Select(l => l.Text.Split('\n')[0])
                .ToList();
            var resources = scaled!.ResourceMaxAmounts.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value).ToList();
            return new TankInWorld(stock!.MassTonnes, scaled.MassTonnes, scaled.ScaleRatio, resources, problems);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1973: a second world in the same process gives what the first gives. The first world's TweakScale copy of its PluginData library stayed
    /// listed as "already loaded" and its scaler was built from the old types, so the second tank kept its stock mass, resources and size (the three
    /// failures of this class after <c>Tank_set_to_2_5_holds_eight_times_its_stock_fuel</c>). The second world must also log no "already loaded" line and
    /// no <c>MissingMethodException</c> of its own.
    /// </summary>
    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Second_world_scales_the_tank_like_the_first()
    {
        var first = TankSetTo2_5InANewWorld();
        var second = TankSetTo2_5InANewWorld();
        _out.WriteLine($"first: stock {first.StockMass} scaled {first.ScaledMass} ratio {first.ScaleRatio} [{string.Join(", ", first.Resources)}]");
        _out.WriteLine($"second: stock {second.StockMass} scaled {second.ScaledMass} ratio {second.ScaleRatio} [{string.Join(", ", second.Resources)}]");
        Assert.True(Math.Abs(first.ScaleRatio - 2.0) < 1e-6, $"first ratio {first.ScaleRatio}");
        Assert.True(Math.Abs(second.ScaleRatio - first.ScaleRatio) < 1e-6, $"second ratio {second.ScaleRatio} vs first {first.ScaleRatio}");
        Assert.True(Math.Abs(second.ScaledMass - first.ScaledMass) < 1e-6, $"second mass {second.ScaledMass} vs first {first.ScaledMass}");
        Assert.True(Math.Abs(second.ScaledMass / second.StockMass - 8.0) < 1e-3, $"second mass ratio {second.ScaledMass / second.StockMass}");
        Assert.Equal(first.Resources, second.Resources);
        Assert.DoesNotContain(second.Problems, p => p.Contains("already loaded", StringComparison.Ordinal));
        Assert.DoesNotContain(second.Problems, p => p.Contains("MissingMethodException", StringComparison.Ordinal));
    }
}
