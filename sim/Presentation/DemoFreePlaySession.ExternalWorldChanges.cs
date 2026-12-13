// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

public sealed partial class DemoFreePlaySession
{
    private IExternalModuleProvider? _externalDefinitionsGivenTo;

    /// <summary>
    /// Plan 2119 (slice 4): carries out what a mod did to the world since the last step (a part it made and put down, a vessel it moved, a part it took into an
    /// inventory). The provider has already made the change in its own world; each one is checked against the sim here, and the answer
    /// (<see cref="IExternalModuleProvider.ConfirmWorldChange"/>) names the sim vessel it became or says why not, and the provider puts its world back then.
    /// </summary>
    private void ApplyExternalWorldChanges(IExternalModuleProvider provider)
    {
        if (!ReferenceEquals(_externalDefinitionsGivenTo, provider))
        {
            _externalDefinitionsGivenTo = provider;
            provider.SupplyPartDefinitions(PartDefinitionByName);
            provider.SupplySurface(ExternalHeightAboveSurface, ExternalSurfaceNormal);
        }
        foreach (var change in provider.TakeWorldChanges())
        {
            string? key = null;
            string? refusal;
            try
            {
                refusal = change switch
                {
                    ExternalPartDropped dropped => DropExternalPart(dropped, out key),
                    ExternalVesselPlaced placed => PlaceExternalVessel(placed, out key),
                    ExternalPartConsumed consumed => ConsumeExternalPart(consumed, out key),
                    ExternalPartAttached attached => AttachExternalPart(attached, out key),
                    ExternalHelmetChanged helmet => SetExternalHelmet(helmet),
                    _ => "unknown change",
                };
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                refusal = e.Message;
            }
            if (refusal is not null)
                Console.Error.WriteLine("[external-modules] a mod's change " + change.GetType().Name + " was not carried out: " + refusal);
            provider.ConfirmWorldChange(change.Key, refusal is null ? key ?? "" : null, refusal);
        }
        ApplyExternalCarriedMass(provider);
        foreach (var change in provider.TakePartMassChanges())
            _pendingExternalPartMassKg[(change.VesselKey, change.PartId)] = change.DeltaKg;
        MigrateExternalKit(provider); // plan 2119 (slice 8)
    }

    private readonly Dictionary<(string VesselKey, string PartId), double> _pendingExternalPartMassKg = new();

    /// <summary>The inertial position of a point of the provider's world (the controlled vessel at its origin) and the body there, or null when the controlled vessel is not on one.</summary>
    private (Vec3 Position, Periapsis.Sim.Bodies.BodyRecord Body)? ExternalWorldPoint((double X, double Y, double Z) world)
    {
        if (PrimaryVesselIndex < 0 || PrimaryVesselIndex >= World.Vessels.Count)
            return null;
        var body = FindBody(World, World.Vessels[PrimaryVesselIndex].Vessel.DominantBodyId);
        if (body.EquatorialRadius is not double radius || radius <= 0 || PositionOf(PrimaryVesselIndex, body) is not { } person)
            return null;
        return (person.Position + ExternalWorldFrame.ToInertial(world), body);
    }

    /// <summary>
    /// How far a point of the provider's world is above the surface a dropped item rests on under it (the drawn ground, the pad deck inside its footprint:
    /// <see cref="SurfaceRadiusUnder"/>, the rule <see cref="DroppedRestRadius"/> uses), along the local up; null when there is no surface. Public for tests and the harness.
    /// </summary>
    public double? ExternalHeightAboveSurface((double X, double Y, double Z) world)
    {
        if (ExternalWorldPoint(world) is not { } at || SurfaceRadiusUnder(at.Position, at.Body, World.UniversalTime) is not double surface)
            return null;
        return at.Position.Magnitude - surface;
    }

    /// <summary>
    /// The unit normal of that surface under a point of the provider's world, in the provider's world: the slope of the drawn ground read over a few metres to each
    /// side (the local up where the pad deck's edge makes a step of it, or a height is missing). Null when there is no surface. Public for tests and the harness.
    /// </summary>
    public (double X, double Y, double Z)? ExternalSurfaceNormal((double X, double Y, double Z) world)
    {
        if (ExternalWorldPoint(world) is not { } at || SurfaceRadiusUnder(at.Position, at.Body, World.UniversalTime) is not double here)
            return null;
        var up = at.Position.Normalized;
        var axis = System.Math.Abs(up.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
        var east = Vec3.Cross(axis, up).Normalized;
        var north = Vec3.Cross(up, east).Normalized;
        const double reach = 2.0;
        var radii = new double[4];
        var points = new Vec3[4];
        var offsets = new[] { east * reach, east * -reach, north * reach, north * -reach };
        for (var i = 0; i < 4; i++)
        {
            var p = at.Position + offsets[i];
            if (SurfaceRadiusUnder(p, at.Body, World.UniversalTime) is not double r)
                return ToWorld(up);
            radii[i] = r;
            points[i] = p.Normalized * r;
        }
        // Across the pad deck's edge the sides differ by metres: that is a step, not a slope.
        if (radii.Any(r => System.Math.Abs(r - here) > 1.0))
            return ToWorld(up);
        var normal = Vec3.Cross(points[0] - points[1], points[2] - points[3]).Normalized;
        if (Vec3.Dot(normal, up) < 0)
            normal = normal * -1.0;
        return ToWorld(Vec3.Dot(normal, up) < 0.5 ? up : normal);
        static (double X, double Y, double Z) ToWorld(Vec3 v)
        {
            var w = ExternalWorldFrame.ToInertial((v.X, v.Y, v.Z));
            return (w.X, w.Y, w.Z);
        }
    }

    /// <summary>
    /// What a mod's module added to a part of a craft in flight (an item taken out of a KIS container or put into it) is part of that part's mass: the part's
    /// <see cref="CraftAssemblyPart.ExternalMassKg"/> takes the new value and its <c>MassKg</c> and the inventory's dry mass change by the difference. The controlled craft
    /// also changes the physics state's mass and its centre of mass and inertia follow through <see cref="CommitFreshPrimaryParts"/> (as a change of crew does); another craft
    /// (the one a person on EVA took an item from) goes through <see cref="CommitPartChange"/> (as an EVA construction does). A person's own pack is carried by
    /// <see cref="ApplyExternalCarriedMass"/>, so an EVA vessel is left alone. One count while no change is waiting; a change is a rare event, so the part list is
    /// rebuilt for it. True when the primary vessel's part list changed.
    /// </summary>
    private bool ApplyPendingExternalPartMass()
    {
        if (_pendingExternalPartMassKg.Count == 0)
            return false;
        var pending = _pendingExternalPartMassKg.ToList();
        _pendingExternalPartMassKg.Clear();
        var primaryChanged = false;
        foreach (var ((vesselKey, partId), want) in pending)
        {
            var index = VesselIndexOfKey(vesselKey);
            if (index < 0 || World.Vessels[index].Kind == VesselKind.Eva
                || World.Vessels[index].AssemblyParts is not { Count: > 0 } old || World.Vessels[index].Inventory is not ResourceInventory inv)
                continue;
            var at = -1;
            for (var i = 0; i < old.Count; i++)
                if (string.Equals(old[i].PartInstanceId, partId, StringComparison.Ordinal)) { at = i; break; }
            if (at < 0)
                continue;
            var diff = want - old[at].ExternalMassKg;
            if (System.Math.Abs(diff) < 1e-3) // plan 2333: under a gram is the same mass (a piece's part, seen again after a split, reports it anew)
                continue;
            var fresh = new List<CraftAssemblyPart>(old);
            var mass = (old[at].MassKg ?? 0.0) + diff;
            fresh[at] = old[at] with { MassKg = mass > 0 ? mass : null, ExternalMassKg = want };
            PartListLineage.DerivedByMass(fresh, old);
            if (index != PrimaryVesselIndex)
            {
                // Plan 2333: a piece flying in the bubble keeps its live state (the world's record of it is written only when it touches down; dropping the
                // live state for that record put a piece just off the pad back on a stale trajectory); only its mass follows.
                if (_unpacked.TryGetValue(index, out var live) && World.Vessels[index].LandedBodyFixed is null)
                {
                    World.ReplaceParts(index, fresh, diff);
                    _unpacked[index] = live with { Mass = System.Math.Max(live.Mass + diff, 1e-3) };
                }
                else
                    CommitPartChange(index, fresh, diff, null, null, null);
                continue;
            }
            var dry = inv.DryMassKg + diff;
            if (dry > 0)
                World.ReplaceInventory(PrimaryVesselIndex, inv.WithDryMassKg(dry));
            if (_flight is { Mode: FlightMode.Physics } && _flight.ActivePhysics is { } phys && phys.Mass + diff > 0)
                _flight = _flight.WithPhysics(phys with { Mass = phys.Mass + diff });
            CommitFreshPrimaryParts(old, fresh);
            primaryChanged = true;
        }
        return primaryChanged;
    }

    private readonly Dictionary<string, double> _externalCarriedKg = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 2119 (slice 4): the mass a mod's modules add to a person (what KIS's backpack holds) is part of the person's mass: it is added to their dry mass when it
    /// changes, by the change (the person's own dry mass stays what it was).
    /// </summary>
    private void ApplyExternalCarriedMass(IExternalModuleProvider provider)
    {
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var entry = World.Vessels[i];
            if (entry.Kind != VesselKind.Eva || entry.Inventory is not { } inventory)
                continue;
            var key = ExternalVesselKey(i);
            var carried = provider.CarriedMassKg(key);
            var last = _externalCarriedKg.GetValueOrDefault(key);
            if (System.Math.Abs(carried - last) < 1e-9)
                continue;
            World.ReplaceInventory(i, inventory.WithDryMassKg(System.Math.Max(0.0, inventory.DryMassKg + carried - last)));
            if (carried == 0.0)
                _externalCarriedKg.Remove(key);
            else
                _externalCarriedKg[key] = carried;
        }
    }

    /// <summary>A mod's helmet toggle (KIS's inventory window): the controlled person's helmet goes off or on by the same rule as the part window's action (the air).</summary>
    private string? SetExternalHelmet(ExternalHelmetChanged change)
    {
        var index = VesselIndexOfKey(change.VesselKey);
        if (index < 0 || index != PrimaryVesselIndex || PrimaryKind != VesselKind.Eva)
            return "only the controlled person's helmet is changed by a mod";
        return EvaHelmetOn == change.On ? null : ToggleEvaHelmet();
    }

    private int VesselIndexOfKey(string key)
    {
        for (var i = 0; i < World.Vessels.Count; i++)
            if (string.Equals(ExternalVesselKey(i), key, StringComparison.Ordinal))
                return i;
        return -1;
    }

    private string? DropExternalPart(ExternalPartDropped dropped, out string? key)
    {
        key = null;
        var from = VesselIndexOfKey(dropped.SourceVesselKey);
        if (from < 0)
            return "the vessel the part was dropped from is gone";
        if (PartDefinitionByName(dropped.PartName) is null)
            return "no part named " + dropped.PartName;
        var turn = dropped.TurnInSourcePart is { } t ? new Quat(t.X, t.Y, t.Z, t.W) : (Quat?)null;
        var id = SpawnDroppedPart(dropped.PartName, dropped.PartName, from, dropped.SourcePartId, new Vec3(dropped.Offset.X, dropped.Offset.Y, dropped.Offset.Z), turn);
        if (id is null)
            return "the sim could not make the part " + dropped.PartName + " beside " + dropped.SourcePartId;
        var index = VesselIndexOfPart(id);
        if (index < 0)
            return "the part made was not found";
        key = ExternalVesselKey(index);
        return null;
    }

    /// <summary>
    /// Plan 2119 (slice 4): puts vessel <paramref name="placed"/>.<c>VesselKey</c> where a mod put it: <c>Position</c> is from the controlled vessel (the provider's
    /// world has it at the origin) and the vessel is turned as the provider's transform says. It leaves whatever held it (rails, the ground) and falls from there with
    /// the controlled vessel's velocity, as a dropped item does, and never starts below the ground under it. A vessel of several parts (a base with a part joined to
    /// it) moves as one body: its parts keep their places in it.
    /// </summary>
    private string? PlaceExternalVessel(ExternalVesselPlaced placed, out string? key)
    {
        key = null;
        var index = VesselIndexOfKey(placed.VesselKey);
        if (index < 0)
            return "the vessel is gone";
        if (index == PrimaryVesselIndex)
            return "the controlled vessel is not moved by a mod";
        var entry = World.Vessels[index];
        if (entry.AssemblyParts is not { Count: > 0 } parts)
            return "the vessel has no parts a mod could put down";        var body = FindBody(World, entry.Vessel.DominantBodyId);
        if (PositionOf(PrimaryVesselIndex, body) is not { } person)
            return "the controlled vessel is not on the same body";
        var attitude = ExternalWorldFrame.AttitudeFromWorldRotation(placed.Rotation);
        // The provider's transform of a vessel is its frame's origin (the assembly origin), and a vessel's place in the sim is its centre of mass: the provider shows every
        // vessel shifted by the controlled vessel's centre of mass and away from its own (NativeModuleProvider, plan 2120), so the same two terms take the frame
        // back to the state. Both are nil for a single part with its centre at its own origin; a base with a part joined to it has its centre off the frame's origin
        // (without the terms its parts stood 0.4 m and more from where the mod put them).
        var ownShift = attitude.Rotate(Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(Periapsis.Sim.Craft.CraftAssembly.ComputeCom(parts)));
        var personShift = World.Vessels[PrimaryVesselIndex].AssemblyParts is { Count: > 0 } personParts
            ? EffectiveAttitude.Rotate(Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(Periapsis.Sim.Craft.CraftAssembly.ComputeCom(personParts))) : Vec3.Zero;
        var position = person.Position + ExternalWorldFrame.ToInertial(placed.Position) - personShift + ownShift;
        var rest = DroppedRestRadius(body.Id, position, attitude, parts);
        if (position.Magnitude < rest)
            position = position.Normalized * rest;
        var mass = entry.Inventory?.TotalMassKg ?? 1.0;
        var state = new PhysicsState(body.Id, position, person.Velocity, World.UniversalTime, mass > 0 ? mass : 1.0);
        World.SetLandedBodyFixed(index, null);
        World.ReplaceVessel(index, state.ToRails(body.Mu, entry.Vessel.Name));
        World.SetAttitude(index, attitude);
        _heldAttitudeBodyFixed.Remove(index);
        _unpacked[index] = state;
        key = ExternalVesselKey(index);
        return null;
    }

    /// <summary>
    /// Plan 2119 (slice 4): the vessel a mod took a part from into an inventory goes, when the part was the whole of it (an item lying on the ground). A part of a
    /// craft is not taken this way.
    /// </summary>
    private string? ConsumeExternalPart(ExternalPartConsumed consumed, out string? key)
    {
        key = null;
        var index = VesselIndexOfKey(consumed.VesselKey);
        if (index < 0)
            return "the vessel is gone";
        if (index == PrimaryVesselIndex)
            return "the controlled vessel is not taken by a mod";
        if (World.Vessels[index].AssemblyParts is not { Count: 1 } parts || !string.Equals(parts[0].PartInstanceId, consumed.PartId, StringComparison.Ordinal))
            return "the part is on a craft with others";
        var refusal = RemoveVessel(index, VesselRemoval.Terminate);
        if (refusal is null)
            key = consumed.VesselKey;
        return refusal;
    }
}
