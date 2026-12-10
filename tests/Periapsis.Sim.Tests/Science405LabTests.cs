// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 405: the lab (<c>[P]</c> rate rule) on a small fixture that carries the real lab's module values (copied from the install's part: container 0, 750 Mits of storage, one crew,
/// converter 0.5 / 0.25 / 7 / 5 / 500 / 5 EC per second), so the rule's answers can be worked out by hand.
/// </summary>
public class Science405LabTests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    private const string PartsText = """
        PART
        {
            name = demo.lab
            title = Lab
            category = Science
            mass = 1
            CrewCapacity = 2
            MODULE
            {
                name = ModuleScienceContainer
                evaOnlyStorage = True
                storageRange = 2
                allowRepeatedSubjects = True
            }
            MODULE
            {
                name = ModuleScienceLab
                containerModuleIndex = 0
                dataStorage = 750
                crewsRequired = 1
                canResetConnectedModules = True
                RESOURCE_PROCESS
                {
                    name = ElectricCharge
                    amount = 10
                }
            }
            MODULE
            {
                name = ModuleScienceConverter
                dataProcessingMultiplier = 0.5
                scientistBonus = 0.25
                researchTime = 7
                scienceMultiplier = 5
                scienceCap = 500
                powerRequirement = 5
            }
        }
        PART
        {
            name = demo.exp
            title = Experiment
            category = Science
            mass = 0.1
            MODULE
            {
                name = ModuleScienceExperiment
                experimentID = probe
                resettable = True
                rerunnable = False
            }
        }
        PART
        {
            name = demo.antenna
            title = Antenna
            category = Communication
            mass = 0.1
            MODULE
            {
                name = ModuleDataTransmitter
                antennaType = DIRECT
                packetInterval = 0.5
                packetSize = 2
                packetResourceCost = 10
                antennaPower = 5000
            }
        }
        PART
        {
            name = demo.tank
            title = Tank
            category = FuelTank
            mass = 0.1
            RESOURCE
            {
                name = ElectricCharge
                amount = 100000
                maxAmount = 100000
                flowMode = ALL_VESSEL
            }
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    private static DemoFreePlaySession Session()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-405-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "lab405.craft");
        File.WriteAllText(craftPath,
            "ship = Lab Test\nversion = periapsis-test\ntype = VAB\n"
            + "\nPART\n{\npart = demo.lab_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\n}\n"
            + "\nPART\n{\npart = demo.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = demo.lab_1\nlink = demo.exp_3\nlink = demo.antenna_4\n}\n"
            + "\nPART\n{\npart = demo.exp_3\npos = 0,2,0\nrot = 0,0,0,1\nlink = demo.tank_2\n}\n"
            + "\nPART\n{\npart = demo.antenna_4\npos = 0,3,0\nrot = 0,0,0,1\nlink = demo.tank_2\n}\n");
        var s = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        s.ScienceExperiments = ExperimentCatalogue.FromText(
            "EXPERIMENT_DEFINITION\n{\n id = probe\n title = Probe\n baseValue = 10\n scienceCap = 13\n dataScale = 1\n situationMask = 63\n biomeMask = 0\n}\n");
        // Plan 686: the lab's rate comes from the scientists' stars, so the crew member is a scientist (a sandbox game: everyone is top level, 5 stars).
        s.World.Roster.Add(new Periapsis.Sim.Crew.CrewMember("Tester", Periapsis.Sim.Crew.CrewRole.Scientist, Periapsis.Sim.Crew.CrewStatus.Available));
        return s;
    }

    private static ScienceData Datum(string subject, double mits, string body = "Body") =>
        new(subject, "probe", "Probe", mits, 0.0, 0.3, "", body, ScienceSituation.InSpaceLow);

    /// <summary>A lab holding results already filed for research (plan 791): the data is as filed, the lab remembers the subjects.</summary>
    private static PartScienceState Filed(params ScienceData[] data) =>
        PartScienceState.Empty.WithStored(data).WithLab(new LabState(false, 0.0, 0.0, data.Select(d => d.SubjectId).ToList()));

    private static void Put(DemoFreePlaySession s, string part, PartScienceState state) =>
        s.World.SetScienceStates(P, new System.Collections.Generic.Dictionary<string, string> { [part] = ScienceStateCodec.Format(state) });

    /// <summary>Sets the states of two parts at once (<c>SetScienceStates</c> replaces the whole map).</summary>
    private static void PutTwo(DemoFreePlaySession s, string partA, PartScienceState a, string partB, PartScienceState b) =>
        s.World.SetScienceStates(P, new System.Collections.Generic.Dictionary<string, string> { [partA] = ScienceStateCodec.Format(a), [partB] = ScienceStateCodec.Format(b) });

    [Fact]
    public void A_crewed_powered_lab_works_through_its_data_at_the_rate_rule_and_stores_science()
    {
        var s = Session();
        var lab = s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "demo_lab").PartInstanceId;
        Put(s, lab, Filed(Datum("probe@BodyInSpaceLow", 10)));

        // Nobody aboard: the lab will not start.
        s.World.SetCrew(P, null);
        Assert.Equal("needs 1 crew in the lab", s.ToggleLab(P, lab));
        s.World.SetCrew(P, new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> { [lab] = new[] { "Tester" } });
        var ecBefore = s.World.Vessels[P].Inventory!.PoolElectricCharge;
        Assert.Null(s.ToggleLab(P, lab));
        Assert.True(s.ScienceStateOf(P, lab).Lab!.Running);

        // Plan 791 [P] wiki: one 5-star scientist (sandbox) uses 0.243 % of the data left per day; the lab draws a flat 5 EC/s while it works.
        // Half a day in one warp step: 10 x (1 - exp(-0.00243 / 2)) data used, 5 science each.
        s.Step(0.5);
        s.Step(ScienceLabRules.DaySeconds / 2.0, 1000.0);
        var half = s.ScienceStateOf(P, lab);
        var used = 10.0 * (1.0 - System.Math.Exp(-0.00243 / 2.0));
        Assert.Equal(5.0 * used, half.Lab!.StoredScience, 3);
        Assert.Equal(1.0 - used / 10.0, 1.0 - half.Stored[0].LabBoost, 3);
        Assert.True(half.Lab.Running); // data is left
        var spent = ecBefore - s.World.Vessels[P].Inventory!.PoolElectricCharge;
        Assert.InRange(spent, 5.0 * ScienceLabRules.DaySeconds / 2.0 * 0.98, 5.0 * ScienceLabRules.DaySeconds / 2.0 * 1.02); // 5 EC/s, not 15
        Assert.Contains("1 to research", s.GetScienceInfoLines(P, lab).First(l => l.Key == "ScienceLab").Value);
    }

    [Fact]
    public void The_lab_rules_match_the_wiki_examples()
    {
        // [P] wiki: 750 data, one level-1 scientist: 750 x 0.135 % x 5 = 5.063 science a day; level 0 counts; two scientists sum.
        Assert.Equal(5.0625, 750 * ScienceLabRules.DailyFraction(1) * ScienceLabRules.SciencePerData, 4);
        Assert.True(ScienceLabRules.DailyFraction(0) > 0.0);
        Assert.Equal(ScienceLabRules.DailyFraction(2) + ScienceLabRules.DailyFraction(3),
            ScienceLabRules.DataUsed(1.0, new[] { 2, 3 }, 1.0) * ScienceLabRules.DaySeconds, 6);
        // Decay: over one day the data left is the exponential, so the second day uses less than the first.
        var day1 = ScienceLabRules.DataUsed(750, new[] { 1 }, ScienceLabRules.DaySeconds);
        var day2 = ScienceLabRules.DataUsed(750 - day1, new[] { 1 }, ScienceLabRules.DaySeconds);
        Assert.True(day2 < day1);
        Assert.Equal(750 * (1.0 - System.Math.Exp(-ScienceLabRules.DailyFraction(1))), day1, 9);
        // 6 science landed on the home pad: 6 x 1.1 x 1.25 x 0.1 = 0.825, rounded up to 1.
        Assert.Equal(1.0, ScienceLabRules.DataFor(6, true, true, true));
        // Plan 1458: the install's lab says "scientistBonus = 0.25" per star: speed 1 + 0.25 x level times the level-0 rate (level 0 works).
        for (var level = 0; level <= 5; level++)
            Assert.Equal(1.0 + 0.25 * level, ScienceLabRules.DailyFraction(level) / ScienceLabRules.DailyFraction(0), 9);
        Assert.Equal(ScienceLabRules.DailyFraction(2) + ScienceLabRules.DailyFraction(5),
            -System.Math.Log(1.0 - ScienceLabRules.DataUsed(1000, new[] { 2, 5 }, ScienceLabRules.DaySeconds) / 1000.0), 9);
        // [P] https://wiki.kerbalspaceprogram.com/wiki/Mobile_Processing_Lab_MPL-LG-2: 100 science at the Moon's surface gives 138 data, in its orbit 125.
        Assert.Equal(138.0, ScienceLabRules.DataFor(100, labLandedOrSplashed: true, inContextSoi: true, landedAtHome: false));
        Assert.Equal(125.0, ScienceLabRules.DataFor(100, labLandedOrSplashed: false, inContextSoi: true, landedAtHome: false));
        Assert.Equal(110.0, ScienceLabRules.DataFor(100, true, false, false));
        Assert.Equal(100.0, ScienceLabRules.DataFor(100, false, false, false));
        Assert.Equal(14.0, ScienceLabRules.DataFor(100, true, true, true)); // landed at home: x 0.1 of 137.5
        // Per scientist level 0 to 5 the daily share is 0.108 % ... 0.243 %: at 750 data 0.81 ... 1.82 data a day, 5 science each.
        double[] share = { 0.108, 0.135, 0.162, 0.189, 0.216, 0.243 };
        for (var level = 0; level <= 5; level++)
        {
            Assert.Equal(share[level] / 100.0, ScienceLabRules.DailyFraction(level), 9);
            var perDay = ScienceLabRules.DataUsed(750, new[] { level }, ScienceLabRules.DaySeconds);
            Assert.Equal(750 * share[level] / 100.0, perDay, 1); // the wiki's rate is the share of the data at the start of the day
            Assert.Equal(5.0 * perDay, ScienceLabRules.ScienceFor(perDay), 9);
        }
        // Two scientists add their shares.
        Assert.Equal(750 * (0.00108 + 0.00243), ScienceLabRules.DataUsed(750, new[] { 0, 5 }, 1.0) * ScienceLabRules.DaySeconds, 1);
        Assert.Equal(0.0, ScienceLabRules.DataUsed(750, System.Array.Empty<int>(), 1000.0), 12);
        Assert.Equal(12.0, ScienceLabRules.TransmittableScience(12.9), 9);
        Assert.Equal(0.0, ScienceLabRules.TransmittableScience(0.9), 9);
        Assert.Equal(5.0, ScienceLabRules.ResearchChargePerSecond, 9);
    }

    [Fact]
    public void A_lab_stops_when_the_science_cap_is_reached_and_when_it_has_no_charge()
    {
        var s = Session();
        var lab = s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "demo_lab").PartInstanceId;
        s.World.SetCrew(P, new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> { [lab] = new[] { "Tester" } });
        // Plan 791 [P] wiki: research stops at 500 stored science until it is sent. 499.99 stored: the next data used fills it.
        Put(s, lab, Filed(Datum("probe@BodyInSpaceLow", 10)).WithLab(new LabState(false, 499.99, 0.0, new[] { "probe@BodyInSpaceLow" })));
        Assert.Null(s.ToggleLab(P, lab));
        s.Step(0.5);
        s.Step(ScienceLabRules.DaySeconds, 1000.0);
        var state = s.ScienceStateOf(P, lab);
        Assert.Equal(500.0, state.Lab!.StoredScience, 6);
        Assert.False(state.Lab.Running);
        Assert.Equal("the lab's science is full; send it first", s.ToggleLab(P, lab));

        // No charge: it refuses to start.
        var empty = Session();
        var lab2 = empty.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "demo_lab").PartInstanceId;
        empty.World.SetCrew(P, new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> { [lab2] = new[] { "Tester" } });
        Put(empty, lab2, Filed(Datum("probe@BodyInSpaceLow", 10)));
        var inv = empty.World.Vessels[P].Inventory!;
        empty.World.ReplaceInventory(P, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == "ElectricCharge" ? t.TryDrain(1e9).Tank : t).ToList()));
        Assert.Equal("no electric charge", empty.ToggleLab(P, lab2));
    }

    private static string PartId(DemoFreePlaySession s, string name) =>
        s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == name).PartInstanceId;

    private static void Crew(DemoFreePlaySession s, string lab) =>
        s.World.SetCrew(P, new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> { [lab] = new[] { "Tester" } });

    [Fact]
    public void A_lab_with_almost_no_data_left_finishes_it_and_pays_for_the_time_it_worked()
    {
        var s = Session();
        var lab = PartId(s, "demo_lab");
        Crew(s, lab);
        // 0.005 data is below the used-up threshold: it goes at once, 5 science per data, and the lab stops.
        Put(s, lab, Filed(Datum("probe@BodyInSpaceLow", 0.005)));
        Assert.Null(s.ToggleLab(P, lab));
        s.Step(0.5);
        s.Step(1000.0, 1000.0);
        var done = s.ScienceStateOf(P, lab);
        Assert.Equal(1.0, done.Stored[0].LabBoost, 6);
        Assert.Equal(0.025, done.Lab!.StoredScience, 6);
        Assert.False(done.Lab.Running);
        // A result not filed for research is not researched.
        Put(s, lab, PartScienceState.Empty.WithStored(new[] { Datum("probe@BodyInSpaceLow", 10) }));
        Assert.Equal("no data to research", s.ToggleLab(P, lab));
    }

    [Fact]
    public void Clean_experiments_asks_first_when_an_experiment_holds_data_and_Cancel_keeps_it()
    {
        var s = Session();
        var lab = PartId(s, "demo_lab");
        var exp = PartId(s, "demo_exp");
        Crew(s, lab);
        Put(s, exp, PartScienceState.Empty.WithModule(new ExperimentModuleState(0, true, false, Datum("probe@BodyInSpaceLow", 10))));
        var rows = s.CleanExperimentsHoldingData(P);
        var row = Assert.Single(rows);
        Assert.Equal("Experiment", row.PartTitle);
        Assert.Contains("10 Mits", row.Value);
        Assert.Null(s.ExecuteAction(P, lab, DemoFreePlaySession.ActionScienceLabClean));
        Assert.NotNull(s.PendingCleanConfirm);
        Assert.Contains("Experiment", s.PendingCleanConfirm!.Text);
        Assert.NotNull(s.ScienceStateOf(P, exp).Module(0).Data); // nothing cleaned yet
        s.CancelCleanExperiments();
        Assert.Null(s.PendingCleanConfirm);
        Assert.NotNull(s.ScienceStateOf(P, exp).Module(0).Data);
        Assert.Null(s.ExecuteAction(P, lab, DemoFreePlaySession.ActionScienceLabClean));
        Assert.Null(s.ConfirmCleanExperiments());
        Assert.Null(s.ScienceStateOf(P, exp).Module(0).Data);
        Assert.Null(s.PendingCleanConfirm);
        // A crewed lab cleans the experiments aboard; an empty one refuses; with no experiment holding data it cleans at once.
        var crewed = Session();
        var crewedLab = PartId(crewed, "demo_lab");
        var crewedExp = PartId(crewed, "demo_exp");
        Put(crewed, crewedExp, PartScienceState.Empty.WithModule(new ExperimentModuleState(0, true, false, Datum("probe@BodyInSpaceLow", 10))));
        crewed.World.SetCrew(P, null);
        Assert.Equal("needs 1 crew in the lab", crewed.CleanExperiments(P, crewedLab));
        Crew(crewed, crewedLab);
        Assert.Null(crewed.CleanExperiments(P, crewedLab));
        var after = crewed.ScienceStateOf(P, crewedExp).Module(0);
        Assert.False(after.Deployed);
        Assert.Null(after.Data);
        Assert.Equal("no experiment to clean", crewed.CleanExperiments(P, crewedLab));
        // With no experiment holding data, clean experiments cleans at once.
        var quiet = Session();
        var quietLab = PartId(quiet, "demo_lab");
        var quietExp = PartId(quiet, "demo_exp");
        Crew(quiet, quietLab);
        Put(quiet, quietExp, PartScienceState.Empty.WithModule(new ExperimentModuleState(0, true, false, null))); // deployed, no data
        Assert.Empty(quiet.CleanExperimentsHoldingData(P));
        Assert.Null(quiet.ExecuteAction(P, quietLab, DemoFreePlaySession.ActionScienceLabClean));
        Assert.Null(quiet.PendingCleanConfirm);
        Assert.False(quiet.ScienceStateOf(P, quietExp).Module(0).Deployed);
    }

    [Fact]
    public void A_lab_sends_its_stored_science_through_an_antenna_and_the_ledger_banks_it()
    {
        var s = Session();
        var lab = PartId(s, "demo_lab");
        Crew(s, lab);
        Put(s, lab, PartScienceState.Empty.WithLab(new LabState(false, 0.5, 0.0)));
        Assert.Equal("not enough science stored", s.LabTransmitRefusal(P, lab));
        Put(s, lab, PartScienceState.Empty.WithLab(new LabState(true, 12.0, 0.0)));
        Assert.Equal("stop the research first", s.LabTransmitRefusal(P, lab));
        Put(s, lab, PartScienceState.Empty.WithLab(new LabState(false, 12.4, 0.0)));
        var ecBefore = s.World.Vessels[P].Inventory!.PoolElectricCharge;
        Assert.Null(s.TransmitLabScience(P, lab));
        Assert.Equal("sending its science", s.ToggleLab(P, lab));
        for (var i = 0; i < 20; i++)
            s.Step(0.5);
        Assert.Equal(0.4, s.ScienceStateOf(P, lab).Lab!.StoredScience, 9); // plan 791 [P] wiki: whole points only; the fraction stays
        var banked = Assert.Single(s.StubLedger!.Events, e => e.Kind == ScienceEventKind.LabRecovered);
        Assert.Equal(12.0, banked.ValueEstimate, 6);
        Assert.InRange(ecBefore - s.World.Vessels[P].Inventory!.PoolElectricCharge, 55.0, 65.0); // 6 packets x 10 EC
        Assert.Contains(s.GetAvailableActions(P, lab), a => a.ActionId == DemoFreePlaySession.ActionScienceLabTransmit);
    }

    [Fact]
    public void A_datum_is_filed_into_the_lab_from_a_dialog_button()
    {
        var s = Session();
        var lab = s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "demo_lab").PartInstanceId;
        var tank = s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "demo_tank").PartInstanceId;
        // A result kept in another part's container goes to the lab through the dialog's Lab button, once the lab part is the target.
        // Plan 791 [P] wiki: the data is value x (1 + context 0.25) rounded up (taken in the sphere the lab is in, in orbit: no surface bonus): 10 x 1.25 = 12.5 gives 13.
        Put(s, tank, PartScienceState.Empty.WithStored(new[] { Datum("probe@EarthInSpaceLow", 10, "Earth") }));
        var request = new ScienceDialogRequest(P, s.World.Vessels[P].Vessel.Name ?? "Vessel", tank, ScienceDialogRequest.ContainerModule, ScienceDialogMode.Review);
        var model = s.BuildScienceDialog(request);
        Assert.NotNull(model);
        Assert.Contains(model!.Entries[0].Buttons, b => b.Id == ScienceDialogButton.Lab && b.Enabled);
        Assert.Null(s.ExecuteScienceDialogAction(request, ScienceDialogRequest.ContainerModule, 0, ScienceDialogButton.Lab));
        Assert.Empty(s.ScienceStateOf(P, tank).Stored);
        var filed = Assert.Single(s.ScienceStateOf(P, lab).Stored);
        Assert.Equal(13.0, filed.Amount, 9);
        Assert.True(s.ScienceStateOf(P, lab).Lab!.Has("probe@EarthInSpaceLow"));

        // A lab takes each subject once: the same result again is refused.
        var labNow = s.ScienceStateOf(P, lab);
        PutTwo(s, tank, PartScienceState.Empty.WithStored(new[] { Datum("probe@EarthInSpaceLow", 10, "Earth") }), lab, labNow);
        Assert.Equal("this lab already has that result", s.ExecuteScienceDialogAction(request, ScienceDialogRequest.ContainerModule, 0, ScienceDialogButton.Lab));

        // Data from another sphere gets no context bonus: 10 stays 10.
        PutTwo(s, tank, PartScienceState.Empty.WithStored(new[] { Datum("probe@BodyInSpaceLow", 10) }), lab, labNow);
        Assert.Null(s.ExecuteScienceDialogAction(request, ScienceDialogRequest.ContainerModule, 0, ScienceDialogButton.Lab));
        Assert.Equal(10.0, s.ScienceStateOf(P, lab).Stored[1].Amount, 9);
    }

    [Fact]
    public void A_lab_refuses_data_that_does_not_fit_whole_in_its_750()
    {
        var s = Session();
        var lab = PartId(s, "demo_lab");
        var tank = PartId(s, "demo_tank");
        PutTwo(s, lab, Filed(Datum("probe@BodyInSpaceLow", 740)), tank, PartScienceState.Empty.WithStored(new[] { Datum("probe@EarthInSpaceLow", 10, "Earth") })); // 13 data
        var request = new ScienceDialogRequest(P, s.World.Vessels[P].Vessel.Name ?? "Vessel", tank, ScienceDialogRequest.ContainerModule, ScienceDialogMode.Review);
        Assert.Equal(ActionText.NotEnoughRoom, s.ExecuteScienceDialogAction(request, ScienceDialogRequest.ContainerModule, 0, ScienceDialogButton.Lab));
        Assert.Single(s.ScienceStateOf(P, tank).Stored);
    }

    [Fact]
    public void Level_up_crew_needs_a_scientist_aboard_and_counts_the_flights_experience()
    {
        var s = Session();
        var lab = PartId(s, "demo_lab");
        s.World.SetCrew(P, null);
        Assert.Equal("no crew aboard", s.LevelUpCrewRefusal(P, lab));
        s.World.Roster.Add(new Periapsis.Sim.Crew.CrewMember("Flyer", Periapsis.Sim.Crew.CrewRole.Pilot, Periapsis.Sim.Crew.CrewStatus.Available));
        s.World.SetCrew(P, new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> { [lab] = new[] { "Flyer" } });
        Assert.Equal("needs a scientist aboard", s.LevelUpCrewRefusal(P, lab));
        s.World.SetCrew(P, new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> { [lab] = new[] { "Flyer", "Tester" } });
        s.World.Roster.Update("Flyer", m => Periapsis.Sim.Crew.CrewFlightLog.Record(m, Periapsis.Sim.Crew.FlightEvents.Orbit, "Earth"));
        Assert.NotEmpty(Periapsis.Sim.Crew.CrewFlightLog.Current(s.Roster.Find("Flyer")!));
        Assert.Null(s.LevelUpCrew(P, lab));
        Assert.Empty(Periapsis.Sim.Crew.CrewFlightLog.Current(s.Roster.Find("Flyer")!));
        Assert.NotEmpty(Periapsis.Sim.Crew.CrewFlightLog.Career(s.Roster.Find("Flyer")!));
        Assert.Contains(s.GetAvailableActions(P, lab), a => a.ActionId == DemoFreePlaySession.ActionScienceLabLevelUp);
    }

    [Fact]
    public void Lab_collect_all_files_every_experiment_result_aboard_and_reports_it()
    {
        var s = Session();
        var lab = PartId(s, "demo_lab");
        var exp = PartId(s, "demo_exp");
        Put(s, exp, PartScienceState.Empty.WithModule(new ExperimentModuleState(0, true, false, Datum("probe@BodyInSpaceLow", 10))));
        // The lab needs its crew, as Clean experiments does.
        s.World.SetCrew(P, null);
        Assert.Equal("needs 1 crew in the lab", s.LabCollectAllRefusal(P, lab));
        Crew(s, lab);
        Assert.Contains(s.GetAvailableActions(P, lab), a => a.ActionId == DemoFreePlaySession.ActionScienceLabCollectAll && a.Enabled);
        Assert.Null(s.LabCollectAll(P, lab));
        Assert.Null(s.ScienceStateOf(P, exp).Module(0).Data);
        Assert.True(s.ScienceStateOf(P, lab).Lab!.Has("probe@BodyInSpaceLow"));
        Assert.Single(s.ScienceStateOf(P, lab).Stored);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title == "Lab: collect all" && m.Body.Contains("1 result taken"));
        // Nothing left aboard to take.
        Assert.Equal("no science elsewhere on the craft", s.LabCollectAllRefusal(P, lab));
        // A lab refuses a result it already processed.
        var again = Session();
        var labAgain = PartId(again, "demo_lab");
        var expAgain = PartId(again, "demo_exp");
        Crew(again, labAgain);
        var d = Datum("probe@BodyInSpaceLow", 10);
        PutTwo(again, labAgain, Filed(d), expAgain, PartScienceState.Empty.WithModule(new ExperimentModuleState(0, true, false, d)));
        Assert.Equal("this lab already has that result", again.LabCollectAllRefusal(P, labAgain));
        Assert.Equal("this lab already has that result", again.LabCollectAll(P, labAgain));
        Assert.NotNull(again.ScienceStateOf(P, expAgain).Module(0).Data);
    }

}
