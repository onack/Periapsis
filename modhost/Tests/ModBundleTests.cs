// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.ModHost.Native.Bundles;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1622: the two corpus mods' asset bundles are read whole (every object decoded through its type tree, each consuming exactly its byte size).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModBundleTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat" };

    public void Dispose() => Periapsis.Sim.World.ExternalModules.Provider = null;

    /// <summary>
    /// Plan 1628: a star and a home body, as the hub and editor give the layer before entering their scene (<c>SupplySceneBodies</c>). Without them the
    /// home body is null, and SCANsat's controller and the situation panels of SystemHeat and Dynamic Battery Storage throw on it.
    /// </summary>
    internal static void SupplyBodies(NativeModuleProvider p) => p.SupplySceneBodies(new[]
    {
        new Periapsis.Sim.World.ExternalBody("Star", null, 2.616e8, 1.1723328e18, 432000, false, 0, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0)),
        new Periapsis.Sim.World.ExternalBody("Homeworld", "Star", 600000, 3.5316e12, 21549.425, true, 70000, 13599840256, 0, 0, 0, 0, 3.14, 0, (13599840256, 0, 0)) { Home = true },
    });

    /// <summary>Runs a mod in the editor, presses each of its toolbar buttons, and reports windows, exceptions (first line and the first mod frame).</summary>
    internal static (NativeModuleProvider P, List<string> Exceptions) RunEditor(string folder, ITestOutputHelper output, int steps = 5)
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(folder), CorpusCopy.Folders(new[] { folder }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                var lines = t.Split('\n');
                var frame = string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0]));
                var inner = lines.FirstOrDefault(l => l.Contains("--->")) ?? "";
                exceptions.Add(lines[0].Trim() + " @" + frame.Trim() + (inner.Length > 0 ? " INNER " + inner.Trim() : ""));
            },
        };
        SupplyBodies(p);
        p.EnterScene(Periapsis.Sim.World.ExternalScene.Editor);
        for (var i = 0; i < steps; i++)
            p.SceneStep(0.02);
        output.WriteLine($"{folder}: addons {p.SceneAddons.Count}, buttons {p.ToolbarButtons().Count}, exceptions {exceptions.Count}");
        foreach (var b in p.ToolbarButtons())
        {
            p.ToolbarPress(b.Key);
            for (var i = 0; i < steps; i++)
                p.SceneStep(0.02);
            var windows = p.GuiWindows().Where(w => !w.Screen).ToList();
            output.WriteLine($"  pressed {b.Owner}: windows {windows.Count} [{string.Join(", ", windows.Select(w => w.Title + " " + w.Elements.Count))}], exceptions {exceptions.Count}");
        }
        foreach (var e in exceptions.Distinct())
            output.WriteLine("  EXC " + e);
        return (p, exceptions);
    }

    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void Dynamic_battery_storage_window_opens_from_its_bundle() => AssertWindow("DynamicBatteryStorage", holdsContent: true);

    /// <summary>
    /// Plan 1626: SystemHeat's root has a size fitter and no layout group. Plan 1628 measured it: the root is 200 x 0 and its panel, anchored at the
    /// root's top edge, grows upward by its own fitter over a vertical group; the window is the box around both, and it holds its rows.
    /// </summary>
    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void System_heat_window_opens_from_its_bundle() => AssertWindow("SystemHeat", holdsContent: true);

    /// <summary>
    /// Docs 2026-ugui-panel-size: SystemHeat's window is its panel (200 wide, its rows and footer high), not the 1,580 x 1,181 box the root's zero-height
    /// rectangle made around it. The panel's laid-out height is its rows; the window is that height plus the title bar, and the lowest control sits in it.
    /// </summary>
    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void System_heat_window_is_as_big_as_its_panel()
    {
        var (p, exceptions) = RunEditor("SystemHeat", _out);
        Assert.Empty(exceptions);
        var window = Assert.Single(p.GuiWindows().Where(w => !w.Screen).ToList());
        Assert.InRange(window.Width, 199, 201);
        var lowest = window.Elements.Where(e => e.Kind != Periapsis.Sim.World.ExternalGuiKind.Texture).Max(e => e.Y + e.Height);
        // The panel's footer is an 8-high strip drawn for a 5-high layout rectangle, so the window may end up to 4 below the lowest control.
        Assert.InRange(window.Height - lowest, -1.0, 12.0);
        _out.WriteLine($"  SystemHeat window {window.Width:F0}x{window.Height:F0}, lowest control bottom {lowest:F0}");
        // Plan 2033: the title is drawn inside the panel (its prefab offset is 7 in a 200-wide strip), and a toggle's caption is not cut by its box.
        var title = window.Elements.Single(e => e.Text == "Heat Management");
        Assert.True(title.X + title.Width <= window.Width + 0.5, $"title {title.X:F0}+{title.Width:F0} past the {window.Width:F0} wide window");
        var overlay = window.Elements.Single(e => e.Kind == Periapsis.Sim.World.ExternalGuiKind.Toggle && e.Text == "Show Overlay");
        Assert.True(overlay.Width >= 18 + "Show Overlay".Length * 14 * 0.55, $"toggle caption in a {overlay.Width:F0} wide toggle");
    }

    /// <summary>
    /// Plan 2033: SystemHeat places its window by its toolbar button (<c>GetAnchorUR</c> in the editor). The head reports the button's rectangle; the window
    /// opens beside it (left of it, its top at the button's top), not at the top left and not off the screen.
    /// </summary>
    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void System_heat_window_opens_beside_its_toolbar_button()
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content("SystemHeat"), CorpusCopy.Folders(new[] { "SystemHeat" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is "Exception")
                    exceptions.Add(t.Split('\n')[0].Trim());
            },
        };
        SupplyBodies(p);
        p.EnterScene(Periapsis.Sim.World.ExternalScene.Editor);
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        var button = Assert.Single(p.ToolbarButtons());
        // The screen is 1,920 x 1,080 in the tests: a button at x 1000 to 1052, its top 355 px down.
        p.SetToolbarButtonRects(new[] { (button.Key, 1000f, 355f, 52f, 42f) });
        p.ToolbarPress(button.Key);
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        Assert.Empty(exceptions);
        var window = Assert.Single(p.GuiWindows().Where(w => !w.Screen).ToList());
        _out.WriteLine($"  SystemHeat window at {window.X:F0},{window.Y:F0} {window.Width:F0}x{window.Height:F0} beside the button at 1000,355");
        Assert.InRange(window.X + window.Width, 999.0, 1001.0);
        Assert.InRange(window.Y, 354.0, 356.0);
    }

    private void AssertWindow(string folder, bool holdsContent)
    {
        var (p, exceptions) = RunEditor(folder, _out);
        Assert.Empty(exceptions);
        var windows = p.GuiWindows().Where(w => !w.Screen).ToList();
        var window = Assert.Single(windows);
        Assert.True(window.Elements.Count >= 10, $"{window.Title}: {window.Elements.Count} elements");
        // Laid out by anchors: the controls lie inside the window and not all in one column of rows. A label may overhang its panel: SystemHeat's
        // title text starts 7 units right of its 200-wide title strip, where its prefab places it (docs 2026-ugui-panel-size), and is drawn so.
        Assert.All(window.Elements.Where(e => e.Kind != Periapsis.Sim.World.ExternalGuiKind.Label), e => Assert.InRange(e.X, -1.0, window.Width + 1.0));
        Assert.True(window.Elements.Select(e => Math.Round(e.X)).Distinct().Count() > 1, "elements at more than one x");
        foreach (var e in window.Elements.Take(40))
            _out.WriteLine($"  {e.Kind} '{e.Text}' at {e.X:F0},{e.Y:F0} {e.Width:F0}x{e.Height:F0}");
        // Plan 1626: the window holds its content: every control's and label's bottom inside the window (slice 13's picture showed DBS rows below it).
        // Pictures are left out: the mods' frame edges are 8-high strips that overhang the panel at its top and bottom alike [P: drawn so in the prefab].
        var bottom = window.Elements.Where(e => e.Kind != Periapsis.Sim.World.ExternalGuiKind.Texture).Max(e => e.Y + e.Height);
        var drawn = window.Elements.Max(e => e.Y + e.Height);
        _out.WriteLine($"  window {window.Width:F0}x{window.Height:F0}, lowest control bottom {bottom:F0} (any element {drawn:F0}), root: {Periapsis.ModHost.Native.Gui.CanvasUiRecorder.LastRootLayout}");
        if (holdsContent)
            Assert.True(bottom <= window.Height + 1.0, $"{window.Title}: content to {bottom:F0} below a {window.Height:F0} high window");
    }

    /// <summary>
    /// Plan 1627: SCANsat starts from its main menu to the space centre with no exception (plan 1631: its coverage save too, through the restricted formatter),
    /// gives the toolbar a button, and the button opens a canvas window built from its prefab bundle with its controls.
    /// </summary>
    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void Scansat_window_opens_from_its_toolbar_button()
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content("SCANsat"), CorpusCopy.Folders(new[] { "SCANsat" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(t.Split('\n')[0].Trim()); },
        };
        p.SupplySceneBodies(new[]
        {
            new Periapsis.Sim.World.ExternalBody("Star", null, 2.616e8, 1.1723328e18, 432000, false, 0, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0)),
            new Periapsis.Sim.World.ExternalBody("Homeworld", "Star", 600000, 3.5316e12, 21549.425, true, 70000, 13599840256, 0, 0, 0, 0, 3.14, 0, (13599840256, 0, 0)) { Home = true },
        });
        p.EnterScene(Periapsis.Sim.World.ExternalScene.SpaceCentre);
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        var button = Assert.Single(p.ToolbarButtons());
        p.ToolbarPress(button.Key);
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        var windows = p.GuiWindows().Where(w => !w.Screen).ToList();
        foreach (var w in windows)
            _out.WriteLine($"{w.Title} {w.Width:F0}x{w.Height:F0}: {w.Elements.Count} elements; " +
                string.Join(", ", w.Elements.GroupBy(e => e.Kind).Select(g => $"{g.Key} {g.Count()}")));
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
        var window = Assert.Single(windows);
        Assert.True(window.Elements.Count >= 20, $"{window.Title}: {window.Elements.Count} elements");
        Assert.Contains(window.Elements, e => e.Kind == Periapsis.Sim.World.ExternalGuiKind.Toggle);

        // Plan 1628: the map is painted (SetPixels32 and Apply into a 720 x 360 texture) and published for the head, with more than one colour in it.
        var map = window.Elements.Where(e => e.Kind == Periapsis.Sim.World.ExternalGuiKind.Texture && e.TextureName.StartsWith(Periapsis.Sim.World.ExternalTextures.Prefix, StringComparison.Ordinal))
            .Select(e => Periapsis.Sim.World.ExternalTextures.TryGet(e.TextureName, out var pic) ? pic : null).Where(pic => pic is { Width: 720, Height: 360 }).ToList();
        foreach (var e in window.Elements.Where(e => e.Kind == Periapsis.Sim.World.ExternalGuiKind.Texture))
            _out.WriteLine($"  picture {e.TextureName}: {(Periapsis.Sim.World.ExternalTextures.TryGet(e.TextureName, out var pic) ? $"{pic.Width}x{pic.Height}, {DistinctColours(pic.Rgba)} colours" : "not published")}");
        _out.WriteLine($"720x360 pictures: {map.Count}; distinct colours in the first: {(map.Count > 0 ? DistinctColours(map[0]!.Rgba) : 0)}");
        Assert.Contains(map, pic => DistinctColours(pic!.Rgba) > 1);
        // Plan 1628: the window frame holds its content: the root's horizontal size fitter makes it as wide as its widest row (842 = 2 + 4 + 90 + 6 + 728 + 10 + 2).
        var right = window.Elements.Max(e => e.X + e.Width);
        _out.WriteLine($"window {window.Width:F0}x{window.Height:F0}, rightmost element edge {right:F0}");
        Assert.True(right <= window.Width + 1.0, $"content to {right:F0} in a {window.Width:F0} wide window");
        Periapsis.Sim.World.ExternalModules.Provider = null;
    }

    private static int DistinctColours(byte[] rgba)
    {
        var set = new HashSet<int>();
        for (var i = 0; i + 3 < rgba.Length && set.Count < 1000; i += 4)
            set.Add(rgba[i] << 24 | rgba[i + 1] << 16 | rgba[i + 2] << 8 | rgba[i + 3]);
        return set.Count;
    }

    /// <summary>
    /// Plan 1628: a mod's window opened in the editor is gone after the scene changes to the space centre (Dynamic Battery Storage closes its panel on
    /// the toolbar's unreadifying event, which now fires while its addon still lives).
    /// </summary>
    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void Dynamic_battery_storage_window_closes_with_the_editor_scene()
    {
        var (p, exceptions) = RunEditor("DynamicBatteryStorage", _out);
        Assert.Single(p.GuiWindows(), w => !w.Screen);
        p.EnterScene(Periapsis.Sim.World.ExternalScene.SpaceCentre);
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        var left = p.GuiWindows().Where(w => !w.Screen).Select(w => w.Title).ToList();
        _out.WriteLine("windows in the space centre: " + string.Join(", ", left));
        Assert.Empty(left);
        Assert.Empty(exceptions);
    }

    /// <summary>Plan 1628: SCANsat reads the flight band as the third non-public instance field of the survey parameter (its own IL, measured).</summary>
    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void Survey_parameter_flight_band_is_the_third_non_public_field()
    {
        var fields = typeof(FinePrint.Contracts.Parameters.SurveyWaypointParameter).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.True(fields.Length > 2);
        Assert.Equal(typeof(FinePrint.Utilities.FlightBand), fields[2].FieldType);
    }

    private readonly ITestOutputHelper _out;

    public ModBundleTests(ITestOutputHelper o) => _out = o;

    internal static string Bundle(string relative) => Path.Combine(ModTier.RootRequired(Needs), "GameData", relative);

    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void Both_mod_bundles_decode_every_object_exactly()
    {
        foreach (var rel in new[] { "DynamicBatteryStorage/UI/systemsmonitor.dat", "SystemHeat/UI/systemheatui.dat" })
        {
            var b = BundleFile.Read(Bundle(rel));
            Assert.NotEmpty(b.Objects);
            var byType = b.Objects.GroupBy(o => o.TypeName).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}");
            _out.WriteLine($"{rel}: Unity {b.UnityVersion}, version {b.SerializedVersion}, {b.Objects.Count} objects: {string.Join(", ", byType)}");
            var scripts = b.Objects.Where(o => o.TypeName == "MonoScript")
                .Select(o => $"{o.Fields["m_AssemblyName"]}:{o.Fields["m_Namespace"]}.{o.Fields["m_ClassName"]}");
            _out.WriteLine("  scripts: " + string.Join(", ", scripts));
            var container = b.Objects.Single(o => o.TypeName == "AssetBundle");
            var names = ((List<object?>)container.Fields["m_Container"]!).Select(p => ((Dictionary<string, object?>)p!)["first"]);
            _out.WriteLine("  assets: " + string.Join(", ", names));
        }
    }

    /// <summary>Plan 2152: the aerodynamics mod's compute shader (class 72) in its shader bundle is an asset by name, not a null and a "could not find asset" warning.</summary>
    [ModFact("FerramAerospaceResearch", "DynamicBatteryStorage", "SystemHeat", "SCANsat")]
    public void A_compute_shader_in_a_bundle_is_a_named_asset()
    {
        var path = Path.Combine(ModTier.RootRequired(Needs), "GameData", "FerramAerospaceResearch", "Assets", "farshaders_windows.far");
        if (!File.Exists(path))
            return;
        var assets = new BundlePrefabs(BundleFile.Read(path)).Assets();
        var shader = Assert.IsType<UnityEngine.ComputeShader>(assets.Single(a => a.Value is UnityEngine.ComputeShader).Value);
        Assert.Equal("CountPixels", shader.name);
    }
}
