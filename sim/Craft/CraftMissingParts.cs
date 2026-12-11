// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Craft;

/// <summary>
/// What <see cref="CraftMissingParts.Strip(CraftDocument, Func{string, bool}, out MissingPartsReport)"/> left out of a craft (plan 663).
/// </summary>
/// <param name="MissingNames">The distinct names of the parts that are not in the catalogue, in ordinal order.</param>
/// <param name="MissingInstances">How many placed parts those names stand for.</param>
/// <param name="RemainingParts">Parts left in the craft.</param>
/// <param name="ReattachedParts">Parts that hung on a missing part and were joined to the nearest part above it that is left (the new root, when the root itself was missing).</param>
/// <param name="RootMissing">True when the craft's first part was missing: the largest piece left became the root.</param>
public sealed record MissingPartsReport(
    IReadOnlyList<string> MissingNames,
    int MissingInstances,
    int RemainingParts,
    int ReattachedParts,
    bool RootMissing)
{
    /// <summary>Nothing missing.</summary>
    public static readonly MissingPartsReport None = new(Array.Empty<string>(), 0, 0, 0, false);

    /// <summary>True when at least one part was left out.</summary>
    public bool Any => MissingInstances > 0;

    /// <summary>The line the player is told: which parts are not installed, how many were left out, what happened to the ones attached to them.</summary>
    public string Notice
    {
        get
        {
            if (!Any)
                return "";
            var names = MissingNames.Count <= 6
                ? string.Join(", ", MissingNames)
                : string.Join(", ", MissingNames.Take(6)) + $" and {MissingNames.Count - 6} more";
            var text = MissingInstances == 1
                ? $"1 part is not installed and was left out: {names}."
                : $"{MissingInstances} parts are not installed and were left out: {names}.";
            if (RemainingParts == 0)
                return text + " Nothing is left of the craft.";
            if (RootMissing)
                text += " The root part was among them, so the largest piece left became the root.";
            if (ReattachedParts > 0)
                text += ReattachedParts == 1
                    ? " 1 part that hung on a missing part was joined to the part above."
                    : $" {ReattachedParts} parts that hung on missing parts were joined to the part above.";
            return text;
        }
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

/// <summary>
/// Plan 2293: a launch, a direct start and a save that names a part the catalogue does not hold are refused (<see cref="CraftPartsMissingException"/>); only the revert
/// to a launch and the contract craft still strip, and what is left after a refusal needs no strip. Stripping (plan 663, owner answer 4
/// of plan 623). Unsupported behaviour never stops a load. The original game refuses to load such a craft, so there is no original behaviour to follow for the parts that hung on
/// a missing one: <b>[H]</b> they stay and are joined to the nearest part above that is left (the craft stays one connected tree, which staging, the editor draft and the joint
/// graph all need), the editor then shows them as surface mounts and says so. When the root itself is missing the largest piece left becomes the root. Nothing here edits the file
/// on disk: the stripped document is what the editor, the launch and the flight state are built from.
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

    /// <summary>Strips the parts <paramref name="catalogue"/> does not hold.</summary>
    public static CraftDocument Strip(CraftDocument craft, PartCatalogue catalogue, out MissingPartsReport report) =>
        Strip(craft, name => catalogue.TryGet(name, out var def) && def is not null, out report);

    /// <summary>Strips the parts <paramref name="byName"/> does not hold (keys are part names with dots written as underscores).</summary>
    public static CraftDocument Strip(CraftDocument craft, IReadOnlyDictionary<string, PartDefinition> byName, out MissingPartsReport report) =>
        Strip(craft, name => byName.ContainsKey(name.Replace('.', '_')), out report);

    /// <summary>
    /// The craft without the parts <paramref name="isInstalled"/> rejects (it is given <see cref="CraftPart.GetPartName"/>). Returns <paramref name="craft"/> itself, unchanged, when
    /// nothing is missing. The references other parts keep to a missing one (<c>link</c>, <c>attN</c>, <c>srfN</c>, <c>sym</c>) are removed; the parts that hung on it are joined to
    /// the nearest part above that is left.
    /// </summary>
    public static CraftDocument Strip(CraftDocument craft, Func<string, bool> isInstalled, out MissingPartsReport report)
    {
        Guard.ThrowIfNull(craft);
        Guard.ThrowIfNull(isInstalled);
        var parts = craft.Parts;
        var missing = new bool[parts.Count];
        var any = false;
        for (var i = 0; i < parts.Count; i++)
        {
            if (!isInstalled(parts[i].GetPartName()))
            {
                missing[i] = true;
                any = true;
            }
        }
        if (!any)
        {
            report = MissingPartsReport.None;
            return craft;
        }

        var indexByValue = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
            indexByValue.TryAdd(parts[i].PartValue, i);
        var known = new HashSet<string>(indexByValue.Keys, StringComparer.Ordinal);
        var hasLinks = parts.Any(p => p.Links.Count > 0);
        var parent = EditorAssemblyDraftCraftLoader.BuildParentMap(craft, indexByValue, known);

        var names = new SortedSet<string>(StringComparer.Ordinal);
        var instances = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            if (!missing[i])
                continue;
            names.Add(parts[i].GetPartName());
            instances++;
        }

        // The nearest part above i that is left, or -1 when every ancestor is missing (or i is a top).
        int Survivor(int i)
        {
            var guard = 0;
            while (parent.TryGetValue(i, out var p) && guard++ <= parts.Count)
            {
                if (!missing[p])
                    return p;
                i = p;
            }
            return -1;
        }

        var newParent = new Dictionary<int, int>(); // kept part -> its new parent, only where it changed
        var rootMissing = missing[0];
        var rootIndex = 0;
        if (rootMissing)
        {
            // The tops left: kept parts with no kept ancestor. The one with the most parts under it becomes the root; the others hang on it.
            var children = new Dictionary<int, List<int>>();
            foreach (var (child, par) in parent)
            {
                if (!children.TryGetValue(par, out var list))
                    children[par] = list = new List<int>();
                list.Add(child);
            }
            int Size(int i, int depth)
            {
                if (depth > parts.Count)
                    return 0;
                var n = missing[i] ? 0 : 1;
                if (children.TryGetValue(i, out var kids))
                    foreach (var k in kids)
                        n += Size(k, depth + 1);
                return n;
            }
            var tops = new List<int>();
            for (var i = 1; i < parts.Count; i++)
                if (!missing[i] && Survivor(i) < 0)
                    tops.Add(i);
            if (tops.Count == 0)
            {
                report = new MissingPartsReport(names.ToList(), instances, 0, 0, true);
                return new CraftDocument(craft.HeaderPairs, Array.Empty<CraftPart>());
            }
            rootIndex = tops.OrderByDescending(t => Size(t, 0)).ThenBy(t => t).First();
            foreach (var t in tops)
                if (t != rootIndex)
                    newParent[t] = rootIndex;
        }

        for (var i = 0; i < parts.Count; i++)
        {
            if (missing[i] || i == rootIndex || newParent.ContainsKey(i))
                continue;
            if (parent.TryGetValue(i, out var p) && missing[p] && Survivor(i) is var s && s >= 0)
                newParent[i] = s;
        }

        // The links a kept part gains: the parts that were joined to it.
        var adopted = new Dictionary<int, List<int>>();
        foreach (var (child, par) in newParent)
        {
            if (!adopted.TryGetValue(par, out var list))
                adopted[par] = list = new List<int>();
            list.Add(child);
        }

        bool PointsAtMissing(string rawOther)
        {
            if (string.IsNullOrWhiteSpace(rawOther))
                return false;
            return indexByValue.TryGetValue(CraftAssembly.OtherInstanceId(rawOther.Trim(), known), out var j) && missing[j];
        }

        var kept = new List<CraftPart>(parts.Count - instances);
        var order = Enumerable.Range(0, parts.Count).Where(i => !missing[i]).ToList();
        if (rootMissing)
        {
            order.Remove(rootIndex);
            order.Insert(0, rootIndex);
        }
        foreach (var i in order)
        {
            var part = parts[i];
            var elements = new List<ConfigElement>(part.Elements.Count + 2);
            var lastLinkAt = -1;
            foreach (var element in part.Elements)
            {
                if (element is ConfigPair pair)
                {
                    var value = pair.Value;
                    var drop = pair.Key switch
                    {
                        "link" or "sym" => PointsAtMissing(value),
                        "attN" or "srfN" => value.IndexOf(',') is var comma && comma > 0 && PointsAtMissing(value.Substring(comma + 1)),
                        _ => false,
                    };
                    if (drop)
                        continue;
                    elements.Add(element);
                    if (pair.Key == "link")
                        lastLinkAt = elements.Count - 1;
                    continue;
                }
                elements.Add(element);
            }

            if (adopted.TryGetValue(i, out var joined) && hasLinks)
            {
                var at = lastLinkAt >= 0 ? lastLinkAt + 1 : FirstNodeIndex(elements);
                foreach (var child in joined.OrderBy(c => c))
                    elements.Insert(at++, new ConfigPair("link", parts[child].PartValue));
            }
            if (newParent.TryGetValue(i, out var newPar) && !hasLinks)
            {
                // A document with no link values finds a part's parent in its attach entries: the part now mounts on the one above.
                elements.RemoveAll(e => e is ConfigPair { Key: "srfN" or "attm" });
                elements.Insert(FirstNodeIndex(elements), new ConfigPair("srfN", "srfAttach," + parts[newPar].PartValue));
                elements.Insert(FirstNodeIndex(elements), new ConfigPair("attm", "1"));
            }

            var pairs = elements.OfType<ConfigPair>().ToList();
            var nodes = elements.OfType<ConfigNode>().ToList();
            kept.Add(new CraftPart(part.PartValue, pairs, nodes, elements));
        }

        report = new MissingPartsReport(names.ToList(), instances, kept.Count, newParent.Count, rootMissing);
        return new CraftDocument(craft.HeaderPairs, kept);
    }

    /// <summary>
    /// The saved-vessel counterpart of <see cref="Strip(CraftDocument, Func{string, bool}, out MissingPartsReport)"/>: the part records of a loaded save without the parts
    /// <paramref name="isInstalled"/> rejects (it is given <see cref="CraftAssemblyPart.PartName"/>). The parts that hung on a missing one are joined to the nearest part above that is
    /// left (or the largest piece left becomes the root when the root was missing, and moves to index 0); links and fuel-line and strut targets that name a removed part are cleared.
    /// Returns <paramref name="parts"/> itself when nothing is missing. <paramref name="removed"/> holds the records that were left out, for the resources they carried.
    /// </summary>
    public static IReadOnlyList<CraftAssemblyPart> StripAssembly(
        IReadOnlyList<CraftAssemblyPart> parts,
        Func<string, bool> isInstalled,
        out MissingPartsReport report,
        out IReadOnlyList<CraftAssemblyPart> removed)
    {
        Guard.ThrowIfNull(parts);
        Guard.ThrowIfNull(isInstalled);
        var missing = new bool[parts.Count];
        var any = false;
        for (var i = 0; i < parts.Count; i++)
        {
            if (!isInstalled(parts[i].PartName))
            {
                missing[i] = true;
                any = true;
            }
        }
        if (!any)
        {
            report = MissingPartsReport.None;
            removed = Array.Empty<CraftAssemblyPart>();
            return parts;
        }

        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
            indexById.TryAdd(parts[i].PartInstanceId, i);
        int ParentOf(int i) => parts[i].ParentInstanceId is { } id && indexById.TryGetValue(id, out var p) ? p : -1;
        int Survivor(int i)
        {
            var guard = 0;
            for (var p = ParentOf(i); p >= 0 && guard++ <= parts.Count; p = ParentOf(p))
                if (!missing[p])
                    return p;
            return -1;
        }

        var names = new SortedSet<string>(StringComparer.Ordinal);
        var removedList = new List<CraftAssemblyPart>();
        for (var i = 0; i < parts.Count; i++)
        {
            if (!missing[i])
                continue;
            names.Add(parts[i].PartName);
            removedList.Add(parts[i]);
        }
        removed = removedList;

        var removedIds = new HashSet<string>(removedList.Select(p => p.PartInstanceId), StringComparer.Ordinal);
        var newParent = new Dictionary<int, int>(); // kept part -> its new parent index, -1 for the new root
        var rootMissing = missing[0];
        var rootIndex = 0;
        if (rootMissing)
        {
            var tops = new List<int>();
            for (var i = 1; i < parts.Count; i++)
                if (!missing[i] && Survivor(i) < 0)
                    tops.Add(i);
            if (tops.Count == 0)
            {
                report = new MissingPartsReport(names.ToList(), removedList.Count, 0, 0, true);
                return Array.Empty<CraftAssemblyPart>();
            }
            int Size(int top)
            {
                var n = 0;
                for (var i = 0; i < parts.Count; i++)
                {
                    if (missing[i])
                        continue;
                    var up = i;
                    var guard = 0;
                    while (up >= 0 && up != top && guard++ <= parts.Count)
                        up = ParentOf(up);
                    if (up == top)
                        n++;
                }
                return n;
            }
            rootIndex = tops.OrderByDescending(Size).ThenBy(t => t).First();
            newParent[rootIndex] = -1;
            foreach (var t in tops)
                if (t != rootIndex)
                    newParent[t] = rootIndex;
        }
        for (var i = 0; i < parts.Count; i++)
        {
            if (missing[i] || newParent.ContainsKey(i))
                continue;
            if (ParentOf(i) is var p && p >= 0 && missing[p] && Survivor(i) is var s && s >= 0)
                newParent[i] = s;
        }

        var order = Enumerable.Range(0, parts.Count).Where(i => !missing[i]).ToList();
        if (rootMissing)
        {
            order.Remove(rootIndex);
            order.Insert(0, rootIndex);
        }
        var kept = new List<CraftAssemblyPart>(order.Count);
        foreach (var i in order)
        {
            var part = parts[i];
            if (newParent.TryGetValue(i, out var np))
                part = part with { ParentInstanceId = np >= 0 ? parts[np].PartInstanceId : null };
            if (part.AttachLinks is { } links && links.Any(l => removedIds.Contains(l.OtherInstanceId)))
                part = part with { AttachLinks = links.Where(l => !removedIds.Contains(l.OtherInstanceId)).ToList() };
            if (part.FuelLineTargetInstanceId is { } fuel && removedIds.Contains(fuel))
                part = part with { FuelLineTargetInstanceId = null };
            if (part.StrutTargetInstanceId is { } strut && removedIds.Contains(strut))
                part = part with { StrutTargetInstanceId = null };
            kept.Add(part);
        }

        report = new MissingPartsReport(names.ToList(), removedList.Count, kept.Count, newParent.Count(kv => kv.Value >= 0), rootMissing);
        return kept;
    }

    private static int FirstNodeIndex(List<ConfigElement> elements)
    {
        for (var i = 0; i < elements.Count; i++)
            if (elements[i] is ConfigNode)
                return i;
        return elements.Count;
    }
}
