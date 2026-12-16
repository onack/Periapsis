// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Aggregates activated engines into a combined thruster (plan 046 Phase A).
/// Pure static helper — no state, no side effects.
/// </summary>
/// <remarks>
/// Each activated engine part contributes its max thrust and mass flow. The combined thruster has:
/// <list type="bullet">
/// <item>Thrust = Σ maxThrust</item>
/// <item>Mass flow = Σ ṁ</item>
/// <item>Effective Isp = F / (Σṁ · g₀)</item>
/// <item>Propellant = highest-ratio propellant from the largest-thrust engine</item>
/// </list>
/// </remarks>
public static class ActiveEngines
{
    // Plan 456: the feed-group key of an engine's propellant mix, worked out once per parsed engine spec (it formatted every ratio as text on every call).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StockEngineSpec, string> MixSignatures = new();

    /// <summary>
    /// The part's definition from the catalogue bound to the part switch subtypes the part is set to (plan 1390): a subtype's <c>MODULE { IDENTIFIER, DATA }</c> data
    /// (a different thrust, propellants or Isp per subtype) reaches the thruster this way.
    /// </summary>
    private static bool TryGetBound(IReadOnlyDictionary<string, PartDefinition> partCatalogue, CraftAssemblyPart part, out PartDefinition def)
    {
        if (part.PartName is not null && partCatalogue.TryGetValue(part.PartName, out var found))
        {
            def = part.BoundDefinition(found);
            return true;
        }
        def = null!;
        return false;
    }

    /// <summary>
    /// Build a combined thruster from the activated engine parts.
    /// Returns null when no activated engine is found (no thrust available → coast).
    /// </summary>
    /// <param name="parts">Assembly parts for the vessel.</param>
    /// <param name="activatedPartIds">Set of activated part instance ids.</param>
    /// <param name="partCatalogue">Part definitions keyed by part name (join key).</param>
    /// <param name="resourceDensities">Resource densities (kg per unit) for propellant mix conversion.</param>
    /// <param name="thrustLimits">Per-engine thrust limits (0..1) by part instance id (plan 072b). Default 1.0 when absent.</param>
    /// <param name="engineModes">Per-part running-secondary flags by part instance id (plan 092); absent = primary mode.</param>
    /// <param name="flamedOutPartIds">Jet engines flamed out in thin air (plan 369); their terms carry <see cref="JetEngineTerm.FlamedOut"/>.</param>
    public static SimpleThruster? BuildThruster(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string> activatedPartIds,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        IReadOnlyDictionary<string, double>? resourceDensities = null,
        IReadOnlyDictionary<string, double>? thrustLimits = null,
        IReadOnlyDictionary<string, bool>? engineModes = null,
        ISet<string>? flamedOutPartIds = null)
    {
        if (parts is null || parts.Count == 0)
            return null;
        return BuildThrusterOver(parts, parts, activatedPartIds, partCatalogue, resourceDensities, thrustLimits, engineModes, flamedOutPartIds);
    }

    /// <summary>
    /// The thruster of the activated parts among <paramref name="candidates"/> (in the order given). <see cref="BuildThrusterGroups"/> passes only the
    /// engines of one group instead of scanning the whole part list for each group (plan 391); the sum runs over the same parts in the same order.
    /// </summary>
    private static SimpleThruster? BuildThrusterOver(
        IEnumerable<CraftAssemblyPart> candidates,
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string> activatedPartIds,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        IReadOnlyDictionary<string, double>? thrustLimits,
        IReadOnlyDictionary<string, bool>? engineModes,
        ISet<string>? flamedOutPartIds)
    {
        if (parts is null || parts.Count == 0)
            return null;
        if (activatedPartIds is null || activatedPartIds.Count == 0)
            return null;
        if (partCatalogue is null || partCatalogue.Count == 0)
            return null;

        var totalThrustN = 0.0;
        var totalMassFlow = 0.0;
        // Σ F/(Isp·g0): the flow of the Isp-carrying propellants. Equals totalMassFlow for a rocket (plan 091).
        var totalIspFlow = 0.0;
        var jetTerms = new List<JetEngineTerm>();
        var anyJet = false;
        IReadOnlyCollection<string>? bestIgnored = null;
        IReadOnlyList<PropellantMixEntry>? bestMix = null;
        var bestMixThrust = 0.0;
        // ṁ-weighted Isp sums: fixed-flow engines combine as Σ(Isp·ṁ)/Σṁ at any pressure.
        double vacIspFlowSum = 0, slIspFlowSum = 0;
        string? bestPropellant = null;
        var bestPropellantThrust = 0.0;
        // Σ(ṁ · EC per kg): the group's EC per kg is this over Σṁ (plan 082).
        var ecFlowSum = 0.0;

        foreach (var part in candidates)
        {
            if (!activatedPartIds.Contains(part.PartInstanceId))
                continue;
            if (!TryGetBound(partCatalogue, part, out var def))
                continue;

            // Apply thrust limit (plan 072b): default 1.0 when no limit set
            var limit = thrustLimits is not null && thrustLimits.TryGetValue(part.PartInstanceId, out var l)
                ? System.Math.Clamp(l, 0.0, 1.0) : 1.0;

            // Try stock engine first, then demo.engine. The mode is the part's current one (plan 092).
            if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, IsSecondary(engineModes, part.PartInstanceId), out var stockSpec) && stockSpec is not null)
            {
                if (stockSpec.VacuumIspSeconds <= 0)
                    continue;

                // Plan 2055: a DLL module's rescale of this part (TweakScale's exponent on maxThrust) scales the thrust and so the fuel flow below.
                var thrustN = stockSpec.MaxThrustNewtons * limit * part.EngineThrustFactor;
                if (thrustN <= 0)
                    continue;

                // ṁ = F / (Isp · g₀) with F already limited, so fuel flow scales with the limit.
                var ispMdot = thrustN / (stockSpec.VacuumIspSeconds * SimpleThruster.StandardGravity);
                if (ispMdot <= 0)
                    continue;

                // ignoreForIsp (plan 091 [P]): ispMdot is the flow of the non-ignored propellants; each ignored one
                // (intake air) is drawn on top at its volume ratio, so the mix flow is larger. 1.0 for a rocket.
                var ispShare = DemoEngineModule.IspFlowFraction(stockSpec.Propellants, resourceDensities);
                var mdot = ispShare < 1.0 ? ispMdot / ispShare : ispMdot;

                totalThrustN += thrustN;
                totalMassFlow += mdot;
                totalIspFlow += ispMdot;
                vacIspFlowSum += stockSpec.VacuumIspSeconds * ispMdot;
                slIspFlowSum += stockSpec.SeaLevelIspSeconds * ispMdot;
                ecFlowSum += mdot * DemoEngineModule.ElectricChargePerKg(stockSpec, resourceDensities);

                var isJet = (stockSpec.UseVelCurve && stockSpec.VelCurve is not null)
                            || (stockSpec.UseAtmCurve && stockSpec.AtmCurve is not null);
                anyJet |= isJet;
                jetTerms.Add(new JetEngineTerm(
                    thrustN,
                    stockSpec.UseVelCurve ? stockSpec.VelCurve : null,
                    stockSpec.UseAtmCurve ? stockSpec.AtmCurve : null,
                    stockSpec.FlowMultCap,
                    flamedOutPartIds is not null && flamedOutPartIds.Contains(part.PartInstanceId)));

                if (thrustN > bestMixThrust)
                {
                    bestMixThrust = thrustN;
                    bestMix = DemoEngineModule.BuildPropellantMix(stockSpec.Propellants, resourceDensities);
                    bestIgnored = DemoEngineModule.IgnoredPropellantNames(stockSpec.Propellants);
                }

                if (thrustN > bestPropellantThrust)
                {
                    bestPropellantThrust = thrustN;
                    bestPropellant = FindHighestRatioPropellant(stockSpec.Propellants);
                }
            }
            else if (DemoEngineModule.TryFindOnPart(def, out var demoSpec))
            {
                if (demoSpec.IspSeconds <= 0 || demoSpec.MassFlowKgPerSec <= 0)
                    continue;

                var thrustN = demoSpec.IspSeconds * SimpleThruster.StandardGravity * demoSpec.MassFlowKgPerSec * limit;
                var limitedMdot = demoSpec.MassFlowKgPerSec * limit;

                totalThrustN += thrustN;
                totalMassFlow += limitedMdot;
                totalIspFlow += limitedMdot;
                jetTerms.Add(new JetEngineTerm(thrustN, null, null));
                vacIspFlowSum += demoSpec.IspSeconds * limitedMdot;
                slIspFlowSum += demoSpec.IspSeconds * limitedMdot;

                if (thrustN > bestPropellantThrust)
                {
                    bestPropellantThrust = thrustN;
                    bestPropellant = demoSpec.Resource;
                }
            }
        }

        if (totalThrustN <= 0 || totalMassFlow <= 0)
            return null;

        // For a rocket totalIspFlow == totalMassFlow bit for bit, so every figure below is what it was before plan 091.
        if (bestMix is not null && bestMix.Count > 0)
        {
            return new SimpleThruster(
                bestMix,
                specificImpulseSeconds: totalThrustN / (totalIspFlow * SimpleThruster.StandardGravity),
                propellantMassFlowKgPerSec: totalMassFlow,
                vacuumIspSeconds: vacIspFlowSum / totalIspFlow,
                seaLevelIspSeconds: slIspFlowSum / totalIspFlow)
            {
                ElectricChargePerKg = ecFlowSum / totalMassFlow,
                IspMassFlowFraction = totalIspFlow / totalMassFlow,
                IgnoredForIspNames = bestIgnored,
                JetTerms = anyJet ? jetTerms : null,
            };
        }

        var propellant = bestPropellant ?? DemoEngineModule.DefaultResource;
        return new SimpleThruster(propellant,
            specificImpulseSeconds: totalThrustN / (totalMassFlow * SimpleThruster.StandardGravity),
            propellantMassFlowKgPerSec: totalMassFlow)
        {
            ElectricChargePerKg = ecFlowSum / totalMassFlow,
            JetTerms = anyJet ? jetTerms : null,
        };
    }

    /// <summary>Plan 2373 C: an engine part's push direction in its own model frame: the model's thrust transforms' (<see cref="Periapsis.Data.Parts.PartDefinition.EngineThrustAxis"/>), else +Y.</summary>
    public static Vec3 PushAxisModel(PartDefinition def) =>
        def.EngineThrustAxis is { } a ? new Vec3(a.X, a.Y, a.Z) : Vec3.UnitY;

    /// <summary>Plan 2373 C: the push axes of a group's engines (<see cref="PushAxisModel"/>), or null when all are +Y (the usual stack, no list made).</summary>
    private static IReadOnlyList<Vec3>? PushAxesOf(IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyList<int> engineIndices, IReadOnlyDictionary<string, PartDefinition> partCatalogue)
    {
        Vec3[]? axes = null;
        for (var e = 0; e < engineIndices.Count; e++)
        {
            if (!TryGetBound(partCatalogue, parts[engineIndices[e]], out var def) || def.EngineThrustAxis is null)
                continue;
            if (axes is null)
            {
                axes = new Vec3[engineIndices.Count];
                for (var k = 0; k < axes.Length; k++)
                    axes[k] = Vec3.UnitY;
            }
            axes[e] = PushAxisModel(def);
        }
        return axes;
    }

    /// <summary>
    /// The vessel's thrust axis in the BODY frame (plan 089): the normalised sum, over the activated engines, of each
    /// engine's limited thrust times its own push axis in body terms (plan 2373 C: the model's thrust transforms, <see cref="PushAxisModel"/>, +Y for most engines) (<c>PartAxisToBody(LocalPose.Rotation, UnitY)</c>,
    /// doc 23 section 2 rule 2). An engine pushes along its part +Y whatever the vessel's nose is, so a VAB stack
    /// (identity rotations) gives body +Z exactly and an SPH plane (engine +Y turned onto assembly +Z) gives body -Y.
    /// Returns body +Z when no engine counts or the weighted sum cancels (opposed engines).
    /// </summary>
    /// <remarks>
    /// Uses the same engine selection and thrust-limit rules as <see cref="BuildThruster"/>, so the axis weights each
    /// engine by the thrust the combined thruster actually credits it. Off-axis engines are averaged; per-engine torque
    /// from thrust offset is not modelled (plan 089, out of scope).
    /// </remarks>
    /// <param name="parts">Assembly parts for the vessel.</param>
    /// <param name="activatedPartIds">Set of activated part instance ids.</param>
    /// <param name="partCatalogue">Part definitions keyed by part name (join key).</param>
    /// <param name="thrustLimits">Per-engine thrust limits (0..1) by part instance id. Default 1.0 when absent.</param>
    /// <param name="engineModes">Per-part running-secondary flags by part instance id (plan 092); absent = primary mode.</param>
    public static Vec3 ThrustAxisBody(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string> activatedPartIds,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        IReadOnlyDictionary<string, double>? thrustLimits = null,
        IReadOnlyDictionary<string, bool>? engineModes = null)
    {
        if (parts is null || activatedPartIds is null || partCatalogue is null)
            return Vec3.UnitZ;

        var weighted = Vec3.Zero;
        var totalThrustN = 0.0;
        foreach (var part in parts)
        {
            if (!activatedPartIds.Contains(part.PartInstanceId))
                continue;
            if (!TryGetBound(partCatalogue, part, out var def))
                continue;

            var limit = thrustLimits is not null && thrustLimits.TryGetValue(part.PartInstanceId, out var l)
                ? System.Math.Clamp(l, 0.0, 1.0) : 1.0;

            double thrustN;
            if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, IsSecondary(engineModes, part.PartInstanceId), out var stockSpec) && stockSpec is not null)
            {
                if (stockSpec.VacuumIspSeconds <= 0)
                    continue;
                thrustN = stockSpec.MaxThrustNewtons * limit * part.EngineThrustFactor; // plan 2055: a rescaled engine (see the first use above)
            }
            else if (DemoEngineModule.TryFindOnPart(def, out var demoSpec))
            {
                if (demoSpec.IspSeconds <= 0 || demoSpec.MassFlowKgPerSec <= 0)
                    continue;
                thrustN = demoSpec.IspSeconds * SimpleThruster.StandardGravity * demoSpec.MassFlowKgPerSec * limit;
            }
            else
            {
                continue;
            }

            if (thrustN <= 0)
                continue;

            var axis = CraftAssembly.PartAxisToBody(part.LocalPose.Rotation, def.EngineThrustAxis is null ? Vec3.UnitY : part.Flipped(PushAxisModel(def)));
            weighted += axis * thrustN;
            totalThrustN += thrustN;
        }

        // Relative epsilon: opposed engines cancel to rounding noise, which scales with the thrust summed.
        if (totalThrustN <= 0 || weighted.Magnitude < totalThrustN * 1e-9)
            return Vec3.UnitZ;
        return weighted.Normalized;
    }

    /// <summary>
    /// Find engine parts among the activated set. Returns their indices in the parts list.
    /// </summary>
    public static IReadOnlyList<int> FindActivatedEngineIndices(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string> activatedPartIds,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue)
    {
        var indices = new List<int>();
        if (parts is null || activatedPartIds is null || partCatalogue is null)
            return indices;

        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (!activatedPartIds.Contains(part.PartInstanceId))
                continue;
            if (!TryGetBound(partCatalogue, part, out var def))
                continue;

            if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, false, out var stockSpec) && stockSpec is not null
                && stockSpec.VacuumIspSeconds > 0 && stockSpec.MaxThrustNewtons > 0)
            {
                indices.Add(i);
            }
            else if (DemoEngineModule.TryFindOnPart(def, out var demoSpec)
                     && demoSpec.IspSeconds > 0 && demoSpec.MassFlowKgPerSec > 0)
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    /// <summary>
    /// Whether any part in the craft has a valid engine spec (stock or demo.engine).
    /// Used at spawn to decide the fallback: if no part has a valid istg, activate all engines.
    /// </summary>
    public static bool AnyEngineHasValidStage(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue)
    {
        if (parts is null || partCatalogue is null)
            return false;

        foreach (var part in parts)
        {
            if (part.Stage is int stage && stage >= 0)
            {
                if (TryGetBound(partCatalogue, part, out var def))
                {
                    if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, false, out var stockSpec) && stockSpec is not null
                        && stockSpec.VacuumIspSeconds > 0)
                        return true;
                    if (DemoEngineModule.TryFindOnPart(def, out var demoSpec)
                        && demoSpec.IspSeconds > 0)
                        return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Collect all engine part instance ids (for the fallback: activate all engines when no valid istg).
    /// </summary>
    public static HashSet<string> CollectAllEnginePartIds(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (parts is null || partCatalogue is null)
            return ids;

        foreach (var part in parts)
        {
            if (!TryGetBound(partCatalogue, part, out var def))
                continue;

            if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, false, out var stockSpec) && stockSpec is not null
                && stockSpec.VacuumIspSeconds > 0)
            {
                // Plan 411: a throttle-locked engine (a solid booster) never lights by itself; it needs staging or an explicit Activate.
                if (stockSpec.ThrottleLocked)
                    continue;
                ids.Add(part.PartInstanceId);
            }
            else if (DemoEngineModule.TryFindOnPart(def, out var demoSpec)
                     && demoSpec.IspSeconds > 0)
            {
                ids.Add(part.PartInstanceId);
            }
        }

        return ids;
    }

    /// <summary>Whether the part instance runs its secondary mode (plan 092). Sparse map: absent = primary.</summary>
    internal static bool IsSecondary(IReadOnlyDictionary<string, bool>? engineModes, string partInstanceId) =>
        engineModes is not null && engineModes.TryGetValue(partInstanceId, out var secondary) && secondary;

    private static string? FindHighestRatioPropellant(IReadOnlyList<PropellantEntry> propellants)
    {
        if (propellants is null || propellants.Count == 0)
            return null;
        return DemoEngineModule.HighestRatioName(propellants);
    }

    /// <summary>
    /// One group of activated engines that share a feed section (plan 046 Phase B).
    /// All engines in a group drain from the same set of tanks.
    /// </summary>
    public sealed class ThrusterGroup
    {
        public ThrusterGroup(
            SimpleThruster thruster,
            HashSet<int> feedTankIndices,
            IReadOnlyList<int> enginePartIndices,
            IReadOnlyList<Vec3>? enginePushAxes = null)
        {
            Thruster = thruster;
            FeedTankIndices = feedTankIndices;
            EnginePartIndices = enginePartIndices;
            EnginePushAxes = enginePushAxes;
        }

        public SimpleThruster Thruster { get; }
        public HashSet<int> FeedTankIndices { get; }
        public IReadOnlyList<int> EnginePartIndices { get; }

        /// <summary>
        /// Plan 2373 C: each engine's push direction in its part's own model frame, parallel to <see cref="EnginePartIndices"/>
        /// (<see cref="Periapsis.Data.Parts.PartDefinition.EngineThrustAxis"/>), or null when every engine pushes along its part +Y.
        /// </summary>
        public IReadOnlyList<Vec3>? EnginePushAxes { get; }

        /// <summary>
        /// Electric charge this group's burn costs over the current session step (plan 082): EC per kg x mass
        /// flow x throttle x step length. Set by the session each step; 0 means "any charge will do". The pool is
        /// billed after the physics step, so a group that may burn with less than a step's cost gets a whole step
        /// of thrust for the scraps of charge it had (a probe on RTGs ran at 50% duty on 17% of the power).
        /// </summary>
        public double EcRequiredForStep { get; init; }

        /// <summary>
        /// The throttle this group burns at this step (plan 092): the thrust-weighted mean of its engines' spooled
        /// output fractions. Null means "the vessel throttle", so a group without spool keys, or any session that
        /// does not spool, flies exactly as before. Set by the session each step.
        /// </summary>
        public double? EffectiveThrottle { get; init; }

        /// <summary>
        /// The throttle this group's propellant flow follows (plan 225): the thrust-weighted mean of each engine's
        /// <c>min(spooled output, target)</c> fraction, so a spooling-down engine coasts on its rotor inertia without
        /// burning fuel while a spooling-up one burns at its output. Null means "same as the thrust throttle".
        /// Set by the session each step beside <see cref="EffectiveThrottle"/>.
        /// </summary>
        public double? FuelThrottle { get; init; }
    }

    /// <summary>
    /// Build thruster groups by feed set (plan 046 Phase B, plan 084).
    /// Cuts the part tree at decoupler edges into sections, then joins them along fuel lines
    /// (each line carries fuel from its source's section into its target's section, transitively).
    /// Activated engines are grouped by the set of sections they can reach, and one
    /// <see cref="ThrusterGroup"/> is returned per distinct set that has activated engines.
    /// Each group knows which tank indices it can drain from.
    /// </summary>
    /// <param name="parts">Assembly parts for the vessel.</param>
    /// <param name="activatedPartIds">Set of activated part instance ids.</param>
    /// <param name="partCatalogue">Part definitions keyed by part name.</param>
    /// <param name="decouplerPartNames">Part names that are decouplers (edges to cut).</param>
    /// <param name="inventory">Resource inventory (to map tank OwnerPartInstanceId → tank index).</param>
    /// <param name="resourceDensities">Resource densities (kg per unit) for propellant mix conversion.</param>
    /// <param name="thrustLimits">Per-engine thrust limits (0–1) by part instance id (plan 075 Block C).</param>
    /// <param name="engineModes">Per-part running-secondary flags by part instance id (plan 092); absent = primary mode.</param>
    /// <remarks>
    /// Plan 1504: the answer depends on the part list, the activated set, the catalogue, the decoupler names, the engine limits, modes, densities and
    /// flame-outs, and on which part and resource each tank has (not on how much it holds). A burning craft asked for it several times a frame (the
    /// step, the HUD's thrust and fuel readouts, the stage analysis) with the same inputs and each call built 50 groups, so the last answers are kept
    /// per thread and given again when every input is equal, compared by value. The groups are never edited by a reader.
    /// </remarks>
    public static IReadOnlyList<ThrusterGroup> BuildThrusterGroups(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string> activatedPartIds,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        HashSet<string>? decouplerPartNames,
        ResourceInventory? inventory,
        IReadOnlyDictionary<string, double>? resourceDensities = null,
        IReadOnlyDictionary<string, double>? thrustLimits = null,
        IReadOnlyDictionary<string, bool>? engineModes = null,
        ISet<string>? flamedOutPartIds = null)
    {
        if (parts is null || parts.Count == 0 || activatedPartIds is null || activatedPartIds.Count == 0
            || partCatalogue is null || partCatalogue.Count == 0)
            return BuildThrusterGroupsUncached(parts!, activatedPartIds!, partCatalogue!, decouplerPartNames, inventory, resourceDensities, thrustLimits, engineModes, flamedOutPartIds);

        var memos = _groupMemos ??= new GroupsMemo?[GroupMemoSlots];
        for (var i = 0; i < memos.Length; i++)
        {
            if (memos[i] is { } memo && memo.Matches(parts, activatedPartIds, partCatalogue, decouplerPartNames, inventory, resourceDensities, thrustLimits, engineModes, flamedOutPartIds))
                return memo.Result;
        }

        var result = BuildThrusterGroupsUncached(parts, activatedPartIds, partCatalogue, decouplerPartNames, inventory, resourceDensities, thrustLimits, engineModes, flamedOutPartIds);
        memos[_groupMemoNext] = new GroupsMemo(parts, activatedPartIds, partCatalogue, decouplerPartNames, inventory, resourceDensities, thrustLimits, engineModes, flamedOutPartIds, result);
        _groupMemoNext = (_groupMemoNext + 1) % memos.Length;
        return result;
    }

    private const int GroupMemoSlots = 6;
    [ThreadStatic] private static GroupsMemo?[]? _groupMemos;
    [ThreadStatic] private static int _groupMemoNext;

    /// <summary>One remembered <see cref="BuildThrusterGroups"/> answer with copies of the inputs it was built from (plan 1504).</summary>
    private sealed class GroupsMemo
    {
        private readonly IReadOnlyList<CraftAssemblyPart> _parts;
        private readonly int _partCount;
        private readonly HashSet<string> _activatedCopy;
        private readonly IReadOnlyDictionary<string, PartDefinition> _catalogue;
        private readonly HashSet<string>? _decouplers;
        private readonly bool _hasInventory;
        private readonly string?[] _tankOwners;
        private readonly string[] _tankResources;
        private readonly Dictionary<string, double>? _densities;
        private readonly Dictionary<string, double>? _limits;
        private readonly Dictionary<string, bool>? _modes;
        private readonly HashSet<string>? _flamedOut;
        public IReadOnlyList<ThrusterGroup> Result { get; }

        public GroupsMemo(
            IReadOnlyList<CraftAssemblyPart> parts, HashSet<string> activated, IReadOnlyDictionary<string, PartDefinition> catalogue,
            HashSet<string>? decouplers, ResourceInventory? inventory, IReadOnlyDictionary<string, double>? densities,
            IReadOnlyDictionary<string, double>? limits, IReadOnlyDictionary<string, bool>? modes, ISet<string>? flamedOut,
            IReadOnlyList<ThrusterGroup> result)
        {
            _parts = parts;
            _partCount = parts.Count;
            _activatedCopy = new HashSet<string>(activated, activated.Comparer);
            _catalogue = catalogue;
            _decouplers = decouplers;
            _hasInventory = inventory is not null;
            var tanks = inventory?.Tanks;
            _tankOwners = new string?[tanks?.Count ?? 0];
            _tankResources = new string[tanks?.Count ?? 0];
            for (var i = 0; i < _tankOwners.Length; i++)
            {
                _tankOwners[i] = tanks![i].OwnerPartInstanceId;
                _tankResources[i] = tanks[i].Definition.Name;
            }
            _densities = Copy(densities);
            _limits = Copy(limits);
            _modes = modes is null ? null : new Dictionary<string, bool>(modes.Count, StringComparer.Ordinal);
            if (modes is not null)
                foreach (var pair in modes)
                    _modes![pair.Key] = pair.Value;
            _flamedOut = flamedOut is null ? null : new HashSet<string>(flamedOut, StringComparer.Ordinal);
            Result = result;
        }

        private static Dictionary<string, double>? Copy(IReadOnlyDictionary<string, double>? source)
        {
            if (source is null)
                return null;
            var copy = new Dictionary<string, double>(source.Count, StringComparer.Ordinal);
            foreach (var pair in source)
                copy[pair.Key] = pair.Value;
            return copy;
        }

        public bool Matches(
            IReadOnlyList<CraftAssemblyPart> parts, HashSet<string> activated, IReadOnlyDictionary<string, PartDefinition> catalogue,
            HashSet<string>? decouplers, ResourceInventory? inventory, IReadOnlyDictionary<string, double>? densities,
            IReadOnlyDictionary<string, double>? limits, IReadOnlyDictionary<string, bool>? modes, ISet<string>? flamedOut)
        {
            if (!ReferenceEquals(parts, _parts) || parts.Count != _partCount
                || !ReferenceEquals(catalogue, _catalogue)
                || !ReferenceEquals(decouplers, _decouplers)
                || (inventory is not null) != _hasInventory
                || activated.Count != _activatedCopy.Count)
                return false;
            if (inventory is not null)
            {
                var tanks = inventory.Tanks;
                if (tanks.Count != _tankOwners.Length)
                    return false;
                for (var i = 0; i < _tankOwners.Length; i++)
                {
                    var tank = tanks[i];
                    if (!string.Equals(tank.OwnerPartInstanceId, _tankOwners[i], StringComparison.Ordinal)
                        || !string.Equals(tank.Definition.Name, _tankResources[i], StringComparison.Ordinal))
                        return false;
                }
            }
            foreach (var id in activated)
            {
                if (!_activatedCopy.Contains(id))
                    return false;
            }
            return SameDoubles(densities, _densities)
                && SameDoubles(limits, _limits)
                && SameBools(modes, _modes)
                && SameSet(flamedOut, _flamedOut);
        }

        private static bool SameDoubles(IReadOnlyDictionary<string, double>? now, Dictionary<string, double>? kept)
        {
            if (now is null || kept is null)
                return now is null && kept is null;
            if (now.Count != kept.Count)
                return false;
            foreach (var pair in now)
            {
                if (!kept.TryGetValue(pair.Key, out var v) || BitConverter.DoubleToInt64Bits(v) != BitConverter.DoubleToInt64Bits(pair.Value))
                    return false;
            }
            return true;
        }

        private static bool SameBools(IReadOnlyDictionary<string, bool>? now, Dictionary<string, bool>? kept)
        {
            if (now is null || kept is null)
                return now is null && kept is null;
            if (now.Count != kept.Count)
                return false;
            foreach (var pair in now)
            {
                if (!kept.TryGetValue(pair.Key, out var v) || v != pair.Value)
                    return false;
            }
            return true;
        }

        private static bool SameSet(ISet<string>? now, HashSet<string>? kept)
        {
            if (now is null || kept is null)
                return now is null && kept is null;
            if (now.Count != kept.Count)
                return false;
            foreach (var id in now)
            {
                if (!kept.Contains(id))
                    return false;
            }
            return true;
        }
    }

    private static IReadOnlyList<ThrusterGroup> BuildThrusterGroupsUncached(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string> activatedPartIds,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        HashSet<string>? decouplerPartNames,
        ResourceInventory? inventory,
        IReadOnlyDictionary<string, double>? resourceDensities,
        IReadOnlyDictionary<string, double>? thrustLimits,
        IReadOnlyDictionary<string, bool>? engineModes,
        ISet<string>? flamedOutPartIds)
    {
        if (parts is null || parts.Count == 0 || activatedPartIds is null || activatedPartIds.Count == 0)
            return Array.Empty<ThrusterGroup>();
        if (partCatalogue is null || partCatalogue.Count == 0)
            return Array.Empty<ThrusterGroup>();

        // Build feed sections by cutting the tree at decoupler edges
        var lapT = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        // Plan 391: the feed graph depends only on the part list and the decoupler set, so it is built once per list (a split or a change of
        // fuel lines gives the vessel a new list) instead of on every call; the HUD and the stage analysis call this many times a frame.
        var graph = FeedGraph.For(parts, decouplerPartNames);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.sections", ref lapT);

        // Map part instance id → section index
        var partToSection = graph.PartToSection;

        // Map tank OwnerPartInstanceId → tank indices. A part commonly owns several tanks (one
        // per resource, e.g. fuel + oxidizer), so this must be a list: a single-valued map kept
        // only the last tank of each part and silently cut the other resource off from the feed.
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.part-to-section", ref lapT);
        var tanksByOwner = TanksByOwner(inventory);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.tanks-by-owner", ref lapT);

        // Fuel lines (plan 084): the sections whose tanks each section's engines can reach.
        var reach = graph.Reach;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.reach", ref lapT);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.drop-stages", ref lapT);

        // Group activated engines by feed set: engines that reach the same sections share a group.
        var enginesByFeed = new Dictionary<string, (int[] Sections, List<int> Engines)>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (!activatedPartIds.Contains(part.PartInstanceId))
                continue;
            if (!partToSection.TryGetValue(part.PartInstanceId, out var sectionIdx))
                continue;

            // Check if this part is actually an engine
            if (!TryGetBound(partCatalogue, part, out var def))
                continue;
            var isEngine = (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, IsSecondary(engineModes, part.PartInstanceId), out var stockSpec) && stockSpec is not null && stockSpec.VacuumIspSeconds > 0)
                        || (DemoEngineModule.TryFindOnPart(def, out var demoSpec) && demoSpec.IspSeconds > 0);
            if (!isEngine)
                continue;

            var feedSections = reach[sectionIdx];
            // Plan 162: engines that burn different propellants never share a group, so a solid motor on a liquid
            // tank is not merged into the liquid engine's group (which would give it the liquid mix).
            var mixSignature = (stockSpec is not null && stockSpec.VacuumIspSeconds > 0)
                ? MixSignatures.GetValue(stockSpec, static spec => string.Join("+", spec.Propellants.Select(p => $"{p.Name}:{p.Ratio:R}:{p.IgnoreForIsp}")))
                : "demo:" + (DemoEngineModule.TryFindOnPart(def, out var demoSig) ? demoSig.Resource : "");
            var feedKey = string.Join(",", feedSections) + "|" + mixSignature;
            if (!enginesByFeed.TryGetValue(feedKey, out var entry))
            {
                entry = (feedSections, new List<int>());
                enginesByFeed[feedKey] = entry;
            }
            entry.Engines.Add(i);
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.group-engines", ref lapT);
        if (enginesByFeed.Count == 0)
            return Array.Empty<ThrusterGroup>();

        // Build one ThrusterGroup per distinct feed set
        var groups = new List<ThrusterGroup>();
        foreach (var (feedSections, engineIndices) in enginesByFeed.Values)
        {
            // Build the activated set for just this section's engines
            var sectionActivated = new HashSet<string>(StringComparer.Ordinal);
            foreach (var idx in engineIndices)
                sectionActivated.Add(parts[idx].PartInstanceId);

            var thruster = BuildThrusterOver(engineIndices.Select(ei => parts[ei]), parts, sectionActivated, partCatalogue, resourceDensities, thrustLimits, engineModes, flamedOutPartIds);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.build-thruster", ref lapT);
            if (thruster is null)
                continue;

            var feedTanks = CollectFeedTanks(parts, graph, feedSections, tanksByOwner, inventory, thruster.PropellantMix.Any(e => e.Name == IntakeAir.ResourceName));
            groups.Add(new ThrusterGroup(thruster, feedTanks, engineIndices, PushAxesOf(parts, engineIndices, partCatalogue)));
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tg.feed-tanks", ref lapT);
        }

        return groups;
    }

    /// <summary>
    /// Plan 2373 B: the feed of an engine that <see cref="BuildThrusterGroups"/> gave no group, because its thrust is zero (a hosted engine that is
    /// flamed out reports a max thrust of 0, and a group needs a thrust). Its tanks are those its feed section reaches, as a group's would be; the
    /// propellant names are the engine's own spec, not its live mix, so a flamed-out engine's stage reads its full tank as full. Null when the part is
    /// not an engine on a feed section, or there is no inventory.
    /// </summary>
    public static (FeedTankSet Tanks, IReadOnlyList<string> Mix)? FeedWithoutThrust(
        IReadOnlyList<CraftAssemblyPart> parts,
        int partIndex,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        HashSet<string>? decouplerPartNames,
        ResourceInventory? inventory)
    {
        if (parts is null || inventory is null || partIndex < 0 || partIndex >= parts.Count || partCatalogue is null || partCatalogue.Count == 0)
            return null;
        var part = parts[partIndex];
        if (!TryGetBound(partCatalogue, part, out var def))
            return null;
        IReadOnlyList<string> mix;
        if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, false, out var stockSpec) && stockSpec is not null && stockSpec.VacuumIspSeconds > 0)
            mix = stockSpec.Propellants.Select(p => p.Name).ToArray();
        else if (DemoEngineModule.TryFindOnPart(def, out var demoSpec) && demoSpec.IspSeconds > 0)
            mix = new[] { demoSpec.Resource };
        else
            return null;

        var graph = FeedGraph.For(parts, decouplerPartNames);
        if (!graph.PartToSection.TryGetValue(part.PartInstanceId, out var sectionIdx))
            return null;
        var feedTanks = CollectFeedTanks(parts, graph, graph.Reach[sectionIdx], TanksByOwner(inventory), inventory, mix.Contains(IntakeAir.ResourceName));
        return (feedTanks, mix);
    }

    /// <summary>
    /// The tanks a group whose engines reach <paramref name="feedSections"/> draws from. The set carries the stage each tank is separated at, which orders
    /// the drain (plan 365). Shared by <see cref="BuildThrusterGroups"/> and <see cref="FeedWithoutThrust"/>.
    /// </summary>
    private static FeedTankSet CollectFeedTanks(
        IReadOnlyList<CraftAssemblyPart> parts,
        FeedGraph graph,
        int[] feedSections,
        Dictionary<string, List<int>> tanksByOwner,
        ResourceInventory? inventory,
        bool drawsIntakeAir)
    {
        var sections = graph.Sections;
        var dropStages = graph.DropStages;
        // Collect feed tank indices: all tanks whose owner is in a section this group reaches.
        var feedTanks = new FeedTankSet();
        foreach (var sectionIdx in feedSections)
        {
            foreach (var partIdx in sections[sectionIdx])
            {
                if (tanksByOwner.TryGetValue(parts[partIdx].PartInstanceId, out var owned))
                {
                    feedTanks.UnionWith(owned);
                    foreach (var tankIdx in owned)
                        feedTanks.SetDropStage(tankIdx, dropStages[partIdx]);
                }
            }
        }

        // IntakeAir is ALL_VESSEL (docs/09 section 1.6, plan 091): a jet draws it from any intake tank aboard, not only
        // from the tanks of its own feed section. Every other resource keeps the section rule above.
        if (inventory is not null && drawsIntakeAir)
        {
            for (var i = 0; i < inventory.Tanks.Count; i++)
            {
                if (inventory.Tanks[i].Definition.Name == IntakeAir.ResourceName)
                    feedTanks.Add(i);
            }
        }

        // Fallback only when the inventory carries NO ownership at all (old saves, synthetic
        // vessels): whole vessel. A section that simply owns no tanks must stay dry — falling
        // back per section let an engine hung under a decoupler drink the other stage's fuel.
        if (tanksByOwner.Count == 0 && inventory is not null)
        {
            for (var i = 0; i < inventory.Tanks.Count; i++)
                feedTanks.Add(i);
        }
        return feedTanks;
    }

    /// <summary>
    /// Groups from <see cref="BuildThrusterGroups"/> that still have drainable propellant in their
    /// own feed tanks. A dry section drops out; the others keep burning (plan 046 Phase B).
    /// Checks the full propellant mix — a group is live only while every propellant in its mix
    /// still has drainable mass in its feed tanks.
    /// </summary>
    public static IReadOnlyList<ThrusterGroup> LiveGroups(
        IReadOnlyList<ThrusterGroup> groups,
        ResourceInventory inventory)
    {
        // Plan 1556: no list (and no interface enumerator) when every group is live, the case of every step of a burn: the caller is given the list it passed.
        // The answer is read-only for every caller, as every group list is.
        List<ThrusterGroup>? live = null;
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (IsGroupLive(g, inventory))
            {
                live?.Add(g);
            }
            else if (live is null)
            {
                live = new List<ThrusterGroup>(groups.Count);
                for (var j = 0; j < i; j++)
                    live.Add(groups[j]);
            }
        }
        return live ?? groups;
    }

    /// <summary>
    /// The one liveness check (plan 082): a group is live while every propellant in its mix has
    /// drainable mass in its feed tanks and, when its thruster needs electric charge, the vessel's pool
    /// holds some. Thrust, the burning set and the starved readouts all use this, so they agree.
    /// </summary>
    public static bool IsGroupLive(ThrusterGroup group, ResourceInventory inventory)
    {
        if (!inventory.HasDrainablePropellant(group.Thruster.PropellantMix, group.FeedTankIndices))
            return false;
        if (group.Thruster.ElectricChargePerKg <= 0)
            return true;
        var pool = inventory.PoolElectricCharge;
        return pool > ElectricalSystem.Epsilon && pool >= group.EcRequiredForStep - ElectricalSystem.Epsilon;
    }

    /// <summary>
    /// Per-stage engine/fuel status for the HUD (plan 046): one row per stage that still has an
    /// engine on the vessel, highest stage first. Fuel is measured over the feed section(s) of that
    /// stage's engines, in the propellant those engines burn — not by tank <c>Stage</c>, which is 0
    /// for every unstaged fuel tank and so says nothing about which stage owns the fuel.
    /// </summary>
    public static IReadOnlyList<StageEngineStatus> StageStatuses(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string>? activatedPartIds,
        HashSet<string>? burningPartIds,
        IReadOnlyDictionary<string, PartDefinition> partCatalogue,
        HashSet<string>? decouplerPartNames,
        ResourceInventory? inventory)
    {
        if (parts is null || parts.Count == 0 || partCatalogue is null)
            return Array.Empty<StageEngineStatus>();

        var engineIdsByStage = new SortedDictionary<int, HashSet<string>>();
        foreach (var part in parts)
        {
            if (part.Stage is not int stage || stage < 0)
                continue;
            if (!IsEngine(part, partCatalogue))
                continue;
            if (!engineIdsByStage.TryGetValue(stage, out var set))
                engineIdsByStage[stage] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(part.PartInstanceId);
        }

        var rows = new List<StageEngineStatus>(engineIdsByStage.Count);
        foreach (var (stage, ids) in engineIdsByStage.Reverse())
        {
            var active = 0;
            var burning = 0;
            foreach (var id in ids)
            {
                if (activatedPartIds is not null && activatedPartIds.Contains(id))
                    active++;
                if (burningPartIds is not null && burningPartIds.Contains(id))
                    burning++;
            }

            // Treat every engine of the stage as "activated" just for the feed lookup, so an
            // unfired stage still shows how much fuel is waiting for it.
            double fraction = 0;
            var groups = BuildThrusterGroups(parts, ids, partCatalogue, decouplerPartNames, inventory);
            if (inventory is not null && groups.Count > 0)
            {
                var feed = new HashSet<int>();
                var mixNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (var g in groups)
                {
                    feed.UnionWith(g.FeedTankIndices);
                    foreach (var entry in g.Thruster.IspPropellantMix)
                        mixNames.Add(entry.Name);
                }
                double amount = 0, max = 0;
                foreach (var i in feed)
                {
                    var t = inventory.Tanks[i];
                    if (!mixNames.Contains(t.Definition.Name))
                        continue;
                    amount += t.Amount;
                    max += t.MaxAmount;
                }
                if (max > 0)
                    fraction = amount / max;
            }

            rows.Add(new StageEngineStatus(stage, ids.Count, active, burning, fraction));
        }
        return rows;
    }

    private static bool IsEngine(CraftAssemblyPart part, IReadOnlyDictionary<string, PartDefinition> partCatalogue)
    {
        if (!TryGetBound(partCatalogue, part, out var def))
            return false;
        return (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, false, out var stockSpec) && stockSpec is not null && stockSpec.VacuumIspSeconds > 0)
            || (DemoEngineModule.TryFindOnPart(def, out var demoSpec) && demoSpec.IspSeconds > 0);
    }

    /// <summary>
    /// Plan 468: the owner-to-tanks map of a tank list, built once per list (an inventory's tank array is never edited; the HUD's stage rows, the step and the stage analysis each asked for it
    /// again, 16 times in the frame of a stage press). The map is only read.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<ResourceTank>, Dictionary<string, List<int>>> TanksByOwnerCache = new();

    private static Dictionary<string, List<int>> TanksByOwner(ResourceInventory? inventory)
    {
        if (inventory is null)
            return new Dictionary<string, List<int>>(StringComparer.Ordinal);
        return TanksByOwnerCache.GetValue(inventory.Tanks, static tanks =>
        {
            var map = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (var i = 0; i < tanks.Count; i++)
            {
                var owner = tanks[i].OwnerPartInstanceId;
                if (owner is null)
                    continue;
                if (!map.TryGetValue(owner, out var list))
                    map[owner] = list = new List<int>();
                list.Add(i);
            }
            return map;
        });
    }

    /// <summary>
    /// For every feed section, the sorted indices of the sections its engines can draw from: itself plus every
    /// section from which it is reachable along fuel-line edges (plan 084). A fuel line carries fuel from the
    /// section of its parent part (the source) into the section of its target part; the edge is directed, so
    /// an engine on the source side cannot burn the target's tanks. Lines whose target is not aboard, or whose
    /// ends share a section, add nothing. Chains are followed transitively and cycles terminate.
    /// </summary>
    // Plan 401: compiled fully optimised on its first call (a method run a few times in a game stays unoptimised for 30 calls, which was 10 ms for this one).
    [System.Runtime.CompilerServices.MethodImpl((System.Runtime.CompilerServices.MethodImplOptions)512)] // AggressiveOptimization (not named in netstandard2.1)
    private static int[][] BuildFeedReach(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyList<IReadOnlyList<int>> sections,
        Dictionary<string, int> partToSection)
    {
        // feeders[t] = sections with a fuel line running into section t
        List<int>[]? feeders = null;
        foreach (var part in parts)
        {
            if (part.FuelLineTargetInstanceId is not { } target || string.IsNullOrEmpty(part.ParentInstanceId))
                continue;
            if (!partToSection.TryGetValue(part.ParentInstanceId, out var from)
                || !partToSection.TryGetValue(target, out var to)
                || from == to)
                continue;
            feeders ??= new List<int>[sections.Count];
            (feeders[to] ??= new List<int>()).Add(from);
        }

        var result = new int[sections.Count][];
        for (var t = 0; t < sections.Count; t++)
        {
            if (feeders is null || feeders[t] is null)
            {
                result[t] = new[] { t };
                continue;
            }

            var seen = new SortedSet<int> { t };
            var stack = new Stack<int>();
            stack.Push(t);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                if (feeders[cur] is not { } sources)
                    continue;
                foreach (var src in sources)
                {
                    if (seen.Add(src))
                        stack.Push(src);
                }
            }

            result[t] = seen.ToArray();
        }

        return result;
    }

    /// <summary>
    /// The stage at which each part is separated from the vessel (plan 365): the highest stage number among the part's own decoupler and the decouplers
    /// above it in the tree (a higher stage fires earlier, so that is the first one that takes the part away), or -1 for a part no decoupler takes away.
    /// Decouplers with no stage assignment do not count. Indexed like <paramref name="parts"/>.
    /// </summary>
    // Plan 401: compiled fully optimised on its first call (a method run a few times in a game stays unoptimised for 30 calls, which was 10 ms for this one).
    [System.Runtime.CompilerServices.MethodImpl((System.Runtime.CompilerServices.MethodImplOptions)512)] // AggressiveOptimization (not named in netstandard2.1)
    public static int[] ComputeDropStages(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string>? decouplerPartNames)
    {
        var result = new int[parts.Count];
        Array.Fill(result, -1);
        if (decouplerPartNames is null || decouplerPartNames.Count == 0)
            return result;

        var idToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
            idToIndex[parts[i].PartInstanceId] = i;

        var state = new byte[parts.Count]; // 0 = not computed, 1 = in progress, 2 = done
        int Resolve(int i)
        {
            if (state[i] == 2)
                return result[i];
            if (state[i] == 1)
                return -1; // a cycle in the parent links: stop
            state[i] = 1;
            var own = -1;
            if (parts[i].Stage is int st && st >= 0 && parts[i].PartName is { } name && decouplerPartNames.Contains(name))
                own = st;
            var above = -1;
            if (!string.IsNullOrEmpty(parts[i].ParentInstanceId) && idToIndex.TryGetValue(parts[i].ParentInstanceId!, out var pi))
                above = Resolve(pi);
            result[i] = System.Math.Max(own, above);
            state[i] = 2;
            return result[i];
        }

        for (var i = 0; i < parts.Count; i++)
            Resolve(i);
        return result;
    }

    /// <summary>
    /// The feed topology of a craft (plan 365): which section each part is in (the part tree cut at decouplers, a decoupler belonging to the side it takes
    /// away), and for every section the sections whose tanks its engines can draw from (itself plus every section a fuel line carries fuel in from,
    /// transitively). The editor's staging reads it to tell which engines share fuel and which decoupler stages must fire first.
    /// </summary>
    public readonly record struct FeedTopology(
        IReadOnlyDictionary<string, int> SectionOfPart,
        IReadOnlyList<IReadOnlyList<int>> Reach)
    {
        /// <summary>True when the engines of section <paramref name="to"/> can draw fuel from section <paramref name="from"/> (and they are different sections).</summary>
        public bool Feeds(int from, int to) => from != to && Reach[to].Contains(from);
    }

    /// <summary>Builds the <see cref="FeedTopology"/> of <paramref name="parts"/> cut at <paramref name="decouplerPartNames"/>.</summary>
    public static FeedTopology BuildFeedTopology(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string>? decouplerPartNames)
    {
        var sections = BuildFeedSections(parts, decouplerPartNames);
        var partToSection = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var s = 0; s < sections.Count; s++)
            foreach (var partIdx in sections[s])
                partToSection[parts[partIdx].PartInstanceId] = s;
        var reach = BuildFeedReach(parts, sections, partToSection);
        var list = new IReadOnlyList<int>[reach.Length];
        for (var i = 0; i < reach.Length; i++)
            list[i] = reach[i];
        return new FeedTopology(partToSection, list);
    }

    /// <summary>
    /// Plan 391: the part-list-derived feed graph (sections, part to section, fuel-line reach, drop stages), cached per part list. A part list is
    /// replaced, never edited in place, when the craft changes; the cache entry also remembers the decoupler set it was built for.
    /// </summary>
    private sealed class FeedGraph
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, FeedGraph> Cache = new();

        private FeedGraph(HashSet<string>? decouplers, IReadOnlyList<IReadOnlyList<int>> sections, Dictionary<string, int> partToSection, int[][] reach, int[] dropStages)
        {
            Decouplers = decouplers;
            Sections = sections;
            PartToSection = partToSection;
            Reach = reach;
            DropStages = dropStages;
        }

        public HashSet<string>? Decouplers { get; }
        public IReadOnlyList<IReadOnlyList<int>> Sections { get; }
        public Dictionary<string, int> PartToSection { get; }
        public int[][] Reach { get; }
        public int[] DropStages { get; }

        public static FeedGraph For(IReadOnlyList<CraftAssemblyPart> parts, HashSet<string>? decouplerPartNames)
        {
            // Plan 401: keyed by the list a live-mass refresh started from (the graph does not read masses), so a burn does not rebuild it every few frames.
            var key = PartListLineage.RootOf(parts);
            if (Cache.TryGetValue(key, out var cached) && ReferenceEquals(cached.Decouplers, decouplerPartNames))
                return cached;
            var sections = BuildFeedSections(parts, decouplerPartNames);
            var partToSection = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var s = 0; s < sections.Count; s++)
            {
                foreach (var partIdx in sections[s])
                    partToSection[parts[partIdx].PartInstanceId] = s;
            }
            var built = new FeedGraph(decouplerPartNames, sections, partToSection, BuildFeedReach(parts, sections, partToSection), ComputeDropStages(parts, decouplerPartNames));
            Cache.AddOrUpdate(key, built);
            return built;
        }
    }

    /// <summary>
    /// Cut the part tree at decoupler edges and return connected components (feed sections).
    /// Each section is a list of part indices.
    /// </summary>
    // Plan 401: compiled fully optimised on its first call (a method run a few times in a game stays unoptimised for 30 calls, which was 10 ms for this one).
    [System.Runtime.CompilerServices.MethodImpl((System.Runtime.CompilerServices.MethodImplOptions)512)] // AggressiveOptimization (not named in netstandard2.1)
    private static IReadOnlyList<IReadOnlyList<int>> BuildFeedSections(
        IReadOnlyList<CraftAssemblyPart> parts,
        HashSet<string>? decouplerPartNames)
    {
        // If no decoupler info or no decouplers, the whole vessel is one section
        if (decouplerPartNames is null || decouplerPartNames.Count == 0 || parts.Count <= 1)
        {
            var all = new List<int>(parts.Count);
            for (var i = 0; i < parts.Count; i++)
                all.Add(i);
            return new[] { all };
        }

        // Build id → index map
        var idToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
            idToIndex[parts[i].PartInstanceId] = i;

        // Build children map
        var children = new Dictionary<int, List<int>>();
        for (var i = 0; i < parts.Count; i++)
        {
            var parentId = parts[i].ParentInstanceId;
            if (!string.IsNullOrEmpty(parentId) && idToIndex.TryGetValue(parentId, out var pi))
            {
                if (!children.TryGetValue(pi, out var list))
                {
                    list = new List<int>();
                    children[pi] = list;
                }
                list.Add(i);
            }
        }

        // Cut edges at decouplers
        for (var i = 0; i < parts.Count; i++)
        {
            if (!decouplerPartNames.Contains(parts[i].PartName ?? ""))
                continue;
            // Plan 634: a decoupler (or pylon) with crossfeed on lets fuel flow through it, so the edge is not cut (it still separates when staged).
            if (PartCrossfeed.FlowsThrough(parts[i], decouplerPartNames))
                continue;
            var parentId = parts[i].ParentInstanceId;
            if (string.IsNullOrEmpty(parentId) || !idToIndex.TryGetValue(parentId, out var parentIdx))
                continue;
            if (children.TryGetValue(parentIdx, out var parentChildren))
                parentChildren.Remove(i);
        }

        // BFS to find connected components
        var visited = new bool[parts.Count];
        var components = new List<List<int>>();

        void Bfs(int start, List<int> component)
        {
            var queue = new Queue<int>();
            queue.Enqueue(start);
            visited[start] = true;
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                component.Add(node);
                if (children.TryGetValue(node, out var kids))
                {
                    foreach (var child in kids)
                    {
                        if (!visited[child])
                        {
                            visited[child] = true;
                            queue.Enqueue(child);
                        }
                    }
                }
            }
        }

        for (var i = 0; i < parts.Count; i++)
        {
            if (visited[i]) continue;
            var component = new List<int>();
            Bfs(i, component);
            components.Add(component);
        }

        return components;
    }
}

/// <summary>One HUD row: engines of one stage and the fuel their feed section holds (plan 046).</summary>
public readonly record struct StageEngineStatus(
    int Stage,
    int EngineCount,
    int ActivatedCount,
    int BurningCount,
    double FuelFraction);
