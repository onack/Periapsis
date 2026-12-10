// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 353: the editor's surface attach on flat parts, the stack snap on screen, the mirror twin and the centre of lift, with numbers worked out by hand.</summary>
public class EditorFixes353Tests
{
    private static PartDefinition Part(string name, string nodes, string rules = "1,1,1,1,0") =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n rescaleFactor = 1\n{nodes}\n attachRules = {rules}\n}}\n");

    private static void Near(Vec3 expected, Vec3 actual, double eps = 1e-6)
    {
        Assert.True(System.Math.Abs(expected.X - actual.X) < eps && System.Math.Abs(expected.Y - actual.Y) < eps && System.Math.Abs(expected.Z - actual.Z) < eps,
            $"expected {expected}, got {actual}");
    }

    // ---- surface attach -------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_hit_on_a_cylinder_side_is_round_and_one_on_a_wings_face_or_edge_is_not()
    {
        var parent = Pose.Identity; // axis +Y
        Assert.True(EditorSurfaceAttach.IsOnRoundHull(parent, new Vec3(0.625, 0.3, 0), new Vec3(1, 0, 0)));
        Assert.True(EditorSurfaceAttach.IsOnRoundHull(parent, new Vec3(0, 1.0, 0.2), new Vec3(0, 1, 0))); // an end cap
        // A flat wing whose root is on the axis: its top face (normal +Z) at 1.5 m out along X is not round: the heading of the normal (Z) is a quarter turn from the radial (X).
        Assert.False(EditorSurfaceAttach.IsOnRoundHull(parent, new Vec3(1.5, 0.3, 0.09), new Vec3(0, 0, 1)));
    }

    [Fact]
    public void Resolve_leaves_a_flat_face_hit_where_the_ray_hit_it_and_keeps_its_normal()
    {
        // The parent's axis is Y; the ray hits a flat plate's top face (+Z) 1.5 m from the axis, a little off the X axis (z = 0.09). The old snap moved the point to the meridian and probed
        // along the radial direction, which found the plate's edge.
        var hit = new Vec3(-1.5, 0.4, 0.09);
        Vec3 point, normal;
        var result = EditorSurfaceAttach.Resolve(Pose.Identity, hit, new Vec3(0, 0, 1), new Vec3(-1.5, 0.4, 5), new Vec3(0, 0, -1), snap: true,
            (Vec3 origin, Vec3 direction, out Vec3 p, out Vec3 n) =>
            {
                // A probe that would find an edge at x = -2.5 for any ray with a horizontal component: the snap's re-probe along the radial normal.
                if (System.Math.Abs(direction.X) > 0.5)
                {
                    p = new Vec3(-2.5, origin.Y, 0.0);
                    n = new Vec3(-1, 0, 0);
                    return true;
                }
                p = hit;
                n = new Vec3(0, 0, 1);
                return true;
            });
        point = result.Point;
        normal = result.Normal;
        Near(hit, point);
        Near(new Vec3(0, 0, 1), normal);
    }

    [Fact]
    public void A_fuselage_node_on_its_own_hull_puts_the_part_outside_whatever_side_the_origin_is_on()
    {
        // Mk1 structural fuselage numbers: node 0.625 m out on -Z pointing back at the centre (+Z); the mesh centre is at the origin, which is on the node's direction side.
        var part = Part("fuselageA", " node_attach = 0,0,-0.625,0,0,1,1");
        var node = part.GetAttachmentNodes().First(n => n.Key == "node_attach");
        var hit = new EditorSurfaceHit(new Vec3(0.625, 0, 0), new Vec3(1, 0, 0));
        // The mesh centre as measured can sit a hair on either side of the origin (a 0.001 m mesh offset); the part must be outside both ways.
        foreach (var centreZ in new[] { -0.001, 0.0, 0.001 })
        {
            var pose = EditorSurfaceAttach.GhostPose(Pose.Identity, hit, node, new Vec3(0, 0, centreZ), 0, Quat.Identity);
            Near(hit.Point, pose.TransformPoint(new Vec3(0, 0, -0.625)));
            Assert.True(pose.Position.X > hit.Point.X + 0.5, $"the part's origin must lie outside the hull, it is at x = {pose.Position.X} (mesh centre z {centreZ})");
        }
    }

    [Fact]
    public void An_edge_normal_on_a_plate_is_turned_into_the_plane_and_a_face_normal_is_kept()
    {
        var thin = new Vec3(0, 0, 1);
        // A trailing edge bevelled 45 degrees between the face and the edge: out of the edge, in the plane.
        Near(new Vec3(0, -1, 0), EditorSurfaceAttach.FlattenEdgeNormal(new Vec3(0, -1, -1).Normalized, thin));
        var faceish = new Vec3(0, 0.2, 1).Normalized;
        Near(faceish, EditorSurfaceAttach.FlattenEdgeNormal(faceish, thin));
        Near(new Vec3(0, 0, -1), EditorSurfaceAttach.FlattenEdgeNormal(new Vec3(0, 0, -1), thin));
        // Plan 665: the grey swept wing's trailing bevel leans 32 degrees from the face (normal . thin 0.85): still an edge.
        Near(new Vec3(0.235, -0.468, 0).Normalized, EditorSurfaceAttach.FlattenEdgeNormal(new Vec3(0.235, -0.468, 0.852).Normalized, thin));
        Assert.Equal(0, EditorSurfaceAttach.FlatAxisOf(new Vec3(0.19, 1.9, 4.1)));
        Assert.Equal(2, EditorSurfaceAttach.FlatAxisOf(new Vec3(1.9, 4.1, 0.19)));
        Assert.Equal(-1, EditorSurfaceAttach.FlatAxisOf(new Vec3(1.25, 1.9, 1.25)));
    }

    [Fact]
    public void A_plate_on_a_plates_edge_lies_flush_with_its_body_outside_the_edge()
    {
        // The parent plate: thin along world Z, its trailing edge facing -Y. The held plate is an elevon: thin along its own Z, body (mesh centre from the node) along its own -Y, node
        // direction along its own X (the span), so the node direction says nothing about which way the body points.
        var elevon = Part("elevonA", " node_attach = 0,0,0,1,0,0,1");
        var node = elevon.GetAttachmentNodes().First(n => n.Key == "node_attach");
        var hit = new EditorSurfaceHit(new Vec3(-1.5, -3.1, 0), new Vec3(0, -1, 0));
        var pose = EditorSurfaceAttach.GhostPose(Pose.Identity, hit, node, new Vec3(0, -0.33, 0), 0, Quat.Identity, (Vec3.UnitZ, Vec3.UnitZ));
        Near(Vec3.UnitZ, pose.Rotation.Rotate(Vec3.UnitZ)); // the thin axes agree
        Near(new Vec3(0, -1, 0), pose.Rotation.Rotate(new Vec3(0, -1, 0))); // the body points out of the edge (local -Y onto the outward normal -Y)
        Near(hit.Point, pose.Position);
    }

    // ---- the stack snap on screen --------------------------------------------------------------------------------------------

    [Fact]
    public void The_stack_snap_takes_the_nearest_node_on_screen_over_every_part_not_the_first_part_in_range()
    {
        var pod = Part("podB", " node_stack_bottom = 0,-0.5,0,0,-1,0,1", "1,0,1,1,0");
        var tank = Part("tankB", " node_stack_top = 0,1,0,0,1,0,1\n node_stack_bottom = 0,-1,0,0,-1,0,1", "1,1,1,1,0");
        var engine = Part("engineB", " node_stack_top = 0,0.5,0,0,1,0,1", "1,0,1,1,0");
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("podB");
        // A tank hung off the side (3 m out in X, 4 m back in Z: far from the plane the ghost slides in, which holds the pod's centre).
        var tankId = draft.AttachAt(podId, new AttachmentNode("node_attach", 0, 0, 0, 0, 1, 0, null), "tankB", new AttachmentNode("node_attach", 0, 0, 0, 0, 1, 0, null), new Pose(new Vec3(3, 0, 4), Quat.Identity), null);
        Pose? PoseOf(string id) => draft.TryGetEntry(id, out var e) ? e.AssemblyPose : null;
        Func<string, PartDefinition?> lookup = n => new[] { pod, tank, engine }.FirstOrDefault(p => p.Name == n);

        // A camera looking down +Z from the origin side, pixels = 100 per metre in X and Y, depth ignored: the tank's bottom node (3, -1, 4) shows at (300, -100).
        (double, double)? Project(Vec3 p) => (p.X * 100, p.Y * 100);
        // The held engine's own node (its top, 0.5 above its origin) with the ghost origin at the cursor: put the cursor so the engine's top node lands at (300, -100) on screen,
        // while the ghost is on the plane z = 0 (the pod's centre plane), 4 m in front of the tank in depth.
        var ghost = new Vec3(3, -1.5, 0);
        var found = EditorPlacement.FindStackCandidate(draft, lookup, PoseOf, engine, ghost, Quat.Identity, Project);
        Assert.NotNull(found);
        Assert.Equal(tankId, found!.Value.ParentEntryId);
        Assert.Equal("node_stack_bottom", found.Value.ParentNode.Key);
        // In metres the same ghost is 4 m from the tank's node and finds nothing.
        Assert.Null(EditorPlacement.FindStackCandidate(draft, lookup, PoseOf, engine, ghost, Quat.Identity));
        // Over the pod's own node the pod is chosen even though the tank's node is also within the screen radius of nothing.
        var onPod = EditorPlacement.FindStackCandidate(draft, lookup, PoseOf, engine, new Vec3(0, -1.0, 0), Quat.Identity, Project);
        Assert.NotNull(onPod);
        Assert.Equal(podId, onPod!.Value.ParentEntryId);
    }

    // ---- the mirror twin ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_mirrored_plate_on_the_side_of_a_lying_tube_flips_outward_and_up_and_keeps_forward()
    {
        var tube = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0)); // lies along Z
        // A fin's own axes: +X the mount axis (outward), +Y the chord (along the tube here), +Z thin. Primary turned so local X is world +X, local Y world +Z, local Z world -Y (right-handed).
        var rotation = EditorSymmetry.FromBasis(Vec3.UnitX, Vec3.UnitZ, -Vec3.UnitY);
        var primary = new Pose(new Vec3(0.6, 0.1, 0.3), rotation);
        var twin = EditorSymmetry.MirrorTwin(tube, primary, Vec3.UnitY, keepForward: true, nodeDirLocal: new Vec3(1, 0, 0));
        Near(new Vec3(-0.6, 0.1, 0.3), twin.Position);
        Near(new Vec3(-1, 0, 0), twin.Rotation.Rotate(Vec3.UnitX)); // outward is the reflected outward
        Near(new Vec3(0, 0, 1), twin.Rotation.Rotate(Vec3.UnitY)); // the chord (forward) is kept
        Near(new Vec3(0, 1, 0), twin.Rotation.Rotate(Vec3.UnitZ)); // up and down swap

        // A fin on the upper right: its mount axis (local X) points out at 45 degrees up and to the right. The reflection across the centre plane (X -> -X) keeps the height.
        var outward = new Vec3(1, 1, 0).Normalized;
        var chord = Vec3.UnitZ;
        var thin = Vec3.Cross(outward, chord).Normalized;
        var angled = new Pose(new Vec3(0.5, 0.5, 0.2), EditorSymmetry.FromBasis(outward, chord, thin));
        var angledTwin = EditorSymmetry.MirrorTwin(tube, angled, Vec3.UnitY, keepForward: true, nodeDirLocal: new Vec3(1, 0, 0));
        Near(new Vec3(-0.5, 0.5, 0.2), angledTwin.Position);
        Near(new Vec3(-outward.X, outward.Y, outward.Z), angledTwin.Rotation.Rotate(Vec3.UnitX));
        Near(chord, angledTwin.Rotation.Rotate(Vec3.UnitY));
        // A proper rotation: the basis is right-handed.
        Near(angledTwin.Rotation.Rotate(Vec3.UnitZ), Vec3.Cross(angledTwin.Rotation.Rotate(Vec3.UnitX), angledTwin.Rotation.Rotate(Vec3.UnitY)));
    }

    [Fact]
    public void A_standing_part_mounted_under_the_tube_mirrors_across_its_axle_and_keeps_forward_and_upright()
    {
        // A landing gear: its mount axis is its own Y (the strut), turned to hang straight down from the belly of a tube lying along Z. Its axle is local X (lateral), forward local Z.
        var tube = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0));
        var rotation = EditorSymmetry.FromBasis(Vec3.UnitX, -Vec3.UnitY, -Vec3.UnitZ); // local Y points down; local Z points aft (right-handed: X x -Y = -Z)
        var primary = new Pose(new Vec3(0.5, -0.6, 0.8), rotation);
        var twin = EditorSymmetry.MirrorTwin(tube, primary, Vec3.UnitY, keepForward: false, nodeDirLocal: new Vec3(0, 1, 0));
        Near(new Vec3(-0.5, -0.6, 0.8), twin.Position);
        Near(rotation.Rotate(Vec3.UnitY), twin.Rotation.Rotate(Vec3.UnitY)); // the strut still points down
        Near(rotation.Rotate(Vec3.UnitZ), twin.Rotation.Rotate(Vec3.UnitZ)); // and the fore/aft axis is kept
        // The part's own axle axis is the negated one: in the world it ends up where it was (a gear is the same left or right), the part being mirrored across it.
        Near(rotation.Rotate(Vec3.UnitX), twin.Rotation.Rotate(Vec3.UnitX));
    }

    [Fact]
    public void A_standing_part_mounted_on_the_side_is_turned_about_the_vertical_so_it_stays_upright()
    {
        // A wheel on the side: its mount axis (and axle) is local X; up is local Y; fore/aft local Z. The only horizontal axis besides the mount is the fore/aft one, so that is the one
        // that flips (the wheel is the same wheel back to front); a pure rotation cannot keep outward, up and forward all at once.
        var tube = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0));
        var rotation = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI) * Quat.Identity; // X -> -X, Z -> -Z, Y up
        var primary = new Pose(new Vec3(0.7, -0.4, 0.8), rotation);
        var twin = EditorSymmetry.MirrorTwin(tube, primary, Vec3.UnitY, keepForward: false, nodeDirLocal: new Vec3(1, 0, 0));
        Near(new Vec3(-0.7, -0.4, 0.8), twin.Position);
        Near(Vec3.UnitY, twin.Rotation.Rotate(Vec3.UnitY)); // upright
        Near(new Vec3(1, 0, 0), twin.Rotation.Rotate(Vec3.UnitX)); // the axle aims the reflected way (primary: -X)
        Assert.False(EditorPlacement.KeepsForwardWhenMirrored(Part("roverWheel1", " node_attach = 0,0,0,1,0,0")));
        Assert.True(EditorPlacement.KeepsForwardWhenMirrored(Part("basicFin", " node_attach = 0,0,0,1,0,0")));
    }

    [Fact]
    public void A_part_on_one_of_a_mirror_pair_is_carried_to_the_other_by_reflection_not_by_the_turn_between_them()
    {
        // Two wings, one each side of a tube lying along Z, the right one turned half a turn about the tube from the left (what the mirror made of it). A sensor on the top (+Y) of the
        // left wing: its mount axis local Y points down onto the wing. On the right wing it must be on the top too, its mount axis still pointing down.
        var left = new Pose(new Vec3(-1.5, 0, 0), Quat.Identity);
        var right = new Pose(new Vec3(1.5, 0, 0), Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI));
        var sensor = new Pose(new Vec3(-1.2, 0.1, 0.4), EditorSymmetry.FromBasis(Vec3.UnitX, -Vec3.UnitY, -Vec3.UnitZ)); // mount axis (local Y) points down onto the top face
        var carried = EditorSymmetry.ReflectAcrossPair(left, right, sensor, Vec3.UnitY, new Vec3(0, 1, 0));
        Assert.NotNull(carried);
        Near(new Vec3(1.2, 0.1, 0.4), carried!.Value.Position);
        Near(new Vec3(0, -1, 0), carried.Value.Rotation.Rotate(Vec3.UnitY)); // still points down
        // The rigid map would have put it under the wing and turned it over.
        var rigid = EditorSymmetry.MapByParent(left, right, sensor);
        Assert.True(rigid.Position.Y < 0, "the rigid map takes the top of one wing to the bottom of the other");
    }

    // ---- the centre of lift -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_centre_of_lift_is_the_lift_weighted_mean_of_the_surfaces_lift_points()
    {
        var physics = DragCubeSamplerTests.Fixture();
        // Two wings in the assembly frame (broad face on Z), areas 50 and 100, at (0, 0, 0) and (3, -2, 0), no offsets: same curve, same angle, so the lifts are in the ratio of the areas.
        var parts = new List<CraftAssemblyPart>
        {
            new("w1", "wingSmall", new Pose(new Vec3(0, 0, 0), Quat.Identity), null),
            new("w2", "wingBig", new Pose(new Vec3(3, -2, 0), Quat.Identity), null),
            new("t1", "tank", new Pose(new Vec3(-9, 9, 9), Quat.Identity), null),
        };
        var surfaces = new Dictionary<string, LiftingSurfaceEntry>
        {
            ["wingSmall"] = new LiftingSurfaceEntry("wingSmall", 50, "Default"),
            ["wingBig"] = new LiftingSurfaceEntry("wingBig", 100, "Default"),
        };
        var centre = EditorCentreOfLift.Compute(parts, surfaces, physics);
        Assert.NotNull(centre);
        Near(new Vec3(2.0, -4.0 / 3.0, 0), centre!.Value, 1e-9);
        // A craft with no lifting surface has none.
        Assert.Null(EditorCentreOfLift.Compute(new[] { parts[2] }, surfaces, physics));
        // A surface that is disabled does not count.
        var only = EditorCentreOfLift.Compute(parts, surfaces, physics, p => p.PartName == "wingBig");
        Near(new Vec3(0, 0, 0), only!.Value, 1e-9);
    }

    [Fact]
    public void The_centre_of_lift_follows_a_surfaces_CoLOffset_in_its_own_axes()
    {
        var physics = DragCubeSamplerTests.Fixture();
        var parts = new List<CraftAssemblyPart> { new("w1", "wing", new Pose(new Vec3(1, 1, 0), Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2.0)), null) };
        var surfaces = new Dictionary<string, LiftingSurfaceEntry> { ["wing"] = new LiftingSurfaceEntry("wing", 50, "Default") };
        // The offset (0, -1.2, 0) in the part's axes, the part turned a quarter about Z: part -Y is assembly +X.
        var centre = EditorCentreOfLift.Compute(parts, surfaces, physics, null, _ => new Vec3(0, -1.2, 0));
        Near(new Vec3(2.2, 1, 0), centre!.Value, 1e-9);
    }
}
