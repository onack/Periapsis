// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Sim.Save;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 406 (career step 06): science points, diminishing returns and the archive. The rule with hand-computed answers on a made-up experiment first, then the same rule on the install's
/// crew report and goo through a real session: transmit and recover, sandbox, revert, the save round trip, the dialog line and the archive model.
/// </summary>
public class Science406Tests
{
    private readonly ITestOutputHelper _out;

    public Science406Tests(ITestOutputHelper output) => _out = output;

    // A made-up experiment: base 10, cap 20, data scale 2 (a full result is 20 Mits), body multiplier 0.5 (so the subject's cap is 10 and a full result is worth 5), recovery slot 1.
    private static readonly ScienceSubjectValue Probe = new("Probe", 10, 20, 2, 0.5, 1.0);

    private static ScienceLedger Ledger(double reward = 1.0, ScienceSubjectValue? value = null)
    {
        var v = value ?? Probe;
        return new ScienceLedger { Enabled = true, RewardMultiplier = reward, Resolver = (_, _, _) => v };
    }

    private static ScienceEvent Event(ScienceEventKind kind, double mits, string subject = "probe@BodySrfLandedShores", double factor = 1.0) =>
        new(kind, 100.0, "Vessel", "part", subject, "probe", "Body", ScienceSituation.Landed, mits, 0.0, factor);

    // ---- the formula, by hand ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Recovering_the_same_result_again_and_again_earns_less_each_time()
    {
        var ledger = Ledger();
        var gains = new List<ScienceGain>();
        ledger.Gained += gains.Add;
        // cap 10, a full result is 5. Each repeat gets the fraction of the cap not yet earned: 5, 5 x 0.5, 5 x 0.25, 5 x 0.125 ...
        var expected = new[] { 5.0, 2.5, 1.25, 0.625 };
        var balance = 0.0;
        foreach (var e in expected)
        {
            ledger.Record(Event(ScienceEventKind.Recovered, 20));
            balance += e;
            Assert.Equal(balance, ledger.Balance, 9);
        }
        Assert.Equal(9.375, ledger.EarnedOf("probe@BodySrfLandedShores"), 9);
        // Never past the cap, however many.
        for (var i = 0; i < 60; i++)
            ledger.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.True(ledger.Balance <= 10.0 + 1e-9);
        Assert.True(ledger.Balance > 9.99);
        // Each banking reports its points and the new balance (the first two banks).
        Assert.Equal(new[] { 5.0, 2.5 }, gains.Take(2).Select(g => g.Points));
        Assert.Equal(new[] { 5.0, 7.5 }, gains.Take(2).Select(g => g.Balance));
        Assert.All(gains, g => Assert.Equal("Probe", g.Title));
    }

    [Fact]
    public void Transmitting_is_worth_the_scalar_of_the_data_and_the_rest_is_still_there_to_recover()
    {
        var ledger = Ledger();
        ledger.Record(Event(ScienceEventKind.Transmitted, 20, factor: 0.3));
        // 5 x 0.3 = 1.5 earned and banked; the subject has 8.5 of its 10 left.
        Assert.Equal(1.5, ledger.Balance, 9);
        Assert.Equal(1.5, ledger.EarnedOf("probe@BodySrfLandedShores"), 9);
        // The same result recovered after that is worth 5 x (1 - 1.5 / 10) = 4.25.
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(1.5 + 4.25, ledger.Balance, 9);
        // Transmit then recover never makes more than the cap.
        Assert.True(ledger.Balance <= 10.0);
    }

    [Fact]
    public void A_recovery_slot_above_one_is_held_to_what_is_left_of_the_cap()
    {
        var ledger = Ledger(value: Probe with { Recovery = 2.0 });
        // 5 x 2 = 10 is the whole cap in one go.
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(10.0, ledger.Balance, 9);
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(10.0, ledger.Balance, 9);
        // A result worth more than the cap on its own is held to the cap too.
        var big = Ledger();
        big.Record(Event(ScienceEventKind.Recovered, 80, subject: "probe@BodySrfLandedBig"));
        Assert.Equal(10.0, big.Balance, 9);
        // A collected result discovers the subject with nothing earned.
        var collected = Ledger();
        collected.Record(Event(ScienceEventKind.Collected, 20));
        var record = Assert.Single(collected.Subjects);
        Assert.Equal(0.0, record.Earned);
        Assert.Equal("Shores", record.Biome);
        Assert.Equal(0.0, collected.Balance);
    }

    [Fact]
    public void The_reward_multiplier_scales_the_points_and_not_the_progress()
    {
        var ledger = Ledger(reward: 2.0);
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(10.0, ledger.Balance, 9);
        Assert.Equal(5.0, ledger.EarnedOf("probe@BodySrfLandedShores"), 9);
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(15.0, ledger.Balance, 9); // 2.5 x 2 more
        // A preview changes nothing and matches what banking gives.
        var pv = Ledger();
        pv.Record(Event(ScienceEventKind.Recovered, 20));
        var before = pv.Balance;
        var preview = pv.Preview(ScienceEventKind.Recovered, "probe", "Body", ScienceSituation.Landed, "probe@BodySrfLandedShores", 20);
        Assert.Equal(2.5, preview, 9);
        Assert.Equal(before, pv.Balance, 9);
        pv.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(before + preview, pv.Balance, 9);
        // Science stored in a lab is banked whole, without a subject, at the reward multiplier.
        var lab = Ledger(reward: 1.5);
        lab.Record(new ScienceEvent(ScienceEventKind.LabRecovered, 0, "V", "lab", "", "", "", ScienceSituation.Landed, 0.0, 40.0));
        Assert.Equal(60.0, lab.Balance, 9);
        Assert.Empty(lab.Subjects);
    }

    [Fact]
    public void Sandbox_earns_nothing_hides_the_balance_and_still_logs()
    {
        var ledger = Ledger();
        ledger.Enabled = false;
        ledger.Record(Event(ScienceEventKind.Collected, 20));
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        ledger.Add(50);
        Assert.Equal(0.0, ledger.Balance);
        Assert.Empty(ledger.Subjects);
        Assert.Equal(2, ledger.Log.Events.Count);
        Assert.Equal(0.0, ledger.Preview(ScienceEventKind.Recovered, "probe", "Body", ScienceSituation.Landed, "probe@BodySrfLandedShores", 20));
        // The balance never goes negative, and an unknown experiment banks nothing.
        var floor = Ledger();
        floor.Add(3);
        floor.Add(-100);
        Assert.Equal(0.0, floor.Balance);
        floor.Resolver = (_, _, _) => null;
        floor.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(0.0, floor.Balance);
        Assert.Empty(floor.Subjects);
    }

    [Fact]
    public void The_balance_can_live_in_another_state_through_the_small_interface()
    {
        var career = new Holder { Points = 12 };
        var ledger = Ledger();
        ledger.UseBalance(career);
        Assert.Equal(12.0, ledger.Balance);
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        Assert.Equal(17.0, career.Points, 9);
        Assert.Equal(17.0, ledger.Balance, 9);
    }

    private sealed class Holder : IScienceBalance
    {
        public double Points { get; set; }
    }

    // ---- save and revert ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_ledger_round_trips_through_its_file_text_with_progress_and_the_launch_mark()
    {
        var ledger = Ledger();
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        ledger.MarkLaunch();
        ledger.Record(Event(ScienceEventKind.Recovered, 20, subject: "probe@BodyInSpaceLow"));
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        var text = ledger.ToFileText();
        _out.WriteLine(text);

        var loaded = Ledger();
        loaded.LoadFromFileText(text);
        Assert.Equal(ledger.Balance, loaded.Balance, 9);
        Assert.Equal(ledger.Subjects.Count, loaded.Subjects.Count);
        foreach (var r in ledger.Subjects)
            Assert.Equal(r.Earned, loaded.EarnedOf(r.Id), 9);
        Assert.Equal("Shores", loaded.Find("probe@BodySrfLandedShores")!.Biome);
        Assert.Equal(ScienceSituation.Landed, loaded.Find("probe@BodySrfLandedShores")!.Situation);
        Assert.True(loaded.HasLaunchMark);
        // The mark survived the file: the loaded ledger reverts to the same place.
        loaded.RestoreLaunch();
        Assert.Equal(5.0, loaded.Balance, 9);
        Assert.Single(loaded.Subjects);
        // Damaged or missing text gives an empty ledger; a subject with a bad situation is skipped, the rest kept.
        var damaged = Ledger();
        damaged.Record(Event(ScienceEventKind.Recovered, 20));
        damaged.LoadFromFileText("not a config {{{");
        Assert.Equal(0.0, damaged.Balance);
        Assert.Empty(damaged.Subjects);
        damaged.Record(Event(ScienceEventKind.Recovered, 20));
        damaged.LoadFromFileText(null);
        Assert.Equal(0.0, damaged.Balance);
        damaged.LoadFromFileText("PERIAPSIS_SCIENCE_LEDGER\n{\n balance = 7\n SUBJECT\n {\n id = a\n experiment = e\n body = B\n situation = Nowhere\n earned = 1\n }\n SUBJECT\n {\n id = b\n experiment = e\n body = B\n situation = Landed\n biome = \n earned = 2\n }\n}\n");
        Assert.Equal(7.0, damaged.Balance, 9);
        var kept = Assert.Single(damaged.Subjects);
        Assert.Equal("b", kept.Id);
        Assert.Equal(2.0, kept.Earned, 9);
    }

    [Fact]
    public void A_revert_puts_back_the_points_and_the_progress_of_the_launch()
    {
        var ledger = Ledger();
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        ledger.MarkLaunch();
        ledger.Record(Event(ScienceEventKind.Recovered, 20));
        ledger.Record(Event(ScienceEventKind.Recovered, 20, subject: "probe@BodyInSpaceLow"));
        Assert.Equal(12.5, ledger.Balance, 9);
        ledger.RestoreLaunch();
        Assert.Equal(5.0, ledger.Balance, 9);
        Assert.Equal(5.0, ledger.EarnedOf("probe@BodySrfLandedShores"), 9);
        Assert.Null(ledger.Find("probe@BodyInSpaceLow"));
    }

    // ---- the archive model -------------------------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_archive_filters_by_body_situation_experiment_and_what_remains_and_biome_keys_read_as_words()
    {
        var rows = new[]
        {
            new ScienceArchiveRow("a", "Moon", ScienceSituation.InSpaceLow, "", "exp1", "Zed", 5, 10, ""),
            new ScienceArchiveRow("b", "Home", ScienceSituation.Landed, "Shores", "exp1", "Zed", 10, 10, ""),
            new ScienceArchiveRow("c", "Home", ScienceSituation.Landed, "Shores", "exp2", "Alpha", 0, 4, ""),
            new ScienceArchiveRow("d", "Home", ScienceSituation.FlyingLow, "", "exp2", "Alpha", 1, 4, ""),
        };
        var all = ScienceArchiveModel.Apply(rows, ScienceArchiveFilter.All);
        // Body, then situation, then biome, then experiment title.
        Assert.Equal(new[] { "c", "b", "d", "a" }, all.Select(r => r.SubjectId).ToArray());
        Assert.Equal(new[] { "c", "b" }, ScienceArchiveModel.Apply(rows, new ScienceArchiveFilter(Body: "Home", Situation: ScienceSituation.Landed)).Select(r => r.SubjectId).ToArray());
        Assert.Equal(new[] { "c", "d" }, ScienceArchiveModel.Apply(rows, new ScienceArchiveFilter(ExperimentId: "exp2")).Select(r => r.SubjectId).ToArray());
        Assert.Equal(new[] { "c", "d", "a" }, ScienceArchiveModel.Apply(rows, new ScienceArchiveFilter(OnlyRemaining: true)).Select(r => r.SubjectId).ToArray());
        var model = new ScienceArchiveModel(true, 3, all, rows);
        Assert.Equal(16.0, model.TotalEarned, 9);
        Assert.Equal(12.0, model.TotalRemaining, 9);
        Assert.Equal(new[] { "Home", "Moon" }, model.Bodies);
        Assert.Equal(0.5, rows[0].Fraction, 9);
        Assert.Contains("Launch Pad", ScienceArchiveModel.RowText(rows[1] with { Biome = "LaunchPad" }));
        Assert.Equal("Launch Pad", ScienceArchiveModel.BiomeWords("LaunchPad"));
        Assert.Equal("Shores", ScienceArchiveModel.BiomeWords("Shores"));
        Assert.Equal("", ScienceArchiveModel.BiomeWords(""));
    }

    // ---- the install, through a session ------------------------------------------------------------------------------------------

    private static DemoFreePlaySession? Pad(string mode)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        });
        result.Session.GameMode = mode;
        return result.Session;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static string PartOf(DemoFreePlaySession s, int vessel, string partName) =>
        s.World.Vessels[vessel].AssemblyParts!.First(p => p.PartName == partName).PartInstanceId;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_identical_crew_reports_one_after_another_earn_the_cap_once_and_nothing_after()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        Run(s, 1);
        var ledger = s.RealScienceLedger!;
        var def = s.ScienceExperiments!.Find("crewReport")!;
        var multiplier = s.ScienceBodies!.Multiplier("Kerbin", ScienceSituation.Landed);
        var cap = def.ScienceCap * multiplier;
        var pod = PartOf(s, 0, "mk1pod_v2");
        var earned = 0.0;
        for (var i = 0; i < 3; i++)
        {
            Assert.Null(s.RunExperiment(0, pod, 0));
            var data = s.ScienceStateOf(0, pod).Module(0).Data!;
            Assert.Null(s.StartTransmission(0, pod, 0, data));
            Run(s, 40);
            Assert.Null(s.ScienceStateOf(0, pod).Module(0).Data);
            // Hand computation from the file's own numbers: multiplier x Mits / dataScale x (1 - earned / cap), held to what is left. The report's base value equals its cap, so one full
            // report is the whole subject (5 x the pad multiplier) and the repeats are worth nothing.
            var expected = System.Math.Min(cap - earned, multiplier * data.Amount / def.DataScale * (1.0 - earned / cap));
            earned += expected;
            _out.WriteLine("report " + i + ": balance " + ledger.Balance + ", expected earned " + earned + " of cap " + cap);
            Assert.Equal(earned, ledger.Balance, 6);
        }
        Assert.Equal(cap, ledger.Balance, 6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_same_goo_recovered_again_and_again_diminishes_by_the_formula()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        var ledger = s.RealScienceLedger!;
        var def = s.ScienceExperiments!.Find("mysteryGoo")!; // base 10, cap 13: a repeat finds 13 - 10 = 3 of the cap left after the first
        var m = s.ScienceBodies!.Multiplier("Kerbin", ScienceSituation.Landed);
        var recovery = s.ScienceBodies.Find("Kerbin")!.Recovery;
        var cap = def.ScienceCap * m;
        var subject = "mysteryGoo@KerbinSrfLandedLaunchPad";
        var earned = 0.0;
        var gains = new List<double>();
        for (var i = 0; i < 4; i++)
        {
            ledger.Record(new ScienceEvent(ScienceEventKind.Recovered, 0, "V", "p", subject, def.Id, "Kerbin", ScienceSituation.Landed, def.BaseValue * def.DataScale, 0.0));
            var expected = System.Math.Min(cap - earned, m * def.BaseValue * recovery * (1.0 - earned / cap));
            earned += expected;
            gains.Add(expected);
            Assert.Equal(earned, ledger.Balance, 9);
        }
        _out.WriteLine("goo gains " + string.Join(", ", gains) + " of cap " + cap + " (multiplier " + m + ", recovery " + recovery + ")");
        for (var i = 1; i < gains.Count; i++)
            Assert.True(gains[i] < gains[i - 1], "each repeat is worth less");
        Assert.True(ledger.Balance < cap);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_recovering_the_goo_is_worth_the_recovery_slot_and_a_transmitted_one_the_scalar()
    {
        var s = Pad("Career");
        if (s == null)
            return;
        Run(s, 1);
        var ledger = s.RealScienceLedger!;
        var goo = PartOf(s, 0, "GooExperiment");
        var pod = PartOf(s, 0, "mk1pod_v2");
        Assert.Null(s.RunExperiment(0, goo, 0));
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Equal(0.0, ledger.Balance);
        Assert.Equal(2, ledger.Subjects.Count); // discovered, nothing earned yet
        var gooDef = s.ScienceExperiments!.Find("mysteryGoo")!;
        var reportDef = s.ScienceExperiments.Find("crewReport")!;
        var m = s.ScienceBodies!.Multiplier("Kerbin", ScienceSituation.Landed);
        var recovery = s.ScienceBodies.Find("Kerbin")!.Recovery;
        // Transmit the goo first: a 0.3 scalar.
        var gooData = s.ScienceStateOf(0, goo).Module(0).Data!;
        Assert.Null(s.StartTransmission(0, goo, 0, gooData));
        Run(s, 40);
        var viaAntenna = System.Math.Min(gooDef.ScienceCap * m, m * gooData.Amount / gooDef.DataScale * 0.3);
        Assert.Equal(viaAntenna, ledger.Balance, 6);
        // Recover the vessel with the crew report still in the pod: it is worth the recovery slot.
        var before = ledger.Balance;
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        var reportRecovered = System.Math.Min(reportDef.ScienceCap * m, m * reportDef.BaseValue * recovery);
        Assert.Equal(before + reportRecovered, ledger.Balance, 6);
        Assert.Equal(before + reportRecovered, s.ScienceBalance, 6);
        // The gain was announced.
        Assert.Contains(s.Messages.NewestFirst(), msg => msg.Title.StartsWith("Science gained"));
        // The archive lists both subjects with what is earned and what is left.
        var archive = s.BuildScienceArchive();
        Assert.True(archive.Enabled);
        Assert.Equal(2, archive.Rows.Count);
        var goo2 = archive.Rows.Single(r => r.ExperimentId == "mysteryGoo");
        Assert.Equal(viaAntenna, goo2.Earned, 6);
        Assert.Equal(gooDef.ScienceCap * m - viaAntenna, goo2.Remaining, 6);
        Assert.Equal(gooDef.Title, goo2.Experiment);
        Assert.False(string.IsNullOrEmpty(goo2.ResultText));
        Assert.Single(s.BuildScienceArchive(new ScienceArchiveFilter(ExperimentId: "crewReport")).Rows);
        Assert.Contains("Science", archive.Header);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_sandbox_earns_no_points_and_says_so_in_the_dialog_and_the_archive()
    {
        var s = Pad("Sandbox");
        if (s == null)
            return;
        Run(s, 1);
        var pod = PartOf(s, 0, "mk1pod_v2");
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        Assert.Contains("Sandbox", s.BuildScienceDialog(s.PendingScienceDialog!)!.Entries[0].ValueLine);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        Assert.False(s.ScienceEnabled);
        Assert.Equal(0.0, s.ScienceBalance);
        Assert.False(s.BuildScienceArchive().Enabled);
        Assert.Empty(s.BuildScienceArchive().Rows);
        Assert.Single(s.StubLedger!.Events, e => e.Kind == ScienceEventKind.Recovered); // the event still happened
        Assert.DoesNotContain(s.Messages.NewestFirst(), m => m.Title.StartsWith("Science gained"));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_dialog_values_a_repeat_by_what_the_ledger_has_already_earned()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        Run(s, 1);
        var pod = PartOf(s, 0, "mk1pod_v2");
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        var first =s.BuildScienceDialog(s.PendingScienceDialog!)!.Entries[0].ValueLine;
        _out.WriteLine(first);
        Assert.Contains("already earned here", first);
        Assert.Contains(" 0 of ", first);
        // The ledger earns some of the subject; the same dialog now says less is on offer.
        var def = s.ScienceExperiments!.Find("crewReport")!;
        var data = s.ScienceStateOf(0, pod).Module(0).Data!;
        var preview = s.RealScienceLedger!.Preview(ScienceEventKind.Recovered, def.Id, "Kerbin", ScienceSituation.Landed, data.SubjectId, data.Amount);
        s.RealScienceLedger.Record(new ScienceEvent(ScienceEventKind.Recovered, 0, "V", "p", data.SubjectId, def.Id, "Kerbin", ScienceSituation.Landed, data.Amount, 0.0));
        var second = s.BuildScienceDialog(s.PendingScienceDialog!)!.Entries[0].ValueLine;
        _out.WriteLine(second);
        Assert.NotEqual(first, second);
        Assert.True(s.RealScienceLedger.Preview(ScienceEventKind.Recovered, def.Id, "Kerbin", ScienceSituation.Landed, data.SubjectId, data.Amount) < preview);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_points_and_progress_survive_a_save_and_a_resume_and_a_revert_puts_them_back()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        Run(s, 1);
        var ledger = s.RealScienceLedger!;
        var goo = PartOf(s, 0, "GooExperiment");
        // The launch: the ledger is marked as it stands (nothing earned yet).
        s.RecordLaunch("Science Jr.", "x.craft", "text", RevertRecord.VabFacility, SpawnSite.Pad, null);
        Assert.True(ledger.HasLaunchMark);
        Assert.Null(s.RunExperiment(0, goo, 0));
        var data = s.ScienceStateOf(0, goo).Module(0).Data!;
        Assert.Null(s.StartTransmission(0, goo, 0, data));
        Run(s, 40);
        var earned = ledger.Balance;
        Assert.True(earned > 0);
        var subjectId = data.SubjectId;

        // Save, and resume into a fresh session of the same game.
        var text = s.World.ToFlightSaveText();
        Assert.Contains(ScienceLedger.NodeName, text);
        var t = Pad("Science")!;
        Assert.Equal(0.0, t.ScienceBalance);
        FlightResume.Apply(t, text);
        Assert.Equal(earned, t.ScienceBalance, 9);
        Assert.Equal(ledger.EarnedOf(subjectId), t.RealScienceLedger!.EarnedOf(subjectId), 9);
        Assert.True(t.RealScienceLedger.HasLaunchMark);

        // A revert in the resumed session: what the flight earned goes with it.
        t.RestoreLaunchClock(t.Revert!);
        Assert.Equal(0.0, t.ScienceBalance);
        Assert.Null(t.RealScienceLedger.Find(subjectId));
    }
}
