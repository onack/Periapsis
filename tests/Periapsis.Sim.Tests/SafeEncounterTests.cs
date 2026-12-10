// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1590: a transfer plan aims for an encounter whose periapsis, as the map draws it (the patched conics of the planned path), is above the target's surface (and atmosphere) in a band round a wanted
/// height, not at its centre; and the periapsis the plan reports is the one the map draws.
/// </summary>
public class SafeEncounterTests
{
    private readonly ITestOutputHelper _output;

    public SafeEncounterTests(ITestOutputHelper output) => _output = output;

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

    /// <summary>The periapsis of the encounter patch the map draws for <paramref name="node"/> (the node added to the vessel's plan, chained, 1024 samples), or null when there is none.</summary>
    private static double? MapPeriapsis(IReadOnlyList<BodyRecord> bodies, RailsVessel chaser, ManoeuvreNode node, int targetId)
    {
        var manoeuvre = new ManoeuvrePlan();
        Assert.True(manoeuvre.TryAddNode(node.UniversalTime, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, chaser.UniversalTime, chaser.Elements, out var why), why);
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, chaser.UniversalTime);
        var states = manoeuvre.GetChainedStates(chaser, bodies, pos, vel)!;
        var segments = manoeuvre.GetChainedSegments(states, bodies, pos, vel, 1024)!;
        var patch = segments[0].Patches.FirstOrDefault(p => p.BodyId == targetId);
        if (patch is null)
            return null;
        var target = bodies.First(b => b.Id == targetId);
        return PatchGeometry.TryPeriapsis(target.Mu, patch, out var r, out _, out _) ? r : null;
    }

    private static double Dv(ManoeuvreNode n) => System.Math.Sqrt(n.DeltaVPrograde * n.DeltaVPrograde + n.DeltaVNormal * n.DeltaVNormal + n.DeltaVRadial * n.DeltaVRadial);

    private void CheckSafe(IReadOnlyList<BodyRecord> bodies, RailsVessel chaser, int targetId, HohmannPlanToBodyResult plan, double baselineDv)
    {
        var target = bodies.First(b => b.Id == targetId);
        var pe = MapPeriapsis(bodies, chaser, plan.Node1, targetId);
        _output.WriteLine($"target {targetId}: dv {Dv(plan.Node1):F1} (before {baselineDv:F1}), planned Pe {plan.PredictedClosestApproachMetres:F0}, drawn Pe {pe:F0}, altitude {pe - target.EquatorialRadius:F0} m, band {SafeEncounter.BandLowRadius(target):F0} to {SafeEncounter.BandHighRadius(target):F0}");
        Assert.NotNull(pe);
        Assert.True(SafeEncounter.InBand(target, pe!.Value), $"drawn periapsis {pe:F0} m is outside {SafeEncounter.BandLowRadius(target):F0} to {SafeEncounter.BandHighRadius(target):F0} m");
        // The plan reports what the map draws.
        Assert.NotNull(plan.PredictedClosestApproachMetres);
        Assert.Equal(pe.Value, plan.PredictedClosestApproachMetres!.Value, pe.Value * 0.02);
    }

    // Delta-v of the plans before plan 1590 (aimed at the centre): the cost of the safe aim stays near it.
    [Theory]
    [InlineData(0.0, 0.0, 0.0, InnerId, 1712.0)]
    [InlineData(4.0e6, 0.0, 0.0, OuterId, 1020.2)]
    [InlineData(0.0, 7.0, 0.2, InnerId, 1635.4)]
    public void A_planet_from_planet_transfer_encounters_at_a_safe_periapsis(double ut, double tiltDegrees, double ecc, int targetId, double baselineDv)
    {
        var bodies = SmallSystem(tiltDegrees * System.Math.PI / 180.0, ecc);
        var chaser = new RailsVessel(HomeId, new OrbitalElements(750_000.0, 0.0, 0.0, 0.0, 0.0, 0.3, ut, HomeId), ut, "T");
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, targetId, out var plan, out var failure), failure);
        CheckSafe(bodies, chaser, targetId, plan!.Value, baselineDv);
        Assert.InRange(Dv(plan.Value.Node1), 0.95 * baselineDv, 1.05 * baselineDv);
    }

    [Trait("Tier", "Slow")]
    [Theory]
    [InlineData(1.0, 0.0, 33.8)]
    [InlineData(5.0, 7.0, 256.9)]
    public void A_phasing_transfer_on_a_star_orbit_encounters_at_a_safe_periapsis(double anomalyOffset, double tiltDegrees, double baselineDv)
    {
        var bodies = SmallSystem(tiltDegrees * System.Math.PI / 180.0, 0.2);
        var planet = bodies.First(b => b.Id == InnerId).Ephemeris!.Value.Elements;
        var craft = planet with { SemiMajorAxis = planet.SemiMajorAxis + 5.0e7, Inclination = 0.0, MeanAnomaly = planet.MeanAnomaly + anomalyOffset, Epoch = 0.0, BodyRefId = StarId };
        var chaser = new RailsVessel(StarId, craft, 0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var plan, out var failure), failure);
        CheckSafe(bodies, chaser, InnerId, plan!.Value, baselineDv);
        // The earlier plan of the slow arrival (35 m/s) was an impact: to clear the surface its aim moves by thousands of km, which costs a few m/s more.
        Assert.True(Dv(plan.Value.Node1) <= 1.05 * baselineDv + (baselineDv < 50.0 ? 12.0 : 0.0), $"delta-v {Dv(plan.Value.Node1):F1} against {baselineDv}");
    }

    [Fact]
    public void The_wanted_periapsis_is_above_the_atmosphere_and_the_band_clears_it()
    {
        var airless = new BodyRecord(10, 1e11, 1e6, StarId, 2.0e5);
        var atmosphere = new BodyRecord(11, 3.5e12, 8e7, StarId, 6.0e5) { AtmosphereTopAltitude = 70_000.0 };
        Assert.Equal(20_000.0, SafeEncounter.WantedAltitude(airless), 6);
        Assert.Equal(130_000.0, SafeEncounter.WantedAltitude(atmosphere), 6);
        Assert.True(SafeEncounter.BandLowRadius(atmosphere) > atmosphere.EquatorialRadius + 70_000.0);
        Assert.False(SafeEncounter.InBand(airless, 2.0e5 - 1.0));
        Assert.False(SafeEncounter.InBand(atmosphere, 6.0e5 + 50_000.0));
        Assert.True(SafeEncounter.InBand(atmosphere, 6.0e5 + 130_000.0));
    }

    [Fact]
    public void The_offset_solver_finds_a_periapsis_that_grows_with_the_offset_and_one_that_falls_first()
    {
        var bodies = SmallSystem(0.0, 0.0);
        var target = bodies.First(b => b.Id == InnerId);
        var node = new ManoeuvreNode(0.0, 1.0, 0.0, 0.0);
        // Linear (fast arrival): the periapsis is 0.9 of the offset.
        Assert.True(SafeEncounter.TrySolve(b => node, _ => 0.0, target, 1.0, out _, out _, 3) is false);
        double? Linear(double b) => 0.9 * b;
        var offsetSeen = 0.0;
        Assert.True(SafeEncounter.TrySolve(b => { offsetSeen = b; return node with { UniversalTime = b }; }, n => Linear(n.UniversalTime), target, 1.0e5, out _, out var pe, 20));
        Assert.Equal(SafeEncounter.WantedRadius(target), pe, 0.2 * SafeEncounter.WantedAltitude(target));
        Assert.True(offsetSeen > 0.0);
        // Quadratic with a miss beyond the sphere.
        Assert.True(SafeEncounter.TrySolve(b => node with { UniversalTime = b }, n => n.UniversalTime > 5.0e6 ? null : 1e-6 * n.UniversalTime * n.UniversalTime, target, 6.0e6, out _, out pe, 30));
        Assert.Equal(SafeEncounter.WantedRadius(target), pe, 0.2 * SafeEncounter.WantedAltitude(target));
    }

    // ---- the stock system (needs the install) ----------------------------------------------------------------------------------------------

    private static IReadOnlyList<BodyRecord> StockBodies()
    {
        var data = KspCorpus.KspDataDirectory!;
        var catalogue = InstallCache.BodiesFromInstall(data);
        var text = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, data);
        return BodyCatalogueConfig.Parse(text).ToList();
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData(1.0, 0.0)]
    [InlineData(4.0, 0.12)]
    public void Stock_star_orbit_phasing_encounters_at_a_safe_periapsis(double anomalyOffset, double craftInclinationRadians)
    {
        var all = StockBodies();
        var star = all.First(b => b.ParentId is null);
        var inner = all.Where(b => b.ParentId == star.Id && b.Ephemeris is not null).OrderBy(b => b.Ephemeris!.Value.Elements.SemiMajorAxis).First();
        var planet = inner.Ephemeris!.Value.Elements;
        var craft = planet with { SemiMajorAxis = planet.SemiMajorAxis + 1.0e8, MeanAnomaly = planet.MeanAnomaly + anomalyOffset, Epoch = 0.0, BodyRefId = star.Id };
        if (craftInclinationRadians > 0.0)
            craft = craft with { Inclination = craftInclinationRadians };
        var chaser = new RailsVessel(star.Id, craft, 0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, all, inner.Id, out var plan, out var failure), failure);
        var pe = MapPeriapsis(all, chaser, plan!.Value.Node1, inner.Id);
        _output.WriteLine($"anomaly {anomalyOffset} incl {craftInclinationRadians}: dv {Dv(plan.Value.Node1):F0}, drawn Pe {pe:F0}, altitude {pe - inner.EquatorialRadius:F0}, planned {plan.Value.PredictedClosestApproachMetres:F0}");
        Assert.NotNull(pe);
        Assert.True(SafeEncounter.InBand(inner, pe!.Value), $"periapsis {pe:F0} m outside {SafeEncounter.BandLowRadius(inner):F0} to {SafeEncounter.BandHighRadius(inner):F0}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_moon_and_planet_transfers_encounter_above_the_surface_and_the_atmosphere()
    {
        var all = StockBodies();
        var star = all.First(b => b.ParentId is null);
        var planets = all.Where(b => b.ParentId == star.Id && b.Ephemeris is not null).OrderBy(b => b.Ephemeris!.Value.Elements.SemiMajorAxis).ToList();
        var home = planets.OrderBy(b => System.Math.Abs(b.Ephemeris!.Value.Elements.SemiMajorAxis - 1.36e10)).First();
        var problems = new List<string>();
        var radius = home.EquatorialRadius!.Value + 100_000.0;
        // Planets: the innermost, the next outwards and a far one, from a 100 km orbit.
        foreach (var target in new[] { planets[0], planets[1], planets[^1] })
        {
            if (target.Id == home.Id)
                continue;
            var ut = 2.0e6;
            var chaser = new RailsVessel(home.Id, new OrbitalElements(radius, 0.0, 0.0, 0.0, 0.0, 0.3, ut, home.Id), ut);
            if (!HohmannPlanner.TryPlanToBody(chaser, all, target.Id, out var plan, out var failure))
            {
                problems.Add($"planet {target.Id}: {failure}");
                continue;
            }
            var pe = MapPeriapsis(all, chaser, plan!.Value.Node1, target.Id);
            _output.WriteLine($"planet {target.Id}: dv {Dv(plan.Value.Node1):F0}, drawn Pe {pe:F0}, altitude {pe - target.EquatorialRadius:F0}, planned {plan.Value.PredictedClosestApproachMetres:F0}, atmosphere top {target.AtmosphereTopAltitude}");
            if (pe is not double p)
                problems.Add($"planet {target.Id}: no encounter drawn");
            else if (p < target.EquatorialRadius!.Value + (target.AtmosphereTopAltitude ?? 0.0))
                problems.Add($"planet {target.Id}: periapsis {p:F0} m is inside the surface or atmosphere");
            else if (!SafeEncounter.InBand(target, p))
                problems.Add($"planet {target.Id}: periapsis {p:F0} m outside the band {SafeEncounter.BandLowRadius(target):F0} to {SafeEncounter.BandHighRadius(target):F0}");
        }
        // The home planet's moons.
        foreach (var moon in all.Where(b => b.ParentId == home.Id && b.Ephemeris is not null))
        {
            var ut = 123456.0;
            var el = new OrbitalElements(radius, 0.0, 0.0, 0.7, 0.3, 2.0, 0.0, home.Id);
            var chaser = new RailsVessel(home.Id, el, ut);
            if (!HohmannPlanner.TryPlanToBody(chaser, all, moon.Id, out var plan, out var failure))
            {
                _output.WriteLine($"moon {moon.Id}: no plan ({failure})");
                continue;
            }
            var pe = MapPeriapsis(all, chaser, plan!.Value.Node1, moon.Id);
            _output.WriteLine($"moon {moon.Id}: dv {Dv(plan.Value.Node1):F0}, drawn Pe {pe:F0}, altitude {pe - moon.EquatorialRadius:F0}, planned {plan.Value.PredictedClosestApproachMetres:F0}");
            if (pe is double p && p < moon.EquatorialRadius!.Value + (moon.AtmosphereTopAltitude ?? 0.0))
                problems.Add($"moon {moon.Id}: periapsis {p:F0} m is inside the surface or atmosphere");
        }
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }
}
