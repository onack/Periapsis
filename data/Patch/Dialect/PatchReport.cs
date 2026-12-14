// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;

namespace Periapsis.Data.Patch.Dialect;

/// <summary>One patch statement, or part of one, that was not applied, with where it is and why (plan 660).</summary>
public sealed class PatchSkip
{
    public PatchSkip(string file, int line, string reason, string text, bool unexplained)
    {
        File = file;
        Line = line;
        Reason = reason;
        Text = text;
        Unexplained = unexplained;
    }

    /// <summary><c>GameData</c>-relative path of the cfg file that holds the statement.</summary>
    public string File { get; }

    public int Line { get; }

    /// <summary><c>Unsupported:&lt;construct&gt;</c> (docs/40 §8), <c>NotApplied:&lt;what&gt;</c> (a supported construct whose operands could not be used), or <c>Error:&lt;type&gt;</c>.</summary>
    public string Reason { get; }

    public string Text { get; }

    /// <summary>True for <c>Error:</c> (an exception the applier did not expect): the only skips the corpus acceptance counts as unexplained.</summary>
    public bool Unexplained { get; }

    public override string ToString() => $"{File}:{Line} {Reason} {Text}";
}

/// <summary>What <see cref="PatchApplier"/> did to a config database (plan 660).</summary>
public sealed class PatchReport
{
    /// <summary>The report of a database that holds no patch statement.</summary>
    public static readonly PatchReport Empty = new();

    /// <summary>Top-level statements (nodes with an operator or a directive) in all files.</summary>
    public int Statements { get; internal set; }

    /// <summary>Statements whose <c>:NEEDS</c> (or pass mod) was not satisfied: not applicable, not a skip.</summary>
    public int GateClosed { get; internal set; }

    /// <summary>Statements that ran (gate open, header understood).</summary>
    public int Executed { get; internal set; }

    /// <summary>Executed statements that matched no node (edit, delete, copy), listed in <see cref="ZeroMatchList"/>.</summary>
    public int ZeroMatch { get; internal set; }

    /// <summary>Top-level statements not run because their own header uses an unsupported construct.</summary>
    public int StatementsSkipped { get; internal set; }

    /// <summary>Nodes and values inside executed statements that were not applied (each is in <see cref="Skips"/>).</summary>
    public int ItemsSkipped { get; internal set; }

    /// <summary>Top-level nodes edited, deleted, copied or created.</summary>
    public int NodesChanged { get; internal set; }

    /// <summary>Plain nodes and values that carried <c>:NEEDS</c> and were kept (gate open) or dropped (gate closed).</summary>
    public int PlainNeedsKept { get; internal set; }

    public int PlainNeedsDropped { get; internal set; }

    public double ElapsedMs { get; internal set; }

    /// <summary>Plan 2332 slice M: applications of edit bodies made by <c>MM_PATCH_LOOP</c>, summed over every target (a statement with no loop adds nothing).</summary>
    public int LoopRounds { get; internal set; }

    /// <summary>Plan 2332 slice M: one line per loop that stopped at the round cap (<c>file:line header on name</c>).</summary>
    public List<string> LoopCapped { get; } = new();

    public List<PatchSkip> Skips { get; } = new();

    public List<string> ZeroMatchList { get; } = new();

    /// <summary>Plan 1649: the deletions and key changes a mod's <see cref="Periapsis.Data.Mods.PatchGuard"/> held back, one line each (<c>file:line PART[name] what</c>).</summary>
    public List<string> Guarded { get; } = new();

    /// <summary>Executed statements by pass name (<c>Default</c>, <c>FOR</c>, ...).</summary>
    public Dictionary<string, int> ByPass { get; } = new(StringComparer.Ordinal);

    /// <summary>The mod names a <c>:NEEDS</c> was tested against: <c>GameData</c> folders, DLL file names, <c>:FOR</c> names (lower case, no spaces).</summary>
    public IReadOnlyList<string> ModsPresent { get; internal set; } = Array.Empty<string>();

    public int UnexplainedSkips => Skips.Count(s => s.Unexplained);

    /// <summary>The skips grouped by reason, largest first.</summary>
    public IEnumerable<KeyValuePair<string, int>> SkipsByReason() =>
        Skips.GroupBy(s => s.Reason).Select(g => new KeyValuePair<string, int>(g.Key, g.Count())).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal);

    /// <summary>One line for a boot log.</summary>
    public string Summary() =>
        $"{Statements} patch statements: {Executed} applied ({ZeroMatch} matched nothing), {GateClosed} gated off by :NEEDS, {StatementsSkipped} skipped; {ItemsSkipped} inner items skipped; {NodesChanged} nodes changed; {ElapsedMs:0.0} ms";

    public string ToText(int maxSkips = 50)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Summary());
        sb.AppendLine("mods present: " + string.Join(", ", ModsPresent));
        sb.AppendLine("by pass: " + string.Join(", ", ByPass.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} {p.Value}")));
        sb.AppendLine("skips by reason: " + string.Join(", ", SkipsByReason().Select(p => $"{p.Key} {p.Value}")));
        if (LoopRounds > 0 || LoopCapped.Count > 0)
            sb.AppendLine($"MM_PATCH_LOOP: {LoopRounds} rounds, {LoopCapped.Count} capped");
        foreach (var skip in Skips.Take(maxSkips))
            sb.AppendLine("  skip " + skip);
        if (Skips.Count > maxSkips)
            sb.AppendLine($"  ... {Skips.Count - maxSkips} more");
        return sb.ToString();
    }
}
