// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Crew;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 640: the first-launch milestone needs the vessel itself to leave the ground (not a person jumping), the explore chain offers the home body's moons first and rates a body by how far it is,
/// and the editor's crew list offers tourists (who are never put in a seat by the default fill).
/// </summary>
public class Contracts640Tests
{
    private static ContractWorldInfo World() => new(
        new[]
        {
            new ContractBodyInfo("Home", true, false, true, true, 600_000, 70_000, 84_159_286, 1.0, (-0.1, -74.5)),
            new ContractBodyInfo("Hot", false, false, false, false, 250_000, 0, 9_646_663, 9.0, ParentName: "Sun"),
            new ContractBodyInfo("Moon", false, false, false, false, 200_000, 0, 2_429_559, 2.0, ParentName: "Home"),
            new ContractBodyInfo("Minor", false, false, false, false, 60_000, 0, 2_247_428, 2.5, ParentName: "Home"),
            new ContractBodyInfo("Cold", false, false, false, false, 700_000, 0, 1e8, 6.0, ParentName: "Sun"),
            new ContractBodyInfo("Sun", false, true, false, false, 261_600_000, 0, 1e15, 1.0),
        },
        System.Array.Empty<ContractTestPart>(),
        _ => true,
        n => n,
        seed => "Person " + seed);

    private static VesselObservation Obs(string name, string body, ContractSituation situation, bool person = false) =>
        new(name, body, situation, 100, 10, 0, null, null, null, person, new[] { "Jeb" }, System.Array.Empty<PartRef>(), System.Array.Empty<PartRef>());

    private static ContractEngine NewEngine()
    {
        var catalogue = ContractsCatalogue.FromInstall(KspCorpus.InstallRoot!);
        var difficulty = DifficultyPresets.ForMode("Career");
        var state = new CareerState { Funds = 25_000 };
        var rewards = new CareerRewards(new FundsAccount(state, () => difficulty), new ReputationAccount(state, () => difficulty), null, () => difficulty);
        var engine = new ContractEngine(state, catalogue, rewards, () => difficulty, 5) { HomeBody = "Home", OfferProgressChain = true };
        engine.World = World;
        return engine;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_person_jumping_off_the_pad_is_not_a_launch_alone_or_beside_a_craft_still_on_the_pad_or_the_flying_goal()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var beside = NewEngine();
        beside.Observe(10.0, new[] { Obs("Craft", "Home", ContractSituation.PreLaunch), Obs("Jeb", "Home", ContractSituation.Landed, person: true) });
        beside.Observe(11.0, new[] { Obs("Craft", "Home", ContractSituation.PreLaunch), Obs("Jeb", "Home", ContractSituation.Flying, person: true) });
        Assert.False(beside.Book.Has("Launch"));
        var engine = NewEngine();
        engine.Observe(10.0, new[] { Obs("Jeb", "Home", ContractSituation.PreLaunch, person: true) });
        engine.Observe(11.0, new[] { Obs("Jeb", "Home", ContractSituation.Flying, person: true) });
        Assert.False(engine.Book.Has("Launch"));
        var flying = new ContractParameter { Goal = SituationGoal.Flying };
        Assert.False(ContractEngine.GoalMet(flying, Obs("Jeb", "Home", ContractSituation.Flying, person: true)));
        Assert.True(ContractEngine.GoalMet(flying, Obs("Craft", "Home", ContractSituation.Flying)));
    }

    [InstallFact]
    public void The_vessel_leaving_the_pad_or_a_runway_is_the_launch()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var engine = NewEngine();
        engine.Observe(10.0, new[] { Obs("Craft", "Home", ContractSituation.PreLaunch) });
        Assert.False(engine.Book.Has("Launch"));
        engine.Observe(20.0, new[] { Obs("Craft", "Home", ContractSituation.Flying) });
        Assert.True(engine.Book.Has("Launch"));
        // A craft leaving a runway is the launch too.
        var plane = NewEngine();
        plane.Observe(10.0, new[] { Obs("Plane", "Home", ContractSituation.Landed) });
        plane.Observe(20.0, new[] { Obs("Plane", "Home", ContractSituation.Flying) });
        Assert.True(plane.Book.Has("Launch"));
    }

    [Fact]
    public void The_explore_chain_goes_through_the_home_moons_before_the_planets()
    {
        var book = new ContractBook();
        book.Milestones.AddRange(new[] { "Launch", "Space", "Orbit:Home" });
        var world = World();
        var order = new List<string>();
        for (var i = 0; i < 12; i++)
        {
            var next = ContractEngine.NextProgressStep(book, world);
            if (next is null)
                break;
            order.Add(next);
            book.Milestones.Add(next);
        }
        Assert.Equal(new[] { "Flyby:Moon", "Orbit:Moon", "Land:Moon", "Flyby:Minor", "Orbit:Minor", "Land:Minor", "Flyby:Hot", "Orbit:Hot", "Land:Hot", "Flyby:Cold" }, order.Take(10));
    }

    [Fact]
    public void An_explore_step_is_one_star_at_home_two_at_a_moon_of_home_and_three_further_out()
    {
        var world = World();
        Assert.Equal(ContractPrestige.Trivial, ContractEngine.ExplorePrestige(world, null));
        Assert.Equal(ContractPrestige.Trivial, ContractEngine.ExplorePrestige(world, "Home"));
        Assert.Equal(ContractPrestige.Significant, ContractEngine.ExplorePrestige(world, "Moon"));
        Assert.Equal(ContractPrestige.Significant, ContractEngine.ExplorePrestige(world, "Minor"));
        Assert.Equal(ContractPrestige.Exceptional, ContractEngine.ExplorePrestige(world, "Hot"));
        Assert.Equal(ContractPrestige.Exceptional, ContractEngine.ExplorePrestige(world, "Cold"));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_offered_explore_contract_carries_the_rating_of_its_body()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var engine = NewEngine();
        engine.Book.Milestones.AddRange(new[] { "Launch", "Space", "Orbit:Home" });
        engine.RefreshOffers(1000.0, true);
        var offer = engine.Offered.Single(c => c.TypeName == ContractTypes.Explore);
        Assert.Equal("Flyby:Moon", offer.Milestone);
        Assert.Equal(ContractPrestige.Significant, offer.Prestige);
        engine.Book.Milestones.AddRange(new[] { "Flyby:Moon", "Orbit:Moon", "Land:Moon", "Flyby:Minor", "Orbit:Minor", "Land:Minor" });
        engine.RefreshOffers(2000.0, true);
        offer = engine.Offered.Single(c => c.TypeName == ContractTypes.Explore);
        Assert.Equal("Flyby:Hot", offer.Milestone);
        Assert.Equal(ContractPrestige.Exceptional, offer.Prestige);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_save_holding_an_out_of_order_explore_offer_has_it_withdrawn_and_the_right_one_offered_while_an_accepted_one_stays()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var engine = NewEngine();
        engine.Book.Milestones.AddRange(new[] { "Launch", "Space", "Orbit:Home" });
        engine.RefreshOffers(1000.0, true);
        // The old order offered a planet first: make the pool as an old save held it.
        var offer = engine.Offered.Single(c => c.TypeName == ContractTypes.Explore);
        offer.Milestone = "Flyby:Hot";
        offer.Body = "Hot";
        engine.Tick(1001.0);
        var explores = engine.Offered.Where(c => c.TypeName == ContractTypes.Explore).ToList();
        Assert.Single(explores);
        Assert.Equal("Flyby:Moon", explores[0].Milestone);

        // An accepted out-of-order contract is left alone.
        Assert.Null(engine.Accept(explores[0].Id, 1002.0));
        explores[0].Milestone = "Flyby:Hot";
        engine.Tick(1003.0);
        Assert.Contains(engine.Active, c => c.TypeName == ContractTypes.Explore && c.Milestone == "Flyby:Hot");
    }

    private static CrewRoster RosterWithTourist()
    {
        var roster = CrewRoster.Default();
        roster.Add(new CrewMember("Tilly Tourist", CrewRole.Tourist, CrewStatus.Available, SaveType: "Tourist"));
        return roster;
    }

    [Fact]
    public void A_seats_list_offers_empty_first_then_the_default_the_professions_and_the_tourists()
    {
        var crew = new EditorCrewAssignment(RosterWithTourist()) { StarsOf = _ => "***" };
        var options = crew.Options(0, 0);
        Assert.Equal(EditorCrewAssignment.Empty, options[0]);
        Assert.Equal(EditorCrewAssignment.Auto, options[1]);
        Assert.Equal("Tilly Tourist", options[^1]);
        Assert.Equal(crew.Eligible().Count + 2, options.Count);
        Assert.Equal("Tilly Tourist (Tourist)", crew.Describe("Tilly Tourist")); // a tourist has no level
        Assert.EndsWith(" ***)", crew.Describe(crew.Eligible()[0]));
    }

    /// <summary>Choosing from a seat's list: empty empties the seat and the manifest leaves it unfilled; a tourist picked seats them and comes off the other seats' lists.</summary>
    [Fact]
    public void Choosing_from_the_list_empties_a_seat_or_seats_a_tourist_who_leaves_the_other_seats_lists()
    {
        var crew = new EditorCrewAssignment(CrewRoster.Default());
        var first = crew.Eligible()[0];
        Assert.True(crew.Set(3, 0, 2, first));
        Assert.True(crew.Set(3, 1, 2, EditorCrewAssignment.Auto));
        Assert.True(crew.Set(3, 0, 2, EditorCrewAssignment.Empty));
        Assert.Equal(EditorCrewAssignment.Empty, crew.SeatsOf(3, 2)[0]);
        Assert.Empty(crew.Manifest()![3]);

        var tourists = new EditorCrewAssignment(RosterWithTourist());
        Assert.True(tourists.Set(3, 0, 2, "Tilly Tourist"));
        Assert.Equal(new[] { "Tilly Tourist" }, tourists.Manifest()![3]);
        Assert.DoesNotContain("Tilly Tourist", tourists.Options(3, 1));
        Assert.Contains("Tilly Tourist", tourists.Options(3, 0));
        Assert.False(tourists.Set(3, 1, 2, "Tilly Tourist"));
        Assert.True(tourists.Set(3, 0, 2, EditorCrewAssignment.Empty));
    }

    [Fact]
    public void The_default_fill_never_seats_a_tourist()
    {
        var roster = new CrewRoster(new[] { new CrewMember("Tilly Tourist", CrewRole.Tourist, CrewStatus.Available, SaveType: "Tourist") });
        var parts = new[] { new SeatPart("pod", 2, true) };
        Assert.Empty(CrewAssignment.DefaultFill(parts, roster));
        // A manifest that names the tourist does seat them.
        var seated = CrewAssignment.ApplyManifest(parts, roster, new Dictionary<string, IReadOnlyList<string>> { ["pod"] = new[] { "Tilly Tourist" } });
        Assert.Equal(new[] { "Tilly Tourist" }, seated["pod"]);
    }
}
