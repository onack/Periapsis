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

/// <summary>
/// Plan 1399: Contract Configurator contracts played through the contract engine: offered when their requirements hold, accepted, evaluated against the vessels, completed and paid; the tree's state and the data store
/// survive a save. Small invented configs on the plan 421 fixture's world (a home planet, a moon, a sun); the real packs are in <c>ConfigContractRuntimeCorpusTests</c>.
/// </summary>
public class ConfigContractRuntimeTests
{
    private const string Relay = @"
CONTRACT_GROUP
{
    name = Relays
    agent = Test Agency
}

CONTRACT_TYPE
{
    name = RelayMoon
    group = Relays
    title = Place a relay around @/targetBody1
    synopsis = Put an uncrewed relay in orbit around @/targetBody1.
    completedMessage = The relay is in place.
    targetBody = @/targetBody1
    maxSimultaneous = 1
    rewardFunds = 10000.0
    rewardReputation = 15
    advanceFunds = 2000.0
    failureFunds = 500.0
    DATA
    {
        type = CelestialBody
        targetBody1 = HomeWorld().Children().Random()
    }
    DATA
    {
        type = double
        minPower = 5000000
    }
    REQUIREMENT
    {
        name = ReachSpace
        type = ReachSpace
    }
    PARAMETER
    {
        name = NewVessel
        type = NewVessel
    }
    PARAMETER
    {
        name = Orbit
        type = Orbit
        targetBody = @/targetBody1
        maxApA = 1100000
    }
    PARAMETER
    {
        name = HasCrew
        type = HasCrew
        minCrew = 0
        maxCrew = 0
    }
    PARAMETER
    {
        name = HasAntenna
        type = HasAntenna
        minAntennaPower = @/minPower
        antennaType = RELAY
    }
    BEHAVIOUR
    {
        name = Count
        type = Expression
        CONTRACT_COMPLETED_SUCCESS
        {
            RelayCount = RelayCount + 1
        }
    }
}

CONTRACT_TYPE
{
    name = SecondRelay
    group = Relays
    title = Needs one relay first
    targetBody = Moon
    rewardFunds = 100
    REQUIREMENT
    {
        name = Count
        type = Expression
        expression = RelayCount > 0
    }
    PARAMETER
    {
        name = HasCrew
        type = HasCrew
        minCrew = 1
    }
}

CONTRACT_TYPE
{
    name = TourOfTheMoon
    title = Fly to the moon and back
    targetBody = Moon
    rewardFunds = 3000
    PARAMETER
    {
        name = Group
        type = VesselParameterGroup
        PARAMETER
        {
            name = All
            type = All
            PARAMETER
            {
                name = Fly
                type = ReachState
                targetBody = Home
                situation = FLYING
            }
            PARAMETER
            {
                name = Land
                type = ReachState
                targetBody = Moon
                situation = LANDED
                disableOnStateChange = true
            }
        }
        PARAMETER
        {
            name = Home
            type = ReturnHome
            completeInSequence = true
        }
    }
}
";

    private static ConfigContractSet Load(string text)
    {
        var file = ConfigParser.Parse(text).File!;
        return ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", n.Name == "CONTRACT_GROUP")));
    }

    private static VesselObservation Ship(string key, string body, ContractSituation situation, double altitude = 0, double? ap = null, double? pe = null, int crew = 0, params string[] capabilities) =>
        new(key, body, situation, altitude, 0, 0, ap, pe, situation == ContractSituation.Orbiting ? 5.0 : null, false,
            Enumerable.Range(0, crew).Select(i => "Kerbal" + i).ToList(), Array.Empty<PartRef>(), Array.Empty<PartRef>(), "Ship", crew, Enumerable.Repeat("Pilot", crew).ToList(), null, capabilities, null, null, Pid: key);

    private static ContractFixture Fixture(string config, params string[] progress)
    {
        var fixture = new ContractFixture(tune: t => { t.OfferTarget = 6; t.MinimumOffers = 3; }).WithProgress(progress);
        var set = Load(config);
        fixture.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => set);
        fixture.Engine.ConfigWorldProvider = () =>
        {
            var world = ConfigWorld.From(fixture.BuildWorld());
            world.Bodies = new[] { ContractFixture.Home with { ParentName = "Sun" }, ContractFixture.Moon with { ParentName = "Home" }, ContractFixture.Sun };
            world.AntennaPower = (v, kind) => v.Can("antenna") ? 6_000_000 : 0;
            return world;
        };
        return fixture;
    }

    private static Contract? Offered(ContractFixture f, string type)
    {
        f.Engine.RefreshOffers(f.Ut, replace: true);
        return f.Engine.Offered.FirstOrDefault(c => c.TypeName == type);
    }

    [Fact]
    public void A_contract_whose_requirement_is_not_met_is_not_offered_and_one_whose_is_met_is()
    {
        Assert.Null(Offered(Fixture(Relay), "RelayMoon"));
        var f = Fixture(Relay, "Space");
        var offer = Offered(f, "RelayMoon");
        Assert.NotNull(offer);
        Assert.Equal("Moon", offer!.Body);
        Assert.Equal("=Place a relay around Moon", offer.TitleKey);
        Assert.Equal(15, offer.Rewards.RewardReputation);
        Assert.Equal(10000.0, offer.Rewards.RewardFunds);
        // one row per visible node, in the order of the tree
        Assert.Equal(new[] { ParameterKind.Configured, ParameterKind.Configured, ParameterKind.Configured, ParameterKind.Configured }, offer.Parameters.Select(p => p.Kind));
        Assert.Contains("Launch a new vessel", offer.Parameters[0].TitleKey);
        Assert.Contains("Crew: Unmanned", offer.Parameters[2].TitleKey);

        // A unique value keeps a second copy away (merged from Max_simultaneous_and_the_unique_value_keep_a_second_copy_away).
        f.Engine.RefreshOffers(f.Ut + 1, replace: false);
        Assert.Single(f.Engine.Offered, c => c.TypeName == "RelayMoon");
    }

    [Fact]
    public void An_accepted_relay_contract_is_completed_by_a_new_vessel_that_meets_every_parameter_and_pays()
    {
        var f = Fixture(Relay, "Space");
        var offer = Offered(f, "RelayMoon")!;
        var old = Ship("old", "Home", ContractSituation.Orbiting, 100000, 120000, 90000, 0, "antenna");
        Assert.Null(f.Engine.Accept(offer.Id, f.Ut, new[] { old }));
        var fundsBefore = f.State.Funds;
        // the vessel that was there before does not count, even when it meets the rest
        f.Engine.Observe(f.Ut + 1, new[] { Ship("old", "Moon", ContractSituation.Orbiting, 300000, 400000, 300000, 0, "antenna") });
        Assert.Equal(ContractState.Active, offer.State);
        // a new one without an antenna meets all but one
        f.Engine.Observe(f.Ut + 2, new[] { Ship("new", "Moon", ContractSituation.Orbiting, 300000, 400000, 300000, 0) });
        Assert.Equal(ContractState.Active, offer.State);
        Assert.Equal(3, offer.Parameters.Count(p => p.State == ParameterState.Complete));
        f.Engine.Observe(f.Ut + 3, new[] { Ship("new", "Moon", ContractSituation.Orbiting, 300000, 400000, 300000, 0, "antenna") });
        Assert.Equal(ContractState.Completed, offer.State);
        Assert.All(offer.Parameters, p => Assert.Equal(ParameterState.Complete, p.State));
        Assert.True(f.State.Funds > fundsBefore);
        Assert.Contains(f.Notices, n => n.Kind == ContractNoticeKind.Completed && n.Contract == offer);
        // the Expression behaviour wrote the data store, and the second contract's requirement reads it
        Assert.NotNull(f.Engine.Book.Store["RelayCount"]);
        f.Engine.RefreshOffers(f.Ut + 5, replace: true);
        Assert.Contains(f.Engine.Offered, c => c.TypeName == "SecondRelay");
    }

    [Fact]
    public void A_vessel_group_keeps_what_its_children_reached_and_a_sequence_child_waits_for_the_ones_above_it()
    {
        var f = Fixture(Relay);
        var offer = Offered(f, "TourOfTheMoon")!;
        Assert.NotNull(offer);
        Assert.Null(f.Engine.Accept(offer.Id, f.Ut, Array.Empty<VesselObservation>()));
        // back on the ground at home first: the return waits for the rest
        f.Engine.Observe(f.Ut + 1, new[] { Ship("a", "Home", ContractSituation.Landed) });
        Assert.Equal(ContractState.Active, offer.State);
        f.Engine.Observe(f.Ut + 2, new[] { Ship("a", "Home", ContractSituation.Flying, 3000) });
        f.Engine.Observe(f.Ut + 3, new[] { Ship("a", "Moon", ContractSituation.Landed, 100) });
        Assert.Equal(ContractState.Active, offer.State);
        // the flight at home is no longer true, but the vessel group's children are met by the same vessel once each (the ones inside a group keep their result)
        f.Engine.Observe(f.Ut + 4, new[] { Ship("a", "Home", ContractSituation.Landed) });
        Assert.Equal(ContractState.Completed, offer.State);

        // Another vessel does not finish what the first started (merged from Another_vessel_does_not_finish_what_the_first_started).
        var g = Fixture(Relay);
        var other = Offered(g, "TourOfTheMoon")!;
        g.Engine.Accept(other.Id, g.Ut, Array.Empty<VesselObservation>());
        g.Engine.Observe(g.Ut + 1, new[] { Ship("a", "Home", ContractSituation.Flying, 3000) });
        g.Engine.Observe(g.Ut + 2, new[] { Ship("a", "Moon", ContractSituation.Landed, 100), Ship("b", "Home", ContractSituation.Landed) });
        Assert.Equal(ContractState.Active, other.State);
        g.Engine.Observe(g.Ut + 3, new[] { Ship("a", "Moon", ContractSituation.Landed, 100), Ship("b", "Home", ContractSituation.Landed) });
        Assert.Equal(ContractState.Active, other.State);
    }

    [Fact]
    public void The_state_of_the_tree_survives_a_save_and_a_load()
    {
        var f = Fixture(Relay);
        var offer = Offered(f, "TourOfTheMoon")!;
        f.Engine.Accept(offer.Id, f.Ut, Array.Empty<VesselObservation>());
        f.Engine.Observe(f.Ut + 1, new[] { Ship("a", "Home", ContractSituation.Flying, 3000) });
        f.Engine.Observe(f.Ut + 2, new[] { Ship("a", "Moon", ContractSituation.Landed, 100) });
        var json = f.Engine.Book.ToJson();
        f.Engine.Book.CopyFrom(ContractBook.FromJson(json));
        var back = f.Engine.Book.Find(offer.Id)!;
        Assert.Equal(ContractState.Active, back.State);
        Assert.Equal(offer.Config!.Nodes.Count, back.Config!.Nodes.Count);
        f.Engine.Observe(f.Ut + 3, new[] { Ship("a", "Home", ContractSituation.Landed) });
        Assert.Equal(ContractState.Completed, back.State);
    }

    [Fact]
    public void The_values_chosen_at_the_offer_are_fixed_for_the_contracts_life()
    {
        var f = Fixture(Relay, "Space");
        var offer = Offered(f, "RelayMoon")!;
        var before = offer.Config!.Values.ToDictionary(kv => kv.Key, kv => kv.Value?.ToString());
        f.Engine.Book.CopyFrom(ContractBook.FromJson(f.Engine.Book.ToJson()));
        var after = f.Engine.Book.Find(offer.Id)!.Config!.Values.ToDictionary(kv => kv.Key, kv => kv.Value?.ToString());
        Assert.Equal(before, after);
        Assert.Contains(after, kv => kv.Key.EndsWith("|targetBody1", StringComparison.Ordinal) && kv.Value!.Contains("Moon", StringComparison.Ordinal));
    }

    [Fact]
    public void A_failed_parameter_that_is_required_fails_the_contract_and_charges_it()
    {
        const string text = @"
CONTRACT_TYPE
{
    name = Stay
    title = Stay low
    targetBody = Home
    failureFunds = 1000
    PARAMETER
    {
        name = Low
        type = ReachState
        targetBody = Home
        maxAltitude = 5000
        failWhenUnmet = true
    }
}";
        var f = Fixture(text);
        var offer = Offered(f, "Stay")!;
        f.Engine.Accept(offer.Id, f.Ut, Array.Empty<VesselObservation>());
        var funds = f.State.Funds;
        f.Engine.Observe(f.Ut + 1, new[] { Ship("a", "Home", ContractSituation.Flying, 9000) });
        Assert.Equal(ContractState.Failed, offer.State);
        Assert.True(f.State.Funds < funds);
    }

    [Fact]
    public void A_type_without_a_runtime_body_is_listed_and_never_offered()
    {
        const string text = "CONTRACT_TYPE\n{\n name = Wp\n title = t\n PARAMETER\n {\n  name = V\n  type = PerformOrbitalSurvey\n }\n}\n";
        var f = Fixture(text);
        Assert.Null(Offered(f, "Wp"));
        Assert.False(ConfigContractMaker.IsPlayable(Load(text).Types[0], Load(text), out var reason));
        Assert.Contains("PerformOrbitalSurvey", reason);
    }

    [Fact]
    public void Progress_requirements_read_the_milestones_and_the_facts()
    {
        const string text = @"
CONTRACT_TYPE
{
    name = Gated
    title = Gated
    targetBody = Moon
    REQUIREMENT
    {
        name = A
        type = Orbit
        targetBody = Home
    }
    REQUIREMENT
    {
        name = B
        type = Escape
        targetBody = Home
        invertRequirement = true
    }
    REQUIREMENT
    {
        name = C
        type = Facility
        facility = TrackingStation
        minLevel = 1
    }
    PARAMETER
    {
        name = P
        type = HasCrewCapacity
        minCapacity = 1
    }
}";
        Assert.Null(Offered(Fixture(text), "Gated"));
        Assert.NotNull(Offered(Fixture(text, "Orbit:Home"), "Gated"));
        var escaped = Fixture(text, "Orbit:Home");
        escaped.Engine.Book.Progress.Add("Escape:Home");
        Assert.Null(Offered(escaped, "Gated"));
    }

    // ---- plan 1676: a Duration number is days ----------------------------------------------------------------------------------------

    private const string ScanDeadline = @"
CONTRACT_TYPE
{
    name = Scan
    title = Scan @/targetBody1
    targetBody = @/targetBody1
    rewardFunds = 100
    minExpiry = 1
    maxExpiry = 7
    deadline = Random(300, 500) * @/mult
    DATA
    {
        type = CelestialBody
        targetBody1 = HomeWorld().Children().Random()
    }
    DATA
    {
        type = double
        mult = 1.5
    }
    PARAMETER
    {
        name = Wait
        type = Duration
        duration = 2
    }
}
";

    [Fact]
    public void A_scan_contract_deadline_of_300_to_500_times_the_multiplier_is_days_and_the_offer_expires_in_1_to_7_days()
    {
        const double day = 100.0; // ContractFixture's tuning: a 100-second day
        var f = Fixture(ScanDeadline);
        var offer = Offered(f, "Scan");
        Assert.NotNull(offer);
        var deadlineDays = offer!.DeadlineSeconds!.Value / day;
        Assert.InRange(deadlineDays, 300 * 1.5 - 1e-9, 500 * 1.5 + 1e-9);
        var expiryDays = (offer.ExpireUt!.Value - f.Ut) / day;
        Assert.InRange(expiryDays, 1.0 - 1e-9, 7.0 + 1e-9);
    }

    [Theory]
    [InlineData("3", 3 * 21600.0)]
    [InlineData("1y 2d 3h", 426 * 21600.0 + 2 * 21600.0 + 3 * 3600.0)]
    [InlineData("4m, 5s", 245.0)]
    public void Duration_text_is_days_or_unit_terms(string text, double seconds) =>
        Assert.True(System.Math.Abs(ExprValues.ParseDurationText(text) - seconds) < 1e-6);

    [Fact]
    public void A_plain_duration_number_is_days_and_a_unit_literal_keeps_its_unit()
    {
        Assert.True(System.Math.Abs(ExprValues.ToDurationSeconds(2.0) - 2 * 21600.0) < 1e-6);
        Assert.True(System.Math.Abs(ExprValues.ToDurationSeconds(2.0, 86400.0) - 2 * 86400.0) < 1e-6);
        Assert.True(System.Math.Abs(ExprValues.ToDurationSeconds(new DurationValue(90.0)) - 90.0) < 1e-6);
    }
}
