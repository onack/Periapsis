// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 739: the closest approach of two nearly identical orbits is still found (the samples hold no strict minimum there).</summary>
public sealed class Plan739Tests
{
    private const double Sma = 700_000.0;

    private static IReadOnlyList<Periapsis.Sim.Bodies.BodyRecord> Bodies() => TestCraftHelper.CreateSession(spawnOnPad: false).World.Bodies;

    [Theory]
    [InlineData(0.0)]
    [InlineData(1e-4)]
    public void A_target_in_the_same_orbit_with_a_small_phase_offset_has_an_approach(double sma_difference_fraction)
    {
        var bodies = Bodies();
        var id = 2;
        const double phase = 0.01; // radians of mean anomaly ahead
        var self = new RailsVessel(id, new OrbitalElements(Sma, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, id), 0.0, "A");
        var other = new RailsVessel(id, new OrbitalElements(Sma * (1.0 + sma_difference_fraction), 0.0, 0.0, 0.0, 0.0, phase, 0.0, id), 0.0, "B");
        var found = TargetApproach.Find(bodies, self, 0.0, other);
        Assert.NotEmpty(found);
        Assert.InRange(found[0].DistanceMetres, 0.0, Sma * phase * 1.5);
    }

    [Theory]
    [InlineData(0.3, 0.0)]
    [InlineData(-1.0, 4.0)]
    public void The_owner_orbits_150_to_160_km_each_have_an_approach(double targetPhase, double targetPeriapsisArgument)
    {
        var bodies = Bodies();
        var radius = bodies.First(b => b.Id == 2).EquatorialRadius ?? 600_000.0;
        // Player Ap 156 / Pe 152 km, target Pe 152 / Ap 160 km (the owner's case).
        var self = Elements(radius, 152_000, 156_000, 0.0, 0.0);
        var other = Elements(radius, 152_000, 160_000, targetPeriapsisArgument, targetPhase);
        var found = TargetApproach.Find(bodies, new RailsVessel(2, self, 0.0, "A"), 0.0, new RailsVessel(2, other, 0.0, "B"));
        Assert.NotEmpty(found);
        Assert.All(found, a => Assert.True(a.DistanceMetres < 2.0 * (radius + 160_000)));
    }

    private static OrbitalElements Elements(double radius, double peAlt, double apAlt, double argument, double meanAnomaly)
    {
        var rp = radius + peAlt;
        var ra = radius + apAlt;
        return new OrbitalElements((ra + rp) / 2.0, (ra - rp) / (ra + rp), 0.0, argument, 0.0, meanAnomaly, 0.0, 2);
    }
}
