// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using UnityEngine;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2132: a KIS container's inventory in the editor (the SEQ-9's, which KIS's patch adds to a stock part). The part's "Inventory" button is a module event marked
/// <c>guiActiveEditor</c>; it opens the module's own window; a part dropped on that window goes through the module's own add, the nodes it saves are the craft's, and
/// the window stays open when the craft is rebuilt from them. Run through KIS's own DLL (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KisEditorContainerTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KIS", "KAS" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public KisEditorContainerTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static Periapsis.Data.Parts.PartCatalogue Catalogue() =>
        (_data = InstallDataCache.For(ModTier.RootRequired(Needs),r => BootstrapData.Fresh(r, parallel: false))).Parts.OrThrow().Value!;

    private static ExternalEditorCraft Craft(Periapsis.Data.Parts.PartDefinition def, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? kept) =>
        new("T", false, new[] { new ExternalEditorCraftPart("e0", def, -1, kept) })
        {
            DefinitionOf = name => Catalogue().TryGet(name, out var d) ? d : null,
        };

    private static NativeModuleProvider NewProvider(List<string> exceptions) =>
        new(CorpusCopy.Content("KIS", "KAS"), CorpusCopy.Folders(new[] { "KIS", "KAS" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(string.Join(" | ", t.Split('\n').Take(3).Select(l => l.Trim()))); },
        };

    [ModFact("KIS", "KAS")]
    public void The_containers_inventory_button_opens_its_window_and_a_dropped_part_goes_into_it_and_stays_across_a_rebuild()
    {
        var exceptions = new List<string>();
        var p = NewProvider(exceptions);
        IExternalModuleProvider provider = p;
        ExternalModules.Provider = p;
        p.EnterScene(ExternalScene.Editor);
        var catalogue = Catalogue();
        var container = catalogue.TryGet("cargoContainer", out var c) ? c! : throw new Exception("no cargoContainer");
        var item = catalogue.TryGet("kis_concreteBase1", out var b) ? b! : throw new Exception("no kis_concreteBase1");
        provider.SupplyEditorCraft(Craft(container, null));

        // The part's window has the module's own button.
        var events = ExternalModules.EditorEvents("e0");
        _out.WriteLine("editor events: " + string.Join(", ", events.Select(e => e.Id + "=" + e.Label)));
        var toggle = Assert.Single(events, e => e.Name == "ToggleInventoryEvent");
        Assert.Equal("ModuleKISInventory", toggle.Module);
        // Negative controls: an event the module does not offer in the editor, and a part that is not there, are refused.
        Assert.NotNull(ExternalModules.EditorInvokeEvent("e0", toggle.Id.Split(':')[0] + ":e:NoSuchEvent"));
        Assert.NotNull(ExternalModules.EditorInvokeEvent("nope", toggle.Id));
        Assert.Empty(ExternalModules.EditorEvents("nope"));

        // No window before the press, a KIS window of the container after it.
        Assert.DoesNotContain(provider.GuiWindows(), w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
        Assert.Null(ExternalModules.EditorInvokeEvent("e0", toggle.Id));
        p.SceneStep(0.05);
        var window = provider.GuiWindows().FirstOrDefault(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
        Assert.NotNull(window);
        _out.WriteLine($"window {window!.Owner}|{window.Id} {window.Width}x{window.Height} elements {window.Elements.Count}");
        Assert.Equal("e0", ExternalModules.EditorInventoryPartOfWindow(window.Owner, window.Id));
        Assert.Null(ExternalModules.EditorInventoryPartOfWindow(window.Owner, window.Id + 1)); // another window is not the container's
        Assert.Null(ExternalModules.EditorInventoryPartOfWindow("FAR.Window", window.Id));

        // The drop: the module's own add. Refused where the part has no inventory (negative control), taken in the container.
        var noInventory = catalogue.TryGet("mk1pod_v2", out var pod) ? pod! : throw new Exception("no pod");
        provider.SupplyEditorCraft(new ExternalEditorCraft("T", false, new[]
        {
            new ExternalEditorCraftPart("e0", container, -1, null), new ExternalEditorCraftPart("e1", noInventory, 0, null),
        }));
        Assert.Null(ExternalModules.EditorPutIntoInventory("e1", item, null, out var none));
        Assert.NotNull(none);
        var kept = ExternalModules.EditorPutIntoInventory("e0", item, null, out var error);
        Assert.True(kept is not null, "refused: " + error);
        var written = string.Join("\n", kept!.Select(n => n.Name + ":" + string.Join(",", n.Nodes.Select(x => x.Name))));
        _out.WriteLine("kept nodes: " + written);
        Assert.Contains(kept!, n => n.GetValues("name") is { Count: > 0 } v && v[0] == "ModuleKISInventory" && n.Nodes.Any(x => x.Name == "ITEM"));

        // The craft is rebuilt from the kept nodes (the draft changed): the item is there, and the window the player had open is open again.
        provider.SupplyEditorCraft(Craft(container, kept));
        p.SceneStep(0.05);
        var items = ExternalModules.EditorItems(container, kept);
        _out.WriteLine("items after the rebuild: " + string.Join(", ", items));
        Assert.Equal(new[] { "0=kis_concreteBase1" }, items);
        var again = provider.GuiWindows().FirstOrDefault(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
        Assert.NotNull(again);
        Assert.Equal("e0", ExternalModules.EditorInventoryPartOfWindow(again!.Owner, again.Id));
        // Plan 2198: an item's icon (a camera's picture of the item's part model) names the part it shows, so the head draws the editor's picture of it.
        var shown = again.Elements.Where(e => e.Kind == ExternalGuiKind.Texture && e.TextureName.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal))
            .Select(e => ExternalTextures.PartOf(e.TextureName)).ToList();
        _out.WriteLine("icon parts: " + string.Join(", ", shown.Select(s => s ?? "-")));
        Assert.Contains("kis_concreteBase1", shown);
        foreach (var e in exceptions)
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
    }

    [ModFact("KIS", "KAS")]
    public void The_inventory_button_opens_the_window_of_a_container_that_already_holds_an_item_from_a_saved_craft()
    {
        var catalogue = Catalogue();
        var container = catalogue.TryGet("cargoContainer", out var c) ? c! : throw new Exception("no cargoContainer");
        var item = catalogue.TryGet("kis_concreteBase1", out var b) ? b! : throw new Exception("no kis_concreteBase1");
        // The craft is saved by one session ...
        IReadOnlyList<Periapsis.Data.Config.ConfigNode>? kept;
        {
            var first = NewProvider(new List<string>());
            ExternalModules.Provider = first;
            first.EnterScene(ExternalScene.Editor);
            ((IExternalModuleProvider)first).SupplyEditorCraft(Craft(container, null));
            kept = ExternalModules.EditorPutIntoInventory("e0", item, null, out var err);
            Assert.True(kept is not null, "refused: " + err);
        }
        // ... and opened by another (a fresh world: the item's part was never built there), the player presses the button, twice.
        var exceptions = new List<string>();
        var p = NewProvider(exceptions);
        IExternalModuleProvider provider = p;
        ExternalModules.Provider = p;
        p.EnterScene(ExternalScene.Editor);
        provider.SupplyEditorCraft(Craft(container, kept));
        var toggle = Assert.Single(ExternalModules.EditorEvents("e0"), e => e.Name == "ToggleInventoryEvent");
        Assert.Null(ExternalModules.EditorInvokeEvent("e0", toggle.Id));
        p.SceneStep(0.05);
        var window = provider.GuiWindows().FirstOrDefault(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
        foreach (var e in exceptions)
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
        Assert.NotNull(window);
        Assert.Equal("e0", ExternalModules.EditorInventoryPartOfWindow(window!.Owner, window.Id));
        // Pressed again it closes (negative control: the press does something each time), and a third press opens it again.
        Assert.Null(ExternalModules.EditorInvokeEvent("e0", toggle.Id));
        p.SceneStep(0.05);
        Assert.DoesNotContain(provider.GuiWindows(), w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
        Assert.Null(ExternalModules.EditorInvokeEvent("e0", toggle.Id));
        p.SceneStep(0.05);
        Assert.Contains(provider.GuiWindows(), w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal));
        Assert.Empty(exceptions);
    }

    private static Periapsis.ModHost.Native.Gui.GuiWindow KisWindow(IExternalModuleProvider provider) =>
        Periapsis.ModHost.Native.Gui.GuiRecorder.LastFrame.First(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal) && w.Id != Periapsis.ModHost.Native.Gui.GuiRecorder.ScreenWindowId);

    private static string Texts(Periapsis.ModHost.Native.Gui.GuiWindow w) => string.Join(" | ", w.Elements.Select(e => e.Text).Where(t => !string.IsNullOrEmpty(t)));

    [ModFact("KIS", "KAS")]
    public void The_reopened_window_keeps_its_rect_and_shows_the_items_volume_and_mass()
    {
        var exceptions = new List<string>();
        var p = NewProvider(exceptions);
        IExternalModuleProvider provider = p;
        ExternalModules.Provider = p;
        p.EnterScene(ExternalScene.Editor);
        var catalogue = Catalogue();
        var container = catalogue.TryGet("cargoContainer", out var c) ? c! : throw new Exception("no cargoContainer");
        var item = catalogue.TryGet("kis_concreteBase1", out var b) ? b! : throw new Exception("no kis_concreteBase1");
        provider.SupplyEditorCraft(Craft(container, null));
        var toggle = Assert.Single(ExternalModules.EditorEvents("e0"), e => e.Name == "ToggleInventoryEvent");
        Assert.Null(ExternalModules.EditorInvokeEvent("e0", toggle.Id));
        p.SceneStep(0.05);
        var before = KisWindow(provider);
        var beforeText = Texts(before); // the elements are pooled: read them now
        _out.WriteLine($"first {before.X},{before.Y} {before.Width}x{before.Height}: {beforeText}");
        // The player drags the window.
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Move, "", 211, 137, WindowId: before.Id, Owner: before.Owner));
        p.SceneStep(0.05);
        var moved = KisWindow(provider);
        _out.WriteLine($"moved {moved.X},{moved.Y} {moved.Width}x{moved.Height}");
        Assert.True(Math.Abs(moved.X - before.X) > 50 || Math.Abs(moved.Y - before.Y) > 50, "the drag moved nothing");

        var kept = ExternalModules.EditorPutIntoInventory("e0", item, null, out var error);
        Assert.True(kept is not null, "refused: " + error);
        provider.SupplyEditorCraft(Craft(container, kept));
        p.SceneStep(0.05);
        var after = KisWindow(provider);
        _out.WriteLine($"after {after.X},{after.Y} {after.Width}x{after.Height}: {Texts(after)}");
        // The window shows the contents' volume, mass and cost after the item went in; before it, none (negative control: the readout does change).
        Assert.Contains("Volume: 0 L / 650 L", beforeText);
        Assert.Contains("Mass: 150 kg", beforeText);
        var volume = double.Parse(System.Text.RegularExpressions.Regex.Match(Texts(after), @"Volume: (\d+) L / 650 L").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(volume, 380, 420); // the item's bounds 0.9 x 0.5 x 0.9 m, in litres
        Assert.Contains("Mass: 450 kg", Texts(after)); // the container's 150 kg and the item's 300 kg
        Assert.Contains("Cost: √ 900.00", Texts(after)); // the container's own 600 (its loader entry's cost) and the item's 300, as the flight's window shows
        Assert.Contains("Cost: √ 600.00", beforeText);
        // The craft's mass carries the item (the editor's and the launch's weight come from this answer).
        Assert.Equal(0.15, ExternalModules.PartScale(container, null)!.MassTonnes, 4);
        Assert.Equal(0.45, ExternalModules.PartScale(container, kept)!.MassTonnes, 4);
        Assert.Equal(moved.X, after.X, 2);
        Assert.Equal(moved.Y, after.Y, 2);
        Assert.Equal(moved.Width, after.Width, 2);
        Assert.Equal(moved.Height, after.Height, 2);
        foreach (var e in exceptions)
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
    }

    [ModFact("KIS", "KAS")]
    public void A_full_inventory_refuses_the_dropped_part()
    {
        var exceptions = new List<string>();
        var p = NewProvider(exceptions);
        IExternalModuleProvider provider = p;
        ExternalModules.Provider = p;
        p.EnterScene(ExternalScene.Editor);
        var catalogue = Catalogue();
        var container = catalogue.TryGet("cargoContainer", out var c) ? c! : throw new Exception("no cargoContainer");
        var item = catalogue.TryGet("kis_concreteBase1", out var b) ? b! : throw new Exception("no kis_concreteBase1");
        provider.SupplyEditorCraft(Craft(container, null));
        IReadOnlyList<Periapsis.Data.Config.ConfigNode>? kept = null;
        var taken = 0;
        string? last = null;
        for (var i = 0; i < 40; i++)
        {
            var next = ExternalModules.EditorPutIntoInventory("e0", item, kept, out last);
            if (next is null)
                break;
            kept = next;
            taken++;
            provider.SupplyEditorCraft(Craft(container, kept));
        }
        _out.WriteLine($"taken {taken} before the refusal: {last}");
        Assert.InRange(taken, 1, 39);
        Assert.NotNull(last);
        Assert.Equal(taken, ExternalModules.EditorItems(container, kept).Count);
    }
}
