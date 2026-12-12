// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Physics;

/// <summary>
/// Plan 2305: one body an angular link acts on, as the solver reads and writes it. The orientation is the body's (body frame to world), the angular
/// velocity is in the world frame (rad/s), and the inverse inertia is the reciprocal of the body's scalar moment of inertia (1/(kg m²)). Zero holds the body
/// still (a held craft on the ground, an anchor): the angular impulse then acts on the other body only.
/// </summary>
public struct AngularBody
{
    /// <summary>Body frame to world.</summary>
    public Quat Orientation;

    /// <summary>Angular velocity, world frame, rad/s.</summary>
    public Vec3 AngularVelocity;

    /// <summary>The reciprocal of the scalar moment of inertia, 1/(kg m²). Zero: the body takes no angular impulse.</summary>
    public double InverseInertia;
}

/// <summary>
/// Plan 2305: the angular part of a link between two craft (a joint's cone limit and its locked axes). The linear part is <see cref="VesselTether"/>; this one
/// turns the two craft. Each limit acts as a couple: an angular impulse of equal size and opposite sign on the two bodies, so the total angular momentum of
/// the pair is unchanged by it (the link exchanges spin between the craft and pushes no net torque on the pair).
/// <para>
/// <b>Cone.</b> Each end has a link axis fixed in its own body: the direction of the link when it was made, seen from that craft. The cone limits the angle
/// between the two link axes (the two ends' axes, each turned by its craft's orientation): Unity's swing limit of a joint is the same relative angle between
/// the two frames. A pair turning together about the joint point leaves the angle as it is, so it is not limited. Past <see cref="ConeRadians"/>, a couple
/// turns the two ends back together, enough to close the angle within the tick (the impulse solves the rate of the angle, not a stiff spring).
/// </para>
/// <para>
/// <b>Locked axes.</b> For a locked axis of the joint, the craft keep the relative orientation they had when the link was made: the relative rotation's
/// error (a rotation vector in the world) projected on the axis is driven to zero, and the relative spin about the axis is driven to zero too.
/// </para>
/// <para>
/// The bodies are treated as having a scalar inertia (the flight's own dynamics use the same scalar, <c>MomentOfInertia.Compute</c>); a body with zero inverse
/// inertia is held. The cost is a fixed number of operations per call: O(links) per tick.
/// </para>
/// </summary>
public sealed class VesselAngularLink
{
    /// <summary>Below this sine (or rotation) there is no direction to turn in, so no couple (rad).</summary>
    private const double MinimumSine = 1e-9;

    /// <summary>
    /// Creates a link: each end's body-frame link axis and orientation when the link was made, the cone's half-angle (rad, infinity: none) and the locked axes.
    /// Plan 2310: the twist limit (rad, the relative turn of the two craft about the link axis, from the orientation when the link was made; infinity: none on
    /// that side) with its soft spring (N m/rad) and damper (N m s/rad); zero spring is a hard limit.
    /// </summary>
    public VesselAngularLink(Vec3 axisA, Vec3 axisB, Quat restA, Quat restB, double coneRadians, Vec3[] lockedAxesInA,
        double twistLowRadians = double.NegativeInfinity, double twistHighRadians = double.PositiveInfinity, double twistSpring = 0, double twistDamping = 0)
    {
        AxisA = axisA.Normalized;
        AxisB = axisB.Normalized;
        RestA = restA;
        RestB = restB;
        ConeRadians = coneRadians is > 0 ? coneRadians : double.PositiveInfinity;
        LockedAxesInA = lockedAxesInA ?? System.Array.Empty<Vec3>();
        RestRelative = (restB * restA.Conjugate).Normalized;
        TwistLowRadians = twistLowRadians;
        TwistHighRadians = twistHighRadians;
        TwistSpring = twistSpring > 0 && double.IsFinite(twistSpring) ? twistSpring : 0;
        TwistDamping = twistDamping > 0 && double.IsFinite(twistDamping) ? twistDamping : 0;
    }

    /// <summary>Plan 2310: the twist limit's low bound (rad, negative; negative infinity: none).</summary>
    public double TwistLowRadians { get; }

    /// <summary>Plan 2310: the twist limit's high bound (rad, positive; positive infinity: none).</summary>
    public double TwistHighRadians { get; }

    /// <summary>Plan 2310: the twist limit's spring (N m/rad); zero: a hard limit.</summary>
    public double TwistSpring { get; }

    /// <summary>Plan 2310: the twist limit's damper (N m s/rad).</summary>
    public double TwistDamping { get; }

    /// <summary>Plan 2310: whether the link limits the twist at all.</summary>
    public bool HasTwistLimit => !double.IsNegativeInfinity(TwistLowRadians) || !double.IsPositiveInfinity(TwistHighRadians);

    /// <summary>End A's link axis, in its body frame (unit).</summary>
    public Vec3 AxisA { get; }

    /// <summary>End B's link axis, in its body frame (unit).</summary>
    public Vec3 AxisB { get; }

    /// <summary>End A's orientation when the link was made.</summary>
    public Quat RestA { get; }

    /// <summary>End B's orientation when the link was made.</summary>
    public Quat RestB { get; }

    /// <summary>The relative orientation (B against A) when the link was made, the reference the locked axes hold.</summary>
    public Quat RestRelative { get; }

    /// <summary>The cone's half-angle, rad. Infinity: no cone.</summary>
    public double ConeRadians { get; }

    /// <summary>The locked axes, unit vectors in end A's body frame. Empty: none locked.</summary>
    public System.Collections.Generic.IReadOnlyList<Vec3> LockedAxesInA { get; }

    /// <summary>
    /// Applies the angular limits for one tick of <paramref name="deltaTime"/> seconds, after the bodies have turned for it. Returns the magnitude of the
    /// largest angular impulse applied to a body (N m s); zero when nothing is past its limit.
    /// </summary>
    public double Solve(ref AngularBody a, ref AngularBody b, double deltaTime)
    {
        if (deltaTime <= 0)
            return 0;
        var largest = 0.0;
        if (double.IsFinite(ConeRadians))
            largest = System.Math.Max(largest, Cone(ref a, ref b, deltaTime));
        if (HasTwistLimit)
            largest = System.Math.Max(largest, Twist(ref a, ref b, deltaTime));
        foreach (var axis in LockedAxesInA)
            largest = System.Math.Max(largest, Hold(ref a, ref b, a.Orientation.Rotate(axis), deltaTime));
        return largest;
    }

    /// <summary>
    /// The angle between the two link axes (each turned by its craft), and the couple that closes it when it is past the cone. The swing's rate is
    /// <c>-(wA - wB)·w</c> with <c>w</c> the unit vector of the two axes' cross product, so the couple is the relative spin that brings the angle to the cone
    /// in one tick. It only pushes: an angle inside the cone is not touched.
    /// </summary>
    private double Cone(ref AngularBody a, ref AngularBody b, double dt)
    {
        var uA = a.Orientation.Rotate(AxisA).Normalized;
        var uB = b.Orientation.Rotate(AxisB).Normalized;
        var cross = Vec3.Cross(uA, uB);
        var sine = cross.Magnitude;
        if (sine < MinimumSine)
            return 0; // the axes are along one line: no plane to turn them in (a swing of pi is not reached by a tick)
        var angle = System.Math.Atan2(sine, Vec3.Dot(uA, uB));
        var error = angle - ConeRadians;
        if (error <= 0)
            return 0;
        return Couple(ref a, ref b, cross / sine, error / dt, oneSided: true);
    }

    /// <summary>
    /// Plan 2310: the twist limit. The relative rotation of the two craft since the link was made is split (swing and twist) about the link's direction, the
    /// bisector of the two ends' link axes (the joint's X axis, which the link is along). Its twist angle past <see cref="TwistLowRadians"/> or
    /// <see cref="TwistHighRadians"/> is held by a one-sided couple about that direction, the same couple a cone uses. A soft limit (a spring) acts only past
    /// the bound, with Unity's soft limit's spring and damper: the implicit solve <c>v' = (v - w·dt·k·x) / (1 + w·dt·(c + dt·k))</c> of the outward rate,
    /// where <c>w</c> is the sum of the inverse inertias, <c>x</c> the excursion past the bound and <c>k</c>, <c>c</c> the spring and damper.
    /// </summary>
    private double Twist(ref AngularBody a, ref AngularBody b, double dt)
    {
        var axisSum = a.Orientation.Rotate(AxisA) + b.Orientation.Rotate(AxisB);
        if (axisSum.Magnitude < MinimumSine)
            return 0; // the two ends' axes are opposite: no direction to measure a twist along
        var direction = axisSum.Normalized;
        var relative = (b.Orientation * a.Orientation.Conjugate) * RestRelative.Conjugate;
        relative = relative.Normalized;
        var w = relative.W;
        var v = new Vec3(relative.X, relative.Y, relative.Z);
        if (w < 0)
        {
            w = -w;
            v = -v;
        }
        var twist = 2 * System.Math.Atan2(Vec3.Dot(v, direction), w); // the signed angle about the direction, in (-pi, pi]
        if (twist > TwistHighRadians)
            return LimitTwist(ref a, ref b, direction, twist - TwistHighRadians, dt);
        if (twist < TwistLowRadians)
            return LimitTwist(ref a, ref b, -direction, TwistLowRadians - twist, dt);
        return 0;
    }

    /// <summary>
    /// Plan 2310: holds a twist that is <paramref name="beyond"/> (rad, positive) past its bound, measured along <paramref name="along"/> (the direction the
    /// angle grows in past that bound). A hard limit closes the excursion within the tick; a soft one (a spring) solves its outward rate implicitly.
    /// </summary>
    private double LimitTwist(ref AngularBody a, ref AngularBody b, Vec3 along, double beyond, double dt)
    {
        if (TwistSpring <= 0)
            return Couple(ref a, ref b, along, beyond / dt, oneSided: true);
        var inverseSum = a.InverseInertia + b.InverseInertia;
        if (inverseSum <= 0)
            return 0;
        // The angle's rate along the direction is minus the relative spin along it (the convention of Cone and Hold).
        var outward = -Vec3.Dot(a.AngularVelocity - b.AngularVelocity, along);
        var k = TwistSpring;
        var c = TwistDamping;
        var afterTick = (outward - inverseSum * dt * k * beyond) / (1 + inverseSum * dt * (c + dt * k));
        return Couple(ref a, ref b, along, -afterTick, oneSided: true);
    }

    /// <summary>
    /// A locked axis: the relative rotation's error about <paramref name="axis"/> (world) is driven to zero, and the relative spin about it too. The error's
    /// rate is <c>-(wA - wB)</c>, so the relative spin that brings the error to zero in one tick is the error over the tick.
    /// </summary>
    private double Hold(ref AngularBody a, ref AngularBody b, Vec3 axis, double dt)
    {
        var now = (b.Orientation * a.Orientation.Conjugate).Normalized;
        var error = RotationVectorOf((now * RestRelative.Conjugate).Normalized);
        return Couple(ref a, ref b, axis, Vec3.Dot(error, axis) / dt, oneSided: false);
    }

    /// <summary>
    /// Rotation vector (world, rad) of a unit quaternion, the shorter way round: the axis times the angle.
    /// </summary>
    private static Vec3 RotationVectorOf(Quat q)
    {
        var w = q.W;
        var v = new Vec3(q.X, q.Y, q.Z);
        if (w < 0)
        {
            w = -w;
            v = -v;
        }
        var s = v.Magnitude;
        if (s < MinimumSine)
            return Vec3.Zero;
        return v / s * (2 * System.Math.Atan2(s, w));
    }

    /// <summary>
    /// The couple along <paramref name="axis"/> (unit, world) that brings the relative spin's component on the axis to <paramref name="wantedRelativeSpin"/>: a
    /// spin of +λ on <paramref name="i"/> and -λ on <paramref name="j"/> (equal and opposite, so the pair's angular momentum is unchanged). A one-sided couple
    /// (a cone's limit) only pushes. Returns the couple's magnitude (N m s), zero when nothing is applied.
    /// </summary>
    private static double Couple(ref AngularBody i, ref AngularBody j, Vec3 axis, double wantedRelativeSpin, bool oneSided)
    {
        var inverseSum = i.InverseInertia + j.InverseInertia;
        if (inverseSum <= 0)
            return 0;
        var relative = Vec3.Dot(i.AngularVelocity - j.AngularVelocity, axis);
        var lambda = (wantedRelativeSpin - relative) / inverseSum;
        if (!double.IsFinite(lambda) || lambda == 0 || (oneSided && lambda < 0))
            return 0;
        i.AngularVelocity += axis * (lambda * i.InverseInertia);
        j.AngularVelocity -= axis * (lambda * j.InverseInertia);
        return System.Math.Abs(lambda);
    }
}
