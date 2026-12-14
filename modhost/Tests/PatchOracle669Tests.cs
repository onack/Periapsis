// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Localization;
using Periapsis.Data.Mods;
using Periapsis.Data.Patch.Dialect;
using Periapsis.Testing;
using Xunit;
using Xunit.Abstractions;
using DConfigNode = Periapsis.Data.Config.ConfigNode;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 669 (docs/40 §11): the patched config database compared with the original patcher's cache from a modded run
/// (<c>GameData/ModuleManager.ConfigCache</c> of <c>PERIAPSIS_MOD_CORPUS</c>, the read-only oracle). The cache tests are skipped without a modded copy and return early when the copy holds no cache the game wrote.
/// Plan 2200: the database is built with the mods' own <c>ModuleManagerAddToModList</c> names (<see cref="NativeModListNames"/>), as the head builds it, so the
/// <c>KSPRECALL-*</c> gates of KSP-Recall's patches open as the game opens them. That needs the native host, so these tests live in this project.
/// </summary>
public sealed class PatchOracle669Tests
{
    /// <summary>The file these tests read from the modded copy (plan 2335): the copy is pinned to the modtest set, whose numbers they assert.</summary>
    internal static readonly string[] Needs = { "ModuleManager.ConfigCache" };

    private readonly ITestOutputHelper _output;

    public PatchOracle669Tests(ITestOutputHelper output) => _output = output;

    internal sealed class Oracle
    {
        public ConfigFile Cache = null!;
        public ConfigDatabase Db = null!;
        public Dictionary<string, string> Dictionary = new(StringComparer.Ordinal);
        public Dictionary<string, List<DConfigNode>> ByFile = new(StringComparer.Ordinal);
    }

    private static Oracle? Load() => Load(ModTier.RootRequiredIn("modtest", Needs));

    /// <summary>Plan 2332 slice I: the oracle of any corpus root (the realism corpus's too, <see cref="RssPatchOracleTests"/>).</summary>
    internal static Oracle? Load(string root)
    {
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
        // Plan 2201: a folder whose files hold only patches has no parentUrl (the cache lists the files that produced parts), so the snapshot rule above
        // dropped it although the game loads it. MechJebForAll (FlightEngineerModule, MechJebLocalSettings), 001_ToolbarControl, StockAlarmClockDisabler and
        // XenonHallThrusters are such folders; all four were installed before the cache was written. A folder is left out only when a .cfg in it is newer than the cache.
        var gameDataRoot = Path.Combine(root, "GameData");
        var cacheWritten = File.GetLastWriteTimeUtc(cache);
        foreach (var dir in Directory.GetDirectories(gameDataRoot))
        {
            var name = Path.GetFileName(dir);
            if (cached.Contains(name, StringComparer.OrdinalIgnoreCase))
                continue;
            var cfgs = Directory.EnumerateFiles(dir, "*.cfg", SearchOption.AllDirectories).ToList();
            if (cfgs.Count > 0 && cfgs.All(f => File.GetLastWriteTimeUtc(f) <= cacheWritten))
                cached.Add(name);
        }
        var gameData = Path.Combine(root, "GameData");
        // Plan 2200: the head's build, with the mods' own mod-list names; a scope, never the process-wide source
        // (plan 2347: a save-set-restore of the static here and in RssBodySystemTests interleaved in parallel and left it set for later classes).
        ConfigDatabase db;
        using (ModListAdditions.Scope(NativeModListNames.Names))
            db = ConfigDatabase.Build(gameData, mods: new ModSet(cached));
        var o = new Oracle { Cache = parsed.File!, Db = db, ByFile = byFile };
        // The English dictionary of every Localization node (later files replace earlier keys), raw text as written in the files.
        foreach (var f in o.Db.CatalogueFiles)
            foreach (var l in f.File!.Nodes.Where(x => x.Name == "Localization"))
                foreach (var lang in l.Nodes.Where(x => x.Name == "en-us"))
                    foreach (var p in lang.Pairs)
                        o.Dictionary[p.Key] = p.Value;
        return o;
    }

    /// <summary>
    /// Plan 2201: why a patched part differs from its cache entry at the strictest level. A child present on one side only is a difference of
    /// the multisets of top-level children; a child the plan 1729 guard keeps (<see cref="ModelPatchGuard"/>) is an intended divergence. Each
    /// unequal part gets one cause (the first that holds, in <see cref="Causes"/> order) and every child it differs by is counted by name.
    /// </summary>
    private sealed class Breakdown
    {
        /// <summary>The causes in priority order: a part is counted under the first one that holds.</summary>
        public static readonly string[] Causes =
        {
            "a child of the same name differs (value or content)",
            "ours has a child the cache lacks",
            "cache has a child ours lacks",
            "same children, different order",
            "same children in order, a child differs inside",
        };

        public const string Intended = "intended: plan 1729 guard only";
        public const string Unlabelled = "unlabelled (no known cause)";

        /// <summary>
        /// Plan 2201: the open causes of the unequal parts that are not intended, each named by one child that marks it (the first in this order that the part differs by).
        /// Each is a difference the cache has and our patch run does not, or the reverse, and its cause is not traced: the label says what the difference is.
        /// </summary>
        public static readonly (string Child, string Label)[] OpenCauses =
        {
            ("NODE:NodesCtr", "the cache renames the NODE NodesCtr to Nodes_R2_12x_12 by a '@PART' block in NearFutureLaunchVehicles/Localization/ja.cfg, a block the file ends inside: plan 1779 drops it (1 part)"),
            ("key tags", "a '#autoLOC' word in the tags of rocketNoseCone_size4 that the cache keeps as written (1 part; cause not traced)"),
        };

        /// <summary>Plan 2201: the unequal parts that are not intended, by open cause (<see cref="OpenCauses"/>).</summary>
        public readonly Dictionary<string, int> Labelled = new(StringComparer.Ordinal);

        public int Parts;
        public readonly Dictionary<string, int> ByCause = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> OnlyOurs = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> OnlyCache = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Both = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> PartsByStock = new(StringComparer.Ordinal);

        /// <summary>The whole child as text (values and sub-nodes), so two children compare by content.</summary>
        public static string Text(ConfigElement c) => c switch
        {
            ConfigPair p => p.Key + "=" + p.Value,
            DConfigNode n => n.Name + "{" + string.Join(";", n.Children.Select(Text)) + "}",
            _ => "?",
        };

        /// <summary>The name a child is counted by: a pair by its key, a node by its name and its <c>name</c> value.</summary>
        public static string Name(ConfigElement c) => c switch
        {
            ConfigPair p => "key " + p.Key,
            DConfigNode n => n.Name + (n.GetValues("name").FirstOrDefault() is { } nm ? ":" + nm : ""),
            _ => "?",
        };

        private static bool Guarded(ConfigElement c) => c switch
        {
            DConfigNode { Name: "MODULE" } n =>ModelPatchGuard.KeptModules.Contains(n.GetValues("name").FirstOrDefault() ?? ""),
            ConfigPair p => ModelPatchGuard.KeptPartKeys.Contains(p.Key, StringComparer.Ordinal),
            _ => false,
        };

        private static List<string> Minus(List<string> a, List<string> b)
        {
            var left = b.GroupBy(x => x, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var result = new List<string>();
            foreach (var s in a)
            {
                if (left.TryGetValue(s, out var k) && k > 0)
                    left[s] = k - 1;
                else
                    result.Add(s);
            }
            return result;
        }

        public readonly Dictionary<string, string> Examples = new(StringComparer.Ordinal);

        private void Example(string name, string side, string key, string text)
        {
            var k = name + " " + side;
            if (!Examples.ContainsKey(k))
                Examples[k] = key + "\n        " + side + ": " + (text.Length > 1500 ? text[..1500] + "..." : text);
        }

        public void Add(DConfigNode ours, DConfigNode theirs, bool stock, string key)
        {
            Parts++;
            var group = stock ? "stock" : "mod";
            PartsByStock[group] = PartsByStock.GetValueOrDefault(group) + 1;
            var oTexts = ours.Children.Select(Text).ToList();
            var cTexts = theirs.Children.Select(Text).ToList();
            var oOnly = Minus(oTexts, cTexts);
            var cOnly = Minus(cTexts, oTexts);
            var oEl = new Dictionary<string, ConfigElement>(StringComparer.Ordinal);
            foreach (var c in ours.Children)
                oEl.TryAdd(Text(c), c);
            var cEl = new Dictionary<string, ConfigElement>(StringComparer.Ordinal);
            foreach (var c in theirs.Children)
                cEl.TryAdd(Text(c), c);

            var oUnguarded = oOnly.Select(t => oEl[t]).Where(e => !Guarded(e)).ToList();
            // Plan 2208: the cache's RealChuteFAR is the rename the plan 1729 guard declines (ModuleParachute stays in ours), so it is a guarded difference too.
            var keepsParachute = ours.Children.OfType<DConfigNode>().Any(m => m.Name == "MODULE" && m.GetValues("name").FirstOrDefault() == "ModuleParachute");
            var cUnguarded = cOnly.Select(t => cEl[t])
                .Where(e => !Guarded(e) && !(keepsParachute && e is DConfigNode { Name: "MODULE" } r && r.GetValues("name").FirstOrDefault() == "RealChuteFAR"))
                .ToList();
            var oNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in oOnly.Select(t => oEl[t]))
            {
                Example(Name(e), "ours ", key, Text(e));
                if (oNames.Add(Name(e)))
                    OnlyOurs[Name(e)] = OnlyOurs.GetValueOrDefault(Name(e)) + 1;
            }
            var cNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in cOnly.Select(t => cEl[t]))
            {
                Example(Name(e), "cache", key, Text(e));
                if (cNames.Add(Name(e)))
                    OnlyCache[Name(e)] = OnlyCache.GetValueOrDefault(Name(e)) + 1;
            }

            // A child the other side has under the same name is a value or content difference, not a presence difference.
            if (oOnly.Count == 0 && cOnly.Count == 0 && !oTexts.SequenceEqual(cTexts))
                Example("ORDER", "ours ", key, string.Join(" | ", oTexts.Select(t => t.Length > 40 ? t[..40] : t)));
            if (oOnly.Count == 0 && cOnly.Count == 0 && !oTexts.SequenceEqual(cTexts))
                Example("ORDER", "cache", key, string.Join(" | ", cTexts.Select(t => t.Length > 40 ? t[..40] : t)));
            var oUnguardedNames = oUnguarded.Select(Name).ToHashSet(StringComparer.Ordinal);
            var cUnguardedNames = cUnguarded.Select(Name).ToHashSet(StringComparer.Ordinal);
            string cause;
            if (oOnly.Count == 0 && cOnly.Count == 0)
                cause = oTexts.SequenceEqual(cTexts) ? Causes[4] : Causes[3];
            else if (oUnguarded.Count == 0 && cUnguarded.Count == 0)
                cause = Intended;
            else if (oUnguardedNames.Overlaps(cUnguardedNames))
                cause = Causes[0];
            else if (oUnguarded.Count > 0)
                cause = Causes[1];
            else
                cause = Causes[2];
            ByCause[cause] = ByCause.GetValueOrDefault(cause) + 1;
            if (cause != Intended)
            {
                var differing = oOnly.Select(t => Name(oEl[t])).Concat(cOnly.Select(t => Name(cEl[t]))).ToHashSet(StringComparer.Ordinal);
                var label = OpenCauses.FirstOrDefault(c => differing.Contains(c.Child)).Label ?? Unlabelled;
                Labelled[label] = Labelled.GetValueOrDefault(label) + 1;
            }
            if (cause == Causes[0])
                foreach (var n in oUnguardedNames.Intersect(cUnguardedNames))
                    Both[n] = Both.GetValueOrDefault(n) + 1;
        }

        public void Write(ITestOutputHelper output, int unequal)
        {
            output.WriteLine($"breakdown of the {unequal} unequal parts (strictest level), one cause each, first that holds:");
            foreach (var c in Causes.Append(Intended))
                if (ByCause.TryGetValue(c, out var n))
                    output.WriteLine($"  {n,4}  {c}");
            output.WriteLine($"  by stock/mod: {string.Join(", ", PartsByStock.Select(kv => kv.Key + " " + kv.Value))}");
            foreach (var kv in Labelled.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
                output.WriteLine($"  open {kv.Value,4}  {kv.Key}");
            foreach (var kv in Both.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(30))
                output.WriteLine($"  same-named child differs: {kv.Value,4} parts  {kv.Key}");
            foreach (var kv in Examples.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                output.WriteLine($"  example {kv.Key}: {kv.Value}");
            foreach (var kv in OnlyOurs.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(30))
                output.WriteLine($"  child in ours only: {kv.Value,4} parts  {kv.Key}");
            foreach (var kv in OnlyCache.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(30))
                output.WriteLine($"  child in cache only: {kv.Value,4} parts  {kv.Key}");
        }
    }

    /// <summary>What was changed in our tree to read like the cache (§11.2), counted.</summary>
    internal sealed class Normaliser
    {
        public bool Order, Localise, Escape, QuoteOnly, NoTagRule;
        private static readonly System.Text.RegularExpressions.Regex KeyWord = new(@"(?<=^|\s)#(?:auto)?LOC_\S+", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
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
            // Plan 2201: a '#LOC_' or '#autoLOC_' word of a PART's 'tags' value is resolved in place (a tag list: '#LOC_NFLaunchVehicles_nflv-drone-5-1_tags cck-nflv'
            // is written 'cmg command ... cck-nflv', 81 parts; 'cck-containers #autoLOC_6012023' is 'cck-containers contain storage cargo surface', 1 part). Sub-nodes are
            // not: 'Mode=Terrain,#autoLOC_438839' in DISPLAY_MODES stays as written (23 parts). The rule is for 'tags' only: the only key the cache showed it for.
            if (Localise && !NoTagRule && nodeName == "PART" && p.Key == "tags" && v.Contains('#', StringComparison.Ordinal))
                v = KeyWord.Replace(v, m =>
                {
                    if (!Dictionary.TryGetValue(m.Value, out var t))
                        return m.Value;
                    LocalisedValues++;
                    return t;
                });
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

    /// <summary>
    /// Plan 2201: files the oracle does not hold to the same standard, each with its reason; a file here is counted as excluded, never compared.
    /// </summary>
    private static readonly Dictionary<string, string> ExcludedFiles = new(StringComparer.Ordinal)
    {
        ["Firespitter/Parts/Command/FS_copterCockpit/part.cfg"] =
            "the file ends inside its PART block (plan 1779: that block is dropped, with a warning, and no brace is inserted); the original game's cache holds the PART",
    };

    /// <summary>
    /// Plan 2201: top-level nodes that differ from the cache for causes not traced, keyed by "file #index" (the index among the file's non-patch nodes). Each is
    /// counted and reported by the test; a new difference fails it.
    /// </summary>
    private static readonly Dictionary<string, string> ExcludedNodes = new(StringComparer.Ordinal)
    {
        ["Kopernicus/Config/01_DefaultConfig.cfg #0"] = "Kopernicus_config: 28 children on both sides, a value differs (cause not traced)",
        ["Kopernicus/Config/02_ConfigCompat.cfg #0"] = "Kopernicus_config_backup: ours has no child, the cache one (cause not traced)",
        ["Squad/Resources/ScienceDefs.cfg #9"] = "EXPERIMENT_DEFINITION of a stock experiment: the cache's RESULTS text for SarnusFlyingLowTemperateBelts is another text (a patch of the corpus; cause not traced)",
        ["TweakScale/Deprecating/ScaleExponents_KAS.cfg #7"] = "TWEAKSCALEEXPONENTS: ours has 5 children, the cache 7 (cause not traced; plan 2201's '-key' rule was tried and reverted, see the plan)",
    };

    /// <summary>Plan 2201: the values in a node's subtree whose key starts with two underscores (a temporary of the patch dialect, '__TMP', is a node, not a key).</summary>
    private static IEnumerable<string> DunderNames(DConfigNode n)
    {
        foreach (var c in n.Children)
        {
            if (c is ConfigPair p)
            {
                if (p.Key.StartsWith("__", StringComparison.Ordinal))
                    yield return p.Key;
            }
            else
                foreach (var k in DunderNames((DConfigNode)c))
                    yield return k;
        }
    }

    private static int DunderKeys(DConfigNode n) => DunderNames(n).Count();

    internal static bool Same(DConfigNode a, DConfigNode b) =>
        ConfigTreeEquality.EqualsWithNumericTolerance(new ConfigFile(new[] { a }), new ConfigFile(new[] { b }), 1e-6, 1e-6);

    internal static string Folder(string? sourceFile) => sourceFile is null ? "" : sourceFile.Split('/')[0];

    /// <summary>
    /// docs/40 §11.1: the structure of the cache file, asserted over the whole file: <c>patchedNodeCount</c>, then <c>UrlConfig { parentUrl, one node }</c> entries, every node
    /// holding all its values before all its sub-nodes, no patch statement left in it.
    /// </summary>
    [ModFact("ModuleManager.ConfigCache", Set = "modtest")]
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
    [ModFact("ModuleManager.ConfigCache", Set = "modtest")]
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
        var matchedKeys = new HashSet<string>(StringComparer.Ordinal);
        var unequal = new List<string>();
        var breakdown = new Breakdown();
        var withoutTagRule = new Normaliser { Dictionary = o.Dictionary, Localise = true, Order = true, Escape = true, NoTagRule = true };
        int tagsMadeEqual = 0, tagsMadeUnequal = 0;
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
            matchedKeys.Add(key);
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
            var strict = levels[^1].Apply(p.Node);
            var equalWithTags = Same(strict, theirs);
            // Plan 2208: what the '#LOC_'/'#autoLOC_' word rule of 'tags' (plan 2201) changes, counted both ways.
            var equalWithoutTags = Same(withoutTagRule.Apply(p.Node), theirs);
            if (equalWithTags && !equalWithoutTags)
                tagsMadeEqual++;
            else if (!equalWithTags && equalWithoutTags)
                tagsMadeUnequal++;
            if (!equalWithTags)
            {
                unequal.Add(key);
                breakdown.Add(strict, theirs, stock, key);
            }
        }
        var deprecatedParts = ours.Count(p => p.File.IsDeprecated);
        var deprecatedInCache = o.ByFile.Keys.Count(u => u.Split('/').Any(s => s.Equals("zDeprecated", StringComparison.OrdinalIgnoreCase)));
        _output.WriteLine($"cache PART entries {cacheParts.Count}; database parts {ours.Count}: {inCache} in the cache, {absentDeprecated} absent from zDeprecated folders ({deprecatedParts} parts live there), {absentOther} absent elsewhere; cache urls under zDeprecated {deprecatedInCache}");
        _output.WriteLine($"of the {inCache}: equal as written {equalAt[0]}; with dictionary keys resolved {equalAt[1]}; and values before nodes {equalAt[2]}; and escapes read and written back and values trimmed {equalAt[3]}");
        _output.WriteLine($"dictionary keys substituted {levels[3].LocalisedValues} values; escapes changing a value other than a tab {levels[3].UnescapedByDictionary}; values with a tab {levels[3].EscapedTabs}");
        _output.WriteLine($"stock (Squad, SquadExpansion) equal {stockEqual} of {stockTotal}; mod parts equal {modEqual} of {modTotal}; unequal {unequal.Count}");
        foreach (var u in unequal.Take(20))
            _output.WriteLine("  unequal " + u);
        _output.WriteLine($"keys starting '__': in the whole cache {o.Cache.Nodes.Sum(DunderKeys)} ({string.Join(", ", o.Cache.Nodes.SelectMany(DunderNames).GroupBy(k => k, StringComparer.Ordinal).Select(g => g.Key + " " + g.Count()))}); cache parts holding one {cacheParts.Values.Count(p => DunderKeys(p) > 0)}; our parts holding one {ours.Count(p => DunderKeys(p.Node) > 0)} ({string.Join(", ", ours.SelectMany(p => DunderNames(p.Node)).GroupBy(k => k, StringComparer.Ordinal).Select(g => g.Key + " " + g.Count()))})");
        breakdown.Write(_output, unequal.Count);
        // Plan 2201: the counts are the corpus's (1,461 cache entries, 1,536 database parts). The unequal parts are the intended guard divergences
        // (plan 1729, every one a child the guard keeps) and the open causes of Breakdown.OpenCauses, each counted; nothing else may differ.
        var intended = breakdown.ByCause.GetValueOrDefault(Breakdown.Intended);
        Assert.Equal(1461, cacheParts.Count);
        Assert.Equal(1536, ours.Count);
        Assert.Equal(1460, inCache);
        Assert.Equal(76, absentDeprecated);
        Assert.Equal(76, deprecatedParts);
        Assert.Equal(0, absentOther);
        Assert.Equal(0, deprecatedInCache);
        // The one cache entry we do not produce: FS_copterCockpit's PART, in a file that ends inside its block (plan 1779: that block is dropped).
        var cacheOnly = cacheParts.Keys.Where(k => !matchedKeys.Contains(k)).ToList();
        Assert.Single(cacheOnly);
        Assert.StartsWith("Firespitter/Parts/Command/FS_copterCockpit/part.cfg|", cacheOnly[0], StringComparison.Ordinal);
        // Plan 2208: 340 to 275 (the body delete with a ':HAS' filter takes every match; '-key' lines are not copied; '__' values a patch writes are
        // temporaries; RealChuteFAR counts as guarded). The tags rule: 66 parts equal only with it, 1 equal only without it (plan 2201 wrote 81 and 16).
        Assert.Equal(275, unequal.Count);
        Assert.Equal(273, intended);
        // Plan 2332 slice I: 66 to 0. Those tags were '#LOC_..._tags' keys a '^=' edit appended a word to; the patch run now reads the key as its text
        // (the cause the tags rule stood in for), so the rule changes no part any more. Equal stays 1185.
        Assert.Equal(0, tagsMadeEqual);
        Assert.Equal(1, tagsMadeUnequal);
        Assert.Equal(0, breakdown.Labelled.GetValueOrDefault(Breakdown.Unlabelled));
        int[] expectedOpen = { 1, 1 };
        for (var i = 0; i < expectedOpen.Length; i++)
            Assert.Equal(expectedOpen[i], breakdown.Labelled.GetValueOrDefault(Breakdown.OpenCauses[i].Label));
        Assert.Equal(1460 - unequal.Count, stockEqual + modEqual);
        Assert.Equal(1460 - unequal.Count, equalAt[3]);
        Assert.True(equalAt[0] < equalAt[1] && equalAt[1] < equalAt[2] && equalAt[2] < equalAt[3], "each normalisation is needed");
    }

    /// <summary>
    /// docs/40 §11.5: beyond parts, every file's top-level nodes (patch statements left out) equal the cache's nodes of the same <c>parentUrl</c> in order, except the files under
    /// <c>zDeprecated</c> (the cache holds none of them) and the install root's <c>Physics.cfg</c> (in the cache, outside <c>GameData</c>).
    /// </summary>
    [ModFact("ModuleManager.ConfigCache", Set = "modtest")]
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
        int filesEqual = 0, filesDeprecated = 0, filesOther = 0, filesExcluded = 0, partsSkipped = 0, nodesEqual = 0, nodesUnequal = 0, nodesExcluded = 0, excludedNowEqual = 0;
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in o.Db.Files.Where(f => f.Parsed))
        {
            known.Add(f.RelativePath);
            var mine = f.File!.Nodes.Where(n => !ConfigDatabase.IsPatchName(n.Name)).ToList();
            o.ByFile.TryGetValue(f.RelativePath, out var theirs);
            theirs ??= new List<DConfigNode>();
            if (ExcludedFiles.TryGetValue(f.RelativePath, out var excludedBecause))
            {
                filesExcluded++;
                _output.WriteLine($"  excluded {f.RelativePath}: {excludedBecause}");
                continue;
            }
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
                // The PART nodes are compared by the parts test above (with its exclusions); this test is for the other top-level nodes.
                if (mine[i].Name == "PART")
                {
                    partsSkipped++;
                    continue;
                }
                if (ExcludedNodes.ContainsKey($"{f.RelativePath} #{i}"))
                {
                    nodesExcluded++;
                    // Plan 2208: an excluded node that now equals the cache is taken off the list, not kept as an exclusion.
                    if (Same((mine[i].Name == "Localization" ? noLoc : norm).Apply(mine[i]), theirs[i]))
                    {
                        excludedNowEqual++;
                        _output.WriteLine($"  excluded node now equal, remove from ExcludedNodes: {f.RelativePath} #{i} {mine[i].Name}");
                    }
                    continue;
                }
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
        _output.WriteLine($"files: {filesEqual} with the same node count and every node compared ({nodesEqual} nodes equal, {nodesUnequal} unequal, {nodesExcluded} excluded by ExcludedNodes; {partsSkipped} PART nodes left to the parts test), {filesDeprecated} under zDeprecated absent from the cache, {filesExcluded} excluded by ExcludedFiles, {filesOther} other count mismatches; cache urls with no file here: {string.Join(",", cacheOnly)}");
        Assert.Equal(0, nodesUnequal);
        Assert.Equal(0, excludedNowEqual);
        Assert.Equal(4, nodesExcluded);
        Assert.Equal(0, filesOther);
        Assert.Equal(1, filesExcluded);
        Assert.Equal(76, filesDeprecated);
        Assert.Equal(new[] { "/Physics.cfg" }, cacheOnly);
    }

}

/// <summary>
/// Plan 2332 slice I: the patched parts of the realism corpus (<c>PERIAPSIS_RSS_CORPUS</c>) against its own patcher cache, with the normalisations of
/// <see cref="PatchOracle669Tests"/>. 349 of 640 were equal before slice A, 354 after it; slice I's power operator (heat shield mass and ablator), the
/// localisation key read by a regular-expression edit (descriptions and titles with text appended) and the '#text $path$' template (heat shield titles)
/// make it 448 of 640 (stock 442 of 628, mod 6 of 12). Plan 2332 slice M's <c>MM_PATCH_LOOP</c> rule makes it 512 of 640 (stock 503 of 628, mod 9 of 12).
/// </summary>
public sealed class RssPatchOracleTests
{
    private readonly ITestOutputHelper _output;

    public RssPatchOracleTests(ITestOutputHelper output) => _output = output;

    /// <summary>The equal count measured when slice I landed; the test fails if it falls.</summary>
    private const int EqualAtLeast = 512;

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    [Trait("Tier", "Install")]
    public void Patched_parts_equal_the_realism_cache_at_least_as_often_as_measured()
    {
        var o = PatchOracle669Tests.Load(RssCorpus.Root()!);
        Assert.NotNull(o);
        var cacheParts = new Dictionary<string, DConfigNode>(StringComparer.Ordinal);
        foreach (var url in o!.Cache.Nodes.Where(n => n.Name == "UrlConfig"))
            foreach (var part in url.Nodes.Where(n => n.Name == "PART"))
                cacheParts.TryAdd(url.GetValues("parentUrl")[0] + "|" + part.GetValues("name")[0], part);
        var norm = new PatchOracle669Tests.Normaliser { Dictionary = o.Dictionary, Localise = true, Order = true, Escape = true };
        int inCache = 0, equal = 0, stockEqual = 0, stockTotal = 0;
        var differing = new Dictionary<string, int>(StringComparer.Ordinal);
        var examples = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in o.Db.TopLevel("PART"))
        {
            var key = p.File.RelativePath + "|" + p.Node.GetValues("name")[0];
            if (!cacheParts.TryGetValue(key, out var theirs))
                continue;
            inCache++;
            var stock = PatchOracle669Tests.Folder(p.File.RelativePath) is "Squad" or "SquadExpansion";
            if (stock)
                stockTotal++;
            var mine = norm.Apply(p.Node);
            if (PatchOracle669Tests.Same(mine, theirs))
            {
                equal++;
                if (stock)
                    stockEqual++;
                continue;
            }
            // The top-level children that are not on both sides, by name (a pair by key, a node by name and its 'name').
            static string Text(ConfigElement c) => c is ConfigPair q ? q.Key + "=" + q.Value : c is DConfigNode n ? n.Name + "{" + string.Join(";", n.Children.Select(Text)) + "}" : "?";
            static string Name(ConfigElement c) => c is ConfigPair q ? q.Key : c is DConfigNode n ? n.Name + ":" + n.GetValues("name").FirstOrDefault() : "?";
            var theirTexts = theirs.Children.Select(Text).ToHashSet(StringComparer.Ordinal);
            var myTexts = mine.Children.Select(Text).ToHashSet(StringComparer.Ordinal);
            var names = mine.Children.Where(c => !theirTexts.Contains(Text(c))).Concat(theirs.Children.Where(c => !myTexts.Contains(Text(c))))
                .Select(Name).ToHashSet(StringComparer.Ordinal);
            foreach (var n in names)
            {
                differing[n] = differing.GetValueOrDefault(n) + 1;
                if (!examples.ContainsKey(n))
                {
                    var a = mine.Children.FirstOrDefault(c => Name(c) == n);
                    var b = theirs.Children.FirstOrDefault(c => Name(c) == n);
                    examples[n] = key + "\n      ours:  " + Clip(a is null ? "-" : Text(a)) + "\n      cache: " + Clip(b is null ? "-" : Text(b));
                }
            }
        }
        _output.WriteLine($"cache PART entries {cacheParts.Count}; in the cache {inCache}; equal {equal} of {inCache} (stock {stockEqual} of {stockTotal}, mod {equal - stockEqual} of {inCache - stockTotal})");
        foreach (var kv in differing.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(30))
            _output.WriteLine($"  differs {kv.Value,4} parts  {kv.Key}\n    {examples[kv.Key]}");
        Assert.True(equal >= EqualAtLeast, $"equal {equal} of {inCache}, below the {EqualAtLeast} measured");
    }

    /// <summary>
    /// Plan 2332 slice M: after the <c>MM_PATCH_LOOP</c> rule no patched part keeps the node, and the reaction-wheel torque of <c>asasmodule1-2</c> is within 1 %
    /// of the cache's 10.6147415375939 (the reaction-wheel solver stepped once before).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    [Trait("Tier", "Install")]
    public void Patch_loops_leave_no_node_and_the_reaction_wheel_torque_matches_the_cache()
    {
        var o = PatchOracle669Tests.Load(RssCorpus.Root()!);
        Assert.NotNull(o);
        var parts = o!.Db.TopLevel("PART").Select(p => p.Node).ToList();
        var holding = parts.Count(p => p.Nodes.Any(n => n.Name == "MM_PATCH_LOOP"));
        var report = o.Db.PatchReport;
        _output.WriteLine($"parts holding MM_PATCH_LOOP: {holding} of {parts.Count}; loop rounds {report.LoopRounds}; capped {report.LoopCapped.Count}");
        foreach (var c in report.LoopCapped.Take(10))
            _output.WriteLine("  capped " + c);
        Assert.Equal(0, holding);
        Assert.Empty(report.LoopCapped);
        var wheel = parts.Single(p => p.GetValues("name").FirstOrDefault() == "asasmodule1-2");
        var torque = PitchTorques(wheel).Select(v => double.Parse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        _output.WriteLine("asasmodule1-2 PitchTorque: " + string.Join(", ", torque.Select(t => t.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
        Assert.NotEmpty(torque);
        const double cacheTorque = 10.6147415375939;
        Assert.All(torque, t => Assert.True(Math.Abs(t - cacheTorque) <= 0.01 * cacheTorque, t.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static IEnumerable<string> PitchTorques(DConfigNode n) =>
        n.Pairs.Where(p => p.Key == "PitchTorque").Select(p => p.Value)
            .Concat(n.Nodes.SelectMany(PitchTorques));

    private static string Clip(string s) => s.Length > 300 ? s[..300] + "..." : s;
}
