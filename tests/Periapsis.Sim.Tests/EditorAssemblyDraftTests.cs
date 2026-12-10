// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Scene;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

public class EditorAssemblyDraftTests
{
    private static AttachmentNode Node(string key, double px, double py, double pz, double dx, double dy, double dz)
    {
        Assert.True(AttachmentNode.TryParse(key, $"{px},{py},{pz},{dx},{dy},{dz}", out var node));
        return node;
    }

    [Fact]
    public void PlaceRoot_has_no_parent_and_identity_pose()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core", massTonnes: 1.0);

        Assert.Equal(rootId, draft.RootEntryId);
        Assert.Single(draft.Entries);
        var root = draft.Entries[0];
        Assert.Equal("core", root.PartName);
        Assert.Null(root.ParentEntryId);
        Assert.Null(root.ParentNodeKey);
        Assert.Null(root.ChildNodeKey);
        Assert.Equal(0, root.AssemblyPose.Position.X, precision: 12);
        Assert.Equal(0, root.AssemblyPose.Position.Y, precision: 12);
        Assert.Equal(0, root.AssemblyPose.Position.Z, precision: 12);
        Assert.Equal(Quat.Identity, root.AssemblyPose.Rotation);
    }

    [Fact]
    public void PlaceRoot_twice_throws()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        Assert.Throws<InvalidOperationException>(() => draft.PlaceRoot("core2"));
    }

    [Fact]
    public void PlaceRoot_stores_given_pose()
    {
        var draft = new EditorAssemblyDraft();
        var pose = new Pose(new Vec3(1.5, -0.25, 3), Quat.Identity);
        var rootId = draft.PlaceRoot("core", pose, massTonnes: 1.0);

        Assert.Equal(rootId, draft.RootEntryId);
        Assert.Equal(pose, draft.Entries[0].AssemblyPose);
    }

    [Fact]
    public void InsertRoot_prepends_ahead_of_parked_parts()
    {
        var draft = new EditorAssemblyDraft();
        var parkedPose = new Pose(new Vec3(4, 0, 0), Quat.Identity);
        var parkedId = draft.PlaceFree("loose", parkedPose);
        var rootPose = new Pose(new Vec3(0, 2, 0), Quat.Identity);
        var rootId = draft.InsertRoot("core", rootPose, massTonnes: 1.0);

        Assert.Equal(rootId, draft.RootEntryId);
        Assert.Equal(rootId, draft.Entries[0].EntryId);
        Assert.Equal(rootPose, draft.Entries[0].AssemblyPose);
        Assert.Equal(parkedId, draft.Entries[1].EntryId);
        Assert.False(draft.IsConnectedToRoot(parkedId));
        Assert.True(draft.IsConnectedToRoot(rootId));
    }

    [Fact]
    public void DetachTakingIds_of_root_leaves_unlisted_parked_parts()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var tankId = draft.Attach(rootId!, top, "tank", bottom);
        var freeId = draft.PlaceFree("loose", new Pose(new Vec3(5, 0, 0), Quat.Identity));

        var taken = draft.DetachTakingIds(new[] { rootId!, tankId });

        Assert.Equal(2, taken.Count);
        Assert.Contains(taken, e => e.EntryId == rootId);
        Assert.Contains(taken, e => e.EntryId == tankId);
        Assert.Single(draft.Entries);
        Assert.Equal(freeId, draft.Entries[0].EntryId);
    }

    [Fact]
    public void RestoreEntries_as_root_inserts_in_front_of_parked()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var tankId = draft.Attach(rootId!, top, "tank", bottom);
        var freeId = draft.PlaceFree("loose", new Pose(new Vec3(5, 0, 0), Quat.Identity));

        var taken = draft.DetachTakingIds(new[] { rootId!, tankId });
        draft.RestoreEntries(taken, asRoot: true);

        Assert.Equal(rootId, draft.RootEntryId);
        Assert.Equal(rootId, draft.Entries[0].EntryId);
        Assert.Contains(draft.Entries, e => e.EntryId == tankId);
        Assert.Contains(draft.Entries, e => e.EntryId == freeId);
        Assert.True(draft.IsConnectedToRoot(tankId));
        Assert.False(draft.IsConnectedToRoot(freeId));
    }

    [Fact]
    public void Attach_unknown_parent_throws()
    {
        var draft = new EditorAssemblyDraft();
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        Assert.Throws<ArgumentException>(() => draft.Attach("bogus", top, "tank", bottom));
    }

    [Fact]
    public void Attach_axis_aligned_stack_node_matches_hand_computed_pose()
    {
        // Root at assembly origin, identity rotation. Its top node points straight up
        // (0,1,0), like node_stack_top (docs/09 §1.1.1). The new part's bottom node already
        // points straight down (0,-1,0) — already anti-aligned with the parent's node
        // direction — so the expected rotation is identity and the child sits exactly
        // 2 units above the root (1 unit to each node + 1 unit back to the child's own
        // centre), by hand: (0,2,0).
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core", massTonnes: 1.0);

        var parentNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var childNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var childId = draft.Attach(rootId!, parentNode, "tank", childNode, childMassTonnes: 2.0);

        var child = draft.Entries.Single(e => e.EntryId == childId);
        Assert.Equal(rootId, child.ParentEntryId);
        Assert.Equal("node_stack_top", child.ParentNodeKey);
        Assert.Equal("node_stack_bottom", child.ChildNodeKey);

        Assert.Equal(0, child.AssemblyPose.Position.X, precision: 9);
        Assert.Equal(2, child.AssemblyPose.Position.Y, precision: 9);
        Assert.Equal(0, child.AssemblyPose.Position.Z, precision: 9);
        Assert.Equal(0, child.AssemblyPose.Rotation.X, precision: 9);
        Assert.Equal(0, child.AssemblyPose.Rotation.Y, precision: 9);
        Assert.Equal(0, child.AssemblyPose.Rotation.Z, precision: 9);
        Assert.Equal(1, child.AssemblyPose.Rotation.W, precision: 9);
    }

    [Fact]
    public void Attach_perpendicular_nodes_rotates_child_to_anti_align_directions()
    {
        // Parent's node points along +X (a radial/surface node), the child's own mating
        // node points along -Y in its own local frame — not already anti-aligned, so this
        // exercises the shortest-arc rotation rather than the identity shortcut.
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core", massTonnes: 1.0);

        var parentNode = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var childNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var childId = draft.Attach(rootId!, parentNode, "tank", childNode);
        var child = draft.Entries.Single(e => e.EntryId == childId);

        // Hand-derived: shortest-arc rotation taking (0,-1,0) onto (-1,0,0) is a 90°
        // rotation about -Z, i.e. quaternion (0,0,-sqrt(2)/2,sqrt(2)/2).
        const double s = 0.70710678118654752;
        Assert.Equal(0, child.AssemblyPose.Rotation.X, precision: 9);
        Assert.Equal(0, child.AssemblyPose.Rotation.Y, precision: 9);
        Assert.Equal(-s, child.AssemblyPose.Rotation.Z, precision: 9);
        Assert.Equal(s, child.AssemblyPose.Rotation.W, precision: 9);

        Assert.Equal(2, child.AssemblyPose.Position.X, precision: 9);
        Assert.Equal(0, child.AssemblyPose.Position.Y, precision: 9);
        Assert.Equal(0, child.AssemblyPose.Position.Z, precision: 9);

        // Independently verify the placement contract itself, not just the hand-derived
        // quaternion: the child node's own direction, once placed, must be anti-aligned
        // with the parent node's own outward direction, and the two node positions must
        // coincide in assembly space.
        var parentNodeWorldDir = new Vec3(parentNode.DirX, parentNode.DirY, parentNode.DirZ);
        var childNodeWorldDir = child.AssemblyPose.Rotation.Rotate(
            new Vec3(childNode.DirX, childNode.DirY, childNode.DirZ));
        Assert.Equal(-1, Vec3.Dot(parentNodeWorldDir.Normalized, childNodeWorldDir.Normalized), precision: 9);

        var parentNodeWorldPos = new Vec3(parentNode.PosX, parentNode.PosY, parentNode.PosZ);
        var childNodeWorldPos = child.AssemblyPose.TransformPoint(
            new Vec3(childNode.PosX, childNode.PosY, childNode.PosZ));
        Assert.Equal(parentNodeWorldPos.X, childNodeWorldPos.X, precision: 9);
        Assert.Equal(parentNodeWorldPos.Y, childNodeWorldPos.Y, precision: 9);
        Assert.Equal(parentNodeWorldPos.Z, childNodeWorldPos.Z, precision: 9);
    }

    [Fact]
    public void Chaining_a_second_attach_onto_the_first_child_works()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core", massTonnes: 1.0);

        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var firstId = draft.Attach(rootId!, top, "tank1", bottom, childMassTonnes: 1.0);
        var secondId = draft.Attach(firstId, top, "tank2", bottom, childMassTonnes: 1.0);

        var second = draft.Entries.Single(e => e.EntryId == secondId);
        Assert.Equal(firstId, second.ParentEntryId);
        Assert.Equal(0, second.AssemblyPose.Position.X, precision: 9);
        Assert.Equal(4, second.AssemblyPose.Position.Y, precision: 9);
        Assert.Equal(0, second.AssemblyPose.Position.Z, precision: 9);
    }

    [Fact]
    public void Detach_root_clears_entire_draft()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        draft.Attach(rootId!, top, "a", bottom);

        draft.Detach(rootId!);

        Assert.Empty(draft.Entries);
        Assert.Null(draft.RootEntryId);
    }

    [Fact]
    public void Detach_unknown_id_is_a_no_op()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        draft.Detach("does-not-exist");
        Assert.Single(draft.Entries);

        // A free part on an empty draft: detaching it is a no-op too.
        var empty = new EditorAssemblyDraft();
        var lonelyId = empty.PlaceFree("lonely", new Pose(new Vec3(3, 1, 2), Quat.Identity));
        empty.Detach(lonelyId);
        Assert.Empty(empty.Entries);
        Assert.Null(empty.RootEntryId);
    }

    [Fact]
    public void Detach_free_placed_part_removes_only_that_part_not_entire_draft()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core", massTonnes: 1.0);
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var attachedId = draft.Attach(rootId!, top, "tank", bottom, childMassTonnes: 2.0);

        // Place a free part (inactive, not attached to root tree)
        var freePose = new Pose(new Vec3(5, 0, 0), Quat.Identity);
        var freeId = draft.PlaceFree("loose_part", freePose, massTonnes: 0.5);

        Assert.Equal(3, draft.Entries.Count);
        Assert.Equal(rootId, draft.RootEntryId);

        // Detaching the free part must remove only that entry
        draft.Detach(freeId);

        Assert.Equal(2, draft.Entries.Count);
        Assert.Equal(rootId, draft.RootEntryId);
        Assert.Contains(draft.Entries, e => e.EntryId == attachedId);
        Assert.DoesNotContain(draft.Entries, e => e.EntryId == freeId);
    }

    [Fact]
    public void Detach_free_placed_part_takes_surface_children()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var freeId = draft.PlaceFree("parked", Pose.Identity);
        var srf = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var childNode = Node("node_attach", -0.5, 0, 0, -1, 0, 0);
        var childId = draft.Attach(freeId, srf, "strut", childNode);

        draft.Detach(freeId);

        Assert.DoesNotContain(draft.Entries, e => e.EntryId == freeId);
        Assert.DoesNotContain(draft.Entries, e => e.EntryId == childId);
        Assert.Single(draft.Entries);
    }

    [Fact]
    public void IsNodeOccupied_parent_and_child_nodes_of_an_attach()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var childId = draft.Attach(rootId!, top, "tank", bottom);

        Assert.True(draft.IsNodeOccupied(rootId!, "node_stack_top"));
        Assert.False(draft.IsNodeOccupied(rootId!, "node_stack_bottom"));
        Assert.True(draft.IsNodeOccupied(childId, "node_stack_bottom"));
        Assert.False(draft.IsNodeOccupied(childId, "node_stack_top"));
        Assert.False(draft.IsNodeOccupied("missing", "node_stack_top"));
    }

    [Fact]
    public void Attach_and_AttachAt_to_occupied_parent_node_throw()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        draft.Attach(rootId!, top, "tank1", bottom);

        Assert.Throws<InvalidOperationException>(() =>
            draft.Attach(rootId!, top, "tank2", bottom));
        Assert.Throws<InvalidOperationException>(() =>
            draft.AttachAt(rootId!, top, "tank2", bottom, Pose.Identity));
        Assert.Equal(2, draft.Entries.Count);
    }

    [Fact]
    public void Surface_node_is_not_exclusive()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var srf = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var child = Node("node_attach", -0.5, 0, 0, -1, 0, 0);

        draft.Attach(rootId!, srf, "strut1", child);
        var secondId = draft.Attach(rootId!, srf, "strut2", child);

        Assert.False(draft.IsNodeOccupied(rootId!, "node_attach"));
        Assert.Equal(3, draft.Entries.Count);
        Assert.Equal(secondId, draft.Entries[2].EntryId);
    }

    [Fact]
    public void Detach_frees_occupied_nodes()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var childId = draft.Attach(rootId!, top, "tank", bottom);

        draft.Detach(childId);

        Assert.False(draft.IsNodeOccupied(rootId!, "node_stack_top"));
        var reusedId = draft.Attach(rootId!, top, "tank2", bottom);
        Assert.True(draft.IsNodeOccupied(rootId!, "node_stack_top"));
        Assert.Equal(2, draft.Entries.Count);
        Assert.Equal(reusedId, draft.Entries[1].EntryId);
    }

    [Fact]
    public void DetachTaking_returns_subtree_in_original_order()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var aId = draft.Attach(rootId!, top, "a", bottom);
        var bId = draft.Attach(aId, top, "b", bottom);

        var taken = draft.DetachTaking(aId);

        Assert.Equal(2, taken.Count);
        Assert.Equal(aId, taken[0].EntryId);
        Assert.Equal(bId, taken[1].EntryId);
        Assert.Single(draft.Entries);
        Assert.Equal(rootId, draft.Entries[0].EntryId);
    }

    [Fact]
    public void RestoreEntries_puts_detached_subtree_back()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var aId = draft.Attach(rootId!, top, "a", bottom);
        var bId = draft.Attach(aId, top, "b", bottom);
        var aPose = draft.Entries.Single(e => e.EntryId == aId).AssemblyPose;

        var taken = draft.DetachTaking(aId);
        draft.RestoreEntries(taken);

        Assert.Equal(3, draft.Entries.Count);
        var restoredA = draft.Entries.Single(e => e.EntryId == aId);
        var restoredB = draft.Entries.Single(e => e.EntryId == bId);
        Assert.Equal(rootId, restoredA.ParentEntryId);
        Assert.Equal("node_stack_top", restoredA.ParentNodeKey);
        Assert.Equal(aId, restoredB.ParentEntryId);
        Assert.Equal(aPose, restoredA.AssemblyPose);
        Assert.True(draft.IsNodeOccupied(rootId!, "node_stack_top"));
        Assert.True(draft.IsConnectedToRoot(bId));
    }

    [Fact]
    public void RestoreEntries_after_root_detach_rebuilds_the_draft()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        draft.Attach(rootId!, top, "tank", bottom);

        var taken = draft.DetachTaking(rootId!);
        Assert.Empty(draft.Entries);

        draft.RestoreEntries(taken);

        Assert.Equal(2, draft.Entries.Count);
        Assert.Equal(rootId, draft.RootEntryId);
        Assert.Equal(rootId, draft.Entries[0].EntryId);
    }

    [Fact]
    public void RestoreEntries_duplicate_id_throws_and_does_not_mutate()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var childId = draft.Attach(rootId!, top, "tank", bottom);
        var taken = draft.DetachTaking(childId);

        draft.RestoreEntries(taken);
        Assert.Throws<InvalidOperationException>(() => draft.RestoreEntries(taken));
        Assert.Equal(2, draft.Entries.Count);
    }

    [Fact]
    public void GetSubtree_is_downward_only()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var aId = draft.Attach(rootId!, top, "a", bottom);
        var bId = draft.Attach(aId, top, "b", bottom);

        var fromA = draft.GetSubtree(aId);
        Assert.Equal(2, fromA.Count);
        Assert.Equal(aId, fromA[0].EntryId);
        Assert.Equal(bId, fromA[1].EntryId);
        Assert.DoesNotContain(fromA, e => e.EntryId == rootId);

        var fromB = draft.GetSubtree(bId);
        Assert.Single(fromB);
        Assert.Equal(bId, fromB[0].EntryId);
    }

    [Fact]
    public void GetSubtree_of_root_excludes_free_placed_parts()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var tankId = draft.Attach(rootId!, top, "tank", bottom);
        var freeId = draft.PlaceFree("loose", Pose.Identity);

        var subtree = draft.GetSubtree(rootId!);
        Assert.Equal(2, subtree.Count);
        Assert.Equal(rootId, subtree[0].EntryId);
        Assert.Equal(tankId, subtree[1].EntryId);
        Assert.DoesNotContain(subtree, e => e.EntryId == freeId);
        Assert.Equal(3, draft.Entries.Count);
    }

    [Fact]
    public void CentreOfMass_matches_CraftAssembly_rule_for_equivalent_parts()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("core", massTonnes: 1.0);
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        draft.Attach(rootId!, top, "tank", bottom, childMassTonnes: 3.0);

        var snapshot = draft.Snapshot();

        // Equivalent .craft parts: same positions ((0,0,0) and (0,2,0)) and masses (1, 3).
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = core_1
            	pos = 0,0,0
            }
            PART
            {
            	part = tank_2
            	pos = 0,2,0
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = core
            	mass = 1
            }
            PART
            {
            	name = tank
            	mass = 3
            }
            """);
        var asm = CraftAssembly.Build(craft, cat);

        Assert.Equal(asm.CentreOfMass.X, snapshot.CentreOfMass.X, precision: 9);
        Assert.Equal(asm.CentreOfMass.Y, snapshot.CentreOfMass.Y, precision: 9);
        Assert.Equal(asm.CentreOfMass.Z, snapshot.CentreOfMass.Z, precision: 9);

        // (0*1 + 2*3) / 4 = 1.5
        Assert.Equal(1.5, snapshot.CentreOfMass.Y, precision: 9);
    }

    [Fact]
    public void Snapshot_feeds_SimPresentationAdapter_into_a_valid_RenderFrameSnapshot()
    {
        var draft = new EditorAssemblyDraft();
        var rootId = draft.PlaceRoot("demo.probeCore", massTonnes: 1.0);
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        draft.Attach(rootId!, top, "demo.fuelTank", bottom, childMassTonnes: 2.0);

        var snapshot = draft.Snapshot();
        var vessel = SimPresentationAdapter.BuildVesselSnapshot(
            index: 0, name: "Draft", assemblyParts: snapshot.Parts);

        var frame = new RenderFrameSnapshot(
            universalTime: 0.0,
            cameraOriginInertial: Vec3.Zero,
            bodies: Array.Empty<RenderBodySnapshot>(),
            vessels: new[] { vessel });

        Assert.Single(frame.Vessels);
        var parts = frame.Vessels[0].Parts;
        Assert.NotNull(parts);
        Assert.Equal(2, parts.Count);
        Assert.Equal("demo.probeCore", parts[0].PartName);
        Assert.Equal("demo.fuelTank", parts[1].PartName);
        Assert.NotNull(frame.Vessels[0].PartNames);
        Assert.Equal(2, frame.Vessels[0].PartNames!.Count);

        // Assembly (0,2,0) → vessel-body (0,0,2) is the raw assembly→body mapping (docs/09
        // §1.1.1: +Y assembly stack/nose becomes +Z body forward/nose), but Block 1
        // (docs/plans/020-vessel-attitude-dynamics.md) rebases every part to the assembly's
        // mass-weighted centre of mass first: root mass 1.0 at Y=0, child mass 2.0 at Y=2,
        // CoM.Y = (0*1 + 2*2)/3 = 4/3. Root rebases to Y=-4/3, child to Y=2/3, then both map
        // to body +Z.
        const double comY = 4.0 / 3.0;

        Assert.Equal(0, parts[0].VesselBodyLocalPosition.X, precision: 9);
        Assert.Equal(0, parts[0].VesselBodyLocalPosition.Y, precision: 9);
        Assert.Equal(-comY, parts[0].VesselBodyLocalPosition.Z, precision: 9);

        Assert.Equal(0, parts[1].VesselBodyLocalPosition.X, precision: 9);
        Assert.Equal(0, parts[1].VesselBodyLocalPosition.Y, precision: 9);
        Assert.Equal(2 - comY, parts[1].VesselBodyLocalPosition.Z, precision: 9);
    }

    [Fact]
    public void FormGroup_four_members_each_sees_the_others()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var ids = new[]
        {
            draft.PlaceFree("w", Pose.Identity),
            draft.PlaceFree("w", new Pose(new Vec3(1, 0, 0), Quat.Identity)),
            draft.PlaceFree("w", new Pose(new Vec3(0, 0, 1), Quat.Identity)),
            draft.PlaceFree("w", new Pose(new Vec3(-1, 0, 0), Quat.Identity)),
        };
        var gid = draft.FormGroup(ids);
        Assert.False(string.IsNullOrEmpty(gid));

        foreach (var id in ids)
        {
            var members = draft.GetGroupMembers(id);
            Assert.Equal(4, members.Count);
            foreach (var m in members)
                Assert.Equal(gid, m.SymmetryGroupId);
        }
    }

    [Fact]
    public void Removing_down_to_one_dissolves_the_group()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var a = draft.PlaceFree("w", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var b = draft.PlaceFree("w", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        var c = draft.PlaceFree("w", new Pose(new Vec3(0, 0, 1), Quat.Identity));
        var d = draft.PlaceFree("w", new Pose(new Vec3(0, 0, -1), Quat.Identity));
        draft.FormGroup(new[] { a, b, c, d });

        draft.Detach(d);
        Assert.Equal(3, draft.GetGroupMembers(a).Count);

        draft.Detach(c);
        Assert.Equal(2, draft.GetGroupMembers(a).Count);

        draft.Detach(b);
        var leftover = draft.GetGroupMembers(a);
        Assert.Single(leftover);
        Assert.Null(leftover[0].SymmetryGroupId);
    }

    [Fact]
    public void RemoveSymmetrySiblings_deletes_other_copies_not_the_clicked_part()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var wingL = draft.PlaceFree("wing", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var wingR = draft.PlaceFree("wing", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { wingL, wingR });

        var childL = draft.Attach(wingL, top, "tip", bottom);
        var childR = draft.Attach(wingR, top, "tip", bottom);

        draft.RemoveSymmetrySiblings(wingL);

        var ids = draft.Entries.Select(e => e.EntryId).ToHashSet();
        Assert.Contains(root, ids);
        Assert.Contains(wingL, ids);
        Assert.Contains(childL, ids);
        Assert.DoesNotContain(wingR, ids);
        Assert.DoesNotContain(childR, ids);
        Assert.Null(draft.GetGroupMembers(wingL)[0].SymmetryGroupId);
    }

    [Fact]
    public void Attach_onto_a_grouped_part_does_not_join_or_copy_the_group()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var wingL = draft.PlaceFree("wing", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var wingR = draft.PlaceFree("wing", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { wingL, wingR });
        draft.RadialCount = 1;

        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var child = draft.Attach(wingL, top, "tip", bottom);

        var childMembers = draft.GetGroupMembers(child);
        Assert.Single(childMembers);
        Assert.Equal(child, childMembers[0].EntryId);
        Assert.Null(childMembers[0].SymmetryGroupId);

        var wings = draft.GetGroupMembers(wingL);
        Assert.Equal(2, wings.Count);
        Assert.DoesNotContain(wings, m => m.EntryId == child);
        Assert.Equal(1, draft.RadialCount);
    }

    [Fact]
    public void Pickup_of_one_group_member_deletes_siblings_then_takes_only_that_subtree()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var wingL = draft.PlaceFree("wing", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var wingR = draft.PlaceFree("wing", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { wingL, wingR });
        var childL = draft.Attach(wingL, top, "tip", bottom);
        draft.Attach(wingR, top, "tip", bottom);

        draft.RemoveSymmetrySiblings(wingL);
        var subtree = draft.GetSubtree(wingL);
        var ids = subtree.Select(e => e.EntryId).ToList();
        var taken = draft.DetachTakingIds(ids);

        Assert.Equal(2, taken.Count);
        Assert.Contains(taken, e => e.EntryId == wingL);
        Assert.Contains(taken, e => e.EntryId == childL);

        Assert.Single(draft.Entries);
        Assert.Equal(root, draft.Entries[0].EntryId);
    }

    [Fact]
    public void DetachBranchBreakingSymmetry_takes_the_clicked_branch_and_deletes_other_copies()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var attach = Node("node_attach", 1, 0, 0, 1, 0, 0);

        var a = draft.AttachAt(root, attach, "ring", attach, new Pose(new Vec3(2, 0, 0), Quat.Identity));
        var b = draft.AttachAt(root, attach, "ring", attach, new Pose(new Vec3(-1, 1.7, 0), Quat.Identity));
        var c = draft.AttachAt(root, attach, "ring", attach, new Pose(new Vec3(-1, -1.7, 0), Quat.Identity));
        draft.FormGroup(new[] { a, b, c });

        var extra = draft.AttachAt(a, attach, "tip", attach, new Pose(new Vec3(3, 0, 0), Quat.Identity));

        var taken = draft.DetachBranchBreakingSymmetry(a);

        Assert.Equal(2, taken.Count);
        Assert.Equal(a, taken[0].EntryId);
        Assert.Contains(taken, e => e.EntryId == extra);

        var remaining = draft.Entries.Select(e => e.EntryId).ToHashSet();
        Assert.Contains(root, remaining);
        Assert.DoesNotContain(b, remaining);
        Assert.DoesNotContain(c, remaining);
        Assert.DoesNotContain(a, remaining);
        Assert.DoesNotContain(extra, remaining);
        Assert.Single(remaining);
    }

    [Fact]
    public void DetachBranchBreakingSymmetry_of_root_takes_tree_not_parked()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var tank = draft.Attach(root, top, "tank", bottom);
        var freeId = draft.PlaceFree("loose", new Pose(new Vec3(5, 0, 0), Quat.Identity));

        var taken = draft.DetachBranchBreakingSymmetry(root);

        Assert.Equal(2, taken.Count);
        Assert.Equal(root, taken[0].EntryId);
        Assert.Contains(taken, e => e.EntryId == tank);
        Assert.Single(draft.Entries);
        Assert.Equal(freeId, draft.Entries[0].EntryId);
    }

    [Fact]
    public void CycleCount_walks_1_2_3_4_6_8()
    {
        // Plan 561: Mirror cycles all the counts; Radial is 1x and 2x only and drops a larger count to 2x on a method switch.
        var draft = new EditorAssemblyDraft(EditorFacility.VAB);
        Assert.Equal(EditorSymmetryMethod.Mirror, draft.ToolMethod);
        Assert.Equal(1, draft.RadialCount);
        foreach (var n in new[] { 2, 3, 4, 6, 8, 1 })
        {
            draft.CycleCount();
            Assert.Equal(n, draft.RadialCount);
        }
        draft.RadialCount = 4;
        draft.ToolMethod = EditorSymmetryMethod.Radial;
        Assert.Equal(2, draft.RadialCount);
    }

    [Fact]
    public void ToggleMethod_onto_radial_clamps_a_count_above_2()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        draft.RadialCount = 3;
        Assert.Equal(EditorSymmetryMethod.Radial, draft.ToolMethod);
        Assert.Equal(2, draft.RadialCount); // set while on Radial: clamped
        draft.ToggleMethod();
        Assert.Equal(EditorSymmetryMethod.Mirror, draft.ToolMethod);
        draft.RadialCount = 3;
        Assert.Equal(3, draft.RadialCount);
        draft.ToggleMethod();
        Assert.Equal(EditorSymmetryMethod.Radial, draft.ToolMethod);
        Assert.Equal(2, draft.RadialCount);
    }

    [Fact]
    public void CycleCount_on_radial_only_toggles_1_and_2()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        Assert.Equal(EditorSymmetryMethod.Radial, draft.ToolMethod);
        Assert.Equal(1, draft.RadialCount);
        draft.CycleCount();
        Assert.Equal(2, draft.RadialCount);
        draft.CycleCount();
        Assert.Equal(1, draft.RadialCount);
        draft.CycleCount(reverse: true);
        Assert.Equal(2, draft.RadialCount);
    }

    [Fact]
    public void ToggleSurfaceSnap_flips_the_session_flag()
    {
        var draft = new EditorAssemblyDraft();
        Assert.True(draft.SurfaceSnap);
        draft.ToggleSurfaceSnap();
        Assert.False(draft.SurfaceSnap);
        draft.ToggleSurfaceSnap();
        Assert.True(draft.SurfaceSnap);
    }

    [Fact]
    public void HangarTool_defaults_to_place_and_takes_reroot()
    {
        var draft = new EditorAssemblyDraft();
        Assert.Equal(EditorHangarTool.Place, draft.HangarTool);
        draft.HangarTool = EditorHangarTool.Move;
        Assert.Equal(EditorHangarTool.Move, draft.HangarTool);
        draft.HangarTool = EditorHangarTool.ReRoot; // plan 393: the Re-root tool is real
        Assert.Equal(EditorHangarTool.ReRoot, draft.HangarTool);
    }

    [Fact]
    public void TryApplyLocalDelta_moves_subtree_and_keeps_links()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var tank = draft.Attach(root!, top, "tank", bottom);
        var engine = draft.Attach(tank, top, "engine", bottom);
        var tankPose = draft.Entries.Single(e => e.EntryId == tank).AssemblyPose;
        var enginePose = draft.Entries.Single(e => e.EntryId == engine).AssemblyPose;

        var ok = draft.TryApplyLocalDelta(tank, new Pose(new Vec3(0.2, 0, 0), Quat.Identity), clampTranslation: true);
        Assert.True(ok);

        var tankAfter = draft.Entries.Single(e => e.EntryId == tank);
        var engineAfter = draft.Entries.Single(e => e.EntryId == engine);
        Assert.Equal(root, tankAfter.ParentEntryId);
        Assert.Equal("node_stack_top", tankAfter.ParentNodeKey);
        Assert.Equal(tank, engineAfter.ParentEntryId);
        Assert.Equal(tankPose.Position.X + 0.2, tankAfter.AssemblyPose.Position.X, precision: 9);
        Assert.Equal(enginePose.Position.X + 0.2, engineAfter.AssemblyPose.Position.X, precision: 9);
    }

    [Fact]
    public void TryApplyLocalDelta_rejects_parked_but_allows_root()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var parked = draft.PlaceFree("loose", new Pose(new Vec3(4, 0, 0), Quat.Identity));
        var delta = new Pose(new Vec3(0.1, 0, 0), Quat.Identity);
        Assert.True(draft.TryApplyLocalDelta(root!, delta, clampTranslation: true));
        Assert.Equal(0.1, draft.Entries[0].AssemblyPose.Position.X, precision: 9);
        Assert.False(draft.TryApplyLocalDelta(parked, delta, clampTranslation: true));
    }

    /// <summary>
    /// Regression test for the Unity-side mirrored-move bug (docs/plans/017c-editor-offset-and-rotate.md):
    /// EditorOffsetGizmo/PlacementController's Unity-Transform-to-assembly-Pose conversion once
    /// applied an extra <c>Quat.ToUnityHandedness()</c> to the rotation, on top of
    /// <see cref="CraftAssembly.BodyToAssemblyPose"/>'s own conjugation. That decoupled the
    /// stored rotation from what the stored position meant — invisible for a single part (the
    /// mismatch cancels against its own inverse), but wrong the moment a symmetry-group broadcast
    /// composed one part's delta against a *different* part's stored rotation: the "mirrored"
    /// sibling followed the same world direction instead of the opposite one. Fixed by dropping
    /// the extra handedness step; this test builds a Mirror pair and a Move exactly the way the
    /// gizmo does (matching the current, corrected conversion) and asserts the sibling actually
    /// receded in the opposite world direction.
    /// </summary>
    [Fact]
    public void TryApplyLocalDelta_mirror_pair_world_axis_move_recedes_in_opposite_direction()
    {
        // Build a Mirror pair the way PlacementController.CollectUnityOrbitCopies does, in
        // Unity-native terms (Quat standing in for UnityEngine.Quaternion — same convention).
        var pivot = Vec3.Zero;
        var cylinder = new Vec3(0, 1, 0); // Unity "up" — the stack/cylinder axis
        var primaryUnityPos = new Vec3(0, 0, 3);
        var primaryUnityRot = Quat.FromAxisAngle(new Vec3(0.3, 1, 0.1).Normalized, 0.8);

        var q180 = Quat.FromAxisAngle(cylinder, System.Math.PI);
        var siblingUnityPos = q180.Rotate(primaryUnityPos - pivot) + pivot;
        var siblingUnityRot = q180 * primaryUnityRot;

        var aPose = UnityToAssembly(primaryUnityPos, primaryUnityRot);
        var bPose = UnityToAssembly(siblingUnityPos, siblingUnityRot);

        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var attach = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var a = draft.AttachAt(root!, attach, "engine", attach, aPose);
        var b = draft.AttachAt(root!, attach, "engine", attach, bPose);
        draft.FormGroup(new[] { a, b });

        // Drag along a fixed WORLD axis (EditorOffsetGizmo's Move handles are world-anchored,
        // not part-local — docs/plans/017c) by t=1.
        var worldAxis = new Vec3(0, 0, -1);
        var newUnityPos = primaryUnityPos + worldAxis * 1.0;
        var desired = UnityToAssembly(newUnityPos, primaryUnityRot);
        var local = aPose.Inverse.Compose(desired);

        Assert.True(draft.TryApplyLocalDelta(a, local, clampTranslation: false));

        var aAfterUnityPos = AssemblyToUnityPosition(draft.Entries.Single(e => e.EntryId == a).AssemblyPose);
        var bAfterUnityPos = AssemblyToUnityPosition(draft.Entries.Single(e => e.EntryId == b).AssemblyPose);

        var aDelta = aAfterUnityPos - primaryUnityPos;
        var bDelta = bAfterUnityPos - siblingUnityPos;

        Assert.Equal(0, aDelta.X, precision: 6);
        Assert.Equal(0, aDelta.Y, precision: 6);
        Assert.Equal(-1, aDelta.Z, precision: 6);

        // The mirrored sibling must recede in the OPPOSITE world direction, not follow.
        Assert.Equal(0, bDelta.X, precision: 6);
        Assert.Equal(0, bDelta.Y, precision: 6);
        Assert.Equal(1, bDelta.Z, precision: 6);
    }

    /// <summary>
    /// Matches the current (fixed) EditorOffsetGizmo/PlacementController conversion: no
    /// <c>Quat.ToUnityHandedness()</c> — see this test's own class doc comment above.
    /// </summary>
    private static Pose UnityToAssembly(Vec3 pos, Quat rot) =>
        CraftAssembly.BodyToAssemblyPose(new Pose(pos, rot));

    private static Vec3 AssemblyToUnityPosition(Pose assembly) =>
        CraftAssembly.AssemblyToBodyPose(assembly).Position;

    [Fact]
    public void TryApplyLocalDelta_2x_local_outward_both_recede_from_parent()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var attach = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var a = draft.AttachAt(root!, attach, "tank", attach, new Pose(new Vec3(2, 0, 0), Quat.Identity));
        var bRot = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI);
        var b = draft.AttachAt(root!, attach, "tank", attach, new Pose(new Vec3(-2, 0, 0), bRot));
        draft.FormGroup(new[] { a, b });

        Assert.True(draft.TryApplyLocalDelta(a, new Pose(new Vec3(0.5, 0, 0), Quat.Identity), clampTranslation: true));

        var aPos = draft.Entries.Single(e => e.EntryId == a).AssemblyPose.Position;
        var bPos = draft.Entries.Single(e => e.EntryId == b).AssemblyPose.Position;
        Assert.Equal(2.5, aPos.X, precision: 9);
        Assert.Equal(-2.5, bPos.X, precision: 9);
        Assert.Equal(root, draft.Entries.Single(e => e.EntryId == a).ParentEntryId);
        Assert.Equal(root, draft.Entries.Single(e => e.EntryId == b).ParentEntryId);
    }

    [Fact]
    public void TryApplyLocalDelta_each_copy_recedes_from_its_own_parent()
    {
        var draft = new EditorAssemblyDraft();
        var core = draft.PlaceRoot("core");
        var attach = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var pL = draft.AttachAt(core!, attach, "p", attach, new Pose(new Vec3(2, 0, 0), Quat.Identity));
        var pRRot = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI);
        var pR = draft.AttachAt(core!, attach, "p", attach, new Pose(new Vec3(-2, 0, 0), pRRot));
        var cL = draft.AttachAt(pL, attach, "c", attach, new Pose(new Vec3(3, 0, 0), Quat.Identity));
        var cR = draft.AttachAt(pR, attach, "c", attach, new Pose(new Vec3(-3, 0, 0), pRRot));
        draft.FormGroup(new[] { cL, cR });

        Assert.True(draft.TryApplyLocalDelta(cL, new Pose(new Vec3(0.4, 0, 0), Quat.Identity), clampTranslation: true));

        var left = draft.Entries.Single(e => e.EntryId == cL).AssemblyPose.Position;
        var right = draft.Entries.Single(e => e.EntryId == cR).AssemblyPose.Position;
        Assert.Equal(3.4, left.X, precision: 9);
        Assert.Equal(-3.4, right.X, precision: 9);
        Assert.Equal(pL, draft.Entries.Single(e => e.EntryId == cL).ParentEntryId);
        Assert.Equal(pR, draft.Entries.Single(e => e.EntryId == cR).ParentEntryId);
    }

    [Fact]
    public void TryApplyLocalDelta_clamps_translation_not_rotation()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var attach = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var child = draft.AttachAt(root!, attach, "tank", attach, new Pose(new Vec3(1, 0, 0), Quat.Identity));

        Assert.True(draft.TryApplyLocalDelta(
            child, new Pose(new Vec3(EditorAssemblyDraft.OffsetLimitMetres + 3, 0, 0), Quat.Identity),
            clampTranslation: true));
        var moved = draft.Entries.Single(e => e.EntryId == child);
        Assert.Equal(1 + EditorAssemblyDraft.OffsetLimitMetres, moved.AssemblyPose.Position.X, precision: 9);

        var spin = Quat.FromAxisAngle(Vec3.UnitY, 8.0);
        Assert.True(draft.TryApplyLocalDelta(child, new Pose(Vec3.Zero, spin), clampTranslation: false));
        var spun = draft.Entries.Single(e => e.EntryId == child);
        Assert.Equal(spin.W, spun.AssemblyPose.Rotation.W, precision: 6);
        Assert.Equal(root, spun.ParentEntryId);
    }

    // --- Staging (docs/plans/018-editor-staging.md) ---

    [Fact]
    public void New_entries_start_unstaged()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        Assert.Null(draft.Entries.Single(e => e.EntryId == root).Stage);
    }

    [Fact]
    public void AddStage_grows_count_and_produces_an_empty_row()
    {
        var draft = new EditorAssemblyDraft();
        Assert.Equal(0, draft.StageCount);

        var s0 = draft.AddStage();
        var s1 = draft.AddStage();

        Assert.Equal(0, s0);
        Assert.Equal(1, s1);
        Assert.Equal(2, draft.StageCount);

        var rows = draft.GetStages();
        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows[0].Index); // highest first
        Assert.Empty(rows[0].Members);
        Assert.Equal(0, rows[1].Index);
        Assert.Empty(rows[1].Members);
    }

    [Fact]
    public void AssignStage_moves_entry_out_of_unstaged_and_into_its_row()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        draft.AddStage();
        draft.AddStage();

        Assert.Contains(draft.GetUnstagedEntries(), e => e.EntryId == root);

        draft.AssignStage(root!, 1);

        Assert.DoesNotContain(draft.GetUnstagedEntries(), e => e.EntryId == root);
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == root).Stage);
        var row = draft.GetStages().Single(r => r.Index == 1);
        Assert.Contains(row.Members, e => e.EntryId == root);
    }

    [Fact]
    public void AssignStage_out_of_range_throws()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        draft.AddStage();

        Assert.Throws<ArgumentOutOfRangeException>(() => draft.AssignStage(root!, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.AssignStage(root!, -1));
    }

    [Fact]
    public void AssignStage_unknown_entry_throws()
    {
        var draft = new EditorAssemblyDraft();
        draft.AddStage();
        Assert.Throws<ArgumentException>(() => draft.AssignStage("missing", 0));
    }

    [Fact]
    public void ClearStage_returns_entry_to_unstaged()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        draft.AddStage();
        draft.AssignStage(root!, 0);

        draft.ClearStage(root!);

        Assert.Null(draft.Entries.Single(e => e.EntryId == root).Stage);
        Assert.Contains(draft.GetUnstagedEntries(), e => e.EntryId == root);
    }

    [Fact]
    public void AssignStage_moves_the_whole_symmetry_group()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var a = draft.PlaceFree("w", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var b = draft.PlaceFree("w", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { a, b });
        draft.AddStage();

        draft.AssignStage(a, 0);

        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == a).Stage);
        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == b).Stage);
        var row = draft.GetStages().Single(r => r.Index == 0);
        Assert.Equal(2, row.Members.Count);
    }

    [Fact]
    public void ClearStage_clears_the_whole_symmetry_group()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var a = draft.PlaceFree("w", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var b = draft.PlaceFree("w", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { a, b });
        draft.AddStage();
        draft.AssignStage(a, 0);

        draft.ClearStage(b);

        Assert.Null(draft.Entries.Single(e => e.EntryId == a).Stage);
        Assert.Null(draft.Entries.Single(e => e.EntryId == b).Stage);
    }

    [Fact]
    public void RemoveStage_middle_shifts_higher_stages_down_and_merges_into_the_gap()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var mid = draft.Attach(root!, top, "tank", bottom);
        var upper = draft.Attach(mid, top, "engine", bottom);

        draft.AddStage(); // 0
        draft.AddStage(); // 1
        draft.AddStage(); // 2
        draft.AssignStage(root!, 0);
        draft.AssignStage(mid, 1);
        draft.AssignStage(upper, 2);

        draft.RemoveStage(1);

        Assert.Equal(2, draft.StageCount);
        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == root).Stage);
        // mid merges down into the stage below the removed one (0), same as root.
        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == mid).Stage);
        // upper shifts down by one to close the gap.
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == upper).Stage);
    }

    [Fact]
    public void RemoveStage_zero_unstages_its_members_instead_of_going_negative()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var upper = draft.Attach(root!, top, "tank", bottom);

        draft.AddStage(); // 0
        draft.AddStage(); // 1
        draft.AssignStage(root!, 0);
        draft.AssignStage(upper, 1);

        draft.RemoveStage(0);

        Assert.Equal(1, draft.StageCount);
        Assert.Null(draft.Entries.Single(e => e.EntryId == root).Stage);
        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == upper).Stage);
    }

    [Fact]
    public void RemoveStage_out_of_range_throws()
    {
        var draft = new EditorAssemblyDraft();
        draft.AddStage();
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.RemoveStage(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.RemoveStage(-1));
    }

    private static EditorAssemblyDraft FourStageDraft(out string a, out string b, out string c, out string d)
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        a = root!;
        b = draft.Attach(a, top, "p1", bottom);
        c = draft.Attach(b, top, "p2", bottom);
        d = draft.Attach(c, top, "p3", bottom);
        for (var i = 0; i < 4; i++)
            draft.AddStage();
        draft.AssignStage(a, 0);
        draft.AssignStage(b, 1);
        draft.AssignStage(c, 2);
        draft.AssignStage(d, 3);
        return draft;
    }

    [Fact]
    public void MoveStage_downward_shifts_intermediate_stages_up_to_close_the_gap()
    {
        // Stages 0,1,2,3 hold a,b,c,d respectively. Move stage 3 -> 1: d ends up at 1,
        // and whatever was at 1..2 (b,c) shifts up by one to 2..3.
        var draft = FourStageDraft(out var a, out var b, out var c, out var d);

        draft.MoveStage(3, 1);

        Assert.Equal(4, draft.StageCount);
        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == a).Stage);
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == d).Stage);
        Assert.Equal(2, draft.Entries.Single(e => e.EntryId == b).Stage);
        Assert.Equal(3, draft.Entries.Single(e => e.EntryId == c).Stage);
    }

    [Fact]
    public void MoveStage_upward_shifts_intermediate_stages_down_to_close_the_gap()
    {
        // Move stage 0 -> 2: a ends up at 2, and whatever was at 1..2 (b,c) shifts down to 0..1.
        var draft = FourStageDraft(out var a, out var b, out var c, out var d);

        draft.MoveStage(0, 2);

        Assert.Equal(4, draft.StageCount);
        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == b).Stage);
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == c).Stage);
        Assert.Equal(2, draft.Entries.Single(e => e.EntryId == a).Stage);
        Assert.Equal(3, draft.Entries.Single(e => e.EntryId == d).Stage);
    }

    [Fact]
    public void MoveStage_same_index_is_a_no_op()
    {
        var draft = FourStageDraft(out var a, out var b, out var c, out var d);

        draft.MoveStage(2, 2);

        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == a).Stage);
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == b).Stage);
        Assert.Equal(2, draft.Entries.Single(e => e.EntryId == c).Stage);
        Assert.Equal(3, draft.Entries.Single(e => e.EntryId == d).Stage);
    }

    [Fact]
    public void MoveStage_moves_the_whole_symmetry_group_together()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var a = draft.PlaceFree("w", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var b = draft.PlaceFree("w", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { a, b });
        draft.AddStage();
        draft.AddStage();
        draft.AssignStage(a, 0);

        draft.MoveStage(0, 1);

        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == a).Stage);
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == b).Stage);
    }

    [Fact]
    public void MoveStage_out_of_range_throws()
    {
        var draft = new EditorAssemblyDraft();
        draft.AddStage();
        draft.AddStage();
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.MoveStage(2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.MoveStage(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.MoveStage(-1, 0));
    }

    [Fact]
    public void InsertStageAtBottom_shifts_existing_stages_up_and_returns_zero()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var upper = draft.Attach(root!, top, "engine", bottom);
        draft.AddStage();
        draft.AssignStage(root!, 0);
        draft.AssignStage(upper, 0);

        var newIndex = draft.InsertStageAtBottom();

        Assert.Equal(0, newIndex);
        Assert.Equal(2, draft.StageCount);
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == root).Stage);
        Assert.Equal(1, draft.Entries.Single(e => e.EntryId == upper).Stage);
        Assert.Empty(draft.GetStages().Single(r => r.Index == 0).Members);

        // On an empty draft there are no entries to shift; the new stage is still index 0.
        var empty = new EditorAssemblyDraft();
        Assert.Equal(0, empty.InsertStageAtBottom());
        Assert.Equal(1, empty.StageCount);
    }

    /// <summary>root(pod) - tank1 - decoupler - tank2 - engine, only engine and decoupler staged.</summary>
    private static EditorAssemblyDraft PodTankDecouplerTankEngine(
        out string pod, out string tank1, out string decoupler, out string tank2, out string engine)
    {
        var draft = new EditorAssemblyDraft();
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        pod = draft.PlaceRoot("pod")!;
        tank1 = draft.Attach(pod, top, "tank1", bottom);
        decoupler = draft.Attach(tank1, top, "decoupler", bottom);
        tank2 = draft.Attach(decoupler, top, "tank2", bottom);
        engine = draft.Attach(tank2, top, "engine", bottom);
        draft.AddStage(); // 0
        draft.AddStage(); // 1
        draft.AssignStage(decoupler, 0);
        draft.AssignStage(engine, 1);
        return draft;
    }

    [Fact]
    public void GetPassiveAncestorChain_stops_at_the_next_staged_entry()
    {
        var draft = PodTankDecouplerTankEngine(out _, out _, out var decoupler, out var tank2, out var engine);

        var chain = draft.GetPassiveAncestorChain(engine);

        Assert.Equal(2, chain.Count);
        Assert.Equal(engine, chain[0].EntryId);
        Assert.Equal(tank2, chain[1].EntryId);
        Assert.DoesNotContain(chain, e => e.EntryId == decoupler);
    }

    [Fact]
    public void GetPassiveAncestorChain_reaches_the_root_when_nothing_staged_is_in_the_way()
    {
        var draft = PodTankDecouplerTankEngine(out var pod, out var tank1, out var decoupler, out _, out _);

        var chain = draft.GetPassiveAncestorChain(decoupler);

        Assert.Equal(3, chain.Count);
        Assert.Equal(decoupler, chain[0].EntryId);
        Assert.Contains(chain, e => e.EntryId == tank1);
        Assert.Contains(chain, e => e.EntryId == pod);
    }

    [Fact]
    public void GetPassiveAncestorChain_unknown_entry_is_empty()
    {
        var draft = new EditorAssemblyDraft();
        Assert.Empty(draft.GetPassiveAncestorChain("missing"));
    }

    [Fact]
    public void GetStageHighlightSet_unions_passive_ancestors_of_every_member()
    {
        var draft = PodTankDecouplerTankEngine(out var pod, out var tank1, out var decoupler, out var tank2, out var engine);

        var engineStage = draft.GetStageHighlightSet(1);
        Assert.Equal(2, engineStage.Count);
        Assert.Contains(engineStage, e => e.EntryId == engine);
        Assert.Contains(engineStage, e => e.EntryId == tank2);

        var decouplerStage = draft.GetStageHighlightSet(0);
        Assert.Equal(3, decouplerStage.Count);
        Assert.Contains(decouplerStage, e => e.EntryId == decoupler);
        Assert.Contains(decouplerStage, e => e.EntryId == tank1);
        Assert.Contains(decouplerStage, e => e.EntryId == pod);
    }

    [Fact]
    public void GetStageHighlightSet_dedupes_shared_ancestor_between_paired_members()
    {
        var draft = new EditorAssemblyDraft();
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var pod = draft.PlaceRoot("pod")!;
        var tank = draft.Attach(pod, top, "tank", bottom);
        var decoupler = draft.Attach(tank, top, "decoupler", bottom);
        var engine = draft.Attach(decoupler, top, "engine", bottom);
        draft.AddStage();
        draft.AssignStage(decoupler, 0);
        draft.AssignStage(engine, 0); // paired, same stage

        var set = draft.GetStageHighlightSet(0);

        // decoupler + engine + tank (shared ancestor of decoupler, reached only once) + pod.
        Assert.Equal(4, set.Count);
        Assert.Equal(1, set.Count(e => e.EntryId == tank));
    }

    [Fact]
    public void GetStageHighlightSet_out_of_range_throws()
    {
        var draft = new EditorAssemblyDraft();
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.GetStageHighlightSet(0));
    }

    [Fact]
    public void Stage_survives_detach_and_restore_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("core");
        var top = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottom = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var tankId = draft.Attach(root!, top, "tank", bottom);
        draft.AddStage();
        draft.AssignStage(tankId, 0);

        var taken = draft.DetachTaking(tankId);
        Assert.Equal(0, taken.Single(e => e.EntryId == tankId).Stage);

        draft.RestoreEntries(taken);
        Assert.Equal(0, draft.Entries.Single(e => e.EntryId == tankId).Stage);
    }

    [Fact]
    public void Clear_resets_stage_count()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        draft.AddStage();
        draft.AddStage();

        draft.Clear();

        Assert.Equal(0, draft.StageCount);
        Assert.Empty(draft.GetStages());
    }

    [Fact]
    public void FormGroup_with_radial_method_records_symmetry_method()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var id1 = draft.PlaceFree("wing", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var id2 = draft.PlaceFree("wing", new Pose(new Vec3(-1, 0, 0), Quat.Identity));

        var groupId = draft.FormGroup(new[] { id1, id2 }, EditorSymmetryMethod.Mirror);

        Assert.True(draft.TryGetGroupSymmetryMethod(groupId, out var method));
        Assert.Equal(EditorSymmetryMethod.Mirror, method);
    }

    [Fact]
    public void FormGroup_defaults_to_tool_method_when_method_not_specified()
    {
        var draft = new EditorAssemblyDraft();
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        draft.PlaceRoot("core");
        var id1 = draft.PlaceFree("wing", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var id2 = draft.PlaceFree("wing", new Pose(new Vec3(-1, 0, 0), Quat.Identity));

        var groupId = draft.FormGroup(new[] { id1, id2 });

        Assert.True(draft.TryGetGroupSymmetryMethod(groupId, out var method));
        Assert.Equal(EditorSymmetryMethod.Mirror, method);
    }

    [Fact]
    public void TryGetGroupSymmetryMethod_returns_false_for_unknown_group()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");

        var result = draft.TryGetGroupSymmetryMethod("unknown-group", out _);

        Assert.False(result);
    }

    [Fact]
    public void DissolveSmallGroup_removes_orphaned_symmetry_method()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var a = draft.PlaceFree("wing", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var b = draft.PlaceFree("wing", new Pose(new Vec3(-1, 0, 0), Quat.Identity));

        var groupId = draft.FormGroup(new[] { a, b }, EditorSymmetryMethod.Radial);
        Assert.True(draft.TryGetGroupSymmetryMethod(groupId, out _));

        // Detach one member to drop group below 2
        draft.Detach(b);

        // Group should be dissolved and method removed
        Assert.False(draft.TryGetGroupSymmetryMethod(groupId, out _));
    }

    [Fact]
    public void Clear_clears_group_symmetry_methods()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("core");
        var id1 = draft.PlaceFree("wing", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var id2 = draft.PlaceFree("wing", new Pose(new Vec3(-1, 0, 0), Quat.Identity));

        var groupId = draft.FormGroup(new[] { id1, id2 }, EditorSymmetryMethod.Mirror);
        Assert.True(draft.TryGetGroupSymmetryMethod(groupId, out _));

        draft.Clear();

        Assert.False(draft.TryGetGroupSymmetryMethod(groupId, out _));
        Assert.Empty(draft.Entries);
    }

    // 038c: Facility-specific symmetry defaults

    [Fact]
    public void VAB_defaults_to_Mirror_and_reset_restores_Mirror_symmetry()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.VAB);
        Assert.Equal(EditorSymmetryMethod.Mirror, draft.ToolMethod);
        draft.PlaceRoot("core");
        draft.ToolMethod = EditorSymmetryMethod.Radial;
        Assert.Equal(EditorSymmetryMethod.Radial, draft.ToolMethod);

        draft.Clear();

        Assert.Equal(EditorSymmetryMethod.Mirror, draft.ToolMethod);
    }

    [Fact]
    public void SPH_defaults_to_Radial_and_reset_restores_Radial_symmetry()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        Assert.Equal(EditorSymmetryMethod.Radial, draft.ToolMethod);
        draft.PlaceRoot("core");
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        Assert.Equal(EditorSymmetryMethod.Mirror, draft.ToolMethod);

        draft.Clear();

        Assert.Equal(EditorSymmetryMethod.Radial, draft.ToolMethod);
    }
}
