// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

public class AssemblyToBodyTests
{
    // --- Position mapping: assembly +Y → body +Z ---

    [Fact]
    public void Position_maps_assembly_Y_to_body_Z_and_assembly_X_to_body_minus_X_and_keeps_the_origin()
    {
        var body = CraftAssembly.AssemblyToBodyPosition(new Vec3(0, 2, 0));
        Assert.Equal(0, body.X, precision: 9);
        Assert.Equal(0, body.Y, precision: 9);
        Assert.Equal(2, body.Z, precision: 9);

        Assert.Equal(Vec3.Zero, CraftAssembly.AssemblyToBodyPosition(Vec3.Zero));

        // Plan 281: the file's +X is the craft's right as built; the sim's right is nose x up, the body's -X.
        var right = CraftAssembly.AssemblyToBodyPosition(new Vec3(3, 0, 0));
        Assert.Equal(-3, right.X, precision: 9);
        Assert.Equal(0, right.Y, precision: 9);
        Assert.Equal(0, right.Z, precision: 9);
    }

    // --- Orientation mapping: conjugation, not composition ---

    [Fact]
    public void Conjugation_not_composition_non_identity_rotation_and_identity_stays_identity()
    {
        var identity = CraftAssembly.AssemblyToBodyOrientation(Quat.Identity);
        Assert.Equal(0, identity.X, precision: 9);
        Assert.Equal(0, identity.Y, precision: 9);
        Assert.Equal(0, identity.Z, precision: 9);
        Assert.Equal(1, identity.W, precision: 9);

        // 45° about assembly +Y — a non-identity, non-180° rotation that
        // distinguishes conjugation (q' = B*q*B⁻¹) from composition (q' = B*q).
        // Composition would return B*q ≠ identity when q = identity, and for
        // a non-trivial q the results differ.
        var assemblyRot = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 4.0);
        var body = CraftAssembly.AssemblyToBodyOrientation(assemblyRot);

        // Conjugation by B and the mirror (plan 281) maps assembly +Y rotation to a body rotation about the stack axis, turned the other way:
        // the reflection reverses the sense of a turn about an axis it does not lie along. 45 degrees about assembly +Y becomes 45 degrees about body -Z.
        var expected = Quat.FromAxisAngle(-Vec3.UnitZ, System.Math.PI / 4.0);
        Assert.Equal(expected.X, body.X, precision: 6);
        Assert.Equal(expected.Y, body.Y, precision: 6);
        Assert.Equal(expected.Z, body.Z, precision: 6);
        Assert.Equal(expected.W, body.W, precision: 6);

        // Verify it is NOT composition (B * q):
        var composed = (CraftAssembly.AssemblyToBodyBasis * assemblyRot).Normalized;
        var isComposition = System.Math.Abs(body.X - composed.X) < 1e-6
                         && System.Math.Abs(body.Y - composed.Y) < 1e-6
                         && System.Math.Abs(body.Z - composed.Z) < 1e-6
                         && System.Math.Abs(body.W - composed.W) < 1e-6;
        Assert.False(isComposition, "Result matches composition B*q — should be conjugation B*q*B⁻¹");
    }

    // --- The reflection (plan 281) ---

    [Fact]
    public void The_map_is_a_reflection_that_keeps_lengths_and_reverses_handedness()
    {
        var a = new Vec3(1.2, -0.7, 2.1);
        var b = new Vec3(-0.4, 1.9, 0.6);
        var ta = CraftAssembly.AssemblyToBodyPosition(a);
        var tb = CraftAssembly.AssemblyToBodyPosition(b);
        Assert.Equal(a.Magnitude, ta.Magnitude, precision: 9);
        Assert.Equal(Vec3.Dot(a, b), Vec3.Dot(ta, tb), precision: 9);
        // The cross product of two mapped vectors is the mapped cross product turned into its axial form: the negative of the polar map.
        var cross = Vec3.Cross(ta, tb);
        var viaAxial = CraftAssembly.AssemblyAxialToBody(Vec3.Cross(a, b));
        Assert.Equal(viaAxial.X, cross.X, precision: 9);
        Assert.Equal(viaAxial.Y, cross.Y, precision: 9);
        Assert.Equal(viaAxial.Z, cross.Z, precision: 9);
    }

    [Fact]
    public void A_part_axis_carried_through_its_rotation_is_the_map_of_the_rotated_axis_and_the_conjugated_rotation_agrees()
    {
        var q = Quat.FromAxisAngle(new Vec3(0.3, 1, 0.1).Normalized, 0.8);
        var axis = new Vec3(0.2, 0.9, -0.4).Normalized;
        var direct = CraftAssembly.PartAxisToBody(q, axis);
        // The rotation conjugated by the map, applied to the mapped axis, gives the same direction.
        var viaConjugate = CraftAssembly.AssemblyToBodyOrientation(q).Rotate(CraftAssembly.AssemblyToBodyPosition(axis));
        Assert.Equal(direct.X, viaConjugate.X, precision: 9);
        Assert.Equal(direct.Y, viaConjugate.Y, precision: 9);
        Assert.Equal(direct.Z, viaConjugate.Z, precision: 9);
    }

    // --- Full pose mapping ---

    [Fact]
    public void Full_pose_maps_position_and_orientation()
    {
        var assemblyPose = new Pose(
            new Vec3(0, 2, 0),
            Quat.Identity);
        var body = CraftAssembly.AssemblyToBodyPose(assemblyPose);
        Assert.Equal(0, body.Position.X, precision: 9);
        Assert.Equal(0, body.Position.Y, precision: 9);
        Assert.Equal(2, body.Position.Z, precision: 9);
        Assert.Equal(Quat.Identity, body.Rotation);
    }

    // --- Body → assembly (inverse) mapping ---

    [Fact]
    public void BodyToAssemblyPose_is_the_inverse_of_AssemblyToBodyPose()
    {
        var assemblyPose = new Pose(
            new Vec3(1, 2, 3),
            Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 3.0));

        var roundTripped = CraftAssembly.BodyToAssemblyPose(CraftAssembly.AssemblyToBodyPose(assemblyPose));

        Assert.Equal(assemblyPose.Position.X, roundTripped.Position.X, precision: 9);
        Assert.Equal(assemblyPose.Position.Y, roundTripped.Position.Y, precision: 9);
        Assert.Equal(assemblyPose.Position.Z, roundTripped.Position.Z, precision: 9);
        Assert.Equal(assemblyPose.Rotation.X, roundTripped.Rotation.X, precision: 9);
        Assert.Equal(assemblyPose.Rotation.Y, roundTripped.Rotation.Y, precision: 9);
        Assert.Equal(assemblyPose.Rotation.Z, roundTripped.Rotation.Z, precision: 9);
        Assert.Equal(assemblyPose.Rotation.W, roundTripped.Rotation.W, precision: 9);
    }

    /// <summary>
    /// Regression for the vessel-editor placement bug: mating two attach nodes' raw local
    /// position/direction in assembly space (<see cref="EditorAssemblyDraft.ComputeChildPose"/>)
    /// and then rendering the result via <see cref="CraftAssembly.AssemblyToBodyPose"/> does NOT
    /// reproduce the same node-to-node "touching" position as mating directly against the
    /// parent's already-rendered (body-space) transform — because a node's raw local vectors are
    /// never themselves reinterpreted through the assembly↔body change of basis, so
    /// <see cref="CraftAssembly.AssemblyToBodyOrientation"/>'s conjugation only preserves that
    /// relationship when both sides start out in the same frame. Mating in body space and
    /// converting the result back with <see cref="CraftAssembly.BodyToAssemblyPose"/> — what
    /// <c>PlacementController.ComputeGhostPose</c>/<c>CommitPlacement</c> now do — must keep
    /// producing a node that, once re-rendered, sits exactly on the parent's own rendered node.
    /// </summary>
    [Fact]
    public void Mating_in_body_space_and_converting_back_keeps_nodes_touching_after_rerender()
    {
        var parentAssembly = Pose.Identity;
        var parentBody = CraftAssembly.AssemblyToBodyPose(parentAssembly);

        var parentNodeLocalPos = new Vec3(0, 1, 0);
        var parentNodeLocalDir = new Vec3(0, 1, 0);
        var childNodeLocalPos = new Vec3(0, -1, 0);
        var childNodeLocalDir = new Vec3(0, -1, 0);

        // Mate directly in body space, against the parent's rendered transform.
        var parentNodeWorld = parentBody.TransformPoint(parentNodeLocalPos);
        var parentDirWorld = parentBody.Rotation.Rotate(parentNodeLocalDir).Normalized;
        var childRot = FromToRotation(childNodeLocalDir, -parentDirWorld);
        var childBodyPos = parentNodeWorld - childRot.Rotate(childNodeLocalPos);
        var childBody = new Pose(childBodyPos, childRot);

        // Store for the draft, then render exactly as RebuildPreview would.
        var childAssembly = CraftAssembly.BodyToAssemblyPose(childBody);
        var childRenderedBody = CraftAssembly.AssemblyToBodyPose(childAssembly);

        var parentNodeRendered = parentBody.TransformPoint(parentNodeLocalPos);
        var childNodeRendered = childRenderedBody.TransformPoint(childNodeLocalPos);

        Assert.Equal(parentNodeRendered.X, childNodeRendered.X, precision: 6);
        Assert.Equal(parentNodeRendered.Y, childNodeRendered.Y, precision: 6);
        Assert.Equal(parentNodeRendered.Z, childNodeRendered.Z, precision: 6);
    }

    private static Quat FromToRotation(Vec3 from, Vec3 to)
    {
        var dot = Vec3.Dot(from, to);
        if (dot > 1.0 - 1e-9)
            return Quat.Identity;
        var cross = Vec3.Cross(from, to);
        return new Quat(cross.X, cross.Y, cross.Z, 1.0 + dot).Normalized;
    }
}

public class QuatUnityHandednessTests
{
    [Fact]
    public void Sim_90_about_Z_maps_to_Unity_90_about_Y_and_Y_to_Z()
    {
        // Sim: 90° about +Z (up in sim) → Unity: 90° about +Y (up in Unity)
        var up = Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2.0).ToUnityHandedness();
        var expectedUp = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2.0);
        Assert.Equal(expectedUp.X, up.X, precision: 6);
        Assert.Equal(expectedUp.Y, up.Y, precision: 6);
        Assert.Equal(expectedUp.Z, up.Z, precision: 6);
        Assert.Equal(expectedUp.W, up.W, precision: 6);

        var sideways = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2.0).ToUnityHandedness();
        var expectedSideways = Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2.0);
        Assert.Equal(expectedSideways.X, sideways.X, precision: 6);
        Assert.Equal(expectedSideways.Y, sideways.Y, precision: 6);
        Assert.Equal(expectedSideways.Z, sideways.Z, precision: 6);
        Assert.Equal(expectedSideways.W, sideways.W, precision: 6);
    }

    [Fact]
    public void Sim_90_about_X_negates_in_Unity_handedness_and_identity_stays_identity()
    {
        // X is unchanged by the Y↔Z swap, but handedness flips rotation direction
        var sim = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0);
        var unity = sim.ToUnityHandedness();
        var expected = Quat.FromAxisAngle(Vec3.UnitX, -System.Math.PI / 2.0);
        Assert.Equal(expected.X, unity.X, precision: 6);
        Assert.Equal(expected.Y, unity.Y, precision: 6);
        Assert.Equal(expected.Z, unity.Z, precision: 6);
        Assert.Equal(expected.W, unity.W, precision: 6);

        var identity = Quat.Identity.ToUnityHandedness();
        Assert.Equal(0, identity.X, precision: 12);
        Assert.Equal(0, identity.Y, precision: 12);
        Assert.Equal(0, identity.Z, precision: 12);
        Assert.Equal(1, identity.W, precision: 12);
    }
}
