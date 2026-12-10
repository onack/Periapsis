// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for the rocket-equation burn duration estimate (plan 035, Block 1).
/// Each test asserts a hand-computed figure, not a restatement of the formula.
/// </summary>
public class BurnEstimateTests
{
    private static readonly ResourceDefinition KeroseneDef = new("Kerosene", DensityKgPerUnit: 5.0);

    private static SimpleThruster MakeThruster(double isp, double mdot) =>
        new("Kerosene", isp, mdot);

    private static ResourceInventory MakeInventory(double dryMass, double propellantKg)
    {
        var units = propellantKg / KeroseneDef.DensityKgPerUnit;
        var tank = new ResourceTank(KeroseneDef, units, units);
        return new ResourceInventory(dryMass, new[] { tank });
    }

    /// <summary>
    /// Duration against a hand-computable case.
    /// Isp=200, ṁ=10, m₀=1000, Δv=100 → vₑ=1961.33, t = (1000/10)(1−e^(−100/1961.33)) ≈ 4.971 s.
    /// Asserts the known figure, not a restatement of the formula.
    /// </summary>
    [Fact]
    public void Duration_matches_hand_computed_value()
    {
        var thruster = MakeThruster(200, 10);
        var inventory = MakeInventory(dryMass: 900, propellantKg: 100);
        // m₀ = 900 + 100 = 1000 kg

        var result = BurnEstimate.Compute(thruster, inventory, deltaVMagnitude: 100);

        // Hand-computed: vₑ = 200 × 9.80665 = 1961.33
        // exp(−100/1961.33) = exp(−0.05098) = 0.95030
        // t = (1000/10) × (1 − 0.95030) = 100 × 0.04970 = 4.970
        Assert.InRange(result.DurationSeconds, 4.96, 4.98);

        // Thrust consistency, merged from Thrust_force_equals_ve_times_mdot: F = vₑ · ṁ for the thruster.
        var other = MakeThruster(isp: 300, mdot: 5);
        var ve = 300 * SimpleThruster.StandardGravity;
        Assert.True(System.Math.Abs(other.ThrustForceNewtons - ve * 5) < 1e-6);

        // Burn start is centred on the node: t_start = t_node − t/2 (merged from Burn_start_is_centred_on_node).
        Assert.Equal(990.0, BurnEstimate.BurnStartUniversalTime(1000.0, 20.0));
    }

    /// <summary>
    /// Small-Δv limit: for Δv ≪ vₑ, duration → m₀ · Δv / F (impulsive approximation).
    /// With vₑ = 98066.5 (Isp=10000), Δv=1 is tiny compared to vₑ.
    /// t_approx = 1000 × 1 / (10000 × 9.80665 × 1) = 0.10197 s.
    /// </summary>
    [Fact]
    public void Small_dv_limit_approaches_impulsive_approximation()
    {
        var thruster = MakeThruster(isp: 10000, mdot: 1);
        var inventory = MakeInventory(dryMass: 900, propellantKg: 100);

        var result = BurnEstimate.Compute(thruster, inventory, deltaVMagnitude: 1);

        var ve = 10000 * SimpleThruster.StandardGravity;
        var thrust = ve * 1;
        var tApprox = 1000.0 * 1.0 / thrust;

        // Within 1% for this small ratio (Δv/vₑ ≈ 0.00001).
        Assert.InRange(result.DurationSeconds, tApprox * 0.99, tApprox * 1.01);
    }

    /// <summary>
    /// Stage capacity: Δv_max = vₑ · ln(m₀/m_dry) on a hand-computed case.
    /// Isp=200, ṁ=10, m₀=1000, m_prop=500 → m_dry=500, ln(2)=0.6931.
    /// Δv_max = 1961.33 × 0.6931 = 1359.2 m/s.
    /// </summary>
    [Fact]
    public void Stage_capacity_matches_hand_computed_value()
    {
        var thruster = MakeThruster(200, 10);
        var inventory = MakeInventory(dryMass: 500, propellantKg: 500);

        var result = BurnEstimate.Compute(thruster, inventory, deltaVMagnitude: 100);

        // Δv_max = 1961.33 × ln(2) ≈ 1359.2
        Assert.InRange(result.StageDeltaVCapacity, 1358, 1360);

        // Staging-required flag, merged from Staging_required_when_dv_exceeds_capacity (capacity ≈ 1359 m/s):
        // set exactly when Δv exceeds capacity.
        var under = BurnEstimate.Compute(thruster, inventory, deltaVMagnitude: 1000);
        Assert.False(under.StagingRequired);
        var over = BurnEstimate.Compute(thruster, inventory, deltaVMagnitude: 2000);
        Assert.True(over.StagingRequired);

        // Zero Δv returns zero duration with no staging flag (merged from Zero_dv_returns_zero_duration).
        var zero = BurnEstimate.Compute(thruster, inventory, deltaVMagnitude: 0);
        Assert.Equal(0, zero.DurationSeconds);
        Assert.False(zero.StagingRequired);
    }
}
