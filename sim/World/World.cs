// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Data.Config;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.World;

/// <summary>
/// Multi-vessel rails scene: shared mission clock, fixed body map, dock/undock bookkeeping,
/// partial FLIGHTSTATE write-back. Not a full career save or soft-dock physics.
/// </summary>
public sealed class World
{
    private readonly List<WorldVessel> _vessels = new();
    private readonly Dictionary<int, Vec3> _bodyPositions;
    private readonly Dictionary<int, Vec3>? _bodyVelocities;
    private readonly bool _hasBodyEphemerides;

    /// <summary>Plan 1440: the <c>name</c> of the MODULE node a saved part keeps the heat state of its modules in.</summary>
    public const string PartStateModuleName = "PeriapsisHeatState";

    /// <summary>Plan 1440: the session's hook that gives the saved state of a part's heat modules (name/value pairs by part instance id), or null for none. Set by the session that owns this world.</summary>
    public Func<string, IReadOnlyList<ConfigPair>?>? PartStateWriter { get; set; }

    public World(
        IReadOnlyList<BodyRecord> bodies,
        IReadOnlyDictionary<int, Vec3> bodyPositionsInertial,
        double universalTime = 0,
        IReadOnlyDictionary<int, Vec3>? bodyVelocitiesInertial = null)
    {
        Bodies = bodies ?? throw new ArgumentNullException(nameof(bodies));
        _bodyPositions = new Dictionary<int, Vec3>(bodyPositionsInertial ?? throw new ArgumentNullException(nameof(bodyPositionsInertial)));
        for (var i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].Ephemeris is not null)
            {
                _hasBodyEphemerides = true;
                break;
            }
        }

        _bodyVelocities = bodyVelocitiesInertial is not null
            ? new Dictionary<int, Vec3>(bodyVelocitiesInertial)
            : _hasBodyEphemerides
                ? new Dictionary<int, Vec3>()
                : null;
        UniversalTime = universalTime;
        SkippedUnknownRef = Array.Empty<string>();
    }

    public IReadOnlyList<BodyRecord> Bodies { get; }
    public IReadOnlyDictionary<int, Vec3> BodyPositions => _bodyPositions;
    public IReadOnlyDictionary<int, Vec3>? BodyVelocities => _bodyVelocities;

    /// <summary>Shared mission clock. After <see cref="AdvanceRails"/>, all vessel UTs equal this.</summary>
    public double UniversalTime { get; private set; }

    public IReadOnlyList<WorldVessel> Vessels => _vessels;

    /// <summary>Vessel names skipped by <see cref="FromFlightSave"/> due to unknown ORBIT REF.</summary>
    public IReadOnlyList<string> SkippedUnknownRef { get; private set; }

    /// <summary>
    /// The agency flag url (plan 350): the game's own flag, the default for a craft and a planted flag. Saved as the file-scope <c>flag</c> pair (the key the original keeps in its <c>GAME</c> header)
    /// and read from file scope or from a <c>GAME</c> node; null when the save names none.
    /// </summary>
    public string? AgencyFlag { get; set; }

    /// <summary>The game's crew roster (plan 071a).</summary>
    public CrewRoster Roster { get; private set; } = CrewRoster.Default();

    /// <summary>What a revert needs (plan 324): the craft as launched, its building and site, the launch UT. Saved with the flight; null when none was recorded (an old save, or a flight not launched from a building).</summary>
    public Save.RevertRecord? Revert { get; private set; }

    /// <summary>
    /// The science ledger as a config node (plan 406): the balance, the subjects' progress and the launch mark, saved with the flight so a quickload or a resume puts the points back
    /// with the vessel. The session keeps it current; null when there is none (an old save, a world that never had a ledger).
    /// </summary>
    public Periapsis.Data.Config.ConfigNode? ScienceArchive { get; set; }

    /// <summary>The researched tech nodes as a config node (plan 407), saved with the flight like <see cref="ScienceArchive"/>: a quickload puts the points and the research back together. The session keeps it current.</summary>
    public Periapsis.Data.Config.ConfigNode? TechState { get; set; }

    /// <summary>
    /// The resource scenario as a config node (plan 684): <c>SCENARIO</c> <c>name = ResourceScenario</c> with <c>RESOURCE_SETTINGS/GameSeed</c>, the seed of the ore abundance field. Kept whole, so every
    /// other key of a save from the original round-trips. Null until a game has one (the session makes it for a new game); read from file scope or from a <c>GAME</c> node.
    /// </summary>
    public Periapsis.Data.Config.ConfigNode? ResourceScenario { get; set; }

    /// <summary>Sets or clears the revert record (plan 324).</summary>
    public void SetRevert(Save.RevertRecord? revert) => Revert = revert;

    /// <summary>
    /// Plan 2300: the flight has switched to another vessel or gone on EVA, so every revert option is greyed out for the rest of the flight (the original's rule, owner
    /// observation 2026-12-11). Saved with the flight, so a quicksave made after the switch loads with the options still greyed; a new launch clears it.
    /// </summary>
    public bool RevertLocked { get; private set; }

    /// <summary>Plan 2300: sets or clears <see cref="RevertLocked"/>.</summary>
    public void SetRevertLocked(bool locked) => RevertLocked = locked;

    /// <summary>The last crew members lost in an impact (plan 071a).</summary>
    public IReadOnlyList<string> LastLostCrew { get; private set; } = Array.Empty<string>();

    public void AddVessel(
        RailsVessel vessel,
        ResourceInventory? inventory = null,
        IReadOnlyList<string>? partNames = null,
        string? sit = null,
        IReadOnlyList<CraftAssemblyPart>? assemblyParts = null,
        Quat? attitude = null,
        bool onRails = true)
    {
        Guard.ThrowIfNull(vessel);
        AddStamped(new WorldVessel(vessel, inventory, partNames, sit, assemblyParts, attitude, onRails));
    }

    /// <summary>
    /// Add a whole vessel record, every field included (051: resuming a save must not drop lit
    /// engines, chute state or the manoeuvre plan the way a field-by-field copy does).
    /// </summary>
    public void AddVessel(WorldVessel entry)
    {
        Guard.ThrowIfNull(entry.Vessel);
        AddStamped(entry);
    }

    /// <summary>Plan 777: a vessel's own id (the save's pid), made when the vessel comes to exist; never derived from its name.</summary>
    public static string NewPid() => Guid.NewGuid().ToString("N");

    private void AddStamped(WorldVessel entry) => _vessels.Add(entry.Pid is { Length: > 0 } ? entry : entry with { Pid = NewPid() });

    /// <summary>Replace the rails vessel at <paramref name="index"/> (inventory / metadata retained).</summary>
    public void ReplaceVessel(int index, RailsVessel vessel)
    {
        Guard.ThrowIfNull(vessel);
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { Vessel = vessel };
    }

    /// <summary>
    /// Give the vessel at <paramref name="index"/> another name (plan 097). Orbit, inventory and metadata are
    /// retained.
    /// </summary>
    public void RenameVessel(int index, string? name)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var v = _vessels[index].Vessel;
        ReplaceVessel(index, new RailsVessel(v.DominantBodyId, v.Elements, v.UniversalTime, name));
    }

    /// <summary>Replace the inventory at <paramref name="index"/> (vessel / metadata retained).</summary>
    public void ReplaceInventory(int index, ResourceInventory inventory)
    {
        Guard.ThrowIfNull(inventory);
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { Inventory = inventory };
    }

    /// <summary>
    /// Replace the assembly part list at <paramref name="index"/> (plan 232: refreshed part masses). Position,
    /// inventory and metadata are retained; moving the vessel to keep its centre of mass in place is the caller's job.
    /// </summary>
    public void ReplaceAssemblyParts(int index, IReadOnlyList<CraftAssemblyPart> parts)
    {
        Guard.ThrowIfNull(parts);
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { AssemblyParts = parts };
    }

    /// <summary>
    /// Plan 1460: a part joined or left vessel <paramref name="index"/> by hand (EVA construction). <paramref name="fresh"/> is the new part list; the dry mass changes by
    /// <paramref name="dryMassDeltaKg"/>; a part that left (<paramref name="removedPartId"/>) takes its tanks and every per-part record with it; a part that came
    /// (<paramref name="addedPartName"/>) brings <paramref name="addedTanks"/>. The rails origin moves with the centre of mass so the craft does not slide. Returns the centre-of-mass shift
    /// in the assembly frame (zero when nothing moved), for the caller to shift a held ground point by.
    /// </summary>
    public Vec3 ReplaceParts(int index, IReadOnlyList<CraftAssemblyPart> fresh, double dryMassDeltaKg, string? removedPartId = null, string? addedPartName = null,
        IReadOnlyList<ResourceTank>? addedTanks = null)
    {
        Guard.ThrowIfNull(fresh);
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var e = _vessels[index];
        var old = e.AssemblyParts;
        var inventory = e.Inventory;
        if (inventory is not null)
        {
            var tanks = new List<ResourceTank>(inventory.Tanks.Count);
            foreach (var t in inventory.Tanks)
                if (removedPartId is null || !string.Equals(t.OwnerPartInstanceId, removedPartId, StringComparison.Ordinal))
                    tanks.Add(t);
            if (addedTanks is not null)
                tanks.AddRange(addedTanks);
            inventory = new ResourceInventory(System.Math.Max(inventory.DryMassKg + dryMassDeltaKg, 1e-6), tanks, inventory.CurrentStage);
        }
        List<string>? names = null;
        if (e.PartNames is { } oldNames)
        {
            names = new List<string>(oldNames);
            if (removedPartId is not null && old is not null)
            {
                var removedName = old.FirstOrDefault(p => string.Equals(p.PartInstanceId, removedPartId, StringComparison.Ordinal)).PartName;
                if (removedName is not null)
                    names.Remove(removedName);
            }
            if (addedPartName is not null)
                names.Add(addedPartName);
        }
        var delta = old is { Count: > 0 } ? CraftAssembly.ComputeCom(fresh) - CraftAssembly.ComputeCom(old) : Vec3.Zero;
        var rails = old is { Count: > 0 } ? ShiftRailsToCombinedCom(e.Vessel, old, fresh, e.Attitude ?? Quat.Identity, FindMu(e.Vessel.DominantBodyId), delta) : e.Vessel;
        var next = e with { Vessel = rails, Inventory = inventory, PartNames = names, AssemblyParts = fresh };
        if (removedPartId is not null)
        {
            next = next with
            {
                ActivatedPartIds = e.ActivatedPartIds is { } act ? new HashSet<string>(act.Where(id => !string.Equals(id, removedPartId, StringComparison.Ordinal)), StringComparer.Ordinal) : null,
                ParachuteStates = KeepForParts(e.ParachuteStates, fresh),
                PartTemperatures = KeepForParts(e.PartTemperatures, fresh),
                PartSkinTemperatures = KeepForParts(e.PartSkinTemperatures, fresh),
                ThrustLimits = KeepForParts(e.ThrustLimits, fresh),
                DeployStates = KeepForParts(e.DeployStates, fresh),
                EngineModes = KeepForParts(e.EngineModes, fresh),
                EngineAutoSwitch = KeepForParts(e.EngineAutoSwitch, fresh),
                LightStates = KeepForParts(e.LightStates, fresh),
                PanelAngles = KeepForParts(e.PanelAngles, fresh),
                ConverterStates = KeepForConverterParts(e.ConverterStates, fresh),
                HibernationStates = KeepForParts(e.HibernationStates, fresh),
                HibernateOnWarp = KeepForParts(e.HibernateOnWarp, fresh),
                ScienceStates = KeepForParts(e.ScienceStates, fresh),
                ExternalModuleStates = KeepForParts(e.ExternalModuleStates, fresh),
                SelectedVariants = KeepForParts(e.SelectedVariants, fresh),
                WheelSteerEnabled = KeepForParts(e.WheelSteerEnabled, fresh),
                WheelSteerInvert = KeepForParts(e.WheelSteerInvert, fresh),
                WheelSteerAutoAdjust = KeepForParts(e.WheelSteerAutoAdjust, fresh),
                GrappleFreePivot = KeepForParts(e.GrappleFreePivot, fresh),
                ActionAssignmentsByPart = KeepForParts(e.ActionAssignmentsByPart, fresh),
                BrokenParts = KeepForParts(e.BrokenParts, fresh),
                ServoStates = KeepForParts(e.ServoStates, fresh),
                InventoryStates = KeepForParts(e.InventoryStates, fresh),
                CoreEnergies = KeepForParts(e.CoreEnergies, fresh),
                DockedNames = KeepForParts(e.DockedNames, fresh),
                Crew = KeepForParts(e.Crew, fresh),
                ControlPartId = KeepControlPart(e.ControlPartId, fresh),
            };
        }
        _vessels[index] = next;
        return delta;
    }

    /// <summary>Replace the whole record at <paramref name="index"/> (plan 697: a released asteroid piece becomes an asteroid vessel again; a failed grab puts the asteroid's own record back).</summary>
    public void ReplaceEntry(int index, WorldVessel entry)
    {
        Guard.ThrowIfNull(entry.Vessel);
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = entry.Pid is { Length: > 0 } ? entry : entry with { Pid = NewPid() };
    }

    /// <summary>Set the kind of the vessel at <paramref name="index"/> (plan 078: released clamps become fixtures).</summary>
    public void SetKind(int index, VesselKind kind)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { Kind = kind };
    }

    /// <summary>Store the live body-frame attitude on a vessel (used at dock merge).</summary>
    public void SetAttitude(int index, Quat attitude)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { Attitude = attitude };
    }

    /// <summary>
    /// Plan 608: store a non-primary vessel's attitude and its turning rate (rad/s, body frame; null or zero is not turning), which the
    /// debris physics, the rails step and the save carry.
    /// </summary>
    public void SetAttitudeState(int index, Quat attitude, Vec3? angularVelocity)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { Attitude = attitude, AngularVelocity = angularVelocity };
    }

    /// <summary>
    /// Set the activated part ids on a vessel (plan 046 Phase A).
    /// These are the engine parts that have been fired and produce thrust.
    /// </summary>
    public void SetActivatedPartIds(int index, HashSet<string>? activatedPartIds)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { ActivatedPartIds = activatedPartIds };
    }

    /// <summary>Set the parachute states on a vessel (plan 051 Block 3).</summary>
    public void SetParachuteStates(int index, IReadOnlyDictionary<string, Craft.ParachuteState>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { ParachuteStates = states };
    }

    /// <summary>Plan 1380: make a part the vessel's control reference ("Control from here"). Null goes back to the first command part.</summary>
    public void SetControlPart(int index, string? partInstanceId)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { ControlPartId = KeepControlPart(partInstanceId, entry.AssemblyParts) };
    }

    /// <summary>Set per-engine thrust limits on a vessel (plan 072b). Null clears all limits.</summary>
    public void SetThrustLimits(int index, IReadOnlyDictionary<string, double>? limits)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { ThrustLimits = limits };
    }

    /// <summary>
    /// Set which multi-mode engines run their secondary mode (plan 092): part instance id to true, sparse
    /// (only secondary entries). Null clears all, returning every engine to its primary mode.
    /// </summary>
    public void SetEngineModes(int index, IReadOnlyDictionary<string, bool>? modes)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { EngineModes = modes };
    }

    /// <summary>Set explicit per-part auto-switch choices (plan 092). Null clears them (parts use their default).</summary>
    public void SetEngineAutoSwitch(int index, IReadOnlyDictionary<string, bool>? autoSwitch)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { EngineAutoSwitch = autoSwitch };
    }

    /// <summary>
    /// Set which lights are on (plan 121): part instance id to true, sparse (a light that is off has no entry).
    /// Null clears them all (every light off).
    /// </summary>
    public void SetLightStates(int index, IReadOnlyDictionary<string, bool>? lights)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { LightStates = lights };
    }

    /// <summary>
    /// Set which resource converters (fuel cells) are running (plan 195): part instance id to true, sparse (a
    /// converter that is off has no entry). Null clears them all.
    /// </summary>
    public void SetConverterStates(int index, IReadOnlyDictionary<string, bool>? converters)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { ConverterStates = converters };
    }

    /// <summary>Plan 430: set which landing legs, wheels and panels are broken (part instance id to true, sparse). Null clears them.</summary>
    public void SetBrokenParts(int index, IReadOnlyDictionary<string, bool>? broken)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { BrokenParts = broken };
    }

    /// <summary>Plan 432: set the servo states of a vessel (part instance id to the player's settings and the joint's coordinate, sparse). Null clears them.</summary>
    public void SetServoStates(int index, IReadOnlyDictionary<string, Robotics.ServoState>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { ServoStates = states };
    }

    /// <summary>Set which command parts are hibernating (plan 197): part instance id to true, sparse. Null clears them.</summary>
    public void SetHibernationStates(int index, IReadOnlyDictionary<string, bool>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { HibernationStates = states };
    }

    /// <summary>
    /// Set what science keeps in each part (plan 405): part instance id to the text of a <c>PartScienceState</c> (<c>ScienceStateCodec</c>), sparse. Null clears them.
    /// </summary>
    public void SetScienceStates(int index, IReadOnlyDictionary<string, string>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { ScienceStates = states };
    }

    /// <summary>Plan 1611: set each part's saved external module nodes (part instance id to text), sparse. Null clears them.</summary>
    public void SetExternalModuleStates(int index, IReadOnlyDictionary<string, string>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { ExternalModuleStates = states };
    }

    /// <summary>
    /// Set what each part's inventory holds (plan 446): part instance id to the text of its <c>ModuleInventoryPart</c> node (<c>InventoryStateCodec</c>), sparse.
    /// Null clears them. Text, so splits, docks and saves treat it like any per-part map.
    /// </summary>
    public void SetInventoryStates(int index, IReadOnlyDictionary<string, string>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { InventoryStates = states };
    }

    /// <summary>Set the variant each variant part was built in (plan 209): part instance id to variant name, sparse. Null clears them.</summary>
    public void SetSelectedVariants(int index, IReadOnlyDictionary<string, string>? variants)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { SelectedVariants = variants };
    }

    /// <summary>
    /// Set each wheel's steering fields (plan 228): part instance id to the value, sparse (a wheel at its default is absent).
    /// Null clears a map.
    /// </summary>
    public void SetWheelSteering(
        int index, IReadOnlyDictionary<string, bool>? enabled, IReadOnlyDictionary<string, bool>? invert, IReadOnlyDictionary<string, bool>? autoAdjust)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { WheelSteerEnabled = enabled, WheelSteerInvert = invert, WheelSteerAutoAdjust = autoAdjust };
    }

    /// <summary>Set each grabbing unit's Free Pivot choice (plan 606): part instance id to the value, sparse (only a pivot set free is present). Null clears it.</summary>
    public void SetGrappleFreePivot(int index, IReadOnlyDictionary<string, bool>? freePivot)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { GrappleFreePivot = freePivot is { Count: > 0 } ? freePivot : null };
    }

    /// <summary>
    /// Set or clear one docked-name record (plan 606): the surface marker of a grabbing unit that holds the ground is kept here beside
    /// the names the docked ports arrived with, so a split keeps it with the part it belongs to. A null <paramref name="name"/> removes it.
    /// </summary>
    public void SetDockedName(int index, string partInstanceId, string? name)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var map = _vessels[index].DockedNames is { } d
            ? new Dictionary<string, string>(d, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        if (name is null)
            map.Remove(partInstanceId);
        else
            map[partInstanceId] = name;
        _vessels[index] = _vessels[index] with { DockedNames = map.Count > 0 ? map : null };
    }

    /// <summary>Set the ladder a person outside is holding (plan 214), or null when they let go.</summary>
    /// <summary>Plan 688: replace the asteroid a <see cref="VesselKind.SpaceObject"/> vessel is (its discovery state changed). Nothing else of the entry changes.</summary>
    public void SetSpaceObject(int index, Periapsis.Sim.SpaceObjects.AsteroidState state)
    {
        Guard.ThrowIfNull(state);
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { SpaceObject = state };
    }

    public void SetEvaHold(int index, Physics.EvaLadderHold? hold)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { EvaHold = hold };
    }

    /// <summary>Set each part's action-group assignments (plan 375): part id to the overrides over the defaults, sparse. Null clears them.</summary>
    public void SetActionAssignments(int index, IReadOnlyDictionary<string, Craft.ActionAssignments>? assignments)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { ActionAssignmentsByPart = assignments is { Count: > 0 } ? assignments : null };
    }

    /// <summary>Set the target a vessel keeps (Plan 416): <c>body:5</c> or <c>vessel:Name#0</c> (see <c>DemoFreePlaySession.TargetKey</c>), null for none.</summary>
    public void SetTarget(int index, string? key)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { Target = string.IsNullOrEmpty(key) ? null : key };
    }

    /// <summary>Set a vessel's action-group states (plan 375). Null means every group off.</summary>
    public void SetActionGroups(int index, Craft.ActionGroupStates? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { ActionGroups = states is { IsEmpty: true } ? null : states };
    }

    /// <summary>Set which command parts hibernate by themselves while time is warped (plan 197): part id to true, sparse.</summary>
    public void SetHibernateOnWarp(int index, IReadOnlyDictionary<string, bool>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { HibernateOnWarp = states };
    }

    /// <summary>Set the saved sun-tracking angles (radians) of a vessel's tracking panels (plan 121). Null clears them.</summary>
    public void SetPanelAngles(int index, IReadOnlyDictionary<string, double>? angles)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { PanelAngles = angles };
    }

    /// <summary>Plan 687: set the saved core thermal energy (kJ) of a vessel's drills, ore processors and RTGs, part instance id to energy. Null clears them.</summary>
    public void SetCoreEnergies(int index, IReadOnlyDictionary<string, double>? energies)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { CoreEnergies = energies };
    }

    /// <summary>Set per-part deploy states on a vessel (plan 072c). Null clears all states.</summary>
    public void SetDeployStates(int index, IReadOnlyDictionary<string, Craft.DeployState>? states)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { DeployStates = states };
    }

    /// <summary>Set the last EC catch-up UT for a vessel (plan 076 Block E). Null clears it.</summary>
    public void SetLastEcAdvanceUt(int index, double? lastEcAdvanceUt)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { LastEcAdvanceUt = lastEcAdvanceUt };
    }

    /// <summary>
    /// Record which launch site a vessel was launched from (<c>"Pad"</c> or <c>"Runway"</c>), so a
    /// loaded save still reverts and returns to the right building. Null clears it.
    /// </summary>
    public void SetLaunchSite(int index, string? launchSite)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { LaunchSite = launchSite };
    }

    /// <summary>Set the part temperatures on a vessel (plan 070 Block 4).</summary>
    public void SetPartTemperatures(int index, IReadOnlyDictionary<string, double>? temperatures)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { PartTemperatures = temperatures };
    }

    /// <summary>Set the part skin temperatures on a vessel (plan 579; saved as each PART's <c>tempExt</c>). Null or empty clears them.</summary>
    public void SetPartSkinTemperatures(int index, IReadOnlyDictionary<string, double>? skinTemperatures)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { PartSkinTemperatures = skinTemperatures is { Count: > 0 } ? skinTemperatures : null };
    }

    /// <summary>Replace the crew roster (plan 071a).</summary>
    public void SetRoster(CrewRoster roster)
    {
        Guard.ThrowIfNull(roster);
        Roster = roster;
    }

    /// <summary>
    /// Plan 344: what happens to a person whose vessel is gone or destroyed. True (sandbox, the default): they are in the roster again at once. False (career, science): they go
    /// missing and return after the respawn timer (<see cref="CrewRespawnDelaySeconds"/>). Set from the game's mode (<see cref="Save.GameModeRules"/>).
    /// </summary>
    public bool CrewReturnsAtOnce { get; set; } = true;

    /// <summary>Plan 402: seconds a missing person is away (the game's respawn timer, <see cref="Career.GameDifficulty.RespawnTimerSeconds"/>).</summary>
    public double CrewRespawnDelaySeconds { get; set; } = CrewRoster.RespawnDelaySeconds;

    /// <summary>Plan 402: false when the game's difficulty keeps missing people missing for good (<see cref="Career.GameDifficulty.MissingCrewsRespawn"/>).</summary>
    public bool MissingCrewsRespawn { get; set; } = true;

    /// <summary>Applies <see cref="CrewReturnsAtOnce"/> (and the respawn timer) to one person; false when no such member.</summary>
    private bool LoseCrewMember(string name) => CrewReturnsAtOnce
        ? Roster.SetStatus(name, CrewStatus.Available)
        : MarkMissing(name);

    /// <summary>Plan 402: a person goes missing: back after the respawn timer, or never when the difficulty says so. False when no such member.</summary>
    public bool MarkMissing(string name) => MissingCrewsRespawn
        ? Roster.SetMissing(name, UniversalTime + CrewRespawnDelaySeconds)
        : Roster.SetMissingIndefinitely(name);

    /// <summary>Plan 402: the universal time a person who goes missing now returns, or null when they never do.</summary>
    public double? MissingReturnUt => MissingCrewsRespawn ? UniversalTime + CrewRespawnDelaySeconds : null;

    /// <summary>Plan 344: gives the craft at <paramref name="index"/> another type name (Ship, Probe, ...); everything else is retained.</summary>
    public void SetVesselType(int index, string? typeName)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { TypeName = typeName };
    }

    /// <summary>Plan 627: sets (or clears, with null) the plaque text of a planted flag.</summary>
    public void SetPlaqueText(int index, string? text)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _vessels[index] = _vessels[index] with { PlaqueText = string.IsNullOrWhiteSpace(text) ? null : text!.Trim() };
    }

    /// <summary>Set crew occupants on a vessel (plan 071a).</summary>
    public void SetCrew(int vesselIndex, IReadOnlyDictionary<string, IReadOnlyList<string>>? crew)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(vesselIndex));
        var entry = _vessels[vesselIndex];
        _vessels[vesselIndex] = entry with { Crew = crew };
    }

    /// <summary>
    /// Mark all crew aboard a vessel as Lost and clear its Crew field (plan 071a).
    /// Returns the names of crew lost, in order of loss, or empty if none were aboard.
    /// </summary>
    public IReadOnlyList<string> LoseAllCrew(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(vesselIndex));

        var vessel = _vessels[vesselIndex];
        var lost = new List<string>();

        if (vessel.Crew is not { Count: > 0 })
        {
            LastLostCrew = lost;
            return lost;
        }

        foreach (var crewList in vessel.Crew.Values)
        {
            foreach (var name in crewList)
            {
                if (LoseCrewMember(name))
                    lost.Add(name);
            }
        }

        _vessels[vesselIndex] = vessel with { Crew = null };
        LastLostCrew = lost;
        return lost;
    }

    /// <summary>
    /// Plan 2311 (slice B): one person a mod removed from a loaded craft (killed, missing, or gone from every seat): they leave the craft's crew and the loss
    /// is recorded by the same rule as <see cref="LoseAllCrew"/> (<see cref="MissingCrewsRespawn"/>, the respawn delay). False when the person is not aboard.
    /// </summary>
    public bool LoseCrewAboard(int vesselIndex, string name)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(vesselIndex));
        var vessel = _vessels[vesselIndex];
        if (vessel.Crew is not { Count: > 0 } crew || !crew.Values.Any(list => list.Contains(name)))
        {
            LastLostCrew = Array.Empty<string>();
            return false;
        }
        var kept = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (partId, names) in crew)
        {
            var rest = names.Where(n => !string.Equals(n, name, StringComparison.Ordinal)).ToList();
            if (rest.Count > 0)
                kept[partId] = rest;
        }
        _vessels[vesselIndex] = vessel with { Crew = kept.Count > 0 ? kept : null };
        LoseCrewMember(name);
        LastLostCrew = new[] { name };
        return true;
    }

    /// <summary>Set the manoeuvre plan on a vessel (plan 051 Block 3).</summary>
    public void SetManoeuvreNodes(int index, IReadOnlyList<Vessel.ManoeuvreNode>? nodes, int selectedIndex)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { ManoeuvreNodes = nodes, ManoeuvreSelectedIndex = selectedIndex };
    }

    /// <summary>
    /// Set whether the vessel is on rails or in physics (051). The session flies the primary vessel
    /// in physics without touching this flag, so a save wrote the spawn mode until it was synced.
    /// </summary>
    public void SetOnRails(int index, bool onRails)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { OnRails = onRails };
    }

    /// <summary>Set the commanded throttle carried into a save (051).</summary>
    public void SetThrottle(int index, double? throttle)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels[index] = entry with { Throttle = throttle };
    }

    /// <summary>
    /// Set shared mission clock (e.g. after multi-burn rails execute that advances vessel UT).
    /// Does not re-propagate vessels. Plan 366: the bodies do move to where they are at that time (a world made at UT 0 and set to a saved UT would otherwise keep
    /// the sun where it stood at UT 0, so a game saved by day loaded at night).
    /// </summary>
    public void SetUniversalTime(double universalTime)
    {
        if (universalTime < 0)
            throw new ArgumentOutOfRangeException(nameof(universalTime), "UT must be ≥ 0.");
        UniversalTime = universalTime;
        if (_hasBodyEphemerides)
            UpdateBodyPositions(universalTime);
    }

    /// <summary>
    /// Advance every rails vessel to <c>UniversalTime + deltaTime</c> (shared clock).
    /// When bodies have ephemerides, their positions (and velocities) are recomputed from
    /// Keplerian propagation each tick. Each vessel UT is set to the shared UT.
    /// </summary>
    public void AdvanceRails(double deltaTime, double maxStep) =>
        AdvanceRailsCore(deltaTime, maxStep, skip: null);

    /// <summary>
    /// Same as <see cref="AdvanceRails"/> but leaves vessel <paramref name="skipVesselIndex"/>
    /// unchanged (caller is integrating that vessel in physics). Still advances the shared clock
    /// and body ephemerides.
    /// </summary>
    public void AdvanceRailsExcept(int skipVesselIndex, double deltaTime, double maxStep)
    {
        if (skipVesselIndex < 0 || skipVesselIndex >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(skipVesselIndex));
        AdvanceRailsCore(deltaTime, maxStep, new HashSet<int> { skipVesselIndex });
    }

    /// <summary>
    /// Advance rails for every vessel whose index is not in <paramref name="skip"/>.
    /// Unpacked physics vessels belong in <paramref name="skip"/> so they are not Kepler-stepped
    /// on top of the integrator.
    /// </summary>
    public void AdvanceRailsSkipping(HashSet<int> skip, double deltaTime, double maxStep)
    {
        Guard.ThrowIfNull(skip);
        AdvanceRailsCore(deltaTime, maxStep, skip);
    }

    private void AdvanceRailsCore(double deltaTime, double maxStep, HashSet<int>? skip, bool searched = false)
    {
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (maxStep <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxStep));
        if (deltaTime == 0)
            return;

        var targetUt = UniversalTime + deltaTime;

        // Plan 1558: a long jump (rails warp) steps every vessel with the bodies where they are at its end, so a short crossing of a small moon's sphere of influence fell between two steps and the
        // craft flew through it unnoticed. The jump is cut at the first crossing any vessel makes (found analytically, as the map's predicted path does), the clock stops there, and the rest follows.
        if (!searched && deltaTime > maxStep && _hasBodyEphemerides)
        {
            var lapSoi = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
            var cut = EarliestSoiEntry(targetUt, skip);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rails.soi-search", ref lapSoi);
            if (cut < targetUt - 0.5 && cut > UniversalTime + 0.5)
            {
                AdvanceRailsCore(cut - UniversalTime, maxStep, skip, searched: true);
                AdvanceRailsCore(targetUt - UniversalTime, maxStep, skip);
                return;
            }
        }

        if (_hasBodyEphemerides)
            UpdateBodyPositions(targetUt);

        for (var i = 0; i < _vessels.Count; i++)
        {
            if (skip is not null && skip.Contains(i))
                continue;

            var entry = _vessels[i];
            // Plan 078: a released launch clamp is a fixture. It stays at its body-fixed pose (carried
            // round by the body's rotation) and is never propagated on its orbit.
            if (entry.Kind == VesselKind.GroundFixture)
            {
                if (entry.LandedBodyFixed is Vec3 fixedPoint && TryLandedRails(entry.Vessel, fixedPoint, targetUt) is { } pinned)
                    _vessels[i] = entry with { Vessel = pinned };
                continue;
            }
            // Plan 688: an asteroid's elements are fixed (docs/41 §3.1: 29 of 29 repeat sightings are byte-identical), so only its clock moves: no stepping, however far the warp jumps.
            if (entry.Kind == VesselKind.SpaceObject)
            {
                if (entry.Vessel.UniversalTime < targetUt)
                    _vessels[i] = entry with { Vessel = new RailsVessel(entry.Vessel.DominantBodyId, entry.Vessel.Elements, targetUt, entry.Vessel.Name) };
                continue;
            }
            // Physics-integrated vessels can sit ahead of the shared world clock.
            // Propagate throws if timeEnd < vessel UT; skip rather than abort the step
            // (which left the Unity host without a CaptureFrame and a blank planet).
            if (entry.Vessel.UniversalTime > targetUt)
                continue;
            if (entry.LandedBodyFixed is Vec3 landed && TryLandedRails(entry.Vessel, landed, targetUt) is { } held)
            {
                _vessels[i] = entry with { Vessel = held };
                continue;
            }
            var advanced = RailsPropagator.Propagate(
                entry.Vessel,
                Bodies,
                BodyPositions,
                timeEnd: targetUt,
                maxStep,
                BodyVelocities);
            _vessels[i] = entry with { Vessel = advanced };
        }

        UniversalTime = targetUt;
    }

    /// <summary>Plan 1578: the margin on an apoapsis in the checks that skip a sphere search (5 %, so a float-level difference between the elements and a path never decides one).</summary>
    private const double ReachMargin = 1.05;

    /// <summary>
    /// Plan 1578: true when a conic about <paramref name="body"/> that goes no farther out than <paramref name="apoapsis"/> cannot touch the sphere of any of its children: each child (a body
    /// whose parent it is, with a sphere) keeps to an elliptic ephemeris whose lowest distance from the body, less its sphere's radius, is beyond the apoapsis with the margin. A child with
    /// no ephemeris, or a path that is not an ellipse, answers false (the search runs).
    /// </summary>
    private bool CannotReachChildSpheres(BodyRecord body, double apoapsis)
    {
        foreach (var child in Bodies)
        {
            if (child.ParentId != body.Id || !(child.SphereOfInfluenceRadius > 0.0))
                continue;
            if (child.Ephemeris is not { } eph || !(eph.Elements.Eccentricity >= 0.0 && eph.Elements.Eccentricity < 1.0 && eph.Elements.SemiMajorAxis > 0.0))
                return false;
            var lowest = eph.Elements.SemiMajorAxis * (1.0 - eph.Elements.Eccentricity) - child.SphereOfInfluenceRadius;
            if (apoapsis * ReachMargin >= lowest)
                return false;
        }
        return true;
    }

    /// <summary>Plan 1558: the earliest time before <paramref name="targetUt"/> at which a rails vessel enters a sphere of influence it would otherwise step over; infinity when none does.</summary>
    private double EarliestSoiEntry(double targetUt, HashSet<int>? skip)
    {
        var earliest = double.PositiveInfinity;
        for (var i = 0; i < _vessels.Count; i++)
        {
            var entry = _vessels[i];
            if ((skip is not null && skip.Contains(i)) || entry.Kind is VesselKind.GroundFixture or VesselKind.SpaceObject
                || entry.LandedBodyFixed is not null || entry.Vessel.UniversalTime > targetUt)
                continue;
            BodyRecord? current = null;
            foreach (var b in Bodies)
            {
                if (b.Id == entry.Vessel.DominantBodyId)
                    current = b;
            }
            if (current is not { } body || body.Mu <= 0)
                continue;
            // Plan 1578: the searches are exact but not cheap (about 0.05 ms a craft, in every frame of a rails warp). A craft whose conic stays inside the nearest child sphere's
            // reach (its apoapsis, with a margin, short of the child's lowest distance from this body less its sphere) cannot enter one, and one whose apoapsis is inside this body's own
            // sphere cannot leave it: both follow from the elements alone, so the search is skipped, not approximated.
            var elements = entry.Vessel.Elements;
            var ellipse = elements.Eccentricity >= 0.0 && elements.Eccentricity < 1.0 && elements.SemiMajorAxis > 0.0;
            var apoapsis = ellipse ? elements.SemiMajorAxis * (1.0 + elements.Eccentricity) : double.PositiveInfinity;
            var cannotEnter = ellipse && CannotReachChildSpheres(body, apoapsis);
            var cannotLeave = ellipse && apoapsis * ReachMargin < body.SphereOfInfluenceRadius;
            try
            {
                if (!cannotEnter
                    && Orbit.ForwardOrbitPath.TryFindSoiEntry(Bodies, body, entry.Vessel.Elements, entry.Vessel.UniversalTime, targetUt, BodyPositions, BodyVelocities, out _, out var at)
                    && at < earliest)
                    earliest = at;
                // Plan 1569: a craft inside a moon's sphere that leaves it inside the same jump is cut at the exit too (the sphere trace of plan 1562, bodies at their places then), or it is
                // re-elementised about the parent with the moon where it is at the jump's end.
                if (body.ParentId is not null && !(cannotLeave && cannotEnter)
                    && Vessel.PatchedPropagation.TryNextChange(Bodies, body, entry.Vessel.Elements, entry.Vessel.UniversalTime, targetUt, BodyPositions, BodyVelocities,
                        new Dictionary<int, Vec3>(), new Dictionary<int, Vec3>(), out var exitAt, out _)
                    && exitAt < earliest)
                    earliest = exitAt;
            }
            catch (ArgumentException)
            {
            }
        }
        return earliest;
    }

    /// <summary>
    /// Rails record for a vessel resting on its body at <paramref name="bodyFixed"/>: the inertial
    /// state of that body-fixed point at <paramref name="universalTime"/>, carried round by the
    /// body's rotation. Null only when the body has no gravity or is unknown (plan 165).
    /// </summary>
    private RailsVessel? TryLandedRails(RailsVessel vessel, Vec3 bodyFixed, double universalTime)
    {
        BodyRecord? body = null;
        foreach (var b in Bodies)
        {
            if (b.Id == vessel.DominantBodyId)
            {
                body = b;
                break;
            }
        }
        if (body is not { } rec || rec.Mu <= 0)
            return null;
        var position = Frames.BodyFixedFrame.ToInertial(bodyFixed, rec.RotationAngleAt(universalTime));
        var velocity = Frames.BodyFixedFrame.SurfaceVelocity(position, rec.RotationPeriod);
        // Plan 165: a held vessel always gets a valid record, or AdvanceRailsCore would Kepler-propagate the stale
        // one and the "held" craft would fly off at the body's orbital speed. When the true surface state has no
        // angular momentum (a body that does not turn, plan 078) or is a degenerate ellipse (e within 1e-10 of 1:
        // a slowly turning body, plan 161), add a small eastward floor velocity so the elements are valid. The
        // record is bookkeeping only: the hold re-pins it at the body-fixed point every rails step.
        var east = Vec3.Cross(Vec3.UnitZ, position);
        if (east.SqrMagnitude < 1e-12)
            east = Vec3.Cross(Vec3.UnitX, position);
        east = east.Normalized;
        for (var floor = 0.0; floor <= 1.0; floor = floor == 0.0 ? 0.05 : floor * 2)
        {
            var v = floor == 0.0 ? velocity : velocity + east * floor;
            if (Vec3.Cross(position, v).Magnitude < 1e-9)
                continue;
            try
            {
                var el = TwoBody.ElementsFromState(rec.Mu, new StateVector(position, v),
                    epoch: universalTime, bodyRefId: vessel.DominantBodyId);
                return new RailsVessel(vessel.DominantBodyId, el, universalTime, vessel.Name);
            }
            catch (ArgumentException)
            {
                // too degenerate: try a larger floor
            }
        }
        return null;
    }

    /// <summary>
    /// Hold vessel <paramref name="index"/> at a body-fixed point on its body's surface, or release
    /// it (null) back to Kepler propagation. Used for pieces left on the ground by an impact, which
    /// nothing else holds up (known-bugs, plan 062).
    /// </summary>
    public void SetLandedBodyFixed(int index, Vec3? bodyFixed)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        var updated = entry with { LandedBodyFixed = bodyFixed, Sit = bodyFixed is null ? entry.Sit : "LANDED" };
        if (bodyFixed is Vec3 bf && TryLandedRails(entry.Vessel, bf, entry.Vessel.UniversalTime) is { } held)
            updated = updated with { Vessel = held };
        _vessels[index] = updated;
    }

    /// <summary>
    /// Plan 160: mark (or unmark) vessel <paramref name="index"/> as sitting on the ground in the save
    /// (<c>sit = LANDED</c>) without holding it in World's rails step. The session owns a landed primary's
    /// physics; this only makes its record say where it rests. Null clears a LANDED mark.
    /// </summary>
    public void SetLandedMark(int index, bool landed)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        if (landed)
            _vessels[index] = entry with { Sit = "LANDED" };
        else if (string.Equals(entry.Sit, "LANDED", StringComparison.Ordinal))
            _vessels[index] = entry with { Sit = null };
    }

    private void UpdateBodyPositions(double universalTime)
    {
        var (positions, velocities) = BodyPropagator.ComputeAll(Bodies, universalTime);
        foreach (var kv in positions)
            _bodyPositions[kv.Key] = kv.Value;
        if (_bodyVelocities is not null)
        {
            foreach (var kv in velocities)
                _bodyVelocities[kv.Key] = kv.Value;
        }
    }

    /// <summary>
    /// Load vessels from save-shaped text via <see cref="FlightSave.FindVessels"/>.
    /// Skips vessels whose ORBIT REF is not in the body catalogue (names listed on <see cref="SkippedUnknownRef"/>).
    /// World UT = the saved FLIGHTSTATE UT (plan 366), at least the max EPH among loaded vessels; 0 if neither.
    /// Reads the roster from a top-level ROSTER node or under GAME; if none, uses default roster.
    /// </summary>
    public static World FromFlightSave(
        string configText,
        IReadOnlyList<BodyRecord> bodies,
        IReadOnlyDictionary<int, Vec3>? bodyPositionsInertial = null,
        IReadOnlyDictionary<int, Vec3>? bodyVelocitiesInertial = null)
    {
        Guard.ThrowIfNull(configText);
        Guard.ThrowIfNull(bodies);

        var positions = bodyPositionsInertial ?? BuildDefaultPositions(bodies);
        var snaps = FlightSave.FindVessels(configText);
        var byId = new HashSet<int>();
        foreach (var b in bodies)
            byId.Add(b.Id);

        var loaded = new List<WorldVessel>();
        var skipped = new List<string>();
        double maxEph = 0;
        var any = false;

        foreach (var snap in snaps)
        {
            if (!byId.Contains(snap.Orbit.BodyRefId))
            {
                skipped.Add(snap.Name ?? $"(unnamed REF={snap.Orbit.BodyRefId})");
                continue;
            }

            var vessel = snap.ToRailsVessel(bodies);
            loaded.Add(new WorldVessel(
                vessel,
                Inventory: snap.Inventory,
                PartNames: snap.PartNames,
                Sit: snap.Sit,
                AssemblyParts: snap.AssemblyParts,
                Attitude: snap.Attitude,
                AngularVelocity: snap.AngularVelocity,
                OnRails: snap.OnRails,
                ActivatedPartIds: snap.ActivatedPartIds,
                ParachuteStates: snap.ParachuteStates,
                PartTemperatures: snap.PartTemperatures,
                PartSkinTemperatures: snap.PartSkinTemperatures,
                ManoeuvreNodes: snap.ManoeuvreNodes,
                ManoeuvreSelectedIndex: snap.ManoeuvreSelectedIndex,
                Throttle: snap.Throttle,
                Crew: snap.PartCrew,
                Kind: snap.Kind,
                FlagPlanter: snap.FlagPlanter,
                LaunchSite: snap.LaunchSite,
                Pid: snap.Pid,
                ThrustLimits: snap.ThrustLimits,
                ControlPartId: snap.ControlPartId,
                ExternalModuleStates: snap.ExternalModuleStates,
                DeployStates: snap.DeployStates,
                LastEcAdvanceUt: snap.LastEcAdvanceUt,
                EngineModes: snap.EngineModes,
                EngineAutoSwitch: snap.EngineAutoSwitch,
                LightStates: snap.LightStates,
                ConverterStates: snap.ConverterStates,
                HibernationStates: snap.HibernationStates,
                HibernateOnWarp: snap.HibernateOnWarp,
                ScienceStates: snap.ScienceStates,
                BrokenParts: snap.BrokenParts,
                ServoStates: snap.ServoStates,
                InventoryStates: snap.InventoryStates,
                SelectedVariants: snap.SelectedVariants,
                WheelSteerEnabled: snap.WheelSteerEnabled,
                WheelSteerInvert: snap.WheelSteerInvert,
                WheelSteerAutoAdjust: snap.WheelSteerAutoAdjust,
                GrappleFreePivot: snap.GrappleFreePivot,
                TypeName: snap.TypeName,
                EvaHold: snap.EvaHold,
                PanelAngles: snap.PanelAngles,
                CoreEnergies: snap.CoreEnergies,
                DockedNames: snap.DockedNames,
                PlaqueText: snap.PlaqueText,
                ActionAssignmentsByPart: snap.ActionAssignmentsByPart,
                ActionGroups: snap.ActionGroups,
                Target: snap.Target,
                SpaceObject: snap.Kind == VesselKind.SpaceObject && snap.SpaceObjectNode is { } asteroidNode
                    && Periapsis.Sim.SpaceObjects.AsteroidState.TryFromNode(asteroidNode, out var asteroid) ? asteroid : null));
            // Plan 688: an asteroid's orbit epoch is when it was last written, not a time the flight has reached; it never moves the clock.
            if (snap.Kind != VesselKind.SpaceObject)
            {
                if (!any || snap.Orbit.Epoch > maxEph)
                    maxEph = snap.Orbit.Epoch;
                any = true;
            }
        }

        // Read roster from ROSTER node (plan 071a).
        string? agencyFlag = null;
        double? savedUt = null;
        var roster = CrewRoster.Default();
        Save.RevertRecord? revert = null;
        var revertLocked = false;
        Periapsis.Data.Config.ConfigNode? scienceArchive = null;
        Periapsis.Data.Config.ConfigNode? techState = null;
        Periapsis.Data.Config.ConfigNode? resourceScenario = null;
        var parseResult = ConfigParser.Parse(configText);
        if (parseResult.Success && parseResult.File is not null)
        {
            revert = Save.RevertRecord.FromSaveFile(parseResult.File);
            revertLocked = ReadRevertLocked(parseResult.File);
            scienceArchive = parseResult.File.Nodes.FirstOrDefault(n => n.Name == Periapsis.Sim.Science.ScienceLedger.NodeName);
            techState = parseResult.File.Nodes.FirstOrDefault(n => n.Name == Periapsis.Sim.Career.TechState.NodeName);
            resourceScenario = parseResult.File.Nodes.FirstOrDefault(Periapsis.Sim.Resources.ResourceScenarioNode.Is)
                ?? parseResult.File.Nodes.Where(g => g.Name == "GAME")
                    .SelectMany(g => g.Nodes).FirstOrDefault(Periapsis.Sim.Resources.ResourceScenarioNode.Is);
            var rosterNode = TryFindRosterNode(parseResult.File);
            if (rosterNode is not null)
                roster = CrewRosterConfig.Read(rosterNode);
            agencyFlag = ReadAgencyFlag(parseResult.File);
            savedUt = ReadSavedUniversalTime(parseResult.File);
        }

        // Plan 366: the clock is the one the save wrote, not the newest vessel epoch: a save with no vessel (taken in the space centre) or one whose craft sits on rails
        // from an earlier time would otherwise load at UT 0 or at that old time, with the sun in another place. A vessel epoch past the saved clock still wins.
        var loadedUt = System.Math.Max(savedUt ?? 0.0, any ? maxEph : 0.0);
        var world = new World(bodies, positions, loadedUt, bodyVelocitiesInertial)
        {
            SkippedUnknownRef = skipped,
            Roster = roster,
            Revert = revert,
            ScienceArchive = scienceArchive,
            TechState = techState,
            ResourceScenario = resourceScenario,
            AgencyFlag = agencyFlag,
        };
        world.SetRevertLocked(revertLocked);
        foreach (var v in loaded)
            world.AddStamped(v);
        // A piece saved resting on the ground (plan 064) is held where its saved state puts it.
        for (var i = 0; i < world._vessels.Count; i++)
        {
            var v = world._vessels[i];
            if (!string.Equals(v.Sit, "LANDED", StringComparison.Ordinal))
                continue;
            var body = bodies.First(b => b.Id == v.Vessel.DominantBodyId);
            if (body.Mu <= 0)
                continue;
            var position = v.Vessel.RelativeState(body.Mu).Position;
            world._vessels[i] = v with
            {
                LandedBodyFixed = Frames.BodyFixedFrame.FromInertial(
                    position, body.RotationAngleAt(v.Vessel.UniversalTime)),
            };
        }
        return world;
    }

    /// <summary>The agency flag of a save (plan 350): the <c>flag</c> pair at file scope, else the one in a <c>GAME</c> node (the original's header). Null when absent or empty.</summary>
    /// <summary>The file-scope key that carries <see cref="RevertLocked"/> (plan 2300).</summary>
    private const string RevertLockedKey = "revertLocked";

    /// <summary>Plan 2300: whether the save carries the revert lock (a save written before it has none: not locked).</summary>
    private static bool ReadRevertLocked(ConfigFile file) =>
        file.Pairs.Any(p => string.Equals(p.Key, RevertLockedKey, StringComparison.Ordinal) && bool.TryParse(p.Value.Trim(), out var locked) && locked);

    private static string? ReadAgencyFlag(ConfigFile file)
    {
        foreach (var pair in file.Pairs)
        {
            if (string.Equals(pair.Key, "flag", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(pair.Value))
                return pair.Value.Trim();
        }
        foreach (var node in file.Nodes)
        {
            if (!string.Equals(node.Name, "GAME", StringComparison.Ordinal))
                continue;
            foreach (var value in node.GetValues("flag"))
            {
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }
        }
        return null;
    }

    /// <summary>The <c>UT</c> pair of the FLIGHTSTATE node (the clock <see cref="ToFlightStateTree"/> writes), or null when the save has none.</summary>
    private static double? ReadSavedUniversalTime(ConfigFile file)
    {
        foreach (var node in file.Nodes)
        {
            if (!string.Equals(node.Name, "FLIGHTSTATE", StringComparison.Ordinal))
                continue;
            foreach (var value in node.GetValues("UT"))
            {
                if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ut)
                    && ut >= 0 && !double.IsInfinity(ut) && !double.IsNaN(ut))
                    return ut;
            }
        }
        return null;
    }

    /// <summary>Find ROSTER node at file scope or under GAME (for stock compatibility).</summary>
    private static ConfigNode? TryFindRosterNode(ConfigFile file)
    {
        // Try top-level ROSTER (our format has no GAME node)
        foreach (var node in file.Nodes)
        {
            if (string.Equals(node.Name, CrewRosterConfig.RosterNode, StringComparison.Ordinal))
                return node;
        }

        // Try under GAME (stock format)
        foreach (var node in file.Nodes)
        {
            if (!string.Equals(node.Name, "GAME", StringComparison.Ordinal))
                continue;
            foreach (var child in node.Nodes)
            {
                if (string.Equals(child.Name, CrewRosterConfig.RosterNode, StringComparison.Ordinal))
                    return child;
            }
        }

        return null;
    }

    /// <summary>
    /// Partial FLIGHTSTATE tree: UT pair + VESSEL nodes with name, optional sit, ORBIT, PART names.
    /// Not a full career GAME document.
    /// </summary>
    public ConfigNode ToFlightStateTree()
    {
        var children = new List<ConfigElement>
        {
            new ConfigPair("UT", ConfigWriter.FormatFloat(UniversalTime)),
        };

        foreach (var entry in _vessels)
        {
            // Plan 078: released launch clamps are scenery for this flight only, never saved.
            if (entry.Kind == VesselKind.GroundFixture)
                continue;
            children.Add(BuildVesselNode(entry));
        }

        return new ConfigNode("FLIGHTSTATE", children);
    }

    /// <summary>Serialize <see cref="ToFlightStateTree"/> plus roster via <see cref="ConfigWriter"/> (plan 071a).</summary>
    public string ToFlightSaveText()
    {
        var elements = new List<ConfigElement>();
        if (!string.IsNullOrWhiteSpace(AgencyFlag))
            elements.Add(new ConfigPair("flag", AgencyFlag!.Trim()));
        elements.Add(ToFlightStateTree());
        // Write roster at file scope, not under GAME (this file has no GAME node).
        elements.Add(CrewRosterConfig.Write(Roster));
        // Plan 324: the revert record travels with the save.
        if (Revert is not null)
            elements.Add(Revert.ToNode());
        // Plan 2300: the switch that greyed the revert options (file scope, beside the record).
        if (RevertLocked)
            elements.Add(new ConfigPair(RevertLockedKey, "True"));
        // Plan 406: so does the science ledger.
        if (ScienceArchive is not null)
            elements.Add(ScienceArchive);
        // Plan 407: and the researched tech nodes.
        if (TechState is not null)
            elements.Add(TechState);
        // Plan 684: and the resource scenario (the abundance field's seed).
        if (ResourceScenario is not null)
            elements.Add(ResourceScenario);
        var file = new ConfigFile(elements);
        return ConfigWriter.WriteToString(file);
    }

    /// <summary>
    /// Plan 1410: a docking port's node in the part's own frame, by part name (<c>DockingNodeData</c>; null: every port's origin and +Y). The session sets it from the part catalogue,
    /// so <see cref="TryDock"/> seats the two ports node to node instead of origin to origin.
    /// </summary>
    public Func<string, DockingMagnet.DockNode?>? DockNodeOf { get; set; }

    /// <summary>
    /// Dock capture (bookkeeping): if proximity allows, merge inventories onto A, remove B,
    /// rebase B's parts into A's assembly at the facing ports (so the target stays visible
    /// as attached geometry), and keep A's velocity. Origin shifts to the combined CoM.
    /// </summary>
    public DockResult TryDock(
        int vesselIndexA,
        int vesselIndexB,
        double maxDistance,
        double maxRelSpeed,
        string? grappleHostPartId = null,
        string? grappleTargetPartId = null,
        (Vec3 Position, Quat Attitude)? hostPose = null,
        (Vec3 Position, Quat Attitude)? targetPose = null)
    {
        if (vesselIndexA < 0 || vesselIndexA >= _vessels.Count)
            return DockResult.Fail("vesselIndexA out of range");
        if (vesselIndexB < 0 || vesselIndexB >= _vessels.Count)
            return DockResult.Fail("vesselIndexB out of range");
        if (vesselIndexA == vesselIndexB)
            return DockResult.Fail("cannot dock a vessel to itself");

        var a = _vessels[vesselIndexA];
        var b = _vessels[vesselIndexB];

        if (a.Vessel.DominantBodyId != b.Vessel.DominantBodyId)
            return DockResult.Fail("vessels must share the same dominant body");

        var mu = FindMu(a.Vessel.DominantBodyId);
        // Use the committed rails state as it is. AlignToUt Kepler-propagates a vessel whose
        // UT is behind the world clock; physics vessels are written back each step and that
        // extra Kepler step threw the proximity check off the magnet/collision geometry.
        var prox = DockingProximity.Evaluate(a.Vessel, b.Vessel, mu, maxDistance, maxRelSpeed);
        if (!prox.CanDock)
        {
            if (!prox.WithinDistance)
                return DockResult.Fail($"too far (distance={prox.Distance}, max={maxDistance})");
            return DockResult.Fail($"relative speed too high (relSpeed={prox.RelSpeed}, max={maxRelSpeed})");
        }

        var stateA = a.Vessel.RelativeState(mu);
        var stateB = b.Vessel.RelativeState(mu);
        var attA = a.Attitude ?? Quat.Identity;
        var attB = b.Attitude ?? Quat.Identity;
        // Plan 2123: the caller knows where a vessel is now when its record is a step old (a vessel held on the ground, or in physics): those poses are used.
        if (hostPose is { } hp)
        {
            stateA = stateA with { Position = hp.Position };
            attA = hp.Attitude;
        }
        if (targetPose is { } tp)
        {
            stateB = stateB with { Position = tp.Position };
            attB = tp.Attitude;
        }

        var partNames = MergePartNames(a.PartNames, b.PartNames);
        var asmParts = DockingMagnet.MergeTargetIntoHost(
            a.AssemblyParts, attA, stateA.Position,
            b.AssemblyParts, attB, stateB.Position,
            out var joinedHostPort, out var joinedTargetPort,
            grappleHostPartId, grappleTargetPartId, // plan 606: a grapple names the two parts it joins
            DockNodeOf);

        // Plan 094: the merge renames a target part whose id the host already uses ("#dock"). Everything the
        // target keeps per part id must follow the rename, or its tanks name host parts as their owners and a
        // later undock or split hands both craft's propellant to the host's piece.
        var renamed = TargetIdRenames(a.AssemblyParts, b.AssemblyParts, asmParts);
        var bInventory = renamed is null ? b.Inventory : RenameTankOwners(b.Inventory, renamed);
        var bCrew = RenameKeys(b.Crew, renamed);
        var bThrustLimits = RenameKeys(b.ThrustLimits, renamed);
        var bDeployStates = RenameKeys(b.DeployStates, renamed);
        var bEngineModes = RenameKeys(b.EngineModes, renamed);
        var bEngineAutoSwitch = RenameKeys(b.EngineAutoSwitch, renamed);
        var bLightStates = RenameKeys(b.LightStates, renamed);
        var bConverterStates = RenameConverterKeys(b.ConverterStates, renamed);
        var bHibernationStates = RenameKeys(b.HibernationStates, renamed);
        var bHibernateOnWarp = RenameKeys(b.HibernateOnWarp, renamed);
        var bPanelAngles = RenameKeys(b.PanelAngles, renamed);
        var bCoreEnergies = RenameKeys(b.CoreEnergies, renamed);
        var merged = MergeInventories(a.Inventory, bInventory);

        // Plan 094: remember which vessel each joined port arrived with, so undocking can name the pieces.
        // An existing record wins (a vessel docked twice keeps its first name for that port).
        var dockedNames = MergeById(a.DockedNames, RenameKeys(b.DockedNames, renamed));
        if (joinedHostPort is not null && joinedTargetPort is not null)
        {
            var withNames = dockedNames is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(dockedNames, StringComparer.Ordinal);
            if (!withNames.ContainsKey(joinedHostPort))
                withNames[joinedHostPort] = a.Vessel.Name ?? "Vessel";
            if (!withNames.ContainsKey(joinedTargetPort))
                withNames[joinedTargetPort] = b.Vessel.Name ?? "Vessel";
            dockedNames = withNames;
        }
        var railsA = ShiftRailsToCombinedCom(a.Vessel, a.AssemblyParts, asmParts, attA, mu);

        // Merge crew: the union of both vessels' crew (plan 071a)
        Dictionary<string, IReadOnlyList<string>>? mergedCrew = null;
        if (a.Crew is not null || bCrew is not null)
        {
            mergedCrew = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            if (a.Crew is not null)
            {
                foreach (var (partId, crewNames) in a.Crew)
                    mergedCrew[partId] = crewNames;
            }
            if (bCrew is not null)
            {
                foreach (var (partId, crewNames) in bCrew)
                    mergedCrew[partId] = crewNames;
            }
        }

        var survivor = new WorldVessel(railsA, merged, partNames, a.Sit ?? b.Sit, asmParts, attA, a.OnRails, Crew: mergedCrew, Kind: a.Kind, Pid: a.Pid,
            ThrustLimits: KeepForParts(MergeById(a.ThrustLimits, bThrustLimits), asmParts), ControlPartId: KeepControlPart(a.ControlPartId, asmParts), // plan 1380: the active vessel's reference part survives a dock
            DeployStates: KeepForParts(MergeById(a.DeployStates, bDeployStates), asmParts),
            EngineModes: KeepForParts(MergeById(a.EngineModes, bEngineModes), asmParts),
            EngineAutoSwitch: KeepForParts(MergeById(a.EngineAutoSwitch, bEngineAutoSwitch), asmParts),
            LightStates: KeepForParts(MergeById(a.LightStates, bLightStates), asmParts),
            ConverterStates: KeepForConverterParts(MergeById(a.ConverterStates, bConverterStates), asmParts),
            HibernationStates: KeepForParts(MergeById(a.HibernationStates, bHibernationStates), asmParts),
            HibernateOnWarp: KeepForParts(MergeById(a.HibernateOnWarp, bHibernateOnWarp), asmParts),
            ScienceStates: KeepForParts(MergeById(a.ScienceStates, RenameKeys(b.ScienceStates, renamed)), asmParts),
            ExternalModuleStates: KeepForParts(MergeById(a.ExternalModuleStates, RenameKeys(b.ExternalModuleStates, renamed)), asmParts),
            BrokenParts: KeepForParts(MergeById(a.BrokenParts, RenameKeys(b.BrokenParts, renamed)), asmParts),
            ServoStates: KeepForParts(MergeById(a.ServoStates, RenameServoStates(b.ServoStates, renamed)), asmParts),
            InventoryStates: KeepForParts(MergeById(a.InventoryStates, RenameKeys(b.InventoryStates, renamed)), asmParts),
            SelectedVariants: KeepForParts(MergeById(a.SelectedVariants, RenameKeys(b.SelectedVariants, renamed)), asmParts),
            WheelSteerEnabled: KeepForParts(MergeById(a.WheelSteerEnabled, RenameKeys(b.WheelSteerEnabled, renamed)), asmParts),
            WheelSteerInvert: KeepForParts(MergeById(a.WheelSteerInvert, RenameKeys(b.WheelSteerInvert, renamed)), asmParts),
            WheelSteerAutoAdjust: KeepForParts(MergeById(a.WheelSteerAutoAdjust, RenameKeys(b.WheelSteerAutoAdjust, renamed)), asmParts),
            GrappleFreePivot: KeepForParts(MergeById(a.GrappleFreePivot, RenameKeys(b.GrappleFreePivot, renamed)), asmParts),
            PanelAngles: KeepForParts(MergeById(a.PanelAngles, bPanelAngles), asmParts),
            CoreEnergies: KeepForParts(MergeById(a.CoreEnergies, bCoreEnergies), asmParts),
            LaunchSite: a.LaunchSite ?? b.LaunchSite,
            DockedNames: KeepForParts(dockedNames, asmParts), ActionAssignmentsByPart: KeepForParts(MergeById(a.ActionAssignmentsByPart, RenameKeys(b.ActionAssignmentsByPart, renamed)), asmParts), ActionGroups: a.ActionGroups ?? b.ActionGroups);

        var next = new List<WorldVessel>(_vessels.Count - 1);
        for (var i = 0; i < _vessels.Count; i++)
        {
            if (i == vesselIndexB)
                continue;
            if (i == vesselIndexA)
                next.Add(survivor);
            else
                next.Add(_vessels[i]);
        }

        _vessels.Clear();
        _vessels.AddRange(next);
        return DockResult.Ok(joinedHostPort);
    }

    /// <summary>
    /// Remove a vessel by index. Skips the index if out of range. Updates world UT only
    /// when the removed vessel was the last one (clears vessels, UT stays). Does not touch
    /// ephemeris or other bookkeeping — intended for session teardown, not physics transitions.
    /// </summary>
    /// <summary>
    /// Plan 071b: make vessel <paramref name="index"/> the first entry, keeping the order of the rest
    /// (entries before it shift up by one). The session's primary is always entry 0, so this is how
    /// control moves to another vessel. Returns the new index of every old index via <paramref name="remap"/>.
    /// </summary>
    public void MoveToFront(int index, out Func<int, int> remap)
    {
        if (index < 0 || index >= _vessels.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _vessels[index];
        _vessels.RemoveAt(index);
        _vessels.Insert(0, entry);
        remap = i => i == index ? 0 : i < index ? i + 1 : i;
    }

    public void RemoveVessel(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            return;
        _vessels.RemoveAt(vesselIndex);
    }

    /// <summary>
    /// Synthetic undock: split inventory (fractionMass to B), clone orbit, offset B along radial
    /// by <paramref name="separationDistance"/>, re-elementise B. A keeps original state.
    /// Works without inventory (both stay null; B still spawned). No prior dock required.
    /// Bookkeeping only — not joint physics or decoupler Δv.
    /// </summary>
    public UndockResult Undock(
        int vesselIndex,
        double fractionMass = 0.5,
        double separationDistance = 10.0) =>
        SplitVessel(vesselIndex, fractionMass, separationDistance, nameSuffix: "-undock");

    /// <summary>
    /// Free-play decouple: same bookkeeping split as <see cref="Undock"/> without requiring a prior dock.
    /// New vessel name suffix is <c>-debris</c> (operator free-flight debris/stage, not a mission undock).
    /// </summary>
    public UndockResult Decouple(
        int vesselIndex,
        double fractionMass = 0.5,
        double separationDistance = 10.0) =>
        SplitVessel(vesselIndex, fractionMass, separationDistance, nameSuffix: "-debris");

    /// <summary>
    /// Old id to new id for every target part the dock merge renamed (plan 094). The merged list is the host's
    /// parts followed by the target's, in the target's order, so the n-th target part is the (host count + n)-th
    /// merged part. Null when nothing was renamed or the merge did not append the target.
    /// </summary>
    private static Dictionary<string, string>? TargetIdRenames(
        IReadOnlyList<CraftAssemblyPart>? host, IReadOnlyList<CraftAssemblyPart>? target,
        IReadOnlyList<CraftAssemblyPart>? merged)
    {
        if (host is not { Count: > 0 } || target is not { Count: > 0 } || merged is null
            || merged.Count != host.Count + target.Count)
            return null;
        Dictionary<string, string>? map = null;
        for (var i = 0; i < target.Count; i++)
        {
            var newId = merged[host.Count + i].PartInstanceId;
            if (!string.Equals(newId, target[i].PartInstanceId, StringComparison.Ordinal))
                (map ??= new Dictionary<string, string>(StringComparer.Ordinal))[target[i].PartInstanceId] = newId;
        }
        return map;
    }

    private static IReadOnlyDictionary<string, T>? RenameKeys<T>(
        IReadOnlyDictionary<string, T>? map, IReadOnlyDictionary<string, string>? renamed)
    {
        if (map is null || renamed is null)
            return map;
        var result = new Dictionary<string, T>(map.Count, StringComparer.Ordinal);
        foreach (var (k, v) in map)
            result[renamed.TryGetValue(k, out var nk) ? nk : k] = v;
        return result;
    }

    /// <summary>plan 459: <see cref="RenameKeys{T}"/> for the servo records, which also rewrites the parts a KAL's tracks name (the ids a dock renamed).</summary>
    private static IReadOnlyDictionary<string, Robotics.ServoState>? RenameServoStates(
        IReadOnlyDictionary<string, Robotics.ServoState>? map, IReadOnlyDictionary<string, string>? renamed)
    {
        var result = RenameKeys(map, renamed);
        if (result is null || renamed is null || renamed.Count == 0)
            return result;
        Dictionary<string, Robotics.ServoState>? fixedUp = null;
        foreach (var (k, v) in result)
        {
            if (v.Kal is { } kal && kal.Program.RenameParts(renamed) is var program && !ReferenceEquals(program, kal.Program))
                (fixedUp ??= new Dictionary<string, Robotics.ServoState>(result, StringComparer.Ordinal))[k] = v with { Kal = kal with { Program = program } };
        }
        return fixedUp ?? result;
    }

    private static ResourceInventory? RenameTankOwners(
        ResourceInventory? inventory, IReadOnlyDictionary<string, string> renamed)
    {
        if (inventory is null)
            return null;
        var tanks = new List<ResourceTank>(inventory.Tanks.Count);
        foreach (var t in inventory.Tanks)
            tanks.Add(t.OwnerPartInstanceId is { } o && renamed.TryGetValue(o, out var n)
                ? t with { OwnerPartInstanceId = n }
                : t);
        return inventory.WithTanks(tanks);
    }

    /// <summary>Plan 1380: the chosen control part when it is still one of <paramref name="parts"/>, else null (the piece falls back to its own command part).</summary>
    private static string? KeepControlPart(string? id, IReadOnlyList<CraftAssemblyPart>? parts)
    {
        if (string.IsNullOrEmpty(id) || parts is null)
            return null;
        foreach (var p in parts)
            if (string.Equals(p.PartInstanceId, id, StringComparison.Ordinal))
                return id;
        return null;
    }

    /// <summary>The entries of a per-part map whose part is in <paramref name="parts"/>; null when none.</summary>
    private static IReadOnlyDictionary<string, T>? KeepForParts<T>(
        IReadOnlyDictionary<string, T>? map, IReadOnlyList<CraftAssemblyPart>? parts)
    {
        if (map is not { Count: > 0 } || parts is null)
            return null;
        Dictionary<string, T>? kept = null;
        foreach (var p in parts)
        {
            if (map.TryGetValue(p.PartInstanceId, out var v))
                (kept ??= new Dictionary<string, T>(StringComparer.Ordinal))[p.PartInstanceId] = v;
        }
        return kept;
    }

    /// <summary>
    /// <see cref="KeepForParts{T}"/> for the converter switch map (plan 208): a key is a part id, optionally followed by a
    /// module suffix (<see cref="ConverterKey"/>), and stays with the part that owns it.
    /// </summary>
    private static IReadOnlyDictionary<string, bool>? KeepForConverterParts(
        IReadOnlyDictionary<string, bool>? map, IReadOnlyList<CraftAssemblyPart>? parts)
    {
        if (map is not { Count: > 0 } || parts is null)
            return null;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in parts)
            ids.Add(p.PartInstanceId);
        Dictionary<string, bool>? kept = null;
        foreach (var (k, v) in map)
        {
            if (ids.Contains(k) || ids.Contains(ConverterKey.PartOf(k)))
                (kept ??= new Dictionary<string, bool>(StringComparer.Ordinal))[k] = v;
        }
        return kept;
    }

    /// <summary><see cref="RenameKeys{T}"/> for the converter switch map: the part id inside a key is renamed, its module suffix kept.</summary>
    private static IReadOnlyDictionary<string, bool>? RenameConverterKeys(
        IReadOnlyDictionary<string, bool>? map, IReadOnlyDictionary<string, string>? renamed)
    {
        if (map is null || renamed is null)
            return map;
        var result = new Dictionary<string, bool>(map.Count, StringComparer.Ordinal);
        foreach (var (k, v) in map)
        {
            var owner = ConverterKey.PartOf(k);
            result[renamed.TryGetValue(k, out var whole) ? whole
                : renamed.TryGetValue(owner, out var nk) ? nk + ConverterKey.SuffixOf(k) : k] = v;
        }
        return result;
    }

    private static string FormatPartDoubles(IReadOnlyDictionary<string, double> map) =>
        string.Join(",", map.Select(kv => $"{kv.Key}={ConfigWriter.FormatFloat(kv.Value)}"));

    private static string FormatPartBools(IReadOnlyDictionary<string, bool> map) =>
        string.Join(",", map.Select(kv => $"{kv.Key}={(kv.Value ? "true" : "false")}"));

    /// <summary>Union of two per-part maps. A wins a clash: a clashing B part is renamed on dock, so
    /// its entry no longer names it and simply drops out.</summary>
    private static IReadOnlyDictionary<string, T>? MergeById<T>(
        IReadOnlyDictionary<string, T>? a, IReadOnlyDictionary<string, T>? b)
    {
        if (a is null) return b;
        if (b is null) return a;
        var m = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (k, v) in b) m[k] = v;
        foreach (var (k, v) in a) m[k] = v;
        return m;
    }

    /// <summary>Shared mass/orbit split used by undock and free-play decouple.</summary>
    private UndockResult SplitVessel(
        int vesselIndex,
        double fractionMass,
        double separationDistance,
        string nameSuffix)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            return UndockResult.Fail("vesselIndex out of range");
        if (fractionMass <= 0 || fractionMass >= 1)
            return UndockResult.Fail("fractionMass must be in (0, 1)");
        if (separationDistance < 0)
            return UndockResult.Fail("separationDistance must be ≥ 0");

        var parent = _vessels[vesselIndex];
        var vesselA = AlignToUt(parent.Vessel, UniversalTime);
        var mu = FindMu(vesselA.DominantBodyId);
        var stateA = vesselA.RelativeState(mu);

        ResourceInventory? invA = parent.Inventory;
        ResourceInventory? invB = null;
        if (parent.Inventory is ResourceInventory inv)
        {
            var split = SplitInventory(inv, fractionMass);
            if (split is null)
                return UndockResult.Fail("cannot split inventory while keeping both dry masses > 0");
            invA = split.Value.A;
            invB = split.Value.B;
        }

        // Split part name lists roughly in half if present
        var (partsA, partsB) = SplitPartNames(parent.PartNames, fractionMass);

        // Split assembly parts — keep original poses, do NOT rebase
        var (asmA, asmB) = SplitPartListByFraction(parent.AssemblyParts, fractionMass);

        // Re-anchor both vessels to their own CoM so world positions are preserved
        var attitude = parent.Attitude ?? Quat.Identity;
        var (newStateA, newStateB) = ComputeSplitStates(
            stateA, attitude, parent.AssemblyParts, asmA, asmB, separationDistance, mu);

        var elA = TwoBody.ElementsFromState(mu, newStateA, epoch: UniversalTime, bodyRefId: vesselA.DominantBodyId);
        var railsA = new RailsVessel(vesselA.DominantBodyId, elA, UniversalTime, vesselA.Name);

        var elB = TwoBody.ElementsFromState(mu, newStateB, epoch: UniversalTime, bodyRefId: vesselA.DominantBodyId);
        var nameB = (vesselA.Name ?? "Vessel") + nameSuffix;
        var railsB = new RailsVessel(vesselA.DominantBodyId, elB, UniversalTime, nameB);

        // Partition crew by part assignment (plan 071a)
        Dictionary<string, IReadOnlyList<string>>? crewA = null;
        Dictionary<string, IReadOnlyList<string>>? crewB = null;
        if (parent.Crew is { Count: > 0 })
        {
            var asmAPartIds = new HashSet<string>(asmA?.Select(p => p.PartInstanceId) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (var (partId, crewNames) in parent.Crew)
            {
                if (asmAPartIds.Contains(partId))
                {
                    (crewA ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))[partId] = crewNames;
                }
                else
                {
                    (crewB ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))[partId] = crewNames;
                }
            }
        }

        _vessels[vesselIndex] = new WorldVessel(railsA, invA, partsA, parent.Sit, asmA, attitude, OnRails: parent.OnRails, Crew: crewA, Kind: parent.Kind, LaunchSite: parent.LaunchSite, Pid: parent.Pid);
        AddStamped(new WorldVessel(railsB, invB, partsB, parent.Sit, asmB, attitude, OnRails: parent.OnRails, Crew: crewB, Kind: parent.Kind));
        return UndockResult.Ok(_vessels.Count - 1);
    }

    /// <summary>
    /// FreePlay staging tail-split: move the last <paramref name="tailCount"/> parts
    /// off vessel <paramref name="vesselIndex"/> as a new debris vessel.
    /// Must leave at least 1 part on the primary. Assembly poses are preserved exactly
    /// on both sides; both vessels are re-anchored to their own CoM so world positions
    /// are unchanged.
    /// </summary>
    public UndockResult TailSplit(int vesselIndex, int tailCount = 1, double separationDistance = 0.0)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            return UndockResult.Fail("vesselIndex out of range");
        if (tailCount < 1)
            return UndockResult.Fail("tailCount must be ≥ 1");

        var parent = _vessels[vesselIndex];
        var partCount = parent.AssemblyParts?.Count ?? parent.PartNames?.Count ?? 0;
        if (partCount - tailCount < 1)
            return UndockResult.Fail("must leave at least 1 part on primary");

        var vesselA = AlignToUt(parent.Vessel, UniversalTime);
        var mu = FindMu(vesselA.DominantBodyId);
        var stateA = vesselA.RelativeState(mu);

        // Split names
        var allNames = parent.PartNames;
        IReadOnlyList<string>? namesA = null;
        IReadOnlyList<string>? namesB = null;
        if (allNames is { Count: > 0 })
        {
            var countA = allNames.Count - tailCount;
            namesA = allNames.Take(countA).ToList();
            namesB = allNames.Skip(countA).ToList();
        }

        // Split assembly parts — keep original poses, do NOT rebase
        var (asmA, asmB) = SplitTailAssemblyParts(parent.AssemblyParts, tailCount);

        // Re-anchor both vessels to their own CoM so world positions are preserved
        var attitude = parent.Attitude ?? Quat.Identity;
        var (newStateA, newStateB) = ComputeSplitStates(
            stateA, attitude, parent.AssemblyParts, asmA, asmB, separationDistance, mu);

        var elA = TwoBody.ElementsFromState(mu, newStateA, epoch: UniversalTime, bodyRefId: vesselA.DominantBodyId);
        var railsA = new RailsVessel(vesselA.DominantBodyId, elA, UniversalTime, vesselA.Name);

        var elB = TwoBody.ElementsFromState(mu, newStateB, epoch: UniversalTime, bodyRefId: vesselA.DominantBodyId);
        var nameB = (vesselA.Name ?? "Vessel") + "-debris";
        var railsB = new RailsVessel(vesselA.DominantBodyId, elB, UniversalTime, nameB);

        // Split inventory: debris gets no inventory (stage jettison, not mass-fraction)
        // Partition crew by part assignment (plan 071a)
        Dictionary<string, IReadOnlyList<string>>? crewA = null;
        Dictionary<string, IReadOnlyList<string>>? crewB = null;
        if (parent.Crew is { Count: > 0 })
        {
            var asmAPartIds = new HashSet<string>(asmA?.Select(p => p.PartInstanceId) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (var (partId, crewNames) in parent.Crew)
            {
                if (asmAPartIds.Contains(partId))
                {
                    (crewA ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))[partId] = crewNames;
                }
                else
                {
                    (crewB ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))[partId] = crewNames;
                }
            }
        }

        _vessels[vesselIndex] = new WorldVessel(railsA, parent.Inventory, namesA, parent.Sit, asmA, attitude, OnRails: parent.OnRails, Crew: crewA, Kind: parent.Kind, LaunchSite: parent.LaunchSite, Pid: parent.Pid);
        AddStamped(new WorldVessel(railsB, Inventory: null, namesB, parent.Sit, asmB, attitude, OnRails: parent.OnRails, Crew: crewB, Kind: parent.Kind));
        return UndockResult.Ok(_vessels.Count - 1);
    }

    private static (IReadOnlyList<CraftAssemblyPart>? A, IReadOnlyList<CraftAssemblyPart>? B) SplitTailAssemblyParts(
        IReadOnlyList<CraftAssemblyPart>? parts, int tailCount)
    {
        if (parts is null || parts.Count == 0)
            return (null, null);

        var countA = parts.Count - tailCount;
        var listA = new List<CraftAssemblyPart>(countA);
        for (var i = 0; i < countA; i++) listA.Add(parts[i]);
        var listB = new List<CraftAssemblyPart>(tailCount);
        for (var i = countA; i < parts.Count; i++) listB.Add(parts[i]);
        return (listA, listB);
    }

    /// <summary>
    /// Split a vessel by cutting the tree at decoupler edges. Each decoupler in
    /// <paramref name="decouplerInstanceIds"/> has its parent edge cut; the decoupler travels
    /// with the child subtree (away from root). The root component stays as the primary;
    /// each other component becomes a separate debris vessel.
    /// Returns the number of debris vessels created (0 if no cut was made).
    /// </summary>
    /// <param name="dryMassByPartId">
    /// Optional catalogue dry mass (kg) keyed by part instance id. When provided, each piece's
    /// dry mass is the sum of its parts' catalogue values (plan 062). When absent, the old
    /// part-count share remains as the fallback.
    /// </param>
    /// <param name="pieceNameByCutPartId">
    /// Plan 094: pass non-null (possibly empty) when the cut is an undock. A split-off piece that holds a cut
    /// part named here takes that name instead of <c>&lt;name&gt;-debris</c>, and the docked-name records of
    /// every cut part and its parent are dropped from both pieces. Null: an ordinary decoupler cut.
    /// </param>
    // Plan 401: compiled fully optimised on its first call (a method run a few times in a game stays unoptimised for 30 calls, which was 10 ms for this one).
    [System.Runtime.CompilerServices.MethodImpl((System.Runtime.CompilerServices.MethodImplOptions)512)] // AggressiveOptimization (not named in netstandard2.1)
    public int DecouplerSplit(
        int vesselIndex,
        IEnumerable<string> decouplerInstanceIds,
        double separationDistance = 0.0,
        IReadOnlyDictionary<string, double>? ejectionImpulseByDecouplerId = null,
        IReadOnlyDictionary<string, double>? dryMassByPartId = null,
        IReadOnlyDictionary<string, string>? pieceNameByCutPartId = null,
        Vec3? angularVelocityBody = null,
        IReadOnlyDictionary<string, Periapsis.Data.Parts.DragCube>? partExtentsByPartName = null,
        IReadOnlyDictionary<string, DecouplerCut>? cutByDecouplerId = null,
        IReadOnlyDictionary<string, Vec3>? ejectionAxisAssemblyById = null)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            return 0;
        if (decouplerInstanceIds is null)
            return 0;

        var decouplerSet = new HashSet<string>(decouplerInstanceIds, StringComparer.Ordinal);
        if (decouplerSet.Count == 0)
            return 0;

        var parent = _vessels[vesselIndex];
        var parts = parent.AssemblyParts;
        if (parts is null || parts.Count < 2)
            return 0;

        var lapDs = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        // Build children map: parent → list of children
        var idToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
            idToIndex[parts[i].PartInstanceId] = i;

        var children = new Dictionary<int, List<int>>();
        var rootIndex = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var parentId = parts[i].ParentInstanceId;
            if (!string.IsNullOrEmpty(parentId) && idToIndex.TryGetValue(parentId, out var pi))
            {
                if (!children.TryGetValue(pi, out var list))
                {
                    list = new List<int>();
                    children[pi] = list;
                }
                list.Add(i);
            }
        }

        // Cut edges: for each decoupler, remove it from its parent's children list
        var edgesCut = false;
        var cutChildIdx = new HashSet<int>();
        var cutParentIdx = new HashSet<int>();
        foreach (var decId in decouplerSet)
        {
            if (!idToIndex.TryGetValue(decId, out var decIdx))
                continue;
            // Plan 747: a decoupler with a cut spec cuts at its explosive node: the child edges it names (it stays with the rest), and its parent edge only when asked.
            var spec = cutByDecouplerId is not null && cutByDecouplerId.TryGetValue(decId, out var s) ? s : (DecouplerCut?)null;
            if (spec is { } sp)
            {
                foreach (var childId in sp.ChildIds)
                {
                    if (idToIndex.TryGetValue(childId, out var ch) && children.TryGetValue(decIdx, out var own) && own.Remove(ch))
                    {
                        cutChildIdx.Add(ch);
                        edgesCut = true;
                    }
                }
                if (!sp.CutParentEdge)
                    continue;
            }
            var parentIdStr = parts[decIdx].ParentInstanceId;
            if (string.IsNullOrEmpty(parentIdStr) || !idToIndex.TryGetValue(parentIdStr, out var parentIdx))
                continue;
            if (children.TryGetValue(parentIdx, out var parentChildren))
            {
                parentChildren.Remove(decIdx);
                cutParentIdx.Add(decIdx);
                edgesCut = true;
            }
        }

        if (!edgesCut)
            return 0;

        // Plan 094: the ports whose docked-name records an undock consumes.
        HashSet<string>? undockedPortIds = null;
        if (pieceNameByCutPartId is not null)
        {
            undockedPortIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var decId in decouplerSet)
            {
                if (!idToIndex.TryGetValue(decId, out var di))
                    continue;
                undockedPortIds.Add(decId);
                if (!string.IsNullOrEmpty(parts[di].ParentInstanceId))
                    undockedPortIds.Add(parts[di].ParentInstanceId!);
            }
        }

        IReadOnlyDictionary<string, string>? DockedNamesFor(IReadOnlyList<CraftAssemblyPart> piece)
        {
            var kept = KeepForParts(parent.DockedNames, piece);
            if (kept is null || undockedPortIds is null)
                return kept;
            var trimmed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (k, v) in kept)
                if (!undockedPortIds.Contains(k))
                    trimmed[k] = v;
            return trimmed.Count > 0 ? trimmed : null;
        }

        // Find connected components via BFS
        var visited = new bool[parts.Count];
        var components = new List<List<int>>();

        // BFS from a given start node
        void Bfs(int start, List<int> component)
        {
            var queue = new Queue<int>();
            queue.Enqueue(start);
            visited[start] = true;
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                component.Add(node);
                if (children.TryGetValue(node, out var kids))
                {
                    foreach (var child in kids)
                    {
                        if (!visited[child])
                        {
                            visited[child] = true;
                            queue.Enqueue(child);
                        }
                    }
                }
            }
        }

        // Root component first
        var rootComponent = new List<int>();
        Bfs(rootIndex, rootComponent);
        components.Add(rootComponent);

        // Then any remaining components. The list is not guaranteed parent-before-child (a docked
        // target's tree is re-rooted at its port, plan 094), so start each at its top: walk up the
        // parent links, stopping at a cut edge, before searching down.
        var cutIdx = new HashSet<int>(cutChildIdx);
        cutIdx.UnionWith(cutParentIdx);
        for (var i = 0; i < parts.Count; i++)
        {
            if (!visited[i])
            {
                var top = i;
                var guard = parts.Count;
                while (guard-- > 0 && !cutIdx.Contains(top)
                    && !string.IsNullOrEmpty(parts[top].ParentInstanceId)
                    && idToIndex.TryGetValue(parts[top].ParentInstanceId!, out var up)
                    && !visited[up])
                    top = up;
                var component = new List<int>();
                Bfs(top, component);
                components.Add(component);
            }
        }

        if (components.Count <= 1)
            return 0;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ds.graph", ref lapDs);

        // Plan 336: a fuel line or strut whose two ends fall on different pieces is gone (a strut across the cut does not hold the stage on).
        foreach (var component in components)
            CompoundLinkRules.PruneComponent(parts, component);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ds.prune", ref lapDs);

        // Compute new states for all components
        var vessel = AlignToUt(parent.Vessel, UniversalTime);
        var mu = FindMu(vessel.DominantBodyId);
        var stateA = vessel.RelativeState(mu);
        var attitude = parent.Attitude ?? Quat.Identity;

        var newVessels = new List<(List<int> Indices, StateVector State, IReadOnlyList<CraftAssemblyPart> Parts)>();
        var parentComShared = ComputeComLocal(parts);
        // Plan 608: a piece keeps the turning rate (rad/s, body frame; every piece shares the parent's body axes) the whole craft had at
        // separation, and a piece away from the centre of mass also moves with it (v = v_cm + omega x r), so a stage let go by a spinning craft flies on spinning.
        var parentOmega = angularVelocityBody ?? parent.AngularVelocity ?? Vec3.Zero;
        var pieceOmega = new List<Vec3>();
        foreach (var component in components)
        {
            var compParts = new List<CraftAssemblyPart>(component.Count);
            foreach (var idx in component)
                compParts.Add(parts[idx]);

            var compCom = ComputeComLocal(compParts);
            var offsetAssembly = compCom - parentComShared;
            var offsetBody = CraftAssembly.AssemblyToBodyPosition(offsetAssembly);
            var offsetInertial = attitude.Rotate(offsetBody);
            var pos = stateA.Position + offsetInertial;
            var velocity = newVessels.Count > 0 && parentOmega.SqrMagnitude > 0
                ? stateA.Velocity + attitude.Rotate(Vec3.Cross(parentOmega, offsetBody))
                : stateA.Velocity;
            var state = new StateVector(pos, velocity);

            newVessels.Add((component, state, compParts));
            pieceOmega.Add(parentOmega);
        }

        // Apply separation to debris components
        if (separationDistance > 0)
        {
            var radial = stateA.Position.Magnitude > 1e-9
                ? stateA.Position.Normalized
                : Vec3.UnitX;
            for (var i = 1; i < newVessels.Count; i++)
            {
                var (indices, state, compParts) = newVessels[i];
                var newPos = state.Position + radial * separationDistance;
                newVessels[i] = (indices, new StateVector(newPos, state.Velocity), compParts);
            }
        }

        // Ejection impulse (plan 046 follow-up): each debris piece gets J = Σ ejection impulse of
        // the decouplers it carries, pushed away from the parent CoM. The primary gets the
        // opposite total, so momentum is conserved. Masses come from the parent's real mass,
        // split by each piece's share of catalogue part mass.
        if (ejectionImpulseByDecouplerId is { Count: > 0 })
        {
            var parentCom = parentComShared;
            var totalPartMass = 0.0;
            foreach (var p in parts)
                if (p.MassKg is double pm && pm > 0) totalPartMass += pm;
            var parentMassKg = parent.Inventory?.TotalMassKg ?? 0.0;

            double PieceMassKg(IReadOnlyList<CraftAssemblyPart> piece)
            {
                if (totalPartMass <= 0 || parentMassKg <= 0) return 0;
                var m = 0.0;
                foreach (var p in piece)
                    if (p.MassKg is double pm && pm > 0) m += pm;
                return parentMassKg * m / totalPartMass;
            }

            var primaryMassKg = PieceMassKg(newVessels[0].Parts);
            var primaryDv = Vec3.Zero;
            for (var i = 1; i < newVessels.Count; i++)
            {
                var (indices, state, compParts) = newVessels[i];
                var impulse = 0.0;
                foreach (var p in compParts)
                    if (ejectionImpulseByDecouplerId.TryGetValue(p.PartInstanceId, out var j)) impulse += j;
                var debrisMassKg = PieceMassKg(compParts);
                if (impulse <= 0 || debrisMassKg <= 0 || primaryMassKg <= 0)
                    continue;

                var offsetInertial = attitude.Rotate(
                    CraftAssembly.AssemblyToBodyPosition(ComputeComLocal(compParts) - parentCom));
                var dir = offsetInertial.SqrMagnitude > 1e-12
                    ? offsetInertial.Normalized
                    : (stateA.Position.Magnitude > 1e-9 ? stateA.Position.Normalized : Vec3.UnitX);

                // Plan 1380: an undock pushes along the port's own axis (assembly frame), signed to point from the kept side to the leaving piece.
                if (ejectionAxisAssemblyById is not null)
                {
                    foreach (var p in compParts)
                    {
                        if (!ejectionAxisAssemblyById.TryGetValue(p.PartInstanceId, out var axisAsm))
                            continue;
                        var axisWorld = attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(axisAsm));
                        if (axisWorld.SqrMagnitude > 1e-12)
                        {
                            axisWorld = axisWorld.Normalized;
                            dir = Vec3.Dot(axisWorld, dir) >= 0 ? axisWorld : axisWorld * -1.0;
                        }
                        break;
                    }
                }

                newVessels[i] = (indices, new StateVector(state.Position, state.Velocity + dir * (impulse / debrisMassKg)), compParts);
                primaryDv -= dir * (impulse / primaryMassKg);

                // Plan 608 [H]: the push acts at the decoupler, so it turns the piece by lever x impulse over its scalar inertia (the original applies
                // the force at the decoupler's own point; the scalar inertia is this project's simplification). A decoupler on the piece's axis gives none.
                // Plan 639: the inertia has each part's own shape term (extents) as the in-flight debris step has. Without it a long booster counted as a
                // point at its centre and the light decoupler beside it as the whole inertia: a 7.7 t Thumper spun at tens of rad/s. The parts' masses are the live ones (propellant in).
                var pieceCom = ComputeComLocal(compParts);
                var inertia = MomentOfInertia.Compute(compParts, pieceCom, partExtentsByPartName);
                if (inertia > 1e-6)
                {
                    var dirBody = attitude.Inverse.Rotate(dir);
                    var angularImpulse = Vec3.Zero;
                    foreach (var p in compParts)
                    {
                        if (!ejectionImpulseByDecouplerId.TryGetValue(p.PartInstanceId, out var jd) || jd <= 0)
                            continue;
                        var lever = CraftAssembly.AssemblyToBodyPosition(p.LocalPose.Position - pieceCom);
                        angularImpulse += Vec3.Cross(lever, dirBody * jd);
                    }
                    pieceOmega[i] += angularImpulse / inertia;
                }
            }

            var (pIdx, pState, pParts) = newVessels[0];
            newVessels[0] = (pIdx, new StateVector(pState.Position, pState.Velocity + primaryDv), pParts);
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ds.states", ref lapDs);
        // Plan 401: which debris piece each part went to, and which parts stayed, built once; the four partitions below searched every piece's part list for every id (600 ids x 40 pieces).
        var primaryPartIdSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var idx in newVessels[0].Indices)
            primaryPartIdSet.Add(parts[idx].PartInstanceId);
        var debrisPieceOf = new Dictionary<string, int>(parts.Count, StringComparer.Ordinal);
        for (var i = 1; i < newVessels.Count; i++)
        {
            foreach (var idx in newVessels[i].Indices)
                debrisPieceOf[parts[idx].PartInstanceId] = i - 1;
        }

        // Update primary vessel (root component)
        var (primaryIndices, primaryState, primaryParts) = newVessels[0];
        var primaryEl = TwoBody.ElementsFromState(mu, primaryState, epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
        var primaryRails = new RailsVessel(vessel.DominantBodyId, primaryEl, vessel.UniversalTime, vessel.Name);
        var primaryNames = primaryIndices.Select(i => parts[i].PartName).ToList();

        // Split inventory by tank owner (Phase C)
        var primaryInv = parent.Inventory;
        var debrisInvs = new ResourceInventory[newVessels.Count - 1];
        if (parent.Inventory is not null)
        {
            var primaryPartIds = new HashSet<string>(primaryIndices.Select(i => parts[i].PartInstanceId), StringComparer.Ordinal);
            var debrisPartIds = new HashSet<string>[newVessels.Count - 1];
            for (var i = 1; i < newVessels.Count; i++)
                debrisPartIds[i - 1] = new HashSet<string>(newVessels[i].Indices.Select(idx => parts[idx].PartInstanceId), StringComparer.Ordinal);

            var primaryTanks = new List<ResourceTank>();
            var debrisTanks = new List<ResourceTank>[newVessels.Count - 1];
            for (var i = 0; i < debrisTanks.Length; i++)
                debrisTanks[i] = new List<ResourceTank>();

            foreach (var tank in parent.Inventory.Tanks)
            {
                var owner = tank.OwnerPartInstanceId;
                if (owner is not null && primaryPartIds.Contains(owner))
                {
                    primaryTanks.Add(tank);
                }
                else
                {
                    var assigned = false;
                    for (var d = 0; d < debrisPartIds.Length; d++)
                    {
                        if (owner is not null && debrisPartIds[d].Contains(owner))
                        {
                            debrisTanks[d].Add(tank);
                            assigned = true;
                            break;
                        }
                    }
                    // Tanks without ownership or unmatched go to primary (fallback)
                    if (!assigned)
                        primaryTanks.Add(tank);
                }
            }

            // Split dry mass: by catalogue when available (plan 062), else by part count.
            double primaryDryMass;
            if (dryMassByPartId is { Count: > 0 })
            {
                primaryDryMass = 0;
                foreach (var idx in primaryIndices)
                {
                    var pid = parts[idx].PartInstanceId;
                    if (dryMassByPartId.TryGetValue(pid, out var dm))
                        primaryDryMass += dm;
                }
                if (primaryDryMass <= 0) primaryDryMass = parent.Inventory.DryMassKg;
            }
            else
            {
                var totalParts = parts.Count;
                primaryDryMass = parent.Inventory.DryMassKg * primaryIndices.Count / totalParts;
                if (primaryDryMass <= 0) primaryDryMass = parent.Inventory.DryMassKg;
            }

            primaryInv = new ResourceInventory(primaryDryMass, primaryTanks, parent.Inventory.CurrentStage);

            for (var d = 0; d < debrisTanks.Length; d++)
            {
                double debrisDryMass;
                if (dryMassByPartId is { Count: > 0 })
                {
                    debrisDryMass = 0;
                    foreach (var idx in newVessels[d + 1].Indices)
                    {
                        var pid = parts[idx].PartInstanceId;
                        if (dryMassByPartId.TryGetValue(pid, out var dm))
                            debrisDryMass += dm;
                    }
                    if (debrisDryMass <= 0) debrisDryMass = 0.001;
                }
                else
                {
                    debrisDryMass = parent.Inventory.DryMassKg * newVessels[d + 1].Indices.Count / parts.Count;
                    if (debrisDryMass <= 0) debrisDryMass = 0.001;
                }
                debrisInvs[d] = new ResourceInventory(debrisDryMass, debrisTanks[d], parent.Inventory.CurrentStage);
            }
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ds.inventory", ref lapDs);
        // Partition activated part ids (plan 046 Phase A)
        HashSet<string>? primaryActivated = null;
        var debrisActivated = new HashSet<string>?[newVessels.Count - 1];
        if (parent.ActivatedPartIds is { Count: > 0 })
        {
            var primaryActivatedSet = new HashSet<string>(StringComparer.Ordinal);
            var debrisActivatedSets = new HashSet<string>[newVessels.Count - 1];
            for (var i = 0; i < debrisActivatedSets.Length; i++)
                debrisActivatedSets[i] = new HashSet<string>(StringComparer.Ordinal);

            foreach (var id in parent.ActivatedPartIds)
            {
                if (primaryPartIdSet.Contains(id))
                    primaryActivatedSet.Add(id);
                else if (debrisPieceOf.TryGetValue(id, out var piece))
                    debrisActivatedSets[piece].Add(id);
            }

            primaryActivated = primaryActivatedSet.Count > 0 ? primaryActivatedSet : null;
            for (var i = 0; i < debrisActivatedSets.Length; i++)
                debrisActivated[i] = debrisActivatedSets[i].Count > 0 ? debrisActivatedSets[i] : null;
        }

        // Partition parachute states (plan 051 Block 3)
        var primaryParachuteStates = (Dictionary<string, Craft.ParachuteState>?)null;
        var debrisParachuteStates = new Dictionary<string, Craft.ParachuteState>?[newVessels.Count - 1];
        if (parent.ParachuteStates is { Count: > 0 })
        {
            var primaryChuteDict = new Dictionary<string, Craft.ParachuteState>(StringComparer.Ordinal);
            var debrisChuteDict = new Dictionary<string, Craft.ParachuteState>?[newVessels.Count - 1];

            foreach (var id in parent.ParachuteStates.Keys)
            {
                if (primaryPartIdSet.Contains(id))
                    primaryChuteDict[id] = parent.ParachuteStates[id];
                else if (debrisPieceOf.TryGetValue(id, out var piece))
                    (debrisChuteDict[piece] ??= new Dictionary<string, Craft.ParachuteState>(StringComparer.Ordinal))[id] = parent.ParachuteStates[id];
            }

            primaryParachuteStates = primaryChuteDict.Count > 0 ? primaryChuteDict : null;
            debrisParachuteStates = debrisChuteDict;
        }

        // Partition part temperatures (plan 070 Block 4)
        var primaryPartTemperatures = (Dictionary<string, double>?)null;
        var debrisPartTemperatures = new Dictionary<string, double>?[newVessels.Count - 1];
        if (parent.PartTemperatures is { Count: > 0 })
        {
            var primaryTempDict = new Dictionary<string, double>(StringComparer.Ordinal);
            var debrisTempDict = new Dictionary<string, double>?[newVessels.Count - 1];

            foreach (var (id, temperature) in parent.PartTemperatures)
            {
                if (primaryPartIdSet.Contains(id))
                    primaryTempDict[id] = temperature;
                else if (debrisPieceOf.TryGetValue(id, out var piece))
                    (debrisTempDict[piece] ??= new Dictionary<string, double>(StringComparer.Ordinal))[id] = temperature;
            }

            primaryPartTemperatures = primaryTempDict.Count > 0 ? primaryTempDict : null;
            debrisPartTemperatures = debrisTempDict;
        }

        // Partition crew occupants (plan 071a)
        var primaryCrew = (Dictionary<string, IReadOnlyList<string>>?)null;
        var debrisCrew = new Dictionary<string, IReadOnlyList<string>>?[newVessels.Count - 1];
        if (parent.Crew is { Count: > 0 })
        {
            var primaryCrewDict = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var debrisCrewDict = new Dictionary<string, IReadOnlyList<string>>?[newVessels.Count - 1];

            foreach (var (partId, crewNames) in parent.Crew)
            {
                if (primaryPartIdSet.Contains(partId))
                    primaryCrewDict[partId] = crewNames;
                else if (debrisPieceOf.TryGetValue(partId, out var piece))
                    (debrisCrewDict[piece] ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))[partId] = crewNames;
            }

            primaryCrew = primaryCrewDict.Count > 0 ? primaryCrewDict : null;
            debrisCrew = debrisCrewDict;
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ds.partitions", ref lapDs);
        _vessels[vesselIndex] = new WorldVessel(primaryRails, primaryInv, primaryNames,
            parent.Sit, primaryParts, attitude, OnRails: parent.OnRails, ActivatedPartIds: primaryActivated,
            ParachuteStates: primaryParachuteStates, PartTemperatures: primaryPartTemperatures,
            Crew: primaryCrew, Kind: parent.Kind, Pid: parent.Pid,
            ThrustLimits: KeepForParts(parent.ThrustLimits, primaryParts), ControlPartId: KeepControlPart(parent.ControlPartId, primaryParts),
            DeployStates: KeepForParts(parent.DeployStates, primaryParts),
            EngineModes: KeepForParts(parent.EngineModes, primaryParts),
            EngineAutoSwitch: KeepForParts(parent.EngineAutoSwitch, primaryParts),
            LightStates: KeepForParts(parent.LightStates, primaryParts),
            ConverterStates: KeepForConverterParts(parent.ConverterStates, primaryParts),
            HibernationStates: KeepForParts(parent.HibernationStates, primaryParts),
            HibernateOnWarp: KeepForParts(parent.HibernateOnWarp, primaryParts),
            ScienceStates: KeepForParts(parent.ScienceStates, primaryParts),
            ExternalModuleStates: KeepForParts(parent.ExternalModuleStates, primaryParts),
            BrokenParts: KeepForParts(parent.BrokenParts, primaryParts),
            ServoStates: KeepForParts(parent.ServoStates, primaryParts),
            InventoryStates: KeepForParts(parent.InventoryStates, primaryParts),
            SelectedVariants: KeepForParts(parent.SelectedVariants, primaryParts),
            WheelSteerEnabled: KeepForParts(parent.WheelSteerEnabled, primaryParts),
            WheelSteerInvert: KeepForParts(parent.WheelSteerInvert, primaryParts),
            WheelSteerAutoAdjust: KeepForParts(parent.WheelSteerAutoAdjust, primaryParts),
            GrappleFreePivot: KeepForParts(parent.GrappleFreePivot, primaryParts),
            PanelAngles: KeepForParts(parent.PanelAngles, primaryParts),
            CoreEnergies: KeepForParts(parent.CoreEnergies, primaryParts),
            LaunchSite: parent.LaunchSite,
            DockedNames: DockedNamesFor(primaryParts), ActionAssignmentsByPart: KeepForParts(parent.ActionAssignmentsByPart, primaryParts), ActionGroups: parent.ActionGroups,
            PartSkinTemperatures: KeepForParts(parent.PartSkinTemperatures, primaryParts),
            AngularVelocity: parent.AngularVelocity);

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ds.primary-vessel", ref lapDs);
        // Create debris vessels
        var debrisCount = 0;
        for (var i = 1; i < newVessels.Count; i++)
        {
            var (indices, state, compParts) = newVessels[i];
            var el = TwoBody.ElementsFromState(mu, state, epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
            var name = (vessel.Name ?? "Vessel") + "-debris";
            if (pieceNameByCutPartId is not null)
            {
                foreach (var cp in compParts)
                {
                    if (pieceNameByCutPartId.TryGetValue(cp.PartInstanceId, out var recorded)
                        && !string.IsNullOrWhiteSpace(recorded))
                    {
                        name = recorded;
                        break;
                    }
                }
            }
            var rails = new RailsVessel(vessel.DominantBodyId, el, vessel.UniversalTime, name);
            var names = indices.Select(idx => parts[idx].PartName).ToList();

            AddStamped(new WorldVessel(rails, debrisInvs[i - 1], names, parent.Sit, compParts,
                attitude, OnRails: parent.OnRails, ActivatedPartIds: debrisActivated[i - 1],
                ParachuteStates: debrisParachuteStates[i - 1], PartTemperatures: debrisPartTemperatures[i - 1],
                Throttle: debrisActivated[i - 1] is not null ? parent.Throttle : null, // plan 677: a piece with a lit engine keeps the throttle it was left at
                Crew: debrisCrew[i - 1], Kind: parent.Kind,
                ThrustLimits: KeepForParts(parent.ThrustLimits, compParts), ControlPartId: KeepControlPart(parent.ControlPartId, compParts),
                DeployStates: KeepForParts(parent.DeployStates, compParts),
                EngineModes: KeepForParts(parent.EngineModes, compParts),
                EngineAutoSwitch: KeepForParts(parent.EngineAutoSwitch, compParts),
                LightStates: KeepForParts(parent.LightStates, compParts),
                ConverterStates: KeepForConverterParts(parent.ConverterStates, compParts),
                HibernationStates: KeepForParts(parent.HibernationStates, compParts),
                HibernateOnWarp: KeepForParts(parent.HibernateOnWarp, compParts),
                ScienceStates: KeepForParts(parent.ScienceStates, compParts),
                ExternalModuleStates: KeepForParts(parent.ExternalModuleStates, compParts),
                BrokenParts: KeepForParts(parent.BrokenParts, compParts),
                ServoStates: KeepForParts(parent.ServoStates, compParts),
                InventoryStates: KeepForParts(parent.InventoryStates, compParts),
                SelectedVariants: KeepForParts(parent.SelectedVariants, compParts),
                WheelSteerEnabled: KeepForParts(parent.WheelSteerEnabled, compParts),
                WheelSteerInvert: KeepForParts(parent.WheelSteerInvert, compParts),
                WheelSteerAutoAdjust: KeepForParts(parent.WheelSteerAutoAdjust, compParts),
                GrappleFreePivot: KeepForParts(parent.GrappleFreePivot, compParts),
                PanelAngles: KeepForParts(parent.PanelAngles, compParts),
                CoreEnergies: KeepForParts(parent.CoreEnergies, compParts),
                DockedNames: DockedNamesFor(compParts), ActionAssignmentsByPart: KeepForParts(parent.ActionAssignmentsByPart, compParts), ActionGroups: parent.ActionGroups,
                PartSkinTemperatures: KeepForParts(parent.PartSkinTemperatures, compParts),
                AngularVelocity: pieceOmega[i].SqrMagnitude > 0 ? pieceOmega[i] : null));
            debrisCount++;
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ds.debris-vessels", ref lapDs);

        return debrisCount;
    }

    /// <summary>
    /// Plan 1070: a capsule lets its cradle (<c>PartCradle</c>) go. The cradle becomes a debris vessel of its own, appended at the end: one part, the capsule's part with
    /// <see cref="CraftAssemblyPart.CradleOnly"/> set and the id <c>&lt;capsule id&gt;-cradle</c>, <paramref name="cradleMassKg"/> of dry mass and no tanks, at the capsule part's place with the vessel's
    /// velocity (and its turning) plus <paramref name="driftMetresPerSecond"/> along the part's own -Y (down the stack). The parent keeps its state but for the reaction of that push
    /// (momentum is conserved). The parent's part list, mass and centre of mass are the caller's to change (<c>CradleReleased</c>, the lighter part), as for a dropped fairing.
    /// </summary>
    /// <returns>The index of the new debris vessel, or -1 when the part is not on the vessel, has released already, or weighs no more than the cradle.</returns>
    public int AddCradleDebris(int vesselIndex, string capsulePartId, double cradleMassKg, double driftMetresPerSecond) =>
        AddReleasedDebris(vesselIndex, capsulePartId, cradleMassKg, new Vec3(0, -1, 0), driftMetresPerSecond, "-cradle",
            p => p.CradleReleased is true || p.CradleOnly is true || p.JettisonOnly is not null,
            p => p with { CradleReleased = null, CradleOnly = true });

    /// <summary>
    /// Plan 1534: a part lets go of named model objects (<see cref="Periapsis.Data.Parts.Modules.ObjectJettisonSpec"/>): they become a debris vessel of its own, as a cradle does (<see cref="AddCradleDebris"/>): one part, the
    /// part with <see cref="CraftAssemblyPart.JettisonOnly"/> set to the object names and the id <c>&lt;part id&gt;-jettison</c>, <paramref name="massKg"/> of dry mass, pushed at <paramref name="speedMetresPerSecond"/>
    /// along <paramref name="directionLocal"/> (the part's own frame, assembly axes). The parent's part list and mass are the caller's to change. Returns the new vessel's index, or -1.
    /// </summary>
    public int AddObjectDebris(int vesselIndex, string partId, string objectNames, double massKg, Vec3 directionLocal, double speedMetresPerSecond) =>
        AddReleasedDebris(vesselIndex, partId, massKg, directionLocal, speedMetresPerSecond, "-jettison",
            p => p.JettisonedObjects is not null || p.JettisonOnly is not null || p.CradleOnly is true,
            p => p with { JettisonedObjects = null, JettisonOnly = objectNames });

    private int AddReleasedDebris(int vesselIndex, string capsulePartId, double cradleMassKg, Vec3 directionLocal, double driftMetresPerSecond, string idSuffix,
        Func<CraftAssemblyPart, bool> blocked, Func<CraftAssemblyPart, CraftAssemblyPart> mark)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            return -1;
        var parent = _vessels[vesselIndex];
        if (parent.AssemblyParts is not { Count: > 0 } parts || cradleMassKg <= 0)
            return -1;
        CraftAssemblyPart? found = null;
        foreach (var p in parts)
            if (string.Equals(p.PartInstanceId, capsulePartId, StringComparison.Ordinal)) { found = p; break; }
        if (found is not { } part || blocked(part) || part.MassKg is not { } partKg || partKg <= cradleMassKg)
            return -1;

        var vessel = AlignToUt(parent.Vessel, UniversalTime);
        var mu = FindMu(vessel.DominantBodyId);
        var stateA = vessel.RelativeState(mu);
        var attitude = parent.Attitude ?? Quat.Identity;
        var debrisPart = mark(part with
        {
            PartInstanceId = part.PartInstanceId + idSuffix, MassKg = cradleMassKg, Stage = null, ParentInstanceId = null, AttachLinks = null,
            FuelLineTargetInstanceId = null, StrutTargetInstanceId = null, Fairing = null, LinkedMesh = null, CoMOffset = null, Flag = null, FlagShown = null, FlagMirrored = null,
            CrewMassKg = 0.0, ExternalMassKg = 0.0, CrossFeed = null, KeptModules = null, ShroudHidden = null,
        });
        var omega = parent.AngularVelocity ?? Vec3.Zero;
        var offsetBody = CraftAssembly.AssemblyToBodyPosition(debrisPart.LocalPose.Position - ComputeComLocal(parts));
        var dirLen = directionLocal.Magnitude;
        var down = attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Rotation.Rotate(dirLen > 1e-9 ? directionLocal * (1.0 / dirLen) : new Vec3(0, -1, 0))));
        var velocity = stateA.Velocity + (omega.SqrMagnitude > 0 ? attitude.Rotate(Vec3.Cross(omega, offsetBody)) : Vec3.Zero) + down * driftMetresPerSecond;
        var state = new StateVector(stateA.Position + attitude.Rotate(offsetBody), velocity);
        var el = TwoBody.ElementsFromState(mu, state, epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
        var rails = new RailsVessel(vessel.DominantBodyId, el, vessel.UniversalTime, (vessel.Name ?? "Vessel") + "-debris");
        var inventory = new ResourceInventory(cradleMassKg, new List<ResourceTank>(), parent.Inventory?.CurrentStage ?? 0);
        AddStamped(new WorldVessel(rails, inventory, new[] { part.PartName }, parent.Sit, new[] { debrisPart },
            attitude, OnRails: parent.OnRails, Kind: parent.Kind, AngularVelocity: omega.SqrMagnitude > 0 ? omega : null));

        // The reaction on what is left: the cradle's momentum, over the mass that stays.
        var stays = (parent.Inventory?.TotalMassKg ?? partKg) - cradleMassKg;
        if (stays > 0)
        {
            var back = new StateVector(stateA.Position, stateA.Velocity - down * (driftMetresPerSecond * cradleMassKg / stays));
            var pel = TwoBody.ElementsFromState(mu, back, epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
            _vessels[vesselIndex] = parent with { Vessel = new RailsVessel(vessel.DominantBodyId, pel, vessel.UniversalTime, vessel.Name) };
        }
        return _vessels.Count - 1;
    }

    /// <summary>
    /// Plan 1942: a free-floating single-part vessel made beside a part of <paramref name="sourceVesselIndex"/>: its state is that part's point moved by
    /// <paramref name="offsetAssemblyMetres"/> (in the source's assembly frame), with the source's velocity and spin there, so it falls the way debris does
    /// (the bubble unpacks it when it is near, and it comes to rest on the ground). Its own part is the item, with its mass. Returns the index of the new
    /// vessel, or -1 when the source or the part is unknown.
    /// </summary>
    public int AddDroppedPart(int sourceVesselIndex, string sourcePartInstanceId, Vec3 offsetAssemblyMetres, string vesselName, string partName,
        string partId, double massKg, string? typeName, Quat? rotationInSourcePart = null, System.Func<Vec3, Quat, double>? restRadiusAt = null,
        StateVector? sourceState = null, Quat? sourceAttitude = null)
    {
        if (sourceVesselIndex < 0 || sourceVesselIndex >= _vessels.Count || massKg <= 0)
            return -1;
        var source = _vessels[sourceVesselIndex];
        if (source.AssemblyParts is not { Count: > 0 } parts)
            return -1;
        CraftAssemblyPart? anchor = null;
        foreach (var p in parts)
        {
            if (string.Equals(p.PartInstanceId, sourcePartInstanceId, StringComparison.Ordinal))
            {
                anchor = p;
                break;
            }
        }
        if (anchor is not { } at)
            return -1;

        var vessel = AlignToUt(source.Vessel, UniversalTime);
        var mu = FindMu(vessel.DominantBodyId);
        // Plan 1943: a live primary's state is its physics state (the World's rails record of a landed craft is stale), when the caller gives it.
        var stateA = sourceState ?? vessel.RelativeState(mu);
        // A live primary's attitude is the session's (a person who turned has the World's record of it still at the facing it had when it last settled): the caller gives it.
        var attitude = sourceAttitude ?? source.Attitude ?? Quat.Identity;
        var omega = source.AngularVelocity ?? Vec3.Zero;
        var offsetBody = CraftAssembly.AssemblyToBodyPosition(at.LocalPose.Position + offsetAssemblyMetres - ComputeComLocal(parts));
        var position = stateA.Position + attitude.Rotate(offsetBody);
        // Plan 1943: the item's turn, from the source part's frame (the stand-in's relative rotation, composed with the anchor part's own pose) into the
        // body frame by the assembly basis, the same change of frame a part's own rotation takes (a conjugation, so the turn stays proper).
        var itemAttitude = attitude;
        if (rotationInSourcePart is { } rel)
        {
            var assemblyTurn = at.LocalPose.Rotation * rel;
            var basis = CraftAssembly.AssemblyToBodyBasis;
            itemAttitude = attitude * (basis * CraftAssembly.MirrorRotation(assemblyTurn) * basis.Conjugate);
        }
        // Plan 1943: never below the rest radius (the ground under it plus the item's own clearance): an item that starts inside the ground is lifted to it.
        if (restRadiusAt is not null && position.Magnitude > 0)
        {
            var rest = restRadiusAt(position, itemAttitude);
            if (position.Magnitude < rest)
                position = position.Normalized * rest;
        }
        var velocity = stateA.Velocity + (omega.SqrMagnitude > 0 ? attitude.Rotate(Vec3.Cross(omega, offsetBody)) : Vec3.Zero);
        // Plan 1943: the item's state is kept as it was made (LastDroppedItemState: the session holds a falling item in its bubble from it). A state with no
        // orbit to store (a fall straight down at the ground: zero angular momentum, or a near-radial bound state) keeps the source's orbit on rails, since
        // the bubble reads the item's state from the session, not from its rails, while it is near.
        LastDroppedItemState = new StateVector(position, velocity);
        RailsVessel rails;
        try
        {
            var el = TwoBody.ElementsFromState(mu, new StateVector(position, velocity), epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
            rails = new RailsVessel(vessel.DominantBodyId, el, vessel.UniversalTime, vesselName);
        }
        catch (ArgumentException)
        {
            rails = new RailsVessel(vessel.DominantBodyId, vessel.Elements, vessel.UniversalTime, vesselName);
        }
        var item = new CraftAssemblyPart(partId, partName, new Pose(Vec3.Zero, Quat.Identity), massKg);
        AddStamped(new WorldVessel(rails, new ResourceInventory(massKg), new[] { partName }, Sit: null, new[] { item },
            itemAttitude, OnRails: source.OnRails, Kind: VesselKind.Craft, TypeName: typeName, AngularVelocity: omega.SqrMagnitude > 0 ? omega : null));
        return _vessels.Count - 1;
    }

    /// <summary>
    /// Plan 1943: the state (relative to the dominant body, inertial) that the last <see cref="AddDroppedPart"/> gave its item. Null before any.
    /// </summary>
    public StateVector? LastDroppedItemState { get; private set; }

    /// <summary>
    /// Plan 1943: vessel <paramref name="vesselIndex"/>'s position and velocity relative to its dominant body at the world's time (a rails vessel propagated to
    /// now). Null for an unknown index. Reads only.
    /// </summary>
    public StateVector? RelativeStateNow(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            return null;
        var vessel = AlignToUt(_vessels[vesselIndex].Vessel, UniversalTime);
        return vessel.RelativeState(FindMu(vessel.DominantBodyId));
    }

    /// <summary>
    /// Remove a set of parts from a vessel and split what remains into connected pieces (plan 062 §C).
    /// Destroyed parts are dropped entirely — their children become orphans that start new components.
    /// The primary piece is the root's surviving component, or (if the root was destroyed) the heaviest
    /// surviving component by catalogue dry mass.
    /// Returns the number of debris pieces created (0 if nothing was removed or nothing survived).
    /// </summary>
    /// <param name="partIdsToRemove">Part instance ids to destroy and remove.</param>
    /// <param name="dryMassByPartId">
    /// Catalogue dry mass (kg) keyed by part instance id. Used to pick the primary piece when the
    /// root is destroyed, and to set each piece's dry mass. Falls back to part-count share when absent.
    /// </param>
    /// <param name="severedChildIds">
    /// Plan 729: the parts whose attachment to their parent breaks (the part stays, and starts a new piece with everything that hangs on it). Null or empty: none.
    /// </param>
    /// <param name="angularVelocityBody">
    /// Plan 729: the vessel's turning rate (rad/s, body frame) at the split. Every piece then moves with <c>v + omega x r</c> at its own centre of mass and keeps the rate
    /// (as <see cref="DecouplerSplit"/> does, plan 608). Null: every piece takes the vessel's velocity, as before.
    /// </param>
    /// <param name="commandPartIds">
    /// Plan 729: the ids of the parts that command the vessel. When given, the controlled piece is the heaviest one that holds a command part (the heaviest of all when none does),
    /// so control stays with a cockpit that survives and the camera, which follows the controlled piece, goes to the largest one when it does not. Null: the legacy rule (the root's piece).
    /// </param>
    public int RemoveParts(
        int vesselIndex,
        IEnumerable<string> partIdsToRemove,
        IReadOnlyDictionary<string, double>? dryMassByPartId = null,
        IReadOnlyCollection<string>? severedChildIds = null,
        Vec3? angularVelocityBody = null,
        IReadOnlySet<string>? commandPartIds = null)
    {
        if (vesselIndex < 0 || vesselIndex >= _vessels.Count)
            return 0;
        if (partIdsToRemove is null)
            return 0;

        var removeSet = new HashSet<string>(partIdsToRemove, StringComparer.Ordinal);
        var severed = severedChildIds is { Count: > 0 } ? new HashSet<string>(severedChildIds, StringComparer.Ordinal) : null;
        if (removeSet.Count == 0 && severed is null)
            return 0;

        var parent = _vessels[vesselIndex];
        var parts = parent.AssemblyParts;
        if (parts is null || parts.Count == 0)
            return 0;

        // Plan 336: the fuel lines and struts that reach a destroyed part go with it.
        CompoundLinkRules.ExtendRemoval(parts, removeSet);

        // If all parts are destroyed, clear the vessel's parts and inventory but keep the
        // vessel record so indices do not shift (plan 062 review finding).
        // All crew aboard are marked Lost (plan 071a).
        if (removeSet.Count >= parts.Count)
        {
            var lostAll = new List<string>();
            if (parent.Crew is { Count: > 0 })
            {
                foreach (var crewList in parent.Crew.Values)
                {
                    foreach (var name in crewList)
                    {
                        if (LoseCrewMember(name))
                            lostAll.Add(name);
                    }
                }
            }
            LastLostCrew = lostAll;

            var emptyParts = Array.Empty<CraftAssemblyPart>();
            var emptyInv = new ResourceInventory(0.001, Array.Empty<ResourceTank>(), parent.Inventory?.CurrentStage ?? 0);
            _vessels[vesselIndex] = new WorldVessel(parent.Vessel, emptyInv, Array.Empty<string>(),
                parent.Sit, emptyParts, parent.Attitude, OnRails: parent.OnRails, LaunchSite: parent.LaunchSite, Pid: parent.Pid);
            return 0;
        }

        // Build children map, excluding removed parts.
        var survivingParts = new List<CraftAssemblyPart>();
        var idToNewIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
        {
            if (!removeSet.Contains(parts[i].PartInstanceId))
            {
                idToNewIndex[parts[i].PartInstanceId] = survivingParts.Count;
                survivingParts.Add(parts[i]);
            }
        }

        if (survivingParts.Count == 0)
        {
            var emptyParts = Array.Empty<CraftAssemblyPart>();
            var emptyInv = new ResourceInventory(0.001, Array.Empty<ResourceTank>(), parent.Inventory?.CurrentStage ?? 0);
            _vessels[vesselIndex] = new WorldVessel(parent.Vessel, emptyInv, Array.Empty<string>(),
                parent.Sit, emptyParts, parent.Attitude, OnRails: parent.OnRails, LaunchSite: parent.LaunchSite, Pid: parent.Pid);
            return 0;
        }

        // Build children map for surviving parts.
        var children = new Dictionary<int, List<int>>();
        var rootIndex = -1;
        for (var i = 0; i < survivingParts.Count; i++)
        {
            var parentId = survivingParts[i].ParentInstanceId;
            if (string.IsNullOrEmpty(parentId) || !idToNewIndex.TryGetValue(parentId, out var pi)
                || (severed is not null && severed.Contains(survivingParts[i].PartInstanceId)))
            {
                // This part has no surviving parent (or its joint broke) — it becomes a root.
                // The first such part is the primary root.
                if (rootIndex < 0)
                    rootIndex = i;
                // Don't add to any parent's children list.
                continue;
            }
            if (!children.TryGetValue(pi, out var list))
            {
                list = new List<int>();
                children[pi] = list;
            }
            list.Add(i);
        }

        // If no root was found (all parts had surviving parents), use index 0.
        if (rootIndex < 0)
            rootIndex = 0;

        // Find connected components via BFS from each root.
        var visited = new bool[survivingParts.Count];
        var components = new List<List<int>>();

        void Bfs(int start, List<int> component)
        {
            var queue = new Queue<int>();
            queue.Enqueue(start);
            visited[start] = true;
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                component.Add(node);
                if (children.TryGetValue(node, out var kids))
                {
                    foreach (var child in kids)
                    {
                        if (!visited[child])
                        {
                            visited[child] = true;
                            queue.Enqueue(child);
                        }
                    }
                }
            }
        }

        // Root component first.
        var rootComponent = new List<int>();
        Bfs(rootIndex, rootComponent);
        components.Add(rootComponent);

        // Then any remaining components (orphans whose parent was destroyed).
        for (var i = 0; i < survivingParts.Count; i++)
        {
            if (!visited[i])
            {
                var component = new List<int>();
                Bfs(i, component);
                components.Add(component);
            }
        }

        if (components.Count == 0)
            return 0;

        // Plan 336: a line whose two ends are on different pieces is gone.
        foreach (var component in components)
            CompoundLinkRules.PruneComponent(survivingParts, component);

        // Determine primary piece: root's component, or heaviest by catalogue dry mass.
        var rootSurvived = !removeSet.Contains(parts[0].PartInstanceId);
        int primaryComponentIndex;
        if (commandPartIds is not null)
        {
            // Plan 729: the heaviest piece that still holds a command part; the heaviest of all when none does.
            primaryComponentIndex = 0;
            var bestMass = -1.0;
            var bestHasCommand = false;
            for (var c = 0; c < components.Count; c++)
            {
                var mass = 0.0;
                var hasCommand = false;
                foreach (var idx in components[c])
                {
                    var pid = survivingParts[idx].PartInstanceId;
                    mass += dryMassByPartId is not null && dryMassByPartId.TryGetValue(pid, out var dm) ? dm : survivingParts[idx].MassKg ?? 0;
                    hasCommand |= commandPartIds.Contains(pid);
                }
                if ((hasCommand && !bestHasCommand) || (hasCommand == bestHasCommand && mass > bestMass + 1e-9))
                {
                    bestHasCommand = hasCommand;
                    bestMass = mass;
                    primaryComponentIndex = c;
                }
            }
        }
        else if (rootSurvived)
        {
            primaryComponentIndex = 0;
        }
        else
        {
            // Pick the heaviest component by catalogue dry mass.
            primaryComponentIndex = 0;
            var maxMass = -1.0;
            for (var c = 0; c < components.Count; c++)
            {
                var mass = 0.0;
                foreach (var idx in components[c])
                {
                    var pid = survivingParts[idx].PartInstanceId;
                    if (dryMassByPartId is not null && dryMassByPartId.TryGetValue(pid, out var dm))
                        mass += dm;
                    else
                        mass += survivingParts[idx].MassKg ?? 0;
                }
                if (mass > maxMass || (System.Math.Abs(mass - maxMass) < 1e-9 && c < primaryComponentIndex))
                {
                    maxMass = mass;
                    primaryComponentIndex = c;
                }
            }
        }

        // Compute new states for all components (same logic as DecouplerSplit).
        var vessel = AlignToUt(parent.Vessel, UniversalTime);
        var mu = FindMu(vessel.DominantBodyId);
        var stateA = vessel.RelativeState(mu);
        var attitude = parent.Attitude ?? Quat.Identity;

        var newVessels = new List<(List<int> Indices, StateVector State, IReadOnlyList<CraftAssemblyPart> Parts)>();
        foreach (var component in components)
        {
            var compParts = new List<CraftAssemblyPart>(component.Count);
            foreach (var idx in component)
                compParts.Add(survivingParts[idx]);

            var compCom = ComputeComLocal(compParts);
            var parentCom = ComputeComLocal(parts);
            var offsetAssembly = compCom - parentCom;
            var offsetBody = CraftAssembly.AssemblyToBodyPosition(offsetAssembly);
            var offsetInertial = attitude.Rotate(offsetBody);
            var pos = stateA.Position + offsetInertial;
            // Plan 729: a piece away from the centre of mass moves with v + omega x r (the plan 608 rule), and keeps the rate.
            var velocity = angularVelocityBody is { } omegaBody && omegaBody.SqrMagnitude > 0
                ? stateA.Velocity + attitude.Rotate(Vec3.Cross(omegaBody, offsetBody))
                : stateA.Velocity;
            var state = new StateVector(pos, velocity);

            newVessels.Add((component, state, compParts));
        }

        // Reorder so primary is first.
        if (primaryComponentIndex != 0)
        {
            var temp = newVessels[0];
            newVessels[0] = newVessels[primaryComponentIndex];
            newVessels[primaryComponentIndex] = temp;
        }

        // Update primary vessel.
        var (primaryIndices, primaryState, primaryParts) = newVessels[0];
        var primaryEl = TwoBody.ElementsFromState(mu, primaryState, epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
        var primaryRails = new RailsVessel(vessel.DominantBodyId, primaryEl, vessel.UniversalTime, vessel.Name);
        var primaryNames = primaryIndices.Select(i => survivingParts[i].PartName).ToList();

        // Split inventory: tanks owned by destroyed parts are dropped.
        var primaryInv = parent.Inventory;
        var debrisInvs = new ResourceInventory[newVessels.Count - 1];
        if (parent.Inventory is not null)
        {
            var primaryPartIds = new HashSet<string>(primaryIndices.Select(i => survivingParts[i].PartInstanceId), StringComparer.Ordinal);
            var debrisPartIds = new HashSet<string>[newVessels.Count - 1];
            for (var i = 1; i < newVessels.Count; i++)
                debrisPartIds[i - 1] = new HashSet<string>(newVessels[i].Indices.Select(idx => survivingParts[idx].PartInstanceId), StringComparer.Ordinal);

            var primaryTanks = new List<ResourceTank>();
            var debrisTanks = new List<ResourceTank>[newVessels.Count - 1];
            for (var i = 0; i < debrisTanks.Length; i++)
                debrisTanks[i] = new List<ResourceTank>();

            foreach (var tank in parent.Inventory.Tanks)
            {
                var owner = tank.OwnerPartInstanceId;
                // Drop tanks owned by destroyed parts.
                if (owner is not null && removeSet.Contains(owner))
                    continue;

                if (owner is not null && primaryPartIds.Contains(owner))
                {
                    primaryTanks.Add(tank);
                }
                else
                {
                    var assigned = false;
                    for (var d = 0; d < debrisPartIds.Length; d++)
                    {
                        if (owner is not null && debrisPartIds[d].Contains(owner))
                        {
                            debrisTanks[d].Add(tank);
                            assigned = true;
                            break;
                        }
                    }
                    if (!assigned)
                        primaryTanks.Add(tank);
                }
            }

            // Dry mass by catalogue or part-count fallback.
            double primaryDryMass;
            if (dryMassByPartId is { Count: > 0 })
            {
                primaryDryMass = 0;
                foreach (var idx in primaryIndices)
                {
                    var pid = survivingParts[idx].PartInstanceId;
                    if (dryMassByPartId.TryGetValue(pid, out var dm))
                        primaryDryMass += dm;
                }
                if (primaryDryMass <= 0) primaryDryMass = parent.Inventory.DryMassKg;
            }
            else
            {
                primaryDryMass = parent.Inventory.DryMassKg * primaryIndices.Count / survivingParts.Count;
                if (primaryDryMass <= 0) primaryDryMass = parent.Inventory.DryMassKg;
            }

            primaryInv = new ResourceInventory(primaryDryMass, primaryTanks, parent.Inventory.CurrentStage);

            for (var d = 0; d < debrisTanks.Length; d++)
            {
                double debrisDryMass;
                if (dryMassByPartId is { Count: > 0 })
                {
                    debrisDryMass = 0;
                    foreach (var idx in newVessels[d + 1].Indices)
                    {
                        var pid = survivingParts[idx].PartInstanceId;
                        if (dryMassByPartId.TryGetValue(pid, out var dm))
                            debrisDryMass += dm;
                    }
                    if (debrisDryMass <= 0) debrisDryMass = 0.001;
                }
                else
                {
                    debrisDryMass = parent.Inventory.DryMassKg * newVessels[d + 1].Indices.Count / survivingParts.Count;
                    if (debrisDryMass <= 0) debrisDryMass = 0.001;
                }
                debrisInvs[d] = new ResourceInventory(debrisDryMass, debrisTanks[d], parent.Inventory.CurrentStage);
            }
        }

        // Partition activated part ids.
        HashSet<string>? primaryActivated = null;
        var debrisActivated = new HashSet<string>?[newVessels.Count - 1];
        if (parent.ActivatedPartIds is { Count: > 0 })
        {
            var primaryPartIdSet = new HashSet<string>(primaryIndices.Select(i => survivingParts[i].PartInstanceId), StringComparer.Ordinal);
            var primaryActivatedSet = new HashSet<string>(StringComparer.Ordinal);
            var debrisActivatedSets = new HashSet<string>[newVessels.Count - 1];
            for (var i = 0; i < debrisActivatedSets.Length; i++)
                debrisActivatedSets[i] = new HashSet<string>(StringComparer.Ordinal);

            foreach (var id in parent.ActivatedPartIds)
            {
                // Skip activated ids for destroyed parts.
                if (removeSet.Contains(id))
                    continue;

                if (primaryPartIdSet.Contains(id))
                    primaryActivatedSet.Add(id);
                else
                {
                    var assigned = false;
                    for (var d = 0; d < newVessels.Count - 1; d++)
                    {
                        var debrisPartIds = newVessels[d + 1].Indices.Select(idx => survivingParts[idx].PartInstanceId);
                        foreach (var pid in debrisPartIds)
                        {
                            if (string.Equals(pid, id, StringComparison.Ordinal))
                            {
                                debrisActivatedSets[d].Add(id);
                                assigned = true;
                                break;
                            }
                        }
                        if (assigned) break;
                    }
                }
            }

            primaryActivated = primaryActivatedSet.Count > 0 ? primaryActivatedSet : null;
            for (var i = 0; i < debrisActivatedSets.Length; i++)
                debrisActivated[i] = debrisActivatedSets[i].Count > 0 ? debrisActivatedSets[i] : null;
        }

        // Partition parachute states.
        var primaryParachuteStates = (Dictionary<string, Craft.ParachuteState>?)null;
        var debrisParachuteStates = new Dictionary<string, Craft.ParachuteState>?[newVessels.Count - 1];
        if (parent.ParachuteStates is { Count: > 0 })
        {
            var primaryPartIdSet = new HashSet<string>(primaryIndices.Select(i => survivingParts[i].PartInstanceId), StringComparer.Ordinal);
            var primaryChuteDict = new Dictionary<string, Craft.ParachuteState>(StringComparer.Ordinal);
            var debrisChuteDict = new Dictionary<string, Craft.ParachuteState>?[newVessels.Count - 1];

            foreach (var id in parent.ParachuteStates.Keys)
            {
                // Skip parachute states for destroyed parts.
                if (removeSet.Contains(id))
                    continue;

                if (primaryPartIdSet.Contains(id))
                {
                    primaryChuteDict[id] = parent.ParachuteStates[id];
                }
                else
                {
                    var assigned = false;
                    for (var d = 0; d < newVessels.Count - 1; d++)
                    {
                        var debrisPartIds = newVessels[d + 1].Indices.Select(idx => survivingParts[idx].PartInstanceId);
                        foreach (var pid in debrisPartIds)
                        {
                            if (string.Equals(pid, id, StringComparison.Ordinal))
                            {
                                (debrisChuteDict[d] ??= new Dictionary<string, Craft.ParachuteState>(StringComparer.Ordinal))[id] = parent.ParachuteStates[id];
                                assigned = true;
                                break;
                            }
                        }
                        if (assigned) break;
                    }
                }
            }

            primaryParachuteStates = primaryChuteDict.Count > 0 ? primaryChuteDict : null;
            debrisParachuteStates = debrisChuteDict;
        }

        // Partition part temperatures.
        var primaryPartTemperatures = (Dictionary<string, double>?)null;
        var debrisPartTemperatures = new Dictionary<string, double>?[newVessels.Count - 1];
        if (parent.PartTemperatures is { Count: > 0 })
        {
            var primaryPartIdSet = new HashSet<string>(primaryIndices.Select(i => survivingParts[i].PartInstanceId), StringComparer.Ordinal);
            var primaryTempDict = new Dictionary<string, double>(StringComparer.Ordinal);
            var debrisTempDict = new Dictionary<string, double>?[newVessels.Count - 1];

            foreach (var (id, temperature) in parent.PartTemperatures)
            {
                // Skip temperatures for destroyed parts.
                if (removeSet.Contains(id))
                    continue;

                if (primaryPartIdSet.Contains(id))
                {
                    primaryTempDict[id] = temperature;
                }
                else
                {
                    var assigned = false;
                    for (var d = 0; d < newVessels.Count - 1; d++)
                    {
                        var debrisPartIds = newVessels[d + 1].Indices.Select(idx => survivingParts[idx].PartInstanceId);
                        foreach (var pid in debrisPartIds)
                        {
                            if (string.Equals(pid, id, StringComparison.Ordinal))
                            {
                                (debrisTempDict[d] ??= new Dictionary<string, double>(StringComparer.Ordinal))[id] = temperature;
                                assigned = true;
                                break;
                            }
                        }
                        if (assigned) break;
                    }
                }
            }

            primaryPartTemperatures = primaryTempDict.Count > 0 ? primaryTempDict : null;
            debrisPartTemperatures = debrisTempDict;
        }

        // Partition crew occupants and mark destroyed crew as Lost (plan 071a).
        var primaryCrew = (Dictionary<string, IReadOnlyList<string>>?)null;
        var debrisCrew = new Dictionary<string, IReadOnlyList<string>>?[newVessels.Count - 1];
        var lostCrew = new List<string>();
        if (parent.Crew is { Count: > 0 })
        {
            var primaryPartIdSet = new HashSet<string>(primaryIndices.Select(i => survivingParts[i].PartInstanceId), StringComparer.Ordinal);
            var primaryCrewDict = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var debrisCrewDict = new Dictionary<string, IReadOnlyList<string>>?[newVessels.Count - 1];

            foreach (var (partId, crewNames) in parent.Crew)
            {
                // Crew in destroyed parts are marked Lost.
                if (removeSet.Contains(partId))
                {
                    foreach (var name in crewNames)
                    {
                        if (LoseCrewMember(name))
                            lostCrew.Add(name);
                    }
                    continue;
                }

                if (primaryPartIdSet.Contains(partId))
                {
                    primaryCrewDict[partId] = crewNames;
                }
                else
                {
                    var assigned = false;
                    for (var d = 0; d < newVessels.Count - 1; d++)
                    {
                        var debrisPartIds = newVessels[d + 1].Indices.Select(idx => survivingParts[idx].PartInstanceId);
                        foreach (var pid in debrisPartIds)
                        {
                            if (string.Equals(pid, partId, StringComparison.Ordinal))
                            {
                                (debrisCrewDict[d] ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))[partId] = crewNames;
                                assigned = true;
                                break;
                            }
                        }
                        if (assigned) break;
                    }
                }
            }

            primaryCrew = primaryCrewDict.Count > 0 ? primaryCrewDict : null;
            debrisCrew = debrisCrewDict;
        }

        LastLostCrew = lostCrew;

        _vessels[vesselIndex] = new WorldVessel(primaryRails, primaryInv, primaryNames,
            parent.Sit, primaryParts, attitude, OnRails: parent.OnRails, ActivatedPartIds: primaryActivated,
            ParachuteStates: primaryParachuteStates, PartTemperatures: primaryPartTemperatures,
            Crew: primaryCrew, Kind: parent.Kind, Pid: parent.Pid,
            ThrustLimits: KeepForParts(parent.ThrustLimits, primaryParts), ControlPartId: KeepControlPart(parent.ControlPartId, primaryParts),
            DeployStates: KeepForParts(parent.DeployStates, primaryParts),
            EngineModes: KeepForParts(parent.EngineModes, primaryParts),
            EngineAutoSwitch: KeepForParts(parent.EngineAutoSwitch, primaryParts),
            LightStates: KeepForParts(parent.LightStates, primaryParts),
            ConverterStates: KeepForConverterParts(parent.ConverterStates, primaryParts),
            HibernationStates: KeepForParts(parent.HibernationStates, primaryParts),
            HibernateOnWarp: KeepForParts(parent.HibernateOnWarp, primaryParts),
            ScienceStates: KeepForParts(parent.ScienceStates, primaryParts),
            ExternalModuleStates: KeepForParts(parent.ExternalModuleStates, primaryParts),
            BrokenParts: KeepForParts(parent.BrokenParts, primaryParts),
            ServoStates: KeepForParts(parent.ServoStates, primaryParts),
            InventoryStates: KeepForParts(parent.InventoryStates, primaryParts),
            SelectedVariants: KeepForParts(parent.SelectedVariants, primaryParts),
            WheelSteerEnabled: KeepForParts(parent.WheelSteerEnabled, primaryParts),
            WheelSteerInvert: KeepForParts(parent.WheelSteerInvert, primaryParts),
            WheelSteerAutoAdjust: KeepForParts(parent.WheelSteerAutoAdjust, primaryParts),
            GrappleFreePivot: KeepForParts(parent.GrappleFreePivot, primaryParts),
            PanelAngles: KeepForParts(parent.PanelAngles, primaryParts),
            CoreEnergies: KeepForParts(parent.CoreEnergies, primaryParts),
            LaunchSite: parent.LaunchSite,
            DockedNames: KeepForParts(parent.DockedNames, primaryParts), ActionAssignmentsByPart: KeepForParts(parent.ActionAssignmentsByPart, primaryParts), ActionGroups: parent.ActionGroups,
            PartSkinTemperatures: KeepForParts(parent.PartSkinTemperatures, primaryParts));

        // Create debris vessels.
        var debrisCount = 0;
        for (var i = 1; i < newVessels.Count; i++)
        {
            var (indices, state, compParts) = newVessels[i];
            var el = TwoBody.ElementsFromState(mu, state, epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
            var name = (vessel.Name ?? "Vessel") + "-debris";
            var rails = new RailsVessel(vessel.DominantBodyId, el, vessel.UniversalTime, name);
            var names = indices.Select(idx => survivingParts[idx].PartName).ToList();

            AddStamped(new WorldVessel(rails, debrisInvs[i - 1], names, parent.Sit, compParts,
                attitude, OnRails: parent.OnRails, ActivatedPartIds: debrisActivated[i - 1],
                ParachuteStates: debrisParachuteStates[i - 1], PartTemperatures: debrisPartTemperatures[i - 1],
                Throttle: debrisActivated[i - 1] is not null ? parent.Throttle : null, // plan 677
                Crew: debrisCrew[i - 1], Kind: parent.Kind,
                ThrustLimits: KeepForParts(parent.ThrustLimits, compParts), ControlPartId: KeepControlPart(parent.ControlPartId, compParts),
                DeployStates: KeepForParts(parent.DeployStates, compParts),
                EngineModes: KeepForParts(parent.EngineModes, compParts),
                EngineAutoSwitch: KeepForParts(parent.EngineAutoSwitch, compParts),
                LightStates: KeepForParts(parent.LightStates, compParts),
                ConverterStates: KeepForConverterParts(parent.ConverterStates, compParts),
                HibernationStates: KeepForParts(parent.HibernationStates, compParts),
                HibernateOnWarp: KeepForParts(parent.HibernateOnWarp, compParts),
                ScienceStates: KeepForParts(parent.ScienceStates, compParts),
                ExternalModuleStates: KeepForParts(parent.ExternalModuleStates, compParts),
                BrokenParts: KeepForParts(parent.BrokenParts, compParts),
                ServoStates: KeepForParts(parent.ServoStates, compParts),
                InventoryStates: KeepForParts(parent.InventoryStates, compParts),
                SelectedVariants: KeepForParts(parent.SelectedVariants, compParts),
                WheelSteerEnabled: KeepForParts(parent.WheelSteerEnabled, compParts),
                WheelSteerInvert: KeepForParts(parent.WheelSteerInvert, compParts),
                WheelSteerAutoAdjust: KeepForParts(parent.WheelSteerAutoAdjust, compParts),
                GrappleFreePivot: KeepForParts(parent.GrappleFreePivot, compParts),
                PanelAngles: KeepForParts(parent.PanelAngles, compParts),
                CoreEnergies: KeepForParts(parent.CoreEnergies, compParts),
                DockedNames: KeepForParts(parent.DockedNames, compParts), ActionAssignmentsByPart: KeepForParts(parent.ActionAssignmentsByPart, compParts), ActionGroups: parent.ActionGroups,
                PartSkinTemperatures: KeepForParts(parent.PartSkinTemperatures, compParts),
                AngularVelocity: angularVelocityBody is { } pieceOmega && pieceOmega.SqrMagnitude > 0 ? pieceOmega : null)); // plan 729
            debrisCount++;
        }

        return debrisCount;
    }

    /// <summary>All unordered pairs (i,j) with i &lt; j that currently <c>CanDock</c>.</summary>
    public IReadOnlyList<(int A, int B)> FindDockablePairs(double maxDistance, double maxRelSpeed)
    {
        var pairs = new List<(int, int)>();
        for (var i = 0; i < _vessels.Count; i++)
        {
            for (var j = i + 1; j < _vessels.Count; j++)
            {
                var a = _vessels[i];
                var b = _vessels[j];
                if (a.Vessel.DominantBodyId != b.Vessel.DominantBodyId)
                    continue;

                var mu = FindMu(a.Vessel.DominantBodyId);
                var aAl = AlignToUt(a.Vessel, UniversalTime);
                var bAl = AlignToUt(b.Vessel, UniversalTime);
                var prox = DockingProximity.Evaluate(aAl, bAl, mu, maxDistance, maxRelSpeed);
                if (prox.CanDock)
                    pairs.Add((i, j));
            }
        }

        return pairs;
    }

    private ConfigNode BuildVesselNode(WorldVessel entry)
    {
        // Plan 688: an asteroid is written back as the node it was read as (or generated as): the orbit is fixed, the discovery state edits a copy.
        if (entry.Kind == VesselKind.SpaceObject && entry.SpaceObject is { } asteroid)
            return asteroid.Node;
        var kids = new List<ConfigElement>();
        // Plan 777: the vessel's own id (the original writes pid too); contracts and links find a vessel by it, never by its name.
        if (!string.IsNullOrEmpty(entry.Pid))
            kids.Add(new ConfigPair("pid", entry.Pid!));
        if (!string.IsNullOrEmpty(entry.Vessel.Name))
            kids.Add(new ConfigPair("name", entry.Vessel.Name));

        // Write vessel kind (plan 071a): only non-Craft kinds are written
        if (entry.Kind == VesselKind.Eva)
            kids.Add(new ConfigPair("type", "EVA"));
        else if (entry.Kind == VesselKind.Flag)
            kids.Add(new ConfigPair("type", "Flag"));
        // Plan 344: the type a craft was given (Ship, Probe, Rover, ...); a craft never retyped writes none.
        else if (!string.IsNullOrEmpty(entry.TypeName))
            kids.Add(new ConfigPair("type", entry.TypeName!));
        // Plan 071b: who planted a flag (ours; no stock key is read for it).
        if (!string.IsNullOrEmpty(entry.FlagPlanter))
            kids.Add(new ConfigPair("PERIAPSIS_FLAG_PLANTER", entry.FlagPlanter!));
        // Plan 350: the plaque text of a planted flag.
        if (!string.IsNullOrEmpty(entry.PlaqueText))
            kids.Add(new ConfigPair("PERIAPSIS_PLAQUE", entry.PlaqueText!));

        if (!string.IsNullOrEmpty(entry.Sit))
            kids.Add(new ConfigPair("sit", entry.Sit));
        // Ours: which launch site this vessel left from ("Pad" / "Runway").
        if (!string.IsNullOrEmpty(entry.LaunchSite))
            kids.Add(new ConfigPair("PERIAPSIS_LAUNCH_SITE", entry.LaunchSite!));

        // ORBIT at current UT: re-elementise so EPH matches world clock
        var mu = FindMu(entry.Vessel.DominantBodyId);
        var aligned = AlignToUt(entry.Vessel, UniversalTime);
        var state = aligned.RelativeState(mu);
        var el = TwoBody.ElementsFromState(mu, state, epoch: UniversalTime, bodyRefId: aligned.DominantBodyId);
        kids.Add(OrbitConfigMap.ToNode(el));

        // Serialize resource inventory if present
        if (entry.Inventory is ResourceInventory inv)
            kids.Add(BuildInventoryNode(inv, entry.AssemblyParts));

        // Serialize attitude if present
        if (entry.Attitude.HasValue)
            kids.Add(new ConfigPair("attitude", BuildQuatString(entry.Attitude.Value)));
        // Plan 608: a piece of debris that is turning keeps its rate (body frame, rad/s) through a save.
        if (entry.AngularVelocity is { } savedOmega && savedOmega.SqrMagnitude > 0)
            kids.Add(new ConfigPair("PERIAPSIS_ANG_VEL", BuildVec3String(savedOmega)));

        // Plan 1380: the reference part, under the original's key for it (ref); ours holds the part's instance id.
        if (!string.IsNullOrEmpty(entry.ControlPartId))
            kids.Add(new ConfigPair("ref", entry.ControlPartId!));

        // Serialize staging index if present
        if (entry.Inventory != null)
            kids.Add(new ConfigPair("stagingIndex", ConfigWriter.FormatInt(entry.Inventory.CurrentStage)));

        // Flight mode: rails (true) or physics (false)
        kids.Add(new ConfigPair("mode", entry.OnRails ? "Rails" : "Physics"));

        // Serialize activated part ids (plan 051 Block 3)
        if (entry.ActivatedPartIds is { Count: > 0 })
        {
            var ids = string.Join(",", entry.ActivatedPartIds);
            kids.Add(new ConfigPair("PERIAPSIS_ACTIVATED_PART_IDS", ids));
        }

        // Serialize parachute states (plan 051 Block 3)
        if (entry.ParachuteStates is { Count: > 0 })
        {
            var parachuteKids = new List<ConfigElement>();
            foreach (var (partId, chuteState) in entry.ParachuteStates)
            {
                parachuteKids.Add(new ConfigNode("PARACHUTE", new ConfigElement[]
                {
                    new ConfigPair("partId", partId),
                    new ConfigPair("phase", chuteState.Phase.ToString()),
                    new ConfigPair("deployFraction", ConfigWriter.FormatFloat(chuteState.DeployFraction)),
                    // Plan 693: the install's key for the Deploy Mode (0 = When Safe).
                    new ConfigPair("automateSafeDeploy", ((int)chuteState.Mode).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                }));
            }
            kids.Add(new ConfigNode("PERIAPSIS_PARACHUTE_STATES", parachuteKids));
        }

        // Serialize part temperatures (plan 070 Block 4)
        if (entry.PartTemperatures is { Count: > 0 })
        {
            var tempKids = new List<ConfigElement>();
            foreach (var (partId, temperature) in entry.PartTemperatures)
            {
                var tempStr = ConfigWriter.FormatFloat(temperature);
                tempKids.Add(new ConfigPair("part", $"{partId},{tempStr}"));
            }
            kids.Add(new ConfigNode("PERIAPSIS_PART_TEMPERATURES", tempKids));
        }

        // Serialize manoeuvre nodes (plan 051 Block 3)
        if (entry.ManoeuvreNodes is { Count: > 0 })
        {
            var nodeKids = new List<ConfigElement>();
            foreach (var node in entry.ManoeuvreNodes)
            {
                nodeKids.Add(new ConfigNode("NODE", new ConfigElement[]
                {
                    new ConfigPair("ut", ConfigWriter.FormatFloat(node.UniversalTime)),
                    new ConfigPair("prograde", ConfigWriter.FormatFloat(node.DeltaVPrograde)),
                    new ConfigPair("normal", ConfigWriter.FormatFloat(node.DeltaVNormal)),
                    new ConfigPair("radial", ConfigWriter.FormatFloat(node.DeltaVRadial)),
                }));
            }
            kids.Add(new ConfigNode("PERIAPSIS_MANOEUVRE_NODES", nodeKids));
            if (entry.ManoeuvreSelectedIndex >= 0)
                kids.Add(new ConfigPair("PERIAPSIS_MANOEUVRE_SELECTED_INDEX", ConfigWriter.FormatInt(entry.ManoeuvreSelectedIndex)));
        }

        if (entry.Throttle is double throttle)
            kids.Add(new ConfigPair("PERIAPSIS_THROTTLE", ConfigWriter.FormatFloat(throttle)));

        // Serialize thrust limits (plan 072b)
        if (entry.ThrustLimits is { Count: > 0 })
        {
            var limitParts = new List<string>();
            foreach (var (partId, limit) in entry.ThrustLimits)
                limitParts.Add($"{partId}={ConfigWriter.FormatFloat(limit)}");
            kids.Add(new ConfigPair("PERIAPSIS_THRUST_LIMITS", string.Join(",", limitParts)));
        }

        // Serialize engine modes and auto-switch choices (plan 092). Format: partId=true,partId2=false
        if (entry.EngineModes is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_ENGINE_MODES", FormatPartBools(entry.EngineModes)));
        if (entry.EngineAutoSwitch is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_ENGINE_AUTO_SWITCH", FormatPartBools(entry.EngineAutoSwitch)));

        // Plan 121: lights that are on, and the tracking panels' sun angles.
        if (entry.LightStates is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_LIGHT_STATES", FormatPartBools(entry.LightStates)));
        if (entry.ConverterStates is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_CONVERTER_STATES", FormatPartBools(entry.ConverterStates)));
        if (entry.HibernationStates is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_HIBERNATION_STATES", FormatPartBools(entry.HibernationStates)));
        if (entry.HibernateOnWarp is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_HIBERNATE_ON_WARP", FormatPartBools(entry.HibernateOnWarp)));
        // Plan 430: broken legs, wheels and panels.
        if (entry.BrokenParts is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_BROKEN_PARTS", FormatPartBools(entry.BrokenParts)));
        // Plan 446: what each part's inventory holds (the text of its saved ModuleInventoryPart node), one escaped partId=text pair each.
        if (entry.InventoryStates is { Count: > 0 })
            kids.Add(new ConfigPair(Periapsis.Sim.Inventory.InventoryStateCodec.SaveKey, Periapsis.Sim.Inventory.InventoryStateCodec.Format(entry.InventoryStates)));
        // Plan 432: servo settings and joint coordinates (a Periapsis-only node; the original's field names are not known).
        if (Robotics.RoboticModuleCodec.WriteStates(entry.ServoStates) is { } roboticNode)
            kids.Add(roboticNode);
        // Plan 405: what science keeps in each part (results, deployed experiments, a lab), one escaped partId=text pair each.
        if (entry.ScienceStates is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_SCIENCE", DockedNamesCodec.Format(entry.ScienceStates)));
        // Plan 1611: the MODULE nodes an external module provider (the native mod DLL layer) saved for each part, one escaped partId=text pair each.
        if (entry.ExternalModuleStates is { Count: > 0 })
            kids.Add(new ConfigPair(ExternalModules.SaveKey, ExternalModules.Format(entry.ExternalModuleStates)));
        // Plan 209: the variant each variant part was built in (docs/26), escaped like the docked names.
        if (entry.SelectedVariants is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_SELECTED_VARIANTS", DockedNamesCodec.Format(entry.SelectedVariants)));
        // Plan 228: each wheel's steeringEnabled / steeringInvert / autoSteeringAdjust, where it is not the default.
        if (entry.WheelSteerEnabled is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_WHEEL_STEER_ENABLED", FormatPartBools(entry.WheelSteerEnabled)));
        if (entry.WheelSteerInvert is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_WHEEL_STEER_INVERT", FormatPartBools(entry.WheelSteerInvert)));
        if (entry.WheelSteerAutoAdjust is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_WHEEL_STEER_AUTO", FormatPartBools(entry.WheelSteerAutoAdjust)));
        // Plan 606: each grabbing unit's Free Pivot choice, where it is set.
        if (entry.GrappleFreePivot is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_GRAPPLE_FREE_PIVOT", FormatPartBools(entry.GrappleFreePivot)));
        // Plan 214: the ladder a person outside is holding.
        if (entry.EvaHold is { } evaHold)
            kids.Add(new ConfigPair("PERIAPSIS_EVA_HOLD", EvaLadderHoldCodec.Format(evaHold)));
        if (entry.PanelAngles is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_PANEL_ANGLES", FormatPartDoubles(entry.PanelAngles)));
        // Plan 687: the core thermal energy (kJ) of each drill, ore processor and RTG (the original's CoreThermalEnergy, docs/25 12.5).
        if (entry.CoreEnergies is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_CORE_ENERGY", FormatPartDoubles(entry.CoreEnergies)));

        // Plan 094: which vessel each docked port arrived with (escaped portId=name pairs)
        if (entry.DockedNames is { Count: > 0 })
            kids.Add(new ConfigPair("PERIAPSIS_DOCKED_NAMES", DockedNamesCodec.Format(entry.DockedNames)));

        // Serialize deploy states (plan 072c)
        if (entry.DeployStates is { Count: > 0 })
        {
            var deployParts = new List<string>();
            foreach (var (partId, dState) in entry.DeployStates)
            {
                var phaseStr = dState.Phase.ToString();
                if (dState.Phase is Craft.DeployPhase.Extending or Craft.DeployPhase.Retracting)
                    deployParts.Add($"{partId}={phaseStr}:{ConfigWriter.FormatFloat(dState.Progress)}");
                else
                    deployParts.Add($"{partId}={phaseStr}");
            }
            kids.Add(new ConfigPair("PERIAPSIS_DEPLOY_STATES", string.Join(",", deployParts)));
        }

        // Plan 375: each part's action-group assignments (escaped partId=text pairs) and the groups' state, as the original's ACTIONGROUPS node.
        if (entry.ActionAssignmentsByPart is { Count: > 0 })
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (partId, a) in entry.ActionAssignmentsByPart)
                if (!a.IsEmpty)
                    texts[partId] = a.Format();
            if (texts.Count > 0)
                kids.Add(new ConfigPair("PERIAPSIS_ACTION_GROUPS", DockedNamesCodec.Format(texts)));
        }
        if (entry.ActionGroups is { } groupStates)
            kids.Add(groupStates.ToNode());

        // Plan 416: the target this vessel had when it was last flown.
        if (!string.IsNullOrEmpty(entry.Target))
            kids.Add(new ConfigPair("PERIAPSIS_TARGET", entry.Target!));

        // Serialize last EC advance UT (plan 076 Block E)
        if (entry.LastEcAdvanceUt is double lastEcUt)
            kids.Add(new ConfigPair("PERIAPSIS_LAST_EC_ADVANCE_UT", ConfigWriter.FormatFloat(lastEcUt)));

        // Serialize assembly parts as PART nodes if present
        var asmParts = entry.AssemblyParts;
        if (asmParts != null && asmParts.Count > 0)
        {
            foreach (var part in asmParts)
            {
                var partNode = BuildAssemblyPartNode(part, entry.Crew);
                // Plan 579: the skin temperature, the original's PART key.
                if (entry.PartSkinTemperatures is { } skins && skins.TryGetValue(part.PartInstanceId, out var skinK))
                {
                    var withSkin = new List<ConfigElement>(partNode.Children) { new ConfigPair("tempExt", ConfigWriter.FormatFloat(skinK)) };
                    partNode = new ConfigNode("PART", withSkin);
                }
                kids.Add(partNode);
            }
        }
        else
        {
            // Fallback: preserve old-style part names for backward compatibility
            var parts = entry.PartNames;
            if (parts is null || parts.Count == 0)
            {
                kids.Add(new ConfigNode("PART", new ConfigElement[]
                {
                    new ConfigPair("name", "placeholder"),
                }));
            }
            else
            {
                foreach (var pn in parts)
                {
                    kids.Add(new ConfigNode("PART", new ConfigElement[]
                    {
                        new ConfigPair("name", pn),
                    }));
                }
            }
        }

        return new ConfigNode("VESSEL", kids);
    }

    private ConfigNode BuildInventoryNode(ResourceInventory inventory, IReadOnlyList<CraftAssemblyPart>? parts = null)
    {
        // Plan 471: the people seated in the parts are not part of the saved masses (a part's <c>crew</c> keys say who sits where); the load puts their mass back.
        var crewKg = 0.0;
        if (parts is not null)
            foreach (var p in parts)
                crewKg += p.CrewMassKg;
        var kids = new List<ConfigElement>
        {
            new ConfigPair("dryMass", ConfigWriter.FormatFloat(crewKg != 0 && inventory.DryMassKg - crewKg > 0 ? inventory.DryMassKg - crewKg : inventory.DryMassKg)), // plan 475: signed (the seat reduction is in it)
            new ConfigPair("currentStage", ConfigWriter.FormatInt(inventory.CurrentStage)),
        };

        foreach (var tank in inventory.Tanks)
        {
            var tankKids = new List<ConfigElement>
            {
                new ConfigPair("name", tank.Definition.Name),
                new ConfigPair("density", ConfigWriter.FormatFloat(tank.Definition.DensityKgPerUnit)),
                new ConfigPair("amount", ConfigWriter.FormatFloat(tank.Amount)),
                new ConfigPair("maxAmount", ConfigWriter.FormatFloat(tank.MaxAmount)),
                new ConfigPair("stage", ConfigWriter.FormatInt(tank.Stage)),
                new ConfigPair("flowMode", tank.FlowMode.ToString()),
            };
            if (tank.OwnerPartInstanceId is { } owner)
                tankKids.Add(new ConfigPair("owner", owner));
            kids.Add(new ConfigNode("TANK", tankKids));
        }

        return new ConfigNode("INVENTORY", kids);
    }

    private ConfigNode BuildAssemblyPartNode(
        CraftAssemblyPart part,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? vesselCrew = null)
    {
        var kids = new List<ConfigElement>
        {
            new ConfigPair("partInstanceId", part.PartInstanceId),
            new ConfigPair("partName", part.PartName),
            new ConfigPair("pos", BuildVec3String(part.LocalPose.Position)),
            new ConfigPair("rot", BuildQuatString(part.LocalPose.Rotation)),
        };

        // Write crew occupants (plan 071a)
        if (vesselCrew is not null && vesselCrew.TryGetValue(part.PartInstanceId, out var crewNames))
        {
            foreach (var name in crewNames)
                kids.Add(new ConfigPair("crew", name));
        }

        if (part.MassKg.HasValue)
            kids.Add(new ConfigPair("mass", ConfigWriter.FormatFloat(System.Math.Max(0.0, part.MassKg.Value - part.CrewMassKg)))); // plan 471: without the people seated in it
        if (part.Stage.HasValue)
            kids.Add(new ConfigPair("stage", ConfigWriter.FormatInt(part.Stage.Value)));
        // Plan 297: the part's mass offset (part axes), so a loaded vessel keeps the centre of mass it was saved with.
        if (part.CoMOffset is { } comOffset)
            kids.Add(new ConfigPair("comOffset", BuildVec3String(comOffset)));
        if (!string.IsNullOrEmpty(part.ParentInstanceId))
            kids.Add(new ConfigPair("parentInstanceId", part.ParentInstanceId));
        if (!string.IsNullOrEmpty(part.FuelLineTargetInstanceId))
            kids.Add(new ConfigPair("fuelLineTarget", part.FuelLineTargetInstanceId));
        // Plan 350: the part's flag url, the original's per-PART `flag` key.
        if (!string.IsNullOrEmpty(part.Flag))
            kids.Add(new ConfigPair("flag", part.Flag!));
        // Plan 634: crossfeed through a decoupler or pylon, so a toggled state survives a save and load.
        if (part.CrossFeed is { } crossFeed)
            kids.Add(new ConfigPair("crossFeed", crossFeed ? "True" : "False"));
        // Plan 638: a flipped part (a Radial twin) keeps its flip through a save and load; a part without the key loads unflipped.
        if (part.MirrorAxis is >= 0 and <= 2)
            kids.Add(new ConfigPair("mirrorAxis", ConfigWriter.FormatInt(part.MirrorAxis)));
        // Plan 1732: the part's symmetry set, so a steering setting still reaches its counterparts after a load.
        if (!string.IsNullOrEmpty(part.SymmetryGroupId))
            kids.Add(new ConfigPair("symmetryGroup", part.SymmetryGroupId!));
        if (part.ShroudHidden is true)
            kids.Add(new ConfigPair("shroudHidden", "True")); // plan 930
        if (part.CradleReleased is true)
            kids.Add(new ConfigPair("cradleReleased", "True")); // plan 1070
        if (part.CradleOnly is true)
            kids.Add(new ConfigPair("cradleOnly", "True")); // plan 1070
        if (!string.IsNullOrEmpty(part.JettisonedObjects))
            kids.Add(new ConfigPair("jettisonedObjects", part.JettisonedObjects!)); // plan 1534
        if (!string.IsNullOrEmpty(part.JettisonOnly))
            kids.Add(new ConfigPair("jettisonOnly", part.JettisonOnly!)); // plan 1534
        if (part.FlagShown is false)
            kids.Add(new ConfigPair("flagShown", "False"));
        if (part.FlagMirrored is true)
            kids.Add(new ConfigPair("flagMirrored", "True"));
        // Plan 237: where a fuel line or strut reaches, so it still reaches it after a save/load.
        if (!string.IsNullOrEmpty(part.StrutTargetInstanceId))
            kids.Add(new ConfigPair("strutTarget", part.StrutTargetInstanceId));

        if (part.LinkedMesh is { } linkedMesh)
        {
            kids.Add(new ConfigPair("linkedPos", BuildVec3String(linkedMesh.Position)));
            kids.Add(new ConfigPair("linkedRot", BuildQuatString(linkedMesh.Rotation)));
            kids.Add(new ConfigPair("linkedDir", BuildVec3String(linkedMesh.Direction)));
        }
        // Plan 048: occupied attachment nodes, so drag occlusion survives a save/load.
        if (part.AttachLinks is { } attachLinks)
        {
            foreach (var link in attachLinks)
                kids.Add(new ConfigPair("attachLink",
                    $"{link.NodeKey},{link.OtherInstanceId},{(link.IsSurface ? "surface" : "stack")}"));
        }

        // Plan 663: the modules of the part this build does not implement, as the craft or save had them (their config and their state, unread).
        if (part.KeptModules is { } keptModules)
            foreach (var module in keptModules)
                if (!(module.GetValues("name") is { Count: > 0 } moduleNames && string.Equals(moduleNames[0].Trim(), PartStateModuleName, StringComparison.Ordinal)))
                    kids.Add(module);
        // Plan 1440: the part's heat state (loop temperatures, sink heat, reactor core) goes into one MODULE node of the session's making; the session reads it back when the part is first stepped.
        if (PartStateWriter?.Invoke(part.PartInstanceId) is { Count: > 0 } heatState)
        {
            var stateKids = new List<ConfigElement> { new ConfigPair("name", PartStateModuleName) };
            stateKids.AddRange(heatState);
            kids.Add(new ConfigNode("MODULE", stateKids));
        }

        return new ConfigNode("PART", kids);
    }

    private string BuildVec3String(Vec3 v)
    {
        return System.String.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "{0}, {1}, {2}",
            ConfigWriter.FormatFloat(v.X),
            ConfigWriter.FormatFloat(v.Y),
            ConfigWriter.FormatFloat(v.Z));
    }

    private string BuildQuatString(Quat q)
    {
        return System.String.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "{0}, {1}, {2}, {3}",
            ConfigWriter.FormatFloat(q.X),
            ConfigWriter.FormatFloat(q.Y),
            ConfigWriter.FormatFloat(q.Z),
            ConfigWriter.FormatFloat(q.W));
    }

    private RailsVessel AlignToUt(RailsVessel vessel, double ut)
    {
        if (vessel.UniversalTime >= ut)
            return vessel;

        var dt = ut - vessel.UniversalTime;
        return RailsPropagator.Propagate(
            vessel, Bodies, BodyPositions, ut, maxStep: System.Math.Max(dt, 1e-3), BodyVelocities);
    }

    private double FindMu(int bodyId)
    {
        foreach (var b in Bodies)
        {
            if (b.Id == bodyId)
                return b.Mu;
        }

        throw new InvalidOperationException($"Unknown body id {bodyId}.");
    }

    /// <summary>
    /// Merge inventories: dry masses sum; tanks concatenated (A then B).
    /// Null + X → X; both null → null.
    /// </summary>
    public static ResourceInventory? MergeInventories(ResourceInventory? a, ResourceInventory? b)
    {
        if (a is null)
            return b;
        if (b is null)
            return a;
        var dry = a.DryMassKg + b.DryMassKg;
        var tanks = new List<ResourceTank>(a.Tanks.Count + b.Tanks.Count);
        tanks.AddRange(a.Tanks);
        tanks.AddRange(b.Tanks);
        return new ResourceInventory(dry, tanks);
    }

    /// <summary>
    /// Split inventory: B gets fractionMass of dry and of each tank amount; A keeps the rest.
    /// Both dry masses must remain &gt; 0.
    /// </summary>
    public static (ResourceInventory A, ResourceInventory B)? SplitInventory(
        ResourceInventory inv,
        double fractionToB)
    {
        var dryB = inv.DryMassKg * fractionToB;
        var dryA = inv.DryMassKg - dryB;
        if (dryA <= 0 || dryB <= 0)
            return null;

        var tanksA = new List<ResourceTank>(inv.Tanks.Count);
        var tanksB = new List<ResourceTank>(inv.Tanks.Count);
        foreach (var t in inv.Tanks)
        {
            var amountB = t.Amount * fractionToB;
            var amountA = t.Amount - amountB;
            // Keep full max on both copies for simplicity
            tanksA.Add(t with { Amount = amountA });
            tanksB.Add(t with { Amount = amountB });
        }

        return (
            new ResourceInventory(dryA, tanksA, inv.CurrentStage),
            new ResourceInventory(dryB, tanksB, inv.CurrentStage));
    }

    private static IReadOnlyList<string>? MergePartNames(
        IReadOnlyList<string>? a,
        IReadOnlyList<string>? b)
    {
        if (a is null || a.Count == 0)
            return b;
        if (b is null || b.Count == 0)
            return a;
        var list = new List<string>(a.Count + b.Count);
        list.AddRange(a);
        list.AddRange(b);
        return list;
    }

    /// <summary>
    /// Move the survivor's rails origin to the merged assembly CoM so render-rebase
    /// does not slide the host craft when the target is attached.
    /// </summary>
    internal static RailsVessel ShiftRailsToCombinedCom(
        RailsVessel vessel,
        IReadOnlyList<CraftAssemblyPart>? hostParts,
        IReadOnlyList<CraftAssemblyPart>? mergedParts,
        Quat attitude,
        double mu,
        Vec3? knownAssemblyDelta = null)
    {
        if (hostParts is null || hostParts.Count == 0 ||
            mergedParts is null || mergedParts.Count == 0)
            return vessel;

        // Plan 476: a caller that holds the two centres of mass already (the session keeps them per list) passes the difference instead of summing both lists again.
        var deltaAsm = knownAssemblyDelta ?? CraftAssembly.ComputeCom(mergedParts) - CraftAssembly.ComputeCom(hostParts);
        if (deltaAsm.SqrMagnitude < 1e-18)
            return vessel;

        var deltaBody = CraftAssembly.AssemblyToBodyPosition(deltaAsm);
        var state = vessel.RelativeState(mu);
        var newPos = state.Position + attitude.Rotate(deltaBody);
        try
        {
            var el = TwoBody.ElementsFromState(
                mu, new StateVector(newPos, state.Velocity),
                epoch: vessel.UniversalTime, bodyRefId: vessel.DominantBodyId);
            return new RailsVessel(vessel.DominantBodyId, el, vessel.UniversalTime, vessel.Name);
        }
        catch (ArgumentException)
        {
            return vessel;
        }
    }

    private static (IReadOnlyList<string>? A, IReadOnlyList<string>? B) SplitPartNames(
        IReadOnlyList<string>? names,
        double fractionToB)
    {
        if (names is null || names.Count == 0)
            return (null, null);
        if (names.Count == 1)
            return (names, names); // both keep same type label

        var nB = System.Math.Max(1, (int)System.Math.Round(names.Count * fractionToB));
        nB = System.Math.Min(nB, names.Count - 1);
        var a = names.Take(names.Count - nB).ToList();
        var b = names.Skip(names.Count - nB).ToList();
        return (a, b);
    }

    /// <summary>
    /// Split an assembly part list by mass fraction, keeping original poses unchanged.
    /// </summary>
    private static (IReadOnlyList<CraftAssemblyPart>? A, IReadOnlyList<CraftAssemblyPart>? B) SplitPartListByFraction(
        IReadOnlyList<CraftAssemblyPart>? parts, double fractionToB)
    {
        if (parts is null || parts.Count == 0)
            return (null, null);
        if (parts.Count == 1)
            return (parts, parts);

        var nB = System.Math.Max(1, (int)System.Math.Round(parts.Count * fractionToB));
        nB = System.Math.Min(nB, parts.Count - 1);
        var countA = parts.Count - nB;

        var listA = new List<CraftAssemblyPart>(countA);
        for (var i = 0; i < countA; i++) listA.Add(parts[i]);
        var listB = new List<CraftAssemblyPart>(nB);
        for (var i = countA; i < parts.Count; i++) listB.Add(parts[i]);
        return (listA, listB);
    }

    /// <summary>
    /// Compute new inertial states for both halves of a split, re-anchoring each to its own CoM.
    /// The parent's inertial position represents the parent CoM. Each child's new position is
    /// the parent position plus the CoM offset (in assembly frame) rotated into inertial frame.
    /// </summary>
    private static (StateVector StateA, StateVector StateB) ComputeSplitStates(
        StateVector parentState,
        Quat attitude,
        IReadOnlyList<CraftAssemblyPart>? parentParts,
        IReadOnlyList<CraftAssemblyPart>? partsA,
        IReadOnlyList<CraftAssemblyPart>? partsB,
        double separationDistance,
        double mu)
    {
        var parentCom = parentParts is { Count: > 0 } ? ComputeComLocal(parentParts) : Vec3.Zero;
        var comA = partsA is { Count: > 0 } ? ComputeComLocal(partsA) : Vec3.Zero;
        var comB = partsB is { Count: > 0 } ? ComputeComLocal(partsB) : Vec3.Zero;

        var offsetAssemblyA = comA - parentCom;
        var offsetAssemblyB = comB - parentCom;

        // Assembly → body → inertial
        var offsetBodyA = CraftAssembly.AssemblyToBodyPosition(offsetAssemblyA);
        var offsetBodyB = CraftAssembly.AssemblyToBodyPosition(offsetAssemblyB);
        var offsetInertialA = attitude.Rotate(offsetBodyA);
        var offsetInertialB = attitude.Rotate(offsetBodyB);

        var posA = parentState.Position + offsetInertialA;
        var posB = parentState.Position + offsetInertialB;

        // Immediate position separation along the radial direction (keeps orbits coplanar)
        if (separationDistance > 0)
        {
            var radial = parentState.Position.Magnitude > 1e-9
                ? parentState.Position.Normalized
                : Vec3.UnitX;
            posB += radial * separationDistance;
        }

        return (new StateVector(posA, parentState.Velocity),
                new StateVector(posB, parentState.Velocity));
    }

    /// <summary>Mass-weighted CoM in assembly frame.</summary>
    private static Vec3 ComputeComLocal(IReadOnlyList<CraftAssemblyPart> parts)
    {
        if (parts.Count == 0) return Vec3.Zero;
        double massSum = 0;
        var weighted = Vec3.Zero;
        foreach (var p in parts)
        {
            if (p.MassKg is double m && m > 0)
            {
                massSum += m;
                weighted += p.MassPoint * m;
            }
        }
        if (massSum > 0) return weighted / massSum;
        var sum = Vec3.Zero;
        foreach (var p in parts) sum += p.LocalPose.Position;
        return sum / parts.Count;
    }

    private static Dictionary<int, Vec3> BuildDefaultPositions(IReadOnlyList<BodyRecord> bodies)
    {
        var map = new Dictionary<int, Vec3>();
        foreach (var b in bodies)
            map[b.Id] = Vec3.Zero;
        return map;
    }
}

/// <summary>Rails vessel plus optional inventory and export metadata in a <see cref="World"/>.</summary>
public readonly record struct WorldVessel(
    RailsVessel Vessel,
    ResourceInventory? Inventory,
    IReadOnlyList<string>? PartNames = null,
    string? Sit = null,
    IReadOnlyList<CraftAssemblyPart>? AssemblyParts = null,
    Quat? Attitude = null,
    bool OnRails = true,
    HashSet<string>? ActivatedPartIds = null,
    IReadOnlyDictionary<string, Craft.ParachuteState>? ParachuteStates = null,
    IReadOnlyDictionary<string, double>? PartTemperatures = null,
    IReadOnlyList<Vessel.ManoeuvreNode>? ManoeuvreNodes = null,
    int ManoeuvreSelectedIndex = -1,
    double? Throttle = null,
    Vec3? LandedBodyFixed = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Crew = null,
    VesselKind Kind = VesselKind.Craft,
    string? FlagPlanter = null,
    string? LaunchSite = null,
    IReadOnlyDictionary<string, double>? ThrustLimits = null,
    IReadOnlyDictionary<string, Craft.DeployState>? DeployStates = null,
    double? LastEcAdvanceUt = null,
    IReadOnlyDictionary<string, bool>? EngineModes = null,
    IReadOnlyDictionary<string, bool>? EngineAutoSwitch = null,
    IReadOnlyDictionary<string, string>? DockedNames = null,
    IReadOnlyDictionary<string, bool>? LightStates = null,
    IReadOnlyDictionary<string, double>? PanelAngles = null,
    IReadOnlyDictionary<string, bool>? ConverterStates = null,
    IReadOnlyDictionary<string, bool>? HibernationStates = null,
    IReadOnlyDictionary<string, bool>? HibernateOnWarp = null,
    IReadOnlyDictionary<string, string>? ScienceStates = null,
    IReadOnlyDictionary<string, string>? SelectedVariants = null,
    Physics.EvaLadderHold? EvaHold = null,
    IReadOnlyDictionary<string, bool>? WheelSteerEnabled = null,
    IReadOnlyDictionary<string, bool>? WheelSteerInvert = null,
    IReadOnlyDictionary<string, bool>? WheelSteerAutoAdjust = null,
    IReadOnlyDictionary<string, bool>? GrappleFreePivot = null,
    string? TypeName = null,
    string? PlaqueText = null,
    IReadOnlyDictionary<string, Craft.ActionAssignments>? ActionAssignmentsByPart = null,
    Craft.ActionGroupStates? ActionGroups = null,
    string? Target = null,
    IReadOnlyDictionary<string, bool>? BrokenParts = null,
    IReadOnlyDictionary<string, Robotics.ServoState>? ServoStates = null,
    IReadOnlyDictionary<string, string>? InventoryStates = null,
    IReadOnlyDictionary<string, double>? PartSkinTemperatures = null,
    Vec3? AngularVelocity = null,
    IReadOnlyDictionary<string, double>? CoreEnergies = null, // plan 687: core thermal energy (kJ) by part instance id
    Periapsis.Sim.SpaceObjects.AsteroidState? SpaceObject = null, // plan 688: the asteroid a <see cref="VesselKind.SpaceObject"/> vessel is (its VESSEL node, whole)
    string? Pid = null, // plan 777
    string? ControlPartId = null, // plan 1380 (see below)
    IReadOnlyDictionary<string, string>? ExternalModuleStates = null); // plan 1611: per part, the MODULE nodes an external module provider saved (text). Plan 1380: the part the player chose with "Control from here" (the save's ref); null = the first command part. Dropped when that part leaves the vessel. Plan 777: the vessel's own id, unique and never reused (the save's pid); a name is for display only, two vessels may share one

/// <summary>Result of <see cref="World.TryDock"/>.</summary>
public readonly record struct DockResult(bool Success, string? Reason, string? HostPortId = null)
{
    public static DockResult Ok(string? hostPortId = null) => new(true, null, hostPortId);
    public static DockResult Fail(string reason) => new(false, reason);
}

/// <summary>Result of <see cref="World.Undock"/>.</summary>
public readonly record struct UndockResult(bool Success, string? Reason, int NewVesselIndex)
{
    public static UndockResult Ok(int newIndex) => new(true, null, newIndex);
    public static UndockResult Fail(string reason) => new(false, reason, -1);
}

/// <summary>Plan 747: where one decoupler cuts in <see cref="World.DecouplerSplit"/>. <c>ChildIds</c> are the parts hanging off its explosive node (they leave with everything beyond them, the decoupler stays); <c>CutParentEdge</c> also cuts the edge to its parent (the decoupler then leaves with its own subtree, as an omni decoupler or one whose explosive node faces its parent does).</summary>
public readonly record struct DecouplerCut(IReadOnlyList<string> ChildIds, bool CutParentEdge);
