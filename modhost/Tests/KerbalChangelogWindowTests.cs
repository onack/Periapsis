// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2010: Kerbal Changelog's "N mods updated" window (its own OnGUI, a GUILayout.Window of the window's size with a text area scroll view that
/// takes the rest of it). The text fills the window, its lines wrap inside the view, and the wheel scrolls the view and not the window.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KerbalChangelogWindowTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KerbalChangelog" };

    private readonly ITestOutputHelper _out;

    // Plan 2032: the window's text is laid out with the engine's default skin, not one a mod in an earlier test wrote into.
    public KerbalChangelogWindowTests(ITestOutputHelper o)
    {
        _out = o;
        GuiTestIsolation.Begin();
    }

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("KerbalChangelog")]
    public void The_changelog_window_fills_its_rectangle_with_wrapped_text_and_the_wheel_scrolls_the_text()
    {
        var exceptions = new List<string>();
        // The mod's folder is a copy. A KerbalChangelogSettings.cfg the corpus holds (a game run on the corpus saves the seen versions there, plan 2024)
        // lists every version as seen and no window would open, so the copy leaves that player-written file out: the test starts as a first run.
        var folders = CorpusCopy.Folders(new[] { "KerbalChangelog" }, out var pluginRoot);
        File.Delete(Path.Combine(pluginRoot, "GameData", "KerbalChangelog", "KerbalChangelogSettings.cfg"));
        var provider = new NativeModuleProvider(pluginRoot, folders, pluginRoot) { StockDataInstallRoot = CorpusCopy.Content(Needs) }; // the config database is the copy's, the bodies are the corpus's
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(string.Join(" | ", t.Split('\n').Take(4)));
        };
        provider.EnterScene(ExternalScene.SpaceCentre);
        for (var i = 0; i < 5; i++)
        {
            provider.SceneStep(0.02);
            provider.GuiPass();
        }
        var w = provider.GuiWindows().Single(x => !x.Screen && x.Owner.EndsWith("ChangelogController", StringComparison.Ordinal) && x.Title.Contains("Kerbal Changelog", StringComparison.Ordinal));
        Dump(w);
        Assert.Empty(exceptions);

        var view = w.Elements.Single(e => e.Kind == ExternalGuiKind.ScrollView && e.Height > 100);
        Assert.True(view.Height > w.Height * 0.8, $"the text view is {view.Height} high in a {w.Height} window");
        Assert.True(view.X + view.Width <= w.Width - 8 + 0.5, "the text view stays inside the window's width");
        foreach (var label in w.Elements.Where(e => e.Kind == ExternalGuiKind.Label && e.Height > 30))
            Assert.True(label.Width <= view.Width, $"a text label is {label.Width} wide in a {view.Width} view");

        // The wheel over the text scrolls the view and leaves the window where it is.
        var before = (w.X, w.Y);
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Scroll, view.Key, 0, 120));
        provider.GuiPass();
        var after = provider.GuiWindows().Single(x => x.Id == w.Id && x.Owner == w.Owner);
        Assert.Equal(before, (after.X, after.Y));
        var scrolled = after.Elements.Single(e => e.Key == view.Key);
        Assert.Equal(120, scrolled.ScrollY, 1);
    }

    private void Dump(ExternalGuiWindow w)
    {
        _out.WriteLine($"window {w.Id} '{w.Title}' at {w.X:F0},{w.Y:F0} {w.Width:F0}x{w.Height:F0}");
        foreach (var e in w.Elements)
            _out.WriteLine($"  {e.Kind,-10} {e.X,6:F0} {e.Y,6:F0} {e.Width,5:F0}x{e.Height,-4:F0} '{(e.Text.Length > 40 ? e.Text[..40] : e.Text).Replace("\n", "|")}'");
    }
}
