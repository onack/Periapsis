// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Physics;

/// <summary>Plan 1754: what a link between two bodies does. A rope pulls only when stretched past its rest length; a rigid link holds the distance both ways.</summary>
public enum TetherKind
{
    /// <summary>Slack is free: the bodies may come closer, and the link acts only when the distance would exceed its rest length.</summary>
    Rope,

    /// <summary>The distance is held at the rest length whichever way the bodies move.</summary>
    Rigid,
}

/// <summary>
/// Plan 2302: a link's spring and damper. <see cref="Stiffness"/> is the force per metre of stretch past the rest length (N/m), <see cref="Damping"/> the
/// force per metre per second of the stretch's rate (N s/m). Unity's soft joint limit has the same two numbers (the spring, the damper) and the same meaning.
/// </summary>
public readonly record struct TetherSpring(double Stiffness, double Damping);

/// <summary>
/// Plan 1754: one body the link acts on, as the solver reads and writes it. Point masses: the link acts at the body's position (its centre of mass) and
/// changes no spin [H], so a link between two craft pulls their centres together and does not turn them.
/// </summary>
public struct TetherBody
{
    /// <summary>Position, m.</summary>
    public Vec3 Position;

    /// <summary>Velocity, m/s.</summary>
    public Vec3 Velocity;

    /// <summary>The reciprocal of the mass, 1/kg. Zero holds the body in place (an anchor).</summary>
    public double InverseMass;
}

/// <summary>
/// Plan 1754: a constraint between two bodies of different vessels (a winch cable, a strut between craft). Engine-neutral (ADR-019): it names no mod.
/// <para>
/// The solve is an impulse on the relative velocity along the line plus a projection of the position error, so it is exact for one link in one call and
/// does not integrate a stiff spring (a spring would need a step far below the physics tick). Call <see cref="Solve"/> once per tick after both bodies
/// have moved; with several links on one body, call each of them once per pass and repeat the passes.
/// </para>
/// </summary>
public sealed class VesselTether
{
    /// <summary>Distances below this are treated as coincident: no direction, so no force (m).</summary>
    public const double MinimumLength = 1e-9;

    /// <summary>Creates a link of the given kind and rest length.</summary>
    public VesselTether(TetherKind kind, double restLength)
    {
        Kind = kind;
        RestLength = ClampRest(restLength);
    }

    /// <summary>Rope or rigid.</summary>
    public TetherKind Kind { get; }

    /// <summary>The length the link holds (rope: the longest distance it allows), m. A winch changes it with <see cref="Reel"/>.</summary>
    public double RestLength { get; private set; }

    /// <summary>
    /// Plan 2302: the link's spring and damper, or null for a hard link (the constraint of <see cref="Solve(ref TetherBody, ref TetherBody, double)"/> with no
    /// <c>deltaTime</c>). A soft link acts as a spring of <see cref="TetherSpring.Stiffness"/> with a damper of <see cref="TetherSpring.Damping"/> on the stretch.
    /// </summary>
    public TetherSpring? Spring { get; private set; }

    /// <summary>Sets the rest length, m (never below zero).</summary>
    public void SetRestLength(double metres) => RestLength = ClampRest(metres);

    /// <summary>
    /// Plan 2302: makes the link soft (a spring and damper, as a mod's joint limit with a spring), or hard again with null. A spring of zero stiffness is
    /// hard, as Unity's soft joint limit is: a limit with no spring holds.
    /// </summary>
    public void SetSpring(TetherSpring? spring) => Spring = spring is { Stiffness: > 0 and < double.PositiveInfinity } s
        ? new TetherSpring(s.Stiffness, double.IsFinite(s.Damping) && s.Damping > 0 ? s.Damping : 0)
        : null;

    /// <summary>A winch: shortens (positive rate) or pays out (negative rate) the link over <paramref name="seconds"/>, m/s.</summary>
    public void Reel(double metresPerSecond, double seconds) => RestLength = ClampRest(RestLength - metresPerSecond * seconds);

    /// <summary>
    /// Applies the link to a pair of bodies. Returns the magnitude of the impulse applied along the line (N s, per tick); the tension is that divided by
    /// the tick length. Zero when a rope is slack or the bodies are coincident.
    /// </summary>
    public double Solve(ref TetherBody a, ref TetherBody b) => Solve(ref a, ref b, 0);

    /// <summary>
    /// Plan 2302: the same link for a tick of <paramref name="deltaTime"/> seconds. A hard link (no spring, or <paramref name="deltaTime"/> zero) is the
    /// constraint of <see cref="Solve(ref TetherBody, ref TetherBody)"/>. A soft link (<see cref="Spring"/> set) is a spring and damper on the stretch: its
    /// impulse is solved implicitly in the tick (the new relative speed, not the old one), so a stiff spring stays stable at the physics tick, and it changes
    /// the velocities only (the bodies are not projected back: the spring's force is what moves them over the next ticks). A rope with a spring is slack
    /// (no force) while it is not stretched, as a hard rope is.
    /// </summary>
    public double Solve(ref TetherBody a, ref TetherBody b, double deltaTime)
    {
        var w = a.InverseMass + b.InverseMass;
        if (w <= 0)
            return 0;
        var offset = b.Position - a.Position;
        var length = offset.Magnitude;
        if (length < MinimumLength)
            return 0;
        var n = offset / length;
        var stretch = length - RestLength;
        if (Kind == TetherKind.Rope && stretch <= 0)
            return 0;

        if (Spring is { } spring && deltaTime > 0)
            return SolveSoft(ref a, ref b, n, w, stretch, spring, deltaTime);

        // Velocity: the relative speed along the line must not grow the distance (rope, stretched) or change it at all (rigid).
        var closing = Vec3.Dot(b.Velocity - a.Velocity, n);
        double impulse = 0;
        if (Kind == TetherKind.Rigid || closing > 0)
        {
            impulse = -closing / w;
            b.Velocity += n * (impulse * b.InverseMass);
            a.Velocity -= n * (impulse * a.InverseMass);
        }

        // Position: project the distance back onto the rest length, split by the inverse masses (all of it to the one free body when the other is an anchor).
        var correction = stretch;
        a.Position += n * (correction * a.InverseMass / w);
        b.Position -= n * (correction * b.InverseMass / w);
        return System.Math.Abs(impulse);
    }

    /// <summary>
    /// Plan 2302: the soft solve. With the stretch <c>x</c>, the rate of stretch <c>v</c> (the relative speed along the line), the sum of the inverse masses
    /// <c>w</c>, stiffness <c>k</c> and damping <c>c</c>, the implicit spring-damper gives the new rate <c>v' = (v - w·dt·k·x) / (1 + w·dt·(c + dt·k))</c>, and
    /// the impulse is <c>(v' - v) / w</c> (the same convention as the hard solve: the relative speed changes by the impulse times <c>w</c>).
    /// </summary>
    private static double SolveSoft(ref TetherBody a, ref TetherBody b, Vec3 n, double w, double stretch, TetherSpring spring, double dt)
    {
        var rate = Vec3.Dot(b.Velocity - a.Velocity, n);
        var k = spring.Stiffness;
        var c = spring.Damping;
        var next = (rate - w * dt * k * stretch) / (1 + w * dt * (c + dt * k));
        var impulse = (next - rate) / w;
        b.Velocity += n * (impulse * b.InverseMass);
        a.Velocity -= n * (impulse * a.InverseMass);
        return System.Math.Abs(impulse);
    }

    private static double ClampRest(double metres) => double.IsNaN(metres) || metres < 0 ? 0 : metres;
}
