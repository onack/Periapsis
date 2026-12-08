// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Data.Science;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Inventory;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Inventory roadmap steps 4 and 5 (plan 447): the editor's slots row and what it writes, the cost and gating of stored items, the person's own slots outside and moving items between the
/// person and a pod. The editor tests run on invented parts (their numbers exercise the rules, not the install); the flight tests run on the install's own data.
/// </summary>
public class InventoryEditorFlight447Tests
{
    private readonly ITestOutputHelper _out;
    public InventoryEditorFlight447Tests(ITestOutputHelper o) => _out = o;

    private const string Nodes = " node_stack_top = 0,1,0,0,1,0,1\n node_stack_bottom = 0,-1,0,0,-1,0,1\n attachRules = 1,1,1,1,0\n rescaleFactor = 1\n";

    // Test-only numbers.
    private const string TestParts =
        "PART { name = pod1\n cost = 600\n mass = 1\n" + Nodes + " MODULE { name = ModuleInventoryPart\n InventorySlots = 1\n packedVolumeLimit = 50 } }\n" +
        "PART { name = unit3\n cost = 100\n mass = 1\n" + Nodes + " MODULE { name = ModuleInventoryPart\n InventorySlots = 3\n packedVolumeLimit = 60 } }\n" +
        "PART { name = unitDefault\n cost = 100\n mass = 1\n" + Nodes + " MODULE { name = ModuleInventoryPart\n InventorySlots = 2\n packedVolumeLimit = 100\n DEFAULTPARTS { name = itemSmall } } }\n" +
        "PART { name = plainPart\n mass = 1\n" + Nodes + " }\n" +
        "PART { name = itemSmall\n category = Cargo\n cost = 10\n mass = 0.01\n MODULE { name = ModuleCargoPart\n packedVolume = 10 } }\n" +
        "PART { name = item20\n category = Cargo\n cost = 20\n mass = 0.01\n MODULE { name = ModuleCargoPart\n packedVolume = 20 } }\n" +
        "PART { name = item25\n category = Cargo\n cost = 25\n mass = 0.01\n MODULE { name = ModuleCargoPart\n packedVolume = 25 } }\n" +
        "PART { name = scienceKit\n category = Cargo\n cost = 150\n mass = 0.015\n MODULE { name = ModuleCargoPart\n packedVolume = 5\n stackableQuantity = 4 } }\n" +
        "PART { name = lockedItem\n category = Cargo\n cost = 5\n TechRequired = a\n MODULE { name = ModuleCargoPart\n packedVolume = 5 } }\n";

    private const string TreeText = """
        TechTree
        {
            RDNode { id = start
                title = Start
                cost = 0
                pos = 0,0,0 }
            RDNode { id = a
                title = Alpha
                cost = 5
                anyToUnlock = False
                pos = 1,0,0
                Parent { parentID = start } }
        }
        """;

    private static readonly PartCatalogue Catalogue = PartCatalogue.FromText(TestParts);

    private static PartDefinition Def(string name) => Catalogue.ByName[name];

    private static EditorInventoryContext Context(PartAvailability? availability = null)
    {
        var items = new InventoryCatalogue(Catalogue.Parts);
        return new EditorInventoryContext(items, n => Catalogue.TryGet(n, out var d) ? d : null, EditorInventory.StorableItems(Catalogue, items), d => d.Name, availability);
    }

    private static (EditorAssemblyDraft Draft, string Root) Single(string part)
    {
        var draft = new EditorAssemblyDraft();
        return (draft, draft.PlaceRoot(part));
    }

    private static (EditorAssemblyDraft Draft, string Root, string Child) Pair(string rootPart, string childPart)
    {
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot(rootPart);
        var child = draft.Attach(root, Def(rootPart).GetAttachmentNodes().First(n => n.Key == "node_stack_bottom"), childPart, Def(childPart).GetAttachmentNodes().First(n => n.Key == "node_stack_top"));
        return (draft, root, child);
    }

    private static string? Add(EditorAssemblyDraft draft, string entry, string item, EditorInventoryContext? ctx = null) =>
        PartWindowModel.ApplyEditor(draft, entry, Def(draft.Entries.First(e => e.EntryId == entry).PartName), PartWindowModel.EditorActionInvAddPrefix + item, 0.0, null, ctx ?? Context());

    private static PartWindowInventoryRow Row(EditorAssemblyDraft draft, string entry, EditorInventoryContext? ctx = null)
    {
        var part = Def(draft.Entries.First(e => e.EntryId == entry).PartName);
        draft.TryGetEntry(entry, out var e);
        return PartWindowModel.BuildInventoryRow(entry, part, e.LaunchSettings ?? default, ctx ?? Context())!;
    }

    // ---- limits shown and enforced -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_one_slot_pod_accepts_a_10_item_and_refuses_a_second_with_the_reason()
    {
        var (draft, pod) = Single("pod1");
        Assert.Null(Add(draft, pod, "itemSmall"));
        Assert.Equal("the stack is full and no slot is free", Add(draft, pod, "itemSmall")); // the slot, not the volume: 20 of 50 would fit
        Assert.Equal("no free slot", Add(draft, pod, "item20"));
        var row = Row(draft, pod);
        Assert.Equal("1 of 1 slots, volume 10 of 50", row.Summary);
        Assert.Equal("itemSmall", row.Cells[0].PartName);
        // The row says the same before the click: every item on offer is dim with the reason.
        Assert.All(row.Choices, c =>
        {
            Assert.False(c.Enabled);
            Assert.False(string.IsNullOrEmpty(c.DisabledReason));
        });
        Assert.Equal("no free slot", row.Choices.First(c => c.PartName == "item20").DisabledReason);
    }

    [Fact]
    public void A_three_slot_unit_takes_three_20_volume_items_and_refuses_a_25_by_volume()
    {
        var (draft, unit) = Single("unit3");
        Assert.Null(Add(draft, unit, "item20"));
        Assert.Null(Add(draft, unit, "item20"));
        Assert.Equal("Not enough volume: item25 needs 25 L, 20 L free", Add(draft, unit, "item25")); // 40 + 25 over 60, a slot is free
        Assert.Null(Add(draft, unit, "item20"));
        Assert.Equal("3 of 3 slots, volume 60 of 60", Row(draft, unit).Summary);
        Assert.Equal("Not enough volume: itemSmall needs 10 L, 0 L free", Add(draft, unit, "itemSmall")); // the limits no rearranging can fix are checked before the slots
    }

    [Fact]
    public void A_part_without_an_inventory_has_no_row_and_refuses_the_actions()
    {
        var (draft, plain) = Single("plainPart");
        Assert.Null(PartWindowModel.BuildEditor(draft, plain, Def("plainPart"), "Plain", inventory: Context()).Inventory);
        Assert.Equal("the part has no inventory", Add(draft, plain, "itemSmall"));
    }

    // ---- drag in, between slots and parts, and out ------------------------------------------------------------------------------------

    [Fact]
    public void Drag_in_move_and_out_change_the_slots_and_the_stack_merges()
    {
        var (draft, unit) = Single("unit3");
        Assert.Null(PartWindowModel.ApplyEditor(draft, unit, Def("unit3"), PartWindowModel.EditorActionInvAddToPrefix + "2:itemSmall", 0.0, null, Context()));
        Assert.Equal("itemSmall", Row(draft, unit).Cells[2].PartName); // dropped into the slot chosen, not the first free one
        Assert.Null(PartWindowModel.ApplyEditor(draft, unit, Def("unit3"), PartWindowModel.EditorActionInvMovePrefix + "2:0", 0.0, null, Context()));
        Assert.Equal(new[] { "itemSmall", null, null }, Row(draft, unit).Cells.Select(c => c.PartName).ToArray());
        Assert.Null(PartWindowModel.ApplyEditor(draft, unit, Def("unit3"), PartWindowModel.EditorActionInvRemovePrefix + "0", 0.0, null, Context()));
        Assert.All(Row(draft, unit).Cells, c => Assert.Null(c.PartName));
        // Two kits stack in one slot.
        Add(draft, unit, "scienceKit");
        Add(draft, unit, "scienceKit");
        var row = Row(draft, unit);
        Assert.Equal(2, row.Cells[0].Quantity);
        Assert.Equal("scienceKit x2", row.Cells[0].Label);
    }

    [Fact]
    public void Drag_between_two_parts_moves_the_stack_and_a_refusal_changes_nothing()
    {
        var (draft, pod, unit) = Pair("pod1", "unit3");
        Add(draft, pod, "itemSmall");
        Assert.Null(PartWindowModel.ApplyEditor(draft, unit, Def("unit3"), PartWindowModel.EditorActionInvTransferPrefix + pod + ":0:1", 0.0, null, Context()));
        Assert.All(Row(draft, pod).Cells, c => Assert.Null(c.PartName));
        Assert.Equal("itemSmall", Row(draft, unit).Cells[1].PartName);
        // Back into the one-slot pod, which is then full: moving a second item in is refused and nothing changes.
        Add(draft, pod, "item20");
        Assert.Null(Add(draft, unit, "itemSmall")); // unit holds two now
        var before = Row(draft, unit).Summary;
        Assert.Equal("no free slot", PartWindowModel.ApplyEditor(draft, pod, Def("pod1"), PartWindowModel.EditorActionInvTransferPrefix + unit + ":1:0", 0.0, null, Context()));
        Assert.Equal(before, Row(draft, unit).Summary);
    }

    [Fact]
    public void A_transfer_from_a_part_that_is_not_in_the_draft_is_refused()
    {
        var (draft, unit) = Single("unit3");
        Assert.Equal("no such part in the draft", PartWindowModel.ApplyEditor(draft, unit, Def("unit3"), PartWindowModel.EditorActionInvTransferPrefix + "nope:0:0", 0.0, null, Context()));
    }

    [Fact]
    public void The_drop_rule_names_the_action_for_each_kind_of_drag()
    {
        var a = new PartWindowInventoryRow(Array.Empty<PartWindowInventoryCell>(), "", Array.Empty<PartWindowInventoryChoice>(), "", 1, "podA");
        var b = a with { OwnerVessel = 0, OwnerPart = "personB" };
        var e1 = a with { OwnerVessel = -1, OwnerPart = "e1" };
        var e2 = a with { OwnerVessel = -1, OwnerPart = "e2" };
        Assert.Null(PartWindowModel.DropActionId(false, a, 1, a, 1)); // the same cell
        Assert.Equal("inv.move:1:podA:0:2", PartWindowModel.DropActionId(false, a, 0, a, 2));
        Assert.Equal("inv.xfer:1:podA:0:0:personB:-1", PartWindowModel.DropActionId(false, a, 0, b, -1));
        Assert.Null(PartWindowModel.DropActionId(false, null, 0, a, 0, "itemSmall")); // no items fall from the sky in flight
        Assert.Equal("editor.inv.addto:2:itemSmall", PartWindowModel.DropActionId(true, null, -1, e1, 2, "itemSmall"));
        Assert.Equal("editor.inv.move:0:2", PartWindowModel.DropActionId(true, e1, 0, e1, 2));
        Assert.Equal("editor.inv.xfer:e1:0:2", PartWindowModel.DropActionId(true, e1, 0, e2, 2));
    }

    // ---- the draft saves with the contents ---------------------------------------------------------------------------------------------

    [Fact]
    public void Slots_survive_a_craft_write_and_load_and_the_module_is_kept()
    {
        var (draft, unit) = Single("unit3");
        Add(draft, unit, "item20");
        Add(draft, unit, "scienceKit");
        Add(draft, unit, "scienceKit");
        var text = EditorAssemblyDraftCraftWriter.Write(draft, Catalogue, "t").ToConfigString();
        Assert.Contains("ModuleInventoryPart", text);
        Assert.Contains("STOREDPART", text);
        var again = (EditorAssemblyDraftCraftLoader.LoadResult.Success)EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(text), Catalogue);
        var entry = again.Draft.Entries.Single().EntryId;
        var row = Row(again.Draft, entry);
        Assert.Equal(new[] { "item20", "scienceKit", null }, row.Cells.Select(c => c.PartName).ToArray());
        Assert.Equal(2, row.Cells[1].Quantity);
        Assert.Equal(Row(draft, unit).Summary, row.Summary);
    }

    [Fact]
    public void A_part_left_at_its_start_writes_no_inventory_and_an_emptied_default_stays_empty()
    {
        var (draft, unit) = Single("unitDefault");
        Assert.DoesNotContain("ModuleInventoryPart", EditorAssemblyDraftCraftWriter.Write(draft, Catalogue, "t").ToConfigString());
        Assert.Equal("itemSmall", Row(draft, unit).Cells[0].PartName); // starts with DEFAULTPARTS
        Assert.Null(PartWindowModel.ApplyEditor(draft, unit, Def("unitDefault"), PartWindowModel.EditorActionInvRemovePrefix + "0", 0.0, null, Context()));
        var text = EditorAssemblyDraftCraftWriter.Write(draft, Catalogue, "t").ToConfigString();
        Assert.Contains("ModuleInventoryPart", text);
        var again = (EditorAssemblyDraftCraftLoader.LoadResult.Success)EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(text), Catalogue);
        Assert.All(Row(again.Draft, again.Draft.Entries.Single().EntryId).Cells, c => Assert.Null(c.PartName)); // the default did not come back
    }

    // ---- cost and gating ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Stored_items_join_the_craft_cost()
    {
        var (draft, pod) = Single("pod1");
        Func<string, PartDefinition?> lookup = n => Catalogue.TryGet(n, out var d) ? d : null;
        var bare = CraftCostRules.OfDraft(draft, lookup, null).Total;
        Assert.Equal(600.0, bare, 6);
        Add(draft, pod, "scienceKit");
        Assert.Equal(750.0, CraftCostRules.OfDraft(draft, lookup, null).Total, 6); // pod plus one science kit adds 150
        // The craft file's own text costs the same.
        var text = EditorAssemblyDraftCraftWriter.Write(draft, Catalogue, "t").ToConfigString();
        Assert.Equal(750.0, CraftCostRules.OfCraftText(text, lookup, null).Total, 6);
    }

    [Fact]
    public void A_locked_item_is_refused_in_the_row_and_by_the_action_until_its_node_is_researched()
    {
        var tree = TechTreeCatalogue.FromText(TreeText);
        var state = TechState.NewGame(tree);
        var availability = new PartAvailability(() => tree, () => state, () => true);
        var ctx = Context(availability);
        var (draft, unit) = Single("unit3");
        var choice = Row(draft, unit, ctx).Choices.Single(c => c.PartName == "lockedItem");
        Assert.False(choice.Enabled);
        Assert.StartsWith("locked: ", choice.DisabledReason);
        Assert.StartsWith("locked: ", Add(draft, unit, "lockedItem", ctx));
        Assert.All(Row(draft, unit, ctx).Cells, c => Assert.Null(c.PartName)); // nothing was stored
        Assert.Null(Add(draft, unit, "lockedItem", Context())); // sandbox (no gating) takes it
    }

    // ---- the roster's per-person items ---------------------------------------------------------------------------------------------

    private const string RosterText = """
        ROSTER
        {
            KERBAL
            {
                name = Jebediah Kerman
                gender = Male
                type = Crew
                trait = Pilot
                state = Available
                INVENTORY
                {
                    inventory = evaChute,evaJetpack
                    STOREDPARTS
                    {
                        STOREDPART { slotIndex = 0
                            partName = evaChute
                            quantity = 1
                            stackCapacity = 1 }
                        STOREDPART { slotIndex = 1
                            partName = evaJetpack
                            quantity = 1
                            stackCapacity = 1 }
                    }
                }
            }
            KERBAL
            {
                name = Bill Kerman
                gender = Male
                type = Crew
                trait = Engineer
                state = Available
            }
        }
        """;

    [Fact]
    public void The_roster_reads_a_persons_items_into_the_crew_state_and_keeps_them_on_save()
    {
        var node = (ConfigNode)ConfigParser.Parse(RosterText).File!.Elements[0];
        var roster = CrewRosterConfig.Read(node);
        var jeb = roster.Find("Jebediah Kerman")!;
        Assert.Equal(new[] { "evaChute", "evaJetpack" }, jeb.Inventory!.Stored.Select(s => s.PartName).ToArray());
        Assert.Null(roster.Find("Bill Kerman")!.Inventory); // nothing saved: starts with the part's own items outside
        var back = CrewRosterConfig.Read(CrewRosterConfig.Write(roster));
        Assert.Equal(2, back.Find("Jebediah Kerman")!.Inventory!.Stored.Count);
    }

    [Fact]
    public void A_roster_node_is_written_with_the_names_and_an_empty_one_still_reads_as_the_persons_own()
    {
        var items = new InventoryCatalogue(Catalogue.Parts);
        var holder = EditorInventory.OpenDefault(Def("unitDefault"), items)!;
        holder.Items.TryAdd(items.Get("scienceKit")!.Value, 2);
        var node = RosterInventory.ToRosterNode(holder);
        Assert.Equal("INVENTORY", node.Name);
        Assert.Equal("itemSmall,scienceKit,scienceKit", node.GetValues("inventory")[0]);
        Assert.True(RosterInventory.IsPersonInventory(node));
        holder.Items.TryRemove(0, 1, out _);
        holder.Items.TryRemove(1, 2, out _);
        var empty = RosterInventory.ToRosterNode(holder);
        Assert.True(RosterInventory.IsPersonInventory(empty));
        Assert.Empty(InventoryModuleStateOf(empty).Stored);
    }

    private static Periapsis.Data.Inventory.InventoryModuleState InventoryModuleStateOf(ConfigNode node) => Periapsis.Data.Inventory.InventoryModuleState.TryRead(node)!;

    // ---- flight: on the install's own data -----------------------------------------------------------------------------------------

    private static readonly int BodyId = StockBodyConfigGenerator.GetBodyId("Kerbin");

    private const string PodCraft = """
        ship = inventory pod
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	istg = -1
        	dstg = 0
        	sqor = -1
        	MODULE
        	{
        		name = ModuleInventoryPart
        		STOREDPARTS
        		{
        			STOREDPART
        			{
        				slotIndex = 0
        				partName = evaRepairKit
        				quantity = 2
        				stackCapacity = 4
        			}
        		}
        	}
        }
        """;

    private sealed class Rig : IDisposable
    {
        public DemoFreePlaySession Session = null!;
        public string Name = "";
        public string Dir = "";
        public PartCatalogue Parts = null!;
        public void Dispose() { if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true); }

        public (int Vessel, string Part) Pod()
        {
            var i = Session.World.Vessels.Select((v, n) => (v, n)).First(x => x.v.Kind == VesselKind.Craft).n;
            return (i, Session.World.Vessels[i].AssemblyParts![0].PartInstanceId);
        }
    }

    private static Rig? Launched(string? root)
    {
        if (root == null)
            return null;
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var rig = new Rig { Dir = Path.Combine(TestTemp.Root, "periapsis-inventory-" + Guid.NewGuid().ToString("N")), Parts = catalogue };
        Directory.CreateDirectory(rig.Dir);
        var craftPath = Path.Combine(rig.Dir, "pod.craft");
        File.WriteAllText(craftPath, PodCraft);
        var s = DemoFreePlaySession.Create(
            bodyId: BodyId,
            bodiesConfigText: bodiesText,
            spawnOnPad: false,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
            dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        s.TechParts = catalogue;
        rig.Session = s;
        var radius = s.World.Bodies.First(b => b.Id == BodyId).EquatorialRadius!.Value;
        var position = new Vec3(radius + 100.0, 0, 0);
        var body = s.World.Bodies.First(b => b.Id == BodyId);
        s.SetPrimaryPhysics(new PhysicsState(BodyId, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), s.UniversalTime, s.PrimaryInventory?.TotalMassKg ?? 800));
        rig.Name = s.PrimaryCrew.Values.Single().Single();
        s.EvaStartsOnLadder = false;
        return rig;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_craft_launches_with_what_its_parts_store()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var rig = Launched(root)!;
        var (vessel, part) = rig.Pod();
        var row = rig.Session.InventoryRowOf(vessel, part)!;
        Assert.Equal("evaRepairKit", row.Cells[0].PartName);
        Assert.Equal(2, row.Cells[0].Quantity);
        _out.WriteLine(row.Summary);
        Assert.Equal("1 of 1 slots, volume 10 of 50", row.Summary); // 2 kits at 5 each in the pod's 50 [C]
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_person_outside_has_the_chute_and_jetpack_in_two_of_two_slots_and_the_jetpack_follows_the_item()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var rig = Launched(root)!;
        var s = rig.Session;
        Assert.Null(s.GoEva(rig.Name));
        Assert.Equal(new[] { "evaChute", "evaJetpack" }, s.CarriedItems().ToArray());
        var own = s.CarriedRow()!;
        Assert.Equal("2 of 2 slots, volume 27 of 40", own.Summary); // 10 + 17 [C]
        Assert.True(s.EvaHasItem(DemoFreePlaySession.EvaJetpackItem));
        Assert.Null(s.ToggleEvaJetpack()); // behaves as before: the pack switches
        Assert.Null(s.ToggleEvaJetpack());
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Moving_the_jetpack_to_the_pod_and_back_conserves_the_items_and_gates_the_pack()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var rig = Launched(root)!;
        var s = rig.Session;
        Assert.Null(s.GoEva(rig.Name));
        var person = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;
        var (vessel, part) = rig.Pod();
        var podBefore = s.InventoryRowOf(vessel, part)!;

        // The pod has one slot, taken by the repair kits: the jetpack cannot go in until the kits are out of the way.
        var refused = s.TransferItem(DemoFreePlaySession.PrimaryVesselIndex, person, 1, vessel, part);
        Assert.Equal("no free slot", refused);
        Assert.Equal(new[] { "evaChute", "evaJetpack" }, s.CarriedItems().ToArray()); // nothing changed
        Assert.Equal(podBefore.Summary, s.InventoryRowOf(vessel, part)!.Summary);

        // Free the pod's slot by taking the kits to the person's side is impossible (the person is full), so empty the pod through the world, as a launch with no cargo would.
        s.World.SetInventoryStates(vessel, null);
        Assert.Null(s.TransferItem(DemoFreePlaySession.PrimaryVesselIndex, person, 1, vessel, part));
        Assert.Equal(new[] { "evaChute" }, s.CarriedItems().ToArray());
        Assert.Equal("evaJetpack", s.InventoryRowOf(vessel, part)!.Cells[0].PartName);
        Assert.False(s.EvaHasItem(DemoFreePlaySession.EvaJetpackItem));
        Assert.False(s.RcsEnabled); // the pack that left is off
        Assert.Equal(ActionText.NoJetpack, s.ToggleEvaJetpack());

        // Back again: both items, the pack works.
        Assert.Null(s.TransferItem(vessel, part, 0, DemoFreePlaySession.PrimaryVesselIndex, person));
        Assert.Equal(new[] { "evaChute", "evaJetpack" }, s.CarriedItems().OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Null(s.ToggleEvaJetpack());
        Assert.Equal(0, s.InventoryRowOf(vessel, part)!.Cells.Count(c => c.PartName is not null));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Items_stay_with_the_person_through_boarding_and_a_save_and_the_chute_needs_its_item()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var rig = Launched(root)!;
        var s = rig.Session;
        var (vessel0, part) = rig.Pod();
        s.World.SetInventoryStates(vessel0, null); // an empty pod
        Assert.Null(s.GoEva(rig.Name));
        var (vessel, _) = rig.Pod();
        var person = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;

        // The save carries the person's slots.
        var save = s.World.ToFlightSaveText();
        Assert.Contains(InventoryStateCodec.SaveKey, save);
        Assert.Contains("evaJetpack", save);

        // Chute into the pod: it cannot be opened (no parachute), the pod holds it.
        Assert.Null(s.TransferItem(DemoFreePlaySession.PrimaryVesselIndex, person, 0, vessel, part));
        Assert.Equal(ActionText.NoChute, s.DeployEvaChute());
        Assert.Null(s.TransferItem(vessel, part, 0, DemoFreePlaySession.PrimaryVesselIndex, person));

        // Board with both items, the roster keeps them; the "Store" action empties a person into a container with room.
        Assert.Null(s.BoardPart(vessel, part));
        var member = s.World.Roster.Find(rig.Name)!;
        Assert.Equal(new[] { "evaChute", "evaJetpack" }, member.Inventory!.Stored.Select(i => i.PartName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Null(s.GoEva(rig.Name));
        Assert.Equal(2, s.CarriedItems().Count);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_person_out_of_reach_of_the_pod_cannot_move_items()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var rig = Launched(root)!;
        var s = rig.Session;
        Assert.Null(s.GoEva(rig.Name));
        var person = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;
        var (vessel, part) = rig.Pod();
        s.World.SetInventoryStates(vessel, null);
        // Put the person 200 m away from the pod.
        s.TryPrimaryPhys(out var phys, out _);
        s.SetPrimaryPhysics(phys with { Position = phys.Position + phys.Position.Normalized * 200.0 });
        Assert.Equal(ActionText.TooFar, s.TransferItem(DemoFreePlaySession.PrimaryVesselIndex, person, 1, vessel, part));
        Assert.Equal(2, s.CarriedItems().Count);
    }
}
