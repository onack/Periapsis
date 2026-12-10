// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2272: a wheeled craft that <see cref="GearSeating.Solve"/> cannot seat (every wheel ahead of its centre of mass, or the pair that spans it needs
/// more pitch than the cap) is stood level on its deepest wheel only when that wheel would sink under the surface at its spawn height
/// (<see cref="GearSeating.FeetBelowSurface"/>); otherwise the spawn placement stands. The fixture points are the wheels of the stock
/// Satellite Launcher and M2X ESTOC at spawn (along the nose, depth below the centre of mass, metres). No install needed.
/// </summary>
public class RunwaySeatFallbackTests
{
    private const double CapRadians = 6.0 * System.Math.PI / 180.0;

    [Fact]
    public void A_craft_whose_wheels_all_lie_ahead_of_its_centre_of_mass_is_stood_level_on_its_deepest_wheel()
    {
        // M2X ESTOC: nose gear 4.7 m ahead, mains 1.6 m ahead; no pair spans the centre of mass, so Solve gives no seat.
        var points = new[] { (4.660, 1.486), (1.631, 1.443), (1.631, 1.443) };
        Assert.Null(GearSeating.Solve(points, CapRadians));

        var seat = GearSeating.Lowest(points)!.Value;
        Assert.Equal(0.0, seat.PitchRadians, 12);
        Assert.Equal(1.486, seat.DepthBelowCentreMetres, 9);
    }

    [Fact]
    public void A_pair_that_needs_more_pitch_than_the_cap_is_stood_level_on_the_deepest_wheel()
    {
        // Satellite Launcher: mains 0.3 m behind the centre of mass, reaching 0.54 m lower than the nose gear 3.7 m ahead, which needs 7.5 degrees.
        var points = new[] { (-0.316, 2.722), (-0.316, 2.722), (3.748, 2.187) };
        Assert.Null(GearSeating.Solve(points, CapRadians));

        var seat = GearSeating.Lowest(points)!.Value;
        Assert.Equal(0.0, seat.PitchRadians, 12);
        Assert.Equal(2.722, seat.DepthBelowCentreMetres, 9);
    }

    [Fact]
    public void A_spawn_whose_deepest_wheel_sinks_past_the_tolerance_is_sunk_and_a_shallow_sink_or_none_is_not()
    {
        // ESTOC's deepest wheel is 1.486 m below its centre of mass. A centre 1.0 m above the surface puts it 0.486 m under (sunk past 0.2 m);
        // 2.0 m puts it 0.514 m above; a centre 1.486 - 0.04 m above puts it 0.04 m under (Albatross 3's spawn sink, which stays clear).
        var points = new[] { (4.660, 1.486), (1.631, 1.443), (1.631, 1.443) };
        const double surface = 100.0;
        const double tolerance = 0.2;
        Assert.True(GearSeating.FeetBelowSurface(points, surface + 1.0, surface, tolerance));
        Assert.False(GearSeating.FeetBelowSurface(points, surface + 2.0, surface, tolerance));
        Assert.False(GearSeating.FeetBelowSurface(points, surface + 1.486 - 0.04, surface, tolerance));
        Assert.False(GearSeating.FeetBelowSurface(Array.Empty<(double Along, double Depth)>(), surface + 1.0, surface, tolerance));
    }

    [Fact]
    public void A_craft_the_solver_can_seat_keeps_its_seat_and_no_points_give_no_fallback()
    {
        // The Thunderbird-like pair from the install-backed seating tests: Solve seats it, so the fallback is not used by the spawn.
        var points = new[] { (-0.09, 1.449), (-0.09, 1.449), (5.35, 1.59) };
        Assert.NotNull(GearSeating.Solve(points, 0.2));
        Assert.Null(GearSeating.Lowest(Array.Empty<(double Along, double Depth)>()));
    }
}
