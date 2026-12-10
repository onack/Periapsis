// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

public class SurfacePatchTests
{
    [Fact]
    public void InvalidQuads_and_extent_or_radius_throw()
    {
        // Plan 2218 merge: the extent and radius argument checks run after the quads check.
        InvalidExtentOrRadius_Throws();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SurfacePatch.Generate(0, 0, 1000, quadsPerSide: 0, bodyRadiusMetres: 600_000));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SurfacePatch.Generate(0, 0, 1000, quadsPerSide: -1, bodyRadiusMetres: 600_000));
    }

    private static void InvalidExtentOrRadius_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SurfacePatch.Generate(0, 0, halfExtentMetres: 0, quadsPerSide: 4, bodyRadiusMetres: 600_000));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SurfacePatch.Generate(0, 0, 1000, 4, bodyRadiusMetres: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SurfacePatch.Generate(0, 0, 1000, 4, 600_000, baseRadius: 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void VertexAndTriangleCounts_MatchSharedVertFormula(int quads)
    {
        var mesh = SurfacePatch.Generate(0, 0, 1000, quads, 600_000);

        int expectedVerts = (quads + 1) * (quads + 1);
        int expectedTris = quads * quads * 2;

        Assert.Equal(expectedVerts, mesh.Positions.Length);
        Assert.Equal(expectedVerts, mesh.Uvs.Length);
        Assert.Equal(expectedVerts, mesh.ElevationsMetres.Length);
        Assert.Equal(expectedTris * 3, mesh.Triangles.Length);
    }

    [Fact]
    public void AdjacentQuads_ShareCornerPositionsBitIdentically()
    {
        const int quads = 4;
        var mesh = SurfacePatch.Generate(0.1, -0.4, 2000, quads, 600_000);
        int n = quads + 1;
        // Interior grid point (1,1) is a corner of four quads; they must all index
        // the same slot, so the position is bit-identical by construction.
        int shared = 1 * n + 1;
        var collected = new List<Vec3d>();
        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                if (mesh.Triangles[t + k] == shared)
                    collected.Add(mesh.Positions[mesh.Triangles[t + k]]);
            }
        }

        Assert.True(collected.Count >= 4, $"expected 4+ uses of interior corner, got {collected.Count}");
        foreach (var p in collected)
        {
            Assert.Equal(collected[0].X, p.X);
            Assert.Equal(collected[0].Y, p.Y);
            Assert.Equal(collected[0].Z, p.Z);
        }
    }

    [Fact]
    public void SpacingAtCentre_MatchesFullExtentOverQuads()
    {
        const double halfExtent = 1000.0;
        const int quads = 10;
        const double radius = 600_000.0;
        var mesh = SurfacePatch.Generate(0, 0, halfExtent, quads, radius, baseRadius: radius);

        int n = quads + 1;
        int centre = (n / 2) * n + (n / 2);
        int eastOfCentre = (n / 2) * n + (n / 2 + 1);
        var a = mesh.Positions[centre];
        var b = mesh.Positions[eastOfCentre];
        double chord = (b - a).Length;
        double expected = 2.0 * halfExtent / quads;

        Assert.Equal(expected, chord, 3);
    }

    [Fact]
    public void ElevationCallback_SpikeAtCentreIsNotAveragedAway()
    {
        const double lat0 = 0.2;
        const double lon0 = -1.1;
        const int quads = 4;
        const double spike = 1234.5;

        var mesh = SurfacePatch.Generate(lat0, lon0, 800, quads, 600_000,
            elevationMetresSampler: (lat, lon) =>
                Math.Abs(lat - lat0) < 1e-12 && Math.Abs(lon - lon0) < 1e-12 ? spike : 0.0,
            baseRadius: 0.5);

        int n = quads + 1;
        int centre = (n / 2) * n + (n / 2);
        Assert.Equal(spike, mesh.ElevationsMetres[centre], 9);

        int corner = 0;
        Assert.Equal(0.0, mesh.ElevationsMetres[corner], 9);
    }

    [Fact]
    public void EveryTriangle_IsWoundOutward()
    {
        var mesh = SurfacePatch.Generate(0.15, 0.4, 5000, 6, 600_000);

        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            var p0 = mesh.Positions[mesh.Triangles[t]];
            var p1 = mesh.Positions[mesh.Triangles[t + 1]];
            var p2 = mesh.Positions[mesh.Triangles[t + 2]];
            var outward = p0 + p1 + p2;
            var faceNormal = (p1 - p0).Cross(p2 - p0);
            Assert.True(faceNormal.Dot(outward) > 0,
                "triangle winding must be counter-clockwise from outside");
        }
    }
}
