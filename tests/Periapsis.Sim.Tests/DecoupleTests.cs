// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Headless;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

public class DecoupleTests
{
    const string TestBodies = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    [Fact]
    public void World_Decouple_single_vessel_no_prior_dock()
    {
        const double mu = 1e14;
        const double R = 6e6;
        var body = new BodyRecord(1, mu, 1e12, null, R);
        var bodies = new[] { body };
        var positions = new Dictionary<int, Vec3> { [1] = Vec3.Zero };
        var world = new SimWorld(bodies, positions, 0);

        var def = new ResourceDefinition("LF", 1.0);
        var inv = new ResourceInventory(100, new[] { new ResourceTank(def, 40, 40) });
        var el = new OrbitalElements(R + 200_000, 0, 0, 0, 0, 0, 0, 1);
        world.AddVessel(new RailsVessel(1, el, 0, "Primary"), inv);

        var m0 = inv.TotalMassKg;
        Assert.Single(world.Vessels);

        var result = world.Decouple(0, fractionMass: 0.5, separationDistance: 15);
        Assert.True(result.Success, result.Reason);
        Assert.Equal(2, world.Vessels.Count);
        Assert.Contains("debris", world.Vessels[1].Vessel.Name ?? "", StringComparison.Ordinal);

        var mA = world.Vessels[0].Inventory!.TotalMassKg;
        var mB = world.Vessels[1].Inventory!.TotalMassKg;
        Assert.Equal(m0, mA + mB, precision: 9);

        // Both have finite orbits
        Assert.True(world.Vessels[0].Vessel.Elements.SemiMajorAxis > 0);
        Assert.True(world.Vessels[1].Vessel.Elements.SemiMajorAxis > 0);
        Assert.True(double.IsFinite(world.Vessels[1].Vessel.RelativeState(mu).Position.Magnitude));
    }

    [Fact]
    public void Headless_decouple_at_without_dock()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            decoupleAt: 0,
            decoupleFraction: 0.4,
            decoupleSep: 20);

        Assert.Equal(1, session.VesselCount);
        Assert.False(session.DecoupleSucceeded);

        session.Step(1.0); // UT=1 ≥ 0 → decouple after first step
        Assert.True(session.DecoupleSucceeded);
        Assert.Equal(2, session.VesselCount);

        var metrics = session.SampleRelativeMetrics();
        Assert.NotNull(metrics);
        Assert.True(metrics!.Value.Distance >= 0);
        Assert.True(double.IsFinite(metrics.Value.Distance));
        Assert.Contains("range=", session.FormatLine());
        Assert.Contains("debris", session.World.Vessels[1].Vessel.Name ?? "", StringComparison.Ordinal);

        // A decouple fires once only: a second decouple time passing does not split again.
        var once = HeadlessSession.Create(bodiesConfigText: TestBodies, preferDemoCraft: true, decoupleAt: 1.0);
        once.Step(1.0);
        Assert.True(once.DecoupleSucceeded);
        Assert.Equal(2, once.VesselCount);
        once.Step(1.0);
        once.Step(1.0);
        Assert.Equal(2, once.VesselCount);
    }

    [Fact]
    public void Try_undock_without_dock_still_skips()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            tryUndock: true,
            undockAt: 0);
        session.Step(1.0);
        Assert.False(session.UndockSucceeded);
        Assert.Equal(1, session.VesselCount);
    }

    [Fact]
    public void Decouple_physics_throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            HeadlessSession.Create(
                bodiesConfigText: TestBodies,
                preferDemoCraft: true,
                physicsMode: true,
                burnSeconds: 0,
                enableHandoff: false,
                decoupleAt: 1));
    }

}
