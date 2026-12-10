// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 791: moving a manoeuvre node one orbit later or earlier, by numbers worked out by hand.</summary>
public class ManoeuvreOrbitStepTests
{
    [Theory]
    [InlineData(1000.0, 1000.0, 300.0, 0.0)]   // at the loop's start: first revolution
    [InlineData(1300.0, 1000.0, 300.0, 300.0)] // exactly one period on (a node stepped one orbit later)
    [InlineData(1699.0, 1000.0, 300.0, 600.0)] // third revolution
    [InlineData(900.0, 1000.0, 300.0, 0.0)]    // before the start: never negative
    [InlineData(1500.0, 1000.0, 0.0, 0.0)]     // no period
    public void Revolution_shift_keeps_a_dragged_node_on_its_revolution(double nodeUt, double pathStart, double period, double expected)
    {
        Assert.Equal(expected, ManoeuvreEditing.RevolutionShift(nodeUt, pathStart, period), 6);
    }

    [Fact]
    public void A_drag_after_a_step_later_lands_in_the_same_revolution()
    {
        // The pick hit is in [start, start + period]; the node was stepped one orbit later from 1100 to 1400 (start 1000, period 300).
        var shift = ManoeuvreEditing.RevolutionShift(1400.0, 1000.0, 300.0);
        Assert.Equal(1150.0 + 300.0, 1150.0 + shift, 6);
    }

    [Fact]
    public void Step_adds_or_subtracts_the_period_and_earlier_is_disabled_before_now()
    {
        // Node at UT 1000, period 300 s, now 100: later 1300, earlier 700.
        Assert.Equal(1300.0, ManoeuvreEditing.OrbitStepUt(1000.0, 300.0, +1, 100.0)!.Value, 9);
        Assert.Equal(700.0, ManoeuvreEditing.OrbitStepUt(1000.0, 300.0, -1, 100.0)!.Value, 9);
        // now 800: 1000 - 300 = 700 is in the past.
        Assert.Null(ManoeuvreEditing.OrbitStepUt(1000.0, 300.0, -1, 800.0));
        // Exactly now is allowed; later is always allowed.
        Assert.Equal(700.0, ManoeuvreEditing.OrbitStepUt(1000.0, 300.0, -1, 700.0)!.Value, 9);
        Assert.Equal(1300.0, ManoeuvreEditing.OrbitStepUt(1000.0, 300.0, +1, 800.0)!.Value, 9);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void No_usable_period_disables_both_steps(double period)
    {
        Assert.Null(ManoeuvreEditing.OrbitStepUt(1000.0, period, +1, 0.0));
        Assert.Null(ManoeuvreEditing.OrbitStepUt(1000.0, period, -1, 0.0));
        Assert.Null(ManoeuvreEditing.OrbitStepUt(1000.0, 300.0, 0, 0.0));
    }

    [Fact]
    public void Session_moves_the_selected_node_by_the_orbit_period()
    {
        var session = DemoFreePlaySession.Create(
            bodyId: DemoFreePlaySession.DefaultBodyId,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false);
        Assert.Null(session.ManoeuvreNodeOrbitPeriod()); // nothing selected
        Assert.False(session.StepManoeuvreNodeOrbit(+1));

        Assert.True(session.TryAddManoeuvreNode(10.0, 0.0, 0.0, out var reason), reason);
        var vessel = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel;
        var body = session.World.Bodies.First(b => b.Id == vessel.DominantBodyId);
        var period = TwoBody.Period(body.Mu, vessel.Elements.SemiMajorAxis);
        Assert.Equal(period, session.ManoeuvreNodeOrbitPeriod()!.Value, 6);

        // The default node is a quarter period ahead.
        var start = session.ManoeuvrePlan.SelectedNode!.Value.UniversalTime;
        Assert.Equal(vessel.UniversalTime + period * 0.25, start, 6);

        Assert.True(session.StepManoeuvreNodeOrbit(+1));
        Assert.Equal(start + period, session.ManoeuvrePlan.SelectedNode!.Value.UniversalTime, 6);
        Assert.True(session.StepManoeuvreNodeOrbit(-1));
        Assert.Equal(start, session.ManoeuvrePlan.SelectedNode!.Value.UniversalTime, 6);

        // One more orbit earlier would be before now: refused, the node stays.
        Assert.False(session.StepManoeuvreNodeOrbit(-1));
        Assert.Equal(start, session.ManoeuvrePlan.SelectedNode!.Value.UniversalTime, 6);
    }
}
