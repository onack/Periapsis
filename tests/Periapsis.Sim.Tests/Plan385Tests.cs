// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Settings;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 385: the bell rim, the per-stage burn split and its bands, and the node-drag cadence (values worked out by hand).</summary>
public class Plan385Tests
{
    private static void Near(double expected, double actual, double eps = 1e-6) =>
        Assert.True(System.Math.Abs(expected - actual) <= eps, $"expected {expected}, got {actual}");

    // ---- item 1: the bell exit is the rim, not the widest vertex ------------------------------------------------------------------

    [Fact]
    public void Bell_exit_is_the_rim_not_a_mounting_flange_higher_up()
    {
        // A Swivel-like profile (metres below the thrust transform, metres from the axis): a flange 0.47 m wide near the top, a body narrowing to the bell, and a rim at 0.585 m of 0.32 m.
        var vertices = new (double Below, double Lateral)[]
        {
            (0.08, 0.47), (0.12, 0.47), (0.2, 0.30), (0.3, 0.27), (0.4, 0.29), (0.5, 0.31), (0.56, 0.32), (0.585, 0.32), (0.585, 0.31),
        };
        Assert.True(ExhaustRules.TryMeasureBellExit(vertices, 0.311, out var offset, out var radius));
        Near(0.585, offset);
        Near(0.32, radius);
        // The old rule (widest anywhere below the transform) read the flange.
        Assert.True(ExhaustRules.TryMeasureBellExit(vertices, 0.311, out _, out var widest, widestAnywhere: true));
        Near(0.47, widest);

        // A bell that widens to its lip is read the same either way.
        var lipVertices = new (double Below, double Lateral)[] { (0.3, 0.5), (0.9, 0.8), (1.5, 1.0), (1.77, 1.109), (1.77, 1.1) };
        Assert.True(ExhaustRules.TryMeasureBellExit(lipVertices, 0.82, out var lipOffset, out var lipRadius));
        Near(1.77, lipOffset);
        Near(1.109, lipRadius);
        Assert.True(ExhaustRules.TryMeasureBellExit(lipVertices, 0.82, out _, out var lipWidest, widestAnywhere: true));
        Near(1.109, lipWidest);
    }

    [Fact]
    public void Bell_profile_lists_the_widest_reach_in_each_tenth_of_the_depth()
    {
        var vertices = new (double Below, double Lateral)[] { (0.05, 0.4), (0.15, 0.3), (0.95, 0.2), (1.0, 0.25), (-1.0, 9.0) };
        var profile = ExhaustRules.BellProfile(vertices, 10, out var depth);
        Near(1.0, depth);
        Near(0.4, profile[0]);
        Near(0.3, profile[1]);
        Near(0.25, profile[9]);
        Near(0.0, profile[5]);
    }

    // ---- item 4: the burn split over the stages ------------------------------------------------------------------------------------

    private static FlightStageAnalysis.FlightAnalysisResult TwoStages() => new(
        new[]
        {
            new FlightStageAnalysis.FlightStageRow(2, 1000.0, 0.0, 10_000.0, 50.0, 3000.0),
            new FlightStageAnalysis.FlightStageRow(1, 800.0, 0.0, 4_000.0, 20.0, 3500.0),
        },
        1800.0);

    [Fact]
    public void Burn_is_split_over_the_stages_each_with_its_own_mass_flow_and_exhaust_velocity_and_a_burn_beyond_them_leaves_a_shortfall()
    {
        var shares = FlightStageAnalysis.BurnStageShares(TwoStages(), 1500.0, out var shortfall);
        Assert.Equal(2, shares.Count);
        Near(0.0, shortfall);
        Assert.Equal(2, shares[0].Stage);
        Near(1000.0, shares[0].DeltaVMetresPerSecond);
        // 10000 / 50 * (1 - exp(-1000 / 3000)) = 200 * 0.2834687 = 56.69374
        Near(56.69374, shares[0].Seconds, 1e-4);
        Assert.Equal(1, shares[1].Stage);
        Near(500.0, shares[1].DeltaVMetresPerSecond);
        // 4000 / 20 * (1 - exp(-500 / 3500)) = 200 * 0.1331222 = 26.62444
        Near(26.62444, shares[1].Seconds, 1e-4);
        Near(83.31818, FlightStageAnalysis.BurnDurationSeconds(TwoStages(), 1500.0)!.Value, 1e-4);

        // Burn beyond every stage leaves a shortfall.
        FlightStageAnalysis.BurnStageShares(TwoStages(), 2000.0, out shortfall);
        Near(200.0, shortfall);
        // The first stage staged away mid-burn: the analysis then has the second stage's row only, and the 500 m/s still to fly is all its.
        var after = new FlightStageAnalysis.FlightAnalysisResult(new[] { TwoStages().Rows[1] }, 800.0);
        shares = FlightStageAnalysis.BurnStageShares(after, 500.0, out shortfall);
        var only = Assert.Single(shares);
        Assert.Equal(1, only.Stage);
        Near(26.62444, only.Seconds, 1e-4);
        Near(0.0, shortfall);
        // No stage can supply any: no shares, the whole Δv short, and no duration (the caller falls back).
        Assert.Empty(FlightStageAnalysis.BurnStageShares(default, 100.0, out shortfall));
        Near(100.0, shortfall);
        Assert.Null(FlightStageAnalysis.BurnDurationSeconds(default, 100.0));
    }

    [Fact]
    public void Burn_bands_are_each_stages_share_of_the_nodes_delta_v_and_follow_the_stages_during_the_burn()
    {
        var shares = FlightStageAnalysis.BurnStageShares(TwoStages(), 1500.0, out var shortfall);
        var model = new BurnBarModel();
        model.Update(new FlightHudSnapshot
        {
            ManoeuvreNodeRemainingDeltaV = 1500.0, CraftTotalDeltaV = 1800.0, BurnActiveStageDeltaV = 1000.0,
            BurnStageShares = shares, BurnShortfallDeltaV = shortfall, BurnCountdownSeconds = 30.0, BurnDurationSeconds = 83.3,
        });
        Assert.Equal(2, model.Bands.Count);
        Assert.Equal(2, model.Bands[0].Stage);
        Near(2.0 / 3.0, model.Bands[0].Fraction);
        Near(56.69374, model.Bands[0].Seconds, 1e-4);
        Assert.Equal(1, model.Bands[1].Stage);
        Near(1.0 / 3.0, model.Bands[1].Fraction);

        // Mid-burn, 750 m/s still to fly of the original 1500: the bands cover the remainder, as fractions of the original.
        var rest = new FlightStageAnalysis.FlightAnalysisResult(new[]
        {
            new FlightStageAnalysis.FlightStageRow(2, 250.0, 0.0, 6_000.0, 50.0, 3000.0),
            new FlightStageAnalysis.FlightStageRow(1, 800.0, 0.0, 4_000.0, 20.0, 3500.0),
        }, 1050.0);
        var restShares = FlightStageAnalysis.BurnStageShares(rest, 750.0, out var restShort);
        model.Update(new FlightHudSnapshot
        {
            ManoeuvreNodeRemainingDeltaV = 750.0, CraftTotalDeltaV = 1050.0, BurnActiveStageDeltaV = 250.0, BurnActive = true,
            BurnRemainingDeltaV = 750.0, BurnOriginalDeltaV = 1500.0, BurnStageShares = restShares, BurnShortfallDeltaV = restShort,
        });
        Assert.Equal(2, model.Bands.Count);
        Near(250.0 / 1500.0, model.Bands[0].Fraction);
        Near(500.0 / 1500.0, model.Bands[1].Fraction);

        // Staging: the spent stage is gone, the rest is the second stage's.
        var staged = new FlightStageAnalysis.FlightAnalysisResult(new[] { rest.Rows[1] }, 800.0);
        var stagedShares = FlightStageAnalysis.BurnStageShares(staged, 700.0, out var stagedShort);
        model.Update(new FlightHudSnapshot
        {
            ManoeuvreNodeRemainingDeltaV = 700.0, CraftTotalDeltaV = 800.0, BurnActiveStageDeltaV = 800.0, BurnActive = true,
            BurnRemainingDeltaV = 700.0, BurnOriginalDeltaV = 1500.0, BurnStageShares = stagedShares, BurnShortfallDeltaV = stagedShort,
        });
        var band = Assert.Single(model.Bands);
        Assert.Equal(1, band.Stage);
        Near(700.0 / 1500.0, band.Fraction);

        // A node bigger than the craft: the red band is the shortfall.
        var big = FlightStageAnalysis.BurnStageShares(TwoStages(), 2000.0, out var bigShort);
        model.Update(new FlightHudSnapshot { ManoeuvreNodeRemainingDeltaV = 2000.0, CraftTotalDeltaV = 1800.0, BurnActiveStageDeltaV = 1000.0, BurnStageShares = big, BurnShortfallDeltaV = bigShort });
        Assert.Equal(3, model.Bands.Count);
        Assert.True(model.Bands[2].IsShortfall);
        Near(0.1, model.Bands[2].Fraction);

        model.Update(new FlightHudSnapshot());
        Assert.Empty(model.Bands);
    }

    // ---- item 3: the node-drag cadence ------------------------------------------------------------------------------------------------

    [Fact]
    public void Rebuild_interval_keeps_the_average_cost_within_the_per_frame_budget_and_the_drag_budget_follows_the_preset()
    {
        const double frame = 1.0 / 60.0;
        Near(0.0, OrbitLines.MinRebuildIntervalSeconds(2.0, 3.0, frame));      // fits: every frame
        Near(0.0, OrbitLines.MinRebuildIntervalSeconds(3.0, 3.0, frame));
        Near(0.0, OrbitLines.MinRebuildIntervalSeconds(0.0, 3.0, frame));      // none measured yet
        Near(1.5 * frame, OrbitLines.MinRebuildIntervalSeconds(6.0, 3.0, frame));   // twice the budget: every second frame
        Near(2.5 * frame, OrbitLines.MinRebuildIntervalSeconds(7.0, 3.0, frame));   // ceil(7 / 3) = 3 frames
        Near(9.5 * frame, OrbitLines.MinRebuildIntervalSeconds(30.0, 3.0, frame));  // an interplanetary chain at ten times the budget: every tenth frame
        Near(0.0, OrbitLines.MinRebuildIntervalSeconds(30.0, 0.0, frame));     // no budget given: no cadence of its own

        Near(2.0, GraphicsQualityRules.NodeDragBudgetMs(GraphicsQualityRules.Low));
        Near(3.0, GraphicsQualityRules.NodeDragBudgetMs(GraphicsQualityRules.Medium));
        Near(5.0, GraphicsQualityRules.NodeDragBudgetMs(GraphicsQualityRules.High));
        Near(5.0, GraphicsQualityRules.NodeDragBudgetMs(-1)); // never chose one: full detail
    }

    private const int StarId = 1;
    private const int HomeId = 2;
    private const double HomeMu = 3.5316e12;
    private static readonly Vec3 HomeCentre = new(1.0e9, 4.0e8, 0.0);

    private static OrbitalElements Elements(double a) => new(a, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, HomeId);

    private static SimWorld HomeWorld(RailsVessel vessel)
    {
        var bodies = new[]
        {
            new BodyRecord(StarId, 1.17e18, 1e15, null, 2.6e8),
            new BodyRecord(HomeId, HomeMu, 8.4e7, StarId, 600_000.0, new BodyEphemeris(new OrbitalElements(1.35e10, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, StarId))),
        };
        var world = new SimWorld(bodies, new Dictionary<int, Vec3> { [StarId] = Vec3.Zero, [HomeId] = HomeCentre }, 0.0);
        world.AddVessel(vessel);
        return world;
    }

    private static OrbitLineQuery Query(ManoeuvrePlan plan, double now, double dragBudgetMs)
    {
        var q = OrbitLineQuery.Default;
        q.Origin = HomeCentre;
        q.FocusBodyId = HomeId;
        q.FocusBodyRadiusMetres = 600_000.0;
        q.HasCraftFocus = true;
        q.MapView = true;
        q.OrbitMetres = 2.0e6;
        q.VesselIndex = 0;
        q.Plan = plan;
        q.NowSeconds = now;
        q.DragBudgetMs = dragBudgetMs;
        return q;
    }

    [Fact]
    public void A_drag_rebuilds_the_planned_orbit_every_frame_when_it_fits_the_budget_cheaply_and_in_full_on_release()
    {
        const double r = 700_000.0;
        var world = HomeWorld(new RailsVessel(HomeId, Elements(r), 0.0));
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(1000.0, 100.0, 0.0, 0.0, 0.0, Elements(r), out _));
        var sampler = new OrbitLines();
        sampler.Sample(world, Query(plan, 0.0, 0.0));
        Assert.Equal(1, sampler.GhostRebuilds);
        Assert.Equal(OrbitLines.GhostSamplesPerSegment, sampler.GhostSamples);

        // Dragging with a huge budget (plan 439): rebuilt at most once per 100 ms of wall time, with the cheap sample count. The first drag frame rebuilds (quality change).
        var now = 0.001;
        plan.SetSelectedTime(1020.0, 0.0);
        sampler.Sample(world, Query(plan, now, 1.0e9));
        Assert.Equal(2, sampler.GhostRebuilds);
        // Frames 1 ms apart inside the interval are held.
        for (var k = 2; k <= 5; k++)
        {
            now += 0.001;
            plan.SetSelectedTime(1000.0 + 20.0 * k, 0.0);
            sampler.Sample(world, Query(plan, now, 1.0e9));
            Assert.Equal(2, sampler.GhostRebuilds);
        }
        // The last value is applied as soon as the interval has passed, even though the plan did not change that frame.
        now += 0.11;
        sampler.Sample(world, Query(plan, now, 1.0e9));
        Assert.Equal(3, sampler.GhostRebuilds);
        Assert.Equal(OrbitLines.DragSamplesPerSegment, sampler.GhostSamples);
        sampler.Sample(world, Query(plan, now + 0.001, 1.0e9));
        Assert.Equal(3, sampler.GhostRebuilds);

        // A change just before release, inside the interval: held, then the release builds the full one at once.
        plan.SetSelectedTime(1500.0, 0.0);
        sampler.Sample(world, Query(plan, now + 0.002, 1.0e9));
        Assert.Equal(3, sampler.GhostRebuilds);
        sampler.Sample(world, Query(plan, now + 0.003, 0.0));
        Assert.Equal(4, sampler.GhostRebuilds);
        Assert.Equal(OrbitLines.GhostSamplesPerSegment, sampler.GhostSamples);
        sampler.Sample(world, Query(plan, now + 0.004, 0.0));
        Assert.Equal(4, sampler.GhostRebuilds);
    }

    [Fact]
    public void A_drag_with_a_tiny_budget_rebuilds_less_often_and_the_node_still_follows_every_frame()
    {
        const double r = 700_000.0;
        var elements = Elements(r);
        var world = HomeWorld(new RailsVessel(HomeId, elements, 0.0));
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(1000.0, 100.0, 0.0, 0.0, 0.0, elements, out _));
        var sampler = new OrbitLines();
        sampler.Sample(world, Query(plan, 0.0, 1.0e-9));
        // The first changed frame may rebuild; after it the measured cost is over the budget and the rebuild waits.
        plan.SetSelectedTime(1100.0, 0.0);
        sampler.Sample(world, Query(plan, 0.016, 1.0e-9));
        var afterFirst = sampler.GhostRebuilds;
        for (var k = 2; k <= 6; k++)
        {
            plan.SetSelectedTime(1000.0 + 100.0 * k, 0.0);
            var set = sampler.Sample(world, Query(plan, 0.016 * k, 1.0e-9));
            Assert.Equal(afterFirst, sampler.GhostRebuilds);   // held: the cost is over the budget
            // The node's marker is where the vessel is at the node's time, on the orbit the drag does not change.
            var marker = Assert.Single(set.NodeMarkers);
            var expected = TwoBody.StateFromElements(HomeMu, elements, 1000.0 + 100.0 * k).Position;
            Assert.True((marker.Position + set.Origin - HomeCentre - expected).Magnitude < 1.0, $"frame {k}: the node marker lags the dragged time");
        }
    }
}
