// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Text;
using Periapsis.Sim.Science;

namespace Periapsis.Sim.Presentation;

/// <summary>Which rows of the archive to show (plan 406). A null member does not filter.</summary>
/// <param name="Body">Only this body.</param>
/// <param name="Situation">Only this situation.</param>
/// <param name="ExperimentId">Only this experiment.</param>
/// <param name="Biome">Only this biome key.</param>
/// <param name="OnlyRemaining">Only subjects that still have something to earn.</param>
public sealed record ScienceArchiveFilter(string? Body = null, ScienceSituation? Situation = null, string? ExperimentId = null, string? Biome = null, bool OnlyRemaining = false)
{
    /// <summary>No filter.</summary>
    public static readonly ScienceArchiveFilter All = new();
}

/// <summary>One subject in the archive (plan 406): where it is, what was earned and what is left.</summary>
/// <param name="SubjectId">The subject id.</param>
/// <param name="Body">The body.</param>
/// <param name="Situation">The situation.</param>
/// <param name="Biome">The biome key (empty when the subject carries none).</param>
/// <param name="ExperimentId">The experiment id.</param>
/// <param name="Experiment">The experiment's title.</param>
/// <param name="Earned">Science earned from it so far.</param>
/// <param name="Cap">The most it can yield (<c>scienceCap x multiplier</c>).</param>
/// <param name="ResultText">The result text for the subject, or empty.</param>
public sealed record ScienceArchiveRow(string SubjectId, string Body, ScienceSituation Situation, string Biome, string ExperimentId, string Experiment, double Earned, double Cap, string ResultText)
{
    /// <summary>What is left to earn.</summary>
    public double Remaining => System.Math.Max(0.0, Cap - Earned);

    /// <summary>The fraction of the cap earned, 0 to 1.</summary>
    public double Fraction => Cap > 0.0 ? System.Math.Clamp(Earned / Cap, 0.0, 1.0) : 1.0;

    /// <summary>The biome as words ("Launch Pad" for <c>LaunchPad</c>), or an empty text.</summary>
    public string BiomeWords => ScienceArchiveModel.BiomeWords(Biome);
}

/// <summary>
/// The R&amp;D archive as the hub shows it (plan 406): every subject the game has met, grouped by body, then situation, biome and experiment, with what was collected and what remains, a filter and totals.
/// Built by <see cref="DemoFreePlaySession.BuildScienceArchive"/>; the head only draws it.
/// </summary>
public sealed class ScienceArchiveModel
{
    public ScienceArchiveModel(bool enabled, double balance, IReadOnlyList<ScienceArchiveRow> rows, IReadOnlyList<ScienceArchiveRow> allRows)
    {
        Enabled = enabled;
        Balance = balance;
        Rows = rows;
        AllRows = allRows;
    }

    /// <summary>False in sandbox: the archive is hidden and nothing is earned.</summary>
    public bool Enabled { get; }

    /// <summary>The science points in hand.</summary>
    public double Balance { get; }

    /// <summary>The rows after the filter, in order: body, situation, biome, experiment.</summary>
    public IReadOnlyList<ScienceArchiveRow> Rows { get; }

    /// <summary>Every row (the filter's choices come from these).</summary>
    public IReadOnlyList<ScienceArchiveRow> AllRows { get; }

    /// <summary>Science earned over the filtered rows.</summary>
    public double TotalEarned => Rows.Sum(r => r.Earned);

    /// <summary>Science left to earn over the filtered rows.</summary>
    public double TotalRemaining => Rows.Sum(r => r.Remaining);

    /// <summary>The bodies that have a row, in order.</summary>
    public IReadOnlyList<string> Bodies => AllRows.Select(r => r.Body).Distinct(StringComparer.Ordinal).OrderBy(b => b, StringComparer.Ordinal).ToList();

    /// <summary>The situations that have a row, in the situation order.</summary>
    public IReadOnlyList<ScienceSituation> Situations => AllRows.Select(r => r.Situation).Distinct().OrderBy(s => (int)s).ToList();

    /// <summary>The experiments that have a row (id, title), by title.</summary>
    public IReadOnlyList<(string Id, string Title)> Experiments => AllRows.Select(r => (r.ExperimentId, r.Experiment)).Distinct().OrderBy(e => e.Experiment, StringComparer.Ordinal).ToList();

    /// <summary>The headline: the balance and the totals.</summary>
    public string Header
    {
        get
        {
            if (!Enabled)
                return Periapsis.Data.Localization.OwnText.Get("#PERI_l4_sa_sandbox");
            var inv = CultureInfo.InvariantCulture;
            return Periapsis.Data.Localization.OwnText.Get(Rows.Count == 1 ? "#PERI_l4_sa_header_one" : "#PERI_l4_sa_header_n", Balance.ToString("0.##", inv), Rows.Count.ToString(inv),
                TotalEarned.ToString("0.##", inv), TotalRemaining.ToString("0.##", inv));
        }
    }

    /// <summary>
    /// Plan 2353: the body's name as the player reads it (a planet pack's display name). The filter's values stay the internal names; only the text uses this.
    /// </summary>
    public Func<string, string>? ShownBodyName { get; init; }

    /// <summary>Plan 2353: the shown name of an internal body name (unchanged when unmapped).</summary>
    public string BodyText(string body) => ShownBodyName?.Invoke(body) ?? body;

    /// <summary>The line for the group a row starts: its body (shown name) and situation.</summary>
    public string GroupTitle(ScienceArchiveRow row) => BodyText(row.Body) + ", " + row.Situation.Words();

    /// <summary>A row as one line: "Biome: Experiment  earned of cap (percent)".</summary>
    public static string RowText(ScienceArchiveRow row)
    {
        var inv = CultureInfo.InvariantCulture;
        var where = row.Biome.Length > 0 ? row.BiomeWords + ": " : "";
        return where + row.Experiment + "  " + Periapsis.Data.Localization.OwnText.Get("#PERI_l4_sa_earned", row.Earned.ToString("0.##", inv), row.Cap.ToString("0.##", inv), (row.Fraction * 100.0).ToString("0", inv));
    }

    /// <summary>Inserts a space before each capital that follows a lower-case letter: <c>LaunchPad</c> reads "Launch Pad".</summary>
    public static string BiomeWords(string key)
    {
        if (string.IsNullOrEmpty(key))
            return "";
        var text = new StringBuilder(key.Length + 4);
        for (var i = 0; i < key.Length; i++)
        {
            if (i > 0 && char.IsUpper(key[i]) && char.IsLower(key[i - 1]))
                text.Append(' ');
            text.Append(key[i]);
        }
        return text.ToString();
    }

    /// <summary>Applies a filter to every row and sorts: body, situation, biome, experiment title.</summary>
    public static IReadOnlyList<ScienceArchiveRow> Apply(IEnumerable<ScienceArchiveRow> rows, ScienceArchiveFilter filter) =>
        rows.Where(r => (filter.Body is null || r.Body == filter.Body)
                && (filter.Situation is null || r.Situation == filter.Situation)
                && (filter.ExperimentId is null || r.ExperimentId == filter.ExperimentId)
                && (filter.Biome is null || r.Biome == filter.Biome)
                && (!filter.OnlyRemaining || r.Remaining > 1e-9))
            .OrderBy(r => r.Body, StringComparer.Ordinal)
            .ThenBy(r => (int)r.Situation)
            .ThenBy(r => r.Biome, StringComparer.Ordinal)
            .ThenBy(r => r.Experiment, StringComparer.Ordinal)
            .ToList();
}

public sealed partial class DemoFreePlaySession
{
    /// <summary>
    /// The R&amp;D archive (plan 406): the ledger's subjects with their caps and result texts, filtered. In sandbox the model is disabled and has no rows. The cap of a subject is
    /// <c>scienceCap x multiplier</c> from the data; a subject whose experiment is not in the catalogue is listed with its earned amount as its cap.
    /// </summary>
    public ScienceArchiveModel BuildScienceArchive(ScienceArchiveFilter? filter = null)
    {
        if (RealScienceLedger is not { Enabled: true } ledger)
            return new ScienceArchiveModel(false, 0.0, Array.Empty<ScienceArchiveRow>(), Array.Empty<ScienceArchiveRow>());
        var all = new List<ScienceArchiveRow>();
        foreach (var r in ledger.Subjects)
        {
            var value = ResolveScienceSubject(r.ExperimentId, r.BodyName, r.Situation);
            var def = ScienceExperiments?.Find(r.ExperimentId);
            var text = def is null ? "" : ScienceResultText.Pick(def, new ScienceSubject(r.ExperimentId, r.BodyName, r.Situation, r.Biome.Length > 0 ? r.Biome : null)) is { } key ? ScienceText(key, "") : "";
            all.Add(new ScienceArchiveRow(r.Id, r.BodyName, r.Situation, r.Biome, r.ExperimentId, value?.Title ?? r.ExperimentId, r.Earned, value?.Cap ?? r.Earned, text));
        }
        return new ScienceArchiveModel(true, ledger.Balance, ScienceArchiveModel.Apply(all, filter ?? ScienceArchiveFilter.All), all) { ShownBodyName = ShownBody };
    }
}
