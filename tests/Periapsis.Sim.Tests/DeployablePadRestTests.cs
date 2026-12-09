// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// The impact cascade meets a part at its box, as the pad rest does (plan 095), not at its bounding sphere. A part whose
/// box is large and close to a cube (the Near Future deploying blanket arm: 12.9 x 14.4 x 13.7 m, its centre 4.2 m below
/// its origin) has a bounding sphere that reaches 4.6 m past its faces along the pad's up; the sphere met the pad before the
/// craft did and broke the arm on the pad.
/// </summary>
public sealed class DeployablePadRestTests
{
    // The arm's measured drag-cube box (the modded install, Near Future deploying blanket arm, stowed).
    private static readonly DragCube ArmCube = Cube(12.86, 14.43, 13.73, -1.21, -4.23, 0.10);

    // Up is the box's +Y side at identity attitude: the arm's lowest point is 4.23 m below its origin plus its half-height.
    private static readonly Vec3 Up = Vec3.UnitY;

    private static DragCube Cube(double x, double y, double z, double centreX, double centreY, double centreZ)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < faces.Length; i++)
            faces[i] = new DragCubeFace(1, 1, 1);
        return new DragCube("Default", faces, new Vec3d(centreX, centreY, centreZ), new Vec3d(x, y, z));
    }

    private static double Along(Vec3 point) => Vec3.Dot(point, Up);

    [Fact]
    public void The_arm_cascade_point_is_its_box_bottom_not_its_bounding_sphere_bottom()
    {
        var part = new CraftAssemblyPart("arm_id", "nfs-panel-deploying-blanket-arm-1", new Pose(Vec3.Zero, Quat.Identity), 1.525);

        var point = VesselCollisionShape.BoxLowestPoint(part, ArmCube, Vec3.Zero, Up, v => v);

        // The box bottom: centre -4.23 minus the half height 7.215 along +Y.
        Assert.Equal(-4.23 - 14.43 * 0.5, Along(point.CentreBodyMetres), 6);
        Assert.Equal(0.0, point.RadiusMetres, 12);

        // The bounding sphere the cascade used before: its centre is the same, its radius half the diagonal.
        var diagonal = System.Math.Sqrt(ArmCube.Extent.X * ArmCube.Extent.X + ArmCube.Extent.Y * ArmCube.Extent.Y + ArmCube.Extent.Z * ArmCube.Extent.Z);
        var sphereBottom = Along(new Vec3(-1.21, -4.23, 0.10)) - diagonal * 0.5;
        Assert.True(Along(point.CentreBodyMetres) - sphereBottom > 4.0,
            $"box bottom {Along(point.CentreBodyMetres):F3} m must sit more than 4 m above the sphere bottom {sphereBottom:F3} m");
    }

    [Fact]
    public void Box_support_matches_the_pad_rest_clearance_for_the_arm()
    {
        // The pad rest measures the box (plan 095): its clearance is the same reach the cascade point uses.
        var clearance = VesselCollisionShape.BoxSupportAlong(Quat.Identity, ArmCube, Up, v => v);

        Assert.Equal(14.43 * 0.5, clearance, 6);
    }

    [Fact]
    public void A_box_turned_about_x_reaches_along_its_own_long_side_now_sideways()
    {
        // Turned 90 degrees about X, the arm's 14.43 m side lies along Z and the 13.73 m side along Y: the support along Y is 6.865.
        var quarter = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0);

        var clearance = VesselCollisionShape.BoxSupportAlong(quarter, ArmCube, Up, v => v);

        Assert.True(System.Math.Abs(clearance - 13.73 * 0.5) < 1e-6, $"support {clearance:F6}");
    }
}
