// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 274: the shared editor placement rules, with numbers worked out by hand on small parts written inline (rescaleFactor 1, so node positions are metres).
/// </summary>
public class EditorPlacementTests
{
    private static PartDefinition Part(string name, string nodes, string rules = "1,1,1,1,0") =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n rescaleFactor = 1\n{nodes}\n attachRules = {rules}\n}}\n");

    // A pod: bottom node 0.5 below its origin pointing down, size 1.
    private static readonly PartDefinition Pod = Part("podA",
        " node_stack_bottom = 0,-0.5,0,0,-1,0,1\n node_attach = 0.4,0,0,1,0,0", "1,0,1,1,0");

    // A tank 2 m tall: top node 1 m above its origin pointing up, bottom 1 m below pointing down, size 1.
    private static readonly PartDefinition Tank = Part("tankA",
        " node_stack_top = 0,1,0,0,1,0,1\n node_stack_bottom = 0,-1,0,0,-1,0,1\n node_attach = 0.625,0,0,1,0,0,1");

    private static readonly PartDefinition Fin = Part("finA", " node_attach = 0,0,0,1,0,0", "0,1,0,1,1");

    private static Func<string, PartDefinition?> Lookup(params PartDefinition[] parts) =>
        name => parts.FirstOrDefault(p => p.Name == name);

    private static void Near(double expected, double actual, double eps = 1e-9) =>
        Assert.True(System.Math.Abs(expected - actual) < eps, $"expected {expected}, got {actual}");

    private static void Near(Vec3 expected, Vec3 actual, double eps = 1e-9)
    {
        Near(expected.X, actual.X, eps);
        Near(expected.Y, actual.Y, eps);
        Near(expected.Z, actual.Z, eps);
    }

    private static AttachmentNode Node(PartDefinition part, string key) => part.GetAttachmentNodes().First(n => n.Key == key);

    // ---- stack mate ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void Stack_mate_puts_the_tank_one_and_a_half_metres_below_the_pod_with_the_nodes_coincident_and_opposed()
    {
        // Pod node: (0,-0.5,0) outward -Y. The tank's top node (0,1,0) outward +Y must meet it: no turn is needed
        // (+Y is already the opposite of -Y), and the tank's origin sits 1 m below the pod's node: (0,-1.5,0).
        var pose = EditorPlacement.StackGhostPose(Pose.Identity, Node(Pod, "node_stack_bottom"), Node(Tank, "node_stack_top"), Quat.Identity);
        Near(new Vec3(0, -1.5, 0), pose.Position);
        Near(new Vec3(0, -0.5, 0), pose.TransformPoint(Position(Tank, "node_stack_top")));
        var childDir = pose.Rotation.Rotate(new Vec3(0, 1, 0));
        var parentDir = new Vec3(0, -1, 0);
        Near(-1.0, Vec3.Dot(childDir, parentDir));

        // Parent turned +90 degrees about Z: local -Y becomes world +X, so its bottom node is at (0.5, 0, 0) pointing +X.
        // The tank's top node must point -X, so the tank is turned to lie along X with its top at the node.
        var parent = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2));
        var turned = EditorPlacement.StackGhostPose(parent, Node(Pod, "node_stack_bottom"), Node(Tank, "node_stack_top"), Quat.Identity);
        Near(new Vec3(0.5, 0, 0), turned.TransformPoint(Position(Tank, "node_stack_top")), 1e-9);
        Near(new Vec3(-1, 0, 0), turned.Rotation.Rotate(new Vec3(0, 1, 0)), 1e-9);
        Near(new Vec3(1.5, 0, 0), turned.Position, 1e-9);
    }

    private static Vec3 Position(PartDefinition part, string key) => EditorPlacement.Position(Node(part, key));

    [Fact]
    public void Mating_node_is_the_stack_node_most_opposed_to_the_parent_node()
    {
        // Parent bottom node points down: the tank's top node (pointing up) mates, not its bottom one.
        Assert.True(EditorPlacement.TryGetMatingNode(Tank.GetAttachmentNodes(), Node(Pod, "node_stack_bottom"), out var child));
        Assert.Equal("node_stack_top", child.Key);
        // Parent top node points up: the tank's bottom node mates.
        Assert.True(EditorPlacement.TryGetMatingNode(Tank.GetAttachmentNodes(), Node(Tank, "node_stack_top"), out child));
        Assert.Equal("node_stack_bottom", child.Key);
        // A part with no stack node cannot mate with a stack node; a surface node mates with node_attach.
        Assert.False(EditorPlacement.TryGetMatingNode(Fin.GetAttachmentNodes(), Node(Pod, "node_stack_bottom"), out _));
        Assert.True(EditorPlacement.TryGetMatingNode(Fin.GetAttachmentNodes(), Node(Pod, "node_attach"), out child));
        Assert.Equal("node_attach", child.Key);
    }

    // ---- legality -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Stack_mate_verdicts_oversize_is_legal_rules_refuse_and_occupied_refuses()
    {
        // Plan 490: a size-3 node on a size-1 node (a 10 m heat shield on a capsule) is allowed.
        var wide = Part("wideA", " node_stack_top = 0,1,0,0,1,0,3");
        var verdict = EditorPlacement.EvaluateStackMate(wide, Pod, Node(Pod, "node_stack_bottom"), occupied: false);
        Assert.True(verdict.IsLegal);
        Assert.Equal("node_stack_top", verdict.ChildNode.Key);

        // A part whose attach rules forbid stack nodes is refused with the rules reason.
        var noStack = Part("noStackA", " node_stack_top = 0,1,0,0,1,0,1", "0,1,0,1,0");
        var refused = EditorPlacement.EvaluateStackMate(noStack, Pod, Node(Pod, "node_stack_bottom"), occupied: false);
        Assert.False(refused.IsLegal);
        Assert.Contains("attach rules", refused.Reason);
        Assert.Contains("01010", refused.Reason);

        // An occupied node is refused, and a free matching one is legal.
        Assert.False(EditorPlacement.EvaluateStackMate(Tank, Pod, Node(Pod, "node_stack_bottom"), occupied: true).IsLegal);
        var ok = EditorPlacement.EvaluateStackMate(Tank, Pod, Node(Pod, "node_stack_bottom"), occupied: false);
        Assert.True(ok.IsLegal);
        Assert.Equal("node_stack_top", ok.ChildNode.Key);
    }

    [Fact]
    public void A_part_held_upside_down_mates_with_the_node_that_now_faces_the_parent_and_snaps()
    {
        // Plan 490: an engine (top node up, bottom node down) turned half a turn about X holds its top node pointing down, so on a tank's top node (pointing up) the
        // node that mates is the engine's TOP one, not its bottom. The held node's place under the turn must be the one that is within snap range.
        var engine = Part("engineA", " node_stack_top = 0,0.5,0,0,1,0,1\n node_stack_bottom = 0,-0.5,0,0,-1,0,1");
        var draft = new EditorAssemblyDraft();
        var tankId = draft.PlaceRoot("tankA");
        Pose? PoseOf(string id) => draft.TryGetEntry(id, out var e) ? e.AssemblyPose : null;
        var flipped = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI);

        // Upright, the bottom node mates (unchanged).
        var upright = EditorPlacement.FindStackCandidate(draft, Lookup(Tank, engine), PoseOf, engine, new Vec3(0, 1.5, 0), Quat.Identity);
        Assert.NotNull(upright);
        Assert.Equal("node_stack_bottom", upright!.Value.ChildNode.Key);

        // Flipped, held with its top node at the tank's top node (origin 0.5 m above it).
        var found = EditorPlacement.FindStackCandidate(draft, Lookup(Tank, engine), PoseOf, engine, new Vec3(0, 1.5, 0), flipped);
        Assert.NotNull(found);
        Assert.Equal(tankId, found!.Value.ParentEntryId);
        Assert.Equal("node_stack_top", found.Value.ChildNode.Key);
        Near(0.0, found.Value.DistanceMetres, 1e-6);
        Assert.True(EditorPlacement.EvaluateStackMate(engine, Tank, found.Value.ParentNode, occupied: false, flipped, Quat.Identity).IsLegal);

        // The snap pose keeps the flip: the top node on the tank's node, still pointing down.
        var pose = EditorPlacement.StackGhostPose(Pose.Identity, found.Value.ParentNode, found.Value.ChildNode, flipped);
        Near(new Vec3(0, 1, 0), pose.TransformPoint(Position(engine, "node_stack_top")), 1e-9);
        Near(new Vec3(0, -1, 0), pose.Rotation.Rotate(new Vec3(0, 1, 0)), 1e-9);

        // Turned a quarter about X (nodes horizontal): no node faces the parent's, the most opposed one still mates and nothing throws.
        Assert.True(EditorPlacement.TryGetMatingNode(engine.GetAttachmentNodes(), Node(Tank, "node_stack_top"), out _, Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2)));

        // A parent turned the other way (a tank hung below, bottom node pointing up): the upright engine's top node mates.
        Assert.True(EditorPlacement.TryGetMatingNode(engine.GetAttachmentNodes(), Node(Tank, "node_stack_top"), out var viaParent, Quat.Identity, flipped));
        Assert.Equal("node_stack_top", viaParent.Key);
    }

    [Fact]
    public void Stack_candidate_needs_the_held_node_within_half_a_metre_and_a_free_node()
    {
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("podA");
        Pose? PoseOf(string id) => draft.TryGetEntry(id, out var e) ? e.AssemblyPose : null;

        // The tank held with its own origin 1 m below the pod's node: its top node is on the pod's, distance 0.
        var near = EditorPlacement.FindStackCandidate(draft, Lookup(Pod, Tank), PoseOf, Tank, new Vec3(0, -1.5, 0), Quat.Identity);
        Assert.NotNull(near);
        Assert.Equal(podId, near!.Value.ParentEntryId);
        Assert.Equal("node_stack_bottom", near.Value.ParentNode.Key);
        Assert.Equal("node_stack_top", near.Value.ChildNode.Key);
        Near(0.0, near.Value.DistanceMetres);

        // 0.4 m off: still snaps; 0.6 m off: does not.
        Assert.NotNull(EditorPlacement.FindStackCandidate(draft, Lookup(Pod, Tank), PoseOf, Tank, new Vec3(0.4, -1.5, 0), Quat.Identity));
        Assert.Null(EditorPlacement.FindStackCandidate(draft, Lookup(Pod, Tank), PoseOf, Tank, new Vec3(0.6, -1.5, 0), Quat.Identity));

        // Once the tank is on the pod's node it is occupied.
        draft.Attach(podId, Node(Pod, "node_stack_bottom"), "tankA", Node(Tank, "node_stack_top"));
        Assert.Null(EditorPlacement.FindStackCandidate(draft, Lookup(Pod, Tank), PoseOf, Tank, new Vec3(0, -1.5, 0), Quat.Identity));

        // Plan 335: a part not connected to the root is never a stack candidate, and the connected pod still snaps.
        var parked = new EditorAssemblyDraft();
        var parkedPodId = parked.PlaceRoot("podA");
        var parkedId = parked.PlaceFree("tankA", new Pose(new Vec3(5, 0, 0), Quat.Identity));
        Assert.False(parked.IsConnectedToRoot(parkedId));
        Pose? ParkedPoseOf(string id) => parked.TryGetEntry(id, out var e) ? e.AssemblyPose : null;
        Assert.Null(EditorPlacement.FindStackCandidate(parked, Lookup(Pod, Tank), ParkedPoseOf, Tank, new Vec3(5, 2, 0), Quat.Identity));
        Assert.NotNull(EditorPlacement.FindStackCandidate(parked, Lookup(Pod, Tank), ParkedPoseOf, Tank, new Vec3(0, -1.5, 0), Quat.Identity));
        Assert.Equal(parkedPodId, parked.Entries[0].EntryId);
    }

    // ---- symmetry -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Radial_three_puts_the_copies_a_hundred_and_twenty_degrees_apart_about_the_parent_axis()
    {
        var draft = new EditorAssemblyDraft();
        var tankId = draft.PlaceRoot("tankA");
        draft.ToolMethod = EditorSymmetryMethod.Mirror; // plan 561: the rings of 3x and up belong to Mirror
        draft.RadialCount = 3;
        // The primary stands 1 m out on +X at height 0.3. Turning it by -120 and -240 degrees about +Y (the Y rotation sends (1,0,0) to (cos, 0, -sin)):
        var primary = new Pose(new Vec3(1, 0.3, 0), Quat.Identity);
        var copies = EditorSymmetryCopies.Collect(draft, tankId, surfaceAttach: true, primary, Vec3.UnitY);
        Assert.Equal(2, copies.Count);
        Near(new Vec3(-0.5, 0.3, System.Math.Sqrt(3) / 2), copies[0].Pose.Position);
        Near(new Vec3(-0.5, 0.3, -System.Math.Sqrt(3) / 2), copies[1].Pose.Position);
        Assert.All(copies, c => Assert.Equal(tankId, c.DestParentId));
        // 120 degrees apart: the dot product of the radial directions is cos 120 = -0.5.
        Near(-0.5, Vec3.Dot(Vec3.UnitX, new Vec3(copies[0].Pose.Position.X, 0, copies[0].Pose.Position.Z).Normalized));
        // Each copy is the primary turned by the same angle about the axis.
        Near(new Vec3(-0.5, 0, System.Math.Sqrt(3) / 2), copies[0].Pose.Rotation.Rotate(Vec3.UnitX));
    }

    [Fact]
    public void Radial_2x_pair_is_the_reflection_across_the_parents_plane_with_a_half_turn_about_up()
    {
        var draft = new EditorAssemblyDraft();
        var tankId = draft.PlaceRoot("tankA");
        draft.ToolMethod = EditorSymmetryMethod.Radial; // plan 560: Radial 2x is the plane reflection
        draft.RadialCount = 2;
        var primary = new Pose(new Vec3(0.5, -1, 0.2), Quat.Identity);
        var copies = EditorSymmetryCopies.Collect(draft, tankId, surfaceAttach: true, primary, Vec3.UnitY);
        var twin = Assert.Single(copies);
        // Plan 558: in the VAB the twin is the reflection across the fixed plane through the parent's axis: only X flips, forward (Z) and height stay.
        Near(new Vec3(-0.5, -1, 0.2), twin.Pose.Position);
        Near(1.0, System.Math.Abs(twin.Pose.Rotation.Y));
        Near(0.0, twin.Pose.Rotation.W);
    }

    [Fact]
    public void A_part_on_one_of_a_symmetric_set_is_copied_onto_each_sibling_by_the_parents_rigid_map()
    {
        // Three tanks standing 120 degrees round the root's axis (a symmetric set); a fin mounted on the first is copied onto the other two by the map taking
        // the first tank's pose onto theirs, whatever the tool's count (plan 719).
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("tankA");
        var ids = new List<string>();
        for (var k = 0; k < 3; k++)
        {
            var a = -2.0 * System.Math.PI * k / 3.0;
            var pose = new Pose(Quat.FromAxisAngle(Vec3.UnitY, a).Rotate(new Vec3(2, 0, 0)), Quat.FromAxisAngle(Vec3.UnitY, a));
            ids.Add(draft.AttachAt(rootId, Node(Tank, "node_attach"), "tankA", Node(Tank, "node_attach"), pose));
        }
        draft.FormGroup(ids);
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        draft.RadialCount = 3;
        var first =draft.Entries.First(e => e.EntryId == ids[0]).AssemblyPose;
        var primary = first.Compose(new Pose(new Vec3(0.625, 0.3, 0), Quat.Identity));
        var copies = EditorSymmetryCopies.Collect(draft, ids[0], surfaceAttach: true, primary, Vec3.UnitY);
        Assert.Equal(2, copies.Count);
        Assert.Equal(new[] { ids[1], ids[2] }, copies.Select(c => c.DestParentId));
        for (var i = 0; i < 2; i++)
        {
            var target = draft.Entries.First(e => e.EntryId == copies[i].DestParentId).AssemblyPose;
            // The fin keeps its place relative to its own tank.
            var relative = target.Inverse.Compose(copies[i].Pose);
            Near(new Vec3(0.625, 0.3, 0), relative.Position, 1e-9);
        }
        // Plan 719: a different count than the set's still takes the set's count (every member); 1x is off.
        draft.RadialCount = 2;
        Assert.Equal(2, EditorSymmetryCopies.Collect(draft, ids[0], surfaceAttach: true, primary, Vec3.UnitY).Count);
        draft.RadialCount = 1;
        Assert.Empty(EditorSymmetryCopies.Collect(draft, ids[0], surfaceAttach: true, primary, Vec3.UnitY));
    }

    [Theory]
    [InlineData(EditorSymmetryMethod.Mirror, 3)]
    [InlineData(EditorSymmetryMethod.Radial, 2)]
    public void Plan719_a_stack_mate_on_one_of_a_mirror_pair_goes_onto_both_whatever_the_held_count(EditorSymmetryMethod method, int count)
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("tankA");
        var ids = new List<string>();
        foreach (var x in new[] { 2.0, -2.0 })
            ids.Add(draft.AttachAt(rootId, Node(Tank, "node_attach"), "tankA", Node(Tank, "node_attach"), new Pose(new Vec3(x, 0, 0), Quat.Identity)));
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        draft.RadialCount = 2;
        draft.FormGroup(ids, EditorSymmetryMethod.Mirror);
        draft.ToolMethod = method;
        draft.RadialCount = count;
        var first = draft.Entries.First(e => e.EntryId == ids[0]).AssemblyPose;
        var primary = EditorPlacement.StackGhostPose(first, Node(Tank, "node_stack_top"), Node(Tank, "node_stack_bottom"), Quat.Identity);
        var copy = Assert.Single(EditorSymmetryCopies.Collect(draft, ids[0], surfaceAttach: false, primary, Vec3.UnitY));
        Assert.Equal(ids[1], copy.DestParentId);
    }

    [Fact]
    public void A_stack_mate_on_a_single_parent_makes_no_copies()
    {
        var draft = new EditorAssemblyDraft();
        var tankId = draft.PlaceRoot("tankA");
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        draft.RadialCount = 3;
        Assert.Empty(EditorSymmetryCopies.Collect(draft, tankId, surfaceAttach: false, Pose.Identity, Vec3.UnitY));
        Assert.Empty(EditorSymmetryCopies.Collect(draft, null, surfaceAttach: true, Pose.Identity, Vec3.UnitY));
    }

    // ---- surface ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Surface_snap_on_a_cylinder_moves_the_azimuth_to_the_nearest_of_eight_meridians()
    {
        // Zero meridian is the parent's +X; the next ones are 45 degrees round (towards -Z, the cross of +Y and +X).
        var radius = 0.625;
        (Vec3 Point, Vec3 Normal) Snap(double degrees)
        {
            var a = degrees * System.Math.PI / 180.0;
            var radial = new Vec3(System.Math.Cos(a), 0, -System.Math.Sin(a));
            return EditorSurfaceAttach.SnapToMeridian(Pose.Identity, radial * radius + new Vec3(0, 0.3, 0), radial);
        }
        var s20 = Snap(20);
        Near(new Vec3(radius, 0.3, 0), s20.Point);
        Near(new Vec3(1, 0, 0), s20.Normal);
        // 30 degrees is nearer 45 than 0.
        var s30 = Snap(30);
        var c45 = System.Math.Cos(System.Math.PI / 4);
        Near(new Vec3(radius * c45, 0.3, -radius * c45), s30.Point);
        Near(new Vec3(c45, 0, -c45), s30.Normal);

        // Squaring corrects a facet-sized tilt and leaves a flat face alone.
        var point = new Vec3(0.625, 0.3, 0);
        var tilted = new Vec3(System.Math.Cos(8 * System.Math.PI / 180), 0, -System.Math.Sin(8 * System.Math.PI / 180));
        Near(new Vec3(1, 0, 0), EditorSurfaceAttach.SquareNormalToAxis(Pose.Identity, point, tilted));
        var flat = new Vec3(System.Math.Cos(40 * System.Math.PI / 180), 0, -System.Math.Sin(40 * System.Math.PI / 180));
        Near(flat, EditorSurfaceAttach.SquareNormalToAxis(Pose.Identity, point, flat));
        // A normal along the axis (an end cap) is left as it is, and so is a point on the axis.
        Near(new Vec3(0, 1, 0), EditorSurfaceAttach.SquareNormalToAxis(Pose.Identity, point, new Vec3(0, 1, 0)));
    }

    [Fact]
    public void Surface_resolve_uses_the_mesh_hit_then_snaps_and_squares()
    {
        // A probe that answers with the exact cylinder of radius 0.625: the point at the ray's heading and the radial normal.
        bool Probe(Vec3 origin, Vec3 direction, out Vec3 point, out Vec3 normal)
        {
            var toward = new Vec3(direction.X, 0, direction.Z);
            var heading = new Vec3(-toward.X, 0, -toward.Z).Normalized;
            point = heading * 0.625 + new Vec3(0, origin.Y + direction.Y * 0.0, 0);
            normal = heading;
            return true;
        }
        var hit = EditorSurfaceAttach.Resolve(Pose.Identity, new Vec3(0.7, 0.3, 0.1), new Vec3(1, 0, 0), new Vec3(5, 0.3, -2), new Vec3(-1, 0, 0.4), snap: false, Probe);
        // No snap: the mesh point is used, the normal squared to the radial direction of that point.
        Near(0.625, new Vec3(hit.Point.X, 0, hit.Point.Z).Magnitude, 1e-9);
        Near(1.0, Vec3.Dot(hit.Normal, new Vec3(hit.Point.X, 0, hit.Point.Z).Normalized), 1e-9);
        // With the snap the azimuth lands on a multiple of 45 degrees.
        var snapped = EditorSurfaceAttach.Resolve(Pose.Identity, new Vec3(0.7, 0.3, 0.1), new Vec3(1, 0, 0), new Vec3(5, 0.3, -2), new Vec3(-1, 0, 0.4), snap: true, Probe);
        var azimuth = System.Math.Atan2(-snapped.Point.Z, snapped.Point.X) * 180.0 / System.Math.PI;
        Near(0.0, (azimuth / 45.0) - System.Math.Round(azimuth / 45.0), 1e-9);
    }

    [Fact]
    public void Surface_ghost_pose_lies_the_node_on_the_hit_and_points_it_into_the_hull()
    {
        // A fin whose mesh lies against its node: the node direction (+X) goes onto the inward normal, so the node sits at the hit.
        var hit = new EditorSurfaceHit(new Vec3(0.625, 0.3, 0), new Vec3(1, 0, 0));
        var pose = EditorSurfaceAttach.GhostPose(Pose.Identity, hit, Node(Fin, "node_attach"), null, 0, Quat.Identity);
        Near(hit.Point, pose.TransformPoint(Vec3.Zero));
        Near(new Vec3(-1, 0, 0), pose.Rotation.Rotate(new Vec3(1, 0, 0)));
        // A part whose mesh lies along +node_attach points its node outward instead.
        var out2 = EditorSurfaceAttach.GhostPose(Pose.Identity, hit, Node(Fin, "node_attach"), new Vec3(0.2, 0, 0), 0, Quat.Identity);
        Near(new Vec3(1, 0, 0), out2.Rotation.Rotate(new Vec3(1, 0, 0)));
        // The part's own up stays on the parent's axis: no tilt from moving round.
        Near(new Vec3(0, 1, 0), pose.Rotation.Rotate(new Vec3(0, 1, 0)));
    }

    // ---- rotation -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Rotation_steps_are_quarter_turns_and_a_flip_is_a_half_turn()
    {
        var up = new Vec3(0, 1, 0);
        // 90 degrees about +X sends +Y to +Z; the negative key sends it to -Z; the flip sends it to -Y.
        Near(new Vec3(0, 0, 1), EditorPlacement.Rotate(Quat.Identity, EditorRotationStep.XPositive, flip: false).Rotate(up));
        Near(new Vec3(0, 0, -1), EditorPlacement.Rotate(Quat.Identity, EditorRotationStep.XNegative, flip: false).Rotate(up));
        Near(new Vec3(0, -1, 0), EditorPlacement.Rotate(Quat.Identity, EditorRotationStep.XPositive, flip: true).Rotate(up));
        // Four quarter turns about Y come back.
        var q = Quat.Identity;
        for (var i = 0; i < 4; i++)
            q = EditorPlacement.Rotate(q, EditorRotationStep.YPositive, flip: false);
        Near(new Vec3(1, 0, 0), q.Rotate(new Vec3(1, 0, 0)));
    }

    // ---- commit -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Commit_of_a_stack_mate_stores_the_node_computed_pose()
    {
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("podA");
        var candidate = new EditorCandidate(podId, Node(Pod, "node_stack_bottom"), Node(Tank, "node_stack_top"), Surface: false);
        var result = EditorPlacement.Commit(draft, Lookup(Pod, Tank), new EditorInHand(Tank), candidate, new Pose(new Vec3(3, 3, 3), Quat.Identity), null, Vec3.UnitY);
        Assert.Single(result.LandedRoots);
        Assert.True(draft.TryGetEntry(result.RootEntryId, out var tank));
        Near(new Vec3(0, -1.5, 0), tank.AssemblyPose.Position);
        Assert.Equal(podId, tank.ParentEntryId);
    }

    [Fact]
    public void Commit_of_a_picked_up_part_keeps_its_kept_module_nodes_on_the_new_entry()
    {
        // Plan 1806: a part picked up with its module size (the kept MODULE nodes that carry TweakScale's scale) keeps them when it is attached.
        var kept = new List<Periapsis.Data.Config.ConfigNode>
        {
            new("MODULE", new Periapsis.Data.Config.ConfigElement[] { new Periapsis.Data.Config.ConfigPair("name", "ModuleTweakScale") }),
        };
        var source = new EditorAssemblyDraft();
        var heldId = source.PlaceFree("tankA", new Pose(new Vec3(9, 9, 9), Quat.Identity), 1.0);
        source.SetKeptModules(heldId, kept);
        var held = source.Entries.First(e => e.EntryId == heldId);

        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("podA");
        var candidate = new EditorCandidate(podId, Node(Pod, "node_stack_bottom"), Node(Tank, "node_stack_top"), Surface: false);
        var result = EditorPlacement.Commit(draft, Lookup(Pod, Tank), new EditorInHand(Tank, new[] { held }), candidate, new Pose(new Vec3(3, 3, 3), Quat.Identity), null, Vec3.UnitY);

        var placed = draft.Entries.First(e => e.EntryId == result.RootEntryId);
        var module = Assert.Single(placed.KeptModules!);
        Assert.Equal("ModuleTweakScale", module.GetValues("name")[0]);
    }

    [Fact]
    public void Commit_of_a_radial_three_surface_mount_lands_three_grouped_copies()
    {
        var draft = new EditorAssemblyDraft();
        var tankId = draft.PlaceRoot("tankA");
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        draft.RadialCount = 3;
        var candidate = new EditorCandidate(tankId, Node(Tank, "node_attach"), Node(Fin, "node_attach"), Surface: true);
        var ghost = new Pose(new Vec3(0.625, 0.3, 0), Quat.Identity);
        var result = EditorPlacement.Commit(draft, Lookup(Tank, Fin), new EditorInHand(Fin), candidate, ghost, null, Vec3.UnitY);
        Assert.Equal(3, result.LandedRoots.Count);
        Assert.Empty(result.Warnings);
        var members = draft.GetGroupMembers(result.LandedRoots[0]);
        Assert.Equal(3, members.Count);
        draft.TryGetEntry(result.LandedRoots[1], out var second);
        draft.TryGetEntry(result.LandedRoots[2], out var third);
        Near(new Vec3(-0.3125, 0.3, 0.625 * System.Math.Sqrt(3) / 2), second.AssemblyPose.Position, 1e-9);
        Near(new Vec3(-0.3125, 0.3, -0.625 * System.Math.Sqrt(3) / 2), third.AssemblyPose.Position, 1e-9);
    }

    [Fact]
    public void Commit_of_a_stack_mate_keeps_the_turn_the_part_had_in_hand_about_the_node_axis()
    {
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("podA");
        var candidate = new EditorCandidate(podId, Node(Pod, "node_stack_bottom"), Node(Tank, "node_stack_top"), Surface: false);
        // The part was spun a quarter turn about the stack (Y) before the click; its node still faces the pod.
        var spun = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2.0);
        var result = EditorPlacement.Commit(draft, Lookup(Pod, Tank), new EditorInHand(Tank), candidate, new Pose(new Vec3(3, 3, 3), spun), null, Vec3.UnitY);
        Assert.True(draft.TryGetEntry(result.RootEntryId, out var tank));
        // Independent of the code under test: a turn about the node axis changes no position (the node is on the axis), and the part's local +X, which was +X, now points along -Z.
        Near(new Vec3(0, -1.5, 0), tank.AssemblyPose.Position);
        Near(spun.Rotate(Vec3.UnitX), tank.AssemblyPose.Rotation.Rotate(Vec3.UnitX));
        Near(new Vec3(0, 0, -1), tank.AssemblyPose.Rotation.Rotate(Vec3.UnitX), 1e-9);
    }

    [Fact]
    public void A_twin_that_keeps_forward_flips_the_outward_side_and_not_the_fore_aft_on_a_lying_tube()
    {
        // A tube lying along Z (its local +Y turned onto +Z), the hangar vertical +Y; a fin on its right (+X) with its outward axis along local +X.
        var tube = new Pose(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0));
        var primary = new Pose(new Vec3(0.6, 0, 0.3), Quat.Identity);
        var twin = EditorSymmetry.MirrorTwin(tube, primary, Vec3.UnitY, keepForward: true);
        Near(new Vec3(-0.6, 0, 0.3), twin.Position);
        // Outward moves to the other side, the fore/aft axis (Z) is kept, up and down swap.
        Near(new Vec3(-1, 0, 0), twin.Rotation.Rotate(Vec3.UnitX));
        Near(new Vec3(0, 0, 1), twin.Rotation.Rotate(Vec3.UnitZ));
        // The default turn about the vertical (wheels and legs) flips the fore/aft instead.
        var standing = EditorSymmetry.MirrorTwin(tube, primary, Vec3.UnitY);
        Near(new Vec3(0, 0, -1), standing.Rotation.Rotate(Vec3.UnitZ));
        Near(new Vec3(0, 1, 0), standing.Rotation.Rotate(Vec3.UnitY));
    }

    // Plan 327: the Mk1 Cockpit (a pod: attach rules 1,0,1,1,0, no node_attach of its own) takes surface parts, and the copies of a symmetric mount must land on it as the primary does.
    private static readonly PartDefinition Cockpit = Part("cockpitA", " node_stack_bottom = 0,-0.5,0,0,-1,0,1", "1,0,1,1,0");
    private static readonly PartDefinition Wheel = Part("wheelA", " node_attach = 0,0,0,1,0,0", "0,1,0,1,0");

    [Theory]
    [InlineData(EditorSymmetryMethod.Radial, 2, 2)]
    [InlineData(EditorSymmetryMethod.Mirror, 3, 3)]
    public void Commit_of_a_symmetric_surface_mount_on_a_parent_whose_own_surface_rule_is_off_keeps_every_copy(EditorSymmetryMethod method, int count, int expected)
    {
        var draft = new EditorAssemblyDraft();
        var cockpitId = draft.PlaceRoot("cockpitA");
        draft.ToolMethod = method;
        draft.RadialCount = count;
        // The stand-in parent node the surface rule makes for a parent with no node_attach (EditorSurfaceAttach.EvaluateMount).
        var candidate = new EditorCandidate(cockpitId, new AttachmentNode("node_attach", 0, 0, 0, 0, 1, 0, null), Node(Wheel, "node_attach"), Surface: true);
        var ghost = new Pose(new Vec3(0.625, 0.3, 0), Quat.Identity);
        var result = EditorPlacement.Commit(draft, Lookup(Cockpit, Wheel), new EditorInHand(Wheel), candidate, ghost, null, Vec3.UnitY);
        Assert.Empty(result.Warnings);
        Assert.Equal(expected, result.LandedRoots.Count);
        Assert.Equal(expected, draft.Entries.Count(e => e.PartName == "wheelA"));
    }

    [Fact]
    public void Commit_of_a_picked_up_branch_keeps_each_descendants_pose_relative_to_its_parent()
    {
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("podA");
        var tankId = draft.Attach(podId, Node(Pod, "node_stack_bottom"), "tankA", Node(Tank, "node_stack_top"));
        var finId = draft.AttachAt(tankId, Node(Tank, "node_attach"), "finA", Node(Fin, "node_attach"), new Pose(new Vec3(0.625, -1.5, 0), Quat.Identity));
        var branch = draft.GetSubtree(tankId);
        draft.DetachBranchBreakingSymmetry(tankId);
        Assert.Single(draft.Entries);

        var candidate = new EditorCandidate(podId, Node(Pod, "node_stack_bottom"), Node(Tank, "node_stack_top"), Surface: false);
        var result = EditorPlacement.Commit(draft, Lookup(Pod, Tank, Fin), new EditorInHand(Tank, branch), candidate, Pose.Identity, null, Vec3.UnitY);
        Assert.Equal(3, draft.Entries.Count);
        var fin = draft.Entries.Single(e => e.PartName == "finA");
        Assert.Equal(result.RootEntryId, fin.ParentEntryId);
        Near(new Vec3(0.625, -1.5, 0), fin.AssemblyPose.Position);
        Assert.NotEqual(finId, fin.EntryId);
    }

    [Fact]
    public void Free_placement_has_no_parent()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("podA");
        var result = EditorPlacement.Commit(draft, Lookup(Pod, Tank), new EditorInHand(Tank), null, new Pose(new Vec3(4, 0, 0), Quat.Identity), null, Vec3.UnitY);
        draft.TryGetEntry(result.RootEntryId, out var free);
        Assert.Null(free.ParentEntryId);
        Near(4.0, free.AssemblyPose.Position.X);
    }

    [Fact]
    public void Surface_pose_cancels_a_shift_between_the_drawn_and_the_stored_frame()
    {
        var stored = new Pose(new Vec3(0, -1, 0), Quat.Identity);
        var drawn = new Pose(new Vec3(0.2, -0.7, 0.1), Quat.Identity); // the drawn frame is shifted by (0.2, 0.3, 0.1)
        var ghost = new Pose(new Vec3(0.825, -0.4, 0.1), Quat.FromAxisAngle(Vec3.UnitY, 1.0));
        var pose = EditorPlacement.SurfacePoseRelativeToParent(stored, drawn, ghost);
        Near(new Vec3(0.625, -0.7, 0.0), pose.Position, 1e-12);
        Assert.Equal(ghost.Rotation, pose.Rotation);
    }

    // ---- plan 335: parts not connected to the root take no snap -----------------------------------------------------------------

    [Fact]
    public void Commit_onto_a_part_not_connected_to_the_root_places_the_part_free()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("podA");
        var parkedId = draft.PlaceFree("tankA", new Pose(new Vec3(5, 0, 0), Quat.Identity));
        var candidate = new EditorCandidate(parkedId, Node(Tank, "node_stack_top"), Node(Tank, "node_stack_bottom"), Surface: false);
        var result = EditorPlacement.Commit(draft, Lookup(Pod, Tank), new EditorInHand(Tank), candidate, new Pose(new Vec3(5, 2, 0), Quat.Identity), null, Vec3.UnitY);
        Assert.True(draft.TryGetEntry(result.RootEntryId, out var placed));
        Assert.Null(placed.ParentEntryId);
        Assert.False(draft.IsConnectedToRoot(result.RootEntryId));
        Near(new Vec3(5, 2, 0), placed.AssemblyPose.Position);
    }
}
