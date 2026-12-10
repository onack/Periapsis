// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 733: what a revert puts back. The tourists of an accepted tour stay in the roster, and a new launch starts with no node and no burn.</summary>
public class Revert733Tests
{
    private static (DemoFreePlaySession S, CareerState State, Contract Tour) TourSession()
    {
        var (s, state) = ContractsSession421Tests.CareerSession();
        Assert.True(s.AddTourists(new[] { "Tina Tourist", "Tom Tourist" }));
        var tour = new Contract
        {
            Id = state.Contracts!.NextId++,
            TypeName = ContractTypes.Tour,
            Body = "Home",
            State = ContractState.Active,
            AcceptedUt = 0.0,
            SpawnedPeople = new List<string> { "Tina Tourist", "Tom Tourist" },
            Rewards = new ContractRewards { RewardFunds = 1000 },
        };
        state.Contracts.Contracts.Add(tour);
        return (s, state, tour);
    }

    private static void Seat(DemoFreePlaySession s)
    {
        s.World.Roster.SetStatus("Tina Tourist", CrewStatus.Assigned);
        s.World.Roster.SetStatus("Tom Tourist", CrewStatus.Assigned);
        s.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { "Tina Tourist", "Tom Tourist" } });
    }

    [Fact]
    public void A_launch_from_a_roster_saved_before_the_tour_was_accepted_still_has_the_tourists_and_so_does_the_revert_record()
    {
        var (s, _, tour) = TourSession();
        // The game's persistent save was written before the tour was accepted: its roster has no tourists.
        var (other, _) = ContractsSession421Tests.CareerSession();
        var staleText = other.World.ToFlightSaveText();
        Assert.Null(other.Roster.Find("Tina Tourist"));
        Assert.Null(s.UseGameRosterForLaunch(null, "game", staleText));
        Assert.NotNull(s.Roster.Find("Tina Tourist"));
        Assert.NotNull(s.Roster.Find("Tom Tourist"));
        Seat(s);
        var record = s.RecordLaunch("Craft", "path", "text", "VAB", SpawnSite.Pad, null);
        s.Step(1.0);
        s.RestoreLaunchClock(record);
        s.RestoreLaunchCrew(record);
        Assert.Equal(ContractState.Active, tour.State);
        Assert.NotNull(s.Roster.Find("Tina Tourist"));
        Assert.NotNull(s.Roster.Find("Tom Tourist"));
        Assert.Equal(CrewRole.Tourist, s.Roster.Find("Tina Tourist")!.Role);
        Assert.Contains(s.Contracts!.Active, c => c.SpawnedPeople.Count == 2);
    }

    [Fact]
    public void A_new_launch_starts_with_no_node_and_no_burn()
    {
        var (s, _) = ContractsSession421Tests.CareerSession();
        Assert.True(s.TryAddManoeuvreNode(100.0, 0.0, 0.0, out _));
        Assert.True(s.ManoeuvrePlan.Count > 0);
        // What a spawn at a site calls (the method is internal).
        typeof(DemoFreePlaySession).GetMethod("ResetControlSwitchesForNewLaunch", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(s, null);
        Assert.Equal(0, s.ManoeuvrePlan.Count);
        var snapshot = s.BuildFlightHudSnapshot()!.Value;
        Assert.False(snapshot.BurnActive);
        Assert.Null(snapshot.ManoeuvreNodeRemainingDeltaV);
        var model = new BurnBarModel();
        model.Update(snapshot);
        Assert.Null(model.TimerArcFraction);
    }

    [Fact]
    public void A_revert_to_the_building_keeps_the_tourists_too()
    {
        var (s, _, _) = TourSession();
        Seat(s);
        var record = s.RecordLaunch("Craft", "path", "text", "VAB", SpawnSite.Pad, null);
        s.DiscardFlightForEditor(record);
        Assert.NotNull(s.Roster.Find("Tina Tourist"));
        Assert.Equal(CrewStatus.Available, s.Roster.Find("Tom Tourist")!.Status);
        Assert.Contains(s.Contracts!.Active, c => c.SpawnedPeople.Count == 2);
    }
}
