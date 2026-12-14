// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Patch.Dialect;

/// <summary>The operator in front of a node or value name (docs/40 §3). <see cref="Add"/> is a plain node or pair with no operator.</summary>
public enum DialectOp
{
    Add,
    Edit,
    CopyPlus,
    CopyDollar,
    DeleteMinus,
    DeleteBang,
    EditOrCreate,
    CreateIfAbsent,
    /// <summary><c>|</c>: rename the containing node (<c>|_ = NewName</c>).</summary>
    Rename,
}

/// <summary>The pass a statement runs in (docs/40 §6). <see cref="Default"/> is a statement with no pass directive.</summary>
public enum DialectPass
{
    Default,
    First,
    Before,
    For,
    After,
    Last,
    Final,
}

/// <summary>What a value statement does with its right-hand side (docs/40 §4).</summary>
public enum DialectAssign
{
    /// <summary><c>key = value</c>.</summary>
    Set,
    Multiply,
    Divide,
    Add,
    Subtract,
    /// <summary><c>^=</c>: regular-expression replace; the value is <c>:pattern:replacement:</c>.</summary>
    RegexReplace,
    /// <summary>
    /// <c>!=</c>: the old value raised to the given power. Plan 2332 slice I pinned it from the realism set's cache: the heat shield patches write
    /// <c>mass = diameter</c>, <c>mass != 2</c>, <c>mass *= density</c>, and the cache holds 0.625^2 x 0.0125 = 0.0048828125 for the 0.625 m shield.
    /// </summary>
    Power,
}

/// <summary>
/// Every construct the census counts (docs/40 §9). <see cref="DialectConstructInfo.IsSupported"/> says whether phase 5 (plan 623) applies it.
/// </summary>
public enum DialectConstruct
{
    // node operators
    NodeAdd,
    NodeEdit,
    NodeCopyPlus,
    NodeCopyDollar,
    NodeDeleteMinus,
    NodeDeleteBang,
    NodeEditOrCreate,
    NodeCreateIfAbsent,
    // value operators
    ValueAdd,
    ValueEdit,
    ValueCopyPlus,
    ValueCopyDollar,
    ValueDeleteMinus,
    ValueDeleteBang,
    ValueEditOrCreate,
    ValueCreateIfAbsent,
    // selectors
    NameExact,
    NameWildcard,
    NameAlternatives,
    NameNegated,
    NodeIndex,
    NodeIndexAll,
    NodePath,
    ValueIndex,
    ValueArrayIndex,
    // :HAS
    HasNode,
    HasNoNode,
    HasValue,
    HasNoValue,
    HasValueWildcard,
    HasNested,
    HasOr,
    HasCompare,
    HasEmpty,
    // :NEEDS
    Needs,
    NeedsNegated,
    NeedsOr,
    NeedsPath,
    NeedsOnValue,
    // passes
    PassDefault,
    PassFirst,
    PassBefore,
    PassFor,
    PassAfter,
    PassLast,
    PassFinal,
    // value arithmetic
    ArithMultiply,
    ArithDivide,
    ArithAdd,
    ArithSubtract,
    RegexReplace,
    ArithPower,
    Rename,
    // references and the rest
    VariableReference,
    HashNode,
    UnknownDirective,
    Malformed,
}

/// <summary>The classification of each <see cref="DialectConstruct"/>.</summary>
public static class DialectConstructInfo
{
    /// <summary>
    /// True for the constructs plan 623 phase 5 applies (tiers 1 to 4 of plan 623 §b, and variable references since plan 660). False for the deferred ones: numeric
    /// <c>:HAS</c> compares, a statement path across levels, an unknown directive, and text that does not parse.
    /// </summary>
    public static bool IsSupported(DialectConstruct construct) => construct switch
    {
        DialectConstruct.UnknownDirective => false,
        DialectConstruct.Malformed => false,
        DialectConstruct.NameNegated => false,
        _ => true,
    };
}

/// <summary>A reason a statement is not fully understood: the construct, the text, and where.</summary>
public sealed class DialectIssue
{
    public DialectIssue(DialectConstruct construct, string text, int line)
    {
        Construct = construct;
        Text = text;
        Line = line;
    }

    public DialectConstruct Construct { get; }
    public string Text { get; }
    public int Line { get; }
}

/// <summary>A <c>NODE[name]</c> name constraint: alternatives separated by <c>|</c>, each possibly with <c>*</c> and <c>?</c> wildcards.</summary>
public sealed class DialectNamePattern
{
    public DialectNamePattern(string raw, IReadOnlyList<string> alternatives, bool negated, bool hasWildcard)
    {
        Raw = raw;
        Alternatives = alternatives;
        Negated = negated;
        HasWildcard = hasWildcard;
    }

    public string Raw { get; }

    /// <summary>The alternatives without a leading <c>!</c>.</summary>
    public IReadOnlyList<string> Alternatives { get; }

    /// <summary>True when the first alternative began with <c>!</c> (every alternative is then excluded).</summary>
    public bool Negated { get; }

    public bool HasWildcard { get; }
}

/// <summary>How a <c>:HAS</c> value clause compares.</summary>
public enum DialectHasCompare
{
    /// <summary>No bracket: the key just exists.</summary>
    Exists,
    Equal,
    Wildcard,
    Greater,
    Less,
}

/// <summary>The kind of a <c>:HAS</c> clause: <c>@NODE</c>, <c>!NODE</c>, <c>#key</c>, <c>~key</c>.</summary>
public enum DialectHasKind
{
    Node,
    NoNode,
    Value,
    NoValue,
}

/// <summary>One clause of a <c>:HAS[...]</c> list.</summary>
public sealed class DialectHasClause
{
    public DialectHasClause(DialectHasKind kind, string name, string? bracket, DialectHasCompare compare, DialectHas? nested)
    {
        Kind = kind;
        Name = name;
        Bracket = bracket;
        Compare = compare;
        Nested = nested;
    }

    public DialectHasKind Kind { get; }
    public string Name { get; }

    /// <summary>The text in the clause's own brackets (a node's name pattern or a value to compare), or null when there are none.</summary>
    public string? Bracket { get; }

    public DialectHasCompare Compare { get; }

    /// <summary>A <c>:HAS[...]</c> that follows this clause (it filters the matched child node).</summary>
    public DialectHas? Nested { get; }
}

/// <summary>A <c>:HAS[...]</c> condition: alternatives (<c>|</c>), each an and-list of clauses (<c>,</c> or <c>&amp;</c>).</summary>
public sealed class DialectHas
{
    public DialectHas(string raw, IReadOnlyList<IReadOnlyList<DialectHasClause>> alternatives)
    {
        Raw = raw;
        Alternatives = alternatives;
    }

    public string Raw { get; }
    public IReadOnlyList<IReadOnlyList<DialectHasClause>> Alternatives { get; }
}

/// <summary>One term of a <c>:NEEDS[...]</c> list.</summary>
public readonly record struct DialectNeedsTerm(string Name, bool Negated);

/// <summary>
/// A <c>:NEEDS[...]</c> condition (plan 2164): groups joined by <c>,</c> or <c>&amp;</c> (all must hold), each group the terms joined by <c>|</c> (one must hold).
/// <c>A|B&amp;!C</c> is two groups, <c>A|B</c> and <c>!C</c>. <c>Alternatives</c> is the list of groups.
/// </summary>
public sealed class DialectNeeds
{
    public DialectNeeds(string raw, IReadOnlyList<IReadOnlyList<DialectNeedsTerm>> alternatives)
    {
        Raw = raw;
        Alternatives = alternatives;
    }

    public string Raw { get; }
    public IReadOnlyList<IReadOnlyList<DialectNeedsTerm>> Alternatives { get; }
}

/// <summary>A <c>#$...$</c> reference found in a value.</summary>
public sealed class DialectReference
{
    public DialectReference(string raw, IReadOnlyList<string> path, int start = 0, int length = 0)
    {
        Raw = raw;
        Path = path;
        Start = start;
        Length = length;
    }

    /// <summary>Where the reference's text (<c>#$path$</c>, or <c>$path$</c> after the first of a value that starts with <c>#</c>) begins in the value (plan 2164).</summary>
    public int Start { get; }

    /// <summary>How many characters of the value the reference's text takes, delimiters included (plan 2164).</summary>
    public int Length { get; }

    /// <summary>The text between <c>#$</c> and <c>$</c>.</summary>
    public string Raw { get; }

    /// <summary>The <c>/</c>-separated steps (<c>..</c>, <c>NODE[name]</c>, a key).</summary>
    public IReadOnlyList<string> Path { get; }
}

/// <summary>One step of a statement's selector: <c>TYPE[name],index:HAS[...]</c>.</summary>
public sealed class DialectSelector
{
    public DialectSelector(string type, DialectNamePattern? name, int? index, bool indexAll, DialectHas? has)
    {
        Type = type;
        Name = name;
        Index = index;
        IndexAll = indexAll;
        Has = has;
    }

    public string Type { get; }
    public DialectNamePattern? Name { get; }

    /// <summary>The <c>,N</c> after the name (zero based; negative counts from the end), or null.</summary>
    public int? Index { get; }

    /// <summary>True for <c>,*</c>.</summary>
    public bool IndexAll { get; }

    public DialectHas? Has { get; }
}

/// <summary>Fields common to a node statement and a value statement.</summary>
public abstract class DialectItem
{
    public DialectOp Op { get; internal set; }
    public int Line { get; internal set; }

    /// <summary>The <c>:NEEDS</c> condition, or null.</summary>
    public DialectNeeds? Needs { get; internal set; }

    public DialectPass Pass { get; internal set; }

    /// <summary>The mod names in the pass directive's brackets (<c>:FOR[A]</c>), or empty.</summary>
    public IReadOnlyList<string> PassMods { get; internal set; } = Array.Empty<string>();

    /// <summary>The constructs this statement uses itself (not those of its children), with repeats.</summary>
    public List<DialectConstruct> Constructs { get; } = new();

    /// <summary>Everything about this statement that is unsupported or does not parse (not its children's).</summary>
    public List<DialectIssue> Issues { get; } = new();
}

/// <summary>A node statement: <c>@PART[name]:HAS[...]:NEEDS[...]:FOR[...] { ... }</c>, or a plain node inside a patch body.</summary>
public sealed class DialectNode : DialectItem
{
    public string Header { get; internal set; } = "";

    /// <summary>True for a <c>#path { }</c> node: copy the node the path names into the node being edited (plan 1442).</summary>
    public bool IsHashCopy { get; internal set; }

    /// <summary>For a hash copy: the path starts at a top-level node (<c>#@TYPE[name]/...</c>) instead of at the node being edited (<c>#/A/B</c>).</summary>
    public bool HashAbsolute { get; internal set; }

    /// <summary>One selector per <c>/</c> step; the last one is the node the operator acts on.</summary>
    public List<DialectSelector> Path { get; } = new();

    public DialectSelector Target => Path[^1];

    /// <summary>The body in document order: nested node statements and value statements.</summary>
    public List<DialectItem> Children { get; } = new();
}

/// <summary>A value statement: <c>@key,1[2] *= 2</c>, <c>%key = x</c>, <c>-key</c>, <c>key = x</c>.</summary>
public sealed class DialectValue : DialectItem
{
    public string RawKey { get; internal set; } = "";
    public string Name { get; internal set; } = "";
    public string Value { get; internal set; } = "";
    public DialectAssign Assign { get; internal set; }

    /// <summary>The <c>,N</c> after the key (which duplicate), or null; <see cref="IndexAll"/> for <c>,*</c>.</summary>
    public int? Index { get; internal set; }

    public bool IndexAll { get; internal set; }

    /// <summary>The text of a <c>[N]</c> or <c>[N,separator]</c> after the key (an element of a delimited list), or null.</summary>
    public string? ArrayIndex { get; internal set; }

    /// <summary>For <see cref="DialectAssign.RegexReplace"/>: the pattern and replacement of <c>:pattern:replacement:</c>.</summary>
    public string? RegexPattern { get; internal set; }

    public string? RegexReplacement { get; internal set; }

    public List<DialectReference> References { get; } = new();

    /// <summary>
    /// Plan 2332 slice I: the value is a template that starts with '#' and text ('#Lunar-rated Heat Shield ($heatShieldDiameter$m)'): its bare '$path$'
    /// words are <see cref="References"/> and the '#' is not written.
    /// </summary>
    public bool TextTemplate { get; internal set; }
}

/// <summary>The statements of one file, in document order.</summary>
public sealed class DialectFile
{
    public DialectFile(string source, IReadOnlyList<DialectNode> statements, int plainTopLevelNodes)
    {
        Source = source;
        Statements = statements;
        PlainTopLevelNodes = plainTopLevelNodes;
    }

    public string Source { get; }

    /// <summary>The top-level nodes that carry an operator or a directive.</summary>
    public IReadOnlyList<DialectNode> Statements { get; }

    /// <summary>The top-level nodes with neither (a plain <c>PART</c>), which are not statements.</summary>
    public int PlainTopLevelNodes { get; }
}
