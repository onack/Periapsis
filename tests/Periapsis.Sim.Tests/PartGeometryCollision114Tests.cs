// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 114: vessels collide by their parts' boxes, not a bounding sphere. Pure geometry first (part boxes, the
/// separating-axis test, the vessel pair), then a session with two vessels in the physics bubble.
/// </summary>
public class PartGeometryCollision114Tests
{
    private static DragCube MakeCube(double x, double y, double z, Vec3? centre = null)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(1.0, 1.0, 1.0);
        var c = centre ?? Vec3.Zero;
        return new DragCube("Default", faces, new Data.Geometry.Vec3d(c.X, c.Y, c.Z), new Data.Geometry.Vec3d(x, y, z));
    }

    private static readonly Dictionary<string, DragCube> Cubes = new()
    {
        ["tank"] = MakeCube(1.25, 2.0, 1.25),
        ["probe"] = MakeCube(1.0, 1.0, 1.0),
        ["offset"] = MakeCube(1.0, 3.0, 2.0, new Vec3(0.3, -0.4, 0.2)),
    };

    private static CraftAssemblyPart Part(string id, string name, Vec3 position, Quat? rotation = null, string? parent = null) =>
        new(id, name, new Pose(position, rotation ?? Quat.Identity), 100.0, ParentInstanceId: parent);

    /// <summary>Five tanks stacked along assembly +Y (body +Z), 2 m apart, centre of mass in the middle one.</summary>
    private static CraftAssemblyPart[] Station() =>
        Enumerable.Range(0, 5).Select(i => Part("s" + i, "tank", new Vec3(0, 2.0 * i, 0))).ToArray();

    private static CraftAssemblyPart[] Probe() => [Part("p0", "probe", Vec3.Zero)];

    private static OrientedBox AxisAligned(Vec3 centre, Vec3 half) =>
        new(centre, Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, half);

    private static OrientedBox Rotated(Vec3 centre, Vec3 half, Quat q) =>
        new(centre, q.Rotate(Vec3.UnitX), q.Rotate(Vec3.UnitY), q.Rotate(Vec3.UnitZ), half);

    private static void AssertNear(Vec3 expected, Vec3 actual, double tolerance = 1e-9)
    {
        Assert.True((expected - actual).Magnitude < tolerance, $"expected {expected}, got {actual}");
    }

    // ---- PartBoxes ----

    [Theory]
    [InlineData(0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0)]
    [InlineData(1.1, -0.4, 2.0, 2.5, 0.6, 0.0, 0.8)]
    public void Lowest_box_corner_along_up_equals_the_resting_clearance(
        double ax, double ay, double az, double angle, double ux, double uy, double uz)
    {
        var parts = new[]
        {
            Part("a", "tank", Vec3.Zero),
            Part("b", "tank", new Vec3(1.0, 2.0, 0.5), Quat.FromAxisAngle(Vec3.UnitZ, 0.5)),
            Part("c", "offset", new Vec3(-1.0, -3.0, 0.0), Quat.FromAxisAngle(Vec3.UnitX, 1.1)),
        };
        var attitude = Quat.FromAxisAngle(new Vec3(ax, ay, az).Normalized, angle);
        var up = new Vec3(ux, uy, uz).Normalized;

        var boxes = VesselCollisionShape.PartBoxes(parts, Cubes, attitude);
        Assert.Equal(3, boxes.Count);

        var lowest = double.MaxValue;
        foreach (var pb in boxes)
        {
            var b = pb.Box;
            for (var sx = -1; sx <= 1; sx += 2)
                for (var sy = -1; sy <= 1; sy += 2)
                    for (var sz = -1; sz <= 1; sz += 2)
                    {
                        var corner = b.Centre + b.AxisX * (sx * b.HalfExtents.X) + b.AxisY * (sy * b.HalfExtents.Y)
                            + b.AxisZ * (sz * b.HalfExtents.Z);
                        lowest = System.Math.Min(lowest, Vec3.Dot(corner, up));
                    }
        }

        var clearance = VesselCollisionShape.BoxClearanceBelowCentre(parts, Cubes, attitude, up);
        Assert.NotNull(clearance);
        Assert.True(lowest < 0, "the fixture must have a box below the centre of mass");
        Assert.Equal(-lowest, clearance!.Value, 9);
    }

    [Fact]
    public void Part_without_a_cube_and_excluded_parts_are_left_out()
    {
        var parts = new[]
        {
            Part("a", "tank", Vec3.Zero),
            Part("b", "noCube", new Vec3(0, 2, 0)),
            Part("c", "tank", new Vec3(0, 4, 0)),
        };
        Assert.Equal(2, VesselCollisionShape.PartBoxes(parts, Cubes, Quat.Identity).Count);
        var excluded = new HashSet<string> { "c" };
        var kept = VesselCollisionShape.PartBoxes(parts, Cubes, Quat.Identity, excluded);
        Assert.Single(kept);
        Assert.Equal("a", kept[0].PartInstanceId);
        Assert.Empty(VesselCollisionShape.PartBoxes(parts, null, Quat.Identity));
        Assert.Empty(VesselCollisionShape.PartBoxes(null, Cubes, Quat.Identity));
    }

    [Fact]
    public void Box_axes_follow_the_assembly_to_body_basis()
    {
        var boxes = VesselCollisionShape.PartBoxes(Station(), Cubes, Quat.Identity);
        // Assembly +Y is body +Z: the 2 m side of a tank lies along Z, the 1.25 m sides along X and Y.
        var middle = boxes.Single(b => b.PartInstanceId == "s2").Box;
        AssertNear(Vec3.Zero, middle.Centre);
        var reachZ = System.Math.Abs(middle.AxisX.Z) * middle.HalfExtents.X
            + System.Math.Abs(middle.AxisY.Z) * middle.HalfExtents.Y
            + System.Math.Abs(middle.AxisZ.Z) * middle.HalfExtents.Z;
        Assert.Equal(1.0, reachZ, 9);
        AssertNear(new Vec3(0, 0, 4.0), boxes.Single(b => b.PartInstanceId == "s4").Box.Centre);
    }

    // ---- SAT ----

    [Fact]
    public void Aligned_boxes_overlapping_give_the_depth_and_a_normal_from_A_to_B_and_apart_or_touching_boxes_do_not_overlap()
    {
        var a = AxisAligned(Vec3.Zero, new Vec3(0.5, 0.5, 0.5));
        var b = AxisAligned(new Vec3(0.8, 0.0, 0.0), new Vec3(0.5, 0.5, 0.5));
        Assert.True(OrientedBoxCollision.TryIntersect(a, b, out var depth, out var normal));
        Assert.Equal(0.2, depth, 9);
        AssertNear(Vec3.UnitX, normal);

        Assert.True(OrientedBoxCollision.TryIntersect(b, a, out var depthBack, out var normalBack));
        Assert.Equal(0.2, depthBack, 9);
        AssertNear(-Vec3.UnitX, normalBack);

        // Apart by 1.1 m: no overlap, zero depth. Touching at 1.0 m is not overlapping either.
        var apart = AxisAligned(new Vec3(1.1, 0.0, 0.0), new Vec3(0.5, 0.5, 0.5));
        Assert.False(OrientedBoxCollision.TryIntersect(a, apart, out var depthApart, out var normalApart));
        Assert.Equal(0.0, depthApart, 12);
        AssertNear(Vec3.Zero, normalApart);

        var touching = AxisAligned(new Vec3(1.0, 0.0, 0.0), new Vec3(0.5, 0.5, 0.5));
        Assert.False(OrientedBoxCollision.TryIntersect(a, touching, out _, out _));
    }

    [Fact]
    public void Axis_of_least_penetration_wins()
    {
        var a = AxisAligned(Vec3.Zero, new Vec3(1.0, 1.0, 1.0));
        var b = AxisAligned(new Vec3(1.7, 0.1, -1.9), new Vec3(1.0, 1.0, 1.0));
        Assert.True(OrientedBoxCollision.TryIntersect(a, b, out var depth, out var normal));
        Assert.Equal(0.1, depth, 9);
        AssertNear(-Vec3.UnitZ, normal);
    }

    [Fact]
    public void Box_turned_45_degrees_overlaps_and_separates_at_its_diagonal_reach()
    {
        var turn = Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 4.0);
        var half = new Vec3(0.5, 0.5, 0.5);
        var reach = 0.5 * System.Math.Sqrt(2.0);

        var overlapping = Rotated(new Vec3(1.15, 0, 0), half, turn);
        Assert.True(OrientedBoxCollision.TryIntersect(AxisAligned(Vec3.Zero, half), overlapping, out var depth, out var normal));
        Assert.Equal(0.5 + reach - 1.15, depth, 9);
        AssertNear(Vec3.UnitX, normal);

        var clear = Rotated(new Vec3(0.5 + reach + 0.01, 0, 0), half, turn);
        Assert.False(OrientedBoxCollision.TryIntersect(AxisAligned(Vec3.Zero, half), clear, out _, out _));

        // Diagonal neighbours touching only along an edge: inside each other's half-diagonal sphere, not overlapping.
        var offDiagonal = new Vec3(1.0, 1.0, 0.0);
        Assert.False(OrientedBoxCollision.TryIntersect(
            AxisAligned(Vec3.Zero, half), AxisAligned(offDiagonal, half), out _, out _));
    }

    [Fact]
    public void Crossing_bars_collide_on_an_edge_edge_axis()
    {
        // Two thin bars with diamond cross-sections: one along X, one along Y, the second raised along Z. The
        // least penetration is along the cross product of the two bars, which neither box has as a face axis.
        var barX = Rotated(Vec3.Zero, new Vec3(2.0, 0.1, 0.1), Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 4.0));
        var barY = Rotated(new Vec3(0, 0, 0.2), new Vec3(0.1, 2.0, 0.1), Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 4.0));
        Assert.True(OrientedBoxCollision.TryIntersect(barX, barY, out var depth, out var normal));
        Assert.Equal(2.0 * 0.1 * System.Math.Sqrt(2.0) - 0.2, depth, 9);
        AssertNear(Vec3.UnitZ, normal);

        var raised = Rotated(new Vec3(0, 0, 0.3), new Vec3(0.1, 2.0, 0.1), Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 4.0));
        Assert.False(OrientedBoxCollision.TryIntersect(barX, raised, out _, out _));
    }

    [Fact]
    public void Parallel_edges_are_not_axes()
    {
        // Identical orientation: every edge cross product is zero and must be skipped, not normalised.
        var a = AxisAligned(Vec3.Zero, new Vec3(1, 1, 1));
        var b = AxisAligned(new Vec3(0.5, 0.2, 0.1), new Vec3(1, 1, 1));
        Assert.True(OrientedBoxCollision.TryIntersect(a, b, out var depth, out var normal));
        Assert.False(double.IsNaN(depth));
        Assert.Equal(1.0, normal.Magnitude, 9);
    }

    // ---- Vessel pair ----

    private static PhysicsState At(Vec3 position, double mass = 100.0, Vec3? velocity = null) =>
        new(2, position, velocity ?? Vec3.Zero, 0.0, mass);

    private static bool Compute(
        PhysicsState a, CraftAssemblyPart[] partsA, PhysicsState b, CraftAssemblyPart[] partsB,
        out Vec3 positionA, out Vec3 velocityA, out Vec3 positionB, out Vec3 velocityB,
        ISet<string>? skipA = null, ISet<string>? skipB = null)
    {
        var boxesA = VesselCollisionShape.PartBoxes(partsA, Cubes, Quat.Identity);
        var boxesB = VesselCollisionShape.PartBoxes(partsB, Cubes, Quat.Identity);
        return VesselPartCollision.TryCompute(
            a, b, boxesA, boxesB,
            VesselActivationRanges.CollisionRadius(partsA), VesselActivationRanges.CollisionRadius(partsB),
            skipA, skipB, out positionA, out velocityA, out positionB, out velocityB);
    }

    [Fact]
    public void Probe_beside_a_station_inside_the_old_sphere_gets_no_contact()
    {
        var station = Station();
        var probe = Probe();
        var a = At(Vec3.Zero, 5000.0);
        var b = At(new Vec3(3.0, 0.0, 0.0), 100.0);

        // The old sphere test does push it: the probe is inside the station's 4 m ball.
        Assert.True(VesselActivationRanges.TryComputeSphereCollision(
            a, b, VesselActivationRanges.CollisionRadius(station), VesselActivationRanges.CollisionRadius(probe),
            out _, out _, out _, out _));

        Assert.False(Compute(a, station, b, probe, out var pa, out var va, out var pb, out var vb));
        AssertNear(Vec3.Zero, pa);
        AssertNear(Vec3.Zero, va);
        AssertNear(Vec3.Zero, pb);
        AssertNear(Vec3.Zero, vb);
    }

    [Fact]
    public void Probe_inside_a_tank_is_pushed_out_along_the_tank_side_normal()
    {
        var station = Station();
        var probe = Probe();
        // The probe box (half 0.5) against the tank side (half 0.625): 1.0 m apart overlaps by 0.125.
        var a = At(Vec3.Zero, 5000.0);
        var b = At(new Vec3(1.0, 0.0, 0.0), 100.0, new Vec3(-0.5, 0.0, 0.0));

        Assert.True(Compute(a, station, b, probe, out var pa, out var va, out var pb, out var vb));

        // The two position corrections together close the overlap, along +X for B and -X for A, split by inverse mass.
        Assert.Equal(0.125, (pb - pa).Magnitude, 9);
        AssertNear(Vec3.UnitX, (pb - pa).Normalized);
        Assert.True(pb.Magnitude > pa.Magnitude * 10, "the light probe moves, the heavy station barely does");

        // The closing speed along the normal is bounced with restitution 0.15.
        var closingAfter = Vec3.Dot((new Vec3(-0.5, 0, 0) + vb) - va, Vec3.UnitX);
        Assert.Equal(0.15 * 0.5, closingAfter, 9);
    }

    [Fact]
    public void Probe_moving_away_inside_a_tank_is_pushed_out_but_gets_no_impulse()
    {
        var a = At(Vec3.Zero, 5000.0);
        var b = At(new Vec3(1.0, 0.0, 0.0), 100.0, new Vec3(0.5, 0.0, 0.0));
        Assert.True(Compute(a, Station(), b, Probe(), out _, out var va, out _, out var vb));
        AssertNear(Vec3.Zero, va);
        AssertNear(Vec3.Zero, vb);
    }

    [Fact]
    public void Two_parallel_long_craft_one_metre_apart_are_pushed_apart_and_a_1_5_metre_gap_does_not_touch()
    {
        var a = At(Vec3.Zero, 1000.0);
        var b = At(new Vec3(1.0, 0.0, 0.0), 1000.0);
        Assert.True(Compute(a, Station(), b, Station(), out var pa, out _, out var pb, out _));
        // Boxes are 1.25 m wide: 0.25 m of overlap, shared equally by equal masses.
        AssertNear(new Vec3(-0.125, 0, 0), pa, 1e-9);
        AssertNear(new Vec3(0.125, 0, 0), pb, 1e-9);

        var gapped = At(new Vec3(1.5, 0.0, 0.0), 1000.0);
        Assert.False(Compute(a, Station(), gapped, Station(), out _, out _, out _, out _));
    }

    [Fact]
    public void Skipped_parts_do_not_collide()
    {
        var a = At(Vec3.Zero, 5000.0);
        var b = At(new Vec3(1.0, 0.0, 0.0), 100.0);
        // Probe inside a tank, but both the tank and the probe are skipped (a docking port and its parent).
        Assert.False(Compute(a, Station(), b, Probe(), out _, out _, out _, out _,
            skipA: new HashSet<string> { "s2" }, skipB: new HashSet<string> { "p0" }));
        // Skipping the middle tank leaves its neighbours, which the probe at z = 0 does not reach.
        Assert.False(Compute(a, Station(), b, Probe(), out _, out _, out _, out _,
            skipA: new HashSet<string> { "s2" }));
        // Skipping some other tank changes nothing.
        Assert.True(Compute(a, Station(), b, Probe(), out _, out _, out _, out _,
            skipA: new HashSet<string> { "s0" }));
    }

    [Fact]
    public void Boxes_use_the_vessel_attitude()
    {
        // Station turned a quarter about world +Y: its long axis (body +Z) now lies along world +X.
        var turn = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2.0);
        var boxesA = VesselCollisionShape.PartBoxes(Station(), Cubes, turn);
        var boxesB = VesselCollisionShape.PartBoxes(Probe(), Cubes, Quat.Identity);
        var a = At(Vec3.Zero, 5000.0);

        // World +X is now along the station's length: the end tank at x = +4 spans 3..5, so x = 3.6 is inside it.
        // World +Z is now across the station, 3 m is clear space.
        var onAxis = At(new Vec3(3.6, 0, 0), 100.0);
        Assert.True(VesselPartCollision.TryCompute(a, onAxis, boxesA, boxesB, 4.0, 1.0, null, null,
            out _, out _, out _, out _));
        var besideTurned = At(new Vec3(0, 0, 3.0), 100.0);
        Assert.False(VesselPartCollision.TryCompute(a, besideTurned, boxesA, boxesB, 4.0, 1.0, null, null,
            out _, out _, out _, out _));
    }

    // ---- Session: two vessels in the physics bubble ----

    private const string BodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
        }
        """;

    private const string PartsText = """
        PART
        {
            name = test.tank
            title = Test Tank
            category = FuelTank
            mass = 0.1
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,2,1.25
            }
        }
        PART
        {
            name = test.probe
            title = Test Probe
            category = Pods
            mass = 0.01
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1,1
            }
        }
        """;

    private const string CraftText = """
        ship = Long Station
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.tank_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.tank_2
        }
        PART
        {
            part = test.tank_2
            pos = 0,2,0
            rot = 0,0,0,1
            link = test.tank_3
        }
        PART
        {
            part = test.tank_3
            pos = 0,4,0
            rot = 0,0,0,1
            link = test.tank_4
        }
        PART
        {
            part = test.tank_4
            pos = 0,6,0
            rot = 0,0,0,1
            link = test.tank_5
        }
        PART
        {
            part = test.tank_5
            pos = 0,8,0
            rot = 0,0,0,1
        }
        """;

    private static DemoFreePlaySession CreateStationSession()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0, ["ElectricCharge"] = 0.0 };
        var dir = Path.Combine(TestTemp.Root, "periapsis-114-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "station.craft");
        File.WriteAllText(craftPath, CraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 100_000,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        // A tiny throttle keeps the primary in the physics step (no engines: nothing is thrust), which is what
        // unpacks neighbours into the bubble.
        session.SetControls(session.CurrentControls with { Throttle = 0.01 });
        return session;
    }

    /// <summary>Adds a one-part probe at <paramref name="offsetBody"/> (vessel body frame, metres) from the primary.</summary>
    private static int AddProbe(DemoFreePlaySession session, Vec3 offsetBody)
    {
        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var offset = session.EffectiveAttitude.Rotate(offsetBody);
        var state = new StateVector(phys.Position + offset, phys.Velocity);
        var elements = TwoBody.ElementsFromState(body.Mu, state, session.UniversalTime, body.Id);
        session.World.AddVessel(
            new RailsVessel(body.Id, elements, session.UniversalTime, name: "Probe"),
            partNames: new[] { "test_probe" },
            assemblyParts: new[] { Part("probe_root", "test_probe", Vec3.Zero) },
            attitude: session.EffectiveAttitude);
        return session.World.Vessels.Count - 1;
    }

    private static double Separation(DemoFreePlaySession session, int index)
    {
        Assert.True(session.TryPrimaryPhys(out _, out var body));
        var a = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.RelativeState(body.Mu).Position;
        var b = session.World.Vessels[index].Vessel.RelativeState(body.Mu).Position;
        return (b - a).Magnitude;
    }

    [Fact]
    public void Session_probe_beside_a_long_craft_is_not_pushed_by_the_old_sphere()
    {
        var session = CreateStationSession();
        var parts = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts;
        Assert.NotNull(parts);
        var stationRadius = VesselActivationRanges.CollisionRadius(parts);
        const double side = 3.0;
        Assert.True(side < stationRadius + 1.0, "the fixture must sit inside the old collision sphere");

        // Body +X is across the station: tanks are 1.25 m wide, the probe box half 0.5 m, so 3 m is 1.9 m of clear space.
        var probe = AddProbe(session, new Vec3(side, 0, 0));
        var before = Separation(session, probe);
        for (var i = 0; i < 25; i++)
            session.Step(0.02);

        Assert.True(session.IsNearbyVesselInPhysics(probe), "3 m is inside the orbit unpack bubble");
        var after = Separation(session, probe);
        Assert.True(System.Math.Abs(after - before) < 0.02,
            $"no contact, so no push: separation went from {before:F3} m to {after:F3} m");
    }

    [Fact]
    public void Session_probe_placed_inside_a_tank_is_pushed_out()
    {
        var session = CreateStationSession();
        var probe = AddProbe(session, new Vec3(1.0, 0, 0));
        var before = Separation(session, probe);
        // The first step moves the primary into physics, the next unpacks the probe and resolves it.
        for (var i = 0; i < 3; i++)
            session.Step(0.02);
        Assert.True(session.IsNearbyVesselInPhysics(probe));
        var after = Separation(session, probe);
        Assert.True(after > before + 0.05, $"overlapping boxes must be separated: {before:F3} m -> {after:F3} m");
    }

    // ---- Session: docking still captures on the box path ----

    private const string DockParts = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,1,1.25
            }
        }
        PART
        {
            name = test.tank
            title = Test Tank
            category = FuelTank
            mass = 0.1
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,2,1.25
            }
        }
        PART
        {
            name = test.dockingPort
            title = Test Port
            category = Coupling
            mass = 0.05
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,0.3,1.25
            }
        }
        """;

    // Tank, pod, then a docking port at the +Y end.
    private const string DockCraft = """
        ship = Box Dock
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.tank_1
            pos = 0,-1.5,0
            rot = 0,0,0,1
            link = test.pod_2
        }
        PART
        {
            part = test.pod_2
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.dockingPort_3
        }
        PART
        {
            part = test.dockingPort_3
            pos = 0,1,0
            rot = 0,0,0,1
        }
        """;

    private static DemoFreePlaySession CreateDockingSession(double separationMetres)
    {
        var catalogue = PartCatalogue.FromText(DockParts);
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0, ["ElectricCharge"] = 0.0 };
        var dir = Path.Combine(TestTemp.Root, "periapsis-114d-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "dock.craft");
        File.WriteAllText(craftPath, DockCraft);
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: 100_000, bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        Assert.True(s.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities, separationMetres: separationMetres));
        Assert.True(s.DragCubePartCount > 0, "the box path needs drag cubes");
        s.Step(0.02);
        Assert.True(s.IsNearbyVesselInPhysics(1));
        return s;
    }

    private static (Vec3 Line, Vec3 PositionA, Vec3 PositionB, Vec3 VelocityA, Vec3 VelocityB) PairState(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var a, out var body));
        var b = s.World.Vessels[1].Vessel.RelativeState(body.Mu);
        return ((b.Position - a.Position).Normalized, a.Position, b.Position, a.Velocity, b.Velocity);
    }

    [Fact]
    public void Session_docking_pair_still_auto_captures_on_the_box_path()
    {
        // Port gap about 5 m: CoM spacing less the two port arms (about 0.94 m each).
        var s = CreateDockingSession(separationMetres: 6.9);
        var st = PairState(s);
        // Close at 0.3 m/s along the line between the centres of mass.
        Assert.True(s.NudgePrimary(Vec3.Zero, st.VelocityB + st.Line * 0.3 - st.VelocityA));

        var docked = false;
        for (var i = 0; i < 2500 && !docked; i++)
        {
            s.Step(0.02);
            docked = s.World.Vessels.Count == 1;
        }

        Assert.True(docked, "auto-capture never fired on the box path");
        var parts = s.World.Vessels[0].AssemblyParts!;
        Assert.Equal(6, parts.Count);
        Assert.Contains(parts, p => DockingMagnet.IsDockingPort(p.PartName)
            && p.ParentInstanceId is { } par && parts.Any(q => q.PartInstanceId == par && DockingMagnet.IsDockingPort(q.PartName)));
    }

    [Fact]
    public void Session_docking_pair_turned_30_degrees_does_not_latch()
    {
        var s = CreateDockingSession(separationMetres: 6.9);
        var st = PairState(s);
        Assert.True(s.TryPrimaryPhys(out _, out _));
        // Turn the primary about an axis across the line by 30 degrees (the faces then miss being opposed by 30 degrees; no torque authority is needed, the attitude is set).
        var across = System.Math.Abs(st.Line.X) < 0.9 ? Vec3.Cross(st.Line, Vec3.UnitX).Normalized : Vec3.Cross(st.Line, Vec3.UnitY).Normalized;
        s.SetPrimaryAttitude((Quat.FromAxisAngle(across, 30.0 * System.Math.PI / 180.0) * s.EffectiveAttitude).Normalized);
        Assert.True(s.NudgePrimary(Vec3.Zero, st.VelocityB + st.Line * 0.3 - st.VelocityA));
        for (var i = 0; i < 1500; i++)
            s.Step(0.02);
        Assert.Equal(2, s.World.Vessels.Count);
    }

    [Fact]
    public void Session_non_port_part_of_the_other_vessel_placed_into_a_tank_is_pushed_out()
    {
        var s = CreateDockingSession(separationMetres: 40.0);
        var st = PairState(s);
        // Side by side, 1 m apart across the line: both craft lie along it, so tank meets tank (1.25 m wide).
        var across = System.Math.Abs(st.Line.X) < 0.9 ? Vec3.Cross(st.Line, Vec3.UnitX) : Vec3.Cross(st.Line, Vec3.UnitY);
        across = across.Normalized;
        var wanted = st.PositionB - across * 1.0;
        Assert.True(s.NudgePrimary(wanted - st.PositionA, st.VelocityB - st.VelocityA));
        var before = (PairState(s).PositionB - wanted).Magnitude;
        Assert.Equal(1.0, before, 3);

        s.Step(0.02);

        Assert.NotNull(s.LastVesselPartContact);
        var contact = s.LastVesselPartContact!.Value;
        // Every part of this craft is 1.25 m wide, so several pairs overlap by the same 0.25 m across the stack (pod with pod, tank with a docking
        // port). Which pair is reported is a tie, and the last bits of the rounding decide it (it was a docking port on one platform): the test
        // checks the push, which is the same for every one of those pairs (their normal is across the stack), not the part named.
        Assert.True(contact.Depth > 0.1, $"depth {contact.Depth:F3} m");
        var after = (PairState(s).PositionB - PairState(s).PositionA).Magnitude;
        Assert.True(after > 1.05, $"overlapping parts must be pushed apart: {after:F3} m");
    }
}
