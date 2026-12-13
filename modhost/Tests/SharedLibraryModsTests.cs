// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1646: the two shared libraries many mods need (the toolbar wrapper and the click-through blocker) load, start their addons in every scene,
/// draw a frame and run without an exception.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class SharedLibraryModsTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_ClickThroughBlocker", "001_ToolbarControl" };

    private readonly ITestOutputHelper _out;

    public SharedLibraryModsTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    public static readonly string[] Folders = { "000_ClickThroughBlocker", "001_ToolbarControl" };

    [ModFact("000_ClickThroughBlocker", "001_ToolbarControl")]
    public void The_toolbar_wrapper_and_the_click_through_blocker_run_every_scene_without_an_exception()
    {
        var exceptions = new List<string>();
        var errors = new List<string>();
        var provider = CorpusCopy.Provider(Folders);
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(string.Join(" | ", t.Split('\n').Take(4)));
            else if (k == "Error")
                errors.Add(t.Split('\n')[0]);
        };
        var started = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scene in new[] { ExternalScene.MainMenu, ExternalScene.SpaceCentre, ExternalScene.Editor, ExternalScene.TrackingStation,
                     ExternalScene.SpaceCentre })
        {
            provider.EnterScene(scene);
            for (var i = 0; i < 5; i++)
            {
                provider.SceneStep(0.02);
                provider.GuiPass();
            }
            var names = provider.SceneAddons.Select(a => a.GetType().FullName ?? "").ToList();
            foreach (var n in names)
                started.Add(n);
            _out.WriteLine($"{scene}: {names.Count} addons: {string.Join(", ", names)}; exceptions so far {exceptions.Count}");
            foreach (var w in provider.GuiWindows().Where(w => !w.Screen))
                _out.WriteLine($"  window {w.Owner} '{w.Title}' {w.Elements.Count} elements");
        }
        var asms = provider.Loader!.Assemblies.Select(a => a.GetName().Name).ToList();
        _out.WriteLine("assemblies: " + string.Join(", ", asms));
        Assert.Contains("ClickThroughBlocker", asms);
        Assert.Contains("ToolbarControl", asms);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        foreach (var e in errors)
            _out.WriteLine("  [error] " + e);
        // Plan 1807 (owner decision): loaded and callable, but their first-run addons are present and not started.
        Assert.DoesNotContain(started, n => n.StartsWith("ClickThroughFix.", StringComparison.Ordinal));
        Assert.DoesNotContain(started, n => n.StartsWith("ToolbarControl_NS.", StringComparison.Ordinal));
        Assert.Empty(exceptions);
    }
}
