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
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>mission-control</c> scenario (plan 422, career step 10): a new Career game, played through the controls. The Mission Control building opens the window with its offers; a row is selected
/// and read; Accept is pressed and the contract is in the Active tab; Cancel shows its penalty and is pressed; a flag contract is accepted and completed by the engine's event, which posts a message
/// and moves it to the archive; the stranded-person and science contracts are left active through a launch, where the rail's Contracts tool opens the tracker with the live marks. Writes
/// <c>harness-mission-control.json</c> and <c>mc-offers</c>, <c>mc-detail</c>, <c>mc-active</c>, <c>mc-cancel</c>, <c>mc-archive</c>, <c>mc-tracker</c> screenshots tagged with the window size. Arguments:
/// <c>-install</c>, <c>-saves</c> and <c>-content-settings</c> are required (never the player's own), <c>-out</c>. Run it at 1600x900 and 1280x720.
/// </summary>
public sealed partial class MissionControlCheck : Node, IBootFlowCheck
{
    public const string Scenario = "mission-control";

    private const string GameName = "Mission Control harness career";
    private const double Timeout = 900.0;

    private readonly List<Func<bool>> _steps = new();
    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private BootFlow _flow = null!;
    private string _outDir = "";
    private string? _craftChosen; // Plan 2353: the craft file that loaded (null until one does)
    private string? _craftArg; // Plan 2351: -craft, the craft the assembly building loads (absolute, or relative to the install root); null: the stock Science Jr
    private StartMenu? _menu;
    private int _index;
    private int _frames;
    private double _stepSeconds;
    private double _seconds;
    private bool _done;
    private bool _stepStarted;
    private GameFolder _folder = null!;
    private string _sizeTag = "";
    private int _firstId;
    private int _flagId;

    private Boot Flight => _flow.Flight!;

    private DemoFreePlaySession Session => Flight.Session!;

    private MissionControlWindow? Window => Flight.Hub?.View.MissionControl;

    public static MissionControlCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError("-harness mission-control needs -install <dir>, -saves <dir> and -content-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new MissionControlCheck { _flow = flow, _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir(), _craftArg = FlowCheckInput.Arg(args, "-craft") };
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
            GD.PushError($"[Periapsis.Godot] mission-control scenario step {_index} failed: {ex}");
            Fail($"step {_index} threw {ex.GetType().Name}: {ex.Message}");
        }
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

    private void Shot(string name) => _flow.SaveShot(Path.Combine(_outDir, name.Replace(".png", "-" + _sizeTag + ".png")));

    private static void Press(BaseButton? button) => button?.EmitSignal(BaseButton.SignalName.Pressed);

    private string InstallCraft(string folder, string name) => Path.Combine(_flow.InstallRoot, "Ships", folder, name + ".craft");

    /// <summary>Plan 2351: the craft the assembly building loads: <c>-craft</c> (rooted, or relative to the install root), else the stock Science Jr.</summary>
    private string CraftPath() => _craftArg is null
        ? InstallCraft("VAB", "Science Jr")
        : Path.IsPathRooted(_craftArg) ? _craftArg : Path.Combine(_flow.InstallRoot, _craftArg);

    /// <summary>Plan 2353: the craft files to try in order: the <c>-craft</c> one alone; else the Science Jr, then every other <c>Ships/VAB/*.craft</c> by name.</summary>
    private List<string> CraftCandidates()
    {
        if (_craftArg is not null)
            return new List<string> { CraftPath() };
        var list = new List<string>();
        var stock = CraftPath();
        if (File.Exists(stock))
            list.Add(stock);
        var folder = Path.Combine(_flow.InstallRoot, "Ships", "VAB");
        if (Directory.Exists(folder))
        {
            foreach (var file in Directory.GetFiles(folder, "*.craft").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
            {
                if (!string.Equals(file, stock, StringComparison.OrdinalIgnoreCase))
                    list.Add(file);
            }
        }
        return list;
    }

    private static bool Fits(Control? control)
    {
        if (control is null)
            return false;
        var view = control.GetViewportRect().Size;
        var rect = control.GetGlobalRect();
        return rect.Position.X >= -1 && rect.Position.Y >= -1 && rect.End.X <= view.X + 1 && rect.End.Y <= view.Y + 1;
    }

    private void BuildSteps()
    {
        // A. A new Career game and its hub.
        Do(() => { });
        _steps.Add(() => _menu is not null && _frames >= 6);
        DoThenWait(() =>
        {
            _folder = new GameFolder(_flow.SavesRoot);
            var size = _menu!.GetViewport().GetVisibleRect().Size;
            _sizeTag = ((int)size.X) + "x" + ((int)size.Y);
            _report["windowSize"] = _sizeTag;
            _menu.OpenNewGame();
            Press(_menu.ModeButton("Career"));
        }, 3);
        DoThenWait(() => _menu!.Proceed(GameName), 3);
        DoThenWait(() => _menu!.CreateGame(GameName), 2);
        WaitUntil(() => _flow.Flight is { HubActive: true, Site.Done: true, TerrainSettled: true }, 420, "the hub");
        WaitSeconds(1.0);
        Do(() =>
        {
            Check(Session.ContractsActive, "a career game must have contracts");
            Check(Session.ReputationActive, "a career game must have reputation");
            Check(Flight.FlightHud?.ContractTracker is not null, "a career game's rail must carry the contract tracker");
            Flight.ClickFacility("MissionControl");
        });
        WaitSeconds(0.8);

        // B. The offers: listed, selectable, readable.
        Do(() =>
        {
            var window = Window;
            Check(window is { Visible: true }, "the Mission Control building must open its window");
            if (window is null)
                return;
            _report["offerRows"] = window.RowTexts.ToArray();
            _report["limit"] = window.LimitText;
            Check(window.RowTexts.Count >= 3, $"the first offers must fill the list (read {window.RowTexts.Count})");
            Check(window.LimitText.Contains("Active contracts: 0", StringComparison.Ordinal), $"the limit line must say none are active (read '{window.LimitText}')");
            Check(Fits(window), $"the window must fit on screen (rect {window.GetGlobalRect()}, view {window.GetViewportRect().Size}, min {window.GetCombinedMinimumSize()})");
            Check(window.RowTexts.All(t => !t.Contains("<<", StringComparison.Ordinal) && !t.Contains("#autoLOC", StringComparison.Ordinal)), "row texts must be the install's words with no placeholder left");
            // Plan 426: the issuing agencies' logos from the install.
            _report["rowLogos"] = window.RowLogoCount;
            Check(window.RowLogoCount == window.RowTexts.Count - Session.Contracts!.Offered.Count(c => c.IsMilestone || string.IsNullOrEmpty(c.Agent)), $"every row of an offer must show its agency's logo (read {window.RowLogoCount} of {window.RowTexts.Count})");
            Shot("mc-offers.png");
            var first = window.RowIds.First();
            _firstId = first;
            Press(window.RowButton(first));
        });
        WaitSeconds(0.4);
        Do(() =>
        {
            var window = Window!;
            _report["detail"] = window.DetailLines.ToArray();
            _report["rewards"] = window.RewardLines.ToArray();
            Check(window.SelectedId == _firstId && window.DetailLines.Count >= 5, "selecting a row must show its detail");
            Check(window.DetailShowsLogo, "the detail header must show the agency's logo");
            Check(window.RewardLines.Count >= 3 && window.RewardLines.Any(l => l.Contains("funds", StringComparison.Ordinal)), "the reward panel must list funds");
            Check(window.AcceptButton.Visible && !window.AcceptButton.Disabled && window.DeclineButton.Visible && !window.CancelButton.Visible, "an offer must show Accept and Decline");
            Shot("mc-detail.png");
        });

        // C. Accept by a click: the contract moves to Active.
        Do(() =>
        {
            Press(Window!.AcceptButton);
            Check(Session.Contracts!.Active.Any(c => c.Id == _firstId), "pressing Accept must make the contract active");
            Check(Window!.StatusText.Length > 0, "Accept must say something");
            Press(Window.TabButton(MissionControlTab.Active));
        });
        WaitSeconds(0.4);
        Do(() =>
        {
            var window = Window!;
            Check(window.RowIds.Contains(_firstId), "the Active tab must list the accepted contract");
            Check(window.LimitText.Contains("Active contracts: 1", StringComparison.Ordinal), $"the limit line must count it (read '{window.LimitText}')");
            Check(window.CancelButton.Visible && !window.AcceptButton.Visible, "an active contract must show Cancel");
            Check(window.CancelNoteText.StartsWith("Cancelling costs", StringComparison.Ordinal), $"Cancel must show its penalty (read '{window.CancelNoteText}')");
            _report["cancelNote"] = window.CancelNoteText;
            Shot("mc-active.png");
            Shot("mc-cancel.png");
            Press(window.CancelButton);
            Check(Session.Contracts!.Archive.Any(c => c.Id == _firstId && c.State == ContractState.Cancelled), "pressing Cancel must archive the contract as cancelled");
        });

        // D. Accept a flag contract, complete it with the engine's own event, see the message and the archive.
        Do(() =>
        {
            Session.RefreshContractOffers();
            Press(Window!.TabButton(MissionControlTab.Available));
        });
        WaitSeconds(0.4);
        Do(() =>
        {
            var flag = Session.Contracts!.Offered.FirstOrDefault(c => c.TypeName == ContractTypes.Flag);
            Check(flag is not null, "a new game must be offered a flag contract");
            if (flag is null)
                return;
            _flagId = flag.Id;
            Press(Window!.RowButton(flag.Id));
        });
        WaitSeconds(0.3);
        Do(() =>
        {
            Press(Window!.AcceptButton);
            Check(Session.Contracts!.Active.Any(c => c.Id == _flagId), "the flag contract must be accepted");
            var funds = Session.Funds!.Balance;
            _report["fundsBeforeCompletion"] = funds;
            var home = Session.Contracts.Book.Find(_flagId)!.Body!;
            Session.Contracts.OnFlagPlanted(home, Session.UniversalTime);
            Check(Session.Contracts.Archive.Any(c => c.Id == _flagId && c.State == ContractState.Completed), "the flag event must complete the contract");
            Check(Session.Funds.Balance > funds, "completing must pay funds");
            var message = Session.Messages.NewestFirst().FirstOrDefault(m => m.Category == Periapsis.Sim.Messages.MessageCategory.Contract && m.Title == "Contract Complete");
            Check(message is not null && message.Body.Contains("funds", StringComparison.Ordinal), "completing must post a message with the payout");
            _report["completionMessage"] = message?.Body;
            Press(Window.TabButton(MissionControlTab.Archive));
        });
        WaitSeconds(0.4);
        Do(() =>
        {
            var window = Window!;
            _report["archiveRows"] = window.RowTexts.ToArray();
            Check(window.RowIds.Contains(_flagId), "the Archive tab must list the completed contract");
            Check(window.RowTexts.Any(t => t.Contains("Completed", StringComparison.Ordinal)), "the archive must say what became of it");
            Shot("mc-archive.png");
            Check(Flight.Hub!.View.ReputationText is { } rep && rep != "0", $"the hub's pill must show the reputation the contract and the milestones earned (read {Flight.Hub.View.ReputationText})");
            // Plan 426: the arrow of the last change, the log in the tooltip, and the agency logos.
            _report["reputationTrend"] = Flight.Hub.View.ReputationTrendDirection;
            _report["reputationTooltip"] = Flight.Hub.View.ReputationTooltip;
            Check(Flight.Hub.View.ReputationTrendDirection == 1, $"the arrow must point up after the gains (read {Flight.Hub.View.ReputationTrendDirection})");
            Check(Flight.Hub.View.ReputationTooltip is { } tip && tip.Contains("Contract completed", StringComparison.Ordinal), "the tooltip must list the contract's reward");
        });
        BuildStationSteps();
        BuildContractUiSteps(); // plan 484

        // E. A contract left active through a launch: the tracker.
        Do(() =>
        {
            Session.RefreshContractOffers();
            // A new game is offered no science contract (it needs the space milestone), and the first offer of another type has no science line for OnScience to finish: the contract is made here, one result at the home body.
            var homeName = HomeBody().Name ?? "";
            _firstId = Offer(new Contract
            {
                TypeName = ContractTypes.Science,
                Body = homeName,
                Prestige = ContractPrestige.Trivial,
                TitleKey = ContractTextKeys.ScienceSpaceTitle,
                TitleArgs = new() { homeName },
                SynopsisKey = ContractTextKeys.ScienceSpaceSynopsis,
                SynopsisArgs = new() { homeName },
                CompleteKey = ContractTextKeys.ScienceSpaceComplete,
                CompleteArgs = new() { homeName },
                Parameters =
                {
                    new ContractParameter { Id = 1, Kind = ParameterKind.ReturnScience, Body = homeName, Scope = ScienceScope.Space, Count = 1, TitleKey = ContractTextKeys.ScienceSpaceParameter, TitleArgs = new() { homeName } },
                },
                Rewards = new ContractRewards { AdvanceFunds = 1000, RewardFunds = 5000, RewardReputation = 5, FailureReputation = 2 },
            });
            Check(Session.AcceptContract(_firstId) is null, "a science contract must be accepted");
            Flight.Hub!.View.OpenMissionControl(Session, false);
            Session.UnlockAllTech(); // the stock craft needs the research the cheat gives
            Session.UpgradeAllFacilities(); // plan 427: and a building at level 1 allows 30 parts, the Science Jr has 33 (plan 423's figures)
        });
        BuildHubPanelSteps(); // plan 486
        DoThenWait(() => Flight.OpenEditor(CraftFacility.Vab), 2);
        // Plan 2353: the first candidate that loads is the craft (LoadFile is false for a craft with a part the install lacks). A realism install lacks
        // some packs, so without -craft the Science Jr is tried, then the install's Ships/VAB craft in name order.
        Do(() =>
        {
            var editor = Flight.ActiveEditor;
            foreach (var candidate in CraftCandidates())
            {
                if (editor is not null && editor.LoadFile(candidate) && editor.Draft.Entries.Count > 0)
                {
                    _craftChosen = candidate;
                    return;
                }
            }
        });
        WaitUntil(() => Flight.ActiveEditor?.InteriorReady == true, 120, "the assembly building interior");
        WaitSeconds(1.0);
        // Plan 2351: a craft this install cannot build ends here with the editor's reason, not at a launch that times out later.
        Do(() =>
        {
            if (_craftChosen is null)
            {
                Fail($"no craft loaded ({Flight.ActiveEditor?.LastNote ?? "no assembly building"}): pass -craft with a craft this install can build");
                return;
            }
            _report["craft"] = Path.GetFileName(_craftChosen);
            GD.Print($"[Periapsis.Godot] mission-control: craft {Path.GetFileName(_craftChosen)}");
        });
        BuildEditorPanelSteps(); // plan 486
        BuildEditorStationSteps(); // plan 771
        // Plan 644: a rescue accepted in the hub must still have its person out there after the launch.
        Do(() =>
        {
            _rescueId = Offer(NewRescueContract(HomeBody().Name ?? ""));
            Check(Session.AcceptContract(_rescueId) is null, "the rescue must be accepted before the launch");
        });
        Do(() =>
        {
            Session.Funds!.SetBalance(5_000_000.0, FundsReason.Cheat);
            // Plan 426: the stock craft is over the part limit of the first level of the assembly building (plan 417's limits), so the buildings are upgraded first.
            Session.UpgradeAllFacilities();
            var editor = Flight.ActiveEditor!;
            var launched = editor.Launch();
            Check(launched is not null, "Launch must go ahead (" + editor.LastNote + ")");
        });
        WaitUntil(() => Flight is { HubActive: false } && Flight.Session!.VesselCount >= 1 && Flight.FlightHud is not null, 60, "the launch");
        WaitSeconds(3.0);
        Do(() =>
        {
            var index = Session.StrandedVesselIndex(_rescueId);
            _report["rescueAfterLaunch"] = new { index, vessels = Session.VesselCount };
            Check(index >= 0 && Session.VesselCount == 2, $"the rescued person must still be out there after the launch (index {index}, vessels {Session.VesselCount})");
            Check(Session.CancelContract(_rescueId) is null, "the rescue must be given up before the tracker check");
        });
        DoThenWait(() => Press(Flight.FlightHud!.Rail!.ButtonFor(ToolRail.ContractsId)), 4);
        Do(() =>
        {
            var tracker = Flight.FlightHud!.ContractTracker!;
            _report["trackerHeader"] = tracker.HeaderText;
            _report["trackerLines"] = tracker.Lines.ToArray();
            Check(tracker.Visible, "the rail's Contracts tool must open the tracker");
            // The header is the install-independent string of the tracker's own text table (plan 1892: the check expected an old "1 active" wording).
            Check(tracker.HeaderText == Periapsis.Data.Localization.OwnText.Get("#PERI_cw_active_count", "1"), $"the tracker must count the active contract (read '{tracker.HeaderText}')");
            Check(tracker.Lines.Any(l => l.StartsWith("[ ]", StringComparison.Ordinal)), "the tracker must show an open parameter mark");
            Check(Fits(tracker), "the tracker must fit on screen");
            Shot("mc-tracker.png");
            var contract = Session.Contracts!.Book.Find(_firstId)!;
            // A science contract asks for as many different experiments as it has stars (plan 789): one result per experiment.
            for (var result = 0; result < System.Math.Max(1, contract.Parameters[0].Count ?? 1); result++)
                Session.Contracts.OnScience(contract.Body!, contract.Parameters[0].Scope, Session.UniversalTime, null, "harnessExperiment" + result.ToString(System.Globalization.CultureInfo.InvariantCulture));
        });
        DoThenWait(() => { }, 5);
        Do(() =>
        {
            var tracker = Flight.FlightHud!.ContractTracker!;
            Check(tracker.HeaderText == Periapsis.Data.Localization.OwnText.Get("#PERI_cw_none_active"),$"a completed contract must leave the tracker (read '{tracker.HeaderText}')");
            Check(Flight.FlightHud.Rail!.MessageBadgeText is not null, "the completion must raise the unread badge");
            Shot("mc-tracker-done.png");
        });
        BuildFlightPanelSteps(); // plan 486
        BuildStationLineSteps(); // plan 756
        BuildAcceptedStationSteps(); // plan 771
        BuildSurveyConditionSteps(); // plan 900
        BuildFlightMarkerSteps();
        BuildRescueMapSteps(); // plan 644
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
        _report["exitCode"] = _failures.Count == 0 ? 0 : 1; // plan 2353: what the process returns, read from the report alone
        File.WriteAllText(Path.Combine(_outDir, "harness-mission-control.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] mission-control scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
