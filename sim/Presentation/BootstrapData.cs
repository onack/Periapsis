// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Config;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// What a load read, with what it logged and what failed (plan 420). The reads of <see cref="BootstrapData"/> run on their own threads, so each keeps its messages instead of calling a
/// logger, and the load that uses the result replays them.
/// </summary>
/// <param name="Value">The result, or null when the read failed or the file is missing.</param>
/// <param name="Infos">Informational messages the read produced.</param>
/// <param name="Warnings">Warnings the read produced.</param>
/// <param name="Error">The exception that stopped the read, or null.</param>
public sealed record BootstrapRead<T>(T? Value, IReadOnlyList<string> Infos, IReadOnlyList<string> Warnings, Exception? Error) where T : class
{
    /// <summary>Throws the exception that stopped the read, as the read itself would have thrown it before plan 420 (the reads that were not guarded then still are not).</summary>
    public BootstrapRead<T> OrThrow()
    {
        if (Error is { } error)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return this;
    }

    /// <summary>Hands the messages to the load's logger.</summary>
    public void Replay(Action<string> info, Action<string> warn)
    {
        // Plan 2095: the informational lines go out in one call, a line each in the text (a mod set's part catalogue is about 860 of them, and a log call costs 0.6 ms in the head).
        if (Infos.Count == 1)
            info(Infos[0]);
        else if (Infos.Count > 1)
            info(string.Join("\n", Infos));
        foreach (var message in Warnings)
            warn(message);
    }
}

/// <summary>
/// The install-wide data a session bootstrap reads before it can build anything (plan 420): the stock body catalogue, the part catalogue, resource densities and unit costs, Physics.cfg, the drag
/// cubes, the localization dictionary and the science, crew, tech and abundance definitions. They do not depend on one another (the three definition reads wait only for the dictionary), so
/// every read starts at once on a thread of its own and the load waits for what it needs: the time is the longest read, not their sum. A <see cref="Preload"/> at the start menu makes the
/// reads happen while the player picks a game, and the result is kept for the rest of the process (what it holds is read-only, and the same for every session of one install), so a second load
/// reads nothing. <see cref="Fresh"/> reads again and keeps nothing (the unit tests, which build many sessions from different fixtures, use it by default).
/// </summary>
public sealed class BootstrapData
{
    private static readonly object Gate = new();
    private static BootstrapData? _shared;

    private readonly Task<ConfigDatabase?> _configs;
    private readonly Task<BootstrapRead<BodyData>> _bodies;
    private readonly Task<BootstrapRead<PartCatalogue>> _parts;
    private readonly Task<BootstrapRead<IReadOnlyDictionary<string, double>>> _densities;
    private readonly Task<BootstrapRead<IReadOnlyDictionary<string, double>>> _unitCosts;
    private readonly Task<BootstrapRead<PhysicsConfig>> _physics;
    private readonly Task<BootstrapRead<DragCubeSet>> _dragCubes;
    private readonly Task<BootstrapRead<LocalizationDictionary>> _localization;
    private readonly Task<BootstrapRead<Definitions>> _definitions;
    private readonly Task<BootstrapRead<ResourceAbundanceTable>> _abundance;
    private readonly Task<PartModelData?>? _partModels;
    private readonly Lazy<Task<IReadOnlyList<SurfaceObjectRecord>?>> _surfaceObjects;

    /// <summary>The stock body catalogue and the config text generated from it.</summary>
    public sealed record BodyData(Periapsis.Data.Scene.BodyCatalogue Bodies, string ConfigText, IReadOnlyList<string> OrbitLines);

    /// <summary>The science, crew trait and tech tree definitions (each null when its read failed; the failure is in the warnings).</summary>
    public sealed record Definitions(
        Periapsis.Data.Science.ExperimentCatalogue? Experiments,
        IReadOnlyDictionary<string, Periapsis.Data.Science.BodyScienceValues>? BodyScience,
        Periapsis.Data.Crew.TraitCatalogue? Traits,
        Periapsis.Data.Science.TechTreeCatalogue? TechTree);

    /// <summary>The install the data was read from.</summary>
    public string InstallRoot { get; }

    /// <summary>True when the reads run on threads of their own (a preload, or a parallel <see cref="Fresh"/>); false when they ran one after another in the constructor.</summary>
    public bool IsParallel { get; }

    private BootstrapData(string installRoot, bool parallel, string? partDatabasePath = null)
    {
        InstallRoot = installRoot;
        IsParallel = parallel;
        var root = installRoot;
        var gameData = Path.Combine(root, "GameData");
        var dataDirectory = Periapsis.Data.Content.InstallLayout.DataDirectory(root);
        // Plan 625: every .cfg of GameData is parsed once (on parallel workers) and the catalogues below read their nodes from that database; the shared copy
        // (ConfigDatabase.ForInstall) is what the catalogues' own FromInstall calls use later, so nothing parses GameData twice.
        _configs = Run("config database", () => Directory.Exists(gameData) ? ConfigDatabase.ForInstall(root) : null);
        _bodies = Run("body catalogue", () => ReadBodies(dataDirectory, _configs));
        _parts = Run("part catalogue", () => ReadParts(gameData, _configs));
        _densities = Run("resource densities", () => _configs.GetAwaiter().GetResult() is { } db
            ? Read<IReadOnlyDictionary<string, double>>((infos, _) =>
            {
                var densities = ResourceDefinitionConfig.DensitiesKgPerUnit(db);
                infos.Add($"[Periapsis] Resource densities: {densities.Count} resources from GameData");
                return densities;
            })
            : new BootstrapRead<IReadOnlyDictionary<string, double>>(null, Array.Empty<string>(), Array.Empty<string>(), null));
        _unitCosts = Run("resource costs", () => _configs.GetAwaiter().GetResult() is { } db
            ? Read<IReadOnlyDictionary<string, double>>((_, _) => ResourceDefinitionConfig.UnitCosts(db))
            : new BootstrapRead<IReadOnlyDictionary<string, double>>(null, Array.Empty<string>(), Array.Empty<string>(), null));
        _physics = Run("Physics.cfg", () => ReadPhysics(root, _configs));
        _dragCubes = Run("drag cubes", () => AddComputedCubes(ReadDragCubes(partDatabasePath ?? Path.Combine(root, "PartDatabase.cfg")), _parts, root));
        _localization = Run("localization", () => ReadLocalization(_configs));
        _definitions = Run("science, crew and tech definitions", () => ReadDefinitions(_configs, dataDirectory, _localization));
        _abundance = Run("resource abundance", () => _configs.GetAwaiter().GetResult() is { } db
            ? Read<ResourceAbundanceTable>((_, _) => ResourceAbundanceTable.FromDatabase(db))
            : new BootstrapRead<ResourceAbundanceTable>(null, Array.Empty<string>(), Array.Empty<string>(), null));
        // The ladder boxes, hatches and RCS directions of the part models: only when the reads run at once (a serial read leaves them to the session, as before the plan).
        if (parallel)
            _partModels = Run("part models", () => _parts.GetAwaiter().GetResult().Value is { } catalogue ? PartModelData.Build(catalogue.Parts, root, parallel: true, meshBoxSource: () => PartModelData.MeshBoxWanted(_dragCubes.GetAwaiter().GetResult().Value)) : null);
        // The surface objects are only wanted for the site flattens: read at once when parallel, on first use otherwise.
        _surfaceObjects = new Lazy<Task<IReadOnlyList<SurfaceObjectRecord>?>>(() => Run("surface objects", () => ReadSurfaceObjects(root)));
        if (parallel)
            _ = _surfaceObjects.Value;
    }

    /// <summary>
    /// Starts reading <paramref name="installRoot"/>'s data now and keeps the result for the process, or returns the data already being read for it (idempotent: call it as early as the
    /// install is known). A different install replaces the kept data.
    /// </summary>
    public static BootstrapData Preload(string installRoot)
    {
        lock (Gate)
        {
            if (_shared is { } current && string.Equals(current.InstallRoot, installRoot, StringComparison.OrdinalIgnoreCase))
                return current;
            return _shared = new BootstrapData(installRoot, parallel: true);
        }
    }

    /// <summary>Reads the data again for <paramref name="installRoot"/> and keeps nothing: the reads run at once, the result belongs to the one load.</summary>
    public static BootstrapData Fresh(string installRoot, bool parallel = true, string? partDatabasePath = null) => new(installRoot, parallel, partDatabasePath);

    /// <summary>Forgets the kept data (a test, or an install that changed on disk).</summary>
    public static void Reset()
    {
        lock (Gate)
            _shared = null;
    }

    /// <summary>True when data for <paramref name="installRoot"/> has been preloaded (the harness reads it).</summary>
    public static bool IsPreloaded(string installRoot)
    {
        lock (Gate)
            return _shared is { } current && string.Equals(current.InstallRoot, installRoot, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Plan 2256: true while a read of the preloaded data is still running (the start menu's loading spinner reads it). False when nothing is preloaded.</summary>
    public static bool PreloadRunning
    {
        get
        {
            lock (Gate)
                return _shared is { } current && current.HasReadsRunning;
        }
    }

    private bool HasReadsRunning =>
        !_configs.IsCompleted || !_bodies.IsCompleted || !_parts.IsCompleted || !_densities.IsCompleted || !_unitCosts.IsCompleted
        || !_physics.IsCompleted || !_dragCubes.IsCompleted || !_localization.IsCompleted || !_definitions.IsCompleted || !_abundance.IsCompleted
        || _partModels is { IsCompleted: false }
        || (_surfaceObjects.IsValueCreated && !_surfaceObjects.Value.IsCompleted);

    /// <summary>The parsed <c>GameData</c> (plan 625), or null when the install has no <c>GameData</c> folder.</summary>
    public ConfigDatabase? Configs => _configs.GetAwaiter().GetResult();

    public BootstrapRead<BodyData> Bodies => _bodies.GetAwaiter().GetResult();

    public BootstrapRead<PartCatalogue> Parts => _parts.GetAwaiter().GetResult();

    public BootstrapRead<IReadOnlyDictionary<string, double>> Densities => _densities.GetAwaiter().GetResult();

    public BootstrapRead<IReadOnlyDictionary<string, double>> UnitCosts => _unitCosts.GetAwaiter().GetResult();

    public BootstrapRead<PhysicsConfig> Physics => _physics.GetAwaiter().GetResult();

    public BootstrapRead<DragCubeSet> DragCubes => _dragCubes.GetAwaiter().GetResult();

    public BootstrapRead<LocalizationDictionary> Localization => _localization.GetAwaiter().GetResult();

    public BootstrapRead<Definitions> DefinitionsRead => _definitions.GetAwaiter().GetResult();

    /// <summary>The part models' ladders, hatches and RCS directions read ahead (parallel data only), or null when the session is to read them.</summary>
    public PartModelData? PartModels => _partModels?.GetAwaiter().GetResult();

    public BootstrapRead<ResourceAbundanceTable> Abundance => _abundance.GetAwaiter().GetResult();

    public IReadOnlyList<SurfaceObjectRecord>? SurfaceObjects => _surfaceObjects.Value.GetAwaiter().GetResult();

    private static IReadOnlyList<SurfaceObjectRecord>? ReadSurfaceObjects(string root)
    {
        try
        {
            return SurfaceObjectCatalogue.ReadInstall(root);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Where a parallel read reports how long it took when it finishes (the head sets it; null discards).</summary>
    public static Action<string>? Log { get; set; }

    private Task<T> Run<T>(string name, Func<T> work)
    {
        if (!IsParallel)
            return Task.FromResult(work());
        var started = DateTime.UtcNow;
        return Task.Factory.StartNew(() =>
        {
            var result = work();
            Log?.Invoke($"[Periapsis] bootstrap data: {name} read in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms (on its own thread)");
            return result;
        }, TaskCreationOptions.LongRunning);
    }

    private static BootstrapRead<T> Read<T>(Func<List<string>, List<string>, T?> work) where T : class
    {
        var infos = new List<string>();
        var warnings = new List<string>();
        try
        {
            return new BootstrapRead<T>(work(infos, warnings), infos, warnings, null);
        }
        catch (Exception ex)
        {
            return new BootstrapRead<T>(null, infos, warnings, ex);
        }
    }

    private static BootstrapRead<BodyData> ReadBodies(string dataDirectory, Task<ConfigDatabase?> configs) => Read<BodyData>((infos, warnings) =>
    {
        var stockBodies = Periapsis.Data.Scene.BodyCatalogue.BuildFromInstall(dataDirectory);
        // Pass the data directory: without it Generate emits only atmTop (the space/camera line) and no pressure/molar-mass/temperature keys, so BodyCatalogueConfig builds ZERO
        // AtmosphereSources and every physics step runs with atmosphere: null (no drag, no lift, no aerodynamic torque anywhere in the game).
        var text = StockBodyConfigGenerator.Generate(stockBodies, dataDirectory);
        infos.Add($"[Periapsis] Stock body catalogue: {stockBodies.Count} bodies loaded from install");
        var withOrbits = 0;
        foreach (var body in stockBodies.AllBodies)
        {
            if (body.Orbit != null)
            {
                withOrbits++;
                infos.Add($"[Periapsis] {body.Name}: sma={body.Orbit.SemiMajorAxisMetres:E4}m");
            }
            else
            {
                infos.Add($"[Periapsis] {body.Name}: NO ORBIT DATA");
            }
        }
        infos.Add($"[Periapsis] Bodies with orbital data: {withOrbits}/{stockBodies.Count}");
        // Plan 1641: a planet pack (an installed body system source) adds and changes bodies from the patched config database.
        if (BodySystemSources.Installed.Count > 0)
            text = BodySystemSources.Apply(text, configs.GetAwaiter().GetResult(), infos, warnings);
        return new BodyData(stockBodies, text, infos);
    });

    /// <summary>
    /// Plan 1714 (ported from 1711): one warning per <c>.cfg</c> file that did not parse, with its file and the parser's message. Such a file is left out of every catalogue
    /// (a broken file is reported, not tolerated). Capped like the patch skips.
    /// </summary>
    /// <summary>
    /// Plan 1779: one warning per top-level block a parsed file left out because the file ended inside it, with the file, the block's header and its line.
    /// The file itself still loads, with every node before the block (never a brace inserted, never the block's contents read into the tree).
    /// </summary>
    public static IReadOnlyList<string> DroppedBlockWarnings(ConfigDatabase database)
    {
        var dropped = database.Files.SelectMany(f => f.DroppedBlocks.Select(b => (File: f, Block: b))).ToList();
        var lines = new List<string>();
        foreach (var (file, block) in dropped.Take(20))
            lines.Add($"[Periapsis] Config block not loaded (not closed before end of file): {file.RelativePath} line {block.Line}: '{Truncate(block.Header, 120)}'; the nodes before it are kept");
        if (dropped.Count > 20)
            lines.Add($"[Periapsis] Config block not loaded: {dropped.Count - 20} more");
        var skipped = database.Files.SelectMany(f => f.SkippedNamelessBlocks.Select(b => (File: f, Block: b))).ToList();
        foreach (var (file, block) in skipped.Take(20))
            lines.Add($"[Periapsis] Config block with no name skipped: {file.RelativePath} line {block.Line}; the rest of the file is kept");
        if (skipped.Count > 20)
            lines.Add($"[Periapsis] Config block with no name skipped: {skipped.Count - 20} more");
        return lines;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public static IReadOnlyList<string> UnparsedFileWarnings(ConfigDatabase database)
    {
        var failed = database.FailedFiles.ToList();
        var lines = new List<string>();
        foreach (var file in failed.Take(20))
            lines.Add($"[Periapsis] Config file not loaded (parse error): {file.RelativePath}: {file.Error}");
        if (failed.Count > 20)
            lines.Add($"[Periapsis] Config file not loaded: {failed.Count - 20} more");
        return lines;
    }

    private static BootstrapRead<PartCatalogue> ReadParts(string gameData, Task<ConfigDatabase?> configs)
    {
        if (configs.GetAwaiter().GetResult() is not { } database)
            return new BootstrapRead<PartCatalogue>(null, Array.Empty<string>(), new[] { $"[Periapsis] GameData not found at {gameData}" }, null);
        return Read<PartCatalogue>((infos, warnings) =>
        {
            var (catalogue, errors) = PartCatalogue.FromDatabase(database);
            infos.Add($"[Periapsis] Part catalogue: {catalogue.Parts.Count} parts from GameData");
            if (errors.Count > 0)
                warnings.Add($"[Periapsis] Part catalogue errors: {errors.Count} files failed to parse");
            infos.Add($"[Periapsis] Config database: {database.Files.Count} cfg files, {database.FailedFiles.Count()} failed to parse, {database.PatchNodes.Count} patch statements");
            warnings.AddRange(UnparsedFileWarnings(database));
            warnings.AddRange(DroppedBlockWarnings(database));
            // Plan 660: the patch dialect is applied to that database at load; what it skipped is listed with file and line (never stops boot).
            infos.Add("[Periapsis] Patches: " + database.PatchReport.Summary());
            foreach (var skip in database.PatchReport.Skips.Take(20))
                warnings.Add("[Periapsis] Patch skipped: " + skip);
            if (database.PatchReport.Skips.Count > 20)
                warnings.Add($"[Periapsis] Patch skipped: {database.PatchReport.Skips.Count - 20} more");
            // Plan 624: what each GameData folder holds (parts, patch files, plugin DLLs; read as text, nothing loaded).
            // Plan 1449: the mods this process read (the rest of the folders below are left out of every catalogue and patch).
            infos.Add("[Periapsis] Mods loaded: " + (Periapsis.Data.Content.ModSelection.Loaded?.ToString() ?? "every installed mod"));
            foreach (var folder in Periapsis.Data.Content.ModFolderReport.Scan(gameData))
                infos.Add(Periapsis.Data.Content.ModFolderReport.Describe(folder));
            // Plan 663: the part modules this build does not implement stay inert; each is listed once with the parts that declare it.
            foreach (var line in catalogue.Modules.BootLines())
                infos.Add(line);
            return catalogue;
        });
    }

    private static BootstrapRead<PhysicsConfig> ReadPhysics(string root, Task<ConfigDatabase?> configs)
    {
        // Physics.cfg lives in the install root (not GameData). A failure to find it is worth a warning, not silence.
        var path = Path.Combine(root, "Physics.cfg");
        var infos = new List<string>();
        var warnings = new List<string>();
        try
        {
            var config = PhysicsConfig.ParseFile(path);
            infos.Add($"[Periapsis] Physics.cfg loaded from {path}");
            // Plan 2359 (slice C): the database seeds Physics.cfg as PHYSICSGLOBALS before the patches run, so a mod's @PHYSICSGLOBALS
            // (RealismOverhaul, RSS) changes the constants here. With no patch on it the patched node holds the stock values (nothing logged).
            if (configs.GetAwaiter().GetResult() is { PhysicsGlobals: { } patched })
            {
                try
                {
                    var stock = ConfigParser.ParseFile(path).File;
                    var changed = stock is null ? 0 : CountChangedPhysicsKeys(stock.Elements, patched);
                    config = PhysicsConfig.FromNode(patched);
                    if (changed > 0)
                        infos.Add($"[Periapsis] Physics.cfg patched by mods: {changed} keys changed");
                }
                catch (Exception ex)
                {
                    warnings.Add($"[Periapsis] Physics.cfg patched node not used ({ex.GetType().Name}: {ex.Message}) — the stock values stay.");
                }
            }
            return new BootstrapRead<PhysicsConfig>(config, infos, warnings, null);
        }
        catch (Exception ex)
        {
            warnings.Add($"[Periapsis] Physics.cfg not loaded from {path} ({ex.GetType().Name}: {ex.Message}) — attitude dynamics will be disabled and rotation falls back to the kinematic path.");
            return new BootstrapRead<PhysicsConfig>(null, infos, warnings, null);
        }
    }

    /// <summary>Plan 2359 (slice C): how many keys of <c>Physics.cfg</c> the patched node holds with another value (or not at all) than the stock file.</summary>
    internal static int CountChangedPhysicsKeys(IEnumerable<ConfigElement> stock, ConfigNode patched)
    {
        var before = new Dictionary<string, string>(StringComparer.Ordinal);
        var after = new Dictionary<string, string>(StringComparer.Ordinal);
        FlattenPhysicsKeys(stock, "", before);
        FlattenPhysicsKeys(patched.Children, "", after);
        return before.Keys.Union(after.Keys, StringComparer.Ordinal).Count(k =>
            !before.TryGetValue(k, out var a) || !after.TryGetValue(k, out var b) || !string.Equals(a, b, StringComparison.Ordinal));
    }

    /// <summary>Plan 2359 (slice C): every key of a tree by its path (<c>NODE[i]/key</c>; the i-th node of one name in its parent).</summary>
    private static void FlattenPhysicsKeys(IEnumerable<ConfigElement> elements, string prefix, Dictionary<string, string> into)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var element in elements)
        {
            if (element is ConfigPair pair)
                into[prefix + pair.Key] = pair.Value;
            else if (element is ConfigNode node)
            {
                seen.TryGetValue(node.Name, out var index);
                seen[node.Name] = index + 1;
                FlattenPhysicsKeys(node.Children, $"{prefix}{node.Name}[{index}]/", into);
            }
        }
    }

    private static BootstrapRead<DragCubeSet> ReadDragCubes(string path)
    {
        // Drag cubes live in PartDatabase.cfg in the install root, not in the part .cfg files (only 33 of 358 stock parts carry an inline DRAG_CUBE node).
        // The path is the install root's file unless a caller names another (a test fixture, plan 2058).
        var infos = new List<string>();
        var warnings = new List<string>();
        try
        {
            var cubes = DragCubeSet.ParseFile(path);
            infos.Add($"[Periapsis] Drag cubes: {cubes.Parts.Count} parts from {path}");
            return new BootstrapRead<DragCubeSet>(cubes, infos, warnings, null);
        }
        catch (Exception ex)
        {
            warnings.Add($"[Periapsis] PartDatabase.cfg not loaded from {path} ({ex.GetType().Name}: {ex.Message}) — most parts will have no drag data.");
            return new BootstrapRead<DragCubeSet>(null, infos, warnings, null);
        }
    }

    /// <summary>
    /// Plan 629 [H]: the install's table has no cube for a part of a third-party folder (the original game writes the file and has not seen it), so each such part gets one computed from its model
    /// (<see cref="ComputedDragCube"/>). Stock parts and the table itself are untouched; with no table nothing is added.
    /// </summary>
    private static BootstrapRead<DragCubeSet> AddComputedCubes(BootstrapRead<DragCubeSet> read, Task<BootstrapRead<PartCatalogue>> partsTask, string root)
    {
        if (read.Value is not { } stored || partsTask.GetAwaiter().GetResult().Value is not { } catalogue || !catalogue.Parts.Any(ComputedDragCube.IsModPart))
            return read;
        var added = new List<string>();
        var infos = new List<string>(read.Infos);
        try
        {
            var all = ComputedDragCube.AddForModParts(stored, catalogue.Parts, root, added);
            infos.Add($"[Periapsis] Drag cubes computed for {added.Count} parts of third-party folders (no entry in PartDatabase.cfg)");
            return new BootstrapRead<DragCubeSet>(all, infos, read.Warnings, read.Error);
        }
        catch (Exception ex)
        {
            var warnings = new List<string>(read.Warnings) { $"[Periapsis] Computed drag cubes failed ({ex.GetType().Name}: {ex.Message}); those parts keep the mesh box and no drag" };
            return new BootstrapRead<DragCubeSet>(stored, infos, warnings, read.Error);
        }
    }

    private static BootstrapRead<LocalizationDictionary> ReadLocalization(Task<ConfigDatabase?> configs)
    {
        var path = "GameData";
        var warnings = new List<string>();
        try
        {
            if (configs.GetAwaiter().GetResult() is { } database
                && database.CatalogueFiles.Any(f => f.File!.Nodes.Any(n => string.Equals(n.Name, "Localization", StringComparison.OrdinalIgnoreCase))))
            {
                var dictionary = LocalizationDictionary.FromDatabase(database);
                LocalizationDictionary.SelectActiveLanguage(database); // plan 1461
                LocalizationDictionary.Ambient = dictionary; // plan 485: labels read straight from part configs resolve through it
                return new BootstrapRead<LocalizationDictionary>(dictionary, Array.Empty<string>(), warnings, null);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"[Periapsis] Part localization not loaded from {path}: {ex.Message}");
        }
        return new BootstrapRead<LocalizationDictionary>(null, Array.Empty<string>(), warnings, null);
    }

    private static BootstrapRead<Definitions> ReadDefinitions(Task<ConfigDatabase?> configs, string dataDirectory, Task<BootstrapRead<LocalizationDictionary>> localizationTask)
    {
        var localization = localizationTask.GetAwaiter().GetResult().Value;
        var warnings = new List<string>();
        if (configs.GetAwaiter().GetResult() is not { } database)
        {
            warnings.Add("[Periapsis] Science, crew and tech definitions not loaded: no GameData");
            return new BootstrapRead<Definitions>(new Definitions(null, null, null, null), Array.Empty<string>(), warnings, null);
        }
        // Plan 404: the science definitions and each body's multipliers and thresholds. Plan 408: the crew traits. Plan 407: the tech tree. Each fails on its own.
        Periapsis.Data.Science.ExperimentCatalogue? experiments = null;
        IReadOnlyDictionary<string, Periapsis.Data.Science.BodyScienceValues>? bodyScience = null;
        try
        {
            experiments = Periapsis.Data.Science.ExperimentCatalogue.FromDatabase(database, localization);
            bodyScience = Periapsis.Data.Science.BodyScienceReader.ReadFromDataDirectory(dataDirectory);
            // Plan 1643: a planet pack's bodies take the science blocks of their configs.
            if (BodySystemSources.Installed.Count > 0)
                bodyScience = BodySystemSources.ApplyScience(bodyScience, database, warnings);
        }
        catch (Exception ex)
        {
            experiments = null;
            bodyScience = null;
            warnings.Add("[Periapsis] Science definitions not loaded: " + ex.Message);
        }
        Periapsis.Data.Crew.TraitCatalogue? traits = null;
        try
        {
            traits = Periapsis.Data.Crew.TraitCatalogue.FromDatabase(database, localization);
        }
        catch (Exception ex)
        {
            warnings.Add("[Periapsis] Crew traits not loaded: " + ex.Message);
        }
        Periapsis.Data.Science.TechTreeCatalogue? tree = null;
        try
        {
            tree = Periapsis.Data.Science.TechTreeCatalogue.FromDatabase(database, localization);
        }
        catch (Exception ex)
        {
            warnings.Add("[Periapsis] Tech tree not loaded: " + ex.Message);
        }
        return new BootstrapRead<Definitions>(new Definitions(experiments, bodyScience, traits, tree), Array.Empty<string>(), warnings, null);
    }
}

/// <summary>
/// The height and biome maps of the next load, read ahead on a thread of their own (plan 420): the catalogue is mutable (the session registers the site flattens on its sampler), so unlike
/// <see cref="BootstrapData"/> it is taken once, by the load that uses it, and a head that wants the next load fast starts another.
/// </summary>
public static class ElevationPrefetch
{
    private static readonly object Gate = new();
    private static string? _root;
    private static System.Threading.Tasks.Task<BodyElevationCatalog?>? _task;

    /// <summary>Starts reading <paramref name="installRoot"/>'s maps unless a read for it is waiting to be taken. <paramref name="log"/> and <paramref name="warn"/> are called from the reading thread.</summary>
    public static void Start(string installRoot, Action<string>? log, Action<string>? warn)
    {
        lock (Gate)
        {
            if (_task is not null && string.Equals(_root, installRoot, StringComparison.OrdinalIgnoreCase))
                return;
            _root = installRoot;
            _task = System.Threading.Tasks.Task.Factory.StartNew(() => LoadWithSampler(installRoot, log, warn), System.Threading.Tasks.TaskCreationOptions.LongRunning);
        }
    }

    /// <summary>
    /// Plan 2095: reads the catalogue and builds its sampler on the same thread. The sampler is built on first use (the height bindings, the small moons' flats and topography rasters: 0.8 s of the stock home
    /// load, on the load's own thread after everything else was waiting for it), so the read-ahead builds it too and the load finds it ready. The sampler is the one the catalogue gives every reader; building it
    /// early changes nothing it holds. A failure here is left for the load's own first use to raise, as before.
    /// </summary>
    public static BodyElevationCatalog? LoadWithSampler(string installRoot, Action<string>? log, Action<string>? warn)
    {
        var catalogue = BodyElevationCatalog.Load(installRoot, log, warn);
        if (catalogue is null)
            return null;
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _ = catalogue.Sampler;
            log?.Invoke($"[Periapsis] Elevation sampler built in {clock.ElapsedMilliseconds} ms (read ahead)");
        }
        catch (Exception)
        {
            // The load's first use of the sampler builds it again and raises the error there.
        }
        return catalogue;
    }

    /// <summary>Plan 2256: true while a read started here is still running (a finished read that nobody has taken yet is not busy).</summary>
    public static bool Running
    {
        get
        {
            lock (Gate)
                return _task is { IsCompleted: false };
        }
    }

    /// <summary>The read started for <paramref name="installRoot"/>, taken (the next call gets none), or null when none is waiting.</summary>
    public static System.Threading.Tasks.Task<BodyElevationCatalog?>? Take(string installRoot)
    {
        lock (Gate)
        {
            if (_task is null || !string.Equals(_root, installRoot, StringComparison.OrdinalIgnoreCase))
                return null;
            var task = _task;
            _task = null;
            _root = null;
            return task;
        }
    }
}
