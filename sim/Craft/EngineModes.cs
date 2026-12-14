// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Concurrent;

using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Craft;

/// <summary>
/// The <c>MultiModeEngine</c> module of a part (plan 092): the <c>engineID</c> of its primary and secondary mode
/// and whether the part offers automatic switching. Keys are <c>[C]</c> (2 of 2 parts in the install:
/// <c>primaryEngineID</c>, <c>secondaryEngineID</c>, the two display-name keys, optional <c>carryOverThrottle</c>
/// and <c>autoSwitchAvailable</c>).
/// </summary>
/// <param name="PrimaryEngineId">The mode a part starts in.</param>
/// <param name="SecondaryEngineId">The other mode.</param>
/// <param name="AutoSwitchAvailable"><c>[H]</c> true unless <c>autoSwitchAvailable = False</c>: the key only ever
/// appears as <c>False</c> (1 of 2 parts), which reads as "available unless said otherwise".</param>
public sealed record MultiModeSpec(string? PrimaryEngineId, string? SecondaryEngineId, bool AutoSwitchAvailable);

/// <summary>
/// Engine modes of a part (plan 092). A part's modes are its engine modules in file order. Without a
/// <c>MultiModeEngine</c> module a part has exactly one mode, so every existing caller behaves as before. With it,
/// the module whose <c>engineID</c> equals <c>primaryEngineID</c> is the primary mode and the one equal to
/// <c>secondaryEngineID</c> the secondary; a missing ID match falls back to file order (reported once per part
/// through <see cref="FileOrderFallback"/>). The ID-to-module match is <c>[C]</c> on 2 of 2 parts.
/// </summary>
public static class EngineModes
{
    public const string ModuleName = "MultiModeEngine";

    /// <summary>
    /// Auto-switch thresholds (plan 092 <c>[H]</c>, invented, kept together so one observation changes both): a part
    /// running its primary mode moves to the secondary when the primary's jet thrust scale falls below
    /// <see cref="AutoSwitchToSecondaryBelow"/>, and moves back when it rises above <see cref="AutoSwitchToPrimaryAbove"/>.
    /// The gap is hysteresis, so the mode cannot flap at the boundary.
    /// </summary>
    public const double AutoSwitchToSecondaryBelow = 0.05;

    /// <inheritdoc cref="AutoSwitchToSecondaryBelow"/>
    public const double AutoSwitchToPrimaryAbove = 0.15;

    /// <summary>
    /// The auto-switch rule (plan 092 <c>[H]</c>): whether the part should run its secondary mode next step.
    /// A primary mode without jet terms (<paramref name="primaryScale"/> null) never switches. A mode the vessel
    /// cannot feed is never chosen (when neither can be fed the current mode stays).
    /// </summary>
    /// <param name="runningSecondary">The current mode.</param>
    /// <param name="primaryScale">The primary mode's jet thrust scale now, or null when it has no jet terms.</param>
    /// <param name="primaryFed">The primary mode's propellant mix is drainable.</param>
    /// <param name="secondaryFed">The secondary mode's propellant mix is drainable (only gates leaving the primary).</param>
    public static bool WantSecondary(bool runningSecondary, double? primaryScale, bool primaryFed, bool secondaryFed)
    {
        if (primaryScale is not { } scale)
            return runningSecondary;
        if (!runningSecondary)
        {
            var primaryFailing = scale < AutoSwitchToSecondaryBelow || !primaryFed;
            return primaryFailing && secondaryFed;
        }
        var primaryRecovered = scale > AutoSwitchToPrimaryAbove && primaryFed;
        return !primaryRecovered;
    }

    /// <summary>Raised once per part name when a multi-mode part's engine IDs do not match its engine modules.</summary>
    public static event Action<string>? FileOrderFallback;

    private static readonly ConcurrentDictionary<string, byte> Reported = new(StringComparer.Ordinal);

    /// <summary>Read the part's <c>MultiModeEngine</c> module; false when it has none.</summary>
    public static bool TryReadMultiMode(PartDefinition definition, out MultiModeSpec? spec)
    {
        Guard.ThrowIfNull(definition);
        // Plan 1504: a definition answers the same way every time, and the step asks for every activated engine on every tick (the node walk and its value
        // lists were 80 KiB a tick on a 50-engine craft).
        spec = MultiModeCache.GetValue(definition, static d => new MultiModeBox(ReadMultiMode(d))).Spec;
        return spec is not null;
    }

    private sealed class MultiModeBox
    {
        public MultiModeBox(MultiModeSpec? spec) => Spec = spec;
        public MultiModeSpec? Spec { get; }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, MultiModeBox> MultiModeCache = new();

    private static MultiModeSpec? ReadMultiMode(PartDefinition definition)
    {
        MultiModeSpec? spec = null;
        foreach (var child in definition.SourceNode.Nodes)
        {
            if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = child.GetValues("name");
            if (names.Count == 0 || names[0].Trim() != ModuleName)
                continue;
            var unavailable = child.GetValues("autoSwitchAvailable") is { Count: > 0 } av
                              && string.Equals(av[0].Trim(), "false", StringComparison.OrdinalIgnoreCase);
            spec = new MultiModeSpec(
                Trimmed(child, "primaryEngineID"), Trimmed(child, "secondaryEngineID"), !unavailable);
            return spec;
        }
        return null;
    }

    /// <summary>
    /// The part's engine specs in mode order: primary first, secondary second (two entries). A part without
    /// <c>MultiModeEngine</c> lists its first engine module only; one without engine modules lists none.
    /// </summary>
    public static IReadOnlyList<StockEngineSpec> ListModes(PartDefinition definition)
    {
        Guard.ThrowIfNull(definition);
        // Plan 456: read once per part definition. The thruster-group builder asks for every activated engine on every call (a staging asks for the engines of every stage in one frame),
        // and each answer parsed the part's config again: 7 ms of a stage press on a 600-part craft.
        return ModesCache.GetValue(definition, ReadModes);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, IReadOnlyList<StockEngineSpec>> ModesCache = new();

    private static IReadOnlyList<StockEngineSpec> ReadModes(PartDefinition definition)
    {
        if (!TryReadMultiMode(definition, out var mm) || mm is null)
            return DemoEngineModule.ParseAllStockEngines(definition, firstOnly: true);

        return SelectMultiMode(definition, DemoEngineModule.ParseAllStockEngines(definition));
    }

    /// <summary>
    /// Plan 2332 (F2): the part's modes of a part instance, where a provider supplies engine modules (<see cref="EngineModuleNames.HasSuppliedEngineCandidate"/>):
    /// the stock engines and the supplied ones in file order, then the same mode choice as <see cref="ListModes"/>. Not cached: the supplied state is
    /// the flight's. A definition without a candidate, or no provider, is <see cref="ListModes"/>.
    /// </summary>
    public static IReadOnlyList<StockEngineSpec> ListModesFor(PartDefinition definition, string partInstanceId)
    {
        Guard.ThrowIfNull(definition);
        if (ExternalModules.Provider is null || !EngineModuleNames.HasSuppliedEngineCandidate(definition))
            return ListModes(definition);

        // Plan 2332 (L2): the stage analysis and the spool read this every step; a flight part's modes are kept until the provider's
        // flight state changes (ExternalModules.FlightStateGeneration), and a part read from the editor's numbers is not kept.
        var byId = FlightModesCache.GetOrCreateValue(definition);
        var generation = ExternalModules.FlightStateGeneration;
        lock (byId)
        {
            if (byId.TryGetValue(partInstanceId, out var kept) && kept.Generation == generation)
                return kept.Modes;
        }

        var stock = DemoEngineModule.ParseAllStockEngines(definition);
        var engines = new List<StockEngineSpec>();
        var moduleIndex = -1;
        var stockIndex = 0;
        var fromEditor = false;
        foreach (var child in definition.SourceNode.Nodes)
        {
            if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal))
                continue;
            moduleIndex++;
            var names = child.GetValues("name");
            if (names.Count == 0)
                continue;
            var name = names[0].Trim();
            if (EngineModuleNames.IsStock(name))
            {
                if (stockIndex < stock.Count)
                    engines.Add(stock[stockIndex]);
                stockIndex++;
            }
            else if (name.StartsWith(EngineModuleNames.FamilyPrefix, StringComparison.Ordinal))
            {
                // Plan 2332 (K): a part the editor holds has no flight state: its definition's numbers
                var flight = ExternalModules.EngineStateOf(partInstanceId, moduleIndex);
                fromEditor |= flight is null;
                var state = flight ?? ExternalModules.EditorEngineStateOf(definition, moduleIndex);
                if (state is null)
                    continue;
                engines.Add(DllEngineSpec(child, state));
            }
        }

        IReadOnlyList<StockEngineSpec> modes;
        if (!TryReadMultiMode(definition, out var mm) || mm is null)
            modes = engines.Count == 0 ? engines : new[] { engines[0] };
        else
            modes = SelectMultiMode(definition, engines);

        if (!fromEditor)
        {
            lock (byId)
            {
                if (byId.Count >= 256)
                    byId.Clear(); // a bound on the part instances kept for one definition (a session's parts come and go)
                byId[partInstanceId] = new FlightModes(generation, modes);
            }
        }
        return modes;
    }

    private sealed record FlightModes(int Generation, IReadOnlyList<StockEngineSpec> Modes);

    /// <summary>Plan 2332 (L2): the modes of a flight part per definition and part instance, valid for one flight-state generation (see <see cref="ListModesFor"/>).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, Dictionary<string, FlightModes>> FlightModesCache = new();

    /// <summary>
    /// Plan 2332 (F2): the engine a supplied module runs as, from its provider state: thrust (kN, zero while flamed out), the vacuum and sea-level specific
    /// impulses (the atmosphere curve's first and last keys), the propellants, the module's engine ID and type. Its thrust vector is the module's own key.
    /// </summary>
    internal static StockEngineSpec DllEngineSpec(Periapsis.Data.Config.ConfigNode module, ExternalEngineState state)
    {
        var vac = 0.0;
        var sea = 0.0;
        if (state.IspKeys.Count > 0)
        {
            var keys = state.IspKeys.OrderBy(k => k.Time).ToList();
            vac = keys[0].Isp;
            sea = keys[^1].Isp;
        }
        if (sea <= 0)
            sea = vac;
        var tvtn = module.GetValues("thrustVectorTransformName") is { Count: > 0 } tv && tv[0].Trim().Length > 0 ? tv[0].Trim() : null;
        return new StockEngineSpec(
            state.FlameOut ? 0.0 : state.MaxThrustKn, vac, sea, tvtn, state.Propellants, state.EngineType,
            EngineId: state.EngineId, ThrottleLocked: state.ThrottleLocked, AllowShutdown: state.AllowShutdown);
    }

    /// <summary>The mode choice of a multi-mode part over its engines in file order (plan 092): the primary and secondary by engineID, else file order.</summary>
    private static IReadOnlyList<StockEngineSpec> SelectMultiMode(PartDefinition definition, IReadOnlyList<StockEngineSpec> engines)
    {
        if (!TryReadMultiMode(definition, out var mm) || mm is null)
            return engines.Count == 0 ? engines : new[] { engines[0] };
        if (engines.Count == 0)
            return engines;

        var primary = FindById(engines, mm.PrimaryEngineId);
        var secondary = FindById(engines, mm.SecondaryEngineId);
        if (primary is null || secondary is null || ReferenceEquals(primary, secondary))
        {
            // [H] fall back to file order: first module is primary, second (if any) secondary.
            if (Reported.TryAdd(definition.Name, 0))
                FileOrderFallback?.Invoke(definition.Name);
            return engines.Count > 2 ? new[] { engines[0], engines[1] } : engines;
        }
        return new[] { primary, secondary };
    }

    /// <summary>Plan 2332 (F2): the engine spec of the selected mode of a part instance (see <see cref="ListModesFor"/>); false when it has none.</summary>
    public static bool TryPickFor(PartDefinition definition, string partInstanceId, bool runningSecondary, out StockEngineSpec? spec)
    {
        var modes = ListModesFor(definition, partInstanceId);
        if (modes.Count == 0)
        {
            spec = null;
            return false;
        }
        spec = runningSecondary && modes.Count >= 2 ? modes[1] : modes[0];
        return true;
    }

    /// <summary>
    /// Whether a part's auto-switch is on (plan 092 <c>[H]</c>): never when the part says
    /// <c>autoSwitchAvailable = False</c>, else the explicit choice for the part instance, else on.
    /// </summary>
    public static bool IsAutoSwitchOn(MultiModeSpec mode, IReadOnlyDictionary<string, bool>? explicitChoices, string partInstanceId)
    {
        if (!mode.AutoSwitchAvailable)
            return false;
        return explicitChoices is null || !explicitChoices.TryGetValue(partInstanceId, out var on) || on;
    }

    /// <summary>Whether the part offers two modes (a <c>MultiModeEngine</c> module with two engine modules).</summary>
    public static bool IsMultiMode(PartDefinition definition) => ListModes(definition).Count >= 2;

    /// <summary>
    /// The engine spec of the selected mode. <paramref name="runningSecondary"/> is ignored for a part with one mode.
    /// False when the part has no engine module.
    /// </summary>
    public static bool TryPick(PartDefinition definition, bool runningSecondary, out StockEngineSpec? spec)
    {
        var modes = ListModes(definition);
        if (modes.Count == 0)
        {
            spec = null;
            return false;
        }
        spec = runningSecondary && modes.Count >= 2 ? modes[1] : modes[0];
        return true;
    }

    private static StockEngineSpec? FindById(IReadOnlyList<StockEngineSpec> engines, string? id)
    {
        if (id is null)
            return null;
        foreach (var e in engines)
            if (string.Equals(e.EngineId, id, StringComparison.Ordinal))
                return e;
        return null;
    }

    private static string? Trimmed(ConfigNode node, string key)
    {
        var v = node.GetValues(key);
        return v.Count > 0 && v[0].Trim().Length > 0 ? v[0].Trim() : null;
    }
}
