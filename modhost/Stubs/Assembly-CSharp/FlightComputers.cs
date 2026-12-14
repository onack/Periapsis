// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1642 (ADR-020): the members the load census listed for the autopilot mod (MechJeb2.dll, MechJebLibBindings.dll) and the flight engineer
// (KerbalEngineer.dll): their vessel simulators read engines, decouplers, drag cubes, physics curves and orbits, and their windows read the camera,
// the staging list and the crew dialog. Names and signatures are the mods' member references (modsigs); behaviour is ours: numbers our sim does not
// mirror into the stand-in are the stock parts' config values or zero, each labelled [H].

/// <summary>How a part is attached (values [P]).</summary>
public enum AttachModes
{
    STACK = 0,
    SRF_ATTACH = 1,
}

/// <summary>Whether a save is allowed now (values [P]; the layer always allows it).</summary>
public enum ClearToSaveStatus
{
    CLEAR = 0,
    NOT_IN_ATMOSPHERE = 1,
    NOT_UNDER_ACCELERATION = 2,
    NOT_WHILE_MOVING_OVER_SURFACE = 3,
    NOT_WHILE_THROTTLED_UP = 4,
    NOT_WHILE_ABOUT_TO_CRASH = 5,
    NOT_WHILE_ON_A_LADDER = 6,
    NOT_IN_SAFE_SITUATION = 7,
    NOT_WHILE_IN_SPACE_EMERGENCY = 8,
}

/// <summary>A wheel's kind (values [P]).</summary>
public enum WheelType
{
    FREE = 0,
    MOTORIZED = 1,
    LEG = 2,
}

/// <summary>Something a map can discover (the type only).</summary>
public interface IDiscoverable
{
}

/// <summary>A craft as the editor builds it.</summary>
public interface IShipconstruct
{
    List<Part> Parts { get; }
}

/// <summary>Plan 1683: a flight vessel is a ship construct too (its <c>Parts</c>); without it the interface call had no entry point.</summary>
public partial class Vessel : IShipconstruct
{
}

/// <summary>A module that can turn the vessel: its torque about the three axes, positive and negative.</summary>
public interface ITorqueProvider
{
    void GetPotentialTorque(out Vector3 pos, out Vector3 neg);
}

/// <summary>The vessel's control callback: the mod writes the controls for the next step.</summary>
public delegate void FlightInputCallback(FlightCtrlState st);

public partial class Part
{
    public AttachModes attachMode = AttachModes.STACK;
    public bool ActivatesEvenIfDisconnected;
    public string NoCrossFeedNodeKey = "";
    public int PhysicsSignificance;
    public float bodyLiftMultiplier = 1f;
    public bool fuelCrossFeed = true;
    public List<Part> fuelLookupTargets = new List<Part>();
    public string initialVesselName = "";
    public Vessel.ControlLevel isControlSource = Vessel.ControlLevel.NONE;
    public float prefabMass;
    public Rigidbody rb;
    public int resourcePriorityOffset;
    public bool resourcePriorityUseParentInverseStage;
    // Plan 1946: our own choice, a tolerance so floating-point leftovers count as empty (owner, 2026-11-22). With 0, MechJeb's
    // fuel-flow simulation drained leftovers in ever smaller steps and hit its step limit (plan 1940).
    public double resourceRequestRemainingThreshold = 1e-8;
    public bool stagingOn = true;
    public double thermalInternalFluxPrevious;

    /// <summary>Whether the part shows a staging icon (it has a staged module) [H: true when any module is staged].</summary>
    public bool hasStagingIcon
    {
        get
        {
            foreach (var m in Modules)
                if (m is ModuleEngines || m is ModuleDecouplerBase || m is ModuleParachute)
                    return true;
            return false;
        }
    }

    public AttachNode FindAttachNode(string nodeId) => attachNodes.Find(n => n.id == nodeId);

    /// <summary>The mass of physicsless children [H: 0, the layer gives every part its mass].</summary>
    public float GetPhysicslessChildMass() => 0f;

    public int GetResourcePriority() => resourcePriorityOffset;
}

public partial class Vessel
{
    /// <summary>How well a vessel or part can be controlled (values [P]).</summary>
    public enum ControlLevel
    {
        NONE = 0,
        PARTIAL_UNMANNED = 1,
        PARTIAL_MANNED = 2,
        FULL = 3,
    }

    public Vector3 MOI;
    public FlightInputCallback OnFlyByWire;
    public Vector3d acceleration_immediate;
    public Vector3 angularMomentum;
    public Vector3d angularVelocityD;
    public Vector3d east;
    public Vector3d north;
    public ConfigNode flightPlanNode = new ConfigNode("FLIGHTPLAN");
    public Vector3d graviticAcceleration;
    public double launchTime;
    public MapObject mapObject;
    public ProtoTargetInfo pTI = new ProtoTargetInfo();
    public PatchedConicRenderer patchedConicRenderer;
    public double speedOfSound = 340;
    public double totalMass;

    public void UpdateResourceSetsIfDirty()
    {
    }
}

public partial class CelestialBody
{
    public double atmosphereGasMassLapseRate;

    /// <summary>Plan 1861: the body's rotation (Kopernicus's body patch reads it; the stand-in keeps the identity, nothing spins [H]).</summary>
    public QuaternionD rotation = QuaternionD.identity;
    public FloatCurve atmospherePressureCurve = new FloatCurve();
    public bool atmospherePressureCurveIsNormalized;
    public double atmospherePressureSeaLevel = 101.325;
    public FloatCurve atmosphereTemperatureCurve = new FloatCurve();
    public bool atmosphereTemperatureCurveIsNormalized;
    public double atmosphereTemperatureLapseRate;
    public FloatCurve atmosphereTemperatureSunMultCurve = new FloatCurve();
    public bool atmosphereUsePressureCurve = true;
    public bool atmosphereUseTemperatureCurve = true;
    public FloatCurve axialTemperatureSunMultCurve = new FloatCurve();
    public FloatCurve latitudeTemperatureBiasCurve = new FloatCurve();
    public FloatCurve latitudeTemperatureSunMultCurve = new FloatCurve();
    public double minOrbitalDistance;
    public double rotationAngle;
    public float[] timeWarpAltitudeLimits = { 0, 0, 0, 0, 0, 0, 0, 0 };

    private MapObject _mapObject;

    /// <summary>
    /// Plan 1842: the body's map object (stock: a component the map view makes for each body). Made on first use, with this body as its
    /// <c>celestialBody</c> and type <c>CelestialBody</c>; the same object on every call. Read by <see cref="PlanetariumCamera.targets"/>.
    /// </summary>
    public MapObject MapObject
    {
        get
        {
            if (_mapObject == null)
            {
                _mapObject = new GameObject(bodyName ?? "body").AddComponent<global::MapObject>();
                _mapObject.type = global::MapObject.ObjectType.CelestialBody;
                _mapObject.celestialBody = this;
                // Plan 1861: a map icon's renderer (Kopernicus's sun-flare patch reads its enabled flag each frame; nothing is drawn here). Plan 1875: a mesh
                // renderer, the type the patch asks for (GetComponent<MeshRenderer>() on a plain Renderer was null and its LateUpdate threw).
                _mapObject.gameObject.AddComponent<UnityEngine.MeshRenderer>();
                // Plan 1861: the icon's pick sphere (Kopernicus's sun-flare patch reads its radius each frame; nothing is picked here).
                _mapObject.gameObject.AddComponent<UnityEngine.SphereCollider>();
            }
            return _mapObject;
        }
    }

    public void GetLatLonAlt(Vector3d worldPos, out double lat, out double lon, out double alt)
    {
        lat = GetLatitude(worldPos);
        lon = GetLongitude(worldPos);
        alt = GetAltitude(worldPos);
    }

    public Vector2d GetLatitudeAndLongitude(Vector3d worldPos, bool notUsed = false) => new Vector2d(GetLatitude(worldPos), GetLongitude(worldPos));
}


public partial class Orbit
{
    public double ObTAtEpoch;
    public double altitude;
    public double closestTgtApprUT;
    public double eccentricAnomaly;
    public double meanMotion;
    public double orbitalEnergy;

    public delegate int FindClosestPointsDelegate(Orbit p, Orbit s, ref double CD, ref double CCD, ref double FFp, ref double FFs, ref double SFp, ref double SFs, double epsilon, int maxIterations, ref int iterationCount);

    /// <summary>The closest points of two orbits [H: not solved; 0 found].</summary>
    public static FindClosestPointsDelegate FindClosestPoints = (Orbit p, Orbit s, ref double CD, ref double CCD, ref double FFp, ref double FFs, ref double SFp, ref double SFs, double epsilon, int maxIterations, ref int iterationCount) => 0;

    private double Mu => referenceBody != null ? referenceBody.gravParameter : 0;

    public double GetEccentricAnomaly(double tA)
    {
        var e = eccentricity;
        return 2 * Math.Atan(Math.Sqrt((1 - e) / (1 + e)) * Math.Tan(tA / 2));
    }

    /// <summary>Seconds from now to the true anomaly <paramref name="tA"/> (radians), counted from <paramref name="UT"/>.</summary>
    public double GetDTforTrueAnomaly(double tA, double wrapAfterSeconds) => TimeOfTrueAnomaly(tA, StartUT) - StartUT;

    /// <summary>
    /// Plan 1897: the true anomaly <paramref name="T"/> seconds after periapsis (the argument is the time since periapsis, as <see cref="getObtAtUT"/>
    /// returns it, which MechJeb passes in). It was read as a UT: the mean anomaly was taken from the epoch's, so MechJeb's circularisation state
    /// (<c>OrbitExtensions.RightHandedStateVectorsAtUT</c>) was the state at some other point of the orbit, and the apoapsis node came out 1413 m/s
    /// (the periapsis point) where the vis-viva of the same orbit needs 933 m/s.
    /// </summary>
    public double TrueAnomalyAtT(double T)
    {
        var n = Mu > 0 && semiMajorAxis > 0 ? Math.Sqrt(Mu / (semiMajorAxis * semiMajorAxis * semiMajorAxis)) : 0;
        return n > 0 ? PeriapsisTrueFromMeanPublic(Wrap(n * T, 2 * Math.PI)) : 0.0;
    }

    private double PeriapsisTrueFromMeanPublic(double m)
    {
        var saved = meanAnomaly;
        meanAnomaly = m;
        PeriapsisRefreshAnomalies();
        var t = trueAnomaly;
        meanAnomaly = saved;
        PeriapsisRefreshAnomalies();
        return t;
    }

    public double GetOrbitalStateVectorsAtTrueAnomaly(double tA, double UT, bool worldToLocal, out Vector3d pos, out Vector3d vel)
    {
        var t = TimeOfTrueAnomaly(tA, UT);
        pos = getRelativePositionAtUT(t);
        vel = getOrbitalVelocityAtUT(t);
        return t;
    }

    public Vector3d GetRelativeVel() => getOrbitalVelocityAtUT(Planetarium.GetUniversalTime());

    public Vector3d GetRotFrameVel(CelestialBody refBody) => Vector3d.zero;

    public double getOrbitalSpeedAt(double time) => getOrbitalVelocityAtUT(time).magnitude;

    public Vector3d getTruePositionAtUT(double UT) => getPositionAtUT(UT);

    public void UpdateFromOrbitAtUT(Orbit orbit, double UT, CelestialBody toBody)
    {
        LAN = orbit.LAN;
        argumentOfPeriapsis = orbit.argumentOfPeriapsis;
        eccentricity = orbit.eccentricity;
        epoch = orbit.epoch;
        inclination = orbit.inclination;
        meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch;
        semiMajorAxis = orbit.semiMajorAxis;
        period = orbit.period;
        referenceBody = toBody ?? orbit.referenceBody;
    }
}

public partial struct Vector3d
{
    public static Vector3d left => new Vector3d(-1, 0, 0);

    /// <summary>Plan 1680: the components, invariant culture (mods log vectors; the type's name told nothing) [H: the original's format].</summary>
    public override string ToString() =>
        "[" + x.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + ", " + y.ToString("G6", System.Globalization.CultureInfo.InvariantCulture)
        + ", " + z.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + "]";

    public double this[int i]
    {
        get => i == 0 ? x : i == 1 ? y : z;
        set
        {
            if (i == 0)
                x = value;
            else if (i == 1)
                y = value;
            else
                z = value;
        }
    }

    public static Vector3d Lerp(Vector3d a, Vector3d b, double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return a + (b - a) * t;
    }

    public static Vector3d Max(Vector3d a, Vector3d b) => new Vector3d(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));

    public static Vector3d Scale(Vector3d a, Vector3d b) => new Vector3d(a.x * b.x, a.y * b.y, a.z * b.z);

    public void Scale(Vector3d s)
    {
        x *= s.x;
        y *= s.y;
        z *= s.z;
    }

    public void Normalize()
    {
        var m = magnitude;
        if (m > 1e-15)
        {
            x /= m;
            y /= m;
            z /= m;
        }
        else
        {
            x = y = z = 0;
        }
    }
}

namespace UnityEngine
{
    public partial struct QuaternionD
    {
        public static bool operator ==(QuaternionD a, QuaternionD b) => Math.Abs(a.x - b.x) < 1e-12 && Math.Abs(a.y - b.y) < 1e-12 && Math.Abs(a.z - b.z) < 1e-12 && Math.Abs(a.w - b.w) < 1e-12;

        public static bool operator !=(QuaternionD a, QuaternionD b) => !(a == b);

        public override bool Equals(object obj) => obj is QuaternionD q && this == q;

        public override int GetHashCode() => HashCode.Combine(x, y, z, w);

        public static double Angle(QuaternionD a, QuaternionD b)
        {
            var dot = Math.Min(1.0, Math.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w));
            return 2.0 * Math.Acos(dot) * 180.0 / Math.PI;
        }

        public static QuaternionD LookRotation(Vector3d forward, Vector3d up)
        {
            var q = Quaternion.LookRotation(forward, up);
            return new QuaternionD(q.x, q.y, q.z, q.w);
        }
    }
}

public partial class Planetarium
{
    public partial struct CelestialFrame
    {
        public Vector3d WorldToLocal(Vector3d r) => new Vector3d(Vector3d.Dot(r, X), Vector3d.Dot(r, Y), Vector3d.Dot(r, Z));
    }

    /// <summary>
    /// The inertial frame with Z up, as the stock game's: its axes are the world's X, world Z and world Y (the world is Y up, the north pole is world Y).
    /// Orbit vectors from <see cref="Orbit.getRelativePositionAtUT"/> are world axes, so <c>WorldToLocal</c> swaps Y and Z (the same map as
    /// <see cref="Orbit.PeriapsisWorldToInertial"/>). The identity here made MechJeb's north pole the sim's equatorial Y axis: its launch heading for
    /// inclination 0 came out 48.97 degrees (plan 1862).
    /// </summary>
    public static CelestialFrame Zup = new CelestialFrame { X = new Vector3d(1, 0, 0), Y = new Vector3d(0, 0, 1), Z = new Vector3d(0, 1, 0) };

    public static Vector3d right => new Vector3d(1, 0, 0);

    public static Vector3d up => new Vector3d(0, 1, 0);

    public QuaternionD rotation = QuaternionD.identity;
}

public partial class FlightGlobals
{
    public static ClearToSaveStatus ClearToSave() => ClearToSaveStatus.CLEAR;

    public static bool ForceSetActiveVessel(Vessel v) => SetActiveVessel(v);

    public static double getExternalTemperature(double altitude, CelestialBody body) => body != null ? body.GetTemperature(altitude) : PhysicsGlobals.SpaceTemperature;

    public static double getStaticPressure() => ActiveVessel != null ? ActiveVessel.staticPressurekPa : 0.0;

    public static double getStaticPressure(double altitude, CelestialBody body) => body != null ? body.GetPressure(altitude) : 0.0;

    public static double getStaticPressure(Vector3d position) => getStaticPressure(position, currentMainBody);

    public static double ship_geeForce => ActiveVessel != null ? ActiveVessel.geeForce : 0.0;

    public static double ship_latitude => ActiveVessel != null ? ActiveVessel.latitude : 0.0;

    public static double ship_longitude => ActiveVessel != null ? ActiveVessel.longitude : 0.0;

    public static Orbit ship_orbit => ActiveVessel != null ? ActiveVessel.orbit : null;

    public static Vector3d ship_position => ActiveVessel != null ? (Vector3d)ActiveVessel.transform.position : Vector3d.zero;
}

public partial class PhysicsGlobals
{
    /// <summary>A lifting surface's curves (from Physics.cfg; empty here [H]).</summary>
    public class LiftingSurfaceCurve
    {
        public string name = "";
        public FloatCurve liftCurve = new FloatCurve();
        public FloatCurve liftMachCurve = new FloatCurve();
        public FloatCurve dragCurve = new FloatCurve();
        public FloatCurve dragMachCurve = new FloatCurve();
    }

    /// <summary>The drag cube surface curves (from Physics.cfg; empty here [H]). A value type, as the autopilot mod binds it.</summary>
    public struct SurfaceCurvesList
    {
        public FloatCurve dragCurveMultiplier;
        public FloatCurve dragCurveSurface;
        public FloatCurve dragCurveTail;
        public FloatCurve dragCurveTip;
    }

    public static SurfaceCurvesList SurfaceCurves = new SurfaceCurvesList
    {
        dragCurveMultiplier = new FloatCurve(), dragCurveSurface = new FloatCurve(), dragCurveTail = new FloatCurve(), dragCurveTip = new FloatCurve(),
    };

    public static bool ApplyDragToNonPhysicsParts => true;

    public static LiftingSurfaceCurve BodyLiftCurve { get; } = new LiftingSurfaceCurve();

    public static float BodyLiftMultiplier => (float)Value("bodyLiftMultiplier", 1.0);

    /// <summary>Plan 1648: settable (the aerodynamics mod writes it; kept for the process, our sim does not read it).</summary>
    public static float DragCubeMultiplier
    {
        get => DragCubeMultiplierValue;
        set => DragCubeMultiplierValue = value;
    }

    public static FloatCurve DragCurveCd { get; } = new FloatCurve();

    public static FloatCurve DragCurveCdPower { get; } = new FloatCurve();

    public static FloatCurve DragCurveMultiplier { get; } = new FloatCurve();

    public static FloatCurve DragCurvePseudoReynolds { get; } = new FloatCurve();

    public static float DragMultiplier => (float)Value("dragMultiplier", 8.0);

    public static float KerbalCrewMass => (float)Value("kerbalCrewMass", 0.09375);
}

public partial class DragCube
{
    // The engine's fields (ROUtils' drag cube tool reads and writes them) with the properties over them.
    public float[] area = new float[6];
    public float[] drag = new float[6];
    public float[] depth = new float[6];
    public float[] dragModifiers = { 1, 1, 1, 1, 1, 1 };
    public Vector3 center;
    public Vector3 size;

    public float[] Area { get => area; set => area = value; }
    public float[] Drag { get => drag; set => drag = value; }
    public float[] Depth { get => depth; set => depth = value; }
    public float[] DragModifiers { get => dragModifiers; set => dragModifiers = value; }
    public Vector3 Center { get => center; set => center = value; }
    public Vector3 Size { get => size; set => size = value; }

    /// <summary>The cube as the part config's <c>cube = </c> line writes it: name, then area, drag and depth per face, the centre and the size.</summary>
    public string SaveToString()
    {
        var sb = new System.Text.StringBuilder(name ?? "");
        for (var i = 0; i < 6; i++)
            sb.Append(", ").Append(area[i].ToString("G6", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(drag[i].ToString("G6", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(depth[i].ToString("G6", System.Globalization.CultureInfo.InvariantCulture));
        foreach (var v in new[] { center.x, center.y, center.z, size.x, size.y, size.z })
            sb.Append(", ").Append(v.ToString("G6", System.Globalization.CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}

public partial class DragCubeList
{
    private Part _part;

    public PhysicsGlobals.LiftingSurfaceCurve BodyLiftCurve = PhysicsGlobals.BodyLiftCurve;
    public FloatCurve DragCurveCd = PhysicsGlobals.DragCurveCd;
    public FloatCurve DragCurveCdPower = PhysicsGlobals.DragCurveCdPower;
    public FloatCurve DragCurveMultiplier = PhysicsGlobals.DragCurveMultiplier;
    public PhysicsGlobals.SurfaceCurvesList SurfaceCurves = PhysicsGlobals.SurfaceCurves;

    public Part Part => _part;

    public float[] AreaOccluded { get; } = new float[6];
    public float[] WeightedArea { get; } = new float[6];
    public float[] WeightedDepth { get; } = new float[6];
    public float[] WeightedDrag { get; } = new float[6];

    public void SetPart(Part part) => _part = part;

    public void SetDrag(Vector3 direction, float mach)
    {
    }

    /// <summary>Sums the weighted faces of the cubes.</summary>
    public void SetDragWeights()
    {
        for (var i = 0; i < 6; i++)
        {
            WeightedArea[i] = 0;
            WeightedDrag[i] = 0;
            WeightedDepth[i] = 0;
        }
        foreach (var c in Cubes)
            for (var i = 0; i < 6; i++)
            {
                WeightedArea[i] += c.Weight * c.Area[i];
                WeightedDrag[i] += c.Weight * c.Drag[i];
                WeightedDepth[i] += c.Weight * c.Depth[i];
            }
    }

}

public partial class FloatCurve
{
    public FloatCurve(Keyframe[] keys)
        : this()
    {
        foreach (var k in keys ?? Array.Empty<Keyframe>())
            Add(k.time, k.value, k.inTangent, k.outTangent);
    }
}

/// <summary>A decoupler's common part.</summary>
public class ModuleDecouplerBase : PartModule
{
    [KSPField]
    public float ejectionForce = 10f;

    [KSPField]
    public string explosiveNodeID = "top";

    [KSPField]
    public bool isOmniDecoupler;

    [KSPField(isPersistant = true)]
    public bool isDecoupled;

    [KSPField(isPersistant = true)]
    public bool staged = true;

    /// <summary>
    /// The node the decoupler fires. Plan 1686: the layer's part tree names its nodes after the linked part, not the config's node ids, so a config id
    /// not found is the node towards the parent [H: in a craft rooted above the decoupler (the pod) the side that leaves is the decoupler with its
    /// subtree either way: a stack decoupler's lower stage hangs from it, a radial one carries its booster]. It was null and the autopilot's
    /// staging threw on every decoupler.
    /// </summary>
    public AttachNode ExplosiveNode
    {
        get
        {
            if (part == null)
                return null;
            var node = part.FindAttachNode(explosiveNodeID);
            if (node != null)
                return node;
            if (part.srfAttachNode != null && part.srfAttachNode.attachedPart != null && part.srfAttachNode.attachedPart == part.parent)
                return part.srfAttachNode;
            foreach (var n in part.attachNodes)
                if (n != null && n.attachedPart != null && n.attachedPart == part.parent)
                    return n;
            return part.attachNodes.Count > 0 ? part.attachNodes[0] : part.srfAttachNode;
        }
    }

    /// <summary>
    /// Fires the decoupler (a procedural fairing base decouples its top node when its sides are gone): the part on the explosive node comes off, through
    /// <see cref="Part.decouple"/> (the child when it hangs below, the decoupler itself when the node holds its parent).
    /// </summary>
    [KSPEvent(guiActive = true, guiName = "Decouple")]
    public virtual void Decouple()
    {
        if (isDecoupled || part == null)
            return;
        var other = ExplosiveNode?.attachedPart;
        if (other == null)
            return;
        isDecoupled = true;
        if (other.parent == part)
            other.decouple();
        else if (part.parent == other)
            part.decouple();
    }

    /// <summary>The engine's action for the same (a fairing base reads it by name to show or hide it with its decoupler toggle).</summary>
    [KSPAction("Decouple")]
    public void DecoupleAction(KSPActionParam param) => Decouple();

    /// <summary>The engine's staging toggle event (a fairing base reads it by name); turns the module's staging over.</summary>
    [KSPEvent(guiActiveEditor = true, guiName = "Toggle Staging")]
    public void ToggleStaging() => stagingEnabled = !stagingEnabled;
}

public class ModuleDecouple : ModuleDecouplerBase
{
}

public class ModuleAnchoredDecoupler : ModuleDecouplerBase
{
}

/// <summary>A reaction wheel: its torque about the three axes (config values).</summary>
public class ModuleReactionWheel : PartModule, ITorqueProvider
{
    [KSPField]
    public float PitchTorque;

    [KSPField]
    public float YawTorque;

    [KSPField]
    public float RollTorque;

    public void GetPotentialTorque(out Vector3 pos, out Vector3 neg)
    {
        pos = new Vector3(PitchTorque, RollTorque, YawTorque);
        neg = pos;
    }
}

public class ModuleSAS : PartModule
{
}

public class ModuleDynamicNodes : PartModule
{
}

public class ModuleWheelBase : PartModule
{
    [KSPField]
    public WheelType wheelType = WheelType.FREE;
}

public partial class ModuleEngines
{
    public float CLAMP = 0.01f;
    [KSPField]
    public bool atmChangeFlow;
    [KSPField]
    public FloatCurve atmCurve = new FloatCurve();
    [KSPField]
    public FloatCurve atmCurveIsp = new FloatCurve();
    [KSPField]
    public float flowMultCap = float.MaxValue;
    [KSPField]
    public float flowMultCapSharpness = 2f;
    public float flowMultiplier = 1f;
    public float minFuelFlow;
    public float multFlow = 1f;
    public float multIsp = 1f;
    public float resultingThrust;
    [KSPField]
    public FloatCurve throttleIspCurve = new FloatCurve();
    [KSPField]
    public FloatCurve throttleIspCurveAtmStrength = new FloatCurve();
    [KSPField]
    public FloatCurve thrustCurve = new FloatCurve();
    public float thrustCurveRatio;
    public List<float> thrustTransformMultipliers = new List<float>();
    [KSPField]
    public bool useAtmCurve;
    [KSPField]
    public bool useAtmCurveIsp;
    [KSPField]
    public bool useEngineResponseTime;
    [KSPField]
    public bool useThrottleIspCurve;
    [KSPField]
    public bool useThrustCurve;
    [KSPField]
    public bool useVelCurve;
    [KSPField]
    public bool useVelCurveIsp;
    [KSPField]
    public FloatCurve velCurve = new FloatCurve();
    [KSPField]
    public FloatCurve velCurveIsp = new FloatCurve();

    public float MaxThrustOutputVac(bool useThrustLimiter) => maxThrust * (useThrustLimiter ? thrustPercentage / 100f : 1f);

    /// <summary>The most thrust at a pressure: max flow x g x Isp(pressure) [P: the engine rule above].</summary>
    public float MaxThrustOutputAtm(bool runningActive, bool useThrustLimiter, float atmPressure, double atmTemp, double atmDensity)
    {
        var vac = atmosphereCurve.Evaluate(0f);
        var isp = atmosphereCurve.Evaluate(atmPressure);
        return vac > 0 ? MaxThrustOutputVac(useThrustLimiter) * isp / vac : 0f;
    }
}

public partial class Propellant
{
    public bool ignoreForThrustCurve;

    public ResourceFlowMode GetFlowMode() => resourceDef != null ? resourceDef.resourceFlowMode : ResourceFlowMode.STACK_PRIORITY_SEARCH;
}

public partial class ModuleRCS : ITorqueProvider
{
    public double G = 9.80665;
    [KSPField]
    public bool enablePitch = true;
    [KSPField]
    public bool enableRoll = true;
    [KSPField]
    public bool enableYaw = true;
    [KSPField]
    public bool enableX = true;
    [KSPField]
    public bool enableY = true;
    [KSPField]
    public bool enableZ = true;
    public bool flameout;
    public double flowMult = 1;
    public double ispMult = 1;
    public double maxFuelFlow;
    [KSPField]
    public float precisionFactor = 0.1f;
    public bool rcs_active;
    [KSPField(isPersistant = true)]
    public float thrustPercentage = 100f;
    [KSPField]
    public bool isJustForShow;
    [KSPField]
    public bool useLever;
    [KSPField]
    public bool useZaxis;

    public float GetLeverDistance(Transform thruster, Vector3 dir, Vector3 com) => thruster == null ? 0f : (thruster.position - com).magnitude;

    /// <summary>Torque from the thrusters [H: not computed; 0].</summary>
    public void GetPotentialTorque(out Vector3 pos, out Vector3 neg)
    {
        pos = Vector3.zero;
        neg = Vector3.zero;
    }
}

public partial class ModuleGimbal : ITorqueProvider
{
    [KSPField]
    public float gimbalRange;
    [KSPField]
    public float gimbalResponseSpeed = 10f;
    [KSPField]
    public bool useGimbalResponseSpeed;
    public List<Transform> gimbalTransforms = new List<Transform>();
    public List<Quaternion> initRots = new List<Quaternion>();
    public List<List<KeyValuePair<ModuleEngines, float>>> engineMultsList = new List<List<KeyValuePair<ModuleEngines, float>>>();

    public void CreateEngineList()
    {
    }

    /// <summary>
    /// Plan 1683: the torque a full deflection gives, in the vessel frame (x pitch, y roll, z yaw, as the reaction wheel's): the part's engines' current
    /// thrust times the sine of the range, times the lever from the vessel's centre of mass (<see cref="Vessel.PeriapsisLocalCoM"/>): along the nose for
    /// pitch and yaw, across it for roll [P: thrust taken along the part's axis, the gimbal swinging it either way]. An autopilot sums it for its gains;
    /// without it a launch's controller knew only the pod's wheel (15 kN m) and turned the craft at 1.5 degrees a second while the gimbals overshot.
    /// </summary>
    public void GetPotentialTorque(out Vector3 pos, out Vector3 neg)
    {
        pos = Vector3.zero;
        neg = Vector3.zero;
        var host = part;
        if (gimbalLock || host == null || host.vessel is not { } v)
            return;
        var thrust = 0f;
        foreach (var m in host.Modules)
            if (m is ModuleEngines e && e.finalThrust > 0f)
                thrust += e.finalThrust;
        if (thrust <= 0f)
            return;
        var d = host.transform.localPosition - v.PeriapsisLocalCoM;
        var t = thrust * Mathf.Sin(gimbalRange * Mathf.Deg2Rad);
        var along = Mathf.Abs(d.y);
        var across = Mathf.Sqrt(d.x * d.x + d.z * d.z);
        pos = new Vector3(t * along, t * across, t * along);
        neg = pos;
    }
}

public partial class Vessel
{
    /// <summary>Plan 1683: the centre of mass in the vessel's own frame (the parts' local poses), set by the host each step for the controlled vessel.</summary>
    public Vector3 PeriapsisLocalCoM;
}

public partial class ModuleControlSurface : ITorqueProvider
{
    [KSPField]
    public float actuatorSpeed = 30f;

    [KSPField]
    public bool useExponentialSpeed;

    public void GetPotentialTorque(out Vector3 pos, out Vector3 neg)
    {
        pos = Vector3.zero;
        neg = Vector3.zero;
    }
}

public partial class ModuleParachute
{
    public Animation Anim;
    [KSPField]
    public double chuteMaxTemp = 650;
    [KSPField]
    public float deployAltitude = 500f;
    [KSPField]
    public float deploymentCurve = 1f;
    [KSPField]
    public float deploymentSpeed = 0.12f;
    [KSPField]
    public string fullyDeployedAnimation = "";
    [KSPField]
    public float fullyDeployedDrag = 500f;
    [KSPField]
    public double machHeatMult = 2.5;
    [KSPField]
    public double safeMult = 0.9;
    [KSPField]
    public string semiDeployedAnimation = "";
    [KSPField]
    public float semiDeployedDrag = 1f;
    [KSPField]
    public float semiDeploymentSpeed = 0.5f;
}

public partial class ModuleResourceIntake
{
    [KSPField]
    public bool checkForOxygen = true;
    public double intakeSpeed;
    public Transform intakeTransform;
    [KSPField]
    public double kPaThreshold = 0.001;
    [KSPField]
    public FloatCurve machCurve = new FloatCurve();
    [KSPField]
    public double unitScalar = 0.2;

    public void ToggleAction(KSPActionParam param)
    {
    }
}

public partial class ModuleDockingNode
{
    [KSPField]
    public float acquireRange = 0.5f;
    public AttachNode referenceNode;
    [KSPField(isPersistant = true)]
    public bool staged = true;
}

public partial class ModuleAnimateGeneric
{
    [KSPField]
    public bool isOneShot;
}

public partial class ModuleDeployablePart
{
    [KSPField]
    public bool isBreakable = true;

    public CelestialBody trackingBody;
}

public partial class ModuleDataTransmitter
{
    public List<PartResourceDefinition> GetConsumedResources() => new List<PartResourceDefinition>();
}

namespace ModuleWheels
{
    public partial class ModuleWheelDeployment
    {
        public void EventToggle()
        {
        }
    }
}

namespace CompoundParts
{
    /// <summary>A compound part's module (strut, fuel line): the part it links to.</summary>
    public class CompoundPartModule : PartModule
    {
        public Part target => (part as CompoundPart)?.target;
    }

    public class CModuleFuelLine : CompoundPartModule
    {
    }

    public class CModuleStrut : CompoundPartModule
    {
        /// <summary>Plan 2332: the strut's two parts and its joint (the joint mod reads them). Never set: the stand-in strut builds no joint [H].</summary>
        public Part jointRoot;

        public Part jointTarget;

        public PartJoint strutJoint;
    }
}

/// <summary>A part made of two ends (strut, fuel line).</summary>
public class CompoundPart : Part
{
    public Part target;

    /// <summary>Plan 1648 (the aerodynamics mod): whether the far end is attached.</summary>
    public enum AttachState
    {
        Detached = 0,
        Attaching = 1,
        Attached = 2,
    }

    public AttachState attachState;
}

public partial class PartModuleList
{
    public bool Contains(int classID)
    {
        foreach (var m in this)
            if (m.ClassID == classID)
                return true;
        return false;
    }
}

public partial class PartResourceList
{
    public bool Contains(int id) => dict.TryGetValue(id, out _);
}

public partial class PartResourceLibrary
{
    public PartResourceDefinition GetDefinition(int id)
    {
        foreach (var d in resourceDefinitions)
            if (d.id == id)
                return d;
        return null;
    }
}

public partial class PartSet
{
    public bool ContainsPart(Part p) => GetParts().Contains(p);

    public static void BuildPartSets(List<Part> parts, Vessel vessel)
    {
    }
}

public partial class PSystemManager
{
    /// <summary>The bodies of the local system: the host's bodies.</summary>
    public List<CelestialBody> localBodies => FlightGlobals.Bodies;
}

public partial class PatchedConicSolver
{
    public void Load(ConfigNode node)
    {
    }
}

/// <summary>The map's patch renderer settings.</summary>
public class PatchRendering
{
    public enum RelativityMode
    {
        LOCAL_TO_BODIES = 0,
        LOCAL_AT_SOI_ENTRY_UT = 1,
        LOCAL_AT_SOI_EXIT_UT = 2,
        RELATIVE = 3,
        DYNAMIC = 4,
    }
}

public class PatchedConicRenderer : MonoBehaviour
{
    public PatchRendering.RelativityMode relativityMode = PatchRendering.RelativityMode.RELATIVE;
}

/// <summary>The patched conics solver's statics.</summary>
public static class PatchedConics
{
    public class SolverParameters
    {
    }

    public delegate bool CalculatePatchDelegate(Orbit p, Orbit nextPatch, double startEpoch, SolverParameters pars, CelestialBody targetBody);

    /// <summary>One patch [H: none found: the orbit does not end].</summary>
    public static CalculatePatchDelegate CalculatePatch = (p, nextPatch, startEpoch, pars, targetBody) => false;
}

public static class OrbitUtil
{
    /// <summary>A Hohmann transfer's time between two orbits around one body.</summary>
    public static double GetTransferTime(Orbit start, Orbit end)
    {
        var mu = start?.referenceBody != null ? start.referenceBody.gravParameter : 0;
        if (mu <= 0)
            return 0;
        var a = (start.semiMajorAxis + end.semiMajorAxis) / 2;
        return Math.PI * Math.Sqrt(a * a * a / mu);
    }
}

public partial class TimeWarp
{
    public float[] physicsWarpRates = { 1f, 2f, 3f, 4f };

    public double GetAltitudeLimit(int index, CelestialBody body) => body != null && index >= 0 && index < body.timeWarpAltitudeLimits.Length ? body.timeWarpAltitudeLimits[index] : 0;

    public int GetMaxRateForAltitude(double altitude, CelestialBody body)
    {
        var max = 0;
        for (var i = 0; body != null && i < body.timeWarpAltitudeLimits.Length; i++)
            if (altitude >= body.timeWarpAltitudeLimits[i])
                max = i;
        return max;
    }
}

namespace KSP.UI.Screens
{
    public partial class StageManager
    {
        private static StageManager _instance;

        /// <summary>
        /// Plan 1839: the editor's staging stack, made once on first use with its scroll rect. KerbalEngineer's <c>BuildOverlayPartInfo.Update</c>
        /// reads <c>StageManager.Instance.scrollRect</c> (its pointer test, every frame in the editor); while this was null that threw a
        /// <c>NullReferenceException</c> each frame and the harness's frames flooded the log.
        /// </summary>
        public static StageManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new UnityEngine.GameObject("StageManager stand-in");
                    _instance = go.AddComponent<StageManager>();
                    _instance.scrollRect = go.AddComponent<UnityEngine.UI.ScrollRect>();
                }
                return _instance;
            }
        }

        /// <summary>
        /// The stage that fires next: in flight the active vessel's, in the editor the highest stage of the ship (plan 1653: a staging simulation
        /// starts there; it read 0 and the flight engineer simulated one stage of nothing).
        /// </summary>
        public static int LastStage
        {
            get
            {
                if (global::HighLogic.LoadedSceneIsEditor && global::EditorLogic.fetch != null && global::EditorLogic.fetch.ship != null)
                {
                    // One above the highest stage, as a vessel on the pad counts it before its first stage fires [P: a staging simulation
                    // activates a stage's engines when it steps into it; with the highest stage itself no engine was active, measured].
                    var last = -1;
                    foreach (var p in global::EditorLogic.fetch.ship.parts)
                        if (p != null && p.inverseStage > last)
                            last = p.inverseStage;
                    return last;
                }
                return global::FlightGlobals.ActiveVessel != null ? System.Math.Max(0, global::FlightGlobals.ActiveVessel.currentStage - 1) : 0; // plan 1823: docs/plans/1823-ker-flight-dv.md
            }
        }

        public UnityEngine.UI.ScrollRect scrollRect;

        public static void ActivateStage(int stage) => PeriapsisActivateNextStage?.Invoke();
    }

    /// <summary>The editor's panels (the pointer is never over them here). Plan 1820: the instance exists, as the game's does in the editor; a mod's
    /// build overlay read it every frame and threw on the null (272 logged exceptions in one editor run).</summary>
    public class EditorPanels : MonoBehaviour
    {
        private static EditorPanels _instance;

        /// <summary>
        /// Plan 1839: made on first use. KerbalEngineer's <c>BuildOverlayPartInfo.Update</c> calls <c>EditorPanels.Instance.IsMouseOver()</c> every
        /// frame in the editor; while this was null that threw a <c>NullReferenceException</c> each frame.
        /// </summary>
        public static EditorPanels Instance
        {
            get
            {
                if (_instance == null)
                    _instance = new GameObject("EditorPanels stand-in").AddComponent<EditorPanels>();
                return _instance;
            }
        }

        public bool IsMouseOver() => false;
    }
}

namespace KSP.UI
{
    public partial class BaseCrewAssignmentDialog : MonoBehaviour
    {
        public VesselCrewManifest CurrentManifestUnsafe => null;
    }

    /// <summary>The editor's crew dialog (none open here).</summary>
    public class CrewAssignmentDialog : BaseCrewAssignmentDialog
    {
        public static CrewAssignmentDialog Instance;
    }

    public partial class UIRadioButton
    {
        public bool Interactable => true;
    }
}

namespace KSP.IO
{
    /// <summary>A mod's plugin data file.</summary>
    public class FileInfo
    {
        private readonly string _path;

        private FileInfo(string path) => _path = path;

        public static FileInfo CreateForType<T>(string file, Vessel flight = null) => new FileInfo(file);

        public bool Exists => false;

        public void Delete()
        {
        }
    }
}

/// <summary>A craft's crew by part.</summary>
public partial class VesselCrewManifest
{
    public PartCrewManifest GetPartCrewManifest(uint id) => new PartCrewManifest();

    /// <summary>Plan 1768: a part's manifest is set by a DLL (Scale.dll's signature); the stand-in keeps none.</summary>
    public void SetPartManifest(uint id, PartCrewManifest manifest)
    {
    }
}

public partial class PartCrewManifest
{
    /// <summary>Plan 1768: the names of the crew in each seat, read by Scale.dll's signature (empty: no crew in the stand-in).</summary>
    public string[] partCrew = Array.Empty<string>();

    public void GetPartCrew(out ProtoCrewMember[] crew) => crew = Array.Empty<ProtoCrewMember>();

    /// <summary>Plan 1768: a seat is emptied by a DLL (Scale.dll's signature); the stand-in has no crew to remove.</summary>
    public void RemoveCrewFromSeat(int seat)
    {
    }
}

/// <summary>The sun's light (the type and its instance).</summary>
public partial class Sun : MonoBehaviour
{
    /// <summary>Plan 1857: made when the sun object is first read (a mod's coroutine reads it before the host's bodies exist), with a placeholder star the host replaces.</summary>
    public static Sun Instance = PeriapsisMakeInstance();

    /// <summary>Plan 1851: the body the sun light belongs to (Kopernicus's corona and shadow fix reads it); the host sets the star.</summary>
    public CelestialBody sun;

    /// <summary>Plan 1859: the light the stock sun owns (Kopernicus's star patch finds it by type, and throws when no field of that type exists); none is lit here.</summary>
    private Light light;

    /// <summary>Plan 1861: the sun's lens flare (Kopernicus's sun-flare patch reads it; the flare is made here, nothing is drawn [H]).</summary>
    public LensFlare sunFlare;

    /// <summary>Plan 1861: the altitude the sun's fade starts at (Kopernicus's star patch sets it; kept, nothing fades here).</summary>
    public float fadeStart;

    /// <summary>Plan 1861: the sun's local time (Kopernicus's star patch reads it each frame; kept, nothing advances here).</summary>
    public float localTime;

    /// <summary>Plan 1861: the altitude the sun's fade ends at (Kopernicus's star patch sets it; kept, nothing fades here).</summary>
    public float fadeEnd;

    /// <summary>Plan 1861: the sun's target and its scaled-space light (Kopernicus's star and sun-flare patches read both each frame; the target is null, the light is a stand-in with no effect).</summary>
    public Transform target;
    public Light scaledSunLight;

    /// <summary>Plan 1884: the sun's direction and its flight shadow bias (Kopernicus's star reads and writes them; nothing is lit from them here [H]).</summary>
    public Vector3d sunDirection;
    public float shadowBiasFlight;

    /// <summary>Plan 1861: the sun's rotation precision settings Kopernicus's star patch and map-view patch read and write (the stock values are not read [H]; none moves a light here).</summary>
    public int sunRotationPrecision;
    public int sunRotationPrecisionDefault;
    public int sunRotationPrecisionMapView;

    /// <summary>Plan 1861: whether the sun light is placed in local space (Kopernicus's star patch sets it; kept, not applied).</summary>
    public bool useLocalSpaceSunLight;

    /// <summary>Plan 2003: the whole sun object (its lights and flare). The host makes it again when a world's sun is gone (the old world's objects end with it), so every path builds it this way.</summary>
    public static Sun PeriapsisMakeInstance()
    {
        var sun = new GameObject("Sun").AddComponent<Sun>();
        sun.sun = new GameObject("Sun star").AddComponent<CelestialBody>();
        sun.light = sun.gameObject.AddComponent<Light>();
        sun.scaledSunLight = sun.gameObject.AddComponent<Light>();
        sun.sunFlare = sun.gameObject.AddComponent<LensFlare>();
        return sun;
    }
}

/// <summary>The main screen canvas.</summary>
public static class MainCanvasUtil
{
    private static Canvas _canvas;

    public static Canvas MainCanvas => _canvas ??= new GameObject("MainCanvas").AddComponent<Canvas>();
}

/// <summary>Line drawing for immediate-mode windows (nothing is drawn here [H]).</summary>
public static class Drawing
{
    public static void DrawLine(Vector2 pointA, Vector2 pointB, Color color, float width, bool antiAlias)
    {
    }
}

public static class Mathfx
{
    public static bool Approx(float val, float about, float range) => Math.Abs(val - about) < range;
}

public partial class EditorLogic
{
    public static Part SelectedPart => null;

    /// <summary>Plan 1663 (KSPCommunityFixes): the editor's state-machine events (never run by the stand-in [H]).</summary>
    public KFSMEvent on_partAttached = new KFSMEvent("on_partAttached");
    public KFSMEvent on_partPicked = new KFSMEvent("on_partPicked");
    public KFSMEvent on_podSelect = new KFSMEvent("on_podSelect");
}

/// <summary>The editor's facility (the vehicle assembly building by default [H]).</summary>
public static class EditorDriver
{
    public static EditorFacility editorFacility = EditorFacility.VAB;
}

public static class EditorEnumExtensions
{
    public static SpaceCenterFacility ToFacility(this EditorFacility facility) =>
        facility == EditorFacility.SPH ? SpaceCenterFacility.SpaceplaneHangar : SpaceCenterFacility.VehicleAssemblyBuilding;
}

public partial class FlightCamera
{
    public enum Modes
    {
        AUTO = 0,
        FREE = 1,
        ORBITAL = 2,
        CHASE = 3,
        LOCKED = 4,
    }

    public Modes mode = Modes.AUTO;

    public float Distance => 50f;
}

public static partial class GameEvents
{
    public static EventData<Part> onPartCrossfeedStateChange = new EventData<Part>("onPartCrossfeedStateChange");
    public static EventData<Vessel> onVesselResumeStaging = new EventData<Vessel>("onVesselResumeStaging");

    public static class StageManager
    {
        public static EventVoid OnGUIStageSequenceModified = new EventVoid("OnGUIStageSequenceModified");
    }
}

public partial class GameSettings
{
    public static bool VERBOSE_DEBUG_LOG = GameSettingsValues.Bool("VERBOSE_DEBUG_LOG", false);
}

public partial class GameVariables
{
    /// <summary>The editor's mass limit [H: no limit].</summary>
    public virtual float GetCraftMassLimit(float editorNormLevel, bool isVAB) => float.MaxValue;

    public virtual int GetPartCountLimit(float editorNormLevel, bool isVAB) => int.MaxValue;
}

public static partial class KSPUtil
{
    public static Vector3d ParseVector3d(string s)
    {
        var p = (s ?? "").Split(',');
        double D(int i) => i < p.Length && double.TryParse(p[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
        return new Vector3d(D(0), D(1), D(2));
    }

    public static string WriteVector(Vector3d v) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R}", v.x, v.y, v.z);
}

public partial class ConfigNode
{
    /// <summary>The pass form (the autopilot mod): plan 1627's writer; the pass filter is not applied [H: every member is in every pass].</summary>
    public static ConfigNode CreateConfigFromObject(object obj, int pass, ConfigNode node) => CreateConfigFromObject(obj, node ?? new ConfigNode());

    /// <summary>The pass form: plan 1627's reader; the pass filter is not applied [H].</summary>
    public static bool LoadObjectFromConfig(object obj, ConfigNode node, int pass) => LoadObjectFromConfig(obj, node);
}

public partial class LaunchSite
{
    public SpawnPoint[] spawnPoints = Array.Empty<SpawnPoint>();
}

public partial class ManeuverGizmoBase
{
    public static bool HasMouseFocus;
}

public partial class ManeuverGizmo
{
    public delegate void HandlesUpdatedCallback(Vector3d dV, double UT);

    public HandlesUpdatedCallback OnGizmoUpdated;
    public Orbit patchBefore;
    public Orbit patchAhead;
}

public partial class MapObject
{
    public IDiscoverable Discoverable;

    public string GetDisplayName() => name;
}

public static partial class Mouse
{
    /// <summary>The pointer on the screen (a field, as the autopilot mod binds it; the layer's pointer is never over a mod window [H]).</summary>
    public static Vector2 screenPos;
}

public partial class PlanetariumCamera
{
    public void SetTarget(MapObject target)
    {
    }

    /// <summary>
    /// Plan 2020: the map camera's target by body name (the body selector of a mod's window calls it; the stand-in has no map camera to move, and the
    /// caller drops the result). Without it the call threw "Method not found" and the window was muted after ten frames.
    /// </summary>
    public int SetTarget(string bodyName) => 0;
}

/// <summary>
/// A place on a body a vessel can target. Plan 1683: it is a targetable (as the original's is): the autopilot mod keeps one as its target and calls the
/// target's members through the interface, which found no entry point (plan 1684's window sweep logged about 31,600 of them).
/// </summary>
public partial class PositionTarget : ITargetable
{
    private string _name = "";
    private CelestialBody _body;
    private double _latitude;
    private double _longitude;
    private Transform _transform;

    public PositionTarget()
    {
    }

    public PositionTarget(string name) => _name = name ?? "";

    public void Update(CelestialBody body, double latitude, double longitude)
    {
        _body = body;
        _latitude = latitude;
        _longitude = longitude;
    }

    /// <summary>A transform at the place on the body's surface (sea level [H: no terrain height]), refreshed on each call.</summary>
    public Transform GetTransform()
    {
        _transform ??= new GameObject("PositionTarget " + _name).transform;
        if (_body != null)
        {
            var p = _body.GetWorldSurfacePosition(_latitude, _longitude, 0.0);
            _transform.position = new Vector3((float)p.x, (float)p.y, (float)p.z);
        }
        return _transform;
    }

    public Orbit GetOrbit() => null;

    public string GetName() => _name;

    public string GetDisplayName() => _name;

    public Vector3 GetFwdVector() => Vector3.up;

    public Vessel GetVessel() => null;

    /// <summary>A place gives a direction only (no orbit, no velocity) [P].</summary>
    public VesselTargetModes GetTargetingMode() => VesselTargetModes.Direction;
}

public partial class DirectionTarget
{
    /// <summary>Plan 1683: the direction is kept (it was dropped).</summary>
    public void Update(Vector3d direction) => this.direction = direction;

    /// <summary>Plan 1683: a direction has no orbit to take a velocity from [P].</summary>
    public VesselTargetModes GetTargetingMode() => VesselTargetModes.Direction;
}

/// <summary>A saved target.</summary>
public partial class ProtoTargetInfo
{
    public ProtoTargetInfo()
    {
    }

    public ProtoTargetInfo(ITargetable target)
    {
    }
}

public partial class ProtoVessel
{
    public ProtoTargetInfo targetInfo = new ProtoTargetInfo();
}

public partial class ProtoCrewMember
{
    public float InventoryMass() => 0f;

    public float ResourceMass() => 0f;

    /// <summary>The interior seat the kerbal sits in (KIS's pod inventory reads its portrait from its <see cref="InternalSeat.kerbalRef"/>). Null: the host
    /// sets no seat [H]. Plan 1871: a missing field made the inventory window's method fail, so the window was not drawn.</summary>
    public InternalSeat seat;
}

public static partial class ScienceUtil
{
    public static string GetExperimentBiomeLocalized(CelestialBody body, double lat, double lon) => "";
}

public static partial class UtilMath
{
    public static void SwapValues(ref double a, ref double b) => (a, b) = (b, a);
}

public static partial class VectorExtensions
{
    public static bool IsInvalid(this Vector3 v) => float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z);
}

public partial class VesselAutopilot
{
    /// <summary>The stability-assist controller: a mod's target orientation is kept [H: not flown by our sim].</summary>
    public class VesselSAS
    {
        public Vector3 PeriapsisTarget;

        /// <summary>Plan 2332 (E2): the target orientation as a field (the overhaul's rotation keeper saves it); set with <see cref="PeriapsisTarget"/>.</summary>
        public Vector3 targetOrientation;

        public void SetTargetOrientation(Vector3 tgtOrientation, bool reset) => PeriapsisTarget = targetOrientation = tgtOrientation;
    }

    public VesselSAS SAS { get; } = new VesselSAS();
}

public partial class UIStyle
{
    public Font font;
}

public partial class AssetBase
{
    public static GUISkin GetGUISkin(string name) => HighLogic.Skin;
}

public static partial class XKCDColors
{
    public static Color Apricot => new Color(1f, 0.69f, 0.43f);
    public static Color Beige => new Color(0.9f, 0.85f, 0.68f);
    public static Color BloodRed => new Color(0.6f, 0f, 0.01f);
    public static Color Cerise => new Color(0.87f, 0.05f, 0.39f);
    public static Color Cyan => new Color(0f, 1f, 1f);
    public static Color ElectricBlue => new Color(0.02f, 0.32f, 1f);
    public static Color Fuchsia => new Color(0.93f, 0.05f, 0.85f);
    public static Color Grey => new Color(0.57f, 0.58f, 0.57f);
    public static Color Lavender => new Color(0.78f, 0.62f, 0.94f);
    public static Color LightBlue => new Color(0.58f, 0.82f, 0.99f);
    public static Color LightBrown => new Color(0.68f, 0.51f, 0.31f);
    public static Color LightGreyBlue => new Color(0.62f, 0.74f, 0.84f);
    public static Color Lime => new Color(0.67f, 1f, 0.2f);
    public static Color Mint => new Color(0.62f, 0.99f, 0.69f);
    public static Color Pink => new Color(1f, 0.51f, 0.75f);
    public static Color PurplePink => new Color(0.84f, 0.16f, 0.85f);
    public static Color Teal => new Color(0.01f, 0.58f, 0.53f);
}
