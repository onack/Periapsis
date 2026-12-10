// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1931: an editor add of an item to a container goes through the provider's <see cref="IExternalModuleProvider.EditorAddItem"/>, and the craft keeps
/// the nodes that come back in place of the container's own inventory node; its other kept nodes stay. With no provider the add is refused, and the items
/// read back are the provider's.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class ExternalEditorItemTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    [Fact]
    public void WithoutAProviderTheAddIsRefused()
    {
        ExternalModules.Provider = null;

        var kept = ExternalModules.AddEditorItem(null!, null, null!, 0, out var error);

        Assert.Null(kept);
        Assert.Equal("no external module provider", error);
        Assert.Empty(ExternalModules.EditorItems(null!, null));
    }

    [Fact]
    public void AddReplacesTheInventoryNodeAndKeepsTheOthers()
    {
        var provider = new InventoryProvider(new[] { "0=KIS_wrench", "2=KIS_guide" });
        ExternalModules.Provider = provider;
        var craft = new List<ConfigNode>
        {
            Module("ModuleKISInventory", ("slot", "2")),
            Module("ModuleOther", ("x", "1")),
        };

        var kept = ExternalModules.AddEditorItem(null!, craft, null!, 0, out var error);

        Assert.Null(error);
        Assert.Equal(0, provider.LastSlot);
        Assert.NotNull(kept);
        Assert.Equal(2, kept!.Count);
        var inventory = Assert.Single(kept, n => n.GetValues("name").Contains("ModuleKISInventory"));
        Assert.Equal("0", Assert.Single(inventory.GetValues("slot")));
        Assert.Single(kept, n => n.GetValues("name").Contains("ModuleOther"));

        // The items read back are the provider's.
        Assert.Equal(new[] { "0=KIS_wrench", "2=KIS_guide" }, ExternalModules.EditorItems(null!, null));
    }

    /// <summary>Plan 2132: a mod module's editor button is a row of the part window, pressing it reaches the provider with the entry's id, and nothing changes in the draft; without a provider the row is absent.</summary>
    [Fact]
    public void AModulesEditorButtonIsARowOfThePartWindowAndAPressReachesTheProvider()
    {
        const string prefix = Periapsis.Sim.Presentation.PartWindowModel.EditorActionExternalEventPrefix;
        var part = PartDefinition.Parse("PART { name = box\n mass = 1\n MODULE { name = ModuleKISInventory\n maxVolume = 650 } }");
        var draft = new Periapsis.Sim.Craft.EditorAssemblyDraft();
        var id = draft.PlaceRoot("box", part.MassTonnes);

        ExternalModules.Provider = null;
        Assert.DoesNotContain(Periapsis.Sim.Presentation.PartWindowModel.BuildEditor(draft, id, part, "Box").Actions, a => a.Id.StartsWith(prefix, StringComparison.Ordinal));
        Assert.NotNull(Periapsis.Sim.Presentation.PartWindowModel.ApplyEditor(draft, id, part, prefix + "0:e:Toggle"));

        var provider = new InventoryProvider(Array.Empty<string>());
        ExternalModules.Provider = provider;
        var row = Assert.Single(Periapsis.Sim.Presentation.PartWindowModel.BuildEditor(draft, id, part, "Box").Actions, a => a.Id.StartsWith(prefix, StringComparison.Ordinal));
        Assert.Equal("Inventory", row.Label);
        var version = draft.Version;
        Assert.Null(Periapsis.Sim.Presentation.PartWindowModel.ApplyEditor(draft, id, part, row.Id));
        Assert.Equal((id, "0:e:ToggleInventoryEvent"), provider.LastPress);
        Assert.Equal(version, draft.Version);
        // A press the provider refuses comes back as the reason.
        Assert.Equal("unknown control", Periapsis.Sim.Presentation.PartWindowModel.ApplyEditor(draft, id, part, prefix + "9:e:Nope"));
    }

    private static ConfigNode Module(string name, params (string Key, string Value)[] pairs) =>
        new("MODULE", new ConfigElement[] { new ConfigPair("name", name) }.Concat(pairs.Select(p => (ConfigElement)new ConfigPair(p.Key, p.Value))));

    /// <summary>A provider whose container supplies its inventory module: the add returns that module's node with the slot asked for.</summary>
    private sealed class InventoryProvider : IExternalModuleProvider
    {
        private readonly IReadOnlyList<string> _items;

        public InventoryProvider(IReadOnlyList<string> items) => _items = items;

        public int LastSlot { get; private set; } = -1;

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public bool SuppliesModule(string moduleName) => moduleName == "ModuleKISInventory";

        public IReadOnlyList<ConfigNode>? EditorAddItem(PartDefinition container, IReadOnlyList<ConfigNode>? craftModules, PartDefinition item, int slot,
            out string? error)
        {
            error = null;
            LastSlot = slot;
            return new[] { Module("ModuleKISInventory", ("slot", slot.ToString())) };
        }

        public IReadOnlyList<string> EditorItems(PartDefinition container, IReadOnlyList<ConfigNode>? craftModules) => _items;

        public (string PartId, string Id)? LastPress { get; private set; }

        public IReadOnlyList<ExternalControl> EditorEvents(string partId) =>
            new[] { new ExternalControl("0:e:ToggleInventoryEvent", "ModuleKISInventory", 0, "ToggleInventoryEvent", "Inventory", 0, false) };

        public string? EditorInvokeEvent(string partId, string id)
        {
            if (id != "0:e:ToggleInventoryEvent")
                return "unknown control";
            LastPress = (partId, id);
            return null;
        }
    }
}
