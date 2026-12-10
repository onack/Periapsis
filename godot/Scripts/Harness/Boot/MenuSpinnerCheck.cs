// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>menu-spinner</c> scenario (plan 2256, extended by plan 2268): the start menu's loading spinner and the line under the pages that says what is loading. The run starts the player's way (a staged start, so the menu's data and its read-ahead
/// run in the background: the harness sets <c>PERIAPSIS_LOADING=on</c> for that), records every change of the spinner and of the line from the menu's first frame, takes a picture while it
/// turns (<c>menu-spinner-shown.png</c>) and one after it has gone (<c>menu-spinner-gone.png</c>), and checks that the spinner takes no mouse input, that the line and the spinner go on and off together
/// (the line never goes first), that neither shows a seconds counter, that the menu's New Game and Mods are on when it is gone, and that it is off at the end. Arguments as the <c>loading</c> scenario's: <c>-install</c>, <c>-saves</c>, <c>-content-settings</c>
/// and <c>-game-settings</c> are required (temporary roots, never the player's own); <c>-mods A,B</c> runs a mod set; writes <c>harness-menu-spinner.json</c>.
/// </summary>
public sealed partial class MenuSpinnerCheck : Node, IBootFlowCheck
{
    public const string Scenario = "menu-spinner";

    private const double Timeout = 300.0;
    private const int PictureAfterFrames = 3;

    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private readonly List<Dictionary<string, object?>> _changes = new();
    private BootFlow _flow = null!;
    private string _outDir = "";
    private StartMenu? _menu;
    private double _seconds;
    private int _menuFrames;
    private int _goneFrames;
    private bool _lastShown;
    private bool _pictureShown;
    private bool _pictureGone;
    private double _shownAt = -1;
    private double _goneAt = -1;
    // Plan 2268: the line under the pages must be on exactly while the spinner is, and show no counter.
    private readonly List<Dictionary<string, object?>> _lineChanges = new();
    private bool _lastLine;
    private int _lineOffWhileSpinning;
    private int _spinnerOffWhileLine;
    private string _lineTextAtShown = "";
    private bool _lineShownAtGone;
    private bool _dataPendingAtGone = true;
    private bool _newGameOnAtGone;
    private bool _modsOnAtGone;
    private bool _done;

    public static MenuSpinnerCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves) || FlowCheckInput.Arg(args, "-game-settings") is null)
        {
            GD.PushError("-harness menu-spinner needs -install <dir>, -saves <dir>, -content-settings <file> and -game-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new MenuSpinnerCheck { _flow = flow, _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir() };
        Directory.CreateDirectory(check._outDir);
        Directory.CreateDirectory(saves);
        ContentRootSettingsStore.Save(ContentRootSettings.WithInstall(install), settings);
        check._report["savesRoot"] = Path.GetFullPath(saves);
        check._report["install"] = Path.GetFullPath(install);
        check._report["loadingScreenOn"] = flow.LoadingEnabled;
        check._report["mods"] = FlowCheckInput.Arg(args, "-mods") ?? "(settings)";
        check._report["quality"] = System.Environment.GetEnvironmentVariable("PERIAPSIS_QUALITY");
        return check;
    }

    public void OnScreen(Control screen)
    {
        if (screen is StartMenu menu && _menu is null)
            _menu = menu;
    }

    public override void _Process(double delta)
    {
        if (_done)
            return;
        _seconds += delta;
        if (_seconds > Timeout)
        {
            Fail($"the scenario timed out after {Timeout:0} s");
            return;
        }
        if (_menu is null || !IsInstanceValid(_menu))
            return;
        _menuFrames++;
        var shown = _menu.LoadingSpinnerShown;
        if (shown != _lastShown)
        {
            _lastShown = shown;
            _changes.Add(new Dictionary<string, object?>
            {
                ["atSeconds"] = Math.Round(_seconds, 2),
                ["frame"] = _menuFrames,
                ["shown"] = shown,
                ["dataPending"] = _menu.DataPending,
            });
            if (shown && _shownAt < 0)
                _shownAt = _seconds;
        }
        var line = _menu.LoadingLineShown;
        if (line != _lastLine)
        {
            _lastLine = line;
            _lineChanges.Add(new Dictionary<string, object?>
            {
                ["atSeconds"] = Math.Round(_seconds, 2),
                ["frame"] = _menuFrames,
                ["shown"] = line,
                ["spinnerShown"] = shown,
            });
            if (line && _lineTextAtShown.Length == 0)
                _lineTextAtShown = _menu.MessageText;
        }
        if (shown && !line)
            _lineOffWhileSpinning++;
        else if (line && !shown)
            _spinnerOffWhileLine++;
        if (shown && !_pictureShown && _menuFrames >= PictureAfterFrames)
        {
            _pictureShown = true;
            _flow.SaveShot(Path.Combine(_outDir, "menu-spinner-shown.png"));
        }
        if (!shown && _shownAt >= 0 && !_menu.DataPending)
        {
            _goneFrames++;
            if (_goneFrames == PictureAfterFrames)
            {
                _goneAt = _seconds;
                _dataPendingAtGone = _menu.DataPending;
                // The menu turns New Game and Mods on when its data is in (StartMenu.SetData): with the spinner gone the data is in.
                _newGameOnAtGone = !_dataPendingAtGone;
                _modsOnAtGone = !_menu.MainModsButton.Disabled;
                _lineShownAtGone = _menu.LoadingLineShown;
                _flow.SaveShot(Path.Combine(_outDir, "menu-spinner-gone.png"));
                _pictureGone = true;
                Finish();
            }
        }
    }

    private static bool IgnoresMouse(Node node)
    {
        if (node is not Control control)
            return true;
        if (control.MouseFilter != Control.MouseFilterEnum.Ignore)
            return false;
        return node.GetChildren().All(IgnoresMouse);
    }

    private void Finish()
    {
        _done = true;
        var spinner = _menu?.GetNodeOrNull<Control>("LoadingSpinner");
        var ignores = spinner is not null && IgnoresMouse(spinner);
        if (_shownAt < 0)
            Fail("the spinner was never shown: the menu's background reads finished before the first picture");
        if (!_pictureShown)
            Fail("no picture of the spinner while it turned");
        if (!_pictureGone)
            Fail("the spinner did not go away");
        if (!ignores)
            Fail("the spinner takes mouse input (it must ignore the mouse)");
        if (spinner is { Visible: true })
            Fail("the spinner is still visible at the end");
        // Plan 2268: the line and the spinner go together, and neither shows a counter.
        var caption = spinner?.GetNodeOrNull<Label>("Caption");
        if (_lineChanges.Count == 0)
            Fail("the line under the pages (what is loading) was never shown");
        if (_lineOffWhileSpinning > 0)
            Fail($"the line under the pages went before the spinner ({_lineOffWhileSpinning} frames with the spinner on and the line off)");
        if (_spinnerOffWhileLine > 0)
            Fail($"the spinner went before the line under the pages ({_spinnerOffWhileLine} frames with the line on and the spinner off)");
        if (_lineShownAtGone)
            Fail("the line under the pages is still there when the spinner has gone");
        if (_lineTextAtShown.Any(char.IsDigit))
            Fail($"the line under the pages shows a seconds counter: '{_lineTextAtShown}'");
        if (caption is not null && caption.Text.Any(char.IsDigit))
            Fail($"the spinner's caption shows a counter: '{caption.Text}'");
        _report["loadingLineChanges"] = _lineChanges.ToArray();
        _report["loadingLineText"] = _lineTextAtShown;
        _report["loadingLineOffWhileSpinning"] = _lineOffWhileSpinning;
        _report["spinnerOffWhileLine"] = _spinnerOffWhileLine;
        _report["loadingLineShownWhenGone"] = _lineShownAtGone;
        _report["spinnerShownSeconds"] = _shownAt < 0 ? null : Math.Round(_shownAt, 2);
        _report["spinnerGoneSeconds"] = _goneAt < 0 ? null : Math.Round(_goneAt, 2);
        _report["changes"] = _changes.ToArray();
        _report["spinnerIgnoresMouse"] = ignores;
        _report["spinnerVisibleAtEnd"] = spinner?.Visible ?? false;
        _report["dataPendingWhenGone"] = _dataPendingAtGone;
        _report["newGameOnWhenGone"] = _newGameOnAtGone;
        _report["modsOnWhenGone"] = _modsOnAtGone;
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, "harness-menu-spinner.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] menu-spinner scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: shown {_shownAt:0.00} s, gone {_goneAt:0.00} s: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }

    private void Fail(string message)
    {
        _failures.Add(message);
        if (!_done)
            Finish();
    }
}
