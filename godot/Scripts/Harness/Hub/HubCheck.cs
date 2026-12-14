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
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>hub</c> scenario (plan 273): plays the space-centre hub through the same members a player's clicks reach. A new game is created in the start menu and enters the hub; the pad is
/// hovered and clicked at its projected position (a real mouse event pushed into the viewport); the craft picker opens and Kerbal X is picked (it must stand landed on the pad, one vessel); the
/// flight menu's Space Centre button saves the game and returns to the hub; a click on the pad then resumes the flight; back in the hub the runway is found on screen and clicked, the picker
/// lists the hangar's craft and Aeris 4A is picked (it must stand on the runway with the nose on 090 degrees, within 1 degree). Writes <c>harness-hub.json</c> and
/// <c>hub-overview.png</c>, <c>hub-hover.png</c>, <c>hub-picker.png</c>, <c>hub-pad-flight.png</c>, <c>hub-return.png</c>, <c>hub-runway-picker.png</c>, <c>hub-runway-flight.png</c>.
/// Arguments: <c>-install &lt;dir&gt;</c>, <c>-saves &lt;dir&gt;</c> and <c>-content-settings &lt;file&gt;</c> (all required: the scenario never touches the player's saves or settings; the settings
/// file is written with the install so the picker is skipped), <c>-out &lt;dir&gt;</c>. Exit 1 on a failed check.
/// <para>Plan 310: <c>-hub-tier N</c> (1 to 3) writes that facility tier into the new temp game's <c>game.json</c> before the space centre is built; the hub must then build that tier (the active
/// game's tier, not a fixed 3): the tier the head reports, and how many tiered facilities chose a prefab other than their tier 3 one (zero at tier 3, more than zero below it).</para>
/// </summary>
public sealed partial class HubCheck : Node, IBootFlowCheck
{
    public const string Scenario = "hub";

    private const int SettleFrames = 6;
    private const double HubTimeoutSeconds = 420.0;
    private const double SettleSeconds = 4.0;
    private const string GameName = "Hub harness game";
    private const string PadCraft = "Kerbal X";
    private const string RunwayCraft = "Aeris 4A";

    private enum Step
    {
        WaitMenu, WaitHub, Overview, HazeSet, HazeA, HazeB, HazeC, Sky, LowShot, Overview2, ClockWarp, ClockBack, ClockStill, ClockSun, WarpKeyFaster, WarpKeyFasterRead, WarpKeyReset, WarpKeyResetRead, Overview2Done, Hover, Sweep, Research, Complex, ClickPad, PickerOwn, PickerStock, PickKerbal, WaitPadFlight, ReturnToHub, ReturnWarp, FarPress, FarOpen, ClickPadResume, ReturnAgain,
        FindRunway, ClickRunway, PickAeris, WaitRunwayFlight, CrewFlow,
        PvNoon, PvMarker, PvDialog, PvLeft, PvFly, PvFlying, PvBack, PvLaunchPick, PvBlocked, PvAborted, PvCleared, PvLaunched, PvBack2, PvRecover, PvRecovered, PvDebris, PvDebrisGone, Finished,
    }

    private BootFlow _flow = null!;
    private string _outDir = "";
    private StartMenu? _menu;
    private Step _step = Step.WaitMenu;
    private int _frames;
    private double _seconds;
    private double _stepSeconds;
    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private readonly List<double> _pickMs = new();
    private int _yawIndex;
    private Vector2 _runwayPoint;
    private Vector2 _padPoint;
    private DateTime _gameStartedUtc;
    private int? _tier;

    /// <summary>Builds the check; null (with the reason printed) when an argument it needs is missing or the install is not valid.</summary>
    public static HubCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError("-harness hub needs -install <dir>, -saves <dir> and -content-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new HubCheck { _flow = flow, _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir() };
        Directory.CreateDirectory(check._outDir);
        Directory.CreateDirectory(saves);
        check._padVessel = PadVesselArg(args);
        check._noMarkers = Array.IndexOf(args, "-no-site-markers") >= 0;
        if (int.TryParse(FlowCheckInput.Arg(args, "-hub-tier"), out var tier) && tier is >= GameInfo.MinFacilityTier and <= GameInfo.MaxFacilityTier)
            check._tier = tier;
        // The install is remembered in the (temp) settings file, so the flow goes straight to the menu.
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
            GD.PushError($"[Periapsis.Godot] hub scenario step {_step} failed: {ex}");
            Fail($"step {_step} threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Tick(double delta)
    {
        _frames++;
        _seconds += delta;
        _stepSeconds += delta;
        var flight = _flow.Flight;
        switch (_step)
        {
            case Step.WaitMenu when _menu is not null && _frames >= SettleFrames:
                _report["gameSettingsFile"] = _flow.Settings.Path;
                _gameStartedUtc = DateTime.UtcNow;
                _menu.CreateGame(GameName);
                if (_tier is { } tier)
                {
                    // The flow has made the game and is still loading: the tier is on disk before the space centre is built.
                    var folder = new GameFolder(_flow.SavesRoot);
                    var game = folder.FindGameByName(GameName)!;
                    game.Info.FacilityTier = tier;
                    folder.WriteGameInfo(game.Slug, game.Info);
                    _report["tierWrittenToGameJson"] = tier;
                }
                Next(Step.WaitHub);
                break;
            case Step.WaitHub:
                if (_padVessel && flight is { HubActive: true, Site: { Done: true }, TerrainSettled: true } && flight.Hub is not null && _frames >= SettleFrames)
                {
                    // Plan 2127: straight to the pad's craft list; the flow then launches Kerbal X and returns to the hub (OnReturned goes on with the pad-vessel steps).
                    _padPoint = FindFacilityPoint(flight, "LaunchPad", out _);
                    Click(_padPoint);
                    Next(Step.ClickPad);
                }
                else if (CrewFlowOn && flight is { HubActive: true, Site: { Done: true }, TerrainSettled: true } && flight.Hub is not null && _frames >= SettleFrames)
                    BeginRunwaySearch(flight); // plan 367: the owner's path: hub, runway, picker, Aeris 4A; no pad flight first
                else if (flight is { HubActive: true, Site: { Done: true }, TerrainSettled: true } && flight.Hub is not null && _frames >= SettleFrames)
                    OnHubReady(flight);
                else if (_stepSeconds > HubTimeoutSeconds)
                    Fail("the hub did not come up (site not built) in time");
                break;
            case Step.Overview when _frames >= SettleFrames:
                Shot("hub-overview.png");
                _hazeIndex = 0;
                Next(Step.HazeSet);
                break;
            case Step.HazeSet when _frames >= SettleFrames:
                HazeSet(flight!);
                break;
            case Step.HazeA when _frames >= SettleFrames:
                HazeA(flight!);
                break;
            case Step.HazeB when _frames >= SettleFrames:
                HazeB(flight!);
                break;
            case Step.HazeC when _frames >= SettleFrames:
                HazeC(flight!);
                break;
            case Step.Sky when _frames >= SettleFrames:
                MeasureSky(flight!);
                // A second framing, low and near, for the screenshots (the harness's camera moves are the player's own: distance, pitch and yaw of the orbit).
                flight!.FlightCamera!.Distance = 380.0;
                flight.FlightCamera.PitchDegrees = 9.0;
                flight.FlightCamera.YawDegrees = 200.0;
                Next(Step.LowShot);
                break;
            case Step.LowShot when _frames >= SettleFrames:
                Shot("hub-low.png");
                flight!.Hub!.FrameSite();
                _frames = 0;
                _step = Step.Overview2;
                break;
            case Step.Overview2 when _frames >= SettleFrames:
                StartClockChecks(flight!);
                Next(Step.ClockWarp);
                break;
            case Step.ClockWarp when _stepSeconds >= 1.5:
                {
                    // Plan 327: 2x passes about two seconds of time per second; the clock follows the session.
                    var session = flight!.Session!;
                    var ratio = (session.UniversalTime - _clockUt) / _stepSeconds;
                    _report["clockWarp2xRatio"] = ratio;
                    Check(flight.HubWarp == 2.0 && ratio is > 1.4 and < 2.6, $"2x in the hub must pass about 2 s of time per second, it passed {ratio:F2}");
                    Check(ClockMinutesApart(flight.Hub!.View.ClockText, session.PadSolarTimeText) <= 1, "the hub's clock must read the session's local solar time");
                    Shot("hub-clock-2x.png");
                    Click(flight.Hub.View.WarpBar.Step(-1).GetGlobalRect().GetCenter());
                    Next(Step.ClockBack);
                    break;
                }
            case Step.ClockBack when _frames >= 4:
                _clockUt = flight!.Session!.UniversalTime;
                Next(Step.ClockStill);
                break;
            case Step.ClockStill when _stepSeconds >= 1.0:
                {
                    var moved = flight!.Session!.UniversalTime - _clockUt;
                    _report["clockStillMoved"] = moved;
                    _report["clockStillWarp"] = flight.HubWarp;
                    _report["clockBarRate"] = flight.Hub!.View.WarpBar.Rate;
                    Check(flight.HubWarp == 1.0 && Math.Abs(moved) < 1e-9, $"at 1x the hub's time must stand still, it moved {moved:F3} s");
                    _clockUt = flight.Session.UniversalTime;
                    Click(flight.Hub!.View.SunButton.GetGlobalRect().GetCenter());
                    Next(Step.ClockSun);
                    break;
                }
            case Step.ClockSun when _stepSeconds >= 0.5 && (flight!.HubSkipTargetUt is null || _stepSeconds > 60.0):
                {
                    var session = flight!.Session!;
                    var passed = session.UniversalTime - _clockUt;
                    var text = flight.Hub!.View.ClockText;
                    _report["morningText"] = text;
                    _report["morningPassedSeconds"] = passed;
                    Check(flight.HubSkipTargetUt is null, "the sun button's warp must end");
                    // Plan 2349: the bound is the pad body's own day (plus 5 %), not the stock 21600 s.
                    var dayBound = (session.PadRotationPeriodSeconds ?? 21600.0) * 1.05;
                    _report["morningDayBoundSeconds"] = dayBound;
                    Check(passed > 0 && passed <= dayBound, $"the sun button must pass less than a solar day of time ({dayBound:F0} s), it passed {passed:F0} s");
                    Check(text is "08:00" or "07:59", $"after the sun button the local time must read 08:00, it reads {text}");
                    Check(flight.HubWarp == 1.0, "after the sun button the hub is back at 1x");
                    Shot("hub-morning.png");
                    _report["windowsAfterWarp"] = WindowRows();
                    // Plan 1575: the flight's warp keys work in the hub (a key is held a few frames, the keys poll; Period is faster, Slash resets).
                    FlowCheckInput.Key(Key.Period, true);
                    Next(Step.WarpKeyFaster);
                    break;
                }
            case Step.WarpKeyFaster when _frames >= 3:
                FlowCheckInput.Key(Key.Period, false);
                Next(Step.WarpKeyFasterRead);
                break;
            case Step.WarpKeyFasterRead when _frames >= 3:
                {
                    var expected = flight!.Session!.ClampWarpRate(FlightInputRules.NextWarp(1.0, true, false, false, false));
                    _report["warpKeyFaster"] = new Dictionary<string, object?> { ["rate"] = flight.HubWarp, ["expected"] = expected, ["barLabel"] = flight.Hub!.View.WarpBar.StateText };
                    Check(expected > 1.0 + 1e-9 && Math.Abs(flight.HubWarp - expected) < 1e-9, $"the warp-faster key must give {expected}x in the hub (at {flight.HubWarp}x)");
                    Check(flight.Hub.View.WarpBar.StateText == TimeWarpBar.RateLabel(expected), $"the hub's bar must show {expected}x after the key, it shows {flight.Hub.View.WarpBar.StateText}");
                    FlowCheckInput.Key(Key.Slash, true);
                    Next(Step.WarpKeyReset);
                    break;
                }
            case Step.WarpKeyReset when _frames >= 3:
                FlowCheckInput.Key(Key.Slash, false);
                Next(Step.WarpKeyResetRead);
                break;
            case Step.WarpKeyResetRead when _frames >= 3:
                _report["warpKeyReset"] = new Dictionary<string, object?> { ["rate"] = flight!.HubWarp, ["barLabel"] = flight.Hub!.View.WarpBar.StateText };
                Check(Math.Abs(flight.HubWarp - 1.0) < 1e-9, $"the warp-reset key must give 1x in the hub (at {flight.HubWarp}x)");
                _frames = 0;
                _step = Step.Overview2Done;
                break;
            case Step.Overview2Done when _frames >= SettleFrames:
                _padPoint = FindFacilityPoint(flight!, "LaunchPad", out var padHow);
                _report["padClickPoint"] = new[] { _padPoint.X, _padPoint.Y };
                _report["padClickFoundBy"] = padHow;
                Motion(_padPoint);
                Next(Step.Hover);
                break;
            case Step.Hover when _frames >= 3:
                OnHover(flight!);
                break;
            case Step.Sweep when _frames >= 5:
                OnSweep(flight!);
                break;
            case Step.Research when _frames >= 5:
                CheckResearch(flight!);
                break;
            case Step.Complex when _frames >= 5:
                CheckComplex(flight!);
                break;
            case Step.ClickPad when _frames >= 2:
                OnPickerOpen(flight!, "pad", "pad");
                break;
            case Step.PickerOwn when _frames >= 3:
                PickerTabs(flight!, true);
                Next(Step.PickerStock);
                break;
            case Step.PickerStock when _frames >= 3:
                PickerTabs(flight!, false);
                Next(_pickerNext);
                break;
            case Step.PickKerbal when _frames >= SettleFrames:
                Check(flight!.OpenCraftPickerWindow?.Tab == CraftSource.Install, "a click on the Stock tab must show it");
                Shot("hub-picker.png");
                flight!.OpenCraftPickerWindow?.ButtonFor(PadCraft)?.EmitSignal(BaseButton.SignalName.Pressed);
                Next(Step.WaitPadFlight);
                break;
            case Step.WaitPadFlight:
                if (_stepSeconds >= SettleSeconds)
                    OnPadFlight(flight!);
                break;
            case Step.ReturnToHub when _frames >= 2:
                OnReturned(flight!);
                break;
            case Step.ReturnWarp when _stepSeconds >= 0.5 && (flight!.HubSkipTargetUt is null || _stepSeconds > 60.0):
                // Plan 2080: the sun button warps the hub again with the flight kept behind it; the windows are read before and after.
                _report["windowsAfterReturnWarp"] = WindowRows();
                Shot("hub-return-morning.png");
                Next(Step.FarPress);
                break;
            case Step.FarPress when _frames >= SettleFrames:
                // Plan 2080: FAR's rail button in the hub opens its window (its size is measured against its content).
                if (Periapsis.Sim.World.ExternalModules.Provider is Periapsis.ModHost.Native.NativeModuleProvider native)
                {
                    var pressed = new List<string>();
                    foreach (var b in native.ToolbarButtons().Where(x => x.Owner.StartsWith("FerramAerospaceResearch", StringComparison.Ordinal)).ToList())
                    {
                        native.ToolbarPress(b.Key);
                        pressed.Add($"{b.Owner} key={b.Key}");
                    }
                    _report["farPressed"] = pressed;
                }
                Next(Step.FarOpen);
                break;
            case Step.FarOpen when _frames >= SettleFrames * 3:
                _report["windowsFar"] = WindowRows();
                Shot("hub-far.png");
                // FAR's rail button again closes its window (it covers the pad); the runway search goes on from there.
                if (Periapsis.Sim.World.ExternalModules.Provider is Periapsis.ModHost.Native.NativeModuleProvider farNative)
                    foreach (var b in farNative.ToolbarButtons().Where(x => x.Owner.StartsWith("FerramAerospaceResearch", StringComparison.Ordinal)).ToList())
                        farNative.ToolbarPress(b.Key);
                BeginRunwaySearch(flight!);
                break;
            case Step.ClickPadResume when _frames >= 3:
                OnPadResume(flight!);
                break;
            case Step.ReturnAgain when _frames >= 3:
                if (flight!.HubActive)
                {
                    // Plan 2080: the hub with the flight kept behind it: the sun button's warp, then FAR's window, then the runway as before.
                    _report["windowsOnReturnAgain"] = WindowRows();
                    Click(flight.Hub!.View.SunButton.GetGlobalRect().GetCenter());
                    Next(Step.ReturnWarp);
                }
                break;
            case Step.FindRunway when _frames >= 3:
                OnRunwaySearch(flight!);
                break;
            case Step.ClickRunway when _frames >= 2:
                OnPickerOpen(flight!, "runway", "runway");
                break;
            case Step.PickAeris when _frames >= SettleFrames:
                Check(flight!.OpenCraftPickerWindow?.Tab == CraftSource.Install, "a click on the Stock tab must show it");
                Shot("hub-runway-picker.png");
                // Plan 346: PERIAPSIS_HUB_SITE=island (or another SpawnSite name) picks that launch site in the picker's Launch site choice before the craft is chosen.
                if (PickerSite is { } chosenSite)
                {
                    Check(flight!.OpenCraftPickerWindow?.SelectSite(chosenSite) == true, $"the runway picker must offer {chosenSite}");
                    _report["pickerSites"] = flight.OpenCraftPickerWindow?.SiteChoice is { } choice ? Enumerable.Range(0, choice.ItemCount).Select(choice.GetItemText).ToArray() : null;
                }
                flight!.OpenCraftPickerWindow?.ButtonFor(RunwayCraft)?.EmitSignal(BaseButton.SignalName.Pressed);
                Next(CrewFlowOn ? Step.CrewFlow : Step.WaitRunwayFlight);
                break;
            case Step.CrewFlow:
                CrewFlowTick(flight!);
                break;
            case >= Step.PvNoon and < Step.Finished:
                PadVesselTick(flight!);
                break;
            case Step.WaitRunwayFlight:
                if (_stepSeconds >= SettleSeconds)
                    OnRunwayFlight(flight!);
                break;
        }
    }

    // ---- steps -------------------------------------------------------------------------------------------------------------------

    private void OnHubReady(Boot flight)
    {
        var session = flight.Session!;
        var site = flight.Site!;
        _report["hubReadySeconds"] = Math.Round(_stepSeconds, 1);
        _report["hubActive"] = flight.HubActive;
        _report["hubVessels"] = session.VesselCount;
        _report["hubSessionFrozen"] = session.Frozen;
        _report["facilitiesBuilt"] = site.FacilitiesBuilt;
        _report["facilityCount"] = site.FacilityCount;
        _report["facilityNames"] = site.BuiltFacilityNames.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        _report["activeGame"] = flight.ActiveGameSlug;
        _report["facilityTierBuilt"] = flight.FacilityTierBuilt;
        _report["siteTier"] = site.Tier;
        _report["tieredFacilitiesBelowTier3"] = site.TieredFacilitiesBelowTier3;
        _report["tieredFacilitiesBuilt"] = site.ChosenTierPrefabs.Count;
        _report["runwayEndsSiteOffset"] = flight.RunwayEndsSiteOffset is { } ends
            ? new[] { new[] { ends.End09.X, ends.End09.Y, ends.End09.Z }, new[] { ends.End27.X, ends.End27.Y, ends.End27.Z } }
            : null;
        _report["padSpawnMarkerSiteOffset"] = flight.PadSpawnMarker is { } marker ? new[] { marker.X, marker.Y, marker.Z } : null;
        var expectedTier = _tier ?? GameInfo.MaxFacilityTier;
        Check(flight.FacilityTierBuilt == expectedTier && site.Tier == expectedTier, $"the space centre must be built at the active game's tier {expectedTier}");
        Check(expectedTier < 3 ? site.TieredFacilitiesBelowTier3 > 0 : site.TieredFacilitiesBelowTier3 == 0, "tier 1 and 2 must pick other prefabs than tier 3 for some facility, tier 3 none");
        _report["titleLine"] = flight.Hub!.View.StatusText;
        Check(flight.HubActive && session.VesselCount == 0 && session.Frozen, "a new game must enter the hub with no vessel and a frozen session");
        Check(!flight.FlightHud!.Visible, "the flight HUD is hidden in the hub");
        Next(Step.Overview);
    }

    /// <summary>
    /// Plan 293: a free view 15 m over the pad looking straight up (the screen's up pointing away from the sun), so the picture is the sky overhead.
    /// </summary>
    private void PlaceSky(Boot flight)
    {
        var camera = flight.FlightCamera!;
        var up = camera.Up.Normalized();
        var toSun = flight.Sun!.DirectionToSun;
        var horizontal = toSun - up * toSun.Dot(up);
        var screenUp = horizontal.LengthSquared() > 1e-6 ? -horizontal.Normalized() : Vector3.Right;
        var position = up * 15f;
        camera.SetFreeView(position, position + up * 1000f, screenUp);
        _report["skySunElevationDegrees"] = Math.Round(Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(toSun.Dot(up), -1f, 1f))), 2);
    }

    /// <summary>
    /// Reads the sky: the mean colour of the middle band of the picture looking straight up must match the shared rule's sky brightness for the hub's sun
    /// (<see cref="AtmosphereNodes.ZenithBrightness"/>, the mean of the three tone-mapped channels), the picture must be blue over red, the sun light must be on and
    /// the starfield dimmed by the sky. Numbers in the report; the limit is the plan's 10 percent of the display range.
    /// </summary>
    private void MeasureSky(Boot flight)
    {
        var path = Path.Combine(_outDir, "hub-sky.png");
        Shot("hub-sky.png");
        var image = Image.LoadFromFile(path);
        image.Convert(Image.Format.Rgb8);
        var data = image.GetData();
        int w = image.GetWidth(), h = image.GetHeight();
        double[] Band(int band)
        {
            double r = 0, g = 0, b = 0;
            long n = 0;
            for (var y = h * band / 3; y < h * (band + 1) / 3; y++)
                for (var x = 0; x < w; x++)
                {
                    var i = (y * w + x) * 3;
                    r += data[i]; g += data[i + 1]; b += data[i + 2]; n++;
                }
            return new[] { r / n / 255.0, g / n / 255.0, b / n / 255.0 };
        }
        var top = Band(0);
        var mid = Band(1);
        var atmosphere = flight.Atmosphere!;
        var midMean = (mid[0] + mid[1] + mid[2]) / 3.0;
        var topMean = (top[0] + top[1] + top[2]) / 3.0;
        _report["skyTopBand"] = top.Select(v => Math.Round(v, 4)).ToArray();
        _report["skyMiddleBand"] = mid.Select(v => Math.Round(v, 4)).ToArray();
        _report["skyZenithBrightnessRule"] = Math.Round(atmosphere.ZenithBrightness, 4);
        _report["skyMiddleMean"] = Math.Round(midMean, 4);
        _report["skyTopMean"] = Math.Round(topMean, 4);
        _report["skyStarExposure"] = Math.Round(atmosphere.StarExposure, 4);
        _report["skySunLevel"] = Math.Round(atmosphere.SunLevel, 4);
        _report["skyShells"] = atmosphere.ShellCount;
        var elevation = (double)_report["skySunElevationDegrees"]!;
        if (elevation >= 20.0)
        {
            Check(atmosphere.ShellCount >= 1, "the hub must build the home body's atmosphere shell");
            Check(atmosphere.ZenithBrightness > 0.1, "with the sun up the rule's sky brightness over the pad must be above 0.1");
            Check(Math.Abs(midMean - atmosphere.ZenithBrightness) < 0.10, "the picture overhead must match the rule's sky brightness within 0.10");
            Check(mid[2] > mid[0], "the sky overhead must be blue over red");
            Check(midMean > 0.1, "the hub sky must not be black with the sun up");
        }
        RestoreCamera(flight);
    }

    private static void RestoreCamera(Boot flight) => flight.FlightCamera!.ClearFreeView();

    /// <summary>The external GUI windows the mod host holds now (owner, title, frame), read before and after the hub's warp to the morning.</summary>
    private static object[] WindowRows() =>
        (Periapsis.Sim.World.ExternalModules.Provider?.GuiWindows() ?? Array.Empty<Periapsis.Sim.World.ExternalGuiWindow>())
            .Select(w => (object)new
            {
                owner = w.Owner, id = w.Id, title = w.Title, x = Math.Round(w.X), y = Math.Round(w.Y), width = Math.Round(w.Width), height = Math.Round(w.Height),
                // The content's extent in the window's own units: a window narrower or shorter than this clips its content.
                contentRight = Math.Round(w.Elements.Count == 0 ? 0 : w.Elements.Max(e => e.X + e.Width)),
                contentBottom = Math.Round(w.Elements.Count == 0 ? 0 : w.Elements.Max(e => e.Y + e.Height)),
                elements = w.Elements.Count,
            })
            .ToArray();

    private double _clockUt;

    /// <summary>The difference between two "HH:MM" texts in minutes on a 24-hour clock (the shortest way round); the clock text is set a frame before this check reads the session.</summary>
    private static int ClockMinutesApart(string a, string b)
    {
        static int Minutes(string t) => int.Parse(t[..2], System.Globalization.CultureInfo.InvariantCulture) * 60 + int.Parse(t[3..], System.Globalization.CultureInfo.InvariantCulture);
        var d = Math.Abs(Minutes(a) - Minutes(b));
        return Math.Min(d, 1440 - d);
    }

    private void StartClockChecks(Boot flight)
    {
        var session = flight.Session!;
        _report["clockAtStart"] = flight.Hub!.View.ClockText;
        Check(ClockMinutesApart(flight.Hub.View.ClockText, session.PadSolarTimeText) <= 1, "the hub must show the local solar time");
        Check(flight.Hub.View.SunButton.Visible && flight.Hub.View.WarpBar.Visible, "the hub must show the sun button and the warp bar");
        Shot("hub-clock-start.png");
        _report["windowsBeforeWarp"] = WindowRows();
        _clockUt = session.UniversalTime;
        Click(flight.Hub.View.WarpBar.Step(1).GetGlobalRect().GetCenter());
    }

    private void OnHover(Boot flight)
    {
        var picker = flight.Hub!.Picker;
        _report["hoverFacility"] = picker.Hovered;
        _report["hoverLabel"] = flight.Hub.View.HoverLabel is { } label ? new[] { label.Name, label.Hint } : null;
        _report["hoverGlowMeshes"] = picker.GlowCount;
        _pickMs.Add(picker.LastPickMilliseconds);
        Check(picker.Hovered == "LaunchPad", $"hovering the pad's projected point must hover 'LaunchPad', got '{picker.Hovered}'");
        Check(picker.GlowCount > 0, "the hovered facility must glow");
        Shot("hub-hover.png");
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_HOVER_SWEEP") == "1")
        {
            _sweepNames = flight.Site!.BuiltFacilityNames.OrderBy(n => n, StringComparer.Ordinal).ToList();
            // Plan 496 diagnostics: PERIAPSIS_SWEEP_ONLY="A,B" keeps those facilities, PERIAPSIS_SWEEP_DISTANCE the near camera's metres, PERIAPSIS_SWEEP_PITCH its degrees above the horizon.
            if (System.Environment.GetEnvironmentVariable("PERIAPSIS_SWEEP_ONLY") is { Length: > 0 } only)
                _sweepNames = _sweepNames.Where(n => only.Split(',').Contains(n)).ToList();
            _sweepIndex = 0;
            Next(Step.Sweep);
            return;
        }
        OpenResearch(flight);
        Next(Step.Research);
    }

    /// <summary>
    /// Plan 406: the research building's window in the real hub. The session is made a science game with one subject met, the window opened as the building's click opens it, and a few frames later
    /// <see cref="CheckResearch"/> reads it; a sandbox game (the check's own) gets the notice instead, which the sim test covers.
    /// </summary>
    private void OpenResearch(Boot flight)
    {
        var session = flight.Session!;
        session.GameMode = "Science";
        var ledger = session.RealScienceLedger!;
        var e = new Periapsis.Sim.Science.ScienceEvent(Periapsis.Sim.Science.ScienceEventKind.Recovered, session.UniversalTime, "V", "p", "crewReport@KerbinSrfLandedLaunchPad", "crewReport", "Kerbin",
            Periapsis.Sim.Science.ScienceSituation.Landed, 5.0, 0.0);
        ledger.Record(e with { Kind = Periapsis.Sim.Science.ScienceEventKind.Collected });
        ledger.Record(e);
        flight.Hub!.View.OpenScienceArchive(session, true);
    }

    private void CheckResearch(Boot flight)
    {
        var session = flight.Session!;
        var window = flight.Hub!.View.Archive;
        var view = window?.GetViewportRect().Size ?? Vector2.Zero;
        _report["researchRows"] = window?.RowTexts.ToArray();
        _report["researchHeader"] = window?.HeaderText;
        Check(window is { Visible: true, RowCount: 1 }, $"the research building's archive must list the one subject, got {window?.RowCount}");
        Check(window is not null && window.GlobalPosition.X >= 0 && window.GlobalPosition.Y >= 0 && window.GlobalPosition.X + window.Size.X <= view.X + 1 && window.GlobalPosition.Y + window.Size.Y <= view.Y + 1,
            "the archive window must be on screen");
        Shot("hub-research.png");
        flight.Hub.View.OpenScienceArchive(session, false);
        session.RealScienceLedger!.LoadFrom(null);
        session.GameMode = "Sandbox";
        Check(!flight.Hub.View.Archive!.Visible, "the archive closes");
        OpenComplex(flight);
        Next(Step.Complex);
    }

    private sealed class CheckPurse : Periapsis.Sim.Crew.ICrewFunds
    {
        public double Balance { get; set; } = 100000;

        public bool TrySpend(double amount)
        {
            if (Balance < amount)
                return false;
            Balance -= amount;
            return true;
        }
    }

    /// <summary>Plan 408: the astronaut complex as the building's click opens it, in a career game with funds in hand.</summary>
    private void OpenComplex(Boot flight)
    {
        var session = flight.Session!;
        session.GameMode = "Career";
        session.CrewFunds = new CheckPurse();
        flight.ClickFacility("AstronautComplex");
    }

    private void CheckComplex(Boot flight)
    {
        var session = flight.Session!;
        var window = flight.Hub!.View.Complex;
        var view = window?.GetViewportRect().Size ?? Vector2.Zero;
        _report["complexHeader"] = window?.HeaderText;
        _report["complexCrew"] = window?.CrewTexts.ToArray();
        _report["complexApplicants"] = window?.ApplicantTexts.ToArray();
        var crew = session.Roster.Members.Count(m => m.IsPlayerCrew);
        Check(window is { Visible: true } && window.CrewTexts.Count == crew && crew > 0, $"the complex must list the {crew} crew, got {window?.CrewTexts.Count}");
        Check(window is not null && window.CrewTexts.All(t => t.Contains("-----")), "career crew start at level 0 (five empty stars)");
        Check(window is not null && window.ApplicantTexts.Count == Periapsis.Sim.Crew.CrewHiring.ApplicantCount, "the complex must offer the applicants");
        Check(window is not null && window.GlobalPosition.X >= 0 && window.GlobalPosition.Y >= 0 && window.GlobalPosition.X + window.Size.X <= view.X + 1 && window.GlobalPosition.Y + window.Size.Y <= view.Y + 1,
            "the complex window must be on screen");
        Shot("hub-complex.png");
        var first = window?.ApplicantTexts.FirstOrDefault() ?? "";
        window?.HireButton(0)?.EmitSignal(BaseButton.SignalName.Pressed);
        Check(session.Roster.Members.Count(m => m.IsPlayerCrew) == crew + 1, "pressing Hire must add one person to the roster");
        Check(window is not null && window.CrewTexts.Count == crew + 1 && !window.ApplicantTexts.Contains(first), "the lists must refresh: one more crew, the hired applicant gone");
        Shot("hub-complex-hired.png");
        flight.Hub.View.OpenAstronautComplex(session, false);
        session.CrewFunds = null;
        session.GameMode = "Sandbox";
        Click(_padPoint);
        Next(Step.ClickPad);
    }

    private List<string> _sweepNames = new();
    private int _sweepIndex;
    private int _sweepPhase;

    /// <summary>Plan 381: every built facility's hover glow from a near and a far camera (pictures <c>sweep-&lt;name&gt;-near|far.png</c>), to look for flicker and gaps.</summary>
    private void OnSweep(Boot flight)
    {
        var picker = flight.Hub!.Picker;
        var camera = flight.FlightCamera!;
        if (_sweepIndex >= _sweepNames.Count)
        {
            picker.ForceHover(null);
            camera.ClearFreeView();
            _report["sweepFacilities"] = _sweepNames.Count;
            _sweepIndex = 0;
            Click(_padPoint);
            Next(Step.ClickPad);
            return;
        }
        var name = _sweepNames[_sweepIndex];
        if (_sweepPhase > 0)
            Shot($"sweep-{name}-{(_sweepPhase == 1 ? "near" : "far")}.png");
        if (_sweepPhase >= 2 || flight.Site!.FacilityCentre(name) is null)
        {
            _sweepPhase = 0;
            _sweepIndex++;
            Next(Step.Sweep);
            return;
        }
        Aabb? box = null;
        foreach (var mesh in flight.Site.Meshes(name))
        {
            var world = mesh.GlobalTransform * mesh.GetAabb();
            box = box is { } known ? known.Merge(world) : world;
        }
        var centre = box!.Value.GetCenter();
        var size = box.Value.Size.Length();
        var up = flight.RadialUp.Normalized();
        var side = up.Cross(Vector3.Right);
        if (side.LengthSquared() < 1e-6f)
            side = up.Cross(Vector3.Forward);
        side = side.Normalized();
        var pitch = Mathf.DegToRad(float.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_SWEEP_PITCH"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pitchDegrees) ? pitchDegrees : 28f);
        var direction = side * Mathf.Cos(pitch) + up * Mathf.Sin(pitch);
        var distance = _sweepPhase == 0 ? (float.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_SWEEP_DISTANCE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var nearMetres) ? nearMetres : Math.Max(size * 1.6f, 25f)) : Math.Max(size * 1.6f, 25f) * 0f + 650f;
        camera.SetFreeView(centre + direction * (float)distance, centre, up);
        picker.ForceHover(System.Environment.GetEnvironmentVariable("PERIAPSIS_SWEEP_NOHOVER") == "1" ? null : name);
        _sweepPhase++;
        Next(Step.Sweep);
    }

    private void OnPickerOpen(Boot flight, string key, string site)
    {
        var picker = flight.OpenCraftPickerWindow;
        _report[key + "PickerOpen"] = picker is not null;
        _report[key + "PickerTitle"] = picker?.Title;
        _report[key + "PickerCraft"] = picker?.ListedNames.ToArray();
        Check(picker is not null, $"a click on the {site} must open the craft picker");
        var wanted = key == "pad" ? PadCraft : RunwayCraft;
        Check(picker?.ListedNames.Contains(wanted) == true, $"the {site}'s picker must list '{wanted}'");
        if (picker is null)
        {
            Finish();
            return;
        }
        _pickerNext = key == "pad" ? Step.PickKerbal : Step.PickAeris;
        Next(Step.PickerOwn);
    }

    private Step _pickerNext;

    /// <summary>Plan 327: the picker has "Own" and "Stock" tabs; a new game has no craft of its own, so it opens on Stock. Each tab is clicked with a real mouse event.</summary>
    private void PickerTabs(Boot flight, bool toOwn)
    {
        var picker = flight.OpenCraftPickerWindow;
        if (picker is null)
        {
            Fail("the craft picker closed before its tabs were checked");
            return;
        }
        var wanted = _pickerNext == Step.PickKerbal ? PadCraft : RunwayCraft;
        if (toOwn)
        {
            Check(picker.Tab == CraftSource.Install, "a game with no craft of its own must open the picker on the Stock tab");
            Check(picker.VisibleNames.Contains(wanted), $"the Stock tab must list '{wanted}'");
            Click(picker.TabButton(CraftSource.Game).GetGlobalRect().GetCenter());
        }
        else
        {
            Check(picker.Tab == CraftSource.Game, "a click on the Own tab must show it");
            Check(picker.VisibleNames.Count == 0 && !picker.ButtonFor(wanted)!.Visible, "the Own tab must not list the stock craft");
            Shot((_pickerNext == Step.PickKerbal ? "hub-picker" : "hub-runway-picker") + "-own.png");
            Click(picker.TabButton(CraftSource.Install).GetGlobalRect().GetCenter());
        }
    }

    private void OnPadFlight(Boot flight)
    {
        var session = flight.Session!;
        var hud = session.BuildFlightHudSnapshot();
        _report["padFlight"] = DescribeFlight(flight, hud);
        _report["windowsInFlight"] = WindowRows();
        _report["padDeck"] = MeasurePadDeck(flight);
        Check(!flight.HubActive, "picking a craft must leave the hub");
        Check(session.VesselCount == 1, $"Kerbal X must be the one vessel, got {session.VesselCount}");
        Check(session.IsLanded, "Kerbal X must stand landed on the pad");
        Check(session.PrimaryLaunchSite == "Pad", $"the launch site must be the pad, got '{session.PrimaryLaunchSite}'");
        Check(hud is { } h && Math.Abs(h.SurfaceSpeedMetresPerSecond) < 1.0, "Kerbal X must be at rest on the pad");
        _report["padCraftLaunched"] = Path.GetFileNameWithoutExtension(flight.LastLaunchedCraft ?? "");
        Shot("hub-pad-flight.png");
        // The flight menu's Space Centre button: saves the game, then the hub with the flight kept.
        flight.FlightHud!.RequestSpaceCentre();
        Next(Step.ReturnToHub);
    }

    private void OnReturned(Boot flight)
    {
        var session = flight.Session!;
        var slug = flight.ActiveGameSlug;
        var folder = new GameFolder(_flow.SavesRoot);
        var persistent = slug is null ? null : folder.ReadSavePointSfs(slug, GameFolder.PersistentName);
        var points = slug is null ? Array.Empty<string>() : folder.ListSavePoints(slug).Select(p => p.Name).ToArray();
        _report["returnHubActive"] = flight.HubActive;
        _report["returnVessels"] = session.VesselCount;
        _report["returnFrozen"] = session.Frozen;
        _report["autosavedPersistentBytes"] = persistent?.Length ?? 0;
        _report["savePointsAfterReturn"] = points;
        _report["resumeButtonVisible"] = flight.Hub!.View.ResumeButton.Visible;
        Check(flight.HubActive && session.Frozen && session.VesselCount == 1, "Space Centre must freeze the flight behind the hub and keep its vessel");
        Check(!string.IsNullOrEmpty(persistent), "Space Centre must autosave the persistent save point into the active game");
        Check(persistent?.Contains("Kerbal X", StringComparison.Ordinal) == true || (persistent?.Contains("VESSEL", StringComparison.Ordinal) ?? false), "the autosave must hold the vessel");
        Check(flight.Hub.View.ResumeButton.Visible, "the hub must offer Resume flight while a vessel is kept");
        Shot("hub-return.png");
        _report["windowsOnReturn"] = WindowRows();
        if (_padVessel)
        {
            BeginPadVesselSteps(flight);
            return;
        }
        // A click on the pad, with a vessel in the world, goes on with the flight (the Unity head's rule).
        _padPoint = FindFacilityPoint(flight, "LaunchPad", out _);
        Click(_padPoint);
        Next(Step.ClickPadResume);
    }

    private void OnPadResume(Boot flight)
    {
        var session = flight.Session!;
        // Plan 1608: a pad click with a vessel in the world lists the craft; it must not jump into the flight.
        var picker = flight.OpenCraftPickerWindow;
        _report["padClickWithVessel"] = new Dictionary<string, object?> { ["hubActive"] = flight.HubActive, ["frozen"] = session.Frozen, ["vessels"] = session.VesselCount, ["pickerOpen"] = picker is not null };
        Check(picker is not null && flight.HubActive && session.Frozen && session.VesselCount == 1, "a pad click with a vessel in the world must open the craft list and stay in the hub");
        picker?.Cancel();
        // The Resume flight button is the way back into the flight.
        (flight.Hub!.View.FindChild("ResumeFlight", true, false) as Button)?.EmitSignal(BaseButton.SignalName.Pressed);
        _report["resumeViaButton"] = new Dictionary<string, object?> { ["hubActive"] = flight.HubActive, ["frozen"] = session.Frozen };
        Check(!flight.HubActive && !session.Frozen, "the Resume flight button must go on with the flight");
        flight.FlightHud!.RequestSpaceCentre();
        Next(Step.ReturnAgain);
    }

    private void BeginRunwaySearch(Boot flight)
    {
        // The runway is some kilometres from the pad: the camera goes out and turns until a point of the runway is on screen.
        _yawIndex = 0;
        flight.FlightCamera!.Distance = 2800.0;
        flight.FlightCamera.PitchDegrees = 40.0;
        flight.FlightCamera.YawDegrees = 0.0;
        Next(Step.FindRunway);
    }

    private void OnRunwaySearch(Boot flight)
    {
        var point = FindFacilityPoint(flight, "Runway", out var how, gridOnly: true);
        if (point.X >= 0)
        {
            _runwayPoint = point;
            _report["runwayClickPoint"] = new[] { point.X, point.Y };
            _report["runwayClickFoundBy"] = how;
            _report["runwayCameraYawDegrees"] = flight.FlightCamera!.YawDegrees;
            Shot("hub-runway-view.png");
            Click(point);
            Next(Step.ClickRunway);
            return;
        }
        _yawIndex++;
        if (_yawIndex >= 12)
        {
            Fail("the runway could not be found on screen from any camera yaw");
            return;
        }
        flight.FlightCamera!.YawDegrees = _yawIndex * 30.0;
        _frames = 0;
    }

    /// <summary>The launch site the runway pick is made at, from <c>PERIAPSIS_HUB_SITE</c> (plan 346), or null for the space centre's own runway.</summary>
    private static SpawnSite? PickerSite =>
        System.Environment.GetEnvironmentVariable("PERIAPSIS_HUB_SITE") is { Length: > 0 } name && Enum.TryParse<SpawnSite>(name, true, out var site) ? site : null;

    private void OnRunwayFlight(Boot flight)
    {
        var session = flight.Session!;
        var hud = session.BuildFlightHudSnapshot();
        // The craft's heading as the runway scenario of plan 263 measures it: the assembly +Z axis against the site's north and east (it points at the tail of a plane, so the
        // nose is the opposite way), and the HUD's own number, which is the control point's forward and is reported beside it.
        var heading = double.NaN;
        if (session.TryPrimaryPhys(out _, out var body) && flight.Site is { } site)
        {
            var theta = body.RotationAngleAt(session.UniversalTime);
            var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * session.EffectiveAttitude).Normalized;
            var tail = attitude.Rotate(Vec3.UnitZ);
            var tailHeading = site.Frame.HeadingDegrees(new Periapsis.Data.Geometry.Vec3d(tail.X, tail.Y, tail.Z));
            _report["runwayTailAxisHeadingDegrees"] = tailHeading;
            heading = (tailHeading + 180.0) % 360.0;
        }
        var error = Math.Abs(((heading - 90.0 + 540.0) % 360.0) - 180.0);
        _report["runwayFlight"] = DescribeFlight(flight, hud);
        _report["runwayHudHeadingDegrees"] = hud?.HeadingDegrees;
        _report["runwayHeadingDegrees"] = heading;
        _report["runwayHeadingErrorDegrees"] = error;
        _report["runwayCraftLaunched"] = Path.GetFileNameWithoutExtension(flight.LastLaunchedCraft ?? "");
        Check(!flight.HubActive, "picking a craft must leave the hub");
        // Plan 794: a launch adds a craft and never removes the others, so the Kerbal X left standing on the pad by the pad flight stays beside Aeris 4A;
        // only the owner's path (CrewFlow: no pad flight first) has Aeris 4A alone.
        var expectedVessels = CrewFlowOn ? 1 : 2;
        Check(session.VesselCount == expectedVessels, $"Aeris 4A must be launched beside the pad flight's Kerbal X ({expectedVessels} vessel(s)), got {session.VesselCount}");
        Check(session.PrimaryLaunchSite == (PickerSite?.ToString() ?? "Runway"), $"the launch site must be {PickerSite?.ToString() ?? "the runway"}, got '{session.PrimaryLaunchSite}'");
        Check(session.IsLanded, "Aeris 4A must stand on the runway");
        // The sim aims a runway launch along the tier 3 strip (DemoFreePlaySession.StockRunway* constants); another tier's runway is a different strip, so the heading is only a check at tier 3.
        _report["runwayHeadingCheckSkippedBelowTier3"] = (_tier ?? GameInfo.MaxFacilityTier) < GameInfo.MaxFacilityTier;
        if (PickerSite is null && (_tier ?? GameInfo.MaxFacilityTier) == GameInfo.MaxFacilityTier)
            Check(error <= 1.0, $"Aeris 4A's heading must be 090 degrees within 1, got {heading:F2} (error {error:F2})");
        Shot("hub-runway-flight.png");
        Finish();
    }

    // ---- finding pixels and pushing input ---------------------------------------------------------------------------------------

    /// <summary>
    /// A screen point that picks the facility: the projection of its holder's origin when that picks it, else the point of a grid over the screen nearest the centre of
    /// all the points that do (<paramref name="gridOnly"/> skips the projection). (-1, -1) when no point does.
    /// </summary>
    /// <summary>
    /// Plan 2290: a visible site-vessel marker (<see cref="HubSiteMarkers"/>, a button over the pad's centre) takes a press before the hub does, and a press
    /// on it asks about the vessel instead of opening the craft list. Its place on screen is refreshed a few times a second, so whether it covers the pad's
    /// centre at the moment of a click depends on the frame; a point under it is not a facility point.
    /// </summary>
    private static bool UnderSiteMarker(Boot flight, Vector2 at)
    {
        foreach (var site in new[] { SpawnSite.Pad, SpawnSite.Runway })
        {
            if (flight.Hub?.Markers.ButtonFor(site) is { } button && button.GetGlobalRect().HasPoint(at))
                return true;
        }
        return false;
    }

    private Vector2 FindFacilityPoint(Boot flight, string facility, out string how, bool gridOnly = false)
    {
        var picker = flight.Hub!.Picker;
        var camera = flight.FlightCamera!;
        var site = flight.Site!;
        if (!gridOnly && site.Facility(facility) is { } holder && !camera.IsPositionBehind(holder.GlobalPosition))
        {
            var projected = camera.UnprojectPosition(holder.GlobalPosition);
            var hit = picker.PickAt(projected);
            _pickMs.Add(picker.LastPickMilliseconds);
            if (hit?.Name == facility && !UnderSiteMarker(flight, projected))
            {
                how = "projected origin";
                return projected;
            }
        }
        var size = flight.GetViewport().GetVisibleRect().Size;
        var points = new List<Vector2>();
        for (var y = 24f; y < size.Y - 24f; y += 12f)
        {
            for (var x = 24f; x < size.X - 24f; x += 12f)
            {
                var at = new Vector2(x, y);
                if (picker.PickAt(at)?.Name == facility && !UnderSiteMarker(flight, at))
                    points.Add(at);
                _pickMs.Add(picker.LastPickMilliseconds);
            }
        }
        how = "screen grid";
        if (points.Count == 0)
            return new Vector2(-1, -1);
        var centre = new Vector2(points.Average(p => p.X), points.Average(p => p.Y));
        return points.OrderBy(p => p.DistanceSquaredTo(centre)).First();
    }

    private void Motion(Vector2 at) => FlowCheckInput.Motion(GetViewport(), at);

    private void Click(Vector2 at) => FlowCheckInput.Click(GetViewport(), at);

    /// <summary>
    /// Plan 329: the lowest visible vertex of the craft's parts (launch clamps left out) against the first drawn pad surface under it, along the site's up.
    /// Negative: the engine is below the deck.
    /// </summary>
    private static Dictionary<string, object?> MeasurePadDeck(Boot flight)
    {
        var result = new Dictionary<string, object?>();
        if (flight.Vessel is not { } vessel || flight.Site is not { } site || flight.Session is not { } session)
            return result;
        var up = flight.RadialUp.Normalized();
        var frame = session.CaptureFrame();
        var parts = frame.Vessels.Count > 0 ? frame.Vessels[0].Parts : null;
        var lowest = Vector3.Zero;
        var lowestHeight = double.PositiveInfinity;
        string? lowestPart = null;
        for (var i = 0; i < vessel.PartNodes.Count; i++)
        {
            var name = parts is not null && i < parts.Count ? parts[i].PartName : null;
            if (name is not null && name.StartsWith("launchClamp", StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var mi in Meshes(vessel.PartNodes[i]))
            {
                var xf = mi.GlobalTransform;
                foreach (var v in mi.Mesh.GetFaces())
                {
                    var w = xf * v;
                    var h = w.Dot(up);
                    if (h < lowestHeight)
                    {
                        lowestHeight = h;
                        lowest = w;
                        lowestPart = name;
                    }
                }
            }
        }
        result["lowestPart"] = lowestPart;
        if (lowestPart is not null && site.TryRayCast(lowest + up * 6.0, -up, out var hit, out var mesh, "LaunchPad"))
        {
            result["lowestAboveDeckMetres"] = Math.Round((lowest - hit).Dot(up), 4);
            result["deckObject"] = mesh?.GetParent()?.Name.ToString();
        }
        // Every drawn surface under the lowest vertex, top to bottom (height relative to the vertex; positive: the surface is below it).
        var column = new List<string>();
        var origin = lowest + up * 6.0;
        for (var k = 0; k < 8 && site.TryRayCast(origin, -up, out var h2, out var m2, "LaunchPad"); k++)
        {
            column.Add($"{m2?.GetParent()?.Name}:{(lowest - h2).Dot(up):F3}");
            origin = h2 - up * 0.002;
        }
        result["surfaceColumn"] = column;
        result["facilityTier"] = flight.FacilityTierBuilt;
        return result;
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D mi && mi.Mesh is not null && mi.IsVisibleInTree())
                yield return mi;
            foreach (var deeper in Meshes(child))
                yield return deeper;
        }
    }

    private void Shot(string name) => _flow.SaveShot(Path.Combine(_outDir, name));

    private static Dictionary<string, object?> DescribeFlight(Boot flight, FlightHudSnapshot? hud)
    {
        var session = flight.Session!;
        return new Dictionary<string, object?>
        {
            ["vessels"] = session.VesselCount,
            ["landed"] = session.IsLanded,
            ["launchSite"] = session.PrimaryLaunchSite,
            ["ut"] = session.UniversalTime,
            ["frozen"] = session.Frozen,
            ["surfaceSpeedMetresPerSecond"] = hud?.SurfaceSpeedMetresPerSecond,
            ["headingDegrees"] = hud?.HeadingDegrees,
            ["pitchDegrees"] = hud?.PitchDegrees,
        };
    }

    // ---- bookkeeping -------------------------------------------------------------------------------------------------------------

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
        _report["pickMillisecondsMean"] = _pickMs.Count > 0 ? Math.Round(_pickMs.Average(), 3) : null;
        _report["pickMillisecondsMax"] = _pickMs.Count > 0 ? Math.Round(_pickMs.Max(), 3) : null;
        _report["picks"] = _pickMs.Count;
        _report["totalSeconds"] = Math.Round(_seconds, 1);
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, "harness-hub.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] hub scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
