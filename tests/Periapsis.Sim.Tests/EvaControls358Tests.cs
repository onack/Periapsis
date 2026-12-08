// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 358: the person's jump, the jetpack switch (R, the RCS switch) and the right-click menu, on the bare-sphere pod of <see cref="EvaSessionTests"/> (gravity 3.5316e12 / 6e5^2 = 9.81 m/s^2).
/// </summary>
public class EvaControls358Tests
{
    private const double Radius = 600_000.0;
    private const double Mu = 3.5316e12;
    private const double Gravity = Mu / (Radius * Radius);

    private static void Run(DemoFreePlaySession session, double seconds, EvaInput? hold = null)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
        {
            if (hold is { } input)
                session.SetEvaInputOverride(input, 1);
            session.Step(0.02);
        }
    }

    private static double Altitude(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out _);
        return phys.Position.Magnitude - Radius;
    }

    private static DemoFreePlaySession Outside()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        Run(session, 1.0);
        Assert.True(session.EvaOnGround);
        // Away from the pod (plan 323: the person comes out facing it).
        Run(session, 1.5, new EvaInput(Forward: -1));
        Run(session, 0.5);
        return session;
    }

    private static void LiftTo(DemoFreePlaySession session, double metres)
    {
        session.TryPrimaryPhys(out var phys, out _);
        var position = phys.Position.Normalized * (Radius + metres);
        session.SetPrimaryPhysics(phys with { Position = position, Velocity = BodyFixedFrame.SurfaceVelocity(position, 21600) });
        Run(session, 0.1);
    }

    private static string PersonPart(DemoFreePlaySession session) => session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;

    [Fact]
    public void Jump_speed_is_the_fixed_impulse_over_the_mass_and_not_the_gravity()
    {
        // Plan 388: 4.9 m/s for a full-tank person (the plan 358 value on the home body), the same on every body.
        var full = EvaMotion.MassKg(EvaMotion.PropellantCapacityUnits);
        Assert.Equal(10.0 * 0.05 * 9.80665, EvaMotion.JumpSpeedMetresPerSecond(full), 1e-9);
        Assert.Equal(EvaMotion.JumpImpulseNewtonSeconds / 90.0, EvaMotion.JumpSpeedMetresPerSecond(90.0), 1e-9);
    }

    [Fact]
    public void A_jump_rises_the_height_the_speed_gives_and_lands_again()
    {
        var session = Outside();
        var start = Altitude(session);
        Assert.False(session.CrewMotionOf(0).Jumping);

        Run(session, 0.02, new EvaInput(Jump: 1));
        var peak = Altitude(session);
        var sawJumping = session.CrewMotionOf(0).Jumping;
        var sawGround = session.EvaOnGround;
        for (var i = 0; i < 200; i++)
        {
            session.Step(0.02);
            peak = System.Math.Max(peak, Altitude(session));
        }
        var v = EvaMotion.JumpSpeedMetresPerSecond(EvaMotion.MassKg(session.EvaPropellantUnits));
        var expected = v * v / (2 * Gravity);
        Assert.True(sawJumping);
        Assert.False(sawGround);
        Assert.InRange(peak - start, expected * 0.9, expected * 1.1);
        Assert.True(session.EvaOnGround);
        Assert.False(session.CrewMotionOf(0).Jumping);
        Assert.InRange(Altitude(session) - start, -0.01, 0.01);
        Assert.False(session.IsCrashed);
    }

    [Fact]
    public void A_running_jump_keeps_the_walk_speed_in_the_air()
    {
        var session = Outside();
        Run(session, 0.3, new EvaInput(Forward: 1));
        Run(session, 0.02, new EvaInput(Forward: 1, Jump: 1));
        for (var i = 0; i < 20; i++)
            session.Step(0.02);
        Assert.False(session.EvaOnGround);
        var motion = session.CrewMotionOf(0);
        Assert.True(motion.Jumping);
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, motion.ForwardSpeed, 0.1);
    }

    [Fact]
    public void Holding_the_jump_key_does_not_bounce_on_landing_and_a_second_press_jumps_again()
    {
        var session = Outside();
        var start = Altitude(session);
        var peaks = 0;
        var wasRising = false;
        var last = start;
        for (var i = 0; i < 400; i++)
        {
            session.SetEvaInputOverride(new EvaInput(Jump: 1), 1);
            session.Step(0.02);
            var a = Altitude(session);
            var rising = a > last + 1e-6;
            if (wasRising && !rising && a > start + 0.5)
                peaks++;
            wasRising = rising;
            last = a;
        }
        Assert.Equal(1, peaks);
        Assert.True(session.EvaOnGround);

        Run(session, 0.02); // released
        Run(session, 0.02, new EvaInput(Jump: 1));
        Assert.False(session.EvaOnGround);
    }

    [Fact]
    public void Jump_does_nothing_in_the_air()
    {
        var session = Outside();
        LiftTo(session, 10_000.0);
        session.TryPrimaryPhys(out var a, out _);
        Run(session, 0.02, new EvaInput(Jump: 1));
        session.TryPrimaryPhys(out var b, out _);
        // Falling: the speed along up changed by about gravity over one step, no jump on top of it.
        var radialBefore = Vec3.Dot(a.Velocity, a.Position.Normalized);
        var radialAfter = Vec3.Dot(b.Velocity, b.Position.Normalized);
        Assert.InRange(radialAfter - radialBefore, -0.3, 0.05);
    }

    [Fact]
    public void The_jetpack_starts_off_out_of_a_craft_on_the_ground_and_R_switches_it()
    {
        var session = Outside();
        Assert.False(session.RcsEnabled);
        Assert.Null(session.ToggleEvaJetpack());
        Assert.True(session.RcsEnabled);
        Assert.Null(session.ToggleEvaJetpack());
        Assert.False(session.RcsEnabled);

        var outcome = CrewInputRules.Apply(session, new CrewKeyFrame { ToggleJetpackPressed = true }, null);
        Assert.True(session.RcsEnabled);
        Assert.Empty(outcome.Messages);
    }

    [Fact]
    public void With_the_jetpack_off_nothing_thrusts_and_with_it_on_forward_accelerates_by_the_cfg_power()
    {
        var session = Outside();
        LiftTo(session, 50_000.0);

        session.RcsEnabled = false;
        session.TryPrimaryPhys(out var s0, out _);
        var attitude0 = session.EffectiveAttitude;
        Run(session, 1.0, new EvaInput(Forward: 1, Turn: 1));
        session.TryPrimaryPhys(out var s1, out _);
        var coast = EvaMotion.StepFree(s0.Position, s0.Velocity, attitude0, EvaMotion.PropellantCapacityUnits, Mu, EvaInput.None, 1.0);
        Assert.InRange((s1.Velocity - coast.Velocity).Magnitude, 0.0, 0.2); // drag only

        session.RcsEnabled = true;
        Run(session, 1.0, new EvaInput(Forward: 1)); // plan 575: the push ramps up over EvaJetpackRamp.RampSeconds; the second second of the hold is at full thrust
        var fuelBefore = session.EvaPropellantUnits;
        session.TryPrimaryPhys(out var t0, out _);
        var attitude1 = session.EffectiveAttitude;
        Run(session, 1.0, new EvaInput(Forward: 1));
        session.TryPrimaryPhys(out var t1, out _);
        var coastOn = EvaMotion.StepFree(t0.Position, t0.Velocity, attitude1, EvaMotion.PropellantCapacityUnits, Mu, EvaInput.None, 1.0);
        var dv = (t1.Velocity - coastOn.Velocity).Magnitude;
        Assert.InRange(dv, EvaMotion.JetpackLinearPower * 0.9, EvaMotion.JetpackLinearPower * 1.15);
        Assert.Equal(EvaMotion.PropellantUnitsPerSecond, fuelBefore - session.EvaPropellantUnits, 0.002);
    }

    [Fact]
    public void Strafing_walks_sideways_at_the_strafe_speed_and_both_keys_do_not_exceed_the_walk_speed()
    {
        var up = new Vec3(0, 0, 1);
        var ground = up * 100;
        var attitude = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2);
        var standing = ground + up * EvaMotion.RadiusMetres;
        var side = EvaMotion.StepGround(standing, Vec3.Zero, attitude, ground, up, up * -9.81, new EvaInput(Right: 1), 1.0);
        Assert.Equal(EvaMotion.StrafeSpeedMetresPerSecond, side.Velocity.Magnitude, 1e-9);
        var both = EvaMotion.StepGround(standing, Vec3.Zero, attitude, ground, up, up * -9.81, new EvaInput(Forward: 1, Right: 1), 1.0);
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, both.Velocity.Magnitude, 1e-9);
        var left = EvaMotion.StepGround(standing, Vec3.Zero, attitude, ground, up, up * -9.81, new EvaInput(Right: -1), 1.0);
        Assert.Equal(0.0, (left.Velocity + side.Velocity).Magnitude, 1e-9);
        // Sideways is at right angles to the facing and toward the person's right hand (facing x up in a right-handed frame).
        var facing = both.Attitude.Rotate(Vec3.UnitZ);
        Assert.Equal(0.0, Vec3.Dot(side.Velocity.Normalized, facing), 1e-9);
        Assert.True(Vec3.Dot(side.Velocity, Vec3.Cross(facing, up)) > 0.4);
    }

    [Fact]
    public void Right_and_a_right_turn_mean_the_same_thing_on_the_ground_and_in_the_air()
    {
        var up = new Vec3(0, 0, 1);
        var attitude = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2);
        var facing = attitude.Rotate(Vec3.UnitZ);
        var right = Vec3.Cross(facing, up);

        var groundTurn = EvaMotion.StepGround(up * 100 + up * EvaMotion.RadiusMetres, Vec3.Zero, attitude, up * 100, up, up * -9.81, new EvaInput(Turn: 1), 0.25);
        Assert.True(Vec3.Dot(groundTurn.Attitude.Rotate(Vec3.UnitZ), right) > 0.3);

        var airTurn = EvaMotion.StepFree(Vec3.Zero, Vec3.Zero, attitude, EvaMotion.PropellantCapacityUnits, 0, new EvaInput(Turn: 1), 0.25);
        Assert.True(Vec3.Dot(airTurn.Attitude.Rotate(Vec3.UnitZ), right) > 0.15);

        var airRight = EvaMotion.StepFree(Vec3.Zero, Vec3.Zero, attitude, EvaMotion.PropellantCapacityUnits, 0, new EvaInput(Right: 1), 1.0);
        Assert.True(Vec3.Dot(airRight.Velocity, right) > 1.0);
        Assert.Equal(0.0, Vec3.Dot(airRight.Velocity, facing), 1e-9);
    }

    [Fact]
    public void The_person_menu_offers_flag_helmet_and_parachute_but_not_jetpack_lamp_board_or_ladder()
    {
        var session = Outside();
        var actions = session.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, PersonPart(session));
        // Plan 2167 (owner): Board and Grab ladder are keys and prompts, not menu entries; plan 2176 (owner): so are the jetpack (R) and the lamp (U).
        Assert.Equal(
            new[] { DemoFreePlaySession.ActionEvaPlantFlag, DemoFreePlaySession.ActionEvaHelmet, DemoFreePlaySession.ActionEvaChute },
            actions.Select(a => a.ActionId).ToArray());
        Assert.True(actions.Single(a => a.ActionId == DemoFreePlaySession.ActionEvaPlantFlag).Enabled);
        Assert.Equal("Open parachute", actions.Single(a => a.ActionId == DemoFreePlaySession.ActionEvaChute).Label);
        Assert.DoesNotContain(actions, a => a.ActionId is "Board" or "EvaLadder");
    }

    [Fact]
    public void Plant_flag_from_the_menu_plants_one_flag_where_they_stand_and_is_refused_in_the_air()
    {
        var session = Outside();
        var part = PersonPart(session);
        var flagsBefore = session.World.Vessels.Count(v => v.Kind == VesselKind.Flag);
        Assert.Null(session.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, part, DemoFreePlaySession.ActionEvaPlantFlag));
        Assert.Equal(flagsBefore + 1, session.World.Vessels.Count(v => v.Kind == VesselKind.Flag));

        LiftTo(session, 10_000.0);
        var airborne = session.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, part).Single(a => a.ActionId == DemoFreePlaySession.ActionEvaPlantFlag);
        Assert.False(airborne.Enabled);
        Assert.False(string.IsNullOrEmpty(airborne.DisabledReason));
        Assert.NotNull(session.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, part, DemoFreePlaySession.ActionEvaPlantFlag));
    }

    [Fact]
    public void The_jetpack_key_flips_the_switch_and_the_board_key_is_refused_far_from_the_hatch()
    {
        var session = Outside();
        Assert.Null(session.ToggleEvaJetpack());
        Assert.True(session.RcsEnabled);
        session.RcsEnabled = false;

        Run(session, 3.0, new EvaInput(Forward: -1)); // 6 m further from the pod
        Assert.NotNull(session.WhyCannotBoard());
        Assert.NotNull(session.Board());
    }

    [Fact]
    public void Boarding_gives_the_crafts_own_rcs_state_back()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        session.RcsEnabled = false;
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        Assert.False(session.RcsEnabled); // out of a craft standing on the ground
        session.RcsEnabled = true;
        Assert.Null(session.Board());
        Assert.False(session.RcsEnabled); // the craft's own state (off) is back
        Assert.Equal(VesselKind.Craft, session.PrimaryKind);
    }
}
