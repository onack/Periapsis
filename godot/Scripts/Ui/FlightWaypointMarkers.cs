// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead.Ui;

/// <summary>
/// Plan 426: the survey waypoints of the accepted contracts that are near the controlled vessel, as markers over the ground in the flight view: a diamond standing on the ground at the waypoint, its name and the
/// distance. Only waypoints on the vessel's own body within <see cref="ShowRangeMetres"/> are listed (four times a second); every frame the list is projected through the flight camera, and a waypoint behind the
/// camera is not drawn. Flat 2D on the HUD layer, like the map's landing crosses.
/// </summary>
public sealed partial class FlightWaypointMarkers : Control
{
    /// <summary>A waypoint is marked from this surface distance, metres.</summary>
    public const double ShowRangeMetres = 25_000.0;

    private const ulong RefreshMs = 250;

    /// <summary>One marker on screen.</summary>
    public readonly record struct Marker(string Key, Vector2 Screen, string Text, bool InRange, bool IsTarget = false);

    private readonly DemoFreePlaySession _session;
    private readonly List<(ContractWaypointTarget Waypoint, double Distance, double SurfaceRadius)> _near = new();
    private readonly List<Marker> _markers = new();
    private readonly List<Marker> _drawn = new();
    private ulong _nextRefresh;

    public FlightWaypointMarkers(DemoFreePlaySession session)
    {
        _session = session;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    /// <summary>The markers placed at the last <see cref="Update"/> (for the harness).</summary>
    public IReadOnlyList<Marker> Markers => _markers;

    /// <summary>
    /// Plan 2355 slice E(c): the text of a flight marker: the label, the name and the distance, and the altitude a waypoint asks for (plan 587). The harness reads it here
    /// when the marker is off the screen.
    /// </summary>
    public static string MarkerText(ContractWaypointTarget waypoint, double distance) =>
        waypoint.Label + " " + waypoint.Name + "   " + DistanceText(distance)
        + (waypoint.MarkerAltitudeMetres is double height ? "   at " + DistanceText(height) + " altitude" : "");

    /// <summary>The distance text: metres under a kilometre, else kilometres.</summary>
    public static string DistanceText(double metres) =>
        metres < 1000.0 ? metres.ToString("0", CultureInfo.InvariantCulture) + " m" : (metres / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " km";

    /// <summary>Forgets the list and every marker (a map, a hub or another vessel is shown).</summary>
    public void Clear()
    {
        _near.Clear();
        _markers.Clear();
        _nextRefresh = 0;
        Redraw();
    }

    /// <summary>Lists the near waypoints now (the harness does not wait for the cadence).</summary>
    public void RefreshNow() => RefreshList();

    private void RefreshList()
    {
        _near.Clear();
        foreach (var (waypoint, distance) in _session.ContractWaypointsNear(ShowRangeMetres))
            _near.Add((waypoint, distance, _session.ContractWaypointMarkerRadius(waypoint) ?? 0.0));
        _nextRefresh = Time.GetTicksMsec() + RefreshMs;
    }

    /// <summary>Projects the near waypoints through <paramref name="camera"/> for the frame <paramref name="frame"/>.</summary>
    public void Update(Camera3D camera, RenderFrameSnapshot frame)
    {
        if (!_session.ContractsActive)
            return;
        if (Time.GetTicksMsec() >= _nextRefresh)
            RefreshList();
        _markers.Clear();
        var size = GetViewportRect().Size;
        foreach (var (waypoint, distance, surface) in _near)
        {
            RenderBodySnapshot? found = null;
            foreach (var body in frame.Bodies)
            {
                if (body.Id == waypoint.BodyId)
                    found = body;
            }
            if (found is not { } snapshot || surface <= 0.0)
                continue;
            var local = snapshot.CameraLocalPositionExact + BodyFixedFrame.ToInertial(waypoint.BodyFixedUnit * surface, snapshot.RotationAngle);
            var world = GodotFrames.WorldFromLocal(local);
            if (camera.IsPositionBehind(world))
                continue;
            var screen = camera.UnprojectPosition(world);
            if (screen.X < -40 || screen.Y < -40 || screen.X > size.X + 40 || screen.Y > size.Y + 40)
                continue;
            _markers.Add(new Marker(
                waypoint.ContractId.ToString(CultureInfo.InvariantCulture) + "_" + waypoint.ParameterId.ToString(CultureInfo.InvariantCulture),
                screen,
                MarkerText(waypoint, distance),
                distance <= waypoint.RangeMetres,
                _session.TargetWaypoint is { } target && target.ContractId == waypoint.ContractId && target.ParameterId == waypoint.ParameterId));
        }
        var same = _markers.Count == _drawn.Count;
        for (var i = 0; same && i < _markers.Count; i++)
            same = _markers[i] == _drawn[i];
        if (same)
            return;
        Redraw();
    }

    private void Redraw()
    {
        _drawn.Clear();
        _drawn.AddRange(_markers);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var half = UiTheme.Px(7f);
        var font = ThemeDB.FallbackFont;
        var fontSize = UiTheme.PxI(UiTheme.FontBody);
        var dark = new Color(0f, 0f, 0f, 0.65f);
        foreach (var marker in _drawn)
        {
            var colour = marker.InRange ? UiTheme.MapContractMatched : marker.IsTarget ? UiTheme.MapTarget : UiTheme.MapContract;
            var c = marker.Screen;
            var diamond = new[] { c + new Vector2(0, -half), c + new Vector2(half, 0), c + new Vector2(0, half), c + new Vector2(-half, 0) };
            DrawColoredPolygon(diamond, new Color(colour.R, colour.G, colour.B, 0.35f));
            DrawPolyline(new[] { diamond[0], diamond[1], diamond[2], diamond[3], diamond[0] }, dark, UiTheme.Px(4f), true);
            DrawPolyline(new[] { diamond[0], diamond[1], diamond[2], diamond[3], diamond[0] }, colour, UiTheme.Px(2f), true);
            var textPosition = c + new Vector2(half + UiTheme.Px(6f), fontSize * 0.35f);
            DrawString(font, textPosition + new Vector2(1, 1), marker.Text, HorizontalAlignment.Left, -1, fontSize, dark);
            DrawString(font, textPosition, marker.Text, HorizontalAlignment.Left, -1, fontSize, colour);
        }
    }
}
