// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for <see cref="HohmannPlanner.TryPlanToBody"/> — inter-body Hohmann planning
/// with piloted tolerance constants (023e).
///
/// Fixture topology: chaser orbits Parent; target moon also orbits Parent.
/// TryPlanToBody plans a Hohmann from the chaser's orbit about Parent to the target body's
/// orbit about the same Parent.
/// </summary>
public class HohmannPlannerBodyTests
{
    // --- Fixture: parent star + moon (target) + chaser in circular orbit about parent ---

    private const int ParentId = 1;
    private const double ParentMu = 1e14;
    private const int MoonId = 10;
    private const double MoonMu = 1e10;
    private const double MoonSma = 5e8;       // moon orbits parent at 500 Mm
    private const double ChaserSma = 1e8;     // chaser orbits parent at 100 Mm (inside moon's orbit)

    private static readonly BodyRecord Parent = new(ParentId, ParentMu, 5e9, ParentId: null);

    private static readonly BodyRecord Moon = new(
        MoonId, MoonMu, 1e9, ParentId,
        EquatorialRadius: 5e5,
        Ephemeris: new BodyEphemeris(
            new OrbitalElements(MoonSma, 0.001, 0, 0, 0, 0.5, Epoch: 0, BodyRefId: ParentId)));

    private static readonly BodyRecord[] Catalogue = [Parent, Moon];

    /// <summary>Chaser in a near-circular orbit about the parent body.</summary>
    private static RailsVessel MakeCircularChaser(double sma = ChaserSma, double e = 0, double inc = 0)
    {
        var el = new OrbitalElements(sma, e, inc, 0, 0, 0, Epoch: 0, BodyRefId: ParentId);
        return new RailsVessel(ParentId, el, universalTime: 0);
    }

    // --- 1. Success fixture ---

    [Fact]
    public void TryPlanToBody_success_returns_valid_nodes()
    {
        var chaser = MakeCircularChaser();
        var ok = HohmannPlanner.TryPlanToBody(chaser, Catalogue, MoonId, out var result, out var failure);

        Assert.True(ok, $"Expected success but got failure: {failure}");
        Assert.NotNull(result);
        Assert.Null(failure);

        var r = result.Value;
        Assert.Equal(MoonId, r.TargetBodyId);

        // Wait ≥ 0
        Assert.True(r.WaitTime >= 0, $"Wait time should be ≥ 0, got {r.WaitTime}");

        // Node1 Δv prograde matches HohmannTransfer at r1→r2
        var expected = HohmannTransfer.Plan(ParentMu, ChaserSma, MoonSma);
        // Plan 1330: aimed at the moon's real radius at arrival (an eccentric orbit), so close to, not exactly, the circular figure.
        Assert.InRange(r.Node1.DeltaVPrograde, expected.DeltaV1Prograde * 0.99, expected.DeltaV1Prograde * 1.01);
        Assert.Equal(expected.DeltaV2Prograde, r.Node2.DeltaVPrograde, precision: 9);

        // Node1 UT = chaser UT + wait
        Assert.Equal(chaser.UniversalTime + r.WaitTime, r.Node1.UniversalTime, precision: 9);

        // Node2 UT = node1 UT + transfer time
        Assert.Equal(r.Node1.UniversalTime + r.Transfer.TransferTime, r.Node2.UniversalTime, precision: 9);

        // Normal and radial components are zero (coplanar prograde burns)
        Assert.Equal(0, r.Node1.DeltaVNormal);
        Assert.Equal(0, r.Node1.DeltaVRadial);
        Assert.Equal(0, r.Node2.DeltaVNormal);
        Assert.Equal(0, r.Node2.DeltaVRadial);
    }

    // --- 2. Different parent: refuse ---

    [Fact]
    public void TryPlanToBody_different_parent_refuses()
    {
        // Chaser orbits ParentId (1). Create a second star system with its own parent + moon.
        var otherParent = new BodyRecord(2, 1e14, 5e9, ParentId: null);
        var otherMoon = new BodyRecord(
            20, 1e8, 1e8, 2,  // orbits otherParent (id=2), NOT ParentId (id=1)
            Ephemeris: new BodyEphemeris(
                new OrbitalElements(3e8, 0, 0, 0, 0, 0, Epoch: 0, BodyRefId: 2)));
        var catalogue = new[] { Parent, Moon, otherParent, otherMoon };

        var chaser = MakeCircularChaser(); // orbits ParentId=1
        var ok = HohmannPlanner.TryPlanToBody(chaser, catalogue, 20, out var result, out var failure);

        Assert.False(ok);
        Assert.Null(result);
        Assert.NotNull(failure);
        // Now fails because the dominant body has no parent (can't do interplanetary transfer)
        Assert.Contains("no parent", failure);
    }

    // --- 3. Eccentricity ignored — plan using semi-major axis as circular radius ---

    [Fact]
    public void TryPlanToBody_eccentric_chaser_and_target_succeed_eccentricity_ignored()
    {
        // e=0.01 is far above CircularEccentricityTolerance (1e-6) but within PilotedEccentricityTolerance (0.02): the old planner would reject it.
        // Eccentricity is ignored — the planner uses semi-major axis as the circular radius.
        foreach (var e in new[] { 0.05, 0.01 })
        {
            var chaser = MakeCircularChaser(e: e);
            var ok = HohmannPlanner.TryPlanToBody(chaser, Catalogue, MoonId, out var result, out var failure);
            Assert.True(ok, $"Expected success at chaser e={e} but got failure: {failure}");
            Assert.NotNull(result);
        }

        // Target eccentricity ignored too.
        var eccentricMoon = new BodyRecord(
            MoonId, MoonMu, 1e9, ParentId,
            EquatorialRadius: 5e5,
            Ephemeris: new BodyEphemeris(
                new OrbitalElements(MoonSma, 0.05, 0, 0, 0, 0.5, Epoch: 0, BodyRefId: ParentId)));
        var targetCatalogue = new[] { Parent, eccentricMoon };

        var targetChaser = MakeCircularChaser();
        var targetOk = HohmannPlanner.TryPlanToBody(targetChaser, targetCatalogue, MoonId, out var targetResult, out var targetFailure);

        Assert.True(targetOk, $"Expected success with target e=0.05 but got failure: {targetFailure}");
        Assert.NotNull(targetResult);
    }

    // --- 5. Inclined target: planned in-plane, relative inclination reported (plan 384) ---

    [Fact]
    public void TryPlanToBody_inclined_target_plans_in_plane_and_reports_inclination()
    {
        // Moon orbits parent at 10 degrees inclination; chaser orbits parent at 0 degrees. Used to be refused above 5 degrees.
        var moonInc = 10.0 * System.Math.PI / 180.0;
        var inclinedMoon = new BodyRecord(
            MoonId, MoonMu, 1e9, ParentId,
            EquatorialRadius: 5e5,
            Ephemeris: new BodyEphemeris(
                new OrbitalElements(MoonSma, 0.001, moonInc, 0, 0, 0.5, Epoch: 0, BodyRefId: ParentId)));
        var catalogue = new[] { Parent, inclinedMoon };

        var chaser = MakeCircularChaser(); // inc = 0 about parent
        var ok = HohmannPlanner.TryPlanToBody(chaser, catalogue, MoonId, out var result, out var failure);

        Assert.True(ok, failure);
        Assert.NotNull(result);
        Assert.Equal(moonInc, result.Value.RelativeInclinationRadians, precision: 3);
        Assert.Equal(0, result.Value.Node1.DeltaVNormal);
    }

    // --- 6. Piloted tolerance constants ---

    [Fact]
    public void PilotedEccentricityTolerance_wider_than_circular()
    {
        Assert.True(HohmannPlanner.PilotedEccentricityTolerance > HohmannPlanner.CircularEccentricityTolerance);
    }

    // --- 7. Target body not found, and a root body with no ephemeris ---

    [Fact]
    public void TryPlanToBody_unknown_and_root_body_targets_refuse_with_reason()
    {
        var chaser = MakeCircularChaser();

        var unknownOk = HohmannPlanner.TryPlanToBody(chaser, Catalogue, 999, out var unknownResult, out var unknownFailure);
        Assert.False(unknownOk);
        Assert.Null(unknownResult);
        Assert.NotNull(unknownFailure);
        Assert.Contains("not found", unknownFailure);

        // Target body has no ephemeris (root body).
        var rootOk = HohmannPlanner.TryPlanToBody(chaser, Catalogue, ParentId, out var rootResult, out var rootFailure);
        Assert.False(rootOk);
        Assert.Null(rootResult);
        Assert.NotNull(rootFailure);
        Assert.Contains("ephemeris", rootFailure, StringComparison.OrdinalIgnoreCase);
    }

    // --- 10. Existing Plan(radius) still rejects e > CircularEccentricityTolerance ---

    [Fact]
    public void Existing_Plan_rejects_e_above_circular_tolerance()
    {
        // e=0.01 is within piloted tolerance but above circular tolerance — old Plan must still reject
        var el = new OrbitalElements(ChaserSma, 0.01, 0, 0, 0, 0, 0, ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        Assert.Throws<InvalidOperationException>(() =>
            HohmannPlanner.Plan(vessel, Catalogue, 3e7));
    }
}
