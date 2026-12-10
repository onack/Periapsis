// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Correctness of <see cref="NavReference.HeadingPitchRoll"/> against a known frame.
/// <para>
/// These exist because the first implementation of this math (inline in
/// <c>DemoFreePlaySession.BuildFlightHudSnapshot</c>) returned a roll of ±90° for every possible
/// attitude — it projected the zero-roll reference into the very plane it then measured against, so
/// the cosine term was identically zero. The snapshot tests of the day asserted only that roll was
/// not NaN and not infinite, which that bug satisfies perfectly. Assert the angles, not just their
/// finiteness.
/// </para>
/// </summary>
public class NavAttitudeAnglesTests
{
    private const double Tol = 1e-6;

    // A canonical right-handed navball frame: forward = +Z (north-ish), up = +Y, right = +X.
    private static readonly Vec3 FrameForward = Vec3.UnitZ;
    private static readonly Vec3 FrameUp = Vec3.UnitY;
    private static readonly Vec3 FrameRight = Vec3.UnitX;

    private static NavAttitudeAngles Angles(Vec3 fwd, Vec3 right, Vec3 up) =>
        NavReference.HeadingPitchRoll(fwd, right, up, FrameForward, FrameRight, FrameUp);

    [Fact]
    public void LevelAndAlignedWithFrameForwardIsAllZero()
    {
        var a = Angles(fwd: Vec3.UnitZ, right: Vec3.UnitX, up: Vec3.UnitY);

        Assert.Equal(0.0, a.HeadingDegrees, 6);
        Assert.Equal(0.0, a.PitchDegrees, 6);
        Assert.Equal(0.0, a.RollDegrees, 6);
    }

    [Fact]
    public void NoseTowardFrameRightIsHeadingNinety()
    {
        // Yaw 90° right: nose on +X, right wing swings to -Z, up unchanged.
        var a = Angles(fwd: Vec3.UnitX, right: -Vec3.UnitZ, up: Vec3.UnitY);

        Assert.Equal(90.0, a.HeadingDegrees, 6);
        Assert.Equal(0.0, a.PitchDegrees, 6);
        Assert.Equal(0.0, a.RollDegrees, 6);

        // Yaw 90° left: nose on -X. Measured off frame-forward this is -90°, reported as 270°, never negative.
        var left = Angles(fwd: -Vec3.UnitX, right: Vec3.UnitZ, up: Vec3.UnitY);
        Assert.Equal(270.0, left.HeadingDegrees, 6);
        Assert.True(left.HeadingDegrees >= 0.0 && left.HeadingDegrees < 360.0);
    }

    [Fact]
    public void NoseUpIsPositivePitchAndNoseDownIsNegativePitch()
    {
        // Pitch +90°: nose on frame-up. Heading and roll are both degenerate here.
        var up = Angles(fwd: Vec3.UnitY, right: Vec3.UnitX, up: -Vec3.UnitZ);
        Assert.Equal(90.0, up.PitchDegrees, 6);

        var down = Angles(fwd: -Vec3.UnitY, right: Vec3.UnitX, up: Vec3.UnitZ);
        Assert.Equal(-90.0, down.PitchDegrees, 6);
    }

    [Fact]
    public void FortyFiveDegreeClimbIsFortyFivePitch()
    {
        var s = System.Math.Sqrt(0.5);
        // Nose halfway between frame-forward and frame-up; up tilts back by the same amount.
        var a = Angles(
            fwd: new Vec3(0, s, s),
            right: Vec3.UnitX,
            up: new Vec3(0, s, -s));

        Assert.Equal(45.0, a.PitchDegrees, 6);
        Assert.Equal(0.0, a.HeadingDegrees, 6);
        Assert.Equal(0.0, a.RollDegrees, 6);
    }

    // The regression the inline implementation could not express: roll must actually vary.
    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(-90.0)]
    [InlineData(180.0)]
    public void RollTracksRotationAboutTheNose(double rollDegrees)
    {
        // Roll about the nose (+Z) by phi: up and right rotate together, nose fixed.
        // +phi is "right wing down", i.e. right rotates toward -frameUp.
        var phi = rollDegrees * System.Math.PI / 180.0;
        var cos = System.Math.Cos(phi);
        var sin = System.Math.Sin(phi);

        var up = new Vec3(-sin, cos, 0);
        var right = new Vec3(cos, sin, 0);

        var a = Angles(fwd: Vec3.UnitZ, right: right, up: up);

        // 180 and -180 are the same attitude; compare on the wrapped circle.
        var delta = System.Math.Abs(a.RollDegrees - rollDegrees) % 360.0;
        if (delta > 180.0) delta = 360.0 - delta;
        Assert.True(delta < 1e-6, $"expected roll {rollDegrees}, got {a.RollDegrees}");

        Assert.Equal(0.0, a.PitchDegrees, 6);
        Assert.Equal(0.0, a.HeadingDegrees, 6);
    }

    [Fact]
    public void NoseParallelToFrameUpEmitsTheHeadingOfThePilotsRightAndZeroRoll()
    {
        // The zero-roll reference vanishes on this alignment. Plan 330: so does the nose's heading projection, and the heading is then the compass heading
        // of the pilot's right (nose x up = Y x -Z = -X here, the frame's left: 270), where a yaw-right command tips the nose; it was 0.
        var a = Angles(fwd: Vec3.UnitY, right: Vec3.UnitX, up: -Vec3.UnitZ);

        Assert.Equal(270.0, a.HeadingDegrees, 6);
        Assert.Equal(0.0, a.RollDegrees, 6);
        Assert.False(double.IsNaN(a.HeadingDegrees));
        Assert.False(double.IsNaN(a.RollDegrees));
    }

    [Fact]
    public void ZeroVectorsDoNotProduceNaN()
    {
        var a = Angles(fwd: Vec3.Zero, right: Vec3.Zero, up: Vec3.Zero);

        Assert.False(double.IsNaN(a.HeadingDegrees));
        Assert.False(double.IsNaN(a.PitchDegrees));
        Assert.False(double.IsNaN(a.RollDegrees));
        Assert.False(double.IsInfinity(a.HeadingDegrees));
        Assert.False(double.IsInfinity(a.PitchDegrees));
        Assert.False(double.IsInfinity(a.RollDegrees));
    }
}
