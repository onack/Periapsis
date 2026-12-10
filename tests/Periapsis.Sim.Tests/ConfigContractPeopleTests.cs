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
/// Plan 1405 (follow-up C of plan 1394): the people of a Contract Configurator contract. Passengers made at the accept (<c>SpawnPassengers</c>), carried (<c>HasPassengers</c>), brought back (<c>RecoverKerbal</c>),
/// and what happens to them when the contract ends (<c>removePassengers</c>, <c>RemoveKerbal</c>, <c>ChangeKerbalType</c>, <c>AwardExperience</c>); small invented configs on the plan 421 fixture's world.
/// </summary>
public class ConfigContractPeopleTests
{
    private const string Tour = @"
CONTRACT_TYPE
{
    name = Tour
    title = Take @/tourists tourists up
    targetBody = Home
    rewardFunds = 5000
    failureFunds = 100
    DATA
    {
        type = int
        tourists = 2
    }
    PARAMETER
    {
        name = Carry
        type = VesselParameterGroup
        PARAMETER
        {
            name = HasPassengers
            type = HasPassengers
        }
        PARAMETER
        {
            name = Orbit
            type = Orbit
            targetBody = Home
        }
    }
    PARAMETER
    {
        name = RecoverKerbal
        type = RecoverKerbal
        completeInSequence = true
    }
    BEHAVIOUR
    {
        name = SpawnPassengers
        type = SpawnPassengers
        count = @/tourists
    }
}
";

    private const string Camp = @"
CONTRACT_TYPE
{
    name = Camp
    title = Camp
    targetBody = Home
    DATA
    {
        type = Kerbal
        hero = NewKerbal(Male, ""Tito Kerman"")
    }
    PARAMETER
    {
        name = Carry
        type = VesselParameterGroup
        PARAMETER
        {
            name = HasPassengers
            type = HasPassengers
            kerbal = @/hero
        }
    }
    PARAMETER
    {
        name = RecoverKerbal
        type = RecoverKerbal
        completeInSequence = true
        kerbal = @/hero
    }
    BEHAVIOUR
    {
        name = SpawnPassengers
        type = SpawnPassengers
        kerbal = @/hero
        removePassengers = false
    }
    BEHAVIOUR
    {
        type = ChangeKerbalType
        onState = CONTRACT_COMPLETED
        KERBAL_INFO
        {
            kerbal = @/hero
            trait = Engineer
            kerbalType = Crew
        }
    }
    BEHAVIOUR
    {
        type = AwardExperience
        experience = 3
        kerbal = @/hero
    }
}
";

    private static ConfigContractSet Load(string text)
    {
        var file = ConfigParser.Parse(text).File!;
        return ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", n.Name == "CONTRACT_GROUP")));
    }

    /// <summary>The roster of the test: the fixture host's people, each with the status the test gives it.</summary>
    private sealed class Rig
    {
        public ContractFixture F { get; }

        public Dictionary<string, string> Status { get; } = new();

        public Rig(string config)
        {
            F = new ContractFixture(tune: t => { t.OfferTarget = 6; t.MinimumOffers = 3; });
            var set = Load(config);
            F.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => set);
            F.Engine.ConfigWorldProvider = () =>
            {
                var world = ConfigWorld.From(F.BuildWorld());
                world.Bodies = new[] { ContractFixture.Home with { ParentName = "Sun" }, ContractFixture.Moon with { ParentName = "Home" }, ContractFixture.Sun };
                world.Kerbals = F.Host.People.Select(p => new KerbalValue(p.Name, p.Trait, 0, p.Female ? "Female" : "Male", p.Type, 0, Status.TryGetValue(p.Name, out var s) ? s : "Available")).ToList();
                return world;
            };
        }

        public Contract Offer(string type)
        {
            F.Engine.RefreshOffers(F.Ut, replace: true);
            return F.Engine.Offered.First(c => c.TypeName == type);
        }
    }

    private static VesselObservation Ship(string key, ContractSituation situation, params string[] crew) =>
        new(key, "Home", situation, situation == ContractSituation.Orbiting ? 100000 : 0, 0, 0, situation == ContractSituation.Orbiting ? 120000 : null, situation == ContractSituation.Orbiting ? 100000 : null,
            situation == ContractSituation.Orbiting ? 5.0 : null, false, crew, Array.Empty<PartRef>(), Array.Empty<PartRef>(), "Ship", crew.Length, null, null, null, null, null, Pid: key);

    [Fact]
    public void Passengers_join_the_roster_at_the_accept_are_carried_brought_back_and_leave_when_it_is_done()
    {
        var rig = new Rig(Tour);
        var offer = rig.Offer("Tour");
        Assert.Empty(rig.F.Host.People);
        Assert.Contains(offer.Parameters, p => p.TitleKey.Contains("Passengers loaded", StringComparison.Ordinal));
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        var people = rig.F.Host.People;
        Assert.Equal(2, people.Count);
        Assert.All(people, p => Assert.Equal("Tourist", p.Type));
        Assert.Equal(2, people.Select(p => p.Name).Distinct().Count());
        var names = people.Select(p => p.Name).ToArray();

        // nobody aboard yet, and a person who never left does not count as recovered
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { Ship("a", ContractSituation.Landed) });
        Assert.Equal(ContractState.Active, offer.State);
        // one of the two aboard is not enough
        rig.F.Engine.Observe(rig.F.Ut + 2, new[] { Ship("a", ContractSituation.Orbiting, names[0]) });
        Assert.Equal(ContractState.Active, offer.State);
        rig.Status[names[0]] = rig.Status[names[1]] = "Assigned";
        rig.F.Engine.Observe(rig.F.Ut + 3, new[] { Ship("a", ContractSituation.Orbiting, names) });
        Assert.Equal(ContractState.Active, offer.State);
        Assert.Equal(ParameterState.Complete, offer.Parameters[0].State);
        // back on the ground and in the roster again: the contract is done and the tourists go (removePassengers is true by default)
        rig.Status.Clear();
        rig.F.Engine.Observe(rig.F.Ut + 4, new[] { Ship("a", ContractSituation.Landed) });
        Assert.Equal(ContractState.Completed, offer.State);
        Assert.Equal(names.OrderBy(n => n), rig.F.Host.PeopleRemoved.OrderBy(n => n));
    }

    [Fact]
    public void An_accept_is_refused_when_the_people_cannot_join_the_roster_and_a_cancelled_contract_takes_its_people_out_again()
    {
        var rig = new Rig(Tour);
        var offer = rig.Offer("Tour");
        rig.F.Host.Succeeds = false;
        Assert.NotNull(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        Assert.Equal(ContractState.Offered, offer.State);

        // Merged from A_cancelled_contract_takes_its_people_out_of_the_roster_again.
        rig.F.Host.Succeeds = true;
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        Assert.Null(rig.F.Engine.Cancel(offer.Id, rig.F.Ut + 10));
        Assert.Equal(2, rig.F.Host.PeopleRemoved.Count);
    }

    [Fact]
    public void A_passenger_who_dies_fails_the_recovery()
    {
        var rig = new Rig(Tour);
        var offer = rig.Offer("Tour");
        rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>());
        var names = rig.F.Host.People.Select(p => p.Name).ToArray();
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { Ship("a", ContractSituation.Orbiting, names) });
        rig.Status[names[0]] = "Dead";
        rig.F.Engine.Observe(rig.F.Ut + 2, new[] { Ship("b", ContractSituation.Landed) });
        Assert.Equal(ContractState.Failed, offer.State);
        Assert.Equal(2, rig.F.Host.PeopleRemoved.Count);
    }

    [Fact]
    public void A_named_passenger_who_stays_is_made_crew_and_given_experience_when_the_contract_is_completed()
    {
        var rig = new Rig(Camp);
        var offer = rig.Offer("Camp");
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        Assert.Equal("Tito Kerman", Assert.Single(rig.F.Host.People).Name);
        rig.Status["Tito Kerman"] = "Assigned";
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { Ship("a", ContractSituation.Orbiting, "Tito Kerman") });
        rig.Status.Clear();
        rig.F.Engine.Observe(rig.F.Ut + 2, new[] { Ship("a", ContractSituation.Landed) });
        Assert.Equal(ContractState.Completed, offer.State);
        Assert.Empty(rig.F.Host.PeopleRemoved); // removePassengers = false
        Assert.Equal(("Tito Kerman", "Crew", "Engineer"), Assert.Single(rig.F.Host.PeopleChanged));
        Assert.Equal(("Tito Kerman", 3.0), Assert.Single(rig.F.Host.Awards));
    }

    [Fact]
    public void The_people_and_who_has_been_away_survive_a_save_and_a_load()
    {
        var rig = new Rig(Tour);
        var offer = rig.Offer("Tour");
        rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>());
        var names = rig.F.Host.People.Select(p => p.Name).ToArray();
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { Ship("a", ContractSituation.Orbiting, names) });
        rig.F.Engine.Book.CopyFrom(ContractBook.FromJson(rig.F.Engine.Book.ToJson()));
        var back = rig.F.Engine.Book.Find(offer.Id)!;
        Assert.Equal(names, back.Config!.People!.Select(p => p.Name));
        Assert.Equal(names.OrderBy(n => n), back.Config.Away!.OrderBy(n => n));
        rig.F.Engine.Observe(rig.F.Ut + 2, new[] { Ship("a", ContractSituation.Landed) });
        Assert.Equal(ContractState.Completed, back.State);
    }

    [Fact]
    public void Made_up_people_never_share_a_name_with_the_roster_or_with_each_other()
    {
        var world = ConfigWorld.Fake();
        var taken = world.Kerbals.Select(k => k.Name).ToHashSet();
        var made = ExprValues.ToList(ExprEvaluator.Eval("NewKerbals(40)", new ExprContext(world))).OfType<KerbalValue>().Select(k => k.Name).ToList();
        Assert.Equal(40, made.Distinct().Count());
        Assert.DoesNotContain(made, taken.Contains);
    }
}
