// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;

namespace Periapsis.Data.Patch.Dialect;

/// <summary>
/// Plan 659 (phase 4 of plan 623): reads the patch dialect (docs/40) from an already parsed config tree. The container parser
/// (<see cref="ConfigParser"/>) has done the braces; this turns each node header and each pair key of a patch body into a typed statement.
/// It applies nothing (phase 5) and never throws: text it cannot read becomes a <see cref="DialectConstruct.Malformed"/> issue on the statement.
/// </summary>
public static class DialectParser
{
    private const string NodeOperators = "@+$-!%&|";

    /// <summary>True when a top-level node is a dialect statement: it starts with an operator or carries a <c>:DIRECTIVE</c> outside brackets.</summary>
    public static bool IsStatementName(string nodeName)
    {
        var name = nodeName.Trim();
        if (name.Length == 0)
            return false;
        if (NodeOperators.IndexOf(name[0]) >= 0)
            return true;
        return SplitTop(name, ':').Count > 1;
    }

    /// <summary>The statements of a parsed file: every top-level node for which <see cref="IsStatementName"/> is true.</summary>
    public static DialectFile ParseFile(ConfigFile file, string source)
    {
        Guard.ThrowIfNull(file);
        var statements = new List<DialectNode>();
        var plain = 0;
        foreach (var node in file.Nodes)
        {
            if (IsStatementName(node.Name))
                statements.Add(ParseNode(node, topLevel: true));
            else
                plain++;
        }
        return new DialectFile(source, statements, plain);
    }

    /// <summary>Reads one node and its body as a statement.</summary>
    public static DialectNode ParseNode(ConfigNode node, bool topLevel = false)
    {
        Guard.ThrowIfNull(node);
        var result = new DialectNode { Line = node.Line, Header = node.Name.Trim() };
        ParseHeader(result, result.Header, topLevel);
        foreach (var child in node.Children)
        {
            if (child is ConfigNode childNode)
                result.Children.Add(ParseNode(childNode));
            else if (child is ConfigPair pair)
                result.Children.Add(ParseValue(pair));
        }
        return result;
    }

    /// <summary>Reads one pair of a patch body as a value statement.</summary>
    public static DialectValue ParseValue(ConfigPair pair)
    {
        Guard.ThrowIfNull(pair);
        var item = new DialectValue { Line = pair.Line, RawKey = pair.Key, Value = pair.Value, Assign = DialectAssign.Set };
        var key = pair.Key.Trim();

        // Operator in front.
        item.Op = DialectOp.Add;
        if (key.Length > 0 && NodeOperators.IndexOf(key[0]) >= 0)
        {
            item.Op = OpOf(key[0]);
            key = key[1..].TrimStart();
        }

        // Assignment operator behind the key (the container parser split at the first '=').
        if (key.Length > 1 && !key.EndsWith(",*", StringComparison.Ordinal))
        {
            var last = key[^1];
            DialectAssign? assign = last switch
            {
                '*' => DialectAssign.Multiply,
                '/' => DialectAssign.Divide,
                '+' => DialectAssign.Add,
                '-' => DialectAssign.Subtract,
                '^' => DialectAssign.RegexReplace,
                '!' => DialectAssign.Power,
                _ => null,
            };
            if (assign is not null)
            {
                item.Assign = assign.Value;
                key = key[..^1].TrimEnd();
            }
        }

        var parts = SplitTop(key, ':');
        var namePart = parts[0].Trim();
        for (var i = 1; i < parts.Count; i++)
            ApplyDirective(item, parts[i], item.Line);

        if (namePart.Length == 0)
        {
            Malformed(item, pair.Key);
        }
        else if (item.Op == DialectOp.Add)
        {
            item.Name = namePart;
            // Plan 1442: an insert may carry an index, 'key,1 = v' (in front of the second 'key').
            var comma = namePart.LastIndexOf(',');
            if (comma > 0 && int.TryParse(namePart[(comma + 1)..].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var at))
            {
                item.Name = namePart[..comma].Trim();
                item.Index = at;
            }
        }
        else
        {
            ParseValueName(item, namePart);
        }

        if (item.Needs is not null)
            item.Constructs.Add(DialectConstruct.NeedsOnValue);
        item.Constructs.Add(ValueOpConstruct(item.Op));
        switch (item.Assign)
        {
            case DialectAssign.Multiply: item.Constructs.Add(DialectConstruct.ArithMultiply); break;
            case DialectAssign.Divide: item.Constructs.Add(DialectConstruct.ArithDivide); break;
            case DialectAssign.Add: item.Constructs.Add(DialectConstruct.ArithAdd); break;
            case DialectAssign.Subtract: item.Constructs.Add(DialectConstruct.ArithSubtract); break;
            case DialectAssign.RegexReplace:
                item.Constructs.Add(DialectConstruct.RegexReplace);
                ParseRegex(item);
                break;
            case DialectAssign.Power: item.Constructs.Add(DialectConstruct.ArithPower); break;
        }
        if (item.Index is not null)
            item.Constructs.Add(DialectConstruct.ValueIndex);
        if (item.IndexAll)
            item.Constructs.Add(DialectConstruct.ValueIndex);
        if (item.ArrayIndex is not null)
            item.Constructs.Add(DialectConstruct.ValueArrayIndex);
        ParseReferences(item);
        return item;
    }

    // ---------------------------------------------------------------- node headers

    private static void ParseHeader(DialectNode node, string header, bool topLevel)
    {
        var rest = header;
        if (rest.StartsWith('#'))
        {
            // '#': copy a node from another location (public syntax page: '#/NESTED/TARGET {}', relative to the node being edited; '#@TYPE[name]/...' from a top-level node). Plan 1442 applies it.
            node.Constructs.Add(DialectConstruct.HashNode);
            node.IsHashCopy = true;
            rest = rest[1..].TrimStart();
            if (rest.StartsWith('@'))
            {
                node.HashAbsolute = true;
                rest = rest[1..].TrimStart();
            }
            else if (rest.StartsWith('/'))
            {
                rest = rest[1..].TrimStart();
            }
        }
        node.Op = DialectOp.Add;
        if (!node.IsHashCopy && rest.Length > 0 && NodeOperators.IndexOf(rest[0]) >= 0)
        {
            node.Op = OpOf(rest[0]);
            rest = rest[1..].TrimStart();
        }
        node.Constructs.Add(NodeOpConstruct(node.Op));
        if (node.Op == DialectOp.Rename)
            node.Issues.Add(new DialectIssue(DialectConstruct.Rename, header, node.Line));

        var steps = SplitTop(rest, '/');
        if (rest.Length == 0 || steps.Any(s => s.Trim().Length == 0))
        {
            Malformed(node, header);
            node.Path.Add(new DialectSelector(rest, null, null, false, null));
            return;
        }

        foreach (var step in steps)
        {
            var parts = SplitTop(step, ':');
            DialectHas? has = null;
            for (var i = 1; i < parts.Count; i++)
            {
                var (dname, darg) = SplitDirective(parts[i]);
                if (string.Equals(dname, "HAS", StringComparison.OrdinalIgnoreCase) && darg is not null)
                    has = ParseHas(darg, node);
                else
                    ApplyDirective(node, parts[i], node.Line);
            }
            node.Path.Add(ParseSelector(parts[0].Trim(), has, node));
        }
        if (steps.Count > 1)
            node.Constructs.Add(DialectConstruct.NodePath);
        if (topLevel && node.Pass == DialectPass.Default)
            node.Constructs.Add(DialectConstruct.PassDefault);
    }

    private static DialectSelector ParseSelector(string text, DialectHas? has, DialectItem owner)
    {
        // TYPE [ '[' name ']' ] [ ',' index ]
        var i = 0;
        while (i < text.Length && text[i] != '[' && text[i] != ',')
            i++;
        var type = text[..i].Trim();
        DialectNamePattern? name = null;
        int? index = null;
        var indexAll = false;
        var malformed = type.Length == 0;

        if (i < text.Length && text[i] == '[')
        {
            var close = MatchBracket(text, i);
            if (close < 0)
            {
                malformed = true;
                i = text.Length;
            }
            else
            {
                name = ParseNamePattern(text[(i + 1)..close], owner);
                i = close + 1;
            }
        }
        if (i < text.Length && text[i] == ',')
        {
            var idx = text[(i + 1)..].Trim();
            if (idx == "*")
            {
                indexAll = true;
                owner.Constructs.Add(DialectConstruct.NodeIndexAll);
            }
            else if (int.TryParse(idx, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n))
            {
                index = n;
                owner.Constructs.Add(DialectConstruct.NodeIndex);
            }
            else
            {
                malformed = true;
            }
        }
        else if (i < text.Length)
        {
            malformed = true;
        }
        if (malformed)
            Malformed(owner, text);
        return new DialectSelector(type, name, index, indexAll, has);
    }

    private static DialectNamePattern ParseNamePattern(string raw, DialectItem owner)
    {
        var text = raw.Trim();
        var negated = text.StartsWith('!');
        if (negated)
            text = text[1..];
        // Plan 1388: ',' separates alternatives as '|' does (ModuleManager's NodeMatcher, MIT, github.com/sarbian/ModuleManager: namePatterns = name.Split(',', '|')) [P].
        var alts = text.Split(',', '|').Select(a => a.Trim()).ToList();
        var wild = alts.Any(a => a.IndexOfAny(new[] { '*', '?' }) >= 0);
        if (negated)
            owner.Constructs.Add(DialectConstruct.NameNegated);
        if (negated)
            owner.Issues.Add(new DialectIssue(DialectConstruct.NameNegated, raw, owner.Line));
        if (alts.Count > 1)
            owner.Constructs.Add(DialectConstruct.NameAlternatives);
        if (wild)
            owner.Constructs.Add(DialectConstruct.NameWildcard);
        if (!wild && alts.Count == 1)
            owner.Constructs.Add(DialectConstruct.NameExact);
        return new DialectNamePattern(raw, alts, negated, wild);
    }

    // ---------------------------------------------------------------- directives

    private static (string Name, string? Arg) SplitDirective(string text)
    {
        var t = text.Trim();
        var open = t.IndexOf('[');
        if (open < 0)
            return (t, null);
        var close = MatchBracket(t, open);
        if (close < 0)
            return (t[..open].Trim(), null);
        return (t[..open].Trim(), t[(open + 1)..close]);
    }

    private static void ApplyDirective(DialectItem item, string text, int line)
    {
        var (name, arg) = SplitDirective(text);
        if (name.Equals("NEEDS", StringComparison.OrdinalIgnoreCase) && arg is not null)
        {
            item.Needs = ParseNeeds(arg);
            item.Constructs.Add(DialectConstruct.Needs);
            var all = item.Needs.Alternatives.SelectMany(a => a).ToList();
            if (all.Any(t => t.Negated))
                item.Constructs.Add(DialectConstruct.NeedsNegated);
            if (item.Needs.Alternatives.Any(g => g.Count > 1))
                item.Constructs.Add(DialectConstruct.NeedsOr);
            if (all.Any(t => t.Name.Contains('/')))
                item.Constructs.Add(DialectConstruct.NeedsPath);
            return;
        }

        DialectPass? pass = name.ToUpperInvariant() switch
        {
            "FIRST" => DialectPass.First,
            "BEFORE" => DialectPass.Before,
            "FOR" => DialectPass.For,
            "AFTER" => DialectPass.After,
            "LAST" => DialectPass.Last,
            "FINAL" => DialectPass.Final,
            _ => null,
        };
        var needsArg = pass is DialectPass.Before or DialectPass.For or DialectPass.After or DialectPass.Last;
        if (pass is not null && (!needsArg || arg is not null))
        {
            item.Pass = pass.Value;
            item.PassMods = arg is null ? Array.Empty<string>() : arg.Split(new[] { ',', '&', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
            item.Constructs.Add(pass.Value switch
            {
                DialectPass.First => DialectConstruct.PassFirst,
                DialectPass.Before => DialectConstruct.PassBefore,
                DialectPass.For => DialectConstruct.PassFor,
                DialectPass.After => DialectConstruct.PassAfter,
                DialectPass.Last => DialectConstruct.PassLast,
                _ => DialectConstruct.PassFinal,
            });
            return;
        }

        item.Constructs.Add(DialectConstruct.UnknownDirective);
        item.Issues.Add(new DialectIssue(DialectConstruct.UnknownDirective, text.Trim(), line));
    }

    private static DialectNeeds ParseNeeds(string raw)
    {
        // Plan 2164: ',' and '&' split the list first and '|' binds tighter, as Module Manager reads it: 'A|B&!C' is (A or B) and not C.
        var alternatives = new List<IReadOnlyList<DialectNeedsTerm>>();
        foreach (var alt in raw.Split(new[] { ',', '&' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var terms = new List<DialectNeedsTerm>();
            foreach (var term in alt.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var t = term.Trim();
                var neg = t.StartsWith('!');
                if (neg)
                    t = t[1..].Trim();
                if (t.Length > 0)
                    terms.Add(new DialectNeedsTerm(t, neg));
            }
            if (terms.Count > 0)
                alternatives.Add(terms);
        }
        return new DialectNeeds(raw, alternatives);
    }

    // ---------------------------------------------------------------- :HAS

    private static DialectHas ParseHas(string raw, DialectItem owner)
    {
        if (raw.Trim().Length == 0)
            owner.Constructs.Add(DialectConstruct.HasEmpty);
        var alts = new List<IReadOnlyList<DialectHasClause>>();
        var orParts = SplitTop(raw, '|');
        if (orParts.Count > 1)
            owner.Constructs.Add(DialectConstruct.HasOr);
        foreach (var orPart in orParts)
        {
            var clauses = new List<DialectHasClause>();
            foreach (var text in SplitTop(orPart, ',', '&'))
            {
                if (text.Trim().Length == 0)
                    continue;
                var clause = ParseHasClause(text.Trim(), owner);
                if (clause is not null)
                    clauses.Add(clause);
            }
            alts.Add(clauses);
        }
        return new DialectHas(raw, alts);
    }

    private static DialectHasClause? ParseHasClause(string text, DialectItem owner)
    {
        var kind = text[0] switch
        {
            '@' => DialectHasKind.Node,
            '!' => DialectHasKind.NoNode,
            '#' => DialectHasKind.Value,
            '~' => DialectHasKind.NoValue,
            _ => (DialectHasKind?)null,
        };
        if (kind is null)
        {
            Malformed(owner, text);
            return null;
        }
        var rest = text[1..];
        var parts = SplitTop(rest, ':');
        DialectHas? nested = null;
        for (var i = 1; i < parts.Count; i++)
        {
            var (dname, darg) = SplitDirective(parts[i]);
            if (string.Equals(dname, "HAS", StringComparison.OrdinalIgnoreCase) && darg is not null)
            {
                nested = ParseHas(darg, owner);
                owner.Constructs.Add(DialectConstruct.HasNested);
            }
            else
            {
                owner.Constructs.Add(DialectConstruct.UnknownDirective);
                owner.Issues.Add(new DialectIssue(DialectConstruct.UnknownDirective, parts[i].Trim(), owner.Line));
            }
        }

        var subject = parts[0];
        var open = subject.IndexOf('[');
        string name;
        string? bracket = null;
        if (open < 0)
        {
            name = subject.Trim();
        }
        else
        {
            name = subject[..open].Trim();
            var close = MatchBracket(subject, open);
            if (close < 0)
            {
                Malformed(owner, text);
                return null;
            }
            bracket = subject[(open + 1)..close];
        }
        if (name.Length == 0)
        {
            Malformed(owner, text);
            return null;
        }

        var compare = DialectHasCompare.Exists;
        if (bracket is not null)
        {
            var b = bracket.Trim();
            if (b.StartsWith('>'))
                compare = DialectHasCompare.Greater;
            else if (b.StartsWith('<'))
                compare = DialectHasCompare.Less;
            else if (b.IndexOfAny(new[] { '*', '?' }) >= 0)
                compare = DialectHasCompare.Wildcard;
            else
                compare = DialectHasCompare.Equal;
        }

        var isValue = kind is DialectHasKind.Value or DialectHasKind.NoValue;
        owner.Constructs.Add(kind.Value switch
        {
            DialectHasKind.Node => DialectConstruct.HasNode,
            DialectHasKind.NoNode => DialectConstruct.HasNoNode,
            DialectHasKind.Value => DialectConstruct.HasValue,
            _ => DialectConstruct.HasNoValue,
        });
        if (isValue && compare == DialectHasCompare.Wildcard)
            owner.Constructs.Add(DialectConstruct.HasValueWildcard);
        if (isValue && compare is DialectHasCompare.Greater or DialectHasCompare.Less)
            owner.Constructs.Add(DialectConstruct.HasCompare);
        return new DialectHasClause(kind.Value, name, bracket, compare, nested);
    }

    // ---------------------------------------------------------------- values

    private static void ParseValueName(DialectValue item, string namePart)
    {
        // name [ ',' index ] [ '[' array ']' ], in either order after the name.
        var i = 0;
        while (i < namePart.Length && namePart[i] != '[' && namePart[i] != ',')
            i++;
        item.Name = namePart[..i].Trim();
        var malformed = item.Name.Length == 0;
        while (i < namePart.Length)
        {
            if (namePart[i] == ',')
            {
                var j = i + 1;
                while (j < namePart.Length && namePart[j] != '[')
                    j++;
                var idx = namePart[(i + 1)..j].Trim();
                if (idx == "*")
                    item.IndexAll = true;
                else if (int.TryParse(idx, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n))
                    item.Index = n;
                else
                    malformed = true;
                i = j;
            }
            else if (namePart[i] == '[')
            {
                var close = MatchBracket(namePart, i);
                if (close < 0)
                {
                    malformed = true;
                    break;
                }
                item.ArrayIndex = namePart[(i + 1)..close];
                i = close + 1;
            }
            else
            {
                malformed = true;
                break;
            }
        }
        if (malformed)
            Malformed(item, namePart);
    }

    private static void ParseRegex(DialectValue item)
    {
        var v = item.Value.Trim();
        if (v.Length >= 3)
        {
            var parts = v.Split(v[0]);
            if (parts.Length >= 3)
            {
                item.RegexPattern = parts[1];
                item.RegexReplacement = parts[2];
                return;
            }
        }
        Malformed(item, item.RawKey + " = " + item.Value);
    }

    private static void ParseReferences(DialectValue item)
    {
        var v = item.Value;
        var pos = 0;
        // Plan 2332 slice I: a value of '#', text and then '$path$' words is a template too: the realism set's cache holds 'Lunar-rated Heat Shield (0.625m)' for
        // '@title = #Lunar-rated Heat Shield ($heatShieldDiameter$m)' (20 parts), with the '#' gone. A localisation key ('#roTinyTimDesc') has no '$' and is left alone.
        if (v.Length > 1 && v[0] == '#' && v[1] != '$')
        {
            var open = v.IndexOf('$', 1);
            if (open > 0 && v.IndexOf('$', open + 1) > 0)
            {
                while (true)
                {
                    var s = v.IndexOf('$', pos == 0 ? 1 : pos);
                    if (s < 0)
                        break;
                    var e = v.IndexOf('$', s + 1);
                    if (e < 0)
                    {
                        Malformed(item, v);
                        break;
                    }
                    var path = v[(s + 1)..e];
                    item.References.Add(new DialectReference(path, SplitTop(path, '/'), s, e + 1 - s));
                    item.Constructs.Add(DialectConstruct.VariableReference);
                    pos = e + 1;
                }
                item.TextTemplate = item.References.Count > 0;
                return;
            }
        }
        while (true)
        {
            // Plan 2164: a value that starts with '#$' is a template: every '$path$' after the first reference is one too (`#$a$,$b$;$c$`), as the fuel-switch
            // patches write their amount lists. Anywhere else only '#$path$' is a reference.
            var start = v.IndexOf("#$", pos, StringComparison.Ordinal);
            var bare = false;
            if (item.References.Count > 0 && v.StartsWith("#$", StringComparison.Ordinal))
            {
                var next = v.IndexOf('$', pos);
                if (next >= 0 && (start < 0 || next < start))
                {
                    start = next - 1;
                    bare = true;
                }
            }
            if (start < 0)
                break;
            var end = v.IndexOf('$', start + 2);
            if (end < 0)
            {
                Malformed(item, v);
                break;
            }
            var raw = v[(start + 2)..end];
            var from = bare ? start + 1 : start;
            item.References.Add(new DialectReference(raw, SplitTop(raw, '/'), from, end + 1 - from));
            item.Constructs.Add(DialectConstruct.VariableReference);
            pos = end + 1;
        }
    }

    // ---------------------------------------------------------------- helpers

    private static void Malformed(DialectItem item, string text)
    {
        item.Constructs.Add(DialectConstruct.Malformed);
        item.Issues.Add(new DialectIssue(DialectConstruct.Malformed, text, item.Line));
    }

    private static DialectOp OpOf(char c) => c switch
    {
        '@' => DialectOp.Edit,
        '+' => DialectOp.CopyPlus,
        '$' => DialectOp.CopyDollar,
        '-' => DialectOp.DeleteMinus,
        '!' => DialectOp.DeleteBang,
        '%' => DialectOp.EditOrCreate,
        '|' => DialectOp.Rename,
        _ => DialectOp.CreateIfAbsent,
    };

    private static DialectConstruct NodeOpConstruct(DialectOp op) => op switch
    {
        DialectOp.Edit => DialectConstruct.NodeEdit,
        DialectOp.CopyPlus => DialectConstruct.NodeCopyPlus,
        DialectOp.CopyDollar => DialectConstruct.NodeCopyDollar,
        DialectOp.DeleteMinus => DialectConstruct.NodeDeleteMinus,
        DialectOp.DeleteBang => DialectConstruct.NodeDeleteBang,
        DialectOp.EditOrCreate => DialectConstruct.NodeEditOrCreate,
        DialectOp.CreateIfAbsent => DialectConstruct.NodeCreateIfAbsent,
        DialectOp.Rename => DialectConstruct.Rename,
        _ => DialectConstruct.NodeAdd,
    };

    private static DialectConstruct ValueOpConstruct(DialectOp op) => op switch
    {
        DialectOp.Edit => DialectConstruct.ValueEdit,
        DialectOp.CopyPlus => DialectConstruct.ValueCopyPlus,
        DialectOp.CopyDollar => DialectConstruct.ValueCopyDollar,
        DialectOp.DeleteMinus => DialectConstruct.ValueDeleteMinus,
        DialectOp.DeleteBang => DialectConstruct.ValueDeleteBang,
        DialectOp.EditOrCreate => DialectConstruct.ValueEditOrCreate,
        DialectOp.CreateIfAbsent => DialectConstruct.ValueCreateIfAbsent,
        DialectOp.Rename => DialectConstruct.Rename,
        _ => DialectConstruct.ValueAdd,
    };

    /// <summary>The index of the <c>]</c> that closes the <c>[</c> at <paramref name="open"/>, or -1.</summary>
    private static int MatchBracket(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] == '[')
                depth++;
            else if (text[i] == ']' && --depth == 0)
                return i;
        }
        return -1;
    }

    /// <summary>Splits at <paramref name="seps"/> outside square brackets.</summary>
    private static List<string> SplitTop(string text, params char[] seps)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '[')
                depth++;
            else if (c == ']' && depth > 0)
                depth--;
            else if (depth == 0 && Array.IndexOf(seps, c) >= 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }
}
