// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Time;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1494: the choice of the physics rate (pure function), its hysteresis, and the clock that follows a changing tick length.</summary>
public class DynamicPhysicsRateTests
{
    // ---- selector -------------------------------------------------------------------------------------------------

    [Fact]
    public void Empty_space_with_nothing_happening_wants_no_high_rate()
    {
        Assert.Equal(PhysicsRateReason.None, PhysicsRateSelector.Reasons(PhysicsRateInputs.Quiet));
    }

    [Theory]
    [InlineData(nameof(PhysicsRateInputs.SurfaceContact), PhysicsRateReason.Surface)]
    [InlineData(nameof(PhysicsRateInputs.NearSurface), PhysicsRateReason.Surface)]
    [InlineData(nameof(PhysicsRateInputs.InAtmosphere), PhysicsRateReason.Atmosphere)]
    [InlineData(nameof(PhysicsRateInputs.RcsFiring), PhysicsRateReason.Rcs)]
    [InlineData(nameof(PhysicsRateInputs.StageEvent), PhysicsRateReason.Staging)]
    [InlineData(nameof(PhysicsRateInputs.PlayerInput), PhysicsRateReason.Input)]
    [InlineData(nameof(PhysicsRateInputs.EngineChanging), PhysicsRateReason.EngineSpool)]
    [InlineData(nameof(PhysicsRateInputs.HoverActive), PhysicsRateReason.Hover)]
    [InlineData(nameof(PhysicsRateInputs.RoboticsMoving), PhysicsRateReason.Robotics)]
    [InlineData(nameof(PhysicsRateInputs.PartAnimating), PhysicsRateReason.PartAnimation)]
    [InlineData(nameof(PhysicsRateInputs.ThrustActive), PhysicsRateReason.Thrust)]
    [InlineData(nameof(PhysicsRateInputs.LinkedToVessel), PhysicsRateReason.LinkedVessel)]
    public void Each_trigger_alone_gives_its_reason(string flag, PhysicsRateReason expected)
    {
        var inputs = flag switch
        {
            nameof(PhysicsRateInputs.LinkedToVessel) => new PhysicsRateInputs(LinkedToVessel: true),
            nameof(PhysicsRateInputs.ThrustActive) => new PhysicsRateInputs(ThrustActive: true),
            nameof(PhysicsRateInputs.SurfaceContact) => new PhysicsRateInputs(SurfaceContact: true),
            nameof(PhysicsRateInputs.NearSurface) => new PhysicsRateInputs(NearSurface: true),
            nameof(PhysicsRateInputs.InAtmosphere) => new PhysicsRateInputs(InAtmosphere: true),
            nameof(PhysicsRateInputs.RcsFiring) => new PhysicsRateInputs(RcsFiring: true),
            nameof(PhysicsRateInputs.StageEvent) => new PhysicsRateInputs(StageEvent: true),
            nameof(PhysicsRateInputs.PlayerInput) => new PhysicsRateInputs(PlayerInput: true),
            nameof(PhysicsRateInputs.EngineChanging) => new PhysicsRateInputs(EngineChanging: true),
            nameof(PhysicsRateInputs.RoboticsMoving) => new PhysicsRateInputs(RoboticsMoving: true),
            nameof(PhysicsRateInputs.PartAnimating) => new PhysicsRateInputs(PartAnimating: true),
            _ => new PhysicsRateInputs(HoverActive: true),
        };
        Assert.Equal(expected, PhysicsRateSelector.Reasons(inputs));
    }

    [Theory]
    [InlineData(50.0, true)]
    [InlineData(200.0, true)]
    [InlineData(200.5, false)]
    [InlineData(5000.0, false)]
    public void Another_craft_within_200_metres_wants_the_high_rate(double metres, bool high)
    {
        var reasons = PhysicsRateSelector.Reasons(new PhysicsRateInputs(NearestCraftMetres: metres));
        Assert.Equal(high ? PhysicsRateReason.NearCraft : PhysicsRateReason.None, reasons);
    }

    [Fact]
    public void Several_reasons_are_all_reported()
    {
        var reasons = PhysicsRateSelector.Reasons(new PhysicsRateInputs(InAtmosphere: true, PlayerInput: true, NearestCraftMetres: 10));
        Assert.Equal(PhysicsRateReason.Atmosphere | PhysicsRateReason.Input | PhysicsRateReason.NearCraft, reasons);
    }

    [Theory]
    [InlineData(50.0, -10.0, true)]    // 50 m up: near whatever the speed
    [InlineData(140.0, -10.0, true)]   // 100 m floor plus 5 s at 10 m/s is 150 m
    [InlineData(160.0, -10.0, false)]
    [InlineData(300.0, -100.0, true)]  // 5 s at 100 m/s is 500 m, plus the floor
    [InlineData(5000.0, 100.0, false)] // climbing away
    [InlineData(300.0, 0.0, false)]
    public void A_descent_is_near_the_surface_when_it_reaches_it_within_five_seconds(double height, double radialSpeed, bool near)
    {
        Assert.Equal(near, PhysicsRateSelector.IsNearSurface(height, radialSpeed));
    }

    [Fact]
    public void A_nan_height_or_speed_is_not_near()
    {
        Assert.False(PhysicsRateSelector.IsNearSurface(double.NaN, -50.0));
        Assert.False(PhysicsRateSelector.IsNearSurface(500.0, double.NaN));
    }

    // ---- governor: hysteresis --------------------------------------------------------------------------------------

    [Fact]
    public void The_governor_starts_high_and_drops_only_after_the_hold()
    {
        var governor = new PhysicsRateGovernor(30.0, 10.0);
        Assert.Equal(30.0, governor.CurrentHz, 1e-9);
        // 2.9 s of quiet: still high.
        for (var i = 0; i < 29; i++)
            Assert.Equal(30.0, governor.Update(0.1, PhysicsRateReason.None), 1e-9);
        Assert.Equal(0, governor.TransitionCount);
        // The 3.0 s mark: low.
        Assert.Equal(10.0, governor.Update(0.1, PhysicsRateReason.None), 1e-9);
        Assert.Equal(1, governor.TransitionCount);
        Assert.Equal(PhysicsRateReason.None, governor.Transitions[0].Reasons);
    }

    [Fact]
    public void A_steady_burn_holds_the_high_rate_for_as_long_as_it_lasts()
    {
        // Plan 1696: a full burn changes nothing from tick to tick, so only the thrust reason keeps the rate up: 20 s of burn, then the 3 s hold.
        var governor = new PhysicsRateGovernor(30.0, 10.0);
        var burning = PhysicsRateSelector.Reasons(new PhysicsRateInputs(ThrustActive: true));
        for (var i = 0; i < 200; i++)
            Assert.Equal(30.0, governor.Update(0.1, burning), 1e-9);
        Assert.Equal(0, governor.TransitionCount);
        Assert.Equal(PhysicsRateReason.Thrust, governor.LastReasons);
        // The burn ends: the rate drops only after the hold.
        for (var i = 0; i < 29; i++)
            Assert.Equal(30.0, governor.Update(0.1, PhysicsRateSelector.Reasons(PhysicsRateInputs.Quiet)), 1e-9);
        Assert.Equal(10.0, governor.Update(0.1, PhysicsRateSelector.Reasons(PhysicsRateInputs.Quiet)), 1e-9);
    }

    [Fact]
    public void The_governor_goes_up_at_once_and_a_reason_restarts_the_hold_and_reset_returns_to_the_high_rate()
    {
        var governor = new PhysicsRateGovernor(30.0, 10.0);
        for (var i = 0; i < 40; i++)
            governor.Update(0.1, PhysicsRateReason.None);
        Assert.Equal(10.0, governor.CurrentHz, 1e-9);
        // One frame with a reason: high in that very frame.
        Assert.Equal(30.0, governor.Update(0.016, PhysicsRateReason.Rcs), 1e-9);
        Assert.Equal(PhysicsRateReason.Rcs, governor.Transitions[^1].Reasons);
        // 2 s of quiet then a new reason: the hold starts over, so another 2.5 s of quiet is not yet a drop.
        for (var i = 0; i < 20; i++)
            governor.Update(0.1, PhysicsRateReason.None);
        governor.Update(0.1, PhysicsRateReason.Staging);
        for (var i = 0; i < 25; i++)
            Assert.Equal(30.0, governor.Update(0.1, PhysicsRateReason.None), 1e-9);
        Assert.Equal(2, governor.TransitionCount);

        // Reset returns to the high rate and clears the hold.
        for (var i = 0; i < 40; i++)
            governor.Update(0.1, PhysicsRateReason.None);
        Assert.Equal(10.0, governor.CurrentHz, 1e-9);
        governor.Reset();
        Assert.Equal(30.0, governor.CurrentHz, 1e-9);
        Assert.Equal(0.0, governor.QuietSeconds, 1e-12);
    }

    [Fact]
    public void A_flickering_reason_never_drops_the_rate()
    {
        var governor = new PhysicsRateGovernor(30.0, 10.0);
        for (var i = 0; i < 600; i++)
            governor.Update(0.016, i % 100 == 0 ? PhysicsRateReason.Input : PhysicsRateReason.None);
        // A reason every 1.6 s is inside the 3 s hold: no change at all.
        Assert.Equal(0, governor.TransitionCount);
        Assert.Equal(30.0, governor.CurrentHz, 1e-9);
    }

    [Fact]
    public void Equal_rates_are_a_fixed_rate_and_nothing_changes()
    {
        var governor = new PhysicsRateGovernor(50.0, 50.0);
        Assert.True(governor.IsFixed);
        for (var i = 0; i < 1000; i++)
            Assert.Equal(50.0, governor.Update(0.1, PhysicsRateReason.None), 1e-9);
        Assert.Equal(0, governor.TransitionCount);
    }

    [Fact]
    public void Low_above_high_is_lowered_to_high()
    {
        var governor = new PhysicsRateGovernor(10.0, 60.0);
        Assert.Equal(10.0, governor.LowHz, 1e-9);
        Assert.True(governor.IsFixed);
    }

    [Fact]
    public void The_transition_log_keeps_the_last_64()
    {
        var governor = new PhysicsRateGovernor(30.0, 10.0);
        for (var round = 0; round < 100; round++)
        {
            governor.Update(0.1, PhysicsRateReason.Input);
            for (var i = 0; i < 31; i++)
                governor.Update(0.1, PhysicsRateReason.None);
        }
        Assert.Equal(199, governor.TransitionCount); // the governor starts high: 100 drops and 99 rises
        Assert.Equal(64, governor.Transitions.Count);
    }

    // ---- clock: a tick length that changes between frames -----------------------------------------------------------

    [Fact]
    public void The_clock_changes_its_tick_between_frames_and_loses_no_time()
    {
        var clock = new PhysicsClock(1.0 / 10.0, 1.0 / 30.0);
        double simulated = 0.0;
        double real = 0.0;
        // 5 s at 60 fps with the tick alternating between 10 and 30 Hz every half second.
        for (var frame = 0; frame < 300; frame++)
        {
            clock.SetTickSeconds((frame / 30) % 2 == 0 ? 1.0 / 10.0 : 1.0 / 30.0);
            var result = clock.Advance(1.0 / 60.0);
            simulated += result.Ticks * result.TickSeconds;
            real += 1.0 / 60.0;
            Assert.InRange(result.Alpha, 0.0, 1.0);
        }
        // What was run plus what is still owed is the real time; the owed part is under one (longest) tick.
        Assert.InRange(real - simulated, -1e-9, 0.1 + 1e-9);
        Assert.False(clock.Slowed);
    }

    [Fact]
    public void Going_from_a_long_tick_to_a_short_one_runs_what_now_fits_in_the_next_frame()
    {
        var clock = new PhysicsClock(0.1, 1.0 / 30.0);
        Assert.Equal(0, clock.Advance(0.09).Ticks); // 0.09 owed, the tick is 0.1
        clock.SetTickSeconds(1.0 / 30.0);
        var result = clock.Advance(0.0001);
        Assert.Equal(2, result.Ticks); // 0.09 / 0.0333 = 2 whole ticks
        Assert.InRange(result.Alpha, 0.0, 1.0);
    }

    [Fact]
    public void A_bad_tick_length_keeps_the_current_one()
    {
        var clock = new PhysicsClock(0.05);
        clock.SetTickSeconds(double.NaN);
        clock.SetTickSeconds(-1.0);
        clock.SetTickSeconds(0.0);
        Assert.Equal(0.05, clock.TickSeconds, 1e-12);
    }

    [Fact]
    public void A_low_rate_tick_under_physics_warp_is_not_reported_stretched_while_the_frame_fits_the_cap()
    {
        // 10 Hz base tick, reference (high) tick 1/30 s: the per-frame cap is 3 ticks. At 60 fps and 5x warp a frame owes 83 ms: under one low tick.
        var clock = new PhysicsClock(0.1, 1.0 / 30.0);
        for (var i = 0; i < 120; i++)
        {
            clock.Advance(1.0 / 60.0, 5.0);
            Assert.False(clock.Stretched);
            Assert.False(clock.Slowed);
        }
    }

    [Fact]
    public void A_5_hz_tick_gets_a_longer_catch_up_cap_so_ordinary_frames_are_not_slow_motion()
    {
        var clock = new PhysicsClock(0.2, 0.2);
        Assert.Equal(0.4, clock.CatchUpCapSeconds, 1e-12);
        var ticks = 0;
        for (var i = 0; i < 100; i++) // 100 frames of 33 ms at 5 Hz: 3.3 s is 16 ticks
            ticks += clock.Advance(0.033).Ticks;
        Assert.InRange(ticks, 15, 17);
        Assert.False(clock.Slowed);
        Assert.Equal(0.0, clock.DroppedSeconds, 1e-12);
    }

    [Fact]
    public void Tick_rate_range_is_5_to_120_with_30_high_and_10_low_by_default()
    {
        Assert.Equal(5.0, PhysicsTick.MinHz, 1e-12);
        Assert.Equal(120.0, PhysicsTick.MaxHz, 1e-12);
        Assert.Equal(30.0, PhysicsTick.DefaultHighHz, 1e-12);
        Assert.Equal(10.0, PhysicsTick.DefaultLowHz, 1e-12);
        Assert.Equal(5.0, PhysicsTick.Sanitise(1.0), 1e-12);
        Assert.Equal(120.0, PhysicsTick.Sanitise(500.0), 1e-12);
        Assert.Equal(30.0, PhysicsTick.Sanitise(double.NaN), 1e-12);
    }
}
