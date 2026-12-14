// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead.Map;

/// <summary>
/// The map view (plan 269, Godot step 5 part A): a second scene layer beside the flight scene. M shows it, M again returns to flight; Tab / Shift+Tab walk
/// the focus through the bodies, then the vessels, then none (the shared <see cref="MapCameraRules"/> order, as the Unity camera does); a double click
/// on a body or the vessel focuses it; a right drag turns the camera (plan 331: as in the other scenes; the left button belongs to the manoeuvre editor) and the wheel zooms.
/// </summary>
/// <remarks>
/// Everything of the map is on visual layer 2 and the flight scene on layer 1, each camera and light sees its own layer, so the flight world is neither
/// drawn nor lit under the map and nothing of the flight scene has to be hidden. Positions are the world's inertial doubles relative to the focus,
/// mapped to Godot axes and scaled by <see cref="MapScale"/> (<see cref="MapCameraRules.MapDisplayFactor"/>, 1e-6; the farthest planet is ~1e11 m = 1e5 units out, inside the depth range): the engine is double precision, the scale is only for the depth
/// range and is applied at the last step, after the sampler. Bodies are spheres at scale (never smaller than <see cref="UiTheme.MapMinBodyFraction"/> of
/// the camera distance, so a far moon is still a dot) with the flight scene's colour-map materials. The orbit lines and Ap/Pe markers come from the shared
/// <see cref="OrbitLines"/>; <see cref="OrbitLineNodes"/> draws the lines, <see cref="MapMarkers"/> the dots and labels. The HUD stays, as it does in the
/// Unity map view; only the part windows go (they belong to the vessel the map is not showing).
/// <para>Plan 270 adds the manoeuvre nodes: the planned orbit of every node (ghost lines), the nodes' dots and burn arrows come from the same shared <see cref="OrbitLines"/> sample
/// (the query's plan); <see cref="ManoeuvreEditor"/> places a node by a click on a line, selects and retimes it by its dot, and opens <see cref="NodeContextMenu"/> on a right click.</para>
/// </remarks>
public sealed partial class MapView : Node3D
{
    /// <summary>Visual layer 2: what the map draws and the map camera and light see.</summary>
    public const uint MapLayerMask = 2;

    /// <summary>Display units per metre.</summary>
    public const double MapScale = MapCameraRules.MapDisplayFactor;

    private readonly DemoFreePlaySession _session;
    private readonly BodyNodes _bodies;
    private readonly Action<string> _log;
    private readonly OrbitLines _lines = new() { RebuildOnWorker = true }; // plan 1724: a burning path is rebuilt off the frame
    private readonly OrbitLineSet _set = new();
    private readonly Dictionary<int, (Node3D Root, MeshInstance3D Sphere)> _spheres = new();
    private readonly HashSet<int> _ringed = new(); // plan 1645: bodies whose rings were looked for
    private readonly Dictionary<int, BodyOverlayNodes?> _overlaid = new(); // plan 1650: bodies whose clouds and lights were looked for
    private readonly Dictionary<int, Vector2> _bodyScreen = new();
    private readonly Dictionary<int, double> _bodyRadiusPixels = new();

    /// <summary>The drawn radius in pixels of a pickable body this frame (harness).</summary>
    public IReadOnlyDictionary<int, double> BodyRadiusPixels => _bodyRadiusPixels;
    private int _nameFamily = -1;
    private float _nameSystemFade = 1f;

    /// <summary>
    /// Plan 515: how much of a body's lines (and so its name and icon) the system-focus fade leaves, 0 to 1, the same factor <c>OrbitLines.BodyOrbitAlpha</c> applies to the body's orbit
    /// (a body outside the focused family). The focus, the body the view is about and its family keep theirs.
    /// </summary>
    public float BodyLinesFade(Periapsis.Sim.Bodies.BodyRecord body)
    {
        // Plan 1654: a moon zoomed out to a speck on its planet goes with its orbit line (the set holds each moon's far-zoom fade; a kept moon has 1).
        var moon = _set.MoonFade.TryGetValue(body.Id, out var moonFade) ? moonFade : 1f;
        if (_nameSystemFade >= 1f || body.Id == FocusBodyId || body.Id == _nameFamily)
            return moon;
        var outside = body.ParentId is not int parent || parent == OrbitLines.StarBodyId || parent != _nameFamily;
        return outside ? _nameSystemFade * moon : moon;
    }

    /// <summary>Plan 1654: the moons the far-zoom rule keeps this frame (reused, filled by <see cref="FillKeptMoons"/>).</summary>
    private readonly HashSet<int> _keptMoons = new();

    /// <summary>
    /// Plan 1654: the moons never hidden at far zoom: the focus, the body the view is about (the craft's), the target, the contract bodies, and each body the craft's path
    /// (or a planned one) enters, read off last frame's lines (the set is rebuilt after this), so nothing is sampled for it.
    /// </summary>
    private void FillKeptMoons(Periapsis.Sim.World.World world)
    {
        _keptMoons.Clear();
        _keptMoons.Add(FocusBodyId);
        _keptMoons.Add(LodBodyId(world));
        var primary = DemoFreePlaySession.PrimaryVesselIndex;
        if (!StationMode && primary >= 0 && primary < world.Vessels.Count)
            _keptMoons.Add(world.Vessels[primary].Vessel.DominantBodyId);
        if (_session.TargetBodyId is int target)
            _keptMoons.Add(target);
        foreach (var contractBody in _contractTargets.BodyIds)
            _keptMoons.Add(contractBody);
        foreach (var line in _set.Lines)
        {
            if (line.Kind is OrbitLineKind.Patch or OrbitLineKind.GhostPatch)
                _keptMoons.Add(line.AttractorId);
        }
    }
    private MapCamera _camera = null!;
    private OrbitLineNodes _lineNodes = null!;
    private MapMarkers _markers = null!;
    private ManoeuvreOverlay _arrows = null!;
    private NodeContextMenu _menu = null!;
    private PathContextMenu _pathMenu = null!;
    private ManoeuvreEditor _editor = null!;
    private DirectionalLight3D _light = null!;
    private CanvasLayer _canvas = null!;
    private CanvasLayer _menuLayer = null!;
    private Control _overlay = null!;
    private (PanelContainer Pill, Label Label) _caption;
    private string _captionText = "";

    /// <summary>The text of the caption pill at the map's lower left (the harness reads it).</summary>
    public string CaptionText => _captionText;

    private Vector2 _captionViewport;
    private float _captionLeft;

    /// <summary>Plan 1482: the right edge, in screen pixels, of what stands at the lower left of the flight screen (the hold-button column); the caption is placed right of it. Null: the fixed offset.</summary>
    public Func<float>? CaptionLeftEdge { get; set; }
    private StandardMaterial3D _fallbackMaterial = null!;
    private Vec3 _origin;
    private bool _dragging;
    private ulong _lastClickMs;
    private Vector2 _lastClickPosition;
    private int _lastBodyId = StarFallbackFocus;

    private const int StarFallbackFocus = -1;

    // Plan 1698: the focus on a manoeuvre node (the selected one, followed through edits) or on a point of an orbit line (fixed to its attractor).
    private bool _focusNode;
    private int _focusNodeCount;
    private Vec3 _nodeOrigin;
    private MapFocusPoint? _focusPoint;
    private MapFocusPoint? _pathPoint;

    /// <summary>The burn arrow's direction is where a step this fraction of the camera distance along the burn lands, on screen (geometry only; the arrow's length is the theme's).</summary>
    private const double ArrowProbeFraction = 0.02;

    public MapView(DemoFreePlaySession session, BodyNodes bodies, Action<string> log)
    {
        _session = session;
        _bodies = bodies;
        _log = log;
    }

    /// <summary>True while the map is shown.</summary>
    public bool Active { get; private set; }

    /// <summary>The keys of the map toggle and the focus cycle (plan 273: the shared bindings; M and Tab unless the player rebound them).</summary>
    public KeyBindings Bindings { get; set; } = new(null);

    /// <summary>Plan 385: the milliseconds a frame the planned-orbit rebuild may use while a node is dragged (the graphics preset's, <c>GraphicsQualityRules.NodeDragBudgetMs</c>).</summary>
    public double NodeDragBudgetMs { get; set; } = 3.0;

    private double _lastUpdateTicksMs;

    /// <summary>Plan 385 diagnostic: <c>PERIAPSIS_NODE_DRAG_OLD=1</c> drags a node with the old cadence (a rebuild every 200 ms at full quality, the handle on the lagging planned orbit).</summary>
    public static bool LegacyNodeDrag { get; } = System.Environment.GetEnvironmentVariable("PERIAPSIS_NODE_DRAG_OLD") == "1";

    /// <summary>Plan 385: samples per planned segment of the planned orbit as built last, and the smoothed cost of its last rebuild in milliseconds (the harness reads them).</summary>
    public int GhostSamples => _lines.GhostSamples;

    public double GhostCostMs => _lines.GhostCostMs;

    /// <summary>Raised after the map is shown or hidden; the host switches the flight camera, picker and HUD.</summary>
    public event Action<bool>? ActiveChanged;

    /// <summary>Raised when a click on an orbit line placed a manoeuvre node (the host opens the manoeuvre panel).</summary>
    public event Action? NodePlaced;

    /// <summary>The focused body, or -1 while a vessel or nothing is focused.</summary>
    public int FocusBodyId { get; private set; } = -1;

    /// <summary>Plan 1698: the map is framed on the selected manoeuvre node (<see cref="FocusNode"/>).</summary>
    public bool NodeFocusActive => _focusNode;

    /// <summary>Plan 1698: the map is framed on a point of an orbit line (<see cref="FocusPathPoint"/>).</summary>
    public bool PointFocusActive => _focusPoint is not null;

    /// <summary>The focused vessel's index, or -1 while a body or nothing is focused.</summary>
    public int FocusVesselIndex { get; private set; } = -1;

    public MapCamera Camera => _camera;

    /// <summary>What the sampler returned at the last update (inertial metres from <see cref="Origin"/>).</summary>
    public OrbitLineSet LastSet => _set;

    /// <summary>Inertial position of the map's origin (the focus) at the last update.</summary>
    public Vec3 Origin => _origin;

    /// <summary>The map light's direction toward the sun in map space (unit).</summary>
    public Vector3 SunDirection => _light.GlobalBasis.Z.Normalized();

    public string LightDebug() => $"visible {_light.IsVisibleInTree()} energy {_light.LightEnergy} mask {_light.LightCullMask} basis {_light.GlobalBasis} sphereLayers {(_spheres.Count > 0 ? _spheres.Values.First().Sphere.Layers : 0)} shadow {_light.ShadowEnabled} bake {_light.LightBakeMode}";
    public OrbitLineNodes LineNodes => _lineNodes;
    public MapMarkers Markers => _markers;

    /// <summary>Placing, selecting and retiming manoeuvre nodes (plan 270).</summary>
    public ManoeuvreEditor Editor => _editor;

    /// <summary>The context menu of a node (plan 270).</summary>
    public NodeContextMenu Menu => _menu;

    /// <summary>Plan 384: the popup of a click on an orbit path (Warp here, Add manoeuvre node).</summary>
    public PathContextMenu PathMenu => _pathMenu;

    /// <summary>Plan 384: the path menu option Warp here was chosen: the time to warp to (the host flight input does it).</summary>
    public event Action<double>? WarpRequested;

    /// <summary>The burn arrows drawn over the map (plan 270).</summary>
    public ManoeuvreOverlay Arrows => _arrows;

    /// <summary>Screen position of every body's sphere centre at the last update, by body id.</summary>
    public IReadOnlyDictionary<int, Vector2> BodyScreen => _bodyScreen;

    /// <summary>The sampler's cache statistics: vessel path rebuilds that were not a cache hit.</summary>
    public int VesselCacheMisses => _lines.VesselCacheMisses;

    /// <summary>Planned-orbit rebuilds so far (plan 270; a coasting, unedited plan should not add to it).</summary>
    public int GhostRebuilds => _lines.GhostRebuilds;

    /// <summary>Where the last <see cref="Update"/> spent its time, in milliseconds (plan 331; the harness's frame-cost report reads it).</summary>
    public (double Sample, double Bodies, double Lines, double Overlay, double Total) LastUpdateMs { get; private set; }

    public override void _Ready()
    {
        Name = "MapView";
        _fallbackMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.6f, 0.62f), Roughness = 0.95f };
        _camera = new MapCamera { Name = "MapCamera" };
        AddChild(_camera);
        _lineNodes = new OrbitLineNodes(this);
        _light = new DirectionalLight3D { Name = "MapSun", ShadowEnabled = false, LightCullMask = MapLayerMask, Layers = MapLayerMask };
        // Plan 331: the light is itself culled by the camera's mask. It sat on layer 1 (the default) and the map camera sees layer 2 only, so the map's light never lit anything.
        AddChild(_light);

        // Below the HUD (its layer is 1): the HUD draws over the labels.
        _canvas = new CanvasLayer { Layer = 0, Visible = false };
        _overlay = new Control { Theme = UiKit.BuildTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        _overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        CreateAbundanceUi(); // plan 685 (listed first in the Overlays tool)
        AttachModMapLayers(); // plan 1414, plan 2030: the mods' map layers (the scanned ground) list their rows here
        CreateContractAreaUi(); // plan 793
        CreateNetworkUi(); // plan 429: the link lines go under the markers
        CreateTransferPhaseUi(); // plan 1581
        _arrows = new ManoeuvreOverlay();
        _overlay.AddChild(_arrows);
        _markers = new MapMarkers();
        _overlay.AddChild(_markers);
        _landing = new MapLandingMarkers(); // plan 386
        _overlay.AddChild(_landing);
        _caption = UiKit.Pill("", UiTheme.FontBody, active: true);
        _overlay.AddChild(_caption.Pill);
        _menu = new NodeContextMenu();
        _menu.DeleteChosen += () => _session.RemoveSelectedManoeuvre();
        // Plan 710: Warp to node aims at the start of the selected node's burn; Edit node opens the manoeuvre panel on it.
        _menu.WarpChosen += () =>
        {
            if (_session.ManoeuvrePlan.SelectedNode is { } node)
                WarpRequested?.Invoke(_session.ManoeuvreBurnStartUt(node));
        };
        _menu.EditChosen += () => NodePlaced?.Invoke();
        _overlay.AddChild(_menu);
        _pathMenu = new PathContextMenu();
        _pathMenu.WarpChosen += ut => WarpRequested?.Invoke(ut);
        _pathMenu.AddNodeChosen += ut => _editor.AddNodeAt(ut);
        // Above the HUD (layer 1), so the popup is never hidden behind the navball or a panel when the click was near one.
        _menuLayer = new CanvasLayer { Layer = 2, Visible = false };
        _menuLayer.AddChild(_pathMenu);
        AddChild(_menuLayer);
        _editor = new ManoeuvreEditor(this, _session, _log);
        _editor.ContextMenuRequested += (index, position) =>
        {
            _pathMenu.Close();
            var seconds = index >= 0 && index < _session.ManoeuvrePlan.Count
                ? _session.ManoeuvreBurnStartUt(_session.ManoeuvrePlan.Nodes[index]) - _session.UniversalTime
                : double.PositiveInfinity;
            _menu.OpenAt(position, seconds);
        };
        _editor.PathClicked += (ut, position, absolute, attractor) =>
        {
            _menu.Close();
            // Plan 1698: the point the menu's Focus here takes, held about its attractor as the point is now.
            _pathPoint = attractor >= 0
                ? new MapFocusPoint(attractor, MapFocusModel.OffsetFromAttractor(absolute, CentreOf(_session.World, attractor)), ut)
                : null;
            var nodeRefusal = _session.ManeuverFacilityRefusal();
            _pathMenu.OpenAt(position, ut, _session.UniversalTime, nodeRefusal);
            _pathMenu.FocusButton.Disabled = _pathPoint is null;
            // Plan 1514: a click on the path of a locked map posts no toast; the disabled button's tooltip says what it needs.
        };
        _editor.NodePlaced += () => NodePlaced?.Invoke();
        // Plan 1698: Focus here on a node's popup frames the selected node (the popup selected it); on a path's popup it frames the point the click was on.
        _menu.FocusChosen += () => FocusNode();
        _pathMenu.FocusChosen += () =>
        {
            if (_pathPoint is { } point)
                FocusPathPoint(point);
        };
        CreateTargetMenu(); // Plan 416
        _canvas.AddChild(_overlay);
        AddChild(_canvas);
        Visible = false;
    }

    // ---- state ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Shows the map over the primary vessel (framing: the shared rule for its attractor), or returns to flight.</summary>
    public void Toggle()
    {
        if (Active)
            SetActive(false);
        else
            Enter();
    }

    private void Enter()
    {
        var world = _session.World;
        var index = DemoFreePlaySession.PrimaryVesselIndex;
        if (index < 0 || index >= world.Vessels.Count)
            return;
        FocusVesselIndex = index;
        FocusBodyId = -1;
        ClearNodeAndPointFocus();
        _camera.OrbitMetres = MapCameraRules.MapEntryOrbitMetres(NearbyBodyRadius(world));
        AimOutwardFromVessel(index);
        SetActive(true);
    }

    /// <summary>Plan 635: turns the camera to look at the focus from the side away from its body (the vessel and the near side of the planet face the camera), as the original's map opens.</summary>
    public void AimOutwardFromVessel(int index)
    {
        if (TryVesselOutward(index, out var outward))
            AimAlong(outward);
    }

    /// <summary>Plan 635: turns the camera to look at the home body's space centre from outside (the tracking station's opening view).</summary>
    public void AimAtSpaceCentre()
    {
        if (TrySpaceCentreOutward(out var outward))
            AimAlong(outward);
    }

    /// <summary>The inertial direction from the vessel's dominant body to the vessel.</summary>
    private bool TryVesselOutward(int index, out Vec3 outward)
    {
        outward = Vec3.Zero;
        var world = _session.World;
        if (index < 0 || index >= world.Vessels.Count)
            return false;
        var vessel = world.Vessels[index].Vessel;
        if (!world.BodyPositions.TryGetValue(vessel.DominantBodyId, out var bodyPosition))
            return false;
        var position = _session.TryVesselInertialPosition(index, out var inertial) ? inertial : SimPresentationAdapter.VesselInertialPosition(world, vessel);
        outward = position - bodyPosition;
        return true;
    }

    /// <summary>The inertial direction from the home body's centre to the space centre.</summary>
    private bool TrySpaceCentreOutward(out Vec3 outward)
    {
        outward = Vec3.Zero;
        var world = _session.World;
        foreach (var body in world.Bodies)
        {
            if (body.Id != _session.PadBodyId || _session.PadBodyFixedPosition.SqrMagnitude < 1e-12)
                continue;
            outward = Periapsis.Sim.Frames.BodyFixedFrame.ToInertial(_session.PadBodyFixedPosition, body.RotationAngleAt(world.UniversalTime));
            return true;
        }
        return false;
    }

    /// <summary>Harness: the angle in degrees between the camera's offset from the focus and the outward direction of the vessel (-1 when unknown).</summary>
    public double VesselFacingDegrees(int index) => TryVesselOutward(index, out var outward) ? FacingDegrees(outward) : -1.0;

    /// <summary>Harness: the angle in degrees between the camera's offset from the focus and the direction to the space centre (-1 when unknown).</summary>
    public double SpaceCentreFacingDegrees() => TrySpaceCentreOutward(out var outward) ? FacingDegrees(outward) : -1.0;

    private double FacingDegrees(Vec3 inertialOutward)
    {
        var want = GodotFrames.Direction(inertialOutward).Normalized();
        var have = _camera.GlobalPosition.Normalized();
        return Mathf.RadToDeg(System.Math.Acos(System.Math.Clamp(want.Dot(have), -1.0, 1.0)));
    }

    private void AimAlong(Vec3 inertialOutward)
    {
        if (inertialOutward.SqrMagnitude < 1e-12)
            return;
        var direction = GodotFrames.Direction(inertialOutward).Normalized();
        _camera.Yaw = System.Math.Atan2(direction.X, direction.Z);
        _camera.Pitch = System.Math.Clamp(System.Math.Asin(direction.Y), -1.5, 1.5);
    }

    private void SetActive(bool active, bool raise = true)
    {
        if (Active == active)
            return;
        Active = active;
        DisplayApplier.SetTemporalSuspended(active); // plan 473
        Visible = active;
        _canvas.Visible = active;
        _menuLayer.Visible = active;
        if (!active)
        {
            _editor.CancelRetime();
            _menu.Close();
            _targetMenu.Close();
        }
        if (active)
            _camera.MakeCurrent();
        if (raise)
            ActiveChanged?.Invoke(active);
        _log("[Periapsis.Godot] map view " + (active ? "on" : "off"));
    }

    /// <summary>Test and harness entry: shows or hides the map without a key.</summary>
    public void SetShown(bool shown)
    {
        if (shown)
        {
            if (!Active)
                Enter();
        }
        else
        {
            SetActive(false);
        }
    }

    /// <summary>Walks the focus one slot: bodies in world order, then vessels, then none (<see cref="MapCameraRules"/>).</summary>
    public void CycleFocus(int direction)
    {
        var world = _session.World;
        var bodyIds = new System.Collections.Generic.List<int>(world.Bodies.Count);
        foreach (var body in world.Bodies)
            bodyIds.Add(body.Id);
        var next = MapCameraRules.CycleFocus(new MapCameraRules.CameraFocus(FocusVesselIndex, FocusBodyId), direction, bodyIds, world.Vessels.Count);
        if (next.BodyId >= 0)
            FocusBody(next.BodyId);
        else if (next.VesselIndex >= 0)
            FocusVessel(next.VesselIndex);
        else
            ClearFocus();
    }

    /// <summary>Focuses a body; the camera is never left inside it.</summary>
    public void FocusBody(int bodyId)
    {
        FocusVesselIndex = -1;
        FocusBodyId = bodyId;
        ClearNodeAndPointFocus();
        _lastBodyId = bodyId;
        _camera.OrbitMetres = MapCameraRules.ClampOrbitMetres(
            MapCameraRules.FocusBodyOrbitMetres(_camera.OrbitMetres, RadiusOf(_session.World, bodyId)),
            true, false, RadiusOf(_session.World, bodyId));
    }

    /// <summary>Focuses a vessel.</summary>
    public void FocusVessel(int index)
    {
        if (index < 0 || index >= _session.World.Vessels.Count)
            return;
        FocusVesselIndex = index;
        FocusBodyId = -1;
        ClearNodeAndPointFocus();
        if (StationMode)
            Selected?.Invoke(index);
    }

    /// <summary>Drops the focus; the origin stays where it was.</summary>
    public void ClearFocus()
    {
        FocusVesselIndex = -1;
        FocusBodyId = -1;
        ClearNodeAndPointFocus();
    }

    /// <summary>
    /// Plan 1698: frames the selected manoeuvre node. The map follows it while it stays selected (an edit keeps the selection on the node it moves). False, and nothing
    /// changes, when no node is selected.
    /// </summary>
    public bool FocusNode()
    {
        var plan = _session.ManoeuvrePlan;
        if (!MapFocusModel.NodeFocusHolds(plan.SelectedIndex, plan.Count))
            return false;
        FocusVesselIndex = -1;
        FocusBodyId = -1;
        _focusPoint = null;
        _focusNode = true;
        _focusNodeCount = plan.Count;
        _nodeOrigin = _origin;
        return true;
    }

    /// <summary>Plan 1698: frames a point of an orbit line; the point stays on its line (it rides with the attractor the line is drawn about).</summary>
    public void FocusPathPoint(MapFocusPoint point)
    {
        FocusVesselIndex = -1;
        FocusBodyId = -1;
        _focusNode = false;
        _focusPoint = point;
        if (point.AttractorId >= 0)
            _lastBodyId = point.AttractorId;
    }

    private void ClearNodeAndPointFocus()
    {
        _focusNode = false;
        _focusPoint = null;
    }

    private static Vec3 CentreOf(Periapsis.Sim.World.World world, int bodyId) =>
        world.BodyPositions.TryGetValue(bodyId, out var centre) ? centre : Vec3.Zero;

    /// <summary>Plan 1698: a node focus ends when no node is selected, or when a node was removed (the selection then lands on a neighbour, which the focus must not take).</summary>
    private void SyncNodeFocus()
    {
        if (!_focusNode)
            return;
        var plan = _session.ManoeuvrePlan;
        if (!MapFocusModel.NodeFocusHolds(plan.SelectedIndex, plan.Count) || MapFocusModel.FocusLostToRemoval(_focusNodeCount, plan.Count))
        {
            ClearNodeAndPointFocus();
            return;
        }
        _focusNodeCount = plan.Count;
    }

    /// <summary>Plan 382: of the bodies whose markers overlap <paramref name="bodyId"/>'s and are within reach of the click, the one with the largest radius (a parent rather than its moon).</summary>
    private int LargestOverlapping(int bodyId, Vector2 screen, float limit)
    {
        if (!_bodyScreen.TryGetValue(bodyId, out var at))
            return bodyId;
        var world = _session.World;
        var best = bodyId;
        // Only an ancestor stands for its descendant (a moon's planet; the star never takes a planet's click), and only when it is under the click as well.
        for (var ancestor = ParentOf(world, bodyId); ancestor >= 0 && ancestor != OrbitLines.StarBodyId; ancestor = ParentOf(world, ancestor))
        {
            if (_bodyScreen.TryGetValue(ancestor, out var position) && position.DistanceTo(at) <= limit && position.DistanceTo(screen) <= limit)
                best = ancestor;
        }
        return best;
    }

    /// <summary>Focuses whichever body or vessel is nearest to a screen position, within <see cref="UiTheme.MapFocusClickPixels"/>. True when one was.</summary>
    public bool FocusAt(Vector2 screen)
    {
        var best = double.MaxValue;
        var bestBody = -1;
        var bestVessel = -1;
        var bestRadius = double.MaxValue;
        foreach (var pair in _bodyScreen)
        {
            // Plan 970: the distance is to the disc's edge (0 anywhere inside it), as the target pick does; a click on a big disc away from its centre missed.
            _bodyRadiusPixels.TryGetValue(pair.Key, out var radiusPixels);
            var edge = System.Math.Max(0.0, pair.Value.DistanceTo(screen) - radiusPixels);
            var d = edge * edge;
            // Inside several discs (a moon in front of its planet): the smaller one on screen.
            if (d < best || (d <= best && radiusPixels < bestRadius))
            {
                best = d;
                bestBody = pair.Key;
                bestVessel = -1;
                bestRadius = radiusPixels;
            }
        }
        if (StationMode)
        {
            // Plan 334: every vessel has a dot, keyed by its index.
            foreach (var pair in _markers.Screen)
            {
                if (!TryStationKey(pair.Key, out var index))
                    continue;
                var d = pair.Value.DistanceSquaredTo(screen);
                if (d < best)
                {
                    best = d;
                    bestBody = -1;
                    bestVessel = index;
                }
            }
        }
        else if (_markers.Screen.TryGetValue(VesselKey, out var vesselScreen) && vesselScreen.DistanceSquaredTo(screen) <= best)
        {
            best = vesselScreen.DistanceSquaredTo(screen);
            bestBody = -1;
            bestVessel = DemoFreePlaySession.PrimaryVesselIndex;
        }
        var limit = UiTheme.Px(UiTheme.MapFocusClickPixels);
        if (best > limit * limit)
            return false;
        if (bestVessel < 0)
            bestBody = LargestOverlapping(bestBody, screen, limit);
        if (bestVessel >= 0)
            FocusVessel(bestVessel);
        else
            FocusBody(bestBody);
        return true;
    }

    private const string VesselKey = "vessel";

    /// <summary>The marker key of a patch marker (plan 384): "pt{node}_{patch}_{kind}", the node -1 for the vessel's own path.</summary>
    public static string PatchMarkerKey(OrbitMarker marker) => "pt" + marker.NodeIndex + "_" + marker.PatchIndex + "_" + (int)marker.Kind;

    /// <summary>Plan 384: places the encounter patches' markers (encounter, escape, closest approach, apoapsis); <paramref name="onlyVessel"/> -1 for all, else just that vessel's own path.</summary>
    internal void PlacePatchMarkers(int onlyVessel)
    {
        foreach (var marker in _set.PatchMarkers)
        {
            if (onlyVessel >= 0 && !(marker.NodeIndex < 0 && marker.VesselIndex == onlyVessel))
                continue;
            var colour = marker.Kind switch
            {
                OrbitMarkerKind.Periapsis => UiTheme.MapPeriapsis,
                OrbitMarkerKind.Apoapsis => UiTheme.MapApoapsis,
                OrbitMarkerKind.Encounter => UiTheme.MapEncounterMarker,
                _ => UiTheme.MapEscapeMarker,
            };
            _markers.Place(PatchMarkerKey(marker), MapPosition(marker.Position), _camera, colour, marker.Label, dot: true, pill: true, labelOutline: OpaqueRing(UiTheme.MapPatch));
        }
    }

    private static Color OpaqueRing(Color line) => new(line.R, line.G, line.B);

    /// <summary>
    /// Plan 739: the key, dot colour and label ring of a marker of a sampled vessel's orbit: the controlled vessel's keep "pe"/"ap"/"an"/"dn" and the vessel orbit colour, another vessel's
    /// (the target) have the vessel index in the key and its own line colour.
    /// </summary>
    internal (string Key, Color Dot, Color Ring) VesselMarkerStyle(OrbitMarker marker)
    {
        var own = marker.VesselIndex < 0 || marker.VesselIndex == DemoFreePlaySession.PrimaryVesselIndex;
        var (prefix, dot) = marker.Kind switch
        {
            OrbitMarkerKind.Periapsis => ("pe", UiTheme.MapPeriapsis),
            OrbitMarkerKind.Apoapsis => ("ap", UiTheme.MapApoapsis),
            OrbitMarkerKind.AscendingNode => ("an", UiTheme.MapRelativeAscending),
            _ => ("dn", UiTheme.MapRelativeDescending),
        };
        var ring = own ? UiTheme.MapVesselOrbit : _session.TargetVesselIndex == marker.VesselIndex ? UiTheme.MapTargetOrbit : UiTheme.MapOtherVessel;
        return (own ? prefix : prefix + "-v" + marker.VesselIndex, dot, OpaqueRing(ring));
    }

    /// <summary>The marker key of a planned orbit's apsis: "pe3" / "ap3" for node 3 (the vessel's own are "pe" / "ap").</summary>
    public static string PlannedKey(OrbitMarker marker) => (marker.Kind switch { OrbitMarkerKind.Periapsis => "pe", OrbitMarkerKind.AscendingNode => "an", OrbitMarkerKind.DescendingNode => "dn", _ => "ap" }) + marker.NodeIndex;

    // ---- input ----------------------------------------------------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent @event)
    {
        if (StationMode)
        {
            // Plan 334: the station's own controller owns the keys; the map only turns, zooms and picks.
            HandleStationInput(@event);
            return;
        }
        if (@event is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (Bindings.Matches("camera.toggle_map", key))
            {
                Toggle();
                GetViewport().SetInputAsHandled();
            }
            else if (Active && Bindings.Matches("camera.cycle_focus", key))
            {
                CycleFocus(key.ShiftPressed ? -1 : +1);
                GetViewport().SetInputAsHandled();
            }
            else if (Active && Bindings.Matches("camera.focus_primary_craft", key))
            {
                // Plan 385: the key that refocuses the active craft in flight does the same in the map (after a double click on a moon, say).
                FocusVessel(DemoFreePlaySession.PrimaryVesselIndex);
                GetViewport().SetInputAsHandled();
            }
            else if (Active && key.Keycode == Key.Escape && (_editor.Retiming || _menu.Visible))
            {
                // Escape abandons a retime (the node goes back) or closes the menu.
                _editor.CancelRetime();
                _menu.Close();
                _pathMenu.Close();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (!Active)
            return;
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                if (button.Pressed)
                {
                    _menu.Close();
                    _pathMenu.Close();
                    _targetMenu.Close();
                    _editor.OnLeftPress(button.Position);
                    OnLeftPressed(button.Position);
                }
                else
                {
                    _editor.OnLeftRelease(button.Position);
                }
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } right:
                // Plan 331: the camera turns on a right drag; a right click that does not move (the editor's slop) still opens a node's menu.
                if (right.Pressed)
                {
                    _dragging = true;
                    _editor.OnRightPress(right.Position);
                }
                else
                {
                    _dragging = false;
                    _editor.OnRightRelease(right.Position);
                }
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                Zoom(+1);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                Zoom(-1);
                break;
            case InputEventMouseMotion motion:
                _editor.OnMotion(motion.Position);
                if (_dragging)
                    _camera.Drag(motion.Relative);
                break;
        }
    }

    private void OnLeftPressed(Vector2 position)
    {
        var now = Time.GetTicksMsec();
        if ((now - _lastClickMs) / 1000.0 <= UiTheme.MapDoubleClickSeconds
            && position.DistanceTo(_lastClickPosition) <= UiTheme.MapDoubleClickPixels)
        {
            // The second click of a double click that focuses something is not also a click on a line.
            if (FocusAt(position))
            {
                _editor.SuppressClick();
            }
            _lastClickMs = 0;
        }
        else
        {
            _lastClickMs = now;
            _lastClickPosition = position;
        }
    }

    /// <summary>One wheel notch.</summary>
    public void Zoom(int sign) => _camera.ZoomNotch(sign, FocusVesselIndex >= 0, NearbyBodyRadius(_session.World));

    // ---- per frame --------------------------------------------------------------------------------------------------------------------

    private static double RadiusOf(Periapsis.Sim.World.World world, int bodyId)
    {
        foreach (var body in world.Bodies)
        {
            if (body.Id == bodyId)
                return body.EquatorialRadius ?? 0.0;
        }
        return 0.0;
    }

    /// <summary>The body the focus is at: a vessel's dominant body, else the focused body (the last one when none).</summary>
    private int LodBodyId(Periapsis.Sim.World.World world)
    {
        if (FocusVesselIndex >= 0 && FocusVesselIndex < world.Vessels.Count)
            return world.Vessels[FocusVesselIndex].Vessel.DominantBodyId;
        return FocusBodyId >= 0 ? FocusBodyId : _lastBodyId;
    }

    /// <summary>Plan 2070: the body the camera is at (a focused vessel's dominant body, else the focused body, else the last one): the station keeps it when the focused vessel is removed.</summary>
    public int CameraBodyId => LodBodyId(_session.World);

    private double PixelsPerRadian() =>
        GetViewport().GetVisibleRect().Size.Y / (2.0 * System.Math.Tan(_camera.Fov * System.Math.PI / 360.0));

    private static int ParentOf(Periapsis.Sim.World.World world, int bodyId)
    {
        foreach (var body in world.Bodies)
        {
            if (body.Id == bodyId)
                return body.ParentId ?? -1;
        }
        return -1;
    }

    /// <summary>Plan 382: false for a moon that would sit on its parent on screen (same size rule as its orbit line); true for everything else.</summary>
    private bool IsBodyPickable(Periapsis.Sim.World.World world, Periapsis.Sim.Bodies.BodyRecord body, int family)
    {
        if (body.ParentId is not int parentId || parentId == OrbitLines.StarBodyId || body.Ephemeris is not Periapsis.Sim.Bodies.BodyEphemeris eph)
            return true;
        if (!world.BodyPositions.TryGetValue(parentId, out var centre))
            return true;
        var pixels = OrbitLines.ApparentOrbitPixels(System.Math.Abs(eph.Elements.SemiMajorAxis), (centre - _origin).Magnitude, _camera.OrbitMetres, PixelsPerRadian());
        return OrbitLines.IsMoonPickable(parentId, family, pixels);
    }

    private double NearbyBodyRadius(Periapsis.Sim.World.World world) => RadiusOf(world, LodBodyId(world));

    private Vec3 FocusInertial(Periapsis.Sim.World.World world)
    {
        if (FocusVesselIndex >= 0 && FocusVesselIndex < world.Vessels.Count)
        {
            if (StationMode && _session.TryVesselInertialPosition(FocusVesselIndex, out var vesselPosition))
                return vesselPosition;
            return SimPresentationAdapter.VesselInertialPosition(world, world.Vessels[FocusVesselIndex].Vessel);
        }
        if (FocusBodyId >= 0 && world.BodyPositions.TryGetValue(FocusBodyId, out var position))
            return position;
        // Plan 1698: a point rides with its attractor; a node is where the last set drew it (its marker, about that set's origin).
        if (_focusPoint is { } point)
            return MapFocusModel.PointOrigin(point, CentreOf(world, point.AttractorId));
        if (_focusNode)
        {
            if (MapFocusModel.TryNodeOrigin(_set.NodeMarkers, _session.ManoeuvrePlan.SelectedIndex, _set.Origin, out var nodeAt))
                _nodeOrigin = nodeAt;
            return _nodeOrigin;
        }
        return _origin;
    }

    private static Vector3 MapPosition(Vec3 relativeMetres) => GodotFrames.Position(relativeMetres) * MapScale;

    /// <summary>Builds the map for this frame (nothing while hidden). Call after the session stepped.</summary>
    public void Update()
    {
        if (!Active)
            return;
        var t0 = Time.GetTicksUsec();
        var world = _session.World;
        SyncNodeFocus();
        _origin = FocusInertial(world);
        var lodBody = LodBodyId(world);
        var lodRadius = RadiusOf(world, lodBody);
        _camera.OrbitMetres = MapCameraRules.ClampOrbitMetres(_camera.OrbitMetres, true, FocusVesselIndex >= 0, lodRadius);
        _camera.Rig();

        var query = OrbitLineQuery.Default;
        query.Origin = _origin;
        query.FocusBodyId = lodBody;
        query.FocusBodyRadiusMetres = lodRadius;
        query.HasCraftFocus = FocusVesselIndex >= 0;
        query.MapView = true;
        query.OrbitMetres = _camera.OrbitMetres;
        query.PixelsPerRadian = PixelsPerRadian();
        query.FocusParentId = ParentOf(world, lodBody);
        query.VesselIndex = DemoFreePlaySession.PrimaryVesselIndex;
        query.VesselLandedOrCrashed = _session.IsLanded || _session.IsCrashed;
        query.Burning = _session.IsThrusting;
        query.NowSeconds = Time.GetTicksMsec() / 1000.0;
        // Plan 385: while a node is dragged, the planned orbit is rebuilt as often as the preset's per-frame budget allows, cheaply, and in full quality on release.
        // Plan 435: the preset's budget, or a quarter of the frame if that is more (a slow frame can afford a longer rebuild than a 240 Hz one), so a loaded machine still follows the drag.
        var frameMs = _lastUpdateTicksMs > 0.0 ? System.Math.Min(Time.GetTicksMsec() - _lastUpdateTicksMs, 100.0) : 0.0;
        _lastUpdateTicksMs = Time.GetTicksMsec();
        query.DragBudgetMs = (_editor.Retiming || _session.ManoeuvreDragActive) && !LegacyNodeDrag ? System.Math.Max(NodeDragBudgetMs, 0.25 * frameMs) : 0.0;
        query.LegacyNodeMarker = LegacyNodeDrag;
        query.Plan = _session.ManoeuvrePlan;
        query.PinnedFirstPostBurn = _session.PinnedBurnPlannedState; // plan 705: the plan stays as planned while its first node is burned
        // Plan 417: a tracking station that does not draw patched conics yet shows the current orbit only.
        query.NoPatchedConics = !_session.PatchedConicsAllowed;
        // Plan 416: the target vessel's own orbit is drawn too, and the target lines in the target colour.
        query.TargetVessel = StationMode ? -1 : _session.TargetVesselIndex ?? -1;
        query.TargetBody = StationMode ? -1 : _session.TargetBodyId ?? -1; // plan 739: the relative nodes of a body target
        _lineNodes.TargetVessel = _session.TargetVesselIndex ?? -1;
        _lineNodes.TargetBody = _session.TargetBodyId ?? -1;
        PrepareContractQuery(ref query); // Plan 426
        FillKeptMoons(world);
        query.KeepMoonIds = _keptMoons; // plan 1654
        if (StationMode)
            PrepareStationQuery(ref query, world);
        var t1 = Time.GetTicksUsec();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.sample"))
            _lines.Sample(world, query, _set);
        var t2 = Time.GetTicksUsec();

        var viewportSize = GetViewport().GetVisibleRect().Size;
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.bodies"))
        {
            UpdateBodies(world);
            UpdateAbundance(world, viewportSize); // plan 685
            UpdateModMapLayers(world); // plan 1414, plan 2030
            UpdateContractArea(world); // plan 793
        }
        var t3 = Time.GetTicksUsec();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.linenodes"))
            _lineNodes.Update(_set, _camera, viewportSize.Y, MapScale);
        if (Periapsis.Sim.Diagnostics.FrameProfiler.Enabled)
            Periapsis.Sim.Diagnostics.FrameProfiler.Add("map.line-points-built", OrbitLineNodes.PointsBuilt); // plan 1578: not milliseconds, the points of the ribbons rebuilt this frame
        var t4 = Time.GetTicksUsec();
        UpdateOverlay(world, viewportSize);
        var t5 = Time.GetTicksUsec();
        LastUpdateMs = ((t2 - t1) / 1000.0, (t3 - t2) / 1000.0, (t4 - t3) / 1000.0, (t5 - t4) / 1000.0, (t5 - t0) / 1000.0);
    }

    private void UpdateBodies(Periapsis.Sim.World.World world)
    {
        var ut = world.UniversalTime;
        var camPos = _camera.GlobalPosition;
        var family = OrbitLines.FamilyBodyId(LodBodyId(world), ParentOf(world, LodBodyId(world)));
        _bodyScreen.Clear();
        _bodyRadiusPixels.Clear();
        BodyNames.Clear(); // plan 515: only this frame's names (a body left out of the named set kept a stale one)
        _nameFamily = family;
        _nameSystemFade = family >= 0 && family != OrbitLines.StarBodyId
            ? OrbitLines.SystemLinesFade(_camera.OrbitMetres, OrbitLines.SystemExtentMetres(world, family))
            : 1f;
        Vec3? star = null;
        foreach (var body in world.Bodies)
        {
            if (!world.BodyPositions.TryGetValue(body.Id, out var position))
                continue;
            if (body.Id == OrbitLines.StarBodyId)
                star = position;
            if (!_spheres.TryGetValue(body.Id, out var entry))
            {
                var mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 96, Rings = 48 };
                var node = new MeshInstance3D { Name = "Sphere", Mesh = mesh, Layers = MapLayerMask, MaterialOverride = _fallbackMaterial };
                var root = new Node3D { Name = body.Name ?? ("body" + body.Id) };
                root.AddChild(node);
                AddChild(root);
                entry = (root, node);
                _spheres[body.Id] = entry;
            }
            // Plan 1645: a planet pack's rings, in body radii under the unit sphere's root; added once the surfaces are read (they load with the elevation maps).
            if (!_ringed.Contains(body.Id) && Periapsis.Data.Scene.BodySurfaces.For(body.Id) is { } surface)
            {
                _ringed.Add(body.Id);
                if (body.EquatorialRadius is > 0 and double bodyRadius)
                    foreach (var ring in surface.Rings)
                    {
                        var ringNode = BodyNodes.RingNode(ring, 1.0 / bodyRadius);
                        ringNode.Layers = MapLayerMask;
                        entry.Root.AddChild(ringNode);
                    }
            }
            // Plan 1650: a visual mod's clouds and night lights, in body radii like the rings; looked for once the overlays are read.
            if (!_overlaid.ContainsKey(body.Id) && Periapsis.Data.Scene.BodyOverlays.TryGet(out var overlays))
                _overlaid[body.Id] = body.EquatorialRadius is > 0 and double overlayRadius && body.Name is { } overlayName
                    ? BodyOverlayNodes.Attach(entry.Root, overlayName, overlayRadius, overlays, 1.0 / overlayRadius, MapLayerMask)
                    : null;
            if (entry.Sphere.MaterialOverride == _fallbackMaterial && _bodies.MaterialFor(body.Id) is { } material)
                entry.Sphere.MaterialOverride = material;
            _bodies.WantRelief(body.Id); // plan 372: the globe's relief maps (baked in the background, once per body)

            var mapPosition = MapPosition(position - _origin);
            entry.Root.Position = mapPosition;
            var radius = System.Math.Max((body.EquatorialRadius ?? 1000.0) * MapScale, (mapPosition - camPos).Length() * UiTheme.MapMinBodyFraction);
            entry.Root.Basis = new Basis(Vector3.Up, body.RotationAngleAt(ut)).Scaled(Vector3.One * radius);
            // Plan 515: a body whose lines the system-focus fade has taken loses its icon (its small disc) in step with them; the targets of a contract or the player keep it.
            var iconVisible = BodyLinesFade(body) > 0.003f || _contractTargets.BodyIds.Contains(body.Id) || _session.TargetBodyId == body.Id;
            if (entry.Root.Visible != iconVisible)
                entry.Root.Visible = iconVisible;
            // Plan 382: a moon whose orbit is too small on screen sits on its parent: the parent stands for both, so it is no pick target of its own.
            // Plan 1654: a moon hidden at far zoom is no pick target either.
            var moonHidden = _set.MoonFade.TryGetValue(body.Id, out var moonFade) && moonFade <= 0.003f;
            if (!moonHidden && !_camera.IsPositionBehind(mapPosition) && IsBodyPickable(world, body, family))
            {
                _bodyScreen[body.Id] = _camera.UnprojectPosition(mapPosition);
                var distanceUnits = (mapPosition - camPos).Length();
                _bodyRadiusPixels[body.Id] = distanceUnits > 1e-9f ? radius / distanceUnits * PixelsPerRadian() : 0.0;
            }
        }

        // One light for the whole map, from the star towards the focus.
        if (star is { } s && (s - _origin).SqrMagnitude > 1.0)
        {
            var toSun = GodotFrames.Direction(s - _origin).Normalized();
            var forward = -toSun;
            var up = System.Math.Abs(forward.Dot(Vector3.Up)) > 0.999 ? Vector3.Forward : Vector3.Up;
            _light.Basis = Basis.LookingAt(forward, up);
            // Plan 1650: the night lights follow the same light.
            foreach (var (id, overlay) in _overlaid)
                if (overlay is not null && _spheres.TryGetValue(id, out var lit))
                    overlay.Update(lit.Root, toSun, ut);
        }
    }

    private void UpdateOverlay(Periapsis.Sim.World.World world, Vector2 viewportSize)
    {
        if (StationMode)
        {
            // Plan 429: the tracking station draws no network lines; what the flight map drew is cleared.
            _network.Begin();
            _network.End();
            UpdateStationOverlay(world);
            return;
        }
        _markers.Begin();
        foreach (var marker in _set.Markers)
        {
            // Plan 739: every vessel's apsides and nodes have a key of their own (the target's used to take the controlled vessel's) and a ring in its orbit's colour.
            var (key, dot, ring) = VesselMarkerStyle(marker);
            _markers.Place(key, MapPosition(marker.Position), _camera, dot, marker.Label, dot: true, pill: true, labelOutline: ring);
        }

        // Plan 331: the apsides of each planned orbit (after a manoeuvre node), as the vessel's own, keyed by node.
        foreach (var marker in _set.PlannedMarkers)
        {
            var colour = marker.Kind switch
            {
                OrbitMarkerKind.Periapsis => UiTheme.MapPeriapsis,
                OrbitMarkerKind.AscendingNode => UiTheme.MapRelativeAscending,
                OrbitMarkerKind.DescendingNode => UiTheme.MapRelativeDescending,
                _ => UiTheme.MapApoapsis,
            };
            _markers.Place(PlannedKey(marker), MapPosition(marker.Position), _camera,
                colour, marker.Label, dot: true, pill: true, labelOutline: OpaqueRing(UiTheme.MapVesselOrbit));
        }

        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.patches"))
            PlacePatchMarkers(-1);

        var primary = DemoFreePlaySession.PrimaryVesselIndex;
        if (primary >= 0 && primary < world.Vessels.Count)
        {
            var vessel = world.Vessels[primary].Vessel;
            var position = SimPresentationAdapter.VesselInertialPosition(world, vessel) - _origin;
            _markers.Place(VesselKey, MapPosition(position), _camera, UiTheme.MapVessel, vessel.Name ?? "Vessel", dot: true, pill: false);
        }

        // A name only for a body the view is about: the one the tier is measured on, the focused one, and each body whose orbit is drawn.
        var named = new HashSet<int> { LodBodyId(world), FocusBodyId };
        if (_session.TargetBodyId is int targetBody)
            named.Add(targetBody);
        foreach (var line in _set.Lines)
        {
            if (line.Kind == OrbitLineKind.Body && line.Alpha >= 0.99f)
                named.Add(line.OwnerId);
        }
        // Plan 426: the body an accepted contract is about is named in the contract colour, whatever the view is about.
        foreach (var contractBody in _contractTargets.BodyIds)
            named.Add(contractBody);
        foreach (var body in world.Bodies)
        {
            if (!named.Contains(body.Id) || !_spheres.TryGetValue(body.Id, out var entry))
                continue;
            var focused = body.Id == FocusBodyId;
            var isTarget = _session.TargetBodyId == body.Id;
            var isContract = _contractTargets.BodyIds.Contains(body.Id);
            PlaceBodyName(body, entry.Root, isTarget ? UiTheme.MapTarget : isContract ? UiTheme.MapContract : focused ? UiTheme.Accent : UiTheme.TextDim, isContract);
        }
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.contract"))
            PlaceContractMarkers(world);
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.targets"))
            PlaceTargetMarkers(world); // Plan 416: other vessels' dots, the closest approaches
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.network"))
            UpdateNetwork(viewportSize); // plan 429: the link lines and the stations' dots
        UpdateTransferPhase(); // plan 1581
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.manoeuvres"))
            UpdateManoeuvres();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.markers-end"))
            _markers.End();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("map.landing"))
            UpdateLandingCrosses();

        var caption = Periapsis.Data.Localization.OwnText.Get("#PERI_map_caption", FocusName(world));
        // Plan 1482: what the buildings' levels lock is no longer a standing line here; a click on a locked control posts a notice (PostLockNotice), the disabled button has its tooltip.
        // Plan 429: a harness run labels its made-up figures on the map itself (a toast would sit on the network's button).
        if (CaptionSuffix.Length > 0)
            caption += "   |   " + CaptionSuffix;
        // Plan 1482: right of the hold-button column (it is wider and taller than the fixed offset the caption was laid out for, and covered the caption's left end).
        var left = System.Math.Max(UiTheme.Px(UiTheme.MapCaptionLeft), (CaptionLeftEdge?.Invoke() ?? 0f) + UiTheme.Px(UiTheme.Gap));
        if (caption != _captionText || viewportSize != _captionViewport || System.Math.Abs(left - _captionLeft) > 0.5f)
        {
            // Plan 331: laid out when the text or the window changes, not every frame.
            _captionText = caption;
            _captionViewport = viewportSize;
            _captionLeft = left;
            _caption.Label.Text = caption;
            _caption.Pill.Size = _caption.Pill.GetCombinedMinimumSize();
            _caption.Pill.Position = new Vector2(left, viewportSize.Y - UiTheme.Px(UiTheme.Margin) - _caption.Pill.Size.Y);
        }
    }

    /// <summary>
    /// The nodes' dots and labels, their burn arrows, and the preview dot (plan 270). A dot is blue, the selected node's green; the arrow is the node's burn in the orbital frame at its
    /// own epoch projected to the screen, a fixed number of pixels long. Called between the markers' begin and end.
    /// </summary>
    private void UpdateManoeuvres()
    {
        _arrows.Begin();
        foreach (var node in _set.NodeMarkers)
        {
            var position = MapPosition(node.Position);
            var colour = node.Selected ? UiTheme.MapNodeSelected : UiTheme.MapNode;
            _markers.Place(ManoeuvreEditor.NodeKey(node.Index), position, _camera, colour,
                (node.Index + 1) + "  " + node.DeltaVMagnitude.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m/s",
                dot: true, pill: false, dotPixels: UiTheme.MapNodeDotSize);
            if (node.BurnDirection is { } direction && !_camera.IsPositionBehind(position))
            {
                // The burn's direction on screen: where a short step along it lands, relative to the node.
                var step = GodotFrames.Direction(direction).Normalized() * (_camera.OrbitMetres * MapCameraRules.MapDisplayFactor * ArrowProbeFraction);
                var to = position + step;
                if (!_camera.IsPositionBehind(to))
                    _arrows.Add(_camera.UnprojectPosition(position), _camera.UnprojectPosition(to) - _camera.UnprojectPosition(position));
            }
        }
        _editor.Update(GetViewport().GuiGetHoveredControl() is not null);
        if (_editor.PreviewScreen is { } preview)
            _markers.PlaceScreen("preview", preview, UiTheme.MapNodePreview, UiTheme.MapNodePreviewDotSize);
        _arrows.End();
    }

    private string FocusName(Periapsis.Sim.World.World world)
    {
        if (FocusVesselIndex >= 0 && FocusVesselIndex < world.Vessels.Count)
            return world.Vessels[FocusVesselIndex].Vessel.Name ?? Periapsis.Data.Localization.OwnText.Get("#PERI_map_vessel_plain");
        if (_focusNode)
            return Periapsis.Data.Localization.OwnText.Get("#PERI_map_focus_node_name", (_session.ManoeuvrePlan.SelectedIndex + 1).ToString());
        if (_focusPoint is not null)
            return Periapsis.Data.Localization.OwnText.Get("#PERI_map_focus_point_name");
        foreach (var body in world.Bodies)
        {
            if (body.Id == FocusBodyId)
                return body.ShownName ?? Periapsis.Data.Localization.OwnText.Get("#PERI_map_body_n", body.Id.ToString());
        }
        return Periapsis.Data.Localization.OwnText.Get("#PERI_map_no_focus");
    }

    /// <summary>The name shown for the current focus (for the harness).</summary>
    public string CurrentFocusName => FocusName(_session.World);
}
