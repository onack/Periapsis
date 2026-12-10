// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Tests;

public class MomentOfInertiaTests
{
    [Fact]
    public void Matches_hand_computed_value_for_three_part_craft()
    {
        // CoM at origin. Parts:
        //  a: mass 2 at (3, 0, 0)  -> r^2 = 9  -> contributes 2 * 9  = 18
        //  b: mass 1 at (0, 4, 0)  -> r^2 = 16 -> contributes 1 * 16 = 16
        //  c: mass 3 at (0, 0, 1)  -> r^2 = 1  -> contributes 3 * 1  = 3
        // I = 18 + 16 + 3 = 37
        var parts = new[]
        {
            new CraftAssemblyPart("a_1", "a", new Pose(new Vec3(3, 0, 0), Quat.Identity), 2.0),
            new CraftAssemblyPart("b_2", "b", new Pose(new Vec3(0, 4, 0), Quat.Identity), 1.0),
            new CraftAssemblyPart("c_3", "c", new Pose(new Vec3(0, 0, 1), Quat.Identity), 3.0),
        };

        var i = MomentOfInertia.Compute(parts, Vec3.Zero);

        Assert.Equal(37.0, i, precision: 9);

        // CoM at (1, 0, 0): a 2 kg at offset (2,0,0) gives 8, b 5 kg at offset (0,2,0) gives 20; I = 28.
        var offset = new[]
        {
            new CraftAssemblyPart("a_1", "a", new Pose(new Vec3(3, 0, 0), Quat.Identity), 2.0),
            new CraftAssemblyPart("b_2", "b", new Pose(new Vec3(1, 2, 0), Quat.Identity), 5.0),
        };
        Assert.Equal(28.0, MomentOfInertia.Compute(offset, new Vec3(1, 0, 0)), precision: 9);

        // A part of unknown mass is skipped, not treated as zero: b alone, 4 kg at (2,0,0), gives 16.
        var unknown = new[]
        {
            new CraftAssemblyPart("a_1", "a", new Pose(new Vec3(10, 10, 10), Quat.Identity), null),
            new CraftAssemblyPart("b_2", "b", new Pose(new Vec3(2, 0, 0), Quat.Identity), 4.0),
        };
        Assert.Equal(16.0, MomentOfInertia.Compute(unknown, Vec3.Zero), precision: 9);

        // Plan 1683: per axis, the diagonal of the point-mass tensor (about x: y+z = 19, about y: x+z = 21, about z: x+y = 34), plus the shape share.
        var plain = MomentOfInertia.PerAxis(parts, Vec3.Zero, MomentOfInertia.Compute(parts, Vec3.Zero));
        Assert.Equal(19.0, plain.X, precision: 9);
        Assert.Equal(21.0, plain.Y, precision: 9);
        Assert.Equal(34.0, plain.Z, precision: 9);
        // A scalar with 5 of shape terms above the point masses' 37 adds 5 to each axis.
        var shaped = MomentOfInertia.PerAxis(parts, Vec3.Zero, 42.0);
        Assert.Equal(24.0, shaped.X, precision: 9);
        Assert.Equal(39.0, shaped.Z, precision: 9);
    }

    /// <summary>
    /// A wide, flat part (large extent) at a given offset yields strictly more I than
    /// the same mass treated as a point — confirms shape term adds in the intended direction.
    /// </summary>
    [Fact]
    public void Large_extent_strictly_increases_moment_of_inertia()
    {
        // Single part: mass 1, at offset (5, 0, 0), CoM at origin.
        // Point-mass-only: I = 1 × 25 = 25.
        // With extent (5, 5, 5): I_shape = (2/9) × 1 × (25+25+25) = (2/9) × 75 ≈ 16.67
        // Total = 25 + 16.67 = 41.67 > 25.
        var extent = new Vec3d(5, 5, 5);
        var cube = new DragCube("Default",
            new[] { new DragCubeFace(0.8, 0.75, 0.5), new DragCubeFace(0.8, 0.75, 0.5),
                    new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0),
                    new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0) },
            new Vec3d(0, 0, 0), extent);
        var partsExtents = new Dictionary<string, DragCube> { ["flatPart"] = cube };

        var partsWithShape = new[]
        {
            new CraftAssemblyPart("flatPart_1", "flatPart", new Pose(new Vec3(5, 0, 0), Quat.Identity), 1.0),
        };
        var iWithShape = MomentOfInertia.Compute(partsWithShape, Vec3.Zero, partsExtents);

        // Same parts without extents → point-mass only.
        var iNoShape = MomentOfInertia.Compute(partsWithShape, Vec3.Zero, null);

        Assert.True(iWithShape > iNoShape,
            $"I with shape ({iWithShape}) should exceed point-mass only ({iNoShape})");
    }

    /// <summary>
    /// A part with no resolvable extent contributes exactly the point-mass term.
    /// Regression: ensures the 021c change does not alter behaviour for parts without drag-cube data.
    /// </summary>
    [Fact]
    public void No_resolved_extent_preserves_point_mass_only_behavior()
    {
        var parts = new[]
        {
            new CraftAssemblyPart("a_1", "a", new Pose(new Vec3(3, 0, 0), Quat.Identity), 2.0),
            new CraftAssemblyPart("b_2", "b", new Pose(new Vec3(0, 4, 0), Quat.Identity), 1.0),
        };

        // With empty extents dictionary → parts "a" and "b" have no entries.
        var emptyExtents = new Dictionary<string, DragCube>();
        var iEmptyExtents = MomentOfInertia.Compute(parts, Vec3.Zero, emptyExtents);

        // Same result as point-mass-only.
        var iPointOnly = MomentOfInertia.Compute(parts, Vec3.Zero, null);

        Assert.Equal(iPointOnly, iEmptyExtents);
    }

    /// <summary>
    /// Hand-computed fixture: known masses, known extents, known offsets checked against formula.
    /// Two parts with different sizes at the same offset should yield different totals.
    /// </summary>
    [Fact]
    public void Hand_computed_fixture_with_known_extents()
    {
        // Expected value is derived from the textbook solid-box principal inertias rather than
        // restating MomentOfInertia's own rearranged constant — the earlier revision of this fixture
        // hard-coded (2/9)·m·Σe², which is the half-extent form, and so agreed with the 4×-too-large
        // shape term instead of catching it. DragCube.Extent is the full box size (docs/09 §1.5.1).
        //
        // Solid box, full sides (a,b,c): I_x = (1/12)·m·(b²+c²), and the three principal values
        // average to the single scalar this type reports.
        static double BoxShape(double mass, double a, double b, double c)
        {
            var ix = (1.0 / 12.0) * mass * (b * b + c * c);
            var iy = (1.0 / 12.0) * mass * (a * a + c * c);
            var iz = (1.0 / 12.0) * mass * (a * a + b * b);
            return (ix + iy + iz) / 3.0;
        }

        // Part A: mass 2 at (2,0,0), full sides 1×1×1 -> point 2*4 = 8, shape = 1/3
        // Part B: mass 1 at (0,3,0), full sides 0.5³   -> point 1*9 = 9, shape = 1/24
        double expected =
            8.0 + BoxShape(2.0, 1.0, 1.0, 1.0)
            + 9.0 + BoxShape(1.0, 0.5, 0.5, 0.5);

        var cubeA = new DragCube("Default",
            new[] { new DragCubeFace(0.8, 0.75, 0.5), new DragCubeFace(0.8, 0.75, 0.5),
                    new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0),
                    new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0) },
            new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
        var cubeB = new DragCube("Default",
            new[] { new DragCubeFace(0.8, 0.75, 0.5), new DragCubeFace(0.8, 0.75, 0.5),
                    new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0),
                    new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0) },
            new Vec3d(0, 0, 0), new Vec3d(0.5, 0.5, 0.5));

        var partsExtents = new Dictionary<string, DragCube>
        {
            ["small"] = cubeA,
            ["tiny"] = cubeB,
        };

        var parts = new[]
        {
            new CraftAssemblyPart("small_1", "small", new Pose(new Vec3(2, 0, 0), Quat.Identity), 2.0),
            new CraftAssemblyPart("tiny_2", "tiny", new Pose(new Vec3(0, 3, 0), Quat.Identity), 1.0),
        };

        var i = MomentOfInertia.Compute(parts, Vec3.Zero, partsExtents);

        Assert.Equal(expected, i, precision: 9);
    }
}
