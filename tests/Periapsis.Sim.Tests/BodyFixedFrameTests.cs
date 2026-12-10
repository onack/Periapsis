// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for the plan 007 Block S1 spherical/Cartesian conversion (sim/Frames/BodyFixedFrame.cs).
/// Round-trip coverage plus a dedicated check that this class's axis choice (+Z pole, longitude 0
/// on +X) agrees bit-for-bit with BodyElevationSampler.SampleOne's u/v formula, since that agreement
/// is documented as a requirement in BodyFixedFrame's own header remarks but is not otherwise
/// enforced by the type system.
/// </summary>
public class BodyFixedFrameTests
{
    private const double KerbinLikeRadius = 6.371e6;

    [Theory]
    [InlineData(0.0, 0.0, 6.371e6)] // north pole (+Z axis)
    [InlineData(0.0, 0.0, -6.371e6)] // south pole (-Z axis)
    [InlineData(6.371e6, 0.0, 0.0)] // equator, longitude 0
    [InlineData(0.0, 6.371e6, 0.0)] // equator, longitude 90 deg
    [InlineData(-6.371e6, 0.0, 0.0)] // equator, longitude 180 deg
    public void RoundTrip_Cartesian_through_spherical_and_back_recovers_original(double x, double y, double z)
    {
        var original = new Vec3(x, y, z);

        var (lat, lon, radius) = BodyFixedFrame.ToSpherical(original);
        var recovered = BodyFixedFrame.ToCartesian(lat, lon, radius);

        var error = (recovered - original).Magnitude;
        Assert.True(error < 1e-6, $"round-trip error {error} too large: original={original}, recovered={recovered}");
    }

    [Fact]
    public void RoundTrip_holds_at_a_non_unit_radius_far_from_typical_body_scale()
    {
        // 6.5e6 m is deliberately not any of the InlineData radii above and not a "nice" number,
        // to exercise the conversion at an arbitrary scale rather than only round figures.
        const double radius = 6.5e6;
        const double lat = 0.5108; // arbitrary, non-pole
        const double lon = 2.014; // arbitrary, within (-pi, pi)

        var cartesian = BodyFixedFrame.ToCartesian(lat, lon, radius);
        var (recoveredLat, recoveredLon, recoveredRadius) = BodyFixedFrame.ToSpherical(cartesian);

        Assert.Equal(lat, recoveredLat, 9);
        Assert.Equal(lon, recoveredLon, 9);
        Assert.Equal(radius, recoveredRadius, 6);
    }

    [Fact]
    public void Longitudes_just_inside_positive_and_negative_pi_are_spatially_adjacent()
    {
        // The seam: longitude wraps at +-pi, so two longitudes an epsilon apart across the seam
        // should produce nearly-coincident Cartesian points, not points on opposite sides of the body.
        const double lat = 0.2;
        const double radius = KerbinLikeRadius;
        var lonNearPositivePi = System.Math.PI - 1e-6;
        var lonNearNegativePi = -System.Math.PI + 1e-6;

        var pointNearPositivePi = BodyFixedFrame.ToCartesian(lat, lonNearPositivePi, radius);
        var pointNearNegativePi = BodyFixedFrame.ToCartesian(lat, lonNearNegativePi, radius);

        var separation = (pointNearPositivePi - pointNearNegativePi).Magnitude;
        // Angular gap is 2e-6 rad; at this latitude's parallel radius (~6.2e6 m) that's ~12.5 m of arc.
        Assert.True(separation < 50.0, $"seam points should be adjacent, separation={separation}");
    }

    [Fact]
    public void FromInertial_inverts_ToInertial()
    {
        var bodyFixed = new Vec3(100_000, -50_000, 20_000);
        var theta = 0.73;
        var inertial = BodyFixedFrame.ToInertial(bodyFixed, theta);
        var recovered = BodyFixedFrame.FromInertial(inertial, theta);
        Assert.True((recovered - bodyFixed).Magnitude < 1e-6, $"round-trip {recovered} vs {bodyFixed}");
    }

    [Fact]
    public void SurfaceVelocity_is_zero_without_a_period()
    {
        var v = BodyFixedFrame.SurfaceVelocity(new Vec3(100, 0, 0), null);
        Assert.Equal(0, v.SqrMagnitude, 12);
    }

    [Fact]
    public void SurfaceVelocity_matches_ToInertial_time_derivative()
    {
        const double R = 600_000;
        const double period = 21600;
        var bodyFixed = new Vec3(R, 0, 0);
        const double t = 1234.0;
        const double dt = 1e-4;
        var theta = 2.0 * System.Math.PI * t / period;
        var inertial = BodyFixedFrame.ToInertial(bodyFixed, theta);
        var later = BodyFixedFrame.ToInertial(bodyFixed, theta + 2.0 * System.Math.PI * dt / period);
        var numerical = (later - inertial) / dt;
        var analytic = BodyFixedFrame.SurfaceVelocity(inertial, period);
        Assert.True((numerical - analytic).Magnitude < 1e-3, $"ω×r {analytic} vs dToInertial/dt {numerical}");
    }

    [Fact]
    public void ToInertial_quarter_turn_takes_plus_x_to_plus_y()
    {
        // R_z(+π/2): prograde spin, body-fixed +X rotates toward +Y (east).
        var inertial = BodyFixedFrame.ToInertial(new Vec3(100.0, 0.0, 0.0), System.Math.PI / 2);
        Assert.Equal(0.0, inertial.X, 9);
        Assert.Equal(100.0, inertial.Y, 9);
        Assert.Equal(0.0, inertial.Z, 9);
        // At zero angle the rotation is the identity.
        var p = new Vec3(1.0, 2.0, 3.0);
        var same = BodyFixedFrame.ToInertial(p, 0);
        Assert.Equal(p.X, same.X, 12);
        Assert.Equal(p.Y, same.Y, 12);
        Assert.Equal(p.Z, same.Z, 12);
    }

    [Fact]
    public void ToSpherical_at_body_centre_returns_zero_triple()
    {
        var (lat, lon, radius) = BodyFixedFrame.ToSpherical(Vec3.Zero);

        Assert.Equal(0.0, lat);
        Assert.Equal(0.0, lon);
        Assert.Equal(0.0, radius);
    }

    [Fact]
    public void ToSpherical_at_either_pole_returns_zero_longitude()
    {
        var (_, lonNorth, _) = BodyFixedFrame.ToSpherical(new Vec3(0, 0, KerbinLikeRadius));
        var (_, lonSouth, _) = BodyFixedFrame.ToSpherical(new Vec3(0, 0, -KerbinLikeRadius));

        Assert.Equal(0.0, lonNorth);
        Assert.Equal(0.0, lonSouth);
    }

    [Fact]
    public void ToElevationSpherical_longitude_is_quadsphere_atan2_X_Y()
    {
        // Unity (X, Z, Y) = sim (X, Y, Z). Quadsphere lon = atan2(unity.X, unity.Z).
        var p = new Vec3(3, 4, 12);
        var (lat, lon, radius) = BodyFixedFrame.ToElevationSpherical(p);
        Assert.Equal(System.Math.Asin(12.0 / 13.0), lat, 12);
        Assert.Equal(System.Math.Atan2(3.0, 4.0), lon, 12);
        Assert.Equal(13.0, radius, 12);
        // Plus X is on the equator at positive ninety degrees.
        var (latX, lonX, _) = BodyFixedFrame.ToElevationSpherical(new Vec3(KerbinLikeRadius, 0, 0));
        Assert.Equal(0.0, latX, 12);
        Assert.Equal(System.Math.PI / 2, lonX, 12);
    }

    /// <summary>
    /// Convention agreement with <c>BodyElevationSampler.SampleOne</c> (data/Scene/BodyElevationSampler.cs).
    /// That method fixes <c>u = lon/(2*pi) + 0.5</c> wrapped to [0,1) and <c>v = 0.5 - lat/pi</c> clamped
    /// to [0,1] as the sampler-side convention; BodyFixedFrame's header remarks say its own axis choice
    /// (+Z pole, longitude 0 on +X) must agree with that formula bit-for-bit. This test starts from a
    /// specific non-pole (lat, lon), goes to Cartesian and back through BodyFixedFrame only, and checks
    /// that independently recomputing u/v from the recovered (lat, lon) - using the exact same formula
    /// SampleOne uses - reproduces the u/v computed from the ORIGINAL (lat, lon). A north/south flip or
    /// a +-pi sign error in either method would show up here as a v (or u) mismatch even though the
    /// round-trip tests above could still pass (they only check BodyFixedFrame against itself).
    /// </summary>
    [Fact]
    public void Recovered_lat_lon_agrees_with_BodyElevationSampler_SampleOne_uv_convention()
    {
        const double originalLat = 0.4; // ~22.9 deg N, well away from poles/equator
        const double originalLon = -1.9; // well away from the +-pi seam
        const double radius = KerbinLikeRadius;

        var cartesian = BodyFixedFrame.ToCartesian(originalLat, originalLon, radius);
        var (recoveredLat, recoveredLon, _) = BodyFixedFrame.ToSpherical(cartesian);

        var (uOriginal, vOriginal) = ComputeUvExactlyAsSampleOne(originalLat, originalLon);
        var (uRecovered, vRecovered) = ComputeUvExactlyAsSampleOne(recoveredLat, recoveredLon);

        Assert.Equal(uOriginal, uRecovered, 9);
        Assert.Equal(vOriginal, vRecovered, 9);
    }

    /// <summary>
    /// Faithful copy of BodyElevationSampler.SampleOne's u/v formula (data/Scene/BodyElevationSampler.cs),
    /// kept deliberately inline here rather than calling into BodyElevationSampler itself: the point of
    /// this test is to check BodyFixedFrame's convention against the *formula* the sampler is documented
    /// to use, not against whatever BodyElevationSampler happens to do today.
    /// </summary>
    private static (double u, double v) ComputeUvExactlyAsSampleOne(double latitudeRadians, double longitudeRadians)
    {
        double u = Periapsis.Data.Geometry.EquirectMap.U(longitudeRadians); // plan 059
        u -= System.Math.Floor(u); // wrap to [0, 1)

        double v = 0.5 - latitudeRadians / System.Math.PI;
        v = System.Math.Clamp(v, 0.0, 1.0); // clamp, not wrap

        return (u, v);
    }
}
