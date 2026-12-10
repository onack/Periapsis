// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Texture;

namespace Periapsis.Data.Tests;

public class MuMeshExtractorTests
{
    [Fact]
    public void ParseMeshPayload_triangle_counts()
    {
        // Unit triangle in xy plane
        var positions = new float[]
        {
            0, 0, 0,
            1, 0, 0,
            0, 1, 0,
        };
        var indices = new[] { 0, 1, 2 };
        var normals = new float[]
        {
            0, 0, 1,
            0, 0, 1,
            0, 0, 1,
        };
        var uv0 = new float[] { 0, 0, 1, 0, 0, 1 };

        var bytes = MuMeshExtractor.BuildTestMeshPayload(positions, indices, normals, uv0);
        var r = new MuBinaryReader(bytes);
        var mesh = MuMeshExtractor.ParseMeshPayload(r);

        Assert.Equal(3, mesh.VertexCount);
        Assert.Equal(3, mesh.IndexCount);
        Assert.Single(mesh.Submeshes);
        Assert.Equal(new[] { 0, 1, 2 }, mesh.Submeshes[0].Indices);
        Assert.NotNull(mesh.Normals);
        Assert.NotNull(mesh.Uv0);
        Assert.Equal(1f, mesh.Positions[3], precision: 5);
    }

    [Fact]
    public void ResolveTextures_uses_extension_substitution()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-mu-tex-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "albedo.dds"), new byte[] { 1, 2, 3 });

            var extract = new ModelExtract(
                "demo",
                version: 5,
                meshes: Array.Empty<MeshData>(),
                materials: new[]
                {
                    new MaterialData("m", "KSP/Diffuse", new[]
                    {
                        new MaterialProperty("_MainTex", MaterialPropertyKind.Texture, new float[] { 1, 1, 0, 0 }, textureIndex: 0),
                    }),
                },
                textureRefs: new[] { "albedo.mbm" }); // fossil extension

            var resolved = extract.ResolveTextures(dir);
            Assert.Single(resolved);
            Assert.Equal(TextureResolveKind.ExtensionSubstituted, resolved[0].Kind);
            Assert.Equal("albedo.mbm", extract.MainTextureRef(extract.Materials[0]));
            Assert.True(File.Exists(resolved[0].ResolvedPath));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }

        // A constructed material reads its main texture index from its _MainTex property.
        var mat = new MaterialData("hull", "KSP/Specular", new[]
        {
            new MaterialProperty("_Color", MaterialPropertyKind.Color, new float[] { 1, 1, 1, 1 }),
            new MaterialProperty("_MainTex", MaterialPropertyKind.Texture, new float[] { 1, 1, 0, 0 }, 2),
        });
        Assert.Equal(2, mat.MainTexIndex);
    }
}
