// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1567: <see cref="LandingPrediction.FindImpact"/> does not walk a conic whose periapsis is over the highest ground, so a prediction on a star orbit costs next to nothing
/// (the walk took 300 s steps over a whole 1.17e7 s orbit); a conic that does reach the ground still lands where it did.
/// </summary>
public sealed class LandingPredictionEncounterSkipTests
{
    private readonly ITestOutputHelper _out;

    public LandingPredictionEncounterSkipTests(ITestOutputHelper output) => _out = output;

    private const int StarId = 10;
    private const int HomeId = 20;
    private const double StarMu = 1.17e18;
    private const double StarRadius = 2.6e8;

    private const string Bodies = """
        BODY
        {
            id = 10
            name = Star
            mu = 1.17e18
            radius = 2.6e8
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 20
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 8.4e7
            parent = 10
            sma = 1.35e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
            rotPeriod = 21600
        }
        """;

    private static RailsVessel StarOrbit(double periapsis, double apoapsis, double mean, double ut)
    {
        var a = 0.5 * (periapsis + apoapsis);
        var e = (apoapsis - periapsis) / (apoapsis + periapsis);
        return new RailsVessel(StarId, new OrbitalElements(a, e, 0.0, 0.0, 0.0, mean, ut, StarId), ut);
    }

    [Fact]
    public void A_prediction_on_a_star_orbit_costs_next_to_nothing_and_finds_no_landing()
    {
        var session = TestCraftHelper.CreateSession(bodyId: HomeId, altitudeAboveSurface: 100_000, bodiesConfigText: Bodies, spawnOnPad: false);
        var bodies = session.World.Bodies;
        var vessel = StarOrbit(1.44e10, 1.76e10, 1.0, session.UniversalTime);
        Assert.Null(LandingPrediction.Predict(vessel, bodies, session.World.BodyPositions, session.World.BodyVelocities, null, session.UniversalTime));
        // Plan 2206: a load-independent figure. The unit is one StateFromElements, the walk's own step (the walk took about 39000 of them, 20 ms, before plan 1567);
        // the call is measured in those units, both timed on this thread in the same moment, so a loaded machine slows both alike.
        var unitMs = FastestMs(5, 2000, () => TwoBody.StateFromElements(StarMu, vessel.Elements, session.UniversalTime));
        var callMs = FastestMs(5, 10, () => Assert.Null(LandingPrediction.Predict(vessel, bodies, session.World.BodyPositions, session.World.BodyVelocities, null, session.UniversalTime)));
        var units = callMs / unitMs;
        _out.WriteLine($"Predict on a 1.6e10 m star orbit: {callMs:F3} ms a call = {units:F0} state evaluations ({unitMs * 1000:F2} us each); the walk before plan 1567 was about 39000");
        // Measured about 4200 here; the walk was about 39000. The bound sits between them, so a return of the walk fails it.
        Assert.True(units < 12000, $"{units:F0} state evaluations a call");
    }

    /// <summary>The fastest of <paramref name="batches"/> batches of <paramref name="runs"/> calls, in ms a call (a load spike lands in one batch, not in the figure).</summary>
    private static double FastestMs(int batches, int runs, System.Action action)
    {
        var best = double.MaxValue;
        for (var batch = 0; batch < batches; batch++)
        {
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < runs; i++)
                action();
            sw.Stop();
            best = System.Math.Min(best, sw.Elapsed.TotalMilliseconds / runs);
        }
        return best;
    }

    [Fact]
    public void An_orbit_with_its_periapsis_just_under_the_highest_ground_still_lands_and_one_just_over_does_not()
    {
        var star = new BodyRecord(StarId, StarMu, 1e15, ParentId: null, EquatorialRadius: StarRadius);
        var high = StarRadius + System.Math.Max(12000.0, 0.04 * StarRadius);
        // Starts at apoapsis (mean anomaly pi), a long fall; periapsis just under the sphere (a landing) and just over the walk's ceiling (none).
        var under = StarOrbit(StarRadius - 1.0e6, 8e9, System.Math.PI, 0.0);
        var near = StarOrbit(high - 1.0, 8e9, System.Math.PI, 0.0);
        var over = StarOrbit(high + 10.0, 8e9, System.Math.PI, 0.0);
        var period = TwoBody.Period(StarMu, under.Elements.SemiMajorAxis);
        var landing = LandingPrediction.FindImpact(star, under.Elements, 0.0, period, null);
        Assert.NotNull(landing);
        Assert.Equal(StarRadius, landing!.Value.ContactRadius, 3);
        // Over the ceiling the periapsis never gets to the ground (no terrain reaches it).
        Assert.Null(LandingPrediction.FindImpact(star, over.Elements, 0.0, TwoBody.Period(StarMu, over.Elements.SemiMajorAxis), null));
        // Just under the ceiling is walked as before: with no terrain the ground is the sphere, which the path does not reach.
        Assert.Null(LandingPrediction.FindImpact(star, near.Elements, 0.0, TwoBody.Period(StarMu, near.Elements.SemiMajorAxis), null));
    }
}
