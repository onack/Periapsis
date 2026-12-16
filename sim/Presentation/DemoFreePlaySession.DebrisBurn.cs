// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Runtime.CompilerServices;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 677: a loaded vessel near the controlled one keeps its running engines burning. A stage dropped with its engine still lit
/// thrusts along its own attitude (which the air and its stored turning rate move, nobody steers it), uses its propellant and
/// shows its plume and plays its sound, at the throttle it was left at; a solid motor burns at full thrust whatever the throttle.
/// Only the unpacked pieces (the physics bubble) burn; a vessel on rails does not (as in the original, an unloaded vessel does not thrust).
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>What one part list holds in engines, found once per list (plan 677; the shared lists are replaced, never edited).</summary>
    private sealed class DebrisEngineScan
    {
        public HashSet<string>? Activated;
        public bool HasEngine;
        /// <summary>No live group is left (every feed ran dry): the piece is a coaster from then on, until its part list or activation changes.</summary>
        public bool Dry;
        public BuiltBurn? Built;
        /// <summary>The live group list the last <see cref="LiveDebrisEngineIds"/> answered for, and its ids (plan 1556).</summary>
        public IReadOnlyList<ActiveEngines.ThrusterGroup>? LiveGroups;
        public HashSet<string>? LiveIds;
    }

    /// <summary>The engine groups, thrust axis and gate throttle of a piece, with the inputs they were built from.</summary>
    private sealed record BuiltBurn(
        object? Limits, object? Modes, double Throttle, int TankCount,
        IReadOnlyList<ActiveEngines.ThrusterGroup> Groups, Vec3 Axis, double Gate);

    private readonly ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, DebrisEngineScan> _debrisEngineScans = new();

    /// <summary>The engines of each unpacked non-primary vessel that burned in the last bubble step, by vessel index (cleared and refilled every step).</summary>
    private readonly Dictionary<int, HashSet<string>> _debrisBurning = new();

    /// <summary>The engine parts of vessel <paramref name="index"/> (not the controlled one) that burned in the last step, or null.</summary>
    public HashSet<string>? BurningEnginesOfVessel(int index) =>
        _debrisBurning.Count > 0 && _debrisBurning.TryGetValue(index, out var burning) ? burning : null;

    /// <summary>The throttle another vessel was left at (0 when none was recorded), for the head's plume and sound.</summary>
    public double OtherVesselThrottle(int index) =>
        index >= 0 && index < World.Vessels.Count ? System.Math.Clamp(World.Vessels[index].Throttle ?? 0.0, 0.0, 1.0) : 0.0;

    /// <summary>Writes the throttle the controlled vessel has now into its world record, so a piece that leaves it carries the throttle it was left at.</summary>
    private void SyncThrottleToWorld(int index)
    {
        if (index == PrimaryVesselIndex && index < World.Vessels.Count)
            World.SetThrottle(index, _controls.Throttle);
    }

    /// <summary>
    /// What a burning piece needs for one bubble step: the live engine groups, the thrust axis in the piece's body frame and the throttle that gates the burn.
    /// Null when the piece has no lit engine, no propellant, or no throttle (a solid motor ignores the throttle).
    /// </summary>
    private bool TryPrepareDebrisBurn(
        WorldVessel entry, out IReadOnlyList<ActiveEngines.ThrusterGroup> groups, out Vec3 axisBody, out double gate)
    {
        groups = Array.Empty<ActiveEngines.ThrusterGroup>();
        axisBody = Vec3.UnitZ;
        gate = 0.0;
        if (_partCatalogueByName is null || entry.Inventory is not { } inventory
            || entry.AssemblyParts is not { Count: > 0 } parts || entry.ActivatedPartIds is not { Count: > 0 } activated)
            return false;

        var scan = _debrisEngineScans.GetOrCreateValue(parts);
        if (!ReferenceEquals(scan.Activated, activated))
        {
            scan.Activated = activated;
            scan.Dry = false;
            scan.Built = null;
            scan.HasEngine = ActiveEngines.FindActivatedEngineIndices(parts, activated, _partCatalogueByName).Count > 0;
        }
        if (!scan.HasEngine || scan.Dry)
            return false;

        var throttle = System.Math.Clamp(entry.Throttle ?? 0.0, 0.0, 1.0);
        // What the groups, the axis and the gate depend on is the part list, the activation, the limiters and modes, the throttle and the tank layout: rebuilt only when one changes
        // (a burning piece asked for them every step, and a stage press leaves several of them burning).
        if (scan.Built is { } built && ReferenceEquals(built.Limits, entry.ThrustLimits) && ReferenceEquals(built.Modes, entry.EngineModes)
            && built.Throttle == throttle && built.TankCount == inventory.Tanks.Count)
        {
            if (built.Groups.Count == 0 || ActiveEngines.LiveGroups(built.Groups, inventory).Count == 0)
            {
                if (built.Groups.Count > 0)
                    scan.Dry = true;
                return false;
            }
            groups = built.Groups;
            axisBody = built.Axis;
            gate = built.Gate;
            return true;
        }
        var all = ActiveEngines.BuildThrusterGroups(
            parts, activated, _partCatalogueByName, _decouplerPartNames, inventory, _resourceDensities,
            entry.ThrustLimits, entry.EngineModes);
        List<ActiveEngines.ThrusterGroup>? stamped = null;
        for (var gi = 0; gi < all.Count; gi++)
        {
            var g = all[gi];
            // [H] A piece's electric engine would need its charge pool, which a loose piece does not run: it coasts.
            if (g.Thruster.ElectricChargePerKg > 0)
                continue;
            var locked = true;
            foreach (var idx in g.EnginePartIndices)
            {
                var part = parts[idx];
                if (part.PartName is null || !_partCatalogueByName.TryGetValue(part.PartName, out var def)
                    || !DemoEngineModule.TryParseEngine(def, part.PartInstanceId, ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId), out var spec)
                    || spec is null || !spec.ThrottleLocked)
                {
                    locked = false;
                    break;
                }
            }
            if (!locked && throttle <= 0)
                continue;
            var burn = locked
                ? new ActiveEngines.ThrusterGroup(g.Thruster, g.FeedTankIndices, g.EnginePartIndices, g.EnginePushAxes) { EffectiveThrottle = 1.0, FuelThrottle = 1.0 }
                : g;
            (stamped ??= new List<ActiveEngines.ThrusterGroup>(all.Count)).Add(burn);
            gate = System.Math.Max(gate, locked ? 1.0 : throttle);
        }
        var axis = stamped is null
            ? Vec3.UnitZ
            : ActiveEngines.ThrustAxisBody(parts, activated, _partCatalogueByName, entry.ThrustLimits, entry.EngineModes);
        scan.Built = new BuiltBurn(entry.ThrustLimits, entry.EngineModes, throttle, inventory.Tanks.Count,
            (IReadOnlyList<ActiveEngines.ThrusterGroup>?)stamped ?? Array.Empty<ActiveEngines.ThrusterGroup>(), axis, gate);
        if (stamped is null || ActiveEngines.LiveGroups(stamped, inventory).Count == 0)
        {
            // Nothing can burn: out of propellant (the cache stops the per-step work) or at zero throttle (it may change, so only a dry feed is remembered).
            if (stamped is not null)
                scan.Dry = true;
            return false;
        }

        groups = stamped;
        axisBody = axis;
        return true;
    }

    /// <summary>The engine part ids of the live groups after a step (what the head draws a plume for).</summary>
    private HashSet<string>? LiveDebrisEngineIds(
        IReadOnlyList<ActiveEngines.ThrusterGroup> groups, ResourceInventory inventory, IReadOnlyList<CraftAssemblyPart> parts)
    {
        var live = ActiveEngines.LiveGroups(groups, inventory);
        if (live.Count == 0)
            return null;
        // Plan 1556: the same live groups of the same part list give the same ids; the set is kept (read-only, as the head only reads it) instead of made for every piece every step.
        var scan = _debrisEngineScans.TryGetValue(parts, out var known) ? known : null;
        if (scan?.LiveIds is { } kept && ReferenceEquals(scan.LiveGroups, live))
            return kept;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var gi = 0; gi < live.Count; gi++)
        {
            var indices = live[gi].EnginePartIndices;
            foreach (var idx in indices)
                ids.Add(parts[idx].PartInstanceId);
        }
        if (scan is not null)
        {
            scan.LiveGroups = live;
            scan.LiveIds = ids;
        }
        return ids;
    }
}
