// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Config;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>Tests for Block 1 (MeshData.Name), Block 3 (JettisonSpec), Block 4 (GimbalSpec).</summary>
public class EnginePartDataTests
{
    // ── Block 1: MeshData.Name ──────────────────────────────────────────

    [Fact]
    public void MeshData_Name_is_populated_after_mu_extract()
    {
        // Build a minimal .mu file with a named object containing a mesh
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "TestModel");

            // Root object with name "engineBody"
            WriteNetString(w, "engineBody");
            WriteTransform(w);

            // tag 24 GameObject
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0);

            // tag 7 mesh with 3 vertices
            w.Write((uint)7);
            w.Write((uint)13);
            w.Write((uint)3); // vertices
            w.Write((uint)1); // submeshes
            w.Write((uint)14);
            for (var i = 0; i < 3; i++)
            {
                w.Write((float)i);
                w.Write(0f);
                w.Write(0f);
            }
            w.Write((uint)19);
            w.Write((uint)3);
            w.Write(0u); w.Write(1u); w.Write(2u);

            // empty texture table
            w.Write((uint)12);
            w.Write((uint)0);
        }

        var extract = MuMeshExtractor.Extract(ms.ToArray());
        Assert.Single(extract.Meshes);
        Assert.Equal("engineBody", extract.Meshes[0].Name);
    }

    [Fact]
    public void MeshData_Name_is_null_when_parsed_via_payload_helper()
    {
        // The public ParseMeshPayload helper doesn't have object context → name is null
        var positions = new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 };
        var indices = new[] { 0, 1, 2 };
        var bytes = MuMeshExtractor.BuildTestMeshPayload(positions, indices);
        var r = new MuBinaryReader(bytes);
        var mesh = MuMeshExtractor.ParseMeshPayload(r);

        Assert.Null(mesh.Name);
    }

    // ── Block 3: JettisonSpec ───────────────────────────────────────────

    [Fact]
    public void TryParseJettison_single_module()
    {
        var text = @"
PART
{
    name = testEngine
    mass = 1.0
    MODULE
    {
        name = ModuleJettison
        jettisonName = fairing
        bottomNodeName = bottom
        isFairing = True
    }
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseJettison(def, out var specs);

        Assert.True(found);
        Assert.Single(specs);
        Assert.Equal("fairing", specs[0].JettisonNames[0]);
        Assert.Equal("bottom", specs[0].BottomNodeName);
        Assert.True(specs[0].IsFairing);

        // isFairing defaults to true when the module does not state it.
        var defaulted = PartDefinition.Parse(@"
PART
{
    name = testEngine
    mass = 1.0
    MODULE
    {
        name = ModuleJettison
        jettisonName = fairing
        bottomNodeName = bottom
    }
}");
        EnginePartData.TryParseJettison(defaulted, out var defaultedSpecs);
        Assert.Single(defaultedSpecs);
        Assert.True(defaultedSpecs[0].IsFairing);
    }

    [Fact]
    public void TryParseJettison_two_modules()
    {
        var text = @"
PART
{
    name = nuclearEngine
    mass = 1.0
    MODULE
    {
        name = ModuleJettison
        jettisonName = fairingL
        bottomNodeName = bottom
        isFairing = False
    }
    MODULE
    {
        name = ModuleJettison
        jettisonName = fairingR
        bottomNodeName = bottom
        isFairing = False
    }
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseJettison(def, out var specs);

        Assert.True(found);
        Assert.Equal(2, specs.Count);
        Assert.Equal("fairingL", specs[0].JettisonNames[0]);
        Assert.False(specs[0].IsFairing);
        Assert.Equal("fairingR", specs[1].JettisonNames[0]);
        Assert.False(specs[1].IsFairing);
    }

    [Fact]
    public void TryParseJettison_comma_separated_names()
    {
        var text = @"
PART
{
    name = bigEngine
    mass = 1.0
    MODULE
    {
        name = ModuleJettison
        jettisonName = Shroud2x2,Shroud2x3,Shroud2x4
        bottomNodeName = bottom
        isFairing = True
    }
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseJettison(def, out var specs);

        Assert.True(found);
        Assert.Single(specs);
        Assert.Equal(3, specs[0].JettisonNames.Length);
        Assert.Equal("Shroud2x2", specs[0].JettisonNames[0]);
        Assert.Equal("Shroud2x3", specs[0].JettisonNames[1]);
        Assert.Equal("Shroud2x4", specs[0].JettisonNames[2]);
    }

    [Fact]
    public void TryParseJettison_and_TryParseGimbal_no_module_return_empty()
    {
        var text = @"
PART
{
    name = plainPart
    mass = 1.0
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseJettison(def, out var specs);

        Assert.False(found);
        Assert.Empty(specs);

        var noGimbal = PartDefinition.Parse("""
            PART
            {
                name = noGimbal
                mass = 1.0
            }
            """);
        var gimbalFound = EnginePartData.TryParseGimbal(noGimbal, out var gimbals);

        Assert.False(gimbalFound);
        Assert.Empty(gimbals);
    }

    // ── Block 4: GimbalSpec ─────────────────────────────────────────────

    [Fact]
    public void TryParseGimbal_per_direction_range_gives_a_pitch_only_nozzle_its_pitch_and_no_yaw()
    {
        // Plan 2112: a mod's vectoring jet (B9's F119) writes gimbalRange = 0 and only gimbalRangeXP = 20; the cone read from gimbalRange alone was 0 and it never vectored.
        var def = PartDefinition.Parse("PART\n{\n name = jet\n mass = 1\n MODULE\n {\n  name = ModuleGimbal\n  gimbalTransformName = thrust_transform\n  gimbalRange = 0\n  gimbalRangeXP = 20\n }\n}");
        Assert.True(EnginePartData.TryParseGimbal(def, out var specs));
        Assert.Equal(20.0, specs[0].GimbalRangeDegrees, 9);
        Assert.Equal(20.0, specs[0].PitchDegrees, 9);
        Assert.Equal(0.0, specs[0].YawDegrees, 9);

        // The pairs: the larger of each, and a uniform range still covers an axis that names none.
        def = PartDefinition.Parse("PART\n{\n name = jet\n mass = 1\n MODULE\n {\n  name = ModuleGimbal\n  gimbalTransformName = t\n  gimbalRange = 3\n  gimbalRangeYP = 6\n  gimbalRangeYN = 8\n }\n}");
        Assert.True(EnginePartData.TryParseGimbal(def, out specs));
        Assert.Equal(3.0, specs[0].PitchDegrees, 9);
        Assert.Equal(8.0, specs[0].YawDegrees, 9);
        Assert.Equal(8.0, specs[0].GimbalRangeDegrees, 9);

        // A stock-style uniform range is unchanged and carries no per-axis values.
        def = PartDefinition.Parse("PART\n{\n name = jet\n mass = 1\n MODULE\n {\n  name = ModuleGimbal\n  gimbalTransformName = t\n  gimbalRange = 10\n }\n}");
        Assert.True(EnginePartData.TryParseGimbal(def, out specs));
        Assert.Null(specs[0].PitchRangeDegrees);
        Assert.Null(specs[0].YawRangeDegrees);
        Assert.Equal(10.0, specs[0].YawDegrees, 9);
    }

    [Fact]
    public void TryParseGimbal_single_module()
    {
        var text = @"
PART
{
    name = testEngine
    mass = 1.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = Gimbal
        gimbalRange = 3
    }
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseGimbal(def, out var specs);

        Assert.True(found);
        Assert.Single(specs);
        Assert.Equal("Gimbal", specs[0].GimbalTransformName);
        Assert.Equal(3.0, specs[0].GimbalRangeDegrees);
        Assert.Null(specs[0].GimbalResponseSpeed);
        Assert.False(specs[0].UseGimbalResponseSpeed);
    }

    [Fact]
    public void TryParseGimbal_two_modules_twin_nozzle()
    {
        var text = @"
PART
{
    name = twinNozzle
    mass = 1.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_1
        gimbalRange = 2
    }
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_2
        gimbalRange = 2
    }
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseGimbal(def, out var specs);

        Assert.True(found);
        Assert.Equal(2, specs.Count);
        Assert.Equal("gimbal_1", specs[0].GimbalTransformName);
        Assert.Equal("gimbal_2", specs[1].GimbalTransformName);
    }

    [Fact]
    public void TryParseGimbal_with_response_speed()
    {
        var text = @"
PART
{
    name = modernEngine
    mass = 1.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = thrustTransform
        gimbalRange = 1.5
        gimbalResponseSpeed = 1.8
        useGimbalResponseSpeed = true
    }
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseGimbal(def, out var specs);

        Assert.True(found);
        Assert.Single(specs);
        Assert.Equal(1.5, specs[0].GimbalRangeDegrees);
        Assert.Equal(1.8, specs[0].GimbalResponseSpeed);
        Assert.True(specs[0].UseGimbalResponseSpeed);
    }

    [Fact]
    public void TryParseGimbal_commented_out_block_is_ignored()
    {
        // The config parser strips // comment lines, so a fully commented-out
        // MODULE block does not appear in SourceNode.Nodes at all.
        var text = @"
PART
{
    name = commentedGimbal
    mass = 1.0
    //MODULE
    //{
    //    name = ModuleGimbal
    //    gimbalTransformName = engine
    //    gimbalRange = 5
    //}
}";
        var def = PartDefinition.Parse(text);
        var found = EnginePartData.TryParseGimbal(def, out var specs);

        Assert.False(found);
        Assert.Empty(specs);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static void WriteTransform(BinaryWriter w)
    {
        // position
        w.Write(0f); w.Write(0f); w.Write(0f);
        // rotation x,y,z,w identity
        w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
        // scale
        w.Write(1f); w.Write(1f); w.Write(1f);
    }

    private static void WriteNetString(BinaryWriter w, string s)
    {
        var bytes = Encoding.ASCII.GetBytes(s);
        Write7BitEncodedInt(w, bytes.Length);
        w.Write(bytes);
    }

    private static void Write7BitEncodedInt(BinaryWriter w, int value)
    {
        var v = (uint)value;
        while (v >= 0x80)
        {
            w.Write((byte)(v | 0x80));
            v >>= 7;
        }
        w.Write((byte)v);
    }
}
