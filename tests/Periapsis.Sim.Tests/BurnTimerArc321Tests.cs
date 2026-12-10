// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 321: the navball burn-timer arc fills toward the burn and drains through it (values worked out by hand).</summary>
public class BurnTimerArc321Tests
{
    [Theory]
    [InlineData(60.0, 0.0)]
    [InlineData(30.0, 0.5)]
    [InlineData(0.0, 1.0)]
    [InlineData(300.0, 0.0)]
    public void Fills_as_the_burn_start_approaches(double countdown, double expected) =>
        Assert.Equal(expected, BurnInfo.TimerArcFraction(false, countdown, null, null), 9);

    [Theory]
    [InlineData(400.0, 1.0)]
    [InlineData(100.0, 0.25)]
    [InlineData(0.0, 0.0)]
    public void Drains_with_the_dv_still_to_fly(double remaining, double expected) =>
        Assert.Equal(expected, BurnInfo.TimerArcFraction(true, -10.0, remaining, 400.0), 9);

    [Fact]
    public void Is_zero_with_no_timing_and_null_in_the_model_without_a_node()
    {
        Assert.Equal(0.0, BurnInfo.TimerArcFraction(false, null, null, null), 9);
        var model = new BurnBarModel();
        model.Update(new FlightHudSnapshot());
        Assert.Null(model.TimerArcFraction);
        model.Update(new FlightHudSnapshot { ManoeuvreNodeRemainingDeltaV = 400.0, BurnCountdownSeconds = 30.0, BurnDurationSeconds = 20.0 });
        Assert.Equal(0.5, model.TimerArcFraction!.Value, 9);
    }
}
