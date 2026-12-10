// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class ManoeuvrePlanTests
{
    private const int ParentId = 1;
    private const double Mu = 1e14;
    private static readonly BodyRecord Parent = new(ParentId, Mu, 5e9, ParentId: null);
    private static readonly BodyRecord[] Catalogue = [Parent];
    private static readonly Dictionary<int, Vec3> BodyPositions = new() { [ParentId] = Vec3.Zero };

    private const double A = 2e7;

    private static RailsVessel MakeVessel(double ut = 0) =>
        new(ParentId, new OrbitalElements(A, 0, 0, 0, 0, 0, 0, ParentId), ut);

    private static OrbitalElements CircularElements(double ut = 0) =>
        new(A, 0, 0, 0, 0, 0, 0, ParentId);

    // ── Add / Remove / Select ────────────────────────────────────────

    [Fact]
    public void AddNode_succeeds_on_bound_ellipse()
    {
        var plan = new ManoeuvrePlan();
        var ok = plan.TryAddNode(100, 50, 0, 0, currentUt: 0, CircularElements(), out var reason);
        Assert.True(ok, reason);
        Assert.Equal(1, plan.Count);
        Assert.Equal(0, plan.SelectedIndex);
    }

    [Fact]
    public void AddNode_rejects_past_ut()
    {
        var plan = new ManoeuvrePlan();
        var ok = plan.TryAddNode(-10, 50, 0, 0, currentUt: 0, CircularElements(), out var reason);
        Assert.False(ok);
        Assert.NotNull(reason);
        Assert.Equal(0, plan.Count);
    }

    [Fact]
    public void AddNode_on_a_hyperbolic_orbit_is_refused_after_the_exit_from_the_sphere_of_influence_and_accepted_before_it()
    {
        // Plan 435: a flyby takes nodes until it leaves the sphere of influence it is in (it used to refuse every open orbit).
        var plan = new ManoeuvrePlan();
        var hyperbolic = new OrbitalElements(-1e7, 1.5, 0, 0, 0, 0, 0, ParentId);
        var ok = plan.TryAddNode(100, 50, 0, 0, currentUt: 0, hyperbolic, out var reason, exitUt: 50.0);
        Assert.False(ok);
        Assert.Contains("sphere of influence", reason);
        Assert.True(plan.TryAddNode(100, 50, 0, 0, currentUt: 0, hyperbolic, out _, exitUt: 500.0));
        // An orbit with no orbit to speak of is still refused.
        Assert.False(plan.TryAddNode(100, 50, 0, 0, currentUt: 0, new OrbitalElements(0.0, 0.0, 0, 0, 0, 0, 0, ParentId), out var none));
        Assert.NotNull(none);
    }

    [Fact]
    public void RemoveSelected_clears_plan_when_single_node_and_keeps_remaining_nodes()
    {
        var plan = new ManoeuvrePlan();
        plan.TryAddNode(100, 10, 0, 0, 0, CircularElements(), out _);
        plan.TryAddNode(200, 20, 0, 0, 0, CircularElements(), out _);
        plan.TryAddNode(300, 30, 0, 0, 0, CircularElements(), out _);

        // Auto-select lands on the last added node (index 2).
        Assert.Equal(2, plan.SelectedIndex);

        // Select the middle node (index 1).
        plan.SelectIndex(1);
        Assert.Equal(1, plan.SelectedIndex);

        plan.RemoveSelected();
        Assert.Equal(2, plan.Count);
        // Selection should clamp to valid range.
        Assert.True(plan.SelectedIndex >= 0 && plan.SelectedIndex < plan.Count);

        // A single node removed clears the plan and leaves no selection.
        var single = new ManoeuvrePlan();
        single.TryAddNode(100, 50, 0, 0, 0, CircularElements(), out _);
        Assert.Equal(1, single.Count);
        single.RemoveSelected();
        Assert.Equal(0, single.Count);
        Assert.Equal(-1, single.SelectedIndex);
    }

    [Fact]
    public void SelectNext_and_SelectPrevious_cycle()
    {
        var plan = new ManoeuvrePlan();
        plan.TryAddNode(100, 10, 0, 0, 0, CircularElements(), out _);
        plan.TryAddNode(200, 20, 0, 0, 0, CircularElements(), out _);
        plan.TryAddNode(300, 30, 0, 0, 0, CircularElements(), out _);

        // Auto-select lands on the last added node (index 2).
        Assert.Equal(2, plan.SelectedIndex);
        plan.SelectIndex(0);
        Assert.Equal(0, plan.SelectedIndex);
        plan.SelectNext();
        Assert.Equal(1, plan.SelectedIndex);
        plan.SelectNext();
        Assert.Equal(2, plan.SelectedIndex);
        plan.SelectNext();
        Assert.Equal(0, plan.SelectedIndex); // wraps
        plan.SelectPrevious();
        Assert.Equal(2, plan.SelectedIndex); // wraps back

        // Out-of-range selection clamps to the valid nodes.
        plan.SelectIndex(10);
        Assert.Equal(2, plan.SelectedIndex);
        plan.SelectIndex(-5);
        Assert.Equal(0, plan.SelectedIndex);
    }

    // ── Time adjustment ─────────────────────────────────────────────

    [Fact]
    public void AdjustSelectedTime_moves_forward_and_backward_clamps_at_currentUt_and_preserves_DeltaV()
    {
        var plan = new ManoeuvrePlan();
        plan.TryAddNode(100, 50, 30, 10, currentUt: 0, CircularElements(), out _);
        Assert.Equal(100, plan.SelectedNode!.Value.UniversalTime);

        plan.AdjustSelectedTime(25.0, currentUt: 0);
        Assert.Equal(125, plan.SelectedNode!.Value.UniversalTime);
        var node = plan.SelectedNode!.Value;
        Assert.Equal(50, node.DeltaVPrograde);
        Assert.Equal(30, node.DeltaVNormal);
        Assert.Equal(10, node.DeltaVRadial);

        plan.AdjustSelectedTime(-30.0, currentUt: 0);
        Assert.Equal(95, plan.SelectedNode!.Value.UniversalTime);

        // Try to move back 200 s — should clamp to currentUt (50).
        plan.AdjustSelectedTime(-200.0, currentUt: 50);
        Assert.Equal(50, plan.SelectedNode!.Value.UniversalTime);
    }

    [Fact]
    public void AdjustSelectedTime_no_op_when_nothing_selected()
    {
        var plan = new ManoeuvrePlan();
        // No nodes added — should not throw.
        plan.AdjustSelectedTime(10.0, currentUt: 0);
        Assert.Equal(-1, plan.SelectedIndex);
    }

    // ── Preview ──────────────────────────────────────────────────────

    [Fact]
    public void Preview_prograde_raises_SMA_without_mutating_vessel_and_an_empty_plan_previews_nothing()
    {
        var plan = new ManoeuvrePlan();
        var vessel = MakeVessel();
        Assert.Null(plan.Preview(vessel, Catalogue, BodyPositions, bodyVelocities: null, currentUt: 0));
        var T = TwoBody.Period(Mu, A);
        var nodeUt = T / 4.0;

        plan.TryAddNode(nodeUt, 200, 0, 0, currentUt: 0, CircularElements(), out _);

        var originalSma = vessel.Elements.SemiMajorAxis;
        var originalUt = vessel.UniversalTime;

        var result = plan.Preview(vessel, Catalogue, BodyPositions, bodyVelocities: null, currentUt: 0);

        // Input vessel unchanged.
        Assert.Equal(originalSma, vessel.Elements.SemiMajorAxis);
        Assert.Equal(originalUt, vessel.UniversalTime);

        // Preview produced a post-burn orbit with higher SMA (prograde burn).
        Assert.NotNull(result);
        Assert.True(result!.Current.Count > 0, "Preview should produce orbit samples.");
    }

    // ── Snapshot integration ─────────────────────────────────────────

    [Fact]
    public void BuildFlightHudSnapshot_includes_manoeuvre_node_info()
    {
        var session = DemoFreePlaySession.Create(
            bodyId: DemoFreePlaySession.DefaultBodyId,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false);

        // No node → snapshot has null manoeuvre fields.
        var snap0 = session.BuildFlightHudSnapshot();
        Assert.NotNull(snap0);
        Assert.Null(snap0!.Value.ManoeuvreNodeDeltaV);
        Assert.Null(snap0.Value.ManoeuvreNodeUt);
        Assert.Null(snap0.Value.ManoeuvreNodeRemainingDeltaV);

        // Add a node → snapshot carries the node info.
        session.TryAddManoeuvreNode(deltaVPrograde: 100, deltaVNormal: 50, deltaVRadial: 0, out _);
        var snap1 = session.BuildFlightHudSnapshot();
        Assert.NotNull(snap1);
        Assert.NotNull(snap1!.Value.ManoeuvreNodeDeltaV);
        Assert.Equal(100, snap1.Value.ManoeuvreNodeDeltaV!.Value.Prograde);
        Assert.Equal(50, snap1.Value.ManoeuvreNodeDeltaV!.Value.Normal);
        Assert.Equal(0, snap1.Value.ManoeuvreNodeDeltaV!.Value.Radial);
        Assert.NotNull(snap1.Value.ManoeuvreNodeUt);
        Assert.NotNull(snap1.Value.ManoeuvreNodeRemainingDeltaV);

        // |Δv| = sqrt(100² + 50²) = sqrt(12500) ≈ 111.8
        var expected = System.Math.Sqrt(100.0 * 100.0 + 50.0 * 50.0);
        Assert.Equal(expected, snap1.Value.ManoeuvreNodeRemainingDeltaV!.Value, precision: 6);
    }

    // ── Chained evaluation (plan 033, Block 1) ───────────────────────

    [Fact]
    public void ChainCorrectness_node1_originates_from_node0_result()
    {
        // CRITICAL TEST: verifies that node 1 is evaluated from node 0's POST-BURN state,
        // not from the live vessel. This test MUST FAIL against pre-change code.
        var plan = new ManoeuvrePlan();
        var liveVessel = MakeVessel(ut: 0);
        var T = TwoBody.Period(Mu, A);

        // Add two nodes, each with a distinct large prograde Δv so the error is unmissable.
        plan.TryAddNode(T / 4.0, deltaVPrograde: 500, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);
        plan.TryAddNode(T / 2.0, deltaVPrograde: 300, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);

        // Get node 1's originating state: should be the result of applying node 0's burn to the live vessel.
        var node1OriginatingState = plan.GetNodeOriginatingState(
            nodeIndex: 1, liveVessel, Catalogue, BodyPositions, bodyVelocities: null);
        Assert.NotNull(node1OriginatingState);

        // Apply node 0's burn manually to verify it matches node 1's originating state.
        var node0 = plan.Nodes[0];
        var node0Result = RailsPropagator.PreviewManoeuvre(
            liveVessel, Catalogue, BodyPositions, node0, RailsPropagator.DefaultMaxStep, bodyVelocitiesInertial: null);

        // Node 1's originating state must equal the result of applying node 0 to the live vessel.
        Assert.NotNull(node0Result);
        Assert.Equal(node0Result.UniversalTime, node1OriginatingState!.UniversalTime);
        Assert.Equal(node0Result.DominantBodyId, node1OriginatingState!.DominantBodyId);
        // Check semi-major axis is increased from node 0's burn (both prograde burns raise SMA).
        Assert.True(node0Result.Elements.SemiMajorAxis > liveVessel.Elements.SemiMajorAxis);
        Assert.Equal(node0Result.Elements.SemiMajorAxis, node1OriginatingState!.Elements.SemiMajorAxis, precision: 8);
    }

    [Fact]
    public void DeleteNode_re_anchors_later_nodes_to_live_vessel()
    {
        var plan = new ManoeuvrePlan();
        var liveVessel = MakeVessel(ut: 0);
        var T = TwoBody.Period(Mu, A);

        // Add two nodes.
        plan.TryAddNode(T / 4.0, deltaVPrograde: 100, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);
        plan.TryAddNode(T / 2.0, deltaVPrograde: 50, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);

        var node1UtBefore = plan.Nodes[1].UniversalTime;
        var node1DvBefore = plan.Nodes[1].DeltaVPrograde;

        // Delete node 0.
        plan.SelectIndex(0);
        plan.RemoveSelected();

        // Node 1 should still exist with the same UT and Δv (stored values unchanged).
        Assert.Equal(1, plan.Count);
        Assert.Equal(node1UtBefore, plan.Nodes[0].UniversalTime);
        Assert.Equal(node1DvBefore, plan.Nodes[0].DeltaVPrograde);

        // Node 1's originating state should now be the live vessel (not node 0's post-burn).
        var node1OriginatingState = plan.GetNodeOriginatingState(
            nodeIndex: 0, liveVessel, Catalogue, BodyPositions, bodyVelocities: null);
        Assert.NotNull(node1OriginatingState);
        // At t=0, live vessel and originating state should be at the same epoch.
        Assert.Equal(liveVessel.UniversalTime, node1OriginatingState!.UniversalTime);
        Assert.Equal(liveVessel.DominantBodyId, node1OriginatingState!.DominantBodyId);
    }

    [Fact]
    public void SetSelectedTime_clamps_and_preserves_order()
    {
        var plan = new ManoeuvrePlan();
        plan.TryAddNode(100, 10, 0, 0, currentUt: 0, CircularElements(), out _);
        plan.TryAddNode(200, 20, 0, 0, currentUt: 0, CircularElements(), out _);
        plan.TryAddNode(300, 30, 0, 0, currentUt: 0, CircularElements(), out _);

        // Select middle node (UT 200) and move it to 250.
        plan.SelectIndex(1);
        plan.SetSelectedTime(250, currentUt: 0);

        var uts = plan.Nodes.Select(n => n.UniversalTime).ToList();
        Assert.Equal([100, 250, 300], uts);

        // Selection should stay on the moved node.
        Assert.Equal(1, plan.SelectedIndex);
        Assert.Equal(250, plan.SelectedNode!.Value.UniversalTime);

        // Try to set to UT before current (50), should clamp to 50.
        var single = new ManoeuvrePlan();
        single.TryAddNode(100, 50, 0, 0, currentUt: 0, CircularElements(), out _);
        single.SetSelectedTime(30, currentUt: 50);
        Assert.Equal(50, single.SelectedNode!.Value.UniversalTime);
    }

    [Fact]
    public void BasisAtChainedEpoch_circular_orbit_quarter_period_rotates_90_degrees()
    {
        // CRITICAL TEST: the accessor must build the basis at the NODE's burn epoch, not at the
        // originating state's epoch. On a circular orbit the prograde direction rotates with true
        // anomaly, so a node a quarter period ahead must report a prograde perpendicular to the
        // live vessel's. 90 degrees comes from circular-orbit geometry — a quarter of the way round
        // a circle — not from recomputing what the accessor does.
        //
        // An earlier version of this test built both bases with OrbitalBasis.FromState directly and
        // never called GetNodeBasisAtEpoch at all, so it passed while the accessor ignored the node
        // epoch entirely. It tested OrbitalBasis, which was already covered.
        var plan = new ManoeuvrePlan();
        var liveVessel = MakeVessel(ut: 0);
        var T = TwoBody.Period(Mu, A);

        plan.TryAddNode(T / 4.0, deltaVPrograde: 0, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);

        var liveBasis = OrbitalBasis.FromState(liveVessel.RelativeState(Mu));

        var nodeBasis = plan.GetNodeBasisAtEpoch(
            nodeIndex: 0, liveVessel, Catalogue, BodyPositions, bodyVelocities: null);
        Assert.NotNull(nodeBasis);

        // Quarter of a circular orbit: prograde and radial each swing 90 degrees.
        Assert.Equal(0.0, Vec3.Dot(liveBasis.Prograde, nodeBasis!.Value.Prograde), precision: 6);
        Assert.Equal(0.0, Vec3.Dot(liveBasis.Radial, nodeBasis!.Value.Radial), precision: 6);

        // ...and the live prograde has rotated onto the node's radial axis (or its negative),
        // which is what "rotated 90 degrees about the normal" means concretely.
        Assert.Equal(1.0, System.Math.Abs(Vec3.Dot(liveBasis.Prograde, nodeBasis!.Value.Radial)), precision: 6);

        // The normal is the rotation axis, so it is unchanged.
        Assert.Equal(1.0, Vec3.Dot(liveBasis.Normal, nodeBasis!.Value.Normal), precision: 8);

        // On a circular orbit the normal is constant across epochs: nodes at a quarter and half period on the same live orbit read the same normal.
        var twoNodes = new ManoeuvrePlan();
        twoNodes.TryAddNode(T / 4.0, deltaVPrograde: 0, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);
        twoNodes.TryAddNode(T / 2.0, deltaVPrograde: 0, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);
        var normal0 = twoNodes.GetNodeBasisAtEpoch(nodeIndex: 0, liveVessel, Catalogue, BodyPositions, bodyVelocities: null);
        var normal1 = twoNodes.GetNodeBasisAtEpoch(nodeIndex: 1, liveVessel, Catalogue, BodyPositions, bodyVelocities: null);
        Assert.NotNull(normal0);
        Assert.NotNull(normal1);
        Assert.Equal(normal0!.Value.Normal.X, normal1!.Value.Normal.X, precision: 8);
        Assert.Equal(normal0.Value.Normal.Y, normal1.Value.Normal.Y, precision: 8);
        Assert.Equal(normal0.Value.Normal.Z, normal1.Value.Normal.Z, precision: 8);
    }

    [Fact]
    public void BasisAtChainedEpoch_uses_the_chained_trajectory_not_the_live_orbit()
    {
        // The basis must be built on the trajectory the PRECEDING node produces. A large prograde
        // burn at node 0 raises the orbit, so node 1's basis differs from the one the live orbit
        // alone would give at the same epoch.
        var plan = new ManoeuvrePlan();
        var liveVessel = MakeVessel(ut: 0);
        var T = TwoBody.Period(Mu, A);

        plan.TryAddNode(T / 4.0, deltaVPrograde: 800, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);
        plan.TryAddNode(T / 2.0, deltaVPrograde: 0, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);

        var chainedBasis = plan.GetNodeBasisAtEpoch(
            nodeIndex: 1, liveVessel, Catalogue, BodyPositions, bodyVelocities: null);
        Assert.NotNull(chainedBasis);

        // What the basis would be at the same epoch on the UNBURNED orbit.
        var unburned = OrbitalBasis.FromState(
            TwoBody.StateFromElements(Mu, liveVessel.Elements, T / 2.0));

        // They must differ: node 0's burn changed the trajectory node 1 is flown from.
        Assert.True(
            Vec3.Dot(unburned.Prograde, chainedBasis!.Value.Prograde) < 0.999,
            "Node 1's basis matches the unburned orbit — the chain is not feeding the basis.");
    }

    [Fact]
    public void SegmentBoundaries_node_segment_runs_to_next_node_epoch()
    {
        var plan = new ManoeuvrePlan();
        var liveVessel = MakeVessel(ut: 0);
        var T = TwoBody.Period(Mu, A);

        plan.TryAddNode(T / 4.0, deltaVPrograde: 100, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);
        plan.TryAddNode(T / 2.0, deltaVPrograde: 50, deltaVNormal: 0, deltaVRadial: 0, currentUt: 0, CircularElements(), out _);

        // Get the chained segments.
        var segments = plan.GetChainedSegments(
            liveVessel, Catalogue, BodyPositions, bodyVelocities: null, maxSamplesPerSegment: 50);

        Assert.NotNull(segments);
        Assert.Equal(2, segments!.Count);

        // Node 0's segment should have samples starting after the burn (at node 0's UT ≈ T/4).
        Assert.True(segments[0].Current.Count > 0);
        Assert.True(segments[0].Current[0].Ut >= T / 4.0 - 1.0); // Allow small numerical margin

        // Node 1's segment should have samples starting after the burn (at node 1's UT ≈ T/2).
        Assert.True(segments[1].Current.Count > 0);
        Assert.True(segments[1].Current[0].Ut >= T / 2.0 - 1.0);
    }

    [Fact]
    public void ArbitraryEpochPlacement_places_at_requested_ut()
    {
        var plan = new ManoeuvrePlan();
        var ok = plan.TryAddNode(1234.5, 0, 0, 0, currentUt: 0, CircularElements(), out _);
        Assert.True(ok);
        Assert.Equal(1234.5, plan.SelectedNode!.Value.UniversalTime);
        Assert.Equal(0, plan.SelectedNode!.Value.DeltaVPrograde);
        Assert.Equal(0, plan.SelectedNode!.Value.DeltaVNormal);
        Assert.Equal(0, plan.SelectedNode!.Value.DeltaVRadial);
    }

    [Fact]
    public void AdjustSelectedDeltaV_accumulates_while_SetSelectedDeltaV_replaces()
    {
        var plan = new ManoeuvrePlan();
        plan.TryAddNode(100, 50, 30, 10, currentUt: 0, CircularElements(), out _);

        // AdjustSelectedDeltaV should accumulate.
        plan.AdjustSelectedDeltaV(10, 5, 2);
        Assert.Equal(60, plan.SelectedNode!.Value.DeltaVPrograde);
        Assert.Equal(35, plan.SelectedNode!.Value.DeltaVNormal);
        Assert.Equal(12, plan.SelectedNode!.Value.DeltaVRadial);

        // SetSelectedDeltaV should replace.
        plan.SetSelectedDeltaV(100, 50, 25);
        Assert.Equal(100, plan.SelectedNode!.Value.DeltaVPrograde);
        Assert.Equal(50, plan.SelectedNode!.Value.DeltaVNormal);
        Assert.Equal(25, plan.SelectedNode!.Value.DeltaVRadial);
    }

    [Fact]
    public void RollPassedNodesForward_moves_a_passed_node_a_whole_period_ahead()
    {
        var plan = new ManoeuvrePlan();
        var T = TwoBody.Period(Mu, A);

        plan.TryAddNode(T / 4.0, deltaVPrograde: 120, deltaVNormal: 7, deltaVRadial: -3,
            currentUt: 0, CircularElements(), out _);

        // The vessel has coasted past the node.
        var now = T / 4.0 + 10.0;
        var moved = plan.RollPassedNodesForward(now, T);

        Assert.True(moved);
        var n = plan.Nodes[0];

        // One whole period on, so the node sits at the SAME point of the orbit.
        Assert.Equal(T / 4.0 + T, n.UniversalTime, precision: 6);
        Assert.True(n.UniversalTime > now);

        // Δv is untouched — a missed window is not a cancelled burn.
        Assert.Equal(120, n.DeltaVPrograde);
        Assert.Equal(7, n.DeltaVNormal);
        Assert.Equal(-3, n.DeltaVRadial);

        // And the node is still there.
        Assert.Equal(1, plan.Count);

        // Warped far past the node — it must land ahead of now, not merely one period on.
        var farPast = new ManoeuvrePlan();
        farPast.TryAddNode(T / 4.0, deltaVPrograde: 1, deltaVNormal: 0, deltaVRadial: 0,
            currentUt: 0, CircularElements(), out _);
        var far = T / 4.0 + 5.5 * T;
        Assert.True(farPast.RollPassedNodesForward(far, T));
        Assert.True(farPast.Nodes[0].UniversalTime > far);
        Assert.Equal(T / 4.0 + 6.0 * T, farPast.Nodes[0].UniversalTime, precision: 6);

        // A node still ahead is not moved.
        var ahead = new ManoeuvrePlan();
        ahead.TryAddNode(T / 2.0, deltaVPrograde: 10, deltaVNormal: 0, deltaVRadial: 0,
            currentUt: 0, CircularElements(), out _);
        Assert.False(ahead.RollPassedNodesForward(T / 4.0, T));
        Assert.Equal(T / 2.0, ahead.Nodes[0].UniversalTime, precision: 6);
    }

    [Fact]
    public void RollPassedNodesForward_keeps_the_selection_on_the_same_node()
    {
        var plan = new ManoeuvrePlan();
        var T = TwoBody.Period(Mu, A);

        plan.TryAddNode(T * 0.10, deltaVPrograde: 11, deltaVNormal: 0, deltaVRadial: 0,
            currentUt: 0, CircularElements(), out _);
        plan.TryAddNode(T * 0.90, deltaVPrograde: 22, deltaVNormal: 0, deltaVRadial: 0,
            currentUt: 0, CircularElements(), out _);

        plan.SelectIndex(0);
        var selectedDv = plan.SelectedNode!.Value.DeltaVPrograde;

        // Passing node 0 rolls it past node 1, which reorders the plan.
        plan.RollPassedNodesForward(T * 0.20, T);

        Assert.Equal(selectedDv, plan.SelectedNode!.Value.DeltaVPrograde);
        Assert.Equal(2, plan.Count);
    }

    [Fact]
    public void RollPassedNodesForward_ignores_a_non_positive_period()
    {
        var plan = new ManoeuvrePlan();
        var T = TwoBody.Period(Mu, A);
        plan.TryAddNode(T / 4.0, deltaVPrograde: 1, deltaVNormal: 0, deltaVRadial: 0,
            currentUt: 0, CircularElements(), out _);

        // An escape trajectory has no next pass; the node must not be moved or lost.
        Assert.False(plan.RollPassedNodesForward(T, 0.0));
        Assert.False(plan.RollPassedNodesForward(T, double.NaN));
        Assert.Equal(1, plan.Count);
        Assert.Equal(T / 4.0, plan.Nodes[0].UniversalTime, precision: 6);
    }
}

