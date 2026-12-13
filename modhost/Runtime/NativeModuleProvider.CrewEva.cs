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

    /// <summary>
    /// The stand-in part each person last sat in, by name. It is kept across steps: a person's craft drops them from its written list in the step that
    /// first sees them on EVA, so the origin must outlive the list (and the kerbal part may be a step late).
    /// </summary>
    private readonly Dictionary<string, Part> _crewOrigins = new(StringComparer.Ordinal);

    /// <summary>The stand-in part each person sat in, as the last step wrote it (read before the step's craft crew is mirrored).</summary>
    private Dictionary<string, Part> CrewOriginsBeforeStep()
    {
        foreach (var written in _crewWritten.Values)
            foreach (var (part, name) in written)
                _crewOrigins[name] = part;
        return _crewOrigins;
    }

    /// <summary>
    /// Plan 2317: a person going out has the resources the kerbal prefab holds at that moment (TAC's life support fills the prefab at the space centre).
    /// The stand-in part was made before that, so the missing ones are taken from the prefab here, as the original's part is instantiated from it.
    /// </summary>
    private static void CopyEvaSupplyResources(Part part)
    {
        if (PartLoader.getPartInfoByName(KerbalPartName)?.partPrefab is not { } prefab)
            return;
        foreach (var r in prefab.Resources)
        {
            if (part.Resources.Contains(r.resourceName))
                continue;
            var res = part.Resources.Ensure(r.resourceName, part);
            res.maxAmount = r.maxAmount;
            res.amount = r.amount;
        }
    }

    /// <summary>
    /// Raises the EVA events of this step: a person who is now on EVA and has no kerbal part announced yet goes out (once the kerbal part exists); a
    /// person announced on EVA who is aboard a craft again boards it. Runs after the step's vessels are mirrored.
    /// </summary>
    private void FireCrewEvaEvents(IReadOnlyList<ExternalVesselState> vessels, Dictionary<string, Part> origins)
    {
        // Plan 2320: the events wait for the flight scene. The first step of a flight started with no scene enters it after this point (the space centre's
        // tick, where TAC fills the kerbal prefab), so a person who went out in that step is announced in the next one, with the supplies in place.
        if (_scene != ExternalScene.Flight)
            return;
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
            CopyEvaSupplyResources(kerbal); // plan 2317: the supplies the prefab holds as the person goes out (the original instantiates the part there)
            RefreshResourcePartSet(kerbal.vessel); // plan 2320: TAC's FillEvaSuit reads the suit's vessel set
            if (origin is not null)
                GameEvents.onCrewOnEva.Fire(new GameEvents.FromToAction<Part, Part>(origin, kerbal));
            // Plan 2321: the original hands control to the person's vessel once that vessel exists, and TAC registers the vessel on that switch (its
            // onVesselCreate gate refuses the EVA type). The switch the session announces before the move finds no stand-in yet, so it is fired here.
            if (origin?.vessel is { } leftVessel && kerbal.vessel is { } evaVessel)
                GameEvents.onVesselSwitching.Fire(leftVessel, evaVessel);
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
            {
                RefreshResourcePartSet(target.vessel); // plan 2320: the craft's set, read by TAC's EmptyEvaSuit
                RefreshResourcePartSet(kerbal.vessel);
                GameEvents.onCrewBoardVessel.Fire(new GameEvents.FromToAction<Part, Part>(kerbal, target));
            }
        }
    }
}
