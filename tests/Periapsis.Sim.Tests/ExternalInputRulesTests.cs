// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2119 (slice 2): who gets a key when a mod's modules read the keyboard (KIS's kerbal): the mod's keys stand while it runs, the head's own on the same
/// key stand aside, the movement keys stand aside while the mod's placement pointer is up, and a press over a window is the window's.
/// </summary>
public sealed class ExternalInputRulesTests
{
    private static readonly ExternalKeyUse[] Kis =
    {
        new("KIS", "Open or close the backpack", "Tab"), new("KIS", "Grab a part", "G"), new("KIS", "Attach", "H"), new("KIS", "Use the item in backpack slot 1", "Digit1"),
    };

    [Fact]
    public void With_no_claim_nothing_is_suppressed()
    {
        Assert.False(ExternalInputRules.Suppresses(null, "camera.cycle_focus", "Tab"));
    }

    [Theory]
    [InlineData("camera.cycle_focus", "Tab", true)]
    [InlineData("crew.plant_flag", "G", true)]
    [InlineData("flight.action_group_01", "Digit1", true)]
    [InlineData("crew.eva_forward", "W", false)]
    [InlineData("flight.warp_faster", "Period", false)]
    public void A_key_the_mod_reads_stands_aside_for_the_mod_and_any_other_key_is_ours(string action, string key, bool suppressed)
    {
        Assert.Equal(suppressed, ExternalInputRules.Suppresses(new ExternalInputClaim(Kis, false), action, key));
    }

    [Fact]
    public void The_key_comparison_ignores_case_and_an_unbound_action_is_never_suppressed_by_a_key()
    {
        var claim = new ExternalInputClaim(Kis, false);
        Assert.True(ExternalInputRules.Suppresses(claim, "camera.cycle_focus", "tab"));
        Assert.False(ExternalInputRules.Suppresses(claim, "camera.cycle_focus", null));
        Assert.False(ExternalInputRules.Suppresses(claim, "camera.cycle_focus", ""));
    }

    [Theory]
    [InlineData("crew.eva_forward", "W", true)]
    [InlineData("crew.board", "B", true)]
    [InlineData("flight.brake", "B", true)]
    [InlineData("flight.warp_faster", "Period", false)]
    [InlineData("camera.zoom_in", "PageUp", false)]
    [InlineData("camera.cycle_view_mode", "V", false)]
    public void While_the_pointer_is_up_the_flight_and_crew_keys_stand_aside_but_not_the_warp_or_camera_keys(string action, string key, bool suppressed)
    {
        Assert.Equal(suppressed, ExternalInputRules.Suppresses(new ExternalInputClaim(Array.Empty<ExternalKeyUse>(), true), action, key));
    }

    [Fact]
    public void The_use_of_a_key_is_the_first_the_mod_lists_or_none()
    {
        Assert.Equal("Grab a part", ExternalInputRules.UseOf(Kis, "g")!.Action);
        Assert.Null(ExternalInputRules.UseOf(Kis, "Q"));
        Assert.Null(ExternalInputRules.UseOf(Kis, null));
    }

    [Fact]
    public void A_button_pressed_over_the_world_is_the_worlds_until_it_is_released_wherever_the_pointer_goes()
    {
        var buttons = new ExternalInputRules.WorldButtons();
        Assert.Equal(0, buttons.Update(0, overUi: false));
        Assert.Equal(1, buttons.Update(1, overUi: false));
        Assert.Equal(1, buttons.Update(1, overUi: true));
        Assert.Equal(0, buttons.Update(0, overUi: true));

        // A button pressed over a window is never the world's, even when the pointer leaves it with the button down;
        // the next press over the world is the world's again.
        var overWindow = new ExternalInputRules.WorldButtons();
        Assert.Equal(0, overWindow.Update(1, overUi: true));
        Assert.Equal(0, overWindow.Update(1, overUi: false));
        Assert.Equal(0, overWindow.Update(0, overUi: false));
        Assert.Equal(1, overWindow.Update(1, overUi: false));
    }

    [Fact]
    public void Each_button_is_judged_alone_and_a_reset_forgets_them()
    {
        var buttons = new ExternalInputRules.WorldButtons();
        Assert.Equal(1, buttons.Update(1, overUi: false));
        // The right button goes down over a window while the left is held in the world.
        Assert.Equal(1, buttons.Update(3, overUi: true));
        Assert.Equal(1, buttons.Update(3, overUi: false));
        // The left is released; the right, still down, stays the window's.
        Assert.Equal(0, buttons.Update(2, overUi: false));
        buttons.Reset();
        Assert.Equal(0, buttons.Update(0, overUi: false));
    }
}
