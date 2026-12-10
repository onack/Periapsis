// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 276: the shared offset-gizmo rules, with values worked out by hand on a small craft written inline.</summary>
public class EditorGizmoRulesTests
{
    private static PartDefinition Part(string name, string nodes) =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n rescaleFactor = 1\n{nodes}\n attachRules = 1,1,1,1,0\n}}\n");

    private static readonly PartDefinition Pod = Part("podA", " node_stack_bottom = 0,-0.5,0,0,-1,0,1\n node_attach = 0.4,0,0,1,0,0");
    private static readonly PartDefinition Tank = Part("tankA", " node_stack_top = 0,1,0,0,1,0,1\n node_stack_bottom = 0,-1,0,0,-1,0,1\n node_attach = 0.625,0,0,1,0,0,1");

    private static AttachmentNode Node(PartDefinition part, string key) => part.GetAttachmentNodes().First(n => n.Key == key);

    private static void Near(double expected, double actual, double eps = 1e-9) =>
        Assert.True(System.Math.Abs(expected - actual) < eps, $"expected {expected}, got {actual}");

    private static void Near(Vec3 expected, Vec3 actual, double eps = 1e-9)
    {
        Near(expected.X, actual.X, eps);
        Near(expected.Y, actual.Y, eps);
        Near(expected.Z, actual.Z, eps);
    }

    // ---- axis projection ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_ray_is_projected_onto_the_axis_and_the_off_axis_part_dropped()
    {
        // Camera looks along +Z; the plane that holds the X axis and faces the camera is z = 0. A ray from (3, 0, -10) along +Z meets it at (3, 0, 0).
        var point = EditorGizmoRules.ProjectOntoAxis(new Vec3(3, 0, -10), Vec3.UnitZ, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ);
        Near(new Vec3(3, 0, 0), point);
        Near(3.0, EditorGizmoRules.AxisParameter(new Vec3(3, 0, -10), Vec3.UnitZ, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ));

        // From (0, 0, -10) along (3, 4, 10): at z = 0 it is at (3, 4, 0), whose X component is 3.
        var direction = new Vec3(3, 4, 10).Normalized;
        Near(3.0, EditorGizmoRules.AxisParameter(new Vec3(0, 0, -10), direction, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ), 1e-9);
        // About an axis through (1, 2, 0) the parameter is measured from there.
        Near(2.0, EditorGizmoRules.AxisParameter(new Vec3(0, 0, -10), direction, new Vec3(1, 2, 0), Vec3.UnitX, Vec3.UnitZ), 1e-9);
    }

    [Fact]
    public void A_ray_that_misses_the_plane_gives_the_origin()
    {
        // Parallel to the plane (along +X): no meeting. Pointing away from it: none either.
        Near(Vec3.Zero, EditorGizmoRules.ProjectOntoAxis(new Vec3(0, 0, -10), Vec3.UnitX, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ));
        Near(Vec3.Zero, EditorGizmoRules.ProjectOntoAxis(new Vec3(0, 0, -10), -Vec3.UnitZ, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ));
    }

    [Fact]
    public void The_move_arrows_are_x_y_and_back_z()
    {
        Near(new Vec3(1, 0, 0), EditorGizmoRules.MoveAxis(0));
        Near(new Vec3(0, 1, 0), EditorGizmoRules.MoveAxis(1));
        Near(new Vec3(0, 0, -1), EditorGizmoRules.MoveAxis(2));
    }

    // ---- ring angle and its snap --------------------------------------------------------------------------------------------

    [Fact]
    public void A_ring_drag_of_forty_seven_degrees_snaps_to_forty_five()
    {
        // About Z through the origin; a ray from (1, 0, -5) along +Z meets the ring plane at (1, 0, 0), one from 47 degrees round at (cos 47, sin 47, 0).
        var start = EditorGizmoRules.RingVector(new Vec3(1, 0, -5), Vec3.UnitZ, Vec3.Zero, Vec3.UnitZ, Vec3.UnitX);
        var a = 47.0 * System.Math.PI / 180.0;
        var now = EditorGizmoRules.RingVector(new Vec3(System.Math.Cos(a), System.Math.Sin(a), -5), Vec3.UnitZ, Vec3.Zero, Vec3.UnitZ, Vec3.UnitX);
        var angle = EditorGizmoRules.SignedAngleDegrees(start, now, Vec3.UnitZ);
        Near(47.0, angle, 1e-9);
        Near(45.0, EditorGizmoRules.Snap(angle, EditorGizmoRules.RotationSnapDegrees));
        Near(-45.0, EditorGizmoRules.Snap(-47.0, EditorGizmoRules.RotationSnapDegrees));
        Near(15.0, EditorGizmoRules.RotationSnapDegrees);
        Near(30.0, EditorGizmoRules.Snap(37.5, 15.0)); // 2.5 steps -> 2
        Near(60.0, EditorGizmoRules.Snap(52.5, 15.0)); // 3.5 steps -> 4
    }

    [Fact]
    public void A_ring_ray_that_misses_the_plane_starts_from_the_cameras_right()
    {
        var v = EditorGizmoRules.RingVector(new Vec3(0, 0, -5), Vec3.UnitX, Vec3.Zero, Vec3.UnitZ, new Vec3(1, 0, 1));
        Near(new Vec3(1, 0, 0), v); // the right with the axis part taken out
    }

    [Fact]
    public void The_rotation_pivot_is_the_attach_node_or_the_origin()
    {
        var pose = new Pose(new Vec3(0, -1.5, 0), Quat.Identity);
        Near(new Vec3(0, -0.5, 0), EditorGizmoRules.RotationPivot(pose, new Vec3(0, 1, 0)));
        Near(new Vec3(0, -1.5, 0), EditorGizmoRules.RotationPivot(pose, null));
    }

    // ---- drag on a draft ----------------------------------------------------------------------------------------------------

    private static (EditorAssemblyDraft Draft, string Pod, string Tank) PodAndTank()
    {
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("podA");
        var tank = draft.Attach(pod, Node(Pod, "node_stack_bottom"), "tankA", Node(Tank, "node_stack_top"));
        return (draft, pod, tank);
    }

    [Fact]
    public void A_move_drag_slides_the_part_by_the_dragged_distance_along_the_axis()
    {
        var (draft, _, tank) = PodAndTank();
        // The tank is at (0, -1.5, 0). Grab on the camera plane at x = 0, drag to x = 0.4: it moves 0.4 along X.
        var grab = new Vec3(0, -1.5, -10);
        var drag = EditorGizmoDrag.Begin(draft, tank, rotate: false, axis: 0, grab, Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, null)!;
        Assert.NotNull(drag);
        Assert.True(drag.Update(new Vec3(0.4, -1.5, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, snapRotation: true));
        draft.TryGetEntry(tank, out var entry);
        Near(new Vec3(0.4, -1.5, 0), entry.AssemblyPose.Position);
        Near(0.4, drag.Amount);
    }

    [Fact]
    public void A_move_stops_at_the_offset_limit()
    {
        var (draft, _, tank) = PodAndTank();
        var drag = EditorGizmoDrag.Begin(draft, tank, false, 0, new Vec3(0, -1.5, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, null)!;
        drag.Update(new Vec3(3.0, -1.5, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, true);
        draft.TryGetEntry(tank, out var entry);
        Near(EditorAssemblyDraft.OffsetLimitMetres, entry.AssemblyPose.Position.X - 0.0); // 1 m from the natural pose (0, -1.5, 0)
        Near(3.0, drag.Amount); // the drag itself went 3 m; the draft clamps what is stored
        // A drag back inside the limit is followed again: the part never sticks.
        drag.Update(new Vec3(0.25, -1.5, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, true);
        draft.TryGetEntry(tank, out entry);
        Near(0.25, entry.AssemblyPose.Position.X);

        // A cancelled ring drag puts every pose back.
        var cancelled = EditorGizmoDrag.Begin(draft, tank, false, 1, new Vec3(0, -1.5, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, null)!;
        cancelled.Update(new Vec3(0, -1.0, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, true);
        cancelled.Cancel();
        draft.TryGetEntry(tank, out entry);
        Near(new Vec3(0.25, -1.5, 0), entry.AssemblyPose.Position);
    }

    [Fact]
    public void A_ring_drag_turns_the_part_about_its_attach_node_in_snapped_steps()
    {
        var (draft, _, tank) = PodAndTank();
        draft.TryGetEntry(tank, out var before);
        var node = EditorGizmoRules.ChildNodeLocal(before, Tank); // the tank's top node, (0, 1, 0) in its own frame
        Near(new Vec3(0, 1, 0), node!.Value);
        // About the part's own Z axis through the node (the world point (0, -0.5, 0)): a ray from (1, -0.5, -5) along +Z starts the drag, one at 47 degrees round turns it.
        var drag = EditorGizmoDrag.Begin(draft, tank, rotate: true, axis: 2, new Vec3(1, -0.5, -5), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, node)!;
        var a = 47.0 * System.Math.PI / 180.0;
        Assert.True(drag.Update(new Vec3(System.Math.Cos(a), -0.5 + System.Math.Sin(a), -5), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, snapRotation: true));
        Near(45.0, drag.Amount);
        draft.TryGetEntry(tank, out var after);
        // The node stays where it was; the tank's origin (1 below the node) swings 45 degrees: (0, -0.5, 0) + R(45) (0, -1, 0) = (sin 45, -0.5 - cos 45, 0).
        Near(new Vec3(0, -0.5, 0), after.AssemblyPose.TransformPoint(node.Value));
        Near(new Vec3(System.Math.Sin(System.Math.PI / 4), -0.5 - System.Math.Cos(System.Math.PI / 4), 0), after.AssemblyPose.Position, 1e-9);
    }

    // ---- plan 1433: local and absolute axes ----------------------------------------------------------------------------------

    [Fact]
    public void Local_move_axes_follow_the_part_turn_and_absolute_ones_do_not()
    {
        var turn = Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2); // own X -> world Y, own Y -> world -X
        Near(new Vec3(0, 1, 0), EditorGizmoRules.MoveAxis(turn, 0, local: true));
        Near(new Vec3(-1, 0, 0), EditorGizmoRules.MoveAxis(turn, 1, local: true));
        Near(new Vec3(0, 0, -1), EditorGizmoRules.MoveAxis(turn, 2, local: true)); // the back arrow is own -Z, here still -Z
        Near(new Vec3(1, 0, 0), EditorGizmoRules.MoveAxis(turn, 0, local: false));
        Near(new Vec3(0, 0, -1), EditorGizmoRules.MoveAxis(turn, 2, local: false));
        Near(new Vec3(0, 1, 0), EditorGizmoRules.RingAxis(turn, 0, local: true));
        Near(new Vec3(1, 0, 0), EditorGizmoRules.RingAxis(turn, 0, local: false));
        Near(new Vec3(0, 0, 1), EditorGizmoRules.RingAxis(turn, 2, local: false));
    }

    [Fact]
    public void A_local_move_drag_slides_a_turned_part_along_its_own_axis()
    {
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("podA");
        var a = draft.AttachAt(pod, Node(Pod, "node_attach"), "tankA", Node(Tank, "node_attach"), new Pose(new Vec3(0.5, 0, 0), Quat.Identity));
        var b = draft.AttachAt(pod, Node(Pod, "node_attach"), "tankA", Node(Tank, "node_attach"), new Pose(new Vec3(-0.5, 0, 0), Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI)));
        draft.FormGroup(new[] { a, b });
        // b's own X is the world's -X: grabbing at x = -0.5 and dragging to x = -0.8 moves it 0.3 along its own X, to x = -0.8; the twin a mirrors it to +0.8.
        var drag = EditorGizmoDrag.Begin(draft, b, false, 0, new Vec3(-0.5, 0, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, null, local: true)!;
        Near(new Vec3(-1, 0, 0), drag.DragAxis);
        drag.Update(new Vec3(-0.8, 0, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, true);
        draft.TryGetEntry(a, out var ea);
        draft.TryGetEntry(b, out var eb);
        Near(-0.8, eb.AssemblyPose.Position.X);
        Near(0.8, ea.AssemblyPose.Position.X);
        Near(0.3, drag.Amount);
        // The same cursor travel in absolute mode runs along world X: the amount is the signed world distance, -0.3.
        drag.Cancel();
        var absolute = EditorGizmoDrag.Begin(draft, b, false, 0, new Vec3(-0.5, 0, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, null, local: false)!;
        Near(new Vec3(1, 0, 0), absolute.DragAxis);
        absolute.Update(new Vec3(-0.8, 0, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, true);
        Near(-0.3, absolute.Amount);
    }

    [Fact]
    public void A_local_move_along_a_quarter_turned_axis_goes_up_the_world()
    {
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("podA");
        var a = draft.AttachAt(pod, Node(Pod, "node_attach"), "tankA", Node(Tank, "node_attach"), new Pose(new Vec3(0.5, 0, 0), Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2)));
        // Own X is world Y: dragging the arrow up the screen by 0.2 raises the part 0.2 and leaves X alone.
        var drag = EditorGizmoDrag.Begin(draft, a, false, 0, new Vec3(0.5, 0, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, null, local: true)!;
        Near(new Vec3(0, 1, 0), drag.DragAxis);
        drag.Update(new Vec3(0.5, 0.2, -10), Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, true);
        draft.TryGetEntry(a, out var ea);
        Near(0.5, ea.AssemblyPose.Position.X);
        Near(0.2, ea.AssemblyPose.Position.Y);
    }

    [Fact]
    public void A_part_that_is_not_on_the_craft_cannot_be_dragged()
    {
        var (draft, _, _) = PodAndTank();
        Assert.Null(EditorGizmoDrag.Begin(draft, "no-such-entry", false, 0, Vec3.Zero, Vec3.UnitZ, Vec3.UnitZ, Vec3.UnitX, null));
    }
}
