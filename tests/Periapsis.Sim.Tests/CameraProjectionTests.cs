// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

public class CameraProjectionTests
{
    [Fact]
    public void Subtracts_origin_then_casts_to_float_and_an_origin_equal_to_the_world_point_is_zero()
    {
        var world = new Vec3(100.5, -20.25, 3.0);
        var origin = new Vec3(0.5, -0.25, 1.0);
        var f = CameraProjection.ProjectToCameraLocal(world, origin);
        Assert.Equal(100f, f.X);
        Assert.Equal(-20f, f.Y);
        Assert.Equal(2f, f.Z);

        var p = new Vec3(1e6, 2e6, 3e6);
        var same = CameraProjection.ProjectToCameraLocal(p, p);
        Assert.Equal(0f, same.X);
        Assert.Equal(0f, same.Y);
        Assert.Equal(0f, same.Z);
    }

    [Fact]
    public void Large_offset_preserves_relative_vessel_separation()
    {
        // Two vessels near a distant point; relative offset must survive float32 projection.
        var origin = new Vec3(1e10, 2e10, -3e9);
        var vesselA = origin + new Vec3(10, 0, 0);
        var vesselB = origin + new Vec3(10, 5, -2);

        var a = CameraProjection.ProjectToCameraLocal(vesselA, origin);
        var b = CameraProjection.ProjectToCameraLocal(vesselB, origin);
        var rel = new Float3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);

        Assert.Equal(0f, rel.X, precision: 3);
        Assert.Equal(5f, rel.Y, precision: 3);
        Assert.Equal(-2f, rel.Z, precision: 3);
    }

    [Fact]
    public void Same_inputs_are_bit_identical()
    {
        var world = new Vec3(1234567.89, -987654.321, 42.0);
        var origin = new Vec3(1234500.0, -987600.0, 40.0);
        var a = CameraProjection.ProjectToCameraLocal(world, origin);
        var b = CameraProjection.ProjectToCameraLocal(world, origin);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Y, b.Y);
        Assert.Equal(a.Z, b.Z);
    }
}
