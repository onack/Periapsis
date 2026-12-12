// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2318: the vessel switch the original announces to the mods. The player's switch of control (<c>onVesselSwitching(from, to)</c>) is what a
/// life-support mod reads to record the people of the craft it leaves: TAC's handler checks the outgoing craft's crew (<c>checkVesselHasCrew</c>), and a
/// craft with no crew and no frozen crew has its record dropped. The host never fired the event, and by the first step after the switch the outgoing
/// stand-in had been emptied (its parts moved to the unloaded stand-in), so it reported no crew. The session now hands the switch over before it moves
/// anything. Generic (ADR-019): nothing here names a mod.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>
    /// Plan 2318: fires <c>GameEvents.onVesselSwitching(from, to)</c> for a switch of control, before the session moves the craft (the outgoing stand-in
    /// still holds its parts and people). A stand-in that is not made yet is not announced.
    /// </summary>
    public void VesselSwitching(string fromKey, string toKey)
    {
        if (_world is null)
            return;
        var from = _world.ExistingVessel(fromKey);
        var to = _world.ExistingVessel(toKey);
        if (from is null || to is null)
            return;
        _world.Runtime.Guard(() => GameEvents.onVesselSwitching.Fire(from, to));
    }
}
