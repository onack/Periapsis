// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Physics;

/// <summary>
/// Vessel against vessel by their parts' boxes (plan 114), replacing the bounding-sphere push of
/// <see cref="VesselActivationRanges.TryComputeSphereCollision"/> where both vessels have part boxes. Linear only.
/// </summary>
public static class VesselPartCollision
{
    /// <summary>
    /// Same contract as <see cref="VesselActivationRanges.TryComputeSphereCollision"/>: the position and velocity
    /// change each body would receive, touching neither state; <c>false</c> (all four zero) when nothing touches.
    /// </summary>
    /// <param name="a">State of vessel A (position is its centre of mass).</param>
    /// <param name="b">State of vessel B.</param>
    /// <param name="boxesA">A's part boxes, centre relative to A's CoM, in the world-aligned frame.</param>
    /// <param name="boxesB">B's part boxes, likewise.</param>
    /// <param name="radiusA">A's bounding-sphere radius (the broad phase).</param>
    /// <param name="radiusB">B's bounding-sphere radius.</param>
    /// <param name="skipA">Part instance ids of A whose boxes do not collide (docking ports and their parents).</param>
    /// <param name="skipB">Part instance ids of B whose boxes do not collide.</param>
    public static bool TryCompute(
        in PhysicsState a,
        in PhysicsState b,
        IReadOnlyList<PartBox> boxesA,
        IReadOnlyList<PartBox> boxesB,
        double radiusA,
        double radiusB,
        ISet<string>? skipA,
        ISet<string>? skipB,
        out Vec3 positionChangeA,
        out Vec3 velocityChangeA,
        out Vec3 positionChangeB,
        out Vec3 velocityChangeB)
    {
        return ComputeFromContact(a, b, DeepestContact(a, b, boxesA, boxesB, radiusA, radiusB, skipA, skipB),
            out positionChangeA, out velocityChangeA, out positionChangeB, out velocityChangeB);
    }

    /// <summary>
    /// Plan 2307: the push of <see cref="TryCompute"/> for a contact already found by <see cref="DeepestContact"/> on the same boxes (a caller that
    /// needs the contact too does not search the box pairs twice). Null contact: no push.
    /// </summary>
    public static bool ComputeFromContact(
        in PhysicsState a,
        in PhysicsState b,
        VesselPartContact? found,
        out Vec3 positionChangeA,
        out Vec3 velocityChangeA,
        out Vec3 positionChangeB,
        out Vec3 velocityChangeB)
    {
        positionChangeA = velocityChangeA = positionChangeB = velocityChangeB = Vec3.Zero;

        if (found is not { } contact)
            return false;
        var bestDepth = contact.Depth;
        var bestNormal = contact.Normal;

        var massA = a.Mass > 0 ? a.Mass : 1.0;
        var massB = b.Mass > 0 ? b.Mass : 1.0;
        var invMassSum = 1.0 / massA + 1.0 / massB;

        positionChangeA = -bestNormal * (bestDepth * (1.0 / massA) / invMassSum);
        positionChangeB = bestNormal * (bestDepth * (1.0 / massB) / invMassSum);

        var closing = Vec3.Dot(b.Velocity - a.Velocity, bestNormal);
        if (closing >= 0)
            return true;

        var impulse = -(1.0 + VesselActivationRanges.Restitution) * closing / invMassSum;
        velocityChangeA = -bestNormal * (impulse / massA);
        velocityChangeB = bestNormal * (impulse / massB);
        return true;
    }

    /// <summary>
    /// Plan 323: a sphere (a person standing or flying, radius <paramref name="radiusA"/> about <paramref name="a"/>'s position) against vessel B's part boxes.
    /// The same contract as <see cref="TryCompute"/>, with the normal from the sphere to B's box. The sphere is pushed out of the deepest box by the way of the
    /// closest point on the box, so it stops at the box's face with its own radius left between (a sphere against the vessel's bounding sphere stopped
    /// a person 1.2 m short of a pod's hull).
    /// </summary>
    public static bool TrySphereAgainstBoxes(
        in PhysicsState a,
        double radiusA,
        in PhysicsState b,
        IReadOnlyList<PartBox> boxesB,
        ISet<string>? skipB,
        out Vec3 positionChangeA,
        out Vec3 velocityChangeA,
        out Vec3 positionChangeB,
        out Vec3 velocityChangeB) =>
        TrySphereAgainstBoxes(a, radiusA, b, boxesB, skipB, out positionChangeA, out velocityChangeA, out positionChangeB, out velocityChangeB, out _, out _);

    /// <summary>
    /// The same test, which also says which of B's parts the
    /// sphere is deepest in (plan 697: the part of a craft that touches a rock, which decides whether a grabbing unit latches) and the contact normal (from the sphere to the box).
    /// </summary>
    public static bool TrySphereAgainstBoxes(
        in PhysicsState a,
        double radiusA,
        in PhysicsState b,
        IReadOnlyList<PartBox> boxesB,
        ISet<string>? skipB,
        out Vec3 positionChangeA,
        out Vec3 velocityChangeA,
        out Vec3 positionChangeB,
        out Vec3 velocityChangeB,
        out string? deepestPartB,
        out Vec3 contactNormal)
    {
        positionChangeA = velocityChangeA = positionChangeB = velocityChangeB = Vec3.Zero;
        deepestPartB = null;
        contactNormal = Vec3.Zero;
        var bestDepth = 0.0;
        var bestNormal = Vec3.Zero;
        foreach (var pb in boxesB)
        {
            if (skipB is not null && skipB.Contains(pb.PartInstanceId))
                continue;
            var box = pb.Box.Translated(b.Position);
            var d = a.Position - box.Centre;
            var reach = box.HalfDiagonal + radiusA;
            if (d.SqrMagnitude >= reach * reach)
                continue;
            var local = new[] { Vec3.Dot(d, box.AxisX), Vec3.Dot(d, box.AxisY), Vec3.Dot(d, box.AxisZ) };
            var half = new[] { box.HalfExtents.X, box.HalfExtents.Y, box.HalfExtents.Z };
            var axes = new[] { box.AxisX, box.AxisY, box.AxisZ };
            var clamped = new double[3];
            var inside = true;
            for (var i = 0; i < 3; i++)
            {
                clamped[i] = System.Math.Clamp(local[i], -half[i], half[i]);
                if (System.Math.Abs(local[i]) > half[i])
                    inside = false;
            }
            double depth;
            Vec3 normal; // from the sphere to the box
            if (!inside)
            {
                var closest = box.Centre + axes[0] * clamped[0] + axes[1] * clamped[1] + axes[2] * clamped[2];
                var gap = a.Position - closest;
                var distance = gap.Magnitude;
                if (distance >= radiusA)
                    continue;
                depth = radiusA - distance;
                normal = distance > 1e-12 ? gap / -distance : Vec3.UnitX;
            }
            else
            {
                // The centre is inside the box: out through the nearest face.
                var axis = 0;
                var least = double.MaxValue;
                for (var i = 0; i < 3; i++)
                {
                    var pen = half[i] - System.Math.Abs(local[i]);
                    if (pen < least)
                    {
                        least = pen;
                        axis = i;
                    }
                }
                var sign = local[axis] >= 0 ? 1.0 : -1.0;
                depth = least + radiusA;
                normal = axes[axis] * -sign;
            }
            if (depth > bestDepth)
            {
                bestDepth = depth;
                bestNormal = normal;
                deepestPartB = pb.PartInstanceId;
            }
        }
        if (bestDepth <= 0)
            return false;
        contactNormal = bestNormal;

        var massA = a.Mass > 0 ? a.Mass : 1.0;
        var massB = b.Mass > 0 ? b.Mass : 1.0;
        var invMassSum = 1.0 / massA + 1.0 / massB;
        positionChangeA = -bestNormal * (bestDepth * (1.0 / massA) / invMassSum);
        positionChangeB = bestNormal * (bestDepth * (1.0 / massB) / invMassSum);

        var closing = Vec3.Dot(b.Velocity - a.Velocity, bestNormal);
        if (closing >= 0)
            return true;
        var impulse = -(1.0 + VesselActivationRanges.Restitution) * closing / invMassSum;
        velocityChangeA = -bestNormal * (impulse / massA);
        velocityChangeB = bestNormal * (impulse / massB);
        return true;
    }

    /// <summary>
    /// Plan 711: a rock (the convex hull <paramref name="rock"/> scaled by <paramref name="scale"/> metres about <paramref name="a"/>'s position) against vessel B's part boxes. Same contract and outputs as the
    /// sphere version (the normal runs from the rock to the box), with the hull's own faces in place of a sphere. Boxes outside the rock's bounding sphere are skipped before the hull is asked.
    /// </summary>
    public static bool TryHullAgainstBoxes(
        in PhysicsState a,
        Periapsis.Sim.SpaceObjects.RockCollider rock,
        double scale,
        in PhysicsState b,
        IReadOnlyList<PartBox> boxesB,
        out Vec3 positionChangeA,
        out Vec3 velocityChangeA,
        out Vec3 positionChangeB,
        out Vec3 velocityChangeB,
        out string? deepestPartB,
        out Vec3 contactNormal)
    {
        positionChangeA = velocityChangeA = positionChangeB = velocityChangeB = Vec3.Zero;
        deepestPartB = null;
        contactNormal = Vec3.Zero;
        var bestDepth = 0.0;
        var bestNormal = Vec3.Zero;
        foreach (var pb in boxesB)
        {
            var box = pb.Box;
            var rel = box.Centre + (b.Position - a.Position);
            var reach = box.HalfDiagonal + scale; // the hull's farthest point is at unit radius
            if (rel.SqrMagnitude >= reach * reach)
                continue;
            if (!rock.TryBox(box with { Centre = rel }, scale, out var depth, out var normal))
                continue;
            if (depth > bestDepth)
            {
                bestDepth = depth;
                bestNormal = normal;
                deepestPartB = pb.PartInstanceId;
            }
        }
        if (bestDepth <= 0)
            return false;
        contactNormal = bestNormal;

        var massA = a.Mass > 0 ? a.Mass : 1.0;
        var massB = b.Mass > 0 ? b.Mass : 1.0;
        var invMassSum = 1.0 / massA + 1.0 / massB;
        positionChangeA = -bestNormal * (bestDepth * (1.0 / massA) / invMassSum);
        positionChangeB = bestNormal * (bestDepth * (1.0 / massB) / invMassSum);

        var closing = Vec3.Dot(b.Velocity - a.Velocity, bestNormal);
        if (closing >= 0)
            return true;
        var impulse = -(1.0 + VesselActivationRanges.Restitution) * closing / invMassSum;
        velocityChangeA = -bestNormal * (impulse / massA);
        velocityChangeB = bestNormal * (impulse / massB);
        return true;
    }

    /// <summary>
    /// The deepest overlapping box pair between the two vessels, or null. The broad phase is the larger of the given
    /// radius and the boxes' own reach (centre distance plus half-diagonal), because the bounding-sphere radius is
    /// measured from part origins and does not cover a wide part.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)] // plan 2326: the pair loop of a debris press, from the first call
    public static VesselPartContact? DeepestContact(
        in PhysicsState a,
        in PhysicsState b,
        IReadOnlyList<PartBox> boxesA,
        IReadOnlyList<PartBox> boxesB,
        double radiusA,
        double radiusB,
        ISet<string>? skipA,
        ISet<string>? skipB)
    {
        var delta = b.Position - a.Position;
        if (delta.Magnitude >= System.Math.Max(radiusA, Reach(boxesA)) + System.Math.Max(radiusB, Reach(boxesB)))
            return null;

        // Plan 2326: index loops. A foreach over the IReadOnlyList boxed a new enumerator for every box of A (601 a call on a 600-part craft,
        // about 30 KiB of the 211 KiB a frame the stage-press debris search allocated); the order of the pairs, and so the result, is the same.
        VesselPartContact? best = null;
        for (var ia = 0; ia < boxesA.Count; ia++)
        {
            var pa = boxesA[ia];
            if (skipA is not null && skipA.Contains(pa.PartInstanceId))
                continue;
            var boxA = pa.Box.Translated(a.Position);
            var reachA = boxA.HalfDiagonal;
            for (var ib = 0; ib < boxesB.Count; ib++)
            {
                var pb = boxesB[ib];
                if (skipB is not null && skipB.Contains(pb.PartInstanceId))
                    continue;
                var boxB = pb.Box.Translated(b.Position);
                if ((boxB.Centre - boxA.Centre).Magnitude >= reachA + boxB.HalfDiagonal)
                    continue;
                if (!OrientedBoxCollision.TryIntersect(boxA, boxB, out var depth, out var normal))
                    continue;
                if (best is null || depth > best.Value.Depth)
                    best = new VesselPartContact(pa.PartInstanceId, pb.PartInstanceId, depth, normal);
            }
        }
        return best;
    }

    /// <summary>How far any box reaches from the centre of mass: <c>max(|centre| + half-diagonal)</c>.</summary>
    public static double Reach(IReadOnlyList<PartBox> boxes)
    {
        var reach = 0.0;
        foreach (var p in boxes)
        {
            var r = p.Box.Centre.Magnitude + p.Box.HalfDiagonal;
            if (r > reach)
                reach = r;
        }
        return reach;
    }
}

/// <summary>The deepest touching part pair of a vessel-vessel contact (plan 114); normal points from A to B.</summary>
public readonly record struct VesselPartContact(string PartA, string PartB, double Depth, Vec3 Normal);
