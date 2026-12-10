// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Mod.AlarmClock;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Time;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1678: one calendar formatter (6-hour days, 426-day years) for every time-to label.</summary>
public class GameCalendarTests
{
    [Theory]
    [InlineData(-5.0, "0s")]
    [InlineData(42.9, "42s")]
    [InlineData(185.0, "3m 05s")]
    [InlineData(7800.0, "2h 10m")]
    [InlineData(21600.0, "1d 0h")]
    [InlineData(426.0 * 21600.0 + 23.0 * 21600.0 + 3600.0, "1y 23d")]
    public void Span_uses_the_games_calendar(double seconds, string expected) =>
        Assert.Equal(expected, GameCalendar.Span(seconds));

    [Fact]
    public void Tenths_only_under_a_minute() =>
        Assert.Equal(("12.3s", "2m 05s"), (GameCalendar.Span(12.34, true), GameCalendar.Span(125.5, true)));

    [Fact]
    public void Navball_countdown_and_windows_agree_on_one_node()
    {
        // The owner's report: the navball read "T-7775:ss" and the windows "5d 9h" for one node.
        const double toNode = 7775.0 * 60.0 + 12.0;
        var span = HudText.FormatSpan(toNode);
        Assert.Equal("21d 3h", span);
        Assert.Equal(span, HudText.FormatDuration(toNode));
        Assert.Equal(span, FlightToolText.WaitTime(toNode));
        Assert.Equal("T-" + span, FlightToolText.Countdown(toNode));
        Assert.Equal("T-" + span, GameCalendar.Countdown(toNode));
    }

    [Fact]
    public void Alarm_text_round_trips_years_and_calendar_days()
    {
        var seconds = GameCalendar.YearSeconds + 2.0 * GameCalendar.DaySeconds + 3725.0;
        var text = AlarmTexts.FormatEditable(seconds);
        Assert.Equal("1y 2d 1h 2m 5s", text);
        var back = AlarmTexts.ParseSpan(text);
        Assert.NotNull(back);
        Assert.True(System.Math.Abs(back!.Value - seconds) < 1e-6);
        Assert.True(System.Math.Abs(AlarmTexts.ParseSpan("2d")!.Value - 43200.0) < 1e-6);
    }

    [Fact]
    public void Calendar_matches_the_date_line_and_contracts()
    {
        Assert.True(System.Math.Abs(TrackingStationModel.DaySeconds - GameCalendar.DaySeconds) < 1e-9);
        Assert.True(System.Math.Abs(Periapsis.Sim.Science.ScienceLabRules.DaySeconds - GameCalendar.DaySeconds) < 1e-9);
        Assert.True(System.Math.Abs(Periapsis.Sim.Contracts.Config.Expressions.ExprValues.DefaultDaySeconds - GameCalendar.DaySeconds) < 1e-9);
    }
}
