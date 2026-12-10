// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;

namespace Periapsis.Sim.Tests;

public class TwoBodyTests
{
    private const double Mu = SyntheticBodies.MuEarthLike;

    [Fact]
    public void Circular_orbit_constant_radius_and_period()
    {
        const double a = 7_000_000.0; // m
        var el = new OrbitalElements(
            SemiMajorAxis: a,
            Eccentricity: 0,
            Inclination: 0,
            ArgumentOfPeriapsis: 0,
            LongitudeOfAscendingNode: 0,
            MeanAnomaly: 0,
            Epoch: 0,
            BodyRefId: 0);

        var T = TwoBody.Period(Mu, a);
        Assert.Equal(2 * System.Math.PI * System.Math.Sqrt(a * a * a / Mu), T, precision: 6);

        // Sample over one period: radius stays a
        for (var k = 0; k <= 8; k++)
        {
            var t = T * k / 8.0;
            var state = TwoBody.PropagateOnRails(Mu, el, t);
            Assert.Equal(a, state.Position.Magnitude, precision: 6);
        }

        // Full period returns to start position (circular equatorial)
        var s0 = TwoBody.StateAtEpoch(Mu, el);
        var sT = TwoBody.PropagateOnRails(Mu, el, T);
        AssertRelativeClose(s0.Position, sT.Position, 1e-9);
        AssertRelativeClose(s0.Velocity, sT.Velocity, 1e-9);
    }

    [Fact]
    public void Ellipse_periapsis_and_apoapsis_radii()
    {
        const double a = 10_000_000.0;
        const double e = 0.2;
        var el = new OrbitalElements(a, e, 0.3, 0.5, 1.0, 0, 0, 0);

        // M = 0 → periapsis
        var peri = TwoBody.StateAtEpoch(Mu, el);
        Assert.Equal(TwoBody.PeriapsisRadius(a, e), peri.Position.Magnitude, precision: 6);

        // M = π → apoapsis
        var apoEl = el with { MeanAnomaly = System.Math.PI };
        var apo = TwoBody.StateAtEpoch(Mu, apoEl);
        Assert.Equal(TwoBody.ApoapsisRadius(a, e), apo.Position.Magnitude, precision: 6);

        // A circular orbit: the true-anomaly sample at nu = 0 is the element state at epoch 0.
        const double bigA = 13_599_840_256.0;
        var big = new OrbitalElements(bigA, 0, 0, 0, 0, 0, 0, 1);
        AssertRelativeClose(TwoBody.StateFromElements(Mu, big, 0).Position, TwoBody.StateFromTrueAnomaly(Mu, big, 0).Position, 1e-9);
    }

    [Fact]
    public void Round_trip_state_elements_state_gentle_ellipse()
    {
        // Inclined, eccentric, non-degenerate
        var el = new OrbitalElements(
            SemiMajorAxis: 8_000_000.0,
            Eccentricity: 0.15,
            Inclination: 0.4,
            ArgumentOfPeriapsis: 0.7,
            LongitudeOfAscendingNode: 1.2,
            MeanAnomaly: 0.9,
            Epoch: 0,
            BodyRefId: 1);

        var state0 = TwoBody.StateAtEpoch(Mu, el);
        var recovered = TwoBody.ElementsFromState(Mu, state0, epoch: 0, bodyRefId: 1);
        var state1 = TwoBody.StateAtEpoch(Mu, recovered);

        AssertRelativeClose(state0.Position, state1.Position, 1e-9);
        AssertRelativeClose(state0.Velocity, state1.Velocity, 1e-9);

        Assert.Equal(el.SemiMajorAxis, recovered.SemiMajorAxis, precision: 3);
        Assert.Equal(el.Eccentricity, recovered.Eccentricity, precision: 9);
        Assert.Equal(el.Inclination, recovered.Inclination, precision: 9);
    }

    [Fact]
    public void Round_trip_from_arbitrary_cartesian_state()
    {
        var r = new Vec3(7_000_000.0, 1_000_000.0, 500_000.0);
        // Velocity roughly horizontal for a bound orbit
        var v = new Vec3(-500.0, 7_200.0, 200.0);
        var state0 = new StateVector(r, v);

        // Ensure bound
        var energy = 0.5 * v.SqrMagnitude - Mu / r.Magnitude;
        Assert.True(energy < 0, $"test fixture must be elliptical; energy={energy}");

        var el = TwoBody.ElementsFromState(Mu, state0, epoch: 42, bodyRefId: 2);
        Assert.Equal(42, el.Epoch);
        Assert.Equal(2, el.BodyRefId);
        Assert.True(el.Eccentricity >= 0 && el.Eccentricity < 1);

        var state1 = TwoBody.StateFromElements(Mu, el, 42);
        AssertRelativeClose(state0.Position, state1.Position, 1e-9);
        AssertRelativeClose(state0.Velocity, state1.Velocity, 1e-9);
    }

    [Fact]
    public void Near_circular_freezes_aop_and_near_equatorial_freezes_lan()
    {
        const double a = 7_500_000.0;
        var circular = new OrbitalElements(a, 1e-14, 0.5, 0, 0.8, 0.3, 0, 0);
        var state = TwoBody.StateAtEpoch(Mu, circular);
        var recovered = TwoBody.ElementsFromState(Mu, state);
        Assert.True(recovered.Eccentricity < 1e-8);
        // Conventional freeze: ω ≈ 0 when circular
        Assert.Equal(0, recovered.ArgumentOfPeriapsis, precision: 6);
        AssertRelativeClose(state.Position, TwoBody.StateAtEpoch(Mu, recovered).Position, 1e-8);

        var equatorial = new OrbitalElements(a, 0.1, 1e-14, 0.6, 0, 0.2, 0, 0);
        var eqState = TwoBody.StateAtEpoch(Mu, equatorial);
        var eqRecovered = TwoBody.ElementsFromState(Mu, eqState);
        Assert.True(eqRecovered.Inclination < 1e-8);
        Assert.Equal(0, eqRecovered.LongitudeOfAscendingNode, precision: 6);
        AssertRelativeClose(eqState.Position, TwoBody.StateAtEpoch(Mu, eqRecovered).Position, 1e-8);
    }

    [Fact]
    public void Propagation_matches_mean_motion_over_quarter_period()
    {
        const double a = 9_000_000.0;
        const double e = 0.05;
        var el = new OrbitalElements(a, e, 0.2, 0.1, 0.3, 0, 0, 0);
        var T = TwoBody.Period(Mu, a);
        var atQuarter = TwoBody.PropagateOnRails(Mu, el, T / 4.0);

        // Mean anomaly advanced by π/2
        var advanced = el with { MeanAnomaly = System.Math.PI / 2.0 };
        var expected = TwoBody.StateAtEpoch(Mu, advanced);
        AssertRelativeClose(expected.Position, atQuarter.Position, 1e-9);
        AssertRelativeClose(expected.Velocity, atQuarter.Velocity, 1e-9);
    }

    [Fact]
    public void Home_body_year_polyline_sagitta_is_below_a_body_radius_at_2048_samples()
    {
        // 128 equal-time samples on a ≈ 13.6e9 m leave a ~4100 km chord
        // (several home-body diameters). 2048 must sit well inside R = 600 km.
        const double a = 13_599_840_256.0;
        const double muSun = 1.1723328e18;
        var el = new OrbitalElements(a, 0, 0, 0, 0, 0, 0, 1);
        const int n = 2048;
        var p0 = TwoBody.StateFromTrueAnomaly(muSun, el, 0).Position;
        var p1 = TwoBody.StateFromTrueAnomaly(muSun, el, 2 * System.Math.PI / n).Position;
        var midNu = System.Math.PI / n;
        var onEllipse = TwoBody.StateFromTrueAnomaly(muSun, el, midNu).Position;
        var midChord = (p0 + p1) * 0.5;
        var sagitta = (onEllipse - midChord).Magnitude;
        Assert.True(sagitta < 80_000, $"sagitta {sagitta} m should be << 600 km");
    }

    private static void AssertRelativeClose(Vec3 expected, Vec3 actual, double relTol)
    {
        var scale = System.Math.Max(expected.Magnitude, 1.0);
        var err = (actual - expected).Magnitude / scale;
        Assert.True(err <= relTol,
            $"relative error {err:E4} > {relTol:E4}; expected {expected}, actual {actual}");
    }
}
