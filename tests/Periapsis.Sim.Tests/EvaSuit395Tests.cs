// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 395: running, the headlamp, the helmet and what the roster says about a person. The helmet limits are those the install's person part declares
/// (the test part carries the same keys, checked against the install by <c>EvaSuitData395Tests</c>), so the numbers asserted are independent of the code under test.
/// </summary>
public class EvaSuit395Tests
{
    // The install's KerbalEVA module values (walk 0.8, strafe 0.5, run 2.2, helmet 0.177 atm +0.038, 223 K +10, 333 K -10).
    private const string SuitPart = """

        PART
        {
            name = kerbalEVA
            title = Person
            category = none
            mass = 0.09
            MODULE
            {
                name = KerbalEVA
                walkSpeed = 0.8
                strafeSpeed = 0.5
                runSpeed = 2.2
                helmetOffMinSafePressureAtm = 0.177
                helmetOffMinSafeTempK = 223.0
                helmetOffMaxSafeTempK = 333.0
                helmetOffMinSafePressureAtmMargin = 0.038
                helmetOffMinSafeTempKMargin = 10.0
                helmetOffMaxSafeTempKMargin = 10.0
            }
        }
        """;

    private static void Run(DemoFreePlaySession session, double seconds, EvaInput? hold = null)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
        {
            if (hold is { } input)
                session.SetEvaInputOverride(input, 1);
            session.Step(0.02);
        }
    }

    private static DemoFreePlaySession Outside(bool jetpackOn = false)
    {
        var session = EvaSessionTests.CreatePodOnTheGround(extraParts: SuitPart);
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        Run(session, 1.0);
        Assert.True(session.EvaOnGround);
        Run(session, 1.5, new EvaInput(Forward: -1));
        Run(session, 0.5);
        if (jetpackOn != session.RcsEnabled)
            Assert.Null(session.ToggleEvaJetpack());
        return session;
    }

    private static double GroundSpeed(DemoFreePlaySession session) => session.CrewMotionOf(0).GroundSpeed;

    // ── Run ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_run_ratio_is_the_installs_run_speed_over_its_walk_speed()
    {
        var session = Outside();
        Assert.Equal(2.2 / 0.8, session.EvaRunRatio, 1e-9);
    }

    [Fact]
    public void Shift_on_the_ground_with_the_pack_off_runs_forward_at_the_ratio_and_walking_back_does_not()
    {
        var session = Outside();
        Assert.False(session.RcsEnabled);
        Run(session, 0.5, new EvaInput(Forward: 1));
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, GroundSpeed(session), 0.05);

        Run(session, 0.5, new EvaInput(Forward: 1, Up: 1));
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond * 2.2 / 0.8, GroundSpeed(session), 0.05);

        Run(session, 0.5, new EvaInput(Forward: -1, Up: 1));
        Assert.Equal(EvaMotion.WalkSpeedMetresPerSecond, GroundSpeed(session), 0.05);
        Assert.True(session.EvaOnGround);
    }

    [Fact]
    public void With_the_pack_on_the_up_key_still_runs_on_the_ground_and_lifts()
    {
        // Plan 438: the original's one key does both: run while on the ground, and thrust up with the pack on.
        var session = Outside(jetpackOn: true);
        Assert.True(session.RcsEnabled);
        Run(session, 0.5, new EvaInput(Forward: 1, Up: 1));
        Assert.True(GroundSpeed(session) > EvaMotion.WalkSpeedMetresPerSecond * 1.5);
    }

    [Fact]
    public void Each_sideways_nozzle_sits_on_the_side_opposite_the_push_it_gives()
    {
        // Plan 438: the free-flight step thrusts along -Right in the body frame; the nozzle of a push must sit on the other side of the body from where it pushes.
        var pack = DemoFreePlaySession.EvaPackThrusters;
        foreach (var index in new[] { 2, 3 })
        {
            var sign = index == 2 ? 1.0 : -1.0; // Right input of the key the entry answers (E, Q)
            var pushX = -sign;                  // the body-frame X the person is thrust along
            Assert.True(pack[index].ComRelativePosition.X * pushX < 0, "nozzle " + index + " must sit opposite its push");
            Assert.Equal(pushX, pack[index].Direction.X);
        }
    }

    // ── The lamp ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_lamp_switches_and_is_saved_with_the_person()
    {
        var session = Outside();
        Assert.False(session.EvaLampOn);
        Assert.Null(session.ToggleEvaLamp());
        Assert.True(session.EvaLampOn);
        Assert.NotNull(session.CrewMotionOf(0).Lamp);

        var loaded = SimWorld.FromFlightSave(session.World.ToFlightSaveText(), session.World.Bodies);
        var person = loaded.Vessels.Single(v => v.Kind == VesselKind.Eva);
        Assert.Contains(true, person.LightStates!.Values);

        Assert.Null(session.ToggleEvaLamp());
        Assert.False(session.EvaLampOn);
        Assert.Null(session.CrewMotionOf(0).Lamp);
        Assert.Null(session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].LightStates);
    }

    [Fact]
    public void The_lamp_takes_its_colour_from_the_roster_entry_and_is_white_without_one()
    {
        var session = Outside();
        var name = session.EvaPerson!;
        Assert.Equal((1.0, 1.0, 1.0), session.LampColourOf(0));
        session.World.Roster.Update(name, m => m.WithPair("lightR", "1").WithPair("lightG", "0.5176").WithPair("lightB", "0"));
        Assert.Equal((1.0, 0.5176, 0.0), session.LampColourOf(0));
        Assert.Null(session.ToggleEvaLamp());
        Assert.Equal((1.0, 0.5176, 0.0), session.CrewMotionOf(0).Lamp);
    }

    [Fact]
    public void The_lamp_is_a_key_only_not_a_menu_entry()
    {
        var session = Outside();
        var part = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;
        var labels = session.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, part).Select(a => a.Label).ToList();
        Assert.DoesNotContain(labels, l => l.StartsWith("Lamp", StringComparison.Ordinal));
        Assert.Null(session.ToggleEvaLamp());
        Assert.True(session.EvaLampOn);
        var outcome = CrewInputRules.Apply(session, new CrewKeyFrame { ToggleLampPressed = true }, null);
        Assert.Empty(outcome.Messages);
        Assert.False(session.EvaLampOn);
    }

    // ── The helmet ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_helmet_stays_on_in_vacuum_and_thin_air_and_says_why()
    {
        var session = Outside();
        session.SetEvaAirOverride(0.0, null);
        Assert.True(session.EvaHelmetOn);
        Assert.Equal("no air", session.ToggleEvaHelmet());
        session.SetEvaAirOverride(0.2, 288.0); // above 0.177 but not by its 0.038 margin
        Assert.Equal("air too thin", session.ToggleEvaHelmet());
        Assert.True(session.EvaHelmetOn);
    }

    [Fact]
    public void The_helmet_comes_off_in_air_and_goes_on_again_and_the_roster_keeps_the_state()
    {
        var session = Outside();
        session.SetEvaAirOverride(1.0, 288.0);
        Assert.Null(session.ToggleEvaHelmet());
        Assert.False(session.EvaHelmetOn);
        Assert.False(session.CrewMotionOf(0).HelmetOn);
        Assert.False(session.EvaPersonMember!.HelmetOn);
        Run(session, 0.5); // breathable: stays off
        Assert.False(session.EvaHelmetOn);

        Assert.Null(session.ToggleEvaHelmet());
        Assert.True(session.EvaHelmetOn);
    }

    [Fact]
    public void A_helmet_that_is_off_goes_back_on_by_itself_when_the_air_gives_out_and_only_then()
    {
        var session = Outside();
        session.SetEvaAirOverride(1.0, 288.0);
        Assert.Null(session.ToggleEvaHelmet());

        // Between the minimum (0.177) and the minimum plus its margin (0.215) the helmet may not come off but, being off, may stay.
        session.SetEvaAirOverride(0.2, 288.0);
        Run(session, 0.1);
        Assert.False(session.EvaHelmetOn);

        session.SetEvaAirOverride(0.17, 288.0);
        Run(session, 0.1);
        Assert.True(session.EvaHelmetOn);
        Assert.Contains("helmet", session.LastCrewEvent!.Value.Message);
    }

    [Theory]
    [InlineData(200.0, "too cold")]
    [InlineData(228.0, "too cold")] // inside the 223 K limit but not by the 10 K margin
    [InlineData(325.0, "too hot")]
    [InlineData(400.0, "too hot")]
    public void The_air_temperature_keeps_the_helmet_on(double kelvin, string why)
    {
        var session = Outside();
        session.SetEvaAirOverride(1.0, kelvin);
        Assert.Equal(why, session.ToggleEvaHelmet());
    }

    [Fact]
    public void A_person_goes_outside_with_the_helmet_on_where_the_air_is_unbreathable_whatever_the_roster_says()
    {
        var session = EvaSessionTests.CreatePodOnTheGround(extraParts: SuitPart);
        var name = session.PrimaryCrew.Values.Single().Single();
        session.World.Roster.Update(name, m => m.WithHelmet(false));
        session.SetEvaAirOverride(0.0, null);
        Assert.Null(session.GoEva(name));
        Assert.True(session.EvaHelmetOn);
    }

    // ── The roster ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_roster_reads_the_saves_traits_and_writes_them_back_unchanged()
    {
        var entry = new ConfigNode(CrewRosterConfig.EntryNode, new List<ConfigElement>
        {
            new ConfigPair("name", "Test Kerman"), new ConfigPair("gender", "Male"), new ConfigPair("type", "Crew"), new ConfigPair("trait", "Pilot"),
            new ConfigPair("brave", "0.5"), new ConfigPair("dumb", "0.800000012"), new ConfigPair("badS", "True"), new ConfigPair("veteran", "False"),
            new ConfigPair("state", "Available"), new ConfigPair("hasHelmetOn", "False"),
            new ConfigPair("lightR", "1"), new ConfigPair("lightG", "0.5176"), new ConfigPair("lightB", "0"),
            new ConfigNode("FLIGHT_LOG", new List<ConfigElement> { new ConfigPair("flight", "28") }),
        });
        var roster = CrewRosterConfig.Read(new ConfigNode(CrewRosterConfig.RosterNode, new List<ConfigElement> { entry }));
        var member = roster.Find("Test Kerman")!;
        Assert.Equal(0.5, member.Courage!.Value, 1e-9);
        Assert.Equal(0.8, member.Stupidity!.Value, 1e-6);
        Assert.True(member.IsBadass);
        Assert.False(member.IsVeteran);
        Assert.False(member.HelmetOn);
        Assert.Equal((1.0, 0.5176, 0.0), member.LampColour);

        // Written back, every pair keeps its text and its place, and the child node stays last.
        var written = CrewRosterConfig.Write(roster).Nodes.Single();
        Assert.Equal("0.800000012", written.GetValues("dumb").Single());
        Assert.Equal("False", written.GetValues("hasHelmetOn").Single());
        Assert.Equal("0.5176", written.GetValues("lightG").Single());
        Assert.IsType<ConfigNode>(written.Children[^1]);

        var changed = member.WithHelmet(true);
        Assert.True(changed.HelmetOn);
        var rewritten = CrewRosterConfig.Write(new CrewRoster(new[] { changed })).Nodes.Single();
        Assert.Equal("True", rewritten.GetValues("hasHelmetOn").Single());
        Assert.Equal(1, rewritten.Children.OfType<ConfigPair>().Count(p => p.Key == "hasHelmetOn"));
    }

    [Fact]
    public void A_pair_a_save_lacks_is_added_before_the_first_child_node()
    {
        var member = new CrewMember("A", CrewRole.Pilot, CrewStatus.Available, Preserved: new List<ConfigElement>
        {
            new ConfigPair("brave", "0.5"),
            new ConfigNode("FLIGHT_LOG", new List<ConfigElement>()),
        }).WithHelmet(false);
        Assert.IsType<ConfigPair>(member.Preserved![1]);
        Assert.IsType<ConfigNode>(member.Preserved![2]);
    }

    [Fact]
    public void A_person_the_save_says_nothing_about_has_no_traits_and_wears_the_helmet()
    {
        var member = new CrewMember("A", CrewRole.Engineer, CrewStatus.Available);
        Assert.Null(member.Courage);
        Assert.Null(member.Stupidity);
        Assert.True(member.HelmetOn);
        Assert.Equal((1.0, 1.0, 1.0), member.LampColour);
        Assert.Equal(new[] { "Trait: Engineer" }, CrewPanelModel.TraitLines(member));
    }

    [Fact]
    public void Trait_lines_show_courage_and_stupidity_as_percentages()
    {
        var member = new CrewMember("A", CrewRole.Pilot, CrewStatus.Available)
            .WithPair("brave", "0.5").WithPair("dumb", "0.800000012").WithPair("veteran", "True");
        Assert.Equal(new[] { "Trait: Pilot", "Courage: 50 %", "Stupidity: 80 %", "Veteran" }, CrewPanelModel.TraitLines(member));
    }

    [Fact]
    public void The_crew_panel_outside_says_who_and_what_they_wear()
    {
        var session = Outside();
        var model = CrewPanelModel.Build(session, "O");
        Assert.Contains("Helmet: on", model.Details);
        Assert.Contains("Lamp: off", model.Details);
        Assert.Contains("Trait: Pilot", model.Details);
        var before = model.Signature;
        Assert.Null(session.ToggleEvaLamp());
        Assert.NotEqual(before, CrewPanelModel.Build(session, "O").Signature);
    }
}
