// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>controls</c> script of the <c>eva</c> scenario (plan 358; <c>-site pad -eva-script controls</c>, the Crater Crawler on the pad) and the <c>pk_*</c> stages that follow the jetpack keys in the
/// orbit script. Every key goes through <see cref="FlightInput"/>; the mouse is pushed events. On the ground: the jetpack starts off (R button dim); a jump (Space, one frame): the height against the
/// speed the shared rule gives, the jump and landing clips; a real right click on the person opens their menu (Plant flag enabled, Board, jetpack, ladder, parachute) and its Plant flag button plants a flag;
/// Q and E strafe along the drawn side axis (plan 362 swapped them with A and D, which turn); R switches the jetpack on (the RCS button lights, the pack clips play) and off again. In orbit: the pack starts on, R off and a held W changes nothing,
/// R on and W accelerates by the configured power, with a picture of the pack in use.
/// </summary>
public sealed partial class EvaCheck
{
    private double _kStartAltitude, _kPeak;
    private readonly HashSet<string> _kClips = new();
    private Vector3 _kStartLocal;
    private Vec3 _kVelocity0;
    private string _kPart = "";

    private bool Controls => _site == "controls";

    private bool RcsButtonFaded() => _hud.Readouts is { } r && r.RcsButton.Modulate.IsEqualApprox(Ui.UiTheme.DimModulate);

    private string PersonPartId() =>_session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;

    /// <summary>Keys of the controls and pack stages.</summary>
    private void ControlsKeys(ref FlightKeyState keys)
    {
        switch (_stage)
        {
            case "k_back":
                keys.EvaBack = true;
                break;
            case "k_jump" when InStage < 0.01:
                keys.EvaJump = true;
                break;
            case "k_strafeR":
                keys.EvaRight = true;
                break;
            case "k_strafeL":
                keys.EvaLeft = true;
                break;
            case "k_packOn" or "k_packOff" or "pk_off" or "pk_on" when InStage < 0.01:
                keys.ToggleJetpack = true;
                break;
            case "k_packWalk":
                keys.EvaForward = true;
                break;
            case "k_turnR" or "pk_turn":
                keys.EvaYawRight = true;
                break;
            case "pk_coastHold" or "pk_burn":
                keys.EvaForward = true;
                break;
            // Plan 395: Shift runs with the pack off; U lights the lamp.
            case "su_run":
                keys.EvaForward = true;
                keys.EvaUp = true;
                break;
            case "su_lampKey" when InStage < 0.01:
                keys.ToggleLamp = true;
                break;
        }
    }

    private void ControlsSample()
    {
        var fig = Figure();
        if (fig?.CurrentClip is { } clip)
            _kClips.Add(clip);
        switch (_stage)
        {
            case "k_back":
                // The person comes out facing the pod: walk backwards, away from it, so the camera sees them clear of the hull. Plan 2183: the jump is
                // made from further off: beside the hull the held-piece collision (ResolveHeldPieceCollisions) pushes the person back onto the ground.
                // Plan 2304: the walk stops at a distance, not a time: a turn in place no longer walks them back while it is made, so the same seconds
                // left them at a different place, and the pad's edge was under them (the jump fell and the jetpack check found them suspended).
                if (InStage >= 12.0 || (InStage >= 2.0 && PersonAgainstCraft().Magnitude >= 7.0))
                    Go("k_settle");
                break;
            case "k_settle":
                if (InStage >= 0.8)
                    Go("k_start");
                break;
            case "k_start":
                Step("jetpackStartsOff", new Dictionary<string, object?>
                {
                    ["rcsEnabled"] = _session.RcsEnabled,
                    ["rcsButtonFaded"] = RcsButtonFaded(),
                    ["clip"] = FigureClip(),
                }, !_session.RcsEnabled && RcsButtonFaded() && FigureClip() == CrewClipTable.Idle);
                _kStartAltitude = Altitude();
                _kPeak = _kStartAltitude;
                _kClips.Clear();
                Go("k_jump");
                break;
            case "k_jump":
                _kPeak = Math.Max(_kPeak, Altitude());
                if (InStage > 0.3 && _session.EvaOnGround)
                {
                    _kPeak = Math.Max(_kPeak, Altitude());
                    Go("k_jumpWait");
                }
                else if (InStage > 4.0)
                {
                    Step("jump", new Dictionary<string, object?> { ["error"] = "never landed", ["peak"] = _kPeak - _kStartAltitude }, false);
                    Go("end");
                }
                break;
            case "k_jumpWait":
                _kPeak = Math.Max(_kPeak, Altitude());
                if (InStage >= 0.8)
                {
                    _session.TryPrimaryPhys(out _, out var body);
                    var g = body.Mu / (Altitude() * Altitude());
                    var v = EvaMotion.JumpSpeedMetresPerSecond(EvaMotion.MassKg(_session.EvaPropellantUnits));
                    var expected = v * v / (2 * g);
                    var height = _kPeak - _kStartAltitude;
                    Step("jump", new Dictionary<string, object?>
                    {
                        ["peakMetres"] = Math.Round(height, 3),
                        ["expectedMetres"] = Math.Round(expected, 3),
                        ["gravity"] = Math.Round(g, 3),
                        ["clips"] = string.Join(",", _kClips),
                        ["groundedAgain"] = _session.EvaOnGround,
                    }, height > expected * 0.8 && height < expected * 1.2 && _kClips.Contains(CrewClipTable.JumpStillStart) && _kClips.Contains(CrewClipTable.JumpStillEnd) && _session.EvaOnGround);
                    // The camera goes behind the person, clear of the pod, so a click at them meets nothing else first.
                    var centre = _vessel.Root.GlobalPosition + DrawnUp() * 0.1f;
                    _camera.SetFreeView(centre - DrawnFacing() * 3.0f + DrawnUp() * 0.9f, centre, DrawnUp());
                    Go("k_rightClick");
                }
                break;
            case "k_rightClick":
                if (InStage >= 0.4)
                    RightClickPerson();
                break;
            case "k_menu":
                if (InStage >= 0.15)
                    PersonMenu();
                break;
            case "k_flag":
                if (FlagDialog?.Invoke() is { } menuDialog)
                {
                    // Plan 627: the menu's Plant flag opens the same naming dialog; OK keeps the default name.
                    menuDialog.OkButton.EmitSignal(BaseButton.SignalName.Pressed);
                    break;
                }
                if (InStage >= 0.4)
                {
                    Step("plantFromMenu", new Dictionary<string, object?>
                    {
                        ["flagVessels"] = Flags(),
                        ["flagNodesDrawn"] = _flags.Count,
                        ["clip"] = FigureClip(),
                        ["windowStillOpen"] = _hud.Windows?.Find(DemoFreePlaySession.PrimaryVesselIndex, _kPart) is not null,
                    }, Flags() == 1 && _flags.Count == 1);
                    _saveShot(System.IO.Path.Combine(_outDir, "eva-menu-flag.png"));
                    _hud.Windows?.CloseAll();
                    _camera.ClearFreeView();
                    Go("k_afterFlag");
                }
                break;
            case "k_afterFlag":
                // The plant clip is 7.46 s long and takes the figure while it plays: strafing starts after it.
                if (InStage >= 8.0)
                {
                    _kStartLocal = PersonLocal();
                    _kClips.Clear();
                    Go("k_strafeR");
                }
                break;
            case "k_strafeR":
                if (InStage >= 1.2)
                {
                    StrafeResult("E", 1.0f);
                    _kStartLocal = PersonLocal();
                    _kClips.Clear();
                    Go("k_strafeL");
                }
                break;
            case "k_strafeL":
                if (InStage >= 1.2)
                {
                    StrafeResult("Q", -1.0f);
                    _kFacing0 = DrawnFacing();
                    _kRight0 = DrawnFacing().Cross(DrawnUp());
                    _kStartLocal = PersonLocal();
                    Go("k_turnR");
                }
                break;
            case "k_turnR":
                // Plan 2304: D walks to the right of the camera's view on the ground (the person turns to the walk), it no longer turns them where they stand.
                if (InStage >= 3.0)
                {
                    CameraRightResult("ground");
                    Go("k_packOn");
                }
                break;
            case "k_packOn":
                if (InStage >= 1.4)
                {
                    Step("jetpackOnByR", new Dictionary<string, object?>
                    {
                        ["rcsEnabled"] = _session.RcsEnabled,
                        ["rcsButtonFaded"] = RcsButtonFaded(),
                        ["clips"] = string.Join(",", _kClips),
                        ["clip"] = FigureClip(),
                    }, _session.RcsEnabled && !RcsButtonFaded() && _kClips.Contains(CrewClipTable.OpenJetpack) && FigureClip() == CrewClipTable.JetpackPrefix + CrewClipTable.Idle);
                    _kClips.Clear();
                    Go("k_packWalk");
                }
                break;
            case "k_packWalk":
                if (InStage >= 1.2)
                {
                    Step("packWalk", new Dictionary<string, object?> { ["clip"] = FigureClip() }, FigureClip() == CrewClipTable.JetpackPrefix + CrewClipTable.Walk);
                    FigureShot("eva-pack-ground.png");
                    Go("k_packShot");
                }
                break;
            case "k_packShot":
                if (InStage >= 0.4)
                    Go("k_packOff");
                break;
            case "k_packOff":
                if (InStage >= 1.4)
                {
                    Step("jetpackOffByR", new Dictionary<string, object?>
                    {
                        ["rcsEnabled"] = _session.RcsEnabled,
                        ["rcsButtonFaded"] = RcsButtonFaded(),
                        ["clip"] = FigureClip(),
                    }, !_session.RcsEnabled && RcsButtonFaded() && FigureClip() == CrewClipTable.Idle);
                    Go("su_run");
                }
                break;

            // ---- plan 395: run, headlamp, helmet ----
            case "su_run":
                if (InStage >= 1.2)
                {
                    var speed = _session.CrewMotionOf(0).GroundSpeed;
                    var expected = EvaMotion.WalkSpeedMetresPerSecond * _session.EvaRunRatio;
                    Step("runWithShift", new Dictionary<string, object?>
                    {
                        ["groundSpeed"] = Math.Round(speed, 3),
                        ["expected"] = Math.Round(expected, 3),
                        ["clip"] = FigureClip(),
                    }, Math.Abs(speed - expected) < 0.2 && FigureClip() == CrewClipTable.Run);
                    Go("su_lampSet");
                }
                break;
            case "su_lampSet":
                if (InStage >= 0.8)
                {
                    // The roster entry's own colour (orange, as the saves store it) is what the lamp must shine in.
                    _session.World.Roster.Update(_session.EvaPerson!, m => m.WithPair("lightR", "1").WithPair("lightG", "0.5176").WithPair("lightB", "0"));
                    Go("su_lampKey");
                }
                break;
            case "su_lampKey":
                if (InStage >= 0.5)
                {
                    var light = Figure()?.LampLight;
                    Step("lampWithU", new Dictionary<string, object?>
                    {
                        ["lampOn"] = _session.EvaLampOn,
                        ["lightNode"] = light is not null,
                        ["colour"] = light is null ? "" : light.LightColor.ToHtml(false),
                    }, _session.EvaLampOn && light is not null && Math.Abs(light.LightColor.G - 0.5176f) < 0.01f && light.LightColor.R > 0.99f && light.LightColor.B < 0.01f);
                    FigureShot("eva-lamp.png");
                    Go("su_helmet");
                }
                break;
            case "su_helmet":
                if (InStage >= 0.3)
                {
                    var wasOn = Figure()?.HelmetShown == true;
                    var refusal = _session.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, PersonPartId(), DemoFreePlaySession.ActionEvaHelmet);
                    Step("helmetOffInAir", new Dictionary<string, object?> { ["wasShown"] = wasOn, ["refusal"] = refusal, ["rosterHelmetOn"] = _session.EvaHelmetOn }, wasOn && refusal is null && !_session.EvaHelmetOn);
                    Go("su_helmetShot");
                }
                break;
            case "su_helmetShot":
                if (InStage >= 0.5)
                {
                    Step("helmetHidden", new Dictionary<string, object?> { ["shown"] = Figure()?.HelmetShown, ["pieces"] = Figure() is { } f ? f.HelmetPieceCount : 0 }, Figure() is { HelmetShown: false, HelmetPieceCount: > 0 });
                    FigureShot("eva-helmet-off.png");
                    Go("su_helmetOn");
                }
                break;
            case "su_helmetOn":
                if (InStage >= 0.3)
                {
                    // Where the air gives out the helmet goes back on by itself: carried to no air, the next step puts it on.
                    _session.SetEvaAirOverride(0.0, null);
                    Go("su_helmetAuto");
                }
                break;
            case "su_helmetAuto":
                if (InStage >= 0.5)
                {
                    _session.ClearEvaAirOverride();
                    Step("helmetOnByItself", new Dictionary<string, object?> { ["rosterHelmetOn"] = _session.EvaHelmetOn, ["shown"] = Figure()?.HelmetShown }, _session.EvaHelmetOn && Figure()?.HelmetShown == true);
                    Go("end");
                }
                break;

            // ---- in orbit, after the jetpack keys ----
            case "pk_start":
                Step("packOnInSpace", new Dictionary<string, object?>
                {
                    ["rcsEnabled"] = _session.RcsEnabled,
                    ["rcsButtonFaded"] = RcsButtonFaded(),
                    ["propellant"] = Math.Round(_session.EvaPropellantUnits, 3),
                    ["clip"] = FigureClip(),
                }, _session.RcsEnabled && !RcsButtonFaded());
                Go("pk_off");
                break;
            case "pk_off":
                if (InStage >= 0.3)
                {
                    Step("packOffByR", new Dictionary<string, object?> { ["rcsEnabled"] = _session.RcsEnabled, ["rcsButtonFaded"] = RcsButtonFaded(), ["clip"] = FigureClip() }, !_session.RcsEnabled && RcsButtonFaded() && FigureClip() == CrewClipTable.Float);
                    _kVelocity0 = PersonVelocity();
                    Go("pk_coastHold");
                }
                break;
            case "pk_coastHold":
                if (InStage >= 1.0)
                {
                    var dv = (PersonVelocity() - _kVelocity0).Magnitude;
                    Step("packOffNoThrust", new Dictionary<string, object?> { ["deltaV"] = Math.Round(dv, 4), ["clip"] = FigureClip() }, dv < 0.02 && FigureClip() == CrewClipTable.Float);
                    Go("pk_on");
                }
                break;
            case "pk_on":
                if (InStage >= 0.3)
                {
                    Step("packOnByR", new Dictionary<string, object?> { ["rcsEnabled"] = _session.RcsEnabled, ["rcsButtonFaded"] = RcsButtonFaded() }, _session.RcsEnabled && !RcsButtonFaded());
                    _kVelocity0 = PersonVelocity();
                    Go("pk_burn");
                }
                break;
            case "pk_turn":
                if (InStage >= 0.5)
                {
                    TurnResult("flight");
                    Go("end");
                }
                break;
            case "pk_burn":
                if (!_kShot && InStage >= 0.6)
                {
                    _kShot = true;
                    FigureShot("eva-pack-flight.png");
                }
                if (InStage >= 1.2)
                {
                    var dv = (PersonVelocity() - _kVelocity0).Magnitude;
                    // Plan 605: the push ramps up from StartFraction to full over RampSeconds (plan 575), which costs RampSeconds * (1 - StartFraction) / 2 of full thrust.
                    var expected = EvaMotion.JetpackLinearPower * (InStage - EvaJetpackRamp.RampSeconds * (1.0 - EvaJetpackRamp.StartFraction) / 2.0);
                    Step("packBurn", new Dictionary<string, object?>
                    {
                        ["deltaV"] = Math.Round(dv, 3),
                        ["expectedAbout"] = Math.Round(expected, 3),
                        ["clip"] = FigureClip(),
                        ["propellant"] = Math.Round(_session.EvaPropellantUnits, 3),
                    }, dv > expected * 0.8 && dv < expected * 1.2 && FigureClip() == CrewClipTable.FloatJetpack);
                    _kFacing0 = DrawnFacing();
                    _kRight0 = DrawnFacing().Cross(DrawnUp());
                    Go("pk_turn");
                }
                break;
        }
    }

    private bool _kShot;
    private Vector3 _kFacing0, _kRight0;

    /// <summary>The right-turn key (D): the drawn facing turns toward the person's right hand as it was.</summary>
    private void TurnResult(string where)
    {
        var facing = DrawnFacing();
        var toward = facing.Dot(_kRight0);
        var angle = Mathf.RadToDeg(_kFacing0.AngleTo(facing));
        Step("turnRight-" + where, new Dictionary<string, object?> { ["turnedDegrees"] = Math.Round(angle, 1), ["towardOldRight"] = Math.Round(toward, 3) }, angle > 10.0 && toward > 0.1);
    }

    private void StrafeResult(string key, float sign)
    {
        var moved = PersonLocal() - _kStartLocal;
        var trueRightEarly = BodyLocalDirection(DrawnFacing().Cross(DrawnUp()));
        var along = moved.Dot(trueRightEarly) * sign;
        var facing = BodyLocalDirection(DrawnFacing());
        Step("strafe" + key, new Dictionary<string, object?>
        {
            ["metres"] = Math.Round(moved.Length(), 3),
            ["alongTrueRightTimesSign"] = Math.Round(along, 3),
            ["alongFacing"] = Math.Round(moved.Dot(facing), 3),
            ["clips"] = string.Join(",", _kClips),
        }, moved.Length() > 0.5 && along > 0.9 * moved.Length() && _kClips.Contains(sign > 0 ? CrewClipTable.SideRight : CrewClipTable.SideLeft));
    }

    /// <summary>A real right click (pushed mouse events) on a point of the drawn person where the part picker meets them.</summary>
    private void RightClickPerson()
    {
        _kPart = PersonPartId();
        var camera = _camera;
        var view = camera.GetViewport();
        Vector2? at = null;
        if (_picker is not null)
        {
            var bounds = new List<Vector3>();
            foreach (var mesh in _vessel.PickMeshes())
            {
                var box = mesh.GlobalTransform * mesh.GetAabb();
                for (var i = 0; i < 27; i++)
                    bounds.Add(box.Position + box.Size * new Vector3((i % 3) * 0.5f, (i / 3 % 3) * 0.5f, (i / 9) * 0.5f));
            }
            foreach (var point in bounds)
            {
                if (camera.IsPositionBehind(point))
                    continue;
                var screen = camera.UnprojectPosition(point);
                if (!view.GetVisibleRect().HasPoint(screen))
                    continue;
                if (_picker.PickAt(screen) is { } picked && picked.Id == _kPart)
                {
                    // Nothing of another vessel stands nearer along that ray.
                    var own = camera.ProjectRayOrigin(screen).DistanceTo(picked.Hit);
                    if (_picker.PickOtherAt(screen) is { } other && other.Distance < own)
                        continue;
                    at = screen;
                    break;
                }
            }
        }
        if (at is not { } position)
        {
            Step("rightClickPerson", new Dictionary<string, object?> { ["error"] = "no screen point picks the person", ["pickMeshes"] = _vessel.PickMeshes().Count() }, false);
            Go("end");
            return;
        }
        view.PushInput(new InputEventMouseMotion { Position = position, GlobalPosition = position });
        view.PushInput(new InputEventMouseButton { Position = position, GlobalPosition = position, ButtonIndex = MouseButton.Right, Pressed = true, ButtonMask = MouseButtonMask.Right });
        view.PushInput(new InputEventMouseButton { Position = position, GlobalPosition = position, ButtonIndex = MouseButton.Right, Pressed = false });
        Go("k_menu");
    }

    private void PersonMenu()
    {
        var window = _hud.Windows?.Find(DemoFreePlaySession.PrimaryVesselIndex, _kPart);
        var plant = window?.ButtonFor(DemoFreePlaySession.ActionEvaPlantFlag);
        var board = window?.ButtonIds.Contains("Board") == true || window?.ButtonIds.Contains("EvaLadder") == true; // plan 2167: neither is a menu entry
        var keysOnly = window?.ButtonIds.Contains("EvaToggleJetpack") == true || window?.ButtonIds.Contains("EvaLamp") == true; // plan 2176: jetpack and lamp are keys only
        Step("rightClickMenu", new Dictionary<string, object?>
        {
            ["windowOpen"] = window is not null,
            ["title"] = window?.Title,
            ["buttons"] = window is null ? "" : string.Join(",", window.ButtonIds),
            ["plantEnabled"] = plant is { Disabled: false },
            ["plantText"] = plant?.Text,
            ["boardOrLadderPresent"] = board,
            ["jetpackOrLampPresent"] = keysOnly,
            ["partInfoFound"] = _session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, _kPart) is not null,
            ["hoveredPart"] = _picker?.HoveredPartId,
            ["overUi"] = _picker?.OverUi(),
            ["windows"] = _hud.Windows?.Windows.Count,
        }, window is not null && plant is { Disabled: false } && !board && !keysOnly
            && window.ButtonIds.Contains(DemoFreePlaySession.ActionEvaChute));
        _saveShot(System.IO.Path.Combine(_outDir, "eva-menu.png"));
        plant?.EmitSignal(BaseButton.SignalName.Pressed);
        Go("k_flag");
    }
}
