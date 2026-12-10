// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.SpaceObjects;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 711 (docs/41 §8): a rock is touched as its drawn shape, by the convex hull of the mesh, not by a sphere of its class radius. The gap is measured over the vertices of 40 seeded rocks
/// (radial distance from the rock's centre; the mesh is at most radius 1, so the sphere's gap is 1 minus the vertex's radius and the hull's is the hull's radius along the vertex's direction minus it).
/// </summary>
public class Asteroids711Tests
{
    private const int Seeds = 40;
    private readonly ITestOutputHelper _out;

    public Asteroids711Tests(ITestOutputHelper output) => _out = output;

    private static (double SphereMax, double SphereMean, double HullMax, double HullMean, double HullMin, int MaxFaces) Gap()
    {
        double sphereMax = 0, sphereSum = 0, hullMax = 0, hullSum = 0, hullMin = double.MaxValue;
        var count = 0;
        var maxFaces = 0;
        for (var seed = 1; seed <= Seeds; seed++)
        {
            var mesh = RockShape.Build(seed);
            var turn = RockShape.Turn(seed);
            var collider = RockCollider.Build(seed);
            maxFaces = System.Math.Max(maxFaces, collider.Normals.Length);
            foreach (var p in mesh.Positions)
            {
                var q = turn.Rotate(p);
                var sphere = 1.0 - q.Magnitude;
                var hull = collider.RadiusAlong(q.Normalized) - q.Magnitude;
                sphereMax = System.Math.Max(sphereMax, sphere);
                sphereSum += sphere;
                hullMax = System.Math.Max(hullMax, hull);
                hullMin = System.Math.Min(hullMin, hull);
                hullSum += hull;
                count++;
            }
        }
        return (sphereMax, sphereSum / count, hullMax, hullSum / count, hullMin, maxFaces);
    }

    [Fact]
    public void The_hull_follows_the_drawn_mesh_far_closer_than_the_sphere_did()
    {
        var g = Gap();
        _out.WriteLine($"radial gap, fraction of the radius, over {Seeds} rocks: sphere max {g.SphereMax:F3} mean {g.SphereMean:F3}; hull max {g.HullMax:F3} mean {g.HullMean:F3}; most faces {g.MaxFaces}");
        foreach (var size in new[] { 0, 3, 6 })
        {
            var r = SpaceObjectRules.Radius(size);
            _out.WriteLine($"class {size} (radius {r} m): sphere max {g.SphereMax * r:F2} m mean {g.SphereMean * r:F2} m; hull max {g.HullMax * r:F2} m mean {g.HullMean * r:F2} m");
        }
        Assert.True(g.HullMin > -1e-9, "every mesh vertex is inside the hull");
        Assert.True(g.HullMean < 0.03, $"mean hull gap {g.HullMean}");
        Assert.True(g.HullMax < 0.25, $"max hull gap {g.HullMax}");
        Assert.True(g.SphereMean > 5 * g.HullMean);
        Assert.True(g.MaxFaces < 700, "the face count stays small (cost)");
    }

    [Fact]
    public void A_box_touches_the_hull_where_the_hull_is_and_not_a_sphere_further_out()
    {
        const double scale = 10.0;
        var collider = RockCollider.For(12345);
        var checkedDirections = 0;
        for (var i = 0; i < 60; i++)
        {
            var u = new Vec3(System.Math.Sin(i * 1.7) * System.Math.Cos(i * 0.9), System.Math.Cos(i * 1.3), System.Math.Sin(i * 0.7) * System.Math.Sin(i * 1.1)).Normalized;
            var surface = collider.RadiusAlong(u) * scale; // the hull along u
            // A small axis-aligned box tangent to the surface point's plane would need the face's own normal; a box of half 0.05 at the surface plus 0.5 m is clear, at the surface minus 0.5 m is in.
            var half = new Vec3(0.05, 0.05, 0.05);
            var clear = new OrientedBox(u * (surface + 1.0), Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, half);
            var inside = new OrientedBox(u * (surface - 0.5), Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, half);
            Assert.False(collider.TryBox(clear, scale, out _, out _), $"direction {i} should be clear");
            Assert.True(collider.TryBox(inside, scale, out var depth, out var normal), $"direction {i} should touch");
            Assert.InRange(depth, 0.3, 0.75); // 0.5 m in, a face turned off the line costs a little (cos) and the box a little more
            Assert.True(Vec3.Dot(normal, u) > 0.5, "pushed out, away from the rock");
            checkedDirections++;
        }
        Assert.Equal(60, checkedDirections);
        // A sphere of the radius would have touched the 'clear' box wherever the rock is flatter than its farthest point.
        var flat = 0;
        for (var i = 0; i < 60; i++)
        {
            var u = new Vec3(System.Math.Sin(i * 1.7) * System.Math.Cos(i * 0.9), System.Math.Cos(i * 1.3), System.Math.Sin(i * 0.7) * System.Math.Sin(i * 1.1)).Normalized;
            if (collider.RadiusAlong(u) * scale < scale - 1.5)
                flat++;
        }
        Assert.True(flat > 0, "the rock leaves room inside its bounding sphere");
    }

    [Fact]
    public void The_hull_is_built_once_per_seed()
    {
        Assert.Same(RockCollider.For(99), RockCollider.For(99));
    }
}
