// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2311 slice A: the life-support mod's two DLLs (<c>TacLifeSupport.dll</c>, <c>BackgroundResources.dll</c>, folder <c>ThunderAerospace</c> and
/// <c>REPOSoftTech</c>) bind whole against the stand-ins, and in a pad flight of a one-seat pod the mod's controller starts with no exception and its
/// toolbar button opens its window. Install tier: skipped without a corpus that holds the mod's plugin (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TacLifeSupportFromDllTests : IDisposable
{
    private static readonly string[] Mods = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };
    private static readonly string[] Dlls = { "TacLifeSupport.dll", "BackgroundResources.dll" };

    /// <summary>The member the settings pages read, left for slice C (<c>GameParameters.CustomStringParameterUI</c>).</summary>
    private const string SliceCMember = "Assembly-CSharp!GameParameters+CustomStringParameterUI";

    private readonly ITestOutputHelper _out;

    public TacLifeSupportFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    [TacCorpusFact]
    public void Both_plugins_bind_whole_against_the_stand_ins_except_the_settings_attribute()
    {
        var gameData = Path.Combine(DMagicFromDllTests.ModRoot()!, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        foreach (var dll in Dlls)
        {
            var row = rows.Single(r => r.Dll == dll);
            _out.WriteLine($"{row.Dll}: types {row.TypesDefined} (failed {row.TypesFailed}), methods {row.Methods} (failed {row.MethodsFailed}), " +
                           $"stand-in refs {row.StandInRefs} (missing {row.StandInMissing}), error {row.Error ?? "none"}");
            var left = missing.Where(m => m.Dlls.Contains(dll)).Select(m => m.Member).ToArray();
            foreach (var m in left)
                _out.WriteLine("  still missing: " + m);
            var path = Directory.GetFiles(gameData, dll, SearchOption.AllDirectories).Single();
            foreach (var g in NativeLoadCensus.MethodGaps(path, out var methods))
                _out.WriteLine($"  blocked ({methods} methods): {g.Method} <- {string.Join(" | ", g.Missing.Select(r => r.Key))}");

            Assert.Null(row.Error);
            Assert.Equal(0, row.TypesFailed);
            Assert.Equal(0, row.MethodsFailed);
            Assert.All(left, m => Assert.StartsWith(SliceCMember, m, StringComparison.Ordinal));
        }
    }

    [TacCorpusFact]
    public void The_controller_starts_without_an_exception_and_its_toolbar_button_opens_its_window()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var provider = CorpusCopy.Provider(Mods);
        var exceptions = new List<string>();
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
            else if (t.Contains("oolbar", StringComparison.Ordinal) || t.Contains("Tac", StringComparison.Ordinal) || t.Contains("Life", StringComparison.Ordinal))
                _out.WriteLine($"  [log {k}] " + t.Split('\n')[0]);
        };
        var (s, _) = NearFutureReactorTests.Fly(provider);
        Step(s, 10);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);

        var loader = provider.Loader!;
        var failures = loader.Failures.Select(f => f.ToString()).Where(f => Dlls.Any(d => f.Contains(d, StringComparison.Ordinal))).ToArray();
        foreach (var f in failures)
            _out.WriteLine("  [load failure] " + f);
        Assert.Empty(failures);
        Assert.Contains(loader.Modules.Values, t => t.Name == "LifeSupportModule");

        // The mod's button reaches the toolbar through the toolbar wrapper (its owner is the wrapper's type, RSTUtils), the only button here.
        var buttons = provider.ToolbarButtons();
        foreach (var b in buttons)
            _out.WriteLine($"button {b.Key} owner={b.Owner} on={b.On}");
        var button = Assert.Single(buttons);
        var windowsBefore = provider.GuiWindows().Count(w => !w.Screen);
        provider.ToolbarPress(button.Key);
        Step(s, 0.1);
        Assert.True(provider.ToolbarButtons().Single(b => b.Key == button.Key).On);

        var opened = provider.GuiWindows().Where(w => !w.Screen).ToArray();
        foreach (var w in opened)
            _out.WriteLine($"window owner={w.Owner} '{w.Title}' {w.Width:F0}x{w.Height:F0}, {w.Elements.Count} elements");
        Assert.True(opened.Length > windowsBefore, "the button opened no window");
        foreach (var e in opened[^1].Elements)
            _out.WriteLine($"  {e.Kind,-10} '{e.Text}'");
        Assert.NotEmpty(opened[^1].Elements);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2315: a new game has no saved scenario node, so the mod's scenario is loaded from an empty one. Its OnLoad calls the editor filter its
    /// SpaceCentre addon makes (Awake sets the instance), and it logs no exception; the editor then lists the mod's filter.
    /// </summary>
    [TacCorpusFact]
    public void The_scenario_loads_from_an_empty_node_without_an_exception_and_the_editor_filter_registers()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var provider = CorpusCopy.Provider(Mods);
        var exceptions = new List<string>();
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        provider.EnterScene(ExternalScene.SpaceCentre);
        Assert.Single(provider.Scenarios, s => s.GetType().Name == "TacLifeSupport");
        provider.EnterScene(ExternalScene.Editor);
        var filters = provider.PartFilters();
        foreach (var f in filters)
            _out.WriteLine($"filter {f.Group}/{f.Title}: {f.Parts.Count} parts");
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        Assert.Empty(exceptions);
        Assert.Contains(filters, f => f.Title.Contains("TAC", StringComparison.Ordinal) || f.Title.Contains("Life", StringComparison.Ordinal));
    }
}

/// <summary>Skips when no corpus holds the life-support mod (<c>PERIAPSIS_MOD_CORPUS</c> names an install root with <c>TacLifeSupport.dll</c> beneath it).</summary>
public sealed class TacCorpusFactAttribute : FactAttribute
{
    public TacCorpusFactAttribute()
    {
        var root = DMagicFromDllTests.ModRoot();
        if (root is null || !Directory.Exists(Path.Combine(root, "GameData", "ThunderAerospace")) || !Directory.Exists(Path.Combine(root, "GameData", "REPOSoftTech")))
            Skip = "no mod corpus with GameData/ThunderAerospace and GameData/REPOSoftTech; set PERIAPSIS_MOD_CORPUS";
    }
}
