// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Contracts;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Numbers the contract pricing tests share: the landing factor of the fixtures' moon, which has no orbit data and so prices by its recovery slot of 2.</summary>
internal static class PricingFixtureNumbers
{
    /// <summary>Reach 1800 x ln 2 m/s, landing 400 m/s: factor exp((1800 ln 2 + 400) / 1800) = 2 x e^(2/9).</summary>
    public static double MoonLand => 2.0 * System.Math.Exp(400.0 / 1800.0);
}

/// <summary>
/// Plan 782 (our own design, owner principles of 2026-10-29): what a place costs in delta-v from the body data, the factors every type's pay is built from, and the survey's science rule (owner, 2026-10-30).
/// Expected amounts are worked by hand from the tuning's labelled <c>[H]</c> numbers.
/// </summary>
public class ContractPricingTests
{
    private static ContractTuning Tuning() => new ContractFixture426().Tuning;

    private static ContractBodyInfo Info(string name, bool home, BodyDifficulty? d, double slot = 1.0) =>
        new(name, home, false, home, home, 200_000, 0, 1e9, slot, null, true, null, d);

    /// <summary>Stock-like bodies (published values of the original's home system, plain numbers): home, a moon of it, a planet with thin air, a far ice dwarf, a gas giant and its ocean moon.</summary>
    private static List<PricingBody> Bodies() => new()
    {
        new PricingBody("Sun", null, 1.1723328e18, 261_600_000, 0, 0),
        new PricingBody("Home", "Sun", 3.5316e12, 600_000, 70_000, 13_599_840_256),
        new PricingBody("Moon", "Home", 6.5138398e10, 200_000, 0, 12_000_000),
        new PricingBody("Duna", "Sun", 3.0136321e11, 320_000, 50_000, 20_726_155_264),
        new PricingBody("Eeloo", "Sun", 7.4410815e10, 210_000, 0, 90_118_820_000),
        new PricingBody("Jool", "Sun", 2.8252800e14, 6_000_000, 200_000, 68_773_560_320),
        new PricingBody("Laythe", "Jool", 1.962e12, 500_000, 50_000, 27_184_000),
    };

    [Fact]
    public void The_body_data_gives_each_body_its_own_reach_land_and_return_delta_v()
    {
        var d = ContractPricing.ComputeAll(Bodies(), "Home");
        Assert.False(d.ContainsKey("Home"));
        Assert.False(d.ContainsKey("Sun"));
        // The first moon: a transfer from a low orbit of about 850 m/s and a small capture, a landing at 110 % of the orbital speed (571 m/s), an ascent with 40 s of 1.6 m/s^2.
        Assert.InRange(d["Moon"].ReachDv, 900.0, 1400.0);
        Assert.Equal(1.1 * System.Math.Sqrt(6.5138398e10 / 200_000), d["Moon"].LandDv, 6);
        Assert.Equal(System.Math.Sqrt(6.5138398e10 / 200_000) + 6.5138398e10 / (200_000.0 * 200_000.0) * 40.0, d["Moon"].ReturnDv, 6);
        // A planet with air: aerobraking cuts the capture, chutes cut the landing (15 % of the orbital speed and 100 m/s).
        Assert.InRange(d["Duna"].ReachDv, 900.0, 1600.0);
        Assert.Equal(0.15 * System.Math.Sqrt(3.0136321e11 / 320_000) + 100.0, d["Duna"].LandDv, 6);
        // The far ice dwarf costs far more to reach than the moon or the planet.
        Assert.InRange(d["Eeloo"].ReachDv, 2000.0, 4000.0);
        Assert.True(d["Eeloo"].ReachDv > 2.0 * d["Moon"].ReachDv && d["Eeloo"].ReachDv > d["Duna"].ReachDv);
        // A moon of the gas giant adds its planet's reach: more than the planet itself.
        Assert.True(d["Laythe"].ReachDv > d["Jool"].ReachDv);
    }

    [Fact]
    public void A_places_factor_climbs_steeply_with_delta_v_and_is_capped()
    {
        var pricing = new ContractPricing(Tuning());
        var d = ContractPricing.ComputeAll(Bodies(), "Home");
        var home = Info("Home", true, null);
        BodyDifficulty Of(string n) => d[n];
        Assert.Equal(1.0, pricing.Reach(home), 9);
        Assert.Equal(1.0, pricing.Land(home), 9);
        Assert.Equal(1.0, pricing.Return(home), 9);
        var moon = Info("Moon", false, Of("Moon"));
        var eeloo = Info("Eeloo", false, Of("Eeloo"));
        Assert.Equal(System.Math.Exp(Of("Moon").ReachDv / 1800.0), pricing.Reach(moon), 9);
        // Orbit < landing < landing and return at one body; and the same place costs more the further it is.
        Assert.True(pricing.Reach(moon) < pricing.Land(moon) && pricing.Land(moon) < pricing.Return(moon));
        Assert.InRange(pricing.Reach(moon), 1.3, 2.5);
        Assert.InRange(pricing.Reach(eeloo), 3.0, 10.0);
        Assert.True(pricing.Return(eeloo) > 3.0 * pricing.Return(moon));
        // The ocean moon of the gas giant lands and returns at the cap.
        Assert.Equal(120.0, pricing.Return(Info("Laythe", false, Of("Laythe"))), 9);
        // No orbit data: the science recovery slot stands in (slot 2 reaches at factor 2).
        Assert.Equal(2.0, pricing.Reach(Info("Moon", false, null, 2.0)), 9);
    }

    [Fact]
    public void Cheap_goals_pay_little_and_hard_ones_pay_steeply_more()
    {
        var t = Tuning();
        var pricing = new ContractPricing(t);
        var home = Info("Home", true, null);
        var moon = Info("Moon", false, null, 2.0);
        // Part tests: a pad test is 15 % of the base, an orbit test the base; stars add 1.25 and 1.5.
        Assert.Equal(6_000.0, pricing.TestPay(home, ContractSituation.PreLaunch, ContractPrestige.Trivial), 6);
        Assert.Equal(16_000.0, pricing.TestPay(home, ContractSituation.Flying, ContractPrestige.Trivial), 6);
        Assert.Equal(40_000.0, pricing.TestPay(home, ContractSituation.Orbiting, ContractPrestige.Trivial), 6);
        Assert.Equal(60_000.0, pricing.TestPay(home, ContractSituation.Orbiting, ContractPrestige.Exceptional), 6);
        Assert.Equal(40_000.0 * 2.0 * 1.25, pricing.TestPay(moon, ContractSituation.Orbiting, ContractPrestige.Significant), 6);
        Assert.Equal(40_000.0 * PricingFixtureNumbers.MoonLand, pricing.TestPay(moon, ContractSituation.Landed, ContractPrestige.Trivial), 6);
        // Science: a hop at home pays half the base, the home pad 15 %, a moon's surface its landing's factor.
        Assert.Equal(11_000.0, pricing.SciencePay(home, ScienceScope.Space), 6);
        Assert.Equal(3_300.0, pricing.SciencePay(home, ScienceScope.Surface), 6);
        Assert.Equal(22_000.0 * PricingFixtureNumbers.MoonLand, pricing.SciencePay(moon, ScienceScope.Surface), 6);
        // Flag: the home flag a quarter of the base, a moon's flag its landing's factor (the landing itself is the milestone's).
        Assert.Equal(10_000.0, pricing.FlagPay(home), 6);
        Assert.Equal(40_000.0 * PricingFixtureNumbers.MoonLand, pricing.FlagPay(moon), 6);
        // Satellites: no home multiplier, polar 1.3, a specific orbit 1.4, an extra part 10,000 times the reach.
        Assert.Equal(40_000.0, pricing.SatellitePay(home, "Equatorial", 0), 6);
        Assert.Equal(52_000.0, pricing.SatellitePay(home, "Polar", 0), 6);
        Assert.Equal(40_000.0 * 1.4 * 2.0 + 20_000.0, pricing.SatellitePay(moon, "Specific", 1), 6);
        // Milestones: launch 7,500, space 30,000, home orbit 50,000; at the moon a fly-by 0.7 of the reach, an orbit its reach, a landing 1.5 of its landing factor.
        Assert.Equal(new[] { 7_500.0, 30_000.0, 50_000.0 }, new[] { pricing.MilestonePay("Launch", null), pricing.MilestonePay("Space", null), pricing.MilestonePay("Orbit", null) });
        Assert.Equal(70_000.0, pricing.MilestonePay("Flyby", moon), 6);
        Assert.Equal(100_000.0, pricing.MilestonePay("Orbit", moon), 6);
        Assert.Equal(75_000.0 * PricingFixtureNumbers.MoonLand, pricing.MilestonePay("Land", moon), 6);
    }

    [Fact]
    public void Science_for_more_experiments_a_tour_by_the_place_factors_and_capabilities_by_what_they_take_to_build()
    {
        var pricing = new ContractPricing(Tuning());
        var home = Info("Home", true, null);
        var moon = Info("Moon", false, null, 2.0);
        // Science: 14,000 + 8,000 x R at the place (one result is the base, 22,000, as before).
        Assert.Equal(22_000.0, pricing.SciencePay(moon, ScienceScope.Space) / pricing.Reach(moon), 6);
        Assert.Equal(14_000.0 + 8_000.0 * 3.0, pricing.SciencePay(moon, ScienceScope.Space, 3) / pricing.Reach(moon), 6);
        Assert.Equal(new[] { 1, 2, 3 }, new[] { ContractPrestige.Trivial, ContractPrestige.Significant, ContractPrestige.Exceptional }.Select(ContractPricing.ScienceResults).ToArray());
        // A tour: a landing is the landing's factor (no 2.5 trip factor on top), an orbit the reach, a fly-by 0.7 of it, a hop to space 0.6.
        Assert.Equal(PricingFixtureNumbers.MoonLand, pricing.TourStopFactor(moon, SituationGoal.Landed), 9);
        Assert.Equal(2.0, pricing.TourStopFactor(moon, SituationGoal.Orbit), 9);
        Assert.Equal(1.4, pricing.TourStopFactor(moon, SituationGoal.Flyby), 9);
        Assert.Equal(0.6, pricing.TourStopFactor(home, SituationGoal.Space), 9);
        Assert.Equal(1.0, pricing.TourStopFactor(home, SituationGoal.Orbit), 9);
        // Capabilities: antenna 0.75, docking port 1, power 1.25 of the per-capability price; all three weigh 3, as the flat price did.
        Assert.Equal(3.0, pricing.CapabilityUnits(ContractCapabilities.All), 9);
        Assert.Equal(0.75, pricing.CapabilityUnits(new[] { ContractCapabilities.Antenna }), 9);
        Assert.Equal(60_000.0 + 20_000.0 + 8_000.0 * 1.25, pricing.BuildPay(home, station: true, crew: 2, capabilities: pricing.CapabilityUnits(new[] { ContractCapabilities.Power }), requiredTonnes: 0, partRequests: 0, crewRequests: 0), 6);
        // An expansion's request rows are priced as a new build's: a part 10,000 and a pilot 6,000 more at home.
        Assert.Equal(44_000.0 + 16_000.0, pricing.ExpansionPay(home, true, 2, 0, 0.0, 1, 1), 6);
    }

    [Fact]
    public void A_part_recovery_pays_clearly_above_a_rescue_at_the_same_place_and_a_landed_one_more()
    {
        var pricing = new ContractPricing(Tuning());
        var home = Info("Home", true, null);
        var moon = Info("Moon", false, null, 2.0);
        var rescue = pricing.RescuePay(home, person: true, part: false, onSurface: false);
        var orbitPart = pricing.RescuePay(home, person: false, part: true, onSurface: false);
        Assert.Equal(40_000.0, rescue, 6);
        Assert.Equal(64_000.0, orbitPart, 6); // 1.6 times a rescue: a rendezvous and a grab, no crew gained
        Assert.Equal(48_000.0, pricing.RescuePay(home, person: false, part: true, onSurface: true), 6);
        Assert.Equal(64_000.0 + 20_000.0, pricing.RescuePay(home, person: true, part: true, onSurface: false), 6); // a compound adds half a rescue
        // On a moon's surface the landing and the way home are paid, 1.6 times: far above the rescue in its orbit.
        var landed = pricing.RescuePay(moon, person: false, part: true, onSurface: true);
        Assert.Equal(40_000.0 * 1.6 * pricing.Return(moon), landed, 6);
        Assert.True(landed > 2.0 * pricing.RescuePay(moon, person: true, part: false, onSurface: false));
    }

    [Fact]
    public void A_stations_requirements_are_priced_by_what_lifting_them_costs_times_the_places_factor()
    {
        var pricing = new ContractPricing(Tuning());
        var home = Info("Home", true, null);
        var moon = Info("Moon", false, null, 2.0);
        // An empty home station of 2 seats and one capability: 60,000 + 20,000 + 8,000.
        Assert.Equal(88_000.0, pricing.BuildPay(home, station: true, crew: 2, capabilities: 1, requiredTonnes: 0, partRequests: 0, crewRequests: 0), 6);
        // 5,000 units of fuel and oxidizer are 25 tonnes at 3,000 each: 75,000 more at home, twice that around the moon.
        Assert.Equal(88_000.0 + 75_000.0, pricing.BuildPay(home, true, 2, 1, 25.0, 0, 0), 6);
        Assert.Equal(2.0 * (88_000.0 + 75_000.0 + 10_000.0 + 6_000.0), pricing.BuildPay(moon, true, 2, 1, 25.0, 1, 1), 6);
        // An outpost uses the landing's factor and its own numbers: 75,000 + 12,000 per seat + 10,000 per capability.
        Assert.Equal(PricingFixtureNumbers.MoonLand * (75_000.0 + 24_000.0 + 10_000.0), pricing.BuildPay(moon, station: false, crew: 2, capabilities: 1, requiredTonnes: 0, partRequests: 0, crewRequests: 0), 6);
        // The fuel depot at a far place pays far more than an empty can at home.
        Assert.True(pricing.BuildPay(moon, true, 6, 3, 100.0, 0, 0) > 5.0 * pricing.BuildPay(home, true, 2, 1, 0, 0, 0));
    }

    [Fact]
    public void A_survey_waypoint_pays_by_its_distance_from_the_launch_site()
    {
        var pricing = new ContractPricing(Tuning());
        var home = Info("Home", true, null);
        Assert.Equal(1.0, pricing.SurveyDistanceFactor(5_000.0), 9);
        Assert.Equal(1.0, pricing.SurveyDistanceFactor(30_000.0), 9);
        Assert.Equal(1.5, pricing.SurveyDistanceFactor(165_000.0), 9);
        Assert.Equal(2.0, pricing.SurveyDistanceFactor(900_000.0), 9);
        Assert.Equal(1.5, pricing.SurveyDistanceFactor(null), 9); // another body: no launch site, the mean
        // One near waypoint 45,000; three far ones 20,000 + 3 x 50,000; a precise waypoint is no longer a multiplier.
        Assert.Equal(45_000.0, pricing.SurveyPay(home, new[] { (true, (double?)10_000.0) }), 6);
        Assert.Equal(170_000.0, pricing.SurveyPay(home, new[] { (true, (double?)300_000.0), (false, (double?)300_000.0), (true, (double?)300_000.0) }), 6);
    }

    /// <summary>Survey waypoints by the science still left: exhausted ground is not asked for while a paying band exists; with nothing paying, places fall back to random; a game that cannot say places them at random as before.</summary>
    [Fact]
    public void A_survey_asks_only_for_waypoints_whose_experiment_still_has_science_to_give_and_falls_back_when_nothing_pays()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var book = f.State.Contracts!;
        var world = f.BuildWorld() with { ScienceRemainingAt = (_, _, band, _, _) => band == WaypointBand.Ground ? 0.0 : 5.0 };
        var made = 0;
        for (var salt = 0; salt < 40; salt++)
        {
            var c = f.Engine.Generator.TryMake(book, world, ContractTypes.Survey, new ContractRandom(7, 1, salt), f.Ut, 0.5);
            if (c is null)
                continue;
            made++;
            // Ground waypoints are exhausted, the others pay: nothing is asked of the ground while a band that pays exists.
            Assert.All(c.Parameters, p => Assert.NotEqual(WaypointBand.Ground, p.Band));
        }
        Assert.True(made > 20);

        var none = f.BuildWorld() with { ScienceRemainingAt = (_, _, _, _, _) => 0.0 };
        var fallback = 0;
        for (var salt = 0; salt < 20; salt++)
        {
            if (f.Engine.Generator.TryMake(book, none, ContractTypes.Survey, new ContractRandom(7, 1, salt), f.Ut, 0.5) is not null)
                fallback++;
        }
        Assert.True(fallback > 10);

        var plain = f.BuildWorld();
        Assert.Null(plain.ScienceRemainingFor("x", "Home", WaypointBand.Ground, 0, 0));
        var grounds = 0;
        for (var salt = 0; salt < 40; salt++)
        {
            var c = f.Engine.Generator.TryMake(book, plain, ContractTypes.Survey, new ContractRandom(7, 1, salt), f.Ut, 0.5);
            grounds += c?.Parameters.Count(p => p.Band == WaypointBand.Ground) ?? 0;
        }
        Assert.True(grounds > 0);
    }
}
