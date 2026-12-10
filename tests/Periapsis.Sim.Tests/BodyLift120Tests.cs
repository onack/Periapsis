// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 120: body lift. A part with a drag cube and no lifting-surface entry has three flat surfaces, one per cube
/// axis, each with that axis's mean face-pair area, lifting from the shipped <c>BodyLift</c> curve times
/// <c>bodyLiftMultiplier</c> × <c>liftMultiplier</c> (18 × 0.036), acting at the cube centre. Frames: the part has identity rotation, so a part-frame
/// vector maps to the vessel frame through <see cref="CraftAssembly.AssemblyToBodyBasis"/> alone. The tank's stack axis is
/// part Y.
/// </summary>
public class BodyLift120Tests
{
    private const double Deg = System.Math.PI / 180.0;
    private const double Rho = 1.2;
    private const double Mach = 0.3; // inside the curve's flat 0.167 plateau
    private readonly ITestOutputHelper _output;

    public BodyLift120Tests(ITestOutputHelper output) => _output = output;

    private static readonly Vec3d Centre = new(0, 0.3, 0);

    /// <summary>A tank-like cube: X and Z faces 2.0 m2 each, Y (end) faces 1.0 m2 each. Areas by axis override it.</summary>
    private static DragCube Cube(double ax = 2.0, double ay = 1.0, double az = 2.0) => new(
        "Default",
        new[]
        {
            new DragCubeFace(ax, 0.5, 1), new DragCubeFace(ax, 0.5, 1),
            new DragCubeFace(ay, 0.5, 1), new DragCubeFace(ay, 0.5, 1),
            new DragCubeFace(az, 0.5, 1), new DragCubeFace(az, 0.5, 1),
        },
        Centre, new Vec3d(1, 1, 1));

    private static IReadOnlyDictionary<string, PartDragCubes> Cubes(string name, DragCube cube) =>
        new Dictionary<string, PartDragCubes> { [name] = new PartDragCubes("Test/" + name, new[] { cube }) };

    private static List<CraftAssemblyPart> OnePart(string name, Vec3? position = null) =>
        new() { new CraftAssemblyPart("p_1", name, new Pose(position ?? Vec3.Zero, Quat.Identity), null) };

    /// <summary>Vessel-frame velocity for a part-frame direction (the part has identity rotation).</summary>
    private static Vec3 Flow(Vec3 partFrameDirection, double speed) =>
        CraftAssembly.AssemblyToBodyPosition(partFrameDirection.Normalized) * speed;

    private static Vec3 ToPart(Vec3 vesselVector) => CraftAssembly.BodyToAssemblyPosition(vesselVector);

    private static VesselAeroResult Sample(
        string name, DragCube cube, Vec3 vesselVelocity, double mach = Mach, bool bodyLiftCurve = true,
        VesselDragOcclusion? occlusion = null, IReadOnlyDictionary<string, LiftingSurfaceEntry>? wings = null,
        Vec3? position = null) =>
        VesselAeroSampler.Sample(
            Quat.Identity, vesselVelocity, mach, Rho, OnePart(name, position), Cubes(name, cube),
            DragCubeSamplerTests.Fixture(withBodyLift: bodyLiftCurve),
            liftingSurfacesByPartName: wings, dragOcclusion: occlusion, bodyLift: true);

    private static VesselDragOcclusion Empty() =>
        new(new Dictionary<string, double[]>(), new Dictionary<string, string>());

    /// <summary>The plan 239 body-lift magnitude of one side surface (slenderness 1 for the unit cube extent), Mach inside the plateau.</summary>
    private static double SurfaceMagnitude(double sinAlpha, double area, double speed)
    {
        var q = 0.5 * Rho * speed * speed;
        var s = System.Math.Abs(sinAlpha);
        return 18 * 0.036 * q * area * (VesselAeroSampler.BodyLiftK1 * s + (VesselAeroSampler.BodyLiftK2 + VesselAeroSampler.BodyLiftK3) * s * s) * (1 - s * s * s * s);
    }

    [Fact]
    public void A_tank_flying_along_its_axis_makes_no_body_lift()
    {
        foreach (var dir in new[] { new Vec3(0, 1, 0), new Vec3(0, -1, 0) })
        {
            var result = Sample("tank", Cube(), Flow(dir, 100));
            _output.WriteLine($"axial {dir}: lift {result.LiftForce.Magnitude:E3} N");
            Assert.True(result.LiftForce.Magnitude < 1e-9);
            Assert.True(result.LiftTorque.Magnitude < 1e-9);
        }
    }

    [Fact]
    public void At_ten_degrees_the_tank_lifts_across_the_flow_toward_the_side_the_flow_pushes()
    {
        // A 1.25 m tank stand-in: flow 10 degrees off the Y axis toward +X, at 100 m/s. The air pushes the tank toward -X.
        const double speed = 100;
        var vPart = new Vec3(System.Math.Sin(10 * Deg), System.Math.Cos(10 * Deg), 0);
        // With the BodyLift curve not set, the same flow lifts nothing (merged from Without_the_BodyLift_curve_set_nothing_lifts).
        Assert.True(Sample("tank", Cube(), Flow(vPart, speed), bodyLiftCurve: false).LiftForce.Magnitude < 1e-12);
        var result = Sample("tank", Cube(), Flow(vPart, speed));
        var forcePart = ToPart(result.LiftForce);
        var vessel = result.LiftForce;
        var flow = Flow(vPart, speed).Normalized;
        _output.WriteLine($"10 deg, 100 m/s, sea level: body lift {vessel.Magnitude:F2} N, part-frame force {forcePart}");

        Assert.True(vessel.Magnitude > 1.0, "the side of the tank must lift");
        Assert.True(System.Math.Abs(Vec3.Dot(vessel, flow)) < 1e-9 * vessel.Magnitude, "lift is perpendicular to the flow");
        Assert.True(forcePart.X < 0, "the force pushes toward the side away from where the flow comes");
        Assert.Equal(0, forcePart.Z, 9); // the flow has no Z component
        Assert.True(result.DragForce.Magnitude >= 0);

        // Plan 239: only the side surface (X) lifts; the end faces (Y, the stack axis) make none. Same magnitude as the formula.
        Assert.Equal(SurfaceMagnitude(System.Math.Sin(10 * Deg), 2.0, speed), vessel.Magnitude, 6);
    }

    [Fact]
    public void Lift_follows_the_formula_and_falls_to_zero_at_ninety()
    {
        // Only the X surface has area, so the force is that one surface's body lift.
        const double speed = 100, area = 2.0;
        double Magnitude(double angleDegrees)
        {
            var v = new Vec3(System.Math.Sin(angleDegrees * Deg), System.Math.Cos(angleDegrees * Deg), 0);
            return Sample("tank", Cube(ax: area, ay: 0, az: 0), Flow(v, speed)).LiftForce.Magnitude;
        }

        _output.WriteLine($"X-only surface, 2 m2, 100 m/s: 15 deg {Magnitude(15):F1}, 30 {Magnitude(30):F1}, 45 {Magnitude(45):F1}, " +
                          $"60 {Magnitude(60):F1}, 75 {Magnitude(75):F1}, 90 {Magnitude(90):E2} N");
        foreach (var a in new[] { 5.0, 15.0, 30.0, 45.0, 60.0 })
            Assert.Equal(SurfaceMagnitude(System.Math.Sin(a * Deg), area, speed), Magnitude(a), 6);
        Assert.True(Magnitude(15) < Magnitude(30));
        Assert.True(Magnitude(75) < Magnitude(45));
        Assert.True(Magnitude(90) < 1e-9 * Magnitude(45));
    }

    [Fact]
    public void The_mach_multiplier_applies()
    {
        const double speed = 100;
        var v = Flow(new Vec3(System.Math.Sin(20 * Deg), System.Math.Cos(20 * Deg), 0), speed);
        var subsonic = Sample("tank", Cube(ay: 0, az: 0), v, mach: 0.3).LiftForce.Magnitude;
        var mach1 = Sample("tank", Cube(ay: 0, az: 0), v, mach: 1.0).LiftForce.Magnitude;
        var mach5 = Sample("tank", Cube(ay: 0, az: 0), v, mach: 5.0).LiftForce.Magnitude;
        _output.WriteLine($"Mach 0.3 {subsonic:F2} N, Mach 1 {mach1:F2} N, Mach 5 {mach5:F2} N");
        Assert.Equal(0.125 / 0.167, mach1 / subsonic, 6);
        Assert.Equal(0.0625 / 0.167, mach5 / subsonic, 6);
    }

    [Fact]
    public void A_wing_part_gets_no_body_lift_surfaces()
    {
        // The part has a drag cube AND a lifting-surface entry: it lifts as a wing only, with or without the BodyLift set.
        var wings = new Dictionary<string, LiftingSurfaceEntry> { ["wing"] = new("wing", 1.0, "Default") };
        var v = Flow(new Vec3(0.4, 0.8, 0.3), 120);
        var withCurve = Sample("wing", Cube(), v, bodyLiftCurve: true, wings: wings);
        var without = Sample("wing", Cube(), v, bodyLiftCurve: false, wings: wings);
        _output.WriteLine($"wing lift with BodyLift set {withCurve.LiftForce.Magnitude:F3} N, without {without.LiftForce.Magnitude:F3} N");
        Assert.True(without.LiftForce.Magnitude > 0.1);
        Assert.Equal(without.LiftForce.X, withCurve.LiftForce.X, 9);
        Assert.Equal(without.LiftForce.Y, withCurve.LiftForce.Y, 9);
        Assert.Equal(without.LiftForce.Z, withCurve.LiftForce.Z, 9);
    }

    [Fact]
    public void A_strut_gets_none()
    {
        var v = Flow(new Vec3(0.4, 0.8, 0.3), 120);
        var normal = Sample("strut", Cube(), v);
        var strut = Sample("strut", Cube(), v,
            occlusion: Empty() with { NoBodyLift = new HashSet<string> { "p_1" } });
        Assert.True(normal.LiftForce.Magnitude > 1.0);
        Assert.True(strut.LiftForce.Magnitude < 1e-12);
        // Plan 172: a compound part makes no drag either (0 N in OBS-2026-10-11b).
        Assert.True(normal.DragForce.Magnitude > 1.0);
        Assert.True(strut.DragForce.Magnitude < 1e-12);
    }

    [Fact]
    public void Force_and_torque_sum_at_the_cube_centre()
    {
        var position = new Vec3(0.2, 0.1, -3.0);
        var v = Flow(new Vec3(0.3, 0.9, 0.2), 150);
        var result = Sample("tank", Cube(), v, position: position);
        var centreVessel = CraftAssembly.AssemblyToBodyPosition(new Vec3(Centre.X, Centre.Y, Centre.Z));
        var expectedTorque = Vec3.Cross(position + centreVessel, result.LiftForce);

        _output.WriteLine($"force {result.LiftForce}, torque {result.LiftTorque}");
        Assert.True(result.LiftForce.Magnitude > 1.0);
        Assert.Equal(expectedTorque.X, result.LiftTorque.X, 6);
        Assert.Equal(expectedTorque.Y, result.LiftTorque.Y, 6);
        Assert.Equal(expectedTorque.Z, result.LiftTorque.Z, 6);
        // The lift is part of the net force and torque; drag adds its own.
        Assert.Equal(result.DragForce.X + result.LiftForce.X, result.NetForce.X, 6);
        Assert.Equal(result.DragTorque.Y + result.LiftTorque.Y, result.NetTorque.Y, 6);
    }

    [Fact]
    public void An_occluded_side_face_makes_no_lift()
    {
        var v = Flow(new Vec3(System.Math.Sin(20 * Deg), System.Math.Cos(20 * Deg), 0), 100);
        var open = Sample("tank", Cube(ay: 0, az: 0), v);
        var covered = Sample("tank", Cube(ay: 0, az: 0), v, occlusion: new VesselDragOcclusion(
            new Dictionary<string, double[]> { ["p_1"] = new[] { 2.0, 2.0, 0, 0, 0, 0 } },
            new Dictionary<string, string>()));
        var half = Sample("tank", Cube(ay: 0, az: 0), v, occlusion: new VesselDragOcclusion(
            new Dictionary<string, double[]> { ["p_1"] = new[] { 1.0, 1.0, 0, 0, 0, 0 } },
            new Dictionary<string, string>()));
        Assert.True(open.LiftForce.Magnitude > 1.0);
        Assert.True(covered.LiftForce.Magnitude < 1e-12);
        Assert.Equal(0.5, half.LiftForce.Magnitude / open.LiftForce.Magnitude, 9);
    }
}
