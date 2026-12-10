// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Inventory;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2119 (slice 8): a person with a mod's own backpack (KIS's) does not also get the stock backpack panel and the stock construction crane, and what they carried in the stock
/// slots when they stepped out moves into the mod's inventory as far as it fits. The provider is a fake that says whether the person's inventory is live and what it takes.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class ExternalPersonKitTests : IDisposable
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    public void Dispose() => ExternalModules.Provider = null;

    private sealed class KitProvider : IExternalModuleProvider
    {
        public bool Live { get; set; }

        /// <summary>True: the mod's inventory is full, it takes nothing.</summary>
        public bool Full { get; set; }

        public List<string> Given { get; } = new();

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;

        public bool PersonInventoryLive(string vesselKey) => Live;

        public bool GivePersonItem(string vesselKey, string partName)
        {
            if (Full)
                return false;
            Given.Add(partName);
            return true;
        }
    }

    /// <summary>An engineer outside who stepped out carrying one cell in the stock slots beside the chute and the jetpack; the provider was in place when they did.</summary>
    private static DemoFreePlaySession OutsideWithACell(KitProvider provider, CrewRole role = CrewRole.Engineer)
    {
        ExternalModules.Provider = provider;
        var (s, _) = EvaConstructionTests.Outside(role, session =>
        {
            var name = session.PrimaryCrew.Values.Single().Single();
            var def = session.PartDefinitionByName(DemoFreePlaySession.EvaPartName)!;
            var items = session.ItemCatalogue!;
            var holder = EditorInventory.OpenDefault(def, items)!;
            Assert.True(holder.Items.TryAdd(items.Get("test.cell")!.Value).Ok);
            session.World.Roster.Update(name, m => m.WithNode(RosterInventory.ToRosterNode(holder)));
        });
        return s;
    }

    [Fact]
    public void With_a_live_mod_inventory_the_crane_is_refused_and_the_loose_stock_item_moves_into_it()
    {
        var provider = new KitProvider();
        var s = OutsideWithACell(provider);
        provider.Live = true; // the provider has made the person's stand-in part and its inventory
        EvaConstructionTests.Run(s, 0.5);

        Assert.True(s.PersonUsesExternalInventory);
        var why = s.ConstructionRefusal();
        Assert.NotNull(why);
        Assert.Contains("mod", why!);
        Assert.False(s.ConstructionMode);
        Assert.Equal(why, s.SetConstructionMode(true));
        // The cell went to the mod's inventory and left the stock slots (the chute and jetpack are never moved: the install-backed harness check reads that).
        Assert.Equal(new[] { "test.cell" }, provider.Given);
        Assert.Equal(0, s.CarriedCount("test.cell"));
        // The stock panel holds nothing the player needs to see, so it is not shown.
        Assert.Null(s.CarriedRow());
        Assert.Null(s.InventoryRowOf(P, s.World.Vessels[P].AssemblyParts![0].PartInstanceId));
    }

    [Fact]
    public void An_item_the_mod_inventory_does_not_take_stays_in_the_stock_slots_and_the_panel_shows_it()
    {
        var provider = new KitProvider { Full = true };
        var s = OutsideWithACell(provider);
        provider.Live = true;
        EvaConstructionTests.Run(s, 0.5);

        Assert.True(s.PersonUsesExternalInventory);
        Assert.Empty(provider.Given);
        Assert.Equal(1, s.CarriedCount("test.cell"));
        Assert.NotNull(s.CarriedRow()); // the cell is still there to see
        Assert.NotNull(s.ConstructionRefusal()); // the crane stays off either way
    }

    [Fact]
    public void A_person_who_got_no_mod_inventory_in_thirty_seconds_keeps_the_stock_items_and_nothing_moves_later()
    {
        var provider = new KitProvider();
        var s = OutsideWithACell(provider);
        // Without a live mod inventory the stock backpack and the crane work as before, and nothing moves.
        EvaConstructionTests.Run(s, 0.5);
        Assert.False(s.PersonUsesExternalInventory);
        Assert.Null(s.ConstructionRefusal());
        Assert.NotNull(s.CarriedRow());
        Assert.Equal(1, s.CarriedCount("test.cell"));
        Assert.Empty(provider.Given);

        EvaConstructionTests.Run(s, 31.0);
        provider.Live = true; // too late: the queue was dropped
        EvaConstructionTests.Run(s, 0.5);
        Assert.Empty(provider.Given);
        Assert.Equal(1, s.CarriedCount("test.cell"));
    }
}
