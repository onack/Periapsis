// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1441: the <c>SpawnVessel</c> behaviour and the <c>Monolith</c> parameter.</summary>
public class ConfigContractVesselTests
{
    private const string Text = @"
CONTRACT_TYPE
{
    name = Mono
    title = Investigate the signal
    targetBody = Home
    rewardFunds = 1000
    PARAMETER
    {
        name = Monolith
        type = Monolith
    }
    BEHAVIOUR
    {
        name = SpawnVessel
        type = SpawnVessel
        deferVesselCreation = true
        VESSEL
        {
            name = Monolith
            craftURL = ContractPacks/Test/Monolith/Monolith.craft
            vesselType = Unknown
            owned = False
            ORBIT
            {
                SMA = 8001000.5
                ECC = 0.25
                INC = 12
                LPE = 90.5
                LAN = 102.4
                MNA = 1.56
                EPH = 446551.4
                REF = 8
            }
        }
        VESSEL
        {
            craftURL = ContractPacks/Test/Base.craft
            lat = 5.5
            lon = -30
            alt = 120
            height = 2
            targetBody = Moon
        }
    }
}
";

    private sealed class Rig
    {
        public ContractFixture F { get; } = new(tune: t => { t.OfferTarget = 6; t.MinimumOffers = 3; });

        public ConfigContractSet Set { get; }

        public Rig(string config = Text)
        {
            var file = ConfigParser.Parse(config).File!;
            Set = ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", false)));
            F.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => Set);
            F.Engine.ConfigWorldProvider = World;
        }

        public ConfigWorld World()
        {
            var world = ConfigWorld.From(F.BuildWorld());
            world.Bodies = new[] { ContractFixture.Home with { ParentName = "Sun" }, ContractFixture.Moon with { ParentName = "Home" }, ContractFixture.Sun };
            return world;
        }

        public Contract Offer()
        {
            F.Engine.RefreshOffers(F.Ut, replace: true);
            return F.Engine.Offered.First(c => c.TypeName == "Mono");
        }
    }

    private static VesselObservation At(string pid, string type, bool person, double x) =>
        new(pid, "Home", ContractSituation.Orbiting, 100_000, 0, 0, null, null, null, person, Array.Empty<string>(), Array.Empty<PartRef>(), Array.Empty<PartRef>(), type, 0, null, null, null, new Vec3(x, 0, 0), null, pid);

    [Fact]
    public void The_vessels_are_placed_at_the_accept_with_what_the_nodes_say_and_leave_when_the_contract_ends()
    {
        var rig = new Rig();
        var offer = rig.Offer();
        Assert.Empty(rig.F.Host.SpawnedVessels);
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        var (orbital, ground) = (rig.F.Host.SpawnedVessels[0], rig.F.Host.SpawnedVessels[1]);
        Assert.Equal(("Monolith", "ContractPacks/Test/Monolith/Monolith.craft", "Unknown", false, null), (orbital.Name, orbital.CraftUrl, orbital.VesselType, orbital.Owned, orbital.Body));
        Assert.Equal(new ContractVesselOrbit(8001000.5, 0.25, 12, 90.5, 102.4, 1.56, 446551.4, 8), orbital.Orbit);
        // the name defaults to the craft's, the type to Ship, and targetBody names the body
        Assert.Equal(("Base", "Ship", "Moon", 5.5, -30.0, 120.0, 2.0), (ground.Name, ground.VesselType, ground.Body, ground.Latitude, ground.Longitude, ground.AltitudeMetres, ground.HeightMetres));
        Assert.Null(ground.Orbit);
        Assert.Equal("spawned-1", rig.F.Engine.Book.Defined["Monolith"]);
        var saved = ContractBook.FromJson(rig.F.Engine.Book.ToJson()).Contracts.First(c => c.Id == offer.Id);
        Assert.Equal(new[] { "Monolith", "Base" }, saved.Config!.Vessels!.Select(v => v.Name));
        rig.F.Engine.Cancel(offer.Id, rig.F.Ut + 1);
        Assert.Equal(new[] { "spawned-1", "spawned-2" }, rig.F.Host.VesselsRemoved);
        Assert.False(rig.F.Engine.Book.Defined.ContainsKey("Monolith"));
    }

    [Fact]
    public void A_vessel_that_cannot_be_placed_refuses_the_accept_and_takes_back_the_ones_made()
    {
        var rig = new Rig();
        var offer = rig.Offer();
        rig.F.Host.FailSpawnOf = "Base";
        var refusal = rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>());
        Assert.Contains("Base", refusal);
        Assert.NotEqual(ContractState.Active, offer.State);
        Assert.Equal(new[] { "spawned-1" }, rig.F.Host.VesselsRemoved);

        // Both types have runtime bodies (merged from Both_types_have_runtime_bodies).
        var playable = new Rig();
        var report = ConfigContractValidator.Validate(playable.Set, playable.World());
        var c = report.Contracts.Single();
        Assert.Equal("", string.Join("; ", c.Pending.Select(p => p.Name)));
        Assert.Equal("", string.Join("; ", c.Problems.Select(p => p.ToString())));
        Assert.True(c.Playable);
    }

    [Fact]
    public void The_monolith_waits_for_a_person_near_it_and_notes_who_it_was()
    {
        var rig = new Rig();
        var offer = rig.Offer();
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        var monolith = At("spawned-1", "Unknown", false, 0);
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { monolith, At("Jeb", "EVA", true, 50_000) });
        Assert.Equal(ParameterState.Incomplete, offer.Parameters.Single().State);
        rig.F.Engine.Observe(rig.F.Ut + 2, new[] { monolith, At("Jeb", "EVA", true, 1_500) });
        Assert.Equal(ContractState.Completed, offer.State);
        Assert.Contains("Jeb", offer.Config!.Nodes.Values.Select(n => n.Tracked));
        Assert.Equal("Jeb", rig.F.Engine.Book.Store["starJebName"]!.ToString());
        Assert.Equal(new[] { "spawned-1", "spawned-2" }, rig.F.Host.VesselsRemoved);

        // Without the monolith in the world nothing completes (merged from Without_the_monolith_in_the_world_nothing_completes).
        var alone = new Rig();
        var aloneOffer = alone.Offer();
        Assert.Null(alone.F.Engine.Accept(aloneOffer.Id, alone.F.Ut, Array.Empty<VesselObservation>()));
        alone.F.Engine.Observe(alone.F.Ut + 1, new[] { At("Jeb", "EVA", true, 10) });
        Assert.Equal(ContractState.Active, aloneOffer.State);
    }

    [Fact]
    public void A_person_within_ten_kilometres_and_nearer_than_the_mother_vessel_counts_after_ten_seconds()
    {
        var rig = new Rig();
        var offer = rig.Offer();
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        rig.F.Engine.Book.Defined["Discovery One"] = "mother";
        var monolith = At("spawned-1", "Unknown", false, 0);
        var mother = At("mother", "Ship", false, 6_000);
        // farther than the mother: never
        rig.F.Engine.Observe(rig.F.Ut + 1, new[] { monolith, mother, At("Val", "EVA", true, 9_000) });
        rig.F.Engine.Observe(rig.F.Ut + 30, new[] { monolith, mother, At("Val", "EVA", true, 9_000) });
        Assert.NotEqual(ContractState.Completed, offer.State);
        // nearer than the mother: the timer runs, and a step away resets it
        rig.F.Engine.Observe(rig.F.Ut + 40, new[] { monolith, mother, At("Val", "EVA", true, 5_000) });
        rig.F.Engine.Observe(rig.F.Ut + 45, new[] { monolith, mother, At("Val", "EVA", true, 5_000) });
        Assert.NotEqual(ContractState.Completed, offer.State);
        rig.F.Engine.Observe(rig.F.Ut + 46, new[] { monolith, mother, At("Val", "EVA", true, 9_000) });
        rig.F.Engine.Observe(rig.F.Ut + 50, new[] { monolith, mother, At("Val", "EVA", true, 5_000) });
        rig.F.Engine.Observe(rig.F.Ut + 55, new[] { monolith, mother, At("Val", "EVA", true, 5_000) });
        Assert.NotEqual(ContractState.Completed, offer.State);
        rig.F.Engine.Observe(rig.F.Ut + 61, new[] { monolith, mother, At("Val", "EVA", true, 5_000) });
        Assert.Equal(ContractState.Completed, offer.State);
    }

}
