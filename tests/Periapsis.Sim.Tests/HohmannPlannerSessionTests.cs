// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for the session-level Hohmann transfer helpers (plan 023e, Block 2):
/// <see cref="DemoFreePlaySession.GetEligibleHohmannTargets"/> and
/// <see cref="DemoFreePlaySession.TryPlanHohmannTo"/>.
/// Uses synthetic body catalogues — no stock body names/ids.
/// </summary>
public class HohmannPlannerSessionTests
{
    // ── Synthetic body catalogue ──────────────────────────────────────
    //
    // Hierarchy:
    //   Star  (id=10, root, no parent, no ephemeris)
    //   ├── Planet A  (id=20, parent=10, ephemeris — orbits the star)
    //   │   ├── Moon α  (id=30, parent=20, ephemeris)
    //   │   ├── Moon β  (id=31, parent=20, ephemeris)
    //   │   └── Moon γ  (id=32, parent=20, NO ephemeris — should be filtered out)
    //   └── Planet B  (id=21, parent=10, ephemeris — orbits the star)
    //
    // The star itself has no ephemeris (root body).

    private const int StarId = 10;
    private const int PlanetAId = 20;
    private const int PlanetBId = 21;
    private const int MoonAlphaId = 30;
    private const int MoonBetaId = 31;
    private const int MoonGammaId = 32;

    /// <summary>
    /// Multi-body config with a star, two planets, and three moons (one without ephemeris).
    /// </summary>
    private const string MultiBodyBodiesText = """
        BODY
        {
            id = 10
            name = Star
            mu = 1e16
            radius = 700000
            soi = 1e14
            parent = 0
        }
        BODY
        {
            id = 20
            name = PlanetA
            mu = 1e12
            radius = 600000
            soi = 8e7
            parent = 10
            sma = 2e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        BODY
        {
            id = 21
            name = PlanetB
            mu = 1e12
            radius = 500000
            soi = 6e7
            parent = 10
            sma = 4e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 1.0
            epoch = 0
        }
        BODY
        {
            id = 30
            name = MoonAlpha
            mu = 1e8
            radius = 200000
            soi = 5e6
            parent = 20
            sma = 5e6
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        BODY
        {
            id = 31
            name = MoonBeta
            mu = 1e8
            radius = 150000
            soi = 4e6
            parent = 20
            sma = 1e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.5
            epoch = 0
        }
        BODY
        {
            id = 32
            name = MoonGamma
            mu = 1e8
            radius = 100000
            soi = 3e6
            parent = 20
        }
        """;

    // ── GetEligibleHohmannTargets ────────────────────────────────────

    [Fact]
    public void EligibleTargets_from_planet_and_from_star_return_their_own_children_only()
    {
        // Vessel orbits Planet A (id=20). Eligible targets should be:
        // - Planet A's moons with ephemerides: Moon α (30) and Moon β (31)
        // - Planet A's siblings (other planets): Planet B (21)
        // NOT Moon γ (32, no ephemeris), NOT Planet A itself (20), NOT Star (10).
        var session = TestCraftHelper.CreateSession(
            bodyId: PlanetAId,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: MultiBodyBodiesText,
            spawnOnPad: false);

        var targets = session.GetEligibleHohmannTargets();

        var targetIds = targets.Select(b => b.Id).OrderBy(id => id).ToList();

        // Should contain the two moons with ephemerides AND the sibling planet.
        Assert.Equal(3, targets.Count);
        Assert.Contains(MoonAlphaId, targetIds);
        Assert.Contains(MoonBetaId, targetIds);
        Assert.Contains(PlanetBId, targetIds);

        // Must NOT contain:
        Assert.DoesNotContain(MoonGammaId, targetIds); // no ephemeris
        Assert.DoesNotContain(PlanetAId, targetIds);   // is the dominant body
        Assert.DoesNotContain(StarId, targetIds);      // grandparent

        // Vessel orbits the Star (id=10): its eligible targets are the bodies whose ParentId == 10, Planet A (20) and Planet B (21).
        // NOT the star itself (10), NOT any moons (their parent is 20, not 10).
        var starSession = TestCraftHelper.CreateSession(
            bodyId: StarId,
            altitudeAboveSurface: 1e8,
            bodiesConfigText: MultiBodyBodiesText,
            spawnOnPad: false);
        var starTargets = starSession.GetEligibleHohmannTargets();
        var starTargetIds = starTargets.Select(b => b.Id).OrderBy(id => id).ToList();

        Assert.Equal(2, starTargets.Count);
        Assert.Contains(PlanetAId, starTargetIds);
        Assert.Contains(PlanetBId, starTargetIds);
        Assert.DoesNotContain(StarId, starTargetIds);      // is the dominant body
        Assert.DoesNotContain(MoonAlphaId, starTargetIds); // different parent (20, not 10)
        Assert.DoesNotContain(MoonBetaId, starTargetIds);
        Assert.DoesNotContain(MoonGammaId, starTargetIds);
    }

    [Fact]
    public void EligibleTargets_empty_when_landed()
    {
        var session = TestCraftHelper.CreateSession(
            bodyId: PlanetAId,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: MultiBodyBodiesText,
            spawnOnPad: true); // landed

        var targets = session.GetEligibleHohmannTargets();
        Assert.Empty(targets);
    }

    // ── TryPlanHohmannTo ─────────────────────────────────────────────

    [Fact]
    public void TryPlanHohmannTo_valid_target_adds_only_the_transfer_burn_and_tracks_departure()
    {
        // Vessel orbits Planet A. Plan a Hohmann transfer to Moon β (id=31).
        // Adds one node — the transfer burn — whose Δv is the one reported.
        var session = TestCraftHelper.CreateSession(
            bodyId: PlanetAId,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: MultiBodyBodiesText,
            spawnOnPad: false);

        var initialCount = session.ManoeuvrePlan.Count;
        Assert.Null(session.PlannedTransferDepartureUt);

        var ok = session.TryPlanHohmannTo(MoonBetaId, out var failureReason,
            out var waitTime, out var totalDeltaV);

        Assert.True(ok, failureReason ?? "TryPlanHohmannTo should succeed.");
        Assert.Equal(initialCount + 1, session.ManoeuvrePlan.Count);
        Assert.True(waitTime >= 0, "Wait time should be non-negative.");
        Assert.True(totalDeltaV > 0, "Total Δv should be positive.");

        // The first node (departure burn) should be selected.
        Assert.NotNull(session.ManoeuvrePlan.SelectedNode);
        Assert.Equal(totalDeltaV, System.Math.Abs(session.ManoeuvrePlan.SelectedNode!.Value.DeltaVPrograde), 6);

        // Plan 077: the transfer tool's badge counts down to the departure node, until it is deleted.
        var departure = session.PlannedTransferDepartureUt;
        Assert.NotNull(departure);
        Assert.Equal(session.ManoeuvrePlan.SelectedNode!.Value.UniversalTime, departure!.Value, 6);
        Assert.True(departure.Value >= session.UniversalTime);
        session.RemoveSelectedManoeuvre();
        Assert.Null(session.PlannedTransferDepartureUt);

        // Vessel orbits Planet A. Try to plan to a non-existent body id: the target body doesn't exist, so the planner fails.
        var invalidSession = TestCraftHelper.CreateSession(
            bodyId: PlanetAId,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: MultiBodyBodiesText,
            spawnOnPad: false);
        var invalidOk = invalidSession.TryPlanHohmannTo(targetBodyId: 999, out var invalidFailure,
            out var invalidWait, out var invalidDeltaV);
        Assert.False(invalidOk);
        Assert.NotNull(invalidFailure);
        Assert.Equal(0, invalidWait);
        Assert.Equal(0, invalidDeltaV);
    }
}
