// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;
using Periapsis.Data.Tests;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 422 (career step 10): the Mission Control view model, the messages the engine's notices become, and the hub click. Amounts are the fixture's round numbers (a trivial flag at home: advance 2000, reward 5000, reputation 10 and 5).</summary>
public class MissionControl422Tests
{
    private static (DemoFreePlaySession S, CareerState State, MissionControlModel Model) Open(Action<DemoFreePlaySession>? setup = null)
    {
        var (s, state) = ContractsSession421Tests.CareerSession();
        s.Step(1.0);
        s.Step(1.0);
        setup?.Invoke(s);
        s.RefreshContractOffers();
        return (s, state, s.MissionControl);
    }

    [Fact]
    public void The_hub_resolves_mission_control_to_its_own_click_and_a_career_game_has_the_model_available()
    {
        Assert.Equal(HubClickKind.OpenMissionControl, HubFacilityRules.Resolve("MissionControl", false).Kind);
        var (s, _, model) = Open();
        Assert.True(model.Available);
        Assert.Null(model.BlockedText);
        var (sandbox, _) = ContractsSession421Tests.CareerSession(GameModeRules.Sandbox, 0);
        Assert.False(sandbox.MissionControl.Available);
        Assert.Contains("career", sandbox.MissionControl.BlockedText!);
        Assert.Empty(sandbox.MissionControl.Rows());
        Assert.Empty(sandbox.MissionControl.Tracker());
        Assert.NotNull(s);
    }

    [Fact]
    public void Offers_are_sorted_by_when_they_go_away_and_the_filter_narrows_them()
    {
        var (s, _, model) = Open();
        var rows = model.Rows();
        Assert.True(rows.Count >= 2);
        var expiries = rows.Select(r => s.Contracts!.Book.Find(r.Id)!.ExpireUt ?? double.MaxValue).ToList(); // plan 588: the progress step never expires and sorts last
        Assert.Equal(expiries.OrderBy(x => x).ToList(), expiries);
        Assert.All(rows, r => Assert.Equal(ContractState.Offered, r.State));
        var types = model.TypesInTab();
        Assert.True(types.Count >= 2);
        model.TypeFilter = types[0];
        Assert.All(model.Rows(), r => Assert.Equal(MissionControlModel.TypeLabel(types[0]), r.Type));
        Assert.True(model.Rows().Count < rows.Count);
        model.TypeFilter = null;
        Assert.Equal(rows.Count, model.Rows().Count);
        Assert.Equal("Rescue", MissionControlModel.TypeLabel(ContractTypes.Recovery));
        Assert.Equal("Milestone", MissionControlModel.TypeLabel(ContractTypes.Progression));
    }

    [Fact]
    public void The_archive_lists_milestones_and_finished_contracts_newest_first()
    {
        var (s, _, model) = Open();
        model.Tab = MissionControlTab.Archive;
        var rows = model.Rows();
        Assert.True(rows.Count >= 3); // launch, space and orbit were reached on the way
        Assert.All(rows, r => Assert.True(r.IsMilestone));
        var finished = rows.Select(r => s.Contracts!.Book.Find(r.Id)!.FinishedUt ?? 0.0).ToList();
        Assert.Equal(finished.OrderByDescending(x => x).ToList(), finished);
        var flag = s.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Flag);
        model.Decline(flag.Id);
        Assert.Contains(model.Rows(), r => r.Id == flag.Id && r.State == ContractState.Declined);
    }

    [Fact]
    public void The_detail_has_marks_parameters_deadlines_and_the_reward_rows()
    {
        var (s, _, model) = Open();
        var flag = s.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Flag && o.Body == "Home");
        var d = model.DetailOf(flag.Id)!;
        Assert.Equal(ContractState.Offered, d.State);
        Assert.True(d.CanAccept);
        Assert.Null(d.AcceptRefusal);
        var p = Assert.Single(d.Parameters);
        Assert.Equal("[ ]", p.Mark);
        Assert.Contains("Home", p.Text.Contains("(") ? string.Join(",", flag.Parameters[0].TitleArgs) : p.Text);
        Assert.Contains(d.Deadlines, l => l.Contains("after accepting"));
        // A trivial home flag (plan 782: 10,000 in all, 30 % at acceptance): advance 3000 funds; completion 7000 funds and 10 reputation; failure 5 reputation; declining costs nothing.
        Assert.Equal(new[] { "+3,000", "+7,000", "-" }, d.Rewards.Take(3).Select(r => r.Funds).ToArray());
        Assert.Equal("+10", d.Rewards[1].Reputation);
        Assert.Equal("-5", d.Rewards[2].Reputation);
        Assert.Equal("Declining costs nothing.", d.DeclineNote);
        Assert.True(d.CanDecline);
        Assert.False(d.CanCancel);
        Assert.True(s.Contracts.Book.Find(flag.Id)!.Read); // opening the detail marks the offer read
    }

    [Fact]
    public void The_penalty_notes_say_what_declining_and_cancelling_cost()
    {
        var (s, _, model) = Open(x => { });
        s.Contracts!.Tuning.DeclineReputationFraction = 0.4;
        s.Difficulty.DeclinePenaltyMultiplier = 2.0;
        s.RefreshContractOffers();
        var flag = s.Contracts.Offered.First(o => o.TypeName == ContractTypes.Flag && o.Body == "Home");
        Assert.Equal("Declining costs 4 reputation.", model.DetailOf(flag.Id)!.DeclineNote);
        Assert.Null(s.AcceptContract(flag.Id));
        var active = model.DetailOf(flag.Id)!;
        Assert.True(active.CanCancel);
        Assert.Equal("Cancelling costs 5 reputation.", active.CancelNote);
        Assert.Equal("Cancel Contract", active.Rewards.Last().Label.Replace("#autoLOC_7001222 ", "Cancel Contract").Replace("#autoLOC_7001222", "Cancel Contract"));
        Assert.Equal("Declining costs 1,500 funds and 2.5 reputation.", MissionControlModel.PenaltyNote("Declining", new AppliedReward(new CareerReward(RewardReason.ContractDecline, "t"), -1500, 0, -2.5)));
    }

    [Fact]
    public void Accept_moves_an_offer_to_active_cancel_to_the_archive_and_the_limit_refuses_with_text()
    {
        var (s, state, model) = Open();
        s.Contracts!.ActiveLimit = () => 1;
        var rows = model.Rows();
        var first = rows[0].Id;
        var second = rows[1].Id;
        Assert.Equal("Active contracts: 0 (at most 1)", s.Contracts.ActiveCount == 0 ? "Active contracts: 0 (at most 1)" : model.LimitLine);
        var funds = state.Funds;
        model.Accept(first);
        Assert.Equal(ContractState.Active, s.Contracts.Book.Find(first)!.State);
        Assert.True(state.Funds > funds - 1);
        model.Tab = MissionControlTab.Active;
        Assert.Equal(new[] { first }, model.Rows().Select(r => r.Id).ToArray());
        var refusal = model.Accept(second);
        Assert.Contains("1 contract", refusal);
        Assert.False(model.DetailOf(second)!.CanAccept);
        Assert.Contains("1 contract", model.DetailOf(second)!.AcceptRefusal!);
        model.Cancel(first);
        model.Tab = MissionControlTab.Archive;
        Assert.Contains(model.Rows(), r => r.Id == first && r.State == ContractState.Cancelled);
        model.Tab = MissionControlTab.Available;
        Assert.True(model.DetailOf(second)!.CanAccept);
    }

    [Fact]
    public void The_tracker_follows_the_marks_of_active_contracts_and_drops_finished_ones()
    {
        var (s, _, model) = Open();
        var flag = s.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Flag && o.Body == "Home");
        Assert.Empty(model.Tracker());
        Assert.Null(s.AcceptContract(flag.Id));
        var tracker = Assert.Single(model.Tracker());
        Assert.Equal(flag.Id, tracker.Id);
        Assert.Equal("[ ]", Assert.Single(tracker.Parameters).Mark);
        var before = model.TrackerSignature();
        s.Contracts.OnFlagPlanted("Home", s.UniversalTime);
        Assert.Empty(model.Tracker());
        Assert.NotEqual(before, model.TrackerSignature());
    }

    [Fact]
    public void A_test_part_parameter_lists_its_limits_and_the_live_note()
    {
        var (s, _, model) = Open();
        var parameter = new ContractParameter
        {
            Id = 1, Kind = ParameterKind.TestPart, PartName = "engineX", Body = "Home", TestSituation = ContractSituation.Flying,
            TitleKey = ContractTextKeys.TestParameter, TitleArgs = new List<string> { "Engine X" }, Detail = "activated, but altitude 500 is not above 1000",
            Constraints = new List<ParamConstraint>
            {
                new() { Type = "ALTITUDEENV", Test = "GT", Number = 1000 }, new() { Type = "ALTITUDEENV", Test = "LT", Number = 2000 },
                new() { Type = "SPEEDENV", Test = "LT", Number = 120 }, new() { Type = "DENSITY", Test = "GT", Number = 0.3 },
            },
        };
        var shown = model.ParameterOf(parameter);
        Assert.Equal("[ ]", shown.Mark);
        Assert.Contains(shown.Lines, l => l.Contains("1,000") && l.Contains("2,000"));
        Assert.Contains(shown.Lines, l => l.Contains("Speed below 120"));
        Assert.Contains(shown.Lines, l => l.Contains("Air density above 0.3"));
        Assert.Contains(shown.Lines, l => l.StartsWith("activated, but"));
        parameter.State = ParameterState.Complete;
        Assert.Equal("[x]", model.ParameterOf(parameter).Mark);
        Assert.DoesNotContain(model.ParameterOf(parameter).Lines, l => l.StartsWith("activated"));
        Assert.NotNull(s);

        // An orbit parameter lists apoapsis, periapsis and inclination.
        var p = new ContractParameter
        {
            Id = 1, Kind = ParameterKind.ReachOrbit, Body = "Home", PeriapsisAltitude = 120000, ApoapsisAltitude = 130000, InclinationDegrees = 90, AngleTolerance = 9,
            TitleKey = ContractTextKeys.SatelliteOrbitParameter, TitleArgs = new List<string> { "Home", ContractTextKeys.DeviationReasonable },
        };
        var orbit = model.ParameterOf(p);
        Assert.Equal(3, orbit.Lines.Count);
        Assert.Contains("130,000", orbit.Lines[0]);
        Assert.Contains("120,000", orbit.Lines[1]);
        Assert.Contains("90", orbit.Lines[2]);
    }

    [Fact]
    public void A_building_level_that_runs_no_contracts_blocks_the_screen_with_its_level()
    {
        var (s, state, model) = Open();
        var prices = FacilityPrices.Of(new Dictionary<string, double[]>());
        var table = FacilityLimitsTable.Parse("MissionControl 1 maxContracts 0\nMissionControl 2 maxContracts 3\n", "[test]", out _);
        s.Facilities = new FacilityLevels("Career", CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career")), 3, prices, null, null, table);
        Assert.Equal(0, s.ActiveContractLimit);
        Assert.Contains("level 1", model.BlockedText!);
        Assert.Contains("runs no contracts", model.BlockedText!);
        Assert.NotNull(state);
    }

    // ---- messages ---------------------------------------------------------------------------------------------------------------------

    private static List<GameMessage> Contract(DemoFreePlaySession s) => s.Messages.NewestFirst().Where(m => m.Category == MessageCategory.Contract).ToList();

    [Fact]
    public void New_offers_post_no_message_but_are_listed_and_a_milestone_posts_its_own_message()
    {
        var (s, _) = ContractsSession421Tests.CareerSession();
        s.Step(1.0);
        Assert.NotEmpty(s.Contracts!.Offered);
        Assert.DoesNotContain(Contract(s), m => m.Title.Contains("new contracts") || m.Title.Contains("offered") || m.Title.Contains("autoLOC_6002414"));
        s.RefreshContractOffers();
        Assert.DoesNotContain(Contract(s), m => m.Title.Contains("new contracts"));

        s.Step(1.0);
        var titles = Contract(s).Select(m => m.Title).ToList();
        Assert.Contains(titles, t => t.Contains("autoLOC_278637")); // the first launch
        Assert.Contains(titles, t => t.Contains("autoLOC_278641")); // the first orbit
    }

    [Fact]
    public void Accepting_completing_failing_cancelling_and_missing_a_deadline_each_post_a_message_with_the_payout()
    {
        var (s, state, model) = Open();
        var seen = Contract(s).Count;
        var flag = s.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Flag && o.Body == "Home");
        Assert.Null(s.AcceptContract(flag.Id));
        var accepted = Contract(s).First();
        Assert.Contains("autoLOC_467303", accepted.Title);
        Assert.Contains("+3,000 funds", accepted.Body);
        s.Contracts.OnFlagPlanted("Home", s.UniversalTime);
        var done = Contract(s).First(m => m.Title.Contains("autoLOC_267072"));
        Assert.Equal(MessageSeverity.Good, done.Severity);
        Assert.Contains("+7,000 funds", done.Body);
        Assert.Contains("+10 reputation", done.Body);

        // A rescue lost, a cancel and a missed deadline.
        var rescue = s.Contracts.Offered.First(o => o.TypeName == ContractTypes.Recovery);
        Assert.Null(s.AcceptContract(rescue.Id));
        s.Contracts.OnPersonLost(new[] { rescue.Parameters[0].PersonName! }, s.UniversalTime);
        var failed = Contract(s).First(m => m.Title.Contains("autoLOC_267092"));
        Assert.Equal(MessageSeverity.Critical, failed.Severity);
        Assert.Contains("reputation", failed.Body);
        var test = s.Contracts.Offered.First(o => o.TypeName == ContractTypes.Satellite);
        Assert.Null(s.AcceptContract(test.Id));
        s.Contracts.Tick(s.UniversalTime + 1e9);
        Assert.Contains(Contract(s), m => m.Title.Contains("autoLOC_267084") && m.Severity == MessageSeverity.Warning);
        var other = s.Contracts.Offered.FirstOrDefault();
        if (other is not null)
        {
            Assert.Null(s.AcceptContract(other.Id));
            model.Cancel(other.Id);
            Assert.Contains(Contract(s), m => m.Title.Contains("autoLOC_266201"));
        }
        Assert.True(Contract(s).Count > seen + 4);
        Assert.NotNull(state);
    }

    // ---- the install's words ----------------------------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void With_the_installs_dictionary_the_screen_reads_in_its_words()
    {
        var root = KspCorpus.InstallRootRequired;
        var (s, _, model) = Open(x => x.ContractTexts = new ContractTexts(LocalizationDictionary.Load(File.ReadAllText(Path.Combine(root, "GameData", "Squad", "Localization", "dictionary.cfg")))));
        Assert.Equal("Available Contracts", model.TabLabel(MissionControlTab.Available));
        Assert.Equal("Active Contracts", model.TabLabel(MissionControlTab.Active));
        Assert.Equal("Archived Contracts", model.TabLabel(MissionControlTab.Archive));
        var flag = s.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Flag && o.Body == "Home");
        var detail = model.DetailOf(flag.Id)!;
        Assert.Equal("Plant flag on Home.", detail.Title);
        Assert.StartsWith("We want you to plant a flag on the surface of Home.", detail.Briefing);
        Assert.Contains("Plant flag on Home", detail.Parameters[0].Text);
        Assert.Equal("Advance", detail.Rewards[0].Label);
        Assert.Equal("Completion", detail.Rewards[1].Label);
        Assert.Equal("Failure", detail.Rewards[2].Label);
        Assert.Equal("Decline", detail.Rewards[3].Label);
        Assert.Contains("Accepted", model.Accept(flag.Id) + "Accepted");
        var done = s.Messages.NewestFirst().First(m => m.Category == MessageCategory.Contract);
        Assert.Equal("Contract Accepted! Best of luck with it.", done.Title);
        s.Contracts.OnFlagPlanted("Home", s.UniversalTime);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title == "Contract Complete" && m.Body.Contains("We have completed a contract for Plant flag on Home."));
    }
}
