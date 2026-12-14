// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.ModHost.Native.Engine;
using Periapsis.ModHost.Native.Game;
using Periapsis.Sim.Science;
using UnityEngine;
using DataNode = Periapsis.Data.Config.ConfigNode;
using StubNode = ConfigNode;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Where the active vessel is, as our sim sees it (plan 1610): what the host mirrors into the stand-in vessel each tick.
/// </summary>
/// <param name="BodyName">The body's name (as the body table and subjects key it).</param>
/// <param name="BodyHasAtmosphere">Whether the body has an atmosphere.</param>
/// <param name="AtmosphereDepth">The atmosphere's top, metres (0 without one).</param>
/// <param name="Situation">The vessel situation.</param>
/// <param name="Altitude">Height above sea level, metres.</param>
/// <param name="LatitudeDeg">Latitude, degrees.</param>
/// <param name="LongitudeDeg">Longitude, degrees.</param>
/// <param name="LandedAt">The facility it stands on (our biome key, e.g. LaunchPad), or empty.</param>
/// <param name="Biome">The biome under it (our biome name), or empty.</param>
public sealed record VesselView(string BodyName, bool BodyHasAtmosphere, double AtmosphereDepth, Vessel.Situations Situation, double Altitude, double LatitudeDeg, double LongitudeDeg, string LandedAt, string Biome);

/// <summary>
/// Plan 1610: one stand-in world: the engine loop, the bodies, the active vessel and the hooks into our data (experiment definitions,
/// body science values, the config database). Creating one resets the stand-ins' static state (they are global, as the original's are),
/// so only one world lives at a time.
/// </summary>
public sealed class NativeWorld
{
    private ExperimentCatalogue? _experiments;
    private BodyScienceTable? _bodies;
    private Func<string, string?>? _bodyShownNames;
    private readonly ConfigDatabase? _database;

    /// <summary>Plan 2185: the install root (the folder holding <c>GameData</c>) the database was read from, or null without one: a part's model is read from it.</summary>
    internal string? InstallRoot => _database is null ? null : Path.GetDirectoryName(_database.Root.TrimEnd('/', '\\'));
    private string _biome = "";

    /// <summary>Plan 1614: gives a world made without science data (the editor's first look at a part) the session's, once it has them.</summary>
    public void SupplyScience(ExperimentCatalogue? experiments, BodyScienceTable? bodies)
    {
        _experiments ??= experiments;
        _bodies ??= bodies;
    }

    /// <summary>
    /// Plan 2353: the internal body name → shown name map of the session (a planet pack's display names). Supplied with the science data; a body made
    /// before it arrives is renamed now. Only <c>displayName</c> changes: the internal <c>bodyName</c> stays the identity the mods look bodies up by.
    /// </summary>
    public void SupplyBodyNames(Func<string, string?>? shownNames)
    {
        if (shownNames is null)
            return;
        _bodyShownNames = shownNames;
        foreach (var body in FlightGlobals.fetch.bodies)
        {
            if (body is not null && body.bodyName is { } name)
                body.bodyDisplayName = ShownNameOf(name);
        }
    }

    /// <summary>Plan 2353: the name a mod reads for the body with internal name <paramref name="name"/> (unchanged when the session has no shown name for it).</summary>
    public string ShownNameOf(string name) => _bodyShownNames?.Invoke(name) is { Length: > 0 } shown ? shown : name;

    /// <param name="pluginRoot">Plan 1642: the root the mods see (<c>KSPUtil.ApplicationRootPath</c>) when it is not the content's (a copy of the mods'
    /// folders over a read-only install); null: the database's root.</param>
    public NativeWorld(ExperimentCatalogue? experiments, BodyScienceTable? bodies, ConfigDatabase? database, string? pluginRoot = null)
    {
        _experiments = experiments;
        _bodies = bodies;
        _database = database;
        Runtime = EngineRuntime.Reset();
        // Plan 2343: the ended world's objects are destroyed now; their handlers leave every event, as their OnDestroy would take them off.
        PeriapsisEventHandlers.PruneDestroyed();
        // Plan 2032: a new world starts from the engine's default skin; a mod that wrote into it in an earlier world does not change this one.
        UnityEngine.GUI.ResetDefaultSkin();
        // Plan 1784: the per-mod scopes are reported only while the frame profiler runs (a Stopwatch pair per message otherwise).
        EngineRuntime.PeriapsisScopeSink = Periapsis.Sim.Diagnostics.FrameProfiler.Enabled ? (name, ms) => Periapsis.Sim.Diagnostics.FrameProfiler.Add(name, ms) : null;
        // Plan 2076: counts go to their own channel (calls per frame, zero milliseconds), not into the frame's time.
        EngineRuntime.PeriapsisCountSink = Periapsis.Sim.Diagnostics.FrameProfiler.Enabled ? (name, n) => Periapsis.Sim.Diagnostics.FrameProfiler.Add(name, 0, n) : null;
        // Plan 1952: the scopes take the profiler's clock, so an allocation profile reads the KiB a scope allocated (the same milliseconds otherwise).
        EngineRuntime.PeriapsisScopeMark = Periapsis.Sim.Diagnostics.FrameProfiler.Enabled ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark : null;
        EngineRuntime.PeriapsisScopeSince = Periapsis.Sim.Diagnostics.FrameProfiler.Enabled ? Periapsis.Sim.Diagnostics.FrameProfiler.ElapsedSince : null;
        GameHooks.Reset();
        // Plan 1973: the editor's singleton holds the previous world's craft (its ship's parts, EditorShipTests' second-world failures). A new world has
        // none until an editor scene or a supplied craft makes one (every reader of it is null-safe); the framework shims forget the PluginData libraries
        // the previous world's mods loaded (TweakScale's "already loaded" check found the first world's copy and its scaler never started).
        EditorLogic.fetch = null;
        Periapsis.ModHost.Native.Shims.ShimHostState.ResetForWorld();
        FlightGlobals.ResetForHost();
        AlarmClockScenario.PeriapsisReset(); // plan 1642
        // Plan 1642: the map view is an object of the scene, with its orbit-line material (the alarm clock finds it by type and reads the material).
        MapView.PeriapsisCreate();
        FloatingOrigin.PeriapsisCreate(); // Plan 2332 (E2): the planet set's runway fix reads the scene's floating origin
        FlightGlobals.ready = true;
        HighLogic.LoadedSceneIsFlight = true;
        HighLogic.LoadedSceneIsEditor = false;
        HighLogic.LoadedScene = GameScenes.FLIGHT;
        GameHooks.GetExperiment = GetExperiment;
        GameHooks.GetSubject = GetSubject;
        GameHooks.DatabaseNode = DatabaseNode;
        GameHooks.DatabaseConfigs = DatabaseConfigs; // plan 1620
        GameHooks.RunPrefixes = HarmonyLib.Harmony.PeriapsisRunPrefixes; // plan 1636: the stand-ins' patch points
        if (database is not null)
        {
            // Plan 1621: resource densities (t/unit, as a resource definition gives them) for PartResourceLibrary; the stand-in engines weigh their propellants by them.
            IReadOnlyDictionary<string, double>? densities = null;
            GameHooks.ResourceDensity = name =>
            {
                densities ??= Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnit(database);
                return densities.TryGetValue(name, out var kg) ? kg / 1000.0 : 0.0;
            };
            // Plan 1626: the library's whole list (PartResourceLibrary.resourceDefinitions).
            GameHooks.ResourceNames = () =>
            {
                densities ??= Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnit(database);
                return densities.Keys;
            };
            PartResourceLibrary.ResetForHost();
        }
        if (database is not null)
            GameHooks.InstallRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(database.Root)) is { } root ? root + Path.DirectorySeparatorChar : null;
        // Plan 1622: PhysicsGlobals reads the install's Physics.cfg (top-level "key = value // comment" lines).
        if (GameHooks.InstallRoot is { } installRoot && File.Exists(Path.Combine(installRoot, "Physics.cfg")))
        {
            var physics = PhysicsCfgValues(Path.Combine(installRoot, "Physics.cfg"));
            GameHooks.PhysicsValue = key => physics.TryGetValue(key, out var v) ? v : null;
        }
        // Plan 1642, plan 1912: the mods see the plugin root, or the overlay when the install is the protected corpus. GameHooks.InstallRoot stays the
        // content's root (the install): textures and models are read from it, never written.
        ModWriteOverlay.ModsRootFor(GameHooks.InstallRoot, pluginRoot, null);
        // Plan 1771: the install's texture files are the engine's loaded textures (a search of every object finds them by url).
        GameDataTextures.All = () => GameDatabase.Instance.GameDataTextureStandIns();
        // Plan 1798: the install's texture catalogue is indexed on a worker now, so a body's scaled colour map is decoded only when a mod asks for it.
        if (GameHooks.InstallRoot is { } textureRoot)
            ScaledSpaceTextures.Preload(textureRoot);
        // Plan 1612: a mod's #LOC keys resolve through the install's dictionaries (the mods' Localization files included), in the active language.
        Periapsis.Data.Localization.LocalizationDictionary? dictionary = null;
        try
        {
            dictionary = database is null ? null : Periapsis.Data.Localization.LocalizationDictionary.FromDatabase(database);
        }
        catch (InvalidOperationException)
        {
            // Plan 1620: a folder with no dictionary at all (a test install of one mod): tags stay tags.
        }
        if (dictionary is not null)
        {
            // Plan 1619: Resolve falls back to en-us per key when the chosen language lacks it.
            // Plan 1652: a mod may name its own keys without the '#' (the aerodynamics mod's "FAREditorTitle" and 200-odd more in its Localization
            // files); a text without '#' that is a key of the dictionary is looked up too [C: its windows showed the bare keys].
            GameHooks.Localize = key =>
            {
                var lang = Periapsis.Data.Localization.LocalizationDictionary.ActiveLanguage;
                if (!string.IsNullOrEmpty(key) && key[0] != '#' && key.IndexOf(' ') < 0
                    && (dictionary.TryLookup(lang, key, out var own) || dictionary.TryLookup("en-us", key, out own)))
                    return own;
                return dictionary.Resolve(lang, key);
            };
            GameHooks.Language = Periapsis.Data.Localization.LocalizationDictionary.ActiveLanguage;
        }
        // Plan 1621: active canvases join every GUI pass as windows; an exception in them is logged as a script exception.
        Periapsis.ModHost.Native.Gui.CanvasUiRecorder.Install();
        Periapsis.ModHost.Native.Gui.CanvasUiRecorder.Reset();
        // Plan 1622: a mod's asset bundle is read here (type trees decoded, prefabs built as asset objects in this runtime).
        // Plan 2037: a reference into another file of the folder (a prefab's sprite in the icon bundle) resolves through the files beside it.
        UnityEngine.AssetBundle.PeriapsisReader = path => new Bundles.BundlePrefabs(Periapsis.Data.Bundles.BundleFile.Read(path), Bundles.BundleSiblings.In(path)).Assets();
        var runtime = Runtime;
        Periapsis.ModHost.Native.Gui.GuiRecorder.ContributorError = e => runtime.LogSink?.Invoke(LogKind.Exception, e.ToString());
        Planetarium.fetch = new Planetarium(); // plan 1611: Home is the first body mirrored; Sun stays null [H]
        // Plan 1820: the map camera exists from the start, as in the game (a mod reads its target in the tracking station).
        PlanetariumCamera.fetch = new GameObject("PlanetariumCamera").AddComponent<PlanetariumCamera>();
        Vessel = new GameObject("vessel").AddComponent<Vessel>();
        Vessel.protoVessel.vesselRef = Vessel; // plan 2322: the vessel's proto points at it, as the original's does
        // Until a craft claims it the placeholder is of unknown type, so a mod that walks every vessel does not take it for a craft (the background-
        // simulation mod simulated it at the body's centre in the hub and editor and threw every step).
        Vessel.vesselType = VesselType.Unknown;
        GiveMainBody(Vessel); // plan 1965
        Vessel.vesselTransform = Vessel.transform; // plan 1629
        Vessel.patchedConicSolver = Vessel.gameObject.AddComponent<PatchedConicSolver>(); // plan 1683
        FlightGlobals.fetch.vessels.Add(Vessel);
        FlightGlobals.fetch.activeVessel = Vessel;
        // Plan 1629: the flight camera and UI mode controller (fields the corpus binds); kept across scenes, as the game's are [P].
        FlightCamera.fetch = new GameObject("FlightCamera").AddComponent<FlightCamera>();
        // Plan 1665: the flight camera carries a camera (the aerodynamics mod's exposure pass adds its bounds renderer to `mainCamera.gameObject`).
        FlightCamera.fetch.mainCamera = FlightCamera.fetch.gameObject.AddComponent<UnityEngine.Camera>();
        FlightUIModeController.Instance = new GameObject("FlightUIModeController").AddComponent<FlightUIModeController>();
        UnityEngine.Object.DontDestroyOnLoad(FlightCamera.fetch.gameObject);
        UnityEngine.Object.DontDestroyOnLoad(FlightUIModeController.Instance.gameObject);
    }

    private static Dictionary<string, double> PhysicsCfgValues(string path)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        var depth = 0;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Split("//")[0].Trim();
            depth += line.Count(c => c == '{') - line.Count(c => c == '}');
            var eq = line.IndexOf('=');
            if (depth != 0 || eq <= 0)
                continue;
            if (double.TryParse(line[(eq + 1)..].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
                values[line[..eq].Trim()] = v;
        }
        return values;
    }

    /// <summary>The engine loop of this world.</summary>
    public EngineRuntime Runtime { get; }

    /// <summary>The active vessel.</summary>
    public Vessel Vessel { get; }

    /// <summary>
    /// Every stand-in vessel of this world: the active one and each sim vessel's own (<see cref="VesselFor"/>). A part sits on the vessel of its key, which
    /// is not always <see cref="Vessel"/>: the first key asked for is given that object, whichever key it is (an editor's throwaway vessel can take it first).
    /// </summary>
    public IEnumerable<Vessel> Vessels => new[] { Vessel }.Concat(_byKey.Values).Where(v => v != null).Distinct();

    /// <summary>The stand-in body of that name (made on first use, its science values from the body table).</summary>
    /// <summary>
    /// Plan 1629: a body the host's terrain covers gets its terrain system (<c>pqsController</c>: radius, range, heights through the host); one it does not
    /// keeps none, as a body without terrain has none [P]. The range is measured once per body.
    /// </summary>
    public void EnsureTerrain(CelestialBody body)
    {
        EnsureTerrainCore(body);
        EnsureKscCity(body); // plan 1857
    }

    /// <summary>
    /// Plan 1857: the stock sun object (<c>Sun.Instance</c>) names the star's body; Kopernicus's corona and shadow fix reads it, and it was null in the
    /// stand-in. The sun object is made with a placeholder star; the host's star replaces it when the bodies are mirrored.
    /// </summary>
    public static void EnsureSunInstance(CelestialBody star)
    {
        if (star == null)
            return;
        if (Sun.Instance == null)
            Sun.Instance = Sun.PeriapsisMakeInstance();
        Sun.Instance.sun = star;
        // Plan 1859: the sun flare is made the same way (Kopernicus's star patch reads SunFlare.Instance and copies its fields onto the flare it makes).
        if (SunFlare.Instance == null)
            SunFlare.Instance = SunFlare.PeriapsisMakeInstance();
        SunFlare.Instance.sun = star;
    }

    /// <summary>
    /// Plan 1857: the home body's terrain has a child named <c>KSC</c> carrying a stock city component, as the launch site's terrain does; Kopernicus's
    /// flags fix reads it and threw on the missing child. The city has no geometry in the stand-in.
    /// </summary>
    public static void EnsureKscCity(CelestialBody body)
    {
        if (body == null || !body.isHomeWorld || body.pqsController == null)
            return;
        var terrain = body.pqsController.transform;
        if (terrain.Find("KSC") != null)
            return;
        var ksc = new GameObject("KSC");
        ksc.transform.SetParent(terrain, false);
        ksc.AddComponent<PQSCity>();
    }

    /// <summary>Plan 1636: the host's ground flag per body name (<see cref="Periapsis.Sim.World.ExternalBody.HasSurface"/>), where it gave one.</summary>
    private Dictionary<string, bool> PeriapsisHasSurface { get; } = new(StringComparer.Ordinal);

    private void EnsureTerrainCore(CelestialBody body)
    {
        var hook = GameHooks.TerrainHeight;
        if (body.Radius <= 0)
            return;
        if (hook is null || body.pqsController == null && hook(body.bodyName, 0, 0) is null) // plan 1636: also a body the given terrain does not cover
        {
            // Plan 1636: outside a flight the host gives no terrain (the space centre). A body with ground still has a terrain system there: flat, at
            // its radius until terrain is given. Contract Configurator's HasSurface() is "has a terrain system", and its contract packs pick their
            // bodies by it; with none, every SCANsat contract type expanded to nothing [C: measured]. Which bodies have ground: the host's flag, else
            // every body but the root [H].
            if (body.pqsController == null && (PeriapsisHasSurface.TryGetValue(body.bodyName, out var ground) ? ground : !body.isStar))
            {
                var flat = new GameObject(body.bodyName + " PQS").AddComponent<PQS>();
                flat.transform.SetParent(body.transform, false);
                flat.PeriapsisBody = body;
                flat.radius = flat.radiusMin = flat.radiusMax = body.Radius;
                body.pqsController = flat;
            }
            return;
        }
        if (body.pqsController == null)
        {
            if (hook(body.bodyName, 0, 0) is null)
                return;
            var pqs = new GameObject(body.bodyName + " PQS").AddComponent<PQS>();
            pqs.transform.SetParent(body.transform, false);
            pqs.PeriapsisBody = body;
            body.pqsController = pqs;
        }
        // Plan 1636: a flat stand-in made before terrain came is measured again, once per terrain hook (plan 1784: not every frame; see PeriapsisMeasuredWith).
        if (System.Math.Abs(body.pqsController.radius - body.Radius) > 1e-6
            || System.Math.Abs(body.pqsController.radiusMax - body.pqsController.radiusMin) < 1e-9 && !ReferenceEquals(body.pqsController.PeriapsisMeasuredWith, hook))
        {
            body.pqsController.radius = body.Radius;
            body.pqsController.PeriapsisMeasureRange();
        }
    }

    public CelestialBody Body(string name)
    {
        foreach (var b in FlightGlobals.fetch.bodies)
            if (b.bodyName == name)
                return b;
        var body = new GameObject(name).AddComponent<CelestialBody>();
        body.bodyName = name;
        // Plan 2054: the display name a mod reads (a drop-down of bodies takes its option texts from it) was empty, so SystemHeat's body list had 32 blank
        // options. The stand-in's bodies are named in English as the stock game names them, so the display name is the name; plan 2353: the session's
        // shown name when a planet pack renames it (bodyName stays the internal name).
        body.bodyDisplayName = ShownNameOf(name);
        // Plan 1798: a stock body's scaled-space colour map is the main texture of its scaled renderer (SCANsat's visual map reads it).
        if (body.scaledBody?.GetComponent<ScaledSpaceFader>() is { } fader)
        {
            fader.PeriapsisMainTexture = () => ScaledSpaceTextures.For(name, GameHooks.InstallRoot); // the renderer is made here (plan 1966)
        }
        // Plan 1688: the original's numbering (BodyNumbering), not the order the host names them in; a body outside the stock system after them.
        var stock = BodyNumbering.StockIndexOf(name);
        body.flightGlobalsIndex = stock >= 0 ? stock : _nextAddedIndex++;
        PeriapsisIndexByName[name] = body.flightGlobalsIndex;
        if (_bodies?.Find(name) is { } v)
        {
            var p = body.scienceValues;
            p.LandedDataValue = (float)v.Landed;
            p.SplashedDataValue = (float)v.Splashed;
            p.FlyingLowDataValue = (float)v.FlyingLow;
            p.FlyingHighDataValue = (float)v.FlyingHigh;
            p.InSpaceLowDataValue = (float)v.InSpaceLow;
            p.InSpaceHighDataValue = (float)v.InSpaceHigh;
            p.RecoveryValue = (float)v.Recovery;
            p.flyingAltitudeThreshold = (float)v.FlyingAltitudeThreshold;
            p.spaceAltitudeThreshold = (float)v.SpaceAltitudeThreshold;
        }
        body.BiomeMap = new CBAttributeMapSO { name = name, Lookup = (lat, lon) => BiomeAt(body, lat, lon) };
        EnsureBiomes(body);
        // Kept in index order, so Bodies[i] is body i once the whole system is named (a mod indexes the list by flightGlobalsIndex).
        var list = FlightGlobals.fetch.bodies;
        var at = list.FindIndex(b => b.flightGlobalsIndex > body.flightGlobalsIndex);
        if (at < 0)
            list.Add(body);
        else
            list.Insert(at, body);
        // Plan 1842: the map camera's target list (Kopernicus's FixZooming indexes it) gets the body too, when the camera already exists.
        PlanetariumCamera.fetch?.AddBodyTarget(body);
        return body;
    }

    private int _nextAddedIndex = BodyNumbering.StockCount;

    /// <summary>Plan 1688: the stand-in's index of each body, by our body name (our id).</summary>
    public Dictionary<string, int> PeriapsisIndexByName { get; } = new(StringComparer.Ordinal);

    /// <summary>Plan 1685: the host's biome lists by body name (<see cref="Periapsis.Sim.World.IExternalModuleProvider.SupplyBiomes"/>); null: none given.</summary>
    internal static Func<string, IReadOnlyList<Periapsis.Sim.World.ExternalBiome>?>? BiomeLists;

    /// <summary>
    /// Plan 1685: a body the host has a biome map for gets that map: its attributes (name, display text, colour) in the map's order and a lookup through
    /// the host. Before, the stand-in map had no attributes, so a mod that matches <c>GetAtt</c>'s answer against <c>Attributes</c> found none (SCANsat's
    /// biome map: 383 NullReferenceExceptions in its cache build) [C]. A point where a mirrored vessel stands keeps that vessel's biome (the sim's answer).
    /// </summary>
    public void EnsureBiomes(CelestialBody body)
    {
        if (body.BiomeMap is not { } map || BiomeLists?.Invoke(body.bodyName) is not { Count: > 0 } list || GameHooks.BiomeIndex is not { } index)
            return;
        var attributes = new CBAttributeMapSO.MapAttribute[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            var b = list[i];
            attributes[i] = new CBAttributeMapSO.MapAttribute
            {
                name = b.Name, displayname = b.DisplayName, mapColor = new Color(b.R, b.G, b.B, 1f), value = list.Count > 1 ? (float)i / (list.Count - 1) : 0f,
            };
        }
        map.Attributes = attributes;
        const double deg = 180.0 / System.Math.PI;
        var bodyName = body.bodyName;
        map.IndexLookup = (lat, lon) => index(bodyName, lat * deg, lon * deg) ?? -1;
        map.VesselLookup = (lat, lon) => VesselBiomeAt(body, lat * deg, lon * deg);
    }

    private string? VesselBiomeAt(CelestialBody body, double latDeg, double lonDeg)
    {
        foreach (var (v, biome) in _biomes)
            if (v != null && v.mainBody == body && System.Math.Abs(v.latitude - latDeg) + System.Math.Abs(v.longitude - lonDeg) < 1e-3 && !string.IsNullOrEmpty(biome))
                return biome;
        return null;
    }

    /// <summary>
    /// Plan 1612: the biome at a point: the one mirrored for the loaded vessel over <paramref name="body"/> nearest that latitude and longitude (the
    /// stand-in holds no biome map; the sim's biome under each vessel is what it knows) <c>[H]</c>. Plan 1616: the map's lookup gets radians and the vessels
    /// hold degrees; the comparison mixed the two, so with two vessels the nearest was arbitrary (a hammer beside a pod 100 m away read the pod's biome).
    /// </summary>
    private string BiomeAt(CelestialBody body, double lat, double lon)
    {
        lat *= 180.0 / System.Math.PI;
        lon *= 180.0 / System.Math.PI;
        var best = _biome;
        var bestD = double.MaxValue;
        foreach (var (v, biome) in _biomes)
        {
            if (v == null || v.mainBody != body)
                continue;
            var d = System.Math.Abs(v.latitude - lat) + System.Math.Abs(v.longitude - lon);
            if (d < bestD)
            {
                bestD = d;
                best = biome;
            }
        }
        return best;
    }

    private readonly Dictionary<Vessel, string> _biomes = new();
    private readonly Dictionary<string, Vessel> _byKey = new(StringComparer.Ordinal);

    /// <summary>Plan 1633: the part prefabs made so far, by part name (<c>NativePartHost.PrefabOf</c>).</summary>
    internal readonly Dictionary<string, Part> _prefabs = new(StringComparer.Ordinal);
    private bool _firstClaimed;

    /// <summary>
    /// Plan 1612: the stand-in vessel of the sim's vessel <paramref name="key"/> (made on first use; the world's first vessel is given to the first key
    /// asked for, so a single-vessel caller sees no change).
    /// </summary>
    /// <summary>The key of the editor's throwaway vessel (a part described or built in the editor, never a flight craft).</summary>
    public const string EditorVesselKey = "#periapsis-editor";

    /// <summary>Plan 2360: the key of the editor ship's vessel (the craft being built); not a flight vessel either.</summary>
    public const string EditorShipVesselKey = "#periapsis-editor-ship";

    /// <summary>
    /// Plan 1965: a stand-in vessel always has a main body, as a real vessel does (the orbit's reference body; MechJeb's stage stats read it
    /// in every simulation). Set when the vessel is made, and when the body is known later. Takes the current or home body when none is given.
    /// </summary>
    internal static void GiveMainBody(Vessel vessel, CelestialBody? body = null)
    {
        if (vessel.mainBody == null)
            vessel.mainBody = body ?? FlightGlobals.currentMainBody ?? Planetarium.fetch?.Home;
    }

    /// <summary>
    /// Plan 2318: a stand-in takes its sim vessel's id when the key is one (the sim's Pid is a GUID in "N" form). The original's <c>Vessel.id</c> is the
    /// craft's own, kept when the craft goes unloaded and back; a mod keys its records by it (TAC's known vessels), so a stand-in made again for the same
    /// craft (a loaded one that left the load range is an unloaded one, with a new object) must keep the id, or the record is dropped as a vessel that no
    /// longer exists.
    /// </summary>
    private static void GiveSimIdentity(Vessel v, string key)
    {
        if (Guid.TryParseExact(key, "N", out var id))
            v.id = id;
    }

    /// <summary>
    /// Plan 1614 / 2318: the stand-in of a craft the loaded path mirrors (in the load range). An unloaded stand-in of the key stops being one here (the
    /// craft came into range), then the loaded stand-in is taken as <see cref="VesselFor"/> does.
    /// </summary>
    public Vessel VesselForLoaded(string key, string name)
    {
        DropUnloaded(key);
        return VesselFor(key, name);
    }

    /// <summary>Plan 2318: the stand-in of sim vessel <paramref name="key"/> (loaded or unloaded) if one is made, else null. Makes nothing.</summary>
    public Vessel? ExistingVessel(string key)
    {
        if (_byKey.TryGetValue(key, out var v) && v != null)
            return v;
        return _unloaded.TryGetValue(key, out var u) ? u.Vessel : null;
    }

    public Vessel VesselFor(string key, string name)
    {
        if (string.IsNullOrEmpty(key))
            return Vessel;
        if (_byKey.TryGetValue(key, out var v) && v != null)
            return v;
        // Plan 2318: a request or a lookup for a craft beyond the load range gets its unloaded stand-in, not a new one; a vessel coming into range is
        // dropped by VesselForLoaded (the loaded path). Dropping here removed the stand-in from FlightGlobals on a resource request, and TAC then
        // deleted the craft's record as a vessel that no longer exists.
        if (_unloaded.TryGetValue(key, out var kept) && kept.Vessel != null)
            return kept.Vessel;
        // Plan 1976: the editor's throwaway vessel neither takes the primary stand-in (a flight world whose editor described a part before the craft
        // claimed the primary made the editor's vessel the primary: lat 0, the craft's own vessel second) nor joins FlightGlobals.Vessels (the editor ship
        // is not a flight vessel in the original; the DMagic and TweakScale tests counted it as an unloaded craft and a third stand-in).
        // Plan 2360: the editor ship's vessel too (its key below); it was in FlightGlobals.Vessels, and the life-support mod stepped it as a flight vessel.
        var editor = key == EditorVesselKey || key == EditorShipVesselKey;
        if (!_firstClaimed && !editor)
        {
            _firstClaimed = true;
            v = Vessel;
            if (v.vesselType == VesselType.Unknown)
                v.vesselType = VesselType.Ship; // claimed: a craft now, no longer the placeholder
        }
        else
        {
            v = new GameObject("vessel").AddComponent<Vessel>();
            v.protoVessel.vesselRef = v; // plan 2322: the vessel's proto points at it, as the original's does
            v.vesselTransform = v.transform; // plan 1629
            v.patchedConicSolver = v.gameObject.AddComponent<PatchedConicSolver>(); // plan 1683: an autopilot's circularisation places a node
            if (!editor)
                FlightGlobals.fetch.vessels.Add(v);
        }
        if (!editor)
            GiveSimIdentity(v, key);
        v.vesselName = name ?? "";
        v.protoVessel.vesselName = v.vesselName;
        // Plan 1857: loaded only once the root part exists (the original sets loaded after its parts); a vessel still without parts waits for
        // PeriapsisRefreshRoot, so FAR's FixedUpdate in that window sees an unloaded vessel, not one with a null root.
        v.PeriapsisLoadFollowsRoot = true;
        v.loaded = v.rootPart != null;
        // Plan 1629: a vessel's parts start before its first mirror; a module reading its body in OnStart (SCANsat's altitude text) finds the current
        // or home body, which the mirror then corrects [H: the original's vessel has its body before its parts start].
        GiveMainBody(v); // plan 1965: the same fallback, for every creation path
        _byKey[key] = v;
        EnsureVesselModules(v); // plan 1624
        return v;
    }

    private readonly Dictionary<string, (Vessel Vessel, string Signature)> _unloaded = new(StringComparer.Ordinal);

    /// <summary>Plan 2118: the stand-in vessel made for <paramref name="oldKey"/> is the sim's vessel <paramref name="newKey"/> from now on (a decoupled piece got its id).</summary>
    public void RenameVessel(string oldKey, string newKey)
    {
        if (_byKey.Remove(oldKey, out var v))
            _byKey[newKey] = v;
    }

    /// <summary>Plan 2119 (slice 4): the key the stand-in <paramref name="vessel"/> was made for, or null for a vessel the flight does not hold (one a mod made itself).</summary>
    public string? KeyOf(Vessel vessel)
    {
        foreach (var entry in _byKey)
            if (ReferenceEquals(entry.Value, vessel))
                return entry.Key;
        return null;
    }

    /// <summary>Plan 2120: the stand-in vessel of <paramref name="key"/> is gone (a piece that was put back on its vessel): it leaves the world's lists and is destroyed.</summary>
    public void ForgetVessel(string key)
    {
        if (!_byKey.Remove(key, out var v) || v == null)
            return;
        FlightGlobals.fetch.vessels.Remove(v);
        UnityEngine.Object.Destroy(v.gameObject);
    }

    /// <summary>Plan 1625: the stand-in vessel the sim's vessel <paramref name="key"/> was claimed as (loaded), if any.</summary>
    public bool TryLoadedVessel(string key, out Vessel vessel)
    {
        if (_byKey.TryGetValue(key, out var v) && v != null)
        {
            vessel = v;
            return true;
        }
        vessel = null!;
        return false;
    }

    /// <summary>Plan 1614: the keys of the unloaded stand-in vessels now.</summary>
    public IReadOnlyCollection<string> UnloadedKeys => _unloaded.Keys;

    /// <summary>
    /// Plan 1614: the unloaded stand-in vessel of sim vessel <paramref name="key"/> (made on first use, <c>loaded</c> false, no parts, only its
    /// <c>protoVessel</c>). <paramref name="changed"/> is true when it was new or its saved form <paramref name="signature"/> differs from the last.
    /// </summary>
    public Vessel UnloadedVessel(string key, string name, string signature, out bool changed)
    {
        if (_unloaded.TryGetValue(key, out var kept) && kept.Vessel != null)
        {
            changed = kept.Signature != signature;
            _unloaded[key] = (kept.Vessel, signature);
            return kept.Vessel;
        }
        var v = new GameObject("vessel").AddComponent<Vessel>();
        v.protoVessel.vesselRef = v; // plan 2322: the unloaded stand-in's proto points at it (BackgroundResources keys its record on it)
        GiveSimIdentity(v, key);
        v.vesselName = name ?? "";
        v.protoVessel.vesselName = v.vesselName;
        v.loaded = false;
        GiveMainBody(v); // plan 1965: an unloaded vessel has a body too (the provider sets its own right after)
        FlightGlobals.fetch.vessels.Add(v);
        _unloaded[key] = (v, signature);
        changed = true;
        EnsureVesselModules(v); // plan 1624
        return v;
    }

    /// <summary>Plan 1614: takes the unloaded stand-in of <paramref name="key"/> out of the world (the vessel came into range, or left the game).</summary>
    public void DropUnloaded(string key)
    {
        if (!_unloaded.Remove(key, out var kept) || kept.Vessel == null)
            return;
        FlightGlobals.fetch.vessels.Remove(kept.Vessel);
        Runtime.Guard(() => UnityEngine.Object.DestroyImmediate(kept.Vessel.gameObject));
    }

    /// <summary>
    /// Plan 2312: a loaded stand-in that left the load range becomes the unloaded stand-in of the same key, the same object (the original keeps a
    /// vessel listed through its move to rails, and a mod that tracks the object by identity sees one vessel, not a removal and a new one).
    /// </summary>
    private Vessel? _holdEmpty;

    /// <summary>Plan 2312: while the stand-in is held, its last part leaving does not drop it (<see cref="EndHoldEmpty"/> decides).</summary>
    public void BeginHoldEmpty(Vessel v) => _holdEmpty = v;

    /// <summary>Plan 2312: ends the hold of <see cref="BeginHoldEmpty"/>.</summary>
    public void EndHoldEmpty() => _holdEmpty = null;

    public void KeepAsUnloaded(string key, Vessel v)
    {
        // Plan 2318: the primary stand-in (the first craft claimed) goes unloaded too; the craft it was made for is one object across the change.
        if (v == null || v.parts.Count > 0)
            return;
        _byKey.Remove(key);
        _unloaded[key] = (v, "");
        v.loaded = false;
    }

    /// <summary>Plan 1612: takes a stand-in vessel with no parts left out of the world (its sim vessel left the load range or lost the parts).</summary>
    public void DropIfEmpty(Vessel v)
    {
        if (v == null || v.parts.Count > 0 || v == Vessel || v == _holdEmpty)
            return;
        foreach (var k in _byKey.Where(kv => kv.Value == v).Select(kv => kv.Key).ToList())
            _byKey.Remove(k);
        _biomes.Remove(v);
        v.loaded = false;
        FlightGlobals.fetch.vessels.Remove(v);
        Runtime.Guard(() => UnityEngine.Object.DestroyImmediate(v.gameObject));
    }

    /// <summary>Writes the sim's view of the active vessel into the stand-in vessel.</summary>
    public void Mirror(VesselView view) => Mirror(Vessel, view, active: true);

    /// <summary>Plan 1612: writes the sim's view of one vessel into its stand-in; the active one also sets the current body and the active vessel.</summary>
    public void Mirror(Vessel vessel, VesselView view, bool active)
    {
        var body = Body(view.BodyName);
        body.atmosphere = view.BodyHasAtmosphere;
        body.atmosphereDepth = view.AtmosphereDepth;
        if (active)
        {
            FlightGlobals.currentMainBody = body;
            FlightGlobals.fetch.activeVessel = vessel;
            _biome = view.Biome ?? "";
        }
        Planetarium.fetch.Home ??= body;
        vessel.mainBody = body;
        vessel.situation = view.Situation;
        vessel.Landed = view.Situation is Vessel.Situations.LANDED or Vessel.Situations.PRELAUNCH;
        vessel.Splashed = view.Situation == Vessel.Situations.SPLASHED;
        vessel.altitude = view.Altitude;
        vessel.latitude = view.LatitudeDeg;
        vessel.longitude = view.LongitudeDeg;
        vessel.landedAt = view.LandedAt ?? "";
        // Plan 1629: height over the ground from our terrain (the sea where the ground is below it [P]); without terrain, over sea level as before.
        var ground = GameHooks.TerrainHeight?.Invoke(body.bodyName, view.LatitudeDeg, view.LongitudeDeg) ?? 0.0;
        vessel.terrainAltitude = ground;
        vessel.radarAltitude = view.Altitude - System.Math.Max(ground, 0.0);
        vessel.heightFromTerrain = vessel.radarAltitude < 10000 ? (float)vessel.radarAltitude : -1f; // -1 out of the ground's range [H: the range]
        vessel.orbit.referenceBody = body;
        _biomes[vessel] = view.Biome ?? "";
    }

    /// <summary>Plan 1612: our frame (x, y, z) in the stand-in world, which is Y-up: the second and third axes swap <c>[H]</c>.</summary>
    public static Vector3 ToWorld(double x, double y, double z) => new((float)x, (float)z, (float)y);

    /// <summary>
    /// Plan 1686: a body's spin vector in the world's axes. Ours turns about the inertial +Z at 2π/period (<c>BodyFixedFrame.SurfaceVelocity</c>); the map
    /// into the world may reflect (the default swaps two axes), and a spin is an axial vector, so it takes the map's determinant: then
    /// ω_world × r_world is the world image of ω × r, the ground's velocity [C: <c>ModAutopilotTests</c>].
    /// </summary>
    public static Vector3d SpinInWorld(double rotationPeriod, Func<(double X, double Y, double Z), Vector3>? toWorld)
    {
        if (System.Math.Abs(rotationPeriod) < 1e-9)
            return new Vector3d(0, 0, 0);
        Vector3 Map((double, double, double) d) => toWorld is null ? ToWorld(d.Item1, d.Item2, d.Item3) : toWorld(d);
        var o = Map((0, 0, 0));
        var ex = Map((1, 0, 0)) - o;
        var ey = Map((0, 1, 0)) - o;
        var ez = Map((0, 0, 1)) - o;
        var det = Vector3.Dot(ex, Vector3.Cross(ey, ez));
        var w = 2.0 * System.Math.PI / rotationPeriod * System.Math.Sign(det);
        return new Vector3d(ez.x * w, ez.y * w, ez.z * w);
    }

    /// <summary>
    /// Plan 1612: every body of the sim: size, gravity, spin, atmosphere, its orbit around its parent and its place, relative to <paramref name="origin"/>
    /// (the active vessel: the floating origin the original also keeps <c>[P]</c>). The root (no parent) is <see cref="Planetarium.Sun"/>.
    /// </summary>
    public void MirrorBodies(IReadOnlyList<Periapsis.Sim.World.ExternalBody> bodies, (double X, double Y, double Z) origin,
        Func<(double X, double Y, double Z), Vector3>? toWorld = null)
    {
        var steps = MirrorBodiesSteps(bodies, origin, toWorld);
        while (steps.MoveNext())
        {
        }
    }

    /// <summary>
    /// Plan 2098: <see cref="MirrorBodies"/> as an enumerator that yields before each body is made (the index of the body that runs next): making a body
    /// runs the mods' own code for it (Kopernicus, the visual-enhancement mod: 0.1 to 1.7 s a body in the 59-folder set, 4.7 s of the 17), so the head can
    /// draw a frame between two bodies. The work and its order are those of the one-call form.
    /// </summary>
    public IEnumerator<int> MirrorBodiesSteps(IReadOnlyList<Periapsis.Sim.World.ExternalBody> bodies, (double X, double Y, double Z) origin,
        Func<(double X, double Y, double Z), Vector3>? toWorld = null)
    {
        // Plan 2353: the bodies' shown names (a planet pack's displayName) are known before any body is made, so each one is made with its name.
        var shownNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var b in bodies)
        {
            if (b.ShownName is { Length: > 0 } shown && shown != b.Name)
                shownNames[b.Name] = shown;
        }
        if (shownNames.Count > 0)
            SupplyBodyNames(name => shownNames.TryGetValue(name, out var shown) ? shown : null);
        var next = 0;
        foreach (var b in bodies)
        {
            yield return next++;
            var body = Body(b.Name);
            body.PeriapsisSetGravity(b.Radius, b.GravParameter); // plan 1626: radius, mu, GeeASL, Mass
            body.rotationPeriod = b.RotationPeriod;
            body.rotates = Math.Abs(b.RotationPeriod) > 1e-9;
            body.atmosphere = b.HasAtmosphere;
            body.atmosphereDepth = b.AtmosphereTop;
            // Plan 2360: the home world's air holds oxygen (the life-support mod's crew breathe it there and use no tank). [H] No body data this repository
            // reads carries the flag (docs/09 §intakes); another body's air is taken as not breathable.
            body.atmosphereContainsOxygen = b.HasAtmosphere && b.Home;
            var d =(b.Position.X - origin.X, b.Position.Y - origin.Y, b.Position.Z - origin.Z);
            body.transform.position = toWorld is null ? ToWorld(d.Item1, d.Item2, d.Item3) : toWorld(d);
            body.angularVelocity = SpinInWorld(b.RotationPeriod, toWorld);
            var o = body.orbit;
            o.semiMajorAxis = b.SemiMajorAxis;
            o.eccentricity = b.Eccentricity;
            o.inclination = b.InclinationDeg;
            o.LAN = b.LanDeg;
            o.argumentOfPeriapsis = b.ArgumentOfPeriapsisDeg;
            o.meanAnomalyAtEpoch = b.MeanAnomalyAtEpoch;
            o.epoch = b.Epoch;
            if (b.Parent is null)
            {
                Planetarium.fetch.Sun = body;
                EnsureSunInstance(body); // plan 1857
            }
            body.isHomeWorld = b.Home; // plan 1617
            if (b.Home)
                Planetarium.fetch.Home = body; // plan 1627: outside a flight too (SCANsat's controller reads the home body at start)
            body.isStar = b.Parent is null; // plan 1622
            body.bodyTransform = body.transform;
            if (b.HasSurface is { } hasSurface)
                PeriapsisHasSurface[b.Name] = hasSurface;
            EnsureTerrain(body);
        }
        foreach (var b in bodies)
        {
            if (b.Parent is null)
                continue;
            var body = Body(b.Name);
            var parent = Body(b.Parent);
            body.orbit.referenceBody = parent;
            if (parent.gravParameter > 0.0 && b.SemiMajorAxis > 0.0)
                body.orbit.period = 2.0 * System.Math.PI * System.Math.Sqrt(b.SemiMajorAxis * b.SemiMajorAxis * b.SemiMajorAxis / parent.gravParameter);
            if (!parent.orbitingBodies.Contains(body))
                parent.orbitingBodies.Add(body);
        }
        // The fields a mod reads that follow from mass, radius, spin and the orbit (density, 1/spin, solar day: the background-simulation mod's flux and sun sampling).
        foreach (var b in bodies)
            Body(b.Name).PeriapsisDerive();
        // Plan 1636: the progress tree has a subtree per body.
        ProgressTracking.Instance.PeriapsisSetBodies(FlightGlobals.fetch.bodies, Planetarium.fetch.Home);
        // Plan 1820: the placeholder active vessel (made by the constructor, before any craft is mirrored) is the active vessel in the hub and the
        // tracking station too, and every vessel has a main body in the game. Kerbal Engineer's simulation processor reads
        // ActiveVessel.mainBody.gravParameter every frame, and threw on the null (733 logged lines in one tour).
        var placeholder = FlightGlobals.fetch.activeVessel;
        if (placeholder != null && placeholder.mainBody == null && Planetarium.fetch.Home != null)
            placeholder.mainBody = Planetarium.fetch.Home;
        // Plan 1820: the map camera starts on the home body, as the game's does; the head does not mirror the map's focus [H]. Kerbal Engineer's
        // rendezvous readouts read the camera's target in the tracking station and threw on the null (486 logged lines in one tour).
        if (PlanetariumCamera.fetch.target == null && Planetarium.fetch.Home != null)
        {
            var focus = new GameObject("MapObject").AddComponent<MapObject>();
            focus.type = MapObject.ObjectType.CelestialBody;
            focus.celestialBody = Planetarium.fetch.Home;
            PlanetariumCamera.fetch.target = focus;
        }
    }

    /// <summary>One physics tick and frame of the stand-in world.</summary>
    public void Tick(double seconds)
    {
        // Plan 1927: PERIAPSIS_MOD_LAPS=1 (with the frame profiler) names the vessel-module steps that run before the engine's tick.
        var lap = ModLaps ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        // Plan 2119 (slice 2): the planetarium camera is enabled while the map is shown (the game's is; KIS reads it to not take its keys in the map view, IL of
        // ModuleKISInventory.UpdateKey). The head's map state is the hook's.
        if (PlanetariumCamera.fetch != null)
            PlanetariumCamera.fetch.enabled = Periapsis.ModHost.Native.Game.GameHooks.MapViewOpen;
        // Plan 1968: one culture pass for the vessel steps and the tick (the steps before Runtime.Tick guard their modules too).
        using var culture = Periapsis.ModHost.Native.Engine.EngineRuntime.EnterModCulturePass();
        RefreshVesselModuleActivation();
        if (ModLaps)
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("mod.tick.refresh-activation", ref lap);
        SyncRootlessVesselModules();
        if (ModLaps)
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("mod.tick.sync-rootless", ref lap);
        Runtime.Tick((float)seconds);
        // Plan 1967: the harness's mouse edges are seen by this tick's Updates only.
        UnityEngine.Input.PeriapsisEndFrame();
    }

    private static readonly bool ModLaps = System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_LAPS") == "1";

    private readonly HashSet<Vessel> _rootless = new();

    /// <summary>
    /// Plan 1922: a vessel module runs only while its vessel has a root part (the original's part-less or unloaded vessel has no root, and its
    /// modules do not run). <see cref="RefreshVesselModuleActivation"/> reacts only to a change of the loaded flag, so a vessel that stays loaded
    /// while its last part leaves kept FAR's <c>FixedUpdate</c> running on a null root (KSPCommunityFixes <c>HasModuleImplementingFast</c>, 1 NRE in
    /// the MechJeb ascent, plan 1917). Acts only on a change of root presence, so it costs nothing on a steady vessel.
    /// </summary>
    private void SyncRootlessVesselModules()
    {
        if (_vesselModuleTypes.Count == 0)
            return;
        if (_rootless.Count > 0)
            _rootless.RemoveWhere(v => v == null || !_byKey.ContainsValue(v));
        foreach (var v in _byKey.Values)
        {
            if (v == null)
                continue;
            if (v.rootPart == null)
            {
                if (!_rootless.Add(v))
                    continue;
                foreach (var m in v.gameObject.GetComponents<VesselModule>())
                    Runtime.Guard(() => m.enabled = false);
            }
            else if (_rootless.Remove(v))
            {
                foreach (var m in v.gameObject.GetComponents<VesselModule>())
                    Runtime.Guard(() => m.enabled = Runs(m, v));
            }
        }
    }

    private readonly Dictionary<Vessel, bool> _loadedSeen = new();

    /// <summary>
    /// Plan 1647: a vessel whose loaded state changed since its modules were attached has them enabled or disabled again by the same rule
    /// (<see cref="EnsureVesselModules"/>). A vessel the flight marked loaded after its modules were added kept them disabled before, and a disabled
    /// module never starts: the heat mod's vessel module never made its simulator, so no heat loop ran [C: its simulator null, both flags false, until
    /// this]. [P: the original switches a vessel's modules when it loads and unloads.]
    /// </summary>
    private void RefreshVesselModuleActivation()
    {
        if (_vesselModuleTypes.Count == 0)
            return;
        foreach (var v in _byKey.Values)
        {
            if (v == null || _loadedSeen.TryGetValue(v, out var was) && was == v.loaded)
                continue;
            var first = !_loadedSeen.ContainsKey(v);
            _loadedSeen[v] = v.loaded;
            foreach (var m in v.gameObject.GetComponents<VesselModule>())
            {
                Runtime.Guard(() => m.enabled = Runs(m, v));
                // Plan 1665: a module hears its vessel load and unload (the aerodynamics mod subscribes to the vessel's modification event in
                // OnLoadVessel, its published source; without it its voxel model was never made) [P: the original calls them on the load change].
                if (v.loaded)
                    Runtime.Guard(m.OnLoadVessel);
                else if (!first)
                    Runtime.Guard(m.OnUnloadVessel);
            }
        }
        // Plan 1665: a loaded vessel whose part count changed (its parts built, a part added or gone) raises the vessel's standard modification event, which
        // the original raises for part count changes and docking [P: the public modding reference]; the aerodynamics mod rebuilds its voxel model on it.
        foreach (var v in _byKey.Values)
        {
            if (v == null || !v.loaded || v.parts.Count == 0 || _partCountSeen.TryGetValue(v, out var n) && n == v.parts.Count)
                continue;
            _partCountSeen[v] = v.parts.Count;
            ShowHeatPartWindows(v);
            Runtime.Guard(() => GameEvents.onVesselStandardModification.Fire(v));
        }
    }

    private readonly Dictionary<Vessel, int> _partCountSeen = new();

    /// <summary>
    /// Plan 1883: a flight part that carries a SystemHeat module gets a part-window stand-in (<see cref="Part.PartActionWindow"/>, active), as a player
    /// with its window open does. The heat mod's <c>Update</c> writes its readout strings (system and loop temperature, flux) only while
    /// <c>part.IsPAWVisible()</c>, and the host has no KSP part window, so those strings stayed "-" while the loop itself ran (1 loop, 2 members, 287.6 K
    /// rising to 290.6 K in 10 s, measured). Run once per part-count change, not every frame. [H: the stand-in is the window's only effect the mod reads.]
    /// </summary>
    private static void ShowHeatPartWindows(Vessel v)
    {
        foreach (var p in v.parts)
        {
            if (p == null || p.PartActionWindow != null)
                continue;
            if (!p.GetComponents<PartModule>().Any(m => m.GetType().Name == "ModuleSystemHeat"))
                continue;
            p.PartActionWindow = new GameObject("PartActionWindow").AddComponent<UIPartActionWindow>();
        }
    }

    /// <summary>
    /// Plan 1624/1647: whether a vessel module runs: its activation covers the vessel's state (loaded: <c>LoadedVessels</c>, else <c>UnloadedVessels</c>),
    /// or the flight scene with <c>FlightScene</c> for a loaded vessel, and <c>ShouldBeActive()</c> says so. Plan 1647 added the flight-scene case: the heat
    /// mod's vessel module asks for flight scene and unloaded vessels and never ran on the loaded flight vessel [C: measured, its activation read as
    /// FlightScene | UnloadedVessels]. [P: the flags' meaning; the values are [H] as before.]
    /// </summary>
    private static bool Runs(VesselModule m, Vessel v)
    {
        var act = (int)m.GetActivation();
        var needed = v.loaded ? (int)VesselModule.Activation.LoadedVessels : (int)VesselModule.Activation.UnloadedVessels;
        if (v.loaded && HighLogic.LoadedSceneIsFlight)
            needed |= (int)VesselModule.Activation.FlightScene;
        return (act & needed) != 0 && m.ShouldBeActive();
    }

    private IReadOnlyList<Type> _vesselModuleTypes = Array.Empty<Type>();

    /// <summary>
    /// Plan 1624: the mods' vessel module classes are added to every stand-in vessel now in the world and to each one made later (the modder API reference:
    /// vessel modules are added to every vessel). Each gets <c>Awake</c> at once and <c>Start</c> on the next tick; it is enabled (receives
    /// <c>FixedUpdate</c>/<c>Update</c>) when its <c>GetActivation()</c> covers the vessel's state (loaded: <c>LoadedVessels</c>, else
    /// <c>UnloadedVessels</c>) and <c>ShouldBeActive()</c> says so [H: the flags' values and the exact rule].
    /// </summary>
    public void AttachVesselModules(IReadOnlyList<Type> types)
    {
        _vesselModuleTypes = types ?? Array.Empty<Type>();
        // Only vessels the sim has claimed (a flight's loaded and unloaded vessels): the world's spare vessel outside a flight gets none.
        foreach (var v in _byKey.Values.Concat(_unloaded.Values.Select(u => u.Vessel)).ToList())
            EnsureVesselModules(v);
    }

    /// <summary>Plan 1624: the vessel module of type <paramref name="typeName"/> (simple or full name) on <paramref name="v"/>, or null.</summary>
    public static VesselModule? VesselModuleOf(Vessel v, string typeName) =>
        v?.gameObject.GetComponents<VesselModule>().FirstOrDefault(m => m.GetType().Name == typeName || m.GetType().FullName == typeName);

    private void EnsureVesselModules(Vessel v)
    {
        if (v == null || _vesselModuleTypes.Count == 0)
            return;
        foreach (var t in _vesselModuleTypes)
        {
            if (v.gameObject.GetComponent(t) != null)
                continue;
            Runtime.Guard(() =>
            {
                var m = (VesselModule)v.gameObject.AddComponent(t);
                m.vessel = v;
                // Plan 2332 (E3): the vessel's own list of its modules (Vessel.vesselModules), as the original keeps it. The fuel mod's tank module finds
                // its flight integrator there at its start; the list stayed empty, and its physics step read a null integrator every frame.
                if (!v.vesselModules.Contains(m))
                    v.vesselModules.Add(m);
                m.enabled = Runs(m, v);
                // Plan 1673: a module added to a vessel whose load was already seen hears the load now (RefreshVesselModuleActivation reports a load
                // change only). A flight entered from the editor saw the vessel loaded before the flight attached the modules, so the aerodynamics
                // mod's vessel module never got OnLoadVessel and never built its model [C: -harness editor-part-mods -mods-aero-fly, setup False].
                if (v.loaded && _loadedSeen.TryGetValue(v, out var seen) && seen)
                    m.OnLoadVessel();
            });
        }
    }

    private ScienceExperiment? GetExperiment(string id)
    {
        // Outside a flight no catalogue is supplied: read it from the patched database (the background-simulation mod builds its science database at load).
        if (_experiments is null && _database is not null)
            _experiments = ExperimentCatalogue.FromDatabase(_database);
        if (_experiments?.Find(id) is not { } d)
            return null;
        return new ScienceExperiment
        {
            id = d.Id,
            experimentTitle = d.Title,
            baseValue = (float)d.BaseValue,
            scienceCap = (float)d.ScienceCap,
            dataScale = (float)d.DataScale,
            situationMask = (uint)d.SituationMask,
            biomeMask = (uint)d.BiomeMask,
            requireAtmosphere = d.RequireAtmosphere,
            requireNoAtmosphere = d.RequireNoAtmosphere,
            requiredExperimentLevel = (float)(d.RequiredExperimentLevel ?? 0.0),
        };
    }

    /// <summary>The subject by our rules (<see cref="ScienceSubjects.Build"/>): the id, the body's multiplier for the situation, the cap.</summary>
    private ScienceSubject? GetSubject(ScienceExperiment exp, ExperimentSituations sit, CelestialBody body, string biome)
    {
        if (_experiments?.Find(exp.id) is not { } d || body is null)
            return null;
        var situation = (ScienceSituation)(int)sit;
        var subject = ScienceSubjects.Build(d, body.bodyName, situation, biome);
        var multiplier = _bodies?.Find(body.bodyName)?.MultiplierFor(situation.ToMask()) ?? 1.0;
        return new ScienceSubject(subject.Id, d.Title, (float)d.DataScale, (float)multiplier, (float)(d.ScienceCap * multiplier));
    }

    /// <summary>Plan 1620: every top-level node named <paramref name="type"/>, with its url (the file's path under GameData without <c>.cfg</c>, then the type).</summary>
    private List<(string, StubNode)>? DatabaseConfigs(string type)
    {
        if (_database is null || string.IsNullOrEmpty(type))
            return null;
        var list = new List<(string, StubNode)>();
        foreach (var n in _database.TopLevel(type))
        {
            var rel = n.File.RelativePath.Replace('\\', '/');
            if (rel.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                rel = rel[..^4];
            list.Add((rel + "/" + type, Localized(NodeConvert.ToStub(n.Node))));
        }
        // Plan 2024: the database is the install's, so a node a mod wrote into its own GameData file (a file the install does not have) is added here.
        // Kerbal Changelog saves its seen versions this way (KerbalChangelogSettings.cfg); the next start must read them back.
        foreach (var (url, node) in WrittenNodes())
            if (node.Name.Trim() == type)
                list.Add((url, Localized(NodeConvert.ToStub(node))));
        return list;
    }

    private List<(string Url, DataNode Node)>? _writtenNodes;

    /// <summary>
    /// Plan 2024: the top-level nodes of the config files the mods wrote in the run's overlay (<see cref="ModWriteOverlay.ModsRoot"/>) that the install does
    /// not have, read once per world. Only files a mod created are read: a corpus file's nodes (with ModuleManager's patches) are the database's.
    /// </summary>
    private List<(string Url, DataNode Node)> WrittenNodes()
    {
        if (_writtenNodes is not null)
            return _writtenNodes;
        _writtenNodes = new List<(string Url, DataNode Node)>();
        var overlay = ModWriteOverlay.ModsRoot;
        var install = GameHooks.InstallRoot;
        if (overlay is null || install is null)
            return _writtenNodes;
        var overlayData = System.IO.Path.Combine(overlay, "GameData");
        var installData = System.IO.Path.Combine(install, "GameData");
        if (!System.IO.Directory.Exists(overlayData))
            return _writtenNodes;
        foreach (var file in System.IO.Directory.EnumerateFiles(overlayData, "*.cfg", System.IO.SearchOption.AllDirectories))
        {
            var rel = System.IO.Path.GetRelativePath(overlayData, file);
            if (System.IO.File.Exists(System.IO.Path.Combine(installData, rel)))
                continue;
            var parsed = Periapsis.Data.Config.ConfigParser.ParseFile(file).File;
            if (parsed is null)
                continue;
            var url = rel.Replace('\\', '/');
            url = url[..^4];
            foreach (var node in parsed.Nodes)
                _writtenNodes.Add((url + "/" + node.Name.Trim(), node));
        }
        return _writtenNodes;
    }

    /// <summary>A database node by url: the file's path under GameData without <c>.cfg</c>, then the top node's name.</summary>
    private StubNode? DatabaseNode(string url)
    {
        if (_database is null || string.IsNullOrEmpty(url))
            return null;
        var cut = url.LastIndexOf('/');
        if (cut <= 0)
            return null;
        var path = url[..cut] + ".cfg";
        var nodeName = url[(cut + 1)..];
        foreach (var f in _database.ParsedFiles)
            if (string.Equals(f.RelativePath, path, StringComparison.OrdinalIgnoreCase))
                foreach (var n in f.File!.Nodes)
                    if (n.Name == nodeName)
                        return Localized(NodeConvert.ToStub(n));
        // Plan 1622: Dynamic Battery Storage asks for "DynamicBatteryStorage/DYNAMICBATTERYSTORAGE" (its folder and the node, no file) and finds its
        // settings in the original. A url whose path names a folder matches the first such top-level node in a file under it [H: the original's rule].
        var folder = url[..cut] + "/";
        foreach (var f in _database.ParsedFiles)
            if (f.RelativePath.Replace('\\', '/').StartsWith(folder, StringComparison.OrdinalIgnoreCase) && f.File is { } file)
                foreach (var n in file.Nodes)
                    if (n.Name == nodeName)
                        return Localized(NodeConvert.ToStub(n));
        return null;
    }

    /// <summary>
    /// Plan 1636: a value that is a whole localisation tag (<c>#autoLOC_...</c>, <c>#LOC_...</c>) reads as its text in the chosen language, as the
    /// database hands it to a mod. Contract Configurator parses its config values as expressions and failed on the tag (<c>agent =
    /// #autoLOC_SCANsat_Agents_Name</c>) [P: the original translates the database's tags once on load, so its mods never see one]. A tag no
    /// dictionary holds stays as written. Only the copy handed out changes, never the database.
    /// </summary>
    internal static StubNode Localized(StubNode node)
    {
        if (GameHooks.Localize is not { } localize)
            return node;
        void Walk(StubNode n)
        {
            foreach (var v in n.Values)
                if (v.value is { Length: > 1 } s && s[0] == '#' && s.IndexOf(' ') < 0)
                    v.value = localize(s);
            foreach (var c in n.Nodes)
                Walk(c);
        }
        Walk(node);
        return node;
    }
}

/// <summary>Our config node to the stand-in's and back.</summary>
public static class NodeConvert
{
    public static StubNode ToStub(DataNode node)
    {
        var s = new StubNode(node.Name);
        foreach (var e in node.Children)
            switch (e)
            {
                case Periapsis.Data.Config.ConfigPair p:
                    s.AddValue(p.Key, p.Value);
                    break;
                case DataNode n:
                    s.AddNode(ToStub(n));
                    break;
            }
        return s;
    }

    public static DataNode ToData(StubNode node)
    {
        var d = new DataNode(node.name);
        foreach (var v in node.Values)
            d.Add(new Periapsis.Data.Config.ConfigPair(v.name, v.value));
        foreach (var n in node.Nodes)
            d.Add(ToData(n));
        return d;
    }
}

/// <summary>
/// Plan 1610: one part in the stand-in world whose modules come from mod DLLs: a part object with a <c>model</c> child holding one
/// animation player with the part model's clips, the DLL module for each MODULE node the loader knows, loaded from the node and started.
/// </summary>
public sealed class NativePartHost
{
    /// <summary>
    /// The name a part's game object carries, from its config name: underscores read as dots. TweakScale's <c>SetupPrefab</c> finds the part's
    /// config by <c>config name.Replace('_', '.') == part.name</c>; with the underscores kept (B9's <c>B9_Adapter_SM1</c>) no config matched, its
    /// lookup returned null, and the module never got its <c>ScaleType</c> (plan 1822). A name without underscores is unchanged.
    /// </summary>
    public static string GameObjectNameOf(string configName) => configName.Replace('_', '.');

    private NativePartHost(Part part, List<(PartModule Module, int ConfigIndex)> modules)
    {
        Part = part;
        Modules = modules;
    }

    /// <summary>The stand-in part.</summary>
    public Part Part { get; }

    /// <summary>The DLL modules made, with the index of their MODULE node among the part config's MODULE nodes.</summary>
    public List<(PartModule Module, int ConfigIndex)> Modules { get; }

    /// <summary>The clips as name and seconds only (no curves: the clip plays its times, and poses nothing), for callers that have no model file.</summary>
    public static NativePartHost Create(NativeWorld world, PartDefinition definition, Func<string, Type?> resolve, uint flightId,
        IEnumerable<(string Clip, double Seconds)> clips, PartModule.StartState state, IReadOnlyList<StubNode>? saved = null, Vessel? vessel = null,
        IReadOnlyList<Periapsis.Data.Model.ObjectNode>? modelRoots = null, IEnumerable<Periapsis.Data.Config.ConfigNode>? extraModules = null,
        Action<PartModule>? beforeStart = null)
        => Create(world, definition, resolve, flightId, clips.Select(c => new ModelClip(c.Clip, c.Seconds, "", null)), state, saved, vessel, modelRoots,
            extraModules, beforeStart);

    /// <summary>
    /// Builds the part on the world's vessel. <paramref name="clips"/> are the model's animation clips (name, seconds, and their curves: plan 1983). Each MODULE node
    /// whose name <paramref name="resolve"/> maps to a DLL class gets that class; the others are left to the native port. Then every DLL
    /// module is loaded from its node and started with <paramref name="state"/> (an exception is logged by the runtime, as the engine does).
    /// </summary>
    public static NativePartHost Create(NativeWorld world, PartDefinition definition, Func<string, Type?> resolve, uint flightId,
        IEnumerable<ModelClip> clips, PartModule.StartState state, IReadOnlyList<StubNode>? saved = null, Vessel? vessel = null,
        IReadOnlyList<Periapsis.Data.Model.ObjectNode>? modelRoots = null, IEnumerable<Periapsis.Data.Config.ConfigNode>? extraModules = null,
        Action<PartModule>? beforeStart = null, Action<Action>? deferFinish = null)
    {
        vessel ??= world.Vessel;
        var go = new GameObject(GameObjectNameOf(definition.Name));
        var part = go.AddComponent<Part>();
        // Plan 1961 (PERIAPSIS_MJ_DIAG=1): where a part with a MechJeb core was made.
        if (Periapsis.ModHost.Native.Engine.MechJebStateProbe.On && definition.SourceNode.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } mn && mn[0] == "MechJebCore"))
            Periapsis.ModHost.Native.Engine.MechJebStateProbe.NoteOrigin(part, "instance (Create) " + definition.Name + " flight " + flightId);
        part.partInfo.name = definition.Name;
        // Plan 1619: the loader hands a mod the title already in the chosen language (a mod draws partInfo.title without Localizer) [P].
        var title = definition.Title ?? definition.Name;
        part.partInfo.title = GameHooks.Localize?.Invoke(title) ?? title;
        part.partName = definition.Name;
        part.mass = (float)NativeModuleProvider.PartMassTonnes(definition); // plan 1615: the core's heat capacity reads it; plan 2227: a person outside has its mass
        part.prefabMass = part.mass; // plan 1686: the dry mass a stage simulation counts (it was 0: the upper stage weighed only its resources)
        part.physicsMass = part.mass; // plan 2332: the joint mod waits for the root's to be non-zero [H: the dry mass, not refreshed as resources drain]
        part.CrewCapacity = Periapsis.Data.Parts.PartCrewCapacity.Read(definition); // plan 2312: the seats a mod counts (TAC's crewable parts were none: its checks threw)
        // Plan 1659: the config's crossfeed (decouplers and some adapters say False); the flight engineer's fuel search stops at such a part.
        if (definition.SourceNode.GetValues("fuelCrossFeed") is { Count: > 0 } cf && bool.TryParse(cf[0].Trim(), out var crossFeed))
            part.fuelCrossFeed = crossFeed;
        // A crossfeed toggle module's starting state overrides it (the stock decouplers say True above and false here) [P: the toggle sets the part's
        // crossfeed when it starts; a craft's saved toggle state is not read here, H: a player's toggle in the editor is lost].
        foreach (var m in definition.SourceNode.Nodes)
            if (m.Name == "MODULE" && m.GetValues("name") is { Count: > 0 } mn && mn[0] == "ModuleToggleCrossfeed"
                && m.GetValues("crossfeedStatus") is { Count: > 0 } cs && bool.TryParse(cs[0].Trim(), out var status))
                part.fuelCrossFeed = status;
        part.flightID = flightId;
        part.vessel = vessel;
        go.transform.SetParent(vessel.transform); // plan 1612: the host poses it in the vessel frame each step
        // Plan 1633: a part in a flight has a rigid body (the original's flight parts are physics objects) [P]; its velocity stays zero, because the
        // world's origin moves with the active vessel [H]. Measured: SmokeScreen's effect stepped no emitter (no particle call at all in 3 s) while the
        // part had none, and recorded particles from its own loop once it had one.
        if (state != PartModule.StartState.Editor)
        {
            part.rb = go.AddComponent<Rigidbody>(); // plan 1642: the part's body field (the autopilot's vessel state is not ready without the root's)
            part.rb.mass = part.mass;
        }
        vessel.parts.Add(part);
        vessel.PeriapsisRefreshRoot(); // plan 1642
        part.crossfeedPartSet = vessel.PeriapsisJoinCrossfeed(part); // plan 1639
        // Plan 1633: the part's prefab, as the original's loader made it once per part when the game loaded (B9PartSwitch keeps its subtypes there and
        // copies them in any other scene: measured, with no prefab its fuel switch had 0 subtypes and threw in OnStart).
        part.partInfo.partPrefab = PrefabOf(world, definition, resolve, clips, modelRoots, extraModules);
        if (NeedsIcon(part.partInfo.iconPrefab))
            part.partInfo.iconPrefab = IconPrefabOf(modelRoots, definition.Name); // plan 1769: a mod's editor icon reads its model's meshes by name
        // Plan 1612: the part's saved form, as the flight-scene addons read it from the vessel's (refreshed from the modules' saves, RefreshSnapshot).
        part.protoPartSnapshot = new ProtoPartSnapshot { partName = definition.Name, flightID = flightId, pVesselRef = vessel.protoVessel, partInfo = part.partInfo, partRef = part };
        vessel.protoVessel.protoPartSnapshots.Add(part.protoPartSnapshot);
        // Plan 1758: the part's configured stack nodes exist before its modules load (KAS's link modules find their attachNodeName "top" in OnLoad;
        // a part built here had no nodes, so FindAttachNode returned null and the module's first read threw). Idempotent.
        NativeModuleProvider.EnsureConfigAttachNodes(part, definition);
        // Plan 1775: a saved part's capacities (its RESOURCE nodes) are restored before its modules load: a mod's relative rescale of a resource
        // (TweakScale's "!amount", "!maxAmount") then sees the factor the part already has and changes nothing.
        AddConfigResources(part, definition, saved?.Where(s => s.name == "RESOURCE").ToList());
        // Plan 2360: an instance is a copy of its prefab, so it holds what a mod added to the prefab after load (the life-support mod gives every crewed
        // command part its supplies on the prefab when its scenario starts); a saved part's own amounts of them are restored.
        AddPrefabAdditions(part, part.partInfo.partPrefab, saved?.Where(s => s.name == "RESOURCE").ToList());        BuildModel(go, clips, modelRoots);
        ModelObjectVisibility.RecordBuild(part, go); // plan 1763: the model objects off at build are not the modules' doing
        ModelObjectVisibility.RecordConfigHidden(part, ModelObjectVisibility.ConfigDepthMasks(definition, resolve)); // plan 1788: a depth-mask module's objects, from the config
        part.collider = ColliderOf(go); // plan 1665: the aerodynamics mod's geometry skips a part without one
        var (modules, nodes) = AddModules(world, part, definition, resolve, extraModules);
        // Plan 2360: an instance carries the command module its prefab got from the config (AddIdentityModules), as a copy of the prefab does. Not the
        // person module: the person stand-in's own path gives it, and one added here made KIS's person inventory read a crew list it did not have yet
        // (KisInventoryFromDllTests.Kis_kerbal_stand_in..., which passes on main, threw in OnStart).
        if (definition.SourceNode is { } source)
            AddIdentityModules(world, part, source.Nodes.Where(n => n.Name == "MODULE").Select(n => n.GetValues("name") is { Count: > 0 } v ? v[0].Trim() : "")
                .Where(n => n != nameof(KerbalEVA)));
        // Plan 1633: an instance is a copy of its prefab (the engine's Instantiate): each module's serialized fields are copied from the prefab's module,
        // with the serialization callbacks around the copy, before the instance loads its own nodes [P].
        // Plan 1866: each instance module is copied from the prefab's module of the same type and occurrence, not the one at the same index. A module the
        // instance failed to add (AddModules drops it) shifted every later index: a B9 switch was paired with a neighbour, its gate skipped the copy and it
        // started with no subtypes (6 modules against the prefab's 7, measured).
        var prefab = part.partInfo.partPrefab;
        if (prefab != null && prefab != part)
        {
            var prefabModules = prefab.Modules.Cast<PartModule>().Where(m => m != null).ToList();
            var occurrence = new Dictionary<Type, int>();
            foreach (var (to, _) in modules)
            {
                var type = to.GetType();
                var k = occurrence.TryGetValue(type, out var seen) ? seen : 0;
                occurrence[type] = k + 1;
                var from = prefabModules.Where(m => m.GetType() == type).Skip(k).FirstOrDefault();
                if (from is not null)
                    world.Runtime.Guard(() => SerializedCopy.CopyModule(from, to, prefab.transform, part.transform));
            }
            // Plan 1869: a prefab module the instance does not have is named (AddModules logs the exception of a module that failed to add; a module the
            // resolver gave no class for is only missing here).
            var instanceCounts = part.Modules.Cast<PartModule>().Where(m => m != null).GroupBy(m => m.GetType()).ToDictionary(g => g.Key, g => g.Count());
            foreach (var group in prefabModules.GroupBy(m => m.GetType()))
            {
                var have = instanceCounts.TryGetValue(group.Key, out var c) ? c : 0;
                if (have < group.Count())
                    world.Runtime.LogSink?.Invoke(LogKind.Error, $"[1869] part '{definition.Name}': the prefab has {group.Count()} {group.Key.FullName} module(s), the instance {have}; the instance's module is missing (see the AddModules line above, or the resolver gave no class for its name)");
            }
        }
        var savedModuleLoaded = false;
        for (var i = 0; i < modules.Count; i++)
        {
            var (m, _) = modules[i];
            var node = nodes[i];
            world.Runtime.Guard(() => SerializedCopy.EmptyNullStrings(m)); // plan 1810: a null serialized string is "" (the serializer's rule)
            world.Runtime.Guard(() => m.Load(node));
            // Plan 1959: a value the mod's own code sets after the module's config is read and before the saved node loads (KIS's invType on a kerbal). The original's
            // prefab already holds it when an instance loads its save, and KIS's load puts the saved items that are equipped into its start-equip list only when the
            // type says the inventory is a person's: a type set after the load left a saved tool unequipped (a person loaded holding a tool could not use it).
            if (beforeStart is not null)
                world.Runtime.Guard(() => beforeStart(m));
            // Plan 1611: a saved module's node (the save's MODULE, by order and name) is loaded over the config's, before OnStart [P].
            // Plan 1616: matched by name and occurrence (the n-th DLL module of a name takes the n-th saved node of that name): a craft's kept nodes hold
            // other modules' nodes too.
            if (saved is not null)
            {
                var name = node.GetValue("name");
                var occurrence = 0;
                for (var j = 0; j < i; j++)
                    if (nodes[j].GetValue("name") == name)
                        occurrence++;
                var savedNode = saved.Where(s => s.name == "MODULE" &&s.GetValue("name") == name).Skip(occurrence).FirstOrDefault();
                if (savedNode is not null)
                {
                    savedModuleLoaded = true;
                    world.Runtime.Guard(() => m.Load(savedNode));
                }
            }
        }
        if (part.Resources.Count == 0 && (!savedModuleLoaded || saved?.Any(s => s.name == "RESOURCE") == true))
            AddPrefabResources(part, prefab, saved?.Where(s => s.name == "RESOURCE").ToList()); // plan 2332 slice G
        // Plan 1631: the part's EFFECTS node: the kinds a loaded mod defines (SmokeScreen's particle effects) become effect behaviours the part's effect
        // events reach (the stand-in engines raise them). Kept here, built on the first event (Part.PeriapsisDeferEffects: the scene's addons first).
        if (definition.SourceNode.Nodes.FirstOrDefault(n => n.Name == "EFFECTS") is { } effects && EffectTypes.Any)
            part.PeriapsisDeferEffects(NodeConvert.ToStub(effects), EffectTypes.Resolve);
        // Plan 1864: a B9 part switch whose subtype list is empty (an instance copied from a prefab that carried none) loads its own config again before
        // it starts: its start reads the list and throws on an empty one.
        for (var i = 0; i < modules.Count; i++)
        {
            var moduleType = modules[i].Module.GetType();
            if (moduleType.Name != Periapsis.Data.Parts.B9PartSwitch.SwitchModuleName)
                continue;
            var count = -1;
            world.Runtime.Guard(() => count = moduleType.GetProperty("SubtypesCount")?.GetValue(modules[i].Module) is int c ? c : -1);
            if (count == 0)
                world.Runtime.Guard(() => modules[i].Module.Load(nodes[i]));
        }
        foreach (var (m, _) in modules)
            world.Runtime.Guard(() => m.OnStart(state));
        ApplyB9Choices(world, definition, modules, saved);
        void Finish()
        {
            foreach (var (m, _) in modules)
                world.Runtime.Guard(() => m.OnStartFinished(state));
            // Plan 2360: the part has started, as the original's part says once its Start has run (the life-support mod evaluates a loaded vessel only
            // when its root part has started).
            part.started = true;
            // Plan 2109: a flight part starts unpacked (in physics). The original sends the message "OnPartUnpack" to the part when its vessel is put into
            // physics; KAS's winch connector starts its state machine in that method, and without it the first state change ran the machine's initial-entry
            // path (the connector physics read a position that was never saved and threw) [P: the message name; H: sent once, at start].
            if ((state & PartModule.StartState.Editor) == 0)
                world.Runtime.Guard(() => part.SendMessage("OnPartUnpack"));
        }
        // A caller that makes a vessel's parts one after another (a resumed flight) holds the last step until every part exists, as the original starts a
        // vessel's parts only when the whole vessel is made: a saved link finds the part at its other end then.
        if (deferFinish is not null)
            deferFinish(Finish);
        else
            Finish();
        var host = new NativePartHost(part, modules);
        world.Runtime.Guard(host.RefreshSnapshot);
        return host;
    }

    /// <summary>
    /// Plan 1769: the part's editor icon prefab (<c>AvailablePart.iconPrefab</c>): a <c>model</c> object holding the part's model objects, as the icon
    /// of the original is built from the same file. A mod that builds its icon's copies of the meshes finds them by name. Nothing is drawn.
    /// </summary>
    private static GameObject IconPrefabOf(IReadOnlyList<Periapsis.Data.Model.ObjectNode>? modelRoots, string partName)
    {
        var icon = new GameObject("icon");
        var model = new GameObject("model");
        model.transform.SetParent(icon.transform);
        if (modelRoots is not null)
            foreach (var root in modelRoots)
                BuildModelObject(root, model.transform);
        // Plan 2198: the icon's meshes name the part, so a KIS item icon drawn from them is that part's picture (CameraRaster.DrawnParts).
        foreach (var filter in icon.GetComponentsInChildren<MeshFilter>())
            if (filter.sharedMesh is { } mesh)
                UnityEngine.CameraRaster.MeshParts.AddOrUpdate(mesh, partName);
        // Plan 2239: the original's icon is an asset, not an object of the scene, so no camera of the scene draws it. Here it sat at the world origin on layer 0,
        // and KIS's portrait camera (every layer) drew the pod's octagonal shell 1 m in front of it: the grey octagon. Inactive, as the asset is; a copy made
        // from it is active when its maker activates it.
        icon.SetActive(false);
        return icon;
    }

    private static void BuildModel(GameObject go, IEnumerable<ModelClip> clips, IReadOnlyList<Periapsis.Data.Model.ObjectNode>? modelRoots)
    {
        var model = new GameObject("model");
        model.transform.SetParent(go.transform);
        var animation = model.AddComponent<Animation>();
        var added = new List<(ModelClip Clip, AnimationClip Target)>();
        foreach (var clip in clips)
        {
            var target = new AnimationClip { length = (float)clip.Seconds };
            animation.AddClip(target, clip.Name);
            added.Add((clip, target));
        }
        // Plan 1615: the model's objects (names, local poses, a renderer where an object carries a drawn mesh, its light), as our model reader reads
        // the .mu files, so a module that finds a model transform and its renderer or light (DMagic's seismic lights) gets one. Nothing is drawn.
        if (modelRoots is not null)
            foreach (var root in modelRoots)
            {
                BuildModelObject(root, model.transform);
                // Plan 1633: a file's root object sits at the part's origin (the head's model builder drops the root's own position the same way; the
                // part config's MODEL block places it) [P]. Measured: the small B9 jet pod's file root is at (48, 0, -4), so its nozzle and SmokeScreen's
                // smoke were 48 m off the part.
                model.transform.GetChild(model.transform.childCount - 1).localPosition = Vector3.zero;
                // Plan 2124: each drawn object's material names its main texture, so a model object a mod takes out of the model (it is drawn from the
                // render objects then) is drawn with it.
                if (RootExtracts.TryGetValue(root, out var extract) && RootUrls.TryGetValue(root, out var rootUrl))
                    ApplyTextures(root, model.transform.GetChild(model.transform.childCount - 1), extract, rootUrl.Contains('/') ? rootUrl[..rootUrl.LastIndexOf('/')] : "");
            }
        // Plan 1983: the clips pose the model's transforms once the objects exist (a clip a DLL plays moves the geometry, not only its times).
        foreach (var (clip, target) in added)
            ModelClipPlayer.Bind(model.transform, clip, target);
        // Plan 2124: a MODEL block's root object is named by the block's url (the original's loader names the instantiated model so), so a mod that finds a
        // model by a wildcard on the file (Kerbal Attachment System's "*CommonConnector*/head": the connector's head model, which it moves to the connector
        // body) finds it. Two files of one part can share a root name (the winch's and its connector's both read KAS_05winch_radial). After the clips are
        // bound: a clip's target path starts at the file's own root name.
        if (modelRoots is not null && model.transform.childCount == modelRoots.Count)
            for (var i = 0; i < modelRoots.Count; i++)
                if (RootUrls.TryGetValue(modelRoots[i], out var url))
                    model.transform.GetChild(i).name = url;
        // Plan 2123: a part that names its model with the legacy mesh key has the file's root object AS its "model" transform (the original's loader renames the root);
        // a mod's path from the model (Kerbal Attachment System's "plugNode/srcPartJoint") starts at that root's children. The children move up under "model" after
        // the clips are bound (a clip's targets are the objects, which keep their places), and the root's own turn and scale go to "model".
        if (modelRoots is { Count: 1 } && MeshRoots.TryGetValue(modelRoots[0], out _) && model.transform.childCount == 1)
        {
            var root = model.transform.GetChild(0);
            if (root.GetComponent<Renderer>() == null && root.GetComponent<Collider>() == null && root.GetComponent<Light>() == null)
            {
                model.transform.localRotation = root.localRotation;
                model.transform.localScale = root.localScale;
                root.localRotation = Quaternion.identity;
                root.localScale = Vector3.one;
                while (root.childCount > 0)
                    root.GetChild(0).SetParent(model.transform, false);
            }
        }
    }

    /// <summary>Plan 2124: the model file each root object came from (the texture table and the materials), keyed by the shared root object.</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Periapsis.Data.Model.ObjectNode, Periapsis.Data.Model.ModelExtract> RootExtracts = new();

    /// <summary>
    /// Plan 2124: names the main texture of each drawn object's material (the file's texture next to the model file, without its extension, as
    /// <c>RenderTextureFile</c> finds it under GameData); <paramref name="t"/> is the object built from <paramref name="node"/>.
    /// </summary>
    private static void ApplyTextures(Periapsis.Data.Model.ObjectNode node, Transform t, Periapsis.Data.Model.ModelExtract extract, string folder)
    {
        if (t.GetComponent<MeshRenderer>() is { sharedMaterial: { } material } && node.MaterialIndices is { Count: > 0 } indices
            && indices[0] >= 0 && indices[0] < extract.Materials.Count && extract.MainTextureRef(extract.Materials[indices[0]]) is { Length: > 0 } reference)
        {
            var file = reference.Replace('\\', '/');
            file = file.Contains('/') ? file[(file.LastIndexOf('/') + 1)..] : file;
            file = file.Contains('.') ? file[..file.LastIndexOf('.')] : file;
            material.mainTexture = new Texture2D(2, 2) { name = folder.Length == 0 ? file : folder + "/" + file };
        }
        var built = 0;
        foreach (var child in node.Children)
            if (built < t.childCount)
                ApplyTextures(child, t.GetChild(built++), extract, folder);
    }

    /// <summary>Plan 2124: the url (as the part config's MODEL block writes it, no extension) of each root object that came from a MODEL block (the cached roots are shared, so keyed by identity).</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Periapsis.Data.Model.ObjectNode, string> RootUrls = new();

    /// <summary>Plan 2123: the root objects that came from a part's legacy <c>mesh</c> key (see <see cref="BuildModel"/>); the cached roots are shared, so they are marked by identity.</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Periapsis.Data.Model.ObjectNode, object> MeshRoots = new();

    /// <summary>Adds a DLL module for each MODULE node <paramref name="resolve"/> maps to a class (the module wakes); returns them with their config nodes.</summary>
    private static (List<(PartModule Module, int ConfigIndex)> Modules, List<StubNode> Nodes) AddModules(NativeWorld world, Part part, PartDefinition definition, Func<string, Type?> resolve,
        IEnumerable<Periapsis.Data.Config.ConfigNode>? extraModules = null)
    {
        var modules = new List<(PartModule, int)>();
        var nodes = new List<StubNode>();
        var index = 0;
        // Plan 1959: the extra MODULE nodes are read after the config's (a module a mod adds at load, not one the part config names).
        foreach (var n in extraModules is null ? definition.SourceNode.Nodes : definition.SourceNode.Nodes.Concat(extraModules))
        {
            if (n.Name != "MODULE")
                continue;
            var name = n.GetValues("name") is { Count: > 0 } v ? v[0] : "";
            if (resolve(name) is { } type)
            {
                var stub = NodeConvert.ToStub(n);
                PartModule? m = null;
                // Plan 1869: a module that fails to add is named with its exception (the guard logs the exception alone, and the instance
                // lost one of its 7 modules with nothing saying which).
                Exception? failure = null;
                try
                {
                    m = part.AddModule(type, name);
                }
                catch (Exception e)
                {
                    failure = e is System.Reflection.TargetInvocationException t ? t.InnerException ?? e : e;
                }
                if (failure is not null)
                {
                    world.Runtime.LogSink?.Invoke(LogKind.Error, $"[1869] AddModules dropped module '{name}' ({type.FullName}) of part '{definition.Name}': {failure}");
                }
                if (m is not null)
                {
                    modules.Add((m, index));
                    nodes.Add(stub);
                }
            }
            index++;
        }
        return (modules, nodes);
    }

    /// <summary>
    /// Plan 1633: the prefab of a part definition, made once per world: an inactive part outside every vessel with the same DLL modules, each loaded from
    /// its config node while the scene reads as the loading screen (the original compiles its prefabs then; a module that parses its config only there,
    /// B9PartSwitch's subtypes, does it here) [P]. Nothing on it starts or ticks.
    /// </summary>
    /// <summary>
    /// Plan 1771: the part's RESOURCE list from its config (name, amount, maxAmount: the amount is the maximum when the config gives none). A mod's rescale
    /// reads and scales these (TweakScale's Part exponents for resources are 3); the prefab holds the originals it scales from. A flight's amounts are the
    /// sim's, and an editor fill is set by the craft loader.
    /// </summary>
    /// <remarks>
    /// Plan 1775: a saved RESOURCE node (the craft's or the editor's, carrying the capacity a mod's rescale left) replaces the config's amount and
    /// maximum for its resource; the prefab never takes one (it holds the originals a rescale scales from).
    /// </remarks>
    /// <summary>
    /// Plan 1776: the stack nodes' saved positions (the craft's ATTACHNODE nodes, <c>id</c> and <c>pos</c> = x,y,z) are put back on the instance's nodes before
    /// its modules load. A flight does not rescale a loaded part, so the scale a mod left the nodes at is what the craft kept, not what the config says.
    /// </summary>
    internal static void AddSavedAttachNodes(Part part, IReadOnlyList<StubNode>? saved)
    {
        if (saved is null)
            return;
        foreach (var node in saved)
        {
            var id = node.GetValue("id");
            var pos = node.GetValue("pos")?.Split(',');
            if (string.IsNullOrEmpty(id) || pos is not { Length: 3 }
                || !double.TryParse(pos[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(pos[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
                || !double.TryParse(pos[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z))
                continue;
            if (part.FindAttachNode(id) is { } attach)
                attach.position = new Vector3((float)x, (float)y, (float)z);
        }
    }

    /// <summary>
    /// Plan 1864: a B9 part switch takes its subtype once it has started. Its subtypes are read at start, so a name set while the saved nodes load is refused
    /// ("no subtype with name") and a switch left with no subtype throws in its <c>CurrentSubtype</c> every frame (the editor's autosave and mass path, and
    /// a launch). The choice is the craft's saved <c>currentSubtype</c> for the switch (a displayed title is mapped to its subtype's name), else the switch's
    /// default subtype (the highest <c>defaultSubtypePriority</c>, what B9's own start sets). Switches are matched to the config's switch modules in order.
    /// </summary>
    private static void ApplyB9Choices(NativeWorld world, PartDefinition definition, List<(PartModule Module, int ConfigIndex)> modules, IReadOnlyList<StubNode>? saved)
    {
        var switches = definition.B9Modules;
        var index = 0;
        foreach (var (m, _) in modules)
        {
            if (m.GetType().Name != Periapsis.Data.Parts.B9PartSwitch.SwitchModuleName)
                continue;
            var k = index++;
            if (k >= switches.Count)
                break;
            var module = switches[k];
            var wanted = module.DefaultSubtype?.Name;
            var kept = saved?.FirstOrDefault(s => s.name == "MODULE" && s.GetValue("name") == Periapsis.Data.Parts.B9PartSwitch.SwitchModuleName
                && s.GetValue("moduleID") == module.ModuleId)?.GetValue("currentSubtype");
            if (kept is { Length: > 0 })
                wanted = module.Subtypes.FirstOrDefault(s => s.Name == kept)?.Name
                    ?? module.Subtypes.FirstOrDefault(s => Periapsis.Data.Parts.B9PartSwitch.Matches(s, kept))?.Name ?? wanted;
            if (wanted is null)
                continue;
            var type = m.GetType();
            var current = "";
            world.Runtime.Guard(() => current = type.GetProperty("CurrentSubtypeName")?.GetValue(m) as string ?? "");
            if (current == wanted)
                continue;
            // The choice as the editor's own control makes it: the index field and its change handler (the name-based SwitchSubtype is refused here).
            var position = -1;
            for (var i = 0; i < module.Subtypes.Count; i++)
                if (module.Subtypes[i].Name == wanted)
                    position = i;
            BaseField? field = null;
            foreach (var f in m.Fields)
                if (f.name == "currentSubtypeIndex")
                    field = f;
            if (field is not null && position >= 0)
            {
                object? old = null;
                world.Runtime.Guard(() => old = field.GetValue(m));
                world.Runtime.Guard(() => field.SetValue(position, m));
                world.Runtime.Guard(() => field.uiControlEditor?.onFieldChanged?.Invoke(field, old));
                continue;
            }
            var choose = type.GetMethod("SwitchSubtype", new[] { typeof(string) });
            if (choose is not null)
                world.Runtime.Guard(() => choose.Invoke(m, new object[] { wanted }));
        }
    }

    /// <summary>Plan 2360: the resources of <paramref name="prefab"/> that <paramref name="part"/> lacks, at the prefab's amounts (a saved node's amount when there is one).</summary>
    internal static void AddPrefabAdditions(Part part, Part? prefab, IReadOnlyList<StubNode>? saved)
    {
        if (prefab == null || ReferenceEquals(prefab, part) || prefab.Resources is null)
            return;
        foreach (var r in prefab.Resources)
        {
            if (part.Resources.Contains(r.resourceName))
                continue;
            var res = part.Resources.Ensure(r.resourceName, part);
            res.maxAmount = r.maxAmount;
            res.amount = r.amount;
            if (saved?.FirstOrDefault(s => s.GetValue("name") == r.resourceName) is { } kept
                && double.TryParse(kept.GetValue("amount"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount))
                res.amount = System.Math.Min(amount, res.maxAmount);
        }
    }

    internal static void AddConfigResources(Part part, PartDefinition definition, IReadOnlyList<StubNode>? saved = null)
    {
        foreach (var r in definition.SourceNode.Nodes.Where(n => n.Name == "RESOURCE"))
        {
            var name = r.GetValues("name") is { Count: > 0 } nv ? nv[0].Trim() : "";
            if (name.Length == 0)
                continue;
            var res = part.Resources.Ensure(name, part);
            res.maxAmount = r.GetValues("maxAmount") is { Count: > 0 } ? NativeModuleProvider.Number(r, "maxAmount") : NativeModuleProvider.Number(r, "amount");
            res.amount = System.Math.Min(NativeModuleProvider.Number(r, "amount"), res.maxAmount);
            if (saved?.FirstOrDefault(s => s.GetValue("name") == name) is { } kept && kept.GetValue("maxAmount") is { Length: > 0 }
                && double.TryParse(kept.GetValue("maxAmount"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var maxAmount))
            {
                res.maxAmount = maxAmount;
                res.amount = kept.GetValue("amount") is { Length: > 0 } a && double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount)
                    ? System.Math.Min(amount, maxAmount) : maxAmount;
            }
        }
    }

    /// <summary>
    /// Plan 2332 slice G: an instance is a copy of its prefab (the engine's Instantiate), resources included. A resource a DLL module added to the prefab
    /// while it loaded (RealFuels' <c>ModuleFuelTanks</c> makes its predefined tanks' resources in the loading scene: the overhaul booster's HTPB) is on
    /// every instance in the original; the module's own start does not add it again (measured: the instance's tank list held HTPB, its part none).
    /// The host also loads each instance module from its config node (plan 1633), which the original never does, and the tank module's load outside the
    /// loading scene cleans the part's resources (<c>CleanResources</c>, measured). So the caller applies this after the modules' loads, only to a part
    /// left with no resource at all, and only when no saved module node was loaded or the craft saved RESOURCE nodes (the original's craft loader adds
    /// those after the modules) [P: narrow on purpose; a part the mods leave some resources keeps exactly those]. A saved RESOURCE node of a name gives
    /// its capacity and amount.
    /// </summary>
    internal static void AddPrefabResources(Part part, Part? prefab, IReadOnlyList<StubNode>? saved)
    {
        if (prefab is null || ReferenceEquals(prefab, part) || prefab.Resources is null)
            return;
        foreach (var r in prefab.Resources)
        {
            if (part.Resources.Contains(r.resourceName))
                continue;
            var res = part.Resources.Ensure(r.resourceName, part);
            res.maxAmount = r.maxAmount;
            res.amount = r.amount;
            if (saved?.FirstOrDefault(s => s.GetValue("name") == r.resourceName) is { } kept && kept.GetValue("maxAmount") is { Length: > 0 } maxText
                && double.TryParse(maxText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var maxAmount))
            {
                res.maxAmount = maxAmount;
                res.amount = kept.GetValue("amount") is { Length: > 0 } a && double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount)
                    ? System.Math.Min(amount, maxAmount) : maxAmount;
            }
        }
    }

    /// <summary>Plan 1928: the light prefabs made by <see cref="BuildLightPrefabs"/>. A full prefab replaces its entry's light one at the first spawn.</summary>
    // Plan 2343: a weak table, not a set. The set kept every light prefab of every world the process made, and through a prefab's part entry the full
    // prefab and its modules, their event handlers and the world they were made in (KasFromDllTests kept every test's world, about 300 MB each).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Part, object> LightPrefabs = new();

    private static readonly object LightPrefabMark = new();

    /// <summary>Plan 1928: true for a light prefab (a part of the loader's list with no modules, model or collider), false for a full prefab.</summary>
    internal static bool IsLightPrefab(Part part) => LightPrefabs.TryGetValue(part, out _);

    /// <summary>
    /// Plan 2317: the resources a mod added to a part's loader prefab before the part's first spawn stay with it. TAC Life Support fills the kerbal prefab
    /// in <c>AddLifeSupport.run</c> at the space centre; the first spawn then replaces the entry's prefab with a full one, which had none, so the person's
    /// EVA supplies were missing and the mod dropped them. The new prefab and the stand-in each take the resources they lack from the previous prefab
    /// (a light prefab has none of its own, so only what a mod added moves). The original's EVA part is instantiated from the prefab the same way.
    /// </summary>
    internal static void CarryPrefabResources(Part? previous, Part prefab, Part? stand)
    {
        if (previous is null || ReferenceEquals(previous, prefab) || previous.Resources is null)
            return;
        foreach (var r in previous.Resources)
        {
            if (!prefab.Resources.Contains(r.resourceName))
            {
                var pr = prefab.Resources.Ensure(r.resourceName, prefab);
                pr.maxAmount = r.maxAmount;
                pr.amount = r.amount;
            }
            if (stand is not null && !stand.Resources.Contains(r.resourceName))
            {
                var sr = stand.Resources.Ensure(r.resourceName, stand);
                sr.maxAmount = r.maxAmount;
                sr.amount = r.amount;
            }
        }
    }

    /// <summary>
    /// Plan 1928: a light prefab for every entry of the loader's list that has none, made before any addon starts. The original's loader gives every part
    /// a prefab while it loads; the native host builds a part's full prefab only at its first spawn (<see cref="PrefabOf"/>), so until then
    /// <c>AvailablePart.partPrefab</c> is null. TweakScale's dry-cost writer and the three companions' sanity checks walk the list from their first frame
    /// and throw on that null (plans 1913 and 1915). A light prefab is the part with its entry and its own <c>Modules</c> list, and nothing else: those
    /// walks find no TweakScale or companion module on it and only count the part, so they write nothing (the base run wrote nothing either: its walk threw
    /// on the first part). It adds no list entry (the loader's list is walked by the mods). The first spawn sets the entry's <c>partPrefab</c> to the full prefab.
    /// Returns the number of light prefabs made.
    /// </summary>
    /// <summary>The name of a light prefab's placeholder icon (host side): a spawn replaces it with the real icon.</summary>
    internal const string PlaceholderIconName = "PeriapsisPlaceholderIcon";

    /// <summary>Whether an entry's icon is missing or only the light prefab's placeholder.</summary>
    internal static bool NeedsIcon(GameObject? icon) => icon is null || icon.name == PlaceholderIconName;

    internal static int BuildLightPrefabs(NativeWorld world)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var made = 0;
        foreach (var avail in PartLoader.LoadedPartsList)
        {
            if (avail is null || avail.partPrefab is not null)
                continue;
            var go = new GameObject(GameObjectNameOf(avail.name));
            var part = go.AddComponent<Part>();
            part.partName = avail.name;
            part.partInfo = avail;
            avail.partPrefab = part;
            // The seats the config gives (a mod sums the prefabs' seats over an unloaded vessel's parts).
            if (int.TryParse(avail.partConfig?.GetValue("CrewCapacity"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var seats))
                part.CrewCapacity = seats;
            // Plan 2360: the module that says what kind of part it is (a command part, a person), when the config has one, so a walk of the loader's list
            // tells a pod from a cabin: the life-support mod gives its supplies at load only to parts with seats and a command module (Supply.SetupPod).
            // Only these two game modules; a light prefab gets no other module, so the walks of plan 1928 still find none of theirs.
            AddIdentityModules(world, part, (avail.partConfig?.GetNodes("MODULE") ?? Array.Empty<StubNode>()).Select(m => m.GetValue("name")));
            // Plan 2119 (slice 5): a prefab's attach rules are its config's (KIS asks an item's prefab whether it may be mounted on a surface).
            if (avail.partConfig?.GetValue("attachRules") is { Length: > 0 } rulesText)
            {
                var r = rulesText.Split(',').Select(t => t.Trim() is { } s && (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase))).ToArray();
                if (r.Length >= 5)
                    part.attachRules = new AttachRules { stack = r[0], srfAttach = r[1], allowStack = r[2], allowSrfAttach = r[3], allowCollision = r[4] };
            }
            // A placeholder editor icon (an object with one child, as the icon's model root) until a spawn builds the real one: the background-simulation
            // mod scales the icons of its own parts at load (iconPrefab.transform.GetChild(0)), and a null stopped its whole start-up.
            if (avail.iconPrefab is null)
            {
                var icon = new GameObject(PlaceholderIconName);
                icon.SetActive(false);
                new GameObject("model").transform.parent = icon.transform;
                avail.iconPrefab = icon;
            }
            // Plan 2360: a prefab is never live (the full prefab is set inactive too): a module a mod adds to it later (the life-support mod gives the
            // person prefabs its habitat module) must not run its updates on it; it threw every tick on the prefab's null vessel.
            go.SetActive(false);
            LightPrefabs.AddOrUpdate(part, LightPrefabMark);
            made++;
        }
        world.Runtime.LogSink?.Invoke(LogKind.Info, $"[1928] light prefabs: {made} of {PartLoader.LoadedPartsList.Count} loaded parts, {watch.Elapsed.TotalMilliseconds:0} ms");
        return made;
    }

    /// <summary>
    /// Plan 2185: a prefab with no drawn geometry of its own (a stock or KIS part whose model the native host builds no mesh from) gets an invisible
    /// <see cref="MeshFilter"/> whose mesh is the part's model box (<see cref="PartMeshBounds"/>: the install's model extents, the box the drag cubes use).
    /// KIS takes an item's volume from the bounds of its part's renderers (<c>PartUtilsImpl.GetPartVolume</c>, measured: the box's volume in litres), so
    /// the box gives the volume KIS's own rule gives; a part with drawn meshes is left as it is. The box sits under the model object, where a part's
    /// meshes are, and the prefab is never drawn (it is set inactive).
    /// </summary>
    private static void AddVolumeBounds(NativeWorld world, PartDefinition definition, GameObject go)
    {
        if (go.GetComponentsInChildren<MeshFilter>(true).Any(f => f.sharedMesh is { vertices.Length: > 0 }))
            return;
        if (world.InstallRoot is not { Length: > 0 } installRoot
            || !PartMeshBounds.Build(new[] { definition }, _ => true, installRoot).TryGetValue(definition.JoinKey, out var cube))
            return;
        var lo = new Vector3((float)(cube.Centre.X - cube.Extent.X * 0.5), (float)(cube.Centre.Y - cube.Extent.Y * 0.5), (float)(cube.Centre.Z - cube.Extent.Z * 0.5));
        var hi = new Vector3((float)(cube.Centre.X + cube.Extent.X * 0.5), (float)(cube.Centre.Y + cube.Extent.Y * 0.5), (float)(cube.Centre.Z + cube.Extent.Z * 0.5));
        var box = new Bounds();
        box.SetMinMax(lo, hi);
        var corners = new[]
        {
            new Vector3(lo.x, lo.y, lo.z), new Vector3(hi.x, lo.y, lo.z), new Vector3(hi.x, hi.y, lo.z), new Vector3(lo.x, hi.y, lo.z),
            new Vector3(lo.x, lo.y, hi.z), new Vector3(hi.x, lo.y, hi.z), new Vector3(hi.x, hi.y, hi.z), new Vector3(lo.x, hi.y, hi.z),
        };
        // Two triangles a face (the box is only read for its bounds; nothing draws it).
        var triangles = new[]
        {
            0, 2, 1, 0, 3, 2, // z low
            4, 5, 6, 4, 6, 7, // z high
            0, 1, 5, 0, 5, 4, // y low
            3, 6, 2, 3, 7, 6, // y high
            0, 4, 7, 0, 7, 3, // x low
            1, 2, 6, 1, 6, 5, // x high
        };
        var mesh = new Mesh { name = "PeriapsisVolumeBounds", vertices = corners, triangles = triangles, bounds = box };
        var holder = new GameObject("volumeBounds");
        holder.transform.SetParent(go.transform.Find("model") ?? go.transform, false); // the model's objects are what a part's meshes are read from
        holder.AddComponent<MeshFilter>().sharedMesh = mesh;
        // KIS reads the box from the renderer's bounds (the mesh filter's mesh, through the renderer on the same object); a switched-off renderer is not read.
        // The prefab is never drawn (it is set inactive below), so the renderer draws nothing.
        holder.AddComponent<MeshRenderer>();
    }

    /// <summary>
    /// Plan 2360: gives a prefab the game's command or person module when its config names one and it has none (the host runs neither as a module of its
    /// own, so it was missing): a mod that tells a pod from a cabin by them finds them (the life-support mod gives supplies to parts with seats and a
    /// command module). Only these two.
    /// </summary>
    private static void AddIdentityModules(NativeWorld world, Part part, IEnumerable<string?> moduleNames)
    {
        foreach (var moduleName in moduleNames)
        {
            if (moduleName == nameof(ModuleCommand) && part.FindModuleImplementing<ModuleCommand>() == null)
                world.Runtime.Guard(() => part.AddModule(typeof(ModuleCommand), moduleName));
            else if (moduleName == nameof(KerbalEVA) && part.FindModuleImplementing<KerbalEVA>() == null)
                world.Runtime.Guard(() => part.AddModule(typeof(KerbalEVA), moduleName));
        }
    }

    private static Part PrefabOf(NativeWorld world, PartDefinition definition, Func<string, Type?> resolve, IEnumerable<ModelClip> clips,
        IReadOnlyList<Periapsis.Data.Model.ObjectNode>? modelRoots, IEnumerable<Periapsis.Data.Config.ConfigNode>? extraModules = null)
    {
        if (world._prefabs.TryGetValue(definition.Name, out var kept) && kept != null)
            return kept;
        var go = new GameObject(GameObjectNameOf(definition.Name));
        var part = go.AddComponent<Part>();
        if (Periapsis.ModHost.Native.Engine.MechJebStateProbe.On && definition.SourceNode.Nodes.Any(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 } mn && mn[0] == "MechJebCore"))
            Periapsis.ModHost.Native.Engine.MechJebStateProbe.NoteOrigin(part, "prefab (PrefabOf) " + definition.Name);
        part.partInfo.name = definition.Name;
        var title = definition.Title ?? definition.Name;
        part.partInfo.title = GameHooks.Localize?.Invoke(title) ?? title;
        part.partInfo.partPrefab = part;
        // Plan 1771: the game's loader keeps a part's prefab on its AvailablePart by name; a mod's rescale reads its original from there
        // (TweakScale's updater: PartLoader.getPartInfoByName(name).partPrefab, null here, so no part-level exponent was applied).
        // Plan 1908: the loader's list names a part with underscores where the config has dots (Fill); looked up by the dotted name, the part was
        // not found and was appended to the list the mods were walking (their enumeration threw "Collection was modified").
        if (PartLoader.getPartInfoByName(definition.Name.Replace('.', '_')) is { } known)
        {
            var replaced = known.partPrefab; // plan 2317: the light prefab a mod may have filled (TAC's supplies) keeps its resources
            known.partPrefab = part;
            CarryPrefabResources(replaced, part, null);
        }
        else
        {
            PartLoader.Instance.loadedParts.Add(part.partInfo);
            part.partInfo.partPrefab = part;
        }
        // Plan 1901: the prefab's AvailablePart gets its icon model too (KIS's icon viewer reads avPart.iconPrefab of an item's part; no instance sets it).
        // The listed entry is named with underscores for a dotted config name (above): the icon goes on that entry, or KIS's icon viewer of an item named KAS.JS1 reads none.
        var iconOwner = PartLoader.getPartInfoByName(definition.Name) ?? PartLoader.getPartInfoByName(definition.Name.Replace('.', '_')) ?? part.partInfo;
        if (NeedsIcon(iconOwner.iconPrefab))
            iconOwner.iconPrefab = IconPrefabOf(modelRoots, definition.Name);
        part.partName = definition.Name;
        part.mass = (float)NativeModuleProvider.PartMassTonnes(definition);
        part.CrewCapacity = Periapsis.Data.Parts.PartCrewCapacity.Read(definition); // plan 2312: the seats of the prefab, as the instance's
        AddConfigResources(part, definition); // Plan 1771: the prefab's capacities are the originals a mod's rescale scales from (ScaleExponents zips them)
        NativeModuleProvider.EnsureConfigAttachNodes(part, definition); // Plan 1771: a mod's rescale finds each node of the instance in the original (the prefab)
        world._prefabs[definition.Name] = part;
        BuildModel(go, clips, modelRoots);
        AddVolumeBounds(world, definition, go);
        part.collider = ColliderOf(go);
        var (scene, flight, editor, game) = (HighLogic.LoadedScene, HighLogic.LoadedSceneIsFlight, HighLogic.LoadedSceneIsEditor, HighLogic.LoadedSceneIsGame);
        // The original's loader gives a part its definition entry after compiling it [P]; while its modules load, the prefab has none. Measured: with
        // the entry already set, B9PartSwitch's load threw a null reference and kept no subtype.
        var info = part.partInfo;
        HighLogic.LoadedScene = GameScenes.LOADING;
        HighLogic.LoadedSceneIsFlight = false;
        HighLogic.LoadedSceneIsEditor = false;
        // Plan 1836: the loading scene is not a game scene, so a prefab's modules see LoadedSceneIsGame false here. ReStock's launch clamp finds its tower
        // transforms in OnLoad only then (`if (!HighLogic.LoadedSceneIsGame)`); with the flight's true the prefab kept them null and every instance
        // threw in OnStart and LateUpdate.
        HighLogic.LoadedSceneIsGame = false;
        try
        {
            // Plan 1923: a module wakes as it is added (AddComponent, then OnAwake), and the original's loader adds the prefab's modules in the loading
            // scene. Added under the editor's flag, TweakScale's OnAwake called Setup before its prefab had a ScaleType (SetupFromConfig(null), the
            // NullReferenceException of 17 to 18 sites in an editor run): SetupPrefab, which sets it, runs in OnLoad below. So the flags cover the adding too.
            // Plan 1959: the prefab carries the extra modules too: an instance copies its module's serialized state from the prefab's (KIS's inventory
            // keeps its sound group there, the instance's OnStart reads it, and a kerbal's instance had none: a null reference in OnStart).
            var (modules, nodes) = AddModules(world, part, definition, resolve, extraModules);
            // Plan 2360: the full prefab says it is a pod (or a person) as the light one does; it replaces the light one in the loader's list.
            AddIdentityModules(world, part, definition.SourceNode.Nodes.Where(n => n.Name == "MODULE").Select(n => n.GetValues("name") is { Count: > 0 } v ? v[0].Trim() : ""));
            part.partInfo = null!;
            // Plan 2124: the loader is not ready while a part compiles: Kerbal Attachment System's utility library reads a module's part-config fields
            // (the cable renderer's end joints and their head model) from the node only then, and copies them from the prefab once the loader is ready.
            PartLoader.PeriapsisCompiling = true;
            for (var i = 0; i < modules.Count; i++)
            {
                var (m, _) = modules[i];
                var node = nodes[i];
                world.Runtime.Guard(() => m.Load(node));
            }
        }
        finally
        {
            PartLoader.PeriapsisCompiling = false;
            // Plan 1931: the loader's entry of this part, once it is compiled, is the prefab's AvailablePart (the original's loader gives it one; KIS's
            // CheckItemStackable reads partConfig from the prefab's partInfo when the item is made from the prefab: AddItem(Part, int, int)). Only the
            // entry this prefab was registered on; a part with no entry keeps the empty one.
            part.partInfo = PartLoader.getPartInfoByName(definition.Name.Replace('.', '_')) is { } entry && ReferenceEquals(entry.partPrefab, part) ? entry : info;
            HighLogic.LoadedScene = scene;
            HighLogic.LoadedSceneIsFlight = flight;
            HighLogic.LoadedSceneIsEditor = editor;
            HighLogic.LoadedSceneIsGame = game;
        }
        // Inactive once loaded (a prefab is never stepped): made active, so its modules woke with their part as an instance's do.
        go.SetActive(false);
        return part;
    }

    /// <summary>
    /// Plan 1615: one model object under <paramref name="parent"/>: its name, local pose and scale as the file has them (the original's frame, so no
    /// axis change [P]), active flag, a <see cref="MeshRenderer"/> (or <see cref="SkinnedMeshRenderer"/>) when it carries a mesh that is not only a collider,
    /// a <see cref="Light"/> with its file's intensity, range and colour, then its children.
    /// </summary>
    /// <summary>
    /// Plan 1665: the part's collider: the first its model has, else a box round its drawn meshes on the model object. Every part of the original has
    /// one, but our model reader finds none in some stock files (the small RCS blocks, the fuel line, the small gear bay, the surface antenna: 14 of the
    /// Aeris 4A's 40 parts) [H: their collider is in a form the reader does not keep]; without one the aerodynamics mod leaves the part out and never builds
    /// its voxel model (it waits for every part).
    /// </summary>
    /// <summary>Plan 1799: a wheel collider's friction curve from its five file numbers (extremum slip and value, asymptote slip and value, stiffness).</summary>
    private static WheelFrictionCurve FrictionCurve(float[] v) => new()
    {
        extremumSlip = v[0], extremumValue = v[1], asymptoteSlip = v[2], asymptoteValue = v[3], stiffness = v[4],
    };

    private static Collider? ColliderOf(GameObject go)
    {
        // Plan 1799: a wheel collider is not the part's collision shape (the aerodynamics read the part's own collider, the mesh or box).
        if (go.GetComponentsInChildren<Collider>(true).FirstOrDefault(c => c is not WheelCollider) is { } shape)
            return shape;
        if (go.GetComponentsInChildren<Collider>(true) is { Length: > 0 } found)
            return found[0];
        var toPart = go.transform.worldToLocalMatrix;
        Vector3? min = null, max = null;
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh is not { vertices.Length: > 0 } mesh)
                continue;
            var m = toPart * mf.transform.localToWorldMatrix;
            var b = mesh.bounds;
            for (var i = 0; i < 8; i++)
            {
                var corner = m.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z));
                min = min is { } a ? Vector3.Min(a, corner) : corner;
                max = max is { } z ? Vector3.Max(z, corner) : corner;
            }
        }
        if (min is not { } lo || max is not { } hi)
            return null;
        // The stand-in box sits on an object of its own under the model, as a model file's collider does: Procedural Fairings' side releases the colliders
        // it does not reuse by destroying their objects, and a box on the model root took the whole model with it (the side drew nothing after a reshape).
        var model = go.transform.Find("model")?.gameObject ?? go;
        var holder = new GameObject("collider (stand-in box)");
        holder.transform.SetParent(model.transform, false);
        var box = holder.AddComponent<BoxCollider>(); // at the model's own frame, as the box on the model was
        box.center = (lo + hi) * 0.5f;
        box.size = hi - lo;
        return box;
    }

    /// <summary>Plan 1665: one stand-in mesh of a model object's meshes (positions in the object's frame as the file has them, every submesh's triangles).</summary>
    internal static Mesh MeshOf(IReadOnlyList<Periapsis.Data.Model.MeshData> meshes, string name)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var m in meshes)
        {
            var offset = vertices.Count;
            for (var i = 0; i + 2 < m.Positions.Length; i += 3)
                vertices.Add(new Vector3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]));
            foreach (var sub in m.Submeshes)
                foreach (var index in sub.Indices)
                    triangles.Add(index + offset);
        }
        var mesh = new Mesh { name = name, vertices = vertices.ToArray(), triangles = triangles.ToArray() };
        // Plan 2124: the texture coordinates, when every mesh has its own (a mod's copy of the object is drawn with them).
        if (meshes.All(m => m.Uv0 is { } uv0 && uv0.Length == 2 * (m.Positions.Length / 3)))
        {
            var uvs = new List<Vector2>(vertices.Count);
            foreach (var m in meshes)
                for (var i = 0; i + 1 < m.Uv0!.Length; i += 2)
                    uvs.Add(new Vector2(m.Uv0[i], m.Uv0[i + 1]));
            mesh.uv = uvs.ToArray();
        }
        if (vertices.Count > 0)
        {
            var min = vertices[0];
            var max = vertices[0];
            foreach (var v in vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
            var b = new Bounds();
            b.SetMinMax(min, max);
            mesh.bounds = b;
        }
        return mesh;
    }

    internal static void BuildModelObject(Periapsis.Data.Model.ObjectNode node, Transform parent)
    {
        var go = new GameObject(node.Name);
        go.transform.SetParent(parent);
        if (node.Position is { Length: >= 3 } p)
            go.transform.localPosition = new Vector3(p[0], p[1], p[2]);
        if (node.Rotation is { Length: >= 4 } r)
            go.transform.localRotation = new Quaternion(r[0], r[1], r[2], r[3]);
        if (node.Scale is { Length: >= 3 } s)
            go.transform.localScale = new Vector3(s[0], s[1], s[2]);
        var drawn = node.Meshes.Where(m => !m.IsCollision).ToList();
        if (drawn.Count > 0)
        {
            Renderer renderer = drawn.Any(m => m.IsSkinned) ? go.AddComponent<SkinnedMeshRenderer>() : go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(Shader.Find("KSP/Bumped")) { name = node.Name };
            // Plan 1620: the colour properties every part shader has (the game's emissive, burn and temperature glow and the tint; _EmissiveColor is in
            // every old-layout material block our .mu reader decodes, the others [H]), so a mod that asks HasProperty before colouring a part goes on.
            foreach (var property in new[] { "_Color", "_EmissiveColor", "_BurnColor", "_TemperatureColor" })
                renderer.sharedMaterial.PeriapsisDeclare(property);
            // Plan 1665: the drawn geometry itself (the aerodynamics mod voxelises a part from its mesh filters' or skinned renderers' meshes).
            var mesh = MeshOf(drawn, node.Name);
            if (renderer is SkinnedMeshRenderer skinned)
                skinned.sharedMesh = mesh;
            else
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
        }
        // Plan 1665: the file's colliders (a mesh collider's mesh, a box), so a part has a collider and a mod that shapes a part from its colliders can.
        var collision = node.Meshes.Where(m => m.IsCollision).ToList();
        if (collision.Count > 0)
            go.AddComponent<MeshCollider>().sharedMesh = MeshOf(collision, node.Name);
        else if (node.HasMeshCollider)
            go.AddComponent<MeshCollider>().sharedMesh = go.GetComponent<MeshFilter>()?.sharedMesh;
        if (node.SphereCollider is { } sphere)
        {
            var sc = go.AddComponent<SphereCollider>();
            sc.radius = sphere.Radius;
            sc.center = new Vector3(sphere.CenterX, sphere.CenterY, sphere.CenterZ);
        }
        if (node.CapsuleCollider is { } capsule)
        {
            var cc = go.AddComponent<CapsuleCollider>();
            cc.radius = capsule.Radius;
            cc.height = capsule.Height;
            cc.direction = capsule.Direction;
            cc.center = new Vector3(capsule.CenterX, capsule.CenterY, capsule.CenterZ);
        }
        if (node.BoxCollider is { } box)
        {
            var bc = go.AddComponent<BoxCollider>();
            bc.size = new Vector3(box.SizeX, box.SizeY, box.SizeZ);
            bc.center = new Vector3(box.CenterX, box.CenterY, box.CenterZ);
        }
        // Plan 1799: a mod's wheel collider (a Firespitter wheel or gear): the file's numbers, which the mod's own code then reads and sets.
        if (node.WheelCollider is { } wheel)
        {
            var wc = go.AddComponent<WheelCollider>();
            wc.mass = wheel.Mass;
            wc.radius = wheel.Radius;
            wc.suspensionDistance = wheel.SuspensionDistance;
            wc.center = new Vector3(wheel.CenterX, wheel.CenterY, wheel.CenterZ);
            wc.suspensionSpring = new JointSpring { spring = wheel.SpringStiffness, damper = wheel.SpringDamper, targetPosition = wheel.SpringTarget };
            wc.forwardFriction = FrictionCurve(wheel.ForwardFriction);
            wc.sidewaysFriction = FrictionCurve(wheel.SidewaysFriction);
        }
        if (node.Light is { } l)
        {
            var light = go.AddComponent<Light>();
            light.intensity = l.Intensity;
            light.range = l.Range;
            light.color = new Color(l.ColorR, l.ColorG, l.ColorB, l.ColorA);
            light.enabled = l.Enabled;
        }
        // Plan 1631: a particle emitter the file carries, with its settings (SmokeScreen reads them to build its own emitters).
        if (node.ParticleEmitter is { } pe)
        {
            var e = go.AddComponent<KSPParticleEmitter>();
            e.emit = pe.Emit;
            e.shape = (KSPParticleEmitter.EmissionShape)pe.Shape;
            e.shape1D = pe.Shape1D;
            e.shape2D = new Vector2(pe.Shape2D[0], pe.Shape2D[1]);
            e.shape3D = new Vector3(pe.Shape3D[0], pe.Shape3D[1], pe.Shape3D[2]);
            e.color = new Color(pe.Color[0], pe.Color[1], pe.Color[2], pe.Color[3]);
            e.minSize = pe.SizeMin;
            e.maxSize = pe.SizeMax;
            e.minEnergy = pe.EnergyMin;
            e.maxEnergy = pe.EnergyMax;
            e.minEmission = pe.EmissionMin;
            e.maxEmission = pe.EmissionMax;
            e.worldVelocity = new Vector3(pe.WorldVelocity[0], pe.WorldVelocity[1], pe.WorldVelocity[2]);
            e.localVelocity = new Vector3(pe.LocalVelocity[0], pe.LocalVelocity[1], pe.LocalVelocity[2]);
            e.rndVelocity = new Vector3(pe.RandomVelocity[0], pe.RandomVelocity[1], pe.RandomVelocity[2]);
            e.angularVelocity = pe.AngularVelocity;
            e.rndAngularVelocity = pe.RandomAngularVelocity;
            e.rndRotation = pe.RandomRotation;
            e.doesAnimateColor = pe.AnimateColor;
            // The file's colour animation: 20 numbers, five RGBA colours (an empty list made SmokeScreen's per-frame emission throw an index error).
            e.colorAnimation = Enumerable.Range(0, pe.ColorAnimation.Length / 4)
                .Select(i => new Color(pe.ColorAnimation[4 * i], pe.ColorAnimation[4 * i + 1], pe.ColorAnimation[4 * i + 2], pe.ColorAnimation[4 * i + 3])).ToArray();
            e.rndForce = new Vector3(pe.RandomForce[0], pe.RandomForce[1], pe.RandomForce[2]);
            e.force = new Vector3(pe.Force[0], pe.Force[1], pe.Force[2]);
            // The emitter's object also carries a particle system and its renderer, which the effect reads with the emitter (measured: SmokeScreen's
            // emitter constructor ran without fault on a system, renderer and emitter made by hand, and threw a null reference on the model's object
            // while it had only the emitter) [P: the loader backs an emitter with a particle system].
            if (go.GetComponent<ParticleSystem>() == null)
                go.AddComponent<ParticleSystem>();
            if (go.GetComponent<ParticleSystemRenderer>() is { } pr && pr.sharedMaterial == null)
                pr.sharedMaterial = new Material(Shader.Find("KSP/Particles/Additive")) { name = node.Name };
        }
        foreach (var child in node.Children)
            BuildModelObject(child, go.transform);
        if (!node.IsActive)
            go.SetActive(false);
    }

    /// <summary>Plan 1611: takes the part off its vessel and destroys its object (plan 1612: a vessel left with no parts leaves the world).</summary>
    public void Remove(NativeWorld world)
    {
        var vessel = Part.vessel ?? world.Vessel;
        vessel.parts.Remove(Part);
        // Plan 1880: the neighbours' links to the part leave with it (a link to a part outside the vessel is a KeyNotFound in a mod's fuel simulation).
        Periapsis.ModHost.Native.PartLinkPruner.Prune(vessel.parts);
        vessel.PeriapsisRefreshRoot(); // plan 1642
        vessel.protoVessel.protoPartSnapshots.Remove(Part.protoPartSnapshot);
        world.Runtime.Guard(() => UnityEngine.Object.DestroyImmediate(Part.gameObject));
        world.DropIfEmpty(vessel);
    }

    /// <summary>Plan 1612: the part's saved form gets each DLL module's saved node (<c>ProtoPartModuleSnapshot</c>: name and values).</summary>
    public void RefreshSnapshot()
    {
        var snapshot = Part.protoPartSnapshot;
        if (snapshot is null)
            return;
        var saved = Save();
        snapshot.modules.Clear();
        for (var i = 0; i < saved.Count; i++)
        {
            var proto = new ProtoPartModuleSnapshot { moduleName = saved[i].GetValue("name") ?? "", moduleValues = saved[i] };
            snapshot.modules.Add(proto);
            // Plan 1615: a module's own snapshot field is its entry here (DMagic's seismic handler reads the hammer's and the pod's) [P].
            Modules[i].Module.snapshot = proto;
        }
    }

    /// <summary>
    /// Plan 1612: poses the part in its vessel's frame. Plan 1615 correction: our assembly frame holds the craft file's own numbers (Y up, the file's
    /// handedness; <c>CraftAssembly</c> mirrors only when it goes to the sim's body frame), which is the frame the original's parts and models are in, so
    /// the pose is taken as is [P]. Plan 1612 swapped Y and Z as for an inertial position (<see cref="NativeWorld.ToWorld"/>); no test read a pose
    /// direction then, and DMagic's seismic hammer cast its ray sideways under it.
    /// </summary>
    public void Pose(Periapsis.Sim.World.ExternalPartPose pose)
    {
        Part.transform.localPosition = new Vector3((float)pose.X, (float)pose.Y, (float)pose.Z);
        Part.transform.localRotation = new Quaternion((float)pose.Qx, (float)pose.Qy, (float)pose.Qz, (float)pose.Qw);
    }

    /// <summary>Each DLL module's saved node (<c>MODULE</c>, written by <see cref="PartModule.Save"/>).</summary>
    public List<StubNode> Save()
    {
        var list = new List<StubNode>();
        foreach (var (m, _) in Modules)
        {
            var node = new StubNode("MODULE");
            m.Save(node);
            list.Add(node);
        }
        return list;
    }
}
