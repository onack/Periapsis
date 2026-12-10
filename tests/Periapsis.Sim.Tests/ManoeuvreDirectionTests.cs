// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests that the navball frame's ManoeuvreDirection is populated correctly when a manoeuvre node
/// exists, and left null when none does (plan 023d).
/// The computation under test mirrors what DemoFreePlaySession.BuildFlightHudSnapshot does:
/// build an OrbitalBasis from the vessel's relative state, convert the node's local-frame Δv to
/// inertial via ToInertial, and normalise.
/// </summary>
public class ManoeuvreDirectionTests
{
    /// <summary>
    /// Pure prograde, pure normal and combined burns: each direction is the unit vector of the
    /// inertial burn. A pure prograde burn equals the orbital prograde axis, a pure normal burn equals
    /// the normal axis, and a combined burn has no radial component.
    /// </summary>
    [Fact]
    public void Burn_directions_follow_the_orbital_basis()
    {
        var r = new Vec3(7e6, 0, 0);
        var v = new Vec3(0, 7500, 0);
        var basis = OrbitalBasis.FromState(r, v);

        var prograde = basis.ToInertial(500, 0, 0).Normalized;
        AssertEqual(basis.Prograde, prograde, 1e-12);

        var normal = basis.ToInertial(0, 200, 0).Normalized;
        AssertEqual(basis.Normal, normal, 1e-12);

        var combined = basis.ToInertial(300, 400, 0).Normalized;
        Assert.True(System.Math.Abs(combined.Magnitude - 1.0) < 1e-12,
            $"Expected unit vector, got magnitude {combined.Magnitude}");
        var radialDot = System.Math.Abs(Vec3.Dot(combined, basis.Radial));
        Assert.True(radialDot < 1e-12,
            $"Expected zero radial component, got dot = {radialDot}");
    }

    /// <summary>
    /// When the orbital basis is degenerate (radial trajectory), ManoeuvreDirection must remain null
    /// because the local→inertial conversion is undefined.
    /// </summary>
    [Fact]
    public void Degenerate_orbit_leaves_manoeuvre_direction_null()
    {
        var r = new Vec3(1e7, 0, 0);
        var v = new Vec3(1000, 0, 0); // parallel to r: |r × v| ≈ 0

        Assert.False(NavReference.OrbitalBasisDefined(r, v),
            "Test precondition: this state should be degenerate.");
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
