// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead.Mods;

/// <summary>
/// Plan 2082: what the flight's layout tells a flight panel about the screen's top-left corner, the one place the core's own panels (the status panel) sit.
/// A left-column panel starts under it when it would otherwise run into it on a narrow screen. A panel that needs nothing from the core ignores it.
/// </summary>
/// <param name="TopLeft">The rectangle of the core's status panel at the top left (screen pixels). Empty (the default) when the core has none to give.</param>
public readonly record struct FlightPanelLayout(Rect2 TopLeft);

/// <summary>
/// Plan 2029: a panel a mod head draws on the flight screen (the flight's readouts, drawn by a bundled mod). The head adds <see cref="Control"/> to the flight's
/// layer, places it when the flight lays out (<see cref="Place"/>, also on its own first frame), and gives it the snapshot each frame (<see cref="Refresh"/>). The core
/// reads no panel by name: it asks <see cref="ModFlightPanels.RightOfCentreRect"/> and <see cref="ModFlightPanels.LeftOfCentreRect"/> where the two columns' panels end.
/// </summary>
public interface IModFlightPanel
{
    /// <summary>The panel's name across mods (its mod and its own name joined, for example <c>Readouts/orbit</c>); the harness finds it by it.</summary>
    string Key { get; }

    /// <summary>The panel itself, added to the flight's layer by the head.</summary>
    Control Control { get; }

    /// <summary>
    /// True when the panel sits in the right-hand column beside the centre clear region (under the tool rail's left edge). The core's layout keeps the stage stack and
    /// the tool panels clear of such a panel (plan 321), and the career bar clear of it (plan 427).
    /// </summary>
    bool RightOfCentre { get; }

    /// <summary>
    /// Plan 2082: True when the panel sits in the left-hand column, left of the centre clear region and under the status panel at the top left. The core's layout keeps the
    /// career bar, the heat line and the menu under such a panel, and moves it under the signal pill when the pill would cover it (as the altitude box was, plan 691).
    /// </summary>
    bool LeftOfCentre => false;

    /// <summary>Puts the panel where it goes for the current viewport. Called by the flight's layout and by the panel's own first frame.</summary>
    void Place(in FlightPanelLayout layout);

    /// <summary>Shows the flight's snapshot (one call per rendered frame, cheap when nothing changed).</summary>
    void Refresh(in FlightHudSnapshot snapshot);

    /// <summary>The graphics setting that shows optional position rows (plan 337). A panel without such a row ignores it (the default).</summary>
    void SetCoordinatesVisible(bool visible)
    {
    }
}

/// <summary>
/// Plan 2029: the flight panels of every enabled mod head, gathered in the order the heads were found. The flight's layout and refresh call these, so the core
/// names no panel: a switched-off mod has no head, so none of its panels exists.
/// </summary>
public static class ModFlightPanels
{
    private static IReadOnlyList<IModFlightPanel> _panels = Array.Empty<IModFlightPanel>();
    private static bool _panelsBuilt;

    /// <summary>
    /// Every flight panel of every enabled mod head, in head order. The list is kept while its panels live (the flight asks for them every frame). Plan 2274: a
    /// flight ends by freeing its HUD, and each panel is a child of that HUD, so the panel is freed with it. The next flight then gets the list built again by the
    /// heads (a head hands out new panels for freed ones). A list cached once held freed panels, and that flight's HUD failed to build.
    /// </summary>
    public static IReadOnlyList<IModFlightPanel> All
    {
        get
        {
            if (!_panelsBuilt || _panels.Any(panel => !Godot.GodotObject.IsInstanceValid(panel.Control)))
            {
                _panels = ModUi.Heads.SelectMany(head => head.FlightPanels).ToList();
                _panelsBuilt = true;
            }
            return _panels;
        }
    }

    /// <summary>The panel with <paramref name="key"/> (ignoring case), or null when no enabled mod draws it (the harness reads panels this way).</summary>
    public static IModFlightPanel? Find(string key) =>
        All.FirstOrDefault(panel => string.Equals(panel.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The first shown panel of the right-hand column, or null when none is shown (the harness reads its place).</summary>
    public static Control? RightOfCentreControl() => All.FirstOrDefault(panel => panel.RightOfCentre && panel.Control.Visible)?.Control;

    /// <summary>Plan 2082: the first panel of the left-hand column, shown or not, or null when no enabled mod draws one (the harness reads its place).</summary>
    public static Control? LeftOfCentreControl() => LeftOfCentreControls().FirstOrDefault();

    /// <summary>Plan 2082: every panel of the left-hand column (shown or not), in head order.</summary>
    public static IEnumerable<Control> LeftOfCentreControls() => All.Where(panel => panel.LeftOfCentre).Select(panel => panel.Control);

    /// <summary>Plan 2029: the graphics setting that shows the position row (plan 337), given to every flight panel.</summary>
    public static void SetCoordinatesVisible(bool visible)
    {
        foreach (var panel in All)
            panel.SetCoordinatesVisible(visible);
    }

    /// <summary>Places every flight panel for the current layout.</summary>
    /// <param name="layout">What the core's layout gives the panels (the status panel's rectangle at the top left).</param>
    public static void PlaceAll(in FlightPanelLayout layout)
    {
        foreach (var panel in All)
            panel.Place(layout);
    }

    /// <summary>Gives every flight panel the snapshot.</summary>
    public static void RefreshAll(in FlightHudSnapshot snapshot)
    {
        foreach (var panel in All)
            panel.Refresh(snapshot);
    }

    /// <summary>
    /// The rectangle the right-hand column's panels cover (the union of the visible panels with <see cref="IModFlightPanel.RightOfCentre"/>), or null when none is shown.
    /// The core's stage-stack and career-bar layout reads it instead of naming a panel.
    /// </summary>
    public static Rect2? RightOfCentreRect() => UnionOf(panel => panel.RightOfCentre);

    /// <summary>
    /// Plan 2082: the rectangle the left-hand column's panels cover (the union of the visible panels with <see cref="IModFlightPanel.LeftOfCentre"/>), or null when none is shown.
    /// The core's career bar, heat line and menu layout reads it instead of naming a panel.
    /// </summary>
    public static Rect2? LeftOfCentreRect() => UnionOf(panel => panel.LeftOfCentre);

    /// <summary>The union of the rectangles of the visible panels that <paramref name="inColumn"/> selects, or null when none is selected.</summary>
    private static Rect2? UnionOf(Func<IModFlightPanel, bool> inColumn)
    {
        Rect2? union = null;
        foreach (var panel in All)
        {
            if (!inColumn(panel) || !panel.Control.Visible)
                continue;
            var rect = new Rect2(panel.Control.Position, panel.Control.Size);
            union = union is { } soFar ? soFar.Merge(rect) : rect;
        }
        return union;
    }
}
