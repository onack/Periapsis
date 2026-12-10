// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 296: which way each skirt wall faces, per face and edge, so a wall seen from the neighbouring chunk is drawn under back-face culling.</summary>
public class TerrainSkirtWindingTests
{
    private readonly ITestOutputHelper _out;
    public TerrainSkirtWindingTests(ITestOutputHelper output) => _out = output;

    private const double Radius = 600_000;

    /// <summary>Per skirt triangle: true when the front face (counter-clockwise in mesh space) points away from the chunk centre.</summary>
    private static List<(int Edge, bool Outward)> Walls(int face, int level, int x, int y)
    {
        var key = new TerrainQuadtreeKey(face, level, x, y);
        var mesh = TerrainChunk.Generate(key, Radius, skirtDepthMetres: 2000.0);
        var centreDir = mesh.CentreWorld.Normalized();
        var result = new List<(int, bool)>();
        var gridTriangles = TerrainChunk.QuadsPerSide * TerrainChunk.QuadsPerSide * 6;
        var perEdge = TerrainChunk.QuadsPerSide * 6;
        for (var t = gridTriangles; t < mesh.Triangles.Length; t += 3)
        {
            var p0 = mesh.PositionsLocal[mesh.Triangles[t]];
            var p1 = mesh.PositionsLocal[mesh.Triangles[t + 1]];
            var p2 = mesh.PositionsLocal[mesh.Triangles[t + 2]];
            var n = (p1 - p0).Cross(p2 - p0);
            var centroid = (p0 + p1 + p2) * (1.0 / 3.0); // relative to the chunk centre
            var tangential = centroid - centreDir * centroid.Dot(centreDir);
            result.Add(((t - gridTriangles) / perEdge, n.Dot(tangential) > 0));
        }
        return result;
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(7, 3, 100)]
    public void EverySkirtWall_FacesAwayFromItsChunk_OnEveryFace(int level, int x, int y)
    {
        for (var face = 0; face < 6; face++)
        {
            var walls = Walls(face, level, x, y);
            Assert.Equal(4 * TerrainChunk.QuadsPerSide * 2, walls.Count);
            _out.WriteLine($"face {face}: {walls.Count(w => w.Outward)} of {walls.Count} skirt triangles face away from the chunk");
            Assert.All(walls, w => Assert.True(w.Outward, $"face {face} level {level}: a skirt triangle faces into its chunk"));
        }
    }

    [Fact]
    public void EverySkirtTriangle_StillCoversItsWallOnce()
    {
        // The wall quads are unchanged in which vertices they join: only the order within a triangle may differ.
        var key = new TerrainQuadtreeKey(2, 6, 20, 41);
        var mesh = TerrainChunk.Generate(key, Radius, skirtDepthMetres: 500.0);
        var seen = new HashSet<(int, int, int)>();
        for (var t = TerrainChunk.QuadsPerSide * TerrainChunk.QuadsPerSide * 6; t < mesh.Triangles.Length; t += 3)
        {
            var ids = new[] { mesh.Triangles[t], mesh.Triangles[t + 1], mesh.Triangles[t + 2] };
            Array.Sort(ids);
            Assert.True(seen.Add((ids[0], ids[1], ids[2])), "a wall triangle appears twice");
        }
        Assert.Equal(256, seen.Count);
    }
}
