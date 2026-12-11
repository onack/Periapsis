// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Data.Craft;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>camera</c> and <c>input</c> scenarios (plan 279), both over the boot flow with a new game, the way a player gets to a flight. Every event is a synthetic one pushed
/// through the viewport or the input singleton, so it takes the real input path (<see cref="Input.IsKeyPressed(Key)"/> polling for the flight keys, the GUI and the unhandled
/// input for the mouse).
/// <para><c>camera</c>: in the hub the camera must sit south-west of the flag pole (bearing 200 to 250 degrees from the flag) with the flag within 5 % of the screen centre; a
/// right-drag of 100 px across and 40 px down must turn the yaw by -0.5 rad and raise the pitch by 0.2 rad (to 0.01 degrees); motion after the release must change nothing.
/// Kerbal X is launched on the pad (bearing 180 from the craft (plan 330), the pad's), the drag is repeated; the flight is left for the hub and Aeris 4A launched on the runway: the camera
/// must look along the nose (angle between camera-to-craft and the nose under 30 degrees) and the drag is repeated.</para>
/// <para><c>input</c>: Kerbal X on the pad. T must flip the stability assist twice with the indicator following; R must flip the RCS twice with the indicator following; Escape must open
/// the pause menu (not the settings), the universal time must stand still for a second, the Settings button must open the settings with the flight still paused, and Escape
/// again (after closing the settings) must resume, with the universal time advancing again.</para>
/// Arguments: <c>-install</c>, <c>-saves</c>, <c>-content-settings</c> (all required, temp roots only), <c>-out</c>. Writes <c>harness-camera.json</c> / <c>harness-input.json</c> and
/// screenshots. Exit 1 on a failed check.
/// </summary>
public sealed partial class CameraInputCheck : Node, IBootFlowCheck
{
    public const string CameraScenario = "camera";
    public const string InputScenario = "input";
    public const string SwitchesScenario = "switches";
    /// <summary>Plan 2288: the input scenario's pad flight with the Vessel properties box open: the EVA key, Space, Tab and a click on a HUD button do nothing; Escape closes the box; the EVA key then works.</summary>
    public const string DialogScenario = "input-dialog";

    private const int SettleFrames = 6;
    private const double Timeout = 420.0;
    private const double FlightSettleSeconds = 4.0;
    private const string GameName = "Camera input harness game";
    private const double DragX = 100.0;
    private const double DragY = 40.0;

    private enum Step
    {
        HubStill,
        WaitMenu, WaitHub, HubMeasure, HubLow, HubLowMeasure, HubSweep, HubDrag, LaunchPad, PadMeasure, PadDrag, ToHub, LaunchRunway, RunwayMeasure, RunwayDrag,
        InputSettle, CheckT1, PressT2, CheckT2, PressR1, CheckR1, PressR2, CheckR2, ClickRcs, CheckClickRcs, ClickSas, CheckClickSas2, RunBeforeEsc, PressEsc, CheckPaused, WaitPaused, CheckSettings, CloseSettings,
        PressEsc2, CheckResumed, WaitResumed, Keys, Switches, Finished,
        // Plan 2288: the vessel rename box open on the pad; the flight keys, a click and Escape around it.
        DialogOpened, DialogFocusOut, DialogKeyDown, DialogKeyUp, DialogClicked, DialogCheckKeys, DialogEscape, DialogCheckClosed, DialogEvaDown, DialogEvaUp, DialogCheckEva,
    }

    /// <summary>Plan 2288: the keys pressed while the rename box is open (the EVA key, Space and Tab), in order; each is held for a few frames and must do nothing.</summary>
    private static readonly Key[] DialogKeys = { Key.O, Key.Space, Key.Tab };
    private int _dialogKey;
    private int _dialogVessels, _dialogStage, _dialogFocusIndex, _dialogFocusBody;
    private bool _dialogRcs;
    private Periapsis.Sim.World.VesselKind _dialogKind;

    /// <summary>Plan 2288: true for the <c>input-dialog</c> scenario.</summary>
    private bool IsDialog => _scenario == DialogScenario;

    private BootFlow _flow = null!;
    private string _scenario = CameraScenario;
    private string _outDir = "";
    private StartMenu? _menu;
    private Step _step = Step.WaitMenu;
    private int _frames;
    private double _seconds;
    private double _stepSeconds;
    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private double _ut0;
    private bool _wasAssist;
    private bool _wasRcs;

    public static CameraInputCheck? Create(BootFlow flow, string[] args, string scenario)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError($"-harness {scenario} needs -install <dir>, -saves <dir> and -content-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new CameraInputCheck { _flow = flow, _scenario = scenario.ToLowerInvariant(), _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir() };
        Directory.CreateDirectory(check._outDir);
        Directory.CreateDirectory(saves);
        ContentRootSettingsStore.Save(ContentRootSettings.WithInstall(install), settings);
        check._report["savesRoot"] = Path.GetFullPath(saves);
        check._report["contentSettingsFile"] = Path.GetFullPath(settings);
        return check;
    }

    public void OnScreen(Control screen)
    {
        if (screen is StartMenu menu && _step == Step.WaitMenu)
        {
            _menu = menu;
            _frames = 0;
        }
    }

    public override void _Process(double delta)
    {
        try
        {
            Tick(delta);
        }
        catch (Exception ex)
        {
            GD.PushError($"[Periapsis.Godot] {_scenario} scenario step {_step} failed: {ex}");
            Fail($"step {_step} threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool IsCamera => _scenario == CameraScenario;

    private void Tick(double delta)
    {
        _frames++;
        _seconds += delta;
        _stepSeconds += delta;
        var flight = _flow.Flight;
        if (_step != Step.Finished && _seconds > Timeout * 2)
        {
            Fail("the scenario timed out");
            return;
        }
        switch (_step)
        {
            case Step.WaitMenu when _menu is not null && _frames >= SettleFrames:
                _menu.CreateGame(GameName);
                Next(Step.WaitHub);
                break;
            case Step.WaitHub:
                if (flight is { HubActive: true, Site: { Done: true }, TerrainSettled: true } && flight.Hub is not null && _frames >= SettleFrames)
                    Next(IsCamera ? Step.HubMeasure : _scenario == SwitchesScenario ? Step.Switches : Step.InputSettle);
                else if (_stepSeconds > Timeout)
                    Fail("the hub did not come up in time");
                break;

            // ---- camera ----
            case Step.HubMeasure when _frames >= SettleFrames:
                HubMeasure(flight!);
                break;
            case Step.HubStill:
                HubStillSample(flight!);
                break;
            case Step.HubLow when _frames >= SettleFrames:
                Next(Step.HubLowMeasure);
                break;
            case Step.HubLowMeasure when _frames >= SettleFrames:
                HubLowMeasure(flight!);
                break;
            case Step.HubSweep:
                HubSweepSample(flight!);
                break;
            case Step.HubDrag:
                DragCheck(flight!, "hub");
                Shot("camera-hub-dragged.png");
                Launch(flight!, "Kerbal X", CraftFacility.Vab, SpawnSite.Pad);
                Next(Step.PadMeasure);
                break;
            case Step.PadMeasure when _stepSeconds >= FlightSettleSeconds:
                FlightMeasure(flight!, "pad");
                break;
            case Step.PadDrag:
                DragCheck(flight!, "pad");
                Shot("camera-pad-dragged.png");
                flight!.FlightHud!.RequestSpaceCentre();
                Next(Step.ToHub);
                break;
            case Step.ToHub when _frames >= 3:
                Check(flight!.HubActive, "Space Centre must return to the hub");
                Next(Step.LaunchRunway);
                break;
            case Step.LaunchRunway when _frames >= 3:
                Launch(flight!, "Aeris 4A", CraftFacility.Sph, SpawnSite.Runway);
                Next(Step.RunwayMeasure);
                break;
            case Step.RunwayMeasure when _stepSeconds >= FlightSettleSeconds:
                FlightMeasure(flight!, "runway");
                break;
            case Step.RunwayDrag:
                DragCheck(flight!, "runway");
                Shot("camera-runway-dragged.png");
                Finish();
                break;

            // ---- input ----
            case Step.InputSettle:
                if (_frames == 1)
                {
                    Launch(flight!, "Kerbal X", CraftFacility.Vab, SpawnSite.Pad);
                    _stepSeconds = 0;
                }
                else if (_stepSeconds >= FlightSettleSeconds)
                {
                    var session = flight!.Session!;
                    _report["padFlight"] = new Dictionary<string, object?> { ["landed"] = session.IsLanded, ["ut"] = session.UniversalTime, ["hubActive"] = flight.HubActive };
                    Check(!flight.HubActive && session.IsLanded, "Kerbal X must be in flight on the pad");
                    Shot("input-start.png");
                    if (IsDialog)
                    {
                        OpenVesselRename(flight);
                        Next(Step.DialogOpened);
                        break;
                    }
                    _wasAssist = session.StabilityAssistEnabled;
                    _report["assistAtStart"] = _wasAssist;
                    Press(Key.T);
                    Next(Step.CheckT1);
                }
                break;

            // ---- dialog: a naming box holds the keyboard (plan 2288) ----
            case Step.DialogOpened when _frames >= 4:
                DialogOpenedCheck(flight!);
                break;
            case Step.DialogFocusOut when _frames >= 3:
                DialogFocusOutCheck(flight!);
                break;
            case Step.DialogKeyDown when _frames >= 3:
                Press(DialogKeys[_dialogKey]);
                Next(Step.DialogKeyUp);
                break;
            case Step.DialogKeyUp when _frames >= 5:
                Release(DialogKeys[_dialogKey]);
                _dialogKey++;
                Next(_dialogKey < DialogKeys.Length ? Step.DialogKeyDown : Step.DialogClicked);
                break;
            case Step.DialogClicked when _frames >= 3:
                // The RCS button is under the dialog's dim layer: a click there must not reach it.
                FlowCheckInput.Click(flight!.GetViewport(), flight.FlightHud!.Readouts!.RcsButton.GetGlobalRect().GetCenter());
                Next(Step.DialogCheckKeys);
                break;
            case Step.DialogCheckKeys when _frames >= 4:
                DialogKeysCheck(flight!);
                break;
            case Step.DialogEscape:
                Press(Key.Escape);
                Release(Key.Escape);
                Next(Step.DialogCheckClosed);
                break;
            case Step.DialogCheckClosed when _frames >= 4:
                DialogClosedCheck(flight!);
                break;
            case Step.DialogEvaDown when _frames >= 3:
                Press(Key.O);
                Next(Step.DialogEvaUp);
                break;
            case Step.DialogEvaUp when _frames >= 5:
                Release(Key.O);
                Next(Step.DialogCheckEva);
                break;
            case Step.DialogCheckEva when _frames >= 6:
                DialogEvaCheck(flight!);
                break;
            case Step.CheckT1 when _frames >= 4:
                Release(Key.T);
                CheckToggle("T", flight!.Session!.StabilityAssistEnabled, !_wasAssist, "stability assist", flight.FlightHud!.Readouts!.HoldButton(StabilityHoldMode.Current));
                Shot("input-sas-after-t.png");
                Next(Step.PressT2);
                break;
            case Step.PressT2 when _frames >= 3:
                Press(Key.T);
                Next(Step.CheckT2);
                break;
            case Step.CheckT2 when _frames >= 4:
                Release(Key.T);
                CheckToggle("T again", flight!.Session!.StabilityAssistEnabled, _wasAssist, "stability assist", flight.FlightHud!.Readouts!.HoldButton(StabilityHoldMode.Current));
                _wasRcs = flight.Session.RcsEnabled;
                _report["rcsAtStart"] = _wasRcs;
                Next(Step.PressR1);
                break;
            case Step.PressR1 when _frames >= 3:
                Press(Key.R);
                Next(Step.CheckR1);
                break;
            case Step.CheckR1 when _frames >= 4:
                Release(Key.R);
                CheckToggle("R", flight!.Session!.RcsEnabled, !_wasRcs, "RCS", flight.FlightHud!.Readouts!.RcsButton);
                Shot("input-rcs-after-r.png");
                Next(Step.PressR2);
                break;
            case Step.PressR2 when _frames >= 3:
                Press(Key.R);
                Next(Step.CheckR2);
                break;
            case Step.CheckR2 when _frames >= 4:
                Release(Key.R);
                CheckToggle("R again", flight!.Session!.RcsEnabled, _wasRcs, "RCS", flight.FlightHud!.Readouts!.RcsButton);
                Next(Step.ClickRcs);
                break;
            // Plan 327: the RCS button next to SAS and the SAS button are switches too (a click does what the key does).
            case Step.ClickRcs when _frames >= 3:
                flight!.FlightHud!.Readouts!.RcsButton.EmitSignal(BaseButton.SignalName.Pressed);
                Next(Step.CheckClickRcs);
                break;
            case Step.CheckClickRcs when _frames >= 4:
                CheckToggle("RCS button", flight!.Session!.RcsEnabled, !_wasRcs, "RCS", flight.FlightHud!.Readouts!.RcsButton);
                Shot("input-rcs-button-on.png");
                flight.FlightHud.Readouts.RcsButton.EmitSignal(BaseButton.SignalName.Pressed);
                flight.FlightHud.Readouts.HoldButton(StabilityHoldMode.Current).EmitSignal(BaseButton.SignalName.Pressed);
                Next(Step.ClickSas);
                break;
            case Step.ClickSas when _frames >= 4:
                CheckToggle("RCS button again", flight!.Session!.RcsEnabled, _wasRcs, "RCS", flight.FlightHud!.Readouts!.RcsButton);
                CheckToggle("SAS button", flight.Session.StabilityAssistEnabled, !_wasAssist, "stability assist", flight.FlightHud.Readouts.HoldButton(StabilityHoldMode.Current));
                Shot("input-sas-button-off.png");
                flight.FlightHud.Readouts.HoldButton(StabilityHoldMode.Current).EmitSignal(BaseButton.SignalName.Pressed);
                Next(Step.CheckClickSas2);
                break;
            case Step.CheckClickSas2 when _frames >= 4:
                CheckToggle("SAS button again", flight!.Session!.StabilityAssistEnabled, _wasAssist, "stability assist", flight.FlightHud!.Readouts!.HoldButton(StabilityHoldMode.Current));
                _ut0 = flight.Session.UniversalTime;
                Next(Step.RunBeforeEsc);
                break;
            case Step.RunBeforeEsc when _stepSeconds >= 1.0:
                {
                    var advanced = flight!.Session!.UniversalTime - _ut0;
                    _report["utAdvancedBeforeEscape"] = advanced;
                    Check(advanced > 0.5, $"the universal time must advance while flying, advanced {advanced:F3} s in 1 s");
                    Next(Step.PressEsc);
                    break;
                }
            case Step.PressEsc:
                Press(Key.Escape);
                Release(Key.Escape);
                Next(Step.CheckPaused);
                break;
            case Step.CheckPaused when _frames >= 3:
                _report["pausedAfterEscape"] = flight!.Paused;
                _report["settingsOpenAfterEscape"] = flight.OpenSettingsWindow is not null;
                Check(flight.Paused && flight.OpenPauseMenuWindow is not null, "Escape in flight must open the pause menu");
                Check(flight.OpenSettingsWindow is null, "Escape in flight must not open the settings");
                _ut0 = flight.Session!.UniversalTime;
                Shot("input-paused.png");
                Next(Step.WaitPaused);
                break;
            case Step.WaitPaused when _stepSeconds >= 1.0:
                {
                    var moved = flight!.Session!.UniversalTime - _ut0;
                    _report["utAdvancedWhilePaused"] = moved;
                    Check(Math.Abs(moved) < 1e-9, $"the universal time must stand still while paused, moved {moved:F6} s");
                    flight.OpenPauseMenuWindow?.SettingsButton.EmitSignal(BaseButton.SignalName.Pressed);
                    Next(Step.CheckSettings);
                    break;
                }
            case Step.CheckSettings when _frames >= 4:
                _report["settingsFromPause"] = flight!.OpenSettingsWindow is not null;
                _report["pausedWithSettings"] = flight.Paused;
                Check(flight.OpenSettingsWindow is not null, "the pause menu's Settings button must open the settings");
                Check(flight.Paused, "the flight must stay paused while the settings are open over the pause menu");
                Shot("input-pause-settings.png");
                flight.CloseSettings();
                Next(Step.CloseSettings);
                break;
            case Step.CloseSettings when _frames >= 3:
                Check(flight!.Paused, "closing the settings must leave the pause menu open");
                Next(Step.PressEsc2);
                break;
            case Step.PressEsc2:
                _ut0 = flight!.Session!.UniversalTime;
                Press(Key.Escape);
                Release(Key.Escape);
                Next(Step.CheckResumed);
                break;
            case Step.CheckResumed when _frames >= 3:
                _report["pausedAfterSecondEscape"] = flight!.Paused;
                Check(!flight.Paused, "Escape again must resume the flight");
                Next(Step.WaitResumed);
                break;
            case Step.Switches:
                SwitchesTick(flight!);
                break;
            case Step.Keys:
                KeysTick(flight!, delta);
                break;
            case Step.WaitResumed when _stepSeconds >= 1.0:
                {
                    var advanced = flight!.Session!.UniversalTime - _ut0;
                    _report["utAdvancedAfterResume"] = advanced;
                    Check(advanced > 0.5, $"the universal time must advance again after resuming, advanced {advanced:F3} s");
                    Shot("input-resumed.png");
                    BuildKeyScript(flight);
                    Next(Step.Keys);
                    break;
                }
        }
    }

    // ---- dialog steps (plan 2288) -------------------------------------------------------------------------------------------------

    /// <summary>Opens the Vessel properties box the way the Rename vessel button does (the first command part's action).</summary>
    private void OpenVesselRename(Boot flight)
    {
        var session = flight.Session!;
        var pid = session.World.Vessels[0].AssemblyParts!.Select(p => p.PartInstanceId).FirstOrDefault(id => session.GetAvailableActions(0, id).Any(a => a.ActionId == DemoFreePlaySession.ActionRenameVessel));
        Check(pid is not null, "a command part must offer Rename vessel");
        if (pid is not null)
            Check(session.ExecuteAction(0, pid, DemoFreePlaySession.ActionRenameVessel) is null, "Rename vessel must open the box");
    }

    /// <summary>The box is open; the flight's state before the keys is recorded, and the first key goes down.</summary>
    private void DialogOpenedCheck(Boot flight)
    {
        var session = flight.Session!;
        Check(flight.RenameVesselDialog is not null, "the Vessel properties box must be open before the keys");
        _dialogVessels = session.World.Vessels.Count;
        _dialogStage = session.CurrentStage;
        _dialogFocusIndex = flight.FlightKeys!.FocusIndex;
        _dialogFocusBody = flight.FlightKeys.FocusBodyId;
        _dialogRcs = session.RcsEnabled;
        _dialogKind = session.PrimaryKind;
        _report["dialogBefore"] = new Dictionary<string, object?> { ["kind"] = _dialogKind.ToString(), ["vessels"] = _dialogVessels, ["stage"] = _dialogStage, ["rcs"] = _dialogRcs };
        Shot("dialog-open.png");
        // The name box holds the keyboard focus when it opens, and KeyBindings ignores keys while a text field has focus (plan 762): the flight's keys only
        // reach the gate once the focus has left the field (as when a player Tabs or clicks away from it). A click on the dim layer does not release it
        // (measured), so the scenario releases the focus directly.
        flight.GetViewport().GuiReleaseFocus();
        Next(Step.DialogFocusOut);
    }

    /// <summary>After the background click: the focus owner is recorded, and the keys come next.</summary>
    private void DialogFocusOutCheck(Boot flight)
    {
        var owner = flight.GetViewport().GuiGetFocusOwner();
        _report["focusOwnerBeforeKeys"] = owner is null ? "none" : owner.GetType().Name + ":" + owner.Name;
        Check(owner is not LineEdit, "the background click must take the keyboard focus out of the name box, or the keys would not test the flight's gate");
        _dialogKey = 0;
        Next(Step.DialogKeyDown);
    }

    /// <summary>The EVA key, Space and Tab with the box open, and the click: the flight must not have moved.</summary>
    private void DialogKeysCheck(Boot flight)
    {
        var session = flight.Session!;
        var kind = session.PrimaryKind;
        var vessels = session.World.Vessels.Count;
        var stage = session.CurrentStage;
        var rcs = session.RcsEnabled;
        var focusIndex = flight.FlightKeys!.FocusIndex;
        var focusBody = flight.FlightKeys.FocusBodyId;
        _report["dialogAfterKeys"] = new Dictionary<string, object?>
        {
            ["kind"] = kind.ToString(), ["vessels"] = vessels, ["stage"] = stage, ["rcs"] = rcs, ["focusIndex"] = focusIndex, ["focusBody"] = focusBody,
            ["paused"] = flight.Paused, ["boxOpen"] = flight.RenameVesselDialog is not null,
        };
        Shot("dialog-keys-ignored.png");
        Check(flight.RenameVesselDialog is not null, "the keys must not close the Vessel properties box");
        Check(kind == _dialogKind, "the EVA key must not take a person outside while the box is open");
        Check(vessels == _dialogVessels, "the EVA key must not add a vessel while the box is open");
        Check(stage == _dialogStage, "Space must not stage while the box is open");
        Check(rcs == _dialogRcs, "a click on the RCS button under the box must not toggle RCS");
        Check(focusIndex == _dialogFocusIndex && focusBody == _dialogFocusBody, "Tab must not move the camera focus while the box is open");
        Check(!flight.Paused, "the box must not pause the flight");
        Next(Step.DialogEscape);
    }

    /// <summary>Escape closes the box, and it does not open the pause menu on the way.</summary>
    private void DialogClosedCheck(Boot flight)
    {
        _report["pausedAfterDialogEscape"] = flight.Paused;
        Check(flight.RenameVesselDialog is null, "Escape must close the Vessel properties box");
        Check(!flight.Paused && flight.OpenPauseMenuWindow is null, "Escape on the box must not open the pause menu");
        Shot("dialog-closed.png");
        Next(Step.DialogEvaDown);
    }

    /// <summary>With the box closed the EVA key works again: a person is outside.</summary>
    private void DialogEvaCheck(Boot flight)
    {
        var kind = flight.Session!.PrimaryKind;
        _report["kindAfterClose"] = kind.ToString();
        Check(kind == Periapsis.Sim.World.VesselKind.Eva, "with the box closed the EVA key must take a person outside");
        Shot("dialog-eva.png");
        Finish();
    }

    // ---- camera steps ------------------------------------------------------------------------------------------------------------

    /// <summary>Surface north and east at a site's up, as the scene takes them: the sim pole (Godot +Y) projected on the tangent plane, east = north x up.</summary>
    private static (Vector3 North, Vector3 East) NorthEast(Vector3 up)
    {
        up = up.Normalized();
        var north = (Vector3.Up - up * Vector3.Up.Dot(up)).Normalized();
        return (north, north.Cross(up).Normalized());
    }

    private static double BearingOf(Vector3 offset, Vector3 up)
    {
        var (north, east) = NorthEast(up);
        var degrees = Math.Atan2(offset.Dot(east), offset.Dot(north)) * 180.0 / Math.PI;
        return CameraFramingRules.Wrap(degrees);
    }

    private void HubMeasure(Boot flight)
    {
        var camera = flight.FlightCamera!;
        if (flight.Hub!.FlagCentre is not { } flag)
        {
            Fail("the flag pole must be built and drawn");
            return;
        }
        var offset = camera.GlobalPosition - flag;
        var bearing = BearingOf(offset, camera.Up);
        var screen = camera.UnprojectPosition(flag);
        var size = flight.GetViewport().GetVisibleRect().Size;
        var dx = Math.Abs(screen.X - size.X * 0.5f) / size.X;
        var dy = Math.Abs(screen.Y - size.Y * 0.5f) / size.Y;
        _report["hubBearingFromFlagDegrees"] = bearing;
        _report["hubFlagScreenPoint"] = new[] { screen.X, screen.Y };
        _report["hubFlagOffCentreFractionX"] = dx;
        _report["hubFlagOffCentreFractionY"] = dy;
        _report["hubCameraDistanceFromFlagMetres"] = offset.Length();
        _report["hubFlagBehindCamera"] = camera.IsPositionBehind(flag);
        Check(bearing is >= 200.0 and <= 250.0, $"the hub camera's bearing from the flag must be 200-250 degrees, got {bearing:F1}");
        Check(!camera.IsPositionBehind(flag) && dx <= 0.05 && dy <= 0.05, $"the flag must be within 5 % of the screen centre, off by {dx:P1} x {dy:P1}");
        Shot("camera-hub.png");
        _pitchBeforeLow = camera.PitchDegrees;
        _stillOffset0 = flag - camera.GlobalPosition;
        _stillWorst = 0.0;
        Next(Step.HubStill);
    }

    private double _pitchBeforeLow;
    private Vector3 _stillOffset0;
    private double _stillWorst;

    /// <summary>
    /// Plan 409: the camera orbits the flag pole's centre, and the flag's cloth and bones wave (plan 398): for 10 s the point the camera looks at, relative to the camera, must not move (the target is a
    /// point worked out once, not the box of the animated meshes).
    /// </summary>
    private void HubStillSample(Boot flight)
    {
        if (flight.Hub!.FlagCentre is not { } flag)
            return;
        _stillWorst = Math.Max(_stillWorst, (flag - flight.FlightCamera!.GlobalPosition - _stillOffset0).Length());
        if (_stepSeconds < 10.0)
            return;
        _report["hubTargetWorstDriftMetres"] = _stillWorst;
        Check(_stillWorst < 0.02, $"the hub camera's target must stay still while the flag waves, it drifted {_stillWorst:F4} m in 10 s");
        StartLowTilt(flight);
    }

    private void StartLowTilt(Boot flight)
    {
        // Plan 333: tilt the orbit so it would put the camera under the ground; the clearance rule must keep it above the terrain.
        flight.FlightCamera!.PitchDegrees = -25.0;
        Next(Step.HubLow);
    }

    private void HubLowMeasure(Boot flight)
    {
        var camera = flight.FlightCamera!;
        var rule = flight.CameraCollisionRule;
        var height = rule?.HeightAboveGround(camera.GlobalPosition);
        _report["hubLowCameraHeightAboveGroundMetres"] = height;
        _report["hubLowCameraMovedMetres"] = rule?.LastMovedMetres;
        _report["hubLowPitchDegrees"] = camera.PitchDegrees;
        Check(height is >= 0.9, $"a camera tilted under the ground must stay above it, height {height:F2} m");
        Shot("camera-hub-low.png");
        camera.PitchDegrees = _pitchBeforeLow;
        StartSweep(flight);
    }

    // ---- plan 1671: orbiting behind the buildings ----

    private const double SweepYawStepDegrees = 1.0;
    private const double SweepDistanceMetres = 600.0;
    private const double SweepPitchDegrees = 4.0;
    private int _sweepFrame;
    private Vector3? _sweepPrevious;
    private double _sweepWorstJump;
    private double _sweepWorstExcess;
    private int _sweepBlocked;
    private int _sweepMoved;
    private double _distanceBeforeSweep;

    private void StartSweep(Boot flight)
    {
        var camera = flight.FlightCamera!;
        _distanceBeforeSweep = camera.Distance;
        camera.Distance = SweepDistanceMetres;
        camera.PitchDegrees = SweepPitchDegrees;
        _sweepFrame = 0;
        _sweepPrevious = null;
        Next(Step.HubSweep);
    }

    /// <summary>
    /// Plan 1671 (owner): a full turn of the hub camera, low and far, one degree a frame, so the buildings pass between the camera and the flag. The camera must move
    /// only as far as the turn carries it (the arc of one degree, 10.5 m at 600 m): a building on the line of sight never pulls it in.
    /// </summary>
    private void HubSweepSample(Boot flight)
    {
        var camera = flight.FlightCamera!;
        var rule = flight.CameraCollisionRule;
        var position = camera.GlobalPosition;
        if (_sweepFrame >= 3 && _sweepPrevious is { } previous)
        {
            var jump = (position - previous).Length();
            var arc = SweepDistanceMetres * SweepYawStepDegrees * Math.PI / 180.0;
            _sweepWorstJump = Math.Max(_sweepWorstJump, jump);
            _sweepWorstExcess = Math.Max(_sweepWorstExcess, jump - arc);
            if (flight.Hub?.FlagCentre is { } flag && rule?.LineOfSightBlocked(flag, position) == true)
                _sweepBlocked++;
            if (rule?.LastMovedMetres > 1.0)
                _sweepMoved++;
        }
        _sweepPrevious = position;
        _sweepFrame++;
        if (_sweepFrame == 180)
            Shot("camera-hub-sweep.png");
        if (_sweepFrame < 3 + (int)(360.0 / SweepYawStepDegrees))
        {
            if (_sweepFrame >= 2)
                camera.YawDegrees += SweepYawStepDegrees;
            return;
        }
        var arcMetres = SweepDistanceMetres * SweepYawStepDegrees * Math.PI / 180.0;
        _report["hubSweepFrames"] = _sweepFrame - 3;
        _report["hubSweepArcPerFrameMetres"] = arcMetres;
        _report["hubSweepWorstJumpMetres"] = _sweepWorstJump;
        _report["hubSweepWorstExcessOverArcMetres"] = _sweepWorstExcess;
        _report["hubSweepFramesLineOfSightBlocked"] = _sweepBlocked;
        _report["hubSweepFramesCameraMoved"] = _sweepMoved;
        Check(_sweepBlocked > 0, "the sweep must pass behind a building (no frame had a building between the camera and the flag)");
        Check(_sweepWorstExcess < 1.0, $"the hub camera must not jump while a building is in the way: worst frame moved {_sweepWorstJump:F2} m for an arc of {arcMetres:F2} m");
        camera.Distance = _distanceBeforeSweep;
        camera.PitchDegrees = _pitchBeforeLow;
        Next(Step.HubDrag);
    }

    /// <summary>
    /// A right drag of (<see cref="DragX"/>, <see cref="DragY"/>) px as events (move, press, move with the relative motion, release), then more motion with no button, which must
    /// change nothing.
    /// </summary>
    private void DragCheck(Boot flight, string where)
    {
        var camera = flight.FlightCamera!;
        var view = flight.GetViewport();
        // Plan 1674: the drag starts on open sky above the centre. 120 px below it is where the navball's mode chip sits at the default window size (plan 1515 made the chip clickable,
        // so it takes the press and the drag read 0). Any HUD control under the start point is a harness fault, reported and failed, not a camera fault.
        var at = view.GetVisibleRect().Size * 0.5f - new Vector2(0, 120);
        var blockers = Stoppers(flight.GetTree().Root, at).ToList();
        _report[where + "DragStartBlockers"] = blockers;
        Check(blockers.Count == 0, $"{where}: the drag start point must be free of HUD controls, found {string.Join(" | ", blockers)}");
        var yaw0 = camera.YawDegrees;
        var pitch0 = camera.PitchDegrees;
        view.PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        view.PushInput(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Right, Pressed = true, ButtonMask = MouseButtonMask.Right });
        var to = at + new Vector2((float)DragX, (float)DragY);
        view.PushInput(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = new Vector2((float)DragX, (float)DragY), ButtonMask = MouseButtonMask.Right });
        view.PushInput(new InputEventMouseButton { Position = to, GlobalPosition = to, ButtonIndex = MouseButton.Right, Pressed = false });
        var yaw1 = camera.YawDegrees;
        var pitch1 = camera.PitchDegrees;
        // After the release, motion with no button must not turn it.
        var later = to + new Vector2(60, 60);
        view.PushInput(new InputEventMouseMotion { Position = later, GlobalPosition = later, Relative = new Vector2(60, 60) });
        var yaw2 = camera.YawDegrees;
        var pitch2 = camera.PitchDegrees;

        var expectedYaw = CameraFramingRules.YawAfterDrag(0, DragX) * 180.0 / Math.PI;
        var expectedPitch = CameraFramingRules.PitchAfterDrag(0, DragY) * 180.0 / Math.PI;
        var dYaw = yaw1 - yaw0;
        var dPitch = pitch1 - pitch0;
        _report[where + "DragYawDegrees"] = dYaw;
        _report[where + "DragExpectedYawDegrees"] = expectedYaw;
        _report[where + "DragPitchDegrees"] = dPitch;
        _report[where + "DragExpectedPitchDegrees"] = expectedPitch;
        _report[where + "MotionAfterReleaseYawDegrees"] = yaw2 - yaw1;
        Check(Math.Abs(dYaw - expectedYaw) < 0.01, $"{where}: a right-drag of {DragX} px must turn the yaw by {expectedYaw:F3} degrees, got {dYaw:F3}");
        Check(Math.Abs(dPitch - expectedPitch) < 0.01, $"{where}: a right-drag of {DragY} px must tilt the pitch by {expectedPitch:F3} degrees, got {dPitch:F3}");
        Check(Math.Abs(yaw2 - yaw1) < 1e-9 && Math.Abs(pitch2 - pitch1) < 1e-9, $"{where}: motion after the release must not move the camera");
    }

    /// <summary>Every visible control that would take a mouse press at <paramref name="at"/> (its class, its parent's, its rectangle and its labels' text).</summary>
    private static IEnumerable<string> Stoppers(Node node, Vector2 at)
    {
        if (node is Control { } c && c.IsVisibleInTree() && c.MouseFilter != Control.MouseFilterEnum.Ignore && c.GetGlobalRect().HasPoint(at))
            yield return $"{c.GetParent()?.GetType().Name}/{c.GetType().Name} {c.MouseFilter} {c.GetGlobalRect()} '{string.Join(",", c.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text))}'";
        foreach (var child in node.GetChildren())
            foreach (var s in Stoppers(child, at))
                yield return s;
    }

    private void Launch(Boot flight, string craft, CraftFacility facility, SpawnSite site)
    {
        var entry = flight.CraftFor(facility).FirstOrDefault(e => string.Equals(e.Name, craft, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            Fail($"'{craft}' is not in the craft list");
            return;
        }
        flight.LaunchCraft(entry, site);
    }

    private void FlightMeasure(Boot flight, string where)
    {
        var session = flight.Session!;
        var camera = flight.FlightCamera!;
        var hud = session.BuildFlightHudSnapshot();
        // The craft is the scene origin; the camera's offset from it gives the bearing.
        var offset = camera.GlobalPosition;
        var bearing = BearingOf(offset, camera.Up);
        _report[where + "Launched"] = new Dictionary<string, object?>
        {
            ["landed"] = session.IsLanded, ["launchSite"] = session.PrimaryLaunchSite, ["hudHeadingDegrees"] = hud?.HeadingDegrees, ["hudPitchDegrees"] = hud?.PitchDegrees,
        };
        _report[where + "CameraBearingFromCraftDegrees"] = bearing;
        _report[where + "UpVectors"] = new Dictionary<string, object?>
        {
            ["cameraUp"] = new[] { camera.Up.X, camera.Up.Y, camera.Up.Z }, ["radialUp"] = new[] { flight.RadialUp.X, flight.RadialUp.Y, flight.RadialUp.Z },
            ["siteUp"] = new[] { flight.SiteUpDirection.X, flight.SiteUpDirection.Y, flight.SiteUpDirection.Z },
            ["cameraUpVsRadialDegrees"] = Math.Acos(Math.Clamp(camera.Up.Normalized().Dot(flight.RadialUp.Normalized()), -1, 1)) * 180 / Math.PI,
            ["cameraUpVsSiteDegrees"] = Math.Acos(Math.Clamp(camera.Up.Normalized().Dot(flight.SiteUpDirection.Normalized()), -1, 1)) * 180 / Math.PI,
        };
        _report[where + "CameraDistanceMetres"] = offset.Length();
        // Plan 1674: the Kerbal X launched first is still on the pad when the Aeris 4A is launched on the runway (a launch clears only its own site), so the runway has two vessels.
        var expectedVessels = where == "runway" ? 2 : 1;
        _report[where + "VesselCount"] = session.VesselCount;
        Check(!flight.HubActive && session.VesselCount == expectedVessels && session.IsLanded, $"{where}: the craft must stand landed in flight with {expectedVessels} vessel(s), got {session.VesselCount}, landed {session.IsLanded}");
        if (where == "runway")
        {
            // The nose in the Godot world: the control frame's +Z is the pilot's nose (docs/23), and the attitude is inertial like the scene's axes.
            var nose = GodotFrames.Direction(session.ControlAttitude.Rotate(Vec3.UnitZ)).Normalized();
            var toCraft = (-offset).Normalized();
            var angle = Math.Acos(Math.Clamp(toCraft.Dot(nose), -1.0, 1.0)) * 180.0 / Math.PI;
            _report["runwayNoseWorld"] = new[] { nose.X, nose.Y, nose.Z };
            _report["runwayAngleCameraToCraftVsNoseDegrees"] = angle;
            Check(angle < 30.0, $"the runway camera must look along the nose (under 30 degrees), got {angle:F1}");
        }
        else
        {
            Check(CameraFramingRules.BearingDifferenceDegrees(bearing, CameraFramingRules.PadBearingDegrees) < 1.0, $"the pad camera must start at bearing {CameraFramingRules.PadBearingDegrees}, got {bearing:F1}");
        }
        Shot($"camera-{where}.png");
        Next(where == "runway" ? Step.RunwayDrag : Step.PadDrag);
    }

    // ---- input and bookkeeping -----------------------------------------------------------------------------------------------------

    /// <summary>Plan 327: the SAS and RCS switches are the two buttons at the top of the hold-mode column (the status panel's SAS/RCS rows are gone): lit while on, faded while off.</summary>
    private void CheckToggle(string key, bool now, bool expected, string what, Button button)
    {
        var faded = button.Modulate.IsEqualApprox(UiTheme.DimModulate);
        _report[$"{key}Result"] = new Dictionary<string, object?> { ["state"] = now, ["expected"] = expected, ["buttonFaded"] = faded };
        Check(now == expected, $"{key} must set the {what} to {expected}, it is {now}");
        Check(faded == !expected, $"after {key} the {what} button must be {(expected ? "lit" : "faded")}");
    }

    private static void Press(Key key) => FlowCheckInput.Key(key, true);

    private static void Release(Key key) => FlowCheckInput.Key(key, false);

    private void Shot(string name) => _flow.SaveShot(Path.Combine(_outDir, name));

    private void Next(Step step)
    {
        _step = step;
        _frames = 0;
        _stepSeconds = 0;
    }

    private void Check(bool ok, string what)
    {
        if (!ok)
            _failures.Add(what);
    }

    private void Fail(string what)
    {
        _failures.Add(what);
        Finish();
    }

    private void Finish()
    {
        if (_step == Step.Finished)
            return;
        _step = Step.Finished;
        _report["totalSeconds"] = Math.Round(_seconds, 1);
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, $"harness-{_scenario}.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] {_scenario} scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
