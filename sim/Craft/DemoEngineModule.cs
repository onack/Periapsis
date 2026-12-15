// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Craft;

/// <summary>Parsed first-party <c>MODULE { name = demo.engine ... }</c> thruster keys (not stock ModuleEngines).</summary>
public readonly record struct DemoEngineSpec(
    string Resource,
    double IspSeconds,
    double MassFlowKgPerSec);

/// <summary>
/// Locate and parse synthetic <c>demo.engine</c> modules from PART catalogue definitions
/// in craft PART document order.
/// </summary>
public static class DemoEngineModule
{
    public const string ModuleName = "demo.engine";
    public const string DefaultResource = "LiquidFuel";
    public const double DefaultIspSeconds = 250;
    public const double DefaultMassFlowKgPerSec = 0.025;

    /// <summary>Fallback thruster matching historical Headless constants.</summary>
    public static SimpleThruster CreateFallbackThruster() =>
        new(DefaultResource, DefaultIspSeconds, DefaultMassFlowKgPerSec);

    public static SimpleThruster ToThruster(DemoEngineSpec spec) =>
        new(spec.Resource, spec.IspSeconds, spec.MassFlowKgPerSec);

    /// <summary>
    /// First <c>demo.engine</c> on a craft part definition, walking craft PART list order.
    /// </summary>
    public static bool TryFindFirst(
        CraftDocument craft,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        out DemoEngineSpec spec)
    {
        Guard.ThrowIfNull(craft);
        Guard.ThrowIfNull(partCatalogue);
        spec = default;

        foreach (var craftPart in craft.Parts)
        {
            if (!partCatalogue.TryGetValue(craftPart.GetPartName(), out var def))
                continue;
            if (TryFindOnPart(def, out spec))
                return true;
        }

        return false;
    }

    public static bool TryFindFirst(CraftDocument craft, PartCatalogue catalogue, out DemoEngineSpec spec)
    {
        Guard.ThrowIfNull(catalogue);
        return TryFindFirst(craft, catalogue.ByName, out spec);
    }

    /// <summary>First matching MODULE on a single part definition.</summary>
    public static bool TryFindOnPart(PartDefinition definition, out DemoEngineSpec spec)
    {
        Guard.ThrowIfNull(definition);
        // Plan 456: read once per part definition (the thruster-group builder asks for every activated part on every call).
        var found = DemoSpecCache.GetValue(definition, FindOnPart);
        spec = found.Spec;
        return found.Found;
    }

    private sealed class DemoSpecBox
    {
        public bool Found;
        public DemoEngineSpec Spec;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, DemoSpecBox> DemoSpecCache = new();

    private static DemoSpecBox FindOnPart(PartDefinition definition)
    {
        foreach (var child in definition.SourceNode.Nodes)
        {
            if (TryParseModule(child, out var spec))
                return new DemoSpecBox { Found = true, Spec = spec };
        }

        return new DemoSpecBox();
    }

    public static bool TryParseModule(ConfigNode module, out DemoEngineSpec spec)
    {
        spec = default;
        Guard.ThrowIfNull(module);
        if (!string.Equals(module.Name, "MODULE", StringComparison.Ordinal))
            return false;

        var names = module.GetValues("name");
        if (names.Count == 0 || !string.Equals(names[0].Trim(), ModuleName, StringComparison.Ordinal))
            return false;

        var resource = DefaultResource;
        var resVals = module.GetValues("resource");
        if (resVals.Count > 0 && !string.IsNullOrWhiteSpace(resVals[0]))
            resource = resVals[0].Trim();

        if (!TryGetDouble(module, "isp", out var isp) || isp <= 0)
            isp = DefaultIspSeconds;
        if (!TryGetDouble(module, "massFlow", out var mDot) || mDot <= 0)
            mDot = DefaultMassFlowKgPerSec;

        spec = new DemoEngineSpec(resource, isp, mDot);
        return true;
    }

    /// <summary>A <c>True</c>/<c>true</c> key; false when absent or anything else.</summary>
    private static bool ReadBool(ConfigNode node, string key)
    {
        var vals = node.GetValues(key);
        return vals.Count > 0 && string.Equals(vals[0].Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetDouble(ConfigNode node, string key, out double value)
    {
        value = 0;
        var vals = node.GetValues(key);
        return vals.Count > 0
               && double.TryParse(vals[0], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Read maxThrust from a stock ModuleEngines module. Returns 0 if not found.
    /// Stock engines use MODULE { name = ModuleEngines { maxThrust = ... } }.
    /// </summary>
    public static double TryReadStockEngineThrust(PartDefinition definition)
    {
        Guard.ThrowIfNull(definition);
        foreach (var child in definition.SourceNode.Nodes)
        {
            if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = child.GetValues("name");
            if (names.Count == 0)
                continue;
            var moduleName = names[0].Trim();
            if (moduleName != "ModuleEngines" && moduleName != "ModuleEnginesFX")
                continue;
            if (TryGetDouble(child, "maxThrust", out var thrust) && thrust > 0)
                return thrust;
        }
        return 0;
    }

    /// <summary>
    /// The max thrust (kN) of every engine part, keyed by the part's join key: the table flight and the editor's thrust centre both read (plan 309).
    /// Parts without a positive <c>maxThrust</c> are left out.
    /// </summary>
    public static Dictionary<string, double> BuildMaxThrustByPartName(IEnumerable<PartDefinition> parts)
    {
        Guard.ThrowIfNull(parts);
        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var def in parts)
        {
            var maxThrust = TryReadStockEngineThrust(def);
            if (maxThrust > 0)
                map[def.JoinKey] = maxThrust;
        }
        return map;
    }

    /// <summary>
    /// Find the first stock engine thrust in a craft (walks parts in document order).
    /// </summary>
    public static double FindFirstStockEngineThrust(
        CraftDocument craft,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue)
    {
        Guard.ThrowIfNull(craft);
        Guard.ThrowIfNull(partCatalogue);
        foreach (var craftPart in craft.Parts)
        {
            if (!partCatalogue.TryGetValue(craftPart.GetPartName(), out var def))
                continue;
            var thrust = TryReadStockEngineThrust(def);
            if (thrust > 0)
                return thrust;
        }
        return 0;
    }

    /// <summary>
    /// Parse a stock ModuleEngines / ModuleEnginesFX block from a part definition: the first engine module
    /// in file order, which is the primary mode of a multi-mode part (plan 092; see <see cref="EngineModes"/>).
    /// Returns false when no active engine module is found.
    /// </summary>
    public static bool TryParseStockEngine(PartDefinition definition, out StockEngineSpec? spec) =>
        TryParseStockEngine(definition, runningSecondary: false, out spec);

    /// <summary>
    /// Plan 092: parse the engine module of the selected mode. A part without <c>MultiModeEngine</c> has one
    /// mode, so <paramref name="runningSecondary"/> is ignored and the result equals the two-argument overload.
    /// With <c>MultiModeEngine</c> the primary or secondary mode is chosen by <c>engineID</c>.
    /// </summary>
    public static bool TryParseStockEngine(PartDefinition definition, bool runningSecondary, out StockEngineSpec? spec)
    {
        Guard.ThrowIfNull(definition);
        return EngineModes.TryPick(definition, runningSecondary, out spec);
    }

    /// <summary>
    /// Plan 2332 (F2): the engine of the selected mode of a flight part: a stock engine as <see cref="TryParseStockEngine(PartDefinition, bool, out StockEngineSpec?)"/>
    /// gives it, else an engine-family module a provider supplies, read from its state (<see cref="EngineModes.TryPickFor"/>).
    /// </summary>
    public static bool TryParseEngine(PartDefinition definition, string partInstanceId, bool runningSecondary, out StockEngineSpec? spec)
    {
        Guard.ThrowIfNull(definition);
        return EngineModes.TryPickFor(definition, partInstanceId, runningSecondary, out spec);
    }

    /// <summary>
    /// Plan 2361 (C): the flight-part id of a definition read with no flight part (the editor, the catalogue, a contract's test of a part type). No flight
    /// part has it, so a supplied engine is read from the provider's editor state (<see cref="ExternalModules.EditorEngineStateOf"/>).
    /// </summary>
    public const string EditorPartId = "\u0001editor";

    /// <summary>
    /// Plan 2361 (C): the engine of the selected mode of a part definition, without a part instance: a stock engine as
    /// <see cref="TryParseStockEngine(PartDefinition, bool, out StockEngineSpec?)"/> gives it, else a DLL engine the provider supplies, read from its editor
    /// state. Every reader that asks "what engine does this part type have" uses it; a flight reader with an instance uses <see cref="TryParseEngine"/>.
    /// </summary>
    public static bool TryParseDefinitionEngine(PartDefinition definition, bool runningSecondary, out StockEngineSpec? spec)
    {
        Guard.ThrowIfNull(definition);
        return EngineModes.TryPickFor(definition, EditorPartId, runningSecondary, out spec);
    }

    /// <summary>
    /// Every stock engine module of a part in file order (plan 092), or only the first when
    /// <paramref name="firstOnly"/> (the cheap path for parts without modes). Parsing is the same either way.
    /// </summary>
    internal static IReadOnlyList<StockEngineSpec> ParseAllStockEngines(PartDefinition definition, bool firstOnly = false)
    {
        Guard.ThrowIfNull(definition);
        var result = new List<StockEngineSpec>();
        foreach (var child in definition.SourceNode.Nodes)
        {
            if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal))
                continue;

            var names = child.GetValues("name");
            if (names.Count == 0)
                continue;
            var moduleName = names[0].Trim();
            if (moduleName != "ModuleEngines" && moduleName != "ModuleEnginesFX")
                continue;

            // maxThrust
            if (!TryGetDouble(child, "maxThrust", out var maxThrust) || maxThrust <= 0)
                maxThrust = 0;

            // atmosphereCurve: key = 0 <vacIsp>, key = 1 <seaLevelIsp>
            var vacIsp = 0.0;
            var seaLevelIsp = 0.0;
            foreach (var subNode in child.Nodes)
            {
                if (!string.Equals(subNode.Name, "atmosphereCurve", StringComparison.Ordinal))
                    continue;
                foreach (var keyVal in subNode.GetValues("key"))
                {
                    var parts = keyVal.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2)
                        continue;
                    if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var isp))
                        continue;
                    if (parts[0] == "0")
                        vacIsp = isp;
                    else if (parts[0] == "1")
                        seaLevelIsp = isp;
                }
                break; // only one atmosphereCurve
            }

            // If sea-level ISP absent, default to vacuum
            if (seaLevelIsp <= 0)
                seaLevelIsp = vacIsp;

            // thrustVectorTransformName
            var tvtn = FirstOrNull(child, "thrustVectorTransformName");

            // engineType
            var engineType = FirstOrNull(child, "engineType") ?? "LiquidFuel";

            // PROPELLANT sub-nodes
            var propellants = new List<PropellantEntry>();
            foreach (var subNode in child.Nodes)
            {
                if (!string.Equals(subNode.Name, "PROPELLANT", StringComparison.Ordinal))
                    continue;
                var pName = FirstOrNull(subNode, "name");
                if (pName is null)
                    continue;
                var ratio = 0.0;
                TryGetDouble(subNode, "ratio", out ratio);
                propellants.Add(new PropellantEntry(pName.Trim(), ratio, ReadBool(subNode, "ignoreForIsp")));
            }

            result.Add(new StockEngineSpec(
                maxThrust, vacIsp, seaLevelIsp, tvtn, propellants, engineType.Trim(),
                ModuleCurves.TryRead(child, "velCurve"),
                ModuleCurves.TryRead(child, "atmCurve"),
                ReadBool(child, "useVelCurve"),
                ReadBool(child, "useAtmCurve"),
                FirstOrNull(child, "engineID")?.Trim(),
                TryGetDouble(child, "engineAccelerationSpeed", out var accel) ? accel : null,
                TryGetDouble(child, "engineDecelerationSpeed", out var decel) ? decel : null,
                TryGetDouble(child, "flowMultCap", out var flowCap) ? flowCap : null,
                ReadBool(child, "throttleLocked"),
                !(child.GetValues("allowShutdown") is { Count: > 0 } allowVals
                    && string.Equals(allowVals[0].Trim(), "false", StringComparison.OrdinalIgnoreCase)),
                TryGetDouble(child, Periapsis.Data.Parts.Modules.ModuleEngineTuning.EcRateKey, out var ecFull) && ecFull > 0 ? ecFull : null,
                // Plans 1484 and 1531: an engine's rotor model (the keys a mod's adapted node carries).
                TryGetDouble(child, Periapsis.Data.Parts.Modules.EngineRotor.KeyRise, out var fsRise)
                    ? new RpmSpoolSpec(fsRise, TryGetDouble(child, Periapsis.Data.Parts.Modules.EngineRotor.KeyBrake, out var fsBrake) ? fsBrake : 0.0,
                        TryGetDouble(child, Periapsis.Data.Parts.Modules.EngineRotor.KeyDrain, out var fsDrain) ? fsDrain : 0.0,
                        ModuleCurves.TryRead(child, Periapsis.Data.Parts.Modules.EngineRotor.ThrottleCurveNode))
                    : null));
            if (firstOnly)
                break;
        }
        return result;
    }

    /// <summary>
    /// Try to create a <see cref="SimpleThruster"/> from the first stock engine
    /// (ModuleEngines / ModuleEnginesFX) found walking craft parts in document order.
    /// Uses vacuum ISP and the propellant with the highest ratio from the spec.
    /// Backward-compatible single-propellant path (no resource densities → no mix).
    /// </summary>
    public static bool TryCreateStockThruster(
        CraftDocument craft,
        PartCatalogue catalogue,
        out SimpleThruster thruster)
    {
        return TryCreateStockThruster(craft, catalogue, resourceDensities: null, out thruster);
    }

    /// <summary>
    /// Try to create a <see cref="SimpleThruster"/> from the first stock engine with a proper
    /// propellant mix (mass fractions from volume ratios × resource densities) and pressure-dependent Isp.
    /// When <paramref name="resourceDensities"/> is null, falls back to the single-highest-ratio propellant.
    /// </summary>
    public static bool TryCreateStockThruster(
        CraftDocument craft,
        PartCatalogue catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        out SimpleThruster thruster)
    {
        Guard.ThrowIfNull(craft);
        Guard.ThrowIfNull(catalogue);
        thruster = null!;

        foreach (var craftPart in craft.Parts)
        {
            if (!catalogue.ByName.TryGetValue(craftPart.GetPartName(), out var def))
                continue;
            if (!TryParseStockEngine(def, out var stockSpec) || stockSpec is null)
                continue;

            var spec = stockSpec;
            if (spec.VacuumIspSeconds <= 0)
                continue;

            var mdot = spec.MaxThrustNewtons / (spec.VacuumIspSeconds * SimpleThruster.StandardGravity);
            if (mdot <= 0)
                continue;

            // ignoreForIsp (plan 091): mdot above is the Isp-carrying share; the ignored propellants ride on top.
            var ispShare = IspFlowFraction(spec.Propellants, resourceDensities);
            var mix = BuildPropellantMix(spec.Propellants, resourceDensities);
            thruster = new SimpleThruster(
                mix, spec.VacuumIspSeconds, ispShare < 1.0 ? mdot / ispShare : mdot,
                vacuumIspSeconds: spec.VacuumIspSeconds,
                seaLevelIspSeconds: spec.SeaLevelIspSeconds)
            {
                ElectricChargePerKg = ElectricChargePerKg(spec, resourceDensities),
                IspMassFlowFraction = ispShare,
                IgnoredForIspNames = IgnoredPropellantNames(spec.Propellants),
            };
            return true;
        }

        return false;
    }

    /// <summary>
    /// Convert stock PROPELLANT volume ratios to mass fractions using resource densities.
    /// Zero-density propellants (electric charge) carry no mass and are left out; the fractions are
    /// renormalised over the rest (plan 082). When densities are unavailable, or every propellant has
    /// zero density, falls back to the single highest-ratio propellant.
    /// </summary>
    public static IReadOnlyList<PropellantMixEntry> BuildPropellantMix(
        IReadOnlyList<PropellantEntry> propellants,
        IReadOnlyDictionary<string, double>? resourceDensities)
    {
        if (propellants is null || propellants.Count == 0)
            return new[] { new PropellantMixEntry(DefaultResource, 1.0) };

        if (resourceDensities is null || resourceDensities.Count == 0)
            return new[] { new PropellantMixEntry(HighestRatioName(propellants) ?? DefaultResource, 1.0) };

        var totalMassRate = 0.0;
        foreach (var p in propellants)
        {
            var density = resourceDensities.TryGetValue(p.Name, out var d) ? d : 0;
            if (density > 0)
                totalMassRate += p.Ratio * density;
        }

        if (totalMassRate <= 0)
            return new[] { new PropellantMixEntry(HighestRatioName(propellants) ?? DefaultResource, 1.0) };

        var mix = new List<PropellantMixEntry>(propellants.Count);
        foreach (var p in propellants)
        {
            var density = resourceDensities.TryGetValue(p.Name, out var d) ? d : 0;
            if (density <= 0)
                continue;
            mix.Add(new PropellantMixEntry(p.Name, p.Ratio * density / totalMassRate));
        }
        return mix;
    }

    /// <summary>
    /// The share of an engine's mix mass flow that carries the Isp (plan 091 <c>[P]</c>): the mass rate
    /// <c>Σ ratio · density</c> of the propellants not marked <c>ignoreForIsp</c> over that of the whole mix. The engine
    /// equation <c>ṁ = F / (Isp · g0)</c> gives the flow of that share; each ignored propellant is drawn on top at its
    /// volume ratio. Exactly 1.0 when nothing is ignored (every rocket) or when densities are unavailable.
    /// </summary>
    public static double IspFlowFraction(
        IReadOnlyList<PropellantEntry> propellants,
        IReadOnlyDictionary<string, double>? resourceDensities)
    {
        if (propellants is null || resourceDensities is null || resourceDensities.Count == 0
            || !propellants.Any(p => p.IgnoreForIsp))
            return 1.0;

        double all = 0, kept = 0;
        foreach (var p in propellants)
        {
            var massRate = p.Ratio * (resourceDensities.TryGetValue(p.Name, out var d) && d > 0 ? d : 0);
            all += massRate;
            if (!p.IgnoreForIsp)
                kept += massRate;
        }
        return all > 0 && kept > 0 ? kept / all : 1.0;
    }

    /// <summary>Names of the propellants marked <c>ignoreForIsp</c>; null when there are none (plan 091).</summary>
    public static IReadOnlyCollection<string>? IgnoredPropellantNames(IReadOnlyList<PropellantEntry> propellants)
    {
        if (propellants is null || !propellants.Any(p => p.IgnoreForIsp))
            return null;
        return propellants.Where(p => p.IgnoreForIsp).Select(p => p.Name).ToArray();
    }

    /// <summary>
    /// Plan 1398: <see cref="ElectricChargePerKg(IReadOnlyList{PropellantEntry}, IReadOnlyDictionary{string, double}?)"/> of an engine spec, or, when a module setting tuned the engine to a given draw
    /// at full flow (<see cref="StockEngineSpec.EcRateAtFull"/>), that draw over the full mass flow <c>F / (Isp * g0)</c>: <c>EC * Isp * g0 / F</c> per kilogram, whatever the densities.
    /// </summary>
    public static double ElectricChargePerKg(StockEngineSpec spec, IReadOnlyDictionary<string, double>? resourceDensities)
    {
        if (spec.EcRateAtFull is { } rate && spec.MaxThrustNewtons > 0 && spec.VacuumIspSeconds > 0)
            return rate * spec.VacuumIspSeconds * SimpleThruster.StandardGravity / spec.MaxThrustNewtons;
        return ElectricChargePerKg(spec.Propellants, resourceDensities);
    }

    /// <summary>
    /// Electric charge units drawn per kilogram of propellant mass (plan 082). Propellant ratios are per
    /// unit of resource, so resource <i>i</i> is drawn at <c>ṁ · ratio_i / Σ(ratio_j · density_j)</c> units
    /// per second; for electric charge that is <c>ratio_EC / Σ(ratio · density)</c> per kilogram. Zero
    /// when the engine has no electric-charge propellant or the mass denominator is not positive.
    /// </summary>
    public static double ElectricChargePerKg(
        IReadOnlyList<PropellantEntry> propellants,
        IReadOnlyDictionary<string, double>? resourceDensities)
    {
        if (propellants is null || propellants.Count == 0 || resourceDensities is null)
            return 0;

        double ecRatio = 0, massRate = 0;
        foreach (var p in propellants)
        {
            if (string.Equals(p.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal))
                ecRatio += p.Ratio;
            var density = resourceDensities.TryGetValue(p.Name, out var d) ? d : 0;
            massRate += p.Ratio * density;
        }
        return ecRatio > 0 && massRate > 0 ? ecRatio / massRate : 0;
    }

    /// <summary>
    /// Electric charge per second at full thrust, by part name, for every stock engine that burns
    /// electric charge (plan 082): <c>ṁ_full · ecPerKg</c> with <c>ṁ_full = F / (Isp_vac · g0)</c>.
    /// Parts without an electric-charge propellant are absent.
    /// </summary>
    public static IReadOnlyDictionary<string, double> BuildElectricEngineRates(
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        IReadOnlyDictionary<string, double>? resourceDensities)
    {
        var rates = new Dictionary<string, double>(StringComparer.Ordinal);
        if (partCatalogue is null)
            return rates;
        foreach (var (name, def) in partCatalogue)
        {
            var rate = ElectricChargeRateAtFullThrust(def, resourceDensities);
            if (rate > 0)
                rates[name] = rate;
        }
        return rates;
    }

    /// <summary>EC per second at full thrust for one part definition; 0 when it is not an electric engine.</summary>
    public static double ElectricChargeRateAtFullThrust(
        PartDefinition definition,
        IReadOnlyDictionary<string, double>? resourceDensities)
    {
        if (!TryParseDefinitionEngine(definition, runningSecondary: false, out var spec) || spec is null) // plan 2361 (C): a supplied DLL engine's electric rate too
            return 0;
        if (spec.VacuumIspSeconds <= 0 || spec.MaxThrustNewtons <= 0)
            return 0;
        var perKg = ElectricChargePerKg(spec, resourceDensities);
        if (perKg <= 0)
            return 0;
        return spec.MaxThrustNewtons / (spec.VacuumIspSeconds * SimpleThruster.StandardGravity) * perKg;
    }

    /// <summary>
    /// Highest-ratio propellant name, ignoring electric charge when anything else is present (it is
    /// not a propellant one can carry the mass of).
    /// </summary>
    internal static string? HighestRatioName(IReadOnlyList<PropellantEntry> propellants)
    {
        string? best = null;
        var bestRatio = -1.0;
        // An ignoreForIsp propellant (intake air) is not the fuel the engine is rated on: prefer the others (plan 091).
        var anyKept = propellants.Any(p => !p.IgnoreForIsp
            && !string.Equals(p.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal));
        foreach (var p in propellants)
        {
            if (string.Equals(p.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal))
                continue;
            if (anyKept && p.IgnoreForIsp)
                continue;
            if (p.Ratio > bestRatio)
            {
                bestRatio = p.Ratio;
                best = p.Name;
            }
        }
        if (best is not null)
            return best;
        foreach (var p in propellants)
        {
            if (p.Ratio > bestRatio)
            {
                bestRatio = p.Ratio;
                best = p.Name;
            }
        }
        return best;
    }

    private static string? FirstOrNull(ConfigNode node, string key)
    {
        var v = node.GetValues(key);
        return v.Count > 0 ? v[0] : null;
    }
}
