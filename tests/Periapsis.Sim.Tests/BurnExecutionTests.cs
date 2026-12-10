// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for the burn execution direction tracker (plan 035, Block 2).
/// BurnExecution now only owns the inertial burn direction. Remaining Δv is tracked by
/// scalar accumulation in the session (the same mechanism the node planner uses).
/// </summary>
public class BurnExecutionTests
{
    private static readonly Vec3 Position = new(7e6, 0, 0);
    private static readonly Vec3 Velocity = new(0, 7500, 0);

    private static OrbitalBasis MakeBasis() => OrbitalBasis.FromState(Position, Velocity);

    /// <summary>
    /// Begin captures the inertial burn direction from the node's local-frame components.
    /// A pure-prograde burn should produce a direction equal to the orbital prograde axis.
    /// </summary>
    [Fact]
    public void Begin_captures_pure_prograde_normal_and_mixed_directions()
    {
        // Pure prograde: the orbital prograde axis.
        var basis = MakeBasis();
        var prograde = new BurnExecution();
        prograde.Begin(new ManoeuvreNode(100, DeltaVPrograde: 500, DeltaVNormal: 0, DeltaVRadial: 0), basis);
        Assert.True(prograde.IsActive);
        AssertEqual(basis.Prograde, prograde.BurnDirection, 1e-12);

        // Pure normal: the orbital normal axis (merged from Begin_captures_pure_normal_direction).
        var normal = new BurnExecution();
        normal.Begin(new ManoeuvreNode(100, DeltaVPrograde: 0, DeltaVNormal: 200, DeltaVRadial: 0), basis);
        Assert.True(normal.IsActive);
        AssertEqual(basis.Normal, normal.BurnDirection, 1e-12);

        // Mixed: the blended direction (merged from Begin_captures_mixed_burn_direction).
        var mixed = new BurnExecution();
        mixed.Begin(new ManoeuvreNode(100, DeltaVPrograde: 300, DeltaVNormal: 400, DeltaVRadial: 0), basis);
        var expected = (basis.Prograde * 300 + basis.Normal * 400).Normalized;
        AssertEqual(expected, mixed.BurnDirection, 1e-12);
    }

    [Fact]
    public void End_clears_active_and_keeps_the_direction_for_the_post_burn_reference()
    {
        var basis = MakeBasis();
        var node = new ManoeuvreNode(100, DeltaVPrograde: 500, DeltaVNormal: 0, DeltaVRadial: 0);

        var exec = new BurnExecution();
        exec.Begin(node, basis);
        Assert.True(exec.IsActive);
        var dir = exec.BurnDirection;

        exec.End();
        Assert.False(exec.IsActive);
        // Direction is preserved after End (for post-burn reference). Merged from Direction_preserved_after_end.
        AssertEqual(dir, exec.BurnDirection, 1e-15);

        // Zero-Δv node produces a zero direction vector (merged from Zero_dv_produces_zero_direction).
        var zeroExec = new BurnExecution();
        zeroExec.Begin(new ManoeuvreNode(100, DeltaVPrograde: 0, DeltaVNormal: 0, DeltaVRadial: 0), basis);
        Assert.True(zeroExec.BurnDirection.SqrMagnitude < 1e-18);

        // Removal threshold constant is 0.1 m/s (plan 1340; merged from Removal_threshold_is_a_tenth_of_a_ms).
        Assert.Equal(0.1, BurnExecution.RemovalThresholdMetresPerSecond);
    }

    private static void AssertEqual(Vec3 expected, Vec3 actual, double tolerance)
    {
        Assert.True(System.Math.Abs(expected.X - actual.X) < tolerance,
            $"X: expected {expected.X}, got {actual.X}");
        Assert.True(System.Math.Abs(expected.Y - actual.Y) < tolerance,
            $"Y: expected {expected.Y}, got {actual.Y}");
        Assert.True(System.Math.Abs(expected.Z - actual.Z) < tolerance,
            $"Z: expected {expected.Z}, got {actual.Z}");
    }
}
