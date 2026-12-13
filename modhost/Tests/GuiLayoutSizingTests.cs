// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.ModHost.Native.Gui;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2010: the automatic layout's sizes in a window. A label takes the width its group has left and wraps at it when its style wraps; a layout scroll
/// view takes the width and the height the window has left (fitted once the window is laid out, so the items after it move with it); the wheel answer
/// scrolls the view and leaves the window where it is.
/// </summary>
[Collection("NativeWorld")]
public sealed class GuiLayoutSizingTests
{
    private const string Owner = "Test.Sizing";

    // Plan 2032: the layout is measured against the engine's defaults, not a skin or canvases an earlier test in this process left.
    public GuiLayoutSizingTests() => GuiTestIsolation.Begin();

    private static string LongText => string.Concat(Enumerable.Repeat("one two three four five six seven eight nine ten. ", 12));

    private static IReadOnlyList<GuiWindow> Pass(EventType type, Action body)
    {
        GuiRecorder.BeginPass(type);
        GuiRecorder.BeginBehaviour(Owner);
        body();
        GuiRecorder.EndPass();
        return GuiRecorder.LastFrame;
    }

    [Fact]
    public void A_label_with_word_wrap_wraps_at_the_width_its_window_leaves()
    {
        var wrap = new GUIStyle { wordWrap = true };
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(3, new Rect(0, 0, 200, 300), _ => GUILayout.Label(LongText, wrap), "wrapped"));
        var w = frame.Single(x => x.Id == 3);
        var label = w.Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.Contains('\n', label.Text);
        Assert.True(label.X + label.Width <= w.Width - 8 + 0.5, $"label ends at {label.X + label.Width}, window {w.Width}");
        Assert.Equal(w.Width - 16, label.Width, 1);
    }

    [Fact]
    public void A_GUI_label_in_a_rectangle_with_word_wrap_wraps_inside_the_rectangle()
    {
        // Plan 2012: KSPe's error box draws its message with GUI.Label(rect, text, style); the text ran past the window's right edge.
        var wrap = new GUIStyle { wordWrap = true };
        var frame = Pass(EventType.Repaint, () => GUI.Label(new Rect(10, 10, 220, 260), LongText, wrap));
        var label = frame.Single().Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.Contains('\n', label.Text);
        Assert.Equal(220, label.Width, 1);
        Assert.Equal(LongText.Replace(" ", "").Replace("\n", ""), label.Text.Replace(" ", "").Replace("\n", ""));
    }

    [Fact]
    public void A_GUI_label_without_word_wrap_keeps_its_text_whole()
    {
        var frame = Pass(EventType.Repaint, () => GUI.Label(new Rect(10, 10, 220, 260), LongText, new GUIStyle()));
        var label = frame.Single().Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.DoesNotContain('\n', label.Text);
    }

    [Fact]
    public void A_label_without_word_wrap_keeps_its_text_whole()
    {
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(4, new Rect(0, 0, 200, 300), _ => GUILayout.Label(LongText, new GUIStyle()), "plain"));
        var label = frame.Single(x => x.Id == 4).Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.DoesNotContain('\n', label.Text);
    }

    [Fact]
    public void A_stretched_scroll_view_fills_the_window_and_the_item_after_it_stays_inside()
    {
        var wrap = new GUIStyle { wordWrap = true };
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(5, new Rect(0, 0, 300, 400), _ =>
        {
            var pos = GUILayout.BeginScrollView(Vector2.zero, new GUIStyle());
            GUILayout.Label(LongText, wrap);
            GUILayout.EndScrollView();
            GUILayout.Space(4);
            GUILayout.Button("Close");
        }, "stretch"));
        var w = frame.Single(x => x.Id == 5);
        var scroll = w.Elements.Single(e => e.Kind == GuiElementKind.ScrollView);
        var close = w.Elements.Single(e => e.Kind == GuiElementKind.Button);
        Assert.Equal(400, w.Height, 1);
        Assert.True(scroll.Height > 300, $"scroll view is {scroll.Height} high");
        Assert.True(scroll.X + scroll.Width <= w.Width - 8 + 0.5, "scroll view stays in the window's width");
        Assert.True(close.Y + close.Height <= w.Height - 8 + 0.5, $"close button ends at {close.Y + close.Height}");
        Assert.True(close.Y >= scroll.Y + scroll.Height - 0.5, "close button sits under the scroll view");
    }

    [Fact]
    public void A_GUI_label_the_mod_drew_at_the_window_bottom_after_a_stretched_scroll_view_stays_where_it_was_drawn()
    {
        // Plan 2325: TAC's footer label and corner grip are drawn with GUI.Label at the window's bottom (y = height - 13 and height - 16) after a
        // layout scroll view. The view stretches to fill the window (200 -> 272 here); the footer moved down by the stretch (to y 347, below the frame).
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(6, new Rect(0, 0, 300, 300), _ =>
        {
            GUILayout.BeginScrollView(Vector2.zero, new GUIStyle());
            GUILayout.Label("row");
            GUILayout.EndScrollView();
            GUI.Label(new Rect(4, 287, 280, 12), "footer");
        }, "footer"));
        var w = frame.Single(x => x.Id == 6);
        var scroll = w.Elements.Single(e => e.Kind == GuiElementKind.ScrollView);
        var footer = w.Elements.Single(e => e.Kind == GuiElementKind.Label && e.Text == "footer");
        Assert.True(scroll.Height > 200, $"scroll view is {scroll.Height} high");
        Assert.Equal(287, footer.Y, 1);
        Assert.True(footer.Y + footer.Height <= w.Height + 0.5, $"footer ends at {footer.Y + footer.Height}, the window is {w.Height} high");
    }

    [Fact]
    public void A_wheel_answer_scrolls_the_view_and_the_window_stays_put()
    {
        var wrap = new GUIStyle { wordWrap = true };
        void Window(Vector2 pos) => GUILayout.Window(6, new Rect(40, 50, 300, 200), _ =>
        {
            GUILayout.BeginScrollView(pos, new GUIStyle());
            GUILayout.Label(LongText, wrap);
            GUILayout.EndScrollView();
        }, "wheel");
        var first = Pass(EventType.Repaint, () => Window(Vector2.zero)).Single(x => x.Id == 6);
        var view = first.Elements.Single(e => e.Kind == GuiElementKind.ScrollView);
        Assert.True(view.ContentHeight > view.Height, "the content is taller than the view");

        GuiRecorder.Scroll(view.Key, 0f, 60f);
        var after = Pass(EventType.ScrollWheel, () => Window(Vector2.zero)).Single(x => x.Id == 6);
        var moved = after.Elements.Single(e => e.Kind == GuiElementKind.ScrollView);
        Assert.Equal(60f, moved.ScrollY, 1);
        Assert.Equal(first.X, after.X, 3);
        Assert.Equal(first.Y, after.Y, 3);
    }

    [Fact]
    public void A_GUI_window_whose_label_is_taller_than_the_window_scrolls_and_the_text_starts_at_its_top()
    {
        // Plan 2014: KSPe's error box is a GUI.Window whose message label is taller than the window. The text starts at the window's inner top (the label's
        // top, not middle-aligned above the frame), its label grows to hold its lines, and a scroll view over the inner area holds the content.
        var wrap = new GUIStyle { wordWrap = true };
        var frame = Pass(EventType.Repaint, () => GUI.Window(7, new Rect(40, 50, 300, 200), _ => GUI.Label(new Rect(10, 20, 260, 60), LongText, wrap), "overflow"));
        var w = frame.Single(x => x.Id == 7);
        var view = w.Elements.Single(e => e.Kind == GuiElementKind.ScrollView);
        var label = w.Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.True(view.ContentHeight > view.Height, $"content {view.ContentHeight} is taller than the view {view.Height}");
        Assert.Equal(20f, view.Y, 1);
        Assert.Equal(200f - 20f - 8f, view.Height, 1);
        Assert.Equal(0f, view.ScrollY, 1);
        Assert.True(label.Height > 60f, $"label grew to {label.Height} for its lines");
        Assert.Equal(20f, label.Y, 1);
        Assert.Equal(w.Elements.IndexOf(view), label.ClipIndex);
        Assert.Equal(GuiElementKind.ScrollView, w.Elements[0].Kind);
    }

    [Fact]
    public void A_wheel_answer_scrolls_a_GUI_window_whose_content_overflows_and_the_window_stays_put()
    {
        // Plan 2014: the wheel over the overflowing text moves the text inside the frame; the window does not move (plan 2012's rule).
        var wrap = new GUIStyle { wordWrap = true };
        void Window() => GUI.Window(8, new Rect(40, 50, 300, 200), _ => GUI.Label(new Rect(10, 20, 260, 60), LongText, wrap), "overflow wheel");
        var first = Pass(EventType.Repaint, Window).Single(x => x.Id == 8);
        var view = first.Elements.Single(e => e.Kind == GuiElementKind.ScrollView);
        var label = first.Elements.Single(e => e.Kind == GuiElementKind.Label);

        GuiRecorder.Scroll(view.Key, 0f, 40f);
        var after = Pass(EventType.ScrollWheel, Window).Single(x => x.Id == 8);
        var moved = after.Elements.Single(e => e.Kind == GuiElementKind.ScrollView);
        var text = after.Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.Equal(40f, moved.ScrollY, 1);
        Assert.Equal(label.Y - 40f, text.Y, 1);
        Assert.Equal(first.X, after.X, 3);
        Assert.Equal(first.Y, after.Y, 3);
        Assert.Equal(first.Height, after.Height, 3);
    }

    [Fact]
    public void A_GUI_window_whose_content_fits_gets_no_scroll_view()
    {
        var frame = Pass(EventType.Repaint, () => GUI.Window(9, new Rect(40, 50, 300, 200), _ => GUI.Label(new Rect(10, 20, 260, 20), "short", new GUIStyle()), "fits"));
        var w = frame.Single(x => x.Id == 9);
        Assert.DoesNotContain(w.Elements, e => e.Kind == GuiElementKind.ScrollView);
        Assert.Single(w.Elements);
    }

    [Fact]
    public void A_fixed_width_group_grows_to_the_width_its_content_needs_and_the_item_after_it_moves_with_it()
    {
        // Plan 2023: FAR's left column is BeginVertical(Width 250) with rows that need 421 px; the right column started under the rows.
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(10, new Rect(0, 0, 900, 300), _ =>
        {
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(250));
            GUILayout.BeginHorizontal();
            GUILayout.Label("row", GUILayout.Width(80));
            GUILayout.BeginHorizontal(GUILayout.Width(100));
            GUILayout.TextField("0.00000");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal(GUILayout.Width(100));
            GUILayout.TextField("1.00000");
            GUILayout.EndHorizontal();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Label("right column");
            GUILayout.EndHorizontal();
        }, "grow"));
        var w = frame.Single(x => x.Id == 10);
        var right = w.Elements.Single(e => e.Kind == GuiElementKind.Label && e.Text == "right column");
        var fields = w.Elements.Where(e => e.Kind == GuiElementKind.TextField).ToList();
        Assert.Equal(2, fields.Count);
        var rowEnd = fields.Max(f => f.X + f.Width);
        Assert.True(right.X >= rowEnd - 0.5, $"the right column ({right.X}) starts at or after the row's end ({rowEnd})");
        Assert.True(right.X > 8 + 250, $"the right column starts after the row's own width ({right.X})");
    }

    [Fact]
    public void A_toolbar_cells_are_as_wide_as_its_widest_text_so_no_tab_is_cut()
    {
        // Plan 2023: FAR's tabs were 80 px cells and "Difficulty and Scale" was cut to "Difficulty an".
        var texts = new[] { "Difficulty and Scale", "Aero" };
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(11, new Rect(0, 0, 600, 200), _ => GUILayout.Toolbar(0, texts), "tabs"));
        var bar = frame.Single(x => x.Id == 11).Elements.Single(e => e.Kind == GuiElementKind.Toolbar);
        var widest = texts.Max(t => GUI.skin.button.CalcSize(new GUIContent(t)).x);
        Assert.Equal(widest * texts.Length, bar.Width, 1);
        Assert.Equal(2, bar.Columns);
        Assert.True(bar.Width / bar.Columns >= GUI.skin.button.CalcSize(new GUIContent(texts[0])).x - 0.5);
    }

    [Fact]
    public void Text_sizes_follow_the_head_s_measure_when_one_is_set_and_the_estimate_when_not()
    {
        // Plan 2023: the head measures the font it draws with; a label's width follows the measure, not the 0.6 em estimate.
        var style = new GUIStyle { fontSize = 12 };
        var estimate = style.CalcSize(new GUIContent("Cl (r,g,b):")).x;
        GuiRecorder.TextMeasure = (s, size) => s.Length * size * 0.4;
        try
        {
            var measured = style.CalcSize(new GUIContent("Cl (r,g,b):")).x;
            Assert.Equal(11 * 12 * 0.4 + 8, measured, 1);
            Assert.True(measured < estimate, $"measured {measured} is narrower than the estimate {estimate}");
        }
        finally
        {
            GuiRecorder.TextMeasure = null;
        }
        Assert.Equal(estimate, style.CalcSize(new GUIContent("Cl (r,g,b):")).x, 3);
    }

    [Fact]
    public void A_label_in_a_row_takes_its_one_line_width_and_is_not_wrapped()
    {
        // Plan 2049: Kerbal Alarm Clock's "Alarm List" header label was given a width the original's font fits in one line; in this font the mod's
        // width wrapped it onto two lines in the row. A label in a row keeps its one line, at least as wide as its text.
        var style = new GUIStyle { wordWrap = true, fontSize = 13 };
        var natural = style.CalcSize(new GUIContent("Alarm List")).x;
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(3, new Rect(0, 0, 300, 120), _ =>
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Alarm List", style, GUILayout.Width(40));
            GUILayout.Button("Add");
            GUILayout.EndHorizontal();
        }, "row"));
        var w = frame.Single(x => x.Id == 3);
        var label = w.Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.DoesNotContain('\n', label.Text);
        Assert.False(label.Wrapped);
        Assert.True(label.InRow);
        Assert.True(label.Width >= natural - 0.5, $"label {label.Width} is narrower than its one line {natural}");
        var button = w.Elements.Single(e => e.Kind == GuiElementKind.Button);
        Assert.True(button.X >= label.X + label.Width - 0.5, "the row's next control starts after the label, not over it");
    }

    [Fact]
    public void A_layout_window_whose_column_has_a_height_option_shorter_than_its_rows_still_holds_every_row()
    {
        // The window is as tall as its layout (GUILayout.Window), and a group's Height option is its least height: the aerodynamics mod's flight window opens
        // its column with Height(100) and has rows to 360. The window ended 130 px tall with the rows drawn below its frame.
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(21, new Rect(0, 0, 200, 0), _ =>
        {
            GUILayout.BeginVertical(GUILayout.Height(100));
            for (var i = 0; i < 12; i++)
                GUILayout.Label("row " + i);
            GUILayout.EndVertical();
        }, "fit"));
        var w = frame.Single(x => x.Id == 21);
        var lowest = w.Elements.Max(e => e.Y + e.Height);
        Assert.True(lowest > 200, $"the rows reach {lowest}");
        Assert.True(w.Height >= lowest, $"the window is {w.Height} tall and its rows reach {lowest}");
    }

    [Fact]
    public void A_group_whose_Height_option_is_taller_than_its_rows_keeps_that_height()
    {
        // The control: the option is the least height, so a taller option still sets the window's height (the fix must not turn the option off).
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(22, new Rect(0, 0, 200, 0), _ =>
        {
            GUILayout.BeginVertical(GUILayout.Height(300));
            GUILayout.Label("one row");
            GUILayout.EndVertical();
        }, "tall"));
        var w = frame.Single(x => x.Id == 22);
        Assert.True(w.Height >= 300 + 20, $"the window is {w.Height} tall");
    }

    [Fact]
    public void A_label_in_a_column_that_wraps_is_marked_wrapped_and_keeps_its_style_padding()
    {
        // Plan 2049: the layout marks a label it broke across lines; the style's padding is recorded for the head's text inset.
        var style = new GUIStyle { wordWrap = true, padding = new RectOffset(3, 4, 5, 6) };
        var frame = Pass(EventType.Repaint, () => GUILayout.Window(3, new Rect(0, 0, 200, 300), _ => GUILayout.Label(LongText, style), "column"));
        var label = frame.Single(x => x.Id == 3).Elements.Single(e => e.Kind == GuiElementKind.Label);
        Assert.True(label.Wrapped);
        Assert.False(label.InRow);
        Assert.Equal(3, label.PadLeft);
        Assert.Equal(4, label.PadRight);
        Assert.Equal(5, label.PadTop);
        Assert.Equal(6, label.PadBottom);
    }
}
