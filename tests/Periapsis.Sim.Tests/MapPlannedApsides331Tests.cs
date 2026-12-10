// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 331: the periapsis and apoapsis markers of the orbit after a manoeuvre node, against values worked out by hand.</summary>
public class MapPlannedApsides331Tests
{
    private const int StarId = 1;
    private const int HomeId = 2;
    private const double HomeMu = 3.5316e12;
    private const double HomeRadius = 600_000.0;
    private static readonly Vec3 HomeCentre = new(1.0e9, 4.0e8, 0.0);

    private static OrbitalElements Elements(double a, double e, int body = HomeId) =>
        new(a, e, 0.0, 0.0, 0.0, 0.0, 0.0, body);

    private static SimWorld HomeWorld(RailsVessel vessel)
    {
        var bodies = new[]
        {
            new BodyRecord(StarId, 1.17e18, 1e15, null, 2.6e8),
            new BodyRecord(HomeId, HomeMu, 8.4e7, StarId, HomeRadius, new BodyEphemeris(Elements(1.35e10, 0.0, StarId))),
        };
        var positions = new Dictionary<int, Vec3> { [StarId] = Vec3.Zero, [HomeId] = HomeCentre };
        var world = new SimWorld(bodies, positions, 0.0);
        world.AddVessel(vessel);
        return world;
    }

    private static OrbitLineQuery Query(ManoeuvrePlan plan)
    {
        var q = OrbitLineQuery.Default;
        q.Origin = HomeCentre;
        q.FocusBodyId = HomeId;
        q.FocusBodyRadiusMetres = HomeRadius;
        q.HasCraftFocus = true;
        q.MapView = true;
        q.OrbitMetres = 2.0e6;
        q.VesselIndex = 0;
        q.Plan = plan;
        return q;
    }

    [Fact]
    public void A_100_m_s_prograde_node_on_a_circular_orbit_marks_the_new_periapsis_at_the_node_and_the_vis_viva_apoapsis()
    {
        // Circular orbit of radius 700 km, node at 1000 s with +100 m/s prograde. By hand: v = sqrt(mu / r) = 2246.14 m/s, v' = 2346.14 m/s,
        // a' = 1 / (2 / r - v'^2 / mu) = 770,097.1 m: the periapsis stays at the node (radius 700 km, 100 km above the surface), the apoapsis radius is 2a' - r = 840,194.3 m,
        // 240,194.3 m above the surface, on the far side of the body from the periapsis.
        const double r = 700_000.0;
        var vessel = new RailsVessel(HomeId, Elements(r, 0.0), 0.0);
        var world = HomeWorld(vessel);
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(1000.0, 100.0, 0.0, 0.0, 0.0, Elements(r, 0.0), out _));
        var set = new OrbitLines().Sample(world, Query(plan));

        // The chained states start at the live vessel and hold the orbit after the node (a' = 770,097.1 m by the same vis-viva).
        var states = plan.GetChainedStates(vessel, world.Bodies, world.BodyPositions, world.BodyVelocities);
        Assert.NotNull(states);
        Assert.Equal(2, states!.Count);
        Assert.Equal(r, states[0].Elements.SemiMajorAxis, 6);
        Assert.True(System.Math.Abs(states[1].Elements.SemiMajorAxis - 770_097.1) < 5.0, $"a = {states[1].Elements.SemiMajorAxis}");
        var viaStates = plan.GetChainedSegments(states, world.Bodies, world.BodyPositions, world.BodyVelocities, 200);
        var direct = plan.GetChainedSegments(vessel, world.Bodies, world.BodyPositions, world.BodyVelocities, 200);
        Assert.NotNull(viaStates);
        Assert.NotNull(direct);
        Assert.Equal(direct!.Count, viaStates!.Count);
        Assert.Equal(direct[0].Current.Count, viaStates[0].Current.Count);

        var pe = Assert.Single(set.PlannedMarkers, m => m.Kind == OrbitMarkerKind.Periapsis);
        var ap = Assert.Single(set.PlannedMarkers, m => m.Kind == OrbitMarkerKind.Apoapsis);
        Assert.Equal(0, pe.NodeIndex);
        Assert.Equal(0, ap.NodeIndex);
        Assert.Equal(100_000.0, pe.AltitudeMetres, 0);
        Assert.True(System.Math.Abs(ap.AltitudeMetres - 240_194.3) < 5.0, $"apoapsis altitude {ap.AltitudeMetres}");
        Assert.Equal("Pe 100.0 km", pe.Label);
        Assert.Equal("Ap 240.2 km", ap.Label);

        // The markers are positions from the set's origin (the focus, here the body): the periapsis is where the node is, the apoapsis opposite.
        var node = Assert.Single(set.NodeMarkers);
        Assert.True((pe.Position - node.Position).Magnitude < 0.005 * r, $"periapsis {pe.Position} vs the node {node.Position}");
        Assert.Equal(-1.0, Vec3.Dot(pe.Position.Normalized, ap.Position.Normalized), 6);
        Assert.Equal(r, pe.Position.Magnitude, 0);
        Assert.True(System.Math.Abs(ap.Position.Magnitude - 840_194.3) < 5.0, $"apoapsis radius {ap.Position.Magnitude}");

        // The vessel's own (circular) orbit still has its own two markers, and they are not the planned ones.
        Assert.Equal(2, set.Markers.Count);
        Assert.All(set.Markers, m => Assert.Equal(-1, m.NodeIndex));
    }

    [Fact]
    public void A_node_that_changes_nothing_adds_no_markers_over_those_of_the_orbit_before_it()
    {
        // An ellipse (a = 1,000 km, e = 0.2: periapsis radius 800 km, apoapsis 1,200 km) and a node with no delta-v: the orbit after it is the same orbit, so its markers would sit on the
        // vessel's own. A second node that does burn adds its own.
        var elements = Elements(1_000_000.0, 0.2);
        var world = HomeWorld(new RailsVessel(HomeId, elements, 0.0));
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(500.0, 0.0, 0.0, 0.0, 0.0, elements, out _));
        var set = new OrbitLines().Sample(world, Query(plan));
        Assert.Equal(2, set.Markers.Count);
        Assert.Empty(set.PlannedMarkers);

        Assert.True(plan.TryAddNode(1500.0, 50.0, 0.0, 0.0, 0.0, elements, out _));
        set = new OrbitLines().Sample(world, Query(plan));
        Assert.Equal(2, set.Markers.Count);
        Assert.Equal(2, set.PlannedMarkers.Count);
        Assert.All(set.PlannedMarkers, m => Assert.Equal(1, m.NodeIndex));
    }

    private static OrbitalElements Tilted(double a, double e, double inclination) =>
        new(a, e, inclination, 0.0, 0.0, 0.0, 0.0, HomeId);

    [Fact]
    public void Plan1427_without_a_target_the_orbit_after_a_node_has_equator_nodes_and_its_inclination()
    {
        // Circular equatorial orbit; a normal burn of v*tan(i) turns the plane by i = atan(dv / v) (by hand: v = 2246.14 m/s, dv = 400 -> 10.10 degrees).
        const double r = 700_000.0;
        var world = HomeWorld(new RailsVessel(HomeId, Elements(r, 0.0), 0.0));
        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(1000.0, 0.0, 400.0, 0.0, 0.0, Elements(r, 0.0), out _));
        var set = new OrbitLines().Sample(world, Query(plan));
        var an = Assert.Single(set.PlannedMarkers, m => m.Kind == OrbitMarkerKind.AscendingNode);
        var dn = Assert.Single(set.PlannedMarkers, m => m.Kind == OrbitMarkerKind.DescendingNode);
        Assert.Equal(0, an.NodeIndex);
        Assert.Equal("AN 10°", an.Label);
        Assert.Equal("DN 10°", dn.Label);
        // On the equator (z = 0), opposite sides of the body.
        Assert.True(System.Math.Abs(an.Position.Z) < 1.0 && System.Math.Abs(dn.Position.Z) < 1.0);
        Assert.Equal(-1.0, Vec3.Dot(an.Position.Normalized, dn.Position.Normalized), 6);
        // The vessel's own equatorial orbit has no nodes.
        Assert.DoesNotContain(set.Markers, m => m.Kind == OrbitMarkerKind.AscendingNode);
    }

    [Fact]
    public void Plan1427_with_a_target_the_nodes_and_inclination_are_those_of_the_orbit_after_the_node_against_the_target()
    {
        // The target flies the equatorial plane too; the vessel starts 10 degrees off it. A normal burn that cancels it leaves a planned orbit coplanar with the target (no nodes);
        // a burn that doubles the tilt shows about 20 degrees against the target, and the nodes are on the line the two planes share.
        const double r = 700_000.0;
        var world = HomeWorld(new RailsVessel(HomeId, Tilted(r, 0.0, 10.0 * System.Math.PI / 180.0), 0.0));
        world.AddVessel(new RailsVessel(HomeId, Elements(r + 50_000.0, 0.0), 0.0));
        var query = Query(new ManoeuvrePlan());
        query.TargetVessel = 1;

        var plan = new ManoeuvrePlan();
        Assert.True(plan.TryAddNode(1000.0, 0.0, 0.0, 0.0, 0.0, world.Vessels[0].Vessel.Elements, out _));
        query.Plan = plan;
        var set = new OrbitLines().Sample(world, query);
        // The relative nodes of the vessel's own orbit are there (10 degrees); a node with no burn adds none of its own.
        Assert.Contains(set.Markers, m => m.Kind == OrbitMarkerKind.AscendingNode && m.Label == "AN 10°");
        Assert.DoesNotContain(set.PlannedMarkers, m => m.Kind == OrbitMarkerKind.AscendingNode);

        var tilting = new ManoeuvrePlan();
        Assert.True(tilting.TryAddNode(1000.0, 0.0, 400.0, 0.0, 0.0, world.Vessels[0].Vessel.Elements, out _));
        query.Plan = tilting;
        set = new OrbitLines().Sample(world, query);
        var planned = Assert.Single(set.PlannedMarkers, m => m.Kind == OrbitMarkerKind.AscendingNode);
        Assert.Equal(0, planned.NodeIndex);
        Assert.StartsWith("AN ", planned.Label);
        Assert.NotEqual("AN 10°", planned.Label);
        Assert.True(System.Math.Abs(planned.Position.Z) < 1.0, "on the target's (equatorial) plane");
    }
}