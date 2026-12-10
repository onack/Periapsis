// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Headless;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

public class MultiBodyFreeFlightTests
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
    public void Demo_layout_planet_moon_geometry()
    {
        var cat = BodyCatalogueConfig.Parse(InlineBodies);
        var bodies = cat.ToList();
        var pos = BodyLayout.DemoLayout(bodies);

        Assert.True(pos.ContainsKey(1));
        Assert.True(pos.ContainsKey(2));
        Assert.True(pos.ContainsKey(3));
        Assert.Equal(Vec3.Zero, pos[1]);

        var planet = cat[2];
        var moon = cat[3];
        var d = (pos[3] - pos[2]).Magnitude;
        Assert.True(d < planet.SphereOfInfluenceRadius, "moon centre must be inside planet SOI");
        Assert.True(d > moon.SphereOfInfluenceRadius, "planet centre outside moon SOI");
    }

    [Fact]
    public void SelectDominant_near_moon_is_3_and_planet_leo_is_2()
    {
        var cat = BodyCatalogueConfig.Parse(InlineBodies);
        var bodies = cat.ToList();
        var pos = BodyLayout.DemoLayout(bodies);
        var nearMoon = pos[3] + new Vec3(50_000, 0, 0);
        Assert.Equal(3, SphereOfInfluence.SelectDominant(bodies, nearMoon, pos));
        var R = cat[2].EquatorialRadius!.Value;
        var leo = pos[2] + new Vec3(R + 200_000, 0, 0);
        Assert.Equal(2, SphereOfInfluence.SelectDominant(bodies, leo, pos));
    }

    [Fact]
    public void Headless_body_3_circular_spawn()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: InlineBodies,
            preferDemoCraft: false,
            bodyId: 3,
            altitudeAboveSurface: 50_000);
        Assert.Equal(3, session.PrimaryBodyId);
        Assert.Equal(3, session.World.Bodies.Count); // full hierarchy
        var a = session.CurrentElements!.Value.SemiMajorAxis;
        Assert.Equal(200_000 + 50_000, a, precision: 1);
        Assert.Contains("body=3", session.FormatLine());
    }

    [Fact]
    public void Headless_body_2_leo_no_soi_flip_short_coast()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: InlineBodies,
            preferDemoCraft: false,
            bodyId: 2,
            altitudeAboveSurface: 200_000);
        Assert.Equal(2, session.PrimaryBodyId);
        for (var i = 0; i < 20; i++)
            session.Step(1.0);
        Assert.Equal(2, session.PrimaryBodyId);
    }

    [Fact]
    public void Near_body_3_changes_dominant_from_2()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: InlineBodies,
            preferDemoCraft: false,
            bodyId: 2,
            altitudeAboveSurface: 200_000);
        Assert.Equal(2, session.PrimaryBodyId);

        session.PlaceNearBody(3, altitudeAboveSurface: 50_000);
        Assert.Equal(3, session.PrimaryBodyId);
        Assert.Equal(250_000, session.CurrentElements!.Value.SemiMajorAxis, precision: 1);
        Assert.Contains("body=3", session.FormatLine());

        // The same placement made at creation time, through the create flag.
        var created = HeadlessSession.Create(
            bodiesConfigText: InlineBodies,
            preferDemoCraft: false,
            bodyId: 2,
            altitudeAboveSurface: 200_000,
            nearBodyId: 3);
        Assert.Equal(3, created.PrimaryBodyId);
    }
}
