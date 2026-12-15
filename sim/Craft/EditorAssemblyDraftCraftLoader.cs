// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Scene;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Maps a <see cref="CraftDocument"/> back to an <see cref="EditorAssemblyDraft"/>,
/// implementing the inverse of <see cref="EditorAssemblyDraftCraftWriter"/>.
/// Resolves part attachments, symmetry groups, and stages per
/// docs/01-config-container-format.md §12.6 and docs/plans/018d-craft-load.md.
/// </summary>
public static class EditorAssemblyDraftCraftLoader
{
    /// <summary>
    /// Result type distinguishing a successful load (populated draft) from failure
    /// (unresolved part names or parent links). Callers use this to render error
    /// messages to the user without exceptions for expected "catalogue mismatch" cases.
    /// </summary>
    public abstract record LoadResult
    {
        /// <summary>Successful load: the draft is fully populated and ready for editing. <c>Warnings</c> lists attachments placed through the surface path instead of the named node (plan 081).</summary>
        /// <param name="Draft">The draft.</param>
        /// <param name="Warnings">The notices.</param>
        public sealed record Success(EditorAssemblyDraft Draft, IReadOnlyList<string> Warnings) : LoadResult
        {
            /// <summary>A load with no warnings.</summary>
            public Success(EditorAssemblyDraft draft) : this(draft, Array.Empty<string>())
            {
            }
        }

        /// <summary>Load failed: an ordered list of problems (missing parts, unresolved links).</summary>
        public sealed record Failure(IReadOnlyList<string> Problems) : LoadResult;
    }

    /// <summary>
    /// Load a <see cref="CraftDocument"/> into an <see cref="EditorAssemblyDraft"/>,
    /// validating parts against a catalogue and reconstructing all parent/child links,
    /// symmetry groups, and stages. Returns success with a fully-populated draft, or
    /// failure with an ordered list of human-readable problem strings (missing part names,
    /// unresolved parent links). No exceptions are thrown for these expected failure modes.
    /// </summary>
    /// <param name="craft">The craft document to load. Throws <see cref="ArgumentNullException"/> if null.</param>
    /// <param name="catalogue">Part catalogue for validation and attachment-node lookups.
    /// Throws <see cref="ArgumentNullException"/> if null.</param>
    /// <returns>A <see cref="LoadResult"/> indicating success or failure.</returns>
    public static LoadResult Load(CraftDocument craft, PartCatalogue catalogue)
    {
        if (craft is null)
            throw new ArgumentNullException(nameof(craft));
        if (catalogue is null)
            throw new ArgumentNullException(nameof(catalogue));

        // Parse facility type from craft header
        var facility = ParseFacility(craft.Type);

        // Plan 2286: a part the catalogue does not hold refuses the load (pass 1 names every one); nothing is left out.
        var warnings = new List<string>();
        if (craft.Parts.Count == 0)
            return new LoadResult.Success(new EditorAssemblyDraft(facility) { MissionFlag = craft.MissionFlag }, warnings);

        // Pass 1: Validate all part names exist in the catalogue.
        var missingParts = new HashSet<string>(StringComparer.Ordinal);
        var partNameByIndex = new Dictionary<int, string>();
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            var partName = craft.Parts[i].GetPartName();
            partNameByIndex[i] = partName;
            if (!catalogue.TryGet(partName, out var def) || def is null)
                missingParts.Add(partName);
        }

        if (missingParts.Count > 0)
        {
            var problems = new List<string>(missingParts.Count);
            foreach (var name in missingParts.OrderBy(x => x, StringComparer.Ordinal))
                problems.Add($"Missing part: {name}");
            return new LoadResult.Failure(problems);
        }

        var draft = new EditorAssemblyDraft(facility) { MissionFlag = craft.MissionFlag, WheelCatalogue = catalogue };
        var entryIdByPartValue = new Dictionary<string, string>(StringComparer.Ordinal);
        var entryIdByPartIndex = new Dictionary<int, string>();
        var unresolvedProblems = new List<string>();

        // Pass 2: Place the root (first PART in file order).
        var rootPart = craft.Parts[0];
        var rootPartName = partNameByIndex[0];
        var rootPose = ReadPose(rootPart, facility);
        var rootMass = GetPartMass(catalogue, rootPartName);
        var rootEntryId = draft.PlaceRoot(rootPartName, rootPose, rootMass);
        if (rootPart.MirrorAxis >= 0)
            draft.SetMirrorAxis(rootEntryId, rootPart.MirrorAxis);
        entryIdByPartValue[rootPart.PartValue] = rootEntryId;
        entryIdByPartIndex[0] = rootEntryId;

        // Pass 3: Attach the rest breadth-first over the parent map (plan 081). The parent of a
        // part is the part whose `link` lists it, as CraftAssembly.Build reads it, so file order
        // does not matter; a file with no `link` at all falls back to attN/srfN.
        var indexByPartValue = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < craft.Parts.Count; i++)
            indexByPartValue.TryAdd(craft.Parts[i].PartValue, i);

        var known = new HashSet<string>(indexByPartValue.Keys, StringComparer.Ordinal);
        var parentIndexByChild = BuildParentMap(craft, indexByPartValue, known);
        var childrenByParent = new Dictionary<int, List<int>>();
        foreach (var kv in parentIndexByChild)
        {
            if (kv.Key == 0)
                continue;
            if (!childrenByParent.TryGetValue(kv.Value, out var list))
                childrenByParent[kv.Value] = list = new List<int>();
            list.Add(kv.Key);
        }
        foreach (var list in childrenByParent.Values)
            list.Sort();

        var order = new List<int>();
        var queue = new Queue<int>();
        queue.Enqueue(0);
        var reached = new HashSet<int> { 0 };
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var kids))
                continue;
            foreach (var kid in kids)
            {
                if (!reached.Add(kid))
                    continue;
                order.Add(kid);
                queue.Enqueue(kid);
            }
        }

        // A file whose first part is not the top of its `link` tree (a root that is some part's child)
        // leaves parts unreached. Reach them through any attach reference, in either direction, from a
        // part already placed, and say so (plan 081).
        if (reached.Count < craft.Parts.Count)
        {
            var neighbours = BuildNeighbours(craft, indexByPartValue, parentIndexByChild, known);
            var frontier = new Queue<int>(reached.OrderBy(x => x));
            while (frontier.Count > 0)
            {
                var current = frontier.Dequeue();
                if (!neighbours.TryGetValue(current, out var adjacent))
                    continue;
                foreach (var next in adjacent.OrderBy(x => x))
                {
                    if (!reached.Add(next))
                        continue;
                    parentIndexByChild[next] = current;
                    order.Add(next);
                    frontier.Enqueue(next);
                    warnings.Add($"Part '{craft.Parts[next].PartValue}': reached through '{craft.Parts[current].PartValue}' against the file's link direction.");
                }
            }
        }

        for (var i = 1; i < craft.Parts.Count; i++)
        {
            if (!reached.Contains(i))
                unresolvedProblems.Add($"Part '{craft.Parts[i].PartValue}': unresolved parent attachment.");
        }

        foreach (var i in order)
        {
            var part = craft.Parts[i];
            var partName = partNameByIndex[i];
            var partPose = ReadPose(part, facility);
            var partMass = GetPartMass(catalogue, partName);

            var parentPart = craft.Parts[parentIndexByChild[i]];
            if (!entryIdByPartValue.TryGetValue(parentPart.PartValue, out var parentEntryId)
                || !draft.TryGetEntry(parentEntryId, out var parentEntry))
            {
                unresolvedProblems.Add($"Part '{part.PartValue}': unresolved parent attachment.");
                continue;
            }

            if (!catalogue.TryGet(parentEntry.PartName, out var parentDef) || parentDef is null)
            {
                unresolvedProblems.Add($"Part '{part.PartValue}': parent part '{parentEntry.PartName}' not in catalogue.");
                continue;
            }

            if (!catalogue.TryGet(partName, out var childDef) || childDef is null)
            {
                unresolvedProblems.Add($"Part '{part.PartValue}': part definition not found in catalogue.");
                continue;
            }

            // Plan 380: each part's nodes are those of the variant the file saved for it (the single-bell Poodle's bottom node sits 1.18 m lower than the double bell's).
            // Plan 753: and those of the mount layout it saved (the engine plate's N2_1 and N2_2 exist only in its Double layout).
            var parentAttachNodes = AttachmentNode.ParseAll(parentDef.WithVariant(PartVariantsData.SavedSelection(parentPart)).WithNodeSet(DynamicNodesData.SavedIndex(parentPart.ChildNodes) ?? 0));
            var childAttachNodes = AttachmentNode.ParseAll(childDef.WithVariant(PartVariantsData.SavedSelection(part)).WithNodeSet(DynamicNodesData.SavedIndex(part.ChildNodes) ?? 0));

            // What the two files' attach links say about this parent/child pair.
            var (parentLinkKey, childLinkKey, surface) = ReadPairLinks(part, parentPart, known);

            AttachmentNode parentNode = default;
            var haveParentNode = false;
            string? fallbackReason = null;

            if (!surface)
            {
                // The parent's own attN entry names the parent's node. When it is missing (an older file
                // that lists only the child's side) the child's value is that child's OWN node name, which
                // says nothing reliable about the parent, so the parent's node is chosen by geometry
                // instead (plan 134): the unoccupied stack node of the parent that lies nearest any stack
                // node of the child at the child's saved pose.
                string? key = parentLinkKey;
                if (key is null)
                {
                    if (childLinkKey is null)
                        fallbackReason = "no attach node named by the file";
                    else if (PickParentNodeByGeometry(draft, parentEntry, parentEntryId, parentAttachNodes, partPose, childAttachNodes) is { } picked)
                    {
                        parentNode = picked;
                        haveParentNode = true;
                    }
                    else
                        fallbackReason = $"no free stack node on parent '{parentEntry.PartName}' near the part";
                }
                else if (!TryFindNode(parentAttachNodes, key, out parentNode))
                {
                    fallbackReason = $"node '{key}' is not on parent '{parentEntry.PartName}'";
                }
                else if (draft.IsNodeOccupied(parentEntryId, parentNode.Key))
                {
                    fallbackReason = $"node '{key}' on parent '{parentEntry.PartName}' is already occupied";
                }
                else
                {
                    haveParentNode = true;
                }
            }

            if (!haveParentNode)
            {
                // Surface attachment (or the no-throw fallback): no node_attach is needed on the
                // parent; synthesise the same placeholder surface node the editor mates against.
                // The saved pose, not this node, places the part.
                parentNode = new AttachmentNode("node_attach", 0, 0, 0, 0, 1, 0, null);
                if (fallbackReason is not null)
                    warnings.Add($"Part '{part.PartValue}': {fallbackReason}; attached as a surface mount.");
            }

            AttachmentNode childNode;
            if (haveParentNode)
            {
                if (childLinkKey is null || !TryFindNode(childAttachNodes, childLinkKey, out childNode))
                    InferChildNode(parentEntry, parentNode, partPose, childAttachNodes, out childNode);
            }
            else if (!TryFindNode(childAttachNodes, "node_attach", out childNode))
            {
                // Mounted on a surface but the child has no node_attach (an old-format part): keep
                // the part rather than fail; the nearest node stands in.
                warnings.Add($"Part '{part.PartValue}': part '{partName}' has no node_attach; nearest node used.");
                InferChildNode(parentEntry, parentNode, partPose, childAttachNodes, out childNode);
            }

            var entryId = draft.AttachAt(parentEntryId, parentNode, partName, childNode, partPose, partMass, part.MirrorAxis);
            entryIdByPartValue[part.PartValue] = entryId;
            entryIdByPartIndex[i] = entryId;
        }

        if (unresolvedProblems.Count > 0)
            return new LoadResult.Failure(unresolvedProblems);

        // Pass 4: Reconstruct symmetry groups.
        ReconstructSymmetry(craft, draft, entryIdByPartIndex, known);

        // Pass 5: Reconstruct stages.
        ReconstructStages(craft, draft, entryIdByPartIndex);

        // Pass 6: Read per-part launch settings (plan 075) — deploy state, resource fills, thrust limit.
        ReadLaunchSettings(craft, draft, entryIdByPartIndex, catalogue);
        ReadKalPrograms(craft, draft, entryIdByPartIndex, catalogue, warnings);
        ReadActionAssignments(craft, draft, entryIdByPartIndex, catalogue);

        // Plan 663: the modules of the file this build does not implement stay inert and are written back as read.
        var modules = Periapsis.Data.Parts.ModuleSupport.For(catalogue);
        foreach (var (partIndex, kept) in entryIdByPartIndex)
            // Plan 1775: a part's RESOURCE nodes ride with its kept modules (a rescaled tank's capacity is what the mod left it at; the host and the flight read it).
            if (modules.KeptNodesOf(craft.Parts[partIndex].ChildNodes) is { } keptModuleNodes
                && (keptModuleNodes.Concat(craft.Parts[partIndex].ChildNodes.Where(n => n.Name is "RESOURCE" or "ATTACHNODE")).ToList() is var keptNodes))
            {
                draft.SetKeptModules(kept, keptNodes);
                // Plan 678: a part saved in another B9 subtype weighs what that subtype says.
                if (catalogue.TryGet(craft.Parts[partIndex].GetPartName(), out var switched) && switched is { B9Modules.Count: > 0 }
                    && switched.WithSavedB9(keptNodes) is { MassTonnes: > 0 } bound && !ReferenceEquals(bound, switched))
                    draft.SetEntryMass(kept, bound.MassTonnes);
                // Plan 1761: a part a mod resized weighs what the mod left it at (its size and mass from the stand-in part, see ExternalModules.PartScale).
                else if (catalogue.TryGet(craft.Parts[partIndex].GetPartName(), out var rescaled) && Periapsis.Sim.World.ExternalModules.PartScale(rescaled, keptNodes) is { } scale)
                    draft.SetEntryMass(kept, scale.MassTonnes);
            }

        // Plan 1778: a part that saved no module state (a default tank) weighs what its module gives it, as a placed one does.
        foreach (var (partIndex, kept) in entryIdByPartIndex)
            if (modules.KeptNodesOf(craft.Parts[partIndex].ChildNodes) is null
                && catalogue.TryGet(craft.Parts[partIndex].GetPartName(), out var fresh)
                && Periapsis.Sim.World.ExternalModules.PartScale(fresh, CraftModuleMass.NodesOf(craft.Parts[partIndex], modules)) is { MassTonnes: > 0 } moduleMass)
                draft.SetEntryMass(kept, moduleMass.MassTonnes);

        // Pass 7: fuel-line targets (plan 084). `tgt` is the numeric id suffix of the target's part value.
        ReadFuelLineTargets(craft, draft, entryIdByPartIndex, catalogue);

        // Pass 8: where each fuel line and strut reaches (plan 237): PARTDATA pos/rot/dir.
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            if (!entryIdByPartIndex.TryGetValue(i, out var linkedEntryId))
                continue;
            catalogue.TryGet(craft.Parts[i].GetPartName(), out var linkedDef);
            if (LinkedMeshAttachment.FromCraftPart(craft.Parts[i], linkedDef) is { } linked)
                draft.SetLinkedMesh(linkedEntryId, linked);
        }

        return new LoadResult.Success(draft, warnings);
    }

    /// <summary>
    /// Pass 7: resolve each part's <c>PARTDATA tgt</c> to the draft entry of the part whose part value
    /// ends in <c>_&lt;tgt&gt;</c>. A target that matches no placed part is left unset (an inert line).
    /// </summary>
    private static void ReadFuelLineTargets(
        CraftDocument craft,
        EditorAssemblyDraft draft,
        Dictionary<int, string> entryIdByPartIndex,
        PartCatalogue catalogue)
    {
        Dictionary<string, string>? entryBySuffix = null;
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            var tgt = craft.Parts[i].FuelLineTarget;
            if (tgt is null || !entryIdByPartIndex.TryGetValue(i, out var entryId))
                continue;
            // Struts carry the same PARTDATA key (plan 336: read as the strut's target); only fuel lines move fuel.
            var partName = craft.Parts[i].GetPartName();
            catalogue.TryGet(partName, out var def);
            var isFuelLine = CraftAssembly.IsFuelLine(def, partName);
            if (!isFuelLine && !CraftAssembly.IsStrut(def, partName))
                continue;

            if (entryBySuffix is null)
            {
                entryBySuffix = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var j = 0; j < craft.Parts.Count; j++)
                {
                    var value = craft.Parts[j].PartValue;
                    var us = value.LastIndexOf('_');
                    if (us >= 0 && us < value.Length - 1 && entryIdByPartIndex.TryGetValue(j, out var e))
                        entryBySuffix.TryAdd(value.Substring(us + 1), e);
                }
            }

            if (entryBySuffix.TryGetValue(tgt, out var targetEntryId))
            {
                if (isFuelLine)
                    draft.SetFuelLineTarget(entryId, targetEntryId);
                else
                    draft.SetStrutTarget(entryId, targetEntryId);
            }
        }
    }

    /// <summary>
    /// The parent's unoccupied stack node nearest (assembly space) to any stack node of the child at
    /// <paramref name="childPose"/>; null when the parent has none free or the child has no stack node.
    /// </summary>
    private static AttachmentNode? PickParentNodeByGeometry(
        EditorAssemblyDraft draft,
        EditorAssemblyDraftEntry parentEntry,
        string parentEntryId,
        IReadOnlyList<AttachmentNode> parentNodes,
        Pose childPose,
        IReadOnlyList<AttachmentNode> childNodes)
    {
        AttachmentNode? best = null;
        var bestDistance = double.MaxValue;
        foreach (var pn in parentNodes)
        {
            if (AttachmentNode.IsSurfaceKey(pn.Key) || draft.IsNodeOccupied(parentEntryId, pn.Key))
                continue;
            var parentPoint = parentEntry.AssemblyPose.TransformPoint(new Vec3(pn.PosX, pn.PosY, pn.PosZ));
            foreach (var cn in childNodes)
            {
                if (AttachmentNode.IsSurfaceKey(cn.Key))
                    continue;
                var childPoint = childPose.TransformPoint(new Vec3(cn.PosX, cn.PosY, cn.PosZ));
                var d = (childPoint - parentPoint).Magnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = pn;
                }
            }
        }
        return best;
    }

    private static Pose ReadPose(CraftPart part, EditorFacility facility)
    {
        var posArr = part.Position;
        var pos = posArr is { Length: 3 }
            ? new Vec3(posArr[0], posArr[1], posArr[2])
            : Vec3.Zero;

        var rotArr = part.Rotation;
        Quat rot;
        if (rotArr is { Length: 4 })
            rot = new Quat(rotArr[0], rotArr[1], rotArr[2], rotArr[3]);
        else
            rot = Quat.Identity;

        // The file is in the world frame; the draft is in the frame under the building's presentation root (plan 299).
        return EditorFacilityFrame.FileToDraft(facility, new Pose(pos, rot));
    }

    private static double? GetPartMass(PartCatalogue catalogue, string partName)
    {
        if (catalogue.TryGet(partName, out var def) && def is not null && def.MassTonnes is double m && m > 0)
            return m;
        return null;
    }

    /// <summary>
    /// Child part index to parent part index. The parent is the part whose <c>link</c> lists the
    /// child (exact ids, order-independent). A file with no <c>link</c> values at all falls back to
    /// reading <c>attm</c>/<c>srfN</c>/<c>attN</c> against parts earlier in the file.
    /// </summary>
    internal static Dictionary<int, int> BuildParentMap(CraftDocument craft, Dictionary<string, int> indexByPartValue, HashSet<string> known)
    {
        var parentByChild = new Dictionary<int, int>();
        var anyLink = false;
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            foreach (var link in craft.Parts[i].Links)
            {
                anyLink = true;
                if (indexByPartValue.TryGetValue(CraftAssembly.OtherInstanceId(link.Trim(), known), out var child)
                    && child != i && !parentByChild.ContainsKey(child))
                    parentByChild[child] = i;
            }
        }

        if (anyLink)
            return parentByChild;

        for (var i = 1; i < craft.Parts.Count; i++)
        {
            var part = craft.Parts[i];
            var srfN = part.GetFirst("srfN");
            var attm = int.TryParse(part.GetFirst("attm"), out var a) ? a : 0;
            int parent;
            if (attm == 1 && srfN is not null && TryEarlier(ParseAttachmentPartValue(srfN), i, indexByPartValue, known, out parent))
            {
                parentByChild[i] = parent;
                continue;
            }

            var found = false;
            foreach (var raw in part.GetValues("attN"))
            {
                var (_, other) = ParseAttachmentPair(raw);
                if (TryEarlier(other, i, indexByPartValue, known, out parent))
                {
                    parentByChild[i] = parent;
                    found = true;
                    break;
                }
            }

            if (!found && srfN is not null && TryEarlier(ParseAttachmentPartValue(srfN), i, indexByPartValue, known, out parent))
                parentByChild[i] = parent;
        }

        return parentByChild;
    }

    private static Dictionary<int, HashSet<int>> BuildNeighbours(
        CraftDocument craft, Dictionary<string, int> indexByPartValue, Dictionary<int, int> parentIndexByChild, HashSet<string> known)
    {
        var map = new Dictionary<int, HashSet<int>>();
        void Add(int a, int b)
        {
            if (a == b)
                return;
            if (!map.TryGetValue(a, out var sa))
                map[a] = sa = new HashSet<int>();
            sa.Add(b);
            if (!map.TryGetValue(b, out var sb))
                map[b] = sb = new HashSet<int>();
            sb.Add(a);
        }

        foreach (var kv in parentIndexByChild)
            Add(kv.Key, kv.Value);
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            var part = craft.Parts[i];
            foreach (var raw in part.GetValues("attN").Concat(part.GetValues("srfN")))
            {
                var (_, other) = ParseAttachmentPair(raw);
                if (other is not null && indexByPartValue.TryGetValue(CraftAssembly.OtherInstanceId(other, known), out var j))
                    Add(i, j);
            }
        }

        return map;
    }

    private static bool TryEarlier(string? rawOther, int index, Dictionary<string, int> indexByPartValue, HashSet<string> known, out int parentIndex)
    {
        parentIndex = -1;
        if (rawOther is null)
            return false;
        return indexByPartValue.TryGetValue(CraftAssembly.OtherInstanceId(rawOther, known), out parentIndex) && parentIndex < index;
    }

    /// <summary>
    /// What the two parts' attach links say about this pair: the parent's node (its entry pointing at
    /// the child), the child's node (its stack entry pointing at the parent), and whether the child
    /// mounts on the parent's surface (<c>attm = 1</c>, or only an <c>srfN</c> to the parent).
    /// </summary>
    private static (string? ParentNodeKey, string? ChildNodeKey, bool Surface) ReadPairLinks(CraftPart child, CraftPart parent, HashSet<string> known)
    {
        string? parentKey = null;
        var parentLinks = CraftAssembly.ReadAttachLinks(parent, known);
        if (parentLinks is not null)
        {
            foreach (var l in parentLinks)
            {
                if (!l.IsSurface && string.Equals(l.OtherInstanceId, child.PartValue, StringComparison.Ordinal))
                {
                    parentKey = l.NodeKey;
                    break;
                }
            }
        }

        string? childKey = null;
        var hasSurfaceLink = false;
        var childLinks = CraftAssembly.ReadAttachLinks(child, known);
        if (childLinks is not null)
        {
            foreach (var l in childLinks)
            {
                if (!string.Equals(l.OtherInstanceId, parent.PartValue, StringComparison.Ordinal))
                    continue;
                if (l.IsSurface)
                    hasSurfaceLink = true;
                else if (childKey is null)
                    childKey = l.NodeKey;
            }
        }

        var attm = int.TryParse(child.GetFirst("attm"), out var a) ? a : 0;
        var surface = (attm == 1 && hasSurfaceLink) || (childKey is null && parentKey is null && hasSurfaceLink);
        return (parentKey, childKey, surface);
    }

    private static bool TryFindNode(IReadOnlyList<AttachmentNode> nodes, string key, out AttachmentNode node)
    {
        foreach (var n in nodes)
        {
            if (string.Equals(n.Key, key, StringComparison.Ordinal))
            {
                node = n;
                return true;
            }
        }

        node = default;
        return false;
    }

    private static (string? NodeKey, string? PartValue) ParseAttachmentPair(string raw)
    {
        var parts = raw.Split(',');
        if (parts.Length < 2)
            return (null, null);
        return (parts[0].Trim(), parts[1].Trim());
    }

    private static string? ParseAttachmentPartValue(string raw)
    {
        var parts = raw.Split(',');
        if (parts.Length < 2)
            return null;
        return parts[1].Trim();
    }

    /// <summary>
    /// Infer which of the child part's attach nodes is mated to the parent.
    /// This is a nearest-match heuristic: compute the parent node's mate point in
    /// assembly space, then find which child node's transformed position (under the
    /// child's given assembly pose) is closest to that mate point. When a part has
    /// no attach nodes at all (unlikely), returns a degenerate synthesized node with
    /// just the correct Key. Returns true on success, false only when the logic itself fails
    /// (which should not happen in normal operation).
    /// </summary>
    private static bool InferChildNode(
        EditorAssemblyDraftEntry parentEntry,
        AttachmentNode parentNode,
        Pose childAssemblyPose,
        IReadOnlyList<AttachmentNode> childAttachNodes,
        out AttachmentNode childNode)
    {
        // Compute parent node's mate point in assembly space.
        var parentNodeLocalPos = new Vec3(parentNode.PosX, parentNode.PosY, parentNode.PosZ);
        var parentMatePoint = parentEntry.AssemblyPose.TransformPoint(parentNodeLocalPos);

        // If child has no attach nodes, synthesize a degenerate one.
        // This is highly unusual (a part with no defined attach points) but must not crash the loader.
        if (childAttachNodes.Count == 0)
        {
            childNode = new AttachmentNode("synthetic", 0, 0, 0, 0, 0, 0, null);
            return true;
        }

        // Find the child node closest to the parent's mate point.
        AttachmentNode bestNode = childAttachNodes[0];
        double bestDistance = double.MaxValue;

        foreach (var node in childAttachNodes)
        {
            var childNodeLocalPos = new Vec3(node.PosX, node.PosY, node.PosZ);
            var childNodeWorldPos = childAssemblyPose.TransformPoint(childNodeLocalPos);
            var distance = (childNodeWorldPos - parentMatePoint).Magnitude;

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestNode = node;
            }
        }

        childNode = bestNode;
        return true;
    }

    private static void ReconstructSymmetry(
        CraftDocument craft,
        EditorAssemblyDraft draft,
        Dictionary<int, string> entryIdByPartIndex,
        HashSet<string> known)
    {
        var indexByPartValue = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < craft.Parts.Count; i++)
            indexByPartValue.TryAdd(craft.Parts[i].PartValue, i);

        // Build fully-connected reference sets: each part lists every OTHER member
        // of its group (not itself).
        var symmetryMembers = new Dictionary<int, HashSet<int>>(craft.Parts.Count);
        for (var i = 0; i < craft.Parts.Count; i++)
            symmetryMembers[i] = new HashSet<int>();

        for (var i = 0; i < craft.Parts.Count; i++)
        {
            var part = craft.Parts[i];
            var symValues = part.GetValues("sym");
            foreach (var symPartValue in symValues)
            {
                // Find the part with this id (stock values may carry a geometry tail).
                if (indexByPartValue.TryGetValue(CraftAssembly.OtherInstanceId(symPartValue.Trim(), known), out var j))
                    symmetryMembers[i].Add(j);
            }
        }

        // Union-find to build disjoint groups from the fully-connected reference sets.
        var groupId = new Dictionary<int, int>();
        var nextGroupId = 0;

        for (var i = 0; i < craft.Parts.Count; i++)
        {
            if (groupId.ContainsKey(i))
                continue;

            // Do a BFS from this part to find all transitively connected parts.
            var visited = new HashSet<int>();
            var queue = new Queue<int>();
            queue.Enqueue(i);
            visited.Add(i);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var neighbor in symmetryMembers[current])
                {
                    if (visited.Add(neighbor))
                        queue.Enqueue(neighbor);
                }
            }

            // Assign all visited parts to this group.
            if (visited.Count >= 2)
            {
                foreach (var partIdx in visited)
                    groupId[partIdx] = nextGroupId;
                nextGroupId++;
            }
        }

        // Reconstruct groups from the part indices.
        var groupIds = new HashSet<int>();
        foreach (var gid in groupId.Values)
            groupIds.Add(gid);

        foreach (var gid in groupIds)
        {
            var entryIds = new List<string>();
            var firstPartIdx = -1;
            for (var partIdx = 0; partIdx < craft.Parts.Count; partIdx++)
            {
                if (groupId.TryGetValue(partIdx, out var g) && g == gid)
                {
                    if (firstPartIdx < 0)
                        firstPartIdx = partIdx;
                    if (entryIdByPartIndex.TryGetValue(partIdx, out var eid))
                        entryIds.Add(eid);
                }
            }

            if (entryIds.Count >= 2)
            {
                // Get the symmetry method from any member of the group.
                EditorSymmetryMethod? method = null;
                if (firstPartIdx >= 0)
                {
                    var symMethodStr = craft.Parts[firstPartIdx].GetFirst("symMethod");
                    if (symMethodStr is not null && Enum.TryParse<EditorSymmetryMethod>(symMethodStr, out var m))
                        method = m;
                }

                draft.FormGroup(entryIds, method ?? EditorSymmetryMethod.Radial);
            }
        }
    }

    private static void ReconstructStages(
        CraftDocument craft,
        EditorAssemblyDraft draft,
        Dictionary<int, string> entryIdByPartIndex)
    {
        // Track the highest istg value.
        int maxIstg = -1;
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            var istgRaw = craft.Parts[i].GetFirst("istg");
            if (istgRaw is not null && int.TryParse(istgRaw, out var istg))
            {
                if (istg >= 0 && istg > maxIstg)
                    maxIstg = istg;
            }
        }

        // Add stage slots (0 through maxIstg).
        if (maxIstg >= 0)
        {
            for (var stage = 0; stage <= maxIstg; stage++)
                draft.AddStage();

            // Assign parts to their stages.
            for (var partIdx = 0; partIdx < craft.Parts.Count; partIdx++)
            {
                var istgRaw = craft.Parts[partIdx].GetFirst("istg");
                if (istgRaw is not null && int.TryParse(istgRaw, out var istg) && istg >= 0)
                {
                    if (entryIdByPartIndex.TryGetValue(partIdx, out var entryId))
                        draft.AssignStage(entryId, istg);
                }
            }
        }
    }

    /// <summary>
    /// Pass 6: read per-part launch settings (plan 075) from MODULE and RESOURCE child nodes.
    /// Sets deploy state, resource fills, and thrust limit on the corresponding draft entries.
    /// </summary>
    private static void ReadLaunchSettings(
        CraftDocument craft,
        EditorAssemblyDraft draft,
        Dictionary<int, string> entryIdByPartIndex,
        PartCatalogue catalogue)
    {
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            if (!entryIdByPartIndex.TryGetValue(i, out var entryId))
                continue;

            var part = craft.Parts[i];
            var settings = new PartLaunchSettings();
            var hasAny = false;

            // Read MODULE nodes for deploy state and thrust limit
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                    continue;

                var names = node.GetValues("name");
                if (names.Count == 0)
                    continue;

                var moduleName = names[0].Trim();

                // Deploy state: ModuleDeployableSolarPanel, ModuleDeployableAntenna, ModuleDeployableRadiator
                if (moduleName is "ModuleDeployableSolarPanel"
                    or "ModuleDeployableAntenna"
                    or "ModuleDeployableRadiator")
                {
                    var stateValues = node.GetValues("deployState");
                    if (stateValues.Count > 0)
                    {
                        var stateStr = stateValues[0].Trim();
                        if (string.Equals(stateStr, "EXTENDED", StringComparison.OrdinalIgnoreCase))
                        {
                            settings = settings with { Deploy = PartLaunchSettings.DeployChoice.Extended };
                            hasAny = true;
                        }
                        else if (string.Equals(stateStr, "RETRACTED", StringComparison.OrdinalIgnoreCase))
                        {
                            settings = settings with { Deploy = PartLaunchSettings.DeployChoice.Retracted };
                            hasAny = true;
                        }
                    }
                }

                // Generic open/close animation (plan 193): animTime 0..1, the nearer end is the launch choice.
                if (string.Equals(moduleName, AnimateGenericDeploy.ModuleName, StringComparison.Ordinal)
                    && AnimateGenericDeploy.ReadAnimTime(part) is double animTime)
                {
                    settings = settings with
                    {
                        Deploy = animTime >= 0.5 ? PartLaunchSettings.DeployChoice.Extended : PartLaunchSettings.DeployChoice.Retracted,
                    };
                    hasAny = true;
                }

                // Wheel deploy state: ModuleWheelDeployment
                if (string.Equals(moduleName, CraftDeployStates.WheelDeploymentModule, StringComparison.Ordinal))
                {
                    bool? deployed = null;
                    var stateStr = node.GetValues("stateString");
                    if (stateStr.Count > 0)
                    {
                        var s = stateStr[0].Trim();
                        if (string.Equals(s, "Deployed", StringComparison.OrdinalIgnoreCase))
                            deployed = true;
                        else if (string.Equals(s, "Retracted", StringComparison.OrdinalIgnoreCase))
                            deployed = false;
                    }
                    if (deployed is null)
                    {
                        var pos = node.GetValues("position");
                        if (pos.Count > 0 && double.TryParse(pos[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
                            deployed = p >= 0.5;
                    }
                    if (deployed is bool d)
                    {
                        settings = settings with
                        {
                            Deploy = d ? PartLaunchSettings.DeployChoice.Extended : PartLaunchSettings.DeployChoice.Retracted,
                        };
                        hasAny = true;
                    }
                }

                // Plan 643: a telescopic ladder's StateName, a surface drill's isDeployed.
                if (string.Equals(moduleName, Periapsis.Data.Parts.LadderData.RetractableModuleName, StringComparison.Ordinal)
                    && CraftDeployStates.ReadLadderState(part) is { } ladderState)
                {
                    settings = settings with { Deploy = ladderState.IsExtended ? PartLaunchSettings.DeployChoice.Extended : PartLaunchSettings.DeployChoice.Retracted };
                    hasAny = true;
                }
                if (string.Equals(moduleName, Periapsis.Data.Parts.AnimationGroupData.ModuleName, StringComparison.Ordinal)
                    && node.GetValues("isDeployed").Count > 0)
                {
                    settings = settings with { Deploy = CraftDeployStates.IsTrue(node, "isDeployed") ? PartLaunchSettings.DeployChoice.Extended : PartLaunchSettings.DeployChoice.Retracted };
                    hasAny = true;
                }

                // Fuel cell launch state: ModuleResourceConverter IsActivated (plan 195)
                if (string.Equals(moduleName, CraftDeployStates.ConverterModuleName, StringComparison.Ordinal))
                {
                    var active = node.GetValues("IsActivated");
                    if (active.Count > 0 && string.Equals(active[0].Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        settings = settings with { ConverterOn = true };
                        hasAny = true;
                    }
                }

                // Probe hibernation: ModuleCommand hibernation / hibernateOnWarp (plan 197)
                if (string.Equals(moduleName, CommandModuleData.ModuleName, StringComparison.Ordinal))
                {
                    var asleep = CraftDeployStates.IsTrue(node, "hibernation");
                    var onWarp = CraftDeployStates.IsTrue(node, "hibernateOnWarp");
                    if (asleep || onWarp)
                    {
                        settings = settings with { HibernationOn = asleep, HibernateOnWarp = onWarp };
                        hasAny = true;
                    }
                }

                // Wheel steering (plan 228): ModuleWheelSteering steeringEnabled / steeringInvert / autoSteeringAdjust
                if (string.Equals(moduleName, WheelSteering.ModuleName, StringComparison.Ordinal))
                {
                    var steerEnabled = CraftDeployStates.TryReadBool(node, WheelSteering.EnabledKey);
                    var steerInvert = CraftDeployStates.TryReadBool(node, WheelSteering.InvertKey);
                    // Auto-adjust is kept only where it differs from the part config's value (else the default applies).
                    var steerAuto = CraftDeployStates.TryReadBool(node, WheelSteering.AutoAdjustKey);
                    if (steerAuto is { } statedAuto && catalogue.TryGet(part.GetPartName(), out var steerDef) && steerDef is not null
                        && WheelPartData.TryParseWheel(steerDef, out var steerSpec) && steerSpec.AutoSteeringAdjust == statedAuto)
                        steerAuto = null;
                    if (steerEnabled is not null || steerInvert is true || steerAuto is not null)
                    {
                        settings = settings with
                        {
                            // Plan 808: True and False are both explicit; no key leaves the position default.
                            SteeringEnabled = steerEnabled ?? settings.SteeringEnabled,
                            SteeringInvert = steerInvert is true ? true : settings.SteeringInvert,
                            AutoSteeringAdjust = steerAuto ?? settings.AutoSteeringAdjust,
                        };
                        hasAny = true;
                    }
                }

                // Flag decal (plan 350): FlagDecal flagDisplayed / isMirrored, kept where they differ from the defaults (shown, not mirrored)
                if (string.Equals(moduleName, Periapsis.Data.Parts.FlagDecalData.ModuleName, StringComparison.Ordinal))
                {
                    var shown = CraftDeployStates.TryReadBool(node, "flagDisplayed");
                    var mirrored = CraftDeployStates.TryReadBool(node, "isMirrored");
                    if (shown is false || mirrored is true)
                    {
                        settings = settings with
                        {
                            FlagShown = shown is false ? false : settings.FlagShown,
                            FlagMirrored = mirrored is true ? true : settings.FlagMirrored,
                        };
                        hasAny = true;
                    }
                }

                // Crossfeed (plan 634): ModuleToggleCrossfeed crossfeedStatus, kept where it differs from the part config's default (a file that says nothing keeps the default)
                if (string.Equals(moduleName, PartCrossfeed.ModuleName, StringComparison.Ordinal)
                    && CraftDeployStates.TryReadBool(node, "crossfeedStatus") is { } statedCrossfeed
                    && !(catalogue.TryGet(part.GetPartName(), out var crossfeedDef) && crossfeedDef is not null && PartCrossfeed.DefaultOf(crossfeedDef) == statedCrossfeed))
                {
                    settings = settings with { CrossFeed = statedCrossfeed };
                    hasAny = true;
                }

                // Shroud (plan 930): ModuleJettison shroudHideOverride = True hides the shroud (a file that says nothing keeps it shown)
                if (string.Equals(moduleName, PartShroud.ModuleName, StringComparison.Ordinal)
                    && CraftDeployStates.TryReadBool(node, PartShroud.HideKey) is true)
                {
                    settings = settings with { ShroudHidden = true };
                    hasAny = true;
                }

                // Payload fairing (plan 378): the shell's XSECTION profile, nArcs and ejectionForce, kept so the editor draws the file's shape and a save writes it back.
                if (string.Equals(moduleName, Periapsis.Data.Craft.FairingShell.ModuleName, StringComparison.Ordinal)
                    && Periapsis.Data.Craft.FairingShell.FromModule(node) is { } shell)
                {
                    settings = settings with { Fairing = shell };
                    hasAny = true;
                }

                // Part variant (plan 209): ModulePartVariants selectedVariant
                if (string.Equals(moduleName, PartVariantsData.ModuleName, StringComparison.Ordinal))
                {
                    var chosen = node.GetValues(PartVariantsData.SelectedVariantKey);
                    if (chosen.Count > 0 && !string.IsNullOrWhiteSpace(chosen[0]))
                    {
                        settings = settings with { SelectedVariant = chosen[0].Trim() };
                        hasAny = true;
                    }
                }

                // Servo or rotor (plan 432): the player's values, and the fields of the module this build does not understand, kept to write back
                if (catalogue.TryGet(part.GetPartName(), out var roboticDefinition) && roboticDefinition?.Robotics?.Servo is { } roboticSpec
                    && string.Equals(moduleName, roboticSpec.ModuleName, StringComparison.Ordinal))
                {
                    var robotic = Periapsis.Sim.Robotics.RoboticModuleCodec.Read(node, roboticSpec);
                    if (!robotic.IsDefault)
                    {
                        settings = settings with { Robotics = robotic };
                        hasAny = true;
                    }
                }

                // Rotor blade (plan 470): what the craft saves on the blade's control surface that is not the part config's own (the steering flags, the authority, deployInvert) and its axis binding, kept to write back
                if (string.Equals(moduleName, Periapsis.Sim.Robotics.BladeControl.ModuleName, StringComparison.Ordinal)
                    && catalogue.TryGet(part.GetPartName(), out var bladeDefinition) && bladeDefinition is not null
                    && Periapsis.Sim.Robotics.BladeControl.SettingsFromModule(node, bladeDefinition) is { } blade)
                {
                    settings = settings with { Robotics = blade };
                    hasAny = true;
                }

                // Inventory (plan 447, step 4): the stored items. A module with no items on a part that starts empty is the default, so it stays unset; the whole module is kept as read.
                if (Periapsis.Data.Inventory.InventoryModuleState.IsInventoryModule(node)
                    && catalogue.TryGet(part.GetPartName(), out var inventoryDefinition) && inventoryDefinition is not null
                    && Periapsis.Data.Parts.InventoryModuleData.TryRead(inventoryDefinition) is { } inventoryData
                    && Periapsis.Data.Inventory.InventoryModuleState.TryRead(node) is { } inventoryState
                    && (inventoryState.Stored.Count > 0 || inventoryData.DefaultParts.Count > 0))
                {
                    settings = settings with { InventoryModule = Periapsis.Sim.Inventory.InventoryStateCodec.ModuleText(node) };
                    hasAny = true;
                }

                // Engine thrust limit: ModuleEngines, ModuleEnginesFX, and a DLL engine module of the family (plan 2361 (E): the writer's name for it)
                if (moduleName is "ModuleEngines" or "ModuleEnginesFX"
                    || (moduleName.StartsWith(Periapsis.Sim.Craft.EngineModuleNames.FamilyPrefix, StringComparison.Ordinal)
                        && catalogue.TryGet(part.GetPartName(), out var engineDefinition) && engineDefinition is not null
                        && DemoEngineModule.TryParseDefinitionEngine(engineDefinition, false, out _)))
                {
                    var pctValues = node.GetValues("thrustPercentage");
                    if (pctValues.Count > 0
                        && double.TryParse(pctValues[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                    {
                        // Only store if not the default 100%
                        if (System.Math.Abs(pct - 100.0) > 1e-9)
                        {
                            settings = settings with { ThrustLimit = pct / 100.0 };
                            hasAny = true;
                        }
                    }
                }
            }

            // Read RESOURCE nodes for fill amounts
            Dictionary<string, double>? fills = null;
            foreach (var node in part.ChildNodes)
            {
                if (!string.Equals(node.Name, "RESOURCE", StringComparison.Ordinal))
                    continue;

                var nameValues = node.GetValues("name");
                var amtValues = node.GetValues("amount");
                var maxValues = node.GetValues("maxAmount");
                if (nameValues.Count == 0 || amtValues.Count == 0 || maxValues.Count == 0)
                    continue;

                if (!double.TryParse(amtValues[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
                    continue;
                if (!double.TryParse(maxValues[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var maxAmount))
                    continue;

                fills ??= new Dictionary<string, double>(StringComparer.Ordinal);
                fills[nameValues[0].Trim()] = amount;
                hasAny = true;
            }

            if (fills is not null)
                settings = settings with { ResourceFills = fills };

            if (hasAny)
            {
                // SetLaunchSettings fans out to symmetry group members automatically
                draft.SetLaunchSettings(entryId, settings);
            }
        }
    }

    /// <summary>
    /// Pass 6b (plan 459, robotics step 7): read each KAL controller's program. Set per entry, never fanned out over a symmetry set (a KAL's program is its own); each track's part value becomes the draft's entry
    /// id, and a track that names a part that is not in the craft is dropped with a warning.
    /// </summary>
    private static void ReadKalPrograms(
        CraftDocument craft,
        EditorAssemblyDraft draft,
        Dictionary<int, string> entryIdByPartIndex,
        PartCatalogue catalogue,
        List<string> warnings)
    {
        Dictionary<string, string>? entryByPartValue = null;
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            if (!entryIdByPartIndex.TryGetValue(i, out var entryId) || !catalogue.TryGet(craft.Parts[i].GetPartName(), out var def) || def?.Robotics?.Controller is null)
                continue;
            if (entryByPartValue is null)
            {
                // A track names its part by persistentId (the original's saved form); a part value is accepted too.
                entryByPartValue = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var j = 0; j < craft.Parts.Count; j++)
                {
                    if (!entryIdByPartIndex.TryGetValue(j, out var mapped))
                        continue;
                    entryByPartValue[craft.Parts[j].PartValue] = mapped;
                    if (craft.Parts[j].GetFirst("persistentId") is { } persistent && persistent.Trim().Length > 0)
                        entryByPartValue[persistent.Trim()] = mapped;
                }
            }
            var lookup = entryByPartValue;
            if (Periapsis.Sim.Robotics.KalCodec.ReadPart(craft.Parts[i], v => lookup.TryGetValue(v, out var found) ? found : null, out var dropped) is not { } read)
                continue;
            if (dropped > 0)
                warnings.Add($"Part '{craft.Parts[i].PartValue}': {dropped} KAL track(s) name a part that is not in the craft, or a field this build does not drive, and were dropped.");
            if (!read.Program.IsDefault)
                draft.SetKalProgram(entryId, read.Program);
        }
    }

    /// <summary>
    /// Pass 7 (plan 375): read each part's action-group assignments from its MODULE ACTIONS nodes. Set per entry, never fanned out, so a craft
    /// whose symmetry counterparts differ keeps the difference (7,116 of 7,116 corpus pairs agree).
    /// </summary>
    private static void ReadActionAssignments(
        CraftDocument craft,
        EditorAssemblyDraft draft,
        Dictionary<int, string> entryIdByPartIndex,
        PartCatalogue catalogue)
    {
        var unknown = 0;
        for (var i = 0; i < craft.Parts.Count; i++)
        {
            if (!entryIdByPartIndex.TryGetValue(i, out var entryId))
                continue;
            var part = craft.Parts[i];
            catalogue.TryGet(part.GetPartName(), out var def);
            var assignments = CraftActionGroups.ReadPart(part, def, ref unknown);
            if (!assignments.IsEmpty)
                draft.SetActionAssignments(entryId, assignments, wholeSet: false);
        }
    }

    /// <summary>
    /// Parse the craft document's type header field into an EditorFacility.
    /// Returns VAB as the default if the type is null or not recognized.
    /// </summary>
    private static EditorFacility ParseFacility(string? typeValue)
    {
        if (string.Equals(typeValue, "SPH", StringComparison.Ordinal))
            return EditorFacility.SPH;
        return EditorFacility.VAB;
    }
}
