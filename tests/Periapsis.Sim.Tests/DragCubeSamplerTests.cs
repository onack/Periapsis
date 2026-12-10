// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Curves;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Fixture-based coverage of <see cref="DragCubeSampler"/>. The composition inside that type is
/// <c>[H]</c> (docs/09-simulation-core.md §1.5 leaves it to be pinned by observation), so these tests
/// assert the properties that must hold for any admissible composition — direction, monotonicity,
/// finiteness, zero cases — and never a magic number produced by the implementation itself.
/// </summary>
public class DragCubeSamplerTests
{
    /// <summary>
    /// A hand-built <see cref="PhysicsConfig"/> with the reference install's aero scalars and its seven
    /// <c>DRAG_*</c> curves transcribed as small fixtures. Values are the real ones so the mach
    /// breakpoints exercised below (0.2, 0.85, 1.1, 5) mean what they mean in the corpus.
    /// </summary>
    internal static PhysicsConfig Fixture(bool withBodyLift = false)
    {
        static IReadOnlyList<Keyframe> C(params (double t, double v)[] pts) =>
            pts.Select(p => Keyframe.Explicit(p.t, p.v, 0, 0)).ToList();

        var lifting = new Dictionary<string, LiftingSurfaceCurveSet>
        {
            ["Default"] = new LiftingSurfaceCurveSet(
                "Default",
                // Cl vs sin(AoA): rises to a peak then falls back to 0 at 90°, like the real curve.
                lift: C((0, 0), (0.5, 0.9), (1, 0)),
                liftMach: C((0, 1), (1, 0.125), (5, 0.0625)),
                drag: C((0, 0.01), (0.5, 0.24), (1, 2.4)),
                dragMach: C((0, 0.35), (1.1, 0.75), (5, 0.2))),
        };

        // The shipped BodyLift set (plan 120), transcribed key for key. Off by default so existing fixtures are unchanged.
        if (withBodyLift)
            lifting["BodyLift"] = new LiftingSurfaceCurveSet(
                "BodyLift",
                lift: new[]
                {
                    Keyframe.Explicit(0, 0, 0, 1.975376), Keyframe.Explicit(0.309017, 0.5877852, 1.565065, 1.565065),
                    Keyframe.Explicit(0.5877852, 0.9510565, 0.735902, 0.735902), Keyframe.Explicit(0.7071068, 1, 0, 0),
                    Keyframe.Explicit(0.8910065, 0.809017, -2.70827, -2.70827), Keyframe.Explicit(1, 0, -11.06124, 0),
                },
                liftMach: new[]
                {
                    Keyframe.Explicit(0.3, 0.167, 0, 0), Keyframe.Explicit(0.8, 0.167, 0, -0.3904104),
                    Keyframe.Explicit(1, 0.125, -0.0005291355, -0.02625772), Keyframe.Explicit(5, 0.0625, 0, 0),
                    Keyframe.Explicit(25, 0.05, 0, 0),
                },
                drag: new[] { Keyframe.Explicit(0, 0, 0, 0) },
                dragMach: new[] { Keyframe.Explicit(0, 0, 0, 0) });

        return new PhysicsConfig(
            dragMultiplier: 8,
            dragCubeMultiplier: 0.1,
            angularDragMultiplier: 2,
            liftMultiplier: 0.036,
            liftDragMultiplier: 0.015,
            bodyLiftMultiplier: 18,
            partRBMassMin: 0.002,
            dragTip: C((0, 1), (0.85, 1.19), (1.1, 2.83), (5, 4)),
            dragSurface: C((0, 0.02), (0.85, 0.02), (1.1, 0.0025), (5, 0.00333)),
            dragTail: C((0, 1), (0.85, 1), (1.1, 0.25), (5, 0.15)),
            dragMultiplierCurve: C((0, 0.5), (0.85, 0.5), (1.1, 1.3), (5, 0.6)),
            dragCd: C((0.05, 0.0025), (0.4, 0.15), (0.9, 0.89), (1, 1)),
            dragCdPower: C((0, 1), (0.85, 1.25), (1.1, 2.5), (5, 3)),
            dragPseudoReynolds: C((0, 4), (0.1, 1.2), (1, 1), (10000, 0.95)),
            liftingSurfaceCurves: lifting,
            machTemperatureScalar: 21.0,
            machTemperatureVelocityExponent: 0.75,
            thermalMaxIntegrationWarp: 100.0,
            analyticLerpRateSkin: 0.003);
    }

    /// <summary>
    /// A unit cube whose six faces carry deliberately distinct coefficients, so a direction-dependent
    /// sampler must produce different answers along +X, −X, +Y, ... The areas are all 1 m² so the
    /// direction dependence cannot come from geometry alone.
    /// </summary>
    private static DragCube UnitCube(Vec3d? centre = null)
    {
        var faces = new[]
        {
            new DragCubeFace(1.0, 0.90, 0.5), // index 0 → +X under the sampler's interim convention
            new DragCubeFace(1.0, 0.20, 0.5), // index 1 → −X
            new DragCubeFace(1.0, 0.70, 0.5), // index 2 → +Y
            new DragCubeFace(1.0, 0.40, 0.5), // index 3 → −Y
            new DragCubeFace(1.0, 0.60, 0.5), // index 4 → +Z
            new DragCubeFace(1.0, 0.30, 0.5), // index 5 → −Z
        };
        return new DragCube("Default", faces, centre ?? new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    [Theory]
    [InlineData(0.2, 1.225)]
    [InlineData(1.1, 0.4)]
    [InlineData(5.0, 0.02)]
    public void Drag_opposes_velocity_and_is_finite_and_positive(double mach, double density)
    {
        var physics = Fixture();
        var cube = UnitCube();
        var vDir = new Vec3(0.3, 0.9, -0.4).Normalized;
        var speed = 300 * mach;

        var sample = DragCubeSampler.Sample(cube, vDir, speed, mach, density, physics);

        Assert.False(double.IsNaN(sample.Force.Magnitude));
        Assert.False(double.IsInfinity(sample.Force.Magnitude));
        Assert.True(sample.Force.Magnitude > 0, "Drag should be non-zero in dense, fast flow.");

        // Antiparallel to velocity: the normalised force is exactly −v̂.
        var f = sample.Force.Normalized;
        Assert.Equal(-vDir.X, f.X, 12);
        Assert.Equal(-vDir.Y, f.Y, 12);
        Assert.Equal(-vDir.Z, f.Z, 12);

        Assert.True(sample.DragArea > 0);
        Assert.Equal(0.5 * density * speed * speed, sample.DynamicPressure, 9);
    }

    [Fact]
    public void Drag_is_direction_dependent_across_the_face_pairs()
    {
        var physics = Fixture();
        // Plan 172: a stored coefficient of 1 or less no longer scales a face, so the pair differs by area here.
        var cube = new DragCube("Default", new[]
        {
            new DragCubeFace(2.0, 0.90, 0.5), new DragCubeFace(1.0, 0.20, 0.5),
            new DragCubeFace(1.0, 0.70, 0.5), new DragCubeFace(1.0, 0.40, 0.5),
            new DragCubeFace(1.0, 0.60, 0.5), new DragCubeFace(1.0, 0.30, 0.5),
        }, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));

        double AreaAlong(Vec3 dir) =>
            DragCubeSampler.Sample(cube, dir, 200, 0.6, 1.0, physics).DragArea;

        var plusX = AreaAlong(Vec3.UnitX);
        var minusX = AreaAlong(-Vec3.UnitX);
        var plusY = AreaAlong(Vec3.UnitY);

        // Face 0 (area 2) faces into the wind travelling +X; face 1 (area 1) does travelling −X.
        Assert.True(plusX > minusX,
            $"Higher-coefficient face should dominate: +X {plusX} vs −X {minusX}.");
        Assert.NotEqual(plusX, plusY, 6);
    }

    [Fact]
    public void Transonic_drag_exceeds_low_subsonic_drag_at_equal_dynamic_pressure()
    {
        // Both DRAG_TIP and DRAG_MULTIPLIER rise steeply between mach 0.85 and 1.1 in the real data,
        // so any admissible composition using them in the documented roles must show that rise.
        var physics = Fixture();
        var cube = UnitCube();
        var vDir = Vec3.UnitX;

        var subsonic = DragCubeSampler.Sample(cube, vDir, 250, 0.85, 1.0, physics);
        var transonic = DragCubeSampler.Sample(cube, vDir, 250, 1.1, 1.0, physics);

        Assert.True(transonic.Force.Magnitude > subsonic.Force.Magnitude,
            $"transonic {transonic.Force.Magnitude} should exceed subsonic {subsonic.Force.Magnitude}.");
    }

    [Fact]
    public void Zero_speed_or_vacuum_produces_no_force()
    {
        var physics = Fixture();
        var cube = UnitCube();

        Assert.Equal(Vec3.Zero, DragCubeSampler.Sample(cube, Vec3.UnitX, 0, 0, 1.2, physics).Force);
        Assert.Equal(Vec3.Zero, DragCubeSampler.Sample(cube, Vec3.UnitX, 500, 1.5, 0, physics).Force);
        Assert.Equal(Vec3.Zero, DragCubeSampler.Sample(cube, Vec3.Zero, 500, 1.5, 1.2, physics).Force);
    }

    [Fact]
    public void Torque_is_zero_for_a_centred_cube_and_perpendicular_to_the_lever_otherwise()
    {
        var physics = Fixture();
        var vDir = Vec3.UnitZ;

        var centred = DragCubeSampler.Sample(UnitCube(), vDir, 300, 0.9, 1.0, physics);
        Assert.Equal(0, centred.Torque.Magnitude, 12);

        var offset = new Vec3d(0.4, 0, 0);
        var offCentre = DragCubeSampler.Sample(UnitCube(offset), vDir, 300, 0.9, 1.0, physics);
        Assert.True(offCentre.Torque.Magnitude > 0);
        Assert.Equal(0, Vec3.Dot(offCentre.Torque, new Vec3(offset.X, offset.Y, offset.Z)), 9);
        Assert.Equal(0, Vec3.Dot(offCentre.Torque, offCentre.Force), 9);
    }

    [Fact]
    public void Denser_air_gives_more_drag_with_an_unchanged_geometry_factor()
    {
        var physics = Fixture();
        var cube = UnitCube();

        var thin = DragCubeSampler.Sample(cube, Vec3.UnitX, 400, 1.2, 0.05, physics);
        var thick = DragCubeSampler.Sample(cube, Vec3.UnitX, 400, 1.2, 1.2, physics);

        Assert.True(thick.Force.Magnitude > thin.Force.Magnitude);
        Assert.Equal(thin.DragArea, thick.DragArea, 9); // geometry factor is density-independent
    }

    [Fact]
    public void Partial_occlusion_lowers_the_face_coefficient_as_well_as_its_area()
    {
        // Plan 206, reference mounted MK1Fuselage -Y face (OBS-2026-10-12-round3-reconstruction 5a): 1.213 m2 at 0.9716
        // with 1.095 m2 covered reads 0.118 m2 at 0.7081. The covered area leaves at coefficient 1.
        static DragCube OneFace(double area, double coefficient) => new DragCube("Default", new[]
        {
            new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0),
            new DragCubeFace(0, 0, 0), new DragCubeFace(area, coefficient, 0.5),
            new DragCubeFace(0, 0, 0), new DragCubeFace(0, 0, 0),
        }, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));

        var physics = Fixture();
        var flow = new Vec3(0, -1, 0); // face index 3 (-Y) is windward
        var occluded = DragCubeSampler.Sample(OneFace(1.213, 0.9716), flow, 100, 0.3, 1.2, physics,
            new[] { 0.0, 0, 0, 1.095, 0, 0 });
        var expected = DragCubeSampler.Sample(OneFace(0.118, (1.213 * 0.9716 - 1.095) / 0.118), flow, 100, 0.3, 1.2, physics);
        Assert.Equal(0.7081, (1.213 * 0.9716 - 1.095) / 0.118, 4);
        Assert.Equal(expected.DragArea, occluded.DragArea, 12);

        // Fully covered: nothing left.
        var covered = DragCubeSampler.Sample(OneFace(1.213, 0.9716), flow, 100, 0.3, 1.2, physics,
            new[] { 0.0, 0, 0, 1.213, 0, 0 });
        Assert.Equal(0, covered.DragArea);
    }
}
