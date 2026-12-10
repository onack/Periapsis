// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 753: the mount layout of a ModuleDynamicNodes part in the editor (the window switch, the nodes offered, the refusal, symmetry, the craft round trip), on a small plate written inline.</summary>
public class EditorNodeSets753Tests
{
    private const string PartsText = @"
PART
{
 name = plateV
 mass = 1
 rescaleFactor = 1
 node_stack_top = 0,0.2,0,0,1,0,2
 node_stack_bottom = 0,0,0,0,-1,0,2
 attachRules = 1,0,1,1,0
 NODE { name = N1_1
  transform = N1_1
  size = 1 }
 NODE { name = N2_1
  transform = N2_1
  size = 1 }
 NODE { name = N2_2
  transform = N2_2
  size = 1 }
 MODULE
 {
  name = ModuleDynamicNodes
  NODE_SET { DisplayText = Single
   MeshTransform = N1
   NodePrefix = N1_
   SetCount = 1
   Symmetry = 0 }
  NODE_SET { DisplayText = Double
   MeshTransform = N2
   NodePrefix = N2_
   SetCount = 2
   Symmetry = 1 }
 }
}
PART
{
 name = tankV
 mass = 1
 rescaleFactor = 1
 node_stack_top = 0,1,0,0,1,0,1
 node_stack_bottom = 0,-1,0,0,-1,0,1
 attachRules = 1,1,1,1,0
}";

    private static readonly PartCatalogue Catalogue = Make();

    private static PartCatalogue Make()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        catalogue.ByName["plateV"].SetDynamicNodePoints(new Dictionary<string, DynamicNodePoint>
        {
            ["N1_1"] = new(0, 0, 0, 0, -1, 0),
            ["N2_1"] = new(0.5, 0, 0, 0, -1, 0),
            ["N2_2"] = new(-0.5, 0, 0, 0, -1, 0),
        });
        return catalogue;
    }

    private static PartDefinition Def(string name) => Catalogue.ByName[name];

    private static IEnumerable<string> Mounts(PartDefinition d) => d.GetAttachmentNodes().Select(n => n.Key).Where(k => k.StartsWith("node_stack_N", StringComparison.Ordinal));

    private static AttachmentNode Node(PartDefinition d, string key) => d.GetAttachmentNodes().First(n => n.Key == key);

    private static string Chosen(EditorAssemblyDraft draft, string id) => draft.Entries.First(e => e.EntryId == id).KeptModules is { } kept
        ? DynamicNodesData.SavedIndex(kept)?.ToString() ?? "none" : "none";

    [Fact]
    public void A_plate_offers_its_own_nodes_and_only_the_chosen_layouts_mounts()
    {
        var plate = Def("plateV");
        Assert.Equal(new[] { "node_stack_N1_1" }, Mounts(plate)); // the first layout is the default
        Assert.Equal(new[] { "node_stack_N2_1", "node_stack_N2_2" }, Mounts(plate.WithNodeSet(1)));
        foreach (var layout in new[] { plate, plate.WithNodeSet(1) })
        {
            Assert.Contains(layout.GetAttachmentNodes(), n => n.Key == "node_stack_top");
            Assert.Contains(layout.GetAttachmentNodes(), n => n.Key == "node_stack_bottom"); // the stack's own bottom node stays
        }
        Assert.Equal(0.5, Node(plate.WithNodeSet(1), "node_stack_N2_1").PosX, 9);
        Assert.Equal(1, Node(plate.WithNodeSet(1), "node_stack_N2_1").SizeClass);
        Assert.Same(plate, plate.WithNodeSet(0));
        Assert.Equal(new[] { "node_stack_N1_1" }, Mounts(plate.WithNodeSet(9))); // out of range is the default

        // Only the chosen layout's mesh is part of the part.
        Assert.True(PartVariantsData.IsObjectActive(plate, null, "N1"));
        Assert.False(PartVariantsData.IsObjectActive(plate, null, "N2"));
        Assert.False(PartVariantsData.IsObjectActive(plate.WithNodeSet(1), null, "N1"));
        Assert.True(PartVariantsData.IsObjectActive(plate.WithNodeSet(1), null, "N2"));
        Assert.True(PartVariantsData.IsObjectActive(plate.WithNodeSet(1), null, "Anything else"));
    }

    [Fact]
    public void The_window_lists_the_layouts_and_choosing_one_saves_it_and_offers_its_nodes()
    {
        var draft = new EditorAssemblyDraft();
        var plate = draft.PlaceRoot("plateV", massTonnes: 1.0);
        var row = PartWindowModel.BuildEditor(draft, plate, Def("plateV"), "Plate").B9Switches.Single();
        Assert.Equal(DynamicNodesData.ChoiceKey, row.ModuleId);
        Assert.Equal(new[] { "Single", "Double" }, row.Options.Select(o => o.Label));
        Assert.Equal(new[] { true, false }, row.Options.Select(o => o.Selected));
        Assert.Equal("1 engine mount", row.Detail);

        Assert.Null(PartWindowModel.ApplyEditor(draft, plate, Def("plateV"), PartWindowModel.B9Action(DynamicNodesData.ChoiceKey, "1")));
        Assert.Equal("1", Chosen(draft, plate));
        var after = PartWindowModel.BuildEditor(draft, plate, Def("plateV"), "Plate").B9Switches.Single();
        Assert.Equal(new[] { false, true }, after.Options.Select(o => o.Selected));
        Assert.Equal("2 engine mounts", after.Detail);
        Assert.Equal(new[] { "node_stack_N2_1", "node_stack_N2_2" }, Mounts(EditorPlacement.BoundTo(Def("plateV"), draft.Entries.First(e => e.EntryId == plate))));
        Assert.NotNull(PartWindowModel.ApplyEditor(draft, plate, Def("plateV"), PartWindowModel.B9Action(DynamicNodesData.ChoiceKey, "7")));
    }

    [Fact]
    public void A_layout_with_a_part_on_a_mount_it_hides_is_refused_and_the_stack_node_is_not_a_mount()
    {
        var draft = new EditorAssemblyDraft();
        var plate = draft.PlaceRoot("plateV", massTonnes: 1.0);
        var below = draft.Attach(plate, Node(Def("plateV"), "node_stack_bottom"), "tankV", Node(Def("tankV"), "node_stack_top"), childMassTonnes: 1.0);
        Assert.Null(EditorNodeSetRules.Select(draft, plate, Def("plateV"), 1)); // a part on the stack's bottom node does not mind
        Assert.Equal("1", Chosen(draft, plate));
        var onMount = draft.Attach(plate, Node(Def("plateV").WithNodeSet(1), "node_stack_N2_1"), "tankV", Node(Def("tankV"), "node_stack_top"), childMassTonnes: 1.0);
        var refusal = EditorNodeSetRules.Select(draft, plate, Def("plateV"), 0);
        Assert.NotNull(refusal);
        Assert.Contains("N2_1", refusal);
        Assert.Equal("1", Chosen(draft, plate)); // unchanged
        _ = below;
        _ = onMount;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_stock_craft_with_engines_on_a_plates_mounts_loads_them_on_those_nodes()
    {
        var root = KspCorpus.InstallRootRequired;
        var file = Path.Combine(root, "GameData", "SquadExpansion", "MakingHistory", "Ships", "VAB", "Acapello.craft");
        if (!File.Exists(file))
            return;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        DynamicNodesData.ResolvePoints(catalogue.Parts, root);
        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(File.ReadAllText(file)), catalogue));
        var plates = success.Draft.Entries.Where(e => e.PartName.StartsWith("EnginePlate", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(plates);
        var onMounts = success.Draft.Entries.Where(e => e.ParentNodeKey is { } k && k.StartsWith("node_stack_N", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(onMounts); // the engine hangs on the plate's N1_1, not as a surface mount
        Assert.DoesNotContain(success.Warnings, w => w.Contains("N1_1"));
        Assert.All(plates, p => Assert.Equal("0", Chosen(success.Draft, p.EntryId))); // the craft saved the first layout
    }

    [Fact]
    public void A_launched_plate_carries_its_layout_so_the_flight_draws_only_that_mount_mesh()
    {
        var draft = new EditorAssemblyDraft();
        var plate = draft.PlaceRoot("plateV", massTonnes: 1.0);
        Assert.Null(EditorNodeSetRules.Select(draft, plate, Def("plateV"), 1));
        var doc = EditorAssemblyDraftCraftWriter.Write(draft, Catalogue, "V753");
        var part = CraftAssembly.Build(doc, Catalogue).Parts.Single();
        // The snapshot's saved choices (SimPresentationAdapter: ChoicesOf(KeptModules)) bind the definition the flight head draws and queries.
        var choices = B9PartSwitch.ChoicesOf(part.KeptModules);
        Assert.NotNull(choices);
        var drawn = Def("plateV").WithB9Choices(choices);
        Assert.Equal("N2", DynamicNodesData.ShownObject(drawn));
        Assert.Equal(new[] { "N1" }, DynamicNodesData.HiddenObjects(drawn));
        // A flight save keeps every MODULE node of a part, so the choice survives a quicksave too (the same saved-choices reader).
        Assert.Equal(1, DynamicNodesData.SavedIndex(part.KeptModules!));
    }

    [Fact]
    public void The_symmetry_set_takes_the_layout_together()
    {
        var draft = new EditorAssemblyDraft();
        var a = draft.PlaceFree("plateV", new Pose(new Vec3(0, 0, 0), Quat.Identity), 1.0);
        var b = draft.PlaceFree("plateV", new Pose(new Vec3(5, 0, 0), Quat.Identity), 1.0);
        draft.FormGroup(new[] { a, b });
        Assert.Null(EditorNodeSetRules.Select(draft, a, Def("plateV"), 1));
        Assert.Equal("1", Chosen(draft, a));
        Assert.Equal("1", Chosen(draft, b));
    }

    [Fact]
    public void The_layout_and_a_part_on_its_mount_survive_a_save_and_a_load()
    {
        var draft = new EditorAssemblyDraft();
        var plate = draft.PlaceRoot("plateV", massTonnes: 1.0);
        Assert.Null(EditorNodeSetRules.Select(draft, plate, Def("plateV"), 1));
        var bound = EditorPlacement.BoundTo(Def("plateV"), draft.Entries.First(e => e.EntryId == plate));
        draft.Attach(plate, Node(bound, "node_stack_N2_2"), "tankV", Node(Def("tankV"), "node_stack_top"), childMassTonnes: 1.0);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, Catalogue, "V753");
        var module = doc.Parts[0].ChildNodes.First(n => n.Name == "MODULE" && n.GetValues("name")[0] == DynamicNodesData.ModuleName);
        Assert.Equal("1", module.GetValues("NodeSetIdx")[0]);
        Assert.Equal("1", module.GetValues("setIndex")[0]);
        Assert.Contains(doc.Parts[0].GetValues("attN"), v => v.StartsWith("N2_2,", StringComparison.Ordinal));

        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, Catalogue));
        var loadedPlate = success.Draft.Entries.First(e => e.PartName == "plateV");
        var loadedTank = success.Draft.Entries.First(e => e.PartName == "tankV");
        Assert.Equal("1", Chosen(success.Draft, loadedPlate.EntryId));
        Assert.Equal("node_stack_N2_2", loadedTank.ParentNodeKey);
        // The saved choice binds the flight's definition too (the saved choices every reader shares).
        var choices = B9PartSwitch.SavedChoices(doc.Parts[0].ChildNodes);
        Assert.Equal(new[] { "node_stack_N2_1", "node_stack_N2_2" }, Mounts(Def("plateV").WithB9Choices(choices)));
        Assert.Equal("N2", DynamicNodesData.ShownObject(Def("plateV").WithB9Choices(choices)));
    }
}
