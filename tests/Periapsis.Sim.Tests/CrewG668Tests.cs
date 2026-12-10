// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Physics;
using Periapsis.Sim.Career;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 668: g blackout and the experience line. The expected numbers are hand-worked from the install's <c>Physics.cfg</c> keys (<see cref="KerbalGSettings"/>: offset 900, power 4,
/// decay power 2, clamp 20, warn 30,000, loss 60,000, base 3 s, time multiplier 0.0001, max increment 1.5) and the formula of <see cref="CrewGLoadRules"/> ([H]).
/// </summary>
public class CrewG668Tests
{
    private static readonly KerbalGSettings S = new();

    // ---- the rules ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_break_even_is_the_fourth_root_of_the_offset()
    {
        Assert.Equal(System.Math.Pow(900.0, 0.25), CrewGLoadRules.MaxSustainableG(S, 1.0), 9);
        Assert.Equal(5.4772, CrewGLoadRules.MaxSustainableG(S, 1.0), 3);
        Assert.Equal(10.9545, CrewGLoadRules.MaxSustainableG(S, 2.0), 3);
    }

    [Theory]
    [InlineData(20.0, 159100.0)]    // 20^4 - 900
    [InlineData(100.0, 159100.0)]   // clamped to 20
    [InlineData(0.0, -900.0)]       // -900 * (900/900)^2
    [InlineData(1.0, -898.0011)]    // -900 * (899/900)^2 = -899^2 / 900 = -808201 / 900
    public void The_load_changes_by_g_to_the_fourth_less_the_offset_and_drains_squared(double g, double expected)
    {
        Assert.Equal(expected, CrewGLoadRules.Increment(S, g, 1.0), 2);
    }

    [Fact]
    public void Ten_g_warns_at_the_fourth_second_and_passes_out_at_the_seventh()
    {
        var state = default(CrewGState);
        var events = new List<CrewGEvent>();
        for (var i = 0; i < 7; i++)
        {
            (state, var ev) = CrewGLoadRules.Step(S, state, 10.0, 1.0, 1.0);
            events.Add(ev);
        }
        // 9,100 a second: 27,300 after three, 36,400 after four (warn), 54,600 after six, clamped to 60,000 after seven (loss).
        Assert.Equal(new[] { CrewGEvent.None, CrewGEvent.None, CrewGEvent.None, CrewGEvent.Warned, CrewGEvent.None, CrewGEvent.None, CrewGEvent.Lost }, events);
        Assert.True(state.Unconscious);
        Assert.Equal(60000.0, state.GExperienced, 6);
        Assert.Equal(3.0, state.UnconsciousSeconds, 9);
    }

    [Fact]
    public void Staying_under_high_g_builds_unconscious_time_up_to_the_cap_per_second()
    {
        var state = new CrewGState(60000.0, true, 3.0);
        // 20 g: change 159,100 a second times 0.0001 = 15.9, capped at 1.5, less the second that passes: +0.5 a second.
        (state, _) = CrewGLoadRules.Step(S, state, 20.0, 1.0, 1.0);
        Assert.Equal(3.5, state.UnconsciousSeconds, 9);
        // 10 g: 9,100 * 0.0001 = 0.91, less 1: -0.09.
        (state, _) = CrewGLoadRules.Step(S, state, 10.0, 1.0, 1.0);
        Assert.Equal(3.41, state.UnconsciousSeconds, 9);
    }

    [Fact]
    public void A_person_comes_round_when_the_time_has_run_and_the_load_is_below_the_threshold()
    {
        var state = new CrewGState(60000.0, true, 3.0);
        var events = new List<CrewGEvent>();
        for (var i = 0; i < 3; i++)
        {
            (state, var ev) = CrewGLoadRules.Step(S, state, 0.0, 1.0, 1.0);
            events.Add(ev);
        }
        Assert.Equal(new[] { CrewGEvent.None, CrewGEvent.None, CrewGEvent.Woke }, events);
        Assert.False(state.Unconscious);
        Assert.Equal(60000.0 - 3 * 900.0, state.GExperienced, 6);
    }

    [Fact]
    public void While_the_load_stays_clamped_at_the_threshold_nobody_wakes()
    {
        var state = new CrewGState(60000.0, true, 0.5);
        (state, var ev) = CrewGLoadRules.Step(S, state, 12.0, 1.0, 5.0);
        Assert.True(state.Unconscious);
        Assert.Equal(CrewGEvent.None, ev);
    }

    [Fact]
    public void Endurance_raises_the_sustainable_g_and_a_tourist_lowers_it()
    {
        var pilot5 = CrewGLoadRules.Endurance(S, 2.0, 1.0, 0.0, false);
        Assert.Equal(2.0, pilot5, 9);
        Assert.True(CrewGLoadRules.Increment(S, 10.0, pilot5) < 0.0); // 10 g is under a level-5 pilot's 10.95 g
        Assert.True(CrewGLoadRules.Increment(S, 10.0, 1.0) > 0.0);
        Assert.Equal(1.5, CrewGLoadRules.Endurance(S, 1.0, 1.0, 1.0, false), 9);  // full courage
        Assert.Equal(1.5, CrewGLoadRules.Endurance(S, 1.0, 1.0, 0.0, true), 9);   // badass
        Assert.Equal(1.25, CrewGLoadRules.Endurance(S, 1.0, 1.0, 0.5, false), 9); // half courage
        Assert.Equal(0.75 * 1.5, CrewGLoadRules.Endurance(S, 0.75, 1.5, 0.0, false), 9);
        Assert.Equal(4.108, CrewGLoadRules.MaxSustainableG(S, 0.75), 3); // a tourist
    }

    [Fact]
    public void Without_the_clamp_the_load_keeps_building_and_the_dimming_follows_the_load()
    {
        var open = S with { ClampGExperienced = false };
        var (state, _) = CrewGLoadRules.Step(open, new CrewGState(59000.0, false, 0.0), 20.0, 1.0, 2.0);
        Assert.True(state.GExperienced > 60000.0);
        Assert.Equal(0.0, CrewGLoadRules.Dimming(S, new CrewGState(30000.0, false, 0)), 9);
        Assert.Equal(0.5, CrewGLoadRules.Dimming(S, new CrewGState(45000.0, false, 0)), 9);
        Assert.Equal(1.0, CrewGLoadRules.Dimming(S, new CrewGState(0.0, true, 1)), 9);
    }

    // ---- the option ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_option_is_listed_off_by_default_on_in_hard_and_round_trips_through_the_stored_difficulty()
    {
        Assert.Contains(DifficultyOptions.For("Career"), o => o.Id == "gKerbalLimits");
        Assert.Contains(DifficultyOptions.For("Career"), o => o.Id == "kerbalGToleranceMultiplier");
        Assert.False(DifficultyPresets.Create(DifficultyPresets.NormalName).GKerbalLimits);
        Assert.True(DifficultyPresets.Create(DifficultyPresets.HardName).GKerbalLimits);
        var d = DifficultyPresets.Create(DifficultyPresets.HardName);
        d.KerbalGToleranceMultiplier = 1.5;
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<GameDifficulty>(Newtonsoft.Json.JsonConvert.SerializeObject(d))!;
        Assert.True(back.GKerbalLimits);
        Assert.Equal(1.5, back.KerbalGToleranceMultiplier, 9);
        Assert.False(Newtonsoft.Json.JsonConvert.DeserializeObject<GameDifficulty>("{}")!.GKerbalLimits);
    }

    // ---- the session -----------------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession Session(bool limits, double tolerance = 1.0)
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        s.GameMode = "Career";
        var d = DifficultyPresets.ForMode("Career");
        d.EnableKerbalExperience = false; // everybody top level: a pilot's endurance is the level-5 modifier
        d.GKerbalLimits = limits;
        d.KerbalGToleranceMultiplier = tolerance;
        s.Difficulty = d;
        s.CrewTraitCatalogue = Periapsis.Data.Crew.TraitCatalogue.FromText("""
            EXPERIENCE_TRAIT
            {
                name = Pilot
                EFFECT
                {
                    name = GeeForceTolerance
                    modifiers = 1.3, 1.45, 1.6, 1.85, 2.0
                }
            }
            """);
        return s;
    }

    private static string Pilot(DemoFreePlaySession s) => s.PrimaryCrew.Values.Single().Single();

    private static void Run(DemoFreePlaySession s, double seconds, double g)
    {
        s.CrewGLoadOverride = g;
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.1); i++)
            s.Step(0.1);
    }

    [Fact]
    public void With_the_option_off_g_does_nothing()
    {
        var s = Session(limits: false);
        var name = Pilot(s);
        var before = s.Roster.Find(name)!;
        Run(s, 15.0, 15.0);
        Assert.False(s.IsCrewUnconscious(name));
        Assert.False(s.CrewAllUnconscious);
        Assert.Equal(0.0, s.CrewDimming, 9);
        Assert.Same(before.Preserved, s.Roster.Find(name)!.Preserved);
        Assert.Empty(s.CrewGLines(before));
    }

    [Fact]
    public void A_crewed_craft_without_a_probe_core_loses_control_when_everybody_aboard_is_out_and_gets_it_back()
    {
        var s = Session(limits: true);
        var name = Pilot(s);
        Assert.True(s.HasControlAuthority);
        // A one-pod craft: the pilot (a level-5 pilot, endurance 2: 20 g counts as 10) sits in the only seat. 9,100 a second: out after 6.6 s; the control is gone.
        Run(s, 5.0, 20.0);
        Assert.False(s.IsCrewUnconscious(name));
        Run(s, 4.0, 20.0);
        Assert.True(s.IsCrewUnconscious(name));
        Assert.True(s.CrewAllUnconscious);
        Assert.False(s.HasControlAuthority);
        Assert.Equal(DemoFreePlaySession.CrewUnconsciousNoControlMessage, s.ControlLostReason);
        Assert.Equal(1.0, s.CrewDimming, 9);
        Assert.Equal(ActionText.Unconscious, s.EvaRefusal(name));
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title == name + ": lost consciousness!");
        // Back to 1 g: the load drops below the threshold at once and the unconscious time (3 s plus what built) runs out.
        Run(s, 8.0, 1.0);
        Assert.False(s.IsCrewUnconscious(name));
        Assert.True(s.HasControlAuthority);
        Assert.Null(s.ControlLostReason);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title == name + ": regained consciousness.");
    }

    [Fact]
    public void A_pilot_at_level_five_sustains_what_a_default_person_cannot()
    {
        var s = Session(limits: true);
        var name = Pilot(s);
        var member = s.Roster.Find(name)!;
        Assert.Equal(2.0, s.CrewEndurance(member), 1); // the install's level-5 pilot modifier 2.0, courage and badass aside
        Run(s, 30.0, 10.0);
        Assert.False(s.IsCrewUnconscious(name)); // 10 g is under the pilot's sustainable g
        var weak = Session(limits: true, tolerance: 0.5);
        Run(weak, 6.0, 12.0);
        Assert.True(weak.IsCrewUnconscious(Pilot(weak))); // tolerance halved: endurance 1, 12 g is 19,836 a second, out after 3 s
    }

    [Fact]
    public void The_load_and_the_flag_are_saved_in_the_rosters_own_fields_and_read_back()
    {
        var s = Session(limits: true);
        var name = Pilot(s);
        Run(s, 9.0, 20.0);
        var saved = s.Roster.Find(name)!;
        Assert.True(saved.PairFlag(DemoFreePlaySession.OutDueToGKey));
        Assert.True(saved.PairNumber(DemoFreePlaySession.GExperiencedKey) > 0.0);
        // Through the save's node and back.
        var roster = CrewRosterConfig.Read(CrewRosterConfig.Write(s.Roster.Clone()));
        var again = roster.Find(name)!;
        Assert.True(again.PairFlag(DemoFreePlaySession.OutDueToGKey));
        Assert.Equal(saved.PairNumber(DemoFreePlaySession.GExperiencedKey)!.Value, again.PairNumber(DemoFreePlaySession.GExperiencedKey)!.Value, 6);
        // A fresh session that is given that roster entry starts the person out.
        var fresh = Session(limits: true);
        fresh.World.Roster.Update(Pilot(fresh), m => m.WithPair(DemoFreePlaySession.GExperiencedKey, "60000").WithPair(DemoFreePlaySession.OutDueToGKey, "True"));
        Assert.True(fresh.IsCrewUnconscious(Pilot(fresh)));
        Assert.Equal(60000.0, fresh.CrewGStateOf(Pilot(fresh)).GExperienced, 6);
    }

    [Fact]
    public void The_crew_window_lines_name_the_endurance_and_the_experience()
    {
        var s = Session(limits: true);
        var member = s.Roster.Find(Pilot(s))!;
        var lines = s.CrewGLines(member);
        Assert.Contains(lines, l => l.StartsWith("Endurance: 2", StringComparison.Ordinal));
        Assert.Contains(lines, l => l == "G load: 0 % of blackout");
        Assert.Null(s.ExperienceLine(member)); // experience off in this fixture: everybody is top level

        var career = EvaSessionTests.CreatePodOnTheGround();
        career.GameMode = "Career";
        var d = DifficultyPresets.ForMode("Career");
        d.EnableKerbalExperience = true;
        career.Difficulty = d;
        var pilot = career.Roster.Find(Pilot(career))!;
        career.World.Roster.Update(pilot.Name, m => m.WithPair("extraXP", "9"));
        Assert.Equal("Experience: 9 points (next level at 16)", career.ExperienceLine(career.Roster.Find(pilot.Name)!));
    }
}
