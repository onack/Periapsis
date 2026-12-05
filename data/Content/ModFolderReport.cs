// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Content;

/// <summary>What one top-level folder of <c>GameData</c> holds (plan 624): its part nodes, patch-file count and plugin DLL count.</summary>
public sealed record ModFolderInfo(string Folder, bool IsStock, int CfgFileCount, int PartCount, int PatchFileCount, int DllCount);

/// <summary>
/// The per-folder report of <c>GameData</c> printed at boot (plan 624, phase 1 of plan 623). It only reads text: nothing is
/// parsed into the catalogue, and a DLL is counted by file name and never opened.
/// </summary>
public static class ModFolderReport
{
    /// <summary>The two folders that make up the stock game; everything else under <c>GameData</c> is a mod.</summary>
    public static readonly IReadOnlyList<string> StockFolders = new[] { "Squad", "SquadExpansion" };

    /// <summary>The report of the most recent <see cref="Scan"/> made at boot (the harness writes it to its JSON); empty before one.</summary>
    public static IReadOnlyList<ModFolderInfo> Last { get; private set; } = Array.Empty<ModFolderInfo>();

    /// <summary>True when <paramref name="folderName"/> is one of the stock folders.</summary>
    public static bool IsStockFolder(string folderName) =>
        StockFolders.Any(s => string.Equals(s, folderName, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when <paramref name="gameData"/> holds any top-level folder besides the stock ones.</summary>
    public static bool HasModFolders(string gameData)
    {
        if (!Directory.Exists(gameData))
            return false;
        return Directory.EnumerateDirectories(gameData).Any(d => !IsStockFolder(new DirectoryInfo(d).Name))
            || Directory.EnumerateFiles(gameData, "*.dll").Any();
    }

    /// <summary>Scans every top-level folder of <paramref name="gameData"/> (sorted by name) and remembers the result as <see cref="Last"/>.</summary>
    public static IReadOnlyList<ModFolderInfo> Scan(string gameData)
    {
        var list = new List<ModFolderInfo>();
        if (Directory.Exists(gameData))
        {
            foreach (var dir in Directory.EnumerateDirectories(gameData).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                list.Add(ScanFolder(dir));
            // A plugin dropped straight into GameData (a patcher DLL) is its own entry, counted by file name and never opened.
            foreach (var file in Directory.EnumerateFiles(gameData, "*.dll").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                list.Add(new ModFolderInfo(Path.GetFileName(file), false, 0, 0, 0, 1));
        }
        Last = list;
        return list;
    }

    /// <summary>Plan 1449: the mod folders of <paramref name="gameData"/> only (the stock folders hold thousands of files and are not read), in name order; does not change <see cref="Last"/>.</summary>
    public static IReadOnlyList<ModFolderInfo> ScanMods(string gameData)
    {
        if (!Directory.Exists(gameData))
            return Array.Empty<ModFolderInfo>();
        return Directory.EnumerateDirectories(gameData)
            .Where(d => !IsStockFolder(new DirectoryInfo(d).Name))
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .AsParallel().AsOrdered()
            .Select(ScanFolder)
            .ToList();
    }

    /// <summary>Plan 1449: the entries of a scan a player can switch off: the mod folders (not the stock ones, not a plugin file that sits directly in <c>GameData</c>).</summary>
    public static IReadOnlyList<ModFolderInfo> ModsOf(IEnumerable<ModFolderInfo> scan) =>
        scan.Where(i => !i.IsStock && !i.Folder.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>One report line per folder, for the boot log.</summary>
    public static string Describe(ModFolderInfo info) =>
        $"[Periapsis] GameData folder {info.Folder} ({(info.IsStock ? "stock" : "mod")}): {info.PartCount} parts, {info.PatchFileCount} patch files, {info.DllCount} dlls ({info.CfgFileCount} cfg files)";

    private static ModFolderInfo ScanFolder(string dir)
    {
        var name = new DirectoryInfo(dir).Name;
        int cfgs = 0, parts = 0, patchFiles = 0, dlls = 0;
        var cfgFiles = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    dlls++;
                else if (file.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                    cfgFiles.Add(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An unreadable folder reports what was counted so far.
        }
        // The cfgs are read on every core: a never-scanned file costs milliseconds of anti-virus latency, which overlaps across threads (14 s one by one, 1.2 s on 16 threads for a full mod set).
        cfgs = cfgFiles.Count;
        Parallel.ForEach(cfgFiles, file =>
        {
            var (p, patch) = ScanCfg(file);
            if (p != 0)
                Interlocked.Add(ref parts, p);
            if (patch)
                Interlocked.Increment(ref patchFiles);
        });
        return new ModFolderInfo(name, IsStockFolder(name), cfgs, parts, patchFiles, dlls);
    }

    /// <summary>Counts the top-level <c>PART</c> nodes of a cfg and says whether it has a top-level node that starts with a patch operator.</summary>
    internal static (int Parts, bool HasPatch) ScanCfg(string path)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, false);
        }
        return ScanLines(lines);
    }

    /// <summary>The counting rule on the lines of one cfg (see <see cref="ScanCfg"/>).</summary>
    public static (int Parts, bool HasPatch) ScanLines(IEnumerable<string> lines)
    {
        int depth = 0, parts = 0;
        var patch = false;
        string? pending = null;
        foreach (var raw in lines)
        {
            var line = raw;
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
                line = line.Substring(0, comment);
            line = line.Trim();
            if (line.Length == 0)
                continue;
            if (line[0] == '{')
            {
                if (depth == 0 && pending != null)
                    CountHeader(pending, ref parts, ref patch);
                pending = null;
                depth += line.Count(c => c == '{') - line.Count(c => c == '}');
                continue;
            }
            if (line[0] == '}')
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }
            if (depth == 0)
            {
                if (line.EndsWith("{", StringComparison.Ordinal))
                {
                    CountHeader(line.Substring(0, line.Length - 1).Trim(), ref parts, ref patch);
                    pending = null;
                    depth = 1;
                }
                else
                {
                    pending = line;
                }
            }
            else if (line.EndsWith("{", StringComparison.Ordinal))
            {
                depth++;
            }
            else if (line.Contains('}') && !line.Contains('='))
            {
                depth = Math.Max(0, depth - line.Count(c => c == '}'));
            }
        }
        return (parts, patch);
    }

    private static void CountHeader(string header, ref int parts, ref bool patch)
    {
        if (header.Length == 0)
            return;
        if ("@+$-!%".IndexOf(header[0]) >= 0)
        {
            patch = true;
            return;
        }
        var end = 0;
        while (end < header.Length && !char.IsWhiteSpace(header[end]) && header[end] != '[' && header[end] != ':')
            end++;
        if (string.Equals(header.Substring(0, end), "PART", StringComparison.Ordinal))
            parts++;
    }
}
