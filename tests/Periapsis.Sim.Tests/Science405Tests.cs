// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Science;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 405 (career step 05): experiments, data, transmit and recover. The rules with hand-computed answers first, then the install-backed flights:
/// a crew report and the goo on the pad, transmit, recover, a person's report and a person carrying data to a craft.
/// </summary>
public class Science405Tests
{
    private readonly ITestOutputHelper _out;

    public Science405Tests(ITestOutputHelper output) => _out = output;

    // ---- rules --------------------------------------------------------------------------------------------------------------------

    private static ExperimentDefinition Definition(string results) =>
        ExperimentCatalogue.FromText(
            "EXPERIMENT_DEFINITION\n{\n id = probe\n baseValue = 10\n scienceCap = 13\n dataScale = 2\n situationMask = 63\n biomeMask = 7\n RESULTS\n {\n" + results + " }\n}\n").All[0];

    [Fact]
    public void A_state_round_trips_through_its_text_with_awkward_characters()
    {
        var d = new ScienceData("probe@BodySrfLandedLaunchPad", "probe", "A;B|C,D=E%F", 12.5, 0.25, 0.3, "#autoLOC_1", "Body", ScienceSituation.Landed);
        var d2 = d with { SubjectId = "probe@BodyInSpaceLow", Situation = ScienceSituation.InSpaceLow, Amount = 3 };
        var state = new PartScienceState(
            new[] { new ExperimentModuleState(0, true, false, d), new ExperimentModuleState(2, true, true, null) },
            new[] { d2 }, new LabState(true, 41.5, 7.25));
        var text = ScienceStateCodec.Format(state);
        var back = ScienceStateCodec.Parse(text)!;
        Assert.Equal(2, back.Experiments.Count);
        Assert.Equal(d, back.Module(0).Data);
        Assert.True(back.Module(2).Inoperable);
        Assert.Equal(d2, Assert.Single(back.Stored));
        Assert.True(back.Lab!.Running);
        Assert.Equal(41.5, back.Lab.StoredScience, 9);
        Assert.Null(ScienceStateCodec.Parse(""));
        Assert.Null(ScienceStateCodec.Parse(ScienceStateCodec.Format(PartScienceState.Empty)));
        // Dropping a default module state keeps the part state sparse.
        var withData = PartScienceState.Empty.WithModule(new ExperimentModuleState(0, true, false, null));
        Assert.False(withData.IsEmpty);
        Assert.True(withData.WithModule(new ExperimentModuleState(0, false, false, null)).IsEmpty);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_result_text_is_the_most_specific_key_without_regard_to_case_then_default()
    {
        var def = Definition(
            "  default = #d\n  BodySrfLandedLaunchpad = #pad\n  BodySrfLanded = #landed\n  BodyInSpace = #space\n  BodyFlyingLowShores = #shore1\n  BodyFlyingLowShores = #shore2\n");
        string? Pick(ScienceSituation s, string? biome) => ScienceResultText.Pick(def, new ScienceSubject("probe", "Body", s, biome));
        Assert.Equal("#pad", Pick(ScienceSituation.Landed, "LaunchPad")); // the pad is Launchpad in the file, LaunchPad in the map
        Assert.Equal("#landed", Pick(ScienceSituation.Landed, "Desert"));
        Assert.Equal("#landed", Pick(ScienceSituation.Landed, null));
        Assert.Equal("#space", Pick(ScienceSituation.InSpaceLow, null)); // the coarse key serves both space situations
        Assert.Equal("#space", Pick(ScienceSituation.InSpaceHigh, null));
        Assert.Equal("#d", Pick(ScienceSituation.Splashed, "Water"));
        var shore = Pick(ScienceSituation.FlyingLow, "Shores");
        Assert.Contains(shore, new[] { "#shore1", "#shore2" });
        Assert.Equal(shore, Pick(ScienceSituation.FlyingLow, "Shores")); // stable for a subject
        Assert.Null(ScienceResultText.Pick(Definition("  BodyMun = #x\n"), new ScienceSubject("probe", "Body", ScienceSituation.Landed, null)));
    }

    private static ScienceExperimentModule Module(int internalMask, int externalMask, bool masks = true) =>
        new(0, "probe", 0.3, true, internalMask, externalMask, null, true, true, false, null, 0, null, HasUsageMasks: masks);

    [Fact]
    public void Usage_masks_decide_who_can_run_an_experiment()
    {
        var crewReport = Module(5, -1); // the pods' crew report
        Assert.Equal("needs a crew member aboard", ScienceUsage.InternalRefusal(crewReport, 0));
        Assert.Null(ScienceUsage.InternalRefusal(crewReport, 1));
        Assert.Null(ScienceUsage.ExternalRefusal(crewReport));
        var probeScan = Module(1, 8); // the probe-class experiments
        Assert.Null(ScienceUsage.InternalRefusal(probeScan, 0));
        Assert.Null(ScienceUsage.ExternalRefusal(probeScan));
        Assert.Equal("cannot be run from outside", ScienceUsage.ExternalRefusal(Module(1, 0)));
        Assert.Equal("cannot be run from inside", ScienceUsage.InternalRefusal(Module(0, 8), 3));
        Assert.Null(ScienceUsage.InternalRefusal(Module(0, 0, masks: false), 0)); // a person's own modules state none
    }

    [Fact]
    public void Transmitting_costs_packets_charge_and_time_from_the_antenna()
    {
        var antenna = new DataTransmitterModule(0, "DIRECT", 0.6, 2, 12.0, "ElectricCharge", 500000, 0);
        var cost = ScienceTransmission.Cost(10, antenna);
        Assert.Equal(5, cost.Packets);
        Assert.Equal(60.0, cost.ChargeUnits, 9);
        Assert.Equal(3.0, cost.Seconds, 9);
        Assert.Equal(6, ScienceTransmission.Cost(10.5, antenna).Packets); // a part packet is a packet
        Assert.False(ScienceTransmission.Cost(10, antenna with { PacketSizeMits = 0 }).IsPossible);
        Assert.Equal(2.0 / 0.6, antenna.MitsPerSecond, 9);
        Assert.Equal(6.0, antenna.ResourcePerMit, 9);
    }

    [Fact]
    public void The_value_estimate_is_capped_and_scaled_by_the_transmit_scalar()
    {
        var def = Definition("");
        // base 10, cap 13: a multiplier of 2 would give 20, capped to 13.
        var table = new BodyScienceTable(new Dictionary<string, BodyScienceValues>
        {
            ["Body"] = new("Body", 2, 1, 1, 1, 1, 1, 1.5, 18000, 100000),
            ["Moon"] = new("Moon", 0.5, 1, 1, 1, 1, 1, 1.5, 18000, 100000),
        });
        Assert.Equal(13.0, ScienceValueEstimate.Base(def, table, "Body", ScienceSituation.Landed), 9);
        Assert.Equal(5.0, ScienceValueEstimate.Base(def, table, "Moon", ScienceSituation.Landed), 9);
        Assert.Equal(7.5, ScienceValueEstimate.Recovered(def, table, "Moon", ScienceSituation.Landed), 9); // 5 x 1.5
        Assert.Equal(13.0, ScienceValueEstimate.Recovered(def, table, "Body", ScienceSituation.Landed), 9);
        Assert.Equal(1.5, ScienceValueEstimate.Transmitted(def, table, "Moon", ScienceSituation.Landed, 0.3), 9); // 5 x 0.3
        Assert.Equal(5.0, ScienceValueEstimate.Transmitted(def, table, "Moon", ScienceSituation.Landed, 0.3, labBoost: 1.0), 9); // a finished lab lifts it to the full value
        // The stub ledger totals what it is told.
        var stub = new StubScienceLedger();
        ScienceEvent E(ScienceEventKind k, double mits, double v) => new(k, 0, "V", "p", "s", "e", "B", ScienceSituation.Landed, mits, v);
        stub.Record(E(ScienceEventKind.Collected, 10, 0));
        stub.Record(E(ScienceEventKind.Transmitted, 10, 3));
        stub.Record(E(ScienceEventKind.Recovered, 8, 5));
        stub.Record(E(ScienceEventKind.LabRecovered, 0, 20));
        Assert.Equal(4, stub.Events.Count);
        Assert.Equal(3.0, stub.TransmittedValue, 9);
        Assert.Equal(10.0, stub.TransmittedMits, 9);
        Assert.Equal(25.0, stub.RecoveredValue, 9);
        Assert.Equal(8.0, stub.RecoveredMits, 9);
    }

    [Fact]
    public void The_lab_works_faster_with_higher_level_scientists_and_turns_data_into_science()
    {
        // Plan 791 [P] wiki: each scientist adds the share of their level; 5 science per data (the full wiki numbers are in Science405LabTests).
        Assert.True(ScienceLabRules.DataUsed(100, new[] { 5 }, 1000) > ScienceLabRules.DataUsed(100, new[] { 1 }, 1000));
        Assert.Equal(ScienceLabRules.DataUsed(100, new[] { 2, 3 }, 1000), ScienceLabRules.DataUsed(100, new[] { 3, 2 }, 1000), 12);
        Assert.Equal(50.0, ScienceLabRules.ScienceFor(10), 9);
    }

    // ---- install-backed: the flights ----------------------------------------------------------------------------------------------

    private static DemoFreePlaySession? Pad(string craft, bool runway = false)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", runway ? "SPH" : "VAB", craft),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, RequestRunway = runway,
        });
        return result.Session;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static string PartOf(DemoFreePlaySession s, int vessel, string partName) =>
        s.World.Vessels[vessel].AssemblyParts!.First(p => p.PartName == partName).PartInstanceId;

    private static string RunAction(string module) => DemoFreePlaySession.ActionScienceRunPrefix + module;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_crew_report_and_the_goo_on_the_pad_give_distinct_subjects_and_texts()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 2);
        var pod = PartOf(s, 0, "mk1pod_v2");
        var goo = PartOf(s, 0, "GooExperiment");
        var report = s.ScienceExperiments!.Find("crewReport")!;
        var gooDef = s.ScienceExperiments.Find("mysteryGoo")!;

        Assert.Null(s.ExecuteAction(0, pod, RunAction("0")));
        Assert.Null(s.ExecuteAction(0, goo, RunAction("0")));
        var podData = s.ScienceStateOf(0, pod).Module(0).Data!;
        var gooData = s.ScienceStateOf(0, goo).Module(0).Data!;
        _out.WriteLine(podData.SubjectId + " / " + gooData.SubjectId);
        Assert.Equal("crewReport@KerbinSrfLandedLaunchPad", podData.SubjectId);
        Assert.Equal("mysteryGoo@KerbinSrfLandedLaunchPad", gooData.SubjectId);
        Assert.NotEqual(podData.SubjectId, gooData.SubjectId);
        // Amount is baseValue x dataScale from the file: 5 x 1 and 10 x 1.
        Assert.Equal(report.BaseValue * report.DataScale, podData.Amount, 9);
        Assert.Equal(gooDef.BaseValue * gooDef.DataScale, gooData.Amount, 9);
        Assert.Equal(0.3, gooData.TransmitScalar, 9); // the goo's xmitDataScalar from its cfg
        Assert.Equal(1.0, podData.TransmitScalar, 9);
        // Result texts come from the install's RESULTS (pad key for the crew report, default for the goo), resolved through the dictionary.
        Assert.StartsWith("#autoLOC_", podData.ResultKey);
        // Plan 648: running opens no dialog (a notification instead); "Review data" on each part does.
        Assert.Null(s.PendingScienceDialog);
        Assert.Null(s.ExecuteAction(0, pod, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        Assert.Null(s.ExecuteAction(0, goo, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        var pending = s.PendingScienceDialog!;
        var model = s.BuildScienceDialog(pending)!;
        Assert.Equal(report.Title, model.Entries[0].Title);
        Assert.Equal("We don't seem to be moving very fast right now.", model.Entries[0].ResultText);
        Assert.Contains("Kerbin, landed, LaunchPad", model.Entries[0].SubjectLine);
        Assert.Contains("5 Mits", model.Entries[0].DataLine);
        Assert.Equal(new[] { "keep", "transmit", "reset" }, model.Entries[0].Buttons.Select(b => b.Id).Take(3));
        s.DismissScienceDialog();
        Assert.Equal(goo, s.PendingScienceDialog!.PartId);
        Assert.False(string.IsNullOrEmpty(s.BuildScienceDialog(s.PendingScienceDialog)!.Entries[0].ResultText));

        // Used experiments say so: the goo cannot run twice, the crew report holds its result until it is dealt with.
        Assert.Equal(ActionText.HoldsResult, s.ExperimentRunRefusal(0, goo, 0));
        Assert.StartsWith("You already have", s.ExperimentRunRefusal(0, pod, 0)); // plan 760: one report per situation
        Assert.Equal(2, s.StubLedger!.Events.Count(e => e.Kind == ScienceEventKind.Collected));

        // In orbit the same experiments file under another subject.
        var home = s.DebugBodies().First(b => b.Name == "Kerbin");
        Assert.Null(s.ResetExperiment(0, pod, 0)); // a rerunnable experiment resets from inside
        Assert.True(s.DebugSetCircularOrbit(home.Id, 100_000, out var message), message);
        Run(s, 1);
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Equal("crewReport@KerbinInSpaceLow", s.ScienceStateOf(0, pod).Module(0).Data!.SubjectId);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_goo_cannot_be_reset_from_inside_and_the_crew_report_needs_a_crew()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        var goo = PartOf(s, 0, "GooExperiment");
        Assert.Null(s.RunExperiment(0, goo, 0));
        Assert.Equal(ActionText.NeedsPersonOutside, s.ExperimentResetRefusal(0, goo, 0));
        // Outside the crew-report rule: no crew aboard, no report.
        var thermometer = PartOf(s, 0, "sensorThermometer");
        Assert.Null(s.RunExperiment(0, thermometer, 0)); // probe-class: no crew needed
        Assert.Contains("temperatureScan@KerbinSrfLandedLaunchPad", s.ScienceStateOf(0, thermometer).Module(0).Data!.SubjectId);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_transmitting_charges_the_packets_scales_by_the_scalar_and_empties_the_goo()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        var goo = PartOf(s, 0, "GooExperiment");
        Assert.Null(s.RunExperiment(0, goo, 0));
        var data = s.ScienceStateOf(0, goo).Module(0).Data!;
        Assert.Null(s.TransmitRefusal(0, data));
        var before = s.World.Vessels[0].Inventory!.PoolElectricCharge;
        Assert.Null(s.StartTransmission(0, goo, 0, data));
        Assert.Equal("already transmitting", s.TransmitRefusal(0, data));
        Assert.Equal(1, s.ScienceTransmissionsInProgress);
        // The data stays where it is while the packets go out.
        Run(s, 0.5);
        Assert.NotNull(s.ScienceStateOf(0, goo).Module(0).Data);
        Run(s, 30);
        Assert.Null(s.ScienceStateOf(0, goo).Module(0).Data);
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        var spent = before - s.World.Vessels[0].Inventory!.PoolElectricCharge;
        _out.WriteLine("charge spent " + spent);
        Assert.True(spent >= 10 * 5.9 - 1.0, "five or more packets paid: " + spent); // 6 EC per Mit at the least of the stock antennas (12 per 2 Mits)
        var sent = s.StubLedger!.Events.Single(e => e.Kind == ScienceEventKind.Transmitted);
        Assert.Equal(10.0, sent.DataMits, 9);
        var gooDef = s.ScienceExperiments!.Find("mysteryGoo")!;
        var multiplier = s.ScienceBodies!.Multiplier("Kerbin", ScienceSituation.Landed);
        Assert.Equal(System.Math.Min(gooDef.ScienceCap, gooDef.BaseValue * multiplier) * 0.3, sent.ValueEstimate, 9);
        // The goo is spent, not ready: it needs a person outside to reset it.
        Assert.Equal(ActionText.ResetFirst, s.ExperimentRunRefusal(0, goo, 0));
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmitted"));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_transmission_waits_for_charge_instead_of_sending_for_free()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        var thermometer = PartOf(s, 0, "sensorThermometer");
        Assert.Null(s.RunExperiment(0, thermometer, 0));
        var data = s.ScienceStateOf(0, thermometer).Module(0).Data!;
        // Empty the pool, then start: nothing is sent and the status says why.
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == "ElectricCharge" ? t.TryDrain(1e9).Tank : t).ToList()));
        Assert.Null(s.StartTransmission(0, thermometer, 0, data));
        Run(s, 5);
        Assert.NotNull(s.ScienceStateOf(0, thermometer).Module(0).Data);
        // Plan 703: with no charge the transmission is cancelled (the data is kept), not left waiting.
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmission cancelled"));
        // Plan 712: a trickle of generated charge may send a sliver (partial credit scaled to the data sent), never a real share.
        Assert.All(s.StubLedger!.Events.Where(e => e.Kind == ScienceEventKind.Transmitted), e => Assert.True(e.DataMits < data.Amount * 0.01, "sliver only: " + e.DataMits));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_recovery_hands_over_everything_held_once()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        var goo = PartOf(s, 0, "GooExperiment");
        var pod = PartOf(s, 0, "mk1pod_v2");
        var thermometer = PartOf(s, 0, "sensorThermometer");
        Assert.Null(s.RunExperiment(0, goo, 0));
        Assert.Null(s.RunExperiment(0, pod, 0));
        Assert.Null(s.RunExperiment(0, thermometer, 0));
        Assert.Equal(3, s.ScienceDataOf(0).Count);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        var recovered = s.StubLedger!.Events.Where(e => e.Kind == ScienceEventKind.Recovered).ToList();
        Assert.Equal(3, recovered.Count);
        Assert.Equal(3, s.LastRecoveredScience.Count);
        Assert.Equal(23.0, recovered.Sum(e => e.DataMits), 9); // 10 goo + 5 crew report + 8 thermometer
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_terminated_vessel_loses_its_science_without_events()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        Assert.Null(s.RunExperiment(0, PartOf(s, 0, "GooExperiment"), 0));
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Terminate));
        Assert.DoesNotContain(s.StubLedger!.Events, e => e.Kind == ScienceEventKind.Recovered);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_science_state_survives_a_flight_save_and_a_dock_style_merge()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        var goo = PartOf(s, 0, "GooExperiment");
        Assert.Null(s.RunExperiment(0, goo, 0));
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var states = loaded.Vessels[0].ScienceStates!;
        var back = ScienceStateCodec.Parse(states[goo])!;
        Assert.True(back.Module(0).Deployed);
        Assert.Equal("mysteryGoo@KerbinSrfLandedLaunchPad", back.Module(0).Data!.SubjectId);
        s.World.SetScienceStates(0, null);
        Assert.Null(SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[0].ScienceStates);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_used_goo_and_science_jr_keep_result_and_inoperable_through_a_resume()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        var goo = PartOf(s, 0, "GooExperiment");
        var jr = PartOf(s, 0, "science_module");
        Assert.Null(s.RunExperiment(0, goo, 0));
        Assert.Null(s.RunExperiment(0, jr, 0));
        var before = s.ScienceDataOf(0).ToDictionary(x => x.PartId, x => x.Data);
        Assert.True(before.ContainsKey(goo) && before.ContainsKey(jr));
        var text = s.World.ToFlightSaveText();

        var fresh = Pad("Science Jr.craft")!;
        FlightResume.Apply(fresh, text);
        var gooBack = fresh.ScienceStateOf(0, goo).Module(0);
        var jrBack = fresh.ScienceStateOf(0, jr).Module(0);
        Assert.True(gooBack.Deployed);
        Assert.True(jrBack.Deployed);
        Assert.Equal(before[goo].SubjectId, gooBack.Data!.SubjectId);
        Assert.Equal(before[goo].Amount, gooBack.Data.Amount, 9);
        Assert.Equal(before[jr].SubjectId, jrBack.Data!.SubjectId);
        Assert.Equal(before[jr].Amount, jrBack.Data.Amount, 9);
        Assert.NotNull(fresh.ExperimentRunRefusal(0, goo, 0));
        Assert.Equal(2, fresh.ScienceDataOf(0).Count);

        // Switch away to another craft and back: the first keeps both results.
        fresh.World.AddVessel(fresh.World.Vessels[0] with { ScienceStates = null });
        Assert.Null(fresh.SwitchControlTo(1));
        Run(fresh, 0.5);
        Assert.Null(fresh.SwitchControlTo(1));
        Run(fresh, 0.5);
        var back = fresh.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.ScienceStates is { Count: > 0 }).i;
        Assert.Equal(2, fresh.ScienceDataOf(back).Count);
        Assert.Equal(before[goo].SubjectId, fresh.ScienceStateOf(back, goo).Module(0).Data!.SubjectId);
        Assert.Equal(before[jr].Amount, fresh.ScienceStateOf(back, jr).Module(0).Data!.Amount, 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_used_experiments_on_the_moon_survive_the_game_save_file_and_a_reload()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        var moon = s.DebugBodies().First(b => b.Name == "Mun");
        Assert.True(s.DebugSetCircularOrbit(moon.Id, 30_000, out var orbitMessage), orbitMessage);
        Run(s, 2);
        var goo = PartOf(s, 0, "GooExperiment");
        var jr = PartOf(s, 0, "science_module");
        Assert.Null(s.RunExperiment(0, goo, 0));
        Assert.Null(s.RunExperiment(0, jr, 0));
        foreach (var p in s.World.Vessels[0].AssemblyParts!.ToList())
            for (var k = 0; k < 4; k++)
                if (p.PartInstanceId != goo && p.PartInstanceId != jr && s.ExperimentRunRefusal(0, p.PartInstanceId, k) is null)
                    s.RunExperiment(0, p.PartInstanceId, k);
        var before = s.ScienceDataOf(0).ToDictionary(x => x.PartId + "#" + x.Data.SubjectId, x => x.Data);
        _out.WriteLine("results before: " + before.Count);
        // The experiment craft is left in lunar orbit as a rails vessel while another craft flies elsewhere (another body), then control comes back to it.
        s.World.AddVessel(s.World.Vessels[0]);
        s.World.SetScienceStates(0, null);
        var home = s.DebugBodies().First(b => b.Name == "Kerbin");
        Assert.True(s.DebugSetCircularOrbit(home.Id, 150_000, out var homeMessage), homeMessage);
        Run(s, 1);
        Assert.Null(s.SwitchControlTo(1));
        Run(s, 1);
        Assert.Equal(before.Count, s.ScienceDataOf(0).Count);
        Assert.Null(s.SwitchControlTo(1)); // and away again: the experiment craft goes back to rails
        Run(s, 1);
        var root = Path.Combine(TestTemp.Root, "periapsis-sci-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new Periapsis.Sim.Save.GameFolder(root);
            var slug = folder.CreateGame("Science round trip");
            Assert.Null(FlightSavePoint.Write(folder, slug, Periapsis.Sim.Save.GameFolder.QuicksaveName, s, "Flight", null));
            var read = FlightSavePoint.Read(folder, slug, Periapsis.Sim.Save.GameFolder.QuicksaveName)!;
            var installRoot = Periapsis.Data.Tests.KspCorpus.InstallRoot!;
            var created = FlightSessionBootstrap.Create(new FlightSessionRequest
            {
                InstallRoot = installRoot, CraftPath = Path.Combine(installRoot, "Ships", "VAB", "Science Jr.craft"),
                Data = SharedElevation.Data(installRoot), ElevationCatalog = SharedElevation.Get(installRoot), SpawnOnPad = true,
            });
            var fresh = created.Session;
            FlightResume.Apply(fresh, read.SfsText, created.PartCatalogue); // the head resumes with the game's catalogue
            var holder = fresh.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.ScienceStates is { Count: > 0 }).i;
            if (holder != 0)
                Assert.Null(fresh.SwitchControlTo(holder));
            Run(fresh, 0.5);
            var after = fresh.ScienceDataOf(0).ToDictionary(x => x.PartId + "#" + x.Data.SubjectId, x => x.Data);
            Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
            foreach (var (key, data) in before)
                Assert.Equal(data.Amount, after[key].Amount, 9);
            foreach (var part in new[] { goo, jr })
                Assert.True(fresh.ScienceStateOf(0, part).Module(0).Deployed);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_person_runs_the_eva_report_carries_it_and_leaves_it_in_the_pod()
    {
        var s = Pad("Crater Crawler.craft", runway: true); // a lander can a metre or so above the ground: the hatch is a short drop
        if (s == null)
            return;
        var moon = s.DebugBodies().First(b => b.Name == "Mun");
        Assert.True(s.DebugLandOnSurface(moon.Id, 5, 5, out var landMessage), landMessage); // low gravity, real terrain: the person stands where a person can
        Run(s, 3);
        var pod = s.World.Vessels[0].AssemblyParts!.First(p => p.PartName.StartsWith("landerCabinSmall")).PartInstanceId;
        var crew = s.PrimaryCrew.Values.SelectMany(n => n).First();
        s.EvaStartsOnLadder = false; /* plan 420: these tests measure the plain exit and the fall, not a hold on the hatch ladder */ Assert.Null(s.GoEva(crew));
        // The headless session has no terrain under a person on a moon: a plane under their feet stands in for the ground (as EvaFlagAndJump388Tests does).
        s.TryPrimaryPhys(out var standing, out var evaBody);
        var bodyFixed = Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(standing.Position, evaBody.RotationAngleAt(standing.UniversalTime));
        var up = bodyFixed.Normalized;
        s.SetEvaGroundProbeOverride(new Periapsis.Sim.Physics.PlaneGroundProbe(bodyFixed - up * Periapsis.Sim.Physics.EvaMotion.RadiusMetres, up));
        Run(s, 3); // the person settles on the ground
        Assert.Equal(VesselKind.Eva, s.PrimaryKind);
        _out.WriteLine("ground " + s.EvaOnGround + " landed " + s.IsLanded + " clearance " + s.LastEvaClearanceMetres + " crashed " + s.IsCrashed);
        _out.WriteLine("situation " + s.CurrentScienceSituation() + ", " + s.CurrentScienceSubjectText("evaReport"));
        var personPart = s.World.Vessels[0].AssemblyParts![0].PartInstanceId;
        var personActions = s.GetAvailableActions(0, personPart).Where(a => a.ActionId.StartsWith("Science")).ToList();
        _out.WriteLine(string.Join("; ", personActions.Select(a => a.ActionId + "=" + a.Label + (a.Enabled ? "" : " (" + a.DisabledReason + ")"))));
        Assert.Contains(personActions, a => a.Label.Contains("EVA Report") && a.Enabled);
        var run = personActions.First(a => a.Label.Contains("EVA Report"));
        Assert.Null(s.ExecuteAction(0, personPart, run.ActionId));
        for (var k = 0; k < 3; k++)
            _out.WriteLine("module " + k + ": " + (s.ExperimentRunRefusal(0, personPart, k) ?? "can run") + " / " + (s.ScienceStateOf(0, personPart).Module(k).Data?.SubjectId ?? "-"));
        var report = ScienceStateOf(s, 0, personPart);
        Assert.StartsWith("evaReport@MunSrfLanded", report.Module(1).Data!.SubjectId);

        // The person takes the report into their container, walks to the pod's side (they stand beside it) and stores it.
        Assert.Null(s.TakeExperimentData(0, personPart, 1));
        Assert.Single(s.ScienceStateOf(0, personPart).Stored);
        Assert.Null(s.ScienceStateOf(0, personPart).Module(1).Data);
        var craftIndex = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);
        var podId = PartOf(s, craftIndex, s.World.Vessels[craftIndex].AssemblyParts!.First(p => p.PartInstanceId == pod).PartName);
        Assert.Equal(pod, podId);
        var gap = s.EvaGapToPart(craftIndex, podId);
        _out.WriteLine("gap to the pod " + gap);
        Assert.NotNull(gap);
        Assert.Null(s.StoreCarriedData(craftIndex, podId));
        Assert.Empty(s.ScienceStateOf(0, personPart).Stored);
        Assert.Single(s.ScienceStateOf(craftIndex, podId).Stored);
        // The same person can take it again ("collect all"), then boarding puts what they carry into the pod.
        Assert.Null(s.CollectContainerData(craftIndex, podId));
        Assert.Single(s.ScienceStateOf(0, personPart).Stored);
        Assert.Null(s.Board());
        Assert.Equal(VesselKind.Craft, s.PrimaryKind);
        Assert.Single(s.ScienceStateOf(0, podId).Stored);
        Assert.StartsWith("evaReport@", s.ScienceStateOf(0, podId).Stored[0].SubjectId);
        // The container's review action counts what it holds; the stored report shows in its dialog with transmit and discard.
        var carrier = s.GetAvailableActions(0, podId).Where(a => a.ActionId == DemoFreePlaySession.ActionScienceContainerReview).ToList();
        Assert.Single(carrier);
        Assert.Contains("(1)", carrier[0].Label);
        Assert.Null(s.ExecuteAction(0, podId, DemoFreePlaySession.ActionScienceContainerReview));
        var model = s.BuildScienceDialog(s.PendingScienceDialog!)!;
        Assert.Contains(model.Entries[0].Buttons, b => b.Id == "discard" && b.Enabled);
        Assert.Contains(model.Entries[0].Buttons, b => b.Id == "transmit");
        Assert.Null(s.ExecuteScienceDialogAction(s.PendingScienceDialog!, -1, 0, "discard"));
        Assert.Empty(s.ScienceStateOf(0, podId).Stored);
    }

    private static PartScienceState ScienceStateOf(DemoFreePlaySession s, int vessel, string part) => s.ScienceStateOf(vessel, part);

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_an_action_group_runs_the_experiment_and_queues_its_dialog_and_the_catalogue_has_the_installs_ids()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        var goo = PartOf(s, 0, "GooExperiment");
        var groups = s.PartActionGroups(0, goo).Select(t => t.Action).ToList();
        Assert.Contains(groups, a => a.Key.Action == "DeployAction" && a.Key.Module == "ModuleScienceExperiment");
        Assert.Contains(groups, a => a.Key.Action == "ResetAction");
        Assert.Contains(s.PartActionGroups(0, PartOf(s, 0, "mk1pod_v2")).Select(t => t.Action), a => a.Key.Action == "CollectAllAction");
        var action = s.PartActionGroups(0, goo).First(t => t.Action.Key.Action == "DeployAction").Action;
        var assignments = Periapsis.Sim.Craft.ActionCatalogue.Set(null, action, Periapsis.Sim.Craft.ActionGroupFlags.Custom01);
        s.World.SetActionAssignments(0, new Dictionary<string, Periapsis.Sim.Craft.ActionAssignments> { [goo] = assignments });
        var result = s.TriggerActionGroup(Periapsis.Sim.Craft.ActionGroupFlags.Custom01);
        Assert.Equal(1, result.Ran);
        Assert.NotNull(s.ScienceStateOf(0, goo).Module(0).Data);
        Assert.Null(s.PendingScienceDialog); // plan 648: no dialog on a run
        Assert.Null(s.ExecuteAction(0, goo, DemoFreePlaySession.ActionScienceReviewPrefix + "0"));
        Assert.Equal(goo, s.PendingScienceDialog!.PartId);
    }
}
