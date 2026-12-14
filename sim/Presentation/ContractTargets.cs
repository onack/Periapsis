// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// An orbit a contract asks for, as the map draws it (plan 426): a closed ghost orbit about the body with its periapsis and apoapsis marked, and, while the controlled vessel is in a bound orbit of that body,
/// how near it is. The ghost has the contract's periapsis, apoapsis and inclination; its other angles are free in the contract and drawn as zero.
/// </summary>
public sealed record ContractOrbitTarget(
    int ContractId,
    int ParameterId,
    int BodyId,
    string Body,
    string ShownBody,
    OrbitalElements Elements,
    double PeriapsisAltitude,
    double ApoapsisAltitude,
    double InclinationDegrees,
    bool Offered,
    string Title,
    OrbitMatch? Match,
    string PeriapsisLabel,
    string ApoapsisLabel,
    string InclinationLabel = "")
{
    /// <summary>The key of the line and the markers: the contract and the parameter.</summary>
    public int OwnerId => (ContractId * 16) + ParameterId;

    /// <summary>True while the controlled vessel meets all three limits.</summary>
    public bool Matched => Match is { Met: true };
}

/// <summary>A survey waypoint as the map and the flight view draw it (plan 426): a place on a body's surface with a name, the experiment asked for and the trigger range.</summary>
public sealed record ContractWaypointTarget(
    int ContractId,
    int ParameterId,
    int BodyId,
    string Body,
    string ShownBody,
    double LatitudeDegrees,
    double LongitudeDegrees,
    string Name,
    string Experiment,
    string Description,
    double RangeMetres,
    WaypointBand Band,
    double BandThreshold,
    bool Offered,
    string Title,
    int ContractNumber = 0,
    int SiteIndex = 1,
    int SiteCount = 1)
{
    /// <summary>The unit vector from the body's centre to the waypoint, in the body-fixed frame.</summary>
    public Vec3 BodyFixedUnit => BodyFixedFrame.ToCartesian(LatitudeDegrees * OrbitalMath.DegToRad, LongitudeDegrees * OrbitalMath.DegToRad, 1.0);

    /// <summary>Plan 587: the height above sea level the marker is drawn at, or null for the ground.</summary>
    public double? MarkerAltitudeMetres => WaypointAltitude.MarkerAltitudeMetres(Band, BandThreshold);

    /// <summary>Plan 484: the label the markers carry: the contract's number and the site's place in it, "7-2".</summary>
    public string Label => (ContractNumber > 0 ? ContractNumber : ContractId).ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + SiteIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Plan 484: "#7 Survey near Highlands" (the contract's number and title).</summary>
    public string NumberedTitle => (ContractNumber > 0 ? "#" + ContractNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " : "") + Title;

    /// <summary>Plan 484: "Site 2 of 4".</summary>
    public string SiteText => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_ct_site", SiteIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), SiteCount.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Plan 484: the one number that names this waypoint (<see cref="WaypointIds.Pack"/>).</summary>
    public int PackedId => WaypointIds.Pack(ContractId, ParameterId);
}

/// <summary>Plan 587: where above the ground a survey waypoint is drawn, and the words that say so.</summary>
public static class WaypointAltitude
{
    /// <summary>The height above sea level the marker is drawn at: a high band at its threshold, a low (flying, below the threshold) band at half of it, the ground band none (null: on the ground).</summary>
    public static double? MarkerAltitudeMetres(WaypointBand band, double threshold) => band switch
    {
        WaypointBand.High when threshold > 0.0 => threshold,
        WaypointBand.Low when threshold > 0.0 => threshold * 0.5,
        _ => null,
    };

    /// <summary>The radius from the body's centre the marker stands at: the ground, or the drawn altitude above the body's sea level when that is higher.</summary>
    public static double MarkerRadius(double groundRadius, double seaLevelRadius, WaypointBand band, double threshold) =>
        MarkerAltitudeMetres(band, threshold) is double altitude ? System.Math.Max(groundRadius, seaLevelRadius + altitude) : groundRadius;

    /// <summary>"at 70,000 m altitude or higher" style words for a place line; empty for a ground waypoint.</summary>
    public static string Words(WaypointBand band, double threshold) => band switch
    {
        WaypointBand.High => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_ct_above", threshold.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)),
        WaypointBand.Low => Periapsis.Data.Localization.OwnText.Get("#PERI_l4_ct_below", threshold.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)),
        _ => "",
    };
}

/// <summary>Plan 484: a survey waypoint's identity as one integer (the contract and the parameter), for a map pick and a saved target.</summary>
public static class WaypointIds
{
    /// <summary>Parameters of one contract are numbered below this.</summary>
    public const int ParametersPerContract = 256;

    public static int Pack(int contractId, int parameterId) => (contractId * ParametersPerContract) + parameterId;

    public static (int ContractId, int ParameterId) Unpack(int packed) => (packed / ParametersPerContract, packed % ParametersPerContract);
}

/// <summary>What the contracts want of the map (plan 426): orbit targets, waypoints, and the bodies an active contract is about.</summary>
public sealed class ContractTargetSet
{
    public static readonly ContractTargetSet Empty = new(Array.Empty<ContractOrbitTarget>(), Array.Empty<ContractWaypointTarget>(), new HashSet<int>());

    public ContractTargetSet(IReadOnlyList<ContractOrbitTarget> orbits, IReadOnlyList<ContractWaypointTarget> waypoints, ISet<int> bodyIds)
    {
        Orbits = orbits;
        Waypoints = waypoints;
        BodyIds = bodyIds;
    }

    public IReadOnlyList<ContractOrbitTarget> Orbits { get; }

    public IReadOnlyList<ContractWaypointTarget> Waypoints { get; }

    /// <summary>The bodies an accepted contract is about (to highlight in the map).</summary>
    public ISet<int> BodyIds { get; }

    public bool IsEmpty => Orbits.Count == 0 && Waypoints.Count == 0 && BodyIds.Count == 0;
}
