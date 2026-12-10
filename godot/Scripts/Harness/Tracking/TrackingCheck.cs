// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Data.Craft;
using Periapsis.GodotHead.Map;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Time;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead.Tracking;

/// <summary>
/// The <c>tracking</c> scenario (plan 334): plays the tracking station through the members a player's input reaches. A new game opens the station from a real click on the building (no vessel: the
/// empty text, no notice); the Kerbal X is launched and a fixture world is built round it (the controlled craft in an eccentric orbit, a landed craft on the pad, a stage of debris, a person on EVA,
/// a craft landed on the moon, a flag, a low flyer); the hub's clock state, the list against the model under every filter, selection and focus (a row, a marker click), the info panel against the
/// sim's elements and the map's pills, the bodies and the cycle keys, warp (a rate, a refusal), Fly, Terminate (cancelled, confirmed, the controlled vessel, a flag) and Recover (offered only for the
/// landed craft of the home body) with their saves, Back, the frame cost with 30 vessels and the panels' layout are checked. Writes <c>harness-tracking.json</c> and the pictures (<c>tracking-*.png</c>,
/// suffixed with the window size). Arguments as <c>hub</c>: <c>-install</c>, <c>-saves</c> and <c>-content-settings</c> are required (never the player's own), <c>-out</c>. Exit 1 on a failed check.
/// </summary>
public sealed partial class TrackingCheck : Node, IBootFlowCheck
{
    public const string Scenario = "tracking";

    private const string GameName = "Tracking harness game";
    private const double Timeout = 900.0;
    private const string Orbiter = "Orbiter";
    private const string Debris = "Kerbal X-debris";
    private const string Person = "Eva Tester";
    private const string Lander = "Moon Lander";
    private const string FlagName = "Flag Alpha";
    private const string Flyer = "Low Flyer";
    private const string Buddy = "Buddy";
    private const string PadCraft = "Kerbal X";
    private const string LanderRenamed = "Moon Base Beta";

    private readonly List<Func<bool>> _steps = new();
    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private BootFlow _flow = null!;
    private string _outDir = "";
    private StartMenu? _menu;
    private int _index;
    private int _frames;
    private double _stepSeconds;
    private double _seconds;
    private double _lastDelta;
    private bool _done;
    private bool _stepStarted;
    private string _slug = "";
    private GameFolder _folder = null!;
    private string _size = "";

    // Numbers the steps carry.
    private readonly List<(double Ut, double Delta)> _utTrace = new();
    private bool _tracing;
    private int _switchBefore;
    private int _countBefore;
    private string _persistentBefore = "";
    private DateTime _persistentTime;
    private List<string> _crewOfLanded = new();
    private string _expectedFocusKey = "";
    private int _viewBodyBefore = -1;

    private Boot Flight => _flow.Flight!;
    private TrackingStationController T => Flight.Tracking!;
    private DemoFreePlaySession S => Flight.Session!;
    private string PersistentPath => Path.Combine(_folder.GameDirectoryPath(_slug), "persistent.sfs");

    public static TrackingCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError("-harness tracking needs -install <dir>, -saves <dir> and -content-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new TrackingCheck { _flow = flow, _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir() };
        Directory.CreateDirectory(check._outDir);
        Directory.CreateDirectory(saves);
        ContentRootSettingsStore.Save(ContentRootSettings.WithInstall(install), settings);
        check._report["savesRoot"] = Path.GetFullPath(saves);
        check._report["contentSettingsFile"] = Path.GetFullPath(settings);
        check.BuildSteps();
        return check;
    }

    public void OnScreen(Control screen)
    {
        if (screen is StartMenu menu)
            _menu = menu;
    }

    public override void _Process(double delta)
    {
        if (_done)
            return;
        _frames++;
        _seconds += delta;
        _stepSeconds += delta;
        _lastDelta = delta;
        try
        {
            if (_tracing && _flow.Flight?.Session is { } traced)
                _utTrace.Add((traced.UniversalTime, delta));
            if (_perfTracing && _flow.Flight?.StationMap is { } map)
            {
                var ms = map.LastUpdateMs.Total;
                _mapMsSum += ms;
                _mapMsMax = Math.Max(_mapMsMax, ms);
                _mapMsFrames++;
            }
            if (_seconds > Timeout)
            {
                Fail($"the scenario timed out at step {_index}");
                return;
            }
            if (_index >= _steps.Count)
            {
                Finish();
                return;
            }
            if (_steps[_index]())
            {
                _index++;
                _frames = 0;
                _stepSeconds = 0;
                _stepStarted = false;
            }
        }
        catch (Exception ex)
        {
            GD.PushError($"[Periapsis.Godot] tracking scenario step {_index} failed: {ex}");
            Fail($"step {_index} threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---- step helpers ------------------------------------------------------------------------------------------------------------

    private void Do(Action action) => _steps.Add(() =>
    {
        action();
        return true;
    });

    private void DoThenWait(Action action, int frames = 3) => _steps.Add(() =>
    {
        if (!_stepStarted)
        {
            _stepStarted = true;
            action();
            return false;
        }
        return _frames >= frames;
    });

    private void WaitSeconds(double seconds) => _steps.Add(() => _stepSeconds >= seconds);

    private void WaitFrames(int frames) => _steps.Add(() => _frames >= frames);

    private void WaitUntil(Func<bool> ready, double timeoutSeconds, string what) => _steps.Add(() =>
    {
        if (ready())
            return true;
        if (_stepSeconds > timeoutSeconds)
        {
            Fail($"timed out waiting for {what}");
            return true;
        }
        return false;
    });

    private void Check(bool ok, string what)
    {
        if (!ok)
            _failures.Add(what);
    }

    private static string Num(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

    /// <summary>Plan 1641: focuses the star and frames the farthest planet's orbit from above; every body of the world has a body button.</summary>
    private void FrameWholeSystem()
    {
        var bodies = S.World.Bodies;
        var star = bodies.First(b => b.ParentId is null);
        Press(T.View.BodyButtons[star.Id]);
        var farthest = bodies.Where(b => b.ParentId == star.Id && b.Ephemeris is not null)
            .Select(b => b.Ephemeris!.Value.Elements.SemiMajorAxis * (1.0 + b.Ephemeris!.Value.Elements.Eccentricity)).DefaultIfEmpty(1e10).Max();
        if (Flight.StationMap is { } map)
        {
            map.Camera.OrbitMetres = farthest * 1.6;
            map.Camera.Pitch = 1.45;
        }
        var missing = bodies.Where(b => !T.View.BodyButtons.ContainsKey(b.Id)).Select(b => b.Name ?? b.Id.ToString(CultureInfo.InvariantCulture)).ToList();
        _report["wholeSystem"] = new Dictionary<string, object?>
        {
            ["bodies"] = bodies.Count, ["bodyButtons"] = T.View.BodyButtons.Count, ["missingButtons"] = missing, ["farthestApoapsisMetres"] = farthest,
            ["newBodies"] = bodies.Where(b => b.MapColour is not null).Select(b => b.Name).ToList(),
        };
        Check(missing.Count == 0, "plan 1641: every body has a body button (" + string.Join(", ", missing) + ")");
    }

    private static Periapsis.Data.Scene.BodySurface? Ringed(int index) =>
        Periapsis.Data.Scene.BodySurfaces.Current.Values.Where(s => s.Rings.Count > 0).OrderBy(s => s.BodyId).ElementAtOrDefault(index);

    private Periapsis.Sim.Bodies.BodyRecord? ShotBody(int firstId, int index) =>
        S.World.Bodies.Where(b => b.Id >= firstId).OrderBy(b => b.Id).Skip(index).Take(1).Cast<Periapsis.Sim.Bodies.BodyRecord?>().FirstOrDefault();

    /// <summary>Plan 1661: focuses a body at <paramref name="radii"/> of its radius, a little above its equator.</summary>
    private void FrameBody(int bodyId, double radii)
    {
        if (!T.View.BodyButtons.TryGetValue(bodyId, out var button))
        {
            Check(false, $"plan 1661: body {bodyId} has a body button");
            return;
        }
        Press(button);
        var radius = S.World.Bodies.First(b => b.Id == bodyId).EquatorialRadius ?? 1e6;
        if (Flight.StationMap is { } map)
        {
            map.Camera.OrbitMetres = radius * radii;
            map.Camera.Pitch = 0.25;
        }
    }

    /// <summary>Plan 1645: focuses a ringed body and frames it with its rings.</summary>
    private void FrameRinged(int bodyId)
    {
        if (!T.View.BodyButtons.TryGetValue(bodyId, out var button))
        {
            Check(false, $"plan 1645: ringed body {bodyId} has a body button");
            return;
        }
        Press(button);
        var radius = S.World.Bodies.First(b => b.Id == bodyId).EquatorialRadius ?? 1e6;
        if (Flight.StationMap is { } map)
        {
            map.Camera.OrbitMetres = radius * 6.0;
            map.Camera.Pitch = 0.35;
        }
        var rings = Periapsis.Data.Scene.BodySurfaces.For(bodyId)?.Rings.Count ?? 0;
        _report["rings-" + bodyId.ToString(CultureInfo.InvariantCulture)] = rings;
        Check(rings > 0, $"plan 1645: body {bodyId} has its rings");
    }

    private void Shot(string name) => _flow.SaveShot(Path.Combine(_outDir, name + "-" + _size + ".png"));

    private static void Press(BaseButton? button) => button?.EmitSignal(BaseButton.SignalName.Pressed);

    private static void PressKey(Key key)
    {
        FlowCheckInput.Key(key, true);
        FlowCheckInput.Key(key, false);
    }

    private string InstallCraft(string folder, string name) => Path.Combine(_flow.InstallRoot, "Ships", folder, name + ".craft");

    private int IndexOf(string name) => S.World.Vessels.ToList().FindIndex(v => v.Vessel.Name == name);

    private string KeyOfName(string name) => T.KeyOf(IndexOf(name)) ?? "";

    private VesselListEntry RowOfName(string name) => T.Rows.First(r => r.Name == name);

    private bool StationUp() => _flow.Flight is { TrackingActive: true, Tracking.View.Visible: true } && _frames >= 3;

    // ---- the script --------------------------------------------------------------------------------------------------------------

    private void BuildSteps()
    {
        // A new game in the start menu, and the hub.
        _steps.Add(() =>
        {
            if (_menu is null || _frames < 6)
                return false;
            _folder = new GameFolder(_flow.SavesRoot);
            _menu.CreateGame(GameName);
            _slug = _folder.FindGameByName(GameName)!.Slug;
            _report["gameSlug"] = _slug;
            return true;
        });
        WaitUntil(() => _flow.Flight is { HubActive: true, Site.Done: true, TerrainSettled: true }, 420, "the hub");
        Do(() => _size = $"{(int)Flight.GetViewport().GetVisibleRect().Size.X}x{(int)Flight.GetViewport().GetVisibleRect().Size.Y}");
        WaitSeconds(2.0);

        // A. Open with nothing in flight: a click on the building opens the station, the empty text, no notice.
        DoThenWait(() => ClickStationBuilding("emptyOpen"), 4);
        WaitUntil(StationUp, 30, "the station (new game)");
        WaitFrames(5);
        Do(CheckEmptyStation);
        Do(() => Shot("tracking-empty"));
        DoThenWait(() => Press(T.View.BackButton), 3);
        Do(CheckBackToHub);

        // B. A vessel and the fixture world.
        DoThenWait(LaunchPadCraft, 2);
        WaitUntil(() => Flight is { HubActive: false } && S.VesselCount == 1, 60, "the launch");
        WaitSeconds(3.0);
        Do(BuildFixtures);
        WaitSeconds(1.5);
        DoThenWait(() => PressKey(Key.Escape), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SpaceCentreButton), 6);
        WaitUntil(() => Flight is { HubActive: true }, 30, "the hub with the fixtures");
        WaitSeconds(1.5);

        // C. Open with vessels: the hub steps aside.
        DoThenWait(() => ClickStationBuilding("open"), 4);
        WaitUntil(StationUp, 30, "the station");
        WaitFrames(8);
        Do(CheckOpen);
        Do(() => Shot("tracking-open"));

        // C1 (plan 1482): the scan map opened from the station starts on the home body (from flight it keeps the body the vessel is at).
        DoThenWait(() => Press(T.View.ScanMapButton), 6);
        WaitSeconds(2.0);
        Do(() =>
        {
            var scan = T.View.ScanMap;
            var home = S.World.Bodies.First(b => b.Id == S.PadBodyId).Name;
            _report["scanMapFromStation"] = new Dictionary<string, object?> { ["visible"] = scan?.Visible, ["body"] = scan?.Body, ["home"] = home, ["flightDefault"] = S.ScanMapDefaultBody() };
            Check(scan is { Visible: true } && scan.Body == home, $"the scan map from the station must start on the home body ({scan?.Body} vs {home})");
        });
        Do(() => Shot("tracking-scanmap"));
        DoThenWait(() => Press(T.View.ScanMapButton), 4);

        // C2 (plan 692): the overlay switch in the right-hand column. Hidden until a body is surveyed; then it lists the resource overlay, a press switches the map's sphere.
        Do(CheckOverlaysHidden);
        DoThenWait(() => S.MarkSurveyed(S.World.Bodies.First(b => b.Id == S.PadBodyId).Name ?? "", MapView.AbundanceResource), 12);
        Do(CheckOverlaysShown);
        DoThenWait(() => Press(T.View.Overlays.ButtonFor(MapView.ResourceOverlayId(MapView.AbundanceResource))), 4);
        Do(CheckOverlaysSwitched);
        DoThenWait(() => Press(T.View.Overlays.ButtonFor(MapView.ResourceOverlayId(MapView.AbundanceResource))), 4);

        // D. The list against the model, under every filter.
        Do(CheckList);
        for (var f = 0; f < TrackingStationModel.FilterCount; f++)
        {
            var filter = (TrackingFilter)f;
            DoThenWait(() => Press(FilterButton(filter)), 3);
            Do(() => CheckFilter(filter));
            Do(() => Shot("tracking-filter-" + filter.ToString().ToLowerInvariant()));
        }
        DoThenWait(() => Press(FilterButton(TrackingFilter.All)), 3);
        DoThenWait(() => Press(T.View.RowButtons[T.View.RowButtons.Keys.First()]), 3); // plan 755: the station no longer opens on a row
        Do(CheckSelectionSurvivesRefresh);

        // E. Select and focus: a row; a click on a marker.
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(Debris)]), 5);
        Do(CheckSelectedRow);
        Do(() => Shot("tracking-selected"));
        DoThenWait(ClickAnotherMarker, 5);
        Do(CheckMarkerClick);

        // F. Info and Ap/Pe.
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(Orbiter)]), 5);
        Do(CheckInfoOrbiting);
        Do(() => Shot("tracking-orbiter"));
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(PadCraft)]), 5);
        Do(CheckInfoLanded);
        Do(CheckActions);

        // F2. The target (Plan 416): a vessel's Set as target, Clear target; a body's.
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(Debris)]), 5);
        Do(CheckTargetOffered);
        DoThenWait(() => Press(T.View.TargetButton), 4);
        Do(CheckVesselTargeted);
        Do(() => Shot("tracking-target-vessel"));
        DoThenWait(() => Press(T.View.TargetButton), 4);
        Do(CheckTargetCleared);
        Do(TargetBodyStart);
        WaitFrames(4);
        Do(CheckBodyTargeted);
        Do(() => Shot("tracking-target-body"));
        DoThenWait(() => Press(T.View.BodyTargetButton), 4);
        Do(CheckTargetCleared);

        // G. Bodies and the cycle keys.
        Do(BodiesStart);
        WaitFrames(3);
        Do(CycleStart);
        for (var step = 0; step < 4; step++)
            CycleKey(Key.Bracketright);
        for (var step = 0; step < 4; step++)
            CycleKey(Key.Bracketleft);
        Do(CheckCycle);
        // From the last body ] goes to the first row, and [ comes back.
        Do(() => Press(T.View.BodyButtons[T.BodyOrder[^1].Id]));
        WaitFrames(2);
        Do(() => _cycleSeen.Clear());
        CycleKey(Key.Bracketright);
        CycleKey(Key.Bracketleft);
        Do(CheckCycleIntoRows);

        // H. Warp.
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(Orbiter)]), 5);
        Do(WarpStart);
        WarpTo(100.0);
        Do(StartTrace);
        WaitUntil(() => _utTrace.Count >= 60, 60, "the 100x trace");
        Do(CheckWarp);
        // Plan 696: the refusal comes before the 1000x warp. Plan 639 destroys a vessel in the air that is unloaded on a falling path, and a long rail warp in the
        // station takes the low flyer's path past the point where it falls, so the flyer would be gone by then.
        WarpTo(1.0);
        Do(WarpRefusalStart);
        WarpTo(5.0);
        Do(() => Press(T.View.WarpBar.Step(+1)));
        WaitSeconds(0.6);
        Do(CheckWarpRefusal);
        WarpTo(1000.0);
        Do(StartTrace);
        WaitUntil(() => _utTrace.Count >= 60, 60, "the 1000x trace");
        Do(CheckWarp1000);
        WarpTo(1.0);
        // Plan 725: the warp keys work in the station (a key is held a few frames, the keys poll).
        Do(() => FlowCheckInput.Key(Key.Period, true));
        WaitFrames(3);
        Do(() => FlowCheckInput.Key(Key.Period, false));
        DoThenWait(() => { }, 3);
        Do(() => CheckWarpKey("faster", FlightInputRules.FirstRailsRate));
        Do(() => FlowCheckInput.Key(Key.Slash, true));
        WaitFrames(3);
        Do(() => FlowCheckInput.Key(Key.Slash, false));
        DoThenWait(() => { }, 3);
        Do(() => CheckWarpKey("reset", 1.0));
        // Plan 725: zoomed close to the home body, its name is not over its middle.
        ZoomSweep(false);
        ZoomSweep(true);
        // Plan 726: the coast and a lake of the home planet at the closest body zoom, and the name label there.
        CoastShot("coast-lake", -5.4, 68.25);
        CoastShot("coast-desert", 1.405, -137.417);
        CoastShot("coast-owner", 1.405, 90.0 + 137.417); // the owner's coordinates in the look convention (east grows with atan2(x, -z)): elevation longitude = 90 - lon

        // I. Terminate: cancel, then confirm on the person.
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(Person)]), 5);
        Do(TerminateAskPerson);
        WaitFrames(3);
        Do(CheckConfirmOpen);
        Do(() => Shot("tracking-confirm-" + "terminate"));
        DoThenWait(() => Press(T.OpenConfirm?.CancelButton), 3);
        Do(CheckCancelled);
        DoThenWait(TerminateAskPerson, 3);
        DoThenWait(() => Press(T.OpenConfirm?.ConfirmButton), 5);
        Do(CheckTerminatedPerson);

        // J. Recover: offered only for the landed craft of the home body.
        Do(CheckRecoverOffers);
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(PadCraft)]), 5);
        Do(RecoverAsk);
        WaitFrames(3);
        Do(() => Shot("tracking-confirm-recover"));
        DoThenWait(() => Press(T.OpenConfirm?.ConfirmButton), 5);
        Do(CheckRecovered);
        // A recovery now ends in the recovery summary (plan 415), a window with a dimmed full-screen backdrop that takes every click until Continue closes it.
        Do(() => Check(T.OpenSummary is not null, "a recovery must open the recovery summary"));
        DoThenWait(() => Press(T.OpenSummary?.ContinueButton), 4);
        Do(() => Check(T.OpenSummary is null, "Continue must close the recovery summary"));

        // P. Plan 344: rename in place (Enter, a click away, Escape), retype, no edit for a flag, then crew loss by the game's mode.
        Do(() =>
        {
            _report["gameModeAtStart"] = new Dictionary<string, object?> { ["mode"] = S.GameMode, ["returnsAtOnce"] = S.CrewReturnsAtOnce, ["folder"] = _folder!.ReadMode(_slug) };
            Check(S.GameMode == "Sandbox" && S.CrewReturnsAtOnce && _folder.ReadMode(_slug) == "Sandbox", "a new game is sandbox and the session read it");
        });
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(Lander)]), 5);
        Do(RenameStart);
        DoThenWait(() => FlowCheckInput.Click(Flight.GetViewport(), T.View.InfoTitleLabel.GetGlobalRect().GetCenter()), 4);
        Do(RenameTypeFirst);
        DoThenWait(() => PressKey(Key.Enter), 4);
        Do(CheckRenamedByEnter);
        DoThenWait(() => Press(T.View.RenameButton), 3);
        Do(RenameTypeSecond);
        DoThenWait(() => Press(T.RenameDialog!.OkButton), 4);
        Do(CheckRenamedByClickAway);
        DoThenWait(() => Press(T.View.RenameButton), 3);
        Do(() => T.RenameDialog!.NameField.Text = "Never saved");
        DoThenWait(() => PressKey(Key.Escape), 4);
        Do(CheckRenameCancelled);
        DoThenWait(() => Press(T.View.TypeButtons["Base"]), 4);
        Do(CheckRetypedBase);
        DoThenWait(() => Press(T.View.TypeButtons["Debris"]), 4);
        Do(CheckRetypedDebris);
        DoThenWait(() => Press(T.View.TypeButtons["Probe"]), 4);
        Do(CheckRetypedProbe);
        Do(() => Shot("tracking-retype"));
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(FlagName)]), 5);
        Do(CheckFlagNotEditable);
        Do(CareerStart);
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(LanderRenamed)]), 5);
        DoThenWait(TerminateAskPerson, 3);
        Do(CheckCareerConfirm);
        DoThenWait(() => Press(T.OpenConfirm?.ConfirmButton), 5);
        Do(CheckCareerTerminated);
        // Plan 2070: the craft on the moon is terminated: the camera stays on the moon, not on a vessel of the home body.
        Do(() => CheckFocusBodyKept("the moon craft", otherThanHome: true));
        Do(() => Shot("tracking-terminated-moon"));

        // K. Terminate a flag, then the controlled vessel.
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName(FlagName)]), 5);
        DoThenWait(() => Press(T.View.TerminateButton), 3);
        DoThenWait(() => Press(T.OpenConfirm?.ConfirmButton), 5);
        Do(CheckFlagTerminated);
        DoThenWait(TerminateControlledAsk, 3);
        DoThenWait(() => Press(T.OpenConfirm?.ConfirmButton), 5);
        Do(CheckControlledTerminated);

        // L. Fly: another vessel becomes the controlled one and the flight goes on with it.
        // Plan 696: terminating the controlled orbiter hands control to the debris or its neighbour (the session picks), so Fly goes to whichever of the two is not
        // the controlled one (Fly on the controlled vessel switches nothing).
        DoThenWait(() =>
        {
            _flyTarget = S.World.Vessels[0].Vessel.Name == Debris ? Buddy : Debris;
            Press(T.View.RowButtons[KeyOfName(_flyTarget)]);
        }, 5);
        Do(FlyStart);
        DoThenWait(() => Press(T.View.FlyButton), 3);
        WaitUntil(() => Flight is { HubActive: false, TrackingActive: false }, 10, "the flight after Fly");
        WaitSeconds(2.0);
        Do(CheckFly);
        Do(() => Shot("tracking-fly"));

        // M. The frame cost with 30 vessels, the list rebuilt only on a change, the scroll step, the layout.
        DoThenWait(() => PressKey(Key.Escape), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SpaceCentreButton), 6);
        WaitUntil(() => Flight is { HubActive: true }, 30, "the hub (second)");
        Do(AddManySatellites);
        WaitSeconds(1.0);
        DoThenWait(() => ClickStationBuilding("reopen"), 4);
        WaitUntil(StationUp, 30, "the station (30 vessels)");
        WaitFrames(10);
        Do(PerfStart);
        WaitUntil(() => _frames >= 120, 60, "the frame-cost frames");
        Do(CheckPerf);
        Do(CheckScroll);
        WaitFrames(3);
        Do(CheckLayout);
        Do(() => Shot("tracking-30"));

        // M2. Plan 749: a vessel with 18 crew, selected: the info panel stays inside the window and clear of the version strip.
        Do(() =>
        {
            var names = Enumerable.Range(1, 18).Select(n => "Crewmember Number" + n.ToString("00", CultureInfo.InvariantCulture) + " Kerman").ToList();
            S.World.SetCrew(IndexOf("Sat 00"), new Dictionary<string, IReadOnlyList<string>> { ["fixture"] = names });
        });
        DoThenWait(() => Press(T.View.RowButtons[KeyOfName("Sat 00")]), 8);
        Do(CheckInfoFit);
        Do(() => Shot("tracking-crew18"));

        // N. Escape: it closes a confirm first, then goes back.
        DoThenWait(() => Press(T.View.RowButtons[T.View.RowButtons.Keys.First()]), 3);
        DoThenWait(() => Press(T.View.TerminateButton), 3);
        Do(() => Check(T.OpenConfirm is not null, "Terminate must open a confirm for the Escape check"));
        Do(() => _countBefore = S.VesselCount);
        DoThenWait(() => PressKey(Key.Escape), 3);
        Do(() => Check(T.OpenConfirm is null && Flight.TrackingActive && S.VesselCount == _countBefore, "Escape must close the confirm and stay in the station, nothing removed"));
        DoThenWait(() => PressKey(Key.Escape), 4);
        Do(CheckBackToHub);
        DoThenWait(() => ClickStationBuilding("reopen2"), 4);
        WaitUntil(StationUp, 30, "the station again");

        // Q. Plan 688: asteroids. Three rocks are added with the station open (the spawner is off in this run): they are listed as unknown objects under All and under the Asteroids filter, the info panel
        // says what a sighting says and offers Track (not Fly, Recover or Terminate), pressing Track gives the rock its name and its numbers and the button reads Stop tracking, pressing that undoes it.
        Do(AddFixtureAsteroids);
        DoThenWait(() => Press(FilterButton(TrackingFilter.Asteroids)), 4);
        Do(CheckAsteroidRows);
        DoThenWait(() => Press(T.View.RowButtons[T.View.RowButtons.Keys.First()]), 4);
        Do(CheckUnknownObjectPanel);
        Do(() => Shot("tracking-asteroids-unknown"));
        DoThenWait(() => Press(T.View.TrackButton), 4);
        Do(CheckTrackedObjectPanel);
        Do(() => Shot("tracking-asteroids-tracked"));
        DoThenWait(() => Press(T.View.TrackButton), 4);
        Do(CheckUntrackedAgain);

        // Plan 799: a comet is one more row under Asteroids; unknown until tracked, then a comet with its orbit type. It is left tracked, so the untracked count of the checks below stays 3.
        Do(AddFixtureComet);
        DoThenWait(() => Press(T.View.RowButtons[_cometKey!]), 4);
        Do(CheckUnknownCometPanel);
        DoThenWait(() => Press(T.View.TrackButton), 4);
        Do(CheckTrackedCometPanel);
        Do(() => Shot("tracking-comet-tracked"));
        DoThenWait(() => Press(FilterButton(TrackingFilter.All)), 3);

        // Plan 1641: the whole system from above the star (a planet pack's outer planets in view), and a body button for every body of the world.
        DoThenWait(FrameWholeSystem, 8);
        Do(() => Shot("tracking-system"));
        // Plan 1645: every body with rings (a planet pack's) focused from 20 degrees above its equator at six radii.
        // The surfaces are read with the elevation maps, after these steps are listed: the k-th ringed body is looked up when its step runs (up to 4).
        for (var k = 0; k < 4; k++)
        {
            var index = k;
            DoThenWait(() => { if (Ringed(index) is { } r) FrameRinged(r.BodyId); }, 8);
            Do(() => { if (Ringed(index) is { } r) Shot("tracking-rings-" + r.BodyName.ToLowerInvariant()); });
        }
        // Plan 1661: with PERIAPSIS_TRACKING_BODY_SHOTS=<first id>, every body from that id on (a planet pack's) focused at four radii, one picture each (up to 20).
        if (int.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_TRACKING_BODY_SHOTS"), out var firstShotId))
            for (var k = 0; k < 20; k++)
            {
                var index = k;
                DoThenWait(() => { if (ShotBody(firstShotId, index) is { } b) FrameBody(b.Id, 4.0); }, 8);
                Do(() => { if (ShotBody(firstShotId, index) is { } b) Shot("tracking-body-" + (b.Name ?? b.Id.ToString(CultureInfo.InvariantCulture)).ToLowerInvariant()); });
            }

        // Plan 755: the home body is the focus, the station is left and opened again with the asteroids in the world: it opens on the home body.
        DoThenWait(() => Press(T.View.BodyButtons[S.PadBodyId]), 3);
        DoThenWait(() => Press(T.View.BackButton), 3);
        Do(CheckBackToHub);
        DoThenWait(() => ClickStationBuilding("reopen3"), 4);
        WaitUntil(StationUp, 30, "the station for the home-body check");
        Do(CheckOpenOnHomeWithAsteroids);

        // Plan 1582: Clear debris. Three pieces made of a lone tank (no command part) are typed Debris, one more has a pod (kept, as the station's own debris is); the button's tooltip, the
        // confirm naming how many go, and the removal through the Terminate remover (count, rows and vessel list, a save written).
        Do(AddFixtureTankDebris);
        WaitFrames(3);
        Do(() => Shot("tracking-clear-debris-button"));
        DoThenWait(() => Press(T.View.ClearDebrisButton), 4);
        Do(CheckClearDebrisConfirm);
        Do(() => Shot("tracking-clear-debris-confirm"));
        DoThenWait(() => Press(T.OpenConfirm?.ConfirmButton), 5);
        Do(CheckDebrisCleared);

        // O. Back: the hub works again. Plan 1608: a pad click opens the craft list (it no longer resumes the flight); the Resume flight button goes on with the flight (plan 1674).
        DoThenWait(() => Press(T.View.BackButton), 3);
        Do(CheckBackToHub);
        DoThenWait(ClickPad, 4);
        WaitUntil(() => Flight.OpenCraftPickerWindow is not null, 10, "the craft list from the pad click");
        Do(() =>
        {
            _report["padClickOpensCraftList"] = Flight.OpenCraftPickerWindow is not null && Flight.HubActive;
            Check(Flight.OpenCraftPickerWindow is not null && Flight.HubActive, "a click on the pad after the station must open the craft list and stay in the hub");
            Flight.OpenCraftPickerWindow?.Cancel();
        });
        DoThenWait(() => (Flight.Hub!.View.FindChild("ResumeFlight", true, false) as Button)?.EmitSignal(BaseButton.SignalName.Pressed), 4);
        WaitUntil(() => Flight is { HubActive: false }, 10, "the flight from the Resume flight button");
        Do(() => _report["flightResumedFromHub"] = !Flight.HubActive && !S.Frozen);
        Do(() => Check(!Flight.HubActive && !S.Frozen, "the Resume flight button must still resume the flight after the station"));
    }

    // ---- plan 1582: clear all debris ---------------------------------------------------------------------------------------------

    private int _clearExpected;
    private int _clearVesselsBefore;

    private void AddFixtureTankDebris()
    {
        var path = Path.Combine(_outDir, "lone-tank.craft");
        File.WriteAllText(path, "ship = lone-tank\nversion = Periapsis 0.1\ntype = VAB\nrot = 0,0,0,1\nPART\n{\n\tpart = fuelTank_3\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = -1\n\tdstg = 0\n\tsqor = -1\n}\n");
        var kept = 0;
        for (var i = 0; i < 3; i++)
        {
            var index = Flight.AddOrbitalFixture(path, S.PadBodyId, 180_000 + 4000 * i, 100 + 7 * i);
            Check(index > 0, "a lone-tank fixture must be added");
            if (index <= 0)
                continue;
            S.World.RenameVessel(index, "Tank piece " + i.ToString(CultureInfo.InvariantCulture));
            S.World.SetVesselType(index, "Debris");
        }
        var podded = Flight.AddOrbitalFixture(InstallCraft("VAB", PadCraft), S.PadBodyId, 200_000, 140);
        if (podded > 0)
        {
            S.World.RenameVessel(podded, "Pod typed debris");
            S.World.SetVesselType(podded, "Debris");
            kept++;
        }
        T.Refresh(force: true);
        _clearExpected = S.DebrisToClear().Count;
        _clearVesselsBefore = S.VesselCount;
        Check(_clearExpected >= 3, "at least the three lone tanks must be up for clearing");
        Check(!S.DebrisToClear().Any(i => S.World.Vessels[i].Vessel.Name == "Pod typed debris") || kept == 0, "a debris vessel that kept its pod must not be selected");
    }

    private void CheckClearDebrisConfirm()
    {
        _report["clearDebrisConfirm"] = new Dictionary<string, object?> { ["text"] = T.OpenConfirm?.Message, ["expected"] = _clearExpected, ["tip"] = T.View.ClearDebrisButton.TooltipText };
        Check(T.OpenConfirm is not null, "Clear debris must open a confirm");
        Check(T.OpenConfirm?.Message.Contains(_clearExpected.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) == true, "the confirm must name how many vessels go");
        Check(S.VesselCount == _clearVesselsBefore, "nothing is removed before the confirm is answered");
    }

    private void CheckDebrisCleared()
    {
        _report["clearDebrisDone"] = new Dictionary<string, object?> { ["before"] = _clearVesselsBefore, ["after"] = S.VesselCount, ["notice"] = T.View.Notice.Current, ["left"] = S.DebrisToClear().Count };
        Check(S.VesselCount == _clearVesselsBefore - _clearExpected, "the confirm removes exactly the vessels it named");
        Check(S.DebrisToClear().Count == 0, "no clearable debris is left");
        Check(T.OpenConfirm is null, "the confirm closes");
        Check(!S.World.Vessels.Any(v => v.Vessel.Name?.StartsWith("Tank piece", StringComparison.Ordinal) == true), "the lone tanks are gone");
        Check(S.World.Vessels.Any(v => v.Vessel.Name == "Pod typed debris"), "the vessel with a pod stays");
    }

    // ---- the hub click -----------------------------------------------------------------------------------------------------------

    private Vector2 FindFacilityPoint(string facility)
    {
        var picker = Flight.Hub!.Picker;
        var camera = Flight.FlightCamera!;
        var site = Flight.Site!;
        if (site.Facility(facility) is { } holder && !camera.IsPositionBehind(holder.GlobalPosition))
        {
            var projected = camera.UnprojectPosition(holder.GlobalPosition);
            if (picker.PickAt(projected)?.Name == facility)
                return projected;
        }
        var size = Flight.GetViewport().GetVisibleRect().Size;
        var points = new List<Vector2>();
        for (var y = 24f; y < size.Y - 24f; y += 12f)
        {
            for (var x = 24f; x < size.X - 24f; x += 12f)
            {
                var at = new Vector2(x, y);
                if (picker.PickAt(at)?.Name == facility)
                    points.Add(at);
            }
        }
        if (points.Count == 0)
            return new Vector2(-1, -1);
        var centre = new Vector2(points.Average(p => p.X), points.Average(p => p.Y));
        return points.OrderBy(p => p.DistanceSquaredTo(centre)).First();
    }

    private void ClickStationBuilding(string tag)
    {
        var point = FindFacilityPoint("TrackingStation");
        _report[tag + "ClickPoint"] = new[] { point.X, point.Y };
        if (point.X < 0)
        {
            // The building is not in view from the default framing: the click's own handler is called, and the report says so.
            _report[tag + "ClickedByMouse"] = false;
            Flight.EnterTrackingStation();
            return;
        }
        _report[tag + "ClickedByMouse"] = true;
        FlowCheckInput.Click(Flight.GetViewport(), point);
    }

    private void ClickPad()
    {
        var point = FindFacilityPoint("LaunchPad");
        Check(point.X >= 0, "the pad must be found on screen in the hub");
        FlowCheckInput.Click(Flight.GetViewport(), point);
    }

    // ---- A: the empty station, Back ----------------------------------------------------------------------------------------------

    private void CheckEmptyStation()
    {
        var flight = Flight;
        var view = T.View;
        _report["empty"] = new Dictionary<string, object?>
        {
            ["trackingActive"] = flight.TrackingActive, ["emptyText"] = view.EmptyText, ["rows"] = view.RowButtons.Count,
            ["hubViewVisible"] = flight.Hub!.View.Visible, ["pickerEnabled"] = flight.Hub.Picker.Enabled, ["mapStation"] = flight.StationMap?.StationMode,
            ["hubNotice"] = flight.Hub.View.Notice.Current, ["stationNotice"] = view.Notice.Current, ["focusBody"] = flight.StationMap?.FocusBodyId,
        };
        Check(flight.TrackingActive, "a click on the tracking station must open it also with no vessel");
        Check(view.EmptyText == TrackingStationModel.EmptyText, $"the empty list must read '{TrackingStationModel.EmptyText}', got '{view.EmptyText}'");
        Check(view.RowButtons.Count == 0, "no rows with no vessel");
        Check(flight.Hub.View.Notice.Current is null, "no notice from the hub with no vessel");
        Check(view.Notice.Current is null, "no notice in the station with no vessel");
        Check(!flight.Hub.View.Visible && !flight.Hub.Picker.Enabled, "the hub's overlay and picker must step aside while the station is up");
        Check(flight.StationMap is { StationMode: true, Active: true }, "the map must be in station mode");
        Check(flight.StationMap?.FocusBodyId == S.PadBodyId, "with no vessel the focus is the home body");
        Check(view.InfoTitleShown is null, "no vessel selected, no info");
        // Plan 635: the camera looks at the space centre from outside, so it is on the visible side.
        var facing = flight.StationMap?.SpaceCentreFacingDegrees() ?? -1.0;
        ((Dictionary<string, object?>)_report["empty"]!)["spaceCentreFacingDegrees"] = facing;
        Check(facing >= 0.0 && facing < 30.0, $"the station must open facing the space centre (was {facing:F1} degrees off)");
    }

    private void CheckBackToHub()
    {
        var flight = Flight;
        var tag = "back" + _index;
        _report[tag] = new Dictionary<string, object?>
        {
            ["hubActive"] = flight.HubActive, ["trackingActive"] = flight.TrackingActive, ["hubViewVisible"] = flight.Hub!.View.Visible,
            ["pickerEnabled"] = flight.Hub.Picker.Enabled, ["cameraInput"] = flight.FlightCamera!.InputEnabled, ["hubWarp"] = flight.HubWarp, ["mapActive"] = flight.StationMap?.Active,
        };
        Check(flight.HubActive && !flight.TrackingActive, "Back must return to the hub");
        Check(flight.Hub.View.Visible && flight.Hub.Picker.Enabled && flight.FlightCamera.InputEnabled, "the hub's overlay, picker and camera must work after Back");
        Check(Math.Abs(flight.HubWarp - 1.0) < 1e-9, "the hub's warp must be clean after Back");
        Check(flight.StationMap is { Active: false, StationMode: false }, "the map must be hidden after Back");
    }

    // ---- B: the fixture world ----------------------------------------------------------------------------------------------------

    private void LaunchPadCraft()
    {
        var path = InstallCraft("VAB", PadCraft);
        Flight.LaunchCraft(new CraftListEntry(PadCraft, path, CraftSource.Install, CraftFacility.Vab, DateTime.UtcNow), SpawnSite.Pad);
    }

    private void BuildFixtures()
    {
        var s = S;
        var home = s.PadBodyId;
        var craft = InstallCraft("VAB", PadCraft);
        var moon = s.World.Bodies.First(b => b.ParentId == home);
        var homeBody = s.World.Bodies.First(b => b.Id == home);
        var radius = homeBody.EquatorialRadius ?? 600_000.0;
        var roster = s.World.Roster;

        // The pad craft keeps its crew (or is given one) so Recover has someone to bring back.
        var pad = 0;
        var crew = s.World.Vessels[pad].Crew?.Values.SelectMany(n => n).ToList() ?? new List<string>();
        if (crew.Count == 0)
        {
            var name = roster.Members.First(m => m.IsPlayerCrew && m.Status == CrewStatus.Available).Name;
            s.World.SetCrew(pad, new Dictionary<string, IReadOnlyList<string>> { ["fixture"] = new[] { name } });
            roster.SetStatus(name, CrewStatus.Assigned);
            crew = new List<string> { name };
        }
        _crewOfLanded = crew;

        var orbiter = Flight.AddOrbitalFixture(craft, home, 100_000, 20);
        var debris = Flight.AddOrbitalFixture(craft, home, 100_000, 25);
        var person = Flight.AddOrbitalFixture(craft, home, 100_000, 30);
        var lander = Flight.AddOrbitalFixture(craft, moon.Id, 30_000, 0);
        var flag = Flight.AddOrbitalFixture(craft, home, 100_000, 40);
        var flyer = Flight.AddOrbitalFixture(craft, home, 30_000, 27);
        // A neighbour of the debris (a few km along the same orbit), so that after Fly there is another vessel to draw round the new primary.
        var buddy = Flight.AddOrbitalFixture(craft, home, 100_000, 25.3);
        Check(new[] { orbiter, debris, person, lander, flag, flyer, buddy }.All(i => i > 0), "every fixture vessel must be added");
        s.World.RenameVessel(buddy, Buddy);
        s.World.RenameVessel(orbiter, Orbiter);
        s.World.RenameVessel(debris, Debris);
        s.World.RenameVessel(person, Person);
        s.World.RenameVessel(lander, Lander);
        s.World.RenameVessel(flag, FlagName);
        s.World.RenameVessel(flyer, Flyer);

        // The orbiter on an eccentric, inclined path (Ap and Pe differ), by its record.
        var ut = s.UniversalTime;
        var elements = new OrbitalElements(radius + 300_000, 0.10, 0.30, 0.5, 0.2, 0.4, ut, home);
        s.World.ReplaceVessel(orbiter, new RailsVessel(home, elements, ut, Orbiter));

        // The low flyer: at the lowest point of a path that is faster than a circular one at 30 km, inside the atmosphere. Plan 639: a vessel in the air on a falling
        // path (slower than circular) is destroyed when unloaded, so the fixture must not be on one, or the first warp of the station removes it (plan 696).
        var flyerPeriapsis = radius + 30_000.0;
        var flyerEccentricity = 0.02;
        s.World.ReplaceVessel(flyer, new RailsVessel(home, new OrbitalElements(flyerPeriapsis / (1.0 - flyerEccentricity), flyerEccentricity, 0.1, 0.0, 0.0, 0.0, ut, home), ut, Flyer));

        // The person: a one-person EVA vessel, crew in the roster as outside.
        s.World.SetKind(person, VesselKind.Eva);
        var eva = roster.Members.Where(m => m.IsPlayerCrew && m.Status == CrewStatus.Available).Skip(1).First().Name;
        s.World.SetCrew(person, new Dictionary<string, IReadOnlyList<string>> { ["eva"] = new[] { eva } });
        roster.SetStatus(eva, CrewStatus.Eva);

        // The craft on the moon: held at a body-fixed point on its surface.
        s.World.SetLandedBodyFixed(lander, new Vec3(moon.EquatorialRadius ?? 200_000.0, 0, 0));
        s.World.SetLandedMark(lander, true);

        // The flag on the pad's ground.
        s.World.SetKind(flag, VesselKind.Flag);
        s.World.SetLandedBodyFixed(flag, s.PadBodyFixedPosition);
        s.World.SetLandedMark(flag, true);

        _report["fixtures"] = new Dictionary<string, object?>
        {
            ["vessels"] = s.VesselCount, ["orbiter"] = orbiter, ["debris"] = debris, ["person"] = person, ["lander"] = lander, ["flag"] = flag, ["flyer"] = flyer, ["buddy"] = buddy,
            ["padCrew"] = crew.ToArray(), ["eva"] = eva, ["moon"] = moon.Name, ["home"] = homeBody.Name,
        };
        // The Orbiter takes control, so the pad craft stays landed on the home body.
        Check(s.SwitchControlTo(orbiter) is null, "control must move to the orbiter");
    }

    // ---- C: open with vessels, D: the list ----------------------------------------------------------------------------------------

    private void CheckOpen()
    {
        var flight = Flight;
        _report["open"] = new Dictionary<string, object?>
        {
            ["trackingActive"] = flight.TrackingActive, ["rows"] = flight.Tracking!.View.RowButtons.Count, ["hubViewVisible"] = flight.Hub!.View.Visible,
            ["pickerEnabled"] = flight.Hub.Picker.Enabled, ["cameraInput"] = flight.FlightCamera!.InputEnabled, ["frozen"] = S.Frozen,
            ["selected"] = flight.Tracking.SelectedKey, ["clock"] = flight.Tracking.View.Panels.Count,
        };
        Check(flight.TrackingActive && flight.StationMap is { StationMode: true, Active: true }, "the station must open from the hub");
        Check(!flight.Hub.View.Visible && !flight.Hub.Picker.Enabled && !flight.FlightCamera.InputEnabled, "the hub's overlay, picker and camera must be off in the station");
        Check(S.Frozen, "the session stays frozen in the station");
        Check(flight.Tracking.SelectedKey is null && flight.StationMap?.FocusBodyId == S.PadBodyId, "plan 755: the station opens on the home body, not on the first row");
    }

    /// <summary>Plan 755: with asteroids present and the home body the last focus, the station opens on the home body, no row selected.</summary>
    private void CheckOpenOnHomeWithAsteroids()
    {
        var untracked = S.UntrackedSpaceObjectCount();
        _report["openWithAsteroids"] = new Dictionary<string, object?> { ["untracked"] = untracked, ["selected"] = Flight.Tracking!.SelectedKey, ["focusBody"] = Flight.StationMap?.FocusBodyId, ["focusVessel"] = Flight.StationMap?.FocusVesselIndex };
        Check(untracked == 3, "the asteroids must still be in the world: " + untracked);
        Check(Flight.Tracking.SelectedKey is null && Flight.StationMap?.FocusBodyId == S.PadBodyId && Flight.StationMap.FocusVesselIndex < 0,
            "plan 755: the station must open on the home body, not on an asteroid or the first row");
    }

    private void CheckOverlaysHidden()
    {
        var visible = T.View.Overlays.Visible;
        _report["overlaysBeforeSurvey"] = new Dictionary<string, object?> { ["panelVisible"] = visible };
        Check(!visible, "the station's Overlays panel must stay hidden while no overlay is on offer");
    }

    private void CheckOverlaysShown()
    {
        var panel = T.View.Overlays;
        var row = panel.ButtonFor(MapView.ResourceOverlayId(MapView.AbundanceResource));
        var rect = panel.GetGlobalRect();
        var info = T.View.Panels[2].GetGlobalRect();
        var viewport = Flight.GetViewport().GetVisibleRect();
        _report["overlaysAfterSurvey"] = new Dictionary<string, object?>
        {
            ["panelVisible"] = panel.Visible, ["rows"] = panel.RowIds.ToArray(), ["rect"] = new[] { rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y },
            ["overlapsInfoPanel"] = rect.Intersects(info), ["insideViewport"] = viewport.Encloses(rect),
        };
        Check(panel.Visible && row is not null, "the station's Overlays panel must list the resource overlay once a body is surveyed");
        Check(!panel.RowIds.Contains(MapView.NetworkOverlayId), "the network row is not offered in the station (it draws no network lines)");
        Check(!rect.Intersects(info), "the Overlays panel must not overlap the info panel");
        Check(!rect.Intersects(T.View.Panels[3].GetGlobalRect()), "the Overlays panel must not overlap the bodies strip");
        Check(info.End.Y <= T.View.Panels[3].GetGlobalRect().Position.Y + 1f, "the info panel must still end above the bodies strip with the Overlays panel shown");
        Check(viewport.Encloses(rect), "the Overlays panel must lie inside the window");
    }

    private void CheckOverlaysSwitched()
    {
        var map = Flight.StationMap!;
        _report["overlaysPressed"] = new Dictionary<string, object?> { ["on"] = map.AbundanceOn, ["meshVisible"] = map.AbundanceMeshOf(S.PadBodyId)?.Visible };
        Check(!map.AbundanceOn && map.AbundanceMeshOf(S.PadBodyId) is { Visible: false }, "a press on the row must switch the overlay off in the station");
    }

    private Button FilterButton(TrackingFilter filter) => (Button)T.View.FilterRow.GetChild((int)filter);

    private static string Text(Node node, string child) => (node.FindChild(child, true, false) as Label)?.Text ?? "";

    private static string ClassText(Button row) => (row.FindChild("ClassPill", true, false)?.GetChild(0) as Label)?.Text ?? "";

    private void CompareRows(IReadOnlyList<VesselListEntry> expected, string what)
    {
        var drawn = T.View.RowButtons;
        Check(drawn.Count == expected.Count, $"{what}: {drawn.Count} rows drawn, the model has {expected.Count}");
        var mismatches = 0;
        foreach (var row in expected)
        {
            var key = T.KeyOf(row.Index)!;
            if (!drawn.TryGetValue(key, out var button))
            {
                mismatches++;
                continue;
            }
            var cls = TrackingStationModel.TypeText(row);
            if (Text(button, "Title") != row.Name || Text(button, "Subtitle") != TrackingStationModel.SubtitleText(row) || ClassText(button) != cls
                || (button.FindChild("ControlledPill", true, false) is not null) != row.IsControlled)
                mismatches++;
        }
        Check(mismatches == 0, $"{what}: {mismatches} of {expected.Count} rows differ from the model's texts");
        // The order drawn is the model's.
        var drawnOrder = new List<string>();
        foreach (var child in T.View.ListScroll.GetChild(0).GetChildren())
        {
            if (child is Button b)
                drawnOrder.Add(b.Name.ToString());
        }
        var expectedOrder = expected.Select(r => "Row_" + T.KeyOf(r.Index)).ToList();
        Check(drawnOrder.SequenceEqual(expectedOrder), $"{what}: the rows are not drawn in the model's order");
    }

    private void CheckList()
    {
        var list = S.VesselList();
        var modelRows = TrackingStationModel.Rows(list);
        var nonClamp = list.Count(r => r.Kind != VesselKind.GroundFixture);
        _report["list"] = new Dictionary<string, object?>
        {
            ["vesselListCount"] = list.Count, ["nonClampRows"] = nonClamp, ["rowsDrawn"] = T.View.RowButtons.Count, ["order"] = modelRows.Select(r => r.Name).ToArray(),
            ["filterTexts"] = T.View.FilterTexts.ToArray(), ["controlled"] = modelRows.Where(r => r.IsControlled).Select(r => r.Name).ToArray(),
        };
        Check(T.View.RowButtons.Count == nonClamp, $"the list has {T.View.RowButtons.Count} rows, the vessel list minus clamps is {nonClamp}");
        CompareRows(modelRows, "all");
        var counts = TrackingStationModel.Counts(modelRows);
        var expectedTexts = Enumerable.Range(0, TrackingStationModel.FilterCount).Select(i => TrackingStationModel.FilterLabel((TrackingFilter)i, counts[i])).ToArray();
        Check(T.View.FilterTexts.SequenceEqual(expectedTexts), "the filter buttons must read the model's counts: " + string.Join(", ", T.View.FilterTexts));
        Check(modelRows.Count(r => r.IsControlled) == 1 && modelRows.First(r => r.IsControlled).Name == Orbiter, "the orbiter is the one controlled row");
    }

    private void CheckFilter(TrackingFilter filter)
    {
        var rows = TrackingStationModel.Rows(S.VesselList());
        var expected = TrackingStationModel.Filter(rows, filter);
        var counts = TrackingStationModel.Counts(rows);
        CompareRows(expected, "filter " + filter);
        Check(T.Filter == filter, "the controller must hold the filter " + filter);
        Check(counts[(int)filter] == expected.Count, $"the count under {filter} ({counts[(int)filter]}) must equal the filtered rows ({expected.Count})");
        _report["filter-" + filter] = new Dictionary<string, object?>
        {
            ["rowsDrawn"] = T.View.RowButtons.Count, ["modelCount"] = expected.Count, ["denominator"] = rows.Count, ["names"] = expected.Select(r => r.Name).ToArray(),
        };
    }

    private void CheckSelectionSurvivesRefresh()
    {
        var before = T.SelectedKey;
        var index = T.SelectedIndex;
        T.Refresh(force: true);
        _report["selectionSurvives"] = new Dictionary<string, object?> { ["before"] = before, ["after"] = T.SelectedKey, ["drawn"] = T.View.SelectedKey };
        Check(before is not null && T.SelectedKey == before && T.View.SelectedKey == before && T.SelectedIndex == index, "the selection must survive a refresh");
    }

    // ---- E: select, focus, click ---------------------------------------------------------------------------------------------------

    private double FocusDistance(int index)
    {
        var map = Flight.StationMap!;
        S.TryVesselInertialPosition(index, out var position);
        return (map.Origin - position).Magnitude;
    }

    private void CheckSelectedRow()
    {
        var index = IndexOf(Debris);
        var map = Flight.StationMap!;
        var distance = FocusDistance(index);
        var lineNodes = map.LineNodes;
        var widthSelected = lineNodes.TryReadWidth(OrbitLineKind.Vessel, index, map.Camera.GlobalPosition, out var wSel, out var dSel);
        var other = IndexOf(Orbiter);
        var widthOther = lineNodes.TryReadWidth(OrbitLineKind.Vessel, other, map.Camera.GlobalPosition, out var wOther, out var dOther);
        // Pixel width = width / distance, so compare the width per distance.
        var ratio = widthSelected && widthOther ? (wOther / dOther) / (wSel / dSel) : double.NaN;
        _report["selectedRow"] = new Dictionary<string, object?>
        {
            ["selectedKey"] = T.SelectedKey, ["focusVesselIndex"] = map.FocusVesselIndex, ["expectedIndex"] = index, ["focusDistanceMetres"] = distance,
            ["emphasised"] = lineNodes.EmphasisedVessel, ["otherLineWidthRatio"] = ratio, ["infoTitle"] = T.View.InfoTitleShown,
        };
        Check(T.SelectedKey == KeyOfName(Debris) && T.View.SelectedKey == T.SelectedKey, "the pressed row must be selected");
        Check(map.FocusVesselIndex == index && map.FocusBodyId < 0, "selecting a row must set the map's focus index to that vessel");
        Check(distance < 1000.0, $"the camera target must be on the vessel (map distance {distance:F1} m, limit 1000 m)");
        Check(lineNodes.EmphasisedVessel == index, "the selected vessel's orbit line must be the emphasised one");
        Check(widthSelected && widthOther && ratio < 0.75 && ratio > 0.45, $"another vessel's line must be thinner than the selected one's (ratio {ratio:F2}, expected about {UiThemeRatio():F2})");
        Check(T.View.InfoTitleShown == Debris, "the info panel must name the selected vessel");
    }

    private static double UiThemeRatio() => Ui.UiTheme.StationOtherOrbitWidth;

    private Vector2 _clickPoint;
    private string _clickTarget = "";

    private void ClickAnotherMarker()
    {
        var map = Flight.StationMap!;
        var size = Flight.GetViewport().GetVisibleRect().Size;
        var rects = T.View.Panels.Select(p => p.GetGlobalRect().Grow(6f)).ToList();
        var selected = T.SelectedIndex;
        var best = (Key: "", Point: new Vector2(-1, -1), Distance: -1.0);
        foreach (var pair in map.Markers.Screen)
        {
            if (!pair.Key.StartsWith('v') || !int.TryParse(pair.Key.AsSpan(1), out var index) || index == selected || index < 0 || index >= S.VesselCount)
                continue;
            var p = pair.Value;
            if (p.X < 10 || p.Y < 10 || p.X > size.X - 10 || p.Y > size.Y - 10 || rects.Any(r => r.HasPoint(p)))
                continue;
            // Far from the other dots, so the nearest-dot pick is unambiguous.
            var nearest = map.Markers.Screen.Where(o => o.Key != pair.Key && o.Key.StartsWith('v')).Select(o => o.Value.DistanceTo(p)).DefaultIfEmpty(1000.0).Min();
            if (nearest > best.Distance)
                best = (pair.Key, p, nearest);
        }
        _clickPoint = best.Point;
        _clickTarget = best.Key;
        _expectedFocusKey = best.Key.Length > 1 && int.TryParse(best.Key.AsSpan(1), out var i2) ? T.KeyOf(i2) ?? "" : "";
        _report["markerClick"] = new Dictionary<string, object?> { ["marker"] = best.Key, ["point"] = new[] { best.Point.X, best.Point.Y }, ["nearestOtherDot"] = best.Distance, ["expectedKey"] = _expectedFocusKey };
        if (best.Distance < 0)
        {
            Check(false, "a marker to click must be on screen and free of panels");
            return;
        }
        FlowCheckInput.Click(Flight.GetViewport(), best.Point);
    }

    private void CheckMarkerClick()
    {
        var map = Flight.StationMap!;
        Check(_expectedFocusKey.Length > 0 && T.SelectedKey == _expectedFocusKey, $"a click on the marker {_clickTarget} must select the same row ({T.SelectedKey} vs {_expectedFocusKey})");
        Check(T.View.SelectedKey == T.SelectedKey && map.FocusVesselIndex == T.SelectedIndex, "the list's selection and the map's focus must agree after a marker click");
        Check(FocusDistance(map.FocusVesselIndex) < 1000.0, "the camera must be on the clicked vessel");
    }

    // ---- F: info, Ap/Pe -------------------------------------------------------------------------------------------------------------

    private void CheckInfoOrbiting()
    {
        var map = Flight.StationMap!;
        var index = IndexOf(Orbiter);
        var vessel = S.World.Vessels[index].Vessel;
        var body = S.World.Bodies.First(b => b.Id == vessel.DominantBodyId);
        var radius = body.EquatorialRadius ?? 0.0;
        var el = vessel.Elements;
        // The sim's elements, independently: the apsis radii of the ellipse less the body's radius.
        var apSim = TwoBody.ApoapsisRadius(el.SemiMajorAxis, el.Eccentricity) - radius;
        var peSim = TwoBody.PeriapsisRadius(el.SemiMajorAxis, el.Eccentricity) - radius;
        var periodSim = TwoBody.Period(body.Mu, el.SemiMajorAxis);
        var info = S.TrackingInfoFor(index)!;
        var lines = T.View.InfoLinesShown.ToDictionary(l => l.Caption, l => l.Value);
        // The map's pills: what the sampler labelled (the pill is drawn from it), and the pill on screen when its point is in view.
        var markers = map.LastSet.Markers.Where(m => m.VesselIndex == index).ToList();
        var pillAp = markers.FirstOrDefault(m => m.Kind == OrbitMarkerKind.Apoapsis).Label ?? "";
        var pillPe = markers.FirstOrDefault(m => m.Kind == OrbitMarkerKind.Periapsis).Label ?? "";
        var shownAp = map.Markers.Texts.TryGetValue("ap", out var apText) ? apText : null;
        var shownPe = map.Markers.Texts.TryGetValue("pe", out var peText) ? peText : null;
        var errAp = Math.Abs(info.ApoapsisAltitudeMetres!.Value - apSim) / Math.Max(1.0, Math.Abs(apSim));
        var errPe = Math.Abs(info.PeriapsisAltitudeMetres!.Value - peSim) / Math.Max(1.0, Math.Abs(peSim));
        var errPeriod = Math.Abs(info.PeriodSeconds!.Value - periodSim) / periodSim;
        _report["infoOrbiting"] = new Dictionary<string, object?>
        {
            ["lines"] = lines, ["pillAp"] = pillAp, ["pillPe"] = pillPe, ["shownAp"] = shownAp, ["shownPe"] = shownPe, ["apSim"] = apSim, ["peSim"] = peSim, ["periodSim"] = periodSim, ["apRelError"] = errAp, ["peRelError"] = errPe,
            ["periodRelError"] = errPeriod, ["pillsOnScreen"] = map.Markers.Screen.ContainsKey("ap") && map.Markers.Screen.ContainsKey("pe"),
        };
        Check(errAp < 1e-3 && errPe < 1e-3 && errPeriod < 1e-3, $"the panel's Ap, Pe and period must equal the sim's within 0.1 % ({errAp:E2}, {errPe:E2}, {errPeriod:E2})");
        Check(shownAp is null || shownAp == pillAp, "a pill on screen says what the sampler labelled");
        Check(shownPe is null || shownPe == pillPe, "a pill on screen says what the sampler labelled");
        Check(pillAp == "Ap " + lines.GetValueOrDefault("Apoapsis") && pillPe == "Pe " + lines.GetValueOrDefault("Periapsis"),
            $"the map's pills ('{pillAp}', '{pillPe}') must say what the panel does ('{lines.GetValueOrDefault("Apoapsis")}', '{lines.GetValueOrDefault("Periapsis")}')");
        Check(lines.ContainsKey("Inclination") && lines.ContainsKey("Eccentricity") && lines.ContainsKey("Speed") && lines.ContainsKey("Period"), "the panel must list inclination, eccentricity, speed and period");
        Check(!lines.ContainsKey("Altitude"), "an orbiting vessel shows no altitude row");
        Check(Math.Abs(info.InclinationDegrees - el.InclinationDegrees) < 1e-9, "the panel's inclination is the elements'");
        // A planned orbit never appears in the station.
        Check(map.LastSet.NodeMarkers.Count == 0 && map.LastSet.PlannedMarkers.Count == 0, "the station draws no manoeuvre nodes");
        Check(map.Arrows.Arrows.Count == 0, "the station draws no burn arrows (read " + map.Arrows.Arrows.Count + ")");
    }

    private void CheckInfoLanded()
    {
        var map = Flight.StationMap!;
        var index = IndexOf(PadCraft);
        var lines = T.View.InfoLinesShown.ToDictionary(l => l.Caption, l => l.Value);
        var hasLine = map.LineNodes.TryReadCentreLine(OrbitLineKind.Vessel, index, out _, out _, out _);
        var hasDot = map.Markers.Screen.ContainsKey(MapView.StationKey(index));
        _report["infoLanded"] = new Dictionary<string, object?> { ["lines"] = lines, ["orbitLine"] = hasLine, ["groundDot"] = hasDot, ["apPill"] = map.Markers.Screen.ContainsKey("ap") };
        Check(lines.ContainsKey("Altitude") && !lines.ContainsKey("Apoapsis") && !lines.ContainsKey("Periapsis"), "a landed vessel shows its altitude and no orbit");
        Check(lines.GetValueOrDefault("Situation") == "landed", "the landed craft's situation reads landed");
        Check(!hasLine, "a landed vessel has no orbit line");
        Check(hasDot, "a landed vessel has its dot on the map");
        Check(!map.Markers.Screen.ContainsKey("ap") && !map.Markers.Screen.ContainsKey("pe"), "a landed vessel has no Ap/Pe pills");
    }

    // ---- F2: the target (Plan 416) --------------------------------------------------------------------------------------------------

    private void CheckTargetOffered()
    {
        var row = T.VisibleRows.First(r => r.Name == Debris);
        var offered = T.View.TargetButton.Text == "Set as target" && !T.View.TargetButton.Disabled && TrackingStationRules.Target(row) is null;
        // The vessel the player flies cannot target itself: the button is refused with its reason.
        var controlled = T.VisibleRows.First(r => r.IsControlled);
        var refusal = TrackingStationRules.Target(controlled);
        _report["targetOffered"] = new Dictionary<string, object?> { ["button"] = T.View.TargetButton.Text, ["enabled"] = !T.View.TargetButton.Disabled, ["controlledRefusal"] = refusal };
        Check(offered, "Set as target is offered for another vessel");
        Check(refusal == "this is the vessel you fly", "the controlled vessel is refused as a target with its reason");
    }

    private void CheckVesselTargeted()
    {
        var index = IndexOf(Debris);
        var ok = S.TargetVesselIndex == index && S.TargetBodyId is null && T.View.TargetButton.Text == "Clear target";
        _report["vesselTargeted"] = new Dictionary<string, object?> { ["target"] = S.TargetVesselIndex, ["expected"] = index, ["button"] = T.View.TargetButton.Text };
        Check(ok, "Set as target on the selected vessel makes it the target and the button reads Clear target");
    }

    private void CheckTargetCleared()
    {
        _report["targetCleared"] = new Dictionary<string, object?> { ["kind"] = S.TargetKind.ToString() };
        Check(S.TargetKind == TargetKind.None, "Clear target drops the target");
    }

    private void TargetBodyStart()
    {
        T.FocusBody(S.PadBodyId);
        Press(T.View.BodyTargetButton);
    }

    private void CheckBodyTargeted()
    {
        var name = S.TargetName;
        _report["bodyTargeted"] = new Dictionary<string, object?> { ["body"] = S.TargetBodyId, ["expected"] = S.PadBodyId, ["panel"] = T.View.BodyPanelTitle, ["button"] = T.View.BodyTargetButton.Text, ["name"] = name };
        Check(S.TargetBodyId == S.PadBodyId, "Set as target on the focused body makes it the target");
        Check(T.View.BodyPanelTitle == name && T.View.BodyTargetButton.Text == "Clear target", "the body panel names it and offers Clear target");
    }

    private void CheckActions()
    {
        // Every row: the buttons are enabled exactly as the shared rules say, a refusal is the button's tooltip.
        var errors = 0;
        var table = new List<Dictionary<string, object?>>();
        foreach (var row in T.VisibleRows.ToList())
        {
            T.Select(T.KeyOf(row.Index)!);
            var recoverRefusal = TrackingStationRules.Recover(row, S.PadBodyId);
            var flyRefusal = TrackingStationRules.Fly(row);
            var terminateRefusal = TrackingStationRules.Terminate(row);
            var view = T.View;
            var ok = view.RecoverButton.Disabled == (recoverRefusal is not null) && view.FlyButton.Disabled == (flyRefusal is not null)
                && view.TerminateButton.Disabled == (terminateRefusal is not null)
                && (recoverRefusal is null || view.RecoverButton.TooltipText == recoverRefusal)
                && (flyRefusal is null || view.FlyButton.TooltipText == flyRefusal);
            if (!ok)
                errors++;
            table.Add(new Dictionary<string, object?> { ["name"] = row.Name, ["recover"] = recoverRefusal ?? "offered", ["fly"] = flyRefusal ?? "offered", ["terminate"] = terminateRefusal ?? "offered" });
        }
        _report["actionsByRow"] = table;
        Check(errors == 0, $"{errors} rows have buttons that differ from the shared rules");
        // Plan 1544: no standing refusal text under the buttons; the tooltip alone carries it.
        var standing = T.View.FindChild("Reasons", true, false) is not null;
        _report["standingReasonsNode"] = standing;
        Check(!standing, "the info panel must not show a standing refusal text (plan 1544)");
        var offered = T.VisibleRows.Where(r => TrackingStationRules.Recover(r, S.PadBodyId) is null).Select(r => r.Name).ToArray();
        _report["recoverOffered"] = offered;
        Check(offered.Length == 1 && offered[0] == PadCraft, $"Recover must be offered only for the pad craft, the one thing landed on the home body: {string.Join(", ", offered)}");
    }

    // ---- G: bodies and keys ---------------------------------------------------------------------------------------------------------

    private void BodiesStart()
    {
        var map = Flight.StationMap!;
        var rows = new List<Dictionary<string, object?>>();
        var inside = 0;
        foreach (var (id, name, depth) in T.BodyOrder)
        {
            Press(T.View.BodyButtons[id]);
            // The focus is applied now; the camera's distance after the next update is read in the check step.
            rows.Add(new Dictionary<string, object?> { ["body"] = name, ["id"] = id, ["depth"] = depth, ["focusBodyId"] = map.FocusBodyId });
            Check(map.FocusBodyId == id, $"the body button {name} must focus it");
            var radius = S.World.Bodies.First(b => b.Id == id).EquatorialRadius ?? 0.0;
            if (map.Camera.OrbitMetres < radius - 1.0)
                inside++;
        }
        _report["bodies"] = rows;
        _report["bodiesCameraInside"] = inside;
        Check(inside == 0, $"the camera must never be inside a focused body ({inside} of {T.BodyOrder.Count})");
        Check(T.View.SelectedKey is null, "focusing a body clears the list's selection");
        // The order is a planet and then its moons.
        var order = T.BodyOrder;
        var okOrder = order.Select((b, i) => (b, i)).All(t => t.b.Depth == 0 || t.i > 0 && order[t.i - 1].Depth >= t.b.Depth - 1);
        Check(okOrder, "moons must follow their planet in the strip");
        Press(T.View.BodyButtons[S.PadBodyId]);
    }

    private readonly List<string> _cycleSeen = new();
    private List<string> _cycleSlots = new();
    private int _cycleStart;

    private string FocusSlot()
    {
        var map = Flight.StationMap!;
        return map.FocusBodyId >= 0 ? "body:" + map.FocusBodyId : T.SelectedKey is { } k ? "row:" + k : "none";
    }

    private void CycleStart()
    {
        // The shared order: the bodies as the strip has them, then the visible rows; from the focused home body ] goes to the next slot.
        _cycleSlots = new List<string>();
        foreach (var b in T.BodyOrder)
            _cycleSlots.Add("body:" + b.Id);
        foreach (var r in T.VisibleRows)
            _cycleSlots.Add("row:" + T.KeyOf(r.Index));
        _cycleStart = _cycleSlots.IndexOf("body:" + S.PadBodyId);
        _cycleSeen.Clear();
    }

    /// <summary>Presses a key, waits two frames (a key reaches the scene on the next frame), and records where the focus is.</summary>
    private void CycleKey(Key key)
    {
        DoThenWait(() => PressKey(key), 2);
        Do(() => _cycleSeen.Add(FocusSlot()));
    }

    private void CheckCycleIntoRows()
    {
        var first = "row:" + T.KeyOf(T.VisibleRows[0].Index);
        var last = "body:" + T.BodyOrder[^1].Id;
        _report["cycleIntoRows"] = new Dictionary<string, object?> { ["seen"] = _cycleSeen.ToArray(), ["expected"] = new[] { first, last } };
        Check(_cycleSeen.Count == 2 && _cycleSeen[0] == first && _cycleSeen[1] == last, "] from the last body must reach the first row and [ must come back");
    }

    private void CheckCycle()
    {
        // Forward four places, then back four (the last of those is the start).
        var expected = new List<string>();
        for (var step = 1; step <= 4; step++)
            expected.Add(_cycleSlots[(_cycleStart + step) % _cycleSlots.Count]);
        for (var step = 3; step >= 0; step--)
            expected.Add(_cycleSlots[(_cycleStart + step) % _cycleSlots.Count]);
        var errors = expected.Where((e, i) => i >= _cycleSeen.Count || _cycleSeen[i] != e).Count();
        _report["cycle"] = new Dictionary<string, object?> { ["slots"] = _cycleSlots.Count, ["start"] = _cycleSlots[_cycleStart], ["seen"] = _cycleSeen.ToArray(), ["expected"] = expected.ToArray(), ["errors"] = errors };
        Check(errors == 0, $"] and [ must walk the bodies and rows in the shared order ({errors} steps off)");
    }

    // ---- plan 725 -------------------------------------------------------------------------------------------------------------------

    private void CheckWarpKey(string what, double expected)
    {
        _report["warpKey_" + what] = new Dictionary<string, object?> { ["rate"] = Flight.HubWarp, ["expected"] = expected, ["barLabel"] = T.View.WarpBar.StateText };
        Check(Math.Abs(Flight.HubWarp - expected) < 1e-9, $"the {what} warp key must give {expected}x in the station (at {Flight.HubWarp}x)");
        Check(T.View.WarpBar.StateText == Ui.TimeWarpBar.RateLabel(expected), $"the bar must show {expected}x after the {what} key");
    }

    private readonly List<object> _zoomRows = new();

    /// <summary>Plan 726: how many separate sea-coloured patches under 40 px across (at quarter resolution, 10x10 cells at most) the map area of a picture holds. Sea is blue well over red and green (the globe's own test). Both pictures of a shore reported
    /// 20 or more small patches before the fix, where single texels of sea showed inland as crosses; the report carries the number.</summary>
    private static int CountSeaSpecks(Image image)
    {
        var w = image.GetWidth() / 4;
        var h = image.GetHeight() / 4;
        var sea = new bool[w * h];
        // The map's own area, clear of the panels, as fractions of the picture: the harness window is 1152x648 where the panels take far more of the width than at 1920x1080
        // (plan 779: fixed pixel bounds from a 1920x1080 window put the panels' dark blue fills in the count and the picture's edge inside the area).
        var left = (int)(image.GetWidth() * 0.36);
        var right = (int)(image.GetWidth() * 0.70);
        var top = (int)(image.GetHeight() * 0.16);
        var bottom = (int)(image.GetHeight() * 0.84);
        var areaScale = Math.Pow(image.GetHeight() / 1080.0, 2.0);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (x * 4 < left || x * 4 > right || y * 4 < top || y * 4 > bottom)
                    continue;
                var c = image.GetPixel(x * 4, y * 4);
                sea[y * w + x] = c.B - Math.Max(c.R * 1.5f, c.G) > 0.03f;
            }
        }
        var seen = new bool[w * h];
        var specks = 0;
        var stack = new Stack<int>();
        for (var start = 0; start < sea.Length; start++)
        {
            if (!sea[start] || seen[start])
                continue;
            var area = 0;
            var touchesEdge = false;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                area++;
                var x = i % w;
                var y = i / w;
                if (x * 4 <= left + 4 || x * 4 >= right - 4 || y * 4 <= top + 4 || y * 4 >= bottom - 4)
                    touchesEdge = true;
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        continue;
                    var n = ny * w + nx;
                    if (sea[n] && !seen[n])
                    {
                        seen[n] = true;
                        stack.Push(n);
                    }
                }
            }
            if (area <= 100 * areaScale && !touchesEdge)
                specks++;
        }
        return specks;
    }

    /// <summary>Plan 726: aims the station camera at a point of the home body (elevation-map latitude and longitude, degrees), zooms to the closest a body allows, takes a picture and checks no name sits over the disc.</summary>
    private void CoastShot(string name, double latDegrees, double lonDegrees)
    {
        Do(() =>
        {
            if (Flight.StationMap!.AbundanceOn)
                Press(T.View.Overlays.ButtonFor(MapView.ResourceOverlayId(MapView.AbundanceResource)));
        });
        WaitFrames(3);
        Do(() =>
        {
            var unit = Periapsis.Sim.Frames.BodyFixedFrame.FromElevationSpherical(latDegrees * Math.PI / 180.0, lonDegrees * Math.PI / 180.0, 1.0);
            Flight.StationMap!.AimAtWaypoints(S.PadBodyId, new[] { unit });
        });
        WaitFrames(3);
        for (var i = 0; i < 12; i++)
        {
            Do(() => Flight.StationMap!.Zoom(+1));
            WaitFrames(1);
        }
        WaitFrames(30);
        Do(() =>
        {
            var map = Flight.StationMap!;
            var disc = map.BodyDiscPixels(map.SphereRoot(S.PadBodyId));
            var label = map.BodyNames.TryGetValue(S.PadBodyId, out var n) ? n : "";
            var specks = CountSeaSpecks(map.GetViewport().GetTexture().GetImage());
            _report[name] = new { disc, label, seaSpecks = specks };
            Check(specks <= 6, $"{name}: {specks} separate specks of sea under 40 px in the map area (the coast's crosses and dashes); at most 6");
            if (label.Length > 0 && !MapCameraRules.HoverNameAllowed(disc, map.GetViewport().GetVisibleRect().Size.Y))
                Fail($"{name}: the home body's name \"{label}\" is shown with the disc {disc:F0} px in a view {map.GetViewport().GetVisibleRect().Size.Y:F0} px high");
            Shot("tracking-" + name);
        });
    }

    /// <summary>Zooms in a notch at a time on the home body (or the orbiter) and records, per notch, the disc and the name its marker carries; a name is allowed only with the disc's whole edge on screen.</summary>
    private void ZoomSweep(bool onVessel)
    {
        _steps.Add(() =>
        {
            if (onVessel)
                Press(T.View.RowButtons[KeyOfName(Orbiter)]);
            else
                T.FocusBody(S.PadBodyId);
            _zoomRows.Clear();
            return true;
        });
        WaitFrames(3);
        for (var i = 0; i < 70; i++)
        {
            Do(() => Flight.StationMap!.Zoom(+1));
            WaitFrames(2);
            Do(() =>
            {
                var map = Flight.StationMap!;
                var root = map.SphereRoot(S.PadBodyId);
                var disc = map.BodyDiscPixels(root);
                var name = map.BodyNames.TryGetValue(S.PadBodyId, out var n) ? n : "";
                var camera = map.GetViewport().GetCamera3D();
                var behind = camera.IsPositionBehind(root.Position);
                var centre = behind ? new Vector2(-1e6f, -1e6f) : camera.UnprojectPosition(root.Position);
                var width = map.GetViewport().GetVisibleRect().Size.X;
                _zoomRows.Add(new { disc, name, centreX = centre.X, behind });
                if (name.Length > 0 && (behind || centre.X + disc > width || !MapCameraRules.HoverNameAllowed(disc, map.GetViewport().GetVisibleRect().Size.Y)))
                    Fail($"the home body's name \"{name}\" is shown over its disc ({disc:F0} px, centre {centre.X:F0}, view {width:F0}, vessel focus {onVessel})");
            });
        }
        Do(() => _report[onVessel ? "zoomSweepVessel" : "zoomSweepBody"] = _zoomRows.ToList());
    }

    // ---- H: warp --------------------------------------------------------------------------------------------------------------------

    private double _elementsSmaBefore, _elementsEBefore, _incBefore, _utBeforeWarp;

    private void WarpStart()
    {
        var vessel = S.World.Vessels[IndexOf(Orbiter)].Vessel;
        _elementsSmaBefore = vessel.Elements.SemiMajorAxis;
        _elementsEBefore = vessel.Elements.Eccentricity;
        _incBefore = vessel.Elements.Inclination;
        _utBeforeWarp = S.UniversalTime;
    }

    /// <summary>Climbs or descends the bar's ladder with its own step buttons, one press every other frame (the bar knows the rate in force only after a frame), until the rate is <paramref name="rate"/>.</summary>
    private void WarpTo(double rate) => _steps.Add(() =>
    {
        if (Math.Abs(Flight.HubWarp - rate) < 1e-9)
            return true;
        if (_frames % 2 == 0)
            Press(T.View.WarpBar.Step(Flight.HubWarp < rate ? +1 : -1));
        if (_stepSeconds > 30.0)
        {
            Fail($"the warp bar did not reach {rate}x (at {Flight.HubWarp}x)");
            return true;
        }
        return false;
    });

    private void StartTrace()
    {
        _utTrace.Clear();
        _tracing = true;
    }

    private void CheckWarp()
    {
        _tracing = false;
        var trace = _utTrace.Skip(1).ToList();
        var first = trace.First();
        var last = trace.Last();
        var expected = Flight.HubWarp * trace.Take(trace.Count - 1).Sum(t => t.Delta);
        var actual = last.Ut - first.Ut;
        var relative = Math.Abs(actual - expected) / Math.Max(1.0, expected);
        var vessel = S.World.Vessels[IndexOf(Orbiter)].Vessel;
        var elementsChange = Math.Max(Math.Abs(vessel.Elements.SemiMajorAxis - _elementsSmaBefore) / _elementsSmaBefore,
            Math.Max(Math.Abs(vessel.Elements.Eccentricity - _elementsEBefore), Math.Abs(vessel.Elements.Inclination - _incBefore)));
        _report["warp100"] = new Dictionary<string, object?>
        {
            ["rate"] = Flight.HubWarp, ["frames"] = trace.Count, ["utAdvanced"] = actual, ["expected"] = expected, ["relativeError"] = relative, ["elementsChange"] = elementsChange,
            ["barLabel"] = T.View.WarpBar.StateText, ["clockText"] = TrackingStationModel.FormatUniversalTime(S.UniversalTime),
        };
        Check(relative < 0.03, $"UT must advance by rate times wall time ({actual:F1} s against {expected:F1} s, {relative:P2})");
        Check(elementsChange < 1e-9, $"warp must not change the vessel's elements ({elementsChange:E2})");
        Check(T.View.WarpBar.StateText == Ui.TimeWarpBar.RateLabel(100.0), "the bar must show the rate in force");
        Check(S.UniversalTime > _utBeforeWarp + 100.0, "time must have passed");
    }

    private void CheckWarp1000()
    {
        _tracing = false;
        var trace = _utTrace.Skip(1).ToList();
        var expected = Flight.HubWarp * trace.Take(trace.Count - 1).Sum(t => t.Delta);
        var actual = trace.Last().Ut - trace.First().Ut;
        var relative = Math.Abs(actual - expected) / Math.Max(1.0, expected);
        _report["warp1000"] = new Dictionary<string, object?> { ["rate"] = Flight.HubWarp, ["frames"] = trace.Count, ["utAdvanced"] = actual, ["expected"] = expected, ["relativeError"] = relative };
        Check(Math.Abs(Flight.HubWarp - 1000.0) < 1e-9, "the bar must reach 1000x");
        Check(relative < 0.03, $"UT must advance by the rail rate times wall time ({actual:F1} against {expected:F1})");
    }

    private double _utBeforeRefusal;
    private double _rateBeforeRefusal;

    private void WarpRefusalStart()
    {
        // Control goes to the low flyer (in the air): a rail rate is refused for it.
        var flyerIndex = IndexOf(Flyer);
        var flyerRefusal = S.SwitchControlTo(flyerIndex);
        Check(flyerRefusal is null, $"control must move to the low flyer (index {flyerIndex}, refused: {flyerRefusal}, vessels: {string.Join("|", S.World.Vessels.Select(v => v.Vessel.Name + ":" + v.Kind))})");
        _utBeforeRefusal = S.UniversalTime;
        _rateBeforeRefusal = Flight.HubWarp;
    }

    private void CheckWarpRefusal()
    {
        _report["warpRefusal"] = new Dictionary<string, object?>
        {
            ["rateBefore"] = _rateBeforeRefusal, ["rateAfter"] = Flight.HubWarp, ["barState"] = T.View.WarpBar.StateText, ["showsRefusal"] = T.View.WarpBar.ShowsRefusal,
            ["utChange"] = S.UniversalTime - _utBeforeRefusal,
        };
        Check(T.View.WarpBar.ShowsRefusal, "a refused rate must show the refusal on the bar");
        Check(Flight.HubWarp <= TimeWarp.PhysicsMaxRate + 1e-9, "a refused rate keeps a physics rate");
        // Control goes back to the orbiter for the rest of the script.
        var backRefusal = S.SwitchControlTo(IndexOf(Orbiter));
        Check(backRefusal is null, $"control must return to the orbiter (refused: {backRefusal})");
    }

    // ---- I: terminate -----------------------------------------------------------------------------------------------------------------

    private void TerminateAskPerson()
    {
        RecordViewBody();
        Press(T.View.TerminateButton);
    }

    /// <summary>Plan 2070: the body the camera is at when Terminate is pressed (the selected vessel's), checked after the removal.</summary>
    private void RecordViewBody() => _viewBodyBefore = Flight.StationMap?.CameraBodyId ?? -1;

    /// <summary>
    /// Plan 2070: after a removal the camera stays on the body it was at: no vessel is focused, the strip's body is the one before, and no row is selected.
    /// <paramref name="otherThanHome"/> asks that the vessel was around another body than the home body (the craft on the moon).
    /// </summary>
    private void CheckFocusBodyKept(string what, bool otherThanHome = false)
    {
        var map = Flight.StationMap!;
        _report["focusKept-" + what] = new Dictionary<string, object?>
        {
            ["before"] = _viewBodyBefore, ["home"] = S.PadBodyId, ["focusBodyId"] = map.FocusBodyId, ["cameraBodyId"] = map.CameraBodyId,
            ["focusVesselIndex"] = map.FocusVesselIndex, ["selected"] = T.SelectedKey,
        };
        Check(_viewBodyBefore >= 0 && (!otherThanHome || _viewBodyBefore != S.PadBodyId), $"{what} must be around another body than the home body for this check (body {_viewBodyBefore})");
        Check(map.FocusVesselIndex < 0 && map.FocusBodyId == _viewBodyBefore && map.CameraBodyId == _viewBodyBefore,
            $"terminating {what} must keep the camera on its body {_viewBodyBefore}, not another vessel (read body {map.FocusBodyId}, camera {map.CameraBodyId}, vessel {map.FocusVesselIndex})");
        Check(T.SelectedKey is null && T.View.SelectedKey is null, $"terminating {what} must select no other vessel");
    }

    private void CheckConfirmOpen()
    {
        var dialog = T.OpenConfirm;
        _report["terminateConfirm"] = new Dictionary<string, object?> { ["open"] = dialog is not null, ["text"] = dialog?.Message };
        Check(dialog is not null, "Terminate must open a confirm");
        Check(dialog?.Message.Contains("back in the roster at once") == true, "in sandbox the confirm must say the crew are back at once");
        _countBefore = S.VesselCount;
        _persistentBefore = File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath) : "";
        _persistentTime = File.Exists(PersistentPath) ? File.GetLastWriteTimeUtc(PersistentPath) : DateTime.MinValue;
        Check(S.VesselCount == _countBefore && S.RemovalCount == 0, "nothing is removed before the confirm is answered");
    }

    private void CheckCancelled()
    {
        _report["cancel"] = new Dictionary<string, object?> { ["vessels"] = S.VesselCount, ["before"] = _countBefore, ["rows"] = T.Rows.Count, ["removals"] = S.RemovalCount };
        Check(T.OpenConfirm is null, "Cancel must close the confirm");
        Check(S.VesselCount == _countBefore && S.RemovalCount == 0 && T.Rows.Count == TrackingStationModel.Rows(S.VesselList()).Count, "Cancel must change nothing");
        Check(S.World.Roster.Find(S.World.Vessels[IndexOf(Person)].Crew!.Values.SelectMany(n => n).First())!.Status == CrewStatus.Eva, "Cancel leaves the person outside");
    }

    private void CheckTerminatedPerson()
    {
        var names = S.World.Vessels.Select(v => v.Vessel.Name).ToList();
        var record = S.LastRemoval;
        var eva = record?.Crew.FirstOrDefault() ?? "";
        var member = S.World.Roster.Find(eva);
        var text = File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath) : "";
        var written = File.Exists(PersistentPath) ? File.GetLastWriteTimeUtc(PersistentPath) : DateTime.MinValue;
        var map = Flight.StationMap!;
        var lineLeft = map.LastSet.Lines.Any(l => l.Kind == OrbitLineKind.Vessel && l.OwnerId >= S.VesselCount);
        _report["terminatedPerson"] = new Dictionary<string, object?>
        {
            ["vessels"] = S.VesselCount, ["before"] = _countBefore, ["removed"] = record?.Name, ["crew"] = record?.Crew.ToArray(), ["crewStatus"] = member?.Status.ToString(),
            ["respawnAt"] = member?.RespawnAtUt, ["ut"] = S.UniversalTime, ["rows"] = T.Rows.Count, ["selected"] = T.SelectedKey, ["focusIndex"] = map.FocusVesselIndex,
            ["saveWritten"] = written != _persistentTime, ["saveHasVessel"] = text.Contains(Person), ["saveHadVessel"] = _persistentBefore.Contains(Person),
            ["saveHasMissing"] = text.Contains("inactiveTimeEnd"), ["notice"] = T.View.Notice.Current,
        };
        Check(S.VesselCount == _countBefore - 1 && !names.Contains(Person), "Confirm must remove exactly the person");
        Check(names.Contains(Orbiter) && names.Contains(PadCraft) && names.Contains(Debris), "the other vessels stay");
        Check(member is { Status: CrewStatus.Available, RespawnAtUt: null }, "in sandbox the person is back in the roster at once, with no return time");
        Check(T.Rows.Count == TrackingStationModel.Rows(S.VesselList()).Count && T.Rows.All(r => r.Name != Person) && !T.View.RowButtons.ContainsKey("Eva Tester#0"), "the list must update");
        CheckFocusBodyKept("the person");
        Check(!lineLeft, "no orbit line may remain for a removed index");
        Check(written != _persistentTime && !text.Contains(Person) && _persistentBefore.Length >= 0 && text.Contains(PadCraft), "the autosave must hold no such vessel and still hold the others");
        Check(!text.Contains("inactiveTimeEnd"), "in sandbox the save carries no missing crew");
        Check(T.View.Notice.Current?.Contains("terminated") == true, "a message says what was terminated");
    }

    // ---- P: rename, retype, game mode (plan 344) ------------------------------------------------------------------------------------------

    private Dictionary<string, object?> _renameBefore = new();

    private static (int Craft, int Debris) CraftDebrisCounts(IReadOnlyList<VesselListEntry> rows)
    {
        var counts = TrackingStationModel.Counts(rows);
        return (counts[(int)TrackingFilter.Craft], counts[(int)TrackingFilter.Debris]);
    }

    private void RenameStart()
    {
        var view = T.View;
        var (craft, debris) = CraftDebrisCounts(T.Rows);
        _renameBefore = new Dictionary<string, object?> { ["craft"] = craft, ["debris"] = debris, ["index"] = T.SelectedIndex, ["title"] = view.InfoTitleShown };
        _report["renameStart"] = new Dictionary<string, object?>
        {
            ["title"] = view.InfoTitleShown, ["selectorShown"] = view.TypeSelectorShown, ["typeLit"] = view.TypeLit, ["renameButtonVisible"] = view.RenameButton.Visible,
            ["typeButtons"] = view.TypeButtons.Keys.ToArray(),
        };
        Check(view.InfoTitleShown == Lander && view.TypeSelectorShown && view.TypeLit == "Ship" && view.RenameButton.Visible, "a craft shows its name editable and the type selector with Ship lit");
        Check(view.TypeButtons.Keys.SequenceEqual(VesselTypes.Choices), "the selector has one button per type of the shared list");
        Check(T.RenameDialog is null, "no rename dialog is open yet"); // plan 627: renaming is a dialog, not an in-place edit
    }

    private void RenameTypeFirst()
    {
        var view = T.View;
        var dialog = T.RenameDialog;
        _report["renameEditing"] = new Dictionary<string, object?>
        {
            ["dialogOpen"] = dialog is not null, ["hasFocus"] = dialog?.NameField.HasFocus(), ["text"] = dialog?.NameField.Text,
            ["hovered"] = Flight.GetViewport().GuiGetHoveredControl()?.GetPath().ToString() ?? "none", ["labelRect"] = view.InfoTitleLabel.GetGlobalRect().ToString(),
            ["labelVisible"] = view.InfoTitleLabel.IsVisibleInTree(), ["labelFilter"] = view.InfoTitleLabel.MouseFilter.ToString(),
        };
        Check(dialog is not null && dialog.NameField.HasFocus() && dialog.NameField.Text == Lander, "a click on the name opens the rename dialog with the name box focused and holding the name");
        if (dialog is not null)
            dialog.NameField.Text = "Moon Base Alpha";
    }

    private void CheckRenamedByEnter()
    {
        var index = _renameBefore["index"] is int i ? i : -1;
        var name = S.World.Vessels[index].Vessel.Name;
        var text = File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath) : "";
        _report["renamedByEnter"] = new Dictionary<string, object?>
        {
            ["name"] = name, ["editing"] = T.RenameDialog is not null, ["title"] = T.View.InfoTitleShown, ["selectedIndex"] = T.SelectedIndex, ["rowDrawn"] = T.View.RowButtons.ContainsKey(KeyOfName("Moon Base Alpha")),
            ["saved"] = text.Contains("Moon Base Alpha"), ["notice"] = T.View.Notice.Current,
        };
        Check(name == "Moon Base Alpha" && T.RenameDialog is null, "Enter in the name box saves the new name and closes the dialog");
        Check(T.View.InfoTitleShown == "Moon Base Alpha" && T.SelectedIndex == index && T.View.RowButtons.ContainsKey(KeyOfName("Moon Base Alpha")), "the info panel, the list and the selection follow the renamed vessel");
        Check(text.Contains("Moon Base Alpha"), "the rename is in the autosave");
        Check(Flight.StationMap!.FocusVesselIndex == index, "the map's focus stays on the vessel");
    }

    private void RenameTypeSecond()
    {
        Check(T.RenameDialog is not null, "the Rename button opens the rename dialog");
        if (T.RenameDialog is { } dialog)
            dialog.NameField.Text = LanderRenamed;
    }

    private void CheckRenamedByClickAway()
    {
        var index = _renameBefore["index"] is int i ? i : -1;
        var name = S.World.Vessels[index].Vessel.Name;
        _report["renamedByClickAway"] = new Dictionary<string, object?> { ["name"] = name, ["editing"] = T.RenameDialog is not null, ["title"] = T.View.InfoTitleShown };
        Check(name == LanderRenamed && T.RenameDialog is null && T.View.InfoTitleShown == LanderRenamed, "OK saves the name and closes the dialog");
    }

    private void CheckRenameCancelled()
    {
        var index = _renameBefore["index"] is int i ? i : -1;
        _report["renameCancelled"] = new Dictionary<string, object?> { ["name"] = S.World.Vessels[index].Vessel.Name, ["editing"] = T.RenameDialog is not null, ["stationActive"] = Flight.TrackingActive, ["title"] = T.View.InfoTitleShown };
        Check(S.World.Vessels[index].Vessel.Name == LanderRenamed && T.RenameDialog is null, "Escape cancels the dialog and the name stays");
        Check(Flight.TrackingActive && T.OpenConfirm is null, "that Escape did not leave the station");
    }

    private void CheckRetypedBase()
    {
        var index = _renameBefore["index"] is int i ? i : -1;
        var row = RowOfName(LanderRenamed);
        var key = KeyOfName(LanderRenamed);
        _report["retypedBase"] = new Dictionary<string, object?>
        {
            ["typeName"] = S.VesselList().First(r => r.Index == index).TypeName, ["pill"] = T.View.RowButtons.TryGetValue(key, out var b) ? ClassText(b) : null, ["infoClass"] = (T.View.FindChild("InfoClass", true, false) as Label)?.Text,
            ["lit"] = T.View.TypeLit, ["lines"] = T.View.InfoLinesShown.Select(l => l.Caption + "=" + l.Value).ToArray(),
        };
        Check(row.TypeName == "Base" && T.View.TypeLit == "Base", "Base is the vessel's type and the lit button");
        Check(T.View.RowButtons.TryGetValue(key, out var button) && ClassText(button) == "base", "the row's pill reads base at once");
        Check((T.View.FindChild("InfoClass", true, false) as Label)?.Text == "base" && T.View.InfoLinesShown.Any(l => l.Caption == "Type" && l.Value == "base"), "the info panel reads base");
    }

    private void CheckRetypedDebris()
    {
        var (craft, debris) = CraftDebrisCounts(T.Rows);
        var before = (Craft: (int)_renameBefore["craft"]!, Debris: (int)_renameBefore["debris"]!);
        _report["retypedDebris"] = new Dictionary<string, object?> { ["craft"] = craft, ["debris"] = debris, ["craftBefore"] = before.Craft, ["debrisBefore"] = before.Debris, ["filterTexts"] = T.View.FilterTexts.ToArray() };
        Check(craft == before.Craft - 1 && debris == before.Debris + 1, "retyped to Debris, the vessel moves from the Craft count to the Debris count");
        Check(T.View.FilterTexts.SequenceEqual(Enumerable.Range(0, TrackingStationModel.FilterCount).Select(n => TrackingStationModel.FilterLabel((TrackingFilter)n, TrackingStationModel.Counts(T.Rows)[n]))), "the filter buttons show the new counts at once");
        T.SetFilter(TrackingFilter.Debris);
        Check(T.View.RowButtons.ContainsKey(KeyOfName(LanderRenamed)) && T.View.RowButtons.Count == debris, "the Debris filter lists it");
        T.SetFilter(TrackingFilter.All);
    }

    private void CheckRetypedProbe()
    {
        var text = File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath) : "";
        var (craft, debris) = CraftDebrisCounts(T.Rows);
        _report["retypedProbe"] = new Dictionary<string, object?> { ["craft"] = craft, ["debris"] = debris, ["saved"] = text.Contains("type = Probe"), ["lit"] = T.View.TypeLit };
        Check(craft == (int)_renameBefore["craft"]! && debris == (int)_renameBefore["debris"]! && T.View.TypeLit == "Probe", "back to a craft: the counts are as they were and Probe is lit");
        Check(text.Contains("type = Probe"), "the type is in the autosave");
        CompareRows(TrackingStationModel.Rows(S.VesselList()), "after the retype");
    }

    private void CheckFlagNotEditable()
    {
        _report["flagNotEditable"] = new Dictionary<string, object?> { ["selector"] = T.View.TypeSelectorShown, ["renameButton"] = T.View.RenameButton.Visible, ["title"] = T.View.InfoTitleShown };
        // Plan 627: a flag is renamed (and its plaque text edited) in the shared dialog; it still has no vessel type to choose.
        Check(T.View.InfoTitleShown == FlagName && !T.View.TypeSelectorShown && T.View.RenameButton.Visible, "a flag offers a rename but no type");
        T.View.RequestRename();
        Check(T.RenameDialog is { PlaqueField: not null }, "a flag's rename dialog holds a plaque box");
        T.RenameDialog?.CancelButton.EmitSignal(BaseButton.SignalName.Pressed);
        Check(T.RenameDialog is null && !T.View.Editing, "Cancel closes the flag's dialog and nothing is edited in place");
    }

    private void CareerStart()
    {
        var info = _folder!.TryGetGame(_slug)!.Info;
        info.Mode = "Career";
        _folder.WriteGameInfo(_slug, info);
        S.GameMode = _folder.ReadMode(_slug);
        var roster = S.World.Roster;
        var lander = IndexOf(LanderRenamed);
        var member = roster.Members.First(m => m.IsPlayerCrew && m.Status == CrewStatus.Available).Name;
        S.World.SetCrew(lander, new Dictionary<string, IReadOnlyList<string>> { ["fixture"] = new[] { member } });
        roster.SetStatus(member, CrewStatus.Assigned);
        _crewOfLanded = new List<string> { member };
        _report["career"] = new Dictionary<string, object?> { ["mode"] = S.GameMode, ["returnsAtOnce"] = S.CrewReturnsAtOnce, ["member"] = member };
        Check(S.GameMode == "Career" && !S.CrewReturnsAtOnce, "game.json's Career mode is read and crew no longer return at once");
    }

    private void CheckCareerConfirm()
    {
        _report["careerConfirm"] = new Dictionary<string, object?> { ["text"] = T.OpenConfirm?.Message };
        Check(T.OpenConfirm?.Message.Contains("go missing") == true, "in career the confirm says the crew go missing");
        _countBefore = S.VesselCount;
    }

    private void CheckCareerTerminated()
    {
        var member = S.World.Roster.Find(_crewOfLanded[0]);
        var text = File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath) : "";
        _report["careerTerminated"] = new Dictionary<string, object?>
        {
            ["status"] = member?.Status.ToString(), ["respawnAt"] = member?.RespawnAtUt, ["ut"] = S.UniversalTime, ["saveHasMissing"] = text.Contains("inactiveTimeEnd"), ["notice"] = T.View.Notice.Current,
            ["vessels"] = S.VesselCount, ["before"] = _countBefore,
        };
        Check(S.VesselCount == _countBefore - 1, "the vessel is removed");
        Check(member is { Status: CrewStatus.Missing, RespawnAtUt: not null } && Math.Abs(member.RespawnAtUt!.Value - (S.UniversalTime + CrewRoster.RespawnDelaySeconds)) < 5.0, "in career the crew go missing with the respawn time");
        Check(text.Contains("inactiveTimeEnd"), "the save carries the return time");
        Check(T.View.Notice.Current?.Contains("crew missing") == true, "the message says the crew are missing");
    }

    // ---- J: recover ---------------------------------------------------------------------------------------------------------------------

    private void CheckRecoverOffers()
    {
        var lines = new List<Dictionary<string, object?>>();
        var wrong = 0;
        foreach (var row in T.VisibleRows.ToList())
        {
            T.Select(T.KeyOf(row.Index)!);
            var enabled = !T.View.RecoverButton.Disabled;
            var expected = row.Name == PadCraft;
            if (enabled != expected)
                wrong++;
            lines.Add(new Dictionary<string, object?> { ["name"] = row.Name, ["situation"] = row.Situation.ToString(), ["body"] = row.BodyName, ["recoverEnabled"] = enabled, ["tooltip"] = T.View.RecoverButton.TooltipText });
        }
        _report["recoverRows"] = lines;
        Check(wrong == 0, $"Recover must be enabled only for the landed craft of the home body ({wrong} rows wrong)");
        var orbiterRow = RowOfName(Orbiter);
        var landerRow = RowOfName(Lander);
        Check(TrackingStationRules.Recover(orbiterRow, S.PadBodyId)?.Contains("landed") == true, "the orbiting craft's refusal must say it is not landed");
        Check(TrackingStationRules.Recover(landerRow, S.PadBodyId)?.Contains("home body") == true, "the craft on the moon's refusal must name the home body");
        _countBefore = S.VesselCount;
    }

    private void RecoverAsk()
    {
        var crewNames = S.World.Vessels[IndexOf(PadCraft)].Crew?.Values.SelectMany(n => n).ToList() ?? new List<string>();
        _crewOfLanded = crewNames;
        _persistentTime = File.Exists(PersistentPath) ? File.GetLastWriteTimeUtc(PersistentPath) : DateTime.MinValue;
        Press(T.View.RecoverButton);
        _report["recoverConfirm"] = new Dictionary<string, object?> { ["open"] = T.OpenConfirm is not null, ["text"] = T.OpenConfirm?.Message, ["crew"] = crewNames.ToArray() };
        Check(T.OpenConfirm is not null, "Recover must open a confirm");
    }

    private void CheckRecovered()
    {
        var names = S.World.Vessels.Select(v => v.Vessel.Name).ToList();
        var text = File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath) : "";
        var written = File.Exists(PersistentPath) ? File.GetLastWriteTimeUtc(PersistentPath) : DateTime.MinValue;
        var statuses = _crewOfLanded.Select(n => S.World.Roster.Find(n)?.Status.ToString()).ToArray();
        _report["recovered"] = new Dictionary<string, object?>
        {
            ["vessels"] = S.VesselCount, ["before"] = _countBefore, ["crew"] = _crewOfLanded.ToArray(), ["crewStatus"] = statuses, ["saveWritten"] = written != _persistentTime,
            ["saveHasVessel"] = text.Contains("name = " + PadCraft + "\n") || text.Contains("name = " + PadCraft + "\r\n"), ["lastRemoval"] = S.LastRemoval?.How.ToString(),
        };
        Check(S.VesselCount == _countBefore - 1 && !names.Contains(PadCraft), "Confirm must remove the recovered craft");
        Check(_crewOfLanded.Count > 0 && _crewOfLanded.All(n => S.World.Roster.Find(n)?.Status == CrewStatus.Available), "the recovered craft's crew must be available again");
        Check(written != _persistentTime, "Recover must save");
        Check(S.LastRemoval is { How: VesselRemoval.Recover }, "the session records a recovery");
    }

    // ---- K: flag, controlled -------------------------------------------------------------------------------------------------------------

    private void CheckFlagTerminated()
    {
        var names = S.World.Vessels.Select(v => v.Vessel.Name).ToList();
        _report["flagTerminated"] = new Dictionary<string, object?> { ["vessels"] = S.VesselCount, ["has"] = names.Contains(FlagName), ["lastRemoval"] = S.LastRemoval?.Name };
        Check(!names.Contains(FlagName) && S.LastRemoval?.Name == FlagName, "a flag can be terminated");
    }

    private string _controlledBefore = "";

    private void TerminateControlledAsk()
    {
        _controlledBefore = S.World.Vessels[0].Vessel.Name ?? "";
        _countBefore = S.VesselCount;
        _switchBefore = S.ControlSwitchCount;
        Press(T.View.RowButtons[KeyOfName(_controlledBefore)]);
        RecordViewBody();
        Check(!T.View.TerminateButton.Disabled, "the controlled vessel can be terminated");
        Press(T.View.TerminateButton);
    }

    private void CheckControlledTerminated()
    {
        var names = S.World.Vessels.Select(v => v.Vessel.Name).ToList();
        var steps = S.UniversalTime;
        _report["controlledTerminated"] = new Dictionary<string, object?>
        {
            ["terminated"] = _controlledBefore, ["vessels"] = S.VesselCount, ["before"] = _countBefore, ["newControlled"] = S.World.Vessels.Count > 0 ? S.World.Vessels[0].Vessel.Name : null,
            ["switches"] = S.ControlSwitchCount - _switchBefore, ["names"] = names.ToArray(),
        };
        Check(_controlledBefore == Orbiter && !names.Contains(Orbiter) && S.VesselCount == _countBefore - 1, "the last-flown vessel is terminated like any other");
        Check(S.VesselCount > 0 && S.World.Vessels[0].Vessel.Name != _controlledBefore, "control moved to another vessel");
        Check(T.Rows.Count(r => r.IsControlled) == 1, "exactly one row is the controlled one");
        CheckFocusBodyKept("the controlled orbiter");
        _ = steps;
    }

    // ---- L: fly -----------------------------------------------------------------------------------------------------------------------------

    private string _flyTarget = Debris;
    private double _flyUt;
    private Vec3 _flyPosition;

    private void FlyStart()
    {
        _switchBefore = S.ControlSwitchCount;
        Check(!T.View.FlyButton.Disabled, "Fly must be offered for the debris");
    }

    private void CheckFly()
    {
        var flight = Flight;
        var s = S;
        _flyUt = s.UniversalTime;
        s.TryVesselInertialPosition(0, out _flyPosition);
        _report["fly"] = new Dictionary<string, object?>
        {
            ["switches"] = s.ControlSwitchCount - _switchBefore, ["primary"] = s.World.Vessels[0].Vessel.Name, ["hubActive"] = flight.HubActive, ["trackingActive"] = flight.TrackingActive,
            ["frozen"] = s.Frozen, ["otherVesselsDrawn"] = flight.OtherVessels?.Count, ["mapActive"] = flight.StationMap?.Active, ["utAdvanced"] = s.UniversalTime,
        };
        Check(s.ControlSwitchCount == _switchBefore + 1, $"Fly must switch control once (before {_switchBefore}, now {s.ControlSwitchCount})");
        Check(s.World.Vessels[0].Vessel.Name == _flyTarget, "the primary must be the chosen vessel");
        Check(!flight.HubActive && !flight.TrackingActive && !s.Frozen, "the flight scene is shown and the session is no longer frozen");
        Check(flight.StationMap is { Active: false }, "the map is hidden in the flight");
        Check(flight.OtherVessels is { Count: > 0 }, "the other vessels near the new primary are drawn by the other-vessels nodes");
        Check(flight.Vessel?.Root.Visible == true, "the controlled vessel is drawn");
    }

    // ---- M: 30 vessels ---------------------------------------------------------------------------------------------------------------------

    private void AddManySatellites()
    {
        var craft = InstallCraft("VAB", PadCraft);
        var home = S.PadBodyId;
        var added = 0;
        var i = 0;
        while (S.VesselList().Count(r => r.Kind != VesselKind.GroundFixture) < 30 && i < 60)
        {
            var index = Flight.AddOrbitalFixture(craft, home, 150_000 + 3000 * i, (i * 37) % 360);
            if (index > 0)
            {
                S.World.RenameVessel(index, "Sat " + i.ToString("00", CultureInfo.InvariantCulture));
                added++;
            }
            i++;
        }
        _report["satellitesAdded"] = added;
        _report["vesselsNow"] = S.VesselCount;
        Check(S.VesselList().Count(r => r.Kind != VesselKind.GroundFixture) >= 30, "the station must hold 30 vessels for the cost check");
    }

    // ---- plan 688: asteroids -----------------------------------------------------------------------------------------------------

    private void AddFixtureAsteroids()
    {
        var home = S.World.Bodies.First(b => b.Id == S.PadBodyId);
        var sma = home.Ephemeris!.Value.Elements.SemiMajorAxis;
        var star = home.ParentId!.Value;
        for (var i = 0; i < 3; i++)
            S.AddSpaceObject(Periapsis.Sim.SpaceObjects.AsteroidGenerator.Generate(688, i, S.UniversalTime, star, sma));
        T.Refresh(force: true);
        _report["asteroidsAdded"] = S.UntrackedSpaceObjectCount();
        Check(S.UntrackedSpaceObjectCount() == 3, "three untracked asteroids must have been added");
    }

    private void CheckAsteroidRows()
    {
        var counts = TrackingStationModel.Counts(TrackingStationModel.Rows(S.VesselList()));
        Check(T.Filter == TrackingFilter.Asteroids, "the Asteroids filter must be the one held");
        Check(counts[(int)TrackingFilter.Asteroids] == 3, $"the asteroid count is {counts[(int)TrackingFilter.Asteroids]}, not 3");
        Check(T.VisibleRows.Count == 3 && T.View.RowButtons.Count == 3, $"the Asteroids filter must list 3 rows, lists {T.VisibleRows.Count} and draws {T.View.RowButtons.Count}");
        Check(T.View.FilterTexts.Count == TrackingStationModel.FilterCount && T.View.FilterTexts[(int)TrackingFilter.Asteroids] == "Asteroids 3", "the filter button must read Asteroids 3: " + string.Join(", ", T.View.FilterTexts));
        var rows = T.View.FilterRow.GetChildren().OfType<Button>().ToList();
        var bar = T.View.FilterRow.GetGlobalRect();
        Check(rows.All(b => b.GetGlobalRect().End.X <= bar.End.X + 1f), "the six filter buttons must fit the list's width");
        _report["asteroidRows"] = new Dictionary<string, object?> { ["rows"] = T.VisibleRows.Select(r => TrackingStationModel.DisplayName(r) + " | " + TrackingStationModel.SubtitleText(r)).ToArray(), ["filterTexts"] = T.View.FilterTexts.ToArray() };
    }

    private void CheckUnknownObjectPanel()
    {
        var lines = T.View.InfoLinesShown;
        Check(T.View.InfoTitleShown == "Unknown Object", "an untracked rock's panel must be titled Unknown Object, is " + T.View.InfoTitleShown);
        Check(lines.Any(l => l.Caption == "Mass" && l.Value == "unknown") && lines.Any(l => l.Caption == "Size class"), "the panel must say the mass is unknown and give the size class");
        Check(T.View.TrackButton.Visible && T.View.TrackButton.Text == "Track", "Track must be offered, is " + T.View.TrackButton.Text);
        Check(!T.View.RenameButton.Visible, "an untracked rock has no Rename button (plan 699: it cut the title off)");
        Check(T.View.FlyButton.TooltipText == "an asteroid cannot be controlled", "Fly must be refused: " + T.View.FlyButton.TooltipText);
        Check(T.View.TerminateButton.TooltipText.Contains("asteroid", StringComparison.Ordinal) && T.View.RecoverButton.TooltipText.Contains("asteroid", StringComparison.Ordinal), "Terminate and Recover must be refused for an asteroid");
        _report["unknownPanel"] = lines.Select(l => l.Caption + "=" + l.Value).ToArray();
    }

    private void CheckTrackedObjectPanel()
    {
        var lines = T.View.InfoLinesShown;
        Check(T.View.InfoTitleShown is { } title && title.StartsWith("Ast. ", StringComparison.Ordinal), "a tracked rock's panel must carry its name, is " + T.View.InfoTitleShown);
        Check(lines.Any(l => l.Caption == "Mass" && l.Value.EndsWith(" t", StringComparison.Ordinal)) && lines.Any(l => l.Caption == "Period"), "a tracked rock's panel must give its mass and orbit");
        Check(T.View.TrackButton.Text == "Stop tracking", "the button must read Stop tracking, reads " + T.View.TrackButton.Text);
        Check(S.UntrackedSpaceObjectCount() == 2, "one rock must be tracked now");
        Check(T.View.RenameButton.Visible, "a tracked rock can be renamed");
        _report["trackedPanel"] = lines.Select(l => l.Caption + "=" + l.Value).ToArray();
    }

    private void CheckUntrackedAgain()
    {
        Check(T.View.InfoTitleShown == "Unknown Object" && T.View.TrackButton.Text == "Track" && S.UntrackedSpaceObjectCount() == 3, "Stop tracking must give the rock back as an unknown object");
    }

    // ---- plan 799: a comet --------------------------------------------------------------------------------------------------------

    private string? _cometKey;

    private void AddFixtureComet()
    {
        var home = S.World.Bodies.First(b => b.Id == S.PadBodyId);
        var sma = home.Ephemeris!.Value.Elements.SemiMajorAxis;
        var star = home.ParentId!.Value;
        var comet = Periapsis.Sim.SpaceObjects.CometGenerator.Generate(797, 0, S.UniversalTime, star, sma);
        var index = S.AddSpaceObject(comet);
        T.Refresh(force: true);
        _cometKey = TrackingStationModel.Keys(S.VesselList())[index];
        var counts = TrackingStationModel.Counts(TrackingStationModel.Rows(S.VesselList()));
        _report["cometAdded"] = new Dictionary<string, object?> { ["name"] = comet.Name, ["type"] = comet.Comet!.Value.Type, ["class"] = comet.Comet.Value.ClassLetter.ToString(), ["asteroidFilterCount"] = counts[(int)TrackingFilter.Asteroids] };
        Check(counts[(int)TrackingFilter.Asteroids] == 4 && T.View.RowButtons.ContainsKey(_cometKey), "the comet must be a fourth row under Asteroids");
    }

    private void CheckUnknownCometPanel()
    {
        Check(T.View.InfoTitleShown == "Unknown Object", "an untracked comet's panel must be titled Unknown Object, is " + T.View.InfoTitleShown);
        Check(!T.View.InfoLinesShown.Any(l => l.Caption == "Orbit type"), "an untracked comet must not say its type");
        Check(T.View.FlyButton.TooltipText == "a comet cannot be controlled", "Fly must be refused for a comet: " + T.View.FlyButton.TooltipText);
    }

    private void CheckTrackedCometPanel()
    {
        var lines = T.View.InfoLinesShown;
        Check(T.View.InfoTitleShown is { } title && title.StartsWith("Comet ", StringComparison.Ordinal), "a tracked comet's panel must carry its name, is " + T.View.InfoTitleShown);
        Check(lines.Any(l => l.Caption == "Type" && l.Value == "comet") && lines.Any(l => l.Caption == "Orbit type") && lines.Any(l => l.Caption == "Period"), "a tracked comet's panel must say comet, give its orbit type and its orbit");
        Check(S.UntrackedSpaceObjectCount() == 3, "the comet must be tracked now, the three rocks untracked");
        _report["trackedCometPanel"] = lines.Select(l => l.Caption + "=" + l.Value).ToArray();
    }

    private int _rebuildsAtStart;
    private double _mapMsSum, _mapMsMax;
    private int _mapMsFrames;

    private void PerfStart()
    {
        _rebuildsAtStart = T.View.RowRebuilds;
        _mapMsSum = _mapMsMax = 0;
        _mapMsFrames = 0;
        _perfTracing = true;
    }

    private bool _perfTracing;

    private void CheckPerf()
    {
        _perfTracing = false;
        var mean = _mapMsSum / Math.Max(1, _mapMsFrames);
        var rebuilds = T.View.RowRebuilds - _rebuildsAtStart;
        var rows = T.Rows.Count;
        _report["perf"] = new Dictionary<string, object?>
        {
            ["vessels"] = rows, ["frames"] = _mapMsFrames, ["mapUpdateMeanMs"] = Math.Round(mean, 3), ["mapUpdateMaxMs"] = Math.Round(_mapMsMax, 3), ["listRebuildsInWindow"] = rebuilds,
            ["lastBreakdownMs"] = new[] { Flight.StationMap!.LastUpdateMs.Sample, Flight.StationMap.LastUpdateMs.Bodies, Flight.StationMap.LastUpdateMs.Lines, Flight.StationMap.LastUpdateMs.Overlay },
        };
        Check(rows >= 30, $"{rows} vessels in the station, 30 needed");
        // Plan 2218: the time (target: under 3 ms with 30 vessels) is in the report above and fails nothing; the count of rebuilds below does.
        Check(rebuilds == 0, $"the list must not be rebuilt while nothing changes ({rebuilds} rebuilds)");
    }

    private void CheckScroll()
    {
        var scroll = T.View.ListScroll;
        var before = scroll.ScrollVertical;
        var viewport = Flight.GetViewport();
        var at = scroll.GetGlobalRect().GetCenter();
        FlowCheckInput.Motion(viewport, at);
        viewport.PushInput(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.WheelDown, Pressed = true });
        viewport.PushInput(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.WheelDown, Pressed = false });
        var after = scroll.ScrollVertical;
        var content = scroll.GetChild<Control>(0).Size.Y;
        var visible = scroll.Size.Y;
        _report["scroll"] = new Dictionary<string, object?> { ["before"] = before, ["after"] = after, ["content"] = content, ["visible"] = visible, ["step"] = Ui.UiTheme.PxI(Ui.UiTheme.ScrollStep) };
        Check(content > visible, "30 rows must overflow the list so that it scrolls");
        Check(after - before >= Math.Min(Ui.UiTheme.PxI(Ui.UiTheme.ScrollStep), content - visible - before) - 1, $"one wheel notch must scroll at least the kit's step ({after - before})");
    }

    private void CheckLayout()
    {
        var size = Flight.GetViewport().GetVisibleRect().Size;
        var panels = T.View.Panels;
        var rects = panels.Select(p => new { p.Name, Rect = p.GetGlobalRect() }).ToList();
        var clipped = rects.Where(r => r.Rect.Position.X < -0.5f || r.Rect.Position.Y < -0.5f || r.Rect.End.X > size.X + 0.5f || r.Rect.End.Y > size.Y + 0.5f).Select(r => r.Name.ToString()).ToList();
        var overlaps = new List<string>();
        for (var i = 0; i < rects.Count; i++)
        {
            for (var j = i + 1; j < rects.Count; j++)
            {
                if (rects[i].Rect.Intersects(rects[j].Rect))
                    overlaps.Add(rects[i].Name + "/" + rects[j].Name);
            }
        }
        var warp = T.View.WarpBar.GetGlobalRect();
        var warpOverlaps = rects.Where(r => r.Rect.Intersects(warp)).Select(r => r.Name.ToString()).ToList();
        _report["layout"] = new Dictionary<string, object?>
        {
            ["viewport"] = new[] { size.X, size.Y }, ["rects"] = rects.ToDictionary(r => r.Name.ToString(), r => new[] { r.Rect.Position.X, r.Rect.Position.Y, r.Rect.Size.X, r.Rect.Size.Y }),
            ["clipped"] = clipped, ["overlaps"] = overlaps, ["warpOverlaps"] = warpOverlaps,
        };
        Check(clipped.Count == 0, "no panel may be clipped by the window: " + string.Join(", ", clipped));
        Check(overlaps.Count == 0, "no two panels may overlap: " + string.Join(", ", overlaps));
        Check(warpOverlaps.Count == 0, "the warp bar must not overlap a panel: " + string.Join(", ", warpOverlaps));
    }

    private void CheckInfoFit()
    {
        var size = Flight.GetViewport().GetVisibleRect().Size;
        var rects = T.View.Panels.Where(p => p.Visible).Select(p => new { p.Name, Rect = p.GetGlobalRect() }).ToList();
        var info = rects.FirstOrDefault(r => r.Name == "InfoPanel");
        // The version strip sits 20 px above the bottom edge: the sidebar must end above it (the body strip below it is checked by CheckLayout's overlaps).
        var strip = size.Y - 20f * Ui.UiTheme.Px(1f);
        _report["infoFit"] = new Dictionary<string, object?>
        {
            ["viewport"] = new[] { size.X, size.Y },
            ["rects"] = rects.ToDictionary(r => r.Name.ToString(), r => new[] { r.Rect.Position.X, r.Rect.Position.Y, r.Rect.Size.X, r.Rect.Size.Y }),
        };
        Check(info is not null, "the info panel must be shown for the crowded vessel");
        if (info is null)
            return;
        Check(info.Rect.Position.X >= -0.5f && info.Rect.Position.Y >= -0.5f && info.Rect.End.X <= size.X + 0.5f && info.Rect.End.Y <= size.Y + 0.5f, $"the info panel must lie inside the window ({info.Rect})");
        Check(info.Rect.End.Y <= strip + 0.5f, $"the info panel must end above the version strip ({info.Rect.End.Y} vs {strip})");
        foreach (var other in rects.Where(r => r.Name != "InfoPanel"))
            Check(!info.Rect.Intersects(other.Rect), $"the info panel must not overlap {other.Name}");
    }

    // ---- bookkeeping --------------------------------------------------------------------------------------------------------------------------

    private void Fail(string what)
    {
        _failures.Add(what);
        Finish();
    }

    private void Finish()
    {
        if (_done)
            return;
        _done = true;
        // Plan 2064: no Kerbal Engineer window opens on its own in the station (or anywhere the run ends). The section readouts are KER's own
        // (plan 2056 item A) and are left out here.
        var kerOpen = (Periapsis.Sim.World.ExternalModules.Provider?.GuiWindows() ?? Array.Empty<Periapsis.Sim.World.ExternalGuiWindow>())
            .Where(w => !w.Screen && w.Owner.StartsWith("KerbalEngineer", StringComparison.Ordinal) && w.Owner != "KerbalEngineer.Flight.Sections.SectionWindow")
            .Select(w => $"{w.Owner}|{w.Title}").ToArray();
        _report["kerWindowsOpen"] = kerOpen;
        Check(kerOpen.Length == 0, "plan 2064: no Kerbal Engineer window opens on its own (" + string.Join(", ", kerOpen) + ")");
        _report["window"] = _size;
        _report["totalSeconds"] = Math.Round(_seconds, 1);
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, "harness-tracking.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] tracking scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
