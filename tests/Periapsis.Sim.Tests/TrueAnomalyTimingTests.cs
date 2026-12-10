// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Orbit;

namespace Periapsis.Sim.Tests;

public class TrueAnomalyTimingTests
{
    private const double Mu = 1e14;

    [Fact]
    public void Circular_time_between_anomalies_is_delta_nu_over_n()
    {
        const double a = 2e7;
        var el = new OrbitalElements(a, 0, 0, 0, 0, MeanAnomaly: 0, Epoch: 0, BodyRefId: 1);
        var n = TwoBody.MeanMotion(Mu, a);
        var nuTarget = System.Math.PI / 2;

        var dt = TrueAnomalyTiming.TimeToTrueAnomaly(el, Mu, nuTarget);
        Assert.Equal(nuTarget / n, dt, precision: 9);

        // Already at the target (periapsis, M = 0, nu = 0): no time to wait.
        var periapsis = new OrbitalElements(1.5e7, 0.1, 0, 0, 0, MeanAnomaly: 0, Epoch: 0, BodyRefId: 1);
        Assert.Equal(0, TrueAnomalyTiming.TimeToTrueAnomaly(periapsis, Mu, 0), precision: 12);
    }

    [Fact]
    public void Eccentric_periapsis_to_apoapsis_is_half_period()
    {
        const double a = 2e7;
        const double e = 0.2;
        // Start at periapsis: M = 0, ν = 0
        var el = new OrbitalElements(a, e, 0, 0, 0, MeanAnomaly: 0, Epoch: 0, BodyRefId: 1);
        var T = TwoBody.Period(Mu, a);
        var dt = TrueAnomalyTiming.TimeToTrueAnomaly(el, Mu, System.Math.PI);
        Assert.Equal(T / 2.0, dt, precision: 6);
    }

    [Fact]
    public void Propagate_by_delta_t_reaches_target_true_anomaly()
    {
        const double a = 2e7;
        const double e = 0.15;
        var el = new OrbitalElements(a, e, 0.1, 0.2, 0.3, MeanAnomaly: 0.4, Epoch: 100, BodyRefId: 1);
        var nuTarget = 2.0; // rad

        var dt = TrueAnomalyTiming.TimeToTrueAnomaly(el, Mu, nuTarget);
        Assert.True(dt >= 0);
        Assert.True(dt < TwoBody.Period(Mu, a));

        // Propagate: new mean anomaly at epoch+dt, rebuild elements at new epoch for true anomaly
        var n = TwoBody.MeanMotion(Mu, a);
        var twoPi = 2.0 * System.Math.PI;
        var M1 = el.MeanAnomaly + n * dt;
        M1 %= twoPi;
        if (M1 < 0) M1 += twoPi;
        var el1 = el with { MeanAnomaly = M1, Epoch = el.Epoch + dt };
        var nu1 = TrueAnomalyTiming.TrueAnomalyAtEpoch(el1);

        var dNu = nu1 - nuTarget;
        dNu = (dNu + System.Math.PI) % twoPi;
        if (dNu < 0) dNu += twoPi;
        dNu -= System.Math.PI;
        var err = System.Math.Abs(dNu);
        Assert.True(err < 1e-8, $"true anomaly error {err}; got {nu1}, target {nuTarget}");
    }
}

