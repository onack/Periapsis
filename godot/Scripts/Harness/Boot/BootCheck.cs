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
/// The <c>boot</c> scenario (plan 272): drives the boot flow through the same members a click reaches, a frame apart so the screens render, and writes
/// <c>harness-boot.json</c> plus <c>boot-picker.png</c>, <c>boot-picker-invalid.png</c>, <c>boot-picker-valid.png</c>, <c>boot-menu.png</c>, <c>boot-load.png</c> and
/// <c>boot-flight.png</c> (plan 273: after New Game the picture is the space-centre hub, with no vessel). Arguments: <c>-content-settings &lt;file&gt;</c> (a file that does not exist yet, so no install is remembered) and <c>-saves &lt;dir&gt;</c>
/// (both required: the scenario refuses to run against the player's own settings and games), <c>-pick-install &lt;dir&gt;</c> (the folder entered in the picker),
/// <c>-out &lt;dir&gt;</c>, and either <c>-boot-load &lt;game slug&gt;/&lt;save point&gt;</c> (enter that save through the menu; nothing is seeded) or nothing (three games are
/// seeded and the Load page is read; plan 310 then deletes one game (the confirm page is cancelled once, then confirmed: only that game's folder goes), asks for a new game named like
/// another existing one (the confirm page is cancelled once, then confirmed: only that game is replaced), and enters the hub through it). Extra pictures:
/// <c>boot-delete-confirm.png</c>, <c>boot-deleted.png</c>, <c>boot-overwrite-confirm.png</c>.
/// </summary>
public sealed partial class BootCheck : Node, IBootFlowCheck
{
    public const string Scenario = "boot";

    private const int SettleFrames = 6;
    private const int FlightFrames = 120;
    private const double FlightTimeoutSeconds = 240.0;

    private enum Step { WaitScreen, PickerShot, InvalidShot, ValidShot, MenuShot, LoadShot, PointsShot, DeleteConfirmShot, DeleteDone, OverwriteConfirmShot, FlightWait, Finished }

    private BootFlow _flow = null!;
    private string _outDir = "";
    private string _pickInstall = "";
    private string? _bootLoad;
    private bool _seeded;
    private PathPicker? _picker;
    private StartMenu? _menu;
    private Step _step = Step.WaitScreen;
    private int _frames;
    private double _flightSeconds;
    private readonly Dictionary<string, object?> _report = new();
    private bool _failed;
    private bool _capCheck;
    private ulong _capStartUsec;
    private int _capStartFrames;
    private const double CapMeasureSeconds = 2.0;

    /// <summary>Builds the check from the command line; null (with the reason printed) when an argument it needs is missing.</summary>
    public static BootCheck? Create(BootFlow flow, string[] args)
    {
        string? Arg(string name)
        {
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return null;
        }

        var settings = Arg("-content-settings");
        var saves = Arg("-saves");
        var pick = Arg("-pick-install");
        if (string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves) || string.IsNullOrWhiteSpace(pick))
        {
            GD.PushError("-harness boot needs -content-settings <file>, -saves <dir> and -pick-install <install folder>: it never runs against the player's own settings or games.");
            return null;
        }
        if (File.Exists(settings) && !string.IsNullOrWhiteSpace(ContentRootSettingsStore.Load(settings).InstallPath))
        {
            GD.PushError("-content-settings already remembers an install; the scenario starts from none. Pass a file that does not exist.");
            return null;
        }
        var check = new BootCheck
        {
            _flow = flow,
            _outDir = Arg("-out") ?? OS.GetUserDataDir(),
            _pickInstall = pick,
            _bootLoad = Arg("-boot-load"),
            _capCheck = Array.Exists(args, a => string.Equals(a, "-frame-cap", StringComparison.OrdinalIgnoreCase)),
        };
        Directory.CreateDirectory(check._outDir);
        Directory.CreateDirectory(saves);
        if (check._bootLoad is null)
            check.Seed(new GameFolder(SavesLocation.ResolveForCurrentOs(saves)));
        return check;
    }

    /// <summary>Plan 2079: this check drives the install picker (it confirms the folder itself), so a picker in its run is not a hang.</summary>
    public bool PicksInstall => true;

    /// <summary>The flow shows a screen: remembers it and starts counting frames for it.</summary>
    public void OnScreen(Control screen)
    {
        if (screen is PathPicker picker)
        {
            _picker = picker;
            _menu = null;
            _step = Step.PickerShot;
            _frames = 0;
            _report["installRememberedAtStart"] = !string.IsNullOrWhiteSpace(ContentRootSettingsStore.Load(_flow.SettingsPath).InstallPath);
            _report["pickerShownFirst"] = true;
        }
        else if (screen is StartMenu menu)
        {
            _menu = menu;
            _picker = null;
            _step = Step.MenuShot;
            _frames = 0;
            if (_capCheck)
            {
                // Plan 360 (-frame-cap): vertical sync off, then the menu's frame rate is read over a couple of seconds.
                _flow.Settings.SetGraphics(_flow.Settings.Graphics.WithVSync(false));
                _capStartUsec = Time.GetTicksUsec();
                _capStartFrames = -1;
            }
        }
    }

    public override void _Process(double delta)
    {
        _frames++;
        switch (_step)
        {
            case Step.PickerShot when _frames >= SettleFrames:
                _report["pickerStatusEmpty"] = _picker!.StatusText;
                _report["pickerCanAcceptEmpty"] = _picker.CanAccept;
                _flow.SaveShot(Path.Combine(_outDir, "boot-picker.png"));
                // A folder that exists but holds no GameData.
                _picker.SetPath(_flow.SavesRoot);
                Next(Step.InvalidShot);
                break;
            case Step.InvalidShot when _frames >= SettleFrames:
                _report["invalidCode"] = _picker!.Validation.Code.ToString();
                _report["pickerStatusInvalid"] = _picker.StatusText;
                _report["pickerCanAcceptInvalid"] = _picker.CanAccept;
                _flow.SaveShot(Path.Combine(_outDir, "boot-picker-invalid.png"));
                _picker.SetPath(_pickInstall);
                Next(Step.ValidShot);
                break;
            case Step.ValidShot when _frames >= SettleFrames:
                _report["validCode"] = _picker!.Validation.Code.ToString();
                _report["pickerStatusValid"] = _picker.StatusText;
                _report["pickerCanAcceptValid"] = _picker.CanAccept;
                _flow.SaveShot(Path.Combine(_outDir, "boot-picker-valid.png"));
                // Confirm routes to the menu at once, which tells the check (OnScreen) to count frames for it.
                _step = Step.WaitScreen;
                _picker.Confirm();
                var remembered = ContentRootSettingsStore.Load(_flow.SettingsPath).InstallPath;
                _report["rememberedInstall"] = remembered;
                _report["rememberedMatchesPick"] = remembered is not null
                    && string.Equals(Path.GetFullPath(remembered), Path.GetFullPath(_pickInstall), StringComparison.OrdinalIgnoreCase);
                break;
            case Step.MenuShot when _frames >= SettleFrames && (!_capCheck || _menuMeasured()):
                _report["continueText"] = _menu!.ContinueText;
                _report["canContinue"] = _menu.CanContinue;
                _flow.SaveShot(Path.Combine(_outDir, "boot-menu.png"));
                _menu.OpenLoad();
                Next(Step.LoadShot);
                break;
            case Step.LoadShot when _frames >= SettleFrames:
                OnLoadPage();
                break;
            case Step.PointsShot when _frames >= SettleFrames:
                OnPointsPage();
                break;
            case Step.DeleteConfirmShot when _frames >= SettleFrames:
                OnDeleteConfirm();
                break;
            case Step.DeleteDone when _frames >= SettleFrames:
                OnDeleteDone();
                break;
            case Step.OverwriteConfirmShot when _frames >= SettleFrames:
                OnOverwriteConfirm();
                break;
            case Step.FlightWait:
                FlightTick(delta);
                break;
        }
    }

    private void OnLoadPage()
    {
        var menu = _menu!;
        _report["listedGames"] = menu.ListedGames.ToArray();
        // The seeded game that has save points, or the game the load names.
        menu.SelectGame(_bootLoad is null ? SeedWithPoints : _bootLoad.Split('/')[0]);
        Next(Step.PointsShot);
    }

    private void OnPointsPage()
    {
        var menu = _menu!;
        _report["listedSavePoints"] = menu.ListedSavePoints.ToArray();
        if (_bootLoad is null)
        {
            _report["seededGamesPresent"] = _seeded && menu.ListedGames.Count == 3 && menu.ListedGames[0] == SeedOtherName && menu.ListedGames[1] == SeedEmptyName
                && menu.ListedGames[2] == SeedWithPointsName;
            _report["seededPointsPresent"] = menu.ListedSavePoints.Count == 3 && menu.ListedSavePoints.Contains(SeedPointA) && menu.ListedSavePoints.Contains(SeedPointB)
                && menu.ListedSavePoints.Contains(GameFolder.PersistentName);
        }
        _flow.SaveShot(Path.Combine(_outDir, "boot-load.png"));
        if (_bootLoad is null)
        {
            // Plan 310: delete the empty seeded game through its confirm page.
            menu.RequestDeleteGame(SeedEmptySlug);
            Next(Step.DeleteConfirmShot);
            return;
        }
        var parts = _bootLoad.Split('/');
        menu.Load(parts[0], parts[1]);
        Next(Step.FlightWait);
    }

    private GameFolder Disk => new(_flow.SavesRoot);

    private string[] SlugsOnDisk() => Disk.EnumerateGames().Select(g => g.Slug).OrderBy(s => s, StringComparer.Ordinal).ToArray();

    /// <summary>The delete confirm page is up: its question is read, Cancel keeps the game, then Delete removes only that game.</summary>
    private void OnDeleteConfirm()
    {
        var menu = _menu!;
        _report["deletePrompt"] = menu.PendingConfirmation;
        _report["deleteButton"] = menu.PendingConfirmationButton;
        _flow.SaveShot(Path.Combine(_outDir, "boot-delete-confirm.png"));
        menu.CancelPending();
        _report["deleteCancelKeptAllGames"] = SlugsOnDisk().SequenceEqual(new[] { SeedWithPoints, SeedEmptySlug, SeedOtherSlug }.OrderBy(s => s, StringComparer.Ordinal));
        _report["deleteCancelClosedPrompt"] = menu.PendingConfirmation is null;
        menu.RequestDeleteGame(SeedEmptySlug);
        menu.ConfirmPending();
        Next(Step.DeleteDone);
    }

    /// <summary>Delete is done: only the chosen game is gone, the others untouched, the list refreshed; then a new game is named like an existing one.</summary>
    private void OnDeleteDone()
    {
        var menu = _menu!;
        var disk = Disk;
        _report["gamesAfterDelete"] = SlugsOnDisk();
        _report["listedGamesAfterDelete"] = menu.ListedGames.ToArray();
        _report["deletedGameFolderGone"] = !Directory.Exists(disk.GameDirectoryPath(SeedEmptySlug));
        _report["deleteKeptOtherGames"] = disk.TryGetGame(SeedWithPoints) is not null && disk.TryGetGame(SeedOtherSlug) is not null
            && disk.ListSavePoints(SeedWithPoints).Count == 3;
        _report["deleteMessage"] = menu.MessageText;
        _flow.SaveShot(Path.Combine(_outDir, "boot-deleted.png"));
        menu.OpenNewGame();
        menu.CreateGame(SeedWithPointsName.ToUpperInvariant());
        Next(Step.OverwriteConfirmShot);
    }

    /// <summary>The overwrite confirm page is up (nothing created or deleted yet): Cancel keeps everything, then Overwrite replaces only that game and enters the hub.</summary>
    private void OnOverwriteConfirm()
    {
        var menu = _menu!;
        var disk = Disk;
        _report["overwritePrompt"] = menu.PendingConfirmation;
        _report["overwriteButton"] = menu.PendingConfirmationButton;
        _report["overwriteAskedBeforeTouching"] = disk.ListSavePoints(SeedWithPoints).Count == 3 && SlugsOnDisk().Length == 2;
        _flow.SaveShot(Path.Combine(_outDir, "boot-overwrite-confirm.png"));
        menu.CancelPending();
        _report["overwriteCancelKeptGame"] = disk.ListSavePoints(SeedWithPoints).Count == 3 && menu.PendingConfirmation is null;
        menu.CreateGame(SeedWithPointsName);
        menu.ConfirmPending();
        Next(Step.FlightWait);
    }

    private void Next(Step step)
    {
        _step = step;
        _frames = 0;
    }

    private const string SeedEmptySlug = "beta-base";
    private const string SeedOtherName = "Gamma Outpost";
    private const string SeedOtherSlug = "gamma-outpost";
    private const string SeedWithPoints = "alpha-station";
    private const string SeedWithPointsName = "Alpha Station";
    private const string SeedEmptyName = "Beta Base";
    private const string SeedPointA = "launch-pad";
    private const string SeedPointB = "orbit-1";

    private void Seed(GameFolder folder)
    {
        var slug = folder.CreateGame(SeedWithPointsName);
        // Plan 1741: the persistent save is the oldest; the two named points are newer, so Continue must pick the persistent one.
        folder.WriteSavePoint(slug, GameFolder.PersistentName, "", new GameSave(60.0, 0, "Flight"));
        folder.WriteSavePoint(slug, SeedPointA, "", new GameSave(120.0, 1, "Flight"));
        folder.WriteSavePoint(slug, SeedPointB, "", new GameSave(5400.0, 2, "Flight"));
        folder.CreateGame(SeedEmptyName);
        folder.CreateGame(SeedOtherName);
        _seeded = true;
    }

    private void FlightTick(double delta)
    {
        _flightSeconds += delta;
        var flight = _flow.Flight;
        if (flight?.Session is not { } session || _frames < FlightFrames)
        {
            if (_flightSeconds > FlightTimeoutSeconds)
            {
                _report["error"] = "the flight did not come up in time";
                Finish(true);
            }
            return;
        }
        var now = QuickSaveExpectation.Capture(session);
        _report["flightUt"] = now.UniversalTime;
        _report["flightVessels"] = now.VesselCount;
        _report["flightPosition"] = now.VesselCount > 0 ? new[] { now.X, now.Y, now.Z } : null;
        if (flight.Restored is { } restored)
        {
            _report["restoredUt"] = restored.UniversalTime;
            _report["restoredVessels"] = restored.VesselCount;
            _report["restoredPosition"] = restored.VesselCount > 0 ? new[] { restored.X, restored.Y, restored.Z } : null;
        }
        _report["enteredVia"] = _bootLoad is null ? "new game over an existing name (overwrite confirmed)" : "load " + _bootLoad;
        // Plan 273: a new game starts at the space-centre hub (no vessel); a loaded save with a vessel is a flight.
        _report["enteredHub"] = flight.HubActive;
        _report["gamesOnDisk"] = new GameFolder(_flow.SavesRoot).EnumerateGames().Select(g => g.Info.Name).ToArray();
        if (_bootLoad is null)
        {
            var disk = Disk;
            _report["overwrittenGameIsNew"] = disk.TryGetGame(SeedWithPoints) is not null && disk.ListSavePoints(SeedWithPoints).Select(p => p.Name).SequenceEqual(new[] { GameFolder.PersistentName });  // plan 328: only the save the hub entry wrote
            _report["overwriteKeptOtherGame"] = disk.TryGetGame(SeedOtherSlug) is not null;
            _report["gamesAfterOverwrite"] = SlugsOnDisk();
        }
        _flow.SaveShot(Path.Combine(_outDir, "boot-flight.png"));
        if (_capCheck)
        {
            _report["hubMaxFps"] = FrameCap.TargetFps;
            _report["hubUncapped"] = FrameCap.TargetFps == 0;
        }
        Finish(_bootLoad is null ? !(flight.HubActive && now.VesselCount == 0) : now.VesselCount < 1 && !flight.HubActive);
    }

    private bool _menuMeasured()
    {
        var seconds = (Time.GetTicksUsec() - _capStartUsec) / 1e6;
        if (_capStartFrames < 0)
        {
            // Start-up frames (the menu building, the settings write) are not the menu's rate: count from one second in.
            if (seconds < 1.0)
                return false;
            _capStartUsec = Time.GetTicksUsec();
            _capStartFrames = (int)Engine.GetProcessFrames();
            return false;
        }
        if (seconds < CapMeasureSeconds)
            return false;
        var fps = ((int)Engine.GetProcessFrames() - _capStartFrames) / seconds;
        _report["menuFps"] = Math.Round(fps, 1);
        _report["menuMaxFps"] = FrameCap.TargetFps;
        _report["menuFpsNearCap"] = FrameCap.TargetFps == FrameCapRulesCap && fps > FrameCapRulesCap * 0.9 && fps < FrameCapRulesCap * 1.05;
        // Plan 2218: what the run is held to. The cap is the one set and the menu does not run over it; a loaded machine running under the cap fails nothing
        // ("menuFpsNearCap" is reported only).
        _report["menuCapHeld"] = FrameCap.TargetFps == FrameCapRulesCap && fps < FrameCapRulesCap * 1.05;
        return true;
    }

    private const int FrameCapRulesCap = Periapsis.Data.Settings.FrameCapRules.StaticScreenFps;

    private void Finish(bool failed)
    {
        _failed = failed || !Passed();
        _report["passed"] = !_failed;
        File.WriteAllText(Path.Combine(_outDir, "harness-boot.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] boot scenario {(_failed ? "FAILED" : "passed")}: {_outDir}");
        _step = Step.Finished;
        _flow.GetTree().Quit(_failed ? 1 : 0);
    }

    private bool Passed()
    {
        bool B(string key) => _report.TryGetValue(key, out var v) && v is true;
        if (!B("pickerShownFirst") || B("installRememberedAtStart") || B("pickerCanAcceptEmpty") || B("pickerCanAcceptInvalid") || !B("pickerCanAcceptValid") || !B("rememberedMatchesPick"))
            return false;
        if (!Equals(_report.GetValueOrDefault("invalidCode"), InstallValidationCode.MissingGameData.ToString()))
            return false;
        if (_capCheck && (!B("menuCapHeld") || (_report.ContainsKey("hubUncapped") && !B("hubUncapped"))))
            return false;
        if (_bootLoad is not null)
            return true;
        // Plan 310: delete and overwrite each ask first, act only on the confirm, and touch only the chosen game.
        var deleteOk = (_report.GetValueOrDefault("deleteButton") as string) == "Delete" && ((_report.GetValueOrDefault("deletePrompt") as string)?.Contains(SeedEmptyName, StringComparison.Ordinal) ?? false)
            && B("deleteCancelKeptAllGames") && B("deleteCancelClosedPrompt") && B("deletedGameFolderGone") && B("deleteKeptOtherGames")
            && _report.GetValueOrDefault("listedGamesAfterDelete") is string[] listed && listed.SequenceEqual(new[] { SeedOtherName, SeedWithPointsName });
        var overwriteOk = (_report.GetValueOrDefault("overwriteButton") as string) == "Overwrite" && B("overwriteAskedBeforeTouching") && B("overwriteCancelKeptGame")
            && B("overwrittenGameIsNew") && B("overwriteKeptOtherGame");
        // Plan 1741: Continue names the persistent save, not the newer named points of the same game.
        var continueIsPersistent = (_report.GetValueOrDefault("continueText") as string)?.Contains(GameFolder.PersistentName, StringComparison.Ordinal) ?? false;
        return B("seededGamesPresent") && B("seededPointsPresent") && B("canContinue") && continueIsPersistent && deleteOk && overwriteOk;
    }
}
