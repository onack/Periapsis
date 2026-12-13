// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit.Sdk;

[assembly: Periapsis.ModHost.Native.Tests.CorpusGuard]

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1659: the mod corpus (<c>PERIAPSIS_MOD_CORPUS</c>) is read-only, and tests that started providers on it wrote into it (the contract pack's
/// <c>log/</c> files, the toolbar wrapper's and the map scanner's <c>PluginData</c> settings, before plan 1652 the patcher's cache). The places a mod
/// writes are snapshot (size and write time) when the test assembly loads, and after every test; a test after which one differs from the load-time
/// snapshot fails, naming the files. Watched: every file directly in <c>GameData</c> and in each mod folder, every file under a folder named
/// <c>PluginData</c>, <c>log</c>, <c>logs</c> or <c>Settings</c> at any depth, and the names of each mod folder's direct subfolders (a new
/// <c>PluginData</c> folder shows). Tests run in parallel collections, so the failing test may be a neighbour of the writer; the message names the files.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method)]
public sealed class CorpusGuardAttribute : BeforeAfterTestAttribute
{
    public override void After(MethodInfo methodUnderTest)
    {
        var changes = CorpusGuard.Changes();
        if (changes.Count > 0)
            throw new InvalidOperationException("the mod corpus was changed during this run (plan 1659): " + string.Join("; ", changes.Take(20)));
    }
}

/// <summary>Plan 1659: the load-time snapshot of the corpus's writable places, and the comparison.</summary>
internal static class CorpusGuard
{
    private static readonly string[] WritableNames = { "PluginData", "log", "logs", "Settings" };
    private static Dictionary<string, (long Size, DateTime Written)>? _before;
    private static List<string> _roots = new();
    private static readonly object Gate = new();

    /// <summary>
    /// The corpus roots the guard watches: the modtest copy (<c>PERIAPSIS_MOD_CORPUS</c>) and the realism copy (<c>PERIAPSIS_RSS_CORPUS</c>, plan 2332), each when set.
    /// </summary>
    internal static List<string> Roots()
    {
        var roots = new List<string>();
        if (DMagicFromDllTests.ModRoot() is { } mod)
            roots.Add(mod);
        if (RssCorpus.Root() is { } rss)
            roots.Add(rss);
        return roots;
    }

    [ModuleInitializer]
    internal static void Snapshot()
    {
        _roots = Roots();
        if (_roots.Count == 0)
            return;
        _before = new Dictionary<string, (long Size, DateTime Written)>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in _roots)
            foreach (var (k, v) in TakeTree(root))
                _before[k] = v;
        // Plan 1912: a test run's mod writes go to the run's own overlay (a folder of this run's temp root), never the corpus.
        Periapsis.ModHost.Native.Game.ModWriteOverlay.RootOverride ??= Path.Combine(CorpusCopy.RunRoot, "overlay");
    }

    /// <summary>What differs from the load-time snapshot (empty without a corpus).</summary>
    public static List<string> Changes()
    {
        if (_before is null || _roots.Count == 0)
            return new List<string>();
        lock (Gate)
        {
            var now = new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in _roots)
                foreach (var (k, v) in TakeTree(root))
                    now[k] = v;
            var changes = new List<string>();
            foreach (var (k, v) in now)
                if (!_before.TryGetValue(k, out var was))
                    changes.Add("new " + k);
                else if (was != v)
                    changes.Add("changed " + k);
            foreach (var k in _before.Keys)
                if (!now.ContainsKey(k))
                    changes.Add("removed " + k);
            return changes;
        }
    }

    /// <summary>
    /// Plan 1998: every file under the install root (GameData, Logs, saves, Settings, the root's own files), not only the places the mods' writes
    /// were known to land. A write anywhere in the corpus fails the test that made it; the watched places of <see cref="Take"/> are a subset.
    /// </summary>
    internal static Dictionary<string, (long, DateTime)> TakeTree(string install)
    {
        var map = new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(install))
            return map;
        AddFiles(map, install, SearchOption.AllDirectories);
        return map;
    }

    internal static Dictionary<string, (long, DateTime)> Take(string gameData)
    {
        var map = new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(gameData))
            return map;
        AddFiles(map, gameData, SearchOption.TopDirectoryOnly);
        foreach (var mod in Directory.GetDirectories(gameData))
        {
            AddFiles(map, mod, SearchOption.TopDirectoryOnly);
            foreach (var sub in Directory.GetDirectories(mod))
                map["dir " + sub] = (0, default);
            foreach (var name in WritableNames)
                foreach (var dir in Directory.EnumerateDirectories(mod, name, new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive }))
                    AddFiles(map, dir, SearchOption.AllDirectories);
        }
        return map;
    }

    private static void AddFiles(Dictionary<string, (long, DateTime)> map, string dir, SearchOption option)
    {
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", option))
                map[f.FullName] = (f.Length, f.LastWriteTimeUtc);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Plan 1659: the explicit check, so a run's result names it even when every test's own guard passed.</summary>
[Collection("NativeWorld")] // plan 1992: the corpus is read while the native-world tests (the only writers) run; the collection keeps them apart
[Trait("Tier", "Install")]
public class CorpusUnchangedTests
{
    [ModCorpusFact]
    public void The_mod_corpus_is_not_changed_by_the_test_run() => Assert.Empty(CorpusGuard.Changes());

    [ModCorpusFact]
    public void The_guard_sees_a_file_written_into_a_watched_folder()
    {
        // Negative control on a scratch tree shaped like a corpus, never the corpus itself.
        var gameData = Path.Combine(CorpusCopy.RunRoot, "guard-" + Guid.NewGuid().ToString("N")[..8], "GameData");
        Directory.CreateDirectory(Path.Combine(gameData, "SomeMod", "Plugins", "PluginData"));
        var before = CorpusGuard.Take(gameData);
        File.WriteAllText(Path.Combine(gameData, "SomeMod", "Plugins", "PluginData", "settings.cfg"), "x");
        Directory.CreateDirectory(Path.Combine(gameData, "SomeMod", "log"));
        var after = CorpusGuard.Take(gameData);
        Assert.Equal(before.Count + 2, after.Count);
    }
}
