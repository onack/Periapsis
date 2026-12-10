// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 486: the contracts panel's rows. A part test has its situation as a row of its own beside the altitude and speed limits, and each row reads as met while the vessel is inside it (live), or always once the parameter is complete.</summary>
public class ContractsPanel486Tests
{
    private static VesselObservation Vessel(ContractSituation situation, string body = "Home", double altitude = 0.0, double speed = 0.0, double density = 0.0, double? ap = null, double? pe = null, double? inc = null) =>
        new("Probe", body, situation, altitude, speed, density, ap, pe, inc, false, new List<string>(), new List<PartRef>(), new List<PartRef>());

    private static ContractParameter SplashedTest() => new()
    {
        Id = 1, Kind = ParameterKind.TestPart, PartName = "engineX", Body = "Home", TestSituation = ContractSituation.Splashed,
        TitleKey = ContractTextKeys.TestParameter, TitleArgs = new List<string> { "Engine X" },
        Constraints = new List<ParamConstraint>
        {
            new() { Type = "ALTITUDEENV", Test = "GT", Number = 0 }, new() { Type = "ALTITUDEENV", Test = "LT", Number = 100 },
            new() { Type = "SPEEDENV", Test = "LT", Number = 50 },
        },
    };

    private static MissionControlModel Model() => ContractsSession421Tests.CareerSession().Item1.MissionControl;

    [Fact]
    public void The_live_test_reads_each_condition_against_the_vessel()
    {
        var p = SplashedTest();
        // Right place, inside both limits.
        Assert.Equal(new TestLive(true, true, true, true), ContractEngine.LiveTest(p, Vessel(ContractSituation.Splashed, altitude: 10, speed: 20)));
        // Flying over the sea: the situation is off, the limits still hold.
        Assert.Equal(new TestLive(false, true, true, true), ContractEngine.LiveTest(p, Vessel(ContractSituation.Flying, altitude: 10, speed: 20)));
        // Too fast and too high, in the right place.
        Assert.Equal(new TestLive(true, false, false, true), ContractEngine.LiveTest(p, Vessel(ContractSituation.Splashed, altitude: 500, speed: 90)));
        // Another body.
        Assert.False(ContractEngine.LiveTest(p, Vessel(ContractSituation.Splashed, body: "Moon", altitude: 10, speed: 20)).Situation);
        // Every situation answers only for itself.
        foreach (var situation in Enum.GetValues<ContractSituation>())
            Assert.Equal(situation == ContractSituation.Splashed, ContractEngine.LiveTest(p, Vessel(situation)).Situation);
    }

    [Fact]
    public void A_part_test_has_the_situation_as_its_own_row_and_lights_the_rows_that_hold()
    {
        var model = Model();
        var p = SplashedTest();
        var plain = model.ParameterOf(p);
        Assert.Equal("Situation: splashed down at Home", plain.ConditionRows[0].Text);
        Assert.Equal(5, plain.ConditionRows.Count); // situation, altitude, speed, part aboard, activation (plan 900)
        Assert.EndsWith("above sea level", plain.ConditionRows[1].Text);
        Assert.All(plain.ConditionRows, c => Assert.False(c.Met)); // no vessel given: nothing is lit

        var shown = model.ParameterOf(p, Vessel(ContractSituation.Splashed, altitude: 10, speed: 90));
        Assert.True(shown.ConditionRows[0].Met);   // situation
        Assert.True(shown.ConditionRows[1].Met);   // altitude between 0 and 100
        Assert.False(shown.ConditionRows[2].Met);  // speed below 50 with 90
        Assert.Equal("[ ]", shown.Mark);
        // The altitude and speed texts are also lines (Mission Control lists them); the panel shows the rows instead.
        Assert.Contains(shown.Lines, l => l == shown.ConditionRows[1].Text);
        Assert.Contains(shown.Lines, l => l == shown.ConditionRows[2].Text);

        // The situation stops holding: its row goes back to unlit.
        var left = model.ParameterOf(p, Vessel(ContractSituation.Flying, altitude: 10, speed: 20));
        Assert.False(left.ConditionRows[0].Met);
        Assert.True(left.ConditionRows[2].Met);

        // A launch-site test reads the launch site in words, and the pad is the pre-launch situation.
        var pad = SplashedTest();
        pad.TestSituation = ContractSituation.PreLaunch;
        Assert.Equal("Situation: at the launch site", model.ParameterOf(pad).ConditionRows[0].Text);
        Assert.True(model.ParameterOf(pad, Vessel(ContractSituation.PreLaunch, altitude: 70, speed: 0)).ConditionRows[0].Met);
        Assert.False(model.ParameterOf(pad, Vessel(ContractSituation.Landed, altitude: 70, speed: 0)).ConditionRows[0].Met);
    }

    [Fact]
    public void A_completed_parameter_keeps_every_condition_lit_whatever_the_vessel_does()
    {
        var model = Model();
        var p = SplashedTest();
        p.State = ParameterState.Complete;
        var shown = model.ParameterOf(p, Vessel(ContractSituation.Orbiting, altitude: 100000, speed: 2000));
        Assert.Equal("[x]", shown.Mark);
        Assert.All(shown.ConditionRows, c => Assert.True(c.Met));
        // Not live and complete: lit as well.
        Assert.All(model.ParameterOf(p).ConditionRows, c => Assert.True(c.Met));
    }

    [Fact]
    public void A_situation_goal_lights_while_the_vessel_is_in_it_and_an_orbit_lights_each_limit()
    {
        var model = Model();
        var splash = new ContractParameter { Id = 1, Kind = ParameterKind.ReachSituation, Body = "Home", Goal = SituationGoal.Splashed, TitleKey = ContractTextKeys.TestParameter, TitleArgs = new List<string> { "x" } };
        Assert.True(model.ParameterOf(splash, Vessel(ContractSituation.Splashed)).LiveMet);
        Assert.False(model.ParameterOf(splash, Vessel(ContractSituation.Flying)).LiveMet);
        Assert.False(model.ParameterOf(splash, Vessel(ContractSituation.Splashed, body: "Moon")).LiveMet);
        Assert.False(model.ParameterOf(splash).LiveMet);
    }

    // ---- plan 900: every condition of a line is its own row ----

    private static ContractParameter Survey(WaypointBand band, bool eva = false, bool crew = false) => new()
    {
        Id = 1, Kind = ParameterKind.SurveyPoint, Body = "Home", Latitude = 10.0, Longitude = 20.0, RangeMetres = 5000.0, Band = band, BandThreshold = 12000.0,
        ExperimentId = "temperatureScan", ExperimentTitle = "Thermometer", NeedsEva = eva, NeedsCrew = crew,
        TitleKey = ContractTextKeys.TestParameter, TitleArgs = new List<string> { "x" },
    };

    private static VesselObservation AtSite(ContractSituation situation, double altitude, double latitude, double longitude, bool person = false, params string[] crew)
    {
        var at = Periapsis.Sim.Frames.BodyFixedFrame.ToCartesian(latitude * System.Math.PI / 180.0, longitude * System.Math.PI / 180.0, 600000.0 + altitude);
        return new VesselObservation("Probe", "Home", situation, altitude, 0.0, 0.0, null, null, null, person, crew, new List<PartRef>(), new List<PartRef>(), BodyFixed: at);
    }

    [Fact]
    public void An_eva_report_survey_completes_on_the_eva_row_and_never_shows_a_raw_experiment_id()
    {
        var model = Model();
        var p = Survey(WaypointBand.Ground, eva: true);
        p.ExperimentId = "evaReport";
        p.ExperimentTitle = null; // a configured survey names the experiment by id only
        var rows = model.ParameterOf(p).ConditionRows.Select(c => c.Text).ToArray();
        Assert.Contains("Run it on EVA (a person outside)", rows);
        Assert.DoesNotContain(rows, r => r.Contains("Run the experiment") || r.Contains("evaReport"));
        // A non-implied experiment without a known title is dropped rather than shown as its id.
        p.ExperimentId = "someInternalScan";
        Assert.DoesNotContain(model.ParameterOf(p).ConditionRows.Select(c => c.Text), r => r.Contains("someInternalScan"));
        Assert.True(MissionControlModel.ExperimentImpliedBySituation(new ContractParameter { ExperimentId = "surfaceSample", NeedsEva = true }));
        Assert.False(MissionControlModel.ExperimentImpliedBySituation(new ContractParameter { ExperimentId = "surfaceSample", NeedsEva = false }));
    }

    [Fact]
    public void A_survey_line_shows_each_condition_and_ticks_it_as_the_vessel_meets_it_and_a_person_or_crew_need_is_a_row_too()
    {
        var model = Model();
        var p = Survey(WaypointBand.Low);
        var plain = model.ParameterOf(p);
        Assert.Equal(new[] { "At Home", "Within 5,000 m of the site", "Off the ground, below 12,000 m above sea level", "Run the experiment: Thermometer" }, plain.ConditionRows.Select(c => c.Text).ToArray());
        Assert.All(plain.ConditionRows, c => Assert.False(c.Met));

        // Over the site and low enough: place, range and band tick, the experiment waits.
        var over = model.ParameterOf(p, AtSite(ContractSituation.Flying, 3000, 10.0, 20.0)).ConditionRows;
        Assert.True(over[0].Met);
        Assert.True(over[1].Met);
        Assert.True(over[2].Met);
        Assert.False(over[3].Met);
        // Too high: only the band drops out.
        var high = model.ParameterOf(p, AtSite(ContractSituation.Flying, 20000, 10.0, 20.0)).ConditionRows;
        Assert.True(high[1].Met);
        Assert.False(high[2].Met);
        // Far away (20 degrees of latitude): the range drops out.
        Assert.False(model.ParameterOf(p, AtSite(ContractSituation.Flying, 3000, 30.0, 20.0)).ConditionRows[1].Met);
        // Run: every row stays ticked.
        p.State = ParameterState.Complete;
        Assert.All(model.ParameterOf(p).ConditionRows, c => Assert.True(c.Met));

        // A survey that needs a person outside or crew has that as a row too.
        var eva = model.ParameterOf(Survey(WaypointBand.Ground, eva: true), AtSite(ContractSituation.Landed, 100, 10.0, 20.0)).ConditionRows;
        Assert.Contains(eva, c => c.Text.StartsWith("Run it on EVA", StringComparison.Ordinal) && !c.Met);
        Assert.Contains(eva, c => c.Text == "On the ground" && c.Met);
        Assert.Contains(model.ParameterOf(Survey(WaypointBand.Ground, eva: true), AtSite(ContractSituation.Landed, 100, 10.0, 20.0, person: true)).ConditionRows, c => c.Text.StartsWith("Run it on EVA", StringComparison.Ordinal) && c.Met);
        var crewed = Survey(WaypointBand.High, crew: true);
        Assert.Contains(model.ParameterOf(crewed, AtSite(ContractSituation.Orbiting, 90000, 10.0, 20.0)).ConditionRows, c => c.Text == "Crew aboard" && !c.Met);
        Assert.Contains(model.ParameterOf(crewed, AtSite(ContractSituation.Orbiting, 90000, 10.0, 20.0, false, "Jeb")).ConditionRows, c => c.Text == "Crew aboard" && c.Met);
        Assert.Contains(model.ParameterOf(crewed).ConditionRows, c => c.Text == "Above 12,000 m above sea level");
    }


    [Fact]
    public void A_visit_with_people_and_a_rescue_split_the_people_from_the_place()
    {
        var model = Model();
        var visit = new ContractParameter { Id = 1, Kind = ParameterKind.ReachSituation, Body = "Home", Goal = SituationGoal.Orbit, People = new List<string> { "Ann" }, TitleKey = ContractTextKeys.TestParameter, TitleArgs = new List<string> { "x" } };
        var orbitWithout = Vessel(ContractSituation.Orbiting);
        var rows = model.ParameterOf(visit, orbitWithout).ConditionRows;
        Assert.Equal("In orbit of Home", rows[1].Text);
        Assert.False(rows[0].Met); // Ann is not aboard
        Assert.True(rows[1].Met);
        Assert.False(model.ParameterOf(visit, orbitWithout).LiveMet);

        var rescue = new ContractParameter { Id = 2, Kind = ParameterKind.RescuePerson, PersonName = "Bob", TitleKey = ContractTextKeys.TestParameter, TitleArgs = new List<string> { "x" } };
        var rescueRows = model.ParameterOf(rescue, new VesselObservation("Probe", "Home", ContractSituation.Orbiting, 0, 0, 0, null, null, null, false, new List<string> { "Bob" }, new List<PartRef>(), new List<PartRef>())).ConditionRows;
        Assert.True(rescueRows[0].Met);
        Assert.False(rescueRows[1].Met); // home is the parameter's own mark
    }

    [Fact]
    public void A_part_with_no_accepted_test_has_no_contract_label_and_a_sandbox_game_has_none_at_all()
    {
        var (s, _) = ContractsSession421Tests.CareerSession();
        Assert.Null(s.ContractTestLabelOf("engineX"));
        var (sandbox, _) = ContractsSession421Tests.CareerSession(Periapsis.Sim.Save.GameModeRules.Sandbox, 0);
        Assert.Null(sandbox.ContractTestLabelOf("engineX"));
    }

    [Fact]
    public void The_tracker_signature_changes_when_a_condition_turns_green()
    {
        var model = Model();
        var p = SplashedTest();
        var contractRow = new MissionControlModel.TrackerContract(1, "t", "", new List<MissionControlParameter> { model.ParameterOf(p) });
        var litRow = new MissionControlModel.TrackerContract(1, "t", "", new List<MissionControlParameter> { model.ParameterOf(p, Vessel(ContractSituation.Splashed, altitude: 10, speed: 20)) });
        Assert.NotEqual(MissionControlModel.TrackerSignature(new[] { contractRow }), MissionControlModel.TrackerSignature(new[] { litRow }));
        Assert.Equal(MissionControlModel.TrackerSignature(new[] { litRow }), MissionControlModel.TrackerSignature(new[] { litRow }));
    }
}
