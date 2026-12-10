// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1564: the flats' ramp width and the signed distance field it reads (no install needed).</summary>
public class FlatsEdgeProfileTests
{
    [Fact]
    public void Width_is_wide_for_smooth_ground_mid_in_between_and_narrow_for_rugged_ground()
    {
        Assert.Equal(FlatsEdgeProfile.WideMetres, FlatsEdgeProfile.WidthMetres(0.1), 3);
        Assert.Equal(FlatsEdgeProfile.MidMetres, FlatsEdgeProfile.WidthMetres(FlatsEdgeProfile.RuggedMid), 3);
        Assert.Equal(FlatsEdgeProfile.NarrowMetres, FlatsEdgeProfile.WidthMetres(0.95), 3);
        var last = double.MaxValue;
        for (var r = 0.0; r <= 1.0; r += 0.01)
        {
            var w = FlatsEdgeProfile.WidthMetres(r);
            Assert.True(w <= last + 1e-9, "the width never grows with the ruggedness");
            last = w;
        }

        // The weight is zero at the foot outside the biome, one on the floor, and most of the way down at the border.
        const double width = 4000;
        Assert.Equal(0.0, FlatsEdgeProfile.Weight(-FlatsEdgeProfile.FootOutside * width - 1, width), 9);
        Assert.Equal(1.0, FlatsEdgeProfile.Weight(FlatsEdgeProfile.TopInside * width + 1, width), 9);
        Assert.True(FlatsEdgeProfile.Weight(0, width) > 0.7, "at the biome border the ground is already most of the way down");
    }

    [Fact]
    public void SignedDistance_of_a_disc_matches_the_geometry()
    {
        // Within about two cells (a cell is 523 m): the border of a raster mask is a staircase.
        // A disc of 6 degrees radius about the equator at longitude 0 (about 6.3 km at 60 km body radius).
        double Disc(double lat, double lon) => Math.Sqrt(lat * lat + lon * lon) * 180.0 / Math.PI < 6.0 ? 1.0 : 0.0;
        var sd = FlatsEdgeProfile.SignedDistance(Disc);
        var radius = 6.0 * Math.PI / 180.0 * 60_000.0;
        foreach (var (deg, expected) in new[] { (1.5, radius - 1.5 * Math.PI / 180.0 * 60_000.0), (3.0, radius - 3.0 * Math.PI / 180.0 * 60_000.0), (9.0, radius - 9.0 * Math.PI / 180.0 * 60_000.0) })
        {
            var got = sd(0.0, deg * Math.PI / 180.0);
            Assert.True(Math.Abs(got - expected) < 1100.0, $"at {deg} deg: {got:F0} m, expected {expected:F0} m");
        }
        Assert.True(sd(0.0, 100.0 * Math.PI / 180.0) <= -39_000.0, "far outside the field is limited to 40 km");
        Assert.True(sd(0.0, -179.0 * Math.PI / 180.0) < 0 && sd(0.0, 179.0 * Math.PI / 180.0) < 0, "the wrap seam is outside");
    }

    // Plan 1592: the field is read at every terrain vertex; a cell-scale pattern in its gradient shows as a checkerboard of light and shade on the ramp.
    private static double Disc(double lat, double lon) => Math.Sqrt(lat * lat + lon * lon) * 180.0 / Math.PI < 6.0 ? 1.0 : 0.0;

    [Fact]
    public void SignedDistance_has_no_steps_across_cell_boundaries_and_a_unit_gradient()
    {
        var sd = FlatsEdgeProfile.SignedDistance(Disc);
        const double radiusM = 60_000.0, step = 40.0;
        double maxJump = 0;
        foreach (var offset in new[] { -3000.0, -1500.0, 0.0, 1500.0, 3000.0 })
            for (var a = 0.0; a < 2 * Math.PI; a += 0.01)
            {
                var r = 6.0 * Math.PI / 180.0 + offset / radiusM;
                var lat = r * Math.Sin(a); var lon = r * Math.Cos(a);
                maxJump = Math.Max(maxJump, Math.Abs(sd(lat, lon + step / radiusM) - sd(lat, lon)));
                maxJump = Math.Max(maxJump, Math.Abs(sd(lat + step / radiusM, lon) - sd(lat, lon)));
            }
        Assert.True(maxJump <= 1.25 * step, $"{maxJump:F1} m of distance over {step} m");

        // The gradient of a distance field has length 1; the 0.5 degree raster must not make it swing from cell to cell.
        const double h = 60.0;
        double worst = 0; var count = 0;
        for (var a = 0.0; a < 2 * Math.PI; a += 0.013)
            foreach (var offset in new[] { -3000.0, -1000.0, 1000.0, 3000.0 })
            {
                var rr = 6.0 * Math.PI / 180.0 + offset / radiusM;
                var lat = rr * Math.Sin(a); var lon = rr * Math.Cos(a);
                var gl = (sd(lat + h / radiusM, lon) - sd(lat - h / radiusM, lon)) / (2 * h);
                var go = (sd(lat, lon + h / radiusM) - sd(lat, lon - h / radiusM)) / (2 * h);
                worst = Math.Max(worst, Math.Abs(Math.Sqrt(gl * gl + go * go) - 1.0));
                count++;
            }
        Assert.True(count > 1000);
        Assert.True(worst < 0.25, $"gradient length stays within 0.25 of 1: worst deviation {worst:F2}");
    }
}
