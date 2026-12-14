// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>Where a vessel is, in the terms a player uses (plan 123).</summary>
public enum VesselSituation
{
    /// <summary>On the ground: held in place, or the controlled vessel resting on a surface.</summary>
    Landed,

    /// <summary>Below the atmosphere line on a path that comes back to the surface.</summary>
    Flying,

    /// <summary>Above the atmosphere line, on a path that comes back to the surface.</summary>
    SubOrbital,

    /// <summary>On a bound orbit whose periapsis clears the atmosphere (or the surface when there is none).</summary>
    Orbiting,

    /// <summary>On an unbound path (eccentricity of 1 or more).</summary>
    Escaping,

    /// <summary>Plan 411: floating in the sea (a part in the water, held up by buoyancy, or at rest on the sea-level plane over deep water).</summary>
    Splashed,
}

/// <summary>One row of <see cref="DemoFreePlaySession.VesselList"/> (plan 123).</summary>
/// <param name="Index">Index in the world's vessel list; 0 is the controlled vessel.</param>
/// <param name="Name">The vessel's name.</param>
/// <param name="Kind">The vessel's kind.</param>
/// <param name="BodyId">The body it is at (its dominant body).</param>
/// <param name="BodyName">That body's name from the data, or an id label when it has none.</param>
/// <param name="Situation">Landed, flying, sub-orbital, orbiting or escaping.</param>
/// <param name="DistanceMetres">Straight-line distance from the controlled vessel; null at another body.</param>
/// <param name="IsControlled">True for the controlled vessel.</param>
/// <param name="IsTarget">True for the targeted vessel.</param>
/// <param name="CanSwitch">True when <c>SwitchControlTo</c> would accept it.</param>
/// <param name="SwitchRefusal">Why not, when CanSwitch is false.</param>
/// <param name="CanTarget">True when it can be set as the target.</param>
/// <param name="Biome">The localized biome under it (plan 210), or null over a body without a biome map.</param>
public sealed record VesselListEntry(
    int Index,
    string Name,
    VesselKind Kind,
    int BodyId,
    string BodyName,
    VesselSituation Situation,
    double? DistanceMetres,
    bool IsControlled,
    bool IsTarget,
    bool CanSwitch,
    string? SwitchRefusal,
    bool CanTarget,
    string? Biome = null,
    string? TypeName = null,
    SpaceObjectRow? SpaceObject = null,
    bool Stranded = false);

public sealed partial class DemoFreePlaySession
{
    /// <summary>Plan 814: the line for a rescue contract's stranded vessel that is not the player's yet (Fly, Recover, switching).</summary>
    public const string StrandedRefusal = "stranded: not yours until one of your vessels comes near";

    /// <summary>
    /// Why control cannot move to vessel <paramref name="index"/>, or null when it can (plan 123: the one set of
    /// rules <see cref="SwitchControlTo"/> and the vessel list share). Any vessel, wherever it is, on any body; not
    /// the controlled one, a flag or a released clamp.
    /// </summary>
    public string? SwitchRefusal(int index)
    {
        if (index <= PrimaryVesselIndex || index >= World.Vessels.Count)
            return "no such vessel";
        if (World.Vessels[index].Kind == VesselKind.Flag)
            return "a flag cannot be controlled";
        if (World.Vessels[index].Kind == VesselKind.GroundFixture)
            return "a released clamp cannot be controlled";
        if (World.Vessels[index].Kind == VesselKind.SpaceObject)
            return (World.Vessels[index].SpaceObject?.IsComet == true ? "a comet" : "an asteroid") + " cannot be controlled";
        if (IsUncontrollableVessel(index))
            return "debris cannot be controlled";
        if (IsUnownedStranded(index))
            return StrandedRefusal;
        return null;
    }

    /// <summary>
    /// Make vessel <paramref name="index"/> the target. Refuses the controlled vessel, a released clamp and an
    /// index out of range; returns null, or why not. A flag can be targeted, as <see cref="CycleTarget"/> allows.
    /// </summary>
    public string? SetTarget(int index)
    {
        if (index <= PrimaryVesselIndex || index >= World.Vessels.Count)
            return "no such vessel";
        if (World.Vessels[index].Kind == VesselKind.GroundFixture)
            return "a released clamp cannot be targeted";
        _targetPartId = null; // plan 1350: the whole vessel (SetTargetPort sets the port after this)
        TargetVesselIndex = index;
        return null;
    }

    /// <summary>
    /// Every vessel of the flight, controlled one first and then by distance (unknown distance last), each with its
    /// situation, whether control can move to it and whether it is the target (plan 123).
    /// </summary>
    public IReadOnlyList<VesselListEntry> VesselList()
    {
        var rows = new List<VesselListEntry>();
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return rows;
        var haveReference = TryPrimaryPhys(out var primaryPhys, out var primaryBody);
        var unknownSeen = UntrackedSpaceObjectCount() == 0 || UnknownObjectsDetectable; // plan 772
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var entry = World.Vessels[i];
            if (!unknownSeen && entry.Kind == VesselKind.SpaceObject && entry.SpaceObject is { IsTracked: false })
                continue; // plan 772: the station's level (or a survey telescope in space) does not detect it
            var bodyId = entry.Vessel.DominantBodyId;
            var body = FindBody(World, bodyId);
            var controlled = i == PrimaryVesselIndex;
            var state = haveReference ? PositionOf(i, body) : null;

            double? distance = null;
            if (controlled)
                distance = 0;
            else if (haveReference && body.Id == primaryBody.Id && state is { } s)
                distance = (s.Position - primaryPhys.Position).Magnitude;

            var landed = controlled
                ? IsVesselLanded(i)
                : entry.LandedBodyFixed is not null;
            var splashed = controlled ? IsSplashed : landed && IsSplashedVessel(i);
            var refusal = controlled ? "already controlled" : SwitchRefusal(i);
            rows.Add(new VesselListEntry(
                i,
                string.IsNullOrEmpty(entry.Vessel.Name) ? "vessel " + i : entry.Vessel.Name!,
                entry.Kind,
                bodyId,
                body.ShownName ?? "body " + bodyId, // plan 2353: text (the row's BodyName is shown; no caller keys on it)
                ClassifySituation(landed, body, state, splashed),
                distance,
                controlled,
                TargetVesselIndex == i,
                refusal is null,
                refusal,
                !controlled && entry.Kind != VesselKind.GroundFixture,
                entry.Kind == VesselKind.SpaceObject ? null : BiomeOfVessel(i)?.DisplayName,
                VesselTypes.Effective(entry.Kind, entry.Vessel.Name, entry.TypeName),
                SpaceObjectRowOf(i),
                IsUnownedStranded(i)));
        }

        rows.Sort((a, b) =>
        {
            if (a.IsControlled != b.IsControlled)
                return a.IsControlled ? -1 : 1;
            if (a.DistanceMetres.HasValue != b.DistanceMetres.HasValue)
                return a.DistanceMetres.HasValue ? -1 : 1;
            var byDistance = (a.DistanceMetres ?? 0).CompareTo(b.DistanceMetres ?? 0);
            return byDistance != 0 ? byDistance : a.Index.CompareTo(b.Index);
        });
        return rows;
    }

    /// <summary>
    /// Situation from the vessel's state about its body: Escaping at eccentricity 1 or more; Orbiting when the
    /// periapsis clears the atmosphere line (the surface when the body has no atmosphere); otherwise Flying below the
    /// atmosphere line and SubOrbital above it [H].
    /// </summary>
    private static VesselSituation ClassifySituation(bool landed, BodyRecord body, (Vec3 Position, Vec3 Velocity)? state, bool splashed = false)
    {
        if (splashed)
            return VesselSituation.Splashed;
        if (landed)
            return VesselSituation.Landed;
        if (state is not { } s || body.Mu <= 0 || s.Position.SqrMagnitude <= 0)
            return VesselSituation.SubOrbital;
        var radius = body.EquatorialRadius ?? 0;
        var line = body.AtmosphereTopAltitude is double top && top > 0 ? top : 0;
        var r = s.Position.Magnitude;
        var h = Vec3.Cross(s.Position, s.Velocity);
        var evec = (s.Position * (s.Velocity.SqrMagnitude - body.Mu / r)
            - s.Velocity * Vec3.Dot(s.Position, s.Velocity)) * (1.0 / body.Mu);
        var e = evec.Magnitude;
        if (e >= 1.0)
            return VesselSituation.Escaping;
        var periapsis = h.SqrMagnitude / body.Mu / (1.0 + e);
        if (periapsis - radius > line)
            return VesselSituation.Orbiting;
        return r - radius < line ? VesselSituation.Flying : VesselSituation.SubOrbital;
    }
}
