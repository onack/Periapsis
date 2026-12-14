// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Periapsis.Data.Config;
using Periapsis.Data.Content;

namespace Periapsis.Data.Patch.Dialect;

/// <summary>
/// Plan 660 (phase 5 of plan 623): applies the supported constructs of the patch dialect (docs/40 §8) to a <see cref="ConfigDatabase"/>'s parsed files, in pass order
/// (docs/40 §10). The statements themselves stay in their files (the database still counts them); the nodes they target are edited in place, deleted, copied or
/// created. Unsupported constructs skip just the node or value that uses them and are listed in the <see cref="PatchReport"/> with file and line; nothing throws.
/// </summary>
public static class PatchApplier
{
    /// <summary>Applies every patch statement of <paramref name="files"/> (path order) with the mods of <paramref name="gameDataRoot"/> present.</summary>
    public static PatchReport Apply(IReadOnlyList<ConfigDbFile> files, string gameDataRoot, Periapsis.Data.Content.ModSet? mods = null)
    {
        Guard.ThrowIfNull(files);
        Guard.ThrowIfNull(gameDataRoot);
        return new Run(files, gameDataRoot, mods).Execute();
    }

    private sealed class Entry
    {
        public Entry(ConfigNode node, ConfigDbFile file)
        {
            Node = node;
            File = file;
        }

        public ConfigNode Node { get; }
        public ConfigDbFile File { get; }
        public bool Removed { get; set; }
    }

    private sealed class Stmt
    {
        public Stmt(DialectNode node, ConfigDbFile file, int fileIndex, int order)
        {
            Node = node;
            File = file;
            FileIndex = fileIndex;
            Order = order;
        }

        public DialectNode Node { get; }
        public ConfigDbFile File { get; }
        public int FileIndex { get; }
        public int Order { get; }
    }

    private sealed class Run
    {
        private readonly IReadOnlyList<ConfigDbFile> _files;
        private readonly string _root;
        private readonly PatchReport _report = new();
        private readonly HashSet<string> _present = new(StringComparer.Ordinal);
        private readonly HashSet<string> _urls = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<Entry>> _index = new(StringComparer.Ordinal);
        private readonly List<ConfigNode> _chain = new();
        /// <summary>Plan 2208: the '__' pairs a statement wrote (by reference), removed when the statements have run.</summary>
        private readonly HashSet<ConfigPair> _temporaries = new(ReferenceEqualityComparer.Instance);

        private ConfigPair Written(ConfigPair p)
        {
            if (p.Key.StartsWith("__", StringComparison.Ordinal))
                _temporaries.Add(p);
            return p;
        }

        private void RemoveTemporaries(ConfigNode n)
        {
            n.Children.RemoveAll(c => c is ConfigPair p && _temporaries.Contains(p));
            foreach (var child in n.Nodes)
                RemoveTemporaries(child);
        }
        private List<Stmt> _statements = new();
        private bool _modsRead;
        private ConfigDbFile _stmtFile = null!;

        private readonly Periapsis.Data.Content.ModSet? _mods;

        public Run(IReadOnlyList<ConfigDbFile> files, string root, Periapsis.Data.Content.ModSet? mods)
        {
            _files = files;
            _root = root;
            _mods = mods;
            _guards = Periapsis.Data.Mods.ModPlugins.PatchGuards;
        }

        private readonly IReadOnlyList<Periapsis.Data.Mods.PatchGuard> _guards;
        private readonly Dictionary<string, bool> _pluginFolders = new(StringComparer.OrdinalIgnoreCase);

        public PatchReport Execute()
        {
            var sw = Stopwatch.StartNew();
            var statements = Collect();
            _statements = statements;
            _report.Statements = statements.Count;

            var plain = statements.Where(s => s.Node.Op == DialectOp.Add).ToList();
            var patches = statements.Where(s => s.Node.Op != DialectOp.Add).ToList();
            foreach (var s in plain)
                Guarded(s, () => ApplyPlainGated(s));
            CleanPlainNeeds();

            foreach (var s in patches.OrderBy(StageGroup).ThenBy(StageMod, StringComparer.Ordinal).ThenBy(StageSub).ThenBy(s => s.FileIndex).ThenBy(s => s.Order))
                Guarded(s, () => RunTop(s));
            // Plan 2208: the '__' values the statements wrote are temporaries of the patch run; the game's cache holds none of them (45 parts: '__kop_star_count').
            // A '__' value that a file holds itself (nine '__OVERLOAD' keys of the stock Prebuilt parts) is not one of them and stays.
            if (_temporaries.Count > 0)
                foreach (var f in _files)
                    if (f.Parsed)
                        foreach (var n in f.File!.Nodes)
                            RemoveTemporaries(n);
            sw.Stop();
            if (_modsRead)
                _report.ModsPresent = _present.OrderBy(p => p, StringComparer.Ordinal).ToList();
            _report.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            return _report;
        }

        // ------------------------------------------------------------ collecting

        private List<Stmt> Collect()
        {
            var list = new List<Stmt>();
            for (var i = 0; i < _files.Count; i++)
            {
                var f = _files[i];
                if (!f.Parsed)
                    continue;
                var order = 0;
                foreach (var node in f.File!.Nodes)
                {
                    var name = node.Name;
                    if (name.Length == 0)
                        continue;
                    if ("@+$-!%&|#".IndexOf(name[0]) < 0 && name.IndexOf(':') < 0)
                        continue;
                    if (!DialectParser.IsStatementName(name))
                        continue;
                    list.Add(new Stmt(DialectParser.ParseNode(node, topLevel: true), f, i, order++));
                }
            }
            return list;
        }

        /// <summary>Reads the mod names once, when the first gate needs them (a stock install with no statement never pays for it).</summary>
        private void EnsureMods()
        {
            if (_modsRead)
                return;
            _modsRead = true;
            void Add(string name)
            {
                var n = Norm(name);
                if (n.Length > 0)
                    _present.Add(n);
            }

            void AddDll(string dll)
            {
                var name = Path.GetFileNameWithoutExtension(dll);
                Add(name);
                var stripped = name;
                while (true)
                {
                    var cut = Regex.Replace(stripped, @"\.\d+$", "");
                    if (cut == stripped)
                        break;
                    stripped = cut;
                    Add(stripped);
                }
            }

            var modFolders = new List<string>();
            try
            {
                if (Directory.Exists(_root))
                {
                    foreach (var file in Directory.EnumerateFiles(_root, "*.dll", SearchOption.TopDirectoryOnly))
                        AddDll(file);
                    foreach (var dir in Directory.EnumerateDirectories(_root))
                    {
                        var folder = new DirectoryInfo(dir).Name;
                        // Plan 1449: a folder the game left off is not present for a :NEEDS gate, so a patch of it does not run.
                        if (_mods is not null && !_mods.Includes(folder))
                            continue;
                        Add(folder);
                        // The stock folders hold thousands of model and texture files and no plugin; do not walk them.
                        if (string.Equals(folder, "Squad", StringComparison.OrdinalIgnoreCase) || string.Equals(folder, "SquadExpansion", StringComparison.OrdinalIgnoreCase))
                            continue;
                        modFolders.Add(folder);
                        foreach (var dll in Directory.EnumerateFiles(dir, "*.dll", SearchOption.AllDirectories))
                            AddDll(dll);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            // Plan 2200: the names a mod's own ModuleManagerAddToModList adds (KSP-Recall's KSPRECALL-* flags) are present too.
            if (ModListAdditions.Current is { } source && modFolders.Count > 0)
                foreach (var name in source(_root, modFolders))
                    Add(name);
            foreach (var s in _statements)
                if (s.Node.Pass == DialectPass.For)
                    foreach (var m in s.Node.PassMods)
                        Add(m);
        }

        private static string Norm(string name) => name.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();

        // ------------------------------------------------------------ gates and passes

        private bool Present(string term)
        {
            EnsureMods();
            var t = term.Trim();
            if (t.Contains('/', StringComparison.Ordinal))
            {
                if (Directory.Exists(Path.Combine(_root, t)) && (_mods is null || _mods.IncludesPath(t)))
                    return true;
                if (_urls.Count == 0)
                    foreach (var f in _files)
                        _urls.Add(Path.ChangeExtension(f.RelativePath, null) ?? f.RelativePath);
                return _urls.Contains(t);
            }
            return _present.Contains(Norm(t));
        }

        private bool NeedsOk(DialectNeeds needs)
        {
            // Every group must hold (plan 2164); a group holds when any of its '|' terms does.
            foreach (var group in needs.Alternatives)
            {
                var any = false;
                foreach (var term in group)
                {
                    if (Present(term.Name) != term.Negated)
                    {
                        any = true;
                        break;
                    }
                }
                if (!any)
                    return false;
            }
            return true;
        }

        private static int StageGroup(Stmt s) => s.Node.Pass switch
        {
            DialectPass.First => 0,
            DialectPass.Default => 1,
            DialectPass.Before or DialectPass.For or DialectPass.After => 2,
            DialectPass.Last => 3,
            _ => 4,
        };

        private static string StageMod(Stmt s) => s.Node.Pass is DialectPass.Before or DialectPass.For or DialectPass.After or DialectPass.Last
            ? (s.Node.PassMods.Count > 0 ? Norm(s.Node.PassMods[0]) : "")
            : "";

        private static int StageSub(Stmt s) => s.Node.Pass switch
        {
            DialectPass.Before => 0,
            DialectPass.For => 1,
            _ => 2,
        };

        private bool PassOpen(DialectNode n) =>
            n.Pass is not (DialectPass.Before or DialectPass.After or DialectPass.Last) || n.PassMods.Count == 0 || Present(n.PassMods[0]);

        // ------------------------------------------------------------ reporting

        private void Guarded(Stmt s, Action action)
        {
            _stmtFile = s.File;
            _stmtNeeds = s.Node.Needs;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _report.Skips.Add(new PatchSkip(s.File.RelativePath, s.Node.Line, "Error:" + ex.GetType().Name, s.Node.Header + " " + ex.Message, unexplained: true));
                _report.StatementsSkipped++;
            }
        }

        private void ReportIssues(DialectItem item)
        {
            _report.ItemsSkipped++;
            foreach (var issue in item.Issues)
                _report.Skips.Add(new PatchSkip(_stmtFile.RelativePath, issue.Line, "Unsupported:" + issue.Construct, issue.Text, unexplained: false));
        }

        private void NotApplied(DialectItem item, string what, string text)
        {
            _report.ItemsSkipped++;
            _report.Skips.Add(new PatchSkip(_stmtFile.RelativePath, item.Line, "NotApplied:" + what, text, unexplained: false));
        }

        // ------------------------------------------------------------ the node index

        private List<Entry> Entries(string type)
        {
            if (_index.TryGetValue(type, out var list))
                return list;
            list = new List<Entry>();
            foreach (var f in _files)
            {
                if (!f.Parsed)
                    continue;
                foreach (var node in f.File!.Nodes)
                    if (string.Equals(node.Name.Trim(), type, StringComparison.Ordinal))
                        list.Add(new Entry(node, f));
            }
            _index[type] = list;
            return list;
        }

        private static string? NameOf(ConfigNode node)
        {
            foreach (var child in node.Children)
                if (child is ConfigPair p && p.Key == "name")
                    return p.Value;
            return null;
        }

        private static bool NameMatches(DialectNamePattern? pattern, ConfigNode node)
        {
            if (pattern is null)
                return true;
            var name = NameOf(node);
            if (name is null)
                return false;
            return NameMatchesText(pattern.Alternatives, name);
        }

        private static bool NameMatchesText(IReadOnlyList<string> alternatives, string name)
        {
            foreach (var alt in alternatives)
                if (Wildcard(alt, name))
                    return true;
            return false;
        }

        private static bool Wildcard(string pattern, string text)
        {
            if (pattern.IndexOfAny(new[] { '*', '?' }) < 0)
                return string.Equals(pattern, text, StringComparison.Ordinal);
            int p = 0, t = 0, star = -1, mark = 0;
            while (t < text.Length)
            {
                if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == text[t]) && pattern[p] != '*')
                {
                    p++;
                    t++;
                }
                else if (p < pattern.Length && pattern[p] == '*')
                {
                    star = p++;
                    mark = t;
                }
                else if (star >= 0)
                {
                    p = star + 1;
                    t = ++mark;
                }
                else
                {
                    return false;
                }
            }
            while (p < pattern.Length && pattern[p] == '*')
                p++;
            return p == pattern.Length;
        }

        private static bool HasMatches(ConfigNode node, DialectHas has)
        {
            foreach (var alt in has.Alternatives)
            {
                var all = true;
                foreach (var clause in alt)
                {
                    if (!Clause(node, clause))
                    {
                        all = false;
                        break;
                    }
                }
                if (all)
                    return true;
            }
            return has.Alternatives.Count == 0;
        }

        private static bool Clause(ConfigNode node, DialectHasClause c)
        {
            switch (c.Kind)
            {
                case DialectHasKind.Node:
                case DialectHasKind.NoNode:
                {
                    var found = false;
                    foreach (var child in node.Nodes)
                    {
                        if (!string.Equals(child.Name.Trim(), c.Name, StringComparison.Ordinal))
                            continue;
                        if (c.Bracket is not null)
                        {
                            var n = NameOf(child);
                            if (n is null || !NameMatchesText(c.Bracket.Split(',', '|').Select(a => a.Trim()).ToList(), n))
                                continue;
                        }
                        if (c.Nested is not null && !HasMatches(child, c.Nested))
                            continue;
                        found = true;
                        break;
                    }
                    return c.Kind == DialectHasKind.Node ? found : !found;
                }
                default:
                {
                    var found = false;
                    foreach (var pair in node.Pairs)
                    {
                        if (!string.Equals(pair.Key, c.Name, StringComparison.Ordinal))
                            continue;
                        // Plan 2200: an empty bracket (`~key[]`, `#key[]`) is any value: the key is there, whatever it holds. The cache of the game's ModuleManager
                        // shows it: EDITOR_160's `HAS[~bulkheadProfiles[]]` adds nothing to a part that already has a bulkheadProfiles value.
                        if (c.Compare == DialectHasCompare.Exists || (c.Bracket is not null && (c.Bracket.Trim().Length == 0 || NumericOrWildcard(c, pair.Value))))
                        {
                            found = true;
                            break;
                        }
                    }
                    return c.Kind == DialectHasKind.Value ? found : !found;
                }
            }
        }

        /// <summary>A <c>#key[value]</c> test: <c>&gt;n</c> / <c>&lt;n</c> compare as numbers (plan 1442; a value that is not a number never matches), else equality with <c>*</c>/<c>?</c> wildcards.</summary>
        private static bool NumericOrWildcard(DialectHasClause c, string value)
        {
            if (c.Compare is DialectHasCompare.Greater or DialectHasCompare.Less)
            {
                if (!double.TryParse(c.Bracket!.Trim()[1..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var limit) ||
                    !double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var actual))
                    return false;
                return c.Compare == DialectHasCompare.Greater ? actual > limit : actual < limit;
            }
            return Wildcard(c.Bracket!.Trim(), value);
        }

        /// <summary>
        /// Plan 1442: an insert with an index (<c>MODULE,0 { }</c>, <c>key,1 = v</c>) goes in front of the Nth element of the same type or key (zero based, negative counts from the end,
        /// past the end appends), not at the end of the body.
        /// </summary>
        private static void InsertAmong(ConfigNode parent, ConfigElement element, int index, Func<ConfigElement, bool> same)
        {
            var positions = new List<int>();
            for (var i = 0; i < parent.Children.Count; i++)
                if (same(parent.Children[i]))
                    positions.Add(i);
            var k = index < 0 ? positions.Count + index : index;
            if (k < 0)
                k = 0;
            if (k >= positions.Count)
                parent.Children.Add(element);
            else
                parent.Children.Insert(positions[k], element);
        }

        private static List<T> Pick<T>(List<T> matches, DialectSelector sel, bool allByDefault)
        {
            if (matches.Count == 0 || sel.IndexAll)
                return matches;
            if (sel.Index is int n)
            {
                var i = n < 0 ? matches.Count + n : n;
                i = Math.Clamp(i, 0, matches.Count - 1);
                return new List<T> { matches[i] };
            }
            return allByDefault ? matches : new List<T> { matches[0] };
        }

        // ------------------------------------------------------------ top-level statements

        private void ApplyPlainGated(Stmt s)
        {
            // A plain top-level node with a directive (PART:NEEDS[X] { ... }): the node when its gate is open, nothing when closed.
            var n = s.Node;
            var elements = s.File.File!.Elements;
            var position = elements.FindIndex(e => e is ConfigNode c && c.Line == n.Line && c.Name.Trim() == n.Header);
            if (position < 0)
                return;
            if (n.Issues.Count > 0)
            {
                _stmtFile = s.File;
                ReportIssues(n);
                _report.StatementsSkipped++;
                return;
            }
            if ((n.Needs is not null && !NeedsOk(n.Needs)) || !PassOpen(n))
            {
                elements.RemoveAt(position);
                _report.GateClosed++;
                return;
            }
            var node = Create(n.Target.Type, n, s.File.RelativePath, withName: false);
            node.Line = n.Line;
            elements[position] = node;
            _report.Executed++;
            Bump("Plain");
        }

        private void RunTop(Stmt s)
        {
            var n = s.Node;
            if ((n.Needs is not null && !NeedsOk(n.Needs)) || !PassOpen(n))
            {
                _report.GateClosed++;
                return;
            }
            if (n.Issues.Count > 0)
            {
                ReportIssues(n);
                _report.ItemsSkipped--;
                _report.StatementsSkipped++;
                return;
            }
            if (n.Path.Count > 1)
            {
                RunTopPath(s);
                return;
            }
            var sel = n.Target;
            var type = sel.Type;
            var matches = Entries(type)
                .Where(e => !e.Removed && NameMatches(sel.Name, e.Node) && (sel.Has is null || HasMatches(e.Node, sel.Has)))
                .ToList();
            var targets = Pick(matches, sel, allByDefault: true);
            _report.Executed++;
            Bump(PassName(n));
            switch (n.Op)
            {
                case DialectOp.Edit:
                    foreach (var e in targets)
                        ApplyEdit(e, n, sel);
                    break;
                case DialectOp.DeleteBang:
                case DialectOp.DeleteMinus:
                    foreach (var e in targets)
                    {
                        e.Removed = true;
                        e.File.File!.Elements.Remove(e.Node);
                    }
                    break;
                case DialectOp.CopyPlus:
                case DialectOp.CopyDollar:
                    foreach (var e in targets)
                    {
                        var copy = CloneDeep(e.Node, e.File.RelativePath);
                        ApplyBody(copy, n.Children);
                        var elements = e.File.File!.Elements;
                        elements.Insert(elements.IndexOf(e.Node) + 1, copy);
                        var list = Entries(type);
                        list.Insert(list.IndexOf(e) + 1, new Entry(copy, e.File));
                    }
                    break;
                case DialectOp.EditOrCreate:
                    if (targets.Count > 0)
                    {
                        foreach (var e in targets)
                            ApplyBody(e.Node, n.Children);
                    }
                    else
                    {
                        CreateTop(s, type);
                    }
                    break;
                case DialectOp.CreateIfAbsent:
                    if (targets.Count == 0)
                        CreateTop(s, type);
                    break;
            }
            _report.NodesChanged += n.Op is DialectOp.CreateIfAbsent ? (targets.Count == 0 ? 1 : 0) : Math.Max(targets.Count, n.Op == DialectOp.EditOrCreate ? 1 : 0);
            if (targets.Count == 0 && n.Op is not (DialectOp.EditOrCreate or DialectOp.CreateIfAbsent))
            {
                _report.ZeroMatch++;
                if (_report.ZeroMatchList.Count < 500)
                    _report.ZeroMatchList.Add($"{s.File.RelativePath}:{n.Line} {n.Header}");
            }
        }

        /// <summary>Plan 2332 slice M: the round cap of an <c>MM_PATCH_LOOP</c>; a loop that reaches it is reported in <see cref="PatchReport.LoopCapped"/>.</summary>
        private const int MaxPatchLoopRounds = 10_000;

        private const string PatchLoopNode = "MM_PATCH_LOOP";

        /// <summary>A plain <c>MM_PATCH_LOOP {}</c> item of an edit body (not an operator, not a hash copy) whose <c>:NEEDS</c> is open.</summary>
        private bool IsPatchLoopItem(DialectItem item) =>
            item is DialectNode c && c.Op == DialectOp.Add && !c.IsHashCopy && c.Path.Count == 1 && c.Target.Type == PatchLoopNode && c.Target.Name is null
            && (c.Needs is null || NeedsOk(c.Needs));

        /// <summary>
        /// Plan 2332 slice M, the rule of docs/40 §10 (Module Manager's edit patch): an edit whose body holds a plain <c>MM_PATCH_LOOP</c> node is applied again to the
        /// same target while the target still matches the statement's name and <c>:HAS</c>; then every <c>MM_PATCH_LOOP</c> child is removed from the target. A loop
        /// with no <c>:HAS</c> runs to the round cap (our limit, not Module Manager's), and the cap is reported.
        /// </summary>
        private void ApplyEdit(Entry e, DialectNode statement, DialectSelector sel)
        {
            if (!statement.Children.Any(IsPatchLoopItem))
            {
                ApplyBody(e.Node, statement.Children);
                return;
            }
            var rounds = 0;
            bool again;
            do
            {
                ApplyBody(e.Node, statement.Children);
                rounds++;
                again = NameMatches(sel.Name, e.Node) && (sel.Has is null || HasMatches(e.Node, sel.Has));
            }
            while (again && rounds < MaxPatchLoopRounds);
            _report.LoopRounds += rounds;
            if (again)
                _report.LoopCapped.Add($"{_stmtFile.RelativePath}:{statement.Line} {statement.Header} on {e.Node.GetValues("name").FirstOrDefault()}");
            e.Node.Children.RemoveAll(c => c is ConfigNode loop && loop.Name == PatchLoopNode);
        }

        /// <summary>
        /// A top-level statement whose header is a path (<c>@PART[a]/MODULE[b]/RESOURCE[c]</c>, plan 1442): the first step picks top-level nodes, each further step the
        /// first matching child (<c>,*</c> all, <c>,N</c> the Nth), and the statement's operator acts on the last step inside the node the earlier steps reached.
        /// </summary>
        private void RunTopPath(Stmt s)
        {
            var n = s.Node;
            var first = n.Path[0];
            var parents = Pick(Entries(first.Type)
                .Where(e => !e.Removed && NameMatches(first.Name, e.Node) && (first.Has is null || HasMatches(e.Node, first.Has)))
                .ToList(), first, allByDefault: true).Select(e => e.Node).ToList();
            for (var i = 1; i < n.Path.Count - 1 && parents.Count > 0; i++)
            {
                var step = n.Path[i];
                var next = new List<ConfigNode>();
                foreach (var p in parents)
                    next.AddRange(Pick(ChildMatches(p, step), step, allByDefault: false));
                parents = next;
            }
            _report.Executed++;
            Bump(PassName(n));
            foreach (var p in parents)
                ApplyStep(p, n, n.Path[^1]);
            _report.NodesChanged += parents.Count;
            if (parents.Count == 0)
            {
                _report.ZeroMatch++;
                if (_report.ZeroMatchList.Count < 500)
                    _report.ZeroMatchList.Add($"{s.File.RelativePath}:{n.Line} {n.Header}");
            }
        }

        private static List<ConfigNode> ChildMatches(ConfigNode parent, DialectSelector sel)
        {
            var list = new List<ConfigNode>();
            foreach (var child in parent.Nodes)
                if (string.Equals(child.Name.Trim(), sel.Type, StringComparison.Ordinal) && NameMatches(sel.Name, child) && (sel.Has is null || HasMatches(child, sel.Has)))
                    list.Add(child);
            return list;
        }

        private void CreateTop(Stmt s, string type)
        {
            var node = Create(type, s.Node, s.File.RelativePath, withName: true);
            s.File.File!.Elements.Add(node);
            Entries(type).Add(new Entry(node, s.File));
        }

        private static string PassName(DialectNode n) => n.Pass switch
        {
            DialectPass.First => "FIRST",
            DialectPass.Before => "BEFORE",
            DialectPass.For => "FOR",
            DialectPass.After => "AFTER",
            DialectPass.Last => "LAST",
            DialectPass.Final => "FINAL",
            _ => "Default",
        };

        private void Bump(string pass) => _report.ByPass[pass] = _report.ByPass.GetValueOrDefault(pass) + 1;

        // ------------------------------------------------------------ bodies

        private ConfigNode Create(string type, DialectNode statement, string source, bool withName)
        {
            var node = new ConfigNode(type) { Line = statement.Line, SourceFile = source };
            var sel = statement.Target;
            if (withName && sel.Name is { HasWildcard: false, Negated: false } nm && nm.Alternatives.Count == 1)
                node.Add(new ConfigPair("name", nm.Alternatives[0]));
            ApplyBody(node, statement.Children);
            return node;
        }

        /// <summary>Plan 1649: the guard of the running statement's file when <paramref name="target"/> is the top-level <c>PART</c> it edits; null otherwise.</summary>
        private Periapsis.Data.Mods.PatchGuard? IsGuardedPart(ConfigNode target)
        {
            if (_chain.Count != 1 || !ReferenceEquals(_chain[0], target))
                return null;
            return GuardOf(target);
        }

        /// <summary>Plan 1649: the guard of the running statement's file when <paramref name="part"/> is a <c>PART</c>; null otherwise.</summary>
        private Periapsis.Data.Mods.PatchGuard? GuardOf(ConfigNode part)
        {
            if (!string.Equals(part.Name, "PART", StringComparison.Ordinal))
                return null;
            var path = _stmtFile.RelativePath;
            var slash = path.IndexOf('/');
            if (slash <= 0)
                return null;
            var folder = path.Substring(0, slash);
            foreach (var g in _guards)
                if (string.Equals(g.Folder, folder, StringComparison.OrdinalIgnoreCase))
                    return g;
            // Plan 1729: a mod folder that ships a plugin gets the rule-based guard, whatever mod it is.
            if (HasPlugin(folder))
                return Periapsis.Data.Mods.ModelPatchGuard.For(folder);
            // Plan 1729: so does a statement that only applies when such a folder is present (NEEDS[<plugin folder>]): the plugin's model is then the one
            // that stands in for the stock modules, and the statement's deletions would leave our model short in the same way.
            if (_stmtNeeds is not null)
                foreach (var term in _stmtNeeds.Alternatives.SelectMany(a => a).Where(t => !t.Negated))
                    if (HasPlugin(term.Name))
                        return Periapsis.Data.Mods.ModelPatchGuard.For(term.Name);
            return null;
        }

        private DialectNeeds? _stmtNeeds;

        /// <summary>Plan 1729: true when a non-stock top-level folder of the GameData root holds a plugin DLL (read by file name once per folder, never opened).</summary>
        private bool HasPlugin(string folder)
        {
            if (ModFolderReport.IsStockFolder(folder))
                return false;
            if (_pluginFolders.TryGetValue(folder, out var has))
                return has;
            var dir = System.IO.Path.Combine(_root, folder);
            try
            {
                has = System.IO.Directory.Exists(dir) && System.IO.Directory.EnumerateFiles(dir, "*.dll", System.IO.SearchOption.AllDirectories).Any();
            }
            catch (IOException)
            {
                has = false;
            }
            catch (UnauthorizedAccessException)
            {
                has = false;
            }
            _pluginFolders[folder] = has;
            return has;
        }

        private void Guarded(ConfigNode part, int line, string what) =>
            _report.Guarded.Add($"{_stmtFile.RelativePath}:{line} PART[{part.GetValues("name").FirstOrDefault()}] {what}");

        private void ApplyBody(ConfigNode target, IReadOnlyList<DialectItem> items)
        {
            // The chain of nodes from the top-level node down to 'target': what '..' in a variable reference walks up.
            _chain.Add(target);
            try
            {
                foreach (var item in items)
                {
                    if (item.Needs is not null && !NeedsOk(item.Needs))
                        continue;
                    if (item.Issues.Count > 0)
                    {
                        ReportIssues(item);
                        continue;
                    }
                    if (item is DialectValue v)
                    {
                        if (IsGuardedPart(target) is { } guard && guard.KeptPartKeys.Contains(v.Name, StringComparer.Ordinal))
                        {
                            Guarded(target, v.Line, "kept " + v.Name);
                            continue;
                        }
                        if (string.Equals(v.Name, "name", StringComparison.Ordinal) && _chain.Count == 2 && string.Equals(target.Name, "MODULE", StringComparison.Ordinal)
                            && GuardOf(_chain[0]) is { } moduleGuard && target.GetValues("name").FirstOrDefault()?.Trim() is { } current
                            && moduleGuard.KeptModules.Contains(current, StringComparer.Ordinal))
                        {
                            Guarded(_chain[0], v.Line, "kept MODULE[" + current + "] name");
                            continue;
                        }
                        ApplyValue(target, v);
                    }
                    else if (item is DialectNode c)
                        ApplyChild(target, c);
                }
            }
            finally
            {
                _chain.RemoveAt(_chain.Count - 1);
            }
        }

        // ------------------------------------------------------------ variable references (#$path$)

        private string? ResolveReferences(DialectValue v)
        {
            var text = v.Value;
            var sb = new System.Text.StringBuilder();
            var pos = v.TextTemplate ? 1 : 0;
            foreach (var reference in v.References)
            {
                var resolved = Resolve(reference.Path);
                if (resolved is null)
                    return null;
                sb.Append(text, pos, reference.Start - pos).Append(resolved);
                pos = reference.Start + reference.Length;
            }
            return sb.Append(text, pos, text.Length - pos).ToString();
        }

        /// <summary>The value a <c>#$a/b/key$</c> path names, read from the tree as it is now; null when a step does not exist (docs/40 §4).</summary>
        private string? Resolve(IReadOnlyList<string> steps)
        {
            var path = new List<ConfigNode>(_chain);
            var first = 0;
            // A leading '/' starts at the root of the statement's tree (the part), as Module Manager reads it: #$/MODULE[x]/key$, #$/mass$.
            if (steps.Count > 1 && steps[0].Trim().Length == 0 && path.Count > 0)
            {
                path = new List<ConfigNode> { path[0] };
                first = 1;
            }
            for (var i = first; i < steps.Count; i++)
            {
                var step = steps[i].Trim();
                var last = i == steps.Count - 1;
                if (step == "..")
                {
                    if (path.Count < 2)
                        return null;
                    path.RemoveAt(path.Count - 1);
                    continue;
                }
                if (path.Count == 0)
                    return null;
                if (last)
                {
                    var comma = step.IndexOf(',');
                    var key = comma < 0 ? step : step[..comma].Trim();
                    var nth = 0;
                    if (comma >= 0 && !int.TryParse(step[(comma + 1)..].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out nth))
                        return null;
                    var values = path[^1].Pairs.Where(p => p.Key == key).Select(p => p.Value).ToList();
                    if (values.Count == 0)
                        return null;
                    if (nth < 0)
                        nth += values.Count;
                    return nth >= 0 && nth < values.Count ? values[nth] : null;
                }
                var absolute = i == 0 && step.StartsWith('@');
                var (type, names, index) = SplitStep(absolute ? step[1..] : step);
                if (type is null)
                    return null;
                if (absolute)
                {
                    var hits = Entries(type).Where(e => !e.Removed && Match(names, e.Node)).ToList();
                    if (hits.Count == 0)
                        return null;
                    path = new List<ConfigNode> { hits[Math.Clamp(index, 0, hits.Count - 1)].Node };
                    continue;
                }
                var children = path[^1].Nodes.Where(n => string.Equals(n.Name.Trim(), type, StringComparison.Ordinal) && Match(names, n)).ToList();
                if (children.Count == 0)
                    return null;
                path.Add(children[Math.Clamp(index < 0 ? children.Count + index : index, 0, children.Count - 1)]);
            }
            return null;
        }

        private static bool Match(IReadOnlyList<string>? names, ConfigNode node) => names is null || (NameOf(node) is { } n && NameMatchesText(names, n));

        private static (string? Type, IReadOnlyList<string>? Names, int Index) SplitStep(string step)
        {
            var i = 0;
            while (i < step.Length && step[i] != '[' && step[i] != ',')
                i++;
            var type = step[..i].Trim();
            if (type.Length == 0)
                return (null, null, 0);
            IReadOnlyList<string>? names = null;
            if (i < step.Length && step[i] == '[')
            {
                var close = step.IndexOf(']', i);
                if (close < 0)
                    return (null, null, 0);
                names = step[(i + 1)..close].Split('|').Select(a => a.Trim()).ToList();
                i = close + 1;
            }
            var index = 0;
            if (i < step.Length && step[i] == ',' && !int.TryParse(step[(i + 1)..].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out index))
                return (null, null, 0);
            return (type, names, index);
        }

        private void ApplyChild(ConfigNode target, DialectNode c)
        {
            if (c.IsHashCopy)
            {
                ApplyHashCopy(target, c);
                return;
            }
            if (c.Path.Count > 1)
            {
                // A path step inside a body (plan 1442): walk the first matching child of every step but the last, then act there.
                var current = new List<ConfigNode> { target };
                for (var i = 0; i < c.Path.Count - 1 && current.Count > 0; i++)
                {
                    var next = new List<ConfigNode>();
                    foreach (var p in current)
                        next.AddRange(Pick(ChildMatches(p, c.Path[i]), c.Path[i], allByDefault: false));
                    current = next;
                }
                foreach (var p in current)
                    ApplyStep(p, c, c.Path[^1]);
                return;
            }
            ApplyStep(target, c, c.Target);
        }

        /// <summary>
        /// <c>#path { }</c> (plan 1442): a deep copy of the node the path names is appended to <paramref name="target"/>, then the body edits the copy. <c>#@TYPE[name]/A/B</c> starts at
        /// the first matching top-level node, <c>#/A/B</c> at <paramref name="target"/>; the copy keeps the name of the last step's node.
        /// </summary>
        private void ApplyHashCopy(ConfigNode target, DialectNode c)
        {
            List<ConfigNode> current;
            var steps = 0;
            if (c.HashAbsolute)
            {
                var first = c.Path[0];
                var hits = Entries(first.Type).Where(e => !e.Removed && NameMatches(first.Name, e.Node) && (first.Has is null || HasMatches(e.Node, first.Has))).Select(e => e.Node).ToList();
                current = Pick(hits, first, allByDefault: false);
                steps = 1;
            }
            else
            {
                current = new List<ConfigNode> { target };
            }
            for (var i = steps; i < c.Path.Count && current.Count > 0; i++)
                current = Pick(ChildMatches(current[0], c.Path[i]), c.Path[i], allByDefault: false);
            if (current.Count == 0)
            {
                NotApplied(c, "HashSourceMissing", c.Header);
                return;
            }
            var copy = CloneDeep(current[0], target.SourceFile ?? "");
            // Plan 2208: a '-key = value' line of the copied node is not in the copy (the cache's T2 engines: TweakScale's SRB preset keeps
            // '-ignore = ModuleEngineConfigs' in 030_ScaleBehaviors.cfg, the copy in 'B9_Engine_T2_SRBS' has none). The source node keeps it.
            DropMinusLines(copy);
            ApplyBody(copy, c.Children);
            target.Add(copy);
        }

        /// <summary>Plan 2208: removes the '-key' pairs of a node and of every node under it (a copy of a node does not carry them).</summary>
        private static void DropMinusLines(ConfigNode n)
        {
            n.Children.RemoveAll(c => c is ConfigPair p && p.Key.StartsWith('-'));
            foreach (var child in n.Nodes)
                DropMinusLines(child);
        }

        /// <summary>Applies the operator of node statement <paramref name="c"/> to the nodes <paramref name="sel"/> picks inside <paramref name="target"/>.</summary>
        private void ApplyStep(ConfigNode target, DialectNode c, DialectSelector sel)
        {
            var matches = new List<ConfigNode>();
            // Plan 2208: a body delete takes every match when its selector has a ':HAS' filter (the cache of the 2026-12 corpus: '!UPGRADE:HAS[~name__[X]] {}'
            // inside '@UPGRADES' leaves one UPGRADE of nine, so all eight others went; the first-match rule left seven). Without a filter it takes the first
            // match only (ReStock's '!MODEL {}' on fairingSize1 removes the fairing's own MODEL and keeps the stock AutoTruss MODEL in the cache).
            if (c.Op != DialectOp.Add)
                matches = Pick(ChildMatches(target, sel), sel, allByDefault: (c.Op is DialectOp.DeleteBang or DialectOp.DeleteMinus) && sel.Has is not null);
            switch (c.Op)
            {
                case DialectOp.Add:
                {
                    var created = Create(sel.Type, c, target.SourceFile ?? "", withName: false);
                    if (sel.Index is int at)
                        InsertAmong(target, created, at, n => n is ConfigNode cn && string.Equals(cn.Name.Trim(), sel.Type, StringComparison.Ordinal));
                    else
                        target.Add(created);
                    break;
                }
                case DialectOp.Edit:
                    foreach (var m in matches)
                        ApplyBody(m, c.Children);
                    break;
                case DialectOp.DeleteBang:
                case DialectOp.DeleteMinus:
                    var guard = string.Equals(sel.Type, "MODULE", StringComparison.Ordinal) ? IsGuardedPart(target) : null;
                    foreach (var m in matches)
                    {
                        var moduleName = guard is null ? null : m.GetValues("name").FirstOrDefault()?.Trim();
                        if (moduleName is not null && guard!.KeptModules.Contains(moduleName, StringComparer.Ordinal))
                        {
                            Guarded(target, c.Line, "kept MODULE[" + moduleName + "]");
                            continue;
                        }
                        target.Children.Remove(m);
                    }
                    break;
                case DialectOp.CopyPlus:
                case DialectOp.CopyDollar:
                    foreach (var m in matches.Take(1))
                    {
                        var copy = CloneDeep(m, target.SourceFile ?? "");
                        ApplyBody(copy, c.Children);
                        target.Add(copy);
                    }
                    break;
                case DialectOp.EditOrCreate:
                    if (matches.Count > 0)
                    {
                        foreach (var m in matches)
                            ApplyBody(m, c.Children);
                    }
                    else
                    {
                        target.Add(Create(sel.Type, c, target.SourceFile ?? "", withName: true));
                    }
                    break;
                case DialectOp.CreateIfAbsent:
                    if (matches.Count == 0)
                        target.Add(Create(sel.Type, c, target.SourceFile ?? "", withName: true));
                    break;
            }
        }

        private void ApplyValue(ConfigNode t, DialectValue v)
        {
            var op = v.Op;
            var copy = false;
            if (op is DialectOp.CopyPlus or DialectOp.CopyDollar)
            {
                // Plan 1442: a value copy behaves as an edit but writes the result as a new pair at the end of the body (the original stays).
                copy = true;
                op = DialectOp.Edit;
            }
            var value = v.Value;
            if (v.References.Count > 0 && op is not (DialectOp.DeleteBang or DialectOp.DeleteMinus))
            {
                var resolved = ResolveReferences(v);
                if (resolved is null)
                {
                    NotApplied(v, "ReferenceUnresolved", v.RawKey + " = " + v.Value);
                    return;
                }
                value = resolved;
            }
            if (op == DialectOp.Rename)
            {
                // '|_ = New' renames the node that holds it; not allowed on a top-level node.
                if (_chain.Count < 2)
                {
                    NotApplied(v, "RenameTopLevel", v.RawKey + " = " + v.Value);
                    return;
                }
                t.Name = value.Trim();
                return;
            }
            if (op == DialectOp.Add)
            {
                if (v.Assign == DialectAssign.Set)
                {
                    var created = Written(new ConfigPair(v.Name, value) { Line = v.Line });
                    if (v.Index is int at)
                        InsertAmong(t, created, at, e => e is ConfigPair p && p.Key == v.Name);
                    else
                        t.Add(created);
                    return;
                }
                op = DialectOp.Edit;
            }

            var positions = new List<int>();
            for (var i = 0; i < t.Children.Count; i++)
                if (t.Children[i] is ConfigPair p && Wildcard(v.Name, p.Key))
                    positions.Add(i);

            if (op == DialectOp.CreateIfAbsent)
            {
                if (positions.Count == 0)
                    t.Add(Written(new ConfigPair(v.Name, value) { Line = v.Line }));
                return;
            }
            if (op == DialectOp.EditOrCreate && positions.Count == 0)
            {
                t.Add(Written(new ConfigPair(v.Name, value) { Line = v.Line }));
                return;
            }
            // Plan 2201: a '%key = value' that sets a key the node holds takes the key out and writes it at the end of the node. The game's cache
            // shows this for ReStockPlus restock-engineplate-125-1: the part file holds TechHidden after entryCost, the cache after sound_vent_large,
            // and the statement is '%TechHidden = True' in MakingHistoryPartHiding.cfg. An indexed or arithmetic '%' edits in place, as before.
            if (op == DialectOp.EditOrCreate && v.Assign == DialectAssign.Set && v.Index is null && !v.IndexAll)
            {
                for (var i = positions.Count - 1; i >= 0; i--)
                    t.Children.RemoveAt(positions[i]);
                t.Add(Written(new ConfigPair(v.Name, value) { Line = v.Line }));
                return;
            }
            if (positions.Count == 0)
                return;

            var picked = new List<int>();
            if (v.IndexAll)
            {
                picked = positions;
            }
            else if (v.Index is int n)
            {
                var i = n < 0 ? positions.Count + n : n;
                picked.Add(positions[Math.Clamp(i, 0, positions.Count - 1)]);
            }
            else
            {
                picked = op is DialectOp.DeleteBang or DialectOp.DeleteMinus ? positions : new List<int> { positions[0] };
            }

            if (op is DialectOp.DeleteBang or DialectOp.DeleteMinus)
            {
                foreach (var i in picked.OrderByDescending(i => i))
                    t.Children.RemoveAt(i);
                return;
            }
            var added = new List<ConfigPair>();
            foreach (var i in picked)
            {
                var pair = (ConfigPair)t.Children[i];
                var next = Compute(v.Assign == DialectAssign.RegexReplace ? Localised(pair.Value) : pair.Value, v, value, out var why);
                if (next is null)
                {
                    NotApplied(v, why!, v.RawKey + " = " + v.Value + " (on '" + pair.Value + "')");
                    continue;
                }
                if (copy)
                    added.Add(Written(new ConfigPair(pair.Key, next) { Line = v.Line }));
                else
                    t.Children[i] = Written(new ConfigPair(pair.Key, next) { Line = pair.Line });
            }
            foreach (var a in added)
                t.Add(a);
        }

        private Dictionary<string, string>? _localised;

        /// <summary>
        /// Plan 2332 slice I: a regular-expression edit reads a value that is a whole localisation key ('#roTinyTimDesc') as its text. The realism set's cache
        /// holds 'description = A small solid fueled booster ... Plume configured by RealPlume.' where the files give '%description = #roTinyTimDesc' and then
        /// '@description ^= :$: Plume configured by RealPlume.:'; without this the edit appends to the key and the text never resolves (150 parts). A key the
        /// dictionary lacks stays as written, as the cache keeps '#LOC_CRP_LithiumHydride_Title'. Values that are only set or copied keep the key: the display
        /// resolves a whole key, so the result is the same, and the language can still change.
        /// </summary>
        private string Localised(string old)
        {
            var key = old.Trim();
            if (!key.StartsWith('#'))
                return old;
            if (_localised is null)
            {
                var language = Periapsis.Data.Localization.LocalizationDictionary.LanguageOverride
                    ?? Environment.GetEnvironmentVariable("PERIAPSIS_LANGUAGE")
                    ?? Periapsis.Data.Localization.LocalizationDictionary.DetectInstallLanguage(Path.GetDirectoryName(Path.GetFullPath(_root)) ?? _root)
                    ?? Periapsis.Data.Localization.LocalizationDictionary.SourceLanguage;
                var source = new Dictionary<string, string>(StringComparer.Ordinal);
                var chosen = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var f in _files)
                    if (f.Parsed)
                        foreach (var root in f.File!.Nodes)
                            if (string.Equals(root.Name, "Localization", StringComparison.OrdinalIgnoreCase))
                                foreach (var lang in root.Nodes)
                                {
                                    var into = string.Equals(lang.Name, language, StringComparison.OrdinalIgnoreCase) ? chosen
                                        : string.Equals(lang.Name, Periapsis.Data.Localization.LocalizationDictionary.SourceLanguage, StringComparison.OrdinalIgnoreCase) ? source
                                        : null;
                                    if (into is not null)
                                        foreach (var p in lang.Pairs)
                                            into[p.Key] = p.Value;
                                }
                foreach (var kv in source)
                    chosen.TryAdd(kv.Key, kv.Value);
                _localised = chosen;
            }
            return _localised.TryGetValue(key, out var text) ? text : old;
        }

        private static string? Compute(string old, DialectValue v, string value, out string? why)
        {
            why = null;
            if (v.ArrayIndex is null)
                return Scalar(old, v, value, out why);

            var spec = v.ArrayIndex;
            var comma = spec.IndexOf(',');
            var sep = ",";
            var number = spec;
            if (comma >= 0)
            {
                number = spec[..comma];
                sep = spec[(comma + 1)..];
                if (sep.Length == 0)
                    sep = ",";
            }
            if (!int.TryParse(number.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var k))
            {
                why = "ArrayIndexNotNumber";
                return null;
            }
            var pieces = old.Split(sep);
            if (k < 0)
                k += pieces.Length;
            if (k < 0 || k >= pieces.Length)
            {
                why = "ArrayIndexOutOfRange";
                return null;
            }
            var piece = pieces[k];
            var core = piece.Trim();
            var replaced = Scalar(core, v, value, out why);
            if (replaced is null)
                return null;
            // Plan 2201: the piece is replaced whole, its white space with it: the cache holds tags "x,Q, z" for '@tags[1] = Q' on "x, y, z"
            // (without this rule 73 of the modded copy's 1,460 patched parts differ from the cache; the same for ProceduralParts' node_stack_top).
            pieces[k] = replaced;
            return string.Join(sep, pieces);
        }

        private static string? Scalar(string old, DialectValue v, string value, out string? why)
        {
            why = null;
            switch (v.Assign)
            {
                case DialectAssign.Set:
                    return value;
                case DialectAssign.RegexReplace:
                    try
                    {
                        return Regex.Replace(old, v.RegexPattern ?? "", v.RegexReplacement ?? "");
                    }
                    catch (ArgumentException)
                    {
                        why = "BadRegex";
                        return null;
                    }
            }
            if (!double.TryParse(old.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) ||
                !double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
            {
                why = "NonNumericArithmetic";
                return null;
            }
            double r;
            switch (v.Assign)
            {
                case DialectAssign.Multiply: r = a * b; break;
                case DialectAssign.Divide: r = b == 0 ? double.NaN : a / b; break;
                case DialectAssign.Add: r = a + b; break;
                case DialectAssign.Power: r = Math.Pow(a, b); break;
                default: r = a - b; break;
            }
            if (double.IsNaN(r) || double.IsInfinity(r))
            {
                why = "ArithmeticResultNotFinite";
                return null;
            }
            // Plan 2201: 15 significant digits, as the game writes a computed number (its cache: 122.448979591837 for 122.44897959183673, 1.75 for 1.7500000000000002).
            return r.ToString("G15", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------ :NEEDS inside plain (non-patch) nodes

        private void CleanPlainNeeds()
        {
            foreach (var f in _files)
            {
                if (!f.Parsed || IsStockPath(f.RelativePath))
                    continue;
                foreach (var node in f.File!.Nodes)
                    CleanNode(node);
            }
        }

        private static bool IsStockPath(string relative)
        {
            var slash = relative.IndexOf('/');
            var first = slash < 0 ? relative : relative[..slash];
            return string.Equals(first, "Squad", StringComparison.OrdinalIgnoreCase) || string.Equals(first, "SquadExpansion", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasNeedsText(string text) => text.Contains(":NEEDS", StringComparison.OrdinalIgnoreCase);

        private void CleanNode(ConfigNode node)
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                var child = node.Children[i];
                if (child is ConfigPair pair)
                {
                    if (!HasNeedsText(pair.Key))
                        continue;
                    var needs = DialectParser.ParseValue(pair).Needs;
                    if (needs is null)
                        continue;
                    if (NeedsOk(needs))
                    {
                        node.Children[i] = new ConfigPair(Before(pair.Key), pair.Value) { Line = pair.Line };
                        _report.PlainNeedsKept++;
                    }
                    else
                    {
                        node.Children.RemoveAt(i--);
                        _report.PlainNeedsDropped++;
                    }
                }
                else if (child is ConfigNode sub)
                {
                    if (HasNeedsText(sub.Name))
                    {
                        var needs = DialectParser.ParseNode(new ConfigNode(sub.Name)).Needs;
                        if (needs is not null)
                        {
                            if (!NeedsOk(needs))
                            {
                                node.Children.RemoveAt(i--);
                                _report.PlainNeedsDropped++;
                                continue;
                            }
                            var renamed = new ConfigNode(Before(sub.Name), sub.Children) { Line = sub.Line, SourceFile = sub.SourceFile };
                            node.Children[i] = renamed;
                            sub = renamed;
                            _report.PlainNeedsKept++;
                        }
                    }
                    CleanNode(sub);
                }
            }
        }

        private static string Before(string text)
        {
            var colon = text.IndexOf(':');
            return (colon < 0 ? text : text[..colon]).Trim();
        }

        private static ConfigNode CloneDeep(ConfigNode node, string source)
        {
            var copy = new ConfigNode(node.Name) { Line = node.Line, SourceFile = source };
            foreach (var child in node.Children)
            {
                if (child is ConfigPair p)
                    copy.Add(new ConfigPair(p.Key, p.Value) { Line = p.Line });
                else if (child is ConfigNode n)
                    copy.Add(CloneDeep(n, source));
            }
            return copy;
        }
    }
}
