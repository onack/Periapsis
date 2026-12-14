// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Testing;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// The all-in-one life-support and background-simulation mod (folder <c>GameData/Kerbalism</c>, plugin <c>Kerbalism.dll</c>, configs in
/// <c>GameData/KerbalismConfig</c>) on the native host: its plugin binds against the stand-ins, and it loads in the editor and in flight with no
/// exception. Install tier: skipped without a corpus that holds the mod (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KerbalismFromDllTests : IDisposable
{
    internal static readonly string[] Mods = { "000_Harmony", "KSPCommunityFixes", "ModuleManager.4.2.3.dll", "CommunityResourcePack", "Kerbalism", "KerbalismConfig" };
    private const string Dll = "Kerbalism.dll";

    private readonly ITestOutputHelper _out;

    public KerbalismFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    /// <summary>The install's bodies, as the head supplies them to the hub and editor (the mod's planner sorts them when its scenario loads).</summary>
    internal static void SupplyBodies(NativeModuleProvider provider)
    {
        var root = ModTier.Root("Kerbalism", "KerbalismConfig")!;
        var text = BootstrapData.Fresh(root, parallel: false).Bodies.OrThrow().Value!.ConfigText;
        var catalogue = Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text);
        var home = catalogue.Bodies[FlightSessionBootstrap.HomeBodyId].Name;
        IExternalModuleProvider asProvider = provider;
        asProvider.SupplySceneBodies(ExternalSceneBodies.From(catalogue, home));
        asProvider.SupplyAtmosphere(ExternalSceneBodies.Atmosphere(catalogue));
    }

    [ModFact("Kerbalism", "KerbalismConfig")]
    public void The_plugin_binds_against_the_stand_ins()
    {
        var gameData = Path.Combine(ModTier.Root("Kerbalism", "KerbalismConfig")!, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        var row = rows.Single(r => r.Dll == Dll);
        _out.WriteLine($"{row.Dll}: types {row.TypesDefined} (failed {row.TypesFailed}), methods {row.Methods} (failed {row.MethodsFailed}), " +
                       $"stand-in refs {row.StandInRefs} (missing {row.StandInMissing}), error {row.Error ?? "none"}");
        foreach (var m in missing.Where(m => m.Dlls.Contains(Dll)))
            _out.WriteLine("  still missing: " + m.Member);
        var path = Directory.GetFiles(gameData, Dll, SearchOption.AllDirectories).Single();
        foreach (var g in NativeLoadCensus.MethodGaps(path, out var methods))
            _out.WriteLine($"  blocked ({methods} methods): {g.Method} <- {string.Join(" | ", g.Missing.Select(r => r.Key))}");
        Assert.Null(row.Error);
        Assert.Equal(0, row.TypesFailed);
        Assert.Equal(0, row.MethodsFailed);
    }

    [ModFact("Kerbalism", "KerbalismConfig")]
    public void It_loads_in_the_editor_and_in_flight_without_an_exception()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var provider = CorpusCopy.Provider(Mods);
        var exceptions = new List<string>();
        var seen = new HashSet<string>();
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
            {
                if (!exceptions.Contains(t.Split('\n')[0]) || !seen.Contains(t))
                    _out.WriteLine("  [trace] " + string.Join("\n      ", t.Split('\n').Take(14)));
                seen.Add(t);
                exceptions.Add(t.Split('\n')[0]);
            }
            else if (k == "Error" && seen.Add(t))
                _out.WriteLine($"  [log {k}] " + string.Join("\n      ", t.Split('\n').Take(14)));
        };
        SupplyBodies(provider);
        provider.EnterScene(ExternalScene.SpaceCentre);
        provider.EnterScene(ExternalScene.Editor);
        foreach (var e in exceptions)
            _out.WriteLine("  [editor exception] " + e);
        var editorExceptions = exceptions.Count;

        var (s, _) = NearFutureReactorTests.Fly(provider);
        Step(s, 10);
        foreach (var e in exceptions.Skip(editorExceptions))
            _out.WriteLine("  [flight exception] " + e);
        var loader = provider.Loader!;
        var failures = loader.Failures.Select(f => f.ToString()).Where(f => f.Contains(Dll, StringComparison.Ordinal)).ToArray();
        foreach (var f in failures)
            _out.WriteLine("  [load failure] " + f);
        foreach (var m in loader.Modules.Values.Where(t => t.Assembly.GetName().Name == "Kerbalism"))
            _out.WriteLine("  module " + m.Name);
        foreach (var sc in provider.Scenarios)
            _out.WriteLine("  scenario " + sc.GetType().FullName);
        Assert.Empty(failures);
        Assert.Contains(provider.Scenarios, sc => sc.GetType().Name == "Kerbalism");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2360 slice 3: the mod's planner works out the editor craft's supplies. A one-seat pod (crewed by the editor's manifest) in the planner's
    /// default situation: the planner's lifetime of each supply is what the pod holds over the profile's rate for one person.
    /// The window opens from the mod's toolbar button (named by the mod's folder), and the editor step throws nothing.
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void The_planner_works_out_the_editor_crafts_supplies()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var provider = CorpusCopy.Provider(Mods);
        var exceptions = new List<string>();
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
            {
                if (exceptions.Count < 4)
                    _out.WriteLine("  [trace] " + string.Join("\n      ", t.Split('\n').Take(10)));
                exceptions.Add(t.Split('\n')[0]);
            }
        };
        ExternalModules.Provider = provider;
        SupplyBodies(provider);
        provider.EnterScene(ExternalScene.SpaceCentre);
        provider.EnterScene(ExternalScene.Editor);
        var root = ModTier.Root("Kerbalism", "KerbalismConfig")!;
        var catalogue = InstallData.Read(root).Parts.OrThrow().Value!;
        // One person in the roster: the editor seats them in the pod (the craft's default crew).
        ProtoCrewMember? added = HighLogic.CurrentGame.CrewRoster.GetNewKerbal();
        try
        {
            CheckPlanner(provider, catalogue, exceptions);
        }
        finally
        {
            if (added is not null)
                HighLogic.CurrentGame.CrewRoster.Remove(added.name); // the roster is the game's (process-wide)
            ShipConstruction.ShipManifest = null;
        }
    }

    private void CheckPlanner(NativeModuleProvider provider, Periapsis.Data.Parts.PartCatalogue catalogue, List<string> exceptions)
    {
        IExternalModuleProvider asProvider = provider;
        var defs = new[] { "mk1pod_v2", "fuelTankSmallFlat", "liquidEngine_v2" }.Select(n => catalogue.TryGet(n, out var d) ? d : null).Where(d => d is not null).ToList();
        asProvider.SupplyEditorCraft(new ExternalEditorCraft("Planner Ship", false, defs.Select((d, i) => new ExternalEditorCraftPart("e" + i, d!, i - 1, null)).ToList()));
        provider.SceneStep(0.1);
        // The planner computes while the mod's window is open: its toolbar button opens it (the player's click).
        foreach (var b in provider.ToolbarButtons())
            _out.WriteLine($"toolbar: {b.Key} owner {b.Owner} picture '{b.TextureName}' title '{b.Title}' on {b.On}");
        var button = provider.ToolbarButtons().FirstOrDefault(b => b.Owner == "Kerbalism");
        Assert.Equal("Kerbalism", button?.Title);
        // Its picture is the mod's own icon (read from its PNG): published with pixels, some of them not transparent.
        Assert.True(Periapsis.Sim.World.ExternalTextures.TryGet(button!.TextureName, out var picture), "the button's picture is published: " + button.TextureName);
        var opaque = 0;
        for (var i = 3; i < picture.Rgba.Length; i += 4)
            if (picture.Rgba[i] > 0)
                opaque++;
        _out.WriteLine($"picture {button.TextureName}: {picture.Width}x{picture.Height}, {opaque} pixels not transparent");
        Assert.True(opaque > 0, "the picture shows something");
        Assert.NotNull(button);
        provider.ToolbarPress(button!.Key);
        for (var i = 0; i < 20; i++)
            provider.SceneStep(0.1);
        // The panel is a layout area in the skin's window style: its background is drawn as a box behind the rows (the head's frame when the
        // picture is not drawn).
        var panel = provider.GuiWindows().Single(w => w.Owner == "KERBALISM.Kerbalism" && w.Screen);
        var back = panel.Elements.FirstOrDefault(e => e.Kind == Periapsis.Sim.World.ExternalGuiKind.Box && e.Width > 100 && e.Height > 100);
        Assert.True(back is not null, "the planner's panel has a background box");
        _out.WriteLine($"panel background {back!.Width}x{back.Height} at {back.X},{back.Y}, style '{back.Style}', look {(back.Look is null ? "none" : string.Join("|", back.Look.Backgrounds))}");
        Assert.False(Periapsis.Sim.World.ExternalGuiPaint.DrawsNoFrame(back.Kind, back.Look is not null, back.Text, back.TextureName, back.Style), "the head draws the panel's frame");
        // The live copy of the mod (a census in the same process loads another copy, which never starts).
        var asm = NativeModLoadContext.LiveAssembly("Kerbalism")!;
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var planner = asm.GetType("KERBALISM.Planner.Planner") ?? asm.GetTypes().First(t => t.Name == "Planner" && t.GetField("resource_sim", all) is not null);
        var sim = planner.GetField("resource_sim", all)!.GetValue(null)!;
        double Lifetime(string resource)
        {
            var r = sim.GetType().GetMethod("Resource", all)!.Invoke(sim, new object[] { resource })!;
            return (double)r.GetType().GetMethod("Lifetime", all)!.Invoke(r, null)!;
        }
        double Amount(string resource) => EditorLogic.fetch!.ship.parts.Sum(p => p.Resources.Get(resource)?.amount ?? 0.0);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        foreach (var r in new[] { "Food", "Water", "Oxygen", "ElectricCharge" })
            _out.WriteLine($"{r}: aboard {Amount(r):G6}, planner lifetime {Lifetime(r):G6} s");
        Assert.Empty(exceptions);
        // Oxygen: one person breathes 'rate' a second in a non-breathable situation (the planner's default is an orbit of the home world).
        var oxygen = Amount("Oxygen") / KerbalismLifeSupportFlightTests.RuleValue("breathing", "rate");
        var food = Amount("Food") / KerbalismLifeSupportFlightTests.RuleValue("eating", "rate") * KerbalismLifeSupportFlightTests.RuleValue("eating", "interval");
        _out.WriteLine($"expected: oxygen {oxygen:G6} s, food {food:G6} s");
        Assert.True(Amount("Oxygen") > 0, "the editor pod carries Oxygen");
        Assert.InRange(Lifetime("Food"), 0.9 * food, 1.1 * food);
        Assert.InRange(Lifetime("Oxygen"), 0.9 * oxygen, 1.1 * oxygen);
    }
}

[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KerbalismDependencyTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>Negative control for the load test: without its declared dependency (the community fixes) the loader refuses the plugin and names why.</summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Without_its_dependency_the_plugin_is_not_loaded()
    {
        var mods = KerbalismFromDllTests.Mods.Where(m => m != "KSPCommunityFixes").ToArray();
        using var scope = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", mods)));
        var provider = CorpusCopy.Provider(mods);
        provider.EnterScene(ExternalScene.SpaceCentre);
        Assert.Contains(provider.Loader!.Failures, f => f.ToString().Contains("Kerbalism.dll", StringComparison.Ordinal)
            && f.ToString().Contains("KSPCommunityFixes", StringComparison.Ordinal));
        Assert.DoesNotContain(provider.Scenarios, sc => sc.GetType().Name == "Kerbalism");
    }
}
