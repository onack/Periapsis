// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// Plan 850: the list of a game's save points, one button each (label, vessel count, time, scene and the picture the save wrote beside it), newest first. The start menu's Load page and the
/// pause menu's Load page both fill their list through <see cref="Fill"/>, so the listing, the order and the wording are one piece of code.
/// </summary>
public static class SavePointList
{
    /// <summary>The width of a row's picture.</summary>
    public const float ThumbnailWidth = 128f;

    /// <summary>What a row shows as the name: the autosaves by rank, the quicksave, else the name the player typed.</summary>
    public static string Label(string name) => name switch
    {
        GameFolder.PersistentName => "Autosave",
        GameFolder.Autosave2Name => "Autosave 2",
        GameFolder.Autosave3Name => "Autosave 3",
        GameFolder.QuicksaveName => "Quicksave",
        _ => name,
    };

    /// <summary>The scene a save returns to, as words ("Space Centre" in the hub, else "Flight").</summary>
    public static string SceneLabel(string? worldMode) =>
        string.Equals(worldMode, FlightSavePoint.SpaceCentreMode, StringComparison.Ordinal) ? "Space Centre" : "Flight";

    /// <summary>Two lines (the label and the vessel count, then the time and the scene), so the time is never cut off beside the picture (plan 707).</summary>
    public static string Describe(SavePointEntry point, string? worldMode) =>
        string.Format(CultureInfo.InvariantCulture, "{0}   {2} vessel(s)\n{1}   {3}", Label(point.Name),
            TrackingStationModel.FormatUniversalTime(point.Meta.UniversalTime), point.Meta.VesselCount, SceneLabel(worldMode));

    /// <summary>
    /// Adds a button for each save point of <paramref name="slug"/> to <paramref name="list"/>. <paramref name="chosen"/> gets the point's name when one is pressed. The names of the rows
    /// go into <paramref name="names"/> and those that carry a picture into <paramref name="pictures"/>. Returns the buttons by point name (the harness presses them; a caller may disable one).
    /// <paramref name="missingOf"/> (plan 2299) gives the part names a save point holds that the install does not: such a save is an invalid game, its row is marked
    /// (<see cref="AddMissingMark"/>), greyed and cannot be pressed. Null checks nothing.
    /// </summary>
    public static IReadOnlyDictionary<string, Button> Fill(
        Container list, GameFolder folder, string slug, Action<string> chosen, List<string> names, List<string> pictures,
        Func<SavePointEntry, IReadOnlyList<string>>? missingOf = null)
    {
        var buttons = new Dictionary<string, Button>(StringComparer.Ordinal);
        foreach (var point in folder.ListSavePoints(slug))
        {
            names.Add(point.Name);
            var captured = point.Name;
            var button = UiKit.ActionButton(Describe(point, folder.ReadSavePointWorldMode(slug, point.Name)));
            button.Name = "Point_" + point.Name;
            button.Alignment = HorizontalAlignment.Left;
            button.CustomMinimumSize = new Vector2(0, UiTheme.Px(UiTheme.MenuButtonHeight));
            // Plan 649: the picture the save wrote beside it (no interface in it), when there is one.
            if (ThumbnailCapture.Load(folder.SavePointThumbnailPath(slug, point.Name)) is { } picture)
            {
                button.Icon = picture;
                button.ExpandIcon = true;
                button.IconAlignment = HorizontalAlignment.Left;
                button.AddThemeConstantOverride("icon_max_width", UiTheme.PxI(ThumbnailWidth));
                button.CustomMinimumSize = new Vector2(0, UiTheme.Px(ThumbnailWidth * 9f / 16f + 8f));
                pictures.Add(point.Name);
            }
            // Plan 2299: an invalid save (a part not installed) is marked, greyed and refuses the press.
            var missing = missingOf?.Invoke(point) ?? Array.Empty<string>();
            if (missing.Count > 0)
            {
                AddMissingMark(button, missing);
                IndentForMark(button, UiTheme.Px(MarkInset));
                button.Disabled = true;
            }
            button.Pressed += () => chosen(captured);
            list.AddChild(button);
            buttons[point.Name] = button;
        }
        return buttons;
    }

    /// <summary>Plan 2299: the left space a warning mark takes in a button, in unscaled pixels (the mark is 22 px, 6 px from the edge).</summary>
    public const float MarkInset = 34f;

    /// <summary>
    /// Plan 2299: the button's text starts after the warning mark: every state's left content margin is <paramref name="left"/>. The states keep the kit's own looks
    /// (as an invalid game's row does in the start menu).
    /// </summary>
    public static void IndentForMark(Button button, float left)
    {
        foreach (var (state, look, hover) in new[]
                 {
                     ("normal", UiKit.ButtonLook.Idle, false), ("hover", UiKit.ButtonLook.Idle, true),
                     ("pressed", UiKit.ButtonLook.Active, false), ("disabled", UiKit.ButtonLook.Disabled, false),
                 })
        {
            var style = UiKit.ButtonStyle(look, hover);
            style.ContentMarginLeft = left;
            button.AddThemeStyleboxOverride(state, style);
        }
    }

    /// <summary>
    /// Plan 2299: the warning mark of an invalid game (the craft picker's icon, plan 2286), drawn at the left of <paramref name="button"/>, vertically centred; its tooltip
    /// names the parts the install does not hold. The caller indents the text (<see cref="IndentForMark"/>).
    /// </summary>
    public static Button AddMissingMark(Button button, IReadOnlyList<string> missing)
    {
        var side = UiTheme.Px(22);
        var mark = UiKit.GlyphButton("MissingParts", Txt.Get("#PERI_save_missing_parts_x", string.Join(", ", missing)), false,
            (icon, _, s, _) => UiKit.DrawWarning(icon, s, UiTheme.Loss));
        mark.CustomMinimumSize = new Vector2(side, side);
        mark.AnchorLeft = 0f;
        mark.AnchorRight = 0f;
        mark.AnchorTop = 0.5f;
        mark.AnchorBottom = 0.5f;
        mark.OffsetLeft = UiTheme.Px(6);
        mark.OffsetRight = UiTheme.Px(6) + side;
        mark.OffsetTop = -side / 2f;
        mark.OffsetBottom = side / 2f;
        button.AddChild(mark);
        return mark;
    }
}
