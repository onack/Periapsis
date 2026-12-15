// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1610 (ADR-020): the game's world objects a compiled mod reads (part, vessel, body, flight globals). They hold what the host mirrors
// from our sim each tick; they own no behaviour of their own beyond lookups. Field-versus-property shapes are the mod's references
// (modsigs on DMagic.dll): e.g. Vessel.situation, Vessel.landedAt and CelestialBody.bodyName are fields, Vessel.mainBody and
// CelestialBody.displayName are properties.

/// <summary>A part definition as the editor lists it.</summary>
public partial class AvailablePart
{
    /// <summary>A shallow copy of the entry (a part that needs a field of its own, such as a person's title on the shared kerbal entry).</summary>
    public AvailablePart PeriapsisCopy() => (AvailablePart)MemberwiseClone();

    public string name = "";
    public string title = "";
    public string description = "";
    public string manufacturer = "";
    public float cost;
    public string TechRequired = "";
    public Part partPrefab;
    public ConfigNode partConfig;

    // Plan 1626: what 1 to 2 corpus DLLs read of a part definition next (PartLoader fills them from the PART node).
    public string partUrl = "";
    public PartCategories category = PartCategories.none;
    public float partSize = 1f;

    /// <summary>
    /// Plan 1995: the part's search tags, the PART node's <c>tags</c> value (lower case). A mod's filter matches a part by testing its tag inside this
    /// string (CommunityCategoryKit's <c>PartsFilter.CheckPart</c> reads it on every part of the list [P: the lower case is inferred from that mod
    /// lower-casing its own tag before the test]). Filled by <c>PartLoader</c> from the database's patched PART nodes.
    /// </summary>
    public string tags = "";
    public int entryCost { get; set; }

    /// <summary>Plan 2365 (D): sets the entry cost (RealFuels' <c>EntryCostDatabase.UpdateEntryCost</c> calls it by name).</summary>
    public void SetEntryCost(int cost) => entryCost = cost;
    public List<ModuleInfo> moduleInfos = new List<ModuleInfo>();
    public List<ResourceInfo> resourceInfos = new List<ResourceInfo>();

    /// <summary>A module's editor summary (its name; the info text is empty here [H]).</summary>
    public class ModuleInfo
    {
        public string moduleName = "";
        public string moduleDisplayName = "";
        public string info = "";
        public string primaryInfo = "";
    }

    /// <summary>A resource's editor summary (its name).</summary>
    public class ResourceInfo
    {
        public string resourceName = "";
        public string displayName = "";
        public string info = "";
    }
}

/// <summary>
/// The states a part goes through. Plan 1686: IDLE 0, ACTIVE 1, DEACTIVATED 2 <c>[C: the autopilot mod's compiled comparisons, its staging controller's
/// IL: "State == 1" where its source says ACTIVE, "== 2" for DEACTIVATED]</c>; the rest <c>[H]</c>. ACTIVE was 2, so every staged engine read as
/// deactivated and the autopilot's autostage dropped every stage in turn.
/// </summary>
public enum PartStates
{
    IDLE = 0,
    ACTIVE = 1,
    DEACTIVATED = 2,
    DEAD = 3,
    CARGO = 4,
    PRELAUNCH = 5,
}

/// <summary>A part: its modules, its model and its vessel.</summary>
public partial class Part : MonoBehaviour, Periapsis.ModHost.Native.Engine.IPeriapsisFrameGate
{
    private readonly PartModuleList _modules;

    /// <summary>Plan 1652: the module list as a field (the community fixes' fast module search reads it, modsigs); the same object as <see cref="Modules"/>.</summary>
    public PartModuleList modules;

    public Part()
    {
        _modules = new PartModuleList();
        modules = _modules;
    }

    /// <summary>Plan 1628: the drag model a part uses (values [H]; ModuleManager reads the field).</summary>
    public enum DragModel
    {
        DEFAULT = 0,
        CONIC = 1,
        CYLINDRICAL = 2,
        SPHERICAL = 3,
        CUBE = 4,
        NONE = 5,
    }

    public DragModel dragModel = DragModel.CUBE;

    /// <summary>
    /// Plan 1628: the part's open part window (SCANsat, SystemHeat). The host draws its own part window, so none [H]. Plan 1883: a flight part that carries
    /// a SystemHeat module gets a window stand-in (<c>NativeWorld.ShowHeatPartWindows</c>): the mod's <c>Update</c> writes its readout strings only
    /// while <c>IsPAWVisible()</c>, so with no window every readout stayed "-" in the head.
    /// </summary>
    public UIPartActionWindow PartActionWindow { get; set; }

    public AvailablePart partInfo = new AvailablePart();
    public Vessel vessel;
    public Part parent;
    public List<Part> children = new List<Part>();
    public uint flightID;

    /// <summary>Plan 1622: whether the part is part of a craft (the root, or a part with a parent; a loose editor part is not) [P].</summary>
    public bool isAttached => parent != null || vessel != null && vessel.parts.Count > 0 && vessel.parts[0] == this;

    /// <summary>Plan 1865 (KIS's pointer asks it while it looks at the part under the cursor): whether <paramref name="p"/> is a child of this part at any
    /// depth, read from the children lists (the host keeps them as the craft is built) [P].</summary>
    public bool hasIndirectChild(Part p)
    {
        foreach (var child in children)
        {
            if (child == p || child != null && child.hasIndirectChild(p))
                return true;
        }
        return false;
    }

    public uint persistentId;
    public uint craftID;
    public string partName = "";
    public float rescaleFactor = 1.25f;
    public bool packed;
    public bool WaterContact;
    public double depth;
    public double dynamicPressurekPa;
    public double submergedDynamicPressurekPa;
    public double submergedPortion;
    public double temperature;
    public double thermalConvectionFlux;
    public double thermalRadiationFlux;
    public float dragVectorMag;
    public double maxTemp = 1200;
    public double skinTemperature;
    public float mass;
    public string stagingIcon = "";
    public int inverseStage;
    public List<ProtoCrewMember> protoModuleCrew = new List<ProtoCrewMember>();
    public ProtoPartSnapshot protoPartSnapshot;
    // Plan 2365 (B): every part has its stage icon (its SetIconColor is a stored value only: the head draws its own staging stack). Null here made
    // ModuleEnginesRF.Update throw on every frame with ullage simulated.
    public KSP.UI.Screens.ProtoStageIcon stackIcon = new KSP.UI.Screens.ProtoStageIcon();

    public PartModuleList Modules => _modules;

    public PartStates State { get; set; } = PartStates.IDLE;

    public bool ShieldedFromAirstream { get; set; }

    public Rigidbody Rigidbody => GetComponent<Rigidbody>();

    public DragCubeList DragCubes { get; } = new DragCubeList();

    // ---- Plan 1612: resources and the rest of what NearFutureElectrical.dll's capacitor reaches (modsigs) ----

    /// <summary>The resources the part holds (mirrored from our sim each step).</summary>
    public PartResourceList Resources { get; } = new PartResourceList();

    /// <summary>Heat (kW) added by modules this step (kept for the host; our thermal model does not read it yet).</summary>
    public double ThermalFluxKw { get; set; }

    private readonly Dictionary<string, FXGroup> _fx = new Dictionary<string, FXGroup>();

    /// <summary>Takes <paramref name="demand"/> of a resource (negative puts it in); returns what moved.</summary>
    public double RequestResource(string resourceName, double demand) => RequestResource(resourceName, demand, ResourceFlowMode.ALL_VESSEL);

    /// <summary>
    /// The flow mode goes to the host (plan 1759): a resource the part holds moves in the part first, the rest in the vessel's pool; a NO_FLOW request
    /// stays in the part <c>[H]</c> (the modes between are not told apart).
    /// </summary>
    public double RequestResource(string resourceName, double demand, ResourceFlowMode flowMode) =>
        Periapsis.ModHost.Native.Game.GameHooks.RequestPartResource?.Invoke(this, resourceName, demand, flowMode) ?? demand;

    public float RequestResource(string resourceName, float demand) => (float)RequestResource(resourceName, (double)demand);

    // Plan 1626: the same by definition id (2 corpus DLLs).
    public double RequestResource(int resourceID, double demand) =>
        PartResourceLibrary.Instance.ById(resourceID) is { } d ? RequestResource(d.name, demand) : 0.0;

    public double RequestResource(int resourceID, double demand, ResourceFlowMode flowMode) => RequestResource(resourceID, demand);

    public float RequestResource(int resourceID, float demand) => (float)RequestResource(resourceID, (double)demand);

    /// <summary>The amount and capacity of a resource (by definition id) across the vessel.</summary>
    public void GetConnectedResourceTotals(int id, out double amount, out double maxAmount, bool pulling = true)
    {
        amount = 0;
        maxAmount = 0;
        var name = PartResourceLibrary.Instance.ById(id)?.name;
        if (name == null)
            return;
        if (Periapsis.ModHost.Native.Game.GameHooks.VesselResourceTotals is { } totals)
            (amount, maxAmount) = totals(this, name);
    }

    public void AddThermalFlux(double kilowatts) => ThermalFluxKw += kilowatts;

    /// <summary>Makes the part active, so its modules' <c>OnUpdate</c>/<c>OnFixedUpdate</c> run (a mod calls it when it wants them without staging).</summary>
    public void force_activate() => State = PartStates.ACTIVE;

    // Plan 1612: an active part calls its enabled modules' OnFixedUpdate and OnUpdate each tick and frame (the archived reference: "called ... when
    // the part is active", which is why a module calls force_activate) [P]. An exception in one module is logged as the engine logs a script's.
    private void FixedUpdate() => ForModules(m => m.OnFixedUpdate(), "OnFixedUpdate");

    private void Update() => ForModules(m => m.OnUpdate(), "OnUpdate");

    // Plan 2092: both messages return at once for a part that is not active (ForModules' first test), so the tick does not send them then. The part
    // catalogue's prefab parts are live behaviours that never become active: 1,521 of the 1,820 FixedUpdate and Update candidates with every mod on.
    Type Periapsis.ModHost.Native.Engine.IPeriapsisFrameGate.PeriapsisFrameGateType => typeof(Part);

    bool Periapsis.ModHost.Native.Engine.IPeriapsisFrameGate.PeriapsisFrameIdle => State != PartStates.ACTIVE;

    private void ForModules(Action<PartModule> call, string site)
    {
        if (State != PartStates.ACTIVE)
            return;
        // Plan 1968: one culture pass for the modules (a guard per module would change the culture twice each outside a tick).
        using var culture = Periapsis.ModHost.Native.Engine.EngineRuntime.EnterModCulturePass();
        foreach (var m in _modules)
        {
            if (m == null || !m.enabled)
                continue;
            var module = m;
            // Plan 1945 (PERIAPSIS_MJ_DIAG=1): a MechJeb module's state before its call, logged when a part, vessel or body is null.
            // Plan 2002 (PERIAPSIS_MJ_DIAG=1): a module called by a part other than its own is logged once (the probe changes nothing).
            if (Periapsis.ModHost.Native.Engine.MechJebStateProbe.On)
                Periapsis.ModHost.Native.Engine.MechJebStateProbe.NoteForeign(this, module, site);
            Periapsis.ModHost.Native.Engine.MechJebStateProbe.Before(module, site);
            // Plan 1954 (PERIAPSIS_PART_LAPS=1, the frame profiler on): the call of each module is a scope keyed by its type, so the time and the
            // allocation of the part-module messages name the module. The scope nests inside the message's own scope (not added to it).
            var runtime = Periapsis.ModHost.Native.Engine.EngineRuntime.Current;
            var scopeKey = ModuleScopesOn && Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisScopeSink is not null ? ModuleScopeKey(module, site) : null;
            var scopeStart = scopeKey is null ? 0L : Periapsis.ModHost.Native.Engine.EngineRuntime.ScopeStart();
            // Plan 1952: the call and its module travel in fields, and one delegate made once runs them, not a closure per module per tick (a
            // nested ForModules reads its own pair before the outer call starts, so the fields are safe to reuse).
            _pendingCall = call;
            _pendingModule = module;
            _invokePending ??= InvokePending;
            runtime.Guard(_invokePending);
            _pendingModule = null;
            if (scopeKey is not null)
                runtime.ScopeEnd(scopeKey, scopeStart);
        }
    }

    // Plan 1954: the per-module scope keys, built once per module type and message (a dictionary read per call, no string).
    private static readonly bool ModuleScopesOn = Environment.GetEnvironmentVariable("PERIAPSIS_PART_LAPS") == "1";
    private static readonly Dictionary<Type, string> FixedUpdateScopeKeys = new Dictionary<Type, string>();
    private static readonly Dictionary<Type, string> UpdateScopeKeys = new Dictionary<Type, string>();

    private static string ModuleScopeKey(PartModule module, string site)
    {
        var keys = site == "OnFixedUpdate" ? FixedUpdateScopeKeys : UpdateScopeKeys;
        var type = module.GetType();
        if (!keys.TryGetValue(type, out var key))
            keys[type] = key = "module " + type.Assembly.GetName().Name + " " + type.FullName + " " + site;
        return key;
    }

    private Action<PartModule> _pendingCall;
    private PartModule _pendingModule;
    private Action _invokePending;

    private void InvokePending()
    {
        var call = _pendingCall;
        var module = _pendingModule;
        call(module);
    }

    public void ResetCollisions()
    {
    }

    public FXGroup findFxGroup(string groupID)
    {
        if (!_fx.TryGetValue(groupID, out var g))
            _fx[groupID] = g = new FXGroup(groupID);
        return g;
    }

    /// <summary>Adds a module of <paramref name="type"/> to this part (the host's way in): the module wakes at once.</summary>
    public PartModule AddModule(Type type, string moduleName)
    {
        var m = (PartModule)gameObject.AddComponentWithPart(type, this, moduleName);
        _modules.AddOnce(m); // Plan 1821: the module lists itself when it wakes, before its OnAwake; the host's add finds it listed
        return m;
    }

    public T FindModuleImplementing<T>() where T : class
    {
        foreach (var m in _modules)
            if (m is T t)
                return t;
        return null;
    }

    public List<T> FindModulesImplementing<T>() where T : class
    {
        var list = new List<T>();
        foreach (var m in _modules)
            if (m is T t)
                list.Add(t);
        return list;
    }

    /// <summary>The part's model root (the child named "model", as the original's part prefab has it <c>[H]</c>).</summary>
    public Transform ModelRoot => transform.Find("model") ?? transform;

    /// <summary>Every animation player under the model that has a clip named <paramref name="clipName"/>.</summary>
    public Animation[] FindModelAnimators(string clipName)
    {
        var list = new List<Animation>();
        foreach (var a in ModelRoot.gameObject.GetComponentsInChildren<Animation>())
            if (a[clipName] != null)
                list.Add(a);
        return list.ToArray();
    }

    public Animation[] FindModelAnimators() => ModelRoot.gameObject.GetComponentsInChildren<Animation>();

    /// <summary>
    /// The first object named <paramref name="childName"/> in the part's model, the model root itself first. Plan 2337: plan 2333 put objects below the
    /// root first, and KAS broke: its parts (TJ1 from a mesh key, the winch from MODEL blocks) have a mesh object named "model" below the root, KAS asks
    /// for "model" meaning the root, and its pipe and cable lookups from the mesh object threw (20 of 48 KAS tests). KAS working in the original on both
    /// layouts is the evidence that the root answers first [P]. The fairing side's mesh lookup goes through <see cref="FindModelComponent{T}(string)"/>.
    /// </summary>
    public Transform FindModelTransform(string childName) => FindDeep(ModelRoot, childName);

    /// <summary>
    /// Plan 2119 (slice 7): the first part below this one (its children, and theirs when <paramref name="recursive"/>) whose part name is
    /// <paramref name="partName"/>; KIS's equip asks it before it makes a part to hold in the hand. Null when none.
    /// </summary>
    public Part FindChildPart(string partName, bool recursive)
    {
        foreach (var child in children)
        {
            if (child == null)
                continue;
            if (string.Equals(child.partInfo?.name, partName, StringComparison.Ordinal) || string.Equals(child.name, partName, StringComparison.Ordinal))
                return child;
            if (recursive && child.FindChildPart(partName, true) is { } deeper)
                return deeper;
        }
        return null;
    }

    public Part FindChildPart(string partName) => FindChildPart(partName, false);

    /// <summary>The first object named <paramref name="name"/> under <paramref name="parent"/> (itself included). The spelling is the original's; a mod's
    /// rebuild coroutines call it on the class (plan 1818: FAR's geometry modules threw MissingMethodException without it).</summary>
    public static Transform FindHeirarchyTransform(Transform parent, string name) => parent == null ? null : FindDeep(parent, name);

    public Transform[] FindModelTransforms(string childName)
    {
        var list = new List<Transform>();
        Collect(ModelRoot, childName, list);
        return list.ToArray();
    }

    public T FindModelComponent<T>() where T : Component => ModelRoot.gameObject.GetComponentInChildren<T>();

    /// <summary>
    /// The component <typeparamref name="T"/> of the first object named <paramref name="childName"/> in the part's model that has one, the root first.
    /// Plan 2337: Procedural Fairings' side asks for its mesh this way under the name "model", which the empty model root also has; plan 2333 had found
    /// that mesh by putting objects below the root first in <see cref="FindModelTransform"/> [H: that the mod asks through this member; its tests
    /// need a corpus holding the mod].
    /// </summary>
    public T FindModelComponent<T>(string childName) where T : Component => FindNamedWith<T>(ModelRoot, childName);

    private static T FindNamedWith<T>(Transform t, string n) where T : Component
    {
        if (t.name == n && t.GetComponent<T>() is { } c && c != null)
            return c;
        for (var i = 0; i < t.childCount; i++)
            if (FindNamedWith<T>(t.GetChild(i), n) is { } hit && hit != null)
                return hit;
        return null;
    }

    /// <summary>Plan 1630: a list on a part (Near Future Electrical, ReStock: modsigs `List`1&lt;!!0&gt;`); the internal model and prop keep the
    /// array form RasterPropMonitor references. No corpus DLL references the array form on a part.</summary>
    public List<T> FindModelComponents<T>() where T : Component => new List<T>(ModelRoot.gameObject.GetComponentsInChildren<T>());

    private static Transform FindDeep(Transform t, string n)
    {
        if (t.name == n)
            return t;
        for (var i = 0; i < t.childCount; i++)
            if (FindDeep(t.GetChild(i), n) is { } hit)
                return hit;
        return null;
    }

    private static void Collect(Transform t, string n, List<Transform> list)
    {
        if (t.name == n)
            list.Add(t);
        for (var i = 0; i < t.childCount; i++)
            Collect(t.GetChild(i), n, list);
    }

    public static Part FromGO(GameObject go) => go == null ? null : go.GetComponentInParent<Part>();

    // Plan 1625: what 3 to 4 corpus DLLs read of a part (load census).
    public List<Part> symmetryCounterparts = new List<Part>();
    public double skinMaxTemp = 1200;
    /// <summary>Plan 1626: a field, as 3 corpus DLLs bind it (was a property); the part's own transform, set when the part wakes.</summary>
    public Transform partTransform;

    // Plan 1626: what the census lists next of a part (the host does not mirror them yet [H]).
    public double atmDensity;
    public VesselType vesselType = VesselType.Ship;

    private void Awake() => partTransform = transform;

    /// <summary>The mass of the part's resources, tonnes (amount times the definition's density).</summary>
    public float GetResourceMass()
    {
        double sum = 0;
        foreach (var r in Resources)
            sum += r.amount * (PartResourceLibrary.Instance.GetDefinition(r.resourceName)?.density ?? 0f);
        return (float)sum;
    }

    /// <summary>
    /// Plays an effect group at a power. Plan 1631: every effect behaviour of the group (built from the part's EFFECTS node by
    /// <see cref="PeriapsisLoadEffects"/>) gets <c>OnEvent(power, transformIndex)</c>; nothing of the stock kinds (sound, stock particles) is played.
    /// </summary>
    public void Effect(string effectName, float effectPower, int transformIndex = -1)
    {
        // Plan 1638: effects play in a flight only [P: no plume or smoke shows in the editor]. In the editor, SmokeScreen's emitters were made by an
        // engine's first event and then updated by its every-scene manager against settings its flight-only addon makes: 3,828 null references.
        if (!HighLogic.LoadedSceneIsFlight)
            return;
        PeriapsisBuildPendingEffects();
        if (effectName is null || !_effects.TryGetValue(effectName, out var list))
            return;
        PeriapsisEffectEvents++;
        foreach (var e in list)
            e.OnEvent(effectPower, transformIndex);
    }

    private readonly Dictionary<string, List<EffectBehaviour>> _effects = new Dictionary<string, List<EffectBehaviour>>(StringComparer.Ordinal);

    /// <summary>Plan 1631 (not a loader literal): the part's effect behaviours by group name.</summary>
    public IReadOnlyDictionary<string, List<EffectBehaviour>> PeriapsisEffects
    {
        get
        {
            PeriapsisBuildPendingEffects();
            return _effects;
        }
    }

    private ConfigNode _pendingEffects;
    private Func<string, Type> _pendingResolve;

    /// <summary>
    /// Plan 1631 (not a loader literal): keeps the EFFECTS node to build on the first effect event (or the first look at the list), not at once: an effect
    /// registers its emitters with a scene addon (SmokeScreen's emitter manager), which must exist by then (measured: built with the part, before the flight
    /// scene's addons woke, the emitter was registered nowhere and emitted nothing).
    /// </summary>
    public void PeriapsisDeferEffects(ConfigNode effects, Func<string, Type> resolve)
    {
        _pendingEffects = effects;
        _pendingResolve = resolve;
    }

    private void PeriapsisBuildPendingEffects()
    {
        if (_pendingEffects is null)
            return;
        var (node, resolve) = (_pendingEffects, _pendingResolve);
        _pendingEffects = null;
        _pendingResolve = null;
        PeriapsisLoadEffects(node, resolve);
    }

    /// <summary>Plan 1631 (not a loader literal): how many effect events reached a group with behaviours.</summary>
    public int PeriapsisEffectEvents;

    /// <summary>
    /// Plan 1631 (not a loader literal): builds the effect behaviours of the part's EFFECTS node. Each group's child node whose name an
    /// <see cref="EffectDefinition"/> class of a loaded mod names becomes that class on its own object under the part (effect name = the group,
    /// instance name = the node's <c>name</c>), loaded from its node, then initialised [P: the original builds an effect from its node by that
    /// attribute; the order load, then initialise, is [H]]. Other kinds (AUDIO, the stock particle kinds) are skipped. Returns the number built.
    /// </summary>
    public int PeriapsisLoadEffects(ConfigNode effects, Func<string, Type> resolve)
    {
        if (effects is null || resolve is null)
            return 0;
        var made = 0;
        foreach (var group in effects.GetNodes())
            foreach (var n in group.GetNodes())
            {
                var type = resolve(n.name);
                if (type is null || !typeof(EffectBehaviour).IsAssignableFrom(type))
                    continue;
                var go = new GameObject(group.name + ":" + n.name);
                go.transform.SetParent(transform);
                var e = (EffectBehaviour)go.AddComponent(type);
                e.effectName = group.name;
                e.instanceName = n.GetValue("name") ?? "";
                e.hostPart = this;
                try
                {
                    e.OnLoad(n);
                    e.OnInitialize();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex); // one effect's failure leaves the others (and the event list) in place, as the engine logs and goes on
                }
                if (!_effects.TryGetValue(group.name, out var list))
                    _effects[group.name] = list = new List<EffectBehaviour>();
                list.Add(e);
                made++;
            }
        return made;
    }
}

internal static class PartModuleAdding
{
    /// <summary>Adds a module whose part is known before it wakes (a module's OnAwake may read <c>part</c>).</summary>
    public static Component AddComponentWithPart(this GameObject go, Type type, Part part, string moduleName)
    {
        PendingPart = part;
        PendingName = moduleName;
        try
        {
            return go.AddComponent(type);
        }
        finally
        {
            PendingPart = null;
            PendingName = null;
        }
    }

    [ThreadStatic] internal static Part PendingPart;
    [ThreadStatic] internal static string PendingName;
}

/// <summary>Drag data of a part (empty: our aero reads its own).</summary>
public partial class DragCubeList
{
    /// <summary>Plan 1627: the part's cubes (B9PartSwitch, ModuleManager). Mods may add and weight them; our aero reads its own cubes, not these [H].</summary>
    public List<DragCube> Cubes { get; } = new List<DragCube>();

    /// <summary>No cubes (plan 1642: settable, the flight engineer's simulator sets it) [H: a set value wins over the count].</summary>
    public bool None
    {
        get => _none ?? Cubes.Count == 0;
        set => _none = value;
    }

    private bool? _none;

    public bool Procedural { get; set; }

    /// <summary>Plan 1627: the drag numbers mods read (Near Future Electrical, RasterPropMonitor). Zero [H]: our aero's numbers are not mirrored here.</summary>
    public float Area { get; set; }

    public float AreaDrag { get; set; }

    public float DragCoeff { get; set; }

    public float ExposedArea { get; set; }

    public Vector3 LiftForce { get; set; }

    public void ClearCubes() => Cubes.Clear();

    public void SetCubeWeight(string name, float weight)
    {
        foreach (var c in Cubes)
            if (c.Name == name)
                c.Weight = weight;
    }

    public void ForceUpdate(bool weights, bool occlusion, bool resetProcTo0 = false)
    {
    }
}

/// <summary>Plan 1627: one drag cube: its name and weight.</summary>
public partial class DragCube
{
    public DragCube()
    {
    }

    public DragCube(string name) => Name = name ?? "";

    /// <summary>The engine's field (ROUtils' drag cube tool reads it), with <see cref="Name"/> over it.</summary>
    public string name = "";

    public string Name { get => name; set => name = value ?? ""; }

    public float Weight { get; set; } = 1f;
}

/// <summary>Plan 1627: renders and loads parts' drag cubes in the original. Here a part's cubes come from our aero, so these do nothing [H].</summary>
public partial class DragCubeSystem : MonoBehaviour
{
    private static DragCubeSystem _instance;

    public static DragCubeSystem Instance => _instance ??= new DragCubeSystem();

    public void LoadDragCubes(Part part)
    {
    }

    public System.Collections.IEnumerator SetupDragCubeCoroutine(Part part, ConfigNode dragConfig)
    {
        yield break;
    }

    /// <summary>A cube rendered from the part's current shape (a procedural part's drag after a reshape); an empty cube, our aero computes its own [H].</summary>
    public DragCube RenderProceduralDragCube(Part p) => new DragCube("");
}

/// <summary>A crew member aboard a part.</summary>
public partial class ProtoCrewMember
{
    /// <summary>
    /// Plan 1627: some DLLs read the name as a field, others call its getter (census: 2 DLLs name <c>get_name</c>). The field stays, and a plain method
    /// with the getter's name answers the call: a call binds by method name and signature, so both kinds of reference resolve (no property is declared).
    /// </summary>
    public string name = "";
    public int experienceLevel;
    public string trait = "";

    /// <summary>Plan 1627: crew, tourist and the rest (values in the modder reference's order [P]).</summary>
    public enum KerbalType
    {
        Crew = 0,
        Applicant = 1,
        Unowned = 2,
        Tourist = 3,
    }

    public KerbalType type = KerbalType.Crew;

    public string get_name() => name;

    public KerbalType get_type() => type;

    /// <summary>Plan 1625: the crew member's trait object (a field, as 4 corpus DLLs reference it; the host leaves it empty [H]).</summary>
    public Experience.ExperienceTrait experienceTrait = new Experience.ExperienceTrait();

    public bool HasEffect<T>() where T : class => false;
}

/// <summary>A part's saved form.</summary>
public partial class ProtoPartSnapshot
{
    public string partName = "";
    public uint flightID;
    public ProtoVessel pVesselRef;
    public List<ProtoPartModuleSnapshot> modules = new List<ProtoPartModuleSnapshot>(); // plan 1611: a field (modsigs)

    /// <summary>Plan 1625: the part's resources as saved (Dynamic Battery Storage reads them; the host fills them with the part's own tanks).</summary>
    public List<ProtoPartResourceSnapshot> resources = new List<ProtoPartResourceSnapshot>();

    /// <summary>Plan 1625: the part's definition (the host sets it).</summary>
    public AvailablePart partInfo;
}

/// <summary>Plan 1625: one resource of a part's saved form (Dynamic Battery Storage: name, amount, capacity).</summary>
public partial class ProtoPartResourceSnapshot
{
    public string resourceName = "";
    public double amount;
    public double maxAmount;
    public bool flowState = true;

    public ProtoPartResourceSnapshot() { }

    /// <summary>Plan 2185: the saved form of a RESOURCE node (KIS's item resources read a part's config through it: <c>PartNodeUtils.GetResources</c>).</summary>
    public ProtoPartResourceSnapshot(ConfigNode node)
    {
        resourceName = node.GetValue("name") ?? "";
        node.TryGetValue("amount", ref amount);
        node.TryGetValue("maxAmount", ref maxAmount);
        node.TryGetValue("flowState", ref flowState);
    }

    /// <summary>Plan 1901: the resource's definition (KIS's item resource mass reads it); looked up by name in the part resource library.</summary>
    public PartResourceDefinition definition => PartResourceLibrary.Instance.GetDefinition(resourceName);
}

/// <summary>Plan 1625: what kind of craft a vessel is (4 corpus DLLs; values in the modder API reference's order [P]).</summary>
public enum VesselType
{
    Debris = 0,
    SpaceObject = 1,
    Unknown = 2,
    Probe = 3,
    Relay = 4,
    Rover = 5,
    Lander = 6,
    Ship = 7,
    Plane = 8,
    Station = 9,
    Base = 10,
    EVA = 11,
    Flag = 12,
    DeployedScienceController = 13,
    DeployedSciencePart = 14,
    DroppedPart = 15,
    DeployedGroundPart = 16,
}

/// <summary>
/// Plan 1611: time warp as a mod reads it. Plan 1612: the rate is the sim's, mirrored each step; the layer is still ticked once per sim step.
/// Plan 1615: an object (<see cref="fetch"/>) with the rate table and the index of the rate in use, as Near Future Electrical reads them.
/// </summary>
public partial class TimeWarp : MonoBehaviour
{
    /// <summary>The rails rates [P] (the archived reference's default table: 1, 5, 10, 50, 100, 1000, 10000, 100000).</summary>
    public float[] warpRates = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };

    /// <summary>The index of the highest table rate at or below the sim's rate now (refreshed by <see cref="PeriapsisRefresh"/> each step).</summary>
    public int current_rate_index;

    /// <summary>The one instance. A static field, not a property: NearFutureElectrical.dll references the field (modsigs).</summary>
    public static TimeWarp fetch = new TimeWarp();

    /// <summary>Plan 1615 (host side): sets <see cref="current_rate_index"/> from the sim's rate; the provider calls it every step.</summary>
    public static void PeriapsisRefresh()
    {
        fetch ??= new TimeWarp();
        var rate = CurrentRate;
        var index = 0;
        for (var i = 0; i < fetch.warpRates.Length; i++)
            if (fetch.warpRates[i] <= rate + 1e-3f)
                index = i;
        fetch.current_rate_index = index;
    }

    public static float CurrentRate => (float)Periapsis.ModHost.Native.Game.GameHooks.WarpRate;

    /// <summary>Plan 1627: the rate index (SCANsat, RasterPropMonitor).</summary>
    public static int CurrentRateIndex => fetch?.current_rate_index ?? 0;

    /// <summary>Plan 1625: the warp kinds (values [P]).</summary>
    public enum Modes
    {
        HIGH = 0,
        LOW = 1,
    }

    /// <summary>Plan 1625: rails warp, unless the rate is 1 and the sim's physics warp is in use [H: the host does not tell the kinds apart; HIGH].</summary>
    public static Modes WarpMode => Modes.HIGH;

    public static float deltaTime => Time.deltaTime;

    public static float fixedDeltaTime => Time.fixedDeltaTime;
}

/// <summary>Plan 1615: a vessel's controls (what Near Future Electrical reads: the main throttle).</summary>
public partial class FlightCtrlState
{
    public float mainThrottle;
    public float pitch;
    public float yaw;
    public float roll;

    // Plan 1626: trims, translation and wheel controls (2 corpus DLLs; the host leaves them 0 [H]).
    public float pitchTrim;
    public float yawTrim;
    public float rollTrim;
    public float wheelSteer;
    public float wheelThrottle;
    public float wheelSteerTrim;
    public float wheelThrottleTrim;
    public float X;
    public float Y;
    public float Z;
}

/// <summary>A vessel's saved form.</summary>
public partial class ProtoVessel
{
    public string vesselName = "";
    public List<ProtoPartSnapshot> protoPartSnapshots = new List<ProtoPartSnapshot>();

    /// <summary>Plan 1629: the saved orbit (null until the host gives one [H]).</summary>
    public OrbitSnapshot orbitSnapShot;

    // Plan 1625: what DMagic, SCANsat and Contract Configurator read of a saved vessel (the host keeps them with the stand-in vessel's).
    public Vessel vesselRef;
    public Vessel.Situations situation;
    public VesselType vesselType = VesselType.Ship;
    public double altitude;
    public double latitude;
    public double longitude;
}

/// <summary>Something that can be targeted.</summary>
public interface ITargetable
{
    /// <summary>Plan 1625: the target's transform (4 corpus DLLs).</summary>
    Transform GetTransform();

    /// <summary>Plan 1629: the target's orbit, name, display name, forward direction and vessel (2 corpus DLLs each).</summary>
    Orbit GetOrbit();

    string GetName();

    string GetDisplayName();

    Vector3 GetFwdVector();

    Vessel GetVessel();

    /// <summary>Plan 1642 (the autopilot and flight-engineer mods): the target's orbital velocity [H: from its orbit, zero without one].</summary>
    Vector3 GetObtVelocity() => GetOrbit() is { } o && o.referenceBody != null ? (Vector3)o.GetRelativeVel() : Vector3.zero;

    /// <summary>Plan 1642: what can be targeted [H: the direction and velocity of the target].</summary>
    VesselTargetModes GetTargetingMode() => VesselTargetModes.DirectionAndVelocity;
}

/// <summary>
/// Plan 1612: an orbit, as DMagic.dll reads it (modsigs: the fields below and <c>getPositionAtUT</c>). Angles in degrees, as a save writes them; the host
/// fills a body's from our ephemeris. <c>getPositionAtUT</c> solves Kepler's equation; the frame is our sim's inertial frame with its second and third
/// axes swapped (the stand-in world is Y-up) <c>[H]</c>, and the same mapping places the bodies, so positions agree with each other.
/// </summary>
public partial class Orbit
{
    /// <summary>Plan 1857: Kopernicus's orbit patch calls it once an orbit is set; the stand-in keeps the values as they are.</summary>
    public void Init()
    {
    }

    public double LAN;
    public double argumentOfPeriapsis;
    public double eccentricity;
    public double epoch;
    public double inclination;
    public double meanAnomalyAtEpoch;
    public double period;
    public double semiMajorAxis;
    public CelestialBody referenceBody;

    public Orbit()
    {
    }

    /// <summary>Plan 1626: how a patch ends (values in the modder reference's order [P]).</summary>
    public enum PatchTransitionType
    {
        INITIAL = 0,
        FINAL = 1,
        ENCOUNTER = 2,
        ESCAPE = 3,
        MANEUVER = 4,
        IMPACT = 5,
    }

    // Plan 1626: patch fields 3 corpus DLLs read. One patch only here: it never ends [H].
    public double StartUT;
    public double EndUT = double.PositiveInfinity;
    public PatchTransitionType patchStartTransition = PatchTransitionType.INITIAL;
    public PatchTransitionType patchEndTransition = PatchTransitionType.FINAL;
    public Orbit nextPatch;
    public Orbit previousPatch;
    public bool activePatch = true;

    /// <summary>Plan 1626: the mean anomaly now (radians), from the epoch's and the clock (a field the host would refresh; computed when read through <see cref="PeriapsisRefresh"/>) [H].</summary>
    public double meanAnomaly;

    /// <summary>Plan 1626 (not a loader literal): refreshes <see cref="meanAnomaly"/> for the clock.</summary>
    public void PeriapsisRefresh(double ut)
    {
        if (semiMajorAxis > 0 && referenceBody != null && referenceBody.gravParameter > 0)
            meanAnomaly = meanAnomalyAtEpoch + Math.Sqrt(referenceBody.gravParameter / (semiMajorAxis * semiMajorAxis * semiMajorAxis)) * (ut - epoch);
        // Plan 1628: the timing fields follow the clock with the mean anomaly.
        if (MeanMotion() > 0)
        {
            timeToPe = GetNextPeriapsisTime(ut) - ut;
            timeToAp = GetNextApoapsisTime(ut) - ut;
            ObT = getObtAtUT(ut);
        }
        // Plan 1686: the mean motion (rad/s), the time since periapsis at the epoch and the specific energy follow the elements. They were never set, and
        // the autopilot's apoapsis time (its mean anomaly over the mean motion) divided by zero: its circularisation node was NaN.
        meanMotion = MeanMotion();
        ObTAtEpoch = meanMotion > 0 ? Wrap(meanAnomalyAtEpoch, 2 * Math.PI) / meanMotion : 0.0;
        orbitalEnergy = semiMajorAxis != 0 && referenceBody != null ? -referenceBody.gravParameter / (2 * semiMajorAxis) : 0.0;
        eccVec = EccentricityVector();
        PeriapsisRefreshAnomalies(); // plan 1642
    }

    // Plan 1628: orbit timing members (SCANsat and RasterPropMonitor read them). Closed orbits only: an open one (e >= 1 or a <= 0) answers zero or
    // infinity [H: the stand-in keeps elliptic elements only].

    /// <summary>Plan 1628: seconds to the next apoapsis and periapsis (fields; refreshed by <see cref="PeriapsisRefresh"/>).</summary>
    public double timeToAp;

    public double timeToPe;

    /// <summary>Plan 1628: the time since periapsis, seconds (a field; refreshed by <see cref="PeriapsisRefresh"/>).</summary>
    public double ObT;

    /// <summary>Plan 1628: the eccentricity vector (towards the periapsis, length the eccentricity), in the frame of <see cref="getRelativePositionAtUT"/>.</summary>
    public Vector3d eccVec;

    private double MeanMotion() =>
        semiMajorAxis > 0 && eccentricity < 1 && referenceBody != null && referenceBody.gravParameter > 0
            ? Math.Sqrt(referenceBody.gravParameter / (semiMajorAxis * semiMajorAxis * semiMajorAxis))
            : 0.0;

    private static double Wrap(double a, double period) => period > 0 ? ((a % period) + period) % period : a;

    /// <summary>Plan 1628: the time since periapsis at <paramref name="UT"/>, seconds, in [0, period).</summary>
    public double getObtAtUT(double UT)
    {
        var n = MeanMotion();
        return n > 0 ? Wrap((meanAnomalyAtEpoch + n * (UT - epoch)) / n, 2 * Math.PI / n) : 0.0;
    }

    /// <summary>Plan 1628: the first periapsis after <paramref name="UT"/> (UT itself when there).</summary>
    public double GetNextPeriapsisTime(double UT)
    {
        var n = MeanMotion();
        if (n <= 0)
            return double.PositiveInfinity;
        var p = 2 * Math.PI / n;
        return UT + Wrap(p - getObtAtUT(UT), p);
    }

    /// <summary>Plan 1628: the first apoapsis after <paramref name="UT"/>.</summary>
    public double GetNextApoapsisTime(double UT)
    {
        var n = MeanMotion();
        if (n <= 0)
            return double.PositiveInfinity;
        var p = 2 * Math.PI / n;
        return UT + Wrap(p / 2 - getObtAtUT(UT), p);
    }

    /// <summary>Plan 1628: the time after <paramref name="UT"/> at which the orbit passes the true anomaly <paramref name="tA"/> (radians).</summary>
    public double TimeOfTrueAnomaly(double tA, double UT)
    {
        var n = MeanMotion();
        if (n <= 0)
            return UT;
        var e = eccentricity;
        var ea = 2 * Math.Atan(Math.Sqrt((1 - e) / (1 + e)) * Math.Tan(tA / 2));
        var m = ea - e * Math.Sin(ea);
        var p = 2 * Math.PI / n;
        return UT + Wrap(Wrap(m, 2 * Math.PI) / n - getObtAtUT(UT), p);
    }

    /// <summary>Plan 1628: the next time after <paramref name="UT"/> the distance from the centre is <paramref name="R"/>; UT when never.</summary>
    public double GetNextTimeOfRadius(double UT, double R)
    {
        var e = eccentricity;
        if (MeanMotion() <= 0 || e <= 0 || R < PeR || R > ApR)
            return UT;
        var cosNu = (semiMajorAxis * (1 - e * e) / R - 1) / e;
        var nu = Math.Acos(Math.Max(-1, Math.Min(1, cosNu)));
        return Math.Min(TimeOfTrueAnomaly(nu, UT), TimeOfTrueAnomaly(2 * Math.PI - nu, UT));
    }

    /// <summary>Plan 1628: the position relative to the reference body at <paramref name="UT"/> (world axes, not offset by the body).</summary>
    public Vector3d getRelativePositionAtUT(double UT)
    {
        var origin = referenceBody != null ? referenceBody.position : new Vector3d();
        return getPositionAtUT(UT) - origin;
    }

    private Vector3d EccentricityVector()
    {
        var n = MeanMotion();
        if (n <= 0)
            return new Vector3d();
        var at = getRelativePositionAtUT(epoch + (2 * Math.PI - Wrap(meanAnomalyAtEpoch, 2 * Math.PI)) / n);
        var m = at.magnitude;
        return m > 0 ? at * (eccentricity / m) : new Vector3d();
    }

    /// <summary>Plan 1628: the true anomaly (radians, 0 to 2 pi) of the direction <paramref name="vector"/> in the orbit's plane, from the periapsis.</summary>
    public double TrueAnomalyFromVector(Vector3d vector)
    {
        var pe = EccentricityVector();
        if (pe.magnitude <= 0)
            pe = getRelativePositionAtUT(epoch);
        var a = Vector3d.Angle(pe, vector) * Math.PI / 180.0;
        return Vector3d.Dot(Vector3d.Cross(pe, vector), GetOrbitNormalWorld()) < 0 ? 2 * Math.PI - a : a;
    }

    /// <summary>
    /// Plan 1628: sets the elements from a position and velocity relative to <paramref name="refBody"/> at <paramref name="UT"/>. The world axes are taken
    /// as the inertial frame with Y and Z swapped back (the inverse of the default <see cref="getPositionAtUT"/> map) [H: ignores a host turn].
    /// </summary>
    public void UpdateFromStateVectors(Vector3d pos, Vector3d vel, CelestialBody refBody, double UT)
    {
        referenceBody = refBody;
        var mu = refBody != null ? refBody.gravParameter : 0.0;
        // Plan 1686: through the host's world map when it set one (the world's axes are the active vessel's then), as the orbit's own positions go out.
        var r3 = PeriapsisWorldToInertial is { } toInertial ? toInertial(pos.x, pos.y, pos.z) : pos.xzy;
        var v3 = PeriapsisWorldToInertial is { } toInertialV ? toInertialV(vel.x, vel.y, vel.z) : vel.xzy;
        var r = r3.magnitude;
        if (mu <= 0 || r <= 0)
            return;
        var v2 = v3.sqrMagnitude;
        semiMajorAxis = 1 / (2 / r - v2 / mu);
        var h = Vector3d.Cross(r3, v3);
        var rv = Vector3d.Dot(r3, v3);
        var ev = r3 * ((v2 - mu / r) / mu) - v3 * (rv / mu);
        eccentricity = ev.magnitude;
        var hm = h.magnitude;
        inclination = hm > 0 ? Math.Acos(Math.Max(-1, Math.Min(1, h.z / hm))) * 180 / Math.PI : 0;
        var node = new Vector3d(-h.y, h.x, 0);
        var hasNode = node.magnitude > 1e-12 * hm;
        LAN = hasNode ? Wrap(Math.Atan2(node.y, node.x), 2 * Math.PI) * 180 / Math.PI : 0;
        // Plan 1629: angles in the orbit's plane by atan2 against the node and its in-plane normal. Slice 16 took unsigned angles and signed the argument of
        // periapsis by the eccentricity vector's height, which is noise in a near-equatorial orbit: a 100 km equatorial orbit solved 8.4 km (0.69 degrees)
        // away from the state it was made from.
        var p = (hasNode ? node : new Vector3d(1, 0, 0)).normalized;
        var hu = hm > 0 ? h / hm : new Vector3d(0, 0, 1);
        var q = Vector3d.Cross(hu, p);
        var w = eccentricity > 1e-12 ? Math.Atan2(Vector3d.Dot(ev, q), Vector3d.Dot(ev, p)) : 0.0;
        argumentOfPeriapsis = Wrap(w, 2 * Math.PI) * 180 / Math.PI;
        var u = Math.Atan2(Vector3d.Dot(r3, q), Vector3d.Dot(r3, p));
        var nu = Wrap(u - w, 2 * Math.PI);
        epoch = UT;
        if (eccentricity < 1 && semiMajorAxis > 0)
        {
            var ea = 2 * Math.Atan(Math.Sqrt((1 - eccentricity) / (1 + eccentricity)) * Math.Tan(nu / 2));
            meanAnomalyAtEpoch = Wrap(ea - eccentricity * Math.Sin(ea), 2 * Math.PI);
            period = 2 * Math.PI / Math.Sqrt(mu / (semiMajorAxis * semiMajorAxis * semiMajorAxis));
        }
        PeriapsisRefresh(UT);
    }

    /// <summary>
    /// Plan 1626: the orbit's normal (unit), in the inertial (standard Z-up) frame of the elements. Plan 1906: it was the world-frame normal, but
    /// MechJeb's <c>OrbitExtensions.OrbitNormal</c> reads it as inertial (it takes <c>-GetOrbitNormal().xzy</c>), so its NormalPlus came out as the
    /// world normal's negated Z instead of Y: not perpendicular to the prograde, which put 598 m/s of a 713 m/s circularisation into the node's normal
    /// component (node 931 m/s). The world-frame normal is <see cref="GetOrbitNormalWorld"/>.
    /// </summary>
    public Vector3d GetOrbitNormal()
    {
        const double rad = Math.PI / 180.0;
        double cO = Math.Cos(LAN * rad), sO = Math.Sin(LAN * rad), ci = Math.Cos(inclination * rad), si = Math.Sin(inclination * rad);
        return new Vector3d(sO * si, -cO * si, ci);
    }

    /// <summary>Plan 1906: the orbit's normal in the world frame (the inertial normal through <see cref="PeriapsisInertialToWorld"/>), for the stand-in's world-space code.</summary>
    private Vector3d GetOrbitNormalWorld()
    {
        var n = GetOrbitNormal();
        return PeriapsisInertialToWorld is { } map ? map(n.x, n.y, n.z) : new Vector3d(n.x, n.z, n.y);
    }

    /// <summary>Plan 1622: apoapsis and periapsis radius (from the centre) and altitude (above the reference body's radius).</summary>
    public double ApR => semiMajorAxis * (1.0 + eccentricity);

    public double PeR => semiMajorAxis * (1.0 - eccentricity);

    public double ApA => ApR - (referenceBody != null ? referenceBody.Radius : 0.0);

    public double PeA => PeR - (referenceBody != null ? referenceBody.Radius : 0.0);

    /// <summary>The position at <paramref name="ut"/> in world space (the parent's position plus the orbit's offset).</summary>
    public Vector3d getPositionAtUT(double ut)
    {
        var origin = referenceBody != null ? referenceBody.position : new Vector3d();
        if (semiMajorAxis <= 0.0 || referenceBody == null || referenceBody.gravParameter <= 0.0)
            return origin;
        var e = eccentricity;
        var n = Math.Sqrt(referenceBody.gravParameter / (semiMajorAxis * semiMajorAxis * semiMajorAxis));
        var m = meanAnomalyAtEpoch + n * (ut - epoch);
        var ea = m;
        for (var i = 0; i < 30; i++)
            ea -= (ea - e * Math.Sin(ea) - m) / (1.0 - e * Math.Cos(ea));
        var px = semiMajorAxis * (Math.Cos(ea) - e);
        var py = semiMajorAxis * Math.Sqrt(Math.Max(0.0, 1.0 - e * e)) * Math.Sin(ea);
        const double rad = Math.PI / 180.0;
        double cO = Math.Cos(LAN * rad), sO = Math.Sin(LAN * rad), cw = Math.Cos(argumentOfPeriapsis * rad), sw = Math.Sin(argumentOfPeriapsis * rad), ci = Math.Cos(inclination * rad), si = Math.Sin(inclination * rad);
        var x = (cO * cw - sO * sw * ci) * px + (-cO * sw - sO * cw * ci) * py;
        var y = (sO * cw + cO * sw * ci) * px + (-sO * sw + cO * cw * ci) * py;
        var z = sw * si * px + cw * si * py;
        return origin + (PeriapsisInertialToWorld is { } map ? map(x, y, z) : new Vector3d(x, z, y));
    }

    /// <summary>
    /// Plan 1617 (not a loader literal): the host's turn from the inertial frame to the stand-in world's axes (the active vessel's assembly frame), so a solved
    /// orbit lands where the host placed the body. Null: the Y/Z swap of plan 1612.
    /// </summary>
    public static Func<double, double, double, Vector3d> PeriapsisInertialToWorld;

    /// <summary>Plan 1629 (not a loader literal): the inverse of <see cref="PeriapsisInertialToWorld"/> (the inertial x, y, z as a vector, unswapped).</summary>
    public static Func<double, double, double, Vector3d> PeriapsisWorldToInertial;
}

/// <summary>A double-precision vector.</summary>
public partial struct Vector3d
{
    public double x;
    public double y;
    public double z;

    public Vector3d(double x, double y, double z)
    {
        this.x = x;
        this.y = y;
        this.z = z;
    }

    public double magnitude => Math.Sqrt(x * x + y * y + z * z);

    public static Vector3d operator -(Vector3d a, Vector3d b) => new Vector3d(a.x - b.x, a.y - b.y, a.z - b.z);

    public static Vector3d operator +(Vector3d a, Vector3d b) => new Vector3d(a.x + b.x, a.y + b.y, a.z + b.z);

    // Plan 1620: the members the load census found most referenced (modsigs signatures; mixed float/double operands as the corpus binds them).
    public double sqrMagnitude => x * x + y * y + z * z;

    public Vector3d normalized
    {
        get
        {
            var m = magnitude;
            return m > 1e-15 ? new Vector3d(x / m, y / m, z / m) : new Vector3d(0, 0, 0);
        }
    }

    public static Vector3d zero => new Vector3d(0, 0, 0);
    public static Vector3d one => new Vector3d(1, 1, 1); // plan 1630 (SmokeScreen)
    public static Vector3d forward => new Vector3d(0, 0, 1);

    /// <summary>Plan 1634 (MechJebRPM).</summary>
    public static Vector3d up => new Vector3d(0, 1, 0);
    public static Vector3d right => new Vector3d(1, 0, 0);
    public static Vector3d down => new Vector3d(0, -1, 0);
    public static Vector3d back => new Vector3d(0, 0, -1);

    /// <summary>The vector with Y and Z swapped (the game's own frame swap).</summary>
    public Vector3d xzy => new Vector3d(x, z, y);

    public static Vector3d operator -(Vector3d a) => new Vector3d(-a.x, -a.y, -a.z);
    public static Vector3d operator *(Vector3d a, double d) => new Vector3d(a.x * d, a.y * d, a.z * d);
    public static Vector3d operator *(double d, Vector3d a) => a * d;
    public static Vector3d operator /(Vector3d a, double d) => new Vector3d(a.x / d, a.y / d, a.z / d);
    public static Vector3d operator -(Vector3 a, Vector3d b) => new Vector3d(a.x - b.x, a.y - b.y, a.z - b.z);
    public static Vector3d operator -(Vector3d a, Vector3 b) => new Vector3d(a.x - b.x, a.y - b.y, a.z - b.z);
    public static Vector3d operator +(Vector3 a, Vector3d b) => new Vector3d(a.x + b.x, a.y + b.y, a.z + b.z);
    public static Vector3d operator +(Vector3d a, Vector3 b) => new Vector3d(a.x + b.x, a.y + b.y, a.z + b.z);
    /// <summary>Plan 1634 (RasterPropMonitor): equal within a squared distance of 1e-10, as the engine's float vector compares within a tolerance [H].</summary>
    public static bool operator ==(Vector3d a, Vector3d b) => (a - b).sqrMagnitude < 1e-10;

    public static bool operator !=(Vector3d a, Vector3d b) => !(a == b);

    public override bool Equals(object obj) => obj is Vector3d v && this == v;

    public override int GetHashCode() => HashCode.Combine(x, y, z);

    public static double Dot(Vector3d a, Vector3d b) => a.x * b.x + a.y * b.y + a.z * b.z;
    public static Vector3d Cross(Vector3d a, Vector3d b) => new Vector3d(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    public static double Distance(Vector3d a, Vector3d b) => (a - b).magnitude;

    /// <summary>The angle between, degrees.</summary>
    public static double Angle(Vector3d a, Vector3d b)
    {
        var d = a.magnitude * b.magnitude;
        return d < 1e-15 ? 0.0 : Math.Acos(Math.Max(-1.0, Math.Min(1.0, Dot(a, b) / d))) * (180.0 / Math.PI);
    }

    public static Vector3d Project(Vector3d v, Vector3d onto)
    {
        var s = Dot(onto, onto);
        return s < 1e-30 ? zero : onto * (Dot(v, onto) / s);
    }

    /// <summary>The vector less its part along <paramref name="exclude"/>.</summary>
    public static Vector3d Exclude(Vector3d exclude, Vector3d v) => v - Project(v, exclude);

    public static implicit operator Vector3(Vector3d v) => new Vector3((float)v.x, (float)v.y, (float)v.z);

    public static implicit operator Vector3d(Vector3 v) => new Vector3d(v.x, v.y, v.z);
}

/// <summary>A vessel: its parts and where it is.</summary>
public partial class Vessel : MonoBehaviour, ITargetable
{
    /// <summary>The situations. Values <c>[P]</c>: the archived reference's enum table (LANDED 1, SPLASHED 2, PRELAUNCH 4, FLYING 8, SUB_ORBITAL 16, ORBITING 32, ESCAPING 64, DOCKED 128).</summary>
    public enum Situations
    {
        LANDED = 1,
        SPLASHED = 2,
        PRELAUNCH = 4,
        FLYING = 8,
        SUB_ORBITAL = 16,
        ORBITING = 32,
        ESCAPING = 64,
        DOCKED = 128,
    }

    public Situations situation = Situations.PRELAUNCH;
    public string landedAt = "";
    public string vesselName = "";
    public Guid id = Guid.NewGuid();
    public bool loaded = true;
    public bool Landed;
    public bool Splashed;
    public double altitude;
    public double latitude;
    public double longitude;
    public double pqsAltitude;
    public double atmDensity;
    /// <summary>Plan 1621: static pressure where the vessel is, kPa (read by the stand-in engines' Isp; 0 = vacuum) [H: not mirrored from the sim yet].</summary>
    public double staticPressurekPa;
    public double missionTime;
    public Vector3d srf_velocity;
    public double externalTemperature = 290;
    public Vector3 angularVelocity;
    /// <summary>Plan 1615: the controls (the host mirrors the main throttle of the controlled vessel; 0 on the others [H]).</summary>
    public FlightCtrlState ctrlState = new FlightCtrlState();
    public List<Part> parts = new List<Part>();

    private HashSet<Part> _crossfeed;
    private PartSet _crossfeedSet;

    /// <summary>
    /// Plan 1639 (host side): <paramref name="part"/> joins the vessel's one crossfeed set (the whole vessel is one set [H], as <see cref="PartSet"/> says),
    /// which is returned for its <c>crossfeedPartSet</c>. RasterPropMonitor's vessel computer marks the active stage through it and threw on a part without one.
    /// </summary>
    public PartSet PeriapsisJoinCrossfeed(Part part)
    {
        _crossfeed ??= new HashSet<Part>();
        _crossfeedSet ??= new PartSet(_crossfeed);
        if (part != null)
            _crossfeed.Add(part);
        return _crossfeedSet;
    }

    /// <summary>Plan 2118: a mod asks the vessel to recompute its automatic struts after a part change (KAS's winch does after it lets a part go); the host keeps no strut joints, so nothing to do [H].</summary>
    public void CycleAllAutoStrut()
    {
    }

    /// <summary>Plan 2118 (host side): a part that left the vessel (decoupled) leaves its crossfeed set too.</summary>
    public void PeriapsisLeaveCrossfeed(Part part) => _crossfeed?.Remove(part);

    /// <summary>Plan 1708: a part with fuelCrossFeed off that sits between a parent and its children (fuel cannot pass through it).</summary>
    private static bool BlocksFuelFlow(Part part) => !part.fuelCrossFeed && part.parent != null && part.children.Count > 0;

    /// <summary>
    /// Plan 1686 (host side, not a loader literal): each part's crossfeed set from the part tree, as the original groups them [P: the modder reference's
    /// "parts fuel can flow between"]: a parent and child share a set when both allow crossfeed (a decoupler with crossfeed off splits the craft), and a
    /// part a fuel line feeds also reaches every set the line draws from (its <see cref="Part.fuelLookupTargets"/>, transitively), not the other way. The
    /// whole-vessel set of plan 1639 let an autopilot's stage simulation burn every tank in the first stage.
    /// </summary>
    public void PeriapsisRebuildCrossfeed()
    {
        var root = new Dictionary<Part, Part>();
        Part Find(Part p)
        {
            while (root[p] != p)
                p = root[p] = root[root[p]];
            return p;
        }
        foreach (var p in parts)
            if (p != null)
                root[p] = p;
        // Plan 1708: stack nodes crossfeed by default; a part with fuelCrossFeed off blocks flow only through itself, so it cuts the links on its two sides
        // when it has a parent and children (a decoupler, a heat shield in the middle of a stack). A tank with the flag off at the end of a stack still
        // feeds its neighbour.
        foreach (var p in parts)
            if (p != null && p.parent != null && root.ContainsKey(p.parent) && !BlocksFuelFlow(p) && !BlocksFuelFlow(p.parent))
                root[Find(p)] = Find(p.parent);
        var groups = new Dictionary<Part, HashSet<Part>>();
        foreach (var p in root.Keys)
        {
            var r = Find(p);
            if (!groups.TryGetValue(r, out var g))
                groups[r] = g = new HashSet<Part>();
            g.Add(p);
        }
        // Fuel lines: a group reaches the groups its parts draw from, transitively.
        var feeds = new Dictionary<Part, HashSet<Part>>();
        foreach (var r in groups.Keys)
            feeds[r] = new HashSet<Part>();
        foreach (var p in root.Keys)
            foreach (var source in p.fuelLookupTargets)
                if (source != null && root.ContainsKey(source) && Find(source) != Find(p))
                    feeds[Find(p)].Add(Find(source));
        foreach (var (r, members) in groups)
        {
            var all = new HashSet<Part>(members);
            var seen = new HashSet<Part> { r };
            var queue = new Queue<Part>(feeds[r]);
            while (queue.Count > 0)
            {
                var g = queue.Dequeue();
                if (!seen.Add(g))
                    continue;
                all.UnionWith(groups[g]);
                foreach (var next in feeds[g])
                    queue.Enqueue(next);
            }
            var set = new PartSet(all);
            foreach (var p in members)
                p.crossfeedPartSet = set;
        }
    }

    /// <summary>Plan 1622: the amount and capacity of a resource (by definition id) across the vessel (the host's mirror, through any of its parts).</summary>
    public void GetConnectedResourceTotals(int id, out double amount, out double maxAmount, bool pulling = true)
    {
        amount = 0;
        maxAmount = 0;
        if (parts.Count > 0)
            parts[0].GetConnectedResourceTotals(id, out amount, out maxAmount, pulling);
    }
    public ProtoVessel protoVessel = new ProtoVessel();

    internal CelestialBody Body;

    public CelestialBody mainBody
    {
        get => Body;
        set => Body = value;
    }

    public bool isEVA { get; set; }

    public bool LandedOrSplashed => Landed || Splashed;

    public bool HoldPhysics { get; set; }

    public bool isActiveVessel => FlightGlobals.ActiveVessel == this;

    public List<Part> Parts => parts;

    /// <summary>
    /// The first part. Plan 1642: a field, as the autopilot and flight-engineer mods bind it (a property gave "field not found"); the host refreshes it
    /// whenever it changes the part list (<see cref="PeriapsisRefreshRoot"/>).
    /// </summary>
    public Part rootPart;

    /// <summary>
    /// Plan 1857: a vessel the host claims is loaded exactly while it has a root part (the original's vessel is loaded after its parts and root are made,
    /// and unloaded when it has none). Set by the host when it claims the vessel; cleared when the host drops it.
    /// </summary>
    public bool PeriapsisLoadFollowsRoot;

    /// <summary>Not a loader literal: sets <see cref="rootPart"/> to the first part (null without parts). Plan 1857: a claimed vessel's load follows its root.</summary>
    public void PeriapsisRefreshRoot()
    {
        rootPart = parts.Count > 0 ? parts[0] : null;
        if (PeriapsisLoadFollowsRoot)
            loaded = rootPart != null;
    }

    public Part get_rootPart() => rootPart ?? (parts.Count > 0 ? parts[0] : null); // plan 1648: a getter call answered too (plan 1627's rule)

    public Orbit orbit { get; } = new Orbit();

    public Vector3 CurrentCoM => transform == null ? Vector3.zero : transform.position;

    public Vector3d GetWorldPos3D() => transform == null ? new Vector3d() : (Vector3d)transform.position;

    public List<T> FindPartModulesImplementing<T>() where T : class
    {
        var list = new List<T>();
        foreach (var p in parts)
            list.AddRange(p.FindModulesImplementing<T>());
        return list;
    }

    public T FindPartModuleImplementing<T>() where T : class
    {
        foreach (var p in parts)
            if (p.FindModuleImplementing<T>() is { } m)
                return m;
        return null;
    }

    public string GetName() => vesselName;

    // Plan 1625: what 4 corpus DLLs read of a vessel (load census); the host does not mirror them yet [H: zero].
    public VesselType vesselType = VesselType.Ship;
    public double srfSpeed;
    public double verticalSpeed;
    public Vector3d acceleration;
    public double obt_speed;

    /// <summary>Plan 1628: orbital velocity (SCANsat) [H: zero; the mirror carries the surface velocity only].</summary>
    public Vector3d obt_velocity;

    /// <summary>Plan 1628: altitude over the terrain's sphere (the stand-in terrain is the sea-level sphere, so the altitude) [H].</summary>
    public double PQSAltitude() => altitude;
    public double geeForce;
    public OrbitDriver orbitDriver;

    // Plan 1626: what 2 to 3 corpus DLLs read of a vessel next (load census).
    /// <summary>A vessel's load state (values [P]).</summary>
    public enum State
    {
        INACTIVE = 0,
        ACTIVE = 1,
        DEAD = 2,
    }

    public State state = State.ACTIVE;
    public bool packed;
    public double dynamicPressurekPa;

    /// <summary>Height above the ground or sea below, metres. Plan 1629: the mirror sets it from the host's terrain (altitude less the terrain above sea level).</summary>
    public double radarAltitude;

    /// <summary>Plan 1629: the terrain's height above sea level under the vessel, metres (from the host's terrain; 0 without).</summary>
    public double terrainAltitude;

    /// <summary>Plan 1628: a float, as SCANsat binds it (was a double).</summary>
    public float heightFromTerrain = -1;

    public PatchedConicSolver patchedConicSolver;

    private readonly ActionGroupList _actionGroups = new ActionGroupList();

    /// <summary>The vessel's action groups (kept, not fired: our sim's own groups are what flies [H]).</summary>
    public ActionGroupList ActionGroups => _actionGroups;

    /// <summary>The transform control is measured from: the root part's [H: no control-from part is mirrored].</summary>
    public Transform ReferenceTransform => get_rootPart() is { } root ? root.transform : transform;

    /// <summary>The vessel's mass, tonnes: each part's dry mass and resources [H: dry masses come from the part records the host fills].</summary>
    public float GetTotalMass()
    {
        double m = 0;
        foreach (var p in parts)
            m += p.mass + p.GetResourceMass();
        return (float)m;
    }

    public Transform GetTransform() => transform;

    /// <summary>Plan 1612: the crew aboard (each part's).</summary>
    public List<ProtoCrewMember> GetVesselCrew()
    {
        var list = new List<ProtoCrewMember>();
        foreach (var p in parts)
            list.AddRange(p.protoModuleCrew);
        // Plan 2318: an unloaded craft's people are in its saved parts (see GetCrewCount).
        if (!loaded && parts.Count == 0 && protoVessel is { } proto)
            foreach (var snap in proto.protoPartSnapshots)
                list.AddRange(snap.protoModuleCrew);
        return list;
    }

    /// <summary>The display form of a landed-at name. Identity <c>[H]</c>: the host already gives the short facility name our biome reader uses.</summary>
    public static string GetLandedAtString(string landedAt) => landedAt ?? "";
}

/// <summary>A body's science multipliers and thresholds (fields, as the mod references them).</summary>
public class CelestialBodyScienceParams
{
    public float LandedDataValue = 1f;
    public float SplashedDataValue = 1f;
    public float FlyingLowDataValue = 1f;
    public float FlyingHighDataValue = 1f;
    public float InSpaceLowDataValue = 1f;
    public float InSpaceHighDataValue = 1f;
    public float RecoveryValue = 1f;
    public float flyingAltitudeThreshold = 18000f;
    public float spaceAltitudeThreshold = 250000f;
}

/// <summary>A body's biome map: <see cref="GetAtt"/> returns the biome at a place (the host's lookup).</summary>
/// <summary>Plan 1879: a ScriptableObject, as in the original (Kopernicus creates its subclass with <c>ScriptableObject.CreateInstance&lt;T&gt;</c>); <see cref="GetAtt"/> is virtual so the subclass's override is the one called.</summary>
public class CBAttributeMapSO : MapSO
{
    /// <summary>One biome.</summary>
    public class MapAttribute
    {
        public string name = "";
        public string displayname = "";
        public string localizationTag = "";
        public Color mapColor;
        public float value;
    }

    public MapAttribute[] Attributes = Array.Empty<MapAttribute>();

    /// <summary>Plan 1884: the colour distance a pixel may differ from a biome's colour and still match it (Kopernicus's biome map reads it; the stock value is not in the corpus [H]: zero, exact matches only).</summary>
    public float nonExactThreshold;

    /// <summary>The host's lookup: latitude and longitude in radians to a biome name.</summary>
    public Func<double, double, string> Lookup;

    /// <summary>Plan 1685: the host's map: latitude and longitude in radians to an index into <see cref="Attributes"/> (-1 off the map); null: none.</summary>
    public Func<double, double, int> IndexLookup;

    /// <summary>Plan 1685: a mirrored vessel's own biome name at a point, if one stands there (the sim's facility-aware answer wins there); null: none.</summary>
    public Func<double, double, string> VesselLookup;

    public virtual MapAttribute GetAtt(double lat, double lon)
    {
        if (IndexLookup is not null)
        {
            // Plan 1685: the real map (SCANsat matches the answer against Attributes by reference, and reads its colour).
            var own = VesselLookup?.Invoke(lat, lon);
            if (!string.IsNullOrEmpty(own))
            {
                foreach (var a in Attributes)
                    if (a.name == own)
                        return a;
            }
            var i = IndexLookup(lat, lon);
            if (i >= 0 && i < Attributes.Length)
                return Attributes[i];
            if (Attributes.Length > 0)
                return Attributes[0];
        }
        var name = Lookup?.Invoke(lat, lon) ?? "";
        foreach (var a in Attributes)
            if (a.name == name)
                return a;
        return new MapAttribute { name = name, displayname = name };
    }
}

/// <summary>A body.</summary>
public partial class CelestialBody : MonoBehaviour, ITargetable
{
    public string bodyName = "";
    public string bodyDisplayName = "";
    public bool atmosphere;
    public bool ocean;
    public double atmosphereDepth;
    /// <summary>Plan 1617: the game's home body (mirrored from the session).</summary>
    public bool isHomeWorld;

    /// <summary>Plan 1857: the flag Kopernicus's star patch reads (a Boolean in the stock field, not a period; the stand-in keeps it false).</summary>
    public bool solarRotationPeriod;
    /// <summary>Plan 1617: the body's own transform (a field in the original; the mirror sets it to this object's transform).</summary>
    public UnityEngine.Transform bodyTransform;
    public double Radius;
    public double rotationPeriod;
    public double gravParameter;
    public CelestialBodyScienceParams scienceValues = new CelestialBodyScienceParams();
    public CBAttributeMapSO BiomeMap;
    public List<CelestialBody> orbitingBodies = new List<CelestialBody>();

    /// <summary>
    /// Plan 1628: the body's scaled-space object (SCANsat, KerbalActuators; a field). A child object of the body made when the body wakes, with a
    /// <see cref="ScaledSpaceFader"/> [H: no mesh or renderer; nothing is drawn through it].
    /// </summary>
    public UnityEngine.GameObject scaledBody;

    private void Awake()
    {
        scaledBody = new UnityEngine.GameObject("ScaledBody");
        scaledBody.AddComponent<ScaledSpaceFader>();
        scaledBody.transform.SetParent(transform);
    }

    /// <summary>Plan 1628: whether <paramref name="body"/> orbits this one, directly or further down.</summary>
    public bool HasChild(CelestialBody body)
    {
        foreach (var c in orbitingBodies)
            if (c == body || (c != null && c != this && c.HasChild(body)))
                return true;
        return false;
    }

    /// <summary>Plan 1628: whether this body orbits <paramref name="body"/>, directly or further up.</summary>
    public bool HasParent(CelestialBody body)
    {
        var at = this;
        for (var i = 0; i < 64 && at.referenceBody != at; i++)
        {
            at = at.referenceBody;
            if (at == body)
                return true;
        }
        return false;
    }

    /// <summary>Plan 1628: the overlay texture of the resource map (kept, not drawn) [H].</summary>
    public UnityEngine.Texture2D PeriapsisResourceMap;

    public void SetResourceMap(UnityEngine.Texture2D map) => PeriapsisResourceMap = map;
    public PQS pqsController;
    public PQSSurfaceObject[] pqsSurfaceObjects = Array.Empty<PQSSurfaceObject>();

    /// <summary>The display name. The original's carries a gender suffix ("^N") that mods strip <c>[H]</c>; ours is the plain name.</summary>
    public string displayName => string.IsNullOrEmpty(bodyDisplayName) ? bodyName : bodyDisplayName;

    public int flightGlobalsIndex { get; set; }

    public Orbit orbit { get; } = new Orbit();

    /// <summary>The body's world position: its transform's. Plan 2332 (E2): settable (the overhaul and the community fixes set it), which moves the transform.</summary>
    public Vector3d position
    {
        get => transform == null ? new Vector3d() : (Vector3d)transform.position;
        set
        {
            if (transform != null)
                transform.position = value;
        }
    }

    /// <summary>Plan 1622: whether this is the system's star (the host marks the root body) [P].</summary>
    public bool isStar;

    /// <summary>Plan 1622: the sphere of influence radius, metres (the host's mirror; infinite for the root) [H when not mirrored].</summary>
    public double sphereOfInfluence = double.PositiveInfinity;

    /// <summary>Plan 1837: the body's Hill radius (Kopernicus's runtime reads it every frame). Stock: a(1-e)(m/3M)^(1/3) from the orbit. The sim's orbit is not
    /// mirrored into this field, so it stays infinite (no sphere limit) [H].</summary>
    public double hillSphere = double.PositiveInfinity;

    /// <summary>Plan 1837: the body's rotation at epoch in degrees (stock field; Kopernicus reads it when it re-applies a body's spin). Zero: the sim's spin is not
    /// mirrored into this field [H].</summary>
    public double initialRotation;

    // Plan 1622: the atmosphere at an altitude, from the host (GameHooks.Atmosphere: pressure kPa, temperature K, density kg/mÂ³, speed of sound m/s); with
    // no host answer it is vacuum at the background temperature [H: the editor scene does not supply our atmosphere model yet].
    private (double P, double T, double Rho, double C) Air(double altitude) =>
        Periapsis.ModHost.Native.Game.GameHooks.Atmosphere?.Invoke(name, altitude) ?? (0.0, PhysicsGlobals.SpaceTemperature, 0.0, 0.0);

    public double GetPressure(double altitude) => Air(altitude).P;

    public double GetTemperature(double altitude) => Air(altitude).T;

    public double GetDensity(double pressure, double temperature) => Air(0).Rho > 0 && pressure > 0 ? pressure * 1000.0 * 0.0289644 / (8.314462618 * temperature) : 0.0;

    public double GetSpeedOfSound(double pressure, double density) => density > 0 ? System.Math.Sqrt(1.4 * pressure * 1000.0 / density) : 0.0;

    public double GetFullTemperature(double altitude, double atmosphereTemperatureOffset) => GetTemperature(altitude) + atmosphereTemperatureOffset;

    public double convectionMultiplier = 1.0;
    public double shockTemperatureMultiplier = 1.0;

    /// <summary>Plan 1622: orbital velocity in the stand-in frame [H: zero; orbits are mirrored as positions only].</summary>
    public Vector3 GetObtVelocity() => Vector3.zero;

    /// <summary>Plan 1622: the body's position at a time: the mirrored position now [H: no orbit propagation through the stand-in].</summary>
    public Vector3d getPositionAtUT(double UT) => position;

    // Plan 1612: positions are mirrored (the bodies and the loaded vessels, floating origin at the active vessel), so a point's altitude is its distance
    // from the centre less the radius. Latitude and longitude need the body's spin, which the stand-in does not hold: they are those of the loaded vessel
    // over this body nearest the point [H] (a part's own point is its vessel's). DMagic's magnetometer readout asks these every frame.
    public double GetAltitude(Vector3d worldPos) =>
        Radius > 0.0 ? (worldPos - position).magnitude - Radius : NearestVessel(worldPos) is { } v ? v.altitude : 0.0;

    // Plan 1629: once the host has told the body's turn (PeriapsisSetSpin, from a vessel over it: its inertial place and its longitude), latitude and longitude
    // are measured from the point itself: the spin axis is the inertial Z and the longitude counts from the body-fixed +X towards +Y, as the host's
    // vessel latitude and longitude are [P: the host's frame; checked against the mirrored vessel]. SCANsat's scan pass reads the place of every point
    // along the orbit since its last pass; the nearest-vessel answer gave them all the vessel's own place.
    public double GetLatitude(Vector3d worldPos, bool normalized = true) =>
        PeriapsisLatLon(worldPos) is { } ll ? ll.Lat : NearestVessel(worldPos) is { } v ? v.latitude : 0.0;

    public double GetLongitude(Vector3d worldPos, bool normalized = true) =>
        PeriapsisLatLon(worldPos) is { } ll ? ll.Lon : NearestVessel(worldPos) is { } v ? v.longitude : 0.0;

    private bool _spinKnown;
    private double _spinRad;

    /// <summary>Plan 1629 (not a loader literal): the body's turn now, radians: the body-fixed +X axis lies at this angle from the inertial +X about +Z.</summary>
    public void PeriapsisSetSpin(double radians)
    {
        _spinRad = radians;
        _spinKnown = true;
    }

    private (double Lat, double Lon)? PeriapsisLatLon(Vector3d worldPos)
    {
        if (!_spinKnown || Orbit.PeriapsisWorldToInertial is not { } toInertial)
            return null;
        var d = worldPos - position;
        var i = toInertial(d.x, d.y, d.z);
        var m = i.magnitude;
        if (m <= 0)
            return null;
        var lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, i.z / m))) * 180.0 / Math.PI;
        var lon = (Math.Atan2(i.y, i.x) - _spinRad) * 180.0 / Math.PI;
        lon = ((lon + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
        return (lat, lon);
    }

    /// <summary>
    /// Plan 1612: a point at latitude, longitude and altitude over the body, in world space. Without the body's turn, longitude 0 lies on the stand-in's
    /// +X axis <c>[H]</c>; right for distances between surface points, not for their place against the stars. Plan 1629: with the turn told, the point is
    /// placed as <see cref="GetLatitude"/> and <see cref="GetLongitude"/> read it back.
    /// </summary>
    public Vector3d GetWorldSurfacePosition(double lat, double lon, double alt)
    {
        const double rad = Math.PI / 180.0;
        var r = Radius + alt;
        if (_spinKnown && Orbit.PeriapsisInertialToWorld is { } toWorld)
        {
            var a = lon * rad + _spinRad;
            return position + toWorld(r * Math.Cos(lat * rad) * Math.Cos(a), r * Math.Cos(lat * rad) * Math.Sin(a), r * Math.Sin(lat * rad));
        }
        return position + new Vector3d(r * Math.Cos(lat * rad) * Math.Cos(lon * rad), r * Math.Sin(lat * rad), r * Math.Cos(lat * rad) * Math.Sin(lon * rad));
    }

    private Vessel NearestVessel(Vector3d worldPos)
    {
        Vessel best = null;
        var bestD = double.MaxValue;
        foreach (var v in FlightGlobals.Vessels)
        {
            if (v == null || v.mainBody != this)
                continue;
            var d = (v.GetWorldPos3D() - worldPos).magnitude;
            if (d < bestD)
            {
                bestD = d;
                best = v;
            }
        }
        return best;
    }

    public string GetName() => bodyName;

    public Transform GetTransform() => transform;

    /// <summary>Plan 1625: the body this one orbits (the root body's is itself, as the original's star [P]).</summary>
    public CelestialBody referenceBody => orbit.referenceBody != null ? orbit.referenceBody : this;

    /// <summary>
    /// Plan 1625: surface gravity in standard gravities (g0 = 9.80665 m/sÂ²). Plan 1626: a field, as 3 corpus DLLs bind it (was a property); the host sets
    /// it with the radius and gravitational parameter (<see cref="PeriapsisSetGravity"/>).
    /// </summary>
    public double GeeASL;

    /// <summary>Plan 1626: the body's mass, kg (from the gravitational parameter, G = 6.67430e-11).</summary>
    public double Mass;

    /// <summary>Plan 1626: whether the body turns (a rotation period is set).</summary>
    public bool rotates;

    /// <summary>Plan 1626: the body's spin vector [H: zero; the stand-in holds no turn].</summary>
    public Vector3d angularVelocity;

    public OrbitDriver orbitDriver;

    /// <summary>Plan 1626 (not a loader literal): sets radius, gravitational parameter and what follows from them.</summary>
    public void PeriapsisSetGravity(double radius, double mu)
    {
        Radius = radius;
        gravParameter = mu;
        gMagnitudeAtCenter = mu; // plan 1630 [P: the same quantity]
        GeeASL = radius > 0 ? mu / (radius * radius) / 9.80665 : 0.0;
        Mass = mu / 6.67430e-11;
    }

    /// <summary>Plan 1626: the unit vector through latitude and longitude, relative to the centre (as <see cref="GetSurfaceNVector"/>).</summary>
    public Vector3d GetRelSurfaceNVector(double lat, double lon) => GetSurfaceNVector(lat, lon);

    /// <summary>Plan 1625: the unit vector from the centre through latitude and longitude, in the stand-in frame (longitude 0 on +X [H], as <see cref="GetWorldSurfacePosition"/>).</summary>
    public Vector3d GetSurfaceNVector(double lat, double lon)
    {
        const double rad = Math.PI / 180.0;
        return new Vector3d(Math.Cos(lat * rad) * Math.Cos(lon * rad), Math.Sin(lat * rad), Math.Cos(lat * rad) * Math.Sin(lon * rad));
    }

    /// <summary>Plan 1625: a point at latitude, longitude and altitude relative to the centre (not offset by the body's position).</summary>
    public Vector3d GetRelSurfacePosition(double lat, double lon, double alt)
    {
        var n = GetSurfaceNVector(lat, lon);
        var r = Radius + alt;
        return new Vector3d(n.x * r, n.y * r, n.z * r);
    }
}

/// <summary>
/// A body's terrain system. Plan 1629: the host's terrain (<c>GameHooks.TerrainHeight</c>) answers <see cref="GetSurfaceHeight"/>; without it the surface is the
/// sea-level sphere.
/// </summary>
public partial class PQS : MonoBehaviour
{
    public double radius;

    /// <summary>Plan 1879: the terrain's surface materials by quality, its mods and its body-transform mod (Kopernicus's template loader reads and clears them; the corpus's names and types, none set by the host).</summary>
    public bool mapOcean;
    public PQSMod[] mods = new PQSMod[0];
    public PQSMod_CelestialBodyTransform PQSModCBTransform;

    /// <summary>Plan 1879: the rest of the terrain's fields Kopernicus's loaders write (the corpus's names and types; none are read by the host).</summary>
    public bool isActive;
    public bool isBuildingMaps;
    public bool quadAllowBuild;
    public bool surfaceRelativeQuads;
    public static double Global_ScatterFactor;
    public double mapMaxHeight;
    public double mapOceanHeight;
    public double maxDetailDistance;
    public double minDetailDistance;
    public double radiusDelta;
    public double sx;
    public double targetAltitude;
    public double targetSpeed;
    public double visibleAltitude;
    public static int cacheRes;
    public int mapFilesize;
    public int maxLevel;
    public int minLevel;
    public float maxQuadLenghtsPerFrame;
    public PQS parentSphere;
    public PQ[] quads = new PQ[0];
    public Material surfaceMaterial;
    public Material lowQualitySurfaceMaterial;
    public Material mediumQualitySurfaceMaterial;
    public Material highQualitySurfaceMaterial;
    public Material ultraQualitySurfaceMaterial;

    /// <summary>Plan 1627: the terrain's lowest and highest radius (SCANsat; fields). Plan 1629: set from the host's terrain when it is given (a 1-degree grid's extremes [H]).</summary>
    public double radiusMin;

    public double radiusMax;

    /// <summary>Plan 1851: the terrain's shadow flags (Kopernicus's <c>ShadowMan.SetShadows</c> sets both on every body's terrain). Kept; no shadow is cast by the stand-in.</summary>
    public bool meshCastShadows;

    /// <summary>Plan 1851: the stock spelling of the receive flag (Kopernicus reads and sets it beside <see cref="meshCastShadows"/>).</summary>
    public bool meshRecieveShadows;

    /// <summary>Plan 1629 (not a loader literal): the body this terrain belongs to.</summary>
    public CelestialBody PeriapsisBody;

    /// <summary>
    /// Plan 1784: the terrain hook the range was last measured with (null before the first measure). A flat stand-in (no height at any grid point) has
    /// radiusMin equal to radiusMax, and the mirror pass measured it again every frame: 64,800 hook calls and their boxed heights per flat body per frame
    /// (the frame's 2.4 MB of allocation and most of its CPU). It is measured once per hook; a new hook is measured again.
    /// </summary>
    public object PeriapsisMeasuredWith;

    /// <summary>
    /// The surface's distance from the centre under a point. Plan 1629: the radial vector is read in the body's frame as <c>CelestialBody.GetSurfaceNVector</c>
    /// builds it (latitude from Y, longitude from X towards Z [H: the original's frame, matched to the stand-in's own]) and the host's height is added.
    /// </summary>
    public double GetSurfaceHeight(Vector3d radialVector)
    {
        var hook = Periapsis.ModHost.Native.Game.GameHooks.TerrainHeight;
        var m = radialVector.magnitude;
        if (hook == null || PeriapsisBody == null || m <= 0)
            return radius;
        var lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, radialVector.y / m))) * 180.0 / Math.PI;
        var lon = Math.Atan2(radialVector.z, radialVector.x) * 180.0 / Math.PI;
        return radius + (hook(PeriapsisBody.bodyName, lat, lon) ?? 0.0);
    }

    /// <summary>Plan 1629 (not a loader literal): fills <see cref="radiusMin"/> and <see cref="radiusMax"/> from the host's terrain on a 1-degree grid.</summary>
    public void PeriapsisMeasureRange()
    {
        var hook = Periapsis.ModHost.Native.Game.GameHooks.TerrainHeight;
        if (hook == null || PeriapsisBody == null)
            return;
        PeriapsisMeasuredWith = hook;
        double lo = double.MaxValue, hi = double.MinValue;
        for (var lat = -89.5; lat < 90; lat += 1.0)
            for (var lon = -179.5; lon < 180; lon += 1.0)
                if (hook(PeriapsisBody.bodyName, lat, lon) is { } h)
                {
                    lo = Math.Min(lo, h);
                    hi = Math.Max(hi, h);
                }
        if (lo <= hi)
        {
            radiusMin = radius + lo;
            radiusMax = radius + hi;
        }
    }

    /// <summary>
    /// Plan 1628: where the ray from <paramref name="p1"/> along <paramref name="dir"/> first meets the sphere of <paramref name="radius"/> about the origin
    /// (the nearer hit in front of the start); false when it misses.
    /// </summary>
    public static bool LineSphereIntersection(Vector3d p1, Vector3d dir, double radius, out Vector3d hit)
    {
        hit = Vector3d.zero;
        var d = dir.normalized;
        var b = Vector3d.Dot(p1, d);
        var c = p1.sqrMagnitude - radius * radius;
        var disc = b * b - c;
        if (disc < 0)
            return false;
        var s = Math.Sqrt(disc);
        var t = -b - s;
        if (t < 0)
            t = -b + s;
        if (t < 0)
            return false;
        hit = p1 + d * t;
        return true;
    }
}

/// <summary>Plan 1625: what moves a vessel or body along its orbit (4 corpus DLLs): its orbit and owner.</summary>
public partial class OrbitDriver : MonoBehaviour
{
    public Orbit orbit = new Orbit();
    public Vessel vessel;
    public CelestialBody celestialBody;
    /// <summary>The body the orbit is about (Plan 1861: settable, as Kopernicus's body patch sets it; the value is the orbit's).</summary>
    public CelestialBody referenceBody
    {
        get => orbit.referenceBody;
        set => orbit.referenceBody = value;
    }
}

/// <summary>Plan 1625: a manoeuvre node (3 corpus DLLs): its time and burn vector.</summary>
public partial class ManeuverNode
{
    public double UT;
    public Vector3d DeltaV;
    public Orbit patch;
    public Orbit nextPatch;

    /// <summary>Plan 1629: the solver it belongs to; removing takes it off that solver's list.</summary>
    public PatchedConicSolver solver;

    public void RemoveSelf() => solver?.maneuverNodes.Remove(this);

    /// <summary>
    /// The burn in the world's (Y-up) axes from the node's (radial out, normal, prograde) components, at the node's time on <paramref name="currentOrbit"/>.
    /// Plan 1683: was the stored vector unturned (plan 1629 [H]). The frame is the inverse of the autopilot mod's published conversion from a world burn to
    /// node components (prograde = velocity, radial = up off prograde, normal component along minus the mod's swapped orbit normal) [P].
    /// </summary>
    /// <remarks>
    /// Plan 1872: the remaining burn, not the planned one. The stock node's delta-v shrinks as the vessel burns (the patched conics solver takes it from
    /// the vessel's orbit): a mod's burn cut reads it each step (MechJeb's node executor ends the burn when it is under 0.1 m/s). The stand-in kept
    /// <see cref="DeltaV"/> fixed, so no burn ever ended by it and the engines ran until the node turned away (the apoapsis ran to 97,000 to 211,000 km).
    /// The post-burn velocity the node was planned to reach is taken at its first reading (or when <see cref="DeltaV"/> changes), in world axes; the
    /// remaining burn is that velocity less the orbit's velocity at the node's time: the original game's form. Plan 1909: this is the form the owner
    /// specified; plan 1872 to 1906 compared at the orbit's epoch. Both fall to zero for a burn centred on the node in ManeuverNodeBurnVectorTests, so
    /// the choice rests on the original game's form, and the ascent run decides it in flight.
    /// </remarks>
    public Vector3d GetBurnVector(Orbit currentOrbit)
    {
        var o = currentOrbit ?? patch;
        if (o == null)
            return DeltaV;
        if (_planned is null || (DeltaV - _plannedDeltaV).magnitude > 0)
        {
            // The planned post-burn state at the node's time, on a planned orbit of its own (world axes throughout).
            var plannedVelocity = o.getOrbitalVelocityAtUT(UT) + BurnFromComponents(o, DeltaV);
            _planned = new Orbit();
            _planned.UpdateFromStateVectors(o.getRelativePositionAtUT(UT), plannedVelocity, o.referenceBody, UT);
            _plannedDeltaV = DeltaV;
        }
        return _planned.getOrbitalVelocityAtUT(UT) - o.getOrbitalVelocityAtUT(UT);
    }

    /// <summary>Plan 1872: the planned post-burn orbit (the node's time, the planned velocity), made when the node is first read (null until then).</summary>
    private Orbit _planned;

    /// <summary>Plan 1872: the <see cref="DeltaV"/> that <see cref="_planned"/> was taken for.</summary>
    private Vector3d _plannedDeltaV;

    /// <summary>
    /// The planned burn of node components (radial out, normal, prograde) in world axes on <paramref name="o"/> at the node's time. Plan 1909: the basis is
    /// MechJeb's (Prograde and Up are world vectors; its NormalPlus is <c>-GetOrbitNormal().xzy</c>), the exact inverse of
    /// <c>DeltaVToManeuverNodeCoordinates</c>. It was built from inertial prograde and up, and the result went back to world with a .xzy, so a
    /// node placed from world (100, 300, -500) read back as (100, -500, 300) and the burn was steered along the swapped axes.
    /// </summary>
    private Vector3d BurnFromComponents(Orbit o, Vector3d components)
    {
        var prograde = o.getOrbitalVelocityAtUT(UT).normalized;
        var up = o.getRelativePositionAtUT(UT).normalized;
        var radial = Vector3d.Exclude(prograde, up).normalized;
        var normalPlus = -o.GetOrbitNormal().xzy.normalized;
        return radial * components.x - normalPlus * components.y + prograde * components.z;
    }
}

/// <summary>Plan 1625: the flight camera's modes (values [P]) and the instance (always in the flight view here [H]).</summary>
public partial class CameraManager : MonoBehaviour
{
    public enum CameraMode
    {
        Flight = 0,
        Map = 1,
        External = 2,
        IVA = 3,
        Internal = 4,
    }

    private static CameraManager _instance;

    public static CameraManager Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = new GameObject("CameraManager").AddComponent<CameraManager>();
                _instance.currentCameraMode = Periapsis.ModHost.Native.Game.GameHooks.MapViewOpen ? CameraMode.Map : CameraMode.Flight;
            }
            return _instance;
        }
    }

    /// <summary>Plan 1626: a field, as 3 corpus DLLs bind it (was a property); the host sets it with the map state (<see cref="PeriapsisSetMap"/>).</summary>
    public CameraMode currentCameraMode = CameraMode.Flight;

    /// <summary>Plan 1626 (not a loader literal): the head's map state reaches the camera mode.</summary>
    public static void PeriapsisSetMap(bool open)
    {
        if (_instance != null || open)
            Instance.currentCameraMode = open ? CameraMode.Map : CameraMode.Flight;
    }
}

/// <summary>Plan 1625: the player's flight controls (4 corpus DLLs read the state).</summary>
public partial class FlightInputHandler : MonoBehaviour
{
    public static FlightCtrlState state = new FlightCtrlState();

    public static FlightInputHandler fetch;

    /// <summary>Plan 1628: centres the controls (SCANsat before a vessel switch). The stand-in state only; our controls are the head's [H].</summary>
    public static void SetNeutralControls() => state = new FlightCtrlState();
}

/// <summary>
/// Plan 1625: the space centre's buildings (values [P]). Plan 1898: the tracking station is 6 and the hangar 7: Custom Barn Kit's upgrade switch is compiled
/// against the stock values, and with the two swapped it priced the hangar with the tracking station's figures (found by the read-back of the prices, plan 1898's test).
/// </summary>
public enum SpaceCenterFacility
{
    Administration = 0,
    AstronautComplex = 1,
    LaunchPad = 2,
    MissionControl = 3,
    ResearchAndDevelopment = 4,
    Runway = 5,
    TrackingStation = 6,
    SpaceplaneHangar = 7,
    VehicleAssemblyBuilding = 8,
}

/// <summary>Plan 1625: building levels (4 corpus DLLs). Every building reads fully upgraded (1) [H: the host does not give our facility levels yet].</summary>
public partial class ScenarioUpgradeableFacilities : ScenarioModule
{
    /// <summary>
    /// Plan 1626: the level as the original's call returns it, normalised over the building's levels: (level - 1) / (levels - 1), so 0 at the lowest and 1 at
    /// the highest [P: the modder reference's description]. Levels come from our facilities (<see cref="PeriapsisLevels"/>, 1 to 3); a building not given
    /// reads the top level, as a sandbox game [H].
    /// </summary>
    public static float GetFacilityLevel(SpaceCenterFacility facility) =>
        PeriapsisLevels.TryGetValue(facility.ToString(), out var level) ? Math.Max(0, Math.Min(2, level - 1)) / 2f : 1f;

    public static float GetFacilityLevel(string facilityId) =>
        Enum.TryParse<SpaceCenterFacility>(LastSegment(facilityId), out var f) ? GetFacilityLevel(f) : 1f;

    /// <summary>The number of upgrades a building has (2: three levels) [P].</summary>
    public static int GetFacilityLevelCount(SpaceCenterFacility facility) => 2;

    public static int GetFacilityLevelCount(string facilityId) => 2;

    /// <summary>Plan 1626 (not a loader literal): the head's building levels (1 to 3) by roster name, which is the enum's name.</summary>
    public static readonly Dictionary<string, int> PeriapsisLevels = new Dictionary<string, int>(StringComparer.Ordinal);

    private static string LastSegment(string id) => id == null ? "" : id.Substring(id.LastIndexOf('/') + 1);
}

/// <summary>Plan 1625: the game's version (4 corpus DLLs check it): the last release, 1.12.5 [P].</summary>
public partial class Versioning
{
    public static int version_major = 1;
    public static int version_minor = 12;

    /// <summary>Plan 1627: the getters 2 corpus DLLs call (others read the fields): plain methods with the getters' names, so both bind.</summary>
    public static int get_version_major() => version_major;

    public static int get_version_minor() => version_minor;
    public static int Revision = 5;

    /// <summary>Plan 1628: ModuleManager calls the revision's and build's getters (others read the field), so plain methods with those names [P].</summary>
    public static int get_Revision() => Revision;

    /// <summary>Plan 1628: the build number [H: 0; no build of the original is claimed].</summary>
    public static int BuildID = 0;

    public static int get_BuildID() => BuildID;
    public static string VersionString => version_major + "." + version_minor + "." + Revision;
    public static string GetVersionString() => VersionString;
}

/// <summary>Plan 1625: the game's balance values (4 corpus DLLs name the instance). Plan 1660: a component whose limits are virtual, as the building-levels
/// mod replaces the instance with its own subclass that overrides them (modsigs: every override is <c>Virtual</c>, and the type's base is a component);
/// fields are the normal preset's factors [P: 1 where not known], limits are everything unlocked [H].</summary>
public partial class GameVariables : MonoBehaviour
{
    public static GameVariables Instance = new GameVariables();

    /// <summary>Plan 1660 (not a loader literal): a fresh world's instance, on an object of its own kept across scenes: the building-levels mod adds its
    /// subclass to the instance's object [P: its published source], which a bare instance did not have (its addon threw).</summary>
    public static void PeriapsisReset()
    {
        var go = new GameObject("GameVariables");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<GameVariables>();
    }

    /// <summary>Plan 1627 (SCANsat): how much of an orbit the map shows (values [P]: least to most).</summary>
    public enum OrbitDisplayMode
    {
        None = 0,
        AllOrbits = 1,
        PatchedConics = 2,
        ManeuverNodes = 3,
    }

    public float contractDestinationWeight = 1f;
    public float contractFundsAdvanceFactor = 1f;
    public float contractFundsCompletionFactor = 1f;
    public float contractFundsFailureFactor = 1f;
    public float contractPrestigeExceptional = 1f;
    public float contractPrestigeSignificant = 1f;
    public float contractPrestigeTrivial = 1f;
    public float contractReputationCompletionFactor = 1f;
    public float contractReputationFailureFactor = 1f;
    public float contractScienceCompletionFactor = 1f;
    public float partRecoveryValueFactor = 1f;
    public float resourceRecoveryValueFactor = 1f;
    public float reputationKerbalDeath = 1f;
    public float reputationKerbalRecovery = 1f;
    public AnimationCurve reputationAddition = new AnimationCurve();
    public AnimationCurve reputationSubtraction = new AnimationCurve();

    /// <summary>Plan 1627: the mode at a tracking-station level: every orbit with patched conics and nodes [H: our station shows them all].</summary>
    public virtual OrbitDisplayMode GetOrbitDisplayMode(float editorNormLevel) => OrbitDisplayMode.ManeuverNodes;

    // Plan 1629: what a facility level unlocks and the career scales: everything unlocked, the normal preset's factors [H].
    public virtual bool UnlockedEVA(float astronautComplexNormLevel) => true;

    public virtual bool UnlockedSpaceObjectDiscovery(float trackingStationNormLevel) => true;

    public virtual bool EVAIsPossible(bool evaUnlocked, Vessel v) => evaUnlocked;

    public virtual int GetActiveContractsLimit(float missionControlNormLevel) => int.MaxValue;

    public float GetContractDestinationWeight(CelestialBody body) => 1f;

    public float GetContractPrestigeFactor(Contracts.Contract.ContractPrestige prestige) => 1f;

    public virtual float GetRecruitHireCost(int currentActive) => 0f;

    /// <summary>Plan 1660: the hire cost from the active count and the curve's factors [H: 0, a sandbox hires free].</summary>
    public static float GetRecruitHireCost(int currentActive, float baseCost, float costFactor, float growth) => 0f;

    public virtual float ScoreSituation(Vessel.Situations situation, CelestialBody body) => 1f;

    // Plan 1660: the other limits the building-levels mod overrides.
    public virtual int GetActiveCrewLimit(float astronautComplexNormLevel) => int.MaxValue;

    public virtual int GetActiveStrategyLimit(float administrationNormLevel) => int.MaxValue;

    public virtual Vector3 GetCraftSizeLimit(float editorNormLevel, bool isVAB) => new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);

    public virtual float GetCrewLevelLimit(float astronautComplexNormLevel) => 5f;

    public virtual float GetDataToScienceRatio(float researchNormLevel) => 1f;

    public virtual int GetPatchesAheadLimit(float trackingStationNormLevel) => 3;

    public virtual float GetScienceCostLimit(float researchNormLevel) => float.MaxValue;

    public virtual float GetStrategyCommitRange(float administrationNormLevel) => 1f;

    public virtual int GetTrackedObjectLimit(float trackingStationNormLevel) => int.MaxValue;

    public virtual double GetDSNRange(float trackingStationNormLevel) => double.MaxValue;

    public virtual DoubleCurve GetDSNRangeCurve() => new DoubleCurve();

    public virtual DoubleCurve GetDSNPowerCurve() => new DoubleCurve();

    public virtual DoubleCurve GetDSNScienceCurve() => new DoubleCurve();

    public virtual bool UnlockedActionGroupsCustom(float editorNormLevel, bool isVAB) => true;

    public virtual bool UnlockedActionGroupsStock(float editorNormLevel, bool isVAB) => true;

    public virtual bool UnlockedEVAClamber(float astronautComplexNormLevel) => true;

    public virtual bool UnlockedEVAFlags(float astronautComplexNormLevel) => true;

    public virtual bool UnlockedFlightPlanning(float missionControlNormLevel) => true;

    public virtual bool UnlockedFuelTransfer(float editorNormLevel) => true;
}

/// <summary>Plan 1625: a part's action window (4 corpus DLLs name the type; none is shown here).</summary>
public partial class UIPartActionWindow : MonoBehaviour
{
    /// <summary>Plan 1634: a property, as Firespitter binds <c>get_part</c> (was a field).</summary>
    public Part part { get; set; }

    /// <summary>Plan 1629: a mod marks the window for a refresh (the head refreshes its own part window [H]).</summary>
    public bool displayDirty { get; set; }

    /// <summary>Plan 1774: the window's rows (none here: the host draws no part window [H]).</summary>
    public List<UIPartActionItem> ListItems { get; } = new List<UIPartActionItem>();

    public void ClearList()
    {
    }

    public bool CreatePartList(bool clearFirst) => true;
}

/// <summary>Plan 1629: the part windows' controller: no stand-in part window is open [H: the head draws its own].</summary>
public partial class UIPartActionController : MonoBehaviour
{
    private static UIPartActionController _instance;

    public static UIPartActionController Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = new GameObject("UIPartActionController").AddComponent<UIPartActionController>();
                // Plan 1634: the stock field prefabs a mod looks up; the variant selector is the one the corpus needs (B9PartSwitch).
                _instance.fieldPrefabs.Add(UIPartActionVariantSelector.PeriapsisPrefab());
            }
            return _instance;
        }
    }

    public List<UIPartActionFieldItem> fieldPrefabs = new List<UIPartActionFieldItem>();

    public UIPartActionWindow GetItem(Part part, bool includeSymmetryCounterparts = false) => null;

    /// <summary>Opens a part's window (a fairing mod reopens it after it changes a field); the head draws its own part window [H].</summary>
    public void SpawnPartActionWindow(Part part)
    {
    }
}

/// <summary>
/// Plan 1774: a part window's resource row (the stock editor's control for one resource of a part). A mod names it in its own code (Procedural Parts'
/// tank switcher reads the type when it sets a tank's resource amounts, and threw a TypeLoadException without it). The host draws no part window here [H].
/// </summary>
public class UIPartActionResourceEditor : UIPartActionFieldItem
{
    /// <summary>
    /// Plan 2365 (slice C): the amount's text. RealFuels' <c>FuelTank.UpdateAmount</c> reads it by name and type (<c>ldfld UIPartActionResourceEditor::resourceAmnt : TMPro.TextMeshProUGUI</c>
    /// per <c>modil</c>; a field declared <c>TMP_Text</c> did not match and still threw "Field not found",
    /// then <c>callvirt TMP_Text::set_text</c> with <c>KSPUtil.LocalizeNumber(..., "F1")</c>). Without the field the method failed to JIT and every
    /// <c>FuelTank.set_amount</c> threw while the tank prefabs loaded.
    /// </summary>
    public TMPro.TextMeshProUGUI resourceAmnt;
}

/// <summary>Plan 1774: a row of a part window (the base of its fields and resource rows) [H: the host draws no part window].</summary>
public class UIPartActionItem : MonoBehaviour
{
}

/// <summary>
/// Plan 2332 (slice D): the part window's thermal readout. RealismOverhaul's type scan reads it (a type that does not load makes Kopernicus's
/// <c>Assembly.GetTypes()</c> throw, and the planet set then does not load). Fields are the ones the realism set names (modsigs); the host draws no
/// part window, so none is set. Base [H].
/// </summary>
public class UIPartActionThermalDisplay : UIPartActionItem
{
    public BasePAWGroup pawGroup;
    public TMPro.TextMeshProUGUI txtConductionExternal;
    public TMPro.TextMeshProUGUI txtConductionInternal;
    public TMPro.TextMeshProUGUI txtGeneration;
    public TMPro.TextMeshProUGUI txtRadiationExternal;
    public TMPro.TextMeshProUGUI txtSkinThermalMass;
    public TMPro.TextMeshProUGUI txtSkinToInternal;
    public TMPro.TextMeshProUGUI txtTemperature;
    public TMPro.TextMeshProUGUI txtTemperatureExternal;
    public TMPro.TextMeshProUGUI txtThermalMass;
}

/// <summary>Plan 1629: one control of a part window (a mod's custom control derives from it).</summary>
public class UIPartActionFieldItem : MonoBehaviour
{
    protected UIPartActionWindow window;
    protected Part part;
    protected PartModule partModule;
    protected UI_Scene scene;
    protected UI_Control control;
    protected BaseField field;

    public virtual void Setup(UIPartActionWindow window, Part part, PartModule partModule, UI_Scene scene, UI_Control control, BaseField field)
    {
        this.window = window;
        this.part = part;
        this.partModule = partModule;
        this.scene = scene;
        this.control = control;
        this.field = field;
    }

    public virtual void SetFieldValue(object value) => field?.SetValue(value, partModule);
}

/// <summary>Plan 1625: the part loader (4 corpus DLLs): the loaded parts list (empty here [H]) and a lookup by name.</summary>
public class PartLoader : LoadingSystem // plan 1638: ModuleManager calls a loading-system member on it (the base-type census; the database case of plan 1636)
{
    private static PartLoader _instance;

    /// <summary>Plan 2124: set while the host loads a part prefab's modules (the real loader is busy compiling parts then); <see cref="IsReady"/> is false meanwhile.</summary>
    public static bool PeriapsisCompiling;

    public override bool IsReady() => !PeriapsisCompiling;

    /// <summary>Plan 1626: made on first ask and filled from the game database's PART nodes (patches applied), one entry per part.</summary>
    public static PartLoader Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = new GameObject("PartLoader").AddComponent<PartLoader>();
                _instance.Fill();
            }
            return _instance;
        }
    }

    /// <summary>Plan 1626 (not a loader literal): drops the instance (a fresh world).</summary>
    public static void ResetForHost() => _instance = null;

    public List<AvailablePart> loadedParts = new List<AvailablePart>();

    /// <summary>
    /// Plan 1626: one entry per PART node: name (dots read as underscores, as the original's part names [P]), title, description, manufacturer, cost,
    /// entry cost, tech, category, size and the node itself; no prefab is built [H].
    /// </summary>
    private void Fill()
    {
        if (Periapsis.ModHost.Native.Game.GameHooks.DatabaseConfigs?.Invoke("PART") is not { } configs)
            return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (url, node) in configs)
        {
            var name = (node.GetValue("name") ?? "").Replace('.', '_');
            if (name.Length == 0 || !seen.Add(name))
                continue;
            var p = new AvailablePart
            {
                name = name,
                title = Text(node.GetValue("title")),
                description = Text(node.GetValue("description")),
                manufacturer = Text(node.GetValue("manufacturer")),
                TechRequired = node.GetValue("TechRequired") ?? "",
                tags = (node.GetValue("tags") ?? "").ToLowerInvariant(),
                partConfig = node,
                partUrl = url,
            };
            if (float.TryParse(node.GetValue("cost"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cost))
                p.cost = cost;
            if (int.TryParse(node.GetValue("entryCost"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var entry))
                p.entryCost = entry;
            if (Enum.TryParse<PartCategories>(node.GetValue("category"), out var category))
                p.category = category;
            foreach (var m in node.GetNodes("MODULE"))
                p.moduleInfos.Add(new AvailablePart.ModuleInfo { moduleName = m.GetValue("name") ?? "" });
            foreach (var r in node.GetNodes("RESOURCE"))
                p.resourceInfos.Add(new AvailablePart.ResourceInfo { resourceName = r.GetValue("name") ?? "" });
            loadedParts.Add(p);
        }
    }

    private static string Text(string s) => s == null ? "" : Periapsis.ModHost.Native.Game.GameHooks.Localize?.Invoke(s) ?? s;

    public static List<AvailablePart> LoadedPartsList => Instance.loadedParts;

    /// <summary>Plan 1901: the loader strips a component type from a part's model (KIS's icon model: its colliders and bodies). Nothing is stripped here [H]: the
    /// icon is drawn from the meshes, which the stripped components do not change.</summary>
    public static void StripComponent<T>(GameObject go, string componentName, bool destroyImmediately) where T : Component
    {
    }

    public static AvailablePart getPartInfoByName(string partName)
    {
        foreach (var p in Instance.loadedParts)
            if (p.name == partName)
                return p;
        return null;
    }
}

namespace Experience
{
    /// <summary>Plan 1625: a crew trait (4 corpus DLLs): its type name and title.</summary>
    public partial class ExperienceTrait
    {
        public string TypeName { get; set; } = "";

        public string Title { get; set; } = "";

        public string Description { get; set; } = "";

        /// <summary>
        /// Plan 2119 (IL of KIS's <c>KIS_Item.Equip</c>): the skills of the trait; KIS compares each one's class name (without <c>Experience.Effects.</c>) with the item's
        /// required skill. The host fills it for a kerbal on EVA from the trait [H: the engineer's repair skill; the install's data does not list a trait's effects].
        /// </summary>
        public List<ExperienceEffect> Effects { get; } = new List<ExperienceEffect>();
    }

    /// <summary>Plan 2119: the base of a trait's skill (the subclasses in <c>Experience.Effects</c>).</summary>
    public partial class ExperienceEffect
    {
    }
}

/// <summary>A named surface place (empty).</summary>
public class PQSSurfaceObject : MonoBehaviour
{
    /// <summary>Plan 1628: a property, as DMagic and SCANsat bind it (was a field: SCANsat's UI start-up failed on the missing getter).</summary>
    public string SurfaceObjectName { get; set; } = "";
}

/// <summary>Plan 1628: a terrain quad (type only; the stand-in builds no terrain).</summary>
public partial class PQ : MonoBehaviour
{
}

/// <summary>Plan 1628: a terrain modifier (SCANsat derives one). The stand-in terrain never builds quads, so its hooks are never called [H].</summary>
public partial class PQSMod : MonoBehaviour
{
    public PQS sphere;
    public int order;
    public bool modEnabled = true;
    public bool requirementsSet;

    public virtual void OnSetup()
    {
    }

    public virtual void OnSphereActive()
    {
    }

    public virtual void OnSphereInactive()
    {
    }

    public virtual void OnQuadPreBuild(PQ quad)
    {
    }

    public virtual void OnQuadBuilt(PQ quad)
    {
    }
}

/// <summary>
/// Plan 1628: a body's scaled-space fader (SCANsat reads its renderer). Plan 1798: the renderer is made on the first read, when the body has a
/// scaled-space colour map (<see cref="PeriapsisMainTexture"/>): a mesh renderer whose material's main texture is that map. Nothing is drawn through it.
/// </summary>
public partial class ScaledSpaceFader : MonoBehaviour
{
    /// <summary>Plan 1811: the stand-in shader name of a body's scaled-space material (a colour map, no parallax).</summary>
    public const string ScaledShaderName = "Periapsis/Scaled Body";

    private Func<UnityEngine.Texture2D> _periapsisMainTexture;

    /// <summary>
    /// Plan 1798: the body's scaled-space colour map (null: the body has none, and the renderer stays null). Giving the map makes the renderer
    /// (plan 1966: at once, because the renderer is a field now: SCANsat reads <c>r</c> with a field load, and a property of that name threw
    /// MissingFieldException when its overlay was destroyed).
    /// </summary>
    public Func<UnityEngine.Texture2D> PeriapsisMainTexture
    {
        get => _periapsisMainTexture;
        set
        {
            _periapsisMainTexture = value;
            MakeRenderer();
        }
    }

    /// <summary>Plan 1884: the members Kopernicus's scaled-version loader and its shared fader set (the body, the fade range, the shader property's name and the global fade multiplier; kept, nothing fades here [H]).</summary>
    public CelestialBody celestialBody;
    public float fadeStart;
    public float fadeEnd;
    public string floatName = "";
    public static double faderMult = 1.0;

    /// <summary>Plan 1884: the body's angular size in view (Kopernicus's shared fader asks it; zero here: nothing is drawn [H]).</summary>
    public static float GetAngularSize(UnityEngine.Transform transform, UnityEngine.Renderer renderer, UnityEngine.Camera camera) => 0f;

    /// <summary>The body's scaled-space renderer (a field, as the original's is; made by <c>PeriapsisMainTexture</c>, null with no map).</summary>
    public UnityEngine.Renderer r;

    private void MakeRenderer()
    {
        if (r == null && _periapsisMainTexture?.Invoke() is { } texture)
        {
            var renderer = gameObject.AddComponent<UnityEngine.MeshRenderer>();
            // Plan 1811: every material the engine hands out has a shader (a mod reads material.shader.name, as SCANsat's visual map does before it
            // takes the colour map). No shader library exists here, so the body's material gets a named stand-in shader that is not a parallax one.
            renderer.sharedMaterial = new UnityEngine.Material(UnityEngine.Shader.Find(ScaledShaderName)) { name = texture.name, mainTexture = texture };
            r = renderer;
        }
    }
}

/// <summary>Plan 1628: resource helpers (SCANsat).</summary>
public static class ResourceUtilities
{
    /// <summary>The vessel's altitude over the ground [H: over the sea-level sphere, as the stand-in terrain].</summary>
    public static double GetAltitude(Vessel v) => v == null ? 0.0 : v.altitude;
}

/// <summary>The flight scene's globals: bodies, vessels, the active vessel.</summary>
public partial class FlightGlobals : MonoBehaviour
{
    private static FlightGlobals _fetch;

    public static bool ready;
    public static CelestialBody currentMainBody;

    public List<CelestialBody> bodies = new List<CelestialBody>();
    public List<Vessel> vessels = new List<Vessel>();
    public Vessel activeVessel;

    /// <summary>
    /// Plan 1861: the up direction at a position (Kopernicus's star patch calls it each frame). The stand-in has its bodies at the origin, so the up is the
    /// position's own direction; a position at the origin gets +Y [H].
    /// </summary>
    public static Vector3d getUpAxis(Vector3d position) => position.magnitude > 1e-12 ? position.normalized : new Vector3d(0, 1, 0);

    /// <summary>The instance (created on first use; the host fills it).</summary>
    public static FlightGlobals fetch
    {
        get
        {
            if (_fetch == null)
                _fetch = new GameObject("FlightGlobals").AddComponent<FlightGlobals>();
            return _fetch;
        }
    }

    /// <summary>
    /// Drops the instance (a fresh compatibility world). Plan 2004: the current body goes too. A fresh game has none until a flight sets one, and a
    /// body an earlier world left here made the new world's placeholder vessel start with a body (the stand-in test that asserts none failed in a
    /// suite run after a class that mirrored a body or set it without restoring it).
    /// </summary>
    public static void ResetForHost()
    {
        _fetch = null;
        currentMainBody = null;
    }

    public static Vessel ActiveVessel => fetch.activeVessel;

    /// <summary>Plan 1628: a mod asks to switch vessels (SCANsat's map). The head owns the active vessel: refused [H: false].</summary>
    public static bool SetActiveVessel(Vessel v) => false;

    public static List<CelestialBody> Bodies => fetch.bodies;

    public static List<Vessel> Vessels => fetch.vessels;

    public static List<Vessel> VesselsLoaded => fetch.vessels.FindAll(v => v.loaded);

    public static List<Vessel> VesselsUnloaded => fetch.vessels.FindAll(v => !v.loaded);

    public ITargetable VesselTarget => null;

    /// <summary>Plan 1837: the body with this name (stock: null when none has it). Read from the sim's bodies, so it is the same body the flight shows.</summary>
    public static CelestialBody GetBodyByName(string name) => fetch.bodies.Find(b => b != null && b.bodyName == name);

    /// <summary>Plan 1617: the body marked home (the mirror marks the session's), else the first that orbits something [H], else the first.</summary>
    public static CelestialBody GetHomeBody()
    {
        foreach (var b in fetch.bodies)
            if (b.isHomeWorld)
                return b;
        foreach (var b in fetch.bodies)
            if (b.orbit.referenceBody != null)
                return b;
        return fetch.bodies.Count > 0 ? fetch.bodies[0] : null;
    }

    /// <summary>Plan 1617: a point's height above <paramref name="body"/>'s sea level (the archived reference's static helper).</summary>
    public static double getAltitudeAtPos(Vector3d position, CelestialBody body) => body == null ? 0.0 : body.GetAltitude(position);

    public static Part GetPartUpwardsCached(GameObject go) => Part.FromGO(go);
}

/// <summary>The current game.</summary>
public partial class Game
{
    /// <summary>
    /// Removes the saved scenario modules of a type from the game's proto scenarios. The host keeps no proto scenario list, so none is removed and
    /// it reports false (the stock answer when the type is not in the save) [H].
    /// </summary>
    public bool RemoveProtoScenarioModule(Type type) => false;

    /// <summary>Game modes. Values <c>[H]</c>.</summary>
    public enum Modes
    {
        SANDBOX = 0,
        CAREER = 1,
        SCENARIOS = 2,
        SCENARIO_NON_RESUMABLE = 3,
        SCIENCE_SANDBOX = 4,
        MISSION = 5,
        MISSION_BUILDER = 6,
    }

    public Modes Mode = Modes.SANDBOX;
    public GameParameters Parameters = new GameParameters();
    public string Title = "";
}

/// <summary>Difficulty settings.</summary>
public partial class GameParameters
{
    /// <summary>Plan 1626: career settings (3 corpus DLLs read <c>Career</c>): the normal preset's multipliers 1 and the stock tree [P].</summary>
    public class CareerParams
    {
        public float ScienceGainMultiplier = 1f;
        public float FundsGainMultiplier = 1f;
        public float RepGainMultiplier = 1f;
        public string TechTreeUrl = "GameData/Squad/Resources/TechTree.cfg";

        /// <summary>Plan 1629: the normal preset's starting values [P] and funds-loss multiplier.</summary>
        public float StartingFunds = 25000f;
        public float StartingScience;
        public float StartingReputation;
        public float FundsLossMultiplier = 1f;
    }

    /// <summary>Plan 1626: flight settings (2 corpus DLLs): what the normal preset allows [P].</summary>
    public class FlightParams
    {
        public bool CanQuickSave = true;
        public bool CanQuickLoad = true;

        /// <summary>Plan 2123: autosaving in flight (a mod switches it off while it waits for a click, KAS's linking mode) [P: on in the normal preset; nothing here saves because of it].</summary>
        public bool CanAutoSave = true;

        /// <summary>Plan 1628: switching to a vessel beyond the loaded range (SCANsat) [P: allowed in the normal preset].</summary>
        public bool CanSwitchVesselsFar = true;
        public bool CanEVA = true;
        public bool CanRestart = true;
        public bool CanLeaveToEditor = true;
        public bool CanLeaveToTrackingStation = true;
        public bool CanLeaveToSpaceCenter = true;
        public bool CanLeaveToMainMenu = true;
    }

    public CareerParams Career = new CareerParams();

    public FlightParams Flight = new FlightParams();

    /// <summary>Plan 1622: difficulty settings (SystemHeat reads the re-entry heating scale). The normal preset's value 1 [P].</summary>
    public partial class DifficultyParams
    {
        public float ReentryHeatScale = 1f;

        /// <summary>Plan 1629: whether a researched node's parts need no entry purchase [P: off in the normal preset].</summary>
        public bool BypassEntryPurchaseAfterResearch;
    }

    public DifficultyParams Difficulty = new DifficultyParams();
}

/// <summary>The loaded scene and the current game.</summary>
public class HighLogic : MonoBehaviour
{
    public static bool LoadedSceneIsFlight = true;
    public static bool LoadedSceneIsEditor;
    public static bool LoadedSceneIsGame = true;
    public static bool LoadedSceneHasPlanetarium = true;
    public static GameScenes LoadedScene = GameScenes.FLIGHT;

    private static Game _currentGame = new Game();

    public static Game CurrentGame
    {
        get => _currentGame;
        set
        {
            _currentGame = value;
            if (fetch != null)
                fetch.currentGame = value;
        }
    }

    /// <summary>The current game as an instance field of <see cref="fetch"/> (modsigs: <c>HighLogic::currentGame</c>, read by the background-simulation mod); kept equal to <see cref="CurrentGame"/>.</summary>
    public Game currentGame = _currentGame;

    /// <summary>Plan 1617: the game's GUI skin a mod copies its styles from (a static property, modsigs: <c>get_Skin</c>). The stand-in skin's styles carry names only.</summary>
    public static UnityEngine.GUISkin Skin { get; set; } = new UnityEngine.GUISkin();

    /// <summary>Plan 1624: the dialog skin (5 corpus DLLs; a static property): the default skin of <see cref="UISkinManager"/> [H].</summary>
    public static UISkinDef UISkin => UISkinManager.defaultSkin;

    /// <summary>Plan 1624: the current game's save folder name (3 corpus DLLs).</summary>
    public static string SaveFolder => Periapsis.ModHost.Native.Game.GameHooks.SaveFolder;

    /// <summary>
    /// Plan 1757: the singleton a mod reads as a static <em>field</em> (<c>ldsfld HighLogic.fetch</c>: TweakScale's flight code read it every frame, and each read
    /// threw, logging a trace a frame). Made last, after the statics the object's constructor reads.
    /// </summary>
    public static HighLogic fetch = new UnityEngine.GameObject("HighLogic").AddComponent<HighLogic>();

    /// <summary>Plan 1757: the save folder's name as a static field (<c>ldsfld HighLogic.GameSaveFolder</c>, read by TweakScale's flight code every frame). Empty until a game is named.</summary>
    public static string GameSaveFolder = "";
}

/// <summary>Plan 1624: the planetarium camera (a type the map view names; nothing is drawn).</summary>
public partial class PlanetariumCamera : UnityEngine.MonoBehaviour
{
    public static PlanetariumCamera fetch { get; set; } // plan 1820: the host makes it (NativeWorld), as it makes Planetarium.fetch

    /// <summary>
    /// Plan 1930: the map's camera. In the map view the game's is never null; KerbalAlarmClock's node buttons (OnGUI) project a point through it, and
    /// a null here threw a NullReferenceException each frame until the type was muted (plan 1930's map run). The layer makes one at the origin: the
    /// map's own pose is not modelled, so the buttons' screen positions are not the game's.
    /// </summary>
    public static UnityEngine.Camera Camera => _mapCamera ??= new UnityEngine.Camera();

    private static UnityEngine.Camera _mapCamera;

    public float Distance { get; set; } = 1000f;

    /// <summary>Plan 1837: the nearest the map camera may zoom (stock: a field). Kopernicus's FixZooming sets it from the body's maxZoom or 10; nothing of ours reads it.</summary>
    public float minDistance = 10f;

    /// <summary>
    /// Plan 1842: the map's objects a mod can target (stock: the list the map view fills with every body, vessel and node). Ours holds one map object
    /// per sim body, in the sim's order: the bodies present when the camera is made, then each body <see cref="AddBodyTarget"/> is given. It must stay a
    /// field, because Kopernicus reads it as one (a property was a MissingFieldException). Kopernicus's FixZooming takes
    /// <c>targets[(IndexOf(target) + 1) % targets.Count]</c>, so an empty list threw DivideByZeroException each frame until it muted (plan 1837).
    /// </summary>
    public List<MapObject> targets = BodyTargets();

    /// <summary>Plan 1842: the map objects of the sim's bodies now, in the sim's order (none when no body exists yet).</summary>
    private static List<MapObject> BodyTargets()
    {
        var list = new List<MapObject>();
        if (FlightGlobals.fetch?.bodies is { } bodies)
            foreach (var body in bodies)
                if (body != null)
                    list.Add(body.MapObject);
        return list;
    }

    /// <summary>Plan 1842: adds a body's map object to <see cref="targets"/> once (the head's <c>Body(name)</c> calls it for a body made after the camera).</summary>
    public void AddBodyTarget(CelestialBody body)
    {
        if (body != null && !targets.Contains(body.MapObject))
            targets.Add(body.MapObject);
    }

    private Transform _cameraTransform;

    /// <summary>Plan 1837: the map camera's transform (Kopernicus's StarLightSwitcher reads its position every frame). Stock: the camera object's. Ours has no
    /// map camera drawn, so it is an identity transform on a hidden object, created on first use [H].</summary>
    public Transform GetCameraTransform()
    {
        if (_cameraTransform == null)
            _cameraTransform = new GameObject("PlanetariumCamera").transform;
        return _cameraTransform;
    }

    /// <summary>Plan 1626: what the map camera looks at (SCANsat): the active vessel's object when asked [H: the head's map focus is not mirrored].</summary>
    public MapObject target;
}

/// <summary>
/// Plan 1624: the map view (5 corpus DLLs). <see cref="MapIsEnabled"/> reads the head's map state (<c>GameHooks.MapViewOpen</c>); entering or leaving it
/// from a mod does nothing yet [H]. Members are static properties as the census names them (<c>get_MapIsEnabled</c>, <c>get_MapCamera</c>).
/// </summary>
public partial class MapView : UnityEngine.MonoBehaviour
{
    public static MapView fetch { get; internal set; }

    /// <summary>Plan 1837: the longest 3D line the map draws (stock: a static setting; Kopernicus's force-3D fix writes it). Nothing is drawn here, so the value
    /// is kept as set [H: 1000, a plausible default].</summary>
    public static float max3DlineDrawDist = 1000f;

    /// <summary>Plan 1837: a mod's write is accepted and does nothing yet (the head owns the map state) [H].</summary>
    public static bool MapIsEnabled
    {
        get => Periapsis.ModHost.Native.Game.GameHooks.MapViewOpen;
        set { }
    }

    public static PlanetariumCamera MapCamera => PlanetariumCamera.fetch ??= new UnityEngine.GameObject("PlanetariumCamera").AddComponent<PlanetariumCamera>();

    public static void EnterMapView()
    {
    }

    public static void ExitMapView()
    {
    }
}

namespace KSP.UI.Screens
{
    /// <summary>A part's stage icon (empty).</summary>
    public partial class ProtoStageIcon
    {
        /// <summary>Plan 1634 (DMagic): tints the icon (kept; the head draws its own staging stack).</summary>
        public void SetIconColor(UnityEngine.Color color) => PeriapsisColor = color;

        public UnityEngine.Color PeriapsisColor { get; private set; } = UnityEngine.Color.white;
    }
}
