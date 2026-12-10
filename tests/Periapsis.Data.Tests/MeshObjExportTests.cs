// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;

namespace Periapsis.Data.Tests;

public class MeshObjExportTests
{
    [Fact]
    public void Triangle_obj_has_matching_v_and_f_counts()
    {
        var mesh = new MeshData(
            positions: new float[]
            {
                0, 0, 0,
                1, 0, 0,
                0, 1, 0,
            },
            submeshes: new[] { new SubmeshData(new[] { 0, 1, 2 }) },
            normals: new float[]
            {
                0, 0, 1,
                0, 0, 1,
                0, 0, 1,
            },
            uv0: new float[] { 0, 0, 1, 0, 0, 1 });

        var obj = MeshObjExport.ToString(mesh, objectName: "tri");
        Assert.Contains("o tri", obj);
        Assert.Contains("v ", obj);
        Assert.Contains("vn ", obj);
        Assert.Contains("vt ", obj);
        Assert.Contains("f ", obj);

        var (verts, faces) = MeshObjExport.CountElements(obj);
        Assert.Equal(3, verts);
        Assert.Equal(1, faces);

        // Faces are one-based, for a mesh without normals or uvs too.
        var plain = new MeshData(
            new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 },
            new[] { new SubmeshData(new[] { 0, 1, 2 }) });
        var plainObj = MeshObjExport.ToString(plain);
        Assert.Contains("f 1 2 3", plainObj);
        Assert.DoesNotContain("f 0 ", plainObj);
    }
}
