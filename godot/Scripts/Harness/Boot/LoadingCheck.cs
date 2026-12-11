// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Periapsis.Data.Content;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>loading</c> scenario (plan 420): a new game is made, played through the controls and loaded again, with every long transition timed by <see cref="LoadTimeline"/> and, with the loading
/// screen on, watched frame by frame. In order: a new game (menu to space-centre hub), the assembly building opened, Kerbal X launched from it, the space centre again (the game is saved on the
/// way), the main menu, then Continue (the saved flight loaded). For each load: the total, the longest frame, the frames over 100 ms, the steps; with the screen on also that the screen
/// was up from the first frame to the ready one, that the menu's planet scene was behind the loads that start from the menu, that the bar never went back and that the screen is gone at the
/// end; pictures of the screen early, in the middle and late in the two menu loads (<c>loading-hub-1.png</c> to <c>-3</c>, <c>loading-save-1.png</c> to <c>-3</c>) and of the others. Run it with
/// <c>PERIAPSIS_MENU_SCENE=on</c> so the planet is behind the menu and with <c>PERIAPSIS_LOADING=off</c> for the timings of the code before plan 420. Arguments as the <c>funds</c> scenario's: <c>-install</c>,
/// <c>-saves</c>, <c>-content-settings</c> and <c>-game-settings</c> are required (never the player's own); writes <c>harness-loading.json</c>.
/// </summary>
public sealed partial class LoadingCheck : Node, IBootFlowCheck
{
    public const string Scenario = "loading";

    private const string GameName = "Loading harness";
    private const double Timeout = 900.0;

    private readonly List<Func<bool>> _steps = new();
    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private readonly List<Dictionary<string, object?>> _loads = new();
    private BootFlow _flow = null!;
    private string _outDir = "";
    private StartMenu? _menu;
    private int _index;
    private int _frames;
    private double _stepSeconds;
    private double _seconds;
    private bool _done;
    private bool _stepStarted;
    private bool _screenOn;
    private double _menuWait;

    // what the screen did during the load being watched
    private string _watching = "";
    private int _screenFrames;
    private int _backdropFrames;
    private int _framesWithoutScreen;
    private double _lastShown = -1;
    private bool _barWentBack;
    private float _minBackdrop = 1f;
    private readonly HashSet<string> _stepTexts = new();
    private int _shots;
    private string _shotPrefix = "";
    private readonly List<string> _loadTitles = new();

    private Boot Flight => _flow.Flight!;

    public static LoadingCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves) || FlowCheckInput.Arg(args, "-game-settings") is null)
        {
            GD.PushError("-harness loading needs -install <dir>, -saves <dir>, -content-settings <file> and -game-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new LoadingCheck { _flow = flow, _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir() };
        Directory.CreateDirectory(check._outDir);
        Directory.CreateDirectory(saves);
        ContentRootSettingsStore.Save(ContentRootSettings.WithInstall(install), settings);
        check._report["savesRoot"] = Path.GetFullPath(saves);
        check._screenOn = flow.LoadingEnabled;
        // -loading-menu-wait <seconds>: how long the scenario sits in the menu before each load (a player takes seconds to choose; the preloads of plan 420 use that time).
        check._menuWait = double.TryParse(FlowCheckInput.Arg(args, "-loading-menu-wait"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var wait) ? wait : 0.0;
        check._report["menuWaitSeconds"] = check._menuWait;
        check._report["loadingScreenOn"] = check._screenOn;
        check._report["quality"] = System.Environment.GetEnvironmentVariable("PERIAPSIS_QUALITY");
        check.BuildSteps();
        LoadTimeline.Completed += check.OnLoadCompleted;
        return check;
    }

    public void OnScreen(Control screen)
    {
        if (screen is StartMenu menu)
            _menu = menu;
    }

    public override void _ExitTree() => LoadTimeline.Completed -= OnLoadCompleted;

    private void OnLoadCompleted(string title, double ms)
    {
        var load = new Dictionary<string, object?>
        {
            ["title"] = title,
            ["totalMs"] = Math.Round(ms),
            ["longestFrameMs"] = Math.Round(LoadTimeline.LastLongestFrameMs),
            ["framesOver100ms"] = LoadTimeline.LastFramesOver100,
            ["frames"] = LoadTimeline.LastFrames,
            ["steps"] = LoadTimeline.LastSteps.Select(s => $"{s.Text} {s.Ms:0}").ToArray(),
        };
        if (_screenOn && _watching.Length > 0)
        {
            load["screenFrames"] = _screenFrames;
            load["framesWithBackdrop"] = _backdropFrames;
            load["stepTexts"] = _stepTexts.ToArray();
            load["barWentBack"] = _barWentBack;
            load["shots"] = _shots;
        }
        _loads.Add(load);
    }

    public override void _Process(double delta)
    {
        if (_done)
            return;
        _frames++;
        _seconds += delta;
        _stepSeconds += delta;
        Watch();
        try
        {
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
            GD.PushError($"[Periapsis.Godot] loading scenario step {_index} failed: {ex}");
            Fail($"step {_index} threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Called every frame: while a load is being watched, what the loading screen shows.</summary>
    private void Watch()
    {
        if (_watching.Length == 0 || !_screenOn)
            return;
        if (LoadingScreen.Current is { IsFinished: false } screen)
        {
            _screenFrames++;
            if (_flow.MenuSceneNow is not null)
                _backdropFrames++;
            if (screen.StepText.Length > 0)
                _stepTexts.Add(screen.StepText);
            if (_lastShown > screen.ShownFraction + 1e-6)
                _barWentBack = true;
            _lastShown = screen.ShownFraction;
            _minBackdrop = Math.Min(_minBackdrop, screen.BackdropAlpha);
            // Pictures when the bar passes a third and two thirds, and one at the start.
            if (_shotPrefix.Length > 0 && ((_shots == 0 && screen.Frames >= 4) || (_shots == 1 && screen.ShownFraction >= 0.35) || (_shots == 2 && screen.ShownFraction >= 0.70)))
            {
                _shots++;
                _flow.SaveShot(Path.Combine(_outDir, $"{_shotPrefix}-{_shots}.png"));
                _report[$"{_shotPrefix}-{_shots}"] = $"{screen.StepText} at {screen.ShownFraction:0.00} ({screen.PercentText})";
            }
        }
        else if (_screenFrames > 0 && _framesWithoutScreen++ == 0)
        {
            // The screen was up and is gone: the load that was watched ended. Plan 486: what the first frame without it shows, the bar's last value and what was still arriving.
            var editor = _flow.Flight?.ActiveEditor;
            _report[$"reveal-{_watching}"] = new Dictionary<string, object?>
            {
                ["lastBarFraction"] = Math.Round(_lastShown, 3),
                ["editorInteriorReady"] = editor?.InteriorReady,
                ["editorPicturesPending"] = editor?.PicturesPending,
            };
            if (_watching == "editor")
                _flow.SaveShot(Path.Combine(_outDir, "loading-editor-reveal.png"));
            Check(_lastShown >= 0.98, $"{_watching}: the loading screen went at a bar of {_lastShown:0.00}, before the load was complete");
            if (_watching == "editor" && editor is not null)
                Check(editor.InteriorReady && editor.PicturesPending == 0, $"editor: the screen went with the interior ready {editor.InteriorReady} and {editor.PicturesPending} part pictures still to come");
        }
    }

    private void StartWatching(string name, string? shotPrefix)
    {
        _watching = name;
        _shotPrefix = shotPrefix ?? "";
        _screenFrames = 0;
        _backdropFrames = 0;
        _framesWithoutScreen = 0;
        _lastShown = -1;
        _minBackdrop = 1f;
        _barWentBack = false;
        _stepTexts.Clear();
        _shots = 0;
    }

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

    private void Shot(string name) => _flow.SaveShot(Path.Combine(_outDir, name));

    private static void Press(BaseButton? button) => button?.EmitSignal(BaseButton.SignalName.Pressed);

    private string InstallCraft(string folder, string name) => Path.Combine(_flow.InstallRoot, "Ships", folder, name + ".craft");

    /// <summary>After a watched load: the screen must be gone, the scene ready, and (when it was on) have been up, with the planet behind it for a load from the menu.</summary>
    private void CheckLoad(string name, bool fromMenu)
    {
        var load = _loads.LastOrDefault();
        Check(load is not null, $"{name}: no load was timed");
        if (_screenOn)
        {
            Check(_screenFrames >= 3, $"{name}: the loading screen must be up for the load (frames with it: {_screenFrames})");
            Check(LoadingScreen.Current is null, $"{name}: the loading screen must be gone once the scene is ready");
            Check(!_barWentBack, $"{name}: the bar went backwards");
            // Plan 509: a load over a running scene hides it completely until the screen itself goes (a load from the menu has the planet scene as its own backdrop).
            if (!fromMenu)
                Check(_minBackdrop >= 0.999f, $"{name}: the loading screen's backdrop was see-through (lowest opacity {_minBackdrop:0.00}) while it was up");
            Check(_stepTexts.Count >= (fromMenu ? 4 : 1), $"{name}: the screen must name the steps (saw {_stepTexts.Count})");
            if (fromMenu && _flow.MenuSceneNow is null && System.Environment.GetEnvironmentVariable("PERIAPSIS_MENU_SCENE") == "on")
                Check(_backdropFrames >= 3, $"{name}: the menu's planet scene must stay behind the loading screen (frames {_backdropFrames})");
            Check(_flow.MenuSceneNow is null, $"{name}: the menu's backdrop must be gone once the scene is ready");
        }
        _watching = "";
    }

    private void BuildSteps()
    {
        // A. A new game: menu to the space-centre hub.
        Do(() => { });
        // Plan 2174: a player's menu is on screen before its New Game and Mods pages have their data; New Game is pressed once they have (the button is off until then).
        _steps.Add(() => _menu is not null && _frames >= 6 && !_menu.DataPending);
        _steps.Add(() => _stepSeconds >= _menuWait);
        DoThenWait(() =>
        {
            _menu!.OpenNewGame();
            Press(_menu.ModeButton("Sandbox"));
        }, 3);
        DoThenWait(() =>
        {
            // A sandbox game is created by Proceed itself (no difficulty page).
            StartWatching("hub", "loading-hub");
            _menu!.Proceed(GameName);
        }, 2);
        WaitUntil(() => Flight is { SceneReady: true, HubActive: true } && !LoadTimeline.Active, 300, "the hub");
        Do(() =>
        {
            CheckLoad("new game to hub", fromMenu: true);
            _report["railFirstEntry"] = RailSnapshot();
        });
        WaitSeconds(1.0);

        // B. The assembly building (the editor is built the first time).
        DoThenWait(() =>
        {
            StartWatching("editor", "loading-editor");
            Flight.ClickFacility("VehicleAssemblyBuilding");
        }, 2);
        WaitUntil(() => Flight is { TransitionBusy: false } && Flight.ActiveEditor?.InteriorReady == true && !LoadTimeline.Active, 300, "the editor");
        Do(() => CheckLoad("editor", fromMenu: false));
        DoThenWait(() => Flight.ActiveEditor?.LoadFile(InstallCraft("VAB", "Kerbal X")), 3);
        WaitSeconds(2.0);

        // C. Launch Kerbal X from the editor.
        DoThenWait(() =>
        {
            StartWatching("launch", "loading-launch");
            Flight.ActiveEditor!.Launch();
        }, 2);
        WaitUntil(() => Flight is { HubActive: false, TransitionBusy: false } && Flight.Session?.VesselCount == 1 && !LoadTimeline.Active, 300, "the launch");
        Do(() => CheckLoad("launch", fromMenu: false));
        WaitSeconds(2.0);

        // D. Back to the space centre (the game is saved on the way). A few milliseconds of work: no loading screen, and the hub is there at once.
        DoThenWait(() => Flight.RequestSpaceCentre(), 2);
        WaitUntil(() => Flight is { HubActive: true, TransitionBusy: false }, 60, "the space centre");
        Do(() => Check(LoadingScreen.Current is null, "going back to the space centre needs no loading screen"));
        WaitSeconds(1.0);

        // E. The main menu, then Continue: the saved flight is loaded.
        DoThenWait(() => _flow.GoToMenu(), 3);
        _steps.Add(() => _menu is not null && _frames >= 8 && _menu.CanContinue);
        _steps.Add(() => _stepSeconds >= _menuWait);
        DoThenWait(() =>
        {
            StartWatching("save", "loading-save");
            _menu!.Continue();
        }, 2);
        WaitUntil(() => Flight is { SceneReady: true } && !LoadTimeline.Active, 300, "the saved game");
        Do(() =>
        {
            CheckLoad("saved game", fromMenu: true);
            _report["railSecondEntry"] = RailSnapshot(); // plan 2289: the second entry (the menu, then Continue) after the first hub
        });
        WaitSeconds(1.0);
        Do(() =>
        {
            Check(Flight.Session is not null && Flight.Session.VesselCount >= 1, "the saved game must hold the launched craft");
            Shot("loading-after-save.png");
        });

        // F. A save point that is not there: the load is given up, the loading screen goes and the menu says why.
        DoThenWait(() => _flow.GoToMenu(), 3);
        _steps.Add(() => _menu is not null && _frames >= 8);
        DoThenWait(() =>
        {
            var slug = new GameFolder(_flow.SavesRoot).FindGameByName(GameName)?.Slug ?? "";
            _menu!.Load(slug, "no-such-save-point");
        }, 2);
        WaitUntil(() => _flow.Flight is null && LoadingScreen.Current is null && _menu is { MessageText.Length: > 0 }, 60, "the menu after a refused load");
        Do(() =>
        {
            Check(_menu!.MessageText.Contains("Resume failed", StringComparison.Ordinal), $"the menu must say the resume failed (reads '{_menu.MessageText}')");
            Check(_flow.MenuSceneNow is not null || System.Environment.GetEnvironmentVariable("PERIAPSIS_MENU_SCENE") != "on", "the menu must have its planet scene again");
            _report["refusedLoadMessage"] = _menu.MessageText;
            Shot("loading-refused.png");
        });
    }

    /// <summary>
    /// Plan 2289: the tool rail's mod entries as the head reads them now (the toolbar's buttons: owner, key and whether each is on). FAR's
    /// entries are listed, and every owner is named, so an entry lost at a session's second entry shows here.
    /// </summary>
    private Dictionary<string, object?> RailSnapshot()
    {
        var buttons = Periapsis.Sim.World.ExternalModules.Provider is Periapsis.ModHost.Native.NativeModuleProvider native
            ? native.ToolbarButtons().ToList()
            : new List<Periapsis.Sim.World.ExternalToolbarButton>();
        bool IsFar(string owner) => owner.StartsWith("FerramAerospaceResearch", StringComparison.Ordinal);
        return new Dictionary<string, object?>
        {
            ["hubActive"] = Flight?.HubActive,
            ["total"] = buttons.Count,
            ["farEntries"] = buttons.Where(b => IsFar(b.Owner)).Select(b => $"{b.Owner} key={b.Key} on={b.On}").ToArray(),
            ["owners"] = buttons.Select(b => b.Owner).Distinct().OrderBy(o => o, StringComparer.Ordinal).ToArray(),
        };
    }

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
        _report["totalSeconds"] = Math.Round(_seconds, 1);
        _report["loads"] = _loads;
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, "harness-loading.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var load in _loads)
            GD.Print($"[Periapsis.Godot] loading scenario: '{load["title"]}' {load["totalMs"]} ms, longest frame {load["longestFrameMs"]} ms, {load["framesOver100ms"]} of {load["frames"]} frames over 100 ms");
        GD.Print($"[Periapsis.Godot] loading scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
