// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 263: which facility nodes give collision and which are ground. The cases are the rules the Unity builder had (plans 042, 042b,
/// 069), written out as examples: the node names come from the install's site census (docs/17), the slab numbers from plan 069.
/// </summary>
public class FacilityCollisionClassificationTests
{
    private static MeshData Mesh(bool collision) =>
        new(new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }, new[] { new SubmeshData(new[] { 0, 1, 2 }) }, isCollision: collision);

    private static ObjectNode Node(string name, IReadOnlyList<MeshData>? meshes = null, bool meshCollider = false, SceneBoxCollider? box = null) =>
        new(name, new float[] { 0, 0, 0 }, new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, meshes ?? Array.Empty<MeshData>(),
            Array.Empty<ObjectNode>(), hasMeshCollider: meshCollider, boxCollider: box);

    private static readonly PrimitiveColliderCommon Common = new(0, 0, 0, 0, false, true);

    [Theory]
    [InlineData("model_launchpad_ground_collider_v46", true)]
    [InlineData("Crawlerway", true)]
    [InlineData("End09_Mesh", true)]
    [InlineData("Section1_Mesh", true)]
    // Plan 584: the lower runway levels' slab nodes.
    [InlineData("runway7", true)]
    [InlineData("transition", true)]
    [InlineData("runway_lights", false)]
    // The families plan 042b left out on purpose: they are structures a craft can hit.
    [InlineData("PadFXReceiver", false)]
    [InlineData("launchpad_tower", false)]
    [InlineData("ramp", false)]
    [InlineData("Section5_Mesh_lights", false)]
    [InlineData("End09_Light", false)]
    [InlineData("", false)]
    public void GroundNodeNames(string name, bool ground) =>
        Assert.Equal(ground, FacilityCollisionClassification.IsGroundSurfaceNode(name));

    [Fact]
    public void Level2RunwaySideSlope_IsCollisionOnTheRunwayOnly()
    {
        // Plan 584: the drawn slope beside the level-2 strip is the collider there, and nowhere else.
        var slope = Node("groundPlane", new[] { Mesh(collision: false) });
        var onRunway = FacilityCollisionClassification.Classify(slope, "Runway");
        Assert.Single(onRunway.Meshes);
        Assert.True(onRunway.GroundByName);
        Assert.Empty(FacilityCollisionClassification.Classify(slope, "VAB").Meshes);
        Assert.Empty(FacilityCollisionClassification.Classify(slope).Meshes);
    }

    [Fact]
    public void GroundNodeName_NullIsNotGround() =>
        Assert.False(FacilityCollisionClassification.IsGroundSurfaceNode(null));

    [Fact]
    public void RunwaySlabBox_ThinAndWide_IsGround()
    {
        // The runway slab: 0.5 m thick, 33,542 m^2 (plan 069), lying flat in the facility's up (0, 1, 0).
        Assert.True(FacilityCollisionClassification.IsGroundSlabBox(
            SceneQuaternion.Identity, (2428f, 0.5f, 13.8f), (0f, 1f, 0f)));
    }

    [Fact]
    public void Box_ThickOrSmallOrTilted_IsNotGround()
    {
        var up = (0f, 1f, 0f);
        Assert.False(FacilityCollisionClassification.IsGroundSlabBox(SceneQuaternion.Identity, (2428f, 1.5f, 13.8f), up)); // too thick
        Assert.False(FacilityCollisionClassification.IsGroundSlabBox(SceneQuaternion.Identity, (30f, 0.5f, 30f), up)); // 900 m^2 < 1000
        // Tilted 5 degrees about X: the thin axis is no longer within a degree of up.
        var half = 5f * MathF.PI / 180f / 2f;
        Assert.False(FacilityCollisionClassification.IsGroundSlabBox(new SceneQuaternion(MathF.Sin(half), 0, 0, MathF.Cos(half)), (2428f, 0.5f, 13.8f), up));
    }

    [Fact]
    public void Box_StandingOnItsSide_IsGroundWhenItsThinAxisIsUp()
    {
        // The slab authored with its thin axis along x, turned 90 degrees about z so that x becomes up.
        var half = MathF.PI / 2f / 2f;
        Assert.True(FacilityCollisionClassification.IsGroundSlabBox(
            new SceneQuaternion(0, 0, MathF.Sin(half), MathF.Cos(half)), (0.5f, 2428f, 13.8f), (0f, 1f, 0f)));
    }

    [Fact]
    public void Classify_AuthoredCollisionMesh_WinsOverVisualMeshes()
    {
        var node = Node("col", new[] { Mesh(collision: false), Mesh(collision: true) }, meshCollider: true);
        var c = FacilityCollisionClassification.Classify(node);
        Assert.Single(c.Meshes);
        Assert.True(c.Meshes[0].IsCollision);
        Assert.Equal(1, c.ColliderCount);
    }

    [Fact]
    public void Classify_MeshColliderNodeWithoutAuthoredCollision_UsesItsVisualMeshes()
    {
        var node = Node("vab_main", new[] { Mesh(collision: false), Mesh(collision: false) }, meshCollider: true);
        var c = FacilityCollisionClassification.Classify(node);
        Assert.Equal(2, c.Meshes.Count);
    }

    [Fact]
    public void Classify_VisualMeshAlone_GivesNoCollider()
    {
        var c = FacilityCollisionClassification.Classify(Node("fx_flare", new[] { Mesh(collision: false) }));
        Assert.Empty(c.Meshes);
        Assert.Equal(0, c.ColliderCount);
    }

    [Fact]
    public void Classify_PrimitivesCountAlongsideTheMesh_AndCarryTheNameTest()
    {
        var box = new SceneBoxCollider(Common, 1, 2, 3, 0, 0, 0);
        var c = FacilityCollisionClassification.Classify(Node("pad_grounds", new[] { Mesh(collision: true) }, box: box));
        Assert.Equal(2, c.ColliderCount);
        Assert.NotNull(c.Box);
        Assert.True(c.GroundByName);
        Assert.False(FacilityCollisionClassification.Classify(Node("tower", box: box)).GroundByName);
    }
}
