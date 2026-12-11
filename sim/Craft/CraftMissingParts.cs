// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Plan 2293, 2294 and 2296: a craft (a launch, a revert, a contract's craft, a direct start, an orbital spawn) or a save that names parts the install does not hold is refused,
/// as the original game refuses it. The message is the one the editor and the picker show (<c>#PERI_craft_missing_parts_x</c>); <see cref="NamesMissing"/> lists the parts.
/// Nothing is stripped and nothing on disk is touched: a missing part never reaches the flight. Plan 663 stripped such parts and flew without them; that was retired by plans
/// 2286 to 2296, and this class no longer leaves a part out of anything.
/// </summary>
public static class CraftMissingParts
{
    /// <summary>
    /// Plan 2286: the distinct names of the parts of <paramref name="craft"/> that <paramref name="catalogue"/> does not hold, in ordinal order; empty when every part exists.
    /// A craft with any of them is refused by the loads and the launch (the original refuses it too), so nothing is stripped here.
    /// </summary>
    public static IReadOnlyList<string> NamesMissing(CraftDocument craft, PartCatalogue catalogue)
    {
        Guard.ThrowIfNull(craft);
        return NamesMissing(craft.Parts.Select(p => p.GetPartName()), catalogue);
    }

    /// <summary>
    /// Plan 2293: the distinct part names of <paramref name="partNames"/> that <paramref name="catalogue"/> does not hold, in ordinal order (a craft's, or a save's vessels').
    /// </summary>
    public static IReadOnlyList<string> NamesMissing(IEnumerable<string> partNames, PartCatalogue catalogue)
    {
        Guard.ThrowIfNull(partNames);
        Guard.ThrowIfNull(catalogue);
        return partNames
            .Where(name => !catalogue.TryGet(name, out var def) || def is null)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Plan 2293: refuses a craft or a save with a part the install does not hold, as the original game does. Throws <see cref="CraftPartsMissingException"/> naming every
    /// part; nothing happens for an empty list.
    /// </summary>
    public static void ThrowIfMissing(IReadOnlyList<string> missingNames)
    {
        Guard.ThrowIfNull(missingNames);
        if (missingNames.Count > 0)
            throw new CraftPartsMissingException(missingNames);
    }
}

/// <summary>
/// Plan 2293: a craft (a direct flight start) or a save names parts the install does not hold, so it is refused, as the original game refuses it. The message is the one the
/// editor and the picker show (<c>#PERI_craft_missing_parts_x</c>); <see cref="MissingNames"/> is every part, in ordinal order.
/// </summary>
public sealed class CraftPartsMissingException : InvalidOperationException
{
    /// <param name="missingNames">The distinct part names the install does not hold.</param>
    public CraftPartsMissingException(IReadOnlyList<string> missingNames)
        : base(Periapsis.Data.Localization.OwnText.Get("#PERI_craft_missing_parts_x", string.Join(", ", missingNames)))
    {
        MissingNames = missingNames;
    }

    /// <summary>The part names the install does not hold.</summary>
    public IReadOnlyList<string> MissingNames { get; }
}
