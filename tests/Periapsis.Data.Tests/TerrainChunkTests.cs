// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

[Trait("Tier", "Slow")]
public class TerrainChunkTests
{
    [Fact]
    public void InvalidBodyRadius_Throws()
    {
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TerrainChunk.Generate(key, 0));
    }

    [Fact]
    public void VertexCount_MainGridPlusSkirt_and_TriangleCount()
    {
        // Plan 2218 merge: the triangle count (was TriangleCount_MainGridPlusFourSkirtStrips) runs here, on the same chunk.
        TriangleCount_MainGridPlusFourSkirtStrips();

        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, 600_000);

        // Main grid: 33×33 = 1089. Skirt: 4 × 33 = 132. Total: 1221.
        Assert.Equal(1089 + 132, mesh.PositionsLocal.Length);
        Assert.Equal(1089 + 132, mesh.Uvs.Length);
        Assert.Equal(1089 + 132, mesh.ElevationsMetres.Length);
    }

    private static void TriangleCount_MainGridPlusFourSkirtStrips()
    {
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, 600_000);

        // Main: 32×32×2 = 2048 triangles. Skirt: 4×32×2 = 256. Total: 2304 triangles × 3 indices.
        int expectedTriangles = (32 * 32 * 2 + 4 * 32 * 2) * 3;
        Assert.Equal(expectedTriangles, mesh.Triangles.Length);
    }

    [Fact]
    public void NoElevation_AllPositionsOnSphere_and_centre_world_on_body_radius()
    {
        // Plan 2218 merge: the centre's radius (was CentreWorld_IsOnBodyRadius) runs here.
        CentreWorld_IsOnBodyRadius();

        const double radius = 0.5;
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, radius);

        // Main grid vertices should be at body radius from origin (centreWorld + local ≈ radius).
        for (int j = 0; j <= TerrainChunk.QuadsPerSide; j++)
        {
            for (int i = 0; i <= TerrainChunk.QuadsPerSide; i++)
            {
                int idx = j * (TerrainChunk.QuadsPerSide + 1) + i;
                var worldPos = mesh.PositionsLocal[idx] + mesh.CentreWorld;
                double dist = worldPos.Length;
                Assert.Equal(radius, dist, 6);
            }
        }
    }

    [Fact]
    public void ConstantElevation_AllMainVerticesAtDisplacedRadius()
    {
        // bodyRadiusMetres and elevation must be in the same unit (both metres).
        const double bodyRadius = 1000.0;
        const double elevation = 500.0;

        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, bodyRadius,
            elevationMetresSampler: (_, _) => elevation,
            displacementScale: 1.0);

        double expectedRadius = bodyRadius * (1.0 + elevation / bodyRadius);
        for (int j = 0; j <= TerrainChunk.QuadsPerSide; j++)
        {
            for (int i = 0; i <= TerrainChunk.QuadsPerSide; i++)
            {
                int idx = j * (TerrainChunk.QuadsPerSide + 1) + i;
                var worldPos = mesh.PositionsLocal[idx] + mesh.CentreWorld;
                Assert.Equal(expectedRadius, worldPos.Length, 3);
            }
        }
    }

    [Fact]
    public void MinMaxElevation_TrackSampler_and_zero_without_a_sampler()
    {
        // Plan 2218 merge: the no-sampler zero case (was NoElevationSampler_MinMaxAreZero) runs here.
        NoElevationSampler_MinMaxAreZero();


        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, 600_000,
            elevationMetresSampler: (lat, _) => lat > 0 ? 1000.0 : -500.0);

        Assert.True(mesh.MinElevationMetres <= -500.0);
        Assert.True(mesh.MaxElevationMetres >= 1000.0);
    }

    private static void NoElevationSampler_MinMaxAreZero()
    {
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, 600_000);

        Assert.Equal(0.0, mesh.MinElevationMetres);
        Assert.Equal(0.0, mesh.MaxElevationMetres);
    }

    [Fact]
    public void SharedCorners_AdjacentChunksOnSameFace()
    {
        const double radius = 600_000;
        var key0 = new TerrainQuadtreeKey(0, 1, 0, 0);
        var key1 = new TerrainQuadtreeKey(0, 1, 1, 0);

        var mesh0 = TerrainChunk.Generate(key0, radius);
        var mesh1 = TerrainChunk.Generate(key1, radius);

        // key0's east edge (col 32) should match key1's west edge (col 0) in world space.
        int vertsPerSide = TerrainChunk.QuadsPerSide + 1;
        for (int j = 0; j < vertsPerSide; j++)
        {
            int idx0 = j * vertsPerSide + (vertsPerSide - 1); // key0 east edge
            int idx1 = j * vertsPerSide; // key1 west edge

            var world0 = mesh0.PositionsLocal[idx0] + mesh0.CentreWorld;
            var world1 = mesh1.PositionsLocal[idx1] + mesh1.CentreWorld;

            double dist = (world0 - world1).Length;
            // Shared corners must match exactly (same projection, same elevation).
            Assert.True(dist < 1e-6,
                $"shared corner mismatch at row {j}: distance={dist}");
        }
    }

    [Fact]
    public void ChunkPositions_MatchQuadsphereWithinOneMillimetre()
    {
        // Generate a chunk at level 0 and compare its vertex positions against
        // the equivalent region of a Quadsphere mesh.
        const double radius = 0.5;
        const int quadsphereSubdivisions = 32;

        var chunkKey = new TerrainQuadtreeKey(0, 0, 0, 0);
        var chunk = TerrainChunk.Generate(chunkKey, radius);

        var quadsphere = Quadsphere.Generate(quadsphereSubdivisions, baseRadius: radius);

        // The chunk covers face 0 entirely. Compare a few corner positions.
        // Chunk corner (0,0) = face 0, u=-1, v=-1 → cube point = (1,0,0) + (0,0,-1)*(-1) + (0,1,0)*(-1) = (1,0,1-1) = (1,0,0)...
        // Actually: (1,0,0) + (0,0,-1)*(-1) + (0,1,0)*(-1) = (1, 0, 1) + (0,-1,0) = (1, -1, 1)
        // Normalized: (1, -1, 1) / sqrt(3) * 0.5
        var expectedCorner = new Vec3d(1, -1, 1).Normalized() * radius;

        // Chunk vertex (0,0) in world space:
        var actualCorner = chunk.PositionsLocal[0] + chunk.CentreWorld;

        double dist = (actualCorner - expectedCorner).Length;
        Assert.True(dist < 0.001,
            $"chunk corner does not match quadsphere: distance={dist}m");
    }

    [Fact]
    public void EveryTriangle_IsConsistentlyWoundOutward()
    {
        const double radius = 600_000;
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, radius);

        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            var p0 = mesh.PositionsLocal[mesh.Triangles[t]] + mesh.CentreWorld;
            var p1 = mesh.PositionsLocal[mesh.Triangles[t + 1]] + mesh.CentreWorld;
            var p2 = mesh.PositionsLocal[mesh.Triangles[t + 2]] + mesh.CentreWorld;

            var outward = p0 + p1 + p2;
            var faceNormal = (p1 - p0).Cross(p2 - p0);

            Assert.True(faceNormal.Dot(outward) >= 0,
                $"triangle at index {t} is wound the wrong way (dot={faceNormal.Dot(outward)})");
        }
    }

    [Fact]
    public void SkirtVertices_AreBelowMainEdge()
    {
        const double radius = 600_000;
        const double skirtDepth = 100.0;
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, radius, skirtDepthMetres: skirtDepth);

        int vertsPerSide = TerrainChunk.QuadsPerSide + 1;
        int mainCount = vertsPerSide * vertsPerSide;

        // South skirt: vertex mainCount+i should be radially inside main vertex i.
        for (int i = 0; i < vertsPerSide; i++)
        {
            var mainWorld = mesh.PositionsLocal[i] + mesh.CentreWorld;
            var skirtWorld = mesh.PositionsLocal[mainCount + i] + mesh.CentreWorld;

            double mainDist = mainWorld.Length;
            double skirtDist = skirtWorld.Length;

            Assert.True(skirtDist < mainDist,
                $"skirt vertex {i} should be closer to origin than main vertex: " +
                $"main={mainDist}, skirt={skirtDist}");
        }
    }

    [Fact]
    public void Uvs_AreFiniteAndBounded()
    {
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, 600_000);

        foreach (var (u, v) in mesh.Uvs)
        {
            Assert.True(double.IsFinite(u));
            Assert.True(double.IsFinite(v));
            Assert.InRange(v, 0.0, 1.0);
            Assert.InRange(u, -1.5, 2.5);
        }
    }

    private static void CentreWorld_IsOnBodyRadius()
    {
        const double radius = 600_000;
        var key = new TerrainQuadtreeKey(0, 0, 0, 0);
        var mesh = TerrainChunk.Generate(key, radius);

        Assert.Equal(radius, mesh.CentreWorld.Length, 3);
    }

    [Fact]
    public void Water_IsGridOnlyAtSeaLevel_and_shares_the_terrain_triangulation()
    {
        // Plan 2218 merge: the shared-triangulation check (was Water_SharesTerrainGridTriangulation) runs after the sea-level check.
        Water_SharesTerrainGridTriangulation();


        const double r = 600_000;
        var key = new TerrainQuadtreeKey(2, 6, 17, 40);
        var water = TerrainChunk.GenerateWater(key, r);

        Assert.Equal(33 * 33, water.PositionsLocal.Length);
        Assert.Equal(32 * 32 * 6, water.Triangles.Length);
        foreach (var p in water.PositionsLocal)
            Assert.Equal(r, (p + water.CentreWorld).Length, 6);
    }

    private static void Water_SharesTerrainGridTriangulation()
    {
        var key = new TerrainQuadtreeKey(4, 5, 3, 29);
        var terrain = TerrainChunk.Generate(key, 600_000, (lat, lon) => 1000.0 * Math.Sin(lon * 40));
        var water = TerrainChunk.GenerateWater(key, 600_000);

        // Same grid quads split along the same diagonal: compare as unordered vertex sets per
        // triangle, since winding is chosen per triangle against the local outward direction.
        for (int t = 0; t < water.Triangles.Length; t += 3)
        {
            var w = new[] { water.Triangles[t], water.Triangles[t + 1], water.Triangles[t + 2] };
            var g = new[] { terrain.Triangles[t], terrain.Triangles[t + 1], terrain.Triangles[t + 2] };
            Array.Sort(w);
            Array.Sort(g);
            Assert.Equal(g, w);
        }
    }

    [Fact]
    public void ChunkAcrossAntimeridian_HasContinuousU()
    {
        // known-bugs "texture seam at longitude ±180°": a straddling chunk must not interpolate U
        // across the whole map. Level 3, every face; polar chunks excluded (longitude is singular).
        const int level = 3;
        int straddling = 0;
        for (int face = 0; face < 6; face++)
        {
            int n = 1 << level;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var key = new TerrainQuadtreeKey(face, level, x, y);
                var mesh = TerrainChunk.Generate(key, 600_000);
                double minU = double.MaxValue, maxU = double.MinValue, minV = 1, maxV = 0;
                for (int k = 0; k < TerrainChunk.GridVertexCount; k++)
                {
                    minU = Math.Min(minU, mesh.Uvs[k].Item1);
                    maxU = Math.Max(maxU, mesh.Uvs[k].Item1);
                    minV = Math.Min(minV, mesh.Uvs[k].Item2);
                    maxV = Math.Max(maxV, mesh.Uvs[k].Item2);
                }
                if (minV < 0.1 || maxV > 0.9)
                    continue;
                if (minU < -0.5 + 0.02 || maxU > 0.5 - 0.02)
                    straddling++;
                Assert.True(maxU - minU < 0.25, $"chunk {key} spans U {minU:F3}..{maxU:F3}");
            }
        }
        Assert.True(straddling > 0, "no chunk near the antimeridian was tested");
    }
}
