// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Physics;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 1934: KIS's flight inventory, the game's own calls. A container's items are read from its inventory's <c>items</c> dictionary. An item is taken out
/// of the container with <c>KIS_Item.Drop(Part)</c>, the call the item's context menu makes (<c>ModuleKISInventory.GuiContextMenu</c>): it removes one from the
/// stack and makes the dropped part with <c>KIS_Shared.CreatePart</c>. A dropped part is stored back with the pick-up's own release path: the part is the
/// static <c>KISAddonPickup.draggedPart</c> (what a grab sets) and the container runs <c>PutDraggedItemIntoEmptySlot()</c>, which adds the item and has the
/// part consumed from the scene. All of it goes through reflection on the mod's own DLL (the test project does not reference KIS).
/// Plan 1937: the snapshot KIS makes for the dropped part is loaded by <c>ProtoPartSnapshot.Load</c>, which the host answers with a full stand-in part of the
/// item (<see cref="MakeDroppedPart"/>). The drop's exceptions are rethrown into the guard, which logs them into the digest, and a refused drop puts the item
/// back in its slot. The harness bridges the stand-in part to a sim vessel and back.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>Plan 1934: the parts the last <see cref="KisFlightDrop"/> made (the pick-back puts the first one that is still alive back).</summary>
    private readonly List<Part> _kisDroppedParts = new();

    /// <summary>Plan 1937: the hosts of the parts the drops made (kept until the pick-back, which removes them).</summary>
    private readonly List<NativePartHost> _kisDroppedHosts = new();

    private const System.Reflection.BindingFlags AnyInstance = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

    /// <summary>Plan 1934: the flight part with <paramref name="partId"/> that carries a KIS inventory module, or null.</summary>
    private NativePart? KisInventoryPart(string partId) =>
        _parts.FirstOrDefault(p => p.PartId == partId && p.Host.Modules.Any(m => m.Module.GetType().Name == "ModuleKISInventory"));

    /// <summary>
    /// A flight part's <c>mass</c> (tonnes) is its prefab mass plus what its mass modifiers add, as the original's per-tick mass update keeps it, and KIS's inventory window
    /// shows that number: the stand-in was built once with the config's mass, so a container's window read 150 kg with 300 kg inside (the editor's part has the sum, plan 1868).
    /// Only the parts with a KIS inventory are kept so; the list of them is found again when a part comes or goes, and a step writes a value only when it changed.
    /// </summary>
    private void RefreshKisPartMass()
    {
        if (_kisPartsVersion != _partsVersion)
        {
            _kisParts = KisLoaded() ? _parts.Where(p => p.Host.Part != null && KisInventoryOf(p) is not null).ToList() : new List<NativePart>();
            _kisPartsVersion = _partsVersion;
            if (_kisModuleBaselineKg.Count > 0)
            {
                var alive = _kisParts.ToHashSet();
                foreach (var gone in _kisModuleBaselineKg.Keys.Where(k => !alive.Contains(k)).ToList())
                {
                    _kisModuleBaselineKg.Remove(gone);
                    _kisModuleReportedKg.Remove(gone);
                }
            }
        }
        foreach (var owner in _kisParts)
        {
            var part = owner.Host.Part;
            if (part == null)
                continue;
            var modifierTonnes = 0f;
            _world!.Runtime.Guard(() => modifierTonnes = part.GetModuleMass(part.prefabMass));
            var massTonnes = part.prefabMass + modifierTonnes;
            if (System.Math.Abs(massTonnes - part.mass) > 1e-6f)
                part.mass = massTonnes;
            // Plan 2119 (slice 8): what the contents weigh now against what they weighed when the part was first seen (the sim built the craft with that) goes to the
            // flight, which adds the difference to the part's mass; one comparison per KIS part, a change is listed once.
            var kg = Periapsis.Sim.Units.MassUnits.TonnesToKg(modifierTonnes);
            if (!_kisModuleBaselineKg.TryGetValue(owner, out var baseline))
                _kisModuleBaselineKg[owner] = baseline = kg;
            var delta = kg - baseline;
            if (System.Math.Abs(delta - _kisModuleReportedKg.GetValueOrDefault(owner)) > 1e-3)
            {
                _kisModuleReportedKg[owner] = delta;
                _partMassChanges[(owner.VesselKey, owner.PartId)] = delta;
            }
        }
    }

    /// <summary>
    /// Plan 2333: a part whose modules' mass in flight differs from what the sim built it with. The sim's build reads a part's module mass from a throwaway
    /// editor part (<see cref="PartScale"/>), alone; a module whose mass depends on the parts around it (a procedural fairing side, shaped around its payload)
    /// gives nothing there, and the side flew at its config's 0.1 kg. Every tenth step, each flight part with a mass modifier (other than a KIS container,
    /// kept above) compares its modules' mass now with that throwaway's, and a difference goes to the flight as a mass change.
    /// </summary>
    private void RefreshModuleMass()
    {
        if (++_moduleMassTick % 10 != 1)
            return;
        if (_moduleMassPartsVersion != _partsVersion)
        {
            _moduleMassParts = _parts.Where(p => p.Host.Part != null && p.Host.Modules.Any(m => m.Module is IPartMassModifier) && KisInventoryOf(p) is null).ToList();
            _moduleMassPartsVersion = _partsVersion;
            var alive = _moduleMassParts.ToHashSet();
            foreach (var gone in _moduleMassBaselineKg.Keys.Where(k => !alive.Contains(k)).ToList())
            {
                _moduleMassBaselineKg.Remove(gone);
                _moduleMassReportedKg.Remove(gone);
            }
        }
        foreach (var owner in _moduleMassParts)
        {
            var part = owner.Host.Part;
            if (part == null)
                continue;
            if (!_moduleMassBaselineKg.TryGetValue(owner, out var baseline))
            {
                baseline = 0;
                if (_flightParts.TryGetValue((owner.VesselKey, owner.PartId), out var flight) && PartScale(flight.Request.Definition, flight.Request.CraftModules) is { } scale)
                    baseline = Periapsis.Sim.Units.MassUnits.TonnesToKg(scale.MassTonnes - (flight.Request.Definition.MassTonnes ?? part.prefabMass));
                _moduleMassBaselineKg[owner] = baseline;
            }
            var modifierTonnes = 0f;
            _world!.Runtime.Guard(() => modifierTonnes = part.GetModuleMass(part.prefabMass));
            var delta = Periapsis.Sim.Units.MassUnits.TonnesToKg(modifierTonnes) - baseline;
            if (System.Math.Abs(delta - _moduleMassReportedKg.GetValueOrDefault(owner)) > 1e-3)
            {
                _moduleMassReportedKg[owner] = delta;
                _partMassChanges[(owner.VesselKey, owner.PartId)] = delta;
            }
        }
    }

    private int _moduleMassTick;
    private int _moduleMassPartsVersion = -1;
    private List<NativePart> _moduleMassParts = new();
    private readonly Dictionary<NativePart, double> _moduleMassBaselineKg = new();
    private readonly Dictionary<NativePart, double> _moduleMassReportedKg = new();

    /// <summary>The module mass (kg) of each KIS part when it was first seen, what the sim's build holds; the last change reported to the flight; the changes not yet taken.</summary>
    private readonly Dictionary<NativePart, double> _kisModuleBaselineKg = new();
    private readonly Dictionary<NativePart, double> _kisModuleReportedKg = new();
    private readonly Dictionary<(string VesselKey, string PartId), double> _partMassChanges = new();

    /// <inheritdoc />
    public IReadOnlyList<Periapsis.Sim.World.ExternalPartMassChange> TakePartMassChanges()
    {
        if (_partMassChanges.Count == 0)
            return Array.Empty<Periapsis.Sim.World.ExternalPartMassChange>();
        var taken = _partMassChanges.Select(c => new Periapsis.Sim.World.ExternalPartMassChange(c.Key.VesselKey, c.Key.PartId, c.Value)).ToList();
        _partMassChanges.Clear();
        return taken;
    }

    private static PartModule? KisInventoryOf(NativePart owner) =>
        owner.Host.Modules.Select(m => m.Module).FirstOrDefault(m => m.GetType().Name == "ModuleKISInventory");

    private static System.Collections.IDictionary? KisItemsOf(PartModule inventory) =>
        inventory.GetType().GetField("items", AnyInstance)?.GetValue(inventory) as System.Collections.IDictionary;

    /// <summary>Plan 1937: the part name of an item (its <c>availablePart</c>), or "?".</summary>
    private static string KisItemName(object item) =>
        item.GetType().GetField("availablePart", AnyInstance)?.GetValue(item) is AvailablePart part ? part.name : "?";

    /// <summary>Plan 2119 (slice 8, for the harness): takes the first item named <paramref name="partName"/> out of a flight KIS inventory (the slot is emptied). False when there is none.</summary>
    public bool KisFlightTakeOut(string partId, string partName)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory || KisItemsOf(inventory) is not { } items)
            return false;
        foreach (System.Collections.DictionaryEntry entry in items)
        {
            if (KisItemName(entry.Value!) != partName)
                continue;
            items.Remove(entry.Key);
            inventory.GetType().GetMethod("RefreshContents", AnyInstance)?.Invoke(inventory, null);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Harness (plan 2136): puts one item of <paramref name="definition"/> into the first free slot of a flight KIS inventory through KIS's own AddItem (the state the
    /// player reaches by moving the item in from a container). Returns the slot, or -1 when there is no such inventory, prefab or free slot.
    /// </summary>
    public int KisFlightGiveItem(string partId, PartDefinition definition, bool ignoreVolume = false)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory || KisItemsOf(inventory) is not { } items)
            return -1;
        using var installScope = new InstallFolderScope(_installRoot);
        var partName = definition.Name;
        // The loader's list names a part with underscores where the config has dots (plan 1908): a part named KAS.JS1 is listed as KAS_JS1.
        AvailablePart? Listed() => PartLoader.getPartInfoByName(partName) ?? PartLoader.getPartInfoByName(partName.Replace('.', '_'));
        if (Listed() is not { partPrefab: { } known } || NativePartHost.IsLightPrefab(known))
            WithEditorPart(definition, null, _ => { }); // the full prefab, as a saved item gets one (EnsureSavedItemPrefabs)
        var prefab = Listed()?.partPrefab;
        if (prefab == null)
        {
            KisFlightGiveNote = $"no prefab for {partName}";
            return -1;
        }
        var slot = 0;
        while (items.Contains(slot))
            slot++;
        var add = inventory.GetType().GetMethod("AddItem", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null,
            new[] { typeof(Part), typeof(int), typeof(int) }, null);
        if (add is null || (!ignoreVolume && !KisVolumeAllows(inventory, prefab)))
        {
            KisFlightGiveNote = add is null ? "no AddItem(Part,int,int)" : "KIS's volume rule refused " + partName;
            return -1;
        }
        _world!.Runtime.Guard(() => add.Invoke(inventory, new object[] { prefab, 1, slot }));
        KisFlightGiveNote = items.Contains(slot) ? "added" : "AddItem did not add " + partName;
        return items.Contains(slot) ? slot : -1;
    }

    /// <summary>Harness (diagnostic): why the last <see cref="KisFlightGiveItem"/> did or did not add its item.</summary>
    public string KisFlightGiveNote { get; private set; } = "";

    /// <summary>Plan 1934: the items of a flight KIS container as "slot=part name", sorted. Reads only.</summary>
    public IReadOnlyList<string> KisFlightItems(string partId)
    {
        var lines = new List<string>();
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory || KisItemsOf(inventory) is not { } items)
            return lines;
        foreach (System.Collections.DictionaryEntry entry in items)
            lines.Add(entry.Key + "=" + KisItemName(entry.Value!));
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    /// <summary>The number of items of part <paramref name="partName"/> a flight KIS container holds, its stacks' quantities summed (a stack of two counts two). Reads only.</summary>
    public int KisFlightItemCount(string partId, string partName)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory || KisItemsOf(inventory) is not { } items)
            return 0;
        var total = 0;
        foreach (System.Collections.DictionaryEntry entry in items)
            if (KisItemName(entry.Value!) == partName)
                total += entry.Value!.GetType().GetProperty("quantity", AnyInstance)?.GetValue(entry.Value) is int q ? q : 1;
        return total;
    }

    /// <summary>Plan 1937: the names of the parts in the list of the container's vessel (a destroyed one is marked), for the harness. Reads only.</summary>
    public IReadOnlyList<string> KisFlightVesselParts(string partId)
    {
        var names = new List<string>();
        if (KisInventoryPart(partId) is not { } owner || owner.Host.Part.vessel is not { } vessel)
            return names;
        foreach (var part in vessel.parts)
            names.Add(part == null ? "destroyed" : part.name);
        return names;
    }

    /// <summary>Plan 1934: the parts of the vessel of <paramref name="owner"/>, by identity (a dropped part is found by the difference of two snapshots).</summary>
    private static HashSet<Part> PartsOf(NativePart owner) =>
        owner.Host.Part.vessel is { } vessel ? vessel.parts.ToHashSet() : new HashSet<Part>();

    /// <summary>
    /// Plan 1937: the stand-in part of an item a drop makes: a full instance of <paramref name="definition"/> (its modules, model and colliders) on
    /// <paramref name="vessel"/>, the container's vessel. Called by <c>ProtoPartSnapshot.Load</c> during KIS's <c>CreatePart</c>; KIS adds the part to the
    /// vessel's list itself.
    /// </summary>
    private Part MakeDroppedPart(PartDefinition definition, Vessel vessel, uint flightId)
    {
        var host = MakeDroppedHost(definition, vessel, flightId);
        _kisDroppedHosts.Add(host);
        return host.Part;
    }

    /// <summary>Plan 2119 (slice 4): the host of <see cref="MakeDroppedPart"/>, kept by no list (the caller owns it).</summary>
    private NativePartHost MakeDroppedHost(PartDefinition definition, Vessel vessel, uint flightId)
    {
        var host = NativePartHost.Create(_world!, definition, n => ResolveWithCompanions(n), flightId, Clips(definition), PartModule.StartState.Landed, null,
            vessel, ModelRoots(definition));
        // An instance's AvailablePart is the loader's entry (its partConfig is what KIS reads: GetResources, CheckItemStackable). The instance is not the
        // entry's prefab, so NativePartHost leaves it the empty one.
        if (PartLoader.getPartInfoByName(definition.Name.Replace('.', '_')) is { } entry)
            host.Part.partInfo = entry;
        return host;
    }

    /// <summary>
    /// Plan 1934: takes the item in <paramref name="slot"/> of a flight KIS container out with KIS's own <c>KIS_Item.Drop(Part)</c> (null: the container's
    /// part, as the context menu passes it). <paramref name="definitionOf"/> gives the item's part definition (a drop without one is refused before KIS
    /// removes anything). Returns null when it was dropped, else why not, and then the item is in its slot again. <paramref name="info"/>: the vessel's part
    /// count before and after, the new parts and the exceptions the drop logged (the guard logs them into the digest). <paramref name="itemName"/>: the
    /// dropped item's part name.
    /// </summary>
    public string? KisFlightDrop(string partId, int slot, Func<string, PartDefinition?> definitionOf, out string info, out string? itemName, bool forceRefusal = false)
    {
        info = "";
        itemName = null;
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return "no KIS inventory on " + partId;
        if (KisItemsOf(inventory) is not { } items || !items.Contains(slot))
            return "no item in slot " + slot;
        var item = items[slot]!;
        itemName = KisItemName(item);
        if (definitionOf(itemName) is not { } definition)
            return "no part definition for " + itemName + " (nothing dropped)";
        var drop = item.GetType().GetMethod("Drop", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null, new[] { typeof(Part) }, null);
        if (drop is null)
            return "no Drop(Part) on KIS_Item";
        // An item in a container has no EVA transform (KIS sets it when the item is equipped to a kerbal), and Drop reads its rotation. The container's part
        // stands in for the hand: the dropped part then lands at the container, near the craft [H].
        var evaField = item.GetType().GetField("evaTransform", AnyInstance);
        if (evaField is not null && evaField.GetValue(item) == null)
            evaField.SetValue(item, owner.Host.Part.transform);
        var quantity = item.GetType().GetProperty("quantity", AnyInstance) ?? throw new InvalidOperationException("no quantity on KIS_Item");
        var quantityBefore = quantity.GetValue(item);
        var before = PartsOf(owner);
        var threw = Digest.Total;
        string? refused = null;
        Exception? thrown = null;
        // KIS names the snapshot's flight id before it loads the snapshot: the stand-in part takes that id.
        // Plan 1942: forceRefusal makes the load throw, so KIS's CreatePart fails after the item left its stack (the refusal the rollback answers).
        ProtoPartSnapshot.LoadHook = (snapshot, vessel) => forceRefusal
            ? throw new InvalidOperationException("forced refusal (plan 1942 harness)")
            : MakeDroppedPart(definition, vessel, snapshot.flightID);
        bool ran;
        try
        {
            ran = _world!.Runtime.Guard(() =>
            {
                try
                {
                    drop.Invoke(item, new object?[] { null });
                }
                catch (System.Reflection.TargetInvocationException e)
                {
                    // Rethrown, not swallowed: the guard logs it into the digest with its trace (plan 1937).
                    thrown = e.InnerException ?? e;
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(thrown);
                }
            });
        }
        finally
        {
            ProtoPartSnapshot.LoadHook = null;
        }
        if (!ran)
        {
            refused = "threw " + thrown!.GetType().Name + ": " + thrown.Message + " at " + FaultSite(thrown) + " (in the digest)";
            RestoreItem(inventory, items, slot, item, itemName, quantity, quantityBefore);
        }
        var added = PartsOf(owner).Where(p => !before.Contains(p)).ToList();
        _kisDroppedParts.Clear();
        _kisDroppedParts.AddRange(added);
        var home = owner.Host.Part.transform.position;
        var names = string.Join(", ", added.Select(p => $"{p.name} at {Vector3.Distance(p.transform.position, home):0.00} m"));
        // KIS adds the dropped part to the container's vessel; the item is not part of the craft (the sim probe is the item, plan 1937), so it leaves the list.
        // Its host stays until the pick-back or the settle step removes it.
        var vessel = owner.Host.Part.vessel;
        // The part is in the list twice: NativePartHost.Create adds a stand-in part to its vessel, and KIS's CreatePart adds it again. Every entry goes.
        var listed = vessel?.parts.Count ?? -1;
        var addedSet = new HashSet<Part>(added);
        var removed = vessel?.parts.RemoveAll(p => addedSet.Contains(p)) ?? 0;
        vessel?.PeriapsisRefreshRoot();
        info = $"vessel parts {before.Count} -> {PartsOf(owner).Count} (list {listed}, removed {removed}, the dropped part leaves it), new [{names}], "
            + $"exceptions {Digest.Total - threw}, items {items.Count}, quantity {quantity.GetValue(item)}";
        return refused;
    }

    /// <summary>
    /// Plan 1937: a refused drop puts the item back. KIS removes one from the stack before it makes the part, so the item's quantity is set back while the item
    /// is in its slot; an item that was removed from the slot (its stack ran out) is added to the slot again from its part's prefab.
    /// </summary>
    private void RestoreItem(PartModule inventory, System.Collections.IDictionary items, int slot, object item, string itemName,
        System.Reflection.PropertyInfo quantity, object? quantityBefore)
    {
        _world!.Runtime.Guard(() =>
        {
            if (items.Contains(slot) && ReferenceEquals(items[slot], item))
            {
                quantity.SetValue(item, quantityBefore);
                inventory.GetType().GetMethod("RefreshContents", AnyInstance)?.Invoke(inventory, null);
                return;
            }
            var prefab = PartLoader.getPartInfoByName(itemName)?.partPrefab
                ?? throw new InvalidOperationException("no prefab of " + itemName + " to put the item back from");
            var add = inventory.GetType().GetMethod("AddItem", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null,
                new[] { typeof(Part), typeof(int), typeof(int) }, null)
                ?? throw new InvalidOperationException("no AddItem(Part, int, int) on the inventory");
            add.Invoke(inventory, new object[] { prefab, 1, slot });
        });
    }

    /// <summary>
    /// Plan 1934: stores the part the last drop made back in the container's inventory in <paramref name="slot"/>-free space, with the pick-up's own release
    /// path (<c>KISAddonPickup.draggedPart</c> set, then <c>ModuleKISInventory.PutDraggedItemIntoEmptySlot()</c>). Returns null when it was taken in, else
    /// why not. <paramref name="info"/>: the items before and after. Plan 1937: the host of a taken-in part is removed (KIS consumes the part from the scene).
    /// </summary>
    public string? KisFlightPickBack(string partId, out string info, string? worldPartId = null)
    {
        info = "";
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return "no KIS inventory on " + partId;
        // Plan 2119 (slice 4): a part of the flight (an item lying on the ground, the flight's own host for its vessel) is taken back by its id; without one, the part
        // the direct drop made.
        var dropped = worldPartId is null ? _kisDroppedParts.FirstOrDefault(p => p != null) : _flightParts.Values.Select(v => v.Part).FirstOrDefault(p => _linkParts.TryGetValue(p, out var id) && id.PartId == worldPartId);
        if (dropped is null)
            return "no dropped part to take back";
        var before = KisItemsOf(inventory)?.Count ?? 0;
        var threw = Digest.Total;
        var kis = NativeModLoadContext.LiveAssembly("KIS");
        var pickup = kis?.GetType("KIS.KISAddonPickup", throwOnError: false);
        var draggedPart = pickup?.GetField("draggedPart", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var put = inventory.GetType().GetMethod("PutDraggedItemIntoEmptySlot", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null, Type.EmptyTypes, null);
        if (draggedPart is null || put is null)
            return "no KISAddonPickup.draggedPart or PutDraggedItemIntoEmptySlot()";
        string? refused = null;
        Exception? thrown = null;
        var ran = _world!.Runtime.Guard(() =>
        {
            try
            {
                draggedPart.SetValue(null, dropped);
                if (put.Invoke(inventory, null) is false)
                    refused = "the inventory has no free slot or refused the part";
            }
            catch (System.Reflection.TargetInvocationException e)
            {
                thrown = e.InnerException ?? e;
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(thrown);
            }
            finally
            {
                draggedPart.SetValue(null, null);
            }
        });
        if (!ran)
            refused = "threw " + thrown!.GetType().Name + ": " + thrown.Message + " (in the digest)";
        // KIS's release is asynchronous (AsyncConsumePartFromScene, then the item is added in its callback): the count is read after a while, by the harness.
        info = $"items {before} -> {KisItemsOf(inventory)?.Count ?? 0} (at once; KIS adds the item after its consume), exceptions {Digest.Total - threw}";
        return refused;
    }

    /// <summary>Plan 1937: closes the KIS inventory window of a flight container (its <c>showGui</c> off), so a picture of the pad is not covered. Reads and sets one flag.</summary>
    public void KisFlightCloseWindow(string partId)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return;
        // The window's own toggle (the event the part button presses): setting the flag alone did not hide the window in the picture (plan 1937, run 4).
        _world!.Runtime.Guard(() =>
        {
            if (inventory.GetType().GetProperty("showGui", AnyInstance)?.GetValue(inventory) is true)
                inventory.Events["ToggleInventoryEvent"]?.Invoke();
        });
    }

    /// <summary>
    /// Plan 1942: where the last drop's part sits from its container, in the stand-in world's axes (the dropped part's position minus the container's), for the
    /// sim's drop point. Null when there is no dropped part. Reads only.
    /// </summary>
    public (float X, float Y, float Z)? KisFlightDroppedOffset(string partId)
    {
        if (KisInventoryPart(partId) is not { } owner || _kisDroppedParts.FirstOrDefault(p => p != null) is not { } dropped)
            return null;
        var d = dropped.transform.position - owner.Host.Part.transform.position;
        return (d.x, d.y, d.z);
    }

    /// <summary>
    /// Plan 1943: the last drop's rotation relative to its container, as the quaternion (x, y, z, w) of the container's world rotation taken off the dropped
    /// part's (the item's turn in the container's own frame, which the sim composes with the container's pose). Null when there is no dropped part. Reads only.
    /// </summary>
    public (float X, float Y, float Z, float W)? KisFlightDroppedRotation(string partId)
    {
        if (KisInventoryPart(partId) is not { } owner || _kisDroppedParts.FirstOrDefault(p => p != null) is not { } dropped)
            return null;
        var q = UnityEngine.Quaternion.Inverse(owner.Host.Part.transform.rotation) * dropped.transform.rotation;
        return (q.x, q.y, q.z, q.w);
    }

    /// <summary>Plan 1953 (diagnostic): the inventory's fields whose names say context or menu, with their values (an item by its part name). Reads only.</summary>
    public IReadOnlyList<string> KisFlightContextFields(string partId)
    {
        var lines = new List<string>();
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return lines;
        foreach (var f in inventory.GetType().GetFields(AnyInstance).Where(f => f.Name.Contains("ontext", StringComparison.OrdinalIgnoreCase)
            || f.Name.Contains("menu", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var v = f.GetValue(inventory);
            var text = v switch
            {
                null => "null",
                string s => "\"" + s + "\"",
                System.Collections.ICollection c => "count " + c.Count,
                _ when v.GetType().Name == "KIS_Item" => "item " + KisItemName(v),
                _ => v.ToString() ?? "?",
            };
            lines.Add(f.Name + " = " + text);
        }
        return lines;
    }

    /// <summary>
    /// Plan 1953: opens a flight KIS container's inventory window with the game's own toggle (the part button's event), when it is shut. Reads one flag.
    /// </summary>
    public void KisFlightOpenWindow(string partId)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return;
        _world!.Runtime.Guard(() =>
        {
            if (inventory.GetType().GetProperty("showGui", AnyInstance)?.GetValue(inventory) is false)
                inventory.Events["ToggleInventoryEvent"]?.Invoke();
        });
    }

    /// <summary>Plan 1953: a string field of a flight KIS container's inventory (a context-menu caption, as the game localised it), or null. Reads only.</summary>
    public string? KisFlightInventoryText(string partId, string field)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return null;
        return inventory.GetType().GetField(field, AnyInstance)?.GetValue(inventory) as string;
    }

    /// <summary>
    /// Plan 2119 (slice 4): the point on the ground <paramref name="metres"/> to the side of the person of <paramref name="partId"/> (square to the local up, on the
    /// plane the stand-in's ground answers for), in the provider's world. Null when the vessel has no ground below it. Reads only.
    /// </summary>
    public (float X, float Y, float Z)? KisFlightGroundPointNear(string partId, float metres, float bearingDegrees = 0f)
    {
        if (KisInventoryPart(partId) is not { } owner || owner.Host.Part.vessel is not { } vessel || !_groundBelow.TryGetValue(vessel, out var ground) || double.IsNaN(ground.Below))
            return null;
        var up = vessel.transform.rotation * ground.Up;
        var sideways = Vector3.right - up * Vector3.Dot(Vector3.right, up);
        if (sideways.sqrMagnitude < 1e-4f)
            sideways = Vector3.forward - up * Vector3.Dot(Vector3.forward, up);
        sideways = Quaternion.AngleAxis(bearingDegrees, up) * sideways;
        var point = vessel.transform.position - up * (float)ground.Below + sideways.normalized * metres;
        return (point.x, point.y, point.z);
    }

    /// <summary>
    /// Plan 2140 (harness): where KIS's placement preview sits against the ground the person stands on, in metres along the ground's up. Reads only: the hit KIS
    /// took (its point and collider), the ground plane <see cref="KisFlightGroundPointNear"/> uses under the person, and the lowest point of the preview's model
    /// renderers (the box of each renderer's bounds, lowest along up). Positive is above the plane; a preview sunk into the ground reads negative.
    /// </summary>
    public string KisFlightPlacement(string kerbalId)
    {
        var kis = NativeModLoadContext.LiveAssembly("KIS");
        var pointerType = kis?.GetType("KIS.KISAddonPointer", throwOnError: false);
        if (pointerType is null)
            return "no KIS pointer";
        if (pointerType.GetProperty("isRunning", AnyMember)?.GetValue(null) is not true)
            return "pointer not running";
        if (pointerType.GetField("hit", AnyMember)?.GetValue(null) is not RaycastHit hit)
            return "no hit";
        var renderers = pointerType.GetField("allModelRenderers", AnyMember)?.GetValue(null) as System.Collections.IList;
        if (KisInventoryPart(kerbalId) is not { } owner || owner.Host.Part.vessel is not { } vessel || !_groundBelow.TryGetValue(vessel, out var ground) || double.IsNaN(ground.Below))
            return "no ground under the person";
        var up = (vessel.transform.rotation * ground.Up).normalized;
        var groundHeight = Vector3.Dot(vessel.transform.position - up * (float)ground.Below, up);
        var hitHeight = Vector3.Dot(hit.point, up);
        var absUp = new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z));
        var lowest = float.PositiveInfinity;
        var lowestOverSurface = double.PositiveInfinity;
        var count = 0;
        if (renderers is not null)
            foreach (var item in renderers)
                if (item is Renderer r && r != null)
                {
                    // The lowest vertex of the mesh along up (exact: a turned box's world bounds overstate how far down it reaches).
                    var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh is { vertices.Length: > 0 })
                        foreach (var v in mesh.vertices)
                        {
                            var world = r.transform.localToWorldMatrix.MultiplyPoint3x4(v);
                            lowest = Mathf.Min(lowest, Vector3.Dot(world, up));
                            if (_surfaceHeight?.Invoke((world.x, world.y, world.z)) is double over)
                                lowestOverSurface = System.Math.Min(lowestOverSurface, over);
                        }
                    else
                        lowest = Mathf.Min(lowest, Vector3.Dot(r.bounds.center, up) - Vector3.Dot(r.bounds.extents, absUp));
                    count++;
                }
        if (count == 0)
            return $"no preview renderers; hit {hit.point} at {hit.distance:0.000} m, collider {hit.collider?.name ?? "none"}";
        return $"hit {hit.point} at {hit.distance:0.000} m (collider {hit.collider?.name ?? "none"}), hit normal {hit.normal}, hit above ground {hitHeight - groundHeight:0.000} m, "
            + $"preview lowest above ground {lowest - groundHeight:0.000} m, preview lowest below hit {hitHeight - lowest:0.000} m, {count} renderers, up {up}, "
            + $"preview lowest above the sim's surface {(double.IsInfinity(lowestOverSurface) ? "unknown" : lowestOverSurface.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture))} m, "
            + $"hit above the sim's surface {(_surfaceHeight?.Invoke((hit.point.x, hit.point.y, hit.point.z)) is double hs ? hs.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "unknown")} m";
    }

    /// <summary>
    /// Harness and tests: KIS's own placing click in attach mode on the ground, for the item in <paramref name="slot"/> of a flight KIS container: the pick-up's
    /// <c>CreateAttach</c> with no target part, at <paramref name="position"/> (flight world frame), which makes the part and sends it the attach message (KIS's static
    /// attach: the vessel landed, a joint to the world). Null when it ran, else why not. The pointer click itself is the pick-up's own <c>OnPointerAction</c>.
    /// </summary>
    public string? KisFlightStaticAttach(string partId, int slot, Vector3 position, Quaternion rotation)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory || KisItemsOf(inventory) is not { } items || !items.Contains(slot))
            return "no item in slot " + slot + " of " + partId;
        var pickup = NativeModLoadContext.LiveAssembly("KIS")?.GetType("KIS.KISAddonPickup", throwOnError: false);
        var create = pickup?.GetMethod("CreateAttach", AnyMember);
        var dragged = pickup?.GetField("draggedItem", AnyMember);
        var addon = pickup?.GetField("instance", AnyMember)?.GetValue(null);
        if (create is null || dragged is null || addon is null)
            return "no CreateAttach on KIS's pick-up";
        var item = items[slot]!;
        var evaField = item.GetType().GetField("evaTransform", AnyInstance);
        if (evaField is not null && evaField.GetValue(item) == null)
            evaField.SetValue(item, owner.Host.Part.transform);
        EnsureDropHook();
        Exception? thrown = null;
        var ran = _world!.Runtime.Guard(() =>
        {
            try
            {
                dragged.SetValue(null, item);
                create.Invoke(addon, new object?[] { null, position, rotation, null, null });
            }
            catch (System.Reflection.TargetInvocationException e)
            {
                thrown = e.InnerException ?? e;
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(thrown);
            }
        });
        return ran ? null : "threw " + thrown?.GetType().Name + ": " + thrown?.Message;
    }

    /// <summary>Harness: the parts a mod made that the flight has not answered for yet (name, change key, position, whether the part is still alive). Reads only.</summary>
    public IReadOnlyList<string> KisFlightMadeParts() => _madeParts.Select(m => $"{m.Name}: key {m.Key ?? "none (no change raised)"}, "
        + (m.Host.Part == null ? "part gone" : $"at {Vec3Text(m.Host.Part.transform.position)}, vessel {m.Host.Part.vessel?.vesselName} Landed {m.Host.Part.vessel?.Landed}")).ToList();

    /// <summary>
    /// Harness: where the parts named <paramref name="partName"/> are now (the sim's pose, as the stand-in is posed from it) against where KIS's pointer last stood,
    /// metres and degrees, and how far above the sim's surface each one's lowest point of its attach node 'bottom' is. One line per part. Reads only.
    /// </summary>
    public IReadOnlyList<string> KisFlightPlacedReport(string partName)
    {
        var lines = new List<string>();
        foreach (var (_, partId, part) in FlightPartsOfVessels())
        {
            if (part == null || part.name.Replace('.', '_') != partName.Replace('.', '_'))
                continue;
            var t = part.transform;
            var bottom = part.attachNodes.FirstOrDefault(n => n.id == "bottom");
            var bottomWorld = bottom is null ? t.position : t.TransformPoint(bottom.position);
            var over = _surfaceHeight?.Invoke((bottomWorld.x, bottomWorld.y, bottomWorld.z));
            var pointer = _lastPointerPose is { } lp
                ? $"{(lp.Position - t.position).magnitude:0.000} m and {Quaternion.Angle(lp.Rotation, t.rotation):0.0} deg from the pointer's last pose"
                : "no pointer pose";
            lines.Add($"{partId}: at {Vec3Text(t.position)}, {pointer}, bottom node at {Vec3Text(bottomWorld)} {(over is double o ? o.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "?")} m above the sim's surface");
        }
        return lines;
    }

    /// <summary>Harness: where the stand-in of part <paramref name="partId"/> is now (its transform and its vessel's) and its parent object, one short line. Reads only.</summary>
    public string KisFlightPartTrace(string partId)
    {
        var part = _parts.FirstOrDefault(p => p.PartId == partId)?.Host.Part;
        if (part == null)
            return "not held";
        return $"part {Vec3Text(part.transform.position)} {QText(part.transform.rotation)}, vessel {(part.vessel == null ? "none" : Vec3Text(part.vessel.transform.position) + " landed " + part.vessel.Landed)}, "
            + $"parent {part.transform.parent?.name}, kinematic {part.GetComponent<Rigidbody>()?.isKinematic}, joints {part.GetComponentsInChildren<Joint>(true).Length}";
    }

    private static string QText(Quaternion q) => $"({q.x:0.000},{q.y:0.000},{q.z:0.000},{q.w:0.000})";

    private (Vector3 Origin, Quaternion Rotation, Vector3 Node)? _previewRecord;

    /// <summary>
    /// Harness: records KIS's placement preview as it stands now (the pointer's origin and turn, and where the attach node it holds is in the world), to be read against the
    /// part KIS puts down (<see cref="KisFlightPreviewVsPlaced"/>). False when no pointer runs.
    /// </summary>
    public bool KisFlightRecordPreview()
    {
        var pointerType = NativeModLoadContext.LiveAssembly("KIS")?.GetType("KIS.KISAddonPointer", throwOnError: false);
        if (pointerType?.GetField("pointer", AnyMember)?.GetValue(null) is not GameObject pointer || pointer == null)
            return false;
        var node = pointerType.GetField("currentAttachNode", AnyMember)?.GetValue(null) ?? pointerType.GetProperty("currentAttachNode", AnyMember)?.GetValue(null);
        var local = node?.GetType().GetField("position", AnyInstance)?.GetValue(node) is Vector3 np ? np : Vector3.zero;
        _previewRecord = (pointer.transform.position, pointer.transform.rotation, pointer.transform.TransformPoint(local));
        return true;
    }

    /// <summary>
    /// Harness: the part named <paramref name="partName"/> (not one of <paramref name="exclude"/>) against the preview <see cref="KisFlightRecordPreview"/> kept, as the
    /// player sees them: the part's origin and its bottom attach node against the preview's, split into the offset along the local up (vertical) and across it
    /// (horizontal), in metres, and the turn between them in degrees; plus the offset in the person's own frame, so an error that turns with the person shows.
    /// </summary>
    public string KisFlightPreviewVsPlaced(string partName, string kerbalId, IReadOnlyCollection<string> exclude)
    {
        if (_previewRecord is not { } rec)
            return "no preview recorded";
        if (KisInventoryPart(kerbalId) is not { } owner || owner.Host.Part.vessel is not { } vessel || !_groundBelow.TryGetValue(vessel, out var ground))
            return "no ground under the person";
        var up = (vessel.transform.rotation * ground.Up).normalized;
        foreach (var (_, partId, part) in FlightPartsOfVessels())
        {
            if (part == null || exclude.Contains(partId) || part.name.Replace('.', '_') != partName.Replace('.', '_'))
                continue;
            var t = part.transform;
            var bottom = part.attachNodes.FirstOrDefault(n => n.id == "bottom");
            var node = bottom is null ? t.position : t.TransformPoint(bottom.position);
            string Split(Vector3 d)
            {
                var v = Vector3.Dot(d, up);
                var h = d - up * v;
                var inPerson = Quaternion.Inverse(vessel.transform.rotation) * h;
                return $"{h.magnitude:0.000} m horizontal {Vec3Text(inPerson)} in the person's frame, {v:0.000} m vertical";
            }
            return $"{partId}: origin {Split(t.position - rec.Origin)}; bottom node {Split(node - rec.Node)}; turn {Quaternion.Angle(rec.Rotation, t.rotation):0.00} deg; "
                + $"person turn {QText(vessel.transform.rotation)}, preview origin {Vec3Text(rec.Origin)}, placed origin {Vec3Text(t.position)}, preview node {Vec3Text(rec.Node)}, placed node {Vec3Text(node)}";
        }
        return "no such part";
    }

    /// <summary>
    /// Plan 2140 (harness): the placement preview's geometry, to find where a sunk preview comes from. Reads only: the pointer's own position and turn, the attach
    /// node KIS holds (its id, and its position and orientation as KIS keeps them), each preview renderer's transform (position, scale), its mesh's bounds
    /// (centre, size) and its world bounds (lowest along up).
    /// </summary>
    public string KisFlightPlacementDetail()
    {
        var kis = NativeModLoadContext.LiveAssembly("KIS");
        var pointerType = kis?.GetType("KIS.KISAddonPointer", throwOnError: false);
        if (pointerType is null)
            return "no KIS pointer";
        var pointer = pointerType.GetField("pointer", AnyMember)?.GetValue(null) as GameObject;
        var node = pointerType.GetField("currentAttachNode", AnyMember)?.GetValue(null) ?? pointerType.GetProperty("currentAttachNode", AnyMember)?.GetValue(null);
        object? Field(object? o, string name) => o?.GetType().GetField(name, AnyInstance)?.GetValue(o) ?? o?.GetType().GetProperty(name, AnyInstance)?.GetValue(o);
        var parts = new List<string>();
        if (pointer != null)
            parts.Add($"pointer at {pointer.transform.position} turn {pointer.transform.rotation.eulerAngles} scale {pointer.transform.localScale}");
        // Plan 2140: the hit normal and the node's direction in the pointer's own frame (what KIS turns the pointer by, read back): a node that is aligned to the normal
        // has the normal along one of these local axes.
        if (pointer != null && pointerType.GetField("hit", AnyMember)?.GetValue(null) is RaycastHit hitNow)
            parts.Add($"hit normal in the pointer frame {pointer.transform.InverseTransformDirection(hitNow.normal)}");
        if (pointer != null && node is not null && Field(node, "orientation") is Vector3 localDir)
            parts.Add($"node direction in the pointer frame {localDir}");
        if (node is not null)
            parts.Add($"node id {Field(node, "id")} position {Field(node, "position")} orientation {Field(node, "orientation")} local {Field(node, "localPosition")}"
                + (pointer != null && Field(node, "position") is Vector3 np ? $", in the world {pointer.transform.TransformPoint(np)}" : "")
                + (pointer != null && Field(node, "orientation") is Vector3 no ? $", its direction in the world {pointer.transform.TransformDirection(no)}" : ""));
        else
            parts.Add("no attach node");
        if (pointerType.GetField("allModelRenderers", AnyMember)?.GetValue(null) is System.Collections.IList renderers)
            foreach (var item in renderers)
                if (item is Renderer r && r != null)
                {
                    var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                    var b = r.bounds;
                    // Plan 2140: the renderer's own rotation, and where its mesh's local axes point in the world (a child turned in the model file shows here).
                    parts.Add($"renderer {r.name} rotation {r.transform.rotation} localRotation {r.transform.localRotation} local X/Y/Z in the world {r.transform.TransformDirection(Vector3.right)} {r.transform.TransformDirection(Vector3.up)} {r.transform.TransformDirection(Vector3.forward)} at {r.transform.position} scale {r.transform.lossyScale} localScale {r.transform.localScale}, mesh {(mesh is null ? "none" : mesh.name + " centre " + mesh.bounds.center + " size " + mesh.bounds.size)}, world centre {b.center} extents {b.extents}");
                }
        return string.Join("; ", parts);
    }

    /// <summary>
    /// Harness and tests: how many <c>ModuleKISInventory</c> modules each person part carries (a person has exactly one), how many person parts the provider holds,
    /// and which of them show their window now. One line per person part, then a summary line. Reads only.
    /// </summary>
    public IReadOnlyList<string> KisFlightPersonInventoryCounts()
    {
        var lines = new List<string>();
        var persons = _parts.Where(p => p.Host.Part != null && p.Host.Part.name == KerbalPartName).ToList();
        foreach (var p in persons)
        {
            var modules = p.Host.Modules.Select(m => m.Module).Where(m => m.GetType().Name == "ModuleKISInventory").ToList();
            lines.Add($"{p.PartId}: {modules.Count} inventory modules ["
                + string.Join(", ", modules.Select(m => $"id {m.GetInstanceID()} showGui {m.GetType().GetProperty("showGui", AnyInstance)?.GetValue(m)}")) + "]");
        }
        lines.Add($"person parts {persons.Count}, all parts {_parts.Count}, provider {GetHashCode()}");
        return lines;
    }

    /// <summary>Plan 2138 (harness): the part ids of the stand-in parts that are not kerbals and have a KIS inventory (the containers), in the order the parts list them. Reads only.</summary>
    public IReadOnlyList<string> KisFlightContainerIds() =>
        _parts.Where(p => p.Host.Part != null && p.Host.Part.name != "kerbalEVA" && KisInventoryOf(p) is not null).Select(p => p.PartId).ToList();

    /// <summary>
    /// Plan 1958 (diagnostic): the stand-in parts that are kerbals (part name <c>kerbalEVA</c>), each with whether KIS gave it an inventory module and that
    /// module's <c>invType</c> (a container's is not 2; a kerbal's must be 2 for KIS to offer Drop and Equip). Plan 1959: a person outside has a stand-in
    /// kerbal part (<see cref="KerbalExtraModules"/>), so the list names it; the line for none says so. Reads only.
    /// </summary>
    public IReadOnlyList<string> KisFlightKerbalInventories()
    {
        var lines = new List<string>();
        foreach (var part in _parts.Where(p => p.Host.Part != null && p.Host.Part.name == "kerbalEVA"))
        {
            var inventory = KisInventoryOf(part);
            lines.Add(part.PartId + ": " + (inventory is null
                ? "no KIS inventory"
                : "KIS inventory, invType " + (inventory.GetType().GetField("invType", AnyInstance)?.GetValue(inventory) ?? "?")));
            // Plan 2119 (slice 1): what the grab and the pointer test on the person: the pickup module with its settings, the crew record, the EVA flag, the active vessel.
            var p = part.Host.Part;
            var pickup = p.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.GetType().Name == "ModuleKISPickup");
            object? Field(object? o, string name) => o?.GetType().GetField(name, AnyInstance)?.GetValue(o);
            var crew = p.protoModuleCrew.FirstOrDefault();
            lines.Add(part.PartId + " (slice 1): pickup " + (pickup is null ? "none" : $"maxDistance {Field(pickup, "maxDistance")} grabMaxMass {Field(pickup, "grabMaxMass")} allowPartAttach {Field(pickup, "allowPartAttach")}")
                + $"; inventory {Field(inventory, "slotsX")} x {Field(inventory, "slotsY")} maxVolume {Field(inventory, "maxVolume")}; crew {(crew is null ? "none" : crew.name + " (" + crew.experienceTrait.Title + ")")}"
                + $"; vessel.isEVA {p.vessel?.isEVA}; active vessel is the person {ReferenceEquals(FlightGlobals.ActiveVessel, p.vessel)}; stub KerbalEVA {(p.FindModuleImplementing<KerbalEVA>() is { } k ? $"ladder {k.OnALadder} jetpack {k.JetpackDeployed} fuel {k.Fuel:0.0}" : "none")}");
        }
        if (lines.Count == 0)
            lines.Add("no kerbal part in the stand-in world (a person outside is a sim vessel only)");
        return lines;
    }

    /// <summary>
    /// Plan 1962: the id KIS draws a flight inventory's window with. <c>ModuleKISInventory.OnGUI</c> passes <c>Object.GetInstanceID()</c> of the module to
    /// <c>GUILayout.Window</c>, so the windows of the container and of a kerbal are told apart by it. -1 for a part without a KIS inventory. Reads only.
    /// </summary>
    public int KisFlightInventoryWindowId(string partId) =>
        KisInventoryPart(partId) is { } owner && KisInventoryOf(owner) is { } inventory ? inventory.GetInstanceID() : -1;

    /// <summary>
    /// Plan 1962: clears KIS's pick-up statics (<c>KISAddonPickup.draggedItem</c>, <c>draggedPart</c>) after a GUI release. KIS clears them in its own
    /// release path (<c>OnDragReleased</c>, from the mouse-up Update the stand-in does not send), so a release made through the inventory's pass leaves them set.
    /// </summary>
    public void KisFlightClearHand()
    {
        var pickup = NativeModLoadContext.LiveAssembly("KIS")?.GetType("KIS.KISAddonPickup", throwOnError: false);
        const System.Reflection.BindingFlags statics = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        pickup?.GetField("draggedItem", statics)?.SetValue(null, null);
        pickup?.GetField("draggedPart", statics)?.SetValue(null, null);
    }

    /// <summary>
    /// Plan 1967: a screen point (top-left pixels) that no GUI window covers, where the harness releases a dragged item in the world (KIS takes a release no
    /// window took as a drop). Candidates are taken across the lower part of the screen; the first that no window covers is used.
    /// </summary>
    public (float X, float Y) KisFlightFreePoint()
    {
        double width = UnityEngine.Screen.width, height = UnityEngine.Screen.height;
        var candidates = new[] { (0.5, 0.92), (0.5, 0.80), (0.85, 0.92), (0.15, 0.92), (0.85, 0.65), (0.15, 0.65) };
        foreach (var (fx, fy) in candidates)
        {
            var x = width * fx;
            var y = height * fy;
            if (_guiWindows.All(w => x < w.X || x > w.X + w.Width || y < w.Y || y > w.Y + w.Height))
                return ((float)x, (float)y);
        }
        return ((float)(width * 0.5), (float)(height * 0.92));
    }

    /// <summary>Plan 2119 (slice 6): how many screen messages the mods have posted so far (the harness reads what a key said by the messages after a count).</summary>
    public int KisFlightScreenMessageCount() => ModStateProbe.ScreenMessageCount;

    /// <summary>Plan 2119 (slice 6): the screen messages posted after the first <paramref name="from"/> of them.</summary>
    public IReadOnlyList<string> KisFlightScreenMessagesFrom(int from) => ModStateProbe.ScreenMessagesFrom(from);

    /// <summary>
    /// Plan 2119 (slice 6): the slot-key times (<c>keyPressTime</c>: the time KIS's slot handler noted when a slot key went down) of every KIS inventory of the flight,
    /// one text for the harness to compare before and while a key is down. Reads only.
    /// </summary>
    public string KisFlightSlotKeyTimes() =>
        string.Join(", ", _parts.Select(p => (p, KisInventoryOf(p))).Where(x => x.Item2 != null)
            .Select(x => $"{x.p.PartId} {x.Item2!.GetType().GetField("invType", AnyInstance)?.GetValue(x.Item2)} {x.Item2.GetType().GetField("keyPressTime", AnyInstance)?.GetValue(x.Item2):0.00}"));

    /// <summary>The key names KIS holds for the backpack, the slots and the hand now (its own statics, read from its settings), for the harness's line.</summary>
    public string KisFlightKeyNames(string partId)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return "no inventory";
        var type = inventory.GetType();
        const System.Reflection.BindingFlags statics = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        string Name(string field) => $"{field} '{type.GetField(field, statics)?.GetValue(null)}'";
        return string.Join(", ", new[] { "evaInventoryKey", "slotHotkey1", "slotHotkey2", "evaRightHandKey", "evaHelmetKey" }.Select(Name)) + ", inventoryKeysEnabled "
            + type.GetField("inventoryKeysEnabled", statics)?.GetValue(null);
    }

    /// <summary>Plan 1962 (diagnostic): each item of a flight KIS inventory with its flags (carriable, equipable, equipped, carried, stackable). Reads only.</summary>
    public IReadOnlyList<string> KisFlightItemFlags(string partId)
    {
        var lines = new List<string>();
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory || KisItemsOf(inventory) is not { } items)
            return lines;
        foreach (System.Collections.DictionaryEntry entry in items)
        {
            var item = entry.Value!;
            string Flag(string name) => item.GetType().GetField(name, AnyInstance)?.GetValue(item)?.ToString() ?? "?";
            string Prop(string name) => item.GetType().GetProperty(name, AnyInstance)?.GetValue(item)?.ToString() ?? "?";
            var prefab = item.GetType().GetProperty("prefabModule", AnyInstance)?.GetValue(item);
            var prefabCarriable = prefab is null ? "no prefab module" : "prefab module " + prefab.GetType().Name + " carriable " + (prefab.GetType().GetField("carriable", AnyInstance)?.GetValue(prefab) ?? "?");
            lines.Add($"slot {entry.Key} {KisItemName(item)}: carriable {Flag("carriable")} ({prefabCarriable}), equipable {Flag("equipable")}, carried {Prop("carried")}, equipped {Prop("equipped")}, stackable {Flag("stackable")}");
        }
        return lines;
    }

    /// <summary>
    /// Plan 2243 (diagnostic): the reach test KIS's container runs every half second while its person is outside
    /// (<c>ModuleKISInventory.CheckActionMenuVisibility</c>, from its visibility coroutine): each pick-up module of the active vessel with its
    /// <c>maxDistance</c> and position, and the distance KSPDev's <c>Colliders.GetSqrDistanceToPartOrDefault</c> gives from it to the container part
    /// (+Infinity: no collider it can measure). The window closes when no pick-up is within reach. Reads only.
    /// </summary>
    public IReadOnlyList<string> KisFlightReachLines(string containerId)
    {
        var lines = new List<string>();
        if (KisInventoryPart(containerId) is not { } owner || owner.Host.Part is not { } part)
            return new[] { "reach: no container " + containerId };
        var active = FlightGlobals.ActiveVessel;
        lines.Add($"reach: container vessel is active {ReferenceEquals(part.vessel, active)}; active vessel {active?.vesselName ?? "none"} with {active?.parts.Count ?? 0} parts");
        var colliders = part.GetComponentsInChildren<Collider>(true);
        lines.Add($"reach: container colliders {colliders.Length}: " + string.Join("; ", colliders.Select(c =>
            $"{c.GetType().Name}{(c.enabled ? "" : " disabled")}{(c.isTrigger ? " trigger" : "")}{(c.gameObject.activeInHierarchy ? "" : " inactive")} at {c.transform.position:0.00}")));
        lines.Add($"reach: container vessel at {part.vessel?.transform.position:0.00}, root {part.vessel?.rootPart?.transform.position:0.00}; container local {part.transform.localPosition:0.00} in {part.transform.parent?.name ?? "no parent"}");
        lines.Add($"reach: active vessel at {active?.transform.position:0.00}; active vessel's parts {string.Join(", ", active?.parts.Select(q => q.name + "@" + q.transform.position.ToString("0.00")) ?? Array.Empty<string>())}");
        System.Reflection.MethodInfo? method = null;
        try
        {
            var kisRefs = NativeModLoadContext.LiveAssembly("KIS")?.GetReferencedAssemblies().Where(r => r.Name?.StartsWith("KSPDev_Utils", StringComparison.Ordinal) == true).ToList() ?? new();
            var kspdev = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "KSPDev_Utils")
                ?? (kisRefs.Count > 0 ? System.Reflection.Assembly.Load(kisRefs[0]) : null);
            method = kspdev?.GetTypes().Where(t => t.Name == "Colliders")
                .SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
                .FirstOrDefault(m => m.Name == "GetSqrDistanceToPartOrDefault");
        }
        catch (Exception e) { lines.Add("reach: lookup threw " + e.GetType().Name + ": " + e.Message); }
        lines.Add("reach: method " + (method is null ? "not found" : method.ToString()));
        foreach (var vessel in active is null ? Array.Empty<Vessel>() : new[] { active })
            foreach (var p in vessel.parts)
                foreach (var pickup in p.Modules.Cast<PartModule>().Where(m => m != null && m.GetType().Name == "ModuleKISPickup"))
                {
                    var maxDistance = pickup.GetType().GetField("maxDistance", AnyInstance)?.GetValue(pickup);
                    var at = pickup.transform.position;
                    string sq;
                    try { sq = method is null ? "no method" : method.Invoke(null, new object?[] { at, part, float.PositiveInfinity, null })?.ToString() ?? "null"; }
                    catch (Exception e) { sq = "threw " + e.GetType().Name + ": " + (e.InnerException?.Message ?? e.Message); }
                    lines.Add($"reach: pick-up on {p.name} maxDistance {maxDistance} at {at:0.00}; squared distance to container {sq}");
                }
        return lines;
    }

    /// <summary>Plan 1962 (diagnostic): a KIS inventory's showGui flag, as text, for the harness. Reads only.</summary>
    public string KisFlightShowGui(string partId)
    {
        if (KisInventoryPart(partId) is not { } owner || KisInventoryOf(owner) is not { } inventory)
            return "no inventory";
        return "showGui " + (inventory.GetType().GetProperty("showGui", AnyInstance)?.GetValue(inventory) ?? "?");
    }

    /// <summary>Harness: "part id: vessel's part count, distance in metres from the person" for every flight part named <paramref name="partName"/> (a part of the world the person can grab). Reads only.</summary>
    public IReadOnlyList<(string PartId, int VesselParts, double Metres)> KisFlightPartsNamed(string partName)
    {
        var kerbal = _parts.FirstOrDefault(p => p.PartId == KisFlightKerbalId())?.Host.Part;
        var result = new List<(string, int, double)>();
        var wanted = partName.Replace('.', '_');
        foreach (var p in _parts.Where(p => p.Host.Part != null && p.Host.Part.name.Replace('.', '_') == wanted))
        {
            var d = kerbal == null ? -1.0 : (p.Host.Part.transform.position - kerbal.transform.position).magnitude;
            result.Add((p.PartId, p.Host.Part.vessel?.parts.Count ?? 0, d));
        }
        return result;
    }

    /// <summary>Plan 1962: the part id of the first kerbal on EVA whose stand-in part has a KIS inventory, or null. Reads only.</summary>
    public string? KisFlightKerbalId() =>
        _parts.FirstOrDefault(p => p.Host.Part != null && p.Host.Part.name == KerbalPartName && KisInventoryOf(p) is not null)?.PartId;

    /// <summary>Plan 2139 (diagnostic): the item in KIS's hand before and after each press pass of the head's windows, the last 16.</summary>
    internal readonly List<string> GuiPressLog = new();

    /// <summary>Plan 2139 (diagnostic): <see cref="GuiPressLog"/> joined for the harness.</summary>
    public string KisFlightGuiPressLog() => string.Join(" | ", GuiPressLog);

    /// <summary>
    /// Plan 1962 (diagnostic): what KIS's pick-up holds, the part name of the item in hand and whether a part is in hand (the statics
    /// <c>KISAddonPickup.draggedItem</c> and <c>draggedPart</c>). Reads only.
    /// </summary>
    public string KisFlightInHand()
    {
        var pickup = NativeModLoadContext.LiveAssembly("KIS")?.GetType("KIS.KISAddonPickup", throwOnError: false);
        if (pickup is null)
            return "no KISAddonPickup";
        const System.Reflection.BindingFlags statics = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var item = pickup.GetField("draggedItem", statics)?.GetValue(null);
        var part = pickup.GetField("draggedPart", statics)?.GetValue(null);
        return "item in hand " + (item is null ? "none" : KisItemName(item)) + ", part in hand " + (part is null ? "none" : "set");
    }

    /// <summary>
    /// Plan 2119 (slice 2, diagnostic): KIS's pick-up mode and pointer, as text: whether its grab mode is on (the addon's <c>grabActive</c> and <c>cursorMode</c>),
    /// whether its placement pointer's input lock is up, and the input claim's keys and pointer flag. Reads only.
    /// </summary>
    public string KisFlightModes()
    {
        var addon = NativeModLoadContext.LiveAssembly("KIS")?.GetType("KIS.KISAddonPickup", throwOnError: false)
            ?.GetField("instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null);
        var grab = addon?.GetType().GetField("grabActive", AnyInstance)?.GetValue(addon);
        var mode = addon?.GetType().GetField("cursorMode", AnyInstance)?.GetValue(addon);
        var claim = InputClaim();
        var pointerType = addon?.GetType().Assembly.GetType("KIS.KISAddonPointer");
        var pointerRunning = pointerType?.GetProperty("isRunning", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null);
        var windows = string.Join(" ", _parts.Where(p => p.Host.Part != null).SelectMany(p => p.Host.Modules)
            .Where(m => m.Module.GetType().Name == "ModuleKISInventory" && m.Module.GetType().GetProperty("showGui", AnyInstance)?.GetValue(m.Module) is true)
            .Select(m => m.Module.GetType().GetField("guiMainWindowRect", AnyInstance)?.GetValue(m.Module)?.ToString() ?? "no rect"));
        var mouse = UnityEngine.Input.mousePosition;
        // The two tests the release's drop makes before it starts the pointer (KISAddonPickup.OnDragReleased and Drop): whether the pointer is over an open KIS window
        // (it reads Event.current's position, outside a GUI pass the stub's last event), and whether a pickup module is in reach of the root part (mesh distance).
        string hover = "?", nearest = "?";
        try
        {
            hover = addon?.GetType().GetMethod("hoverInventoryGui", AnyInstance)?.Invoke(addon, null)?.ToString() ?? "?";
            var root = FlightGlobals.ActiveVessel?.rootPart;
            var method = addon?.GetType().GetMethod("GetActivePickupNearest", AnyInstance);
            if (method is not null && root != null)
            {
                nearest = method.Invoke(addon, new object?[] { root, false, false, null, null, null }) is null ? "none" : "found";
                // The part-attach pickup (the test the detach's check makes: the pickup's own allowPartAttach, true while an attach tool is held) and KIS's detach flag.
                nearest += method.Invoke(addon, new object?[] { root, true, false, null, null, null }) is null ? ", none that may detach parts" : ", one that may detach parts";
                nearest += ", detachOk " + addon!.GetType().GetField("detachOk", AnyInstance)?.GetValue(addon);
            }
        }
        catch (Exception e)
        {
            nearest = "threw " + (e.InnerException ?? e).GetType().Name;
        }
        var grabKey = addon?.GetType().GetField("grabKey", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null);
        var behaviour = addon as UnityEngine.Behaviour;
        return $"[KISAddonPointer.isRunning {pointerRunning ?? "?"}, open KIS windows {windows}, mouse {mouse.x:0},{Screen.height - mouse.y:0} (top left), hover over a KIS window {hover}, pickup in reach {nearest}] "
            + $"[addon {(addon is null ? "none" : "present")}, enabled {(behaviour == null ? "?" : behaviour.enabled)}, grabKey '{grabKey}', G down {UnityEngine.Input.GetKey(KeyCode.G)}, "
            + $"scene flight {HighLogic.LoadedSceneIsFlight}, active vessel EVA {FlightGlobals.ActiveVessel?.isEVA}] grab mode {(grab is null ? "?" : grab)}, cursor mode {mode ?? "?"}, pointer lock {InputLockManager.GetControlLock(KisPointerLock)}, all locks {InputLockManager.lockMask} [{InputLockManager.DescribeLocks()}], "
            + $"claim {(claim is null ? "none" : claim.Keys.Count + " keys, pointer running " + claim.PointerRunning)}";
    }

    /// <summary>Plan 1959: the part name of a kerbal on EVA (the sim's <c>EvaPartName</c>; a person outside is a vessel of one such part).</summary>
    internal const string KerbalPartName = "kerbalEVA";

    /// <summary>
    /// Plan 2227: the mass (tonnes) of a person outside, the part KIS's inventory window reads ("Mass: 94.0 kg" in the original, the owner's screenshot of 2026-12-09).
    /// The install's kerbalEVA config names no mass, so the stand-in read 0 and the window showed only its contents. The same number is in the install's
    /// <c>Physics.cfg</c> (<c>perCommandSeatReduction</c> = 0.094, "the kerbal, parachute and jetpack") [P].
    /// </summary>
    internal const double KerbalEvaMassTonnes = EvaMotion.DryMassKg / 1000.0; // plan 2236: the sim's person, the same number (94 kg)

    /// <summary>
    /// Plan 2227: the mass (tonnes) a stand-in part is built with: its config's mass, and for a person outside (<see cref="KerbalPartName"/>) with no config mass
    /// <see cref="KerbalEvaMassTonnes"/>. Zero for any other part without a mass.
    /// </summary>
    internal static double PartMassTonnes(PartDefinition definition)
    {
        if (definition.MassTonnes is { } configured && configured > 0.0)
            return configured;
        return definition.Name == KerbalPartName ? KerbalEvaMassTonnes : 0.0;
    }

    /// <summary>
    /// Plan 1959: the MODULE nodes a kerbal's stand-in part has beyond its config: KIS's <c>ModuleKISInventory</c>, which KIS adds to the kerbal's part at
    /// load (<c>KISAddonConfig.UpdateEvaPrefab</c>, IL: <c>LoadModuleConfig(prefab, ModuleKISInventory, evaInventory)</c>). No config names it (plan 1958), so
    /// it is the node the config would have had. Empty for any other part; KIS's nodes need KIS loaded (plan 2320: TAC's LifeSupportModule is added beside them).
    /// </summary>
    internal static IReadOnlyList<Periapsis.Data.Config.ConfigNode> KerbalExtraModules(PartDefinition definition, Func<string, Type?> resolve,
        Func<string, IReadOnlyList<Periapsis.Data.Config.ConfigPair>?>? settingsNode = null)
    {
        if (definition.Name != KerbalPartName)
            return Array.Empty<Periapsis.Data.Config.ConfigNode>();
        var list = new List<Periapsis.Data.Config.ConfigNode>();
        if (resolve("ModuleKISInventory") is not null)
        {
            // Plan 2119 (slice 0, IL of KISPodInventoryLoader.StartLoad): at load KIS adds ModuleKISInventory and then ModuleKISPickup to the part of the kerbal (by
            // the part's KerbalEVA module), each with the fields of its settings node (EvaInventory, EvaPickup) loaded over the class defaults. The defaults differ
            // from the settings (inventory 6 x 4 slots against 2 x 4; pickup may attach parts against not), so without the node the kerbal's window was the wrong size.
            LoadEquipAliases(resolve("ModuleKISInventory")!, settingsNode);
            list.Add(ModuleNodeWithSettings("ModuleKISInventory", settingsNode?.Invoke("EvaInventory")));
            if (resolve("ModuleKISPickup") is not null)
                list.Add(ModuleNodeWithSettings("ModuleKISPickup", settingsNode?.Invoke("EvaPickup")));
        }
        // Plan 2320: TAC Life Support's EVA part. Its AddLifeSupport.run adds the LifeSupportModule to the kerbal prefab (the suit's supplies drain in the part
        // that holds them, and the person's life support runs there); a stand-in made from the config has none, as the config names none.
        if (resolve("LifeSupportModule") is not null)
            list.Add(new Periapsis.Data.Config.ConfigNode("MODULE", new[] { new Periapsis.Data.Config.ConfigPair("name", "LifeSupportModule") }));
        return list;
    }

    private static Periapsis.Data.Config.ConfigNode ModuleNodeWithSettings(string module, IReadOnlyList<Periapsis.Data.Config.ConfigPair>? settings)
    {
        var node = new Periapsis.Data.Config.ConfigNode("MODULE", new[] { new Periapsis.Data.Config.ConfigPair("name", module) });
        if (settings is not null)
            foreach (var pair in settings)
                if (!string.Equals(pair.Key, "name", StringComparison.Ordinal))
                    node.Add(new Periapsis.Data.Config.ConfigPair(pair.Key, pair.Value));
        return node;
    }

    private static readonly Dictionary<string, Periapsis.Data.Config.ConfigNode?> KisSettingsCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 2119: the pairs of the node called <paramref name="node"/> (<c>EvaInventory</c>, <c>EvaPickup</c>) in KIS's <c>settings.cfg</c> under
    /// <paramref name="pluginGameData"/>, or null when the file or the node is not there. Read once per file.
    /// </summary>
    internal static IReadOnlyList<Periapsis.Data.Config.ConfigPair>? KisSettingsNode(string pluginGameData, string node)
    {
        var path = Path.Combine(pluginGameData, "KIS", "settings.cfg");
        Periapsis.Data.Config.ConfigNode? root;
        lock (KisSettingsCache)
        {
            if (!KisSettingsCache.TryGetValue(path, out root))
            {
                root = null;
                if (File.Exists(path) && Periapsis.Data.Config.ConfigParser.Parse(File.ReadAllText(path)).File is { } file)
                    root = file.Nodes.FirstOrDefault();
                KisSettingsCache[path] = root;
            }
        }
        return root?.Nodes.FirstOrDefault(n => string.Equals(n.Name, node, StringComparison.Ordinal))?.Pairs.ToList();
    }

    /// <summary>
    /// Plan 1959: the write KIS makes on the kerbal's inventory: <c>invType</c> = 2 (<c>KISAddonConfig.UpdateEvaPrefab</c>, IL offset 0x2F, the
    /// <c>stfld</c> after <c>GetComponent</c>). A kerbal's inventory is the one Drop and Equip are offered for (plan 1956). Set on the instance after its
    /// config and before it starts. Null for any other part.
    /// </summary>
    internal static Action<PartModule>? KerbalBeforeStart(PartDefinition definition, Periapsis.Sim.World.ExternalEvaState? eva = null)
    {
        if (definition.Name != KerbalPartName)
            return null;
        return module =>
        {
            if (module.GetType().Name == "ModuleKISInventory")
                module.GetType().GetField("invType", AnyInstance)?.SetValue(module, 2);
            // Plan 2119 (IL of ModuleKISInventory.OnStart, invType 2): the start reads the first crew member of the part (its trait) and equips the start items by it,
            // so the person's crew record and the vessel's EVA flag are in place before the first module starts (the step that follows only refreshes them).
            if (eva is not null && module.part is { } part)
                ApplyEvaState(part, eva);
        };
    }

    /// <summary>
    /// Plan 2119: gives a kerbal's stand-in part what the original's has once a person is on it: the crew record (name, trait, seat 0, the trait's skills), the
    /// vessel's EVA flag and type, and the walking state the stub <c>KerbalEVA</c> module reports (ladder, jetpack, propellant). Idempotent; runs before the modules
    /// start and again each step.
    /// </summary>
    internal static void ApplyEvaState(Part part, Periapsis.Sim.World.ExternalEvaState eva)
    {
        part.CrewCapacity = System.Math.Max(part.CrewCapacity, 1);
        // Plan 2119 (slice 2): a person outside is the controlled vessel and their part is active, as the original's is: the engine sends a module's OnUpdate only to
        // an active part, and KIS's inventory reads its keys there (IL: ModuleKISInventory.OnUpdate calls UpdateKey; the backpack key did nothing while the part idled).
        part.force_activate();
        var crew = part.protoModuleCrew.FirstOrDefault(c => string.Equals(c.name, eva.CrewName, StringComparison.Ordinal));
        if (crew is null || !string.Equals(crew.trait, eva.Trait, StringComparison.Ordinal))
        {
            part.protoModuleCrew.Clear();
            crew = new ProtoCrewMember { name = eva.CrewName, trait = eva.Trait, seatIdx = 0, type = ProtoCrewMember.KerbalType.Crew };
            crew.experienceTrait = Experience.ExperienceTrait.Create(null, new Experience.ExperienceTraitConfig { Name = eva.Trait, Title = eva.Trait }, crew);
            // The skills KIS's tools ask for by class name (KIS_Item.Equip compares them): the engineer's repair, the scientist's reset [H: the install lists no effects].
            if (string.Equals(eva.Trait, "Engineer", StringComparison.Ordinal))
                crew.experienceTrait.Effects.Add(new Experience.Effects.RepairSkill());
            else if (string.Equals(eva.Trait, "Scientist", StringComparison.Ordinal))
                crew.experienceTrait.Effects.Add(new Experience.Effects.ScienceResetSkill());
            part.protoModuleCrew.Add(crew);
        }
        if (part.vessel is { } vessel)
        {
            vessel.isEVA = true;
            vessel.vesselType = VesselType.EVA;
        }
        EnsureKerbalRig(part);
        EnsureKerbalFigure(part, eva.Female);
        if (part.FindModuleImplementing<KerbalEVA>() is { } module)
        {
            module.OnALadder = eva.OnLadder;
            // Plan 2119 (slice 2): KIS writes the flag too, through the root part's KerbalEVA: its pick-up turns the jetpack off while an item is dragged and puts
            // it back at the release (IL: HandlePickup, OnDragReleased), holding its input lock meanwhile. The sim's value wins at every step except while that lock
            // is up, so a step does not undo KIS's temporary write; the sim never reads KIS's value (the jetpack is the person's, set by the jetpack key).
            if (InputLockManager.GetControlLock(KisPickupLock) == ControlTypes.None)
                module.JetpackDeployed = eva.JetpackOn;
            module.Fuel = (float)eva.Fuel;
            // The helmet's model follows the person's helmet (the sim's), unless a mod's toggle waits for its answer (KIS's inventory window button).
            if (!module.PeriapsisHelmetPending && module.PeriapsisHelmetOn != eva.Helmet)
                module.PeriapsisSetHelmet(eva.Helmet, eva.Helmet);
        }
        // Plan 2195: the figure's helmet and visor follow the stand-in's helmet object (the state the helmet button reads), so the portrait is the same kerbal.
        ApplyKerbalFigureHelmet(part, part.FindModuleImplementing<KerbalEVA>() is { } helmetModule ? helmetModule.PeriapsisHelmetOn : eva.Helmet);
        // The kerbal part's config names no title (the entry's is empty), and KIS heads the person's inventory window with it ("<title> | <trait>"): the
        // person's name stands in [H: the original's own text is not in the install's data]. The entry is shared by every person, so this part gets its own copy.
        if (part.partInfo is { } info && !string.Equals(info.title, eva.CrewName, StringComparison.Ordinal))
        {
            var own = info.PeriapsisCopy();
            own.title = eva.CrewName;
            part.partInfo = own;
        }
    }

    /// <summary>
    /// Plan 1937: removes the stand-in parts of the drops that KIS did not consume (a part KIS consumed is destroyed and has no host left to remove). Called
    /// after the pick-back has had time to run. Returns how many hosts were removed.
    /// </summary>
    public int KisFlightSettle()
    {
        var removed = 0;
        foreach (var host in _kisDroppedHosts.ToList())
        {
            if (host.Part == null)
                continue;
            if (_world!.Runtime.Guard(() => host.Remove(_world)))
                removed++;
        }
        _kisDroppedHosts.Clear();
        _kisDroppedParts.Clear();
        return removed;
    }
}
