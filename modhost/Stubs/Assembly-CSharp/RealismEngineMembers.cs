// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Linq;
using UnityEngine;

// Plan 2332 slice E1 (ADR-020): the engine, fuel-side and event members the realism set's RealFuels, SolverEngines and RealismOverhaul DLLs bind to
// (the census of plan 1620 over the realism copy: every name here is a reference one of those DLLs makes, with that signature). Each is a partial of
// the class that already exists, so the census row says what is still missing. Values that the sim has no rule for are neutral [H]; a value the sim
// does have is the sim's (TimeWarping reads the time warp, the spool and the flow stay in ModuleEngines.FixedUpdate).

public partial class ModuleEngines
{
    // ---- engine state and throttle, as the fuel mod and the solver read them -------------------------------------------------------------

    /// <summary>Throttle is set per engine, not for the whole part group [H: the default is off].</summary>
    public bool independentThrottle;

    /// <summary>The throttle the independent throttle is held at, percent [H].</summary>
    public float independentThrottlePercentage = 100f;

    /// <summary>How fast the throttle follows the request, a second [H: the default is instant].</summary>
    public float throttleResponseRate = 1f;

    /// <summary>The throttle an engine must reach to ignite [H: the stock default is one tenth].</summary>
    public float ignitionThreshold = 0.1f;

    /// <summary>The fraction of the throttle at which an engine has started [H].</summary>
    public float throttleStartedMult = 1f;

    /// <summary>The throttle multiplier of the startup sequence [H].</summary>
    public float throttleStartupMult = 1f;

    /// <summary>The throttle multiplier applied to the ignition level [H].</summary>
    public float throttleIgniteLevelMult = 1f;

    /// <summary>Whether a shielded engine may be activated [H].</summary>
    public bool shieldedCanActivate;

    /// <summary>Whether the engine stops underwater (never, the layer has no water) [H].</summary>
    public bool disableUnderwater;

    /// <summary>Mach-number terms of the thrust curve (a mod sets them; the sim reads none) [H].</summary>
    public float machLimit;

    public float machHeatMult;

    /// <summary>The thrust-curve readout a mod sets, 0 to 1 [H]. Plan 2365: a <c>[KSPField]</c> readout (label [H]), as <c>ModuleEnginesRF.Start</c> sets
    /// <c>Fields["thrustCurveDisplay"].guiActive</c>: without the attribute the lookup was null and Start threw at <c>BaseField::set_guiActive</c> on every
    /// engine (13 times in the lander run), after the <c>propellantReqMet</c> fix.</summary>
    [KSPField(guiName = "Thrust Curve", guiUnits = "%", guiFormat = "F0")]
    public float thrustCurveDisplay;

    /// <summary>The mixture density of the propellants, set by the fuel mod [H].</summary>
    public float mixtureDensity;

    public double mixtureDensityRecip;

    /// <summary>The sum of the propellant ratios, set by the solver [H].</summary>
    public double ratioSum;

    /// <summary>Fraction of the requested propellant that was supplied this tick [H: full]. Plan 2365: a <c>[KSPField]</c> (the original's readout), as
    /// <c>ModuleEnginesRF.Start</c> reads it by name (<c>Fields["propellantReqMet"].group</c>): without the attribute the lookup is null and Start throws.</summary>
    [KSPField(guiName = "Prop. Requirement Met", guiUnits = "%", guiFormat = "F1")]
    public float propellantReqMet = 1f;

    /// <summary>The flameout bar's level, 0 to 1 [H].</summary>
    public float flameoutBar;

    // ---- exhaust damage (the solver's; the sim has no exhaust damage yet, so all are off) -----------------------------------------------

    public bool exhaustDamage;
    public bool exhaustDamageLogEvent;
    public float exhaustDamageMaxRange;
    public double exhaustDamageDistanceOffset;
    public double exhaustDamageFalloffPower;
    public double exhaustDamageMaxMutliplier;
    public double exhaustDamageMultiplier;
    public double exhaustDamageSplashbackFallofPower;
    public double exhaustDamageSplashbackMaxMutliplier;
    public double exhaustDamageSplashbackMult;

    // ---- methods --------------------------------------------------------------------------------------------------------------------------

    /// <summary>The time warp is above real time, when the engine's thrust is not stepped by the warp [P: the stock check is the warp rate].</summary>
    public virtual bool TimeWarping() => TimeWarp.CurrentRate > 1f;

    /// <summary>
    /// The engine's full flow of one propellant, in its units a second: the same share the sim draws at full flow (<see cref="ModuleEngines.FixedUpdate"/>:
    /// <c>flow * ratio / sum(ratio * density)</c>) [P].
    /// </summary>
    public virtual float getMaxFuelFlow(Propellant propellant)
    {
        if (propellant == null)
            return 0f;
        double massPerUnitSum = 0;
        foreach (var p in propellants)
            massPerUnitSum += p.ratio * (p.resourceDef?.density ?? 0f);
        return massPerUnitSum > 0 ? (float)(maxFuelFlow * propellant.ratio / massPerUnitSum) : 0f;
    }

    /// <summary>
    /// Flameout with a message; <paramref name="statusOnly"/> sets the status line alone. The third flag is whether the flameout effect plays (none is
    /// drawn here). Plan 2332 (E3): it was read as "also stop the ignition", which un-ignited the engine for good; the engine-solver mod flames an engine
    /// out on the step it lights (its throttle has not spooled yet) and clears the flameout on the next (<c>SetUnflameout</c>), and the fuel mod clears
    /// <c>EngineIgnited</c> itself where it means to [P: the published signature's third parameter is the effect flag; the rest from the mods' IL].
    /// </summary>
    public virtual void Flameout(string message, bool statusOnly, bool showFX)
    {
        if (!statusOnly)
            flameout = true;
        status = message ?? "";
    }

    /// <summary>Clears a flameout; <paramref name="statusOnly"/> sets the status line alone [H].</summary>
    public virtual void UnFlameout(bool statusOnly)
    {
        if (!statusOnly)
            flameout = false;
        status = "Nominal";
    }

    /// <summary>The solver's effect step: the sim's effects run in <c>ModuleEnginesFX</c> (nothing more here) [H].</summary>
    public virtual void FXUpdate()
    {
    }

    /// <summary>The engage effect; the layer draws no effect [H].</summary>
    public virtual void PlayEngageFX()
    {
    }

    /// <summary>
    /// The solver's propellant status refresh: each propellant's amount and capacity across the vessel (<see cref="Part.GetConnectedResourceTotals(int,
    /// out double, out double, bool)"/>, the sim's pool). Plan 2332 (E3): it was empty, so a solver engine read 0 of 0 and its thrust-curve ratio was
    /// 0/0 = NaN; the curve's evaluation then threw every step and the engine's step was muted [P: the stock refresh fills these two totals].
    /// </summary>
    public virtual void UpdatePropellantStatus(bool force)
    {
        if (part == null || propellants == null)
            return;
        foreach (var p in propellants)
        {
            if (p == null)
                continue;
            part.GetConnectedResourceTotals(p.id, out var amount, out var capacity);
            p.totalResourceAvailable = amount;
            p.totalResourceCapacity = capacity;
        }
    }

    /// <summary>The solver's throttle refresh; the spool runs in <c>FixedUpdate</c> [H].</summary>
    public virtual void UpdateThrottle()
    {
    }

    /// <summary>Asks for propellant; the draw is the sim's own, so the fraction met is always full (1) [H]. A starved engine is flamed out by the host (plan 1686), not here (N2: the solver reads this fraction as lastPropellantFraction, and the booster's 0.0023 of one tick read as starved).</summary>
    public virtual double RequestPropellant(double request) => 1.0;
}

// ---- the stand-in engine solver's part members --------------------------------------------------------------------------------------------

public partial class Part
{
    /// <summary>The part's thermal mass, tons (the sim's thermal model is not per part yet; neutral [H]).</summary>
    public double thermalMass;

    /// <summary>The most heat the part's radiators pass, per second [H].</summary>
    public double radiatorMax;

    /// <summary>The skin's internal conduction multiplier [H: neutral].</summary>
    public double skinInternalConductionMult = 1d;

    /// <summary>Whether the part carries a module of type <typeparamref name="T"/> (the part's own module list, as the sim has it).</summary>
    public bool HasModuleImplementing<T>() where T : class => Modules.Cast<PartModule>().Any(m => m is T);

    /// <summary>Whether <paramref name="part"/> is this part's symmetry counterpart (the list the symmetry sets fill).</summary>
    public bool isSymmetryCounterPart(Part part) => part != null && symmetryCounterparts.Contains(part);
}

/// <summary>
/// Plan 2332 (E1): the heat-glow module the solver's engine module finds on its part (<c>ModuleEnginesSolver.OnStart</c> reads it; without the type the
/// engine's start throws and its flight is muted). Kept; the layer draws no heat glow [H]. Plan 2332 slice E3 owns the rest of the heat members.
/// </summary>
public class ModuleAnimateHeat : PartModule
{
}

/// <summary>
/// Plan 2332 (E1): the analytic temperature modifier the fuel mod's ullage and tank types implement. Without the type they do not load, so the engine's
/// ullage set is never made and the engine's flight throws on it (a muted engine). It has no members here [H: the census lists none it calls].
/// </summary>
public interface IAnalyticTemperatureModifier
{
}

/// <summary>Plan 2332 (E1): the analytic preview the fuel mod's ullage and refuelling types implement (no members here [H], as the modifier above).</summary>
public interface IAnalyticPreview
{
}

/// <summary>Plan 2332 (E1): an animation the solver sets by a scalar; nothing animates in the layer, so the value is kept nowhere [H].</summary>
public class ModuleAnimationSetter : PartModule
{
    public void SetScalar(float value)
    {
    }
}

public partial class FlightLogger
{
    /// <summary>The flight log the mods write events into (the instance the static field names) [H: the events are kept in <c>eventLog</c>].</summary>
    public static FlightLogger fetch = new FlightLogger();

    /// <summary>Adds a line to the flight log [H].</summary>
    public void LogEvent(string message) => eventLog.Add(message ?? "");
}

public partial class FloatCurve
{
    /// <summary>
    /// The earliest and latest key times and the smallest and largest key values (the stock overload the fuel mod reads; the extremes are the keys',
    /// not searched between keys [P]).
    /// </summary>
    public void FindMinMaxValue(out float minTime, out float maxTime, out float minValue, out float maxValue)
    {
        FindMinMaxValue(out minValue, out maxValue);
        minTime = float.MaxValue;
        maxTime = float.MinValue;
        foreach (var k in _keys)
        {
            minTime = Math.Min(minTime, k.Time);
            maxTime = Math.Max(maxTime, k.Time);
        }
        if (_keys.Count == 0)
            minTime = maxTime = 0f;
    }
}

public partial class ResearchAndDevelopment
{
    /// <summary>A technology's display title; the layer has no tech tree text, so the id stands for it [H].</summary>
    public static string GetTechnologyTitle(string techID) => techID ?? "";
}

public partial class Vessel
{
    /// <summary>The autopilot callback before its update; the layer's autopilot does not call it [H].</summary>
    public FlightInputCallback OnPreAutopilotUpdate;
}

public partial class ConfigNode
{
    /// <summary>
    /// The <paramref name="index"/>th child named <paramref name="name"/> is replaced by <paramref name="node"/> (renamed); with fewer children, it is added
    /// when <paramref name="createIfNotFound"/> [P: the same reading as the by-name overload].
    /// </summary>
    public bool SetNode(string name, ConfigNode node, int index, bool createIfNotFound)
    {
        if (node == null)
            return false;
        var matches = 0;
        for (var i = 0; i < _nodes.Count; i++)
        {
            if (_nodes[i].name != name)
                continue;
            if (matches == index)
            {
                node.name = name;
                _nodes[i] = node;
                return true;
            }
            matches++;
        }
        if (!createIfNotFound)
            return false;
        node.name = name;
        _nodes.Add(node);
        return true;
    }
}

public partial class XKCDColors
{
    // The survey's colour names (the public XKCD list) [H: the values are the names' published hex codes].
    public static Color DarkRed => H(0x840000);

    /// <summary>Plan 2365 (D): the colour name RealChute's <c>ProceduralChute.Update</c> highlights a part with (the public XKCD hex code).</summary>
    public static Color Dandelion => H(0xFDDC5C);

    public static Color LightMauve => H(0xc292a1);

    public static Color OrangeYellow => H(0xfdb915);
}

public static partial class GameEvents
{
    /// <summary>The part action window opened on a part (fired by the head when its part window opens) [H: nothing fires it here].</summary>
    public static EventData<UIPartActionWindow, Part> onPartActionUIShown = new EventData<UIPartActionWindow, Part>("onPartActionUIShown");

    /// <summary>A part was destroyed (fired by the sim when a part breaks) [H: the sim fires none yet].</summary>
    public static EventData<Part> onPartDestroyed = new EventData<Part>("onPartDestroyed");

    /// <summary>A vessel was unloaded from the physics scene [H: nothing fires it here].</summary>
    public static EventData<Vessel> onVesselUnloaded = new EventData<Vessel>("onVesselUnloaded");

    /// <summary>Splash damage from an explosion [H: nothing fires it here].</summary>
    public static EventData<EventReport> onSplashDamage = new EventData<EventReport>("onSplashDamage");
}

namespace KSP.UI.Screens
{
    /// <summary>A stage icon's information panel: a message, colours and a progress value (kept; the head draws its own staging stack [H]).</summary>
    public class ProtoStageIconInfo
    {
        public string Message { get; private set; } = "";

        public UnityEngine.Color MessageBackground { get; private set; } = UnityEngine.Color.clear;

        public UnityEngine.Color MessageText { get; private set; } = UnityEngine.Color.white;

        public UnityEngine.Color ProgressBackground { get; private set; } = UnityEngine.Color.clear;

        public UnityEngine.Color ProgressColor { get; private set; } = UnityEngine.Color.white;

        public float Value { get; private set; }

        public float Minimum { get; private set; }

        public float Maximum { get; private set; }

        public void SetMessage(string message) => Message = message ?? "";

        public void SetMsgBgColor(UnityEngine.Color color) => MessageBackground = color;

        public void SetMsgTextColor(UnityEngine.Color color) => MessageText = color;

        public void SetProgressBarBgColor(UnityEngine.Color color) => ProgressBackground = color;

        public void SetProgressBarColor(UnityEngine.Color color) => ProgressColor = color;

        public void SetValue(float value, float minimum, float maximum)
        {
            Value = value;
            Minimum = minimum;
            Maximum = maximum;
        }
    }

    public partial class ProtoStageIcon
    {
        /// <summary>The stage icon's information panel, a new one each call (the head shows its own; nothing is drawn here) [H].</summary>
        public ProtoStageIconInfo DisplayInfo() => new ProtoStageIconInfo();

        /// <summary>Removes an information panel (nothing to remove here) [H].</summary>
        public void RemoveInfo(ProtoStageIconInfo info)
        {
        }
    }
}

public partial class PartResourceList
{
    /// <summary>The stock overload RealFuels' fuel lookup reads: adds the resource of definition <paramref name="id"/> to <paramref name="list"/>; true when
    /// the list has it [H: the stock body is not public; a list of one per id is what the fuel mod reads].</summary>
    public bool GetAll(System.Collections.Generic.List<PartResource> list, int id)
    {
        if (list == null || !dict.TryGetValue(id, out var r))
            return false;
        list.Add(r);
        return true;
    }

    /// <summary>The stock overload by definition id (RealFuels' tank-type change removes a resource it replaces); false when the list has none.</summary>
    public bool Remove(int id) => dict.Remove(id);
}
