// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Data.Strategies;
using Periapsis.Sim.Career;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 427 (career step 13): the number format and tone, what the top bar shows by mode, the change deltas, the reputation trend, the strategy marker, the editor's strategy note and the career toasts.</summary>
public class CareerUi427Tests
{
    private const string BodiesText = """
        BODY
        {
            id = 10
            name = Star
            mu = 1.17e18
            radius = 2.6e8
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 20
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 8.4e7
            parent = 10
            sma = 1.35e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        """;

    private const string Departments = @"
STRATEGY_DEPARTMENT
{
  name = Finances
  title = Finances
  desc = Money
  headName = Head of Money
}";

    // A converter (funds income turns into reputation) and one that takes 30 % off a launch at full commitment for 6 reputation.
    private const string Strategies = @"
STRATEGY
{
  name = Conv
  title = Conv
  department = Finances
  groupTag = Basic,A
  minLeastDuration = 10
  maxLeastDuration = 20
  minLongestDuration = 100
  maxLongestDuration = 200
  requiredReputationMin = -1000
  requiredReputationMax = -1000
  initialCostFunds = 0
  initialCostReputation = 0
  initialCostScience = 0
  hasFactorSlider = True
  factorSliderDefault = 0.5
  factorSliderSteps = 20
  EFFECT
  {
    name = CurrencyConverter
    input = Funds
    output = Reputation
    minShare = 0.0
    maxShare = 1.0
    minRate = 0.001
    maxRate = 0.002
    AffectReasons = ContractReward
    effectDescription = becomes
  }
}
STRATEGY
{
  name = Plain
  title = Plain
  department = Finances
  groupTag = Misc,D
  minLeastDuration = 60
  maxLeastDuration = 100
  minLongestDuration = 1200
  maxLongestDuration = 1600
  requiredReputationMin = -1000
  requiredReputationMax = -1000
  initialCostFunds = 0
  initialCostReputation = 0
  initialCostScience = 0
  hasFactorSlider = True
  factorSliderSteps = 20
  EFFECT
  {
    name = CurrencyOperation
    currency = Funds
    operation = Multiply
    minValue = 1.00
    maxValue = 0.70
    AffectReasons = VesselRollout
    effectDescription = Off on launches
  }
  EFFECT
  {
    name = CurrencyOperation
    currency = Reputation
    operation = Add
    minValue = -1
    maxValue = -6
    AffectReasons = VesselRollout
    effectDescription = on each discount
  }
}";

    private static (DemoFreePlaySession Session, CareerState State) Session(string mode = GameModeRules.Career)
    {
        var s = TestCraftHelper.CreateSession(bodyId: 20, bodiesConfigText: BodiesText);
        s.GameMode = mode;
        s.Difficulty = DifficultyPresets.ForMode(mode);
        s.ContractCatalogue = ContractsCatalogue.FromText(ContractFixture.CatalogueText, ContractFixture.AgentsText);
        s.StrategyCatalogue = StrategyCatalogue.FromText(Strategies, Departments);
        var state = new CareerState { Funds = 1_000_000 };
        if (GameModeRules.HasFunds(mode))
            s.Funds = new FundsAccount(state, () => s.Difficulty);
        s.BindContracts(state, 5, null);
        s.BindStrategies(state, null);
        if (s.Strategies is { } engine)
        {
            engine.MaxActive = () => 3;
            engine.MaxCommitmentPercent = () => 100.0;
        }
        return (s, state);
    }

    // ---- the format -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_balance_and_a_change_are_written_the_same_everywhere_and_a_tone_is_its_sign()
    {
        Assert.Equal("1,234,568", CareerFormat.Value(CareerCurrency.Funds, 1234567.8));
        Assert.Equal("7.5", CareerFormat.Value(CareerCurrency.Science, 7.5));
        Assert.Equal("1,234.0", CareerFormat.Value(CareerCurrency.Science, 1234.0));
        Assert.Equal("50", CareerFormat.Value(CareerCurrency.Reputation, 49.6));

        // A change keeps its sign and a negligible one reads zero (merged from A_change_keeps_its_sign_and_a_negligible_one_reads_zero).
        Assert.Equal("+1,200", CareerFormat.Delta(CareerCurrency.Funds, 1200.0));
        Assert.Equal("-300", CareerFormat.Delta(CareerCurrency.Funds, -300.0));
        Assert.Equal("+2.5", CareerFormat.Delta(CareerCurrency.Science, 2.5));
        Assert.Equal("-0.5", CareerFormat.Delta(CareerCurrency.Reputation, -0.5));
        Assert.Equal("+4", CareerFormat.Delta(CareerCurrency.Reputation, 4.0));
        Assert.Equal("0", CareerFormat.Delta(CareerCurrency.Funds, 0.3));
        Assert.Equal("0", CareerFormat.Delta(CareerCurrency.Reputation, 0.01));
        Assert.Equal("+1,200 funds", CareerFormat.Amount(CareerCurrency.Funds, 1200.0));

        // The tone of a change is its sign (merged from The_tone_of_a_change_is_its_sign).
        Assert.Equal(CareerTone.Gain, CareerFormat.ToneOf(0.5));
        Assert.Equal(CareerTone.Loss, CareerFormat.ToneOf(-0.5));
        Assert.Equal(CareerTone.Neutral, CareerFormat.ToneOf(0.0));
        Assert.Equal(CareerTone.Neutral, CareerFormat.ToneOf(1e-12));
    }

    // ---- what the bar shows by mode -----------------------------------------------------------------------------------------------

    [Fact]
    public void Sandbox_shows_no_career_element_and_science_shows_science_only_while_career_shows_all_three()
    {
        var state = new CareerState { Funds = 5, Science = 6, Reputation = 7 };
        var summary = CareerSummary.Build(GameModeRules.Sandbox, state, null);
        Assert.False(summary.Any);
        Assert.False(summary.ShowFunds || summary.ShowScience || summary.ShowReputation || summary.ShowStrategies);
        Assert.Equal(CareerTrend.Flat, summary.Trend);
        Assert.Equal("", summary.ReputationTip);
        Assert.Same(CareerSummary.None, CareerSummary.Build(GameModeRules.Career, null, null));

        // Merged from Science_shows_science_only_and_career_shows_all_three.
        var science0 = new CareerState { Funds = 25_000, Science = 3.5, Reputation = 12 };
        var science = CareerSummary.Build(GameModeRules.Science, science0, null);
        Assert.True(science.ShowScience);
        Assert.False(science.ShowFunds);
        Assert.False(science.ShowReputation);
        Assert.Equal(3.5, science.Of(CareerCurrency.Science), 9);
        var career = CareerSummary.Build(GameModeRules.Career, science0, null);
        Assert.True(career.ShowScience && career.ShowFunds && career.ShowReputation);
        Assert.Equal(25_000.0, career.Of(CareerCurrency.Funds), 9);
        Assert.Equal(12.0, career.Of(CareerCurrency.Reputation), 9);
    }

    [Fact]
    public void Reputation_trend_follows_the_last_change_and_the_tip_lists_the_latest_first_and_is_capped_at_the_latest_lines_of_plan_426()
    {
        var state = new CareerState { Reputation = 10 };
        Assert.Equal(CareerTrend.Flat, CareerSummary.Build(GameModeRules.Career, state, null).Trend);
        state.ReputationLog.Add(new ReputationLogEntry { Delta = 3.0, Reason = "ContractReward", Label = "Plant a flag" });
        state.ReputationLog.Add(new ReputationLogEntry { Delta = -2.5, Reason = "ContractFailure", Label = "" });
        var summary = CareerSummary.Build(GameModeRules.Career, state, null);
        Assert.Equal(CareerTrend.Down, summary.Trend);
        var lines = summary.ReputationTip.Split('\n');
        Assert.Equal("Reputation 10", lines[0]);
        Assert.Equal("-2.5  Contract failed", lines[1]);
        Assert.Equal("+3  Contract completed  Plant a flag", lines[2]);
        state.ReputationLog.Add(new ReputationLogEntry { Delta = 1.0, Reason = "Progression", Label = "First orbit" });
        Assert.Equal(CareerTrend.Up, CareerSummary.Build(GameModeRules.Career, state, null).Trend);

        // Merged from The_tip_is_capped_at_the_latest_lines_of_plan_426.
        var capped = new CareerState { Reputation = 0 };
        for (var i = 1; i <= 12; i++)
            capped.ReputationLog.Add(new ReputationLogEntry { Delta = i, Reason = "Cheat", Label = "n" + i });
        var cappedLines = CareerSummary.Build(GameModeRules.Career, capped, null).ReputationTip.Split('\n');
        Assert.Equal(1 + ReputationTrend.TooltipLines, cappedLines.Length);
        Assert.Equal("+12  Debug  n12", cappedLines[1]);
    }

    // ---- the strategy marker ------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_marker_says_converting_for_a_converter_and_strategy_otherwise_and_no_marker_shows_in_a_mode_without_strategies()
    {
        var (session, state) = Session();
        var none = CareerSummary.Build(GameModeRules.Career, state, session.Strategies);
        Assert.False(none.ShowStrategies);
        Assert.Null(session.Strategies!.Activate("Plain", 1.0));
        var plain = CareerSummary.Build(GameModeRules.Career, state, session.Strategies);
        Assert.True(plain.ShowStrategies);
        Assert.False(plain.Converting);
        Assert.Equal("STRATEGY", plain.StrategyCaption);
        Assert.Contains("Plain (100 %)", plain.StrategyTip);
        Assert.Null(session.Strategies.Activate("Conv", 0.5));
        var both = CareerSummary.Build(GameModeRules.Career, state, session.Strategies);
        Assert.True(both.Converting);
        Assert.Equal("CONVERTING x2", both.StrategyCaption);
        Assert.Contains("Conv (50 %)", both.StrategyTip);

        // Merged from A_mode_without_strategies_shows_no_marker_even_with_an_engine_in_force.
        Assert.False(CareerSummary.Build(GameModeRules.Science, state, session.Strategies).ShowStrategies);
        Assert.False(CareerSummary.Build(GameModeRules.Sandbox, state, session.Strategies).Any);
    }

    // ---- the change deltas --------------------------------------------------------------------------------------------------------

    private static CareerSummary Summary(double funds, double science = 0.0, double reputation = 0.0) =>
        CareerSummary.Build(GameModeRules.Career, new CareerState { Funds = funds, Science = science, Reputation = reputation }, null);

    [Fact]
    public void The_first_reading_is_no_change_and_a_change_shows_then_fades_then_goes_and_a_second_change_adds_to_it()
    {
        var tracker = new CareerDeltaTracker();
        tracker.Update(Summary(1000), 0.0);
        Assert.Null(tracker.Delta(CareerCurrency.Funds));
        tracker.Update(Summary(1500), 0.1);
        Assert.Equal(500.0, tracker.Delta(CareerCurrency.Funds)!.Value, 9);
        Assert.Equal(1.0, tracker.Strength(CareerCurrency.Funds), 9);
        tracker.Update(Summary(1500), CareerDeltaTracker.HoldSeconds - 0.01);
        Assert.Equal(1.0, tracker.Strength(CareerCurrency.Funds), 9);
        tracker.Update(Summary(1500), 0.01 + CareerDeltaTracker.FadeSeconds * 0.5);
        Assert.Equal(0.5, tracker.Strength(CareerCurrency.Funds), 1e-6);
        Assert.NotNull(tracker.Delta(CareerCurrency.Funds));
        tracker.Update(Summary(1500), CareerDeltaTracker.FadeSeconds);
        Assert.Null(tracker.Delta(CareerCurrency.Funds));

        // Merged from A_second_change_while_one_shows_adds_to_it_and_restarts_the_hold.
        var second = new CareerDeltaTracker();
        second.Update(Summary(1000), 0.0);
        second.Update(Summary(2200), 0.1);
        second.Update(Summary(1900), 3.0);
        Assert.Equal(900.0, second.Delta(CareerCurrency.Funds)!.Value, 9);
        second.Update(Summary(1900), 3.0);
        Assert.Equal(1.0, second.Strength(CareerCurrency.Funds), 9);
        // A change after the first has expired starts again from zero.
        second.Update(Summary(1900), 3.0);
        second.Update(Summary(1800), 0.1);
        Assert.Equal(-100.0, second.Delta(CareerCurrency.Funds)!.Value, 9);
    }

    [Fact]
    public void Each_currency_has_its_own_delta_and_a_hidden_one_is_forgotten()
    {
        var tracker = new CareerDeltaTracker();
        tracker.Update(Summary(100, 1, 10), 0.0);
        tracker.Update(Summary(100, 4.5, 8), 0.1);
        Assert.Null(tracker.Delta(CareerCurrency.Funds));
        Assert.Equal(3.5, tracker.Delta(CareerCurrency.Science)!.Value, 9);
        Assert.Equal(-2.0, tracker.Delta(CareerCurrency.Reputation)!.Value, 9);
        // A game in another mode hides funds and reputation: the next time they show, their first reading is no change.
        tracker.Update(CareerSummary.Build(GameModeRules.Science, new CareerState { Science = 4.5 }, null), 0.1);
        tracker.Update(Summary(999, 4.5, 8), 0.1);
        Assert.Null(tracker.Delta(CareerCurrency.Funds));
        Assert.Null(tracker.Delta(CareerCurrency.Reputation));
    }

    // ---- the editor's strategy note -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_note_names_the_discount_and_its_price_in_reputation()
    {
        var (session, _) = Session();
        Assert.Null(session.StrategyChargeNote(StrategyReasons.VesselRollout, 10_000.0));
        Assert.Null(session.Strategies!.Activate("Plain", 1.0));
        // The install-shaped fixture: 30 % off a launch at full commitment, 6 reputation on each discount (worked from the file text above).
        Assert.Equal("strategy -30 %, costs 6 reputation", session.StrategyChargeNote(StrategyReasons.VesselRollout, 10_000.0));
        Assert.Null(session.StrategyChargeNote(StrategyReasons.RnDPartPurchase, 10_000.0));
        Assert.Null(session.StrategyChargeNote(StrategyReasons.VesselRollout, 0.0));
    }

    // ---- the toasts ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_toast_qualifies_by_mode_category_and_request_and_is_the_title_and_the_first_line_of_the_body_cut_to_length()
    {
        Assert.False(CareerToasts.Qualifies(GameModeRules.Sandbox, MessageCategory.Contract, MessageSeverity.Good, true));
        Assert.True(CareerToasts.Qualifies(GameModeRules.Career, MessageCategory.Contract, MessageSeverity.Info, false));
        Assert.True(CareerToasts.Qualifies(GameModeRules.Career, MessageCategory.Science, MessageSeverity.Good, false));
        Assert.False(CareerToasts.Qualifies(GameModeRules.Career, MessageCategory.Science, MessageSeverity.Info, false));
        Assert.False(CareerToasts.Qualifies(GameModeRules.Career, MessageCategory.Vessel, MessageSeverity.Good, false));
        Assert.True(CareerToasts.Qualifies(GameModeRules.Career, MessageCategory.Vessel, MessageSeverity.Good, true));
        Assert.True(CareerToasts.Qualifies(GameModeRules.Science, MessageCategory.Science, MessageSeverity.Good, false));

        // Merged from A_toast_is_the_title_and_the_first_line_of_the_body_cut_to_length.
        Assert.Equal("Contract Complete - Reach 70 km.", CareerToasts.Make(MessageSeverity.Good, "Contract Complete", "Reach 70 km.\nSecond line.").Text);
        Assert.Equal("Funds recovered", CareerToasts.Make(MessageSeverity.Good, "Funds recovered", "").Text);
        var cut = CareerToasts.Make(MessageSeverity.Warning, "T", new string('x', 300)).Text;
        Assert.Equal(CareerToasts.MaxLength, cut.Length);
        Assert.EndsWith("...", cut);
    }

    [Fact]
    public void The_session_queues_career_toasts_once_and_only_in_a_career_or_science_game()
    {
        var (career, _) = Session();
        career.PostMessage(MessageCategory.Contract, MessageSeverity.Good, "Contract Complete", "Paid.");
        career.PostMessage(MessageCategory.Vessel, MessageSeverity.Info, "Launch cost: 5 funds", "Funds in hand.", toast: true);
        career.PostMessage(MessageCategory.Vessel, MessageSeverity.Good, "Recovered: A", "Nobody aboard.");
        var toasts = career.TakeCareerToasts();
        Assert.Equal(new[] { "Contract Complete - Paid.", "Launch cost: 5 funds - Funds in hand." }, toasts.Select(t => t.Text).ToArray());
        Assert.Equal(MessageSeverity.Good, toasts[0].Severity);
        Assert.Empty(career.TakeCareerToasts());
        // Every message still reaches the log.
        Assert.Equal(3, career.Messages.Count);

        var (sandbox, _) = Session(GameModeRules.Sandbox);
        sandbox.PostMessage(MessageCategory.Contract, MessageSeverity.Good, "Contract Complete", "Paid.", toast: true);
        Assert.Empty(sandbox.TakeCareerToasts());
        Assert.Equal(1, sandbox.Messages.Count);

        // An unread queue keeps the latest few toasts (merged from An_unread_queue_keeps_the_latest_few_toasts).
        var (queue, _) = Session();
        for (var i = 0; i < 20; i++)
            queue.PostMessage(MessageCategory.Contract, MessageSeverity.Info, "Offer " + i);
        var kept = queue.TakeCareerToasts();
        Assert.Equal(8, kept.Count);
        Assert.Equal("Offer 19", kept[^1].Text);
        Assert.Equal("Offer 12", kept[0].Text);
    }

    [Fact]
    public void The_session_builds_the_bar_from_its_own_accounts()
    {
        var (session, state) = Session();
        state.Science = 2.0;
        var summary = session.BuildCareerSummary();
        Assert.True(summary.ShowFunds && summary.ShowReputation);
        Assert.Equal(1_000_000.0, summary.Funds, 9);
        Assert.Equal(CareerTrend.Flat, summary.Trend);
        session.Reputation!.Add(5.0, ReputationReason.Cheat, "t", scale: false);
        Assert.Equal(CareerTrend.Up, session.BuildCareerSummary().Trend);
        var (sandbox, _) = Session(GameModeRules.Sandbox);
        Assert.False(sandbox.BuildCareerSummary().Any);
    }
}
