// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Time;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 366: a game saved by day loads by day. The resumed session's bodies stand where they stand at the saved UT, not where they stood at the UT 0 it was created at.</summary>
public class TimeOfDayLoad366Tests
{
    // A star and a spinning planet (rotation 21600 s, a year of about 9.2e6 s).
    private const string Bodies = """
        BODY
        {
            id = 1
            mu = 1.1723328e18
            radius = 261600000
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 2
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 1
            sma = 13599840256
            ecc = 0.01
            inc = 0.5
            lpe = 10
            lan = 20
            mna = 3.14
            epoch = 0
            rotPeriod = 21600
            rotPhase = 1.0
        }
        """;

    private static DemoFreePlaySession Make(bool pad) => TestCraftHelper.CreateSession(spawnOnPad: pad, bodyId: 2, bodiesConfigText: Bodies);

    private static double ToSunAngleDegrees(DemoFreePlaySession s)
    {
        var sunId = s.World.Bodies.First(b => b.ParentId is null).Id;
        var toSun = s.World.BodyPositions[sunId] - s.World.BodyPositions[s.PadBodyId];
        var reference = BodyPropagator.ComputePositions(s.World.Bodies, s.UniversalTime);
        var truth = reference[sunId] - reference[s.PadBodyId];
        return System.Math.Acos(System.Math.Clamp(Periapsis.Sim.Math.Vec3.Dot(toSun.Normalized, truth.Normalized), -1.0, 1.0)) * 180.0 / System.Math.PI;
    }

    [Fact]
    public void Setting_the_clock_moves_the_bodies_and_a_resumed_save_has_the_sun_where_the_saved_session_had_it()
    {
        var clock = Make(true);
        clock.World.SetUniversalTime(4_000_000.0);
        Assert.True(ToSunAngleDegrees(clock) < 1e-6, $"sun direction off by {ToSunAngleDegrees(clock)} degrees");

        var first = Make(true);
        // The hub's warp: whole days on rails.
        for (var i = 0; i < 40; i++)
            first.Step(21600.0, 1000.0);
        var ut = first.UniversalTime;
        Assert.True(ut > 500_000.0);
        var fraction = first.PadSolarDayFraction;
        first.PrepareWorldForSave();
        var text = first.World.ToFlightSaveText();

        var second = Make(false);
        FlightResume.Apply(second, text);

        Assert.Equal(ut, second.UniversalTime, 3);
        Assert.Equal(fraction, second.PadSolarDayFraction, 6);
        Assert.True(ToSunAngleDegrees(second) < 1e-6, $"resumed sun off by {ToSunAngleDegrees(second)} degrees");
        foreach (var kv in first.World.BodyPositions)
            Assert.True((second.World.BodyPositions[kv.Key] - kv.Value).Magnitude < 1.0, $"body {kv.Key} placed differently");
    }

    [Fact]
    public void A_save_with_no_vessel_keeps_its_clock()
    {
        // The space centre: the hub warped the day on, then the game was saved with no craft in the world.
        var first = Make(true);
        for (var i = 0; i < 25; i++)
            first.Step(21600.0, 1000.0);
        first.World.RemoveVessel(0);
        var ut = first.UniversalTime;
        var fraction = first.PadSolarDayFraction;
        var text = first.World.ToFlightSaveText();

        var second = Make(false);
        var result = FlightResume.Apply(second, text);

        Assert.True(result.HoldsNoVessel);
        Assert.Equal(ut, second.UniversalTime, 3);
        Assert.Equal(fraction, second.PadSolarDayFraction, 6);
        Assert.True(ToSunAngleDegrees(second) < 1e-6);
    }

    // Plan 2349: a 24 h home body (rotPeriod 86164). The sun button's morning is at most one of its own days away.
    private const string Bodies24h = """
        BODY
        {
            id = 1
            mu = 1.1723328e18
            radius = 261600000
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 2
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 1
            sma = 13599840256
            ecc = 0.01
            inc = 0.5
            lpe = 10
            lan = 20
            mna = 3.14
            epoch = 0
            rotPeriod = 86164
            rotPhase = 1.0
        }
        """;

    [Fact]
    public void The_sun_button_morning_is_within_one_day_of_a_24_hour_home_body()
    {
        var s = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2, bodiesConfigText: Bodies24h);
        Assert.Equal(86164.0, s.PadRotationPeriodSeconds!.Value, 6);
        var wait = s.NextPadMorningUniversalTime() - s.UniversalTime;
        Assert.True(wait > 0.0 && wait <= 86164.0 * 1.05, $"the next morning is {wait} s away");
    }

    [Fact]
    public void A_save_whose_craft_sits_on_rails_from_an_earlier_time_keeps_the_world_clock()
    {
        var first = Make(true);
        first.PrepareWorldForSave();
        var early = first.World.ToFlightSaveText();
        // A clock written later than the vessel epoch it carries.
        var later = early.Replace("UT = 0", "UT = 123456.5");
        Assert.NotEqual(early, later);
        var second = Make(false);
        FlightResume.Apply(second, later);
        Assert.Equal(123456.5, second.UniversalTime, 3);
    }
}
