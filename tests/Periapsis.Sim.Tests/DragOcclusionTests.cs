// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for plan 048: drag occlusion (per-part face area reductions from the attachment graph)
/// and drag-cube label choice (fallback when "Default" is absent).
/// </summary>
public class DragOcclusionTests
{
    // -- Helpers --

    private static PhysicsConfig Physics() => DragCubeSamplerTests.Fixture();

    private static DragCube MakeCube(string label, double area = 1.0, double coeff = 0.5)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area, coeff, 0.5);
        return new DragCube(label, faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    private static PartDragCubes MakePartCubes(string partName, params DragCube[] cubes)
        => new($"url/{partName}", cubes);

    /// <summary>
    /// Create a minimal PartDefinition with the given attachment nodes.
    /// Each node is specified as (key, posX,posY,posZ, dirX,dirY,dirZ).
    /// </summary>
    private static PartDefinition MakePartDef(string name,
        params (string key, string value)[] nodes)
    {
        var children = new List<ConfigElement> { new ConfigPair("name", name) };
        foreach (var (key, value) in nodes)
            children.Add(new ConfigPair(key, value));
        var sourceNode = new ConfigNode("PART", children);
        return new PartDefinition(name, 1.0, name, "Parts", null, sourceNode);
    }

    private static PartDefinition MakePartDefWithNodes(string name,
        params (string key, double dx, double dy, double dz)[] nodes)
    {
        var pairs = new (string key, string value)[nodes.Length];
        for (var i = 0; i < nodes.Length; i++)
        {
            var (key, dx, dy, dz) = nodes[i];
            pairs[i] = (key, $"0,0,0,{dx},{dy},{dz}");
        }
        return MakePartDef(name, pairs);
    }

    private static CraftAssemblyPart MakePart(string id, string name, Pose pose,
        params CraftAttachLink[] links)
        => new(id, name, pose, 1.0, AttachLinks: links.Length == 0 ? null : links);

    private static CraftAttachLink Stack(string nodeKey, string otherId) => new(nodeKey, otherId, false);

    private static CraftAttachLink Surface(string otherId) => new("node_attach", otherId, true);

    private static IReadOnlyDictionary<string, double[]> Reductions(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, PartDefinition> catalogue,
        IReadOnlyDictionary<string, PartDragCubes> dragCubes)
        => DragOcclusion.Compute(parts, catalogue, dragCubes, "Default").FaceAreaReductions;

    private static IReadOnlyDictionary<string, PartDefinition> MakeCatalogue(
        params PartDefinition[] defs)
    {
        var dict = new Dictionary<string, PartDefinition>(StringComparer.Ordinal);
        foreach (var def in defs)
            dict[def.Name] = def;
        return dict;
    }

    private static IReadOnlyDictionary<string, PartDragCubes> MakeDragCubes(
        params (string partName, PartDragCubes cubes)[] entries)
    {
        var dict = new Dictionary<string, PartDragCubes>(StringComparer.Ordinal);
        foreach (var (name, cubes) in entries)
            dict[name] = cubes;
        return dict;
    }

    // -- Occlusion tests --

    private static PartDefinition Cylinder(string name = "cylinder") => MakePartDefWithNodes(name,
        ("node_stack_top", 0, 1, 0),
        ("node_stack_bottom", 0, -1, 0));

    [Fact]
    public void StackedCylinders_EachLosesOneEndFace()
    {
        // Child on top of parent. Both parts list the contact, as a craft file does.
        var catalogue = MakeCatalogue(Cylinder());
        var dragCubes = MakeDragCubes(("cylinder", MakePartCubes("cylinder", MakeCube("Default", area: 1.0))));

        var parent = MakePart("parent", "cylinder", new Pose(Vec3.Zero, Quat.Identity),
            Stack("node_stack_top", "child"));
        var child = MakePart("child", "cylinder", new Pose(new Vec3(0, 2, 0), Quat.Identity),
            Stack("node_stack_bottom", "parent"));

        var reductions = Reductions(new[] { parent, child }, catalogue, dragCubes);

        Assert.Equal(1.0, reductions["child"][3], 6);  // -Y
        Assert.Equal(1.0, reductions["parent"][2], 6); // +Y
        Assert.Equal(0.0, reductions["child"][2], 6);
        Assert.Equal(0.0, reductions["parent"][3], 6);
    }

    [Fact]
    public void NarrowOnWide_WideKeepsDifference()
    {
        var catalogue = MakeCatalogue(
            MakePartDefWithNodes("narrow", ("node_stack_bottom", 0, -1, 0)),
            MakePartDefWithNodes("wide", ("node_stack_top", 0, 1, 0)));
        var dragCubes = MakeDragCubes(
            ("narrow", MakePartCubes("narrow", MakeCube("Default", area: 0.5))),
            ("wide", MakePartCubes("wide", MakeCube("Default", area: 2.0))));

        var parent = MakePart("wide_1", "wide", new Pose(Vec3.Zero, Quat.Identity),
            Stack("node_stack_top", "narrow_1"));
        var child = MakePart("narrow_1", "narrow", new Pose(new Vec3(0, 2, 0), Quat.Identity),
            Stack("node_stack_bottom", "wide_1"));

        var reductions = Reductions(new[] { parent, child }, catalogue, dragCubes);

        Assert.Equal(0.5, reductions["narrow_1"][3], 6);
        Assert.Equal(0.5, reductions["wide_1"][2], 6); // keeps 2.0 - 0.5 exposed
    }

    [Fact]
    public void FlippedPart_CorrectFaceOccluded()
    {
        // Child flipped 180 deg about X, attached by its TOP node onto the parent's top. Its top
        // node points -Y in the assembly frame, i.e. toward the parent. The child's +Y face (its
        // top, in its own frame) must be the occluded one, and the parent's +Y face.
        var catalogue = MakeCatalogue(Cylinder("part"));
        var dragCubes = MakeDragCubes(("part", MakePartCubes("part", MakeCube("Default", area: 1.0))));

        var flip = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI);
        var parent = MakePart("parent", "part", new Pose(Vec3.Zero, Quat.Identity),
            Stack("node_stack_top", "child"));
        var child = MakePart("child", "part", new Pose(new Vec3(0, 2, 0), flip),
            Stack("node_stack_top", "parent"));

        var reductions = Reductions(new[] { parent, child }, catalogue, dragCubes);

        Assert.Equal(1.0, reductions["child"][2], 6);
        Assert.Equal(0.0, reductions["child"][3], 6);
        Assert.Equal(1.0, reductions["parent"][2], 6);
    }

    [Fact]
    public void RadialChild_OnlyChildFaceOccluded()
    {
        var catalogue = MakeCatalogue(
            MakePartDefWithNodes("radial", ("node_attach", -1, 0, 0)),
            MakePartDefWithNodes("tank", ("node_stack_top", 0, 1, 0)));
        var dragCubes = MakeDragCubes(
            ("radial", MakePartCubes("radial", MakeCube("Default", area: 0.3))),
            ("tank", MakePartCubes("tank", MakeCube("Default", area: 1.5))));

        var parent = MakePart("tank_1", "tank", new Pose(Vec3.Zero, Quat.Identity));
        var child = MakePart("radial_1", "radial", new Pose(new Vec3(2, 0, 0), Quat.Identity),
            Surface("tank_1"));

        var reductions = Reductions(new[] { parent, child }, catalogue, dragCubes);

        Assert.Equal(0.3, reductions["radial_1"][1], 6); // -X
        Assert.False(reductions.ContainsKey("tank_1"));
    }

    [Fact]
    public void LonePart_NoReductions()
    {
        var catalogue = MakeCatalogue(Cylinder("solo"));
        var dragCubes = MakeDragCubes(("solo", MakePartCubes("solo", MakeCube("Default", area: 1.0))));

        var solo = MakePart("solo_1", "solo", new Pose(Vec3.Zero, Quat.Identity));

        Assert.Empty(Reductions(new[] { solo }, catalogue, dragCubes));
    }

    [Fact]
    public void LinkToDepartedPart_FaceExposedAgain()
    {
        // After staging, the part below is gone from the vessel; its old link must not occlude.
        var catalogue = MakeCatalogue(Cylinder());
        var dragCubes = MakeDragCubes(("cylinder", MakePartCubes("cylinder", MakeCube("Default", area: 1.0))));

        var remaining = MakePart("upper", "cylinder", new Pose(Vec3.Zero, Quat.Identity),
            Stack("node_stack_bottom", "lower_gone"));

        Assert.Empty(Reductions(new[] { remaining }, catalogue, dragCubes));
    }

    [Fact]
    public void PartWithoutDefaultCube_OccludedThroughFallbackLabel()
    {
        // The launch.craft engine has only Fairing;Clean. Occlusion must use the label the sampler
        // will use, not look up "Default" and silently skip the contact.
        var catalogue = MakeCatalogue(Cylinder("tank"), MakePartDefWithNodes("engine",
            ("node_stack_top", 0, 1, 0), ("node_stack_bottom", 0, -1, 0)));
        var dragCubes = MakeDragCubes(
            ("tank", MakePartCubes("tank", MakeCube("Default", area: 1.2))),
            ("engine", MakePartCubes("engine", MakeCube("Fairing", area: 2.0), MakeCube("Clean", area: 1.0))));

        var tank = MakePart("tank_1", "tank", new Pose(Vec3.Zero, Quat.Identity),
            Stack("node_stack_bottom", "engine_1"));
        var engine = MakePart("engine_1", "engine", new Pose(new Vec3(0, -2, 0), Quat.Identity),
            Stack("node_stack_top", "tank_1"));

        var result = DragOcclusion.Compute(new[] { tank, engine }, catalogue, dragCubes, "Default");

        Assert.Equal("Clean", result.CubeLabels["engine_1"]);
        Assert.Equal(1.0, result.FaceAreaReductions["tank_1"][3], 6);   // min(1.2, 1.0)
        Assert.Equal(1.0, result.FaceAreaReductions["engine_1"][2], 6);
    }

    [Fact]
    public void FairingPart_WithPartOnFairingNode_UsesFairingLabel()
    {
        var catalogue = MakeCatalogue(Cylinder("engine"), Cylinder("decoupler"));
        var dragCubes = MakeDragCubes(
            ("engine", MakePartCubes("engine", MakeCube("Fairing", area: 2.0), MakeCube("Clean", area: 1.0))),
            ("decoupler", MakePartCubes("decoupler", MakeCube("Default", area: 1.0))));

        var engine = MakePart("engine_1", "engine", new Pose(Vec3.Zero, Quat.Identity),
            Stack("node_stack_bottom", "dec_1"));
        var decoupler = MakePart("dec_1", "decoupler", new Pose(new Vec3(0, -2, 0), Quat.Identity),
            Stack("node_stack_top", "engine_1"));

        var withBelow = DragOcclusion.Compute(new[] { engine, decoupler }, catalogue, dragCubes, "Default");
        var alone = DragOcclusion.Compute(new[] { engine }, catalogue, dragCubes, "Default");

        Assert.Equal("Fairing", withBelow.CubeLabels["engine_1"]);
        Assert.Equal("Clean", alone.CubeLabels["engine_1"]);
    }

    [Fact]
    public void CraftFileNodeIds_MapToDefinitionKeys()
    {
        // Craft files write short node ids; occlusion must still find the definition's nodes.
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = pod_1
            	pos = 0,2,0
            	rot = 0,0,0,1
            	link = tank_2
            	attN = bottom,tank_2
            }
            PART
            {
            	part = tank_2
            	pos = 0,0,0
            	rot = 0,0,0,1
            	link = fin_3
            	attN = top,pod_1
            }
            PART
            {
            	part = fin_3
            	pos = 1,0,0
            	rot = 0,0,0,1
            	srfN = srfAttach,tank_2
            }
            """);
        var assembly = CraftAssembly.Build(craft, (IReadOnlyDictionary<string, PartDefinition>?)null);

        Assert.Equal(new CraftAttachLink("node_stack_bottom", "tank_2", false), assembly.Parts[0].AttachLinks![0]);
        Assert.Equal(new CraftAttachLink("node_stack_top", "pod_1", false), assembly.Parts[1].AttachLinks![0]);
        Assert.Equal(new CraftAttachLink("node_attach", "tank_2", true), assembly.Parts[2].AttachLinks![0]);
    }

    [Fact]
    public void EditorWrittenCraft_OneSidedParentNodeKeys_OccludeFacingFaces()
    {
        // The Periapsis assembly editor writes `attN = <parent's node>,<parent>` on the child only
        // (launch.craft: the tank lists node_stack_bottom, the pod's node). Reading that key as the
        // tank's own node occluded the tank's bottom instead of its top.
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = pod_1
            	pos = 0,2,0
            	rot = 0,0,0,1
            	link = tank_2
            }
            PART
            {
            	part = tank_2
            	pos = 0,0,0
            	rot = 0,0,0,1
            	link = eng_3
            	attN = node_stack_bottom,pod_1
            }
            PART
            {
            	part = eng_3
            	pos = 0,-2,0
            	rot = 0,0,0,1
            	attN = node_stack_bottom,tank_2
            }
            """);
        var assembly = CraftAssembly.Build(craft, (IReadOnlyDictionary<string, PartDefinition>?)null);
        var catalogue = MakeCatalogue(Cylinder("pod"), Cylinder("tank"), Cylinder("eng"));
        var cube = MakePartCubes("c", MakeCube("Default", area: 1.0));
        var dragCubes = MakeDragCubes(("pod", cube), ("tank", cube), ("eng", cube));

        var reductions = Reductions(assembly.Parts, catalogue, dragCubes);

        Assert.Equal(1.0, reductions["pod_1"][3], 6);  // pod bottom
        Assert.Equal(0.0, reductions["pod_1"][2], 6);  // pod nose open
        Assert.Equal(1.0, reductions["tank_2"][2], 6); // tank top
        Assert.Equal(1.0, reductions["tank_2"][3], 6); // tank bottom
        Assert.Equal(1.0, reductions["eng_3"][2], 6);  // engine top
        Assert.Equal(0.0, reductions["eng_3"][3], 6);  // engine tail open
    }

    [Fact]
    public void EditorWrittenCraft_StockAttN_OccludesSameFacesAsOneSidedConvention()
    {
        // 051: the editor now writes `attN = <own node>,<other>` on both parts of a stack contact.
        // The same pod/tank/engine stack must occlude exactly the faces the one-sided test above
        // expects: both conventions describe one physical stack.
        var partCatalogue = PartCatalogue.FromText(@"
PART
{
    name = pod
    mass = 1
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
}
PART
{
    name = tank
    mass = 1
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
}
PART
{
    name = eng
    mass = 1
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
}
");
        Assert.True(AttachmentNode.TryParse("node_stack_top", "0,1,0,0,1,0", out var top));
        Assert.True(AttachmentNode.TryParse("node_stack_bottom", "0,-1,0,0,-1,0", out var bottom));
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("pod", massTonnes: 1.0);
        var tankId = draft.Attach(podId, bottom, "tank", top, childMassTonnes: 1.0);
        draft.Attach(tankId, bottom, "eng", top, childMassTonnes: 1.0);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, partCatalogue, "Stack");
        Assert.Equal(2, doc.Parts[1].GetValues("attN").Count); // tank lists pod and engine

        var assembly = CraftAssembly.Build(doc, partCatalogue);
        var cube = MakePartCubes("c", MakeCube("Default", area: 1.0));
        var dragCubes = MakeDragCubes(("pod", cube), ("tank", cube), ("eng", cube));
        var reductions = Reductions(assembly.Parts, partCatalogue.ByName, dragCubes);

        var pod = doc.Parts[0].PartValue;
        var tank = doc.Parts[1].PartValue;
        var eng = doc.Parts[2].PartValue;
        Assert.Equal(1.0, reductions[pod][3], 6);  // pod bottom
        Assert.Equal(0.0, reductions[pod][2], 6);  // pod nose open
        Assert.Equal(1.0, reductions[tank][2], 6); // tank top
        Assert.Equal(1.0, reductions[tank][3], 6); // tank bottom
        Assert.Equal(1.0, reductions[eng][2], 6);  // engine top
        Assert.Equal(0.0, reductions[eng][3], 6);  // engine tail open
    }

    [Fact]
    public void CapsuleBottomLift_OffWhileBottomNodeCarriesAPart()
    {
        // Plan 049: nodeEnabled + attachNodeName = bottom. The pod's lift acts only while nothing
        // is attached below it (launch.craft: the tank hangs off it, so the pod must not lift).
        var catalogue = MakeCatalogue(Cylinder("pod"), Cylinder("tank"));
        var cube = MakePartCubes("c", MakeCube("Default", area: 1.0));
        var dragCubes = MakeDragCubes(("pod", cube), ("tank", cube));
        var lifts = new Dictionary<string, LiftingSurfaceEntry>
        {
            ["pod"] = new("pod", 1.2, "CapsuleBottom", 'Y', -1, "node_stack_bottom"),
        };
        var pod = MakePart("pod_1", "pod", new Pose(new Vec3(0, 2, 0), Quat.Identity), Stack("node_stack_bottom", "tank_2"));
        var tank = MakePart("tank_2", "tank", new Pose(Vec3.Zero, Quat.Identity), Stack("node_stack_top", "pod_1"));

        var stacked = DragOcclusion.Compute(new[] { pod, tank }, catalogue, dragCubes, "Default", lifts);
        var alone = DragOcclusion.Compute(new[] { pod }, catalogue, dragCubes, "Default", lifts);

        Assert.Contains("pod_1", stacked.DisabledLiftingSurfaces!);
        Assert.DoesNotContain("pod_1", alone.DisabledLiftingSurfaces!);
    }

    [Fact]
    public void RootListingChildInAttN_HasNoParent()
    {
        // A root part lists its child in attN (stock SPH craft do this). The parent comes from
        // `link`, so the root stays parentless and the child's parent is the root.
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = cockpit_1
            	pos = 0,0,0
            	link = engine_2
            	attN = bottom,engine_2
            }
            PART
            {
            	part = engine_2
            	pos = 0,-2,0
            	attN = top,cockpit_1
            }
            """);
        var assembly = CraftAssembly.Build(craft, (IReadOnlyDictionary<string, PartDefinition>?)null);

        Assert.Null(assembly.Parts[0].ParentInstanceId);
        Assert.Equal("cockpit_1", assembly.Parts[1].ParentInstanceId);
    }

    // -- Label choice tests --

    [Fact]
    public void LabelChoice_DefaultWins_UnknownSetChoosesFirst_NoCubesIsNull()
    {
        var defaultWins = new PartDragCubes("url", new[]
        {
            MakeCube("Default"),
            MakeCube("Clean"),
        });
        Assert.Equal("Default", DragCubeLabelChoice.ChooseLabel(defaultWins, "Default"));

        var unknown = new PartDragCubes("url", new[]
        {
            MakeCube("A"),
            MakeCube("B"),
        });
        Assert.Equal("A", DragCubeLabelChoice.ChooseLabel(unknown, "Default"));

        var none = new PartDragCubes("url", Array.Empty<DragCube>());
        Assert.Null(DragCubeLabelChoice.ChooseLabel(none, "Default"));
    }

    [Fact]
    public void LabelChoice_FairingClean_ChoosesClean_and_NodeOccupied_ChoosesFairing()
    {
        var cubes = new PartDragCubes("url", new[]
        {
            MakeCube("Fairing"),
            MakeCube("Clean"),
        });
        Assert.Equal("Clean", DragCubeLabelChoice.ChooseLabel(cubes, "Default"));
        Assert.Equal("Fairing", DragCubeLabelChoice.ChooseLabel(cubes, "Default", fairingNodeOccupied: true));
    }

    [Fact]
    public void LabelChoice_RetractedFamily_ChoosesRetracted_and_matching_ignores_case()
    {
        var cubes = new PartDragCubes("url", new[]
        {
            MakeCube("RETRACTED"),
            MakeCube("EXTENDED_A"),
            MakeCube("EXTENDED_B"),
        });
        Assert.Equal("RETRACTED", DragCubeLabelChoice.ChooseLabel(cubes, "Default"));

        var mixedCase = new PartDragCubes("url", new[] { MakeCube("Deployed"), MakeCube("Retracted") });
        Assert.Equal("Retracted", DragCubeLabelChoice.ChooseLabel(mixedCase, "Default"));
    }

    // -- DragCubeSampler with occlusion --

    [Fact]
    public void Sampler_WithFullFaceReduction_FaceContributesNothing()
    {
        var cube = MakeCube("Default", area: 1.0);
        var physics = Physics();

        var sampleNoReduction = DragCubeSampler.Sample(
            cube, new Vec3(0, 1, 0), 100, 0.5, 1.0, physics);

        var reductions = new double[] { 0, 0, 1.0, 0, 0, 0 }; // fully occlude +Y face
        var sampleWithReduction = DragCubeSampler.Sample(
            cube, new Vec3(0, 1, 0), 100, 0.5, 1.0, physics, reductions);

        // With +Y fully occluded, the windward face contributing to drag is gone.
        Assert.True(sampleWithReduction.DragArea < sampleNoReduction.DragArea);

        // Null reductions give the same sample as no reductions parameter at all.
        var sample2 = DragCubeSampler.Sample(
            cube, new Vec3(0, 1, 0), 100, 0.5, 1.0, physics, null);
        Assert.Equal(sampleNoReduction.DragArea, sample2.DragArea, 10);
        Assert.Equal(sampleNoReduction.Force.X, sample2.Force.X, 10);
        Assert.Equal(sampleNoReduction.Force.Y, sample2.Force.Y, 10);
        Assert.Equal(sampleNoReduction.Force.Z, sample2.Force.Z, 10);
    }
}
