// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 747: a decoupler cuts at its explosive node, root or not; the part there leaves and the decoupler stays.</summary>
public class RootDecoupler747Tests
{
    private static Dictionary<string, PartDefinition> Catalogue() => new(StringComparer.Ordinal)
    {
        ["decBottom"] = PartDefinition.Parse("PART\n{\n    name = decBottom\n    mass = 0.1\n    MODULE\n    {\n        name = ModuleDecouple\n        explosiveNodeID = bottom\n    }\n}"),
        ["decTop"] = PartDefinition.Parse("PART\n{\n    name = decTop\n    mass = 0.1\n    MODULE\n    {\n        name = ModuleDecouple\n        explosiveNodeID = top\n    }\n}"),
        ["decOmni"] = PartDefinition.Parse("PART\n{\n    name = decOmni\n    mass = 0.1\n    MODULE\n    {\n        name = ModuleDecouple\n        explosiveNodeID = bottom\n        isOmniDecoupler = true\n    }\n}"),
        ["tank"] = PartDefinition.Parse("PART\n{\n    name = tank\n    mass = 1\n}"),
    };

    private static CraftAssemblyPart P(string id, string name, double y, string? parent, params (string Node, string Other)[] links) =>
        new(id, name, new Pose(new Vec3(0, y, 0), Quat.Identity), 1.0, ParentInstanceId: parent,
            AttachLinks: links.Select(l => new CraftAttachLink("node_stack_" + l.Node, l.Other, false)).ToList());

    private static SimWorld World(CraftAssemblyPart[] parts)
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, "V"),
            partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        return world;
    }

    private static int Split(SimWorld world, CraftAssemblyPart[] parts, params string[] decouplers)
    {
        var cuts = DemoFreePlaySession.ExplosiveCuts(parts, decouplers, Catalogue());
        return world.DecouplerSplit(0, decouplers, cutByDecouplerId: cuts);
    }

    private static string[] Ids(Periapsis.Sim.World.WorldVessel v) => v.AssemblyParts!.Select(p => p.PartInstanceId).OrderBy(x => x, StringComparer.Ordinal).ToArray();

    [Fact]
    public void Root_decoupler_with_child_at_explosive_node_sends_the_child_away()
    {
        var parts = new[]
        {
            P("dec", "decBottom", 2, null, ("bottom", "t1"), ("top", "t0")),
            P("t0", "tank", 4, "dec", ("bottom", "dec")),
            P("t1", "tank", 0, "dec", ("top", "dec")),
            P("t2", "tank", -2, "t1", ("top", "t1")),
        };
        var world = World(parts);
        Assert.Equal(1, Split(world, parts, "dec"));
        Assert.Equal(new[] { "dec", "t0" }, Ids(world.Vessels[0]));
        Assert.Equal(new[] { "t1", "t2" }, Ids(world.Vessels[1]));
    }

    [Fact]
    public void Root_decoupler_with_children_on_both_nodes_cuts_only_the_explosive_side()
    {
        var parts = new[]
        {
            P("dec", "decTop", 2, null, ("bottom", "t1"), ("top", "t0")),
            P("t0", "tank", 4, "dec", ("bottom", "dec")),
            P("t1", "tank", 0, "dec", ("top", "dec")),
        };
        var world = World(parts);
        Assert.Equal(1, Split(world, parts, "dec"));
        Assert.Equal(new[] { "dec", "t1" }, Ids(world.Vessels[0]));
        Assert.Equal(new[] { "t0" }, Ids(world.Vessels[1]));
    }

    [Fact]
    public void Non_root_decoupler_cuts_at_its_explosive_node_whichever_way_it_faces()
    {
        // Explosive node facing its child: the parent keeps the decoupler.
        var childParts = new[]
        {
            P("pod", "tank", 6, null, ("bottom", "dec")),
            P("dec", "decBottom", 4, "pod", ("top", "pod"), ("bottom", "t1")),
            P("t1", "tank", 2, "dec", ("top", "dec")),
        };
        var childWorld = World(childParts);
        Assert.Equal(1, Split(childWorld, childParts, "dec"));
        Assert.Equal(new[] { "dec", "pod" }, Ids(childWorld.Vessels[0]));
        Assert.Equal(new[] { "t1" }, Ids(childWorld.Vessels[1]));

        // Explosive node facing its parent: the decoupler leaves with its subtree.
        var parentParts = new[]
        {
            P("pod", "tank", 6, null, ("bottom", "dec")),
            P("dec", "decTop", 4, "pod", ("top", "pod"), ("bottom", "t1")),
            P("t1", "tank", 2, "dec", ("top", "dec")),
        };
        var parentWorld = World(parentParts);
        Assert.Equal(1, Split(parentWorld, parentParts, "dec"));
        Assert.Equal(new[] { "pod" }, Ids(parentWorld.Vessels[0]));
        Assert.Equal(new[] { "dec", "t1" }, Ids(parentWorld.Vessels[1]));
    }

    [Fact]
    public void Omni_decoupler_separates_both_sides_root_or_not()
    {
        var parts = new[]
        {
            P("pod", "tank", 6, null, ("bottom", "dec")),
            P("dec", "decOmni", 4, "pod", ("top", "pod"), ("bottom", "t1")),
            P("t1", "tank", 2, "dec", ("top", "dec")),
        };
        var world = World(parts);
        Assert.Equal(2, Split(world, parts, "dec"));
        Assert.Equal(3, world.Vessels.Count);
        Assert.Equal(new[] { "pod" }, Ids(world.Vessels[0]));
        Assert.Contains(world.Vessels.Skip(1), v => Ids(v).SequenceEqual(new[] { "dec" }));
        Assert.Contains(world.Vessels.Skip(1), v => Ids(v).SequenceEqual(new[] { "t1" }));

        var rootParts = new[]
        {
            P("dec", "decOmni", 2, null, ("bottom", "t1"), ("top", "t0")),
            P("t0", "tank", 4, "dec", ("bottom", "dec")),
            P("t1", "tank", 0, "dec", ("top", "dec")),
        };
        var rootWorld = World(rootParts);
        Assert.Equal(2, Split(rootWorld, rootParts, "dec"));
        Assert.Equal(new[] { "dec" }, Ids(rootWorld.Vessels[0]));
    }

    [Fact]
    public void A_symmetry_group_fires_together()
    {
        var parts = new[]
        {
            P("core", "tank", 4, null, ("bottom", "decA")),
            P("decA", "decBottom", 2, "core", ("top", "core"), ("bottom", "tA")),
            P("tA", "tank", 0, "decA", ("top", "decA")),
            P("decB", "decBottom", 2, "core", ("top", "core"), ("bottom", "tB")),
            P("tB", "tank", 0, "decB", ("top", "decB")),
        };
        var world = World(parts);
        Assert.Equal(2, Split(world, parts, "decA", "decB"));
        Assert.Equal(new[] { "core", "decA", "decB" }, Ids(world.Vessels[0]));
    }
}
