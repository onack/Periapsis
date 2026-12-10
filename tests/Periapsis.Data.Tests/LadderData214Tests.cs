// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 214 (docs/28): the model reader keeps the tag string and the small collider chunks of a <c>Ladder</c> object, and
/// <see cref="LadderData"/> turns them into an oriented box in the part body frame. Synthetic bytes are written from the layouts
/// in docs/28 §2, and the expected boxes are worked out by hand, not by the code under test.
/// </summary>
public class LadderData214Tests
{
    private const double Eps = 1e-5;

    private static void AssertVector(double x, double y, double z, LadderVector v)
    {
        Assert.True(Math.Abs(v.X - x) < Eps && Math.Abs(v.Y - y) < Eps && Math.Abs(v.Z - z) < Eps,
            $"expected ({x}, {y}, {z}), got ({v.X}, {v.Y}, {v.Z})");
    }

    /// <summary>A model whose root has one child <paramref name="name"/> tagged Ladder at <paramref name="pos"/> with a collider chunk.</summary>
    private static ModelExtract Model(string name, float[] pos, float[] rot, float[] scale, uint chunkTag, byte[] payload, string tag = "Ladder")
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write(5u);
            w.Write("T");
            WriteHeader(w, "root", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, "Untagged");
            w.Write(0u); // tag 0: child
            WriteHeader(w, name, pos, rot, scale, tag);
            w.Write(chunkTag);
            w.Write(payload);
            w.Write(1u); // close the child
            w.Write(10u);
            w.Write(0u);
        }
        return MuMeshExtractor.Extract(ms.ToArray());
    }

    private static void WriteHeader(BinaryWriter w, string name, float[] pos, float[] rot, float[] scale, string tag)
    {
        w.Write(name);
        foreach (var f in pos) w.Write(f);
        foreach (var f in rot) w.Write(f);
        foreach (var f in scale) w.Write(f);
        w.Write(24u);
        w.Write(tag);
        w.Write(21u);
    }

    private static byte[] Floats(byte first, params float[] values)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(first);
        foreach (var v in values) ms.Write(BitConverter.GetBytes(v));
        return ms.ToArray();
    }

    private static byte[] Capsule(float radius, float height, int direction, params float[] centre)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(1);
        ms.Write(BitConverter.GetBytes(radius));
        ms.Write(BitConverter.GetBytes(height));
        ms.Write(BitConverter.GetBytes(direction));
        foreach (var v in centre) ms.Write(BitConverter.GetBytes(v));
        return ms.ToArray();
    }

    private static readonly float S = (float)Math.Sqrt(0.5);

    [Fact]
    public void Extractor_KeepsTheTagStringLayerAndTheColliderChunk()
    {
        var box = Floats(1, 0.6f, 1.5f, 0.4f, 0f, 0f, 0f);
        var extract = Model("ladder", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, 28, box);

        var node = Assert.Single(extract.RootObject!.Children);
        Assert.Equal("Ladder", node.GameObjectTag);
        Assert.Equal(21u, node.GameObjectLayer);
        Assert.Equal("Untagged", extract.RootObject.GameObjectTag);
        var chunk = Assert.Single(node.RawChunks);
        Assert.Equal(28u, chunk.Tag);
        Assert.Equal(box, chunk.Payload);
        Assert.Equal(0, extract.RecoveredObjectHeaders);

        // Only ladder-tagged objects are read: the same box under another tag is not.
        var untagged = Model("ladder", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 },
            28, box, tag: "Untagged");
        Assert.Empty(LadderData.FromModel(untagged, 1.0));
    }

    [Fact]
    public void Box_OnATurnedNode_IsCarriedToTheBodyFrame()
    {
        // Child at model (0, 0, -1) turned 90 degrees about +X: its local Y points along model +Z, local Z along model -Y.
        // Model to body is (x, y, z) -> (-x, -z, y) (plan 281: X negated, then 90 degrees about +X), so: centre (0, 1, 0), climb (0, -1, 0), SideA (-1, 0, 0), SideB (0, 0, -1).
        var extract = Model("ladder", new float[] { 0, 0, -1 }, new float[] { S, 0, 0, S }, new float[] { 1, 1, 1 },
            28, Floats(1, 0.6f, 1.5f, 0.4f, 0f, 0f, 0f));

        var box = Assert.Single(LadderData.FromModel(extract, 1.0));

        Assert.Equal(LadderShape.Box, box.Shape);
        Assert.Equal("ladder", box.ObjectName);
        AssertVector(0, 1, 0, box.Centre);
        AssertVector(0, -1, 0, box.Climb);
        AssertVector(-1, 0, 0, box.SideA);
        AssertVector(0, 0, -1, box.SideB);
        Assert.Equal(0.75, box.HalfLength, 5);
        Assert.Equal(0.3, box.HalfWidthA, 5);
        Assert.Equal(0.2, box.HalfWidthB, 5);
        Assert.False(box.Retractable);

        // A model scale of 1.25 scales the centre and the extents, not the axes.
        var scaled = Assert.Single(LadderData.FromModel(extract, 1.25));
        AssertVector(0, 1.25, 0, scaled.Centre);
        AssertVector(0, -1, 0, scaled.Climb);
        Assert.Equal(0.75 * 1.25, scaled.HalfLength, 5);
        Assert.Equal(0.3 * 1.25, scaled.HalfWidthA, 5);
    }

    [Fact]
    public void Capsule_RunningAlongY_IsItsBoundingBox_WithTheNodeScaleApplied()
    {
        // Radius 0.25, height 1.3, centre (0, 0.1, 0); the node is scaled (2, 0.5, 1): half length 1.3 / 2 * 0.5, half widths
        // 0.25 * 2 along local X and 0.25 * 1 along local Z; centre offset 0.1 * 0.5 along Y.
        var extract = Model("node_ladder", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 2, 0.5f, 1 },
            27, Capsule(0.25f, 1.3f, 1, 0f, 0.1f, 0f));

        var box = Assert.Single(LadderData.FromModel(extract, 1.0));

        Assert.Equal(LadderShape.Capsule, box.Shape);
        Assert.Equal(0.325, box.HalfLength, 5);
        Assert.Equal(0.5, box.HalfWidthA, 5);
        Assert.Equal(0.25, box.HalfWidthB, 5);
        // Local (0, 0.05, 0) -> body (0, 0, 0.05).
        AssertVector(0, 0, 0.05, box.Centre);
        AssertVector(0, 0, 1, box.Climb);

        // A capsule not running along Y is left out.
        var odd = Model("odd", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 },
            27, Capsule(0.25f, 1.3f, 0, 0f, 0f, 0f));
        Assert.Empty(LadderData.FromModel(odd, 1.0));
    }

    [Fact]
    public void Sphere_IsACubeOfItsRadius()
    {
        var extract = Model("step", new float[] { 1, 2, 3 }, new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 },
            26, Floats(1, 0.15f, 0f, 0f, 0f));

        var box = Assert.Single(LadderData.FromModel(extract, 1.0));

        Assert.Equal(LadderShape.Sphere, box.Shape);
        Assert.Equal(0.15, box.HalfLength, 5);
        Assert.Equal(0.15, box.HalfWidthA, 5);
        Assert.Equal(0.15, box.HalfWidthB, 5);
        AssertVector(-1, -3, 2, box.Centre);
    }

    [Fact]
    public void RetractableFlag_FollowsTheColliderNameTheModuleGives()
    {
        var extract = Model("ladderCollider", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 },
            27, Capsule(0.25f, 1.9f, 1, 0f, 0f, 0f));

        Assert.True(Assert.Single(LadderData.FromModel(extract, 1.0, "ladderCollider")).Retractable);
        Assert.False(Assert.Single(LadderData.FromModel(extract, 1.0, "other")).Retractable);
        Assert.False(Assert.Single(LadderData.FromModel(extract, 1.0)).Retractable);
    }

    private const string TelescopicPart = """
        PART
        {
            name = test.telescopic
            mass = 0.1
            MODULE
            {
                name = RetractableLadder
                ladderAnimationRootName = TelusBay
                ladderColliderName = ladderCollider
                ladderRetractAnimationName = Retract
            }
        }
        """;

    [Fact]
    public void RetractableModule_IsFoundAndNamesItsCollider_AndTheDeployAnimationPlaysTheRetractClipBackwards()
    {
        var def = PartDefinition.Parse(TelescopicPart);
        Assert.True(LadderData.IsRetractable(def));
        Assert.Equal("ladderCollider", LadderData.RetractableColliderName(def));
        Assert.False(LadderData.IsRetractable(PartDefinition.Parse("PART\n{\n    name = test.plain\n    mass = 1\n}")));

        Assert.True(DeployAnimationData.TryParse(def, out var spec));
        Assert.Equal("Retract", spec!.Value.ClipName);
        // The clip is named for retracting: clip time 0 is the extended pose, so the deployed position is 0.
        Assert.Equal(0.0, spec.Value.DeployedPosition);
        Assert.False(spec.Value.IsWheelDeployment);
        Assert.False(spec.Value.TracksSun);
    }
}
