// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Math;
using Periapsis.Sim.Science;

namespace Periapsis.Sim.Contracts;

/// <summary>A part aboard a vessel: its instance id and its definition name.</summary>
public readonly record struct PartRef(string Id, string Name);

/// <summary>
/// What the engine sees of one vessel at one moment (plan 421): the session builds one per vessel every second and the engine evaluates the parameters against them. Altitudes are above sea level
/// and speeds are relative to the body's surface in or near the air and orbital in space (<c>[H]</c>, <c>docs/36</c> section 4.4). Orbit values are null when the vessel is landed or not on a bound orbit.
/// </summary>
public sealed record VesselObservation(
    string Name,
    string Body,
    ContractSituation Situation,
    double AltitudeMetres,
    double SpeedMetresPerSecond,
    double AirDensity,
    double? ApoapsisAltitude,
    double? PeriapsisAltitude,
    double? InclinationDegrees,
    bool IsPerson,
    IReadOnlyList<string> Crew,
    IReadOnlyList<PartRef> Parts,
    IReadOnlyList<PartRef> ActivatedParts,
    string VesselType = "Ship",
    int CrewCapacity = 0,
    IReadOnlyList<string>? CrewTraits = null,
    IReadOnlyDictionary<string, double>? Resources = null,
    IReadOnlyList<string>? Capabilities = null,
    Vec3? BodyFixed = null,
    string? Biome = null,
    string? Pid = null,
    IReadOnlyList<int>? HeldRockClasses = null)
{
    /// <summary>Plan 790: true when the vessel holds a captured asteroid of size class <paramref name="sizeClass"/> (0..8) that was undisturbed when grabbed (plan 1384: <see cref="HeldRockClasses"/> lists only those).</summary>
    public bool HoldsRock(int sizeClass) => HeldRockClasses is not null && HeldRockClasses.Contains(sizeClass);

    /// <summary>
    /// Plan 777: what a contract remembers a vessel by: its own id (<see cref="Pid"/>), never its name (two vessels can share a name, and the craft's default name is one every launch gets). A host that gives no id
    /// (a test) is told apart by name.
    /// </summary>
    public string Key => Pid is { Length: > 0 } ? Pid : Name;

    /// <summary>The crew traits aboard (plan 426); empty when the game did not say.</summary>
    public IReadOnlyList<string> TraitsAboard => CrewTraits ?? System.Array.Empty<string>();

    /// <summary>How much of <paramref name="resource"/> the vessel holds (plan 426); 0 when the game did not say or it has none.</summary>
    public double ResourceAmount(string resource) => Resources is not null && Resources.TryGetValue(resource, out var amount) ? amount : 0.0;

    /// <summary>True when the vessel can do <paramref name="capability"/> (<see cref="ContractCapabilities"/>).</summary>
    public bool Can(string capability) => Capabilities is not null && Capabilities.Contains(capability);
}

/// <summary>Plan 486: which conditions of a part test hold for a vessel right now (<see cref="ContractEngine.LiveTest"/>).</summary>
public readonly record struct TestLive(bool Situation, bool Altitude, bool Speed, bool Density);

/// <summary>How near a vessel is to a satellite contract's orbit (plan 426): each of the three limits met or not, and by how much it is off (periapsis and apoapsis in metres, inclination in degrees).</summary>
public readonly record struct OrbitMatch(bool PeriapsisOk, bool ApoapsisOk, bool InclinationOk, double PeriapsisError, double ApoapsisError, double InclinationError)
{
    public bool Met => PeriapsisOk && ApoapsisOk && InclinationOk;
}

/// <summary>What the generator needs to know of a body.</summary>
public sealed record ContractBodyInfo(
    string Name,
    bool IsHome,
    bool IsSun,
    bool HasAtmosphere,
    bool HasOxygen,
    double Radius,
    double AtmosphereTop,
    double SphereOfInfluence,
    double RewardFactor,
    (double LatitudeDegrees, double LongitudeDegrees)? Site = null,
    bool HasSurface = true,
    string? ParentName = null,
    BodyDifficulty? Difficulty = null);

/// <summary>Plan 1441: the orbit of a vessel a configured contract places (the <c>ORBIT</c> node: <c>SMA</c> m, <c>ECC</c>, <c>INC</c>, <c>LPE</c>, <c>LAN</c> degrees, <c>MNA</c> radians, <c>EPH</c> the epoch in seconds, <c>REF</c> the body's index in the body list).</summary>
public sealed record ContractVesselOrbit(double SemiMajorAxis, double Eccentricity, double InclinationDegrees, double ArgumentOfPeriapsisDegrees, double LongitudeOfNodeDegrees, double MeanAnomaly, double Epoch, int ReferenceIndex);

/// <summary>
/// Plan 1441: one vessel a configured contract's <c>SpawnVessel</c> behaviour places: <paramref name="Name"/>, the <paramref name="CraftUrl"/> (relative to <c>GameData</c>), the type, whether it is <paramref name="Owned"/>, and where: on
/// <paramref name="Orbit"/>, or on the ground at the latitude and longitude (<paramref name="AltitudeMetres"/> null = on the terrain; <paramref name="HeightMetres"/> is added). <paramref name="Body"/> is the body's name when the
/// contract gave one (it wins over the orbit's <c>REF</c>).
/// </summary>
public sealed record ContractVesselSpec(string Name, string CraftUrl, string VesselType, bool Owned, string? Body, ContractVesselOrbit? Orbit, double? Latitude, double? Longitude, double? AltitudeMetres, double HeightMetres);

/// <summary>A part that a test contract can ask for.</summary>
public sealed record ContractTestPart(string PartName, string Title, TestSubjectModule Module);

/// <summary>A part that a satellite contract can ask the satellite to carry (the part is unlocked in this game).</summary>
public sealed record ContractPartOption(string PartName, string Title);

/// <summary>
/// Plan 783: one science subject a field research contract could ask for: the experiment (id and title), where (body, situation, biome key and the biome as the player reads it, null when the subject carries none),
/// the subject id the ledger files a result under, and the science still to gain from it.
/// </summary>
public sealed record ResearchSubjectOption(string ExperimentId, string ExperimentTitle, string Body, ScienceSituation Situation, string? BiomeKey, string? BiomeName, string SubjectId, double Remaining, double? SiteDistanceMetres = null);

/// <summary>Plan 1120: a comet the player knows of: its name and orbit type (<c>short</c>, <c>intermediate</c>, <c>long</c>, <c>interstellar</c>).</summary>
public sealed record ContractComet(string Name, string Type);

/// <summary>Plan 1120: an object a survey telescope has just found: its size class, whether it is a comet, and its orbit's inclination (degrees) and eccentricity.</summary>
/// <param name="SizeClass">The size class.</param>
/// <param name="IsComet">True for a comet.</param>
/// <param name="InclinationDegrees">The orbit's inclination.</param>
/// <param name="Eccentricity">The orbit's eccentricity.</param>
/// <param name="NearBodies">Plan 1456: the bodies whose orbit it passes near (<c>SpaceObjectRules.PassesNear</c>); null when the game cannot say, and a mapping contract then counts it wherever it names.</param>
public readonly record struct MappedObject(int SizeClass, bool IsComet, double InclinationDegrees, double Eccentricity, IReadOnlyList<string>? NearBodies = null);

/// <summary>Everything the generator reads from the game (plan 421), built by the session when offers are made.</summary>
public sealed record ContractWorldInfo(
    IReadOnlyList<ContractBodyInfo> Bodies,
    IReadOnlyList<ContractTestPart> TestParts,
    Func<string, bool> PartUnlocked,
    Func<string, string> PartTitle,
    Func<int, string>? NewPersonName,
    Func<string, double, double, bool>? IsLand = null,
    Func<string, string, bool>? PartHasModule = null,
    Func<string, bool>? UnlockedPartHasModule = null,
    Func<string, bool>? PartCanWork = null,
    IReadOnlyList<ContractPartOption>? StrandableParts = null,
    Func<bool>? HasUnlockedProbeCore = null,
    Func<string, bool>? HasUnlockedCapability = null,
    IReadOnlyList<ContractPartOption>? RescueCabins = null,
    Func<string, string, WaypointBand, double, double, double?>? ScienceRemainingAt = null,
    Func<IReadOnlyList<VesselObservation>>? Fleet = null,
    Func<string, IReadOnlyCollection<ScienceSituation>, IReadOnlyList<ResearchSubjectOption>>? ResearchSubjectsAt = null,
    Func<string, double, double, double?>? TerrainHeightAt = null,
    Func<IReadOnlyList<ContractComet>>? Comets = null,
    Func<IReadOnlyList<string>>? ObjectBodies = null,
    Func<bool>? HasUnlockedCrewSeat = null,
    Func<bool>? EvaAllowed = null,
    Func<string, bool>? UnlockedPartModuleType = null)
{
    /// <summary>Plan 1515: false when crew may not go outside yet (the astronaut complex level); true when the game is not asked (a fixture). A person cannot be rescued without it. [H]: the install's contract config states no such rule.</summary>
    public bool EvaUnlocked => EvaAllowed?.Invoke() ?? true;

    /// <summary>Plan 1488: true when a part with a seat is unlocked (a station or an outpost is crewed); true when the game is not asked (a fixture).</summary>
    public bool CrewSeatUnlocked => HasUnlockedCrewSeat?.Invoke() ?? true;

    /// <summary>Plan 1456: the bodies whose orbit at least one object the player can find passes near right now; empty when the game cannot say (a fixture), and a mapping contract then names the home body.</summary>
    public IReadOnlyList<string> ObjectBodiesNow => ObjectBodies?.Invoke() ?? System.Array.Empty<string>();

    /// <summary>Plan 1120: the comets the player knows of right now (tracked, or detectable); empty when the game cannot say (a fixture), and no comet sample is offered then.</summary>
    public IReadOnlyList<ContractComet> CometsNow => Comets?.Invoke() ?? System.Array.Empty<ContractComet>();

    /// <summary>
    /// Plan 814: the height of the ground above sea level (the datum) at a body's latitude and longitude (degrees), metres; null when the game cannot say (a fixture), and a waypoint's altitude window is then
    /// not checked against the terrain.
    /// </summary>
    public double? TerrainHeight(string body, double latitude, double longitude) => TerrainHeightAt?.Invoke(body, latitude, longitude);

    /// <summary>
    /// Plan 783: every vessel the player has right now, as the engine sees them (the same observations it is fed once a second). The expansion contracts look for the stations and outposts around a body in it;
    /// empty when the game cannot say (a fixture), and no expansion is offered then.
    /// </summary>
    public IReadOnlyList<VesselObservation> FleetNow => Fleet?.Invoke() ?? System.Array.Empty<VesselObservation>();

    /// <summary>
    /// Plan 783: the science subjects the player could still gather at <paramref name="body"/> in the given situations: experiments the player has a part for, run in a situation they can run in, with the biome where
    /// the experiment is biome-bound, each with the science the ledger would still bank for it. Empty when the game cannot say (a fixture, a game that earns no science); no field research is offered then.
    /// </summary>
    public IReadOnlyList<ResearchSubjectOption> ResearchSubjectsFor(string body, IReadOnlyCollection<ScienceSituation> situations) =>
        ResearchSubjectsAt?.Invoke(body, situations) ?? System.Array.Empty<ResearchSubjectOption>();

    /// <summary>
    /// Plan 782 (owner, 2026-10-30): the science still to gain from experiment <c>id</c> at a body, in a survey waypoint's band, at a latitude and longitude (degrees): what the ledger would still bank for that
    /// subject. Null when the game cannot say (a fixture, an unknown experiment, a game that earns no science); a survey then places waypoints at random as before.
    /// </summary>
    public double? ScienceRemainingFor(string experimentId, string body, WaypointBand band, double latitude, double longitude) =>
        ScienceRemainingAt?.Invoke(experimentId, body, band, latitude, longitude);

    /// <summary>
    /// Plan 742 (owner design decision, 2026-10-29, an improvement on the original): true when a stranded person can also be put aboard a crewed part. The game lists only parts with seats that are not cockpits and
    /// have a usable EVA hatch, so the person can always climb out. A person is never stranded inside a cockpit or capsule.
    /// </summary>
    public bool CanSpawnCabinRescue => RescueCabins is { Count: > 0 };

    /// <summary>Plan 636: true when a part giving <paramref name="capability"/> (<see cref="ContractCapabilities"/>) is unlocked; true when the game is not asked (a fixture).</summary>
    public bool CapabilityUnlocked(string capability) => HasUnlockedCapability?.Invoke(capability) ?? true;

    /// <summary>Plan 636: false when the game says the player has no probe core unlocked (null: not asked, as in a fixture). A satellite is offered only when this is not false. [H]: the install's contract config states no requirement; the original gates it in code.</summary>
    public bool ProbeCoreAvailable => HasUnlockedProbeCore?.Invoke() ?? true;

    /// <summary>True when the game can put a stranded person in space (it can name one).</summary>
    public bool CanSpawnRescue => NewPersonName is not null;

    /// <summary>Plan 609: true when the game can strand a part or a craft (it has parts to strand).</summary>
    public bool CanSpawnPart => StrandableParts is { Count: > 0 };

    public ContractBodyInfo? Home => Bodies.FirstOrDefault(b => b.IsHome);

    public ContractBodyInfo? Find(string name) => Bodies.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.Ordinal));
}

/// <summary>What the engine asks of the game for a rescue (plan 421): put a stranded person in space, and take one away again.</summary>
public interface IContractHost
{
    /// <summary>Puts a person named <paramref name="person"/> in a circular orbit around <paramref name="body"/> at <paramref name="altitudeMetres"/>; false when it cannot.</summary>
    bool SpawnStranded(string person, string body, double altitudeMetres);

    /// <summary>Removes the stranded person's vessel (the rescue did not finish).</summary>
    void RemoveStranded(string person);

    /// <summary>
    /// Plan 609: strands a one-part craft called <paramref name="vesselName"/> built of <paramref name="partName"/>: in a circular orbit of <paramref name="body"/> at <paramref name="altitudeMetres"/> when
    /// <paramref name="latitudeDegrees"/> is null, else resting on the ground at that latitude and <paramref name="longitudeDegrees"/>. Returns the part's instance id (the engine follows the part through docking
    /// and grabbing by it), or null when it cannot.
    /// </summary>
    string? SpawnStrandedPart(string vesselName, string partName, string body, double altitudeMetres, double? latitudeDegrees, double? longitudeDegrees) => null;

    /// <summary>
    /// Plan 742: strands a one-part craft called <paramref name="vesselName"/> of the crewed part <paramref name="partName"/> with <paramref name="person"/> seated aboard, in a circular orbit of
    /// <paramref name="body"/> at <paramref name="altitudeMetres"/>. Returns the part's instance id, or null when it cannot.
    /// </summary>
    string? SpawnStrandedCabin(string vesselName, string partName, string person, string body, double altitudeMetres) => null;

    /// <summary>Plan 609: removes the stranded craft that still holds <paramref name="partId"/> as its only part (the contract did not finish); a part that is part of another vessel stays.</summary>
    void RemoveStrandedPart(string partId)
    {
    }

    /// <summary>Plan 426: puts tourists in the roster, available for a seat (a tour); false when it cannot.</summary>
    bool AddTourists(IReadOnlyList<string> names) => false;

    /// <summary>Plan 426: takes the tour's tourists out of the roster again (the tour ended).</summary>
    void RemoveTourists(IReadOnlyList<string> names)
    {
    }

    /// <summary>Plan 1405: puts people of a configured contract in the roster, available for a seat; a name already there as the same sort of person stays as it is. False when a name belongs to someone else.</summary>
    bool AddPeople(IReadOnlyList<ContractPerson> people) => false;

    /// <summary>Plan 1405: takes people a configured contract made out of the roster (at once when they are not aboard anything, else as soon as they are back).</summary>
    void RemovePeople(IReadOnlyList<string> names)
    {
    }

    /// <summary>Plan 1405: makes a roster person of <paramref name="type"/> (<c>Crew</c>) with the trait <paramref name="trait"/> (null keeps it).</summary>
    void ChangePerson(string name, string type, string? trait)
    {
    }

    /// <summary>Plan 1429: a configured contract's <c>ChangeVesselOwnership</c>: the vessel with key <paramref name="vesselKey"/> becomes owned or unowned. The game keeps no such flag, so the default does nothing.</summary>
    void SetVesselOwned(string vesselKey, bool owned)
    {
    }

    /// <summary>
    /// Plan 1441 (<c>SpawnVessel</c>): puts the craft of <paramref name="spec"/> in the world (on rails, in orbit or on the ground) and returns the new vessel's key (the id a <see cref="VesselObservation"/> carries), or null
    /// when it cannot (no such craft file, none of its parts known, an unknown body). The default does nothing.
    /// </summary>
    string? SpawnContractVessel(ContractVesselSpec spec) => null;

    /// <summary>Plan 1441: takes a vessel <see cref="SpawnContractVessel"/> made out of the world again (its contract is over). The controlled vessel stays.</summary>
    void RemoveContractVessel(string vesselKey)
    {
    }

    /// <summary>Plan 1405: adds experience points to a roster person (the save's <c>extraXP</c>).</summary>
    void AwardExperience(string name, double points)
    {
    }
}

/// <summary>Plan 1405: a person a configured contract asks the game to put in the roster: name, trait (<c>Pilot</c>, <c>Engineer</c>, <c>Scientist</c>, <c>Tourist</c>), gender and roster type (<c>Tourist</c> or <c>Crew</c>).</summary>
public sealed record ContractPerson(string Name, string Trait, bool Female, string Type);

/// <summary>What happened to a contract, for messages and screens (plan 421).</summary>
public enum ContractNoticeKind
{
    Offered,

    Accepted,

    ParameterComplete,

    ParameterFailed,

    Completed,

    Failed,

    Cancelled,

    Declined,

    Withdrawn,

    DeadlineExpired,

    Milestone,
}

/// <summary>One thing that happened (plan 421): the contract, the parameter when one was involved, and what was paid or charged when anything was.</summary>
public sealed record ContractNotice(ContractNoticeKind Kind, Contract Contract, ContractParameter? Parameter, AppliedReward? Reward, string? Detail = null);
