// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Godot;

namespace Periapsis.GodotHead;

/// <summary>
/// The vessel editor's camera (plan 274): orbits a target point. Right-drag orbits, middle-drag (or Shift and right-drag) pans, the wheel zooms, Shift and the wheel move along the craft (plan 1651), Page Up and
/// Page Down raise and lower the target, and <see cref="CentreOn"/> moves the target to a point (a double click on a part). It sees only the editor's own visual
/// layer (<see cref="EditorPartModels.EditorLayer"/>), so the space centre drawn behind the editor never shows, and carries its own environment.
/// <see cref="SetFreeView"/> pins it to a position and target for the harness's shots and aimed rays.
/// </summary>
public sealed partial class EditorCamera : Camera3D
{
    private const double RadiansPerPixel = 0.005;
    private const double PanPerPixelPerMetre = 0.0012;
    private const double HeightStepMetres = 0.5;
    private double _minDistance = 1.0;
    private double _maxDistance = 200.0;
    private double _minHeight = double.NegativeInfinity;
    private double _maxHeight = double.PositiveInfinity;

    private double _yaw = -0.5;
    private double _pitch = 0.2;
    private double _distance = 14.0;
    private Vector3 _target = Vector3.Zero;
    private bool _orbiting;
    private bool _panning;
    private (Vector3 Position, Vector3 Target)? _free;

    /// <summary>False while a window is open over the editor.</summary>
    public bool InputEnabled { get; set; } = true;

    /// <summary>The point the camera looks at (Godot world).</summary>
    public Vector3 Target
    {
        get => _target;
        set
        {
            _target = value;
            _alongPending = 0.0;
            ClampTarget();
        }
    }

    /// <summary>Distance from the target in metres.</summary>
    public double Distance
    {
        get => _distance;
        set => _distance = Math.Clamp(value, _minDistance, _maxDistance);
    }

    /// <summary>Yaw in degrees about the world's up.</summary>
    public double YawDegrees
    {
        get => _yaw * 180.0 / Math.PI;
        set => _yaw = value * Math.PI / 180.0;
    }

    /// <summary>Pitch in degrees above the horizontal.</summary>
    public double PitchDegrees
    {
        get => _pitch * 180.0 / Math.PI;
        set => _pitch = Math.Clamp(value * Math.PI / 180.0, -1.5, 1.5);
    }

    /// <summary>The nearest and farthest the camera may be from its target, in metres.</summary>
    public (double Min, double Max) DistanceLimits => (_minDistance, _maxDistance);

    /// <summary>The lowest and highest the orbit target may be, in metres above the floor (infinite until a room is framed).</summary>
    public (double Min, double Max) HeightLimits => (_minHeight, _maxHeight);

    /// <summary>
    /// Frames a room (plan 276): the shared layout's start pitch, distance limits, distance, orbit target height and the vertical range the target may move through. The target
    /// keeps its horizontal place; its height becomes the frame's. The camera cannot then be taken out of the room's height range or nearer or farther than the building allows.
    /// </summary>
    public void FrameRoom(Periapsis.Data.Scene.EditorCameraFrame frame)
    {
        _pitch = Math.Clamp(frame.PitchDegrees * Math.PI / 180.0, -1.5, 1.5);
        _minDistance = frame.MinDistance;
        _maxDistance = frame.MaxDistance;
        _minHeight = frame.MinOrbitY;
        _maxHeight = frame.MaxOrbitY;
        Distance = frame.Distance;
        _target = new Vector3(_target.X, frame.OrbitCentreY, _target.Z);
        ClampTarget();
    }

    /// <summary>
    /// Plan 2340: the room's frame limits multiplied by a mod's factors (<see cref="Periapsis.Sim.World.ExternalEditorLimits"/>): the nearest and farthest
    /// distance and the top of the target's height range (measured from its bottom). Factors of one give the frame's own limits. Pitch, distance and target
    /// stay where the player left them, clamped to the new range.
    /// </summary>
    public void ScaleLimits(Periapsis.Data.Scene.EditorCameraFrame frame, double minFactor, double maxFactor, double heightFactor)
    {
        _minDistance = frame.MinDistance * minFactor;
        _maxDistance = Math.Max(_minDistance, frame.MaxDistance * maxFactor);
        _minHeight = frame.MinOrbitY;
        _maxHeight = frame.MinOrbitY + (frame.MaxOrbitY - frame.MinOrbitY) * heightFactor;
        Distance = _distance;
        ClampTarget();
    }

    /// <summary>How far inside the hall's walls, floor and ceiling the camera and its target stay (plan 556), in metres.</summary>
    public const double WallMargin = 0.35;

    private Aabb? _hall;

    /// <summary>The Godot-world box of the hall the camera stays inside (plan 556); null leaves it free (before the room is up).</summary>
    public Aabb? Hall
    {
        get => _hall;
        set
        {
            _hall = value;
            ClampTarget();
        }
    }

    /// <summary>The distance the camera is actually at this frame: the orbit distance, pulled in so the camera is inside the hall (plan 556).</summary>
    public double EffectiveDistance { get; private set; } = 14.0;

    /// <summary>How far inside the hall the orbit target stays (plan 556): more than the camera's margin, so the camera always has room between the target and the nearest wall.</summary>
    public const double TargetMargin = 1.0;

    private Aabb? Inner(double margin = WallMargin)
    {
        if (_hall is not { } hall)
            return null;
        var m = (float)margin;
        var size = hall.Size - new Vector3(2f * m, 2f * m, 2f * m);
        // A hall too small to keep a margin keeps its middle.
        if (size.X <= 0f || size.Y <= 0f || size.Z <= 0f)
            return new Aabb(hall.GetCenter(), Vector3.Zero);
        return new Aabb(hall.Position + new Vector3(m, m, m), size);
    }

    /// <summary>True when the room has a shell collider (plan 556, <see cref="EditorInterior.WallLayer"/>) to cast a sphere against.</summary>
    public bool UseWalls { get; set; }

    /// <summary>The camera is never nearer its target than this because of a wall, in metres.</summary>
    public const double MinWallDistance = 0.3;

    private SphereShape3D? _probe;

    /// <summary>
    /// How far a sphere of <paramref name="radius"/> moves from <paramref name="from"/> along <paramref name="motion"/> before it meets the shell, as a distance (the motion's length when it does not), at
    /// least <paramref name="floor"/>; null with no shell collider to ask. The shell is the room's triangles (<see cref="EditorInterior"/>), so a roof that slopes or a bay that juts is a wall too.
    /// </summary>
    private double? WallCast(Vector3 from, Vector3 motion, double radius, double floor)
    {
        if (!UseWalls || !IsInsideTree() || motion.LengthSquared() < 1e-12)
            return null;
        var length = motion.Length();
        _probe ??= new SphereShape3D();
        _probe.Radius = (float)radius;
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _probe,
            Transform = new Transform3D(Basis.Identity, from),
            Motion = motion,
            CollisionMask = EditorInterior.WallLayer,
        };
        var result = GetWorld3D().DirectSpaceState.CastMotion(query);
        if (result.Length < 1)
            return null;
        return Math.Min(length, Math.Max(result[0] * length, floor));
    }

    /// <summary>Moves the target by <paramref name="step"/>, no farther than the shell lets a sphere of the target's margin go (plan 556), and inside the hall.</summary>
    private void MoveTarget(Vector3 step)
    {
        var length = step.Length();
        if (length > 1e-9 && WallCast(_target, step, WallMargin + 0.1, 0.0) is { } allowed && allowed < length)
            step *= allowed / length;
        _target += step;
        ClampTarget();
    }

    /// <summary>A pan by a mouse movement in pixels (the input's own step).</summary>
    public void PanBy(Vector2 relative)
    {
        var step = _distance * PanPerPixelPerMetre;
        MoveTarget((-GlobalBasis.X * relative.X + GlobalBasis.Y * relative.Y) * step);
    }

    /// <summary>The target one height step up (<c>true</c>) or down.</summary>
    public void StepHeight(bool up) => MoveTarget(Vector3.Up * (up ? HeightStepMetres : -HeightStepMetres));

    /// <summary>
    /// Plan 1651: the craft's long axis in the Godot world (unit): straight up in the assembly building, along the floor in the hangar (the assembly frame's +Y through
    /// <see cref="EditorFrames.DirectionToGodot"/>). Shift and the wheel move the target along it.
    /// </summary>
    public Vector3 CraftAxis { get; set; } = Vector3.Up;

    /// <summary>Plan 1651: the craft's Godot-world box, or null with no parts; the axis step keeps the target within its extent along <see cref="CraftAxis"/>.</summary>
    public Func<Aabb?>? CraftBox { get; set; }

    /// <summary>Plan 1651: the axis step per wheel notch, as a fraction of the orbit distance, and its floor and ceiling in metres.</summary>
    public const double AxisStepFraction = 0.1;
    public const double AxisStepMin = 0.25;
    public const double AxisStepMax = 5.0;

    /// <summary>The axis step for the current distance, in metres.</summary>
    public double AxisStep => Math.Clamp(_distance * AxisStepFraction * AxisScreenFactor(), AxisStepMin, AxisStepMax);

    /// <summary>
    /// Plan 1667: the same metres look bigger on screen moving up and down than sideways (the window is wider than tall), so the assembly building's vertical step jumped about
    /// twice as far across the picture as the hangar's lengthwise one. The step is scaled by how much of the picture the axis crosses: 1 for an axis across the window's width,
    /// height/width (about 0.56) for one along its height, and between them by its slant on screen.
    /// </summary>
    private double AxisScreenFactor()
    {
        if (!IsInsideTree())
            return 1.0;
        var size = GetViewport().GetVisibleRect().Size;
        if (size.X < 1 || size.Y < 1)
            return 1.0;
        var basis = GlobalTransform.Basis;
        var axis = CraftAxis.Normalized();
        var u = Math.Abs((double)axis.Dot(basis.X));
        var v = Math.Abs((double)axis.Dot(basis.Y));
        var len = Math.Sqrt(u * u + v * v);
        if (len < 1e-6)
            return 1.0;
        var slant = v / len;
        return 1.0 - slant * (1.0 - Math.Min(1.0, size.Y / size.X));
    }

    /// <summary>
    /// Plan 1651: one wheel notch with Shift held moves the target along the craft's axis (<paramref name="forward"/> = toward +<see cref="CraftAxis"/>, the wheel turned up):
    /// up and down in the assembly building, fore and aft in the hangar. The step is a tenth of the orbit distance (so it scales with the zoom), and the target stays within the craft's
    /// extent along the axis (a target already outside it is not pulled back by a step away from it), then inside the hall as every move is.
    /// </summary>
    public void StepAlongCraft(bool forward)
    {
        var axis = CraftAxis.Normalized();
        var step = AxisStep * (forward ? 1.0 : -1.0);
        // Plan 1667: a notch adds to where the glide is heading; the clamp applies to that goal, not to where the target is now.
        var at = (double)_target.Dot(axis) + _alongPending;
        if (CraftBox?.Invoke() is { } box)
        {
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            for (var i = 0; i < 8; i++)
            {
                var d = (double)box.GetEndpoint(i).Dot(axis);
                lo = Math.Min(lo, d);
                hi = Math.Max(hi, d);
            }
            var wanted = at + step;
            var clamped = Math.Clamp(wanted, Math.Min(lo, at), Math.Max(hi, at));
            step = clamped - at;
        }
        if (Math.Abs(step) < 1e-9)
            return;
        _alongPending += step;
    }

    /// <summary>Plan 1667: how fast (per second) the target glides toward a Shift-and-wheel goal: 1 - e^(-15 t) is 95 % of the way in 0.2 s, whatever the frame rate.</summary>
    public const double AlongEase = 15.0;

    /// <summary>Plan 1667: the part of the Shift-and-wheel move (metres along <see cref="CraftAxis"/>) the glide has still to make.</summary>
    public double AlongPending => _alongPending;

    private double _alongPending;

    /// <summary>
    /// Plan 1667: moves the target a frame's share (<paramref name="delta"/> seconds, exponential easing) of the way still to go along the craft, so a wheel notch glides instead of jumping.
    /// The last millimetre is taken at once; a move a wall or the hall stops ends the glide there.
    /// </summary>
    public void AdvanceAlong(double delta)
    {
        if (Math.Abs(_alongPending) < 1e-9 || delta <= 0.0)
            return;
        var share = Math.Abs(_alongPending) < 1e-3 ? _alongPending : _alongPending * (1.0 - Math.Exp(-delta * AlongEase));
        var axis = CraftAxis.Normalized();
        var before = _target;
        MoveTarget(axis * (float)share);
        var made = (double)(_target - before).Dot(axis);
        _alongPending = Math.Abs(made - share) > 1e-4 ? 0.0 : _alongPending - share;
    }

    private void ClampTarget()
    {
        var y = Math.Clamp(_target.Y, _minHeight, _maxHeight);
        _target = new Vector3(_target.X, y, _target.Z);
        if (Inner(TargetMargin) is not { } box)
            return;
        var lo = box.Position;
        var hi = box.End;
        _target = new Vector3(Math.Clamp(_target.X, lo.X, hi.X), Math.Clamp(_target.Y, lo.Y, hi.Y), Math.Clamp(_target.Z, lo.Z, hi.Z));
        KeepUnderRoof(box);
    }

    private Vector3? _lastCovered;

    /// <summary>True when something of the shell is above <paramref name="point"/>: the point is under the building's roof (a ray straight up meets the shell collider).</summary>
    private bool UnderRoof(Vector3 point)
    {
        var query = PhysicsRayQueryParameters3D.Create(point, point + new Vector3(0f, 600f, 0f), EditorInterior.WallLayer);
        return GetWorld3D().DirectSpaceState.IntersectRay(query).Count > 0;
    }

    /// <summary>
    /// Plan 559: the hall's box is the box round the shell, and a building is not a box: the corner of the box lies outside the walls of the level-3 assembly building (a notch) and of the hangar (under
    /// the arch's springing), where the target stood in the yard and the camera showed the grass, the shafts and the backdrop ground. The target stays under the roof: one that is not is moved back toward
    /// the last place that was, to the last metre or so (a bisection), so it slides along the outline rather than stopping.
    /// </summary>
    private void KeepUnderRoof(Aabb box)
    {
        if (!UseWalls || !IsInsideTree())
            return;
        if (UnderRoof(_target))
        {
            _lastCovered = _target;
            return;
        }
        var start = _lastCovered ?? new Vector3(box.GetCenter().X, _target.Y, box.GetCenter().Z);
        if (!UnderRoof(start))
            return;
        var good = start;
        var bad = _target;
        for (var i = 0; i < 12; i++)
        {
            var middle = (good + bad) * 0.5f;
            if (UnderRoof(middle))
                good = middle;
            else
                bad = middle;
        }
        // The edge of the roof is a wall or its doorway: stand a target margin inside it, so the camera's sphere cast starts clear of the wall (a cast that starts in contact moves freely through it).
        var back = start - good;
        if (back.Length() > 1e-4f)
            good += back.Normalized() * (float)Math.Min(TargetMargin, back.Length());
        _target = good;
        _lastCovered = good;
    }

    /// <summary>True when the orbit target is under the building's roof (plan 559; the harness checks it).</summary>
    public bool TargetUnderRoof => !UseWalls || !IsInsideTree() || UnderRoof(_target);

    /// <summary>True when <paramref name="point"/> is under the building's roof (plan 559; the harness checks the camera's place).</summary>
    public bool IsUnderRoof(Vector3 point) => !UseWalls || !IsInsideTree() || UnderRoof(point);

    /// <summary>
    /// The distance along <paramref name="dir"/> (unit, from the target) at which the ray leaves the inner hall box, at most <paramref name="wanted"/>. The target is inside the box and the box is convex,
    /// so the ray leaves it once; the result changes continuously with the direction, so an orbit along a wall slides without jitter.
    /// </summary>
    private double ClearDistance(Vector3 dir, double wanted)
    {
        wanted = WallCast(_target, dir * wanted, WallMargin, MinWallDistance) is { } cast ? cast : wanted;
        if (Inner() is not { } box)
            return wanted;
        var lo = box.Position;
        var hi = box.End;
        var t = wanted;
        for (var axis = 0; axis < 3; axis++)
        {
            var d = dir[axis];
            if (Math.Abs(d) < 1e-9)
                continue;
            var limit = d > 0 ? (hi[axis] - _target[axis]) / d : (lo[axis] - _target[axis]) / d;
            t = Math.Min(t, Math.Max(limit, 0.0));
        }
        return UseWalls && IsInsideTree() && !UnderRoof(_target + dir * t) ? Math.Max(KeepCameraUnderRoof(dir, t) - WallMargin, 0.0) : t;
    }

    /// <summary>
    /// Plan 559: the farthest the camera may be along <paramref name="dir"/> (at most <paramref name="wanted"/>) and still be under the roof, by bisection. The sphere cast stops the camera at a wall, but
    /// at the arch's springing or a notch the hall's box reaches past the wall and a cast that starts in contact with it lets the camera through.
    /// </summary>
    private double KeepCameraUnderRoof(Vector3 dir, double wanted)
    {
        double good = 0.0, bad = wanted;
        for (var i = 0; i < 12; i++)
        {
            var middle = (good + bad) * 0.5;
            if (UnderRoof(_target + dir * (float)middle))
                good = middle;
            else
                bad = middle;
        }
        return good;
    }

    /// <summary>Moves the target to <paramref name="point"/> (kept inside the room's height range).</summary>
    public void CentreOn(Vector3 point)
    {
        _target = point;
        ClampTarget();
    }

    /// <summary>Pins the camera to a position looking at a target (harness shots).</summary>
    public void SetFreeView(Vector3 position, Vector3 target) => _free = (position, target);

    /// <summary>Returns to the orbit.</summary>
    public void ClearFreeView() => _free = null;

    /// <summary>The interior's ambient light (plan 318, the shared <see cref="Periapsis.Data.Scene.EditorLightRules"/> constants): the hall's baked bounce light that the realtime lights do not carry.</summary>
    public void UseInteriorAmbient()
    {
        var (r, g, b) = Periapsis.Data.Scene.EditorLightRules.AmbientColour;
        Environment!.AmbientLightColor = new Color((float)r, (float)g, (float)b);
        Environment.AmbientLightEnergy = (float)Periapsis.Data.Scene.EditorLightRules.AmbientEnergy;
        // Plan 480: the sky is only the picture through the doors. Left as the reflection source it painted every shiny part blue (a day sky overhead), inside a hall that is lit by its own lamps.
        Environment.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
    }

    public override void _Ready()
    {
        Near = 0.05f;
        Far = 2000f;
        Fov = 50f;
        CullMask = EditorPartModels.EditorLayer;
        Environment = new Godot.Environment
        {
            // Plan 409: through the open doors and windows the player sees a day sky and a far ground line, not a flat colour. The editor has no clock or sun of its own, so it is a fixed daytime sky
            // (the hub's noon look: a saturated blue overhead, a pale haze at the horizon); the ambient light stays the flat colour plan 383 tuned, the sky is only drawn as the background.
            BackgroundMode = System.Environment.GetEnvironmentVariable("PERIAPSIS_EDITOR_SKY") == "off" ? Godot.Environment.BGMode.Color : Godot.Environment.BGMode.Sky, // the harness's before pictures
            BackgroundColor = new Color(0.10f, 0.12f, 0.15f),
            Sky = new Sky
            {
                SkyMaterial = new ProceduralSkyMaterial
                {
                    SkyTopColor = new Color(0.20f, 0.42f, 0.82f),
                    SkyHorizonColor = new Color(0.66f, 0.79f, 0.93f),
                    SkyCurve = 0.18f,
                    GroundHorizonColor = new Color(0.58f, 0.64f, 0.66f),
                    GroundBottomColor = new Color(0.30f, 0.36f, 0.28f),
                    GroundCurve = 0.04f,
                    SunAngleMax = 0f,
                },
                RadianceSize = Sky.RadianceSizeEnum.Size32,
            },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.62f, 0.66f, 0.72f),
            AmbientLightEnergy = 0.7f,
        };
    }

    public override void _Process(double delta)
    {
        using var _ = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.camera");
        AdvanceAlong(delta);
        Pose(delta);
    }

    /// <summary>How fast (per second) the camera eases to where the walls allow it while a wall is holding it in (plan 556).</summary>
    public const double WallEase = 6.0;

    private Vector3? _previous;
    private bool _held;
    private PoseKey _poseKey;
    private bool _poseKeyValid;
    private bool _atWanted;

    /// <summary>Plan 1487: everything the orbit pose is worked out from (value equality, so a record struct).</summary>
    private readonly record struct PoseKey(Vector3 Target, double Yaw, double Pitch, double Distance, Aabb? Hall, bool UseWalls, bool InTree);

    /// <summary>
    /// Places the camera for this frame. With a <paramref name="delta"/> (seconds) the camera eases between the places a wall lets it be while the hall holds it in, so an orbit along a wall does not make
    /// it leap (both places are inside the convex hall, and so is every point between them); with none it goes straight there. Free of any wall the orbit is followed exactly.
    /// </summary>
    public void Pose(double delta = 0.0)
    {
        if (_free is { } free)
        {
            _previous = null;
            _poseKeyValid = false;
            GlobalPosition = free.Position;
            LookAt(free.Target, Vector3.Up);
            return;
        }
        // Plan 1487: the wall casts below (a sphere cast and up to a dozen rays against the building's shell) were 10 to 12 ms a frame with a 600-part craft in the room, whatever the
        // camera did. What they answer depends only on these inputs (the shell does not move), so a camera at rest, not held by a wall, keeps its pose.
        var poseKey = new PoseKey(_target, _yaw, _pitch, _distance, _hall, UseWalls, IsInsideTree());
        // A camera a wall holds in is held at rest too (the orbit distance is more than the room gives); it is the same when the easing has arrived where the wall lets it be.
        if (_poseKeyValid && (!_held || _atWanted) && poseKey.Equals(_poseKey) && _previous is { } rest && GlobalPosition.DistanceSquaredTo(rest) < 1e-10)
            return;
        _poseKey = poseKey;
        _poseKeyValid = true;
        var dir = new Vector3(
            Math.Cos(_pitch) * Math.Sin(_yaw),
            Math.Sin(_pitch),
            Math.Cos(_pitch) * Math.Cos(_yaw));
        // Plan 556: the camera never leaves the hall; the orbit distance is the most it takes.
        var clear = ClearDistance(dir, _distance);
        var wanted = _target + dir * clear;
        var held = clear < _distance - 1e-6;
        var place = wanted;
        if (delta > 0.0 && _previous is { } before && (held || _held))
        {
            place = before.Lerp(wanted, 1.0 - Math.Exp(-delta * WallEase));
            // Plan 559: the hall is convex, the building's outline is not: between two places under the roof the easing can pass a notch, outside. It then goes straight to where it is wanted.
            if (UseWalls && IsInsideTree() && !UnderRoof(place))
            {
                // It stops at the last place under the roof on its way (a bisection from where it was), so it slides along the outline and does not jump.
                if (UnderRoof(before))
                {
                    Vector3 good = before, bad = place;
                    for (var i = 0; i < 10; i++)
                    {
                        var middle = (good + bad) * 0.5f;
                        if (UnderRoof(middle))
                            good = middle;
                        else
                            bad = middle;
                    }
                    place = good;
                }
                else
                {
                    place = wanted;
                }
            }
            held = held || place.DistanceTo(wanted) > 1e-3;
        }
        _held = held;
        _atWanted = place.DistanceSquaredTo(wanted) < 1e-8;
        _previous = place;
        EffectiveDistance = place.DistanceTo(_target);
        GlobalPosition = place;
        if (EffectiveDistance > 1e-4)
            LookAt(_target, Vector3.Up);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!InputEnabled)
        {
            _orbiting = _panning = false;
            return;
        }
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } right:
                _orbiting = right.Pressed;
                _panning = right.Pressed && right.ShiftPressed;
                if (_panning)
                    _orbiting = false;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Middle } middle:
                _panning = middle.Pressed;
                break;
            // Plan 1651: Shift and the wheel move along the craft (before the zoom cases, so it never also zooms).
            case InputEventMouseButton { Pressed: true, ShiftPressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } shifted:
                StepAlongCraft(shifted.ButtonIndex == MouseButton.WheelUp);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }:
                Distance = _distance * 0.9;
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }:
                Distance = _distance * 1.1;
                break;
            case InputEventMouseMotion motion when _orbiting:
                _yaw -= motion.Relative.X * RadiansPerPixel;
                _pitch = Math.Clamp(_pitch + motion.Relative.Y * RadiansPerPixel, -1.5, 1.5);
                break;
            case InputEventMouseMotion motion when _panning:
                PanBy(motion.Relative);
                break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Pageup }:
                StepHeight(true);
                break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Pagedown }:
                StepHeight(false);
                break;
        }
    }
}
