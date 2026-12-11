// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Periapsis.Sim.Presentation;
using Txt = Periapsis.Data.Localization.OwnText;

namespace Periapsis.Sim.Career;

/// <summary>What a failed launch check looks at.</summary>
public enum LaunchCheckKind
{
    /// <summary>Plan 2286: parts of the craft that are not installed (the craft cannot be loaded at all).</summary>
    MissingParts,

    /// <summary>The part count against the editor building.</summary>
    Parts,

    /// <summary>The launch mass against the pad or runway.</summary>
    Mass,

    /// <summary>The height against the pad or runway.</summary>
    Height,

    /// <summary>The width against the pad or runway.</summary>
    Width,

    /// <summary>The length against the runway.</summary>
    Length,

    /// <summary>A part that is not researched yet.</summary>
    LockedPart,

    /// <summary>The launch cost against the funds in hand.</summary>
    Funds,
}

/// <summary>
/// One launch check a craft fails (plan 2100): what was checked (<paramref name="Label"/>), what the craft has (<paramref name="CraftValue"/>), what is allowed (<paramref name="Limit"/>) and where the
/// limit comes from (<paramref name="Source"/>, a building at its level, or empty). All text is ready to draw.
/// </summary>
public sealed record LaunchCheckFailure(LaunchCheckKind Kind, string Label, string CraftValue, string Limit, string Source)
{
    /// <summary>One line: "Mass: 52.3 t (limit 2.8 t, the Launch Pad (level 1))".</summary>
    public string Line() => string.IsNullOrEmpty(Source)
        ? Txt.Get("#PERI_lc_line_plain", Label, CraftValue, Limit)
        : Txt.Get("#PERI_lc_line_src", Label, CraftValue, Limit, Source);
}

/// <summary>
/// The launch checks before anything loads (plan 2100): turns the facility violations, the locked parts and the funds into one list of failed checks, each with the craft's value and the limit,
/// so the head can list every one in a window instead of refusing silently after the loading screen. Pure; the session gathers the inputs (<c>DemoFreePlaySession.CheckLaunchForCraftFile</c>).
/// </summary>
public static class LaunchChecks
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The failed checks, in the order parts, mass, size, locked parts, funds (empty: the craft may launch).</summary>
    /// <param name="violations">The facility limits the craft is over (<see cref="FacilityLimitRules.Violations"/>).</param>
    /// <param name="locked">Each part that is not researched, with the title of the node that unlocks it.</param>
    /// <param name="launchCharge">What the launch costs, or null when funds do not apply.</param>
    /// <param name="funds">The funds in hand (read only with a charge).</param>
    /// <param name="missingParts">Plan 2286: the parts the craft names that are not installed (empty when all are); the craft fails the check first.</param>
    public static IReadOnlyList<LaunchCheckFailure> Build(
        IReadOnlyList<FacilityViolation> violations, IReadOnlyList<(string Part, string Node)> locked, double? launchCharge, double funds,
        IReadOnlyList<string>? missingParts = null)
    {
        var list = new List<LaunchCheckFailure>();
        if (missingParts is { Count: > 0 } missing)
            list.Add(new LaunchCheckFailure(LaunchCheckKind.MissingParts, Txt.Get("#PERI_lc_missing"), string.Join(", ", missing), Txt.Get("#PERI_lc_must_be_installed"), ""));
        foreach (var v in violations)
        {
            var source = Txt.Get("#PERI_fl_building", HubFacilityRules.DisplayName(v.Building), v.Level.ToString(Inv));
            var (kind, label, unit) = v.Key switch
            {
                FacilityLimitKeys.MaxParts => (LaunchCheckKind.Parts, Txt.Get("#PERI_lc_parts"), ""),
                FacilityLimitKeys.MaxMassTonnes => (LaunchCheckKind.Mass, Txt.Get("#PERI_lc_mass"), " t"),
                FacilityLimitKeys.MaxHeightMetres => (LaunchCheckKind.Height, Txt.Get("#PERI_lc_height"), " m"),
                FacilityLimitKeys.MaxWidthMetres => (LaunchCheckKind.Width, Txt.Get("#PERI_lc_width"), " m"),
                _ => (LaunchCheckKind.Length, Txt.Get("#PERI_lc_length"), " m"),
            };
            list.Add(new LaunchCheckFailure(kind, label, v.Actual.ToString("0.##", Inv) + unit, v.Limit.ToString("0.##", Inv) + unit, source));
        }
        // Parts, then mass, then size: a stable sort makes the promise hold whatever order the rules produce.
        var ordered = list.OrderBy(f => f.Kind).ToList();
        foreach (var (part, node) in locked)
            ordered.Add(new LaunchCheckFailure(LaunchCheckKind.LockedPart, Txt.Get("#PERI_lc_locked", part), Txt.Get("#PERI_lc_not_researched"), Txt.Get("#PERI_lc_needs", node), ""));
        if (launchCharge is { } charge && charge > funds + 1e-9)
            ordered.Add(new LaunchCheckFailure(LaunchCheckKind.Funds, Txt.Get("#PERI_lc_funds"), CareerFormat.Value(CareerCurrency.Funds, charge),
                Txt.Get("#PERI_lc_in_hand", CareerFormat.Value(CareerCurrency.Funds, funds)), ""));
        return ordered;
    }

    /// <summary>One sentence naming every failure, for the message log.</summary>
    public static string Summary(IReadOnlyList<LaunchCheckFailure> failures) =>
        Txt.Get("#PERI_lc_summary", failures.Count.ToString(Inv), string.Join(" ", failures.Select(f => f.Line())));
}
