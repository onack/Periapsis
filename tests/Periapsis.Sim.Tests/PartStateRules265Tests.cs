// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;
using SysMath = System.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 265: the clip target, sun tracking, linked mesh, canopy trail and heat tint rules, against hand-computed values and stock models.</summary>
[Trait("Tier", "Install")]
public class PartStateRules265Tests
{
    private readonly ITestOutputHelper _out;
    public PartStateRules265Tests(ITestOutputHelper o) => _out = o;

    private static readonly ObjectNodeClipTree Tree = new();

    private static ObjectNode Node(string name, params ObjectNode[] children) =>
        new(name, new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, Array.Empty<MeshData>(), children);

    private static void Near(Vec3 expected, Vec3 actual, double eps = 1e-9) =>
        Assert.True((expected - actual).Magnitude < eps, $"expected {expected} got {actual}");

    // ---- clip targets -------------------------------------------------------------------------------------------------------

    [InstallFact]
    public void Resolve_target_walks_a_path_and_misses_return_null()
    {
        var root = Node("root", Node("a", Node("b", Node("c"))), Node("d"));
        Assert.Equal("c", ClipTargets.ResolveTarget(Tree, root, "a/b/c")!.Name);
        Assert.Same(root, ClipTargets.ResolveTarget(Tree, root, ""));
        Assert.Null(ClipTargets.ResolveTarget(Tree, root, "a/x"));
        Assert.Equal("c", ClipTargets.FindDeepByLeaf(Tree, root, "q/r/c")!.Name);
        Assert.Equal("d", ClipTargets.ResolveCurveTarget(Tree, root, root.Children[0], "z/d")!.Name);

        // The owner tries the clone root, then the model root below it, then the leaf name, then the clone root.
        var model = Node("para", Node("body", Node("canopy")));
        var wrapper = Node("clone", model);
        Assert.Equal("body", ClipTargets.ResolveOwner(Tree, model, "para/body")!.Name);
        Assert.Equal("body", ClipTargets.ResolveOwner(Tree, wrapper, "para/body")!.Name);
        Assert.Equal("canopy", ClipTargets.ResolveOwner(Tree, wrapper, "x/y/canopy")!.Name);
        Assert.Same(wrapper, ClipTargets.ResolveOwner(Tree, wrapper, "x/y/nothing"));
        Assert.Same(wrapper, ClipTargets.ResolveOwner(Tree, wrapper, null));
    }

    [InstallFact]
    public void Clip_time_maps_the_fraction_and_reverses_for_a_stowing_clip()
    {
        Assert.Equal(1.5, ClipTargets.ClipTime(1.0, 0.25, 6.0), 12);
        Assert.Equal(4.5, ClipTargets.ClipTime(0.0, 0.25, 6.0), 12);
        Assert.Equal(6.0, ClipTargets.ClipTime(1.0, 2.0, 6.0), 12);
        Assert.Equal(6.0, ClipTargets.ClipTime(0.0, -1.0, 6.0), 12);
        Near(new Vec3(0, -0.5, 0), ClipTargets.Stroke(Vec3.Zero, new Vec3(0, -0.5, 0), 1.0));
        Near(new Vec3(0, 0.5, 0), ClipTargets.Stroke(Vec3.Zero, new Vec3(0, -0.5, 0), 0.0));
    }

    private static (ModelExtract Model, PartDefinition Def)? LoadStock(string partName)
    {
        var root = KspCorpus.InstallRoot;
        if (root == null) return null;
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        if (!catalogue.TryGet(partName, out var def) || def is null) return null;
        var path = PartModelPathResolver.Resolve(def, gameData)?.Path;
        return path is null ? null : (InstallCache.MuExtract(path), def);
    }

    private static string? ParentName(ObjectNode root, ObjectNode node)
    {
        string? found = null;
        void Walk(ObjectNode n)
        {
            foreach (var c in n.Children)
            {
                if (ReferenceEquals(c, node)) found = n.Name;
                Walk(c);
            }
        }
        Walk(root);
        return found;
    }

    /// <summary>
    /// The stock panel solarPanels4 (hand-listed from its model): the clip's owner path is
    /// solarPanel4/sunPivot/rotator/solarPanel4panels and it drives that anchor itself ("") and the chain panel2 .. panel6 below it.
    /// </summary>
    [InstallFact]
    public void Stock_solar_panel_clip_targets_are_the_nodes_the_model_names()
    {
        if (LoadStock("solarPanels4") is not { } stock) { _out.WriteLine("no install"); return; }
        var (model, def) = stock;
        var root = model.RootObject!;
        Assert.True(DeployAnimationData.TryParse(def, out var spec) && spec is { ClipName: "solarpanels4" });
        var owner = model.Animations.First(a => a.FindClip("solarpanels4") != null);
        var clip = owner.FindClip("solarpanels4")!;
        var anchor = ClipTargets.ResolveOwner(Tree, root, owner.OwnerPath);
        Assert.Equal("solarPanel4panels", anchor.Name);

        var paths = clip.Curves.Where(c => c.Kind == AnimationCurveKind.Transform).Select(c => c.TargetPath).Distinct().ToList();
        Assert.Equal(new[] { "", "panel2", "panel2/panel3", "panel2/panel3/panel4", "panel2/panel3/panel4/pane5", "panel2/panel3/panel4/pane5/panel6" },
            paths.OrderBy(p => p.Length).ToArray());
        var expected = new Dictionary<string, string>
        {
            [""] = "solarPanel4panels", ["panel2"] = "panel2", ["panel2/panel3"] = "panel3",
            ["panel2/panel3/panel4"] = "panel4", ["panel2/panel3/panel4/pane5"] = "pane5", ["panel2/panel3/panel4/pane5/panel6"] = "panel6",
        };
        foreach (var path in paths)
            Assert.Equal(expected[path], ClipTargets.ResolveCurveTarget(Tree, root, anchor, path)!.Name);
        // The tracking pivot of a deployable panel is sunPivot, the parent of the rotator that carries the panels.
        Assert.Equal("sunPivot", ClipTargets.FindDeep(Tree, root, "sunPivot")!.Name);
    }

    /// <summary>
    /// The stock gear GearSmall (model GearMedium.mu): the clip names Base/BayDoor1, Base/BayDoor2, prong, prong/WheelRetract and rod
    /// under the anchor Medium. Its strict paths miss from the model root and resolve by leaf name (docs/21 section 3.4).
    /// </summary>
    [InstallFact]
    public void Stock_gear_clip_targets_resolve_by_leaf_where_the_path_misses()
    {
        if (LoadStock("GearSmall") is not { } stock) { _out.WriteLine("no install"); return; }
        var (model, def) = stock;
        var root = model.RootObject!;
        Assert.True(DeployAnimationData.TryParse(def, out var spec) && spec is { AnchorTransformName: "Medium", IsWheelDeployment: true });
        var clip = model.Animations.Select(a => a.FindClip(spec!.Value.ClipName)).First(c => c != null)!;
        var anchor = ClipTargets.FindDeep(Tree, root, spec!.Value.AnchorTransformName)!;
        var paths = clip.Curves.Where(c => c.Kind == AnimationCurveKind.Transform).Select(c => c.TargetPath).Distinct().ToList();
        Assert.Equal(new[] { "Base/BayDoor1", "Base/BayDoor2", "prong", "prong/WheelRetract", "rod" }, paths.OrderBy(p => p, StringComparer.Ordinal).ToArray());
        var parents = new Dictionary<string, string>
        {
            ["Base/BayDoor1"] = "Base", ["Base/BayDoor2"] = "Base", ["prong"] = "Medium", ["prong/WheelRetract"] = "prong", ["rod"] = "Medium",
        };
        foreach (var path in paths)
        {
            var node = ClipTargets.ResolveCurveTarget(Tree, root, anchor, path)!;
            Assert.Equal(path.Split('/').Last(), node.Name);
            Assert.Equal(parents[path], ParentName(root, node));
        }
    }

    // ---- sun tracking ---------------------------------------------------------------------------------------------------------

    [InstallFact]
    public void Tracking_target_is_the_angle_in_the_pivot_plane_and_steps_the_short_way_at_a_limited_rate()
    {
        var s = SysMath.Sqrt(0.5);
        // Pivot turns about +Y, faces +Z; the sun at 45 degrees toward +X in the XZ plane: +45 degrees.
        var a = SunTracking.TargetAngle(new Vec3(s, 0, s), Quat.Identity, Vec3.UnitY, Vec3.UnitZ)!.Value;
        Assert.Equal(SysMath.PI / 4, a, 9);
        // The same sun seen by a pivot whose clip pose is +90 degrees about Y (hand: sunLocal = (-s, 0, s)): -45 degrees.
        var b = SunTracking.TargetAngle(new Vec3(s, 0, s), Quat.FromAxisAngle(Vec3.UnitY, SysMath.PI / 2), Vec3.UnitY, Vec3.UnitZ)!.Value;
        Assert.Equal(-SysMath.PI / 4, b, 9);
        // A sun along the pivot axis defines no turn.
        Assert.Null(SunTracking.TargetAngle(Vec3.UnitY, Quat.Identity, Vec3.UnitY, Vec3.UnitZ));
        // Out of plane: only the in-plane part counts (sun at 30 degrees above the plane, 90 degrees toward +X: +90 degrees).
        var c = SunTracking.TargetAngle(new Vec3(SysMath.Cos(SysMath.PI / 6), SysMath.Sin(SysMath.PI / 6), 0), Quat.Identity, Vec3.UnitY, Vec3.UnitZ)!.Value;
        Assert.Equal(SysMath.PI / 2, c, 9);

        Assert.Equal(3.1, SunTracking.StepToward(3.0, -3.0, 0.1), 9);
        Assert.Equal(-3.0, SunTracking.StepToward(3.0, -3.0, 1.0), 9);
        Assert.Equal(-0.1, SunTracking.StepToward(0.0, -2.0, 0.1), 9);
        Assert.Equal(SysMath.PI - 0.1, SunTracking.WrapPi(SysMath.PI - 0.1 + 2 * SysMath.PI), 9);
        Assert.Equal(45.0, SunTracking.ErrorDegrees(Vec3.UnitX, new Vec3(1, 1, 0)), 9);
        Assert.Equal(30.0, SunTracking.FloorDegrees(Vec3.UnitY, new Vec3(0, SysMath.Sin(SysMath.PI / 6), SysMath.Cos(SysMath.PI / 6))), 9);
    }

    // ---- linked mesh ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The craft Aeris 4A's fuel line (PARTDATA pos = -0.223904356, -0.0542270504, 0.0808728784): hand length
    /// sqrt(0.050132 + 0.002941 + 0.006540) = 0.24416 m. The line's far end must land on the link position.
    /// </summary>
    [InstallFact]
    public void Line_length_is_the_distance_to_the_link_and_its_far_end_meets_it_and_the_long_axis_and_zero_links_hold()
    {
        var to = new Vec3(-0.223904356, -0.0542270504, 0.0808728784);
        var axis = new LinkedLineAxis(1, 1.0, 1.0);
        var pose = LinkedMeshPose.Line(Vec3.Zero, to, Quat.Identity, new Vec3(1, 1, 1), axis);
        Assert.Equal(0.24416, pose.Scale.Y, 4);
        Assert.Equal(1.0, pose.Scale.X, 12);
        var far = pose.Position + pose.Rotation.Rotate(new Vec3(0, axis.FarDistance * pose.Scale.Y, 0));
        Near(to, far, 1e-9);

        // A longer reach (far = 2) and a mesh scale of 0.5 along the axis: the far end still meets the target.
        var axis2 = new LinkedLineAxis(1, 1.0, 2.0);
        var pose2 = LinkedMeshPose.Line(new Vec3(0.1, 0, 0), to, Quat.Identity, new Vec3(1, 0.5, 1), axis2);
        var far2 = pose2.Position + pose2.Rotation.Rotate(new Vec3(0, axis2.FarDistance * pose2.Scale.Y, 0));
        Near(to, far2, 1e-9);

        // A rest rotation is taken into account: the line is authored along +X by a +90 degree turn about Z (Y goes to -X).
        var rest = Quat.FromAxisAngle(Vec3.UnitZ, SysMath.PI / 2);
        var pose3 = LinkedMeshPose.Line(Vec3.Zero, to, rest, new Vec3(1, 1, 1), axis);
        var far3 = pose3.Position + pose3.Rotation.Rotate(new Vec3(0, axis.FarDistance * pose3.Scale.Y, 0));
        Near(to, far3, 1e-9);

        // A zero-length link collapses the mesh and keeps the rest rotation.
        var zero = LinkedMeshPose.Line(new Vec3(1, 2, 3), new Vec3(1, 2, 3), Quat.Identity, new Vec3(1, 1, 1), new LinkedLineAxis(1, 1.0, 1.0));
        Assert.Equal(1e-4, zero.Scale.Y, 12);
        Near(new Vec3(1, 2, 3), zero.Position);
        Near(new Vec3(1, 0, 0), zero.Rotation.Rotate(Vec3.UnitX));

        // The long axis is the largest scaled extent, and the side it reaches to.
        var a = LinkedMeshPose.LongAxis(Vec3.Zero, new Vec3(0.1, 1, 0.1), new Vec3(1, 1, 1))!.Value;
        Assert.Equal((1, 1.0, 1.0), (a.Axis, a.Sign, a.FarDistance));
        var b = LinkedMeshPose.LongAxis(new Vec3(0, -2, 0), new Vec3(0.1, 0.5, 0.1), new Vec3(1, 1, 1))!.Value;
        Assert.Equal((1, -1.0, 2.0), (b.Axis, b.Sign, b.FarDistance));
        // A scale of 10 on X makes X the long axis.
        Assert.Equal(0, LinkedMeshPose.LongAxis(Vec3.Zero, new Vec3(0.2, 1, 0.1), new Vec3(10, 1, 1))!.Value.Axis);
        Assert.Null(LinkedMeshPose.LongAxis(Vec3.Zero, Vec3.Zero, new Vec3(1, 1, 1)));
    }

    [InstallFact]
    public void From_to_rotation_turns_one_vector_onto_another_including_opposite_ones()
    {
        foreach (var (f, t) in new[] { (Vec3.UnitY, Vec3.UnitX), (Vec3.UnitZ, new Vec3(1, 1, 1).Normalized), (Vec3.UnitX, -Vec3.UnitX), (Vec3.UnitY, Vec3.UnitY) })
            Near(t, LinkedMeshPose.FromToRotation(f, t).Rotate(f), 1e-9);
    }

    // ---- canopy trail and heat tint --------------------------------------------------------------------------------------------

    [InstallFact]
    public void Canopy_trail_follows_the_airflow_with_an_exponential_slerp_and_holds_when_slow()
    {
        Near(new Vec3(0, 0, -1), ChuteCanopyPose.TrailDirection(null, new Vec3(0, 0, -5), 50.0, 0.02)!.Value);
        // k = 1 - exp(-4 dt) = 0.5 at dt = ln 2 / 4: halfway between +X and +Y is 45 degrees.
        var half = ChuteCanopyPose.TrailDirection(Vec3.UnitX, Vec3.UnitY, 50.0, SysMath.Log(2) / 4)!.Value;
        Near(new Vec3(SysMath.Sqrt(0.5), SysMath.Sqrt(0.5), 0), half, 1e-9);
        Assert.Equal(Vec3.UnitX, ChuteCanopyPose.TrailDirection(Vec3.UnitX, Vec3.UnitY, 0.5, 0.1)!.Value);
        Assert.Null(ChuteCanopyPose.TrailDirection(null, null, 50.0, 0.1));
    }

    [InstallFact]
    public void Heat_tint_is_clear_at_the_threshold_and_full_at_the_limit()
    {
        Assert.Equal(new HeatTintColor(0, 0, 0, 0), HeatTint.TintFor(0.0));
        Assert.Equal(new HeatTintColor(0, 0, 0, 0), HeatTint.TintFor(0.5));
        var full = HeatTint.TintFor(1.0);
        Assert.Equal(1.0, full.R, 5); Assert.Equal(0.45, full.G, 5); Assert.Equal(0.10, full.B, 5); Assert.Equal(0.8, full.A, 5);
        Assert.Equal(full, HeatTint.TintFor(3.0));
        // Halfway up the ramp (ratio 0.75): the midpoint of dull (0.55, 0.08, 0.02) and hot (1.0, 0.45, 0.10), alpha 0.4.
        var mid = HeatTint.TintFor(0.75);
        Assert.Equal(0.775, mid.R, 5); Assert.Equal(0.265, mid.G, 5); Assert.Equal(0.06, mid.B, 5); Assert.Equal(0.4, mid.A, 5);
    }
}
