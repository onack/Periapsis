// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Runtime.CompilerServices;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Physics;

/// <summary>
/// An oriented box: a centre, three unit axes (mutually perpendicular) and the half-length along each (plan 114).
/// </summary>
public readonly record struct OrientedBox(Vec3 Centre, Vec3 AxisX, Vec3 AxisY, Vec3 AxisZ, Vec3 HalfExtents)
{
    /// <summary>Radius of the sphere around the centre that holds the whole box.</summary>
    public double HalfDiagonal => HalfExtents.Magnitude;

    /// <summary>This box moved by <paramref name="offset"/>.</summary>
    public OrientedBox Translated(Vec3 offset) => this with { Centre = Centre + offset };
}

/// <summary>
/// Separating-axis test between two oriented boxes (plan 114): the 3 + 3 face axes and the 9 edge cross products,
/// skipping crosses of near-parallel edges. The overlap is the smallest penetration over the axes.
/// </summary>
public static class OrientedBoxCollision
{
    /// <summary>Cross products shorter than this (edges nearly parallel) are not axes.</summary>
    public const double ParallelEpsilon = 1e-6;

    /// <summary>
    /// <c>true</c> when the boxes overlap. <paramref name="depth"/> is the penetration along the axis of least
    /// penetration and <paramref name="normal"/> the unit vector along that axis pointing from
    /// <paramref name="a"/> to <paramref name="b"/>: moving B by <c>normal * depth</c> (or A by the opposite)
    /// separates them. Both are zero when they do not overlap.
    /// </summary>
    /// <remarks>
    /// Plan 2326: this runs for every box pair that passes the broad phase of a vessel-vessel search (a stage press with debris:
    /// about 5 calls and 100 pairs a frame). It used to allocate three small arrays and a closure per call, 211 KiB a frame of
    /// the deepest-contact search. The axes are read by index now and the test is a method; the arithmetic and the order of the
    /// tests are unchanged, so the result is the same to the bit.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)] // plan 2326: a call per box pair from the first frame, not tier-0 code
    public static bool TryIntersect(in OrientedBox a, in OrientedBox b, out double depth, out Vec3 normal)
    {
        depth = 0;
        normal = Vec3.Zero;

        var delta = b.Centre - a.Centre;
        var bestDepth = double.MaxValue;
        var bestAxis = Vec3.Zero;

        for (var i = 0; i < 3; i++)
            if (!TestAxis(AxisOf(a, i), a, b, delta, ref bestDepth, ref bestAxis))
                return false;
        for (var i = 0; i < 3; i++)
            if (!TestAxis(AxisOf(b, i), a, b, delta, ref bestDepth, ref bestAxis))
                return false;
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
            {
                var cross = Vec3.Cross(AxisOf(a, i), AxisOf(b, j));
                var length = cross.Magnitude;
                if (length < ParallelEpsilon)
                    continue;
                if (!TestAxis(cross / length, a, b, delta, ref bestDepth, ref bestAxis))
                    return false;
            }

        depth = bestDepth;
        normal = bestAxis;
        return true;
    }

    /// <summary>One separating-axis test: <c>false</c> when the axis separates the boxes; otherwise the overlap there may lower the best axis.</summary>
    private static bool TestAxis(Vec3 axis, in OrientedBox a, in OrientedBox b, Vec3 delta, ref double bestDepth, ref Vec3 bestAxis)
    {
        var radiusA = 0.0;
        var radiusB = 0.0;
        for (var i = 0; i < 3; i++)
        {
            radiusA += HalfOf(a, i) * System.Math.Abs(Vec3.Dot(AxisOf(a, i), axis));
            radiusB += HalfOf(b, i) * System.Math.Abs(Vec3.Dot(AxisOf(b, i), axis));
        }

        var along = Vec3.Dot(delta, axis);
        var overlap = radiusA + radiusB - System.Math.Abs(along);
        if (overlap <= 0)
            return false;
        if (overlap < bestDepth)
        {
            bestDepth = overlap;
            bestAxis = along < 0 ? -axis : axis;
        }
        return true;
    }

    private static Vec3 AxisOf(in OrientedBox box, int index) =>
        index switch
        {
            0 => box.AxisX,
            1 => box.AxisY,
            _ => box.AxisZ,
        };

    private static double HalfOf(in OrientedBox box, int index) =>
        index switch
        {
            0 => box.HalfExtents.X,
            1 => box.HalfExtents.Y,
            _ => box.HalfExtents.Z,
        };
}
