// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 426: the session's side of the new contract types, on the demo session of <see cref="ContractsSession421Tests"/> (one probe in a circular orbit of the pad body) with the plan 426 catalogue.</summary>
public class ContractsSession426Tests
{
    private static (DemoFreePlaySession Session, CareerState State) Session()
    {
        var (s, state) = ContractsSession421Tests.CareerSession();
        s.ContractCatalogue = ContractsCatalogue.FromText(ContractFixture426.CatalogueText, ContractFixture.AgentsText);
        return (s, state);
    }

    private static Contract Add(CareerState state, Contract c)
    {
        c.Id = state.Contracts!.NextId++;
        c.State = ContractState.Active;
        c.AcceptedUt = 0.0;
        state.Contracts.Contracts.Add(c);
        return c;
    }

    [Fact]
    public void The_observation_carries_the_type_the_position_the_resources_and_what_the_parts_can_do()
    {
        var (s, _) = Session();
        var obs = Assert.Single(s.BuildContractObservations());
        Assert.Equal("Ship", obs.VesselType);
        Assert.NotNull(obs.BodyFixed);
        Assert.InRange(obs.BodyFixed!.Value.Magnitude, 600_000 + DemoFreePlaySession.DefaultAltitudeMetres - 5000, 600_000 + DemoFreePlaySession.DefaultAltitudeMetres + 5000);
        Assert.NotNull(obs.Resources);
        Assert.NotEmpty(obs.Resources!);
        Assert.NotNull(obs.Capabilities);
        Assert.Equal(0, obs.CrewCapacity); // the test craft has no seats
        Assert.Null(s.SetVesselTypeTo(0, "Station"));
        Assert.Equal("Station", Assert.Single(s.BuildContractObservations()).VesselType);
    }

    /// <summary>Tourists join the roster on accepting and leave it when the tour is over; a tourist no active tour holds leaves the roster even when the removal was forgotten (plan 744), and regular crew stays.</summary>
    [Fact]
    public void Tourists_join_the_roster_on_accepting_and_leave_it_when_the_tour_is_over_or_no_tour_holds_them()
    {
        {
            var (t, _) = Session();
            Assert.True(t.AddTourists(new[] { "Tina Tourist", "Tom Tourist" }));
            var tina = t.Roster.Find("Tina Tourist")!;
            Assert.Equal(CrewRole.Tourist, tina.Role);
            Assert.Equal(CrewStatus.Available, tina.Status);
            Assert.True(tina.IsAssignable);
            // Adding again changes nothing; a name that is somebody else's is refused.
            Assert.True(t.AddTourists(new[] { "Tina Tourist" }));
            t.World.Roster.Add(new CrewMember("Pat Pilot", CrewRole.Pilot, CrewStatus.Available));
            Assert.False(t.AddTourists(new[] { "Pat Pilot" }));
            // A tourist aboard something stays until back; the others go.
            t.World.Roster.SetStatus("Tom Tourist", CrewStatus.Assigned);
            t.RemoveTourists(new[] { "Tina Tourist", "Tom Tourist", "Pat Pilot" });
            Assert.Null(t.Roster.Find("Tina Tourist"));
            Assert.NotNull(t.Roster.Find("Tom Tourist"));
            Assert.NotNull(t.Roster.Find("Pat Pilot"));
        }

        // Plan 744: the pending removal is memory only (lost by a save and load); the sweep reads the contracts instead.
        var (s, state) = Session();
        Assert.True(s.AddTourists(new[] { "Tina Tourist", "Tom Tourist" }));
        s.World.Roster.Add(new CrewMember("Pat Pilot", CrewRole.Pilot, CrewStatus.Available));
        var tour = Add(state, new Contract { TypeName = ContractTypes.Tour, Body = "Home", TitleKey = ContractTextKeys.TourTitle });
        tour.SpawnedPeople = new List<string> { "Tom Tourist" };
        s.Step(1.0);
        s.Step(1.0);
        Assert.Null(s.Roster.Find("Tina Tourist"));
        Assert.NotNull(s.Roster.Find("Tom Tourist"));
        Assert.NotNull(s.Roster.Find("Pat Pilot"));
        tour.State = ContractState.Completed;
        tour.SpawnedPeople = new List<string>();
        s.Step(1.0);
        s.Step(1.0);
        Assert.Null(s.Roster.Find("Tom Tourist"));
        Assert.NotNull(s.Roster.Find("Pat Pilot"));
    }

    [Fact]
    public void A_survey_waypoint_under_the_vessel_completes_from_the_experiment_event()
    {
        var (s, state) = Session();
        var here = Assert.Single(s.BuildContractObservations());
        var (latitude, longitude, _) = BodyFixedFrame.ToSpherical(here.BodyFixed!.Value);
        var c = Add(state, new Contract
        {
            TypeName = ContractTypes.Survey,
            Body = "Home",
            TitleKey = ContractTextKeys.SurveyTitleOne,
            Parameters =
            {
                new ContractParameter
                {
                    Id = 1,
                    Kind = ParameterKind.SurveyPoint,
                    Body = "Home",
                    Latitude = latitude * 180.0 / System.Math.PI,
                    Longitude = longitude * 180.0 / System.Math.PI,
                    RangeMetres = 15000.0,
                    Band = WaypointBand.High,
                    BandThreshold = 1000.0,
                    ExperimentId = "barometerScan",
                    TitleKey = ContractTextKeys.SurveyTitleOne,
                },
            },
            Rewards = new ContractRewards { RewardFunds = 1000 },
        });
        var name = s.World.Vessels[0].Vessel.Name;
        Assert.False(string.IsNullOrEmpty(name));
        var method = typeof(DemoFreePlaySession).GetMethod("OnScienceForContracts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        // Another experiment does nothing; the waypoint's experiment, run over the site, completes it.
        method.Invoke(s, new object?[] { new ScienceEvent(ScienceEventKind.Collected, s.UniversalTime, name!, "p", "subject", "evaReport", "Home", ScienceSituation.InSpaceLow, 1.0, 0.0) });
        Assert.Equal(ContractState.Active, c.State);
        method.Invoke(s, new object?[] { new ScienceEvent(ScienceEventKind.Collected, s.UniversalTime, name!, "p", "subject", "barometerScan", "Home", ScienceSituation.InSpaceLow, 1.0, 0.0) });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void A_station_contract_is_met_by_the_session_s_vessel_once_its_type_is_station()
    {
        var (s, state) = Session();
        var c = Add(state, new Contract
        {
            TypeName = ContractTypes.Station,
            Body = "Home",
            TitleKey = ContractTextKeys.StationTitle,
            Parameters =
            {
                new ContractParameter { Id = 1, Kind = ParameterKind.BuildVessel, Body = "Home", VesselType = "Station", Goal = SituationGoal.Orbit, Count = 0, TitleKey = ContractTextKeys.BuildParameter },
                new ContractParameter { Id = 2, Kind = ParameterKind.HasResource, ResourceName = "NoSuchResource", Amount = 1.0, TitleKey = ContractTextKeys.ResourceParameter },
            },
            Rewards = new ContractRewards { RewardFunds = 1000 },
        });
        s.Step(1.0);
        s.Step(1.0);
        Assert.Equal(ContractState.Active, c.State); // a Ship, and without the resource
        Assert.Null(s.SetVesselTypeTo(0, "Station"));
        s.Step(1.0);
        s.Step(1.0);
        Assert.Equal(ContractState.Active, c.State); // a Station, but the resource is not aboard
        var resource = Assert.Single(s.BuildContractObservations()).Resources!.First();
        c.Parameters[1].ResourceName = resource.Key;
        c.Parameters[1].Amount = resource.Value * 0.5;
        s.Step(1.0);
        s.Step(1.0);
        Assert.Equal(ContractState.Completed, c.State);
    }
}
