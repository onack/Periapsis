// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>Plan 372: the relief bake on a hand-made body (a flat one, and one with a single Gaussian mountain), the shadow step and the horizon interpolation. Expected values by hand.</summary>
public class ReliefMapRules372Tests
{
    private const double Radius = 200_000.0;
    private const int W = 256;
    private const int H = 128;

    // Mountain 6 km high and 12 km wide (sigma) at the equator, longitude 90 degrees (column W / 4).
    private const double PeakLat = 0.0;
    private const double PeakLon = Math.PI / 2.0;
    private const double Sigma = 12_000.0;
    private const double Peak = 6_000.0;

    private static double Mountain(double lat, double lon)
    {
        var dLon = lon - PeakLon;
        dLon -= Math.Round(dLon / (2.0 * Math.PI)) * 2.0 * Math.PI;
        var east = dLon * Radius * Math.Cos(lat);
        var north = (lat - PeakLat) * Radius;
        return Peak * Math.Exp(-(east * east + north * north) / (2.0 * Sigma * Sigma));
    }

    private static ReliefMapRules.Bake BakeMountain() => ReliefMapRules.Compute(Mountain, Radius, false, W, H, 2);

    [Fact]
    public void A_flat_body_has_no_slope_and_no_horizon()
    {
        var bake = ReliefMapRules.Compute((_, _) => 0.0, Radius, false, W, H, 2);
        Assert.InRange(bake.MaxSlope, 0.0, 1e-9);
        Assert.InRange(bake.MeanHorizonRadians, 0.0, 1e-9);
        Assert.All(bake.HorizonA, b => Assert.Equal(0, b));
        Assert.Equal(W * H, bake.SlopeEast.Length);
        Assert.Equal(W / 2 * (H / 2) * 4, bake.HorizonA.Length);
        // Merged from A_flat_sea_clamps_the_heights_at_zero: a flat sea is clamped at zero.
        var sea = ReliefMapRules.Compute((_, _) => -2_000.0, Radius, true, W, H, 2);
        Assert.InRange(sea.MaxSlope, 0.0, 1e-9);
        Assert.InRange(sea.MaxElevationMetres, 0.0, 1e-9);
    }

    [Fact]
    public void A_mountain_slopes_down_away_from_its_peak_on_every_side_and_its_horizon_is_high_toward_it()
    {
        var bake = BakeMountain();
        // Texel centres: column c is longitude (c + 0.5) / W x 2 pi; the peak column is W / 4 (longitude 90 degrees) less half a texel, row H / 2 - 1 is just south of the equator.
        var cx = W / 4;
        var rowSouth = H / 2 - 4;
        var rowNorth = H / 2 + 3;
        // East of the peak the ground falls toward the east (negative), west of it rises (positive).
        Assert.True(bake.SlopeEast[(H / 2) * W + cx + 6] < -0.05);
        Assert.True(bake.SlopeEast[(H / 2) * W + cx - 6] > 0.05);
        // North of the peak the ground falls toward the north (negative), south of it rises (positive).
        Assert.True(bake.SlopeNorth[rowNorth * W + cx] < -0.05);
        Assert.True(bake.SlopeNorth[rowSouth * W + cx] > 0.05);
        // The steepest slope of a Gaussian is peak x exaggeration x exp(-0.5) / sigma.
        var expected = Peak * ReliefMapRules.VerticalExaggeration * Math.Exp(-0.5) / Sigma;
        Assert.InRange(bake.MaxSlope, expected * 0.8, expected * 1.15);
        // The highest point found is the mountain's, and its height is the peak (sampled at the texel centre nearest it, a little under).
        Assert.InRange(bake.MaxElevationMetres, Peak * 0.9, Peak);
        Assert.InRange(bake.MaxElevationLongitudeRadians, PeakLon - 0.05, PeakLon + 0.05);
        // Merged from Horizon_is_high_toward_the_mountain_and_zero_away_from_it (the same bake).
        var hw = W / 2;
        // 40 km west of the peak on the equator (about 0.2 rad): column of longitude 90 degrees - 0.2 rad, row at the equator (south side of it).
        var col = (int)Math.Round((PeakLon - 0.2) / (2.0 * Math.PI) * hw - 0.5);
        var row = H / 4 - 1;
        var offset = (row * hw + col) * 4;
        var towardEast = bake.HorizonA[offset + 2] / 255.0 * ReliefMapRules.MaxHorizonRadians;
        var towardWest = bake.HorizonB[offset + 2] / 255.0 * ReliefMapRules.MaxHorizonRadians;
        Assert.True(towardEast > 0.03, "the mountain stands up to the east: " + towardEast);
        Assert.InRange(towardWest, 0.0, 1e-9);
        // The mountain's height over its distance bounds the angle: 9 km of exaggerated peak over a hair under 40 km is about 0.22 rad at most.
        Assert.InRange(towardEast, 0.0, 0.25);
    }

    [Fact]
    public void Shadow_factor_steps_from_dark_to_lit_over_the_softness_either_side_of_the_horizon()
    {
        var soft = ReliefMapRules.ShadowSoftnessRadians;
        Assert.InRange(ReliefMapRules.ShadowFactor(0.1 - soft - 1e-6, 0.1), 0.0, 1e-9);
        Assert.InRange(ReliefMapRules.ShadowFactor(0.1, 0.1), 0.499, 0.501);
        Assert.InRange(ReliefMapRules.ShadowFactor(0.1 + soft + 1e-6, 0.1), 1.0 - 1e-9, 1.0);
        Assert.True(ReliefMapRules.ShadowFactor(0.12, 0.1) > ReliefMapRules.ShadowFactor(0.09, 0.1));
    }

    [Fact]
    public void Horizon_interpolates_between_the_neighbouring_compass_directions_and_wraps()
    {
        double[] hz = { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7 };
        Assert.InRange(ReliefMapRules.HorizonAt(hz, 0.0), -1e-9, 1e-9);
        Assert.InRange(ReliefMapRules.HorizonAt(hz, Math.PI / 4.0), 0.1 - 1e-9, 0.1 + 1e-9);
        Assert.InRange(ReliefMapRules.HorizonAt(hz, Math.PI / 8.0), 0.05 - 1e-9, 0.05 + 1e-9);
        // Between north-west (0.7) and north (0.0) it is the mean of the two.
        Assert.InRange(ReliefMapRules.HorizonAt(hz, 2.0 * Math.PI - Math.PI / 8.0), 0.35 - 1e-9, 0.35 + 1e-9);
        Assert.InRange(ReliefMapRules.HorizonAt(hz, -Math.PI / 4.0), 0.7 - 1e-9, 0.7 + 1e-9);
    }

}
