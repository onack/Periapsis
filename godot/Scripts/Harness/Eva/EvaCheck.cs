// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>eva</c> scenario (plan 285): a person outside, read from the drawn nodes of the Godot head and not from the sim alone. Every key goes through
/// <see cref="FlightInput.Apply(in FlightKeyState, double)"/>, the code a player's keyboard runs, so the shared crew rules (<see cref="CrewInputRules"/>) and
/// the camera rule (<see cref="CameraSwitchRules"/>) are exercised as the player meets them. Three scripts (<c>-site orbit</c>, or <c>-eva-script hatch|ground</c>, default ground):
/// <list type="bullet">
/// <item><c>ground</c> (a vehicle with a low seat on the pad, the Crater Crawler): settle; the go-outside key (one person, a figure drawn, the camera at 6 m, the person beside the pod); fall to the ground; walk with W until 5 m
/// are covered, the displacement against the drawn facing (within 10 degrees); the figure's drawn facing against the sim's; the flag key (one flag vessel, one flag drawn about
/// 1 m ahead); the ladder (a person put beside a usable ladder, grab key, W climbs: the height rises; let go); board (the crew aboard again, one person vessel gone, the camera back at 25 m).</item>
/// <item><c>hatch</c> (Kerbal X on the pad, whose pod is a lethal fall above the ground): the go-outside key, the person beside the pod and the figure drawn, then the board key at once.</item>
/// <item><c>orbit</c>: the go-outside key; the jetpack keys one at a time, each for a second: the velocity change against the drawn figure's axes (forward W along the
/// drawn facing, A along the drawn side axis, Shift along the drawn up), board again.</item>
/// </list>
/// </summary>
public sealed partial class EvaCheck
{
    public const string Scenario = "eva";
    public const double ScenarioSeconds = 150.0;

    /// <summary>The walk's target distance, m.</summary>
    public const double WalkMetres = 5.0;

    /// <summary>The largest angle between the walk's displacement and the drawn facing, degrees.</summary>
    public const double WalkAngleLimitDegrees = 10.0;

    public static bool IsScenario(string? scenario) => string.Equals(scenario, Scenario, StringComparison.OrdinalIgnoreCase);

    private readonly DemoFreePlaySession _session;
    private readonly VesselNodes _vessel;
    private readonly FlagNodes _flags;
    private readonly EvaChuteNodes _chute;
    private readonly FlightInput _input;
    private readonly OrbitCamera _camera;
    private readonly Hud _hud;
    private readonly Func<Node3D?> _bodyNode;
    /// <summary><c>orbit</c> (jetpack), <c>hatch</c> (the pod of a rocket on the pad: out and straight back in) or <c>ground</c> (a vehicle with a low seat: walk, flag, ladder, board).</summary>
    private readonly string _site;
    private bool _orbit => _site == "orbit";
    private readonly Action _finish;
    private readonly Action<string> _saveShot;
    private readonly string _outDir;
    private readonly Action<string> _log;

    private readonly List<Dictionary<string, object?>> _steps = new();
    private string _stage = "settle";
    private double _stageStart;
    private double _now;
    private int _aboardBefore;
    private int _vesselsBefore;
    private Vec3 _hatchCentre;
    private double _hatchRadius;
    private Vector3 _walkStartLocal, _walkFacingLocal;
    private double _heightStart;
    private Vec3 _velocityStart;
    private string _jetKey = "";
    private int _jetIndex;
    private Vec3 _flagPersonStart;

    /// <summary>True when a measurement failed (the exit code is then 1).</summary>
    public bool Failed { get; private set; }

    /// <summary>Plan 627: the open flag naming dialog (the host's), or null.</summary>
    public Func<Ui.RenameDialog?>? FlagDialog { get; set; }

    private bool _flagNamed;

    public EvaCheck(DemoFreePlaySession session, VesselNodes vessel, FlagNodes flags, EvaChuteNodes chute, FlightInput input, OrbitCamera camera, Hud hud, Func<Node3D?> bodyNode, string site,
        Action finish, Action<string> saveShot, string outDir, Action<string> log)
    {
        _session = session;
        _vessel = vessel;
        _flags = flags;
        _chute = chute;
        _input = input;
        _camera = camera;
        _hud = hud;
        _bodyNode = bodyNode;
        _site = site;
        // Plan 420: only the ladder script starts a person on the pod's ladder; the other scripts measure the plain hatch exit, the fall and the jetpack.
        _session.EvaStartsOnLadder = site == "ladder";
        _finish = finish;
        _saveShot = saveShot;
        _outDir = outDir;
        _log = log;
    }

    private static int CrewAboard(DemoFreePlaySession session) => session.PrimaryCrew.Values.Sum(names => names.Count);

    private int Persons() => _session.World.Vessels.Count(v => v.Kind == VesselKind.Eva);

    /// <summary>Plan 762: with the dialog's name box focused, a pressed W / A / S / D / space is typed into the box and reads as no held flight or EVA key.</summary>
    private void TypingBlocksKeys(Ui.RenameDialog dialog)
    {
        var bindings = new KeyBindings(null);
        dialog.NameField.GrabFocus();
        dialog.NameField.Text = "";
        var held = new List<string>();
        foreach (var key in new[] { Key.W, Key.A, Key.S, Key.D, Key.Space })
        {
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true, Unicode = key == Key.Space ? ' ' : (uint)char.ToLowerInvariant((char)key) });
            Input.FlushBufferedEvents();
            foreach (var id in new[] { "crew.eva_forward", "crew.eva_back", "crew.eva_left", "crew.eva_right", "crew.eva_jump", "flight.stage" })
                if (bindings.IsHeld(id))
                    held.Add(id);
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
            Input.FlushBufferedEvents();
        }
        Step("typingBlocksKeys", new Dictionary<string, object?>
        {
            ["textInputHasFocus"] = KeyBindings.TextInputHasFocus(),
            ["heldWhileTyping"] = held.ToArray(),
            ["typedText"] = dialog.NameField.Text,
        }, KeyBindings.TextInputHasFocus() && held.Count == 0 && dialog.NameField.Text.Length > 0);
    }

    private int Flags() => _session.World.Vessels.Count(v => v.Kind == VesselKind.Flag);

    /// <summary>The figure drawn for the controlled person (plan 348: the install's figure, <see cref="CrewFigureActor"/>): the number of nodes of its skeleton and tree; 0 when none is drawn.</summary>
    private int DrawnPieces() => _vessel.CrewFigures.Sum(a => a.NodeCount);

    private Vector3 DrawnFacing() => (_vessel.Root.GlobalBasis * CrewFigureNodes.FacingLocal).Normalized();

    /// <summary>Plan 575: the angle between two directions after both lose their part along <paramref name="up"/>.</summary>
    private static double FlatAngle(Vector3 a, Vector3 b, Vector3 up)
    {
        var fa = (a - up * a.Dot(up)).Normalized();
        var fb = (b - up * b.Dot(up)).Normalized();
        return fa.AngleTo(fb);
    }

    private Vector3 DrawnUp() => (_vessel.Root.GlobalBasis * CrewFigureNodes.UpLocal).Normalized();

    private Vector3 DrawnSide() => (_vessel.Root.GlobalBasis * Vector3.Right).Normalized();

    /// <summary>The sim's facing carried to the Godot world the way the renderer carries a body axis.</summary>
    private Vector3 SimFacing() => GodotFrames.Direction(_session.EffectiveAttitude.Rotate(Vec3.UnitZ)).Normalized();

    private Vector3 PersonLocal() => _bodyNode()?.ToLocal(_vessel.Root.GlobalPosition) ?? Vector3.Zero;

    private Vector3 BodyLocalDirection(Vector3 world) => _bodyNode() is { } body ? (body.GlobalBasis.Inverse() * world).Normalized() : world;

    private Vec3 PersonPosition()
    {
        _session.TryPrimaryPhys(out var phys, out _);
        return phys.Position;
    }

    /// <summary>The person's velocity relative to the craft they left (both fall together in orbit, so the pack's push is what is left).</summary>
    private Vec3 PersonVelocity()
    {
        _session.TryPrimaryPhys(out var phys, out _);
        for (var i = 1; i < _session.World.Vessels.Count; i++)
        {
            if (_session.World.Vessels[i].Kind == VesselKind.Craft && _session.TryHostPose(i, out _, out var hostVelocity, out _, out _))
                return phys.Velocity - hostVelocity;
        }
        return phys.Velocity;
    }

    private double Altitude()
    {
        _session.TryPrimaryPhys(out var phys, out _);
        return phys.Position.Magnitude;
    }

    private void Step(string name, Dictionary<string, object?> values, bool pass)
    {
        values["step"] = name;
        values["pass"] = pass;
        _steps.Add(values);
        Failed |= !pass;
        _log($"[Periapsis.Godot] eva {name}: {(pass ? "ok" : "FAILED")} {string.Join(", ", values.Where(kv => kv.Key is not ("step" or "pass")).Select(kv => kv.Key + "=" + kv.Value))}");
    }

    private void Go(string stage)
    {
        _stage = stage;
        _stageStart = _now;
    }

    private double InStage => _now - _stageStart;

    /// <summary>The keys of this frame.</summary>
    public void DriveBeforeStep(double t)
    {
        _now = t;
        ProbeFrame();
        var keys = new FlightKeyState();
        switch (_stage)
        {
            case "settle" when t >= 1.5:
                _aboardBefore = CrewAboard(_session);
                _vesselsBefore = _session.World.Vessels.Count;
                if (_site == "portraits")
                {
                    // Plan 362: the first press is made at once, while the background prefetch is still reading the figures: the window must open without a stall and show placeholders.
                    Press("coldOpenHitch", _hud.Rail!.ButtonFor(Ui.ToolRail.CrewId), 60.0, 120.0);
                    Go("p_cold");
                    break;
                }
                if (Rescue)
                {
                    BeginRescue(); // plan 1547
                    break;
                }
                if (double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_EVA_CAM_YAW"), System.Globalization.CultureInfo.InvariantCulture, out var camYaw))
                {
                    if (!_yawSet) { _camera.YawDegrees = camYaw; _yawSet = true; break; } // plan 741: go outside with the camera turned (it takes the turn a frame later)
                }
                Capture();
                if (_site == "hatch")
                {
                    // The panel path: the rail's Crew button opens the panel, and the EVA button of the first person sends them outside.
                    _hud.Rail!.ButtonFor(Ui.ToolRail.CrewId).EmitSignal(BaseButton.SignalName.Pressed);
                    Go("panelWait");
                    break;
                }
                if (Roof)
                    RollTheCraft(); // plan 1492
                keys.GoOutside = true;
                Go("went");
                break;
            case "roofTurn" or "roofWalk" or "roofDown" or "roofBoard" or "roofOut2":
                RoofKeys(ref keys);
                break;
            case "rs_go" or "rs_letgo":
                RescueKeys(ref keys);
                break;
            case "chuteKey" when InStage < 0.01:
                keys.EvaChute = true;
                break;
            case "cWalk" or "cBoardKey" or "cBrake" or "cOut2":
                CollideKeys(ref keys);
                break;
            // Plan 2304: the walk keys are relative to the camera, which stands behind the person (its forward is their facing), so S walks them away from the craft.
            case "walk":
                keys.EvaBack = true;
                break;
            case "cw_w" or "cw_d":
                CameraWalkKeys(ref keys);
                break;
            case "away":
                keys.EvaBack = true;
                break;
            case "flag" when InStage < 0.01:
                keys.PlantFlag = true;
                break;
            case "grab" when InStage < 0.01:
                keys.GrabLadder = true;
                break;
            case "climb":
                keys.EvaForward = true;
                break;
            case "letgo" when InStage < 0.01:
                keys.GrabLadder = true;
                break;
            case "board" when InStage < 0.01:
                if (_site == "hatch")
                {
                    // The panel path: the Board button of the panel shown while a person is outside.
                    _hud.Crew!.Refresh();
                    var board = _hud.Crew.BoardButton;
                    _boardButtonFound = board is not null;
                    // Plan 439: the button names its key, read from the bindings.
                    Step("boardButtonHotkey", new Dictionary<string, object?> { ["text"] = board?.Text, ["key"] = _input.Bindings.Label("crew.board") },
                        board is not null && board.Text == "Board (" + _input.Bindings.Label("crew.board") + ")");
                    board?.EmitSignal(BaseButton.SignalName.Pressed);
                }
                else
                {
                    keys.Board = true;
                }
                break;
            case "jet":
                switch (_jetKey)
                {
                    case "forward": keys.EvaForward = true; break;
                    case "back": keys.EvaBack = true; break;
                    case "right": keys.EvaRight = true;break;
                    case "up": keys.EvaUp = true; break;
                }
                break;
            case string stage when stage.StartsWith("k_", StringComparison.Ordinal) || stage.StartsWith("pk_", StringComparison.Ordinal) || stage.StartsWith("su_", StringComparison.Ordinal):
                ControlsKeys(ref keys);
                break;
            case string stage when stage.StartsWith("ld_", StringComparison.Ordinal):
                LadderKeys(ref keys);
                break;
        }
        _input.Apply(keys, Harness.FixedStepSeconds);
        if (_stage == "went" && InStage < 1e-9)
            ReadHatchGap();
    }

    // Plan 348: close pictures and clip checks of the install's figure (env PERIAPSIS_EVA_CLOSE=1, set by the harness runs that want them).
    private readonly bool _close = System.Environment.GetEnvironmentVariable("PERIAPSIS_EVA_CLOSE") == "1";
    private bool _walkShot, _climbShot, _floatShot, _jetShot, _chuteFigureShot;

    private CrewFigureActor? Figure() => _vessel.CrewFigures.FirstOrDefault();

    private string? FigureClip() => Figure()?.CurrentClip;

    private (string File, double Due)? _pendingShot;

    private readonly MeshRayCast _sightCast = new();

    /// <summary>
    /// A picture of the figure: the camera goes 2.2 m from the person, a little above their middle, at the first of a fixed list of bearings around them (front three-quarter views first)
    /// from which nothing drawn of another vessel stands between it and them (a line of sight cast through the drawn triangles), looking at their middle; the picture is saved 0.15 s later
    /// (the viewport has drawn the new view by then) and the free view is given back after it.
    /// </summary>
    private void FigureShot(string file, double radius = 2.2)
    {
        // Diagnostic: PERIAPSIS_EVA_RADIUS=<metres> moves the camera nearer (or farther) than the default for the figure pictures (plan 2166: a close picture of the pack).
        if (radius < 2.5 && double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_EVA_RADIUS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var closer) && closer > 0.2)
            radius = closer;
        var centre = _vessel.Root.GlobalPosition + DrawnUp() * 0.15f;
        var occluders = new List<MeshInstance3D>();
        for (var i = 0; i < _session.World.Vessels.Count; i++)
        {
            if (_otherNodes?.Invoke(i) is { } other)
                occluders.AddRange(other.Root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>());
        }
        var facing = DrawnFacing();
        var side = DrawnSide();
        var up = DrawnUp();
        var chosen = Vector3.Zero;
        var found = false;
        var bearings = new List<double> { 40.0, -40.0, 80.0, -80.0, 0.0, 120.0, -120.0, 160.0, -160.0, 180.0 };
        // Diagnostic: PERIAPSIS_EVA_BEARING=<degrees> tries that bearing first (180 is from behind the person).
        if (double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_EVA_BEARING"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var preferred))
            bearings.Insert(0, preferred);
        foreach (var degrees in bearings)
        {
            var a = Mathf.DegToRad(degrees);
            var position = centre + (facing * (float)Math.Cos(a) + side * (float)Math.Sin(a)) * (float)radius + up * 0.25f;
            var toPerson = centre - position;
            var blocked = _sightCast.TryCast(occluders, position, toPerson, out var hit, out _) && (hit - position).Length() < toPerson.Length() - 0.45;
            if (!blocked)
            {
                chosen = position;
                found = true;
                break;
            }
        }
        if (!found)
            chosen = centre + facing * (float)radius * 0.9f + up * 0.25f;
        _camera.SetFreeView(chosen, centre, up);
        _pendingShot = (System.IO.Path.Combine(_outDir, file), _now + 0.15);
    }

    /// <summary>
    /// Plan 350: the planted flag draws the agency flag (the cloth's material holds that flag's picture, the flag part carries its url) and shows its name on the plaque sign, and a
    /// close picture of the cloth is taken. <c>PERIAPSIS_AGENCY_FLAG=&lt;url&gt;</c> (set before the run) makes the game's flag another one than the default.
    /// </summary>
    private void FlagChecks()
    {
        if (_flags.Count == 0)
            return;
        var node = _flags.Nodes[0];
        var url = _session.AgencyFlag;
        if (node is OriginalFlagFigure original)
        {
            OriginalFlagChecks(original, url);
            return;
        }
        var expected = FlagLibrary.ClothTexture(url);
        var cloth = node.GetNodeOrNull<MeshInstance3D>("ClothFront");
        var material = cloth?.MaterialOverride as StandardMaterial3D;
        var sign = node.GetNodeOrNull<Label3D>("Plaque");
        var planted = _session.World.Vessels[_session.World.Vessels.Count - 1];
        var partFlag = planted.AssemblyParts is { Count: > 0 } parts ? parts[0].Flag : null;
        Step("flagImage", new Dictionary<string, object?>
        {
            ["agencyFlag"] = url,
            ["partFlag"] = partFlag,
            ["clothTextureIsTheAgencyFlag"] = material is not null && expected is not null && material.AlbedoTexture == expected,
            ["plaqueText"] = sign?.Text,
            ["plaqueVisible"] = sign?.Visible,
            ["clothOpaque"] = material is not null && material.Transparency == BaseMaterial3D.TransparencyEnum.Disabled,
            ["vesselName"] = planted.Vessel.Name,
        }, partFlag == url && material is not null && expected is not null && material.AlbedoTexture == expected && material.Transparency == BaseMaterial3D.TransparencyEnum.Disabled && sign is { Visible: true, Text: "First footsteps" }); // plan 627: the flag was planted with a plaque text, drawn within range
        var centre = node.GlobalTransform * new Vector3(0.45f, 0f, -2.0f);
        var normal = node.GlobalBasis * new Vector3(0, 1, 0);
        var up = DrawnUp();
        _camera.SetFreeView(centre + normal * 3.0f - up * 0.3f, centre, up);
    }

    /// <summary>Plan 1561: the flag script (<c>-eva-script flag</c>): out, to the ground, plant, check the install's flag and its deployment, one picture, end.</summary>
    private bool FlagOnly => _site == "flag";

    /// <summary>Plan 1561: the planted flag is the install's: its cloth shows the agency flag, its deployment clip plays from the first pose to the last, and it stands at the plant point.</summary>
    private void OriginalFlagChecks(OriginalFlagFigure flag, string url)
    {
        var animator = flag.Animator;
        var planted = _session.World.Vessels[_session.World.Vessels.Count - 1];
        var partFlag = planted.AssemblyParts is { Count: > 0 } parts ? parts[0].Flag : null;
        // Plan 2228: the planted flag's cloth is painted over white (WhiteDecalTexture), not cut out.
        var expected = FlagLibrary.WhiteDecalTexture(url);
        var clothMeshes = FlagLibrary.DecalMeshes(flag.ModelRoot, flag.ClothObjects);
        var painted = clothMeshes.Count > 0 && clothMeshes.All(m => m.MaterialOverride is StandardMaterial3D material && expected is not null && material.AlbedoTexture == expected);
        var sign = flag.GetNodeOrNull<Label3D>("Plaque");
        var age = _session.FlagPlantAgeSeconds(_session.World.Vessels.Count - 1);
        Step("flagImage", new Dictionary<string, object?>
        {
            ["original"] = true,
            ["agencyFlag"] = url,
            ["partFlag"] = partFlag,
            ["clothMeshes"] = clothMeshes.Count,
            ["clothTextureIsTheAgencyFlag"] = painted,
            ["plaqueText"] = sign?.Text,
            ["plaqueVisible"] = sign?.Visible,
            ["vesselName"] = planted.Vessel.Name,
        }, partFlag == url && painted && sign is { Text: "First footsteps" }); // the sign shows once the flag is drawn (checked after the deployment, at the picture)
        if (animator is null)
        {
            Step("flagDeploy", new Dictionary<string, object?> { ["error"] = "no animator bound to the flag prefab" }, false);
            return;
        }

        // The live clock: the clip started when the flag was planted (a flag drawn later starts from its age).
        var liveTime = animator.ClipTime;
        Step("flagDeployLive", new Dictionary<string, object?>
        {
            ["clip"] = animator.ClipName,
            ["clipLengthSeconds"] = Math.Round(animator.ClipLength, 4),
            ["clipTimeSeconds"] = Math.Round(liveTime, 3),
            ["sessionAgeSeconds"] = age is { } a ? Math.Round(a, 3) : null,
            ["settled"] = animator.Settled,
            ["visibilityDelaySeconds"] = flag.DeployDelaySeconds,
            ["drawn"] = flag.Visible,
            ["drivenNodes"] = animator.DrivenNodes,
            ["unboundCurves"] = animator.UnboundCurves,
        }, animator.ClipName == "flag_plant" && animator.ClipLength > 1f && animator.DrivenNodes > 0 && animator.UnboundCurves == 0
           && liveTime >= 0f && liveTime <= animator.ClipLength && flag.Visible == (animator.Settled || liveTime >= flag.DeployDelaySeconds) && age is not null);

        // From the first pose to the last: the nodes the clip drives, the pole's height and the cloth's span at the clip's start, middle and end.
        var length = animator.ClipLength;
        animator.Seek(0f);
        var start = FlagPose(flag, animator);
        animator.Seek(length * 0.5f);
        var middle = FlagPose(flag, animator);
        animator.Seek(length);
        var end = FlagPose(flag, animator);
        var moved = 0;
        for (var i = 0; i < start.Nodes.Length; i++)
        {
            if (!start.Nodes[i].IsEqualApprox(end.Nodes[i]))
                moved++;
        }
        animator.Seek(0f);
        animator.Advance(length * 0.5f);
        var halfway = animator.ClipTime;
        animator.Advance(length);
        var played = animator.ClipTime;
        var settled = animator.Settled;
        var after = FlagPose(flag, animator);
        Step("flagDeploy", new Dictionary<string, object?>
        {
            ["drivenNodesMoved"] = moved,
            ["drivenNodes"] = start.Nodes.Length,
            ["poleHeightStart"] = Math.Round(start.PoleHeight, 3),
            ["poleHeightMiddle"] = Math.Round(middle.PoleHeight, 3),
            ["poleHeightEnd"] = Math.Round(end.PoleHeight, 3),
            ["clothSpanStart"] = Math.Round(start.ClothSpan, 3),
            ["clothSpanEnd"] = Math.Round(end.ClothSpan, 3),
            ["advancedHalfSeconds"] = Math.Round(halfway, 3),
            ["advancedPastEndSeconds"] = Math.Round(played, 3),
            ["settledAtEnd"] = settled,
            ["poseAfterPlayEqualsEndPose"] = after.Nodes.Length == end.Nodes.Length && after.Nodes.Zip(end.Nodes, (x, y) => x.IsEqualApprox(y)).All(b => b),
        }, moved > 0 && end.PoleHeight > start.PoleHeight + 0.2 && Math.Abs(halfway - length * 0.5f) < 1e-3 && Math.Abs(played - length) < 1e-3 && settled
           && after.Nodes.Length == end.Nodes.Length && after.Nodes.Zip(end.Nodes, (x, y) => x.IsEqualApprox(y)).All(b => b));

        // At the plant point: the lowest point of the pole is at the flag's origin, the pole stands along the vertical, and it is where the sim put the flag.
        var up = flag.GlobalBasis * CrewFigureNodes.UpLocal;
        var foot = (end.PoleBottomWorld - flag.GlobalPosition).Dot(up.Normalized());
        // The lean: how far the centre of the shaft's highest piece is from the vertical through the centre of its lowest one.
        var axis = end.PoleTopCentre - end.PoleBottomCentre;
        var lean = (axis - up.Normalized() * axis.Dot(up.Normalized())).Length();
        var personToFlag = (flag.GlobalPosition - _vessel.Root.GlobalPosition).Length();
        Step("flagStands", new Dictionary<string, object?>
        {
            ["poleBottomAboveOriginMetres"] = Math.Round(foot, 4),
            ["poleHeightMetres"] = Math.Round(end.PoleHeight, 3),
            ["poleLeanMetres"] = Math.Round(lean, 4),
            ["metresFromPerson"] = Math.Round(personToFlag, 3),
            ["footBelowPrefabOriginMetres"] = Math.Round(flag.FootBelowOrigin, 4),
        }, Math.Abs(foot) < 0.02 && end.PoleHeight > 1.0 && lean < 0.05 * end.PoleHeight && personToFlag > 0.5 && personToFlag < 2.0);

        // The picture: the flag in its last pose, from the person's side a little way off, looking at the middle of the pole.
        var upN = up.Normalized();
        var centre = (end.PoleBottomWorld + end.PoleTopWorld) * 0.5f;
        var toPerson = _vessel.Root.GlobalPosition - flag.GlobalPosition;
        toPerson = (toPerson - upN * toPerson.Dot(upN)).Normalized();
        var sideways = upN.Cross(toPerson).Normalized();
        _camera.SetFreeView(centre + toPerson * 2.0f + sideways * 1.1f + upN * 0.1f, centre, upN);
    }

    private readonly record struct FlagPoseSample(Transform3D[] Nodes, double PoleHeight, double ClothSpan, Vector3 PoleBottomWorld, Vector3 PoleTopWorld, Vector3 PoleBottomCentre, Vector3 PoleTopCentre);

    /// <summary>The pose the animator wrote: the local transform of every node the clip drives, and the pole's and cloth's extents along the flag's up.</summary>
    private static FlagPoseSample FlagPose(OriginalFlagFigure flag, FacilityAnimator animator)
    {
        var nodes = animator.DrivenNodeList().Select(n => n.Transform).ToArray();
        var up = (flag.GlobalBasis * CrewFigureNodes.UpLocal).Normalized();
        var polePoints = new List<Vector3>();
        var clothPoints = new List<Vector3>();
        var poleBoxes = new List<Aabb>();
        foreach (var mesh in flag.ModelRoot.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (mesh.Mesh is null)
                continue;
            var owner = mesh.GetParent() is Node3D p && p.HasMeta(ModelBuilder.ModelNodeNameMeta) ? p.GetMeta(ModelBuilder.ModelNodeNameMeta).AsString() : mesh.Name.ToString();
            var box = mesh.GlobalTransform * mesh.GetAabb();
            var cloth = owner.StartsWith("mesh_flag", StringComparison.Ordinal);
            var target = cloth ? clothPoints : polePoints;
            for (var c = 0; c < 8; c++)
                target.Add(box.GetEndpoint(c));
            if (owner.StartsWith("mesh_pole", StringComparison.Ordinal))
                poleBoxes.Add(box); // the shaft's pieces (the cross arm and caps are not on its axis)
        }
        var lowestBox = poleBoxes.Count == 0 ? default : poleBoxes.OrderBy(b => Enumerable.Range(0, 8).Min(c => (double)b.GetEndpoint(c).Dot(up))).First();
        var highestBox = poleBoxes.Count == 0 ? default : poleBoxes.OrderByDescending(b => Enumerable.Range(0, 8).Max(c => (double)b.GetEndpoint(c).Dot(up))).First();
        double Extent(List<Vector3> points) => points.Count == 0 ? 0.0 : points.Max(q => (double)q.Dot(up)) - points.Min(q => (double)q.Dot(up));
        var bottom = polePoints.Count == 0 ? flag.GlobalPosition : polePoints.OrderBy(q => q.Dot(up)).First();
        var top = polePoints.Count == 0 ? flag.GlobalPosition : polePoints.OrderByDescending(q => q.Dot(up)).First();
        var span = clothPoints.Count == 0 ? 0.0 : clothPoints.Max(q => (double)q.DistanceTo(clothPoints[0]));        return new FlagPoseSample(nodes, Extent(polePoints), span, bottom, top, lowestBox.GetCenter(), highestBox.GetCenter());
    }

    private double? _windowShotDue;

    /// <summary>Plan 477: the person's own part window, opened on the ground, then (0.5 s later) measured against the screen and photographed (<c>eva-window.png</c>).</summary>
    private void OpenPersonWindow()
    {
        var index = DemoFreePlaySession.PrimaryVesselIndex;
        if (_hud.Windows is not { } windows || _session.World.Vessels[index].AssemblyParts is not { Count: > 0 } parts)
            return;
        var view = _hud.GetViewport().GetVisibleRect().Size;
        windows.Open(index, parts[0].PartInstanceId, new Vector2(view.X * 0.4f, Periapsis.GodotHead.Ui.UiTheme.Px(Periapsis.GodotHead.Ui.UiTheme.WindowTopInset)));
        _windowShotDue = _now + 0.05;
    }

    private void ServePersonWindowShot()
    {
        if (_windowShotDue is not { } due || _now < due)
            return;
        _windowShotDue = null;
        var view = _hud.GetViewport().GetVisibleRect().Size;
        var window = _hud.Windows?.Windows.Count > 0 ? _hud.Windows.Windows[0] : null;
        if (window is null)
        {
            Step("personWindow", new Dictionary<string, object?> { ["error"] = "the person's window did not open" }, false);
            return;
        }
        var rect = window.GetGlobalRect();
        var inside = rect.Position.X >= -1 && rect.Position.Y >= -1 && rect.End.X <= view.X + 1 && rect.End.Y <= view.Y + 1;
        Step("personWindow", new Dictionary<string, object?>
        {
            ["view"] = $"{view.X:0}x{view.Y:0}", ["windowRect"] = rect.ToString(), ["insideTheScreen"] = inside, ["sections"] = window.SectionIds.ToArray(),
            ["buttons"] = window.ButtonIds.Count, ["infoLines"] = window.InfoLines.Count, ["scrollHeight"] = Math.Round(window.Scroll.Size.Y, 1),
        }, inside);
        _saveShot(System.IO.Path.Combine(_outDir, "eva-window.png"));
        _hud.Windows!.CloseAll();
    }

    private void ServePendingShot()
    {
        ServePersonWindowShot();
        if (_pendingShot is not { } pending || _now < pending.Due)
            return;
        _saveShot(pending.File);
        _camera.ClearFreeView();
        _pendingShot = null;
    }

    private double _gapRightAfterKey = double.NaN;
    private bool _boardButtonFound;

    /// <summary>The hatch: where the person should come out, from the craft as it is before going outside (the pod's sphere, as the sim's go-outside rule uses it).</summary>
    private void Capture()
    {
        // Plan 350: a scripted run may give the game another agency flag than the default (the planted flag must draw it).
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_AGENCY_FLAG") is { Length: > 0 } agency)
            _session.AgencyFlag = agency;
        // Plan 362: the scripts that walk, plant and climb on the ground (and the collision walks) start the person where the old rule puts them, beside the part's sphere: the Crater Crawler's
        // cabin hatch is on its truss 8 m up, where a person steps out onto the vehicle, not the ground. The hatch and orbit scripts and the Crew window ones use the hatch.
        if (_site is "ground" or "controls" or "collide" or "flag")
            _session.AirlocksByPartName = null;
        var crewPart = _session.PrimaryCrew.Keys.FirstOrDefault();
        _crewPart = crewPart ?? "";
        var sphere = _session.GetVesselCollisionSpheres().FirstOrDefault(c => c.PartInstanceId == crewPart);
        var craft = PersonPosition();
        var centre = sphere.RadiusMetres > 0 ? _session.EffectiveAttitude.Rotate(Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(sphere.CentreBodyMetres)) : Vec3.Zero;
        _hatchCentre = craft + centre;
        _hatchRadius = sphere.RadiusMetres > 0 ? sphere.RadiusMetres : 1.0;
        // Plan 362: a part with a hatch lets the person out of it: the hatch point and way out, and the part boxes the person is put clear of, as they stand before the key.
        _hatch = null;
        _hatchBoxes = _session.PartBoxesOfControlled();
        _hatchVesselAt = craft;
        if (crewPart is not null && _session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex] is { } entry)
            _hatch = _session.HatchPoint(entry, crewPart, _session.EffectiveAttitude, craft);
        if (_hatch is { } h && crewPart is not null)
        {
            foreach (var pb in _hatchBoxes)
            {
                if (pb.PartInstanceId != crewPart)
                    continue;
                var d = h.Position - (craft + pb.Box.Centre);
                _log($"[Periapsis.Godot] eva airlock debug: hatch in the part box's own axes ({Vec3.Dot(d, pb.Box.AxisX):0.###}, {Vec3.Dot(d, pb.Box.AxisY):0.###}, {Vec3.Dot(d, pb.Box.AxisZ):0.###}) against half extents ({pb.Box.HalfExtents.X:0.###}, {pb.Box.HalfExtents.Y:0.###}, {pb.Box.HalfExtents.Z:0.###})");
            }
        }
    }

    private (Vec3 Position, Vec3 Outward)? _hatch;
    private IReadOnlyList<Periapsis.Sim.Physics.PartBox> _hatchBoxes = Array.Empty<Periapsis.Sim.Physics.PartBox>();
    private Vec3 _hatchVesselAt;
    private double _hatchGapAfterKey = double.NaN, _hatchDistanceAfterKey = double.NaN, _hatchOutDotAfterKey = double.NaN;

    /// <summary>The person against the hatch read before the key: the gap from their sphere to the nearest part box, the distance to the hatch point and the cosine between the way out and the way they stand.</summary>
    private void ReadHatchGap()
    {
        _gapRightAfterKey = (PersonPosition() - _hatchCentre).Magnitude - _hatchRadius - Periapsis.Sim.Physics.EvaMotion.RadiusMetres;
        if (_hatch is not { } hatch)
            return;
        var person = PersonPosition();
        _hatchGapAfterKey = DemoFreePlaySession.DistanceToBoxes(person, _hatchVesselAt, _hatchBoxes) - Periapsis.Sim.Physics.EvaMotion.RadiusMetres;
        var away = person - hatch.Position;
        _hatchDistanceAfterKey = away.Magnitude;
        _hatchOutDotAfterKey = away.Magnitude < 1e-6 ? 1.0 : Vec3.Dot(away.Normalized, hatch.Outward);
    }

    /// <summary>Reads the state after the step and moves the script on.</summary>
    public void Sample(double t)
    {
        _now = t;
        ServePendingShot();
        switch (_stage)
        {
            case "went":
                AfterWentOutside();
                break;
            case "swA" or "swA2" or "swB" or "swB2" or "swC":
                SwitchAlignStage();
                break;
            case "w_start" or "w_run":
                WarpStages();
                break;
            case "cw_settle" or "cw_w" or "cw_rest" or "cw_d":
                CameraWalkSample();
                break;
            case "rs_wait" or "rs_turned" or "rs_go" or "rs_ladder" or "rs_letgo":
                RescueSample();
                break;
            case "land":
                if (_session.EvaOnGround)
                {
                    Step("landed", new Dictionary<string, object?> { ["seconds"] = Math.Round(InStage, 2), ["clearance"] = Math.Round(_session.LastEvaClearanceMetres ?? double.NaN, 3),
                        ["camPos"] = _camera.GlobalPosition, ["camUpAxis"] = _camera.GlobalBasis.Y, ["orbitUp"] = _camera.Up, ["rootPos"] = _vessel.Root.GlobalPosition, ["drawnUp"] = DrawnUp() }, true);
                    if (!FlagOnly)
                        _saveShot(System.IO.Path.Combine(_outDir, "eva-ground.png"));
                    // The person comes out facing the craft: S (walk back, camera-relative, plan 2304) turns them round before they walk away.
                    _facingAtStart = DrawnFacing();
                    _facingAtStartLocal = BodyLocalDirection(_facingAtStart);
                    // Plan 2304: the backward walk (S) is relative to the camera, so the camera goes behind the person first (as the jump's camera does), and S walks them back.
                    if (Controls || !(Collide || CameraWalk || FlagOnly))
                        PlaceCameraBehindPerson();
                    Go(Collide ? "cPlace" : Controls ? "k_back" : CameraWalk ? "cw_settle" : FlagOnly ? "flag" : "away");
                }
                else if (InStage > 12.0)
                {
                    // Plan 482: the ground script is for the Crater Crawler (`-craft` its .craft). Started on the default Kerbal X the person comes to rest about 4 m above the paving (still there after 40 s), on the rocket
                    // and not the ground (plans 442/454), so no landing is ever reported: a stale expectation of the script, not a regression of plans 477/481.
                    const string error = "never reached the ground (at rest on the craft?): the ground script is for a craft with a low seat, run it with -craft \"Ships/SPH/Crater Crawler.craft\"";
                    Step("landed", new Dictionary<string, object?> { ["seconds"] = Math.Round(InStage, 2), ["error"] = error }, false);
                    Go("end");
                }
                break;
            case "walk":
                if (_close && !_walkShot && InStage >= 0.9)
                {
                    _walkShot = true;
                    var fig = Figure();
                    Step("figureWalk", new Dictionary<string, object?> { ["clip"] = FigureClip(), ["clipTime"] = Math.Round(fig?.ClipTime ?? 0, 3), ["fading"] = fig?.Fading, ["tickMicroseconds"] = fig?.LastTickMicroseconds, ["poseMicroseconds"] = fig?.LastPoseMicroseconds, ["skinMicroseconds"] = fig?.LastSkinMicroseconds }, FigureClip() is CrewClipTable.Run or CrewClipTable.Walk);
                    FigureShot("eva-fig-walk.png");
                }
                var moved = PersonLocal() - _walkStartLocal;
                if (moved.Length() >= WalkMetres || InStage > 15.0)
                {
                    var up = BodyLocalDirection(DrawnUp());
                    var flat = moved - up * moved.Dot(up);
                    var facingFlat = _walkFacingLocal - up * _walkFacingLocal.Dot(up);
                    var angle = flat.Length() > 1e-6 && facingFlat.Length() > 1e-6 ? Mathf.RadToDeg(flat.AngleTo(facingFlat)) : 180.0;
                    Step("walk", new Dictionary<string, object?>
                    {
                        ["metres"] = Math.Round(moved.Length(), 2),
                        ["angleToDrawnFacingDegrees"] = Math.Round(angle, 2),
                        ["seconds"] = Math.Round(InStage, 2),
                    }, moved.Length() >= WalkMetres && angle <= WalkAngleLimitDegrees);
                    _flagPersonStart = PersonPosition();
                    Go("flag");
                }
                break;
            case "idleShot":
                if (InStage >= 1.5)
                {
                    Step("figureIdle", new Dictionary<string, object?> { ["clip"] = FigureClip(), ["female"] = Figure()?.Female }, FigureClip() == CrewClipTable.Idle);
                    FigureShot("eva-fig-idle.png");
                    Go("idleShot2");
                }
                break;
            case "idleShot2":
                if (InStage >= 0.3)
                    Go("walk");
                break;
            case "away":
                // Plan 2304: the walk waits until the turn has settled (under about 5 degrees off), so its path lies along the facing.
                if (BodyLocalDirection(DrawnFacing()).Dot(_facingAtStartLocal) < -0.996 || InStage > 5.0)
                {
                    var drawn = DrawnFacing();
                    var turned = Mathf.RadToDeg(BodyLocalDirection(drawn).AngleTo(_facingAtStartLocal));
                    var gap = Mathf.RadToDeg(drawn.AngleTo(SimFacing()));
                    Step("turn", new Dictionary<string, object?> { ["turnedDegrees"] = Math.Round(turned, 1), ["seconds"] = Math.Round(InStage, 2), ["drawnVsSimFacingDegrees"] = Math.Round(gap, 3) }, turned > 150.0 && gap < 1.0);
                    _walkStartLocal = PersonLocal();
                    _walkFacingLocal = BodyLocalDirection(DrawnFacing());
                    Go(_close ? "idleShot" : "walk");
                }
                break;
            case "flag":
                if (InStage >= 0.5 && !_flagNamed)
                {
                    // Plan 627: the flag key opens the naming dialog and plants nothing yet; the check names the flag and confirms.
                    var dialog = FlagDialog?.Invoke();
                    Step("flagDialog", new Dictionary<string, object?>
                    {
                        ["open"] = dialog is not null,
                        ["flagVesselsBeforeOk"] = Flags(),
                        ["defaultName"] = dialog?.NameField.Text,
                        ["hasPlaqueBox"] = dialog?.PlaqueField is not null,
                        ["okText"] = dialog?.OkButton.Text,
                        ["cancelText"] = dialog?.CancelButton.Text,
                    }, dialog is not null && Flags() == 0 && dialog.NameField.Text == "Flag 1" && dialog.PlaqueField is not null);
                    if (!FlagOnly)
                        _saveShot(System.IO.Path.Combine(_outDir, "eva-flag-dialog.png"));
                    _flagNamed = true;
                    if (dialog is not null)
                    {
                        TypingBlocksKeys(dialog);
                        dialog.NameField.Text = "Landing Site Alpha";
                        dialog.PlaqueField!.Text = "First footsteps";
                        dialog.OkButton.EmitSignal(BaseButton.SignalName.Pressed);
                    }
                    else
                    {
                        Go("end");
                    }
                    break;
                }
                if (InStage >= 1.0)
                {
                    var planted = _session.World.Vessels.FirstOrDefault(v => v.Kind == VesselKind.Flag);
                    Step("flagNamed", new Dictionary<string, object?> { ["name"] = planted.Vessel?.Name, ["plaque"] = planted.PlaqueText },
                        planted.Vessel?.Name == "Landing Site Alpha" && planted.PlaqueText == "First footsteps");
                    var drawnFlags = _flags.Count;
                    var distance = double.NaN;
                    if (drawnFlags > 0)
                        distance = (_flags.Nodes[0].GlobalPosition - _vessel.Root.GlobalPosition).Length();
                    Step("flag", new Dictionary<string, object?>
                    {
                        ["flagVessels"] = Flags(),
                        ["flagNodesDrawn"] = drawnFlags,
                        ["metresFromPerson"] = Math.Round(distance, 2),
                    }, Flags() == 1 && drawnFlags == 1 && distance > 0.5 && distance < 2.0);
                    if (FlagOnly)
                    {
                        // Plan 1561: the person plays the install's own planting clip while the flag deploys (their clip is 7.46 s, the flag's 10.38 s).
                        Step("figurePlantClip", new Dictionary<string, object?> { ["clip"] = FigureClip(), ["clipTime"] = Math.Round(Figure()?.ClipTime ?? 0, 3), ["clipLength"] = CrewClipTable.FlagPlantSeconds }, FigureClip() == CrewClipTable.FlagPlant);
                    }
                    else
                    {
                        _saveShot(System.IO.Path.Combine(_outDir, "eva-flag.png"));
                    }
                    FlagChecks();
                    Go("flagShot");
                }
                break;
            case "flagShot":
                // The close picture of the planted flag's cloth (the free view was set by FlagChecks).
                if (InStage >= 0.5)
                {
                    if (FlagOnly && _flags.Count > 0 && _flags.Nodes[0] is OriginalFlagFigure drawnFlag)
                    {
                        // The flag is drawn once deployed and its plaque sign shows.
                        var plaqueSign = drawnFlag.GetNodeOrNull<Label3D>("Plaque");
                        Step("flagDrawn", new Dictionary<string, object?> { ["visible"] = drawnFlag.Visible, ["settled"] = drawnFlag.Animator?.Settled, ["plaqueText"] = plaqueSign?.Text, ["plaqueVisible"] = plaqueSign?.Visible },
                            drawnFlag.Visible && drawnFlag.Animator is { Settled: true } && plaqueSign is { Visible: true, Text: "First footsteps" });
                    }
                    _saveShot(System.IO.Path.Combine(_outDir, FlagOnly ? "eva-flag-original.png" : "eva-flag-close.png"));
                    _camera.ClearFreeView();
                    Go(FlagOnly ? "flagEnd" : "ladder");
                }
                break;
            case "flagEnd":
                // Plan 1561: the flag script takes the one picture above and nothing else.
                _finish();
                Go("done");
                break;
            case "ladder":
                BeginLadder();
                break;
            case "grab":
                if (InStage >= 0.2)
                {
                    Step("grab", new Dictionary<string, object?> { ["held"] = _session.EvaHeld }, _session.EvaHeld);
                    _heightStart = Altitude();
                    Go("climb");
                }
                break;
            case "climb":
                if (_close && !_climbShot && InStage >= 1.3)
                {
                    _climbShot = true;
                    Step("figureClimb", new Dictionary<string, object?> { ["clip"] = FigureClip(), ["clipTime"] = Math.Round(Figure()?.ClipTime ?? 0, 3) }, FigureClip() == CrewClipTable.LadderUp);
                    FigureShot("eva-fig-climb.png");
                }
                if (InStage >= 2.0)
                {
                    var rise = Altitude() - _heightStart;
                    Step("climb", new Dictionary<string, object?> { ["riseMetres"] = Math.Round(rise, 3), ["held"] = _session.EvaHeld }, rise > 0.5);
                    Go("letgo");
                }
                break;
            case "letgo":
                if (InStage >= 0.2)
                {
                    Step("letgo", new Dictionary<string, object?> { ["held"] = _session.EvaHeld }, !_session.EvaHeld);
                    Go("toBoard");
                }
                break;
            case "toBoard":
                BeginBoard();
                break;
            case "boardSettle":
                if (InStage >= 3.0)
                    Go("board");
                break;
            case "board":
                if (InStage >= 0.3)
                    AfterBoard();
                break;
            case "cPlace" or "cWalk" or "cPrompt" or "cBoardKey" or "cBrake" or "cOut2" or "cRight" or "cWindow" or "cBoarded":
                CollideSample();
                break;
            case "roofLand" or "roofCarry" or "roofTurn" or "roofWalk" or "roofBoard" or "roofOut2" or "roofDown":
                RoofSample();
                break;
            case "p_cold" or "p_pre" or "p_measure0" or "p_wait" or "p_measure1" or "p_fear" or "p_select" or "p_detailShot" or "p_hidden" or "p_evaOpen" or "p_evaWait":
                PortraitSample();
                break;
            case "chuteKey":
                if (InStage >= 0.05)
                    Go("chuteWatch");
                break;
            case "chuteWatch":
                WatchChute();
                break;
            case "panelWait":
                if (InStage >= 0.15)
                    PressPanelEva();
                break;
            case "hatchWait":
                if (InStage >= 0.1) // (the person's window of plan 477 is photographed and closed at 0.05 s, before this picture)
                {
                    // The frame drawn since the key is in the viewport now.
                    _saveShot(System.IO.Path.Combine(_outDir, "eva-hatch.png"));
                    Go("board");
                }
                break;
            case "jetSettle":
                if (_close && !_floatShot && InStage >= 0.45)
                {
                    _floatShot = true;
                    // Plan 358: out in the air the pack starts on, so the person floats with the pack's clip (plan 348's table: the pack on picks jp_suspended).
                    Step("figureFloat", new Dictionary<string, object?> { ["clip"] = FigureClip(), ["rcsEnabled"] = _session.RcsEnabled },
                        _session.RcsEnabled && FigureClip() == CrewClipTable.FloatJetpack);
                    FigureShot("eva-fig-float.png");
                }
                if (InStage >= 0.8 || (!_close && InStage >= 0.5))
                {
                    _jetIndex = 0;
                    _jetKey = JetKeys[0];
                    _velocityStart = PersonVelocity();
                    Go("jet");
                }
                break;
            case "jet":
                AfterJet();
                break;
            case string stage when stage.StartsWith("k_", StringComparison.Ordinal) || stage.StartsWith("pk_", StringComparison.Ordinal) || stage.StartsWith("su_", StringComparison.Ordinal):
                ControlsSample();
                break;
            case string stage when stage.StartsWith("ld_", StringComparison.Ordinal):
                LadderSample();
                break;
            case "end":
                _saveShot(System.IO.Path.Combine(_outDir, "eva-end.png"));
                _finish();
                Go("done");
                break;
        }
    }

    private Vector3 _facingAtStart, _facingAtStartLocal;

    /// <summary>The crew panel opened by the rail button: its rows against the people aboard, then the first person's EVA button.</summary>
    private void PressPanelEva()
    {
        var panel = _hud.Crew!;
        var first = CrewInputRules.FirstCrewName(_session)!;
        var names = _session.PrimaryCrew.Values.SelectMany(n => n).ToList();
        var button = panel.EvaButtonFor(first);
        Step("crewPanel", new Dictionary<string, object?>
        {
            ["open"] = _hud.CrewOpen,
            ["header"] = panel.HeaderText,
            ["rows"] = string.Join(",", panel.RowNames),
            ["aboard"] = string.Join(",", names),
            ["evaButtonOfFirst"] = button is not null,
        }, _hud.CrewOpen && panel.RowNames.SequenceEqual(names) && button is not null && panel.HeaderText.Contains("first one outside", StringComparison.Ordinal));
        _saveShot(System.IO.Path.Combine(_outDir, "eva-crew-panel.png"));
        // The hatch is measured again at this instant: the pad turns with the planet, so the point taken a moment ago is no longer where the pod is.
        Capture();
        button?.EmitSignal(BaseButton.SignalName.Pressed);
        ReadHatchGap();
        Go("went");
    }

    /// <summary>
    /// Where the person stands against the craft they left. With a hatch (plan 362): clear of every part box by the airlock clearance (the search steps 2 cm, so up to 2 cm over), within
    /// 3 m of the hatch point (a neighbouring part can stand in the way: the search goes on outward until it is clear) and on the hatch's outward side. Without one: 0.1 to 0.3 m off the part's collision sphere (the old rule).
    /// </summary>
    private bool GapHeld(double sphereGapMetres) =>
        _hatch is null
            ? sphereGapMetres > 0.1 && sphereGapMetres < 0.3
            : _hatchGapAfterKey >= DemoFreePlaySession.AirlockClearanceMetres - 1e-6 && _hatchGapAfterKey < DemoFreePlaySession.AirlockClearanceMetres + 0.03
              && _hatchDistanceAfterKey < 3.0 && _hatchOutDotAfterKey > 0.9;

    private void AfterWentOutside()
    {
        // The gap is read right after the key (<see cref="_gapRightAfterKey"/>): the craft and the person move together over the next step, and the
        // inertial hatch point taken before it does not.
        if (_site == "ladder")
        {
            AfterWentOnLadder();
            return;
        }
        var gapMetres = _gapRightAfterKey;
        var drawn = DrawnPieces();
        // The figure is built from the crew prefetch (plan 367), which starts at the start menu or the first crew window: a run that goes straight outside waits for it (up to 30 s) instead of reading an empty figure.
        if (drawn < 4 && InStage < 30.0)
            return;
        Step("wentOutside", new Dictionary<string, object?>
        {
            ["kind"] = _session.PrimaryKind.ToString(),
            ["persons"] = Persons(),
            ["vessels"] = _session.World.Vessels.Count,
            ["vesselsBefore"] = _vesselsBefore,
            ["aboardBefore"] = _aboardBefore,
            ["aboardNow"] = CrewAboardOfCraft(),
            ["figureNodesDrawn"] = drawn,
            ["figureClip"] = _vessel.CrewFigures.FirstOrDefault()?.CurrentClip,
            ["cameraMetres"] = Math.Round(_camera.Distance, 2),
            ["gapToHatchMetres"] = Math.Round(gapMetres, 3),
            ["hasAirlock"] = _hatch is not null,
            ["gapToPartBoxesMetres"] = double.IsNaN(_hatchGapAfterKey) ? null : Math.Round(_hatchGapAfterKey, 3),
            ["distanceToAirlockMetres"] = double.IsNaN(_hatchDistanceAfterKey) ? null : Math.Round(_hatchDistanceAfterKey, 3),
            ["airlockOutwardCosine"] = double.IsNaN(_hatchOutDotAfterKey) ? null : Math.Round(_hatchOutDotAfterKey, 3),
            ["panelNow"] = _hud.Crew?.HeaderText,
            ["drawnFacingVsSimDegrees"] = Math.Round(Mathf.RadToDeg(DrawnFacing().AngleTo(SimFacing())), 3),
            // Plan 575: the person's back is to the camera (heading along the view direction about their up) and their head is up on screen (off the ground: the camera's up).
            ["facingVsCameraHeadingDegrees"] = Math.Round(Mathf.RadToDeg(FlatAngle(DrawnFacing(), -_camera.GlobalBasis.Z, DrawnUp())), 3),
            ["drawnUpVsCameraUpDegrees"] = Math.Round(Mathf.RadToDeg(DrawnUp().AngleTo(_camera.GlobalBasis.Y)), 3),
        },
            _session.PrimaryKind == VesselKind.Eva && Persons() == 1 && _session.World.Vessels.Count == _vesselsBefore + 1 && CrewAboardOfCraft() == _aboardBefore - 1
            && drawn >= 4 && Math.Abs(_camera.Distance - CameraSwitchRules.EvaCameraMetres) < 1e-6
            && GapHeld(gapMetres));
        _hud.Crew?.Refresh();
        if (_switchYaw is not null && !_switchDone)
        {
            _switchDone = true;
            Go("swA");
            return;
        }
        ContinueAfterWent();
    }

    // Plan 741: PERIAPSIS_EVA_SWITCH_YAW=<degrees> turns the camera by that much, switches control to the craft and back to the person, and measures the person against the camera.
    private readonly double? _switchYaw = double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_EVA_SWITCH_YAW"), System.Globalization.CultureInfo.InvariantCulture, out var sy) ? sy : null;
    private bool _switchDone;
    private bool _yawSet;

    private void SwitchAlignStage()
    {
        switch (_stage)
        {
            case "swA":
                _camera.YawDegrees += _switchYaw!.Value; // the camera takes the turn this frame; the switch is made on the next, as a player would
                Go("swA2");
                break;
            case "swA2" when InStage > 0.6:
            {
                var craft = _session.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Kind == VesselKind.Craft).i;
                var refusal = _session.SwitchControlTo(craft);
                Step("switchToCraft", new Dictionary<string, object?> { ["refusal"] = refusal, ["kind"] = _session.PrimaryKind.ToString() }, refusal is null);
                // The person becomes a record only, like a stranded rescue target nobody has flown.
                _session.World.SetOnRails(_session.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Kind == VesselKind.Eva).i, true);
                Go("swB");
                break;
            }
            case "swB":
                _camera.YawDegrees += _switchYaw!.Value * 0.5;
                Go("swB2");
                break;
            case "swB2" when InStage > 0.6:
            {
                var person = _session.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Kind == VesselKind.Eva).i;
                var refusal = _session.SwitchControlTo(person);
                Go("swC");
                _swRefusal = refusal;
                break;
            }
            case "swC" when InStage > 0.2:
                Step("switchedToPerson", new Dictionary<string, object?>
                {
                    ["refusal"] = _swRefusal,
                    ["kind"] = _session.PrimaryKind.ToString(),
                    ["cameraYawDegrees"] = Math.Round(_camera.YawDegrees, 2),
                    ["facingVsCameraHeadingDegrees"] = Math.Round(Mathf.RadToDeg(FlatAngle(DrawnFacing(), -_camera.GlobalBasis.Z, DrawnUp())), 3),
                    ["drawnUpVsCameraUpDegrees"] = Math.Round(Mathf.RadToDeg(DrawnUp().AngleTo(_camera.GlobalBasis.Y)), 3),
                    ["simFacingVsCameraHeadingDegrees"] = Math.Round(Mathf.RadToDeg(FlatAngle(SimFacing(), -_camera.GlobalBasis.Z, DrawnUp())), 3),
                }, _swRefusal is null && _session.PrimaryKind == VesselKind.Eva
                    && Math.Abs(FlatAngle(DrawnFacing(), -_camera.GlobalBasis.Z, DrawnUp())) < 0.05);
                _saveShot(System.IO.Path.Combine(_outDir, "eva-switch.png"));
                ContinueAfterWent();
                break;
        }
    }

    private string? _swRefusal;

    private void ContinueAfterWent()
    {
        if (WarpScript)
        {
            Go("w_start");
            return;
        }
        if (_orbit)
        {
            Go("jetSettle");
        }
        else if (_site == "chute")
        {
            Go("chuteKey");
        }
        else if (_site == "hatch")
        {
            // The pod of a rocket on the pad is a long fall above the ground: only the hatch and the way back in are measured.
            OpenPersonWindow(); // plan 477: the person's own window, on the screen and photographed
            Go("hatchWait");
        }
        else if (Roof)
        {
            Go("roofLand"); // plan 1492
        }
        else
        {
            Go("land");
        }
    }

    private int CrewAboardOfCraft()
    {
        var total = 0;
        foreach (var v in _session.World.Vessels)
        {
            if (v.Kind == VesselKind.Craft && v.Crew is { } crew)
                total += crew.Values.Sum(n => n.Count);
        }
        return total;
    }

    private void BeginLadder()
    {
        var failed = _session.PlaceEvaNearLadder();
        if (failed is not null)
        {
            Step("ladder", new Dictionary<string, object?> { ["note"] = "no ladder to climb on this craft: " + failed, ["skipped"] = true }, true);
            Go("toBoard");
            return;
        }
        Go("grab");
    }

    private void BeginBoard()
    {
        // A person is put beside the pod again by the same rule going outside used, so the board key has a seat within reach.
        // Plan 2183: after letting go of the ladder the person still moves relative to the pod, and the board key is refused ("moving too fast relative to the
        // vessel") until they settle, so the ladder script waits for them to stand still before the press.
        // Plan 2304: the ground script also lets go of a ladder before it boards, and walks a different path now (the turn is in place), so it waits too.
        Go(_site == "hatch" ? "board" : "boardSettle");
    }

    private void AfterBoard()
    {
        Step("board", new Dictionary<string, object?>
        {
            ["kind"] = _session.PrimaryKind.ToString(),
            ["persons"] = Persons(),
            ["aboardNow"] = CrewAboard(_session),
            ["aboardBefore"] = _aboardBefore,
            ["cameraMetres"] = Math.Round(_camera.Distance, 2),
            ["message"] = _session.LastCrewEvent?.Message,
            ["viaPanelButton"] = _site == "hatch" ? _boardButtonFound : null,
            ["whyNot"] = _session.WhyCannotBoard(),
        }, _session.PrimaryKind == VesselKind.Craft && Persons() == 0 && CrewAboard(_session) == _aboardBefore && Math.Abs(_camera.Distance - CameraSwitchRules.CraftCameraMetres) < 1e-6);
        Go("end");
    }

    // ---- chute ----------------------------------------------------------------------------------------------------

    private readonly HashSet<string> _chutePhasesSeen = new();
    private double _maxRadius;
    private bool _shotSemi, _shotFull;
    private double _worstScaleError;
    private int _drawnFrames;
    private bool _everHiddenWhileOpen;

    /// <summary>
    /// The chute key was pressed (the person falls from the pod): while the chute is open the canopy must be drawn at the radius and height the shared rule gives for the
    /// deploy fraction it was drawn with, the rim plane the rule's riser above the person, along the radial up; the screenshots are taken in the semi-deployed and the
    /// fully deployed phase. Ends when the person is on the ground (the chute is cut there) or after 20 seconds.
    /// </summary>
    private void WatchChute()
    {
        var state = _session.EvaChuteState;
        if (state is { } s)
        {
            _chutePhasesSeen.Add(s.Phase.ToString());
            if (s.IsOpen)
            {
                if (_chute.Canopy is not { Visible: true })
                {
                    _everHiddenWhileOpen = true;
                }
                else
                {
                    _drawnFrames++;
                    var (radius, heightScale) = EvaChuteCanopyRules.Size(_chute.FractionDrawn);
                    _worstScaleError = Math.Max(_worstScaleError, Math.Max(Math.Abs(_chute.RadiusNow - radius), Math.Abs(_chute.HeightScaleNow - heightScale)));
                    _maxRadius = Math.Max(_maxRadius, _chute.RadiusNow);
                    var phaseNow = s.Phase;
                    if (!_shotSemi && phaseNow is Periapsis.Sim.Craft.ParachutePhase.SemiDeployed or Periapsis.Sim.Craft.ParachutePhase.SemiDeploying && s.DeployFraction > 0.5)
                    {
                        _shotSemi = true;
                        _saveShot(System.IO.Path.Combine(_outDir, "eva-chute-semi.png"));
                    }
                    if (!_shotFull && phaseNow is Periapsis.Sim.Craft.ParachutePhase.Deployed)
                    {
                        _shotFull = true;
                        _saveShot(System.IO.Path.Combine(_outDir, "eva-chute-full.png"));
                    }
                }
            }
        }
        if (_close && !_chuteFigureShot && state is { Phase: Periapsis.Sim.Craft.ParachutePhase.Deployed } && FigureClip() == CrewClipTable.ChuteIdle)
        {
            _chuteFigureShot = true;
            Step("figureChute", new Dictionary<string, object?> { ["clip"] = FigureClip(), ["clipTime"] = Math.Round(Figure()?.ClipTime ?? 0, 3) }, true);
            FigureShot("eva-fig-chute.png", 3.0);
        }
        if (_session.EvaOnGround || InStage > 20.0)
        {
            var riserOk = Math.Abs(_chute.RiserNow) < 1e-9 || Math.Abs(_chute.RiserNow - EvaChuteCanopyRules.RiserMetres) < 1e-6;
            Step("chute", new Dictionary<string, object?>
            {
                ["seconds"] = Math.Round(InStage, 2),
                ["phasesSeen"] = _chutePhasesSeen.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                ["framesCanopyDrawn"] = _drawnFrames,
                ["hiddenWhileOpen"] = _everHiddenWhileOpen,
                ["maxRadiusMetres"] = Math.Round(_maxRadius, 3),
                ["ruleFullRadiusMetres"] = EvaChuteCanopyRules.FullRadiusMetres,
                ["worstScaleErrorVsRule"] = _worstScaleError,
                ["canopyVisibleAtEnd"] = _chute.Canopy is { Visible: true },
                ["screenshotSemi"] = _shotSemi,
                ["screenshotFull"] = _shotFull,
            }, _drawnFrames > 0 && !_everHiddenWhileOpen && _worstScaleError < 1e-4 && _maxRadius > 0.35 * EvaChuteCanopyRules.FullRadiusMetres && riserOk && _shotSemi);
            Go("end");
        }
    }

    // ---- orbit ----------------------------------------------------------------------------------------------------

    private static readonly string[] JetKeys = { "back", "forward", "right", "up" };

    private void AfterJet()
    {
        if (_close && !_jetShot && _jetKey == "forward" && InStage >= 0.6)
        {
            _jetShot = true;
            Step("figureJetpack", new Dictionary<string, object?> { ["clip"] = FigureClip() }, FigureClip() == CrewClipTable.FloatJetpack);
            FigureShot("eva-fig-jetpack.png");
        }
        if (InStage < 1.0)
            return;
        var dv = PersonVelocity() - _velocityStart;
        var world = GodotFrames.Direction(dv);
        var axis = _jetKey switch
        {
            "forward" => DrawnFacing(),
            "back" => -DrawnFacing(),
            "right" => DrawnFacing().Cross(DrawnUp()), // the person's right hand (plan 358; the root's +X is their left)
            _ => DrawnUp(),
        };
        var along = world.Dot(axis);
        var magnitude = world.Length();
        Step("jet-" + _jetKey, new Dictionary<string, object?>
        {
            ["deltaV"] = Math.Round(magnitude, 3),
            ["alongDrawnAxis"] = Math.Round(along, 3),
        }, magnitude > 0.05 && along > 0.9 * magnitude);
        _jetIndex++;
        if (_jetIndex >= JetKeys.Length)
        {
            _saveShot(System.IO.Path.Combine(_outDir, "eva-orbit.png"));
            Go("pk_start"); // plan 358: the jetpack switch and the pack in use
            _kClips.Clear();
            return;
        }
        _jetKey = JetKeys[_jetIndex];
        _velocityStart = PersonVelocity();
        Go("jet");
    }

    /// <summary>The scenario's JSON object.</summary>
    public object Report()
    {
        PackFlagReport();
        var done = _stage == "done";
        if (!done)
            Failed = true;
        return new { site = _orbit ? "orbit" : _site, finished = done, stage = _stage, steps = _steps, pass = done && !Failed };
    }
}
