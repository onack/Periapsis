// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using SysMath = System.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 436: fine low throttle, the navball's place and size, and the navball's Auto frame on a landing trajectory (with a Mun-style descent through the surface hold).</summary>
public sealed class Plan436Tests
{
    // ---- fine low throttle ----------------------------------------------------------------------------------------------------------

    private static double Hold(bool up, bool fine, double start, double seconds, double dt = 0.02)
    {
        var throttle = start;
        for (var t = 0.0; t < seconds - 1e-9; t += dt)
            throttle = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleUpHeld = up, ThrottleDownHeld = !up, FineLowThrottle = fine, PreviousThrottle = throttle, DeltaTime = dt }).Throttle;
        return throttle;
    }

    [Fact]
    public void Fine_throttle_steps_are_small_near_zero_and_full_rate_at_full_throttle()
    {
        Assert.Equal(0.1, FlightInputRules.ThrottleRampFactor(0.0, true), 9);
        Assert.Equal(1.0, FlightInputRules.ThrottleRampFactor(1.0, true), 9);
        Assert.Equal(0.1 + 0.9 * 0.5, FlightInputRules.ThrottleRampFactor(0.5, true), 9);
        Assert.Equal(1.0, FlightInputRules.ThrottleRampFactor(0.0, false), 9);
        // One 20 ms frame up from zero: a tenth of the plain step.
        Assert.Equal(0.1 * 0.02, Hold(true, true, 0.0, 0.02), 9);
        Assert.Equal(0.02, Hold(true, false, 0.0, 0.02), 9);

        // Full and cut are unchanged by the setting.
        var max = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleMaxPressed = true, FineLowThrottle = true, PreviousThrottle = 0.2, DeltaTime = 0.02 });
        var cut = FlightInputRules.Evaluate(new FlightInputFrame { ThrottleCutPressed = true, FineLowThrottle = true, PreviousThrottle = 0.7, DeltaTime = 0.02 });
        Assert.Equal(1.0, max.Throttle);
        Assert.Equal(0.0, cut.Throttle);
    }

    [Fact]
    public void Holding_up_from_zero_for_a_second_gives_a_low_precise_throttle_with_the_setting_on_and_full_throttle_with_it_off()
    {
        var fine = Hold(true, true, 0.0, 1.0);
        // Closed form: throttle' = 0.1 + 0.9 t, so t(1 s) = (e^0.9 - 1) / 9.
        var expected = (SysMath.Exp(0.9) - 1.0) / 9.0;
        Assert.InRange(fine, expected - 0.01, expected + 0.01);
        Assert.True(fine < 0.2);
        Assert.Equal(1.0, Hold(true, false, 0.0, 1.0), 6);
        // Reaches full throttle in a few seconds, and back down to exactly zero.
        Assert.Equal(1.0, Hold(true, true, 0.0, 3.0), 9);
        Assert.Equal(0.0, Hold(false, true, 1.0, 6.0), 9);
        // Down from 10 percent: slow, still above zero half a second later.
        Assert.InRange(Hold(false, true, 0.1, 0.5), 0.02, 0.09);
    }

    // ---- warp keys: physics warp needs Alt -------------------------------------------------------------------------------------------

    [Fact]
    public void Plain_warp_keys_walk_the_rails_rates_and_alt_walks_the_physics_rates()
    {
        // Plain faster from 1x or any physics rate goes to the first rails rate (10x), never to 2x.
        Assert.Equal(10.0, FlightInputRules.FirstRailsRate);
        Assert.Equal(10.0, FlightInputRules.NextWarp(1.0, true, false, false, false));
        Assert.Equal(10.0, FlightInputRules.NextWarp(3.0, true, false, false, false));
        Assert.Equal(20.0, FlightInputRules.NextWarp(10.0, true, false, false, false));
        Assert.Equal(10000.0, FlightInputRules.NextWarp(1000.0, true, false, false, false));
        Assert.Equal(100000.0, FlightInputRules.NextWarp(100000.0, true, false, false, false));
        // Plain slower: down the rails rates, 10x to 1x, and a physics rate to 1x.
        Assert.Equal(10.0, FlightInputRules.NextWarp(20.0, false, true, false, false));
        Assert.Equal(1.0, FlightInputRules.NextWarp(10.0, false, true, false, false));
        Assert.Equal(1.0, FlightInputRules.NextWarp(4.0, false, true, false, false));
        // With Alt: 1, 2, 3, 4, 5 and no further; slower from a rails rate drops to the top physics rate.
        Assert.Equal(2.0, FlightInputRules.NextWarp(1.0, true, false, false, true));
        Assert.Equal(5.0, FlightInputRules.NextWarp(5.0, true, false, false, true));
        Assert.Equal(3.0, FlightInputRules.NextWarp(4.0, false, true, false, true));
        Assert.Equal(1.0, FlightInputRules.NextWarp(1.0, false, true, false, true));
        Assert.Equal(5.0, FlightInputRules.NextWarp(100.0, false, true, false, true));
        Assert.Equal(100.0, FlightInputRules.NextWarp(100.0, true, false, false, true));
        // Reset wins; both keys at once cancel.
        Assert.Equal(1.0, FlightInputRules.NextWarp(50.0, true, false, true, false));
        Assert.Equal(7.0, FlightInputRules.NextWarp(7.0, true, true, false, false));

        // The modal frame uses the modifier, and the plain frame keeps the old ladder.
        var plain = FlightInputRules.Evaluate(new FlightInputFrame { ModalWarp = true, WarpFasterPressed = true, CurrentWarp = 1.0, DeltaTime = 0.02 });
        var alt = FlightInputRules.Evaluate(new FlightInputFrame { ModalWarp = true, WarpPhysicsModifierHeld = true, WarpFasterPressed = true, CurrentWarp = 1.0, DeltaTime = 0.02 });
        var legacy = FlightInputRules.Evaluate(new FlightInputFrame { WarpFasterPressed = true, CurrentWarp = 1.0, DeltaTime = 0.02 });
        Assert.Equal(10.0, plain.Warp);
        Assert.Equal(2.0, alt.Warp);
        Assert.Equal(2.0, legacy.Warp);
    }

    // ---- navball place and size -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Navball_position_and_size_rules()
    {
        Assert.Equal(NavballRules.MinSize, NavballRules.ClampSize(0.1));
        Assert.Equal(NavballRules.MaxSize, NavballRules.ClampSize(9.0));
        Assert.Equal(1.0, NavballRules.ClampSize(double.NaN));
        // No stored position: centred and shifted left by the plan 321 amount.
        Assert.Equal((1600.0 - 300.0) * 0.5 - 150.0, NavballRules.Left(1600.0, 300.0, null, 150.0), 9);
        Assert.Equal(0.0, NavballRules.Left(1600.0, 300.0, 0.0, 150.0), 9);
        Assert.Equal(1300.0, NavballRules.Left(1600.0, 300.0, 1.0, 150.0), 9);
        Assert.Equal(650.0, NavballRules.Left(1600.0, 300.0, 0.5, 150.0), 9);
        Assert.Equal(1300.0, NavballRules.Left(1600.0, 300.0, 4.0, 150.0), 9);
        // A footprint wider than the screen sits at the left edge.
        Assert.Equal(0.0, NavballRules.Left(200.0, 300.0, 0.7, 150.0), 9);
        Assert.Equal(0.5, NavballRules.FractionOf(650.0, 1600.0, 300.0), 9);
    }

    // ---- Auto frame on a landing trajectory -----------------------------------------------------------------------------------------

    [Fact]
    public void Auto_takes_the_surface_frame_on_a_landing_trajectory_above_the_altitude_rule_and_orbit_otherwise()
    {
        // 400 km up (over the surface-frame ceiling of 280 km on this body), drifting with the ground: no landing within minutes.
        var drifting = GroundContactSessionTests.CreateLander(heightAboveSurface: 400_000.0, verticalSpeed: 0.0);
        drifting.Step(0.02);
        Assert.NotNull(drifting.LandingAids.Current);
        Assert.True(drifting.LandingAids.Current!.Value.UniversalTime - drifting.UniversalTime > DemoFreePlaySession.LandingViewLeaveSeconds);
        Assert.Equal(FlightViewMode.Orbit, drifting.EffectiveViewMode);

        // The same height falling at 1,500 m/s: the path comes down in under four minutes, so the navball goes to Surface.
        var falling = GroundContactSessionTests.CreateLander(heightAboveSurface: 400_000.0, verticalSpeed: 1500.0);
        falling.Step(0.02);
        var seconds = falling.LandingAids.Current!.Value.UniversalTime - falling.UniversalTime;
        Assert.InRange(seconds, 1.0, DemoFreePlaySession.LandingViewEnterSeconds);
        Assert.Equal(FlightViewMode.Surface, falling.EffectiveViewMode);
        // A locked mode is left alone.
        falling.SetViewMode(FlightViewMode.Orbit);
        Assert.Equal(FlightViewMode.Orbit, falling.EffectiveViewMode);
    }

    [Fact]
    public void A_mun_style_descent_in_the_surface_frame_ends_with_the_nose_on_the_vertical()
    {
        // A drop from 100 m/s down to 0.2 m/s with a little sideways drift, the nose following the surface retrograde hold.
        var up = new Vec3(0, 1, 0);
        double AngleToUp(double down, double sideways)
        {
            var velocity = new Vec3(sideways, -down, 0.0);
            var retro = (velocity * -1.0).Normalized;
            var frame = new NavReferenceFrame(
                Right: Vec3.UnitZ, Up: up, Forward: velocity.Normalized, Prograde: velocity.Normalized, Retrograde: retro,
                RadialOut: up, RadialIn: up * -1.0, Normal: Vec3.UnitZ, AntiNormal: Vec3.UnitZ * -1.0,
                VesselForward: Vec3.UnitZ, TargetDirection: null, ManoeuvreDirection: null);
            var speed = velocity.Magnitude;
            var hold = StabilityHold.TryResolve(StabilityHoldMode.Retrograde, frame, true, speed > 0.1, Quat.Identity, surfaceSpeed: speed, landingBlend: true);
            Assert.NotNull(hold);
            return SysMath.Acos(SysMath.Clamp(Vec3.Dot(hold!.Value.Rotate(Vec3.UnitZ), up), -1.0, 1.0));
        }

        var last = double.MaxValue;
        for (var down = 100.0; down > 0.15; down *= 0.9)
        {
            var sideways = down * 0.2;      // a constant 11 degrees off the vertical, so only the blend moves the nose
            var angle = AngleToUp(down, sideways);
            if (SysMath.Sqrt(down * down + sideways * sideways) < StabilityHold.LandingUpFreeSpeed)
                Assert.True(angle <= last + 1e-9, $"steady toward the vertical at {down:F2} m/s");
            last = angle;
        }
        Assert.True(last < 1e-6, "the vertical at touchdown speed");
    }
}
