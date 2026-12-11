// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>Plan 324: recording a launch so it can be reverted, and putting the launch state back.</summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>What a revert needs, kept with the flight and saved with it; null when none was recorded (an old save, or a flight not launched from a building).</summary>
    public RevertRecord? Revert => World.Revert;

    /// <summary>
    /// Records the launch that has just spawned the primary vessel: the craft as launched, the building and site, the clock, the crew choice and the roster as it stood
    /// before anyone was seated. Call right after the spawn and the crew seating.
    /// </summary>
    /// <param name="craftName">The name for the player's line.</param>
    /// <param name="craftPath">The file launched.</param>
    /// <param name="craftText">The file's contents.</param>
    /// <param name="facility">The building: <see cref="RevertRecord.VabFacility"/> or <see cref="RevertRecord.SphFacility"/>.</param>
    /// <param name="site">The site launched from.</param>
    /// <param name="crewManifestByPartIndex">The editor's crew choice, or null.</param>
    /// <param name="looseCraftTexts">Plan 1716: the editor's loose parts at the launch (<see cref="EditorLooseParts.WriteGroups"/>), or null.</param>
    public RevertRecord RecordLaunch(
        string craftName, string craftPath, string craftText, string facility, SpawnSite site, IReadOnlyDictionary<int, IReadOnlyList<string>>? crewManifestByPartIndex,
        IReadOnlyList<string>? looseCraftTexts = null)
    {
        // Whoever the launch seated was available before it; the record keeps the roster as that.
        var before = World.Roster.Clone();
        foreach (var names in PrimaryCrew.Values)
        {
            foreach (var name in names)
                before.SetStatus(name, CrewStatus.Available);
        }
        var record = new RevertRecord(craftName, craftPath, facility, site.ToString(), UniversalTime, craftText, crewManifestByPartIndex, before, looseCraftTexts);
        World.SetRevert(record);
        World.SetRevertLocked(false); // plan 2300: a new launch is a new flight, its revert options are open
        // Plan 406: what a revert puts back includes the science points and the subjects' progress as they stand at the launch.
        RealScienceLedger?.MarkLaunch();
        // Plan 421: so are the reputation and the contract progress.
        ContractsLaunchMark();
        _launchStranded = StrandedVesselsToKeep(); // plan 743
        // Plan 792: every other vessel as the launch left it (a station, a craft in orbit, debris); a revert puts exactly these back.
        _launchOthers = new List<WorldVessel>();
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (i != PrimaryVesselIndex)
                _launchOthers.Add(World.Vessels[i]);
        }
        return record;
    }

    /// <summary>
    /// Plan 1549: a revert of a flight that carries no launch record (a run started from the command line, an old save) launches the craft file again; the flown craft and what the flight
    /// made go first, as <see cref="RestoreLaunchClock"/> does for a record. Without it the flown craft stayed behind whenever it was not resting on the launch point (a crashed or flown craft:
    /// the player saw a second, wrecked vessel in the tracking station beside the fresh one).
    /// </summary>
    public void DiscardFlownCraftForRevert() => PutBackLaunchOthers();

    /// <summary>Plan 792: the vessels that existed besides the launched craft when it was launched (null for a flight resumed from a save, which has no such snapshot).</summary>
    private List<WorldVessel>? _launchOthers;

    /// <summary>
    /// Plan 792: a revert undoes the flight, not the world before it: the flown craft and what the flight made (debris) go, and every other vessel is put back as the
    /// launch left it. Without a launch snapshot (a resumed flight) the vessels that are not the controlled one and not debris stay.
    /// </summary>
    private void PutBackLaunchOthers()
    {
        var keep = new List<WorldVessel>();
        if (_launchOthers is { } snapshot)
            keep.AddRange(snapshot);
        else
        {
            for (var i = 0; i < World.Vessels.Count; i++)
            {
                if (i != PrimaryVesselIndex && !IsDebrisVessel(i))
                    keep.Add(World.Vessels[i]);
            }
        }
        while (World.Vessels.Count > 0)
            RemoveVesselCore(World.Vessels.Count - 1);
        foreach (var vessel in keep)
            World.AddVessel(vessel);
        _flight = null; // plan 806: the flown craft's state is gone with it; index 0 is a kept vessel now and must not be overwritten by it
        IsLanded = false; // the flown craft is gone; index 0 is not it any more (a launch reads this to see what stands on the pad)
    }

    /// <summary>
    /// Puts the clock back to the launch (<see cref="RevertRule.UtAfterRevert"/>). Call before the craft is spawned again, so it stands at the launch UT.
    /// </summary>
    public void RestoreLaunchClock(RevertRecord record)
    {
        Guard.ThrowIfNull(record);
        PutBackLaunchOthers();
        World.SetUniversalTime(RevertRule.UtAfterRevert(record));
        // Plan 406: the points and progress earned in the flight go with it.
        RealScienceLedger?.RestoreLaunch();
        // Plan 415: so do the funds: back to the balance right after the launch charge (a revert to launch pays nothing again).
        if (FundsActive)
            _funds!.RestoreLaunch();
        // Plan 421: and the reputation and the contracts as they stood at the launch.
        ContractsLaunchRestore();
        PutBackLaunchStranded();
    }

    /// <summary>Plan 743: the stranded vessels of the accepted rescues as they stood at the launch (null for a flight resumed from a save, which has none).</summary>
    private List<WorldVessel>? _launchStranded;

    /// <summary>
    /// Plan 743: a revert restores the world as it was at the launch, so the stranded people and craft are put back as the launch left them (what the flight did to them is undone). Without a launch
    /// snapshot the vessels the world holds stay.
    /// </summary>
    private void PutBackLaunchStranded()
    {
        if (_launchStranded is not { } snapshot || !ContractsActive)
            return;
        var live = StrandedVesselsToKeep();
        for (var i = World.Vessels.Count - 1; i >= 0; i--)
        {
            if (live.Contains(World.Vessels[i]) && (i != PrimaryVesselIndex || Frozen))
                World.RemoveVessel(i);
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        var partIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var contract in Contracts!.Active)
        {
            if (!string.IsNullOrEmpty(contract.SpawnedPerson))
                names.Add(contract.SpawnedPerson);
            // Plan 777: the stranded craft is known by the id of its part (a name may be shared); only a contract from before has just the name.
            if (contract.SpawnedPartId is { } partId)
                partIds.Add(partId);
            else if (!string.IsNullOrEmpty(contract.SpawnedPartVessel))
                names.Add(contract.SpawnedPartVessel);
        }
        foreach (var vessel in snapshot)
        {
            if (((vessel.Vessel.Name is { } name && names.Contains(name)) || partIds.Any(id => HoldsPart(vessel, id))) && !World.Vessels.Contains(vessel))
                World.AddVessel(vessel);
        }
    }

    /// <summary>
    /// After the craft is spawned again: the roster is the one from before the first launch and the seats are filled as the player chose then. A record with no roster
    /// leaves what the launch seated.
    /// </summary>
    public void RestoreLaunchCrew(RevertRecord record)
    {
        Guard.ThrowIfNull(record);
        if (record.RosterBefore is null)
            return;
        if (World.Vessels.Count == 0)
        {
            World.SetRoster(record.RosterBefore.Clone()); // plan 792: no craft stands yet (the revert has not respawned it); only the roster goes back
            return;
        }
        var parts = World.Vessels.Count > 0 ? World.Vessels[PrimaryVesselIndex].AssemblyParts : null;
        UseRosterForLaunch(record.RosterBefore.Clone(), LaunchCrew.ManifestByPartId(record.CrewManifest, parts));
    }

    /// <summary>Drops every vessel, the clock back to the launch and the record (a revert to the building: the flight is over).</summary>
    public void DiscardFlightForEditor(RevertRecord record)
    {
        Guard.ThrowIfNull(record);
        // Plan 743: the people and craft the accepted rescues strand stay out there; the flight is over, they are not.
        var strandedToKeep = StrandedVesselsToKeep();
        RestoreLaunchClock(record); // plan 792: puts back every vessel but the flown craft and its debris
        if (_launchStranded is null)
        {
            foreach (var stranded in strandedToKeep)
            {
                if (!World.Vessels.Contains(stranded))
                    World.AddVessel(stranded);
            }
        }
        // Plan 415: leaving for the building gives the launch charge back.
        if (FundsActive)
            _funds!.RefundLaunch();
        ContractsLaunchClear();
        if (record.RosterBefore is not null)
            World.SetRoster(record.RosterBefore.Clone());
        World.SetRevert(null);
        _launchStranded = null;
        _launchOthers = null;
    }
}
