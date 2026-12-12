// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2305: the angular part of a link between two craft (a joint's cone and its locked axes), on hand-made bodies with known answers (no install). Each
/// test steps the bodies the way the flight does: turn each body by its spin, then solve the link once for the tick. Both ends' link axes are +X at rest.
/// </summary>
public class VesselAngularLinkTests
{
    private const double Dt = 1.0 / 30.0;

    private static AngularBody Body(double inertia, Vec3 spin, Quat? orientation = null) => new()
    {
        Orientation = orientation ?? Quat.Identity,
        AngularVelocity = spin,
        InverseInertia = inertia > 0 ? 1.0 / inertia : 0,
    };

    /// <summary>Turns a body by its world spin for one tick (a rotation about the spin's axis).</summary>
    private static void Turn(ref AngularBody body, double dt)
    {
        var speed = body.AngularVelocity.Magnitude;
        if (speed <= 0)
            return;
        body.Orientation = (Quat.FromAxisAngle(body.AngularVelocity / speed, speed * dt) * body.Orientation).Normalized;
    }

    /// <summary>The angle (rad) between the two ends' link axes, each turned by its craft: the swing the cone limits.</summary>
    private static double Swing(AngularBody a, AngularBody b)
    {
        var uA = a.Orientation.Rotate(Vec3.UnitX).Normalized;
        var uB = b.Orientation.Rotate(Vec3.UnitX).Normalized;
        return System.Math.Atan2(Vec3.Cross(uA, uB).Magnitude, Vec3.Dot(uA, uB));
    }

    /// <summary>Total angular momentum of the pair (world, kg m²/s), with each body's scalar inertia.</summary>
    private static Vec3 Momentum(AngularBody a, double inertiaA, AngularBody b, double inertiaB) =>
        a.AngularVelocity * inertiaA + b.AngularVelocity * inertiaB;

    private static VesselAngularLink Cone(double degrees) =>
        new(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, degrees * System.Math.PI / 180.0, System.Array.Empty<Vec3>());

    [Fact]
    public void A_cone_limit_holds_the_angle_between_the_two_link_axes()
    {
        // Both ends' link axes start along +X. A spins about Z at 2 rad/s, which swings its axis toward +Y: the angle between the axes grows.
        var link = Cone(30);
        var a = Body(10, new Vec3(0, 0, 2));
        var b = Body(10, Vec3.Zero);
        var worst = double.NegativeInfinity;
        var reached = 0.0;
        for (var tick = 0; tick < 200; tick++)
        {
            Turn(ref a, Dt);
            Turn(ref b, Dt);
            link.Solve(ref a, ref b, Dt);
            worst = System.Math.Max(worst, Swing(a, b) - link.ConeRadians);
            reached = System.Math.Max(reached, Swing(a, b));
        }
        // Never past the cone by more than the second-order error of one tick's turn (2 rad/s at 1/30 s is 0.067 rad a tick). The limit is one-sided: once the
        // angle has come back inside, the spin it was given carries it on inside, so the test checks the limit was reached and not passed, not where it ends.
        Assert.True(worst < 0.01, $"swing past the cone by {worst} rad");
        Assert.True(reached > link.ConeRadians - 0.02, $"the cone was never reached (largest swing {reached} rad against {link.ConeRadians})");
    }

    [Fact]
    public void A_pair_turning_together_about_the_joint_is_not_limited()
    {
        // Both craft spin the same way about Z at 2 rad/s: the angle between their axes does not change, so the cone does nothing.
        var link = Cone(10);
        var a = Body(10, new Vec3(0, 0, 2));
        var b = Body(10, new Vec3(0, 0, 2));
        var impulse = link.Solve(ref a, ref b, Dt);
        Assert.Equal(0, impulse, 12);
        Assert.Equal(2.0, a.AngularVelocity.Z, 12);
        Assert.Equal(2.0, b.AngularVelocity.Z, 12);
    }

    [Fact]
    public void A_swing_inside_the_cone_is_not_pushed()
    {
        var link = Cone(30);
        var a = Body(10, new Vec3(0, 0, 0.1)); // a slow swing, well inside 30 degrees
        var b = Body(10, Vec3.Zero);
        var impulse = link.Solve(ref a, ref b, Dt);
        Assert.Equal(0, impulse, 12);
        Assert.Equal(0.1, a.AngularVelocity.Z, 12);
    }

    [Fact]
    public void The_couple_conserves_the_pairs_angular_momentum()
    {
        var link = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, 20.0 * System.Math.PI / 180.0, new[] { Vec3.UnitY });
        const double inertiaA = 2.0;
        const double inertiaB = 5.0; // unequal, so the spins change by different amounts and only the momentum is common
        var a = Body(inertiaA, new Vec3(0.4, 0.3, 2));
        var b = Body(inertiaB, new Vec3(-0.2, 0.1, -0.5));
        var before = Momentum(a, inertiaA, b, inertiaB);
        var applied = 0.0;
        for (var tick = 0; tick < 150; tick++)
        {
            Turn(ref a, Dt);
            Turn(ref b, Dt);
            applied += link.Solve(ref a, ref b, Dt);
            var after = Momentum(a, inertiaA, b, inertiaB);
            Assert.True((after - before).Magnitude < 1e-9, $"momentum changed by {(after - before).Magnitude} at tick {tick}");
        }
        Assert.True(applied > 0, "no couple was applied, so the test measured nothing");
    }

    [Fact]
    public void A_locked_axis_holds_the_relative_orientation()
    {
        // B starts turned 0.3 rad about X (a locked axis) relative to its rest orientation, with no spin. The hold turns it back.
        var link = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity,
            new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ });
        var a = Body(10, Vec3.Zero);
        var b = Body(10, Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitX, 0.3));
        for (var tick = 0; tick < 30; tick++)
        {
            Turn(ref a, Dt);
            Turn(ref b, Dt);
            link.Solve(ref a, ref b, Dt);
        }
        var relative = (b.Orientation * a.Orientation.Conjugate).Normalized;
        var angle = 2 * System.Math.Acos(System.Math.Clamp(System.Math.Abs(relative.W), 0, 1));
        Assert.True(angle < 1e-3, $"relative orientation still {angle} rad off the rest");
    }

    [Fact]
    public void A_locked_axis_holds_the_relative_spin_about_the_axis()
    {
        var link = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, new[] { Vec3.UnitX });
        const double inertia = 4.0;
        var a = Body(inertia, new Vec3(1.5, 0, 0)); // spinning about the locked axis
        var b = Body(inertia, Vec3.Zero);
        var before = Momentum(a, inertia, b, inertia);
        link.Solve(ref a, ref b, Dt);
        Assert.True(System.Math.Abs(a.AngularVelocity.X - b.AngularVelocity.X) < 1e-9, "the relative spin about the locked axis is not zero after the tick");
        Assert.True((Momentum(a, inertia, b, inertia) - before).Magnitude < 1e-9, "the couple changed the pair's momentum");
    }

    [Fact]
    public void A_held_craft_takes_no_couple_and_the_free_one_takes_it_all()
    {
        var link = Cone(10);
        var held = Body(0, Vec3.Zero); // a craft on the ground: zero inverse inertia
        var free = Body(10, new Vec3(0, 0, 1)); // swinging its axis away from the held one's
        for (var tick = 0; tick < 60; tick++)
        {
            Turn(ref free, Dt);
            link.Solve(ref free, ref held, Dt);
        }
        Assert.Equal(0, held.AngularVelocity.Magnitude, 12);
        Assert.True(Swing(free, held) < link.ConeRadians + 0.05, "the free craft was not turned back toward the cone by the held one");
    }

    [Fact]
    public void A_link_with_no_cone_and_no_lock_turns_nothing()
    {
        var link = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, System.Array.Empty<Vec3>());
        var a = Body(10, new Vec3(0, 0, 3));
        var b = Body(10, new Vec3(0, 0, -3));
        Assert.Equal(0, link.Solve(ref a, ref b, Dt), 12);
        Assert.Equal(3.0, a.AngularVelocity.Z, 12);
        Assert.Equal(-3.0, b.AngularVelocity.Z, 12);
    }

    /// <summary>Plan 2310: the twist of the two craft's relative rotation about +X (rad), the link's direction in this fixture.</summary>
    private static double Twist(AngularBody a, AngularBody b)
    {
        var relative = (b.Orientation * a.Orientation.Conjugate).Normalized;
        var v = new Vec3(relative.X, relative.Y, relative.Z);
        var w = relative.W;
        if (w < 0)
        {
            w = -w;
            v = -v;
        }
        return 2 * System.Math.Atan2(Vec3.Dot(v, Vec3.UnitX), w);
    }

    // The twist of a craft spinning about +X (its own spin) is negative: the relative rotation b·a⁻¹ turns the other way. The tests below choose the spin
    // that drives the twist into the bound they check. The overshoot is measured before the tick's solve, so it is at most one tick's turn (2 rad/s at 1/30 s).
    private const double OneTickOfTurn = 2.0 * Dt;

    [Fact]
    public void A_twist_limit_holds_the_turn_of_the_craft_about_the_link_axis()
    {
        // A spins about the link axis at -2 rad/s, so the twist grows positive; the high bound is +0.3 rad.
        var link = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, System.Array.Empty<Vec3>(),
            -0.3, 0.3);
        var a = Body(10, new Vec3(-2, 0, 0));
        var b = Body(10, Vec3.Zero);
        var worst = double.NegativeInfinity;
        var reached = double.NegativeInfinity;
        for (var tick = 0; tick < 200; tick++)
        {
            Turn(ref a, Dt);
            Turn(ref b, Dt);
            worst = System.Math.Max(worst, Twist(a, b) - 0.3);
            reached = System.Math.Max(reached, Twist(a, b));
            link.Solve(ref a, ref b, Dt);
        }
        Assert.True(worst < OneTickOfTurn, $"twist past the high bound by {worst} rad");
        Assert.True(reached > 0.3 - 0.02, $"the high bound was never reached (largest twist {reached} rad)");
    }

    [Fact]
    public void A_twist_limit_is_two_sided()
    {
        // The other way: A spins at +2 rad/s, so the twist grows negative and the low bound (-0.3 rad) holds it.
        var link = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, System.Array.Empty<Vec3>(),
            -0.3, 0.3);
        var a = Body(10, new Vec3(2, 0, 0));
        var b = Body(10, Vec3.Zero);
        var worst = double.NegativeInfinity;
        var reached = double.NegativeInfinity;
        for (var tick = 0; tick < 200; tick++)
        {
            Turn(ref a, Dt);
            Turn(ref b, Dt);
            worst = System.Math.Max(worst, -Twist(a, b) - 0.3);
            reached = System.Math.Max(reached, -Twist(a, b));
            link.Solve(ref a, ref b, Dt);
        }
        Assert.True(worst < OneTickOfTurn, $"twist past the low bound by {worst} rad");
        Assert.True(reached > 0.3 - 0.02, $"the low bound was never reached (largest excursion {reached} rad)");
    }

    [Fact]
    public void A_locked_twist_axis_holds_the_twist_at_rest()
    {
        // A locked X axis is the twist lock: A spins about the link axis, and the relative twist stays at the rest orientation.
        var link = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, new[] { Vec3.UnitX });
        var a = Body(10, new Vec3(2, 0, 0));
        var b = Body(10, Vec3.Zero);
        var worst = 0.0;
        for (var tick = 0; tick < 60; tick++)
        {
            Turn(ref a, Dt);
            Turn(ref b, Dt);
            link.Solve(ref a, ref b, Dt);
            worst = System.Math.Max(worst, System.Math.Abs(Twist(a, b)));
        }
        // Without the lock the twist would grow by 2 rad/s over 60 ticks (4 rad): the lock keeps it to one tick's turn at most.
        Assert.True(worst < OneTickOfTurn * 2, $"locked twist drifted to {worst} rad");
    }

    [Fact]
    public void A_stiff_soft_twist_limit_holds_like_a_hard_one()
    {
        // A soft limit with a very stiff spring closes the excursion as the hard limit does: the same bound, the same worst overshoot.
        var hard = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, System.Array.Empty<Vec3>(), -0.3, 0.3);
        var soft = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, System.Array.Empty<Vec3>(), -0.3, 0.3,
            twistSpring: 1e9, twistDamping: 0);
        var hardWorst = WorstLowExcursion(hard);
        var softWorst = WorstLowExcursion(soft);
        Assert.True(System.Math.Abs(softWorst - hardWorst) < 0.01, $"stiff soft limit {softWorst} rad past, hard {hardWorst} rad");
    }

    /// <summary>Plan 2310: the largest excursion past the low bound (-0.3 rad) of a craft spinning at +2 rad/s about the link axis, over 200 ticks.</summary>
    private static double WorstLowExcursion(VesselAngularLink link)
    {
        var a = Body(10, new Vec3(2, 0, 0));
        var b = Body(10, Vec3.Zero);
        var worst = double.NegativeInfinity;
        for (var tick = 0; tick < 200; tick++)
        {
            Turn(ref a, Dt);
            Turn(ref b, Dt);
            worst = System.Math.Max(worst, -Twist(a, b) - 0.3);
            link.Solve(ref a, ref b, Dt);
        }
        return worst;
    }

    [Fact]
    public void A_soft_twist_limit_lets_the_twist_go_further_past_its_bound_than_a_hard_one()
    {
        // A soft limit with a modest spring is not a wall: the twist goes further past the bound than a hard limit lets it, because the spring only pushes back
        // in proportion to the excursion. The excursion is still bounded by the spin the spring takes away.
        var hard = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, System.Array.Empty<Vec3>(), -0.3, 0.3);
        var soft = new VesselAngularLink(Vec3.UnitX, Vec3.UnitX, Quat.Identity, Quat.Identity, double.PositiveInfinity, System.Array.Empty<Vec3>(), -0.3, 0.3,
            twistSpring: 2.0, twistDamping: 0.5);
        var hardWorst = WorstLowExcursion(hard);
        var softWorst = WorstLowExcursion(soft);
        Assert.True(hardWorst < OneTickOfTurn, $"the hard limit holds within one tick's turn: {hardWorst} rad");
        Assert.True(softWorst > hardWorst + 0.05, $"the soft limit gave {softWorst} rad past, the hard one {hardWorst} rad: not soft");
    }
}
