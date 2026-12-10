// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 736: the debug window's building-level setter, in a career game (the state an upgrade writes) and in a mode with no levels of its own (a stored override of the one tier).</summary>
public class DebugFacilityLevels736Tests
{
    [Fact]
    public void Career_game_writes_the_level_into_the_career_state_and_saves_and_raises_Changed()
    {
        var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        var saves = 0;
        var levels = new FacilityLevels("Career", state, 3, FacilityPrices.None, null, () => saves++);
        var raised = new List<(string, int)>();
        levels.Changed += (b, l) => raised.Add((b, l));

        levels.DebugSetLevel(FacilityBuildings.ResearchAndDevelopment, 2);

        Assert.Equal(2, levels.LevelOf(FacilityBuildings.ResearchAndDevelopment));
        Assert.Equal(2, state.FacilityLevels![FacilityBuildings.ResearchAndDevelopment]);
        Assert.Equal(1, levels.LevelOf(FacilityBuildings.Vab));
        Assert.Equal(1, saves);
        Assert.Equal(new[] { (FacilityBuildings.ResearchAndDevelopment, 2) }, raised);
    }

    [Fact]
    public void Sandbox_game_stores_a_per_building_override_of_the_one_tier()
    {
        var levels = new FacilityLevels("Sandbox", null, 3, FacilityPrices.None);
        var saves = 0;
        levels.UseDebugOverrides(null, () => saves++);
        var raised = new List<(string, int)>();
        levels.Changed += (b, l) => raised.Add((b, l));

        Assert.False(levels.Leveled);
        Assert.Equal(3, levels.LevelOf(FacilityBuildings.ResearchAndDevelopment));
        levels.DebugSetLevel(FacilityBuildings.ResearchAndDevelopment, 2);

        Assert.Equal(2, levels.LevelOf(FacilityBuildings.ResearchAndDevelopment));
        Assert.Equal(3, levels.LevelOf(FacilityBuildings.Vab)); // the rest keep the game's tier
        Assert.Equal(2, levels.DebugOverrides![FacilityBuildings.ResearchAndDevelopment]);
        Assert.Equal(1, saves);
        Assert.Single(raised);
        // Still no limits or upgrades in this mode.
        Assert.False(levels.Leveled);

        // Level is clamped, followers read the pad, and non-buildings are ignored.
        var clamped = new FacilityLevels("Sandbox", null, 3, FacilityPrices.None);
        clamped.UseDebugOverrides(null, () => { });
        clamped.DebugSetLevel(FacilityBuildings.LaunchPad, 0);
        Assert.Equal(1, clamped.LevelOf(FacilityBuildings.LaunchPad));
        Assert.Equal(1, clamped.LevelOf(FacilityBuildings.FlagPole)); // drawn at the pad's level
        clamped.DebugSetLevel("grounds_3sided", 2);
        Assert.False(clamped.DebugOverrides!.ContainsKey("grounds_3sided"));
    }

    [Fact]
    public void Overrides_round_trip_through_game_info()
    {
        var info = new GameInfo { FacilityLevelOverrides = new Dictionary<string, int> { [FacilityBuildings.ResearchAndDevelopment] = 2 } };
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(info);
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<GameInfo>(json)!;
        Assert.Equal(2, back.FacilityLevelOverrides![FacilityBuildings.ResearchAndDevelopment]);
        Assert.Null(Newtonsoft.Json.JsonConvert.DeserializeObject<GameInfo>("{\"facilityTier\":2}")!.FacilityLevelOverrides);
    }
}
