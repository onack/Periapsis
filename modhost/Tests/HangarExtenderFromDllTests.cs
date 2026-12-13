// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2340: the hangar extender (<c>HangerExtenderExtended.dll</c>, folder <c>FShangarExtender</c>) binds whole against the stand-ins, starts in the
/// editor scene, and its toolbar button widens the editor's limit objects; the provider relays the factors (<see cref="IExternalModuleProvider.EditorLimits"/>).
/// Without the mod the limits are unchanged. Install tier: skipped without a corpus that holds the mod (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class HangarExtenderFromDllTests : IDisposable
{
    private const string Dll = "HangerExtenderExtended.dll";
    private static readonly string[] Mods = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "FShangarExtender" };

    /// <summary>The mod's scale factor as its settings ship it (the slider's default) [P: the mod's settings].</summary>
    private const double Factor = 5.0;

    private readonly ITestOutputHelper _out;

    public HangarExtenderFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    [HangarExtenderCorpusFact]
    public void The_plugin_binds_whole_against_the_stand_ins()
    {
        var gameData = Path.Combine(DMagicFromDllTests.ModRoot()!, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        var row = rows.Single(r => r.Dll == Dll);
        _out.WriteLine($"{row.Dll}: types {row.TypesDefined} (failed {row.TypesFailed}), methods {row.Methods} (failed {row.MethodsFailed}), " +
                       $"stand-in refs {row.StandInRefs} (missing {row.StandInMissing}), error {row.Error ?? "none"}");
        var left = missing.Where(m => m.Dlls.Contains(Dll)).Select(m => m.Member).ToArray();
        foreach (var m in left)
            _out.WriteLine("  still missing: " + m);
        var path = Directory.GetFiles(gameData, Dll, SearchOption.AllDirectories).Single();
        var gaps = NativeLoadCensus.MethodGaps(path, out var methods).ToArray();
        foreach (var g in gaps)
            _out.WriteLine($"  blocked ({methods} methods): {g.Method} <- {string.Join(" | ", g.Missing.Select(r => r.Key))}");
        Assert.Null(row.Error);
        Assert.Equal(0, row.TypesFailed);
        Assert.Equal(0, row.MethodsFailed);
        Assert.Empty(gaps);
        Assert.Empty(left);
    }

    private static void Steps(NativeModuleProvider p, int frames)
    {
        for (var i = 0; i < frames; i++)
            p.SceneStep(0.02);
    }

    [HangarExtenderCorpusFact]
    public void Its_button_widens_the_editor_limits_and_a_second_press_puts_them_back()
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
        provider.EnterScene(ExternalScene.Editor);
        Steps(provider, 10); // the mod's start waits a frame or more for the editor's objects
        var start = provider.EditorLimits;
        _out.WriteLine("after start: " + start);
        // The mod divides the nearest camera distance by its factor as it starts, and changes nothing else until pressed [P: the mod's source].
        Assert.InRange(start.CameraMinDistance, 1 / Factor - 1e-3, 1 / Factor + 1e-3);
        Assert.InRange(start.CameraMaxDistance, 1 - 1e-6, 1 + 1e-6);
        Assert.False(start.BuildingHidden);

        var buttons = provider.ToolbarButtons();
        foreach (var b in buttons)
            _out.WriteLine($"button {b.Key} owner={b.Owner} on={b.On}");
        var button = Assert.Single(buttons);
        provider.ToolbarPress(button.Key);
        Steps(provider, 5);
        var wide = provider.EditorLimits;
        _out.WriteLine("extended: " + wide);
        Assert.InRange(wide.CameraMaxDistance, Factor - 1e-3, Factor + 1e-3);
        Assert.InRange(wide.CameraHeight, Factor - 1e-3, Factor + 1e-3);
        Assert.InRange(wide.ConstructionX, Factor - 1e-3, Factor + 1e-3);
        Assert.InRange(wide.ConstructionY, Factor - 1e-3, Factor + 1e-3);
        Assert.InRange(wide.ConstructionZ, Factor - 1e-3, Factor + 1e-3);
        Assert.InRange(wide.BuildingScale, Factor - 1e-3, Factor + 1e-3);
        Assert.True(wide.BuildingHidden);
        Assert.True(wide.ConstructionWidened);

        provider.ToolbarPress(button.Key);
        Steps(provider, 5);
        var back = provider.EditorLimits;
        _out.WriteLine("shrunk: " + back);
        Assert.InRange(back.CameraMaxDistance, 1 - 1e-3, 1 + 1e-3);
        Assert.InRange(back.ConstructionX, 1 - 1e-3, 1 + 1e-3);
        Assert.False(back.BuildingHidden);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        Assert.Empty(exceptions);

        // Outside the editor nothing is widened.
        provider.EnterScene(ExternalScene.SpaceCentre);
        Assert.True(provider.EditorLimits.IsIdentity);
    }

    /// <summary>Sets the mod's own "hide the buildings" setting through the provider's settings pages (the game's difficulty settings, not the install).</summary>
    internal static void SetHideHangars(NativeModuleProvider provider, bool hide)
    {
        var page = provider.SettingsPages().Single(p => p.Fields.Any(f => f.Id == "hideHangars"));
        Assert.True(provider.SetSettingValue(page.Id, "hideHangars", hide ? "True" : "False"));
    }

    [HangarExtenderCorpusFact]
    public void With_the_building_shown_its_scale_follows_the_button()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", Mods)));
        var provider = CorpusCopy.Provider(Mods);
        var exceptions = new List<string>();
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        SetHideHangars(provider, false);
        try
        {
            ScaleFollowsTheButton(provider, exceptions);
        }
        finally
        {
            SetHideHangars(provider, true); // the mod's default, should the setting outlive this provider
        }
    }

    private void ScaleFollowsTheButton(NativeModuleProvider provider, List<string> exceptions)
    {
        provider.EnterScene(ExternalScene.SpaceCentre);
        provider.EnterScene(ExternalScene.Editor);
        Steps(provider, 10);
        Assert.InRange(provider.EditorLimits.BuildingScale, 1 - 1e-6, 1 + 1e-6);
        var button = Assert.Single(provider.ToolbarButtons());
        provider.ToolbarPress(button.Key);
        Steps(provider, 5);
        var wide = provider.EditorLimits;
        _out.WriteLine("extended, building shown: " + wide);
        Assert.InRange(wide.BuildingScale, Factor - 1e-3, Factor + 1e-3);
        Assert.False(wide.BuildingHidden);
        provider.ToolbarPress(button.Key);
        Steps(provider, 5);
        var back = provider.EditorLimits;
        _out.WriteLine("shrunk: " + back);
        Assert.InRange(back.BuildingScale, 1 - 1e-3, 1 + 1e-3);
        Assert.False(back.BuildingHidden);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        Assert.Empty(exceptions);
    }

    [HangarExtenderCorpusFact]
    public void Without_the_mod_the_editor_limits_are_unchanged()
    {
        var others = new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl" };
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", others)));
        var provider = CorpusCopy.Provider(others);
        provider.EnterScene(ExternalScene.SpaceCentre);
        provider.EnterScene(ExternalScene.Editor);
        Steps(provider, 10);
        foreach (var b in provider.ToolbarButtons())
            provider.ToolbarPress(b.Key);
        Steps(provider, 5);
        Assert.Same(ExternalEditorLimits.Identity, provider.EditorLimits);
    }
}

/// <summary>Skips when no corpus holds the hangar extender (<c>PERIAPSIS_MOD_CORPUS</c> names an install root with <c>GameData/FShangarExtender</c>).</summary>
public sealed class HangarExtenderCorpusFactAttribute : FactAttribute
{
    public HangarExtenderCorpusFactAttribute()
    {
        var root = DMagicFromDllTests.ModRoot();
        if (root is null || !Directory.Exists(Path.Combine(root, "GameData", "FShangarExtender")) || !Directory.Exists(Path.Combine(root, "GameData", "001_ToolbarControl")))
            Skip = "no corpus with the hangar extender (PERIAPSIS_MOD_CORPUS)";
    }
}

