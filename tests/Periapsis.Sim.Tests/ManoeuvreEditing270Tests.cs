// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 270: the manoeuvre editing, burn and planned-orbit rules against values worked out by hand (not against their own output).</summary>
public class ManoeuvreEditing270Tests
{
    private const int StarId = 1;
    private const int HomeId = 2;
    private const double HomeMu = 3.5316e12;
    private const double HomeRadius = 600_000.0;
    private static readonly Vec3 HomeCentre = new(1.0e9, 4.0e8, 0.0);

    private static OrbitalElements Elements(double a, double e, int body = HomeId) =>
        new(a, e, 0.0, 0.0, 0.0, 0.0, 0.0, body);

    private static SimWorld HomeWorld(RailsVessel vessel)
    {
        var bodies = new[]
        {
            new BodyRecord(StarId, 1.17e18, 1e15, null, 2.6e8),
            new BodyRecord(HomeId, HomeMu, 8.4e7, StarId, HomeRadius, new BodyEphemeris(Elements(1.35e10, 0.0, StarId))),
        };
        var positions = new Dictionary<int, Vec3> { [StarId] = Vec3.Zero, [HomeId] = HomeCentre };
        var world = new SimWorld(bodies, positions, 0.0);
        world.AddVessel(vessel);
        return world;
    }

    private static OrbitLineQuery Query(ManoeuvrePlan? plan, double now)
    {
        var q = OrbitLineQuery.Default;
        q.Origin = HomeCentre;
        q.FocusBodyId = HomeId;
        q.FocusBodyRadiusMetres = HomeRadius;
        q.HasCraftFocus = true;
        q.MapView = true;
        q.OrbitMetres = 2.0e6;
        q.VesselIndex = 0;
        q.Plan = plan;
        q.NowSeconds = now;
        return q;
    }

    // ---- the closest time on a sampled path ----------------------------------------------------------------------------------------

    [Fact]
    public void Closest_ut_on_a_sampled_circular_path_is_the_ut_of_the_point_the_ray_goes_through()
    {
        // A circle of radius 700 km in the XY plane, one revolution in 6000 s, 360 samples (a sample every 16.667 s, 1 degree).
        const double radius = 700_000.0;
        const double period = 6000.0;
        const int n = 360;
        var points = new ForwardOrbitPath.Point[n + 1];
        for (var i = 0; i <= n; i++)
        {
            var angle = 2.0 * System.Math.PI * i / n;
            points[i] = new ForwardOrbitPath.Point(period * i / n, new Vec3(radius * System.Math.Cos(angle), radius * System.Math.Sin(angle), 0.0), HomeId);
        }

        // The point at true anomaly 1.0 rad (57.2958 deg): by hand its UT is 1/(2 pi) of the period = 954.93 s. The ray starts high above and off to the side.
        const double theta = 1.0;
        var target = new Vec3(radius * System.Math.Cos(theta), radius * System.Math.Sin(theta), 0.0);
        var origin = new Vec3(-2.0e6, 1.0e6, 5.0e6);
        Assert.True(ManoeuvreEditing.TryClosestOnPath(points, Vec3.Zero, p => p, origin, target - origin, out var hit));

        var expected = period * theta / (2.0 * System.Math.PI);
        Assert.Equal(954.93, expected, 2);
        Assert.True(System.Math.Abs(hit.Ut - expected) < period / n, $"within one sample interval: {hit.Ut} vs {expected}");
        // Refined by the interpolation inside the edge: the chord's sag over one degree is 0.0038 % of the radius, so the time is good to a fraction of a second.
        Assert.True(System.Math.Abs(hit.Ut - expected) < 0.5, $"refined: {hit.Ut} vs {expected}");
        Assert.Equal(57, hit.Segment);
        Assert.True(hit.Miss < 100.0, $"the ray passes {hit.Miss} m from the path point");
        Assert.True((hit.Position - target).Magnitude < 100.0);
    }

    [Fact]
    public void Closest_point_on_a_path_ignores_edges_behind_the_ray_and_edges_between_attractors()
    {
        var points = new[]
        {
            new ForwardOrbitPath.Point(0.0, new Vec3(0, 0, -100), 1),
            new ForwardOrbitPath.Point(10.0, new Vec3(10, 0, -100), 1),
            new ForwardOrbitPath.Point(20.0, new Vec3(10, 0, 100), 2),
            new ForwardOrbitPath.Point(30.0, new Vec3(20, 0, 100), 2),
        };
        // Looking down +Z from the origin: the first edge is behind it, the edge from sample 1 to 2 changes attractor, only the last is in front.
        Assert.True(ManoeuvreEditing.TryClosestOnPath(points, Vec3.Zero, p => p, new Vec3(15, 0, 0), new Vec3(0, 0, 1), out var hit));
        Assert.Equal(2, hit.Segment);
        Assert.Equal(25.0, hit.Ut, 6);
        Assert.False(ManoeuvreEditing.TryClosestOnPath(points, Vec3.Zero, p => p, new Vec3(15, 0, 500), new Vec3(0, 0, 1), out _)); // every point is behind the origin
    }

    [Fact]
    public void Retime_never_goes_before_now_and_selection_steps_wrap()
    {
        Assert.Equal(100.0, ManoeuvreEditing.ClampRetimeUt(40.0, 100.0));
        Assert.Equal(250.0, ManoeuvreEditing.ClampRetimeUt(250.0, 100.0));
        Assert.Equal(2, ManoeuvreEditing.StepSelection(0, 3, -1));
        Assert.Equal(0, ManoeuvreEditing.StepSelection(2, 3, +1));
        Assert.Equal(2, ManoeuvreEditing.StepSelection(1, 3, +1));
        Assert.Equal(0, ManoeuvreEditing.StepSelection(-1, 3, +1));
        Assert.Equal(-1, ManoeuvreEditing.StepSelection(0, 0, +1));
    }

    // ---- the drag law and the click steps ------------------------------------------------------------------------------------------

    [Fact]
    public void Drag_rate_is_cubic_in_the_pull_with_600_at_150_pixels_odd_monotonic_and_eightfold_per_doubling()
    {
        // Plan 413: 600 * (|pull| / 150)^3, signed.
        Assert.Equal(0.0, ManoeuvreEditing.DragRate(0.0), 12);
        Assert.Equal(600.0, ManoeuvreEditing.DragRate(150.0), 9);
        Assert.Equal(-75.0, ManoeuvreEditing.DragRate(-75.0), 9);      // 600 * 0.5^3
        Assert.Equal(0.6, ManoeuvreEditing.DragRate(15.0), 9);         // 600 * 0.1^3
        Assert.Equal(4.8, ManoeuvreEditing.DragRate(30.0), 9);         // 600 * 0.2^3
        Assert.Equal(0.0222222222, ManoeuvreEditing.DragRate(5.0), 9); // 600 * (1/30)^3
        Assert.Equal(4800.0, ManoeuvreEditing.DragRate(300.0), 9);     // 600 * 2^3

        double last = -1;
        for (var p = 1.0; p <= 400.0; p += 1.0)
        {
            var r = ManoeuvreEditing.DragRate(p);
            Assert.True(r > last, "the rate must grow with the pull");
            Assert.Equal(-r, ManoeuvreEditing.DragRate(-p), 12);
            last = r;
        }
        foreach (var p in new[] { 8.0, 20.0, 45.0, 100.0 })
            Assert.Equal(8.0, ManoeuvreEditing.DragRate(2 * p) / ManoeuvreEditing.DragRate(p), 9);
    }

    [Fact]
    public void A_small_pull_changes_the_dv_very_little_and_a_long_one_progressively_more()
    {
        // Held for one second (60 frames): the Δv gained at each pull. Fine work is possible from 10 px, bulk work from 100 px.
        double Gained(double pull)
        {
            double acc = 0;
            for (var i = 0; i < 60; i++)
                acc = ManoeuvreEditing.DragAdvance(acc, pull, +1, 1.0 / 60.0);
            return acc;
        }
        Assert.InRange(Gained(10), 0.15, 0.21);   // 600 * (10/150)^3 = 0.178
        Assert.InRange(Gained(20), 1.4, 1.5);     // 1.422
        Assert.InRange(Gained(50), 22, 23);       // 22.2
        Assert.InRange(Gained(100), 177, 178);    // 177.8
        Assert.InRange(Gained(150), 599, 601);
        Assert.True(Gained(10) < 0.25 && Gained(20) < Gained(50) && Gained(50) < Gained(100) && Gained(100) < Gained(150));
        // Each 5 px step near the bottom is a smaller change than the same step near the top: the response is convex.
        Assert.True(ManoeuvreEditing.DragRate(15) - ManoeuvreEditing.DragRate(10) < ManoeuvreEditing.DragRate(105) - ManoeuvreEditing.DragRate(100));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(60)]
    [InlineData(144)]
    public void A_held_drag_gives_the_same_dv_at_every_frame_rate(int framesPerSecond)
    {
        // Plan 1507: the drag integrates by the frame time, so one second of pull is the same Δv at any rate.
        double acc = 0;
        for (var i = 0; i < framesPerSecond; i++)
            acc = ManoeuvreEditing.DragAdvance(acc, 120.0, +1, 1.0 / framesPerSecond);
        Assert.Equal(307.2, acc, 6);
    }

    [Fact]
    public void Drag_advance_integrates_the_rate_and_the_sign_of_the_handle()
    {
        // 150 px pull, 0.1 s: 600 * 0.1 = 60 m/s more.
        Assert.Equal(70.0, ManoeuvreEditing.DragAdvance(10.0, 150.0, +1, 0.1), 9);
        Assert.Equal(-50.0, ManoeuvreEditing.DragAdvance(10.0, 150.0, -1, 0.1), 9);
        // A pull the other way drives the axis down through zero (retrograde is a valid burn).
        Assert.Equal(-5.555555556, ManoeuvreEditing.DragAdvance(0.0, -50.0, +1, 0.25), 6); // -600 * (50/150)^3 * 0.25
    }

    [Fact]
    public void Scroll_steps_are_0_1_and_10_times_that_with_alt_and_click_steps_are_5_and_100_with_shift()
    {
        Assert.Equal(0.1, ManoeuvreEditing.ScrollDelta(+1, false), 12);
        Assert.Equal(-0.1, ManoeuvreEditing.ScrollDelta(-1, false), 12);
        Assert.Equal(1.0, ManoeuvreEditing.ScrollDelta(+1, true), 12);
        Assert.Equal(-1.0, ManoeuvreEditing.ScrollDelta(-1, true), 12);
        Assert.Equal(5.0, ManoeuvreEditing.ClickDelta(+1, false, false), 12);
        Assert.Equal(-5.0, ManoeuvreEditing.ClickDelta(-1, false, false), 12);
        Assert.Equal(100.0, ManoeuvreEditing.ClickDelta(+1, true, false), 12);
        Assert.Equal(0.5, ManoeuvreEditing.ClickDelta(+1, false, true), 12);
        Assert.Equal(-100.0, ManoeuvreEditing.ClickDelta(-1, true, true), 12);
    }

    [Theory]
    [InlineData("-3", -3.0)]
    [InlineData("+7,25", 7.25)]
    [InlineData(" 100 m/s ", 100.0)]
    [InlineData("1e2", 100.0)]
    public void Typed_values_parse_with_either_decimal_mark(string text, double expected)
    {
        Assert.True(ManoeuvreEditing.TryParseValue(text, out var value));
        Assert.Equal(expected, value, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1.2.3")]
    public void Typed_values_that_are_not_numbers_are_refused(string text)
    {
        Assert.False(ManoeuvreEditing.TryParseValue(text, out _));
    }

    [Fact]
    public void Readout_shows_two_decimals_with_a_sign()
    {
        Assert.Equal("+12.50", ManoeuvreEditing.ValueText(12.5));
        Assert.Equal("-3.01", ManoeuvreEditing.ValueText(-3.01));
        Assert.Equal("0.00", ManoeuvreEditing.ValueText(0.0));
    }

    // ---- burn time ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Burn_duration_follows_the_rocket_equation()
    {
        // 60 kN, 10 t, Isp 320 s, 500 m/s: ve = 320 * 9.80665 = 3138.128 m/s, mdot = 60000 / 3138.128 = 19.1196 kg/s, t = 10000 / 19.1196 * (1 - e^(-500/3138.128)) = 77.0335 s.
        Assert.Equal(77.0335, BurnInfo.RocketEquationDuration(60_000.0, 10_000.0, 320.0, 500.0), 3);
        Assert.Equal(0.0, BurnInfo.RocketEquationDuration(60_000.0, 10_000.0, 320.0, 0.0), 12);
        Assert.Equal(0.0, BurnInfo.RocketEquationDuration(0.0, 10_000.0, 320.0, 500.0), 12);
    }

    [Fact]
    public void Burn_start_is_centred_on_the_node()
    {
        var node = new ManoeuvreNode(1000.0, 100.0, 0.0, 0.0);
        Assert.Equal(900.0, BurnInfo.TimeToNode(node, 100.0), 12);
        Assert.Equal(900.0 - 30.0, BurnInfo.TimeToBurnStart(node, 60.0, 100.0), 12);
        Assert.Equal("T-1m 05s  (12s)", BurnInfo.StartAndDurationText(65.0, 12.3));
        Assert.Equal("T-2h 10m  (1m 40s)", BurnInfo.StartAndDurationText(7800.5, 100.0));
        Assert.Equal("4d 3h", HudText.FormatSpan(4 * 21600 + 3 * 3600 + 59));
        Assert.Equal("burn now", BurnInfo.StartAndDurationText(-1.0, null));
    }

    [Fact]
    public void Burn_bar_bands_and_lines_for_a_node_bigger_than_the_stage_and_the_craft()
    {
        // Node 500 m/s; the active stage has 300, the whole craft 450. Blue 300/500 = 0.6, amber (450 - 300)/500 = 0.3, red (500 - 450)/500 = 0.1.
        var snapshot = new FlightHudSnapshot
        {
            ManoeuvreNodeRemainingDeltaV = 500.0,
            BurnActiveStageDeltaV = 300.0,
            CraftTotalDeltaV = 450.0,
            BurnDurationSeconds = 80.0,
            BurnCountdownSeconds = 65.0,
            BurnStagingRequired = true,
        };
        var model = new BurnBarModel();
        model.Update(snapshot);
        Assert.True(model.Visible);
        Assert.False(model.Burning);
        Assert.Equal(0.6, model.ActiveFraction, 9);
        Assert.Equal(0.3, model.LaterFraction, 9);
        Assert.Equal(0.1, model.ShortFraction, 9);
        Assert.Equal(new[] { "SHORT 50 m/s", "> STAGE", "T-1m 05s", "(1m 20s)" }, model.Lines.Select(l => l.Text).ToArray());
        Assert.Equal(BurnBarTone.Short, model.Lines[0].Tone);
        Assert.Equal(BurnBarTone.Staging, model.Lines[1].Tone);

        // While burning the bar shows progress and holds the split.
        FlightHudSnapshot Burning(double remaining, double active) => new()
        {
            ManoeuvreNodeRemainingDeltaV = remaining,
            BurnActiveStageDeltaV = active,
            CraftTotalDeltaV = 1000.0,
            BurnActive = true,
            BurnRemainingDeltaV = remaining,
            BurnOriginalDeltaV = 400.0,
            BurnDurationSeconds = 20.0,
        };
        model.Update(Burning(400.0, 300.0));
        Assert.True(model.Burning);
        Assert.Equal(0.75, model.ActiveFraction, 9);   // 300 / 400
        Assert.Equal(0.25, model.LaterFraction, 9);    // later stages supply the other 100
        Assert.Equal(new[] { "BURN 20.0s", "400 / 400 m/s" }, model.Lines.Select(l => l.Text).ToArray());

        // 200 m/s flown: the later-stage share stays 100 m/s of the original 400, the active band absorbs the burn (200 - 100 = 100 -> 0.25).
        model.Update(Burning(200.0, 100.0));
        Assert.Equal(0.25, model.ActiveFraction, 9);
        Assert.Equal(0.25, model.LaterFraction, 9);
        Assert.Equal(0.0, model.ShortFraction, 9);

        model.Update(new FlightHudSnapshot());
        Assert.False(model.Visible);
    }

    // ---- the plan hash and the planned orbit ---------------------------------------------------------------------------------------

    [Fact]
    public void Plan_hash_changes_with_any_component_and_not_with_a_read()
    {
        var elements = Elements(700_000.0, 0.0);
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(100.0, 0.0, 0.0, 0.0, 0.0, elements, out _));
        var h0 = OrbitLines.ComputePlanHash(plan);
        Assert.Equal(h0, OrbitLines.ComputePlanHash(plan));
        plan.SetSelectedDeltaV(10.0, 0.0, 0.0);
        var h1 = OrbitLines.ComputePlanHash(plan);
        Assert.NotEqual(h0, h1);
        plan.SetSelectedDeltaV(10.0, 0.0, 0.5);
        Assert.NotEqual(h1, OrbitLines.ComputePlanHash(plan));

        Assert.True(OrbitLines.GhostCacheValid(true, 0, 0, 1, 1, h1, h1, 0.1));
        Assert.False(OrbitLines.GhostCacheValid(true, 0, 0, 1, 1, h1, h1, 0.3));
        Assert.False(OrbitLines.GhostCacheValid(true, 0, 0, 1, 1, h0, h1, 0.1));
        Assert.False(OrbitLines.GhostCacheValid(false, 0, 0, 1, 1, h1, h1, 0.1));
    }

    [Fact]
    public void Ghost_line_after_a_100_m_s_prograde_node_has_the_vis_viva_apoapsis()
    {
        // Circular orbit of radius 700 km; the node at 1000 s, +100 m/s prograde. By hand: v = sqrt(mu / r) = 2246.14 m/s, v' = 2346.14 m/s,
        // a' = 1 / (2 / r - v'^2 / mu) = 770,097.1 m, so the new apoapsis radius is 2a' - r = 840,194.3 m, the periapsis stays at the node (700 km).
        const double r = 700_000.0;
        var world = HomeWorld(new RailsVessel(HomeId, Elements(r, 0.0), 0.0));
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(1000.0, 100.0, 0.0, 0.0, 0.0, Elements(r, 0.0), out _));
        var sampler = new OrbitLines();
        var set = sampler.Sample(world, Query(plan, 0.0));

        var ghost = Assert.Single(set.Lines, l => l.Kind == OrbitLineKind.GhostCurrent);
        Assert.Equal(0, ghost.OwnerId);
        Assert.True(ghost.Closed);
        double max = 0, min = double.MaxValue;
        for (var i = 0; i < ghost.Count; i++)
        {
            var radius = (ghost.Points[i] + set.Origin - HomeCentre).Magnitude;
            max = System.Math.Max(max, radius);
            min = System.Math.Min(min, radius);
        }
        const double expectedApoapsis = 840_194.3;
        Assert.True(System.Math.Abs(max - expectedApoapsis) / expectedApoapsis < 1e-3, $"apoapsis {max} vs {expectedApoapsis}");
        Assert.True(System.Math.Abs(min - r) / r < 1e-3, $"periapsis {min} vs {r}");

        // The marker: on the old orbit at the node's time, the burn along the velocity (prograde), a unit vector.
        var marker = Assert.Single(set.NodeMarkers);
        Assert.Equal(0, marker.Index);
        Assert.True(marker.Selected);
        Assert.Equal(100.0, marker.DeltaVMagnitude, 9);
        Assert.True(System.Math.Abs((marker.Position + set.Origin - HomeCentre).Magnitude - r) < 1.0);
        Assert.NotNull(marker.BurnDirection);
        Assert.Equal(1.0, marker.BurnDirection!.Value.Magnitude, 9);
        var radial = (marker.Position + set.Origin - HomeCentre).Normalized;
        Assert.True(System.Math.Abs(Vec3.Dot(marker.BurnDirection.Value, radial)) < 1e-3, "a prograde burn on a circular orbit is perpendicular to the radius");

        // The picking paths: the vessel's own (0) and the planned orbit (1).
        Assert.Contains(set.PickPaths, p => p.Index == 0);
        Assert.Contains(set.PickPaths, p => p.Index == 1);
    }

    [Fact]
    public void Ghost_is_served_from_the_cache_while_the_plan_is_unchanged_and_rebuilt_when_it_changes()
    {
        const double r = 700_000.0;
        var world = HomeWorld(new RailsVessel(HomeId, Elements(r, 0.0), 0.0));
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(1000.0, 100.0, 0.0, 0.0, 0.0, Elements(r, 0.0), out _));
        var sampler = new OrbitLines();
        sampler.Sample(world, Query(plan, 0.0));
        Assert.Equal(1, sampler.GhostRebuilds);
        sampler.Sample(world, Query(plan, 0.1));
        Assert.Equal(1, sampler.GhostRebuilds);          // same plan, 0.1 s old
        sampler.Sample(world, Query(plan, 0.3));
        Assert.Equal(1, sampler.GhostRebuilds);          // plan 331: 0.3 s old but the plan and the vessel's elements are the same, so the chain is the same: kept
        sampler.Sample(world, Query(plan, 30.0));
        Assert.Equal(1, sampler.GhostRebuilds);          // however old
        var burned = HomeWorld(new RailsVessel(HomeId, Elements(r * 1.1, 0.0), 0.0));
        sampler.Sample(burned, Query(plan, 30.1));
        Assert.Equal(2, sampler.GhostRebuilds);          // the vessel's orbit changed (a burn): rebuilt
        plan.SetSelectedDeltaV(150.0, 0.0, 0.0);
        sampler.Sample(burned, Query(plan, 30.15));
        Assert.Equal(2, sampler.GhostRebuilds);          // changed, but inside the 0.2 s launch throttle: the old line stays
        sampler.Sample(burned, Query(plan, 30.35));
        Assert.Equal(3, sampler.GhostRebuilds);          // after the throttle: rebuilt for the new Δv
    }

    [Fact]
    public void Node_position_interpolates_between_the_samples_either_side()
    {
        var points = new[]
        {
            new ForwardOrbitPath.Point(0.0, new Vec3(0, 0, 0), HomeId),
            new ForwardOrbitPath.Point(10.0, new Vec3(100, 0, 0), HomeId),
            new ForwardOrbitPath.Point(20.0, new Vec3(100, 200, 0), HomeId),
        };
        var mid = OrbitLines.NodePosition(points, 15.0);
        Assert.Equal(100.0, mid.X, 9);
        Assert.Equal(100.0, mid.Y, 9);
        Assert.Equal(0.0, OrbitLines.NodePosition(points, 0.0).X, 9);
        Assert.Equal(200.0, OrbitLines.NodePosition(points, 99.0).Y, 9);
    }

    /// <summary>Plan 1654: the panel's title counts the nodes ("Node 1/2") and reads "Nodes" with none; never the raw markers or the words "delta-v".</summary>
    [Fact]
    public void The_title_counts_the_nodes_and_reads_Nodes_with_none()
    {
        Assert.Equal("Node 1/2", ManoeuvreEditing.TitleText(0, 2));
        Assert.Equal("Node 2/2", ManoeuvreEditing.TitleText(1, 2));
        Assert.Equal("Nodes", ManoeuvreEditing.TitleText(-1, 0));
        Assert.Equal("Nodes", ManoeuvreEditing.TitleText(-1, 2));
        Assert.DoesNotContain("<<", ManoeuvreEditing.TitleText(-1, 0));
    }
}
