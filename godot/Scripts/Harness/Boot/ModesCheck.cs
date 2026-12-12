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
using Periapsis.Sim.Career;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>modes</c> scenario (plan 402, career step 01): the new-game mode picker and difficulty page, played through the controls a player presses. The New Game page lists Sandbox, Science
/// and Career with the install's words; Science's difficulty page has no funds or reputation rows; Career's has them, a preset button fills every row, a press on a toggle and a drag of a
/// slider make the preset Custom; the game is created from that page and <c>game.json</c> and <c>career.json</c> hold what was chosen; the hub and the pause menu show the mode; with revert to
/// the building and quickload switched off the pause menu hides the one and F9 does nothing; a sandbox game has neither a difficulty nor a career file and keeps both reverts. Writes
/// <c>harness-modes.json</c> and <c>modes-new.png</c>, <c>modes-science.png</c>, <c>modes-career.png</c>, <c>modes-hub.png</c>, <c>modes-pause.png</c>, <c>modes-load.png</c>. Arguments:
/// <c>-install</c>, <c>-saves</c> and <c>-content-settings</c> are required (never the player's own), <c>-out</c>.
/// </summary>
public sealed partial class ModesCheck : Node, IBootFlowCheck
{
    public const string Scenario = "modes";

    private const string CareerName = "Modes harness career";
    private const string SandboxName = "Modes harness sandbox";
    private const double Timeout = 900.0;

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
    private GameFolder _folder = null!;
    private string _slug = "";
    private Boot? _oldFlight;
    private ScrollContainer? _wheelList;
    private int _wheelStart;

    private Boot Flight => _flow.Flight!;

    public static ModesCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError("-harness modes needs -install <dir>, -saves <dir> and -content-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new ModesCheck { _flow = flow, _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir() };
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
            GD.PushError($"[Periapsis.Godot] modes scenario step {_index} failed: {ex}");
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

    private bool NewFlightReady() =>
        _flow.Flight is { } f && !ReferenceEquals(f, _oldFlight) && f.Session is { VesselCount: > 0 } && !f.HubActive && f.Vessel is not null && _stepSeconds > 2.0;

    /// <summary>Presses the Off segment of a toggle row the way a click does.</summary>
    private static void PressOff(Control? row)
    {
        if (row is HBoxContainer box && box.GetChildCount() > 1 && box.GetChild(1) is BaseButton off)
            Press(off);
    }

    // ---- the script --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Plan 409: the agency flag button on the New Game page opens the flag picker when it is clicked with the mouse (a pushed click at the button's own pixel, not its signal), and choosing a
    /// flag in the picker shows it on the button. The page is the one in view at this point of the script; <paramref name="index"/> picks the flag from the picker's list.
    /// </summary>
    private void AddFlagClick(string where, int index)
    {
        var before = "";
        var chosen = "";
        DoThenWait(() =>
        {
            before = _menu!.NewGameFlag;
            var at = _menu.FlagButton.GetGlobalRect().GetCenter();
            Check(_menu.FlagButton.IsVisibleInTree(), $"{where}: the flag button must be visible");
            FlowCheckInput.Click(_menu.GetViewport(), at);
        }, 8);
        Do(() =>
        {
            var picker = _menu!.FlagPickerOpen;
            Check(picker is not null, $"{where}: a click on the flag button must open the flag picker");
            if (picker is null)
                return;
            chosen = picker.ListedUrls[Math.Min(index, picker.ListedUrls.Count - 1)];
            Check(chosen != before, $"{where}: the flag to choose must differ from the current one");
            var rect = picker.GetGlobalRect();
            var view = _menu.GetViewport().GetVisibleRect().Size;
            Check(picker.IsVisibleInTree() && rect.Size.X > view.X * 0.3f && rect.Size.Y > view.Y * 0.3f, $"{where}: the picker must be drawn over the menu ({rect}, window {view})");
            Shot("flagclick-" + (index == 3 ? "new" : "career") + ".png");
            picker.Mark(chosen);
            picker.Confirm();
        });
        DoThenWait(() => { }, 4);
        Do(() =>
        {
            Check(_menu!.FlagPickerOpen is null, $"{where}: choosing a flag must close the picker");
            Check(_menu.NewGameFlag == chosen, $"{where}: the New Game page must hold the chosen flag {chosen}, it holds {_menu.NewGameFlag}");
            Check(_menu.FlagButton.GetMeta("flagName", "").AsString() == Periapsis.GodotHead.FlagLibrary.DisplayName(chosen), $"{where}: the flag button must show the chosen flag");
            _report["flagClick " + where] = chosen;
        });
    }

    private void BuildSteps()
    {
        // A. The New Game page: three modes with the install's words, sandbox first.
        Do(() => { });
        _steps.Add(() => _menu is not null && _frames >= 6);
        DoThenWait(() =>
        {
            _folder = new GameFolder(_flow.SavesRoot);
            _menu!.OpenNewGame();
        }, 4);
        Do(CheckNewGamePage);
        Do(() => Shot("modes-new.png"));
        AddFlagClick("the New Game page", 3);

        // B. Science: the difficulty page has no funds and no reputation rows.
        DoThenWait(() => Press(_menu!.ModeButton("Science")), 2);
        Do(() =>
        {
            Check(_menu!.NewGameMode == "Science" && _menu.CreateButtonText.StartsWith("Next", StringComparison.Ordinal), "pressing Science must pick it and turn the main button into Next");
            _menu.Proceed("");
            Check(!_menu.DifficultyPageVisible && _menu.MessageText.Length > 0, "a blank name must be refused before the difficulty page");
            _menu.Proceed("Science run");
            Check(_menu.DifficultyPageVisible, "Science must open the difficulty page");
            var ids = _menu.DifficultyRowIds.ToArray();
            _report["scienceRows"] = ids;
            Check(ids.Contains("startingScience") && ids.Contains("scienceGainMultiplier") && ids.Contains("allowQuicksave"), "science's page must list its science rows and the general ones");
            Check(!ids.Contains("startingFunds") && !ids.Contains("fundsGainMultiplier") && !ids.Contains("startingReputation"), "science's page must have no funds or reputation row");
        });
        WaitSeconds(0.3);
        Do(() => Shot("modes-science.png"));

        // C. Back, Career: every row, a preset, a toggle, a slider.
        DoThenWait(() =>
        {
            _menu!.OpenNewGame();
            Press(_menu.ModeButton("Career"));
        }, 2);
        AddFlagClick("the New Game page with Career picked, back from the difficulty page", 5);
        Do(() =>
        {
            _menu!.Proceed(CareerName);
            var ids = _menu.DifficultyRowIds.ToArray();
            _report["careerRows"] = ids;
            Check(ids.Contains("startingFunds") && ids.Contains("startingReputation") && ids.Contains("fundsGainMultiplier") && ids.Contains("declinePenaltyMultiplier"), "career's page must list the funds and reputation rows");
            Check(_menu.SelectedPreset == "Normal" && _menu.PresetNoteText.Length == 0, "the page must open on Normal with no note");
            Check(_menu.RowControl("startingFunds") is HSlider { Value: 25000.0 }, "the starting funds slider must read the Normal value");
            // Plan 409: one wheel notch over the option list moves it by a few rows, not nearly a page.
            var list = _menu.DifficultyScroll;
            var wheelAt = list.GetGlobalRect().GetCenter();
            var scrolled0 = list.ScrollVertical;
            FlowCheckInput.Motion(_menu.GetViewport(), wheelAt);
            _menu.GetViewport().PushInput(new InputEventMouseButton { Position = wheelAt, GlobalPosition = wheelAt, ButtonIndex = MouseButton.WheelDown, Pressed = true });
            _wheelStart = scrolled0;
            _wheelList = list;
            // A preset whose values are not known yet says so; Normal's values are used.
            Press((Button)_menu.PresetRow.GetChild(3));
            Check(_menu.SelectedPreset == "Hard" && _menu.PresetNoteText.Contains("not known", StringComparison.Ordinal), "Hard must be selected with a note that its values are not known");
            Press((Button)_menu.PresetRow.GetChild(1));
            Check(_menu.SelectedPreset == "Normal" && _menu.PresetNoteText.Length == 0, "Normal must clear the note");
            // A toggle pressed Off and a slider moved make it Custom.
            PressOff(_menu.RowControl("allowQuickload"));
            Check(!_menu.NewGameDifficulty.AllowQuickload && _menu.SelectedPreset == "Custom", "switching quickload off must make the preset Custom");
            PressOff(_menu.RowControl("allowRevertToEditor"));
            if (_menu.RowControl("fundsGainMultiplier") is HSlider funds)
                funds.Value = 150;
            if (_menu.RowControl("respawnTimerSeconds") is HSlider respawn)
                respawn.Value = 4;
            var d = _menu.NewGameDifficulty;
            _report["chosen"] = new Dictionary<string, object?>
            {
                ["preset"] = d.Preset, ["allowQuickload"] = d.AllowQuickload, ["allowRevertToEditor"] = d.AllowRevertToEditor, ["allowRevertToLaunch"] = d.AllowRevertToLaunch,
                ["fundsGainMultiplier"] = d.FundsGainMultiplier, ["respawnTimerSeconds"] = d.RespawnTimerSeconds,
            };
            Check(Math.Abs(d.FundsGainMultiplier - 1.5) < 1e-9 && Math.Abs(d.RespawnTimerSeconds - 14400) < 1e-6 && !d.AllowRevertToEditor && d.AllowRevertToLaunch, "the pressed toggles and moved sliders must be in the difficulty");
            Check(_menu.RowControl("fundsGainMultiplier") is HSlider { Value: 150.0 }, "the slider must show 150 percent");
        });
        Do(() =>
        {
            var step = _wheelList is null ? -1 : _wheelList.ScrollVertical - _wheelStart;
            _report["difficultyWheelStepPixels"] = step;
            var rows = Ui.UiTheme.PxI(Ui.UiTheme.SettingsRowHeight);
            Check(step >= rows && step <= rows * 5, $"one wheel notch over the difficulty list must move it one to five rows ({rows} px each), it moved {step} px");
        });
        WaitSeconds(0.3);
        Do(() => Shot("modes-career.png"));


        // D. Create from the page: the game files.
        DoThenWait(() => _menu!.CreateGame(CareerName), 2);
        Do(() =>
        {
            _slug = _folder.FindGameByName(CareerName)?.Slug ?? "";
            Check(_slug.Length > 0, "the career game must exist on disk");
            var info = _folder.TryGetGame(_slug)!.Info;
            _report["gameJson"] = File.ReadAllText(Path.Combine(_folder.GameDirectoryPath(_slug), "game.json"));
            Check(info.Mode == "Career" && info.Difficulty is { Preset: "Custom", AllowQuickload: false, AllowRevertToEditor: false }, "game.json must hold the mode and the chosen difficulty");
            var career = _folder.ReadCareer(_slug);
            _report["careerJson"] = File.ReadAllText(CareerStore.PathIn(_folder.GameDirectoryPath(_slug)));
            Check(Math.Abs(career.Funds - 25000) < 1e-6 && career.Science == 0 && career.Reputation == 0, "career.json must hold the starting values");
        });
        WaitUntil(() => _flow.Flight is { HubActive: true, Site.Done: true, TerrainSettled: true }, 420, "the hub");
        WaitSeconds(1.0);
        Do(() =>
        {
            var line = Flight.HubModeText;
            _report["hubModeLine"] = line;
            Check(line == "Career, Custom difficulty", $"the hub must show the mode and difficulty (read '{line}')");
            // Plan 412: the hub's resource pill: a career game shows science, funds and reputation from its career state.
            var view = Flight.Hub!.View;
            _report["hubResources"] = new[] { view.ScienceText, view.FundsText, view.ReputationText };
            Check(view.ResourcePill.Visible && view.ScienceText == "0.0" && view.FundsText == "25,000" && view.ReputationText == "0", $"the career hub must show science 0.0, funds 25,000 and reputation 0 (read {view.ScienceText}, {view.FundsText}, {view.ReputationText})");
            var pillRect = view.ResourcePill.GetGlobalRect();
            var viewSize = view.GetViewport().GetVisibleRect().Size;
            Check(pillRect.Position.Y >= 0 && pillRect.Position.Y < viewSize.Y * 0.1f && pillRect.End.X <= viewSize.X + 0.5f && pillRect.End.X > viewSize.X * 0.8f, $"the pill sits in the top right corner (plan 485; rect {pillRect})");
            Shot("modes-hub.png");
        });

        // D2. Science and tech live in career.json (plans 406 and 407 folded in): points banked and technologies unlocked land in that one file, and no old file is written.
        Do(() =>
        {
            var session = Flight.Session!;
            Check(session.ScienceEnabled && session.TechEnabled, "a career game must have science and the tech tree on");
            Check(Math.Abs(session.ScienceBalance - 25.0 * 0 - 0) < 1e-9, "a new career game starts with the starting science (0)");
            session.AddSciencePoints(10);
            session.UnlockAllTech();
            var dir = _folder.GameDirectoryPath(_slug);
            var career = CareerStore.Load(dir);
            _report["careerAfterScience"] = File.ReadAllText(CareerStore.PathIn(dir));
            Check(Math.Abs(career.Science - 10.0) < 1e-6, $"career.json must hold the banked science (read {career.Science})");
            Check(!string.IsNullOrEmpty(career.ScienceArchiveText) && !string.IsNullOrEmpty(career.TechStateText), "career.json must hold the science archive and the tech state");
            Check(!File.Exists(Path.Combine(dir, "science.cfg")) && !File.Exists(Path.Combine(dir, "tech.cfg")), "no science.cfg or tech.cfg may be written in a career game");
        });

        // E. Launch: the pause menu hides the revert to the building; F9 does nothing. A small craft: a level 1 building limits the part count and the funds are the starting ones (plans 417, 423).
        DoThenWait(() => OpenEditorAndLoad(CraftFacility.Vab, InstallCraft("VAB", "Jumping Flea")), 2);
        WaitUntil(() => Flight.ActiveEditor?.InteriorReady == true, 120, "the assembly building interior");
        DoThenWait(() => Flight.ActiveEditor!.Launch(), 2);
        WaitUntil(() => Flight is { HubActive: false, Session.VesselCount: 1 }, 60, "the launch");
        WaitSeconds(3.0);
        Do(() =>
        {
            var d = Flight.Session!.Difficulty;
            Check(d.Preset == "Custom" && !d.AllowQuickload && Flight.Session.GameMode == "Career", "the session must read the game's mode and difficulty");
            Check(Math.Abs(Flight.Session.World.CrewRespawnDelaySeconds - 14400) < 1e-6 && Flight.Session.World.MissingCrewsRespawn, "the world must have the game's respawn timer");
        });
        DoThenWait(PressEscape, 3);
        Do(() =>
        {
            var menu = Flight.OpenPauseMenuWindow;
            _report["pauseHasRevertToLaunch"] = menu?.RevertToLaunchButton is not null;
            _report["pauseHasRevertToEditor"] = menu?.RevertToEditorButton is not null;
            _report["pauseModeLine"] = menu?.FindChild("ModeLine", true, false) is Label l ? l.Text : null;
            Check(menu?.RevertToLaunchButton is not null, "revert to launch is allowed and must be offered");
            Check(menu is not null && menu.RevertToEditorButton is null, "revert to the building is off and must be hidden");
            Check((_report["pauseModeLine"] as string) == "Career, Custom difficulty", "the pause menu must show the mode line");
            Shot("modes-pause.png");
        });
        // Plan 2311 slice C: the pause menu's Mods entry opens the loaded mods' settings pages (a mod with a page is in this set); a page's first
        // row is in the page, and Back returns to the entries.
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.ModSettingsButton), 4);
        Do(() =>
        {
            var menu = Flight.OpenPauseMenuWindow;
            _report["pauseModSettingsShown"] = menu?.ModSettingsPageShown == true;
            Check(menu?.ModSettingsPageShown == true, "the pause menu's Mods entry must open the mod settings page");
            Check(menu?.FindChild("ModRow_*", true, false) is not null, "the mod settings page must list the mods' fields");
            Shot("modes-pause-mods.png");
        });
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.FindChild("ModSettingsBack", true, false) as Button), 3);
        Do(() => Check(Flight.OpenPauseMenuWindow?.ModSettingsPageShown == false, "Back must return to the pause entries"));
        DoThenWait(PressEscape, 3);
        _steps.Add(() => Flight.OpenPauseMenuWindow is null);
        DoThenWait(() => FlowCheckInput.Key(Key.F5, true), 2);
        DoThenWait(() => FlowCheckInput.Key(Key.F5, false), 3);
        Do(() =>
        {
            _oldFlight = Flight;
            _report["quicksaveWritten"] = _folder.ListSavePoints(_slug).Any(p => p.Name == GameFolder.QuicksaveName);
            Check(_folder.ListSavePoints(_slug).Any(p => p.Name == GameFolder.QuicksaveName), "F5 is allowed and must write the quicksave");
        });
        DoThenWait(() => FlowCheckInput.Key(Key.F9, true), 2);
        DoThenWait(() => FlowCheckInput.Key(Key.F9, false), 3);
        WaitSeconds(3.0);
        Do(() =>
        {
            _report["quickloadReloaded"] = !ReferenceEquals(_flow.Flight, _oldFlight);
            Check(ReferenceEquals(_flow.Flight, _oldFlight), "F9 is off in this game and must not reload the flight");
        });

        // F. Back to the menu: the Load list shows the mode, a sandbox game has neither a difficulty nor a career file.
        DoThenWait(PressEscape, 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SpaceCentreButton), 6);
        WaitUntil(() => Flight is { HubActive: true }, 30, "the hub");
        DoThenWait(PressEscape, 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.MainMenuButton), 3);
        DoThenWait(() => Press(Flight.OpenPauseMenuWindow?.SaveButton), 3);
        WaitUntil(() => _flow.Flight is null && _flow.Screen is StartMenu, 30, "the start menu");
        WaitSeconds(1.0);
        DoThenWait(() =>
        {
            _menu = (StartMenu)_flow.Screen!;
            _menu.OpenLoad();
        }, 4);
        Do(() =>
        {
            var row = _menu!.FindChild("Game_" + _slug, true, false);
            var tagLabel = row?.FindChild("ModeTag_*", true, false) as Label; // plan 713: the mode tag is its own label (plan 724: inside the name button)
            var text = tagLabel?.Text;
            if (row?.GetChild(0) is Button nameButton)
                nameButton.Text += " and a very long game name that cannot possibly fit in the list row";
            Check(tagLabel is not null && tagLabel.GetGlobalRect().End.X <= ((Control)tagLabel.GetParent()).GetGlobalRect().End.X + 1 && tagLabel.GetMinimumSize().X <= tagLabel.Size.X + 1, "the mode tag must stay whole beside a long name");
            _report["loadRowText"] = text;
            Check(text is not null && text.Contains("[Career]", StringComparison.Ordinal), "the Load list must show the game's mode");
            Shot("modes-load.png");
            // Plan 2311 slice C: the provider is up again after a flight, so the difficulty page lists the mods' settings pages under the game's options.
            _menu.OpenNewGame();
            _menu.OpenDifficulty();
            var modPages = (ExternalModules.Provider as IExternalModSettings)?.SettingsPages() ?? Array.Empty<ExternalSettingsPage>();
            _report["menuModSettingsPages"] = modPages.Select(p => p.Id).ToArray();
            Check(modPages.Count > 0 && _menu.DifficultyScroll.FindChild("ModRow_*", true, false) is not null, "the difficulty page must list the mods' settings pages after a flight");
        });
        DoThenWait(() =>
        {
            if (_menu!.DifficultyScroll.FindChild("ModRow_*", true, false) is Control row)
                _menu.DifficultyScroll.EnsureControlVisible(row);
        }, 6);
        Do(() => Shot("modes-mod-settings.png"));
        Do(() =>
        {
            _menu!.OpenNewGame();
            Check(_menu.NewGameMode == "Sandbox" && _menu.CreateButtonText == "Create and launch", "the New Game page must start on Sandbox again");
            _menu.CreateGame(SandboxName);
        });
        WaitUntil(() => _flow.Flight is { HubActive: true, Site.Done: true, TerrainSettled: true }, 420, "the sandbox hub");
        WaitSeconds(1.0);
        Do(() =>
        {
            var sandbox = _folder.FindGameByName(SandboxName)!.Slug;
            var json = File.ReadAllText(Path.Combine(_folder.GameDirectoryPath(sandbox), "game.json"));
            _report["sandboxGameJson"] = json;
            Check(!json.Contains("difficulty", StringComparison.Ordinal) && !File.Exists(CareerStore.PathIn(_folder.GameDirectoryPath(sandbox))), "a sandbox game must have no difficulty and no career file");
            Check(Flight.HubModeText == "Sandbox", $"the hub must say Sandbox (read '{Flight.HubModeText}')");
            Check(Flight.Session!.Difficulty.AllowQuicksave && Flight.Session.Difficulty.AllowRevertToEditor && Flight.Session.CrewReturnsAtOnce, "a sandbox game must keep every permission and return crew at once");
        });
    }

    private void CheckNewGamePage()
    {
        var menu = _menu!;
        Check(menu.NewGamePageVisible && !menu.DifficultyPageVisible, "OpenNewGame must show the New Game page");
        Check(menu.NewGameMode == "Sandbox" && menu.CreateButtonText == "Create and launch", "the page must start on Sandbox with Create and launch");
        var report = new Dictionary<string, object?>();
        foreach (var mode in GameModeRules.Modes)
        {
            var name = menu.ModeButton(mode).Text;
            var description = menu.ModeDescriptionLabel(mode).Text;
            report[mode] = new[] { name, description };
            Check(name == mode, $"the {mode} card must carry the install's name for it (read '{name}')");
            Check(description.Length > 20 && !description.StartsWith("#autoLOC", StringComparison.Ordinal), $"the {mode} card must carry the install's description");
        }
        _report["modeCards"] = report;
        Check(menu.Texts.Missing.Count == 0, "every text of the page must be in the install's dictionary: " + string.Join(", ", menu.Texts.Missing));
    }

    private void OpenEditorAndLoad(CraftFacility facility, string path)
    {
        var editor = Flight.OpenEditor(facility);
        Check(editor is not null, $"the {facility} editor must open");
        Check(editor?.LoadFile(path) == true, $"{Path.GetFileName(path)} must load into the {facility} editor");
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
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, "harness-modes.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] modes scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
