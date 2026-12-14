// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Everything a presentation head needs to turn an install root and an entry intent into a <see cref="DemoFreePlaySession"/>:
/// stock body catalogue, elevation sampler and KSC site flatten, part catalogue, resource densities, physics config, drag
/// cubes, localization, runway spawn resolution and the session itself. Engine-free: the Unity host and the Godot head both
/// call it, and each supplies only its own logging through <see cref="FlightSessionRequest.Log"/> and
/// <see cref="FlightSessionRequest.Warn"/>.
/// </summary>
public static class FlightSessionBootstrap
{
    /// <summary>The home body in stock content (Kerbin).</summary>
    public const int HomeBodyId = 5;

    /// <summary>The id the demo configuration used before stock bodies existed; remapped to <see cref="HomeBodyId"/>.</summary>
    public const int LegacyDemoBodyId = 2;

    /// <summary>Builds a session. Optional inputs may be left at their defaults; the install root is required.</summary>
    /// <param name="request">The entry intent and content roots.</param>
    /// <returns>The session plus the loaded catalogues the heads read afterwards.</returns>
    /// <exception cref="StockBodiesLoadException">The stock body catalogue could not be built from the install.</exception>
    public static FlightSessionBootstrapResult Create(FlightSessionRequest request)
    {
        // DemoFreePlaySession.Create reads the install root from a setting outside its arguments (physics config,
        // ladders, RCS). Name it only for this call and put the previous value back: left set, it leaks into every later
        // session, which broke ControlFrame089Tests' "no physics config" fixture in the full suite (CoastingHoldTests
        // documents the same trap). Plan 2218: it is named for this call's own thread and tasks, not in the process-wide
        // environment variable, so a session another thread builds at the same time does not read it.
        var previous = DemoFreePlaySession.InstallRootForCreate.Value;
        try
        {
            return CreateCore(request);
        }
        finally
        {
            DemoFreePlaySession.InstallRootForCreate.Value = previous;
        }
    }

    private static FlightSessionBootstrapResult CreateCore(FlightSessionRequest request)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrEmpty(request.InstallRoot))
            throw new ArgumentException("An install root is required.", nameof(request));

        var root = request.InstallRoot;
        // Plan 420: where the bootstrap's time goes, one line at the end (the loading screen's first step is this call).
        var lapClock = System.Diagnostics.Stopwatch.StartNew();
        var laps = new List<string>();
        void Lap(string name)
        {
            laps.Add(name + " " + lapClock.ElapsedMilliseconds);
            lapClock.Restart();
        }
        var log = new Logger(request.Log, request.Warn);
        var spaceCentre = request.SpaceCentre;
        var resume = request.Resume;

        // Make the install root visible to the DemoFreePlaySession physics config loader (restored by Create).
        DemoFreePlaySession.InstallRootForCreate.Value = root;

        // Plan 420: the install-wide reads (body catalogue, part catalogue, densities, physics, drag cubes, localization, the definitions) come from a BootstrapData: preloaded by the head while
        // the player picked a game, or started now, all at once on threads of their own. With neither (the default, and every unit test) they run one after another here, as before the plan.
        var data = request.Data ?? BootstrapData.Fresh(root, parallel: false);
        // The height and biome maps are the biggest read and depend on nothing: they start first and are waited for where the sampler is needed.
        System.Threading.Tasks.Task<BodyElevationCatalog?>? elevationTask = null;
        if (request.ElevationCatalog is null)
            elevationTask = ElevationPrefetch.Take(root) ?? (data.IsParallel
                ? System.Threading.Tasks.Task.Factory.StartNew(() => ElevationPrefetch.LoadWithSampler(root, log.Info, log.Warn), System.Threading.Tasks.TaskCreationOptions.LongRunning)
                : null);

        // Stock body catalogue (required).
        var bodyId = request.BodyId;
        var kspDataDir = Periapsis.Data.Content.InstallLayout.DataDirectory(root);
        Periapsis.Data.Scene.BodyCatalogue stockBodies;
        string stockConfigText;
        {
            var read = data.Bodies;
            if (read.Value is null)
                throw new StockBodiesLoadException(read.Error?.Message ?? "the stock body catalogue could not be built", read.Error ?? new InvalidOperationException("no stock body catalogue"));
            read.Replay(log.Info, log.Warn);
            stockBodies = read.Value.Bodies;
            stockConfigText = read.Value.ConfigText;
            if (bodyId == LegacyDemoBodyId)
                bodyId = HomeBodyId;
        }

        var bodies = BodyCatalogueConfig.Parse(stockConfigText).ToList();
        Lap("bodies");

        // Elevation sampler and biome maps: the caller's catalogue if it has one (the Unity host shares its cache), else
        // a fresh parse. One sampler per catalogue, so the flatten below is seen by every later reader.
        var elevation = request.ElevationCatalog ?? (elevationTask is not null ? elevationTask.GetAwaiter().GetResult() : BodyElevationCatalog.Load(root, log.Info, log.Warn));
        Lap("height and biome maps");
        var sampler = elevation?.Sampler;
        Lap("elevation sampler");

        // Level the ground under the space centre. Its geometry is one rigid flat slab (docs/17 SS5.3: every facility node
        // sits at the same site-frame y), so terrain that is not equally flat pokes through the buildings near the pad and
        // drops away beneath them further out. Registered on the sampler so the surface query, the rendered terrain and the
        // wheel collider all read the same ground. Done here because only this scope knows which body the space centre is
        // on and how big it is.
        if (sampler == null)
        {
            // Warned, not silent: a missing flatten does not fail loudly on its own, it just leaves every building standing
            // over a hole, which is expensive to diagnose from the symptom alone.
            log.Warn("[Periapsis] KSC site flatten NOT registered: no elevation sampler yet (height-map catalogue did not load).");
        }
        // Plan 2218: under the sampler's lock, because a catalogue is shared (two sessions made at once on one catalogue both saw "no flatten yet", or one
        // read the ground while the other had registered the first site and not the rest).
        else lock (sampler) if (sampler.SiteFlattens.Count > 0)
        {
            log.Warn("[Periapsis] KSC site flatten already present (" + sampler.SiteFlattens.Count + ") - not re-registering.");
        }
        else
        {
            var kscBody = bodies.FirstOrDefault(b => b.Id == bodyId);
            if (kscBody.EquatorialRadius is not double kscRadius || kscRadius <= 0)
            {
                log.Warn("[Periapsis] KSC site flatten NOT registered: body " + bodyId
                         + " has no equatorial radius in the catalogue.");
            }
            else
            {
                // The convention conversion this needs is subtle enough that it lives in tested sim code — see
                // CreateSpaceCentreSiteFlatten for the geodetic-vs-elevation-map longitude trap it exists to avoid.
                var pad = DemoFreePlaySession.PadGeodetic(kscBody);
                var flatten = DemoFreePlaySession.CreateSpaceCentreSiteFlatten(bodyId, kscRadius, pad,
                    kscBody.SpaceCentreGroundMetres, kscBody.SpaceCentreSiteRadiusMetres);
                sampler.AddSiteFlatten(flatten);
                // Plan 256: procedural relief on top of the elevation map. Registered with the flatten so it never exists
                // without the site that keeps it off the pad.
                sampler.SetTerrainDetail(bodyId, new TerrainDetail(seed: 256));
                // Plan 346: level the ground under the other placed sites too (the island airfield, the second space centre, the mobile pads).
                try
                {
                    // Plan 2332 (slice O): the objects a planet pack's template removes are not levelled.
                    var surfaceRecords = data.SurfaceObjects is { } allSurfaceRecords ? SurfaceObjectRemovals.Apply(allSurfaceRecords, bodies) : null;
                    if (surfaceRecords is not null)
                    {
                        foreach (var (siteName, siteFlatten) in SurfaceSites.Flattens(surfaceRecords, sampler, bodyId, kscRadius))
                        {
                            sampler.AddSiteFlatten(siteFlatten);
                            log.Info($"[Periapsis] site flatten registered for '{siteName}': inner={siteFlatten.InnerRadiusMetres:F0} outer={siteFlatten.OuterRadiusMetres:F0} "
                                     + $"pinned={(siteFlatten.CentreElevationMetres is { } pin ? pin.ToString("F2") : "natural")}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.Warn("[Periapsis] surface-object site flattens NOT registered: " + ex.Message);
                }
                log.Info($"[Periapsis] KSC site flatten registered on body {bodyId} "
                         + $"radius={kscRadius:F0} "
                         + $"inner={flatten.InnerRadiusMetres:F0} "
                         + $"outer={flatten.OuterRadiusMetres:F0} "
                         + $"drop={flatten.RenderDropMetres:F2} "
                         + $"elevLat={flatten.LatitudeRadians * 180.0 / System.Math.PI:F6} "
                         + $"elevLon={flatten.LongitudeRadians * 180.0 / System.Math.PI:F6} "
                         + $"(geodetic {pad.LatitudeDegrees:F6}, "
                         + $"{pad.LongitudeDegrees:F6})");
            }
        }

        Lap("site flattens");
        // Craft path. Absolute paths (launch.craft in persistentDataPath) must not be prefixed with the install root.
        string? resolvedCraftPath = null;
        if (!spaceCentre)
            resolvedCraftPath = ResolveExistingCraftPath(request.CraftPath, root, log);

        var gameData = Path.Combine(root, "GameData");

        // The part catalogue, the resource densities, Physics.cfg and the drag cubes (a failure is a warning, not silence: attitude dynamics or most drag data would be missing).
        var partsRead = data.Parts.OrThrow();
        Lap("part catalogue (wait)");
        partsRead.Replay(log.Info, log.Warn);
        Lap("part catalogue (log replay)");
        var partCatalogue = partsRead.Value;
        // RESOURCE_DEFINITION nodes (stock densities in tonnes/unit, ×1000 → kg/unit for the sim).
        var densitiesRead = data.Densities.OrThrow();
        densitiesRead.Replay(log.Info, log.Warn);
        var resourceDensities = densitiesRead.Value;
        var physicsRead = data.Physics;
        physicsRead.Replay(log.Info, log.Warn);
        var physicsConfig = physicsRead.Value;
        var dragRead = data.DragCubes;
        dragRead.Replay(log.Info, log.Warn);
        var dragCubes = dragRead.Value;

        Lap("part catalogue, densities, physics, drag cubes");
        // A spaceplane-hangar launch starts on the runway lying level, not stood on the pad. Resolved here (not inside
        // Create) so the pad stays the session's PadBodyFixedPosition.
        Vec3? runwaySpawn = null;
        Vec3? runwayNose = null;
        if (!spaceCentre && !resume && request.RequestRunway)
        {
            var bodyForRunway = bodies.FirstOrDefault(b => b.Id == bodyId);
            if (bodyForRunway.EquatorialRadius is > 0)
            {
                // Position and height are measured constants keyed to the pad (see
                // DemoFreePlaySession.StockRunwayLatitudeDegrees); the site is a flat plane laid tangent at the pad.
                runwaySpawn = DemoFreePlaySession.ResolveRunwayBodyFixedPosition(bodyForRunway, sampler);
                runwayNose = DemoFreePlaySession.ResolveRunwayNoseBodyFixed(runwaySpawn.Value, bodyForRunway);
                // Plan 417: a game whose pad and runway are not at the top level starts on the strip those levels have.
                if (request.RunwayMarkers is { } markers)
                {
                    var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(bodyForRunway, sampler);
                    (runwaySpawn, runwayNose) = RunwayStripRules.SpawnOf(RunwayStripRules.Resolve(pad, markers), DemoFreePlaySession.RunwaySpawnClearanceMetres);
                }
                log.Info($"[Periapsis] Runway launch: spawning at {runwaySpawn.Value}");
            }
            else
            {
                log.Warn("[Periapsis] Runway launch requested but body " + bodyId +
                         " has no equatorial radius — falling back to the pad.");
            }
        }

        // Part localization: titles and the craft's vessel name are localization keys in stock content.
        var localizationRead = data.Localization;
        localizationRead.Replay(log.Info, log.Warn);
        var localization = localizationRead.Value;

        // Plan 219/221: every fresh (non-resume) world starts at the daylight UT, unless a harness override is set for a launch.
        double startUniversalTime = resume
            ? 0
            : (!spaceCentre && request.StartUniversalTimeOverride is double launchUt
                ? launchUt
                : !spaceCentre && request.StartSunElevationDegrees is double sunElevation
                    ? SunElevationStartUniversalTime(stockConfigText, bodyId, sunElevation, log)
                    : NewGameStartUniversalTime(stockConfigText, bodyId, log));

        var session = DemoFreePlaySession.Create(
            bodyId: bodyId,
            altitudeAboveSurface: request.AltitudeMetres,
            bodiesConfigText: stockConfigText,
            // A resume loads its vessels from the save; spawning a default pad vessel first would leave stale presentation
            // state pointing at a vessel the world no longer contains. A runway launch is a surface spawn too.
            spawnOnPad: resume ? false : (request.SpawnOnPad || runwaySpawn is not null),
            elevationSampler: sampler,
            externalCraftPath: spaceCentre ? null : resolvedCraftPath,
            externalPartCatalogue: partCatalogue,
            externalResourceDensities: resourceDensities,
            physicsConfig: physicsConfig,
            dragCubes: dragCubes,
            suppressProbeFallback: spaceCentre,
            surfaceSpawnBodyFixed: runwaySpawn,
            surfaceSpawnNoseBodyFixed: runwayNose,
            localization: localization,
            startUniversalTime: startUniversalTime,
            partModels: data.PartModels);

        session.SetPhysicsRates(request.PhysicsTickHighHz, request.PhysicsTickLowHz); // plans 1485, 1494
        session.SetLandingMargins(request.LandingStopMarginMetres, request.LandingReactionSeconds); // plan 1551
        Lap("localization, session");
        // Plan 210: which biome a point is in, over the maps built at load beside the elevation sampler.
        var biomes = elevation?.Biomes;
        if (biomes != null)
            session.Biomes = new BiomeLookup(biomes, localization);

        // Plan 208: where ore is found, read from the install's resource configs (what a drill digs out of the ground).
        if (data.Abundance.OrThrow().Value is { } abundance)
            session.ResourceAbundance = abundance;

        // Plan 688: a real game spawns asteroids around the home body (docs/41); a scripted run asks for it.
        session.SpaceObjectSpawning = request.SpawnSpaceObjects;
        // Plan 1646: a planet pack's own asteroid groups around its bodies (read only when spawning is on; empty with no pack).
        if (request.SpawnSpaceObjects)
            session.SpaceObjectGroups = Periapsis.Data.Scene.SpaceObjectSpawnGroups.ForInstall(root, log.Warn);

        // Plan 404: the science definitions and each body's multipliers and thresholds, read once (no gameplay yet; the debug window shows the subject).
        // Plan 408: the crew traits (what each trait does at a level). Plan 407: the tech tree (nodes, links, costs) and the catalogue its nodes list their parts from.
        var definitionsRead = data.DefinitionsRead;
        definitionsRead.Replay(log.Info, log.Warn);
        if (definitionsRead.Value is { } definitions)
        {
            if (definitions.Experiments is not null && definitions.BodyScience is not null)
            {
                session.ScienceExperiments = definitions.Experiments;
                session.ScienceBodies = new Periapsis.Sim.Science.BodyScienceTable(definitions.BodyScience);
            }
            if (definitions.Traits is not null)
                session.CrewTraitCatalogue = definitions.Traits;
        }

        // Plan 415: the costs of a craft come from the part catalogue and the resource definitions' unit costs.
        session.TechParts ??= partCatalogue;
        if (data.UnitCosts.OrThrow().Value is { } unitCosts)
            session.ResourceUnitCosts = unitCosts;
        // Plan 417: a craft's launch mass (the pad's and the runway's limit) needs what its tanks hold in tonnes.
        session.ResourceDensitiesKgPerUnit = resourceDensities;

        if (definitionsRead.Value?.TechTree is { } techTree)
        {
            session.TechTree = techTree;
            session.TechParts = partCatalogue;
        }

        // Plan 421: the contract definitions (types, base rewards, deadlines, agencies) and the words contracts are written in.
        try
        {
            session.ContractCatalogue = Periapsis.Data.Contracts.ContractsCatalogue.FromInstall(root);
            // Plan 2351: a contract's text shows a body by its shown name (the internal name stays the stored argument). Built once, on first use.
            var shownBodyNames = new Lazy<Dictionary<string, string>>(() => ContractBodyShownNames(session.World.Bodies));
            session.ContractTexts = new Periapsis.Sim.Contracts.ContractTexts(localization)
            {
                BodyShownName = name => shownBodyNames.Value.TryGetValue(name, out var shown) ? shown : null,
            };
            // Plan 1399: Contract Configurator packs (CONTRACT_TYPE / CONTRACT_GROUP nodes of GameData), read on the first offer.
            session.ConfigContractSource = new Lazy<Periapsis.Sim.Contracts.Config.ConfigContractSet?>(() =>
                Periapsis.Sim.Contracts.Config.ConfigContractLoader.Load(Periapsis.Data.Content.ConfigDatabase.ForInstall(root)) is { Types.Count: > 0 } set ? set : null);
            session.ContractCraftRoot = gameData; // plan 1441: where a SpawnVessel behaviour's craftURL is read from
            foreach (var problem in session.ContractCatalogue.Problems)
                log.Warn("[Periapsis] Contracts.cfg: " + problem);
        }
        catch (Exception ex)
        {
            log.Warn("[Periapsis] Contract definitions not loaded: " + ex.Message);
        }

        // Plan 424: the strategy definitions (departments, strategies and their effects) and their words.
        try
        {
            session.StrategyCatalogue = Periapsis.Data.Strategies.StrategyCatalogue.FromInstall(root);
            session.StrategyTexts = new Periapsis.Sim.Career.StrategyTexts(localization);
            foreach (var problem in session.StrategyCatalogue.Problems)
                log.Warn("[Periapsis] Strategies: " + problem);
        }
        catch (Exception ex)
        {
            log.Warn("[Periapsis] Strategy definitions not loaded: " + ex.Message);
        }

        Lap("science, crew, tech tree");
        log.Info("[Periapsis] session bootstrap (ms): " + string.Join(", ", laps));
        log.Info("[Periapsis] session create (ms): " + session.CreateTimings);
        // Plan 048 Decision 2: report parts whose drag cube fell back to the first stored label.
        var dragCubeLabelReport = session.DragCubeLabelReport;
        if (dragCubeLabelReport != null)
            log.Info("[Periapsis] " + dragCubeLabelReport);

        // 051: RCS direction resolution failure, reported once instead of per-part console spam.
        var rcsResolutionFailure = session.RcsResolutionFailure;
        if (rcsResolutionFailure != null)
            log.Warn("[Periapsis] " + rcsResolutionFailure);

        session.RunwayMarkers = request.RunwayMarkers;
        // Commnet step 02: the install's ground stations, read on first use (the scene file is large).
        session.GroundStationReader = () => Periapsis.Data.Scene.GroundStationCatalogue.ReadInstall(root);
        // Plan 1406: the install's anomalies (the placed surface objects), read on first use.
        // Plan 2332 (slice O): the anomalies leave out the objects a planet pack's template removes.
        session.SurfaceObjectReader = () => Periapsis.Data.Scene.SurfaceObjectCatalogue.ReadInstall(root) is { } allSurfaceRecords
            ? SurfaceObjectRemovals.Apply(allSurfaceRecords, bodies) : null;
        return new FlightSessionBootstrapResult(
            session,
            stockBodies,
            stockConfigText,
            bodyId,
            partCatalogue,
            resourceDensities,
            localization,
            physicsConfig,
            dragCubes,
            elevation,
            resolvedCraftPath,
            runwaySpawn,
            runwayNose);
    }

    /// <summary>
    /// The part localization dictionary (every Localization node of the config database: the install's dictionary.cfg and a mod's files). Null when missing or unreadable;
    /// titles then fall back to the part name.
    /// </summary>
    private static LocalizationDictionary? LoadPartLocalization(string installRoot, Logger log)
    {
        var database = Periapsis.Data.Content.ConfigDatabase.ForInstall(installRoot);
        try
        {
            if (database.CatalogueFiles.Any(f => f.File!.Nodes.Any(n => string.Equals(n.Name, "Localization", StringComparison.OrdinalIgnoreCase))))
            {
                var dictionary = LocalizationDictionary.FromDatabase(database);
                LocalizationDictionary.SelectActiveLanguage(database); // plan 1461
                LocalizationDictionary.Ambient = dictionary; // plan 485
                return dictionary;
            }
        }
        catch (Exception ex)
        {
            log.Warn($"[Periapsis] Part localization not loaded from {database.Root}: {ex.Message}");
        }
        return null;
    }

    /// <summary>Plan 280, harness-only: the UT the sun next rises through <paramref name="elevationDegrees"/> (negative: night) at the pad. 0 on failure.</summary>
    private static double SunElevationStartUniversalTime(string bodiesConfigText, int bodyId, double elevationDegrees, Logger log)
    {
        try
        {
            var bodies = BodyCatalogueConfig.Parse(bodiesConfigText).ToList();
            var (padLatitude, padLongitude) = DemoFreePlaySession.PadGeodetic(bodies.FirstOrDefault(b => b.Id == bodyId));
            var ut = SiteDaylight.NextUtWithSunElevation(
                bodies, bodyId,
                padLatitude * System.Math.PI / 180.0,
                padLongitude * System.Math.PI / 180.0,
                fromUt: 0, elevationDegrees, rising: true);
            log.Info($"[Periapsis] Harness start at UT={ut:F0} (sun {elevationDegrees:F0} deg above the pad horizon)");
            return ut;
        }
        catch (Exception e)
        {
            log.Warn("[Periapsis] Sun-elevation start time not computed (" + e.Message + "); starting at UT 0.");
            return 0;
        }
    }

    /// <summary>Daylight start UT (plan 219): the UT the sun is <see cref="DemoFreePlaySession.NewGameSunElevationDegrees"/> above the pad's horizon. 0 on failure.</summary>
    /// <summary>Plan 2351: the internal name → shown name of each body whose shown name differs from it (a planet pack's display names). Empty for the stock system.</summary>
    internal static Dictionary<string, string> ContractBodyShownNames(IEnumerable<Periapsis.Sim.Bodies.BodyRecord> bodies)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var body in bodies)
        {
            if (body.Name is { Length: > 0 } name && body.ShownName is { Length: > 0 } shown && shown != name)
                names[name] = shown;
        }
        return names;
    }

    private static double NewGameStartUniversalTime(string bodiesConfigText, int bodyId, Logger log)
    {
        try
        {
            var bodies = BodyCatalogueConfig.Parse(bodiesConfigText).ToList();
            var ut = DemoFreePlaySession.ComputeNewGameUniversalTime(bodies, bodyId);
            log.Info($"[Periapsis] Fresh world starts at UT={ut:F0} (sun {DemoFreePlaySession.NewGameSunElevationDegrees:F0} deg above the pad horizon)");
            return ut;
        }
        catch (Exception e)
        {
            log.Warn("[Periapsis] Daylight start time not computed (" + e.Message + "); starting at UT 0.");
            return 0;
        }
    }

    /// <summary>
    /// A craft path is either absolute and existing, or relative to the install root. Anything else is null, with a warning.
    /// An editor handoff writes an absolute path under persistentDataPath; the inspector default is relative to the install root.
    /// </summary>
    private static string? ResolveExistingCraftPath(string? path, string installRoot, Logger log)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        if (path!.EndsWith(".sfs", StringComparison.OrdinalIgnoreCase))
        {
            log.Warn($"[Periapsis] Craft path '{path}' is a .sfs file, ignoring");
            return null;
        }

        if (Path.IsPathRooted(path) && File.Exists(path))
            return path;

        var combined = Path.Combine(installRoot, path);
        if (File.Exists(combined))
            return combined;
        log.Warn("[Periapsis] Craft file not found: " + combined);
        return null;
    }

    private sealed class Logger
    {
        private readonly Action<string>? _info;
        private readonly Action<string>? _warn;

        public Logger(Action<string>? info, Action<string>? warn)
        {
            _info = info;
            _warn = warn;
        }

        public void Info(string message) => _info?.Invoke(message);

        public void Warn(string message) => (_warn ?? _info)?.Invoke(message);
    }
}

/// <summary>Inputs for <see cref="FlightSessionBootstrap.Create"/>. Set only what the entry intent needs.</summary>
public sealed class FlightSessionRequest
{
    /// <summary>The install root (the directory holding <c>GameData</c>, <c>KSP_x64_Data</c>, <c>Physics.cfg</c>).</summary>
    public string InstallRoot { get; set; } = string.Empty;

    /// <summary>
    /// The craft file: absolute, or relative to <see cref="InstallRoot"/>. Null or empty means no craft. Ignored for a
    /// space-centre entry.
    /// </summary>
    public string? CraftPath { get; set; }

    /// <summary>Enter the space centre with no vessel (no craft, no probe fallback).</summary>
    public bool SpaceCentre { get; set; }

    /// <summary>Resume a saved game. The vessels come from the save, so the session is not spawned on the pad.</summary>
    public bool Resume { get; set; }

    /// <summary>Launch from the runway (spaceplane hangar). Falls back to the pad when the body has no radius.</summary>
    public bool RequestRunway { get; set; }

    /// <summary>Plan 417: the pad's and the runway's markers at the levels the buildings stand at; null uses the measured level-3 strip. The session keeps them for later runway launches.</summary>
    public RunwaySiteMarkers? RunwayMarkers { get; set; }

    /// <summary>The body id, as the host supplies it. 2 is remapped to <see cref="FlightSessionBootstrap.HomeBodyId"/>.</summary>
    public int BodyId { get; set; } = FlightSessionBootstrap.HomeBodyId;

    /// <summary>Altitude above the surface, metres, for an orbital spawn.</summary>
    public double AltitudeMetres { get; set; } = 100_000;

    /// <summary>Plan 688: the game spawns asteroids around the home body (docs/41 §2.1). Off by default so a fixture's vessel list is its own; the Godot host turns it on for a real game and leaves it off for a harness run unless the scenario is about asteroids.</summary>
    public bool SpawnSpaceObjects { get; set; }

    /// <summary>Plans 1485 and 1494: the high physics rate, Hz (the settings file's <c>Physics.TickHighHz</c>, or <c>-physics-hz-high</c>, <c>-physics-hz</c>); sanitised by the session. Fixed for the life of the session.</summary>
    public double PhysicsTickHighHz { get; set; } = Periapsis.Sim.Time.PhysicsTick.DefaultHighHz;

    /// <summary>Plan 1494: the low physics rate, Hz (the settings file's <c>Physics.TickLowHz</c>, or <c>-physics-hz-low</c>, <c>-physics-hz</c>); the session keeps it at or below the high one. Equal to the high rate: a fixed rate.</summary>
    public double PhysicsTickLowHz { get; set; } = Periapsis.Sim.Time.PhysicsTick.DefaultLowHz;

    /// <summary>Plan 1551: the suicide-burn cue's stop height, m (the settings file's <c>Landing.StopMarginMetres</c>).</summary>
    public double LandingStopMarginMetres { get; set; } = Periapsis.Data.Settings.LandingAidSettings.DefaultStopMarginMetres;

    /// <summary>Plan 1551: the reaction time the suicide-burn cue allows for, s (the settings file's <c>Landing.ReactionSeconds</c>).</summary>
    public double LandingReactionSeconds { get; set; } = Periapsis.Data.Settings.LandingAidSettings.DefaultReactionSeconds;

    /// <summary>Spawn parked on the launch pad instead of in a circular orbit.</summary>
    public bool SpawnOnPad { get; set; }

    /// <summary>Harness-only: a non-resume launch starts at this UT instead of the daylight UT. Null in normal play.</summary>
    public double? StartUniversalTimeOverride { get; set; }

    /// <summary>Plan 280, harness-only: a non-resume launch starts when the sun next rises through this elevation (degrees; negative is night) at the pad. Ignored when <see cref="StartUniversalTimeOverride"/> is set.</summary>
    public double? StartSunElevationDegrees { get; set; }

    /// <summary>
    /// A catalogue the caller already loaded (the Unity host shares its cache so the 552 MB install is parsed once).
    /// Null loads a fresh one from <see cref="InstallRoot"/>.
    /// </summary>
    public BodyElevationCatalog? ElevationCatalog { get; set; }

    /// <summary>
    /// Plan 420: the install-wide data of the bootstrap, preloaded by the head (<see cref="BootstrapData.Preload"/>). Null reads it now, one piece after another (the behaviour before the plan, and what the unit tests get).
    /// </summary>
    public BootstrapData? Data { get; set; }

    /// <summary>Informational messages. Null discards them.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>Warnings. Null sends them to <see cref="Log"/>.</summary>
    public Action<string>? Warn { get; set; }
}

/// <summary>What <see cref="FlightSessionBootstrap.Create"/> built, and the catalogues the heads read afterwards.</summary>
public sealed class FlightSessionBootstrapResult
{
    internal FlightSessionBootstrapResult(
        DemoFreePlaySession session,
        Periapsis.Data.Scene.BodyCatalogue stockBodies,
        string stockBodiesConfigText,
        int bodyId,
        PartCatalogue? partCatalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        LocalizationDictionary? localization,
        PhysicsConfig? physicsConfig,
        DragCubeSet? dragCubes,
        BodyElevationCatalog? elevationCatalog,
        string? resolvedCraftPath,
        Vec3? runwaySpawnBodyFixed,
        Vec3? runwayNoseBodyFixed)
    {
        Session = session;
        StockBodies = stockBodies;
        StockBodiesConfigText = stockBodiesConfigText;
        BodyId = bodyId;
        PartCatalogue = partCatalogue;
        ResourceDensities = resourceDensities;
        Localization = localization;
        PhysicsConfig = physicsConfig;
        DragCubes = dragCubes;
        ElevationCatalog = elevationCatalog;
        ResolvedCraftPath = resolvedCraftPath;
        RunwaySpawnBodyFixed = runwaySpawnBodyFixed;
        RunwayNoseBodyFixed = runwayNoseBodyFixed;
    }

    /// <summary>The session, with biomes and resource abundance attached. Unlimited propellant and the like are the host's to set.</summary>
    public DemoFreePlaySession Session { get; }

    /// <summary>The stock body catalogue built from the install.</summary>
    public Periapsis.Data.Scene.BodyCatalogue StockBodies { get; }

    /// <summary>The generated stock body config text the session was built from.</summary>
    public string StockBodiesConfigText { get; }

    /// <summary>The body id after the 2 → 5 remap. Use this, not the request's value.</summary>
    public int BodyId { get; }

    /// <summary>The part catalogue from GameData (null when GameData is missing). Heads keep it for later vessel adds.</summary>
    public PartCatalogue? PartCatalogue { get; }

    /// <summary>Stock resource densities, kg per unit (null when GameData is missing).</summary>
    public IReadOnlyDictionary<string, double>? ResourceDensities { get; }

    /// <summary>Part localization, or null when the dictionary is missing.</summary>
    public LocalizationDictionary? Localization { get; }

    /// <summary>Physics.cfg, or null when it could not be read.</summary>
    public PhysicsConfig? PhysicsConfig { get; }

    /// <summary>Drag cubes from PartDatabase.cfg, or null when it could not be read.</summary>
    public DragCubeSet? DragCubes { get; }

    /// <summary>The elevation catalogue the session samples, or null when the install has no elevation data.</summary>
    public BodyElevationCatalog? ElevationCatalog { get; }

    /// <summary>The resolved craft path (absolute), or null when there was no usable craft.</summary>
    public string? ResolvedCraftPath { get; }

    /// <summary>The runway spawn position when the launch is from the runway, else null (a pad or orbital spawn).</summary>
    public Vec3? RunwaySpawnBodyFixed { get; }

    /// <summary>The runway nose position paired with <see cref="RunwaySpawnBodyFixed"/>, else null.</summary>
    public Vec3? RunwayNoseBodyFixed { get; }

    /// <summary>True when the spawn is the runway (not the pad fallback).</summary>
    public bool LaunchedFromRunway => RunwaySpawnBodyFixed is not null;
}

/// <summary>The stock body catalogue could not be built from the install. <see cref="Exception.Message"/> is the underlying message.</summary>
public sealed class StockBodiesLoadException : Exception
{
    public StockBodiesLoadException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
