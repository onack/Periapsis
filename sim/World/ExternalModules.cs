// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Science;

namespace Periapsis.Sim.World;

/// <summary>
/// Plan 1611: the one place a part module can be supplied from outside the sim (the native mod DLL layer under <c>modhost/</c>, ADR-020).
/// Engine-neutral (ADR-002): the sim names no provider. A head or a test sets <see cref="Provider"/>; null (the default) means every module is ours.
/// The session asks the provider for each part of every loaded vessel (plan 1612: the controlled one and those near it); a part it supplies has its
/// experiment runs, resets and results routed through it, its other events and actions offered in the part window and action groups, its MODULE nodes
/// kept in the save (<see cref="SaveKey"/>), and everything else (review, take, store, transmit, recover) works on the session's own science state.
/// </summary>
public static class ExternalModules
{
    /// <summary>The vessel save key of the per-part external module nodes (a Periapsis-only key; escaped partId=text pairs).</summary>
    public const string SaveKey = "PERIAPSIS_EXTERNAL_MODULES";

    /// <summary>
    /// Plan 1625: the entry of <see cref="SaveKey"/>'s map that holds the vessel-level modules' saved text (<see cref="IExternalModuleProvider.SaveVesselState"/>),
    /// beside the per-part entries (a part id never starts with this).
    /// </summary>
    public const string VesselStateKey = "*vessel";

    /// <summary>
    /// The pair a part's saved state text carries for the part's flight id. A mod saves a link to another part by that part's flight id (Kerbal Attachment
    /// System's winch cable names the part at its other end), as the original's ids are saved with the vessel; the ids of a session are numbered as the parts
    /// come, so a resumed flight reads the saved one back to keep every saved link true.
    /// </summary>
    public const string FlightIdKey = "periapsisFlightId";

    /// <summary>The flight id a part's saved state text carries (see <see cref="FlightIdKey"/>), or 0 for none.</summary>
    public static uint SavedFlightId(string? state)
    {
        if (string.IsNullOrEmpty(state))
            return 0;
        var at = state.IndexOf(FlightIdKey, StringComparison.Ordinal);
        if (at < 0)
            return 0;
        var i = state.IndexOf('=', at);
        if (i < 0)
            return 0;
        i++;
        while (i < state.Length && state[i] == ' ')
            i++;
        var start = i;
        while (i < state.Length && state[i] >= '0' && state[i] <= '9')
            i++;
        return i > start && uint.TryParse(state.AsSpan(start, i - start), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0;
    }

    /// <summary>
    /// Plan 1612: how far from the controlled vessel another vessel's external modules run, metres. The original loads a vessel within 2.5 km of the
    /// active one <c>[P]</c> (archived reference: the default physics range); outside it a vessel is on rails and its modules do not tick.
    /// </summary>
    public const double LoadRangeMetres = 2500.0;

    /// <summary>
    /// Plan 1673: opt-in (default off): the controlled vessel's aerodynamics come from the provider (<see cref="IExternalModuleProvider.TakeAeroForces"/>,
    /// a hosted aerodynamics mod) instead of ours. While on, a step with a load from the provider applies that load, scaled by the dynamic pressure the
    /// step meets against the one the load was computed at; a step without one (the provider's model not built yet) keeps ours.
    /// </summary>
    public static bool ReplaceAerodynamics { get; set; }

    /// <summary>
    /// Plan 2312: the game's "missing crews respawn" difficulty option, which a hosted mod reads as the game's own difficulty (TAC's
    /// <c>DifficultyParams.MissingCrewsRespawn</c>). The session sets it from its difficulty; the normal preset's value is true [P].
    /// </summary>
    public static bool MissingCrewsRespawn { get; set; } = true;

    /// <summary>
    /// Plan 2066: the part instance ids whose drag cube the sim overrides this step (a chute, a deployable), set by the session before a step. A hosted
    /// aerodynamics provider reports its load on each of these parts in <see cref="ExternalAeroForces.PartLoads"/>, so the sampler can take the mod's share
    /// out of a part that is open. Null or empty: none is reported.
    /// </summary>
    public static IReadOnlyCollection<string>? AeroPartIdsWanted { get; set; }

    /// <summary>
    /// Plan 2093: where a hosted aerodynamics provider writes its load on every part of one vessel (the controlled one), for the structural stress pass. Set by
    /// the session before a step, or null (nobody reads them). The provider fills the arrays in place: no allocation per step.
    /// </summary>
    public static ExternalAeroPartBuffer? AeroPartBuffer { get; set; }

    private static IExternalModuleProvider? _provider;

    /// <summary>
    /// The provider in use, or null (default: none). Plan 1616: while one is set, the craft nodes of the modules it supplies are kept with the part
    /// (<see cref="Periapsis.Data.Parts.ModuleSupport.ExternallyKept"/>), so a field edited in the editor reaches the flight.
    /// </summary>
    /// <summary>Plan 2361 (F): counts the provider changes (a set, including to null). Readers that keep an answer read from the provider (a part's staging flags) keep it with this count and read again when it moved.</summary>
    public static int ProviderGeneration { get; private set; }

    public static IExternalModuleProvider? Provider
    {
        get => _provider;
        set
        {
            _provider = value;
            FlightStateGeneration++;
            ProviderGeneration++;
            _editorEngineScope = new EditorEngineScope(value); // Plan 2332 (K): the editor engine states belong to the provider that read them
            Periapsis.Data.Parts.ModuleSupport.ExternallyKept = value is null ? null : value.SuppliesModule;
            Periapsis.Data.Parts.ModuleSupport.ExternallySupplied = value is null ? null : value.SuppliesModule; // plan 1801: the boot report
            PartInfoLines.ExternalEngine = value is null ? null : SuppliedEngineOf; // plan 2361 (D): the catalogue card and sort read a DLL engine too
        }
    }

    /// <summary>
    /// Plan 2361 (D): the engine a provider supplies to a part definition, as the catalogue card reads it: its maximum thrust (kN) and vacuum and sea-level
    /// specific impulses. The definition reader's engine (<see cref="DemoEngineModule.TryParseDefinitionEngine"/>), null when it has none.
    /// </summary>
    private static (double MaxThrustKn, double VacuumIsp, double SeaLevelIsp)? SuppliedEngineOf(PartDefinition definition)
    {
        if (!DemoEngineModule.TryParseDefinitionEngine(definition, false, out var spec) || spec is null || spec.VacuumIspSeconds <= 0)
            return null;
        return (spec.MaxThrustKiloNewtons, spec.VacuumIspSeconds, spec.SeaLevelIspSeconds);
    }

    /// <summary>
    /// Plan 1616: the editor controls (sliders and switches, <c>guiActiveEditor</c> fields with an editor control) of <paramref name="definition"/>'s external
    /// modules, with the values the part's kept craft nodes <paramref name="craftModules"/> give them; empty without a provider.
    /// </summary>
    public static IReadOnlyList<ExternalField> EditorFields(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) =>
        Provider?.EditorFields(definition, craftModules) ?? Array.Empty<ExternalField>();

    /// <summary>
    /// Plan 1761: the size, mass and resource capacities the provider's modules give a part built from <paramref name="definition"/> and
    /// <paramref name="craftModules"/> (see <see cref="IExternalModuleProvider.PartScale"/>); null without a provider or when it reports none.
    /// </summary>
    public static ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) =>
        Provider?.PartScale(definition, craftModules);

    /// <summary>Plan 2332 (F1): the engine state of a supplied module of a flight part (see <see cref="IExternalModuleProvider.EngineState"/>); null without a provider.</summary>
    public static ExternalEngineState? EngineStateOf(string partId, int moduleIndex) => Provider?.EngineState(partId, moduleIndex);

    /// <summary>
    /// Plan 2332 (L2): counts the moments the flight state a supplied module reports may have changed: a new provider, and the session's provider step (before
    /// and after it). A value read from <see cref="EngineStateOf"/> is valid until the next count, so a reader may keep it for that long (the engine's
    /// rated numbers and its live flags alike). Bumped by the session; nothing else in the sim writes a module's state between two steps.
    /// </summary>
    public static int FlightStateGeneration { get; private set; }

    /// <summary>Plan 2332 (L2): the session marks a provider step (see <see cref="FlightStateGeneration"/>).</summary>
    public static void MarkFlightStateChanged() => FlightStateGeneration++;

    /// <summary>
    /// Plan 2332 (K): the engine a supplied module of <paramref name="definition"/> runs as in the editor, in its default configuration (see
    /// <see cref="IExternalModuleProvider.EditorEngineState"/>); null without a provider. Cached per definition and module index until the provider changes:
    /// the engine's numbers of the default configuration do not change during a session.
    /// </summary>
    public static ExternalEngineState? EditorEngineStateOf(PartDefinition definition, int moduleIndex)
    {
        // Plan 2363 (A): the provider and the cache it fills are read as one object. Read apart, a provider set between the two reads was asked and
        // its answer stored in the new provider's cache.
        var scope = _editorEngineScope;
        var provider = scope.Provider;
        if (provider is null)
            return null;
        var byIndex = scope.Cache.GetOrCreateValue(definition);
        lock (byIndex)
        {
            if (byIndex.TryGetValue(moduleIndex, out var cached))
                return cached;
        }
        var state = provider.EditorEngineState(definition, moduleIndex);
        // Stored only while the provider that answered is still the current one: a provider set during the call has its own cache.
        if (ReferenceEquals(_editorEngineScope, scope))
            lock (byIndex)
                byIndex[moduleIndex] = state;
        return state;
    }

    /// <summary>
    /// Plan 2332 (K), plan 2363 (A): the editor engine states of one provider, per definition and module index (see <see cref="EditorEngineStateOf"/>). A new
    /// one is made whenever the provider is set, so a cache never holds another provider's answers.
    /// </summary>
    private sealed class EditorEngineScope
    {
        public EditorEngineScope(IExternalModuleProvider? provider) => Provider = provider;

        public IExternalModuleProvider? Provider { get; }

        public System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, Dictionary<int, ExternalEngineState?>> Cache { get; } = new();
    }

    /// <summary>The current editor engine scope (see <see cref="EditorEngineScope"/>); replaced with <see cref="Provider"/>.</summary>
    private static EditorEngineScope _editorEngineScope = new(null);

    /// <summary>
    /// Plan 2110: <paramref name="definition"/> with its stack nodes where the provider's modules put them for a part that has no saved nodes yet (a part
    /// fresh from the catalogue, in hand or just placed: Procedural Parts' decoupler is 0.2 m tall, the config's nodes are 1 m apart). A part whose kept nodes
    /// already carry <c>ATTACHNODE</c> nodes, or with no provider, or whose modules leave the nodes where the config has them, is returned unchanged.
    /// </summary>
    public static PartDefinition WithProviderNodes(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? kept)
    {
        if (Provider is null || (kept is not null && kept.Any(n => n.Name == "ATTACHNODE")))
            return definition;
        if (PartScale(definition, kept)?.AttachNodePositions is not { Count: > 0 } positions)
            return definition;
        var nodes = new List<Periapsis.Data.Config.ConfigNode>();
        foreach (var node in definition.GetAttachmentNodes())
        {
            if (!node.Key.StartsWith("node_stack_", StringComparison.Ordinal) || !positions.TryGetValue(node.Key.Substring("node_stack_".Length), out var p)
                || (System.Math.Abs(p.X - node.PosX) < 1e-5 && System.Math.Abs(p.Y - node.PosY) < 1e-5 && System.Math.Abs(p.Z - node.PosZ) < 1e-5))
                continue;
            var attach = new Periapsis.Data.Config.ConfigNode("ATTACHNODE");
            attach.Add(new Periapsis.Data.Config.ConfigPair("id", node.Key.Substring("node_stack_".Length)));
            attach.Add(new Periapsis.Data.Config.ConfigPair("pos", string.Join(",", new[] { p.X, p.Y, p.Z }.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))));
            nodes.Add(attach);
        }
        return nodes.Count == 0 ? definition : definition.WithSavedAttachNodes(nodes);
    }

    private static bool _freeSlider;

    /// <summary>Plan 1804: the suffix a part window puts on an editor slider's action id when the value is sent free (Shift held).</summary>
    public const string FreeSliderSuffix = "@free";

    /// <summary>Plan 1804: true while an editor slider value is set free (a drag with Shift held): the provider keeps it between the range's ends, unsnapped.</summary>
    public static bool FreeSlider => _freeSlider;

    /// <summary>Plan 1804: sets <see cref="FreeSlider"/> until the returned scope is disposed (the previous value is then restored).</summary>
    public static IDisposable FreeSliderScope(bool free)
    {
        var previous = _freeSlider;
        _freeSlider = free;
        return new FreeSliderRestore(previous);
    }

    private sealed class FreeSliderRestore(bool previous) : IDisposable
    {
        public void Dispose() => _freeSlider = previous;
    }

    /// <summary>Plan 1804: the stop nearest to <paramref name="value"/> (ascending or not).</summary>
    public static double NearestStop(IReadOnlyList<double> stops, double value) =>
        stops.OrderBy(s => System.Math.Abs(s - value)).First();

    /// <summary>
    /// Plan 1616: sets an editor control <paramref name="fieldId"/> (as <see cref="ExternalField.Id"/>) of the part whose kept craft nodes are
    /// <paramref name="craftModules"/>; returns the kept nodes to store (the other kept nodes as they were, the external modules' nodes as they now save), or
    /// null with <paramref name="error"/> set.
    /// </summary>
    public static IReadOnlyList<Periapsis.Data.Config.ConfigNode>? SetEditorField(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules, string fieldId,
        double value, out string? error)
    {
        error = null;
        if (Provider is not { } provider)
        {
            error = "no external module provider";
            return null;
        }
        if (provider.EditorSetField(definition, craftModules, fieldId, value, out error) is not { } saved)
            return null;
        return MergeSavedNodes(provider, craftModules, saved);
    }

    /// <summary>
    /// Plan 1931: adds <paramref name="item"/> to the slot <paramref name="slot"/> of the container's inventory module (the mod's own add, on a throwaway
    /// part loaded from <paramref name="craftModules"/>), and returns the kept nodes the container now saves; null with <paramref name="error"/> set.
    /// </summary>
    public static IReadOnlyList<Periapsis.Data.Config.ConfigNode>? AddEditorItem(PartDefinition container, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules,
        PartDefinition item, int slot, out string? error)
    {
        error = null;
        if (Provider is not { } provider)
        {
            error = "no external module provider";
            return null;
        }
        if (provider.EditorAddItem(container, craftModules, item, slot, out error) is not { } saved)
            return null;
        return MergeSavedNodes(provider, craftModules, saved);
    }

    /// <summary>
    /// Plan 2132: the buttons the mods' modules show for the craft's part <paramref name="partId"/> in the editor (events with <c>guiActiveEditor</c>: KIS's
    /// "Inventory"); none without a provider.
    /// </summary>
    public static IReadOnlyList<ExternalControl> EditorEvents(string partId) => Provider?.EditorEvents(partId) ?? Array.Empty<ExternalControl>();

    /// <summary>Plan 2132: presses editor button <paramref name="id"/> of the craft's part <paramref name="partId"/>. Null when done, else why not.</summary>
    /// <summary>
    /// Before the craft is written (a save or a launch): a part whose modules reshaped it from the parts around it in the editor's ship (a procedural fairing
    /// side: its mesh offset and shape) keeps what its modules save there, as the original's craft file does; the flight's modules read it back and do not
    /// work it out again. Other parts keep their nodes as they are. Returns how many parts changed.
    /// </summary>
    public static int KeepReshapedModuleStates(Periapsis.Sim.Craft.EditorAssemblyDraft draft)
    {
        if (Provider is not { } provider)
            return 0;
        var changed = 0;
        foreach (var entry in draft.Entries.ToList()) // setting kept modules replaces the entry
            if (provider.EditorGeneratedMeshes(entry.EntryId) is { Count: > 0 } && provider.EditorShipSavedNodes(entry.EntryId) is { Count: > 0 } nodes)
            {
                draft.SetKeptModules(entry.EntryId, nodes);
                // The modules may also have moved the part (a fairing side follows the base's connect node as the base resizes): the craft keeps that pose.
                if (provider.EditorShipPartPose(entry.EntryId) is { } pose)
                    draft.SetEntryPoses(new Dictionary<string, Periapsis.Sim.Math.Pose> { [entry.EntryId] = pose });
                changed++;
            }
        return changed;
    }

    public static string? EditorInvokeEvent(string partId, string id) => Provider is { } provider ? provider.EditorInvokeEvent(partId, id) : "no external module provider";

    /// <summary>Plan 2132: the craft's part whose inventory window the provider drew as (<paramref name="owner"/>, <paramref name="windowId"/>); null for any other window.</summary>
    public static string? EditorInventoryPartOfWindow(string owner, int windowId) => Provider?.EditorInventoryPartOfWindow(owner, windowId);

    /// <summary>
    /// Plan 2132: a part dropped on the open inventory window of the craft's part <paramref name="partId"/> (KIS's own editor drop: the part goes into the first free
    /// slot if the module takes it). Returns the kept nodes the container now saves (merged with <paramref name="craftModules"/>); null with <paramref name="error"/> set.
    /// </summary>
    public static IReadOnlyList<Periapsis.Data.Config.ConfigNode>? EditorPutIntoInventory(string partId, PartDefinition item,
        IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules, out string? error)
    {
        error = null;
        if (Provider is not { } provider)
        {
            error = "no external module provider";
            return null;
        }
        if (provider.EditorPutIntoInventory(partId, item, out error) is not { } saved)
            return null;
        return MergeSavedNodes(provider, craftModules, saved);
    }

    /// <summary>Plan 1931: the items of the container's inventory module as "slot=part name" (from the kept nodes loaded again); none without a provider.</summary>
    public static IReadOnlyList<string> EditorItems(PartDefinition container, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) =>
        Provider?.EditorItems(container, craftModules) ?? Array.Empty<string>();

    /// <summary>
    /// Plan 1804: the provider's saved list carries the RESOURCE and ATTACHNODE nodes again (its own rewritten copies): the kept copies of those names are
    /// dropped, or each set doubled them (a tank's capacities on reload). The kept nodes of the provider's own modules are replaced by its saved ones.
    /// </summary>
    private static IReadOnlyList<Periapsis.Data.Config.ConfigNode> MergeSavedNodes(IExternalModuleProvider provider, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules,
        IReadOnlyList<Periapsis.Data.Config.ConfigNode> saved)
    {
        var list = (craftModules ?? Array.Empty<Periapsis.Data.Config.ConfigNode>())
            .Where(n => !(n.GetValues("name") is { Count: > 0 } v && provider.SuppliesModule(v[0].Trim()))
                && !((n.Name == "RESOURCE" || n.Name == "ATTACHNODE") && saved.Any(s => s.Name == n.Name))).ToList();
        list.AddRange(saved);
        return list;
    }

    /// <summary>The per-part map as one save value: each text has the braces and slashes a config value cannot hold percent-encoded, then the pair escaping.</summary>
    public static string Format(IReadOnlyDictionary<string, string> states) =>
        Periapsis.Sim.Save.DockedNamesCodec.Format(states.ToDictionary(kv => kv.Key, kv => Encode(kv.Value), StringComparer.Ordinal));

    /// <summary>The map <see cref="Format"/> wrote, or null.</summary>
    public static IReadOnlyDictionary<string, string>? Parse(string? text) =>
        Periapsis.Sim.Save.DockedNamesCodec.Parse(text) is { } map ? map.ToDictionary(kv => kv.Key, kv => Decode(kv.Value), StringComparer.Ordinal) : null;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, Tuple<IExternalModuleProvider, IReadOnlyList<Periapsis.Sim.Craft.CatalogueAction>>> EditorCache = new();

    /// <summary>
    /// Plan 1614: the actions the editor offers for <paramref name="definition"/>: the catalogued ones, less those of a module the provider runs itself (and the
    /// deploy toggle when its modules replace it), plus the provider's own actions (kind <see cref="Periapsis.Sim.Craft.PartActionKind.External"/>, keyed by
    /// module, ordinal and name as a craft file keys them). Without a provider, exactly <see cref="Periapsis.Sim.Craft.ActionCatalogue.For"/>. Kept per
    /// definition and provider.
    /// </summary>
    public static IReadOnlyList<Periapsis.Sim.Craft.CatalogueAction> EditorActions(PartDefinition definition)
    {
        var catalogued = Periapsis.Sim.Craft.ActionCatalogue.For(definition);
        if (Provider is not { } provider)
            return catalogued;
        if (EditorCache.TryGetValue(definition, out var kept) && ReferenceEquals(kept.Item1, provider))
            return kept.Item2;
        IReadOnlyList<Periapsis.Sim.Craft.CatalogueAction> list = catalogued;
        if (provider.DescribePart(definition) is { } described)
        {
            var merged = new List<Periapsis.Sim.Craft.CatalogueAction>();
            foreach (var a in catalogued)
            {
                if (a.Kind == Periapsis.Sim.Craft.PartActionKind.ModuleBehaviour && described.SuppliedModules.Contains(a.Key.Module))
                    continue;
                if (a.Kind == Periapsis.Sim.Craft.PartActionKind.AnimationToggle && described.ReplacesPortControls)
                    continue;
                merged.Add(a);
            }
            foreach (var c in described.Actions)
                if (!c.ScienceRole)
                    merged.Add(new Periapsis.Sim.Craft.CatalogueAction(new Periapsis.Sim.Craft.ActionKey(c.Module, c.ModuleOrdinal, c.Name), c.Label,
                        Periapsis.Sim.Craft.PartActionKind.External, (Periapsis.Sim.Craft.ActionGroupFlags)c.DefaultGroups));
            list = merged;
        }
        EditorCache.AddOrUpdate(definition, Tuple.Create(provider, list));
        return list;
    }

    /// <summary>
    /// Plan 1617: <paramref name="panels"/> without the panels a provider supplies: a part whose solar entry is the stock equivalent of a plugin module
    /// (<see cref="Periapsis.Data.Parts.Modules.ModuleBehaviourDefinition.StockEquivalents"/>) that the provider runs from the mod's own code. Without it both made
    /// charge (Near Future Solar's curved panel: the DLL's and the port's). Unchanged without a provider.
    /// </summary>
    public static IReadOnlyDictionary<string, Periapsis.Data.Parts.SolarPanelEntry> WithoutSuppliedSolar(IReadOnlyDictionary<string, Periapsis.Data.Parts.SolarPanelEntry> panels,
        IEnumerable<PartDefinition> parts)
    {
        if (Provider is not { } provider)
            return panels;
        Dictionary<string, Periapsis.Data.Parts.SolarPanelEntry>? kept = null;
        foreach (var part in parts)
        {
            if (!panels.ContainsKey(part.Name))
                continue;
            foreach (var node in part.SourceNode.Nodes)
            {
                if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal) || node.GetValues("name") is not { Count: > 0 } n)
                    continue;
                var name = n[0].Trim();
                if (!provider.SuppliesModule(name) || !Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.TryGet(name, out var definition))
                    continue;
                if (definition.StockEquivalents(node).Any(s => s.GetValues("name") is { Count: > 0 } sn
                    && (sn[0].Trim() == Periapsis.Data.Parts.SolarPanelData.ModuleNameDeployable || sn[0].Trim() == Periapsis.Data.Parts.SolarPanelData.ModuleNameFixed)))
                {
                    kept ??= new Dictionary<string, Periapsis.Data.Parts.SolarPanelEntry>(panels, StringComparer.Ordinal);
                    kept.Remove(part.Name);
                    break;
                }
            }
        }
        return kept ?? panels;
    }

    /// <summary>Plan 1615: the editor part-window lines of <paramref name="definition"/>'s external modules (label, value); empty without a provider.</summary>
    public static IReadOnlyList<(string Label, string Value)> EditorReadouts(PartDefinition definition) =>
        Provider?.DescribePart(definition)?.Readouts ?? Array.Empty<(string, string)>();

    private static string Encode(string s) => s.Replace("%", "%25").Replace("{", "%7B").Replace("}", "%7D").Replace("/", "%2F");

    private static string Decode(string s) => s.Replace("%2F", "/").Replace("%7D", "}").Replace("%7B", "{").Replace("%25", "%");
}

/// <summary>Plan 1611: makes the externally supplied modules of a part.</summary>
/// <summary>
/// Plan 1760: the flight's vessel links as a provider may make them (<see cref="IExternalModuleProvider.SupplyVesselLinks"/>). Vessels are named by their
/// keys, the vessel's pid in the flight (the key a provider's vessel state carries); a key that names no vessel of the flight is refused.
/// </summary>
public interface IExternalVesselLinks
{
    /// <summary>
    /// Links two vessels: a <see cref="TetherKind.Rigid"/> or <see cref="TetherKind.Rope"/> of rest length <paramref name="restLength"/> metres. A rest
    /// length of zero or less is the distance the two vessels have when the link is made. Returns a handle for <see cref="Unlink"/>, or null when the link
    /// is refused (the same vessel, or a key that names no vessel).
    /// </summary>
    int? Link(string vesselKeyA, string vesselKeyB, TetherKind kind, double restLength);

    /// <summary>
    /// Plan 2120: the same link with its ends at the parts named <paramref name="partIdA"/> and <paramref name="partIdB"/> (their instance ids): the rope is
    /// measured between those two parts, not between the vessels' centres of mass, so a hook hangs the cable's length below the winch it hangs from.
    /// Default: the link of <see cref="Link(string, string, TetherKind, double)"/>.
    /// </summary>
    int? Link(string vesselKeyA, string vesselKeyB, TetherKind kind, double restLength, string? partIdA, string? partIdB) =>
        Link(vesselKeyA, vesselKeyB, kind, restLength);

    /// <summary>
    /// Plan 2122: the same link with each end at a point of its part: <paramref name="offsetA"/> and <paramref name="offsetB"/> are the end's place from the
    /// part's origin in its vessel's assembly frame (m), the joint's own anchor (a cable's end at a winch's node and at a hook's node, not at their centres).
    /// Default: the link of the overload without offsets.
    /// </summary>
    int? Link(string vesselKeyA, string vesselKeyB, TetherKind kind, double restLength, string? partIdA, string? partIdB,
        (double X, double Y, double Z) offsetA, (double X, double Y, double Z) offsetB) =>
        Link(vesselKeyA, vesselKeyB, kind, restLength, partIdA, partIdB);

    /// <summary>
    /// Plan 2126: the same link with a break force: the link breaks (and is removed) when the force it holds, per physics tick, exceeds
    /// <paramref name="breakForceNewtons"/>. Infinity never breaks. Default: the link without a break force.
    /// </summary>
    int? Link(string vesselKeyA, string vesselKeyB, TetherKind kind, double restLength, string? partIdA, string? partIdB,
        (double X, double Y, double Z) offsetA, (double X, double Y, double Z) offsetB, double breakForceNewtons) =>
        Link(vesselKeyA, vesselKeyB, kind, restLength, partIdA, partIdB, offsetA, offsetB);

    /// <summary>
    /// Plan 2302: makes the link of this handle soft: a spring of <paramref name="stiffnessNewtonsPerMetre"/> (N/m) and a damper of
    /// <paramref name="dampingNewtonSecondsPerMetre"/> (N s/m) on its stretch, as a mod's joint limit with a spring has (Unity's soft joint limit). Zero stiffness
    /// keeps it hard. Default: nothing (the link stays hard).
    /// </summary>
    void SetLinkSpring(int handle, double stiffnessNewtonsPerMetre, double dampingNewtonSecondsPerMetre)
    {
    }

    /// <summary>
    /// Plan 2305: sets the angular limits of the link of this handle: a cone of <paramref name="coneRadians"/> (rad, the swing of each craft's link axis from
    /// the link's direction when it was made; infinity: none) and the locked angular axes, unit vectors in the first vessel's frame (empty: none locked). A
    /// mod's joint gives them from its angular limits (Unity's ConfigurableJoint). Default: nothing (the link turns nothing).
    /// <para>
    /// Plan 2310: and the twist limit (the joint's angular X limit about the link's direction): <paramref name="twistLowRadians"/> and
    /// <paramref name="twistHighRadians"/> (rad; negative and positive infinity: none), with the soft limit's spring (N m/rad) and damper (N m s/rad); a zero
    /// spring is a hard limit.
    /// </para>
    /// </summary>
    void SetLinkAngular(int handle, double coneRadians, IReadOnlyList<(double X, double Y, double Z)> lockedAxesInA,
        double twistLowRadians = double.NegativeInfinity, double twistHighRadians = double.PositiveInfinity, double twistSpring = 0, double twistDamping = 0)
    {
    }

    /// <summary>Plan 2126: whether the link of this handle is still held (false once the flight broke it at its break force, or removed it). Default: true.</summary>
    bool IsHeld(int handle) => true;

    /// <summary>Plan 2126: the force (N) a link of this handle broke at, or zero when it did not break.</summary>
    double BrokenForce(int handle) => 0.0;

    /// <summary>Removes a link by its handle. False when no such link is held.</summary>
    bool Unlink(int handle);
}

/// <summary>
/// Plan 1898: an optional face of a provider. Its modules may re-price the space centre's upgradable buildings (a mod's own level costs on the
/// building objects it reads). The career takes the costs and level counts over its install figures (<see cref="FacilityPrices.WithCosts"/>).
/// Engine-neutral: the sim names no mod.
/// </summary>
public interface IExternalFacilityLevels
{
    /// <summary>
    /// The cost of each level of each building the provider priced, by roster name (<c>VehicleAssemblyBuilding</c>, ...); index = level - 1, so the list's
    /// length is the building's level count. Null or empty when the provider priced none.
    /// </summary>
    IReadOnlyDictionary<string, double[]>? FacilityCosts();

    /// <summary>
    /// Plan 2160: the limit figures (part count, mass, size, crew, contracts, ...) the provider's mod answers for each level of each building, as rows of the career's
    /// limits table (<see cref="Periapsis.Sim.Career.FacilityLimitRow"/>; a null value is "no limit"). Only the stats the mod itself answers are listed, so the career keeps
    /// its own figure for every other. Null or empty when the mod answers none.
    /// </summary>
    IReadOnlyList<Periapsis.Sim.Career.FacilityLimitRow>? FacilityLimitRows() => null;
}

public interface IExternalModuleProvider
{
    /// <summary>The part's external modules, or null when the provider supplies none of its MODULE nodes.</summary>
    IExternalPart? CreatePart(ExternalPartRequest request);

    /// <summary>
    /// The session is about to make several parts one after another (the parts of a resumed flight). A provider may hold the last step of a part that has a
    /// saved state until <see cref="EndPartBatch"/>, so a saved link finds the part at its other end (the original starts a vessel's parts when the whole
    /// vessel is made). The default does nothing.
    /// </summary>
    void BeginPartBatch() { }

    /// <summary>
    /// A flight session starts using the provider (its first part is about to be made). What an earlier session left in the provider (a flight that was left by a
    /// quickload, a revert or a return to the space centre never says so part by part) is released first: a person's inventory must not exist twice, once as the old
    /// flight's part and once as this one's. Default: ignored.
    /// </summary>
    void BeginFlightSession() { }

    /// <summary>Every part of the batch is made: the provider finishes the parts it held (see <see cref="BeginPartBatch"/>).</summary>
    void EndPartBatch() { }

    /// <summary>
    /// Plan 1932: runs <paramref name="action"/> with the provider's working folder held for every provider call inside it (a provider that enters its
    /// install folder for each call makes the folder change twice per call: about 0.3 ms each on Windows, 70 ms a frame for 73 parts). The default runs it as it is.
    /// </summary>
    void HoldWorkingFolder(Action action) => action();

    /// <summary>
    /// Plan 1612: one session step: mirror every loaded vessel that has external parts (the controlled one first, <see cref="ExternalVesselState.Active"/>),
    /// then advance the provider's world by <paramref name="seconds"/> once.
    /// </summary>
    void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels);

    /// <summary>
    /// Plan 2311 (slice B): the people a mod removed from a loaded craft since the last call (killed or missing, or gone from every seat without an EVA or a
    /// transfer), then forgotten. The session takes each off the craft's crew. Default: none.
    /// </summary>
    IReadOnlyList<ExternalCrewLoss> TakeCrewLosses() => Array.Empty<ExternalCrewLoss>();

    /// <summary>
    /// Plan 2333: the people whose type a mod changed since the last call (a hibernating person becomes a Tourist, and back), then forgotten. The session sets the
    /// roster's type to it, as the original's roster shows the person's current type. Default: none.
    /// </summary>
    IReadOnlyList<ExternalCrewTypeChange> TakeCrewTypeChanges() => Array.Empty<ExternalCrewTypeChange>();

    /// <summary>
    /// Plan 2318: the player switches control from one craft to another, before anything is mirrored (the original's <c>onVesselSwitching</c>, which a
    /// life-support mod reads to record the people of the craft it leaves while that craft's parts still hold them). <paramref name="fromKey"/> is the
    /// craft leaving control, <paramref name="toKey"/> the one taking it (the keys of <see cref="ExternalVesselKey"/>). Default: nothing.
    /// </summary>
    void VesselSwitching(string fromKey, string toKey) { }

    /// <summary>
    /// Plan 2311 (slice B): what the mods changed in the resources of unloaded craft (the difference from the last write, found by the last
    /// <see cref="MirrorUnloaded"/>), then forgotten. The session applies each delta to the part's tank. Default: none.
    /// </summary>
    IReadOnlyList<ExternalUnloadedResourceChange> TakeUnloadedResourceChanges() => Array.Empty<ExternalUnloadedResourceChange>();

    /// <summary>
    /// Plan 1760: the flight's vessel links, given to the provider once (before its first step), so a mod's joint that joins two craft can hold them
    /// in the flight. Default: ignored.
    /// </summary>
    void SupplyVesselLinks(IExternalVesselLinks links)
    {
    }

    /// <summary>
    /// Plan 2119 (slice 2): what the head must know about the provider's use of the keyboard this frame, or null when the provider reads none (the head then
    /// forwards nothing and suppresses none of its own keys). Not null while a person on EVA is the controlled vessel and a mod's module on them reads keys (KIS's
    /// kerbal). Read by the head each frame before its own keys. Default: null.
    /// </summary>
    ExternalInputClaim? InputClaim() => null;

    /// <summary>
    /// Plan 2119 (slice 2): the keys the provider's modules read for a person on EVA whether or not one is outside (the key-bindings screen lists them, read only,
    /// beside the head's own so a conflict shows). Empty when no mod reads any. Default: none.
    /// </summary>
    IReadOnlyList<ExternalKeyUse> InputKeys() => Array.Empty<ExternalKeyUse>();

    /// <summary>
    /// Plan 2119 (slice 2): the keyboard and mouse as the player has them this frame, sent while <see cref="InputClaim"/> is not null (and once, empty, when it
    /// stops, so no key stays down). The provider gives them to its stand-in input; the physics tick that follows reads them. Default: ignored.
    /// </summary>
    void Input(ExternalKeyState state)
    {
    }

    /// <summary>
    /// Plan 2119 (slice 3): the flight camera as it is this frame, sent after <see cref="Input"/> while <see cref="InputClaim"/> is not null. The provider points
    /// its stand-in cameras at it (a mod's ray through the pointer then meets what the player sees) and works out which part the pointer is over. Default: ignored.
    /// </summary>
    void SetCamera(ExternalCameraState camera)
    {
    }

    /// <summary>
    /// Plan 2118: the parts a loaded mod decoupled from their parents since the last call (a winch lets a hook go), once each. The provider has already made a
    /// stand-in vessel of its own for each cut subtree under a provisional key; the flight splits its vessel the same way and answers with
    /// <see cref="ConfirmDecouple"/>. Default: none.
    /// </summary>
    IReadOnlyList<ExternalDecoupleRequest> TakeDecoupleRequests() => Array.Empty<ExternalDecoupleRequest>();

    /// <summary>
    /// Plan 2118: the flight's answer to <see cref="TakeDecoupleRequests"/>: the vessel the cut subtree is now in (<paramref name="vesselKey"/>), or null when
    /// the split was refused. The provider renames its provisional vessel. Default: ignored.
    /// </summary>
    void ConfirmDecouple(string provisionalKey, string? vesselKey)
    {
    }

    /// <summary>
    /// Plan 2119 (slice 4): the part definitions by name, given once per provider, so a mod that makes a part out of nothing (KIS puts an item from a backpack
    /// into the world) can build its stand-in part. Default: ignored.
    /// </summary>
    void SupplyPartDefinitions(Func<string, PartDefinition?> definitionOf)
    {
    }

    /// <summary>
    /// Plan 2120: the pieces a loaded mod put back onto the vessel they came off (a winch's hook reeled home): the piece's vessel key, the vessel key it
    /// rejoins and the ids of the parts that move. The provider has already put the stand-in parts back in one vessel; the flight merges the piece's parts
    /// into the host's at their own poses and answers with <see cref="ConfirmCouple"/>. Default: none.
    /// </summary>
    IReadOnlyList<ExternalCoupleRequest> TakeCoupleRequests() => Array.Empty<ExternalCoupleRequest>();

    /// <summary>Plan 2120: the flight's answer to <see cref="TakeCoupleRequests"/>: true when the piece is part of the host now. Default: ignored.</summary>
    void ConfirmCouple(ExternalCoupleRequest request, bool merged)
    {
    }

    /// <summary>
    /// Plan 2119 (slice 4): what a mod did to the world since the last call, once each: a part it made and put down, a vessel it moved, a part it took into an
    /// inventory (<see cref="ExternalWorldChange"/>). The provider has already made the change in its own world; the flight carries it out in the sim and answers
    /// with <see cref="ConfirmWorldChange"/>. Default: none.
    /// </summary>
    IReadOnlyList<ExternalWorldChange> TakeWorldChanges() => Array.Empty<ExternalWorldChange>();

    /// <summary>
    /// Plan 2125: the on-screen messages the loaded mods have up now (each within its own duration, a mod's hint such as "[Y]: Pickup connector" posted every frame
    /// while it applies), oldest first, at most <paramref name="most"/>. The head shows them near the board prompt. Default: none.
    /// </summary>
    IReadOnlyList<string> ScreenMessages(int most) => Array.Empty<string>();

    /// <summary>
    /// Plan 2119 (slice 4): the flight's answer to a change of <see cref="TakeWorldChanges"/>: <paramref name="vesselKey"/> is the sim vessel the change now is
    /// (the new vessel of a dropped part, the vessel that was moved) or null with <paramref name="refusal"/> saying why the sim did not carry it out; the
    /// provider then puts its own world back (a dropped part's stand-in is removed, a moved vessel returns to where the sim has it, a consumed part is made again).
    /// Default: ignored.
    /// </summary>
    void ConfirmWorldChange(string provisionalKey, string? vesselKey, string? refusal)
    {
    }

    /// <summary>
    /// Plan 2119 (slice 4): the mass the modules of vessel <paramref name="vesselKey"/> add to it beyond its parts' own (a person's backpack: what KIS's inventory
    /// holds), kilograms. The flight adds it to the vessel's mass. Default: 0.
    /// </summary>
    double CarriedMassKg(string vesselKey) => 0.0;

    /// <summary>
    /// The parts of the flight whose modules' mass (<c>IPartMassModifier</c>: what KIS's inventory holds) is not what it was when the part was first seen, since the last
    /// call, once each: the part's id, its vessel's key and the change from that first reading, kilograms (signed, the whole change so far, not a step of it). The flight
    /// adds it to the part's mass (<c>CraftAssemblyPart.ExternalMassKg</c>), so an item taken out of a container or put into it moves the craft's mass, centre of mass and
    /// inertia. Cheap: only the parts with such a module are read, and nothing is listed while no value changed. Default: none.
    /// </summary>
    IReadOnlyList<ExternalPartMassChange> TakePartMassChanges() => Array.Empty<ExternalPartMassChange>();

    /// <summary>
    /// Plan 2119 (slice 8): true while the person of vessel <paramref name="vesselKey"/> carries a mod's own inventory on their stand-in part (KIS's backpack). The flight
    /// then hides the stock backpack slots and the stock construction crane for that person: the mod's inventory and tools do that work. Read every frame by the head's
    /// windows, so the provider keeps the answer, not a search. Default: false.
    /// </summary>
    bool PersonInventoryLive(string vesselKey) => false;

    /// <summary>
    /// Plan 2119 (slice 8): puts one item of part <paramref name="partName"/> into the mod's inventory of the person of vessel <paramref name="vesselKey"/>, in the first
    /// free slot, when it fits (the slots and the volume cap are the mod's own). True when it went in; false, with nothing changed, when it did not. The flight uses this
    /// to move what a person carried in the stock backpack into the mod's one when they step out. Default: false.
    /// </summary>
    bool GivePersonItem(string vesselKey, string partName) => false;

    /// <summary>
    /// Plan 2119 (slice 5): the objects a mod shows in the world right now, for the head to draw (KIS's placement pointer while it runs). Read every frame by the
    /// head, so it is a small list kept by the provider. Default: none.
    /// </summary>
    IReadOnlyList<ExternalWorldObject> WorldObjects() => Array.Empty<ExternalWorldObject>();

    /// <summary>
    /// Plan 2119 (slice 7): the poses of the bones of the controlled person's figure (<see cref="ExternalBonePose"/>), sent by the head every frame while
    /// <see cref="InputClaim"/> is not null, before the physics tick. The provider writes them to the bones of its stand-in kerbal, so what a mod holds in the hand
    /// (KIS's equipped tool) follows the hand the player sees. Default: ignored.
    /// </summary>
    void SetBonePoses(IReadOnlyList<ExternalBonePose> bones)
    {
    }

    /// <summary>
    /// Plan 1614: what a part's external modules offer the editor (no flight): their action-group actions, the MODULE names they run and whether they replace the
    /// port's deploy toggle. Null when the provider supplies none of its modules. Default: null.
    /// </summary>
    ExternalEditorPart? DescribePart(PartDefinition definition) => null;

    /// <summary>Plan 1616: whether a MODULE of this name runs from the provider (its craft node is then kept with the part). Default: no.</summary>
    bool SuppliesModule(string moduleName) => false;

    /// <summary>Plan 1616: see <see cref="ExternalModules.EditorFields"/>. Default: none.</summary>
    IReadOnlyList<ExternalField> EditorFields(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => Array.Empty<ExternalField>();

    /// <summary>
    /// Plan 1616: sets an editor control on a part built from <paramref name="definition"/> and <paramref name="craftModules"/>; returns the MODULE nodes the
    /// provider's modules of the part now save (in config order), or null with <paramref name="error"/>. Default: refused.
    /// </summary>
    IReadOnlyList<Periapsis.Data.Config.ConfigNode>? EditorSetField(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules, string fieldId, double value,
        out string? error)
    {
        error = "not supported";
        return null;
    }

    /// <summary>
    /// Plan 1931: adds <paramref name="item"/> to slot <paramref name="slot"/> of a container's inventory module, through the mod's own add (KIS's
    /// <c>AddItem(Part, int, int)</c>), on a part built from <paramref name="craftModules"/>; returns the MODULE nodes the container's supplied modules now
    /// save, or null with <paramref name="error"/>. Default: refused.
    /// </summary>
    IReadOnlyList<Periapsis.Data.Config.ConfigNode>? EditorAddItem(PartDefinition container, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules,
        PartDefinition item, int slot, out string? error)
    {
        error = "not supported";
        return null;
    }

    /// <summary>Plan 2132: see <see cref="ExternalModules.EditorEvents"/>. Default: none.</summary>
    IReadOnlyList<ExternalControl> EditorEvents(string partId) => Array.Empty<ExternalControl>();

    /// <summary>Plan 2132: see <see cref="ExternalModules.EditorInvokeEvent"/>. Default: refused.</summary>
    string? EditorInvokeEvent(string partId, string id) => "not supported";

    /// <summary>Plan 2132: see <see cref="ExternalModules.EditorInventoryPartOfWindow"/>. Default: none.</summary>
    string? EditorInventoryPartOfWindow(string owner, int windowId) => null;

    /// <summary>Plan 2132: the module's own add of <paramref name="item"/> into the inventory of the craft's part <paramref name="partId"/>, on the live editor part; the nodes it now saves. Default: refused.</summary>
    IReadOnlyList<Periapsis.Data.Config.ConfigNode>? EditorPutIntoInventory(string partId, PartDefinition item, out string? error)
    {
        error = "not supported";
        return null;
    }

    /// <summary>Plan 1931: the items of a container's inventory module as "slot=part name", read from a part built from <paramref name="craftModules"/>. Default: none.</summary>
    IReadOnlyList<string> EditorItems(PartDefinition container, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => Array.Empty<string>();

    /// <summary>
    /// Plan 1761: the part's size, mass and resource capacities as its supplied modules leave them with <paramref name="craftModules"/> (a scaling mod
    /// resizes a part at run time, so the config's numbers no longer hold). Null when the provider has nothing to report. Default: null.
    /// </summary>
    ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;

    /// <summary>
    /// Plan 2332 (F1): the engine a supplied module runs as, read from the module after its own code set it (a DLL engine whose maximum thrust comes from
    /// its configs at load). <paramref name="moduleIndex"/> is the module's position among the part's MODULE nodes in definition order (the config's
    /// index, as the native host counts it). Null when the module is not an engine the provider can read. Default: null.
    /// </summary>
    ExternalEngineState? EngineState(string partId, int moduleIndex) => null;

    /// <summary>
    /// Plan 2332 (K): the engine a supplied module of a part definition runs as in the editor, read from a throwaway editor part of the definition (no flight
    /// part, no craft nodes). <paramref name="moduleIndex"/> counts the definition's MODULE nodes as <see cref="EngineState"/> does. Null when the module is not
    /// an engine the provider can read. Default: null. Read through <see cref="ExternalModules.EditorEngineStateOf"/>, which caches it.
    /// </summary>
    ExternalEngineState? EditorEngineState(PartDefinition definition, int moduleIndex) => null;

    /// <summary>
    /// Plan 1614: the crafts beyond the load range (none of their modules run), as their saved forms: the provider shows them to addons as unloaded vessels
    /// (the original's <c>ProtoVessel</c>s, which DMagic's seismic pairing reads). The whole list each time; a vessel left out is gone. Default: ignored.
    /// </summary>
    void MirrorUnloaded(IReadOnlyList<ExternalUnloadedVessel> vessels)
    {
    }

    /// <summary>
    /// Plan 1633: the particles the modules' own particle systems hold after the last step (a mod's engine smoke), one cloud per system with particles; an
    /// empty list when none holds any. Read by a head once a frame; the same list is returned until the next step. Default: none.
    /// </summary>
    IReadOnlyList<ExternalParticleCloud> Particles() => Array.Empty<ExternalParticleCloud>();

    /// <summary>
    /// Plan 1763: the model objects a part's modules turned off (or on again) since the last call, one entry per part whose set changed (an empty
    /// <see cref="ExternalHiddenObjects.Names"/> when all are on again). Read once a step, after <see cref="Step"/>. Default: none.
    /// </summary>
    IReadOnlyList<ExternalHiddenObjects> TakeHiddenObjectChanges() => Array.Empty<ExternalHiddenObjects>();

    /// <summary>Plan 1763: the model objects an editor part's modules have turned off now (by the editor entry id). Default: none.</summary>
    IReadOnlyList<string> EditorHiddenObjects(string partId) => Array.Empty<string>();

    /// <summary>Plan 1763: a number that changes each time the editor craft is taken, so an editor head re-reads <see cref="EditorHiddenObjects"/>. Default: 0.</summary>
    int EditorHiddenVersion => 0;

    /// <summary>
    /// The meshes the modules rebuilt on the editor craft's part <paramref name="partId"/> (its entry id) since its model was built, in the part's frame: a
    /// shape that depends on the parts around it (a procedural fairing side around its payload). Read after <see cref="SupplyEditorCraft"/>. Default: none.
    /// </summary>
    IReadOnlyList<ExternalPartMesh>? EditorGeneratedMeshes(string partId) => null;

    /// <summary>
    /// The MODULE, RESOURCE and node nodes the editor craft's part <paramref name="partId"/> saves now (its modules' OnSave in the editor's ship, where
    /// they see the parts around them). Default: none.
    /// </summary>
    IReadOnlyList<Periapsis.Data.Config.ConfigNode>? EditorShipSavedNodes(string partId) => null;

    /// <summary>The pose of the editor craft's part <paramref name="partId"/> in the craft's frame as its modules left it in the editor's ship. Default: none.</summary>
    Periapsis.Sim.Math.Pose? EditorShipPartPose(string partId) => null;

    /// <summary>
    /// Plan 2340: how far the loaded mods have widened the editor's limits (camera distance and height, build space, the building's scale and visibility)
    /// as they stand now, in the editor scene; <see cref="ExternalEditorLimits.Identity"/> outside it or when nothing changed. Cheap: a head may read it
    /// every frame. Default: unchanged.
    /// </summary>
    ExternalEditorLimits EditorLimits => ExternalEditorLimits.Identity;

    /// <summary>
    /// Plan 1788: the model objects of a part definition that its DLL modules hide before anything is placed (a placeholder a module turned into a depth mask), by
    /// object name: the part-list preview and a freshly built template hide them. Built once per definition. Default: none.
    /// </summary>
    IReadOnlyList<string> PreviewHiddenObjects(PartDefinition definition) => Array.Empty<string>();

    /// <summary>
    /// Plan 1765: the mesh and line objects the modules' own code made under the parts of loaded vessels (a mod's cable or pipe, drawn from a
    /// cylinder it scales and turns, or a line it sets the points of), in each part's own frame. A new list only when an object was added, removed or
    /// changed since the last step (the same list is returned otherwise), so a head compares references. Default: none.
    /// </summary>
    IReadOnlyList<ExternalRenderObject> RenderObjects() => Array.Empty<ExternalRenderObject>();

    /// <summary>Plan 1617: the windows the provider's immediate-mode GUI drew in its last pass (draw order, later on top). Default: none.</summary>
    IReadOnlyList<ExternalGuiWindow> GuiWindows() => Array.Empty<ExternalGuiWindow>();

    /// <summary>Plan 1617: one input for those windows; the provider answers it in a GUI pass at once, and <see cref="GuiWindows"/> then shows the result. Default: ignored.</summary>
    void GuiInput(ExternalGuiInput input)
    {
    }

    /// <summary>
    /// Whether the last <see cref="ExternalGuiInputKind.Press"/> (a mouse down in a window) left the press to the window's own drag area: false when a
    /// control of the window used the press (a slot that reads the mouse event), as the engine's drag-window call does not start a drag on a used press.
    /// A head starts moving the window only when this is true. Default: true (a window with no event-reading controls).
    /// </summary>
    bool GuiPressStartsDrag => true;

    /// <summary>
    /// Plan 2036: the player closed a window (the close X in its title strip). The provider presses the toolbar button the window belongs to (a second
    /// press, as the rail's press is), so the mod's own state follows; a window with no button is hidden until the mod shows it again. Default: ignored.
    /// </summary>
    void GuiClose(string owner, int id)
    {
    }

    /// <summary>
    /// Plan 1619: the provider's toolbar buttons (a mod's stock-toolbar button), in the order added; a new list whenever one is added, removed, pressed or
    /// changes its picture, so a head can compare by reference. Default: none.
    /// </summary>
    IReadOnlyList<ExternalToolbarButton> ToolbarButtons() => Array.Empty<ExternalToolbarButton>();

    /// <summary>
    /// Plan 2158: the part-list filters the loaded mods added to the editor (a mod adds them when the editor's toolbar is ready, which the scene start fires),
    /// each with the parts its test accepts now. A new list for every editor start. Default: none.
    /// </summary>
    IReadOnlyList<ExternalPartFilter> PartFilters() => Array.Empty<ExternalPartFilter>();

    /// <summary>Plan 1619: a press of the toolbar button <paramref name="key"/> (on to off or off to on); the provider runs a GUI pass at once. Default: ignored.</summary>
    void ToolbarPress(string key)
    {
    }

    /// <summary>Plan 1620: the pointer entered (<paramref name="over"/> true) or left a toolbar button; the provider runs the mod's hover callback. Default: ignored.</summary>
    void ToolbarHover(string key, bool over)
    {
    }

    /// <summary>
    /// Plan 1620: the head changed scene (the space centre, the editor, the flight, the tracking station). The provider ends the scene before (its addons, its
    /// toolbar, its scenario modules, saving them), then starts the new one's. Default: ignored.
    /// </summary>
    void EnterScene(ExternalScene scene)
    {
    }

    /// <summary>
    /// Plan 1624: the system's bodies outside a flight (the space centre and the editor list them in mods' situation panels). A flight mirrors them every
    /// step itself. Default: ignored.
    /// </summary>
    void SupplySceneBodies(IReadOnlyList<ExternalBody> bodies)
    {
    }

    /// <summary>
    /// The surface a flight rests things on, by place: <paramref name="heightAbove"/> gives how far a point of the provider's world (metres, its axes, the
    /// controlled vessel at the origin) is above the surface under it along the local up (the drawn terrain, or the pad deck inside its footprint: the surface
    /// the sim lets a dropped item rest on), null when there is none; <paramref name="normalAt"/> gives that surface's unit normal there in the same world.
    /// A cast against the ground answers from it (a placement preview sits where the item will rest). Called on the main thread. Default: ignored.
    /// </summary>
    void SupplySurface(Func<(double X, double Y, double Z), double?> heightAbove, Func<(double X, double Y, double Z), (double X, double Y, double Z)?> normalAt)
    {
    }

    /// <summary>
    /// Plan 1629: the terrain: height above sea level in metres of a body (by name) at a latitude and longitude in degrees, in the frame the vessel mirror's
    /// latitude and longitude are measured in; null where the body has no terrain. Must be safe to call from any thread. Default: ignored.
    /// </summary>
    void SupplyTerrain(Func<string, double, double, double?> heightAt)
    {
    }

    /// <summary>
    /// Plan 1685: the bodies' biome maps: <paramref name="biomesOf"/> lists a body's biomes in its map's order (null for a body without a map), and
    /// <paramref name="indexAt"/> gives the index into that list at a latitude and longitude in degrees (the vessel mirror's frame, as
    /// <see cref="SupplyTerrain"/>), null off the map. Must be safe to call from any thread. Default: ignored.
    /// </summary>
    void SupplyBiomes(Func<string, IReadOnlyList<ExternalBiome>?> biomesOf, Func<string, double, double, int?> indexAt)
    {
    }

    /// <summary>
    /// Plan 1639: the career mods read (contract packs gate their tiers on it): funds, reputation, science and the world firsts reached. Called when a game
    /// scene starts and whenever one of them changes. Default: ignored.
    /// </summary>
    void SupplyCareer(ExternalCareer career)
    {
    }

    /// <summary>Plan 1639: the contracts the provider's mods offer now (a contract pack's offers), for a head to list. Default: none.</summary>
    IReadOnlyList<ExternalOfferedContract> OfferedContracts() => Array.Empty<ExternalOfferedContract>();

    /// <summary>
    /// Plan 1644: the player accepts the mod contract <paramref name="id"/> (an <see cref="ExternalOfferedContract.Id"/>): it becomes active and its
    /// parameters are tracked. False when no offered contract has that id. Default: false.
    /// </summary>
    bool AcceptContract(string id) => false;

    /// <summary>
    /// Plan 2071: the player turns the offered mod contract <paramref name="id"/> down (its offer is withdrawn). False when no offered contract has that id
    /// or the mod does not allow it. Default: false.
    /// </summary>
    bool DeclineContract(string id) => false;

    /// <summary>Plan 1644: the mods' active contracts with their parameters' states, for a head to list. Default: none.</summary>
    IReadOnlyList<ExternalActiveContract> ActiveContracts() => Array.Empty<ExternalActiveContract>();

    /// <summary>
    /// Plan 2077: the mods' finished contracts (completed, failed, cancelled or declined), for Mission Control's Archived list; their
    /// <see cref="ExternalActiveContract.State"/> says which. Default: none.
    /// </summary>
    IReadOnlyList<ExternalActiveContract> FinishedContracts() => Array.Empty<ExternalActiveContract>();

    /// <summary>
    /// Plan 1644: the player is in the internal view of loaded part <paramref name="partId"/> (null: left it). A mod that draws cockpit screens only
    /// updates them while the player sits in the pod. Default: ignored.
    /// </summary>
    void EnterIva(string? partId)
    {
    }

    /// <summary>
    /// Plan 1647: the pictures the mods drew for the screens of the internal space the player sits in (<see cref="EnterIva"/>), for a head to put on
    /// the screens' models. Default: none.
    /// </summary>
    IReadOnlyList<ExternalIvaScreen> IvaScreens() => Array.Empty<ExternalIvaScreen>();

    /// <summary>Plan 1624: the air of a body at an altitude, for mods that ask (any scene). Default: ignored (mods read vacuum).</summary>
    void SupplyAtmosphere(ExternalAtmosphere atmosphere)
    {
    }

    /// <summary>
    /// Plan 1625: true when the provider runs vessel-level code (a mod's vessel modules) that needs every loaded vessel stepped with all its parts and
    /// each part's own resources, not only vessels with supplied parts. Default: false.
    /// </summary>
    bool WantsWholeVessels => false;

    /// <summary>
    /// Plan 1642: true when the provider runs flight code no craft part names (a mod made only of addons and scenarios, such as an alarm clock): the
    /// flight steps it with at least the controlled vessel even when no loaded part has its modules. Default: false.
    /// </summary>
    bool WantsFlightSteps => false;

    /// <summary>
    /// Plan 2169: whether the next <see cref="Step"/> runs the mods' immediate-mode GUI pass (their OnGUI calls). The original draws once per rendered frame, however many physics ticks the frame
    /// ran under physics warp; the session says false for every tick of a frame but its last. Default: nothing to say (a provider without a GUI pass ignores it); a provider that never was told runs the pass in every step.
    /// </summary>
    void SetGuiPassDue(bool due) { }

    /// <summary>
    /// Plan 1642: true when a loaded mod turned the stock alarm clock off (the original's stock alarm-clock disabler); the head then hides its own
    /// alarm clock and stops it firing. Default: false.
    /// </summary>
    bool StockClockDisabled => false;

    /// <summary>
    /// Plan 1653: true once after a loaded mod asked the game to stop time warp (an alarm that kills the warp); the session hands it to the head with
    /// its own alarms' warp kill, so the head's rate goes back to 1x. Default: false.
    /// </summary>
    bool TakeWarpStopRequest() => false;

    /// <summary>
    /// Plan 2081: the warp rate the loaded mods allow of <paramref name="rate"/> this step (a mod's stand-in time-warp ceiling, e.g. an alarm clock that slows the
    /// warp as its alarm nears). The session's rate clamp calls it every frame. Default: <paramref name="rate"/>.
    /// </summary>
    double LimitWarpRate(double rate) => rate;

    /// <summary>
    /// Plan 1673: the aerodynamic load the provider's mods put on loaded vessel <paramref name="vesselKey"/> in the last step (the forces and torques its
    /// part modules added), once, or null when it has none. Read only while <see cref="ExternalModules.ReplaceAerodynamics"/> is on. Default: null.
    /// </summary>
    ExternalAeroForces? TakeAeroForces(string vesselKey) => null;

    /// <summary>
    /// Plan 2359 (slice A): the heating change a provider's mods made to vessel <paramref name="vesselKey"/> in the last step, read at the start of the next
    /// thermal step: the external (shock) temperature the mods set and the factor they put on the convective coefficient. Null when the mods changed
    /// neither (bit-equal values), or when no mod heats it. Default: null.
    /// </summary>
    ExternalThermalFlow? ThermalFlowOverride(string vesselKey) => null;

    /// <summary>
    /// Plan 1794: the forces the provider's mods apply to their bodies on loaded vessel <paramref name="vesselKey"/> in the last step (a DLL engine's thrust
    /// through <c>Rigidbody.AddForce</c>): the summed force (N) and torque (N m) about the vessel's assembly origin, in its assembly frame, as
    /// <see cref="TakeAeroForces"/> gives the aerodynamics. Unlike the aerodynamics, the load is applied whether or not <see cref="ExternalModules.ReplaceAerodynamics"/>
    /// is on. Null when there is none. Default: null.
    /// </summary>
    ExternalPartLoad? TakePartLoad(string vesselKey) => null;

    /// <summary>
    /// Plan 1799: the wheel colliders the provider's modules run on loaded vessel <paramref name="vesselKey"/>, one per part that has one (a mod's
    /// WheelCollider in its model): the collider's live radius, travel, spring, damper and the torques the mod set on it in the last step. The sim's
    /// wheel contact of that part runs on these values. Default: none.
    /// </summary>
    IReadOnlyList<ExternalWheelDrive> TakeWheelDrives(string vesselKey) => Array.Empty<ExternalWheelDrive>();

    /// <summary>
    /// Plan 1799: the sim's measurement of each wheel collider's part on vessel <paramref name="vesselKey"/> after the step: whether the wheel touches the
    /// ground and its spin in revolutions a minute, which the mod's collider reports (its <c>isGrounded</c>, <c>rpm</c>). Default: ignored.
    /// </summary>
    void ReportWheelContacts(string vesselKey, IReadOnlyList<ExternalWheelContact> contacts) { }

    /// <summary>
    /// Plan 1680: what a loaded mod's autopilot (its fly-by-wire callbacks on vessel <paramref name="vesselKey"/>) commanded in the last step, or null when
    /// no callback is registered or the callbacks left the player's controls as they were. The session flies its next step with it. Default: null.
    /// </summary>
    ExternalAutopilotCommand? AutopilotCommand(string vesselKey) => null;

    /// <summary>
    /// Plan 1872 (diagnostics): what a loaded mod's autopilot commanded for vessel <paramref name="vesselKey"/> in the last step, as its fly-by-wire chain
    /// left the controls (whether or not that differs from the player's). Null when no callback is registered. Default: null.
    /// </summary>
    ExternalAutopilotCommand? AutopilotRequest(string vesselKey) => null;

    /// <summary>
    /// Plan 1683: true once after a loaded mod asked for the next stage (an autopilot's autostage through the staging stack); the session fires our
    /// staging on its next step as a stage press does. Default: false.
    /// </summary>
    bool TakeStageRequest() => false;

    /// <summary>Plan 1625: the vessel-level modules' saved text of loaded vessel <paramref name="vesselKey"/> (after a step), or null. Default: null.</summary>
    string? SaveVesselState(string vesselKey) => null;

    /// <summary>
    /// Plan 1625: the saved text <see cref="SaveVesselState"/> gave for vessel <paramref name="vesselKey"/>, handed back when the vessel loads (before its
    /// first step). Default: ignored.
    /// </summary>
    void LoadVesselState(string vesselKey, string? text)
    {
    }

    /// <summary>
    /// Plan 1625: the head's game state mods read: the game's save folder name (null: no game) and whether the map view is shown. Called when either
    /// changes. Default: ignored.
    /// </summary>
    void SupplyGameState(string? saveFolder, bool mapOpen)
    {
    }

    /// <summary>Plan 1620: one frame of a scene with no flight step (the space centre, the editor): the provider ticks its addons and runs a GUI pass. Default: ignored.</summary>
    void SceneStep(double seconds)
    {
    }

    /// <summary>
    /// Plan 2322: one clock step taken outside the flight (the space centre's or the station's warp), on the game clock: the provider ticks its scene's
    /// modules (scenario modules and addons) for <paramref name="seconds"/> at <paramref name="universalTime"/> and <paramref name="warpRate"/>, so a mod that
    /// uses what an unloaded craft holds (life support, background resources) carries on as it does in flight. No loaded vessel is stepped: it is not a
    /// flight step. Default: ignored.
    /// </summary>
    void StepClock(double seconds, double universalTime, double warpRate)
    {
    }

    /// <summary>Plan 1620: the provider's game-level modules (scenario modules) as save text (a file of <c>SCENARIO</c> nodes), or null when it keeps none. Default: null.</summary>
    string? SaveScenarios() => null;

    /// <summary>Plan 1620: the game's saved scenario text (<see cref="SaveScenarios"/>), read before the next scene starts. Default: ignored.</summary>
    void LoadScenarios(string? text)
    {
    }

    /// <summary>
    /// Plan 1626: the craft in the editor changed (null: the editor holds none). The provider rebuilds the stand-in editor's ship (its parts with their
    /// modules and resources) and tells the mods it was modified. Default: ignored.
    /// </summary>
    void SupplyEditorCraft(ExternalEditorCraft? craft)
    {
    }

    /// <summary>Plan 1626: each building's level (1 to 3) by its roster name (<c>VehicleAssemblyBuilding</c>, ...); missing ones read level 1. Default: ignored.</summary>
    void SupplyFacilityLevels(IReadOnlyDictionary<string, int> levels)
    {
    }
}

/// <summary>Plan 1620: the scenes a head tells an external module provider about (<see cref="IExternalModuleProvider.EnterScene"/>).</summary>
public enum ExternalScene
{
    MainMenu,
    SpaceCentre,
    Editor,
    Flight,
    TrackingStation,
}

/// <summary>
/// Plan 1639: the career as mods see it (<see cref="IExternalModuleProvider.SupplyCareer"/>). <see cref="Reached"/> lists the world firsts as (body, kind,
/// manned) with kind one of <c>orbit</c>, <c>flyBy</c>, <c>landing</c>, <c>splashdown</c> (the progress tree's names); <see cref="Career"/> false in a
/// sandbox or science game.
/// </summary>
public sealed record ExternalCareer(bool Career, double Funds, double Reputation, double Science, IReadOnlyList<(string Body, string Node, bool Manned)> Reached)
{
    /// <summary>
    /// Plan 2055: the tech nodes researched, as the mods' tech queries see them (<c>ResearchAndDevelopment.GetTechnologyState</c>, <c>PartTechAvailable</c>). Null
    /// when the game does not gate by tech (sandbox): every node counts as researched. A career or science game gives its researched nodes.
    /// </summary>
    public IReadOnlyCollection<string>? Researched { get; init; }

    /// <summary>The milestone keys our contract engine stores (<c>Orbit:Body</c>, ...) as the progress tree's nodes; launch and space are not per body and are left out.</summary>
    public static IReadOnlyList<(string Body, string Node, bool Manned)> FromMilestones(IEnumerable<string> keys)
    {
        var list = new List<(string, string, bool)>();
        foreach (var key in keys)
        {
            var colon = key.IndexOf(':');
            if (colon <= 0)
                continue;
            var node = key.Substring(0, colon) switch
            {
                "Orbit" => "orbit",
                "Flyby" => "flyBy",
                "Land" => "landing",
                "Splash" => "splashdown",
                _ => null,
            };
            if (node is not null)
                list.Add((key.Substring(colon + 1), node, false));
        }
        return list;
    }

    /// <summary>A number that changes when anything here does (a head compares it to decide whether to supply again).</summary>
    public long Signature()
    {
        var h = new HashCode();
        h.Add(Career);
        h.Add(Funds);
        h.Add(Reputation);
        h.Add(Science);
        foreach (var r in Reached)
            h.Add(r);
        if (Researched is not null)
            foreach (var t in Researched.OrderBy(x => x, StringComparer.Ordinal))
                h.Add(t);
        return h.ToHashCode();
    }
}

/// <summary>
/// Plan 2077: a mod contract's rewards as its contract reports them: the funds advance, the completion and failure funds, the completion science and the
/// completion and failure reputation. A failure is a loss, so it is negative.
/// </summary>
public sealed record ExternalContractRewards(double AdvanceFunds, double CompletionFunds, double FailureFunds, double CompletionScience,
    double CompletionReputation, double FailureReputation)
{
    /// <summary>No rewards (the default of a contract the provider could not read).</summary>
    public static ExternalContractRewards None { get; } = new(0, 0, 0, 0, 0, 0);
}

/// <summary>Plan 1639: a contract a mod offers (<see cref="IExternalModuleProvider.OfferedContracts"/>): its readable category (never its class name), title, prestige (0 to 2) and agent.</summary>
public sealed record ExternalOfferedContract(string Type, string Title, int Prestige, string? Agent)
{
    /// <summary>Plan 1644: the contract's id, for <see cref="IExternalModuleProvider.AcceptContract"/> (empty: cannot be accepted).</summary>
    public string Id { get; init; } = "";

    /// <summary>Plan 2077: the rewards the offer shows in Mission Control.</summary>
    public ExternalContractRewards Rewards { get; init; } = ExternalContractRewards.None;
}

/// <summary>
/// Plan 1644: a mod contract (<see cref="IExternalModuleProvider.ActiveContracts"/>, <see cref="IExternalModuleProvider.FinishedContracts"/>) and its parameters
/// (title, state), depth first. Plan 2077: its agent, rewards and state ("Active", or "Completed", "Failed", "Cancelled" or "Declined" once finished).
/// </summary>
public sealed record ExternalActiveContract(string Id, string Type, string Title, int Prestige, IReadOnlyList<ExternalContractParameter> Parameters)
{
    /// <summary>The agent's name ("" when the contract has none).</summary>
    public string Agent { get; init; } = "";

    /// <summary>The contract's rewards.</summary>
    public ExternalContractRewards Rewards { get; init; } = ExternalContractRewards.None;

    /// <summary>The contract's state (see the record's summary).</summary>
    public string State { get; init; } = "Active";
}

/// <summary>Plan 1644: one parameter of an active mod contract: its title, its state (<c>Incomplete</c>, <c>Complete</c>, <c>Failed</c>) and depth (0 = top).</summary>
public sealed record ExternalContractParameter(string Title, string State, int Depth);

/// <summary>
/// Plan 1647: one cockpit screen a mod draws: the prop it sits on (its index in the internal space's PROP list, file order, and its name), the model
/// object the picture goes on, and the picture (RGBA, <paramref name="Width"/> by <paramref name="Height"/>, bottom row first: the engine's texture
/// order, the order the heads' model textures are kept in [C: upside down on the screen with the top row first]). <paramref name="Version"/>
/// changes whenever the mod draws into it.
/// </summary>
public sealed record ExternalIvaScreen(int PropIndex, string PropName, string TransformName, int Width, int Height, byte[] Rgba, int Version);

/// <summary>Plan 1614: a craft beyond the load range as external modules may see it (<see cref="IExternalModuleProvider.MirrorUnloaded"/>).</summary>
/// <param name="VesselKey">The vessel's id (as <see cref="ExternalVesselState.VesselKey"/>).</param>
/// <param name="VesselName">Its name.</param>
/// <param name="BodyName">The body it is at.</param>
/// <param name="Situation">Its situation.</param>
/// <param name="LatitudeDeg">Latitude, degrees.</param>
/// <param name="LongitudeDeg">Longitude, degrees.</param>
/// <param name="Altitude">Height above sea level, metres.</param>
/// <param name="Parts">Its parts.</param>
public sealed record ExternalUnloadedVessel(string VesselKey, string VesselName, string BodyName, Periapsis.Sim.Presentation.VesselSituation Situation, double LatitudeDeg,
    double LongitudeDeg, double Altitude, IReadOnlyList<ExternalUnloadedPart> Parts)
{
    /// <summary>Plan 1625: the vessel-level modules' saved text (<see cref="ExternalModules.VesselStateKey"/>), or null.</summary>
    public string? SavedVesselState { get; init; }
}

/// <summary>Plan 1614: one part of an unloaded craft: its definition and what its external modules saved when it was last loaded (null: never loaded).</summary>
public sealed record ExternalUnloadedPart(string PartId, PartDefinition Definition, string? SavedState)
{
    /// <summary>Plan 1626: the part's own resources as the vessel holds them now (empty: none or unknown).</summary>
    public IReadOnlyList<ExternalResource> Resources { get; init; } = Array.Empty<ExternalResource>();

    /// <summary>Plan 2311: the people seated in the part (empty: none).</summary>
    public IReadOnlyList<ExternalCrewMember> Crew { get; init; } = Array.Empty<ExternalCrewMember>();
}

/// <summary>
/// Plan 2311 (slice B): a person aboard a craft, the part they sit in and their trait (the roster's role). A loaded craft's list is its crew as the sim has it;
/// a mod's stand-in part carries the same people (<see cref="ExternalVesselState.Crew"/>).
/// </summary>
/// <param name="Name">The person's name.</param>
/// <param name="Trait">The trait (Pilot, Engineer, Scientist, Tourist).</param>
/// <param name="PartId">The part they sit in (its <c>PartInstanceId</c>).</param>
public sealed record ExternalCrewMember(string Name, string Trait, string PartId);

/// <summary>
/// Plan 2311 (slice B): a person a mod removed from a loaded craft (killed, missing, or gone from every seat without an EVA or a transfer). The session
/// takes them off the craft's crew and records the loss through the world's respawn rule (<see cref="World.LoseCrewAboard"/>).
/// </summary>
/// <param name="VesselKey">The craft's key (<see cref="ExternalVesselState.VesselKey"/>).</param>
/// <param name="Name">The person's name.</param>
public sealed record ExternalCrewLoss(string VesselKey, string Name);

/// <summary>
/// Plan 2333: a person whose type a mod changed (the save's type literal, <c>Crew</c> or <c>Tourist</c>), for the roster's <c>SaveType</c>.
/// </summary>
/// <param name="Name">The person's name.</param>
/// <param name="Type">The type the mod holds the person as now.</param>
public sealed record ExternalCrewTypeChange(string Name, string Type);

/// <summary>
/// Plan 2311 (slice B): what a mod changed in one resource of an unloaded craft's part since the provider last wrote it there (the difference, never an absolute
/// amount): the session adds <paramref name="Delta"/> to the part's own tank, clamped to what it holds and its room.
/// </summary>
/// <param name="VesselKey">The unloaded craft's key.</param>
/// <param name="PartId">The part (its <c>PartInstanceId</c>).</param>
/// <param name="Name">The resource's name.</param>
/// <param name="Delta">The change, in the resource's units (negative: taken out).</param>
public sealed record ExternalUnloadedResourceChange(string VesselKey, string PartId, string Name, double Delta);

/// <summary>Plan 1626: one part of the craft in the editor (<see cref="IExternalModuleProvider.SupplyEditorCraft"/>).</summary>
/// <param name="PartId">The part's entry id in the editor.</param>
/// <param name="Definition">Its definition.</param>
/// <param name="ParentIndex">The index of its parent in the list, or -1 for the root and loose parts.</param>
/// <param name="CraftModules">Its kept MODULE nodes (an external module's edited fields), or null.</param>
public sealed record ExternalEditorCraftPart(string PartId, PartDefinition Definition, int ParentIndex, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? CraftModules)
{
    /// <summary>Plan 1627: the tank fills the player set in the editor (resource name to amount), or null for the config amounts.</summary>
    public IReadOnlyDictionary<string, double>? ResourceFills { get; init; }

    /// <summary>Plan 1653: the part's stage as a craft file numbers it (<c>istg</c>; the highest fires first), or -1 when it has none.</summary>
    public int Stage { get; init; } = -1;

    /// <summary>Plan 1653: true when the part sits on its parent's surface, false when on a stack node (or the root).</summary>
    public bool SurfaceAttached { get; init; }

    /// <summary>Plan 1713: the parent's attach node this part hangs from (a config key such as <c>node_stack_top</c>), or null for the root and surface links.</summary>
    public string? ParentNodeKey { get; init; }

    /// <summary>Plan 1713: this part's own attach node that hangs on its parent (a config key such as <c>node_stack_bottom</c>), or null.</summary>
    public string? ChildNodeKey { get; init; }

    /// <summary>Plan 1653: for a fuel line, the <see cref="PartId"/> of the part it feeds; null otherwise.</summary>
    public string? FuelLineTargetId { get; init; }

    /// <summary>
    /// The part's pose in the craft's assembly frame, as a flight part's stand-in is posed. A mod that shapes a part from where the others are (a
    /// procedural fairing scans its payload) reads it; every editor part stood at the origin before. Null where the craft was not built from a draft.
    /// </summary>
    public Periapsis.Sim.Math.Pose? AssemblyPose { get; init; }
}

/// <summary>Plan 1626: the craft being built in the editor, as external modules see it (<c>EditorLogic.ship</c>).</summary>
/// <param name="Name">The craft's name.</param>
/// <param name="Hangar">True in the spaceplane hangar, false in the vehicle assembly building.</param>
/// <param name="Parts">Its parts, the root first.</param>
public sealed record ExternalEditorCraft(string Name, bool Hangar, IReadOnlyList<ExternalEditorCraftPart> Parts)
{
    /// <summary>
    /// A part's definition by name, for the parts a module's saved state names (a KIS container's items): their prefabs are made before the container loads
    /// (the item's icon reads its prefab's icon model). Null where the craft was not built from a draft.
    /// </summary>
    public Func<string, PartDefinition?>? DefinitionOf { get; init; }

    /// <summary>
    /// Plan 1626: the craft of an editor draft, its definitions looked up by part name (an entry whose part is unknown is left out, its children then
    /// hang from the root [H]).
    /// </summary>
    public static ExternalEditorCraft FromDraft(Periapsis.Sim.Craft.EditorAssemblyDraft draft, Func<string, PartDefinition?> lookup, string name)
    {
        var parts = new List<ExternalEditorCraftPart>();
        var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in draft.Entries)
        {
            if (lookup(e.PartName) is not { } def)
                continue;
            var parent = e.ParentEntryId is { } p && indexOf.TryGetValue(p, out var pi) ? pi : -1;
            indexOf[e.EntryId] = parts.Count;
            parts.Add(new ExternalEditorCraftPart(e.EntryId, def, parent, e.KeptModules)
            {
                ResourceFills = e.LaunchSettings?.ResourceFills,
                Stage = e.Stage ?? -1,
                SurfaceAttached = e.ParentEntryId is not null && e.ParentNodeKey is not null && Periapsis.Data.Parts.AttachmentNode.IsSurfaceKey(e.ParentNodeKey),
                // Plan 1713: a stack link names both nodes, so the stand-in's decoupler finds its explosive node by id.
                ParentNodeKey = e.ParentEntryId is not null && e.ParentNodeKey is not null && !Periapsis.Data.Parts.AttachmentNode.IsSurfaceKey(e.ParentNodeKey) ? e.ParentNodeKey : null,
                ChildNodeKey = e.ParentEntryId is not null && e.ParentNodeKey is not null && e.ChildNodeKey is not null && !Periapsis.Data.Parts.AttachmentNode.IsSurfaceKey(e.ParentNodeKey) ? e.ChildNodeKey : null,
                FuelLineTargetId = e.FuelLineTargetEntryId,
                AssemblyPose = e.AssemblyPose,
            });
        }
        return new ExternalEditorCraft(name, draft.Facility == Periapsis.Data.Scene.EditorFacility.SPH, parts) { DefinitionOf = lookup };
    }
}

/// <summary>
/// Plan 2332 (F1): a supplied engine module's numbers as its own code leaves them. <paramref name="MaxThrustKn"/> and <paramref name="MinThrustKn"/> are the
/// module's <c>maxThrust</c> and <c>minThrust</c> (kN); <paramref name="IspKeys"/> its atmosphere curve's keys (time 0 = vacuum, time 1 = sea level, as the
/// stock engine reads them); <paramref name="Propellants"/> its propellant names and ratios; <paramref name="FlameOut"/> the module's flameout flag. <paramref name="Ignited"/>
/// is the module's ignition (ours lights it: the sim's staging, plan 1622). <paramref name="IgnitionsLeft"/> is null when the module has no ignition count.
/// </summary>
public sealed record ExternalEngineState(double MaxThrustKn, double MinThrustKn, IReadOnlyList<(double Time, double Isp)> IspKeys,
    IReadOnlyList<PropellantEntry> Propellants, bool Ignited, bool FlameOut, int? IgnitionsLeft, string? EngineId, string EngineType)
{
    /// <summary>Plan 2332 (L): the module's <c>throttleLocked</c> (a solid booster: the throttle never moves it, it burns at full thrust once lit).</summary>
    public bool ThrottleLocked { get; init; }

    /// <summary>Plan 2332 (L): the module's <c>allowShutdown</c> (false: once lit it cannot be shut down).</summary>
    public bool AllowShutdown { get; init; } = true;

    /// <summary>Plan 2332 (N): the module's status line (what its flameout or refused ignition wrote, e.g. "No ignitions"); null when not reported.</summary>
    public string? Status { get; init; }
}

/// <summary>
/// Plan 1761: a part's size, mass and resource capacities as its modules leave them. <paramref name="ScaleRatio"/> is the factor the part is resized by
/// against its stock size (1 = stock; a rescale of the part's model and attach nodes), <paramref name="MassTonnes"/> its mass after the rescale (the
/// config's tonnes), <paramref name="ResourceMaxAmounts"/> each resource's capacity by its name.
/// </summary>
public sealed record ExternalPartScale(double ScaleRatio, double MassTonnes, IReadOnlyDictionary<string, double> ResourceMaxAmounts)
{
    /// <summary>Plan 1775: each attach node's position (the part's own frame, metres) by the node's id, as the modules left it. Null when not reported.</summary>
    public IReadOnlyDictionary<string, (double X, double Y, double Z)>? AttachNodePositions { get; init; }

    /// <summary>
    /// Plan 1776: each resource's amount as the modules left it (a tank a DLL module fills in the editor holds its fuel here; the capacity is
    /// <see cref="ResourceMaxAmounts"/>). Empty when the modules set none.
    /// </summary>
    public IReadOnlyDictionary<string, double> ResourceAmounts { get; init; } = new Dictionary<string, double>(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1868: the meshes a DLL module generates for the part at run time (Procedural Parts builds its tank's sides and ends from its length and
    /// diameter; the config's model is not the shape). Each in the part's own frame. Null when the modules generate none.
    /// </summary>
    public IReadOnlyList<ExternalPartMesh>? GeneratedMeshes { get; init; }

    /// <summary>
    /// Plan 2113: the model objects of a part that generates meshes, where the modules left them (Procedural Parts moves the SRB's bell to the bottom of the
    /// new length and switches between its bell models). Only objects whose name is the only one of that name in the part. Null when the part generates none.
    /// </summary>
    public IReadOnlyList<ExternalModelObject>? ModelObjects { get; init; }

    /// <summary>
    /// Plan 2055: the stock engine's maximum thrust (kN) as the modules left it: a rescale (TweakScale's exponent on <c>maxThrust</c>) changes it with the
    /// part's size. Null when the part has no stock engine module the modules resized (the engine keeps its config thrust).
    /// </summary>
    public double? EngineMaxThrustKn { get; init; }
}

/// <summary>
/// Plan 1868: one mesh a DLL module generated, in its part's frame, as the mesh object holds it (Unity's left-handed coordinates, as the model
/// reader gives them): <paramref name="Positions"/> and <paramref name="Normals"/> as x, y, z triples, <paramref name="Triangles"/> as vertex indices.
/// </summary>
/// <param name="TexturePath">Plan 1910: the main texture's file under the install's GameData (as <see cref="ExternalRenderObject.TexturePath"/>), or null when the
/// mesh's material has no texture with a file. Procedural Parts sets its tank's textures on the renderer's instance, not the shared material.</param>
/// <param name="Uvs">Plan 1910: two numbers a vertex (u, v), the mesh's own texture coordinates; null when the mesh has none.</param>
/// <param name="UvTransform">Plan 1910: the material's main texture scale (x, y) and offset (x, y); null means scale 1 and offset 0.</param>
public sealed record ExternalPartMesh(string Name, float[] Positions, float[] Normals, int[] Triangles, string? TexturePath = null, float[]? Uvs = null,
    float[]? UvTransform = null);

/// <summary>
/// Plan 2113: one object of a part's model as the modules left it: its name (the model file's object name), its position in the part's frame (Unity's
/// left-handed coordinates, metres) and whether it is switched on.
/// </summary>
public sealed record ExternalModelObject(string Name, float X, float Y, float Z, bool Active);

/// <summary>Plan 1614: a part's external modules as the editor sees them (<see cref="IExternalModuleProvider.DescribePart"/>).</summary>
/// <param name="Actions">The modules' action-group actions (<see cref="ExternalControl.ScienceRole"/> ones included; the editor leaves them out).</param>
/// <param name="SuppliedModules">The MODULE names the provider runs on this part (the port's actions of these are hidden).</param>
/// <param name="ReplacesPortControls">As <see cref="IExternalPart.ReplacesPortControls"/>.</param>
public sealed record ExternalEditorPart(IReadOnlyList<ExternalControl> Actions, IReadOnlyCollection<string> SuppliedModules, bool ReplacesPortControls)
{
    /// <summary>Plan 1615: the fields the modules show in the editor's part window (label, value text), as the modules hold them in the editor.</summary>
    public IReadOnlyList<(string Label, string Value)> Readouts { get; init; } = Array.Empty<(string, string)>();
}

/// <summary>What the session tells a provider about a part it may supply.</summary>
/// <param name="Definition">The part definition (its source node holds the MODULE nodes).</param>
/// <param name="PartId">The part instance id.</param>
/// <param name="FlightId">A number unique to the part in this flight.</param>
/// <param name="SavedState">What <see cref="IExternalPart.SaveState"/> returned when the vessel was saved, or null for a new part.</param>
/// <param name="PreLaunch">True when the vessel is on the pad or runway before launch.</param>
/// <param name="InstallRoot">The reference install root, or null.</param>
/// <param name="Experiments">The session's experiment definitions, or null.</param>
/// <param name="Bodies">The session's body science values, or null.</param>
/// <param name="ExperimentModules">The part's experiment modules as the session indexes them.</param>
/// <param name="VesselKey">Plan 1612: the vessel the part is on (its id, as <see cref="ExternalVesselState.VesselKey"/>).</param>
/// <param name="VesselName">Plan 1612: that vessel's name.</param>
public sealed record ExternalPartRequest(PartDefinition Definition, string PartId, uint FlightId, string? SavedState, bool PreLaunch, string? InstallRoot,
    ExperimentCatalogue? Experiments, BodyScienceTable? Bodies, IReadOnlyList<ScienceExperimentModule> ExperimentModules, string VesselKey = "", string VesselName = "")
{
    /// <summary>
    /// Plan 1616: the part's MODULE nodes from the craft it was built from (the kept ones: an editor edit of an external module's field is there), loaded over
    /// the config's when there is no <see cref="SavedState"/>, as the original loads a craft part [P]. Null: none.
    /// </summary>
    public IReadOnlyList<Periapsis.Data.Config.ConfigNode>? CraftModules { get; init; }

    /// <summary>Plan 2353: the session's internal body name → shown name lookup (a planet pack's display names), or null: a mod's <c>displayName</c> of a body is its internal name.</summary>
    public System.Func<string, string?>? BodyShownNames { get; init; }

    /// <summary>
    /// A part's definition by name, for the parts a module's saved state names (a KIS container's items, from the craft or a saved flight): their prefabs are
    /// made before the part loads (the item's icon reads its prefab's icon model). Null where the session has none.
    /// </summary>
    public Func<string, PartDefinition?>? DefinitionOf { get; init; }

    /// <summary>Plan 1659: the part's parent in its vessel (its <see cref="PartId"/>), or null for the root; the flight part tree a mod's staging simulation walks.</summary>
    public string? ParentPartId { get; init; }

    /// <summary>Plan 1659: the part's stage (the original's inverse stage), or null.</summary>
    public int? Stage { get; init; }

    /// <summary>Plan 1659: for a fuel line, the part it feeds (its <see cref="PartId"/>), or null.</summary>
    public string? FuelLineTargetPartId { get; init; }

    /// <summary>Plan 1659: the part's crossfeed toggle as the craft holds it (a decoupler's), or null when the part has none.</summary>
    public bool? CrossFeed { get; init; }

    /// <summary>
    /// Plan 1850: the part sits on its parent's surface (its only link to the parent is a surface link), as the editor's loader reads it. A surface part is
    /// not a stack neighbour: KER's fuel search follows stack nodes only, so a radial part linked as a stack child drew fuel through the tree it hangs from.
    /// </summary>
    public bool SurfaceAttached { get; init; }

    /// <summary>Plan 1713: the part's own attach nodes that hold another part (the node's config key, e.g. <c>node_stack_top</c>, and that part's <see cref="PartId"/>), or null.</summary>
    public IReadOnlyList<(string NodeKey, string OtherPartId)>? AttachLinks { get; init; }

    /// <summary>
    /// Plan 2119: the person whose stand-in part this is (a kerbal on EVA), or null. KIS reads the kerbal's crew record in its inventory's start (the first crew
    /// member's trait), so the record must be on the part before its modules start, not one step later.
    /// </summary>
    public ExternalEvaState? Eva { get; init; }
}

/// <summary>Plan 2360: a vessel's link in the sim's network: connected to home, the path's signal (0 to 1), and the first hop's end (its name, and whether it
/// is a home station rather than a relay).</summary>
public sealed record ExternalCommLink(bool Connected, double SignalStrength, string FirstHopName, bool FirstHopHome);

/// <summary>Where a loaded vessel is, as the session sees it, mirrored to external modules each step.</summary>
/// <param name="BodyName">The body's name.</param>
/// <param name="BodyHasAtmosphere">Whether the body has an atmosphere.</param>
/// <param name="AtmosphereTop">The atmosphere's top, metres (0 without one).</param>
/// <param name="Situation">The vessel situation.</param>
/// <param name="PreLaunch">On the pad or runway before launch.</param>
/// <param name="Altitude">Height above sea level, metres.</param>
/// <param name="LatitudeDeg">Latitude, degrees (plan 1612: measured from the body-fixed position).</param>
/// <param name="LongitudeDeg">Longitude, degrees (plan 1612: measured).</param>
/// <param name="LandedAt">The facility the vessel touches (biome key), or empty.</param>
/// <param name="Biome">The map biome under the vessel (name), or empty.</param>
public sealed record ExternalVesselState(string BodyName, bool BodyHasAtmosphere, double AtmosphereTop, Periapsis.Sim.Presentation.VesselSituation Situation, bool PreLaunch,
    double Altitude, double LatitudeDeg, double LongitudeDeg, string LandedAt, string Biome)
{
    /// <summary>Plan 1612: the vessel's id (the key of <see cref="ExternalPartRequest.VesselKey"/>).</summary>
    public string VesselKey { get; init; } = "";

    /// <summary>
    /// Plan 2244: the vessel is on rails in the sim (no physics this step) though it stays loaded (within the load range): the provider sends its parts the
    /// original's <c>OnPartPack</c> when this turns true and <c>OnPartUnpack</c> when it turns false again. A craft held on the ground is not on rails (its
    /// physics is the ground's hold, and a loaded landed craft is unpacked in the original).
    /// </summary>
    public bool OnRails { get; init; }

    /// <summary>Plan 1612: the vessel's name.</summary>
    public string VesselName { get; init; } = "";

    /// <summary>
    /// Plan 2360: the vessel's link to home in the sim's own network (<c>CommNet</c>), or null when it is not a node (no antenna, a person, debris) or the
    /// network is off. The provider shows it as the stand-in vessel's stock link (<c>vessel.connection</c>), which a mod's comms read.
    /// </summary>
    public ExternalCommLink? CommLink { get; init; }

    /// <summary>Plan 1612: true for the controlled vessel.</summary>
    public bool Active { get; init; } = true;

    /// <summary>Plan 1612: the sim's universal time, seconds.</summary>
    public double UniversalTime { get; init; }

    /// <summary>Plan 1612: the warp rate of this step (1 = real time).</summary>
    public double WarpRate { get; init; } = 1.0;

    /// <summary>Plan 1612: the vessel's position relative to the body's centre in the inertial frame, metres (x, y, z).</summary>
    public (double X, double Y, double Z) BodyRelativePosition { get; init; }

    /// <summary>
    /// Plan 1629: the vessel's velocity relative to the body's centre in the inertial frame, m/s (x, y, z), so the stand-in vessel's orbit follows the sim's;
    /// null when landed or not known (the orbit is then left as it is).
    /// </summary>
    public (double X, double Y, double Z)? BodyRelativeVelocity { get; init; }

    /// <summary>
    /// Plan 1665: the controlled vessel's velocity relative to the body's surface (the turning ground) in the inertial frame of <see cref="BodyRelativePosition"/>,
    /// m/s; null on other vessels or when not known. The airflow a mod's aerodynamics reads.
    /// </summary>
    public (double X, double Y, double Z)? SurfaceVelocity { get; init; }

    /// <summary>Plan 1665: the controlled vessel's Mach number and air density (kg/m³) as our atmosphere gives them; 0 on other vessels and in vacuum.</summary>
    public double Mach { get; init; }

    /// <inheritdoc cref="Mach"/>
    public double AirDensity { get; init; }

    /// <summary>Plan 1612: the vessel's parts with their poses in the vessel frame, in part order (the root first).</summary>
    public IReadOnlyList<ExternalPartPose> Parts { get; init; } = Array.Empty<ExternalPartPose>();

    /// <summary>
    /// Plan 1763: the stack links of the vessel's parts, each part's own node and the part it holds there, for every part (a stock neighbour too). The same list
    /// object while the craft's links do not change, so a provider compares by reference. Null when not known.
    /// </summary>
    public IReadOnlyList<ExternalPartLink>? PartLinks { get; init; }

    /// <summary>Plan 1612: every body of the system (the same list each step), the root (the star) first.</summary>
    public IReadOnlyList<ExternalBody> Bodies { get; init; } = Array.Empty<ExternalBody>();

    /// <summary>Plan 1612: the resources the externally supplied parts hold themselves (per part).</summary>
    public IReadOnlyList<ExternalResource> PartResources { get; init; } = Array.Empty<ExternalResource>();

    /// <summary>Plan 1612: every resource of the vessel, summed over its tanks (<see cref="ExternalResource.PartId"/> empty).</summary>
    public IReadOnlyList<ExternalResource> ResourceTotals { get; init; } = Array.Empty<ExternalResource>();

    /// <summary>Plan 1614: the temperature of each externally supplied part (kelvin, our thermal model's interior value), by part id; absent when not known.</summary>
    public IReadOnlyDictionary<string, double> PartTemperatures { get; init; } = new Dictionary<string, double>();

    /// <summary>
    /// Plan 2359 (slice A): the flow the sim's thermal step uses for the vessel this step (the air and shock temperatures, our convective coefficient, the
    /// density, speed and Mach number), so a heating mod's flight integrator reads what our model reads. Null in vacuum and on vessels not in the air.
    /// </summary>
    public ExternalThermalFlowIn? ThermalFlowIn { get; init; }

    /// <summary>
    /// Plan 2359 (slice E2): the skin temperature (kelvin) of each externally supplied part that has one (a part with a skin node of its own, as the
    /// heat shields and ablators have), by part id; null when not known. A provider's mods read it as the part's skin temperature, the interior stays in
    /// <see cref="PartTemperatures"/>.
    /// </summary>
    public IReadOnlyDictionary<string, double>? PartSkinTemperatures { get; init; }

    /// <summary>
    /// Plan 1615: for a landed vessel, how far the ground (terrain or the pad deck, our contact radius) lies below <see cref="BodyRelativePosition"/>, metres;
    /// NaN when the vessel is not landed or the ground is not known (a ray cast then finds nothing under it).
    /// </summary>
    public double GroundBelowMetres { get; init; } = double.NaN;

    /// <summary>
    /// Plan 1615: the local up (away from the body's centre) in the vessel's assembly frame (the frame of <see cref="Parts"/>' poses), a unit vector; the
    /// ground of <see cref="GroundBelowMetres"/> is square to it. (0, 1, 0) when not known.
    /// </summary>
    public (double X, double Y, double Z) UpInVessel { get; init; } = (0, 1, 0);

    /// <summary>Plan 1615: the controlled vessel's main throttle (0 to 1); 0 on the others.</summary>
    public double MainThrottle { get; init; }

    /// <summary>Plan 1799: the controlled vessel's wheel brake (the player's brake held); false on the others.</summary>
    public bool WheelBrake { get; init; }

    /// <summary>Plan 1810: the controlled vessel's wheel steer (the stock wheels' steer command, -1 to 1); 0 on the others. A mod's steering part reads it.</summary>
    public double WheelSteer { get; init; }

    /// <summary>
    /// Plan 1681: the command our control law gave the aerodynamic control surfaces in the last sub-step (the stick, the trim and stability assist
    /// together): pitch, yaw, roll, each in [-1, 1], in the control frame; zero on vessels not controlled. A hosted aerodynamics mod's control surfaces read it.
    /// </summary>
    public (double Pitch, double Yaw, double Roll) SurfaceCommand { get; init; }

    /// <summary>
    /// Plan 1680: the controlled vessel's own pilot axes this step, in the original's control convention (<see cref="ExternalAutopilotCommand"/>), so a
    /// mod's fly-by-wire callback starts from what the player holds; zero on the others.
    /// </summary>
    public ExternalAutopilotCommand PlayerControls { get; init; } = new(0, 0, 0, 0, 0, 0, 0);

    /// <summary>
    /// Plan 1680: the vessel's angular velocity in its assembly frame (the frame of <see cref="Parts"/>), rad/s, in the original's rotation sense (an axial
    /// vector: the body rate through the reflecting map, negated); zero when not known.
    /// </summary>
    public (double X, double Y, double Z) AngularVelocity { get; init; }

    /// <summary>
    /// Plan 1680: the controlled vessel's moment of inertia about its centre of mass, t·m² (the original's unit: its masses are tonnes), per assembly axis;
    /// zero when not known. Plan 1683: the point masses' inertia about each assembly axis plus the scalar's shape share (<c>MomentOfInertia.PerAxis</c>);
    /// the sim's dynamics still use one scalar.
    /// </summary>
    public (double X, double Y, double Z) MomentOfInertia { get; init; }

    /// <summary>
    /// Plan 1682: the controlled vessel's centre of mass in its assembly frame (metres; the last physics step's), or null when not known (other vessels). A
    /// mod's control surfaces measure their arm from it. Plan 1683: a mod's gimbal measures its lever from it too.
    /// </summary>
    public (double X, double Y, double Z)? CentreOfMassAssembly { get; init; }

    /// <summary>
    /// Plan 2122: the centre of mass of this vessel's parts as listed now, assembly frame (m), for every vessel (the provider places a vessel's frame by it so the
    /// parts of two vessels are where they are against each other). Null for a vessel with no parts.
    /// </summary>
    public (double X, double Y, double Z)? PartsCentreOfMassAssembly { get; init; }

    /// <summary>
    /// Plan 1683: the controlled vessel's current stage in the original's numbering (counting down; the stage last fired, one above the first stage
    /// before launch: the session's next stage plus one, plan 1686), or -1 when not told.
    /// </summary>
    public int CurrentStage { get; init; } = -1;

    /// <summary>Plan 1622: the static pressure at the vessel, kPa (0 in vacuum or when not known).</summary>
    public double StaticPressureKpa { get; init; }

    /// <summary>Plan 1622: the parts whose engines are running (activated by staging or the part window, not held), by part id; empty on vessels not controlled.</summary>
    public IReadOnlyCollection<string> IgnitedParts { get; init; } = Array.Empty<string>();

    /// <summary>Plan 2112: the parts whose multi-mode engine runs its second mode (the craft's saved choice or the player's switch in the part window), by part id; empty when none does.</summary>
    public IReadOnlyCollection<string> SecondaryModeParts { get; init; } = Array.Empty<string>();

    /// <summary>Plan 1686: of <see cref="IgnitedParts"/>, the engines no fuelled tank feeds (out of propellant), by part id.</summary>
    public IReadOnlyCollection<string> StarvedParts { get; init; } = Array.Empty<string>();

    /// <summary>Plan 1617: the vessel's attitude (body frame to the inertial frame of <see cref="BodyRelativePosition"/>), x, y, z, w.</summary>
    public (double X, double Y, double Z, double W) Attitude { get; init; } = (0, 0, 0, 1);

    /// <summary>
    /// Plan 2311 (slice B): the people aboard the craft and the part each sits in, as the sim has them now (empty: none, or a person on EVA, whose record
    /// is the vessel's <see cref="Eva"/>). A provider gives each of its stand-in parts the people of its own part, so a mod counts the craft's crew as the original does.
    /// </summary>
    public IReadOnlyList<ExternalCrewMember> Crew { get; init; } = Array.Empty<ExternalCrewMember>();

    /// <summary>Plan 2119: the person this vessel is (a kerbal on EVA), or null for a craft. A provider makes the person's stand-in vessel an EVA vessel from it.</summary>
    public ExternalEvaState? Eva { get; init; }

    /// <summary>
    /// Plan 1700: the angular velocity an external module reads for the vessel, in its assembly frame. The body's rate maps through the body-to-assembly
    /// reflection and takes a sign, as an axial vector does through a reflection (the sign is measured: plan 1680's rate feedback was positive without it).
    /// This is the vessel-relative rate, the one an autopilot's attitude controller reads from <c>Vessel.angularVelocity</c> with its error in vessel axes;
    /// the world's rate is the vessel's rotation applied to it, not this vector turned by the attitude.
    /// </summary>
    public static (double X, double Y, double Z) AssemblyAngularVelocity(Periapsis.Sim.Math.Vec3 bodyRate)
    {
        var w = Periapsis.Sim.Craft.CraftAssembly.BodyToAssemblyPosition(bodyRate);
        return (-w.X, -w.Y, -w.Z);
    }

    /// <summary>
    /// Plan 1617: an inertial-frame vector (as <see cref="BodyRelativePosition"/>) in this vessel's assembly frame (the frame of <see cref="Parts"/>' poses; the
    /// reflection between the two is inside, docs/23).
    /// </summary>
    public (double X, double Y, double Z) InertialToAssembly((double X, double Y, double Z) v)
    {
        var q = new Periapsis.Sim.Math.Quat(Attitude.X, Attitude.Y, Attitude.Z, Attitude.W);
        var a = Periapsis.Sim.Craft.CraftAssembly.BodyToAssemblyPosition(q.Inverse.Rotate(new Periapsis.Sim.Math.Vec3(v.X, v.Y, v.Z)));
        return (a.X, a.Y, a.Z);
    }

    /// <summary>Plan 1617: the inverse of <see cref="InertialToAssembly"/>.</summary>
    public (double X, double Y, double Z) AssemblyToInertial((double X, double Y, double Z) v)
    {
        var q = new Periapsis.Sim.Math.Quat(Attitude.X, Attitude.Y, Attitude.Z, Attitude.W);
        var b = q.Rotate(Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Periapsis.Sim.Math.Vec3(v.X, v.Y, v.Z)));
        return (b.X, b.Y, b.Z);
    }
}

/// <summary>
/// Plan 1680: pilot axes in the original's control convention (its <c>FlightCtrlState</c>): each axis in [-1, 1], the throttle in [0, 1]. The session maps
/// them to its own <c>FlightControls</c> (<c>DemoFreePlaySession.FromAutopilot</c>, where each axis's sign is labelled).
/// </summary>
public sealed record ExternalAutopilotCommand(double Pitch, double Yaw, double Roll, double Throttle, double X, double Y, double Z);

/// <summary>Plan 1612: an amount of a resource a part (or, with an empty <paramref name="PartId"/>, the whole vessel) holds, and the room for it.</summary>
public sealed record ExternalResource(string PartId, string Name, double Amount, double Max);

/// <summary>Plan 1612: a resource an external module moved in one step: <paramref name="Delta"/> added (negative taken), in the part itself or in the vessel's pool.</summary>
public sealed record ExternalResourceChange(string Name, double Delta, bool OwnPart);

/// <summary>
/// Plan 2119: what a provider needs of a kerbal on EVA to give the person's stand-in part its crew record and its walking state.
/// </summary>
/// <param name="CrewName">The person's name.</param>
/// <param name="Trait">The trait name as the original spells it (Pilot, Engineer, Scientist, Tourist).</param>
/// <param name="OnLadder">True while the person holds a ladder.</param>
/// <param name="JetpackOn">True while the jetpack is on.</param>
/// <param name="Fuel">The EVA propellant the person carries, units.</param>
/// <param name="Helmet">True while the helmet is on.</param>
/// <param name="Female">True for a female person (the figure a head or a mod's portrait draws of them).</param>
public sealed record ExternalEvaState(string CrewName, string Trait, bool OnLadder, bool JetpackOn, double Fuel, bool Helmet = true, bool Female = false);

/// <summary>
/// Plan 2119 (slice 2): the player's keyboard and mouse for one frame, as the head forwards them to the provider's stand-in input. Key names are the neutral
/// ones of <c>KeyNameCatalog</c> (<c>W</c>, <c>Tab</c>, <c>Digit1</c>); the provider turns them into the engine's keys.
/// </summary>
/// <param name="KeysDown">The keys held now.</param>
/// <param name="MouseX">The pointer, pixels from the left edge of the view.</param>
/// <param name="MouseY">The pointer, pixels from the top edge of the view (the head's own origin; the provider turns it to the engine's bottom-left one).</param>
/// <param name="MouseButtons">The buttons a press of the world holds (bit 0 left, 1 right, 2 middle): a press that began over one of the head's own controls or
/// a mod's window is not here (see <see cref="ExternalInputRules.WorldButtons"/>).</param>
/// <param name="EditorKeys">The player's keys of the editor's rotation actions by the engine's binding names (<c>pitchUp</c>, <c>pitchDown</c>, <c>yawLeft</c>,
/// <c>yawRight</c>, <c>rollLeft</c>, <c>rollRight</c>, <c>resetRotation</c>, <c>toggleSymMethod</c>) to neutral key names, or null to keep the defaults.</param>
public sealed record ExternalKeyState(IReadOnlyList<string> KeysDown, double MouseX, double MouseY, int MouseButtons,
    IReadOnlyDictionary<string, string>? EditorKeys = null)
{
    /// <summary>Plan 2119 (slice 3): true while the pointer is over a window or control of the head's own (nothing in the world is under it then).</summary>
    public bool PointerOverUi { get; init; }

    /// <summary>
    /// Plan 2139: the buttons the player holds this frame, whether or not the press began over one of the head's own windows (bit 0 left, 1 right, 2 middle).
    /// The engine's <c>Input.GetMouseButton*</c> read the physical buttons, so a mod's Update sees a press and release made over its own window (KIS's release path
    /// clears its pick-up when it sees the release). Null: <see cref="MouseButtons"/> is the whole truth.
    /// </summary>
    public int? PressedMouseButtons { get; init; }

    /// <summary>A frame with nothing held (the claim ended).</summary>
    public static ExternalKeyState Empty { get; } = new(Array.Empty<string>(), 0, 0, 0);
}

/// <summary>
/// Plan 2119 (slice 3): the head's flight camera as a mod that casts rays from the screen needs it, in the sim's own axes, relative to the controlled vessel
/// (which stands at the origin of what the provider shows its mods), metres.
/// </summary>
/// <param name="Position">The camera's place.</param>
/// <param name="Forward">The unit direction it looks along.</param>
/// <param name="Up">The unit direction of the top of the picture.</param>
/// <param name="VerticalFovDegrees">The vertical field of view.</param>
/// <param name="Width">The viewport's width in pixels (the pointer's coordinates are in them).</param>
/// <param name="Height">The viewport's height in pixels.</param>
public sealed record ExternalCameraState((double X, double Y, double Z) Position, (double X, double Y, double Z) Forward, (double X, double Y, double Z) Up,
    double VerticalFovDegrees, int Width, int Height);

/// <summary>Plan 2119 (slice 2): one key a mod reads, for the key-bindings screen and for the head's suppression of its own key on the same one.</summary>
/// <param name="Owner">The mod's name (<c>KIS</c>).</param>
/// <param name="Action">What the key does there, in words (<c>Open the backpack</c>).</param>
/// <param name="KeyName">The key as a neutral name (<c>KeyNameCatalog</c>), never empty.</param>
public sealed record ExternalKeyUse(string Owner, string Action, string KeyName);

/// <summary>
/// Plan 2119 (slice 2): that a mod reads the keyboard now (see <see cref="IExternalModuleProvider.InputClaim"/>).
/// </summary>
/// <param name="Keys">The keys the mod's modules for the controlled person read (its settings file's), each once.</param>
/// <param name="PointerRunning">True while the mod's placement pointer is up (KIS holds its input lock for it): the head's own flight and crew keys stand
/// aside, the camera keys do not.</param>
public sealed record ExternalInputClaim(IReadOnlyList<ExternalKeyUse> Keys, bool PointerRunning);

/// <summary>Plan 1612: one part of a vessel: its id and its pose in the vessel (assembly) frame.</summary>
public sealed record ExternalPartPose(string PartId, string PartName, double X, double Y, double Z, double Qx, double Qy, double Qz, double Qw);

/// <summary>
/// Plan 2118: a subtree a mod cut off its parent: the vessel it was in, the part that came off (the root of the subtree), the key of the provisional vessel the
/// provider made for it, and the ids of every part that left (the cut part and the parts below it).
/// </summary>
public sealed record ExternalDecoupleRequest(string VesselKey, string CutPartId, string ProvisionalKey, IReadOnlyList<string> PartIds);

/// <summary>
/// Plan 2119 (slice 4): a change a mod made to the world that the flight must carry out (see <see cref="IExternalModuleProvider.TakeWorldChanges"/>). Positions and
/// turns are those of the provider's world: the inertial frame with its second and third axes swapped, the controlled vessel at the origin
/// (<see cref="ExternalWorldFrame"/> turns them into the sim's).
/// </summary>
/// <param name="Key">The provisional key the provider names the change by (the answer of <see cref="IExternalModuleProvider.ConfirmWorldChange"/> carries it).</param>
public abstract record ExternalWorldChange(string Key);

/// <summary>
/// A part a mod made and put down: <paramref name="PartName"/> as a vessel of its own, at <paramref name="Offset"/> from the source part (the assembly frame of the
/// source vessel, metres) and turned by <paramref name="TurnInSourcePart"/> (a rotation in the source part's own frame, x y z w; null: as the source is).
/// </summary>
public sealed record ExternalPartDropped(string Key, string PartName, string SourceVesselKey, string SourcePartId, (double X, double Y, double Z) Offset,
    (double X, double Y, double Z, double W)? TurnInSourcePart) : ExternalWorldChange(Key);

/// <summary>
/// A vessel of the flight a mod moved (KIS's pick-up puts a part down somewhere else): <paramref name="VesselKey"/> goes to <paramref name="Position"/> (the
/// provider's world, the controlled vessel at the origin, metres) turned as <paramref name="Rotation"/> (x y z w) says (the vessel's transform).
/// </summary>
public sealed record ExternalVesselPlaced(string Key, string VesselKey, (double X, double Y, double Z) Position, (double X, double Y, double Z, double W) Rotation)
    : ExternalWorldChange(Key);

/// <summary>The mass a mod's module added to part <paramref name="PartId"/> of vessel <paramref name="VesselKey"/> since the part was first seen (<see cref="IExternalModuleProvider.TakePartMassChanges"/>), signed kilograms.</summary>
public sealed record ExternalPartMassChange(string VesselKey, string PartId, double DeltaKg);

/// <summary>A part of a vessel of the flight a mod took away (KIS's pick-up put it into an inventory): the vessel it was alone in goes.</summary>
public sealed record ExternalPartConsumed(string Key, string VesselKey, string PartId) : ExternalWorldChange(Key);

/// <summary>A mod took the helmet of the person that is vessel <paramref name="VesselKey"/> off or put it on (KIS's inventory window button): the flight carries it out or refuses (the air).</summary>
public sealed record ExternalHelmetChanged(string Key, string VesselKey, bool On) : ExternalWorldChange(Key);

/// <summary>Plan 2120: a piece a mod put back on the vessel it was cut from: the piece's vessel key, the vessel it rejoins, and the ids of the parts that move.</summary>
/// <param name="PieceJoinPartId">Plan 2123: the part of the piece that was coupled (the root of the piece's tree now), or null (a hook back on the part it hung from).</param>
/// <param name="HostJoinPartId">Plan 2123: the part of the host it was coupled to, or null.</param>
public sealed record ExternalCoupleRequest(string PieceKey, string HostKey, IReadOnlyList<string> PartIds, string? PieceJoinPartId = null, string? HostJoinPartId = null);

/// <summary>
/// Plan 2119 (slice 5): a mod joined a part to a craft (KIS's attach: an item of an inventory, or a part that lay free, put on a part's attach node or on its surface).
/// <paramref name="PartName"/> is the part; <paramref name="FreeVesselKey"/> is the vessel of the flight the part lay in as a vessel of its own (null for a part made
/// from an item: the flight makes a new one). The part's own node <paramref name="PartNodeKey"/> meets <paramref name="TargetNodeKey"/> of part
/// <paramref name="TargetPartId"/> of vessel <paramref name="TargetVesselKey"/> (<paramref name="Surface"/>: it is mounted on the surface, no node of the target).
/// The pose is the mod's: <paramref name="Offset"/> from the target part in the target vessel's assembly frame (metres), turned by
/// <paramref name="TurnInTargetPart"/> (a rotation in the target part's own frame, x y z w).
/// </summary>
public sealed record ExternalPartAttached(string Key, string PartName, string? FreeVesselKey, string TargetVesselKey, string TargetPartId, string TargetNodeKey, string PartNodeKey,
    bool Surface, (double X, double Y, double Z) Offset, (double X, double Y, double Z, double W) TurnInTargetPart) : ExternalWorldChange(Key);

/// <summary>
/// Plan 2119 (slice 5): an object a mod draws in the world that the head draws for it (KIS's placement pointer: the held part's model at the place it would go,
/// tinted green when it can be put there, yellow when it is out of reach and red when it cannot). <paramref name="Position"/> is in the frame
/// <see cref="ExternalCameraState"/> uses (relative to the controlled vessel, the sim's axes); <paramref name="Rotation"/> is the turn of the part's own transform in the
/// provider's world (x y z w: the world <see cref="ExternalWorldFrame"/> maps, the sim's with its second and third axes swapped), and <paramref name="Tint"/> is the
/// colour (r g b a, 0 to 1).
/// </summary>
/// <param name="Tinted">Plan 2119 (slice 7): false draws the model as it is (an item equipped on the person); true overlays <paramref name="Tint"/> (the pointer).</param>
public sealed record ExternalWorldObject(string Id, string PartName, (double X, double Y, double Z) Position, (double X, double Y, double Z, double W) Rotation,
    (float R, float G, float B, float A) Tint, bool Tinted = true);

/// <summary>
/// Plan 2119 (slice 7): the pose of one bone of the controlled person's figure (<see cref="IExternalModuleProvider.SetBonePoses"/>), in the person's part's own
/// model axes (the left-handed ones a part model is authored in, what a stand-in transform's local numbers are): <paramref name="Name"/> is the bone's name in the
/// figure (<c>bn_r_mid_a01</c> is the right hand), the position is relative to the part's origin, the turn (x y z w) is the bone's own.
/// </summary>
public sealed record ExternalBonePose(string Name, (double X, double Y, double Z) Position, (double X, double Y, double Z, double W) Rotation);

/// <summary>Plan 1763: one stack link of a part: its own attach node (the config key, e.g. <c>node_stack_front</c>) and the part it holds there (its <see cref="ExternalPartPose.PartId"/>).</summary>
public sealed record ExternalPartLink(string PartId, string NodeKey, string OtherPartId);

/// <summary>Plan 1763: the model objects of one part that its modules turned off, by object name (empty when all of them are on again).</summary>
/// <param name="VesselKey">The vessel the part is on (as <see cref="ExternalVesselState.VesselKey"/>).</param>
/// <param name="PartId">The part's id.</param>
/// <param name="Names">The objects a module changed from the model file: a name alone is an object that is off now (the file has it on), a name with a leading
/// <c>+</c> one that is on now (the file has it off). Empty when none differs.</param>
public sealed record ExternalHiddenObjects(string VesselKey, string PartId, IReadOnlyList<string> Names);

/// <summary>Plan 1685: one biome of a body's map: its stored name, its display text and its map colour (0 to 1 per channel).</summary>
public sealed record ExternalBiome(string Name, string DisplayName, float R, float G, float B);

/// <summary>Plan 1612: one body as external modules see it: size, gravity, spin and its orbit around its parent (angles in degrees, as a save writes them).</summary>
public sealed record ExternalBody(string Name, string? Parent, double Radius, double GravParameter, double RotationPeriod, bool HasAtmosphere, double AtmosphereTop,
    double SemiMajorAxis, double Eccentricity, double InclinationDeg, double LanDeg, double ArgumentOfPeriapsisDeg, double MeanAnomalyAtEpoch, double Epoch,
    (double X, double Y, double Z) Position)
{
    /// <summary>Plan 1617: the game's home body (where the pad is).</summary>
    public bool Home { get; init; }

    /// <summary>Plan 2353: the name the player reads (a planet pack's displayName), or null for <see cref="Name"/>. A mod reads it as the body's displayName.</summary>
    public string? ShownName { get; init; }

    /// <summary>
    /// Plan 1636: whether the body has ground (a terrain model); null when the host does not say (the layer then counts every body but the root as
    /// having ground [H]). A gas giant is false.
    /// </summary>
    public bool? HasSurface { get; init; }
}

/// <summary>One result an external experiment module holds.</summary>
/// <param name="SubjectId">The subject id (experiment@BodySituationBiome).</param>
/// <param name="Title">The result's title as the module gives it.</param>
/// <param name="Amount">Data amount.</param>
/// <param name="TransmitScalar">Share of the value a transmission gives.</param>
/// <param name="LabBoost">Lab boost.</param>
public sealed record ExternalScienceResult(string SubjectId, string Title, double Amount, double TransmitScalar, double LabBoost);

/// <summary>
/// Plan 1612: one control an external part offers the player: a part-window button (an event) or an action-group action. <paramref name="Id"/> is
/// opaque to the session (it hands it back to <see cref="IExternalPart.Invoke"/>); <paramref name="Module"/> and <paramref name="Name"/> are the
/// module's MODULE name and the member's own name (what a craft file's action assignments key it by).
/// </summary>
/// <param name="Id">The id to invoke it by.</param>
/// <param name="Module">The MODULE name.</param>
/// <param name="ModuleOrdinal">Which MODULE of that name on the part (0 for the first).</param>
/// <param name="Name">The event's or action's own name.</param>
/// <param name="Label">The text the module shows.</param>
/// <param name="DefaultGroups">For an action: the groups it is in by default, as the original's flag bits (<c>KSPActionGroup</c>); 0 for none or an event.</param>
/// <param name="ScienceRole">True when the session already offers it as the experiment's own run, reset or review (the session hides it).</param>
/// <param name="ReachMetres">For an event shown on a part of another vessel: how close a person must be to use it (the event's <c>unfocusedRange</c>); 0 when it has none.</param>
public sealed record ExternalControl(string Id, string Module, int ModuleOrdinal, string Name, string Label, int DefaultGroups, bool ScienceRole, double ReachMetres = 0);

/// <summary>The external modules of one part.</summary>
public interface IExternalPart : IDisposable
{
    /// <summary>True when the session's experiment module <paramref name="module"/> (index among <see cref="ExternalPartRequest.ExperimentModules"/>) is run by this part.</summary>
    bool OwnsExperiment(int module);

    /// <summary>
    /// Plan 1979: one more than the highest experiment module index this part runs (the port's own, then a mod's experiment the port does not list), or 0.
    /// A session walks its experiment modules to this count, not only the port's list, or a mod's result is never copied into the session.
    /// </summary>
    int ExperimentCount { get; }

    /// <summary>Runs experiment <paramref name="module"/> (the player's run button or action group). Null when it started, else why not.</summary>
    string? Run(int module);

    /// <summary>Resets experiment <paramref name="module"/>. Null when done, else why not.</summary>
    string? Reset(int module);

    /// <summary>The results experiment <paramref name="module"/> holds now.</summary>
    IReadOnlyList<ExternalScienceResult> Held(int module);

    /// <summary>The result <paramref name="subjectId"/> left experiment <paramref name="module"/> (taken, stored, transmitted, recovered): the module drops it.</summary>
    void Discard(int module, string subjectId);

    /// <summary>True when experiment <paramref name="module"/> counts itself deployed.</summary>
    bool Deployed(int module);

    /// <summary>The modules' saved state (text), given back as <see cref="ExternalPartRequest.SavedState"/>.</summary>
    string SaveState();

    /// <summary>
    /// Plan 1612: the part-window buttons the modules show now (their events that are active and shown in flight; <paramref name="controlled"/> false
    /// keeps only those shown on a vessel the player does not control).
    /// </summary>
    IReadOnlyList<ExternalControl> Events(bool controlled);

    /// <summary>
    /// Plan 2123: as <see cref="Events(bool)"/>, for a part of another vessel seen by a person outside (<paramref name="byPerson"/>): the original shows an
    /// event marked <c>externalToEVAOnly</c> (a person's own reach: KAS's "Attach to a vessel", the winch's grab) only to a person, so it is kept then and
    /// dropped for any other viewer. The default is the old list.
    /// </summary>
    IReadOnlyList<ExternalControl> Events(bool controlled, bool byPerson) => Events(controlled);

    /// <summary>
    /// The distance (m) from the controlled person's centre to the nearest collider this part's modules own (KAS's cable connector, which hangs or lies away from
    /// its winch and is the part's own object), or null when it has none or the person is not known. The original measures an event's unfocused range to the part's
    /// colliders, so a person beside the connector reaches the winch's events though the winch itself is far. Default: none.
    /// </summary>
    double? ObjectGapFromPerson() => null;

    /// <summary>Plan 1612: the modules' action-group actions (all of them; the session reads the groups).</summary>
    IReadOnlyList<ExternalControl> Actions();

    /// <summary>Plan 1612: presses the event or fires the action <paramref name="id"/> (<paramref name="activate"/>: the group was switched on). Null when done, else why not.</summary>
    string? Invoke(string id, bool activate = true);

    /// <summary>
    /// Plan 1612: true when one of the modules is a deploy animation the session's port shows as its own deploy toggle (a module of the stock animation
    /// family): the session then hides that toggle (the module's own event replaces it). A supplied module's port actions are hidden by <see cref="SuppliesModule"/>.
    /// </summary>
    bool ReplacesPortControls { get; }

    /// <summary>Plan 1612: true when this part runs the MODULE <paramref name="moduleName"/> itself (the session's own port of it then stays idle on this part).</summary>
    bool SuppliesModule(string moduleName);

    /// <summary>Plan 1612: the resources the modules moved since the last call (the session applies them to the vessel's tanks), then forgets them.</summary>
    IReadOnlyList<ExternalResourceChange> TakeResourceChanges();

    /// <summary>
    /// Plan 2360: the tanks the modules gave the part after it was made (name, amount, capacity; <see cref="ExternalResource.PartId"/> unused), which the
    /// session adds to the part's own tanks where it holds none of that resource, then forgets them. Default: none.
    /// </summary>
    IReadOnlyList<ExternalResource> TakeAddedResources() => Array.Empty<ExternalResource>();

    /// <summary>Plan 1612: the modules' readouts in the part window now (shown fields: label and value text).</summary>
    IReadOnlyList<(string Label, string Value)> Readouts(bool controlled);

    /// <summary>Plan 1614: the editable fields (sliders, switches) the modules show in the part window now; a field shown here is not also a readout.</summary>
    IReadOnlyList<ExternalField> Fields(bool controlled) => Array.Empty<ExternalField>();

    /// <summary>Plan 1614: sets field <paramref name="id"/> to <paramref name="value"/> (a switch: nonzero is on). Null when done, else why not.</summary>
    string? SetField(string id, double value) => "not supported";

    /// <summary>Plan 1614: the heat the modules put into the part in the last step (kW, the original's <c>AddThermalFlux</c>), then forgets it.</summary>
    double TakeHeatKw() => 0.0;
}

/// <summary>Plan 1614: what kind of part-window control an external module's field is.</summary>
public enum ExternalFieldKind
{
    /// <summary>A slider over <see cref="ExternalField.Min"/> to <see cref="ExternalField.Max"/>.</summary>
    Slider,

    /// <summary>An on/off switch (<see cref="ExternalField.Value"/> 1 or 0).</summary>
    Toggle,

    /// <summary>
    /// Plan 2111: a choice among named options (the original's option chooser): <see cref="ExternalField.Value"/> is the index of the current option in
    /// <see cref="ExternalField.Options"/>, and a set takes an option index.
    /// </summary>
    Choice,
}

/// <summary>
/// Plan 1614: an editable field an external module shows in the part window (a slider or a switch). <paramref name="Id"/> is opaque to the session and goes back
/// to <see cref="IExternalPart.SetField"/>.
/// </summary>
/// <param name="Id">The id to set it by.</param>
/// <param name="Module">The MODULE name.</param>
/// <param name="Name">The field's own name.</param>
/// <param name="Label">The text the module shows.</param>
/// <param name="Kind">Slider or switch.</param>
/// <param name="Value">The value now (a switch: 1 on, 0 off).</param>
/// <param name="Min">A slider's lowest value.</param>
/// <param name="Max">A slider's highest value.</param>
/// <param name="Step">A slider's increment (0: continuous).</param>
/// <param name="Text">The value as the module words it (a switch's own on/off text, else the number with its units).</param>
/// <param name="Stops">Plan 1804: a scale control's stock stops (ascending): a slider snaps to the nearest one unless Shift is held. Null: continuous.</param>
/// <param name="Options">Plan 2111: a <see cref="ExternalFieldKind.Choice"/> field's option labels, in order. Null for any other kind.</param>
/// <param name="Unbounded">Plan 2188: a slider whose range has no upper limit (<see cref="Max"/> is only where the slider stops); a head also offers a typed number, clamped to <see cref="Min"/> only. False for a finite range.</param>
public sealed record ExternalField(string Id, string Module, string Name, string Label, ExternalFieldKind Kind, double Value, double Min, double Max, double Step, string Text, IReadOnlyList<double>? Stops = null, IReadOnlyList<string>? Options = null, bool Unbounded = false);

/// <summary>
/// Plan 1633: the particles of one particle system a mod's code filled (SmokeScreen's engine smoke), for a head to draw. <paramref name="Data"/> holds
/// <paramref name="Count"/> particles of <see cref="Stride"/> numbers each: position x, y, z in the part's own model frame (the part's <c>.mu</c> numbers,
/// metres), size (metres), then colour r, g, b, a (0..1, the alpha already faded by the particle's remaining life).
/// </summary>
/// <param name="VesselKey">The sim vessel's key (its persistent id, else <c>#index</c>).</param>
/// <param name="Active">True for the controlled vessel.</param>
/// <param name="PartId">The part's instance id.</param>
/// <param name="Emitter">The system's number on its part (stable while the part lives).</param>
/// <param name="Count">How many particles <paramref name="Data"/> holds.</param>
/// <param name="Data">The numbers (may be longer than <c>Count * Stride</c>).</param>
public sealed record ExternalParticleCloud(string VesselKey, bool Active, string PartId, int Emitter, int Count, float[] Data)
{
    /// <summary>Numbers per particle.</summary>
    public const int Stride = 8;
}

/// <summary>
/// Plan 1765: one render object a mod's own code made under a part (<see cref="IExternalModuleProvider.RenderObjects"/>). Its numbers are in the owner
/// part's own frame (the engine's numbers, as the part's model is); a head maps them as it maps the part's model.
/// </summary>
/// <param name="VesselKey">The vessel's id (as <see cref="ExternalVesselState.VesselKey"/>).</param>
/// <param name="Active">True for the controlled vessel.</param>
/// <param name="PartId">The owning part's instance id.</param>
/// <param name="Id">The object's number on its part (stable while its renderer lives).</param>
/// <param name="IsLine">True for a line (<see cref="Vertices"/> are its points and <see cref="Widths"/> its half widths); false for a mesh.</param>
/// <param name="Vertices">Three numbers a point, in the owner part's frame (a mesh's vertices already carry its object's transform).</param>
/// <param name="Triangles">A mesh's triangles (three indices each); null for a line.</param>
/// <param name="Widths">A line's half width at each point (metres); null for a mesh.</param>
/// <param name="Colour">Red, green, blue and alpha, 0 to 1 (the renderer's material colour; grey when it has none).</param>
/// <param name="TexturePath">Plan 1773: the main texture's file under the install's GameData (the path a mod's texture url names, with its extension), or null when the
/// material has no texture that has a file here (a texture with pixels a mod made is not carried). The head loads it with its own loaders.</param>
/// <param name="Uvs">Plan 1773: two numbers a vertex (u, v), the mesh's own texture coordinates; null for a line or a mesh without them.</param>
/// <param name="UvTransform">Plan 1773: the material's main texture scale (x, y) and offset (x, y), four numbers; null means scale 1 and offset 0.</param>
public sealed record ExternalRenderObject(string VesselKey, bool Active, string PartId, int Id, bool IsLine, float[] Vertices, int[]? Triangles,
    float[]? Widths, float[] Colour, string? TexturePath = null, float[]? Uvs = null, float[]? UvTransform = null);

/// <summary>
/// Plan 1794: the forces a provider's mods apply to their bodies on one vessel (<see cref="IExternalModuleProvider.TakePartLoad"/>): the summed force (N) and
/// the torque (N m) about the vessel's assembly origin, both in its assembly frame (the same frame and cross product as <see cref="ExternalAeroForces"/>).
/// </summary>
public sealed record ExternalPartLoad((double X, double Y, double Z) ForceAssembly, (double X, double Y, double Z) TorqueAssemblyAboutOrigin);

/// <summary>
/// Plan 1799: one mod wheel collider's live state (<see cref="IExternalModuleProvider.TakeWheelDrives"/>): its part, radius and suspension travel (metres),
/// spring and damper (N/m, N s/m), and the motor and brake torques (N m) the mod set on it.
/// </summary>
public sealed record ExternalWheelDrive(string PartId, double RadiusMetres, double TravelMetres, double SpringNPerMetre, double DamperNSecPerMetre,
    double MotorTorqueNm, double BrakeTorqueNm);

/// <summary>
/// Plan 2093: a hosted aerodynamics provider's load on each part of one vessel, in arrays the session owns (<see cref="ExternalModules.AeroPartBuffer"/>). The session
/// names the vessel and its parts (<see cref="SetParts"/>, a new id array only when the part list changes); the provider writes each part's force (N) and its moment
/// about the vessel's assembly origin (N m), three numbers a part, in the assembly frame and with the conventions of <see cref="ExternalAeroForces"/>, and sets
/// <see cref="Filled"/> and <see cref="DynamicPressurePa"/>. A part with no load keeps zeros.
/// </summary>
public sealed class ExternalAeroPartBuffer
{
    /// <summary>The vessel the ids belong to (the session's key for it).</summary>
    public string VesselKey { get; private set; } = "";

    /// <summary>The part instance ids, in the session's part order. Replaced, never edited, when the part list changes (a provider may key a cache by the reference).</summary>
    public string[] PartIds { get; private set; } = System.Array.Empty<string>();

    /// <summary>Each part's force, x y z, N, assembly frame.</summary>
    public double[] Force { get; private set; } = System.Array.Empty<double>();

    /// <summary>Each part's moment about the assembly origin (its own torque plus its force at its position), x y z, N m, assembly frame.</summary>
    public double[] TorqueAboutOrigin { get; private set; } = System.Array.Empty<double>();

    /// <summary>True once a provider has written the arrays for the step; the session clears it before each step.</summary>
    public bool Filled { get; set; }

    /// <summary>The dynamic pressure (Pa) the loads were computed at.</summary>
    public double DynamicPressurePa { get; set; }

    /// <summary>Names the vessel and its parts. <paramref name="partIds"/> is kept by reference.</summary>
    public void SetParts(string vesselKey, string[] partIds)
    {
        VesselKey = vesselKey;
        PartIds = partIds;
        if (Force.Length < partIds.Length * 3)
        {
            Force = new double[partIds.Length * 3];
            TorqueAboutOrigin = new double[partIds.Length * 3];
        }
        Filled = false;
    }

    /// <summary>Zeroes the loads of the named parts (a provider calls it before it writes a step).</summary>
    public void Clear()
    {
        System.Array.Clear(Force, 0, PartIds.Length * 3);
        System.Array.Clear(TorqueAboutOrigin, 0, PartIds.Length * 3);
    }
}

/// <summary>
/// Plan 2359 (slice A): the flow the sim gave a vessel's heating mods at the start of a step: the ambient and recovery temperatures (K), our convective
/// coefficient (W m^-2 K^-1), the air density (kg m^-3), speed (m/s), Mach number and the static and dynamic pressures (kPa).
/// </summary>
public sealed record ExternalThermalFlowIn(double AmbientKelvin, double RecoveryKelvin, double CoefficientWm2K, double Density, double Speed,
    double Mach, double StaticPressureKpa, double DynamicPressureKpa);

/// <summary>
/// Plan 2359 (slice A): what a provider's heating mods changed in the flow of one vessel: the external temperature (K) they left and the factor
/// (after / before) on the convective coefficient. The sim applies it to its own recovery temperature and coefficient (plan 2359 slice B).
/// </summary>
public sealed record ExternalThermalFlow(double ExternalKelvin, double CoefficientMultiplier);

/// <summary>Plan 1799: the sim's measurement of one wheel collider's part after a step (<see cref="IExternalModuleProvider.ReportWheelContacts"/>).</summary>
public sealed record ExternalWheelContact(string PartId, bool Grounded, double RevolutionsPerMinute);

/// <summary>
/// Plan 1673: an aerodynamic load from a provider's mods on one vessel: the summed force (N) and the torque (N m) about the vessel's assembly origin, both in its
/// assembly frame (the craft file's left-handed axes, as <see cref="ExternalVesselState.InertialToAssembly"/> gives them; the torque taken with that
/// frame's cross product, so a consumer in the sim's right-handed body frame negates it after the map), and the dynamic pressure (Pa) it was computed at.
/// </summary>
public sealed record ExternalAeroForces(
    (double X, double Y, double Z) ForceAssembly,
    (double X, double Y, double Z) TorqueAssemblyAboutOrigin,
    double DynamicPressurePa)
{
    /// <summary>
    /// Plan 1682: what the mods' control surfaces can do: the torque (N m) a full command on each control axis (pitch, yaw, roll, the control frame) gives at
    /// <see cref="DynamicPressurePa"/>, as the mods report it to the original's stability assist (<c>ITorqueProvider.GetPotentialTorque</c>); null when no
    /// mod module reports one (then the session's own surface authority stays in use).
    /// </summary>
    public (double Pitch, double Yaw, double Roll)? SurfaceAuthority { get; init; }

    /// <summary>
    /// Plan 1682: the time constant (s) with which the mods' control surfaces follow their command (a first-order lag), so the session can deliver the
    /// command of the step it is in (the provider's tick saw the previous one); 0 when not known.
    /// </summary>
    public double SurfaceTimeConstantSeconds { get; init; }

    /// <summary>
    /// Plan 2066: the load on each of the parts in <see cref="ExternalModules.AeroPartIdsWanted"/> (the part's id, the force and the torque about the vessel's
    /// assembly origin, both assembly frame, as the vessel's totals are), or null when none was asked for or none has a load.
    /// </summary>
    public IReadOnlyDictionary<string, ExternalPartLoad>? PartLoads { get; init; }
}
