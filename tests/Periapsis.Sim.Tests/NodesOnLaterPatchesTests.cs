// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Tests;
using Periapsis.Mod.AlarmClock;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1562: a manoeuvre node on a later patch of the path (the encounter with a moon, an orbit of the star after an escape) sits on that patch about its own body, a plan on a star orbit is
/// cheap, and the periapsis alarm finds the apsis of the patch the path goes on to.
/// </summary>
public class NodesOnLaterPatchesTests
{
    private const int StarId = 10;
    private const int HomeId = 20;
    private const int MoonId = 30;
    private const double StarMu = 1.17e18;
    private const double HomeMu = 3.5316e12;
    private const double MoonMu = 6.5138e10;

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
        BODY
        {
            id = 30
            name = Moon
            mu = 6.5138e10
            radius = 200000
            soi = 2.43e6
            parent = 20
            sma = 1.2e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 1.7
            epoch = 0
        }
        BODY
        {
            id = 40
            name = Other
            mu = 8.2e10
            radius = 200000
            soi = 8.5e7
            parent = 10
            sma = 2.0e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 2.0
            epoch = 0
        }
        BODY
        {
            id = 50
            name = Giant
            mu = 2.8e14
            radius = 5.8e7
            soi = 1.5e9
            parent = 10
            sma = 4.0e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 4.0
            epoch = 0
        }
        """;

    private static DemoFreePlaySession Session() =>
        TestCraftHelper.CreateSession(bodyId: HomeId, altitudeAboveSurface: 100_000, bodiesConfigText: Bodies, spawnOnPad: false);

    private static BodyRecord Body(DemoFreePlaySession session, int id) => session.World.Bodies.First(b => b.Id == id);

    private static OrbitLineQuery Query(DemoFreePlaySession session, int focusBodyId)
    {
        var q = OrbitLineQuery.Default;
        q.Origin = Vec3.Zero;
        q.FocusBodyId = focusBodyId;
        q.FocusBodyRadiusMetres = Body(session, focusBodyId).EquatorialRadius ?? 0.0;
        q.HasCraftFocus = true;
        q.MapView = true;
        q.OrbitMetres = 1e7;
        q.VesselIndex = 0;
        q.Plan = session.ManoeuvrePlan;
        return q;
    }

    /// <summary>An ellipse about home out to the moon's orbit, its phase searched until the path meets the moon's sphere of influence in transit.</summary>
    private static ForwardOrbitPath.Patch PutOnEncounterPath(DemoFreePlaySession session) => PutOnEncounterPath(session, out _);

    private static ForwardOrbitPath.Patch PutOnEncounterPath(DemoFreePlaySession session, out ForwardOrbitPath.Result found)
    {
        var ut = session.UniversalTime;
        for (var k = 0; k < 400; k++)
        {
            var mean = k * 2.0 * System.Math.PI / 400.0;
            var el = new OrbitalElements(6.35e6, 0.8898, 0.0, 0.0, 0.0, mean, ut, HomeId);
            var vessel = new RailsVessel(HomeId, el, ut, "Transit");
            var path = ForwardOrbitPath.Sample(vessel, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities, ut, 400, 600_000.0);
            if (path.NextBodyId == MoonId && path.Patches.Count >= 1 && path.Patches[0].BodyId == MoonId && path.Patches[0].Points.Count >= 20)
            {
                session.World.ReplaceVessel(0, vessel);
                found = path;
                return path.Patches[0];
            }
        }
        throw new InvalidOperationException("no phase meets the moon");
    }

    /// <summary>An escape hyperbola about home, turned until its path leaves home's sphere without meeting the moon's; <paramref name="meanAnomaly"/> past 0 is after its periapsis.</summary>
    private static ForwardOrbitPath.Result PutOnEscapePath(DemoFreePlaySession session, double meanAnomaly)
    {
        var ut = session.UniversalTime;
        for (var k = 0; k < 72; k++)
        {
            var omega = k * 2.0 * System.Math.PI / 72.0;
            var el = new OrbitalElements(-2_000_000.0, 1.5, 0.0, 0.0, omega, meanAnomaly, ut, HomeId);
            var vessel = new RailsVessel(HomeId, el, ut, "Escape");
            var path = ForwardOrbitPath.Sample(vessel, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities, ut, 400, 600_000.0);
            if (path.NextBodyId == StarId && path.Patches.Count >= 1 && path.Patches[0].BodyId == StarId)
            {
                session.World.ReplaceVessel(0, vessel);
                return path;
            }
        }
        throw new InvalidOperationException("no direction leaves home's sphere clear of the moon");
    }

    private static double MidUt(ForwardOrbitPath.Patch patch) => 0.5 * (patch.Points[0].Ut + patch.Points[^1].Ut);

    [Theory]
    [InlineData(MoonId)]
    [InlineData(HomeId)]
    public void A_node_on_the_encounter_patch_is_in_the_moons_sphere_and_on_the_drawn_path(int focus)
    {
        var session = Session();
        var patch = PutOnEncounterPath(session, out var path);
        var ut = MidUt(patch);
        Assert.True(session.TryAddManoeuvreNodeAtUt(ut, out var reason), reason);

        // The state before the burn is in the moon's sphere, at the place the patch has at that time.
        var vessel = session.World.Vessels[0].Vessel;
        var states = session.ManoeuvrePlan.GetChainedStates(vessel, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities)!;
        Assert.Equal(MoonId, states[1].DominantBodyId);
        var onPatch = OrbitLines.NodePosition(patch.Points, ut);
        var fromChain = TwoBody.StateFromElements(MoonMu, states[1].Elements, ut).Position;
        Assert.True((onPatch - fromChain).Magnitude < 0.02 * onPatch.Magnitude + 1000.0, $"the planned orbit starts {(onPatch - fromChain).Magnitude:F0} m off the patch");

        // The node's dot is where the vessel will be, as the map draws the path: about the moon where it is now when the moon is focused, else where the path meets it.
        var homeNow = session.World.BodyPositions[HomeId];
        var moonNow = session.World.BodyPositions[MoonId];
        var expected = focus == MoonId
            ? moonNow + fromChain
            : homeNow + path.Current[^1].Relative - patch.Points[0].Relative + fromChain;
        var set = new OrbitLines().Sample(session.World, Query(session, focus));
        var marker = Assert.Single(set.NodeMarkers);
        var off = (marker.Position - expected).Magnitude;
        Assert.True(off < 0.03 * Body(session, MoonId).SphereOfInfluenceRadius, $"the node is {off:F0} m off the path (focus {focus})");

        // The planned orbit's line starts there too (its first point is the node).
        var ghost = set.Lines.First(l => l.Kind == OrbitLineKind.GhostCurrent);
        Assert.True((ghost.Points[0] - marker.Position).Magnitude < 0.03 * Body(session, MoonId).SphereOfInfluenceRadius, "the planned orbit does not start at the node");
        Assert.Equal(MoonId, ghost.AttractorId);
    }

    [Fact]
    public void A_node_after_an_escape_is_on_the_orbit_of_the_star_and_the_path_after_it_is_the_same_orbit_with_the_burn()
    {
        var session = Session();
        var path = PutOnEscapePath(session, 0.0);
        var vessel = session.World.Vessels[0].Vessel;
        var star = path.Patches[0];
        var ut = star.EntryUt + 5.0e6;
        Assert.True(session.TryAddManoeuvreNodeAtUt(ut, out var reason), reason);

        // Carried over the sphere change: the state is about the star, on the conic the sampled path gives there.
        var states = session.ManoeuvrePlan.GetChainedStates(vessel, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities)!;
        Assert.Equal(StarId, states[1].DominantBodyId);
        var expected = TwoBody.StateFromElements(StarMu, star.Elements, ut).Position;
        var got = TwoBody.StateFromElements(StarMu, states[1].Elements, ut).Position;
        Assert.True((expected - got).Magnitude < 1.0e-4 * expected.Magnitude, $"{(expected - got).Magnitude:F0} m from the sampled patch");

        // The node's dot and the planned orbit's first point are on the star patch as drawn.
        var set = new OrbitLines().Sample(session.World, Query(session, HomeId));
        var marker = Assert.Single(set.NodeMarkers);
        var later = Assert.Single(set.PickPaths, p => p.Index == 0 && p.Later && p.AttractorId == StarId);
        var onLine = later.Centre + OrbitLines.NodePosition(later.Points, ut);
        Assert.True((marker.Position - onLine).Magnitude < 1.0e-3 * onLine.Magnitude + 1.0e5, $"the node is {(marker.Position - onLine).Magnitude:F0} m off the star patch's line");
    }

    [Fact]
    public void The_propagation_keeps_the_conic_when_no_sphere_changes_on_a_star_orbit()
    {
        var session = Session();
        var ut = session.UniversalTime;
        var el = new OrbitalElements(1.6e10, 0.1, 0.0, 0.0, 0.0, 0.0, ut, StarId);
        var vessel = new RailsVessel(StarId, el, ut, "Solar");
        var period = TwoBody.Period(StarMu, 1.6e10);
        var at = PatchedPropagation.Propagate(vessel, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities, ut + 0.5 * period);
        Assert.Equal(StarId, at.DominantBodyId);
        Assert.Equal(ut + 0.5 * period, at.UniversalTime, 3);
        Assert.Equal(el.SemiMajorAxis, at.Elements.SemiMajorAxis, 3);
    }

    [Fact]
    public void A_node_is_placed_on_a_later_patch_of_a_bound_orbit_that_meets_the_moon()
    {
        var session = Session();
        var patch = PutOnEncounterPath(session);
        // Before the change this node sat on the home conic at the encounter's time, a moon-travel off the path.
        Assert.True(session.TryAddManoeuvreNodeAtUt(patch.Points[0].Ut + 60.0, out var reason), reason);
        Assert.Single(session.ManoeuvrePlan.Nodes);
    }

    [Fact]
    public void The_periapsis_alarm_follows_the_path_to_the_star_orbit_when_the_vessels_own_orbit_is_past_it()
    {
        var session = Session();
        var now = session.UniversalTime;
        // Past the periapsis of an escape hyperbola: the vessel's own conic has none ahead.
        var path = PutOnEscapePath(session, 1.0);
        var vessel = session.World.Vessels[0].Vessel;
        Assert.Null(Periapsis.Sim.Transfer.OrbitEvents.NextApsisUt(vessel.Elements, HomeMu, now, apoapsis: false));
        var star = path.Patches[0];

        var ut = session.PredictedApsisUt(DemoFreePlaySession.PrimaryVesselIndex, apoapsis: false);
        Assert.NotNull(ut);
        Assert.True(ut > star.EntryUt, $"{ut} is not on the star patch, which starts at {star.EntryUt}");
        var alarm = session.AddApsisAlarm(DemoFreePlaySession.PrimaryVesselIndex, apoapsis: false, 60.0, out var reason);
        Assert.True(alarm is not null, reason);
    }

    [Fact]
    public void The_periapsis_alarm_on_a_star_orbit_is_the_orbits_own()
    {
        var session = Session();
        var now = session.UniversalTime;
        var el = new OrbitalElements(1.6e10, 0.1, 0.0, 0.0, 0.0, 2.0, now, StarId);
        session.World.ReplaceVessel(0, new RailsVessel(StarId, el, now, "Solar"));
        var ut = session.PredictedApsisUt(DemoFreePlaySession.PrimaryVesselIndex, apoapsis: false);
        Assert.NotNull(ut);
        var expected = Periapsis.Sim.Transfer.OrbitEvents.NextApsisUt(el, StarMu, now, apoapsis: false)!.Value;
        Assert.Equal(expected, ut!.Value, 3);
    }
}
