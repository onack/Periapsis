// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2317: the crew's EVA events for the loaded mods. The original raises <c>GameEvents.onCrewOnEva</c> (from = the part the person left, to = the
/// person's kerbal part) when a person goes outside, and <c>GameEvents.onCrewBoardVessel</c> (from = the kerbal part, to = the part the person boards)
/// when they get back in. TAC Life Support fills the person's supplies on the first and returns what is left on the second. The sim does the move; the
/// host raises the events once per move, in the step that sees it.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>The people on EVA that the host has announced, by name: their kerbal stand-in part and the part they left.</summary>
    private readonly Dictionary<string, (Part Kerbal, Part Origin)> _evaOut = new(StringComparer.Ordinal);

    /// <summary>The stand-in part each person sat in, by name, as the last step wrote it (read before the step's craft crew is mirrored).</summary>
    private Dictionary<string, Part> CrewOriginsBeforeStep()
    {
        var map = new Dictionary<string, Part>(StringComparer.Ordinal);
        foreach (var written in _crewWritten.Values)
            foreach (var (part, name) in written)
                map[name] = part;
        return map;
    }

    /// <summary>
    /// Raises the EVA events of this step: a person who is now on EVA and has no kerbal part announced yet goes out (once the kerbal part exists); a
    /// person announced on EVA who is aboard a craft again boards it. Runs after the step's vessels are mirrored.
    /// </summary>
    private void FireCrewEvaEvents(IReadOnlyList<ExternalVesselState> vessels, Dictionary<string, Part> origins)
    {
        var onEva = new Dictionary<string, ExternalVesselState>(StringComparer.Ordinal);
        foreach (var v in vessels)
            if (v.Eva is { } eva)
                onEva[eva.CrewName] = v;
        if (onEva.Count == 0 && _evaOut.Count == 0)
            return;
        foreach (var (name, v) in onEva)
        {
            if (_evaOut.ContainsKey(name))
                continue;
            var kerbal = _parts.FirstOrDefault(p => p.VesselKey == v.VesselKey && p.Host.Part.name == KerbalPartName)?.Host.Part;
            if (kerbal is null)
                continue; // the kerbal part is made by the next step; the event waits for it
            origins.TryGetValue(name, out var origin);
            _evaOut[name] = (kerbal, origin!);
            if (origin is not null)
                GameEvents.onCrewOnEva.Fire(new GameEvents.FromToAction<Part, Part>(origin, kerbal));
        }
        foreach (var name in _evaOut.Keys.ToList())
        {
            if (onEva.ContainsKey(name))
                continue;
            var (kerbal, _) = _evaOut[name];
            _evaOut.Remove(name);
            // Aboard a craft again: the part the step wrote the person into.
            var target = _crewWritten.Values.SelectMany(w => w).FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.Ordinal)).Part;
            if (target is not null)
                GameEvents.onCrewBoardVessel.Fire(new GameEvents.FromToAction<Part, Part>(kerbal, target));
        }
    }
}
