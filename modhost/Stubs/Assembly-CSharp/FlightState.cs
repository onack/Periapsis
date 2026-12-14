// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1629: the game state and flight-view stand-ins the census ranked next (each referenced by at most 2 corpus DLLs): funds and reputation, progress,
// cheats, the navigation waypoint, the flight camera and UI mode, the frame velocity, delta-v, discovery, CommNet, small extensions, orbit snapshots, part
// sets and physical objects. Names and signatures are the corpus's member references (modsigs); behaviour is ours, and every value the host does not
// mirror is labelled [H].

/// <summary>The career's funds. The host mirrors none: a sandbox's 0, and anything is affordable [H].</summary>
public class Funding : ScenarioModule
{
    public static Funding Instance;

    public double Funds { get; set; }

    public static bool CanAfford(float cost) => true;
}

/// <summary>The career's reputation (0 here [H]).</summary>
public partial class Reputation : ScenarioModule
{
    public static Reputation Instance;

    public static float CurrentRep => Instance != null ? Instance.reputation : 0f;

    public float reputation { get; set; }
}

namespace KSPAchievements
{
    public class TargetedLanding : ProgressNode
    {
    }

    public class RecordsAltitude : ProgressNode
    {
        public double record;
    }

    public class CrewRecovery : ProgressNode
    {
    }

    public class FirstLaunch : ProgressNode
    {
    }

    public class ReachSpace : ProgressNode
    {
    }

    /// <summary>The progress nodes of one body.</summary>
    public partial class CelestialBodySubtree : ProgressNode
    {
        public CelestialBody Body;

        /// <summary>Plan 1879: the subtree of a body (Kopernicus's properties loader makes one for the body it loads).</summary>
        public CelestialBodySubtree()
        {
        }

        public CelestialBodySubtree(CelestialBody body)
        {
            Body = body;
        }
    }
}

/// <summary>The progress tracker: every node unreached [H: the host tracks no world firsts through the stand-in].</summary>
public class ProgressTracking : ScenarioModule
{
    private static ProgressTracking _instance;

    public static ProgressTracking Instance => _instance != null ? _instance : _instance = new GameObject("ProgressTracking").AddComponent<ProgressTracking>();

    public KSPAchievements.TargetedLanding KSCLanding = new KSPAchievements.TargetedLanding();
    public KSPAchievements.TargetedLanding runwayLanding = new KSPAchievements.TargetedLanding();
    public KSPAchievements.RecordsAltitude altitudeRecords = new KSPAchievements.RecordsAltitude();
    public KSPAchievements.CelestialBodySubtree celestialBodyHome = new KSPAchievements.CelestialBodySubtree();
    public KSPAchievements.CelestialBodySubtree[] celestialBodyNodes = Array.Empty<KSPAchievements.CelestialBodySubtree>();
    public KSPAchievements.CrewRecovery firstCrewToSurvive = new KSPAchievements.CrewRecovery();
    public KSPAchievements.FirstLaunch firstLaunch = new KSPAchievements.FirstLaunch();
    public KSPAchievements.ReachSpace reachSpace = new KSPAchievements.ReachSpace();

    /// <summary>Whether the node at a path of ids is complete (none is [H]).</summary>
    public bool NodeComplete(params string[] nodeIds) => false;

    /// <summary>
    /// Plan 1636 (host side): one progress subtree per body (Contract Configurator's body requirements look the body up in
    /// <see cref="celestialBodyNodes"/>; with none they threw). Existing subtrees are kept (their marks too); the home body's is also
    /// <see cref="celestialBodyHome"/>.
    /// </summary>
    public void PeriapsisSetBodies(System.Collections.Generic.IEnumerable<CelestialBody> bodies, CelestialBody home)
    {
        var list = new System.Collections.Generic.List<KSPAchievements.CelestialBodySubtree>();
        foreach (var b in bodies)
        {
            var tree = Array.Find(celestialBodyNodes, t => t.Body == b) ?? new KSPAchievements.CelestialBodySubtree { Body = b };
            list.Add(tree);
            if (b == home)
                celestialBodyHome = tree;
        }
        celestialBodyNodes = list.ToArray();
    }

    /// <summary>Plan 1636: the subtree of a body, or null.</summary>
    public KSPAchievements.CelestialBodySubtree GetBodyTree(CelestialBody body) => Array.Find(celestialBodyNodes, t => t.Body == body);

    /// <summary>Plan 1636: the subtree of a body by name, or null.</summary>
    public KSPAchievements.CelestialBodySubtree GetBodyTree(string bodyName) => Array.Find(celestialBodyNodes, t => t.Body != null && t.Body.bodyName == bodyName);
}

/// <summary>The cheat settings: all off.</summary>
public static class CheatOptions
{
    public static bool InfinitePropellant;
    public static bool InfiniteElectricity;
    public static bool NoCrashDamage;
    public static bool IgnoreMaxTemperature;
    public static bool UnbreakableJoints;
    public static bool NonStrictAttachmentOrientation;
    public static bool IgnoreAgencyMindsetOnContracts;
}

/// <summary>A research node's state (values [P]).</summary>
public partial class RDTech : MonoBehaviour
{
    public enum State
    {
        Unavailable = 0,
        Available = 1,
    }

    public enum OperationResult
    {
        Failure = 0,
        Successful = 1,
        NotEnoughScience = 2,
    }

    public string techID = "";
    public string title = "";
    public float scienceCost;
    public State state;
    public List<AvailablePart> partsAssigned = new List<AvailablePart>();
}

/// <summary>The flight's navigation waypoint (the HUD marker): one at most, set by a mod [H: not drawn by the head].</summary>
public class NavWaypoint : MonoBehaviour
{
    private static NavWaypoint _fetch;

    public static NavWaypoint fetch => _fetch != null ? _fetch : _fetch = new GameObject("NavWaypoint").AddComponent<NavWaypoint>();

    public bool IsActive { get; private set; }

    public bool IsBlinking { get; set; }

    public double Latitude { get; private set; }

    public double Longitude { get; private set; }

    public double Altitude { get; private set; }

    public CelestialBody Body { get; private set; }

    public GameObject Visual => gameObject;

    public void Setup(FinePrint.Waypoint waypoint)
    {
        if (waypoint == null)
            return;
        Latitude = waypoint.latitude;
        Longitude = waypoint.longitude;
        Altitude = waypoint.altitude;
        Body = FlightGlobals.currentMainBody;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

    public void Clear()
    {
        IsActive = false;
        Latitude = Longitude = Altitude = 0;
        Body = null;
    }
}

/// <summary>The flight camera: the head owns the view; a mod's placement is kept, nothing moves [H].</summary>
public partial class FlightCamera : MonoBehaviour
{
    /// <summary>A field (as the corpus binds it): the host sets it with the flight world.</summary>
    public static FlightCamera fetch;

    public Camera mainCamera;

    public void SetCamCoordsFromPosition(Vector3 position) => transform.position = position;

    /// <summary>
    /// Plan 2037: the transform the camera follows (PQSManager's PQS wrapper reads it per frame in flight: its position and the PQS target). The head owns
    /// the view and does not hand its target over, so the controlled vessel's transform stands in (the flight camera follows the active vessel [H]).
    /// </summary>
    public Transform Target => FlightGlobals.fetch?.activeVessel?.transform;

    /// <summary>Plan 2037: the camera's altitude above the surface (a field a mod reads: CloudsPQS). The head gives the host no camera height, so 0 [H].</summary>
    public float cameraAlt;

    /// <summary>Plan 2037: the camera's highlighter cycle (ROUtils' drag cube tool calls it; the head has no highlighter [H]).</summary>
    public void CycleCameraHighlighter()
    {
    }
}

/// <summary>The flight UI's mode (values [P]).</summary>
public enum FlightUIMode
{
    STAGING = 0,
    DOCKING = 1,
    MAPMODE = 2,
    MANEUVER_EDIT = 3,
    MANEUVER_INFO = 4,
}

/// <summary>The flight UI mode controller: always staging [H: the head's modes are not mirrored].</summary>
public class FlightUIModeController : MonoBehaviour
{
    /// <summary>A field (as the corpus binds it): the host sets it with the flight world.</summary>
    public static FlightUIModeController Instance;

    public FlightUIMode Mode { get; set; } = FlightUIMode.STAGING;
}

/// <summary>
/// The moving frame's velocity. Plan 1665: the active vessel's surface velocity in the world's axes (the host sets it each step), because our floating origin
/// moves with the craft and the parts' bodies stay still; a mod that adds a part's body velocity to the frame's (the aerodynamics mod does) then reads the
/// craft's speed through the air [H: the original's frame moves only above a speed threshold, where the bodies carry the rest].
/// </summary>
public class Krakensbane : MonoBehaviour
{
    /// <summary>Plan 1665: set by the host's mirror.</summary>
    public static Vector3d PeriapsisFrameVelocity;

    public static Vector3d GetFrameVelocity() => PeriapsisFrameVelocity;

    public static Vector3 GetFrameVelocityV3f() => new Vector3((float)PeriapsisFrameVelocity.x, (float)PeriapsisFrameVelocity.y, (float)PeriapsisFrameVelocity.z);

    public static Vector3d GetLastCorrection() => Vector3d.zero;
}

/// <summary>
/// The kind of a flight log event. Plan 1634: an enum, as Firespitter's and Contract Configurator's signatures name it a value type (the census's new
/// kind check; it was a class). Member names and order [H]: only the type's kind is bound by the corpus.
/// </summary>
public enum FlightEvents
{
    LAUNCH = 0,
    STAGESEPARATION = 1,
    STAGEACTIVATED = 2,
    CROSSED_ALT_THRESHOLD = 3,
    PARTDIED = 4,
    CRASH = 5,
    COLLISION = 6,
    PARTEXPLODED = 7,
    OVERHEAT = 8,
    OVERPRESSURE = 9,
    FLAMEOUT = 10,
    SPLASHDOWN = 11,
    LANDED = 12,
    CREW_KILLED = 13,
    CREW_LEFT_VESSEL = 14,
    VESSEL_DOCKED = 15,
    OTHER = 16,
}

/// <summary>One stage's delta-v (none computed through the stand-in [H]).</summary>
public partial class DeltaVStageInfo
{
    public int stage;
    /// <summary>Plan 1634: single precision, as RasterPropMonitor binds them (were doubles).</summary>
    public float deltaVActual;
    public float deltaVinVac;
    public double deltaVatASL;
    public double TWRActual;
    public double burnTime;
}

/// <summary>A vessel's delta-v: no stages [H: our delta-v is not mirrored].</summary>
public class VesselDeltaV : MonoBehaviour
{
    public List<DeltaVStageInfo> OperatingStageInfo { get; } = new List<DeltaVStageInfo>();

    public double TotalDeltaVActual => 0.0;

    public DeltaVStageInfo GetStage(int stage) => null;
}

/// <summary>How much is known of an object (bit flags, values [P]).</summary>
[Flags]
public enum DiscoveryLevels
{
    None = 0,
    Presence = 1,
    Name = 4,
    StateVectors = 8,
    Appearance = 16,
    Unowned = 29,
    Owned = 31,
}

/// <summary>An untracked object's size class (values [P]).</summary>
public enum UntrackedObjectClass
{
    A = 0,
    B = 1,
    C = 2,
    D = 3,
    E = 4,
    F = 5,
    G = 6,
    H = 7,
    I = 8,
}

/// <summary>What is known of a vessel: a vessel the player has is fully known [H].</summary>
public partial class DiscoveryInfo
{
    public DiscoveryLevels Level { get; private set; } = DiscoveryLevels.Owned;

    public double lastObservedTime => Planetarium.GetUniversalTime();

    public UntrackedObjectClass objectSize => UntrackedObjectClass.A;

    public bool HaveKnowledgeAbout(DiscoveryLevels level) => (Level & level) == level;

    public void SetLevel(DiscoveryLevels level) => Level = level;

    public double GetSignalStrength(double time) => 1.0;

    public static string GetSignalStrengthCaption(double strength) => strength > 0.5 ? "Strong" : "Weak";
}

namespace CommNet
{
    /// <summary>A vessel's control state (flags, values [P]).</summary>
    [Flags]
    public enum VesselControlState
    {
        None = 0,
        Probe = 2,
        Kerbal = 4,
        Partial = 8,
        Full = 16,
        ProbeFull = 18,
        KerbalFull = 20,
    }

    /// <summary>A node of the communication network.</summary>
    public partial class CommNode
    {
        /// <summary>An antenna's strength.</summary>
        public class AntennaInfo
        {
            public double power;
        }

        public AntennaInfo antennaRelay = new AntennaInfo();
        public AntennaInfo antennaTransmit = new AntennaInfo();
    }

    /// <summary>A vessel's link, in full control. Plan 2360: connected and the signal follow the sim's network (<see cref="PeriapsisSetLink"/>); a
    /// link the host has not set is connected at full signal.</summary>
    public partial class CommNetVessel : MonoBehaviour
    {
        public CommNode Comm { get; } = new CommNode();

        public bool IsConnected { get; private set; } = true;

        public double SignalStrength { get; private set; } = 1.0;

        /// <summary>Plan 2360: the sim's link: connected, its signal, and the first hop of the control path (none when not connected).</summary>
        public void PeriapsisSetLink(bool connected, double signal, string firstHopName, bool firstHopHome)
        {
            IsConnected = connected;
            SignalStrength = connected ? signal : 0.0;
            ControlPath.Clear();
            if (!connected)
                return;
            var end = new CommNode { name = firstHopName, displayName = firstHopName, isHome = firstHopHome };
            ControlPath.Add(new CommLink { start = Comm, end = end, hopType = firstHopHome ? HopType.Home : HopType.Relay, PeriapsisSignal = signal });
        }

        public VesselControlState ControlState => VesselControlState.Full;
    }
}

/// <summary>An antenna's kind (values [P]).</summary>
public enum AntennaType
{
    INTERNAL = 0,
    DIRECT = 1,
    RELAY = 2,
}

/// <summary>Enum helpers: an enum's display text is its name [H: no description attributes are read].</summary>
public static partial class EnumExtensions
{
    public static string displayDescription(this Enum e) => e?.ToString() ?? "";
}

/// <summary>List helpers.</summary>
public static class ListExtension
{
    /// <summary>Adds the item unless the list holds it already; returns the item.</summary>
    public static T AddUnique<T>(this IList<T> list, T item)
    {
        if (!list.Contains(item))
            list.Add(item);
        return item;
    }

    /// <summary>Plan 2332 (G): adds each item not in the list already (RealFuels' tank types, the census's ListExtension.AddUniqueRange).</summary>
    public static void AddUniqueRange<T>(this IList<T> list, IEnumerable<T> items)
    {
        foreach (var item in items)
            list.AddUnique(item);
    }

    /// <summary>Plan 2332 (G): the same for a list argument (the census's <c>AddUniqueRange(IList&lt;T&gt;, IList&lt;T&gt;)</c>, the signature the tank module binds).</summary>
    public static void AddUniqueRange<T>(this IList<T> list, IList<T> items)
    {
        foreach (var item in items)
            list.AddUnique(item);
    }

    /// <summary>Shuffles the list in place.</summary>
    public static void Shuffle<T>(this IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = UnityEngine.Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}

/// <summary>An orbit's saved form (its elements and reference body).</summary>
public class OrbitSnapshot
{
    public double semiMajorAxis;
    public double eccentricity;
    public double inclination;
    public double argOfPeriapsis;
    public double LAN;
    public double meanAnomalyAtEpoch;
    public double epoch;
    public int ReferenceBodyIndex;

    public OrbitSnapshot(Orbit orbit)
    {
        if (orbit == null)
            return;
        semiMajorAxis = orbit.semiMajorAxis;
        eccentricity = orbit.eccentricity;
        inclination = orbit.inclination;
        argOfPeriapsis = orbit.argumentOfPeriapsis;
        LAN = orbit.LAN;
        meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch;
        epoch = orbit.epoch;
        ReferenceBodyIndex = orbit.referenceBody != null ? orbit.referenceBody.flightGlobalsIndex : 0;
    }

    public OrbitSnapshot(ConfigNode node)
    {
        double D(string k) => node != null && double.TryParse(node.GetValue(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0.0;
        semiMajorAxis = D("SMA");
        eccentricity = D("ECC");
        inclination = D("INC");
        argOfPeriapsis = D("LPE");
        LAN = D("LAN");
        meanAnomalyAtEpoch = D("MNA");
        epoch = D("EPH");
        ReferenceBodyIndex = (int)D("REF");
    }

    /// <summary>Writes the elements under the names a save uses (<c>SMA</c>, <c>ECC</c>, ... [P]).</summary>
    public void Save(ConfigNode node)
    {
        string S(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        node.AddValue("SMA", S(semiMajorAxis));
        node.AddValue("ECC", S(eccentricity));
        node.AddValue("INC", S(inclination));
        node.AddValue("LPE", S(argOfPeriapsis));
        node.AddValue("LAN", S(LAN));
        node.AddValue("MNA", S(meanAnomalyAtEpoch));
        node.AddValue("EPH", S(epoch));
        node.AddValue("REF", ReferenceBodyIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The orbit back (the reference body by index among the stand-in bodies).</summary>
    public Orbit Load()
    {
        var o = new Orbit
        {
            semiMajorAxis = semiMajorAxis,
            eccentricity = eccentricity,
            inclination = inclination,
            argumentOfPeriapsis = argOfPeriapsis,
            LAN = LAN,
            meanAnomalyAtEpoch = meanAnomalyAtEpoch,
            epoch = epoch,
        };
        var bodies = FlightGlobals.fetch.bodies;
        if (ReferenceBodyIndex >= 0 && ReferenceBodyIndex < bodies.Count)
            o.referenceBody = bodies[ReferenceBodyIndex];
        return o;
    }
}

/// <summary>A set of parts sharing resources: totals are read through the host's vessel totals [H: the whole vessel is one set].</summary>
public partial class PartSet
{
    private HashSet<Part> _parts;

    public PartSet(HashSet<Part> parts) => _parts = parts ?? new HashSet<Part>();

    public HashSet<Part> GetParts() => _parts;

    public void RebuildParts(HashSet<Part> parts) => _parts = parts ?? new HashSet<Part>();

    public void GetConnectedResourceTotals(int resourceId, out double amount, out double maxAmount, bool pulling)
    {
        amount = maxAmount = 0;
        foreach (var p in _parts)
            if (p != null)
                foreach (var r in p.Resources)
                    if (r.info != null && r.info.id == resourceId)
                    {
                        amount += r.amount;
                        maxAmount += r.maxAmount;
                    }
    }
}

/// <summary>A loose physical object (a part's debris): its body only [H: nothing is simulated through the stand-in].</summary>
public class physicalObject : MonoBehaviour
{
    public Rigidbody rb;
    public float origDrag;

    public static physicalObject ConvertToPhysicalObject(Part part, GameObject go)
    {
        if (go == null)
            return null;
        var o = go.GetComponent<physicalObject>() ?? go.AddComponent<physicalObject>();
        o.rb = go.GetComponent<Rigidbody>() ?? go.AddComponent<Rigidbody>();
        return o;
    }
}

/// <summary>An engine as a status source (the readouts some mods list).</summary>
public interface IEngineStatus
{
    string engineName { get; }

    float throttleSetting { get; }

    bool isOperational { get; }

    float normalizedOutput { get; }
}

/// <summary>A module that changes its part's cost.</summary>
public interface IPartCostModifier
{
    float GetModuleCost(float defaultCost, ModifierStagingSituation sit);

    ModifierChangeWhen GetModuleCostChangeWhen();
}
