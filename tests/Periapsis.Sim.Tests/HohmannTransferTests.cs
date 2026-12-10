// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class HohmannTransferTests
{
    private const double Mu = 1e14;
    private const int ParentId = 1;
    private static readonly BodyRecord Parent = new(ParentId, Mu, 5e9, ParentId: null);
    private static readonly BodyRecord[] Catalogue = [Parent];
    private static readonly Dictionary<int, Vec3> BodyPositions = new() { [ParentId] = Vec3.Zero };

    // Final orbit acceptance (docs brief: e < 1e-3 or relative radius error < 1e-3)
    private const double FinalEccentricityMax = 1e-3;
    private const double FinalRadiusRelTol = 1e-3;

    [Fact]
    public void Outward_and_inward_transfer_fixtures()
    {
        // Outward: r2 = 2 r1, both burns prograde, vis-viva and half-period transfer time.
        const double r1 = 1e7;
        const double r2 = 2e7;
        var h = HohmannTransfer.Plan(Mu, r1, r2);

        Assert.Equal(1.5 * r1, h.TransferSemiMajorAxis, precision: 6);
        Assert.True(h.DeltaV1Prograde > 0);
        Assert.True(h.DeltaV2Prograde > 0);

        // Vis-viva at peri (r1) and apo (r2) of transfer
        var vPeri = HohmannTransfer.VisViva(Mu, r1, h.TransferSemiMajorAxis);
        var vApo = HohmannTransfer.VisViva(Mu, r2, h.TransferSemiMajorAxis);
        var vC1 = System.Math.Sqrt(Mu / r1);
        var vC2 = System.Math.Sqrt(Mu / r2);
        Assert.Equal(vPeri - vC1, h.DeltaV1Prograde, precision: 9);
        Assert.Equal(vC2 - vApo, h.DeltaV2Prograde, precision: 9);

        // Transfer time = half period
        var expectedTt = System.Math.PI * System.Math.Sqrt(
            System.Math.Pow(h.TransferSemiMajorAxis, 3) / Mu);
        Assert.Equal(expectedTt, h.TransferTime, precision: 6);

        // Inward: first burn retrograde, the second too.
        const double inR1 = 2e7;
        const double inR2 = 1e7;
        var inward = HohmannTransfer.Plan(Mu, inR1, inR2);
        Assert.True(inward.DeltaV1Prograde < 0, $"Δv1 should be retrograde, got {inward.DeltaV1Prograde}");
        Assert.True(inward.DeltaV2Prograde < 0, $"Δv2 should be retrograde, got {inward.DeltaV2Prograde}");
        Assert.Equal(1.5e7, inward.TransferSemiMajorAxis, precision: 6);
    }

    [Fact]
    public void Rejects_bad_inputs_and_non_circular_vessel()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HohmannTransfer.Plan(Mu, 0, 1e7));
        Assert.Throws<ArgumentOutOfRangeException>(() => HohmannTransfer.Plan(Mu, 1e7, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HohmannTransfer.Plan(0, 1e7, 2e7));
        Assert.Throws<ArgumentOutOfRangeException>(() => HohmannTransfer.Plan(Mu, 1e7, 1e7));

        var el = new OrbitalElements(2e7, 0.1, 0, 0, 0, 0, 0, ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        Assert.Throws<InvalidOperationException>(() =>
            HohmannPlanner.Plan(vessel, Catalogue, 3e7));
    }

    [Fact]
    public void Execute_outward_and_inward_hohmann_nearly_circular_at_r2()
    {
        // Outward: node1 is planned and previewed without mutating the vessel, then executed to a near-circular r2.
        const double r1 = 2e7;
        const double r2 = 4e7;
        var el = new OrbitalElements(r1, 0, 0, 0, 0, 0, 0, ParentId);
        var vessel = new RailsVessel(ParentId, el, 0);
        var maxStep = TwoBody.Period(Mu, r1) / 40.0;

        var (n1, _, transfer) = HohmannPlanner.Plan(vessel, Catalogue, r2);
        Assert.Equal(0, n1.UniversalTime);
        Assert.True(transfer.DeltaV1Prograde > 0);

        // Preview node1 does not mutate
        var utBefore = vessel.UniversalTime;
        var aBefore = vessel.Elements.SemiMajorAxis;
        _ = RailsPropagator.PreviewManoeuvre(vessel, Catalogue, BodyPositions, n1, maxStep);
        Assert.Equal(utBefore, vessel.UniversalTime);
        Assert.Equal(aBefore, vessel.Elements.SemiMajorAxis);

        var final = HohmannPlanner.Execute(vessel, Catalogue, BodyPositions, r2, maxStep);

        Assert.True(final.Elements.Eccentricity < FinalEccentricityMax,
            $"final e={final.Elements.Eccentricity}");
        Assert.True(
            System.Math.Abs(final.Elements.SemiMajorAxis - r2) / r2 < FinalRadiusRelTol,
            $"final a={final.Elements.SemiMajorAxis}, expected ~{r2}");
        var r = final.RelativeState(Mu).Position.Magnitude;
        Assert.True(System.Math.Abs(r - r2) / r2 < FinalRadiusRelTol, $"final |r|={r}");

        // Inward: the same check from r1 = 4e7 down to r2 = 2e7.
        const double inR1 = 4e7;
        const double inR2 = 2e7;
        var inEl = new OrbitalElements(inR1, 0, 0, 0, 0, 0, 0, ParentId);
        var inVessel = new RailsVessel(ParentId, inEl, 0);
        var inMaxStep = TwoBody.Period(Mu, inR1) / 40.0;
        var inFinal = HohmannPlanner.Execute(inVessel, Catalogue, BodyPositions, inR2, inMaxStep);

        Assert.True(inFinal.Elements.Eccentricity < FinalEccentricityMax,
            $"final e={inFinal.Elements.Eccentricity}");
        Assert.True(
            System.Math.Abs(inFinal.Elements.SemiMajorAxis - inR2) / inR2 < FinalRadiusRelTol,
            $"final a={inFinal.Elements.SemiMajorAxis}, expected ~{inR2}");
    }
}
