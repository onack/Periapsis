// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit.Abstractions;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1570: the transfer planner's node from a 150 km orbit of the home body to another planet (the innermost one first): the escape leaves the right way, the heliocentric path
/// reaches the target's sphere, the planned path draws that encounter, and the plan costs nothing per frame.
/// </summary>
public class InnerPlanetTransferTests
{
    private readonly ITestOutputHelper _output;

    public InnerPlanetTransferTests(ITestOutputHelper output) => _output = output;

    // ---- a small system: star, home (circular, 150 km parking orbit), an inner and an outer planet --------------------------------------

    private const int StarId = 1;
    private const int HomeId = 2;
    private const int InnerId = 3;
    private const int OuterId = 4;
    private const double StarMu = 1.1723328e18;

    private static OrbitalElements About(double a, double e, double inclination, double meanAnomaly, int body) =>
        new(a, e, inclination, 0.0, 0.0, meanAnomaly, 0.0, body);

    private static BodyRecord[] SmallSystem(double innerInclination = 0.0, double innerEccentricity = 0.0) =>
    [
        new BodyRecord(StarId, StarMu, 1e15, null, 2.6e8),
        new BodyRecord(HomeId, 3.5316e12, 8.4e7, StarId, 6.0e5, new BodyEphemeris(About(1.36e10, 0.0, 0.0, 1.0, StarId))),
        new BodyRecord(InnerId, 1.6e11, 9.6e6, StarId, 2.5e5, new BodyEphemeris(About(5.26e9, innerEccentricity, innerInclination, 2.5, StarId))),
        new BodyRecord(OuterId, 3.0e11, 5.0e7, StarId, 3.2e5, new BodyEphemeris(About(2.07e10, 0.0, 0.0, 4.0, StarId))),
    ];

    private static RailsVessel Parking(double ut, double meanAnomaly = 0.3) =>
        new(HomeId, new OrbitalElements(750_000.0, 0.0, 0.0, 0.0, 0.0, meanAnomaly, ut, HomeId), ut, "Transfer");

    private static ForwardOrbitPath.Patch? EncounterPatch(IReadOnlyList<BodyRecord> bodies, HohmannPlanToBodyResult plan, RailsVessel chaser, int targetId)
    {
        var vessel = chaser;
        var manoeuvre = new ManoeuvrePlan();
        Assert.True(manoeuvre.TryAddNode(plan.Node1.UniversalTime, plan.Node1.DeltaVPrograde, plan.Node1.DeltaVNormal, plan.Node1.DeltaVRadial, vessel.UniversalTime, vessel.Elements, out var why), why);
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, vessel.UniversalTime);
        var states = manoeuvre.GetChainedStates(vessel, bodies, pos, vel)!;
        var segments = manoeuvre.GetChainedSegments(states, bodies, pos, vel, 1024)!;
        return segments[0].Patches.FirstOrDefault(p => p.BodyId == targetId);
    }

    [Theory]
    [InlineData(0.0, InnerId)]
    [InlineData(3.0e6, InnerId)]
    [InlineData(9.0e6, InnerId)]
    [InlineData(0.0, OuterId)]
    [InlineData(4.0e6, OuterId)]
    public void The_planned_transfer_to_another_planet_reaches_its_sphere_and_the_plan_draws_the_encounter(double ut, int targetId)
    {
        var bodies = SmallSystem();
        var chaser = Parking(ut);
        var sw = Stopwatch.StartNew();
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, targetId, out var result, out var failure), failure);
        _output.WriteLine($"planned in {sw.Elapsed.TotalMilliseconds:F0} ms: wait {result!.Value.WaitTime:F0} s, dv {result.Value.Node1.DeltaVPrograde:F1} normal {result.Value.Node1.DeltaVNormal:F1}");

        var target = bodies.First(b => b.Id == targetId);
        var patch = EncounterPatch(bodies, result.Value, chaser, targetId);
        Assert.NotNull(patch);
        Assert.True(PatchGeometry.TryPeriapsis(target.Mu, patch!, out var periapsis, out _, out _));
        Assert.True(periapsis < target.SphereOfInfluenceRadius, $"periapsis {periapsis:F0} m is outside the sphere of {target.SphereOfInfluenceRadius:F0} m");
        Assert.NotNull(result.Value.PredictedClosestApproachMetres);
    }

    [Fact]
    public void The_burn_is_made_where_the_escape_leaves_against_the_home_bodys_motion_for_an_inner_planet()
    {
        var bodies = SmallSystem();
        var chaser = Parking(0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var result, out var failure), failure);
        var node = result!.Value.Node1;
        // After the burn the heliocentric orbit is smaller than the home body's: the periapsis is inside the inner planet's orbit.
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var after = RailsPropagator.ApplyImpulsiveDeltaVLocal(new RailsVessel(HomeId, chaser.Elements, node.UniversalTime), bodies, pos, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, vel);
        var path = ForwardOrbitPath.Sample(after, bodies, pos, vel, node.UniversalTime, 256, 6.0e5);
        var star = path.Patches.First(p => p.BodyId == StarId);
        var periapsis = TwoBody.PeriapsisRadius(star.Elements.SemiMajorAxis, star.Elements.Eccentricity);
        Assert.InRange(periapsis, 4.5e9, 6.0e9);
    }

    [Fact]
    public void An_inclined_and_eccentric_inner_planet_is_reached_with_a_normal_component()
    {
        var bodies = SmallSystem(innerInclination: 7.0 * System.Math.PI / 180.0, innerEccentricity: 0.2);
        var chaser = Parking(0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var result, out var failure), failure);
        _output.WriteLine($"dv {result!.Value.Node1.DeltaVPrograde:F1} normal {result.Value.Node1.DeltaVNormal:F1}");
        var patch = EncounterPatch(bodies, result.Value, chaser, InnerId);
        Assert.NotNull(patch);
    }

    [Fact]
    public void The_default_plans_the_cheapest_transfer_and_asap_the_soonest_one_which_costs_about_as_much()
    {
        // Plan 1581: for a planet target "wait for an in-plane window" is merged into the default (the search over departure time and arrival point already trades the plane change against the wait).
        var bodies = SmallSystem(innerInclination: 7.0 * System.Math.PI / 180.0, innerEccentricity: 0.1);
        var chaser = Parking(0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var cheapest, out var failure, waitForInPlaneWindow: false, asap: false), failure);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var withOption, out failure, waitForInPlaneWindow: true, asap: false), failure);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var asap, out failure, waitForInPlaneWindow: false, asap: true), failure);
        static double Dv(ManoeuvreNode n) => System.Math.Sqrt(n.DeltaVPrograde * n.DeltaVPrograde + n.DeltaVNormal * n.DeltaVNormal + n.DeltaVRadial * n.DeltaVRadial);
        _output.WriteLine($"cheapest: wait {cheapest!.Value.WaitTime:F0} s dv {Dv(cheapest.Value.Node1):F0}; asap: wait {asap!.Value.WaitTime:F0} s dv {Dv(asap.Value.Node1):F0}");
        Assert.Equal(cheapest.Value.Node1.UniversalTime, withOption!.Value.Node1.UniversalTime, 3);
        Assert.True(asap.Value.WaitTime <= cheapest.Value.WaitTime + 1.0);
        Assert.True(Dv(asap.Value.Node1) <= CheapestTransfer.AsapCostFactor * 1.05 * Dv(cheapest.Value.Node1) + 1.0);
        Assert.NotNull(EncounterPatch(bodies, cheapest.Value, chaser, InnerId));
        Assert.NotNull(EncounterPatch(bodies, asap.Value, chaser, InnerId));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void A_drawn_patch_ends_at_a_sphere_change_or_closes_and_the_patch_limit_is_kept(int limit)
    {
        var bodies = SmallSystem();
        var chaser = Parking(0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var result, out var failure), failure);
        var node = result!.Value.Node1;
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var after = RailsPropagator.ApplyImpulsiveDeltaVLocal(new RailsVessel(HomeId, chaser.Elements, node.UniversalTime), bodies, pos, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, vel);
        var path = ForwardOrbitPath.Sample(after, bodies, pos, vel, node.UniversalTime, 512, 6.0e5, patchLimit: limit);
        Assert.NotEmpty(path.Patches);
        Assert.True(path.Patches.Count <= limit, $"{path.Patches.Count} patches with a limit of {limit}");
        foreach (var patch in path.Patches)
        {
            var body = bodies.First(b => b.Id == patch.BodyId);
            var first = patch.Points[0];
            var last = patch.Points[^1];
            var closes = patch.Elements.Eccentricity < 1.0 && patch.Elements.SemiMajorAxis > 0.0
                && last.Ut - patch.EntryUt >= 0.98 * TwoBody.Period(body.Mu, patch.Elements.SemiMajorAxis);
            var atSphereChange = patch.ExitUt is not null;
            _output.WriteLine($"patch body {patch.BodyId}: a={patch.Elements.SemiMajorAxis:E3} e={patch.Elements.Eccentricity:F2} M={patch.Elements.MeanAnomaly:F2} epoch {patch.Elements.Epoch:F0} entry {patch.EntryUt:F0} points {patch.Points.Count} to {last.Ut:F0} exit {patch.ExitUt}");
            Assert.True(closes || atSphereChange, $"patch about body {patch.BodyId} ends in space: {last.Ut - first.Ut:F0} s drawn, exit {patch.ExitUt}, last radius {last.Relative.Magnitude:E3} of a sphere of {body.SphereOfInfluenceRadius:E3}");
        }
    }

    [Theory]
    [InlineData(130.18, -610.0)]
    [InlineData(130.18, 300.0)]
    [InlineData(130.18, 673.0)]
    [InlineData(1.5, 5.0)]
    public void The_hyperbolic_kepler_solution_satisfies_the_equation_for_a_fast_flyby(double e, double m)
    {
        var f = TwoBody.SolveKeplerHyperbolic(m, e);
        Assert.InRange(System.Math.Abs(e * System.Math.Sinh(f) - f - m), 0.0, 1e-6 * System.Math.Max(1.0, System.Math.Abs(m)));
    }

    [Fact]
    public void A_flyby_patch_is_drawn_to_the_edge_of_the_sphere_it_flies_through()
    {
        // The encounter patch of the transfer to the inner planet was a stub that stopped inside the sphere (twice the straight crossing time at the arrival speed).
        var bodies = SmallSystem();
        var chaser = Parking(0.0);
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var result, out var failure), failure);
        var patch = EncounterPatch(bodies, result!.Value, chaser, InnerId);
        Assert.NotNull(patch);
        var inner = bodies.First(b => b.Id == InnerId);
        Assert.True(patch!.ExitUt is not null, "the encounter patch has no exit");
        Assert.True(patch.Points[^1].Relative.Magnitude > 0.9 * inner.SphereOfInfluenceRadius, $"the patch stops at {patch.Points[^1].Relative.Magnitude:E3} m of a sphere of {inner.SphereOfInfluenceRadius:E3} m");
    }

    // ---- the owner's case on the stock system (needs the install) -----------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_home_150_km_orbit_to_the_innermost_planet_through_the_transfer_tool()
    {
        var data = KspCorpus.KspDataDirectory;
        if (data == null)
            return;
        var catalogue = InstallCache.BodiesFromInstall(data);
        var text = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, data);
        var all = Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text).ToList();
        var star = all.First(b => b.ParentId is null);
        var planets = all.Where(b => b.ParentId == star.Id && b.Ephemeris is not null).OrderBy(b => b.Ephemeris!.Value.Elements.SemiMajorAxis).ToList();
        var innerId = planets[0].Id;
        var homeId = planets.OrderBy(b => System.Math.Abs(b.Ephemeris!.Value.Elements.SemiMajorAxis - 1.36e10)).First().Id;
        var session = TestCraftHelper.CreateSession(bodyId: homeId, altitudeAboveSurface: 150_000, bodiesConfigText: text, spawnOnPad: false);

        Assert.True(session.TryPlanHohmannTo(innerId, out var why, out _, out _), why);
        var vessel = session.World.Vessels[0].Vessel;
        var plan = session.ManoeuvrePlan;
        var states = plan.GetChainedStates(vessel, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities)!;
        var segments = plan.GetChainedSegments(states, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities, 1024)!;
        var inner = segments[0].Patches.FirstOrDefault(p => p.BodyId == innerId);
        Assert.NotNull(inner);

        var set = new OrbitLines().Sample(session.World, Query(session, homeId));
        Assert.Contains(set.PatchMarkers, m => m.Kind == OrbitMarkerKind.Encounter && m.NodeIndex == 0);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_home_to_the_innermost_planet_has_an_encounter_for_most_start_times()
    {
        var data = KspCorpus.KspDataDirectory;
        if (data == null)
            return;
        var catalogue = InstallCache.BodiesFromInstall(data);
        var text = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, data);
        var all = Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text).ToList();
        var star = all.First(b => b.ParentId is null);
        var planets = all.Where(b => b.ParentId == star.Id && b.Ephemeris is not null).OrderBy(b => b.Ephemeris!.Value.Elements.SemiMajorAxis).ToList();
        var innerId = planets[0].Id;
        var home = planets.OrderBy(b => System.Math.Abs(b.Ephemeris!.Value.Elements.SemiMajorAxis - 1.36e10)).First();
        var miss = 0;
        var total = 0;
        for (var ut = 0.0; ut < 4.0e7; ut += 1.3e6)
        {
            var chaser = new RailsVessel(home.Id, new OrbitalElements(home.EquatorialRadius!.Value + 150_000.0, 0.0, 0.0, 0.0, 0.0, 0.3, ut, home.Id), ut);
            var sw = Stopwatch.StartNew();
            if (!HohmannPlanner.TryPlanToBody(chaser, all, innerId, out var result, out var failure))
            {
                _output.WriteLine($"UT {ut:F0}: refused {failure}");
                continue;
            }
            total++;
            var patch = EncounterPatch(all, result!.Value, chaser, innerId);
            if (patch is null)
                miss++;
            _output.WriteLine($"UT {ut:F0}: {(patch is null ? "NO ENCOUNTER" : "encounter")} miss {InterplanetaryAim.Last.MissMetres:F0} m after {InterplanetaryAim.Last.Evaluations} paths ({sw.Elapsed.TotalMilliseconds:F0} ms), wait {result.Value.WaitTime:F0}, normal {result.Value.Node1.DeltaVNormal:F0}");
        }
        _output.WriteLine($"{miss} of {total} without an encounter");
        // The planet's orbit is tilted 7 degrees and eccentric 0.2: some start times have no window the search reaches (3 of 31 here); before plan 1573 it was 23 of 31.
        Assert.True(miss <= total / 5, $"{miss} of {total} start times have no encounter");
    }

    // ---- plan 1581: the cheapest transfer at the alarm's window ----------------------------------------------------------------------------

    private static (IReadOnlyList<BodyRecord> All, BodyRecord Home, BodyRecord Inner) StockInnerSystem()
    {
        var data = KspCorpus.KspDataDirectory!;
        var catalogue = InstallCache.BodiesFromInstall(data);
        var text = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, data);
        var all = Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text).ToList();
        var star = all.First(b => b.ParentId is null);
        var planets = all.Where(b => b.ParentId == star.Id && b.Ephemeris is not null).OrderBy(b => b.Ephemeris!.Value.Elements.SemiMajorAxis).ToList();
        var home = planets.OrderBy(b => System.Math.Abs(b.Ephemeris!.Value.Elements.SemiMajorAxis - 1.36e10)).First();
        return (all, home, planets[0]);
    }

    /// <summary>The owner's reference: community chart, 80 km orbit, 930 m/s to escape plus 760 m/s transfer; within 10 percent, plus what 100 km instead of 80 km adds to the escape burn.</summary>
    private const double ReferenceDeltaV = 1690.0;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_100_km_orbit_at_the_alarms_window_plans_the_cheapest_transfer_now()
    {
        if (KspCorpus.KspDataDirectory == null)
            return;
        var (all, home, inner) = StockInnerSystem();
        var radius = home.EquatorialRadius!.Value + 100_000.0;
        var problems = new List<string>();
        foreach (var start in new[] { 0.0, 5.0e6, 2.0e7 })
        {
            var window = Periapsis.Sim.Transfer.TransferWindows.Next(all, home.Id, inner.Id, start, out var why);
            Assert.True(window is not null, why);
            var ut = window!.Value.DepartureUt;
            var chaser = new RailsVessel(home.Id, new OrbitalElements(radius, 0.0, 0.0, 0.0, 0.0, 0.3, ut, home.Id), ut);
            var period = TwoBody.Period(home.Mu, radius);
            foreach (var asap in new[] { false, true })
            {
                var sw = Stopwatch.StartNew();
                Assert.True(HohmannPlanner.TryPlanToBody(chaser, all, inner.Id, out var plan, out var failure, false, asap), failure);
                var node = plan!.Value.Node1;
                var dv = System.Math.Sqrt(node.DeltaVPrograde * node.DeltaVPrograde + node.DeltaVNormal * node.DeltaVNormal + node.DeltaVRadial * node.DeltaVRadial);
                var encounter = EncounterPatch(all, plan.Value, chaser, inner.Id);
                _output.WriteLine($"window {window.Value.DepartureUt:F0}: asap={asap} node +{node.UniversalTime - ut:F0} s ({(node.UniversalTime - ut) / 86400.0:F1} d), dv {dv:F0} (prog {node.DeltaVPrograde:F0}, normal {node.DeltaVNormal:F0}, radial {node.DeltaVRadial:F0}), flight {(plan.Value.Transfer.TransferTime) / 86400.0:F1} d, encounter {encounter is not null}, {sw.Elapsed.TotalMilliseconds:F0} ms, grid {CheapestTransfer.Last}");
                Assert.NotNull(encounter);
                if (!asap && start == 0.0)
                {
                    // The owner's situation: the first window. Within one orbit of the window's time and within 10 percent of the chart (plus the escape burn's growth from 80 to 100 km, about 25 m/s).
                    if (!(node.UniversalTime - ut < period))
                        problems.Add($"node {node.UniversalTime - ut:F0} s after the window, one orbit is {period:F0} s");
                    if (!(dv <= 1.1 * ReferenceDeltaV + 25.0))
                        problems.Add($"delta-v {dv:F0}");
                }
                else if (!asap)
                {
                    // Other windows differ (the planet's orbit is tilted and eccentric): the node is within three days and the cost under 2300 m/s even at the worst of them.
                    if (!(node.UniversalTime - ut < 3 * 86400.0) || !(dv < 2300.0))
                        problems.Add($"window at {ut:F0}: node +{node.UniversalTime - ut:F0} s, delta-v {dv:F0}");
                }
                else if (node.UniversalTime - ut > 3 * 86400.0)
                {
                    problems.Add($"ASAP at {ut:F0}: node +{node.UniversalTime - ut:F0} s");
                }
            }
        }
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    private static double Dv(ManoeuvreNode n) => System.Math.Sqrt(n.DeltaVPrograde * n.DeltaVPrograde + n.DeltaVNormal * n.DeltaVNormal + n.DeltaVRadial * n.DeltaVRadial);

    [Trait("Tier", "Slow")] // plan 2218: seconds of planning a row
    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(5.0, 7.0)]
    public void A_star_orbit_close_to_the_planets_is_planned_as_a_cheap_phasing_transfer_and_asap_is_not_later(double anomalyOffset, double tiltDegrees)
    {
        // Plan 1584: an orbit of about 4.3 by 6.4 Gm beside the innermost planet's: a phasing transfer (a turn or more) costs hundreds of m/s, not thousands.
        var bodies = SmallSystem(innerInclination: tiltDegrees * System.Math.PI / 180.0, innerEccentricity: 0.2);
        var planet = bodies.First(b => b.Id == InnerId).Ephemeris!.Value.Elements;
        var craft = planet with { SemiMajorAxis = planet.SemiMajorAxis + 5.0e7, Inclination = 0.0, MeanAnomaly = planet.MeanAnomaly + anomalyOffset, Epoch = 0.0, BodyRefId = StarId };
        var chaser = new RailsVessel(StarId, craft, 0.0);
        var sw = Stopwatch.StartNew();
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var cheapest, out var failure, asap: false), failure);
        var planMs = sw.Elapsed.TotalMilliseconds;
        Assert.True(HohmannPlanner.TryPlanToBody(chaser, bodies, InnerId, out var asap, out failure, asap: true), failure);
        _output.WriteLine($"anomaly +{anomalyOffset} tilt {tiltDegrees}: default wait {cheapest!.Value.WaitTime / 86400.0:F1} d dv {Dv(cheapest.Value.Node1):F0}; asap wait {asap!.Value.WaitTime / 86400.0:F1} d dv {Dv(asap.Value.Node1):F0}; planned in {planMs:F0} ms");
        Assert.True(Dv(cheapest.Value.Node1) < 1000.0, $"default dv {Dv(cheapest.Value.Node1):F0}");
        Assert.True(Dv(asap.Value.Node1) <= CheapestTransfer.AsapCostFactor * 1.05 * Dv(cheapest.Value.Node1) + 1.0);
        Assert.True(asap.Value.WaitTime <= cheapest.Value.WaitTime + 1.0);
        Assert.True(ArrivalDistance(bodies, cheapest.Value, chaser, InnerId) < bodies.First(b => b.Id == InnerId).SphereOfInfluenceRadius);
    }

    [Fact]
    public void A_planned_to_planet_shows_the_asap_option_however_it_was_chosen_and_a_moon_shows_in_plane()
    {
        Assert.Equal((true, false), TransferToolModel.VisibleOptions(hasBody: true, bodyIsPlanet: true));
        Assert.Equal((false, true), TransferToolModel.VisibleOptions(hasBody: true, bodyIsPlanet: false));
        Assert.Equal((false, true), TransferToolModel.VisibleOptions(hasBody: false, bodyIsPlanet: false));
        var bodies = SmallSystem();
        Assert.True(HohmannPlanner.IsPlanetOfStar(bodies, bodies.First(b => b.Id == InnerId)));
        Assert.False(HohmannPlanner.IsPlanetOfStar(bodies, bodies.First(b => b.Id == StarId)));
        var moon = new BodyRecord(9, 1e10, 1e6, HomeId, 1e5, new BodyEphemeris(About(1e7, 0.0, 0.0, 0.0, HomeId)));
        Assert.False(HohmannPlanner.IsPlanetOfStar(bodies.Append(moon).ToArray(), moon));
    }

    /// <summary>How far the target is from the craft at the plan's arrival time when the craft flies the planned burn (two-body about the star, no sphere changes on the way).</summary>
    private static double ArrivalDistance(IReadOnlyList<BodyRecord> bodies, HohmannPlanToBodyResult plan, RailsVessel chaser, int targetId)
    {
        var node = plan.Node1;
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var atBurn = new RailsVessel(chaser.DominantBodyId, TwoBody.ElementsFromState(bodies.First(b => b.Id == chaser.DominantBodyId).Mu, TwoBody.StateFromElements(bodies.First(b => b.Id == chaser.DominantBodyId).Mu, chaser.Elements, node.UniversalTime), node.UniversalTime, chaser.DominantBodyId), node.UniversalTime);
        var after = RailsPropagator.ApplyImpulsiveDeltaVLocal(atBurn, bodies, pos, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, vel);
        var star = bodies.First(b => b.Id == chaser.DominantBodyId);
        var target = bodies.First(b => b.Id == targetId);
        var arrival = plan.Node2.UniversalTime;
        return (TwoBody.StateFromElements(star.Mu, after.Elements, arrival).Position - TwoBody.StateFromElements(star.Mu, target.Ephemeris!.Value.Elements, arrival).Position).Magnitude;
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData(1.0, 0.0)]
    [InlineData(3.0, 0.0)]
    [InlineData(1.0, 0.3)]
    [InlineData(4.0, 0.12)]
    public void Stock_star_orbit_overlapping_the_innermost_planets_orbit_plans_a_cheap_transfer(double anomalyOffset, double craftInclinationRadians)
    {
        if (KspCorpus.KspDataDirectory == null)
            return;
        var (all, home, inner) = StockInnerSystem();
        var star = all.First(b => b.ParentId is null);
        var planet = inner.Ephemeris!.Value.Elements;
        // The owner's craft: a star orbit of about 4.3 by 6.4 Gm, nearly the planet's own but a little outside it (100 Mm in semi-major axis), elsewhere along it, in its plane or tilted to it.
        var craft = planet with { SemiMajorAxis = planet.SemiMajorAxis + 1.0e8, MeanAnomaly = planet.MeanAnomaly + anomalyOffset, Epoch = 0.0, BodyRefId = star.Id };
        if (craftInclinationRadians > 0.0)
            craft = craft with { Inclination = craftInclinationRadians };
        var chaser = new RailsVessel(star.Id, craft, 0.0);
        foreach (var asap in new[] { false, true })
        {
            var sw = Stopwatch.StartNew();
            Assert.True(HohmannPlanner.TryPlanToBody(chaser, all, inner.Id, out var plan, out var failure, asap: asap), failure);
            var ms = sw.Elapsed.TotalMilliseconds;
            var node = plan!.Value.Node1;
            var dv = Dv(node);
            var miss = ArrivalDistance(all, plan.Value, chaser, inner.Id);
            _output.WriteLine($"anomaly +{anomalyOffset} incl {craftInclinationRadians} asap {asap}: node +{node.UniversalTime / 86400.0:F1} d, dv {dv:F0} m/s, arrival +{plan.Value.Node2.UniversalTime / 86400.0:F1} d, miss at arrival {miss:F0} m (sphere {inner.SphereOfInfluenceRadius:F0}), {ms:F0} ms");
            Assert.True(dv < 1000.0, $"dv {dv:F0} m/s");
            // Plan 1590: the aim is off the centre by the offset that gives a safe periapsis, and a slow arrival's encounter is not at the planned arrival time, so the distance then can be larger than the
            // sphere (23.7 Mm of 9.6 Mm for the third case): what has to hold is the drawn encounter.
            Assert.True(miss < inner.SphereOfInfluenceRadius || EncounterPatch(all, plan.Value, chaser, inner.Id) is not null, $"miss {miss:F0} m and no encounter drawn");
        }
    }

    private static OrbitLineQuery Query(DemoFreePlaySession session, int focusBodyId)
    {
        var q = OrbitLineQuery.Default;
        q.Origin = session.World.BodyPositions[focusBodyId];
        q.FocusBodyId = focusBodyId;
        q.FocusBodyRadiusMetres = 6.0e5;
        q.HasCraftFocus = true;
        q.MapView = true;
        q.OrbitMetres = 1e8;
        q.VesselIndex = 0;
        q.Plan = session.ManoeuvrePlan;
        return q;
    }
}
