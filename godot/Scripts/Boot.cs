// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Data.Scene;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Career;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// Godot boot node. Parses the user command line (after <c>--</c>), builds the session through <see cref="FlightSessionBootstrap"/>,
/// steps it in <see cref="_Process"/> with the same order as the Unity host (input, step, capture the frame, then pose the
/// nodes), and prints UT once a second.
/// </summary>
/// <remarks>
/// Arguments: <c>-install &lt;path&gt;</c> (else the <see cref="ContentRootSettingsStore"/> file), <c>-craft &lt;path&gt;</c>,
/// <c>-site pad|runway|orbit</c> (default pad; orbit is a circular orbit, for the plan 265 deploy scenario), <c>-harness selftest</c>, <c>-shot &lt;png&gt;</c> with <c>-shot-after &lt;s&gt;</c>
/// (default 8) to save the viewport, and <c>-run &lt;s&gt;</c> to quit after that many seconds.
/// Harness (plan 258 block 6): <c>-harness pad-idle</c>, <c>-harness launch</c>, <c>-harness asymmetric</c> (plan 260) or
/// <c>-harness terrain</c> (plan 261) or <c>-harness site</c> (plan 262, with <c>-site pad|runway</c>) or <c>-harness contacts</c> (plan 263) or <c>-harness gimbal</c> or <c>-harness wheels</c> (plan 264; wheels with <c>-site runway</c>) or <c>-harness navball</c> (plan 266; with <c>-site orbit</c> or <c>-site pad</c>) with <c>-out &lt;dir&gt;</c> (default the
/// user data dir), and <c>-cam-heading &lt;deg&gt;</c> to pin the camera to a compass heading at the pad (0 = from north).
/// <para>Plan 272: <see cref="BootFlow"/> owns the boot. With a <see cref="Request"/> (from the start menu or a quickload) the install, saves root, craft or
/// save point come from it instead of the command line; <c>-saves &lt;dir&gt;</c> replaces the saves root, <c>-harness quicksave</c> runs <see cref="QuickSaveCheck"/>.
/// F5 and F9 quicksave and quickload through <see cref="QuickSave"/>.</para>
/// </remarks>
public partial class Boot : Node3D
{
    /// <summary>The Unity host's default craft (<c>DemoFreePlayHost.craftPath</c>), relative to the install root.</summary>
    private const string DefaultCraftPath = "saves/test/Ships/VAB/demo.craft";

    /// <summary>What to enter, set by <see cref="BootFlow"/> before the node is added; null reads the command line.</summary>
    public BootRequest? Request { get; set; }

    /// <summary>Raised to leave the flight for the start menu, with the reason (a save that could not be resumed). Null quits instead.</summary>
    public Action<string>? ReturnToMenu { get; set; }

    /// <summary>Raised to rebuild the flight from another request (the quickload). Null ignores it.</summary>
    public Action<BootRequest>? EnterRequested { get; set; }

    /// <summary>The session, null until it is built. The boot check reads it.</summary>
    public DemoFreePlaySession? Session => _session;

    /// <summary>Plan 1681: a harness pilot: called each frame after the keys, its controls (when not null) are the ones the step flies with.</summary>
    public System.Func<DemoFreePlaySession, Periapsis.Sim.Physics.FlightControls?>? ScriptedControls { get; set; }

    /// <summary>The flight's sound (plan 315), or null before the flight is built.</summary>
    public FlightSound? Sound => _sound;

    /// <summary>The hub's and the editor's music (plan 399), or null before the scene is built.</summary>
    public MusicPlayer? Music => _music;

    /// <summary>The session's state right after a resume, before any step; null for a launch.</summary>
    public QuickSaveExpectation? Restored { get; private set; }

    private QuickSave? _quick;

    /// <summary>The flight's quicksave, autosave and named-save writer (plan 850: the harness writes save points through it).</summary>
    public QuickSave? Quick => _quick;

    /// <summary>Plan 1657: why the load this scene came from could not finish (shown to the player), or null.</summary>
    public string? LoadError { get; private set; }
    private QuickSaveCheck? _quickCheck;
    private TickSmoothCheck? _tickSmooth;
    private PhysicsRateCheck? _rateCheck;
    private ShadeRayCheck? _shadeRayCheck; // plan 1703: the solar-shade scenario (the panels' rays drawn and measured)
    private string _installRoot = "";
    private string _savesRoot = "";
    private ModSet? _loadedModsForSaves;

    /// <summary>Plan 1704: the mod set this process loaded, as every save records it (the installed folders are read once).</summary>
    private ModSet LoadedModsForSaves() =>
        _loadedModsForSaves ??= ModSelection.LoadedOf(ModSet.InstalledFolders(Path.Combine(_installRoot, "GameData")));
    private FlightSessionBootstrapResult? _boot;
    private DemoFreePlaySession? _session;
    private FlightInput? _input;
    private BodyNodes? _bodies;
    private string _harnessViewLevels = "";
    private VesselNodes? _vessel;
    private ExternalWorldObjectNodes? _externalObjects; // plan 2119 (slice 5)

    /// <summary>Plan 2119 (slice 5): what a mod's placement pointer draws now (the harness reads it).</summary>
    public ExternalWorldObjectNodes? ExternalObjects => _externalObjects;

    /// <summary>Plan 2119 (slice 7): the install's figure of the person outside when the primary vessel is one (the harness reads its bones).</summary>
    public CrewFigureActor? PrimaryCrewFigure => _vessel?.PrimaryCrewFigure;

    /// <summary>Harness (plan 2136): the definition of a part by name, from the flight's part catalogue.</summary>
    public Periapsis.Data.Parts.PartDefinition? PartDefinitionNamed(string name) => _boot?.PartCatalogue is { } catalogue && catalogue.TryGet(name, out var definition) ? definition : null;
    private ModParticleNodes? _modParticles;
    private ModRenderNodes? _modRenders; // plan 1765
    private FlagNodes? _flags;
    private AsteroidNodes? _asteroids; // plan 688
    private CometNodes? _comets; // plan 799
    private EvaChuteNodes? _evaChute;
    private OtherVesselNodes? _others;
    private ForceOverlayNodes? _forces;
    private Ui.FlightReportView? _report;
    private int _flightEndShown;
    private Vector3 _focusTarget = Vector3.Zero;
    private readonly CameraSwitchRules _cameraSwitch = new();
    private PadGround? _ground;
    private SunLight? _sun;
    private AtmosphereNodes? _atmosphere;
    private string? _sunElevationArg;
    private OrbitCamera? _camera;
    private Iva.IvaView? _iva;
    private Hud? _hud;

    /// <summary>Plan 2119 (slice 2): the player's keyboard and mouse on their way to a mod's stand-in input (the harness gives it a script).</summary>
    public ExternalInputForwarder ExternalInput { get; } = new();
    private bool _hudWasVisible;
    private PartPicker? _picker;
    private CrewWarmup? _crewWarmup;
    private Map.MapView? _map;
    private const ulong MapVesselPoseIntervalMsec = 200;
    private ulong _vesselPosedMsec;
    private bool _vesselPosedOnce;
    private ulong _bodiesPosedMsec; // plan 1722: the flight bodies' last pose while the map covers them
    private bool _bodiesPosedOnce;
    private double _vesselSkippedSeconds;
    private readonly FlightMessageFeed _messageFeed = new();
    private readonly System.Collections.Generic.List<string> _messageScratch = new();

    private double _utReportTimer;
    /// <summary>Plan 1485: the process frame of the last flight frame that stepped the physics clock; a gap means stepping stopped, so the accumulator is emptied.</summary>
    private ulong _lastStepProcessFrame = ulong.MaxValue - 1;
    private double _elapsed;
    private double _frameTimeSum;
    private double _frameTimeMax;
    private int _frameCount;

    private string? _shotPath;
    private double _shotAfter = 8.0;
    private bool _shotDone;
    private double _runSeconds = double.PositiveInfinity;

    private Harness? _harness;
    private bool _harnessBegun;
    private bool _harnessReported;
    private bool _harnessShotSaved;
    private bool _harnessFailed;
    private TerrainCheck? _terrainCheck;
    private BodyLookCheck? _bodyLookCheck;
    private TerrainLodCheck? _terrainLodCheck; // plan 1499: the terrain-lod scenario (runs as a bodylook scenario that makes this check)
    private bool _terrainLodScenario;
    private double? _lookHeading;
    private SurfaceObjectsCheck? _surfaceObjectsCheck;
    private int _lookBodyId = 6;
    private (double Lat, double Lon)? _lookAt;
    private double _lookSun = 40.0;
    // Plan 617: which of the four space ambience tracks the current (or last) flight in vacuum plays; -1 so the first flight takes the first.
    private int _spaceAmbienceVariant = -1;
    private bool _spaceAmbienceActive;
    private bool _lookBiomes = true;
    private string _lookTag = "";
    private double[]? _lookHeights;
    private double[]? _lookPitches;
    private SiteCheck? _siteCheck;
    private LookCheck? _lookCheck;
    private AtmosphereCheck? _atmosphereCheck;
    private PartStateCheck? _partCheck;
    private AnimationCheck? _animCheck;
    private NavballCheck? _navCheck;
    private StagingCheck? _stagingCheck;
    private WarpCheck? _warpCheck;
    private ResourcesCheck? _resourcesCheck;
    private PartWindowCheck? _partWindowCheck;
    private MessagesCheck? _messagesCheck;
    private HudLayoutCheck? _hudLayoutCheck;
    private RailFitCheck? _railFitCheck;
    private KerFlightDragCheck? _kerFlightDragCheck; // plan 2086
    private AscentCheck? _ascentCheck;
    private KasCableCheck? _kasCableCheck; // plan 1762
    private Basis? _kasHookBasis; // plan 2120: the hook view's fixed frame
    private ScansatFlightCheck? _scansatFlightCheck; // plan 1795
    private LifeSupportFlightCheck? _lifeSupportFlightCheck; // plan 2316
    private EffectsCheck? _effectsCheck;
    private MirrorParityCheck? _mirrorCheck;
    private TurnCheck? _turnCheck;
    private AeroStressCheck? _aeroStressCheck;

    /// <summary>Plan 1618: the id of the structural load overlay, and whether it is on.</summary>
    public const string StressOverlayId = "stress";
    private bool _stressOverlayOn;
    private WreckCheck? _wreckCheck;
    private CrashCheck? _crashCheck; // plan 729
    private RoverTerrainCheck? _roverTerrainCheck;
    private EvaCheck? _evaCheck;
    private ScienceCheck? _scienceCheck;
    private KalCheck? _kalCheck; // plan 459
    private VesselsCheck? _vesselsCheck;
    private SurfaceCheck? _surfaceCheck;
    private GimbalSenseCheck? _gimbalSenseCheck;
    private FuelFlowCheck? _fuelFlowCheck;
    private CheatsCheck? _cheatsCheck;
    private TransferCheck? _transferCheck;
    private GlowCheck? _glowCheck;
    private MapPlumeCheck? _mapPlumeCheck;
    private Periapsis.Sim.Presentation.Mods.IModHarnessCheck? _modHeadCheck; // plan 1532: the scenario a mod head added
    private Iva.IvaCheck? _ivaCheck;
    private SoundCheck? _soundCheck;
    private FlightSound? _sound;
    private MusicPlayer? _music;
    private PrecisionCheck? _precisionCheck;
    private bool _absoluteScene;
    private int _groundBodyId = int.MinValue;

    /// <summary>Plan 338: the body the active craft is over (its dominant body); the launch body while there is no craft.</summary>
    public int CurrentBodyId
    {
        get
        {
            var index = DemoFreePlaySession.PrimaryVesselIndex;
            if (_session is not null && index >= 0 && index < _session.World.Vessels.Count)
                return _session.World.Vessels[index].Vessel.DominantBodyId;
            return _boot?.BodyId ?? 0;
        }
    }

    /// <summary>The body the camera keeps off: the launch body in the hub, the craft's body in flight.</summary>
    private int CollisionBodyId => _hubActive ? _boot!.BodyId : CurrentBodyId;
    private string _precisionMode = "float";
    private AsymmetricPhysicsCheck? _asymPhysicsCheck;
    private SmokeNodes? _smoke;
    private JetTrailNodes? _jetTrails;
    private MachFxNodes? _machFx;
    private PlasmaFxNodes? _plasmaFx;
    private CraftFlowProfile? _flowProfile;
    private AeroFxScene? _aeroFxScene;
    private RcsPuffNodes? _rcsPuffs;
    private DestructionEffects? _destruction;
    private bool _fxExploded;

    /// <summary>Plan 2327 harness: the scenario second PERIAPSIS_FX_EXPLODE fires at (default 2). A later second puts the first explosion past the 150-frame warm-up.</summary>
    private static double FxExplodeAtSeconds() =>
        double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_FX_EXPLODE_AT"), NumberStyles.Float, CultureInfo.InvariantCulture, out var at) ? at : 2.0;
    private Map.MapCheck? _mapCheck;
    private LandingCheck? _landingCheck; // plan 386
    private Map.ManoeuvreCheck? _manoeuvreCheck;
    private Vector3 _radialUp = Vector3.Up;
    private FacilitySiteSource? _facilitySource;
    private SpaceCentreNodes? _siteNodes;
    private CameraCollision? _cameraCollision;
    private UnderwaterView? _underwater;

    /// <summary>Plan 709: the under-the-sea view of the flight camera, for the harness.</summary>
    public UnderwaterView? Underwater => _underwater;

    /// <summary>Plan 333: the camera's ground and building clearance rule (the harness reads it).</summary>
    public CameraCollision? CameraCollisionRule => _cameraCollision;
    private bool _siteTried;
    private bool _collisionAttached;
    private double _siteWaitSeconds;

    /// <summary>
    /// Longest a launched craft is held at its spawn point while the space centre's collision builds (the Unity host waits 20 s; the Godot
    /// build is slower, it extracts every facility on the main thread).
    /// </summary>
    private const double MaxSiteCollisionWaitSeconds = 180.0;
    private string _siteName = "pad";

    /// <summary>The facility tier built: the active game's (plan 310, as the Unity head reads it), the highest when the flight belongs to no game or the game cannot be read.</summary>
    private int FacilityTier => _facilityTier ??= ReadFacilityTier();

    private int? _facilityTier;

    /// <summary>The facility tier the space centre was (or will be) built at (plan 310); read from the active game on first use.</summary>
    public int FacilityTierBuilt => FacilityTier;

    /// <summary>Where the pad's spawn marker sits in the site frame at the built tier (null until the site is tried); its height is the deck the craft stands on.</summary>
    public (double X, double Y, double Z)? PadSpawnMarker { get; private set; }

    /// <summary>Where the runway's two ends sit in the site frame at the built tier (End09, End27); null until the site is tried or when the tier has no runway markers.</summary>
    public ((double X, double Y, double Z) End09, (double X, double Y, double Z) End27)? RunwayEndsSiteOffset { get; private set; }

    /// <summary>
    /// Plan 417: for a run that starts on the runway before the session exists (the harness's <c>-site runway</c>): the pad's and the runway's markers at the levels the active game has
    /// (career.json in a career game, the stored tier elsewhere), so the craft starts on that level's strip. Null at the top level (the measured strip is that one) or when the install has no facility data.
    /// </summary>
    private RunwaySiteMarkers? EarlyRunwayMarkers(string installRoot)
    {
        int padLevel = FacilityTier, runwayLevel = FacilityTier;
        var slug = ActiveGameSlug;
        if (slug is not null && GameModeRules.HasFacilityLevels(GameFolderOrOpen().ReadMode(slug))
            && CareerStore.Load(GameFolderOrOpen().GameDirectoryPath(slug)).FacilityLevels is { } map)
        {
            padLevel = map.TryGetValue(FacilityBuildings.LaunchPad, out var p) ? p : FacilityBuildings.MinLevel;
            runwayLevel = map.TryGetValue(FacilityBuildings.Runway, out var r) ? r : FacilityBuildings.MinLevel;
        }
        if (padLevel >= FacilityBuildings.MaxLevel && runwayLevel >= FacilityBuildings.MaxLevel)
            return null;
        try
        {
            var source = FacilitySiteSource.Open(installRoot);
            if (source is not null
                && source.TryGetSpawnMarkerSiteOffset(FacilitySelection.LaunchPadNodeName, padLevel, "LaunchPad_spawn", null, out var pad)
                && source.TryGetSpawnMarkerSiteOffset(HubFacilityRules.RunwayNodeName, runwayLevel, "SpawnPoint", "End09", out var e09)
                && source.TryGetSpawnMarkerSiteOffset(HubFacilityRules.RunwayNodeName, runwayLevel, "SpawnPoint", "End27", out var e27))
            {
                // Plan 584: the site frame is anchored on the level-3 marker at the stock pad point (plan 517), and the session's pad is still that stock point here, so the anchor marker is the level-3 one;
                // this level's marker put the strip as far off as the markers differ (2.7 m up). The head moves the pad later, and from then on its own markers (BuildSiteFrame) are consistent.
                var anchor = source.TryGetSpawnMarkerSiteOffset(FacilitySelection.LaunchPadNodeName, FacilityBuildings.MaxLevel, "LaunchPad_spawn", null, out var top) ? top : pad;
                return new RunwaySiteMarkers((anchor.X, anchor.Y, anchor.Z), (e09.X, e09.Y, e09.Z), (e27.X, e27.Y, e27.Z));
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Periapsis.Godot] runway markers not read ({ex.GetType().Name}: {ex.Message}); the measured level-3 strip is used");
        }
        return null;
    }

    /// <summary>The level a roster node is built at: its building's level in a leveled (career) game, the game's one tier otherwise (plan 417).</summary>
    // Plan 1666: the models have three tiers; a building with another level count is drawn at the stock level of the same fraction.
    public int LevelOfNode(string nodeName) => _session?.Facilities?.StockLevelOf(nodeName) ?? FacilityTier;

    private void CreateFacilityLevels(string? limitsFile)
    {
        if (_session is null)
            return;
        var prices = _facilitySource is { } source ? FacilityPrices.FromCatalogue(source.Catalogue) : FacilityPrices.None;
        // Plan 417 (harness): a limits text shows the enforcement with figures that are the harness's own (labelled in the report), never the original's.
        if (!string.IsNullOrEmpty(limitsFile) && File.Exists(limitsFile))
        {
            FacilityLimitsTable.Current = FacilityLimitsTable.Parse(File.ReadAllText(limitsFile), "[harness fixture] " + Path.GetFileName(limitsFile), out var problems);
            foreach (var problem in problems)
                GD.PushWarning($"[Periapsis.Godot] facility limits file: {problem}");
            GD.Print($"[Periapsis.Godot] facility limits from {limitsFile}: {FacilityLimitsTable.Current.RecordedCount} figures");
        }
        else if (FacilityLevelSources.Installed.Count > 0 && !string.IsNullOrEmpty(_installRoot))
        {
            // Plan 1643: an installed facility-level mod's prices and limits over the stock ones (always from the default table, so a second scene does not stack them).
            var warnings = new List<string>();
            (FacilityLimitsTable.Current, prices) = FacilityLevelSources.Apply(FacilityLimitsTable.Default, prices,
                Periapsis.Data.Content.ConfigDatabase.ForInstall(_installRoot), warnings);
            foreach (var warning in warnings)
                GD.PushWarning(warning);
        }
        var levels = new FacilityLevels(_session.GameMode, CareerFiles.State, FacilityTier, prices, _session.Funds, CareerFiles.Save, null,
            () => _session.Difficulty.FundsLossMultiplier * (_session.Strategies?.ChargeFactor(StrategyReasons.StructureConstruction) ?? 1.0));
        _session.Facilities = levels;
        // Plan 736: a game with no levels of its own keeps the debug window's per-building levels in its game.json.
        if (!levels.Leveled && ActiveGameSlug is { } slug)
        {
            Dictionary<string, int>? stored = null;
            try
            {
                stored = GameFolderOrOpen().TryGetGame(slug)?.Info.FacilityLevelOverrides;
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[Periapsis.Godot] debug facility levels of game '{slug}' not read: {ex.Message}");
            }
            levels.UseDebugOverrides(stored is null ? null : new Dictionary<string, int>(stored), () => SaveFacilityOverrides(slug, levels));
        }
        levels.Changed += OnFacilityLevelChanged;
        // Plan 424: a strategy's discount on a building's price carries its price in reputation.
        levels.Upgraded += (_, cost) => _session.Strategies?.SettleCharge(StrategyReasons.StructureConstruction, cost);
    }

    private void SaveFacilityOverrides(string slug, FacilityLevels levels)
    {
        try
        {
            var folder = GameFolderOrOpen();
            if (folder.TryGetGame(slug) is not { } game)
                return;
            game.Info.FacilityLevelOverrides = levels.DebugOverrides is { } map ? new Dictionary<string, int>(map) : null;
            folder.WriteGameInfo(slug, game.Info);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Periapsis.Godot] debug facility levels of game '{slug}' not saved: {ex.Message}");
        }
    }

    private int ReadFacilityTier()
    {
        // Harness (plan 480): PERIAPSIS_FACILITY_TIER=1..3 builds that tier for a direct launch, as a game of that tier would.
        if (int.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_FACILITY_TIER"), out var forced) && forced is >= GameInfo.MinFacilityTier and <= GameInfo.MaxFacilityTier)
            return forced;
        var slug = ActiveGameSlug;
        var tier = GameFolderOrOpen().ReadFacilityTier(slug, GameInfo.MaxFacilityTier, out var error);
        if (error is not null)
            GD.PushWarning($"[Periapsis.Godot] could not read the facility tier of game '{slug}': {error}");
        GD.Print($"[Periapsis.Godot] facility tier {tier} (game {slug ?? "none"})");
        return tier;
    }
    private Vector3 _padUp = Vector3.Up;
    private Vector3 _padEast = Vector3.Right;
    private RenderFrameSnapshot? _lastHarnessFrame;
    private double _lastFrameMs;
    private double? _camHeadingDegrees;
    private bool _camHeadingSet;

    /// <summary>True until the flight camera has taken its first bearing, behind the nose (plan 279); set again by every launch from the hub.</summary>
    private bool _flightBearingPending;

    /// <summary>
    /// Plan 420: the loading screen the boot flow put up for this load, or null (a scripted run, <c>PERIAPSIS_LOADING=off</c>, a direct launch). With one, <see cref="LoadSteps"/> runs a step a frame
    /// under it; without, the whole load runs inside <see cref="_Ready"/> as it did before.
    /// </summary>
    public LoadingScreen? Loading { get; set; }

    /// <summary>Plan 420: called once when the scene is ready to use (the site and terrain built, the first frames posed); the boot flow takes its loading screen and the menu's backdrop away then.</summary>
    public new Action? Ready { get; set; }

    /// <summary>True once <see cref="LoadSteps"/> has run to its end (the session, nodes, HUD and hub exist).</summary>
    private bool _loadComplete;

    /// <summary>Plan 420: set from the end of the staged load until the scene is ready: the session does not step and no key is read behind the loading screen.</summary>
    private bool _loadingHold;

    private int _readyFrames;
    private double _readyWaited;

    /// <summary>True from the end of the load until <c>Ready</c> was called (the harness reads it).</summary>
    public bool AwaitingReady => _loadComplete && _loadingHold;

    /// <summary>True once the load is done and the scene was ready to use (a loaded flight or hub the player can act in).</summary>
    public bool SceneReady => _loadComplete && !_loadingHold;

    public override void _Ready()
    {
        // Plan 2079: an exception that escapes the flight's setup ends a harness run (logged, non-zero exit); a player's run is unchanged.
        try
        {
            ReadyCore();
        }
        catch (Exception ex) when (HarnessRunGuard.Active)
        {
            HarnessRunGuard.Exception(ex, "flight setup");
        }
    }

    private void ReadyCore()
    {
        WheelGuard.Install(GetTree());
        // Plan 420: a staged load runs one step a frame under the loading screen, which draws between steps; with no screen the same steps run here at once, as the one long _Ready did before.
        if (Loading is { } screen && !screen.IsFinished)
        {
            _loadingHold = true;
            screen.Drive(LoadSteps(), () =>
            {
                // A load that was given up (Leave: the save could not be read) is on its way back to the menu; it never becomes a scene.
                if (_loadFailed)
                    return;
                _loadComplete = true;
                _watchReady = true;
            }, FailLoad);
            return;
        }
        if (!LoadTimeline.Active)
            LoadTimeline.Start(Request?.SavePointName is not null ? "saved game" : Request?.SpaceCentre == true ? "space centre" : "flight");
        try
        {
            foreach (var step in LoadSteps())
            {
                if (step.Text is not null)
                    LoadTimeline.Step(step.Text);
            }
        }
        catch (Exception ex)
        {
            FailLoad(ex);
        }
        if (_loadFailed)
            return;
        _loadComplete = true;
        _watchReady = true;
    }

    private bool _watchReady;
    private bool _loadFailed;

    /// <summary>
    /// Plan 1657: an exception anywhere in the load. The scene is half built and is never used: the error and its stack go to the log, and the boot flow is told
    /// (<see cref="LoadFailed"/>: it enters the game's space centre, or the start menu with the reason); with no flow the run ends as <see cref="Leave"/> does.
    /// </summary>
    private void FailLoad(Exception ex)
    {
        if (_loadFailed)
            return;
        _loadFailed = true;
        var where = Request?.GameSlug is { } slug ? slug + "/" + (Request.SavePointName ?? "") : "flight";
        LoadError = Txt.Get("#PERI_boot_resume_failed", where, ex.GetType().Name + ": " + ex.Message);
        GD.PushError($"[Periapsis.Godot] load failed ({where}): {ex}");
        if (LoadFailed is { } handler)
            handler(LoadError);
        else if (ReturnToMenu is { } back)
            back(LoadError);
        else
            ShowLoadFailure(LoadError); // plan 2051: the loading bar is not left up with no way out
    }

    /// <summary>
    /// Plan 2051: a failed load with no flow to recover through (the harness, or a run with no menu) shows its reason and one button over the loading
    /// screen: back to the main menu when the boot flow has one, else quit. The loading screen's bar otherwise stayed up with nothing to press.
    /// </summary>
    private void ShowLoadFailure(string reason)
    {
        var layer = new CanvasLayer { Layer = 128, Name = "LoadFailure" };
        AddChild(layer);
        var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        column.AddChild(UiKit.Text(reason, size: UiTheme.FontBody));
        var back = UiKit.ActionButton(ReturnToMenu is null ? Txt.Get("#PERI_boot_load_failed_quit") : Txt.Get("#PERI_boot_load_failed_menu"));
        back.Pressed += () =>
        {
            if (ReturnToMenu is { } menu)
                menu(reason);
            else
                GetTree().Quit(1);
        };
        column.AddChild(back);
        var panel = UiKit.Panel(column);
        panel.SetAnchorsPreset(Control.LayoutPreset.Center);
        layer.AddChild(panel);
    }

    /// <summary>Plan 1657: called once when the load throws, with the message for the player; the boot flow sets it.</summary>
    public Action<string>? LoadFailed { get; set; }

    /// <summary>Plan 1657: a harness-only fault (<c>PERIAPSIS_LOAD_FAULT=1</c>) thrown in the middle of a quickload's build, to check the fail-safe.</summary>
    private void InjectLoadFault()
    {
        if (Request is { StartMessage: not null, Fallback: false } && System.Environment.GetEnvironmentVariable("PERIAPSIS_LOAD_FAULT") == "1"
            && Request.StartMessage == HudText.QuickloadedMessage)
            throw new InvalidOperationException("injected load fault (PERIAPSIS_LOAD_FAULT)");
    }

    /// <summary>Plan 420: the longest the scene may take to be ready before the load is called done anyway (a site that never finishes must not keep the loading screen up for ever), seconds.</summary>
    public const double ReadyTimeoutSeconds = 45.0;

    /// <summary>
    /// Plan 420: the scene is ready to use when the staged load is done, three frames have been posed, the space centre's buildings and collision are built (when the install has them) and the
    /// ground terrain under the camera has settled. Called every frame from the end of the load until it is true; then the load timeline is closed, the hold on the session and the keys is
    /// let go and <c>Ready</c> is called (the boot flow takes the loading screen away). In a scripted run (no loading screen) it only closes the timeline.
    /// </summary>
    private void WatchReady(double delta)
    {
        _readyWaited += delta;
        _readyFrames++;
        var progress = SceneReadiness(out var what);
        if (Loading is { IsFinished: false } screen)
            screen.Report(0.90 + 0.09 * progress, what, 0.99);
        else
            LoadTimeline.Step(what);
        var timedOut = _readyWaited > ReadyTimeoutSeconds;
        // Plan 486: the screen goes only when the bar has reached its end, after the scene is ready (it used to be lifted at whatever the bar showed).
        if (progress >= 1.0 && _readyFrames >= 3 && Loading is { IsFinished: false } finishing)
            finishing.Report(1.0, what);
        var barDone = Loading is not { IsFinished: false } shownScreen || shownScreen.ShownFraction >= 0.99;
        if ((progress < 1.0 || _readyFrames < 3 || !barDone) && !timedOut)
            return;
        if (timedOut)
            GD.PushWarning($"[Periapsis.Godot] the scene was not settled after {ReadyTimeoutSeconds:0} s ({what}); the loading screen goes anyway");
        _watchReady = false;
        _loadingHold = false;
        LoadTimeline.Complete();
        Ready?.Invoke();
    }

    /// <summary>How far along the scene is toward ready, 0 to 1, and the words for what it is waiting for (plan 420).</summary>
    private double SceneReadiness(out string what)
    {
        what = Txt.Get("#PERI_boot_starting");
        if (_facilitySource is not null && _siteNodes is { Done: false } site)
        {
            what = Txt.Get("#PERI_boot_building_the_space_centre");
            return 0.7 * site.BuiltFraction;
        }
        if (_facilitySource is not null && _siteNodes is null && !_siteTried)
        {
            what = Txt.Get("#PERI_boot_preparing_the_planet");
            return 0.0;
        }
        if (_bodies?.TerrainFor(_boot!.BodyId) is { IsSettled: false } terrain)
        {
            what = Txt.Get("#PERI_boot_building_the_terrain");
            return 0.7 + 0.25 / (1.0 + terrain.PendingChunkCount * 0.1);
        }
        what = Txt.Get("#PERI_boot_starting");
        return 1.0;
    }

    /// <summary>
    /// The load of a flight or hub as a staged iterator (plan 420): each <c>yield return</c> announces the step about to run, and the work it names runs when the iterator is advanced again.
    /// The session itself (the install's data, the craft, the bodies) is built on a worker thread and the step waits for it with <see cref="LoadStep.Wait"/>; everything that touches the
    /// engine stays on the main thread.
    /// </summary>
    private System.Collections.Generic.IEnumerable<LoadStep> LoadSteps()
    {
        JitWarmup.Start();
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_FACILITY_CENSUS") is { Length: > 0 } censusPath && FacilityTreeBuild.Census is null)
        {
            System.IO.File.WriteAllText(censusPath, "");
            FacilityTreeBuild.Census = line => System.IO.File.AppendAllText(censusPath, line + System.Environment.NewLine);
        }
        var args = OS.GetCmdlineUserArgs();

        // Plan 1925: the mods' overlay root and the harness protection are set before the first mod provider is built. The start menu's body
        // sources (BootFlow) build one before this node reaches the flight; that provider loads the DLLs from the install and its mods write
        // their logs and settings then (Kopernicus, ToolbarControl, KerbalEngineer, SCANsat, Kerbal Alarm Clock, MechJeb's PluginData).
        if (ReadArg(args, "-saves") is { Length: > 0 } earlySaves)
            Periapsis.ModHost.Native.NativeModuleProvider.SetModOverlayRoot(System.IO.Path.GetFullPath(earlySaves).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar) + "-mod-overlay");
        if (ReadArg(args, "-harness") is not null && (Request?.InstallRoot ?? ReadArg(args, "-install")) is { Length: > 0 } earlyInstall)
            Periapsis.ModHost.Native.NativeModuleProvider.ProtectHarnessInstall(earlyInstall);
        // Plan 2200: the names a mod's own ModuleManagerAddToModList adds (KSP-Recall's KSPRECALL-* flags) are present for the patches' :NEEDS gates. Set
        // before the first database build (the start menu's); off with the native layer.
        if (Periapsis.ModHost.Native.NativeModules.Enabled)
            Periapsis.Data.Patch.Dialect.ModListAdditions.Source = Periapsis.ModHost.Native.NativeModListNames.Names;

        var harness = ReadArg(args, "-harness");
        // Plan 272/273: "boot", "hub" and "settings" are the boot flow's own scenarios (BootCheck, HubCheck, SettingsCheck); the flight they start runs as a player's would.
        if (BootFlow.IsFlowScenario(harness))
            harness = null;
        if (string.Equals(harness, "selftest", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var passed = GodotFrames.SelfTest() + TextureCache.SelfTest();
                GD.Print($"selftest: {passed} checks passed");
                GetTree().Quit(0);
            }
            catch (Exception ex)
            {
                GD.PushError(ex.Message);
                GetTree().Quit(1);
            }
            yield break;
        }

        var harnessScenario = harness?.ToLowerInvariant();
        // Plan 1499: terrain-lod starts like bodylook (the sim part, then a camera-only check) and runs TerrainLodCheck instead of one BodyLookCheck.
        if (harnessScenario == "terrain-lod")
        {
            _terrainLodScenario = true;
            harnessScenario = Harness.BodyLookScenario;
        }
        // Plan 272: the quicksave scenario runs the player's own loop with a driver (QuickSaveCheck), not the fixed-step Harness.
        var quickScenario = harnessScenario == QuickSaveCheck.Scenario;
        if (quickScenario)
            harnessScenario = null;
        // Plan 1485: tick-smooth runs the player's own flight loop (real frame times, the physics clock, the blend between ticks) with a driver (TickSmoothCheck).
        var tickSmoothScenario = harnessScenario == TickSmoothCheck.Scenario;
        if (tickSmoothScenario)
            harnessScenario = null;
        // Plan 1494: physics-rate runs the player's loop too, with the rate governor, and reports its cost and every change of the rate (PhysicsRateCheck).
        var physicsRateScenario = harnessScenario == PhysicsRateCheck.Scenario;
        if (physicsRateScenario)
            harnessScenario = null;
        if (!string.IsNullOrEmpty(harness) && !quickScenario && !tickSmoothScenario && !physicsRateScenario &&!LandingCheck.IsScenario(harnessScenario) && harnessScenario != Harness.PadIdleScenario && harnessScenario != Harness.LaunchScenario
            && harnessScenario != Harness.AsymmetricScenario && harnessScenario != Harness.TerrainScenario && harnessScenario != Harness.BodyLookScenario && harnessScenario != Harness.SurfaceObjectsScenario
            && harnessScenario != Harness.SiteScenario && harnessScenario != Harness.ContactsScenario
            && harnessScenario != Harness.ShadowsScenario && harnessScenario != Harness.GrassScenario && harnessScenario != Harness.GrassColourScenario && harnessScenario != Harness.DecalFightScenario && harnessScenario != Harness.FacilityAnimationScenario && harnessScenario != Harness.GearLightsScenario && harnessScenario != Harness.AtmosphereScenario
            && harnessScenario != Harness.GimbalScenario && harnessScenario != Harness.WheelsScenario
            && harnessScenario != Harness.DeployScenario && harnessScenario != Harness.ChuteScenario && harnessScenario != Harness.LinkedScenario && !KasCableCheck.IsScenario(harnessScenario) && !ScansatFlightCheck.IsScenario(harnessScenario) && !LifeSupportFlightCheck.IsScenario(harnessScenario)
            && harnessScenario != Harness.VariantsScenario && harnessScenario != Harness.HeatScenario && harnessScenario != Harness.NavballScenario
            && harnessScenario != Harness.StagingScenario && harnessScenario != Harness.WarpScenario && harnessScenario != Harness.ResourcesScenario
            && harnessScenario != Harness.PartWindowScenario && harnessScenario != Harness.MessagesScenario && harnessScenario != Harness.HudLayoutScenario && harnessScenario != Harness.RailFitScenario && harnessScenario != Harness.KerFlightDragScenario && harnessScenario != Harness.AscentScenario
            && harnessScenario != Harness.MapScenario && harnessScenario != Harness.ManoeuvreScenario && !ShadeRayCheck.IsScenario(harnessScenario)
            && !EffectsCheck.IsEffectsScenario(harnessScenario) && !MirrorParityCheck.IsScenario(harnessScenario) && !TurnCheck.IsScenario(harnessScenario) && !AeroStressCheck.IsScenario(harnessScenario) && !WreckCheck.IsScenario(harnessScenario) && !CrashCheck.IsScenario(harnessScenario) &&!RoverTerrainCheck.IsScenario(harnessScenario) && !EvaCheck.IsScenario(harnessScenario) && !ScienceCheck.IsScenario(harnessScenario) && !KalCheck.IsScenario(harnessScenario) &&!VesselsCheck.IsScenario(harnessScenario) && !SurfaceCheck.IsScenario(harnessScenario) && !GimbalSenseCheck.IsScenario(harnessScenario) && !FuelFlowCheck.IsScenario(harnessScenario) && !CheatsCheck.IsScenario(harnessScenario) && !TransferCheck.IsScenario(harnessScenario) && !GlowCheck.IsScenario(harnessScenario) && !MapPlumeCheck.IsScenario(harnessScenario) && Periapsis.Sim.Presentation.Mods.ModHeads.FindScenario(harnessScenario) is null &&!Iva.IvaCheck.IsScenario(harnessScenario) && !SoundCheck.IsScenario(harnessScenario) && !PrecisionCheck.IsScenario(harnessScenario) && !AsymmetricPhysicsCheck.IsScenario(harnessScenario))
        {
            GD.PushError($"-harness must be selftest, grasscolour, quicksave, tick-smooth, pad-idle, launch, asymmetric, terrain, bodylook, surface-objects, site, contacts, gimbal, wheels, deploy, chute, linked, variants, heat, navball, staging, warp, resources, kal, partwindow,messages, hud-layout, ascent, map, manoeuvre, plumes, smoke, rcs, mirror-parity, turns, wreck, crash, eva, docking, vessels, report, forces, surfaces, gimbal-sense, fuel-flow, glow, map-plume, sound, precision, asymmetric-physics, shadows, grass, gearlights, facility-animation, iva or atmosphere, got '{harness}'.");
            GetTree().Quit(2);
            yield break;
        }
        var outDir = ReadArg(args, "-out") ?? OS.GetUserDataDir();
        // Plan 460: a fresh -out folder (one per run, the agent rule) must exist before the first screenshot; Image.SavePng does not create it,
        // so every shot of a run failed ("FileNotFound") and a check that reads its own shot back (mirror-parity's cull) hit a null image.
        try { System.IO.Directory.CreateDirectory(outDir); }
        catch (System.Exception ex) { GD.PushWarning("[Periapsis.Godot] cannot create -out folder " + outDir + ": " + ex.Message); }
        // Plan 266: the UI theme in one place. -ui-accent <hex> restyles every instrument (the theme check), -ui-scale <factor> the size.
        if (ReadArg(args, "-ui-accent") is { } accent)
            UiTheme.SetAccent(Color.FromHtml(accent));
        if (ReadArg(args, "-ui-scale") is { } uiScale
            && float.TryParse(uiScale, NumberStyles.Float, CultureInfo.InvariantCulture, out var scaleFactor))
            UiTheme.SetScale(scaleFactor);
        if (ReadArg(args, "-cam-heading") is { } heading
            && double.TryParse(heading, NumberStyles.Float, CultureInfo.InvariantCulture, out var headingDegrees))
            _camHeadingDegrees = headingDegrees;
        // The asymmetric scenario needs a known viewpoint: from the north unless told otherwise.
        if (harnessScenario == Harness.AsymmetricScenario)
            _camHeadingDegrees ??= 0.0;
        // The terrain scenario's pad shot looks west: the camera sits east of the pad (heading 90).
        if (harnessScenario == Harness.TerrainScenario)
            _camHeadingDegrees ??= 90.0;

        _sunElevationArg = ReadArg(args, "-sun-elevation");
        if (ReadArg(args, "-look-body") is { } lookBody && int.TryParse(lookBody, out var lookBodyId))
            _lookBodyId = lookBodyId;
        // Plan 343: -look-lat / -look-lon (degrees, the elevation-map convention) put the bodylook point at a place instead of 35 degrees from the sub-solar point (-look-sun: the sun's
        // elevation there, default 40); -look-biomes 0 draws the ground without its biomes; -look-tag names the pictures.
        if (ReadArg(args, "-look-lat") is { } lookLat && ReadArg(args, "-look-lon") is { } lookLon
            && double.TryParse(lookLat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lookLatDegrees)
            && double.TryParse(lookLon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lookLonDegrees))
            _lookAt = (lookLatDegrees * Math.PI / 180.0, lookLonDegrees * Math.PI / 180.0);
        if (ReadArg(args, "-look-sun") is { } lookSun && double.TryParse(lookSun, NumberStyles.Float, CultureInfo.InvariantCulture, out var lookSunDegrees))
            _lookSun = lookSunDegrees;
        if (ReadArg(args, "-look-heading") is { } lookHeading && double.TryParse(lookHeading, NumberStyles.Float, CultureInfo.InvariantCulture, out var lookHeadingDegrees))
            _lookHeading = lookHeadingDegrees;
        _lookBiomes = ReadArg(args, "-look-biomes") != "0";
        _lookTag = ReadArg(args, "-look-tag") ?? "";
        // Plan 347: -look-heights a,b,c (metres above the ground) replaces the bodylook picture heights; one past the terrain distance shows the far globe.
        if (ReadArg(args, "-look-pitches") is { } lookPitches)
            _lookPitches = lookPitches.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        if (ReadArg(args, "-look-heights") is { } lookHeights)
            _lookHeights = lookHeights.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        // Plan 300: how the snapshot's positions reach the scene. double (default) = camera-local float64; float = camera-local float32 (before plan 300); the -abs modes also put the
        // home body at the scene origin and the vessel at its true place (no floating origin in the scene).
        var precision = (ReadArg(args, "-precision") ?? "double").ToLowerInvariant();
        if (precision is not ("float" or "double" or "float-abs" or "double-abs"))
        {
            GD.PushError($"-precision must be float, double, float-abs or double-abs, got '{precision}'.");
            GetTree().Quit(2);
            yield break;
        }
        _precisionMode = precision;
        GodotFrames.ExactPositions = precision.StartsWith("double", StringComparison.Ordinal);
        _absoluteScene = precision.EndsWith("-abs", StringComparison.Ordinal);
        GodotFrames.SceneOrigin = Vector3.Zero;
        if (ReadArg(args, "-precision-frames") is { } pf && int.TryParse(pf, out var pfn) && pfn > 10)
            PrecisionCheck.MeasureFrames = pfn;
        _shotPath = ReadArg(args, "-shot");
        if (ReadArg(args, "-shot-after") is { } shotAfter
            && double.TryParse(shotAfter, NumberStyles.Float, CultureInfo.InvariantCulture, out var shotSeconds))
            _shotAfter = shotSeconds;
        if (ReadArg(args, "-run") is { } run
            && double.TryParse(run, NumberStyles.Float, CultureInfo.InvariantCulture, out var runSeconds))
            _runSeconds = runSeconds;

        var install = Request?.InstallRoot ?? ReadArg(args, "-install");
        var settings = string.IsNullOrWhiteSpace(install)
            ? ContentRootSettingsStore.Load()
            : ContentRootSettings.WithInstall(install);
        var roots = ContentRootResolver.Resolve(settings);
        if (!roots.IsReady || roots.InstallRoot is null)
        {
            GD.PushError("No valid install root. Pass -install <path> or set the install path in content-root.json.\n"
                + roots.FormatSummary());
            GetTree().Quit(1);
            yield break;
        }

        // Same default as the Unity host (DemoFreePlayHost.craftPath), relative to the install root.
        var craft = Request?.CraftPath ?? ReadArg(args, "-craft") ?? DefaultCraftPath;
        // Plan 452: a scenario that needs a craft has a stock one by default (see HarnessDefaults); an explicit -craft wins.
        if (Request?.CraftPath is null && ReadArg(args, "-craft") is null && HarnessDefaults.For(harnessScenario) is { } harnessDefault)
        {
            craft = harnessDefault.Craft;
            if (!System.IO.File.Exists(System.IO.Path.Combine(roots.InstallRoot, craft)))
            {
                GD.PushError($"Harness scenario '{harnessScenario}' needs -craft: its default {craft} is not in the install.");
                GetTree().Quit(2);
                yield break;
            }
        }
        // Plan 808: the wheels scenario's default craft is the Aeris 4A plus a Radial 2x pair of LY-10 gear at the rear (the flipped twin's steer is measured too).
        if (harnessScenario == Harness.WheelsScenario && Request?.CraftPath is null && ReadArg(args, "-craft") is null)
            craft = PartStateCheck.WriteWheelsCraft(roots.InstallRoot, outDir);
        // Plan 281: the asymmetric-physics scenario flies a craft of its own (parts of the install on one side of a structural tank).
        if (AsymmetricPhysicsCheck.IsScenario(harnessScenario) && ReadArg(args, "-craft") is null)
            craft = AsymmetricPhysicsCheck.WriteCraft(outDir);
        // Plan 2316: the life-support scenario flies a crewed pod on a tank and an engine (TAC's crew and tanks need it).
        if (LifeSupportFlightCheck.IsScenario(harnessScenario) && ReadArg(args, "-craft") is null)
            craft = LifeSupportFlightCheck.WriteCraft(outDir);
        // Plan 2219: the tow bar case flies a pad craft whose bar faces the port (the -craft's bar hangs away from it, and KAS refuses it).
        if (KasCableCheck.IsScenario(harnessScenario) && KasCableCheck.TowBarMode)
            craft = KasCableCheck.WriteTowBarPad(outDir);
        // Plan 2245: the orbit winch pair flies a probe core with a winch, started in orbit (run with -site orbit).
        // Plan 2249: with PERIAPSIS_KAS_STRUT=1 the orbit pair's craft carries the strut instead of the winch.
        if (KasCableCheck.IsScenario(harnessScenario) && KasCableCheck.OrbitMode)
            craft = KasCableCheck.StrutMode ? KasCableCheck.WriteOrbitStrutCraft(outDir) : KasCableCheck.WriteOrbitWinchCraft(outDir);
        // Plan 405: the science scenario flies a probe with a pod, goo and sensors on the pad (script pad) or a vehicle with a low seat (script eva).
        // Plan 1476, 1532: a script a mod head adds can fly a craft of its own (the dmagic script flies a pod with a magnetometer boom; it needs the modded copy as the install).
        if (ScienceCheck.IsScenario(harnessScenario) && ReadArg(args, "-craft") is null && Periapsis.Sim.Presentation.Mods.ModHeads.FindScienceScript(ReadArg(args, "-science-script")) is { WriteCraft: { } writeModCraft })
            craft = writeModCraft(outDir);
        else if (ScienceCheck.IsScenario(harnessScenario) && ReadArg(args, "-craft") is null)
            craft = ReadArg(args, "-science-script") is "eva" or "kits" or "construction" or "evamenu"
                ? System.IO.Path.Combine(roots.InstallRoot, "Ships", "SPH", "Aeris 4A.craft")
                : System.IO.Path.Combine(roots.InstallRoot, "Ships", "VAB", "Science Jr.craft");
        // Plan 459: the KAL scenario flies the Rotodyne, whose three KALs program rotor rpm and blade deploy angles.
        if (KalCheck.IsScenario(harnessScenario) && ReadArg(args, "-craft") is null)
            craft = System.IO.Path.Combine(roots.InstallRoot, "GameData", "SquadExpansion", "Serenity", "Ships", "SPH", "Kerbodyne Rotodyne.craft");
        _installRoot = roots.InstallRoot;
        Periapsis.Mod.ScanMap.Head.ScanMapStyles.InstallRoot ??= roots.InstallRoot; // plan 1443; plan 2030: the scan map mod's colour files
        _savesRoot = Request?.SavesRoot ?? SavesLocation.ResolveForCurrentOs(ReadArg(args, "-saves"));
        var savesFolder = new GameFolder(_savesRoot);
        // Plan 1443: the scan map's exports go to a ScanExport folder of the game being played (the saves root when no game is named).
        Periapsis.Mod.ScanMap.Head.ScanMapWindow.ExportFolder = () => ActiveGameSlug is { } exportSlug ? System.IO.Path.Combine(GameFolderOrOpen().GameDirectoryPath(exportSlug), "ScanExport") : System.IO.Path.Combine(_savesRoot, "ScanExport");
        var resumePoint = Request?.SavePointName;
        FlightSavePointContent? resumeContent = null;
        if (resumePoint is not null)
        {
            // Plan 420: the save point's files are read on a worker thread (the step waits for it).
            yield return new LoadStep(0.02, Txt.Get("#PERI_boot_reading_the_save"), 0.08);
            var readSlug = Request?.GameSlug;
            var readTask = readSlug is null ? System.Threading.Tasks.Task.FromResult<FlightSavePointContent?>(null)
                : System.Threading.Tasks.Task.Run(() => FlightSavePoint.Read(savesFolder, readSlug, resumePoint));
            while (!readTask.IsCompleted)
                yield return LoadStep.Wait;
            resumeContent = readTask.GetAwaiter().GetResult();
            if (resumeContent is null)
            {
                Leave(Txt.Get("#PERI_boot_resume_unreadable", Request?.GameSlug + "/" + resumePoint));
                yield break;
            }
        }
        // Plan 273: a new game enters the space-centre hub with no vessel; a save that holds none does too.
        var spaceCentre = Request?.SpaceCentre == true;
        var startInHub = spaceCentre;
        var site = (ReadArg(args, "-site") ?? (ReadArg(args, "-craft") is null ? HarnessDefaults.For(harnessScenario)?.Site : null) ?? "pad").ToLowerInvariant();
        // Plan 346: "island" starts on the island airfield's runway (a surface-object site, resolved once the install's objects are open).
        if (site != "pad" && site != "runway" && site != "orbit" && site != "island" && !SurfaceSiteArgs.ContainsKey(site))
        {
            GD.PushError($"-site must be 'pad', 'runway', 'orbit', 'island' or a launch site name ({string.Join(", ", SurfaceSiteArgs.Keys)}), got '{site}'.");
            GetTree().Quit(1);
            yield break;
        }
        _siteName = site;

        // Plan 420: the session (the install's data, the craft, the bodies) is built by the shared bootstrap on a worker thread; nothing in it touches the engine. The main thread draws the loading
        // screen meanwhile and, in the same time, does the setup that does not need the session.
        yield return new LoadStep(0.08, Txt.Get("#PERI_boot_loading_the_game_s_data"), 0.42);
        DemoFreePlaySession.ParallelStartup = !LoadingMode.Legacy && Request is not null;
        // Plan 1611 (ADR-020): part modules may come from mods' own DLLs. Plan 1781: on by default; the DLLs of the mods the player has enabled (none: nothing).
        // Plan 1815: -mod-log info (or PERIAPSIS_MOD_LOG=info) writes mods' Info lines to this log, each prefixed with the assembly that logged it.
        if (ReadArg(args, "-mod-log") is { } modLog)
            Periapsis.ModHost.Native.NativeModuleProvider.ModInfoLines = modLog.Trim().Equals("info", StringComparison.OrdinalIgnoreCase);
        // Plan 1920: a harness run's mods write into the run's overlay, never into the install it was given (Kopernicus's Logs folder included).
        // Plan 1925: the same protection is set earlier, before the start menu's provider (see the top of _Ready); this covers an install that came from content-root.json.
        if (harnessScenario is not null)
            Periapsis.ModHost.Native.NativeModuleProvider.ProtectHarnessInstall(roots.InstallRoot);
        var loadStepClock = System.Diagnostics.Stopwatch.StartNew(); // plan 2097: where the first step's time goes (this install call, the preload call, the session task)
        // Plan 2312: the start menu makes the provider first (BootFlow.InstallMenuModProvider); the flight takes it, or makes it here when there is none.
        if (Periapsis.Sim.World.ExternalModules.Provider is null && Periapsis.ModHost.Native.NativeModuleProvider.InstallIfEnabled(roots.InstallRoot, ModSelection.Loaded?.Folders) is { } nativeMods)
            ModHostLogs.Attach(nativeMods);
        // Plan 2238: the mods' DLLs load on a worker from here, while the session's bootstrap reads the planet pack's maps (which it waits for first).
        if (Periapsis.Sim.World.ExternalModules.Provider is Periapsis.ModHost.Native.NativeModuleProvider warmed)
            warmed.StartLoaderWarmUp();
        var installCallMs = loadStepClock.ElapsedMilliseconds;
        var sessionRequest = new FlightSessionRequest
            {
                InstallRoot = roots.InstallRoot,
                // Plans 1485 and 1494: the two physics tick rates, read once when the flight starts: -physics-hz sets both (a fixed rate), -physics-hz-high and
                // -physics-hz-low one each, for one run; else the settings file.
                PhysicsTickHighHz = ReadHz(args, "-physics-hz-high") ?? ReadHz(args, "-physics-hz") ?? SettingsOrOpen().PhysicsTickHighHz,
                PhysicsTickLowHz = ReadHz(args, "-physics-hz-low") ?? ReadHz(args, "-physics-hz") ?? SettingsOrOpen().PhysicsTickLowHz,
                LandingStopMarginMetres = SettingsOrOpen().Landing.StopMarginMetres, // plan 1551: the suicide-burn cue's margins
                LandingReactionSeconds = SettingsOrOpen().Landing.ReactionSeconds,
                CraftPath = craft,
                RequestRunway = site == "runway" && !spaceCentre,
                RunwayMarkers = site == "runway" && !spaceCentre ? EarlyRunwayMarkers(roots.InstallRoot) : null,
                // Plan 280: a harness may start at a chosen sun elevation (the gear lights scenario at night); a player's game never does.
                StartSunElevationDegrees = harnessScenario == Harness.GearLightsScenario ? -15.0
                    : double.TryParse(ReadArg(args, "-sun-elevation") ?? (harnessScenario == Harness.AtmosphereScenario ? AtmosphereCheck.DefaultSunElevationDegrees.ToString(CultureInfo.InvariantCulture) : null), NumberStyles.Float, CultureInfo.InvariantCulture, out var sunElevation) ? sunElevation : null,
                SpawnOnPad = (site == "pad" || site == "island" || SurfaceSiteArgs.ContainsKey(site)) && !spaceCentre,
                // Plan 1240: a harness may start in orbit of another body (-site orbit -orbit-body <id> -orbit-alt <m>), at a chosen universal time (-ut <s>); a player's game never does.
                AltitudeMetres = double.TryParse(harnessScenario is null ? null : ReadArg(args, "-orbit-alt"), NumberStyles.Float, CultureInfo.InvariantCulture, out var orbitAlt) && site == "orbit" ? orbitAlt
                    : PrecisionCheck.IsScenario(harnessScenario) ? 600_000.0 : 100_000.0,
                StartUniversalTimeOverride = harnessScenario is not null && double.TryParse(ReadArg(args, "-ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out var startUt) ? startUt : null,
                SpaceCentre = spaceCentre,
                Resume = resumeContent is not null,
                BodyId = harnessScenario is not null && site == "orbit" && int.TryParse(ReadArg(args, "-orbit-body"), out var orbitBody) ? orbitBody : FlightSessionBootstrap.HomeBodyId,
                // Plan 688: a real game spawns asteroids; a harness run does not, except the scenario about them (its counts would move otherwise).
                // (ExternalOpen.Stub is the flag of a scripted run: the hub and tracking scenarios reach this through the start menu with no harness scenario of their own.)
                SpawnSpaceObjects = (Request is not null && !ExternalOpen.Stub) || harnessScenario == VesselsCheck.AsteroidsScenario,
                // Plan 420: the install-wide reads are preloaded (while the menu was up) and run at once; PERIAPSIS_LOADING=off reads them one after another, as before.
                Data = LoadingMode.Legacy || Request is null ? null : BootstrapData.Preload(roots.InstallRoot),
                Log = msg => GD.Print(msg),
                Warn = msg => GD.PushWarning(msg),
            };
        var requestMs = loadStepClock.ElapsedMilliseconds;
        var createTask = System.Threading.Tasks.Task.Run(() => FlightSessionBootstrap.Create(sessionRequest));
        while (!createTask.IsCompleted)
            yield return LoadStep.Wait;
        GD.Print($"[Periapsis] load step 'Loading the game's data' (ms): native mod host install call {installCallMs}, request and data preload call {requestMs - installCallMs}, session task {loadStepClock.ElapsedMilliseconds - requestMs} (waiting frames included)");
        try
        {
            _boot = createTask.GetAwaiter().GetResult();
        }
        catch (StockBodiesLoadException ex)
        {
            GD.PushError($"Failed to load stock bodies: {ex.Message}");
            GetTree().Quit(1);
            yield break;
        }
        catch (Periapsis.Sim.Craft.CraftPartsMissingException ex)
        {
            // Plan 2293: a craft started directly (-craft) with a part the install does not hold is refused, as the original does; the message names the parts.
            GD.PushError($"[Periapsis.Godot] craft refused: {ex.Message}");
            GetTree().Quit(1);
            yield break;
        }
        yield return new LoadStep(0.45, resumeContent is not null ? Txt.Get("#PERI_boot_restoring_the_saved_flight") : Txt.Get("#PERI_boot_setting_up_the_game"), 0.5);
        {
            _session = _boot.Session;
            Harness.FixedStepSeconds = 1.0 / _session.PhysicsHighHz; // plans 1485, 1494: a harness frame is 1/high-rate seconds, one tick while the rate is high (and a third of one at 30 and 10 Hz)
            // (-no-blend draws the latest tick whole: the tick-smooth scenario's negative control.)
            _session.InterpolateRender = harnessScenario is null && !args.Contains("-no-blend"); // the player's flight draws between ticks (so do the quicksave and tick-smooth drivers, which run it); a harness frame is one tick
            _session.FlagNamePrompt = OpenFlagDialog;
            _session.RenameVesselPrompt = OpenRenameVesselDialog; // plan 756
            // Plan 391: the Δv rows refresh on a worker thread in the player's game (a scripted run reads exact values, unless PERIAPSIS_ASYNC_ANALYSIS=1 asks for the player's behaviour).
            _session.AsyncFlightAnalysis = harnessScenario is null || System.Environment.GetEnvironmentVariable("PERIAPSIS_ASYNC_ANALYSIS") == "1";
            // Plan 344: the game's mode decides whether lost crew are back at once (sandbox) or go missing (career, science).
            _session.GameMode = GameFolderOrOpen().ReadMode(ActiveGameSlug);
            // Plan 402: the game's difficulty options (respawn timer, heating, the revert and quicksave permissions).
            _session.Difficulty = GameFolderOrOpen().ReadDifficulty(ActiveGameSlug);
            // Plan 814: loading a quicksave or a named save puts the career state and the messages back as they were when it was written (the persistent save point is the running game, not a rewind).
            // Plan 850: a load from the pause menu or F9 rewinds for the newest autosave too; Continue keeps the current career files.
            if (resumeContent is not null && ActiveGameSlug is not null && resumePoint is not null && (resumePoint != GameFolder.PersistentName || Request?.RewindCareer == true))
                GameFolderOrOpen().RestoreSavePointCareer(ActiveGameSlug, resumePoint);
            // Plan 364: the game's messages are kept in its folder; the session posts into that one log.
            MessageStore.Use(ActiveGameSlug is null ? null : GameFolderOrOpen(), ActiveGameSlug);
            _session.UseMessageLog(MessageStore.Log);
            LoadModScenarios(); // plan 1620: the native mod layer's scenario modules (only with the layer on)
            // Plan 1391: the alarm clock is kept in the game's folder as well (alarms.cfg).
            // Plan 1808: every mod that has session hooks is given the game's folder (its own save files by name); the alarm clock reads its alarms.cfg here.
            Periapsis.Sim.Presentation.Mods.ModSessions.AttachAll(_session, new Periapsis.Sim.Presentation.Mods.ModGameFiles(ActiveGameSlug is null ? null : GameFolderOrOpen(), ActiveGameSlug));
            // Plan 1426: so is the vessel type filter the lists and maps share (vesseltypes.cfg).
            VesselTypeFilterStore.Use(ActiveGameSlug is null ? null : GameFolderOrOpen(), ActiveGameSlug);
            // Plan 406: so is the science ledger (the points and each subject's progress): read from the game's folder, written at every change.
            CareerFiles.Close();
            ScienceStore.Use(ActiveGameSlug is null ? null : GameFolderOrOpen(), ActiveGameSlug, _session.RealScienceLedger);
            // Plan 407: and the researched technologies (tech.cfg beside it; a game with none begins with the tree's start node).
            TechStore.Use(ActiveGameSlug is null ? null : GameFolderOrOpen(), ActiveGameSlug, _session.Tech, _session.TechTree);
            // Plan 408: hiring (the count, the applicant round and the price from the funds) goes through the same career.json.
            CrewCareerLink.Bind(_session, ActiveGameSlug);
            if (resumeContent is not null)
            {
                try
                {
                    // Plan 260/272: the resume steps and their order are FlightResume's, the same call the Unity host makes.
                    var resumed = FlightResume.Apply(_session, resumeContent.SfsText, _boot.PartCatalogue); // plan 663: a part the catalogue does not hold is left out and said so
                    foreach (var skipped in resumed.SkippedUnknownRef)
                        GD.PushWarning($"[Periapsis.Godot] resume: vessel skipped, unknown body reference: {skipped}");
                    GD.Print($"[Periapsis.Godot] resume: {resumed.VesselCount} vessel(s) at UT {resumed.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)} from {Request!.GameSlug}/{resumePoint}");
                    // Plan 1160: a loaded save has no revert to launch or to the building, whatever it was written with. Plan 2300: a save whose flight is locked keeps its
                    // record, so the options stay greyed out there as they were (every revert path refuses while the lock holds).
                    if (!_session.RevertLocked)
                        _session.ForgetRevert();
                    Restored = QuickSaveExpectation.Capture(_session);
                    // Plan 788: a game saved in the space centre resumes there, with whatever vessels it holds kept behind the hub.
                    // Plan 1511: and loading the running game (the persistent save, the autosaves) enters the space centre too; only a quicksave or a named save resumes its flight.
                    if (LoadDestination.Decide(resumePoint, resumeContent.SavedInSpaceCentre, resumed.HoldsNoVessel) == LoadScene.SpaceCentre)
                        startInHub = true;
                }
                catch (Exception ex)
                {
                    GD.PushError($"[Periapsis.Godot] resume failed: {ex.GetType().Name}: {ex.Message}");
                    Leave(Txt.Get("#PERI_boot_resume_failed", Request!.GameSlug + "/" + resumePoint, ex.Message));
                    yield break;
                }
            }
            // Plan 260: the same craft summary the Unity host logs, from sim (a hub has no craft to summarise).
            if (!startInHub)
            {
                foreach (var line in SessionDiagnostics.CraftSummaryLines(_session))
                    GD.Print(line);
            }
            GD.Print($"[Periapsis.Godot] install={roots.InstallRoot} craft={_boot.ResolvedCraftPath ?? "(probe)"} "
                + $"site={site} body={_boot.BodyId} UT={_session.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)}");
        }

        yield return new LoadStep(0.52, Txt.Get("#PERI_boot_building_the_world"), 0.60);
        void Log(string message) => GD.Print(message);
        var gameData = Path.Combine(roots.InstallRoot, "GameData");
        // Plan 350: the flags of the install and of the player's own folder; the agency flag is the game's (the save's, else game.json's).
        FlagLibrary.Configure(gameData, SavesLocation.UserFlagsFolder(_savesRoot), Log);
        if (string.IsNullOrWhiteSpace(_session.World.AgencyFlag))
            _session.AgencyFlag = GameFolderOrOpen().ReadFlag(ActiveGameSlug);
        var flagSession = _session;
        FlagLibrary.AgencyProvider = () => flagSession.AgencyFlag;

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.01f, 0.01f, 0.03f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.30f, 0.33f, 0.40f),
            AmbientLightEnergy = 1.0f,
        };
        AddChild(new WorldEnvironment { Environment = environment });
        // Plan 283: the background becomes the starfield and every body with air gets its shell; the sky numbers follow from the shared rules.
        _atmosphere = new AtmosphereNodes(environment);
        _bodies = new BodyNodes(this, roots.InstallRoot, _boot.ElevationCatalog?.Sampler, Log, _boot.ElevationCatalog?.Biomes);
        _bodies.BiomeDressing = _lookBiomes;
        _vessel = new VesselNodes(this, _boot.PartCatalogue, gameData, Log);
        // Plan 348: a flight with crew reads the figure prefabs and decodes their suit textures in the background, so going outside is not a seconds-long frame.
        if (_session is not null)
        {
            var sexes = new List<bool>();
            foreach (var names in _session.PrimaryCrew.Values)
                foreach (var name in names)
                    sexes.Add(_session.Roster.Find(name)?.Female == true);
            if (System.Environment.GetEnvironmentVariable("PERIAPSIS_CREW_FEMALE") == "1")
                sexes.Add(true);
            // Plan 367: both sexes, whoever is aboard now: a hub has no crew yet, and the craft launched from it brings people of either (asking again for what the menu already asked reads nothing twice).
            sexes.Add(false);
            sexes.Add(true);
            CrewFigureLibrary.PrefetchEarly(Periapsis.Data.Content.InstallLayout.DataDirectory(roots.InstallRoot), sexes, Log);
        }
        // Plan 315: the engine, air and staging sound; a harness run reads the settings file only when the flow opened one (never the player's own).
        _sound = new FlightSound(roots.InstallRoot, Settings, Log);
        AddChild(_sound);
        UiKit.Clicked = _sound.PlayUiClick;
        // Plan 399: the hub's and the editor's music, under its own volume.
        _music = new MusicPlayer(roots.InstallRoot, Settings, Log);
        AddChild(_music);
        _vessel.CrewRole = PrimaryCrewRole;
        _vessel.CrewFemale = () => CrewFemaleOf(DemoFreePlaySession.PrimaryVesselIndex);
        _vessel.CrewSlim = () => CrewSlimOf(DemoFreePlaySession.PrimaryVesselIndex);
        _vessel.CrewMotion = () => _session?.CrewMotionOf(DemoFreePlaySession.PrimaryVesselIndex) ?? Periapsis.Sim.Presentation.CrewMotion.Standing;
        // Plan 286: the other vessels of the flight, and the force-vector overlay on the controlled one.
        _others = new OtherVesselNodes(this, _vessel) { CrewRole = CrewRoleOf, CrewFemale = CrewFemaleOf, CrewSlim = CrewSlimOf, CrewMotion = i => _session?.CrewMotionOf(i) ?? Periapsis.Sim.Presentation.CrewMotion.Standing, ThrottleOf = i => _session?.OtherVesselThrottle(i) ?? 0.0 };
        _sound.Others = _others;
        _forces = new ForceOverlayNodes(_vessel.Root);
        _flags = new FlagNodes(this)
        {
            PlaqueOf = index => index >= 0 && index < _session!.World.Vessels.Count ? _session.World.Vessels[index].PlaqueText : null,
            // Plan 1561: the install's flag, its deployment clip played from the moment of planting, and what the flag part says about its own deployment.
            PlantAgeOf = index => _session?.FlagPlantAgeSeconds(index),
            Site = _boot.PartCatalogue is { } flagCatalogue ? Periapsis.Data.Parts.FlagSiteData.Read(flagCatalogue) : null,
        };
        FlagFigures.Prefetch(Periapsis.Data.Content.InstallLayout.DataDirectory(roots.InstallRoot), Log);
        _asteroids = new AsteroidNodes(this, () => _bodies?.SharedCatalog, Log); // plan 688
        _comets = new CometNodes(this); // plan 799
        _vessel.HeldRockBuilder = _asteroids.BuildHeld; // plan 697: a held asteroid is a part with no model file
        _evaChute = new EvaChuteNodes(this);
        _ground = new PadGround(this);
        // Plan 264: the clamp towers unfold against the drawn facility surfaces, along the pad's radial up.
        _vessel.GroundProbe = (origin, direction) =>
            _siteNodes is { } site && site.TryRayCast(origin, direction, out var hit, out _) ? hit : null;
        _vessel.UpProvider = SiteUp;
        _vessel.PlumeGroundProbe = CollisionGroundBelow;
        yield return new LoadStep(0.60, Txt.Get("#PERI_boot_opening_the_space_centre_files"), 0.66);
        try
        {
            // No facility data in the install (or one that does not parse): the flat PadGround plane stays.
            _facilitySource = FacilitySiteSource.Open(roots.InstallRoot);
            // Plan 2332 (slice O): the objects a planet pack's template removes (the realism home body's Earth template) are left out of the source.
            var removalBodies = _session?.World.Bodies;
            _surfaceSource = SurfaceObjectSource.Open(roots.InstallRoot,
                r => removalBodies is null || !SurfaceObjectRemovals.IsRemoved(r, removalBodies.FirstOrDefault(b => b.Id == r.BodyId)));
            // Plan 346: a run that starts at a surface-object launch site puts its craft there now that the install's objects are open.
            if (SurfaceSiteArg(_siteName) is { } startSite && _session is not null && !string.IsNullOrEmpty(craft))
            {
                var spawn = _session.TrySpawnCraftAtSite(craft, _boot.PartCatalogue, _boot.ResourceDensities, startSite, ResolveSurfaceSite(startSite));
                GD.Print($"[Periapsis.Godot] start at {startSite}: {(spawn.Spawned ? "spawned" : "FAILED")}, site {spawn.Site}");
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Periapsis.Godot] facility data failed to open ({ex.GetType().Name}: {ex.Message}); flat pad plane only");
        }
        // Plan 417: the buildings' levels (career: each its own, from career.json; elsewhere the game's one tier) and their prices from the install.
        CreateFacilityLevels(ReadArg(args, "-facility-limits"));
        _sun = new SunLight(this);
        if (_bodies is not null)
            _bodies.SunDirection = () => _sun?.DirectionToSun;
        _camera = new OrbitCamera();
        AddChild(_camera);
        // Plan 333: the camera stays above the terrain and in front of buildings, in flight and in the hub.
        _cameraCollision = new CameraCollision(
            () => _bodies?.NodeFor(CollisionBodyId),
            () => _session?.World.Bodies.FirstOrDefault(b => b.Id == CollisionBodyId),
            () => _boot?.ElevationCatalog?.Sampler,
            // The space centre's buildings stand on the launch body only.
            () => CollisionBodyId == _boot!.BodyId ? _siteNodes : null,
            () => _hubActive);
        _camera.Constrain = _cameraCollision.Constrain;
        // Plan 709: the camera may go under the sea; under it the scene is tinted and fogged by distance.
        _underwater = new UnderwaterView(world => Periapsis.Data.Geometry.TerrainDisplayRule.IsOceanBody(CollisionBodyId) ? _cameraCollision.HeightAboveSea(world) : null);
        _camera.AddChild(_underwater);
        // Plan 272: a resumed flight frames the craft as it was saved (distance and pitch; the yaw zero is each head's own).
        if (resumeContent?.Camera is { } savedCamera)
        {
            _camera.Distance = savedCamera.OrbitMetres;
            _camera.PitchDegrees = savedCamera.Pitch;
            _camera.YawDegrees = savedCamera.Yaw;
        }
        // Plan 363: the movable windows of this game keep their places in its folder.
        WindowLayoutStore.Use(ActiveGameSlug is null ? null : GameFolderOrOpen(), ActiveGameSlug);
        yield return new LoadStep(0.66, Txt.Get("#PERI_boot_building_the_flight_screens"), 0.80);
        InjectLoadFault();
        // The nullable analysis forgets what a field holds after a yield return of this iterator; _session and _bodies were assigned above and are not reset (Debug.Assert is only a statement to the analysis).
        System.Diagnostics.Debug.Assert(_session is not null && _bodies is not null);
        DemoFreePlaySession flightSession = _session;
        _hud = new Hud(roots.InstallRoot, mode =>
        {
            if (_session is not null)
                _session.StabilityHoldMode = mode;
        }, Log, _bodies.SharedCatalog, rate => _input?.RequestWarp(rate), _session);
        AddChild(_hud);
        // Plan 2198: a mod's item icon (KIS's) in a flight window draws the part's picture, rendered by the flight's own renderer on the first need.
        var installGameData = Path.Combine(roots.InstallRoot, "GameData");
        // Plan 2274: the mod window layer is null when the HUD's build stopped before it (a failing mod panel, logged by the HUD). That is logged here and the
        // flight goes on without mod windows, instead of a null reference that failed the whole load.
        if (_hud.ExternalGui is { } externalGui)
        {
            externalGui.PartPictureMaker = () => _boot?.PartCatalogue is { } partCatalogue
                ? new PartPreviewRenderer(new EditorPartModels(partCatalogue, installGameData, message => GD.Print(message)))
                : null;
        }
        else
        {
            Log("[Periapsis.Godot] the mod window layer is missing from the HUD (its build stopped before it: see the error above); mod windows are off this flight");
        }
        // Plan 436: PERIAPSIS_NAVBALL_PREFS="<x 0..1>,<size>" sets the navball's place and size for a harness run (the settings sliders are the player's way).
        var navballEnv = System.Environment.GetEnvironmentVariable("PERIAPSIS_NAVBALL_PREFS")?.Split(',');
        if (navballEnv is { Length: 2 } && double.TryParse(navballEnv[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var envX)
            && double.TryParse(navballEnv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var envSize))
            _hud.NavballPrefs = () => (envX, envSize);
        else
            _hud.NavballPrefs = () => (SettingsOrOpen().NavballX, SettingsOrOpen().NavballSize);
        // Plan 1490: the ball's colour map follows Settings > Interface; PERIAPSIS_NAVBALL_STYLE=original|sharp forces one for a harness run.
        var navballStyleEnv = System.Environment.GetEnvironmentVariable("PERIAPSIS_NAVBALL_STYLE");
        _hud.NavballSharp = navballStyleEnv is "original" or "sharp" ? () => navballStyleEnv == "sharp" : () => SettingsOrOpen().NavballSharp;
        _hud.ApplyNavballPrefs();
        // Plan 386: the box above the navball (radar altitude, sea level or heading) is remembered in the settings.
        if (_hud.Navball is { } headingNavball)
        {
            headingNavball.HeadingMode = Periapsis.Sim.Presentation.HudText.HeadingBoxModeFromNumber(SettingsOrOpen().Graphics.HeadingBoxMode);
            // Plan 671: a harness picture of a mode (PERIAPSIS_HEADING_BOX=3 for the g mode) without a click.
            if (int.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_HEADING_BOX"), out var forcedBox))
                headingNavball.HeadingMode = Periapsis.Sim.Presentation.HudText.HeadingBoxModeFromNumber(forcedBox);
            headingNavball.ModeCycleRequested += () => _session?.CycleViewMode(); // plan 1515
            headingNavball.HeadingModeChanged += mode => SettingsOrOpen().SetGraphics(SettingsOrOpen().Graphics.WithHeadingBoxMode((int)mode));
        }
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_HUD") == "off") _hud.Visible = false; // plan 287: a clean screenshot of the scene
        _input = new FlightInput(_session, Log, SettingsOrOpen().Bindings()) { Message = text => _hud?.Messages?.Show(text), FineLowThrottle = () => SettingsOrOpen().FineLowThrottle };
        _input.SwapRollYaw = () => PlaneLayoutActive();
        _input.ForceOverlayToggle = ToggleForceOverlay;
        _input.CameraKeysBlocked = () => _map is { Active: true };
        _input.CameraUp = () => _camera is { } camUp ? new Periapsis.Sim.Math.Vec3(camUp.GlobalBasis.Y.X, -camUp.GlobalBasis.Y.Z, camUp.GlobalBasis.Y.Y) : null;
        // Plan 575: a person going outside faces where the camera looks. Godot world axes are the sim's inertial axes under the plain map (docs/23 §1), so the way back is (x, -z, y).
        _input.CameraForward = () => _camera is { } cam ? new Periapsis.Sim.Math.Vec3(-cam.GlobalBasis.Z.X, cam.GlobalBasis.Z.Z, -cam.GlobalBasis.Z.Y) : null;
        // Plan 403: the first-person view (C): built only when first stepped into, the interiors freed on stepping out.
        _iva = new Iva.IvaView(_session, _vessel, _camera, () => _hud.CrewMoodNow, roots.InstallRoot, Log)
        {
            // Plan 1536: the room's navballs are drawn with the flight navball's own face.
            NavballAssets = () => _hud?.Navball?.Assets,
            NavballSharp = () => _hud?.Navball?.Sharp ?? true,
        };
        AddChild(_iva);
        if (_sound is not null)
            _sound.CockpitProbe = () => _iva is { Active: true };
        _input.CycleIva = () => _iva.Cycle();
        // Plan 286: the vessels tool says a refusal in the flight messages.
        if (_hud.Vessels is { } vesselsPanel)
            vesselsPanel.Message = text => _hud.Messages?.Show(text);
        // Plan 285: the crew panel names the go-outside key from the bindings, and says a refusal in the flight messages.
        // Plan 323: the key's cap on the player's own layout (the position's label), not the US name of the position.
        _hud.GoOutsideKeyName = () => _input.Bindings.Label("crew.go_outside");
        _hud.TakeControlKeyName = () => _input.Bindings.Label("crew.take_control");
        _hud.BoardKeyName = () => _input.Bindings.Label("crew.board");
        if (_hud.Crew is { } crewPanel)
            crewPanel.Message = text => _hud.Messages?.Show(text);
        // Plan 362: the figures, materials, portraits and shaders the Crew window and the EVA press need are built a few milliseconds a frame once the background prefetch is done.
        // Plan 367: it starts in the hub too (the figures of both sexes, whoever flies), and a launch asks it for the crew's tiles (StartCrewTiles).
        CrewFigureLibrary.NonBlocking = false;
        if (_session is not null && System.Environment.GetEnvironmentVariable("PERIAPSIS_CREW_WARMUP") != "off")
        {
            CrewFigureLibrary.NonBlocking = true;
            _crewWarmup = new CrewWarmup(Periapsis.Data.Content.InstallLayout.DataDirectory(roots.InstallRoot), new[] { false, true }, () => _hubActive ? null : _hud?.Crew, Log);
            AddChild(_crewWarmup);
        }
        // Plan 268: a click on a part opens its window; the hover glows. The picker sits after the HUD so a UI control under the cursor wins.
        _picker = new PartPicker(_camera, _vessel);
        AddChild(_picker);
        if (_hud.Windows is { } transferWindows)
            transferWindows.TransferMarksChanged += (vesselIndex, marks) =>
            {
                if (vesselIndex == DemoFreePlaySession.PrimaryVesselIndex)
                    _vessel.TransferMarks = marks;
            };
        _picker.Clicked += (_, partId, position, _) => _hud?.Windows?.HandleWorldClick(DemoFreePlaySession.PrimaryVesselIndex, partId, position);
        // Plan 323: a click on a part of another craft (the one a person left behind) opens that part's window too: its Board button.
        _picker.OtherVessels = () => _others?.Drawn ?? System.Array.Empty<(int, VesselNodes)>();
        // Plan 416: a right click on another craft's part opens the vessel's popup (Set as target, Switch to vessel); a left click is the part window as before.
        _picker.OtherClicked += (vessel, partId, position, right) =>
        {
            // Plan 575 (owner): with a person outside controlled, a right click on a craft's part opens that part's window too, with the EVA actions (take data, run, reset, repair).
            if (right && flightSession.PrimaryKind !=Periapsis.Sim.World.VesselKind.Eva)
            {
                _hud?.Windows?.HandleWorldClick(vessel, null, position);
                _hud?.OpenVesselMenu(vessel, position, partId); // plan 1350: a docking port is offered as the target itself
            }
            else
            {
                _hud?.TargetPopup?.Close();
                _hud?.Windows?.HandleWorldClick(vessel, partId, position);
            }
        };
        // Plan 269: the map view (M). While it is shown the flight camera, the part picker and the part windows step aside.
        _map = new Map.MapView(flightSession, _bodies, Log);
        AddChild(_map);
        // Plan 429: which network links the map draws is a setting of the player (the shared settings file, the Godot head's section).
        _map.TopBandBottom = () => _hud?.CareerBarBottom ?? 0f;
        // Plan 1482: the map's caption stands right of the hold-button column.
        _map.CaptionLeftEdge = () => _hud?.Readouts?.HoldPanel is { Visible: true } hold ? (float)(hold.GlobalPosition.X + hold.Size.X) : 0f;
        // Plan 689: the rail's Overlays tool lists what the map registered.
        if (_hud.Overlays is { } overlaysPanel)
            overlaysPanel.Source = _map.Overlays;
        // Plan 1618: the structural load overlay of the flight view (parts tinted by their joint's load) with the q and g readout as its detail line.
        _map.Overlays.Register(new Ui.OverlayEntry
        {
            Id = StressOverlayId,
            Group = Periapsis.Data.Localization.OwnText.Get("#PERI_ovl_group_flight"),
            Label = Periapsis.Data.Localization.OwnText.Get("#PERI_ovl_stress"),
            Available = () => _map is not { Active: true } && flightSession.StructuralStrength > 0,
            IsOn = () => _stressOverlayOn,
            Toggle = () => _stressOverlayOn = !_stressOverlayOn,
            Detail = () => Periapsis.Data.Localization.OwnText.Get("#PERI_ovl_stress_detail",
                flightSession.DynamicPressureKPa.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
                flightSession.FeltG.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                (flightSession.StressWorstRatio * 100.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture)),
        });
        if (Settings is { } mapSettings)
        {
            _map.NetworkMode = mapSettings.NetworkOverlayMode;
            _map.NetworkModeChanged += mode => mapSettings.SetNetworkOverlayMode(mode);
        }
        _map.ActiveChanged += shown =>
        {
            _camera.InputEnabled = !shown;
            _picker.Enabled = !shown;
            _hud.SetMapMode(shown);
            SupplyModGameState(shown); // plan 1625
            if (!shown)
            {
                _camera.MakeCurrent();
                ModelEmitterNodes.ClearStopped(GetTree()); // plan 1554: particles frozen behind the map would play out their life now
            }
        };
        // Plan 270: a node placed by a click on an orbit line opens the manoeuvre panel (as the Unity gizmo appears with a selection).
        _map.NodePlaced += () => _hud.ShowManoeuvre(true);
        // Plan 384: Warp here in the path menu of the map.
        _map.WarpRequested += ut => _input?.WarpToUt(ut);
        // Plan 272: F5 and F9, and the quicksave scenario that presses them.
        _quick = new QuickSave(
            savesFolder, Request?.GameSlug, () => _session,
            () => _camera is { } camera ? new FlightCameraPose(camera.Distance, (float)camera.PitchDegrees, (float)camera.YawDegrees) : null,
            text => _hud?.Messages?.Show(text), (slug, point) => RequestEnter(slug, point), Log)
        {
            // Plan 402: F5 and F9 follow the game's difficulty.
            Difficulty = () => _session!.Difficulty,
            // Plan 788: a game saved in the space centre resumes there.
            ModeName = () => _hubActive || _savingFromHub ? FlightSavePoint.SpaceCentreMode : FlightSavePoint.FlightMode,
            // Plan 649: the picture of the view (no interface) that the load screens show beside the save point.
            Thumbnail = (slug, point) => ThumbnailCapture.Request(this, savesFolder.SavePointThumbnailPath(slug, point)),
            // Plan 1704: every save records the mods loaded now as the game's list.
            LoadedMods = LoadedModsForSaves,
        };
        // Plan 850: a flight entered from a save point has that point as its last save (loading it again, untouched, loses nothing).
        if (resumeContent is not null)
            _quick.LastSavedUt = _session!.UniversalTime;
        // Plan 1647: a save of the game writes the native mod layer's scenario modules too (Boot.ModScenes.cs; nothing when the layer is off).
        _quick.Saved += () => SaveModScenarios(_quick.ActiveGame);
        _quick.Autosaved += _ => SaveModScenarios(_quick.ActiveGame);
        // Plan 273: the hub, the flight menu, the settings and the bindings the input reads.
        yield return new LoadStep(0.80, Txt.Get("#PERI_boot_building_the_space_centre"), 0.88);
        // As after the yield above: _session, _hud and _camera were assigned before it and are not reset.
        System.Diagnostics.Debug.Assert(_session is not null && _hud is not null && _camera is not null);
        BuildHub();
        // Plan 283: a harness run may force the sun's shadows on (the frame cost with shadows in flight); a player's setting is never changed.
        if (string.Equals(ReadArg(args, "-shadows"), "on", StringComparison.OrdinalIgnoreCase))
            _sun.Shadows = true;
        // Plan 356: -shadow-level 0..3 applies a graphics shadow profile (the player's default is Low: 2 cascades, 1024 texels) to a harness run.
        if (ReadArg(args, "-shadow-level") is { } shadowLevel && int.TryParse(shadowLevel, out var shadowLevelValue))
            _sun.SetShadowQuality(shadowLevelValue);
        // Plan 359: -shadow-distance <m> sets the shadow distance of a harness run.
        if (ReadArg(args, "-shadow-distance") is { } shadowDistance && double.TryParse(shadowDistance, NumberStyles.Float, CultureInfo.InvariantCulture, out var shadowDistanceValue))
            _sun.ShadowDistance = shadowDistanceValue;
        if (!string.IsNullOrEmpty(harnessScenario))
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        if (quickScenario)
        {
            var autosaveRun = ReadArg(args, "-quicksave-autosave") == "1";
            // Plan 310: the autosave variant writes games, so it never runs against the player's own saves.
            if (autosaveRun && ReadArg(args, "-saves") is null)
            {
                GD.PushError("-quicksave-autosave 1 needs -saves <temp dir>: it never runs against the player's own games.");
                GetTree().Quit(1);
                yield break;
            }
            if (autosaveRun && ReadArg(args, "-autosave-interval") is { } interval
                && double.TryParse(interval, NumberStyles.Float, CultureInfo.InvariantCulture, out var intervalSeconds))
                _quick.AutosavePolicy.IntervalSeconds = intervalSeconds;
            _quickCheck = new QuickSaveCheck(_session, _quick, Request?.Expectation, outDir, SaveShot, () => GetTree().Quit(_quickCheck!.Failed ? 1 : 0), Log,
                idle: autosaveRun || ReadArg(args, "-quicksave-idle") == "1", autosave: autosaveRun);
        }
        if (tickSmoothScenario)
            _tickSmooth = new TickSmoothCheck(_session, outDir, SaveShot, () => GetTree().Quit(_tickSmooth!.Failed ? 1 : 0), Log);
        if (physicsRateScenario)
            _rateCheck = new PhysicsRateCheck(_session, outDir, ReadArg(args, "-rate-script") ?? "launch",
                double.TryParse(ReadArg(args, "-rate-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rateSeconds) ? rateSeconds : 16.0,
                SaveShot, () => GetTree().Quit(_rateCheck!.Failed ? 1 : 0), Log);
        if (_rateCheck is not null && ReadArg(args, "-rate-script") == "star-node")
        {
            // Plan 1574: the craft on the star's orbit with a transfer node, the map open on it.
            var targetRank = int.TryParse(ReadArg(args, "-rate-target"), out var rank) ? rank : 0;
            var phasing = ReadArg(args, "-rate-phasing") == "1";
            _rateCheck.Setup = () =>
            {
                Log("[Periapsis.Godot] star-node: " + PhysicsRateCheck.PlaceOnStarOrbit(_session, targetRank, phasing));
                if (_map is { Active: false })
                    _map.Toggle();
            };
        }
        if (_rateCheck is not null && ReadArg(args, "-rate-script") == "chute-descent")
        {
            // Plan 2169: a pod falls from -rate-alt metres (default 2500) at -rate-down m/s (default 80) under its chute, with physics warp -rate-warp (default 5), over the pad (-rate-over here: over the orbit's own point): the cost of a warped descent.
            var descentAlt = double.TryParse(ReadArg(args, "-rate-alt"), NumberStyles.Float, CultureInfo.InvariantCulture, out var da) ? da : 2500.0;
            var descentDown = double.TryParse(ReadArg(args, "-rate-down"), NumberStyles.Float, CultureInfo.InvariantCulture, out var dd) ? dd : 80.0;
            var descentWarp = double.TryParse(ReadArg(args, "-rate-warp"), NumberStyles.Float, CultureInfo.InvariantCulture, out var dw) ? dw : 5.0;
            _rateCheck.Setup = () =>
            {
                Log("[Periapsis.Godot] chute-descent: " + PhysicsRateCheck.PlaceInDescent(_session, descentAlt, descentDown, ReadArg(args, "-rate-over") != "here"));
                _input.RequestWarp(descentWarp);
                Log("[Periapsis.Godot] chute-descent: warp in force " + _input.Warp.ToString(CultureInfo.InvariantCulture));
            };
        }
        if (_rateCheck is not null && ReadArg(args, "-rate-script") == "star-warp")
        {
            // Plan 1578: the craft on the star's orbit, relay craft around the home body, rails warp at -rate-warp (default 10000), the map open when -rate-map is 1.
            var relays = int.TryParse(ReadArg(args, "-rate-relays"), out var relayCount) ? relayCount : 4;
            var warpRate = double.TryParse(ReadArg(args, "-rate-warp"), NumberStyles.Float, CultureInfo.InvariantCulture, out var wr) ? wr : 10000.0;
            var openMap = ReadArg(args, "-rate-map") == "1";
            _rateCheck.Setup = () =>
            {
                Log("[Periapsis.Godot] star-warp: " + PhysicsRateCheck.PlaceOnStarOrbitWithRelays(_session, relays));
                _input.RequestWarp(warpRate);
                Log("[Periapsis.Godot] star-warp: warp in force " + _input.Warp.ToString(CultureInfo.InvariantCulture));
                if (openMap && _map is { Active: false })
                    _map.Toggle();
            };
        }
        if (_rateCheck is not null && (ReadArg(args, "-rate-script") ?? "launch") == "launch" && ReadArg(args, "-rate-map") == "1")
        {
            // Plan 1722: the launch with the map open from the start (the suborbital flight seen in the map, the map's own cost).
            var launchSetup = _rateCheck.Setup;
            _rateCheck.Setup = () =>
            {
                launchSetup?.Invoke();
                if (_map is { Active: false })
                    _map.Toggle();
            };
        }
        if (_rateCheck is not null && (ReadArg(args, "-rate-script") ?? "launch") == "launch"
            && double.TryParse(ReadArg(args, "-rate-warp"), NumberStyles.Float, CultureInfo.InvariantCulture, out var launchWarp))
        {
            // Plan 1618: the launch script under physics warp (the stress pass's warp budget case).
            _rateCheck.Setup = () =>
            {
                _input.RequestWarp(launchWarp);
                Log("[Periapsis.Godot] launch: warp in force " + _input.Warp.ToString(CultureInfo.InvariantCulture));
            };
        }
        if (Request?.StartMessage is { } startMessage)
            _hud.Messages?.Show(startMessage);
        if (harnessScenario is Harness.GimbalScenario or Harness.WheelsScenario or Harness.PadIdleScenario)
            _partCheck = new PartStateCheck(harnessScenario, _vessel, () => _siteNodes, _session, SiteUp);
        if (harnessScenario is Harness.DeployScenario or Harness.ChuteScenario or Harness.LinkedScenario or Harness.VariantsScenario or Harness.HeatScenario)
            _animCheck = new AnimationCheck(harnessScenario, _vessel, _session, () => _radialUp, SaveShot, outDir, _hud);
        if (harnessScenario == Harness.PartWindowScenario)
            _partWindowCheck = new PartWindowCheck(_session, _hud, _picker, _camera, _vessel, () => _radialUp, () => _harness!.FinishNow(), SaveShot, outDir, Log, _input);
        if (ShadeRayCheck.IsScenario(harnessScenario))
            _shadeRayCheck = new ShadeRayCheck(_session, () => _vessel?.Root, _camera, () => _sun?.DirectionToSun ?? Vector3.Up,
                visible => { if (_hud is not null) _hud.Visible = visible; }, outDir, SaveShot, () => GetTree().Quit(_shadeRayCheck!.Failed ? 1 : 0), Log);
        if (harnessScenario == Harness.MessagesScenario)
            _messagesCheck = new MessagesCheck(_hud, _input, () => _harness!.FinishNow(), SaveShot, outDir);
        if (harnessScenario == Harness.HudLayoutScenario)
            _hudLayoutCheck = new HudLayoutCheck(_hud, () => _harness!.FinishNow(), SaveShot, outDir);
        if (harnessScenario == Harness.KerFlightDragScenario)
            _kerFlightDragCheck = new KerFlightDragCheck(() => _harness!.FinishNow(), SaveShot, outDir); // plan 2086
        if (harnessScenario == Harness.RailFitScenario)
            _railFitCheck =new RailFitCheck(_hud, _map, int.TryParse(ReadArg(args, "-rail-extra"), out var railExtra) ? railExtra : 0, () => _harness!.FinishNow(), SaveShot, outDir);
        if (harnessScenario == Harness.AscentScenario)
            _ascentCheck = new AscentCheck(_session, _hud, _input, () => _harness!.FinishNow(), SaveShot, outDir, Log,
                double.TryParse(ReadArg(args, "-ascent-apoapsis"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ascentApoapsis) ? ascentApoapsis : (double?)null,
                double.TryParse(ReadArg(args, "-ascent-horizon"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ascentHorizon) ? ascentHorizon : (double?)null);
        if (ScansatFlightCheck.IsScenario(harnessScenario))
            _scansatFlightCheck = new ScansatFlightCheck(Periapsis.Sim.World.ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider,
                owner => _hud?.Rail?.ExternalButtons.FirstOrDefault(b => b.Model.Owner.Contains(owner, StringComparison.Ordinal)).Button,
                outDir, SaveShot, Log, () => _harness!.FinishNow());
        if (LifeSupportFlightCheck.IsScenario(harnessScenario))
            _lifeSupportFlightCheck = new LifeSupportFlightCheck(Periapsis.Sim.World.ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider, _session,
                owner => _hud?.Rail?.ExternalButtons.FirstOrDefault(b => b.Model.Owner.Contains(owner, StringComparison.Ordinal)).Button,
                () => _hud?.Rail is null ? "no rail" : $"rail has {_hud.Rail.ExternalButtons.Count} external button(s): "
                    + string.Join(", ", _hud.Rail.ExternalButtons.Select(b => b.Model.Owner + (b.Button is null ? " (no button)" : ""))),
                outDir, SaveShot, Log, () => _harness!.FinishNow());
        if (KasCableCheck.IsScenario(harnessScenario))
            _kasCableCheck = new KasCableCheck(_session, _boot.PartCatalogue, _session.ResourceDensitiesKgPerUnit, outDir, SaveShot, Log,
                () => { if (_kasCableCheck?.Failed == true) GetTree().Quit(1); else _harness!.FinishNow(); }, // plan 2125: the EVA check's failed step is the exit code
                () => (_modRenders?.DrawnCount ?? -1, _modRenders?.Builds ?? -1), () => FrameKasCable())
            {
                Input = _input, Forwarder = ExternalInput, DrawnObjects = () => _modRenders?.DrawnInfo() ?? System.Array.Empty<(string, string?, bool, bool, double)>(),
                SavesFolder = new Periapsis.Sim.Save.GameFolder(_savesRoot), // plan 2254: PERIAPSIS_KAS_SAVE writes the run's own saves folder
            };
        if (harnessScenario == Harness.MapScenario)
            _mapCheck = new Map.MapCheck(_session, _map, _camera, () => _harness!.FinishNow(), SaveShot, outDir, Log)
            {
                // Plan 429: the network phase reads the HUD's signal indicator, the install's own words and the stored overlay mode.
                Hud = _hud, InstallRoot = roots.InstallRoot, StoredNetworkMode = () => Settings?.NetworkOverlayMode,
            };
        if (LandingCheck.IsScenario(harnessScenario))
            _landingCheck = new LandingCheck(_session, _map!, _hud, () => SettingsOrOpen().Graphics.HeadingBoxMode, () => _harness!.FinishNow(), SaveShot, outDir);
        if (harnessScenario == Harness.ManoeuvreScenario)
            _manoeuvreCheck = new Map.ManoeuvreCheck(_session, _map, _hud, _input, () => _harness!.FinishNow(), SaveShot, outDir, Log);
        if (harnessScenario == Harness.NavballScenario)
            _navCheck = new NavballCheck(_session, _hud, site, () => _harness!.FinishNow(), outDir);
        if (harnessScenario == Harness.StagingScenario)
            _stagingCheck = new StagingCheck(_session, _hud, () => _harness!.FinishNow(), SaveShot, outDir);
        if (harnessScenario == Harness.WarpScenario)
            _warpCheck = new WarpCheck(_session, _hud, _input, site, () => _harness!.FinishNow(), SaveShot, outDir, descent: ReadArg(args, "-warp-descent") is not null, health: args.Contains("-tick-health"));
        if (harnessScenario == Harness.ResourcesScenario)
            _resourcesCheck = new ResourcesCheck(_session, _hud, () => _harness!.FinishNow(), SaveShot, outDir);
        // Plan 277: engine plumes read the throttle, the air and the ground; smoke and RCS puffs have nodes of their own.
        _vessel.ThrottleProvider = () => _session.CurrentControls.Throttle;
        _vessel.AmbientPressureProvider = () => _session.PrimaryAmbientPressureAtm;
        _vessel.RadarAltitudeProvider = () => _session.TryGetPrimaryAltitudes(out var radar, out _) ? radar : double.PositiveInfinity;
        _vessel.RadialUpProvider = () => _radialUp;
        // Plan 411: a floating craft or swimmer bobs with the waves (drawn pose only).
        _vessel.FloatingProvider = () =>
        {
            if (!_session.IsSplashed || _bodies?.NodeFor(_session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.DominantBodyId) is not { } bodyNode)
                return (false, Vector3.Up, Vector3.Zero);
            return (true, _radialUp, bodyNode.ToLocal(_vessel!.Root.GlobalPosition));
        };
        // Plan 473: PERIAPSIS_FX_SHOTS (see FxShots) takes pictures of any flight scenario at chosen times, still and with the view turning, for the upscaler comparison.
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_FX_SHOTS") is { Length: > 0 } fxSpec && !string.IsNullOrEmpty(harness))
        {
            var fxMap = _map;
            AddChild(new FxShots(fxSpec, () => _harness?.SimSeconds ?? 0.0,
                yaw =>
                {
                    if (fxMap is { Active: true })
                        fxMap.Camera.Yaw += yaw * Math.PI / 180.0;
                    else if (_camera is not null)
                        _camera.YawDegrees += yaw;
                },
                (kind, a, b) =>
                {
                    if (kind == "cam" && _camera is not null)
                    {
                        _camera.Distance = double.Parse(a, CultureInfo.InvariantCulture);
                        var pitchYaw = b.Split('/');
                        _camera.PitchDegrees = double.Parse(pitchYaw[0], CultureInfo.InvariantCulture);
                        if (pitchYaw.Length > 1)
                            _camera.YawDegrees = double.Parse(pitchYaw[1], CultureInfo.InvariantCulture);
                    }
                    else if (kind == "mapcam" && fxMap is not null)
                    {
                        fxMap.Camera.OrbitMetres = double.Parse(a, CultureInfo.InvariantCulture);
                        fxMap.Camera.Pitch = double.Parse(b, CultureInfo.InvariantCulture);
                    }
                },
                SaveShot,
                key =>
                {
                    GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                    GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                },
                outDir));
        }
        _smoke = new SmokeNodes();
        _jetTrails = new JetTrailNodes();
        _machFx = new MachFxNodes();
        _plasmaFx = new PlasmaFxNodes();
        _flowProfile = new CraftFlowProfile();
        _aeroFxScene = harnessScenario is not null ? AeroFxScene.FromEnvironment(_session!) : null;
        // Plan 646 harness: a picture of the air effects without the HUD over it.
        if (_aeroFxScene is not null && _hud is not null && System.Environment.GetEnvironmentVariable("PERIAPSIS_AEROFX_HIDE_HUD") == "1")
            _hud.Visible = false;
        // Plan 694: the plume fit pictures (PERIAPSIS_PLUME_FIT=1) are taken without the HUD over the engine.
        if (harnessScenario is not null && _hud is not null && System.Environment.GetEnvironmentVariable("PERIAPSIS_PLUME_FIT") == "1")
            _hud.Visible = false;
        _rcsPuffs = new RcsPuffNodes();
        // Plan 1444: an RCS block whose effects name a model of its own (a modded one) draws that model's particles.
        var rcsCatalogue = _boot.PartCatalogue;
        var rcsEntries = new Dictionary<string, IReadOnlyList<Periapsis.Sim.Presentation.ModelEmitterEntry>>();
        _rcsPuffs.GameDataDirectory = _vessel.GameDataDirectory;
        _rcsPuffs.ModelEntriesOf = name =>
        {
            if (!rcsEntries.TryGetValue(name, out var entries))
            {
                Periapsis.Data.Parts.PartDefinition? definition = null;
                rcsCatalogue?.TryGet(name, out definition);
                entries =Periapsis.Sim.Presentation.ModelEmitterEffects.ForRcs(definition);
                rcsEntries[name] = entries;
            }
            return entries;
        };
        _rcsPuffs.AttachTo(this);
        _destruction = new DestructionEffects(Log);
        _destruction.AttachTo(this);
        // The `_hud is not null` tests above leave the analysis unsure of _hud again; it was assigned before the yield above and is not reset.
        System.Diagnostics.Debug.Assert(_hud is not null);
        if (EffectsCheck.IsEffectsScenario(harnessScenario))
            _effectsCheck =new EffectsCheck(harnessScenario!, _session, _vessel, _smoke, _rcsPuffs, _hud, _input, _camera, () => _harness!.FinishNow(), SaveShot, outDir, Log);
        // Plan 278: the handedness views.
        if (MirrorParityCheck.IsScenario(harnessScenario))
            _mirrorCheck = new MirrorParityCheck(_session, _vessel, _camera, () => _siteNodes, () => _radialUp, this, roots.InstallRoot, ReadArg(args, "-parity-ref"), ReadArg(args, "-mp-views"),
                SaveShot, () => _harness!.FinishNow(), outDir, Log);
        if (EvaCheck.IsScenario(harnessScenario))
            _evaCheck = new EvaCheck(_session, _vessel, _flags!, _evaChute!, _input, _camera, _hud, () => _bodies?.NodeFor(_session.PadBodyId), site == "orbit" ? "orbit" : (ReadArg(args, "-eva-script") ?? "ground"), () => _harness!.FinishNow(), SaveShot, outDir, Log) { FlagDialog = () => _flagDialog };
        if (ScienceCheck.IsScenario(harnessScenario))
        {
            _scienceCheck = new ScienceCheck(_session, _hud, _input, () => _harness!.FinishNow(), SaveShot, outDir, Log, ReadArg(args, "-science-script") ?? "pad");
            _scienceCheck.UseVesselNodes(_vessel!);
            _scienceCheck.SaveGame = () => _quick?.Save() == true; // plan 1647: F5's save, for a script that checks a second launch
            _scienceCheck.UseOtherNodes(i => _others?.NodesFor(i));
            _scienceCheck.UseSoundShots(() => _sound?.ShotsWithClip("repairKit_repair") ?? 0);
        }
        if (KalCheck.IsScenario(harnessScenario))
            _kalCheck = new KalCheck(_session, _hud, () => _harness!.FinishNow(), SaveShot, outDir, Log);
        if (_evaCheck is not null && _picker is not null)
            _evaCheck.SetCollideSources(i => _others?.NodesFor(i), _picker);
        if (VesselsCheck.IsScenario(harnessScenario))
            // Plan 453: the spawn fixture needs a path that exists as given; -craft and the plan 452 defaults are install-relative.
            _vesselsCheck = new VesselsCheck(harnessScenario!, this, System.IO.Path.IsPathRooted(craft) ? craft : System.IO.Path.Combine(roots.InstallRoot, craft),() => _harness!.FinishNow(), SaveShot, outDir, Log);
        if (TurnCheck.IsScenario(harnessScenario))
            _turnCheck = new TurnCheck(_session, _vessel, _input, SaveShot, outDir);
        if (AeroStressCheck.IsScenario(harnessScenario))
            _aeroStressCheck = new AeroStressCheck(_session, SaveShot, outDir);
        if (WreckCheck.IsScenario(harnessScenario))
            _wreckCheck = new WreckCheck(_session, _input, () => _report is not null, CloseFlightReport);
        if (CrashCheck.IsScenario(harnessScenario))
            _crashCheck = new CrashCheck(_session,
                CrashOptions.For(ReadArg(args, "-scenario"), ParseDouble(ReadArg(args, "-crash-speed"), double.NaN), ParseDouble(ReadArg(args, "-crash-descent"), double.NaN), ReadArg(args, "-crash-gear") == "up"),
                SaveShot, outDir, () => _harness!.FinishNow());
        if (RoverTerrainCheck.IsScenario(harnessScenario))
            _roverTerrainCheck = new RoverTerrainCheck(_session, () => _bodies, _boot.ElevationCatalog?.Sampler, _input, () => _camera?.GlobalPosition ?? Vector3.Zero,
                (body, latitude, longitude) => AfterDebugPlacement(_session.DebugLandOnSurface(body, latitude, longitude, out var placeMessage), placeMessage).Ok,
                ReadArg(args, "-rt-body") ?? "moon", ParseDouble(ReadArg(args, "-rt-lat"), 10.0), ParseDouble(ReadArg(args, "-rt-lon"), 20.0), ReadArg(args, "-rt-board") == "1", ReadArg(args, "-rt-left"));
        if (SurfaceCheck.IsScenario(harnessScenario))
            _surfaceCheck = new SurfaceCheck(_session, _vessel, _camera, SaveShot, outDir, ReadArg(args, "-surfaces-fault"));
        if (GimbalSenseCheck.IsScenario(harnessScenario))
            _gimbalSenseCheck = new GimbalSenseCheck(_session, _vessel, SaveShot, outDir);
        if (FuelFlowCheck.IsScenario(harnessScenario))
            _fuelFlowCheck = new FuelFlowCheck(_session, () => _harness!.FinishNow());
        if (CheatsCheck.IsScenario(harnessScenario))
            _cheatsCheck = new CheatsCheck(_session, OpenDebug, () => _debugWindow, CloseDebug, () => _harness!.FinishNow(), SaveShot, outDir);
        if (TransferCheck.IsScenario(harnessScenario))
            _transferCheck = new TransferCheck(_session, _hud, _vessel, SaveShot, outDir, () => _harness!.FinishNow());
        if (GlowCheck.IsScenario(harnessScenario))
            _glowCheck = new GlowCheck(_session, _vessel, _camera, SaveShot, outDir);
        if (MapPlumeCheck.IsScenario(harnessScenario))
            _mapPlumeCheck = new MapPlumeCheck(_session, _vessel, _map, orbit: site == "orbit", saveShot: SaveShot, shotDir: outDir);
        if (Periapsis.Sim.Presentation.Mods.ModHeads.FindScenario(harnessScenario) is { } modScenario)
            _modHeadCheck = modScenario.Create(new ModHarnessHost(_session, _vessel!, _camera, SaveShot, outDir));
        if (Iva.IvaCheck.IsScenario(harnessScenario))
            _ivaCheck = new Iva.IvaCheck(harnessScenario ?? "", roots.InstallRoot, Log, _session, _iva!, _input!, _hud!, _camera!, _vessel!, () => _harness!.FinishNow(), SaveShot, outDir);
        if (SoundCheck.IsScenario(harnessScenario))
            _soundCheck = new SoundCheck(_session, _sound!, _vessel, outDir, _music);
        if (PrecisionCheck.IsScenario(harnessScenario))
            _precisionCheck = new PrecisionCheck(_vessel, _camera!, _bodies!.NodeFor, _boot!.BodyId, _precisionMode, site, ReadArg(args, "-precision-readback") != "0",
                () => GetViewport().GetTexture().GetImage(), SaveShot, outDir);
        if (AsymmetricPhysicsCheck.IsScenario(harnessScenario))
            _asymPhysicsCheck = new AsymmetricPhysicsCheck(_session, _vessel, _input, SaveShot, outDir);
        // Plan 265: the session facts the part animations read.
        _vessel.SolarFacingBody = id => _session.GetSolarPanelFacingBody(DemoFreePlaySession.PrimaryVesselIndex, id);
        _vessel.LightOn = id => _session.IsLightOn(DemoFreePlaySession.PrimaryVesselIndex, id);
        // Plan 373: the part lights that are real lights are chosen by how bright they are from where the camera is, up to the graphics setting.
        _vessel.LightViewpoint = () => _camera?.GlobalPosition;
        _vessel.MaxActiveLights = SettingsOrOpen().Graphics.MaxActiveLights;
        _vessel.ModuleScalars = () =>
        {
            var scalars = _session.ModuleScalars; // plan 1556: read once (each read refreshed the RCS and spin scalars, with their dictionaries)
            return scalars.Count > 0 ? scalars : null; // plan 1440
        };
        // Plan 1447: a deployable engine's shroud runs as long as its model's clip (the models the head has built).
        _session.ClipLengthSeconds = (partName, clip) =>
        {
            if (_vessel.ModelExtractFor(partName) is not { } model)
                return null;
            foreach (var animation in model.Animations)
                if (animation.FindClip(clip) is { } found)
                    return found.Duration;
            return null;
        };
        // Plan 1487: both maps are built from the readouts, which change once per thermal step, not once per frame (the map of 600 parts was a dictionary and 25 KiB a frame).
        // They are rebuilt only when the session's readouts were written (its version) or the session is another one.
        (Periapsis.Sim.Presentation.DemoFreePlaySession? Session, int Version)? heatMapOf = null;
        System.Collections.Generic.Dictionary<string, double>? heatMap = null;
        _vessel.HeatRatios = () =>
        {
            var thermal = _session.ThermalReadouts;
            if (thermal.Count == 0)
                return null;
            if (heatMap is not null && heatMapOf is { } done && ReferenceEquals(done.Session, _session) && done.Version == _session.ThermalReadoutsVersion)
                return heatMap;
            // One dictionary for the life of the vessel hook, refilled (it is read within the frame it is handed out in, and by nobody after).
            var map = heatMap ??= new System.Collections.Generic.Dictionary<string, double>(thermal.Count, StringComparer.Ordinal);
            map.Clear();
            foreach (var readout in thermal)
            {
                if (readout.InstanceId is not null)
                    map[readout.InstanceId] = readout.Ratio;
            }
            heatMapOf = (_session, _session.ThermalReadoutsVersion);
            return map;
        };
        // Plan 448: the ablator left on each shield, for its char.
        (Periapsis.Sim.Presentation.DemoFreePlaySession? Session, int Version)? ablatorMapOf = null;
        System.Collections.Generic.Dictionary<string, double>? ablatorMap = null, ablatorMapStore = null;
        _vessel.AblatorFractions = () =>
        {
            if (ablatorMapOf is { } done && ReferenceEquals(done.Session, _session) && done.Version == _session.ThermalReadoutsVersion)
                return ablatorMap;
            var map = ablatorMapStore ??= new System.Collections.Generic.Dictionary<string, double>(StringComparer.Ordinal);
            map.Clear();
            foreach (var readout in _session.ThermalReadouts)
            {
                if (readout.InstanceId is not null && readout.HasAblator)
                    map[readout.InstanceId] = readout.AblatorFraction;
            }
            ablatorMap = map.Count > 0 ? map : null;
            ablatorMapOf = (_session, _session.ThermalReadoutsVersion);
            return ablatorMap;
        };
        if (harnessScenario is not null)
            _harness = new Harness(harnessScenario, _boot.Session, craft, outDir, Log, SurfaceSiteArg(site) is { } surfaceStart && surfaceStart.IsRunway() ? "runway" : site,
                ReadArg(args, "-settle") is { } settle && double.TryParse(settle, NumberStyles.Float, CultureInfo.InvariantCulture, out var settleSeconds)
                    ? settleSeconds : Harness.ContactsSettleSeconds);
        // Plan 1858: a run that ends without its report still writes the JSON, with the reason (HarnessGuard).
        if (_harness is not null)
            HarnessGuard.Arm(_harness.Scenario, _harness.OutputPath("json"));
        // Plan 1786: -frames N runs the scenario for N rendered frames (a long freeze check).
        if (_harness is not null && ReadArg(args, "-frames") is { } framesArg && int.TryParse(framesArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frameLimit))
            _harness.UseFrameLimit(frameLimit);
        if (_harness is not null)
            _harness.PivotReader = () => PivotCheck.Read(_vessel, _boot.Session); // plan 2088: the launch harness's pivot trace
        // Plan 279: a new flight's camera starts behind the craft (a resume keeps the saved pose; -cam-heading pins its own).
        _flightBearingPending = resumeContent?.Camera is null && _camHeadingDegrees is null && !startInHub;
        yield return new LoadStep(0.90, startInHub ? Txt.Get("#PERI_boot_entering_the_space_centre") : Txt.Get("#PERI_boot_starting_the_flight"), 0.97);
        // Plan 1657: the load before this one failed; the player is told why, in whichever scene this is.
        if (Request?.LoadError is { } loadError)
            _session.PostMessage(Periapsis.Sim.Messages.MessageCategory.General, Periapsis.Sim.Messages.MessageSeverity.Warning, Txt.Get("#PERI_boot_load_failed_title"), loadError, toast: true);
        if (startInHub)
        {
            // Plan 2098: the mods start a few to a frame under this screen (the hub's first frame comes after the load).
            foreach (var modStep in ModStartSteps(0.90, 0.07))
                yield return modStep;
            // Plan 2291: the hub's frame (EnterHub: the scene's first tick, the mods' Start pass, the hub's own set-up) runs in the advance after this step, so the
            // screen draws the words for it before the frame is spent. The main thread is blocked for that frame, so the screen keeps showing this step until it ends.
            yield return new LoadStep(0.97, Txt.Get("#PERI_boot_entering_the_space_centre"), 0.97);
            var enterClock = System.Diagnostics.Stopwatch.StartNew();
            EnterHub();
            if (enterClock.ElapsedMilliseconds >= 100)
                GD.Print($"[Periapsis] EnterHub took {enterClock.ElapsedMilliseconds} ms (one frame)");
            // Plan 328: a new game writes its persistent save as the hub opens, so it has a save point to load from the first moment.
            if (resumePoint is null && Request?.GameSlug is not null && _quick is not null)
                _quick.Autosave("new game");
        }
    }

    /// <summary>Plan 1858: a window close (the close button, a console close) during a harness run leaves the partial report before the quit.</summary>
    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
            HarnessGuard.Abort("window close request");
    }

    public override void _Process(double delta)
    {
        // Plan 2079: in a harness run an exception that escapes a frame is counted (the run fails when it repeats, HarnessRunGuard.RepeatLimit).
        try
        {
            ProcessFrame(delta);
        }
        catch (Exception ex) when (HarnessRunGuard.Active)
        {
            HarnessRunGuard.Exception(ex, "flight frame");
        }
    }

    private void ProcessFrame(double delta)
    {
        LoadTimeline.Tick();
        // Plan 420: nothing runs until the staged load has built the session, the nodes and the screens.
        if (!_loadComplete || _session is null) return;
        if (_watchReady)
            WatchReady(delta);
        if (_transitionWatch)
            WatchTransition(delta);
        if (_hubActive)
        {
            if (_trackingActive)
                RunTrackingFrame(delta);
            else
                RunHubFrame(delta);
            return;
        }
        if (_session.Frozen) return;
        if (_harness is not null)
        {
            RunHarnessFrame(delta);
            return;
        }
        if (_input is null) return;
        if (_quickCheck is not null)
        {
            RunQuickFrame(delta);
            return;
        }
        if (_pauseMenu is not null || _report is not null)
        {
            RunPausedFrame(delta);
            return;
        }
        if (_settingsWindow is null && !NamingDialogOpen)
            _quick?.Poll();

        _elapsed += delta;
        var frameStart = Time.GetTicksUsec();

        // Plan 273: while the settings window is open the keys belong to it (a rebinding is listening), so the flight keeps its last controls.
        // Plan 2288: a naming dialog holds the keyboard the same way (the original blocks all input while its Vessel properties box is open).
        if (_settingsWindow is null && !DebugTyping && !_loadingHold && !NamingDialogOpen)
        {
            if (_tickSmooth is { Done: false } smooth)
                _input.Apply(smooth.Keys(), delta);
            else if (_rateCheck is { Done: false } rateCheck)
                _input.Apply(rateCheck.Keys(), delta);
            else
                _input.Apply(delta);
            // Plan 1681: a harness pilot's stick and throttle replace the keys' (null when no script flies).
            if (ScriptedControls?.Invoke(_session) is { } scripted)
                _session.SetControls(scripted);
        }
        // Plan 2119 (slice 2): the keys and mouse of the player go to a mod that reads them (KIS's kerbal) for the physics tick this frame ends in; nothing happens without a claim.
        ExternalInput.Update(ExternalModules.Provider, _input.Claim, _input.Bindings, GetViewport(),
            blocked: _settingsWindow is not null || DebugTyping || _loadingHold || NamingDialogOpen || _hud?.ExternalGui?.Typing is not null || KeyBindings.TextInputHasFocus());
        ExternalInput.SendCamera(ExternalModules.Provider, _input.Claim, _camera, GetViewport());
        // Plan 2119 (slice 7): the poses of the person's figure's bones, so what the mod holds in the hand is where the player sees the hand.
        ExternalInput.SendBones(ExternalModules.Provider, _input.Claim, _vessel?.PrimaryCrewFigure);
        // Plan 2119 (slice 5): what the mod shows in the world (KIS's placement pointer) is drawn while it has the keyboard.
        if (_vessel is not null && (_externalObjects is not null || _input.Claim is not null))
        {
            _externalObjects ??= new ExternalWorldObjectNodes(this, _vessel);
            _externalObjects.Update(ExternalModules.Provider, _input.Claim is not null);
        }
        var warp = _input.Warp;
        try
        {
            if (!WaitingForSite(delta) && !_loadingHold)
            {
                // Plan 1485: the physics runs in fixed ticks, not in steps of the frame time. A frame that did not reach this line (a hold, the pause menu,
                // the hub, a settings window) leaves nothing owed: the accumulator starts empty after any gap.
                var processFrame = Engine.GetProcessFrames();
                if (processFrame != _lastStepProcessFrame + 1)
                    _session.ResetPhysicsClock();
                _lastStepProcessFrame = processFrame;
                int ticks;
                using (PerfLog.Begin("session-step"))
                    ticks = _session.StepFrame(delta, warp);
                if (PerfLog.Profiling)
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("physics.ticks-per-frame", ticks); // plan 1485: not milliseconds, the steps this frame ran
                if (ticks > 0)
                {
                    // Plan 1391: an alarm that fired (any vessel) kills the warp, sounds and is shown. Plan 1808: the warp kill is the core's; the sound and the window are the
                    // alarm clock's head, reached through the generic dispatch of the mods' requests.
                    if (_session.TakeWarpKillRequest())
                        _input.RequestWarp(1.0);
                    DispatchModRequests();
                }
                // Plan 310: the interval autosave counts real play time (not warped), into the active game only.
                _quick?.Tick(delta);
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            GD.PushWarning($"Session.Step skipped this frame: {ex.Message}");
        }

        // Plan 1485: the picture is the blend of the last two physics ticks (null on rails warp, where the current state is drawn).
        var frame = _session.CaptureFrame(blendAlpha: _session.RenderBlendAlpha);
        _tickSmooth?.Sample(delta, frame);
        _tickSmooth?.Tail();
        using (PerfLog.Begin("pose-nodes"))
            PoseNodes(frame, delta);
        using (PerfLog.Begin("effects"))
            UpdateEffects(delta, warp, paused: false);
        using (PerfLog.Begin("solar-rays")) // plan 1715: the debug window's toggle (nothing while off)
            UpdateSolarRays(delta);
        using (PerfLog.Begin("sound"))
            _sound?.Update(frame, _vessel!, _session, silent: warp > 1.0 + 1e-9);
        // Plan 504: the install's space ambience bed in a flight in vacuum (none in the air, where the wind plays).
        // Plan 617: each time the craft enters vacuum the next of the four space tracks plays.
        var flightAmbience = SoundRules.FlightAmbience(_session.PrimaryAmbientPressureAtm);
        var inSpace = flightAmbience == SoundRules.AmbienceContext.Space;
        if (inSpace && !_spaceAmbienceActive)
            _spaceAmbienceVariant++;
        _spaceAmbienceActive = inSpace;
        _music?.PlayAmbience(SoundRules.AmbienceClip(flightAmbience, spaceVariant: _spaceAmbienceVariant));
        using (PerfLog.Begin("hud-update"))
            UpdateHud(warp, delta);

        var frameMs = (Time.GetTicksUsec() - frameStart) / 1000.0;
        _frameTimeSum += frameMs;
        _frameTimeMax = Math.Max(_frameTimeMax, frameMs);
        _frameCount++;
        _rateCheck?.EndFrame(delta, frameMs);
        _rateCheck?.Tail();

        _utReportTimer += delta;
        if (_utReportTimer >= 1.0)
        {
            _utReportTimer -= 1.0;
            GD.Print($"UT {_session.UniversalTime.ToString("F1", CultureInfo.InvariantCulture)} s");
        }

        CheckShotAndRun();
    }

    /// <summary>
    /// One frame while the pause menu is shown (plan 279): the session is not stepped and no key is read, so the universal time stands still; the scene is posed from the
    /// last state, the smoke and RCS puffs hold (the plan 277 pause rule), and the HUD still draws.
    /// </summary>
    private void RunPausedFrame(double delta)
    {
        _elapsed += delta;
        var frame = _session!.CaptureFrame();
        PoseNodes(frame, 0.0);
        UpdateEffects(delta, _input!.Warp, paused: true);
        _sound?.Update(frame, _vessel!, _session, silent: true);
        UpdateHud(_input.Warp, 0.0);
        CheckShotAndRun();
    }

    /// <summary>The <c>-shot</c> screenshot after <c>-shot-after</c> seconds and the <c>-run</c> quit, for the flight and the hub alike.</summary>
    private void CheckShotAndRun()
    {
        if (_shotPath is not null && !_shotDone && _elapsed >= _shotAfter)
        {
            _shotDone = true;
            SaveShot(_shotPath);
        }
        if (_elapsed >= _runSeconds)
        {
            GD.Print($"[Periapsis.Godot] run ended at {_elapsed:F1} s; frame time mean "
                + $"{(_frameCount > 0 ? _frameTimeSum / _frameCount : 0):F2} ms, max {_frameTimeMax:F2} ms, {_frameCount} frames");
            GetTree().Quit(0);
        }
    }

    /// <summary>
    /// Radial up at the space centre in the Godot world: the site node's model +Y (its children live in the import space, where Unity +Y is
    /// (0, 0, -1)). Zero until the site exists. (Plan 264 used it because <see cref="PadGround.UpNormal"/> pointed about 166 degrees off it on the runway; plan 286
    /// fixed that in the sim's spawn, and the <c>site</c> scenario holds the two together.)
    /// </summary>
    private Vector3 SiteUp() =>
        _siteNodes is { } site ? (site.SiteRoot.GlobalBasis * new Vector3(0, 0, -1)).Normalized() : Vector3.Zero;

    /// <summary>
    /// Plan 089 / 263: a craft launched at a site is held at its spawn point until the site's collision is built, as the Unity host does.
    /// Stepped through the build it would fall onto the terrain under the runway and meet the slab's collider from inside. False once the
    /// collision is attached, when there is no facility data (the flat plane stays), when the space centre could not be created, or after
    /// <see cref="MaxSiteCollisionWaitSeconds"/>.
    /// </summary>
    private bool WaitingForSite(double realDeltaSeconds)
    {
        // Plan 346: a craft launched at a surface-object site is held for that body's objects (the space centre's world is ready long before).
        if (_session is { SpawnedOnPad: true } && SurfaceLaunchBody() is { } surfaceBody && _surfaceSource is not null)
        {
            if ((_surfaceNodes.TryGetValue(surfaceBody, out var nodes) && nodes.CollisionAttached) || _siteWaitSeconds >= MaxSiteCollisionWaitSeconds)
                return false;
            _siteWaitSeconds += realDeltaSeconds;
            return true;
        }
        if (_facilitySource is null || _session is null || _session.FacilityCollisionReady || !_session.SpawnedOnPad)
            return false;
        if (_siteTried && _siteNodes is null)
            return false;
        if (_siteWaitSeconds >= MaxSiteCollisionWaitSeconds)
            return false;
        _siteWaitSeconds += realDeltaSeconds;
        return true;
    }

    /// <summary>Back to the start menu (or out, when the boot flow does not own this node) with the reason.</summary>
    private void Leave(string reason)
    {
        _loadFailed = true;
        HarnessGuard.Abort("the flight did not load: " + reason);
        GD.PushError($"[Periapsis.Godot] {reason}");
        if (ReturnToMenu is { } back)
            back(reason);
        else
            GetTree().Quit(1);
    }

    /// <summary>The quickload: asks the boot flow to rebuild the flight from a save point of the active game (carrying the harness's expectation across).</summary>
    private void RequestEnter(string slug, string point)
    {
        // Plan 2299: a quicksave (F9) or a save the pause menu sends with a part the install does not hold is refused; the flight stays as it is.
        if (SaveValidityNow().MissingForNow(GameFolderOrOpen(), slug, point) is { Count: > 0 } missing)
        {
            _hud?.Messages?.Show(Txt.Get("#PERI_save_missing_parts_x", string.Join(", ", missing)));
            return;
        }
        EnterRequested?.Invoke(new BootRequest(_installRoot, _savesRoot, slug, point, null, HudText.QuickloadedMessage, _quickCheck?.Expectation, RewindCareer: true));
    }

    /// <summary>
    /// One frame of the quicksave scenario (plan 272): the check reads the quicksave keys, then the session steps at the fixed rate the other scenarios
    /// use, so the numbers do not depend on the frame rate.
    /// </summary>
    private void RunQuickFrame(double delta)
    {
        _quick!.Poll();
        if (_quickCheck!.Done)
            return;
        if (!_quickCheck.BeforeStep(WaitingForSite(delta)))
        {
            // Not stepping (the craft is held for the space centre's collision, or the check is reading): the last state is posed again so the scene builds and renders.
            PoseNodes(_session!.CaptureFrame());
            UpdateHud(1.0, Harness.FixedStepSeconds);
            return;
        }
        _quickCheck.DriveBeforeStep();
        _session!.StepFrame(Harness.FixedStepSeconds, 1.0);
        _quick.Tick(Harness.FixedStepSeconds);
        var frame = _session.CaptureFrame();
        PoseNodes(frame);
        UpdateHud(1.0, Harness.FixedStepSeconds);
        _quickCheck.AfterStep(Harness.FixedStepSeconds);
    }

    /// <summary>
    /// Plan 285: when control has moved to another vessel (a person went outside, boarded) the camera takes the shared rule's distance: close for a person, back out for a craft.
    /// This head's camera always follows the controlled vessel, so only the distance changes.
    /// </summary>
    private void FollowControlSwitch()
    {
        if (_session is null || _camera is null)
            return;
        var retarget = _cameraSwitch.Observe(_session);
        if (retarget != CameraRetarget.None && _input is not null)
            _input.FocusIndex = DemoFreePlaySession.PrimaryVesselIndex;
        switch (retarget)
        {
            case CameraRetarget.FocusPerson:
                _camera.Distance = CameraSwitchRules.EvaCameraMetres;
                break;
            case CameraRetarget.FocusCraft:
                _camera.Distance = CameraSwitchRules.CraftCameraMetres;
                break;
        }
    }

    /// <summary>The role of the person the controlled vessel is, for their suit colour (null for a craft, or a person the roster does not know).</summary>
    private string? PrimaryCrewRole() => CrewRoleOf(DemoFreePlaySession.PrimaryVesselIndex);

    /// <summary>The role of the person vessel <paramref name="index"/> is (plan 286: any vessel of the flight), or null.</summary>
    private string? CrewRoleOf(int index)
    {
        if (_session is null || index < 0 || index >= _session.World.Vessels.Count || _session.World.Vessels[index].Crew is not { } crew)
            return null;
        foreach (var names in crew.Values)
        {
            if (names.Count > 0)
                return _session.Roster.Find(names[0])?.Role.ToString();
        }
        return null;
    }

    /// <summary>Plan 348: whether the person vessel <paramref name="index"/> is is a woman (the roster's sex), for which of the install's two figures is drawn; a person the roster does not know is a man.</summary>
    private bool CrewFemaleOf(int index)
    {
        // PERIAPSIS_CREW_FEMALE=1 draws the female figure for every person (diagnostic, for pictures: the default roster's first crew are men).
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_CREW_FEMALE") == "1")
            return true;
        if (_session is null || index < 0 || index >= _session.World.Vessels.Count || _session.World.Vessels[index].Crew is not { } crew)
            return false;
        foreach (var names in crew.Values)
        {
            if (names.Count > 0)
                return _session.Roster.Find(names[0])?.Female == true;
        }
        return false;
    }

    /// <summary>Plan 1469: whether the person vessel <paramref name="index"/> is wears the slim suit (the roster's <c>suit</c>), for which walking figure is drawn.</summary>
    private bool CrewSlimOf(int index)
    {
        if (_session is null || index < 0 || index >= _session.World.Vessels.Count || _session.World.Vessels[index].Crew is not { } crew)
            return CrewFigureLibrary.IsSlim(null);
        foreach (var names in crew.Values)
        {
            if (names.Count > 0)
                return CrewFigureLibrary.IsSlim(_session.Roster.Find(names[0]));
        }
        return CrewFigureLibrary.IsSlim(null);
    }

    /// <summary>Poses the body, vessel, pad, sun and camera for a captured frame. Shared by the player loop and the harness.</summary>
    /// <summary>
    /// Plan 1722: the flight scene's bodies (their roots, terrain chunks and relief) are not drawn while the map covers them, so they are posed at the vessel's
    /// five-a-second cadence (<see cref="MapVesselPoseIntervalMsec"/>) and every frame from the close. The map reads its materials from them and asks for relief
    /// through them; both are served at that cadence while the map is open. Cost measured with <c>PERIAPSIS_FRAME_PROF=1</c> on the Kerbal X suborbital in the map view.
    /// </summary>
    private void UpdateFlightBodies(RenderFrameSnapshot frame)
    {
        if (_bodies is null)
            return;
        var now = Time.GetTicksMsec();
        if (_map is { Active: true } && _bodiesPosedOnce && now - _bodiesPosedMsec < MapVesselPoseIntervalMsec)
            return;
        _bodies.Update(frame, _camera?.GlobalPosition ?? Vector3.Zero);
        _bodiesPosedMsec = now;
        _bodiesPosedOnce = true;
    }

    private void PoseNodes(RenderFrameSnapshot frame, double? frameDeltaSeconds = null)
    {
        var deltaSeconds = frameDeltaSeconds ?? Harness.FixedStepSeconds;
        var poseStartUsec = Time.GetTicksUsec();
        var currentBodyId = CurrentBodyId;
        if (_absoluteScene && _boot is not null && FindBody(frame, currentBodyId) is { } homeBody)
            GodotFrames.SceneOrigin = -GodotFrames.Position(GodotFrames.LocalSim(homeBody));
        if (_bodies is not null && _camera is not null)
        {
            _bodies.CameraForwardWorld = -_camera.GlobalBasis.Z;
            _bodies.CameraFovDegrees = _camera.Fov;
            _bodies.ViewportHeightPixels = GetViewport().GetVisibleRect().Size.Y;
        }
        using (PerfLog.Begin("pn.bodies"))
            UpdateFlightBodies(frame);
        FollowControlSwitch();
        using (PerfLog.Begin("pn.flags"))
            _flags?.Update(frame);
        if (_asteroids is not null && _session is not null)
            _asteroids.Update(frame, _session.World); // plan 688
        if (_comets is not null && _session is not null)
            _comets.Update(frame, _session.World, _session); // plan 799: coma and tails of the comets in the world
        // Plan 362: the primary vessel's layout first, so a craft a person has just left is handed to the other-vessel entry that now draws it instead of being built again.
        if (frame.Vessels.Count > 0)
            _vessel?.Prepare(frame.Vessels[0]);
        if (_others is not null && _session is not null)
        {
            using var othersScope = PerfLog.Begin("others-update");
            _others.Update(frame, _session.World, deltaSeconds);
        }
        // Plan 338: the body the craft is over now (a debug landing or a sphere-of-influence change moves it off the launch body); everything below that
        // measures "up" or "ground" uses it. What was calibrated against the old body starts over.
        var home = frame.Bodies.Count > 0 ? FindBody(frame, currentBodyId) : null;
        if (currentBodyId != _groundBodyId)
        {
            _ground?.Reset();
            _groundBodyId = currentBodyId;
        }
        using (PerfLog.Begin("pn.site"))
        {
            using (PerfLog.Begin("site.space-centre"))
                UpdateSite();
            UpdateSurfaceObjects(frame);
        }
        if (frame.Vessels.Count > 0 && _vessel is not null && _ground is not null && _sun is not null)
        {
            // Vessel index 0 is the primary vessel (DemoFreePlaySession.PrimaryVesselIndex).
            var primary = frame.Vessels[0];
            using (PerfLog.Begin("vessel-update"))
            {
                // Plan 1487: the map draws on its own layers with its own camera, so the craft's parts are not seen while it is open; they are posed five times a second (with the time
                // they missed) and every frame again from the frame the map closes. A craft of 600 parts costs 4 to 5 ms a frame to pose.
                _vesselSkippedSeconds += deltaSeconds;
                var now = Time.GetTicksMsec();
                if (_map is not { Active: true } || !_vesselPosedOnce || now - _vesselPosedMsec >= MapVesselPoseIntervalMsec)
                {
                    _vessel.Update(primary, _vesselSkippedSeconds);
                    _vesselSkippedSeconds = 0.0;
                    _vesselPosedMsec = now;
                    _vesselPosedOnce = true;
                }
            }
            _forces?.Update(primary);
            if (Periapsis.Sim.World.ExternalModules.Provider is not null)
            {
                // Plan 1633: particles a mod's own code recorded (SmokeScreen from its DLL); nothing is made while no mod layer runs.
                if (_modParticles is null)
                    AddChild(_modParticles = new ModParticleNodes { Name = "ModParticles" });
                using (PerfLog.Begin("mod-particles"))
                    _modParticles.Update(primary, _vessel);
                // Plan 1765: mesh and line objects a mod's code made (a KAS cable); a frame with no change is one reference compare.
                if (_modRenders is null)
                    AddChild(_modRenders = new ModRenderNodes { Name = "ModRenders" });
                using (PerfLog.Begin("mod-renders"))
                    _modRenders.Update(primary, _vessel, _others?.Drawn, frame, _session is { } keyed ? keyed.ExternalVesselKey : null);
            }
            if (home is { } body)
            {
                var bc = body.CameraLocalPosition;
                var vc = primary.CameraLocalPosition;
                _radialUp = GodotFrames.Direction(new Periapsis.Sim.Math.Float3(vc.X - bc.X, vc.Y - bc.Y, vc.Z - bc.Z)).Normalized();
                if (!_ground.IsCalibrated)
                    _ground.Calibrate(body, primary, _vessel.LowestPointMetres, body.RotationAngle);
                _ground.Update(body);
            }
            _sun.Update(primary.CameraLocalSunDirection);
            // Plan 330: the camera's up is the vertical at the vessel, not at the pad: 100 km downrange the two differ by 9 degrees and a rocket climbing straight up drew tilted.
            _camera?.SetUp(_ground.IsCalibrated && home is not null ? _radialUp : _ground.UpNormal);
            if (_flightBearingPending && _ground.IsCalibrated && _camera is not null && _session!.BuildFlightHudSnapshot() is { } startHud)
            {
                // Behind the nose, from the shared rule; north and east as the -cam-heading pin takes them.
                var up = _ground.UpNormal.Normalized();
                var north = (Vector3.Up - up * Vector3.Up.Dot(up)).Normalized();
                var east = north.Cross(up).Normalized();
                var bearing = CameraFramingRules.InitialFlightBearingDegrees(startHud.HeadingDegrees, startHud.PitchDegrees);
                _camera.SetBearing(bearing, north, east);
                _flightBearingPending = false;
                // Plan 330 diagnostic: PERIAPSIS_CAM_CLOSE="<distance m>,<pitch deg>" for a close shot of a part (the camera orbits the vessel's root).
                if (System.Environment.GetEnvironmentVariable("PERIAPSIS_CAM_CLOSE")?.Split(',') is { Length: 2 } close
                    && double.TryParse(close[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var closeDistance)
                    && double.TryParse(close[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var closePitch))
                {
                    _camera.Distance = closeDistance;
                    _camera.PitchDegrees = closePitch;
                }
                GD.Print($"[Periapsis.Godot] flight camera bearing {bearing:F1} deg (nose heading {startHud.HeadingDegrees:F1}, pitch {startHud.PitchDegrees:F1})");
            }
            if (_camHeadingDegrees is { } heading && !_camHeadingSet && _ground.IsCalibrated && _camera is not null)
            {
                // Surface north is the projection of the sim pole (Godot +Y) onto the tangent plane; east = north × up (ENU).
                var up = _ground.UpNormal.Normalized();
                var north = (Vector3.Up - up * Vector3.Up.Dot(up)).Normalized();
                var east = north.Cross(up).Normalized();
                _padUp = up;
                _padEast = east;
                _camera.SetFixedHeading(heading, north, east);
                _camHeadingSet = true;
                GD.Print($"[Periapsis.Godot] camera heading {heading:F1} deg (0 = from north); north {north}, east {east}");
                LogPartSideCheck(frame, north, east);
            }
        }
        // Plan 286: the camera orbits the focused vessel; the controlled one stands at the origin, another at its own camera-local place.
        // Plan 308: the focus the keys and a double click set (a craft, a body, or none), with its distance and limits.
        using (PerfLog.Begin("pn.camera"))
        {
            SyncCameraFocus(deltaSeconds);
            _focusTarget = FlightFocusTarget(frame);
            _iva?.Update(deltaSeconds, _map is { Active: true });
            _camera?.UpdateOrbit(_focusTarget);
        }
        using (PerfLog.Begin("pn.sky"))
            UpdateSky(frame);
        UpdateEvaChute(frame);
        VesselNodes.FlushProfile(); // plan 618: the per-part laps of this frame's vessels
        var mapStartUsec = Time.GetTicksUsec();
        using (PerfLog.Begin("pn.map"))
            _map?.Update();
        // Plan 331: the cost of posing the flight scene (map excluded), for the map's frame-cost report.
        LastPoseMs = (mapStartUsec - poseStartUsec) / 1000.0;
    }

    /// <summary>The last <see cref="PoseNodes"/> without the map's own update, in milliseconds (plan 331).</summary>
    public static double LastPoseMs { get; private set; }

    /// <summary>Plan 293: the canopy of the controlled person's chute, above them along the radial up (away from the centre of the body they are over).</summary>
    private void UpdateEvaChute(RenderFrameSnapshot frame)
    {
        if (_evaChute is null || _session is null || _vessel is null)
            return;
        var open = _session.EvaChuteState is { IsOpen: true };
        var up = Vector3.Up;
        if (open && frame.Vessels.Count > 0 && _session.World.Vessels.Count > DemoFreePlaySession.PrimaryVesselIndex
            && FindBody(frame, _session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.DominantBodyId) is { } body)
        {
            var away = frame.Vessels[0].CameraLocalPosition - body.CameraLocalPosition;
            up = GodotFrames.Direction(away).Normalized();
        }
        _evaChute.Update(_session.EvaChuteState, _vessel.Root.GlobalPosition, up);
    }

    /// <summary>
    /// Plan 283: the sky for this frame, after the camera is posed. The shells and the starfield follow the camera and the sun; the sun light's level and the smoke's light
    /// follow how much of the sun the craft sees past the planet (the same rule the Unity head dims its light by).
    /// </summary>
    private void UpdateSky(RenderFrameSnapshot frame)
    {
        if (_atmosphere is null || _camera is null || _session is null || _sun is null || _bodies is null || _boot is null)
            return;
        var focus = _boot.BodyId;
        Periapsis.Sim.Math.Vec3? craftFromCentre = null;
        Periapsis.Sim.Math.Vec3? towardsSunSim = null;
        if (frame.Vessels.Count > 0)
        {
            var primary = frame.Vessels[0];
            var index = DemoFreePlaySession.PrimaryVesselIndex;
            if (index >= 0 && index < _session.World.Vessels.Count)
                focus = _session.World.Vessels[index].Vessel.DominantBodyId;
            if (FindBody(frame, focus) is { } body)
            {
                var bc = body.CameraLocalPosition;
                var vc = primary.CameraLocalPosition;
                craftFromCentre = new Periapsis.Sim.Math.Vec3(vc.X - bc.X, vc.Y - bc.Y, vc.Z - bc.Z);
            }
            if (primary.CameraLocalSunDirection is { } s)
                towardsSunSim = new Periapsis.Sim.Math.Vec3(s.X, s.Y, s.Z);
        }
        _atmosphere.MapViewActive = _map is { Active: true };
        _atmosphere.Update(frame, _session.World, _bodies.NodeFor, _camera, _sun.DirectionToSun, focus, craftFromCentre, towardsSunSim, _bodies.GlobeMaterialFor);
        SkyTrace.Write(_atmosphere, _camera, craftFromCentre, frame, _bodies.SurfaceState(focus), _vessel?.Root, _bodies.NodeFor(focus));
        _sun.Level = _atmosphere.SunLevel;
        _sun.Tint = AtmosphereRules.LightTint(_atmosphere.Sunlight);
        _smoke?.SetLight((float)_atmosphere.SunLevel);
        _jetTrails?.SetLight((float)_atmosphere.SunLevel);
        _machFx?.SetLight((float)_atmosphere.SunLevel);
        _plasmaFx?.SetLight((float)_atmosphere.SunLevel);
        _rcsPuffs?.SetLight((float)_atmosphere.SunLevel);
        _bodies.SetStarTint(_atmosphere.Sunlight);
    }

    /// <summary>
    /// Plan 417: the site frame at the pad's own level (its spawn marker anchors the site on the sim's pad), and, as a side effect, the markers the runway launch needs at the runway's
    /// level (<see cref="PadSpawnMarker"/>, <see cref="RunwayEndsSiteOffset"/>, the session's <see cref="DemoFreePlaySession.RunwayMarkers"/>). Null when the install has no pad marker.
    /// </summary>
    private Periapsis.Sim.Math.Vec3? _stockPad;

    private SpaceCentreSiteFrame? BuildSiteFrame()
    {
        if (_facilitySource is null || _session is null)
            return null;
        var padLevel = LevelOfNode(FacilitySelection.LaunchPadNodeName);
        var runwayLevel = LevelOfNode(HubFacilityRules.RunwayNodeName);
        if (!_facilitySource.TryGetSpawnMarkerSiteOffset(FacilitySelection.LaunchPadNodeName, padLevel, "LaunchPad_spawn", null, out var marker))
            return null;
        // Plan 510: every building stands on one ground plane, site-local y = 24.8 (docs/17 s5.3), and the pad's deck stands only its marker's own height above it, which differs by level (0.035 / 2.3 / 4.9).
        // The sim's pad point is the level-3 deck (ground + StockPadHeightAbovePlateauMetres), so at a lower pad level anchoring the site on it lifted the whole site (R&D included) by the difference above the
        // terrain. The pad (deck, craft rest point, runway strip) is moved to this level's deck instead, and the site keeps its ground plane on the terrain. At level 3 nothing moves.
        // Plan 517: the site frame is anchored once, on the level-3 marker at the stock pad point, and never again. Anchoring it on this level's marker moved the whole site by the markers'
        // difference (0.7 m sideways, 2.7 m up between levels, which the radial deck fix above only cancelled in height) when the pad was upgraded. The pad is placed on this level's marker in that fixed frame.
        _stockPad ??= _session.PadBodyFixedPosition;
        if (_siteFrame is null)
        {
            _siteFrame = _facilitySource.TryGetSpawnMarkerSiteOffset(FacilitySelection.LaunchPadNodeName, FacilityBuildings.MaxLevel, "LaunchPad_spawn", null, out var topMarker)
                ? SpaceCentreSiteFrame.Create(new Periapsis.Data.Geometry.Vec3d(_stockPad.Value.X, _stockPad.Value.Y, _stockPad.Value.Z), (topMarker.X, topMarker.Y, topMarker.Z))
                : SpaceCentreSiteFrame.Create(new Periapsis.Data.Geometry.Vec3d(_stockPad.Value.X, _stockPad.Value.Y, _stockPad.Value.Z), (marker.X, marker.Y, marker.Z));
        }
        var deck = _siteFrame.LocalToBodyFixed((marker.X, marker.Y, marker.Z));
        var wanted = new Periapsis.Sim.Math.Vec3(deck.X, deck.Y, deck.Z);
        if ((wanted - _session.PadBodyFixedPosition).Magnitude > 1e-6)
        {
            _session.RelocatePad(wanted);
            // Plan 584: a runway start (its spawn counts as "on the pad" for the deck rules) stays on its strip; repinning it moved it to the pad 500 m away at levels below 3.
            var onRunway = _session.PrimaryLaunchSite == "Runway" || (_boot?.LaunchedFromRunway == true && _session.PrimaryLaunchSite is null);
            if (_session.SpawnedOnPad && !onRunway)
                _session.RepinPrimaryToPad();
        }
        var pad = _session.PadBodyFixedPosition;
        PadSpawnMarker = (marker.X, marker.Y, marker.Z);
        if (_facilitySource.TryGetSpawnMarkerSiteOffset(HubFacilityRules.RunwayNodeName, runwayLevel, "SpawnPoint", "End09", out var e09)
            && _facilitySource.TryGetSpawnMarkerSiteOffset(HubFacilityRules.RunwayNodeName, runwayLevel, "SpawnPoint", "End27", out var e27))
        {
            RunwayEndsSiteOffset = ((e09.X, e09.Y, e09.Z), (e27.X, e27.Y, e27.Z));
            // At the top level the measured strip (the sim's constants) is that strip, and stays in use so a level-3 game launches exactly as before.
            _session.RunwayMarkers = padLevel >= FacilityBuildings.MaxLevel && runwayLevel >= FacilityBuildings.MaxLevel
                ? null
                : new RunwaySiteMarkers((marker.X, marker.Y, marker.Z), (e09.X, e09.Y, e09.Z), (e27.X, e27.Y, e27.Z));
        }
        return _siteFrame;
    }

    private SpaceCentreSiteFrame? _siteFrame;
    private bool _propsReported;

    /// <summary>Plan 591: logs each site prop's place: its body-fixed radius above the datum, the drawn ground's height there and the difference.</summary>
    private void ReportSiteProps()
    {
        if (_siteNodes is null || _facilitySource is null || _boot is null)
            return;
        foreach (var prop in _facilitySource.Props)
        {
            var placed = _siteNodes.PlacedProps.GetValueOrDefault(prop.Name, prop);
            var (above, ground) = SitePointHeights(placed.LocalPosition.X, placed.LocalPosition.Y, placed.LocalPosition.Z);
            // Solid: a ray straight down from 300 m above the origin, in the facility world the session probes, must hit it.
            var from = _siteNodes.Frame.LocalToBodyFixed((placed.LocalPosition.X, placed.LocalPosition.Y + 300.0, placed.LocalPosition.Z));
            var dn = _siteNodes.Frame.Up;
            var hitText = _siteNodes.CollisionWorld.TryRaycast(new Periapsis.Sim.Math.Vec3(from.X, from.Y, from.Z), new Periapsis.Sim.Math.Vec3(-dn.X, -dn.Y, -dn.Z), 600.0, out var hit)
                ? $"ray hits '{_siteNodes.CollisionWorld.Shapes[hit.ShapeIndex].Name}' {300.0 - hit.Distance:F2} m over the origin" : "RAY MISSES";
            GD.Print($"[Periapsis.Godot] site prop '{prop.Name}' {hitText}");
            GD.Print($"[Periapsis.Godot] site prop '{prop.Name}': origin {above:F2} m above the datum, ground there {ground:F2} m, origin {above - ground:F2} m over the ground");
        }
    }

    /// <summary>A site-local point's height above the datum and the drawn ground's there (NaN without an elevation map).</summary>
    private (double Above, double Ground) SitePointHeights(double x, double y, double z)
    {
        var p = _siteNodes!.Frame.LocalToBodyFixed((x, y, z));
        var (lat, lon) = Periapsis.Sim.Frames.SurfaceObjectFrames.ElevationLatLon(p);
        var sampler = _boot!.ElevationCatalog?.Sampler;
        // Plan 630: the DRAWN ground (the site's render drop included: it reaches the monolith 2 km out), not the levelled elevation that sits 1 m above it.
        var ground = sampler is not null && sampler.TryGetRenderElevationMetres(_boot.BodyId, lat, lon, out var h) ? h : double.NaN;
        return (Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z) - BodyRadiusMetres(_boot.BodyId), ground);
    }

    /// <summary>
    /// Plan 591: the site-local height of a prop's origin so that it stands on the ground it is drawn over, lifted by the space centre's own record length (docs/17 §13.4: the objects' geometry lies
    /// that far under the origin). The authored y is in the plateau's numbers and only holds on the plateau: the monolith 2 km north stood 9.6 m into the ground there.
    /// </summary>
    private float? SitePropLocalY(FacilitySiteSource.SiteProp prop, double lowY, IReadOnlyList<(double X, double Z)> footprint)
    {
        // Seated on its own base (owner, 2026-10-24: the 3.08 m lift left it floating): the lowest ground under the footprint's points (the ground may slope), the lowest vertex 0.1 m into it.
        var q = prop.LocalRotation;
        GD.Print($"[Periapsis.Godot] site prop '{prop.Name}' rotation ({q.X:F3}, {q.Y:F3}, {q.Z:F3}, {q.W:F3}), scale ({prop.LocalScale.X:F2}, {prop.LocalScale.Y:F2}, {prop.LocalScale.Z:F2})");
        // Plan 630: the footprint comes in the site's axes with the prop's whole rotation applied (the slab is authored lying down and stood up by a 90 degree turn about x).
        var lowest = double.PositiveInfinity;
        var highest = double.NegativeInfinity;
        foreach (var (px, pz) in footprint)
        {
            var x = prop.LocalPosition.X + px;
            var z = prop.LocalPosition.Z + pz;
            var (above, ground) = SitePointHeights(x, prop.LocalPosition.Y, z);
            if (double.IsNaN(ground))
                return null;
            var groundLocal = prop.LocalPosition.Y + (ground - above);
            lowest = Math.Min(lowest, groundLocal);
            highest = Math.Max(highest, groundLocal);
        }
        var lift = _surfaceSource?.Records.FirstOrDefault(r => r.Name == "KSC" && r.BodyId == _boot!.BodyId)?.RadialOffsetMetres ?? 0f;
        var origin = lowest - lowY - 0.1;
        var oldBase = (double)prop.LocalPosition.Y + (SitePointHeights(prop.LocalPosition.X, prop.LocalPosition.Y, prop.LocalPosition.Z) is var (a0, g0) ? g0 - a0 + lift : 0) + lowY;
        GD.Print($"[Periapsis.Godot] site prop '{prop.Name}' seating: lowest vertex {lowY:F2} m under its origin, ground under the base {lowest:F2} to {highest:F2} (site-local y); gap before (origin + {lift:F2} m) {oldBase - lowest:F2} m, after {origin + lowY - lowest:F2} m");
        return (float)origin;
    }

    /// <summary>
    /// Plan 417: a building was upgraded (or its level set): the drawn building is rebuilt at its new level, the buildings that follow it too (the crawlerway and the flag pole follow the pad,
    /// <c>[H]</c>), the site moves when the pad's marker did, and the runway strip a launch starts on is read again. The collision world is rebuilt once the drawn ones are done.
    /// </summary>
    private void OnFacilityLevelChanged(string building, int level)
    {
        if (_siteNodes is null || _facilitySource is null || _session is null)
            return;
        // Plan 517: the site frame never moves; a pad upgrade only moves the session's pad onto the new level's marker.
        BuildSiteFrame();
        foreach (var node in _facilitySource.Catalogue.Nodes)
        {
            if (node.Tiers is not null && FacilityBuildings.LevelSourceOf(node.Name) == building)
                _siteNodes.Refresh(node.Name);
        }
        _collisionAttached = false;
        _session.FacilityCollisionReady = false;
        foreach (var editor in _editors.Values)
            editor.RefreshLimits();
        _session.PostMessage(Periapsis.Sim.Messages.MessageCategory.General, Periapsis.Sim.Messages.MessageSeverity.Good,
            Txt.Get("#PERI_boot_facility_level", HubFacilityRules.DisplayName(building), level.ToString(CultureInfo.InvariantCulture)),
            Txt.Get("#PERI_boot_funds_in_hand", _session.Funds is { } funds ? DemoFreePlaySession.FundsText(funds.Balance) : Txt.Get("#PERI_boot_none")), toast: true);
        GD.Print($"[Periapsis.Godot] facility {building} is now level {level}");
    }

    /// <summary>
    /// Creates the space centre once the home body node exists, then builds it a little each frame. When the pad is built the flat
    /// plane is hidden (it stays as the fallback when there is no facility data).
    /// </summary>
    private void UpdateSite()
    {
        if (_facilitySource is null || _session is null || _boot is null)
            return;
        if (!_siteTried && _bodies?.NodeFor(_boot.BodyId) is { } bodyRoot)
        {
            _siteTried = true;
            try
            {
                var siteFrame = BuildSiteFrame()
                    ?? throw new InvalidOperationException("no LaunchPad_spawn marker at the chosen level");
                _siteNodes = new SpaceCentreNodes(bodyRoot, _facilitySource, siteFrame, LevelOfNode, msg => GD.Print(msg)) { PropLocalY = SitePropLocalY };
                // Plan 417: the runway's ends at the runway's own level (the strip a runway launch starts on).
                if (RunwayEndsSiteOffset is { } ends && _harness is not null)
                    _harness.ConfigureRunway(siteFrame, ends.End09, ends.End27);
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[Periapsis.Godot] space centre not built ({ex.GetType().Name}: {ex.Message}); flat pad plane only");
            }
        }
        if (_siteNodes is null)
            return;
        // Plan 420: behind the loading screen nothing else needs the frame, so the site builds on a large budget; in play it keeps the small one.
        _siteNodes.BudgetMs = _loadingHold ? LoadBudgetMilliseconds : SpaceCentreNodes.BudgetMilliseconds;
        _siteNodes.Step();
        if (_siteNodes.Done)
        {
            _siteNodes.StepProps();
            if (_siteNodes.PropsDone && !_propsReported)
            {
                _propsReported = true;
                ReportSiteProps();
            }
        }
        if (_siteNodes.PadBuilt)
            _ground?.Hide();
        // Plan 417: a building was upgraded since the collision world was built: once the drawn buildings are done, the world is built again at the levels now.
        if (_siteNodes.Done && _siteNodes.CollisionStale && !_siteNodes.CollisionRebuilding)
            _siteNodes.BeginCollisionRebuild();
        if (_siteNodes.Done && _siteNodes.PropsDone && !_siteNodes.CollisionStale && !_collisionAttached)
        {
            // Plan 263: the collision world is complete; from the next step the session runs the facility probe against it.
            _collisionAttached = true;
            _session.AttachFacilityCollision(_siteNodes.CollisionWorld);
            GD.Print($"[Periapsis.Godot] facility collision attached: {_siteNodes.CollisionWorld.Shapes.Count} shapes, "
                + $"{_siteNodes.CollisionWorld.TriangleCount} triangles, waited {_siteWaitSeconds:F1} s");
        }
    }

    /// <summary>
    /// Asymmetry evidence (plan 258 verification). The sim's part centroid in the body frame (X component; the body's +X is the craft's left, the file's
    /// +X negated, plan 281) and the rendered part centroid in the Godot world, projected on east. The rendered vessel is the body frame as it is
    /// (<see cref="GodotFrames.VesselPartTransform"/>), so the two agree.
    /// </summary>
    private void LogPartSideCheck(RenderFrameSnapshot frame, Vector3 north, Vector3 east)
    {
        if (_vessel is null || frame.Vessels.Count == 0 || frame.Vessels[0].Parts is not { Count: > 0 } parts)
            return;
        var n = (double)parts.Count;
        double sx = 0, sy = 0, sz = 0;
        foreach (var part in parts)
        {
            sx += part.VesselBodyLocalPosition.X;
            sy += part.VesselBodyLocalPosition.Y;
            sz += part.VesselBodyLocalPosition.Z;
        }
        var simCentroidX = sx / n;

        var rootBasis = _vessel.Root.GlobalBasis;
        var holderSum = Vector3.Zero;
        var holders = 0;
        foreach (var child in _vessel.Root.GetChildren())
        {
            if (child is Node3D holder && holder.Name != "probe")
            {
                holderSum += holder.Position;
                holders++;
            }
        }
        var godotCentroidWorld = holders > 0 ? rootBasis * (holderSum / holders) : Vector3.Zero;
        GD.Print($"[Periapsis.Godot] part side check: parts {parts.Count} (holders {holders}); sim centroid body-frame X "
            + $"{simCentroidX:F4} m (Y {sy / n:F4}, Z {sz / n:F4}); Godot centroid east component "
            + $"{godotCentroidWorld.Dot(east):F4} m (east {east})");
        // Each landing leg: rendered position in the pad frame (metres from the root; + east, + north).
        // Holders are added in parts order (VesselNodes.Rebuild), so child i is parts[i]. Names are not used: duplicates are renamed.
        var children = _vessel.Root.GetChildren();
        for (var i = 0; i < parts.Count && i < children.Count; i++)
        {
            if (!parts[i].PartName.StartsWith("landingLeg", StringComparison.Ordinal) || children[i] is not Node3D leg)
                continue;
            var world = rootBasis * leg.Position;
            var simBody = parts[i].VesselBodyLocalPosition;
            GD.Print($"[Periapsis.Godot] part side check: {parts[i].PartName} sim body X {simBody.X:F3} m, Y {simBody.Y:F3}, Z {simBody.Z:F3}; "
                + $"rendered east {world.Dot(east):F3} m, north {world.Dot(north):F3} m, up {world.Dot(_ground!.UpNormal):F3} m");
        }
    }

    /// <summary>One step of the harness (fixed sim step, no player input), then the report and the stop condition.</summary>
    private ulong _lastHarnessFrameStartUsec;
    private int _gc0Seen;
    private int _gc1Seen;
    private int _gcIndexSeen;
    private double _jitSeenMs;
    private long _jitMethodsSeen;
    private int _gc2Seen;

    private void RunHarnessFrame(double delta)
    {
        HarnessRunGuard.MarkRunning(); // plan 2079: from the first scenario frame an exception is counted, before it is setup and fails at once
        if (_harnessReported)
        {
            // The report was written last frame; this frame has rendered, so the viewport holds the final state.
            if (!_harnessShotSaved)
            {
                _harnessShotSaved = true;
                SaveShot(_harness!.OutputPath("png"));
            }
            GetTree().Quit(_harnessFailed ? 1 : 0);
            return;
        }

        HarnessGuard.Beat(_harness!.SimSeconds);
        var start = Time.GetTicksUsec();
        var allocatedAtStart = PerfLog.Profiling ? GC.GetAllocatedBytesForCurrentThread() : 0L;
        try
        {
            if (_siteCheck is not null)
            {
                // Site measurements after the sim part: the sim stays put, the last frame is posed again each time.
                PoseNodes(_lastHarnessFrame!);
                _siteCheck.Tick();
                if (_siteCheck.Done)
                    FinishHarness(_lastHarnessFrame!);
                return;
            }

            if (_atmosphereCheck is not null)
            {
                PoseNodes(_lastHarnessFrame!);
                _atmosphereCheck.Tick();
                if (_atmosphereCheck.Done)
                    FinishHarness(_lastHarnessFrame!);
                return;
            }

            if (_lookCheck is not null)
            {
                PoseNodes(_lastHarnessFrame!);
                _lookCheck.Tick();
                if (_lookCheck.Done)
                    FinishHarness(_lastHarnessFrame!);
                return;
            }

            if (_surfaceObjectsCheck is not null)
            {
                PoseNodes(_lastHarnessFrame!);
                _surfaceObjectsCheck.Tick();
                if (_surfaceObjectsCheck.Done)
                    FinishHarness(_lastHarnessFrame!);
                return;
            }

            if (_bodyLookCheck is not null)
            {
                PoseNodes(_lastHarnessFrame!);
                _bodyLookCheck.Tick();
                if (_bodyLookCheck.Done)
                    FinishHarness(_lastHarnessFrame!);
                return;
            }

            if (_terrainLodCheck is not null)
            {
                PoseNodes(_lastHarnessFrame!);
                _terrainLodCheck.Tick();
                if (_terrainLodCheck.Done)
                    FinishHarness(_lastHarnessFrame!);
                return;
            }

            if (_terrainCheck is not null)
            {
                // Terrain measurements after the sim part: the sim stays put, the last frame is posed again each time.
                PoseNodes(_lastHarnessFrame!);
                _terrainCheck.Tick(_lastFrameMs);
                if (_terrainCheck.Done)
                    FinishHarness(_lastHarnessFrame!);
                _lastFrameMs = (Time.GetTicksUsec() - start) / 1000.0;
                return;
            }

            if (!_harnessBegun)
            {
                _harness!.Begin(_session!.CaptureFrame());
                _harnessBegun = true;
            }
            if (WaitingForSite(delta))
            {
                // The craft is held until the collision is built: no step, and the scenario clock does not run.
                var held = _session!.CaptureFrame();
                PoseNodes(held);
                UpdateHud(1.0, Harness.FixedStepSeconds);
                return;
            }
            _harness!.DriveBeforeStep();
            _animCheck?.DriveBeforeStep(_harness.SimSeconds);
            _aeroFxScene?.DriveBeforeStep(_harness.SimSeconds);
            _navCheck?.DriveBeforeStep(_harness.SimSeconds);
            _stagingCheck?.DriveBeforeStep(_harness.SimSeconds);
            _warpCheck?.DriveBeforeStep(_harness.SimSeconds);
            _resourcesCheck?.DriveBeforeStep(_harness.SimSeconds);
            _messagesCheck?.DriveBeforeStep(_harness.SimSeconds);
            _hudLayoutCheck?.DriveBeforeStep(_harness.SimSeconds);
            _railFitCheck?.DriveBeforeStep(_harness.SimSeconds);
            _partWindowCheck?.DriveBeforeStep(_harness.SimSeconds);
            _shadeRayCheck?.DriveBeforeStep(_harness.SimSeconds);
            _ascentCheck?.DriveBeforeStep(_harness.SimSeconds);
            _kasCableCheck?.DriveBeforeStep(_harness.SimSeconds);
            _scansatFlightCheck?.DriveBeforeStep(_harness.SimSeconds);
            _lifeSupportFlightCheck?.DriveBeforeStep(_harness.SimSeconds);
            _effectsCheck?.DriveBeforeStep(_harness.SimSeconds);
            _mirrorCheck?.DriveBeforeStep(_harness.SimSeconds);
            _turnCheck?.DriveBeforeStep(_harness.SimSeconds);
            _aeroStressCheck?.DriveBeforeStep(_harness.SimSeconds);
            _wreckCheck?.DriveBeforeStep(_harness.SimSeconds);
            _crashCheck?.DriveBeforeStep(_harness.SimSeconds);
            _roverTerrainCheck?.DriveBeforeStep(_harness.SimSeconds);
            _evaCheck?.DriveBeforeStep(_harness.SimSeconds);
            _scienceCheck?.DriveBeforeStep(_harness.SimSeconds);
            _vesselsCheck?.DriveBeforeStep(_harness.SimSeconds);
            _surfaceCheck?.DriveBeforeStep(_harness.SimSeconds);
            _gimbalSenseCheck?.DriveBeforeStep(_harness.SimSeconds);
            _fuelFlowCheck?.DriveBeforeStep(_harness.SimSeconds);
            _cheatsCheck?.DriveBeforeStep(_harness.SimSeconds);
            _transferCheck?.DriveBeforeStep(_harness.SimSeconds);
            _glowCheck?.DriveBeforeStep(_harness.SimSeconds);
            _mapPlumeCheck?.DriveBeforeStep(_harness.SimSeconds);
            _modHeadCheck?.DriveBeforeStep(_harness.SimSeconds);
            _soundCheck?.DriveBeforeStep(_harness.SimSeconds);
            _asymPhysicsCheck?.DriveBeforeStep(_harness.SimSeconds);
            _mapCheck?.DriveBeforeStep(_harness.SimSeconds);
            _manoeuvreCheck?.DriveBeforeStep(_harness.SimSeconds);
            // The warp scenario steps at the rate the bar clicks set (the same rate the player's step runs at), the ascent at the rate its warp keys
            // gave; every other scenario at 1.
            var stepWarp = _warpCheck?.Rate ?? _ascentCheck?.Rate ?? _manoeuvreCheck?.Rate ?? _mapCheck?.Rate ?? _mapPlumeCheck?.Rate ??_effectsCheck?.Rate ?? _evaCheck?.Rate ?? _landingCheck?.Rate ?? _shadeRayCheck?.Warp ?? _kasCableCheck?.Rate ?? 1.0; // plan 1715: the solar-shade scenario warps out of the planet's shadow
            // Plan 277: the smoke scenario holds the session still for its pause and warp phases; the scenario clock and the frame still run.
            // Plan 286: an open flight report stops the sim as it does in the player's loop.
            if ((_effectsCheck?.StepSession ?? true) && _report is null)
            {
                HarnessGuard.Mark("session step");
                using var stepScope = PerfLog.Begin("session-step");
                // Plan 1485: a harness frame feeds the clock exactly one tick of real time, so it takes the ticks the game takes (N at warp N) and rails warp one step.
                _session!.StepFrame(_warpCheck?.StepDelta ?? Harness.FixedStepSeconds, stepWarp); // plan 1486: the warp scenario's tick-health phases feed their own frame time
            }
            HarnessGuard.Mark("harness advance");
            _harness.Advance();
            _animCheck?.DriveAfterStep(_harness.SimSeconds);

            RenderFrameSnapshot frame;
            using (PerfLog.Begin("capture-frame"))
                frame = _session!.CaptureFrame();
            var poseStart = Time.GetTicksUsec();
            using (PerfLog.Begin("pose-nodes"))
                PoseNodes(frame);
            _precisionCheck?.RecordPose(_harness.SimSeconds, (Time.GetTicksUsec() - poseStart) / 1000.0);
            double smokeMs;
            using (PerfLog.Begin("effects"))
                smokeMs = UpdateEffects(Harness.FixedStepSeconds, _effectsCheck?.SmokeWarp ?? stepWarp, _effectsCheck?.SmokePaused ?? false);
            using (PerfLog.Begin("sound"))
            _sound?.Update(frame, _vessel!, _session, silent: stepWarp > 1.0 + 1e-9 || (_effectsCheck?.SmokePaused ?? false));
            _partCheck?.Sample(frame, _harness.SimSeconds, _harness.RollStartSeconds);
            if (_camera is not null)
                _animCheck?.Sample(frame, _harness.SimSeconds, _camera);
            _input?.AgeRefusal(Harness.FixedStepSeconds);
            using (PerfLog.Begin("hud-update"))
                UpdateHud(stepWarp, Harness.FixedStepSeconds);
            _partWindowCheck?.Sample(frame, _harness.SimSeconds);
            _shadeRayCheck?.Sample(_harness.SimSeconds);
            _messagesCheck?.Sample(_harness.SimSeconds);
            _hudLayoutCheck?.Sample(_harness.SimSeconds);
            _railFitCheck?.Sample(_harness.SimSeconds);
            _kerFlightDragCheck?.Sample(_harness.SimSeconds);
            _ascentCheck?.Sample(_harness.SimSeconds);
            _navCheck?.Sample(_harness.SimSeconds, Harness.FixedStepSeconds);
            _stagingCheck?.Sample(_harness.SimSeconds);
            _warpCheck?.Sample(_harness.SimSeconds);
            _resourcesCheck?.Sample(_harness.SimSeconds);
            _mapCheck?.Sample(_harness.SimSeconds);
            _landingCheck?.Sample(_harness.SimSeconds);
            if (_landingCheck is { Failed: true }) _harnessFailed = true;
            if (_modHeadCheck is { Failed: true }) _harnessFailed = true;
            _manoeuvreCheck?.Sample(_harness.SimSeconds);
            _effectsCheck?.Sample(frame, _harness.SimSeconds);
            _mirrorCheck?.Sample(frame, _harness.SimSeconds);
            _turnCheck?.Sample(_harness.SimSeconds);
            _aeroStressCheck?.Sample(_harness.SimSeconds);
            _wreckCheck?.Sample(_harness.SimSeconds);
            _crashCheck?.Sample(_harness.SimSeconds);
            _roverTerrainCheck?.Sample(_harness.SimSeconds);
            _evaCheck?.Sample(_harness.SimSeconds);
            _scienceCheck?.Sample(_harness.SimSeconds);
            _kalCheck?.Sample(_harness.SimSeconds);
            _vesselsCheck?.Sample(_harness.SimSeconds, frame);
            _surfaceCheck?.Sample(_harness.SimSeconds, frame);
            _gimbalSenseCheck?.Sample(_harness.SimSeconds, frame);
            _fuelFlowCheck?.Sample(_harness.SimSeconds);
            _cheatsCheck?.Sample(_harness.SimSeconds);
            _transferCheck?.Sample(_harness.SimSeconds);
            _glowCheck?.Sample(_harness.SimSeconds, frame);
            _mapPlumeCheck?.Sample(_harness.SimSeconds, frame);
            _modHeadCheck?.Sample(_harness.SimSeconds, frame);
            _ivaCheck?.Sample(_harness.SimSeconds);
            _soundCheck?.Sample(_harness.SimSeconds, frame);
            _precisionCheck?.Sample(_harness.SimSeconds, frame);
            _asymPhysicsCheck?.Sample(_harness.SimSeconds, frame);
            _harness.RecordFrame((Time.GetTicksUsec() - start) / 1000.0);
            // Plan 391: the wall time between this frame's start and the last one's (script, render and any wait for the GPU), which is what the player's frame rate is.
            if (_lastHarnessFrameStartUsec != 0)
                _harness.RecordWall((start - _lastHarnessFrameStartUsec) / 1000.0);
            _lastHarnessFrameStartUsec = start;
            if (PerfLog.Profiling)
            {
                // Plan 391: not milliseconds: the managed KiB this frame allocated on the main thread, and the collections so far (gen 0, 1, 2).
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("alloc.KiB-per-frame", (GC.GetAllocatedBytesForCurrentThread() - allocatedAtStart) / 1024.0);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("gc.gen0-collections-total", GC.CollectionCount(0) - _gc0Seen);
                _gc0Seen = GC.CollectionCount(0);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("gc.gen1-collections-total", GC.CollectionCount(1) - _gc1Seen);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("gc.gen2-collections-total", GC.CollectionCount(2) - _gc2Seen);
                _gc1Seen = GC.CollectionCount(1);
                _gc2Seen = GC.CollectionCount(2);
                JitTrace.Frame++;
                var jitNow = System.Runtime.JitInfo.GetCompilationTime(currentThread: true).TotalMilliseconds;
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("jit.compile-ms-this-frame", jitNow - _jitSeenMs);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("jit.methods-this-frame", System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true) - _jitMethodsSeen);
                _jitSeenMs = jitNow;
                _jitMethodsSeen = System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true);
                if (GC.CollectionCount(0) != _gcIndexSeen)
                {
                    _gcIndexSeen = GC.CollectionCount(0);
                    var gcInfo = GC.GetGCMemoryInfo(GCKind.Any);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("gc.pause-ms-of-last-collection", gcInfo.PauseDurations.Length > 0 ? gcInfo.PauseDurations[0].TotalMilliseconds : 0);
                }
            }
            PerfLog.ProfileFrame();
            var viewportRid = GetViewport().GetViewportRid();
            _harness.RecordRender(RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewportRid), RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewportRid));
            _harness.RecordScene(
                (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame),
                (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame),
                (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount));
            if (PerfLog.Profiling)
            {
                // Plan 1499 measurement: the frame's triangles (visible viewport, and all passes) and the home terrain's drawn chunks.
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("render.primitives-k", Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1000.0);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("render.main-primitives-k", RenderingServer.ViewportGetRenderInfo(viewportRid, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.PrimitivesInFrame) / 1000.0);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.drawn-chunks", _bodies?.TerrainFor(_boot?.BodyId ?? 0)?.DrawnChunkCount ?? 0);
                if (_bodies?.TerrainFor(_boot?.BodyId ?? 0) is { } viewTerrain && GetViewport().GetCamera3D() is { } viewCamera)
                {
                    var vs = viewTerrain.ViewStats(viewCamera, 7000.0, GetViewport().GetVisibleRect().Size.Y);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.view-in-frustum", vs.InFrustum);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.view-below-horizon", vs.InFrustumBelowHorizon);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.view-water", vs.Water);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.view-water-in-frustum", vs.WaterInFrustum);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.view-water-below-horizon", vs.WaterBelowHorizon);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.view-median-spacing-px", vs.MedianVertexSpacingPixels);
                    Periapsis.Sim.Diagnostics.FrameProfiler.Add("terrain.view-max-spacing-px", vs.MaxVertexSpacingPixels);
                    if (_harnessViewLevels != vs.VisibleLevels)
                    {
                        _harnessViewLevels = vs.VisibleLevels;
                        GD.Print("[Periapsis.Godot] terrain view levels in frustum: " + vs.VisibleLevels);
                    }
                }
                // Plan 391: the engine's own accounting of the last frame (what the main thread spent in _Process calls, in physics, and setting the frame up for the renderer).
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("engine.process-time", Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("engine.physics-time", Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0);
                Periapsis.Sim.Diagnostics.FrameProfiler.Add("engine.render-frame-setup-cpu", RenderingServer.GetFrameSetupTimeCpu());
            }
            _harness.RecordEffects(_vessel!.LastPlumeMilliseconds, smokeMs);

            if (_harness.Finished)
            {
                _lastHarnessFrame = frame;
                if (_partCheck is not null && _camera is not null)
                {
                    // Plan 264: a close shot of the part state under test, placed after the last pose.
                    _partCheck.PlaceShotCamera(_camera);
                    _camera.UpdateOrbit(Vector3.Zero);
                }
                if (_animCheck is not null && _camera is not null)
                {
                    _animCheck.PlaceShotCamera(_camera);
                    _camera.UpdateOrbit(Vector3.Zero);
                }
                if (_harness.Scenario == Harness.TerrainScenario)
                    BeginTerrainCheck();
                else if (_harness.Scenario == Harness.BodyLookScenario)
                    BeginBodyLookCheck();
                else if (_harness.Scenario == Harness.SurfaceObjectsScenario)
                    _surfaceObjectsCheck = new SurfaceObjectsCheck(
                        _bodies!, _camera!, id => _surfaceNodes.GetValueOrDefault(id), ForceSurfaceObjects, Path.GetDirectoryName(_harness!.OutputPath("json"))!, SaveShot, msg => GD.Print(msg), toSun => _sun?.SetWorldDirectionToSun(toSun), GoToSiteForHarness)
                    {
                        SiteFrame = () => _siteNodes is { } site ? (site.Frame, site.PropsDone) : null,
                        SiteMeshes = name => _siteNodes?.Meshes(name) ?? Enumerable.Empty<MeshInstance3D>(),
                    };
                else if (_harness.Scenario == Harness.SiteScenario)
                    BeginSiteCheck();
                else if (_harness.Scenario is Harness.ShadowsScenario or Harness.GrassScenario or Harness.GrassColourScenario or Harness.GearLightsScenario or Harness.DecalFightScenario or Harness.FacilityAnimationScenario)
                    BeginLookCheck();
                else if (_harness.Scenario == Harness.AtmosphereScenario)
                    BeginAtmosphereCheck();
                else
                    FinishHarness(frame);
            }
        }
        catch (Exception ex)
        {
            // Plan 2079: the failure report and the exit code come from the guard (logs the error, writes harness-<scenario>.json, quits with 1).
            _harnessFailed = true;
            _harnessReported = true;
            _harnessShotSaved = true;
            HarnessRunGuard.Fail($"the scenario threw: {ex.GetType().Name}: {ex.Message}", HarnessRunGuard.FailureExitCode, ex);
        }
    }

    /// <summary>
    /// Plan 277: the first surface of the facility collision world along a ray in the Godot world (the plume's ground), or null when the world is not complete or nothing
    /// lies within 400 m. The world is in the body-fixed frame (sim axes); the home body's spin node maps it to the Godot world by (x, y, z) to (x, z, -y).
    /// </summary>
    private Vector3? CollisionGroundBelow(Vector3 originWorld, Vector3 directionWorld)
    {
        if (_siteNodes is not { Done: true } site || _session is null || _bodies?.NodeFor(_session.PadBodyId) is not { } body)
            return null;
        var local = body.ToLocal(originWorld);
        var direction = (body.GlobalBasis.Inverse() * directionWorld).Normalized();
        var origin = new Periapsis.Sim.Math.Vec3(local.X, -local.Z, local.Y);
        var along = new Periapsis.Sim.Math.Vec3(direction.X, -direction.Z, direction.Y);
        if (!site.CollisionWorld.TryRaycast(origin, along, 400.0, out var hit))
            return null;
        return originWorld + directionWorld.Normalized() * (float)hit.Distance;
    }

    private readonly System.Collections.Generic.List<PlumeNodes> _plumeScratch = new();

    /// <summary>
    /// Plan 277: smoke and RCS puffs for this frame, after the vessel is posed (the plumes are placed by then). <paramref name="paused"/> is true while the sim is paused:
    /// this head has no pause of its own yet (the flight menu freezes the whole flight behind the hub, where no frame runs), so the player's loop passes false.
    /// </summary>
    private double UpdateEffects(double realDelta, double warp, bool paused)
    {
        if (_session is null || _vessel is null || _smoke is null || _rcsPuffs is null)
            return 0.0;
        var start = Time.GetTicksUsec();
        var index = DemoFreePlaySession.PrimaryVesselIndex;
        if (index >= 0 && index < _session.World.Vessels.Count
            && _bodies?.NodeFor(_session.World.Vessels[index].Vessel.DominantBodyId) is { } bodyRoot)
        {
            _plumeScratch.Clear();
            foreach (var plumes in _vessel.Plumes)
            {
                if (plumes is not null)
                    _plumeScratch.Add(plumes);
            }
            var radar = _effectsCheck?.RadarOverride ?? (_session.TryGetPrimaryAltitudes(out var r, out _) ? r : double.PositiveInfinity);
            var ambient = _session.PrimaryAmbientPressureAtm;
            var efLap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
            _smoke.SetQuality(EffectBudget.Level);
            _smoke.Step(bodyRoot, _camera, _plumeScratch, realDelta, warp, paused, ambient, radar);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fx.smoke", ref efLap);
            // Plan 361: a jet's continuous shimmer and vapour trail.
            _jetTrails?.Step(bodyRoot, _camera, _plumeScratch, realDelta, warp, paused, ambient,
                _session.TryGetPrimaryAltitudes(out _, out var asl) ? asl : 0.0, _vessel.AirspeedMetresPerSecond);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fx.jet-trails", ref efLap);
        }
        // Plans 610 and 646: the transonic collars and the re-entry plasma (PERIAPSIS_MACH_FX_FORCE="cond:plasma:orange[:warmth]" forces the levels, the harness's pictures).
        if (_machFx is not null && _plasmaFx is not null && _flowProfile is not null)
        {
            var fxLevels = default(AeroFxLevels);
            if (_session.PrimaryKind != Periapsis.Sim.World.VesselKind.Eva)
            {
                fxLevels = MachFxNodes.Forced ?? _session.PrimaryAeroFx(out _);
            }
            var fxLap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
            var fxFlow = _vessel.AirflowWorld;
            var fxHasFlow = fxFlow is { } f0 && f0.LengthSquared() > 1e-6f;
            // The outline is only worked while an air effect shows (or is fading out).
            if (fxHasFlow && (fxLevels.Condensation > 0.003 || fxLevels.Plasma > 0.003 || _machFx.VisibleCount > 0 || _plasmaFx.Visible))
                _flowProfile.Update(_vessel, fxFlow!.Value);
            var fxDelta = paused ? 0.0 : realDelta;
            _machFx.Step(_vessel, _flowProfile, fxHasFlow, fxLevels, fxDelta);
            _plasmaFx.Step(_vessel, _flowProfile, fxHasFlow ? fxFlow : null, fxLevels, _camera, _session.ThermalReadouts, _vessel.AirspeedMetresPerSecond, warp, fxDelta);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fx.mach", ref fxLap);
            if (_aeroFxScene is not null && Engine.GetProcessFrames() % 30 == 0)
                GD.Print($"[aerofx] cond {fxLevels.Condensation:F3} plasma {fxLevels.Plasma:F3} orange {fxLevels.Orange:F2} warmth {fxLevels.Warmth:F2} drawn {_plasmaFx.Intensity:F3} visible {_plasmaFx.Visible} collars {_machFx.VisibleCount} sparks {_plasmaFx.SparkCount} rate {_plasmaFx.SparkRate:F2} profile {_flowProfile.Valid} L {_flowProfile.Length:F2} R {_flowProfile.MaxRadius:F2} ablator {string.Join(",", _session.ThermalReadouts.Where(r => r.HasAblator).Select(r => $"{r.AblatorUnits:F3}/{r.AblatorMaxUnits:F0} T{r.Kelvin:F0}"))}");
        }
        // Plan 358: a person outside puffs from their jetpack's nozzles (the sim's EvaPackThrusters, duty from the keys held), not from the craft's last RCS step.
        var rcsLap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        if (_session.PrimaryKind == Periapsis.Sim.World.VesselKind.Eva)
            _rcsPuffs.Update(_vessel.Root, DemoFreePlaySession.EvaPackThrusters, _session.EvaPackDuty, null, paused ? 0.0 : realDelta);
        else
            _rcsPuffs.Update(_vessel.Root, _session.LastRcsThrusters, _session.LastRcsTranslationFiringThrusters, _session.LastRcsTorqueFiringThrusters, paused ? 0.0 : realDelta);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fx.rcs-puffs", ref rcsLap);
        // Plan 480 harness: PERIAPSIS_FX_EXPLODE="mass:fuel:reach:lateral;..." queues those destructions (kg, kg, m, m to the side of the craft) two scenario seconds in.
        if (!_fxExploded && _harness is not null && _harness.SimSeconds >= FxExplodeAtSeconds() && System.Environment.GetEnvironmentVariable("PERIAPSIS_FX_EXPLODE") is { Length: > 0 } explode)
        {
            _fxExploded = true;
            foreach (var item in explode.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var f = item.Split(':');
                if (f.Length == 4 && double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var mass) && double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var fuel)
                    && double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var reach) && double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var lateral))
                    _session.DebugQueueDestruction(mass, fuel, reach, lateral);
            }
        }
        // Plan 480: a fireball and a boom for what the ground destroyed this frame.
        var destructionLap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        if (_bodies is not null && _camera is not null)
            _destruction?.Update(_session, _bodies.NodeFor, _camera, _sound, paused ? 0.0 : realDelta);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fx.destruction", ref destructionLap);
        return (Time.GetTicksUsec() - start) / 1000.0;
    }

    private void BeginSiteCheck()
    {
        var bodyNode = _bodies?.NodeFor(_boot!.BodyId);
        BodyRecord? body = null;
        foreach (var b in _session!.World.Bodies)
        {
            if (b.Id == _session.PadBodyId)
                body = b;
        }
        if (_siteNodes is null || _vessel is null || _camera is null || bodyNode is null || body is null)
            throw new InvalidOperationException("site scenario needs the built space centre, the vessel, the camera and the home body");
        _siteCheck = new SiteCheck(
            _siteNodes, _vessel, bodyNode, _camera, _session, body.Value, _boot!.ElevationCatalog?.Sampler, _siteName,
            Path.GetDirectoryName(_harness!.OutputPath("json"))!, SaveShot, msg => GD.Print(msg), () => _ground?.UpNormal ?? Vector3.Up);
    }

    /// <summary>
    /// Plan 1765: the kas-cable picture's camera: beside the controlled craft, 9 m off its side and 3.5 m up, looking at the deck where the cable
    /// runs out of it (along the craft's own X axis, where the port craft stands). The craft's own axes give the frame; no site is needed.
    /// </summary>
    private void FrameKasCable()
    {
        if (_vessel is null || _camera is null)
            return;
        var basis = _vessel.Root.GlobalBasis;
        if (KasCableCheck.TowBarMode)
        {
            // Plan 2234: the tow bar's pad craft (a base, a core and the bar on its side) and the port beside it, from the side, fixed from the first frame.
            _kasHookBasis ??= basis;
            var fixedBasis = _kasHookBasis.Value;
            var aim = _vessel.Root.GlobalPosition + fixedBasis.Y * 0.6f;
            _camera.SetFreeView(aim + fixedBasis.Z * 7.0f + fixedBasis.Y * 1.2f, aim, fixedBasis.Y);
            return;
        }
        if (KasCableCheck.HookMode)
        {
            // Plan 2118: the winch craft is one body with a hook under it: a close view of the winch and the hook from the side.
            // Plan 2120: the view is fixed from the first frame (a craft that tips over must not turn the camera with it).
            _kasHookBasis ??= basis;
            basis = _kasHookBasis.Value;
            // PERIAPSIS_KAS_CAM_UP (metres, default -0.8) raises the aim point; PERIAPSIS_KAS_CAM_BACK (default 2.6) is the distance.
            var up = float.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_KAS_CAM_UP"), NumberStyles.Float, CultureInfo.InvariantCulture, out var u) ? u : -0.8f;
            var back = float.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_KAS_CAM_BACK"), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ? b : 2.6f;
            var below = _vessel.Root.GlobalPosition + basis.Y * up;
            _camera.SetFreeView(below + basis.Z * back + basis.X * (back * 0.3f) + basis.Y * 0.6f, below, basis.Y);
            return;
        }
        if (KasCableCheck.EvaMode)
        {
            // Plan 2125: close to the person (the root is the person's), a little above, so the carried connector and the cable behind are in the picture.
            // From behind the person, looking back along the cable toward the farthest other craft drawn (the winch's or the socket's: both are on the pad), the cable in view.
            var person = _vessel.Root.GlobalPosition;
            Godot.Vector3? target = null;
            var best = 0.0;
            var farUp = basis.Y;
            foreach (var (_, nodes) in _others?.Drawn ?? System.Array.Empty<(int, VesselNodes)>())
            {
                var d = person.DistanceTo(nodes.Root.GlobalPosition);
                if (d > best)
                {
                    best = d;
                    target = nodes.Root.GlobalPosition;
                    farUp = nodes.Root.GlobalBasis.Y;
                }
            }
            if (target is { } far && best > 3f)
            {
                // The person's own axes lie down (the figure is drawn in the model's); a craft standing on the pad has the world's up for its Y.
                var along = (far - person);
                along -= farUp * along.Dot(farUp);
                along = along.Normalized();
                _camera.SetFreeView(person - along * 3.0f + farUp * 1.8f, person + along * 4f + farUp * 0.4f, farUp);
                return;
            }
            var at = person + basis.Y * 0.6f;
            _camera.SetFreeView(at + basis.X * 3.0f + basis.Z * 3.0f + basis.Y * 2.2f, at, basis.Y);
            return;
        }
        var mid = _vessel.Root.GlobalPosition + basis.X * 2f;
        _camera.SetFreeView(mid + basis.Z * 9f + basis.Y * 3.5f, mid + basis.Y * 1f, basis.Y);
    }

    private void BeginLookCheck()
    {
        if (_siteNodes is null || _vessel is null || _camera is null || _sun is null || _hud is null)
            throw new InvalidOperationException($"{_harness!.Scenario} scenario needs the built space centre, the vessel, the camera, the sun and the HUD");
        _lookCheck = new LookCheck(
            _harness!.Scenario, _siteNodes, _vessel, _camera, _sun, _hud, _session!, Path.GetDirectoryName(_harness.OutputPath("json"))!,
            () => GetViewport().GetTexture().GetImage(), msg => GD.Print(msg));
    }

    private void BeginAtmosphereCheck()
    {
        if (_siteNodes is null || _vessel is null || _camera is null || _sun is null || _hud is null || _atmosphere is null || _boot is null || _session is null)
            throw new InvalidOperationException("atmosphere scenario needs the built space centre, the vessel, the camera, the sun, the HUD and the sky");
        var elevation = double.TryParse(_sunElevationArg, NumberStyles.Float, CultureInfo.InvariantCulture, out var e) ? e : AtmosphereCheck.DefaultSunElevationDegrees;
        _atmosphereCheck = new AtmosphereCheck(
            _siteNodes, _vessel, _camera, _sun, _hud, _atmosphere,
            () =>
            {
                var radius = 0.0;
                var ratio = 1.0;
                // Plan 1653: PERIAPSIS_ATMO_LIMB_BODY=<id> photographs another body's limb (a mod's cloud layer on it).
                var limbBody = int.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_ATMO_LIMB_BODY"), out var lb) ? lb : _boot.BodyId;
                foreach (var b in _lastHarnessFrame!.Bodies)
                {
                    if (b.Id == limbBody)
                        radius = b.RadiusMetres;
                }
                foreach (var b in _session.World.Bodies)
                {
                    if (b.Id == limbBody && b.AtmosphereVisual is { } visual && radius > 0)
                        ratio = AtmosphereRules.ShellRatio(radius, visual.OuterAltitudeMetres);
                }
                return (_bodies?.NodeFor(limbBody), radius, ratio);
            },
            elevation, Path.GetDirectoryName(_harness!.OutputPath("json"))!, () => GetViewport().GetTexture().GetImage(), msg => GD.Print(msg));
        _atmosphereCheck.StarWorld = () => _bodies?.NodeFor(1)?.GlobalPosition;
    }

    private void BeginTerrainCheck()
    {
        var sampler = _boot!.ElevationCatalog?.Sampler;
        var home = FindBody(_lastHarnessFrame!, _boot.BodyId);
        if (sampler is null || home is not { } body || _camera is null || _bodies is null)
            throw new InvalidOperationException("terrain scenario needs the elevation sampler, the home body and the camera");
        _terrainCheck = new TerrainCheck(
            _bodies, _camera, sampler, _boot.BodyId, body.RadiusMetres, Path.GetDirectoryName(_harness!.OutputPath("json"))!,
            () => (_padUp, _padEast), SaveShot, msg => GD.Print(msg),
            on =>
            {
                // The crack probe: magenta background, no shells, and no HUD over the picture.
                _atmosphere?.SetProbe(on);
                if (on)
                    _hudWasVisible = _hud?.Visible ?? false;
                if (_hud is not null)
                    _hud.Visible = !on && _hudWasVisible;
            });
    }

    private void BeginBodyLookCheck()
    {
        if (_terrainLodScenario)
        {
            var lodSampler = _boot!.ElevationCatalog?.Sampler;
            if (lodSampler is null || _camera is null || _bodies is null)
                throw new InvalidOperationException("terrain-lod scenario needs the elevation sampler and the camera");
            var lastFrame = _lastHarnessFrame!;
            _terrainLodCheck = new TerrainLodCheck(
                _bodies, _camera, lodSampler, _boot.BodyId, id => FindBody(lastFrame, id)?.RadiusMetres ?? 600_000.0, Path.GetDirectoryName(_harness!.OutputPath("json"))!, SaveShot, msg => GD.Print(msg),
                toSun => _sun?.SetWorldDirectionToSun(toSun));
            return;
        }
        var sampler = _boot!.ElevationCatalog?.Sampler;
        if (sampler is null || FindBody(_lastHarnessFrame!, _lookBodyId) is not { } body || _camera is null || _bodies is null)
            throw new InvalidOperationException("bodylook scenario needs the elevation sampler, the body, and the camera");
        // Plan 1499 measurement: -look-find <biome key|rough> picks the roughest place (elevation spread over +-5 km) of that biome, or of any biome, between 70 degrees north and south.
        if (_lookAt is null && ReadArg(OS.GetCmdlineUserArgs(), "-look-find") is { } findSpec)
            _lookAt = BodyLookCheck.FindRough(sampler, _boot.ElevationCatalog?.Biomes, _lookBodyId, body.RadiusMetres, findSpec, msg => GD.Print(msg));
        _bodyLookCheck = new BodyLookCheck(
            _bodies, _camera, sampler, _lookBodyId, body.RadiusMetres, Path.GetDirectoryName(_harness!.OutputPath("json"))!, SaveShot, msg => GD.Print(msg), toSun => _sun?.SetWorldDirectionToSun(toSun), _lookAt, _lookSun) { Tag = _lookTag, CustomHeights = _lookHeights, CustomPitches = _lookPitches, HeadingDegrees = _lookHeading, RealSun = ReadArg(OS.GetCmdlineUserArgs(), "-look-real-sun") == "1" };
    }

    private static double ParseDouble(string? text, double fallback) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private void FinishHarness(RenderFrameSnapshot frame)
    {
        _harnessReported = true;
        _harness!.WriteReport(
            frame, _boot!.BodyId, _bodies?.NodeFor(_boot.BodyId), _vessel!.Root, _boot.ResolvedCraftPath, _camera, _vessel,
            _terrainCheck?.Report(), _siteCheck?.Report() ?? _surfaceObjectsCheck?.Report() ?? _bodyLookCheck?.Report() ?? _terrainLodCheck?.Report() ?? _lookCheck?.Report() ?? _atmosphereCheck?.Report(), _effectsCheck?.Report() ?? _mirrorCheck?.Report() ?? _turnCheck?.Report() ?? _aeroStressCheck?.Report() ?? _wreckCheck?.Report() ?? _crashCheck?.Report() ?? _roverTerrainCheck?.Report() ?? _evaCheck?.Report() ?? _vesselsCheck?.Report() ?? _surfaceCheck?.Report() ?? _ivaCheck?.Report() ?? _gimbalSenseCheck?.Report() ?? _precisionCheck?.Report() ?? _asymPhysicsCheck?.Report() ?? _partCheck?.Report() ?? _animCheck?.Report(frame) ?? _navCheck?.Report() ?? _stagingCheck?.Report() ?? _warpCheck?.Report() ?? _resourcesCheck?.Report()
                ?? _soundCheck?.Report() ?? _partWindowCheck?.Report() ?? _messagesCheck?.Report() ?? _hudLayoutCheck?.Report() ?? _railFitCheck?.Report() ?? _kerFlightDragCheck?.Report() ?? _ascentCheck?.Report() ?? _mapCheck?.Report() ?? _manoeuvreCheck?.Report() ?? _fuelFlowCheck?.Report() ?? _cheatsCheck?.Report() ?? _transferCheck?.Report() ?? _glowCheck?.Report() ?? _mapPlumeCheck?.Report() ?? _modHeadCheck?.Report() ?? _scienceCheck?.Report() ?? _kalCheck?.Report(), others: _others);
        HarnessGuard.Reported();
        if (_terrainCheck is { Failed: true } || _bodyLookCheck is { Failed: true } || _terrainLodCheck is { Failed: true } || _surfaceObjectsCheck is { Failed: true } || _siteCheck is { Failed: true } || _lookCheck is { Failed: true } || _atmosphereCheck is { Failed: true } || _partCheck is { Failed: true } || _effectsCheck is { Failed: true } || _mirrorCheck is { Failed: true } || _turnCheck is { Failed: true } || _aeroStressCheck is { Failed: true } || _wreckCheck is { Failed: true } || _crashCheck is { Failed: true } || _roverTerrainCheck is { Failed: true } || _evaCheck is { Failed: true } || _vesselsCheck is { Failed: true } || _surfaceCheck is { Failed: true } || _ivaCheck is { Failed: true } || _gimbalSenseCheck is { Failed: true } || _precisionCheck is { Failed: true } || _asymPhysicsCheck is { Failed: true } || _animCheck is { Failed: true } || _navCheck is { Failed: true }
            || _fuelFlowCheck is { Failed: true } || _cheatsCheck is { Failed: true } || _mapPlumeCheck is { Failed: true } || _transferCheck is { Failed: true } || _stagingCheck is { Failed: true } || _warpCheck is { Failed: true } || _resourcesCheck is { Failed: true }
            || _soundCheck is { Failed: true } || _partWindowCheck is { Failed: true } || _messagesCheck is { Failed: true } || _hudLayoutCheck is { Failed: true } || _railFitCheck is { Failed: true } || _kerFlightDragCheck is { Failed: true } || _ascentCheck is { Failed: true } || _mapCheck is { Failed: true } || _manoeuvreCheck is { Failed: true } || _scienceCheck is { Failed: true } || _kalCheck is { Failed: true })
            _harnessFailed = true;
        if (_harness.SwitchedObjectsWrong > 0)
        {
            GD.PushError($"[Periapsis.Godot] harness: {_harness.SwitchedObjectsWrong} model objects of B9-switched parts are not drawn as the bound subtype says (switchedObjects in the report)");
            _harnessFailed = true; // plan 2121
        }
    }

    private void UpdateHud(double warp, double deltaSeconds)
    {
        if (_session is null || _hud is null) return;
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        // Plan 1599: each part of the HUD update is its own guard. An exception in one (a node whose orbit the maths refused) is logged once and must not stop
        // the frame: the keys, the pause menu and the message timers run after it.
        FlightHudSnapshot? snapshot = null;
        // Plan 1696: the readouts are drawn between the last two ticks, as the picture is (the plain snapshot when no blend is in force).
        GuardHud("hud.snapshot", () => snapshot = _session.BuildFlightHudSnapshotBlended());
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.build-snapshot", ref lap);
        if (snapshot is { } hud)
        {
            GuardHud("hud.refresh", () =>
            {
                // Plan 2029: the position row is the readouts mod's (its flight panel); the graphics setting reaches every flight panel.
                Periapsis.GodotHead.Mods.ModFlightPanels.SetCoordinatesVisible(SettingsOrOpen().Graphics.ShowCoordinates);

                if (_hud.Navball is { } navballView)
                {
                    navballView.BlendAlpha = _session.RenderBlendAlpha;
                    navballView.TickCounter = _session.PhysicsTicksTotal;
                }
                // The resource summary is built only while the panel is open: it is only needed to draw it.
                _hud.Refresh(hud, _session.CurrentStage, _session.RenderUniversalTime, warp,
                    _hud.ResourcesOpen ? _session.BuildResourceSummary() : null, _input?.RefusedRate);
            });
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.refresh", ref lap);

        // Plan 268: the one-shot events of the session as messages, the heat line for the hottest part, and the time the messages and windows count.
        GuardHud("hud.messages", () =>
        {
            _messageScratch.Clear();
            _messageFeed.Poll(_session, _messageScratch);
            foreach (var message in _messageScratch)
                _hud.Messages?.Show(message);
            _hud.Messages?.ShowToasts(_session.TakeCareerToasts());
            PumpContractDialogs();
        });
        GuardHud("hud.heat", () =>
        {
            var readouts = _vessel?.ForcedHeatRatio is { } forced ? ForcedThermalReadouts(forced) : _session.ThermalReadouts;
            var (level, text) = HeatWarning.Describe(readouts, _session.IsCrashed);
            _hud.Heat?.Set(level, text, readouts.Count > 0 ? readouts[0].Ratio : 0.0);
        });
        GuardHud("hud.stress", () =>
        {
            // Plan 1618: the structural load line, the overlay's tint and the drawn bend of a joint near its limit.
            var ratio = _session.StressWorstRatio;
            var title = ratio >= StructuralWarning.ShowRatio ? _session.StressWorstPartTitle : null;
            var (level, text) = StructuralWarning.Describe(ratio, title, _session.IsCrashed);
            _hud.Stress?.Set(level, text, ratio);
            _session.StressRatiosWanted = _stressOverlayOn;
            if (_vessel is { } stressVessel)
            {
                stressVessel.StressRatios = _stressOverlayOn ? _session.StressPartRatios : null;
                stressVessel.StressBends = _session.StressBends;
            }
        });
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.messages-heat-readouts", ref lap);
        GuardHud("hud.tick", () => _hud.Tick(deltaSeconds));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.tick", ref lap);
        GuardHud("hud.markers", () =>
        {
            // Plan 740: the target vessel marker.
            if (_hud.TargetMarker is { } targetMarker && _camera is not null && _focusFrame is { } markerFrame)
            {
                targetMarker.Visible = _map is not { Active: true };
                if (targetMarker.Visible)
                    targetMarker.Update(_camera, markerFrame);
            }
            // Plan 426: the survey waypoints near the vessel, over the ground.
            if (_hud.Waypoints is { } waypoints && _camera is not null && _focusFrame is { } waypointFrame && _map is not { Active: true })
                waypoints.Update(_camera, waypointFrame);
        });
        GuardHud("hud.poll-end", PollFlightEnd);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.poll-end", ref lap);
    }

    private readonly System.Collections.Generic.HashSet<string> _hudFailuresLogged = new();

    /// <summary>Plan 1599: the number of HUD guard exceptions swallowed (the harness reads it), and a hook that makes a named part throw (the harness's proof that the frame survives).</summary>
    public int HudFailureCount { get; private set; }

    /// <summary>Plan 1599: when set, the guard of that name throws before running (harness only).</summary>
    public string? HudFaultName { get; set; }

    /// <summary>Plan 1599: runs one part of the HUD update; an exception is counted and logged once per part and message, never rethrown.</summary>
    private void GuardHud(string name, Action action)
    {
        try
        {
            if (HudFaultName == name)
                throw new InvalidOperationException("injected HUD fault");
            action();
        }
        catch (Exception ex)
        {
            HudFailureCount++;
            if (_hudFailuresLogged.Add(name + "|" + ex.GetType().Name + "|" + ex.Message))
                GD.PushError($"[Periapsis.Godot] {name} failed (logged once, the frame goes on): {ex}");
        }
    }

    /// <summary>
    /// The heat scenario's forced temperature as a readout (plan 268): the first part with a temperature limit, at the forced ratio of that limit,
    /// so the indicator is fed through the same <see cref="HeatWarning"/> rule the readouts of the session are.
    /// </summary>
    private System.Collections.Generic.IReadOnlyList<PartThermalReadout> ForcedThermalReadouts(double ratio)
    {
        if (_session is null)
            return System.Array.Empty<PartThermalReadout>();
        var parts = _session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts;
        if (parts is not null)
        {
            foreach (var part in parts)
            {
                if (_session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, part.PartInstanceId) is { TemperatureLimitKelvin: { } limit } info)
                    return new[] { new PartThermalReadout(part.PartInstanceId, info.DisplayName, ratio * limit, limit, 1.0, 1.0) };
            }
        }
        return System.Array.Empty<PartThermalReadout>();
    }

    private void SaveShot(string path)
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(path);
        GD.Print(error == Error.Ok
            ? $"[Periapsis.Godot] screenshot saved: {path}"
            : $"[Periapsis.Godot] screenshot failed ({error}): {path}");
    }

    private static Periapsis.Sim.Presentation.RenderBodySnapshot? FindBody(RenderFrameSnapshot frame, int id)
    {
        foreach (var body in frame.Bodies)
        {
            if (body.Id == id)
                return body;
        }
        return null;
    }

    /// <summary>A rate in Hz after <paramref name="name"/> on the command line (plan 1494), or null when absent or not a number.</summary>
    private static double? ReadHz(string[] args, string name) =>
        double.TryParse(ReadArg(args, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var hz) ? hz : null;

    /// <summary>The value after <paramref name="name"/> on the user command line, or null.</summary>
    private static string? ReadArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
