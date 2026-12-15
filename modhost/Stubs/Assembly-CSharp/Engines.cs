// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using Periapsis.ModHost.Native.Game;
using UnityEngine;

// Plan 1621 (ADR-020): the stock engine and reaction-control module names that mod DLLs subclass or read (the load census of plan 1620: ModuleEngines
// in 10 DLLs, ModuleEnginesFX 7, MultiModeEngine 6, ModuleRCSFX 4, ModuleRCS 3, Propellant 4). Every member is one a corpus DLL references (modsigs),
// with that signature. The rule is our sim's engine rule (sim/Craft/DemoEngineModule.cs: full mass flow F / (Isp(0) g0), thrust = flow g0 Isp(p),
// propellant i drawn at flow ratio_i / sum(ratio density) units a second) [P: the archived modder reference names the fields; how they combine is ours].
// The stand-ins do not draw resources unless GameHooks.EnginesDrawResources is set: in a flight our sim's engine burns the propellant, and the stand-in
// reports the same numbers to the mod (currentRequirement, finalThrust, realIsp).

/// <summary>What kind of engine a module is. Values <c>[P]</c> (the archived reference's order).</summary>
public enum EngineType
{
    Generic = 0,
    SolidBooster = 1,
    LiquidFuel = 2,
    Piston = 3,
    Turbine = 4,
    ScramJet = 5,
    Electric = 6,
    Nuclear = 7,
    MonoProp = 8,
}

/// <summary>One propellant of an engine: a resource and its volume ratio.</summary>
public partial class Propellant
{
    public string name = "";
    public string displayName = "";
    public int id;
    public float ratio = 1f;
    public bool ignoreForIsp;
    public bool drawStackGauge;
    public double minResToLeave;
    /// <summary>Units a second the engine draws now (our rule: mass flow x ratio / sum(ratio x density)).</summary>
    public double currentRequirement;
    public double currentAmount;
    /// <summary>Plan 1642: a property, as the autopilot mod binds it (<c>get_totalResourceAvailable</c>).</summary>
    public double totalResourceAvailable { get; set; }
    public double totalResourceCapacity;

    public PartResourceDefinition resourceDef => PartResourceLibrary.Instance.GetDefinition(name);

    public void Load(ConfigNode node)
    {
        if (node == null)
            return;
        name = node.GetValue("name") ?? name;
        displayName = name;
        id = name.GetHashCode();
        if (float.TryParse(node.GetValue("ratio"), NumberStyles.Float, CultureInfo.InvariantCulture, out var r))
            ratio = r;
        ignoreForIsp = string.Equals(node.GetValue("ignoreForIsp"), "true", StringComparison.OrdinalIgnoreCase);
        drawStackGauge = string.Equals(node.GetValue("DrawGauge"), "true", StringComparison.OrdinalIgnoreCase);
        if (double.TryParse(node.GetValue("minResToLeave"), NumberStyles.Float, CultureInfo.InvariantCulture, out var m))
            minResToLeave = m;
    }

    public void Save(ConfigNode node)
    {
        node.AddValue("name", name);
        node.AddValue("ratio", ratio.ToString("R", CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// Plan 1621: an engine. Loaded from its MODULE node (the <c>[KSPField]</c>s, <c>atmosphereCurve</c>, the <c>PROPELLANT</c> nodes); each physics tick it
/// works out the throttle it runs at (the vessel's main throttle, the thrust limiter), the mass flow, the Isp at the vessel's pressure, the thrust, and
/// what each propellant draws. A mod may rewrite <see cref="maxThrust"/>, <see cref="atmosphereCurve"/>, <see cref="maxFuelFlow"/> or a propellant's ratio
/// between ticks (Near Future Propulsion's variable-Isp engine does): the next tick uses them.
/// <para>
/// Plan 2332 (slice D): the engine module is an <see cref="IModuleInfo"/> (the stock base class is; RealFuels' <c>ModuleEnginesRF</c> does not
/// implement the panel members itself, so they come from here). Without them the subclass fails to load ("Method 'GetDrawModulePanelCallback' ...
/// does not have an implementation") and Kopernicus's type scan fails with it.
/// </para>
/// </summary>
public partial class ModuleEngines : PartModule, IEngineStatus, IModuleInfo
{
    /// <summary>The engine's part-information title (values [H]).</summary>
    public virtual string GetModuleTitle() => "Engine";

    /// <summary>The engine's part-information panel: none here (the host draws its own part information).</summary>
    public virtual Callback<Rect> GetDrawModulePanelCallback() => null;

    [KSPField]
    public string engineID = "Engine"; // [H] default

    /// <summary>Plan 1629: the engine's name as a status source (its id [P]); B9's throttle animation finds its engine through it.</summary>
    public string engineName => engineID;
    [KSPField]
    public float maxThrust;
    [KSPField]
    public float minThrust;
    [KSPField]
    public float heatProduction;
    [KSPField]
    public string thrustVectorTransformName = "thrustTransform"; // [P] the name most stock parts use
    [KSPField]
    public bool throttleLocked;
    [KSPField]
    public bool allowShutdown = true;
    [KSPField]
    public bool allowRestart = true;
    [KSPField]
    public float engineAccelerationSpeed;
    [KSPField]
    public float engineDecelerationSpeed;
    [KSPField(isPersistant = true)]
    public bool EngineIgnited;
    [KSPField(isPersistant = true)]
    public bool engineShutdown;
    [KSPField(isPersistant = true)]
    public bool manuallyOverridden;
    [KSPField(isPersistant = true)]
    public float thrustPercentage = 100f;
    [KSPField]
    public FloatCurve atmosphereCurve = new FloatCurve();
    /// <summary>Plan 1638: the fuel flow readout field (Firespitter's menu cleaner hides it by this name) [C: the name; the value is not kept up].</summary>
    [KSPField(guiName = "Fuel Flow")] // not shown: our engine readouts are the head's own [H]
    public float fuelFlowGui;

    public bool flameout;
    public float currentThrottle;
    public float requestedThrottle;
    [KSPField(guiName = "Thrust")] // plan 1638: readout fields a mod hides by name (Firespitter's menu cleaner: "realIsp" was a miss) [C: the names]
    public float finalThrust;
    [KSPField(guiName = "Specific Impulse")]
    public float realIsp;
    [KSPField(guiName = "Status")]
    public string status = "Nominal";
    [KSPField(guiName = "")]
    public string statusL2 = "";
    /// <summary>Full mass flow, t/s: <c>maxThrust / (g Isp(0))</c>.</summary>
    public float maxFuelFlow;
    /// <summary>The standard gravity the engine equation uses (9.80665 m/s2) [P].</summary>
    public float g = 9.80665f;
    public EngineType engineType = EngineType.LiquidFuel;
    public List<Propellant> propellants = new List<Propellant>();
    public List<Transform> thrustTransforms = new List<Transform>();

    private float _flowFor = float.NaN;
    private float _ispFor = float.NaN;
    private float _flowSet = float.NaN;

    public bool isOperational => EngineIgnited && !flameout;

    public bool getIgnitionState => EngineIgnited;

    public bool getFlameoutState => flameout;

    /// <summary>The throttle the engine was last asked for [H: the requested, not the spooled, value].</summary>
    public float throttleSetting => requestedThrottle;

    /// <summary>Thrust now over the most it can give.</summary>
    public float normalizedOutput => maxThrust > 0f ? finalThrust / maxThrust : 0f;

    public float normalizedThrustOutput => normalizedOutput;

    public override void OnLoad(ConfigNode node)
    {
        if (node == null)
            return;
        if (node.GetValue("EngineType") is string type && Enum.TryParse<EngineType>(type, true, out var t))
            engineType = t;
        var props = node.GetNodes("PROPELLANT");
        if (props.Length > 0)
        {
            propellants.Clear();
            foreach (var p in props)
            {
                var prop = new Propellant();
                prop.Load(p);
                propellants.Add(prop);
            }
        }
        RefreshFlow();
    }

    public override void OnStart(StartState state)
    {
        thrustTransforms.Clear();
        if (part != null)
            thrustTransforms.AddRange(part.FindModelTransforms(thrustVectorTransformName));
        // Plan 1659: one share of the thrust per nozzle transform, equal [P: the original splits it evenly when the config names no multipliers]. The
        // flight engineer's engine simulation reads the two lists side by side and built no engine with this one empty.
        thrustTransformMultipliers.Clear();
        foreach (var _ in thrustTransforms)
            thrustTransformMultipliers.Add(1f / thrustTransforms.Count);
        RefreshFlow();
    }

    /// <summary>Recomputes the full mass flow when the thrust or vacuum Isp changed, unless a mod wrote the flow itself since [H].</summary>
    private void RefreshFlow()
    {
        var isp = atmosphereCurve.Evaluate(0f);
        var external = !float.IsNaN(_flowSet) && Math.Abs(maxFuelFlow - _flowSet) > 1e-12f;
        if (!external && (Math.Abs(maxThrust - _flowFor) > 1e-9f || Math.Abs(isp - _ispFor) > 1e-9f || float.IsNaN(_flowFor)))
            maxFuelFlow = isp > 0f && g > 0f ? maxThrust / (g * isp) : 0f;
        _flowFor = maxThrust;
        _ispFor = isp;
        _flowSet = maxFuelFlow;
    }

    public virtual bool CanStart() => allowRestart || !engineShutdown;

    // Plan 1638: both are the engine's events by these names (Firespitter's hand crank and menu cleaner look them up: "Activate" was a miss) [C: the names].
    [KSPEvent(guiName = "Activate Engine")] // not shown: the head's own engine buttons act on the engine [H]
    public virtual void Activate()
    {
        if (!CanStart())
            return;
        EngineIgnited = true;
        engineShutdown = false;
        flameout = false;
    }

    [KSPEvent(guiName = "Shutdown Engine")]
    public virtual void Shutdown()
    {
        EngineIgnited = false;
        engineShutdown = true;
        currentThrottle = 0f;
        finalThrust = 0f;
    }

    /// <summary>One physics tick: throttle, flow, Isp, thrust and propellant draw (our sim's engine rule).</summary>
    public virtual void FixedUpdate()
    {
        RefreshFlow();
        var dt = TimeWarp.fixedDeltaTime > 0f ? TimeWarp.fixedDeltaTime : 0.02f;
        requestedThrottle = !isOperational ? 0f : throttleLocked ? 1f : Mathf.Clamp01(vessel?.ctrlState?.mainThrottle ?? 0f);
        // Spool: an acceleration speed of 0 is instant [P]; otherwise the throttle moves at that rate a second [H].
        var target = requestedThrottle;
        if (target > currentThrottle && engineAccelerationSpeed > 0f)
            currentThrottle = Math.Min(target, currentThrottle + engineAccelerationSpeed * dt);
        else if (target < currentThrottle && engineDecelerationSpeed > 0f)
            currentThrottle = Math.Max(target, currentThrottle - engineDecelerationSpeed * dt);
        else
            currentThrottle = target;
        var limit = Mathf.Clamp01(thrustPercentage / 100f);
        var thrustShare = maxThrust > 0f ? (minThrust + (maxThrust - minThrust) * currentThrottle * limit) / maxThrust : 0f;
        if (currentThrottle <= 0f)
            thrustShare = 0f;
        var flow = maxFuelFlow * thrustShare; // t/s
        var pressureAtm = (float)((vessel?.staticPressurekPa ?? 0.0) / 101.325);
        realIsp = atmosphereCurve.Evaluate(pressureAtm);
        finalThrust = flow * g * realIsp;
        double massPerUnitSum = 0;
        foreach (var p in propellants)
            massPerUnitSum += p.ratio * (p.resourceDef?.density ?? 0f);
        foreach (var p in propellants)
        {
            p.currentRequirement = massPerUnitSum > 0 ? flow * p.ratio / massPerUnitSum : 0;
            if (GameHooks.EnginesDrawResources && part != null && p.currentRequirement > 0)
                p.currentAmount = part.RequestResource(p.name, p.currentRequirement * dt);
        }
    }
}

/// <summary>Plan 1621: an engine with named effects (the names are kept; nothing is drawn).</summary>
public class ModuleEnginesFX : ModuleEngines
{
    // Plan 1631: the defaults are the group names, as the corpus's engines with EFFECTS groups of these names set no effect name field (B9's jet pods:
    // groups running, power, engage, disengage, flameout and no *EffectName value) [P]. The direct-throttle and spool names default to none [H].
    [KSPField]
    public string runningEffectName = "running";
    [KSPField]
    public string powerEffectName = "power";
    [KSPField]
    public string directThrottleEffectName = "";
    [KSPField]
    public string spoolEffectName = "";
    [KSPField]
    public string engageEffectName = "engage";
    [KSPField]
    public string disengageEffectName = "disengage";
    [KSPField]
    public string flameoutEffectName = "flameout";

    private bool _wasIgnited;
    private bool _wasFlameout;

    /// <summary>
    /// Plan 1631: after the engine rule, the part's effect events: engage and disengage when the ignition changes, flameout when it starts, and every
    /// tick running and power at the thrust share (final thrust over max thrust), direct throttle and spool at the throttle [H: which value each event
    /// carries].
    /// </summary>
    public override void FixedUpdate()
    {
        base.FixedUpdate();
        if (part == null)
            return;
        if (EngineIgnited != _wasIgnited)
            part.Effect(EngineIgnited ? engageEffectName : disengageEffectName, 1f);
        if (flameout && !_wasFlameout)
            part.Effect(flameoutEffectName, 1f);
        _wasIgnited = EngineIgnited;
        _wasFlameout = flameout;
        var power = isOperational ? normalizedOutput : 0f;
        part.Effect(runningEffectName, power);
        part.Effect(powerEffectName, power);
        if (directThrottleEffectName.Length > 0)
            part.Effect(directThrottleEffectName, isOperational ? requestedThrottle : 0f);
        if (spoolEffectName.Length > 0)
            part.Effect(spoolEffectName, currentThrottle);
    }
}

/// <summary>Plan 1621: two engine modules of one part, one running at a time, chosen by <c>engineID</c>.</summary>
public class MultiModeEngine : PartModule
{
    [KSPField]
    public string primaryEngineID = "";
    [KSPField]
    public string secondaryEngineID = "";
    [KSPField]
    public string primaryEngineModeDisplayName = "";
    [KSPField]
    public string secondaryEngineModeDisplayName = "";
    [KSPField(isPersistant = true)]
    public bool runningPrimary = true;
    [KSPField(guiActive = true)]
    public string mode = "";

    private ModuleEnginesFX _primary;
    private ModuleEnginesFX _secondary;

    public ModuleEnginesFX PrimaryEngine => _primary ??= Find(primaryEngineID);

    public ModuleEnginesFX SecondaryEngine => _secondary ??= Find(secondaryEngineID);

    private ModuleEngines Running => runningPrimary ? PrimaryEngine : SecondaryEngine;

    /// <summary>Plan 1622 (not a loader literal): the engine of the mode that runs (the host lights only it).</summary>
    public ModuleEngines PeriapsisRunning => Running;

    public bool isOperational => Running != null && Running.isOperational;

    public float throttleSetting => Running?.throttleSetting ?? 0f;

    private ModuleEnginesFX Find(string id)
    {
        if (part == null)
            return null;
        foreach (var m in part.Modules)
            if (m is ModuleEnginesFX e && e.engineID == id)
                return e;
        return null;
    }

    public override void OnStart(StartState state) => mode = runningPrimary ? primaryEngineID : secondaryEngineID;

    /// <summary>Plan 2112: the mode our sim runs (the craft's saved choice, the player's switch), set without lighting or shutting anything: the host's ignition sync lights the running mode's engine [H].</summary>
    public void PeriapsisSetMode(bool primary)
    {
        if (runningPrimary == primary)
            return;
        runningPrimary = primary;
        mode = primary ? primaryEngineID : secondaryEngineID;
    }

    public void SetPrimary(bool calledByPlayer) => Switch(true);

    public void SetSecondary(bool calledByPlayer) => Switch(false);

    private void Switch(bool primary)
    {
        if (runningPrimary == primary)
            return;
        var from = Running;
        var wasOn = from != null && from.EngineIgnited;
        from?.Shutdown();
        runningPrimary = primary;
        mode = primary ? primaryEngineID : secondaryEngineID;
        if (wasOn)
            Running?.Activate();
    }
}

/// <summary>
/// Plan 1621: a reaction-control block. Loaded from its MODULE node; <see cref="thrusterTransforms"/> are the model's transforms of
/// <see cref="thrusterTransformName"/>, and <see cref="thrustForces"/> holds one force (kN) per transform. Our sim's RCS is not mirrored into the stand-in
/// yet, so the forces stay 0 [H].
/// </summary>
public partial class ModuleRCS : PartModule
{
    [KSPField]
    public float thrusterPower = 1f;
    [KSPField]
    public string thrusterTransformName = "RCSthruster";
    [KSPField]
    public string resourceName = "MonoPropellant";
    [KSPField(isPersistant = true)]
    public bool rcsEnabled = true;
    [KSPField]
    public FloatCurve atmosphereCurve = new FloatCurve();

    public List<Propellant> propellants = new List<Propellant>();
    public List<Transform> thrusterTransforms = new List<Transform>();
    public float[] thrustForces = new float[0];

    public override void OnLoad(ConfigNode node)
    {
        var props = node?.GetNodes("PROPELLANT") ?? new ConfigNode[0];
        propellants.Clear();
        foreach (var p in props)
        {
            var prop = new Propellant();
            prop.Load(p);
            propellants.Add(prop);
        }
        if (propellants.Count == 0)
            // Plan 1686: with its id, as a loaded propellant has one (a stage simulation looks the density up by it; id 0 found nothing and threw).
            propellants.Add(new Propellant { name = resourceName, displayName = resourceName, ratio = 1f, id = resourceName.GetHashCode() });
    }

    public override void OnStart(StartState state)
    {
        thrusterTransforms.Clear();
        if (part != null)
            thrusterTransforms.AddRange(part.FindModelTransforms(thrusterTransformName));
        thrustForces = new float[thrusterTransforms.Count];
    }

    /// <summary>Plan 2367: the definitions of the propellants this block burns (RealFuels' <c>ClearRCSPropellants</c> clears and refills its list from them).</summary>
    public List<PartResourceDefinition> GetConsumedResources()
    {
        var defs = new List<PartResourceDefinition>();
        foreach (var p in propellants)
            if (p.resourceDef is { } def)
                defs.Add(def);
        return defs;
    }
}

/// <summary>Plan 1621: a reaction-control block with a named effect.</summary>
public class ModuleRCSFX : ModuleRCS
{
    [KSPField]
    public string runningEffectName = "";
}
