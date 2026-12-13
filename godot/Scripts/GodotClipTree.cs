// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Godot;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// A built part model as the shared <see cref="IClipTree{TNode}"/> (plan 265): the nodes <see cref="ModelBuilder"/> made for the
/// model's objects, under the names the file gave them (<see cref="ModelBuilder.ModelNodeNameMeta"/>; Godot renames siblings that
/// share a name). Mesh and light children carry no such name and are not part of the tree, so it has the shape of the parsed
/// object tree, which is the tree the clip target rule is tested on.
/// </summary>
public readonly struct GodotClipTree : IClipTree<Node3D>
{
    public string NameOf(Node3D node) =>
        node.HasMeta(ModelBuilder.ModelNodeNameMeta) ? node.GetMeta(ModelBuilder.ModelNodeNameMeta).AsString() : node.Name.ToString();

    public int ChildCount(Node3D node) => Children(node).Count;

    public Node3D ChildAt(Node3D node, int index) => Children(node)[index];

    /// <summary>The model object nodes directly under <paramref name="node"/>.</summary>
    public static List<Node3D> Children(Node3D node)
    {
        var list = new List<Node3D>();
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D n && n.HasMeta(ModelBuilder.ModelNodeNameMeta))
                list.Add(n);
        }
        return list;
    }

    /// <summary>The first model object under (or at) <paramref name="root"/> with this name, or null.</summary>
    public static Node3D? Find(Node3D root, string? name)
    {
        // Plan 456: the shared walk (ClipTargets.FindDeep) asks for a node's children once to count them and again for every index, each ask marshalling all of them across the engine boundary:
        // a search of a part with a dozen objects made hundreds of calls, and every part a staging kept paid it for its shrouds and variants (10 ms of a stage press on a 600-part craft).
        // The same walk (the node, then its model-object children in order, depth first) with one ask per node.
        if (string.IsNullOrEmpty(name))
            return null;
        return FindIn(root, name);
    }

    /// <summary>
    /// Plan 1472: the first model object <b>below</b> <paramref name="root"/> with this name (the root itself never matches). A config that names an object to show or hide (a variant's
    /// <c>GAMEOBJECTS</c>, a B9 switch's transforms, a jettison name) means a part of the model, not its whole: the ReStock probe cores call their root object like the mesh under it
    /// (<c>HECS2</c>), and hiding "HECS2" for the gold variant hid the whole part (7 of the 1,428 parts of the modded test copy: five probe cores and two I-beams).
    /// </summary>
    public static Node3D? FindBelow(Node3D root, string? name)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        foreach (var child in root.GetChildren())
        {
            if (child is Node3D n && n.HasMeta(ModelBuilder.ModelNodeNameMeta) && FindIn(n, name) is { } hit)
                return hit;
        }
        return null;
    }

    // Plan 2329: one name index per part model. A stage press that releases a shroud looked up 40 names under 8 parts, each a walk of the part's tree through the engine
    // (0.15 to 0.37 ms a lookup). The index is the same pre-order walk once per model, and a lookup is a dictionary read.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, Dictionary<string, Node3D>> NameIndexes = new();

    private static readonly bool IndexCheck = System.Environment.GetEnvironmentVariable("PERIAPSIS_VIS_INDEX_CHECK") == "1";
    private static int _indexChecks;

    /// <summary>
    /// Plan 2329: <see cref="FindBelow"/> answered from a per-model name index (the first model object below <paramref name="root"/> with this name, in the same pre-order walk).
    /// A hit whose node was freed or is no longer below <paramref name="root"/> rebuilds the index once. A name the index does not hold is a miss, so code that adds model
    /// objects under a built model calls <see cref="Forget"/>. With <c>PERIAPSIS_VIS_INDEX_CHECK=1</c> every answer is also compared with <see cref="FindBelow"/>, and a difference is logged.
    /// </summary>
    public static Node3D? FindBelowIndexed(Node3D root, string? name)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        var answer = IndexedAnswer(root, name);
        if (IndexCheck)
            CheckAgainstWalk(root, name, answer);
        return answer;
    }

    /// <summary>Plan 2329: drops the index of a model that has had model objects added under it since it was built; the next indexed lookup builds it again.</summary>
    public static void Forget(Node3D root) => NameIndexes.Remove(root);

    private static Node3D? IndexedAnswer(Node3D root, string name)
    {
        var index = NameIndexes.GetValue(root, BuildNameIndex);
        if (!index.TryGetValue(name, out var hit))
            return null;
        if (IsBelow(hit, root))
            return hit;
        index = BuildNameIndex(root); // stale: the node was freed or moved out of the model
        NameIndexes.AddOrUpdate(root, index);
        return index.TryGetValue(name, out var rebuilt) ? rebuilt : null;
    }

    private static Dictionary<string, Node3D> BuildNameIndex(Node3D root)
    {
        var index = new Dictionary<string, Node3D>(System.StringComparer.Ordinal);
        AddNamesBelow(root, index);
        return index;
    }

    /// <summary>The model objects below <paramref name="node"/> in <see cref="FindBelow"/>'s order (pre-order, model-object children only); the first node of a name is kept.</summary>
    private static void AddNamesBelow(Node node, Dictionary<string, Node3D> index)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is not Node3D n || !n.HasMeta(ModelBuilder.ModelNodeNameMeta))
                continue;
            index.TryAdd(new GodotClipTree().NameOf(n), n);
            AddNamesBelow(n, index);
        }
    }

    private static bool IsBelow(Node3D node, Node root)
    {
        if (!GodotObject.IsInstanceValid(node))
            return false;
        for (Node? up = node.GetParent(); up is not null; up = up.GetParent())
            if (up == root)
                return true;
        return false;
    }

    private static void CheckAgainstWalk(Node3D root, string name, Node3D? answer)
    {
        var checks = ++_indexChecks;
        if (checks == 1 || checks % 1000 == 0)
            GD.Print($"[Periapsis.Godot] visibility index check: {checks} indexed lookups compared with FindBelow so far");
        var walked = FindBelow(root, name);
        if ((walked?.GetInstanceId() ?? 0) != (answer?.GetInstanceId() ?? 0))
            GD.PushError($"[Periapsis.Godot] visibility index differs from FindBelow for '{name}' under '{root.Name}': index {answer?.Name ?? "none"}, FindBelow {walked?.Name ?? "none"}");
    }

    /// <summary>Plan 1534: every model object <b>below</b> <paramref name="root"/> whose name is one of <paramref name="names"/> (a name may belong to several objects, the panels of a reactor), added to <paramref name="found"/>.</summary>
    public static void FindAllBelow(Node3D root, ICollection<string> names, List<Node3D> found)
    {
        foreach (var child in root.GetChildren())
        {
            if (child is not Node3D n || !n.HasMeta(ModelBuilder.ModelNodeNameMeta))
                continue;
            if (names.Contains(new GodotClipTree().NameOf(n)))
                found.Add(n);
            else
                FindAllBelow(n, names, found);
        }
    }

    private static Node3D? FindIn(Node3D node, string name)
    {
        if (string.Equals(new GodotClipTree().NameOf(node), name, System.StringComparison.Ordinal))
            return node;
        foreach (var child in node.GetChildren())
        {
            if (child is Node3D n && n.HasMeta(ModelBuilder.ModelNodeNameMeta) && FindIn(n, name) is { } hit)
                return hit;
        }
        return null;
    }
}
