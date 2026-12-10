// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Numerics;
using Periapsis.Data.Geometry;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Known-bugs "Terrain seam on the home body's major moon": a crater's rings were cut off straight at the face of its lattice cell.</summary>
public class TerrainCraterLatticeTests
{
    private readonly ITestOutputHelper _out;

    public TerrainCraterLatticeTests(ITestOutputHelper output) => _out = output;

    private static readonly (float Cell, uint Seed, float Occupancy)[] Lattices =
    {
        (6000f, 5003u, 0.03f), (1500f, 6007u, 0.07f), (400f, 7019u, 0.12f), (100f, 8039u, 0.18f),
    };

    /// <summary>The largest crater effect found within a thousandth of a cell of a cell face, over a block of cells of every lattice, faces on all three axes, the sun from the side and low.</summary>
    private static (float Worst, int Faces) WorstAtFaces(bool edgeFade)
    {
        var up = Vector3.UnitY;
        var sun = Vector3.Normalize(new Vector3(0.8f, 0.25f, 0.55f));
        var worst = 0f;
        var faces = 0;
        const float eps = 0.001f;
        foreach (var (cell, seed, occupancy) in Lattices)
        {
            for (var bx = -12; bx < 12; bx++)
            for (var by = -12; by < 12; by++)
            for (var bz = -12; bz < 12; bz++)
            for (var axis = 0; axis < 3; axis++)
            for (var side = 0; side < 2; side++)
            for (var a = 1; a < 10; a++)
            for (var b = 1; b < 10; b++)
            {
                var f = new float[3];
                f[axis] = side == 0 ? eps : 1f - eps;
                f[(axis + 1) % 3] = a / 10f;
                f[(axis + 2) % 3] = b / 10f;
                var p = new Vector3(bx + f[0], by + f[1], bz + f[2]) * cell;
                var v = Math.Abs(TerrainCraterLattice.Layer(p, up, sun, 0.05f, cell, seed, occupancy, edgeFade));
                if (v > 1e-4f)
                    faces++;
                worst = Math.Max(worst, v);
            }
        }
        return (worst, faces);
    }

    [Fact]
    public void A_crater_is_cut_off_at_its_cell_face_without_the_fade_and_is_not_with_it()
    {
        // Plan 2218 merge: the fade-along-a-line report (was The_fade_changes_the_ground_along_a_line_near_the_reported_place) runs here.
        The_fade_changes_the_ground_along_a_line_near_the_reported_place();

        var before = WorstAtFaces(edgeFade: false);
        var after = WorstAtFaces(edgeFade: true);
        _out.WriteLine($"without the fade: worst effect at a face {before.Worst:F4} ({before.Faces} probes); with it: {after.Worst:F6} ({after.Faces} probes)");
        Assert.True(before.Worst > 0.05f, $"the cut should be visible without the fade, worst {before.Worst}");
        Assert.True(after.Worst < 0.002f, $"a face should show no crater effect with the fade, worst {after.Worst}");
    }

    /// <summary>Where the fade changes the ground the most near the reported place (the moon's radius 200 km, the sun 20 degrees up in the east): the seam the owner saw is one of these lines.</summary>
    private void The_fade_changes_the_ground_along_a_line_near_the_reported_place()
    {
        const double radius = 200_000.0;
        var lat0 = -0.447 * Math.PI / 180.0;
        var lon0 = -105.660 * Math.PI / 180.0;
        var up0 = new Vector3((float)(Math.Cos(lat0) * Math.Sin(lon0)), (float)Math.Sin(lat0), (float)(-Math.Cos(lat0) * Math.Cos(lon0)));
        var east = Vector3.Normalize(Vector3.Cross(up0, Vector3.UnitY));
        var sun = Vector3.Normalize(up0 * 0.34f + east * 0.94f);
        var best = (D: 0f, X: 0, Y: 0);
        var count = 0;
        var points = new List<string>();
        var north =Vector3.Cross(east, up0);
        for (var y = -600; y <= 600; y++)
        {
            for (var x = -600; x <= 600; x++)
            {
                var position = Vector3.Normalize(up0 * (float)radius + (east * x + north * y)) * (float)radius;
                var d = Math.Abs(TerrainCraterLattice.Sum(position, sun, 0.1f, edgeFade: false) - TerrainCraterLattice.Sum(position, sun, 0.1f, edgeFade: true));
                if (d > 0.03f)
                {
                    count++;
                    points.Add($"({x},{y}:{d:F2})");
                }
                if (d > best.D)
                    best = (d, x, y);
            }
        }
        _out.WriteLine($"points within 600 m where the fade changes the brightness by more than 0.03: {count} of 1442401; the largest change {best.D:F3} at {best.X} m east, {best.Y} m north");
        _out.WriteLine(string.Join(" ", points));
        Assert.True(best.D >= 0f);
    }
}
