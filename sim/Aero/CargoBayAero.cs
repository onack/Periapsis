// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Aero;

/// <summary>What a part's <c>ModuleCargoBay</c> block says (plan 194).</summary>
/// <param name="DeployModuleIndex">Which <c>ModuleAnimateGeneric</c> drives the bay (0 when the key is absent).</param>
/// <param name="ClosedPosition">The animation position at which the bay is closed: 0 or 1.</param>
/// <param name="LookupRadius">How far from the bay's centre a part may sit and still be inside, m.</param>
/// <param name="OuterNodeKeys">The bay's outer fore and aft attachment node names; a part stacked on one is never inside.</param>
public sealed record CargoBaySpec(int DeployModuleIndex, double ClosedPosition, double LookupRadius,
    IReadOnlyList<string> OuterNodeKeys);

/// <summary>One cargo or service bay of a vessel: the parts inside it while it is closed. Static per part list.</summary>
public sealed record BayEnclosure(string BayInstanceId, double ClosedPosition, IReadOnlyList<string> EnclosedPartIds);

/// <summary>
/// Cargo and service bays in the drag model (plan 194). A part inside a closed bay is shielded exactly as a part inside a
/// closed fairing is (plan 131): it makes no drag, lift or body lift and takes no convective heat. Opening the bay exposes it.
/// </summary>
/// <remarks>
/// <para><b>Everything about when a part counts as inside is <c>[H]</c></b>: the data names the closed end of the animation
/// (<c>closedPosition</c>) and the lookup radius, not how the original decides what a closed bay hides.</para>
/// <para><b>Closed.</b> The bay's deploy fraction (its animation position, plan 193) is within <see cref="ClosedToleranceFraction"/>
/// of <c>closedPosition</c>; any other fraction is open.</para>
/// <para><b>Inside.</b> All 8 corners of the part's drag-cube box (a part with no cube is never inside: its extent is unknown) lie within the bay's
/// closed-state cube box (cube <c>A</c> when <c>closedPosition</c> is 1, <c>B</c> when 0, in the bay's own axes) widened by
/// <see cref="EnclosureMarginMetres"/> along its long axis and inset by <see cref="SideInsetMetres"/> across it, and within <c>lookupRadius</c> of that box's centre. The bay itself, a part stacked on one of
/// the bay's outer nodes, any fairing and any other bay are never inside. Parts inside both a fairing and a bay are shielded once.</para>
/// </remarks>
public static class CargoBayAero
{
    /// <summary>Module name a part config uses (byte-matched data literal).</summary>
    public const string ModuleName = "ModuleCargoBay";

    /// <summary>How far past the closed box's ends (along the bay's long axis, part Y) a corner may sit and still count as
    /// inside, m [H]: a payload stacked on the inner nodes reaches the ends.</summary>
    public const double EnclosureMarginMetres = 0.1;

    /// <summary>How far inside the closed box's sides (part X and Z) every corner must sit, m [H]. Plan 194 live check: the
    /// Mallard's hull-mounted <c>airbrake1</c> pair lies flush on the bay skin (box edge 1.66 m, brake 1.47–1.70 m) and read as
    /// inside with an outward margin.</summary>
    public const double SideInsetMetres = 0.1;

    /// <summary>How far from <c>closedPosition</c> a fraction may be and still count as closed [H].</summary>
    public const double ClosedToleranceFraction = 0.01;

    /// <summary>The part's <c>ModuleCargoBay</c> data (18 stock parts carry it, 8 of them animated bays), or null when it has none or no usable <c>closedPosition</c>/<c>lookupRadius</c>.</summary>
    public static CargoBaySpec? ReadSpec(PartDefinition def)
    {
        Guard.ThrowIfNull(def);
        foreach (var node in def.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal)
                || node.GetValues("name") is not { Count: > 0 } n
                || !string.Equals(n[0].Trim(), ModuleName, StringComparison.Ordinal))
                continue;
            if (!TryNumber(node, "closedPosition", out var closed) || !TryNumber(node, "lookupRadius", out var radius))
                return null;
            var index = TryNumber(node, "DeployModuleIndex", out var idx) ? (int)idx : 0;
            var keys = new List<string>();
            foreach (var key in new[] { "nodeOuterForeID", "nodeOuterAftID" })
                if (node.GetValues(key) is { Count: > 0 } v && v[0].Trim().Length > 0)
                    keys.Add(v[0].Trim());
            return new CargoBaySpec(index, closed, radius, keys);
        }
        return null;
    }

    private static bool TryNumber(ConfigNode node, string key, out double value)
    {
        value = 0;
        return node.GetValues(key) is { Count: > 0 } v
            && double.TryParse(v[0].Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value)
            && !double.IsNaN(value) && !double.IsInfinity(value);
    }

    /// <summary>The cube a bay has at its closed end: <c>A</c> for <c>closedPosition</c> 1, <c>B</c> for 0 (plan 193 mapping). Null when absent.</summary>
    public static DragCube? ClosedCube(PartDragCubes cubes, double closedPosition)
    {
        Guard.ThrowIfNull(cubes);
        var label = closedPosition >= 0.5 ? AnimateGenericDeploy.TimeOneCubeLabel : AnimateGenericDeploy.TimeZeroCubeLabel;
        return cubes.ByLabel.TryGetValue(label, out var c) ? c : null;
    }

    /// <summary>True when <paramref name="fraction"/> is within <see cref="ClosedToleranceFraction"/> of <paramref name="closedPosition"/>.</summary>
    public static bool IsClosed(double fraction, double closedPosition) =>
        System.Math.Abs(fraction - closedPosition) <= ClosedToleranceFraction;

    /// <summary>
    /// True when some part carries a bay with a closed-state cube, so <see cref="FindEnclosures"/> can answer with anything. It reads names and definitions only, never a pose (plan 474: a pose change of a craft with no bay
    /// measures no bay).
    /// </summary>
    public static bool AnyBay(IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyDictionary<string, PartDefinition> definitionsByName, IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            if (definitionsByName.TryGetValue(parts[i].PartName, out var def) && BaySpecOf(def) is { } s
                && PartExtentKey.TryGetDragCubes(dragCubesByPartName, parts[i].PartName, parts[i].B9Key, out var own) && ClosedCube(own, s.ClosedPosition) is not null)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Every bay of the vessel with the parts inside it, assembly frame. Empty when no part carries a bay with a closed-state cube.
    /// </summary>
    /// <param name="parts">The vessel's parts.</param>
    /// <param name="cubes">The drag cube each part flies (index-matched to <paramref name="parts"/>; null for none).</param>
    /// <param name="definitionsByName">Part definitions by name.</param>
    /// <param name="dragCubesByPartName">Cube sets by part name (for the closed-state cube).</param>
    public static IReadOnlyList<BayEnclosure> FindEnclosures(IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyList<DragCube?> cubes,
        IReadOnlyDictionary<string, PartDefinition> definitionsByName, IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName)
    {
        Guard.ThrowIfNull(parts);
        Guard.ThrowIfNull(cubes);
        Guard.ThrowIfNull(definitionsByName);
        Guard.ThrowIfNull(dragCubesByPartName);

        var specs = new CargoBaySpec?[parts.Count];
        var any = false;
        for (var i = 0; i < parts.Count; i++)
        {
            // A module with no animation driving it is not a bay that opens (the stock fairing bases, service modules and v1
            // service bays carry the module with no ModuleAnimateGeneric): it hides nothing and, being no bay, can still be inside one.
            if (definitionsByName.TryGetValue(parts[i].PartName, out var def) && BaySpecOf(def) is { } s
                && PartExtentKey.TryGetDragCubes(dragCubesByPartName, parts[i].PartName, parts[i].B9Key, out var own) && ClosedCube(own, s.ClosedPosition) is not null)
            {
                specs[i] = s;
                any = true;
            }
        }
        if (!any)
            return Array.Empty<BayEnclosure>();

        var result = new List<BayEnclosure>();
        for (var b = 0; b < parts.Count; b++)
        {
            if (specs[b] is not { } spec || ClosedCube(dragCubesByPartName[parts[b].PartName], spec.ClosedPosition) is not { } closed)
                continue;
            var bay = parts[b];
            var toBay = bay.LocalPose.Rotation.Inverse;
            var centre = new Vec3(closed.Centre.X, closed.Centre.Y, closed.Centre.Z);
            var half = new Vec3(closed.Extent.X * 0.5, closed.Extent.Y * 0.5, closed.Extent.Z * 0.5);

            var outer = new HashSet<string>(StringComparer.Ordinal);
            if (bay.AttachLinks is { } links)
                foreach (var link in links)
                    if (!link.IsSurface && MatchesOuterNode(link.NodeKey, spec.OuterNodeKeys))
                        outer.Add(link.OtherInstanceId);

            var enclosed = new List<string>();
            for (var i = 0; i < parts.Count; i++)
            {
                if (i == b || specs[i] is not null || parts[i].Fairing is not null
                    || outer.Contains(parts[i].PartInstanceId))
                    continue;
                if (BoxInside(parts[i], cubes[i], bay, toBay, centre, half, spec.LookupRadius)
                    || MountedInside(parts[i], bay, toBay, centre, half, spec.LookupRadius))
                    enclosed.Add(parts[i].PartInstanceId);
            }
            result.Add(new BayEnclosure(bay.PartInstanceId, spec.ClosedPosition, enclosed));
        }
        return result;
    }

    private sealed class SpecBox
    {
        public CargoBaySpec? Spec;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, SpecBox> SpecByDefinition = new();

    /// <summary>Plan 468: the bay data of a definition that animates one, read once per definition (every part of a 600-part craft was scanned for it on every stage press).</summary>
    private static CargoBaySpec? BaySpecOf(PartDefinition def) => SpecByDefinition.GetValue(def,
        static d => new SpecBox { Spec = AnimateGenericDeploy.HasModule(d) ? ReadSpec(d) : null }).Spec;

    // A craft file writes a stack key as "bottom" or "node_stack_bottom"; the config value is the short name.
    private static bool MatchesOuterNode(string linkKey, IReadOnlyList<string> outerKeys)
    {
        foreach (var k in outerKeys)
        {
            if (string.Equals(linkKey, k, StringComparison.Ordinal)
                || string.Equals(linkKey, "node_stack_" + k, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Plan 582: a part surface-attached to the bay (either side of the link) whose origin, its attach point, lies inside the closed box
    /// counts as inside even when its mesh pokes through the wall, as a sensor mounted on the curved inner wall does [H].
    /// </summary>
    private static bool MountedInside(CraftAssemblyPart part, CraftAssemblyPart bay, Quat toBay, Vec3 boxCentre, Vec3 boxHalf, double lookupRadius)
    {
        var linked = false;
        if (part.AttachLinks is { } own)
            foreach (var l in own)
                if (l.IsSurface && string.Equals(l.OtherInstanceId, bay.PartInstanceId, StringComparison.Ordinal))
                    linked = true;
        if (!linked && bay.AttachLinks is { } bayLinks)
            foreach (var l in bayLinks)
                if (l.IsSurface && string.Equals(l.OtherInstanceId, part.PartInstanceId, StringComparison.Ordinal))
                    linked = true;
        if (!linked)
            return false;
        var d = toBay.Rotate(part.LocalPose.Position - bay.LocalPose.Position) - boxCentre;
        return System.Math.Abs(d.X) <= boxHalf.X - SideInsetMetres
            && System.Math.Abs(d.Y) <= boxHalf.Y + EnclosureMarginMetres
            && System.Math.Abs(d.Z) <= boxHalf.Z - SideInsetMetres
            && d.Magnitude <= lookupRadius;
    }

    private static bool BoxInside(CraftAssemblyPart part, DragCube? cube, CraftAssemblyPart bay, Quat toBay,
        Vec3 boxCentre, Vec3 boxHalf, double lookupRadius)
    {
        // A part with no drag cube is never inside (plan 194 live check): those are lifting surfaces whose extent is
        // unknown, and the stock planes mount them on the bay's outside (the M3X Kylon's main wings, with gear and
        // elevons on them, read as "inside" when treated as a point at their origin).
        if (cube is null)
            return false;
        var rot = part.LocalPose.Rotation;
        var offsets = Corners(new Vec3(cube.Centre.X, cube.Centre.Y, cube.Centre.Z),
                new Vec3(cube.Extent.X * 0.5, cube.Extent.Y * 0.5, cube.Extent.Z * 0.5));
        foreach (var local in offsets)
        {
            var p = toBay.Rotate(part.LocalPose.Position + rot.Rotate(local) - bay.LocalPose.Position);
            var d = p - boxCentre;
            if (System.Math.Abs(d.X) > boxHalf.X - SideInsetMetres
                || System.Math.Abs(d.Y) > boxHalf.Y + EnclosureMarginMetres
                || System.Math.Abs(d.Z) > boxHalf.Z - SideInsetMetres
                || d.Magnitude > lookupRadius)
                return false;
        }
        return true;
    }

    private static Vec3[] Corners(Vec3 centre, Vec3 half)
    {
        var result = new Vec3[8];
        var n = 0;
        for (var sx = -1; sx <= 1; sx += 2)
            for (var sy = -1; sy <= 1; sy += 2)
                for (var sz = -1; sz <= 1; sz += 2)
                    result[n++] = centre + new Vec3(sx * half.X, sy * half.Y, sz * half.Z);
        return result;
    }

    /// <summary>
    /// Adds the parts inside every currently closed bay to <see cref="VesselDragOcclusion.ShieldedParts"/> (keeping what a closed
    /// fairing already put there). A bay with no entry in <paramref name="deployStates"/> is at fraction 0. Returns the input
    /// unchanged, with nothing allocated, when the vessel has no bays or none is closed with anything inside.
    /// </summary>
    public static VesselDragOcclusion Apply(VesselDragOcclusion occlusion,
        IReadOnlyDictionary<string, DeployState>? deployStates)
    {
        Guard.ThrowIfNull(occlusion);
        if (occlusion.Bays is not { Count: > 0 } bays)
            return occlusion;

        HashSet<string>? shielded = null;
        foreach (var bay in bays)
        {
            if (bay.EnclosedPartIds.Count == 0)
                continue;
            var fraction = deployStates is not null && deployStates.TryGetValue(bay.BayInstanceId, out var s)
                ? s.FractionTowardExtended : 0.0;
            if (!IsClosed(fraction, bay.ClosedPosition))
                continue;
            shielded ??= occlusion.ShieldedParts is { } existing
                ? new HashSet<string>(existing, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in bay.EnclosedPartIds)
                shielded.Add(id);
        }
        return shielded is null ? occlusion : occlusion with { ShieldedParts = shielded };
    }
}
