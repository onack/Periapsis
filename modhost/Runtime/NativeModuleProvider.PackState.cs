// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.World;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2244: a vessel that goes on rails stays loaded for the mods while it is within the load range, so its stand-in parts are not made again when it comes
/// back. The original tells a part when its vessel is packed (<c>OnPartPack</c>) and unpacked (<c>OnPartUnpack</c>, the message a part gets when it starts in
/// physics too); a mod's part (KAS's winch connector: its state machine starts in <c>OnPartUnpack</c>) reads that message to re-enter its physics. This file
/// finds the vessels whose packed state changed since the last step and sends those messages to their parts. Generic (ADR-019): nothing here names a mod.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>The vessels the provider has told the parts are packed (the last state it sent for each loaded vessel).</summary>
    private readonly HashSet<string> _packedVessels = new(StringComparer.Ordinal);

    /// <summary>Plan 2245: the <c>OnPartPack</c> messages sent so far (one per stand-in part per change), for the harness's link log.</summary>
    public int PackMessagesSent { get; private set; }

    /// <summary>Plan 2245: the <c>OnPartUnpack</c> messages sent so far (one per stand-in part per change), for the harness's link log.</summary>
    public int UnpackMessagesSent { get; private set; }

    /// <summary>Plan 2245: the first pack and unpack changes, as "vessel (last six of its id) message parts" (the harness's diagnostic; capped).</summary>
    public List<string> PackChangeLog { get; } = new();

    /// <summary>
    /// Plan 2244: the packed-state changes in <paramref name="vessels"/> against <paramref name="packed"/>, and the set brought up to date: a vessel whose
    /// <see cref="ExternalVesselState.OnRails"/> differs from the set is reported (true: packed, now; false: unpacked, now). A vessel the step no longer
    /// lists leaves the set (its parts are gone with it). Each vessel once per step, in the order given.
    /// </summary>
    internal static IReadOnlyList<(string VesselKey, bool Packed)> ApplyPackStates(IReadOnlyList<ExternalVesselState> vessels, ISet<string> packed)
    {
        var changes = new List<(string VesselKey, bool Packed)>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var vessel in vessels)
        {
            if (string.IsNullOrEmpty(vessel.VesselKey) || !listed.Add(vessel.VesselKey))
                continue;
            var nowPacked = vessel.OnRails;
            if (nowPacked == packed.Contains(vessel.VesselKey))
                continue;
            if (nowPacked)
                packed.Add(vessel.VesselKey);
            else
                packed.Remove(vessel.VesselKey);
            changes.Add((vessel.VesselKey, nowPacked));
        }
        packed.IntersectWith(listed.ToList());
        return changes;
    }

    /// <summary>
    /// Plan 2244: sends <c>OnPartPack</c> or <c>OnPartUnpack</c> to every stand-in part of each vessel whose packed state changed this step
    /// (<see cref="ApplyPackStates"/>), through the world's guard so a mod's exception is logged, not thrown into the step.
    /// </summary>
    private void SendPackMessages(IReadOnlyList<ExternalVesselState> vessels)
    {
        foreach (var (vesselKey, packed) in ApplyPackStates(vessels, _packedVessels))
        {
            var message = packed ? "OnPartPack" : "OnPartUnpack";
            var sent = 0;
            foreach (var ((key, _), (part, _)) in _flightParts.ToList())
            {
                if (key != vesselKey)
                    continue;
                sent++;
                if (packed)
                    PackMessagesSent++;
                else
                    UnpackMessagesSent++;
                _world?.Runtime.Guard(() => part.SendMessage(message));
            }
            // Plan 2245: a vessel whose parts are not made yet keeps its change for the step that makes them. A part's creation message is OnPartUnpack
            // whatever its vessel's state, so a part made in a packed vessel needs the pack message at the next step; the change is reported again then.
            if (PackChangeLog.Count < 50)
                PackChangeLog.Add(vesselKey[Math.Max(0, vesselKey.Length - 6)..] + " " + message + " parts " + sent);
            if (sent == 0)
                ReportAgain(_packedVessels, vesselKey, packed);
        }
    }

    /// <summary>
    /// Plan 2245: undoes a change <see cref="ApplyPackStates"/> recorded for a vessel that had no parts to send it to (the set then says what the vessel
    /// was before the change), so the next step reports the change again.
    /// </summary>
    internal static void ReportAgain(ISet<string> packed, string vesselKey, bool packedNow)
    {
        if (packedNow)
            packed.Remove(vesselKey);
        else
            packed.Add(vesselKey);
    }
}
