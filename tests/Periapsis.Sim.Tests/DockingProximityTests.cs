// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class DockingProximityTests
{
    // Inclusive thresholds: distance ≤ maxD and relSpeed ≤ maxV
    private const double MaxD = 10.0;
    private const double MaxV = 1.0;

    [Fact]
    public void Close_low_speed_can_dock()
    {
        var r = DockingProximity.Evaluate(
            Vec3.Zero, new Vec3(0.1, 0, 0),
            new Vec3(5, 0, 0), new Vec3(0.2, 0, 0),
            MaxD, MaxV);
        Assert.True(r.WithinDistance);
        Assert.True(r.WithinSpeed);
        Assert.True(r.CanDock);
        Assert.Equal(5, r.Distance, precision: 12);
        Assert.Equal(0.1, r.RelSpeed, precision: 12);
    }

    [Fact]
    public void Close_high_speed_cannot_dock()
    {
        var r = DockingProximity.Evaluate(
            Vec3.Zero, Vec3.Zero,
            new Vec3(2, 0, 0), new Vec3(5, 0, 0),
            MaxD, MaxV);
        Assert.True(r.WithinDistance);
        Assert.False(r.WithinSpeed);
        Assert.False(r.CanDock);
        Assert.Equal(5, r.RelSpeed, precision: 12);
    }

    [Fact]
    public void Threshold_edges_inclusive()
    {
        // Exactly at max distance and max rel speed → CanDock
        var r = DockingProximity.Evaluate(
            Vec3.Zero, Vec3.Zero,
            new Vec3(MaxD, 0, 0), new Vec3(MaxV, 0, 0),
            MaxD, MaxV);
        Assert.True(r.WithinDistance);
        Assert.True(r.WithinSpeed);
        Assert.True(r.CanDock);

        // Just over distance
        var r2 = DockingProximity.Evaluate(
            Vec3.Zero, Vec3.Zero,
            new Vec3(MaxD + 1e-9, 0, 0), Vec3.Zero,
            MaxD, MaxV);
        Assert.False(r2.WithinDistance);
        Assert.False(r2.CanDock);

        // Far apart cannot dock, though the speed is fine.
        var far = DockingProximity.Evaluate(
            Vec3.Zero, Vec3.Zero,
            new Vec3(100, 0, 0), Vec3.Zero,
            MaxD, MaxV);
        Assert.False(far.WithinDistance);
        Assert.True(far.WithinSpeed);
        Assert.False(far.CanDock);
        Assert.Equal(100, far.Distance, precision: 12);
    }

    [Fact]
    public void Rails_vessels_same_body()
    {
        const double mu = 1e14;
        const double a = 7e6;
        var el1 = new OrbitalElements(a, 0, 0, 0, 0, 0, 0, 1);
        var el2 = new OrbitalElements(a, 0, 0, 0, 0, 0.001, 0, 1); // slight mean anomaly offset
        var v1 = new RailsVessel(1, el1, 0);
        var v2 = new RailsVessel(1, el2, 0);
        var r = DockingProximity.Evaluate(v1, v2, mu, maxDistance: 1e5, maxRelSpeed: 100);
        Assert.True(r.Distance > 0);
        Assert.True(r.RelSpeed >= 0);
    }
}
