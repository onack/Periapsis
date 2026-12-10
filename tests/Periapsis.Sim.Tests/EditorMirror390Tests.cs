// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 390: Mirror is the reflection opposite the aim, Radial is the rotation about the parent's axis.</summary>
public class EditorMirror390Tests
{
    private static void Near(Vec3 e, Vec3 a) => Assert.True((e - a).Magnitude < 1e-6, $"expected {e.X:F3},{e.Y:F3},{e.Z:F3} got {a.X:F3},{a.Y:F3},{a.Z:F3}");

    private static (EditorAssemblyDraft Draft, string Tank) Standing(EditorFacility f, EditorSymmetryMethod m, int count)
    {
        var draft = new EditorAssemblyDraft(f);
        var tank = draft.PlaceRoot("tankA");
        draft.ToolMethod = m;
        draft.RadialCount = count;
        return (draft, tank);
    }

    private static Pose Wing(double angleDegrees, double tiltDegrees)
    {
        var a = angleDegrees * System.Math.PI / 180.0;
        var pos = new Vec3(0.5 * System.Math.Cos(a), -1, 0.5 * System.Math.Sin(a));
        // local +X outward (the mount axis), then a tilt about the mount axis (X): a wing tilted up.
        var rot = (Quat.FromAxisAngle(Vec3.UnitY, -a) * Quat.FromAxisAngle(Vec3.UnitX, tiltDegrees * System.Math.PI / 180.0)).Normalized;
        return new Pose(pos, rot);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(251)]
    public void Vab_radial_2x_twin_is_the_reflection_across_the_plane_through_the_axis(double azimuth)
    {
        // Plan 560 (owner: "radial should act like a mirror"): Radial 2x is plan 558's plane reflection: the plane is fixed (normal X), only the offset across it flips, forward (Z) and height stay.
        var (draft, tank) = Standing(EditorFacility.VAB, EditorSymmetryMethod.Radial, 2);
        var primary = Wing(azimuth, 20);
        var copies = EditorSymmetryCopies.Collect(draft, tank, true, primary, Vec3.UnitY, null, true, new Vec3(1, 0, 0));
        if (System.Math.Abs(primary.Position.X) < 1e-4)
        {
            Assert.Empty(copies);
            return;
        }
        var twin = Assert.Single(copies).Pose;
        Near(new Vec3(-primary.Position.X, primary.Position.Y, primary.Position.Z), twin.Position);
        // The twin's mount axis points outward from the vessel axis on its own side.
        Assert.True(twin.Rotation.Rotate(Vec3.UnitX).X * twin.Position.X > 0);
        // Reflected, not rotated: a part moved forward on one side has its twin moved forward too.
        var forward = new Pose(primary.Position + new Vec3(0, 0, 0.3), primary.Rotation);
        var forwardTwin = Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, forward, Vec3.UnitY, null, true, new Vec3(1, 0, 0))).Pose;
        Near(new Vec3(0, 0, 0.3), forwardTwin.Position - twin.Position);
        var up = new Pose(primary.Position + new Vec3(0, 0.3, 0), primary.Rotation);
        var upTwin = Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, up, Vec3.UnitY, null, true, new Vec3(1, 0, 0))).Pose;
        Near(new Vec3(0, 0.3, 0), upTwin.Position - twin.Position);
        // Under Mirror (the opposite side) the same forward move sends the twin the other way.
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        var r0 = Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, primary, Vec3.UnitY, null, true, new Vec3(1, 0, 0))).Pose;
        var r1 = Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, forward, Vec3.UnitY, null, true, new Vec3(1, 0, 0))).Pose;
        Near(new Vec3(0, 0, -0.3), r1.Position - r0.Position);
    }

    [Fact]
    public void Sph_radial_2x_keeps_forward_moves_forward_and_flips_only_the_lateral_offset()
    {
        // Plan 560: Radial 2x is the vertical plane along the craft (the fuselage's axis is assembly Y, up is the hangar's vertical): along the axis and up stay, only the lateral offset flips.
        // Mirror is the opposite side (half turn about the axis).
        var up = EditorFacilityFrame.SphRoot.Inverse.Rotate(Vec3.UnitY);
        var lateral = Vec3.Cross(Vec3.UnitY, up).Normalized;
        var primary = new Pose(Vec3.UnitY * -1 + lateral * 0.6 + up * 0.1, Quat.Identity);
        Pose Twin(EditorSymmetryMethod m, Vec3 move)
        {
            var (draft, tank) = Standing(EditorFacility.SPH, m, 2);
            var p = new Pose(primary.Position + move, primary.Rotation);
            return Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, p, up, null, true, new Vec3(1, 0, 0))).Pose;
        }
        foreach (var move in new[] { Vec3.UnitY * 0.3, up * 0.3 })
        {
            var mirror = Twin(EditorSymmetryMethod.Radial, move) .Position - Twin(EditorSymmetryMethod.Radial, Vec3.Zero).Position;
            Near(move, mirror);
        }
        var mirrorBase = Twin(EditorSymmetryMethod.Radial, Vec3.Zero).Position;
        Near(primary.Position - lateral * (2 * Vec3.Dot(primary.Position, lateral)), mirrorBase);
        // Mirror is the half turn about the axis (the opposite side): up flips as well as the lateral offset, along the axis stays.
        var r0 = Twin(EditorSymmetryMethod.Mirror, Vec3.Zero).Position;
        Near(Vec3.UnitY * 0.3,Twin(EditorSymmetryMethod.Mirror, Vec3.UnitY * 0.3).Position - r0);
        // Plan 633b: in the spaceplane hangar Mirror is the vertical-plane reflection too: up stays (the twin hangs at the primary's height).
        Near(up * 0.3, Twin(EditorSymmetryMethod.Mirror, up * 0.3).Position - r0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(251)]
    public void Mirror_2x_puts_the_twin_exactly_on_the_opposite_side_with_the_mirrored_orientation(double azimuth)
    {
        // Plan 560 (owner: "mirror mode should place a part exactly on the opposite side"): the half turn's position, the mirror image's orientation.
        var (draft, tank) = Standing(EditorFacility.VAB, EditorSymmetryMethod.Mirror, 2);
        var primary = Wing(azimuth, 20);
        var twin = Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, primary, Vec3.UnitY, null, true, new Vec3(1, 0, 0))).Pose;
        var half = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI);
        Near(half.Rotate(primary.Position), twin.Position);
        // The mount axis points outward on the twin's own side, and the frame is a proper rotation (not a reflection).
        Assert.True(Vec3.Dot(twin.Rotation.Rotate(Vec3.UnitX), new Vec3(twin.Position.X, 0, twin.Position.Z).Normalized) > 0.99);
        Near(twin.Rotation.Rotate(Vec3.UnitZ), Vec3.Cross(twin.Rotation.Rotate(Vec3.UnitX), twin.Rotation.Rotate(Vec3.UnitY)));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Mirror_n_rotates_evenly_about_the_axis(int n)
    {
        // Plan 561 (owner): Mirror keeps the rings of 3x and up; Radial is 1x/2x only.
        var (draft, tank) = Standing(EditorFacility.VAB, EditorSymmetryMethod.Mirror, n);
        var primary = Wing(30, 20);
        var copies = EditorSymmetryCopies.Collect(draft, tank, true, primary, Vec3.UnitY, null, true, new Vec3(1, 0, 0));
        Assert.Equal(n - 1, copies.Count);
        for (var k = 1; k < n; k++)
        {
            var turn = Quat.FromAxisAngle(Vec3.UnitY, -2 * System.Math.PI * k / n);
            Near(turn.Rotate(primary.Position), copies[k - 1].Pose.Position);
        }
    }

    [Fact]
    public void Mirror_count_is_clamped_to_two_and_defaults_follow_the_facility()
    {
        Assert.Equal(EditorSymmetryMethod.Radial, new EditorAssemblyDraft(EditorFacility.SPH).ToolMethod);
        Assert.Equal(EditorSymmetryMethod.Mirror, new EditorAssemblyDraft(EditorFacility.VAB).ToolMethod);
        var d = new EditorAssemblyDraft(EditorFacility.VAB) { RadialCount = 4 };
        Assert.Equal(4, d.RadialCount); // Mirror keeps its larger counts
        d.ToggleMethod();
        Assert.Equal(EditorSymmetryMethod.Radial, d.ToolMethod);
        Assert.Equal(2, d.RadialCount); // Radial drops to 2x
    }

    [Fact]
    public void Sph_mirror_stays_across_the_centre_plane()
    {
        var (draft, tank) = Standing(EditorFacility.SPH, EditorSymmetryMethod.Mirror, 2);
        var primary = Wing(0, 0);
        var twin = Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, primary, Vec3.UnitY, null, true, new Vec3(1, 0, 0))).Pose;
        Near(new Vec3(-0.5, -1, 0), twin.Position);
    }
}
