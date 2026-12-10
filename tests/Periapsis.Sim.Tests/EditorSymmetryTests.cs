// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

public class EditorSymmetryTests
{
    private static Pose ToBody(Pose assembly) => CraftAssembly.AssemblyToBodyPose(assembly);

    [Fact]
    public void Count_1_and_Off_return_primary_only()
    {
        var p = new Pose(new Vec3(1, 2, 3), Quat.Identity);
        var images = EditorSymmetry.Images(p, EditorSymmetryMethod.Radial, 1);
        Assert.Single(images);
        Assert.Equal(p, images[0]);
        var off = EditorSymmetry.Images(p, EditorSymmetryMethod.Off, 4);
        Assert.Single(off);
        Assert.Equal(p, off[0]);
    }

    [Fact]
    public void ImagesAbout_mirror_2_is_the_other_side_of_the_visual_cylinder()
    {
        // Identity tank: its stack is its local +Y in the ASSEMBLY frame (a saved craft's
        // stacked parts step down assembly Y). Mirror 2 is the antipode in the XZ girth
        // plane at the same height. An earlier version worked in vessel-body space and
        // asserted the copy there, which rang about assembly Z and put copies at
        // different heights. See the regression test below.
        var primary = new Pose(new Vec3(2, 0, 1), Quat.Identity);
        var copy = EditorSymmetry.ImagesAbout(primary, Pose.Identity, EditorSymmetryMethod.Mirror, 2, aimOpposite: true)[1];
        Assert.Equal(-2, copy.Position.X, precision: 9);
        Assert.Equal(0, copy.Position.Y, precision: 9);
        Assert.Equal(-1, copy.Position.Z, precision: 9);
    }

    [Fact]
    public void MirrorTwin_standing_tank_spreads_along_world_X()
    {
        var copy = EditorSymmetry.MirrorTwin(
            Pose.Identity, new Pose(new Vec3(2, 1, 0.5), Quat.Identity), Vec3.UnitY);
        Assert.Equal(-2, copy.Position.X, precision: 9);
        Assert.Equal(1, copy.Position.Y, precision: 9);
        Assert.Equal(0.5, copy.Position.Z, precision: 9);
    }

    [Fact]
    public void MirrorTwin_laying_tank_spreads_left_right_not_up_down()
    {
        // A rover's or plane's own chassis is exactly this case — lying
        // down, cylinder along world Z. Two wheels/wings must land at the
        // same height (Y unchanged), mirrored to the other side (X
        // flipped) — not one above the other, which an earlier version of
        // MirrorTwin produced by flipping Y instead.
        var parent = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0));
        var copy = EditorSymmetry.MirrorTwin(
            parent, new Pose(new Vec3(0.5, 2, 1), Quat.Identity), Vec3.UnitY);
        Assert.Equal(-0.5, copy.Position.X, precision: 9);
        Assert.Equal(2, copy.Position.Y, precision: 9);
        Assert.Equal(1, copy.Position.Z, precision: 9);
    }

    [Fact]
    public void MirrorTwin_sphRoverChassis_mirrorsSidewaysAndKeepsWheelsUpright()
    {
        // The real measured case, taken from a live SPH scene: two fuelTanks
        // stacked along assembly +Y (the SPH lays that along the floor via a
        // 90°-about-X PresentationRoot, so assembly +Z is the hangar's up),
        // with a roverWheel1 surface-attached at assembly (0.9343, 0.9762, 0)
        // against the tank at (0, 0.654, 0). The wheel's node_attach points
        // along its own local +X (roverWheelM1.cfg), so the primary is turned
        // 180° about the hangar vertical to aim that at the hull.
        var hangarUp = Vec3.UnitZ;
        var parent = new Pose(new Vec3(0, 0.654, 0), Quat.Identity);
        var primary = new Pose(
            new Vec3(0.9343255, 0.9762404, 0),
            Quat.FromAxisAngle(hangarUp, System.Math.PI));

        var copy = EditorSymmetry.MirrorTwin(parent, primary, hangarUp);

        // Mirrored sideways; same station along the tank, same height.
        Assert.Equal(-0.9343255, copy.Position.X, precision: 6);
        Assert.Equal(0.9762404, copy.Position.Y, precision: 6);
        Assert.Equal(0, copy.Position.Z, precision: 6);

        // The primary's mount aims at the hull from the +X side (local +X →
        // −X); the copy sits on the −X side and must aim back the other way.
        var primaryMount = primary.Rotation.Rotate(Vec3.UnitX);
        var copyMount = copy.Rotation.Rotate(Vec3.UnitX);
        Assert.Equal(-1, primaryMount.X, precision: 6);
        Assert.Equal(1, copyMount.X, precision: 6);

        // And both wheels stay upright — the hangar vertical is untouched.
        Assert.Equal(1, copy.Rotation.Rotate(hangarUp).Z, precision: 6);
    }

    [Fact]
    public void MirrorTwin_offAxisMount_and_keepsTheHangarVertical()
    {
        // A part bolted to the side of a standing tank: its own local +X points out along the girth, so the copy must turn to face
        // outward at its own position. Whatever local axis points up in the hangar on the primary still points up on the copy.
        var copy = EditorSymmetry.MirrorTwin(Pose.Identity, new Pose(new Vec3(2, 1, 0), Quat.Identity), Vec3.UnitY);
        var outward = copy.Rotation.Rotate(Vec3.UnitX);
        Assert.Equal(-1, outward.X, precision: 9);
        Assert.Equal(0, outward.Y, precision: 9);
        Assert.Equal(0, outward.Z, precision: 9);
        var up = copy.Rotation.Rotate(Vec3.UnitY);
        Assert.Equal(0, up.X, precision: 9);
        Assert.Equal(1, up.Y, precision: 9);
        Assert.Equal(0, up.Z, precision: 9);
    }

    [Fact]
    public void ImagesAbout_radial_2_flips_across_the_tank_midline_keeping_height_and_foreaft()
    {
        // Assembly (2,1,1): right of, above and in front of an identity tank. Radial keeps
        // height and fore/aft and flips left/right. Mirror 180 around the stack also
        // sends it to the back.
        var primary = new Pose(new Vec3(2, 1, 1), Quat.Identity);
        // Plan 560: Radial 2x is the plane reflection, Mirror the opposite side.
        var radial = EditorSymmetry.ImagesAbout(primary, Pose.Identity, EditorSymmetryMethod.Radial, 2)[1];
        // Plan 633b: the opposite-side Mirror is the assembly building's (aimOpposite); the spaceplane hangar's is the plane reflection.
        var mirror = EditorSymmetry.ImagesAbout(primary, Pose.Identity, EditorSymmetryMethod.Mirror, 2, aimOpposite: true)[1];

        Assert.Equal(-primary.Position.X, radial.Position.X, precision: 9);
        Assert.Equal(primary.Position.Y, radial.Position.Y, precision: 9);
        Assert.Equal(primary.Position.Z, radial.Position.Z, precision: 9);
        Assert.Equal(primary.Position.Y, mirror.Position.Y, precision: 9);
        Assert.True(System.Math.Abs(mirror.Position.Z - radial.Position.Z) > 1e-6,
            "Radial must keep fore/aft; Mirror 2x around the stack flips it.");
    }

    [Fact]
    public void ImagesAbout_radial_2_spacing_depends_on_how_far_off_the_midline_you_click()
    {
        var close = ToBody(EditorSymmetry.ImagesAbout(
            new Pose(new Vec3(0.5, 1, 1), Quat.Identity),
            Pose.Identity, EditorSymmetryMethod.Radial, 2)[1]);
        var far = ToBody(EditorSymmetry.ImagesAbout(
            new Pose(new Vec3(3, 1, 1), Quat.Identity),
            Pose.Identity, EditorSymmetryMethod.Radial, 2)[1]);
        Assert.True(System.Math.Abs(far.Position.X - close.Position.X) > 1.0,
            "Radial spacing must change with the click, not stay a fixed 90° follow.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Legal_mirror_counts_produce_n_evenly_spaced_poses_in_the_cylinder_frame(int n)
    {
        var primary = new Pose(new Vec3(3, 2, 0), Quat.Identity);
        var images = EditorSymmetry.Images(primary, EditorSymmetryMethod.Radial, n);
        Assert.Equal(n, images.Count);
        foreach (var pose in images)
        {
            Assert.Equal(2, pose.Position.Y, precision: 9);
            var r = System.Math.Sqrt(pose.Position.X * pose.Position.X + pose.Position.Z * pose.Position.Z);
            Assert.Equal(3, r, precision: 9);
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(9)]
    public void Radial_rejects_every_count_except_2(int n)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => EditorSymmetry.Images(Pose.Identity, EditorSymmetryMethod.Mirror, n));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(9)]
    public void Illegal_mirror_counts_throw(int n)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => EditorSymmetry.Images(Pose.Identity, EditorSymmetryMethod.Radial, n));
    }

    [Fact]
    public void ImagesAbout_mirror_3_rings_around_the_visual_cylinder()
    {
        var parent = new Pose(new Vec3(0, 5, 0), Quat.Identity);
        var primary = new Pose(new Vec3(2, 5, 0), Quat.Identity);
        var images = EditorSymmetry.ImagesAbout(primary, parent, EditorSymmetryMethod.Radial, 3);
        Assert.Equal(3, images.Count);
        foreach (var img in images)
        {
            // Same height on the stack (assembly Y), same radius in the XZ girth plane.
            Assert.Equal(primary.Position.Y, img.Position.Y, precision: 9);
            var dx = img.Position.X - parent.Position.X;
            var dz = img.Position.Z - parent.Position.Z;
            Assert.Equal(2, System.Math.Sqrt(dx * dx + dz * dz), precision: 9);
        }
    }

    [Fact]
    public void ImagesAbout_mirror_2_radial_decouplers_on_a_standing_tank_stay_level()
    {
        // Regression, from a saved craft: two radial decouplers surface-attached to a
        // standing fuelTank_long (centre y = -7.886) in Mirror 2x. The copy was saved at
        // y = -8.537 with rot (-1,0,0,0) instead of level with the primary at y = -7.235.
        // That is a 180 degree turn about Z instead of about the stack.
        var tank = new Pose(new Vec3(0, -7.886, 0), Quat.Identity);
        var primary = new Pose(new Vec3(0.628, -7.235, 0), new Quat(0, 1, 0, 0));

        var copy = EditorSymmetry.ImagesAbout(primary, tank, EditorSymmetryMethod.Mirror, 2)[1];

        Assert.Equal(-0.628, copy.Position.X, precision: 9);
        Assert.Equal(-7.235, copy.Position.Y, precision: 9);
        Assert.Equal(0, copy.Position.Z, precision: 9);
        // 180 about Y composed onto the primary's 180 about Y: back to identity. The copy
        // faces outward on its own side, and its up stays up.
        Assert.Equal(1, copy.Rotation.Rotate(Vec3.UnitY).Y, precision: 9);
        var localOutward = primary.Rotation.Inverse.Rotate(Vec3.UnitX);   // primary sits on +X
        Assert.Equal(-1, copy.Rotation.Rotate(localOutward).X, precision: 9);
    }

    [Fact]
    public void ImagesAbout_follows_the_parents_own_orientation_not_a_fixed_world_axis()
    {
        var standingParent = Pose.Identity;
        var lyingParent = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2));
        var primary = new Pose(new Vec3(2, 0, 1), Quat.Identity);

        // Plan 633b: Mirror 2x is a plane reflection in the spaceplane hangar (which also follows the parent's axis, but gives equal copies here); the ring of 3 shows the orientation dependence.
        var standingCopy = EditorSymmetry.ImagesAbout(primary, standingParent, EditorSymmetryMethod.Mirror, 3)[1];
        var lyingCopy = EditorSymmetry.ImagesAbout(primary, lyingParent, EditorSymmetryMethod.Mirror, 3)[1];

        Assert.False(
            System.Math.Abs(standingCopy.Position.X - lyingCopy.Position.X) < 1e-6
            && System.Math.Abs(standingCopy.Position.Y - lyingCopy.Position.Y) < 1e-6
            && System.Math.Abs(standingCopy.Position.Z - lyingCopy.Position.Z) < 1e-6,
            "The ring must rotate with the parent's own orientation, not a baked world axis.");
    }

    [Fact]
    public void MapByParent_copies_a_child_onto_the_sibling_parent()
    {
        var parentA = new Pose(new Vec3(2, 0, 0), Quat.Identity);
        var parentB = new Pose(new Vec3(-2, 0, 0), Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI));
        var child = new Pose(new Vec3(3, 0, 0), Quat.Identity);
        var mapped = EditorSymmetry.MapByParent(parentA, parentB, child);
        var localA = parentA.Inverse.Compose(child);
        var localB = parentB.Inverse.Compose(mapped);
        Assert.Equal(localA.Position.X, localB.Position.X, precision: 9);
        Assert.Equal(localA.Position.Y, localB.Position.Y, precision: 9);
        Assert.Equal(localA.Position.Z, localB.Position.Z, precision: 9);
    }

    [Fact]
    public void MapByParent_keeps_child_offset_when_root_orbits()
    {
        var pivot = Pose.Identity;
        var root = new Pose(new Vec3(2, 0, 0), Quat.Identity);
        var child = new Pose(new Vec3(3, 0.5, 0), Quat.Identity);
        var images = EditorSymmetry.ImagesAbout(root, pivot, EditorSymmetryMethod.Mirror, 2);
        var mapped = EditorSymmetry.MapByParent(root, images[1], child);
        var original = root.Inverse.Compose(child);
        var copied = images[1].Inverse.Compose(mapped);
        Assert.Equal(original.Position.X, copied.Position.X, precision: 9);
        Assert.Equal(original.Position.Y, copied.Position.Y, precision: 9);
        Assert.Equal(original.Position.Z, copied.Position.Z, precision: 9);
    }

    [Fact]
    public void MapByParent_sends_child_with_parent()
    {
        var parentA = new Pose(new Vec3(1, 0, 0), Quat.Identity);
        var parentB = EditorSymmetry.RotateAboutAssemblyY(parentA, System.Math.PI);
        var child = new Pose(new Vec3(2, 0, 0), Quat.Identity);
        var mapped = EditorSymmetry.MapByParent(parentA, parentB, child);
        Assert.Equal(-2, mapped.Position.X, precision: 9);
        Assert.Equal(0, mapped.Position.Y, precision: 9);
        Assert.Equal(0, mapped.Position.Z, precision: 9);
    }

    [Fact]
    public void SnapAroundCylinder_keeps_height_and_locks_to_45_deg()
    {
        var origin = Vec3.Zero;
        var cyl = Vec3.UnitY;
        var reference = Vec3.UnitX;
        // ~20° from +X toward +Z → nearest meridian is +X (0°).
        var angle = 20.0 * System.Math.PI / 180.0;
        var hit = new Vec3(System.Math.Cos(angle), 2.5, System.Math.Sin(angle));
        var snapped = EditorSymmetry.SnapAroundCylinder(hit, origin, cyl, reference, 8);
        Assert.Equal(2.5, snapped.Position.Y, precision: 9);
        Assert.Equal(1.0, snapped.Position.X, precision: 6);
        Assert.Equal(0.0, snapped.Position.Z, precision: 6);
    }

    [Fact]
    public void SnapAroundCylinder_half_step_goes_to_45()
    {
        var origin = Vec3.Zero;
        var angle = 22.5 * System.Math.PI / 180.0;
        var hit = new Vec3(System.Math.Cos(angle), 0, System.Math.Sin(angle));
        var snapped = EditorSymmetry.SnapAroundCylinder(hit, origin, Vec3.UnitY, Vec3.UnitX, 8);
        var expected = System.Math.PI / 4;
        Assert.Equal(System.Math.Cos(expected), snapped.Position.X, precision: 6);
        Assert.Equal(System.Math.Sin(expected), snapped.Position.Z, precision: 6);
        Assert.Equal(0, snapped.Position.Y, precision: 9);
    }

    [Fact]
    public void SnapAroundCylinder_on_axis_is_unchanged()
    {
        var hit = new Vec3(0, 3, 0);
        var snapped = EditorSymmetry.SnapAroundCylinder(hit, Vec3.Zero, Vec3.UnitY, Vec3.UnitX, 8);
        Assert.Equal(hit, snapped.Position);
    }
}
