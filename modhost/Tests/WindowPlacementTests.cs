// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.ModHost.Native.Gui;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2036: a mod window first shown over one of the head's panels (the editor's top bar, the space centre card, the staging panel) is moved to the
/// nearest place it does not cover, on its first show only. The place is the rule <see cref="GuiRecorder.FreeSpot"/>; the immediate-mode window keeps
/// the place it was moved to on the passes after (the mod passes its own rectangle again, or the answer back).
/// </summary>
[Collection("NativeWorld")]
public sealed class WindowPlacementTests : IDisposable
{
    private static readonly (double Width, double Height) Screen = (1000, 600);

    public WindowPlacementTests()
    {
        GuiRecorder.ScreenSizeProvider = () => Screen;
        GuiRecorder.ReservedRects = Array.Empty<Rect>();
        GuiRecorder.ForgetWindowMemory(); // plan 2078: the windows of an earlier test are not obstacles here
    }

    public void Dispose()
    {
        GuiRecorder.ScreenSizeProvider = null;
        GuiRecorder.ReservedRects = Array.Empty<Rect>();
        GuiRecorder.ForgetWindowMemory();
    }

    /// <summary>One pass of a window the mod draws (<c>GUI.Window</c>), returning its answer.</summary>
    private static Rect DrawWindow(string owner, int id, Rect rect)
    {
        GuiRecorder.BeginPass(EventType.Repaint);
        GuiRecorder.BeginBehaviour(owner);
        var answer = GUI.Window(id, rect, _ => GUI.Label(new Rect(8, 24, 200, 20), "Text"), "Window");
        GuiRecorder.EndPass();
        return answer;
    }

    private static bool Overlaps(Rect a, Rect b) => a.x < b.xMax && b.xMin < a.xMax && a.y < b.yMax && b.yMin < a.yMax;

    /// <summary>One pass of a mod's screen-layer layout area (<c>GUILayout.BeginArea</c>) with one label; the label's drawn rectangle.</summary>
    private static (float X, float Y) DrawArea(string owner, Rect area, GUIStyle style)
    {
        GuiRecorder.BeginPass(EventType.Repaint);
        GuiRecorder.BeginBehaviour(owner);
        GUILayout.BeginArea(area, style);
        GUILayout.Label("Row");
        GUILayout.EndArea();
        GuiRecorder.EndPass();
        foreach (var w in GuiRecorder.LastFrame)
            if (w.Owner == owner)
                foreach (var e in w.Elements)
                    if (e.Text == "Row")
                        return (e.X, e.Y);
        throw new Xunit.Sdk.XunitException("the label was not drawn");
    }

    /// <summary>
    /// A panel drawn on the screen layer (a layout area with a background, as the life-support mod's monitor anchored at the screen's right edge) is kept off
    /// the head's panels (the tool rail) like a window.
    /// </summary>
    [Fact]
    public void A_painted_screen_area_over_a_head_panel_moves_off_it()
    {
        var rail = new Rect(960, 0, 40, 600);
        GuiRecorder.ReservedRects = new[] { rail };
        var style = new GUIStyle { normal = { background = new Texture2D(1, 1) } };

        var (x, _) = DrawArea("Test.Placement.Area", new Rect(700, 40, 300, 200), style);

        Assert.True(x + 300 <= rail.xMin + 0.5f, $"the area's label is at x {x}, the area would reach {x + 300} past the rail at {rail.xMin}");
    }

    /// <summary>Negative control: a plain layout area (no background, no text) only lays controls out and keeps its place.</summary>
    [Fact]
    public void A_plain_screen_area_keeps_its_place()
    {
        GuiRecorder.ReservedRects = new[] { new Rect(960, 0, 40, 600) };

        var (x, _) = DrawArea("Test.Placement.PlainArea", new Rect(700, 40, 300, 200), GUIStyle.none);

        GuiRecorder.ReservedRects = Array.Empty<Rect>();
        var (free, _) = DrawArea("Test.Placement.PlainArea", new Rect(700, 40, 300, 200), GUIStyle.none);
        Assert.Equal(free, x, 0.5);
    }

    [Fact]
    public void A_window_clear_of_the_head_panels_is_not_moved()
    {
        GuiRecorder.ReservedRects = new[] { new Rect(0, 0, 400, 60) };

        var (x, y) = GuiRecorder.FreeSpot(100, 100, 200, 100, (float)Screen.Width, (float)Screen.Height,GuiRecorder.ReservedRects);

        Assert.Equal(100, x, 0.01);
        Assert.Equal(100, y, 0.01);
    }

    [Fact]
    public void A_window_over_the_top_bar_moves_to_the_nearest_place_below_it()
    {
        var reserved = new[] { new Rect(0, 0, 400, 60) };

        var (x, y) = GuiRecorder.FreeSpot(100, 20, 200, 100, (float)Screen.Width, (float)Screen.Height,reserved);

        Assert.Equal(100, x, 0.01);
        Assert.Equal(60, y, 0.01); // the window's top edge at the bar's bottom edge: touching is not covering
        Assert.False(Overlaps(new Rect(x, y, 200, 100), reserved[0]));
    }

    [Fact]
    public void A_window_moved_off_a_panel_stays_on_the_screen()
    {
        var reserved = new[] { new Rect(0, 0, 1000, 300) };

        var (x, y) = GuiRecorder.FreeSpot(400, 100, 200, 200, (float)Screen.Width, (float)Screen.Height,reserved);

        Assert.Equal(400, x, 0.01);
        Assert.Equal(300, y, 0.01);
        Assert.True(y + 200 <= Screen.Height);
    }

    [Fact]
    public void A_mod_window_first_shown_over_a_head_panel_moves_off_it_and_keeps_the_place()
    {
        const string owner = "Test.Placement.FirstShow";
        GuiRecorder.ReservedRects = new[] { new Rect(250, 100, 300, 200) };
        var passed = new Rect(300, 150, 200, 150);

        var first = DrawWindow(owner, 1, passed);
        var second = DrawWindow(owner, 1, passed);

        Assert.False(Overlaps(first, GuiRecorder.ReservedRects[0]), $"first show at {first}");
        Assert.Equal(first.x, second.x, 0.01);
        Assert.Equal(first.y, second.y, 0.01);
    }

    [Fact]
    public void A_mod_window_clear_of_the_head_panels_keeps_the_place_it_was_given()
    {
        const string owner = "Test.Placement.Clear";
        GuiRecorder.ReservedRects = new[] { new Rect(0, 0, 200, 60) };
        var passed = new Rect(400, 200, 200, 150);

        var answer = DrawWindow(owner, 1, passed);

        Assert.Equal(400, answer.x, 0.01);
        Assert.Equal(200, answer.y, 0.01);
    }

    /// <summary>Plan 2043: a window the mod placed itself (not relocated by the host) over another mod window keeps its place.</summary>
    [Fact]
    public void A_mod_placed_window_over_another_window_keeps_its_place()
    {
        var other = new[] { new Rect(100, 100, 200, 200) };

        var (x, y) = GuiRecorder.WindowSpot(150, 150, 200, 100, (float)Screen.Width, (float)Screen.Height, Array.Empty<Rect>(), other, relocatedBefore: false);

        Assert.Equal(150, x, 0.01);
        Assert.Equal(150, y, 0.01);
    }

    /// <summary>Plan 2043: a window the host relocated keeps off the other mod windows when a place clear of them exists.</summary>
    [Fact]
    public void A_host_relocated_window_moves_clear_of_another_window()
    {
        var other = new[] { new Rect(100, 100, 200, 200) };

        var (x, y) = GuiRecorder.WindowSpot(150, 150, 200, 100, (float)Screen.Width, (float)Screen.Height, Array.Empty<Rect>(), other, relocatedBefore: true);

        Assert.False(Overlaps(new Rect(x, y, 200, 100), other[0]), $"placed at {x},{y}");
        Assert.True(x >= 0 && y >= 0 && x + 200 <= Screen.Width && y + 100 <= Screen.Height);
    }

    /// <summary>Plan 2043: a window over a head panel with no clear place (of the panels and the windows) takes the panel rule's place, on the screen.</summary>
    [Fact]
    public void A_window_over_a_panel_with_no_clear_place_takes_the_panel_rule()
    {
        var reserved = new[] { new Rect(0, 0, 300, 200) };
        var other = new[] { new Rect(0, 0, 300, 200) };

        var (x, y) = GuiRecorder.WindowSpot(0, 0, 250, 150, 300, 200, reserved, other, relocatedBefore: true);

        Assert.True(x >= 0 && y >= 0 && x <= 50 && y <= 50, $"placed at {x},{y}");
    }

    /// <summary>
    /// Plan 2078: a window the host keeps off the other windows, on a screen with no clear place, covers a window rather than a head panel: the panel area
    /// weighs more than a window's, so the 3D view and the other mod windows are used before a panel.
    /// </summary>
    [Fact]
    public void A_crowded_screen_window_covers_another_window_before_a_head_panel()
    {
        var reserved = new[] { new Rect(0, 0, 500, 600) };
        var other = new[] { new Rect(500, 0, 500, 600) };

        // Over the panel's right edge and the other window's left edge: no place is clear of all of them.
        var (x, y) = GuiRecorder.WindowSpot(400, 100, 300, 200, (float)Screen.Width, (float)Screen.Height, reserved, other, relocatedBefore: true);

        Assert.True(x >= 500 - 0.01f, $"placed at {x},{y}: over the panel");
        Assert.True(y >= 0 && y + 200 <= Screen.Height);
    }

    /// <summary>Plan 2078: a window on a crowded screen moves to the place with the least overlap, not one that covers more of another window.</summary>
    [Fact]
    public void A_crowded_screen_window_takes_the_least_overlap_place()
    {
        var other = new[] { new Rect(0, 0, 600, 600), new Rect(600, 0, 400, 300) };
        var before = Area(new Rect(300, 100, 300, 200), other);

        var (x, y) = GuiRecorder.WindowSpot(300, 100, 300, 200, (float)Screen.Width, (float)Screen.Height, Array.Empty<Rect>(), other, relocatedBefore: true);

        Assert.True(Area(new Rect(x, y, 300, 200), other) <= before, $"placed at {x},{y}");
        Assert.True(x >= 0 && y >= 0 && x + 300 <= Screen.Width && y + 200 <= Screen.Height);
    }

    /// <summary>Plan 2078: a window first shown over another mod window (two mods, one pass) moves off it, and keeps its new place on the next pass.</summary>
    [Fact]
    public void A_window_first_shown_over_another_mod_window_moves_off_it_and_stays()
    {
        var a = new Rect(100, 100, 200, 150);
        var b = new Rect(120, 120, 200, 150);

        var (answerA, answerB) = PairPass(a, b, EventType.Repaint);
        var (nextA, nextB) = PairPass(a, b, EventType.Repaint);

        Assert.False(Overlaps(answerA, answerB), $"A at {answerA}, B at {answerB}");
        Assert.Equal(answerB.x, nextB.x, 0.01f);
        Assert.Equal(answerB.y, nextB.y, 0.01f);
        Assert.Equal(answerA.x, nextA.x, 0.01f);
    }

    /// <summary>Plan 2078: a window the player moved returns to the player's place when it is closed and shown again in the session.</summary>
    [Fact]
    public void A_window_the_player_moved_returns_to_its_place_when_reopened()
    {
        const string owner = "KerbalEngineer.Editor.BuildOverlayVessel";
        const int id = 9301;
        var home = new Rect(330, 300, 175, 121);
        Draw(owner, id, home, EventType.Repaint);
        GuiRecorder.Move(owner, id, -60f, -40f);
        var moved = Draw(owner, id, home, EventType.MouseDrag);
        // The window is closed (a pass that does not show it), then shown again at its home.
        GuiRecorder.BeginPass(EventType.Repaint);
        GuiRecorder.BeginBehaviour(owner);
        GuiRecorder.EndPass();
        var reopened = Draw(owner, id, home, EventType.Repaint);

        Assert.Equal(270f, moved.x, 0.01f);
        Assert.Equal(reopened.x, moved.x, 0.01f);
        Assert.Equal(reopened.y, moved.y, 0.01f);
    }

    private static Rect Draw(string owner, int id, Rect rect, EventType type)
    {
        GuiRecorder.BeginPass(type);
        GuiRecorder.BeginBehaviour(owner);
        var answer = GUI.Window(id, rect, _ => GUI.Label(new Rect(8, 24, 200, 20), "Text"), "Window");
        GuiRecorder.EndPass();
        return answer;
    }

    private static (Rect A, Rect B) PairPass(Rect a, Rect b, EventType type)
    {
        GuiRecorder.BeginPass(type);
        GuiRecorder.BeginBehaviour("Test.Placement.Pair.A");
        var answerA = GUI.Window(1, a, _ => { }, "A");
        GuiRecorder.BeginBehaviour("Test.Placement.Pair.B");
        var answerB = GUI.Window(2, b, _ => { }, "B");
        GuiRecorder.EndPass();
        return (answerA, answerB);
    }

    private static double Area(Rect r, Rect[] others)
    {
        double area = 0;
        foreach (var o in others)
        {
            var ow = Math.Min(r.xMax, o.xMax) - Math.Max(r.xMin, o.xMin);
            var oh = Math.Min(r.yMax, o.yMax) - Math.Max(r.yMin, o.yMin);
            if (ow > 0 && oh > 0)
                area += ow * oh;
        }
        return area;
    }
}
