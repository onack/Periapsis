// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Inventory;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Inventory roadmap step 3 (plan 446): <c>STOREDPARTS</c> read and write in the data layer, node for node, over every craft and save in the install.</summary>
public class StoredParts446Tests
{
    private readonly ITestOutputHelper _out;
    public StoredParts446Tests(ITestOutputHelper o) => _out = o;

    private const string Sample =
        "MODULE\n{\n name = ModuleInventoryPart\n isEnabled = True\n inventory = evaChute,evaJetpack\n" +
        " STOREDPARTS\n {\n  STOREDPART\n  {\n   slotIndex = 0\n   partName = evaChute\n   quantity = 1\n   stackCapacity = 1\n   variantName = \n   futureKey = keep\n" +
        "   PART\n   {\n    name = evaChute\n    cid = 1\n    MODULE\n    {\n     name = ModuleCargoPart\n    }\n   }\n  }\n" +
        "  STOREDPART\n  {\n   slotIndex = 1\n   partName = evaJetpack\n   quantity = 1\n   stackCapacity = 1\n   variantName = \n   PART\n   {\n    name = evaJetpack\n   }\n  }\n }\n" +
        " STACKAMOUNTS\n {\n }\n}\n";

    private static ConfigNode SampleModule() => ConfigParser.Parse(Sample).File!.Nodes.First();

    [Fact]
    public void Read_gives_typed_items_and_unknown_keys_are_reported()
    {
        // Plan 2218 merge: an unchanged state writes the same tree (was Unchanged_state_writes_the_same_tree).
        Unchanged_state_writes_the_same_tree();

        var state = InventoryModuleState.TryRead(SampleModule())!;
        Assert.Equal(2, state.Stored.Count);
        Assert.Equal("evaChute", state.Stored[0].PartName);
        Assert.Equal(0, state.Stored[0].SlotIndex);
        Assert.Equal(1, state.Stored[1].SlotIndex);
        Assert.Equal(1, state.Stored[0].Quantity);
        Assert.Equal(1, state.Stored[0].StackCapacity);
        Assert.Null(state.Stored[0].VariantName);
        Assert.NotNull(state.Stored[0].Snapshot);
        Assert.Equal(new[] { "futureKey" }, state.Stored[0].UnknownKeys);
        Assert.Equal("evaChute,evaJetpack", state.InventoryKey);
    }

    private static void Unchanged_state_writes_the_same_tree()
    {
        var module = SampleModule();
        var written = InventoryModuleState.TryRead(module)!.ToNode();
        Assert.True(ConfigTreeEquality.Equals(module, written));
    }

    [Fact]
    public void Changed_quantity_is_written_in_place_and_survives_a_text_round_trip_with_unknowns()
    {
        var state = InventoryModuleState.TryRead(SampleModule())!;
        state.Stored[0].Quantity = 4;
        state.Stored[0].StackCapacity = 4;
        state.Stored[1].VariantName = "Red";
        var node = state.ToNode();
        var text = ConfigWriter.WriteToString(new ConfigFile(new ConfigElement[] { node }));
        var back = InventoryModuleState.TryRead(ConfigParser.Parse(text).File!.Nodes.First())!;
        Assert.Equal(4, back.Stored[0].Quantity);
        Assert.Equal(4, back.Stored[0].StackCapacity);
        Assert.Equal("Red", back.Stored[1].VariantName);
        Assert.Equal(new[] { "futureKey" }, back.Stored[0].UnknownKeys);
        Assert.Equal("evaChute", back.Stored[0].Snapshot!.GetValues("name")[0]);
        // Only the changed pairs differ: the key order of the item is the source's.
        Assert.Equal(new[] { "slotIndex", "partName", "quantity", "stackCapacity", "variantName", "futureKey", "PART" },
            back.Stored[0].Source.Children.Select(e => e is ConfigPair p ? p.Key : ((ConfigNode)e).Name));
    }

    [Fact]
    public void Item_built_from_values_has_the_originals_key_order()
    {
        var item = new StoredPart(2, "evaScienceKit", 4, 4);
        var keys = item.ToNode().Children.Select(e => ((ConfigPair)e).Key);
        Assert.Equal(new[] { "slotIndex", "partName", "quantity", "stackCapacity", "variantName" }, keys);
        Assert.Equal("4", item.ToNode().GetValues("quantity")[0]);
    }

    [Fact]
    public void Empty_container_stays_empty_and_a_module_with_none_gains_no_node()
    {
        var withEmpty = ConfigParser.Parse("MODULE\n{\n name = ModuleInventoryPart\n STOREDPARTS\n {\n }\n}\n").File!.Nodes.First();
        var s = InventoryModuleState.TryRead(withEmpty)!;
        Assert.Empty(s.Stored);
        Assert.True(ConfigTreeEquality.Equals(withEmpty, s.ToNode()));

        var without = ConfigParser.Parse("MODULE\n{\n name = ModuleInventoryPart\n}\n").File!.Nodes.First();
        var t = InventoryModuleState.TryRead(without)!;
        Assert.True(ConfigTreeEquality.Equals(without, t.ToNode()));
        t.Stored.Add(new StoredPart(0, "evaChute", 1, 1));
        Assert.Single(t.ToNode().Nodes.First(n => n.Name == "STOREDPARTS").Nodes);
        // Plan 2218 merge: a module that is not an inventory module reads null (was Other_modules_are_not_inventory_modules).
        Other_modules_are_not_inventory_modules();
    }

    [Fact]
    public void Malformed_item_is_kept_verbatim()
    {
        var module = ConfigParser.Parse("MODULE\n{\n name = ModuleInventoryPart\n STOREDPARTS\n {\n  STOREDPART\n  {\n   slotIndex = x\n   mystery = 1\n  }\n }\n}\n").File!.Nodes.First();
        var s = InventoryModuleState.TryRead(module)!;
        Assert.False(s.Stored[0].IsWellFormed);
        Assert.True(ConfigTreeEquality.Equals(module, s.ToNode()));
    }

    private static void Other_modules_are_not_inventory_modules()
    {
        var other = ConfigParser.Parse("MODULE\n{\n name = ModuleCargoPart\n}\n").File!.Nodes.First();
        Assert.Null(InventoryModuleState.TryRead(other));
    }

    private static IEnumerable<ConfigNode> Walk(ConfigNode node)
    {
        yield return node;
        foreach (var child in node.Nodes)
            foreach (var d in Walk(child))
                yield return d;
    }

    /// <summary>Every <c>.craft</c> and <c>.sfs</c> in the install: each inventory module, anywhere in the tree, reads and writes back node for node.</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_crafts_and_saves_round_trip_node_for_node()
    {
        var root = KspCorpus.InstallRootRequired;

        var files = Directory.EnumerateFiles(root, "*.craft", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "*.sfs", SearchOption.AllDirectories))
            .OrderBy(p => p, StringComparer.Ordinal).ToList();
        int filesWithModule = 0, modules = 0, modulesWithItems = 0, items = 0, malformed = 0, itemsWithUnknown = 0, moduleMismatch = 0, parseFailed = 0, fileMismatch = 0;
        int filesWithItems = 0, rosterNodes = 0, qtyAbove1 = 0, withInventoryKey = 0, withStackAmounts = 0, withSnapshot = 0;
        var names = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var unknown = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in files)
        {
            string text;
            try { text = File.ReadAllText(path); } catch { continue; }
            var parsed = ConfigParser.Parse(text);
            if (!parsed.Success || parsed.File == null) { parseFailed++; continue; }
            var any = false;
            var fileHasItems = false;
            foreach (var top in parsed.File.Nodes)
                foreach (var node in Walk(top))
                {
                    if (!InventoryModuleState.IsContainer(node)) continue;
                    var state = InventoryModuleState.TryRead(node)!;
                    any = true; modules++;
                    if (node.Name == InventoryModuleState.RosterNodeName) rosterNodes++;
                    if (state.Stored.Count > 0) { modulesWithItems++; fileHasItems = true; }
                    if (state.InventoryKey != null) withInventoryKey++;
                    if (node.Nodes.Any(n => n.Name == "STACKAMOUNTS")) withStackAmounts++;
                    if (!ConfigTreeEquality.Equals(node, state.ToNode())) moduleMismatch++;
                    foreach (var item in state.Stored)
                    {
                        items++;
                        if (!item.IsWellFormed) malformed++;
                        if (item.Quantity > 1) qtyAbove1++;
                        if (item.Snapshot != null) withSnapshot++;
                        var u = item.UnknownKeys.ToList();
                        if (u.Count > 0) itemsWithUnknown++;
                        foreach (var k in u) unknown[k] = unknown.GetValueOrDefault(k) + 1;
                        names[item.PartName] = names.GetValueOrDefault(item.PartName) + 1;
                    }
                }
            if (!any) continue;
            filesWithModule++;
            if (fileHasItems) filesWithItems++;
            var again = ConfigParser.Parse(ConfigWriter.WriteToString(parsed.File));
            if (!again.Success || again.File == null || !ConfigTreeEquality.Equals(parsed.File, again.File)) fileMismatch++;
        }

        _out.WriteLine($"{files.Count} craft and save files; parse failures {parseFailed}; files with ModuleInventoryPart {filesWithModule}");
        _out.WriteLine($"inventory containers {modules} (roster INVENTORY nodes {rosterNodes};with items {modulesWithItems}, with inventory key {withInventoryKey}, with STACKAMOUNTS {withStackAmounts}); node-for-node mismatches {moduleMismatch}; files whose text round trip differs {fileMismatch}");
        _out.WriteLine($"STOREDPART nodes {items}: malformed {malformed}, with PART snapshot {withSnapshot}, quantity above 1: {qtyAbove1}, with unknown keys {itemsWithUnknown} ({string.Join(", ", unknown.Select(kv => $"{kv.Key} x{kv.Value}"))})");
        _out.WriteLine("parts stored: " + string.Join(", ", names.Select(kv => $"{kv.Key} x{kv.Value}")));

        _out.WriteLine($"files that hold at least one STOREDPART node: {filesWithItems}");

        // Denominators first measured on the reference install: 92 files hold an inventory container, 45 hold at least one item;
        // 3,700 STOREDPART nodes, all in the roster's INVENTORY nodes (1,850). Nearly all of these files are the owner's
        // saves/ folder, which grows as the owner plays (plan 512: 115 files by 2026-10-22), so the census is a floor.
        Assert.True(filesWithModule >= 92, $"{filesWithModule} files with a container");
        Assert.True(filesWithItems >= 45, $"{filesWithItems} files with items");
        Assert.True(items >= 3700, $"{items} stored parts");
        Assert.True(rosterNodes >= 1850, $"{rosterNodes} roster inventory nodes");
        Assert.Equal(0, qtyAbove1);
        Assert.Equal(0, itemsWithUnknown);
        Assert.Equal(0, parseFailed);
        Assert.Equal(0, moduleMismatch);
        Assert.Equal(0, fileMismatch);
        Assert.Equal(0, malformed);
        Assert.Equal(items, withSnapshot);
        Assert.True(filesWithModule > 0 && items > 0);
    }
}
