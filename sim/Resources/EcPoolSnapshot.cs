// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Resources;

/// <summary>
/// Variable generator entry (solar panel) in the EC pool snapshot.
/// </summary>
public readonly record struct EcVariableGenerator(
    /// <summary>Part instance id (unique per part in the assembly).</summary>
    string PartInstanceId,
    /// <summary>Part name (for lookup in solar panel data dictionary).</summary>
    string PartName,
    /// <summary>EC generated per second at full sun-facing (EC/sec).</summary>
    double ChargeRate,
    /// <summary>True when this panel tracks the sun (deployable panels default true).</summary>
    bool IsTracking,
    /// <summary>Panel facing axis in part-local frame (default +Y).</summary>
    Vec3 FacingAxisLocal,
    /// <summary>
    /// Panel normal in the vessel body frame at tracking angle 0 (part pose × facing axis), precomputed
    /// at build so the step does not touch part poses.
    /// </summary>
    Vec3 NormalBodyFrame = default,
    /// <summary>Tracking (pivot) axis in the vessel body frame; zero for fixed panels.</summary>
    Vec3 TrackingAxisBodyFrame = default,
    /// <summary>True when the panel deploys and generates only while extended (plan 072c).</summary>
    bool IsDeployable = false,
    /// <summary>Plan 1397: a curved panel's transform forwards in the part's model frame (null for other panels).</summary>
    Vec3[]? FanLocal = null,
    /// <summary>Plan 1397: <see cref="FanLocal"/> in the vessel body frame; the output is the mean over them of the clamped sun cosine.</summary>
    Vec3[]? FanBodyFrame = null,
    /// <summary>Plan 1695: the sun-catching surface's sample points in the part frame, at the tracking angle 0 (<see cref="SolarPanelEntry.SunSamples"/>); null when the panel names none (the shade then casts from the part's box centre).</summary>
    Vec3[]? SunSamplesLocal = null,
    /// <summary>Plan 1695: the tracking pivot's origin in the part frame; null when the surface turns about its own centre.</summary>
    Vec3? PivotLocal = null);

/// <summary>
/// Engine alternator in the EC pool snapshot (plan 076 Block F).
/// </summary>
public readonly record struct EcAlternator(
    /// <summary>The engine's part instance id.</summary>
    string PartInstanceId,
    /// <summary>EC per second at full thrust.</summary>
    double MaxRate);

/// <summary>
/// Engine that burns electric charge (plan 082): EC per second at full thrust with no limiter,
/// <c>ṁ_full · ecPerKg</c>, scaled each step by the engine's thrust fraction.
/// </summary>
public readonly record struct EcElectricEngine(
    /// <summary>The engine's part instance id.</summary>
    string PartInstanceId,
    /// <summary>EC per second at full thrust.</summary>
    double MaxRate);

/// <summary>
/// Variable consumer entry (reaction wheel) in the EC pool snapshot.
/// </summary>
public readonly record struct EcVariableConsumer(
    /// <summary>Part instance id (unique per part in the assembly).</summary>
    string PartInstanceId,
    /// <summary>Part name (for lookup in reaction wheel EC data dictionary).</summary>
    string PartName,
    /// <summary>Max EC consumed per second at full torque demand (EC/sec).</summary>
    double MaxRate);

/// <summary>
/// Stage bucket for EC tank drain/charge ordering.
/// </summary>
public readonly record struct EcStageBucket(
    /// <summary>Stage number (the tank's <c>istg</c>: higher activates, and is dropped, sooner — docs/01).</summary>
    int StageNumber,
    /// <summary>Tank indices in this bucket (from the inventory's tank list).</summary>
    IReadOnlyList<int> TankIndices,
    /// <summary>Total capacity across all tanks in this bucket (EC units).</summary>
    double TotalCapacity);

/// <summary>
/// Precomputed EC pool structure, built on vessel structure changes (spawn, staging, decouple, dock).
/// Contains stage buckets in drain/charge order, constant-rate generation/draw sums, and variable generator/consumer entries.
/// </summary>
public sealed class EcPoolSnapshot
{
    /// <summary>
    /// Stage buckets in drain order (soonest-dropped stage first, i.e. highest stage number first).
    /// </summary>
    public IReadOnlyList<EcStageBucket> DrainOrderBuckets { get; }

    /// <summary>
    /// Stage buckets in charge order (longest-kept stage first, i.e. lowest stage number first).
    /// Same buckets as DrainOrderBuckets but reversed.
    /// </summary>
    public IReadOnlyList<EcStageBucket> ChargeOrderBuckets { get; }

    /// <summary>
    /// Total EC capacity across all tanks (EC units).
    /// </summary>
    public double TotalCapacity { get; }

    /// <summary>
    /// Constant-rate generation sum (RTGs, EC/sec).
    /// </summary>
    public double ConstantGenerationRate { get; }

    /// <summary>
    /// Constant-rate draw sum (command modules, EC/sec).
    /// </summary>
    public double ConstantDrawRate { get; }

    /// <summary>
    /// Variable generator entries (solar panels).
    /// </summary>
    public IReadOnlyList<EcVariableGenerator> VariableGenerators { get; }

    /// <summary>
    /// Engine alternators: EC at full thrust per engine, scaled each step by that engine's thrust fraction.
    /// </summary>
    public IReadOnlyList<EcAlternator> Alternators { get; private set; } = Array.Empty<EcAlternator>();

    /// <summary>
    /// Engines that draw EC while they burn (plan 082), scaled each step by that engine's thrust fraction.
    /// </summary>
    public IReadOnlyList<EcElectricEngine> ElectricEngines { get; private set; } = Array.Empty<EcElectricEngine>();

    /// <summary>
    /// Variable consumer entries (reaction wheels).
    /// </summary>
    public IReadOnlyList<EcVariableConsumer> VariableConsumers { get; }

    /// <summary>
    /// Rover wheel motors: EC at full drive command per motor, scaled each step by the drive command's
    /// magnitude (plan 076, carried into 077). Idle motors draw nothing (<c>idleDrain = 0</c>, docs/22 §3.5).
    /// </summary>
    public IReadOnlyList<EcVariableConsumer> DriveMotors { get; private set; } = Array.Empty<EcVariableConsumer>();

    private EcPoolSnapshot(
        IReadOnlyList<EcStageBucket> drainOrderBuckets,
        IReadOnlyList<EcStageBucket> chargeOrderBuckets,
        double totalCapacity,
        double constantGenerationRate,
        double constantDrawRate,
        IReadOnlyList<EcVariableGenerator> variableGenerators,
        IReadOnlyList<EcVariableConsumer> variableConsumers)
    {
        DrainOrderBuckets = drainOrderBuckets;
        ChargeOrderBuckets = chargeOrderBuckets;
        TotalCapacity = totalCapacity;
        ConstantGenerationRate = constantGenerationRate;
        ConstantDrawRate = constantDrawRate;
        VariableGenerators = variableGenerators;
        VariableConsumers = variableConsumers;
    }

    /// <summary>Plan 1695: the sun-catching samples as part-frame vectors, or null when the panel names none.</summary>
    private static Vec3[]? SunSamplesInPart(IReadOnlyList<(double X, double Y, double Z)>? samples)
    {
        if (samples is null || samples.Count == 0)
            return null;
        var local = new Vec3[samples.Count];
        for (var i = 0; i < local.Length; i++)
            local[i] = new Vec3(samples[i].X, samples[i].Y, samples[i].Z);
        return local;
    }

    /// <summary>Plan 1397: a fan's directions in the body frame, by the rule a fixed panel's facing takes (mirrored, not turned).</summary>
    private static Vec3[]? FanToBody(Vec3[]? fanLocal, Quat rotation)
    {
        if (fanLocal is null)
            return null;
        var body = new Vec3[fanLocal.Length];
        for (var i = 0; i < body.Length; i++)
            body[i] = CraftAssembly.PartAxisToBody(rotation, fanLocal[i]).Normalized;
        return body;
    }

    /// <summary>
    /// Plan 474: this snapshot for the same parts with other poses. Only a solar panel reads a pose (its facing and pivot axes), so only the panels among <paramref name="posesChanged"/> (indices into
    /// <paramref name="parts"/>) get new axes, by the rule <see cref="Build"/> uses; everything else is shared. Returns this snapshot when no panel moved.
    /// </summary>
    public EcPoolSnapshot WithPartPoses(IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyList<int> posesChanged)
    {
        if (VariableGenerators.Count == 0 || posesChanged.Count == 0)
            return this;
        var changed = new Dictionary<string, int>(posesChanged.Count, StringComparer.Ordinal);
        foreach (var i in posesChanged)
            changed[parts[i].PartInstanceId] = i;
        List<EcVariableGenerator>? generators = null;
        for (var g = 0; g < VariableGenerators.Count; g++)
        {
            var gen = VariableGenerators[g];
            if (!changed.TryGetValue(gen.PartInstanceId, out var index))
            {
                generators?.Add(gen);
                continue;
            }
            if (generators is null)
            {
                generators = new List<EcVariableGenerator>(VariableGenerators.Count);
                for (var k = 0; k < g; k++)
                    generators.Add(VariableGenerators[k]);
            }
            var rotation = parts[index].LocalPose.Rotation;
            var facingBody = CraftAssembly.PartAxisToBody(rotation, gen.FacingAxisLocal).Normalized;
            var trackingAxisBody = gen.IsTracking
                ? CraftAssembly.PartAxisToBody(rotation, ElectricalSystem.TrackingPanelAxisLocal).Normalized
                : Vec3.Zero;
            generators.Add(gen with { NormalBodyFrame = facingBody, TrackingAxisBodyFrame = trackingAxisBody, FanBodyFrame = FanToBody(gen.FanLocal, rotation) });
        }
        if (generators is null)
            return this;
        var clone = new EcPoolSnapshot(DrainOrderBuckets, ChargeOrderBuckets, TotalCapacity, ConstantGenerationRate, ConstantDrawRate, generators, VariableConsumers)
        {
            Alternators = Alternators,
            ElectricEngines = ElectricEngines,
            DriveMotors = DriveMotors,
        };
        return clone;
    }

    /// <summary>
    /// Build the EC pool snapshot from vessel state. Called on structure changes (spawn, staging, decouple, dock).
    /// </summary>
    /// <param name="assemblyParts">Vessel assembly parts (for part instance ids and poses).</param>
    /// <param name="inventory">Vessel resource inventory (for EC tanks).</param>
    /// <param name="solarPanelDataByPartName">Solar panel data by part name.</param>
    /// <param name="generatorDataByPartName">Generator data by part name (RTGs).</param>
    /// <param name="commandModuleDataByPartName">Command module data by part name.</param>
    /// <param name="reactionWheelEcDataByPartName">Reaction wheel EC data by part name.</param>
    /// <param name="alternatorDataByPartName">Alternator data by part name (plan 076 Block F).</param>
    /// <param name="sasModuleDataByPartName">SAS module data by part name (plan 076 Block F).</param>
    /// <param name="activeRadiatorEcDataByPartName">Active radiator EC data by part name (plan 076 Block F).</param>
    /// <param name="electricEngineRatePerSecByPartName">EC/s at full thrust by engine part name (plan 082).</param>
    /// <param name="brokenParts">Broken parts by instance id (plan 433): a broken active radiator draws nothing.</param>
    /// <returns>Precomputed EC pool snapshot.</returns>
    public static EcPoolSnapshot Build(
        IReadOnlyList<CraftAssemblyPart> assemblyParts,
        ResourceInventory inventory,
        IReadOnlyDictionary<string, SolarPanelEntry> solarPanelDataByPartName,
        IReadOnlyDictionary<string, GeneratorEntry> generatorDataByPartName,
        IReadOnlyDictionary<string, CommandModuleEntry> commandModuleDataByPartName,
        IReadOnlyDictionary<string, ReactionWheelEcEntry> reactionWheelEcDataByPartName,
        IReadOnlyDictionary<string, AlternatorEntry>? alternatorDataByPartName = null,
        IReadOnlyDictionary<string, SasModuleEntry>? sasModuleDataByPartName = null,
        IReadOnlyDictionary<string, ActiveRadiatorEcEntry>? activeRadiatorEcDataByPartName = null,
        IReadOnlyDictionary<string, WheelMotorEcEntry>? wheelMotorEcDataByPartName = null,
        IReadOnlyDictionary<string, double>? electricEngineRatePerSecByPartName = null,
        IReadOnlyDictionary<string, bool>? brokenParts = null)
    {
        if (assemblyParts is null)
            throw new ArgumentNullException(nameof(assemblyParts));
        if (inventory is null)
            throw new ArgumentNullException(nameof(inventory));

        // 1. Build stage buckets from EC tanks (PoolOnly flow mode).
        var tanksByStage = new Dictionary<int, List<int>>();
        double totalCapacity = 0;

        for (var i = 0; i < inventory.Tanks.Count; i++)
        {
            var tank = inventory.Tanks[i];
            if (!string.Equals(tank.Definition.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal))
                continue;
            if (tank.EcFlowMode != EcFlowMode.PoolOnly)
                continue;

            if (!tanksByStage.TryGetValue(tank.Stage, out var list))
            {
                list = new List<int>();
                tanksByStage[tank.Stage] = list;
            }
            list.Add(i);
            totalCapacity += tank.MaxAmount;
        }

        // Sort stages. Tank stages are istg values: higher activates (and drops) sooner, stage 0 last
        // (docs/01). Drain order = descending (soonest-dropped first); charge order = ascending
        // (longest-kept first).
        var drainBuckets = new List<EcStageBucket>();
        var chargeBuckets = new List<EcStageBucket>();

        var sortedStages = new List<int>(tanksByStage.Keys);
        sortedStages.Sort((a, b) => b.CompareTo(a)); // descending

        foreach (var stage in sortedStages)
        {
            var tankIndices = tanksByStage[stage];
            double bucketCapacity = 0;
            foreach (var idx in tankIndices)
                bucketCapacity += inventory.Tanks[idx].MaxAmount;

            drainBuckets.Add(new EcStageBucket(stage, tankIndices, bucketCapacity));
        }

        // Charge order = reverse of drain order.
        for (var i = drainBuckets.Count - 1; i >= 0; i--)
            chargeBuckets.Add(drainBuckets[i]);

        // 2. Constant-rate generation (RTGs + alternators).
        double constantGeneration = 0;
        foreach (var part in assemblyParts)
        {
            if (part.PartName is null || !generatorDataByPartName.TryGetValue(part.PartName, out var gen))
                continue;
            // Plan 078: a launch clamp (IsGroundFixture) generates while it is still a part of this craft.
            // Once released it is a separate fixture vessel, not in this part list, so it stops here.
            constantGeneration += gen.EcRatePerSecond;
        }

        // 2b. Engine alternators (plan 076 Block F): variable, scaled by each engine's thrust fraction at
        // step time — linear in thrust % (owner, measured in the original 2026-10-07). Not constant.
        var alternators = new List<EcAlternator>();
        if (alternatorDataByPartName is not null)
        {
            foreach (var part in assemblyParts)
            {
                if (part.PartName is null || !alternatorDataByPartName.TryGetValue(part.PartName, out var alt))
                    continue;
                if (System.Math.Abs(alt.EcRatePerSecond) > 1e-12)
                    alternators.Add(new EcAlternator(part.PartInstanceId, alt.EcRatePerSecond));
            }
        }

        // 3. Constant-rate draw (command modules + SAS + active radiators).
        double constantDraw = 0;
        foreach (var part in assemblyParts)
        {
            if (part.PartName is null || !commandModuleDataByPartName.TryGetValue(part.PartName, out var cmd))
                continue;
            constantDraw += cmd.EcRatePerSecond;
        }

        // 3b. SAS module draw (plan 076 Block F).
        if (sasModuleDataByPartName is not null)
        {
            foreach (var part in assemblyParts)
            {
                if (part.PartName is null || !sasModuleDataByPartName.TryGetValue(part.PartName, out var sas))
                    continue;
                constantDraw += sas.EcRatePerSecond;
            }
        }

        // 3c. Active radiator draw (plan 076 Block F). Constant for now; on/off toggle is [H].
        if (activeRadiatorEcDataByPartName is not null)
        {
            foreach (var part in assemblyParts)
            {
                if (part.PartName is null || !activeRadiatorEcDataByPartName.TryGetValue(part.PartName, out var rad))
                    continue;
                // Plan 433: a broken radiator does not work, so it draws nothing.
                if (brokenParts is not null && brokenParts.TryGetValue(part.PartInstanceId, out var isBroken) && isBroken)
                    continue;
                constantDraw += rad.EcRatePerSecond;
            }
        }

        // 4. Variable generators (solar panels).
        var variableGenerators = new List<EcVariableGenerator>();
        foreach (var part in assemblyParts)
        {
            // Plan 1390: a table that also holds the part switch subtypes' panels (the session's) files them under the part's bound name.
            if (part.PartName is null || (!solarPanelDataByPartName.TryGetValue(part.BoundName, out var solar) && !solarPanelDataByPartName.TryGetValue(part.PartName, out solar)))
                continue;
            if (solar.GenerationRate <= 0)
                continue;

            // Facing and tracking axes in the part frame (ElectricalSystem tunables, [H]). A tracking
            // panel's facing axis must be perpendicular to its pivot axis, or turning cannot aim it.
            var facingAxisLocal = solar.IsTracking
                ? ElectricalSystem.TrackingPanelFacingLocal
                : ElectricalSystem.DefaultPanelFacingLocal;
            // Plan 281: the body frame is the craft as built, so a panel's axes are its model axes carried through the part's own rotation and the
            // assembly-to-body map (the same reflection the part positions take). A tracking panel's axes are the model's (the sunPivot's, docs/21 §6.1).
            // Plan 1438: a fixed panel goes through the same map (it used the X mirror alone, so a panel facing out along assembly +Z or -Z was
            // computed to face along body up or down while it is drawn facing along body -Y or +Y: a stock XL static panel read 9 % in full sun).
            var facingBody = CraftAssembly.PartAxisToBody(part.LocalPose.Rotation, facingAxisLocal).Normalized;
            var trackingAxisBody = solar.IsTracking
                ? CraftAssembly.PartAxisToBody(part.LocalPose.Rotation, ElectricalSystem.TrackingPanelAxisLocal).Normalized
                : Vec3.Zero;
            Vec3[]? fanLocal = null;
            if (!solar.IsTracking && solar.PanelForwards is { Count: > 0 } forwards)
            {
                fanLocal = new Vec3[forwards.Count];
                for (var f = 0; f < fanLocal.Length; f++)
                    fanLocal[f] = new Vec3(forwards[f].X, forwards[f].Y, forwards[f].Z);
            }
            variableGenerators.Add(new EcVariableGenerator(
                part.PartInstanceId,
                part.PartName,
                solar.GenerationRate,
                solar.IsTracking,
                facingAxisLocal,
                facingBody,
                trackingAxisBody,
                solar.IsDeployable,
                fanLocal,
                FanToBody(fanLocal, part.LocalPose.Rotation),
                SunSamplesInPart(solar.SunSamples),
                solar.PivotPoint is { } pivot ? new Vec3(pivot.X, pivot.Y, pivot.Z) : null));
        }

        // 5. Variable consumers (reaction wheels).
        var variableConsumers = new List<EcVariableConsumer>();
        foreach (var part in assemblyParts)
        {
            if (part.PartName is null || !reactionWheelEcDataByPartName.TryGetValue(part.PartName, out var rw))
                continue;
            if (rw.EcRatePerSecond <= 0)
                continue;

            variableConsumers.Add(new EcVariableConsumer(
                part.PartInstanceId,
                part.PartName,
                rw.EcRatePerSecond));
        }

        var snapshot = new EcPoolSnapshot(
            drainBuckets,
            chargeBuckets,
            totalCapacity,
            constantGeneration,
            constantDraw,
            variableGenerators,
            variableConsumers);
        snapshot.Alternators = alternators;

        // 5b. Electric engines (plan 082): draw rate × thrust fraction at step time.
        if (electricEngineRatePerSecByPartName is { Count: > 0 })
        {
            var electric = new List<EcElectricEngine>();
            foreach (var part in assemblyParts)
            {
                if (part.PartName is null
                    || !electricEngineRatePerSecByPartName.TryGetValue(part.PartName, out var rate))
                    continue;
                if (rate > 0)
                    electric.Add(new EcElectricEngine(part.PartInstanceId, rate));
            }
            snapshot.ElectricEngines = electric;
        }

        // 6. Rover wheel motors (variable, by drive command).
        if (wheelMotorEcDataByPartName is { Count: > 0 })
        {
            var motors = new List<EcVariableConsumer>();
            foreach (var part in assemblyParts)
            {
                if (part.PartName is null || !wheelMotorEcDataByPartName.TryGetValue(part.PartName, out var wm))
                    continue;
                if (wm.EcRatePerSecond <= 0)
                    continue;
                motors.Add(new EcVariableConsumer(part.PartInstanceId, part.PartName, wm.EcRatePerSecond));
            }
            snapshot.DriveMotors = motors;
        }
        return snapshot;
    }
}
