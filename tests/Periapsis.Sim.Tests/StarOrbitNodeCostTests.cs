// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using Periapsis.Data.Tests;
using Periapsis.Mod.AlarmClock;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1574: a coasting vessel on the star's orbit just past the home body's sphere, with a manoeuvre node for a transfer to an inner planet: what each per-frame or per-few-tenths
/// ask of the session costs, and that the cached answers follow a change.
/// </summary>
[Trait("Tier", "Install")]
public class StarOrbitNodeCostTests
{
    private readonly ITestOutputHelper _output;

    public StarOrbitNodeCostTests(ITestOutputHelper output) => _output = output;

    /// <summary>The stock system, a vessel on the home body's own star orbit a little wider and 1.2 sphere radii behind it, and the transfer tool's node to the planet of order <paramref name="rank"/> from the inside.</summary>
    private static (DemoFreePlaySession Session, int HomeId, int TargetId) StarOrbitWithTransferNode(int rank)
    {
        var data = KspCorpus.KspDataDirectory!;
        var catalogue = InstallCache.BodiesFromInstall(data);
        var text = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, data);
        var all = Periapsis.Sim.Config.BodyCatalogueConfig.Parse(text).ToList();
        var star = all.First(b => b.ParentId is null);
        var planets = all.Where(b => b.ParentId == star.Id && b.Ephemeris is not null).OrderBy(b => b.Ephemeris!.Value.Elements.SemiMajorAxis).ToList();
        var home = planets.OrderBy(b => System.Math.Abs(b.Ephemeris!.Value.Elements.SemiMajorAxis - 1.36e10)).First();
        var session = TestCraftHelper.CreateSession(bodyId: home.Id, altitudeAboveSurface: 150_000, bodiesConfigText: text, spawnOnPad: false);
        var ut = session.UniversalTime;
        var h = home.Ephemeris!.Value.Elements;
        var behind = 1.2 * home.SphereOfInfluenceRadius / h.SemiMajorAxis;
        var el = new OrbitalElements(h.SemiMajorAxis * 1.0005, 0.001, h.Inclination, h.ArgumentOfPeriapsis, h.LongitudeOfAscendingNode, h.MeanAnomaly - behind, h.Epoch, star.Id);
        var state = TwoBody.StateFromElements(star.Mu, el, ut);
        session.World.ReplaceVessel(0, new RailsVessel(star.Id, TwoBody.ElementsFromState(star.Mu, state, ut, star.Id), ut, "Solar"));
        var target = planets[rank];
        if (!session.TryPlanHohmannTo(target.Id, out _, out _, out _))
        {
            // The tool found no window within one orbit: a retrograde node a quarter of the way round, the transfer's size.
            Assert.True(session.TryAddManoeuvreNodeAtUt(ut + 2.0e6, out var why), why);
            session.SetManoeuvreNodeDeltaV(-1500.0, 0.0, 0.0);
        }
        return (session, home.Id, target.Id);
    }

    private static OrbitLineQuery Query(DemoFreePlaySession session, int focusBodyId)
    {
        var q = OrbitLineQuery.Default;
        q.Origin = session.World.BodyPositions[focusBodyId];
        q.FocusBodyId = focusBodyId;
        q.FocusBodyRadiusMetres = 6.0e5;
        q.HasCraftFocus = true;
        q.MapView = true;
        q.OrbitMetres = 1e9;
        q.VesselIndex = 0;
        q.Plan = session.ManoeuvrePlan;
        return q;
    }

    private double Time(string name, Action action, int times = 5)
    {
        var sw = Stopwatch.StartNew();
        action();
        var first = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        for (var i = 1; i < times; i++)
            action();
        var rest = times > 1 ? sw.Elapsed.TotalMilliseconds / (times - 1) : 0.0;
        _output.WriteLine($"{name,-34} first {first,8:F2} ms   next mean {rest,8:F2} ms");
        return rest;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Measure_what_a_coasting_star_orbit_with_a_node_costs(int rank)
    {
        if (KspCorpus.KspDataDirectory == null)
            return;
        var (session, homeId, targetId) = StarOrbitWithTransferNode(rank);
        var plan = session.ManoeuvrePlan;
        _output.WriteLine($"target {targetId}, node {(plan.Nodes[0].UniversalTime - session.UniversalTime):F0} s ahead, dv {plan.Nodes[0].DeltaVPrograde:F0}");
        Time("GetChainedStates", () => plan.GetChainedStates(session.World.Vessels[0].Vessel, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities));
        Time("ManoeuvreNodeOrbitPeriod", () => session.ManoeuvreNodeOrbitPeriod(), 20);
        Time("LandingAids (forced)", () => { session.SetLandingMargins(25.0, 0.5); _ = session.LandingAids; });
        Time("OrbitLines.Sample (new)", () => new OrbitLines().Sample(session.World, Query(session, homeId)));
        var lines = new OrbitLines();
        Time("OrbitLines.Sample (kept)", () => { session.World.SetUniversalTime(session.World.UniversalTime + 0.02); lines.Sample(session.World, Query(session, homeId)); }, 20);
        Time("PredictedApsisUt", () => session.PredictedApsisUt(DemoFreePlaySession.PrimaryVesselIndex, apoapsis: false));
        session.SetTargetBody(targetId);
        Time("MapTargetApproaches", () => _ = session.MapTargetApproaches, 20);
        Time("BuildFlightHudSnapshot", () => session.BuildFlightHudSnapshot(), 20);
        // The navball asks for the node's direction twice a frame; the kept fold answers from the cache on a coasting path (the snapshot was 5 ms without it).
        Assert.True(session.ChainCache.Hits > 0);
        Time("StepFrame 1/30 s", () => session.StepFrame(1.0 / 30.0, 1.0), 20);
    }
}
