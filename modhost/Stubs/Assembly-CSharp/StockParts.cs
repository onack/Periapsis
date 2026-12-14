// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

// Plan 1626 (ADR-020): stock modules and flight helpers the load census ranks next (names and shapes from the corpus DLLs' metadata, modsigs; values
// from the modder API reference where labelled). These are types mods name and read; none of them runs the stock behaviour here (our sim does) [H].

/// <summary>The stock active radiator (3 corpus DLLs read <c>IsCooling</c>). The stand-in reads whether the config's MODULE is on; it moves no heat [H].</summary>
public class ModuleActiveRadiator : PartModule
{
    [KSPField]
    public double maxEnergyTransfer = 10000.0;

    [KSPField]
    public double overcoolFactor = 0.25;

    [KSPField]
    public bool isCoreRadiator;

    [KSPField]
    public double maxLinksAway = 2.0;

    [KSPField(isPersistant = true)]
    public bool IsCooling;

    public ModuleDeployableRadiator _depRad;

    [KSPEvent(guiActive = true, guiName = "Activate Radiator")]
    public void Activate() => IsCooling = true;

    [KSPEvent(guiActive = true, guiName = "Deactivate Radiator")]
    public void Shutdown() => IsCooling = false;

    public override string GetInfo() => "";

    public virtual void Start() => _depRad = part != null ? part.FindModuleImplementing<ModuleDeployableRadiator>() : null;

    public virtual void FixedUpdate()
    {
    }
}

/// <summary>The stock deployable radiator panel.</summary>
public class ModuleDeployableRadiator : ModuleDeployablePart
{
}

/// <summary>The stock solar panel (3 corpus DLLs read its rate and resource). The stand-in carries the config's values; our sim makes the power [H].</summary>
public partial class ModuleDeployableSolarPanel : ModuleDeployablePart
{
    /// <summary>Panel shapes (values in the modder reference's order [P]).</summary>
    public enum PanelType
    {
        FLAT = 0,
        CYLINDRICAL = 1,
        SPHERICAL = 2,
    }

    [KSPField]
    public float chargeRate = 1f;

    [KSPField]
    public string resourceName = "ElectricCharge";

    [KSPField]
    public PanelType panelType = PanelType.FLAT;

    /// <summary>This tick's output, units per second (0 here: the stand-in does not run the panel [H]).</summary>
    [KSPField(guiActive = false)]
    public float flowRate;

    [KSPField]
    public float sunAOA;
}

/// <summary>The stock generator (2 corpus DLLs read whether it runs and its efficiency) [H: the stand-in does not run it].</summary>
public class ModuleGenerator : PartModule
{
    [KSPField]
    public bool isAlwaysActive;

    [KSPField]
    public bool isThrottleControlled;

    [KSPField(isPersistant = true)]
    public bool generatorIsActive;

    public float efficiency = 1f;

    public float throttle;

    public List<ModuleResource> resHandler_inputs = new List<ModuleResource>();

    [KSPEvent(guiActive = true, guiName = "Activate Generator")]
    public void Activate() => generatorIsActive = true;

    [KSPEvent(guiActive = true, guiName = "Shutdown Generator")]
    public void Shutdown() => generatorIsActive = false;
}

/// <summary>The stock air intake (3 corpus DLLs read its resource and flow) [H: flow 0; our sim's intake fills the tanks].</summary>
public partial class ModuleResourceIntake : PartModule
{
    [KSPField]
    public string resourceName = "IntakeAir";

    [KSPField(isPersistant = true)]
    public bool intakeEnabled = true;

    public float airFlow;

    /// <summary>Plan 1642: a double, as the autopilot mod binds it (the original's type; no corpus DLL binds a float) [P].</summary>
    [KSPField]
    public double area;
}

/// <summary>A crew member on a walk, as a module of its own part (3 corpus DLLs name the type; no walk is run through it [H]).</summary>
public partial class KerbalEVA : PartModule
{
    /// <summary>The surface gravity below which walking turns to bounding, in g [P: the field's role; the value [H]].</summary>
    public float minWalkingGee = 0.17f;

    public KerbalAnimationManager Animations = new KerbalAnimationManager();

    public ModuleInventoryPart ModuleInventoryPartReference => part != null ? part.FindModuleImplementing<ModuleInventoryPart>() : null;

    public bool OnALadder;

    /// <summary>The helmet's model, parented under the kerbal's head (KIS's inventory window reads it for an EVA inventory). Null: no helmet [H]. Plan 1871:
    /// a missing field made the whole inventory window's method fail, so the window was not drawn.</summary>
    public Transform helmetTransform;

    public bool JetpackDeployed;

    public float Fuel;

    /// <summary>
    /// Plan 2119: the speeds KIS's EVA tweaker item (a pack) multiplies and gives back, and the jump force. The values are [H] (the stock numbers are not in the
    /// install's data); the host does not walk the kerbal, the sim does, so no code of ours reads them. The tweaker's equip and unequip only need them to exist.
    /// </summary>
    public float walkSpeed = 3f;

    public float runSpeed = 6f;

    public float ladderClimbSpeed = 2f;

    public float swimSpeed = 2f;

    public float maxJumpForce = 3f;

    /// <summary>
    /// Plan 2119 (IL of KIS's helmet toggle, <c>SetHelmet</c>): the call pushes four flags (true, true, true, false); their meaning past the first two (helmet,
    /// neck ring) is [H]. The kerbal's head is not drawn from the stand-in (the sim owns the helmet). The call shows or hides the helmet's model (the button's
    /// label reads it back), raises the original's event, and tells the host so the flight takes the person's helmet off or puts it on (plan 395).
    /// </summary>
    public void ToggleHelmetAndNeckRing(bool helmetOn, bool neckRingOn, bool flagC, bool flagD)
    {
        // A toggle made by a listener of the host's own sync event is the mod answering what the sim did, not the player's click: it changes nothing (the sim's
        // value stays the model's) and is not reported, or it would put the helmet back the sim had just taken off (and raise the event again, without end).
        if (_periapsisSyncing)
            return;
        PeriapsisSetHelmet(helmetOn, neckRingOn);
        PeriapsisHelmetToggled?.Invoke(this, helmetOn);
    }

    [System.ThreadStatic]
    private static bool _periapsisSyncing;

    /// <summary>What the model shows when the part has no helmet transform to read it from.</summary>
    private bool _periapsisHelmetShown = true;

    /// <summary>The host's seam: told when a mod toggles a person's helmet (the flight carries it out and answers).</summary>
    public static System.Action<KerbalEVA, bool> PeriapsisHelmetToggled;

    /// <summary>True from a mod's toggle until the flight answered it: the sim's own value is not written over the mod's meanwhile.</summary>
    public bool PeriapsisHelmetPending;

    /// <summary>True while the helmet's model is shown.</summary>
    public bool PeriapsisHelmetOn => helmetTransform == null ? _periapsisHelmetShown : helmetTransform.gameObject.activeSelf;

    /// <summary>
    /// Shows or hides the helmet's model and raises <c>OnHelmetChanged</c>, without telling the host (the host's own sync, or the first half of a mod's toggle).
    /// A toggle a listener of the event makes meanwhile is ignored (<see cref="ToggleHelmetAndNeckRing"/>).
    /// </summary>
    public void PeriapsisSetHelmet(bool helmetOn, bool neckRingOn)
    {
        _periapsisHelmetShown = helmetOn;
        if (helmetTransform != null)
            helmetTransform.gameObject.SetActive(helmetOn);
        var was = _periapsisSyncing;
        _periapsisSyncing = true;
        try
        {
            GameEvents.OnHelmetChanged.Fire(this, helmetOn, neckRingOn);
        }
        finally
        {
            _periapsisSyncing = was;
        }
    }
}

/// <summary>A crew member's animation set (named by <see cref="KerbalEVA.Animations"/>; empty).</summary>
public partial class KerbalAnimationManager
{
}

/// <summary>A part's inventory (the type only).</summary>
public partial class ModuleInventoryPart : PartModule
{
    [KSPField]
    public int InventorySlots;

    [KSPField]
    public float packedVolumeLimit;

    /// <summary>Plan 1634 (SystemHeat): stored parts are not modelled through the stand-in: none of any name [H].</summary>
    public int TotalAmountOfPartStored(string partName) => 0;

    public bool RemoveNPartsFromInventory(string partName, int count, bool playSound = true) => false;
}

/// <summary>A crew member as the flight's IVA knows them (2 corpus DLLs read the crew record).</summary>
public partial class Kerbal : MonoBehaviour
{
    public ProtoCrewMember protoCrewMember;
}

/// <summary>Where a craft is built (values in the modder reference's order [P]).</summary>
public enum EditorFacility
{
    None = 0,
    VAB = 1,
    SPH = 2,
}

/// <summary>The editor's part categories (values in the modder reference's order [P]).</summary>
public enum PartCategories
{
    none = -1,
    Propulsion = 0,
    Control = 1,
    Structural = 2,
    Aero = 3,
    Utility = 4,
    Science = 5,
    Pods = 6,
    FuelTank = 7,
    Engine = 8,
    Communication = 9,
    Electrical = 10,
    Ground = 11,
    Thermal = 12,
    Payload = 13,
    Coupling = 14,
    Cargo = 15,
    Robotics = 16,
}

/// <summary>A vessel's action groups as on/off states (3 corpus DLLs): one entry per group bit, in the bits' order.</summary>
public class ActionGroupList
{
    public List<bool> groups = new List<bool>();

    public double[] cooldownTimes;

    public ActionGroupList()
    {
        for (var i = 0; i < 17; i++)
            groups.Add(false);
        cooldownTimes = new double[17];
    }

    public ActionGroupList(Vessel v) : this()
    {
    }

    private static int Index(KSPActionGroup group)
    {
        var bits = (int)group;
        if (bits == 0)
            return -1;
        var i = 0;
        while ((bits & 1) == 0)
        {
            bits >>= 1;
            i++;
        }
        return i;
    }

    public bool this[KSPActionGroup group]
    {
        get => Index(group) is var i and >= 0 && i < groups.Count && groups[i];
        set => SetGroup(group, value);
    }

    public void SetGroup(KSPActionGroup group, bool active)
    {
        var i = Index(group);
        if (i >= 0 && i < groups.Count)
            groups[i] = active;
    }

    public void ToggleGroup(KSPActionGroup group) => SetGroup(group, !this[group]);
}

/// <summary>A double-precision rotation (the game's, under the engine's namespace; 4 corpus DLLs).</summary>
namespace UnityEngine
{
    public partial struct QuaternionD
    {
        public double x;
        public double y;
        public double z;
        public double w;

        public QuaternionD(double x, double y, double z, double w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        public static QuaternionD identity => new QuaternionD(0, 0, 0, 1);

        /// <summary>A turn of <paramref name="angle"/> degrees about <paramref name="axis"/>.</summary>
        public static QuaternionD AngleAxis(double angle, Vector3d axis)
        {
            var n = axis.normalized;
            var h = angle * Math.PI / 360.0;
            var s = Math.Sin(h);
            return new QuaternionD(n.x * s, n.y * s, n.z * s, Math.Cos(h));
        }

        public static QuaternionD Inverse(QuaternionD q)
        {
            var n = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return n < 1e-30 ? identity : new QuaternionD(-q.x / n, -q.y / n, -q.z / n, q.w / n);
        }

        public static QuaternionD operator *(QuaternionD a, QuaternionD b) => new QuaternionD(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        public static Vector3d operator *(QuaternionD q, Vector3d v)
        {
            // v + 2w(q×v) + 2 q×(q×v)
            var u = new Vector3d(q.x, q.y, q.z);
            var t = Vector3d.Cross(u, v) * 2.0;
            return v + t * q.w + Vector3d.Cross(u, t);
        }

        public static implicit operator Quaternion(QuaternionD q) => new Quaternion((float)q.x, (float)q.y, (float)q.z, (float)q.w);

        public static implicit operator QuaternionD(Quaternion q) => new QuaternionD(q.x, q.y, q.z, q.w);
    }
}

/// <summary>The definitions in the resource library, enumerable and by name (3 corpus DLLs).</summary>
public class PartResourceDefinitionList : IEnumerable<PartResourceDefinition>
{
    private readonly PartResourceLibrary _library;

    internal PartResourceDefinitionList(PartResourceLibrary library) => _library = library;

    private List<PartResourceDefinition> All()
    {
        var list = new List<PartResourceDefinition>();
        foreach (var name in Periapsis.ModHost.Native.Game.GameHooks.ResourceNames?.Invoke() ?? Array.Empty<string>())
            if (_library.GetDefinition(name) is { } d)
                list.Add(d);
        return list;
    }

    public int Count => All().Count;

    public PartResourceDefinition this[string name] => _library.GetDefinition(name);

    public PartResourceDefinition this[int id] => _library.ById(id);

    public bool Contains(string name) => All().Exists(d => d.name == name);

    public IEnumerator<PartResourceDefinition> GetEnumerator() => All().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A shared string builder pool (2 to 3 corpus DLLs): one builder per thread, as the game's helper of that name [P].</summary>
public static class StringBuilderCache
{
    [ThreadStatic] private static StringBuilder _cached;

    public static StringBuilder Acquire(int capacity = 256)
    {
        var sb = _cached;
        if (sb == null)
            return new StringBuilder(capacity);
        _cached = null;
        sb.Clear();
        return sb;
    }

    public static void Release(StringBuilder sb) => _cached = sb;

    public static string ToStringAndRelease(StringBuilder sb)
    {
        var s = sb.ToString();
        Release(sb);
        return s;
    }

    public static string Format(string format, params object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args);
}

/// <summary>The game's loading steps (3 corpus DLLs subclass it to join the load screen). The stand-in never runs a load screen: a step is ready [H].</summary>
public class LoadingSystem : MonoBehaviour
{
    public virtual bool IsReady() => true;

    public virtual float ProgressFraction() => 1f;

    public virtual string ProgressTitle() => "";

    public virtual float LoadWeight() => 1f;

    public virtual void StartLoad()
    {
    }
}

/// <summary>The flight scene's driver (3 corpus DLLs): pause and revert state. No revert is offered through the stand-in [H].</summary>
public partial class FlightDriver : MonoBehaviour
{
    public static bool Pause { get; set; }

    public static bool CanRevert => false;

    public static bool CanRevertToPostInit => false;

    public static bool CanRevertToPrelaunch => false;

    public static void RevertToLaunch()
    {
    }

    public static void SetPause(bool pause, bool displayMessage = true) => Pause = pause;
}

namespace Expansions
{
    /// <summary>Plan 1626: the paid expansions' loader (2 corpus DLLs ask whether one is installed): none is, here [H: our layer loads no expansion code].</summary>
    public static class ExpansionsLoader
    {
        public static bool IsExpansionInstalled(string name) => false;

        public static bool IsAnyExpansionInstalled() => false;
    }
}

namespace FinePrint.Utilities
{
    /// <summary>Plan 1626: the flight bands contracts name (SCANsat). Values [H].</summary>
    public enum FlightBand
    {
        NONE = 0,
        GROUND = 1,
        LOW = 2,
        HIGH = 3,
    }
}

/// <summary>Plan 1626: a thing the map view can focus (SCANsat reads the map camera's target): a body, a vessel or a node.</summary>
public partial class MapObject : MonoBehaviour
{
    /// <summary>What it is (values in the modder reference's order [P]).</summary>
    public enum ObjectType
    {
        Null = 0,
        Generic = 1,
        CelestialBody = 2,
        Vessel = 3,
        ManeuverNode = 4,
        Periapsis = 5,
        Apoapsis = 6,
        AscendingNode = 7,
        DescendingNode = 8,
        ApproachIntersect = 9,
        CelestialBodyAtUT = 10,
        PatchTransition = 11,
        Site = 12,
    }

    public ObjectType type;
    public CelestialBody celestialBody;
    public Vessel vessel;
    public ManeuverNode maneuverNode;

    /// <summary>Plan 1857: the map marker of this object (Kopernicus's orbit icon patch sets its icon; none is drawn here).</summary>
    public KSP.UI.Screens.Mapview.MapNode uiNode = new GameObject("MapNode").AddComponent<KSP.UI.Screens.Mapview.MapNode>();
}

/// <summary>A vessel's orbit prediction and manoeuvre nodes (3 corpus DLLs); nodes a mod adds are kept, not flown [H].</summary>
public partial class PatchedConicSolver : MonoBehaviour
{
    public List<ManeuverNode> maneuverNodes = new List<ManeuverNode>();

    public List<Orbit> flightPlan = new List<Orbit>();

    public int maxTotalPatches = 20;

    public ManeuverNode AddManeuverNode(double UT)
    {
        // Plan 1683: the node knows its solver and its orbit (the vessel's), so removing and the burn vector work.
        var node = new ManeuverNode { UT = UT, solver = this, patch = GetComponent<Vessel>()?.orbit };
        maneuverNodes.Add(node);
        return node;
    }

    public void RemoveManeuverNode(ManeuverNode node) => maneuverNodes.Remove(node);

    public void UpdateFlightPlan()
    {
    }
}
