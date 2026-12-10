// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for <see cref="FlightInputRules"/> (plan 259). Every expected value is written out by hand: 45 degrees per second
/// is pi/4 = 0.78539816339744828 rad/s, the ramp is 1 per second, and the warp ladder is 1 2 3 4 5 10 20 50 100 200 500 1000.
/// </summary>
public class FlightInputRulesTests
{
    private const double QuarterPi = 0.78539816339744828;
    private const double Eps = 1e-12;

    private static void Near(double expected, double actual) => Assert.InRange(actual, expected - Eps, expected + Eps);

    [Fact]
    public void Throttle_up_ramps_one_per_second_from_zero_and_from_a_middle_value()
    {
        var r = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleUpHeld = true, DeltaTime = 0.5, PreviousThrottle = 0 });
        Near(0.5, r.Throttle);
        var quarter = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleUpHeld = true, DeltaTime = 0.25, PreviousThrottle = 0.5 });
        Near(0.75, quarter.Throttle);
    }

    [Fact]
    public void Throttle_clamps_at_one_and_at_zero()
    {
        var up = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleUpHeld = true, DeltaTime = 0.75, PreviousThrottle = 0.5 });
        Near(1.0, up.Throttle);
        var down = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleDownHeld = true, DeltaTime = 0.5, PreviousThrottle = 0.2 });
        Near(0.0, down.Throttle);
    }

    [Fact]
    public void Throttle_up_and_down_together_cancel_and_no_keys_leave_it_unchanged()
    {
        var r = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleUpHeld = true, ThrottleDownHeld = true, DeltaTime = 0.1, PreviousThrottle = 0.4 });
        Near(0.4, r.Throttle);
        Near(0.37, FlightInputRules.Evaluate(new FlightInputFrame { DeltaTime = 1.0, PreviousThrottle = 0.37 }).Throttle);
    }

    [Fact]
    public void Throttle_max_and_cut_win_over_a_held_ramp_key()
    {
        var max = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleDownHeld = true, ThrottleMaxPressed = true, DeltaTime = 0.5, PreviousThrottle = 0.5 });
        Near(1.0, max.Throttle);
        var cut = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleUpHeld = true, ThrottleCutPressed = true, DeltaTime = 0.5, PreviousThrottle = 0.5 });
        Near(0.0, cut.Throttle);
    }

    [Fact]
    public void Throttle_ramp_and_attitude_rate_can_be_overridden()
    {
        var r = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleUpHeld = true, DeltaTime = 0.1, PreviousThrottle = 0 }, throttleRampPerSecond: 2.0);
        Near(0.2, r.Throttle);
        var a = FlightInputRules.Evaluate(new FlightInputFrame { PitchNoseDownHeld = true, RollPositiveHeld = true }, attitudeRateRadiansPerSecond: 0.5);
        Near(0.5, a.PitchRate);
        Near(0.5, a.RollRate);
    }

    [Fact]
    public void Pitch_nose_down_is_plus_45_degrees_per_second_and_nose_up_is_minus()
    {
        var down = FlightInputRules.Evaluate(new FlightInputFrame { PitchNoseDownHeld = true });
        Near(QuarterPi, down.PitchRate);
        var up = FlightInputRules.Evaluate(new FlightInputFrame { PitchNoseUpHeld = true });
        Near(-QuarterPi, up.PitchRate);
        Near(0.0, up.YawRate);
        Near(0.0, up.RollRate);
    }

    [Fact]
    public void Yaw_and_roll_positive_are_plus_and_negative_are_minus()
    {
        var r = FlightInputRules.Evaluate(new FlightInputFrame { YawPositiveHeld = true, RollNegativeHeld = true });
        Near(QuarterPi, r.YawRate);
        Near(-QuarterPi, r.RollRate);
        Near(0.0, r.PitchRate);
    }

    [Fact]
    public void Opposite_attitude_keys_cancel()
    {
        var r = FlightInputRules.Evaluate(new FlightInputFrame
        {
            PitchNoseDownHeld = true, PitchNoseUpHeld = true,
            YawPositiveHeld = true, YawNegativeHeld = true,
            RollPositiveHeld = true, RollNegativeHeld = true,
        });
        Near(0.0, r.PitchRate);
        Near(0.0, r.YawRate);
        Near(0.0, r.RollRate);
    }

    [Fact]
    public void Translate_axes_are_plus_or_minus_one_and_cancel_when_both_held()
    {
        var r = FlightInputRules.Evaluate(new FlightInputFrame
        {
            TranslateRightPositiveHeld = true,
            TranslateUpNegativeHeld = true,
            TranslateForwardPositiveHeld = true, TranslateForwardNegativeHeld = true,
        });
        Near(1.0, r.TranslateRight);
        Near(-1.0, r.TranslateUp);
        Near(0.0, r.TranslateForward);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(100, 200)]
    [InlineData(1000, 10000)]
    [InlineData(100000, 100000)]
    public void Warp_faster_steps_one_entry_up_the_ladder_and_stops_at_the_top(double from, double expected)
    {
        Near(expected, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = from, WarpFasterPressed = true }).Warp);
    }

    [Theory]
    [InlineData(100000, 10000)]
    [InlineData(10, 5)]
    [InlineData(1, 1)]
    public void Warp_slower_steps_one_entry_down_the_ladder_and_stops_at_one(double from, double expected)
    {
        Near(expected, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = from, WarpSlowerPressed = true }).Warp);
    }

    [Fact]
    public void Warp_reset_goes_to_one_and_beats_faster_and_faster_with_slower_stays_on_the_same_entry()
    {
        Near(1.0, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = 100, WarpResetPressed = true }).Warp);
        Near(1.0, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = 100, WarpResetPressed = true, WarpFasterPressed = true }).Warp);
        Near(20.0, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = 20, WarpFasterPressed = true, WarpSlowerPressed = true }).Warp);
    }

    [Fact]
    public void Warp_between_ladder_entries_is_kept_without_a_key_and_snaps_to_the_nearest_entry_on_a_key()
    {
        // 7 lies between 5 and 10 and is nearer to 5 (distance 2 against 3).
        Near(7.0, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = 7 }).Warp);
        Near(10.0, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = 7, WarpFasterPressed = true }).Warp);
        Near(4.0, FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = 7, WarpSlowerPressed = true }).Warp);
    }

    [Fact]
    public void An_empty_frame_at_warp_one_changes_nothing()
    {
        var r = FlightInputRules.Evaluate(new FlightInputFrame { CurrentWarp = 1.0 });
        Assert.Equal(new FlightInputResult(0, 0, 0, 0, 0, 0, 0, 1), r);
    }
}
