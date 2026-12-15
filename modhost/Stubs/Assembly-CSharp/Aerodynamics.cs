// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Periapsis.ModHost.Native.Engine;
using UnityEngine;

// Plan 1648 (ADR-020): the game names the aerodynamics mod binds to, from the census of its member references (plan 1620): drag cubes, the physics
// settings it reads and writes, the part, vessel and body fields its model reads, the editor and flight UI names its windows use, its settings file and
// its save-upgrade hook. Names and signatures are the census's; behaviour is labelled at each member. Our sim computes its own aerodynamics: nothing
// here feeds a force into the flight (plan 1648's decision, option b).

/// <summary>Plan 1648: the physics settings the aerodynamics mod reads, and the ones it writes (kept for the process; our sim does not read them).</summary>
public partial class PhysicsGlobals
{
    private static readonly Dictionary<string, double> Written = new Dictionary<string, double>();

    private static double Setting(string key, double fallback) => Written.TryGetValue(key, out var v) ? v : Value(key, fallback);

    private static void Write(string key, double value) => Written[key] = value;

    // Fallbacks: the reference install's Physics.cfg [C: read from the file]; the host gives the configured install's.
    // DragMultiplier, DragCubeMultiplier and the curves are plan 1642's (FlightComputers.cs); the cube multiplier's setter is this plan's.
    internal static float DragCubeMultiplierValue
    {
        get => (float)Setting("dragCubeMultiplier", 0.1);
        set => Write("dragCubeMultiplier", value);
    }

    public static float AngularDragMultiplier => (float)Setting("angularDragMultiplier", 2.0);

    /// <summary>
    /// Plan 2109: the multiplier on a physics object's gravity force (a field, as the game's; KAS's loose cable connector multiplies its gravity by it
    /// every physics frame). The stock value is 1 [P]; kept as a field with no setter path from the config [H].
    /// </summary>
    public static double GraviticForceMultiplier = 1.0;

    /// <summary>Plan 2109: whether drag acts on physics objects (the stock Physics.cfg's <c>applyDrag</c>, true).</summary>
    public static bool ApplyDrag => Setting("applyDrag", 1.0) > 0.5;

    /// <summary>Plan 2109: whether a drag force is applied as an acceleration (the stock Physics.cfg's <c>dragUsesAcceleration</c>, true).</summary>
    public static bool DragUsesAcceleration => Setting("dragUsesAcceleration", 1.0) > 0.5;

    /// <summary>Plan 1887: the setter is a stand-in no-op (the Kopernicus light shifter writes it).</summary>
    public static double RadiationFactor { get => Setting("radiationFactor", 1.0); set { } }

    public static double FullToCrossSectionLerpStart => Setting("fullToCrossSectionLerpStart", 0.8);

    public static double FullToCrossSectionLerpEnd => Setting("fullToCrossSectionLerpEnd", 1.5);

    public static double BuoyancyWaterAngularDragScalar => Setting("buoyancyWaterAngularDragScalar", 0.001);

    public static double BuoyancyWaterDragMinVel => Setting("buoyancyWaterDragMinVel", 0.4);

    /// <summary>Plan 1875: the sunlight at the home body's distance, W/m² (Kopernicus's light shifter prefab reads it; the fallback is the solar constant [H]).</summary>
    public static double SolarInsolationAtHome { get => Setting("solarInsolationAtHome", 1361.0); set { } }

    public static double BuoyancyWaterDragPartVelGreaterVesselMult
    {
        get => Setting("buoyancyWaterDragPartVelGreaterVesselMult", 1.5);
        set => Write("buoyancyWaterDragPartVelGreaterVesselMult", value);
    }

    public static float BuoyancyWaterDragSlow
    {
        get => (float)Setting("buoyancyWaterDragSlow", 2.0);
        set => Write("buoyancyWaterDragSlow", value);
    }

    public static double BuoyancyWaterDragTimer => Setting("buoyancyWaterDragTimer", 3.0);

    public static double BuoyancyWaterLiftScalarEnd => Setting("buoyancyWaterLiftScalarEnd", 0.025);

    /// <summary>The gas constant, J/(mol K) (the defined value; no install key [P]).</summary>
    public static double IdealGasConstant => 8.3144598;

    /// <summary>The Stefan-Boltzmann constant, W/(m² K⁴) (the physical value [P]).</summary>
    public static double StefanBoltzmanConstant => 5.670373e-8;

    /// <summary>A shader property id for part temperature colours (an id the host made up [H]).</summary>
    public static int TemperaturePropertyID => Shader.PropertyToID("_TemperatureColor");

    public static bool ThermalColorsDebug => false;

    /// <summary>Whether the debug aero overlays are on (the game's debug toggles; off unless a mod sets them).</summary>
    public static bool AeroDataDisplay => Setting("periapsisAeroDataDisplay", 0) > 0.5;

    public static bool AeroForceDisplay
    {
        get => Setting("periapsisAeroForceDisplay", 0) > 0.5;
        set => Write("periapsisAeroForceDisplay", value ? 1 : 0);
    }

    public static float AeroForceDisplayScale
    {
        get => (float)Setting("periapsisAeroForceDisplayScale", 1.0);
        set => Write("periapsisAeroForceDisplayScale", value);
    }

    /// <summary>The drag of a face at a dot of its normal with the flow and a Mach number: here the multiplier curve at Mach, 1 when empty [H].</summary>
    public static float DragCurveValue(SurfaceCurvesList curves, float dotNormalized, float mach)
    {
        var c = curves.dragCurveMultiplier ?? SurfaceCurves.dragCurveMultiplier;
        return c == null || c.KeyCount == 0 ? 1f : c.Evaluate(mach);
    }
}

/// <summary>Plan 1648: per-face drag data of a cube (kept; our aero reads its own cubes).</summary>
public partial class DragCube
{
    /// <summary>The six faces (order [P]: the modder reference's).</summary>
    public enum DragFace
    {
        XP = 0,
        XN = 1,
        YP = 2,
        YN = 3,
        ZP = 4,
        ZN = 5,
    }

}

public partial class DragCubeList
{
    public static Vector3 GetFaceDirection(DragCube.DragFace face) => face switch
    {
        DragCube.DragFace.XP => Vector3.right,
        DragCube.DragFace.XN => -Vector3.right,
        DragCube.DragFace.YP => Vector3.up,
        DragCube.DragFace.YN => -Vector3.up,
        DragCube.DragFace.ZP => Vector3.forward,
        _ => -Vector3.forward,
    };
}

/// <summary>Plan 1648: something that can shield parts from the air flow (a cargo bay, a fairing).</summary>
public interface IAirstreamShield
{
}

/// <summary>Plan 1648: a module with several drag cubes it blends (a parachute).</summary>
public interface IMultipleDragCube
{
    /// <summary>The engine's members of the interface (ROUtils' drag cube tool, which Procedural Fairings calls, asks a part's modules for them).</summary>
    string[] GetDragCubeNames();

    void AssumeDragCubePosition(string name);

    bool UsesProceduralDragCubes();

    bool IsMultipleCubesActive { get; }
}

// ITorqueProvider, FlightInputCallback, Part.rb, PhysicsSignificance and bodyLiftMultiplier are plan 1642's (FlightComputers.cs).
public partial class Part
{
    /// <summary>
    /// Plan 1652: the per-type module lookup caches the community fixes' fast module search reads (modsigs: both fields on <c>Part</c>; the aerodynamics
    /// mod's geometry module calls that search in its start and threw 401 missing-field exceptions in a Kerbal X editor-and-flight run [C]). Empty at
    /// first [H: who fills them in the original is not known; the search fills them on a miss, and a stand-in part's modules do not change after it starts].
    /// </summary>
    public System.Collections.Generic.Dictionary<System.Type, PartModule> cachedModules = new System.Collections.Generic.Dictionary<System.Type, PartModule>();

    public System.Collections.Generic.Dictionary<System.Type, System.Collections.Generic.List<PartModule>> cachedModuleLists =
        new System.Collections.Generic.Dictionary<System.Type, System.Collections.Generic.List<PartModule>>();

    public float angularDrag;
    public Vector3 dragVector;
    public Vector3 dragVectorDirLocal;
    public float dragVectorSqrMag;
    public double exposedArea;
    public double radiativeArea;
    public bool isMirrored;
    public Part potentialParent;
    public double submergedLiftScalar;
    public double submergedDragScalar;
    public float waterAngularDragMultiplier = 1f;

    private readonly List<IAirstreamShield> _shields = new List<IAirstreamShield>();

    /// <summary>Plan 1648: a shield over the part (kept; our aero decides occlusion itself). The return value is the callback that removes it [H].</summary>
    public Callback<IAirstreamShield> AddShield(IAirstreamShield shield)
    {
        if (shield != null && !_shields.Contains(shield))
            _shields.Add(shield);
        return RemoveShield;
    }

    public void RemoveShield(IAirstreamShield shield) => _shields.Remove(shield);

    /// <summary>Plan 1648: whether the part has a command module that can control (no stand-in part does [H]).</summary>
    public bool isControllable => vessel != null && vessel.isCommandable;

    /// <summary>Plan 1648: forces a mod puts on the part, summed until the host reads them (<see cref="PeriapsisTakeForces"/>). Nothing moves the craft by them.</summary>
    public Vector3d PeriapsisForce { get; private set; }

    public Vector3d PeriapsisTorque { get; private set; }

    /// <summary>
    /// Plan 2365 (slice A1): set by the host while it sends <c>FixedUpdate</c> to an engine module (a <c>ModuleEngines</c> subclass, the engine solver mod's
    /// <c>ModuleEnginesSolver</c>, or its exhaust push <c>DeferredEngineExhaustDamage</c>). Their <c>AddForce</c>/<c>AddForceAtPosition</c> is the engine's own
    /// thrust, which our thruster group already flies, so it goes to <see cref="PeriapsisEngineForce"/> and not into the vessel's aerodynamic load. The
    /// engine solver mod applies its thrust this way (<c>modil SolverEngines.dll</c>: <c>ModuleEngines.FixedUpdate</c> calls <c>AddForceAtPosition</c>).
    /// </summary>
    /// <summary>Plan 2365: the engine-scope forces since the last <see cref="PeriapsisTakeForces"/> (never read as aerodynamics).</summary>
    public Vector3d PeriapsisEngineForce { get; private set; }

    /// <summary>Plan 2365: the engine-scope torque (about the part's transform origin, as <see cref="PeriapsisTorque"/>) since the last take.</summary>
    public Vector3d PeriapsisEngineTorque { get; private set; }

    public void AddForce(Vector3d force)
    {
        if (PeriapsisEngineForceScope.Active)
            PeriapsisEngineForce += force;
        else
            PeriapsisForce += force;
    }

    public void AddForceAtPosition(Vector3d force, Vector3d position)
    {
        if (PeriapsisEngineForceScope.Active)
        {
            PeriapsisEngineForce += force;
            if (transform != null)
                PeriapsisEngineTorque += Vector3d.Cross(position - (Vector3d)transform.position, force);
            return;
        }
        PeriapsisForce += force;
        if (transform != null)
            PeriapsisTorque += Vector3d.Cross(position - (Vector3d)transform.position, force);
    }

    public void AddTorque(Vector3d torque)
    {
        if (PeriapsisEngineForceScope.Active)
            PeriapsisEngineTorque += torque;
        else
            PeriapsisTorque += torque;
    }

    /// <summary>The summed aerodynamic force and torque since the last call, then cleared. The engine-scope sums are discarded here too (plan 2365).</summary>
    public (Vector3d Force, Vector3d Torque) PeriapsisTakeForces()
    {
        var r = (PeriapsisForce, PeriapsisTorque);
        PeriapsisForce = default;
        PeriapsisTorque = default;
        PeriapsisEngineForce = default;
        PeriapsisEngineTorque = default;
        return r;
    }

    /// <summary>The model components of a type under the model object of a name (the whole model when the name is empty).</summary>
    public List<T> FindModelComponents<T>(string childName) where T : Component
    {
        if (string.IsNullOrEmpty(childName))
            return FindModelComponents<T>();
        var t = transform == null ? null : Deep(transform, childName);
        return t == null ? new List<T>() : new List<T>(t.gameObject.GetComponentsInChildren<T>());
    }

    private static Transform Deep(Transform t, string name)
    {
        if (t.name == name)
            return t;
        foreach (Transform c in t)
            if (Deep(c, name) is { } hit)
                return hit;
        return null;
    }

    public List<Renderer> FindModelRenderersCached() => FindModelComponents<Renderer>();

    /// <summary>
    /// Plan 1665: the aerodynamics mod's exposure pass calls this by reflection before it reads the part's renderers ("make sure renderers are set up";
    /// its published source). Our parts' renderers exist from the model build, so there is nothing to set up.
    /// </summary>
    private void CreateRendererLists()
    {
    }

    public Collider[] GetPartColliders() => transform == null ? Array.Empty<Collider>() : gameObject.GetComponentsInChildren<Collider>();

    /// <summary>
    /// Plan 2118: the host's seam for a decoupled subtree (not a loader literal): set by the provider, called with the part that came off and the vessel it
    /// left. The provider moves the subtree to a stand-in vessel of its own and asks the flight to split the sim's vessel the same way.
    /// </summary>
    public static Action<Part, Vessel> PeriapsisDecoupled;

    /// <summary>
    /// Plan 2118: a mod asks the part to come off its parent (KAS's winch lets a coupled hook go). The part leaves its parent's children, the nodes between
    /// them are cleared, and the part and everything below it become a vessel of their own; the events of the original's decoupling follow [P: the order
    /// of the events is the original's: onPartDeCouple, the split, onVesselCreate, onPartDeCoupleNewVesselComplete, onPartDeCoupleComplete]. The break
    /// force is not used [H: nothing here applies a joint's break].
    /// </summary>
    public void decouple(float breakForce = 0f)
    {
        if (parent == null)
            return;
        var former = parent;
        var left = vessel;
        GameEvents.onPartDeCouple.Fire(this);
        former.children.Remove(this);
        _formerParent = former;
        _formerNodes = new List<(AttachNode Node, Part Was)>();
        foreach (var node in former.attachNodes)
            if (node.attachedPart == this)
            {
                _formerNodes.Add((node, this));
                node.attachedPart = null;
            }
        foreach (var node in attachNodes)
            if (node.attachedPart == former)
            {
                _formerNodes.Add((node, former));
                node.attachedPart = null;
            }
        if (srfAttachNode != null && srfAttachNode.attachedPart == former)
        {
            _formerNodes.Add((srfAttachNode, former));
            srfAttachNode.attachedPart = null;
        }
        parent = null;
        PeriapsisDecoupled?.Invoke(this, left);
        var created = vessel;
        if (created != null && created != left)
        {
            GameEvents.onVesselCreate.Fire(created);
            GameEvents.onPartDeCoupleNewVesselComplete.Fire(left, created);
        }
        GameEvents.onPartDeCoupleComplete.Fire(this);
    }

    // Plan 2120: what the last decouple took off, so a coupling can put it back (the parent and the nodes that held each other).
    private Part _formerParent;
    private List<(AttachNode Node, Part Was)> _formerNodes;

    /// <summary>
    /// Plan 2120: the host's seam for a coupled part (not a loader literal): set by the provider, called with the part and the vessel it was in. The
    /// provider puts the part and its subtree back in its new parent's stand-in vessel and asks the flight to merge the sim's vessels.
    /// </summary>
    public static Action<Part, Vessel> PeriapsisCoupled;

    /// <summary>Plan 2123: the host's seam for how many parts the flight's vessel has (the stand-in vessel holds only the parts that have modules); null: the stand-in's count.</summary>
    public static Func<Vessel, int> PeriapsisFlightPartCount;

    /// <summary>
    /// Plan 2120: the part joins <paramref name="tgtPart"/> as its child (a winch's hook reeled home). When it is the parent it came off, the parent link
    /// and the nodes that held each other are restored; the events of the original's coupling follow. A part already a child of the target is left as it is.
    /// [P: onPartCouple and onPartCoupleComplete, in the original's order; H: the nodes of a part that never was attached are not made.]
    /// </summary>
    public void Couple(Part tgtPart)
    {
        if (tgtPart == null || parent == tgtPart || tgtPart == this)
            return;
        var from = vessel;
        // Plan 2123: a part that is inside another vessel's tree becomes the root of that tree first (the parents on the way up to the old root turn round to be its
        // children), then the whole tree hangs from the target: coupling two vessels makes them one tree, as the original's does.
        if (parent != null && vessel != tgtPart.vessel)
        {
            var path = new List<Part>();
            for (var p = this; p != null; p = p.parent)
                path.Add(p);
            for (var i = path.Count - 1; i > 0; i--)
            {
                path[i].children.Remove(path[i - 1]);
                path[i - 1].children.Add(path[i]);
                path[i].parent = path[i - 1];
            }
            parent = null;
        }
        parent?.children.Remove(this);
        parent = tgtPart;
        if (!tgtPart.children.Contains(this))
            tgtPart.children.Add(this);
        var redock = _formerParent == tgtPart && _formerNodes != null;
        if (redock)
        {
            foreach (var (node, was) in _formerNodes)
                node.attachedPart = was;
            _formerNodes = null;
        }
        // Plan 2119 (slice 5): a re-dock is told to the provider, which merges the pieces at the pose the part hung at; any other coupling (KIS puts a part that lay free on
        // a craft) joins the target's stand-in vessel here (PartCouple.cs) and reaches the flight as plan 2119's attach intent, from the event.
        // Plan 2123: a coupling of a whole vessel of several parts (a Kerbal Attachment System link in its docked mode) goes the same way: the flight merges the two vessels
        // where they stand (the couple request), so it is never also an attach intent (which carries a single free part only). Exactly one of the two paths runs.
        var wholeVessel = !redock && from != null && tgtPart.vessel != null && from != tgtPart.vessel && (PeriapsisFlightPartCount?.Invoke(from) ?? from.parts.Count) > 1;
        PeriapsisRedocking = redock || wholeVessel;
        try
        {
            GameEvents.onPartCouple.Fire(new GameEvents.FromToAction<Part, Part>(this, tgtPart));
            if (redock)
                PeriapsisCoupled?.Invoke(this, from);
            else
            {
                // The provider moves the stand-in parts and asks the flight for the merge; the join below then finds them in one vessel already (and does nothing).
                if (wholeVessel)
                    PeriapsisCoupled?.Invoke(this, from);
                JoinVesselOf(tgtPart);
            }
        }
        finally
        {
            PeriapsisRedocking = false;
        }
        GameEvents.onPartCoupleComplete.Fire(new GameEvents.FromToAction<Part, Part>(this, tgtPart));
        if (tgtPart.vessel is { } joined)
        {
            GameEvents.onVesselPartCountChanged.Fire(joined);
            GameEvents.onVesselWasModified.Fire(joined);
        }
    }

    /// <summary>Plan 2120: the part this one was last cut off (null when it never was).</summary>
    public Part PeriapsisFormerParent => _formerParent;

    /// <summary>Plan 2118: a part undocked with the vessel info it had before it was joined; here it comes off its parent as <see cref="decouple"/> does.</summary>
    public void Undock(DockedVesselInfo info) => decouple(0f);

    /// <summary>
    /// Plan 2118: the node of this part through which <paramref name="target"/> is reached along the nodes' links, without passing through
    /// <paramref name="ignore"/> (null: nothing is skipped); null when it cannot be reached.
    /// </summary>
    public AttachNode FindPartThroughNodes(Part target, Part ignore)
    {
        foreach (var node in attachNodes)
        {
            var next = node.attachedPart;
            if (next == null || next == ignore)
                continue;
            if (next == target || Reaches(next, target, this, new HashSet<Part> { this }))
                return node;
        }
        return null;
    }

    private static bool Reaches(Part from, Part target, Part ignore, HashSet<Part> seen)
    {
        if (!seen.Add(from))
            return false;
        foreach (var node in from.attachNodes)
        {
            var next = node.attachedPart;
            if (next == null || next == ignore)
                continue;
            if (next == target || Reaches(next, target, ignore, seen))
                return true;
        }
        return false;
    }
}

/// <summary>Plan 1648: an asteroid part (type only; no asteroid is a stand-in part [H]).</summary>
public class PAsteroid : Part
{
}

/// <summary>Plan 1648: a planted flag (type only).</summary>
public class FlagSite : PartModule
{
}

public partial class Vessel
{
    /// <summary>Plan 2123: whether the vessel's body is held in place (a vessel on the ground is held by its own sleep anchor in the original); none of ours is [H].</summary>
    public bool IsAnchored => false;

    /// <summary>Plan 2123: makes the vessel the controlled one (the flight's own choice of the controlled vessel stays; a mod's call changes nothing here) [H].</summary>
    public void MakeActive()
    {
    }

    /// <summary>Plan 2123: lets go of the anchor a vessel's body has (none here).</summary>
    public void ResetRBAnchor()
    {
    }

    /// <summary>Plan 1648: the vessel's velocity in double precision, a field (census). The mirror does not write it: zero, as <see cref="srf_velocity"/> [H].</summary>
    public Vector3d velocityD;

    /// <summary>Plan 1648: the vessel's modules as a list field (census); the host fills it when it attaches them [H: empty until then].</summary>
    public List<VesselModule> vesselModules = new List<VesselModule>();

    public CelestialBody lastBody;
    public double convectiveCoefficient;

    /// <summary>Plan 1648: the autopilot's callback chain (a mod adds to it; the host runs it from no control path [H]).</summary>
    public FlightInputCallback OnAutopilotUpdate;

    /// <summary>Plan 1648: whether the vessel can be commanded (a stand-in vessel always can [H]).</summary>
    public bool isCommandable => true;

    public T FindVesselModuleImplementing<T>() where T : class
    {
        foreach (var m in vesselModules)
            if (m is T t)
                return t;
        return GetComponent<T>();
    }
}

public partial class CelestialBody
{
    /// <summary>Plan 1648: the sea's density, t/m³ (the stock default [P]; a body without a sea keeps it too).</summary>
    public double oceanDensity = 1.0;

    /// <summary>Plan 1648: the air's density at sea level, kg/m³ (0 here unless the host sets it [H]).</summary>
    public double atmDensityASL;

    /// <summary>Plan 1648: the air's molar mass, kg/mol (the stock home air's [P]).</summary>
    public double atmosphereMolarMass = 0.0289644;

    /// <summary>Plan 1648: the spin axis in the world frame (up, as the stand-in world has no tilt [H]).</summary>
    public Vector3d RotationAxis => Vector3d.up;
}

public partial class FlightGlobals
{
    public static float getAltitudeAtPos(Vector3 position) => ActiveVessel == null || ActiveVessel.mainBody == null
        ? 0f
        : (float)ActiveVessel.mainBody.GetAltitude((Vector3d)position);
}

public partial class FlightLogger
{
    /// <summary>Plan 1648: mission elapsed time, s (the active vessel's).</summary>
    public static double met => FlightGlobals.ActiveVessel == null ? 0.0 : FlightGlobals.ActiveVessel.missionTime;
}

public static partial class GameEvents
{
    public static EventData<ShipConstruct> onEditorUndo = new EventData<ShipConstruct>("onEditorUndo");
    public static EventData<ShipConstruct> onEditorRedo = new EventData<ShipConstruct>("onEditorRedo");
    public static EventData<Part> onFairingsDeployed = new EventData<Part>("onFairingsDeployed");
}

public static partial class KSPUtil
{
    /// <summary>A file name with the characters the file system forbids replaced by '_'.</summary>
    public static string SanitizeFilename(string fileName)
    {
        var chars = (fileName ?? "").ToCharArray();
        var bad = System.IO.Path.GetInvalidFileNameChars();
        for (var i = 0; i < chars.Length; i++)
            if (Array.IndexOf(bad, chars[i]) >= 0)
                chars[i] = '_';
        return new string(chars);
    }

    /// <summary>A time stamp as days, hours, minutes and seconds (the host's calendar; the format [H]).</summary>
    public static string PrintTimeStamp(double time, bool days = false, bool years = false)
    {
        var t = (long)Math.Max(0, time);
        var dayS = 6 * 3600;
        var d = t / dayS;
        t %= dayS;
        var s = $"{t / 3600:00}:{t / 60 % 60:00}:{t % 60:00}";
        return days || d > 0 ? $"{d}d, {s}" : s;
    }
}

public partial class ConfigNode
{
    public void AddValue(string name, long value) => AddValue(name, value.ToString(CultureInfo.InvariantCulture));

    public void AddValue(string name, ulong value) => AddValue(name, value.ToString(CultureInfo.InvariantCulture));

    public void AddValue(string name, Vector2 value) => AddValue(name, WriteVector(value));

    public void AddValue(string name, Vector3 value) => AddValue(name, WriteVector(value));

    public void AddValue(string name, Vector4 value) => AddValue(name, WriteVector(value));

    public void AddValue(string name, Quaternion value) => AddValue(name, WriteQuaternion(value));

    public void AddValue(string name, Color value) => AddValue(name, WriteColor(value));

    public void AddValue(string name, Color32 value) => AddValue(name, WriteColor(value));

    /// <summary>The first child of a name whose value of a name equals a value.</summary>
    public ConfigNode GetNode(string name, string valueName, string value)
    {
        foreach (var n in GetNodes(name))
            if (n.GetValue(valueName) == value)
                return n;
        return null;
    }
}

/// <summary>Plan 1648: the text-to-value helpers of the game's assembly (the same text forms as <see cref="ConfigNode"/>'s readers).</summary>
public static class ParseExtensions
{
    public static string[] ParseArray(string text, params char[] separators) =>
        (text ?? "").Split(separators == null || separators.Length == 0 ? new[] { ',' } : separators, StringSplitOptions.RemoveEmptyEntries);

    private static bool Try<T>(string text, Func<string, T> parse, out T value)
    {
        value = default;
        if (string.IsNullOrEmpty(text))
            return false;
        try
        {
            value = parse(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (IndexOutOfRangeException)
        {
            return false;
        }
    }

    public static bool TryParseColor(string text, out Color value) => Try(text, ConfigNode.ParseColor, out value);

    public static bool TryParseColor32(string text, out Color32 value) => Try(text, ConfigNode.ParseColor32, out value);

    public static bool TryParseQuaternion(string text, out Quaternion value) => Try(text, ConfigNode.ParseQuaternion, out value);

    public static bool TryParseVector2(string text, out Vector2 value) => Try(text, ConfigNode.ParseVector2, out value);

    public static bool TryParseVector3(string text, out Vector3 value) => Try(text, ConfigNode.ParseVector3, out value);

    public static bool TryParseVector4(string text, out Vector4 value) => Try(text, ConfigNode.ParseVector4, out value);

    public static bool TryParseRect(string text, out Rect value)
    {
        value = default;
        if (!TryParseVector4(text, out var v))
            return false;
        value = new Rect(v.x, v.y, v.z, v.w);
        return true;
    }
}

public partial struct Vector3d
{
    public static Vector3d Min(Vector3d a, Vector3d b) => new Vector3d(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
}

namespace UnityEngine
{
    public partial struct Vector4d
    {
        public Vector4d(double x, double y, double z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            w = 0;
        }

        public static Vector4d zero => new Vector4d(0, 0, 0, 0);

        public static implicit operator Vector4d(Vector4 v) => new Vector4d(v.x, v.y, v.z, v.w);
    }
}

public partial class FlightIntegrator
{
    public double mach;
    public double pseudoReDragMult = 1.0;
    public Vector3 sunVector;
}

public partial class ModuleResourceIntake
{
    [KSPField]
    public string intakeTransformName = "Intake";

    [KSPField]
    public string occludeNode = "";

    public AttachNode node;
}

public partial class PartThermalData
{
    public double bodyAreaMultiplier = 1.0;
    public double sunAreaMultiplier = 1.0;
}

public partial class VesselModule
{
    public virtual void OnLoadVessel()
    {
    }

    public virtual void OnUnloadVessel()
    {
    }
}

public static partial class XKCDColors
{
    public static Color KSPNotSoGoodOrange => H(0xe0a400);
    public static Color BrightYellow => H(0xfffd01);
    public static Color LightCyan => H(0xacfffc);
    public static Color RadioactiveGreen => H(0x2cfa1f);
}

public partial class ModuleProceduralFairing
{
    [KSPField]
    public float ejectionForce = 100f;

    /// <summary>Plan 1648: deploys the fairing (an event fires; the host's fairing is not opened from here [H]).</summary>
    public void DeployFairing() => GameEvents.onFairingsDeployed.Fire(part);
}

public partial class PartBuoyancy
{
    public double splashedCounter;
}

public static partial class FXMonger
{
    /// <summary>Plan 1648: an explosion effect at a point (nothing is drawn by the layer [H]).</summary>
    public static void Explode(Part part, Vector3d position, double power)
    {
    }
}

namespace ModuleWheels
{
    public partial class ModuleWheelDeployment
    {
        public void ActionToggle(KSPActionParam param)
        {
        }
    }
}

namespace TMPro
{
    public partial class TMP_Text
    {
        public void SetText(string sourceText) => text = sourceText ?? "";

        /// <summary>Plan 1663: how text past the box is shown (kept; the head draws a label whole).</summary>
        public TextOverflowModes overflowMode { get; set; }
    }

    /// <summary>Plan 1663 (KSPCommunityFixes, the texture loader, the planet pack): overflow modes, values [P: the public reference's order].</summary>
    public enum TextOverflowModes
    {
        Overflow = 0,
        Ellipsis = 1,
        Masking = 2,
        Truncate = 3,
        ScrollRect = 4,
        Page = 5,
        Linked = 6,
    }

    public partial class TMP_InputField
    {
        /// <summary>Plan 1663: the end-edit and submit events (a string each).</summary>
        public class SubmitEvent : UnityEngine.Events.UnityEvent<string>
        {
        }

        public SubmitEvent onEndEdit { get; } = new SubmitEvent();

        public SubmitEvent onSubmit { get; } = new SubmitEvent();
    }
}

namespace KSP.UI.Screens
{
    public partial class ProtoStageIcon
    {
        public void SetBackgroundColor(UnityEngine.Color color) => PeriapsisBackground = color;

        public UnityEngine.Color PeriapsisBackground { get; private set; }
    }
}

/// <summary>Plan 1648: an air brake surface.</summary>
public class ModuleAeroSurface : ModuleLiftingSurface
{
}

/// <summary>Plan 1648: a set of editor facilities (values [H]).</summary>
[Flags]
public enum EditorFacilities
{
    NONE = 0,
    VAB = 1,
    SPH = 2,
}

/// <summary>Plan 1648: whether the camera is in mouse look (never here: the head owns the camera).</summary>
public static class CameraMouseLook
{
    public static bool GetMouseLook(bool includeKey = true) => false;
}

/// <summary>Plan 1648: a drawn arrow on a transform (kept; the layer draws no 3-D arrows [H]).</summary>
public class ArrowPointer : MonoBehaviour
{
    public Color Color { get; set; }

    public Vector3 Direction { get; set; }

    public float Length { get; set; }

    public static ArrowPointer Create(Transform parent, Vector3 localPosition, Vector3 direction, float length, Color color, bool worldSpace)
    {
        var go = new GameObject("ArrowPointer");
        if (parent != null)
            go.transform.SetParent(parent);
        go.transform.localPosition = localPosition;
        var a = go.AddComponent<ArrowPointer>();
        a.Direction = direction;
        a.Length = length;
        a.Color = color;
        return a;
    }
}

/// <summary>Plan 1648: tints a part's materials (kept; the head draws its own parts).</summary>
public class MaterialColorUpdater
{
    public MaterialColorUpdater(Transform t, int propertyID)
    {
    }

    public Color Color { get; private set; }

    public void Update(Color color, bool force = false) => Color = color;
}

/// <summary>Plan 1648: the cockpit speed readout prop. A mod subclasses it and writes <see cref="textObject"/>.</summary>
public class InternalSpeed : InternalModule
{
    public InternalText textObject;

    public InternalSpeed()
    {
    }

    public override void OnUpdate()
    {
    }
}

namespace KSP.UI.Screens.Flight
{
    /// <summary>Plan 1648: the flight HUD's speed readout. A mod writes its two labels; the head draws its own readout [H: the labels are not shown].</summary>
    public class SpeedDisplay : MonoBehaviour
    {
        private static SpeedDisplay _instance;

        public static SpeedDisplay Instance => _instance ??= new GameObject("SpeedDisplay").AddComponent<SpeedDisplay>();

        public TMPro.TextMeshProUGUI textSpeed = new TMPro.TextMeshProUGUI();
        public TMPro.TextMeshProUGUI textTitle = new TMPro.TextMeshProUGUI();
    }
}

namespace KSP.IO
{
    /// <summary>
    /// Plan 1648: a mod's own settings file. The values live in memory for the process, and <c>save</c> writes them to the mod's file area
    /// (<c>IOUtils.GetFilePathFor</c>, under the mod's <c>PluginData</c>: the run's overlay for a protected install, the install's folder
    /// otherwise, which is where the mod's own files go). <c>load</c> reads them back when the configuration is first created, so a setting
    /// saved by one launch is the value of the next (plan 2056; before, both were no-ops and a setting lasted until the game was closed).
    /// [H: the stock file format is not known; this is a ConfigNode with one value per key, typed by a prefix.]
    /// </summary>
    public class PluginConfiguration
    {
        private static readonly Dictionary<string, PluginConfiguration> ByType = new Dictionary<string, PluginConfiguration>();
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>();
        private readonly string _path;

        /// <summary>Plan 2056: the file a configuration is saved to. Null uses <c>IOUtils.GetFilePathFor</c>; a test sets it to a file of its own.</summary>
        public static System.Func<System.Type, Vessel, string> FileOverride;

        private PluginConfiguration(string path) => _path = path;

        /// <summary>Plan 2056: forgets the configurations made so far, as a new launch has none (a test's second launch reads the file).</summary>
        public static void ResetForTests() => ByType.Clear();

        /// <summary>The file a type's configuration is saved to (per type, and per vessel when a flight is given).</summary>
        public static string FileFor(System.Type type, Vessel flight)
        {
            if (FileOverride != null)
                return FileOverride(type, flight);
            var name = (flight == null ? "" : "flight-" + flight.id + "-") + type.Name + ".cfg";
            return IOUtils.GetFilePathFor(type, name, flight);
        }

        public static PluginConfiguration CreateForType<T>(Vessel flight = null)
        {
            var key = typeof(T).FullName + "|" + (flight == null ? "" : flight.id.ToString());
            if (!ByType.TryGetValue(key, out var c))
            {
                ByType[key] = c = new PluginConfiguration(FileFor(typeof(T), flight));
                c.load();
            }
            return c;
        }

        public T GetValue<T>(string key, T _default) => _values.TryGetValue(key ?? "", out var v) && v is T t ? t : _default;

        public T GetValue<T>(string key) => GetValue(key, default(T));

        public void SetValue(string key, object value) => _values[key ?? ""] = value;

        public object this[string key]
        {
            get => _values.TryGetValue(key ?? "", out var v) ? v : null;
            set => _values[key ?? ""] = value;
        }

        /// <summary>Plan 2056: reads the saved values (typed by their prefix); a missing or unreadable file leaves the configuration empty.</summary>
        public void load()
        {
            if (string.IsNullOrEmpty(_path) || !System.IO.File.Exists(_path))
                return;
            ConfigNode node;
            try
            {
                node = ConfigNode.Load(_path);
            }
            catch (System.Exception)
            {
                return;
            }
            if (node == null)
                return;
            foreach (var v in node.Values)
            {
                var split = (v.value ?? "").IndexOf('|');
                if (split <= 0)
                    continue;
                var parsed = ParseTyped(v.value.Substring(0, split), v.value.Substring(split + 1));
                if (parsed != null)
                    _values[v.name ?? ""] = parsed;
            }
        }

        /// <summary>Plan 2056: writes the values to the file (a configuration with no file, or a value of another type, is kept in memory only).</summary>
        public void save()
        {
            if (string.IsNullOrEmpty(_path))
                return;
            var node = new ConfigNode("PluginConfiguration");
            foreach (var pair in _values)
            {
                var text = FormatTyped(pair.Value);
                if (text != null)
                    node.AddValue(pair.Key, text);
            }
            try
            {
                node.Save(_path);
            }
            catch (System.Exception)
            {
                // A file that cannot be written keeps the values in memory for the process, as before.
            }
        }

        private static string FormatTyped(object value) => value switch
        {
            bool b => "bool|" + (b ? "True" : "False"),
            int i => "int|" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
            long l => "long|" + l.ToString(System.Globalization.CultureInfo.InvariantCulture),
            float f => "float|" + f.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            double d => "double|" + d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            string s => "string|" + s,
            _ => null,
        };

        private static object ParseTyped(string type, string text)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            switch (type)
            {
                case "bool": return bool.TryParse(text, out var b) ? b : null;
                case "int": return int.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out var i) ? i : null;
                case "long": return long.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out var l) ? l : null;
                case "float": return float.TryParse(text, System.Globalization.NumberStyles.Float, culture, out var f) ? f : null;
                case "double": return double.TryParse(text, System.Globalization.NumberStyles.Float, culture, out var d) ? d : null;
                case "string": return text;
                default: return null;
            }
        }
    }
}

namespace SaveUpgradePipeline
{
    /// <summary>Plan 1648: one save-upgrade step (a mod's step is listed; the host's saves are not upgraded through them [H]).</summary>
    public abstract partial class UpgradeScript
    {
        public virtual string Name => GetType().Name;
    }

    /// <summary>Plan 1648: the list of save-upgrade steps.</summary>
    public partial class SaveUpgradePipeline : ScriptableObject
    {
        public List<UpgradeScript> upgradeScripts = new List<UpgradeScript>();
    }
}

/// <summary>Plan 1648: the game's save-upgrade pipeline object.</summary>
public class KSPUpgradePipeline : SaveUpgradePipeline.SaveUpgradePipeline
{
    private static KSPUpgradePipeline _pipeline;

    /// <summary>Plan 2162: the one pipeline object, an empty list of steps. FAR's control-surface fix finds it by reflection (a public static
    /// "Pipeline" property of this type, read with a null instance) and removes one step from the list; none is listed, so nothing is removed.</summary>
    public static KSPUpgradePipeline Pipeline => _pipeline ??= new KSPUpgradePipeline();
}
