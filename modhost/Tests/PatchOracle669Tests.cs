// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Localization;
using Periapsis.Data.Patch.Dialect;
using Xunit;
using Xunit.Abstractions;
using DConfigNode = Periapsis.Data.Config.ConfigNode;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>A test that needs the modded copy named by <c>PERIAPSIS_MOD_CORPUS</c> (any copy: the test reads its ModuleManager cache); skipped without it.</summary>
public sealed class OracleFactAttribute : FactAttribute
{
    public OracleFactAttribute()
    {
        if (OracleCorpus() is null)
            Skip = "no mod corpus; set PERIAPSIS_MOD_CORPUS to a copy of a modded install with GameData";
    }

    internal static string? OracleCorpus()
    {
        var root = Environment.GetEnvironmentVariable("PERIAPSIS_MOD_CORPUS");
        return !string.IsNullOrEmpty(root) && Directory.Exists(Path.Combine(root, "GameData")) ? root : null;
    }
}

/// <summary>
/// Plan 669 (docs/40 §11): the patched config database compared with the original patcher's cache from a modded run
/// (<c>GameData/ModuleManager.ConfigCache</c> of <c>PERIAPSIS_MOD_CORPUS</c>, the read-only oracle). The cache tests are skipped without a modded copy and return early when the copy holds no cache the game wrote.
/// Plan 2200: the database is built with the mods' own <c>ModuleManagerAddToModList</c> names (<see cref="NativeModListNames"/>), as the head builds it, so the
/// <c>KSPRECALL-*</c> gates of KSP-Recall's patches open as the game opens them. That needs the native host, so these tests live in this project.
/// </summary>
public sealed class PatchOracle669Tests
{
    private readonly ITestOutputHelper _output;

    public PatchOracle669Tests(ITestOutputHelper output) => _output = output;

    private sealed class Oracle
    {
        public ConfigFile Cache = null!;
        public ConfigDatabase Db = null!;
        public Dictionary<string, string> Dictionary = new(StringComparer.Ordinal);
        public Dictionary<string, List<DConfigNode>> ByFile = new(StringComparer.Ordinal);
    }

    private static Oracle? Load()
    {
        var root = OracleFactAttribute.OracleCorpus()!;
        var cache = Path.Combine(root, "GameData", "ModuleManager.ConfigCache");
        if (!File.Exists(cache))
            return null;
        var parsed = ConfigParser.ParseFile(cache);
        Assert.True(parsed.Success && parsed.File is not null);
        // Plan 1652: a cache that patched no node was not written by the game's own load (the oracle) but by the patch loader hosted in a test whose
        // root was the corpus (plan 1648's test did so on 2026-11-14: one entry, the root Physics.cfg, written as "Physics.cfg"). It is no oracle; the
        // corpus needs the game run once to write a real one again.
        if (parsed.File!.Elements.FirstOrDefault() is ConfigPair { Key: "patchedNodeCount", Value: "0" })
            return null;
        // Plan 1529: the cache is a snapshot; mods installed in the corpus after it was written (their folders appear in no parentUrl) are left out of our
        // database, or every file of theirs reads as a count mismatch (2026-11-04: 21 mod folders were added to a cache written on 2026-10-26).
        var byFile = new Dictionary<string, List<DConfigNode>>(StringComparer.Ordinal);
        foreach (var url in parsed.File!.Nodes.Where(n => n.Name == "UrlConfig"))
        {
            var u = url.GetValues("parentUrl")[0];
            if (!byFile.TryGetValue(u, out var list))
                byFile[u] = list = new List<DConfigNode>();
            list.AddRange(url.Nodes);
        }
        var cached = byFile.Keys.Where(u => u.Contains('/') && !u.StartsWith('/')).Select(u => u.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var gameData = Path.Combine(root, "GameData");
        // Plan 2200: the head's build, with the mods' own mod-list names; the process-wide source is put back after the build.
        var savedSource = ModListAdditions.Source;
        ModListAdditions.Source = NativeModListNames.Names;
        ConfigDatabase db;
        try
        {
            db = ConfigDatabase.Build(gameData, mods: new ModSet(cached));
        }
        finally
        {
            ModListAdditions.Source = savedSource;
        }
        var o = new Oracle { Cache = parsed.File!, Db = db, ByFile = byFile };
        // The English dictionary of every Localization node (later files replace earlier keys), raw text as written in the files.
        foreach (var f in o.Db.CatalogueFiles)
            foreach (var l in f.File!.Nodes.Where(x => x.Name == "Localization"))
                foreach (var lang in l.Nodes.Where(x => x.Name == "en-us"))
                    foreach (var p in lang.Pairs)
                        o.Dictionary[p.Key] = p.Value;
        return o;
    }

    /// <summary>What was changed in our tree to read like the cache (§11.2), counted.</summary>
    private sealed class Normaliser
    {
        public bool Order, Localise, Escape, QuoteOnly;
        public Dictionary<string, string> Dictionary = new(StringComparer.Ordinal);
        public int LocalisedValues, UnescapedByDictionary, EscapedTabs;

        public DConfigNode Apply(DConfigNode n)
        {
            var r = new DConfigNode(n.Name) { SourceFile = n.SourceFile };
            if (!Order)
            {
                foreach (var c in n.Children)
                    r.Add(c is DConfigNode cn ? Apply(cn) : Value((ConfigPair)c, n.Name));
                return r;
            }
            foreach (var c in n.Children.OfType<ConfigPair>())
                r.Add(Value(c, n.Name));
            foreach (var c in n.Children.OfType<DConfigNode>())
                r.Add(Apply(c));
            return r;
        }

        private ConfigPair Value(ConfigPair p, string nodeName)
        {
            var v = p.Value;
            if (Localise && v.StartsWith('#') && nodeName != "en-us" && Dictionary.TryGetValue(v.Trim(), out var text))
            {
                v = text;
                LocalisedValues++;
            }
            if (QuoteOnly)
            {
                v = v.Replace("\\\"", "\"").Trim();
            }
            else if (Escape)
            {
                var un = LocalizationDictionary.Unescape(v);
                if (un.Contains('\t'))
                    EscapedTabs++;
                var written = un.Replace("\n", "\\n").Replace("\t", "\\t").Trim();
                if (written != v.Trim() && !un.Contains('\t'))
                    UnescapedByDictionary++;
                v = written;
            }
            return new ConfigPair(p.Key, v);
        }
    }

    private static bool Same(DConfigNode a, DConfigNode b) =>
        ConfigTreeEquality.EqualsWithNumericTolerance(new ConfigFile(new[] { a }), new ConfigFile(new[] { b }), 1e-6, 1e-6);

    private static string Folder(string? sourceFile) => sourceFile is null ? "" : sourceFile.Split('/')[0];

    /// <summary>
    /// docs/40 §11.1: the structure of the cache file, asserted over the whole file: <c>patchedNodeCount</c>, then <c>UrlConfig { parentUrl, one node }</c> entries, every node
    /// holding all its values before all its sub-nodes, no patch statement left in it.
    /// </summary>
    [OracleFact]
    [Trait("Tier", "Install")]
    public void Cache_format_is_as_documented()
    {
        var o = Load();
        if (o is null)
        {
            _output.WriteLine("no oracle cache (ModuleManager.ConfigCache) in the corpus");
            return;
        }
        var top = o.Cache.Elements;
        var first = Assert.IsType<ConfigPair>(top[0]);
        Assert.Equal("patchedNodeCount", first.Key);
        var urls = top.Skip(1).ToList();
        Assert.All(urls, e => Assert.Equal("UrlConfig", Assert.IsType<DConfigNode>(e).Name));
        var configs = urls.Cast<DConfigNode>().ToList();
        var shapeOk = configs.Count(c => c.Children.Count == 2 && c.Children[0] is ConfigPair { Key: "parentUrl" } && c.Children[1] is DConfigNode);
        var otherShape = configs.Where(c => !(c.Children.Count == 2 && c.Children[0] is ConfigPair { Key: "parentUrl" } && c.Children[1] is DConfigNode)).ToList();
        int nodes = 0, pairAfterNode = 0, patchNames = 0;
        void Walk(DConfigNode n)
        {
            nodes++;
            var seenNode = false;
            foreach (var c in n.Children)
            {
                if (c is DConfigNode cn)
                {
                    seenNode = true;
                    if (ConfigDatabase.IsPatchName(cn.Name) || cn.Name.Contains(":NEEDS"))
                        patchNames++;
                    Walk(cn);
                }
                else if (seenNode)
                {
                    pairAfterNode++;
                }
            }
        }
        foreach (var c in configs)
            Walk(c);
        var firstUrl = configs[0].GetValues("parentUrl")[0];
        var outside = configs.Select(c => c.GetValues("parentUrl")[0]).Where(u => u.StartsWith('/')).Distinct().ToList();
        var urlList = configs.Select(c => c.GetValues("parentUrl")[0]).Aggregate(new List<string>(), (l, u) => { if (l.Count == 0 || l[^1] != u) l.Add(u); return l; });
        var outOfOrder = 0;
        for (var i = 1; i < urlList.Count; i++)
            if (string.Compare(urlList[i - 1], urlList[i], StringComparison.OrdinalIgnoreCase) > 0)
                outOfOrder++;
        _output.WriteLine($"patchedNodeCount {first.Value}; UrlConfig {configs.Count} ({shapeOk} of the form parentUrl + one node, {otherShape.Count} other); {urlList.Count} runs of parentUrl, {outOfOrder} adjacent pairs out of path order (ordinal, ignoring case)");
        _output.WriteLine($"nodes below the entries {nodes}; values after a node {pairAfterNode}; patch-operator or :NEEDS node names {patchNames}; first parentUrl {firstUrl}; urls outside GameData {string.Join(",", outside)}");
        Assert.Equal(0, pairAfterNode);
        // Plan 2200: the 2 are nested patch statements of ReStockPlus parts (an empty !EFFECTS and a %DRAG_CUBE inside a PART body), which the game's
        // ModuleManager writes out as they are. They are not top-level patch statements, so the format holds; pinned to the copy of 2026-12-07.
        Assert.Equal(2, patchNames);
        Assert.Empty(otherShape);
        Assert.Equal("/Physics.cfg", firstUrl);
        Assert.Equal(new[] { "/Physics.cfg" }, outside);
    }

    /// <summary>
    /// docs/40 §11.2-§11.4: every patched <c>PART</c> of the database that the cache holds equals its cache entry, once the format's own differences are read away; the rest are the
    /// parts of <c>zDeprecated</c> folders, which the cache does not hold. The counts are asserted with their denominators.
    /// </summary>
    [OracleFact]
    [Trait("Tier", "Install")]
    public void Patched_parts_equal_the_cache_after_the_format_normalisations()
    {
        var o = Load();
        if (o is null)
        {
            _output.WriteLine("no oracle cache (ModuleManager.ConfigCache) in the corpus");
            return;
        }
        var cacheParts = new Dictionary<string, DConfigNode>(StringComparer.Ordinal);
        foreach (var url in o.Cache.Nodes.Where(n => n.Name == "UrlConfig"))
            foreach (var part in url.Nodes.Where(n => n.Name == "PART"))
                Assert.True(cacheParts.TryAdd(url.GetValues("parentUrl")[0] + "|" + part.GetValues("name")[0], part), "a (file, name) pair twice in the cache");

        var ours = o.Db.TopLevel("PART").ToList();
        var levels = new[]
        {
            new Normaliser { Dictionary = o.Dictionary },
            new Normaliser { Dictionary = o.Dictionary, Localise = true },
            new Normaliser { Dictionary = o.Dictionary, Localise = true, Order = true },
            new Normaliser { Dictionary = o.Dictionary, Localise = true, Order = true, Escape = true },
        };
        var equalAt = new int[levels.Length];
        int inCache = 0, absentDeprecated = 0, absentOther = 0, stockEqual = 0, stockTotal = 0, modEqual = 0, modTotal = 0;
        var unequal = new List<string>();
        foreach (var p in ours)
        {
            var key = p.File.RelativePath + "|" + p.Node.GetValues("name")[0];
            if (!cacheParts.TryGetValue(key, out var theirs))
            {
                if (p.File.IsDeprecated)
                    absentDeprecated++;
                else
                    absentOther++;
                continue;
            }
            inCache++;
            var stock = Folder(p.File.RelativePath) is "Squad" or "SquadExpansion";
            if (stock) stockTotal++; else modTotal++;
            for (var i = 0; i < levels.Length; i++)
                if (Same(levels[i].Apply(p.Node), theirs))
                {
                    equalAt[i]++;
                    if (i == levels.Length - 1)
                    {
                        if (stock) stockEqual++; else modEqual++;
                    }
                }
            if (!Same(levels[^1].Apply(p.Node), theirs))
                unequal.Add(key);
        }
        var deprecatedParts = ours.Count(p => p.File.IsDeprecated);
        var deprecatedInCache = o.ByFile.Keys.Count(u => u.Split('/').Any(s => s.Equals("zDeprecated", StringComparison.OrdinalIgnoreCase)));
        _output.WriteLine($"cache PART entries {cacheParts.Count}; database parts {ours.Count}: {inCache} in the cache, {absentDeprecated} absent from zDeprecated folders ({deprecatedParts} parts live there), {absentOther} absent elsewhere; cache urls under zDeprecated {deprecatedInCache}");
        _output.WriteLine($"of the {inCache}: equal as written {equalAt[0]}; with dictionary keys resolved {equalAt[1]}; and values before nodes {equalAt[2]}; and escapes read and written back and values trimmed {equalAt[3]}");
        _output.WriteLine($"dictionary keys substituted {levels[3].LocalisedValues} values; escapes changing a value other than a tab {levels[3].UnescapedByDictionary}; values with a tab {levels[3].EscapedTabs}");
        _output.WriteLine($"stock (Squad, SquadExpansion) equal {stockEqual} of {stockTotal}; mod parts equal {modEqual} of {modTotal}; unequal {unequal.Count}");
        foreach (var u in unequal.Take(20))
            _output.WriteLine("  unequal " + u);
        Assert.Equal(630, cacheParts.Count);
        Assert.Equal(706, ours.Count);
        Assert.Equal(630, inCache);
        Assert.Equal(76, absentDeprecated);
        Assert.Equal(76, deprecatedParts);
        Assert.Equal(0, absentOther);
        Assert.Equal(0, deprecatedInCache);
        Assert.Empty(unequal);
        Assert.Equal(inCache, stockEqual + modEqual);
        Assert.Equal(inCache, equalAt[3]);
        Assert.True(equalAt[0] < equalAt[1] && equalAt[1] < equalAt[2] && equalAt[2] < equalAt[3], "each normalisation is needed");
    }

    /// <summary>
    /// docs/40 §11.5: beyond parts, every file's top-level nodes (patch statements left out) equal the cache's nodes of the same <c>parentUrl</c> in order, except the files under
    /// <c>zDeprecated</c> (the cache holds none of them) and the install root's <c>Physics.cfg</c> (in the cache, outside <c>GameData</c>).
    /// </summary>
    [OracleFact]
    [Trait("Tier", "Install")]
    public void Every_other_node_of_every_file_equals_the_cache_too()
    {
        var o = Load();
        if (o is null)
        {
            _output.WriteLine("no oracle cache (ModuleManager.ConfigCache) in the corpus");
            return;
        }
        var norm = new Normaliser { Dictionary = o.Dictionary, Order = true, Localise = true, Escape = true };
        var noLoc = new Normaliser { Dictionary = o.Dictionary, Order = true, QuoteOnly = true };
        int filesEqual = 0, filesDeprecated = 0, filesOther = 0, nodesEqual = 0, nodesUnequal = 0;
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in o.Db.Files.Where(f => f.Parsed))
        {
            known.Add(f.RelativePath);
            var mine = f.File!.Nodes.Where(n => !ConfigDatabase.IsPatchName(n.Name)).ToList();
            o.ByFile.TryGetValue(f.RelativePath, out var theirs);
            theirs ??= new List<DConfigNode>();
            if (mine.Count != theirs.Count)
            {
                if (f.IsDeprecated && theirs.Count == 0)
                    filesDeprecated++;
                else
                {
                    filesOther++;
                    _output.WriteLine($"  count differs {f.RelativePath}: ours {mine.Count}, cache {theirs.Count}");
                }
                continue;
            }
            filesEqual++;
            for (var i = 0; i < mine.Count; i++)
            {
                // A Localization node holds the dictionary itself: its values are text, not keys to resolve.
                var n = mine[i].Name == "Localization" ? noLoc : norm;
                if (Same(n.Apply(mine[i]), theirs[i]))
                    nodesEqual++;
                else
                {
                    nodesUnequal++;
                {
                    _output.WriteLine($"  unequal {f.RelativePath} #{i} {mine[i].Name}");
                    var a = n.Apply(mine[i]);
                    var b = theirs[i];
                    _output.WriteLine($"    children {a.Children.Count} vs {b.Children.Count}");
                    for (var j = 0; j < Math.Min(a.Children.Count, b.Children.Count); j++)
                    {
                        if (a.Children[j] is DConfigNode an && b.Children[j] is DConfigNode bn)
                        {
                            _output.WriteLine($"    sub {an.Name} {an.Children.Count} vs {bn.Name} {bn.Children.Count}");
                            for (var k = 0; k < Math.Min(an.Children.Count, bn.Children.Count); k++)
                                if (an.Children[k].ToString() != bn.Children[k].ToString())
                                {
                                    _output.WriteLine($"    first diff {k}: [{an.Children[k]}] vs [{bn.Children[k]}]");
                                    break;
                                }
                        }
                    }
                }
                }
            }
        }
        var cacheOnly = o.ByFile.Keys.Where(u => !known.Contains(u)).ToList();
        _output.WriteLine($"files: {filesEqual} with the same node count and every node compared ({nodesEqual} nodes equal, {nodesUnequal} unequal), {filesDeprecated} under zDeprecated absent from the cache, {filesOther} other count mismatches; cache urls with no file here: {string.Join(",", cacheOnly)}");
        Assert.Equal(0, nodesUnequal);
        Assert.Equal(0, filesOther);
        Assert.Equal(76, filesDeprecated);
        Assert.Equal(new[] { "/Physics.cfg" }, cacheOnly);
    }

}
