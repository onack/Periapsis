// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Sim.Career;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 408 (career step 11): experience from flight logs, the level thresholds, the mode rules, recovery crediting, the stability-assist rule, hiring and the level gates. The expected
/// numbers are hand-worked from the rules of <c>docs/35-crew-experience.md</c> (wiki source, [P]), not from the code under test: body "Far" has multiplier 5, "Near" 2, "Home" is the home body.
/// </summary>
public class CrewExperience408Tests
{
    private static readonly Func<string, bool> IsHome = b => b == "Home";
    private static readonly Func<string, double> Multiplier = b => b switch { "Far" => 5.0, "Near" => 2.0, _ => 1.0 };

    private static FlightLogEntry E(int flight, string ev, string? body) => new(flight, ev, body);

    // ---- thresholds ----------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(1.99, 0)]
    [InlineData(2.0, 1)]
    [InlineData(8.0, 2)]
    [InlineData(16.0, 3)]
    [InlineData(32.0, 4)]
    [InlineData(64.0, 5)]
    [InlineData(5000.0, 5)]
    public void Level_follows_the_thresholds_0_2_8_16_32_64(double points, int level)
    {
        Assert.Equal(level, CrewExperienceRules.LevelFor(points));
        Assert.Equal(level, CrewExperienceRules.Summarise(points).Level);
    }

    [Fact]
    public void Summary_names_the_next_threshold_and_draws_five_stars()
    {
        var s = CrewExperienceRules.Summarise(9.0);
        Assert.Equal(2, s.Level);
        Assert.Equal(16.0, s.NextLevelPoints);
        Assert.Equal("**---", s.Stars);
        Assert.Null(CrewExperienceRules.Maximum.NextLevelPoints);
        Assert.Equal("*****", CrewExperienceRules.Maximum.Stars);
    }

    // ---- points from a log ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void Home_body_gives_fixed_points_and_the_most_valuable_achievement_only()
    {
        // Flight 1, suborbit 0, orbit 2, landing 0: the best is the orbit, 2 points; nothing else adds.
        var log = new[] { E(0, "Flight", "Home"), E(0, "Suborbit", "Home"), E(0, "Orbit", "Home"), E(0, "Land", "Home"), E(0, "Recover", null) };
        Assert.Equal(2.0, CrewExperienceRules.PointsFor(log, IsHome, Multiplier), 9);
    }

    [Fact]
    public void Other_bodies_give_base_points_times_the_multiplier_and_a_flag_beats_a_landing()
    {
        // Far x5: fly-by 5, landing 11.5, flag 12.5 -> 12.5. Near x2: orbit 3, fly-by 2 -> 3. Home: orbit 2. Total 17.5.
        var log = new[]
        {
            E(0, "Flyby", "Far"), E(0, "Land", "Far"), E(1, "PlantFlag", "Far"),
            E(1, "Orbit", "Near"), E(1, "Flyby", "Near"), E(1, "Orbit", "Home"), E(1, "Escape", "Far"),
        };
        var points = CrewExperienceRules.PointsFor(log, IsHome, Multiplier);
        Assert.Equal(17.5, points, 9);
        Assert.Equal(3, CrewExperienceRules.LevelFor(points));
    }

    [Fact]
    public void An_achievement_counts_once_however_many_flights_repeat_it_and_extra_points_add()
    {
        var once = new[] { E(0, "Land", "Far") };
        var again = new[] { E(0, "Land", "Far"), E(1, "Land", "Far"), E(2, "Land", "Far") };
        Assert.Equal(11.5, CrewExperienceRules.PointsFor(once, IsHome, Multiplier), 9);
        Assert.Equal(11.5, CrewExperienceRules.PointsFor(again, IsHome, Multiplier), 9);
        Assert.Equal(13.5, CrewExperienceRules.PointsFor(again, IsHome, Multiplier, extraPoints: 2.0), 9);
    }

    [Fact]
    public void Events_without_value_and_without_a_body_give_nothing()
    {
        var log = new[] { E(0, "ExitVessel", "Far"), E(0, "BoardVessel", "Far"), E(0, "Suborbit", "Far"), E(0, "Escape", "Far"), E(0, "Die", null), E(0, "Recover", null) };
        Assert.Equal(0.0, CrewExperienceRules.PointsFor(log, IsHome, Multiplier), 9);
    }

    [Theory]
    [InlineData("Flyby", 1.0, 1.0)]
    [InlineData("Orbit", 1.5, 2.0)]
    [InlineData("Flight", 2.0, 1.0)]
    [InlineData("Land", 2.3, 0.0)]
    [InlineData("PlantFlag", 2.5, 0.0)]
    public void The_two_point_tables(string ev, double away, double home)
    {
        Assert.Equal(away, CrewExperienceRules.BasePoints(ev), 9);
        Assert.Equal(home, CrewExperienceRules.HomePoints(ev), 9);
    }

    // ---- the log in the roster entry -----------------------------------------------------------------------------------------------

    private static CrewMember Person(string name = "Ada Test") => new(name, CrewRole.Pilot, CrewStatus.Available);

    [Fact]
    public void Recording_and_committing_keep_the_reference_saves_shape()
    {
        var m = CrewFlightLog.Record(Person(), "Flight", "Home");
        m = CrewFlightLog.Record(m, "Flight", "Home");
        m = CrewFlightLog.Record(m, "Orbit", "Home");
        Assert.Equal(2, CrewFlightLog.Current(m).Count);
        Assert.Empty(CrewFlightLog.Career(m));

        m = CrewFlightLog.Commit(m);
        var career = CrewFlightLog.Career(m);
        Assert.Equal(new[] { "Flight,Home", "Orbit,Home", "Recover" }, career.Select(e => e.ValueText).ToArray());
        Assert.All(career, e => Assert.Equal(0, e.Flight));
        Assert.Empty(CrewFlightLog.Current(m));
        Assert.Equal(1, CrewFlightLog.FlightNumber(m));

        // The next flight is number 1 and keeps its own numbers in the career log.
        m = CrewFlightLog.Commit(CrewFlightLog.Record(m, "Land", "Far"));
        Assert.Equal(new[] { 0, 0, 0, 1, 1 }, CrewFlightLog.Career(m).Select(e => e.Flight).ToArray());
        var node = m.NodeOf("CAREER_LOG")!;
        Assert.Equal("flight", node.Pairs.First().Key);
        Assert.Equal("2", node.Pairs.First().Value);
        Assert.Contains(node.Pairs, p => p.Key == "1" && p.Value == "Land,Far");
        Assert.Contains(node.Pairs, p => p.Key == "1" && p.Value == "Recover");
    }

    [Fact]
    public void Parse_reads_the_save_value_with_and_without_a_body()
    {
        Assert.True(CrewExperienceRules.TryParseValue("4", "Flight,Home", out var a));
        Assert.Equal(new FlightLogEntry(4, "Flight", "Home"), a);
        Assert.True(CrewExperienceRules.TryParseValue("7", "Recover", out var b));
        Assert.Equal(new FlightLogEntry(7, "Recover", null), b);
        Assert.False(CrewExperienceRules.TryParseValue("flight", "28", out _));
        Assert.False(CrewExperienceRules.TryParseValue("3", "", out _));
    }

    [Fact]
    public void The_log_survives_a_roster_write_and_read()
    {
        var roster = new CrewRoster(new[] { CrewFlightLog.Commit(CrewFlightLog.Record(Person(), "Orbit", "Home")).WithPair("extraXP", "3") });
        var read = CrewRosterConfig.Read(CrewRosterConfig.Write(roster));
        var m = read.Find("Ada Test")!;
        Assert.Equal(new[] { "Orbit,Home", "Recover" }, CrewFlightLog.Career(m).Select(e => e.ValueText).ToArray());
        Assert.Equal(1, CrewFlightLog.FlightNumber(m));
        Assert.Equal(3.0, m.ExtraPoints, 9);
    }

    // ---- the sessions --------------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession Session(string mode, bool experience = true, bool immediate = false)
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        s.GameMode = mode;
        var d = DifficultyPresets.ForMode(mode);
        d.EnableKerbalExperience = experience;
        d.KerbalsLevelUpImmediately = immediate;
        s.Difficulty = d;
        return s;
    }

    private static string Pilot(DemoFreePlaySession s) => s.PrimaryCrew.Values.Single().Single();

    [Theory]
    [InlineData("Sandbox", true)]
    [InlineData("Science", true)]
    [InlineData("Career", false)]
    public void Sandbox_and_science_make_everyone_top_level_and_career_starts_at_zero(string mode, bool top)
    {
        var s = Session(mode);
        var level = s.LevelOf(Pilot(s));
        Assert.Equal(top ? 5 : 0, level);
        Assert.Equal(mode == "Career", s.CrewExperienceEnabled);
    }

    [Fact]
    public void Career_with_the_option_off_makes_everyone_top_level()
    {
        var s = Session("Career", experience: false);
        Assert.False(s.CrewExperienceEnabled);
        Assert.Equal(5, s.LevelOf(Pilot(s)));
    }

    [Fact]
    public void The_logged_flight_counts_after_recovery_and_not_before()
    {
        var s = Session("Career");
        var name = Pilot(s);
        s.World.Roster.Update(name, m => CrewFlightLog.Record(CrewFlightLog.Record(m, "Orbit", s.World.Bodies.First(b => b.Id == s.PadBodyId).Name!), "Flight", s.World.Bodies.First(b => b.Id == s.PadBodyId).Name!));
        Assert.Equal(0, s.LevelOf(name));
        Assert.Equal(0.0, s.ExperienceOf(s.Roster.Find(name)!).Points, 9);

        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));
        // Home body: orbit 2 points beats flight 1: level 1.
        Assert.Equal(2.0, s.ExperienceOf(s.Roster.Find(name)!).Points, 9);
        Assert.Equal(1, s.LevelOf(name));
        Assert.Equal(CrewStatus.Available, s.Roster.Find(name)!.Status);
        Assert.Contains("Recover", CrewFlightLog.Career(s.Roster.Find(name)!).Select(e => e.Event));
    }

    [Fact]
    public void With_levelling_up_immediately_the_flight_in_progress_counts()
    {
        var s = Session("Career", immediate: true);
        var name = Pilot(s);
        var home = s.World.Bodies.First(b => b.Id == s.PadBodyId).Name!;
        s.World.Roster.Update(name, m => CrewFlightLog.Record(m, "Orbit", home));
        Assert.Equal(1, s.LevelOf(name));
    }

    [Fact]
    public void A_person_lost_with_their_vessel_gains_nothing()
    {
        var s = Session("Career");
        var name = Pilot(s);
        var home = s.World.Bodies.First(b => b.Id == s.PadBodyId).Name!;
        s.World.Roster.Update(name, m => CrewFlightLog.Record(m, "Orbit", home));
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Terminate));
        Assert.Equal(0, s.LevelOf(name));
        Assert.Empty(CrewFlightLog.Career(s.Roster.Find(name)!));
        Assert.Equal(CrewStatus.Missing, s.Roster.Find(name)!.Status);
    }

    [Fact]
    public void The_recorder_logs_the_situation_each_person_is_in_once()
    {
        var s = Session("Career");
        var name = Pilot(s);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        for (var i = 0; i < 5; i++)
            s.Step(2.0);
        var log = CrewFlightLog.Current(s.Roster.Find(name)!);
        // On the pad: landed at the home body, once.
        Assert.Single(log, e => e.Event == "Land");
        Assert.All(log, e => Assert.Equal(s.World.Bodies.First(b => b.Id == s.PadBodyId).Name, e.Body));
    }

    [Fact]
    public void Situations_map_to_the_events_the_log_gains()
    {
        Assert.Equal(new[] { "Land" }, DemoFreePlaySession.EventsFor(VesselSituation.Landed));
        Assert.Equal(new[] { "Flight" }, DemoFreePlaySession.EventsFor(VesselSituation.Flying));
        Assert.Equal(new[] { "Suborbit" }, DemoFreePlaySession.EventsFor(VesselSituation.SubOrbital));
        Assert.Equal(new[] { "Suborbit", "Orbit" }, DemoFreePlaySession.EventsFor(VesselSituation.Orbiting));
        Assert.Equal(new[] { "Escape", "Flyby" }, DemoFreePlaySession.EventsFor(VesselSituation.Escaping));
    }

    // ---- level gates -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Gates_follow_the_owner_observations()
    {
        Assert.NotNull(CrewTraits.RepackRefusal(0));
        Assert.Null(CrewTraits.RepackRefusal(1));
        Assert.NotNull(CrewTraits.LegRepairRefusal(CrewRole.Engineer, 1));
        Assert.Null(CrewTraits.LegRepairRefusal(CrewRole.Engineer, 2));
        Assert.NotNull(CrewTraits.WheelRepairRefusal(CrewRole.Engineer, 2));
        Assert.Null(CrewTraits.WheelRepairRefusal(CrewRole.Engineer, 3));
        // Plan 433 (owner design choices): antennas and radiators at level 4, solar panels at level 5.
        Assert.NotNull(CrewTraits.AntennaRepairRefusal(CrewRole.Engineer, 3));
        Assert.Null(CrewTraits.AntennaRepairRefusal(CrewRole.Engineer, 4));
        Assert.NotNull(CrewTraits.RadiatorRepairRefusal(CrewRole.Engineer, 3));
        Assert.Null(CrewTraits.RadiatorRepairRefusal(CrewRole.Engineer, 4));
        Assert.NotNull(CrewTraits.SolarRepairRefusal(CrewRole.Engineer, 4));
        Assert.Null(CrewTraits.SolarRepairRefusal(CrewRole.Engineer, 5));
        Assert.Equal("only an engineer can repair", CrewTraits.AntennaRepairRefusal(CrewRole.Pilot, 5));
        Assert.Equal("only an engineer can repair", CrewTraits.LegRepairRefusal(CrewRole.Pilot, 5));
        Assert.Equal("only an engineer can repair", CrewTraits.SolarRepairRefusal(CrewRole.Scientist, 5));
    }

    [Fact]
    public void Trait_modifiers_index_by_level_minus_one()
    {
        var catalogue = Periapsis.Data.Crew.TraitCatalogue.FromText("""
            EXPERIENCE_TRAIT
            {
                name = Scientist
                EFFECT
                {
                    name = VesselScienceReturn
                    modifiers = 1.05, 1.1, 1.15, 1.2, 1.25
                }
            }
            """);
        Assert.Equal(1.0, CrewTraits.Modifier(catalogue, CrewRole.Scientist, "VesselScienceReturn", 0), 9);
        Assert.Equal(1.05, CrewTraits.Modifier(catalogue, CrewRole.Scientist, "VesselScienceReturn", 1), 9);
        Assert.Equal(1.25, CrewTraits.Modifier(catalogue, CrewRole.Scientist, "VesselScienceReturn", 5), 9);
        Assert.Equal(1.0, CrewTraits.Modifier(catalogue, CrewRole.Pilot, "VesselScienceReturn", 5), 9);
    }

    [Fact]
    public void The_personal_parachute_needs_level_zero_for_a_pilot_and_one_for_the_rest()
    {
        var s = Session("Career");
        var name = Pilot(s);
        Assert.Null(s.GoEva(name));
        Assert.Null(s.EvaChuteLevelRefusal());

        // An engineer of level 0 is refused; with level 1 (extra points) and in sandbox (everyone top level) they are not.
        var s2 = Session("Career");
        var n2 = Pilot(s2);
        s2.World.Roster.Update(n2, m => m with { Role = CrewRole.Engineer });
        Assert.Null(s2.GoEva(n2));
        Assert.Equal("needs level 1", s2.EvaChuteLevelRefusal());
        s2.World.Roster.Update(n2, m => m.WithPair("extraXP", "2"));
        Assert.Null(s2.EvaChuteLevelRefusal());

        var s3 = Session("Sandbox");
        var n3 = Pilot(s3);
        s3.World.Roster.Update(n3, m => m with { Role = CrewRole.Scientist });
        Assert.Null(s3.GoEva(n3));
        Assert.Null(s3.EvaChuteLevelRefusal());
    }

    // ---- stability assist --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Assist_needs_a_pilot_aboard_or_an_sas_part()
    {
        var s = Session("Career");
        s.Step(0.02);
        Assert.True(s.SasAvailable);

        // A scientist alone is not enough, whatever the level.
        var name = Pilot(s);
        s.World.Roster.Update(name, m => m with { Role = CrewRole.Scientist });
        s.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(s.World.Vessels[0].Crew!));
        s.Step(0.02);
        Assert.False(s.SasAvailable);
        Assert.Contains("no pilot", s.SasRefusal);
        Assert.False(s.TriggerActionGroup(Periapsis.Sim.Craft.ActionGroupFlags.SAS).Message is null);

        // A pilot of level 0 is enough, and the same in sandbox, where they count as top level.
        s.World.Roster.Update(name, m => m with { Role = CrewRole.Pilot });
        s.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(s.World.Vessels[0].Crew!));
        s.Step(0.02);
        Assert.True(s.SasAvailable);
        Assert.Equal(0, s.SasServiceLevel);

        var box = Session("Sandbox");
        box.Step(0.02);
        Assert.True(box.SasAvailable);
        Assert.Equal(5, box.SasServiceLevel);
    }

    [Fact]
    public void A_craft_with_nobody_aboard_and_no_sas_part_has_no_assist_in_any_mode()
    {
        foreach (var mode in new[] { "Sandbox", "Science", "Career" })
        {
            var s = Session(mode);
            var name = Pilot(s);
            s.World.SetCrew(0, null);
            s.Step(0.02);
            Assert.False(s.SasAvailable);
            Assert.False(s.BuildFlightHudSnapshot()!.Value.SasAvailable);
            Assert.NotEmpty(s.SasRefusal!);
        }
    }

    // ---- hiring ------------------------------------------------------------------------------------------------------------------------

    private sealed class Purse : ICrewFunds
    {
        public double Balance { get; set; }

        public bool TrySpend(double amount)
        {
            if (Balance + 1e-9 < amount)
                return false;
            Balance -= amount;
            return true;
        }
    }

    [Fact]
    public void Hire_cost_rises_by_half_the_base_per_person_hired()
    {
        Assert.Equal(10000.0, CrewHiring.CostOf(0), 9);
        Assert.Equal(15000.0, CrewHiring.CostOf(1), 9);
        Assert.Equal(20000.0, CrewHiring.CostOf(2), 9);
        Assert.Equal(10000.0, CrewHiring.CostOf(-3), 9);
    }

    [Fact]
    public void Applicants_are_five_new_names_the_same_every_time_and_new_after_a_hire()
    {
        var roster = CrewRoster.Default();
        var hiring = new CrewHiring();
        var first = hiring.Applicants(71, roster);
        Assert.Equal(CrewHiring.ApplicantCount, first.Count);
        Assert.Equal(first.Select(a => a.Name), hiring.Applicants(71, roster).Select(a => a.Name));
        Assert.All(first, a => Assert.Null(roster.Find(a.Name)));
        Assert.Equal(first.Count, first.Select(a => a.Name).Distinct().Count());
        Assert.All(first, a => Assert.Equal("Applicant", a.SaveType));
        hiring.RecordHire();
        Assert.NotEqual(first.Select(a => a.Name), hiring.Applicants(71, roster).Select(a => a.Name));
    }

    [Fact]
    public void Hiring_pays_adds_the_person_as_crew_and_renews_the_list()
    {
        var s = Session("Career");
        var purse = new Purse { Balance = 12000 };
        s.CrewFunds = purse;
        var before = s.Roster.Members.Count;
        var chosen = s.Applicants()[2];

        Assert.Null(s.Hire(2));

        Assert.Equal(2000.0, purse.Balance, 9);
        Assert.Equal(before + 1, s.Roster.Members.Count);
        var hired = s.Roster.Find(chosen.Name)!;
        Assert.Equal("Crew", hired.SaveType);
        Assert.Equal(chosen.Role, hired.Role);
        Assert.Equal(CrewStatus.Available, hired.Status);
        Assert.Equal(1, s.Hiring.Hired);
        Assert.DoesNotContain(s.Applicants(), a => a.Name == chosen.Name);
        // The second hire costs 15,000: refused with the balance left alone.
        Assert.Equal("not enough funds", s.Hire(0));
        Assert.Equal(2000.0, purse.Balance, 9);
    }

    [Fact]
    public void Hiring_respects_the_capacity_and_the_mode_and_firing_needs_an_available_member()
    {
        var s = Session("Career");
        s.CrewCapacity = s.Roster.Members.Count(m => m.IsPlayerCrew);
        Assert.Equal("Astronaut Complex capacity reached", s.Hire(0));
        s.CrewCapacity = null;

        var box = Session("Sandbox");
        Assert.Empty(box.Applicants());
        Assert.Equal("crew are not hired in this game", box.Hire(0));
        Assert.Equal("crew are not dismissed in this game", box.Fire(box.Roster.Members[0].Name));

        var busy = Pilot(s);
        Assert.Equal("not available", s.Fire(busy));
        var idle = s.Roster.Members.First(m => m.Status == CrewStatus.Available).Name;
        Assert.Null(s.Fire(idle));
        Assert.Null(s.Roster.Find(idle));
        Assert.Equal("no such crew member", s.Fire("Nobody Here"));
    }

    // ---- the window's model, the hub click and the saved counts ---------------------------------------------------------------------------

    [Fact]
    public void The_complex_lists_the_roster_with_stars_and_the_applicants_in_career()
    {
        var s = Session("Career");
        s.CrewFunds = new Purse { Balance = 50000 };
        var model = AstronautComplexModel.Build(s);
        Assert.True(model.Hires);
        Assert.Equal(s.Roster.Members.Count(m => m.IsPlayerCrew), model.Crew.Count);
        Assert.All(model.Crew, r => Assert.Equal("-----", r.Stars));
        Assert.Contains(model.Crew, r => r.Status == "Assigned" && r.FireRefusal == "not available");
        Assert.Contains(model.Crew, r => r.Status == "Available" && r.FireRefusal is null);
        Assert.Equal(CrewHiring.ApplicantCount, model.Applicants.Count);
        Assert.All(model.Applicants, a => Assert.Null(a.HireRefusal));
        Assert.Contains("next hire 10,000 funds", model.Header);
        Assert.Contains("funds 50,000", model.Header);
    }

    [Fact]
    public void The_complex_in_sandbox_lists_the_roster_at_the_top_level_and_no_applicants()
    {
        var s = Session("Sandbox");
        var model = AstronautComplexModel.Build(s);
        Assert.False(model.Hires);
        Assert.Empty(model.Applicants);
        Assert.All(model.Crew, r => Assert.Equal("*****", r.Stars));
        Assert.Contains("everyone is top level", model.Header);
    }

    [Fact]
    public void The_astronaut_complex_is_a_hub_click_and_the_hired_counts_save_in_the_career_file()
    {
        Assert.Equal(HubClickKind.OpenAstronautComplex, HubFacilityRules.Resolve("AstronautComplex", vesselInWorld: false).Kind);
        var state = new CareerState { CrewHired = 3, ApplicantRound = 5 };
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(state);
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<CareerState>(json)!;
        Assert.Equal(3, back.CrewHired);
        Assert.Equal(5, back.ApplicantRound);
        Assert.Equal(0, Newtonsoft.Json.JsonConvert.DeserializeObject<CareerState>("{\"funds\": 5}")!.CrewHired);
    }

    [Fact]
    public void The_tracking_station_and_the_crew_panel_show_the_level_stars()
    {
        var s = Session("Career");
        var name = Pilot(s);
        s.World.Roster.Update(name, m => m.WithPair("extraXP", "8"));
        Assert.Equal(2, s.LevelOf(name));
        var info = s.TrackingInfoFor(0)!;
        Assert.Contains(info.CrewDescriptions!, d => d == name + " (Pilot **---)");
        var panel = CrewPanelModel.Build(s, "B");
        Assert.Equal("**---", panel.Rows.Single().Level);
        Assert.Contains("Level 2 **---", CrewPanelModel.TraitLines(s.Roster.Find(name), s.LevelText(s.Roster.Find(name)!)));
    }

    // ---- the difficulty option ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_experience_option_is_listed_in_career_only_and_defaults_on()
    {
        Assert.Contains(DifficultyOptions.For("Career"), o => o.Id == "enableKerbalExperience");
        Assert.Contains(DifficultyOptions.For("Career"), o => o.Id == "kerbalsLevelUpImmediately");
        Assert.DoesNotContain(DifficultyOptions.For("Science"), o => o.Id == "enableKerbalExperience");
        Assert.True(DifficultyPresets.ForMode("Career").EnableKerbalExperience);
        Assert.False(DifficultyPresets.ForMode("Career").KerbalsLevelUpImmediately);
        Assert.False(GameModeRules.HasCrewExperienceOption("Sandbox"));
        Assert.False(GameModeRules.HasCrewExperienceOption("Science"));
        Assert.True(GameModeRules.HasCrewExperienceOption("Career"));
    }
}
