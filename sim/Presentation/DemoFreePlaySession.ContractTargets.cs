// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>Plan 426: where the contracts want the player to be, for the map, the tracking station and the flight view.</summary>
public sealed partial class DemoFreePlaySession
{
    private ContractTargetSet? _contractTargets;
    private double _contractTargetsUt = double.NaN;
    private bool _contractTargetsOffered;
    private bool _contractTargetsStale = true;

    /// <summary>How often the targets are made again while nothing about the contracts changed, universal seconds.</summary>
    public const double ContractTargetsRefreshSeconds = 0.5;

    /// <summary>
    /// Plan 636: the argument of periapsis the ghost orbit is drawn with. The contract (Pe, Ap, inclination) leaves it and the node free; 45 degrees keeps the periapsis, the apoapsis and the two nodes
    /// from sitting on one another so each can be read. [H]
    /// </summary>
    public const double ContractOrbitArgumentOfPeriapsisDegrees = 45.0;

    /// <summary>
    /// The orbit targets and waypoints of the accepted contracts, and also of the offered ones with <paramref name="includeOffered"/> (the tracking station shows those, as the install's settings say). Cached for half a
    /// second of game time and made again when a contract changes. Empty outside a career game.
    /// </summary>
    public ContractTargetSet ContractTargets(bool includeOffered)
    {
        if (!ContractsActive)
            return ContractTargetSet.Empty;
        var ut = World.UniversalTime;
        if (_contractTargets is not null && !_contractTargetsStale && _contractTargetsOffered == includeOffered && System.Math.Abs(ut - _contractTargetsUt) < ContractTargetsRefreshSeconds)
            return _contractTargets;
        _contractTargets = BuildContractTargets(includeOffered, ut);
        _contractTargetsUt = ut;
        _contractTargetsOffered = includeOffered;
        _contractTargetsStale = false;
        return _contractTargets;
    }

    /// <summary>The contracts changed: the next <see cref="ContractTargets"/> is made again.</summary>
    private void InvalidateContractTargets()
    {
        _contractTargetsStale = true;
        _targetWaypointCheckedUt = double.NaN; // plan 484: a waypoint target looks again whether its contract is still there
    }

    private BodyRecord? BodyNamed(string? name)
    {
        foreach (var b in World.Bodies)
        {
            if (string.Equals(b.Name, name, StringComparison.Ordinal))
                return b;
        }
        return null;
    }

    private ContractTargetSet BuildContractTargets(bool includeOffered, double ut)
    {
        var engine = Contracts!;
        var orbits = new List<ContractOrbitTarget>();
        var waypoints = new List<ContractWaypointTarget>();
        var bodyIds = new HashSet<int>();
        VesselObservation? primary = PrimaryVesselIndex >= 0 && PrimaryVesselIndex < World.Vessels.Count ? ContractObservationOf(PrimaryVesselIndex) : null;
        var inv = CultureInfo.InvariantCulture;
        foreach (var contract in engine.Active.Concat(includeOffered ? engine.Offered : Enumerable.Empty<Contract>()))
        {
            var offered = contract.State == ContractState.Offered;
            if (!offered && !contract.IsMilestone && BodyNamed(contract.Body) is { } contractBody)
                bodyIds.Add(contractBody.Id);
            var title = MissionControl.TitleOf(contract);
            foreach (var p in contract.Parameters)
            {
                if (p.State != ParameterState.Incomplete || BodyNamed(p.Body) is not { } body || (body.EquatorialRadius ?? 0.0) <= 0.0)
                    continue;
                if (!offered)
                    bodyIds.Add(body.Id);
                switch (p.Kind)
                {
                    case ParameterKind.ReachOrbit when p.PeriapsisAltitude is double pe && p.ApoapsisAltitude is double ap:
                    {
                        var radius = body.EquatorialRadius!.Value;
                        var rPe = radius + pe;
                        var rAp = radius + System.Math.Max(ap, pe);
                        var elements = new OrbitalElements((rPe + rAp) / 2.0, (rAp - rPe) / (rAp + rPe), (p.InclinationDegrees ?? 0.0) * OrbitalMath.DegToRad, ContractOrbitArgumentOfPeriapsisDegrees * OrbitalMath.DegToRad, 0.0, 0.0, ut, body.Id);
                        var match = !offered && primary is { } vessel ? engine.OrbitMatchOf(p, vessel) : null;
                        var peLabel = ContractTexts.Render(ContractTextKeys.PeriapsisLine, new[] { "", pe.ToString("N0", inv), "" }).Trim();
                        var apLabel = ContractTexts.Render(ContractTextKeys.ApoapsisLine, new[] { "", ap.ToString("N0", inv), "" }).Trim();
                        // The inclination is asked for only when the contract states one; it is marked at the orbit's highest point.
                        var incLabel = p.InclinationDegrees is double wantedInclination ? "AN " + wantedInclination.ToString("0.#", inv) + "°" : "";
                        if (match is { } m)
                        {
                            peLabel += m.PeriapsisOk ? "  ok" : "  " + Signed(m.PeriapsisError) + " m";
                            apLabel += m.ApoapsisOk ? "  ok" : "  " + Signed(m.ApoapsisError) + " m";
                            if (incLabel.Length > 0)
                                incLabel += m.InclinationOk ? "  ok" : "  " + m.InclinationError.ToString("+0.0;-0.0", inv) + "°";
                        }
                        orbits.Add(new ContractOrbitTarget(contract.Id, p.Id, body.Id, body.Name ?? "", body.ShownName ?? "", elements, pe, ap, p.InclinationDegrees ?? 0.0, offered, title, match, peLabel, apLabel, incLabel));
                        break;
                    }
                    case ParameterKind.SurveyPoint when MakeWaypoint(contract, p, body, offered, title) is { } waypoint:
                        waypoints.Add(waypoint);
                        break;
                }
            }
        }
        return new ContractTargetSet(orbits, waypoints, bodyIds);
    }

    /// <summary>
    /// Plan 484: where a survey waypoint is, for a contract's text ("Highlands, 142 km W of the space centre"): the biome there (when the body has a biome map) and, on the home body, the distance and bearing from the
    /// launch pad. Empty when neither is known.
    /// </summary>
    /// <summary>Plan 486: the biome a survey waypoint lies in (its display name), or null when the body has no biome map.</summary>
    public string? SurveyBiomeOf(ContractParameter p)
    {
        if (p.Latitude is not double lat || p.Longitude is not double lon || BodyNamed(p.Body) is not { } body || (body.EquatorialRadius ?? 0.0) <= 0.0)
            return null;
        var unit = BodyFixedFrame.ToCartesian(lat * OrbitalMath.DegToRad, lon * OrbitalMath.DegToRad, 1.0);
        return _biomes?.AtInertialPosition(body.Id, unit * body.EquatorialRadius!.Value, 0.0) is { } biome && !string.IsNullOrEmpty(biome.DisplayName) ? biome.DisplayName : null;
    }

    public string SurveyPlaceText(ContractParameter p)
    {
        if (p.Latitude is not double lat || p.Longitude is not double lon || BodyNamed(p.Body) is not { } body || (body.EquatorialRadius ?? 0.0) <= 0.0)
            return "";
        var radius = body.EquatorialRadius!.Value;
        var unit = BodyFixedFrame.ToCartesian(lat * OrbitalMath.DegToRad, lon * OrbitalMath.DegToRad, 1.0);
        var parts = new List<string>();
        if (_biomes?.AtInertialPosition(body.Id, unit * radius, 0.0) is { } biome && !string.IsNullOrEmpty(biome.DisplayName))
            parts.Add(biome.DisplayName);
        if (body.Id == PadBodyId && PadBodyFixedPosition.SqrMagnitude > 0.0)
        {
            var (distance, bearing) = SurfacePlaces.Between(PadBodyFixedPosition, unit, radius);
            parts.Add(SurfacePlaces.DescribeFrom(distance, bearing, "the space centre"));
        }
        if (WaypointAltitude.Words(p.Band ?? WaypointBand.Ground, p.BandThreshold ?? 0.0) is { Length: > 0 } altitude)
            parts.Add(altitude);
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Plan 587: the distance from the body's centre the marker is drawn at: the ground at the waypoint, or (for a waypoint that asks for a flight altitude) that altitude above sea level. The flight view, the
    /// target and the map all use it. Null for an unknown body.
    /// </summary>
    public double? ContractWaypointMarkerRadius(ContractWaypointTarget waypoint)
    {
        if (ContractWaypointSurfaceRadius(waypoint) is not double ground || BodyNamed(waypoint.Body)?.EquatorialRadius is not double sea)
            return null;
        return WaypointAltitude.MarkerRadius(ground, sea, waypoint.Band, waypoint.BandThreshold);
    }

    private ContractWaypointTarget? MakeWaypoint(Contract contract, ContractParameter p, BodyRecord body, bool offered, string title)
    {
        if (p.Latitude is not double lat || p.Longitude is not double lon)
            return null;
        var sites = contract.Parameters.Where(x => x.Kind == ParameterKind.SurveyPoint).ToList();
        return new ContractWaypointTarget(
            contract.Id, p.Id, body.Id, body.Name ?? "", body.ShownName ?? "", lat, lon,
            p.SiteName is { } site ? ContractTexts.Text(site) : title,
            p.ExperimentId ?? "", ContractTexts.Render(p.TitleKey, p.TitleArgs),
            p.RangeMetres ?? 0.0, p.Band ?? WaypointBand.Ground, p.BandThreshold ?? 0.0, offered, title,
            contract.Number, sites.IndexOf(p) + 1, sites.Count);
    }

    /// <summary>
    /// Plan 484: the survey waypoint of parameter <paramref name="parameterId"/> of contract <paramref name="contractId"/>, whether the contract is offered or accepted, or null when the contract is gone or finished, the
    /// parameter is not a waypoint, or its site is already done. The target, the tracking station and the contract panels all name a waypoint through this.
    /// </summary>
    public ContractWaypointTarget? ContractWaypointFor(int contractId, int parameterId)
    {
        if (!ContractsActive || Contracts!.Book.Find(contractId) is not { IsAlive: true } contract)
            return null;
        var p = contract.Parameters.FirstOrDefault(x => x.Id == parameterId && x.Kind == ParameterKind.SurveyPoint && x.State == ParameterState.Incomplete);
        return p is not null && BodyNamed(p.Body) is { } body && (body.EquatorialRadius ?? 0.0) > 0.0
            ? MakeWaypoint(contract, p, body, contract.State == ContractState.Offered, MissionControl.TitleOf(contract))
            : null;
    }

    /// <summary>
    /// The distance from the centre of a waypoint's body to the ground at the waypoint (the dry ground or the sea, as a craft rests on it), metres; the equatorial radius when the body has no height map. Null for an unknown
    /// body. The flight view stands its marker on it.
    /// </summary>
    public double? ContractWaypointSurfaceRadius(ContractWaypointTarget waypoint)
    {
        if (BodyNamed(waypoint.Body) is not { } body || body.EquatorialRadius is not double radius || radius <= 0.0)
            return null;
        var (elevationLatitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(waypoint.BodyFixedUnit);
        return SurfaceQuery.ContactRadius(body, ElevationSampler, elevationLatitude, elevationLongitude);
    }

    /// <summary>
    /// Plan 644: the world index of the vessel an accepted rescue contract strands (the person outside, or else the stranded craft), or -1 when the contract is not an accepted rescue or its vessel is gone. The
    /// tracking station's "View in tracking station" and its Missions list focus it.
    /// </summary>
    public int StrandedVesselIndex(int contractId)
    {
        if (!ContractsActive || Contracts!.Book.Find(contractId) is not { State: ContractState.Active } contract)
            return -1;
        // Plan 777: the person is found by name (a person's name is their identity), the stranded craft by the id of its part, never by its name (two rescues can strand the same part title).
        foreach (var key in new[] { contract.SpawnedPerson, contract.SpawnedPartId is null ? contract.SpawnedPartVessel : null })
        {
            if (string.IsNullOrEmpty(key))
                continue;
            for (var i = 0; i < World.Vessels.Count; i++)
            {
                var entry = World.Vessels[i];
                if (entry.Kind is VesselKind.Eva or VesselKind.Craft && string.Equals(entry.Vessel.Name, key, StringComparison.Ordinal))
                    return i;
            }
        }
        if (contract.SpawnedPartId is { } partId)
        {
            for (var i = 0; i < World.Vessels.Count; i++)
            {
                if (HoldsPart(World.Vessels[i], partId))
                    return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// Plan 1511: true when <paramref name="entry"/> is the person or craft an accepted rescue (or part-recovery) contract strands, found the way <see cref="StrandedVesselIndex"/> finds it but for any
    /// vessel record (a load decides the active vessel before the records are in the world). Such a vessel is the contract's, never chosen as the controlled vessel by a load.
    /// </summary>
    public bool IsContractStranded(WorldVessel entry)
    {
        if (!ContractsActive || entry.Kind is not (VesselKind.Eva or VesselKind.Craft))
            return false;
        foreach (var contract in Contracts!.Active)
        {
            if (contract.SpawnedPartId is { } partId && HoldsPart(entry, partId))
                return true;
            foreach (var key in new[] { contract.SpawnedPerson, contract.SpawnedPartId is null ? contract.SpawnedPartVessel : null })
            {
                if (!string.IsNullOrEmpty(key) && string.Equals(entry.Vessel.Name, key, StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Plan 814: how close, in metres, one of the player's vessels must be for a stranded vessel to become the player's (rendezvous or boarding range): 300 m, the owner's recollection of the original (2026-11-01).</summary>
    public double StrandedOwnedWithinMetres { get; set; } = 300.0;

    /// <summary>
    /// Plan 814: true when vessel <paramref name="index"/> is the person or craft of an accepted rescue (or part-recovery) contract and is not the player's yet: it is not the controlled vessel and none of
    /// the player's own vessels (anything else that is not stranded, debris, a flag or a rock) is within <see cref="StrandedOwnedWithinMetres"/> on the same body. Such a vessel cannot be flown, switched to or recovered.
    /// </summary>
    public bool IsUnownedStranded(int index)
    {
        if (!ContractsActive || index < 0 || index >= World.Vessels.Count)
            return false;
        var stranded = new HashSet<int>();
        foreach (var contract in Contracts!.Active)
        {
            if (StrandedVesselIndex(contract.Id) is var found and >= 0)
                stranded.Add(found);
        }
        if (!stranded.Contains(index))
            return false;
        if (index == PrimaryVesselIndex)
        {
            // The vessel in hand is the player's, unless it is only the stranded one the world's slot 0 holds in the space centre or tracking station: with no vessel of the player's anywhere, nothing is controlled.
            for (var j = 0; j < World.Vessels.Count; j++)
            {
                if (j != index && !stranded.Contains(j) && World.Vessels[j].Kind is VesselKind.Craft or VesselKind.Eva && !IsUncontrollableVessel(j))
                    return false;
            }
            return true;
        }
        var bodyId = World.Vessels[index].Vessel.DominantBodyId;
        var body = FindBody(World, bodyId);
        if (PositionOf(index, body) is not { } here)
            return true;
        for (var j = 0; j < World.Vessels.Count; j++)
        {
            if (j == index || stranded.Contains(j) || World.Vessels[j].Kind is not (VesselKind.Craft or VesselKind.Eva) || World.Vessels[j].Vessel.DominantBodyId != bodyId || IsUncontrollableVessel(j))
                continue;
            if (PositionOf(j, body) is { } other && (other.Position - here.Position).Magnitude <= StrandedOwnedWithinMetres)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Plan 644: the vessels the accepted rescue contracts strand (the person outside, the stranded craft). A launch from the hub clears the world for the new craft; these are put back after it, because the
    /// contract was accepted in Mission Control before the launch and its person has to be out there when the flight starts.
    /// </summary>
    private List<WorldVessel> StrandedVesselsToKeep()
    {
        var kept = new List<WorldVessel>();
        if (!ContractsActive)
            return kept;
        foreach (var contract in Contracts!.Active)
        {
            foreach (var name in new[] { contract.SpawnedPerson, contract.SpawnedPartId is null ? contract.SpawnedPartVessel : null })
            {
                if (string.IsNullOrEmpty(name))
                    continue;
                foreach (var entry in World.Vessels)
                {
                    if (entry.Kind is VesselKind.Eva or VesselKind.Craft && string.Equals(entry.Vessel.Name, name, StringComparison.Ordinal) && !kept.Contains(entry))
                        kept.Add(entry);
                }
            }
            if (contract.SpawnedPartId is { } partId)
            {
                foreach (var entry in World.Vessels)
                {
                    if (entry.Kind is VesselKind.Craft && HoldsPart(entry, partId) && !kept.Contains(entry))
                        kept.Add(entry);
                }
            }
        }
        return kept;
    }

    /// <summary>Plan 777: true when the vessel holds the part with this instance id (the id a rescue contract recorded, unique for good).</summary>
    private static bool HoldsPart(WorldVessel entry, string partId)
    {
        if (entry.AssemblyParts is not { } parts)
            return false;
        foreach (var part in parts)
        {
            if (string.Equals(part.PartInstanceId, partId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string Signed(double value) => (value >= 0 ? "+" : "-") + System.Math.Abs(value).ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// The surface distance in metres from the controlled vessel to each waypoint of its body that is within <paramref name="rangeMetres"/> (plan 426: the flight view marks the ones near enough to see). Nearest first;
    /// empty when the vessel has no position or no waypoint is near.
    /// </summary>
    public IReadOnlyList<(ContractWaypointTarget Waypoint, double DistanceMetres)> ContractWaypointsNear(double rangeMetres)
    {
        if (!ContractsActive || PrimaryVesselIndex < 0 || PrimaryVesselIndex >= World.Vessels.Count || ContractObservationOf(PrimaryVesselIndex) is not { BodyFixed: { } fixedPosition } vessel)
            return Array.Empty<(ContractWaypointTarget, double)>();
        var result = new List<(ContractWaypointTarget, double)>();
        foreach (var waypoint in ContractTargets(false).Waypoints)
        {
            if (!string.Equals(waypoint.Body, vessel.Body, StringComparison.Ordinal) || fixedPosition.Magnitude <= 0.0)
                continue;
            var cosine = System.Math.Clamp(Vec3.Dot(fixedPosition, waypoint.BodyFixedUnit) / fixedPosition.Magnitude, -1.0, 1.0);
            var distance = System.Math.Acos(cosine) * fixedPosition.Magnitude;
            if (distance <= rangeMetres)
                result.Add((waypoint, distance));
        }
        result.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        return result;
    }
}
