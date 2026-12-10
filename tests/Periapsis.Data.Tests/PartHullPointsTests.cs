// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1505: the hull points' block-skipping scan gives exactly the points of the plain scan of every vertex (first vertex of the largest dot, strict greater-than).</summary>
public class PartHullPointsTests
{
    private static Vec3d[]? Reference(IReadOnlyList<(double X, double Y, double Z)> vertices, double scale)
    {
        if (vertices.Count == 0)
            return null;
        var directions = PartHullPoints.Directions;
        var best = new double[directions.Count];
        var at = new (double X, double Y, double Z)[directions.Count];
        Array.Fill(best, double.NegativeInfinity);
        foreach (var (x, y, z) in vertices)
            for (var i = 0; i < directions.Count; i++)
            {
                var d = directions[i];
                var dot = x * d.X + y * d.Y + z * d.Z;
                if (dot > best[i])
                {
                    best[i] = dot;
                    at[i] = (x, y, z);
                }
            }
        var list = new List<Vec3d>();
        for (var i = 0; i < directions.Count; i++)
        {
            var p = new Vec3d(at[i].X * scale, at[i].Y * scale, at[i].Z * scale);
            if (!list.Any(q => Math.Abs(q.X - p.X) < 1e-6 && Math.Abs(q.Y - p.Y) < 1e-6 && Math.Abs(q.Z - p.Z) < 1e-6))
                list.Add(p);
        }
        return list.ToArray();
    }

    private static void AssertSame(IReadOnlyList<(double X, double Y, double Z)> vertices, double scale)
    {
        var expected = Reference(vertices, scale)!;
        var actual = PartHullPoints.FromVertices(vertices, scale)!;
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].X, actual[i].X);
            Assert.Equal(expected[i].Y, actual[i].Y);
            Assert.Equal(expected[i].Z, actual[i].Z);
        }
    }

    [Fact]
    public void RandomCloudWithRepeatedVerticesGivesThePlainScansPoints()
    {
        var random = new Random(1505);
        var cloud = new List<(double, double, double)>();
        for (var i = 0; i < 3000; i++)
            cloud.Add((random.NextDouble() * 2 - 1, random.NextDouble() * 4 - 2, random.NextDouble() * 1 - 0.5));
        cloud.AddRange(cloud.Take(500)); // the same positions again, later in the order
        AssertSame(cloud, 1.0);
        AssertSame(cloud, 0.5);

        // Merged from TiedVerticesKeepTheFirstOfThem: a cylinder wall and a flat grid, where many vertices share the largest dot
        // of a direction, and the first one in the order must win.
        var tiedCloud = new List<(double, double, double)>();
        for (var ring = 0; ring < 40; ring++)
            for (var k = 0; k < 24; k++)
            {
                var a = k * Math.PI * 2 / 24;
                tiedCloud.Add((0.625 * Math.Cos(a), ring * 0.05, 0.625 * Math.Sin(a)));
            }
        for (var i = -10; i <= 10; i++)
            for (var j = -10; j <= 10; j++)
                tiedCloud.Add((i * 0.1, 2.0, j * 0.1));
        AssertSame(tiedCloud, 1.0);

        // Merged from NoVerticesGiveNoPoints.
        Assert.Null(PartHullPoints.FromVertices(Array.Empty<(double, double, double)>()));
    }
}
