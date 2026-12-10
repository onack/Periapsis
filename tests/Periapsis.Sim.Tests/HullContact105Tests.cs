// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Content;
using Periapsis.Sim.Config;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 105 Block 1: a craft's hull contact. The support-points helper against hand values, and
/// <see cref="GroundContactDynamics.Step"/> with hull points only (no wheels) against analytic planes.
/// Solver fixtures: vessel +Y is the box's long axis; gravity is always -Y in the ground frame; the ground plane
/// sits at radius <see cref="R"/> from the origin, so the radial "down" the solver casts along is the plane's
/// normal to within a fraction of a millimetre for any motion in these tests.
/// </summary>
public sealed class HullContact105Tests
{
    private const double G = 9.81;
    private const double R = 6.0e5;
    private const double SessionRadius = 600_000.0;
    private const double Eps = 1e-9;

    private readonly ITestOutputHelper _out;

    public HullContact105Tests(ITestOutputHelper output) => _out = output;

    // ── support points ────────────────────────────────────────────────────────────────────

    private static DragCube Cube(double x, double y, double z, double centreX = 0, double centreY = 0, double centreZ = 0)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < faces.Length; i++)
            faces[i] = new DragCubeFace(1, 1, 1);
        return new DragCube("Default", faces, new Vec3d(centreX, centreY, centreZ), new Vec3d(x, y, z));
    }

    private static CraftAssemblyPart Part(string name, Vec3 position, Quat? rotation = null, double massKg = 1.0) =>
        new(name + "_id", name, new Pose(position, rotation ?? Quat.Identity), massKg);

    private static readonly Vec3[] CubeDirections = BuildDirections();

    private static Vec3[] BuildDirections()
    {
        var list = new List<Vec3>();
        for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                for (var z = -1; z <= 1; z++)
                    if (x != 0 || y != 0 || z != 0)
                        list.Add(new Vec3(x, y, z).Normalized);
        return list.ToArray();
    }

    [Fact]
    public void SupportPoints_single_box_are_its_corners()
    {
        var parts = new[] { Part("box", Vec3.Zero) };
        var cubes = new Dictionary<string, DragCube> { ["box"] = Cube(1, 2, 3) };

        var points = VesselCollisionShape.SupportPoints(parts, cubes);

        _out.WriteLine($"{points.Count} support points");
        Assert.Equal(8, points.Count);
        // Whatever axis permutation the body frame applies, a corner has the three half extents as its
        // component magnitudes.
        foreach (var p in points)
        {
            var mags = new[] { System.Math.Abs(p.X), System.Math.Abs(p.Y), System.Math.Abs(p.Z) }.OrderBy(v => v).ToArray();
            Assert.Equal(0.5, mags[0], 9);
            Assert.Equal(1.0, mags[1], 9);
            Assert.Equal(1.5, mags[2], 9);
        }

        // No parts at all: no support points.
        Assert.Empty(VesselCollisionShape.SupportPoints(null, null));
        Assert.Empty(VesselCollisionShape.SupportPoints(Array.Empty<CraftAssemblyPart>(), null));
    }

    [Fact]
    public void SupportPoints_reach_the_box_support_in_all_26_directions()
    {
        // A part turned 45 degrees about assembly Z with an offset cube centre: its corners are not on the
        // cube directions, but the best corner per direction still gives the exact support there.
        var parts = new[] { Part("box", Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 4.0)) };
        var cubes = new Dictionary<string, DragCube> { ["box"] = Cube(1, 2, 1.5, 0.2, 0, 0.1) };

        var points = VesselCollisionShape.SupportPoints(parts, cubes);

        Assert.InRange(points.Count, 1, 26);
        foreach (var u in CubeDirections)
        {
            // BoxClearanceBelowCentre(up) is the reach towards -up, so the support in u is its value for up = -u.
            var expected = VesselCollisionShape.BoxClearanceBelowCentre(parts, cubes, Quat.Identity, -u)!.Value;
            var actual = points.Max(p => Vec3.Dot(p, u));
            Assert.True(System.Math.Abs(expected - actual) < 1e-9, $"{u}: expected {expected}, got {actual}");
        }
    }

    [Fact]
    public void SupportPoints_skip_excluded_parts_but_keep_them_in_the_centre_of_mass()
    {
        // Two equal masses 10 m apart on the stack axis (assembly Y): the centre of mass is 5 m from each.
        var parts = new[] { Part("body", Vec3.Zero), Part("wheel", new Vec3(0, -10, 0)) };
        var cubes = new Dictionary<string, DragCube> { ["body"] = Cube(1, 1, 1), ["wheel"] = Cube(4, 4, 4) };

        var all = VesselCollisionShape.SupportPoints(parts, cubes);
        var kept = VesselCollisionShape.SupportPoints(parts, cubes, new HashSet<string> { "wheel" });

        Assert.Equal(8, kept.Count);
        // The body sits 5 m from the centre of mass: every kept point is within its half diagonal of that.
        var bodyCentre = CraftAssembly.AssemblyToBodyPosition(new Vec3(0, 5, 0));
        // The wheel's box reaches 2 m either side of its centre, 10 m from the body: with the wheel counted, points lie on it (plan 474: which of the tied corners of a face a direction takes is the first in part order,
        // so how many of the wheel's corners show is not asserted, only that it is a support of the hull).
        Assert.Contains(all, p => (p - bodyCentre).Magnitude > 5.0);
        foreach (var p in kept)
            Assert.Equal(System.Math.Sqrt(0.75), (p - bodyCentre).Magnitude, 9);
    }

    // ── solver ────────────────────────────────────────────────────────────────────────────

    private sealed class HullRig
    {
        public required Vec3[] Corners;
        public required double Mass;
        public required double Inertia;
        public required Vec3 Normal;
        public required IGroundProbe Probe;
        public GroundContactState State;
        public ContactElementState[] HullStates = Array.Empty<ContactElementState>();
        public double PeakHullClosing;
        public int HullContacts;

        /// <summary>Height of the lowest corner above the plane, along its normal.</summary>
        public double LowestCorner() => Corners.Min(c => Height(State.Position + State.Attitude.Rotate(c)));

        public double Height(Vec3 groundFramePoint) => Vec3.Dot(groundFramePoint, Normal) - R;

        public double CentreHeight => Height(State.Position);

        public double TiltDegrees =>
            System.Math.Acos(System.Math.Clamp(Vec3.Dot(State.Attitude.Rotate(Vec3.UnitY), Normal), -1, 1)) * 180 / System.Math.PI;

        public void Run(double seconds, Action<HullRig>? each = null, double outerStep = 0.02)
        {
            var steps = (int)System.Math.Round(seconds / outerStep);
            for (var i = 0; i < steps; i++)
            {
                var (next, summary) = GroundContactDynamics.Step(
                    State, Mass, Inertia, new Vec3(0, -G, 0), Array.Empty<ContactElement>(), Array.Empty<ContactElementState>(),
                    Probe, DriveCommand.None, outerStep, default, null, Corners, HullStates);
                State = next;
                PeakHullClosing = System.Math.Max(PeakHullClosing, summary.PeakHullClosingSpeed);
                HullContacts = summary.HullContactCount;
                each?.Invoke(this);
            }
        }
    }

    private static Vec3[] BoxCorners(double hx, double hy, double hz)
    {
        var list = new List<Vec3>();
        foreach (var sx in new[] { -1, 1 })
            foreach (var sy in new[] { -1, 1 })
                foreach (var sz in new[] { -1, 1 })
                    list.Add(new Vec3(sx * hx, sy * hy, sz * hz));
        return list.ToArray();
    }

    /// <summary>Box of half extents (hx, hy, hz), mass 1000 kg, scalar inertia of a solid box about its shortest-axis spin.</summary>
    private static HullRig Box(double hx, double hy, double hz, Quat attitude, Vec3 planeNormal, double lowestCornerAbovePlane)
    {
        var corners = BoxCorners(hx, hy, hz);
        var rig = new HullRig
        {
            Corners = corners,
            Mass = 1000,
            Inertia = 1000 * ((2 * hx) * (2 * hx) + (2 * hy) * (2 * hy)) / 12.0,
            Normal = planeNormal,
            Probe = new PlaneGroundProbe(planeNormal * R, planeNormal),
            HullStates = new ContactElementState[corners.Length],
            State = new GroundContactState(planeNormal * R, Vec3.Zero, attitude, Vec3.Zero),
        };
        // Lift so the lowest corner is exactly where asked.
        var lowest = rig.LowestCorner();
        rig.State = rig.State with { Position = planeNormal * (R + lowestCornerAbovePlane - lowest) };
        return rig;
    }

    [Fact]
    public void Drop_onto_flat_ground_rests_on_the_hull_and_never_bounces_above_the_drop()
    {
        var rig = Box(0.5, 0.5, 0.5, Quat.Identity, Vec3.UnitY, 0.5);
        var dropCentre = rig.CentreHeight;
        var firstContact = false;
        var maxAfterContact = double.MinValue;

        rig.Run(3.0, r =>
        {
            if (r.LowestCorner() <= 0)
                firstContact = true;
            if (firstContact)
                maxAfterContact = System.Math.Max(maxAfterContact, r.CentreHeight);
        });
        var speed = rig.State.Velocity.Magnitude;
        _out.WriteLine(
            $"rest: lowest corner {rig.LowestCorner() * 1000:F3} mm; centre {rig.CentreHeight:F4} m (expected 0.5); speed {speed * 1000:F4} mm/s; " +
            $"max centre after contact {maxAfterContact:F5} m vs drop {dropCentre:F4} m; peak hull closing {rig.PeakHullClosing:F3} m/s; contacts {rig.HullContacts}");

        Assert.True(firstContact);
        Assert.InRange(rig.LowestCorner(), -0.01, 0.01);
        Assert.True(speed < 0.001, $"still moving at {speed * 1000:F3} mm/s");
        Assert.True(maxAfterContact <= dropCentre + 0.001, $"bounced to {maxAfterContact} above the drop {dropCentre}");
        Assert.Equal(4, rig.HullContacts);
        // Free fall from 0.5 m reaches sqrt(2 g h) = 3.13 m/s; the solver saw about that.
        Assert.InRange(rig.PeakHullClosing, 2.5, 3.5);

        AssertTiltedDropGainsNoEnergy();
    }

    private void AssertTiltedDropGainsNoEnergy()
    {
        // Tilted about two axes so the first contact is one corner and the box tumbles through several contacts.
        var tilt = Quat.FromAxisAngle(Vec3.UnitZ, 0.35) * Quat.FromAxisAngle(Vec3.UnitX, 0.25);
        var rig = Box(0.5, 1.0, 0.5, tilt, Vec3.UnitY, 0.5);
        var start = rig.CentreHeight;
        var firstContact = false;
        var maxAfterContact = double.MinValue;
        var minCorner = double.MaxValue;

        rig.Run(6.0, r =>
        {
            if (r.LowestCorner() <= 0)
                firstContact = true;
            if (firstContact)
                maxAfterContact = System.Math.Max(maxAfterContact, r.CentreHeight);
            minCorner = System.Math.Min(minCorner, r.LowestCorner());
        });
        _out.WriteLine(
            $"start centre {start:F4} m; max centre after contact {maxAfterContact:F5} m; deepest corner {minCorner * 1000:F2} mm; " +
            $"final tilt {rig.TiltDegrees:F2} deg; final speed {rig.State.Velocity.Magnitude * 1000:F3} mm/s");

        Assert.True(firstContact);
        Assert.True(maxAfterContact <= start + 0.001, $"centre rose to {maxAfterContact}, above the start {start}");
        Assert.True(minCorner > -0.05, $"sank {-minCorner} m through the plane");
    }

    [Fact]
    public void Tall_box_tipped_about_a_bottom_edge_falls_onto_its_side_and_stays()
    {
        // 1 x 4 x 1 m, started at 30 degrees about the vessel Z axis with its lowest corner 2 cm above the plane.
        var rig = Box(0.5, 2.0, 0.5, Quat.FromAxisAngle(Vec3.UnitZ, 30.0 * System.Math.PI / 180.0), Vec3.UnitY, 0.02);
        var maxTilt = 0.0;
        var minCorner = double.MaxValue;

        rig.Run(8.0, r =>
        {
            maxTilt = System.Math.Max(maxTilt, r.TiltDegrees);
            minCorner = System.Math.Min(minCorner, r.LowestCorner());
        });
        _out.WriteLine(
            $"final tilt {rig.TiltDegrees:F2} deg (max {maxTilt:F2}); lowest corner {rig.LowestCorner() * 1000:F2} mm; " +
            $"deepest {minCorner * 1000:F2} mm; speed {rig.State.Velocity.Magnitude * 1000:F3} mm/s; " +
            $"spin {rig.State.AngularVelocity.Magnitude:F5} rad/s; centre {rig.CentreHeight:F4} m (side rest 0.5)");

        Assert.InRange(rig.TiltDegrees, 85.0, 95.0);
        Assert.True(maxTilt <= 95.0, $"overshot to {maxTilt} deg");
        Assert.InRange(rig.LowestCorner(), -0.01, 0.01);
        Assert.True(minCorner > -0.05, $"sank {-minCorner} m through the plane");
        Assert.True(rig.State.Velocity.Magnitude < 0.01 && rig.State.AngularVelocity.Magnitude < 0.01, "not at rest");

        AssertBoxOnTenDegreeSlopeDoesNotSlide();
    }

    [Fact]
    public void A_point_that_starts_two_metres_underground_is_lifted_out_no_faster_than_the_depenetration_speed()
    {
        // One hull point at the CoM, 2 m below the plane (a spawn or teleport). The cast origin has to be lifted
        // past the surface to find it; the push must then stay under MaxDepenetrationSpeed.
        var rig = new HullRig
        {
            Corners = new[] { Vec3.Zero },
            Mass = 1000,
            Inertia = 1000,
            Normal = Vec3.UnitY,
            Probe = new PlaneGroundProbe(Vec3.UnitY * R, Vec3.UnitY),
            HullStates = new ContactElementState[1],
            State = new GroundContactState(Vec3.UnitY * (R - 2.0), Vec3.Zero, Quat.Identity, Vec3.Zero),
        };
        var maxUp = 0.0;
        var maxHeight = double.MinValue;
        var firstOut = -1.0;
        var t = 0.0;

        rig.Run(6.0, r =>
        {
            t += 0.02;
            maxUp = System.Math.Max(maxUp, r.State.Velocity.Y);
            maxHeight = System.Math.Max(maxHeight, r.CentreHeight);
            if (firstOut < 0 && r.CentreHeight > -0.01)
                firstOut = t;
        });
        _out.WriteLine(
            $"max upward speed {maxUp:F4} m/s (limit {GroundContactDynamics.MaxDepenetrationSpeed}); out of the ground after {firstOut:F2} s; " +
            $"max height {maxHeight * 1000:F2} mm; final height {rig.CentreHeight * 1000:F3} mm; final speed {rig.State.Velocity.Magnitude * 1000:F4} mm/s");

        Assert.True(maxUp <= GroundContactDynamics.MaxDepenetrationSpeed + 0.02, $"pushed out at {maxUp} m/s");
        Assert.True(maxUp > 0.5, "was not pushed out at all");
        Assert.True(firstOut > 1.5, $"left the ground in {firstOut} s: faster than 2 m at the depenetration speed");
        Assert.InRange(rig.CentreHeight, -0.01, 0.01);
        // Leaving the ground at the depenetration speed, a point coasts v^2 / 2g (5 cm) and falls back.
        var coast = GroundContactDynamics.MaxDepenetrationSpeed * GroundContactDynamics.MaxDepenetrationSpeed / (2 * G);
        Assert.True(maxHeight < coast + 0.01, $"overshot to {maxHeight} m, ballistic limit {coast}");
        Assert.True(rig.State.Velocity.Magnitude < 0.001);
    }

    private void AssertBoxOnTenDegreeSlopeDoesNotSlide()
    {
        // Plane normal tilted 10 degrees about Z; gravity stays -Y, so friction (mu 0.5 > tan 10 = 0.176) must hold.
        var slope = 10.0 * System.Math.PI / 180.0;
        var tilt = Quat.FromAxisAngle(Vec3.UnitZ, slope);
        var normal = tilt.Rotate(Vec3.UnitY);
        var rig = Box(0.5, 0.5, 0.5, tilt, normal, 0.005);
        var start = rig.State.Position;
        var downSlope = (Vec3.UnitY * -1.0 - normal * Vec3.Dot(Vec3.UnitY * -1.0, normal)).Normalized;
        var maxDrift = 0.0;

        rig.Run(5.0, r => maxDrift = System.Math.Max(maxDrift, System.Math.Abs(Vec3.Dot(r.State.Position - start, downSlope))));
        var drift = Vec3.Dot(rig.State.Position - start, downSlope);
        _out.WriteLine(
            $"drift down the slope {drift * 1000:F3} mm after 5 s (max {maxDrift * 1000:F3} mm); lowest corner {rig.LowestCorner() * 1000:F3} mm; " +
            $"speed {rig.State.Velocity.Magnitude * 1000:F4} mm/s; tilt from normal {rig.TiltDegrees:F3} deg");

        Assert.True(maxDrift < 0.01, $"slid {maxDrift * 1000:F2} mm");
        Assert.True(rig.State.Velocity.Magnitude < 0.001);
        Assert.InRange(rig.LowestCorner(), -0.01, 0.01);
        Assert.True(rig.TiltDegrees < 1.0, $"tipped {rig.TiltDegrees} deg off the plane normal");
    }

    // ── session ───────────────────────────────────────────────────────────────────────────

    private const string SessionBodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    // A squat 2 x 1 x 2 m hull (inline drag cube, so the session has its extent) and one leg that stands 0.5 m to the
    // side of it. The leg carries the craft only on one side: it has to tip onto its hull.
    private const string SessionParts = """

        PART
        {
            name = hull.body
            title = Hull Body
            category = Pods
            mass = 0.5
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 2,1,2
            }
        }

        PART
        {
            name = hull.leg
            title = Hull Leg
            category = Ground
            mass = 0.001
            MODULE
            {
                name = ModuleWheelBase
                wheelType = LEG
                radius = 0.1
            }
            MODULE
            {
                name = ModuleWheelSuspension
                springRatio = 33
                damperRatio = 2.2
                suspensionDistance = 0.5
                maximumLoad = 0.05
            }
            MODULE
            {
                name = ModuleWheelDeployment
            }
        }
        """;

    private const string SessionCraft = """
        ship = Hull Toy
        version = periapsis-test
        type = VAB
        description = Synthetic hull with one deployed leg for plan 105 (not stock).

        PART
        {
            part = hull.body_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = hull.leg_2
        }

        PART
        {
            part = hull.leg_2
            pos = 0.8,-0.5,0
            rot = 0,0,0,1
            link = hull.body_1
            MODULE
            {
                name = ModuleWheelDeployment
                stateString = Deployed
                position = 1
            }
        }
        """;

    [Fact]
    public void Session_a_hull_with_one_leg_nudged_upright_ends_at_rest_on_the_ground_not_crashed()
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + SessionParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-hull105-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "hull.craft");
        File.WriteAllText(craftPath, SessionCraft);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: SessionBodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());

        // Standing on its leg: the leg foot is 1.1 m below the CoM (0.5 + 0.5 travel + 0.1 radius from the part
        // origin, which sits 0.5 below), so the CoM starts 1.2 m up. The lateral nudge is 0.3 m/s along +Y.
        var position = new Vec3(SessionRadius + 1.2, 0, 0);
        var velocity = BodyFixedFrame.SurfaceVelocity(position, 21600) + new Vec3(0, 0.3, 0);
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1.0;
        session.SetPrimaryPhysics(new PhysicsState(2, position, velocity, session.UniversalTime, mass));
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));

        var maxPeak = 0.0;
        var maxHullInContact = 0;
        for (var i = 0; i < 20 * 50; i++)
        {
            session.Step(0.02, 1.0);
            maxPeak = System.Math.Max(maxPeak, session.LastContactSummary.PeakHullClosingSpeed);
            maxHullInContact = System.Math.Max(maxHullInContact, session.HullPointsInContact);
        }

        session.TryPrimaryPhys(out var phys, out var body);
        var altitude = phys.Position.Magnitude - SessionRadius;
        var groundSpeed = (phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod)).Magnitude;
        _out.WriteLine(
            $"hull points {session.HullPointCount}; max in contact {maxHullInContact}; peak hull closing {maxPeak:F2} m/s; " +
            $"CoM altitude {altitude:F3} m; ground speed {groundSpeed * 1000:F3} mm/s; landed {session.IsLanded}; crashed {session.IsCrashed}; " +
            $"decision {session.LastContactDecision}");

        Assert.True(session.IsGroundContactVessel);
        Assert.True(session.HullPointCount >= 8);
        Assert.False(session.IsCrashed);
        Assert.True(session.IsLanded);
        Assert.True(groundSpeed < 0.01, $"still moving at {groundSpeed} m/s");
        // On its leg and hull it is above the ground; sunk through it the altitude would be negative.
        Assert.InRange(altitude, 0.3, 1.2);
    }
}
