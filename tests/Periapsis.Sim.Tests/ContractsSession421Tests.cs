// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 421: the session's side of reputation and contracts, on the demo session (one probe in a circular orbit of a body named Home, the pad body).</summary>
public class ContractsSession421Tests
{
    internal const string BodiesText = """
        BODY
        {
            id = 10
            name = Star
            mu = 1.17e18
            radius = 2.6e8
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 20
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 8.4e7
            parent = 10
            sma = 1.35e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        BODY
        {
            id = 30
            name = Moon
            mu = 6.5138e10
            radius = 200000
            soi = 2.43e6
            parent = 20
            sma = 1.2e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 1.7
            epoch = 0
        }
        """;

    internal static (DemoFreePlaySession Session, CareerState State) CareerSession(string mode = GameModeRules.Career, double funds = 50_000)
    {
        var s = TestCraftHelper.CreateSession(bodyId: 20, bodiesConfigText: BodiesText);
        s.GameMode = mode;
        s.Difficulty = DifficultyPresets.ForMode(mode);
        s.ContractCatalogue = ContractsCatalogue.FromText(ContractFixture.CatalogueText, ContractFixture.AgentsText);
        var state = new CareerState { Funds = funds };
        if (GameModeRules.HasFunds(mode))
            s.Funds = new FundsAccount(state, () => s.Difficulty);
        s.BindContracts(state, 5, null);
        if (s.Contracts is { } engine)
            engine.Tuning.OfferTarget = 40; // every eligible type gets an offer, so a test can ask for the one it needs
        return (s, state);
    }

    private static void RecordCrewLoss(DemoFreePlaySession s, params string[] names)
    {
        var method = typeof(DemoFreePlaySession).GetMethod("RecordCrewLoss", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        method.Invoke(s, new object?[] { names.ToList(), "Ship" });
    }

    [Fact]
    public void A_career_game_binds_reputation_and_contracts_and_sandbox_and_science_do_not_and_no_definitions_bind_nothing()
    {
        var (career, _) = CareerSession();
        Assert.True(career.ContractsActive);
        Assert.True(career.ReputationActive);
        Assert.NotNull(career.Rewards);
        foreach (var mode in new[] { GameModeRules.Sandbox, GameModeRules.Science })
        {
            var (s, state) = CareerSession(mode, 0);
            Assert.False(s.ContractsActive);
            Assert.False(s.ReputationActive);
            Assert.Null(s.Contracts);
            Assert.NotNull(s.AcceptContract(1));
            Assert.Equal(0, s.RefreshContractOffers());
            s.AddReputation(100);
            Assert.Equal(0.0, state.Reputation, 9);
            Assert.Null(state.Contracts);
        }
        // Without the install's definitions nothing is bound.
        var bare = TestCraftHelper.CreateSession();
        bare.GameMode = GameModeRules.Career;
        bare.BindContracts(new CareerState(), 1, null);
        Assert.Null(bare.Contracts);
        Assert.Null(bare.Reputation);
    }

    [Fact]
    public void The_observation_of_the_vessel_reads_body_situation_altitude_orbit_and_parts()
    {
        var (s, _) = CareerSession();
        var obs = Assert.Single(s.BuildContractObservations());
        Assert.Equal("Home", obs.Body);
        Assert.Equal(ContractSituation.Orbiting, obs.Situation);
        Assert.InRange(obs.AltitudeMetres, DemoFreePlaySession.DefaultAltitudeMetres - 1000, DemoFreePlaySession.DefaultAltitudeMetres + 1000);
        Assert.InRange(obs.PeriapsisAltitude!.Value, DemoFreePlaySession.DefaultAltitudeMetres - 2000, DemoFreePlaySession.DefaultAltitudeMetres + 2000);
        Assert.InRange(obs.ApoapsisAltitude!.Value, DemoFreePlaySession.DefaultAltitudeMetres - 2000, DemoFreePlaySession.DefaultAltitudeMetres + 2000);
        Assert.False(obs.IsPerson);
        Assert.Equal(2, obs.Parts.Count);
        Assert.All(obs.ActivatedParts, a => Assert.Contains(a, obs.Parts)); // the parts the first stage fired
        Assert.InRange(obs.SpeedMetresPerSecond, 1000.0, 20000.0);
    }

    /// <summary>Plan 507: a craft placed on the pad reads as prelaunch while it settles, one on the runway as landed through the settle; neither fires the launch milestone.</summary>
    [Fact]
    public void Plan507_a_craft_placed_on_the_pad_or_the_runway_reads_as_prelaunch_or_landed_and_does_not_fire_the_launch_milestone()
    {
        {
            var (s, state) = CareerSession();
            s.RepinPrimaryToPad();
            var obs = Assert.Single(s.BuildContractObservations(), o => !o.IsPerson);
            Assert.Equal(ContractSituation.PreLaunch, obs.Situation);
            s.Contracts!.Observe(s.World.UniversalTime, new[] { obs });
            Assert.DoesNotContain("Launch", state.Contracts!.Milestones);
        }
        {
            var (s, state) = CareerSession();
            s.RepinPrimaryToPad();
            // Runway-like: no deck latch, and the settle reads as airborne for a moment.
            typeof(DemoFreePlaySession).GetField("_standingOnPadDeck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, false);
            typeof(DemoFreePlaySession).GetProperty("IsLanded")!.SetValue(s, false);
            var obs = Assert.Single(s.BuildContractObservations(), o => !o.IsPerson);
            Assert.Equal(ContractSituation.Landed, obs.Situation);
            s.Contracts!.Observe(s.World.UniversalTime, new[] { obs });
            Assert.DoesNotContain("Launch", state.Contracts!.Milestones);
        }
    }

    [Fact]
    public void Stepping_the_session_reaches_the_orbit_milestone_and_pays_it_through_the_one_reward_function()
    {
        var (s, state) = CareerSession();
        var funds = state.Funds;
        var applied = new List<AppliedReward>();
        s.Rewards!.Applied += applied.Add;
        s.Step(1.0);
        s.Step(1.0);
        s.Step(1.0);
        var milestones = state.Contracts!.Milestones;
        Assert.Contains("Orbit:Home", milestones);
        Assert.Contains("Launch", milestones);
        Assert.Contains("Space", milestones);
        // Each at the home share 0.2 of plan 782's price (50,000 x goal: launch 0.15, space 0.6, orbit 1.0); three milestones.
        Assert.Equal(funds + 1500.0 + 6000.0 + 10000.0, state.Funds, 6);
        Assert.Equal(3, applied.Count);
        Assert.True(state.Reputation > 0.0);
        // Once only.
        s.Step(1.0);
        Assert.Equal(3, state.Contracts.Milestones.Count);
    }

    [Fact]
    public void A_death_costs_reputation_for_each_person_and_a_terminated_vessel_costs_none()
    {
        var (s, state) = CareerSession();
        state.Reputation = 100;
        // Recovery's reputation failure value in the fixture's catalogue is 15 per person.
        RecordCrewLoss(s, "A");
        Assert.Equal(85.0, state.Reputation, 9);
        RecordCrewLoss(s, "B", "C");
        Assert.Equal(55.0, state.Reputation, 9);
        Assert.Equal("CrewLoss", state.ReputationLog.Last().Reason);
        // Nobody lost: nothing.
        RecordCrewLoss(s);
        Assert.Equal(55.0, state.Reputation, 9);
    }

    [Fact]
    public void A_stranded_person_is_placed_in_orbit_on_rails_and_taken_away_again()
    {
        var (s, _) = CareerSession();
        var before = s.World.Vessels.Count;
        Assert.True(s.SpawnStrandedPerson("Test Person", "Home", 150_000));
        Assert.Equal(before + 1, s.World.Vessels.Count);
        var entry = s.World.Vessels[s.World.Vessels.Count - 1];
        Assert.Equal(Periapsis.Sim.World.VesselKind.Eva, entry.Kind);
        Assert.Equal(CrewStatus.Eva, s.Roster.Find("Test Person")!.Status);
        var seen = s.BuildContractObservations().Single(o => o.Name == "Test Person");
        Assert.True(seen.IsPerson);
        Assert.Equal(ContractSituation.Orbiting, seen.Situation);
        Assert.InRange(seen.AltitudeMetres, 149_000, 151_000);
        Assert.False(s.SpawnStrandedPerson("X", "Nowhere", 1000));
        s.RemoveStrandedPerson("Test Person");
        Assert.Equal(before, s.World.Vessels.Count);
        Assert.Null(s.Roster.Find("Test Person"));
    }

    [Fact]
    public void A_rescue_accepted_through_the_session_places_its_person_and_completes_when_they_are_recovered()
    {
        var (s, state) = CareerSession();
        s.Step(1.0);
        s.Step(1.0); // the orbit milestone opens rescues
        s.RefreshContractOffers();
        var rescue = s.Contracts!.Offered.FirstOrDefault(o => o.TypeName == ContractTypes.Recovery);
        Assert.NotNull(rescue);
        var person = rescue!.Parameters[0].PersonName!;
        var vessels = s.World.Vessels.Count;
        Assert.Null(s.AcceptContract(rescue.Id));
        Assert.Equal(vessels + 1, s.World.Vessels.Count);
        Assert.Equal(CrewStatus.Eva, s.Roster.Find(person)!.Status);
        Assert.Equal(ContractState.Active, rescue.State);
        s.Contracts.OnRecovered(new[] { person }, "Rescuer", s.UniversalTime);
        Assert.Equal(ContractState.Completed, rescue.State);

        // A cancelled rescue takes its person away through the session.
        var (c, _) = CareerSession();
        c.Step(1.0);
        c.Step(1.0);
        c.RefreshContractOffers();
        var cancel = c.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Recovery);
        var vesselsBefore = c.World.Vessels.Count;
        Assert.Null(c.AcceptContract(cancel.Id));
        Assert.Null(c.CancelContract(cancel.Id));
        Assert.Equal(vesselsBefore, c.World.Vessels.Count);
    }

    [Fact]
    public void A_revert_to_launch_puts_the_reputation_and_contracts_back()
    {
        var (s, state) = CareerSession();
        s.Step(1.0);
        s.Step(1.0);
        s.RefreshContractOffers();
        var flag = s.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Flag);
        var record = s.RecordLaunch("Craft", "path", "text", "VAB", SpawnSite.Pad, null);
        var reputation = state.Reputation;
        var snapshot = state.Contracts!.ToJson();
        Assert.Null(s.AcceptContract(flag.Id));
        s.AddReputation(40);
        Assert.NotEqual(snapshot, state.Contracts.ToJson());
        s.RestoreLaunchClock(record);
        Assert.Equal(reputation, state.Reputation, 9);
        Assert.Equal(snapshot, state.Contracts.ToJson());
        // Leaving for the building forgets the mark.
        s.DiscardFlightForEditor(record);
        Assert.Null(state.LaunchReputation);
        Assert.Null(state.LaunchContracts);
    }

    [Fact]
    public void Plan519_a_revert_after_a_crew_death_leaves_no_log_line_message_or_toast_and_the_values_as_at_launch()
    {
        var (s, state) = CareerSession();
        state.Reputation = 100;
        s.Messages.Post(0, Periapsis.Sim.Messages.MessageCategory.General, Periapsis.Sim.Messages.MessageSeverity.Info, "before launch");
        var record = s.RecordLaunch("Craft", "path", "text", "VAB", SpawnSite.Pad, null);
        var funds = state.Funds;
        var logBefore = state.ReputationLog.Count;
        var messagesBefore = s.Messages.Count;
        RecordCrewLoss(s, "A", "B");
        Assert.True(state.Reputation < 100.0);
        Assert.True(state.ReputationLog.Count > logBefore);
        Assert.True(s.Messages.Count > messagesBefore);
        s.RestoreLaunchClock(record);
        Assert.Equal(100.0, state.Reputation, 9);
        Assert.Equal(funds, state.Funds, 9);
        Assert.Equal(logBefore, state.ReputationLog.Count);
        Assert.DoesNotContain(state.ReputationLog, e => e.Reason == "Revert" || e.Reason == "CrewLoss");
        Assert.Equal(messagesBefore, s.Messages.Count);
        Assert.Empty(s.TakeCareerToasts());
        // A second revert from the same mark reads the same.
        RecordCrewLoss(s, "C");
        s.RestoreLaunchClock(record);
        Assert.Equal(100.0, state.Reputation, 9);
        Assert.Equal(logBefore, state.ReputationLog.Count);
    }

    [Fact]
    public void The_debug_cheats_move_reputation_and_remake_the_offers()
    {
        var (s, state) = CareerSession();
        s.AddReputation(50);
        Assert.Equal(50.0, state.Reputation, 9);
        s.AddReputation(-80);
        Assert.Equal(-30.0, state.Reputation, 9);
        s.Step(1.0);
        var first = s.Contracts!.Offered.Select(o => o.Id).ToList();
        Assert.NotEmpty(first);
        s.RefreshContractOffers();
        Assert.NotEmpty(s.Contracts.Offered);
        Assert.DoesNotContain(s.Contracts.Offered, o => first.Contains(o.Id));
    }

    [Fact]
    public void Flags_science_and_recovery_events_reach_the_engine()
    {
        var (s, state) = CareerSession();
        s.Step(1.0);
        s.Step(1.0);
        s.Contracts!.OnFlagPlanted("Home", s.UniversalTime);
        Assert.Contains("Flag:Home", state.Contracts!.Milestones);
        var ev = new Periapsis.Sim.Science.ScienceEvent(Periapsis.Sim.Science.ScienceEventKind.Transmitted, s.UniversalTime, "V", "p", "subj", "exp", "Home", Periapsis.Sim.Science.ScienceSituation.InSpaceLow, 1, 1);
        // The event is a field-like event: invoke through its backing delegate.
        var handler = (MulticastDelegate?)typeof(DemoFreePlaySession).GetField("ScienceEventRaised", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(s);
        Assert.NotNull(handler);
        handler!.DynamicInvoke(ev);
        Assert.Contains("Science:Home", state.Contracts.Milestones);
    }

    // ---- contract-provided parts ----------------------------------------------------------------------------------------------------

    private const string TreeText = """
        TechTree
        {
            RDNode { id = start
                title = Start
                cost = 0
                pos = 0,0,0 }
            RDNode { id = a
                title = Alpha
                cost = 5
                anyToUnlock = False
                pos = 1,0,0
                Parent { parentID = start } }
        }
        """;

    [Fact]
    public void A_part_an_active_test_contract_hands_out_is_available_whatever_the_tree_says()
    {
        var tree = TechTreeCatalogue.FromText(TreeText);
        var state = TechState.NewGame(tree);
        var parts = PartCatalogue.FromText("PART\n{\n\tname = engineX\n\tTechRequired = a\n}\n");
        var availability = new PartAvailability(() => tree, () => state, () => true);
        var part = parts.ByName["engineX"];
        Assert.False(availability.IsAvailable(part));
        var provided = false;
        availability.ContractProvides = name => provided && name == "engineX";
        Assert.False(availability.IsAvailable(part));
        provided = true;
        Assert.True(availability.IsAvailable(part));
        Assert.Null(availability.LockOf(part));
    }
}
