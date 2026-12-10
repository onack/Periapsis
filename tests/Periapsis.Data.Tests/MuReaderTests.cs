// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Model;

namespace Periapsis.Data.Tests;

public class MuReaderTests
{
    [Fact]
    public void Parses_header_magic_version_name()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "HeaderOnly");
            // Minimal root object: name + 10-float identity transform + tag 24 + empty materials? 
            // File-level empty material table (tag 10, count 0) then empty texture table.
            WriteNetString(w, "root");
            WriteTransform(w, trailingExtra: false);
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0); // layer
            w.Write((uint)10);
            w.Write((uint)0); // 0 materials
            // no tag 12 — optional (docs/02 §5.4)
        }

        var result = MuReader.Read(ms.ToArray());
        Assert.True(result.ByteExact, result.Error);
        Assert.Equal(5u, result.Version);
        Assert.Equal("HeaderOnly", result.ModelName);
        Assert.Equal(1, result.ObjectCount);
        Assert.Equal(0, result.TextureCount);
        Assert.Equal(0, result.MaterialCount);
    }

    [Fact]
    public void Rejects_bad_magic()
    {
        var data = new byte[] { 1, 2, 3, 4, 0, 0, 0, 0 };
        var result = MuReader.Read(data);
        Assert.False(result.ByteExact);
        Assert.Contains("magic", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Minimal_object_with_mesh_and_empty_texture_table()
    {
        // Synthetic: one object, tag-24, mesh (1 vertex pos only is invalid for indices of 0?)
        // One triangle: 3 verts positions, 3 indices; renderer tag 8; material+texture tables.
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)4);
            WriteNetString(w, "Tri");
            WriteNetString(w, "meshObj");
            WriteTransform(w, trailingExtra: false);

            // tag 24 GameObject props
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0);

            // tag 7 mesh: [13][3][1] [14] positions [19] indices
            w.Write((uint)7);
            w.Write((uint)13);
            w.Write((uint)3); // vertices
            w.Write((uint)1); // submeshes
            w.Write((uint)14);
            // 3 positions
            for (var i = 0; i < 3; i++)
            {
                w.Write(0f);
                w.Write(0f);
                w.Write((float)i);
            }
            w.Write((uint)19);
            w.Write((uint)3); // index count
            w.Write(0u);
            w.Write(1u);
            w.Write(2u);

            // tag 22 marker then tag 8 renderer N=1 material index 0
            w.Write((uint)22);
            w.Write((uint)8);
            w.Write((byte)1);
            w.Write((byte)1);
            w.Write((byte)1); // N
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((byte)0); // 6th header byte (size formula)
            w.Write(0u); // material index 0

            // file-level materials (version 4 named shader, zero properties)
            w.Write((uint)10);
            w.Write((uint)1);
            WriteNetString(w, "mat0");
            WriteNetString(w, "KSP/Diffuse");
            w.Write((uint)0); // propertyCount

            // empty texture table
            w.Write((uint)12);
            w.Write((uint)0);
        }

        var result = MuReader.Read(ms.ToArray());
        Assert.True(result.ByteExact, result.Error);
        Assert.Equal(1, result.ObjectCount);
        Assert.Equal(1, result.MeshCount);
        Assert.Equal(3, result.TotalVertices);
        Assert.Equal(3, result.TotalIndices);
        Assert.Equal(1, result.MaterialCount);
        Assert.Equal(0, result.TextureCount);
    }

    [Fact]
    public void Empty_texture_table_is_not_an_error()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "NoTex");
            WriteNetString(w, "o");
            WriteTransform(w, trailingExtra: false);
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0);
            w.Write((uint)12);
            w.Write((uint)0);
        }

        var result = MuReader.Read(ms.ToArray());
        Assert.True(result.ByteExact, result.Error);
        Assert.Equal(0, result.TextureCount);

        // An absent texture table (the file ends after the object) is not an error either.
        using var absent = new MemoryStream();
        using (var w = new BinaryWriter(absent, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "NoTable");
            WriteNetString(w, "o");
            WriteTransform(w, trailingExtra: false);
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0);
            // end of file — no tag 10, no tag 12
        }

        var absentResult = MuReader.Read(absent.ToArray());
        Assert.True(absentResult.ByteExact, absentResult.Error);
        Assert.Equal(0, absentResult.TextureCount);
    }

    [Fact]
    public void Multi_submesh_repeats_index_marker_19()
    {
        // Two submeshes: [19][ic0][idx…][19][ic1][idx…] then EOF via empty tex table.
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "MultiSm");
            WriteNetString(w, "o");
            WriteTransform(w, trailingExtra: false);
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0);

            w.Write((uint)7);
            w.Write((uint)13);
            w.Write((uint)4); // verts
            w.Write((uint)2); // submeshes
            w.Write((uint)14);
            for (var i = 0; i < 4; i++)
            {
                w.Write((float)i);
                w.Write(0f);
                w.Write(0f);
            }
            w.Write((uint)19);
            w.Write((uint)3);
            w.Write(0u); w.Write(1u); w.Write(2u);
            w.Write((uint)19); // repeated marker before second submesh
            w.Write((uint)3);
            w.Write(1u); w.Write(2u); w.Write(3u);

            w.Write((uint)12);
            w.Write((uint)0);
        }

        var result = MuReader.Read(ms.ToArray());
        Assert.True(result.ByteExact, result.Error);
        Assert.Equal(1, result.MeshCount);
        Assert.Equal(6, result.TotalIndices);
    }

    [Fact]
    public void Mesh_subtag_20_bone_weight_block()
    {
        // Non-empty sub-tag 20: vc×32 + 21 + boneCount + bind poses (TriBitDrill shape).
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "Skinnedish");
            WriteNetString(w, "o");
            WriteTransform(w, trailingExtra: false);
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0);

            const int vc = 2;
            w.Write((uint)7);
            w.Write((uint)13);
            w.Write((uint)vc);
            w.Write((uint)1);
            w.Write((uint)14);
            for (var i = 0; i < vc; i++)
            {
                w.Write(0f); w.Write(0f); w.Write(0f);
            }
            w.Write((uint)20);
            for (var i = 0; i < vc; i++)
            {
                // 4 weights + 4 bone indices
                w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            }
            w.Write((uint)21);
            w.Write((uint)1); // boneCount
            for (var i = 0; i < 16; i++)
                w.Write(i == 0 || i == 5 || i == 10 || i == 15 ? 1f : 0f); // identity 4x4
            w.Write((uint)19);
            w.Write((uint)3);
            w.Write(0u); w.Write(1u); w.Write(0u);

            w.Write((uint)12);
            w.Write((uint)0);
        }

        var result = MuReader.Read(ms.ToArray());
        Assert.True(result.ByteExact, result.Error);
        Assert.Equal(1, result.MeshCount);
        Assert.Equal(2, result.TotalVertices);
    }

    [Fact]
    public void Zero_vertex_mesh_with_subtag_20_is_tag_only()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "EmptyMesh");
            WriteNetString(w, "o");
            WriteTransform(w, trailingExtra: false);
            w.Write((uint)24);
            WriteNetString(w, "Untagged");
            w.Write((uint)0);

            w.Write((uint)7);
            w.Write((uint)13);
            w.Write((uint)0); // vertexCount 0
            w.Write((uint)1);
            w.Write((uint)14);
            w.Write((uint)20); // tag only when vc==0
            w.Write((uint)19);
            w.Write((uint)0); // no indices

            w.Write((uint)12);
            w.Write((uint)0);
        }

        var result = MuReader.Read(ms.ToArray());
        Assert.True(result.ByteExact, result.Error);
        Assert.Equal(1, result.MeshCount);
        Assert.Equal(0, result.TotalVertices);
    }

    private static void WriteTransform(BinaryWriter w, bool trailingExtra)
    {
        // position
        w.Write(0f); w.Write(0f); w.Write(0f);
        // rotation x,y,z,w identity
        w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
        // scale
        w.Write(1f); w.Write(1f); w.Write(1f);
        if (trailingExtra)
            w.Write(1f);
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
