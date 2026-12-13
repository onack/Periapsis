// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2311 (slice B): the crew between the sim and the stand-ins. A loaded craft's people sit in its stand-in parts' crew lists (as the original's parts do),
/// an unloaded craft's in its proto parts. A person a mod kills or removes from a seat is reported to the session once (<see cref="TakeCrewLosses"/>), which
/// takes them off the craft; a mod's change to an unloaded craft's resource is the difference from what the provider last wrote
/// (<see cref="TakeUnloadedResourceChanges"/>), never an absolute amount, so the sim's own changes to the tanks are not undone.
/// </summary>
public sealed partial class NativeModuleProvider
{
    /// <summary>One stand-in record per person, made on first use (the roster's record when the game has one).</summary>
    private readonly Dictionary<string, ProtoCrewMember> _crewRecords = new(StringComparer.Ordinal);

    /// <summary>What the provider last put into each loaded craft's stand-in parts: the part and the person, by craft key.</summary>
    private readonly Dictionary<string, List<(Part Part, string Name)>> _crewWritten = new(StringComparer.Ordinal);

    /// <summary>The losses reported and not yet taken away by the session (a person stays here while the sim still lists them aboard).</summary>
    private readonly HashSet<(string VesselKey, string Name)> _crewLossReported = new();

    private readonly List<ExternalCrewLoss> _crewLosses = new();

    /// <summary>The last amount the provider wrote into each unloaded craft's part resource (the baseline of the mods' change).</summary>
    private readonly Dictionary<(string VesselKey, string PartId, string Resource), double> _unloadedWritten = new();

    private readonly List<ExternalUnloadedResourceChange> _unloadedChanges = new();

    /// <summary>Plan 2324: the people the provider last wrote into each unloaded craft's snapshots (by craft key): what a mod took off them is read against it.</summary>
    private readonly Dictionary<string, List<string>> _unloadedCrewWritten = new(StringComparer.Ordinal);

    /// <summary>Plan 2333: the type each person's record was last reported with (a record is made as a Crew member).</summary>
    private readonly Dictionary<string, string> _crewTypeReported = new(StringComparer.Ordinal);

    /// <summary>Plan 2333: the people whose record's type changed since the last call (a mod's hibernate sets Tourist, its return sets Crew), then forgotten.</summary>
    public IReadOnlyList<ExternalCrewTypeChange> TakeCrewTypeChanges()
    {
        List<ExternalCrewTypeChange>? list = null;
        foreach (var (name, record) in _crewRecords)
        {
            var type = record.type.ToString();
            if (string.Equals(_crewTypeReported.GetValueOrDefault(name, ProtoCrewMember.KerbalType.Crew.ToString()), type, StringComparison.Ordinal))
                continue;
            _crewTypeReported[name] = type;
            (list ??= new List<ExternalCrewTypeChange>()).Add(new ExternalCrewTypeChange(name, type));
        }
        return list ?? (IReadOnlyList<ExternalCrewTypeChange>)Array.Empty<ExternalCrewTypeChange>();
    }

    /// <summary>Plan 2311: the people a mod removed from a loaded craft since the last call, then forgotten.</summary>
    public IReadOnlyList<ExternalCrewLoss> TakeCrewLosses()
    {
        if (_crewLosses.Count == 0)
            return Array.Empty<ExternalCrewLoss>();
        var list = _crewLosses.ToList();
        _crewLosses.Clear();
        return list;
    }

    /// <summary>Plan 2311: what the mods changed in the unloaded craft's resources since the last call, then forgotten.</summary>
    public IReadOnlyList<ExternalUnloadedResourceChange> TakeUnloadedResourceChanges()
    {
        if (_unloadedChanges.Count == 0)
            return Array.Empty<ExternalUnloadedResourceChange>();
        var list = _unloadedChanges.ToList();
        _unloadedChanges.Clear();
        return list;
    }

    /// <summary>
    /// Plan 2311: the record of a person, made once (through the game's roster when there is one, else alone) with the trait given. Its roster status is
    /// set by the caller.
    /// </summary>
    private ProtoCrewMember CrewRecordOf(string name, string trait)
    {
        if (_crewRecords.TryGetValue(name, out var record))
        {
            if (!string.Equals(record.trait, trait, StringComparison.Ordinal))
                record.trait = trait;
            return record;
        }
        var roster = HighLogic.CurrentGame?.CrewRoster;
        record = roster?.GetNewKerbal(ProtoCrewMember.KerbalType.Crew) ?? new ProtoCrewMember();
        record.name = name;
        record.trait = trait;
        record.type = ProtoCrewMember.KerbalType.Crew;
        record.experienceTrait = Experience.ExperienceTrait.Create(null, new Experience.ExperienceTraitConfig { Name = trait, Title = trait }, record);
        _crewRecords[name] = record;
        return record;
    }

    /// <summary>
    /// Plan 2331: the type ("Crew", "Tourist") the mods hold for a person in their record (the mods' view, not the sim roster's: the sim's roster does not
    /// follow a mod's change of type), or null for a person no mod has a record of. For the harness and the tests.
    /// </summary>
    public string? CrewTypeOf(string name) => _crewRecords.TryGetValue(name, out var record) ? record.type.ToString() : null;

    /// <summary>Plan 2311: reports a person's loss from a loaded craft once (until the sim no longer lists them aboard).</summary>
    private void ReportCrewLoss(string vesselKey, string name)
    {
        if (_crewLossReported.Add((vesselKey, name)))
            _crewLosses.Add(new ExternalCrewLoss(vesselKey, name));
    }

    /// <summary>
    /// Plan 2311: mirrors one loaded craft's people into its stand-in parts. A person is lost (reported, and not put back) when the mod made their record
    /// Dead or Missing, or removed them from the stand-in part they sat in while the sim still lists them aboard. A person on EVA is not mirrored here (their
    /// stand-in part is the kerbal, <see cref="ApplyEvaState"/>). A person in a part with no stand-in is put in the craft's first stand-in part, so the
    /// craft's crew count is the sim's.
    /// </summary>
    private void MirrorLoadedCrew(ExternalVesselState v, Vessel vessel)
    {
        var key = v.VesselKey;
        if (v.Eva is not null)
        {
            // Plan 2321: a person outside sits in their kerbal part (ApplyEvaState), and a mod that kills them (TAC, when the suit runs out) takes them off that
            // part's crew or makes them Dead or Missing: that is the loss, reported as a craft's is, so the sim takes the person off the vessel. Only a person
            // already announced outside is checked (the step that puts them in the kerbal part has not run the check yet).
            var outside = v.Eva.CrewName;
            if (_evaOut.ContainsKey(outside))
            {
                var seated = vessel.GetVesselCrew().FirstOrDefault(c => string.Equals(c.name, outside, StringComparison.Ordinal));
                if (seated is null || seated.rosterStatus is ProtoCrewMember.RosterStatus.Dead or ProtoCrewMember.RosterStatus.Missing)
                    ReportCrewLoss(key, outside);
            }
            _crewWritten.Remove(key);
            return;
        }
        var mine = _parts.Where(p => p.VesselKey == key).ToList();
        var stands = mine.Select(p => p.Host.Part).ToList();
        var seatOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < mine.Count; i++)
            seatOf[mine[i].PartId] = i;
        _crewWritten.TryGetValue(key, out var previous);
        // A loss the session has taken off (the sim no longer lists the person aboard) is forgotten, so the person may board again later.
        if (_crewLossReported.Count > 0)
            _crewLossReported.RemoveWhere(r => string.Equals(r.VesselKey, key, StringComparison.Ordinal) && !v.Crew.Any(c => string.Equals(c.Name, r.Name, StringComparison.Ordinal)));
        if (v.Crew.Count == 0 && (previous is null || previous.Count == 0))
            return; // nobody aboard and nothing written: no stand-in part to change
        var aboard = new HashSet<string>(v.Crew.Select(c => c.Name), StringComparer.Ordinal);
        var previousNames = previous is null ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(previous.Select(w => w.Name), StringComparer.Ordinal);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in v.Crew)
        {
            // Reported and still listed: the session has not taken them off yet, so they are not seated again.
            if (_crewLossReported.Contains((key, c.Name)))
            {
                excluded.Add(c.Name);
                continue;
            }
            if (!_crewRecords.TryGetValue(c.Name, out var record) || record.rosterStatus is not (ProtoCrewMember.RosterStatus.Dead or ProtoCrewMember.RosterStatus.Missing))
                continue;
            if (previousNames.Contains(c.Name))
            {
                // Dead or Missing while seated here: the loss.
                excluded.Add(c.Name);
                ReportCrewLoss(key, c.Name);
            }
            else
            {
                // A person who boards again is alive: a Dead or Missing record from an earlier life is cleared.
                record.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            }
        }
        if (previous is not null)
            foreach (var (part, name) in previous)
            {
                if (!aboard.Contains(name) || excluded.Contains(name) || !stands.Any(s => ReferenceEquals(s, part)))
                    continue;
                if (!part.protoModuleCrew.Any(r => string.Equals(r.name, name, StringComparison.Ordinal)))
                {
                    excluded.Add(name);
                    ReportCrewLoss(key, name);
                }
            }
        if (stands.Count == 0)
        {
            _crewWritten.Remove(key);
            return;
        }
        var wanted = new List<ProtoCrewMember>[stands.Count];
        var written = new List<(Part Part, string Name)>();
        foreach (var c in v.Crew)
        {
            if (excluded.Contains(c.Name))
                continue;
            var seat = seatOf.TryGetValue(c.PartId, out var s) ? s : 0;
            var record = CrewRecordOf(c.Name, c.Trait);
            record.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            (wanted[seat] ??= new List<ProtoCrewMember>()).Add(record);
            written.Add((stands[seat], c.Name));
        }
        for (var i = 0; i < stands.Count; i++)
        {
            var current = stands[i].protoModuleCrew;
            var list = wanted[i];
            var same = (list?.Count ?? 0) == current.Count;
            for (var k = 0; same && k < current.Count; k++)
                same = ReferenceEquals(current[k], list![k]);
            if (same)
                continue;
            current.Clear();
            if (list is not null)
                current.AddRange(list);
        }
        // Plan 2312: a mod reads a loaded craft's people from the part's proto snapshot too (TAC's controller counts the occupied parts there and indexes the
        // snapshot's crew: a snapshot without them threw every frame and the life support never ran). The snapshot follows the stand-in part's list.
        for (var i = 0; i < stands.Count; i++)
            FollowSnapshotCrew(stands[i]);
        _crewWritten[key] = written;
    }

    /// <summary>Plan 2311: forgets the crew bookkeeping of the craft that are not in <paramref name="keys"/> (they left the loaded set).</summary>
    private void ForgetCrewOfCraftsNotIn(IReadOnlyList<ExternalVesselState> vessels)
    {
        if (_crewWritten.Count == 0 && _crewLossReported.Count == 0)
            return;
        var keep = new HashSet<string>(vessels.Select(v => v.VesselKey), StringComparer.Ordinal);
        foreach (var gone in _crewWritten.Keys.Where(k => !keep.Contains(k)).ToList())
            _crewWritten.Remove(gone);
        // Plan 2324: a loss of an unloaded craft (still known as one) is kept until the sim no longer lists the person aboard.
        _crewLossReported.RemoveWhere(r => !keep.Contains(r.VesselKey) && !_unloadedCrewWritten.ContainsKey(r.VesselKey));
    }

    /// <summary>
    /// Plan 2311: an unloaded craft's people, into its proto parts' crew (the same records as a loaded craft's stand-in parts). <paramref name="mirrored"/>
    /// are the parts the snapshots follow in order; a person in a part that is not mirrored goes to the first snapshot.
    /// </summary>
    private void MirrorUnloadedCrew(ProtoVessel vessel, string vesselKey, IReadOnlyList<ExternalUnloadedPart> mirrored, IReadOnlyList<ExternalUnloadedPart> all)
    {
        var snaps = vessel.protoPartSnapshots;
        if (snaps.Count == 0)
            return;
        var orphans = all.Where(p => !mirrored.Any(m => string.Equals(m.PartId, p.PartId, StringComparison.Ordinal))).SelectMany(p => p.Crew).ToList();
        var written = new List<string>();
        for (var i = 0; i < mirrored.Count && i < snaps.Count; i++)
        {
            IEnumerable<ExternalCrewMember> crew = mirrored[i].Crew;
            if (i == 0 && orphans.Count > 0)
                crew = crew.Concat(orphans);
            // Plan 2324: a person reported lost is not put back into the snapshot while the sim still lists them (the kill is not undone).
            var towrite = crew.Where(c => !_crewLossReported.Contains((vesselKey, c.Name))).ToList();
            WriteSnapshotCrew(snaps[i], towrite);
            written.AddRange(towrite.Select(c => c.Name));
        }
        _unloadedCrewWritten[vesselKey] = written;
    }

    /// <summary>
    /// Plan 2324: the people a mod took off an unloaded craft since the last mirror. The mirror wrote them into the craft's snapshots, and now a snapshot no
    /// longer holds one (TAC's <c>KillCrewMember</c> removes a person from the snapshot that holds them), or the mod made their record Dead or Missing: that
    /// is a loss, reported as a loaded craft's is, and the sim takes the person off the craft (<see cref="ApplyExternalCrewLosses"/>). The check runs before the
    /// snapshots are written, so the kill is read rather than undone. A loss is forgotten once the sim no longer lists the person aboard.
    /// </summary>
    private void CollectUnloadedCrewLosses(string vesselKey, ProtoVessel vessel, IReadOnlyList<ExternalUnloadedPart> all)
    {
        var listed = new HashSet<string>(all.SelectMany(p => p.Crew).Select(c => c.Name), StringComparer.Ordinal);
        _crewLossReported.RemoveWhere(r => string.Equals(r.VesselKey, vesselKey, StringComparison.Ordinal) && !listed.Contains(r.Name));
        if (!_unloadedCrewWritten.TryGetValue(vesselKey, out var written) || written.Count == 0)
            return;
        var snaps = vessel.protoPartSnapshots;
        foreach (var name in written)
        {
            if (!listed.Contains(name) || _crewLossReported.Contains((vesselKey, name)))
                continue;
            var inSnapshot = snaps.Any(s => s.protoCrewNames.Contains(name));
            var dead = snaps.SelectMany(s => s.protoModuleCrew).Any(r => string.Equals(r.name, name, StringComparison.Ordinal)
                && r.rosterStatus is ProtoCrewMember.RosterStatus.Dead or ProtoCrewMember.RosterStatus.Missing);
            if (_crewRecords.TryGetValue(name, out var record) && record.rosterStatus is ProtoCrewMember.RosterStatus.Dead or ProtoCrewMember.RosterStatus.Missing)
                dead = true;
            if (!inSnapshot || dead)
                ReportCrewLoss(vesselKey, name);
        }
    }

    /// <summary>
    /// Plan 2318: the parts of an unloaded craft that hold people (its stand-in's <c>crewedParts</c>). A craft beyond the load range has no loaded parts, so
    /// its count is what its saved parts hold; a life-support mod's record of the craft (TAC's <c>checkDictionaries</c>) is kept while the count is not zero.
    /// </summary>
    private static int CrewedPartCount(IReadOnlyList<ExternalUnloadedPart> parts) => parts.Count(p => p.Crew.Count > 0);

    /// <summary>Plan 2312: a loaded part's proto snapshot holds the same people as the part (the same records, the same names); nothing is written when they agree.</summary>
    private static void FollowSnapshotCrew(Part part)
    {
        if (part.protoPartSnapshot is not { } snap)
            return;
        var live = part.protoModuleCrew;
        var same = snap.protoModuleCrew.Count == live.Count && snap.protoCrewNames.Count == live.Count;
        for (var k = 0; same && k < live.Count; k++)
            same = ReferenceEquals(snap.protoModuleCrew[k], live[k]);
        if (same)
            return;
        snap.protoCrewNames.Clear();
        snap.protoModuleCrew.Clear();
        foreach (var record in live)
        {
            snap.protoCrewNames.Add(record.name);
            snap.protoModuleCrew.Add(record);
        }
    }

    private void WriteSnapshotCrew(ProtoPartSnapshot snap, IReadOnlyList<ExternalCrewMember> crew)
    {
        var same = snap.protoCrewNames.Count == crew.Count && snap.protoModuleCrew.Count == crew.Count;
        for (var i = 0; same && i < crew.Count; i++)
            same = string.Equals(snap.protoCrewNames[i], crew[i].Name, StringComparison.Ordinal);
        if (same)
            return;
        snap.protoCrewNames.Clear();
        snap.protoModuleCrew.Clear();
        foreach (var c in crew)
        {
            var record = CrewRecordOf(c.Name, c.Trait);
            record.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            snap.protoCrewNames.Add(c.Name);
            snap.protoModuleCrew.Add(record);
        }
    }

    /// <summary>
    /// Plan 2311: before the snapshots of an unloaded craft are overwritten, the mods' change to each resource is the difference between the snapshot's amount
    /// and the amount the provider last wrote (a sim change of the tank is not a mod's). Reported for the session to apply.
    /// </summary>
    private void CollectUnloadedChanges(string vesselKey, ProtoVessel vessel, IReadOnlyList<ExternalUnloadedPart> parts)
    {
        var snaps = vessel.protoPartSnapshots;
        for (var i = 0; i < parts.Count && i < snaps.Count; i++)
            foreach (var r in parts[i].Resources)
            {
                if (snaps[i].resources.Find(s => s.resourceName == r.Name) is not { } s)
                    continue;
                if (!_unloadedWritten.TryGetValue((vesselKey, parts[i].PartId, r.Name), out var written))
                    continue;
                var delta = s.amount - written;
                if (System.Math.Abs(delta) > 1e-9)
                    _unloadedChanges.Add(new ExternalUnloadedResourceChange(vesselKey, parts[i].PartId, r.Name, delta));
            }
    }

    /// <summary>Plan 2311: records the amount the provider writes into an unloaded craft's part resource (the baseline for the next change).</summary>
    private void RecordUnloadedWrite(string vesselKey, string partId, string resource, double amount) =>
        _unloadedWritten[(vesselKey, partId, resource)] = amount;

    /// <summary>Plan 2311: drops the baselines of the unloaded craft that are not in <paramref name="keep"/>.</summary>
    private void ForgetUnloadedBaselinesNotIn(HashSet<string> keep)
    {
        foreach (var gone in _unloadedWritten.Keys.Where(k => !keep.Contains(k.VesselKey)).ToList())
            _unloadedWritten.Remove(gone);
        foreach (var gone in _unloadedCrewWritten.Keys.Where(k => !keep.Contains(k)).ToList())
            _unloadedCrewWritten.Remove(gone); // plan 2324
    }
}
