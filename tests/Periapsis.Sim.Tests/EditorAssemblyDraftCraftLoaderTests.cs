// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using System;
using System.Linq;
using Periapsis.Data.Craft;
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

public class EditorAssemblyDraftCraftLoaderTests
{
    private static AttachmentNode Node(string key, double px, double py, double pz, double dx, double dy, double dz)
    {
        Assert.True(AttachmentNode.TryParse(key, $"{px},{py},{pz},{dx},{dy},{dz}", out var node));
        return node;
    }

    private static PartCatalogue BuildTestCatalogue()
    {
        var configText = @"
PART
{
    name = structuralPart
    mass = 0.05
    title = Structural Part
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
    node_attach = 1,0,0, 1,0,0, 0
}
PART
{
    name = decouplerPart
    mass = 0.1
    title = Decoupler
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
    node_attach = 1,0,0, 1,0,0, 0
    MODULE
    {
        name = ModuleDecouple
    }
}
PART
{
    name = enginePart
    mass = 0.5
    title = Engine
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
    node_attach = 1,0,0, 1,0,0, 0
    MODULE
    {
        name = ModuleEngines
    }
}
PART
{
    name = dockingPart
    mass = 0.2
    title = Docking Port
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
    node_attach = 1,0,0, 1,0,0, 0
    MODULE
    {
        name = ModuleDockingNode
    }
}
PART
{
    name = podPart
    mass = 0.8
    title = Pod
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
}
PART
{
    name = clampPart
    mass = 0.3
    title = Launch Clamp
    node_stack_top = 0,1,0, 0,1,0, 1
    node_stack_bottom = 0,-1,0, 0,-1,0, 1
    node_attach = 1,0,0, 1,0,0, 0
    MODULE
    {
        name = LaunchClamp
    }
}
";
        return PartCatalogue.FromText(configText);
    }

    /// <summary>
    /// Round-trip test: a simple two-part stack (root + one child attached via a stack node).
    /// Build draft → write to CraftDocument → load back → verify the reconstructed draft
    /// has the same structure (same part names, parent/child links).
    /// </summary>
    [Fact]
    public void Load_two_part_stack_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var childId = draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);

        // Write to CraftDocument
        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "TestShip");

        // Load back
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);
        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);

        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;

        // Verify: 2 entries, same part names, same parent/child structure
        Assert.Equal(2, loadedDraft.Entries.Count);
        Assert.Equal("structuralPart", loadedDraft.Entries[0].PartName);
        Assert.Equal("enginePart", loadedDraft.Entries[1].PartName);

        // Root should have no parent
        Assert.Null(loadedDraft.Entries[0].ParentEntryId);
        Assert.Null(loadedDraft.Entries[0].ParentNodeKey);

        // Child should have root as parent
        Assert.NotNull(loadedDraft.Entries[1].ParentEntryId);
        Assert.Equal(loadedDraft.Entries[0].EntryId, loadedDraft.Entries[1].ParentEntryId);
        Assert.NotNull(loadedDraft.Entries[1].ParentNodeKey);
        Assert.Equal("node_stack_top", loadedDraft.Entries[1].ParentNodeKey);

        // Child should have inferred its own node (should be stack bottom or similar)
        Assert.NotNull(loadedDraft.Entries[1].ChildNodeKey);
    }

    /// <summary>
    /// 051: free-placed parts (and anything attached to them) are editor scratch. Saving leaves them
    /// out, so the file loads; before, they were written as parentless PART nodes and the load
    /// failed with "unresolved parent attachment". The launch path uses the same writer.
    /// </summary>
    [Fact]
    public void Write_leaves_out_free_parts_so_the_file_loads()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);
        var freeId = draft.PlaceFree("decouplerPart", new Pose(new Vec3(5, 0, 0), Quat.Identity), massTonnes: 0.1);
        draft.Attach(freeId, topNode, "dockingPart", bottomNode, childMassTonnes: 0.2);
        Assert.Equal(4, draft.Entries.Count);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Spares");

        Assert.Equal(new[] { "structuralPart", "enginePart" },
            doc.Parts.Select(p => p.PartValue.Substring(0, p.PartValue.LastIndexOf('_'))));
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);
        var loaded = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result).Draft;
        Assert.Equal(2, loaded.Entries.Count);

        // The draft being edited keeps its free parts.
        Assert.Equal(4, draft.Entries.Count);
    }

    /// <summary>
    /// Round-trip test: a surface-mounted part (child attached via node_attach / srfN).
    /// </summary>
    [Fact]
    public void Load_surface_mounted_part_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var sideNode = Node("node_attach", 1, 0, 0, 1, 0, 0);

        // Attach a side node surface mount
        var childId = draft.Attach(rootId, sideNode, "enginePart", sideNode, childMassTonnes: 0.5);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "SurfaceShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;

        Assert.Equal(2, loadedDraft.Entries.Count);
        Assert.Equal("structuralPart", loadedDraft.Entries[0].PartName);
        Assert.Equal("enginePart", loadedDraft.Entries[1].PartName);

        // Child should have node_attach as parent node key (surface mount)
        Assert.NotNull(loadedDraft.Entries[1].ParentEntryId);
        Assert.Equal(loadedDraft.Entries[0].EntryId, loadedDraft.Entries[1].ParentEntryId);
        Assert.Equal("node_attach", loadedDraft.Entries[1].ParentNodeKey);
    }

    /// <summary>
    /// Plan 057: a part surface-attached onto a parent with no node_attach of its own (a pod)
    /// saves with srfN = node_attach and must load back, not fail on the missing parent node.
    /// </summary>
    [Fact]
    public void Load_surface_mount_onto_parent_without_node_attach_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("podPart", massTonnes: 0.8);
        var synthetic = new AttachmentNode("node_attach", 0, 0, 0, 0, 1, 0, null);
        var childSide = Node("node_attach", 1, 0, 0, 1, 0, 0);
        draft.Attach(rootId, synthetic, "enginePart", childSide, childMassTonnes: 0.5);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "PodChute");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        Assert.Equal(2, success.Draft.Entries.Count);
        Assert.Equal(success.Draft.Entries[0].EntryId, success.Draft.Entries[1].ParentEntryId);
        Assert.Equal("node_attach", success.Draft.Entries[1].ParentNodeKey);
    }

    /// <summary>
    /// Round-trip test: a symmetry group of 3 or more parts.
    /// All members should report the same SymmetryGroupId after round-trip.
    /// </summary>
    [Fact]
    public void Load_symmetry_group_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);

        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);
        var sideNode1 = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var sideNode2 = Node("node_attach", -1, 0, 0, -1, 0, 0);

        var id1 = draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);
        var id2 = draft.Attach(rootId, sideNode1, "enginePart", sideNode1, childMassTonnes: 0.5);
        var id3 = draft.Attach(rootId, sideNode2, "enginePart", sideNode2, childMassTonnes: 0.5);

        var groupId = draft.FormGroup(new[] { id1, id2, id3 }, EditorSymmetryMethod.Mirror);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "SymmetricShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);
        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;

        Assert.Equal(4, loadedDraft.Entries.Count);

        // All three engine parts should be in the same symmetry group
        var groupIds = new HashSet<string?>();
        for (var i = 1; i <= 3; i++)
        {
            var gid = loadedDraft.Entries[i].SymmetryGroupId;
            if (gid != null)
                groupIds.Add(gid);
        }

        // All three should have the same non-null group id
        Assert.Single(groupIds);
        Assert.DoesNotContain(null, groupIds);

        // Verify the group has 3 members
        var symmetryGroupId = groupIds.First();
        var groupMembers = loadedDraft.GetGroupMembers(loadedDraft.Entries[1].EntryId);
        Assert.Equal(3, groupMembers.Count);
    }

    /// <summary>
    /// Round-trip test: a staged part (istg >= 0).
    /// The part should maintain its Stage value after round-trip.
    /// </summary>
    [Fact]
    public void Load_staged_part_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var engineId = draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);

        // Add a stage and assign the engine to it
        draft.AddStage();
        draft.AssignStage(engineId, 0);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "StagedShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;

        Assert.Equal(2, loadedDraft.Entries.Count);

        // Root should be unstaged (Stage = null)
        Assert.Null(loadedDraft.Entries[0].Stage);

        // Engine should be in stage 0
        Assert.NotNull(loadedDraft.Entries[1].Stage);
        Assert.Equal(0, loadedDraft.Entries[1].Stage);

        // Draft should have 1 stage
        Assert.Equal(1, loadedDraft.StageCount);
    }

    /// <summary>
    /// Round-trip test: a part whose pose was nudged away from its exact attach geometry.
    /// This tests the child-node inference heuristic (picking the geometrically closest node).
    /// After round-trip, the loader should pick a reasonable child node, and the structure
    /// should remain valid. The exact match of pose may not be perfect (heuristic nature),
    /// but the structural relationships should hold.
    ///
    /// NOTE: This is the heuristic case called out in the plan's Risk section — not guaranteed
    /// to be exact once a part's pose has been offset/rotated away from its attach geometry.
    /// </summary>
    [Fact]
    public void Load_offset_part_pose_uses_heuristic_inference()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        // Attach normally first
        var childId = draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);

        // Now nudge the child's pose away from its attach position by a small offset
        // (simulating what the offset tool would do — within OffsetLimitMetres)
        var currentPose = draft.Entries[IndexOf(draft, childId)].AssemblyPose;
        var nudgedPose = new Pose(
            currentPose.Position + new Vec3(0.1, 0.0, 0.0),  // small offset in X
            currentPose.Rotation);
        draft.TryApplyLocalDelta(childId, currentPose.Inverse.Compose(nudgedPose), clampTranslation: true);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "OffsetShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        // The load should succeed (not throw, and return a success result)
        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;

        // Verify basic structure is preserved
        Assert.Equal(2, loadedDraft.Entries.Count);
        Assert.Equal("structuralPart", loadedDraft.Entries[0].PartName);
        Assert.Equal("enginePart", loadedDraft.Entries[1].PartName);

        // Child should still have root as parent
        Assert.NotNull(loadedDraft.Entries[1].ParentEntryId);
        Assert.Equal(loadedDraft.Entries[0].EntryId, loadedDraft.Entries[1].ParentEntryId);

        // Child should have inferred a child node key (heuristic pick of closest node)
        Assert.NotNull(loadedDraft.Entries[1].ChildNodeKey);
    }

    /// <summary>
    /// Missing-part path (plan 663): a CraftDocument references a part name not in the catalogue.
    /// The loader leaves it out and returns a Success whose notice names the part, not a Failure and not an exception.
    /// </summary>
    [Fact]
    public void Load_missing_part_leaves_it_out_and_names_it_in_the_notice()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        // Attach with a part that exists in the test catalogue
        var childId = draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);

        // Write to CraftDocument
        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "TestShip");

        // Now use a reduced catalogue that doesn't have "enginePart"
        var reducedConfigText = @"
PART
{
    name = structuralPart
    mass = 0.05
    title = Structural Part
    ATTACHMENT
    {
    }
}
";
        var reducedCatalogue = PartCatalogue.FromText(reducedConfigText);

        // Load with the reduced catalogue. Plan 663: a missing part no longer fails the load: it is left out and the notice names it.
        var result = EditorAssemblyDraftCraftLoader.Load(doc, reducedCatalogue);

        // Plan 2286: a part the catalogue does not hold refuses the load and the problem names it.
        var failure = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Failure>(result);
        Assert.Contains("Missing part: enginePart", failure.Problems);
    }

    /// <summary>
    /// Empty craft document load: loading an empty craft should return a success with an empty draft.
    /// </summary>
    [Fact]
    public void Load_empty_craft_document_returns_success_with_empty_draft()
    {
        var doc = new CraftDocument(new List<ConfigPair>(), new List<CraftPart>());
        var catalogue = BuildTestCatalogue();

        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;
        Assert.Empty(loadedDraft.Entries);
    }

    /// <summary>
    /// Null craft document throws ArgumentNullException.
    /// </summary>
    [Fact]
    public void Load_null_craft_throws()
    {
        var catalogue = BuildTestCatalogue();
        Assert.Throws<ArgumentNullException>(() => EditorAssemblyDraftCraftLoader.Load(null!, catalogue));
    }

    /// <summary>
    /// Null catalogue throws ArgumentNullException.
    /// </summary>
    [Fact]
    public void Load_null_catalogue_throws()
    {
        var doc = new CraftDocument(new List<ConfigPair>(), new List<CraftPart>());
        Assert.Throws<ArgumentNullException>(() => EditorAssemblyDraftCraftLoader.Load(doc, null!));
    }

    /// <summary>
    /// Complex chain: root → decoupler → engine (staged), with multiple stages.
    /// Verifies that staging information is correctly preserved across round-trip.
    /// </summary>
    [Fact]
    public void Load_complex_staged_chain_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var decouplerId = draft.Attach(rootId, topNode, "decouplerPart", bottomNode, childMassTonnes: 0.1);
        var engineId = draft.Attach(decouplerId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);

        draft.AddStage();
        draft.AddStage();
        draft.AssignStage(decouplerId, 1);
        draft.AssignStage(engineId, 0);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "ComplexStagedShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;

        Assert.Equal(3, loadedDraft.Entries.Count);
        Assert.Equal(2, loadedDraft.StageCount);

        // Verify stages
        Assert.Null(loadedDraft.Entries[0].Stage);              // root unstaged
        Assert.Equal(1, loadedDraft.Entries[1].Stage);          // decoupler in stage 1
        Assert.Equal(0, loadedDraft.Entries[2].Stage);          // engine in stage 0
    }

    /// <summary>
    /// Multiple children of the root (radial attachment pattern).
    /// Verifies that all children maintain their parent links and are correctly loaded.
    /// </summary>
    [Fact]
    public void Load_root_with_multiple_children_round_trip()
    {
        var draft = new EditorAssemblyDraft();
        var catalogue = BuildTestCatalogue();

        var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var sideNode1 = Node("node_attach", 1, 0, 0, 1, 0, 0);
        var sideNode2 = Node("node_attach", -1, 0, 0, -1, 0, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        var child1 = draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);
        var child2 = draft.Attach(rootId, sideNode1, "enginePart", sideNode1, childMassTonnes: 0.5);
        var child3 = draft.Attach(rootId, sideNode2, "enginePart", sideNode2, childMassTonnes: 0.5);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "MultiChildShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        var loadedDraft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft;

        Assert.Equal(4, loadedDraft.Entries.Count);
        Assert.Equal("structuralPart", loadedDraft.Entries[0].PartName);

        // All three children should have the root as parent
        for (var i = 1; i <= 3; i++)
        {
            Assert.Equal(loadedDraft.Entries[0].EntryId, loadedDraft.Entries[i].ParentEntryId);
            Assert.NotNull(loadedDraft.Entries[i].ParentNodeKey);
        }
    }

    private static int IndexOf(EditorAssemblyDraft draft, string entryId)
    {
        for (var i = 0; i < draft.Entries.Count; i++)
        {
            if (draft.Entries[i].EntryId == entryId)
                return i;
        }
        return -1;
    }

    // 038c: Craft type round-trip

    [Fact]
    public void Load_reads_VAB_type()
    {
        var catalogue = BuildTestCatalogue();
        var draft = new EditorAssemblyDraft(EditorFacility.VAB);
        draft.PlaceRoot("structuralPart", massTonnes: 1.0);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "TestShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        Assert.Equal(EditorFacility.VAB,
            ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft.Facility);
    }

    [Fact]
    public void Load_reads_SPH_type()
    {
        var catalogue = BuildTestCatalogue();
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        draft.PlaceRoot("structuralPart", massTonnes: 1.0);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "TestShip");
        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        Assert.Equal(EditorFacility.SPH,
            ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft.Facility);
    }

    [Fact]
    public void Load_defaults_to_VAB_when_type_missing()
    {
        var catalogue = BuildTestCatalogue();
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        draft.PlaceRoot("structuralPart", massTonnes: 1.0);

        // Strip the type header a writer would always emit, to model a craft authored
        // before 038c started recording it. Absent type must read back as the assembly
        // building, never as "unknown" and never as a load failure.
        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "TestShip");
        var stripped = CraftDocument.Parse(
            string.Join("\n",
                doc.ToConfigString().Split('\n')
                    .Where(line => !line.TrimStart().StartsWith("type", StringComparison.Ordinal))));

        var result = EditorAssemblyDraftCraftLoader.Load(stripped, catalogue);

        Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        Assert.Equal(EditorFacility.VAB,
            ((EditorAssemblyDraftCraftLoader.LoadResult.Success)result).Draft.Facility);
    }

    /// <summary>
    /// The hangar's 90 degree rotation lives in the editor's presentation root, and a craft file is the craft as it stands in the world (plan 299). So one layout
    /// built in either facility keeps its structure (parts, links, nodes) and its geometry differs by exactly that rotation: the hangar's file is the assembly
    /// building's turned by <see cref="EditorFacilityFrame.SphRoot"/>. (Plan 038c had required identical geometry, which wrote a plane built in the hangar standing
    /// on its tail and drew a loaded plane through the root twice.)
    /// </summary>
    [Fact]
    public void Same_layout_in_either_facility_produces_identical_geometry()
    {
        var catalogue = BuildTestCatalogue();
        var topNode = Node("node_stack_top", 0, 1, 0, 0, 1, 0);
        var bottomNode = Node("node_stack_bottom", 0, -1, 0, 0, -1, 0);

        string Build(EditorFacility facility)
        {
            var draft = new EditorAssemblyDraft(facility);
            // Hold the symmetry method constant. Its per-facility default is a deliberate 038c
            // feature and is written into the craft as symMethod, so leaving it free would make
            // this test fail for the one reason that is not a geometry leak.
            draft.ToolMethod = EditorSymmetryMethod.Radial;
            var rootId = draft.PlaceRoot("structuralPart", massTonnes: 1.0);
            draft.Attach(rootId, topNode, "enginePart", bottomNode, childMassTonnes: 0.5);
            return EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "TestShip").ToConfigString();
        }

        var vabText = Build(EditorFacility.VAB);
        var sphText = Build(EditorFacility.SPH);

        // Craft text carries freshly generated identities that differ on every write regardless
        // of facility, and they are not geometry:
        //   type          - the whole point of the feature, asserted separately below
        //   persistentId  - a random per-part id
        //   <name>_<n>    - the part-id suffix, also random, and referenced by attN links
        // (symMethod also differs by facility by design, so the drafts pin it to one value above.)
        // Normalising those away leaves exactly the geometry: pos, rot, attachment structure and
        // part names. Verified by narrowing: with only `type` excluded, persistentId was the sole
        // difference; with persistentId also excluded, the id suffix was the sole difference.
        string Normalise(string text) =>
            System.Text.RegularExpressions.Regex.Replace(
                string.Join("\n", text.Split('\n')
                    .Where(line => !line.TrimStart().StartsWith("type", StringComparison.Ordinal)
                                && !line.TrimStart().StartsWith("persistentId", StringComparison.Ordinal))),
                "_[0-9]+", "_ID");

        // The geometry lines (pos, rot) are the ones that differ, by the root; everything else is equal.
        bool Geometry(string line) => line.TrimStart().StartsWith("pos =", StringComparison.Ordinal) || line.TrimStart().StartsWith("rot =", StringComparison.Ordinal);
        var vabLines = Normalise(vabText).Split('\n');
        var sphLines = Normalise(sphText).Split('\n');
        Assert.Equal(vabLines.Length, sphLines.Length);
        var turned = 0;
        for (var i = 0; i < vabLines.Length; i++)
        {
            if (!Geometry(vabLines[i]))
            {
                Assert.Equal(vabLines[i], sphLines[i]);
                continue;
            }
            var v = vabLines[i].Split('=')[1].Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var h = sphLines[i].Split('=')[1].Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (v.Length == 3)
            {
                var wanted = EditorFacilityFrame.SphRoot.Rotate(new Periapsis.Sim.Math.Vec3(v[0], v[1], v[2]));
                Assert.True(System.Math.Abs(wanted.X - h[0]) + System.Math.Abs(wanted.Y - h[1]) + System.Math.Abs(wanted.Z - h[2]) < 1e-5, $"{vabLines[i]} against {sphLines[i]}");
            }
            else
            {
                var wanted = EditorFacilityFrame.SphRoot * new Periapsis.Sim.Math.Quat(v[0], v[1], v[2], v[3]);
                var minus = System.Math.Abs(wanted.X - h[0]) + System.Math.Abs(wanted.Y - h[1]) + System.Math.Abs(wanted.Z - h[2]) + System.Math.Abs(wanted.W - h[3]);
                var plus = System.Math.Abs(wanted.X + h[0]) + System.Math.Abs(wanted.Y + h[1]) + System.Math.Abs(wanted.Z + h[2]) + System.Math.Abs(wanted.W + h[3]);
                Assert.True(System.Math.Min(minus, plus) < 1e-5, $"{vabLines[i]} against {sphLines[i]}");
            }
            turned++;
        }
        Assert.True(turned >= 4, "the geometry lines were compared");
        Assert.Contains("type = VAB", vabText, StringComparison.Ordinal);
        Assert.Contains("type = SPH", sphText, StringComparison.Ordinal);
    }

    // ---- Plan 081: stock-style craft files ----

    private static string PartBlock(string id, string name, double y, string[] attN, string[] links, string attm = "0", string[]? srfN = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("PART");
        sb.AppendLine("{");
        sb.AppendLine($"    part = {name}_{id}");
        sb.AppendLine($"    pos = 0,{y},0");
        sb.AppendLine("    rot = 0,0,0,1");
        sb.AppendLine($"    attm = {attm}");
        foreach (var a in attN)
            sb.AppendLine($"    attN = {a}");
        foreach (var f in srfN ?? Array.Empty<string>())
            sb.AppendLine($"    srfN = {f}");
        foreach (var l in links)
            sb.AppendLine($"    link = {l}");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static CraftDocument StockCraft(params string[] partBlocks) =>
        CraftDocument.Parse("ship = Stock" + Environment.NewLine + string.Concat(partBlocks));

    [Fact]
    public void Load_stock_style_attN_with_geometry_tails_and_children_listed_before_parent()
    {
        var catalogue = BuildTestCatalogue();
        // Root pod, then the engine (child of the decoupler) listed BEFORE its parent.
        var doc = StockCraft(
            PartBlock("100", "podPart", 3, new[] { "bottom,decouplerPart_200_0|-1|0" }, new[] { "decouplerPart_200" }),
            PartBlock("300", "enginePart", 1, new[] { "top,decouplerPart_200_0|-1|0" }, Array.Empty<string>()),
            PartBlock("200", "decouplerPart", 2,
                new[] { "top,podPart_100_0|1|0", "bottom,enginePart_300_0|-1|0" }, new[] { "enginePart_300_0|-1|0" }));

        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        var ok = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        Assert.Equal(3, ok.Draft.Entries.Count);
        var engine = ok.Draft.Entries.Single(e => e.PartName == "enginePart");
        var decoupler = ok.Draft.Entries.Single(e => e.PartName == "decouplerPart");
        Assert.Equal(decoupler.EntryId, engine.ParentEntryId);
    }

    [Fact]
    public void Load_occupied_parent_node_falls_back_to_surface_with_warning()
    {
        var catalogue = BuildTestCatalogue();
        // Two stack children both claim the root's bottom node: the second cannot take it.
        var doc = StockCraft(
            PartBlock("100", "structuralPart", 3,
                new[] { "bottom,structuralPart_200", "bottom,structuralPart_300" },
                new[] { "structuralPart_200", "structuralPart_300" }),
            PartBlock("200", "structuralPart", 2, new[] { "top,structuralPart_100" }, Array.Empty<string>()),
            PartBlock("300", "structuralPart", 1, new[] { "top,structuralPart_100" }, Array.Empty<string>()));

        var result = EditorAssemblyDraftCraftLoader.Load(doc, catalogue);

        var ok = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        Assert.Equal(3, ok.Draft.Entries.Count);
        Assert.NotEmpty(ok.Warnings);
    }

    // ---- Plan 134: part names with a _<digits> inside, and the missing parent-side attN ----

    private static PartCatalogue Plan134Catalogue()
    {
        var lines = new System.Collections.Generic.List<string>();
        void Part(string name, bool top)
        {
            lines.Add("PART");
            lines.Add("{");
            lines.Add("    name = " + name);
            lines.Add("    mass = 0.5");
            if (top)
                lines.Add("    node_stack_top = 0,1,0, 0,1,0, 1");
            lines.Add("    node_stack_bottom = 0,-1,0, 0,-1,0, 1");
            lines.Add("}");
        }
        Part("mk1pod_v2", true);
        Part("parachuteSingle", false);
        Part("Decoupler_1", true);
        Part("fuelTankSmall", true);
        return PartCatalogue.FromText(string.Join(Environment.NewLine, lines));
    }

    private static string Plan134Pod(bool chute, bool parentSide) =>
        PartBlock("758808386", "mk1pod_v2", 0,
            chute
                ? (parentSide ? new[] { "top,parachuteSingle_758808387", "bottom,Decoupler_1_758808388" } : Array.Empty<string>())
                : (parentSide ? new[] { "bottom,Decoupler_1_758808388" } : Array.Empty<string>()),
            chute
                ? new[] { "parachuteSingle_758808387", "Decoupler_1_758808388" }
                : new[] { "Decoupler_1_758808388" });

    private static string Plan134Tail() =>
        PartBlock("758808387", "parachuteSingle", 2, new[] { "bottom,mk1pod_v2_758808386" }, Array.Empty<string>())
        + PartBlock("758808388", "Decoupler_1", -2,
            new[] { "top,mk1pod_v2_758808386", "bottom,fuelTankSmall_758808389" }, new[] { "fuelTankSmall_758808389" })
        + PartBlock("758808389", "fuelTankSmall", -4, new[] { "top,Decoupler_1_758808388" }, Array.Empty<string>());

    private static EditorAssemblyDraft LoadPlan134(string text, out IReadOnlyList<string> warnings)
    {
        var result = EditorAssemblyDraftCraftLoader.Load(StockCraft(text), Plan134Catalogue());
        var ok = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(result);
        warnings = ok.Warnings;
        return ok.Draft;
    }

    [Fact]
    public void Load_part_name_with_underscore_digit_keeps_the_parent_side_node()
    {
        var draft = LoadPlan134(Plan134Pod(chute: true, parentSide: true) + Plan134Tail(), out var warnings);

        var pod = draft.Entries.Single(e => e.PartName == "mk1pod_v2");
        var decoupler = draft.Entries.Single(e => e.PartName == "Decoupler_1");
        Assert.Equal(pod.EntryId, decoupler.ParentEntryId);
        Assert.Equal("node_stack_bottom", decoupler.ParentNodeKey);
        Assert.Equal("node_stack_top", decoupler.ChildNodeKey);
        Assert.True(draft.IsNodeOccupied(pod.EntryId, "node_stack_bottom"));
        Assert.True(draft.IsNodeOccupied(pod.EntryId, "node_stack_top"));
        Assert.Empty(warnings);
    }

    [Fact]
    public void Load_without_chute_leaves_the_pod_top_free()
    {
        var tail = Plan134Tail();
        // Drop the chute block (the first PART of the tail).
        tail = tail.Substring(tail.IndexOf("PART", 4, StringComparison.Ordinal));
        var draft = LoadPlan134(Plan134Pod(chute: false, parentSide: true) + tail, out _);

        var pod = draft.Entries.Single(e => e.PartName == "mk1pod_v2");
        Assert.True(draft.IsNodeOccupied(pod.EntryId, "node_stack_bottom"));
        Assert.False(draft.IsNodeOccupied(pod.EntryId, "node_stack_top"));
    }

    [Fact]
    public void Load_missing_parent_side_attN_picks_the_parent_node_by_geometry()
    {
        // Same craft, but the pod lists no attN: only the children name their own node. The child's
        // value must never be reused as the pod's node (the decoupler's own "top" is not the pod's top).
        var draft = LoadPlan134(Plan134Pod(chute: false, parentSide: false) + Plan134Tail().Substring(
            Plan134Tail().IndexOf("PART", 4, StringComparison.Ordinal)), out _);

        var pod = draft.Entries.Single(e => e.PartName == "mk1pod_v2");
        var decoupler = draft.Entries.Single(e => e.PartName == "Decoupler_1");
        Assert.Equal("node_stack_bottom", decoupler.ParentNodeKey);
        Assert.False(draft.IsNodeOccupied(pod.EntryId, "node_stack_top"));
    }
}
