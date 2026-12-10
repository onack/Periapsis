// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1669: a body's terrain is built ahead by time to reach the show threshold (descent speed times warp), not only inside a fixed band.</summary>
public sealed class TerrainPrebuildRuleTests
{
    private const double Show = 300_000.0; // show distance from the centre
    private const double Band = 317_000.0; // the fixed 1.33x band

    [Fact]
    public void InsideTheShowDistanceOrTheBandIsAlwaysWanted()
    {
        Assert.True(TerrainDisplayRule.WantsPrebuild(299_000, Show, Band, 0));
        Assert.True(TerrainDisplayRule.WantsPrebuild(316_000, Show, Band, -500));
    }

    [Fact]
    public void AFastDescentAtWarpStartsFarAboveTheBand()
    {
        // 600 m/s at 10x warp: 6 km of distance a real second; 15 s ahead is 90 km above the show distance.
        Assert.True(TerrainDisplayRule.WantsPrebuild(Show + 85_000, Show, Band, 6_000));
        Assert.False(TerrainDisplayRule.WantsPrebuild(Show + 95_000, Show, Band, 6_000));
    }

    [Fact]
    public void ClimbingOrHoveringAboveTheBandIsNotWanted()
    {
        // Plan 2218 merge: the zero-lead case (was ZeroLeadIsTheFixedBandOnly) is the same not-wanted rule; run here.
        ZeroLeadIsTheFixedBandOnly();

        Assert.False(TerrainDisplayRule.WantsPrebuild(Show + 30_000, Show, Band, 0));
        Assert.False(TerrainDisplayRule.WantsPrebuild(Show + 30_000, Show, Band, -2_000));
    }

    private static void ZeroLeadIsTheFixedBandOnly()
    {
        Assert.False(TerrainDisplayRule.WantsPrebuild(Show + 20_000, Show, Band, 50_000, leadSeconds: 0));
    }
}
