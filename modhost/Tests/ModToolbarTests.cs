// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1619: the stock toolbar stand-in is ready in flight, a mod's toolbar buttons reach the provider's list, and a press opens the window that only
/// the toolbar opens (Near Future Electrical's capacitor window: no part event shows it). Also the mods' localisation tags resolve in a window (the
/// reactor window's part title was a raw tag in plan 1617).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModToolbarTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "NearFutureElectrical" };

    private readonly ITestOutputHelper _out;

    public ModToolbarTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private (NativeModuleProvider Provider, List<string> Exceptions) Provider()
    {
        var exceptions = new List<string>();
        var provider = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        return (provider, exceptions);
    }

    [ModFact("NearFutureElectrical")]
    public void The_capacitor_window_opens_and_closes_from_its_toolbar_button()
    {
        var (provider, exceptions) = Provider();
        var (s, _) = NearFutureReactorTests.Fly(provider, "capacitor-0625", "reactor-0625");
        Step(s, 0.1);
        var buttons = provider.ToolbarButtons();
        foreach (var b in buttons)
            _out.WriteLine($"button {b.Key} owner={b.Owner} tex='{b.TextureName}' on={b.On}");
        Assert.True(KSP.UI.Screens.ApplicationLauncher.Ready);
        var cap = buttons.Single(b => b.Owner.EndsWith("CapacitorUI", StringComparison.Ordinal));
        Assert.Contains(buttons, b => b.Owner.EndsWith("ReactorUI", StringComparison.Ordinal));
        Assert.False(cap.On);
        Assert.NotEmpty(cap.TextureName);
        Assert.DoesNotContain(provider.GuiWindows(), w => w.Owner.EndsWith("CapacitorUI", StringComparison.Ordinal) && !w.Screen);

        provider.ToolbarPress(cap.Key);
        Step(s, 0.04);
        var window = provider.GuiWindows().Single(w => w.Owner.EndsWith("CapacitorUI", StringComparison.Ordinal) && !w.Screen);
        _out.WriteLine($"window '{window.Title}' {window.Width:F0}x{window.Height:F0}, {window.Elements.Count} elements");
        foreach (var e in window.Elements)
            _out.WriteLine($"  {e.Kind,-10} {e.X,6:F0} {e.Y,6:F0} {e.Width,5:F0}x{e.Height,-4:F0} '{e.Text}' clip={e.ClipIndex}");
        Assert.True(provider.ToolbarButtons().Single(b => b.Key == cap.Key).On);
        Assert.NotEmpty(window.Elements);

        provider.ToolbarPress(cap.Key);
        Step(s, 0.04);
        Assert.DoesNotContain(provider.GuiWindows(), w => w.Owner.EndsWith("CapacitorUI", StringComparison.Ordinal) && !w.Screen);
        Assert.False(provider.ToolbarButtons().Single(b => b.Key == cap.Key).On);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1991: a toolbar press is delivered as an input, a mouse down and a mouse up pass, each with its Layout and Repaint, not as a bare frame pass.
    /// </summary>
    [ModFact("NearFutureElectrical")]
    public void A_toolbar_press_runs_a_mouse_down_and_a_mouse_up_input_pass()
    {
        var (provider, exceptions) = Provider();
        var (s, _) = NearFutureReactorTests.Fly(provider, "capacitor-0625", "reactor-0625");
        Step(s, 0.1);
        var cap = provider.ToolbarButtons().Single(b => b.Owner.EndsWith("CapacitorUI", StringComparison.Ordinal));
        provider.ToolbarPress(cap.Key);
        var passes = provider.RecentGuiPassTypes.TakeLast(6).ToArray();
        _out.WriteLine("passes: " + string.Join(", ", passes));
        Assert.Equal(new[]
        {
            UnityEngine.EventType.Layout, UnityEngine.EventType.MouseDown, UnityEngine.EventType.Repaint,
            UnityEngine.EventType.Layout, UnityEngine.EventType.MouseUp, UnityEngine.EventType.Repaint,
        }, passes);
        Assert.True(provider.ToolbarButtons().Single(b => b.Key == cap.Key).On);
        Assert.Empty(exceptions);
    }

    [ModFact("NearFutureElectrical")]
    public void The_reactor_window_shows_no_localisation_tags()
    {
        var (provider, exceptions) = Provider();
        var (s, ids) = NearFutureReactorTests.Fly(provider, "reactor-0625");
        var toggle = s.GetAvailableActions(0, ids[0]).First(a => a.ActionId.EndsWith(":e:ShowReactorControl", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, ids[0], toggle.ActionId));
        Step(s, 0.1);
        var w = provider.GuiWindows().Single(x => x.Owner.EndsWith("ReactorUI", StringComparison.Ordinal) && !x.Screen);
        var texts = w.Elements.Select(e => e.Text).Where(t => t.Length > 0).ToList();
        foreach (var t in texts)
            _out.WriteLine("  '" + t + "'");
        Assert.DoesNotContain(texts, t => t.Contains("#LOC", StringComparison.OrdinalIgnoreCase) || t.Contains("#autoLOC", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("en-us", KSP.Localization.Localizer.CurrentLanguage);
        Assert.Empty(exceptions);
    }
}
