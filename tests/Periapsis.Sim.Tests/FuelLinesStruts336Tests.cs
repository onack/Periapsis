// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 336: the fuel line and the strut as placed in the editor. The link rules (length, direction, nothing in between), the symmetry copies from stored poses, the
/// strut's target through the craft file, the draft and the flight save, a line lost when its two ends are cut apart, and fuel flow and delta-v on stock craft with fuel lines.
/// </summary>
public class FuelLinesStruts336Tests
{
    private readonly ITestOutputHelper _out;
    public FuelLinesStruts336Tests(ITestOutputHelper o) => _out = o;

    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);

    private static Pose P0(double x = 0, double y = 0, double z = 0) => new(new Vec3(x, y, z), Quat.Identity);

    // ---- the link rules -----------------------------------------------------------------------------------------------------

    /// <summary>A cast against upright cylinders (axis Y), as the head casts against the drawn meshes; the two ignored parts are skipped.</summary>
    private static EditorCompoundLink.SegmentCast CylinderCast(params (string Id, Vec3 Centre, double Radius, double HalfHeight)[] cylinders) =>
        (origin, direction, maxDistance, ignoreA, ignoreB) =>
        {
            EditorCompoundLink.SegmentHit? best = null;
            foreach (var (id, c, r, h) in cylinders)
            {
                if (id == ignoreA || id == ignoreB)
                    continue;
                var ox = origin.X - c.X;
                var oz = origin.Z - c.Z;
                var a = direction.X * direction.X + direction.Z * direction.Z;
                if (a < 1e-12)
                    continue;
                var b = 2 * (ox * direction.X + oz * direction.Z);
                var cc = ox * ox + oz * oz - r * r;
                var disc = b * b - 4 * a * cc;
                if (disc < 0)
                    continue;
                var sq = System.Math.Sqrt(disc);
                foreach (var t in new[] { (-b - sq) / (2 * a), (-b + sq) / (2 * a) })
                {
                    if (t < 0 || t > maxDistance)
                        continue;
                    var y = origin.Y + direction.Y * t - c.Y;
                    if (System.Math.Abs(y) > h)
                        continue;
                    if (best is not { } current || t < current.Distance)
                        best = new EditorCompoundLink.SegmentHit(id, t);
                    break;
                }
            }
            return best;
        };

    [Fact]
    public void A_line_between_two_tanks_stands_and_one_through_a_third_part_is_blocked_while_one_through_its_own_part_is_not()
    {
        var clear = CylinderCast(("a", new Vec3(-2, 0, 0), 0.5, 1), ("b", new Vec3(2, 0, 0), 0.5, 1));
        var v = EditorCompoundLink.Evaluate("a", "b", new Vec3(-1.5, 0, 0), new Vec3(1.5, 0, 0), 10, clear);
        Assert.True(v.Ok, v.Reason);
        Assert.True(System.Math.Abs(v.Length - 3) < 1e-9);

        var cast = CylinderCast(("a", new Vec3(-2, 0, 0), 0.5, 1), ("mid", new Vec3(0, 0, 0), 0.3, 1), ("b", new Vec3(2, 0, 0), 0.5, 1));
        var blocked = EditorCompoundLink.Evaluate("a", "b", new Vec3(-1.5, 0, 0), new Vec3(1.5, 0, 0), 10, cast);
        Assert.False(blocked.Ok);
        Assert.Contains("passes through", blocked.Reason);

        // From the far side of its own part (the line crosses part "a", as the original game allows), to "b", with nothing else between.
        var through = EditorCompoundLink.Evaluate("a", "b", new Vec3(-2.5, 0, 0), new Vec3(1.5, 0, 0), 10, clear);
        Assert.True(through.Ok, through.Reason);
    }

    [Theory]
    [InlineData(0.01, "too short")]
    [InlineData(11.0, "too long")]
    public void A_line_outside_the_length_range_is_refused(double length, string reason)
    {
        var cast = CylinderCast(("a", new Vec3(-2, 0, 0), 0.5, 1), ("b", new Vec3(2, 0, 0), 0.5, 1));
        var start = new Vec3(-1.5, 0, 0);
        var v = EditorCompoundLink.Evaluate("a", "b", start, start + new Vec3(length, 0, 0), 10, cast);
        Assert.False(v.Ok);
        Assert.Contains(reason, v.Reason);
    }

    [Fact]
    public void A_line_needs_two_different_parts()
    {
        var cast = CylinderCast(("a", new Vec3(0, 0, 0), 1.0, 2));
        Assert.False(EditorCompoundLink.Evaluate("a", "a", new Vec3(1, 0, 0), new Vec3(0, 0, 1), 10, cast).Ok);
        Assert.False(EditorCompoundLink.Evaluate("a", null, new Vec3(1, 0, 0), new Vec3(0, 0, 1), 10, cast).Ok);
    }

    [Fact]
    public void The_part_at_an_end_point_is_found_by_a_probe_from_just_outside_it()
    {
        var cast = CylinderCast(("a", new Vec3(0, 0, 0), 1.0, 2), ("b", new Vec3(5, 0, 0), 1.0, 2));
        Assert.Equal("a", EditorCompoundLink.EntryAt(new Vec3(1, 0, 0), new Vec3(1, 0, 0), cast));
        Assert.Null(EditorCompoundLink.EntryAt(new Vec3(3, 0, 0), new Vec3(1, 0, 0), cast));
    }

    [Fact]
    public void BuildLink_puts_the_end_in_the_part_frame_and_turns_the_end_cap_onto_the_normal()
    {
        var pose = new Pose(new Vec3(1, 2, 3), Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        var end = new Vec3(1, 2, 3) + new Vec3(0, 0.5, 4);
        var normal = new Vec3(0, 0, -1);
        var link = EditorCompoundLink.BuildLink(pose, end, normal);

        // pos is the end seen from the part, and carries back to the end.
        Assert.True((pose.TransformPoint(link.Position) - end).Magnitude < 1e-9);
        Assert.True(System.Math.Abs(link.Direction.Magnitude - 1) < 1e-9);
        Assert.True((link.Direction - link.Position / link.Position.Magnitude).Magnitude < 1e-9);
        // The end anchor's +X, turned by rot and then by the part, is the surface normal.
        var cap = pose.Rotation.Rotate(link.Rotation.Rotate(Vec3.UnitX));
        Assert.True((cap - normal).Magnitude < 1e-9);
    }

    // ---- symmetry copies --------------------------------------------------------------------------------------------------------

    [Fact]
    public void LinkLanded_carries_the_end_to_each_copy_and_removes_a_copy_that_may_not_stand()
    {
        // A core tank at the origin (radius 0.6) with two radial tanks at +-X (radius 0.5, centres +-2); a line sits on each radial tank, facing the core.
        var cat = PartCatalogue.FromText("""
            PART { name = line
              maxLength = 10
              node_attach = 0,0,0,1,0,0
              MODULE { name = CModuleLinkedMesh
                lineObjName = obj_line }
              MODULE { name = CModuleFuelLine } }
            PART { name = tank
              mass = 1 }
            """);
        var draft = new EditorAssemblyDraft();
        var core = draft.PlaceRoot("tank", Pose.Identity, 1);
        var left = draft.PlaceFree("tank", P0(-2), 1);
        var right = draft.PlaceFree("tank", P0(2), 1);
        draft.FormGroup(new[] { left, right }); // the ring the lines turn round the core with
        var node = new AttachmentNode("node_attach", 0, 0, 0, 1, 0, 0, null);
        var lineA = draft.AttachAt(left, node, "line", node, new Pose(new Vec3(-1.5, 0, 0), Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI)), 0.05);
        var lineB = draft.AttachAt(right, node, "line", node, new Pose(new Vec3(1.5, 0, 0), Quat.Identity), 0.05);
        var cast = CylinderCast(("core", new Vec3(0, 0, 0), 0.6, 1.5), ("L", new Vec3(-2, 0, 0), 0.5, 1.5), ("R", new Vec3(2, 0, 0), 0.5, 1.5));

        // The draft's ids are generated: map the cylinders onto them.
        string? Map(string? id) => id switch { "core" => core, "L" => left, "R" => right, _ => null };
        string? Unmap(string? id) => id == core ? "core" : id == left ? "L" : id == right ? "R" : id;
        EditorCompoundLink.SegmentCast ById = (o, d, m, ia, ib) =>
        {
            var hit = cast(o, d, m, Unmap(ia), Unmap(ib));
            return hit is { } h ? new EditorCompoundLink.SegmentHit(Map(h.EntryId), h.Distance) : null;
        };

        var def = cat.ByName["line"];
        var warnings = new List<string>();
        var kept = EditorCompoundLink.LinkLanded(draft, def, new[] { lineA, lineB }, new Vec3(-0.6, 0, 0), new Vec3(-1, 0, 0), core, ById, warnings);

        Assert.Equal(2, kept.Count);
        Assert.Empty(warnings);
        Assert.True(draft.TryGetEntry(lineA, out var a));
        Assert.True(draft.TryGetEntry(lineB, out var b));
        Assert.Equal(core, a.FuelLineTargetEntryId);
        Assert.Equal(core, b.FuelLineTargetEntryId);
        Assert.NotNull(a.LinkedMesh);
        // The copy's end is the primary's carried through the rotation about the core's axis: its link position is the same in its own frame.
        Assert.True((a.LinkedMesh!.Value.Position - b.LinkedMesh!.Value.Position).Magnitude < 1e-9);
        Assert.True((b.AssemblyPose.TransformPoint(b.LinkedMesh!.Value.Position) - new Vec3(0.6, 0, 0)).Magnitude < 1e-9);

        // A copy whose carried end lands where no part is (here: well above the core) is removed.
        var lineC = draft.AttachAt(left, node, "line", node, new Pose(new Vec3(0, 5, 0), Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI)), 0.05);
        var lineD = draft.AttachAt(right, node, "line", node, new Pose(new Vec3(1.5, 0, 0), Quat.Identity), 0.05);
        warnings.Clear();
        kept = EditorCompoundLink.LinkLanded(draft, def, new[] { lineD, lineC }, new Vec3(0.6, 0, 0), new Vec3(1, 0, 0), core, ById, warnings);
        Assert.Equal(new[] { lineD }, kept);
        Assert.Single(warnings);
        Assert.False(draft.TryGetEntry(lineC, out _));
    }

    [Fact]
    public void SweepEnd_turns_the_end_by_the_angle_the_start_turned_and_keeps_the_height_offset()
    {
        var core = new Pose(new Vec3(0, 1, 0), Quat.Identity);
        // The primary's line: start 2 m out on +X at height 0.5, end on the core's +X surface (radius 0.6) at height 0.3.
        var start0 = new Vec3(2, 0.5, 0);
        var end0 = new Vec3(0.6, 0.3, 0);
        foreach (var degrees in new[] { 90.0, 180.0, 240.0 })
        {
            var turn = Quat.FromAxisAngle(Vec3.UnitY, degrees * System.Math.PI / 180);
            var startI = turn.Rotate(start0 - core.Position) + core.Position + new Vec3(0, 0.2, 0);
            var (end, normal) = EditorCompoundLink.SweepEnd(core, start0, startI, end0, new Vec3(1, 0, 0));
            var expected = turn.Rotate(end0 - core.Position) + core.Position + new Vec3(0, 0.2, 0);
            Assert.True((end - expected).Magnitude < 1e-9, $"{degrees} degrees: {end} against {expected}");
            Assert.True((normal - turn.Rotate(new Vec3(1, 0, 0))).Magnitude < 1e-9);
            // The end stays on the core's surface: its distance from the axis is unchanged.
            Assert.True(System.Math.Abs(new Vec3(end.X, 0, end.Z).Magnitude - 0.6) < 1e-9);
        }
        // A start on the axis has no angle: the end only moves along the axis.
        var (onAxis, _) = EditorCompoundLink.SweepEnd(core, start0, new Vec3(0, 2, 0), end0, new Vec3(1, 0, 0));
        Assert.True(System.Math.Abs(new Vec3(onAxis.X, 0, onAxis.Z).Magnitude - 0.6) < 1e-9);
    }

    // ---- plan 1589: a copy's line reaches the counterpart of the target, also when the target is in a ring of its own --------

    private const string LineAndTankParts = """
        PART { name = line
          maxLength = 10
          node_attach = 0,0,0,1,0,0
          MODULE { name = CModuleLinkedMesh
            lineObjName = obj_line }
          MODULE { name = CModuleFuelLine } }
        PART { name = tank
          mass = 1 }
        """;

    [Fact]
    public void Two_rings_of_two_a_line_from_a_tank_of_one_to_a_tank_of_the_other_reaches_the_other_tank_on_the_copys_own_side()
    {
        var cat = PartCatalogue.FromText(LineAndTankParts);
        var node = new AttachmentNode("node_attach", 0, 0, 0, 1, 0, 0, null);
        var draft = new EditorAssemblyDraft();
        var core = draft.PlaceRoot("tank", Pose.Identity, 1);
        var a1 = draft.AttachAt(core, node, "tank", node, P0(2), 0.05);
        var a2 = draft.AttachAt(core, node, "tank", node, P0(-2), 0.05);
        draft.FormGroup(new[] { a1, a2 });
        var b1 = draft.AttachAt(core, node, "tank", node, P0(0, 0, 2), 0.05);
        var b2 = draft.AttachAt(core, node, "tank", node, P0(0, 0, -2), 0.05);
        draft.FormGroup(new[] { b1, b2 });
        // B1 feeds A1 and the copy on B2 must feed A2.
        var line1 = draft.AttachAt(b1, node, "line", node, P0(0.5, 0, 2), 0.05);
        var line2 = draft.AttachAt(b2, node, "line", node, P0(-0.5, 0, -2), 0.05);
        draft.FormGroup(new[] { line1, line2 });
        var cast = CylinderCast((core, Vec3.Zero, 0.6, 1.5), (a1, new Vec3(2, 0, 0), 0.5, 1.5), (a2, new Vec3(-2, 0, 0), 0.5, 1.5),
            (b1, new Vec3(0, 0, 2), 0.5, 1.5), (b2, new Vec3(0, 0, -2), 0.5, 1.5));

        var warnings = new List<string>();
        var kept = EditorCompoundLink.LinkLanded(draft, cat.ByName["line"], new[] { line1, line2 }, new Vec3(2, 0, 0.5), new Vec3(0, 0, 1), a1, cast, warnings);

        Assert.Empty(warnings);
        Assert.Equal(2, kept.Count);
        Assert.True(draft.TryGetEntry(line1, out var e1));
        Assert.True(draft.TryGetEntry(line2, out var e2));
        Assert.Equal(a1, e1.FuelLineTargetEntryId);
        Assert.Equal(a2, e2.FuelLineTargetEntryId);
        Assert.True((e2.AssemblyPose.TransformPoint(e2.LinkedMesh!.Value.Position) - new Vec3(-2, 0, -0.5)).Magnitude < 1e-9);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void A_ring_of_lines_each_tank_to_the_next_reaches_the_next_tank_for_every_copy(int count)
    {
        var cat = PartCatalogue.FromText(LineAndTankParts);
        var node = new AttachmentNode("node_attach", 0, 0, 0, 1, 0, 0, null);
        var draft = new EditorAssemblyDraft();
        var core = draft.PlaceRoot("tank", Pose.Identity, 1);
        var step = 2 * System.Math.PI / count;
        var tanks = new List<string>();
        var cylinders = new List<(string, Vec3, double, double)> { (core, Vec3.Zero, 0.6, 1.5) };
        for (var k = 0; k < count; k++)
        {
            var centre = Quat.FromAxisAngle(Vec3.UnitY, step * k).Rotate(new Vec3(2.5, 0, 0));
            tanks.Add(draft.AttachAt(core, node, "tank", node, new Pose(centre, Quat.Identity), 0.05));
            cylinders.Add((tanks[k], centre, 0.5, 1.5));
        }
        draft.FormGroup(tanks);
        // The primary line: from tank 0 to tank 1 (its end on the tank's side nearest the start).
        var next = Quat.FromAxisAngle(Vec3.UnitY, step).Rotate(new Vec3(2.5, 0, 0));
        var towards = (next - new Vec3(2.5, 0, 0)).Normalized;
        var start0 = new Vec3(2.5, 0, 0) + towards * 0.5;
        var end0 = next - towards * 0.5;
        var lines = new List<string>();
        for (var k = 0; k < count; k++)
            lines.Add(draft.AttachAt(tanks[k], node, "line", node, new Pose(Quat.FromAxisAngle(Vec3.UnitY, step * k).Rotate(start0), Quat.Identity), 0.05));
        draft.FormGroup(lines);
        var cast = CylinderCast(cylinders.ToArray());

        var warnings = new List<string>();
        var kept = EditorCompoundLink.LinkLanded(draft, cat.ByName["line"], lines, end0, (end0 - next).Normalized, tanks[1], cast, warnings);

        Assert.Empty(warnings);
        Assert.Equal(count, kept.Count);
        for (var k = 0; k < count; k++)
        {
            Assert.True(draft.TryGetEntry(lines[k], out var e));
            Assert.Equal(tanks[(k + 1) % count], e.FuelLineTargetEntryId);
        }
    }

    [Fact]
    public void SweepCentre_is_the_part_both_mounts_hang_from_and_falls_back_for_a_shared_mount()
    {
        var node = new AttachmentNode("node_attach", 0, 0, 0, 1, 0, 0, null);
        var draft = new EditorAssemblyDraft();
        var core = draft.PlaceRoot("tank", Pose.Identity, 1);
        var a = draft.AttachAt(core, node, "tank", node, P0(2), 0.05);
        var b = draft.AttachAt(core, node, "tank", node, P0(-2), 0.05);
        var c = draft.AttachAt(core, node, "tank", node, P0(0, 0, 2), 0.05);
        draft.FormGroup(new[] { a, b });
        Assert.Equal(core, EditorCompoundLink.SweepCentre(draft, a, b, c)); // target in another ring: still the core
        Assert.Equal(core, EditorCompoundLink.SweepCentre(draft, core, core, a)); // shared mount, not in a ring: the mount
        // A line mounted on one of the ring reaches the core: the core is the centre. A line mounted on the core reaches a member of the ring: the core is the centre again.
        Assert.Equal(core, EditorCompoundLink.SweepCentre(draft, a, core));
        Assert.Equal(core, EditorCompoundLink.SweepCentre(draft, core, a));
    }

    [Fact]
    public void SweepEnd_reflects_the_end_for_a_radial_twin()
    {
        var (end, normal) = EditorCompoundLink.SweepEnd(Pose.Identity, new Vec3(2, 0, 1), new Vec3(2, 0, -1), new Vec3(0.6, 0.3, 0.3), new Vec3(1, 0, 1), reflect: true);
        Assert.True((end - new Vec3(0.6, 0.3, -0.3)).Magnitude < 1e-9, end.ToString());
        Assert.True((normal - new Vec3(1, 0, -1)).Magnitude < 1e-9);
    }

    // ---- plan 1594: a start on the mirror plane still has a twin when the far end is not on it -------------------------------

    [Fact]
    public void SweepEnd_reflects_across_the_mirror_plane_when_the_start_is_on_it()
    {
        // Core axis +Y at the origin, hangar up +Y: the plane's normal is the fallback axis (Cross(Y, Z) = +X). The start is on the plane (x = 0), the end is on one side of it.
        var start = new Vec3(0, 0, 1);
        var (end, normal) = EditorCompoundLink.SweepEnd(Pose.Identity, start, start, new Vec3(1.5, 0.3, 0.2), new Vec3(1, 0, 0), reflect: true, hangarUp: Vec3.UnitY);
        Assert.True((end - new Vec3(-1.5, 0.3, 0.2)).Magnitude < 1e-9, end.ToString());
        Assert.True((normal - new Vec3(-1, 0, 0)).Magnitude < 1e-9, normal.ToString());
        // Without the hangar's vertical the end is carried unchanged (the old behaviour).
        var (same, _) = EditorCompoundLink.SweepEnd(Pose.Identity, start, start, new Vec3(1.5, 0.3, 0.2), new Vec3(1, 0, 0), reflect: true);
        Assert.True((same - new Vec3(1.5, 0.3, 0.2)).Magnitude < 1e-9);
    }

    [Fact]
    public void IsSameLink_is_true_only_when_both_ends_coincide()
    {
        var a = new Vec3(0, 0, 1);
        var b = new Vec3(1.5, 0, 0);
        Assert.True(EditorCompoundLink.IsSameLink(a, b, a, b));
        Assert.False(EditorCompoundLink.IsSameLink(a, b, a, new Vec3(-1.5, 0, 0))); // same start, other end: a twin
        Assert.False(EditorCompoundLink.IsSameLink(a, b, new Vec3(0, 0, -1), b));
        // An end that is itself on the plane makes the whole link coincide: no twin.
        var onPlane = new Vec3(0, 0.5, -1);
        var (end, _) = EditorCompoundLink.SweepEnd(Pose.Identity, a, a, onPlane, new Vec3(0, 0, -1), reflect: true, hangarUp: Vec3.UnitY);
        Assert.True(EditorCompoundLink.IsSameLink(a, onPlane, a, end));
    }

    [Fact]
    public void Collect_keeps_a_coincident_twin_only_for_a_compound_link()
    {
        var draft = new EditorAssemblyDraft();
        var tank = draft.PlaceRoot("tankA");
        draft.ToolMethod = EditorSymmetryMethod.Radial;
        draft.RadialCount = 2;
        // A surface start on the plane through the tank's axis (the plane's normal is X in this frame): its twin lands on it.
        var onPlane = new Pose(new Vec3(0, 0.2, 0.6), Quat.Identity);
        Assert.Empty(EditorSymmetryCopies.Collect(draft, tank, true, onPlane, Vec3.UnitY)); // an ordinary part on the plane has no twin
        var kept = Assert.Single(EditorSymmetryCopies.Collect(draft, tank, true, onPlane, Vec3.UnitY, keepCoincidentTwin: true));
        Assert.True((kept.Pose.Position - onPlane.Position).Magnitude < 1e-9);
    }

    // ---- the craft file, the draft and the flight save -------------------------------------------------------------------------

    private const string StrutParts = """
        PART { name = tank
          mass = 1
          attachRules = 1,1,1,1,0
          node_attach = 0,0,0,0,0,1 }
        PART { name = strutConnector
          maxLength = 10
          attachRules = 0,1,0,0,1
          node_attach = 0,0,0,1,0,0
          MODULE { name = CModuleLinkedMesh
            lineObjName = obj_strut }
          MODULE { name = CModuleStrut
            linearStrength = 150 } }
        PART { name = fuelLine
          maxLength = 10
          attachRules = 0,1,0,0,1
          node_attach = 0,0,0,1,0,0
          MODULE { name = CModuleLinkedMesh
            lineObjName = obj_line }
          MODULE { name = CModuleFuelLine } }
        """;

    private static string StrutCraftText(string partName) => $$"""
        ship = T
        version = 1.12.5
        type = VAB
        PART
        {
            part = tank_1
            partName = Part
            pos = 0,0,0
            rot = 0,0,0,1
            attPos0 = 0,0,0
            link = {{partName}}_3
            link = tank_2
        }
        PART
        {
            part = tank_2
            partName = Part
            pos = 2,0,0
            rot = 0,0,0,1
            attPos0 = 0,0,0
        }
        PART
        {
            part = {{partName}}_3
            partName = CompoundPart
            pos = 0.5,0,0
            rot = 0,0,0,1
            attPos0 = 0,0,0
            srfN = srfAttach, tank_1
            PARTDATA
            {
                tgt = 2
                pos = 1.5,0,0
                rot = 0,0,0,1
                dir = 1,0,0
            }
        }
        """;

    [Theory]
    [InlineData("strutConnector", true)]
    [InlineData("fuelLine", false)]
    public void A_strut_carries_its_target_where_a_fuel_line_carries_its_own(string partName, bool strut)
    {
        var cat = PartCatalogue.FromText(StrutParts);
        var doc = CraftDocument.Parse(ConfigParser.Parse(StrutCraftText(partName)).File!);
        var asm = CraftAssembly.Build(doc, cat);
        var line = asm.Parts.Single(p => p.PartName == partName);
        Assert.Equal("tank_2", strut ? line.StrutTargetInstanceId : line.FuelLineTargetInstanceId);
        Assert.Null(strut ? line.FuelLineTargetInstanceId : line.StrutTargetInstanceId);
        Assert.Equal("tank_2", line.LinkTargetInstanceId);
        Assert.NotNull(line.LinkedMesh);

        // Editor: load, write, parse, build gives the same ends.
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, cat));
        var entry = load.Draft.Entries.Single(e => e.PartName == partName);
        Assert.NotNull(entry.LinkTargetEntryId);
        Assert.Equal(strut, entry.StrutTargetEntryId is not null);
        var written = EditorAssemblyDraftCraftWriter.Write(load.Draft, cat, "T");
        var reparsed = CraftDocument.Parse(ConfigParser.Parse(written.ToConfigString()).File!);
        var again = CraftAssembly.Build(reparsed, cat).Parts.Single(p => p.PartName == partName);
        Assert.NotNull(again.LinkTargetInstanceId);
        Assert.Equal(strut, again.StrutTargetInstanceId is not null);
        Assert.True((again.LinkedMesh!.Value.Position - line.LinkedMesh!.Value.Position).Magnitude < 1e-6);
    }

    [Fact]
    public void Flight_save_round_trip_keeps_a_struts_target_and_link()
    {
        var parts = new[]
        {
            new CraftAssemblyPart("tankA_2", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0),
            new CraftAssemblyPart("tankB_3", "tank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "tankA_2"),
            new CraftAssemblyPart("strut_4", "strutConnector", new Pose(Vec3.Zero, Quat.Identity), 0.01, ParentInstanceId: "tankA_2",
                LinkedMesh: new LinkedMeshAttachment(new Vec3(1, 0, 0), Quat.Identity, new Vec3(1, 0, 0)), StrutTargetInstanceId: "tankB_3"),
        };
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        world.AddVessel(
            new RailsVessel(2, new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 0, 2), 0, "Struts"),
            partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);

        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { Body }).Vessels[0];
        var strut = loaded.AssemblyParts!.Single(p => p.PartInstanceId == "strut_4");
        Assert.Equal("tankB_3", strut.StrutTargetInstanceId);
        Assert.Null(strut.FuelLineTargetInstanceId);
        Assert.NotNull(strut.LinkedMesh);
    }

    // ---- a line is lost when its ends are cut apart ----------------------------------------------------------------------------

    private static (SimWorld World, List<CraftAssemblyPart> Parts) CutWorld()
    {
        // core (root) with a decoupler under it carrying a booster; a strut and a fuel line from the core to the booster, and a strut that stays on the core.
        var parts = new List<CraftAssemblyPart>
        {
            new("core_1", "tank", P0(), 1000),
            new("dec_2", "decoupler", P0(0, -1), 50, ParentInstanceId: "core_1"),
            new("booster_3", "tank", P0(0, -2), 1000, ParentInstanceId: "dec_2"),
            new("sideA_4", "tank", P0(1), 500, ParentInstanceId: "core_1"),
            new("strutAcross_5", "strutConnector", P0(0.5), 10, ParentInstanceId: "core_1", StrutTargetInstanceId: "booster_3"),
            new("lineAcross_6", "fuelLine", P0(0.5), 10, ParentInstanceId: "core_1", FuelLineTargetInstanceId: "booster_3"),
            new("strutNear_7", "strutConnector", P0(0.5), 10, ParentInstanceId: "core_1", StrutTargetInstanceId: "sideA_4"),
        };
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        world.AddVessel(
            new RailsVessel(2, new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 0, 2), 0, "Cut"),
            partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        return (world, parts);
    }

    [Fact]
    public void A_decoupler_cut_removes_the_lines_that_cross_it_and_destroying_a_lines_target_destroys_the_line()
    {
        var (world, _) = CutWorld();
        var debris = world.DecouplerSplit(0, new[] { "dec_2" });
        Assert.Equal(1, debris);

        var kept = world.Vessels[0].AssemblyParts!.Select(p => p.PartInstanceId).ToList();
        var dropped = world.Vessels[1].AssemblyParts!.Select(p => p.PartInstanceId).ToList();
        _out.WriteLine("primary: " + string.Join(", ", kept) + " | debris: " + string.Join(", ", dropped));
        Assert.DoesNotContain("strutAcross_5", kept.Concat(dropped));
        Assert.DoesNotContain("lineAcross_6", kept.Concat(dropped));
        Assert.Contains("strutNear_7", kept);
        Assert.Contains("sideA_4", kept);
        Assert.Contains("booster_3", dropped);

        // A fresh craft: destroying a line's target removes the line that points at it.
        var (destroyed, _) = CutWorld();
        destroyed.RemoveParts(0, new[] { "sideA_4" });
        var ids = destroyed.Vessels[0].AssemblyParts!.Select(p => p.PartInstanceId).ToList();
        Assert.DoesNotContain("strutNear_7", ids);
        Assert.Contains("strutAcross_5", ids);
        Assert.Contains("lineAcross_6", ids);
    }

    [Fact]
    public void Dangling_draft_lines_are_removed_and_unlinked_ones_left_alone()
    {
        var draft = new EditorAssemblyDraft();
        var core = draft.PlaceRoot("tank", Pose.Identity, 1);
        var other = draft.PlaceFree("tank", P0(2), 1);
        var good = draft.PlaceFree("strutConnector", P0(0.5), 0.05);
        draft.SetStrutTarget(good, other);
        var bad = draft.PlaceFree("fuelLine", P0(0.5), 0.05);
        draft.SetFuelLineTarget(bad, "gone");
        var unlinked = draft.PlaceFree("fuelLine", P0(0.7), 0.05);

        var removed = draft.RemoveDanglingLinks();

        Assert.Equal(new[] { bad }, removed);
        Assert.True(draft.TryGetEntry(good, out _));
        Assert.True(draft.TryGetEntry(unlinked, out _));
        Assert.True(draft.TryGetEntry(core, out _));
    }

    // ---- stock craft -----------------------------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_stock_strut_keeps_its_target_through_the_editor_round_trip()
    {
        var installRoot = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(installRoot, "GameData"));
        var files = new List<string>();
        foreach (var facility in new[] { "VAB", "SPH" })
        {
            var dir = Path.Combine(installRoot, "Ships", facility);
            if (Directory.Exists(dir))
                files.AddRange(Directory.EnumerateFiles(dir, "*.craft").OrderBy(f => f, StringComparer.Ordinal));
        }

        int struts = 0, unlinked = 0, resolved = 0, afterRoundTrip = 0, filesWithStruts = 0, excluded = 0;
        var failures = new List<string>();
        foreach (var file in files)
        {
            var doc = CraftDocument.Parse(ConfigParser.ParseFile(file).File!);
            var asm = CraftAssembly.Build(doc, catalogue);
            var inFile = asm.Parts.Count(p => p.PartName == CraftAssembly.StrutPartName);
            if (inFile == 0)
                continue;
            filesWithStruts++;
            struts += inFile;
            // A strut the player never linked carries tgt = 0 and no part has that id (2 in the Ravenspear Mk4): it has no target to resolve.
            var resolvable = doc.Parts.Count(p => p.GetPartName() == CraftAssembly.StrutPartName && p.FuelLineTarget is { } t
                && doc.Parts.Any(o => o.PartValue.EndsWith("_" + t, StringComparison.Ordinal)));
            unlinked += inFile - resolvable;
            var linked = asm.Parts.Count(p => p.StrutTargetInstanceId is not null);
            resolved += linked;
            if (linked != resolvable)
                failures.Add($"{Path.GetFileName(file)}: {linked} of {resolvable} resolvable struts resolved");

            var load = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);
            if (load is EditorAssemblyDraftCraftLoader.LoadResult.Failure) // plan 2286 (was plan 663): parts the install does not define are left out now (the editor used to refuse the file)
            {
                excluded += resolvable;
                continue;
            }
            var ok = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(load);
            var written = EditorAssemblyDraftCraftWriter.Write(ok.Draft, catalogue, "RoundTrip");
            var again = CraftAssembly.Build(CraftDocument.Parse(ConfigParser.Parse(written.ToConfigString()).File!), catalogue);
            var after = again.Parts.Count(p => p.StrutTargetInstanceId is not null);
            afterRoundTrip += after;
            if (after != resolvable)
                failures.Add($"{Path.GetFileName(file)}: {after} of {resolvable} struts after the round trip");
            var withLink = again.Parts.Count(p => p.PartName == CraftAssembly.StrutPartName && p.LinkedMesh is not null);
            if (withLink != inFile)
                failures.Add($"{Path.GetFileName(file)}: {withLink} of {inFile} struts keep pos/rot/dir");
        }

        _out.WriteLine($"{struts} struts in {filesWithStruts} of {files.Count} stock craft; {unlinked} never linked (tgt 0); {resolved} resolved by Build, {afterRoundTrip} after editor load, write, parse, Build; {excluded} in files the editor cannot open");
        foreach (var f in failures)
            _out.WriteLine(f);
        Assert.Empty(failures);
        // Plan 2339: 107 struts in 19 files until 2026-12-11, when the owner took the Mk2 Expansion mod's M2X craft out of the install's Ships/SPH (59 craft -> 50).
        Assert.Equal(103, struts);
        Assert.Equal(2, unlinked);
        Assert.Equal(struts - unlinked, resolved);
        Assert.Equal(resolved - excluded, afterRoundTrip);
    }

    private static EditorAssemblyDraft StripLines(EditorAssemblyDraft draft)
    {
        var copy = draft.CopyConnectedToRoot();
        foreach (var e in copy.Entries.Where(e => e.FuelLineTargetEntryId is not null).ToList())
            copy.SetFuelLineTarget(e.EntryId, null);
        return copy;
    }

    private static readonly Dictionary<string, double> DensitiesKg = new() { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0, ["SolidFuel"] = 7.5, ["MonoPropellant"] = 4.0 };

    /// <summary>The Kerbal X (six fuel lines, from the outer boosters into the core's section) analysed in the editor and in flight, with and without its lines.</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Kerbal_X_fuel_lines_feed_the_core_and_editor_and_flight_agree()
    {
        var installRoot = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(installRoot, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var decouplers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in catalogue.Parts)
        {
            if (Periapsis.Sim.Presentation.PartStagingEligibility.IsDecouplerOrClamp(def))
                decouplers.Add(def.JoinKey);
        }

        var doc = CraftDocument.Parse(ConfigParser.ParseFile(Path.Combine(installRoot, "Ships", "VAB", "Kerbal X.craft")).File!);
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, catalogue));
        Assert.Equal(6, load.Draft.Entries.Count(e => e.FuelLineTargetEntryId is not null));

        double Editor(EditorAssemblyDraft d) => EditorStageAnalysis.TotalDeltaV(
            EditorStageAnalysis.Analyse(d, catalogue.ByName, densities, 3.5316e12, 600000, decouplers, null));

        // Flight: every engine on the craft lit, as the first stage with lines does.
        double[] FeedSizes(IReadOnlyList<CraftAssemblyPart> parts, ResourceInventory inv)
        {
            var engines = parts.Where(p => catalogue.ByName.TryGetValue(p.PartName, out var def) && DemoEngineModule.TryParseStockEngine(def, out var s) && s is not null)
                .Select(p => p.PartInstanceId).ToHashSet(StringComparer.Ordinal);
            var groups = ActiveEngines.BuildThrusterGroups(parts, engines, catalogue.ByName, decouplers, inv, densities);
            return groups.Select(g => (double)g.FeedTankIndices.Count).OrderBy(x => x).ToArray();
        }

        var asm = CraftAssembly.Build(doc, catalogue, densities);
        var inventory = CraftResourceBuilder.BuildInventory(doc, catalogue, densities, currentStage: 7).Inventory;
        var withLines = FeedSizes(asm.Parts, inventory);
        var stripped = asm.Parts.Select(p => p with { FuelLineTargetInstanceId = null }).ToList();
        var withoutLines = FeedSizes(stripped, inventory);
        _out.WriteLine("feed sizes with lines: " + string.Join(",", withLines) + " | without: " + string.Join(",", withoutLines));
        Assert.True(withLines.Max() > withoutLines.Max(), "the lines must widen what some engine can burn");

        var withDv = Editor(load.Draft);
        _out.WriteLine($"editor total dV with lines {withDv:F1}");
        Assert.True(withDv > 0);

        // At launch nothing is lit yet: the stack walks the stages from the top one, as the editor does.
        var top = asm.Parts.Max(p => p.Stage ?? -1);
        var invTop = CraftResourceBuilder.BuildInventory(doc, catalogue, densities, currentStage: top).Inventory;
        var flightRows = FlightStageAnalysis.Analyse(asm.Parts, invTop, new HashSet<string>(StringComparer.Ordinal), top, catalogue.ByName, decouplers, densities);
        var editorRows = EditorStageAnalysis.Analyse(load.Draft, catalogue.ByName, densities, 3.5316e12, 600000, decouplers, null);
        _out.WriteLine("editor rows: " + string.Join(" | ", editorRows.Select(r => $"s{r.Stage} {r.DeltaVMetresPerSecond:F1}")));
        _out.WriteLine("flight rows: " + string.Join(" | ", flightRows.Rows.Select(r => $"s{r.Stage} {r.DeltaVMetresPerSecond:F1}")));
        var flight = flightRows.CraftTotalDeltaVMetresPerSecond;
        _out.WriteLine($"flight total dV with lines {flight:F1}");
        Assert.True(System.Math.Abs(flight - withDv) / withDv < 0.01, $"editor {withDv:F1} and flight {flight:F1} must agree within 1 %");

        // Without the lines both change, and still agree.
        var noLines = 0;
        var withoutLinesEditor = Editor(StripLines(load.Draft));
        var withoutLinesFlight = FlightStageAnalysis.Analyse(stripped, invTop, new HashSet<string>(StringComparer.Ordinal), top, catalogue.ByName, decouplers, densities).CraftTotalDeltaVMetresPerSecond;
        _out.WriteLine($"without lines: editor {withoutLinesEditor:F1} flight {withoutLinesFlight:F1}");
        Assert.True(System.Math.Abs(withoutLinesEditor - withoutLinesFlight) / withoutLinesEditor < 0.01);
        // The Kerbal X lights every engine in one stage, so its lines change who can burn what but not the stage's total: the lines' effect on delta-v is in the synthetic craft below.
        _ = noLines;
    }

    // ---- a tank with no engine of its own, feeding the engine through a line -------------------------------------------------

    private const string SideTankParts = """
        PART { name = synthPod
          mass = 0.8 }
        PART { name = synthTank
          mass = 0.5
          RESOURCE { name = LiquidFuel
            amount = 90
            maxAmount = 90 }
          RESOURCE { name = Oxidizer
            amount = 110
            maxAmount = 110 } }
        PART { name = synthDecoupler
          mass = 0.05
          fuelCrossFeed = False
          MODULE { name = ModuleAnchoredDecoupler
            ejectionForce = 10 } }
        PART { name = fuelLine
          mass = 0.05
          MODULE { name = CModuleLinkedMesh
            lineObjName = obj_line }
          MODULE { name = CModuleFuelLine } }
        PART { name = synthEngine
          mass = 0.5
          MODULE { name = ModuleEngines
            maxThrust = 60
            atmosphereCurve { key = 0 345
              key = 1 300 }
            PROPELLANT { name = LiquidFuel
              ratio = 0.9 }
            PROPELLANT { name = Oxidizer
              ratio = 1.1 } } }
        """;

    private static (double Editor, double Flight) SideTankDv(bool withLine)
    {
        var cat = PartCatalogue.FromText(SideTankParts);
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0 };
        Assert.True(AttachmentNode.TryParse("node_stack_top", "0,1,0,0,1,0", out var top));
        Assert.True(AttachmentNode.TryParse("node_stack_bottom", "0,-1,0,0,-1,0", out var bottom));
        Assert.True(AttachmentNode.TryParse("node_stack_side", "1,0,0,1,0,0", out var side));
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("synthPod", 0.8);
        draft.AddStage();
        draft.AddStage();
        var tank = draft.Attach(pod, bottom, "synthTank", top, childMassTonnes: 0.5);
        var engine = draft.Attach(tank, bottom, "synthEngine", top, childMassTonnes: 0.5);
        draft.AssignStage(engine, 1);
        var dec = draft.Attach(tank, side, "synthDecoupler", top, childMassTonnes: 0.05);
        draft.AssignStage(dec, 0);
        var sideTank = draft.Attach(dec, bottom, "synthTank", top, childMassTonnes: 0.5);
        var line = draft.Attach(sideTank, side, "fuelLine", top, childMassTonnes: 0.05);
        if (withLine)
            draft.SetFuelLineTarget(line, tank);

        var none = new HashSet<string>(StringComparer.Ordinal) { "synthDecoupler" };
        var rows = EditorStageAnalysis.Analyse(draft, cat.ByName, densities, 3.5316e12, 600000, none, null);
        var editor = EditorStageAnalysis.TotalDeltaV(rows);

        var text = ConfigWriter.WriteToString(EditorAssemblyDraftCraftWriter.Write(draft, cat, "T").ToConfigFile());
        var craft = CraftDocument.Parse(text);
        var asm = CraftAssembly.Build(craft, cat, densities);
        var inv = CraftResourceBuilder.BuildInventory(craft, cat, densities, currentStage: 1).Inventory;
        var flight = FlightStageAnalysis.Analyse(asm.Parts, inv, new HashSet<string>(StringComparer.Ordinal), 1, cat.ByName, none, densities).CraftTotalDeltaVMetresPerSecond;
        return (editor, flight);
    }

    [Fact]
    public void A_line_from_an_engineless_tank_adds_its_fuel_to_the_stage_and_editor_and_flight_agree()
    {
        var (withEditor, withFlight) = SideTankDv(withLine: true);
        var (withoutEditor, withoutFlight) = SideTankDv(withLine: false);
        _out.WriteLine($"with the line: editor {withEditor:F2} flight {withFlight:F2}; without: editor {withoutEditor:F2} flight {withoutFlight:F2}");
        Assert.True(System.Math.Abs(withEditor - withFlight) < 1e-3);
        Assert.True(System.Math.Abs(withoutEditor - withoutFlight) < 1e-3);
        Assert.True(withEditor > withoutEditor + 100, "the line lets the engine burn the side tank's fuel");

        // By hand: the pod 800, two tanks 500 each, engine 500, decoupler 50, line 50 = 2400 kg dry; each tank holds 90 LF + 110 Ox at 5 kg = 1000 kg (the engine's own 0.9 : 1.1 ratio,
        // so a tank runs dry of both at once; plan 365 matched it: an unmatched fill strands some fuel and moves the staging cue).
        const double perTank = 1000.0;
        var m0Without = 2400.0 + 1000 + 1000;
        var dvWithout = 345 * 9.80665 * System.Math.Log(m0Without / (m0Without - perTank));
        Assert.True(System.Math.Abs(withoutEditor - dvWithout) < 1.0, $"without the line {withoutEditor:F2} against the rocket equation {dvWithout:F2}");
        // Plan 365: the side tank (the one the decoupler takes away) drains first, the decoupler stage then drops its 500 kg tank, 50 kg decoupler and 50 kg line, and the
        // engine goes on with the core tank. Two segments, each the rocket equation: m0 -> m0 - perTank, then (m0 - perTank - 600) -> (m0 - 2 perTank - 600).
        var dvWith = 345 * 9.80665 * (System.Math.Log(m0Without / (m0Without - perTank))
            + System.Math.Log((m0Without - perTank - 600) / (m0Without - 2 * perTank - 600)));
        Assert.True(System.Math.Abs(withEditor - dvWith) < 1.0, $"with the line {withEditor:F2} against the rocket equation {dvWith:F2}");
    }

    // ---- picking up a branch that carries lines ----------------------------------------------------------------------------------

    [Fact]
    public void A_picked_up_branch_keeps_a_line_whose_far_part_came_along_and_loses_one_whose_far_part_stayed()
    {
        var cat = PartCatalogue.FromText(StrutParts.Replace("node_attach = 0,0,0,0,0,1", "node_attach = 0,0,0,0,0,1" + System.Environment.NewLine + "node_stack_top = 0,1,0,0,1,0" + System.Environment.NewLine + "node_stack_bottom = 0,-1,0,0,-1,0"));
        Assert.True(AttachmentNode.TryParse("node_stack_top", "0,1,0,0,1,0", out var top));
        Assert.True(AttachmentNode.TryParse("node_stack_bottom", "0,-1,0,0,-1,0", out var bottom));
        Assert.True(AttachmentNode.TryParse("node_attach", "0,0,0,1,0,0", out var attach));
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("tank", Pose.Identity, 1);
        var a = draft.Attach(root, bottom, "tank", top, childMassTonnes: 1);
        var b = draft.Attach(a, bottom, "tank", top, childMassTonnes: 1);
        var lineInside = draft.Attach(a, attach, "strutConnector", attach, childMassTonnes: 0.05);
        draft.SetStrutTarget(lineInside, b);
        draft.SetLinkedMesh(lineInside, new LinkedMeshAttachment(new Vec3(0, -1, 0), Quat.Identity, new Vec3(0, -1, 0)));
        var lineOutside = draft.Attach(a, attach, "fuelLine", attach, childMassTonnes: 0.05);
        draft.SetFuelLineTarget(lineOutside, root);
        draft.SetLinkedMesh(lineOutside, new LinkedMeshAttachment(new Vec3(0, 1, 0), Quat.Identity, new Vec3(0, 1, 0)));

        var subtree = draft.GetSubtree(a).ToList();
        var taken = draft.DetachBranchBreakingSymmetry(a);
        Assert.Equal(subtree.Count, taken.Count);
        var warnings = new List<string>();
        var newA = draft.AttachAt(root, new AttachmentNode("node_stack_bottom", 0, -1, 0, 0, -1, 0, null), "tank", new AttachmentNode("node_stack_top", 0, 1, 0, 0, 1, 0, null), new Pose(new Vec3(0, -1, 0), Quat.Identity), 1);
        var map = EditorPlacement.CommitSubtreeOnto(draft, id => cat.ByName.TryGetValue(id, out var d) ? d : null, subtree, newA, warnings);

        _out.WriteLine(string.Join("; ", warnings));
        var strut = draft.Entries.Single(e => e.PartName == "strutConnector");
        Assert.Equal(map[b], strut.StrutTargetEntryId);
        Assert.NotNull(strut.LinkedMesh);
        Assert.DoesNotContain(draft.Entries, e => e.PartName == "fuelLine");
        Assert.Contains(warnings, w => w.Contains("stayed behind"));
    }
}
