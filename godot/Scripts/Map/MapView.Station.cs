// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Godot;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead.Map;

/// <summary>
/// Plan 334: the map's station mode, the map of the tracking station. It is the same scene (bodies, orbit lines, markers, camera) with what belongs to a flight turned off: no primary vessel is
/// needed, no manoeuvre nodes, no editor, no M toggle. Every vessel of the world has an orbit line (the selected one emphasised) and a dot with its name, keyed by its index; a vessel on the
/// ground has a dot and no line. Only the selected vessel's apsides are labelled. A click picks the nearest dot or body (<see cref="FocusAt"/>), a drag with the right button turns, the wheel zooms;
/// the keys belong to the station's own controller.
/// </summary>
public sealed partial class MapView
{
    private readonly HashSet<int> _stationLanded = new();

    /// <summary>Points per orbit of the vessels that are not the selected one (the selected one has the full 2,048); an ellipse of 256 points is smooth at the size another vessel's line is looked at. [H]</summary>
    public const int StationOtherVesselSamples = 256;

    /// <summary>True while the map is shown as the tracking station's scene (<see cref="EnterStation"/>).</summary>
    public bool StationMode { get; private set; }

    /// <summary>Raised in station mode when a vessel is focused, whichever way (a click on its dot, the list, a key); the argument is its index in the world.</summary>
    public event Action<int>? Selected;

    /// <summary>The marker key of a vessel's dot in the station: "v" and its index.</summary>
    public static string StationKey(int index) => "v" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool TryStationKey(string key, out int index)
    {
        index = -1;
        return key.Length > 1 && key[0] == 'v' && int.TryParse(key.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out index);
    }

    /// <summary>Shows the map as the tracking station's scene: no focus yet (the controller sets one), the camera at the entry framing of the home body, the flight's events not raised.</summary>
    /// <param name="homeBodyRadiusMetres">The radius the entry distance is measured on.</param>
    public void EnterStation(double homeBodyRadiusMetres)
    {
        StationMode = true;
        FocusVesselIndex = -1;
        FocusBodyId = -1;
        _editor.CancelRetime();
        _menu.Close();
        _camera.OrbitMetres = MapCameraRules.MapEntryOrbitMetres(homeBodyRadiusMetres);
        _caption.Pill.Visible = false;
        SetActive(true, raise: false);
    }

    /// <summary>Hides the station's map again (the host gives the screen back to the hub).</summary>
    public void LeaveStation()
    {
        if (!StationMode)
            return;
        SetActive(false, raise: false);
        StationMode = false;
        _caption.Pill.Visible = true;
        FocusVesselIndex = -1;
        FocusBodyId = -1;
        HighlightContract(0); // plan 484
    }

    /// <summary>Plan 508: the camera distance, in radii, that frames one site or a tight group of waypoints (was 2.4: a contract's marker on the ground was too small to read). [H]</summary>
    public const double AimNearestRadii = 1.12;

    /// <summary>
    /// Plan 484: focuses body <paramref name="bodyId"/> and turns the camera to the middle of the given body-fixed directions (survey waypoints), far enough out that all of them show: close when they are near
    /// each other, further when they are spread over the globe.
    /// </summary>
    public void AimAtWaypoints(int bodyId, System.Collections.Generic.IReadOnlyList<Periapsis.Sim.Math.Vec3> bodyFixedUnits)
    {
        if (bodyFixedUnits.Count == 0)
            return;
        var sum = Periapsis.Sim.Math.Vec3.Zero;
        foreach (var unit in bodyFixedUnits)
            sum += unit;
        var centre = sum.SqrMagnitude > 1e-12 ? sum.Normalized : bodyFixedUnits[0].Normalized;
        var spread = 0.0;
        foreach (var unit in bodyFixedUnits)
            spread = System.Math.Max(spread, System.Math.Acos(System.Math.Clamp(Periapsis.Sim.Math.Vec3.Dot(centre, unit.Normalized), -1.0, 1.0)));
        Periapsis.Sim.Bodies.BodyRecord? record = null;
        foreach (var body in _session.World.Bodies)
        {
            if (body.Id == bodyId)
                record = body;
        }
        if (record is not { } found)
            return;
        var direction = GodotFrames.Direction(Periapsis.Sim.Frames.BodyFixedFrame.ToInertial(centre, found.RotationAngleAt(_session.World.UniversalTime))).Normalized();
        FocusBody(bodyId);
        // Plan 548: the camera looks straight at the middle of the waypoints (a tilt that was right at 2.4 radii put a site at 1.12 radii off the screen), and the distance is the one that brings the
        // farthest site inside the field of view.
        _camera.OrbitMetres = (found.EquatorialRadius ?? 600_000.0) * MapCameraRules.WaypointFrameRadii(spread, Mathf.DegToRad(_camera.Fov) * 0.5, AimNearestRadii);
        _camera.Yaw = System.Math.Atan2(direction.X, direction.Z);
        _camera.Pitch = System.Math.Clamp(System.Math.Asin(direction.Y), -1.5, 1.5);
    }

    /// <summary>Plan 508: a body's name beside its icon while the body is small on screen (under this many pixels of radius); a bigger disc is named on hover or focus, past its edge.</summary>
    public const float BodyNameIconPixels = 14f;

    /// <summary>What name each body's marker carried this frame ("" for none), by body id (for the harness).</summary>
    public Dictionary<int, string> BodyNames { get; } = new();

    /// <summary>The node of a body's sphere (for the harness).</summary>
    public Node3D SphereRoot(int bodyId) => _spheres[bodyId].Root;

    /// <summary>The screen radius of a body's disc in pixels (the vertical field of view is 60 degrees).</summary>
    public float BodyDiscPixels(Node3D root)
    {
        var distance = (root.Position - _camera.GlobalPosition).Length();
        if (distance <= 1e-9f)
            return float.MaxValue;
        return (float)(root.Basis.Scale.X / distance * GetViewport().GetVisibleRect().Size.Y / (2.0 * System.Math.Tan(Mathf.DegToRad(_camera.Fov) * 0.5)));
    }

    private void PlaceBodyName(Periapsis.Sim.Bodies.BodyRecord body, Node3D root, Color colour, bool pill)
    {
        var name = body.ShownName ?? Periapsis.Data.Localization.OwnText.Get("#PERI_map_body_n", body.Id.ToString());
        var radiusPixels = BodyDiscPixels(root);
        var shift = 0f;
        // Plan 515: the name goes with the body's faded lines, and is not drawn where a nearer body's disc covers it.
        var fade = BodyLinesFade(body);
        if (fade <= 0.003f || IsCoveredByNearerBody(body.Id, root))
        {
            BodyNames[body.Id] = "";
            _markers.Place("body" + body.Id, root.Position, _camera, colour, "", dot: false, pill: pill);
            return;
        }
        if (radiusPixels >= BodyNameIconPixels)
        {
            var focused = body.Id == FocusBodyId;
            // Plan 705: no hover name on a body seen up close (its disc fills much of the view); a focused body keeps its name past the edge.
            // Plan 726: the same size rule for a focused body: on a wide view a disc of several hundred pixels still had its edge inside the margin and the name sat over the middle.
            var smallEnough = MapCameraRules.HoverNameAllowed(radiusPixels, GetViewport().GetVisibleRect().Size.Y);
            var hovered = smallEnough
                && !_camera.IsPositionBehind(root.Position)
                && _camera.UnprojectPosition(root.Position).DistanceTo(GetViewport().GetMousePosition()) <= radiusPixels;
            var edgeX = _camera.IsPositionBehind(root.Position) ? float.MaxValue : _camera.UnprojectPosition(root.Position).X + radiusPixels;
            if (!smallEnough || (!focused && !hovered) || edgeX > GetViewport().GetVisibleRect().Size.X - UiTheme.Px(120f))
                name = ""; // a disc that fills the view has its edge off screen: no name rather than one over its middle
            else
                shift = Mathf.Min(radiusPixels, 4000f) + UiTheme.Px(4f); // past the disc's edge, never over its middle
        }
        BodyNames[body.Id] = name;
        _markers.Place("body" + body.Id, root.Position, _camera, colour, name, dot: false, pill: pill, labelShiftPixels: shift, labelAlpha: fade);
    }

    /// <summary>Plan 515: true when the point of body <paramref name="bodyId"/> lies inside the disc of another, visible body that is nearer to the camera.</summary>
    public bool IsCoveredByNearerBody(int bodyId, Node3D root)
    {
        if (_camera.IsPositionBehind(root.Position))
            return false;
        var at = _camera.UnprojectPosition(root.Position);
        var own = (root.Position - _camera.GlobalPosition).LengthSquared();
        foreach (var (otherId, other) in _spheres)
        {
            if (otherId == bodyId || !other.Root.Visible || _camera.IsPositionBehind(other.Root.Position))
                continue;
            if ((other.Root.Position - _camera.GlobalPosition).LengthSquared() >= own)
                continue;
            if (_camera.UnprojectPosition(other.Root.Position).DistanceTo(at) < BodyDiscPixels(other.Root))
                return true;
        }
        return false;
    }

    private void HandleStationInput(InputEvent @event)
    {
        if (!Active)
            return;
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } left:
                // Plan 484: a survey waypoint's dot is picked before a body or a vessel under it.
                if (PickWaypoint(left.Position) is { } waypoint)
                    WaypointPicked?.Invoke(waypoint.ContractId, waypoint.ParameterId);
                else
                    FocusAt(left.Position);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } right:
                _dragging = right.Pressed;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                Zoom(+1);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                Zoom(-1);
                break;
            case InputEventMouseMotion motion when _dragging:
                _camera.Drag(motion.Relative);
                break;
        }
    }

    private void PrepareStationQuery(ref OrbitLineQuery query, Periapsis.Sim.World.World world)
    {
        query.AllVessels = true;
        query.Plan = null;
        query.DetailVessel = FocusVesselIndex;
        query.OtherVesselSamples = StationOtherVesselSamples;
        _stationLanded.Clear();
        for (var i = 0; i < world.Vessels.Count; i++)
        {
            if (_session.IsVesselOnGround(i))
                _stationLanded.Add(i);
        }
        query.LandedVessels = _stationLanded;
        _lineNodes.EmphasisedVessel = FocusVesselIndex;
    }

    private static Color StationColour(WorldVessel entry) => entry.Kind switch
    {
        VesselKind.Eva => UiTheme.StationCrew,
        VesselKind.Flag => UiTheme.StationFlag,
        VesselKind.SpaceObject => UiTheme.TextDim, // plan 688
        _ => VesselTypes.Effective(entry.Kind, entry.Vessel.Name, entry.TypeName) == VesselTypes.Debris ? UiTheme.StationDebris : UiTheme.StationCraft,
    };

    private void UpdateStationOverlay(Periapsis.Sim.World.World world)
    {
        _markers.Begin();
        _arrows.Begin(); // the station draws no burn arrows: none left over from the flight map
        _arrows.End();
        // Only the selected vessel's apsides are labelled.
        foreach (var marker in _set.Markers)
        {
            if (marker.VesselIndex != FocusVesselIndex)
                continue;
            if (marker.Kind is OrbitMarkerKind.AscendingNode or OrbitMarkerKind.DescendingNode)
                continue;
            var isPe = marker.Kind == OrbitMarkerKind.Periapsis;
            _markers.Place(isPe ? "pe" : "ap", MapPosition(marker.Position), _camera,
                isPe ? UiTheme.MapPeriapsis : UiTheme.MapApoapsis, marker.Label, dot: true, pill: true, labelOutline: OpaqueRing(UiTheme.MapVesselOrbit));
        }
        PlacePatchMarkers(FocusVesselIndex);
        for (var i = 0; i < world.Vessels.Count; i++)
        {
            var entry = world.Vessels[i];
            if (entry.Kind == VesselKind.GroundFixture || !_session.TryVesselInertialPosition(i, out var inertial))
                continue;
            if (!_session.SpaceObjectKnown(i))
                continue; // plan 772: an unknown object the station's level does not detect is not marked
            var selected = i == FocusVesselIndex;
            if (!selected && !Ui.VesselTypeFilterStore.Filter.Shows(entry.Kind, entry.Vessel.Name, entry.TypeName))
                continue; // plan 1426: a kind the game's type filter hides (flags included) is not marked, unless it is the selected one
            if (FarVesselHidden(world, i, selected))
                continue; // plan 1565
            var stationName = entry.Kind == VesselKind.SpaceObject && entry.SpaceObject is { IsTracked: false } ? Periapsis.Data.Localization.OwnText.Get("#PERI_sim_ts_unknown_object_name") : entry.Vessel.Name ?? Periapsis.Data.Localization.OwnText.Get("#PERI_map_vessel_n", i.ToString());
            var near = selected || VesselNameShown(world, i);
            _markers.Place(StationKey(i), MapPosition(inertial - _origin), _camera, selected ? UiTheme.Accent : StationColour(entry),
                near ? stationName : "", dot: true, pill: false, dotPixels: selected ? UiTheme.MapDotSize * 1.4f : null);
            _markers.SetTooltip(StationKey(i), near ? "" : stationName);
        }

        // A name only for a body the view is about, as in the flight's map.
        var named = new HashSet<int> { LodBodyId(world), FocusBodyId };
        foreach (var line in _set.Lines)
        {
            if (line.Kind == OrbitLineKind.Body && line.Alpha >= 0.99f)
                named.Add(line.OwnerId);
        }
        foreach (var contractBody in _contractTargets.BodyIds)
            named.Add(contractBody); // plan 426
        foreach (var body in world.Bodies)
        {
            if (!named.Contains(body.Id) || !_spheres.TryGetValue(body.Id, out var entry))
                continue;
            var focused = body.Id == FocusBodyId;
            var isContract = _contractTargets.BodyIds.Contains(body.Id);
            PlaceBodyName(body, entry.Root, isContract ? UiTheme.MapContract : focused ? UiTheme.Accent : UiTheme.TextDim, isContract);
        }
        PlaceContractMarkers(world); // plan 426: the ghost orbits and waypoints, offered contracts' too
        _markers.End();
    }
}
