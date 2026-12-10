// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Transfer;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1587: "If the node is in the future, the encounter should be in the future and should be shown." A phasing transfer on the star's orbit (plan 1584) arrives at the target some turns
/// after the burn; the predicted path searches the turns after the first for a sphere it enters, draws the orbit once and begins the encounter patch where the sphere is entered.
/// </summary>
public class MultiLapEncounterTests
{
    private readonly ITestOutputHelper _output;

    public MultiLapEncounterTests(ITestOutputHelper output) => _output = output;

    private const int StarId = 1;
    private const int HomeId = 2;
    private const int InnerId = 3;
    private const int OuterId = 4;
    private const double StarMu = 1.1723328e18;

    private static OrbitalElements About(double a, double e, double inclination, double meanAnomaly, int body) =>
        new(a, e, inclination, 0.0, 0.0, meanAnomaly, 0.0, body);

    private static BodyRecord[] SmallSystem(double innerInclination, double innerEccentricity) =>
    [
        new BodyRecord(StarId, StarMu, 1e15, null, 2.6e8),
        new BodyRecord(HomeId, 3.5316e12, 8.4e7, StarId, 6.0e5, new BodyEphemeris(About(1.36e10, 0.0, 0.0, 1.0, StarId))),
        new BodyRecord(InnerId, 1.6e11, 9.6e6, StarId, 2.5e5, new BodyEphemeris(About(5.26e9, innerEccentricity, innerInclination, 2.5, StarId))),
        new BodyRecord(OuterId, 3.0e11, 5.0e7, StarId, 3.2e5, new BodyEphemeris(About(2.07e10, 0.0, 0.0, 4.0, StarId))),
    ];

    /// <summary>The craft after a planned burn: its state at the node's time with the Δv applied.</summary>
    private static RailsVessel AfterBurn(IReadOnlyList<BodyRecord> bodies, RailsVessel chaser, ManoeuvreNode node)
    {
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var star = bodies.First(b => b.Id == chaser.DominantBodyId);
        var atBurn = new RailsVessel(chaser.DominantBodyId, TwoBody.ElementsFromState(star.Mu, TwoBody.StateFromElements(star.Mu, chaser.Elements, node.UniversalTime), node.UniversalTime, chaser.DominantBodyId), node.UniversalTime);
        return RailsPropagator.ApplyImpulsiveDeltaVLocal(atBurn, bodies, pos, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, vel);
    }

    [Trait("Tier", "Slow")] // plan 2218: seconds of planning a row
    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(5.0, 7.0)]
    public void A_phasing_transfer_on_a_star_orbit_finds_its_encounter_turns_after_the_burn(double anomalyOffset, double tiltDegrees)
    {
        var bodies = SmallSystem(tiltDegrees * System.Math.PI / 180.0, 0.2);
        var planet = bodies.First(b => b.Id == InnerId).Ephemeris!.Value.Elements;
        var craft = planet with { SemiMajorAxis = planet.SemiMajorAxis + 5.0e7, Inclination = 0.0, MeanAnomaly = planet.MeanAnomaly + anomalyOffset, Epoch = 0.0, BodyRefId = StarId };
        var chaser = new RailsVessel(StarId, craft, 0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var plan, out var failure, asap: false), failure);
        var node = plan!.Value.Node1;
        var after = AfterBurn(bodies, chaser, node);
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var period = TwoBody.Period(StarMu, after.Elements.SemiMajorAxis);

        var oneTurn = ForwardOrbitPath.Sample(after, bodies, pos, vel, node.UniversalTime, 1024, 2.6e8, revolutions: 1);
        var path = ForwardOrbitPath.Sample(after, bodies, pos, vel, node.UniversalTime, 1024, 2.6e8);
        var patch = path.Patches.FirstOrDefault(p => p.BodyId == InnerId);
        var turns = patch is null ? double.NaN : (patch.EntryUt - node.UniversalTime) / period;
        _output.WriteLine($"anomaly +{anomalyOffset} tilt {tiltDegrees}: period {period / 86400.0:F1} d, one-turn search sees {oneTurn.NextBodyId?.ToString() ?? "nothing"}, multi-turn encounter at {turns:F2} turns, arrival planned at +{(plan.Value.Node2.UniversalTime - node.UniversalTime) / 86400.0:F1} d");

        Assert.NotNull(patch);
        Assert.Equal(InnerId, path.NextBodyId);
        Assert.True(path.Next.Count >= 2);
        // It arrives about when the plan says.
        Assert.True(System.Math.Abs(patch!.EntryUt - plan.Value.Node2.UniversalTime) < 0.2 * period);
        // The alarm of the crossing is at that time too, not at the end of the drawn turn.
        Assert.Equal(patch.EntryUt, OrbitEvents.SoiCrossings(path, bodies, StarId)[0].Ut, 3);
        if (turns <= 1.0)
        {
            // Met within the first turn: the segment ends at the crossing, as before.
            Assert.Null(path.Crossing);
            return;
        }

        Assert.Null(oneTurn.NextBodyId);
        Assert.True(path.Loop);
        // The segment is one turn, drawn once; the patch begins on it where the sphere is entered.
        Assert.True(path.Crossing is { } crossing && System.Math.Abs(crossing.Ut - patch.EntryUt) < 1e-6);
        Assert.True(path.Crossing!.Value.Ut >= path.Current[path.Current.Count - 1].Ut - 1e-6);
        // The patch starts at the sphere's edge, at the crossing point on the conic.
        var inner = bodies.First(b => b.Id == InnerId);
        Assert.InRange(patch.Points[0].Relative.Magnitude / inner.SphereOfInfluenceRadius, 0.9, 1.01);
        var onConic = TwoBody.StateFromElements(StarMu, after.Elements, path.Crossing.Value.Ut).Position;
        Assert.True((onConic - path.Crossing.Value.Relative).Magnitude < 1.0);
        // A cache asks again once the crossing is past.
        Assert.True(OrbitLines.PathStillValid(path, node.UniversalTime));
        Assert.False(OrbitLines.PathStillValid(path, patch.EntryUt + 1.0));
    }

    [Fact]
    public void A_closed_orbit_that_meets_nothing_is_searched_again_after_each_turn()
    {
        var bodies = SmallSystem(0.0, 0.0);
        // A circular orbit between the home and the inner planet: crosses no planet's orbit at all.
        var craft = new OrbitalElements(9.0e9, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, StarId);
        var vessel = new RailsVessel(StarId, craft, 0.0);
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, 0.0);
        var path = ForwardOrbitPath.Sample(vessel, bodies, pos, vel, 0.0, 256);
        Assert.Null(path.NextBodyId);
        Assert.True(path.Loop);
        Assert.True(OrbitLines.PathStillValid(path, 1.0));
        Assert.False(OrbitLines.PathStillValid(path, TwoBody.Period(StarMu, 9.0e9) + 1.0));
    }
}
