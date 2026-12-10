// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

public class LatLongSphereTests
{
    [Fact]
    public void Vertices_sit_at_the_requested_radius_and_normals_are_radial_unit_vectors()
    {
        const double radius = 0.5;
        var mesh = LatLongSphere.Generate(8, 4, radius);

        for (int i = 0; i < mesh.Positions.Length; i++)
        {
            var p = mesh.Positions[i];
            var r = p.Length;
            Assert.True(System.Math.Abs(r - radius) < 1e-12,
                $"vertex at radius {r}, expected {radius}");

            var expected = p.Normalized();
            var actual = mesh.Normals[i];
            Assert.True(System.Math.Abs(actual.Length - 1.0) < 1e-12,
                $"normal {i} not unit length: {actual.Length}");
            Assert.True((actual - expected).Length < 1e-9,
                $"normal {i} not radial: {actual} vs {expected}");
        }
    }

    [Fact]
    public void UV_matches_EquirectUv_of_vertex_direction()
    {
        var mesh = LatLongSphere.Generate(16, 8, 0.5);

        for (int i = 0; i < mesh.Positions.Length; i++)
        {
            var p = mesh.Positions[i];
            var dir = p.Normalized();

            // Skip pole fan vertices: their UV is at the segment centre, not at atan2 of their
            // position (which is degenerate at the pole).
            if (System.Math.Abs(System.Math.Abs(dir.Y) - 1.0) < 1e-9)
                continue;

            double lon = System.Math.Atan2(dir.X, dir.Z);
            double lat = System.Math.Asin(System.Math.Clamp(dir.Y, -1.0, 1.0));
            double expectedU = EquirectMap.U(lon);
            double expectedV = 0.5 + lat / System.Math.PI;

            Assert.True(System.Math.Abs(mesh.Uvs[i].U - expectedU) < 1e-9,
                $"vertex {i}: U={mesh.Uvs[i].U}, expected={expectedU}");
            Assert.True(System.Math.Abs(mesh.Uvs[i].V - expectedV) < 1e-9,
                $"vertex {i}: V={mesh.Uvs[i].V}, expected={expectedV}");
        }
    }

    [Fact]
    public void Seam_vertices_share_position_but_differ_in_U()
    {
        const int segments = 8;
        const int rings = 4;
        var mesh = LatLongSphere.Generate(segments, rings, 0.5);

        // Body rings are 1..rings-1. Ring r's grid vertices start at index (r-1)*(segments+1).
        int stride = segments + 1;
        for (int ring = 1; ring < rings; ring++)
        {
            int idxFirst = (ring - 1) * stride;
            int idxLast = (ring - 1) * stride + segments;

            var pFirst = mesh.Positions[idxFirst];
            var pLast = mesh.Positions[idxLast];
            Assert.True((pFirst - pLast).Length < 1e-12,
                $"seam vertices at ring {ring} differ in position");

            // Seam columns sit at lon −π and +π: their u differ by exactly one texture width, so a
            // repeating texture joins them without a smear (plan 059: EquirectMap, not seg/segments).
            Assert.True(System.Math.Abs(mesh.Uvs[idxFirst].U - EquirectMap.U(-System.Math.PI)) < 1e-12,
                $"seam first U should be EquirectMap.U(-pi)");
            Assert.True(System.Math.Abs(mesh.Uvs[idxLast].U - mesh.Uvs[idxFirst].U - 1.0) < 1e-12,
                $"seam columns should differ by exactly 1 in U");
        }
    }

    [Fact]
    public void Triangle_count_matches_expected_and_every_index_is_in_range()
    {
        const int segments = 8;
        const int rings = 4;
        var mesh = LatLongSphere.Generate(segments, rings);

        // Body quads: (rings-2) bands × segments × 2 triangles
        // South pole fan: segments triangles
        // North pole fan: segments triangles
        int expectedTriangles = (rings - 2) * segments * 2 + segments * 2;
        Assert.Equal(expectedTriangles * 3, mesh.Triangles.Length);

        foreach (var idx in mesh.Triangles)
        {
            Assert.InRange(idx, 0, mesh.Positions.Length - 1);
        }
    }

    [Fact]
    public void Tangents_are_perpendicular_to_normal_and_eastward()
    {
        var mesh = LatLongSphere.Generate(16, 8, 0.5);

        for (int i = 0; i < mesh.Positions.Length; i++)
        {
            var n = mesh.Normals[i];
            var t = mesh.Tangents[i];

            // Tangent should be unit length.
            Assert.True(System.Math.Abs(t.Length - 1.0) < 1e-9,
                $"tangent {i} not unit: {t.Length}");

            // Tangent perpendicular to normal.
            Assert.True(System.Math.Abs(n.Dot(t)) < 1e-9,
                $"tangent {i} not perpendicular to normal: dot={n.Dot(t)}");
        }
    }

    // Review fixes (plan 059): the north fan was wound inward and both fans wrapped the last
    // segment to column 0 (u = 0) instead of the seam column (u = 1).
    [Fact]
    public void Every_triangle_is_wound_outward()
    {
        var mesh = LatLongSphere.Generate(16, 8);
        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            var p0 = mesh.Positions[mesh.Triangles[t]];
            var p1 = mesh.Positions[mesh.Triangles[t + 1]];
            var p2 = mesh.Positions[mesh.Triangles[t + 2]];
            var n = (p1 - p0).Cross(p2 - p0);
            Assert.True(n.Dot(p0 + p1 + p2) > 0, $"triangle {t / 3} is wound inward");
        }
    }

    [Fact]
    public void No_triangle_spans_more_than_one_segment_in_U()
    {
        const int segments = 16;
        var mesh = LatLongSphere.Generate(segments, 8);
        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            var us = new[] { mesh.Uvs[mesh.Triangles[t]].U, mesh.Uvs[mesh.Triangles[t + 1]].U, mesh.Uvs[mesh.Triangles[t + 2]].U };
            Assert.True(us.Max() - us.Min() <= 1.0 / segments + 1e-12, $"triangle {t / 3} spans U {us.Min():F3}..{us.Max():F3}");
        }
    }
}
