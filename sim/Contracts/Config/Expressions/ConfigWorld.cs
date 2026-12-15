// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Sim.Contracts.Config.Expressions;

/// <summary>A kerbal as the expression language sees one (the roster entry or a made-up one): name, trait, level, gender (<c>Male</c>/<c>Female</c>), type (<c>Crew</c>, <c>Tourist</c>, <c>Applicant</c>, <c>Unowned</c>).</summary>
public sealed record KerbalValue(string Name, string Trait, int ExperienceLevel, string Gender, string Type, double Experience = 0, string Status = "Available");

/// <summary>A part of the catalogue as the expression language sees it.</summary>
public sealed record PartValue(string Name, string Title, double Cost, double MassTonnes, int CrewCapacity, bool Unlocked, string Category = "None");

/// <summary>A science experiment definition (<c>ScienceExperiment</c>): id and title.</summary>
public sealed record ExperimentValue(string Id, string Title);

/// <summary>A place on a body, degrees.</summary>
public sealed record LocationValue(string Body, double Latitude, double Longitude);

/// <summary>A biome of a body; <see cref="Name"/> is the key the science tables use, <see cref="DisplayName"/> what the player reads.</summary>
public sealed record BiomeValue(string Body, string Name, string DisplayName, bool IsKsc = false);

/// <summary>A waypoint a behaviour generated (follow-up D fills them): name, body, latitude, longitude (degrees), altitude (metres).</summary>
public sealed record WaypointValue(string Name, string Body, double Latitude, double Longitude, double Altitude);

/// <summary>An orbit: apoapsis and periapsis (metres above the surface), inclination (degrees), eccentricity.</summary>
public sealed record OrbitValue(double Apoapsis, double Periapsis, double Inclination, double Eccentricity, string? Body = null);

/// <summary>A length of time in seconds (<c>Duration</c>).</summary>
public sealed record DurationValue(double Seconds);

/// <summary>A node of the contract named in a reference (<c>@/SpawnKerbal.Kerbals()</c>): a behaviour or parameter whose generated outputs a method reads.</summary>
public sealed record NodeRefValue(string Kind, string Name, string Type);

/// <summary>
/// Plan 1396: what the expression language reads of the game, over the sim's own object model: bodies are <see cref="ContractBodyInfo"/>, vessels <see cref="VesselObservation"/>, science subjects
/// <see cref="ResearchSubjectOption"/>; kerbals, parts, experiments and biomes are small records here. Everything is optional: a world that cannot say answers empty, so the validator can run on <see cref="Fake"/>
/// and the evaluator never reads the game directly (plan 1396 follow-up B wires it to the session). Never an engine type.
/// </summary>
public sealed class ConfigWorld
{
    /// <summary>Plan 1676: seconds in a calendar day, what a plain <c>Duration</c> number counts (the contract tuning's day).</summary>
    public double DaySeconds { get; set; } = ExprValues.DefaultDaySeconds;

    /// <summary>
    /// Plan 2355 slice C: a body's internal name to the name a player reads, for prose only (a contract's title, description and row titles). Null keeps the internal name;
    /// identity reads (a <c>targetBody</c> key, a waypoint's body, an orbit's reference) never use it.
    /// </summary>
    public System.Func<string, string?>? BodyShownName { get; set; }

    public IReadOnlyList<ContractBodyInfo> Bodies { get; set; } = System.Array.Empty<ContractBodyInfo>();

    public IReadOnlyList<VesselObservation> Vessels { get; set; } = System.Array.Empty<VesselObservation>();

    public IReadOnlyList<KerbalValue> Kerbals { get; set; } = System.Array.Empty<KerbalValue>();

    public IReadOnlyList<PartValue> Parts { get; set; } = System.Array.Empty<PartValue>();

    public IReadOnlyList<ExperimentValue> Experiments { get; set; } = System.Array.Empty<ExperimentValue>();

    public IReadOnlyList<ResearchSubjectOption> Subjects { get; set; } = System.Array.Empty<ResearchSubjectOption>();

    /// <summary>The biomes of a body (key, display name); empty when the game cannot say.</summary>
    public Func<string, IReadOnlyList<BiomeValue>>? BiomesOf { get; set; }

    /// <summary>Whether the player has reached a body in a progress sense: <c>REACHED</c>, <c>ORBITED</c>, <c>LANDED</c>, <c>ESCAPED</c> or <c>RETURNED_FROM</c> (plan 588's progress tree).</summary>
    public Func<string, string, bool>? BodyProgress { get; set; }

    /// <summary>The next bodies the player has not reached yet, nearest first.</summary>
    public Func<int, IReadOnlyList<string>>? NextUnreached { get; set; }

    public Func<string, double>? SemiMajorAxisOf { get; set; }

    public Func<string, double>? MassOf { get; set; }

    /// <summary>The altitude where a body's science changes from flying to space, and from low flying to high flying (the body's science values).</summary>
    public Func<string, double>? SpaceThresholdOf { get; set; }

    public Func<string, double>? FlyingThresholdOf { get; set; }

    public Func<string, double>? RotationPeriodOf { get; set; }

    /// <summary>True when the body can host the orbit named (<c>Kolniya</c>, <c>Tundra</c>, <c>Synchronous</c> with eccentricity in the second number).</summary>
    public Func<string, string, double, bool>? CanHaveOrbit { get; set; }

    public Func<string, bool>? OrbitalSurveyComplete { get; set; }

    /// <summary>Antenna power of a vessel: <c>transmit</c> or <c>relay</c>, in the game's units.</summary>
    public Func<VesselObservation, string, double>? AntennaPower { get; set; }

    /// <summary>Where a vessel is over its body (latitude and longitude, degrees).</summary>
    public Func<VesselObservation, LocationValue?>? VesselLocation { get; set; }

    /// <summary>The vessel a name stands for: one a <c>VesselParameterGroup</c> <c>define</c>d under that name (<c>Vessel(BaseRover)</c>, <c>[BaseRover]</c>); null when none is.</summary>
    public Func<string, VesselObservation?>? DefinedVessel { get; set; }

    /// <summary>The science already collected from a subject (the ledger's total for it); 0 when the game cannot say.</summary>
    public Func<ResearchSubjectOption, double>? SubjectCollected { get; set; }

    /// <summary>The places in a biome that are hard to reach (<c>Biome.DifficultLocations()</c>).</summary>
    public Func<BiomeValue, IReadOnlyList<LocationValue>>? DifficultLocationsOf { get; set; }

    /// <summary>The biome at a place; null when the game cannot say.</summary>
    public Func<LocationValue, BiomeValue?>? BiomeAt { get; set; }

    /// <summary>Plan 1415: where a named place of a body (a <c>PQSCity</c>: <c>KSC</c>, <c>RockArch00</c>) stands (body, name), geodetic degrees; null when the game has none by that name.</summary>
    public Func<string, string, LocationValue?>? CityLocation { get; set; }

    /// <summary>What a named node of the contract generated (<c>Waypoints</c>, <c>Kerbals</c>); follow-ups C and D fill it. Empty here.</summary>
    public Func<string, string, IReadOnlyList<object>>? NodeOutputs { get; set; }

    // ---- plan 1399: what the runtime reads beyond the expression language ----------------------------------------------------------------

    /// <summary>The key of the vessel the player flies (a parameter outside a <c>VesselParameterGroup</c> tracks it); null when none.</summary>
    public Func<string?>? PrimaryVesselKey { get; set; }

    /// <summary>The height of the ground above sea level at a place (body, latitude, longitude in degrees); null when the game cannot say.</summary>
    public Func<string, double, double, double?>? TerrainHeight { get; set; }

    /// <summary>True when the tech node or part named has been researched (<c>TechResearched</c>).</summary>
    public Func<string, bool>? TechResearched { get; set; }

    /// <summary>The level of a space centre building by its install name (<c>TrackingStation</c>, <c>MissionControl</c>, ...); 1 when the game cannot say.</summary>
    public Func<string, int>? FacilityLevel { get; set; }

    /// <summary>True when part <c>a</c> carries module <c>b</c>.</summary>
    public Func<string, string, bool>? PartHasModule { get; set; }

    /// <summary>True when an unlocked part carries the module named.</summary>
    public Func<string, bool>? ModuleUnlocked { get; set; }

    /// <summary>Plan 2361 (E): true when an unlocked part carries a module of the type named (<c>partModuleType = Engine</c>: the module class and its subclasses).</summary>
    public Func<string, bool>? ModuleTypeUnlocked { get; set; }

    /// <summary>True when the part named is unlocked.</summary>
    public Func<string, bool>? PartUnlocked { get; set; }

    /// <summary>True when an unlocked part gives the capability named (<c>antenna</c>, <c>dock</c>, <c>power</c>).</summary>
    public Func<string, bool>? CapabilityUnlocked { get; set; }

    /// <summary>The contracts of a type that were completed (finished contracts of the book): how many, and when the last one finished; for the <c>CompleteContract</c> requirement.</summary>
    public Func<string, (int Count, double? LastUt)>? CompletedContracts { get; set; }

    /// <summary>The number of contracts of the type that are offered or accepted now.</summary>
    public Func<string, int>? ActiveContracts { get; set; }

    // ---- plan 1405: scan coverage and made-up people --------------------------------------------------------------------------------------

    /// <summary>The percent (0 to 100) of a body covered for a set of scan-type bits (<c>Periapsis.Data.Parts.Modules.ScanTypes</c>); null when the game has no scan coverage.</summary>
    public Func<string, int, double>? ScanCoverage { get; set; }

    /// <summary>Plan 1579: the raw text of a localization key (<c>#autoLOC_...</c>) in the player's language, or null; its <c>@/name</c> values are filled in from the contract after this.</summary>
    public Func<string, string?>? Localize { get; set; }

    /// <summary>Plan 1586: where a contract text that could not be filled in completely is reported (the engine logs it once); null in a bare world.</summary>
    public Action<string>? Warn { get; set; }

    /// <summary>Whether the point (body, latitude, longitude in degrees) is covered for every bit of the set.</summary>
    public Func<string, int, double, double, bool>? ScanLocationCovered { get; set; }

    /// <summary>The names <c>NewKerbal</c> and friends made in this world, so two made-up people never share one.</summary>
    public HashSet<string> UsedKerbalNames { get; } = new(StringComparer.Ordinal);

    public double Funds { get; set; }

    public double StartingFunds { get; set; } = 25000;

    public double Reputation { get; set; }

    public double StartingReputation { get; set; }

    public double Science { get; set; }

    public double StartingScience { get; set; }

    public double UniversalTime { get; set; }

    /// <summary>The prestige of the contract being evaluated: <c>Trivial</c>, <c>Significant</c> or <c>Exceptional</c>.</summary>
    public string Prestige { get; set; } = "Trivial";

    /// <summary>The multiplier of that prestige and the target body, <c>ContractMultiplier()</c>.</summary>
    public double ContractMultiplier { get; set; } = 1.0;

    /// <summary>The persistent data store (<c>$name</c>): written by the <c>Expression</c> behaviour, kept in the save.</summary>
    public IDictionary<string, object?> Store { get; set; } = new Dictionary<string, object?>(StringComparer.Ordinal);

    public Random Random { get; set; } = new();

    public ContractBodyInfo? Body(string name) => Bodies.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    public ContractBodyInfo? Home => Bodies.FirstOrDefault(b => b.IsHome);

    /// <summary>A world over what the generator already reads from the game (bodies, fleet, parts, science subjects).</summary>
    public static ConfigWorld From(ContractWorldInfo info, Random? random = null) => new()
    {
        Bodies = info.Bodies,
        Vessels = info.FleetNow,
        Random = random ?? new Random(),
        TerrainHeight = info.TerrainHeightAt,
        PartHasModule = info.PartHasModule,
        ModuleUnlocked = info.UnlockedPartHasModule,
        ModuleTypeUnlocked = info.UnlockedPartModuleType,
        PartUnlocked = info.PartUnlocked,
        CapabilityUnlocked = info.HasUnlockedCapability,
        SpaceThresholdOf = body => info.Find(body)?.AtmosphereTop ?? 0.0,
    };

    /// <summary>
    /// A small invented system for the validator and the tests: a sun, a home planet with two moons, a gas giant with a moon, a fleet of a rover and a station, a few kerbals, parts and subjects.
    /// Not game data: only so every expression of a contract has something to evaluate against.
    /// </summary>
    public static ConfigWorld Fake(int seed = 1)
    {
        var bodies = new List<ContractBodyInfo>
        {
            new("Sun", false, true, true, false, 261600000, 0, 1e12, 1.0, HasSurface: true),
            new("Kerbin", true, false, true, true, 600000, 70000, 84159286, 1.0, (-0.1, -74.5), true, "Sun"),
            new("Mun", false, false, false, false, 200000, 0, 2429559, 1.5, null, true, "Kerbin"),
            new("Minmus", false, false, false, false, 60000, 0, 2247428, 1.5, null, true, "Kerbin"),
            new("Moho", false, false, false, false, 250000, 0, 9646663, 2.0, null, true, "Sun"),
            new("Eve", false, false, true, false, 700000, 90000, 85109365, 2.0, null, true, "Sun"),
            new("Gilly", false, false, false, false, 13000, 0, 126123, 2.0, null, true, "Eve"),
            new("Duna", false, false, true, false, 320000, 50000, 47921949, 2.0, null, true, "Sun"),
            new("Ike", false, false, false, false, 130000, 0, 1049598, 2.0, null, true, "Duna"),
            new("Dres", false, false, false, false, 138000, 0, 32832840, 2.5, null, true, "Sun"),
            new("Jool", false, false, true, false, 6000000, 200000, 2455985200, 3.0, null, false, "Sun"),
            new("Laythe", false, false, true, true, 500000, 50000, 3723645, 3.0, null, true, "Jool"),
            new("Vall", false, false, false, false, 300000, 0, 2406401, 3.0, null, true, "Jool"),
            new("Tylo", false, false, false, false, 600000, 0, 10856518, 3.0, null, true, "Jool"),
            new("Bop", false, false, false, false, 65000, 0, 993002, 3.0, null, true, "Jool"),
            new("Pol", false, false, false, false, 44000, 0, 1042138, 3.0, null, true, "Jool"),
            new("Eeloo", false, false, false, false, 210000, 0, 119082940, 3.5, null, true, "Sun"),
        };
        var experiments = new[]
        {
            "crewReport", "evaReport", "mysteryGoo", "surfaceSample", "temperatureScan", "barometerScan", "gravityScan", "seismicScan", "atmosphereAnalysis", "asteroidSample", "infraredTelescope",
        }.Select(id => new ExperimentValue(id, id)).ToArray();
        var subjects = new List<ResearchSubjectOption>();
        foreach (var body in bodies.Where(b => b.HasSurface && !b.IsSun))
            foreach (var biome in new[] { "Highlands", "Midlands", "Lowlands", "Shores", "Poles" })
                foreach (var ex in experiments)
                    subjects.Add(new ResearchSubjectOption(ex.Id, ex.Title, body.Name, Periapsis.Sim.Science.ScienceSituation.Landed, biome, biome, $"{ex.Id}@{body.Name}SrfLanded{biome}", 10, 5000));
        var rover = new VesselObservation("Rover One", "Mun", ContractSituation.Landed, 100, 0, 0, null, null, null, false, new[] { "Jebediah Kerman" },
            new[] { new PartRef("p1", "sensorAccelerometer"), new PartRef("p2", "GooExperiment") }, System.Array.Empty<PartRef>(), "Rover", 1);
        var station = new VesselObservation("Station One", "Kerbin", ContractSituation.Orbiting, 250000, 2000, 0, 260000, 240000, 10, false, new[] { "Bill Kerman", "Bob Kerman" },
            new[] { new PartRef("p3", "dockingPort2") }, System.Array.Empty<PartRef>(), "Station", 4);
        return new ConfigWorld
        {
            Bodies = bodies,
            Vessels = new[] { rover, station },
            Kerbals = new[]
            {
                new KerbalValue("Jebediah Kerman", "Pilot", 3, "Male", "Crew"),
                new KerbalValue("Valentina Kerman", "Pilot", 2, "Female", "Crew"),
                new KerbalValue("Bill Kerman", "Engineer", 1, "Male", "Crew"),
                new KerbalValue("Bob Kerman", "Scientist", 1, "Male", "Crew"),
            },
            Parts = new[]
            {
                new PartValue("sensorAccelerometer", "Accelerometer", 600, 0.005, 0, true, "Science"),
                new PartValue("GooExperiment", "Goo", 400, 0.1, 0, true, "Science"),
                new PartValue("mk1pod", "Mk1 Pod", 600, 0.8, 1, true, "Pods"),
                new PartValue("dockingPort2", "Docking Port", 200, 0.05, 0, false, "Coupling"),
            },
            Experiments = experiments,
            Subjects = subjects,
            DefinedVessel = name => name.Length > 0 ? rover : null,
            SubjectCollected = s => 0,
            DifficultLocationsOf = b => new[] { new LocationValue(b.Body, 10, 10) },
            BiomesOf = body => new[] { new BiomeValue(body, "Highlands", "Highlands"), new BiomeValue(body, "Shores", "Shores"), new BiomeValue(body, "Shores_KSC", "KSC Shores", true) },
            BodyProgress = (body, kind) => body is "Kerbin" or "Mun",
            NextUnreached = n => new[] { "Minmus", "Duna" }.Take(n).ToList(),
            SemiMajorAxisOf = body => body switch { "Kerbin" => 13599840256, "Duna" => 20726155264, "Jool" => 68773560320, "Mun" => 12000000, "Minmus" => 47000000, "Laythe" => 27184000, _ => 1e9 },
            MassOf = body => 5.29e22,
            RotationPeriodOf = body => 21600,
            CanHaveOrbit = (body, kind, ecc) => body is "Kerbin" or "Duna",
            OrbitalSurveyComplete = body => false,
            ScanCoverage = (body, bits) => 50.0,
            ScanLocationCovered = (body, bits, lat, lon) => false,
            AntennaPower = (v, kind) => 5e6,
            VesselLocation = v => new LocationValue(v.Body, 1.5, 20.5),
            BiomeAt = l => new BiomeValue(l.Body, "Highlands", "Highlands"),
            CityLocation = (body, city) => new LocationValue(body, 5.0, 40.0),
            Random = new Random(seed),
        };
    }
}
