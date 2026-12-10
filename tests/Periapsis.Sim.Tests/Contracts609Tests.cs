// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Contracts;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 609: part and compound recovery contracts (a stranded part, or a part and a person, put in orbit or on the ground when the contract is accepted: offered, spawned, completed by recovery,
/// lost, saved and resumed), and the progress chain going past a body with no surface.
/// </summary>
public class Contracts609Tests
{
    private static readonly string[] Orbited = { "Launch", "Space", "Orbit:Home" };

    private sealed class PartHost : IContractHost
    {
        public List<(string Vessel, string Part, string Body, double Altitude, double? Lat, double? Lon, string Id)> Parts { get; } = new();

        public List<string> RemovedParts { get; } = new();

        public List<string> People { get; } = new();

        public List<string> RemovedPeople { get; } = new();

        public bool SpawnStranded(string person, string body, double altitudeMetres)
        {
            People.Add(person);
            return true;
        }

        public void RemoveStranded(string person) => RemovedPeople.Add(person);

        public string? SpawnStrandedPart(string vesselName, string partName, string body, double altitudeMetres, double? latitudeDegrees, double? longitudeDegrees)
        {
            var id = partName + "_" + Parts.Count;
            Parts.Add((vesselName, partName, body, altitudeMetres, latitudeDegrees, longitudeDegrees, id));
            return id;
        }

        public void RemoveStrandedPart(string partId) => RemovedParts.Add(partId);
    }

    private static ContractWorldInfo WorldWithParts(ContractFixture fx) => fx.BuildWorld() with
    {
        StrandableParts = new[] { new ContractPartOption("pod", "Pod"), new ContractPartOption("tank", "Tank") },
    };

    /// <summary>The first seed whose offers hold a recovery of the wanted shape.</summary>
    private static (ContractFixture Fx, PartHost Host, Contract Offer) Find(Func<Contract, bool> wanted, params string[] progress)
    {
        for (var seed = 1; seed <= 300; seed++)
        {
            var fx = new ContractFixture(seed, tune: t => t.OfferTarget = 40);
            var host = new PartHost();
            fx.Engine.Host = host;
            fx.Engine.World = () => WorldWithParts(fx);
            fx.WithProgress(progress);
            fx.Engine.RefreshOffers(fx.Ut, true);
            if (fx.Engine.Offered.FirstOrDefault(c => c.TypeName == ContractTypes.Recovery && wanted(c)) is { } offer)
                return (fx, host, offer);
        }
        throw new InvalidOperationException("no seed offered the wanted recovery");
    }

    private static bool OrbitPart(Contract c) => c.Parameters.Count == 1 && c.Parameters[0] is { Kind: ParameterKind.RecoverPart, TestSituation: ContractSituation.Orbiting };

    private static bool SurfacePart(Contract c) => c.Parameters.Count == 1 && c.Parameters[0] is { Kind: ParameterKind.RecoverPart, TestSituation: ContractSituation.Landed };

    private static bool Compound(Contract c) => c.Parameters.Count == 2 && c.Parameters.Any(p => p.Kind == ParameterKind.RecoverPart) && c.Parameters.Any(p => p.Kind == ParameterKind.RescuePerson);

    [Fact]
    public void A_part_recovery_in_orbit_is_offered_with_its_place_and_pay()
    {
        var (_, _, offer) = Find(OrbitPart, Orbited);
        var p = offer.Parameters[0];
        Assert.Equal(ContractState.Offered, offer.State);
        Assert.Null(p.Latitude);
        Assert.Equal(ContractTextKeys.RecoverOrbitTitle, offer.TitleKey);
        Assert.Equal(ContractTextKeys.RecoverOrbitSynopsis, offer.SynopsisKey);
        Assert.Contains(p.PartName, new[] { "pod", "tank" });
        Assert.True(offer.Rewards.RewardFunds > 0.0);
    }

    [Fact]
    public void A_part_recovery_on_the_ground_names_a_place_and_the_compound_one_asks_for_a_person_too()
    {
        var (_, _, surface) = Find(SurfacePart, Orbited);
        Assert.NotNull(surface.Parameters[0].Latitude);
        Assert.NotNull(surface.Parameters[0].Longitude);
        Assert.Equal(ContractTextKeys.RecoverSurfaceTitle, surface.TitleKey);
        var (_, _, compound) = Find(Compound, Orbited);
        Assert.Equal(ContractTextKeys.CompoundOrbitSynopsis, compound.SynopsisKey);
        Assert.Equal(compound.Parameters.Single(p => p.Kind == ParameterKind.RescuePerson).PersonName, compound.SynopsisArgs[0]);
        // The compound pays more than the same body's part alone would (1.5 times, [H]).
        Assert.Equal(ContractPrestige.Trivial, compound.Prestige);
    }

    [Fact]
    public void Plan636_without_parts_to_strand_or_a_grappling_unit_unlocked_only_the_rescue_is_offered_and_with_one_the_part_recoveries_come_back()
    {
        var fx0 = new ContractFixture(5, tune: t => t.OfferTarget = 40);
        fx0.WithProgress(Orbited);
        fx0.Engine.RefreshOffers(fx0.Ut, true);
        foreach (var o in fx0.Engine.Offered.Where(c => c.TypeName == ContractTypes.Recovery))
            Assert.Equal(ParameterKind.RescuePerson, Assert.Single(o.Parameters).Kind);
        for (var seed = 1; seed <= 40; seed++)
        {
            var fx = new ContractFixture(seed, tune: t => t.OfferTarget = 40);
            fx.Engine.Host = new PartHost();
            fx.Engine.World = () => WorldWithParts(fx) with { UnlockedPartHasModule = module => module != "ModuleGrappleNode" };
            fx.WithProgress(Orbited);
            fx.Engine.RefreshOffers(fx.Ut, true);
            foreach (var o in fx.Engine.Offered.Where(c => c.TypeName == ContractTypes.Recovery))
                Assert.Equal(ParameterKind.RescuePerson, Assert.Single(o.Parameters).Kind);
        }
        // With the grappling unit unlocked the same game offers part recoveries (Find throws when none is).
        Find(c => c.Parameters.Any(p => p.Kind == ParameterKind.RecoverPart), Orbited);
    }

    [Fact]
    public void Plan1515_no_person_is_stranded_while_crew_cannot_go_outside_and_one_is_offered_once_they_can()
    {
        for (var seed = 1; seed <= 40; seed++)
        {
            var fx = new ContractFixture(seed, tune: t => t.OfferTarget = 40);
            fx.Engine.Host = new PartHost();
            fx.Engine.World = () => WorldWithParts(fx) with { EvaAllowed = () => false };
            fx.WithProgress(Orbited);
            fx.Engine.RefreshOffers(fx.Ut, true);
            foreach (var o in fx.Engine.Offered.Where(c => c.TypeName == ContractTypes.Recovery))
                Assert.DoesNotContain(o.Parameters, p => p.Kind == ParameterKind.RescuePerson);
        }
        // With EVA unlocked the same game offers a rescue (Find throws when none is).
        Find(c => c.Parameters.Any(p => p.Kind == ParameterKind.RescuePerson), Orbited);
    }

    [Fact]
    public void Plan1515_a_rescue_that_cannot_be_finished_without_eva_is_cancelled_and_declined_with_no_penalty()
    {
        var (fx, _, offer) = Find(c => c.Parameters.Any(p => p.Kind == ParameterKind.RescuePerson), Orbited);
        var preview = fx.Engine.PreviewOf(offer);
        Assert.False(preview.Cancel.Reward.IsEmpty); // EVA open: cancelling costs the failure penalty
        Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
        var funds = fx.State.Funds;
        fx.Engine.World = () => WorldWithParts(fx) with { EvaAllowed = () => false };
        Assert.True(fx.Engine.PreviewOf(offer).Cancel.Reward.IsEmpty);
        Assert.Null(fx.Engine.Cancel(offer.Id, fx.Ut));
        Assert.Equal(funds, fx.State.Funds, 9);
        Assert.Equal(ContractState.Cancelled, offer.State);
    }

    [Fact]
    public void Accepting_an_orbit_recovery_puts_the_part_in_orbit_and_recovering_it_completes_the_contract()
    {
        var (fx, host, offer) = Find(OrbitPart, Orbited);
        Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
        var spawned = Assert.Single(host.Parts);
        Assert.Equal(offer.Body, spawned.Body);
        Assert.Null(spawned.Lat);
        Assert.True(spawned.Altitude > 0.0);
        Assert.Equal(spawned.Id, offer.SpawnedPartId);
        Assert.Equal(spawned.Vessel, offer.SpawnedPartVessel);
        Assert.Equal(ContractState.Active, offer.State);
        // Another vessel coming home is not it; the one holding the part is.
        fx.Engine.OnRecovered(Array.Empty<string>(), "Other", fx.Ut, new[] { "somethingElse" });
        Assert.Equal(ContractState.Active, offer.State);
        fx.Engine.OnRecovered(Array.Empty<string>(), "Rescuer with the part docked", fx.Ut, new[] { "x", spawned.Id });
        Assert.Equal(ContractState.Completed, offer.State);
        Assert.Null(offer.SpawnedPartId);
        Assert.Empty(host.RemovedParts);
    }

    [Fact]
    public void Accepting_a_ground_recovery_puts_the_part_at_its_place_and_the_craft_recovered_by_name_completes_it()
    {
        var (fx, host, offer) = Find(SurfacePart, Orbited);
        Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
        var spawned = Assert.Single(host.Parts);
        Assert.Equal(offer.Parameters[0].Latitude, spawned.Lat);
        Assert.Equal(offer.Parameters[0].Longitude, spawned.Lon);
        // Plan 777: the craft is known by its part's id, not its name (the game always lists the parts of what it recovers).
        fx.Engine.OnRecovered(Array.Empty<string>(), spawned.Vessel, fx.Ut, new[] { spawned.Id });
        Assert.Equal(ContractState.Completed, offer.State);
    }

    [Fact]
    public void A_compound_recovery_needs_the_part_and_the_person()
    {
        var (fx, host, offer) = Find(Compound, Orbited);
        Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
        var person = offer.Parameters.Single(p => p.Kind == ParameterKind.RescuePerson).PersonName!;
        Assert.Equal(person, Assert.Single(host.People));
        var id = Assert.Single(host.Parts).Id;
        fx.Engine.OnRecovered(new[] { person }, "Rescuer", fx.Ut);
        Assert.Equal(ContractState.Active, offer.State);
        Assert.Equal(ParameterState.Complete, offer.Parameters.Single(p => p.Kind == ParameterKind.RescuePerson).State);
        fx.Engine.OnRecovered(Array.Empty<string>(), "Rescuer", fx.Ut, new[] { id });
        Assert.Equal(ContractState.Completed, offer.State);
    }

    [Fact]
    public void A_cancelled_recovery_takes_its_part_away_and_a_lost_part_fails_it_without_a_second_removal()
    {
        var (fx, host, offer) = Find(OrbitPart, Orbited);
        Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
        var id = offer.SpawnedPartId!;
        Assert.Null(fx.Engine.Cancel(offer.Id, fx.Ut));
        Assert.Equal(id, Assert.Single(host.RemovedParts));
        Assert.Null(offer.SpawnedPartId);

        var (fx2, host2, offer2) = Find(OrbitPart, Orbited);
        Assert.Null(fx2.Engine.Accept(offer2.Id, fx2.Ut));
        fx2.Engine.OnPartsLost(new[] { offer2.SpawnedPartId! }, fx2.Ut);
        Assert.Equal(ContractState.Failed, offer2.State);
        Assert.Empty(host2.RemovedParts);
    }

    [Fact]
    public void A_recovery_saved_and_resumed_still_completes_by_its_part()
    {
        var (fx, host, offer) = Find(Compound, Orbited);
        Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
        var id = offer.SpawnedPartId!;
        var vessel = offer.SpawnedPartVessel!;
        var json = fx.State.Contracts!.ToJson();

        var resumed = new ContractFixture(99, tune: t => t.OfferTarget = 40);
        resumed.Engine.Host = host;
        resumed.Engine.World = () => WorldWithParts(resumed);
        resumed.State.Contracts!.CopyFrom(ContractBook.FromJson(json));
        var back = resumed.Engine.Active.Single(c => c.Id == offer.Id);
        Assert.Equal(id, back.SpawnedPartId);
        Assert.Equal(vessel, back.SpawnedPartVessel);
        Assert.Equal(2, back.Parameters.Count);
        resumed.Engine.OnRecovered(new[] { back.Parameters.Single(p => p.Kind == ParameterKind.RescuePerson).PersonName! }, "Rescuer", resumed.Ut);
        resumed.Engine.OnRecovered(Array.Empty<string>(), vessel, resumed.Ut, new[] { id });
        Assert.Equal(ContractState.Completed, back.State);
    }

    [Fact]
    public void A_ground_recovery_saved_and_resumed_keeps_its_place()
    {
        var (fx, _, offer) = Find(SurfacePart, Orbited);
        Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
        var back = ContractBook.FromJson(fx.State.Contracts!.ToJson()).Find(offer.Id)!;
        Assert.Equal(offer.Parameters[0].Latitude, back.Parameters[0].Latitude);
        Assert.Equal(ContractSituation.Landed, back.Parameters[0].TestSituation);
        Assert.Equal(offer.SpawnedPartId, back.SpawnedPartId);
    }

    // ---- the explore chain past a body with no surface -------------------------------------------------------------------------------

    private static readonly ContractBodyInfo Gas = new("Gas", false, false, true, false, 6_000_000, 200_000, 1e9, 4.0, null, false);

    private static ContractWorldInfo ChainWorld(ContractFixture fx, bool gasHasSurface) => fx.BuildWorld() with
    {
        Bodies = new[] { ContractFixture.Home, gasHasSurface ? Gas with { HasSurface = true } : Gas, ContractFixture.Moon, ContractFixture.Sun },
    };

    [Fact]
    public void The_chain_skips_the_landing_of_a_body_with_no_surface_and_ends_when_the_last_body_has_none()
    {
        var fx = new ContractFixture(3);
        fx.WithProgress("Launch", "Space", "Orbit:Home", "Flyby:Gas", "Orbit:Gas");
        Assert.Equal("Flyby:Moon", ContractEngine.NextProgressStep(fx.State.Contracts!, ChainWorld(fx, false)));
        // With a surface the same state asks for the landing.
        Assert.Equal("Land:Gas", ContractEngine.NextProgressStep(fx.State.Contracts!, ChainWorld(fx, true)));
        // The chain ends when the last body has no surface and its orbit is done.
        var end = new ContractFixture(3);
        end.WithProgress("Launch", "Space", "Orbit:Home", "Flyby:Moon", "Orbit:Moon", "Land:Moon", "Flyby:Gas", "Orbit:Gas");
        Assert.Null(ContractEngine.NextProgressStep(end.State.Contracts!, ChainWorld(end, false)));
    }

    [Fact]
    public void The_explore_offer_moves_on_to_the_next_body_once_a_gas_giants_orbit_is_done()
    {
        var fx = new ContractFixture(3);
        fx.Engine.OfferProgressChain = true;
        fx.Engine.World = () => ChainWorld(fx, false);
        fx.WithProgress("Launch", "Space", "Orbit:Home", "Flyby:Gas");
        Assert.True(fx.Engine.EnsureProgressOffers(fx.Ut));
        Assert.Equal("Orbit:Gas", fx.Engine.Offered.Single(c => c.TypeName == ContractTypes.Explore).Milestone);
        Assert.True(fx.Engine.ReachMilestone("Orbit:Gas", "Gas", fx.Ut));
        Assert.Equal("Flyby:Moon", fx.Engine.Offered.Single(c => c.TypeName == ContractTypes.Explore).Milestone);
    }
}
