// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Presentation;

/// <summary>What <see cref="FlightResume.Apply"/> found in the save.</summary>
/// <param name="VesselCount">Vessels the session holds after the resume.</param>
/// <param name="UniversalTime">The session's UT after the resume (the save's UT).</param>
/// <param name="SkippedUnknownRef">Names of saved vessels left out because their body is not in the session's catalogue.</param>
/// <param name="HoldsNoVessel">True when the session holds no vessel afterwards (a save taken in the space centre): the host re-enters the hub.</param>
public sealed record FlightResumeResult(
    int VesselCount,
    double UniversalTime,
    IReadOnlyList<string> SkippedUnknownRef,
    bool HoldsNoVessel);

/// <summary>
/// Resuming a saved flight into a freshly created session (plan 260, moved out of the Unity host's start-up with the steps
/// and their order unchanged). Exceptions from the parse propagate, so the host's error handling is unchanged.
/// </summary>
public static class FlightResume
{
    /// <summary>
    /// Replaces the session's vessels with the save's, sets the roster and the mission clock to the save's UT, and rebuilds the
    /// session state from the loaded records.
    /// </summary>
    /// <param name="session">A session created for a resume (any vessel it has is dropped).</param>
    /// <param name="persistentSaveText">The save point's flight-state text; must be non-empty.</param>
    /// <exception cref="ArgumentException">The text is null or empty.</exception>
    /// <param name="catalogue">
    /// Plan 2293: the part catalogue of the game. A save that names a part it does not hold (a pack that was uninstalled) is refused before anything changes, as the
    /// original game refuses it: <see cref="Periapsis.Sim.Craft.CraftPartsMissingException"/> names the parts. Null skips the check (a fixture with no catalogue).
    /// </param>
    /// <exception cref="Periapsis.Sim.Craft.CraftPartsMissingException">The save names a part the catalogue does not hold.</exception>
    public static FlightResumeResult Apply(DemoFreePlaySession session, string persistentSaveText, Periapsis.Data.Parts.PartCatalogue? catalogue = null)
    {
        Guard.ThrowIfNull(session);
        if (string.IsNullOrEmpty(persistentSaveText))
            throw new ArgumentException("A save text is required.", nameof(persistentSaveText));

        var loadedWorld = SimWorld.FromFlightSave(
            persistentSaveText,
            session.World.Bodies,
            session.World.BodyPositions,
            session.World.BodyVelocities);
        if (catalogue is not null)
        {
            var savedNames = loadedWorld.Vessels.SelectMany(v => v.AssemblyParts ?? Array.Empty<Periapsis.Sim.Craft.CraftAssemblyPart>()).Select(p => p.PartName);
            Periapsis.Sim.Craft.CraftMissingParts.ThrowIfMissing(Periapsis.Sim.Craft.CraftMissingParts.NamesMissing(savedNames, catalogue));
        }

        // Plan 2223: the mod host's world is made by the first part-scale probe below; the bodies must reach it first (SupplyExternalBodiesBeforeResume).
        session.SupplyExternalBodiesBeforeResume();

        // Clear the default vessels from the newly created session
        while (session.World.Vessels.Count > 0)
            session.World.RemoveVessel(session.World.Vessels.Count - 1);

        // Load all vessels from the saved world. The whole record is forwarded, so every field the save round-trips
        // reaches the player: OnRails (block 5), and since 051 the lit engines, chute states and manoeuvre plan. A
        // field-by-field copy here silently dropped whichever fields it forgot, and the save itself was correct.
        // Plan 506: the session's primary (the active vessel) is entry 0, so a vessel that cannot be flown (a planted flag, a
        // launch clamp) must never be there. A save of a career left from the hub holds only the flags, and the first entry
        // used to become the active vessel. The flyable vessels go first in their saved order, the rest after them.
        // Plan 626: and never debris (a craft with no pod or core): the craft last controlled, else the space centre.
        bool CanBePrimaryHere(Periapsis.Sim.World.WorldVessel v) => CanBePrimary(v) && !session.IsUncontrollableEntry(v) && !session.IsContractStranded(v); // plan 1511: and never the person or craft a contract strands
        var ordered = loadedWorld.Vessels.Where(v => CanBePrimaryHere(v)).Concat(loadedWorld.Vessels.Where(v => !CanBePrimaryHere(v))).ToList();
        foreach (var kept in ordered)
        {
            var vessel = kept;
            // Plan 2168: a part a DLL module rescaled (TweakScale) is drawn and given a hull at its size, as in a flight launched from the editor.
            if (catalogue is not null && vessel.AssemblyParts is { Count: > 0 } savedParts && Periapsis.Sim.Craft.CraftModuleMass.WithModelScales(savedParts, catalogue) is var sized && !ReferenceEquals(sized, savedParts))
                vessel = vessel with { AssemblyParts = sized };
            session.World.AddVessel(vessel);
        }

        // Plan 071a: the roster travels with the save.
        session.World.SetRoster(loadedWorld.Roster);

        // Plan 350: so does the agency flag (null for a save written before it: the game's own file then decides).
        if (!string.IsNullOrWhiteSpace(loadedWorld.AgencyFlag))
            session.World.AgencyFlag = loadedWorld.AgencyFlag;

        // Plan 324: so does what a revert needs (null for a save written before it).
        session.World.SetRevert(loadedWorld.Revert);
        session.World.SetRevertLocked(loadedWorld.RevertLocked); // plan 2300: and the lock that greys the revert options out

        // Plan 406: so does the science ledger (a save without one leaves the game's own).
        if (loadedWorld.ScienceArchive is { } archive && session.RealScienceLedger is { } ledger)
            ledger.LoadFrom(archive);

        // Plan 407: and the researched technologies (a save without them leaves the game's own).
        if (loadedWorld.TechState is { } tech)
            session.Tech.LoadFrom(tech, session.TechTree);

        // Plan 684: and the resource scenario with the abundance seed (a save without one gets a new game's seed when first asked).
        if (loadedWorld.ResourceScenario is { } resourceScenario)
            session.LoadResourceScenario(resourceScenario);

        // Set the mission clock to the save's UT. SetUniversalTime is the right call here precisely because it "does not
        // re-propagate vessels": the loaded vessels already carry the orbital elements they had at the save epoch, so they
        // are correct where they stand.
        //
        // AdvanceRails must NOT be used for this, even though it also moves the clock. It Kepler-propagates every rails
        // vessel by deltaTime and syncs their UTs to the new clock - so seeding the clock with (savedUt - freshUt) would
        // advance the just-loaded vessels by the entire save UT and silently restore them to the wrong positions. That
        // failure looks like a working resume, which is what makes it expensive.
        session.World.SetUniversalTime(loadedWorld.UniversalTime);

        // Lit engines and the manoeuvre plan came back on the vessel records; the session's own thruster and plan are
        // rebuilt from them (051).
        session.ApplyLoadedVesselState();
        session.RestoreActionGroupSwitches();

        return new FlightResumeResult(
            session.World.Vessels.Count,
            session.World.UniversalTime,
            loadedWorld.SkippedUnknownRef ?? Array.Empty<string>(),
            session.World.Vessels.Count == 0 || !CanBePrimaryHere(session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex]));
    }

    /// <summary>True for a vessel the player can fly: a craft or a person on EVA, never a flag or a ground fixture.</summary>
    private static bool CanBePrimary(Periapsis.Sim.World.WorldVessel vessel) =>
        vessel.Kind is Periapsis.Sim.World.VesselKind.Craft or Periapsis.Sim.World.VesselKind.Eva;
}
