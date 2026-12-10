// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>Plan 411: the shore sand band varies in width along the coast with a large-scale noise, less on a steep coast. Hand values.</summary>
public class ShoreSand411Tests
{
    private static readonly double Flat = 1.0;
    private static readonly double Steep = Math.Cos(35.0 * Math.PI / 180.0);

    private static void No_noise_leaves_the_band_as_plan_351_made_it()
    {
        Assert.Equal(1.0, TerrainShadingRules.ShoreSandWidthFactor(0.0, Flat), 12);
        foreach (var e in new[] { 0.0, 2.0, 4.0, 6.0, 7.5, 8.0, 12.0 })
            Assert.Equal(TerrainShadingRules.ShoreSand(e, Flat, 0.3), TerrainShadingRules.ShoreSand(e, Flat, 0.3, 0.0), 12);
    }

    [Fact]
    public void The_top_of_the_noise_widens_the_band_and_the_bottom_removes_it()
    {
        // Plan 2218 merge: the no-noise case (was No_noise_leaves_the_band_as_plan_351_made_it) runs first.
        No_noise_leaves_the_band_as_plan_351_made_it();

        // 1 + 3.0 on flat ground at the top, the floor 0.02 at the bottom.
        Assert.Equal(4.0, TerrainShadingRules.ShoreSandWidthFactor(1.0, Flat), 9);
        Assert.Equal(0.02, TerrainShadingRules.ShoreSandWidthFactor(-1.0, Flat), 9);
        // At 10 m (no sand in the plain band) the widest stretch still has some; at 3 m the narrowest has none left.
        Assert.Equal(0.0, TerrainShadingRules.ShoreSand(10.0, Flat, 0.0, 0.0), 9);
        Assert.InRange(TerrainShadingRules.ShoreSand(10.0, Flat, 0.0, 1.0), 0.9, 1.0);
        Assert.Equal(0.0, TerrainShadingRules.ShoreSand(3.0, Flat, 0.0, -1.0), 9);
        // The band's height at half the fade (6 m of 4..8) moves out with the factor: 6 m is the middle of the plain band, but 1.5 times as wide it is nearer the top of the sand.
        Assert.True(TerrainShadingRules.ShoreSand(6.0, Flat, 0.0, 0.5) > TerrainShadingRules.ShoreSand(6.0, Flat, 0.0, 0.0));
        Assert.True(TerrainShadingRules.ShoreSand(6.0, Flat, 0.0, -0.5) < TerrainShadingRules.ShoreSand(6.0, Flat, 0.0, 0.0));
    }

    [Fact]
    public void A_steep_coast_varies_a_quarter_as_much()
    {
        var wide = TerrainShadingRules.ShoreSandWidthFactor(1.0, Steep);
        Assert.Equal(1.0 + 3.0 * 0.25, wide, 9);
        var narrow = TerrainShadingRules.ShoreSandWidthFactor(-1.0, Steep);
        Assert.Equal(1.0 - 1.0 * 0.25, narrow, 9);
        // And in between, the variation grows as the ground flattens.
        var mid = TerrainShadingRules.ShoreSandWidthFactor(1.0, Math.Cos(15.0 * Math.PI / 180.0));
        Assert.InRange(mid, wide, 4.0);
    }
}
