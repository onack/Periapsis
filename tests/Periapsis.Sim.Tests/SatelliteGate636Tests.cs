// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Contracts;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 636: a satellite contract is offered only once the player has a probe core to build the satellite from.</summary>
public class SatelliteGate636Tests
{
    [Fact]
    public void No_satellite_is_offered_without_an_unlocked_probe_core_and_one_is_once_there_is()
    {
        var without = new ContractFixture(tune: t => t.OfferTarget = 40) { ProbeCore = false }.WithProgress("Space", "Orbit:Home");
        without.Engine.RefreshOffers(without.Ut, false);
        Assert.NotEmpty(without.Engine.Offered); // other contracts are still offered
        Assert.DoesNotContain(without.Engine.Offered, o => o.TypeName == ContractTypes.Satellite);

        var with = new ContractFixture(tune: t => t.OfferTarget = 40) { ProbeCore = true }.WithProgress("Space", "Orbit:Home");
        with.Engine.RefreshOffers(with.Ut, false);
        Assert.Contains(with.Engine.Offered, o => o.TypeName == ContractTypes.Satellite);
    }

    [Fact]
    public void A_part_requirement_is_met_by_a_vessel_that_spells_the_part_the_other_way()
    {
        // The real craft path writes dotted names (the session's own craft: demo.probeCore); the config writes underscores.
        var onVessel = "demo.probeCore";
        Assert.True(ContractPartNames.Same(onVessel, "demo_probeCore"));
        Assert.True(ContractPartNames.Same("demo_probeCore", onVessel));
        Assert.False(ContractPartNames.Same(onVessel, "demo_fuelTank"));
        // A satellite that asks for the part by its config name: the engine's check on the vessel built from the craft agrees.
        var parameter = new ContractParameter { Id = 2, Kind = ParameterKind.HasPart, PartName = "science_module" };
        var vessel = ContractFixture426.Obs("Sat", "Home", ContractSituation.Orbiting, 200_000, "Ship", 0, parts: new[] { new PartRef("a", "science.module") });
        Assert.True(ContractEngine.CompanionMetFor(parameter, vessel));
        Assert.True(ContractEngine.CompanionMetFor(parameter, ContractFixture426.Obs("Sat", "Home", ContractSituation.Orbiting, 200_000, "Ship", 0, parts: new[] { new PartRef("a", "science_module") })));
        Assert.False(ContractEngine.CompanionMetFor(parameter, ContractFixture426.Obs("Sat", "Home", ContractSituation.Orbiting, 200_000, "Ship", 0, parts: new[] { new PartRef("a", "other.part") })));
    }

    [Fact]
    public void An_outpost_is_never_offered_on_the_home_body()
    {
        for (var seed = 1; seed <= 60; seed++)
        {
            var f = new ContractFixture426(seed).WithProgress("Space", "Orbit:Home", "Land:Home", "Orbit:Moon", "Land:Moon");
            var made = f.Offer(ContractTypes.Base);
            Assert.NotNull(made);
            Assert.NotEqual("Home", made!.Body);
        }
        // Only the home body reached: nothing to build on.
        Assert.Null(new ContractFixture426().WithProgress("Space", "Orbit:Home", "Land:Home").Offer(ContractTypes.Base));
    }

    private static List<ContractParameter> TourStops(params string[] progress)
    {
        var stops = new List<ContractParameter>();
        for (var seed = 1; seed <= 150; seed++)
        {
            var made = new ContractFixture426(seed).WithProgress(progress).Offer(ContractTypes.Tour);
            if (made is not null)
                stops.AddRange(made.Parameters.Where(p => p.Kind == ParameterKind.ReachSituation));
        }
        return stops;
    }

    [Fact]
    public void Every_tourist_of_a_contract_takes_the_same_single_trip()
    {
        for (var seed = 1; seed <= 150; seed++)
        {
            var made = new ContractFixture426(seed).WithProgress("Space", "Orbit:Home", "Orbit:Moon", "Land:Moon").Offer(ContractTypes.Tour);
            if (made is null)
                continue;
            var stops = made.Parameters.Where(p => p.Kind == ParameterKind.ReachSituation).ToList();
            // Owner design choice: one destination and one kind of visit for the whole contract; plan 744: one such parameter for each tourist.
            var everyone = made.Parameters.Where(p => p.Kind == ParameterKind.ReturnPeople).SelectMany(p => p.People!).ToList();
            Assert.Equal(everyone.Count, stops.Count);
            Assert.Equal(everyone.OrderBy(n => n), stops.SelectMany(p => p.People!).OrderBy(n => n));
            Assert.Single(stops.Select(p => p.Body + "|" + p.Goal).Distinct());
        }
    }

    [Fact]
    public void Tourism_trips_follow_what_the_player_has_reached()
    {
        // Space reached only: suborbital hops over home, and nothing else.
        var fresh = TourStops("Space");
        Assert.NotEmpty(fresh);
        Assert.All(fresh, p => Assert.True(p.Body == "Home" && p.Goal == SituationGoal.Space));
        // Home orbited: orbital trips join them, still only at home.
        var orbited = TourStops("Space", "Orbit:Home");
        Assert.Contains(orbited, p => p.Goal == SituationGoal.Orbit);
        Assert.All(orbited, p => Assert.Equal("Home", p.Body));
        // The moon orbited: a moon orbit trip can appear, but no landing there.
        var moonOrbited = TourStops("Space", "Orbit:Home", "Orbit:Moon");
        Assert.Contains(moonOrbited, p => p.Body == "Moon" && p.Goal == SituationGoal.Orbit);
        Assert.DoesNotContain(moonOrbited, p => p.Goal == SituationGoal.Landed);
        // A landing trip appears only after a landing.
        var landed = TourStops("Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        Assert.Contains(landed, p => p.Body == "Moon" && p.Goal == SituationGoal.Landed);

        // Tourists also ask for a suborbital hop over home, in some tour offered after Space and Orbit:Home.
        var found = false;
        for (var seed = 1; seed <= 60 && !found; seed++)
        {
            var f = new ContractFixture426(seed).WithProgress("Space", "Orbit:Home");
            f.CanName = true;
            var made = f.Offer(ContractTypes.Tour);
            found = made is not null && made.Parameters.Any(p => p.Goal == SituationGoal.Space);
        }
        Assert.True(found, "no tour with a suborbital stop was offered");
    }

    [Theory]
    [InlineData(ContractTypes.Station)]
    [InlineData(ContractTypes.Base)]
    public void A_build_contract_is_offered_only_with_parts_for_the_capabilities_it_asks_for(string type)
    {
        var progress = new[] { "Space", "Orbit:Home", "Orbit:Moon", "Land:Moon" };
        var without = new ContractFixture426 { Capabilities = new HashSet<string>() }.WithProgress(progress);
        Assert.Null(without.Offer(type));

        var all = new ContractFixture426 { Capabilities = new HashSet<string>(ContractCapabilities.All) }.WithProgress(progress);
        Assert.NotNull(all.Offer(type));

        // Every capability an offer asks for is one the player has a part for.
        var only = new ContractFixture426 { Capabilities = new HashSet<string> { ContractCapabilities.Antenna } }.WithProgress(progress);
        var made = only.Offer(type);
        if (made is not null)
            Assert.All(made.Parameters.Where(p => p.Capabilities is not null).SelectMany(p => p.Capabilities!), c => Assert.Equal(ContractCapabilities.Antenna, c));
    }
}
