// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Inventory roadmap step 1 (plan 446): the readers of <c>ModuleInventoryPart</c> and <c>ModuleCargoPart</c>, and the install census with denominators.</summary>
public class InventoryData446Tests
{
    private readonly ITestOutputHelper _out;
    public InventoryData446Tests(ITestOutputHelper o) => _out = o;

    private static PartDefinition Part(string text) => PartDefinition.Parse(text);

    [Fact]
    public void Inventory_module_reads_slots_limits_and_default_parts_in_order()
    {
        var part = Part("PART { name = box\n MODULE { name = ModuleInventoryPart\n InventorySlots = 2\n packedVolumeLimit = 40\n massLimit = 0.065\n DEFAULTPARTS { name = itemA\n name = itemB } } }");
        var data = InventoryModuleData.TryRead(part);
        Assert.NotNull(data);
        Assert.Equal(2, data!.Slots);
        Assert.Equal(40.0, data.PackedVolumeLimit, 9);
        Assert.Equal(0.065, data.MassLimit!.Value, 9);
        Assert.Equal(new[] { "itemA", "itemB" }, data.DefaultParts);
        Assert.Empty(data.UnreadKeys);
    }

    [Fact]
    public void Inventory_module_without_mass_limit_or_defaults_and_with_unread_keys_and_missing_slots_or_volume_is_not_read()
    {
        var part = Part("PART { name = box\n MODULE { name = ModuleInventoryPart\n InventorySlots = 9\n packedVolumeLimit = 650\n mystery = 1\n EXTRA { a = 1 } } }");
        var data = InventoryModuleData.TryRead(part)!;
        Assert.Null(data.MassLimit);
        Assert.Empty(data.DefaultParts);
        Assert.Equal(new[] { "mystery", "EXTRA" }, data.UnreadKeys);

        Assert.Null(InventoryModuleData.TryRead(Part("PART { name = a\n MODULE { name = ModuleInventoryPart\n packedVolumeLimit = 5 } }")));
        Assert.Null(InventoryModuleData.TryRead(Part("PART { name = b\n MODULE { name = ModuleInventoryPart\n InventorySlots = 5 } }")));
        Assert.Null(InventoryModuleData.TryRead(Part("PART { name = c\n MODULE { name = ModuleOther } }")));
    }

    /// <summary>Plan 2132: the stock panel's volume is the stock module's own <c>packedVolumeLimit</c>; a mod's inventory module on the same part (KIS's <c>maxVolume</c>) never feeds it.</summary>
    [Fact]
    public void Stock_volume_limit_is_the_stock_modules_own_not_a_mods_inventory_module()
    {
        var part = Part("PART { name = box\n MODULE { name = ModuleInventoryPart\n InventorySlots = 9\n packedVolumeLimit = 650 }\n MODULE { name = ModuleKISInventory\n maxVolume = 123\n slotsX = 3\n slotsY = 4 } }");
        var data = InventoryModuleData.TryRead(part)!;
        Assert.Equal(650.0, data.PackedVolumeLimit, 9);
        Assert.Equal(9, data.Slots);
        // Negative control: the mod's module alone is no stock inventory.
        Assert.Null(InventoryModuleData.TryRead(Part("PART { name = kisonly\n MODULE { name = ModuleKISInventory\n maxVolume = 650\n slotsX = 3\n slotsY = 4 } }")));
    }

    [Fact]
    public void Cargo_module_reads_volume_stack_and_flags()
    {
        var kit = CargoPartData.TryRead(Part("PART { name = kit\n MODULE { name = ModuleCargoPart\n packedVolume = 5\n stackableQuantity = 4 } }"))!;
        Assert.Equal(5.0, kit.PackedVolume, 9);
        Assert.Equal(4, kit.StackableQuantity);
        Assert.True(kit.IsStorable);
        Assert.False(kit.ReinitResourcesOnStore);

        var wing = CargoPartData.TryRead(Part("PART { name = wing\n MODULE { name = ModuleCargoPart\n packedVolume = -1 } }"))!;
        Assert.False(wing.IsStorable);
        Assert.Equal(1, wing.StackableQuantity);

        var tank = CargoPartData.TryRead(Part("PART { name = tank\n MODULE { name = ModuleCargoPart\n packedVolume = 15\n reinitResourcesOnStoreInVessel = True\n shellMass = 0.002 } }"))!;
        Assert.True(tank.ReinitResourcesOnStore);
        Assert.Equal(0.002, tank.ShellMass!.Value, 9);

        Assert.Null(CargoPartData.TryRead(Part("PART { name = a\n MODULE { name = ModuleOther } }")));
        Assert.Null(CargoPartData.TryRead(Part("PART { name = b\n MODULE { name = ModuleCargoPart } }")));
    }

    [Fact]
    public void Module_flags_find_ground_modules()
    {
        var part = Part("PART { name = anchor\n MODULE { name = ModuleGroundPart }\n MODULE { name = ModuleGroundExperiment } }");
        Assert.True(InventoryParts.HasModule(part, InventoryParts.GroundPartModuleName));
        Assert.True(InventoryParts.HasModule(part, InventoryParts.GroundExperimentModuleName));
        Assert.False(InventoryParts.HasModule(part, "ModuleLight"));
    }

    /// <summary>The census over every part config in the install; the printed numbers are the denominators the roadmap cites.</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_census_with_denominators()
    {
        var root = KspCorpus.InstallRootRequired;

        int cfgFiles = 0, filesInventory = 0, filesCargo = 0, filesGround = 0, filesGroundExp = 0;
        int partsInventory = 0, partsCargo = 0, storable = 0, notStorable = 0, inventoryComplete = 0;
        var invKeys = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var cargoKeys = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var invModuleKeysAll = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var cargoModuleKeysAll = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var unreadInv = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var unreadCargo = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var stackHist = new SortedDictionary<int, int>();
        var items = new List<string>();
        var inventories = new List<string>();

        foreach (var cfg in Directory.EnumerateFiles(Path.Combine(root, "GameData"), "*.cfg", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            string text;
            try { text = File.ReadAllText(cfg); } catch { continue; }
            if (!text.Contains("ModuleInventoryPart", StringComparison.Ordinal) && !text.Contains("ModuleCargoPart", StringComparison.Ordinal)
                && !text.Contains("ModuleGroundPart", StringComparison.Ordinal) && !text.Contains("ModuleGroundExperiment", StringComparison.Ordinal))
            {
                cfgFiles++;
                continue;
            }
            cfgFiles++;
            var parsed = ConfigParser.ParseFile(cfg);
            Assert.True(parsed.Success && parsed.File != null, cfg);
            bool inv = false, cargo = false, ground = false, groundExp = false;
            foreach (var part in PartCatalogue.FromConfigFile(parsed.File!).Parts)
            {
                if (InventoryParts.FindModule(part, InventoryModuleData.ModuleName) is { } invNode)
                {
                    inv = true; partsInventory++;
                    foreach (var k in invNode.Children.Select(e => e is ConfigPair p ? p.Key : ((ConfigNode)e).Name)) Count(invModuleKeysAll, k);
                    var d = InventoryModuleData.TryRead(part);
                    if (d != null)
                    {
                        inventoryComplete++;
                        foreach (var u in d.UnreadKeys) Count(unreadInv, u);
                        inventories.Add($"{part.Name}: slots {d.Slots}, volume limit {d.PackedVolumeLimit:G6}, mass limit {(d.MassLimit?.ToString("G6") ?? "-")}, defaults [{string.Join(",", d.DefaultParts)}]");
                    }
                }
                if (InventoryParts.FindModule(part, CargoPartData.ModuleName) is { } cargoNode)
                {
                    cargo = true; partsCargo++;
                    foreach (var k in cargoNode.Children.Select(e => e is ConfigPair p ? p.Key : ((ConfigNode)e).Name)) Count(cargoModuleKeysAll, k);
                    var c = CargoPartData.TryRead(part);
                    if (c != null)
                    {
                        foreach (var u in c.UnreadKeys) Count(unreadCargo, u);
                        stackHist[c.StackableQuantity] = stackHist.GetValueOrDefault(c.StackableQuantity) + 1;
                        if (c.IsStorable) { storable++; items.Add($"{part.Name}: volume {c.PackedVolume:G6}, stack {c.StackableQuantity}, mass {part.MassTonnes?.ToString("G6") ?? "-"} t"); }
                        else notStorable++;
                    }
                }
                ground |= InventoryParts.HasModule(part, InventoryParts.GroundPartModuleName);
                groundExp |= InventoryParts.HasModule(part, InventoryParts.GroundExperimentModuleName);
            }
            if (inv) filesInventory++;
            if (cargo) filesCargo++;
            if (ground) filesGround++;
            if (groundExp) filesGroundExp++;
        }

        _out.WriteLine($"cfg files scanned {cfgFiles}; with ModuleInventoryPart {filesInventory}; with ModuleCargoPart {filesCargo}; ModuleGroundPart {filesGround}; ModuleGroundExperiment {filesGroundExp}");
        _out.WriteLine($"inventory modules {partsInventory}, read with slots and volume limit {inventoryComplete} of {partsInventory}");
        _out.WriteLine($"cargo modules {partsCargo}: storable (packedVolume >= 0) {storable}, packedVolume < 0 (not storable [H]) {notStorable}");
        _out.WriteLine("inventory module keys: " + string.Join(", ", invModuleKeysAll.Select(kv => $"{kv.Key} x{kv.Value}")));
        _out.WriteLine("cargo module keys: " + string.Join(", ", cargoModuleKeysAll.Select(kv => $"{kv.Key} x{kv.Value}")));
        _out.WriteLine("inventory keys not read: " + (unreadInv.Count == 0 ? "none" : string.Join(", ", unreadInv.Select(kv => $"{kv.Key} x{kv.Value}"))));
        _out.WriteLine("cargo keys not read: " + (unreadCargo.Count == 0 ? "none" : string.Join(", ", unreadCargo.Select(kv => $"{kv.Key} x{kv.Value}"))));
        _out.WriteLine("stackableQuantity histogram: " + string.Join(", ", stackHist.Select(kv => $"{kv.Key}: {kv.Value}")));
        foreach (var line in inventories) _out.WriteLine("  inventory " + line);
        foreach (var line in items) _out.WriteLine("  item " + line);

        // Denominators measured on the reference install (README section 2): 33 inventory files, 371 cargo files, 127 of them packedVolume = -1.
        Assert.Equal(33, filesInventory);
        Assert.Equal(33, partsInventory);
        Assert.Equal(371, filesCargo);
        Assert.Equal(371, partsCargo);
        Assert.Equal(127, notStorable);
        Assert.Equal(244, storable);
        Assert.Equal(3, filesGround);
        Assert.Equal(4, filesGroundExp);
        Assert.Equal(partsInventory, inventoryComplete);
        Assert.Empty(unreadInv);
        Assert.Empty(unreadCargo);
        Assert.True(storable > 0 && notStorable > 0);
    }

    private static void Count(SortedDictionary<string, int> d, string key) => d[key] = d.GetValueOrDefault(key) + 1;
}
