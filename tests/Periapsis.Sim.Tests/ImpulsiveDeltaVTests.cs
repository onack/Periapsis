// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Impulsive Δv in shared inertial frame. Synthetic μ; parent-only catalogue.
/// </summary>
public class ImpulsiveDeltaVTests
{
    private const int ParentId = 1;
    private const double Mu = 1e14;
    private const double Soi = 5e9;

    private static readonly BodyRecord Parent = new(ParentId, Mu, Soi, ParentId: null);
    private static readonly BodyRecord[] Catalogue = [Parent];
    private static readonly Dictionary<int, Vec3> BodyPositions = new() { [ParentId] = Vec3.Zero };

    [Fact]
    public void Prograde_burn_increases_semi_major_axis()
    {
        const double a = 2e7;
        var el = new OrbitalElements(a, 0, 0, 0, 0, 0, 0, ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        var state = vessel.RelativeState(Mu);

        // Prograde = +velocity direction in inertial (parent at origin)
        var prograde = state.Velocity.Normalized;
        const double dv = 200.0; // m/s
        var burned = RailsPropagator.ApplyImpulsiveDeltaV(
            vessel, Catalogue, BodyPositions, prograde * dv);

        Assert.Equal(0, burned.UniversalTime);
        Assert.True(burned.Elements.SemiMajorAxis > a,
            $"a should increase: was {a}, now {burned.Elements.SemiMajorAxis}");
        Assert.Equal(OrbitSituation.BoundEllipse, OrbitSituationClassifier.Classify(burned.Elements));

        AssertRetrogradeBurnAtApoapsisLowersPeriapsis();
    }

    private void AssertRetrogradeBurnAtApoapsisLowersPeriapsis()
    {
        // Burn at apoapsis (M = π): retrograde drops periapsis (classic); a also falls.
        const double a = 3e7;
        const double e = 0.1;
        var el = new OrbitalElements(a, e, 0, 0, 0, MeanAnomaly: System.Math.PI, Epoch: 0, BodyRefId: ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        var rp0 = TwoBody.PeriapsisRadius(a, e);

        var vHat = vessel.RelativeState(Mu).Velocity.Normalized;
        var burned = RailsPropagator.ApplyImpulsiveDeltaV(
            vessel, Catalogue, BodyPositions, vHat * (-200.0));

        Assert.True(burned.Elements.SemiMajorAxis < a,
            $"a should decrease: was {a}, now {burned.Elements.SemiMajorAxis}");
        var rp1 = TwoBody.PeriapsisRadius(burned.Elements.SemiMajorAxis, burned.Elements.Eccentricity);
        Assert.True(rp1 < rp0 - 1.0,
            $"periapsis should drop: was {rp0}, now {rp1}");
        Assert.True(burned.Elements.Eccentricity > e,
            $"e should rise when peri drops with apo nearly fixed: was {e}, now {burned.Elements.Eccentricity}");
    }

    [Fact]
    public void DeltaV_then_negative_returns_near_original_elements()
    {
        const double a = 2.5e7;
        var el = new OrbitalElements(a, 0.05, 0.2, 0.3, 0.4, 0.5, 0, ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        var dv = new Vec3(50, -30, 20);

        var mid = RailsPropagator.ApplyImpulsiveDeltaV(vessel, Catalogue, BodyPositions, dv);
        var back = RailsPropagator.ApplyImpulsiveDeltaV(mid, Catalogue, BodyPositions, -dv);

        Assert.Equal(vessel.UniversalTime, back.UniversalTime);
        Assert.Equal(vessel.DominantBodyId, back.DominantBodyId);
        Assert.Equal(vessel.Elements.SemiMajorAxis, back.Elements.SemiMajorAxis, precision: 0);
        Assert.Equal(vessel.Elements.Eccentricity, back.Elements.Eccentricity, precision: 8);
        Assert.Equal(vessel.Elements.Inclination, back.Elements.Inclination, precision: 8);

        var r0 = vessel.RelativeState(Mu).Position;
        var r1 = back.RelativeState(Mu).Position;
        AssertRelativeClose(r0, r1, 1e-8);

        AssertPositionIdenticalAcrossBurn();
    }

    private void AssertPositionIdenticalAcrossBurn()
    {
        var el = new OrbitalElements(2e7, 0.02, 0.1, 0, 0.5, 1.0, 0, ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        var rBefore = vessel.InertialState(Mu, Vec3.Zero, Vec3.Zero).Position;

        var burned = RailsPropagator.ApplyImpulsiveDeltaV(
            vessel, Catalogue, BodyPositions, new Vec3(100, 0, 0));
        var rAfter = burned.InertialState(Mu, Vec3.Zero, Vec3.Zero).Position;

        // Re-elementise + reconstruct introduces tiny float noise; position must match tightly.
        AssertRelativeClose(rBefore, rAfter, 1e-12);
    }

    private static void AssertRelativeClose(Vec3 expected, Vec3 actual, double relTol)
    {
        var scale = System.Math.Max(expected.Magnitude, 1.0);
        var err = (actual - expected).Magnitude / scale;
        Assert.True(err <= relTol,
            $"relative error {err:E4} > {relTol:E4}; expected {expected}, actual {actual}");
    }
}
