// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using SysMath = System.Math;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 264: gimbal, wheel and launch clamp pose rules, checked against hand-computed values.</summary>
public class PartPoseRulesTests
{
    private static double Deg(double d) => d * SysMath.PI / 180.0;

    private static void Near(Vec3 expected, Vec3 actual, double eps = 1e-9)
    {
        Assert.True(SysMath.Abs(expected.X - actual.X) < eps && SysMath.Abs(expected.Y - actual.Y) < eps && SysMath.Abs(expected.Z - actual.Z) < eps,
            $"expected {expected} got {actual}");
    }

    [Fact]
    public void Gimbal_command_beyond_range_is_clamped_per_axis()
    {
        var specs = new[] { new GimbalSpec("thrustTransform", 5.0, null, false) };
        var deltas = PartPoseRules.Gimbal(specs, Deg(10), Deg(-12));
        Assert.Single(deltas);
        Assert.Equal("thrustTransform", deltas[0].TransformName);
        // Pure pitch part: rotate (0,1,0) by the delta with yaw removed is checked through the angle of the whole rotation.
        var expected = PartPoseRules.EulerXY(Deg(5), Deg(-5));
        Near(expected.Rotate(new Vec3(0.3, 1, -0.2)), deltas[0].Rotation.Rotate(new Vec3(0.3, 1, -0.2)), 1e-12);
    }

    [Fact]
    public void Gimbal_pitch_is_about_model_plus_x_and_yaw_is_about_model_plus_y_composed_after_pitch()
    {
        var specs = new[] { new GimbalSpec("t", 10.0, null, false) };
        var q = PartPoseRules.Gimbal(specs, Deg(5), 0)[0].Rotation;
        var a = Deg(5);
        // Hand formula for a rotation about +X: y' = y cos - z sin, z' = y sin + z cos.
        Near(new Vec3(0, SysMath.Cos(a), SysMath.Sin(a)), q.Rotate(Vec3.UnitY));
        Near(Vec3.UnitX, q.Rotate(Vec3.UnitX));

        var yaw = PartPoseRules.Gimbal(specs, 0, Deg(4))[0].Rotation;
        var b = Deg(4);
        // About +Y: x' = x cos + z sin, z' = -x sin + z cos.
        Near(new Vec3(SysMath.Cos(b), 0, -SysMath.Sin(b)), yaw.Rotate(Vec3.UnitX));
        // Combined: Euler(x, y, 0) = yaw applied to the pitched vector.
        var both = PartPoseRules.EulerXY(Deg(3), Deg(4));
        var pitched = new Vec3(0, SysMath.Cos(Deg(3)), SysMath.Sin(Deg(3)));
        Near(new Vec3(pitched.Z * SysMath.Sin(b), pitched.Y, pitched.Z * SysMath.Cos(b)), both.Rotate(Vec3.UnitY));
    }

    [Fact]
    public void Gimbal_nodes_without_a_name_are_skipped()
    {
        var specs = new[] { new GimbalSpec("", 5.0, null, false), new GimbalSpec("a", 5.0, null, false), new GimbalSpec("b", 2.0, null, false) };
        var deltas = PartPoseRules.Gimbal(specs, Deg(3), 0);
        Assert.Equal(2, deltas.Count);
        // The 2 degree nozzle clamps, the 5 degree one does not.
        Near(new Vec3(0, SysMath.Cos(Deg(3)), SysMath.Sin(Deg(3))), deltas[0].Rotation.Rotate(Vec3.UnitY));
        Near(new Vec3(0, SysMath.Cos(Deg(2)), SysMath.Sin(Deg(2))), deltas[1].Rotation.Rotate(Vec3.UnitY));
    }

    private static WheelSpec Wheel(double suspension) => new(
        "wheel", 0.3, 28, 2, suspension, 10, 2, 30, 20, false,
        SuspensionTransformName: "susp", SteeringTransformName: "steer");

    [Fact]
    public void Wheel_steer_is_about_local_y_and_spin_about_local_x()
    {
        var d = PartPoseRules.Wheel(Wheel(0.4), Deg(20), Deg(90), 0.1);
        Assert.Equal("steer", d.SteeringTransformName);
        Assert.Equal("wheel", d.SpinTransformName);
        Assert.Equal("susp", d.SuspensionTransformName);
        var s = Deg(20);
        Near(new Vec3(SysMath.Cos(s), 0, -SysMath.Sin(s)), d.SteeringRotation.Rotate(Vec3.UnitX));
        Near(new Vec3(0, 0, 1), d.SpinRotation.Rotate(Vec3.UnitY));
        Near(Vec3.UnitX, d.SpinRotation.Rotate(Vec3.UnitX));
    }

    [Theory]
    [InlineData(-0.2, 0.0)]
    [InlineData(0.15, 0.15)]
    [InlineData(0.9, 0.4)]
    public void Wheel_suspension_travel_is_clamped_to_the_stroke(double compression, double expected)
    {
        var d = PartPoseRules.Wheel(Wheel(0.4), 0, 0, compression);
        Assert.True(SysMath.Abs(d.SuspensionTravelMetres - expected) < 1e-12);
    }

    [Fact]
    public void Wheel_without_a_steering_name_has_no_steering_delta()
    {
        var w = Wheel(0.4) with { SteeringTransformName = null };
        Assert.Null(PartPoseRules.Wheel(w, 0.3, 0, 0).SteeringTransformName);
    }

    [Theory]
    [InlineData(5.08, 2.0)]
    [InlineData(0.0, 0.05)]
    public void Clamp_tower_scale_is_head_height_over_mesh_length(double headToGround, double expected)
    {
        Assert.True(SysMath.Abs(LaunchClampRule.TowerScale(headToGround) - expected) < 1e-12);
    }

    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(4.44, 2)]
    [InlineData(32.0, 13)]
    public void Clamp_tower_is_whole_lattice_sections_each_scaled_a_little(double headToGround, int expectedSections)
    {
        var count = LaunchClampRule.TowerSectionCount(headToGround);
        Assert.Equal(expectedSections, count);
        var scale = LaunchClampRule.TowerSectionScale(headToGround, count);
        Assert.True(SysMath.Abs(scale * count * LaunchClampRule.TowerMeshLengthMetres - SysMath.Max(headToGround, count * LaunchClampRule.TowerMeshLengthMetres * LaunchClampRule.MinTowerScale)) < 1e-9);
        if (headToGround > 1.27)
            Assert.InRange(scale, 0.5 - 1e-9, 1.5 + 1e-9);
    }

    /// <summary>Plan 1580: the ReStock girder's vertices, reduced to (z below the truss origin, reach from the axis): end post caps at 0 and 3 m (0.350), brackets at 1 and 2 m (0.361), a pin above the top.</summary>
    private static System.Collections.Generic.List<(double Z, double Reach)> LatticeGirder() => new()
    {
        (-0.098, 0.096), (0.0, 0.350), (0.0, 0.350), (0.25, 0.164), (0.5, 0.196),
        (0.96, 0.361), (0.96, 0.361), (1.04, 0.361), (1.04, 0.361), (1.0, 0.350),
        (1.86, 0.106), (1.96, 0.361), (1.96, 0.361), (2.04, 0.361), (2.04, 0.361), (2.0, 0.350), (2.25, 0.176), (2.5, 0.205),
        (3.0, 0.350), (3.0, 0.350),
    };

    [Fact]
    public void Plan1580_a_lattice_girders_sections_start_on_its_last_bracket_so_the_grid_matches()
    {
        var pitch = LaunchClampRule.SectionPitch(LatticeGirder(), 3.0);
        Assert.True(SysMath.Abs(pitch - 2.0) < 0.01, $"pitch {pitch}");
        // Stacked at that pitch the section's end (3 m) falls on the next section's first bracket (its 1 m), so brackets stay 1 m apart through the join.
        Assert.True(SysMath.Abs(pitch + 1.0 - 3.0) < 0.01);

        // A texture tube girder keeps its own length as the pitch: the stock girder is a plain tube whose only widest vertices are its two ends.
        var tube = new System.Collections.Generic.List<(double Z, double Reach)> { (0.0, 0.369), (0.0, 0.369), (2.534, 0.369), (2.534, 0.369) };
        Assert.True(SysMath.Abs(LaunchClampRule.SectionPitch(tube, 2.534) - 2.534) < 1e-9);
        Assert.True(SysMath.Abs(LaunchClampRule.SectionPitch(new System.Collections.Generic.List<(double Z, double Reach)>(), 2.534) - 2.534) < 1e-9);
    }

    [Theory]
    [InlineData(2.588, 1)]
    [InlineData(4.2, 2)]
    [InlineData(31.0, 15)]
    public void Plan1580_stacked_sections_overlap_by_the_stub_and_reach_the_ground_exactly(double headToGround, int expectedSections)
    {
        const double pitch = 2.0, length = 3.0;
        var count = LaunchClampRule.TowerStackCount(headToGround, pitch, length);
        Assert.Equal(expectedSections, count);
        var scale = LaunchClampRule.TowerStackScale(headToGround, count, pitch, length);
        Assert.True(SysMath.Abs(scale * ((count - 1) * pitch + length) - headToGround) < 1e-9);
        Assert.InRange(scale, 0.7, 1.3);
    }

    [Theory]
    [InlineData(2.54)]
    [InlineData(32.0)]
    public void Plan1580_a_pitch_equal_to_the_length_is_the_plan_410_rule(double headToGround)
    {
        var length = LaunchClampRule.TowerMeshLengthMetres;
        var count = LaunchClampRule.TowerStackCount(headToGround, length, length);
        Assert.Equal(LaunchClampRule.TowerSectionCount(headToGround), count);
        Assert.True(SysMath.Abs(LaunchClampRule.TowerStackScale(headToGround, count, length, length) - LaunchClampRule.TowerSectionScale(headToGround, count)) < 1e-12);
    }

    [Fact]
    public void Clamp_release_time_advances_and_holds_at_the_end()
    {
        Assert.True(SysMath.Abs(LaunchClampRule.AdvanceReleaseTime(0.5, 0.25, 2.0) - 0.75) < 1e-12);
        Assert.True(SysMath.Abs(LaunchClampRule.AdvanceReleaseTime(1.9, 0.25, 2.0) - 2.0) < 1e-12);
    }
}
