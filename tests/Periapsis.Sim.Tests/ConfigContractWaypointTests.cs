// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1415 (slice D of plan 1394): the <c>WaypointGenerator</c> behaviour, the <c>VisitWaypoint</c> parameter and the place a waypoint row gives the map.</summary>
public class ConfigContractWaypointTests
{
    private const string Fixed = @"
CONTRACT_TYPE
{
    name = Visit
    title = Visit the marker
    targetBody = Moon
    rewardFunds = 40000
    DATA
    {
        type = Int32
        pick = 1
    }
    PARAMETER
    {
        name = Group
        type = VesselParameterGroup
        title = Go there
        PARAMETER
        {
            name = Visit
            type = VisitWaypoint
            index = @/pick
            distance = 100
        }
    }
    BEHAVIOUR
    {
        name = WaypointGenerator
        type = WaypointGenerator
        WAYPOINT
        {
            name = First
            icon = report
            latitude = 0
            longitude = 0
        }
        WAYPOINT
        {
            name = Second
            icon = report
            latitude = 10
            longitude = 20
            altitude = 0
        }
        RANDOM_WAYPOINT_NEAR
        {
            name = Near
            icon = report
            nearIndex = 1
            count = 3
            minDistance = 1000
            maxDistance = 5000
        }
        PQS_CITY
        {
            name = Tower
            icon = report
            pqsCity = Tower00
        }
    }
}
";

    private static ConfigContractSet Load(string text)
    {
        var file = ConfigParser.Parse(text).File!;
        return ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", n.Name == "CONTRACT_GROUP")));
    }

    private sealed class Rig
    {
        public ContractFixture F { get; } = new(tune: t => { t.OfferTarget = 6; t.MinimumOffers = 3; });

        public Dictionary<string, (double Lat, double Lon)> Where { get; } = new();

        public ConfigContractSet Set { get; }

        public Rig(string config, bool city = true)
        {
            Set = Load(config);
            F.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => Set);
            F.Engine.ConfigWorldProvider = World;
            _city = city;
        }

        private readonly bool _city;

        public ConfigWorld World()
        {
            var world = ConfigWorld.From(F.BuildWorld());
            world.Bodies = new[] { ContractFixture.Home with { ParentName = "Sun" }, ContractFixture.Moon with { ParentName = "Home" }, ContractFixture.Sun };
            world.VesselLocation = v => Where.TryGetValue(v.Name, out var p) ? new LocationValue(v.Body, p.Lat, p.Lon) : null;
            world.CityLocation = _city ? (body, name) => name == "Tower00" ? new LocationValue(body, -30, 100) : null : null;
            return world;
        }

        public Contract? Offered()
        {
            F.Engine.RefreshOffers(F.Ut, replace: true);
            return F.Engine.Offered.FirstOrDefault(c => c.TypeName == "Visit");
        }
    }

    [Fact]
    public void The_generator_makes_fixed_near_and_city_waypoints_in_order()
    {
        var rig = new Rig(Fixed);
        var evaluator = new ConfigContractEvaluator(rig.Set.Find("Visit")!, rig.Set, rig.World());
        var all = evaluator.AllWaypoints();
        Assert.Equal(new[] { "First", "Second", "Near", "Near", "Near", "Tower" }, all.Select(w => w.Name));
        Assert.Equal((10.0, 20.0), (all[1].Latitude, all[1].Longitude));
        foreach (var near in all.Skip(2).Take(3))
        {
            var metres = ConfigContractEvaluator.GroundDistance(all[1].Latitude, all[1].Longitude, near.Latitude, near.Longitude, ContractFixture.Moon.Radius);
            Assert.InRange(metres, 990.0, 5010.0);
        }
        Assert.Equal((-30.0, 100.0), (all[5].Latitude, all[5].Longitude));

        // The waypoints are made once and survive a save (merged from The_waypoints_are_made_once_and_survive_a_save).
        var offer = rig.Offered()!;
        var first = new ConfigContractEvaluator(rig.Set.Find("Visit")!, rig.Set, rig.World());
        first.ImportMemo(offer.Config!.Values);
        var saved = ContractBook.FromJson(rig.F.Engine.Book.ToJson()).Contracts.First(c => c.Id == offer.Id);
        var second = new ConfigContractEvaluator(rig.Set.Find("Visit")!, rig.Set, rig.World());
        second.ImportMemo(saved.Config!.Values);
        Assert.Equal(first.AllWaypoints(), second.AllWaypoints());
        Assert.Equal(6, second.AllWaypoints().Count);
    }

    [Fact]
    public void A_city_the_game_does_not_know_makes_the_contract_unmakeable()
    {
        Assert.Null(new Rig(Fixed, city: false).Offered());
    }

    [Fact]
    public void The_row_carries_the_place_and_the_parameter_is_met_within_the_distance()
    {
        var rig = new Rig(Fixed);
        var offer = rig.Offered()!;
        var row = offer.Parameters.Single(p => p.TitleKey.Contains("Location: Second", StringComparison.Ordinal));
        Assert.Equal("Moon", row.Body);
        Assert.NotNull(row.Latitude);
        Assert.Equal(100.0, row.RangeMetres);
        Assert.NotNull(ContractArea.Of(offer));
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        var target = offer.Parameters.Single(p => p.TitleKey.Contains("Location", StringComparison.Ordinal));
        var ship = ContractFixture.Obs("Probe", "Moon", ContractSituation.Landed);
        var waypoint = new ConfigContractEvaluator(rig.Set.Find("Visit")!, rig.Set, rig.World());
        waypoint.ImportMemo(offer.Config!.Values);
        var spot = waypoint.AllWaypoints()[1];
        rig.Where["Probe"] = (spot.Latitude + 0.1, spot.Longitude); // about 350 m away
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { ship });
        Assert.Equal(ParameterState.Incomplete, target.State);
        rig.Where["Probe"] = (spot.Latitude + 0.01, spot.Longitude); // about 35 m away
        rig.F.Engine.Observe(rig.F.Ut + 2, new[] { ship });
        Assert.Equal(ContractState.Completed, offer.State);
    }

    [Fact]
    public void A_random_waypoint_off_the_water_retries_and_the_same_seed_gives_the_same_places()
    {
        const string text = "CONTRACT_TYPE\n{\n name = Visit\n title = t\n targetBody = Moon\n BEHAVIOUR\n {\n  name = WaypointGenerator\n  type = WaypointGenerator\n  RANDOM_WAYPOINT\n  {\n   icon = report\n   count = 4\n   waterAllowed = false\n   altitude = 0\n  }\n }\n PARAMETER\n {\n  name = P\n  type = ReturnHome\n }\n}\n";
        var rig = new Rig(text);
        List<WaypointValue> Make(int seed)
        {
            var world = rig.World();
            world.Random = new Random(seed);
            world.TerrainHeight = (body, lat, lon) => lat > 0 ? 500.0 : -100.0; // the southern half is sea
            return new ConfigContractEvaluator(rig.Set.Find("Visit")!, rig.Set, world).AllWaypoints();
        }
        var a = Make(5);
        Assert.Equal(4, a.Count);
        Assert.All(a, w => Assert.True(w.Latitude > 0.0 && w.Altitude == 500.0));
        Assert.Equal(a, Make(5));
        Assert.NotEqual(a, Make(6));
    }

    [Fact]
    public void A_waypoint_in_the_air_is_visited_in_a_straight_line_not_along_the_ground()
    {
        const string text = "CONTRACT_TYPE\n{\n name = Visit\n title = t\n targetBody = Moon\n PARAMETER\n {\n  name = V\n  type = VisitWaypoint\n  distance = 5000\n }\n BEHAVIOUR\n {\n  name = WaypointGenerator\n  type = WaypointGenerator\n  WAYPOINT\n  {\n   icon = report\n   latitude = 0\n   longitude = 0\n   altitude = 20000\n  }\n }\n}\n";
        var rig = new Rig(text);
        var offer = rig.Offered()!;
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        rig.Where["Probe"] = (0.0, 0.0);
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { ContractFixture.Obs("Probe", "Moon", ContractSituation.SubOrbital, altitude: 1000) });
        Assert.Equal(ContractState.Active, offer.State); // right under it but 19 km below
        rig.F.Engine.Observe(rig.F.Ut + 2, new[] { ContractFixture.Obs("Probe", "Moon", ContractSituation.SubOrbital, altitude: 17000) });
        Assert.Equal(ContractState.Completed, offer.State);
    }
}
