// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Resources;

/// <summary>
/// Result of stepping the EC pool one tick.
/// </summary>
public readonly record struct EcStepResult(
    /// <summary>Updated resource inventory (EC tank amounts changed).</summary>
    ResourceInventory Inventory,
    /// <summary>Computed EC state view (current charge / max capacity).</summary>
    EcState State,
    /// <summary>True when the pool is fully depleted (charge ≈ 0).</summary>
    bool Depleted,
    /// <summary>Total EC generated this tick (EC/sec × dt).</summary>
    double TotalGeneration,
    /// <summary>Total EC drawn this tick (EC/sec × dt).</summary>
    double TotalDraw);

/// <summary>
/// Pure static engine for the pooled-buffer electrical system (plan 076).
/// Reads solar panel, battery, EC consumer/generator data off a vessel's assembly,
/// then steps the pooled EC state forward one tick via <see cref="StepPool"/>.
///
/// Architecture:
/// <list type="bullet">
/// <item><see cref="EcPoolSnapshot"/> — precomputed on structure change (spawn, staging, decouple, dock).
///   Contains stage buckets in drain/charge order, constant-rate sums, and variable generator/consumer entries.</item>
/// <item><see cref="PanelTrackingState"/> — per-instance tracking angle for tracking panels.</item>
/// <item><see cref="EcState"/> — computed view (sum of inventory EC tanks).</item>
/// </list>
/// </summary>
public static class ElectricalSystem
{
    // ── Tuning constants ──────────────────────────────────────────────────────

    /// <summary>
    /// Epsilon for float comparison (EC amounts, rates). [H] — chosen for EC unit magnitudes.
    /// </summary>
    public const double Epsilon = 1e-9;

    /// <summary>
    /// Facing axis of a fixed panel in the part frame: local +Z. [H] — measured live (plan 076 review,
    /// 2026-10-07): on a stock craft's two surface-mounted fixed panels, part +Z pointed straight out from
    /// the tank on both (2 of 2) while +Y ran along the tank; the earlier +Y guess gave 0 output at every
    /// sun angle about the vessel's long axis. One craft, one panel model — confirm on others.
    /// </summary>
    public static Vec3 DefaultPanelFacingLocal { get; set; } = Vec3.UnitZ;

    /// <summary>
    /// Pivot axis of a tracking panel in its MODEL frame: the sunPivot turns about its local Y (docs/21
    /// §6.1, owner-confirmed), which on <c>solarPanels2</c> is model +X (measured live 2026-10-08 on five
    /// radially mounted copies). The snapshot maps it to the body frame with the assembly basis, as the
    /// renderer does. Was "part +Y" applied without the basis, which turned every panel on a rover about
    /// one vertical axis, so none could face an overhead sun. [P] for <c>solarPanels2</c>, [H] for other
    /// panel models.
    /// </summary>
    public static Vec3 TrackingPanelAxisLocal { get; set; } = Vec3.UnitX;

    /// <summary>
    /// Facing axis of a tracking panel in its model frame at tracking angle 0: the sunPivot's forward,
    /// model −Z on <c>solarPanels2</c> (same measurement). Must be perpendicular to
    /// <see cref="TrackingPanelAxisLocal"/>. The presenter turns the pivot to the sim's facing, so only
    /// the sign of the cells' side depends on this.
    /// </summary>
    public static Vec3 TrackingPanelFacingLocal { get; set; } = -Vec3.UnitZ;

    /// <summary>
    /// Home body id for distance normalization: panels give their rated output at the home body's orbital
    /// distance from the sun. Our choice. Defaults to the project-wide home body id
    /// (<see cref="Periapsis.Data.Scene.LaunchSiteDecalCatalog.HomeBodyId"/>); the earlier default of 1 named a
    /// different, inner planet and scaled every panel by about 4.6× (found live in the plan 076 review).
    /// </summary>
    public static int HomeBodyId { get; set; } = Periapsis.Data.Scene.LaunchSiteDecalCatalog.HomeBodyId;

    // ── Snapshot builder ──────────────────────────────────────────────────────

    /// <summary>
    /// Build the EC pool snapshot from vessel state. Creates <see cref="EcPoolSnapshot"/>
    /// with stage buckets, constant-rate sums, and variable generator/consumer entries.
    /// Call on structure changes (spawn, staging, decouple, dock).
    /// </summary>
    public static EcPoolSnapshot BuildSnapshot(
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
        return EcPoolSnapshot.Build(
            assemblyParts,
            inventory,
            solarPanelDataByPartName,
            generatorDataByPartName,
            commandModuleDataByPartName,
            reactionWheelEcDataByPartName,
            alternatorDataByPartName,
            sasModuleDataByPartName,
            activeRadiatorEcDataByPartName,
            wheelMotorEcDataByPartName,
            electricEngineRatePerSecByPartName,
            brokenParts);
    }

    // ── Sun direction and geometry ────────────────────────────────────────────

    /// <summary>
    /// Computes the unit vector from the vessel to the sun in the vessel body frame.
    /// The sun is identified as the root body in the world (the body with <c>ParentId == null</c>).
    /// Falls back to <c>+Z</c> when the sun body cannot be located or the direction is zero.
    /// </summary>
    public static Vec3 ComputeSunDirectionBodyFrame(
        SimWorld world,
        Vec3 vesselPositionInertial,
        Quat vesselOrientationInertial)
    {
        if (world is null)
            throw new ArgumentNullException(nameof(world));

        // Find the sun: root body with no parent.
        int sunBodyId = -1;
        // Indexed loops, not foreach: the list is behind an interface and a foreach boxes an enumerator every step (plan 394).
        for (var b = 0; b < world.Bodies.Count; b++)
        {
            if (world.Bodies[b].ParentId is null)
            {
                sunBodyId = world.Bodies[b].Id;
                break;
            }
        }

        if (sunBodyId == -1
            || !world.BodyPositions.TryGetValue(sunBodyId, out var sunPos))
        {
            return Vec3.UnitZ;
        }

        var toSunInertial = sunPos - vesselPositionInertial;
        if (toSunInertial.SqrMagnitude < 1e-12)
            return Vec3.UnitZ;

        // Transform to vessel body frame: apply the inverse (conjugate) of the vessel's
        // orientation quaternion, which maps world-frame vectors into body-local ones.
        var sunDirBodyFrame = vesselOrientationInertial.Inverse.Rotate(toSunInertial);
        return sunDirBodyFrame.Normalized;
    }

    /// <summary>
    /// Sun direction in body frame from a known sun body id (avoids re-scanning the body list).
    /// </summary>
    public static Vec3 ComputeSunDirectionBodyFrame(
        SimWorld world,
        Vec3 vesselPositionInertial,
        Quat vesselOrientationInertial,
        int sunBodyId)
    {
        if (world is null)
            throw new ArgumentNullException(nameof(world));

        if (!world.BodyPositions.TryGetValue(sunBodyId, out var sunPos))
            return Vec3.UnitZ;

        var toSunInertial = sunPos - vesselPositionInertial;
        if (toSunInertial.SqrMagnitude < 1e-12)
            return Vec3.UnitZ;

        var sunDirBodyFrame = vesselOrientationInertial.Inverse.Rotate(toSunInertial);
        return sunDirBodyFrame.Normalized;
    }

    /// <summary>
    /// Body-sphere shadow test: does the vessel-to-sun ray pass through any body sphere?
    /// Returns true when the vessel is in shadow (no direct sunlight).
    /// </summary>
    /// <param name="world">World with body positions and radii.</param>
    /// <param name="vesselPosition">Vessel position in inertial frame (m).</param>
    /// <param name="sunBodyId">Sun body id.</param>
    /// <returns>True when the vessel is in shadow.</returns>
    public static bool IsInShadow(
        SimWorld world,
        Vec3 vesselPosition,
        int sunBodyId)
    {
        if (world is null)
            throw new ArgumentNullException(nameof(world));
        return FindOccluderAt(world.BodyPositions, world.Bodies, vesselPosition, sunBodyId) is not null;
    }

    /// <summary>
    /// The body blocking the straight line from the vessel to the sun — the one nearest the vessel when
    /// several do — or null when the sun is in view (plan 077: the solar panel says what eclipses it).
    /// Same ray–sphere test as <see cref="IsInShadow"/>, which is defined by it.
    /// </summary>
    public static int? FindOccluder(SimWorld world, Vec3 vesselPosition, int sunBodyId)
    {
        if (world is null)
            throw new ArgumentNullException(nameof(world));
        return FindOccluderAt(world.BodyPositions, world.Bodies, vesselPosition, sunBodyId);
    }

    /// <summary><see cref="FindOccluder"/> on explicit body positions (the catch-up integrator's form).</summary>
    public static int? FindOccluderAt(
        IReadOnlyDictionary<int, Vec3> bodyPositions,
        IReadOnlyList<BodyRecord> bodies,
        Vec3 vesselPosition,
        int sunBodyId)
    {
        if (!bodyPositions.TryGetValue(sunBodyId, out var sunPos))
            return null; // sun not found — assume lit

        var toSun = sunPos - vesselPosition;
        var toSunDist = toSun.Magnitude;
        if (toSunDist < Epsilon)
            return null; // at the sun — assume lit

        var toSunDir = toSun / toSunDist;
        int? nearest = null;
        var nearestProj = double.MaxValue;

        // Every body except the sun: does the ray toward the sun pass through its sphere?
        for (var b = 0; b < bodies.Count; b++)
        {
            var body = bodies[b];
            if (body.Id == sunBodyId)
                continue;
            if (body.EquatorialRadius is not double radius || radius <= 0)
                continue;
            if (!bodyPositions.TryGetValue(body.Id, out var bodyPos))
                continue;

            var oc = bodyPos - vesselPosition;
            var proj = Vec3.Dot(oc, toSunDir);
            if (proj < 0)
                continue; // behind the vessel (away from the sun)
            if (proj > toSunDist)
                continue; // beyond the sun

            var closest = vesselPosition + toSunDir * proj;
            if ((bodyPos - closest).SqrMagnitude < radius * radius && proj < nearestProj)
            {
                nearest = body.Id;
                nearestProj = proj;
            }
        }

        return nearest;
    }

    /// <summary>
    /// A panel's output as a fraction of its rated output (plan 077): cos(normal, sun) clamped at 0,
    /// times the sun-distance scale, or 0 when occluded. Can exceed 1 nearer the sun than the home body.
    /// The same factors <see cref="StepPool"/> applies per panel.
    /// </summary>
    public static double PanelSunFraction(Vec3 normalBodyFrame, Vec3 sunDirectionBodyFrame, double distanceScale, bool occluded)
    {
        if (occluded)
            return 0.0;
        var cos = Vec3.Dot(normalBodyFrame, sunDirectionBodyFrame);
        return cos <= Epsilon ? 0.0 : cos * distanceScale;
    }

    /// <summary>
    /// Inverse-square distance scale from the sun, normalized to the home body's orbit distance.
    /// Returns 1.0 at the home body's distance, falls off as 1/r² beyond, increases inside.
    /// [H] — no powerCurve in data, so use pure inverse-square.
    /// </summary>
    /// <param name="world">World with body positions.</param>
    /// <param name="vesselPosition">Vessel position in inertial frame (m).</param>
    /// <param name="sunBodyId">Sun body id.</param>
    /// <returns>Distance scale factor (1.0 at home body orbit distance).</returns>
    public static double SunDistanceScale(
        SimWorld world,
        Vec3 vesselPosition,
        int sunBodyId)
    {
        if (world is null)
            throw new ArgumentNullException(nameof(world));

        if (!world.BodyPositions.TryGetValue(sunBodyId, out var sunPos))
            return 1.0; // sun not found — assume 1 AU equivalent

        var toSun = sunPos - vesselPosition;
        var distance = toSun.Magnitude;
        if (distance < Epsilon)
            return 1.0; // at the sun — clamp to 1

        // Find home body's orbit distance (semi-major axis from ephemeris, or position magnitude).
        var homeDistance = FindHomeBodyOrbitDistance(world, sunBodyId);
        if (homeDistance < Epsilon)
            return 1.0; // no home body info — no scaling

        // Inverse-square normalized: (homeDistance / distance)²
        var ratio = homeDistance / distance;
        return ratio * ratio;
    }

    /// <summary>
    /// Find the home body's orbit distance from the sun (semi-major axis or current distance).
    /// </summary>
    private static double FindHomeBodyOrbitDistance(SimWorld world, int sunBodyId)
    {
        // Try to find the home body by id.
        if (!world.BodyPositions.TryGetValue(HomeBodyId, out var homePos))
            return 0;
        if (!world.BodyPositions.TryGetValue(sunBodyId, out var sunPos))
            return 0;

        // If the home body has an ephemeris, use its semi-major axis.
        for (var b = 0; b < world.Bodies.Count; b++)
        {
            var body = world.Bodies[b];
            if (body.Id != HomeBodyId)
                continue;
            if (body.Ephemeris is { } eph)
                return eph.Elements.SemiMajorAxis;
        }

        // Fall back to current distance from sun.
        var diff = homePos - sunPos;
        return diff.Magnitude;
    }

    /// <summary>
    /// Shadow check using explicit body positions (plan 076 Block E catch-up integrator).
    /// Same algorithm as <see cref="IsInShadow"/> but reads positions from the provided dictionary
    /// instead of a World object, so the caller can supply positions at a past/future UT.
    /// </summary>
    public static bool IsInShadowAt(
        IReadOnlyDictionary<int, Vec3> bodyPositions,
        IReadOnlyList<BodyRecord> bodies,
        Vec3 vesselPosition,
        int sunBodyId) =>
        FindOccluderAt(bodyPositions, bodies, vesselPosition, sunBodyId) is not null;

    /// <summary>
    /// Distance scale using explicit body positions (plan 076 Block E catch-up integrator).
    /// Same algorithm as <see cref="SunDistanceScale"/> but reads positions from the provided
    /// dictionary instead of a World object.
    /// </summary>
    public static double SunDistanceScaleAt(
        IReadOnlyDictionary<int, Vec3> bodyPositions,
        IReadOnlyList<BodyRecord> bodies,
        Vec3 vesselPosition,
        int sunBodyId)
    {
        if (!bodyPositions.TryGetValue(sunBodyId, out var sunPos))
            return 1.0;

        var toSun = sunPos - vesselPosition;
        var distance = toSun.Magnitude;
        if (distance < Epsilon)
            return 1.0;

        // Find home body orbit distance.
        var homeDistance = FindHomeBodyOrbitDistanceAt(bodyPositions, bodies, sunBodyId);
        if (homeDistance < Epsilon)
            return 1.0;

        var ratio = homeDistance / distance;
        return ratio * ratio;
    }

    private static double FindHomeBodyOrbitDistanceAt(
        IReadOnlyDictionary<int, Vec3> bodyPositions,
        IReadOnlyList<BodyRecord> bodies,
        int sunBodyId)
    {
        if (!bodyPositions.TryGetValue(HomeBodyId, out var homePos))
            return 0;
        if (!bodyPositions.TryGetValue(sunBodyId, out var sunPos))
            return 0;

        foreach (var body in bodies)
        {
            if (body.Id != HomeBodyId)
                continue;
            if (body.Ephemeris is { } eph)
                return eph.Elements.SemiMajorAxis;
        }

        var diff = homePos - sunPos;
        return diff.Magnitude;
    }

    // ── Pool step ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Step the EC pool forward one tick.
    /// <list type="bullet">
    /// <item>Read pool = sum of all EC tank amounts from inventory.</item>
    /// <item>Compute constant generation (RTGs from snapshot).</item>
    /// <item>Compute variable generation (panels: cos(normal, sun) × chargeRate × distanceScale × shadowFactor;
    ///   tracking panels use tracking angle).</item>
    /// <item>Compute constant draw (command modules).</item>
    /// <item>Compute variable draw (reaction wheels: rate × torque-demand fraction).</item>
    /// <item>Generation fills the pool first (capped at capacity).</item>
    /// <item>Draw competes for what is available. When the pool cannot cover all draw,
    ///   every consumer gets the same fraction of its demand (proportional sharing, plan 076 Block C).</item>
    /// <item>Apply delta to inventory tanks using stage buckets:
    ///   draw drains front-to-back (drain order), charge fills back-to-front (charge order).
    ///   Within a bucket, all tanks hold the same fraction.</item>
    /// </list>
    /// </summary>
    /// <param name="snapshot">Precomputed EC pool snapshot.</param>
    /// <param name="inventory">Current resource inventory.</param>
    /// <param name="sunDirectionBodyFrame">Sun direction unit vector in vessel body frame.</param>
    /// <param name="trackingState">Per-instance tracking state for tracking panels.</param>
    /// <param name="deltaTime">Time step (seconds).</param>
    /// <param name="world">World (for shadow and distance checks).</param>
    /// <param name="vesselPosition">Vessel position in inertial frame (m).</param>
    /// <param name="sunBodyId">Sun body id (for shadow/distance).</param>
    /// <param name="deployStates">
    /// Per-part deploy state (plan 072c): a deployable panel generates, and tracks, only while extended.
    /// Null treats every deployable panel as retracted.
    /// </param>
    /// <param name="engineThrustFractions">
    /// Thrust fraction (0..1) of each engine burning this step, by part instance id; drives alternators.
    /// Null or absent means not burning.
    /// </param>
    /// <param name="wheelDemandFraction">
    /// Reaction-wheel use this step, 0..1: the largest of the pitch/yaw/roll torque demands as a fraction
    /// of full torque (owner, 2026-10-07; scaling [H]). Wheels draw their rate × this, so idle wheels draw 0.
    /// </param>
    /// <param name="driveDemandFraction">
    /// Rover drive command magnitude this step, 0..1 (owner, 2026-10-07; scaling [H]). Wheel motors draw
    /// their rate × this, so a rover standing still draws nothing for its motors.
    /// </param>
    /// <param name="drawSuspended">
    /// Plan 078 (owner, 2026-10-08): while the craft is held by launch clamps the ground supplies everything,
    /// so every draw (command modules, wheels, drive motors) is zero. Generation still runs.
    /// </param>
    /// <param name="lightDrawRate">
    /// Plan 121: EC per second drawn by the lights that are switched on (<c>ModuleLight</c> <c>resourceAmount</c>
    /// summed over the on lights). Constant draw like a command module, so it is zero while clamp-held.
    /// </param>
    /// <param name="converterGenerationRate">
    /// Plan 195: EC per second made by running resource converters (fuel cells), from
    /// <see cref="ResourceConverterSystem.Step"/>. Added to the constant generation.
    /// </param>
    /// <param name="hibernationSavingRate">
    /// Plan 197: EC per second that hibernating command parts do not draw (their rate times one minus their
    /// multiplier). Taken off the constant draw, never below zero.
    /// </param>
    /// <param name="converterDrawRate">
    /// Plan 208: EC per second taken by running resource converters and surface drills (their <c>ElectricCharge</c>
    /// input), from <see cref="ResourceConverterSystem.Step"/>, already limited by the pool. Added to the constant draw and
    /// not zeroed by <paramref name="drawSuspended"/> (the converter step already paid for it from the pool).
    /// </param>
    /// <param name="servoDrawRate">
    /// Plan 432: EC per second drawn by the robotic servos that moved this step (hinges, pistons, rotation servos), from <c>ServoMotion.ElectricChargeRate</c>. Constant draw, zero while clamp-held.
    /// </param>
    /// <param name="shadedPanels">
    /// Plan 1577: panels whose ray to the sun meets another part (<see cref="SolarPanelShade"/>), by part instance id; they make nothing. Null: none.
    /// </param>
    /// <param name="panelLitShare">Plan 1677: panels another part covers in part, by instance id, with the share of their face that sees the sun (0 to 1); their output is scaled by it. Null: none.</param>
    /// <returns>Step result with new inventory, state, depletion flag, generation/draw totals.</returns>
    public static EcStepResult StepPool(
        EcPoolSnapshot snapshot,
        ResourceInventory inventory,
        Vec3 sunDirectionBodyFrame,
        PanelTrackingState trackingState,
        double deltaTime,
        SimWorld world,
        Vec3 vesselPosition,
        int sunBodyId,
        IReadOnlyDictionary<string, DeployState>? deployStates = null,
        double wheelDemandFraction = 0.0,
        double? shadowFactorOverride = null,
        double? distanceScaleOverride = null,
        IReadOnlyDictionary<string, double>? engineThrustFractions = null,
        double driveDemandFraction = 0.0,
        bool drawSuspended = false,
        double lightDrawRate = 0.0,
        double converterGenerationRate = 0.0,
        double hibernationSavingRate = 0.0,
        double converterDrawRate = 0.0,
        double servoDrawRate = 0.0,
        IReadOnlyDictionary<string, string>? shadedPanels = null,
        IReadOnlyDictionary<string, double>? panelLitShare = null)
    {
        if (snapshot is null)
            throw new ArgumentNullException(nameof(snapshot));
        if (inventory is null)
            throw new ArgumentNullException(nameof(inventory));
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime), "Delta time must be non-negative.");

        // 0. Early out for zero dt.
        if (deltaTime == 0)
        {
            var stateZero = ComputeState(inventory, snapshot.TotalCapacity);
            return new EcStepResult(inventory, stateZero, stateZero.Ec <= Epsilon, 0, 0);
        }

        // a. Read pool = sum of all EC tank amounts from inventory.
        double pool = 0;
        for (var i = 0; i < inventory.Tanks.Count; i++)
        {
            var tank = inventory.Tanks[i];
            if (string.Equals(tank.Definition.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal)
                && tank.EcFlowMode == EcFlowMode.PoolOnly)
            {
                pool += tank.Amount;
            }
        }

        // b. Compute constant generation (RTGs from snapshot).
        var constantGen = snapshot.ConstantGenerationRate;

        // b1. Resource converters (plan 195): EC per second the fuel cells make this step, already limited by their
        // fuel and the pool's room by ResourceConverterSystem.
        constantGen += System.Math.Max(0.0, converterGenerationRate);

        // b2. Engine alternators: rate × the engine's thrust fraction (0..1), linear in thrust % — measured
        // by the owner in the original (2026-10-07). Engines absent from the map are not burning: 0.
        // A negative rate (an alternator that takes charge while its engine burns) is a draw, added at f.
        double alternatorDraw = 0;
        if (engineThrustFractions is not null && engineThrustFractions.Count > 0)
        {
            var alts = snapshot.Alternators;
            for (var k = 0; k < alts.Count; k++)
            {
                if (!engineThrustFractions.TryGetValue(alts[k].PartInstanceId, out var f))
                    continue;
                var rate = alts[k].MaxRate * System.Math.Clamp(f, 0.0, 1.0);
                if (rate >= 0)
                    constantGen += rate;
                else
                    alternatorDraw -= rate;
            }
        }

        // c. Compute variable generation (panels).
        // Build panel normals in body frame from assembly part poses.
        var shadowFactor = shadowFactorOverride ?? SunExposure.At(world.BodyPositions, world.Bodies, vesselPosition, sunBodyId);
        var distanceScale = distanceScaleOverride ?? SunDistanceScale(world, vesselPosition, sunBodyId);

        // Normals and tracking axes are precomputed in the snapshot; tracking angles are stepped in
        // place. No per-step allocation here.
        double variableGen = 0;
        var gens = snapshot.VariableGenerators;
        for (var g = 0; g < gens.Count; g++)
        {
            var gen = gens[g];
            if (gen.IsDeployable && !IsExtended(deployStates, gen.PartInstanceId))
                continue; // retracted or moving: no generation, no tracking (plan 072c)

            var normalBodyFrame = gen.NormalBodyFrame;
            if (gen.IsTracking)
            {
                var angle = trackingState.StepTowardSun(
                    gen.PartInstanceId, gen.TrackingAxisBodyFrame, normalBodyFrame, sunDirectionBodyFrame, deltaTime);
                normalBodyFrame = Quat.FromAxisAngle(gen.TrackingAxisBodyFrame, angle).Rotate(normalBodyFrame);
            }

            // Plan 1577: another part of the craft is in the way of the sun: the panel turns toward it (above) but makes nothing.
            if (shadedPanels is { Count: > 0 } && shadedPanels.ContainsKey(gen.PartInstanceId))
                continue;

            // Cosine attenuation: cos(normal, sun), clamped to [0, 1]. Plan 1397: a curved panel gives the mean of that over its transforms.
            double cos;
            if (gen.FanBodyFrame is { Length: > 0 } fan)
            {
                var sum = 0.0;
                for (var k = 0; k < fan.Length; k++)
                    sum += System.Math.Max(0.0, Vec3.Dot(fan[k], sunDirectionBodyFrame));
                cos = sum / fan.Length;
            }
            else
                cos = Vec3.Dot(normalBodyFrame, sunDirectionBodyFrame);
            if (cos <= Epsilon)
                continue;

            // Plan 1677: a panel a part covers only in part makes the share of its face that sees the sun.
            var lit = panelLitShare is { Count: > 0 } && panelLitShare.TryGetValue(gen.PartInstanceId, out var share) ? share : 1.0;
            variableGen += gen.ChargeRate * cos * distanceScale * shadowFactor * lit;
        }

        // d. Compute constant draw (command modules).
        var constantDraw = drawSuspended
            ? 0.0
            : System.Math.Max(0.0, snapshot.ConstantDrawRate - System.Math.Max(0.0, hibernationSavingRate))
              + System.Math.Max(0.0, lightDrawRate);
        constantDraw += System.Math.Max(0.0, converterDrawRate);
        // Plan 432: the servos that moved this step draw their rate (zero while the clamps hold the craft, the ground supplies it).
        if (!drawSuspended)
            constantDraw += System.Math.Max(0.0, servoDrawRate);

        // e. Variable draw: reaction wheels in proportion to use.
        var demand = drawSuspended ? 0.0 : System.Math.Clamp(wheelDemandFraction, 0.0, 1.0);
        double variableDraw = 0;
        if (demand > 0)
        {
            var consumers = snapshot.VariableConsumers;
            for (var c = 0; c < consumers.Count; c++)
                variableDraw += consumers[c].MaxRate * demand;
        }
        var drive = drawSuspended ? 0.0 : System.Math.Clamp(driveDemandFraction, 0.0, 1.0);
        if (drive > 0)
        {
            var motors = snapshot.DriveMotors;
            for (var c = 0; c < motors.Count; c++)
                variableDraw += motors[c].MaxRate * drive;
        }

        // e2. Electric engines (plan 082): rate × the engine's thrust fraction (throttle × limiter), for the
        // engines burning this step. Not drawn while the craft is clamp-held (the ground supplies it).
        if (!drawSuspended && engineThrustFractions is not null && engineThrustFractions.Count > 0)
        {
            var electric = snapshot.ElectricEngines;
            for (var k = 0; k < electric.Count; k++)
            {
                if (engineThrustFractions.TryGetValue(electric[k].PartInstanceId, out var f))
                    variableDraw += electric[k].MaxRate * System.Math.Clamp(f, 0.0, 1.0);
            }
        }

        // f. Total generation and draw rates.
        var totalGenerationRate = constantGen + variableGen;
        var totalDrawRate = constantDraw + variableDraw + alternatorDraw;

        // g. Generation first: pool grows by generation (capped at capacity).
        var poolAfterGen = System.Math.Min(pool + totalGenerationRate * deltaTime, snapshot.TotalCapacity);

        // h. Draw: proportional sharing when pool is short.
        // When the pool cannot cover all draw in this step, every consumer gets the same fraction
        // of its demand (plan 076 Block C). availableFraction = poolAfterGen / (totalDrawRate × dt).
        var demandedDraw = totalDrawRate * deltaTime;
        double actualDraw;
        if (demandedDraw > Epsilon && poolAfterGen < demandedDraw - Epsilon)
        {
            // Pool can't cover all draw — each consumer gets rate × availableFraction × dt,
            // so the total actual draw equals the available pool.
            actualDraw = poolAfterGen;
        }
        else
        {
            actualDraw = System.Math.Min(demandedDraw, poolAfterGen);
        }

        var newPool = System.Math.Clamp(poolAfterGen - actualDraw, 0, snapshot.TotalCapacity);

        // i. Apply delta to inventory tanks using stage buckets.
        var delta = newPool - pool;
        var newInventory = ApplyDeltaToInventory(inventory, snapshot, delta);

        // j. Return result.
        var state = ComputeState(newInventory, snapshot.TotalCapacity);
        var depleted = newPool <= Epsilon;
        var totalGen = totalGenerationRate * deltaTime;
        var totalDrw = actualDraw; // actual draw consumed (not demanded), reflects proportional sharing

        return new EcStepResult(newInventory, state, depleted, totalGen, totalDrw);
    }

    /// <summary>
    /// Apply a delta (positive = charge, negative = drain) to inventory EC tanks using stage buckets.
    /// Draw drains front-to-back (drain order = soonest-dropped first).
    /// Charge fills back-to-front (charge order = longest-kept first).
    /// Within a bucket, all tanks hold the same fraction.
    /// </summary>
    private static bool IsExtended(IReadOnlyDictionary<string, DeployState>? deployStates, string partInstanceId) =>
        deployStates is not null
        && partInstanceId is not null
        && deployStates.TryGetValue(partInstanceId, out var d)
        && d.IsExtended;

    private static ResourceInventory ApplyDeltaToInventory(
        ResourceInventory inventory,
        EcPoolSnapshot snapshot,
        double delta)
    {
        if (System.Math.Abs(delta) < Epsilon)
            return inventory;

        var tanks = new ResourceTank[inventory.Tanks.Count];
        for (var i = 0; i < inventory.Tanks.Count; i++)
            tanks[i] = inventory.Tanks[i];

        if (delta < 0)
        {
            // Drain: drain order (soonest-dropped first).
            var remaining = -delta; // positive amount to drain
            var drain = snapshot.DrainOrderBuckets;
            for (var b = 0; b < drain.Count; b++)
            {
                if (remaining <= Epsilon)
                    break;
                remaining = DrainBucket(tanks, drain[b], remaining);
            }
        }
        else
        {
            // Charge: charge order (longest-kept first).
            var remaining = delta; // positive amount to add
            var charge = snapshot.ChargeOrderBuckets;
            for (var b = 0; b < charge.Count; b++)
            {
                if (remaining <= Epsilon)
                    break;
                remaining = ChargeBucket(tanks, charge[b], remaining);
            }
        }

        // Plan 394: the array is ours and goes nowhere else, so the inventory adopts it (no second copy, no re-validation).
        return inventory.WithOwnedTanks(tanks);
    }

    /// <summary>
    /// Drain from a stage bucket. All tanks in the bucket hold the same fraction.
    /// Returns remaining amount to drain (what this bucket couldn't cover).
    /// </summary>
    private static double DrainBucket(ResourceTank[] tanks, EcStageBucket bucket, double remaining)
    {
        if (bucket.TotalCapacity <= Epsilon)
            return remaining;

        // Total amount available in this bucket.
        double bucketAmount = 0;
        var indices = bucket.TankIndices;
        for (var k = 0; k < indices.Count; k++)
            bucketAmount += tanks[indices[k]].Amount;

        if (bucketAmount <= Epsilon)
            return remaining;

        var toDrain = System.Math.Min(remaining, bucketAmount);
        // Fraction of bucket to drain.
        var fraction = toDrain / bucketAmount;

        for (var k = 0; k < indices.Count; k++)
        {
            var idx = indices[k];
            var drain = tanks[idx].Amount * fraction;
            tanks[idx] = tanks[idx].WithAmount(tanks[idx].Amount - drain);
        }

        return remaining - toDrain;
    }

    /// <summary>
    /// Charge a stage bucket. All tanks in the bucket hold the same fraction.
    /// Returns remaining amount to charge (what this bucket couldn't absorb).
    /// </summary>
    private static double ChargeBucket(ResourceTank[] tanks, EcStageBucket bucket, double remaining)
    {
        if (bucket.TotalCapacity <= Epsilon)
            return remaining;

        // Total free space in this bucket.
        double bucketFree = 0;
        var indices = bucket.TankIndices;
        for (var k = 0; k < indices.Count; k++)
            bucketFree += tanks[indices[k]].MaxAmount - tanks[indices[k]].Amount;

        if (bucketFree <= Epsilon)
            return remaining;

        var toCharge = System.Math.Min(remaining, bucketFree);
        // Fraction of free space to fill.
        var fraction = toCharge / bucketFree;

        for (var k = 0; k < indices.Count; k++)
        {
            var idx = indices[k];
            var free = tanks[idx].MaxAmount - tanks[idx].Amount;
            var charge = free * fraction;
            tanks[idx] = tanks[idx].WithAmount(tanks[idx].Amount + charge);
        }

        return remaining - toCharge;
    }

    // ── EcState computed view ─────────────────────────────────────────────────

    /// <summary>
    /// Compute the EC state view from the inventory (sum of EC tank amounts / total capacity).
    /// </summary>
    public static EcState ComputeState(ResourceInventory inventory, double totalCapacity)
    {
        double current = 0;
        for (var i = 0; i < inventory.Tanks.Count; i++)
        {
            var tank = inventory.Tanks[i];
            if (string.Equals(tank.Definition.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal)
                && tank.EcFlowMode == EcFlowMode.PoolOnly)
            {
                current += tank.Amount;
            }
        }
        return new EcState(current, totalCapacity);
    }

    // ── Legacy API (kept for backward compat; delegates to new architecture) ──

    /// <summary>
    /// Total EC storage capacity across all batteries on the vessel.
    /// Zero when the vessel has no battery parts or when the join is unavailable.
    /// </summary>
    public static double SumBatteryCapacity(
        IReadOnlyList<string> vesselPartNames,
        IReadOnlyDictionary<string, BatteryEntry> batteryDataByPartName)
    {
        if (vesselPartNames is null)
            throw new ArgumentNullException(nameof(vesselPartNames));

        if (batteryDataByPartName is null)
            return 0;

        double total = 0;
        foreach (var name in vesselPartNames)
        {
            if (name is null || !batteryDataByPartName.TryGetValue(name, out var entry))
                continue;
            total += entry.MaxAmount;
        }
        return total;
    }

    // ── Legacy API (backward compat for DemoFreePlaySession) ──────────────────

    /// <summary>
    /// Per-instance EC generator entry as resolved at step time (legacy API).
    /// Kept for backward compatibility with DemoFreePlaySession.
    /// </summary>
    public readonly record struct EcGeneratorEntry(
        /// <summary>Part name that identified this generator.</summary>
        string PartName,
        /// <summary>Module type name (e.g. "ModuleSolarPanel").</summary>
        string ModuleType,
        /// <summary>EC generated per second at current sun angle (EC/sec). Zero when shadowed or stowed.</summary>
        double GenerationRate);

    /// <summary>
    /// Builds per-part effective generator entries for all solar panels on the vessel (legacy API).
    /// Kept for backward compatibility with DemoFreePlaySession.
    /// </summary>
    public static IReadOnlyList<EcGeneratorEntry> BuildSolarGenerators(
        IReadOnlyList<string> vesselPartNames,
        IReadOnlyDictionary<string, SolarPanelEntry> solarDataByPartName,
        Vec3 sunDirectionBodyFrame)
    {
        if (vesselPartNames is null)
            throw new ArgumentNullException(nameof(vesselPartNames));
        if (solarDataByPartName is null)
            throw new ArgumentNullException(nameof(solarDataByPartName));

        var vesselUp = Vec3.UnitY;
        var entries = new List<EcGeneratorEntry>(vesselPartNames.Count);

        foreach (var name in vesselPartNames)
        {
            if (name is null || !solarDataByPartName.TryGetValue(name, out var entry))
                continue;

            var cosine = Vec3.Dot(vesselUp, sunDirectionBodyFrame);
            if (cosine <= 0)
                continue;

            var effective = entry.GenerationRate * cosine;
            entries.Add(new EcGeneratorEntry(name,
                entry.IsDeployable
                    ? "ModuleDeployableSolarPanel"
                    : "ModuleSolarPanel",
                effective));
        }

        return entries;
    }

    /// <summary>
    /// Steps the pooled EC state forward by <paramref name="deltaTime"/> seconds (legacy API).
    /// Kept for backward compatibility with DemoFreePlaySession.
    /// </summary>
    public static (EcState State, bool DepletedAfter) Step(
        EcState state,
        IReadOnlyList<EcGeneratorEntry> generators,
        IReadOnlyList<EcConsumerEntry> consumers,
        double deltaTime)
    {
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime), "Delta time must be non-negative.");

        if (deltaTime == 0)
            return (state, state.Ec <= 0);

        var maxEc = state.MaxEc;
        var ec = state.Ec;

        foreach (var gen in generators)
        {
            if (gen.GenerationRate > 0)
                ec = System.Math.Min(ec + gen.GenerationRate * deltaTime, maxEc);
        }

        foreach (var cons in consumers)
        {
            if (cons.RatePerInstance > 0)
                ec -= cons.RatePerInstance * deltaTime;
        }

        if (ec < 0)
            ec = 0;
        if (ec > maxEc)
            ec = maxEc;

        var depleted = ec <= 0;
        return (new EcState(ec, maxEc), depleted);
    }
}
