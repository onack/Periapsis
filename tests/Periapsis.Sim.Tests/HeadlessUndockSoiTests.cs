// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Headless;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

public class HeadlessUndockSoiTests
{
    private const string InlineBodies = """
        BODY
        {
            id = 1
            name = Sun
            mu = 1.32712440018e20
            radius = 261600000
            soi = 1000000000000
            parent = 0
        }
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 1
            rotPeriod = 21600
        }
        BODY
        {
            id = 3
            name = Moon
            mu = 4.9048695e12
            radius = 200000
            soi = 1300000
            parent = 2
            semiMajorAxis = 6000000
        }
        """;

    [Fact]
    public void Dock_then_undock_restores_two_vessels()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: InlineBodies,
            preferDemoCraft: false,
            altitudeAboveSurface: 200_000,
            targetAlt: 200_000,
            targetPhaseDeg: 0,
            tryDock: true,
            dockDistance: 1000,
            tryUndock: true,
            undockAt: 2.0,
            undockFraction: 0.5,
            undockSep: 10.0);

        Assert.Equal(2, session.VesselCount);
        session.Step(1.0); // UT=1 → dock
        Assert.True(session.DockSucceeded);
        Assert.Equal(1, session.VesselCount);
        Assert.False(session.UndockSucceeded);

        session.Step(1.0); // UT=2 → undock
        Assert.True(session.UndockSucceeded);
        Assert.Equal(2, session.VesselCount);
        Assert.Contains("undock", session.World.Vessels[1].Vessel.Name ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Undock_without_prior_dock_skips_no_crash()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: InlineBodies,
            preferDemoCraft: false,
            tryUndock: true,
            undockAt: 0);
        Assert.Equal(1, session.VesselCount);
        session.Step(1.0);
        Assert.False(session.UndockSucceeded);
        Assert.Equal(1, session.VesselCount);
    }

    [Fact]
    public void Circular_leo_no_soi_body_change_and_format_line_includes_body_id()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: InlineBodies,
            preferDemoCraft: false,
            altitudeAboveSurface: 200_000);
        Assert.Equal(2, session.PrimaryBodyId);
        for (var i = 0; i < 10; i++)
        {
            session.Step(1.0);
            Assert.Equal(2, session.PrimaryBodyId);
        }
        Assert.Contains("body=2", session.FormatLine());
    }

    [Fact]
    public void Soi_transition_line_format()
    {
        var line = HeadlessSession.FormatSoiTransition(12.5, 2, 3);
        Assert.Equal("soi: UT=12.500 body=2 -> body=3", line);
    }

    [Fact]
    public void ReportSoi_detects_dominant_body_change()
    {
        // Multi-body world: re-select SOI when vessel is moved into moon domain.
        var cat = BodyCatalogueConfig.Parse(InlineBodies);
        var bodies = cat.ToList();
        var planet = cat[2];
        var moon = cat[3];
        var planetCentre = new Vec3(12e6, 0, 0);
        var moonCentre = planetCentre + new Vec3(5e6, 0, 0);
        var positions = new Dictionary<int, Vec3>
        {
            [1] = Vec3.Zero,
            [2] = planetCentre,
            [3] = moonCentre,
        };

        // Circular about planet first
        var rPlanet = (planet.EquatorialRadius ?? 600_000) + 200_000;
        var el2 = new OrbitalElements(rPlanet, 0, 0, 0, 0, 0, 0, BodyRefId: 2);
        // Absolute inertial state near moon centre (inside moon SOI, outside planet claim as deepest)
        var nearMoon = moonCentre + new Vec3(50_000, 0, 0);
        var id = SphereOfInfluence.SelectDominant(bodies, nearMoon, positions);
        Assert.Equal(3, id);

        var world = new SimWorld(bodies, positions, 0);
        world.AddVessel(new RailsVessel(2, el2, 0, "Probe"));
        var session = new HeadlessSession(
            world, planet.Mu, planet.EquatorialRadius ?? 600_000, bodies, positions, "test");
        Assert.Equal(2, session.PrimaryBodyId);

        // Replace with vessel already bound to moon (simulates SOI rebind after step)
        var el3 = new OrbitalElements(250_000, 0, 0, 0, 0, 0, 0, BodyRefId: 3);
        world.ReplaceVessel(0, new RailsVessel(3, el3, 1.0, "Probe"));
        world.SetUniversalTime(1.0);
        session.ReportSoiIfChanged();
        Assert.Equal(3, session.PrimaryBodyId);
    }

}
