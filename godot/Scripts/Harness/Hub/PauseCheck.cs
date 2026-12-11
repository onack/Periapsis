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
using Periapsis.Data.Scene;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>pause</c> scenario (plan 324): the pause menu's reverts, its save prompts and its Main menu, played through the buttons a player presses. A new game is made in the start menu;
/// the Kerbal X is launched from the assembly building's editor; its launch file and the editor's autosave are then overwritten (the revert must not read them); the pause menu's
/// "Revert to launch" puts the craft on the pad again (same parts, the clock back at the launch UT); F5 and F9 save and reload the flight, and "Revert to VAB" opens the editor with the same
/// craft; launched again, the Quit prompt is cancelled, answered "Quit without saving" (the save file's time and bytes do not change) and answered "Save and quit" (the save is written);
/// the Aeris 4A is launched from the hangar and reverted to its runway launch ("Revert to SPH" is its other entry); a save with the revert record cut out (what a save written before
/// plan 324 looks like) loads with both revert entries hidden; and the Main menu with "Save and go to the main menu" lands on the start menu. Quit is counted, not performed.
/// Writes <c>harness-pause.json</c> and <c>pause-flight.png</c>, <c>pause-reverted-launch.png</c>, <c>pause-reverted-vab.png</c>, <c>pause-quit-prompt.png</c>, <c>pause-sph-flight.png</c>,
/// <c>pause-pre324.png</c>, <c>pause-main-menu.png</c>, <c>pause-revert-locked.png</c> (plan 2300: the reverts greyed out after going on EVA). Arguments as <c>hub</c>: <c>-install</c>, <c>-saves</c> and <c>-content-settings</c> are required (never the player's own), <c>-out</c>.
/// </summary>
public sealed partial class PauseCheck : Node, IBootFlowCheck
{
    public const string Scenario = "pause";

    private const string GameName = "Pause harness game";
    private const double Timeout = 1500.0;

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
    private bool _done;
    private bool _stepStarted;

    // The numbers the steps carry from one to the next.
    private string _slug = "";
    private GameFolder _folder = null!;
    private Boot? _oldFlight;
    private int _vabEntries;
    private int _launchParts;
    private double _launchUt;
    private string _launchText = "";
    private int _hudFailuresBefore;
    private int _quits;
    private int _quitsBeforeMainMenu;
    private string PersistentPath => Path.Combine(_folder.GameDirectoryPath(_slug), "persistent.sfs");
    private string EditorDirectory => _folder.EditorPath(_slug);

    private Boot Flight => _flow.Flight!;

    public static PauseCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError("-harness pause needs -install <dir>, -saves <dir> and -content-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new PauseCheck { _flow = flow, _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir() };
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
            GD.PushError($"[Periapsis.Godot] pause scenario step {_index} failed: {ex}");
            Fail($"step {_index} threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---- step helpers ------------------------------------------------------------------------------------------------------------

    /// <summary>A step that runs once, on its first frame.</summary>
    private void Do(Action action) => _steps.Add(() =>
    {
        action();
        return true;
    });

    /// <summary>A step that runs <paramref name="action"/> once and then waits <paramref name="frames"/> frames.</summary>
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

    private void PressEscape()
    {
        FlowCheckInput.Key(Key.Escape, true);
        FlowCheckInput.Key(Key.Escape, false);
    }

    private static void Press(BaseButton? button) => button?.EmitSignal(BaseButton.SignalName.Pressed);

    private string InstallCraft(string folder, string name) => Path.Combine(_flow.InstallRoot, "Ships", folder, name + ".craft");

    /// <summary>A flight that is not the one before, with a vessel in it and out of the hub (after a quickload or a start from the flow).</summary>
    private bool NewFlightReady() =>
        _flow.Flight is { } f && !ReferenceEquals(f, _oldFlight) && f.Session is { VesselCount: > 0 } && !f.HubActive && f.Vessel is not null && _stepSeconds > 2.0;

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

        // A. Launch the Kerbal X from the assembly building's editor.
        DoThenWait(() => OpenEditorAndLoad(CraftFacility.Vab, InstallCraft("VAB", "Kerbal X")), 2);
        WaitUntil(() => Flight.ActiveEditor?.InteriorReady == true, 120, "the assembly building interior");
        DoThenWait(() =>
        {
            _vabEntries = Flight.ActiveEditor!.Draft.Entries.Count;
            _report["vabDraftParts"] = _vabEntries;
            // Plan 393: the craft is given a flag, named and saved before it is launched; a revert to the VAB must bring all of it back.
            var editor = Flight.ActiveEditor;
            editor.SetCraftFlag("Squad/Flags/kerbal2");
            editor.TopBar.NameField!.Text = Plan393Name;
            _savedPath393 = editor.Save(Plan393Name);
            _flag393 = editor.CraftFlag;
            _stages393 = editor.Draft.Entries.Select(e => e.Stage).ToArray();
            // A fixed panel's saved deploy state (Kerbal X has two) is read from a stock file and never written back, the part cannot fold: not the revert's doing, so deploy is masked out of the comparison.
            _settingsList393 = editor.Draft.Entries.Select(e => (e.LaunchSettings ?? default) with { Deploy = Periapsis.Sim.Craft.PartLaunchSettings.DeployChoice.Unset }).Select(x => (Periapsis.Sim.Craft.PartLaunchSettings?)x).ToArray();
            _settings393 = _settingsList393.Count(x => x is { IsEmpty: false });
            _report["plan393Saved"] = _savedPath393;
            editor.Launch();
        }, 2);
        WaitUntil(() => Flight is { HubActive: false, Session.VesselCount: 1 }, 60, "the launch from the editor");
        WaitSeconds(4.0);
        Do(CheckLaunchRecord);
        Do(CorruptLaunchFiles);
        WaitSeconds(3.0);

        // Plan 1599: Escape in the map view opens the pause menu over the map (it used to dim the map only), and Escape again closes it.
        DoThenWait(() => Flight.MapViewNode!.SetShown(true), 4);
        DoThenWait(PressEscape, 4);
        Do(CheckMapPause);
        Do(() => Shot("pause-map.png"));
        DoThenWait(PressEscape, 4);
        Do(() => Check(!Flight.Paused && Flight.MapViewNode!.Active, "Escape again must close the pause menu and leave the map open"));
        DoThenWait(() => Flight.MapViewNode!.SetShown(false), 3);
        // Plan 1599: a HUD part that throws on every frame (a node orbit the maths refused) must not stop Escape from opening and closing the pause menu.
        DoThenWait(() => { Flight.HudFaultName = "hud.snapshot"; _hudFailuresBefore = Flight.HudFailureCount; }, 4);
        DoThenWait(PressEscape, 4);
        Do(() =>
        {
            Check(Flight.Paused && Flight.OpenPauseMenuWindow is { } m && m.IsVisibleInTree(), "Escape must open the pause menu while a HUD part throws every frame");
            Check(Flight.HudFailureCount > _hudFailuresBefore, "the injected HUD fault must have been caught by the guard");
            _report["hudFailures"] = Flight.HudFailureCount - _hudFailuresBefore;
        });
        DoThenWait(PressEscape, 4);
        Do(() =>
        {
            Check(!Flight.Paused, "Escape again must close the pause menu while a HUD part throws");
            Flight.HudFaultName = null;
        });

        // B. Pause, Revert to launch.
        Do(() => _report["utBeforeRevert"] = Flight.Session!.UniversalTime);
        DoThenWait(PressEscape, 3);
        Do(CheckPauseWithReverts);
        Do(() => Shot("pause-flight.png"));
        // Plan 519: the revert asks first; Cancel leaves the flight as it was, then it is asked again and confirmed.
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.RevertToLaunchButton), 3);
        Do(() => Check(Flight.RevertConfirm is not null && Flight.RevertCount == 0, "Revert to launch must ask for confirmation before it acts"));
        Do(() => Shot("pause-revert-confirm.png"));
        DoThenWait(() => Press(Flight.RevertConfirm?.CancelButton), 3);
        Do(() => Check(Flight.RevertConfirm is null && Flight.RevertCount == 0 && Flight.Paused, "cancelling the revert question must change nothing"));
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.RevertToLaunchButton), 3);
        DoThenWait(() => Press(Flight.RevertConfirm?.ConfirmButton), 4);
        Do(CheckRevertedLaunchEarly);
        WaitSeconds(3.0);
        Do(CheckRevertedLaunch);
        Do(() => Shot("pause-reverted-launch.png"));

        // C. F5, F9: the record is in the save and in the flight loaded from it.
        DoThenWait(() => FlowCheckInput.Key(Key.F5, true), 2);
        DoThenWait(() => FlowCheckInput.Key(Key.F5, false), 3);
        Do(CheckQuicksave);
        // Plan 1160 made a loaded flight forget its revert, so the F9 reload that used to sit here (and its record check) is gone; the quickload is covered by the load cases below.

        // D. Revert to VAB from the flight: the editor opens with the same craft.
        DoThenWait(PressEscape, 3);
        Do(CheckPauseWithReverts);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.RevertToEditorButton), 3);
        DoThenWait(() => Press(Flight.RevertConfirm?.ConfirmButton), 4);
        WaitUntil(() => Flight is { HubActive: true, ActiveEditor.InteriorReady: true }, 60, "the editor after the revert");
        WaitSeconds(1.0);
        Do(CheckRevertedToVab);
        Do(() => Shot("pause-reverted-vab.png"));

        // E. Launch again; the Quit prompt: cancel, without saving, with saving.
        DoThenWait(() => Flight.ActiveEditor!.Launch(), 2);
        WaitUntil(() => Flight is { HubActive: false, Session.VesselCount: 1 }, 60, "the second launch");
        WaitSeconds(3.0);
        // I2 (plan 2300). A fresh launch offers both reverts enabled; going on EVA greys them out (the pause menu shows them disabled, with the reason as the tooltip);
        // boarding the craft again keeps them greyed for the rest of the flight.
        DoThenWait(PressEscape, 3);
        Do(CheckRevertsOpenAfterLaunch);
        DoThenWait(PressEscape, 3);
        Do(() => _report["evaRefusal"] = Flight.Session!.GoEva(Flight.Session.PrimaryCrew.Values.SelectMany(n => n).First()));
        WaitSeconds(3.0);
        DoThenWait(PressEscape, 3);
        Do(CheckRevertsGreyedAfterEva);
        Do(() => Shot("pause-revert-locked.png"));
        DoThenWait(PressEscape, 3);
        Do(() => _report["boardRefusal"] = Flight.Session!.Board());
        WaitSeconds(3.0);
        DoThenWait(PressEscape, 3);
        Do(CheckRevertsStillGreyedAfterBoarding);
        DoThenWait(PressEscape, 3);
        DoThenWait(PressEscape, 3);
        Do(() => Flight.QuitAction = () => _quits++);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.QuitButton), 3);
        Do(CheckQuitPrompt);
        Do(() => Shot("pause-quit-prompt.png"));
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.CancelButton), 3);
        Do(CheckCancelled);
        DoThenWait(StampPersistent, 2);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.QuitButton), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.DiscardButton), 3);
        Do(CheckQuitWithoutSaving);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.QuitButton), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SaveButton), 3);
        Do(CheckQuitWithSaving);

        // E2 (plan 532). Save as: the arrow beside Save opens a name box; the name is written as its own save point; a name already used asks before it is overwritten.
        Do(() => Check(Flight.OpenPauseMenuWindow?.SaveAsButton is not null, "the pause menu must have a full-width 'Save as…' entry right below Save"));
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SaveAsButton), 3);
        Do(() =>
        {
            Check(Flight.SaveAsWindow is not null, "the Save as… entry must open the Save as box");
            TypeSaveAs(NamedTyped);
            Check(Flight.SaveAsWindow?.PreviewText == "Written as " + NamedClean + ".sfs", $"the box must show the cleaned name, shows '{Flight.SaveAsWindow?.PreviewText}'");
            _report["saveAsPreview"] = Flight.SaveAsWindow?.PreviewText;
        });
        Do(() => Shot("pause-save-as.png"));
        DoThenWait(() => Press(Flight.SaveAsWindow?.SaveButton), 3);
        Do(() =>
        {
            var path = Path.Combine(_folder.GameDirectoryPath(_slug), NamedClean + ".sfs");
            _report["namedSaveFile"] = path;
            _report["namedSaveExists"] = File.Exists(path);
            Check(File.Exists(path), $"Save as must write {path}");
            Check(Flight.SaveAsWindow is null && Flight.Paused, "after Save as the box closes and the pause menu stays");
            Check(_folder.ListSavePoints(_slug).Any(p => p.Name == NamedClean), "the named save must be listed with the game's save points");
            _namedUt = Flight.Session!.UniversalTime;
            File.SetLastWriteTimeUtc(path, _stampTime);
        });
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SaveAsButton), 3);
        Do(() => TypeSaveAs(NamedTyped));
        DoThenWait(() => Press(Flight.SaveAsWindow?.SaveButton), 3);
        Do(() =>
        {
            Check(Flight.SaveAsOverwriteConfirm is not null, "a name already saved must ask before it is overwritten");
            Check(File.GetLastWriteTimeUtc(Path.Combine(_folder.GameDirectoryPath(_slug), NamedClean + ".sfs")) == _stampTime, "asking must not touch the file");
            _report["overwriteAsked"] = Flight.SaveAsOverwriteConfirm?.Message;
        });
        Do(() => Shot("pause-save-as-overwrite.png"));
        DoThenWait(() => Press(Flight.SaveAsOverwriteConfirm?.CancelButton), 3);
        Do(() => Check(Flight.SaveAsOverwriteConfirm is null && Flight.SaveAsWindow is not null
            && File.GetLastWriteTimeUtc(Path.Combine(_folder.GameDirectoryPath(_slug), NamedClean + ".sfs")) == _stampTime, "cancelling the overwrite must leave the file and the box"));
        DoThenWait(() => Press(Flight.SaveAsWindow?.SaveButton), 3);
        DoThenWait(() => Press(Flight.SaveAsOverwriteConfirm?.ConfirmButton), 3);
        Do(() =>
        {
            var changed = File.GetLastWriteTimeUtc(Path.Combine(_folder.GameDirectoryPath(_slug), NamedClean + ".sfs")) != _stampTime;
            _report["overwritten"] = changed;
            Check(changed && Flight.SaveAsWindow is null && Flight.SaveAsOverwriteConfirm is null, "confirming must overwrite the file and close the box");
        });
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SaveAsButton), 3);
        Do(() => TypeSaveAs("quicksave"));
        DoThenWait(() => Press(Flight.SaveAsWindow?.SaveButton), 3);
        Do(() =>
        {
            Check(Flight.SaveAsWindow is not null, "a name the game uses itself must keep the box open");
            DoCancelSaveAs();
        });
        WaitSeconds(0.5);

        // F. The Aeris 4A from the hangar: the site and the second building's label.
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SpaceCentreButton), 6);
        WaitUntil(() => Flight is { HubActive: true }, 30, "the hub");
        // The space centre keeps the Kerbal X (plan 273), so a second launch would make two vessels: this scenario flies one at a time, so the kept one is ended first.
        Do(() => Check(Flight.Session!.VesselCount == 0 || Flight.Session.RemoveVessel(0, VesselRemoval.Terminate) is null, "the kept Kerbal X must be removable before the hangar launch"));
        DoThenWait(() => OpenEditorAndLoad(CraftFacility.Sph, InstallCraft("SPH", "Aeris 4A")), 2);
        WaitUntil(() => Flight.ActiveEditor?.InteriorReady == true, 120, "the hangar interior");
        DoThenWait(() => Flight.ActiveEditor!.Launch(), 2);
        WaitUntil(() => Flight is { HubActive: false, Session.VesselCount: 1 }, 60, "the hangar launch");
        WaitSeconds(4.0);
        DoThenWait(PressEscape, 3);
        Do(CheckSphPause);
        Do(() => Shot("pause-sph-flight.png"));
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.RevertToLaunchButton), 3);
        DoThenWait(() => Press(Flight.RevertConfirm?.ConfirmButton), 4);
        WaitSeconds(4.0);
        Do(CheckRevertedRunway);

        // G. A save written before plan 324 (the record cut out) hides both reverts.
        Do(WriteOldSave);

        // I (plan 363). Recover vessel: the Aeris 4A sits at rest on the runway of the home body, so the pause menu offers it; the confirm is cancelled once, then answered; the crew
        // return to the roster, the game is autosaved and the space centre is shown with no vessel.
        DoThenWait(PressEscape, 3);
        Do(CheckRecoverOffered);
        Do(() => Shot("pause-recover.png"));
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.RecoverButton), 3);
        Do(CheckRecoverConfirm);
        DoThenWait(() => Press(Flight.RecoverConfirm?.CancelButton), 3);
        Do(() => Check(Flight.RecoverConfirm is null && Flight.Session!.VesselCount == 1 && Flight.Paused, "cancelling the recover confirm must leave the vessel and the pause menu"));
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.RecoverButton), 3);
        Do(StampPersistent);
        DoThenWait(() => Press(Flight.RecoverConfirm?.ConfirmButton), 4);
        WaitUntil(() => Flight is { HubActive: true }, 30, "the space centre after the recover");
        Do(CheckRecovered);
        Do(() => _oldFlight = Flight);
        Do(() => _flow.StartFlight(new BootRequest(_flow.InstallRoot, _flow.SavesRoot, _slug, "pre324", null)));
        WaitUntil(NewFlightReady, 120, "the pre-324 save");
        WaitSeconds(2.0);
        DoThenWait(PressEscape, 3);
        Do(CheckPre324);
        Do(() => Shot("pause-pre324.png"));

        // H. Main menu with "Save and go to the main menu".
        Do(() => Flight.QuitAction = () => _quits++);
        Do(() => _quitsBeforeMainMenu = _quits);
        DoThenWait(StampPersistent, 2);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.MainMenuButton), 3);
        Do(() => _report["mainMenuPrompt"] = Flight.OpenPauseMenuWindow?.PromptText);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SaveButton), 3);
        WaitUntil(() => _flow.Flight is null && _flow.Screen is StartMenu, 30, "the start menu");
        WaitSeconds(1.0);
        Do(CheckMainMenu);
        Do(() => Shot("pause-main-menu.png"));

        // J (plan 532). The named save is in the Load page's list for its game and loads.
        Do(() =>
        {
            _menu!.SelectGame(_slug);
            _report["listedSavePoints"] = _menu.ListedSavePoints.ToArray();
            Check(_menu.ListedSavePoints.Contains(NamedClean), $"the Load page must list the named save '{NamedClean}'");
            _oldFlight = null;
            _menu.Load(_slug, NamedClean);
        });
        WaitUntil(NewFlightReady, 120, "the named save to load");
        WaitSeconds(2.0);
        Do(() =>
        {
            _report["namedSaveLoadedUt"] = Flight.Session!.UniversalTime;
            Check(Flight.Session!.VesselCount >= 0 && Math.Abs(Flight.Session.UniversalTime - _namedUt) < 60.0, $"the named save must load at about UT {_namedUt:F1}, got {Flight.Session.UniversalTime:F1}");
            Shot("pause-named-loaded.png");
        });

        BuildLoadStage();
    }

    // ---- K (plan 850): the pause menu's Load page ----------------------------------------------------------------------------------

    private const double PoisonFunds = 999_999.0;
    private double _arrivalUt;
    private Boot? _flightBeforeCancel;
    private byte[] _careerBeforeCancel = Array.Empty<byte>();
    private string[] _pauseListed = Array.Empty<string>();
    private string CareerPath => Path.Combine(_folder.GameDirectoryPath(_slug), "career.json");

    private void SetFunds(double funds)
    {
        var career = _folder.ReadCareer(_slug);
        career.Funds = funds;
        Check(_folder.WriteCareer(_slug, career), "the harness must be able to write career.json");
    }

    private bool HubReady() =>
        _flow.Flight is { } f && !ReferenceEquals(f, _oldFlight) && f is { HubActive: true, TerrainSettled: true, Site.Done: true } && _stepSeconds > 2.0;

    /// <summary>
    /// Four autosaves (the oldest is dropped), a quicksave and a named save, each written with its own funds in career.json, the last autosave in the space centre. Then the Load page: its rows against
    /// the disk, each kind loaded (the scene it was saved in, the clock, the funds put back over a poisoned career.json), the Load / Cancel question, and a Continue that keeps the career.
    /// </summary>
    private void BuildLoadStage()
    {
        // The quickload permission: only the quicksave row follows it.
        Do(() => Flight.Session!.Difficulty.AllowQuickload = false);
        DoThenWait(PressEscape, 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.LoadButton), 3);
        Do(() =>
        {
            var menu = Flight.OpenPauseMenuWindow;
            var quick = menu?.LoadRow(GameFolder.QuicksaveName);
            var others = menu?.LoadListedPoints.Where(p => p != GameFolder.QuicksaveName).Select(p => menu.LoadRow(p)).ToList() ?? new List<Button?>();
            _report["loadQuickRowDisabledWhenOff"] = quick?.Disabled;
            _report["loadOtherRowsEnabledWhenOff"] = others.Count(b => b is { Disabled: false });
            Check(menu is { LoadPageShown: true } && quick is not null, "the Load entry must open the page with a quicksave row");
            Check(quick?.Disabled == true, "with quickload off the quicksave row must be disabled");
            Check(others.Count > 0 && others.All(b => b is { Disabled: false }), "with quickload off every other row stays enabled");
            Flight.Session!.Difficulty.AllowQuickload = true;
        });
        DoThenWait(PressEscape, 3);

        // Four autosaves (1000 is pushed out), then a quicksave and a named save.
        for (var n = 0; n < 3; n++)
        {
            var funds = 1000.0 + n;
            Do(() =>
            {
                SetFunds(funds);
                Check(Flight.Quick!.Autosave("pause load check"), "the autosave must write");
            });
            WaitSeconds(1.3);
        }
        Do(() =>
        {
            SetFunds(2000);
            Check(Flight.Quick!.Save(), "the quicksave must write");
            SetFunds(3000);
            Check(Flight.Quick.NamedSave(LoadNamedTyped).Saved, "the named save must write");
            SetFunds(1003);
        });
        WaitSeconds(1.3);
        Do(() => _oldFlight = Flight);
        DoThenWait(PressEscape, 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SpaceCentreButton), 6);
        WaitUntil(() => Flight is { HubActive: true }, 60, "the space centre for the load check");
        WaitSeconds(1.0);
        Do(() => _arrivalUt = Flight.Session!.UniversalTime);

        // The page lists what is on disk.
        DoThenWait(PressEscape, 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.LoadButton), 3);
        Do(CheckLoadListing);

        // Each kind, loaded from the pause menu over a poisoned career file.
        // Plan 1511: the autosaves (the persistent save included) enter the space centre whatever scene they were written in; a quicksave and a named save resume their flight.
        LoadCase(GameFolder.Autosave3Name, 1001, hub: true, fromHub: true);
        LoadCase(GameFolder.Autosave2Name, 1002, hub: true, fromHub: true);
        LoadCase(GameFolder.PersistentName, 1003, hub: true, fromHub: true);
        LoadCase(GameFolder.QuicksaveName, 2000, hub: false, fromHub: true);
        LoadCase(LoadNamedClean, 3000, hub: false, fromHub: false);

        // Cancel on the question changes nothing.
        WaitSeconds(2.5);
        Do(() =>
        {
            _flightBeforeCancel = Flight;
            _careerBeforeCancel = File.ReadAllBytes(CareerPath);
            _report["cancelUtBefore"] = Flight.Session!.UniversalTime;
        });
        DoThenWait(PressEscape, 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.LoadButton), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.LoadRow(GameFolder.QuicksaveName)), 3);
        Do(() =>
        {
            var menu = Flight.OpenPauseMenuWindow;
            _report["cancelPrompt"] = menu?.LoadPromptText;
            Check(menu?.LoadPromptText is not null && menu.LoadPromptText.Contains("Quicksave", StringComparison.Ordinal) && menu.LoadPromptText.Contains("lost", StringComparison.Ordinal), "a load with progress to lose must ask first");
            Check(menu is { SaveButton.Visible: false }, "the load question offers Load and Cancel only, no Save");
        });
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.CancelButton), 4);
        Do(() =>
        {
            var same = File.ReadAllBytes(CareerPath).AsSpan().SequenceEqual(_careerBeforeCancel);
            _report["cancelCareerUnchanged"] = same;
            Check(ReferenceEquals(Flight, _flightBeforeCancel) && Flight.Paused && !Flight.HubActive, "Cancel must leave the same flight, paused");
            Check(same, "Cancel must leave career.json byte for byte");
            Check(Flight.OpenPauseMenuWindow is { LoadPageShown: false, PromptShown: false }, "Cancel goes back to the pause menu entries");
        });

        // Continue keeps the current career files (no rewind); the start menu lists the same points.
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.MainMenuButton), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.DiscardButton), 3);
        WaitUntil(() => _flow.Flight is null && _flow.Screen is StartMenu, 30, "the start menu for the Continue check");
        WaitSeconds(1.0);
        Do(() =>
        {
            SetFunds(PoisonFunds);
            _menu!.SelectGame(_slug);
            var disk = _folder.ListSavePoints(_slug).Select(p => p.Name).ToArray();
            _report["startMenuListed"] = _menu.ListedSavePoints.ToArray();
            Check(_menu.ListedSavePoints.SequenceEqual(disk), "the start menu must list the same points as the disk, newest first");
            Check(_menu.ListedSavePoints.SequenceEqual(_pauseListed), $"the start menu's list must equal the pause menu's ({_menu.ListedSavePoints.Count} of {_pauseListed.Length})");
            _oldFlight = null;
            _menu.Load(_slug, GameFolder.PersistentName);
        });
        WaitUntil(() => _flow.Flight is { HubActive: true, TerrainSettled: true, Site.Done: true }, 120, "the Continue load");
        WaitSeconds(1.0);
        Do(() =>
        {
            var funds = _folder.ReadCareer(_slug).Funds;
            _report["continueFunds"] = funds;
            Check(Math.Abs(funds - PoisonFunds) < 1e-6, $"Continue must keep the current career files (funds {PoisonFunds}), got {funds}");
        });
    }

    private const string LoadNamedTyped = "Load check";
    private const string LoadNamedClean = "Load check";

    private void CheckLoadListing()
    {
        var menu = Flight.OpenPauseMenuWindow;
        var disk = _folder.ListSavePoints(_slug);
        var names = disk.Select(p => p.Name).ToArray();
        _pauseListed = menu?.LoadListedPoints.ToArray() ?? Array.Empty<string>();
        _report["loadPageRows"] = _pauseListed;
        _report["loadPageRowsOfDisk"] = $"{_pauseListed.Length} of {names.Length}";
        var autosaves = names.Count(n => GameFolder.AutosaveNames.Contains(n));
        _report["autosavesOnDisk"] = autosaves;
        Check(menu is { LoadPageShown: true }, "the Load entry must open the Load page");
        Check(_pauseListed.SequenceEqual(names), $"the Load page must list every save point of the game, newest first ({_pauseListed.Length} of {names.Length})");
        Check(autosaves == 3, $"four autosaves must leave exactly three, found {autosaves}");
        var expectScene = new Dictionary<string, string>
        {
            [GameFolder.PersistentName] = "Autosave|Space Centre", [GameFolder.Autosave2Name] = "Autosave 2|Flight", [GameFolder.Autosave3Name] = "Autosave 3|Flight",
            [GameFolder.QuicksaveName] = "Quicksave|Flight", [LoadNamedClean] = LoadNamedClean + "|Flight",
        };
        var texts = new Dictionary<string, string?>();
        foreach (var (point, expect) in expectScene)
        {
            var text = menu?.LoadRow(point)?.Text;
            texts[point] = text;
            var parts = expect.Split('|');
            Check(text is not null && text.StartsWith(parts[0], StringComparison.Ordinal) && text.Contains(parts[1], StringComparison.Ordinal), $"the row of '{point}' must read '{parts[0]}' and its scene '{parts[1]}', reads '{text}'");
        }
        _report["loadRowTexts"] = texts;
        PressEscape();
    }

    /// <summary>Loads <paramref name="point"/> from the pause menu with career.json poisoned; the point's scene, clock and funds are read from the new flight.</summary>
    private void LoadCase(string point, double expectedFunds, bool hub, bool fromHub)
    {
        WaitSeconds(0.5);
        Do(() =>
        {
            _oldFlight = Flight;
            SetFunds(PoisonFunds);
        });
        DoThenWait(PressEscape, 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.LoadButton), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.LoadRow(point)), 3);
        Do(() =>
        {
            var menu = Flight.OpenPauseMenuWindow;
            var asked = menu?.LoadPromptText is not null;
            _report[$"load_{point}_asked"] = asked;
            // From a flight that ran on, progress would be lost and the question shows; from the frozen space centre nothing is lost.
            Check(asked == !fromHub, $"loading '{point}' from the {(fromHub ? "space centre" : "flight")} must {(fromHub ? "not " : "")}ask first");
            if (asked)
                Press(menu!.DiscardButton);
        });
        if (hub)
            WaitUntil(HubReady, 120, $"the space centre loaded from '{point}'");
        else
            WaitUntil(NewFlightReady, 120, $"the flight loaded from '{point}'");
        WaitSeconds(1.0);
        Do(() =>
        {
            var session = Flight.Session!;
            var meta = _folder.ListSavePoints(_slug).First(p => p.Name == point).Meta;
            var funds = _folder.ReadCareer(_slug).Funds;
            _arrivalUt = session.UniversalTime;
            _report[$"load_{point}"] = new Dictionary<string, object?> { ["hub"] = Flight.HubActive, ["ut"] = session.UniversalTime, ["pointUt"] = meta.UniversalTime, ["funds"] = funds, ["expectedFunds"] = expectedFunds };
            Check(Flight.HubActive == hub, $"'{point}' must load into the {(hub ? "space centre" : "flight")}");
            Check(session.UniversalTime >= meta.UniversalTime - 0.5 && session.UniversalTime < meta.UniversalTime + 30.0, $"'{point}' must load at its UT {meta.UniversalTime:F1}, got {session.UniversalTime:F1}");
            Check(Math.Abs(funds - expectedFunds) < 1e-6, $"loading '{point}' must put its career back (funds {expectedFunds}), got {funds}");
            Check(Math.Abs(funds - PoisonFunds) > 1.0, "the poisoned career file must have been replaced");
        });
    }

    private const string NamedTyped = "Before: the burn";
    private const string NamedClean = "Before_ the burn";
    private double _namedUt;

    private void TypeSaveAs(string text)
    {
        var field = Flight.SaveAsWindow!.NameField;
        field.Text = text;
        field.EmitSignal(LineEdit.SignalName.TextChanged, text);
    }

    private void DoCancelSaveAs() => Press(Flight.SaveAsWindow?.CancelButton);

    // ---- the steps' work ---------------------------------------------------------------------------------------------------------

    private void OpenEditorAndLoad(CraftFacility facility, string path)
    {
        var editor = Flight.OpenEditor(facility);
        Check(editor is not null, $"the {facility} editor must open");
        Check(editor?.LoadFile(path) == true, $"{Path.GetFileName(path)} must load into the {facility} editor");
    }

    private void CheckLaunchRecord()
    {
        var session = Flight.Session!;
        var record = session.Revert;
        _report["launchRecordPresent"] = record is not null;
        Check(record is not null, "a launch from the editor must leave a revert record");
        if (record is null)
            return;
        _launchUt = record.LaunchUt;
        _launchText = record.CraftText;
        _launchParts = session.World.Vessels[0].AssemblyParts?.Count ?? 0;
        _report["launchRecord"] = new Dictionary<string, object?>
        {
            ["craftName"] = record.CraftName, ["facility"] = record.Facility, ["site"] = record.Site, ["launchUt"] = record.LaunchUt,
            ["craftTextChars"] = record.CraftText.Length, ["crewManifest"] = record.CrewManifest?.Count, ["rosterBefore"] = record.RosterBefore?.Members.Count,
        };
        _report["launchParts"] = _launchParts;
        Check(record.Facility == "VAB" && record.Site == "Pad", $"the record must say VAB and Pad, got {record.Facility} and {record.Site}");
        Check(record.CraftText.Length > 100, "the record must hold the craft file");
        Check(session.IsLanded && session.PrimaryLaunchSite == "Pad", "the Kerbal X must stand on the pad");
    }

    /// <summary>The launch file and the building's autosave are overwritten: a revert that read either would not get the craft back.</summary>
    private void CorruptLaunchFiles()
    {
        File.WriteAllText(Path.Combine(EditorDirectory, "launch.craft"), "ship = Wrong\n");
        File.WriteAllText(Path.Combine(EditorDirectory, "autosave-VAB.craft"), "ship = Wrong\n");
        _report["launchFilesOverwritten"] = true;
    }

    /// <summary>Plan 2300: a fresh launch's pause menu offers both reverts, enabled.</summary>
    private void CheckRevertsOpenAfterLaunch()
    {
        var menu = Flight.OpenPauseMenuWindow;
        Check(menu?.RevertToLaunchButton is { Disabled: false }, "a fresh launch must offer Revert to launch enabled");
        Check(menu?.RevertToEditorButton is { Disabled: false }, "a fresh launch must offer the building's revert enabled");
        Check(!Flight.Session!.RevertLocked, "a fresh launch must not be locked");
        _report["revertsOpenAfterLaunch"] = new[] { menu?.RevertToLaunchButton?.Disabled, menu?.RevertToEditorButton?.Disabled };
    }

    /// <summary>Plan 2300: after going on EVA the pause menu's two reverts are greyed out, the reason is the tooltip, and the entries are still listed.</summary>
    private void CheckRevertsGreyedAfterEva()
    {
        var menu = Flight.OpenPauseMenuWindow;
        var reason = Flight.Session!.ActiveRevertRefusal();
        Check(Flight.Session.PrimaryKind == Periapsis.Sim.World.VesselKind.Eva, "going on EVA must make the person the controlled vessel");
        Check(Flight.Session.RevertLocked, "going on EVA must lock the revert");
        Check(menu?.RevertToLaunchButton is { Disabled: true, TooltipText: var tip } && tip == reason, "Revert to launch must be greyed out with the reason as its tooltip");
        Check(menu?.RevertToEditorButton is { Disabled: true } editor && editor.TooltipText == reason, "the building's revert must be greyed out with the reason as its tooltip");
        _report["revertsGreyedAfterEva"] = new { launch = menu?.RevertToLaunchButton?.Disabled, editor = menu?.RevertToEditorButton?.Disabled, tooltip = menu?.RevertToLaunchButton?.TooltipText };
    }

    /// <summary>Plan 2300: boarding the craft again does not release the lock: the reverts stay greyed out for the rest of the flight.</summary>
    private void CheckRevertsStillGreyedAfterBoarding()
    {
        var menu = Flight.OpenPauseMenuWindow;
        Check(Flight.Session!.RevertLocked, "boarding again must not release the revert lock");
        Check(menu?.RevertToLaunchButton is { Disabled: true }, "Revert to launch must still be greyed out after boarding");
        Check(menu?.RevertToEditorButton is { Disabled: true }, "the building's revert must still be greyed out after boarding");
        _report["revertsGreyedAfterBoarding"] = new { launch = menu?.RevertToLaunchButton?.Disabled, editor = menu?.RevertToEditorButton?.Disabled };
    }

    private void CheckPauseWithReverts()
    {
        var menu = Flight.OpenPauseMenuWindow;
        Check(Flight.Paused && menu is not null, "Escape must open the pause menu");
        Check(menu?.RevertToLaunchButton is not null && menu.RevertToLaunchButton.Text == "Revert to launch", "the pause menu must have Revert to launch");
        Check(menu?.RevertToEditorButton is { Text: "Revert to VAB" }, $"the pause menu must have Revert to VAB, got '{menu?.RevertToEditorButton?.Text}'");
        Check(menu?.MainMenuButton is not null, "the pause menu must have Main menu in a boot flow run");
        _report["pauseButtons"] = new[] { menu?.RevertToLaunchButton?.Text, menu?.RevertToEditorButton?.Text, menu?.MainMenuButton?.Text, menu?.QuitButton.Text };
    }

    /// <summary>Plan 1599: the pause menu is open over the open map, shown, with its buttons, on a layer above every other canvas layer of the flight.</summary>
    private void CheckMapPause()
    {
        var menu = Flight.OpenPauseMenuWindow;
        Check(Flight.MapViewNode!.Active, "the map must be open for the map pause check");
        Check(Flight.Paused && menu is not null, "Escape in the map view must open the pause menu");
        var visible = menu is not null && menu.IsVisibleInTree() && menu.QuitButton.IsVisibleInTree();
        Check(visible, "the pause menu must be visible over the map");
        var layer = menu?.GetParent() as CanvasLayer;
        var top = true;
        foreach (var other in Flight.GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>())
        {
            if (other.Visible && !ReferenceEquals(other, layer) && layer is not null && other.Layer >= layer.Layer && other.Layer < 40)
                top = false;
        }
        Check(layer is not null && top, "the pause menu's canvas layer must be above every other visible layer (debug layer excepted)");
        _report["mapPause"] = new { open = menu is not null, visible, layer = layer?.Layer, mapActive = Flight.MapViewNode.Active };
    }

    private void CheckRevertedLaunchEarly()
    {
        var session = Flight.Session!;
        var utBefore = (double)_report["utBeforeRevert"]!;
        _report["utAfterRevertFewFrames"] = session.UniversalTime;
        Check(utBefore > _launchUt + 1.0, $"the flight must have run before the revert (UT {utBefore:F1}, launch UT {_launchUt:F1})");
        Check(session.UniversalTime >= _launchUt - 1e-6 && session.UniversalTime < _launchUt + 1.5, $"the clock must be back at the launch UT {_launchUt:F2}, got {session.UniversalTime:F2}");
        Check(!Flight.Paused, "the revert must close the pause menu");
    }

    private void CheckRevertedLaunch()
    {
        var session = Flight.Session!;
        var parts = session.World.Vessels[0].AssemblyParts?.Count ?? 0;
        _report["revertedParts"] = parts;
        _report["revertedLanded"] = session.IsLanded;
        _report["revertedSite"] = session.PrimaryLaunchSite;
        _report["revertCount"] = Flight.RevertCount;
        Check(session.VesselCount == 1, $"the revert must leave one vessel, got {session.VesselCount}");
        Check(parts == _launchParts && parts > 0, $"the reverted craft must have the launched parts ({_launchParts}), got {parts}");
        Check(session.IsLanded && session.PrimaryLaunchSite == "Pad", "the reverted craft must stand on the pad");
        Check(Flight.RevertCount == 1, "the revert must be counted");
        Check(session.Revert is { } r && r.CraftText == _launchText && Math.Abs(r.LaunchUt - _launchUt) < 1e-6, "the record must be the same after a revert to launch");
        var file = Path.Combine(EditorDirectory, "revert.craft");
        Check(File.Exists(file) && File.ReadAllText(file) == _launchText, "revert.craft must hold the craft as launched");
        _report["utAfterRevertSettled"] = session.UniversalTime;
    }

    private void CheckQuicksave()
    {
        var text = _folder.ReadSavePointSfs(_slug, GameFolder.QuicksaveName) ?? "";
        _report["quicksaveHasRevertNode"] = text.Contains("PERIAPSIS_REVERT", StringComparison.Ordinal);
        Check(text.Contains("PERIAPSIS_REVERT", StringComparison.Ordinal), "the quicksave must hold the revert record");
    }

    private const string Plan393Name = "Plan393 Craft";
    private string? _savedPath393;
    private string? _flag393;
    private int?[] _stages393 = Array.Empty<int?>();
    private int _settings393;
    private Periapsis.Sim.Craft.PartLaunchSettings?[] _settingsList393 = Array.Empty<Periapsis.Sim.Craft.PartLaunchSettings?>();

    private void CheckRevertedToVab()
    {
        // Plan 393: the craft comes back under its name, over its own file, with its flag, stages and settings.
        if (Flight.ActiveEditor is { } reopened)
        {
            _report["plan393"] = new { name = reopened.TypedShipName, path = reopened.SavedPath, flag = reopened.CraftFlag, stageCount = reopened.Draft.StageCount };
            Check(reopened.TypedShipName == Plan393Name, $"Revert to VAB must reopen the craft under its saved name '{Plan393Name}', the name field holds '{reopened.TypedShipName}'");
            Check(_savedPath393 is not null && reopened.SavedPath == _savedPath393, $"Revert to VAB must reopen the craft over its saved file {_savedPath393}, it has {reopened.SavedPath}");
            Check(reopened.CraftFlag == _flag393, $"Revert to VAB must keep the craft's flag {_flag393}, it is {reopened.CraftFlag}");
            Check(reopened.Draft.Entries.Select(e => e.Stage).SequenceEqual(_stages393), "Revert to VAB must keep every part's stage");
            var settingsNow = reopened.Draft.Entries.Count(e => ((e.LaunchSettings ?? default) with { Deploy = Periapsis.Sim.Craft.PartLaunchSettings.DeployChoice.Unset }) is { IsEmpty: false });
            var differing = new List<string>();
            for (var i = 0; i < reopened.Draft.Entries.Count && i < _settingsList393.Length; i++)
            {
                var a = _settingsList393[i] ?? default;
                var b = (reopened.Draft.Entries[i].LaunchSettings ?? default) with { Deploy = Periapsis.Sim.Craft.PartLaunchSettings.DeployChoice.Unset };
                if (!a.Equals(b))
                    differing.Add($"{reopened.Draft.Entries[i].PartName}: fills {a.ResourceFills?.Count}->{b.ResourceFills?.Count} deploy {a.Deploy}->{b.Deploy} thrust {a.ThrustLimit}->{b.ThrustLimit}");
            }
            _report["plan393SettingsDiffer"] = differing.ToArray();
            Check(differing.Count == 0 && settingsNow == _settings393, $"Revert to VAB must keep the parts' settings ({_settings393} parts have some, {settingsNow} do now)");
            if (_savedPath393 is not null)
            {
                var folder = Path.GetDirectoryName(_savedPath393)!;
                var before = Directory.GetFiles(folder).Length;
                var again = reopened.Save(Plan393Name);
                Check(again == _savedPath393 && Directory.GetFiles(folder).Length == before, "saving after a revert must overwrite the same file, not make another");
            }
        }
        var session = Flight.Session!;
        var editor = Flight.ActiveEditor;
        _report["editorOpen"] = editor is not null;
        _report["editorFacility"] = editor?.Facility.ToString();
        _report["editorParts"] = editor?.Draft.Entries.Count;
        _report["utAfterRevertToEditor"] = session.UniversalTime;
        _report["vesselsAfterRevertToEditor"] = session.VesselCount;
        Check(Flight.HubActive && editor is not null, "Revert to VAB must open the editor over the hub");
        Check(editor?.Facility == EditorFacility.VAB, "Revert to VAB must open the assembly building");
        Check(editor?.Draft.Entries.Count == _vabEntries && _vabEntries > 0, $"the editor must hold the launched craft ({_vabEntries} parts), got {editor?.Draft.Entries.Count}");
        Check(session.VesselCount == 0, "Revert to VAB must end the flight");
        Check(Math.Abs(session.UniversalTime - _launchUt) < 1e-6, $"Revert to VAB must put the clock at the launch UT {_launchUt:F2}, got {session.UniversalTime:F2}");
        Check(session.Revert is null, "after Revert to VAB there is no flight to revert");
    }

    private void CheckQuitPrompt()
    {
        var menu = Flight.OpenPauseMenuWindow;
        _report["quitPrompt"] = menu?.PromptText;
        _report["quitPromptButtons"] = new[] { menu?.SaveButton.Text, menu?.DiscardButton.Text, menu?.CancelButton.Text };
        Check(menu is { PromptShown: true }, "Quit must ask first");
        Check(menu?.SaveButton.Text == "Save and quit" && menu.DiscardButton.Text == "Quit without saving" && menu.CancelButton.Text == "Cancel", "the prompt must offer Save and quit, Quit without saving and Cancel");
        Check(_quits == 0, "asking must not quit");
    }

    private void CheckCancelled()
    {
        var menu = Flight.OpenPauseMenuWindow;
        _report["afterCancelQuits"] = _quits;
        Check(Flight.Paused && menu is { PromptShown: false }, "Cancel must go back to the pause menu");
        Check(_quits == 0, "Cancel must not quit");
        Check(Flight.Session!.VesselCount == 1, "Cancel must leave the flight alone");
    }

    private DateTime _stampTime = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private string _stampText = "";

    /// <summary>The save file's time is set long ago and its bytes noted, so a write shows as both a newer time and other bytes.</summary>
    private void StampPersistent()
    {
        Check(File.Exists(PersistentPath), "the game must have a persistent save by now");
        _stampText = File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath) : "";
        File.SetLastWriteTimeUtc(PersistentPath, _stampTime);
    }

    private void CheckQuitWithoutSaving()
    {
        var changed = File.GetLastWriteTimeUtc(PersistentPath) != _stampTime;
        _report["quitWithoutSavingFileTouched"] = changed;
        _report["quitWithoutSavingQuits"] = _quits;
        Check(!changed, "Quit without saving must not write the save");
        Check(File.ReadAllText(PersistentPath) == _stampText, "Quit without saving must leave the save's bytes as they were");
        Check(_quits == 1, $"Quit without saving must quit once, quit {_quits} times");
        // The stub left the game running; the menu is still open for the next answer.
        Check(Flight.Paused, "the pause menu is still open in the harness after the stubbed quit");
        StampPersistent();
    }

    private void CheckQuitWithSaving()
    {
        var written = File.GetLastWriteTimeUtc(PersistentPath);
        var text = File.ReadAllText(PersistentPath);
        _report["quitWithSavingFileTouched"] = written != _stampTime;
        _report["quitWithSavingHoldsRecord"] = text.Contains("PERIAPSIS_REVERT", StringComparison.Ordinal);
        _report["quitWithSavingQuits"] = _quits;
        Check(written != _stampTime && written > _stampTime.AddYears(1), "Save and quit must write the save");
        Check(text.Contains("PERIAPSIS_REVERT", StringComparison.Ordinal), "the save written on quit must hold the revert record");
        Check(_quits == 2, $"Save and quit must quit, quit {_quits} times in all");
    }

    private void CheckSphPause()
    {
        var menu = Flight.OpenPauseMenuWindow;
        var record = Flight.Session!.Revert;
        _report["sphRecord"] = record is null ? null : new Dictionary<string, object?> { ["facility"] = record.Facility, ["site"] = record.Site, ["launchUt"] = record.LaunchUt };
        _report["sphButtons"] = new[] { menu?.RevertToLaunchButton?.Text, menu?.RevertToEditorButton?.Text };
        Check(record is { Facility: "SPH", Site: "Runway" }, "the hangar launch must be recorded as SPH and Runway");
        Check(menu?.RevertToEditorButton is { Text: "Revert to Hangar" }, $"the pause menu must offer Revert to Hangar, got '{menu?.RevertToEditorButton?.Text}'");
        Flight.Session.World.SetUniversalTime(Flight.Session.UniversalTime + 500.0);
        _report["sphUtAdvancedBy"] = 500.0;
    }

    private void CheckRecoverOffered()
    {
        var menu = Flight.OpenPauseMenuWindow;
        var session = Flight.Session!;
        var refusal = session.ActiveRecoverRefusal();
        _report["recoverRefusalAtRest"] = refusal;
        _report["recoverCrew"] = session.TrackingInfoFor(0)?.Crew.Count;
        Check(menu?.RecoverButton is not null, "the flight's pause menu must have Recover vessel");
        Check(refusal is null, $"a vessel at rest on the runway must be recoverable, got '{refusal}'");
        Check(menu?.RecoverButton is { Disabled: false }, "Recover vessel must be enabled for a vessel at rest on the home body");
        // Plan 494: Recover vessel heads the list, above Resume.
        Check(menu?.RecoverButton is { } recover && menu.ResumeButton is { } resume && recover.GetIndex() == 0 && recover.GetParent() == resume.GetParent() && resume.GetIndex() == 1,
            "Recover vessel must be the first entry of the pause menu, then Resume");
    }

    private void CheckRecoverConfirm()
    {
        var confirm = Flight.RecoverConfirm;
        _report["recoverConfirmText"] = confirm?.Message;
        Check(confirm is not null, "Recover vessel must open a confirm");
        Check(Flight.Session!.VesselCount == 1, "nothing may be recovered before the confirm is answered");
    }

    private void CheckRecovered()
    {
        var session = Flight.Session!;
        var persistent = new FileInfo(PersistentPath);
        _report["recoveredVessels"] = session.VesselCount;
        _report["recoveredLast"] = session.LastRemoval?.Name;
        _report["recoveredCrew"] = session.LastRemoval?.Crew.Count;
        _report["persistentAfterRecover"] = persistent.Exists ? persistent.Length : -1;
        Check(session.VesselCount == 0, $"the recovered vessel must be gone, {session.VesselCount} left");
        Check(session.LastRemoval is { How: VesselRemoval.Recover }, "the removal must be a recover");
        foreach (var person in session.LastRemoval?.Crew ?? new List<string>())
            Check(session.World.Roster.Find(person)?.Status == CrewStatus.Available, $"{person} must be back in the roster after a recover");
        Check(!Flight.Paused, "the pause menu must be closed once the space centre shows");
        Check(File.Exists(PersistentPath) && File.ReadAllBytes(PersistentPath).Length > 0 && File.GetLastWriteTimeUtc(PersistentPath) != _stampTime, "recovering must autosave the game");
    }

    private void CheckRevertedRunway()
    {
        var session = Flight.Session!;
        var record = session.Revert;
        _report["runwayRevertSite"] = session.PrimaryLaunchSite;
        _report["runwayRevertUt"] = session.UniversalTime;
        _report["runwayRevertLanded"] = session.IsLanded;
        Check(session.PrimaryLaunchSite == "Runway" && session.IsLanded, "Revert to launch must put the Aeris 4A on the runway");
        Check(record is not null && session.UniversalTime >= record.LaunchUt - 1e-6 && session.UniversalTime < record.LaunchUt + 10.0, "the clock must be back near the launch UT after the runway revert");
    }

    /// <summary>A save as plan 324 found them: the flight state with no revert node.</summary>
    private void WriteOldSave()
    {
        var text = _folder.ReadSavePointSfs(_slug, GameFolder.PersistentName) ?? "";
        var at = text.IndexOf("PERIAPSIS_REVERT", StringComparison.Ordinal);
        _report["persistentHeldRevertBeforeCut"] = at >= 0; // plan 1511: the autosave no longer always carries one; a save without it is an old save already
        if (at < 0)
        {
            _folder.WriteSavePoint(_slug, "pre324", text, new GameSave(Flight.Session!.UniversalTime, 1, "Flight"));
            return;
        }
        var open = text.IndexOf('{', at);
        var depth = 0;
        var end = open;
        for (; end < text.Length; end++)
        {
            if (text[end] == '{')
                depth++;
            else if (text[end] == '}' && --depth == 0)
                break;
        }
        var stripped = text.Remove(at, end + 1 - at);
        Check(!stripped.Contains("PERIAPSIS_REVERT", StringComparison.Ordinal), "the cut must remove the record");
        _folder.WriteSavePoint(_slug, "pre324", stripped, new GameSave(Flight.Session!.UniversalTime, 1, "Flight"));
        _report["pre324SaveChars"] = stripped.Length;
    }

    private void CheckPre324()
    {
        var menu = Flight.OpenPauseMenuWindow;
        _report["pre324Revert"] = Flight.Session!.Revert is not null;
        _report["pre324Buttons"] = new[] { menu?.ResumeButton.Text, menu?.SettingsButton.Text, menu?.SpaceCentreButton?.Text, menu?.MainMenuButton?.Text, menu?.QuitButton.Text };
        Check(Flight.Session.Revert is null, "a save written before plan 324 must load with no revert record");
        Check(Flight.Paused && menu is not null, "Escape must open the pause menu in the old save's flight");
        Check(menu is { RevertToLaunchButton: null, RevertToEditorButton: null }, "the revert entries must be hidden for an old save");
        Check(menu?.QuitButton is not null && menu.MainMenuButton is not null, "the other entries stay for an old save");
    }

    private void CheckMainMenu()
    {
        var written = File.GetLastWriteTimeUtc(PersistentPath);
        _report["mainMenuSaveWritten"] = written != _stampTime;
        _report["mainMenuScreen"] = _flow.Screen?.GetType().Name;
        _report["mainMenuFlightGone"] = _flow.Flight is null;
        Check(_flow.Screen is StartMenu && _flow.Flight is null, "Main menu must land on the start menu with the flight gone");
        Check(written != _stampTime, "Save and go to the main menu must write the save");
        Check(_quits == _quitsBeforeMainMenu, "the main menu must not quit the game");
    }

    // ---- bookkeeping -------------------------------------------------------------------------------------------------------------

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
        _report["quitsCounted"] = _quits;
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, "harness-pause.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] pause scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
