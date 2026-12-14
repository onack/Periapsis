// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Data.Scene;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Career;
using Periapsis.Mod.AlarmClock;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Time;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The space-centre hub, the craft picker, the settings window and the way between the hub and a flight (plan 273), the part of <see cref="Boot"/> that is about
/// <em>which scene the player is in</em>. The hub is the flight scene with the session frozen: the site of plan 262 under the home body, a camera orbiting the pad,
/// and <see cref="HubController"/> over it. A click on the pad or the runway opens the <see cref="CraftPicker"/>; a pick is spawned through the shared
/// <see cref="DemoFreePlaySession.TrySpawnCraftAtSite"/> (plan 260) and the session is unfrozen, as the Unity host's <c>SpawnVesselFromPath</c> does. The flight menu's
/// Space Centre button saves the game (the <c>persistent</c> save point of the <em>active game only</em>) and freezes the session again with its vessels kept.
/// </summary>
public partial class Boot
{
    private HubController? _hub;
    private bool _hubActive;
    private CanvasLayer? _modalLayer;
    private CraftPicker? _craftPicker;
    private SettingsWindow? _settingsWindow;
    private KeyBindings _bindings = new(null);
    private GameFolder? _gameFolder;
    private readonly Dictionary<CraftFacility, VesselEditor> _editors = new();
    private VesselEditor? _editor;

    /// <summary>The shared player-preferences file; set by <see cref="BootFlow"/> (a boot started any other way opens its own).</summary>
    public SettingsService? Settings { get; set; }

    /// <summary>The cache folder the settings window shows; set by <see cref="BootFlow"/>.</summary>
    public GodotCachePath? CachePath { get; set; }

    /// <summary>Raised to leave for the install folder picker (the settings window's button); null hides the button.</summary>
    public Action? ChangeInstall { get; set; }

    /// <summary>True while the hub is shown (the session is frozen, the site is on screen).</summary>
    public bool HubActive => _hubActive;

    /// <summary>The hub's front, or null before the node is ready.</summary>
    public HubController? Hub => _hub;

    /// <summary>The craft picker open over the hub, or null.</summary>
    public CraftPicker? OpenCraftPickerWindow => _craftPicker;

    /// <summary>The settings window, or null while it is closed.</summary>
    public SettingsWindow? OpenSettingsWindow => _settingsWindow;

    /// <summary>The space-centre site built so far (the harness projects facilities through it), or null.</summary>
    public SpaceCentreNodes? Site => _siteNodes;

    /// <summary>The vessel's radial up in the Godot world (from the body's centre; the harness compares it with the camera's up).</summary>
    public Vector3 RadialUp => _radialUp;

    /// <summary>The space centre site's up in the Godot world (zero before the site exists).</summary>
    public Vector3 SiteUpDirection => SiteUp();

    /// <summary>The orbit camera.</summary>
    public OrbitCamera? FlightCamera => _camera;

    /// <summary>The sky's nodes and numbers (plan 293: the hub draws the sky too).</summary>
    public AtmosphereNodes? Atmosphere => _atmosphere;

    /// <summary>The sun light.</summary>
    public SunLight? Sun => _sun;

    /// <summary>The flight HUD.</summary>
    public Hud? FlightHud => _hud;

    /// <summary>The flight input (the harness reads the keys it was given).</summary>
    public FlightInput? FlightKeys => _input;

    /// <summary>The active game's slug, or null when the flight belongs to none (a run started from the command line).</summary>
    public string? ActiveGameSlug => _quick?.ActiveGame ?? Request?.GameSlug;

    /// <summary>Whether the sun casts shadows now (the Graphics page's option).</summary>
    public bool SunShadows => _sun?.Shadows ?? false;

    /// <summary>How far from the camera the sun's shadows are drawn now, metres (plan 280).</summary>
    public double SunShadowDistance => _sun?.ShadowDistance ?? 0.0;

    /// <summary>Launches a craft from the hub at a site, as a pick in the craft picker does (the harness uses it where the picker is not under test).</summary>
    public void LaunchCraft(CraftListEntry entry, SpawnSite site) => LaunchFromHub(entry, site);

    /// <summary>True once the home body's terrain has built every chunk the camera asks for (the hub's first seconds draw it a little at a time).</summary>
    public bool TerrainSettled => _boot is not null && _bodies?.TerrainFor(_boot.BodyId) is { IsSettled: true };

    /// <summary>The rendered vessel (the harness counts its part nodes).</summary>
    public VesselNodes? Vessel => _vessel;

    /// <summary>The flight's HUD, its part picker and orbit camera (a harness that drives the scene as the player does reads them).</summary>
    public Hud? HudNode => _hud;

    /// <inheritdoc cref="HudNode"/>
    public PartPicker? PickerNode => _picker;

    /// <inheritdoc cref="HudNode"/>
    public OrbitCamera? CameraNode => _camera;

    /// <summary>The vessel editor shown over the hub (plan 274), or null.</summary>
    public VesselEditor? ActiveEditor => _editor;

    /// <summary>The craft file the last hub launch picked, or null.</summary>
    public string? LastLaunchedCraft { get; private set; }

    /// <summary>The settings, opened here when the boot flow did not give one.</summary>
    private SettingsService SettingsOrOpen() =>
        Settings ??= SettingsService.Open(null, null);

    /// <summary>The shadow distance of the shared graphics setting (plan 280), or its default when the file holds none.</summary>
    private static double ShadowDistanceSetting(SettingsService settings) =>
        settings.Current.Graphics?.ShadowDistanceMetres ?? Periapsis.Data.Settings.GraphicsSettings.DefaultShadowDistanceMetres;

    /// <summary>Builds the hub's front, wires the HUD's flight menu and the settings, and reads the bindings. Called once the HUD, camera and map exist.</summary>
    private void BuildHub()
    {
        var settings = SettingsOrOpen();
        _bindings = settings.Bindings();
        UiKit.SetHotkeyLabeler(_bindings.Label);
        _input!.Bindings = _bindings;
        _quick!.Bindings = _bindings;
        _map!.Bindings = _bindings;
        _sun!.SetShadowQuality(settings.Graphics.ShadowQuality);
        ApplyQuality(settings.Graphics);
        _sun.ShadowDistance = ShadowDistanceSetting(settings);
        settings.Changed += OnSettingsChanged;

        _modalLayer = new CanvasLayer { Layer = 30 };
        AddChild(_modalLayer);
        _hub = new HubController(_camera!, () => _siteNodes, () => _session!.VesselCount > 0);
        AddChild(_hub);
        _hub.View.StrategySource = () => _session?.Strategies;
        _hub.View.ContractsSource = () => _session;
        _hub.FacilityClicked += OnHubClick;
        // Plan 2127: a vessel standing on the pad or the runway has a marker over it: Recover or Fly.
        _hub.Markers.VesselsOn = site => _session?.VesselsOnSite(site) ?? Array.Empty<LaunchSiteVessel>();
        _hub.SiteVesselPressed += AskAboutSiteVessel;
        // Plan 417: a career game hovers and right-clicks every building to show its level and open its info and upgrade panel.
        _hub.Picker.ExtraTargets = name => FacilityInfoModel.IsInfoTarget(_session!, name);
        _hub.LevelLineOf = name => FacilityInfoModel.HoverLevelLine(_session!, name);
        _hub.FacilityRightClicked += name => OpenFacilityInfo(name);
        _hub.View.ResumeRequested += ResumeFlightFromHub;
        _hub.View.SettingsRequested += OpenSettings;
        _hub.View.FlagRequested += OpenFlagPicker;
        _hub.View.SetFlag(_session!.AgencyFlag);
        _hub.View.BindMessages(_session.Messages);
        _hub.View.BindAlarms(_session, SwitchFromAlarmOutsideFlight, WarpHubToAlarm); // plan 1654: Switch goes to the craft's flight
        _hub.View.WarpRequested += RequestHubWarp;
        _hub.View.WarpToDayRequested += WarpHubToMorning;
        _hud!.SpaceCentreRequested += ReturnToHub;
        _hud.SettingsRequested += OpenSettings;
        BuildTracking();
    }

    public override void _ExitTree()
    {
        // Plan 2279: this node is one session's head. Its exit is not the game's quit (a new game, a load or the start menu replaces it), so the
        // mods are not told the game quits here: BootFlow's exit does that (QuitMods, plan 2024), once per process.
        if (Settings is not null)
            Settings.Changed -= OnSettingsChanged;
        // Plan 420: the space centre's prefab reader is a thread; a flight that is left must not leave it blocked on its queue, nor a loading screen over the menu.
        _siteNodes?.Stop();
        // Plan 431: the relief bake thread makes Godot images; left running at exit it crashed the engine's teardown (a segfault after the scenario had passed).
        _bodies?.Shutdown();
        // Plan 450: the JIT warm-up thread (it can run 30 s) is stopped and joined too.
        JitWarmup.Stop();
        // Plan 2258: the mods' method warm-up is stopped and joined the same way.
        Periapsis.ModHost.Native.ModMethodWarmUp.Stop();
        // Plan 700: the part templates are models outside the tree; only their owner can free them.
        _vessel?.FreeTemplates();
        // The crew portrait tiles are viewports with worlds of their own: still alive when the renderer shuts down they leave its framebuffers in use and the engine segfaults at exit
        // (the `report` scenario, which launches a crewed craft again, was the one that showed it: no worker was busy). Freed here while the renderer is there.
        _hud?.Crew?.ReleaseTiles(immediate: true);
        _transitionScreen?.Finish();
    }

    /// <summary>Plan 345: the preset's terrain and water shader levels.</summary>
    private void ApplyQuality(Periapsis.Data.Settings.GodotGraphicsSettings graphics)
    {
        var levels = Periapsis.Data.Settings.GraphicsQualityRules.ShaderLevels(graphics.Quality);
        _bodies?.SetQuality((float)levels.LodBias, levels.DetailQuality);
        if (_bodies is not null)
            _bodies.TerrainLodPreset = levels.Level; // plan 1499
        // Plan 385: the per-frame budget of the planned-orbit rebuild while a node is dragged.
        if (_map is not null)
            _map.NodeDragBudgetMs = Periapsis.Data.Settings.GraphicsQualityRules.NodeDragBudgetMs(graphics.Quality);
        // Plan 373: the part lights that are real lights at once.
        if (_vessel is not null)
            _vessel.MaxActiveLights = graphics.MaxActiveLights;
    }

    private void OnSettingsChanged()
    {
        if (Settings is null)
            return;
        _bindings = Settings.Bindings();
        UiKit.SetHotkeyLabeler(_bindings.Label);
        if (_input is not null)
            _input.Bindings = _bindings;
        if (_quick is not null)
            _quick.Bindings = _bindings;
        if (_map is not null)
            _map.Bindings = _bindings;
        if (_sun is not null)
            _sun.SetShadowQuality(Settings.Graphics.ShadowQuality);
        ApplyQuality(Settings.Graphics);
        if (_sun is not null)
            _sun.ShadowDistance = ShadowDistanceSetting(Settings);
    }

    // ---- entering and leaving the hub -------------------------------------------------------------------------------------------

    /// <summary>
    /// Shows the hub: the session is frozen with its vessels kept, the HUD and the vessel windows step aside, the camera frames the site. The flight is only a frozen
    /// state behind the hub, so nothing is torn down.
    /// </summary>
    private void EnterHub()
    {
        _hubActive = true;
        PerfLog.Scene = "hub";
        PerfLog.Event("hub entered");
        _hubWarp = 1.0;
        _hubSkipTargetUt = null;
        _hubRefusedRate = null;
        _session!.Frozen = true;
        // Plan 639: leaving the flight unloads everything in it; what is in an atmosphere on a falling path is destroyed (debris after a recovery included).
        _session.DestroyDoomedUnloadedVessels(leavingFlight: true);
        // Plan 345: the flight is put away: the other vessels and flags of its last frame were posed for the flight's camera, so they are freed or hidden, and a primary vessel that was
        // removed (terminated in the tracking station) gives its nodes back.
        _others?.ReleaseAll();
        _flags?.HideAll();
        _asteroids?.HideAll(); // plan 688
        _comets?.HideAll(); // plan 799
        if (_session.VesselCount == 0)
            _vessel?.Clear();
        _rcsPuffs?.Clear();
        _smoke?.Clear();
        if (_map is { Active: true })
            _map.Toggle();
        // The map's M key and the part picker belong to the flight.
        _map?.SetProcessUnhandledInput(false);
        if (_picker is not null)
            _picker.Enabled = false;
        if (_hud is not null)
            _hud.Visible = false;
        // Before a vessel stands on it the flat stand-in plane has no pose; the real pad is the site.
        _ground?.Hide();
        if (_session.VesselCount == 0 && _vessel is not null)
            _vessel.Root.Visible = false;
        // Plan 342: the hub's camera is the hub's own: no pinned heading or free view from the flight, framed again about the home body's pad.
        _camera!.ClearFixedHeading();
        _camera.ClearFreeView();
        _hub!.Enter(GameDisplayName(), ModeLine(), _session.GameMode);
        _music?.Play(SoundRules.HubMusicClip);
        _music?.PlayAmbience(HubAmbienceClip());
        _camera.MakeCurrent();
        GD.Print($"[Periapsis.Godot] space centre: hub entered, {_session.VesselCount} vessel(s) kept, UT {_session.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)}");
        EnterModScene(ExternalScene.SpaceCentre); // plan 1620
    }

    private void LeaveHub()
    {
        _hubActive = false;
        PerfLog.Scene = "flight";
        LeaveModScenes(); // plan 1620
        _hub!.Leave();
        _music?.Play(null);
        _music?.PlayAmbience(null);
        _map?.SetProcessUnhandledInput(true);
        if (_picker is not null)
            _picker.Enabled = true;
        if (_hud is not null)
            _hud.Visible = true;
        if (_vessel is not null)
            _vessel.Root.Visible = true;
        _camera!.MakeCurrent();
    }

    /// <summary>The flight menu's Space Centre: saves the game, then freezes the flight behind the hub.</summary>
    private void ReturnToHub()
    {
        if (_hubActive || _session is null || _hub is null)
            return;
        CloseSettings();
        _session.ForgetRevert(); // plan 1160: leaving for the space centre loses the revert options, and the save below must not keep them
        // Plan 788: this save is the hub's (a resume enters the hub), though the hub is entered just after it.
        _savingFromHub = true;
        try
        {
            if (_quick is not null && !_quick.Autosave("space centre"))
                GD.Print("[Periapsis.Godot] space centre: nothing saved (the flight belongs to no game)");
        }
        finally
        {
            _savingFromHub = false;
        }
        EnterHub();
    }

    /// <summary>Plan 788: true while the save that leaves the flight for the hub is written.</summary>
    private bool _savingFromHub;

    /// <summary>The hub's Resume flight button (plan 1608: not a pad click) with a vessel in the world: leaves the hub and goes on with the flight.</summary>
    private void ResumeFlightFromHub()
    {
        if (!_hubActive || _session is null || _session.VesselCount == 0)
            return;
        CloseCraftPicker();
        _session.Frozen = false;
        LeaveHub();
        GD.Print("[Periapsis.Godot] space centre: flight resumed");
    }

    // ---- facility clicks, the picker and the launch -----------------------------------------------------------------------------

    private void OnHubClick(string nodeName, HubClick click)
    {
        if (_craftPicker is not null || _settingsWindow is not null)
            return;
        switch (click.Kind)
        {
            case HubClickKind.OpenCraftPicker:
                OpenCraftPicker(nodeName, click);
                break;
            case HubClickKind.EnterTrackingStation:
                // Plan 334: the station is a scene of its own (the map with no active flight), not the flight with the map toggled.
                EnterTrackingStation();
                break;
            case HubClickKind.OpenVesselEditor:
                // Plan 420: the building's editor is built behind the loading screen (the first time it is a long build) and shown once its interior stands.
                BeginTransition(Txt.Get("#PERI_hub_opening_the_x", HubFacilityRules.DisplayName(nodeName)), Txt.Get("#PERI_hub_building_the_editor"), () => OpenEditor(click.Facility), () => _editor is null || _editor.FirstFrameReady, () => _editor?.LoadProgress() ?? (1.0, Txt.Get("#PERI_ed_ready")));
                break;
            case HubClickKind.OpenScienceArchive:
                // Plan 406: the research building lists what the game has collected; a sandbox game earns no science, so it says so.
                if (_session!.ScienceEnabled)
                    _hub!.View.OpenScienceArchive(_session);
                else
                    _hub!.View.ShowNotice(Txt.Get("#PERI_hub_sandbox_science_points_are_not_earne"));
                break;
            case HubClickKind.OpenTechTree:
                // Plan 407: the research building is the tech tree; a sandbox game has everything, so the tree is hidden and it says so.
                if (_session!.TechEnabled)
                    OpenTechTree();
                else
                    _hub!.View.ShowNotice(Txt.Get("#PERI_hub_sandbox_every_part_is_available_so_t"));
                break;
            case HubClickKind.OpenAstronautComplex:
                // Plan 408: the roster with levels; a career game also hires and dismisses.
                _hub!.View.OpenAstronautComplex(_session!, null, Periapsis.Data.Content.InstallLayout.DataDirectory(_installRoot));
                break;
            case HubClickKind.OpenMissionControl:
                // Plan 422: the contracts screen; a game without contracts says so (and the clock is run first so offers exist before any flight).
                if (_session!.ContractsActive)
                {
                    _session.ContractsTickNow();
                    _hub!.View.OpenMissionControl(_session);
                }
                else
                {
                    _hub!.View.ShowNotice(Txt.Get("#PERI_ed_contracts_are_a_career_rule_this_gam"));
                }
                break;
            case HubClickKind.OpenAdministration:
                // Plan 424: strategies; a game mode without them says so.
                if (_session!.AdministrationNotice is { } administrationNotice)
                    _hub!.View.ShowNotice(administrationNotice);
                else
                    _hub!.View.OpenAdministration(_session);
                break;
            case HubClickKind.ShowNotice:
                _hub!.View.ShowNotice(click.Notice ?? "");
                break;
        }
    }

    /// <summary>Plan 417 (harness): launches a craft file at a site the way a pick in the craft picker does, with every refusal of the hub's launch (parts, mass, funds, technology). False when it was refused or failed.</summary>
    public bool LaunchCraftAt(string craftPath, CraftFacility facility, SpawnSite site) =>
        LaunchFromHub(new CraftListEntry(Path.GetFileNameWithoutExtension(craftPath), craftPath, CraftSource.Install, facility, DateTime.UtcNow), site);

    /// <summary>Plan 417: opens the info and upgrade panel of a building over the hub (the right click; the harness calls it with a name). Null when it is not one of the nine or a window is open.</summary>
    public FacilityInfoPanel? OpenFacilityInfo(string nodeName)
    {
        if (_hub is null || _session is null || _craftPicker is not null || _settingsWindow is not null)
            return null;
        return FacilityInfoModel.Build(_session, nodeName) is null ? null : _hub.View.OpenFacilityInfo(_session, nodeName);
    }

    /// <summary>The craft the picker of a facility lists: the game's and the install's, of the building the facility launches from, in the shared order.</summary>
    public System.Collections.Generic.IReadOnlyList<CraftListEntry> CraftFor(CraftFacility facility)
    {
        var slug = ActiveGameSlug;
        var gameRoot = slug is null ? null : GameFolderOrOpen().GameDirectoryPath(slug);
        var folders = CraftFolders.FromRoots(gameRoot, _installRoot);
        var entries = CraftList.ForFacility(CraftList.Compose(folders), facility);
        // Plan 2286: a craft with a part the install does not hold is listed and marked (the picker shows the names; the launch refuses it).
        if (_session is null || _boot?.PartCatalogue is not { } catalogue)
            return entries;
        return entries.Select(e => e with { MissingParts = _session.CraftFileMissingParts(e.Path, catalogue) }).ToList();
    }

    private TechIcons? _techIcons;
    private PartPreviewRenderer? _techPreviews;

    /// <summary>Plan 407: the node icons the research window loaded (the harness counts them), or null until it was opened.</summary>
    public TechIcons? TechIconsInUse => _techIcons;

    /// <summary>Plan 407: the click on a facility by its node name, as the hub's picking resolves it (the harness presses the research building without aiming at it).</summary>
    public void ClickFacility(string nodeName) => OnHubClick(nodeName, HubFacilityRules.Resolve(nodeName, _session is { VesselCount: > 0 }));

    /// <summary>Plan 407: opens the research building's tech tree window over the hub (icons from the install's textures, part pictures rendered on demand).</summary>
    public TechTreeWindow? OpenTechTree(bool? open = null)
    {
        if (_hub is null || _session is null)
            return null;
        _techIcons ??= new TechIcons(_bodies?.SharedCatalog, Path.Combine(_installRoot, "GameData"), message => GD.Print(message));
        if (_techPreviews is null && _boot?.PartCatalogue is { } catalogue)
        {
            _techPreviews = new PartPreviewRenderer(new EditorPartModels(catalogue, Path.Combine(_installRoot, "GameData"), message => GD.Print(message)));
            AddChild(_techPreviews);
        }
        return _hub.View.OpenTechTree(_session, _techIcons, _techPreviews, open);
    }

    private void OpenCraftPicker(string nodeName, HubClick click)
    {
        var entries = CraftFor(click.Facility);
        var site = Txt.Get(click.Site.IsRunway() ? "#PERI_hub_site_runway" : "#PERI_hub_site_pad");
        // Plan 346: the other places the building launches from (the clicked one first).
        var sites = new List<(SpawnSite Site, string Label)> { (click.Site, click.Site.IsRunway() ? LaunchSiteMarkers.RunwayLabel : LaunchSiteMarkers.PadLabel) };
        foreach (var other in SurfaceSites.LaunchSitesFor(click.Site.IsRunway(), _surfaceSource?.Records, _boot?.BodyId ?? -1)) // plan 2332 (slice O)
            sites.Add((other.Site, other.Label));
        var replaces = _session!.VesselCount > 0
            ? " " + Txt.Get("#PERI_hub_the_flight_in_progress_was_saved_whe").TrimStart()
            : "";
        _craftPicker = new CraftPicker(Txt.Get("#PERI_hub_launch_from_the_x", site), Txt.Get("#PERI_hub_picker_sub", HubFacilityRules.DisplayName(nodeName), Txt.Get(click.Facility == CraftFacility.Sph ? "#PERI_hub_spaceplane_hangar_lc" : "#PERI_hub_assembly_building_lc")) + replaces, entries, sites);
        _craftPicker.Chosen += entry =>
        {
            var chosenSite = _craftPicker!.SelectedSite;
            // Plan 2100: the launch checks run before the loading screen; a craft that fails them opens the window and nothing loads (the picker stays, to pick another).
            if (ShowLaunchChecks(entry, chosenSite, revert: false))
                return;
            // Plan 2127: a vessel on that pad or runway is asked about first (recover it and go on, or abort and stay in the picker), before anything loads.
            void Go() => BeginTransition(Txt.Get("#PERI_hub_launching_x", entry.Name), Txt.Get("#PERI_hub_building_the_craft"), () => LaunchFromHub(entry, chosenSite), LaunchSettled);
            if (AskIfSiteBlocked(chosenSite, Go))
                return;
            Go();
        };
        _craftPicker.Cancelled += CloseCraftPicker;
        _modalLayer!.AddChild(_craftPicker);
        _hub!.SetInputEnabled(false);
    }

    // ---- the vessel editor (plan 274) ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the vessel editor of a building over the hub: the hub's overlay and facility clicks step aside, the editor's own camera and panels take the screen. The editor
    /// is built the first time a building is opened and keeps its draft while the hub is shown again.
    /// </summary>
    // Plan 1452: the active game's hidden-parts list (hidden-parts.txt), read once per slug and kept; the editor asks on every redraw.
    private string? _hiddenPartsSlug;
    private HashSet<string>? _hiddenPartsCache;

    private IReadOnlySet<string>? HiddenPartsOfActiveGame()
    {
        if (ActiveGameSlug is not { } slug)
            return null;
        if (_hiddenPartsCache is null || !string.Equals(_hiddenPartsSlug, slug, StringComparison.Ordinal))
        {
            _hiddenPartsCache = GameFolderOrOpen().ReadHiddenParts(slug);
            _hiddenPartsSlug = slug;
        }
        return _hiddenPartsCache;
    }

    private void SetPartHiddenInActiveGame(string partName, bool hidden)
    {
        if (ActiveGameSlug is not { } slug || HiddenPartsOfActiveGame() is not { } current)
            return;
        var next = new HashSet<string>(current, StringComparer.Ordinal);
        if (hidden)
            next.Add(partName);
        else
            next.Remove(partName);
        if (GameFolderOrOpen().WriteHiddenParts(slug, next))
            _hiddenPartsCache = next;
    }

    public VesselEditor? OpenEditor(CraftFacility facility)
    {
        if (_editor is not null || !_hubActive || _boot?.PartCatalogue is not { } catalogue)
            return _editor;
        if (!_editors.TryGetValue(facility, out var editor))
        {
            // Plan 810: the editor is kept across game switches, so every per-game path reads the active slug when it is used, never when the editor is built.
            var sceneFacility = facility == CraftFacility.Sph ? EditorFacility.SPH : EditorFacility.VAB;
            editor = new VesselEditor(
                sceneFacility, catalogue, Path.Combine(_installRoot, "GameData"), _session!.Localization, () => _bindings,
                () => ActiveGameSlug is { } s ? facility == CraftFacility.Sph ? GameFolderOrOpen().ShipsSphPath(s) : GameFolderOrOpen().ShipsVabPath(s) : null,
                () => ActiveGameSlug is { } s ? GameFolderOrOpen().EditorPath(s) : null,
                () => CraftFor(facility),
                () => _boot?.ResourceDensities,
                () => ActiveGameSlug is { } s ? GameFolderOrOpen().ReadSavePointSfs(s, GameFolder.PersistentName) : null)
            {
                TextureCatalog = _bodies?.SharedCatalog,
                SubassembliesDirectory = () => ActiveGameSlug is { } s ? GameFolderOrOpen().SubassembliesPath(s) : null, // plan 751
                BodyConfigText = _boot?.StockBodiesConfigText,
                SurfaceRecords = () => _surfaceSource?.Records, // plan 2332 (slice O): the launch list leaves out a planet pack's removed sites
                HomeBodyId = () => _boot?.BodyId ?? -1,
                Availability = () => _session?.PartAvailability,
                HiddenParts = HiddenPartsOfActiveGame, // plan 1452
                SetPartHidden = SetPartHiddenInActiveGame,
                FundsSession = () => _session,
                PhysicsConfig = () => _boot?.PhysicsConfig,
                ShadowQuality = () => Settings!.Graphics.ShadowQuality, // Settings is opened (??=) before the hub is built
                CrewStars = member => _session is { } s ? s.ExperienceOf(member).Stars : "",
                LiveRoster = () => _session?.Roster, // plan 640: tourists of an accepted tour are in the live roster before any save
                LastLaunchName = () => _session?.Revert is { } r && (r.Facility == RevertRecord.SphFacility) == (facility == CraftFacility.Sph) ? RevertRule.EditorShipName(r) : null, // plan 804
            };
            editor.ReturnRequested += CloseEditor;
            editor.LaunchRequested += path => LaunchFromEditor(editor, path);
            _editors[facility] = editor;
            AddChild(editor);
            editor.SupplyCareerToMods(); // plan 2055: the mods read the career (tech gate) from the building's first frame
            // Entering the building brings back the craft last left or launched (plan 309).
            editor.RestoreAutosave();
        }
        _editor = editor;
        _hub!.View.Visible = false;
        _hub.SetInputEnabled(false);
        _camera!.InputEnabled = false;
        editor.Enter();
        EnterModScene(ExternalScene.Editor); // plan 1620
        _music?.Play(SoundRules.EditorMusicClip);
        _music?.PlayAmbience(SoundRules.AmbienceClip(facility == CraftFacility.Sph ? SoundRules.AmbienceContext.Sph : SoundRules.AmbienceContext.Vab));
        GD.Print($"[Periapsis.Godot] vessel editor opened: {facility}, {editor.Draft.Entries.Count} part(s) in the draft");
        return editor;
    }

    /// <summary>Drops the built editors (not while one is open), so the next entry builds a fresh one and restores its autosave: what a new session of the game does.</summary>
    public void ForgetEditors()
    {
        if (_editor is not null)
            return;
        foreach (var editor in _editors.Values)
        {
            RemoveChild(editor);
            editor.QueueFree();
        }
        _editors.Clear();
    }

    /// <summary>Gives the screen back to the hub; the editor keeps its draft.</summary>
    public void CloseEditor()
    {
        if (_editor is null)
            return;
        _editor.Leave();
        _editor = null;
        EnterModScene(ExternalScene.SpaceCentre); // plan 1620
        _camera!.InputEnabled = true;
        _camera.MakeCurrent();
        _hub!.View.Visible = true;
        _hub.SetInputEnabled(_craftPicker is null && _settingsWindow is null);
        _music?.Play(SoundRules.HubMusicClip);
        _music?.PlayAmbience(HubAmbienceClip());
        GD.Print("[Periapsis.Godot] vessel editor closed: back at the hub");
    }

    /// <summary>The editor's Launch: the editor steps aside and the launch file is spawned at the building's site as a pick in the craft picker is.</summary>
    private void LaunchFromEditor(VesselEditor editor, string path)
    {
        var facility = editor.Facility == EditorFacility.SPH ? CraftFacility.Sph : CraftFacility.Vab;
        // The crew chosen in the editor goes with the launch (it is not in the craft file).
        var manifest = editor.CrewManifest;
        // Plan 393: the name the craft has in the editor and the file it was saved to go into the revert record, so a revert to the building reopens it under them.
        var savedAs = (editor.TypedShipName, editor.SavedPath);
        var launchSite = editor.LaunchSite;
        // Plan 1716: the parts left loose in the building go with the launch (the flight keeps them in its revert record).
        var loose = editor.LooseCraftTexts();
        // Plan 420: the editor steps aside and the craft is built behind the loading screen.
        void Launch()
        {
            CloseEditor();
            LaunchFromHub(new CraftListEntry(Path.GetFileNameWithoutExtension(path), path, CraftSource.Game, facility, DateTime.UtcNow), launchSite, manifest, null, savedAs, loose);
        }
        var shipName = string.IsNullOrWhiteSpace(editor.TypedShipName) ? Path.GetFileNameWithoutExtension(path) : editor.TypedShipName;
        // Plan 2127: a vessel on that pad or runway is asked about while the editor is still open: Recover and the launch goes on, or abort and the draft stays in the editor.
        void Go() => BeginTransition(Txt.Get("#PERI_hub_launching_x", shipName), Txt.Get("#PERI_hub_building_the_craft"), Launch, LaunchSettled);
        if (AskIfSiteBlocked(launchSite, Go))
            return;
        Go();
    }

    /// <summary>Plan 2100 (harness): closes the craft picker as its Cancel does.</summary>
    public void CloseCraftPickerForHarness() => CloseCraftPicker();

    private void CloseCraftPicker()
    {
        if (_craftPicker is null)
            return;
        _modalLayer!.RemoveChild(_craftPicker);
        _craftPicker.QueueFree();
        _craftPicker = null;
        _hub?.SetInputEnabled(_settingsWindow is null);
    }

    private LaunchCheckWindow? _launchCheck;

    /// <summary>Plan 2100: the launch check window that is open, or null.</summary>
    public LaunchCheckWindow? LaunchCheck => _launchCheck;

    /// <summary>
    /// Plan 2100: runs every launch check of a craft (facility limits, locked parts, funds) and, when any fails, posts the reason to the message log and opens the window listing each failed check with the
    /// craft's value and the limit. True when the launch must not go on. A revert only checks the parts, as before.
    /// </summary>
    private bool ShowLaunchChecks(CraftListEntry entry, SpawnSite site, bool revert)
    {
        if (_session is null || _boot?.PartCatalogue is not { } catalogue)
            return false;
        var failures = _session.CheckLaunchForCraftFile(entry.Path, catalogue, entry.Facility, site, revert);
        if (failures.Count == 0)
            return false;
        var summary = LaunchChecks.Summary(failures);
        GD.Print($"[Periapsis.Godot] launch refused before loading: {entry.Name}: {summary}");
        _session.PostMessage(Periapsis.Sim.Messages.MessageCategory.Vessel, Periapsis.Sim.Messages.MessageSeverity.Warning, Txt.Get("#PERI_hub_launch_refused_x", entry.Name), summary);
        if (_modalLayer is null)
        {
            _hub?.View.ShowNotice(summary);
            return true;
        }
        CloseLaunchCheck();
        _launchCheck = new LaunchCheckWindow(entry.Name, failures);
        _launchCheck.Closed += CloseLaunchCheck;
        _modalLayer.AddChild(_launchCheck);
        _launchCheck.Place();
        _hub?.SetInputEnabled(false);
        return true;
    }

    private void CloseLaunchCheck()
    {
        if (_launchCheck is not { } window)
            return;
        _launchCheck = null;
        if (window.GetParent() is { } parent)
            parent.RemoveChild(window);
        window.QueueFree();
        _hub?.SetInputEnabled(_craftPicker is null && _settingsWindow is null);
    }

    /// <summary>Spawns a picked craft at a site, unfreezes the session and gives the scene back to the flight.</summary>
    private bool LaunchFromHub(CraftListEntry entry, SpawnSite site, IReadOnlyDictionary<int, IReadOnlyList<string>>? crewManifest = null, RevertRecord? revertOf = null, (string? Name, string? Path)? savedAs = null,
        IReadOnlyList<string>? looseCraft = null)
    {
        PerfLog.Event("launch from hub: " + entry.Name + " at " + site);
        using var launchScope = PerfLog.Begin("hub-launch");
        CloseCraftPicker();
        // Plan 2100: the safety net. The picker checks before anything loads (ShowLaunchChecks); a launch that comes here by another way (the editor, the harness, a craft that changed) is refused
        // with the same window and a message in the log, never silently. Locked parts (plan 407), the facility limits (plan 417) and the funds (plan 415) are all in the one check.
        if (ShowLaunchChecks(entry, site, revertOf is not null))
            return false;
        (Periapsis.Sim.Math.Vec3 Surface, Periapsis.Sim.Math.Vec3? Nose)? place = site.IsSurfaceObjectSite() ? ResolveSurfaceSite(site) : null;
        var result = _session!.TrySpawnCraftAtSite(entry.Path, _boot!.PartCatalogue, _boot.ResourceDensities, site, place);
        if (!result.Spawned && result.Obstructed is { Count: > 0 } standing)
        {
            // Plan 796: a vessel stands on the site; nothing was changed. The player recovers it (and the launch goes on) or aborts.
            AskClearLaunchSite(entry, site, place, standing, crewManifest, revertOf, savedAs, looseCraft);
            return false;
        }
        if (!result.Spawned)
        {
            _hub!.View.ShowNotice(Txt.Get("#PERI_hub_could_not_launch_x", entry.Name));
            GD.PushWarning($"[Periapsis.Godot] hub launch failed for {entry.Path}");
            return false;
        }
        if (result.RunwayFellBack)
            GD.PushWarning("[Periapsis.Godot] hub launch: the runway could not be resolved; launched from the pad");
        LastLaunchedCraft = entry.Path;
        // Plan 415: the charge (after the spawn, so a craft that fails to spawn costs nothing).
        if (revertOf is null)
            _session.ChargeLaunch(entry.Path);
        // The craft's seats are filled from the active game's roster, by the editor's manifest when one was chosen (the shared rule, plan 260).
        var slug = ActiveGameSlug;
        string? saveText = null;
        try
        {
            saveText = slug is null ? null : GameFolderOrOpen().ReadSavePointSfs(slug, GameFolder.PersistentName);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Periapsis.Godot] launch crew: could not read the game's roster, using the default: {ex.Message}");
        }
        if (_session.UseGameRosterForLaunch(crewManifest, slug, saveText) is { } rosterWarning)
            GD.PushWarning(rosterWarning);
        RecordLaunchForRevert(entry, site, crewManifest, revertOf, savedAs, looseCraft);
        _siteName = result.Site.IsRunway() ? "runway" : result.Site == SpawnSite.Pad ? "pad" : result.Site.ToString();
        // A new craft in the same session: its part nodes, the ground calibration and the input memory start over.
        _vessel!.Invalidate();
        // Plan 277: the last flight's smoke hangs over the pad in the body's frame, and its RCS puffs belong to a vessel that is gone.
        _smoke?.Clear();
        _rcsPuffs?.Clear();
        _ground?.Reset();
        _input?.Reset();
        _siteWaitSeconds = 0.0;
        _session.Frozen = false;
        if (_hubActive)
            LeaveHub();
        // Plan 367: the people aboard now get their portraits built ahead, a few ms a frame (the figures were done in the hub); a Crew press before they are shows empty slots.
        _crewWarmup?.RequestTiles();
        _camera!.Distance = 30.0;
        _camera.PitchDegrees = 14.0;
        // Plan 279: behind the nose, not wherever the hub's orbit left the yaw (the runway's camera started in front of the craft).
        _flightBearingPending = true;
        GD.Print($"[Periapsis.Godot] hub launch: {entry.Name} ({(entry.Source == CraftSource.Game ? "game" : "install")}) at the {_siteName}, {_session.VesselCount} vessel(s)");
        return true;
    }

    private ConfirmDialog? _launchSiteConfirm;

    /// <summary>Plan 796: the "launch site not clear" question that is open, or null.</summary>
    public ConfirmDialog? LaunchSiteConfirm => _launchSiteConfirm;

    private void AskClearLaunchSite(
        CraftListEntry entry, SpawnSite site, (Periapsis.Sim.Math.Vec3 Surface, Periapsis.Sim.Math.Vec3? Nose)? place, IReadOnlyList<LaunchObstruction> standing,
        IReadOnlyDictionary<int, IReadOnlyList<string>>? crewManifest, RevertRecord? revertOf, (string? Name, string? Path)? savedAs, IReadOnlyList<string>? looseCraft)
        => ConfirmClearSite(site, place, standing, () => LaunchFromHub(entry, site, crewManifest, revertOf, savedAs, looseCraft));

    /// <summary>
    /// Plan 2127: asks before a launch is started when a vessel stands on the site it goes to (the editor's Launch, the craft picker): the player recovers it and the launch goes on, or aborts and
    /// stays where they were (the editor with its draft, the picker). True when the question was opened, so the caller does not go on; false when the site is clear.
    /// </summary>
    private bool AskIfSiteBlocked(SpawnSite site, Action proceed)
    {
        if (_session is null)
            return false;
        (Periapsis.Sim.Math.Vec3 Surface, Periapsis.Sim.Math.Vec3? Nose)? place = site.IsSurfaceObjectSite() ? ResolveSurfaceSite(site) : null;
        if (_session.LaunchObstructionsAtSite(site, place) is not { Count: > 0 } standing)
            return false;
        return ConfirmClearSite(site, place, standing, proceed);
    }

    /// <summary>The question "the site is not clear" (plan 796): Recover and go on with <paramref name="proceed"/>, or abort (nothing changes). True when it was opened.</summary>
    private bool ConfirmClearSite(SpawnSite site, (Periapsis.Sim.Math.Vec3 Surface, Periapsis.Sim.Math.Vec3? Nose)? place, IReadOnlyList<LaunchObstruction> standing, Action proceed)
    {
        if (_launchSiteConfirm is not null || _modalLayer is null)
            return false;
        var siteName = LaunchObstructionTexts.SiteName(site);
        _launchSiteConfirm = new ConfirmDialog(
            LaunchObstructionTexts.Title(siteName), LaunchObstructionTexts.Message(siteName, standing), LaunchObstructionTexts.ConfirmText(siteName, standing),
            LaunchObstructionTexts.CancelText());
        _launchSiteConfirm.Confirmed += () =>
        {
            CloseLaunchSiteConfirm();
            if (_session!.ClearLaunchSite(site, place) is { } refusal)
            {
                GD.PushWarning("[Periapsis.Godot] launch site not cleared: " + refusal);
                _hub?.View.ShowNotice(refusal);
                return;
            }
            _hub?.Markers.Invalidate();
            proceed();
        };
        _launchSiteConfirm.Cancelled += CloseLaunchSiteConfirm;
        _modalLayer.AddChild(_launchSiteConfirm);
        _hub?.SetInputEnabled(false);
        return true;
    }

    private void CloseLaunchSiteConfirm()
    {
        if (_launchSiteConfirm is null)
            return;
        _modalLayer!.RemoveChild(_launchSiteConfirm);
        _launchSiteConfirm.QueueFree();
        _launchSiteConfirm = null;
        _hub?.SetInputEnabled(_craftPicker is null && _settingsWindow is null && _editor is null);
    }

    private ConfirmDialog? _siteVesselConfirm;

    /// <summary>Plan 2127: the "vessel on the pad or runway" question a marker opens (Recover, Fly or leave it), or null.</summary>
    public ConfirmDialog? SiteVesselConfirm => _siteVesselConfirm;

    /// <summary>The marker over a site was pressed: asks whether to recover the vessel standing there or fly it.</summary>
    private void AskAboutSiteVessel(SpawnSite site)
    {
        if (_siteVesselConfirm is not null || _modalLayer is null || _session is null || !_hubActive || _craftPicker is not null || _settingsWindow is not null)
            return;
        if (_session.VesselsOnSite(site) is not { Count: > 0 } on)
            return;
        // Several can stand there (a craft, a person, debris): a recoverable one is asked about first, so debris never hides a person or craft behind a Remove.
        var vessel = on.FirstOrDefault(v => v.RecoverRefusal is null) ?? on[0];
        var siteName = HubFacilityRules.DisplayName(site.IsRunway() ? "Runway" : "LaunchPad");
        // A vessel that cannot be recovered (debris) is offered Remove instead of Recover: it clears the site and pays nothing back.
        var recoverable = vessel.RecoverRefusal is null;
        var text = vessel.RecoverRefusal is { Length: > 0 } why
            ? char.ToUpperInvariant(why[0]) + why[1..] + ". " + Txt.Get("#PERI_hub_site_vessel_remove_hint", siteName)
            : TrackingStationModel.RecoverText(vessel.CrewCount, _session.RecoveryPreview(vessel.Index)) + (vessel.FlyRefusal is null ? " " + Txt.Get("#PERI_hub_site_vessel_fly_hint") : "");
        _siteVesselConfirm = new ConfirmDialog(
            Txt.Get("#PERI_hub_site_vessel_title", vessel.Name, siteName), text, recoverable ? Txt.Get("#PERI_ts_recover") : Txt.Get("#PERI_hub_site_vessel_remove"),
            Txt.Get("#PERI_hub_site_vessel_leave"), vessel.FlyRefusal is null ? Txt.Get("#PERI_ts_fly") : null);
        if (recoverable)
            _siteVesselConfirm.Confirmed += () => RecoverSiteVessel(vessel.Index);
        else
            _siteVesselConfirm.Confirmed += () => RemoveSiteVessel(vessel.Index);
        _siteVesselConfirm.Alternated += () => FlySiteVessel(vessel.Index);
        _siteVesselConfirm.Cancelled += CloseSiteVesselConfirm;
        _modalLayer.AddChild(_siteVesselConfirm);
        _hub!.SetInputEnabled(false);
    }

    private void CloseSiteVesselConfirm()
    {
        if (_siteVesselConfirm is null)
            return;
        _modalLayer!.RemoveChild(_siteVesselConfirm);
        _siteVesselConfirm.QueueFree();
        _siteVesselConfirm = null;
        _hub?.SetInputEnabled(_craftPicker is null && _settingsWindow is null);
    }

    /// <summary>Plan 2127: Recover from the marker: the shared recovery (funds and science in a career game, the crew back to available), the summary window, then a save.</summary>
    private void RecoverSiteVessel(int index)
    {
        CloseSiteVesselConfirm();
        if (_session is null)
            return;
        if (_session.RemoveVessel(index, VesselRemoval.Recover) is { } refusal)
        {
            GD.Print("[Periapsis.Godot] recover refused: " + refusal);
            _hub?.View.ShowNotice(refusal);
            return;
        }
        GD.Print("[Periapsis.Godot] recovered from the site: " + _session.LastRemoval?.Name);
        // The recovered vessel's parts leave the scene; the vessel that took its place (or none) is drawn when the flight is entered.
        if (_session.VesselCount == 0)
            _vessel?.Clear();
        else
            _vessel?.Invalidate();
        _hub?.Markers.Invalidate();
        SaveBeforeLeaving(true, "recovery at the space centre");
        ShowRecoverySummary();
    }

    /// <summary>Remove from the marker, for a vessel that cannot be recovered (debris): it is taken away with nothing paid back, then a save.</summary>
    private void RemoveSiteVessel(int index)
    {
        CloseSiteVesselConfirm();
        if (_session is null)
            return;
        if (_session.RemoveVessel(index, VesselRemoval.Terminate) is { } refusal)
        {
            GD.Print("[Periapsis.Godot] remove refused: " + refusal);
            _hub?.View.ShowNotice(refusal);
            return;
        }
        GD.Print("[Periapsis.Godot] removed from the site: " + _session.LastRemoval?.Name);
        if (_session.VesselCount == 0)
            _vessel?.Clear();
        else
            _vessel?.Invalidate();
        _hub?.Markers.Invalidate();
        SaveBeforeLeaving(true, "removal at the space centre");
    }

    /// <summary>Plan 2127: Fly from the marker: control goes to the vessel and the flight goes on with it, as the tracking station's Fly does.</summary>
    private void FlySiteVessel(int index)
    {
        CloseSiteVesselConfirm();
        if (_session is null || !_hubActive)
            return;
        if (index != DemoFreePlaySession.PrimaryVesselIndex && _session.SwitchControlTo(index) is { } failed)
        {
            _hub?.View.ShowNotice(Txt.Get("#PERI_tsc_cannot_take_control", failed));
            return;
        }
        EnterFlightOfPrimary();
    }

    /// <summary>Plan 402: the hub's mode line as drawn (the harness reads it); empty with no hub.</summary>
    public string HubModeText => _hub?.View.ModeText ?? "";

    /// <summary>Plan 402: the game's mode and difficulty as one line ("Sandbox", "Career, Normal difficulty").</summary>
    private string ModeLine() => ModeSummary.Line(_session!.GameMode, _session.Difficulty);

    private string GameDisplayName()
    {
        var slug = ActiveGameSlug;
        if (slug is null)
            return "";
        return GameFolderOrOpen().TryGetGame(slug)?.Info.Name ?? slug;
    }

    private GameFolder GameFolderOrOpen() => _gameFolder ??= new GameFolder(_savesRoot);

    // ---- settings ---------------------------------------------------------------------------------------------------------------

    /// <summary>Opens the settings window over the flight or the hub.</summary>
    public void OpenSettings()
    {
        if (_settingsWindow is not null || _modalLayer is null)
            return;
        _settingsWindow = new SettingsWindow(SettingsOrOpen(), _installRoot, ChangeInstall, CachePath ?? new GodotCachePath(null), () =>
        {
            // Plan 332: the General page's button; the debug window is no modal, so the settings window gives way to it.
            CloseSettings();
            OpenDebug();
        });
        _settingsWindow.CloseRequested += CloseSettings;
        _modalLayer.AddChild(_settingsWindow);
        UiKit.HideOpenerWhileOpen(_pauseMenu, _settingsWindow);
        _hub?.SetInputEnabled(false);
    }

    private FlagPicker? _flagPicker;

    /// <summary>The agency flag picker while it is open (plan 350), or null.</summary>
    public FlagPicker? OpenFlagPickerWindow => _flagPicker;

    /// <summary>Opens the agency flag picker over the hub (what the hub's flag button does).</summary>
    public void OpenFlagPicker()
    {
        if (_flagPicker is not null || _modalLayer is null)
            return;
        FlagLibrary.EnsureUserFolder();
        FlagLibrary.Rescan();
        _flagPicker = new FlagPicker(Txt.Get("#PERI_menu_agency_flag"), _session!.AgencyFlag);
        _flagPicker.Chosen += ChangeAgencyFlag;
        _flagPicker.Cancelled += CloseFlagPicker;
        _modalLayer.AddChild(_flagPicker);
        _hub?.SetInputEnabled(false);
    }

    private void CloseFlagPicker()
    {
        if (_flagPicker is null)
            return;
        _modalLayer!.RemoveChild(_flagPicker);
        _flagPicker.QueueFree();
        _flagPicker = null;
        _hub?.SetInputEnabled(_settingsWindow is null && _craftPicker is null);
    }

    /// <summary>
    /// Changes the agency flag (plan 350): the session, the game's own file and the save follow, and the pole and the hub's button show it. A craft keeps the flag it was built with
    /// (<c>missionFlag</c>); only a craft or a planted flag that names none follows the agency flag.
    /// </summary>
    public void ChangeAgencyFlag(string url)
    {
        CloseFlagPicker();
        var chosen = FlagLibrary.UrlOrDefault(url);
        _session!.AgencyFlag = chosen;
        if (ActiveGameSlug is { } slug)
            GameFolderOrOpen().WriteFlag(slug, chosen);
        _quick?.Autosave("agency flag");
        _hub?.View.SetFlag(chosen);
        GD.Print($"[Periapsis.Godot] agency flag is now {chosen}");
    }

    /// <summary>Closes the settings window.</summary>
    public void CloseSettings()
    {
        if (_settingsWindow is null)
            return;
        _modalLayer!.RemoveChild(_settingsWindow);
        _settingsWindow.QueueFree();
        _settingsWindow = null;
        _hub?.SetInputEnabled(_craftPicker is null);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // Plan 332: Alt+F12 opens and closes the debug window.
        if (HandleDebugKey(@event))
            return;
        // Plan 308: a double click in the flight view focuses what is under it (the press is left unhandled, so the orbit drag still starts).
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press)
            OnFlightLeftPress(press.Position);
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } || _settingsWindow is not null || _craftPicker is not null || _editor is not null)
            return;
        // Plan 2119 (slice 2): while a mod's placement pointer is up (KIS) Escape cancels it, which the mod reads from the forwarded keys; it does not also open the menu.
        if (!_hubActive && _pauseMenu is null && _input?.Claim is { PointerRunning: true })
            return;
        // Escape in the hub opens the settings; in flight it opens the pause menu, and again closes it (plan 279). The map and the manoeuvre panel take it first for
        // their own use, and a window that is open takes it itself.
        if (_pauseMenu is null)
            OpenPauseMenu();
        else
            ClosePauseMenu();
        GetViewport().SetInputAsHandled();
    }

    // ---- the pause menu (plan 279) ----------------------------------------------------------------------------------------------

    private PauseMenu? _pauseMenu;

    /// <summary>True while the pause menu is shown: the session is not stepped, the effects stand still.</summary>
    public bool Paused => _pauseMenu is not null;

    /// <summary>The pause menu, or null while the flight runs.</summary>
    public PauseMenu? OpenPauseMenuWindow => _pauseMenu;

    /// <summary>Opens the pause menu over the flight. The session stops stepping until <see cref="ClosePauseMenu"/>.</summary>
    public void OpenPauseMenu()
    {
        if (_pauseMenu is not null || _modalLayer is null)
            return;
        // Plan 641: the scene as it was before the menu opened (the last frame drawn), kept for "Report bug".
        _pauseShot = GetViewport().GetTexture().GetImage();
        // Plan 332: the hub has the same menu (Esc there used to open only the settings, with no way to quit): no reverts and no Space Centre entry, a Save entry, and the debug window.
        _pauseMenu = new PauseMenu(new PauseMenuActions(
            ClosePauseMenu, OpenSettings, PauseToHub, QuitGame, MainMenuRequested is null ? null : GoToMainMenu, _hubActive ? null : _session!.Revert, RevertToLaunchFromPause, RevertToEditorFromPause,
            () => SaveBeforeLeaving(true, "save"), OpenDebugFromPause, _hubActive,
            _hubActive ? null : () => _session!.ActiveRecoverRefusal(), _hubActive ? null : AskRecoverFromPause, _session!.Difficulty, ModeLine(), OpenSaveAs, ReportBugFromPause,
            // Plan 850: Load lists the active game's save points; a game-less run (command line) has none.
            ActiveGameSlug is null || EnterRequested is null ? null : LoadFromPause, ActiveGameSlug is null ? null : GameFolderOrOpen(), ActiveGameSlug, () => _quick?.HasUnsavedProgress ?? false,
            _hubActive ? null : () => _session!.ActiveRevertRefusal(), SaveValidityNow()));
        _hub?.SetInputEnabled(false);
        _modalLayer.AddChild(_pauseMenu);
        GD.Print($"[Periapsis.Godot] paused at UT {_session!.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// Plan 850: the pause menu's Load: asks the boot flow to enter the save point <paramref name="point"/> of the active game, in the scene it was saved in. The career state is put back as
    /// that point had it (<see cref="BootRequest.RewindCareer"/>), the autosaves included.
    /// </summary>
    /// <summary>Plan 2299: the save check of this flight's game, against the catalogue the flight holds (null while there is none).</summary>
    private SaveValidity SaveValidityNow()
    {
        if (_saveValidity is null)
        {
            _saveValidity = new SaveValidity();
            // A check that finishes in the background redraws the pause menu's Load page, if it is the page on screen.
            _saveValidity.Settled += () => Callable.From(() =>
            {
                if (_pauseMenu is not null && IsInstanceValid(_pauseMenu))
                    _pauseMenu.RefreshLoadPage();
            }).CallDeferred();
        }
        _saveValidity.Catalogue = _boot?.PartCatalogue;
        return _saveValidity;
    }

    private SaveValidity? _saveValidity;

    private void LoadFromPause(string point)
    {
        if (ActiveGameSlug is not { } slug)
            return;
        // Plan 2299: an invalid save is refused (its list entry cannot be pressed; this is the same refusal for any other caller).
        if (SaveValidityNow().MissingForNow(GameFolderOrOpen(), slug, point) is { Count: > 0 } missing)
        {
            GD.PushWarning($"[Periapsis.Godot] pause menu: {slug}/{point} not loaded, parts not installed: {string.Join(", ", missing)}");
            return;
        }
        GD.Print($"[Periapsis.Godot] pause menu: loading {slug}/{point}");
        ClosePauseMenu();
        EnterRequested?.Invoke(new BootRequest(_installRoot, _savesRoot, slug, point, null, point == GameFolder.QuicksaveName ? HudText.QuickloadedMessage : HudText.LoadedMessage, null, RewindCareer: true));
    }

    private Image? _pauseShot;

    /// <summary>Plan 641: what the last "Report bug" made (the harness reads it), or null.</summary>
    public BugReportResult? LastBugReport { get; private set; }

    /// <summary>Plan 641: the pause menu's Report bug: the screenshot from before the menu and the log tail go to a folder that opens, and the browser opens on the issue page. The menu stays up.</summary>
    public void ReportBugFromPause()
    {
        var scene = _hubActive ? "space centre" : "flight";
        var settings = Settings ?? SettingsOrOpen();
        LastBugReport = BugReporter.Report(_pauseShot, _savesRoot, settings.BugReportRepository, BugReporter.Describe(scene, settings.Graphics), Path.Combine(_installRoot, "GameData"));
    }

    /// <summary>Closes the pause menu and lets the flight go on.</summary>
    public void ClosePauseMenu()
    {
        if (_pauseMenu is null)
            return;
        _modalLayer!.RemoveChild(_pauseMenu);
        _pauseMenu.QueueFree();
        _pauseMenu = null;
        _pauseShot = null;
        if (_hubActive)
            _hub?.SetInputEnabled(_craftPicker is null && _settingsWindow is null);
        GD.Print($"[Periapsis.Godot] resumed at UT {_session!.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)}");
    }

    /// <summary>Plan 349: the debug window opened from the pause menu closes the menu (and so unpauses): only the debug window stays. Settings from the menu is unchanged.</summary>
    private void OpenDebugFromPause()
    {
        ClosePauseMenu();
        OpenDebug();
    }

    // ---- Save as (plan 532) -----------------------------------------------------------------------------------------------------

    private SaveAsDialog? _saveAsDialog;
    private ConfirmDialog? _saveAsOverwrite;

    /// <summary>The pause menu's "Save as" name box (plan 532), or null.</summary>
    public SaveAsDialog? SaveAsWindow => _saveAsDialog;

    /// <summary>The overwrite question of a named save (plan 532), or null.</summary>
    public ConfirmDialog? SaveAsOverwriteConfirm => _saveAsOverwrite;

    /// <summary>Opens the "Save as" name box over the pause menu.</summary>
    public void OpenSaveAs()
    {
        if (_saveAsDialog is not null || _modalLayer is null || _quick is null)
            return;
        _saveAsDialog = new SaveAsDialog();
        _saveAsDialog.Submitted += SubmitSaveAs;
        _saveAsDialog.Cancelled += CloseSaveAs;
        _modalLayer.AddChild(_saveAsDialog);
        UiKit.HideOpenerWhileOpen(_pauseMenu, _saveAsDialog);
    }

    private void CloseSaveAs()
    {
        CloseSaveAsOverwrite();
        if (_saveAsDialog is null)
            return;
        _modalLayer!.RemoveChild(_saveAsDialog);
        _saveAsDialog.QueueFree();
        _saveAsDialog = null;
    }

    private void CloseSaveAsOverwrite()
    {
        if (_saveAsOverwrite is null)
            return;
        _modalLayer!.RemoveChild(_saveAsOverwrite);
        _saveAsOverwrite.QueueFree();
        _saveAsOverwrite = null;
    }

    /// <summary>A name was typed: a name already saved asks before it is written over; anything else is written at once.</summary>
    private void SubmitSaveAs(string typed)
    {
        if (_quick is null || _saveAsOverwrite is not null)
            return;
        if (!_quick.NamedSaveExists(typed))
        {
            WriteSaveAs(typed);
            return;
        }
        _saveAsOverwrite = new ConfirmDialog(Txt.Get("#PERI_hub_overwrite_save"), Txt.Get("#PERI_hub_save_exists_x", SavePointNames.Sanitize(typed)), Txt.Get("#PERI_menu_overwrite"));
        _saveAsOverwrite.Confirmed += () =>
        {
            CloseSaveAsOverwrite();
            WriteSaveAs(typed);
        };
        _saveAsOverwrite.Cancelled += CloseSaveAsOverwrite;
        _modalLayer!.AddChild(_saveAsOverwrite);
    }

    private void WriteSaveAs(string typed)
    {
        var result = _quick!.NamedSave(typed);
        if (result.Saved)
            CloseSaveAs();
        else
            _saveAsDialog?.ShowError(result.Message ?? Txt.Get("#PERI_hub_nothing_was_saved_the_flight_belongs"));
    }

    private ConfirmDialog? _recoverConfirm;

    /// <summary>The recover confirm of the pause menu (plan 363), or null.</summary>
    public ConfirmDialog? RecoverConfirm => _recoverConfirm;

    /// <summary>Plan 363: the pause menu's Recover vessel: a confirm first; nothing is removed before it is answered.</summary>
    public void AskRecoverFromPause()
    {
        if (_recoverConfirm is not null || _session is null || _modalLayer is null || _session.ActiveRecoverRefusal() is not null)
            return;
        var name = "the vessel";
        foreach (var row in _session.VesselList())
        {
            if (row.Index == DemoFreePlaySession.PrimaryVesselIndex)
                name = row.Name;
        }
        var crew = _session.TrackingInfoFor(DemoFreePlaySession.PrimaryVesselIndex)?.Crew.Count ?? 0;
        _recoverConfirm = new ConfirmDialog(TrackingStationModel.RecoverTitle(name), TrackingStationModel.RecoverText(crew, _session.RecoveryPreview(DemoFreePlaySession.PrimaryVesselIndex)), Txt.Get("#PERI_ts_recover"));
        _recoverConfirm.Confirmed += RecoverFromPause;
        _recoverConfirm.Cancelled += CloseRecoverConfirm;
        _modalLayer.AddChild(_recoverConfirm);
        UiKit.HideOpenerWhileOpen(_pauseMenu, _recoverConfirm);
    }

    private void CloseRecoverConfirm()
    {
        if (_recoverConfirm is null)
            return;
        _modalLayer!.RemoveChild(_recoverConfirm);
        _recoverConfirm.QueueFree();
        _recoverConfirm = null;
    }

    private void RecoverFromPause()
    {
        CloseRecoverConfirm();
        if (_session is null)
            return;
        if (_session.RemoveVessel(DemoFreePlaySession.PrimaryVesselIndex, VesselRemoval.Recover) is { } refusal)
        {
            GD.Print("[Periapsis.Godot] recover refused: " + refusal);
            return;
        }
        GD.Print("[Periapsis.Godot] recovered: " + _session.LastRemoval?.Name);
        ClosePauseMenu();
        ReturnToHub();
        ShowRecoverySummary();
    }

    private RecoverySummaryWindow? _recoverySummary;

    /// <summary>Plan 415: the recovery summary window that is open, or null.</summary>
    public RecoverySummaryWindow? RecoverySummaryView => _recoverySummary;

    /// <summary>Plan 415: opens the summary of the session's last recovery (a modal window with Continue); nothing when there is none.</summary>
    public void ShowRecoverySummary()
    {
        if (_modalLayer is null || _session?.LastRecovery is not { } summary)
            return;
        CloseRecoverySummary();
        _recoverySummary = new RecoverySummaryWindow(summary);
        _recoverySummary.Closed += CloseRecoverySummary;
        _modalLayer.AddChild(_recoverySummary);
        GD.Print("[Periapsis.Godot] recovery summary: " + string.Join(" | ", summary.Lines()));
    }

    /// <summary>Plan 415: closes the recovery summary.</summary>
    public void CloseRecoverySummary()
    {
        if (_recoverySummary is null)
            return;
        _modalLayer!.RemoveChild(_recoverySummary);
        _recoverySummary.QueueFree();
        _recoverySummary = null;
    }

    private void PauseToHub()
    {
        ClosePauseMenu();
        ReturnToHub();
    }

    /// <summary>Raised instead of ending the process when set (the harness counts quits; a player's run leaves it null).</summary>
    public Action? QuitAction { get; set; }

    /// <summary>
    /// The pause menu's Quit (plan 324: after its save prompt): writes the game's save when <paramref name="save"/> and the flight belongs to a game, and ends the process. Without
    /// saving, nothing is written at all.
    /// </summary>
    private void QuitGame(bool save)
    {
        SaveBeforeLeaving(save, "quit");
        GD.Print($"[Periapsis.Godot] quit ({(save ? "saved" : "not saved")})");
        if (QuitAction is { } action)
            action();
        else
            GetTree().Quit(0);
    }

    /// <summary>The pause menu's Main menu (plan 324: after its save prompt): saves when asked, then the boot flow shows the start menu and this flight is gone.</summary>
    private void GoToMainMenu(bool save)
    {
        SaveBeforeLeaving(save, "main menu");
        GD.Print($"[Periapsis.Godot] main menu ({(save ? "saved" : "not saved")})");
        ClosePauseMenu();
        MainMenuRequested?.Invoke();
    }

    private void SaveBeforeLeaving(bool save, string reason)
    {
        if (!save)
            return;
        if (_quick is null || !_quick.Autosave(reason))
            GD.Print($"[Periapsis.Godot] {reason}: nothing saved (the flight belongs to no game)");
    }

    // ---- the hub's frame --------------------------------------------------------------------------------------------------------

    /// <summary>One frame of the hub: the session stays frozen, the frame is captured about the pad, the scene is posed and the overlay is counted.</summary>
    /// <summary>
    /// Plan 617: the hub's ambience bed, the day track while the sun is above the pad's horizon and the night track below it (the sun's direction as the sky is lit, the pad's up from the camera).
    /// </summary>
    private string? HubAmbienceClip()
    {
        var elevation = double.NaN;
        if (_sun is not null && _camera is not null)
            elevation = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(_sun.DirectionToSun.Dot(_camera.Up.Normalized()), -1f, 1f)));
        HubSunElevationDegrees = elevation;
        return SoundRules.AmbienceClip(SoundRules.AmbienceContext.Hub, SoundRules.IsNightAtHub(elevation));
    }

    /// <summary>The sun elevation the hub's ambience last used, degrees (NaN before it was read; harness).</summary>
    public double HubSunElevationDegrees { get; private set; } = double.NaN;

    private void RunHubFrame(double delta)
    {
        if (_editor is null)
            _music?.PlayAmbience(HubAmbienceClip());
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        _elapsed += delta;
        _session!.Frozen = true;
        PollHubWarpKeys(_editor is null && _settingsWindow is null && _craftPicker is null && _pauseMenu is null);
        StepHubClock(delta);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.clock", ref lap);
        var frame = _session.CaptureFrame(HubOrigin());
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.capture-frame", ref lap);
        PoseHub(frame, delta);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.pose", ref lap);
        _hub!.Tick(delta);
        _hub.View.Notice.ShowToasts(_session.TakeCareerToasts(), HubView.HubNoticeSeconds);
        PumpContractDialogs();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.view-tick", ref lap);
        CheckShotAndRun();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.check", ref lap);
        // Plan 505: with PERIAPSIS_FRAME_PROF=1 the hub's per-scope ms a frame are printed once, 300 frames after the warm-up.
        if (PerfLog.Profiling)
        {
            PerfLog.ProfileFrame();
            // Plan 1508: the window of steady frames starts when the terrain has settled and its bake is idle (the loading frames, whose rebuilds and spikes are not the hub's steady cost, are dropped),
            // then 20 more frames of warm-up; the totals and the hitches printed are those of the 250 frames after.
            if (!_hubProfStarted)
            {
                if (_siteNodes?.Done == true && TerrainSettled && TourTerrainBakeIdle())
                {
                    _hubProfStarted = true;
                    Periapsis.Sim.Diagnostics.FrameProfiler.RestartWindow(20);
                    GD.Print($"[hub-prof] steady window starts (terrain settled, bake idle) after {_hubProfSeen} frames");
                }
                ++_hubProfSeen;
            }
            else if (++_hubProfFrames == 20 + 250)
            {
                foreach (var (name, v) in PerfLog.ProfileReport())
                    GD.Print($"[hub-prof] {name}: {v[0]:0.000} ms/frame, {v[1]:0.0} calls, worst {v[2]:0.00}");
                foreach (var h in PerfLog.ProfileHitches())
                    GD.Print($"[hub-hitch] {h}");
                GD.Print($"[hub-prof] hitches {PerfLog.ProfileHitches().Count}");
            }
        }
    }

    private int _hubProfFrames;
    private int _hubProfSeen;
    private bool _hubProfStarted;

    // ---- the hub's clock (plan 327) -----------------------------------------------------------------------------------------------

    /// <summary>The wall-clock seconds a refused hub warp rate stays on the bar's label.</summary>
    private const double HubRefusedSeconds = 3.0;

    /// <summary>Simulated seconds that pass per wall-clock second while the sun button's warp runs.</summary>
    public const double HubSkipSecondsPerSecond = 20000.0;

    private double _hubWarp = 1.0;
    private double? _hubSkipTargetUt;
    private double? _hubRefusedRate;
    private double _hubRefusedAge;

    /// <summary>The hub's warp rate (1: the hub's time stands still, as it did before the hub had a clock).</summary>
    public double HubWarp => _hubWarp;

    /// <summary>The universal time the sun button's warp is heading for, or null when none runs.</summary>
    public double? HubSkipTargetUt => _hubSkipTargetUt;

    private readonly Periapsis.Sim.Presentation.WarpKeyEdges _hubWarpKeys = new();

    /// <summary>
    /// Plan 1575 (and 725 for the station): the warp keys of the flight, as bound in the key settings, work in the space centre and the station too, walking the same ladder
    /// through the bar's own request. <paramref name="active"/> is false while a window that takes the keyboard is open (editor, settings, craft picker, pause menu); a text field
    /// with focus (an alarm's name) is already refused by <c>IsHeld</c>.
    /// </summary>
    private void PollHubWarpKeys(bool active)
    {
        var bindings = SettingsOrOpen().Bindings();
        if (_hubWarpKeys.Step(bindings.IsHeld, _hubWarp, Input.IsPhysicalKeyPressed(Key.Alt), active) is double rate)
            RequestHubWarp(rate);
    }

    /// <summary>A click on the hub's warp bar: rates above 1x run the session on rails (what the craft kept in the session allows is the session's own rule, as in flight).</summary>
    private void RequestHubWarp(double rate)
    {
        _hubSkipTargetUt = null;
        _session!.DestroyDoomedUnloadedVessels(leavingFlight: true);
        var granted = _session.ClampWarpRate(rate);
        _hubWarp = granted;
        _hubRefusedRate = granted < rate - 1e-9 ? rate : null;
        _hubRefusedAge = 0;
    }

    /// <summary>The sun button: warps to the next local morning at the pad (06:00 local solar time), unless the craft kept in the session is in the air.</summary>
    private void WarpHubToMorning()
    {
        _session!.DestroyDoomedUnloadedVessels(leavingFlight: true);
        if (!_session.CanWarpOnRails())
        {
            _hub!.View.ShowNotice(Txt.Get("#PERI_hub_the_craft_in_the_air_cannot_be_warpe"));
            return;
        }
        _hubWarp = 1.0;
        _hubRefusedRate = null;
        _hubSkipTargetUt = _session.NextPadMorningUniversalTime();
    }

    /// <summary>Plan 2127 (harness): skips the hub's clock to the next local solar time of <paramref name="dayFraction"/> (0.5 is noon), as the sun button skips to the morning.</summary>
    public void WarpHubToSolarFraction(double dayFraction)
    {
        _hubWarp = 1.0;
        _hubRefusedRate = null;
        _hubSkipTargetUt = _session!.NextPadSolarUniversalTime(dayFraction);
    }

    /// <summary>Plan 1566: the alarm window's Warp to: skips the hub's clock to the alarm as the sun button skips to the morning (the step ends on the alarm, the alarm fires and the warp stops). Returns why not, or null.</summary>
    private string? WarpHubToAlarm(Periapsis.Mod.AlarmClock.Alarm alarm)
    {
        _session!.DestroyDoomedUnloadedVessels(leavingFlight: true);
        if (_session.AlarmWarpRefusal(alarm) is { } refusal)
            return refusal;
        _hubWarp = 1.0;
        _hubRefusedRate = null;
        _hubSkipTargetUt = alarm.Ut;
        return null;
    }

    /// <summary>Passes the hub's time: on rails, at the warp rate, or in big steps up to the morning the sun button asked for; the frozen flag is put back after the step.</summary>
    private void StepHubClock(double delta)
    {
        var session = _session!;
        double seconds = 0.0;
        // Plan 1391: the warp falls as an alarm nears (the space centre and the station keep their own rate, which the session does not clamp each frame).
        var closing = false;
        if (_hubWarp > 1.0)
        {
            var limited = Math.Max(1.0, session.ModLimitedRate(_hubWarp));
            // The warp ran down to 1x ahead of an alarm; the space centre's clock stands still at 1x, so the last seconds pass in one step that ends on the alarm.
            if (limited <= 1.0 + 1e-9 && session.ModNextStopUt() is double due)
            {
                seconds = Math.Max(due - session.UniversalTime, 0.0) + 1e-3;
                closing = true;
            }
            _hubWarp = limited;
        }
        double rate = Math.Max(_hubWarp, TimeWarp.PhysicsMaxRate + 1.0);
        if (closing)
        {
            // seconds set above
        }
        else if (_hubSkipTargetUt is double target)
        {
            var remaining = target - session.UniversalTime;
            if (remaining <= 0.01)
                _hubSkipTargetUt = null;
            else
                seconds = Math.Min(remaining, HubSkipSecondsPerSecond * delta);
        }
        else if (_hubWarp > 1.0)
        {
            seconds = delta * _hubWarp;
        }
        if (seconds > 0.0)
        {
            seconds = session.ModLimitedStep(seconds);
            session.Frozen = false;
            // Plan 2080: this clock step is taken outside the flight: the mods' flight scene is not entered by it.
            session.ClockStepOutsideFlight = true;
            try
            {
                session.Step(seconds, rate);
            }
            finally
            {
                session.ClockStepOutsideFlight = false;
                session.Frozen = true;
            }
            if (session.TakeWarpKillRequest())
            {
                _hubWarp = 1.0;
                _hubSkipTargetUt = null;
            }
            DispatchModRequests(); // Plan 1808: the mods' requests (a fired alarm), dispatched generically.
        }
        _hubRefusedAge += delta;
        if (_hubRefusedRate is not null && _hubRefusedAge >= UiTheme.WarpRefusedShownSeconds)
            _hubRefusedRate = null;
        _hub!.View.SetClock(session.PadSolarTimeText);
        _hub.View.SetDate(Periapsis.Sim.Presentation.TrackingStationModel.FormatUniversalTime(session.UniversalTime));
        _hub.View.WarpBar.Refresh(_hubSkipTargetUt is not null ? TimeWarp.Steps[^1] : _hubWarp, _hubRefusedRate);
    }

    /// <summary>
    /// The camera origin of the hub: the pad's point in the inertial frame at the session's UT (the home body's position plus the pad spun with the body), so the
    /// pad is the scene's origin and the body spins under it as time would carry it.
    /// </summary>
    private Vec3 HubOrigin()
    {
        var session = _session!;
        var bodies = session.World.BodyPositions;
        var body = bodies.TryGetValue(session.PadBodyId, out var p) ? p : Vec3.Zero;
        return body + session.CurrentPadInertialPosition;
    }

    /// <summary>The farthest from the pad the craft kept in the session is still drawn in the hub, metres (plan 345).</summary>
    public const double HubVesselRangeMetres = 50_000.0;

    private void PoseHub(RenderFrameSnapshot frame, double deltaSeconds)
    {
        if (_bodies is not null && _camera is not null)
        {
            _bodies.CameraForwardWorld = -_camera.GlobalBasis.Z;
            // Plan 1537: the terrain's on-screen detail rule (plan 1499) needs the field of view and the viewport height, as in flight.
            _bodies.CameraFovDegrees = _camera.Fov;
            _bodies.ViewportHeightPixels = GetViewport().GetVisibleRect().Size.Y;
        }
        var plap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        _bodies?.Update(frame, _camera?.GlobalPosition ?? Vector3.Zero);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.pose.bodies", ref plap);
        UpdateSite();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.pose.site", ref plap);
        UpdateSurfaceObjects(frame);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.pose.surface-objects", ref plap);
        var up = Vector3.Up;
        if (FindBody(frame, _boot!.BodyId) is { } home)
        {
            // The body's centre is below the origin (the pad): radial up is the way from the centre to the origin.
            var c = home.CameraLocalPosition;
            up = GodotFrames.Direction(new Float3(-c.X, -c.Y, -c.Z)).Normalized();
        }
        if (_vessel is not null)
        {
            // Plan 345: the craft kept in the session is drawn in the hub only when it is near the pad (a debug landing, an orbit or another body puts it millions of metres away).
            var near = false;
            if (frame.Vessels.Count > 0)
            {
                var p = frame.Vessels[0].CameraLocalPosition;
                near = (double)p.X * p.X + (double)p.Y * p.Y + (double)p.Z * p.Z < HubVesselRangeMetres * HubVesselRangeMetres;
            }
            _vessel.Root.Visible = near;
            if (near)
                _vessel.Update(frame.Vessels[0], deltaSeconds);
            else if (frame.Vessels.Count == 0 && _vessel.Root.GetChildCount() > 0)
                _vessel.Clear();
        }
        // Plan 450: no craft left in the game: the Crew window's portrait tiles (viewports with worlds of their own) are freed rather than kept for the hub.
        if (frame.Vessels.Count == 0)
            _hud?.Crew?.ReleaseTiles();
        // The sun: the star's direction from the pad (the flight takes it from the vessel's snapshot).
        Float3? sunDirection = null;
        foreach (var body in frame.Bodies)
        {
            if (body.Id != 1)
                continue;
            var s = body.CameraLocalPosition;
            var length = Math.Sqrt((double)s.X * s.X + (double)s.Y * s.Y + (double)s.Z * s.Z);
            if (length > 0)
            {
                sunDirection = new Float3((float)(s.X / length), (float)(s.Y / length), (float)(s.Z / length));
                _sun?.Update(sunDirection);
            }
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.pose.vessel-sun", ref plap);
        _camera!.SetUp(up);
        _camera.UpdateOrbit(_hub!.Frame(up));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.pose.camera", ref plap);
        UpdateHubSky(frame, sunDirection);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hub.pose.sky", ref plap);
    }

    /// <summary>
    /// Plan 293: the hub's sky. The hub has no vessel, so the rules that the flight takes from a vessel's snapshot are fed the pad instead: its position from the home body's
    /// centre (the body is below the origin) and the star's direction from the pad. The shells, the starfield and the sun light then follow the same rules as in flight.
    /// </summary>
    private void UpdateHubSky(RenderFrameSnapshot frame, Float3? sunDirection)
    {
        if (_atmosphere is null || _camera is null || _session is null || _sun is null || _bodies is null || _boot is null)
            return;
        var focus = _boot.BodyId;
        Vec3? padFromCentre = null;
        Vec3? towardsSunSim = null;
        if (FindBody(frame, focus) is { } home)
        {
            var c = home.CameraLocalPosition;
            padFromCentre = new Vec3(-c.X, -c.Y, -c.Z);
        }
        if (sunDirection is { } s)
            towardsSunSim = new Vec3(s.X, s.Y, s.Z);
        _atmosphere.Update(frame, _session.World, _bodies.NodeFor, _camera, _sun.DirectionToSun, focus, padFromCentre, towardsSunSim);
        _sun.Level = _atmosphere.SunLevel;
        _sun.Tint = AtmosphereRules.LightTint(_atmosphere.Sunlight);
        _bodies.SetStarTint(_atmosphere.Sunlight);
    }
}
