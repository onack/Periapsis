// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 279: where the cameras start and what a drag does, with hand-worked values.</summary>
public sealed class CameraFramingRulesTests
{
    // Plan 830: the orbit camera's frame turns with the ground. The body spins about the pole axis under the inertial scene; the vertical at a fixed place goes round with it,
    // and the frame (north back, west right) must go round by the same angle, so the view relative to the surface never changes (it rotated on the pad before).
    [Theory]
    [InlineData(28.5, 0.0)]
    [InlineData(-60.0, 3.1)]
    [InlineData(5.0, 6.0)]
    public void SurfaceFrame_TurnsWithTheGroundAsTheBodySpins(double latitudeDegrees, double spinRadians)
    {
        static Periapsis.Sim.Math.Vec3 Up(double latDeg, double lon)
        {
            var lat = latDeg * System.Math.PI / 180.0;
            return new Periapsis.Sim.Math.Vec3(System.Math.Cos(lat) * System.Math.Cos(lon), System.Math.Sin(lat), System.Math.Cos(lat) * System.Math.Sin(lon));
        }
        var pole = new Periapsis.Sim.Math.Vec3(0, 1, 0);
        var (right0, back0) = CameraFramingRules.SurfaceFrame(Up(latitudeDegrees, 0.0), pole);
        var (right1, back1) = CameraFramingRules.SurfaceFrame(Up(latitudeDegrees, spinRadians), pole);

        // Back is north: the angle between it and the pole axis is the colatitude of the place, whatever the spin.
        Assert.Equal(System.Math.Cos(latitudeDegrees * System.Math.PI / 180.0), Periapsis.Sim.Math.Vec3.Dot(back1, pole), 9);
        Assert.True(Periapsis.Sim.Math.Vec3.Dot(back1, pole) > 0.0, "back points north");

        // Both frames are the same frame seen after turning about the pole: components against the turned axes agree.
        double c = System.Math.Cos(spinRadians), s = System.Math.Sin(spinRadians);
        static Periapsis.Sim.Math.Vec3 Spin(Periapsis.Sim.Math.Vec3 v, double c, double s) => new(c * v.X - s * v.Z, v.Y, s * v.X + c * v.Z);
        Assert.True((Spin(back0, c, s) - back1).Magnitude < 1e-9);
        Assert.True((Spin(right0, c, s) - right1).Magnitude < 1e-9);
        Assert.True(System.Math.Abs(Periapsis.Sim.Math.Vec3.Dot(right1, back1)) < 1e-9);
    }

    [Fact]
    public void SurfaceFrame_AtThePoleStillGivesAnOrthonormalFrame()
    {
        var up = new Periapsis.Sim.Math.Vec3(0, 1, 0);
        var (right, back) = CameraFramingRules.SurfaceFrame(up, up);
        Assert.Equal(1.0, right.Magnitude, 9);
        Assert.Equal(1.0, back.Magnitude, 9);
        Assert.True(System.Math.Abs(Periapsis.Sim.Math.Vec3.Dot(right, back)) < 1e-9);
        Assert.True(System.Math.Abs(Periapsis.Sim.Math.Vec3.Dot(back, up)) < 1e-9);
    }

    [Theory]
    [InlineData(90.0, 0.0, 270.0)]   // runway nose east: the camera sits west of the craft
    [InlineData(270.0, 2.0, 90.0)]   // nose west: camera east
    [InlineData(0.0, 0.0, 180.0)]
    public void FlightCamera_StartsBehindTheNose(double heading, double pitch, double expected) =>
        Assert.True(CameraFramingRules.BearingDifferenceDegrees(CameraFramingRules.InitialFlightBearingDegrees(heading, pitch), expected) < 1e-9);

    [Theory]
    [InlineData(90.0, 90.0)]
    [InlineData(double.NaN, 0.0)]
    public void FlightCamera_OnATailStandingCraft_TakesThePadBearing(double heading, double pitch) =>
        Assert.Equal(CameraFramingRules.PadBearingDegrees, CameraFramingRules.InitialFlightBearingDegrees(heading, pitch), 9);

    [Fact]
    public void BearingDifference_WrapsAroundNorth()
    {
        Assert.Equal(20.0, CameraFramingRules.BearingDifferenceDegrees(350.0, 10.0), 9);
        Assert.Equal(180.0, CameraFramingRules.BearingDifferenceDegrees(0.0, 180.0), 9);
        Assert.Equal(90.0, CameraFramingRules.BearingDifferenceDegrees(45.0, 315.0), 9);
    }

    [Fact]
    public void HubCamera_IsSouthWestOfTheFlag_AndLooksDownAtIt()
    {
        var (east, up, north) = CameraFramingRules.CameraOffset(CameraFramingRules.HubFlagBearingDegrees, CameraFramingRules.HubPitchDegrees, CameraFramingRules.HubDistanceMetres);
        Assert.True(east < 0 && north < 0, "south-west means west (east < 0) and south (north < 0)");
        // 676 m at 30 degrees: 338 m up, 585.4 m along the ground, 414.0 m on each of the two horizontal axes.
        Assert.Equal(338.0, up, 3);
        Assert.Equal(-414.0, east, 0);
        Assert.Equal(-414.0, north, 0);
        Assert.Equal(676.0, System.Math.Sqrt(east * east + up * up + north * north), 6);
    }

    [Fact]
    public void Drag_TurnsAndTiltsByTheExpectedAmount()
    {
        Assert.Equal(0.7 - 0.5, CameraFramingRules.YawAfterDrag(0.7, 100.0), 9);   // 100 px = 0.5 rad
        Assert.Equal(0.25 + 0.2, CameraFramingRules.PitchAfterDrag(0.25, 40.0), 9);
        Assert.Equal(CameraFramingRules.MaxPitchRadians, CameraFramingRules.PitchAfterDrag(1.4, 1000.0), 9);
        Assert.Equal(-CameraFramingRules.MaxPitchRadians, CameraFramingRules.PitchAfterDrag(-1.4, -1000.0), 9);
    }
}
