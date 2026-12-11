// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2304: on the ground the person's walk keys are relative to the camera. W walks away from the camera, S toward it, A and D walk left and right on the screen, and
/// the person turns to face the walk (diagonals combine). The walk is checked in the body-fixed frame, where north is the pole's direction, east is north x up (the camera's right).
/// </summary>
public class EvaCameraWalkTests
{
    private const double Eps = 1e-9;
    private const double Dt = 0.02;

    // Body-fixed directions at the person's place on the equator: north is the spin axis, east is north x up.
    private static readonly Vec3 North = new(0, 0, 1);

    private static Vec3 Up(Vec3 position) => position.Normalized;

    private static Vec3 East(Vec3 position) => Vec3.Cross(North, Up(position)).Normalized;

    /// <summary>Steps the session with the given keys and a camera looking along <paramref name="cameraForwardBf"/> (body-fixed).</summary>
    private static void Walk(DemoFreePlaySession session, double seconds, EvaInput keys, Vec3 cameraForwardBf)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / Dt); i++)
        {
            session.TryPrimaryPhys(out var phys, out var body);
            var theta = body.RotationAngleAt(phys.UniversalTime);
            session.EvaCameraForward = BodyFixedFrame.ToInertial(cameraForwardBf, theta);
            session.SetEvaInputOverride(keys, 1);
            session.Step(Dt);
        }
    }

    private static Vec3 PositionBf(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out var body);
        return BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
    }

    private static Vec3 FacingBf(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out var body);
        var theta = body.RotationAngleAt(phys.UniversalTime);
        var facing = BodyFixedFrame.FromInertial(session.EffectiveAttitude.Rotate(Vec3.UnitZ), theta);
        var up = Up(BodyFixedFrame.FromInertial(phys.Position, theta));
        return (facing - up * Vec3.Dot(facing, up)).Normalized;
    }

    /// <summary>
    /// The person outside, standing clear of the pod: the fixture's person comes out facing the pod, which is due north of them, so they are carried a fifth of a radian
    /// round the pole (about 120 km) first. The pod is held where it stood.
    /// </summary>
    private static DemoFreePlaySession Standing()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        Walk(session, 1.0, EvaInput.None, North);
        Assert.True(session.EvaOnGround);
        session.TryPrimaryPhys(out var phys, out var body);
        var position = Quat.FromAxisAngle(Vec3.UnitZ, 0.2).Rotate(phys.Position);
        session.SetPrimaryPhysics(phys with { Position = position, Velocity = BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod) });
        Walk(session, 1.0, EvaInput.None, North);
        Assert.True(session.EvaOnGround);
        return session;
    }

    [Fact]
    public void W_with_the_camera_facing_north_walks_north()
    {
        var session = Standing();
        var start = PositionBf(session);
        var up = Up(start);
        Walk(session, 6.0, new EvaInput(Forward: 1, AlongCamera: true), North);

        var moved = PositionBf(session) - start;
        var ground = moved - up * Vec3.Dot(moved, up);
        Assert.True(ground.Magnitude > 4.0, $"walked {ground.Magnitude:F2} m");
        Assert.True(Vec3.Dot(ground.Normalized, North) > 0.99, "walked off north");
        Assert.True(Vec3.Dot(FacingBf(session), North) > 0.99, "the person faces the walk");
    }

    [Fact]
    public void D_with_the_camera_facing_north_walks_east_the_screen_right()
    {
        var session = Standing();
        var start = PositionBf(session);
        var up = Up(start);
        var east = East(start);
        Walk(session, 6.0, new EvaInput(Across: 1, AlongCamera: true), North);

        var moved = PositionBf(session) - start;
        var ground = moved - up * Vec3.Dot(moved, up);
        Assert.True(ground.Magnitude > 4.0, $"walked {ground.Magnitude:F2} m");
        Assert.True(Vec3.Dot(ground.Normalized, east) > 0.99, "walked off east");
        Assert.True(Vec3.Dot(FacingBf(session), east) > 0.99, "the person faces the walk");
    }

    [Fact]
    public void S_with_the_camera_facing_north_walks_south_toward_the_camera_and_turns_round()
    {
        var session = Standing();
        var start = PositionBf(session);
        var up = Up(start);
        Walk(session, 6.0, new EvaInput(Forward: -1, AlongCamera: true), North);

        var moved = PositionBf(session) - start;
        var ground = moved - up * Vec3.Dot(moved, up);
        Assert.True(ground.Magnitude > 4.0, $"walked {ground.Magnitude:F2} m");
        Assert.True(Vec3.Dot(ground.Normalized, -North) > 0.99, "walked off south");
        Assert.True(Vec3.Dot(FacingBf(session), -North) > 0.99, "the person faces the walk");
    }

    [Fact]
    public void A_and_W_together_walk_north_east_at_the_walking_speed()
    {
        var session = Standing();
        var start = PositionBf(session);
        var up = Up(start);
        // Across -1 is left on the screen: with the camera facing north that is west, so W with A walks north-west.
        var diagonal = (North - East(start)).Normalized;
        Walk(session, 6.0, new EvaInput(Forward: 1, Across: -1, AlongCamera: true), North);

        // The first part is the turn; after it the person walks the diagonal at the walk speed, so the last stretch is the test.
        var before = PositionBf(session);
        Walk(session, 2.0, new EvaInput(Forward: 1, Across: -1, AlongCamera: true), North);
        var moved = PositionBf(session) - before;
        var ground = moved - up * Vec3.Dot(moved, up);
        Assert.True(Vec3.Dot(ground.Normalized, diagonal) > 0.99, "walked off the north-west diagonal");
        Assert.InRange(ground.Magnitude, EvaMotion.WalkSpeedMetresPerSecond * 2.0 * 0.95, EvaMotion.WalkSpeedMetresPerSecond * 2.0 * 1.05);
        Assert.True(Vec3.Dot(FacingBf(session), diagonal) > 0.99, "the person faces the diagonal");
    }

    [Fact]
    public void The_turn_to_the_walk_is_read_by_the_animation_while_the_person_turns_in_place()
    {
        var session = Standing();
        var start = PositionBf(session);
        // Face north first, then turn the camera to the east and walk: a quarter turn to the right comes first, with no walking while it is made.
        Walk(session, 4.0, new EvaInput(Forward: 1, AlongCamera: true), North);
        Assert.True(Vec3.Dot(FacingBf(session), North) > 0.99);
        Walk(session, 0.1, new EvaInput(Forward: 1, AlongCamera: true), East(start));
        var turning = session.CrewMotionOf(0);
        Assert.True(turning.TurnInput > 0.3, $"turn input {turning.TurnInput}");
        Assert.True(System.Math.Abs(turning.ForwardSpeed) < 0.5, $"forward speed {turning.ForwardSpeed}");
    }

    [Fact]
    public void Walk_pure_turns_toward_the_camera_relative_direction_without_walking_back()
    {
        // Ground normal +X; the person faces +Z along the ground.
        var facing = Quat.FromAxisAngle(Vec3.UnitZ, 0);
        var n = new Vec3(1, 0, 0);
        // The camera looks along +Y, so W walks along +Y: a quarter turn from the facing, with no walk while it is made, and the turn is at full rate.
        var quarter = EvaMotion.WalkAlongCamera(new EvaInput(Forward: 1, AlongCamera: true), facing, n, new Vec3(0, 1, 0));
        Assert.False(quarter.AlongCamera);
        Assert.Equal(0.0, quarter.Forward, 1e-9);
        Assert.Equal(1.0, quarter.Turn, 1e-9);

        // The camera looks along the facing: W walks at full speed, no turn.
        var aligned = EvaMotion.WalkAlongCamera(new EvaInput(Forward: 1, AlongCamera: true), facing, n, new Vec3(0, 0, 1));
        Assert.Equal(1.0, aligned.Forward, 1e-9);
        Assert.Equal(0.0, aligned.Turn, 1e-9);

        // Plan 2304: 45 degrees off the walk line is still a turn in place (no walk), and a few hundredths of a radian off walks at full speed.
        var mid = EvaMotion.WalkAlongCamera(new EvaInput(Forward: 1, AlongCamera: true), facing, n, new Vec3(0, 1, 1));
        Assert.Equal(0.0, mid.Forward, 1e-9);
        Assert.True(System.Math.Abs(mid.Turn) > 0.0);
        var near = EvaMotion.WalkAlongCamera(new EvaInput(Forward: 1, AlongCamera: true), facing, n, new Vec3(0, System.Math.Sin(0.02), System.Math.Cos(0.02)));
        Assert.True(near.Forward > 0.9);

        // S with the camera looking along the facing: the walk is back toward the camera, a half turn: no walk until it is, the turn is at full rate.
        var back = EvaMotion.WalkAlongCamera(new EvaInput(Forward: -1, AlongCamera: true), facing, n, new Vec3(0, 0, 1));
        Assert.Equal(0.0, back.Forward, 1e-9);
        Assert.Equal(1.0, System.Math.Abs(back.Turn), 1e-9);

        // Strafe, run and jump are kept; an input without the camera flag is returned as it was.
        var kept = EvaMotion.WalkAlongCamera(new EvaInput(Forward: 1, Right: 0.5, Run: 2.0, Jump: 1, AlongCamera: true), facing, n, new Vec3(0, 0, 1));
        Assert.Equal(0.5, kept.Right, 1e-9);
        Assert.Equal(2.0, kept.Run, 1e-9);
        Assert.Equal(1.0, kept.Jump, 1e-9);
        var facingWalk = new EvaInput(Forward: 1, Turn: 0.4);
        Assert.Equal(facingWalk, EvaMotion.WalkAlongCamera(facingWalk, facing, n, new Vec3(0, 1, 0)));
    }
}
