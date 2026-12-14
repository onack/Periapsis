// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;
using Periapsis.Sim.Contracts;
using Xunit;
using static Periapsis.Sim.Tests.ContractFixture426;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 426: generation and completion of the survey, station, base and tour contracts on the small catalogue of <see cref="ContractFixture426"/> (round numbers, a plain agency, a day of 100 seconds),
/// with expected amounts worked by hand from those numbers.
/// </summary>
public class Contracts426Tests
{
    private static readonly string[] Reached = { "Launch", "Space", "Orbit:Home" };

    private static ContractFixture426 Fixture(int seed = 7, Action<ContractTuning>? tune = null, params string[] progress) =>
        new ContractFixture426(seed, tune).WithProgress(progress);

    [Fact]
    public void The_fixtures_catalogue_reads_without_problems()
    {
        var f = Fixture();
        Assert.Empty(f.Catalogue.Problems);
        foreach (var type in new[] { ContractTypes.Survey, ContractTypes.Station, ContractTypes.Base, ContractTypes.Tour })
            Assert.NotNull(f.Catalogue.Find(type));
        Assert.Equal(3, f.Catalogue.Find(ContractTypes.Survey)!.RequestsOf("SURVEY_DEFINITION").Count());
        Assert.Equal(3, f.Catalogue.Find(ContractTypes.Station)!.Requests.Count);
        Assert.Equal(2, f.Catalogue.Find(ContractTypes.Survey)!.RequestsOf("SURVEY_DEFINITION").First().Children.Count);
    }

    // ---- survey -----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_survey_at_home_has_dry_land_waypoints_near_the_space_centre_and_pays_by_hand()
    {
        var f = Fixture();
        var c = f.Offer(ContractTypes.Survey);
        Assert.NotNull(c);
        Assert.Equal("Home", c!.Body);
        Assert.Equal(ContractPrestige.Trivial, c.Prestige);
        var n = c.Parameters.Count;
        Assert.Equal(1, n); // trivial: one waypoint
        foreach (var p in c.Parameters)
        {
            Assert.Equal(ParameterKind.SurveyPoint, p.Kind);
            Assert.True(p.Longitude <= -74.5, "waypoints are on land, not in the water east of the coast");
            var distance = ContractEngine.WaypointDistance(p, Obs("x", "Home", ContractSituation.Landed, bodyFixed: At(SiteLatitude, SiteLongitude)));
            Assert.InRange(distance!.Value, 0.0, f.Tuning.SurveyHomeNearbyMetres * 1.05);
            Assert.NotEqual(WaypointBand.High, p.Band); // above the air needs the space milestone
            // Near the space centre only the loose type: the data's range times the band's loose factor (plan 483).
            if (p.Band == WaypointBand.Ground)
                Assert.Equal(f.Engine.Generator.GroundLooseRadius(distance), p.RangeMetres!.Value, 1.0); // plan 589: by distance
            else
                Assert.Equal(5000.0 * f.Tuning.SurveyLooseRadiusFactor[p.Band!.Value], p.RangeMetres);
        }
        // Plan 782: 20,000 + 25,000 per waypoint (all inside 30 km of the launch site: distance factor 1), 30 % at acceptance; 3 science and 9 + 3 reputation per waypoint as the data says.
        var pay = 20_000.0 + 25_000.0 * n;
        Assert.Equal(System.Math.Round(pay * 0.3), c.Rewards.AdvanceFunds, 9);
        Assert.Equal(pay - System.Math.Round(pay * 0.3), c.Rewards.RewardFunds, 9);
        Assert.Equal(3.0 * n, c.Rewards.RewardScience, 9);
        Assert.Equal(9.0 + 3.0 * n, c.Rewards.RewardReputation, 9);
        Assert.Equal(9.0, c.Rewards.FailureReputation, 9);
        Assert.Equal(ContractTextKeys.SurveyTitleOne, c.TitleKey);
    }

    [Fact]
    public void ClearOfTerrain_raises_a_threshold_that_lies_inside_the_ground_and_keeps_one_that_clears_it_plan_814()
    {
        var generator = Fixture().Engine.Generator;
        var margin = Fixture().Tuning.SurveyTerrainMarginMetres;
        Assert.Equal(2_000.0 + margin, generator.ClearOfTerrain(1_500.0, 2_000.0), 1e-9); // "below 1,500 m" over 2,000 m mountains
        Assert.Equal(5_000.0, generator.ClearOfTerrain(5_000.0, 2_000.0), 1e-9);
        Assert.Equal(margin, generator.ClearOfTerrain(500.0, -300.0), 1e-9); // below the datum counts as the datum
        Assert.Equal(2_700.0, generator.ClearOfTerrain(100.0, 1_650.0), 1e-9); // rounded up to 100 m
    }

    [Fact]
    public void A_flying_or_high_waypoint_over_mountains_has_its_threshold_above_the_ground_there_plan_814()
    {
        var f = Fixture(7, null, "Launch", "Space", "Orbit:Home", "Land:Moon", "Orbit:Moon");
        var margin = f.Tuning.SurveyTerrainMarginMetres;
        // The moon's ground is a rugged 12,000 m everywhere, above any threshold the data alone would draw there (10,000 m).
        double? Terrain(string body, double lat, double lon) => body == "Moon" ? 12_000.0 + 500.0 * System.Math.Sin(lat) : 800.0;
        var world = f.BuildWorld() with { TerrainHeightAt = Terrain };
        var checkedAirborne = 0;
        for (var salt = 0; salt < 300; salt++)
        {
            var made = f.Engine.Generator.TryMake(f.State.Contracts!, world, ContractTypes.Survey, new ContractRandom(f.Seed, 1, salt), f.Ut, 0.5);
            if (made is null)
                continue;
            foreach (var p in made.Parameters.Where(x => x.Kind == ParameterKind.SurveyPoint && x.Band != WaypointBand.Ground))
            {
                var ground = Terrain(p.Body!, p.Latitude!.Value, p.Longitude!.Value)!.Value;
                Assert.True(p.BandThreshold!.Value >= ground + margin - 1e-6, $"{p.Body} {p.Band}: threshold {p.BandThreshold} must clear the ground {ground} by {margin}");
                checkedAirborne++;
            }
        }
        Assert.True(checkedAirborne > 5, "denominator: airborne waypoints checked " + checkedAirborne);
    }

    [Fact]
    public void A_harder_survey_has_more_waypoints_and_the_waypoint_rewards_add_up()
    {
        var f = Fixture(7, t => t.SurveyPreciseChance = 0.0, "Launch", "Space", "Orbit:Home", "Flyby:Moon", "Orbit:Moon");
        var c = f.Offer(ContractTypes.Survey, x => x.Prestige == ContractPrestige.Exceptional && x.Body == "Home");
        Assert.NotNull(c);
        Assert.InRange(c!.Parameters.Count, 1, 3);
        Assert.Equal(ContractTextKeys.SurveyTitleMany == c.TitleKey, c.Parameters.Count > 1);
        var n = c.Parameters.Count;
        // Plan 782: each waypoint adds 25,000 times its distance factor (1 within 30 km of the launch site, up to 2 at 300 km); the stars only set the count, they are no multiplier.
        var home = f.BuildWorld().Home!;
        var waypoints = c.Parameters.Select(p => (p.Band == WaypointBand.Ground, ContractGenerator.DistanceFromSite(home, p.Latitude!.Value, p.Longitude!.Value))).ToList();
        var pay = f.Engine.Generator.Pricing.SurveyPay(home, waypoints);
        Assert.True(pay >= 20_000.0 + 25_000.0 * n - 1e-6 && pay <= 20_000.0 + 50_000.0 * n + 1e-6);
        Assert.Equal(System.Math.Round(pay) - System.Math.Round(pay * 0.3), c.Rewards.RewardFunds, 9);
    }

    [Fact]
    public void Surveys_are_gated_by_where_the_player_has_been_and_by_the_parts_the_player_has()
    {
        // Nothing but home: no moon survey. With an orbit of the moon: only waypoints that need no ground, and no pressure readings on a body without air.
        var plain = Fixture();
        for (var salt = 0; salt < 60; salt++)
        {
            var made = plain.Engine.Generator.TryMake(plain.State.Contracts!, plain.BuildWorld(), ContractTypes.Survey, new ContractRandom(7, 1, salt), plain.Ut, 0.5);
            Assert.True(made is null || made.Body == "Home");
        }
        var orbited = Fixture(7, null, "Launch", "Space", "Orbit:Home", "Orbit:Moon");
        var moon = orbited.Offer(ContractTypes.Survey, x => x.Body == "Moon");
        Assert.NotNull(moon);
        Assert.All(moon!.Parameters, p =>
        {
            Assert.NotEqual(WaypointBand.Ground, p.Band);
            Assert.NotEqual("barometerScan", p.ExperimentId);
        });
        // Landed on the moon too: ground waypoints are possible there.
        var landed = Fixture(7, null, "Launch", "Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        Assert.NotNull(landed.Offer(ContractTypes.Survey, x => x.Body == "Moon" && x.Parameters.Any(p => p.Band == WaypointBand.Ground)));
        // A thermometer survey needs the thermometer.
        var without = Fixture();
        without.Unlocked.Remove("thermo");
        for (var salt = 0; salt < 80; salt++)
        {
            var made = without.Engine.Generator.TryMake(without.State.Contracts!, without.BuildWorld(), ContractTypes.Survey, new ContractRandom(7, 1, salt), without.Ut, 0.5);
            Assert.True(made is null || made.Parameters.All(p => p.ExperimentId != "temperatureScan"));
        }
    }

    [Fact]
    public void A_waypoint_completes_only_from_the_experiment_run_inside_its_range_and_band_and_pays_out()
    {
        var f = Fixture(7, t => { t.SurveyPreciseMinDistanceRadiusFraction = 0.0; t.SurveyPreciseChance = 1.0; }); // the precise type: the data's 500 m
        var c = f.Offer(ContractTypes.Survey, x => x.Parameters[0].NeedsEva && x.Parameters[0].Band == WaypointBand.Ground);
        Assert.NotNull(c);
        f.Accept(c!);
        var p = c!.Parameters[0];
        Assert.Equal("evaReport", p.ExperimentId);
        var funds = f.State.Funds;

        // The right place, but not on EVA.
        f.Engine.OnExperiment("evaReport", Obs("Probe", "Home", ContractSituation.Landed, bodyFixed: At(p.Latitude!.Value, p.Longitude!.Value)), f.Ut);
        Assert.Equal(ParameterState.Incomplete, p.State);
        Assert.Contains("EVA", p.Detail);
        // On EVA, but a kilometre away (the range is 500 m): a degree of arc is about 10.5 km on this planet, so go 0.1 degrees.
        f.Engine.OnExperiment("evaReport", Obs("Person", "Home", ContractSituation.Landed, person: true, bodyFixed: At(p.Latitude.Value + 0.1, p.Longitude.Value)), f.Ut);
        Assert.Equal(ParameterState.Incomplete, p.State);
        Assert.Contains("km from the site", p.Detail);
        // Right place, flying: the waypoint is on the ground.
        f.Engine.OnExperiment("evaReport", Obs("Person", "Home", ContractSituation.Flying, 100, person: true, bodyFixed: At(p.Latitude.Value, p.Longitude.Value, 100)), f.Ut);
        Assert.Equal(ParameterState.Incomplete, p.State);
        // Another experiment there does not count.
        f.Engine.OnExperiment("crewReport", Obs("Person", "Home", ContractSituation.Landed, person: true, bodyFixed: At(p.Latitude.Value, p.Longitude.Value)), f.Ut);
        Assert.Equal(ParameterState.Incomplete, p.State);
        Assert.Equal(ContractState.Active, c.State);

        f.Engine.OnExperiment("evaReport", Obs("Person", "Home", ContractSituation.Landed, person: true, bodyFixed: At(p.Latitude.Value + 0.002, p.Longitude.Value)), f.Ut);
        Assert.Equal(ParameterState.Complete, p.State);
        Assert.Equal(ContractState.Completed, c.State);
        Assert.Equal(funds + c.Rewards.RewardFunds, f.State.Funds, 6);
        Assert.Contains(f.Notices, n => n.Kind == ContractNoticeKind.Completed);
    }

    [Fact]
    public void A_high_waypoint_needs_the_altitude_and_a_crew_report_needs_crew()
    {
        var f = Fixture(7, null, "Launch", "Space", "Orbit:Home");
        var c = f.Offer(ContractTypes.Survey, x => x.Parameters.All(p => p.NeedsCrew && p.Band == WaypointBand.High));
        Assert.NotNull(c);
        f.Accept(c!);
        var p = c!.Parameters[0];
        var above = p.BandThreshold!.Value + 1000.0;
        f.Engine.OnExperiment("crewReport", Obs("Low", "Home", ContractSituation.Flying, p.BandThreshold.Value - 500.0, bodyFixed: At(p.Latitude!.Value, p.Longitude!.Value, p.BandThreshold.Value - 500.0), crew: new[] { "Pilot" }), f.Ut);
        Assert.Equal(ParameterState.Incomplete, p.State);
        f.Engine.OnExperiment("crewReport", Obs("Empty", "Home", ContractSituation.Orbiting, above, bodyFixed: At(p.Latitude.Value, p.Longitude.Value, above)), f.Ut);
        Assert.Equal(ParameterState.Incomplete, p.State);
        Assert.Contains("crew", p.Detail);
        f.Engine.OnExperiment("crewReport", Obs("Crewed", "Home", ContractSituation.Orbiting, above, bodyFixed: At(p.Latitude.Value, p.Longitude.Value, above), crew: new[] { "Pilot" }), f.Ut);
        Assert.Equal(ParameterState.Complete, p.State);
    }

    // ---- station and base -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_station_needs_an_orbit_and_a_base_a_landing_before_it_is_offered()
    {
        var f = Fixture();
        Assert.Null(f.Offer(ContractTypes.Station));
        Assert.Null(f.Offer(ContractTypes.Base)); // nothing of this size before a first orbit
        // Plan 636: an outpost is never on the home body.
        var orbited = Fixture(7, null, "Launch", "Space", "Orbit:Home");
        Assert.NotNull(orbited.Offer(ContractTypes.Station));
        Assert.Null(orbited.Offer(ContractTypes.Base, c => c.Body == "Home"));
        Assert.Null(orbited.Offer(ContractTypes.Station, c => c.Body == "Moon"));
        Assert.Null(orbited.Offer(ContractTypes.Base, c => c.Body == "Moon"));
        // An outpost on the moon needs a landing there; a station only an orbit.
        var landed = Fixture(7, null, "Launch", "Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        Assert.NotNull(landed.Offer(ContractTypes.Base, c => c.Body == "Moon"));
        Assert.NotNull(landed.Offer(ContractTypes.Station, c => c.Body == "Moon"));
    }

    [Fact]
    public void A_station_asks_for_crew_and_capabilities_by_prestige_and_pays_by_hand()
    {
        var f = Fixture(7, t => t.BuildRequestChance = 0.0, Reached);
        foreach (var prestige in new[] { ContractPrestige.Trivial, ContractPrestige.Significant })
        {
            var c = f.Offer(ContractTypes.Station, x => x.Prestige == prestige);
            Assert.NotNull(c);
            c!.State = ContractState.Withdrawn; // so the next one is not a duplicate
            var build = Assert.Single(c.Parameters);
            Assert.Equal(ParameterKind.BuildVessel, build.Kind);
            Assert.Equal("Station", build.VesselType);
            Assert.Equal(SituationGoal.Orbit, build.Goal);
            Assert.Equal(f.Tuning.BuildCrew[prestige], build.Count);
            Assert.Equal(f.Tuning.BuildCapabilities[prestige], build.Capabilities.Count);
            Assert.Equal(ContractTextKeys.StationTitle, c.TitleKey);
            // Plan 782: a base, a share per crew seat and per capability (home orbit: place factor 1); the stars set the seats and capabilities, no multiplier.
            // Plan 789: each capability counts by its weight (antenna 0.75, docking port 1, power 1.25).
            var pay = 60_000.0 + 10_000.0 * f.Tuning.BuildCrew[prestige] + 8_000.0 * build.Capabilities.Sum(f.Tuning.CapabilityWeight);
            Assert.Equal(System.Math.Round(pay * 0.3), c.Rewards.AdvanceFunds, 9);
            Assert.Equal(pay - System.Math.Round(pay * 0.3), c.Rewards.RewardFunds, 9);
            Assert.Equal(System.Math.Round(18.0 * f.Tuning.PrestigeReputation[prestige]), c.Rewards.RewardReputation, 9);
        }
    }

    [Fact]
    public void A_station_is_met_by_one_new_vessel_of_the_type_with_the_seats_and_the_capabilities()
    {
        var f = Fixture(7, t => t.BuildRequestChance = 0.0, Reached);
        var c = f.Offer(ContractTypes.Station, x => x.Prestige == ContractPrestige.Trivial);
        Assert.NotNull(c);
        var build = c!.Parameters[0];
        var capabilities = build.Capabilities.ToArray();
        // An old station already in orbit does not count.
        var old = Obs("Old", "Home", ContractSituation.Orbiting, 200_000, "Station", 6, ContractCapabilities.All);
        f.Accept(c, new[] { old });
        var funds = f.State.Funds;
        var tooSmall = Obs("New", "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count!.Value - 1, capabilities);
        var wrongType = Obs("New", "Home", ContractSituation.Orbiting, 200_000, "Ship", build.Count.Value, capabilities);
        var bare = Obs("New", "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count.Value, Array.Empty<string>());
        var landed = Obs("New", "Home", ContractSituation.Landed, 0, "Station", build.Count.Value, capabilities);
        var elsewhere = Obs("New", "Moon", ContractSituation.Orbiting, 200_000, "Station", build.Count.Value, capabilities);
        foreach (var v in new[] { old, tooSmall, wrongType, bare, landed, elsewhere })
        {
            f.Engine.Observe(f.Ut, new[] { v });
            Assert.Equal(ContractState.Active, c.State);
        }
        f.Engine.Observe(f.Ut, new[] { tooSmall });
        Assert.Contains("seats", build.Detail ?? "");
        var good = Obs("New", "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count.Value, capabilities);
        f.Engine.Observe(f.Ut, new[] { old, good });
        Assert.Equal(ContractState.Completed, c.State);
        Assert.Equal(funds + c.Rewards.RewardFunds, f.State.Funds, 6);
    }

    [Fact]
    public void An_outpost_is_landed_and_of_the_base_type()
    {
        var f = Fixture(7, t => t.BuildRequestChance = 0.0, "Launch", "Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        var c = f.Offer(ContractTypes.Base, x => x.Prestige == ContractPrestige.Trivial && x.Body == "Moon");
        Assert.NotNull(c);
        var build = c!.Parameters[0];
        Assert.Equal("Base", build.VesselType);
        Assert.Equal(SituationGoal.Landed, build.Goal);
        Assert.Equal(ContractTextKeys.BaseTitle, c.TitleKey);
        f.Accept(c);
        var orbiting = Obs("Base One", "Moon", ContractSituation.Orbiting, 200_000, "Base", 6, ContractCapabilities.All);
        f.Engine.Observe(f.Ut, new[] { orbiting });
        Assert.Equal(ContractState.Active, c.State);
        var good = Obs("Base One", "Moon", ContractSituation.Landed, 80, "Base", build.Count!.Value, build.Capabilities.ToArray());
        f.Engine.Observe(f.Ut, new[] { good });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void A_station_request_is_a_part_a_resource_or_a_crew_row_and_scales_the_reward()
    {
        var f = Fixture(7, t => t.BuildRequestChance = 1.0, Reached);
        var kinds = new HashSet<ParameterKind>();
        for (var salt = 0; salt < 120; salt++)
        {
            var made = f.Engine.Generator.TryMake(f.State.Contracts!, f.BuildWorld(), ContractTypes.Station, new ContractRandom(7, 1, salt), f.Ut, 0.5);
            Assert.NotNull(made);
            Assert.Equal(made.Parameters[1].ResourceName == "LiquidFuel" ? 3 : 2, made.Parameters.Count);
            var request = made.Parameters[1];
            kinds.Add(request.Kind);
            switch (request.Kind)
            {
                case ParameterKind.HasPart:
                    Assert.Equal("cupola", request.PartName);
                    break;
                case ParameterKind.HasResource:
                    Assert.Equal("LiquidFuel", request.ResourceName);
                    var total = made.Prestige switch { ContractPrestige.Trivial => 2000.0, ContractPrestige.Significant => 4000.0, _ => 6000.0 };
                    Assert.Equal(System.Math.Round(total * 0.45), request.Amount);
                    Assert.Equal("Oxidizer", made.Parameters[2].ResourceName);
                    Assert.Equal(System.Math.Round(total * 0.55), made.Parameters[2].Amount);
                    break;
                case ParameterKind.HasCrewTrait:
                    Assert.Equal("Pilot", request.Trait);
                    Assert.Equal(1, request.Count);
                    break;
                default:
                    Assert.Fail("unexpected request kind " + request.Kind);
                    break;
            }
            // Plan 782: the requirement is priced as what it costs to lift (a part 10,000, a pilot 6,000, stored fuel 3,000 a tonne at 5 kg a unit), not by the row's funds multiplier.
            var extra = request.Kind switch
            {
                ParameterKind.HasPart => 10_000.0,
                ParameterKind.HasCrewTrait => 6_000.0,
                _ => (made.Parameters[1].Amount!.Value + made.Parameters[2].Amount!.Value) * 0.005 * 3_000.0,
            };
            var pay = 60_000.0 + 10_000.0 * f.Tuning.BuildCrew[made.Prestige] + 8_000.0 * made.Parameters[0].Capabilities.Sum(f.Tuning.CapabilityWeight) + extra;
            Assert.Equal(System.Math.Round(pay) - System.Math.Round(pay * 0.3), made.Rewards.RewardFunds, 9);
            Assert.Equal(System.Math.Round(18.0 * f.Tuning.PrestigeReputation[made.Prestige]), made.Rewards.RewardReputation, 9);
        }
        Assert.Equal(3, kinds.Count);
    }

    [Fact]
    public void A_request_row_whose_part_the_player_lacks_is_not_asked_for()
    {
        var f = Fixture(7, t => t.BuildRequestChance = 1.0, Reached);
        f.Unlocked.Remove("cupola");
        f.Unlocked.Remove("tank");
        for (var salt = 0; salt < 60; salt++)
        {
            var made = f.Engine.Generator.TryMake(f.State.Contracts!, f.BuildWorld(), ContractTypes.Station, new ContractRandom(7, 1, salt), f.Ut, 0.5);
            Assert.NotNull(made);
            // Only the crew row (a command module is always there) is left.
            Assert.All(made!.Parameters.Skip(1), p => Assert.Equal(ParameterKind.HasCrewTrait, p.Kind));
        }
    }

    /// <summary>A station's request row (a resource, a crew trait or a part) is met only by that thing aboard the same station: the fuel of another vessel does not help, liquid fuel alone is not enough (plan 752), a person of the trait and the part on the station are.</summary>
    [Fact]
    public void A_station_request_is_met_only_by_its_resource_crew_or_part_aboard_the_same_station()
    {
        {
            var f = Fixture(7, t => t.BuildRequestChance = 1.0, Reached);
            var c = f.Offer(ContractTypes.Station, x => x.Prestige == ContractPrestige.Trivial && x.Parameters[1].Kind == ParameterKind.HasResource);
            Assert.NotNull(c);
            f.Accept(c!);
            var build = c!.Parameters[0];
            var capabilities = build.Capabilities.ToArray();
            VesselObservation Station(double fuel, double oxidizer = 1100.0, string name = "Alpha") =>
                Obs(name, "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count!.Value, capabilities, resources: new Dictionary<string, double> { ["LiquidFuel"] = fuel, ["Oxidizer"] = oxidizer });
            f.Engine.Observe(f.Ut, new[] { Station(899.0) });
            Assert.Equal(ContractState.Active, c.State);
            // The fuel on another vessel does not help.
            f.Engine.Observe(f.Ut, new[] { Station(0.0), Obs("Tanker", "Home", ContractSituation.Orbiting, 200_000, resources: new Dictionary<string, double> { ["LiquidFuel"] = 9000.0 }) });
            Assert.Equal(ContractState.Active, c.State);
            f.Engine.Observe(f.Ut, new[] { Station(900.0, 0.0) });
            Assert.Equal(ContractState.Active, c.State); // liquid fuel alone is not enough (plan 752)
            f.Engine.Observe(f.Ut, new[] { Station(900.0, 1099.0) });
            Assert.Equal(ContractState.Active, c.State);
            f.Engine.Observe(f.Ut, new[] { Station(900.0, 1100.0) });
            Assert.Equal(ContractState.Completed, c.State);
            Assert.All(c.Parameters, p => Assert.Equal(ParameterState.Complete, p.State));
        }

        {
            var f = Fixture(7, t => t.BuildRequestChance = 1.0, Reached);
            var c = f.Offer(ContractTypes.Station, x => x.Prestige == ContractPrestige.Trivial && x.Parameters[1].Kind == ParameterKind.HasCrewTrait);
            Assert.NotNull(c);
            f.Accept(c!);
            var build = c!.Parameters[0];
            var capabilities = build.Capabilities.ToArray();
            f.Engine.Observe(f.Ut, new[] { Obs("Alpha", "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count!.Value, capabilities, crew: new[] { "A" }, traits: new[] { "Engineer" }) });
            Assert.Equal(ContractState.Active, c.State);
            f.Engine.Observe(f.Ut, new[] { Obs("Alpha", "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count.Value, capabilities, crew: new[] { "A", "B" }, traits: new[] { "Engineer", "Pilot" }) });
            Assert.Equal(ContractState.Completed, c.State);
        }

        {
            var f = Fixture(7, t => t.BuildRequestChance = 1.0, Reached);
            var c = f.Offer(ContractTypes.Station, x => x.Prestige == ContractPrestige.Trivial && x.Parameters[1].Kind == ParameterKind.HasPart);
            Assert.NotNull(c);
            f.Accept(c!);
            var build = c!.Parameters[0];
            var capabilities = build.Capabilities.ToArray();
            f.Engine.Observe(f.Ut, new[] { Obs("Alpha", "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count!.Value, capabilities) });
            Assert.Equal(ContractState.Active, c.State);
            f.Engine.Observe(f.Ut, new[] { Obs("Alpha", "Home", ContractSituation.Orbiting, 200_000, "Station", build.Count.Value, capabilities, parts: new[] { new PartRef("p1", "cupola") }) });
            Assert.Equal(ContractState.Completed, c.State);
        }
    }

    // ---- tour -------------------------------------------------------------------------------------------------------------------------

    private static Contract EasyTour(ContractFixture426 f)
    {
        var c = f.Offer(ContractTypes.Tour, x => x.Prestige == ContractPrestige.Trivial);
        Assert.NotNull(c);
        return c!;
    }

    [Fact]
    public void A_tour_needs_a_place_to_visit_and_a_way_to_name_tourists()
    {
        Assert.Null(Fixture().Offer(ContractTypes.Tour)); // nowhere reached yet
        var named = Fixture(7, null, Reached);
        named.CanName = false;
        Assert.Null(named.Offer(ContractTypes.Tour));
        Assert.NotNull(Fixture(7, null, Reached).Offer(ContractTypes.Tour));
    }

    [Fact]
    public void An_easy_tour_visits_one_place_and_comes_home_and_pays_the_fare_by_hand()
    {
        var f = Fixture(7, null, Reached);
        var c = EasyTour(f);
        Assert.Equal(f.Tuning.TourTourists[ContractPrestige.Trivial], c.Parameters.Last().People.Count);
        var visits = c.Parameters.Where(p => p.Kind == ParameterKind.ReachSituation).ToList();
        Assert.Equal(f.Tuning.TourDestinations[ContractPrestige.Trivial], visits.Count);
        Assert.Equal(ParameterKind.ReturnPeople, c.Parameters.Last().Kind);
        Assert.All(visits, v => Assert.Equal(c.Parameters.Last().People, v.People));
        // Plan 748 (our own design): a one-tourist home orbit pays 16,000 (10,000 + 6,000 x 1, orbit 1.0, home 1); no advance; 20 reputation.
        Assert.Equal(0.0, c.Rewards.AdvanceFunds, 9);
        Assert.Equal(16_000.0, c.Rewards.RewardFunds, 9);
        Assert.Equal(20.0, c.Rewards.RewardReputation, 9);
        Assert.Equal(10.0, c.Rewards.FailureReputation, 9);
        Assert.Equal(ContractTextKeys.TourTitle, c.TitleKey);
    }

    [Fact]
    public void Accepting_a_tour_puts_the_tourists_in_the_roster_and_finishing_it_takes_them_out()
    {
        var f = Fixture(7, null, Reached);
        var c = EasyTour(f);
        var people = c.Parameters.Last().People.ToList();
        f.Accept(c);
        Assert.Equal(people, f.TestHost.Added);
        Assert.Equal(people, c.SpawnedPeople);
        var visit = c.Parameters.First(p => p.Kind == ParameterKind.ReachSituation);
        var funds = f.State.Funds;

        // Coming home before the visit does nothing.
        f.Engine.OnRecovered(people, "Capsule", f.Ut);
        Assert.Equal(ContractState.Active, c.State);
        // A vessel in the orbit without the tourists does not make the visit.
        f.Engine.Observe(f.Ut, new[] { Obs("Alone", "Home", ContractSituation.Orbiting, 200_000, crew: new[] { "Somebody" }) });
        Assert.Equal(ParameterState.Incomplete, visit.State);
        // With them aboard it does.
        f.Engine.Observe(f.Ut, new[] { Obs("Tour", "Home", ContractSituation.Orbiting, 200_000, crew: people.Append("Somebody").ToArray()) });
        Assert.Equal(ParameterState.Complete, visit.State);
        Assert.Equal(ContractState.Active, c.State);
        // Only some of them coming home is not enough; all of them is.
        if (people.Count > 1)
        {
            f.Engine.OnRecovered(people.Take(1).ToList(), "Capsule", f.Ut);
            Assert.Equal(ContractState.Active, c.State);
        }
        f.Engine.OnRecovered(people, "Capsule", f.Ut);
        Assert.Equal(ContractState.Completed, c.State);
        Assert.Equal(funds + c.Rewards.RewardFunds, f.State.Funds, 6);
        Assert.Equal(people, f.TestHost.Removed);
        Assert.Empty(c.SpawnedPeople);
    }

    [Fact]
    public void A_lost_tourist_fails_the_tour_and_cancelling_it_takes_them_out_too()
    {
        var f = Fixture(7, null, Reached);
        var c = EasyTour(f);
        var people = c.Parameters.Last().People.ToList();
        f.Accept(c);
        var reputation = f.State.Reputation;
        f.Engine.OnPersonLost(new[] { people[0] }, f.Ut);
        Assert.Equal(ContractState.Failed, c.State);
        Assert.True(f.State.Reputation < reputation);
        Assert.Contains(people[0], f.TestHost.Removed);

        var g = Fixture(8, null, Reached);
        var d = EasyTour(g);
        g.Accept(d);
        Assert.Null(g.Engine.Cancel(d.Id, g.Ut));
        Assert.Equal(d.Parameters.Last().People, g.TestHost.Removed);
    }

    [Fact]
    public void A_tour_cannot_be_accepted_where_tourists_cannot_join_the_roster()
    {
        var f = Fixture(7, null, Reached);
        var c = EasyTour(f);
        f.TestHost.Succeeds = false;
        Assert.NotNull(f.Engine.Accept(c.Id, f.Ut, Array.Empty<VesselObservation>()));
        Assert.Equal(ContractState.Offered, c.State);
        Assert.Empty(f.TestHost.Added);
    }

    // ---- save and texts ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_new_parameters_survive_the_save()
    {
        var f = Fixture(7, t => t.BuildRequestChance = 1.0, Reached);
        var survey = f.Offer(ContractTypes.Survey);
        var station = f.Offer(ContractTypes.Station);
        var tour = f.Offer(ContractTypes.Tour);
        Assert.NotNull(survey);
        Assert.NotNull(station);
        Assert.NotNull(tour);
        f.Accept(tour!);
        var again = ContractBook.FromJson(f.State.Contracts!.ToJson());
        Assert.Equal(f.State.Contracts!.ToJson(), again.ToJson());
        var s = again.Find(survey!.Id)!.Parameters[0];
        Assert.Equal(survey.Parameters[0].Latitude, s.Latitude);
        Assert.Equal(survey.Parameters[0].Band, s.Band);
        Assert.Equal(survey.Parameters[0].ExperimentId, s.ExperimentId);
        Assert.Equal(station!.Parameters[0].Capabilities, again.Find(station.Id)!.Parameters[0].Capabilities);
        Assert.Equal(tour!.SpawnedPeople, again.Find(tour.Id)!.SpawnedPeople);
        Assert.Equal(tour.Parameters.Last().People, again.Find(tour.Id)!.Parameters.Last().People);
    }

    private const string DictionaryText = """
        Localization
        {
            en-us
            {
                #autoLOC_1 = Ferry <<n:1[/%d]>> <<n:1[a VIP/tourists]>> safely to <<o:2>> <<n:3[destination/destinations/destinations]>><<n:4[./ and back./ and back.]>>
                #autoLOC_2 = Have <<a:1>> on the <<2>>
                #autoLOC_3 = Build a new orbital station
                #autoLOC_4 = around <<1>>.
                #autoLOC_5 = these<<1>> <<2>>
                #autoLOC_6 = observational
                #autoLOC_7 = <<n:1[The VIP/The VIP/A tourist]>> has been lost
            }
        }
        """;

    [Fact]
    public void The_installs_plural_and_article_tags_and_two_key_titles_render()
    {
        var t = new ContractTexts(LocalizationDictionary.Load(DictionaryText));
        Assert.Equal("Ferry a VIP safely to their destination.", t.Render("#autoLOC_1", new[] { "1", "x", "1", "1" }));
        Assert.Equal("Ferry 3 tourists safely to their destinations and back.", t.Render("#autoLOC_1", new[] { "3", "x", "2", "2" }));
        Assert.Equal("Ferry 2 tourists safely to their destinations.", t.Render("#autoLOC_1", new[] { "2", "x", "2", "1" }));
        Assert.Equal("Ferry a VIP safely to their destination.", t.Render("#autoLOC_1", new[] { "1", "x", "1", "1" }));
        Assert.Equal("Have a Pilot on the station", t.Render("#autoLOC_2", new[] { "Pilot", "station" }));
        Assert.Equal("Have an Engineer on the station", t.Render("#autoLOC_2", new[] { "Engineer", "station" }));
        Assert.Equal("Build a new orbital station around Mun.", t.Render("#autoLOC_3+#autoLOC_4", new[] { "Mun" }));
        Assert.Equal("these observational reports", t.Render("#autoLOC_5", new[] { " #autoLOC_6", "reports" }));
        Assert.Equal("A tourist has been lost", t.Render("#autoLOC_7", new[] { "3" }));
    }

    [Fact]
    public void The_capabilities_phrase_names_the_installs_join_keys()
    {
        Assert.Equal("@" + ContractTextKeys.JoinOne + "|" + ContractTextKeys.CapabilityAntenna, ContractGenerator.CapabilitiesPhrase(new[] { ContractCapabilities.Antenna }));
        Assert.Equal("@" + ContractTextKeys.JoinTwo + "|" + ContractTextKeys.CapabilityAntenna + "," + ContractTextKeys.CapabilityPower, ContractGenerator.CapabilitiesPhrase(new[] { ContractCapabilities.Antenna, ContractCapabilities.Power }));
        Assert.StartsWith("@" + ContractTextKeys.JoinThree + "|", ContractGenerator.CapabilitiesPhrase(ContractCapabilities.All));
    }
}

