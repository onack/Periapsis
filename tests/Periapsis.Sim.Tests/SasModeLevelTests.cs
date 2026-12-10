// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1457: which stability-assist hold modes a craft's service level opens (public wiki, Pilot page; owner observation of the original).</summary>
public class SasModeLevelTests
{
    [Theory]
    [InlineData(0, StabilityHoldMode.Current, true)]
    [InlineData(0, StabilityHoldMode.Prograde, false)]
    [InlineData(1, StabilityHoldMode.Retrograde, true)]
    [InlineData(2, StabilityHoldMode.RadialIn, true)]
    [InlineData(2, StabilityHoldMode.Target, false)]
    [InlineData(3, StabilityHoldMode.AntiTarget, true)]
    [InlineData(5, StabilityHoldMode.Manoeuvre, true)]
    [InlineData(0, StabilityHoldMode.Up, false)]
    [InlineData(3, StabilityHoldMode.Up, true)]
    public void The_level_table(int level, StabilityHoldMode mode, bool allowed) =>
        Assert.Equal(allowed, SasModeLevels.Allows(level, mode));

    private static DemoFreePlaySession CareerPod(int extraXp)
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        s.GameMode = "Career";
        var d = DifficultyPresets.ForMode("Career");
        d.EnableKerbalExperience = true;
        s.Difficulty = d;
        var name = s.PrimaryCrew.Values.Single().Single();
        s.World.Roster.Update(name, m => m.WithPair("extraXP", extraXp.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        s.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(s.World.Vessels[0].Crew!));  // a new crew list makes the session read the level again
        s.Step(0.02);
        return s;
    }

    [Fact]
    public void A_level_zero_pilot_holds_only_the_attitude_and_a_refused_mode_is_not_set()
    {
        var s = CareerPod(0);
        Assert.Equal(0, s.SasServiceLevel);
        s.StabilityHoldMode = StabilityHoldMode.Prograde;
        Assert.Equal(StabilityHoldMode.Current, s.StabilityHoldMode);
        Assert.NotNull(s.HoldModeRefusal(StabilityHoldMode.Prograde));
        var snap = s.BuildFlightHudSnapshot()!.Value;
        Assert.Equal(HudText.HoldButtonState.Unavailable, HudText.HoldButton(StabilityHoldMode.Prograde, snap));
    }

    [Fact]
    public void A_level_three_pilot_opens_every_mode()
    {
        var s = CareerPod(16);
        Assert.Equal(3, s.SasServiceLevel);
        s.StabilityHoldMode = StabilityHoldMode.Manoeuvre;
        Assert.Equal(StabilityHoldMode.Manoeuvre, s.StabilityHoldMode);
        Assert.Null(s.HoldModeRefusal(StabilityHoldMode.Target));
    }

    [Fact]
    public void Losing_the_pilot_level_drops_the_active_mode_to_stability_assist()
    {
        var s = CareerPod(2);
        Assert.Equal(1, s.SasServiceLevel);
        s.StabilityHoldMode = StabilityHoldMode.Retrograde;
        Assert.Equal(StabilityHoldMode.Retrograde, s.StabilityHoldMode);
        var name = s.PrimaryCrew.Values.Single().Single();
        s.World.Roster.Update(name, m => m.WithPair("extraXP", "0"));
        s.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(s.World.Vessels[0].Crew!));
        s.Step(0.02);
        Assert.Equal(0, s.SasServiceLevel);
        Assert.Equal(StabilityHoldMode.Current, s.StabilityHoldMode);
    }
}
