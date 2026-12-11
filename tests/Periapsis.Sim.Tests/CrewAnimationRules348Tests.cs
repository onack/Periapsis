// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 348: the clip table (CrewClipTable, [H]) and the controller that applies it: hand-value checks of every state and rate.</summary>
public class CrewAnimationRules348Tests
{
    private static readonly Dictionary<string, double> Lengths = new()
    {
        ["idle"] = 3.29, ["wkC_forward"] = 0.96, ["wkC_run"] = 0.63, ["wkC_backwards"] = 0.96, ["wkC_sideRight"] = 0.96, ["wkC_sideLeft"] = 0.96,
        ["leftTurn"] = 0.88, ["rightTurn"] = 0.83, ["ladder_grab"] = 1.04, ["ladder_idle"] = 1.04, ["ladder_up"] = 1.21, ["ladder_down"] = 1.21,
        ["swim_idle"] = 1.96, ["swim_forward"] = 1.46, ["suspended"] = 1.96, ["jp_suspended"] = 1.96, ["chute_accelerate"] = 4.63, ["chute_idle"] = 2.47,
        ["chute_leftTurn"] = 4.63, ["chute_rightTurn"] = 4.63, ["flag_plant"] = 7.46, ["jumpStill_start"] = 0.42, ["jumpStill_end"] = 0.58, ["jump_forward_start"] = 0.75, ["jump_forward_end"] = 0.67, ["jp_idle"] = 3.29, ["jp_wkC_forward"] = 0.96, ["jp_jumpStill_start"] = 0.46, ["jp_jumpStill_end"] = 0.58, ["openJetpack"] = 1.13, ["closeJetpack"] = 1.17, ["idle_a"] = 5.1, ["idle_b"] = 12.6,
    };

    private static CrewAnimationController Controller() => new(name => Lengths.TryGetValue(name, out var l) ? l : 0.0);

    [Fact]
    public void Standing_plays_the_idle_loop()
    {
        var request = Controller().Update(CrewMotion.Standing, 0.02);
        Assert.Equal("idle", request.Clip);
        Assert.True(request.Loop);
        Assert.Equal(1.0, request.Speed, 1e-9);
    }

    [Fact]
    public void Forward_walk_and_run_pick_their_clip_at_the_measured_rate_and_the_rate_is_clamped()
    {
        var run = Controller().Update(new CrewMotion(ForwardSpeed: 2.0), 0.02);
        Assert.Equal("wkC_run", run.Clip);
        Assert.Equal(2.0 / 1.62, run.Speed, 1e-9);
        Assert.True(run.Loop);

        var walk = Controller().Update(new CrewMotion(ForwardSpeed: 0.5), 0.02);
        Assert.Equal("wkC_forward", walk.Clip);
        Assert.Equal(0.5 / 0.64, walk.Speed, 1e-9);

        Assert.Equal(CrewClipTable.MinRate, Controller().Update(new CrewMotion(ForwardSpeed: 0.2), 0.02).Speed, 1e-9);
        Assert.Equal(CrewClipTable.MaxRate, Controller().Update(new CrewMotion(ForwardSpeed: 9.0), 0.02).Speed, 1e-9);
    }

    [Fact]
    public void Backwards_and_sideways_pick_their_clips()
    {
        Assert.Equal("wkC_backwards", Controller().Update(new CrewMotion(ForwardSpeed: -0.6), 0.02).Clip);
        Assert.Equal("wkC_sideRight", Controller().Update(new CrewMotion(RightSpeed: 0.6), 0.02).Clip);
        Assert.Equal("wkC_sideLeft", Controller().Update(new CrewMotion(RightSpeed: -0.6), 0.02).Clip);
    }

    [Fact]
    public void Turning_on_the_spot_plays_the_turn_clip_and_walking_does_not()
    {
        Assert.Equal("rightTurn", Controller().Update(new CrewMotion(TurnInput: 1.0), 0.02).Clip);
        Assert.Equal("leftTurn", Controller().Update(new CrewMotion(TurnInput: -1.0), 0.02).Clip);
        Assert.Equal("wkC_run", Controller().Update(new CrewMotion(ForwardSpeed: 2.0, TurnInput: 1.0), 0.02).Clip);
    }

    [Fact]
    public void A_ladder_is_grabbed_once_then_climbed_held_or_descended()
    {
        var c = Controller();
        var first = c.Update(new CrewMotion(OnGround: false, OnLadder: true), 0.02);
        Assert.Equal("ladder_grab", first.Clip);
        Assert.False(first.Loop);
        Assert.Equal("ladder_grab", c.Update(new CrewMotion(OnGround: false, OnLadder: true, ClimbSpeed: 0.6), 0.5).Clip);
        Assert.Equal("ladder_up", c.Update(new CrewMotion(OnGround: false, OnLadder: true, ClimbSpeed: 0.6), 1.0).Clip);
        Assert.Equal("ladder_down", c.Update(new CrewMotion(OnGround: false, OnLadder: true, ClimbSpeed: -0.6), 0.02).Clip);
        Assert.Equal("ladder_idle", c.Update(new CrewMotion(OnGround: false, OnLadder: true), 0.02).Clip);
    }

    [Fact]
    public void An_open_canopy_opens_then_hangs_and_turns_and_a_canopy_on_the_ground_or_cut_is_not_flown()
    {
        var c = Controller();
        var open = new CrewMotion(OnGround: false, Chute: ParachutePhase.SemiDeploying);
        Assert.Equal("chute_accelerate", c.Update(open, 0.02).Clip);
        Assert.Equal("chute_idle", c.Update(open with { Chute = ParachutePhase.Deployed }, 5.0).Clip);
        Assert.Equal("chute_rightTurn", c.Update(open with { Chute = ParachutePhase.Deployed, TurnInput = 1.0 }, 0.02).Clip);
        Assert.Equal("chute_leftTurn", c.Update(open with { Chute = ParachutePhase.Deployed, TurnInput = -1.0 }, 0.02).Clip);
        Assert.Equal("idle", Controller().Update(new CrewMotion(OnGround: true, Chute: ParachutePhase.Deployed), 0.02).Clip);
        Assert.Equal("suspended", Controller().Update(new CrewMotion(OnGround: false, Chute: ParachutePhase.Cut), 0.02).Clip);
    }

    [Fact]
    public void Floating_is_the_suspended_pose_and_the_jetpack_pose_while_a_key_is_held_and_the_sea_swims()
    {
        Assert.Equal("suspended", Controller().Update(new CrewMotion(OnGround: false), 0.02).Clip);
        Assert.Equal("jp_suspended", Controller().Update(new CrewMotion(OnGround: false, JetpackThrust: true), 0.02).Clip);
        Assert.Equal("swim_idle", Controller().Update(new CrewMotion(OnGround: false, InWater: true), 0.02).Clip);
        Assert.Equal("swim_forward", Controller().Update(new CrewMotion(OnGround: false, InWater: true, ForwardSpeed: 1.0), 0.02).Clip);
    }

    [Fact]
    public void A_long_stand_plays_each_variant_the_figure_has_in_turn_and_returns_to_idle()
    {
        var c = Controller();
        CrewClipRequest r = default;
        for (var t = 0.0; t < CrewClipTable.IdleFidgetAfterSeconds - 0.1; t += 0.1)
            r = c.Update(CrewMotion.Standing, 0.1);
        Assert.Equal("idle", r.Clip);
        r = c.Update(CrewMotion.Standing, 0.2);
        Assert.Equal("idle_a", r.Clip);
        Assert.False(r.Loop);
        // Held for the clip's length, then back to idle.
        Assert.Equal("idle_a", c.Update(CrewMotion.Standing, 4.0).Clip);
        Assert.Equal("idle", c.Update(CrewMotion.Standing, 2.0).Clip);
        // Moving cancels a variant.
        for (var t = 0.0; t < CrewClipTable.IdleFidgetAfterSeconds + 0.5; t += 0.1)
            c.Update(CrewMotion.Standing, 0.1);
        Assert.Equal("wkC_run", c.Update(new CrewMotion(ForwardSpeed: 2.0), 0.02).Clip);
    }

    [Fact]
    public void A_planted_flag_plays_the_plant_clip_once_over_its_length()
    {
        var c = Controller();
        var r = c.Update(new CrewMotion(PlantingFlag: true), 0.02);
        Assert.Equal("flag_plant", r.Clip);
        Assert.False(r.Loop);
        Assert.Equal("flag_plant", c.Update(new CrewMotion(PlantingFlag: true), 7.0).Clip);
        Assert.Equal("idle", c.Update(new CrewMotion(PlantingFlag: true), 1.0).Clip);
    }

    [Fact]
    public void A_clip_the_figure_lacks_falls_back_to_the_idle_clip()
    {
        var c = new CrewAnimationController(name => name == "idle" ? 3.0 : 0.0);
        Assert.Equal("idle", c.Update(new CrewMotion(ForwardSpeed: 2.0), 0.02).Clip);
        Assert.Equal("idle", c.Update(new CrewMotion(OnGround: false), 0.02).Clip);
    }

    [Fact]
    public void A_standing_jump_holds_the_start_pose_and_a_moving_jump_uses_the_forward_pair()
    {
        var c = Controller();
        var air = c.Update(new CrewMotion(OnGround: false, Jumping: true, UpSpeed: 4.9), 0.02);
        Assert.Equal("jumpStill_start", air.Clip);
        Assert.False(air.Loop);
        Assert.Equal("jumpStill_start", c.Update(new CrewMotion(OnGround: false, Jumping: true, UpSpeed: 0.5), 0.5).Clip);
        var land = c.Update(new CrewMotion(OnGround: true), 0.02);
        Assert.Equal("jumpStill_end", land.Clip);
        Assert.False(land.Loop);
        // Held to its length, then the idle.
        Assert.Equal("jumpStill_end", c.Update(CrewMotion.Standing, 0.3).Clip);
        Assert.Equal("idle", c.Update(CrewMotion.Standing, 0.5).Clip);

        var moving = Controller();
        Assert.Equal("jump_forward_start", moving.Update(new CrewMotion(OnGround: false, Jumping: true, ForwardSpeed: 2.0), 0.02).Clip);
        Assert.Equal("jump_forward_end", moving.Update(new CrewMotion(OnGround: true, ForwardSpeed: 2.0), 0.02).Clip);
        Assert.Equal("jump_forward_end", moving.Update(new CrewMotion(OnGround: true, ForwardSpeed: 2.0), 0.3).Clip);
        Assert.Equal("wkC_run", moving.Update(new CrewMotion(OnGround: true, ForwardSpeed: 2.0), 0.5).Clip);
    }

    [Fact]
    public void With_the_jetpack_on_the_jetpack_variants_play_and_switching_it_plays_open_or_close_once()
    {
        var c = Controller();
        Assert.Equal("idle", c.Update(CrewMotion.Standing, 0.02).Clip);
        Assert.Equal("openJetpack", c.Update(new CrewMotion(JetpackOn: true), 0.02).Clip);
        Assert.Equal("jp_idle", c.Update(new CrewMotion(JetpackOn: true), 2.0).Clip);
        Assert.Equal("jp_wkC_forward", c.Update(new CrewMotion(JetpackOn: true, ForwardSpeed: 0.5), 0.02).Clip);
        Assert.Equal("closeJetpack", c.Update(new CrewMotion(JetpackOn: false), 0.02).Clip);
        Assert.Equal("jp_jumpStill_start", Controller().Update(new CrewMotion(OnGround: false, Jumping: true, JetpackOn: true), 0.02).Clip);
        // In the air with the pack on: the pack pose even when no key is held.
        Assert.Equal("jp_suspended", Controller().Update(new CrewMotion(OnGround: false, JetpackOn: true), 0.02).Clip);
    }

    /// <summary>Plan 2303: the figure's lengths with the install's stand-up clip (stUp_back, male 2.4583 s) added.</summary>
    private static CrewAnimationController GetUpController(bool hasGetUp = true) =>
        new(name => name == CrewClipTable.GetUpBack ? (hasGetUp ? 2.4583 : 0.0) : Lengths.TryGetValue(name, out var l) ? l : 0.0);

    [Fact]
    public void Recovering_from_a_limp_fall_plays_the_stand_up_once_and_blocks_other_clips_until_it_ends()
    {
        var c = GetUpController();
        Assert.Equal("suspended", c.Update(new CrewMotion(Limp: true), 0.02).Clip);

        // Recovered: the stand-up starts, and walking input does not cut it short.
        var first = c.Update(new CrewMotion(ForwardSpeed: 2.0), 0.02);
        Assert.Equal(CrewClipTable.GetUpBack, first.Clip);
        Assert.False(first.Loop);
        Assert.Equal(1.0, first.Speed, 1e-9);
        Assert.Equal(CrewClipTable.GetUpBack, c.Update(new CrewMotion(ForwardSpeed: 2.0), 2.0).Clip);

        // Once it has run its length, the ground clips play again.
        Assert.Equal("wkC_run", c.Update(new CrewMotion(ForwardSpeed: 2.0), 1.0).Clip);
    }

    [Fact]
    public void A_standing_figure_still_gets_the_stand_up_once_and_a_figure_without_the_clip_skips_it()
    {
        var c = GetUpController();
        c.Update(new CrewMotion(Limp: true), 0.02);
        Assert.Equal(CrewClipTable.GetUpBack, c.Update(CrewMotion.Standing, 0.02).Clip);
        Assert.Equal(CrewClipTable.GetUpBack, c.Update(CrewMotion.Standing, 0.02).Clip);
        Assert.Equal("idle", c.Update(CrewMotion.Standing, 3.0).Clip);
        Assert.Equal("idle", c.Update(CrewMotion.Standing, 0.02).Clip);

        var missing = GetUpController(hasGetUp: false);
        missing.Update(new CrewMotion(Limp: true), 0.02);
        Assert.Equal("idle", missing.Update(CrewMotion.Standing, 0.02).Clip);
    }
}
