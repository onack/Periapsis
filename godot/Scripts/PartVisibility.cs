// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.Data.Parts;

namespace Periapsis.GodotHead;

/// <summary>
/// Which child objects of a part model are shown (plan 265): the engine shroud rule (a shroud shows only while something is stack-mounted
/// underneath, <c>HasStackChildBelow</c>) and then the part variant's <c>GAMEOBJECTS</c> (<see cref="PartVariantsData.VisibleObjects"/>,
/// the same call the Unity renderer makes). A variant that hides an object always wins; one that shows a shroud leaves it to the shroud rule.
/// </summary>
public static class PartVisibility
{
    /// <summary>The names of the engine shroud objects of a part (every jettison name of every <c>ModuleJettison</c>).</summary>
    public static HashSet<string> ShroudNames(PartDefinition definition) =>
        ShroudCache.GetValue(definition, ReadShroudNames);

    /// <summary>
    /// Plan 1745: the intact look of a wheel. Its broken object (<c>ModuleWheelDamage</c>'s <c>damagedTransformName</c>, <c>bustedwheel</c> on the TR-2L) is active in every
    /// stock model file, so a model that is not posed by <see cref="PartPoseNodes"/> draws the intact wheel and the broken one together. Hides it; a
    /// broken wheel shows it again through <c>PartPoseNodes.ApplyBroken</c>, so this is not called on a model that may be broken. Parts with no such object do nothing.
    /// </summary>
    public static void HideBrokenWheelObject(Node3D clone, PartDefinition definition)
    {
        if (BrokenNameCache.GetValue(definition, ReadBrokenName).Name is not { } brokenName)
            return;
        if (GodotClipTree.FindBelowIndexed(clone,brokenName) is { } broken)
            broken.Visible = false;
    }

    private sealed record BrokenName(string? Name);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, BrokenName> BrokenNameCache = new();

    private static BrokenName ReadBrokenName(PartDefinition definition) =>
        new(WheelPartData.TryParseWheel(definition, out var wheel) && !string.IsNullOrEmpty(wheel.DamagedTransformName) ? wheel.DamagedTransformName : null);

    // Plan 401: read once per part definition (it parsed the part's config for every part built); callers only read the set.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, HashSet<string>> ShroudCache = new();

    private static HashSet<string> ReadShroudNames(PartDefinition definition)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (EnginePartData.TryParseJettison(definition, out var jettisons))
        {
            foreach (var jettison in jettisons)
            {
                foreach (var name in jettison.JettisonNames)
                    names.Add(name);
            }
        }
        return names;
    }

    // Plan 456: what <see cref="Apply"/> last set on a model, so a part a staging keeps (nothing about its shrouds or variant changed) is not searched for its objects again: each search walks the
    // model's tree across the engine boundary, and a stage press asked it of every part that stayed (7 ms for 560 parts).
    private sealed class AppliedState
    {
        public bool Valid;
        public string? Variant;
        public bool BottomOccupied;
        public bool ShroudHidden;
        public IReadOnlyDictionary<string, string>? B9;
        /// <summary>Plan 1070: the part's cradle (<see cref="PartCradle"/>) left as a debris vessel of its own (the sim says so), so this model does not draw it.</summary>
        public bool CradleReleased;
        /// <summary>Plan 1070: this part is that released cradle: only the cradle object is drawn.</summary>
        public bool CradleOnly;
        /// <summary>Plan 1534: the comma separated model objects a module let go of (not drawn), and the objects this part IS (the only ones drawn).</summary>
        public string? JettisonedObjects, JettisonOnly;
        /// <summary>Plan 1763: the comma separated model objects a module of the part turned off (not drawn), as the sim reports them.</summary>
        public string? HiddenModelObjects;
    }

    /// <summary>
    /// Plan 1534: the generic debris spawn's two states. A part that let go of named objects (<paramref name="released"/>) does not draw them; the part that is those objects (<paramref name="only"/>, the debris
    /// vessel's one part) draws nothing but them (and the objects on the way to them and inside them).
    /// </summary>
    private static void ApplyJettisoned(Node3D clone, string? released, string? only)
    {
        if (released is null && only is null)
            return;
        var found = new List<Node3D>();
        if (released is not null)
        {
            GodotClipTree.FindAllBelow(clone, released.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), found);
            foreach (var node in found)
                node.Visible = false;
            return;
        }
        var names = new HashSet<string>(only!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);
        GodotClipTree.FindAllBelow(clone, names, found);
        if (found.Count == 0)
        {
            clone.Visible = false; // the objects are not in this model (inactive in the file, no variant shows them): the debris piece draws nothing, not the whole part
            return;
        }
        ShowOnly(clone, names, false);
    }

    private static bool ShowOnly(Node3D parent, HashSet<string> names, bool inside)
    {
        var any = false;
        foreach (var child in GodotClipTree.Children(parent))
        {
            var match = inside || names.Contains(new GodotClipTree().NameOf(child));
            var keep = ShowOnly(child, names, match) || match;
            child.Visible = keep;
            any |= keep;
        }
        return any;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, AppliedState> Applied = new();

    private sealed record CradleName(string? Name);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, CradleName> CradleCache = new();

    /// <summary><see cref="Apply"/> unless this model already shows exactly that (the same variant and the same occupancy under its bottom node).</summary>
    public static void ApplyIfChanged(Node3D clone, PartDefinition definition, string? variantName, bool bottomOccupied, IReadOnlyDictionary<string, string>? b9Choices = null,
        bool shroudHidden = false, bool cradleReleased = false, bool cradleOnly = false, string? jettisonedObjects = null, string? jettisonOnly = null,
        string? hiddenModelObjects = null)
    {
        if (Applied.TryGetValue(clone, out var memo) && memo.Valid && memo.BottomOccupied == bottomOccupied && memo.ShroudHidden == shroudHidden
            && string.Equals(memo.HiddenModelObjects, hiddenModelObjects, StringComparison.Ordinal)
            && memo.CradleReleased == cradleReleased && memo.CradleOnly == cradleOnly
            && string.Equals(memo.JettisonedObjects, jettisonedObjects, StringComparison.Ordinal) && string.Equals(memo.JettisonOnly, jettisonOnly, StringComparison.Ordinal)
            && string.Equals(memo.Variant, variantName, StringComparison.Ordinal) && B9PartSwitch.SameChoices(memo.B9, b9Choices))
            return;
        Apply(clone, definition, variantName, bottomOccupied, b9Choices, shroudHidden, cradleReleased, cradleOnly, jettisonedObjects, jettisonOnly, hiddenModelObjects);
    }

    /// <summary>
    /// Plan 1070: the cradle of a capsule is a real piece in the sim. A part that has released it (<paramref name="released"/>) does not draw the model's cradle object; the part that is the
    /// released cradle (<paramref name="only"/>, the debris vessel's one part) draws nothing but that object (every object of the model that is neither it, inside it nor on the path to it is hidden).
    /// </summary>
    private static void ApplyCradle(Node3D clone, PartDefinition definition, bool released, bool only)
    {
        if (!released && !only)
            return;
        if (CradleCache.GetValue(definition, d => new CradleName(PartCradle.ObjectName(d))).Name is not { } cradleName
            || GodotClipTree.Find(clone, cradleName) is not { } cradle)
            return;
        if (released)
        {
            cradle.Visible = false;
            return;
        }
        cradle.Visible = true;
        for (Node? up = cradle; up is not null && up != clone; up = up.GetParent())
        {
            if (up.GetParent() is not Node3D parent)
                break;
            foreach (var sibling in parent.GetChildren())
                if (sibling is Node3D other && other != up)
                    other.Visible = false;
        }
        for (Node? up = cradle.GetParent(); up is Node3D ancestor && up != clone.GetParent(); up = up.GetParent())
            ancestor.Visible = true;
    }

    /// <summary>
    /// Plan 1472: hides the objects a part's installed mods say are never drawn (plan 1525, <see cref="Periapsis.Data.Mods.ModPlugins.HiddenObjectsOf"/>: a mod's placeholder, such as the depth-mask disc of an air intake that the
    /// mod's own module turns into a depth mask that draws no colour). Plan 1788: and the objects the native mod layer's modules hide before anything is placed
    /// (<see cref="Periapsis.Sim.World.IExternalModuleProvider.PreviewHiddenObjects"/>), so the part-list preview does not draw the placeholder. Called once on a freshly built template, after its extra <c>MODEL</c> blocks are in. Returns how many were hidden.
    /// </summary>
    public static int HideDepthMasks(Node3D clone, PartDefinition definition)
    {
        var hidden = 0;
        foreach (var name in Periapsis.Data.Mods.ModPlugins.HiddenObjectsOf(definition))
        {
            if (GodotClipTree.FindBelowIndexed(clone,name) is { } mask)
            {
                mask.Visible = false;
                hidden++;
            }
        }
        if (Periapsis.Sim.World.ExternalModules.Provider is { } provider)
            foreach (var name in provider.PreviewHiddenObjects(definition))
            {
                if (GodotClipTree.FindBelowIndexed(clone,name) is { } mask)
                {
                    mask.Visible = false;
                    hidden++;
                }
            }
        return hidden;
    }

    /// <summary>How far, metres, a shroud may run past the bottom node before it is cut back (rounding of the model's own numbers).</summary>
    private const double ShroudOverhangToleranceMetres = 0.05;

    private const string ShroudOriginalMeta = "periapsis_shroud_original_transform";
    private const string ShroudExtentMeta = "periapsis_shroud_extent";

    /// <summary>
    /// Plan 775: a shroud ends at the part's bottom node, where the part under it is attached. The shroud meshes of the stock engines are authored with their own
    /// scale, and the Reliant's reached 12 cm past its bell and its node, so it was drawn over the top of whatever stood under it (the Swivel's ends on the node to a thousandth of a
    /// millimetre). A shroud that hangs lower than the node is scaled in height about its top until its lowest point is on the node; one that ends at or above it is left as authored.
    /// The scale starts from the transform the model came with (kept on the node), so applying it again does not shrink it twice.
    /// </summary>
    private static void EndShroudAtBottomNode(Node3D clone, Node3D shroud, string shroudName, PartDefinition definition, string? variantName)
    {
        if (!shroud.HasMeta(ShroudOriginalMeta))
            shroud.SetMeta(ShroudOriginalMeta, shroud.Transform);
        var original = shroud.GetMeta(ShroudOriginalMeta).AsTransform3D();
        shroud.Transform = original;
        if (BottomNodeY(definition, variantName, shroudName) is not { } nodeY)
            return;
        // The shroud's extent along the stack axis in the part's own frame (the holder's: the clone's transform carries the model's axes into it, and the part's nodes are given in it),
        // from the vertices of every mesh under it. The mesh bounds are not used: they are wider than what is drawn.
        var toHolder = Transform3D.Identity;
        for (var up = shroud.GetParent() as Node3D; up is not null; up = up.GetParent() as Node3D)
        {
            toHolder = up.Transform * toHolder;
            if (up == clone)
                break;
        }
        var axis = GodotFrames.Direction(new Periapsis.Sim.Math.Vec3(0, 1, 0)); // the stack axis: node_stack_* positions are along the part's Y
        double low, high;
        if (shroud.HasMeta(ShroudExtentMeta))
        {
            var kept = shroud.GetMeta(ShroudExtentMeta).AsVector2(); // the extent of the model as it came is the same every time
            low = kept.X;
            high = kept.Y;
        }
        else
        {
            low = double.PositiveInfinity;
            high = double.NegativeInfinity;
            ExtentAlong(shroud, toHolder * shroud.Transform, axis, ref low, ref high);
            shroud.SetMeta(ShroudExtentMeta, new Vector2((float)low, (float)high));
        }
        if (double.IsInfinity(low) || low >= nodeY - ShroudOverhangToleranceMetres || high <= nodeY)
            return;
        var factor = (float)((high - nodeY) / (high - low));
        var k = factor - 1f;
        var scale = new Basis(new Vector3(1 + k * axis.X * axis.X, k * axis.X * axis.Y, k * axis.X * axis.Z),
            new Vector3(k * axis.Y * axis.X, 1 + k * axis.Y * axis.Y, k * axis.Y * axis.Z),
            new Vector3(k * axis.Z * axis.X, k * axis.Z * axis.Y, 1 + k * axis.Z * axis.Z));
        var about = new Transform3D(scale, axis * (float)high * (1f - factor));
        shroud.Transform = toHolder.AffineInverse() * about * toHolder * original;
    }

    private static void ExtentAlong(Node3D node, Transform3D toHolder, Vector3 axis, ref double low, ref double high)
    {
        if (node is MeshInstance3D { Mesh: { } mesh })
        {
            for (var surface = 0; surface < mesh.GetSurfaceCount(); surface++)
            {
                foreach (var vertex in mesh.SurfaceGetArrays(surface)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                {
                    var h = (toHolder * vertex).Dot(axis);
                    low = Math.Min(low, h);
                    high = Math.Max(high, h);
                }
            }
        }
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D deeper)
                ExtentAlong(deeper, toHolder * deeper.Transform, axis, ref low, ref high);
        }
    }

    /// <summary>The Y of the part's stack node the shroud's <c>ModuleJettison</c> names as its bottom node (<c>bottom</c> is <c>node_stack_bottom</c>), or null for a jettison that names another side.</summary>
    private static double? BottomNodeY(PartDefinition definition, string? variantName, string shroudName)
    {
        if (!EnginePartData.TryParseJettison(definition, out var jettisons))
            return null;
        foreach (var jettison in jettisons)
        {
            if (Array.IndexOf(jettison.JettisonNames, shroudName) < 0 || !string.Equals(jettison.BottomNodeName, "bottom", StringComparison.Ordinal))
                continue;
            foreach (var node in definition.WithVariant(variantName).GetAttachmentNodes())
            {
                if (node.Key == "node_stack_bottom")
                    return node.PosY;
            }
        }
        return null;
    }

    /// <summary>Applies the shroud rule and then the variant to a freshly built part model. Names the model does not contain are skipped.</summary>
    /// <param name="clone">The part model's clone node.</param>
    /// <param name="variantName">The part's selected variant, or null for a part with none.</param>
    /// <param name="bottomOccupied">Whether something is stack-mounted under the part.</param>
    /// <param name="b9Choices">The part's saved B9 part switch subtypes (module id to <c>currentSubtype</c>, plan 678), or null for the defaults.</param>
    public static void Apply(Node3D clone, PartDefinition definition, string? variantName, bool bottomOccupied, IReadOnlyDictionary<string, string>? b9Choices = null,
        bool shroudHidden = false, bool cradleReleased = false, bool cradleOnly = false, string? jettisonedObjects = null, string? jettisonOnly = null,
        string? hiddenModelObjects = null)
    {
        var memo = Applied.GetOrCreateValue(clone);
        var previousHidden = memo.HiddenModelObjects;
        memo.HiddenModelObjects = hiddenModelObjects;
        memo.JettisonedObjects = jettisonedObjects;
        memo.JettisonOnly = jettisonOnly;
        memo.Variant = variantName;
        memo.BottomOccupied = bottomOccupied;
        memo.ShroudHidden = shroudHidden;
        memo.B9 = b9Choices;
        memo.CradleReleased = cradleReleased;
        memo.CradleOnly = cradleOnly;
        memo.Valid = true;
        RestoreModuleHidden(clone, hiddenModelObjects, previousHidden); // before the rules: what a module no longer hides goes back to the model's state, and the rules below then decide
        ApplyObjects(clone, definition, variantName, bottomOccupied, b9Choices, shroudHidden);
        ApplyCradle(clone, definition, cradleReleased, cradleOnly); // last: nothing the variant or a switch shows brings the cradle back
        ApplyJettisoned(clone, jettisonedObjects, jettisonOnly);
        ApplyModuleHiddenNow(clone, hiddenModelObjects); // plan 1763: last, so a module's hidden object is not drawn whatever the rules above show
    }

    /// <summary>Plan 1763: <see cref="ApplyModuleHidden"/> for a model that is already built, only when its set of hidden objects changed (the editor's refresh).</summary>
    public static void ApplyModuleHiddenIfChanged(Node3D clone, string? hidden)
    {
        var memo = Applied.GetOrCreateValue(clone);
        if (string.Equals(memo.HiddenModelObjects, hidden, StringComparison.Ordinal))
            return;
        var previous = memo.HiddenModelObjects;
        memo.HiddenModelObjects = hidden;
        ApplyModuleHidden(clone, hidden, previous);
    }

    /// <summary>
    /// Plan 1763: the model objects a part's modules changed (named by the sim, comma separated): a name is an object the module turned off (not drawn), a name with a
    /// leading <c>+</c> one it turned on although the model file has it off (drawn). An object the previous state changed and this one does not goes back to the
    /// model's own state (the opposite of its entry before). Writes only the objects named, so a part whose set did not change costs nothing here.
    /// </summary>
    private static void ApplyModuleHidden(Node3D clone, string? hidden, string? previous)
    {
        RestoreModuleHidden(clone, hidden, previous);
        ApplyModuleHiddenNow(clone, hidden);
    }

    /// <summary>
    /// The first half of <see cref="ApplyModuleHidden"/>: an object the previous set changed and this one does not goes back to the model's own state. <see cref="Apply"/> runs it BEFORE the
    /// shroud, B9 and variant rules, so those rules win over the model's own state (a vessel that stops being the controlled one gets no module sets any more: its restore ran after the B9
    /// rule and drew the two other profiles of Near Future's truss again, the owner's EVA report).
    /// </summary>
    private static void RestoreModuleHidden(Node3D clone, string? hidden, string? previous)
    {
        if (previous is null)
            return;
        var now = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries(hidden))
            now.Add(entry.TrimStart('+'));
        foreach (var entry in Entries(previous))
        {
            var name = entry.TrimStart('+');
            if (!now.Contains(name) && FindHiddenObject(clone, name) is { } back)
                back.Visible = !entry.StartsWith('+'); // the model's own state: a '+' entry was off in the file, a plain one was on
        }
    }

    private static void ApplyModuleHiddenNow(Node3D clone, string? hidden)
    {
        if (hidden is null)
            return;
        foreach (var entry in Entries(hidden))
            if (FindHiddenObject(clone, entry.TrimStart('+')) is { } node)
                node.Visible = entry.StartsWith('+');
    }

    /// <summary>
    /// Plan 1782: the model object a module names. The file's objects carry their name (<see cref="ModelBuilder.ModelNodeNameMeta"/>), but a part's root meshes are
    /// mesh nodes named after the object without it (<c>ModelBuilder.AddMeshes</c>): <see cref="GodotClipTree.FindBelow"/> does not see them, so a module that hid
    /// the stock <c>ends</c> or <c>sides</c> of a root-level object (Procedural Parts' tank) hid nothing. Those mesh nodes are found by name under the part's model.
    /// </summary>
    private static Node3D? FindHiddenObject(Node3D clone, string name) =>
        GodotClipTree.FindBelowIndexed(clone,name) ?? FindMeshBelow(clone, name);

    private static Node3D? FindMeshBelow(Node n, string name)
    {
        foreach (var child in n.GetChildren())
        {
            if (child is MeshInstance3D mesh && string.Equals(mesh.Name.ToString(), name, StringComparison.Ordinal))
                return mesh;
            if (child is Node3D && FindMeshBelow(child, name) is { } hit)
                return hit;
        }
        return null;
    }

    private static string[] Entries(string? list) =>
        list is null ? Array.Empty<string>() : list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void ApplyObjects(Node3D clone, PartDefinition definition, string? variantName, bool bottomOccupied, IReadOnlyDictionary<string, string>? b9Choices, bool shroudHidden)
    {
        var shrouds = ShroudNames(definition);
        foreach (var name in shrouds)
        {
            if (GodotClipTree.FindBelowIndexed(clone,name) is { } shroud)
            {
                shroud.Visible = bottomOccupied && !shroudHidden; // plan 930: the player's Shroud switch hides it too
                if (bottomOccupied && !shroudHidden)
                    EndShroudAtBottomNode(clone, shroud, name, definition, variantName);
            }
        }
        // Plan 673: the objects a B9 part switcher shows or hides in the bound subtype (a name the model does not contain is skipped).
        if (definition.WithB9Choices(b9Choices).B9State is { } b9)
        {
            foreach (var name in b9.HiddenTransforms)
                if (GodotClipTree.FindBelowIndexed(clone,name) is { } hidden)
                    hidden.Visible = false;
            foreach (var name in b9.ShownTransforms)
                if (GodotClipTree.FindBelowIndexed(clone,name) is { } shown)
                    shown.Visible = true;
        }
        // Plan 753: only the chosen mount layout's mesh of a ModuleDynamicNodes part is drawn (the engine plate carried the mounts of every layout at once).
        var layoutPart = definition.WithB9Choices(b9Choices);
        foreach (var name in DynamicNodesData.HiddenObjects(layoutPart))
            if (GodotClipTree.FindBelowIndexed(clone,name) is { } hiddenMount)
                hiddenMount.Visible = false;
        if (DynamicNodesData.ShownObject(layoutPart) is { } shownMountName && GodotClipTree.FindBelowIndexed(clone,shownMountName) is { } shownMount)
            shownMount.Visible = true;
        // Plan 330: a part with variants and no saved selection takes the default variant (before, none was applied and every object of every variant showed together:
        // the Terrier drew its tall and short shrouds, both trusses and the toroid at once, a grey shell round the bell).
        if (PartVariantsData.ReadPart(definition) is not { } variants)
            return;
        foreach (var pair in PartVariantsData.VisibleObjects(variants, variantName, shrouds))
        {
            if (GodotClipTree.FindBelowIndexed(clone,pair.Key) is { } node)
                node.Visible = pair.Value;
        }
    }
}
