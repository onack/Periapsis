// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2083: a steering key press and release must not step the torque. These check each edge of the session's smoothing.
/// </summary>
public class ControlHandover2083Tests
{
    private const double Tick = 1.0 / 30.0;

    [Fact]
    public void A_press_ramps_the_commanded_rate_over_RampSeconds()
    {
        var handover = new ControlHandover();
        var pressed = new FlightControls(1.0, Quat.Identity) with { PitchRate = 1.0 };
        var previous = 0.0;
        for (var i = 0; i < 20; i++)
        {
            var rate = handover.Ramp(pressed, Vec3.Zero, Tick).PitchRate;
            Assert.True(rate - previous <= Tick / ControlHandover.RampSeconds + 1e-12, $"tick {i}: rate rose by {rate - previous}");
            previous = rate;
        }
        Assert.Equal(1.0, previous, 9);
    }

    [Fact]
    public void A_release_starts_from_the_measured_rate_and_falls_at_the_release_decel()
    {
        var handover = new ControlHandover();
        var driven = new FlightControls(1.0, Quat.Identity) with { PitchRate = 0.5 };
        var measured = new Vec3(0.14, 0, 0);
        for (var i = 0; i < 30; i++)
            handover.Ramp(driven, measured, Tick);
        var released = new FlightControls(1.0, Quat.Identity);
        var first = handover.Ramp(released, measured, Tick).PitchRate;
        Assert.True(System.Math.Abs(first - 0.14) <= ControlHandover.MaxReleaseDecel * Tick + 1e-9, $"first release rate {first}");
        var previous = first;
        for (var i = 0; i < 60; i++)
        {
            var rate = handover.Ramp(released, measured, Tick).PitchRate;
            Assert.True(previous - rate <= ControlHandover.MaxReleaseDecel * Tick + 1e-12, $"tick {i}: fell by {previous - rate}");
            previous = rate;
        }
        Assert.Equal(0.0, previous, 9);
    }

    [Fact]
    public void The_actuators_follow_the_demand_with_a_first_order_lag()
    {
        var handover = new ControlHandover();
        var demand = new Vec3(1000, 0, 0);
        var afterOneLag = 0.0;
        var delivered = 0.0;
        for (var i = 0; i < 60; i++)
        {
            delivered = handover.Lag(demand, Tick).X;
            if (i == 4)
                afterOneLag = delivered;
        }
        // After 5 ticks (1/6 s) a 0.15 s lag has covered 1 - exp(-(1/6)/0.15) of the step; the output is monotone and reaches the demand.
        var expected = 1000 * (1.0 - System.Math.Exp(-5 * Tick / ControlHandover.ActuatorLagSeconds));
        Assert.True(System.Math.Abs(afterOneLag - expected) < 1e-6, $"after 5 ticks {afterOneLag}, expected {expected}");
        Assert.True(System.Math.Abs(delivered - 1000) < 1.0, $"settles to {delivered}");
    }

    [Fact]
    public void A_saturated_press_does_not_wind_the_lag_up_past_what_the_craft_can_make()
    {
        // Plan 2093 (B). A heavy craft with small wheels: a full key asks for 3,140 times the wheels' torque. The lag's state is held inside what the wheels can
        // make, so it never passes the capacity, and when the key is let go (assist off: no demand) the torque falls with the lag's own time constant from the first
        // tick. Before, the state followed the raw demand, and the wheels stayed at full torque for 0.15 s * ln(3140) = 1.2 s after the release.
        const double inertia = 1e6, capacity = 1000;
        var wheels = new Periapsis.Data.Parts.ReactionWheelData.TorquePerAxis(capacity, capacity, capacity);
        var still = new AttitudeState(Quat.Identity, Vec3.Zero);
        var handover = new ControlHandover();
        var pressed = new FlightControls(0.0, Quat.Identity) with { PitchRate = 0.7854 };
        var torque = 0.0;
        for (var i = 0; i < 30; i++)
        {
            torque = FlightControls.ControlTorque(pressed, still, inertia, wheels, null, false, handover: handover, deltaTime: Tick).Torque.X;
            Assert.True(System.Math.Abs(handover.Delivered.X) <= capacity + 1e-9, $"tick {i}: the lag holds {handover.Delivered.X:F1} N m of a {capacity} N m craft");
        }
        Assert.True(torque > 0.99 * capacity, $"a held key reaches the capacity: {torque:F1} N m after 1 s");
        // A demand far over the capacity reaches the stop within two ticks (the raw demand drives the lag; only its state is held), so a short key tap keeps its
        // push (owner, 2026-11-28: taps are how most players steer).
        var rise = new ControlHandover();
        var afterTwoTicks = 0.0;
        for (var i = 0; i < 2; i++)
            afterTwoTicks = FlightControls.ControlTorque(pressed, still, inertia, wheels, null, false, handover: rise, deltaTime: Tick).Torque.X;
        Assert.True(afterTwoTicks > 0.99 * capacity, $"two ticks after a saturated press: {afterTwoTicks:F1} N m");

        var released = new FlightControls(0.0, Quat.Identity);
        for (var i = 0; i < 5; i++)
            torque = FlightControls.ControlTorque(released, still, inertia, wheels, null, false, handover: handover, deltaTime: Tick).Torque.X;
        var expected = capacity * System.Math.Exp(-5 * Tick / ControlHandover.ActuatorLagSeconds);
        Assert.True(System.Math.Abs(torque - expected) < 0.02 * capacity, $"5 ticks after the release: {torque:F1} N m, the lag alone gives {expected:F1}");
    }

    [Fact]
    public void A_nozzle_swings_toward_its_commanded_angle_at_its_response_speed()
    {
        var handover = new ControlHandover();
        const double maxStep = 0.05;
        var previous = 0.0;
        for (var i = 0; i < 20; i++)
        {
            var fraction = handover.SlewGimbal(1.0, -1.0, maxStep).X;
            Assert.True(fraction - previous <= maxStep + 1e-12, $"tick {i}: nozzle moved {fraction - previous}");
            previous = fraction;
        }
        Assert.Equal(1.0, previous, 9);

        // The gimbal slew rate is the slowest nozzle with a speed, and zero when none has one.
        var none = new[] { new FlightControls.GimbalMount(Vec3.Zero, 0.1, 1.0) };
        Assert.Equal(0.0, FlightControls.GimbalSlewRate(none));
        Assert.Equal(0.0, FlightControls.GimbalSlewRate(null));
        var mixed = new[]
        {
            new FlightControls.GimbalMount(Vec3.Zero, 0.1, 1.0, 0.3),
            new FlightControls.GimbalMount(Vec3.Zero, 0.1, 1.0, 0.2),
            new FlightControls.GimbalMount(Vec3.Zero, 0.1, 1.0),
        };
        Assert.Equal(0.2, FlightControls.GimbalSlewRate(mixed));
    }

    /// <summary>Plan 2105: the hold's demand, one tick and thirty ticks into a steady state (the craft turning at 0.05 rad/s with the hold at the attitude).</summary>
    private static (double First, double Last) HoldDemandOverTime(ReactionWheelData.TorquePerAxis wheels, Vec3 surfaceAuthority, bool surfaceCommand)
    {
        var handover = new ControlHandover();
        var state = new AttitudeState(Quat.Identity, new Vec3(0.05, 0, 0));
        var controls = new FlightControls(0, Quat.Identity);
        double first = 0, last = 0;
        for (var i = 0; i < 30; i++)
        {
            var r = FlightControls.ControlTorque(controls, state, 1000.0, wheels, null, false, FlightControls.DefaultResponseTimeSeconds,
                stabilityAssist: true, gimbalMounts: null, throttle: 0, holdAttitude: Quat.Identity, isGroundedAndWheeled: false,
                surfaceAuthority: surfaceAuthority, handover: handover, deltaTime: Tick);
            var value = surfaceCommand ? r.SurfaceCommand.X : r.Torque.X;
            if (i == 0) first = value;
            last = value;
        }
        return (first, last);
    }

    [Fact]
    public void An_axis_the_surfaces_fly_is_not_lagged_a_second_time_and_a_wheel_axis_still_is()
    {
        // Plan 2105: the surfaces' own lag is in the aerodynamics (ours or the mod's); the actuator lag of plan 2083 was a second one on the plane's loop.
        var surfaces = HoldDemandOverTime(new ReactionWheelData.TorquePerAxis(0, 0, 0), new Vec3(40_000, 20_000, 20_000), surfaceCommand: true);
        Assert.True(System.Math.Abs(surfaces.Last) > 1e-6);
        Assert.True(System.Math.Abs(surfaces.First) >= 0.9 * System.Math.Abs(surfaces.Last), $"surface command {surfaces.First} on the first tick, {surfaces.Last} at the end");

        var wheels = HoldDemandOverTime(new ReactionWheelData.TorquePerAxis(5_000, 5_000, 5_000), Vec3.Zero, surfaceCommand: false);
        Assert.True(System.Math.Abs(wheels.Last) > 1e-6);
        Assert.True(System.Math.Abs(wheels.First) < 0.7 * System.Math.Abs(wheels.Last), $"wheel torque {wheels.First} on the first tick, {wheels.Last} at the end");
    }
}
