// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Owner decision 2026-11-02: in career a manoeuvre node needs the Tracking Station and Mission Control both at level 2 or higher; sandbox is never gated.</summary>
public class ManeuverNodeGateTests
{
    private const string Fixture = """
        TrackingStation 1 patchedConics no
        TrackingStation 2 patchedConics yes
        MissionControl 1 flightPlanning no
        MissionControl 2 flightPlanning yes
        """;

    private static DemoFreePlaySession Session(int tracking, int control)
    {
        var table = FacilityLimitsTable.Parse(Fixture, "[test fixture]", out _);
        var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        state.FacilityLevels![FacilityBuildings.TrackingStation] = tracking;
        state.FacilityLevels[FacilityBuildings.MissionControl] = control;
        var account = new FundsAccount(state, () => DifficultyPresets.ForMode("Career"));
        var session = TestCraftHelper.CreateSession();
        session.GameMode = "Career";
        session.Facilities = new FacilityLevels("Career", state, 3, FacilityPrices.Of(new Dictionary<string, double[]>()), account, null, table);
        return session;
    }

    [Fact]
    public void Both_buildings_at_level_two_allow_a_node_and_sandbox_is_never_gated()
    {
        Assert.Null(Session(2, 2).ManeuverFacilityRefusal());
        Assert.Null(Session(3, 3).ManeuverFacilityRefusal());
        var sandbox = TestCraftHelper.CreateSession();
        sandbox.GameMode = "Sandbox";
        Assert.Null(sandbox.ManeuverFacilityRefusal());
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Either_building_at_level_one_refuses_and_the_message_names_both(int tracking, int control)
    {
        var why = Session(tracking, control).ManeuverFacilityRefusal();
        Assert.NotNull(why);
        Assert.Contains("Tracking Station", why);
        Assert.Contains("Mission Control", why);
    }

}
