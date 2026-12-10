// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 403: who sits where, the camera key's cycle and the first-person head's limits (hand values).</summary>
public class IvaRules403Tests
{
    private static readonly (string, string)[] Parts = { ("p0", "pod"), ("p1", "tank"), ("p2", "cabin") };

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Crew(params (string Id, string[] People)[] entries) =>
        entries.ToDictionary(e => e.Id, e => (IReadOnlyList<string>)e.People);

    private static int Seats(string part) => part switch { "pod" => 1, "cabin" => 2, _ => 0 };

    [Fact]
    public void People_sit_in_assembly_order_one_to_a_seat()
    {
        var seats = IvaSeating.Occupied(Parts, Crew(("p2", new[] { "Ann", "Bob" }), ("p0", new[] { "Cy" })), Seats);
        Assert.Equal(new[] { "Cy", "Ann", "Bob" }, seats.Select(s => s.PersonName));
        Assert.Equal(new[] { 0, 0, 1 }, seats.Select(s => s.SeatIndex));
        Assert.Equal("p2", seats[2].PartInstanceId);

        AssertAPartWithMorePeopleThanSeatsSeatsTheFirstOnes();
    }

    // A part with more people than seats seats the first ones (called from the assembly-order test).
    private static void AssertAPartWithMorePeopleThanSeatsSeatsTheFirstOnes()
    {
        var seats = IvaSeating.Occupied(Parts, Crew(("p0", new[] { "A", "B", "C" })), Seats);
        Assert.Single(seats);
        Assert.Equal("A", seats[0].PersonName);
    }

    [Fact]
    public void A_part_with_no_interior_seats_nobody_and_no_crew_gives_no_seats()
    {
        Assert.Empty(IvaSeating.Occupied(Parts, Crew(("p1", new[] { "A" })), Seats));
        Assert.Empty(IvaSeating.Occupied(Parts, null, Seats));
    }

    [Fact]
    public void The_key_cycles_external_then_each_seat_then_external()
    {
        var view = IvaCycle.External;
        var visited = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            view = IvaCycle.Next(view, 3);
            visited.Add(view);
        }
        Assert.Equal(new[] { 0, 1, 2, IvaCycle.External }, visited);

        AssertWithNoSeatTheKeyStaysExternal();
    }

    // With no seat the key stays external (called from the key-cycle test).
    private static void AssertWithNoSeatTheKeyStaysExternal()
    {
        Assert.Equal(IvaCycle.External, IvaCycle.Next(IvaCycle.External, 0));
        Assert.Equal(IvaCycle.External, IvaCycle.Next(1, 0));
    }

    [Fact]
    public void A_seat_is_kept_by_the_person_in_it()
    {
        var seats = IvaSeating.Occupied(Parts, Crew(("p2", new[] { "Ann", "Bob" })), Seats);
        Assert.Equal(1, IvaCycle.Keep(seats, "Bob"));
        Assert.Equal(IvaCycle.External, IvaCycle.Keep(seats, "Zed"));
        Assert.Equal(IvaCycle.External, IvaCycle.Keep(Array.Empty<IvaSeatRef>(), "Bob"));
    }

    [Fact]
    public void The_head_turns_with_the_mouse_and_stops_at_its_limits()
    {
        var (yaw, pitch) = IvaLookRules.Turn(0, 0, 100, 0);
        Assert.True(yaw < 0);
        Assert.Equal(0.0, pitch, 1e-9);
        (yaw, pitch) = IvaLookRules.Turn(0, 0, 0, 100);
        Assert.True(pitch < 0);
        (yaw, pitch) = IvaLookRules.Turn(149, 79, -1000, -1000);
        Assert.Equal(IvaLookRules.YawLimitDegrees, yaw, 1e-9);
        Assert.Equal(IvaLookRules.PitchLimitDegrees, pitch, 1e-9);

        AssertTheWheelZoomsInsideItsRange();
    }

    // The wheel zooms inside its range (called from the head-look test).
    private static void AssertTheWheelZoomsInsideItsRange()
    {
        Assert.True(IvaLookRules.Zoom(60, 1) < 60);
        Assert.True(IvaLookRules.Zoom(60, -1) > 60);
        Assert.Equal(IvaLookRules.MinFovDegrees, IvaLookRules.Zoom(30, 20), 1e-9);
        Assert.Equal(IvaLookRules.MaxFovDegrees, IvaLookRules.Zoom(60, -20), 1e-9);
    }
}
