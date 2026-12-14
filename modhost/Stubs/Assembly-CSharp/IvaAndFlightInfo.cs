// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1634: the game names RasterPropMonitor's IVA screens and variables read (modsigs, the load census). The layer has no IVA scene and no stock
// flight UI of its own: what a value can be computed from the stand-in world is computed (orbit directions, anomalies, the body's surface), the rest is
// kept as written or answers "none". Every guess is marked.

/// <summary>Array helpers.</summary>
public static class ArrayExtensions
{
    public static int IndexOf<T>(this T[] array, T value) => array == null ? -1 : Array.IndexOf(array, value);
}

public partial class CameraManager
{
    /// <summary>The part whose interior the IVA camera is in (none here).</summary>
    public Part activeInternalPart;

    /// <summary>The crew member whose eyes the IVA camera uses (none here).</summary>
    public Kerbal ivaCameraActiveKerbal;

    public Kerbal IVACameraActiveKerbal => ivaCameraActiveKerbal;

    /// <summary>Back to the flight camera.</summary>
    public void SetCameraFlight() => currentCameraMode = CameraMode.Flight;

    /// <summary>
    /// Plan 1639 (host side): the head's interior view of <paramref name="part"/> (null: back to the flight view). The camera reads IVA, the part is the
    /// active internal part, the internal camera exists, and <paramref name="kerbal"/> (may be null) is the crew member whose eyes it uses.
    /// </summary>
    public static void PeriapsisSetIva(Part part, Kerbal kerbal)
    {
        var cm = Instance;
        cm.activeInternalPart = part;
        cm.ivaCameraActiveKerbal = part == null ? null : kerbal;
        cm.currentCameraMode = part == null ? CameraMode.Flight : CameraMode.IVA;
        if (part != null && InternalCamera.Instance == null)
            InternalCamera.Instance = new GameObject("InternalCamera").AddComponent<InternalCamera>();
    }
}

public partial class CelestialBody
{
    /// <summary>The air's heat capacity ratio [P: diatomic air's 1.4; the stand-in bodies carry no per-body value].</summary>
    public double atmosphereAdiabaticIndex = 1.4;

    /// <summary>Whether the air can feed an air-breathing engine (kept as the host set it; false unless set [H]).</summary>
    public bool atmosphereContainsOxygen;

    /// <summary>The sea-level temperature, K [H: the standard-atmosphere 288.15 K until the host sets it].</summary>
    public double atmosphereTemperatureSeaLevel = 288.15;

    public Color atmosphericAmbientColor = Color.black;

    /// <summary>A world point's latitude, longitude (degrees) and altitude (m), as the body's own three readers give them.</summary>
    public void GetLatLonAltOrbital(Vector3d position, out double lat, out double lon, out double alt)
    {
        lat = GetLatitude(position);
        lon = GetLongitude(position);
        alt = GetAltitude(position);
    }

    /// <summary>The terrain height above the sea at a latitude and longitude, from the host's terrain; clamped at the sea unless <paramref name="allowNegative"/>.</summary>
    public double TerrainAltitude(double latitude, double longitude, bool allowNegative = false)
    {
        var h = pqsController != null ? pqsController.GetSurfaceHeight(GetRelSurfaceNVector(latitude, longitude)) - Radius : 0.0;
        return allowNegative ? h : Math.Max(0.0, h);
    }

    /// <summary>The body's position at a time: where it is now [H: the stand-in bodies do not move along their orbits between host steps].</summary>
    public Vector3d getTruePositionAtUT(double UT) => getPositionAtUT(UT);
}

public partial class DeltaVStageInfo
{
    /// <summary>Burn time for a delta-v at full throttle: 0 [H: no stage delta-v is computed through the stand-in].</summary>
    public double CalculateTimeRequiredDV(bool useVacuum, float deltaV) => 0.0;
}

public partial class FlightCtrlState
{
    /// <summary>Clears the trims.</summary>
    public void ResetTrim()
    {
    }
}

/// <summary>The going-outside handler. No walk is ever started here [H].</summary>
public class FlightEVA : MonoBehaviour
{
    public static FlightEVA fetch;

    public bool overrideEVA;
    public Part fromPart;
    public Transform fromAirlock;
    public ProtoCrewMember pCrew;

    public static bool HatchIsObstructed(Part part, Transform airlock) => true;

    public static KerbalEVA SpawnEVA(Kerbal crew) => null;

    public KerbalEVA onGoForEVA() => null;
}

public partial class FlightGlobals
{
    /// <summary>The gravity acceleration at a world point: the active vessel's body's, toward its centre, GM/r² [P].</summary>
    public static Vector3d getGeeForceAtPosition(Vector3d pos) =>
        GeeForceAt(pos, ActiveVessel != null ? ActiveVessel.mainBody : null);

    /// <summary>
    /// Plan 1765: the gravity acceleration at a world point from a given body (KAS's cable and winch call this two-argument form on a break; the missing
    /// form threw <c>MissingMethodException</c> three times in plan 1762's flight). A null body gives zero.
    /// </summary>
    public static Vector3d getGeeForceAtPosition(Vector3d pos, CelestialBody body) => GeeForceAt(pos, body);

    /// <summary>
    /// Plan 2109: the Coriolis acceleration of a velocity in the body's rotating frame, <c>-2 W x v</c> with the body's spin vector W [P]. KAS's loose
    /// cable connector adds it to gravity (<c>PhysicsUtilsImpl.ApplyGravity</c>) every physics frame; the missing member threw ten times and muted the
    /// connector's physics.
    /// </summary>
    public static Vector3d getCoriolisAcc(Vector3d vel, CelestialBody body) =>
        body == null ? Vector3d.zero : Vector3d.Cross(body.angularVelocity, vel) * -2.0;

    /// <summary>Plan 2109: the centrifugal acceleration at a world point, <c>-W x (W x r)</c> with r from the body's centre [P].</summary>
    public static Vector3d getCentrifugalAcc(Vector3d pos, CelestialBody body) =>
        body == null ? Vector3d.zero : Vector3d.Cross(body.angularVelocity, Vector3d.Cross(body.angularVelocity, pos - body.position)) * -1.0;

    private static Vector3d GeeForceAt(Vector3d pos, CelestialBody body)
    {
        if (body == null)
            return Vector3d.zero;
        var r = body.position - pos;
        var d = r.magnitude;
        return d < 1.0 ? Vector3d.zero : r * (body.gravParameter / (d * d * d));
    }
}

public partial class FlightInputHandler
{
    /// <summary>Fine control (kept; the head owns the input).</summary>
    public bool precisionMode;
}

/// <summary>The flight log's lines.</summary>
public partial class FlightLogger
{
    public static List<string> eventLog = new List<string>();
}

public partial class FloatCurve
{
    /// <summary>The smallest and largest key values (the curve's extremes between keys are not searched [H]).</summary>
    public void FindMinMaxValue(out float min, out float max)
    {
        min = float.MaxValue;
        max = float.MinValue;
        foreach (var k in _keys)
        {
            min = Math.Min(min, k.Value);
            max = Math.Max(max, k.Value);
        }
        if (_keys.Count == 0)
            min = max = 0f;
    }
}

public static partial class GameEvents
{
    public static EventData<CameraManager.CameraMode> OnCameraChange = new EventData<CameraManager.CameraMode>("OnCameraChange");
    public static EventData<Kerbal> OnIVACameraKerbalChange = new EventData<Kerbal>("OnIVACameraKerbalChange");
    public static EventData<ProtoCrewMember, Part, Transform> onAttemptEva = new EventData<ProtoCrewMember, Part, Transform>("onAttemptEva");
}

public partial class GameSettings
{
    /// <summary>Keys RasterPropMonitor reads (unbound [H]: the stand-in key codes lack these keys; nothing is pressed here).</summary>
    public static KeyBinding CAMERA_NEXT = new KeyBinding();

    public static KeyBinding HEADLIGHT_TOGGLE = new KeyBinding();

    public static KeyBinding TAKE_SCREENSHOT = new KeyBinding();
}

/// <summary>A clickable prop collider inside a cockpit (no clicks reach it here).</summary>
public class InternalButton : MonoBehaviour
{
    public delegate void InternalButtonDelegate();

    private InternalButtonDelegate _doubleTap;

    public static InternalButton Create(GameObject go) => go != null ? go.AddComponent<InternalButton>() : null;

    public void OnDoubleTap(InternalButtonDelegate del) => _doubleTap += del;
}

/// <summary>The IVA camera (none in the layer: <see cref="Instance"/> is null).</summary>
public class InternalCamera : MonoBehaviour
{
    public static InternalCamera Instance { get; set; }

    public float maxPitch = 60f;
    public float minPitch = -30f;
    public float maxRot = 80f;

    public void SetFOV(float fov)
    {
    }
}

/// <summary>Builds text props inside a cockpit.</summary>
public class InternalComponents : MonoBehaviour
{
    private static InternalComponents _instance;

    public static InternalComponents Instance => _instance ??= new GameObject("InternalComponents").AddComponent<InternalComponents>();

    public InternalText CreateText(string fontName, float fontSize, Transform parent, string text, Color color, bool wordWrap, string alignment)
    {
        var go = new GameObject("InternalText");
        if (parent != null)
            go.transform.parent = parent;
        var t = go.AddComponent<InternalText>();
        t.text = go.AddComponent<TMPro.TextMeshPro>();
        t.text.text = text;
        return t;
    }
}

/// <summary>A text prop.</summary>
public class InternalText : InternalModule
{
    public TMPro.TextMeshPro text;
}

/// <summary>The cockpit's navigation ball prop (kept; nothing turns it here).</summary>
public class InternalNavBall : InternalModule
{
    public Transform navBall;

    public override void OnUpdate()
    {
    }
}

public partial class Kerbal
{
    public Part InPart;
    public Transform eyeTransform;
    public Transform headTransform;
}

/// <summary>A crew member's face (kept values).</summary>
public partial class kerbalExpressionSystem : MonoBehaviour
{
    public float panicLevel;
    public float wheeLevel;
}

/// <summary>A manoeuvre node's handle (none is shown here).</summary>
public class ManeuverGizmoHandle : MonoBehaviour
{
    public Transform flag;
}

public partial class ManeuverGizmoBase : MonoBehaviour
{
    public ManeuverGizmoHandle handleNormal;
}

public partial class ManeuverGizmo : ManeuverGizmoBase
{
}

public partial class MapView
{
    private static GameObject _maneuverNodePrefab;

    /// <summary>
    /// Plan 1636: the manoeuvre node's prefab: a gizmo whose normal handle has a flag with a renderer and a material (RasterPropMonitor takes the
    /// gizmo texture from there; null threw in its camera props). The texture is empty: no icon atlas is loaded [H: the layout].
    /// </summary>
    public static GameObject ManeuverNodePrefab
    {
        get
        {
            if (_maneuverNodePrefab != null)
                return _maneuverNodePrefab;
            var go = new GameObject("ManeuverNode");
            go.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(go);
            var gizmo = go.AddComponent<ManeuverGizmo>();
            var handle = new GameObject("handleNormal");
            handle.transform.SetParent(go.transform, false);
            gizmo.handleNormal = handle.AddComponent<ManeuverGizmoHandle>();
            var flag = new GameObject("flag");
            flag.transform.SetParent(handle.transform, false);
            gizmo.handleNormal.flag = flag.transform;
            flag.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("")) { mainTexture = new Texture2D(1, 1) { name = "ManeuverNodeIcons" } };
            return _maneuverNodePrefab = go;
        }
    }

    public static Texture2D OrbitIconsMap => null;

    public static Material OrbitIconsMaterial => null;

    /// <summary>Orbit patch colours [H: a fixed five].</summary>
    public static Color[] PatchColors => new[] { Color.white, Color.yellow, Color.green, Color.cyan, Color.magenta };
}

/// <summary>An ablative heat shield (its threshold kept).</summary>
public partial class ModuleAblator : PartModule
{
    [KSPField]
    public double ablationTempThresh = 500.0;
}

/// <summary>A stock animated part (doors, lights): its state kept; nothing animates through it [H].</summary>
public partial class ModuleAnimateGeneric : PartModule
{
    public enum animationStates
    {
        LOCKED = 0,
        MOVING = 1,
        CLAMPED = 2,
        FIXED = 3,
    }

    public animationStates aniState = animationStates.LOCKED;

    [KSPField(isPersistant = true)]
    public float animTime;

    public bool CanMove => aniState != animationStates.FIXED;

    public float Progress => animTime;

    /// <summary>The engine's event and action (a fairing side reads the event by name to show or hide its petal toggle).</summary>
    // Hidden until a module shows it: the stand-in animates nothing, and our own part window has its own animation control.
    [KSPEvent(guiActive = false, guiActiveEditor = false, guiName = "Toggle")]
    public void Toggle() => animTime = animTime > 0.5f ? 0f : 1f;

    [KSPAction("Toggle")]
    public void ToggleAction(KSPActionParam param) => Toggle();
}

public partial class ModuleDeployablePart
{
    [KSPField]
    public bool retractable = true;

    [KSPField]
    public bool useAnimation = true;

    public virtual void Extend() => deployState = DeployState.EXTENDED;

    public virtual void Retract()
    {
        if (retractable)
            deployState = DeployState.RETRACTED;
    }
}

/// <summary>A deployable antenna.</summary>
public class ModuleDeployableAntenna : ModuleDeployablePart
{
}

/// <summary>An engine's gimbal (its lock kept; our gimbal is our port's).</summary>
public partial class ModuleGimbal : PartModule
{
    [KSPField(isPersistant = true)]
    public bool gimbalLock;
}

/// <summary>A parachute: its state and settings kept; our chutes are our port's [H].</summary>
public partial class ModuleParachute : PartModule
{
    public enum deploymentStates
    {
        STOWED = 0,
        ACTIVE = 1,
        SEMIDEPLOYED = 2,
        DEPLOYED = 3,
        CUT = 4,
    }

    public enum deploymentSafeStates
    {
        SAFE = 0,
        RISKY = 1,
        UNSAFE = 2,
        NONE = 3,
    }

    public deploymentStates deploymentState = deploymentStates.STOWED;
    public deploymentSafeStates deploymentSafeState = deploymentSafeStates.SAFE;

    [KSPField(isPersistant = true)]
    public float minAirPressureToOpen = 0.04f;

    public float clampMinAirPressure = 0.01f;

    [KSPField(isPersistant = true)]
    public int automateSafeDeploy;

    public void Deploy() => deploymentState = deploymentStates.ACTIVE;

    public void CutParachute() => deploymentState = deploymentStates.CUT;

    public void Disarm() => deploymentState = deploymentStates.STOWED;
}

public partial class ModuleScienceContainer
{
    public void updateModuleUI()
    {
    }
}

public partial class ModuleScienceExperiment
{
    /// <summary>The experiment's definition (none is looked up through the stand-in [H]).</summary>
    public ScienceExperiment experiment;
}

/// <summary>The mouse, as the original's input wrapper names it. Nothing is ever clicked here.</summary>
public static partial class Mouse
{
    public class MouseButton
    {
        public bool GetDoubleClick(bool isDelegate = false) => false;
    }

    public static MouseButton Left = new MouseButton();

    /// <summary>Plan 1646: the part under the pointer (the click-through blocker reads it). None: the head does not report one [H].</summary>
    public static Part HoveredPart;
}

public partial class Orbit
{
    /// <summary>When the orbit leaves the body's sphere of influence (never, unless the host sets it).</summary>
    public double UTsoi = double.PositiveInfinity;

    /// <summary>The speed at the last refresh, m/s (vis-viva at the current radius) [P].</summary>
    public double orbitalSpeed;

    public double semiMinorAxis => semiMajorAxis * Math.Sqrt(Math.Abs(1.0 - eccentricity * eccentricity));

    private Vector3d PeriapsisDir()
    {
        var e = GetEccVector();
        return e.magnitude > 1e-12 ? e.normalized : new Vector3d(1, 0, 0);
    }

    /// <summary>The eccentricity vector (toward periapsis, length the eccentricity) in the orbit's inertial frame [P: built from the elements].</summary>
    public Vector3d GetEccVector()
    {
        var w = argumentOfPeriapsis * Math.PI / 180.0;
        var o = LAN * Math.PI / 180.0;
        var i = inclination * Math.PI / 180.0;
        var dir = new Vector3d(Math.Cos(o) * Math.Cos(w) - Math.Sin(o) * Math.Sin(w) * Math.Cos(i),
            Math.Sin(o) * Math.Cos(w) + Math.Cos(o) * Math.Sin(w) * Math.Cos(i), Math.Sin(w) * Math.Sin(i));
        return dir * eccentricity;
    }

    /// <summary>The true anomaly at a time, radians.</summary>
    public double TrueAnomalyAtUT(double UT) => TrueAnomalyFromVector(getRelativePositionAtUT(UT));

    /// <summary>The time the orbit next reaches a true anomaly (radians) after <paramref name="UT"/>.</summary>
    public double GetUTforTrueAnomaly(double tA, double UT) => TimeOfTrueAnomaly(tA * 180.0 / Math.PI, UT);

    /// <summary>The true anomaly (radians) at which the orbit reaches a radius (the outbound one), or NaN when it never does.</summary>
    public double TrueAnomalyAtRadius(double R)
    {
        var p = semiMajorAxis * (1.0 - eccentricity * eccentricity);
        if (eccentricity < 1e-12 || R <= 0)
            return double.NaN;
        var c = (p / R - 1.0) / eccentricity;
        return c < -1.0 || c > 1.0 ? double.NaN : Math.Acos(c);
    }

    /// <summary>The position relative to the body at a true anomaly (radians): the conic's radius along periapsis turned by the anomaly in the plane.</summary>
    public Vector3d getRelativePositionFromTrueAnomaly(double tA)
    {
        var p = semiMajorAxis * (1.0 - eccentricity * eccentricity);
        var r = p / (1.0 + eccentricity * Math.Cos(tA));
        var pe = PeriapsisDir();
        var q = Vector3d.Cross(GetOrbitNormalWorld().normalized, pe);
        return (pe * Math.Cos(tA) + q * Math.Sin(tA)) * r;
    }

    /// <summary>The velocity relative to the body at a time (a central difference of the position over 0.1 s) [P].</summary>
    public Vector3d getOrbitalVelocityAtUT(double UT) => (getRelativePositionAtUT(UT + 0.05) - getRelativePositionAtUT(UT - 0.05)) * 10.0;

    /// <summary>The velocity relative to the body now.</summary>
    public Vector3d GetVel() => getOrbitalVelocityAtUT(Planetarium.GetUniversalTime());

    public Vector3d Prograde(double UT) => getOrbitalVelocityAtUT(UT).normalized;

    public Vector3d Up(double UT) => getRelativePositionAtUT(UT).normalized;

    public Vector3d Normal(double UT) => Vector3d.Cross(getRelativePositionAtUT(UT), getOrbitalVelocityAtUT(UT)).normalized;

    public Vector3d Radial(double UT) => Vector3d.Cross(Prograde(UT), Normal(UT)).normalized;

    /// <summary>The angle between two orbits' planes, degrees.</summary>
    public static double RelativeInclination(Orbit a, Orbit b) => Vector3d.Angle(a.GetOrbitNormalWorld(), b.GetOrbitNormalWorld());

    /// <summary>The true anomaly (degrees) on <paramref name="a"/> where it crosses <paramref name="b"/>'s plane going up.</summary>
    public static double AscendingNodeTrueAnomaly(Orbit a, Orbit b)
    {
        var node = Vector3d.Cross(b.GetOrbitNormalWorld(), a.GetOrbitNormalWorld());
        return a.TrueAnomalyFromVector(node) * 180.0 / Math.PI;
    }

    public static double DescendingNodeTrueAnomaly(Orbit a, Orbit b)
    {
        var d = AscendingNodeTrueAnomaly(a, b) + 180.0;
        return d >= 360.0 ? d - 360.0 : d;
    }
}

public partial class OrbitDriver
{
    public Color orbitColor = Color.grey;
}

public partial class Part
{
    /// <summary>Whether the part's mass counts. Values [H].</summary>
    public enum PhysicalSignificance
    {
        FULL = 0,
        NONE = 1,
    }

    public PhysicalSignificance physicalSignificance = PhysicalSignificance.FULL;

    /// <summary>The part's collider (none is made for a part here).</summary>
    public Collider collider;

    /// <summary>Adds a module of a class name (from the mods' types) and starts nothing [H: the original adds and awakes it].</summary>
    public PartModule AddModule(string moduleName, bool forceAwake = false)
    {
        var type = PeriapsisFindModuleType(moduleName);
        if (type == null || !typeof(PartModule).IsAssignableFrom(type))
            return null;
        var m = (PartModule)gameObject.AddComponent(type);
        Modules.Add(m);
        return m;
    }

    private static Type PeriapsisFindModuleType(string name)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException e)
            {
                types = e.Types;
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var t in types)
                if (t != null && t.Name == name && typeof(PartModule).IsAssignableFrom(t) && !t.IsAbstract)
                    return t;
        }
        return null;
    }

    /// <summary>The same from a <c>MODULE</c> node (its name), then the node loaded.</summary>
    public PartModule AddModule(ConfigNode node, bool forceAwake = false)
    {
        var m = AddModule(node?.GetValue("name"), forceAwake);
        m?.Load(node);
        return m;
    }
}

public partial class Planetarium
{
    /// <summary>The warp rate the clock runs at.</summary>
    public static double TimeScale => TimeWarp.CurrentRate;
}

/// <summary>A position a vessel can target (the type only).</summary>
public partial class PositionTarget
{
}

/// <summary>The quick-save handler. Saving is the head's: nothing is written from here [H].</summary>
public class QuickSaveLoad : MonoBehaviour
{
    public static QuickSaveLoad fetch;

    public static void QuickSave()
    {
    }
}

public partial class ResearchAndDevelopment
{
    /// <summary>An experiment's result text for a subject: none here [H].</summary>
    public static string GetResults(string subjectID) => "";

    /// <summary>
    /// Whether a technology is researched. Plan 2055: the career's researched nodes, handed over by the head (<see cref="PeriapsisSetResearched"/>); with no
    /// tech gate (sandbox, or nothing handed over) every node is available.
    /// </summary>
    public static RDTech.State GetTechnologyState(string techID) =>
        ResearchedNodes is not { } nodes || techID is null || nodes.Contains(techID) ? RDTech.State.Available : RDTech.State.Unavailable;
}

public partial class TimeWarp
{
    /// <summary>Whether warp is physics or on rails (the host's warp is its own; kept).</summary>
    public Modes Mode = Modes.HIGH;

    /// <summary>
    /// Sets the warp rate. The host owns warp, so the rate a mod asks for does not set the sim's rate itself: it becomes the warp ceiling of the
    /// step's rate clamp (<see cref="Periapsis.ModHost.Native.Game.GameHooks.WarpRateCeiling"/>, plan 2081); the lowest one asked this step holds.
    /// The first rate (index 0, 1x) while warping is also a warp stop (<see cref="Periapsis.ModHost.Native.Game.GameHooks.WarpStopRequested"/>, plan 1653).
    /// Plan 2081: this used to keep the index only, which the next step's refresh overwrote, so a mod's slowdown (KAC steps down the table) never reached the sim.
    /// </summary>
    public static void SetRate(int rateIndex, bool instant, bool postScreenMessage = true)
    {
        if (rateIndex <= 0 && CurrentRate > 1f + 1e-3f)
            System.Threading.Volatile.Write(ref Periapsis.ModHost.Native.Game.GameHooks.WarpStopRequested, true);
        var table = (fetch ??= new TimeWarp()).warpRates;
        var asked = rateIndex <= 0 || table.Length == 0 ? 1.0 : table[System.Math.Min(rateIndex, table.Length - 1)];
        var ceiling = Periapsis.ModHost.Native.Game.GameHooks.WarpRateCeiling;
        Periapsis.ModHost.Native.Game.GameHooks.WarpRateCeiling = double.IsNaN(ceiling) ? asked : System.Math.Min(ceiling, asked);
    }

    public bool CancelAutoWarp(int lockedWarpIndex = -1, bool forceCancel = false) => true;

    public void WarpTo(double UT, double maxTimeWarping = 8.0, double minTimeWarping = 2.5)
    {
    }
}

public partial class Versioning
{
    public static Versioning fetch = new Versioning();

    public int versionMajor = version_major;
    public int versionMinor = version_minor;
}

/// <summary>A vessel's autopilot (the head's stability assist is its own; the mode is kept).</summary>
public partial class VesselAutopilot
{
    public enum AutopilotMode
    {
        StabilityAssist = 0,
        Prograde = 1,
        Retrograde = 2,
        Normal = 3,
        Antinormal = 4,
        RadialIn = 5,
        RadialOut = 6,
        Target = 7,
        AntiTarget = 8,
        Maneuver = 9,
    }

    public AutopilotMode Mode { get; private set; } = AutopilotMode.StabilityAssist;

    public bool CanSetMode(AutopilotMode mode) => mode == AutopilotMode.StabilityAssist;

    public bool SetMode(AutopilotMode mode)
    {
        if (!CanSetMode(mode))
            return false;
        Mode = mode;
        return true;
    }
}

/// <summary>The autopilot's buttons (none shown here).</summary>
public class VesselAutopilotUI : MonoBehaviour
{
    public KSP.UI.UIStateToggleButton[] modeButtons = Array.Empty<KSP.UI.UIStateToggleButton>();
}

public partial class Vessel
{
    private VesselAutopilot _autopilot;

    public VesselAutopilot Autopilot => _autopilot ??= new VesselAutopilot();
}

namespace UnityEngine
{
    /// <summary>A double-precision 4-vector (in the game's assembly, under the engine's namespace).</summary>
    public partial struct Vector4d
    {
        public double x;
        public double y;
        public double z;
        public double w;

        public Vector4d(double x, double y, double z, double w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        public static implicit operator Vector4(Vector4d v) => new Vector4((float)v.x, (float)v.y, (float)v.z, (float)v.w);
    }
}

namespace KSP.UI
{
    /// <summary>A two-state button (kept).</summary>
    public class UIStateToggleButton : MonoBehaviour
    {
        public bool currentState;

        public void SetState(bool state) => currentState = state;
    }
}

namespace KSP.UI.Screens
{
    /// <summary>The staging stack. Staging is the head's: a request here is passed to the host when it listens, else dropped [H].</summary>
    public partial class StageManager : MonoBehaviour
    {
        public static Action PeriapsisActivateNextStage;

        /// <summary>Plan 1937: the stage count a vessel gets from its staging (KIS's lone-part path sets the new vessel's current stage from it). Zero here: the head stages [H].</summary>
        public static int RecalculateVesselStaging(Vessel vessel) => 0;

        public static void ActivateNextStage() => PeriapsisActivateNextStage?.Invoke();

        public static bool CanSeparate => true;

        public static int CurrentStage => global::FlightGlobals.ActiveVessel != null ? global::FlightGlobals.ActiveVessel.currentStage : 0;

        public static int StageCount => CurrentStage + 1;
    }
}

namespace KSP.UI.Screens.Flight
{
    /// <summary>The crew portraits (no IVA overlay here).</summary>
    public class KerbalPortraitGallery : MonoBehaviour
    {
        public static bool isIVAOverlayVisible => false;
    }

    /// <summary>The control-input gauges (none drawn here).</summary>
    public class LinearControlGauges : MonoBehaviour
    {
        public List<UnityEngine.UI.Image> inputGaugeImages = new List<UnityEngine.UI.Image>();
    }
}
