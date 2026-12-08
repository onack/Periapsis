// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Parts;

/// <summary>
/// Plan 514: the key of a part's extent box in the table the ground, the inertia and the collision spheres read. The plain part key holds the box of the default variant; a variant that
/// shows or hides objects has its own box under <c>key#variant</c>. Plan 679: a part whose B9 subtypes hide other objects than the default's has the box of those objects under the same key
/// plus <c>~b9=hidden,objects</c> (<see cref="B9KeyOf"/>).
/// </summary>
public static class PartExtentKey
{
    /// <summary>Plan 2168: the marker a part drawn at another size than stock carries at the end of its B9 key (<see cref="WithSize"/>); <see cref="ScaledPartTable{T}"/> reads the ratio after it.</summary>
    public const string SizeMarker = "sz=";

    /// <summary>
    /// Plan 2168: <paramref name="b9Key"/> with the size ratio of a part a DLL module rescaled (TweakScale) added, so a table wrapped in <see cref="ScaledPartTable{T}"/> answers with
    /// the part's box and hull at that size. A ratio of 1 (stock) leaves the key as it is.
    /// </summary>
    public static string? WithSize(string? b9Key, double ratio)
    {
        if (Math.Abs(ratio - 1.0) < 1e-9)
            return b9Key;
        var size = SizeMarker + ratio.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        return b9Key is null ? size : b9Key + "|" + size;
    }

    /// <summary>The key of the box of <paramref name="partKey"/> for a saved variant name (null or empty: the plain key).</summary>
    public static string Of(string partKey, string? variant) =>
        string.IsNullOrWhiteSpace(variant) ? partKey : partKey.Replace('.', '_') + "#" + variant.Trim();

    /// <summary>The key for a variant and a B9 key (<see cref="B9KeyOf"/>; null: the key without one).</summary>
    public static string Of(string partKey, string? variant, string? b9Key) =>
        b9Key is null ? Of(partKey, variant) : Of(partKey, variant) + "~" + b9Key;

    /// <summary>
    /// The B9 part of a key (plan 679): the model objects the part's bound subtypes hide, sorted, <c>.</c> and <c>/</c> in a name written <c>_</c> (so it survives being the last segment of a
    /// drag cube url). The same set always gives the same text.
    /// </summary>
    public static string B9KeyOf(IEnumerable<string> hiddenObjects)
    {
        var names = hiddenObjects.Select(n => n.Trim().Replace('.', '_').Replace('/', '_')).ToList();
        names.Sort(StringComparer.Ordinal);
        return "b9=" + string.Join(",", names);
    }

    /// <summary>
    /// Plan 2194: the drag cubes a part flies. A part drawn at another size than stock (its B9 key carries <see cref="SizeMarker"/>) takes the entry of its
    /// size (<c>name~b9…|sz=…</c>, which <see cref="ScaledPartTable{T}"/> answers scaled); any other part takes the plain entry, as before.
    /// </summary>
    public static bool TryGetDragCubes<T>(IReadOnlyDictionary<string, T> table, string partName, string? b9Key, out T cubes)
    {
        if (b9Key is not null && b9Key.Contains(SizeMarker, StringComparison.Ordinal) && table.TryGetValue(partName + "~" + b9Key, out cubes!))
            return true;
        return table.TryGetValue(partName, out cubes!);
    }

    /// <summary>The box of a part for its variant: the variant's own when the table has one, else the part's plain box.</summary>
    public static bool TryGet<T>(IReadOnlyDictionary<string, T> table, string partKey, string? variant, out T cube)
    {
        if (!string.IsNullOrWhiteSpace(variant) && table.TryGetValue(Of(partKey, variant), out cube!))
            return true;
        return table.TryGetValue(partKey, out cube!);
    }

    /// <summary>The box of a part for its variant and its B9 subtypes' hidden objects (plan 679): the most specific entry the table has (variant and B9, B9 alone), else <see cref="TryGet{T}(IReadOnlyDictionary{string, T}, string, string?, out T)"/>.</summary>
    public static bool TryGet<T>(IReadOnlyDictionary<string, T> table, string partKey, string? variant, string? b9Key, out T cube)
    {
        if (b9Key is not null)
        {
            if (!string.IsNullOrWhiteSpace(variant) && table.TryGetValue(Of(partKey, variant, b9Key), out cube!))
                return true;
            if (table.TryGetValue(Of(partKey, null, b9Key), out cube!))
                return true;
        }
        return TryGet(table, partKey, variant, out cube);
    }
}
