// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.Localization;
using UnityEngine;

// Plan 1615 (ADR-020): the stock converter, core-heat and curve names Near Future Electrical's reactor binds to (modsigs on
// NearFutureElectrical.dll: BaseConverter's fields AutoShutdown, GeneratesHeat, lastHeatFlux, lastUpdateTime, TemperatureModifier, inputList,
// outputList, ModuleIsActive, ToggleResourceConverterAction; ModuleResourceConverter._recipe; ModuleCoreHeat's CoreShutdownTemp, CoreTempGoal,
// MaxCoolant, lastFlux, lastUpdateTime, CoreTemperature, AddEnergyToCore; FloatCurve; ResourceRatio; ConversionRecipe). Behaviour follows the
// archived modder API reference and the mods' public source where it says what the base class must do; what neither fixes is labelled [H] and
// mirrors the rules of our own native port (sim/Resources/ResourceConverterSystem.cs, sim/Resources/CoreHeatModel.cs), so the two agree by design.

/// <summary>A type that reads and writes itself from a node (a field of this type is loaded from a child node of its name).</summary>
public interface IConfigNode
{
    void Load(ConfigNode node);

    void Save(ConfigNode node);
}

/// <summary>Plan 1615: what a contract objective asks a module (Near Future Electrical's generators implement it).</summary>
public interface IContractObjectiveModule
{
    string GetContractObjectiveType();

    bool CheckContractObjectiveValidity();
}

/// <summary>When a module's mass applies. Values [P] (archived reference order).</summary>
public enum ModifierStagingSituation
{
    CURRENT = 0,
    UNSTAGED = 1,
    STAGED = 2,
}

/// <summary>When a module's mass or cost changes. Values [P] (archived reference order).</summary>
public enum ModifierChangeWhen
{
    CONSTANTLY = 0,
    STAGED = 1,
    FIXED = 2,
}

/// <summary>A module that adds mass to its part.</summary>
public interface IPartMassModifier
{
    float GetModuleMass(float defaultMass, ModifierStagingSituation sit);

    ModifierChangeWhen GetModuleMassChangeWhen();
}

/// <summary>
/// A keyframe curve (<c>key = time value [inTangent outTangent]</c>). Evaluation is cubic Hermite, clamped at the ends; a key with no tangents gets the
/// central difference of its neighbours, and a flat one at either end [H] (the rule our sim's curve evaluator uses, sim/Curves/HermiteCurve.cs).
/// Plan 1624: the two evaluate the same keys to the same values (<c>StandInApiTests</c>, 1,206 samples over 6 key sets); a key added with explicit tangents
/// (<c>Add(t, v, 0, 0)</c>, as Near Future Propulsion builds its Isp-thrust curve) keeps them. Whether the engine's own auto tangent for a key added
/// without tangents is this central difference is not documented publicly in formula form [H].
/// </summary>
public partial class FloatCurve : IConfigNode
{
    private readonly List<(float Time, float Value, float In, float Out, bool Explicit)> _keys = new List<(float, float, float, float, bool)>();

    /// <summary>The keys as the stock field (RealFuels reads <c>fCurve</c> directly, e.g. the solver's atmosphere curves): kept equal to <see cref="Curve"/>
    /// whenever the keys change (<see cref="Insert"/>, <see cref="Load"/>, the <c>Curve</c> setter).</summary>
    public AnimationCurve fCurve = new AnimationCurve();

    /// <summary>Plan 2367: the separators the stock config parser splits a curve's key string with (ROUtils' <c>HermiteCurve.Load</c> reads it;
    /// a missing member threw at each load of a curve, 8 times in the realism run). Kept; the stand-in's own parser does not read it.</summary>
    public static char[] delimiters = { ' ', ',' };

    public FloatCurve()
    {
    }

    public int KeyCount => _keys.Count;

    /// <summary>Plan 1634 (SystemHeat): the keys as an engine curve (a copy; editing it does not change this curve [H]).</summary>
    public AnimationCurve Curve
    {
        get
        {
            var keys = new Keyframe[_keys.Count];
            for (var i = 0; i < keys.Length; i++)
                keys[i] = new Keyframe(_keys[i].Time, _keys[i].Value, _keys[i].In, _keys[i].Out);
            return new AnimationCurve(keys);
        }
        // Plan 1771: a mod sets a curve (TweakScale's rescale writes the engine's curves back): the keys replace this curve's.
        set
        {
            _keys.Clear();
            foreach (var k in value?.keys ?? System.Array.Empty<Keyframe>())
                _keys.Add((k.time, k.value, k.inTangent, k.outTangent, true));
            fCurve = Curve;
        }
    }

    // Plan 2332 (E3): an empty curve has no range: its minimum time is float.MaxValue and its maximum float.MinValue (the running bounds' seeds), so a
    // mod's "maxTime >= 0" test for "has keys" is false. Both were 0, and the fuel mod's engine read its empty throttle curve as a curve evaluating to
    // 0: the solid booster's throttle target was 0 and it never burned [P: the seeds; the test is the mod's own].
    public float minTime => _keys.Count == 0 ? float.MaxValue : _keys[0].Time;

    public float maxTime => _keys.Count == 0 ? float.MinValue : _keys[_keys.Count - 1].Time;

    public void Add(float time, float value) => Insert((time, value, 0f, 0f, false));

    public void Add(float time, float value, float inTangent, float outTangent) => Insert((time, value, inTangent, outTangent, true));

    private void Insert((float Time, float Value, float In, float Out, bool Explicit) key)
    {
        // Plan 2359 (slice G): a key at or after the last one goes at the end (FindIndex below would find no later key). Its curve is extended by one
        // key while the curve is still in step with the keys; otherwise (a mod replaced fCurve) the whole curve is rebuilt as before.
        if (_keys.Count == 0 || key.Time >= _keys[_keys.Count - 1].Time)
        {
            _keys.Add(key);
            if (fCurve != null && fCurve.length == _keys.Count - 1)
                fCurve.AddKey(new Keyframe(key.Time, key.Value, key.In, key.Out));
            else
                fCurve = Curve;
            return;
        }
        var i = _keys.FindIndex(k => k.Time > key.Time);
        if (i < 0)
            _keys.Add(key);
        else
            _keys.Insert(i, key);
        fCurve = Curve;
    }

    public void Load(ConfigNode node)
    {
        _keys.Clear();
        fCurve = Curve;
        if (node == null)
            return;
        foreach (var text in node.GetValues("key"))
        {
            var p = (text ?? "").Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            var f = new float[p.Length];
            var ok = p.Length >= 2;
            for (var i = 0; ok && i < p.Length && i < 4; i++)
                ok = float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]);
            if (!ok)
                continue;
            if (p.Length >= 4)
                Add(f[0], f[1], f[2], f[3]);
            else
                Add(f[0], f[1]);
        }
    }

    public void Save(ConfigNode node)
    {
        foreach (var k in _keys)
            node.AddValue("key", k.Explicit
                ? string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}", k.Time, k.Value, k.In, k.Out)
                : string.Format(CultureInfo.InvariantCulture, "{0} {1}", k.Time, k.Value));
    }

    private float Tangent(int i, bool outgoing)
    {
        var k = _keys[i];
        if (k.Explicit)
            return outgoing ? k.Out : k.In;
        if (i == 0 || i == _keys.Count - 1)
            return 0f;
        var a = _keys[i - 1];
        var b = _keys[i + 1];
        return (b.Value - a.Value) / (b.Time - a.Time);
    }

    public float Evaluate(float time)
    {
        var n = _keys.Count;
        if (n == 0)
            return 0f;
        // Plan 2332 (E3): NaN is below and above no key, and the key search below found none (an index of -1 that threw). NaN in, NaN out [P].
        if (float.IsNaN(time))
            return float.NaN;
        if (time <= _keys[0].Time)
            return _keys[0].Value;
        if (time >= _keys[n - 1].Time)
            return _keys[n - 1].Value;
        // Plan 2359 (slice G): the first key later than time, by binary search over the keys in time order. Invariant: keys[lo].Time <= time <
        // keys[hi].Time; the two bounds above give 0 < hi <= n - 1 at the start, so the result is the index FindIndex gave.
        var lo = 0;
        var hi = n - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) >> 1;
            if (_keys[mid].Time > time)
                hi = mid;
            else
                lo = mid;
        }
        var k0 = _keys[lo];
        var k1 = _keys[hi];
        var dt = k1.Time - k0.Time;
        var s = (time - k0.Time) / dt;
        var s2 = s * s;
        var s3 = s2 * s;
        return (2 * s3 - 3 * s2 + 1) * k0.Value + (s3 - 2 * s2 + s) * dt * Tangent(lo, true) + (-2 * s3 + 3 * s2) * k1.Value + (s3 - s2) * dt * Tangent(hi, false);
    }
}

/// <summary>One input, output or requirement of a converter recipe (fields, as the mod references them).</summary>
public struct ResourceRatio
{
    public string ResourceName;
    public double Ratio;
    public bool DumpExcess;
    public ResourceFlowMode FlowMode;

    public ResourceRatio(string resourceName, double ratio, bool dumpExcess)
    {
        ResourceName = resourceName;
        Ratio = ratio;
        DumpExcess = dumpExcess;
        FlowMode = ResourceFlowMode.ALL_VESSEL;
    }

    public ResourceRatio(string resourceName, double ratio, bool dumpExcess, ResourceFlowMode flowMode) : this(resourceName, ratio, dumpExcess) => FlowMode = flowMode;

    /// <summary>Reads <c>ResourceName</c>, <c>Ratio</c>, <c>DumpExcess</c> and <c>FlowMode</c> (unparsed: ALL_VESSEL [H]).</summary>
    public void Load(ConfigNode node)
    {
        ResourceName = node.GetValue("ResourceName") ?? "";
        double.TryParse(node.GetValue("Ratio") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out Ratio);
        DumpExcess = string.Equals(node.GetValue("DumpExcess"), "true", StringComparison.OrdinalIgnoreCase);
        FlowMode = Enum.TryParse<ResourceFlowMode>(node.GetValue("FlowMode") ?? "", true, out var m) ? m : ResourceFlowMode.ALL_VESSEL;
    }
}

/// <summary>A converter's recipe for one step: inputs, outputs and requirements, the fill limit and the take limit.</summary>
public class ConversionRecipe
{
    public List<ResourceRatio> Inputs { get; } = new List<ResourceRatio>();

    public List<ResourceRatio> Outputs { get; } = new List<ResourceRatio>();

    public List<ResourceRatio> Requirements { get; } = new List<ResourceRatio>();

    public double FillAmount { get; set; } = 1.0;

    public double TakeAmount { get; set; } = 1.0;
}

/// <summary>What one converter step did: the fraction of the recipe that ran and a status line.</summary>
public struct ConverterResults
{
    public double TimeFactor;
    public string Status;
}

/// <summary>
/// Plan 1615: the stock resource converter base. A converter that is switched on (<see cref="IsActivated"/>) or always on runs its recipe each physics
/// tick (<c>FixedUpdate</c>, flight only) over the tick's seconds:
/// <list type="number">
/// <item>The fraction <c>f</c> in 0..1 is the smallest of 1, each input's units within reach over <c>Ratio x dt</c> and, for each output that is not dumped,
/// the room up to <c>FillAmount</c> of its capacity over <c>Ratio x dt</c> [P, the rule of our port: plan 195].</item>
/// <item>Every input and output moves by <c>Ratio x dt x f x T</c>, T the thermal efficiency of the part's core through <c>ThermalEfficiency</c> (1 without a
/// curve or a core) [P, plan 1386].</item>
/// <item>When <see cref="GeneratesHeat"/>: <c>TemperatureModifier</c> at the core's temperature, times <c>f</c>, is the heat in watts [H, the unit of our core
/// model: <c>CoreHeatModel.KilowattsPerConfigUnit</c>], put into the part's core (<see cref="ModuleCoreHeat.AddEnergyToCore"/>) and kept as
/// <see cref="lastHeatFlux"/>.</item>
/// </list>
/// Resources are read through the part's vessel totals and moved through <c>Part.RequestResource</c> (the host applies them to our tanks after the tick).
/// </summary>
public partial class BaseConverter : PartModule
{
    [KSPField]
    public string ConverterName = "";

    [KSPField]
    public string StartActionName = "";

    [KSPField]
    public string StopActionName = "";

    [KSPField]
    public string ToggleActionName = "";

    [KSPField(isPersistant = true)]
    public bool IsActivated;

    [KSPField]
    public bool AlwaysActive;

    [KSPField]
    public bool AutoShutdown;

    [KSPField]
    public bool GeneratesHeat;

    [KSPField]
    public float FillAmount = 1f;

    [KSPField]
    public float TakeAmount = 1f;

    [KSPField]
    public bool UseSpecialistBonus;

    [KSPField]
    public float EfficiencyBonus = 1f;

    [KSPField]
    public double DefaultShutoffTemp = 0.8;

    [KSPField]
    public FloatCurve TemperatureModifier = new FloatCurve();

    [KSPField]
    public FloatCurve ThermalEfficiency = new FloatCurve();

    [KSPField(guiActive = true, guiName = "Status")]
    public string status = "Inactive";

    public List<ResourceRatio> inputList = new List<ResourceRatio>();
    public List<ResourceRatio> outputList = new List<ResourceRatio>();
    public List<ResourceRatio> reqList = new List<ResourceRatio>();

    public double lastUpdateTime;
    public double lastHeatFlux;

    /// <summary>Plan 1626: the last tick's time factor (load fraction times the tick's seconds; 3 corpus DLLs read it) [P: the field's meaning from its use].</summary>
    public double lastTimeFactor;

    /// <summary>Plan 1626: the heat throttle (1: no thermal limit here) [H].</summary>
    /// <summary>Plan 1635: virtual (SystemHeat's converters and harvesters override it; the census's dispatch check).</summary>
    public virtual float GetHeatThrottle() => 1f;

    /// <summary>On, by the player or always.</summary>
    public bool ModuleIsActive() => IsActivated || AlwaysActive;

    public override void OnLoad(ConfigNode node)
    {
        base.OnLoad(node);
        if (node.GetNodes("INPUT_RESOURCE").Length > 0 || node.GetNodes("OUTPUT_RESOURCE").Length > 0)
        {
            inputList = Ratios(node, "INPUT_RESOURCE");
            outputList = Ratios(node, "OUTPUT_RESOURCE");
            reqList = Ratios(node, "REQUIRED_RESOURCE");
        }
    }

    private static List<ResourceRatio> Ratios(ConfigNode node, string name)
    {
        var list = new List<ResourceRatio>();
        foreach (var n in node.GetNodes(name))
        {
            var r = new ResourceRatio();
            r.Load(n);
            list.Add(r);
        }
        return list;
    }

    public override void OnStart(StartState state)
    {
        base.OnStart(state);
        SetLabels();
        lastUpdateTime = Planetarium.GetUniversalTime();
    }

    private void SetLabels()
    {
        if (Events["StartResourceConverter"] is { } start)
        {
            start.guiName = Localizer.Format(string.IsNullOrEmpty(StartActionName) ? "Start Converter" : StartActionName);
            start.guiActive = !AlwaysActive && !IsActivated;
        }
        if (Events["StopResourceConverter"] is { } stop)
        {
            stop.guiName = Localizer.Format(string.IsNullOrEmpty(StopActionName) ? "Stop Converter" : StopActionName);
            stop.guiActive = !AlwaysActive && IsActivated;
        }
        if (Actions["StartResourceConverterAction"] is { } a1)
            a1.guiName = Localizer.Format(string.IsNullOrEmpty(StartActionName) ? "Start Converter" : StartActionName);
        if (Actions["StopResourceConverterAction"] is { } a2)
            a2.guiName = Localizer.Format(string.IsNullOrEmpty(StopActionName) ? "Stop Converter" : StopActionName);
        if (Actions["ToggleResourceConverterAction"] is { } a3)
            a3.guiName = Localizer.Format(string.IsNullOrEmpty(ToggleActionName) ? "Toggle Converter" : ToggleActionName);
    }

    [KSPEvent(guiActive = true, guiName = "Start Converter")]
    public virtual void StartResourceConverter()
    {
        IsActivated = true;
        lastUpdateTime = Planetarium.GetUniversalTime();
        SetLabels();
    }

    [KSPEvent(guiActive = true, guiName = "Stop Converter")]
    public void StopResourceConverter()
    {
        IsActivated = false;
        status = "Inactive";
        SetLabels();
    }

    [KSPAction("Start Converter")]
    public void StartResourceConverterAction(KSPActionParam param) => StartResourceConverter();

    [KSPAction("Stop Converter")]
    public void StopResourceConverterAction(KSPActionParam param) => StopResourceConverter();

    [KSPAction("Toggle Converter")]
    public void ToggleResourceConverterAction(KSPActionParam param)
    {
        if (IsActivated)
            StopResourceConverter();
        else
            StartResourceConverter();
    }

    /// <summary>Called before the recipe is made each tick (a subclass's hook).</summary>
    protected virtual void PreProcessing()
    {
    }

    /// <summary>The recipe for this tick; the base has none.</summary>
    protected virtual ConversionRecipe PrepareRecipe(double deltatime) => null;

    /// <summary>Called after the recipe ran (a subclass's hook).</summary>
    protected virtual void PostProcess(ConverterResults result, double deltaTime)
    {
    }

    /// <summary>Plan 1635: public and virtual: SystemHeat overrides it and calls this base.</summary>
    public virtual void FixedUpdate()
    {
        if (!HighLogic.LoadedSceneIsFlight || part == null)
            return;
        var dt = (double)TimeWarp.fixedDeltaTime;
        lastUpdateTime = Planetarium.GetUniversalTime();
        if (!ModuleIsActive())
        {
            lastHeatFlux = 0;
            lastTimeFactor = 0;
            return;
        }
        PreProcessing();
        var recipe = PrepareRecipe(dt);
        var result = Run(recipe, dt);
        PostProcess(result, dt);
    }

    private ConverterResults Run(ConversionRecipe recipe, double dt)
    {
        if (recipe == null || dt <= 0)
            return new ConverterResults { TimeFactor = 0, Status = status };
        var core = part.FindModuleImplementing<ModuleCoreHeat>();
        var efficiency = ThermalEfficiency.KeyCount > 0 && core != null ? Math.Max(0.0, ThermalEfficiency.Evaluate((float)core.CoreTemperature)) : 1.0;
        var f = 1.0;
        foreach (var r in recipe.Inputs)
        {
            var need = r.Ratio * dt * efficiency;
            if (need <= 0)
                continue;
            var (amount, _) = Totals(r.ResourceName, r.FlowMode);
            f = Math.Min(f, amount / need);
        }
        foreach (var r in recipe.Outputs)
        {
            var make = r.Ratio * dt * efficiency;
            if (make <= 0 || r.DumpExcess)
                continue;
            var (amount, max) = Totals(r.ResourceName, r.FlowMode);
            f = Math.Min(f, Math.Max(0.0, recipe.FillAmount * max - amount) / make);
        }
        f = Math.Max(0.0, Math.Min(1.0, f));
        if (f > 0)
        {
            foreach (var r in recipe.Inputs)
                part.RequestResource(r.ResourceName, r.Ratio * dt * efficiency * f, r.FlowMode);
            foreach (var r in recipe.Outputs)
                part.RequestResource(r.ResourceName, -r.Ratio * dt * efficiency * f, r.FlowMode);
        }
        status = f > 0 ? Math.Round(f * 100.0) + "% load" : "Missing resources or no room";
        lastHeatFlux = 0;
        if (GeneratesHeat && core != null)
        {
            lastHeatFlux = Math.Max(0f, TemperatureModifier.Evaluate((float)core.CoreTemperature)) * f;
            core.AddEnergyToCore(lastHeatFlux * ModuleCoreHeat.KilowattsPerConfigUnit * dt);
        }
        lastTimeFactor = f * dt;
        return new ConverterResults { TimeFactor = f * dt, Status = status };
    }

    /// <summary>Units within reach and capacity: the part's own for a no-flow resource, else the vessel's.</summary>
    private (double Amount, double Max) Totals(string resource, ResourceFlowMode mode)
    {
        if (mode == ResourceFlowMode.NO_FLOW && part.Resources[resource] is { } own)
            return (own.amount, own.maxAmount);
        var id = PartResourceLibrary.Instance.GetDefinition(resource)?.id ?? 0;
        part.GetConnectedResourceTotals(id, out var amount, out var max);
        return (amount, max);
    }
}

/// <summary>
/// Plan 1615: the stock converter module: its recipe (<see cref="_recipe"/>) is made from the config's lists when the module starts and kept, so a
/// subclass may rescale it between ticks (Near Future Electrical's reactor does) [P, inferred from the mod's own use of the field].
/// </summary>
public partial class ModuleResourceConverter : BaseConverter
{
    protected ConversionRecipe _recipe;

    public override void OnStart(StartState state)
    {
        base.OnStart(state);
        _recipe = MakeRecipe();
    }

    private ConversionRecipe MakeRecipe()
    {
        var r = new ConversionRecipe { FillAmount = FillAmount, TakeAmount = TakeAmount };
        r.Inputs.AddRange(inputList);
        r.Outputs.AddRange(outputList);
        r.Requirements.AddRange(reqList);
        return r;
    }

    protected override ConversionRecipe PrepareRecipe(double deltatime) => _recipe ??= MakeRecipe();

    public override string GetInfo()
    {
        var lines = new List<string>();
        foreach (var r in inputList)
            lines.Add("Input " + r.ResourceName + ": " + r.Ratio.ToString("0.#####", CultureInfo.InvariantCulture) + "/s");
        foreach (var r in outputList)
            lines.Add("Output " + r.ResourceName + ": " + r.Ratio.ToString("0.#####", CultureInfo.InvariantCulture) + "/s");
        return string.Join("\n", lines);
    }
}

/// <summary>
/// Plan 1615: a part's core and its heat, by the rules of our core model (sim/Resources/CoreHeatModel.cs; every constant there is [H] and repeated here):
/// the core's heat capacity is 1 % of the part's (mass x 800 kJ per tonne-kelvin), energy put in (<see cref="AddEnergyToCore"/>, kJ) raises it, and
/// each tick <c>CoreToPartRatio x 0.01 kW/K</c> times the difference flows to the part (into our thermal model through <c>AddThermalFlux</c>). It starts at
/// its part's temperature and is saved as <c>CoreThermalEnergy</c>, the core temperature times the part's whole heat capacity (docs/25 §12.5).
/// Radiators are not modelled here [H]: <see cref="MaxCoolant"/> is kept, nothing reads it.
/// </summary>
public class ModuleCoreHeat : PartModule
{
    /// <summary>Kilowatts per unit of a heat curve value (the config's watts) [H]: our core model's <c>KilowattsPerConfigUnit</c>.</summary>
    public const double KilowattsPerConfigUnit = 0.001;

    /// <summary>The share of the part's heat capacity the core moves against [H]: our core model's <c>CoreShareOfPartCapacity</c>.</summary>
    public const double CoreShareOfPartCapacity = 0.01;

    /// <summary>The core-to-part conductance in kW per kelvin at a ratio of 1 [H]: our core model's <c>CouplingKwPerKelvin</c>.</summary>
    public const double CouplingKwPerKelvin = 0.01;

    [KSPField]
    public double CoreTempGoal = 1000;

    [KSPField]
    public double CoreToPartRatio = 0.1;

    [KSPField]
    public double CoreTempGoalAdjustment;

    [KSPField]
    public double CoreEnergyMultiplier = 0.1;

    [KSPField]
    public double HeatRadiantMultiplier = 0.05;

    [KSPField]
    public double CoolingRadiantMultiplier;

    [KSPField]
    public double HeatTransferMultiplier;

    [KSPField]
    public double CoolantTransferMultiplier = 0.01;

    [KSPField]
    public double radiatorCoolingFactor = 1;

    [KSPField]
    public double radiatorHeatingFactor = 0.01;

    [KSPField]
    public double MaxCalculationWarp = 1000;

    [KSPField]
    public double CoreShutdownTemp = 4000;

    [KSPField]
    public double MaxCoolant = 50;

    [KSPField(isPersistant = true)]
    public double CoreThermalEnergy;

    public double lastFlux;
    public double lastUpdateTime;

    private double _coreKelvin = double.NaN;
    private double _pendingKj;

    /// <summary>The core's temperature, K (its part's until it has been warmed).</summary>
    public double CoreTemperature => double.IsNaN(_coreKelvin) ? PartKelvin : _coreKelvin;

    private double PartKelvin => part != null && part.temperature > 0 ? part.temperature : 290.0;

    private double PartCapacityKjPerK => Math.Max(part != null ? part.mass : 0f, 0.001f) * 800.0;

    /// <summary>Puts <paramref name="energyKj"/> into the core (kJ [H]); it is taken in the core's next tick.</summary>
    public void AddEnergyToCore(double energyKj) => _pendingKj += energyKj;

    public override void OnLoad(ConfigNode node)
    {
        base.OnLoad(node);
        if (CoreThermalEnergy > 0 && part != null && part.mass > 0)
            _coreKelvin = CoreThermalEnergy / PartCapacityKjPerK;
    }

    public override void OnSave(ConfigNode node)
    {
        base.OnSave(node);
        node.SetValue("CoreThermalEnergy", (CoreTemperature * PartCapacityKjPerK).ToString("R", CultureInfo.InvariantCulture), true);
    }

    private void FixedUpdate()
    {
        if (!HighLogic.LoadedSceneIsFlight || part == null)
            return;
        var dt = (double)TimeWarp.fixedDeltaTime;
        if (dt <= 0)
            return;
        var capacity = Math.Max(PartCapacityKjPerK * CoreShareOfPartCapacity, 1e-6);
        var t = CoreTemperature;
        var inKw = _pendingKj / dt;
        _pendingKj = 0;
        var toPartKw = CoreToPartRatio * CouplingKwPerKelvin * (t - PartKelvin);
        // Semi-implicit in the coupling, as our core model's step is, so a long tick cannot overshoot the part's temperature.
        var slope = CoreToPartRatio * CouplingKwPerKelvin;
        t = Math.Max(0.0, t + (inKw - toPartKw) * dt / capacity / (1.0 + slope * dt / capacity));
        _coreKelvin = t;
        lastFlux = inKw - toPartKw;
        lastUpdateTime = Planetarium.GetUniversalTime();
        CoreThermalEnergy = t * PartCapacityKjPerK;
        if (toPartKw > 0)
            part.AddThermalFlux(toPartKw);
    }
}
