// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;

namespace Periapsis.Data.Parts;

/// <summary>
/// Wheel type classification (plan 068).
/// </summary>
public enum WheelKind
{
    /// <summary>Motorized wheel, driven by player throttle input.</summary>
    Motorized,

    /// <summary>Free wheel or landing gear, unpowered but steerable.</summary>
    Free,

    /// <summary>Landing leg, a rigid support point with no roll or slip.</summary>
    Leg,
}

/// <summary>
/// Parsed wheel module data (plan 039a, extended in plan 068).
/// </summary>
public sealed record WheelSpec(
    string WheelName,
    double RadiusMetres,
    double SpringRatio,
    double DamperRatio,
    double SuspensionDistanceMetres,
    double MaximumLoadTonnes,
    double MaxBrakeTorque,
    double SteeringRangeDegreesOrZero,
    double WheelSpeedMax,
    bool HasMotor,
    WheelKind Kind = WheelKind.Free,
    bool KindIsFallback = false,
    bool HasBrakes = false,
    bool Deployable = false,
    string? SuspensionTransformName = null,
    string? SteeringTransformName = null,
    IReadOnlyList<Periapsis.Sim.Curves.Keyframe>? TorqueCurve = null,
    double? FrictionAdherent = null,
    IReadOnlyList<Periapsis.Sim.Curves.Keyframe>? SteeringCurve = null,
    bool AutoSteeringAdjust = true,
    double? FrictionPeak = null,
    double? StressTolerance = null,
    double? ImpactTolerance = null,
    string? DamagedTransformName = null,
    string? UndamagedTransformName = null,
    bool SpinAboutZ = false,
    double SpinScale = 1.0,
    string? ModelColliderName = null,
    (double X, double Y, double Z)? SuspensionAxisLocal = null,
    IReadOnlyList<Periapsis.Sim.Curves.Keyframe>? SteeringMaxAngleCurve = null)
{
    /// <summary>
    /// Plan 430: the sustained load a wheel or leg carries before it breaks, from <c>ModuleWheelDamage.stressTolerance</c> (kilonewtons <c>[H]</c>: the config gives
    /// the number, not the unit). Null when the module is absent or the value is 10^7 or more (the three stock parts that say 99,999,999 cannot break by load).
    /// </summary>
    public double? StressLimitKilonewtons => StressTolerance is { } s && s > 0 && s < UnbreakableThreshold ? s : null;

    /// <summary>Plan 430: the peak load of one touchdown a wheel or leg survives, from <c>ModuleWheelDamage.impactTolerance</c> (kilonewtons <c>[H]</c>), or null.</summary>
    public double? ImpactLimitKilonewtons => ImpactTolerance is { } i && i > 0 && i < UnbreakableThreshold ? i : null;

    /// <summary>A tolerance at or above this reads as "cannot break" (the stock 99,999,999).</summary>
    public const double UnbreakableThreshold = 1.0e7;

    /// <summary>
    /// Maximum load in newtons.
    /// [H] The config value appears to be in tonnes-force; converted as: tonnes * 1000 kg/t * 9.81 m/s².
    /// </summary>
    public double MaximumLoadNewtons => MaximumLoadTonnes * 1000.0 * 9.81;
}

/// <summary>
/// Parse wheel-module data from PART definitions (plan 039a).
/// </summary>
public static class WheelPartData
{
    /// <summary>
    /// Per-part wheel data, keyed by <see cref="PartDefinition.JoinKey"/>.
    /// A part with no active wheel module is absent from the result.
    /// Parsing is done via <see cref="TryParseWheel"/>, the single source of truth
    /// for wheel module extraction.
    /// </summary>
    public static IReadOnlyDictionary<string, WheelSpec> BuildByPartName(
        IReadOnlyList<PartDefinition> parts)
    {
        Guard.ThrowIfNull(parts);
        ColliderWheelPrewarm?.Invoke(parts); // Plan 2240: the mod layer may read the parts' wheel models ahead (the same specs, in parallel)

        var byName = new Dictionary<string, WheelSpec>(StringComparer.Ordinal);

        foreach (var def in parts)
        {
            if (TryParseWheel(def, out var spec))
                byName[def.JoinKey] = spec;
        }

        return byName;
    }

    /// <summary>
    /// Parse wheel module data from a part definition.
    /// Returns false and leaves <paramref name="spec"/> unchanged if no wheel module is found.
    /// </summary>
    public static bool TryParseWheel(PartDefinition definition, out WheelSpec spec)
    {
        Guard.ThrowIfNull(definition);
        spec = null!;

        foreach (var node in definition.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;

            var names = node.GetValues("name");
            if (names.Count == 0)
                continue;

            var moduleName = names[0].Trim();

            // Look for ModuleWheelBase to determine wheel properties
            if (string.Equals(moduleName, "ModuleWheelBase", StringComparison.Ordinal))
            {
                var radiusMetres = TryGetDouble(node, "radius", 0.5); // fallback default
                var wheelName = FirstOrNull(node, "wheelTransformName") ?? "wheel";

                // Extract wheel kind from wheelType key (plan 068).
                var (kind, kindIsFallback) = ParseWheelKind(FirstOrNull(node, "wheelType"));
                // [H] low-slip friction coefficient of the slip-speed friction model (plan 068).
                double? frictionAdherent = FirstOrNull(node, "frictionAdherent") is { } fa
                    && double.TryParse(fa.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var faValue)
                    ? faValue
                    : null;

                // Plan 333: the slip model's peak friction, the grip a driven wheel can use once it slips a little.
                double? frictionPeak = FirstOrNull(node, "frictionPeak") is { } fp
                    && double.TryParse(fp.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var fpValue)
                    ? fpValue
                    : null;

                // Now extract suspension, motor, braking, and steering data from sibling MODULE nodes.
                var springRatio = 28.0; // default
                var damperRatio = 2.0;
                var suspensionDistance = 0.2;
                var maximumLoad = 10.0;
                var maxBrakeTorque = 2.0;
                var steeringRange = 0.0;
                var wheelSpeedMax = 20.0;
                var hasMotor = false;
                var hasBrakes = false;
                var deployable = false;
                IReadOnlyList<Periapsis.Sim.Curves.Keyframe>? torqueCurve = null;
                IReadOnlyList<Periapsis.Sim.Curves.Keyframe>? steeringCurve = null;
                IReadOnlyList<Periapsis.Sim.Curves.Keyframe>? steeringMaxAngleCurve = null;
                var autoSteeringAdjust = true; // plan 228: a part that states nothing saves True when placed
                string? suspensionTransformName = null;
                string? steeringTransformName = null;
                double? stressTolerance = null;
                double? impactTolerance = null;
                string? damagedTransformName = null;
                string? undamagedTransformName = null;

                // Find sibling MODULE nodes with suspension, motor, steering, brake, and deployment data.
                foreach (var sibling in definition.SourceNode.Nodes)
                {
                    if (!string.Equals(sibling.Name, "MODULE", StringComparison.Ordinal))
                        continue;

                    var siblingNames = sibling.GetValues("name");
                    if (siblingNames.Count == 0)
                        continue;

                    var siblingModule = siblingNames[0].Trim();

                    if (string.Equals(siblingModule, "ModuleWheelSuspension", StringComparison.Ordinal))
                    {
                        springRatio = TryGetDouble(sibling, "springRatio", springRatio);
                        damperRatio = TryGetDouble(sibling, "damperRatio", damperRatio);
                        suspensionDistance = TryGetDouble(sibling, "suspensionDistance", suspensionDistance);
                        maximumLoad = TryGetDouble(sibling, "maximumLoad", maximumLoad);
                        suspensionTransformName = FirstOrNull(sibling, "suspensionTransformName");
                    }
                    else if (string.Equals(siblingModule, "ModuleWheelMotor", StringComparison.Ordinal) ||
                             string.Equals(siblingModule, "ModuleWheelMotorSteering", StringComparison.Ordinal))
                    {
                        // ModuleWheelMotorSteering (e.g. the XL3) is the combined variant, but in
                        // the corpus it carries no steeringRange/caliperTransformName of its own —
                        // that part simply has no steering hinge (steeringTorque there is a
                        // differential-braking effect, not a literal turning transform). A separate
                        // ModuleWheelSteering block, when present, is still the only steering source.
                        hasMotor = true;
                        wheelSpeedMax = TryGetDouble(sibling, "wheelSpeedMax", wheelSpeedMax);
                        torqueCurve = ParseCurveChild(sibling, "torqueCurve") ?? torqueCurve;
                    }
                    else if (string.Equals(siblingModule, "ModuleWheelBrakes", StringComparison.Ordinal))
                    {
                        hasBrakes = true;
                        maxBrakeTorque = TryGetDouble(sibling, "maxBrakeTorque", maxBrakeTorque);
                    }
                    else if (string.Equals(siblingModule, "ModuleWheelSteering", StringComparison.Ordinal))
                    {
                        steeringRange = TryGetDouble(sibling, "steeringRange", 0.0);
                        steeringCurve = ParseCurveChild(sibling, "steeringCurve");
                        // Plan 1744: the speed limit on the steering. steeringCurve is a flat 20 on every stock wheel; this curve is the fraction of
                        // steeringRange the wheel may turn at each ground speed (1.0 at rest, 0.12 at 20 m/s on the TR-2L).
                        steeringMaxAngleCurve = ParseCurveChild(sibling, "steeringMaxAngleCurve");
                        autoSteeringAdjust = FirstOrNull(sibling, "autoSteeringAdjust") is not { } autoText
                            || string.Equals(autoText.Trim(), "true", StringComparison.OrdinalIgnoreCase);
                        steeringTransformName = FirstOrNull(sibling, "caliperTransformName");
                    }
                    else if (string.Equals(siblingModule, "ModuleWheelDeployment", StringComparison.Ordinal))
                    {
                        deployable = true;
                    }
                    else if (string.Equals(siblingModule, "ModuleWheelDamage", StringComparison.Ordinal))
                    {
                        // Plan 430: the break limits and the transform that shows the damage.
                        stressTolerance = FirstOrNull(sibling, "stressTolerance") is { } st
                            && double.TryParse(st.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var stv) ? stv : null;
                        impactTolerance = FirstOrNull(sibling, "impactTolerance") is { } it
                            && double.TryParse(it.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var itv) ? itv : null;
                        damagedTransformName = FirstOrNull(sibling, "damagedTransformName");
                        undamagedTransformName = FirstOrNull(sibling, "undamagedTransformName");
                    }
                }

                // Plans 1484 and 1531: a wheel a mod maps to this stock node can take its radius and travel from the wheel collider chunk of its model (the mod's reader, IPeriapsisMod.ResolvePartModels), which the session read before it parsed the wheel.
                var modelCollider = FirstOrNull(node, WheelModelKeys.ColliderName)?.Trim();
                (double X, double Y, double Z)? suspensionAxis = null;
                if (FirstOrNull(node, WheelModelKeys.ModelGeometry) is not null && definition.WheelModelGeometry is { } geometry)
                {
                    radiusMetres = geometry.Radius;
                    suspensionDistance = geometry.SuspensionDistance;
                    suspensionAxis = (geometry.DownX, geometry.DownY, geometry.DownZ); // the collider's own down: the suspension need not run along the part's -Y
                }

                spec = new WheelSpec(
                    wheelName,
                    radiusMetres,
                    springRatio,
                    damperRatio,
                    suspensionDistance,
                    maximumLoad,
                    maxBrakeTorque,
                    steeringRange,
                    wheelSpeedMax,
                    hasMotor,
                    kind,
                    kindIsFallback,
                    hasBrakes,
                    deployable,
                    suspensionTransformName,
                    steeringTransformName,
                    torqueCurve,
                    frictionAdherent,
                    steeringCurve,
                    autoSteeringAdjust,
                    frictionPeak,
                    stressTolerance,
                    impactTolerance,
                    damagedTransformName,
                    undamagedTransformName,
                    string.Equals(FirstOrNull(node, WheelModelKeys.SpinAxisZ)?.Trim(), "True", StringComparison.OrdinalIgnoreCase),
                    TryGetDouble(node, WheelModelKeys.SpinScale, 1.0),
                    modelCollider,
                    suspensionAxis,
                    steeringMaxAngleCurve);
                return true;
            }
        }

        // Plan 1799: a part whose wheel is a mod module's own WheelCollider (no stock ModuleWheelBase) takes the spec its model's collider gives, when
        // the native mod layer supplies one (ColliderWheelSource; null without the layer).
        if (ColliderWheelSource?.Invoke(definition) is { } colliderSpec)
        {
            spec = colliderSpec;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Plan 1799: the wheel spec of a part whose wheel is a WheelCollider in a mod's model (no stock wheel module), or null. Set by the native mod layer
    /// (<c>modhost/</c>), which knows which modules a loaded DLL supplies and reads the model; the sim's wheel contact then runs on it, and the live
    /// values (radius, travel, spring, torques) follow the collider each step. Null by default: a build without the layer has no such wheels.
    /// </summary>
    public static Func<PartDefinition, WheelSpec?>? ColliderWheelSource { get; set; }

    /// <summary>
    /// Plan 2240: called by <see cref="BuildByPartName"/> with the part list before the parts are parsed, so that the native mod layer can read the
    /// models of the parts that may carry a collider in parallel (its results are the ones <see cref="ColliderWheelSource"/> gives). Null by default.
    /// </summary>
    public static Action<IReadOnlyList<PartDefinition>>? ColliderWheelPrewarm { get; set; }

    /// <summary>
    /// Parse wheel kind from the wheelType config value.
    /// Returns (kind, isFallback) where isFallback is true if the value was missing or unknown.
    /// [H] The wheelType values MOTORIZED, FREE, LEG are assumed based on the reference corpus.
    /// </summary>
    /// <summary>
    /// A curve child node (the motor's <c>torqueCurve</c>, the steering's <c>steeringCurve</c>) as
    /// (time, value) keyframes (plan 068), or null. [H] <c>steeringCurve</c> is the steering
    /// angle limit in degrees against ground speed in m/s.
    /// [H] time is ground speed in m/s and value is motor torque in kN·m: across the four stock
    /// motorized wheels the value scales with wheel size (0.17 to 25) and each curve reaches zero
    /// near that wheel's <c>wheelSpeedMax</c>. Only the first two fields of a key are read: after
    /// comment stripping the corpus has 3-field keys (<c>10  0.66 0</c>) that the strict
    /// <see cref="Config.CurveNode"/> parser rejects.
    /// </summary>
    private static IReadOnlyList<Periapsis.Sim.Curves.Keyframe>? ParseCurveChild(ConfigNode module, string curveName)
    {
        foreach (var child in module.Nodes)
        {
            if (!string.Equals(child.Name, curveName, StringComparison.Ordinal))
                continue;
            var keys = new List<Periapsis.Sim.Curves.Keyframe>();
            foreach (var value in child.GetValues("key"))
            {
                var fields = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length >= 2
                    && double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var t)
                    && double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    keys.Add(Periapsis.Sim.Curves.Keyframe.Implicit(t, v));
            }
            return keys.Count > 0 ? keys : null;
        }
        return null;
    }

    private static (WheelKind kind, bool isFallback) ParseWheelKind(string? wheelTypeValue)
    {
        if (string.IsNullOrWhiteSpace(wheelTypeValue))
            return (WheelKind.Free, true);

        var normalized = wheelTypeValue.Trim();
        if (string.Equals(normalized, "MOTORIZED", StringComparison.OrdinalIgnoreCase))
            return (WheelKind.Motorized, false);
        if (string.Equals(normalized, "FREE", StringComparison.OrdinalIgnoreCase))
            return (WheelKind.Free, false);
        if (string.Equals(normalized, "LEG", StringComparison.OrdinalIgnoreCase))
            return (WheelKind.Leg, false);

        // Unknown value: default to Free and mark as fallback
        return (WheelKind.Free, true);
    }

    private static string? FirstOrNull(ConfigNode node, string key)
    {
        var v = node.GetValues(key);
        return v.Count > 0 ? v[0] : null;
    }

    private static double TryGetDouble(ConfigNode node, string key, double fallback)
    {
        var vals = node.GetValues(key);
        if (vals.Count == 0)
            return fallback;
        return double.TryParse(
            vals[0],
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var result)
            ? result
            : fallback;
    }
}
