// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Headless;
using Periapsis.Sim.Orbit;

namespace Periapsis.Sim.Tests;

public class HeadlessImpulsiveDvTests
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
    public void Dv_prograde_increases_semi_major_axis()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            physicsMode: false,
            dvPrograde: 50,
            dvAt: 0);

        var a0 = session.CurrentElements!.Value.SemiMajorAxis;
        Assert.False(session.ImpulsiveDvApplied);

        session.TryApplyImpulsiveDvIfDue();
        Assert.True(session.ImpulsiveDvApplied);

        var a1 = session.CurrentElements!.Value.SemiMajorAxis;
        Assert.True(a1 > a0, $"Expected SMA increase: {a0} → {a1}");
        Assert.True(session.CurrentElements.Value.Eccentricity > 0);

        // A second burn at 80 m/s from the start: further rails steps keep its ellipse and stay on rails.
        var burned = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            dvPrograde: 80,
            dvAt: 0);
        burned.TryApplyImpulsiveDvIfDue();
        var burnedA = burned.CurrentElements!.Value.SemiMajorAxis;
        burned.Step(1.0);
        burned.Step(1.0);
        Assert.Equal(burnedA, burned.CurrentElements!.Value.SemiMajorAxis, precision: 3);
        Assert.Contains("mode=Rails", burned.FormatLine());
    }

    [Fact]
    public void Dv_at_defers_until_threshold()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            physicsMode: false,
            dvPrograde: 40,
            dvAt: 3.0);

        var a0 = session.CurrentElements!.Value.SemiMajorAxis;
        session.TryApplyImpulsiveDvIfDue();
        Assert.False(session.ImpulsiveDvApplied);
        Assert.Equal(a0, session.CurrentElements!.Value.SemiMajorAxis, precision: 9);

        session.Step(1.0); // UT=1
        session.Step(1.0); // UT=2
        Assert.False(session.ImpulsiveDvApplied);

        session.Step(1.0); // UT=3 → apply after step
        Assert.True(session.ImpulsiveDvApplied);
        Assert.True(session.CurrentElements!.Value.SemiMajorAxis > a0);
    }

    [Fact]
    public void Zero_dv_does_not_change_elements()
    {
        var session = HeadlessSession.Create(bodiesConfigText: TestBodies, preferDemoCraft: true, physicsMode: false);
        var a0 = session.CurrentElements!.Value.SemiMajorAxis;
        var e0 = session.CurrentElements.Value.Eccentricity;

        session.TryApplyImpulsiveDvIfDue();
        Assert.False(session.ImpulsiveDvApplied);
        Assert.Equal(a0, session.CurrentElements!.Value.SemiMajorAxis, precision: 12);
        Assert.Equal(e0, session.CurrentElements.Value.Eccentricity, precision: 12);

        session.Step(5.0);
        Assert.Equal(a0, session.CurrentElements!.Value.SemiMajorAxis, precision: 6);
        Assert.Equal(OrbitSituation.BoundEllipse, OrbitSituationClassifier.Classify(session.CurrentElements.Value));
    }

    [Fact]
    public void Physics_plus_dv_throws_on_create()
    {
        Assert.Throws<InvalidOperationException>(() =>
            HeadlessSession.Create(
                bodiesConfigText: TestBodies,
                preferDemoCraft: true,
                physicsMode: true,
                burnSeconds: 0,
                dvPrograde: 10));
    }

}
