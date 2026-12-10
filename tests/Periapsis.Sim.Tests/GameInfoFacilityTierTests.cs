// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Newtonsoft.Json;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 252: the per-game facility tier in game.json.</summary>
public class GameInfoFacilityTierTests
{
    [Fact]
    public void OldGameJson_WithoutTheField_ReadsTierThree()
    {
        var info = JsonConvert.DeserializeObject<GameInfo>("{\"name\":\"Old\",\"version\":3,\"mode\":\"Sandbox\"}")!;
        Assert.Equal(3, info.FacilityTier);
    }

    [Fact]
    public void Tier_RoundTrips()
    {
        var info = new GameInfo("G", "Sandbox") { FacilityTier = 1 };
        var back = JsonConvert.DeserializeObject<GameInfo>(JsonConvert.SerializeObject(info))!;
        Assert.Equal(1, back.FacilityTier);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(9, 3)]
    public void ClampedTier_StaysInOneToThree(int stored, int expected)
    {
        Assert.Equal(expected, new GameInfo { FacilityTier = stored }.ClampedFacilityTier);
    }
}
