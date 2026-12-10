// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 870: the Transfer tool's Target row. A vessel target is planned to as an orbit (departure burn only), a body target as before; refusals say why.</summary>
public class HohmannPlannerTargetTests
{
    private const int PlanetAId = 20;
    private const int MoonAlphaId = 30;
    private const int MoonBetaId = 31;
    private const double PlanetMu = 1e12;

    private static string Bodies => MultiBody.Text;

    private static DemoFreePlaySession Session() =>
        TestCraftHelper.CreateSession(bodyId: PlanetAId, altitudeAboveSurface: 200_000, bodiesConfigText: Bodies, spawnOnPad: false);

    private static int AddTargetVessel(DemoFreePlaySession s, double semiMajorAxis, int bodyId = PlanetAId, double eccentricity = 0.0, double phase = 1.0)
    {
        var own = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel;
        var elements = own.Elements with { SemiMajorAxis = semiMajorAxis, Eccentricity = eccentricity, MeanAnomaly = phase, BodyRefId = bodyId };
        s.World.AddVessel(new RailsVessel(bodyId, elements, s.UniversalTime, name: "Station"), null, new[] { "demo_sentinel" });
        var index = s.World.Vessels.Count - 1;
        Assert.Null(s.SetTarget(index));
        return index;
    }

    [Fact]
    public void Vessel_in_a_higher_orbit_gets_the_hohmann_departure_burn()
    {
        var s = Session();
        var own = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Elements;
        AddTargetVessel(s, 1_500_000);
        var before = s.ManoeuvrePlan.Count;
        Assert.Null(s.GetTransferTargetStatus().Refusal);

        var ok = s.TryPlanToTarget(out var why, out var wait, out var dv);

        Assert.True(ok, why);
        Assert.Equal(before + 1, s.ManoeuvrePlan.Count);
        var r1 = own.SemiMajorAxis;
        var expected = System.Math.Sqrt(PlanetMu / r1) * (System.Math.Sqrt(2.0 * 1_500_000 / (r1 + 1_500_000)) - 1.0);
        Assert.InRange(dv, expected * 0.99, expected * 1.01);
        Assert.True(s.ManoeuvrePlan.SelectedNode!.Value.DeltaVPrograde > 0);
        Assert.True(wait >= HohmannPlanner.MinimumDepartureLeadSeconds - 1e-6);
        Assert.NotNull(s.PlannedTransferDepartureUt);
        Assert.Equal(HohmannPlanner.NoTargetBody, s.LastHohmannPlan!.Value.TargetBodyId);
    }

    [Fact]
    public void Vessel_in_a_lower_orbit_gets_a_retrograde_burn()
    {
        var s = Session();
        AddTargetVessel(s, 700_000);

        var ok = s.TryPlanToTarget(out var why, out _, out var dv);

        Assert.True(ok, why);
        Assert.True(dv > 0);
        Assert.True(s.ManoeuvrePlan.SelectedNode!.Value.DeltaVPrograde < 0);
    }

    [Fact]
    public void Refusals_other_body_open_orbit_and_own_orbit_name_their_reason()
    {
        var s = Session();
        AddTargetVessel(s, 300_000, bodyId: MoonAlphaId);

        var status = s.GetTransferTargetStatus();

        Assert.NotNull(status.Refusal);
        Assert.Contains("MoonAlpha", status.Refusal);
        Assert.False(s.TryPlanToTarget(out var why, out _, out _));
        Assert.Equal(status.Refusal, why);

        // An open-orbit vessel is refused.
        var open = Session();
        AddTargetVessel(open, -2_000_000, eccentricity: 1.5);
        Assert.NotNull(open.GetTransferTargetStatus().Refusal);

        // A vessel in the craft's own orbit is refused, with no node added.
        var own = Session();
        var ownElements = own.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Elements;
        AddTargetVessel(own, ownElements.SemiMajorAxis);
        Assert.False(own.TryPlanToTarget(out var ownWhy, out _, out _));
        Assert.False(string.IsNullOrEmpty(ownWhy));
        Assert.Equal(0, own.ManoeuvrePlan.Count);
    }

    [Fact]
    public void No_target_and_the_craft_s_own_body_report_their_reasons()
    {
        var s = Session();
        Assert.Equal("No target set", s.GetTransferTargetStatus().Refusal);
        Assert.False(s.TryPlanToTarget(out _, out _, out _));

        Assert.Null(s.SetTargetBody(PlanetAId));
        Assert.Equal("Already in this body's orbit", s.GetTransferTargetStatus().Refusal);
    }

    [Fact]
    public void Moon_set_as_target_plans_the_same_node_as_planning_to_the_moon()
    {
        var viaTarget = Session();
        Assert.Null(viaTarget.SetTargetBody(MoonBetaId));
        Assert.Null(viaTarget.GetTransferTargetStatus().Refusal);
        Assert.True(viaTarget.TryPlanToTarget(out var why, out var waitA, out var dvA), why);

        var direct = Session();
        Assert.True(direct.TryPlanHohmannTo(MoonBetaId, out why, out var waitB, out var dvB), why);

        Assert.Equal(dvB, dvA, 9);
        Assert.Equal(waitB, waitA, 6);
        Assert.Equal(direct.ManoeuvrePlan.SelectedNode!.Value.UniversalTime, viaTarget.ManoeuvrePlan.SelectedNode!.Value.UniversalTime, 6);
        Assert.Equal(MoonBetaId, viaTarget.LastHohmannPlan!.Value.TargetBodyId);
    }

    private static class MultiBody
    {
        // The synthetic catalogue of HohmannPlannerSessionTests: a star, planet A (id 20) with moons 30 and 31, planet B.
        public const string Text = """
            BODY
            {
                id = 10
                name = Star
                mu = 1e16
                radius = 700000
                soi = 1e14
                parent = 0
            }
            BODY
            {
                id = 20
                name = PlanetA
                mu = 1e12
                radius = 600000
                soi = 8e7
                parent = 10
                sma = 2e10
                ecc = 0.0
                inc = 0.0
                lpe = 0.0
                lan = 0.0
                mna = 0.0
                epoch = 0
            }
            BODY
            {
                id = 30
                name = MoonAlpha
                mu = 1e8
                radius = 200000
                soi = 5e6
                parent = 20
                sma = 5e6
                ecc = 0.0
                inc = 0.0
                lpe = 0.0
                lan = 0.0
                mna = 0.0
                epoch = 0
            }
            BODY
            {
                id = 31
                name = MoonBeta
                mu = 1e8
                radius = 150000
                soi = 4e6
                parent = 20
                sma = 1e7
                ecc = 0.0
                inc = 0.0
                lpe = 0.0
                lan = 0.0
                mna = 0.5
                epoch = 0
            }
            """;
    }
}
