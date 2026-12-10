// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for interplanetary Hohmann transfer: vessel orbits a planet that orbits a star.
/// The transfer must account for the planet's gravity well (patched conic correction).
/// </summary>
[Trait("Tier", "Slow")]
public class InterplanetaryTransferTests
{
    // Star (Sun-like)
    private const int StarId = 1;
    private const double StarMu = 1e14;
    private static readonly BodyRecord Star = new(StarId, StarMu, 5e9, ParentId: null);

    // Departure planet (Kerbin-like)
    private const int PlanetId = 2;
    private const double PlanetMu = 3.53e12;
    private const double PlanetSma = 1.36e10;
    private const double PlanetSoiRadius = 1.36e8;
    private static readonly BodyRecord Planet = new(
        PlanetId, PlanetMu, PlanetSoiRadius, ParentId: StarId,
        EquatorialRadius: 6e5,
        Ephemeris: new BodyEphemeris(
            new OrbitalElements(PlanetSma, 0.0, 0, 0, 0, 0, Epoch: 0, BodyRefId: StarId)));

    // Target body (Duna-like)
    private const int TargetId = 3;
    private const double TargetMu = 3.0e11;
    private const double TargetSma = 2.15e10;
    private static readonly BodyRecord Target = new(
        TargetId, TargetMu, 1e8, ParentId: StarId,
        EquatorialRadius: 3.5e5,
        Ephemeris: new BodyEphemeris(
            new OrbitalElements(TargetSma, 0.0, 0, 0, 0, 0, Epoch: 0, BodyRefId: StarId)));

    private static readonly BodyRecord[] Catalogue = [Star, Planet, Target];

    // Vessel in circular parking orbit around the planet
    private const double ParkingOrbitRadius = 1e6; // 1000 km from planet center

    private static RailsVessel MakeVessel(double ut = 0)
    {
        var el = new OrbitalElements(ParkingOrbitRadius, 0, 0, 0, 0, 0, Epoch: 0, BodyRefId: PlanetId);
        return new RailsVessel(PlanetId, el, ut);
    }

    /// <summary>
    /// Compute the expected patched-conic delta-v for the interplanetary transfer.
    /// 1. Heliocentric Hohmann → v_inf
    /// 2. Parking orbit burn → delta_v that achieves v_inf
    /// </summary>
    private static double ExpectedPatchedConicDeltaV()
    {
        // Heliocentric transfer
        var transfer = HohmannTransfer.Plan(StarMu, PlanetSma, TargetSma);
        var vTransfer = HohmannTransfer.VisViva(StarMu, PlanetSma, transfer.TransferSemiMajorAxis);
        var vPlanet = System.Math.Sqrt(StarMu / PlanetSma);
        var vInf = vTransfer - vPlanet;

        // Parking orbit burn to achieve v_inf
        var vCirc = System.Math.Sqrt(PlanetMu / ParkingOrbitRadius);
        var vBurn = System.Math.Sqrt(vInf * vInf + 2.0 * PlanetMu / ParkingOrbitRadius);
        return vBurn - vCirc;
    }

    /// <summary>
    /// Compute the heliocentric Hohmann delta-v (no gravity well correction).
    /// This is what the buggy code uses — it's always less than the patched-conic value.
    /// </summary>
    private static double HeliocentricOnlyDeltaV()
    {
        var transfer = HohmannTransfer.Plan(StarMu, PlanetSma, TargetSma);
        return transfer.DeltaV1Prograde;
    }

    [Fact]
    public void TryPlanToBody_interplanetary_deltaV_accounts_for_gravity_well()
    {
        // The patched-conic delta-v (from parking orbit) is larger than the
        // heliocentric delta-v because the burn must also overcome the planet's
        // gravity well.
        var expected = ExpectedPatchedConicDeltaV();
        var heliocentricOnly = HeliocentricOnlyDeltaV();

        // Sanity: patched-conic > heliocentric
        Assert.True(expected > heliocentricOnly,
            $"Patched-conic dV ({expected}) should exceed heliocentric dV ({heliocentricOnly})");

        var vessel = MakeVessel();
        var ok = HohmannPlanner.TryPlanToBody(vessel, Catalogue, TargetId, out var result, out var failure);
        Assert.True(ok, $"Expected success but got failure: {failure}");
        Assert.NotNull(result);
        Assert.Null(failure);
        Assert.Equal(TargetId, result!.Value.TargetBodyId);

        var nodeDeltaV = result!.Value.Node1.DeltaVPrograde;

        // The node delta-v must match the patched-conic value, not the heliocentric one.
        Assert.Equal(expected, nodeDeltaV, precision: 1);

        AssertPreviewInterplanetaryTransferArcReachesTargetOrbit();
    }

    private static void AssertPreviewInterplanetaryTransferArcReachesTargetOrbit()
    {
        var vessel = MakeVessel();
        var ok = HohmannPlanner.TryPlanToBody(vessel, Catalogue, TargetId, out var result, out _);
        Assert.True(ok);

        // Build body positions and velocities at UT=0
        var bodyPositions = BodyPropagator.ComputePositions(Catalogue, 0);
        var bodyVelocities = BodyPropagator.ComputeVelocities(Catalogue, 0);

        // Create a manoeuvre plan with the departure node
        var plan = new ManoeuvrePlan();
        var nodeAdded = plan.TryAddNode(
            result!.Value.Node1.UniversalTime,
            result.Value.Node1.DeltaVPrograde,
            result.Value.Node1.DeltaVNormal,
            result.Value.Node1.DeltaVRadial,
            vessel.UniversalTime,
            vessel.Elements,
            out var addFailure);
        Assert.True(nodeAdded, $"Failed to add node: {addFailure}");

        // Preview the transfer
        var preview = plan.Preview(vessel, Catalogue, bodyPositions, bodyVelocities, vessel.UniversalTime);
        Assert.NotNull(preview);

        // The transfer arc should be populated (interplanetary departure detected)
        Assert.True(preview!.Transfer.Count >= 2,
            $"Expected transfer arc with ≥2 points, got {preview.Transfer.Count}");
        Assert.NotNull(preview.TransferAttractorId);
        Assert.Equal(StarId, preview.TransferAttractorId.Value);

        // Check that the transfer arc reaches the target orbit.
        // The maximum heliocentric distance of any transfer point should be
        // close to the target's semi-major axis.
        double maxHeliocentricRadius = 0;
        foreach (var pt in preview.Transfer)
        {
            // pt.Relative is relative to the attractor (star).
            // The heliocentric radius is |pt.Relative|.
            var r = pt.Relative.Magnitude;
            if (r > maxHeliocentricRadius)
                maxHeliocentricRadius = r;
        }

        // The max radius should be at least 95% of the target SMA
        // (allowing for discretisation and the patched-conic approximation).
        var minExpected = TargetSma * 0.95;
        Assert.True(maxHeliocentricRadius >= minExpected,
            $"Transfer arc max heliocentric radius = {maxHeliocentricRadius:E3}, " +
            $"expected ≥ {minExpected:E3} (95% of target SMA {TargetSma:E3}). " +
            $"Arc does not reach target orbit.");
    }
}
