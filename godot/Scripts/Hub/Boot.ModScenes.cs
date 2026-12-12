// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Godot;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.World;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 1620 (ADR-020, experimental): the native mod DLL layer in the space centre and the editor. When an external module provider is set (the layer is
/// on), entering the hub or an editor starts that scene in the provider (its addons, toolbar buttons and scenario modules), shown by an
/// <see cref="ExternalSceneHost"/> over the scene; the flight enters its own scene on its first step. The provider's scenario modules are read from the game's
/// folder when the game starts (<c>modscenarios.cfg</c>) and written there each time a scene starts (the original saves the game on a scene change [P]).
/// </summary>
public partial class Boot
{
    private ExternalSceneHost? _modSceneHub;
    private ExternalSceneHost? _modSceneEditor;

    /// <summary>The hub's mod layer (the harness reads it), or null when the layer is off.</summary>
    internal ExternalSceneHost? ModSceneHub => _modSceneHub;

    /// <summary>The editor's mod layer (the harness reads it), or null when the layer is off.</summary>
    internal ExternalSceneHost? ModSceneEditor => _modSceneEditor;

    /// <summary>Reads the game's saved scenario modules into the provider (once, when the game starts).</summary>
    private void LoadModScenarios()
    {
        if (ExternalModules.Provider is not { } provider || ActiveGameSlug is null)
            return;
        provider.LoadScenarios(GameFolderOrOpen().ReadExternalScenarios(ActiveGameSlug));
        LoadModSettings(provider);
    }

    /// <summary>
    /// Plan 2311 slice C: the game's saved mod settings (<c>modsettings.cfg</c>) go into the mods' settings nodes before any scene starts, so the mods read
    /// the player's values. Plan 2312: a game without the file gets the mods' defaults (LoadSettings with no text resets), never the values the last game
    /// held in this session; a new game's file is written when it is created (BootFlow).
    /// </summary>
    private void LoadModSettings(IExternalModuleProvider provider)
    {
        if (provider is not IExternalModSettings settings || ActiveGameSlug is null)
            return;
        settings.LoadSettings(GameFolderOrOpen().ReadExternalSettings(ActiveGameSlug));
    }

    /// <summary>
    /// Writes the provider's scenario modules into the game's folder (<paramref name="slug"/>, default the active game). Plan 1647: also on every save of
    /// a flight (F5, a named save, an autosave): before, only a scene start wrote them, so a flight saved and resumed lost what the mods keep in their
    /// scenarios (the scanning mod's coverage: measured 0.0291 % before, 0 after a resume in a second launch) [C].
    /// </summary>
    private void SaveModScenarios(string? slug = null)
    {
        slug ??= ActiveGameSlug;
        if (ExternalModules.Provider is not { } provider || slug is null)
            return;
        if (provider.SaveScenarios() is { } text)
            GameFolderOrOpen().WriteExternalScenarios(slug, text);
        // Plan 2311 slice C: the mods' settings pages are saved with the scenarios (a new game's first save writes the page's values).
        if (provider is IExternalModSettings settings && settings.SaveSettings() is { } settingsText)
            GameFolderOrOpen().WriteExternalSettings(slug, settingsText);
    }

    /// <summary>Starts <paramref name="scene"/> (the space centre or the editor) in the provider and shows its layer; the other layer is hidden.</summary>
    private void EnterModScene(ExternalScene scene)
    {
        if (ExternalModules.Provider is null)
            return;
        if (scene == ExternalScene.SpaceCentre && _modSceneHub is null && _hub is not null)
        {
            _modSceneHub = new ExternalSceneHost(_hub.View.Rail) { StockClockButton = _hub.View.ClockButton }; // plan 2015: the mods' buttons are in the hub's own rail, with its stock buttons
            _hub.View.AddChild(_modSceneHub);
        }
        if (scene == ExternalScene.Editor && _modSceneEditor is null)
        {
            var layer = new CanvasLayer { Layer = 26, Name = "EditorModLayer" };
            AddChild(layer);
            // Plan 2068: the editor's mod buttons are a row at the bottom, to the right of the symmetry bar and left of the staging column.
            _modSceneEditor = new ExternalSceneHost(null, horizontalRail: true) { RailPlacement = PlaceEditorRail };
            layer.AddChild(_modSceneEditor);
            _modSceneEditor.Gui.HandDrop = EditorHandDroppedOnWindow; // plan 2132
            _modSceneEditor.Rail.Resized += ReserveEditorRoom; // plan 2015 (2068): the symmetry bar moves left of the row when it has buttons
        }
        if (scene == ExternalScene.Editor)
            ReserveEditorRoom();
        // Plan 1626: the tracking station has a layer of its own over the station's map.
        if (scene == ExternalScene.TrackingStation && _modSceneStation is null)
        {
            var layer = new CanvasLayer { Layer = 26, Name = "StationModLayer" };
            AddChild(layer);
            // Plan 2068: the station's mod buttons are a row at the top, between the station's list and its right-hand column.
            _modSceneStation = new ExternalSceneHost(null, horizontalRail: true) { RailPlacement = PlaceStationRail };
            layer.AddChild(_modSceneStation);
        }
        _modSceneHub?.Deactivate();
        _modSceneEditor?.Deactivate();
        _modSceneStation?.Deactivate();
        SupplyModSceneBodies();
        SupplyModGameState(false);
        SupplyModFacilityLevels(); // plan 1626
        var host = scene switch
        {
            ExternalScene.Editor => _modSceneEditor,
            ExternalScene.TrackingStation => _modSceneStation,
            _ => _modSceneHub,
        };
        if (host is not null)
            host.CraftSource = scene == ExternalScene.Editor ? (EditorCraftVersion, EditorCraftForMods) : null; // plan 1626: EditorLogic.ship follows the editor's craft
        if (host is not null)
        {
            host.CareerSource = CareerForMods; // plan 1639
        }
        var activateClock = System.Diagnostics.Stopwatch.StartNew();
        host?.Activate(scene);
        if (activateClock.ElapsedMilliseconds >= 100)
            GD.Print($"[Periapsis] mod scene {scene}: the provider's scene start took {activateClock.ElapsedMilliseconds} ms (one frame)");
        if (scene == ExternalScene.SpaceCentre)
            RefreshFacilityPricesFromHost(); // plan 1898: the space centre's buildings exist now
        if (scene == ExternalScene.Editor)
            _editor?.RefreshModFilters(); // plan 2158: the mods' part-list filters, added as the editor's toolbar became ready
        SaveModScenarios();
    }

    /// <summary>
    /// Plan 1898: the upgrade costs and level counts a host's mod gives the space centre's buildings (its stand-in building objects, read once the space centre
    /// has started) replace the install's figures in the career. Nothing changes when the host gives none.
    /// </summary>
    private void RefreshFacilityPricesFromHost()
    {
        if (ExternalModules.Provider is not Periapsis.Sim.World.IExternalFacilityLevels host || _session?.Facilities is not { } levels)
            return;
        if (host.FacilityLimitRows() is { Count: > 0 } limitRows)
        {
            levels.ReplaceLimitRows(limitRows); // plan 2160: the mod's own limits (part count, mass, size, crew, contracts, ...)
            GD.Print("[Periapsis.Godot] facility limits from the host: " + limitRows.Count + " figures");
        }
        if (host.FacilityCosts() is not { Count: > 0 } costs)
            return;
        levels.ReplacePrices(levels.Prices.WithCosts(costs));
        GD.Print("[Periapsis.Godot] facility prices from the host: " + string.Join(", ", costs.Select(pair => pair.Key + " " + pair.Value.Length + " levels")));
    }

    private ExternalSceneHost? _modSceneStation;

    /// <summary>The tracking station's mod layer (the harness reads it), or null when the layer is off.</summary>
    internal ExternalSceneHost? ModSceneStation => _modSceneStation;

    /// <summary>Plan 1626: a number that changes whenever the editor's craft does (the draft's version and the craft's name); 0 with no editor.</summary>
    private bool EditorHandDroppedOnWindow(ExternalGuiWindow window) =>
        _editor is { } editor && editor.Placement.Placing && ExternalModules.EditorInventoryPartOfWindow(window.Owner, window.Id) is { } containerId
        && editor.DropHandOnInventory(containerId); // plan 2132: a part carried to an open KIS inventory window goes into it

    private long EditorCraftVersion() =>
        _editor is not { } editor ? 0 : ((long)editor.Draft.Version << 32) ^ (uint)(editor.TypedShipName ?? "").GetHashCode();

    /// <summary>Plan 1626: the editor's craft for the provider (<see cref="IExternalModuleProvider.SupplyEditorCraft"/>), or null with no editor.</summary>
    private ExternalEditorCraft? EditorCraftForMods()
    {
        if (_editor is not { } editor)
            return null;
        var name = editor.TypedShipName ?? Periapsis.Sim.Craft.EditorCraftFiles.DefaultNewCraftName;
        return ExternalEditorCraft.FromDraft(editor.Draft, n => editor.PartCatalogue.TryGet(n, out var d) ? d : null, name);
    }

    /// <summary>Plan 1626: our facilities' building levels for the provider (none in a game without levels: mods then read the top level).</summary>
    private void SupplyModFacilityLevels()
    {
        if (ExternalModules.Provider is not { } provider || _session?.Facilities is not { Leveled: true } levels)
            return;
        var map = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);
        foreach (var building in Periapsis.Sim.Career.FacilityBuildings.All)
            map[building] = levels.LevelOf(building);
        provider.SupplyFacilityLevels(map);
    }

    /// <summary>
    /// Plan 1639: the game's career for the provider (<see cref="IExternalModuleProvider.SupplyCareer"/>): the mode, funds, reputation, science and the
    /// world firsts our contract engine recorded. Null with no game.
    /// </summary>
    private ExternalCareer? CareerForMods()
    {
        if (_session is null)
            return null;
        var state = CareerFiles.State;
        var mode = _session.GameMode;
        var career = Periapsis.Sim.Save.GameModeRules.HasFunds(mode) && Periapsis.Sim.Save.GameModeRules.HasReputation(mode);
        var reached = state?.Contracts?.Milestones is { } m ? ExternalCareer.FromMilestones(m) : System.Array.Empty<(string, string, bool)>();
        // Plan 2055: the researched tech nodes a mod's tech query reads (null in a sandbox: no gate).
        return new ExternalCareer(career, state?.Funds ?? 0, state?.Reputation ?? 0, state?.Science ?? 0, reached) { Researched = _session.TechEnabled ? _session.Tech.Nodes.ToList() : null };
    }

    private Periapsis.Sim.Config.BodyCatalogue? _modSceneCatalogue;

    /// <summary>The stock system's bodies as the provider is given them outside a flight (the catalogue must have been parsed).</summary>
    private System.Collections.Generic.IReadOnlyList<ExternalBody> ModSceneBodyList()
    {
        var home = _modSceneCatalogue!.Bodies.TryGetValue(_boot!.BodyId, out var h) ? h.Name : null;
        return ExternalSceneBodies.From(_modSceneCatalogue, home);
    }

    /// <summary>Plan 2099: the longest a loading-screen frame spends on the steps that share a frame (the turns of one wait) before it draws again, in milliseconds (<c>PERIAPSIS_MOD_START_SLICE_MS</c>).</summary>
    internal const double ModStartSliceMs = 40;

    /// <summary>
    /// Plan 2098: the first start of the mods (the native host makes its world and runs every mod's Awake and Start on its first scene call) as loading steps,
    /// so the loading screen keeps drawing and names what runs. Plan 2099: every announced unit (a mod's phase, a body, the planetary system's pieces) gets a
    /// frame of its own and the text names it before it runs; only the turns of one wait (the same text) share a frame, up to the slice's time. The frames of
    /// the start are not held to the display's rate or the engine's cap (a frame then costs the drawing alone, and there are about 190 of them), and the player's
    /// pacing is put back when it ends (<c>PERIAPSIS_MOD_START_KEEP_FRAME_CAP=1</c> keeps it, for a measurement). The provider is not used by anything else until
    /// this ends (the hub's first frame comes after the load). Nothing is yielded when the provider has no staged start or its mods have started already (a
    /// second load): <see cref="EnterModScene"/> then finds nothing left to do.
    /// </summary>
    private System.Collections.Generic.IEnumerable<LoadStep> ModStartSteps(double firstFraction, double span)
    {
        // Plan 2253: a world that started before this (the boot load mirrors the bodies and starts the world in the install call) has no staged start left,
        // but its terrain is still measured in the hub's one frame (3.5 to 5.9 s of a 59-folder set). Its terrain and biome maps are given here, a body a
        // frame, so EnterModScene does not measure them again.
        if (ExternalModules.Provider is IExternalStagedStart { WorldStarted: true } started && _session is not null)
        {
            var startedProvider = ExternalModules.Provider;
            using (var terrain = started.SupplyTerrainSteps(() => _session?.SupplyExternalTerrain(startedProvider!)))
                while (terrain.MoveNext())
                    yield return new LoadStep(firstFraction + span * terrain.Current.Progress, ModStartText(terrain.Current), firstFraction + span);
            _stagedTerrainSession = _session;
            yield break;
        }
        if (ExternalModules.Provider is not IExternalStagedStart { WorldStarted: false } staged || _boot?.StockBodiesConfigText is not { Length: > 0 } text)
            yield break;
        var slice = double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_START_SLICE_MS"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var sliceEnv) ? sliceEnv : ModStartSliceMs;
        _modSceneCatalogue ??= Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text);
        var shotPath = System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_START_SHOT") is { Length: > 0 } shotEnv ? shotEnv : null;
        var shotAfter = int.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_START_SHOT_FRAME"), out var shotFrame) ? shotFrame : 20;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var logAll = System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_START_UNITS") == "1";
        var frames = 0;
        var longest = 0.0;
        var longestGap = 0.0;
        var lastTextChange = 0.0;
        string? lastLabel = null;
        var progress = 0.0;
        var savedMaxFps = Engine.MaxFps;
        var savedVsync = DisplayServer.WindowGetVsyncMode();
        var liftCap = System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_START_KEEP_FRAME_CAP") != "1";
        if (liftCap)
        {
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        }
        try
        {
            // The same calls as EnterModScene makes first, in the same order: the bodies (the world starts with them), their air, then the terrain.
            IEnumerable<LoadStep> Slices(System.Collections.Generic.IEnumerator<ExternalStartStep> steps)
            {
                ExternalStartStep next = default;
                var resumed = false;
                while (true)
                {
                    var begun = clock.Elapsed.TotalMilliseconds;
                    var more = StagedWork.RunSlice(steps, slice, () => clock.Elapsed.TotalMilliseconds, out next, (ran, ms) =>
                    {
                        if (logAll)
                            GD.Print($"[Periapsis] mod start: unit {ModStartText(ran)} [{ran.Phase} {ran.Mod}]: {ms:F1} ms");
                        else if (ms >= 100)
                            GD.Print($"[Periapsis] mod start: slow unit {ModStartText(ran)} [{ran.Mod}]: {ms:F0} ms");
                    }, resumed, next, step => !step.Continues);
                    longest = System.Math.Max(longest, clock.Elapsed.TotalMilliseconds - begun);
                    if (!more)
                        yield break;
                    resumed = true;
                    frames++;
                    var label = ModStartText(next);
                    var now = clock.Elapsed.TotalMilliseconds;
                    if (label != lastLabel)
                    {
                        longestGap = System.Math.Max(longestGap, now - lastTextChange);
                        lastTextChange = now;
                        lastLabel = label;
                    }
                    GD.Print($"[Periapsis] mod start: {label} ({clock.ElapsedMilliseconds} ms in)");
                    progress = System.Math.Max(progress, next.Progress); // the bar never goes back
                    yield return new LoadStep(firstFraction + span * progress, label, firstFraction + span);
                    // A harness picture of the screen with a name on it: PERIAPSIS_MOD_START_SHOT=<png path> saves the frame drawn after the Nth announcement.
                    if (shotPath is not null && frames == shotAfter)
                        SaveShot(shotPath);
                }
            }
            using (var steps = staged.StartWorldSteps(ModSceneBodyList()))
                foreach (var step in Slices(steps))
                    yield return step;
            // The terrain's own set-up (the head's terrain hooks) runs next: named before it runs, as every unit is.
            yield return new LoadStep(firstFraction + span * 0.79, ModStartText(new ExternalStartStep(ExternalStartPhase.Terrain, "", 0, 0)), firstFraction + span);
            var provider = ExternalModules.Provider!;
            try
            {
                provider.SupplySceneBodies(ModSceneBodyList()); // the world exists: the second mirror, as SupplyModSceneBodies makes it
                provider.SupplyAtmosphere(ExternalSceneBodies.Atmosphere(_modSceneCatalogue));
            }
            catch (Exception e)
            {
                GD.PushWarning("[modhost-native] scene bodies: " + e.Message);
            }
            using (var terrain = staged.SupplyTerrainSteps(() => _session?.SupplyExternalTerrain(provider)))
                foreach (var step in Slices(terrain))
                    yield return step;
            _stagedTerrainSession = _session; // plan 2253: this session's terrain and biome maps are given (EnterModScene does not give them again)
            GD.Print($"[Periapsis] mod start: done in {clock.ElapsedMilliseconds} ms over {frames + 1} frames, longest {longest:F0} ms, longest gap between two texts {longestGap:F0} ms");
        }
        finally
        {
            if (liftCap)
            {
                Engine.MaxFps = savedMaxFps;
                DisplayServer.WindowSetVsyncMode(savedVsync);
            }
        }
    }

    private static string ModStartText(ExternalStartStep step)
    {
        var index = step.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var count = step.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return step.Phase switch
        {
            ExternalStartPhase.Starting when step.Index > 0 => Txt.Get("#PERI_boot_starting_mod_x", step.Mod, index, count),
            ExternalStartPhase.Starting => Txt.Get("#PERI_boot_mod_host"),
            ExternalStartPhase.Bodies => Txt.Get("#PERI_boot_starting_body_x", step.Mod, index, count),
            ExternalStartPhase.BodyMap => Txt.Get("#PERI_boot_body_map_x", step.Mod, index, count),
            ExternalStartPhase.PartPrefabs => Txt.Get("#PERI_boot_mod_prefabs"),
            ExternalStartPhase.Settling or ExternalStartPhase.FinishSettling => Txt.Get("#PERI_boot_settling_mod_x", step.Mod, index, count),
            ExternalStartPhase.Finishing => Txt.Get("#PERI_boot_finishing_mod_x", step.Mod, index, count),
            ExternalStartPhase.PlanetarySystem when step.Index == 1 => Txt.Get("#PERI_boot_building_the_planetary_system"),
            ExternalStartPhase.PlanetarySystem => Txt.Get("#PERI_boot_starting_the_planetary_system"),
            ExternalStartPhase.SystemSettling => Txt.Get("#PERI_boot_waiting_for_the_planetary_system"),
            ExternalStartPhase.MenuAddons => Txt.Get("#PERI_boot_starting_the_menu_mods"),
            ExternalStartPhase.Terrain when step.Index > 0 => Txt.Get("#PERI_boot_terrain_body_x", step.Mod, index, count),
            ExternalStartPhase.Terrain => Txt.Get("#PERI_boot_preparing_the_terrain"),
            _ => Txt.Get("#PERI_boot_mapping_the_biomes"),
        };
    }

    /// <summary>
    /// Plan 1624: the provider is given the system's bodies and their air from the stock body catalogue before the hub or editor scene starts, so mods'
    /// situation panels list the bodies and read real pressure and temperature (the flight gives its own each step).
    /// </summary>
    /// <summary>Plan 2253: the session whose terrain and biome maps the start gave the provider (null before it runs).</summary>
    private object? _stagedTerrainSession;

    private void SupplyModSceneBodies()
    {
        if (ExternalModules.Provider is not { } provider || _boot?.StockBodiesConfigText is not { Length: > 0 } text)
            return;
        try
        {
            _modSceneCatalogue ??= Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text);
            provider.SupplySceneBodies(ModSceneBodyList());
            provider.SupplyAtmosphere(ExternalSceneBodies.Atmosphere(_modSceneCatalogue));
            // Plan 1630: the hub's and editor's terrain, as the flight gives it. Plan 2253: the start gave this session's terrain already (ModStartSteps), and a
            // second supply measures every body again (3 to 6 s, one frame); it is skipped then.
            if (_session is null || !ReferenceEquals(_stagedTerrainSession, _session))
                _session?.SupplyExternalTerrain(provider);
        }
        catch (Exception e)
        {
            GD.PushWarning("[modhost-native] scene bodies: " + e.Message);
        }
    }

    /// <summary>
    /// Plan 1625: tells the provider the game's save folder (the game's slug, the folder name its saves live in) and whether the map view is shown, so
    /// mods' <c>HighLogic.SaveFolder</c> and <c>MapView.MapIsEnabled</c> read the head's state.
    /// </summary>
    private void SupplyModGameState(bool mapOpen) => ExternalModules.Provider?.SupplyGameState(ActiveGameSlug, mapOpen);

    /// <summary>
    /// Plan 2068: the width of the editor's mod row when it is fitted: four buttons to a row, the pill's padding and the gaps. The row wraps into more rows beyond
    /// that, so the symmetry bar's room does not change with the number of mods.
    /// </summary>
    private static float EditorRowWidth => UiTheme.Px(4f * UiTheme.RailButtonWidth + 3f * UiTheme.Gap * 0.5f + 2f * UiTheme.PanelPadding);

    /// <summary>
    /// Plan 2068: the editor's mod row, at the bottom: its right edge a gap left of the staging column, its bottom level with the symmetry bar's, so the row sits
    /// to the right of the bar and left of the staging column. It wraps upward when long.
    /// </summary>
    private void PlaceEditorRail(ToolRail rail)
    {
        var view = GetViewport().GetVisibleRect().Size;
        var margin = UiTheme.Px(UiTheme.Margin);
        var gap = UiTheme.Px(UiTheme.Gap);
        var right = _editor?.StagingColumn?.Panel is { Visible: true } staging ? staging.GetGlobalRect().Position.X - gap : view.X - margin;
        // The row is as wide as the room between the parts list and the staging column (four buttons at most): on a narrow window the list's edge is the limit.
        // The catalogue control covers the whole editor; its visible panel (the parts list) is the child named CataloguePanel.
        var listRight = _editor?.Catalogue?.FindChild("CataloguePanel", true, false) is Control { Visible: true } catalogue ? (float)(catalogue.GetGlobalRect().End.X + gap) : margin;
        // The row's left edge also clears the symmetry bar's minimum width (the bar is left of the row, a margin in from the window's left edge): on a narrow window the
        // row narrows to fit beside the bar (two buttons a row at 1152 px) rather than the bar running under it.
        var barMin = _editor?.Symmetry?.Panel is { } barPanel ? (float)barPanel.GetCombinedMinimumSize().X : 0f;
        var leftLimit = Mathf.Max(listRight, margin + barMin + gap);
        var width = Mathf.Clamp((float)(right - leftLimit), UiTheme.Px(UiTheme.RailButtonWidth + 2f * UiTheme.PanelPadding), EditorRowWidth);
        rail.FitToWidth(width);
        // Its bottom is the symmetry bar's bottom: lower, it runs into the editor's transient status line at the bottom centre ("Loaded <craft>").
        var bottom = _editor?.Symmetry?.Panel is { Visible: true } bar ? bar.GetGlobalRect().End.Y : view.Y - UiTheme.Px(UiTheme.EditorSymmetryBottom);
        rail.GlobalPosition = new Vector2(right - rail.Size.X, bottom - rail.Size.Y);
        // The bar keeps clear of the row's width as it is now (the row can change width with its fit, so the reserve follows it).
        if (_editor?.Symmetry is { } symmetry)
        {
            // The row is no wider than the width it was fitted to, so the bar leaves that width (its size can lag a frame behind the fit).
            var reserve = rail.ExternalButtons.Count > 0 ? width + gap : 0f;
            if (Mathf.Abs(symmetry.RightReserve - reserve) > 0.5f)
                symmetry.RightReserve = reserve;
        }
    }

    /// <summary>
    /// Plan 2068: the tracking station's mod row, at the top: in the band under the station's top bar, between the vessel list and the right-hand column (the
    /// overlays and the vessel panels), wrapping into more rows when the space is short. It starts level with the vessel list's top.
    /// </summary>
    private void PlaceStationRail(ToolRail rail)
    {
        var view = GetViewport().GetVisibleRect().Size;
        var margin = UiTheme.Px(UiTheme.Margin);
        var gap = UiTheme.Px(UiTheme.Gap);
        // The band under the station's top bar, between the vessel list (left) and the right-hand column. Beside the top bar there is no room on a narrow window:
        // its contents make it about 740 px wide at 1280 and about 720 px at 1152.
        var left = (_tracking?.View.ListPanel is { Visible: true } list ? (float)list.GetGlobalRect().End.X : margin + UiTheme.Px(UiTheme.StationPanelWidth)) + gap;
        var top = _tracking?.View.TopBar is { Visible: true } bar ? (float)bar.GetGlobalRect().End.Y + gap : margin;
        var right = view.X - margin - UiTheme.Px(UiTheme.StationInfoWidth) - gap;
        rail.FitToWidth(Mathf.Max(UiTheme.Px(UiTheme.RailButtonWidth + 2f * UiTheme.PanelPadding), (float)(right - left)));
        rail.GlobalPosition = new Vector2(left, top);
    }

    /// <summary>
    /// Plan 2015 (2068): the symmetry bar leaves the mod row its room at its right (the row's width and a gap; none when the row has no buttons), so the bar and
    /// the row never overlap; the staging column is no longer moved. Called when the row changes size and when the editor opens.
    /// </summary>
    private void ReserveEditorRoom()
    {
        var rail = _modSceneEditor?.Rail;
        var room = rail is { ExternalButtons.Count: > 0 } r ? (float)r.Size.X + UiTheme.Px(UiTheme.Gap) : 0f;
        if (_editor?.Symmetry is { } bar)
            bar.RightReserve = room;
        if (_editor?.StagingColumn is { } column)
            column.RightReserve = 0f;
    }

    /// <summary>Hides both layers (the flight takes over; its first step enters the flight scene in the provider).</summary>
    private void LeaveModScenes()
    {
        SupplyModGameState(false);
        _modSceneHub?.Deactivate();
        _modSceneEditor?.Deactivate();
        _modSceneStation?.Deactivate(); // plan 1626
    }
}
