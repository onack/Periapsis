// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1563: a part whose attachment nodes are <c>NODE { name; transform; size }</c> blocks gets nodes at the named model transform (position and direction, the MODEL scale applied).</summary>
public class TransformPlacedNodesTests
{
    private readonly ITestOutputHelper _out;
    public TransformPlacedNodesTests(ITestOutputHelper o) => _out = o;

    private const string PartText = @"PART
{
 name = scopeSmall
 MODEL
 {
  model = Test/Scope
  scale = 0.5, 0.5, 0.5
 }
 NODE { name = top
  transform = Node.Stack.Top
  size = 2
  method = FIXED_JOINT }
 NODE { name = bottom
  transform = Node.Stack.Bottom
  size = 2 }
 NODE { name = missing
  transform = Node.Nowhere }
 rescaleFactor = 1.0
 scale = 1
 mass = 1
 attachRules = 1,0,1,1,0
}
PART
{
 name = lineWins
 MODEL { model = Test/Scope }
 node_stack_top = 0,9,0,0,1,0,1
 NODE { name = top
  transform = Node.Stack.Top }
 rescaleFactor = 1.0
 mass = 1
}";

    private static ObjectNode Obj(string name, float[] pos, float[] rot, params ObjectNode[] children) =>
        new(name, pos, rot, new float[] { 1, 1, 1 }, Array.Empty<MeshData>(), children);

    private static readonly float[] Identity = { 0, 0, 0, 1 };
    private static readonly float S = (float)Math.Sqrt(0.5);

    /// <summary>A root with a grouping object (offset 0,1,0, scale 1) holding the top node (0,1,0 above it, turned so forward is +Y) and the bottom node (0,-1,0 below it, forward -Y).</summary>
    private static ObjectNode Model() =>
        Obj("model", new float[] { 0, 0, 0 }, Identity,
            Obj("group", new float[] { 0, 1, 0 }, Identity,
                Obj("Node.Stack.Top", new float[] { 0, 1, 0 }, new[] { -S, 0, 0, S }),
                Obj("Node.Stack.Bottom", new float[] { 0, -3, 0 }, new[] { S, 0, 0, S })));

    private static PartDefinition Resolved(string name)
    {
        var part = PartCatalogue.FromText(PartText).ByName[name];
        part.SetDynamicNodePoints(DynamicNodesData.PointsFromModel(Model(), TransformPlacedNodes.BlocksOf(part).Select(b => (b.Name, b.Transform)).ToList(), part));
        return part;
    }

    [Fact]
    public void Blocks_name_the_transform_and_size_and_a_part_without_blocks_has_none()
    {
        // Plan 2218 merge: a part with no points has no nodes (was Without_points_the_part_has_no_nodes) runs here.
        Without_points_the_part_has_no_nodes();

        var part = PartCatalogue.FromText(PartText).ByName["scopeSmall"];
        Assert.Equal(new[] { "top", "bottom", "missing" }, TransformPlacedNodes.BlocksOf(part).Select(b => b.Name));
        Assert.Equal(2, TransformPlacedNodes.BlocksOf(part)[0].Size);
        Assert.Null(TransformPlacedNodes.BlocksOf(part)[2].Size);
    }

    private static void Without_points_the_part_has_no_nodes()
    {
        Assert.Empty(PartCatalogue.FromText(PartText).ByName["scopeSmall"].GetAttachmentNodes());
    }

    [Fact]
    public void Nodes_stand_at_the_transform_with_the_model_scale_applied_and_point_along_its_forward_axis()
    {
        // Plan 2218 merge: the same-key line case (was A_node_line_of_the_same_key_keeps_the_line) runs here.
        A_node_line_of_the_same_key_keeps_the_line();

        var nodes = Resolved("scopeSmall").GetAttachmentNodes();
        Assert.Equal(new[] { "node_stack_top", "node_stack_bottom" }, nodes.Select(n => n.Key)); // the block whose object does not exist offers none
        var top = nodes[0];
        Assert.InRange(top.PosY, 0.999, 1.001); // (1 + 1) x 0.5 MODEL scale
        Assert.InRange(top.PosX, -1e-6, 1e-6);
        Assert.InRange(top.DirY, 0.999, 1.001);
        Assert.Equal(2, top.SizeClass);
        var bottom = nodes[1];
        Assert.InRange(bottom.PosY, -1.001, -0.999); // (1 - 3) x 0.5
        Assert.InRange(bottom.DirY, -1.001, -0.999);
    }

    private static void A_node_line_of_the_same_key_keeps_the_line()
    {
        var nodes = Resolved("lineWins").GetAttachmentNodes();
        var top = Assert.Single(nodes);
        Assert.InRange(top.PosY, 8.999, 9.001);
    }

    private static (int Parts, int Nodes, int Before) CountIn(string root, string label, ITestOutputHelper output, bool dump)
    {
        var catalogue = PartCatalogue.FromDirectory(Path.Combine(root, "GameData"), SearchOption.AllDirectories).Catalogue;
        var with = catalogue.Parts.Where(p => TransformPlacedNodes.BlocksOf(p).Count > 0).ToList();
        var before = with.ToDictionary(p => p.Name, p => p.GetAttachmentNodes().Count);
        DynamicNodesData.ResolvePoints(with, root);
        var after = with.Sum(p => p.GetAttachmentNodes().Count);
        output.WriteLine($"{label}: {with.Count} of {catalogue.Parts.Count} parts use transform-placed NODE blocks; nodes before {before.Values.Sum()}, after {after}");
        if (dump)
            foreach (var p in with)
                output.WriteLine($"  {p.Name}: {before[p.Name]} -> {p.GetAttachmentNodes().Count} (blocks {TransformPlacedNodes.BlocksOf(p).Count})");
        return (with.Count, after, before.Values.Sum());
    }

    [InstallFact]
    [Trait("Tier", "Install")]
    public void Reference_install_count_of_parts_with_transform_placed_nodes()
    {
        if (KspCorpus.InstallRoot is not { Length: > 0 } root)
            return;
        var (parts, after, before) = CountIn(root, "reference install", _out, true);
        Assert.True(after >= before);
        Assert.True(parts >= 0);
    }

    [ModFact("DMagicOrbitalScience")]
    [Trait("Tier", "Install")]
    public void Mods_install_small_signals_satellite_gets_its_two_nodes()
    {
        var root = ModTier.RootRequired("DMagicOrbitalScience");
        var (parts, after, before) = CountIn(root, "mods install", _out, true);
        Assert.True(parts > 0);
        Assert.True(after > before);
        var catalogue = PartCatalogue.FromDirectory(Path.Combine(root, "GameData", "DMagicOrbitalScience", "OversizeScience"), SearchOption.AllDirectories).Catalogue;
        var small = catalogue.Parts.Single(p => p.Name == "dmSIGINT.Small");
        DynamicNodesData.ResolvePoints(new[] { small }, root);
        var nodes = small.GetAttachmentNodes();
        foreach (var n in nodes)
            _out.WriteLine($"{n.Key} pos {n.PosX:F3},{n.PosY:F3},{n.PosZ:F3} dir {n.DirX:F3},{n.DirY:F3},{n.DirZ:F3} size {n.SizeClass}");
        var top = nodes.Single(n => n.Key == "node_stack_top");
        var bottom = nodes.Single(n => n.Key == "node_stack_bottom");
        Assert.Equal(2, top.SizeClass);
        Assert.True(top.PosY > bottom.PosY);
        Assert.True(top.DirY > 0.9 && bottom.DirY < -0.9);
    }
}
