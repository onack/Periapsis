// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;

namespace Periapsis.Sim.Tests;

public class HyperbolaTests
{
    private const double Mu = SyntheticBodies.MuEarthLike;

    [Fact]
    public void Round_trip_hyperbolic_flyby_state_elements_state()
    {
        // Clear hyperbolic flyby: periapsis ~ 7000 km class, e = 1.5, a < 0
        const double e = 1.5;
        const double rp = 7_000_000.0;
        var a = rp / (1.0 - e); // negative
        Assert.True(a < 0);

        var el = new OrbitalElements(
            SemiMajorAxis: a,
            Eccentricity: e,
            Inclination: 0.35,
            ArgumentOfPeriapsis: 0.4,
            LongitudeOfAscendingNode: 1.1,
            MeanAnomaly: 0.2, // past periapsis on outbound branch
            Epoch: 0,
            BodyRefId: 1);

        var state0 = TwoBody.StateAtEpoch(Mu, el);
        var recovered = TwoBody.ElementsFromState(Mu, state0, epoch: 0, bodyRefId: 1);
        var state1 = TwoBody.StateAtEpoch(Mu, recovered);

        AssertRelativeClose(state0.Position, state1.Position, 1e-8);
        AssertRelativeClose(state0.Velocity, state1.Velocity, 1e-8);
        Assert.True(recovered.SemiMajorAxis < 0);
        Assert.True(recovered.Eccentricity > 1.0);
        Assert.Equal(a, recovered.SemiMajorAxis, precision: 0); // metre-class
        Assert.Equal(e, recovered.Eccentricity, precision: 8);

        AssertRoundTripFromCartesianHyperbolicState();
    }

    [Fact]
    public void Excess_speed_and_energy_match_negative_sma()
    {
        const double e = 1.8;
        const double rp = 8_000_000.0;
        var a = rp / (1.0 - e);
        var el = new OrbitalElements(a, e, 0, 0, 0, 0, 0, 0);

        var vInf = TwoBody.ExcessSpeed(Mu, a);
        Assert.Equal(System.Math.Sqrt(-Mu / a), vInf, precision: 9);

        var energy = TwoBody.SpecificEnergy(Mu, a);
        Assert.True(energy > 0);
        Assert.Equal(-Mu / (2.0 * a), energy, precision: 6);

        // At large |M|, speed approaches v∞
        var far = TwoBody.PropagateOnRails(Mu, el, time: 50_000.0);
        var speed = far.Velocity.Magnitude;
        // Should be above circular-at-peri scale and near v∞ asymptotically (within ~30% for finite t)
        Assert.True(speed > vInf * 0.5, $"speed {speed} should be order of v∞ {vInf}");
        Assert.True(energy > 0);
    }

    [Fact]
    public void Propagation_outward_after_periapsis_on_escape_branch()
    {
        const double e = 1.4;
        const double rp = 6_500_000.0;
        var a = rp / (1.0 - e);
        // Start at periapsis (M = 0)
        var el = new OrbitalElements(a, e, 0.1, 0.2, 0.3, MeanAnomaly: 0, Epoch: 0, BodyRefId: 0);

        var peri = TwoBody.StateAtEpoch(Mu, el);
        Assert.Equal(TwoBody.PeriapsisRadius(a, e), peri.Position.Magnitude, precision: 3);

        var later = TwoBody.PropagateOnRails(Mu, el, time: 2_000.0);
        Assert.True(later.Position.Magnitude > peri.Position.Magnitude,
            $"radius should grow after periapsis: peri={peri.Position.Magnitude}, later={later.Position.Magnitude}");

        // Outbound: radial velocity positive
        var radialSpeed = Vec3.Dot(later.Velocity, later.Position.Normalized);
        Assert.True(radialSpeed > 0, $"expected outbound radial velocity, got {radialSpeed}");
    }

    private static void AssertRoundTripFromCartesianHyperbolicState()
    {
        // High speed flyby near 7000 km
        var r = new Vec3(7_000_000.0, 0, 0);
        var v = new Vec3(0, 15_000.0, 500.0); // well above circular
        var state0 = new StateVector(r, v);
        var energy = 0.5 * v.SqrMagnitude - Mu / r.Magnitude;
        Assert.True(energy > 0, $"fixture must be hyperbolic; energy={energy}");

        var el = TwoBody.ElementsFromState(Mu, state0, epoch: 10, bodyRefId: 3);
        Assert.True(el.SemiMajorAxis < 0);
        Assert.True(el.Eccentricity > 1);
        Assert.Equal(10, el.Epoch);
        Assert.Equal(3, el.BodyRefId);

        var state1 = TwoBody.StateFromElements(Mu, el, 10);
        AssertRelativeClose(state0.Position, state1.Position, 1e-8);
        AssertRelativeClose(state0.Velocity, state1.Velocity, 1e-8);
    }

    private static void AssertRelativeClose(Vec3 expected, Vec3 actual, double relTol)
    {
        var scale = System.Math.Max(expected.Magnitude, 1.0);
        var err = (actual - expected).Magnitude / scale;
        Assert.True(err <= relTol,
            $"relative error {err:E4} > {relTol:E4}; expected {expected}, actual {actual}");
    }
}
