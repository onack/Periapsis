// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 428 (commnet steps 03 and 04): link range and signal by hand-solved geometry, the strongest path over relays to a station, the line of sight past spheres (segment-sphere table, a
/// moon behind which a vessel loses its station, the orbit fraction in view in closed form) and the limb hysteresis. Every rule under test is a labelled <c>[H]</c> (<c>docs/38</c>
/// section 7), so the figures here are arithmetic on the candidate rules, not game values.
/// </summary>
public class CommNetwork428Tests
{
    private readonly ITestOutputHelper _out;

    public CommNetwork428Tests(ITestOutputHelper output) => _out = output;

    private const double R = 600_000.0;

    private static CommNode Station(string id, double x, double y = 0, double z = 0, double power = 1e6, bool home = false) =>
        CommNode.Station(id, id, home, new Vec3(x, y, z), power);

    private static CommNode Vessel(string id, double x, double y = 0, double z = 0, double best = 1e6, double relay = 0) =>
        CommNode.Vessel(id, id, new Vec3(x, y, z), best, relay);

    // The hand-solved geometry below is written for the linear curve; the shipped default is the wiki's eased one (plan 444), tested by name in CommNetDsn444Tests.
    private static readonly CommNetTuning LinearTuning = new(CommNetTuning.Default.Rows.Select(r => r.Key == CommNetTuning.StrengthCurveKey ? r with { Value = 0.0 } : r));

    private static CommNetSolution Solve(CommNode[] nodes, CommOccluder[]? bodies = null, OcclusionMemory? memory = null) =>
        CommNetwork.Solve(nodes, bodies ?? Array.Empty<CommOccluder>(), LinearTuning, memory);

    // ---- link range and signal strength ------------------------------------------------------------------------------------------

    [Fact]
    public void Range_is_the_geometric_mean_of_the_powers_and_zero_when_an_end_has_none()
    {
        Assert.Equal(2e6, LinkMath.RangeMetres(4e6, 1e6), 3);
        Assert.Equal(5e5, LinkMath.RangeMetres(5e5, 5e5), 3);
        Assert.Equal(0.0, LinkMath.RangeMetres(0.0, 1e6));
        Assert.Equal(0.0, LinkMath.RangeMetres(1e6, 0.0));
    }

    [Fact]
    public void Linear_signal_is_one_at_zero_distance_a_half_at_half_range_and_zero_at_the_edge()
    {
        Assert.Equal(1.0, LinkMath.Strength(0.0, 1000.0), 9);
        Assert.Equal(0.5, LinkMath.Strength(500.0, 1000.0), 9);
        Assert.Equal(0.25, LinkMath.Strength(750.0, 1000.0), 9);
        Assert.Equal(0.0, LinkMath.Strength(1000.0, 1000.0));
        Assert.Equal(0.0, LinkMath.Strength(5000.0, 1000.0));
        Assert.Equal(0.0, LinkMath.Strength(10.0, 0.0));
    }

    [Fact]
    public void Smooth_signal_is_the_eased_curve_and_never_rises_with_distance()
    {
        Assert.Equal(0.5, LinkMath.Strength(500.0, 1000.0, SignalCurve.Smooth), 9);
        Assert.Equal(3 * 0.0625 - 2 * 0.015625, LinkMath.Strength(750.0, 1000.0, SignalCurve.Smooth), 9);
        var last = 2.0;
        for (var d = 0.0; d <= 1000.0; d += 25.0)
        {
            var s = LinkMath.Strength(d, 1000.0, SignalCurve.Smooth);
            Assert.True(s <= last + 1e-12);
            last = s;
        }
    }

    [Fact]
    public void A_path_extends_by_product_or_by_the_weakest_link()
    {
        Assert.Equal(0.25, LinkMath.Extend(0.5, 0.5, PathStrengthRule.Product), 9);
        Assert.Equal(0.5, LinkMath.Extend(0.5, 0.8, PathStrengthRule.Minimum), 9);
        Assert.Equal(0.3, LinkMath.Extend(0.5, 0.3, PathStrengthRule.Minimum), 9);
    }

    [Fact]
    public void The_tuning_table_labels_the_new_rows_as_hypotheses_and_picks_the_candidates()
    {
        var t = CommNetTuning.Default;
        Assert.Equal(SignalCurve.Smooth, t.StrengthCurve); // plan 444 [P]
        Assert.Equal(PathStrengthRule.Product, t.PathRule);
        Assert.Equal(0.0, t.OcclusionMarginMetres);
        var other = new CommNetTuning(new[]
        {
            new CommNetTuningRow(CommNetTuning.StrengthCurveKey, 0, "[OBS] test", ""), new CommNetTuningRow(CommNetTuning.PathRuleKey, 1, "[OBS] test", ""),
            new CommNetTuningRow(CommNetTuning.OcclusionMarginKey, 250, "[OBS] test", ""),
        });
        Assert.Equal(SignalCurve.Linear, other.StrengthCurve);
        Assert.Equal(PathStrengthRule.Minimum, other.PathRule);
        Assert.Equal(250.0, other.OcclusionMarginMetres);
    }

    // ---- who can link ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Link_powers_follow_the_candidate_rules()
    {
        var station = Station("s", 0, power: 400.0);
        var direct = Vessel("d", 0, best: 900.0, relay: 0.0);
        var relay = Vessel("r", 0, best: 700.0, relay: 300.0);
        // A vessel reaches a station with its best combined power; the station uses its own.
        Assert.Equal((400.0, 900.0), CommNetwork.LinkPowers(station, direct));
        Assert.Equal((400.0, 700.0), CommNetwork.LinkPowers(station, relay));
        // Two vessels need a relay at one end at least; a relay end uses its relay power, a non-relay end its best.
        Assert.Equal((0.0, 0.0), CommNetwork.LinkPowers(direct, Vessel("d2", 1, best: 800.0)));
        Assert.Equal((900.0, 300.0), CommNetwork.LinkPowers(direct, relay));
        Assert.Equal((300.0, 300.0), CommNetwork.LinkPowers(relay, Vessel("r2", 1, best: 5000.0, relay: 300.0)));
        // Two stations never link (each is home-connected already).
        Assert.Equal((0.0, 0.0), CommNetwork.LinkPowers(station, Station("s2", 1)));
    }

    [Fact]
    public void Two_direct_only_vessels_never_link_however_close()
    {
        var s = Solve(new[] { Station("home", 0, home: true), Vessel("a", 1e6 * 5, best: 1e9), Vessel("b", 1e6 * 5 + 1, best: 1e9) });
        Assert.DoesNotContain(s.Links, l => (l.A == "a" && l.B == "b") || (l.A == "b" && l.B == "a"));
    }

    // ---- the path graph ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_vessel_at_half_range_of_a_station_has_half_signal_over_one_hop()
    {
        // Station power 1e6 and vessel power 1e6: range 1e6; the vessel is 5e5 away.
        var s = Solve(new[] { Station("home", 0, home: true), Vessel("probe", 5e5) });
        var c = s.Of("probe")!;
        Assert.True(c.Connected);
        Assert.Equal(0.5, c.SignalStrength, 9);
        Assert.Equal(new[] { "probe", "home" }, c.Path);
        Assert.Equal(1, c.Hops);
        Assert.Equal(new[] { 5e5 }, c.PathDistances);
        Assert.Equal(0, c.BottleneckLink);
        Assert.Equal(0, c.GroupId);
        Assert.Equal("probe -> home, 1 hop, signal 50%", s.DescribePath("probe"));
    }

    [Fact]
    public void Range_uses_both_ends_powers()
    {
        // Station 4e6 against vessel 1e6: range 2e6; a vessel at 1.5e6 has 0.25, and the same vessel with power 4e6 (range 4e6) has 0.625.
        var weak = Solve(new[] { Station("home", 0, power: 4e6), Vessel("p", 1.5e6, best: 1e6) });
        Assert.Equal(0.25, weak.Of("p")!.SignalStrength, 9);
        var strong = Solve(new[] { Station("home", 0, power: 4e6), Vessel("p", 1.5e6, best: 4e6) });
        Assert.Equal(0.625, strong.Of("p")!.SignalStrength, 9);
    }

    [Fact]
    public void A_vessel_out_of_range_of_everything_is_not_connected_and_alone_in_its_group()
    {
        var s = Solve(new[] { Station("home", 0, home: true), Vessel("far", 3e6) });
        var c = s.Of("far")!;
        Assert.False(c.Connected);
        Assert.Equal(0.0, c.SignalStrength);
        Assert.Empty(c.Path);
        Assert.Equal(-1, c.BottleneckLink);
        Assert.True(c.GroupId > 0);
        Assert.Equal("far: no connection", s.DescribePath("far"));
    }

    [Fact]
    public void A_relay_chain_multiplies_the_strengths_and_a_far_vessel_reaches_home_through_it()
    {
        // Station at 0, relay at 5e5, vessel at 1e6: the vessel is out of the station's range (range 1e6) but at half range of the relay (range 1e6).
        var nodes = new[] { Station("home", 0, home: true), Vessel("relay", 5e5, best: 1e6, relay: 1e6), Vessel("probe", 1e6) };
        var s = Solve(nodes);
        var c = s.Of("probe")!;
        Assert.True(c.Connected);
        Assert.Equal(new[] { "probe", "relay", "home" }, c.Path);
        Assert.Equal(0.25, c.SignalStrength, 9);
        Assert.Equal(2, c.Hops);
        Assert.Equal(new[] { 0.5, 0.5 }, c.LinkStrengths);
        Assert.Equal(0, c.BottleneckLink);
        Assert.Equal(0.5, s.Of("relay")!.SignalStrength, 9);
        Assert.Equal("probe -> relay -> home, 2 hops, signal 25%", s.DescribePath("probe"));
        // The same chain under the weakest-link rule: 0.5.
        var weakest = CommNetwork.Solve(nodes, Array.Empty<CommOccluder>(), new CommNetTuning(new[] { new CommNetTuningRow(CommNetTuning.PathRuleKey, 1, "[OBS] test", "") }));
        Assert.Equal(0.5, weakest.Of("probe")!.SignalStrength, 9);
    }

    [Fact]
    public void The_bottleneck_is_the_weakest_link_of_the_path()
    {
        // Relay at 2e5 from the station (0.8), the vessel 8e5 beyond it (0.2).
        var s = Solve(new[] { Station("home", 0), Vessel("relay", 2e5, best: 1e6, relay: 1e6), Vessel("probe", 1e6) });
        var c = s.Of("probe")!;
        Assert.Equal(new[] { 0.2, 0.8 }, c.LinkStrengths.Select(x => System.Math.Round(x, 9)).ToArray());
        Assert.Equal(0, c.BottleneckLink);
        Assert.Equal(0.16, c.SignalStrength, 9);
    }

    [Fact]
    public void A_direct_only_vessel_cannot_pass_a_signal_on()
    {
        // The middle vessel has only a direct antenna: it is reached but is no hop, so the far one has no path.
        var s = Solve(new[] { Station("home", 0), Vessel("middle", 5e5, best: 1e6, relay: 0), Vessel("far", 1e6, best: 1e6, relay: 1e6) });
        Assert.True(s.Of("middle")!.Connected);
        Assert.False(s.Of("far")!.Connected);
    }

    [Fact]
    public void A_direct_vessel_reaches_home_through_a_relay_vessel()
    {
        // The relay uses its relay power at that end and the direct vessel its best: range sqrt(1e6 * 1e6) = 1e6.
        var s = Solve(new[] { Station("home", 0), Vessel("relay", 5e5, best: 1e6, relay: 1e6), Vessel("direct", 1e6, best: 1e6, relay: 0) });
        Assert.True(s.Of("direct")!.Connected);
        Assert.Equal(new[] { "direct", "relay", "home" }, s.Of("direct")!.Path);
    }

    [Fact]
    public void The_stronger_of_two_paths_is_chosen()
    {
        // Two relays between the station and the vessel: one halfway (0.5 x 0.5), one off to the side that is much farther from both (weaker).
        var s = Solve(new[]
        {
            Station("home", 0), Vessel("near", 5e5, y: 0, best: 1e6, relay: 1e6), Vessel("side", 5e5, y: 8e5, best: 1e6, relay: 1e6), Vessel("probe", 1e6),
        });
        var c = s.Of("probe")!;
        Assert.Equal(new[] { "probe", "near", "home" }, c.Path);
        Assert.Equal(0.25, c.SignalStrength, 9);
        // A direct link that is stronger than the relayed one wins over it: the vessel at 2e5 has 0.8 against about 0.2 through a relay far off to the side.
        var close = Solve(new[] { Station("home", 0), Vessel("relay", 1e5, y: 5e5, best: 1e6, relay: 1e6), Vessel("probe", 2e5) });
        Assert.Equal(new[] { "probe", "home" }, close.Of("probe")!.Path);
        Assert.Equal(0.8, close.Of("probe")!.SignalStrength, 9);
    }

    [Fact]
    public void Relays_without_a_path_to_a_station_form_a_local_group()
    {
        var s = Solve(new[]
        {
            Station("home", 0, power: 1e3), Vessel("r1", 1e8, best: 1e6, relay: 1e6), Vessel("r2", 1e8 + 5e5, best: 1e6, relay: 1e6), Vessel("lonely", -1e9, best: 1e6, relay: 1e6),
        });
        Assert.False(s.Of("r1")!.Connected);
        Assert.False(s.Of("r2")!.Connected);
        Assert.Equal(s.Of("r1")!.GroupId, s.Of("r2")!.GroupId);
        Assert.NotEqual(s.Of("r1")!.GroupId, s.Of("lonely")!.GroupId);
        Assert.True(s.Of("r1")!.GroupId > 0);
        Assert.Single(s.Links);
        Assert.Contains(s.Links, l => l.A == "r1" && l.B == "r2");
    }

    [Fact]
    public void A_station_with_no_recorded_power_links_with_nothing()
    {
        var s = Solve(new[] { Station("home", 0, power: 0.0), Vessel("probe", 10.0) });
        Assert.False(s.Of("probe")!.Connected);
        Assert.Empty(s.Links);
    }

    [Fact]
    public void More_power_or_one_more_relay_never_lowers_a_vessels_signal()
    {
        var last = 0.0;
        for (var power = 1e5; power <= 1e8; power *= 1.7)
        {
            var s = Solve(new[] { Station("home", 0), Vessel("probe", 4e5, best: power) }).Of("probe")!.SignalStrength;
            Assert.True(s >= last - 1e-12, $"power {power}: {s} < {last}");
            last = s;
        }
        var alone = Solve(new[] { Station("home", 0), Vessel("probe", 1.1e6, best: 4e6) }).Of("probe")!.SignalStrength;
        for (var x = 1e5; x < 1.1e6; x += 2e5)
        {
            var withRelay = Solve(new[] { Station("home", 0), Vessel("relay", x, best: 4e6, relay: 4e6), Vessel("probe", 1.1e6, best: 4e6) }).Of("probe")!.SignalStrength;
            Assert.True(withRelay >= alone - 1e-12, $"relay at {x}: {withRelay} < {alone}");
        }
    }

    [Fact]
    public void A_solve_is_a_pure_function_of_its_input()
    {
        var nodes = new[] { Station("home", 0), Vessel("relay", 5e5, best: 1e6, relay: 1e6), Vessel("probe", 1e6), Vessel("other", 4e5, y: 3e5) };
        var a = Solve(nodes);
        var b = Solve(nodes);
        Assert.Equal(a.Links, b.Links);
        Assert.Equal(a.Connections.Select(c => (c.NodeId, c.SignalStrength, string.Join(">", c.Path))), b.Connections.Select(c => (c.NodeId, c.SignalStrength, string.Join(">", c.Path))));
    }

    // ---- line of sight -------------------------------------------------------------------------------------------------------------

    private static readonly CommOccluder Planet = new(1, "Planet", Vec3.Zero, R);

    [Fact]
    public void Closest_approach_of_a_segment_to_a_point_in_the_cases_of_the_table()
    {
        // Passing above the centre at 1000.
        Assert.Equal(1000.0, Occlusion.ClosestApproach(new Vec3(-5000, 1000, 0), new Vec3(5000, 1000, 0), Vec3.Zero), 9);
        // The closest point of the line lies outside the segment: the nearer end counts.
        Assert.Equal(System.Math.Sqrt(2000 * 2000 + 1000 * 1000), Occlusion.ClosestApproach(new Vec3(2000, 1000, 0), new Vec3(5000, 1000, 0), Vec3.Zero), 9);
        // Through the centre; a zero-length segment.
        Assert.Equal(0.0, Occlusion.ClosestApproach(new Vec3(-5, 0, 0), new Vec3(5, 0, 0), Vec3.Zero), 9);
        Assert.Equal(7.0, Occlusion.ClosestApproach(new Vec3(7, 0, 0), new Vec3(7, 0, 0), Vec3.Zero), 9);
    }

    [Theory]
    [InlineData(2 * R, R + 1000.0, false)]   // passing high above the limb
    [InlineData(2 * R, R - 1.0, true)]       // grazing, just inside
    [InlineData(2 * R, 0.0, true)]           // straight through the centre
    public void A_segment_past_a_sphere_is_blocked_when_its_closest_approach_is_below_the_radius(double halfLength, double offset, bool blocked) =>
        Assert.Equal(blocked, Occlusion.Blocked(new Vec3(-halfLength, offset, 0), new Vec3(halfLength, offset, 0), new[] { Planet }));

    [Fact]
    public void A_far_side_vessel_is_blocked_and_one_on_the_near_side_is_not()
    {
        var station = new Vec3(R, 0, 0);
        Assert.True(Occlusion.Blocked(station, new Vec3(-2 * R, 0, 0), new[] { Planet }));
        Assert.False(Occlusion.Blocked(station, new Vec3(2 * R, 0, 0), new[] { Planet }));
    }

    [Fact]
    public void An_end_on_the_surface_sees_the_sky_above_its_horizon_but_not_below_it()
    {
        var a = new Vec3(R, 0, 0);
        // Straight up, and along the horizon plane going away, are clear; the margin does not block an end standing on the surface.
        Assert.False(Occlusion.Blocked(a, new Vec3(3 * R, 0, 0), new[] { Planet }));
        Assert.False(Occlusion.Blocked(a, new Vec3(R, 10 * R, 0), new[] { Planet }));
        Assert.False(Occlusion.Blocked(a, new Vec3(3 * R, 0, 0), new[] { Planet }, marginMetres: 500.0));
        Assert.False(Occlusion.Blocked(a, new Vec3(R + 100, 10 * R, 0), new[] { Planet }, marginMetres: 500.0));
        // A point 40 degrees round the surface is below the horizon: the chord goes through the body.
        var round = new Vec3(R * System.Math.Cos(0.7), R * System.Math.Sin(0.7), 0);
        Assert.True(Occlusion.Blocked(a, round, new[] { Planet }));
        // Both ends on the surface at the same point: nothing between them.
        Assert.False(Occlusion.Blocked(a, a + new Vec3(0, 50, 0), new[] { Planet }));
    }

    [Fact]
    public void The_margin_moves_the_grazing_edge()
    {
        var a = new Vec3(-2 * R, R + 50.0, 0);
        var b = new Vec3(2 * R, R + 50.0, 0);
        Assert.False(Occlusion.Blocked(a, b, new[] { Planet }, 0.0));
        Assert.False(Occlusion.Blocked(a, b, new[] { Planet }, 49.0));
        Assert.True(Occlusion.Blocked(a, b, new[] { Planet }, 51.0));
        Assert.True(Occlusion.Blocked(a, b, new[] { Planet }, 5000.0));
    }

    [Fact]
    public void A_moon_hides_a_vessel_from_the_stations_of_its_parent()
    {
        // Parent planet at the origin with a station on its surface; a moon far out on +x; a vessel beyond the moon on the same line: the moon is between.
        var moon = new CommOccluder(2, "Moon", new Vec3(1e8, 0, 0), 2e5);
        var station = Station("home", R, power: 1e12, home: true);
        var behind = Vessel("behind", 1.5e8, best: 1e12);
        var beside = Vessel("beside", 1.5e8, y: 1e7, best: 1e12);
        var s = Solve(new[] { station, behind, beside }, new[] { Planet, moon });
        Assert.False(s.Of("behind")!.Connected);
        Assert.Equal(2, s.Of("behind")!.BlockedByBodyId);
        Assert.Equal("Moon", s.Of("behind")!.BlockedByBodyName);
        Assert.Equal("behind: no connection (blocked by Moon)", s.DescribePath("behind"));
        Assert.Single(s.Blocked, b => b.BodyName == "Moon");
        Assert.True(s.Of("beside")!.Connected);
        // Without the moon the same vessel connects.
        Assert.True(Solve(new[] { station, behind }, new[] { Planet }).Of("behind")!.Connected);
    }

    [Fact]
    public void A_probe_in_a_circular_orbit_sees_a_station_for_the_closed_form_fraction_of_the_orbit()
    {
        // A station on the equator at angle 0, a probe in an equatorial circular orbit at radius r: in view while cos(theta) >= R / r, a fraction acos(R / r) / pi of the orbit.
        foreach (var r in new[] { 1.2 * R, 2.0 * R, 5.0 * R })
        {
            var steps = 7200;
            var seen = 0;
            for (var i = 0; i < steps; i++)
            {
                var theta = 2 * System.Math.PI * (i + 0.5) / steps;
                var probe = Vessel("probe", r * System.Math.Cos(theta), r * System.Math.Sin(theta), best: 1e12);
                if (Solve(new[] { Station("home", R, power: 1e12), probe }, new[] { Planet }).Of("probe")!.Connected)
                    seen++;
            }
            var expected = System.Math.Acos(R / r) / System.Math.PI;
            _out.WriteLine($"r = {r / R:F1} R: in view {(double)seen / steps:F4} of the orbit, closed form {expected:F4}");
            Assert.Equal(expected, (double)seen / steps, 2);
        }
    }

    [Fact]
    public void A_relay_in_a_higher_orbit_restores_a_probe_behind_the_planet()
    {
        var home = Station("home", R, power: 1e12, home: true);
        var probe = Vessel("probe", -2 * R, best: 1e12);
        Assert.False(Solve(new[] { home, probe }, new[] { Planet }).Of("probe")!.Connected);
        // The relay at 60 degrees, radius 4 R: clear of the station's horizon, and the probe's line to it misses the planet (closest approach 1.31 R, hand-solved).
        var relay = Vessel("relay", 4 * R * 0.5, 4 * R * System.Math.Sqrt(3) / 2, best: 1e12, relay: 1e12);
        var s = Solve(new[] { home, probe, relay }, new[] { Planet });
        Assert.InRange(Occlusion.ClosestApproach(probe.Position, relay.Position, Vec3.Zero), 1.30 * R, 1.32 * R);
        Assert.True(s.Of("probe")!.Connected);
        Assert.Equal(new[] { "probe", "relay", "home" }, s.Of("probe")!.Path);
    }

    // ---- the limb hysteresis ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_link_at_the_limb_changes_state_only_after_the_new_state_has_held_for_two_solves()
    {
        var home = Station("home", R, power: 1e12);
        var clear = Vessel("probe", 3 * R, best: 1e12);                         // above the horizon
        var hidden = Vessel("probe", R * System.Math.Cos(2.0) * 3, R * System.Math.Sin(2.0) * 3, best: 1e12); // far round the body
        var memory = new OcclusionMemory();
        bool Connected(CommNode probe) => Solve(new[] { home, probe }, new[] { Planet }, memory).Of("probe")!.Connected;
        Assert.True(Connected(clear));    // first sight: taken as it is
        Assert.True(Connected(hidden));   // blocked once: still linked
        Assert.False(Connected(hidden));  // blocked twice: blocked
        Assert.False(Connected(clear));   // clear once: still blocked
        Assert.True(Connected(clear));    // clear twice: linked
        Assert.True(Connected(hidden));   // a flicker is ignored ...
        Assert.True(Connected(clear));    // ... and does not accumulate
        Assert.True(Connected(hidden));
        // Without a memory the state follows each solve at once.
        Assert.False(Solve(new[] { home, hidden }, new[] { Planet }).Of("probe")!.Connected);
        Assert.True(Solve(new[] { home, clear }, new[] { Planet }).Of("probe")!.Connected);
    }

    // ---- the session (install-backed: a stock craft on the pad) -------------------------------------------------------------------

    private static FacilityLimitsTable Figures()
    {
        // A fixture, not figures of the game: the install holds none and none is recorded yet.
        var table = FacilityLimitsTable.Parse("TrackingStation 1 dsnPower 1000000\nTrackingStation 2 dsnPower 1000000\nTrackingStation 3 dsnPower 1000000\n", "[OBS] test fixture", out var problems);
        Assert.Empty(problems);
        return table;
    }

    private static DemoFreePlaySession? Pad(string craft)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", craft),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        }).Session;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_craft_on_the_pad_is_connected_to_the_home_station_and_the_readout_names_the_link()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        // A deep space network of zero power: nothing can reach a station (the shipped table's figures are the wiki's since plan 444).
        var zero = FacilityLimitsTable.Parse("TrackingStation 1 dsnPower 0\nTrackingStation 2 dsnPower 0\nTrackingStation 3 dsnPower 0\n", "[OBS] test fixture", out var zeroProblems);
        Assert.Empty(zeroProblems);
        s.Facilities = new FacilityLevels("Career", CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career")), 3, FacilityPrices.None, null, null, zero);
        var none = s.CommNetReadout(0);
        Assert.Contains(none, l => l.StartsWith("Link: ", StringComparison.Ordinal) && l.Contains("no connection", StringComparison.Ordinal));
        // With a fixture figure the craft on the pad, a few metres from the space centre's node, is connected at nearly full strength over one hop.
        var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        s.Facilities = new FacilityLevels("Career", state, 3, FacilityPrices.None, null, null, Figures());
        for (var i = 0; i < 100; i++)
            s.Step(0.02); // a game second: the cached solve is old
        var connection = s.CommNetConnectionOf(0);
        foreach (var line in s.CommNetReadout(0))
            _out.WriteLine(line);
        Assert.NotNull(connection);
        Assert.True(connection!.Connected);
        Assert.Equal(1, connection.Hops);
        Assert.InRange(connection.SignalStrength, 0.95, 1.0);
        var link = s.CommNetLinkReadout(0);
        Assert.StartsWith("Link: ", link[0]);
        Assert.Contains("1 hop, signal ", link[0]);
        // The remote dishes are on the far side or beyond range, never blocking the home link: the vessel is one node and every station a node.
        Assert.Equal(6, s.CommNetNow().Nodes.Count(n => n.IsStation));
        Assert.Contains(s.CommNetNow().Nodes, n => !n.IsStation);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_session_solves_by_itself_only_when_the_network_is_on()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        s.Facilities = new FacilityLevels("Career", state, 3, FacilityPrices.None, null, null, Figures());
        Assert.False(s.CommNetEnabled);
        var before = s.CommNetNow();
        for (var i = 0; i < 300; i++)
            s.Step(0.02);
        // Off: the step does not solve; only a read does (and it solves again, a game second on).
        Assert.NotSame(before, s.CommNetNow());
        s.CommNetEnabled = true;
        var stamp = s.CommNetNow();
        for (var i = 0; i < 20; i++)
            s.Step(0.02);
        Assert.Same(stamp, s.CommNetNow()); // less than a second: the same solve
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        Assert.NotSame(stamp, s.CommNetNow());
    }
}
