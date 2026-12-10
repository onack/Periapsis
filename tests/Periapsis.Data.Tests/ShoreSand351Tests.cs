// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>Plan 351: the shoreline sand band is a function of height over the sea and slope only, and the coarse detail layer leaves sooner. Expected values by hand.</summary>
public class ShoreSand351Tests
{
    private static readonly double Flat = 1.0;
    private static readonly double Cliff = Math.Cos(40.0 * Math.PI / 180.0);

    [Fact]
    public void Flat_low_ground_is_all_sand_and_flat_high_ground_is_none()
    {
        Assert.InRange(TerrainShadingRules.ShoreSand(0.0, Flat, 0.0), 1.0 - 1e-9, 1.0);
        Assert.InRange(TerrainShadingRules.ShoreSand(TerrainShadingRules.ShoreSandFullMetres, Flat, 0.0), 1.0 - 1e-9, 1.0);
        Assert.InRange(TerrainShadingRules.ShoreSand(TerrainShadingRules.ShoreSandEndMetres, Flat, 0.0), 0.0, 1e-9);
        Assert.InRange(TerrainShadingRules.ShoreSand(70.0, Flat, 0.0), 0.0, 1e-9);
        // Half way up the fade (6 m of 4..8) the smooth step is one half.
        Assert.InRange(TerrainShadingRules.ShoreSand(6.0, Flat, 0.0), 0.499, 0.501);
        // Plan 2218 merge (was Sand_is_independent_of_everything...): no biome argument exists, and 2 m of flat ground is sand.
        Assert.True(TerrainShadingRules.ShoreSand(2.0, Flat, 0.0) > 0.99);
    }

    [Fact]
    public void A_cliff_at_the_waterline_stays_rock()
    {
        Assert.InRange(TerrainShadingRules.ShoreSand(1.0, Cliff, 0.0), 0.0, 1e-9);
        // Under the flat limit (10 degrees) it is whole, over the steep one (26 degrees) it is gone.
        Assert.InRange(TerrainShadingRules.ShoreSand(1.0, Math.Cos(8.0 * Math.PI / 180.0), 0.0), 1.0 - 1e-9, 1.0);
        Assert.InRange(TerrainShadingRules.ShoreSand(1.0, Math.Cos(30.0 * Math.PI / 180.0), 0.0), 0.0, 1e-9);
    }

    [Fact]
    public void The_wobble_moves_the_upper_edge_by_up_to_its_amplitude()
    {
        var wobble = TerrainShadingRules.ShoreSandWobbleMetres;
        // At 8 m plain ground has no sand; with the edge moved up by the wobble it has some, and with it moved down still none.
        Assert.InRange(TerrainShadingRules.ShoreSand(8.0, Flat, 1.0), 0.05, 0.95);
        Assert.InRange(TerrainShadingRules.ShoreSand(8.0, Flat, -1.0), 0.0, 1e-9);
        Assert.Equal(1.5, wobble, 1e-9);
    }

    [Fact]
    public void The_coarse_detail_layer_is_whole_inside_300_m_and_gone_by_3500_m()
    {
        Assert.InRange(TerrainShadingRules.CoarseFade(300.0), 1.0 - 1e-9, 1.0);
        Assert.InRange(TerrainShadingRules.CoarseFade(3_500.0), 0.0, 1e-9);
        Assert.InRange(TerrainShadingRules.CoarseFade(1_900.0), 0.499, 0.501);
    }
}
