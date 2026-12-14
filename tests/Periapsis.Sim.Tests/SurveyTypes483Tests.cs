// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Contracts;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 483: survey types (loose and precise) by distance from the launch site, their radii, rewards and stars.</summary>
public class SurveyTypes483Tests
{
    [Fact]
    public void Distance_from_the_site_is_the_surface_arc_and_unknown_without_a_site()
    {
        var home = ContractFixture426.Home;
        Assert.InRange(ContractGenerator.DistanceFromSite(home, ContractFixture426.SiteLatitude, ContractFixture426.SiteLongitude)!.Value, 0.0, 1.0);
        var oneDegree = ContractGenerator.DistanceFromSite(home, ContractFixture426.SiteLatitude + 1.0, ContractFixture426.SiteLongitude)!.Value;
        Assert.Equal(ContractFixture426.HomeRadius * System.Math.PI / 180.0, oneDegree, 1);
    }

    [Fact]
    public void Near_the_site_only_the_loose_type_with_the_normal_reward()
    {
        var f = new ContractFixture426();
        var g = f.Engine.Generator;
        for (var salt = 0; salt < 200; salt++)
        {
            var (precise, multiplier) = g.ChooseSurveyType(f.Tuning.SurveyPreciseMinMetres - 1.0, new ContractRandom(7, 1, salt));
            Assert.False(precise);
            Assert.Equal(1.0, multiplier, 9);
        }
    }

    [Fact]
    public void Far_away_both_types_occur_and_the_precise_one_pays_more_the_farther_it_is()
    {
        var f = new ContractFixture426();
        var g = f.Engine.Generator;
        var precise = 0;
        for (var salt = 0; salt < 200; salt++)
            if (g.ChooseSurveyType(500_000.0, new ContractRandom(7, 1, salt)).Precise)
                precise++;
        Assert.InRange(precise, 1, 199);
        var t = f.Tuning;
        Assert.Equal(t.SurveyPreciseRewardMultiplier, g.PreciseRewardMultiplier(t.SurveyPreciseMinMetres), 9);
        Assert.Equal(t.SurveyPreciseMaxRewardMultiplier, g.PreciseRewardMultiplier(t.SurveyPreciseFullMetres * 2.0), 9);
        Assert.Equal(t.SurveyPreciseMaxRewardMultiplier, g.PreciseRewardMultiplier(null), 9);
        var mid = g.PreciseRewardMultiplier((t.SurveyPreciseMinMetres + t.SurveyPreciseFullMetres) / 2.0);
        Assert.Equal((t.SurveyPreciseRewardMultiplier + t.SurveyPreciseMaxRewardMultiplier) / 2.0, mid, 9);
        Assert.True(mid > 1.0);
    }

    [Fact]
    public void Radius_is_the_datas_range_for_precise_and_that_times_the_factor_for_loose()
    {
        var f = new ContractFixture426();
        var def = f.Catalogue.Find(ContractTypes.Survey)!;
        var g = f.Engine.Generator;
        var precise = g.SurveyRadius(def, WaypointBand.Ground, true);
        Assert.Equal(g.TriggerRange(def, WaypointBand.Ground), precise, 9);
        Assert.Equal(g.TriggerRange(def, WaypointBand.Low) * f.Tuning.SurveyLooseRadiusFactor[WaypointBand.Low], g.SurveyRadius(def, WaypointBand.Low, false), 9);
        Assert.Equal(g.GroundLooseRadius(7_000.0), g.SurveyRadius(def, WaypointBand.Ground, false, 7_000.0), 9);
    }

    [Theory]
    [InlineData(1_000.0, 500.0)]
    [InlineData(7_000.0, 500.0)]
    [InlineData(30_000.0, 1_500.0)]
    [InlineData(100_000.0, 2_500.0)]
    [InlineData(500_000.0, 2_500.0)]
    public void Ground_loose_radius_grows_with_the_distance_from_the_space_centre(double distance, double expected)
    {
        var f = new ContractFixture426();
        Assert.Equal(expected, f.Engine.Generator.GroundLooseRadius(distance), 6);
        Assert.Equal(2_500.0, f.Engine.Generator.GroundLooseRadius(null), 6);
    }

    [Fact]
    public void A_type_multiplier_scales_funds_science_and_reputation_but_not_the_failure_penalty()
    {
        var f = new ContractFixture426();
        var def = f.Catalogue.Find(ContractTypes.Survey)!;
        var definition = def.RequestsOf("SURVEY_DEFINITION").First();
        var g = f.Engine.Generator;
        var normal = g.SurveyRewards(def, definition, ContractPrestige.Trivial, 1.0, 1);
        var bonus = g.SurveyRewards(def, definition, ContractPrestige.Trivial, 1.0, 1, 2.5);
        Assert.Equal(System.Math.Round(normal.RewardFunds * 2.5), bonus.RewardFunds, 0);
        Assert.Equal(normal.RewardScience * 2.5, bonus.RewardScience, 1);
        Assert.Equal(normal.RewardReputation * 2.5, bonus.RewardReputation, 0);
        Assert.Equal(normal.FailureReputation, bonus.FailureReputation, 9);
        Assert.Equal(normal.AdvanceFunds, bonus.AdvanceFunds, 9);
    }

    [Fact]
    public void A_contract_with_a_precise_waypoint_has_more_stars_and_a_loose_one_keeps_its_prestige()
    {
        var progress = new[] { "Launch", "Space", "Orbit:Home", "Flyby:Moon", "Orbit:Moon" };
        var sawPrecise = false;
        var sawLoose = false;
        for (var seed = 1; seed < 60; seed++)
        {
            var f = new ContractFixture426(seed, t => { t.SurveyPreciseMinDistanceRadiusFraction = 0.0; t.SurveyGroundRadiusMinMetres = 1500.0; t.SurveyPreciseStarBonus = 1; }).WithProgress(progress);
            var c = f.Offer(ContractTypes.Survey, x => x.Body == "Home");
            if (c is null)
                continue;
            var ground = c.Parameters.Where(p => p.Band == WaypointBand.Ground).ToList();
            if (ground.Count == 0)
                continue;
            var tight = ground.Any(p => p.RangeMetres < 1000.0);
            sawPrecise |= tight;
            sawLoose |= !tight;
            if (tight)
                Assert.True(c.Prestige > ContractPrestige.Trivial);
        }
        Assert.True(sawPrecise);
        Assert.True(sawLoose);
    }
}
