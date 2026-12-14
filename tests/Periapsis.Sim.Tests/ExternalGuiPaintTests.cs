// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2086: a Box or Button with no text, picture or style background draws no frame; any content keeps the frame.</summary>
public sealed class ExternalGuiPaintTests
{
    [Fact]
    public void An_empty_box_or_button_with_no_background_draws_no_frame()
    {
        Assert.True(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: false, text: "", textureName: ""));
        Assert.True(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: false, text: "   ", textureName: null!));
        Assert.True(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Button, hasLook: false, text: "", textureName: ""));
    }

    [Fact]
    public void A_box_with_text_or_a_picture_keeps_its_frame()
    {
        Assert.False(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: false, text: "DeltaV", textureName: ""));
        Assert.False(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: false, text: "", textureName: "icon-stage"));
        // A panel drawn as a layout area in the skin's window style keeps its frame.
        Assert.False(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: false, text: "", textureName: "", style: "window"));
        Assert.False(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Button, hasLook: false, text: "OK", textureName: ""));
    }

    [Fact]
    public void An_empty_box_in_the_skins_own_box_style_is_a_visible_slot_and_a_mods_own_style_is_not()
    {
        // KIS's inventory slots are empty boxes of the skin's box style: they are drawn. Kerbal Engineer's spacer has a style of its own (no name).
        Assert.False(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: false, text: "", textureName: "", style: "box"));
        Assert.True(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: false, text: "", textureName: "", style: ""));
    }

    [Fact]
    public void A_control_whose_style_paints_a_background_is_not_affected()
    {
        Assert.False(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Box, hasLook: true, text: "", textureName: ""));
    }

    [Fact]
    public void A_label_is_never_drawn_without_a_frame_by_this_rule()
    {
        Assert.False(ExternalGuiPaint.DrawsNoFrame(ExternalGuiKind.Label, hasLook: false, text: "", textureName: ""));
    }
}
