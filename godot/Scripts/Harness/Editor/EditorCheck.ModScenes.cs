// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Godot;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.World;
using Periapsis.Data.Craft;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 1620, <c>editor-part-mods -mods-scene-toolbar</c> (native mod layer on: <c>PERIAPSIS_MODHOST_NATIVE=1</c>, <c>PERIAPSIS_MODHOST_NATIVE_MODS</c> naming
/// <c>DynamicBatteryStorage</c>): the editor starts the editor scene in the provider, the mod's editor addon puts its toolbar button up, the head shows it at the
/// right edge with the mod's picture, the pointer over it reaches the provider; going back to the space centre ends the editor scene (the button goes with
/// it). Pictures: <c>editor-mod-toolbar.png</c>, <c>hub-mod-toolbar.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    /// <summary>
    /// Plan 2015: the scene's mod launcher buttons against every other visible button of the window (the stock buttons, the hub's rail): none overlaps,
    /// each lies wholly inside the window. Writes <c>modLayout-&lt;label&gt;</c> to the report.
    /// </summary>
    private void CheckModLauncherLayout(string label, ExternalSceneHost? host)
    {
        var mods = new System.Collections.Generic.List<Button>();
        if (host is not null)
            foreach (var (_, button) in host.Buttons)
                mods.Add(button);
        var all = new System.Collections.Generic.List<Button>();
        RailOverlap.CollectVisible(GetTree().Root, all);
        var stock = new System.Collections.Generic.List<Button>();
        foreach (var button in all)
            if (!mods.Contains(button) && !button.Name.ToString().StartsWith("mod:", System.StringComparison.Ordinal))
                stock.Add(button);
        var window = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size);
        var entry = new System.Collections.Generic.Dictionary<string, object?>();
        var failures = RailOverlap.Check(label, mods, stock, window, entry);
        _report["modLayout-" + label] = entry;
        Check(mods.Count > 0, $"the {label} shows its mod launcher buttons: {mods.Count}");
        Check(failures.Count == 0, $"the {label} mod launcher buttons clear the stock ones: " + string.Join("; ", failures));
    }

    /// <summary>
    /// Plan 2024, <c>editor-part-mods -mods-button-lifecycle</c> (the mods named by <c>PERIAPSIS_MODHOST_NATIVE_MODS</c>): the mod buttons of the space
    /// centre, the editor and the flight, each with its picture loaded and whether a press reaches its mod (on, then off: the button's state and the mod's
    /// windows, <c>reached</c>); the space centre to the editor and back three times with the count per mod unchanged (<c>countsStable</c>); then the main
    /// menu. <c>changelogOpenAtStart</c> and <c>changelogOpenAtMenu</c> say whether the Kerbal Changelog window is open. Two launches with one
    /// <c>-saves</c> folder: the second must report <c>changelogOpenAtStart</c> false. Writes <c>modButtonLifecycle</c> to the report.
    /// </summary>
    private void AddModButtonLifecycleScript()
    {
        var report = new System.Collections.Generic.Dictionary<string, object?>();
        _report["modButtonLifecycle"] = report;
        var stages = new System.Collections.Generic.Dictionary<string, object?>();
        report["stages"] = stages;
        var roundCounts = new System.Collections.Generic.List<string>();

        Add(() => Flight is { HubActive: true } && _frames > 10 && Flight.Hub is not null && Flight.Session is not null);
        Wait(3.0);
        Do(() => report["changelogOpenAtStart"] = ChangelogWindowOpen());
        Do(() => ModButtonStage("space-centre", stages));
        Do(() => Shot("mod-buttons-space-centre.png"));
        // Plan 2053: a real click on Kerbal Changelog's rail button opens its window; the second real click closes it.
        Do(() => report["changelogOpenBeforeRailClicks"] = ChangelogWindowOpen());
        Do(() => PressChangelogRail());
        Wait(1.5);
        Do(() => report["changelogOpenAfterFirstRailClick"] = ChangelogWindowOpen());
        Do(() => Shot("changelog-toggle-open.png"));
        Do(() => PressChangelogRail());
        Wait(1.5);
        Do(() => report["changelogOpenAfterSecondRailClick"] = ChangelogWindowOpen());
        Do(() => Shot("changelog-toggle-closed.png"));
        Do(() => Check(report["changelogOpenAfterFirstRailClick"] is true && report["changelogOpenAfterSecondRailClick"] is false,
            "a real click on the Changelog rail button opens its window and the second closes it: "
            + $"open={report["changelogOpenAfterFirstRailClick"]} afterSecond={report["changelogOpenAfterSecondRailClick"]}"));
        OpenAndWait(CraftFacility.Vab);
        Do(() => ModButtonStage("editor", stages));
        Do(() => Shot("mod-buttons-editor.png"));
        for (var round = 1; round <= 3; round++)
        {
            var r = round;
            Do(() => Flight!.RequestSpaceCentre());
            Add(() => Flight is { HubActive: true } && _stepSeconds > 2.0);
            Do(() => roundCounts.Add(ModButtonCounts("space-centre-round-" + r, stages)));
            OpenAndWait(CraftFacility.Vab);
            Do(() => roundCounts.Add(ModButtonCounts("editor-round-" + r, stages)));
        }
        Do(() => report["countsStable"] = roundCounts.Count > 0 && roundCounts.All(c => c == roundCounts[0]));
        Do(() => Check((bool)report["countsStable"]!, "the mod button counts stay the same across space centre and editor round trips"));
        Do(() => Editor.LoadFile(Path.Combine(_installPath, "Ships", "VAB", "Kerbal X.craft")));
        Wait(1.0);
        Do(() => Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed));
        Add(() => Flight is { HubActive: false } && Flight.Session is not null && Flight.Session.VesselCount == 1 && _stepSeconds > 4.0);
        Do(() => ModButtonStage("flight", stages));
        Do(() => Shot("mod-buttons-flight.png"));
        Do(() => FlowCheckInput.Key(Key.Escape, true));
        Do(() => FlowCheckInput.Key(Key.Escape, false));
        Wait(2.0);
        Do(() => Flight!.OpenPauseMenuWindow?.MainMenuButton?.EmitSignal(BaseButton.SignalName.Pressed));
        Wait(2.0);
        Do(() => Flight!.OpenPauseMenuWindow?.SaveButton?.EmitSignal(BaseButton.SignalName.Pressed));
        Add(() => _flow.Flight is null && _stepSeconds > 3.0);
        Do(() => report["changelogOpenAtMenu"] = ChangelogWindowOpen());
        // Plan 2045: what the main menu's rail holds (the owners the provider lists and the rail buttons it drew).
        Do(() => report["mainMenuToolbar"] = (ExternalModules.Provider?.ToolbarButtons() ?? new System.Collections.Generic.List<ExternalToolbarButton>()).Select(b => b.Owner + " | " + b.TextureName).ToArray());
        Do(() => report["mainMenuRailButtons"] = ModRailButtons().Select(x => x.owner + " | " + x.picture).ToArray());
        Do(() => Shot("mod-buttons-main-menu.png"));
        Do(() => report["mainMenuReached"] = _flow.Flight is null);
    }

    /// <summary>Plan 2024: a mod window of Kerbal Changelog is open (its window model's owner names the mod).</summary>
    private static bool ChangelogWindowOpen() =>
        ExternalModules.Provider?.GuiWindows().Any(w => w.Owner.Contains("Changelog", System.StringComparison.OrdinalIgnoreCase)) ?? false;

    /// <summary>
    /// Plan 2053, <c>editor-part-mods -mods-launcher-toggle</c> (the standard mod list, <c>PERIAPSIS_MODHOST_NATIVE=1</c>): a clean start in the hub with no
    /// programmatic press before. Real clicks on Kerbal Changelog's rail button, each with the window open state and the toolbar press log (per press: the
    /// state before and after, the branch taken). Writes <c>launcherToggle</c>; pictures <c>changelog-toggle-open.png</c> and <c>changelog-toggle-closed.png</c>.
    /// </summary>
    private void AddLauncherToggleScript()
    {
        var report = new System.Collections.Generic.Dictionary<string, object?>();
        _report["launcherToggle"] = report;
        Add(() => Flight is { HubActive: true } && _frames > 10 && Flight.Hub is not null && Flight.Session is not null);
        Wait(3.0);
        Do(() => report["openAtStart"] = ChangelogWindowOpen());
        Do(() => PressChangelogRail());
        Wait(1.5);
        Do(() => report["openAfterFirstRealClick"] = ChangelogWindowOpen());
        Do(() => Shot("changelog-toggle-open.png"));
        Do(() => PressChangelogRail());
        Wait(1.5);
        Do(() => report["openAfterSecondRealClick"] = ChangelogWindowOpen());
        Do(() => Shot("changelog-toggle-closed.png"));
        Do(() => report["pressLog"] = NativeProvider?.ToolbarPressLog.ToArray() ?? System.Array.Empty<string>());
        Do(() => Check(report["openAfterFirstRealClick"] is true && report["openAfterSecondRealClick"] is false,
            "a clean start: a real click on the Changelog rail button opens its window and the second closes it: "
            + $"open={report["openAfterFirstRealClick"]} afterSecond={report["openAfterSecondRealClick"]}"));
    }

    /// <summary>
    /// Plan 2053: a real click on Kerbal Changelog's rail button, pushed into the viewport as a mouse down and up at the button's centre (the head's GUI
    /// routing decides who takes it, as a player's click arrives). Reports the button's absence when the rail draws none.
    /// </summary>
    private void PressChangelogRail()
    {
        var rail = ModRailButtons().FirstOrDefault(x => x.owner.Contains("Changelog", System.StringComparison.OrdinalIgnoreCase));
        if (rail.button is null)
        {
            _report["changelogRailButton"] = "none";
            return;
        }
        var at = rail.button.GetGlobalRect().GetCenter();
        var viewport = rail.button.GetViewport();
        viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
    }

    /// <summary>
    /// Plan 2024: the scene's mod buttons: the provider's list (key, owner, picture name, on) with each press checked (on, then off; <c>reached</c> when
    /// the state followed both presses and returned), and the rail's button objects in the tree (name <c>mod:</c>+key) with whether each drew its picture.
    /// </summary>
    private void ModButtonStage(string name, System.Collections.Generic.Dictionary<string, object?> stages)
    {
        var provider = ExternalModules.Provider;
        var rows = new System.Collections.Generic.List<object?>();
        foreach (var b in provider?.ToolbarButtons().ToList() ?? new System.Collections.Generic.List<ExternalToolbarButton>())
        {
            var on0 = b.On;
            var windows0 = WindowsOf(b.Owner);
            provider!.ToolbarPress(b.Key);
            var on1 = StateOf(b.Key);
            var windows1 = WindowsOf(b.Owner);
            provider.ToolbarPress(b.Key);
            var on2 = StateOf(b.Key);
            var windows2 = WindowsOf(b.Owner);
            rows.Add(new System.Collections.Generic.Dictionary<string, object?>
            {
                ["owner"] = b.Owner,
                ["key"] = b.Key,
                ["pictureName"] = b.TextureName,
                ["picture"] = PictureOf(b.TextureName),
                ["iconLoaded"] = !string.IsNullOrEmpty(b.TextureName),
                ["on"] = new[] { on0, on1, on2 },
                ["windows"] = new[] { windows0, windows1, windows2 },
                ["reached"] = on1 != on0 && on2 == on0 && windows2 == windows0,
            });
        }
        var rail = new System.Collections.Generic.List<object?>();
        var noPicture = new System.Collections.Generic.List<string>();
        foreach (var (owner, picture, button, icon) in ModRailButtons())
        {
            rail.Add(new System.Collections.Generic.Dictionary<string, object?>
            {
                ["owner"] = owner, ["button"] = button.Name.ToString(), ["pictureName"] = picture, ["picture"] = PictureOf(picture), ["iconLoaded"] = icon,
            });
            if (!PictureLoaded(picture, icon) || button.TooltipText.Length == 0)
                noPicture.Add($"{owner} (icon path '{picture}', {PictureOf(picture)}, tooltip '{button.TooltipText}')");
        }
        stages[name] = new System.Collections.Generic.Dictionary<string, object?>
        {
            ["toolbar"] = rows,
            ["rail"] = rail,
            ["railNoPicture"] = noPicture,
            ["railCounts"] = CountsByOwner(ModRailButtons().Select(x => x.owner)),
            ["toolbarCounts"] = CountsByOwner(provider?.ToolbarButtons().Select(x => x.Owner) ?? System.Array.Empty<string>()),
        };
        Check(rows.Count > 0, $"the {name} scene lists its mod buttons: {rows.Count}");
        // Plan 2053: the owners the data hides (ExternalToolbarRail.Hidden) have no rail button.
        var shownRows = provider?.ToolbarButtons().Count(b => !ExternalToolbarRail.IsHidden(b.Owner)) ?? 0;
        Check(rail.Count == shownRows, $"the {name} rail holds one button per shown mod button: rail {rail.Count}, toolbar {shownRows} (listed {rows.Count})");
        // Plan 2035: every rail button shows its mod's picture (a text label only where the mod gave no picture name at all).
        Check(noPicture.Count == 0, $"the {name} rail buttons all show their picture: " + string.Join("; ", noPicture));
    }

    /// <summary>
    /// Plan 2035: a rail button's picture is loaded when the mod named one and the head drew it: the name is a published picture with visible
    /// pixels and the rail's icon holds a texture. Plan 2045: a button whose mod gave no picture name at all shows the head's generic glyph (drawn,
    /// with its owner's tooltip), never an empty pill; a named picture with no visible pixels is not a picture.
    /// </summary>
    private static bool PictureLoaded(string pictureName, bool iconDrawn) => pictureName.Length == 0 ? iconDrawn : iconDrawn && OpaqueOf(pictureName) > 0;

    /// <summary>Plan 2035: the number of visible (alpha above half) pixels of a published picture, 0 for a name that is not one.</summary>
    private static int OpaqueOf(string pictureName)
    {
        if (!pictureName.StartsWith(ExternalTextures.Prefix, System.StringComparison.Ordinal) || !ExternalTextures.TryGet(pictureName, out var p))
            return 0;
        var opaque = 0;
        for (var i = 3; i < p.Rgba.Length; i += 4)
            if (p.Rgba[i] > 127)
                opaque++;
        return opaque;
    }

    /// <summary>Plan 2035: writes a rail picture's published pixels to the run folder (<c>rail-&lt;scene&gt;-&lt;owner&gt;.png</c>) for a before/after look.</summary>
    private void SavePicture(string pictureName, string owner, string scene)
    {
        if (!pictureName.StartsWith(ExternalTextures.Prefix, System.StringComparison.Ordinal) || !ExternalTextures.TryGet(pictureName, out var p))
            return;
        var safe = new string(owner.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        var image = Image.CreateFromData(p.Width, p.Height, false, Image.Format.Rgba8, p.Rgba);
        image.SavePng(Path.Combine(_outDir, $"rail-{scene}-{safe}.png"));
    }

    /// <summary>Plan 2035: a published picture's size and visible pixels (<c>38x38, 510 opaque</c>), or <c>none</c>.</summary>
    private static string PictureOf(string pictureName)
    {
        if (!pictureName.StartsWith(ExternalTextures.Prefix, System.StringComparison.Ordinal) || !ExternalTextures.TryGet(pictureName, out var p) || p.Width <= 0 || p.Height <= 0)
            return "none";
        return $"{p.Width}x{p.Height}, {OpaqueOf(pictureName)} opaque";
    }

    /// <summary>Plan 2024: the counts of a stage (rail and toolbar, per owner) as text, for the round-trip comparison.</summary>
    private string ModButtonCounts(string name, System.Collections.Generic.Dictionary<string, object?> stages)
    {
        ModButtonStage(name, stages);
        var stage = (System.Collections.Generic.Dictionary<string, object?>)stages[name]!;
        return System.Text.Json.JsonSerializer.Serialize(stage["railCounts"]) + "|" + System.Text.Json.JsonSerializer.Serialize(stage["toolbarCounts"]);
    }

    private static System.Collections.Generic.Dictionary<string, int> CountsByOwner(System.Collections.Generic.IEnumerable<string> owners) =>
        owners.GroupBy(o => o).OrderBy(g => g.Key, System.StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());

    private static bool? StateOf(string key) => ExternalModules.Provider?.ToolbarButtons().FirstOrDefault(x => x.Key == key)?.On;

    /// <summary>
    /// Plan 2024: the mod's open windows, counted by namespace (a button's class and the window's class may differ within one mod). Plan 2038: a window's
    /// class can sit deeper than its button's namespace (FAR's button is <c>FerramAerospaceResearch.FARDebugAndSettings</c>, its editor window
    /// <c>FerramAerospaceResearch.FARGUI.FAREditorGUI.EditorGUI</c>), so the owner counts when it starts with the button's namespace and a dot.
    /// </summary>
    private static int WindowsOf(string owner)
    {
        var ns = NamespaceOf(owner);
        return ExternalModules.Provider?.GuiWindows().Count(w => w.Owner == owner || w.Owner.StartsWith(ns + ".", System.StringComparison.Ordinal)) ?? 0;
    }

    /// <summary>
    /// Plan 2024: the mod buttons on the visible tool rails of the tree (the hub's, the editor's, the flight's), each with its owner and whether its
    /// picture was drawn. The rails' own lists are read (a node name cannot hold the key: Godot changes its ':' and '/').
    /// </summary>
    private System.Collections.Generic.List<(string owner, string picture, Button button, bool icon)> ModRailButtons()
    {
        var rails = new System.Collections.Generic.List<ToolRail>();
        CollectRails(GetTree().Root, rails);
        var found = new System.Collections.Generic.List<(string owner, string picture, Button button, bool icon)>();
        foreach (var rail in rails)
        {
            if (!rail.IsVisibleInTree())
                continue;
            foreach (var (model, button) in rail.ExternalButtons)
                if (!button.IsQueuedForDeletion())
                    found.Add((model.Owner, model.TextureName, button, DrawsPicture(button)));
        }
        return found;
    }

    /// <summary>Plan 2035: whether a rail button's icon holds a texture (the icon sits in the button's column, so the whole subtree is searched).</summary>
    private static bool DrawsPicture(Node node) =>
        node is TextureRect { Texture: not null } || node.GetChildren().Any(DrawsPicture);

    private static void CollectRails(Node node, System.Collections.Generic.List<ToolRail> rails)
    {
        if (node is ToolRail rail)
            rails.Add(rail);
        foreach (var child in node.GetChildren())
            CollectRails(child, rails);
    }

    /// <summary>Plan 2024: the namespace of a window's or a button's owner (its type's full name without the class name).</summary>
    private static string NamespaceOf(string owner) => owner.Contains('.') ? owner[..owner.LastIndexOf('.')] : owner;

    /// <summary>
    /// Plan 2158, <c>editor-part-mods -mods-category-filters</c> (native mod layer on, the mods naming <c>CommunityCategoryKit</c> and the mods that give it filters):
    /// the editor's part list shows one button for each filter the mods added when the editor's toolbar became ready (the mod's picture, its name as the tooltip),
    /// and a press lists exactly the parts the filter's own test accepted that the list holds. Picture: <c>editor-category-filter.png</c>.
    /// </summary>
    private void AddCategoryFiltersScript()
    {
        var report = new System.Collections.Generic.Dictionary<string, object?>();
        _report["categoryFilters"] = report;
        Wait(1.0);
        string? chosen = null;
        Do(() =>
        {
            var provider = ExternalModules.Provider;
            Check(provider is not null, "the native mod layer must be on (PERIAPSIS_MODHOST_NATIVE=1)");
            var made = provider?.PartFilters() ?? System.Array.Empty<ExternalPartFilter>();
            var panel = Editor.Catalogue;
            var categories = panel.ModFilterCategories;
            report["providerFilters"] = made.Select(f => $"{f.Group}/{f.Title}: {f.Parts.Count} parts").ToArray();
            Check(made.Count > 0, "the mods added at least one part-list filter");
            Check(categories.Count == made.Count, $"the part list has a button for each filter: {categories.Count} of {made.Count}");
            var rows = new System.Collections.Generic.List<string>();
            for (var i = 0; i < categories.Count && i < made.Count; i++)
            {
                var button = panel.ModFilterButton(categories[i]);
                var drawn = button is not null && DrawsPicture(button);
                rows.Add($"{made[i].Title} tooltip='{button?.TooltipText}' picture={drawn} visible={button?.IsVisibleInTree()}");
                Check(button is not null && button.TooltipText == made[i].Title, "the button's tooltip is the filter's name: " + button?.TooltipText);
                Check(drawn, "the button draws the mod's picture: " + made[i].Title);
            }
            report["buttons"] = rows.ToArray();
            // The filter that lists most of the editor's parts is the one pressed.
            var listed = Editor.PartCatalogue.ListedParts.Select(p => p.Name).ToHashSet(System.StringComparer.Ordinal);
            if (made.Count == 0 || categories.Count != made.Count)
                return;
            var best = made.Select((f, i) => (Filter: f, Category: categories[i], Count: f.Parts.Count(listed.Contains))).OrderByDescending(x => x.Count).First();
            report["pressed"] = $"{best.Filter.Title} ({best.Count} listed of {best.Filter.Parts.Count})";
            Check(best.Count > 0, "a filter lists a part the editor shows");
            chosen = best.Category;
            panel.ScrollCategoryIntoView(chosen);
        });
        Wait(0.3);
        Do(() =>
        {
            var button = chosen is null ? null : Editor.Catalogue.ModFilterButton(chosen);
            Check(button is not null, "the filter's button exists");
            button?.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Wait(0.8);
        Do(() =>
        {
            var panel = Editor.Catalogue;
            var made = ExternalModules.Provider?.PartFilters() ?? System.Array.Empty<ExternalPartFilter>();
            var index = chosen is null ? -1 : panel.ModFilterCategories.ToList().IndexOf(chosen);
            if (index < 0)
                return;
            var expected = made[index].Parts.ToHashSet(System.StringComparer.Ordinal);
            var listedNames = panel.ListedPartNames.ToList();
            report["category"] = panel.Category;
            report["listed"] = listedNames.ToArray();
            Check(panel.Category == chosen, "the press chose the filter's category: " + panel.Category);
            Check(listedNames.Count > 0, "the filter lists parts");
            Check(listedNames.All(expected.Contains), "every listed part is one the filter's test accepted");
            var shown = Editor.PartCatalogue.ListedParts.Select(p => p.Name).Where(expected.Contains).ToHashSet(System.StringComparer.Ordinal);
            Check(shown.SetEquals(listedNames), $"every accepted part the editor lists is shown: {shown.Count} against {listedNames.Count}");
        });
        Do(() => Shot("editor-category-filter.png"));
    }

    private void AddModSceneToolbarScript()
    {
        var report = new System.Collections.Generic.Dictionary<string, object?>();
        _report["modSceneToolbar"] = report;
        // Plan 1627: a real craft in the editor (the install's Kerbal X), so the editor ship is checked with parts, not an empty assembly building.
        Do(() => Check(Editor.LoadFile(System.IO.Path.Combine(_installPath, "Ships", "VAB", "Kerbal X.craft")), "the Kerbal X must load into the editor"));
        Wait(1.0); // the craft reaches the provider at most every 0.5 s (ExternalSceneHost.CraftSource)
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            Check(provider is not null, "the native mod layer must be on (PERIAPSIS_MODHOST_NATIVE=1)");
            report["scene"] = provider?.Scene?.ToString();
            Check(provider?.Scene == ExternalScene.Editor, "the provider is in the editor scene: " + provider?.Scene);
            report["sceneAddons"] = provider?.SceneAddons.Select(a => a.GetType().FullName).ToArray();
            // Plan 1624: the editor gave the provider the system's bodies and their air (mods' situation panels list them).
            var air = provider?.BodyAir() ?? System.Array.Empty<(string Name, double SeaLevelKpa)>();
            report["bodies"] = air.Select(a => $"{a.Name}:{a.SeaLevelKpa:F2}").ToArray();
            Check(air.Count >= 2, "the editor scene has the system's bodies: " + air.Count);
            Check(air.Any(a => a.SeaLevelKpa > 50), "a body with air reads a sea-level pressure");
            var host = Flight!.ModSceneEditor;
            Check(host is not null && host.Visible, "the editor's mod layer is shown");
            var buttons = host?.Buttons.Select(b => $"{b.Model.Owner}:{b.Model.TextureName}").ToArray() ?? System.Array.Empty<string>();
            report["buttons"] = buttons;
            Check(buttons.Any(b => b.Contains("DynamicBatteryStorage", System.StringComparison.Ordinal)), "the mod's editor toolbar button is shown: " + string.Join(", ", buttons));
            // Plan 2031: KerbalEngineer's button takes its icon (app-launcher-icon) from its version 15 images bundle: the rail button has its picture with pixels.
            var kerButton = host?.Buttons.Select(b => b.Model).FirstOrDefault(m => $"{m.Owner}".Contains("KerbalEngineer", System.StringComparison.Ordinal));
            if (kerButton is not null)
            {
                var kerPicture = ExternalTextures.TryGet(kerButton.TextureName, out var kerPixels) ? $"{kerPixels.Width}x{kerPixels.Height}" : "none";
                report["kerButtonPicture"] = $"{kerButton.TextureName} ({kerPicture})";
                Check(kerPicture != "none", "the KerbalEngineer rail button has its icon with pixels: " + kerButton.TextureName);
            }
            var first = host?.Buttons.FirstOrDefault().Button;
            report["buttonVisibleInWindow"] = first is not null && first.IsVisibleInTree() && GetViewport().GetVisibleRect().Encloses(first.GetGlobalRect());
            Check(first is not null && first.IsVisibleInTree() && GetViewport().GetVisibleRect().Encloses(first.GetGlobalRect()), "the button lies inside the window");
            first?.EmitSignal(Control.SignalName.MouseEntered); // the pointer over it: the provider's hover call (the mod gave no hover callback [P])
            first?.EmitSignal(Control.SignalName.MouseExited);
            // Plan 1626: the editor's craft reached the stand-in editor's ship (one stand-in part per draft entry whose part is known).
            var entries = Flight!.ActiveEditor?.Draft.Entries.Count ?? -1;
            var shipParts = provider?.EditorShipParts.Count ?? -1;
            report["editorShip"] = $"{shipParts} stand-in parts for {entries} draft entries, given {host?.CraftSupplies} time(s)";
            Check(host is { CraftSupplies: >= 1 }, "the editor's craft was given to the provider");
            Check(entries > 0, "the loaded craft has parts: " + entries);
            Check(shipParts == entries, $"EditorLogic.ship holds the editor's craft: {shipParts} of {entries}");
        });
        Wait(0.3);
        Do(() => Shot("editor-mod-toolbar.png"));
        Do(() => CheckModLauncherLayout("editor", Flight!.ModSceneEditor));
        Do(() => CheckRailPictures("editor"));
        Wait(0.2);
        // Plan 1622: the button opens the mod's window, built from its asset bundle's prefab and drawn by the mod layer (editor-mod-window.png).
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var key = provider?.ToolbarButtons().FirstOrDefault(b => b.Owner.Contains("DynamicBatteryStorage", System.StringComparison.Ordinal))?.Key;
            if (key is not null)
                provider!.ToolbarPress(key);
        });
        Wait(0.6);
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var windows = provider?.GuiWindows().Where(w => !w.Screen).ToList() ?? new System.Collections.Generic.List<ExternalGuiWindow>();
            report["windows"] = windows.Select(w => $"{w.Title} ({w.Elements.Count} elements) at {w.X:F0},{w.Y:F0} {w.Width:F0}x{w.Height:F0}").ToArray();
            // Plan 2034: no control of a titled mod window starts above its title strip (the title is drawn in it).
            var titles = GuiControlChecks.TitleStripProblems(windows);
            report["titleStripProblems"] = titles;
            Check(titles.Count == 0, $"no control of a titled mod window starts above its title strip ({titles.Count}): " + string.Join("; ", titles.Take(4)));
            // Plan 2040: Kerbal Engineer's window, each text control with the width the head measures for its text and the width it was given.
            report["kerElements"] = windows.Where(w => w.Title.StartsWith("KERBAL ENGINEER", System.StringComparison.Ordinal))
                .SelectMany(w => w.Elements.Where(e => e.Text.Length > 0).Select(e =>
                    $"{e.Kind} '{e.Text}' at {e.X:F0},{e.Y:F0} {e.Width:F0}x{e.Height:F0} font {e.FontSize} style '{e.Style}' bold {e.Bold} measured {GuiControlChecks.TextWidth(e.Text, e.FontSize):F1} clip {e.ClipIndex}"))
                .ToArray();
            var kerCut = windows.Where(w => w.Title.StartsWith("KERBAL ENGINEER", System.StringComparison.Ordinal)).SelectMany(GuiControlChecks.CutText).ToList();
            report["kerCutText"] = kerCut;
            Check(kerCut.Count == 0, $"Kerbal Engineer's window cuts no text ({kerCut.Count}): " + string.Join("; ", kerCut.Take(4)));
            // Plan 2036: a canvas window is found by its root's name (its owner); its title is empty, the root's name is not a title.
            Check(windows.Any(w => w.Owner == "Canvas:DBSToolbar" && w.Elements.Count >= 10), "the mod's window opened from its bundle prefab: " + string.Join(", ", windows.Select(w => w.Owner)));
            // Plan 1625: the window's images carry their bundle texture's pixels, and the window lies inside the drawing area as the head draws it.
            var images = windows.SelectMany(w => w.Elements).Where(e => e.Kind == ExternalGuiKind.Texture).ToList();
            var withPixels = images.Count(e => e.TextureName.StartsWith(ExternalTextures.Prefix, System.StringComparison.Ordinal));
            report["images"] = $"{withPixels} of {images.Count} with pixels; {ExternalTextures.Count} pictures published";
            Check(images.Count > 0 && withPixels == images.Count, $"the window's images have pixels: {withPixels} of {images.Count}");
            var screen = GetViewport().GetVisibleRect().Size;
            var shown = windows.Select(w => Periapsis.GodotHead.Ui.ExternalGuiLayer.KeptOnScreen(w, ((int)screen.X, (int)screen.Y))).ToList();
            report["windowsShown"] = shown.Select(w => $"{w.Title} at {w.X:F0},{w.Y:F0} {w.Width:F0}x{w.Height:F0} in {screen.X:F0}x{screen.Y:F0}").ToArray();
            Check(shown.All(w => w.X >= 0 && w.X + w.Width <= screen.X + 0.5), "every mod window is drawn inside the screen's width");
            // Plan 1626: the window holds its rows (controls and labels end inside its height; the frame strips overhang by design).
            foreach (var w in windows.Where(w => w.Owner == "Canvas:DBSToolbar"))
            {
                var bottom = w.Elements.Where(e => e.Kind != ExternalGuiKind.Texture).Select(e => e.Y + e.Height).DefaultIfEmpty(0).Max();
                report["dbsContent"] = $"lowest control at {bottom:F0} in a {w.Height:F0} high window";
                Check(bottom <= w.Height + 1.0, $"the window holds its content: {bottom:F0} of {w.Height:F0}");
            }
            Shot("editor-mod-window.png");
        });
        Wait(0.2);
        // Plan 2036: no window title is an object's name. KerbalEngineer's and SystemHeat's windows, first shown here, cover no head panel (the editor's
        // top bar, the staging panel); the close X of Dynamic Battery Storage's window closes it and its rail button goes off with it.
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var raw = GuiControlChecks.RawTitles(provider?.GuiWindows() ?? System.Array.Empty<ExternalGuiWindow>());
            report["rawTitles"] = raw;
            Check(raw.Count == 0, $"no window title is a raw object name ({raw.Count}): " + string.Join("; ", raw.Take(4)));
        });
        Do(() => PressModButton(report, "KerbalEngineer"));
        Wait(0.6);
        Do(() => CheckFirstShowOverHud(report, "KerbalEngineer"));
        Do(() => PressModButton(report, "KerbalEngineer"));
        Wait(0.3);
        Do(() => PressModButton(report, "SystemHeat"));
        Wait(0.6);
        Do(() => CheckFirstShowOverHud(report, "SystemHeat"));
        Do(() => PressModButton(report, "SystemHeat"));
        Wait(0.3);
        Do(() => PressCloseX(report, "Canvas:DBSToolbar", "DynamicBatteryStorage"));
        Wait(0.4);
        Do(() => CheckClosedByX(report, "Canvas:DBSToolbar", "DynamicBatteryStorage"));
        Do(() => Flight!.CloseEditor());
        Wait(0.6);
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            report["sceneAfter"] = provider?.Scene?.ToString();
            Check(provider?.Scene == ExternalScene.SpaceCentre, "back in the space centre, the provider is in that scene: " + provider?.Scene);
            Check(Flight!.ModSceneEditor is { Visible: false }, "the editor's mod layer is hidden");
            var hubButtons = Flight.ModSceneHub?.Buttons.Count ?? -1;
            report["hubButtons"] = hubButtons;
            report["hubSceneAddons"] = provider?.SceneAddons.Select(a => a.GetType().FullName).ToArray();
            var hubOwners = provider?.ToolbarButtons().Select(b => b.Owner).ToArray() ?? System.Array.Empty<string>();
            report["hubButtonOwners"] = hubOwners;
            Check(hubOwners.All(o => !o.Contains("DynamicBatteryStorage", System.StringComparison.Ordinal)),
                "the editor's button went with the editor scene (the mod's window is a flight-and-editor addon): " + string.Join(", ", hubOwners));
            // Plan 1628: the editor's mod window closed with its scene.
            var hubWindows = provider?.GuiWindows().Where(w => !w.Screen).Select(w => w.Owner).ToArray() ?? System.Array.Empty<string>();
            report["hubWindowsAfterEditor"] = hubWindows;
            Check(!hubWindows.Contains("Canvas:DBSToolbar"),"the editor's mod window closed with the editor scene: " + string.Join(", ", hubWindows));
            Shot("hub-mod-toolbar.png");
        });
        Do(() => CheckModLauncherLayout("hub", Flight!.ModSceneHub));
        Do(() => CheckRailPictures("space-centre"));
        Wait(0.3);
        // Plan 1627: with SCANsat in the layer (PERIAPSIS_MODHOST_NATIVE_MODS naming it), its space-centre button opens its window from its prefab bundle.
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var key = provider?.ToolbarButtons().FirstOrDefault(b => b.Owner.Contains("SCANsat", System.StringComparison.Ordinal))?.Key;
            report["scansatButton"] = key is not null;
            // Plan 1630: a fresh game has no coverage, so the big map would paint SCANsat's unscanned grey whatever the terrain. The home body's
            // altimetry is filled through SCANsat's own map fill (by name, its metadata) before the window opens, so the picture is the terrain.
            if (key is not null)
                report["scansatFilled"] = FillScansatAltimetry();
            if (key is not null)
                provider!.ToolbarPress(key);
        });
        Wait(14.0); // SCANsat paints its big map a few rows a frame
        Do(() =>
        {
            if (report["scansatButton"] is not true)
                return;
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var big = provider?.GuiWindows().FirstOrDefault(w => w.Owner == "Canvas:SCAN_BigMap"); // plan 2036: a canvas window is its root's owner, its title is empty
            var pic = big?.Elements.Where(e => e.Kind == ExternalGuiKind.Texture)
                .Select(e => ExternalTextures.TryGet(e.TextureName, out var t) ? t : null).FirstOrDefault(t => t is { Width: 720, Height: 360 });
            // The legend is SCANsat's own colour scale (a wide, low picture in the same window): each map pixel is read as its nearest legend column.
            var legend = big?.Elements.Where(e => e.Kind == ExternalGuiKind.Texture)
                .Select(e => ExternalTextures.TryGet(e.TextureName, out var t) ? t : null).FirstOrDefault(t => t is { Width: >= 64 } && t.Height * 4 <= t.Width);
            var bright = pic is null ? double.NaN : ScansatTerrainRank(pic.Rgba, null);
            var rho = pic is null ? double.NaN : ScansatTerrainRank(pic.Rgba, legend is null ? null : (legend.Rgba, legend.Width, legend.Height));
            report["scansatHubTerrain"] = $"filled: {report["scansatFilled"]}; Spearman against our height (rows top first, every 3rd pixel): legend position {rho:F3}"
                + $" ({(legend is null ? "no legend" : $"legend {legend.Width}x{legend.Height}")}), brightness {bright:F3}";
            Check(rho > 0.9, $"SCANsat's big map in the space centre paints our terrain: Spearman {rho:F3}");
        });
        Do(() =>
        {
            if (report["scansatButton"] is not true)
                return;
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var windows = provider?.GuiWindows().Where(w => !w.Screen).ToList() ?? new System.Collections.Generic.List<ExternalGuiWindow>();
            report["scansatWindows"] = windows.Select(w => $"{w.Title} ({w.Elements.Count} elements) at {w.X:F0},{w.Y:F0} {w.Width:F0}x{w.Height:F0}").ToArray();
            Check(windows.Any(w => w.Owner.StartsWith("Canvas:SCAN", System.StringComparison.Ordinal) && w.Elements.Count >= 20),
                "SCANsat's window opened from its bundle prefab: " + string.Join(", ", windows.Select(w => w.Title)));
            // Plan 1628: the big map is painted and published (a 720 x 360 picture with more than one colour), and the frame holds the content.
            foreach (var w in windows.Where(w => w.Owner == "Canvas:SCAN_BigMap"))
            {
                var maps = w.Elements.Where(e => e.Kind == ExternalGuiKind.Texture)
                    .Select(e => ExternalTextures.TryGet(e.TextureName, out var pic) ? pic : null)
                    .Where(pic => pic is { Width: 720, Height: 360 }).Select(pic => pic!.Rgba).ToList();
                var colours = maps.Select(rgba => Enumerable.Range(0, rgba.Length / 4).Select(i => System.BitConverter.ToInt32(rgba, i * 4)).Distinct().Count()).DefaultIfEmpty(0).Max();
                var right = w.Elements.Select(e => e.X + e.Width).DefaultIfEmpty(0).Max();
                report["scansatMap"] = $"{maps.Count} map pictures, up to {colours} colours; content right edge {right:F0} in a {w.Width:F0} wide window";
                Check(colours > 1, "SCANsat's map picture is painted: " + colours + " colours");
                Check(right <= w.Width + 1.0, $"SCANsat's window holds its content: {right:F0} of {w.Width:F0}");
            }
            Shot("hub-scansat-window.png");
        });
        Wait(0.3);
        // Plan 1626: the tracking station enters its scene in the provider with a layer of its own, and Back returns to the space centre.
        Do(() => Flight!.EnterTrackingStation());
        Wait(0.6);
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            report["stationScene"] = provider?.Scene?.ToString();
            Check(Flight!.TrackingActive, "the tracking station opened");
            Check(provider?.Scene == ExternalScene.TrackingStation, "in the tracking station the provider is in that scene: " + provider?.Scene);
            Check(Flight.ModSceneStation is { Visible: true }, "the station's mod layer is shown");
            Flight.LeaveTrackingStation();
        });
        Wait(0.4);
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            report["afterStation"] = provider?.Scene?.ToString();
            Check(provider?.Scene == ExternalScene.SpaceCentre, "back from the station, the provider is in the space centre: " + provider?.Scene);
            Check(Flight!.ModSceneStation is { Visible: false }, "the station's mod layer is hidden");
        });
        Wait(0.2);
        // Plan 2035: the flight's rail, the last scene: the Kerbal X from the editor (as the lifecycle run does), its rail read without a press.
        Do(() => Shot("mod-rail-space-centre.png"));
        OpenAndWait(CraftFacility.Vab);
        Do(() => Editor.LoadFile(System.IO.Path.Combine(_installPath, "Ships", "VAB", "Kerbal X.craft")));
        Wait(1.0);
        Do(() => Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed));
        Add(() => Flight is { HubActive: false } && Flight.Session is not null && Flight.Session.VesselCount == 1 && _stepSeconds > 4.0);
        Wait(1.0);
        Do(() => CheckRailPictures("flight"));
        Do(() => Shot("mod-rail-flight.png"));
        CheckScanToolbarPictures();
    }

    /// <summary>
    /// Plan 2037: SCANsat's toolbar strip (SCAN_Toolbar) in flight. Its toolbar button is pressed, the strip is shot, and each texture element of the
    /// SCANsat windows must name a published picture with visible pixels (the icon bundle's packed toolbar sprites). Writes <c>scanToolbar</c>.
    /// </summary>
    private void CheckScanToolbarPictures()
    {
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var key = provider?.ToolbarButtons().FirstOrDefault(b => b.Owner.Contains("SCANsat", System.StringComparison.Ordinal))?.Key;
            if (key is not null)
                provider!.ToolbarPress(key);
        });
        Wait(0.6);
        Do(() => Shot("flight-scan-toolbar.png"));
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            var windows = (provider?.GuiWindows() ?? System.Array.Empty<ExternalGuiWindow>())
                .Where(w => w.Title.Contains("SCAN", System.StringComparison.Ordinal) || w.Owner.Contains("SCAN", System.StringComparison.Ordinal)).ToList();
            var textures = windows.SelectMany(w => w.Elements).Where(e => e.Kind == ExternalGuiKind.Texture).ToList();
            var empty = textures.Where(e => !PictureLoaded(e.TextureName, true)).Select(e => e.TextureName).Distinct().ToList();
            _report["scanToolbar"] = new System.Collections.Generic.Dictionary<string, object?>
            {
                ["windows"] = windows.Select(w => $"{w.Owner} | {w.Title} | screen {w.Screen} | {w.Elements.Count} elements").ToArray(),
                ["kinds"] = windows.SelectMany(w => w.Elements).GroupBy(e => e.Kind.ToString()).Select(g => $"{g.Key}:{g.Count()}").ToArray(),
                ["textureNames"] = textures.Select(e => e.TextureName).Distinct().ToArray(),
                ["textures"] = textures.Count,
                ["picturesNotLoaded"] = empty,
            };
            Check(windows.Count > 0, "SCANsat's toolbar strip is shown in flight: " + windows.Count);
            Check(textures.Count > 0, "SCANsat's toolbar strip has picture buttons: " + textures.Count);
            Check(empty.Count == 0, "SCANsat's toolbar buttons all draw their pictures: " + string.Join(", ", empty));
        });
    }

    /// <summary>
    /// Plan 2035: the mod rail buttons on screen (the scene's visible rails), read without a press: each button's owner, its picture name, the published
    /// picture's size and visible pixels and whether the rail drew it. A button with a picture name that is not loaded is listed with its owner and the
    /// name, and fails the check; a button whose mod gave no picture name shows its text label (allowed). Writes <c>railPictures-&lt;name&gt;</c>.
    /// </summary>
    private void CheckRailPictures(string name)
    {
        var rows = new System.Collections.Generic.List<object?>();
        var missing = new System.Collections.Generic.List<string>();
        var rail = ModRailButtons();
        foreach (var (owner, picture, button, icon) in rail)
        {
            rows.Add(new System.Collections.Generic.Dictionary<string, object?>
            {
                ["owner"] = owner, ["button"] = button.Name.ToString(), ["pictureName"] = picture, ["picture"] = PictureOf(picture), ["drawn"] = icon,
            });
            if (!PictureLoaded(picture, icon))
                missing.Add($"{owner} (icon path '{picture}', {PictureOf(picture)})");
            SavePicture(picture, owner, name);
        }
        _report["railPictures-" + name] = new System.Collections.Generic.Dictionary<string, object?> { ["buttons"] = rows, ["notLoaded"] = missing };
        Check(rail.Count > 0, $"the {name} shows its mod rail buttons: {rail.Count}");
        Check(missing.Count == 0, $"the {name} rail buttons all show their picture: " + string.Join("; ", missing));
    }

    private const System.Reflection.BindingFlags AnyStatic = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
    private const System.Reflection.BindingFlags AnyInstance = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

    /// <summary>Plan 2036: presses the first toolbar button whose owner contains <paramref name="ownerPart"/>, as the rail does.</summary>
    private void PressModButton(System.Collections.Generic.Dictionary<string, object?> report, string ownerPart)
    {
        var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
        var key = provider?.ToolbarButtons().FirstOrDefault(b => b.Owner.Contains(ownerPart, System.StringComparison.Ordinal))?.Key;
        report[ownerPart + "Button"] = key is not null;
        Check(key is not null, $"{ownerPart}: its toolbar button is in the editor");
        if (key is not null)
            provider!.ToolbarPress(key);
    }

    /// <summary>
    /// Plan 2036: the mod windows of an owner part, as first shown: none covers a head panel (the editor's top bar and staging panel are the reserved
    /// rectangles the window layer moves a new window off; <c>ModReservedHud</c>).
    /// </summary>
    private void CheckFirstShowOverHud(System.Collections.Generic.Dictionary<string, object?> report, string ownerPart)
    {
        var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
        var windows = provider?.GuiWindows().Where(w => !w.Screen && w.Owner.Contains(ownerPart, System.StringComparison.Ordinal)).ToList()
            ?? new System.Collections.Generic.List<ExternalGuiWindow>();
        var reserved = Periapsis.GodotHead.Ui.ModReservedHud.Rects()
            .Select(r => ((double)r.Position.X, (double)r.Position.Y, (double)r.Size.X, (double)r.Size.Y)).ToList();
        report[ownerPart + "Windows"] = windows.Select(w => $"{w.Owner}|{w.Id} at {w.X:F0},{w.Y:F0} {w.Width:F0}x{w.Height:F0}").ToArray();
        report[ownerPart + "Reserved"] = reserved.Select(r => $"{r.Item1:F0},{r.Item2:F0} {r.Item3:F0}x{r.Item4:F0}").ToArray();
        Check(windows.Count > 0, $"{ownerPart}: its window is open in the editor");
        Check(reserved.Count >= 2, $"the editor's top bar and staging panel are reserved from the mod windows: {reserved.Count}");
        var over = windows.SelectMany(w => GuiControlChecks.OverReserved(w, reserved)).ToList();
        report[ownerPart + "OverHud"] = over;
        // Plan 2036: a window covers a head panel only when no place on the screen is clear of them (then the least-overlap place is the rule's answer).
        var screen = Godot.DisplayServer.WindowGetSize();
        var clearPlace = windows.All(w => ClearPlaceExists(w, reserved, screen.X, screen.Y));
        report[ownerPart + "ClearPlaceExists"] = clearPlace;
        Check(over.Count == 0 || !clearPlace, $"{ownerPart}: its window, first shown, covers a head panel though a clear place exists ({over.Count}): " + string.Join("; ", over.Take(3)));
    }

    /// <summary>Plan 2036: whether some place on the screen (an 8 px grid) holds the window clear of every reserved rectangle.</summary>
    private static bool ClearPlaceExists(ExternalGuiWindow w, System.Collections.Generic.List<(double X, double Y, double W, double H)> reserved, int screenW, int screenH)
    {
        for (var x = 0.0; x <= screenW - w.Width; x += 8)
            for (var y = 0.0; y <= screenH - w.Height; y += 8)
                if (GuiControlChecks.OverReserved(w with { X = x, Y = y }, reserved).Count == 0)
                    return true;
        return false;
    }

    /// <summary>Plan 2036: presses a mod window's close X (the head's layer, at the centre of the box in the title strip).</summary>
    private void PressCloseX(System.Collections.Generic.Dictionary<string, object?> report, string owner, string buttonOwnerPart)
    {
        var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
        var layer = Flight!.ModSceneEditor?.Gui;
        var window = provider?.GuiWindows().FirstOrDefault(w => !w.Screen && w.Owner == owner);
        var button = provider?.ToolbarButtons().FirstOrDefault(b => b.Owner.Contains(buttonOwnerPart, System.StringComparison.Ordinal));
        report["closeXButtonOnBefore"] = button?.On;
        // Plan 2036: every button of the owner (a stale second one would make the first match the wrong button), with its key and state.
        report["closeXButtonsBefore"] = provider?.ToolbarButtons().Where(b => b.Owner.Contains(buttonOwnerPart, System.StringComparison.Ordinal))
            .Select(b => $"{b.Key} on={b.On} owner={b.Owner}").ToArray();
        Check(window is not null && layer is not null && button is { On: true }, $"{owner} and its lit rail button are open before the close X");
        if (window is null || layer is null)
            return;
        // Plan 2036: the box is taken from the layer's own copy of the window (the one its Press hit-tests), not the provider's snapshot, which can differ.
        window = layer.Windows.FirstOrDefault(x => !x.Screen && x.Owner == owner) ?? window;
        var box = Periapsis.GodotHead.Ui.ExternalGuiLayer.CloseBox(window);
        // Plan 2036 (diagnostic): the window's own elements under the press point (window coordinates), so a mod control under the X is named.
        var local = box.Position + box.Size / 2f - new Godot.Vector2((float)window.X, (float)window.Y);
        report["closeXUnder"] = window.Elements.Where(e => local.X >= e.X && local.X < e.X + e.Width && local.Y >= e.Y && local.Y < e.Y + e.Height)
            .Select(e => $"{e.Kind} '{e.Text}' key={e.Key} at {e.X:F0},{e.Y:F0} {e.Width:F0}x{e.Height:F0}").ToArray();
        Check(layer.Press(box.Position + box.Size / 2f), $"the close X of {owner} takes the press");
    }

    /// <summary>Plan 2036: after a close X: the window is gone and its rail button is off (the mod's own callback ran).</summary>
    private void CheckClosedByX(System.Collections.Generic.Dictionary<string, object?> report, string owner, string buttonOwnerPart)
    {
        var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
        var stillOpen = provider?.GuiWindows().Any(w => !w.Screen && w.Owner == owner) ?? true;
        var button = provider?.ToolbarButtons().FirstOrDefault(b => b.Owner.Contains(buttonOwnerPart, System.StringComparison.Ordinal));
        report["closeXButtonOnAfter"] = button?.On;
        report["closeXDecision"] = provider?.LastGuiClose;
        report["closeXPressNote"] = Periapsis.GodotHead.Ui.ExternalGuiLayer.LastPressNote;
        report["closeXButtonsAfter"] = provider?.ToolbarButtons().Where(b => b.Owner.Contains(buttonOwnerPart, System.StringComparison.Ordinal))
            .Select(b => $"{b.Key} on={b.On} owner={b.Owner}").ToArray();
        Check(!stillOpen, $"the close X closes {owner}");
        Check(button is { On: false }, $"the rail button follows the close X: on={button?.On}");
        Shot("editor-mod-closed.png");
    }

    /// <summary>The newest loaded assembly of that name (the layer loads its stand-ins and the mods into a context per provider).</summary>
    private static System.Reflection.Assembly? Newest(string name, string type) =>
        System.AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => a.GetName().Name == name && a.GetType(type) is not null);

    /// <summary>The stand-in home body, or null.</summary>
    private static object? HomeBody() =>
        Newest("Assembly-CSharp", "FlightGlobals")?.GetType("FlightGlobals")?.GetMethod("GetHomeBody", AnyStatic)?.Invoke(null, null);

    /// <summary>
    /// Plan 1630: fills the home body's altimetry coverage through SCANsat's own map fill (<c>SCANUtil.getData(CelestialBody)</c>, then
    /// <c>SCANdata.fillMap(SCANtype)</c> with every altimetry flag; names from its metadata). Returns what was done, for the report.
    /// </summary>
    private static string FillScansatAltimetry()
    {
        try
        {
            var scansat = Newest("SCANsat", "SCANsat.SCANUtil");
            var body = HomeBody();
            var get = scansat?.GetType("SCANsat.SCANUtil")?.GetMethods(AnyStatic)
                .FirstOrDefault(m => m.Name == "getData" && m.GetParameters() is [{ ParameterType.Name: "CelestialBody" }]);
            var data = body is null ? null : get?.Invoke(null, new[] { body });
            var fill = data?.GetType().GetMethod("fillMap", AnyInstance);
            var type = fill?.GetParameters()[0].ParameterType;
            if (data is null || fill is null || type is null)
                return $"not filled (body {body is not null}, data {data is not null}, fill {fill is not null})";
            long flags = 0;
            foreach (var name in System.Enum.GetNames(type).Where(n => n.Contains("Altimetry", System.StringComparison.Ordinal)))
                flags |= System.Convert.ToInt64(System.Enum.Parse(type, name));
            fill.Invoke(data, new[] { System.Enum.ToObject(type, flags) });
            return $"altimetry flags {flags} on {body}";
        }
        catch (System.Exception e)
        {
            return "fill failed: " + (e.InnerException ?? e).Message;
        }
    }

    /// <summary>
    /// Plan 1630: Spearman rank correlation of the big map's pixel brightness (720 x 360, rows top first, as slice 17 measured in a flight) against our
    /// terrain height at each pixel's latitude and longitude (the layer's terrain hook), over the whole map; NaN when the hook is missing.
    /// </summary>
    private static double ScansatTerrainRank(byte[] rgba, (byte[] Rgba, int Width, int Height)? legend)
    {
        double Value(int o)
        {
            if (legend is not { } l)
                return 0.299 * rgba[o] + 0.587 * rgba[o + 1] + 0.114 * rgba[o + 2];
            var row = l.Height / 2;
            var best = 0;
            var bestD = double.MaxValue;
            for (var c = 0; c < l.Width; c++)
            {
                var q = 4 * (row * l.Width + c);
                double dr = rgba[o] - l.Rgba[q], dg = rgba[o + 1] - l.Rgba[q + 1], db = rgba[o + 2] - l.Rgba[q + 2];
                var d = dr * dr + dg * dg + db * db;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }
        var hooks = Newest("Assembly-CSharp", "Periapsis.ModHost.Native.Game.GameHooks")?.GetType("Periapsis.ModHost.Native.Game.GameHooks");
        if (hooks?.GetField("TerrainHeight", AnyStatic)?.GetValue(null) is not System.Func<string, double, double, double?> height
            || HomeBody() is not { } body || body.GetType().GetField("bodyName")?.GetValue(body) is not string name)
            return double.NaN;
        var xs = new System.Collections.Generic.List<double>();
        var hs = new System.Collections.Generic.List<double>();
        for (var y = 0; y < 360; y += 3)
            for (var x = 0; x < 720; x += 3)
            {
                double lat = (359.5 - y) / 2.0 - 90.0, lon = (x + 0.5) / 2.0 - 180.0;
                var o = 4 * (y * 720 + x);
                xs.Add(Value(o));
                hs.Add(height(name, lat, lon) ?? 0);
            }
        static double[] Ranks(System.Collections.Generic.List<double> v)
        {
            var idx = Enumerable.Range(0, v.Count).OrderBy(i => v[i]).ToArray();
            var r = new double[v.Count];
            for (var i = 0; i < idx.Length;)
            {
                var j = i;
                while (j + 1 < idx.Length && System.Math.Abs(v[idx[j + 1]] - v[idx[i]]) < 1e-12)
                    j++;
                for (var k = i; k <= j; k++)
                    r[idx[k]] = (i + j) / 2.0;
                i = j + 1;
            }
            return r;
        }
        var ra = Ranks(xs);
        var rb = Ranks(hs);
        double ma = ra.Average(), mb = rb.Average(), sab = 0, saa = 0, sbb = 0;
        for (var i = 0; i < ra.Length; i++)
        {
            sab += (ra[i] - ma) * (rb[i] - mb);
            saa += (ra[i] - ma) * (ra[i] - ma);
            sbb += (rb[i] - mb) * (rb[i] - mb);
        }
        return saa > 0 && sbb > 0 ? sab / System.Math.Sqrt(saa * sbb) : 0;
    }

    /// <summary>
    /// Plan 2340, <c>editor-part-mods -mods-editor-limits</c> (native layer on): the camera at its farthest in the assembly building, then, when the hangar
    /// extender runs, its toolbar button pressed and the camera at its new farthest. With the mod the farthest distance, the hall the camera and the craft in
    /// hand are held in and the camera's real distance grow by the mod's factor and the building is hidden; without it (the negative control, a run with the
    /// mod not selected) the limits are the room's own. Pictures: <c>editor-limits-start.png</c>, <c>editor-limits-extended.png</c> (with the mod).
    /// </summary>
    private void AddEditorLimitsScript()
    {
        var report = new System.Collections.Generic.Dictionary<string, object?>();
        _report["editorLimits"] = report;
        double startMax = 0, startEffective = 0;
        Vector3 startHall = Vector3.Zero;
        var withMod = false;
        // Plan 2340: -show-building turns the mod's own "hide the buildings" setting off, so the press scales the building instead; a craft gives the scale.
        var showBuilding = FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-show-building") is not null;
        var prefix = showBuilding ? "editor-limits-shown" : "editor-limits";
        report["showBuilding"] = showBuilding;
        if (showBuilding)
        {
            Do(() =>
            {
                var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
                var page = provider?.SettingsPages().FirstOrDefault(p => p.Fields.Any(f => f.Id == "hideHangars"));
                Check(page is not null && provider!.SetSettingValue(page.Id, "hideHangars", "False"), "the mod's hideHangars setting can be turned off");
                Check(Editor.LoadFile(System.IO.Path.Combine(_installPath, "Ships", "VAB", "Kerbal X.craft")), "the Kerbal X must load into the editor");
            });
        }
        Wait(1.0);
        Do(() =>
        {
            var provider = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            Check(provider is not null, "the native mod layer must be on (PERIAPSIS_MODHOST_NATIVE=1)");
            withMod = provider?.SceneAddons.Any(a => a.GetType().Name == "FSeditorExtender") == true;
            report["modRunning"] = withMod;
            var camera = Editor.Scene.Camera;
            startMax = camera.DistanceLimits.Max;
            startHall = Editor.Scene.HallBounds()?.Size ?? Vector3.Zero;
            report["startLimits"] = Editor.EditorLimits.ToString();
            report["startMaxDistance"] = startMax;
            report["startHall"] = startHall.ToString();
            Check(Editor.EditorLimits.CameraMaxDistance is > 0.999 and < 1.001 && !Editor.EditorLimits.ConstructionWidened && !Editor.EditorLimits.BuildingHidden,
                "before any press the camera's farthest distance and the hall are the room's own: " + Editor.EditorLimits);
            camera.PitchDegrees = 20;
            camera.Distance = startMax;
        });
        Wait(0.5);
        Do(() =>
        {
            startEffective = Editor.Scene.Camera.EffectiveDistance;
            report["startEffectiveDistance"] = startEffective;
            Shot(prefix + "-start.png");
        });
        Do(() =>
        {
            if (!withMod)
            {
                Check(ReferenceEquals(Editor.EditorLimits, ExternalEditorLimits.Identity), "without the mod the limits are unchanged: " + Editor.EditorLimits);
                return;
            }
            var provider = (Periapsis.ModHost.Native.NativeModuleProvider)ExternalModules.Provider!;
            var buttons = provider.ToolbarButtons();
            report["buttons"] = buttons.Select(b => b.Key + " (" + b.Owner + ")").ToArray();
            var key = buttons.FirstOrDefault(b => b.Owner.Contains("ToolbarControl", System.StringComparison.Ordinal))?.Key;
            Check(key is not null, "the hangar extender's toolbar button is up");
            if (key is not null)
                provider.ToolbarPress(key);
        });
        Wait(1.0);
        Do(() =>
        {
            if (!withMod)
                return;
            var limits = Editor.EditorLimits;
            var camera = Editor.Scene.Camera;
            var hall = Editor.Scene.HallBounds()?.Size ?? Vector3.Zero;
            report["extendedLimits"] = limits.ToString();
            report["extendedMaxDistance"] = camera.DistanceLimits.Max;
            report["extendedHall"] = hall.ToString();
            Check(limits.CameraMaxDistance > 4.99 && limits.CameraMaxDistance < 5.01, "the mod widened the camera's farthest distance by its factor 5: " + limits);
            Check(System.Math.Abs(camera.DistanceLimits.Max - startMax * limits.CameraMaxDistance) < 1e-6, $"the camera's farthest distance follows: {startMax:F1} -> {camera.DistanceLimits.Max:F1} m");
            Check(startHall.X > 0 && hall.X > startHall.X * 4.99 && hall.Y > startHall.Y * 4.99 && hall.Z > startHall.Z * 4.99,
                $"the hall the craft in hand is held in grows by the factor: {startHall} -> {hall}");
            if (showBuilding)
            {
                report["interiorBuildingScale"] = Editor.Interior.BuildingScale;
                Check(!limits.BuildingHidden && Editor.Interior.HallVisible, "with hideHangars off the building stays drawn");
                Check(limits.BuildingScale > 4.99 && limits.BuildingScale < 5.01 && System.Math.Abs(Editor.Interior.BuildingScale - limits.BuildingScale) < 1e-9,
                    $"the building is drawn at the mod's scale: relayed {limits.BuildingScale}, drawn {Editor.Interior.BuildingScale}");
            }
            else
            {
                Check(limits.BuildingHidden, "the mod hid the building");
            }
            camera.Distance = camera.DistanceLimits.Max;
        });
        Wait(0.5);
        Do(() =>
        {
            if (!withMod)
                return;
            var effective = Editor.Scene.Camera.EffectiveDistance;
            report["extendedEffectiveDistance"] = effective;
            Check(effective > startEffective * 2, $"the camera really stands farther out: {startEffective:F1} -> {effective:F1} m");
            Shot(prefix + "-extended.png");
        });
        if (!showBuilding)
            return;
        // Nearer, so the craft beside the scaled building gives the scale (the room's own camera stopped at the walls 30 m out).
        Do(() => Editor.Scene.Camera.Distance = 140);
        Wait(0.5);
        Do(() => Shot(prefix + "-extended-near.png"));
        // The second press puts the building back to its own size.
        Do(() =>
        {
            var provider = (Periapsis.ModHost.Native.NativeModuleProvider)ExternalModules.Provider!;
            var key = provider.ToolbarButtons().FirstOrDefault(b => b.Owner.Contains("ToolbarControl", System.StringComparison.Ordinal))?.Key;
            if (key is not null)
                provider.ToolbarPress(key);
        });
        Wait(1.0);
        Do(() =>
        {
            report["shrunkLimits"] = Editor.EditorLimits.ToString();
            report["shrunkInteriorBuildingScale"] = Editor.Interior.BuildingScale;
            Check(System.Math.Abs(Editor.Interior.BuildingScale - 1.0) < 1e-6, "the second press draws the building at its own size: " + Editor.Interior.BuildingScale);
            Check(Editor.Scene.Camera.DistanceLimits.Max < startMax + 1e-6, "the camera's farthest distance is the room's again");
            Editor.Scene.Camera.Distance = Editor.Scene.Camera.DistanceLimits.Max;
        });
        Wait(0.5);
        Do(() => Shot(prefix + "-shrunk.png"));
    }
}
