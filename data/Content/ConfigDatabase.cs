// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Concurrent;
using Periapsis.Data.Config;
using Periapsis.Data.Patch.Dialect;

namespace Periapsis.Data.Content;

/// <summary>One <c>.cfg</c> file of the <see cref="ConfigDatabase"/>: where it is, what it parsed to, or why it did not.</summary>
public sealed class ConfigDbFile
{
    internal ConfigDbFile(string relativePath, string absolutePath)
    {
        RelativePath = relativePath;
        AbsolutePath = absolutePath;
        Directory = Path.GetDirectoryName(Path.GetFullPath(absolutePath));
        var segments = relativePath.Split('/');
        IsDeprecated = segments.Any(s => string.Equals(s, "zDeprecated", StringComparison.OrdinalIgnoreCase));
        IsExpansion = segments.Length > 1 && string.Equals(segments[0], "SquadExpansion", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Path under the database root (<c>GameData</c>) with '/' separators, as <see cref="ConfigNode.SourceFile"/> carries it.</summary>
    public string RelativePath { get; }

    /// <summary>Path on disk.</summary>
    public string AbsolutePath { get; }

    /// <summary>Absolute folder of the file (legacy <c>mesh =</c> keys are relative to it).</summary>
    public string? Directory { get; }

    /// <summary>The parsed tree; null when the file did not parse (see <see cref="Error"/>).</summary>
    public ConfigFile? File { get; internal set; }

    /// <summary>Why the file did not parse (the parser's errors, or the exception message), or null.</summary>
    public string? Error { get; internal set; }

    /// <summary>True when the file parsed without errors.</summary>
    public bool Parsed => File is not null && Error is null;

    /// <summary>Top-level blocks the file ended inside, left out of <see cref="File"/> (plan 1779); empty for a file closed in full.</summary>
    public IReadOnlyList<ConfigDroppedBlock> DroppedBlocks { get; internal set; } = Array.Empty<ConfigDroppedBlock>();

    /// <summary>Plan 2108: nameless blocks the reader skipped mid-file (the file loads without them).</summary>
    public IReadOnlyList<ConfigDroppedBlock> SkippedNamelessBlocks { get; internal set; } = Array.Empty<ConfigDroppedBlock>();

    /// <summary>True when a folder of the path is <c>zDeprecated</c> (superseded parts; read last).</summary>
    public bool IsDeprecated { get; }

    /// <summary>True when the file is under <c>SquadExpansion/</c> (the stock expansions).</summary>
    public bool IsExpansion { get; }
}

/// <summary>A top-level node with the file it came from.</summary>
public readonly record struct ConfigDbNode(ConfigNode Node, ConfigDbFile File);

/// <summary>
/// Plan 625 (phase 2 of plan 623): every <c>*.cfg</c> under <c>GameData</c>, parsed once, each node tagged with its source file (<see cref="ConfigNode.SourceFile"/>). The catalogues (parts,
/// resources, tech tree, experiments, contracts, agencies, strategies, crew traits, the localization dictionary) read the nodes of their type from here instead of fixed
/// <c>Squad/...</c> paths, so a folder another author adds is read the same way. Files are in path order ('/'-normalised, ordinal ignoring case), as the part catalogue ordered them before.
/// Patch statements (<c>@PART</c> and the like) are applied at build time (plan 660, <see cref="PatchApplier"/>); the statement nodes themselves stay in their files, counted in <see cref="PatchNodes"/>.
/// <para>
/// <see cref="CatalogueFiles"/> leaves out <c>SquadExpansion/</c>, because the catalogues that read one fixed file before this plan never read the expansions' own definition files
/// (extra experiments, traits, contracts, dictionary); opening them is a separate decision. Parts and resources always read every folder, as before.
/// </para>
/// </summary>
public sealed class ConfigDatabase
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (string Signature, ConfigDatabase Database)> Cache = new(StringComparer.OrdinalIgnoreCase);

    private ConfigDatabase(string root, List<ConfigDbFile> files, PatchReport patchReport, ConfigDbFile? physicsFile)
    {
        Root = root;
        Files = files;
        PatchReport = patchReport;
        PhysicsFile = physicsFile;
        PatchNodes = files.Where(f => f.Parsed).SelectMany(f => f.File!.Nodes.Select(n => new ConfigDbNode(n, f))).Where(n => IsPatchName(n.Node.Name)).ToList();
    }

    /// <summary>Plan 2359 (slice C): the name of the node the install's <c>Physics.cfg</c> is seeded as, so <c>@PHYSICSGLOBALS</c> patches reach it.</summary>
    public const string PhysicsGlobalsNode = "PHYSICSGLOBALS";

    /// <summary>
    /// Plan 2359 (slice C): the install's <c>Physics.cfg</c> as a database file, seeded before the patch pass (its file-scope keys and nodes are the children of a
    /// <c>PHYSICSGLOBALS</c> node). Null when no install <c>Physics.cfg</c> was given or it did not parse.
    /// </summary>
    public ConfigDbFile? PhysicsFile { get; }

    /// <summary>
    /// Plan 2359 (slice C): the <c>PHYSICSGLOBALS</c> node after the patches ran (a mod's <c>@PHYSICSGLOBALS</c> edits it in place); null when there is no seeded
    /// <c>Physics.cfg</c>. Read it, do not edit it.
    /// </summary>
    public ConfigNode? PhysicsGlobals => PhysicsFile?.File?.Nodes.FirstOrDefault(n => string.Equals(n.Name, PhysicsGlobalsNode, StringComparison.Ordinal));

    /// <summary>The folder the paths are relative to (<c>GameData</c>).</summary>
    public string Root { get; }

    /// <summary>Every <c>.cfg</c> file, parsed or not, in path order.</summary>
    public IReadOnlyList<ConfigDbFile> Files { get; }

    /// <summary>Top-level nodes that start with a patch operator (<c>@ + $ - ! %</c>): kept in their files after they ran (plan 625, plan 660).</summary>
    public IReadOnlyList<ConfigDbNode> PatchNodes { get; }

    /// <summary>What applying the patch statements did (plan 660): counts, skips with file and line, passes, time. <see cref="Periapsis.Data.Patch.Dialect.PatchReport.Empty"/> when patches were not applied.</summary>
    public PatchReport PatchReport { get; }

    /// <summary>The files that did not parse.</summary>
    public IEnumerable<ConfigDbFile> FailedFiles => Files.Where(f => !f.Parsed);

    /// <summary>The files that parsed, in path order.</summary>
    public IEnumerable<ConfigDbFile> ParsedFiles => Files.Where(f => f.Parsed);

    /// <summary>The parsed files the single-file catalogues read: every folder, the stock expansions included (plan 629, owner 2026-10-24).</summary>
    public IEnumerable<ConfigDbFile> CatalogueFiles => Files.Where(f => f.Parsed);

    /// <summary>The top-level nodes called <paramref name="name"/> in <see cref="CatalogueFiles"/>, in file then document order.</summary>
    public IEnumerable<ConfigDbNode> TopLevel(string name)
    {
        foreach (var file in CatalogueFiles)
            foreach (var node in file.File!.Nodes)
                if (string.Equals(node.Name.Trim(), name, StringComparison.Ordinal))
                    yield return new ConfigDbNode(node, file);
    }

    /// <summary>True when <paramref name="nodeName"/> starts with a patch operator.</summary>
    public static bool IsPatchName(string nodeName) => nodeName.Length > 0 && "@+$-!%".IndexOf(nodeName[0]) >= 0;

    /// <summary>The loose-file folders under <c>GameData</c> (the top-level folder names), in name order: the places a <c>Sounds/</c> or similar folder may sit.</summary>
    public static IReadOnlyList<string> TopFolders(string gameData)
    {
        if (!System.IO.Directory.Exists(gameData))
            return Array.Empty<string>();
        return System.IO.Directory.EnumerateDirectories(gameData).Select(d => new DirectoryInfo(d).Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Plan 669: a <c>.cfg</c> file below a folder called <c>PluginData</c> is not read (docs/40 §11.3): the original patcher's cache from a modded run holds neither the effect of a
    /// patch file there (<c>FuelTanksPlus/PatchManager/PluginData/RemoveShrouds.cfg</c>, 25 parts) nor the node of a data file there (<c>B9PartSwitch/PluginData/whitelist.cfg</c>).
    /// </summary>
    public static bool InPluginDataFolder(string relativePath)
    {
        var segments = relativePath.Split('/');
        for (var i = 0; i < segments.Length - 1; i++)
            if (string.Equals(segments[i], "PluginData", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// Plan 2332 (slice A): the order the original's loader reads config files in. A folder's own files come before the files of its subfolders:
    /// at the first segment where two paths differ, a file of this folder (the last segment) sorts before a folder (a segment with more after it);
    /// two folders or two files compare by name, ordinal and ignoring case. Comparing whole paths as text put <c>/</c> (0x2F) before the letters, so
    /// <c>RealSolarSystem/RSSKopernicus/Earth/Earth.cfg</c> ran before <c>RealSolarSystem/RSSKopernicusSettings.cfg</c>, and the settings file's
    /// <c>!Body,* {}</c> deleted the 35 real bodies (plan 2332 finding 1; the original's <c>ModuleManager.ConfigCache</c> lists the folder's files first).
    /// </summary>
    internal static int CompareRelativePaths(string a, string b)
    {
        var x = a.Split('/');
        var y = b.Split('/');
        for (var i = 0; i < x.Length && i < y.Length; i++)
        {
            var xFile = i == x.Length - 1;
            var yFile = i == y.Length - 1;
            if (xFile != yFile)
                return xFile ? -1 : 1;
            var c = string.Compare(x[i], y[i], StringComparison.OrdinalIgnoreCase);
            if (c != 0)
                return c;
        }
        return x.Length.CompareTo(y.Length);
    }

    /// <summary>Reads every <c>*.cfg</c> under <paramref name="root"/> (files parse in parallel; a failing file is recorded and does not stop the rest).</summary>
    /// <param name="root">The folder to read.</param>
    /// <param name="searchOption">Recursive by default.</param>
    /// <param name="applyPatches">False leaves the patch statements unapplied.</param>
    /// <param name="mods">Plan 1449: the mods to read (null: every folder). A file of a mod left out is not read, and its folder is not "present" for the patches' <c>:NEEDS</c> gates.</param>
    /// <param name="physicsPath">Plan 2359 (slice C): the install's <c>Physics.cfg</c>, seeded as a <c>PHYSICSGLOBALS</c> node before the patches run (null: not seeded).</param>
    public static ConfigDatabase Build(string root, SearchOption searchOption = SearchOption.AllDirectories, bool applyPatches = true, ModSet? mods = null, string? physicsPath = null)
    {
        Guard.ThrowIfNull(root);
        var files = new List<ConfigDbFile>();
        if (System.IO.Directory.Exists(root))
        {
            var full = Path.GetFullPath(root);
            foreach (var path in System.IO.Directory.EnumerateFiles(full, "*.cfg", searchOption))
            {
                var relative = Path.GetRelativePath(full, path).Replace('\\', '/');
                if (InPluginDataFolder(relative) || (mods is not null && !mods.IncludesPath(relative)))
                    continue;
                files.Add(new ConfigDbFile(relative, path));
            }
            files.Sort((a, b) => CompareRelativePaths(a.RelativePath, b.RelativePath));
        }
        // Plan 2359 (slice C): the install's Physics.cfg is seeded first, as a PHYSICSGLOBALS node, so a mod's @PHYSICSGLOBALS patch finds it.
        ConfigDbFile? physicsFile = null;
        if (physicsPath is not null && System.IO.File.Exists(physicsPath))
        {
            var parsed = ConfigParser.ParseFile(physicsPath);
            if (parsed.Success && parsed.File is not null)
            {
                var holder = new ConfigNode(PhysicsGlobalsNode, parsed.File.Elements);
                Tag(new[] { holder }, "Physics.cfg");
                physicsFile = new ConfigDbFile("Physics.cfg", physicsPath) { File = new ConfigFile(new ConfigElement[] { holder }) };
                files.Insert(0, physicsFile);
            }
        }
        if (System.IO.Directory.Exists(root))
        {
            System.Threading.Tasks.Parallel.ForEach(files.Where(f => !ReferenceEquals(f, physicsFile)), file =>
            {
                try
                {
                    var result = ConfigParser.ParseFile(file.AbsolutePath);
                    if (!result.Success || result.File is null)
                    {
                        file.Error = result.Diagnostics.Count > 0 ? string.Join(" | ", result.Diagnostics.Select(d => d.ToString())) : "parse failed";
                        return;
                    }
                    file.File = result.File;
                    file.DroppedBlocks = result.DroppedBlocks;
                    file.SkippedNamelessBlocks = result.SkippedNamelessBlocks;
                    Tag(result.File.Nodes, file.RelativePath);
                }
                catch (Exception ex)
                {
                    file.File = null;
                    file.Error = ex.Message;
                }
            });
        }
        // Plan 660: the patch statements run on the parsed trees before anything reads them (docs/40 §10).
        // Plan 1388: the module names the stock folders declare are taken before any patch runs, so a plugin module a mod patches onto a stock part is not counted as stock.
        var stockModules = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
            if (file.Parsed && IsStockPath(file.RelativePath))
                CollectModuleNames(file.File!.Nodes, stockModules);
        var report = applyPatches && files.Count > 0 ? PatchApplier.Apply(files, root, mods) : PatchReport.Empty;
        return new ConfigDatabase(root, files, report, physicsFile) { StockModuleNames = stockModules };
    }

    /// <summary>Plan 1388: the <c>MODULE</c> names the stock folders (<c>Squad/</c>, <c>SquadExpansion/</c>) declare on their parts in the unpatched files.</summary>
    public IReadOnlySet<string> StockModuleNames { get; private init; } = new HashSet<string>(StringComparer.Ordinal);

    private static bool IsStockPath(string relativePath) =>
        relativePath.StartsWith("Squad/", StringComparison.OrdinalIgnoreCase) || relativePath.StartsWith("SquadExpansion/", StringComparison.OrdinalIgnoreCase);

    private static void CollectModuleNames(IEnumerable<ConfigNode> nodes, HashSet<string> names)
    {
        foreach (var node in nodes)
        {
            if (string.Equals(node.Name, "PART", StringComparison.Ordinal))
                foreach (var name in Periapsis.Data.Parts.ModuleSupport.ModuleNamesOf(node))
                    names.Add(name);
            CollectModuleNames(node.Nodes, names);
        }
    }

    /// <summary>
    /// The database of <paramref name="installRoot"/>'s <c>GameData</c>, built once and shared; read again when a <c>.cfg</c> file was added, removed or changed since (name, length, time).
    /// What it holds is read-only: do not edit a node. Plan 1449: read with <see cref="ModSelection.Loaded"/> (or <paramref name="modsOverride"/>), one copy per mod set.
    /// </summary>
    public static ConfigDatabase ForInstall(string installRoot, ModSet? modsOverride = null)
    {
        Guard.ThrowIfNull(installRoot);
        var gameData = Path.Combine(installRoot, "GameData");
        // Plan 1449: the mod set the process loaded (or the one asked for) is part of what was built (null: every folder).
        var mods = modsOverride ?? ModSelection.Loaded;
        // Plan 2360: a database built with the mods' run-time list names (the native host's hook) differs from one built without them.
        // Plan 2359 (slice C): the install's Physics.cfg is seeded as PHYSICSGLOBALS; a change to it is a change to the database.
        var physicsPath = Path.Combine(installRoot, "Physics.cfg");
        var signature = Signature(gameData) + "|" + (mods is null ? "*" : mods.ToText()) + (Patch.Dialect.ModListAdditions.Source is null ? "" : "|hooks") + "|" + FileSignature(physicsPath);
        var key = gameData + "|" + signature;
        Lazy<ConfigDatabase> flight;
        lock (Gate)
        {
            if (Cache.TryGetValue(gameData, out var kept) && kept.Signature == signature)
                return kept.Database;
            // Single flight: a second caller asking while the first builds waits for that build instead of parsing every file again (cold, a second parse doubled the disk and CPU of the biggest start-up read).
            if (!InFlight.TryGetValue(key, out flight!))
                InFlight[key] = flight = new Lazy<ConfigDatabase>(() => BuildCounted(gameData, mods, physicsPath), System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
        }
        ConfigDatabase built;
        try
        {
            built = flight.Value;
        }
        catch
        {
            lock (Gate)
                InFlight.Remove(key); // a failed build is not kept
            throw;
        }
        lock (Gate)
        {
            InFlight.Remove(key);
            if (Cache.TryGetValue(gameData, out var other) && other.Signature == signature)
                return other.Database;
            Cache[gameData] = (signature, built);
        }
        return built;
    }

    private static readonly Dictionary<string, Lazy<ConfigDatabase>> InFlight = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, int> BuildCounts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How many databases <see cref="ForInstall"/> has built for this install's <c>GameData</c> in this process (a test counts builds by it).</summary>
    public static int BuildsMadeFor(string installRoot) => BuildCounts.TryGetValue(Path.Combine(installRoot, "GameData"), out var n) ? n : 0;

    private static ConfigDatabase BuildCounted(string gameData, ModSet? mods, string physicsPath)
    {
        BuildCounts.AddOrUpdate(gameData, 1, (_, n) => n + 1);
        return Build(gameData, mods: mods, physicsPath: physicsPath);
    }

    /// <summary>Plan 2359 (slice C): name, length and time of one file (empty when absent), for the cache signature.</summary>
    private static string FileSignature(string path) =>
        System.IO.File.Exists(path) ? new FileInfo(path).Length + ":" + new FileInfo(path).LastWriteTimeUtc.Ticks : "";

    /// <summary>Forgets the shared databases (a test, or an install that changed on disk).</summary>
    public static void Reset()
    {
        lock (Gate)
            Cache.Clear();
    }

    private static string Signature(string gameData)
    {
        if (!System.IO.Directory.Exists(gameData))
            return "";
        long hash = 17;
        var count = 0;
        foreach (var info in new DirectoryInfo(gameData).EnumerateFiles("*.cfg", SearchOption.AllDirectories))
        {
            unchecked
            {
                hash = hash * 31 + info.FullName.GetHashCode();
                hash = hash * 31 + info.Length;
                hash = hash * 31 + info.LastWriteTimeUtc.Ticks;
            }
            count++;
        }
        return count + ":" + hash;
    }

    private static void Tag(IEnumerable<ConfigNode> nodes, string source)
    {
        foreach (var node in nodes)
        {
            node.SourceFile = source;
            Tag(node.Nodes, source);
        }
    }
}
