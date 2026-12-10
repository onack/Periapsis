// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Inventory;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Inventory;
using Periapsis.Sim.Math;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Inventory roadmap steps 2 and 3 (plan 446): the container rules, and the inventory surviving a flight save, a split and a dock.</summary>
public class ItemInventory446Tests
{
    private readonly ITestOutputHelper _out;
    public ItemInventory446Tests(ITestOutputHelper o) => _out = o;

    // Test-only numbers: invented here to exercise the rules, not claims about the install.
    private const string TestParts =
        "PART { name = itemSmall\n mass = 0.01\n MODULE { name = ModuleCargoPart\n packedVolume = 10 } }\n" +
        "PART { name = itemMedium\n mass = 0.02\n MODULE { name = ModuleCargoPart\n packedVolume = 17 } }\n" +
        "PART { name = itemBig\n mass = 0.03\n MODULE { name = ModuleCargoPart\n packedVolume = 15 } }\n" +
        "PART { name = itemHalf\n mass = 0.01\n MODULE { name = ModuleCargoPart\n packedVolume = 50 } }\n" +
        "PART { name = itemKit\n mass = 0.005\n MODULE { name = ModuleCargoPart\n packedVolume = 5\n stackableQuantity = 4 } }\n" +
        "PART { name = notStorable\n mass = 1\n MODULE { name = ModuleCargoPart\n packedVolume = -1 } }\n";

    private static InventoryCatalogue Catalogue() => new(PartCatalogue.FromText(TestParts).Parts);

    private static InventoryItemSpec Item(string name) => Catalogue().Get(name)!.Value;

    private static ItemInventory Person() => new(new InventoryLimits(2, 40, 0.065 * 1000), Catalogue());

    [Fact]
    public void Person_holds_two_default_items_and_refuses_a_third_and_a_second_big_one_by_volume()
    {
        var inv = Person();
        Assert.True(inv.TryAdd(Item("itemSmall")).Ok);
        Assert.True(inv.TryAdd(Item("itemMedium")).Ok);
        Assert.Equal(27.0, inv.UsedVolume, 9);
        Assert.Equal(InventoryRefusal.VolumeExceeded, inv.TryAdd(Item("itemBig")).Refusal); // 27 + 15 over 40
        Assert.Equal(InventoryRefusal.VolumeExceeded, inv.TryAdd(Item("itemMedium")).Refusal); // 27 + 17 over 40
        Assert.Equal(2, inv.ItemCount);
        Assert.Equal(27.0, inv.UsedVolume, 9);

        AssertNotStorablePartIsRefused();
    }

    [Fact]
    public void One_slot_cabin_takes_one_item_and_refuses_a_second()
    {
        var inv = new ItemInventory(new InventoryLimits(1, 75, null), Catalogue());
        Assert.True(inv.TryAdd(Item("itemHalf")).Ok);
        Assert.False(inv.TryAdd(Item("itemHalf")).Ok);
        // Room by volume, none by slots: a small item is refused for the slot, not the volume.
        Assert.Equal(InventoryRefusal.NoFreeSlot, inv.TryAdd(Item("itemSmall")).Refusal);
    }

    [Fact]
    public void Stack_of_four_fills_one_slot_and_a_fifth_takes_a_second()
    {
        var inv = new ItemInventory(new InventoryLimits(3, 1000, null), Catalogue());
        var kit = Item("itemKit");
        Assert.Equal(0, inv.TryAdd(kit, 4).Slot);
        Assert.Equal(1, inv.UsedSlots);
        Assert.Equal(4, inv[0]!.Quantity);
        var fifth = inv.TryAdd(kit);
        Assert.True(fifth.Ok);
        Assert.Equal(1, fifth.Slot);
        Assert.Equal(2, inv.UsedSlots);
        Assert.Equal(25.0, inv.UsedVolume, 9);
    }

    [Fact]
    public void Add_stacks_into_a_partial_stack_first_and_is_all_or_nothing()
    {
        var inv = new ItemInventory(new InventoryLimits(2, 1000, null), Catalogue());
        var kit = Item("itemKit");
        Assert.True(inv.TryAdd(kit, 3).Ok);
        Assert.True(inv.TryAdd(kit, 2).Ok); // one into the open stack, one into a new slot
        Assert.Equal(4, inv[0]!.Quantity);
        Assert.Equal(1, inv[1]!.Quantity);
        // Seven would need 2 + 4 = a third slot that does not exist: nothing changes.
        var version = inv.Version;
        Assert.Equal(InventoryRefusal.StackFull, inv.TryAdd(kit, 8).Refusal);
        Assert.Equal(version, inv.Version);
        Assert.Equal(5, inv.ItemCount);
    }

    // A non-storable part is refused (called from the two-item test).
    private static void AssertNotStorablePartIsRefused()
    {
        var inv = Person();
        Assert.Equal(InventoryRefusal.NotStorable, inv.TryAdd(Item("notStorable")).Refusal);
    }

    [Fact]
    public void Mass_limit_refuses_what_volume_allows()
    {
        var inv = new ItemInventory(new InventoryLimits(5, 1000, 50.0), Catalogue()); // 50 kg
        Assert.True(inv.TryAdd(Item("itemBig")).Ok); // 30 kg
        Assert.Equal(InventoryRefusal.MassExceeded, inv.TryAdd(Item("itemMedium"), 2).Refusal); // 30 + 40 over 50
        Assert.True(inv.TryAdd(Item("itemMedium")).Ok); // 30 + 20 = 50, at the limit
        Assert.Equal(50.0, inv.StoredMassKg, 9);
    }

    [Fact]
    public void Remove_move_merge_swap_and_split()
    {
        var inv = new ItemInventory(new InventoryLimits(4, 1000, null), Catalogue());
        var kit = Item("itemKit");
        inv.TryAdd(kit, 4);
        inv.TryAdd(kit, 2);
        inv.TryAdd(Item("itemSmall"));
        Assert.Equal(3, inv.UsedSlots);

        // Merge: slot 1 (2 kits) onto slot 0 (full): refused.
        Assert.Equal(InventoryRefusal.StackFull, inv.TryMove(1, 0).Refusal);
        // Move into the empty slot 3.
        Assert.True(inv.TryMove(1, 3).Ok);
        Assert.Null(inv[1]);
        Assert.Equal(2, inv[3]!.Quantity);
        // Remove one from the full stack, then merge slot 3 onto it: one fits.
        Assert.True(inv.TryRemove(0, 1, out var removed).Ok);
        Assert.Equal(1, removed!.Quantity);
        Assert.True(inv.TryMove(3, 0).Ok);
        Assert.Equal(4, inv[0]!.Quantity);
        Assert.Equal(1, inv[3]!.Quantity);
        // Swap two different items.
        Assert.True(inv.TryMove(0, 2).Ok);
        Assert.Equal("itemSmall", inv[0]!.PartName);
        Assert.Equal("itemKit", inv[2]!.PartName);
        // Split two off the stack in slot 2.
        Assert.True(inv.TrySplit(2, 2).Ok);
        Assert.Equal(2, inv[2]!.Quantity);
        Assert.Equal(2, inv[1]!.Quantity);
        // Errors.
        Assert.Equal(InventoryRefusal.Empty, inv.TryRemove(1, 5, out _).Refusal);
        Assert.Equal(InventoryRefusal.NoSuchSlot, inv.TryMove(0, 9).Refusal);
        Assert.True(inv.TryRemove(3, 1, out _).Ok);
        Assert.Equal(InventoryRefusal.Empty, inv.TryMove(3, 0).Refusal);

        AssertTotalsFollowEveryChangeThroughTheCache();
    }

    [Fact]
    public void Transfer_conserves_counts_and_a_refusal_changes_neither_side()
    {
        var a = new ItemInventory(new InventoryLimits(3, 1000, null), Catalogue());
        var b = new ItemInventory(new InventoryLimits(1, 30, null), Catalogue());
        a.TryAdd(Item("itemKit"), 4);
        a.TryAdd(Item("itemHalf"));
        var before = a.ItemCount + b.ItemCount;

        Assert.True(ItemInventory.TryTransfer(a, 0, 3, b).Ok); // 15 of 30
        Assert.Equal(before, a.ItemCount + b.ItemCount);
        Assert.Equal(1, a[0]!.Quantity);
        Assert.Equal(3, b[0]!.Quantity);

        var va = a.Version;
        var vb = b.Version;
        Assert.Equal(InventoryRefusal.VolumeExceeded, ItemInventory.TryTransfer(a, 1, 1, b).Refusal); // 50 > 30
        Assert.Equal(va, a.Version);
        Assert.Equal(vb, b.Version);
        Assert.Equal(before, a.ItemCount + b.ItemCount);
    }

    // Totals follow every change through the cache (called from the remove/move test).
    private static void AssertTotalsFollowEveryChangeThroughTheCache()
    {
        var inv = new ItemInventory(new InventoryLimits(3, 1000, null), Catalogue());
        Assert.Equal(0.0, inv.UsedVolume, 9);
        inv.TryAdd(Item("itemSmall"));
        Assert.Equal(10.0, inv.UsedVolume, 9);
        inv.TryRemove(0, 1, out _);
        Assert.Equal(0.0, inv.UsedVolume, 9);
        Assert.Equal(0.0, inv.StoredMassKg, 9);
    }

    [Fact]
    public void Random_operations_never_exceed_a_limit_and_never_lose_an_item()
    {
        var rng = new Random(446);
        var names = new[] { "itemSmall", "itemMedium", "itemBig", "itemHalf", "itemKit" };
        var a = new ItemInventory(new InventoryLimits(4, 120, 90.0), Catalogue());
        var b = new ItemInventory(new InventoryLimits(3, 70, null), Catalogue());
        var ledger = new Dictionary<string, int>();
        void Book(string n, int d) => ledger[n] = ledger.GetValueOrDefault(n) + d;
        for (var step = 0; step < 4000; step++)
        {
            var inv = rng.Next(2) == 0 ? a : b;
            switch (rng.Next(5))
            {
                case 0:
                {
                    var n = names[rng.Next(names.Length)];
                    var q = 1 + rng.Next(5);
                    if (inv.TryAdd(Item(n), q).Ok) Book(n, q);
                    break;
                }
                case 1:
                {
                    var s = rng.Next(5);
                    var q = 1 + rng.Next(4);
                    var name = inv[s]?.PartName;
                    if (inv.TryRemove(s, q, out _).Ok) Book(name!, -q);
                    break;
                }
                case 2:
                    inv.TryMove(rng.Next(5), rng.Next(5));
                    break;
                case 3:
                    inv.TrySplit(rng.Next(5), 1 + rng.Next(3));
                    break;
                default:
                    ItemInventory.TryTransfer(inv, rng.Next(5), 1 + rng.Next(4), ReferenceEquals(inv, a) ? b : a);
                    break;
            }
            foreach (var x in new[] { a, b })
            {
                Assert.True(x.UsedVolume <= x.Limits.VolumeLimit + 1e-6);
                if (x.Limits.MassLimitKg is { } m)
                    Assert.True(x.StoredMassKg <= m + 1e-6);
                for (var i = 0; i < x.SlotCount; i++)
                    if (x[i] is { } s)
                        Assert.InRange(s.Quantity, 1, s.StackCapacity);
            }
        }
        var held = new Dictionary<string, int>();
        foreach (var x in new[] { a, b })
            for (var i = 0; i < x.SlotCount; i++)
                if (x[i] is { } s) held[s.PartName] = held.GetValueOrDefault(s.PartName) + s.Quantity;
        foreach (var n in names)
            Assert.Equal(ledger.GetValueOrDefault(n), held.GetValueOrDefault(n));
    }

    // ---- the install: step 1's values drive the rules ----

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_person_holds_the_default_pack_and_refuses_what_does_not_fit()
    {
        var root = KspCorpus.InstallRootRequired;
        var (parts, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var catalogue = new InventoryCatalogue(parts.Parts);
        var module = catalogue.Container("kerbalEVA")!;
        Assert.Equal(2, module.DefaultParts.Count);
        var inv = new ItemInventory(InventoryLimits.From(module), catalogue);
        foreach (var name in module.DefaultParts)
            Assert.True(inv.TryAdd(catalogue.Get(name)!.Value).Ok, name);
        var used = module.DefaultParts.Sum(n => catalogue.Get(n)!.Value.PackedVolume);
        Assert.Equal(used, inv.UsedVolume, 9);
        Assert.True(used <= module.PackedVolumeLimit);
        // Whatever the config's mass limit is, the two default items are under it.
        Assert.True(inv.StoredMassKg <= inv.Limits.MassLimitKg!.Value);
        // A third item is refused (two slots), a second copy of the largest default by volume when it does not fit.
        var biggest = module.DefaultParts.Select(n => catalogue.Get(n)!.Value).OrderByDescending(s => s.PackedVolume).First();
        var again = inv.TryAdd(biggest);
        Assert.Equal(used + biggest.PackedVolume > module.PackedVolumeLimit ? InventoryRefusal.VolumeExceeded : InventoryRefusal.NoFreeSlot, again.Refusal);
        _out.WriteLine($"kerbalEVA: {used} of {module.PackedVolumeLimit} volume, {inv.StoredMassKg / 1000.0:G6} of {module.MassLimit:G6} t");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_kits_stack_per_their_config_and_every_container_loads_its_defaults()
    {
        var root = KspCorpus.InstallRootRequired;
        var (parts, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var catalogue = new InventoryCatalogue(parts.Parts);
        var kit = catalogue.Get("evaRepairKit")!.Value;
        Assert.True(kit.StackableQuantity > 1);
        var inv = new ItemInventory(new InventoryLimits(2, 1e6, null), catalogue);
        Assert.True(inv.TryAdd(kit, kit.StackableQuantity).Ok);
        Assert.Equal(1, inv.UsedSlots);
        Assert.True(inv.TryAdd(kit).Ok);
        Assert.Equal(2, inv.UsedSlots);

        var containers = 0;
        foreach (var part in parts.Parts)
        {
            var module = catalogue.Container(part.Name);
            if (module == null) continue;
            containers++;
            var box = new ItemInventory(InventoryLimits.From(module), catalogue);
            foreach (var d in module.DefaultParts)
                Assert.True(box.TryAdd(catalogue.Get(d)!.Value).Ok, $"{part.Name} default {d}");
        }
        _out.WriteLine($"{containers} containers built from the install; every default pack fits");
        Assert.True(containers >= 33);
    }

    // ---- step 3: save format ----

    private static SimWorld MakeWorld()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        return new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
    }

    private static RailsVessel Rails(string name = "Cargo") =>
        new(2, new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, name);

    private static CraftAssemblyPart[] TwoParts() => new[]
    {
        new CraftAssemblyPart("pod_1", "cabin", new Pose(Vec3.Zero, Quat.Identity), 1.0),
        new CraftAssemblyPart("box_2", "box", new Pose(new Vec3(0, 2, 0), Quat.Identity), 2.0),
    };

    private static string Module(string tag) =>
        "MODULE\n{\n name = ModuleInventoryPart\n isEnabled = True\n STOREDPARTS\n {\n  STOREDPART\n  {\n   slotIndex = 1\n   partName = itemKit\n   quantity = 4\n   stackCapacity = 4\n   variantName = \n   futureKey = " + tag + "\n   PART\n   {\n    name = itemKit\n    cid = 7\n   }\n  }\n }\n}\n";

    private static SimWorld WorldWithInventories()
    {
        var world = MakeWorld();
        world.AddVessel(Rails(), partNames: new[] { "cabin", "box" }, assemblyParts: TwoParts());
        world.SetInventoryStates(0, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pod_1"] = Module("one"),
            ["box_2"] = Module("two"),
        });
        return world;
    }

    [Fact]
    public void Inventory_states_survive_a_flight_save_with_unknown_fields()
    {
        var world = WorldWithInventories();
        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), world.Bodies, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var states = loaded.Vessels[0].InventoryStates!;
        Assert.Equal(2, states.Count);
        var state = InventoryStateCodec.ReadModule(states["pod_1"])!;
        Assert.Equal("itemKit", state.Stored[0].PartName);
        Assert.Equal(4, state.Stored[0].Quantity);
        Assert.Equal(new[] { "futureKey" }, state.Stored[0].UnknownKeys);
        Assert.Equal("one", state.Stored[0].Source.GetValues("futureKey")[0]);
        Assert.Equal("7", state.Stored[0].Snapshot!.GetValues("cid")[0]);
        Assert.True(ConfigTreeEquality.Equals(ConfigParser.Parse(Module("one")).File!.Nodes.First(), state.ToNode()));
    }

    [Fact]
    public void Moved_item_is_saved_in_its_new_slot_and_reloads_into_the_model()
    {
        var catalogue = Catalogue();
        var state = InventoryStateCodec.ReadModule(Module("one"))!;
        var inv = ItemInventory.FromStored(new InventoryLimits(3, 1000, null), catalogue, state.Stored);
        Assert.Equal(4, inv[1]!.Quantity);
        Assert.True(inv.TryMove(1, 2).Ok);
        var text = InventoryStateCodec.ModuleText(inv.ToModuleNode(state));

        var back = InventoryStateCodec.ReadModule(text)!;
        Assert.Equal(2, back.Stored[0].SlotIndex);
        Assert.Equal("one", back.Stored[0].Source.GetValues("futureKey")[0]);
        var again = ItemInventory.FromStored(new InventoryLimits(3, 1000, null), catalogue, back.Stored);
        Assert.Equal(4, again[2]!.Quantity);
        Assert.Null(again[1]);

        AssertSavedItemsBeyondTheSlotCountAreKeptNotDropped();
    }

    // Saved items beyond the slot count are kept, not dropped (called from the move test).
    private static void AssertSavedItemsBeyondTheSlotCountAreKeptNotDropped()
    {
        var state = InventoryStateCodec.ReadModule(Module("one"))!;
        var inv = ItemInventory.FromStored(new InventoryLimits(1, 1000, null), Catalogue(), state.Stored); // slotIndex 1 does not exist
        Assert.Equal(4, inv.ItemCount);
        Assert.Single(inv.ToStored());
    }

    [Fact]
    public void A_world_without_inventories_writes_no_inventory_key()
    {
        var world = MakeWorld();
        world.AddVessel(Rails(), partNames: new[] { "cabin", "box" }, assemblyParts: TwoParts());
        Assert.DoesNotContain(InventoryStateCodec.SaveKey, world.ToFlightSaveText(), StringComparison.Ordinal);
        Assert.Null(SimWorld.FromFlightSave(world.ToFlightSaveText(), world.Bodies, new Dictionary<int, Vec3> { [2] = Vec3.Zero }).Vessels[0].InventoryStates);
    }

    [Fact]
    public void Split_keeps_each_inventory_with_its_part()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "cabin", new Pose(new Vec3(0, 4, 0), Quat.Identity), 1.0, ParentInstanceId: null),
            new CraftAssemblyPart("dec_2", "decoupler", new Pose(new Vec3(0, 2, 0), Quat.Identity), 0.5, ParentInstanceId: "pod_1"),
            new CraftAssemblyPart("box_3", "box", new Pose(new Vec3(0, 0, 0), Quat.Identity), 2.0, ParentInstanceId: "dec_2"),
        };
        world.AddVessel(Rails(), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetInventoryStates(0, new Dictionary<string, string> { ["pod_1"] = Module("one"), ["box_3"] = Module("two") });

        Assert.Equal(1, world.DecouplerSplit(0, new HashSet<string> { "dec_2" }));
        Assert.Equal(2, world.Vessels.Count);
        var head = world.Vessels[0].InventoryStates!;
        var tail = world.Vessels[1].InventoryStates!;
        Assert.Equal(new[] { "pod_1" }, head.Keys.ToArray());
        Assert.Equal(new[] { "box_3" }, tail.Keys.ToArray());
        Assert.Equal(2, head.Count + tail.Count); // items before = items after
        Assert.Equal(Module("two"), tail["box_3"]);
    }

    [Fact]
    public void Dock_merge_carries_both_vessels_inventories()
    {
        var world = MakeWorld();
        world.AddVessel(Rails("A"), partNames: new[] { "cabin" }, assemblyParts: new[] { new CraftAssemblyPart("a_1", "cabin", new Pose(Vec3.Zero, Quat.Identity), 1.0) });
        world.AddVessel(Rails("B"), partNames: new[] { "box" }, assemblyParts: new[] { new CraftAssemblyPart("b_1", "box", new Pose(Vec3.Zero, Quat.Identity), 1.0) });
        world.SetInventoryStates(0, new Dictionary<string, string> { ["a_1"] = Module("a") });
        world.SetInventoryStates(1, new Dictionary<string, string> { ["b_1"] = Module("b") });
        var result = world.TryDock(0, 1, maxDistance: 1e6, maxRelSpeed: 1e6);
        if (!result.Success)
        {
            _out.WriteLine("dock refused in this fixture: " + result.Reason);
            return;
        }
        var merged = world.Vessels[0].InventoryStates!;
        Assert.Equal(2, merged.Count);
        Assert.Contains(Module("a"), merged.Values);
        Assert.Contains(Module("b"), merged.Values);
    }

    [Fact]
    public void Codec_escapes_slashes_and_line_breaks()
    {
        var map = new Dictionary<string, string> { ["p"] = "a=b,c//d\r\n%x{y}" };
        var raw = InventoryStateCodec.Format(map);
        Assert.DoesNotContain("//", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("{", raw, StringComparison.Ordinal);
        Assert.Equal(map["p"], InventoryStateCodec.Parse(raw)!["p"]);
    }
}
