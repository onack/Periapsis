// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Thermal;

namespace Periapsis.Sim.Physics;

/// <summary>
/// Physics step with optional local-tank thruster and optional synthetic drag
/// (docs/09 §1.6 mass + rocket equation; §2.6 dimensional drag skeleton).
/// Propellant drain is forward-Euler; thrust acceleration uses mass at the start of the burn segment.
/// Mid-step empty: fire only for <c>t_fire = m_prop / ṁ</c>, then coast the remainder (split step).
/// Extra acceleration order: <c>a_extra = a_thrust + a_drag</c>. Drag is re-evaluated at each RK4 stage
/// via <see cref="PhysicsIntegrator.StepWithAero"/>. No atmosphere co-rotation.
/// </summary>
/// <remarks>
/// <b>Double-counting resolution (docs/plans/020-vessel-attitude-dynamics-task.md Block 4, the
/// plan's Risk/Trade-offs table).</b> <see cref="Step"/>/<see cref="StepCoast"/>/
/// <see cref="StepCoastThermal"/> are the flat, per-vessel <see cref="AeroProfile"/>/
/// <see cref="DragForce"/> path (docs/plans/019) and remain byte-for-byte unchanged — every existing
/// caller keeps its exact prior behaviour. <see cref="StepWithAttitude"/> is a separate, new method
/// that is the per-part <see cref="VesselAeroSampler"/> path (docs/plans/020): it has <b>no</b>
/// <c>aeroProfile</c> parameter at all, so a caller cannot accidentally apply both the flat and the
/// per-part drag model to the same vessel's translational motion in the same call — the two paths
/// are mutually exclusive by construction, not by a runtime guard. The rule for which is
/// authoritative: a vessel with an <see cref="AttitudeState"/> and a <c>CraftAssembly</c> wired
/// through (real drag cubes, real per-part lever arms) uses <see cref="StepWithAttitude"/> and never
/// also calls <see cref="Step"/>/<see cref="StepCoast"/> with an <c>aeroProfile</c> for the same
/// vessel in the same step; a vessel with no attitude dynamics keeps using the flat path exactly as
/// before. <see cref="Step"/>'s own new optional <c>attitude</c> parameter (below) is intentionally
/// narrow — it only derives thrust direction from orientation and does not touch drag at all, so
/// passing it alongside <c>aeroProfile</c> is safe and does not reintroduce double-counting.
/// </remarks>
public static class PoweredPhysics
{
    /// <summary>
    /// One (or split) integration step. <paramref name="mu"/> may be 0 to disable gravity (vacuum free-space tests).
    /// When <paramref name="thruster"/> is null or <paramref name="firing"/> is false, pure coast (plus drag if aero set).
    /// <paramref name="throttle"/> scales mass flow and thrust in [0, 1] while firing; ignored when not firing.
    /// When <paramref name="thrustDirectionOverride"/> is set, it (normalized) replaces
    /// <see cref="SimpleThruster.ThrustDirection"/>. Otherwise, when <paramref name="attitude"/> is
    /// supplied (an un-gimballed-engine assumption, docs/plans/020 Block 4), thrust direction is
    /// <c>attitude.Value.Orientation.Rotate(Vec3.UnitZ)</c> — body +Z, the same "forward" axis
    /// <see cref="FlightControls.Forward"/> already uses. <paramref name="attitude"/> affects only
    /// thrust direction here; it does not add any aerodynamic force (see the type's remarks on
    /// double-counting) — for real per-part aero, use <see cref="StepWithAttitude"/> instead.
    /// Third tuple element is <c>a_thrust + a_drag</c> evaluated at the start of the last motion segment
    /// (for handoff / coast checks).
    /// </summary>
    public static (PhysicsState State, ResourceInventory Inventory, Vec3 ExtraAcceleration)
        Step(
            PhysicsState state,
            ResourceInventory inventory,
            double mu,
            double deltaTime,
            SimpleThruster? thruster = null,
            bool firing = false,
            AtmosphereSource? atmosphere = null,
            AeroProfile? aeroProfile = null,
            ResourceFlowMode flowMode = ResourceFlowMode.AllVessel,
            double throttle = 1.0,
            Vec3? thrustDirectionOverride = null,
            AttitudeState? attitude = null,
            double? rotationPeriodSeconds = null,
            IReadOnlyList<ActiveEngines.ThrusterGroup>? thrusterGroups = null)
    {
        Guard.ThrowIfNull(inventory);
        if (mu < 0)
            throw new ArgumentOutOfRangeException(nameof(mu), "μ must be ≥ 0 (0 disables gravity).");
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (throttle < 0 || throttle > 1)
            throw new ArgumentOutOfRangeException(nameof(throttle), "Throttle must be in [0, 1].");
        ValidateAeroPair(atmosphere, aeroProfile);
        if (deltaTime == 0)
            return (state, inventory, Vec3.Zero);

        var effectiveDirection = thrustDirectionOverride
            ?? (attitude is { } att ? att.Orientation.Rotate(Vec3.UnitZ) : (Vec3?)null);

        var applied = firing ? throttle : 0.0;
        if (thruster is null || applied == 0)
        {
            var mass = inventory.TotalMassKg;
            var aExtra = SampleExtra(state.Position, state.Velocity, mass, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
            var coast = StepMotion(state, mu, deltaTime, mass, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
            return (coast, inventory, aExtra);
        }

        return StepWithThruster(
            state, inventory, mu, deltaTime, thruster, atmosphere, aeroProfile, flowMode,
            applied, effectiveDirection, rotationPeriodSeconds, thrusterGroups);
    }

    /// <summary>
    /// The per-part <see cref="VesselAeroSampler"/> attitude-dynamics path (docs/plans/020 Block 4)
    /// — parallel to <see cref="Step"/>, not a modification of it (see the type's remarks on
    /// double-counting). Handles thruster/mass-flow/split-burn exactly like <see cref="Step"/>, but
    /// advances translation and rotation together via <see cref="PhysicsIntegrator.StepWithAttitude"/>
    /// instead of <see cref="PhysicsIntegrator.StepWithAero"/>, using real per-part drag cubes instead
    /// of a flat <see cref="AeroProfile"/>.
    /// </summary>
    /// <param name="attitude">Current vessel attitude. See <see cref="PhysicsIntegrator.StepWithAttitude"/>
    /// for the required frame (<paramref name="bodyFrameParts"/> must already be BODY frame, i.e.
    /// <c>CraftAssembly.AssemblyToBodyPose</c> applied to <c>CraftAssembly.RebaseToCentreOfMass</c>'s
    /// output — not the raw assembly-frame list).</param>
    /// <param name="bodyFrameParts">CoM-relative, body-frame part poses.</param>
    /// <param name="dragCubesByPartName">The join built by <see cref="VesselAeroSampler.ResolveByPartName"/>.</param>
    /// <param name="vesselPhysics"><c>Physics.cfg</c> scalars/curves (also supplies <c>angularDragMultiplier</c>).</param>
    /// <param name="momentOfInertia">Scalar moment of inertia (<see cref="Physics.MomentOfInertia"/>).</param>
    /// <param name="controlTorque">Control contribution, e.g. from <see cref="FlightControls.ControlTorque"/>.</param>
    /// <param name="thrustDirectionOverride">
    /// When set, replaces both <see cref="SimpleThruster.ThrustDirection"/> and the attitude-derived
    /// un-gimballed-engine direction — callers that want to bypass attitude entirely for thrust
    /// aiming (e.g. tests) can still do so.
    /// </param>
    /// <param name="gimbalAxes">
    /// Body-frame rotation whose X and Y images are the gimbal pitch and yaw axes (plan 089). Null means identity:
    /// pitch about body +X, yaw about body +Y.
    /// </param>
    public static (PhysicsState State, ResourceInventory Inventory, Vec3 ExtraAcceleration, AttitudeState Attitude, Vec3 ThrustAcceleration, Vec3 AeroAcceleration, Aero.VesselAeroResult AeroBreakdown)
        StepWithAttitude(
            PhysicsState state,
            ResourceInventory inventory,
            double mu,
            double deltaTime,
            AttitudeState attitude,
            IReadOnlyList<CraftAssemblyPart> bodyFrameParts,
            IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
            PhysicsConfig vesselPhysics,
            double momentOfInertia,
            Vec3 controlTorque,
            SimpleThruster? thruster = null,
            bool firing = false,
            AtmosphereSource? atmosphere = null,
            ResourceFlowMode flowMode = ResourceFlowMode.AllVessel,
            double throttle = 1.0,
            Vec3? thrustDirectionOverride = null,
            double? rotationPeriodSeconds = null,
            IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
            Periapsis.Sim.Aero.VesselDragOcclusion? dragOcclusion = null,
            double gimbalPitchRadians = 0.0,
            double gimbalYawRadians = 0.0,
            Vec3 extraWorldAcceleration = default,
            IReadOnlyList<ActiveEngines.ThrusterGroup>? thrusterGroups = null,
            Quat? gimbalAxes = null,
            Vec3 gimbalTorque = default)
    {
        Guard.ThrowIfNull(inventory);
        Guard.ThrowIfNull(bodyFrameParts);
        Guard.ThrowIfNull(dragCubesByPartName);
        Guard.ThrowIfNull(vesselPhysics);
        if (mu < 0)
            throw new ArgumentOutOfRangeException(nameof(mu), "μ must be ≥ 0 (0 disables gravity).");
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (throttle < 0 || throttle > 1)
            throw new ArgumentOutOfRangeException(nameof(throttle), "Throttle must be in [0, 1].");
        if (deltaTime == 0)
            return (state, inventory, Vec3.Zero, attitude, Vec3.Zero, Vec3.Zero, Aero.VesselAeroResult.Zero);

        var direction = thrustDirectionOverride ?? attitude.Orientation.Rotate(Vec3.UnitZ);

        // Apply gimbal deflection to the thrust direction. Pitch deflection rotates around the pitch axis,
        // yaw deflection around the yaw axis: body +X and +Y turned by gimbalAxes (plan 089; identity by
        // default, which is the fixed body X/Y of before). Both are applied in body frame, then transformed
        // to the world frame via the current attitude.
        if (gimbalPitchRadians != 0 || gimbalYawRadians != 0)
        {
            var axes = gimbalAxes ?? Quat.Identity;
            var pitchAxis = axes.Rotate(Vec3.UnitX);
            var yawAxis = axes.Rotate(Vec3.UnitY);

            // Convert world-frame direction to body frame for deflection
            var bodyDirection = attitude.Orientation.Inverse.Rotate(direction);

            // Apply pitch deflection (rotate around the pitch axis)
            if (gimbalPitchRadians != 0)
            {
                var pitchQuat = Quat.FromAxisAngle(pitchAxis, gimbalPitchRadians);
                bodyDirection = pitchQuat.Rotate(bodyDirection);
            }

            // Apply yaw deflection (rotate around the yaw axis)
            if (gimbalYawRadians != 0)
            {
                var yawQuat = Quat.FromAxisAngle(yawAxis, gimbalYawRadians);
                bodyDirection = yawQuat.Rotate(bodyDirection);
            }

            // Transform back to world frame
            direction = attitude.Orientation.Rotate(bodyDirection);
        }

        var applied = firing ? throttle : 0.0;
        if (thruster is null || applied == 0)
        {
            var mass = inventory.TotalMassKg;
            var (thrustAcc, aeroAcc) = SplitExtraVesselAero(
                state.Position, state.Velocity, mass, extraWorldAcceleration, attitude, atmosphere,
                bodyFrameParts, dragCubesByPartName, vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
                dragOcclusion: dragOcclusion);
            var aExtra = thrustAcc + aeroAcc;
            var (coast, newAttitude, coastAero) = PhysicsIntegrator.StepWithAttitude(
                state, attitude, mu, deltaTime, mass, extraWorldAcceleration, controlTorque, momentOfInertia,
                vesselPhysics.AngularDragMultiplier, atmosphere, bodyFrameParts, dragCubesByPartName,
                vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
                dragOcclusion: dragOcclusion);
            return (coast, inventory, aExtra, newAttitude, thrustAcc, aeroAcc, coastAero);
        }

        return StepWithThrusterAttitude(
            state, inventory, mu, deltaTime, thruster, attitude, bodyFrameParts, dragCubesByPartName,
            vesselPhysics, momentOfInertia, controlTorque, atmosphere, flowMode, applied, direction,
            rotationPeriodSeconds, liftingSurfacesByPartName, extraWorldAcceleration, thrusterGroups,
            dragOcclusion: dragOcclusion, gimbalTorque: gimbalTorque);
    }

    /// <summary>
    /// Coast (no thruster) with optional drag. Convenience for integration tests.
    /// </summary>
    public static PhysicsState StepCoast(
        PhysicsState state,
        double mu,
        double deltaTime,
        double mass,
        AtmosphereSource? atmosphere = null,
        AeroProfile? aeroProfile = null,
        double? rotationPeriodSeconds = null)
    {
        if (mass <= 0)
            throw new ArgumentOutOfRangeException(nameof(mass));
        if (mu < 0)
            throw new ArgumentOutOfRangeException(nameof(mu), "μ must be ≥ 0 (0 disables gravity).");
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        ValidateAeroPair(atmosphere, aeroProfile);
        if (deltaTime == 0)
            return state with { Mass = mass };
        return StepMotion(state, mu, deltaTime, mass, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
    }

    /// <summary>
    /// Coast + synthetic thermal step. Motion uses start-of-step thermal rates (Euler).
    /// Overheat sets sticky fail; does not block physics or rails handoff.
    /// </summary>
    public static (PhysicsState State, ThermalState Thermal) StepCoastThermal(
        PhysicsState state,
        double mu,
        double deltaTime,
        double mass,
        ThermalState thermal,
        ThermalProfile thermalProfile,
        AtmosphereSource? atmosphere = null,
        AeroProfile? aeroProfile = null,
        double convectiveCoefficient = ThermalModel.DefaultConvectiveCoefficient,
        double? rotationPeriodSeconds = null)
    {
        // Atmosphere co-rotation correction (plan 021a): compute once per step for thermal,
        // since this method already documents its own thermal step as start-of-step Euler.
        var vAtm = state.Velocity - Frames.BodyFixedFrame.SurfaceVelocity(
            state.Position, rotationPeriodSeconds);
        var thermalAfter = ThermalModel.Step(
            thermal,
            thermalProfile,
            state.Position,
            vAtm,
            atmosphere,
            aeroProfile,
            deltaTime,
            convectiveCoefficient);

        var phys = StepCoast(state, mu, deltaTime, mass, atmosphere, aeroProfile, rotationPeriodSeconds);
        return (phys, thermalAfter);
    }

    private static (PhysicsState, ResourceInventory, Vec3) StepWithThruster(
        PhysicsState state,
        ResourceInventory inventory,
        double mu,
        double deltaTime,
        SimpleThruster thruster,
        AtmosphereSource? atmosphere,
        AeroProfile? aeroProfile,
        ResourceFlowMode flowMode,
        double throttle,
        Vec3? thrustDirectionOverride,
        double? rotationPeriodSeconds = null,
        IReadOnlyList<ActiveEngines.ThrusterGroup>? thrusterGroups = null)
    {
        // Per-group feed (plan 046 Phase B): drain restricted to each group's tanks. Dry groups
        // drop out first, so one empty section cannot stall the engines of another.
        if (thrusterGroups is { Count: > 0 })
        {
            thrusterGroups = ActiveEngines.LiveGroups(thrusterGroups, inventory);
            if (thrusterGroups.Count == 0)
            {
                var massDry = inventory.TotalMassKg;
                var aDry = SampleExtra(state.Position, state.Velocity, massDry, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
                return (StepMotion(state, mu, deltaTime, massDry, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds), inventory, aDry);
            }
            thruster = CombineGroups(thrusterGroups);
            return StepWithThrusterGroups(
                state, inventory, mu, deltaTime, thruster, atmosphere, aeroProfile,
                throttle, thrustDirectionOverride, rotationPeriodSeconds, thrusterGroups);
        }

        // Jet thrust scale (plan 091 [H]); exactly 1.0 for a rocket. Flow follows thrust, so it scales too.
        var jetScale = JetScaleOf(thruster, state.Position, state.Velocity, atmosphere, rotationPeriodSeconds);

        // Mix-aware burn time (whichever propellant in the mix runs out first).
        var burnTimeAvailable = inventory.MixBurnTimeAvailable(thruster.PropellantMix, throttle > 0 ? thruster.PropellantMassFlowKgPerSec * throttle * jetScale : thruster.PropellantMassFlowKgPerSec * jetScale, flowMode);
        if (burnTimeAvailable <= 0)
        {
            var mass = inventory.TotalMassKg;
            var aEmpty = SampleExtra(state.Position, state.Velocity, mass, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
            var coast = StepMotion(state, mu, deltaTime, mass, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
            return (coast, inventory, aEmpty);
        }

        var mDot = thruster.PropellantMassFlowKgPerSec * throttle * jetScale;
        var tFire = System.Math.Min(deltaTime, burnTimeAvailable);

        // Pressure-dependent thrust
        var pressureAtm = SamplePressureAtm(state.Position, atmosphere);
        var thrustN = thruster.ThrustForceNewtonsAtPressure(pressureAtm) * throttle * jetScale;

        var mass0 = inventory.TotalMassKg;
        var direction = thruster.ThrustDirection(state.RelativeState, thrustDirectionOverride);
        var aThrust = direction * (thrustN / mass0);
        var aBurn = SampleExtra(state.Position, state.Velocity, mass0, aThrust, atmosphere, aeroProfile, rotationPeriodSeconds);

        // Burn segment
        var afterBurn = StepMotion(state, mu, tFire, mass0, aThrust, atmosphere, aeroProfile, rotationPeriodSeconds);

        // Drain the propellant mix
        var propMassBurned = mDot * tFire;
        var invAfter = inventory.DrainMix(thruster.PropellantMix, propMassBurned, flowMode);

        afterBurn = afterBurn with { Mass = invAfter.TotalMassKg };

        if (tFire >= deltaTime)
            return (afterBurn, invAfter, aBurn);

        // Coast remainder after empty
        var coastDt = deltaTime - tFire;
        var aCoast = SampleExtra(
            afterBurn.Position, afterBurn.Velocity, invAfter.TotalMassKg, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
        var afterCoast = StepMotion(
            afterBurn, mu, coastDt, invAfter.TotalMassKg, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
        afterCoast = afterCoast with { Mass = invAfter.TotalMassKg };
        return (afterCoast, invAfter, aCoast);
    }

    /// <summary>
    /// Sample ambient pressure in atmospheres at the given position. Returns 0 when no atmosphere
    /// or when the atmosphere model doesn't report pressure (synthetic exponential).
    /// </summary>
    private static double SamplePressureAtm(Vec3 position, AtmosphereSource? atmosphere)
    {
        if (atmosphere is null)
            return 0;
        const double PaPerAtm = 101325.0;
        var altitude = atmosphere.Value.Altitude(position.Magnitude);
        var sample = atmosphere.Value.SampleAltitude(altitude);
        return sample.Pressure.HasValue ? sample.Pressure.Value / PaPerAtm : 0;
    }

    /// <summary>
    /// The jet thrust (and flow) scale of one thruster at the vessel's state (plan 091 <c>[H]</c>); exactly 1.0 for a
    /// thruster with no jet engines, without sampling the atmosphere.
    /// </summary>
    private static double JetScaleOf(
        SimpleThruster thruster, Vec3 position, Vec3 velocity, AtmosphereSource? atmosphere, double? rotationPeriodSeconds)
    {
        if (thruster.JetTerms is null)
            return 1.0;
        return JetThrust.Scale(thruster.JetTerms, JetThrust.ConditionsAt(position, velocity, atmosphere, rotationPeriodSeconds));
    }

    /// <summary>Per-group jet scales, or null when no group holds a jet engine (every rocket vessel).</summary>
    private static Dictionary<ActiveEngines.ThrusterGroup, double>? GroupJetScales(
        IReadOnlyList<ActiveEngines.ThrusterGroup> groups,
        Vec3 position, Vec3 velocity, AtmosphereSource? atmosphere, double? rotationPeriodSeconds)
    {
        Dictionary<ActiveEngines.ThrusterGroup, double>? scales = null;
        JetConditions? conditions = null;
        foreach (var g in groups)
        {
            if (g.Thruster.JetTerms is null)
                continue;
            conditions ??= JetThrust.ConditionsAt(position, velocity, atmosphere, rotationPeriodSeconds);
            scales ??= new Dictionary<ActiveEngines.ThrusterGroup, double>();
            scales[g] = JetThrust.Scale(g.Thruster.JetTerms, conditions.Value);
        }
        return scales;
    }

    /// <summary>
    /// The throttle a group burns at (plan 092): its spooled <see cref="ActiveEngines.ThrusterGroup.EffectiveThrottle"/>
    /// when the session set one, else the vessel throttle. The same double either way when they agree, so a group
    /// without spool keys flies exactly as before.
    /// </summary>
    private static double GroupThrottle(ActiveEngines.ThrusterGroup group, double throttle) =>
        group.EffectiveThrottle ?? throttle;

    /// <summary>
    /// The throttle a group's propellant flow follows (plan 225): <see cref="ActiveEngines.ThrusterGroup.FuelThrottle"/>
    /// when set, else the thrust throttle. A spooling-down engine keeps its thrust but burns nothing.
    /// </summary>
    private static double GroupFuelThrottle(ActiveEngines.ThrusterGroup group, double throttle) =>
        group.FuelThrottle ?? GroupThrottle(group, throttle);

    /// <summary>
    /// Whether any group's effective throttle differs from the vessel throttle. The exact comparison is deliberate:
    /// it selects the code path (the unchanged combined-thruster sum when nothing spools), it is not a computed result.
    /// </summary>
    private static bool HasDistinctGroupThrottles(IReadOnlyList<ActiveEngines.ThrusterGroup> groups, double throttle)
    {
        foreach (var g in groups)
        {
            if (g.EffectiveThrottle is { } e && e != throttle)
                return true;
        }
        return false;
    }

    private static double GroupScale(Dictionary<ActiveEngines.ThrusterGroup, double>? scales, ActiveEngines.ThrusterGroup group) =>
        scales is not null && scales.TryGetValue(group, out var s) ? s : 1.0;

    /// <summary>
    /// Thrust at the pressure and throttle. Without jet groups it is the combined thruster's figure, unchanged; with
    /// them it is the sum of each group's own thrust times its jet scale, so the thrust and the drained flow
    /// (<see cref="GroupScale"/> on each group's flow) are scaled by the same factor.
    /// </summary>
    private static double GroupsThrustN(
        IReadOnlyList<ActiveEngines.ThrusterGroup>? groups,
        Dictionary<ActiveEngines.ThrusterGroup, double>? scales,
        SimpleThruster combined, double pressureAtm, double throttle)
    {
        if (groups is null)
            return combined.ThrustForceNewtonsAtPressure(pressureAtm) * throttle;
        if (HasDistinctGroupThrottles(groups, throttle))
        {
            // Plan 092: groups spool at their own pace, so each group's thrust takes its own throttle.
            var spooled = 0.0;
            foreach (var g in groups)
                spooled += g.Thruster.ThrustForceNewtonsAtPressure(pressureAtm) * GroupScale(scales, g) * GroupThrottle(g, throttle);
            return spooled;
        }
        if (scales is null)
            return combined.ThrustForceNewtonsAtPressure(pressureAtm) * throttle;
        var sum = 0.0;
        foreach (var g in groups)
            sum += g.Thruster.ThrustForceNewtonsAtPressure(pressureAtm) * GroupScale(scales, g);
        return sum * throttle;
    }

    /// <summary>
    /// Where the live engines' thrust acts, in the frame of <paramref name="bodyFrameParts"/> (CoM-relative body frame
    /// on the attitude path), or null when no group names an engine part in that list (plan 1656). Each group is
    /// weighted by its nameplate thrust and shared equally between its engines: the same split the joint-stress pass
    /// (plan 1618) uses to place thrust on the engine parts, so the two read one moment.
    /// </summary>
    public static Vec3? CentreOfThrustBody(
        IReadOnlyList<ActiveEngines.ThrusterGroup>? groups, IReadOnlyList<CraftAssemblyPart> bodyFrameParts)
    {
        if (groups is null)
            return null;
        var n = bodyFrameParts.Count;
        var sum = Vec3.Zero;
        var weight = 0.0;
        for (var g = 0; g < groups.Count; g++)
        {
            var engines = groups[g].EnginePartIndices;
            if (engines.Count == 0)
                continue;
            var each = groups[g].Thruster.ThrustForceNewtons / engines.Count;
            for (var e = 0; e < engines.Count; e++)
            {
                var idx = engines[e];
                if ((uint)idx >= (uint)n)
                    continue;
                sum += bodyFrameParts[idx].LocalPose.Position * each;
                weight += each;
            }
        }
        return weight > 0 ? sum / weight : null;
    }

    /// <summary>
    /// Plan 2373 C: the moment about the centre of mass (body frame) of <paramref name="thrustN"/> shared over the groups' engines as
    /// <see cref="CentreOfThrustBody"/> shares it, each engine pushing along its own axis (<see cref="ActiveEngines.ThrusterGroup.EnginePushAxes"/>, turned by
    /// its part's body-frame pose, a flipped part's axis reflected first; +Y when the group carries none). Null when no engine counts.
    /// <paramref name="lineBody"/> is the direction the step flies the thrust along (body frame); when it is given and differs from the engines' own mean axis
    /// (a gimbal deflection carried in the step's thrust direction), every engine's axis is turned by the turn from that mean onto it, so the deflection's
    /// moment stays in (plan 1896 takes the gimbal's own torque out of the control torque for that reason).
    /// </summary>
    public static Vec3? ThrustMomentBody(
        IReadOnlyList<ActiveEngines.ThrusterGroup>? groups, IReadOnlyList<CraftAssemblyPart> bodyFrameParts, double thrustN, Vec3? lineBody = null)
    {
        if (groups is null)
            return null;
        var n = bodyFrameParts.Count;
        var mean = Vec3.Zero;
        var weight = 0.0;
        for (var pass = 0; pass < 2; pass++)
        {
            var turn = Quat.Identity;
            if (pass == 1)
            {
                if (weight <= 0)
                    return null;
                if (lineBody is { } line && line.Magnitude > 1e-12 && mean.Magnitude > 1e-12)
                {
                    var from = mean.Normalized;
                    var to = line.Normalized;
                    var cross = Vec3.Cross(from, to);
                    var sin = cross.Magnitude;
                    if (sin > 1e-12)
                        turn = Quat.FromAxisAngle(cross / sin, System.Math.Atan2(sin, Vec3.Dot(from, to)));
                }
            }
            var moment = Vec3.Zero;
            for (var g = 0; g < groups.Count; g++)
            {
                var engines = groups[g].EnginePartIndices;
                if (engines.Count == 0)
                    continue;
                var axes = groups[g].EnginePushAxes;
                var each = groups[g].Thruster.ThrustForceNewtons / engines.Count;
                for (var e = 0; e < engines.Count; e++)
                {
                    var idx = engines[e];
                    if ((uint)idx >= (uint)n)
                        continue;
                    var part = bodyFrameParts[idx];
                    var local = axes is not null && e < axes.Count ? part.Flipped(axes[e]) : Vec3.UnitY;
                    var axisBody = part.LocalPose.Rotation.Rotate(CraftAssembly.AssemblyToBodyPosition(local));
                    if (pass == 0)
                    {
                        mean += axisBody * each;
                        weight += each;
                    }
                    else
                    {
                        moment += Vec3.Cross(part.LocalPose.Position, turn.Rotate(axisBody) * each);
                    }
                }
            }
            if (pass == 1)
                return moment * (thrustN / weight);
        }
        return null;
    }

    /// <summary>Sum of the groups' thrust and mass flow as one thruster (plan 046).</summary>
    private static SimpleThruster CombineGroups(IReadOnlyList<ActiveEngines.ThrusterGroup> groups)
    {
        double thrust = 0, mdot = 0, ecFlow = 0;
        foreach (var g in groups)
        {
            thrust += g.Thruster.ThrustForceNewtons;
            mdot += g.Thruster.PropellantMassFlowKgPerSec;
            ecFlow += g.Thruster.PropellantMassFlowKgPerSec * g.Thruster.ElectricChargePerKg;
        }
        // ṁ-weighted Isp endpoints, so Isp(p)·g0·ṁ of the combination equals the groups' sum.
        // The mix is only used for display/availability here; each group drains its own mix.
        double vacFlow = 0, slFlow = 0;
        foreach (var g in groups)
        {
            // The Isp-carrying share of the flow (plan 091); the whole flow for a rocket, so unchanged there.
            vacFlow += g.Thruster.VacuumIspSeconds * g.Thruster.IspPropellantMassFlowKgPerSec;
            slFlow += g.Thruster.SeaLevelIspSeconds * g.Thruster.IspPropellantMassFlowKgPerSec;
        }
        return new SimpleThruster(groups[0].Thruster.PropellantMix,
            thrust / (mdot * SimpleThruster.StandardGravity), mdot,
            vacuumIspSeconds: vacFlow / mdot, seaLevelIspSeconds: slFlow / mdot)
        {
            ElectricChargePerKg = ecFlow / mdot,
        };
    }

    /// <summary>Plan 153: recursion cap and the remainder below which a burnout step just coasts.</summary>
    private const int MaxGroupBurnoutDepth = 16;
    private const double MinBurnoutRemainderSeconds = 1e-12;

    /// <summary>
    /// Per-group feed path (plan 046 Phase B). Each group drains from its own feed tanks.
    /// The caller passes only live groups and a thruster combined from them; t_fire is the minimum
    /// over groups, the remainder coasts, and the next step drops the group that ran dry.
    /// </summary>
    private static (PhysicsState, ResourceInventory, Vec3) StepWithThrusterGroups(
        PhysicsState state,
        ResourceInventory inventory,
        double mu,
        double deltaTime,
        SimpleThruster thruster,
        AtmosphereSource? atmosphere,
        AeroProfile? aeroProfile,
        double throttle,
        Vec3? thrustDirectionOverride,
        double? rotationPeriodSeconds,
        IReadOnlyList<ActiveEngines.ThrusterGroup> thrusterGroups,
        int depth = 0)
    {
        // Jet thrust scales per group (plan 091 [H]); null when no group is a jet, so rockets take the old path.
        var jetScales = GroupJetScales(thrusterGroups, state.Position, state.Velocity, atmosphere, rotationPeriodSeconds);

        // t_fire = the minimum over the (all live, see caller) groups using mix-aware burn time.
        var tFire = deltaTime;
        foreach (var group in thrusterGroups)
        {
            var groupMdot = group.Thruster.PropellantMassFlowKgPerSec * GroupFuelThrottle(group, throttle) * GroupScale(jetScales, group);
            if (groupMdot > 0)
            {
                var groupTFire = inventory.MixBurnTimeAvailable(
                    group.Thruster.PropellantMix, groupMdot, group.FeedTankIndices);
                tFire = System.Math.Min(tFire, groupTFire);
            }
        }
        tFire = System.Math.Min(tFire, deltaTime);

        if (tFire <= 0)
        {
            var mass = inventory.TotalMassKg;
            var aEmpty = SampleExtra(state.Position, state.Velocity, mass, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
            var coast = StepMotion(state, mu, deltaTime, mass, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
            return (coast, inventory, aEmpty);
        }

        // Pressure-dependent thrust
        var pressureAtm = SamplePressureAtm(state.Position, atmosphere);
        var thrustN = GroupsThrustN(thrusterGroups, jetScales, thruster, pressureAtm, throttle);

        var mass0 = inventory.TotalMassKg;
        var direction = thruster.ThrustDirection(state.RelativeState, thrustDirectionOverride);
        var aThrust = direction * (thrustN / mass0);
        var aBurn = SampleExtra(state.Position, state.Velocity, mass0, aThrust, atmosphere, aeroProfile, rotationPeriodSeconds);

        // Burn segment
        var afterBurn = StepMotion(state, mu, tFire, mass0, aThrust, atmosphere, aeroProfile, rotationPeriodSeconds);

        // Drain per-group using the mix
        var drain = new ResourceInventory.DrainBatch(inventory);
        for (var gi = 0; gi < thrusterGroups.Count; gi++)
        {
            var group = thrusterGroups[gi];
            var groupMdot = group.Thruster.PropellantMassFlowKgPerSec * GroupFuelThrottle(group, throttle) * GroupScale(jetScales, group);
            var groupMassBurned = groupMdot * tFire;
            if (groupMassBurned > 0)
                drain.DrainMix(group.Thruster.PropellantMix, groupMassBurned, group.FeedTankIndices);
        }
        var inv = drain.Result;

        afterBurn = afterBurn with { Mass = inv.TotalMassKg };

        if (tFire >= deltaTime)
            return (afterBurn, inv, aBurn);

        var coastDt = deltaTime - tFire;

        // Plan 153: one group ran dry mid-step; the others keep burning for the remainder. Step it again from the
        // post-burn state through the same method (LiveGroups drops the dry group). The step's acceleration is the
        // time-weighted mean of the segments, so the reported thrust is what the step really applied.
        if (depth < MaxGroupBurnoutDepth && coastDt >= MinBurnoutRemainderSeconds)
        {
            var liveAfter = ActiveEngines.LiveGroups(thrusterGroups, inv);
            if (liveAfter.Count > 0)
            {
                var (afterRest, invRest, aRest) = StepWithThrusterGroups(
                    afterBurn, inv, mu, coastDt, CombineGroups(liveAfter), atmosphere, aeroProfile,
                    throttle, thrustDirectionOverride, rotationPeriodSeconds, liveAfter, depth + 1);
                var aMean = (aBurn * tFire + aRest * coastDt) / deltaTime;
                return (afterRest, invRest, aMean);
            }
        }

        // Coast remainder after empty
        var aCoast = SampleExtra(
            afterBurn.Position, afterBurn.Velocity, inv.TotalMassKg, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
        var afterCoast = StepMotion(
            afterBurn, mu, coastDt, inv.TotalMassKg, Vec3.Zero, atmosphere, aeroProfile, rotationPeriodSeconds);
        afterCoast = afterCoast with { Mass = inv.TotalMassKg };
        return (afterCoast, inv, aCoast);
    }

    /// <summary>Whether any group can still draw propellant (a loop, not a closure and an enumerator for every step).</summary>
    private static bool AnyGroupHasPropellant(IReadOnlyList<ActiveEngines.ThrusterGroup> groups, ResourceInventory inventory)
    {
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (inventory.HasDrainablePropellant(g.Thruster.PropellantMix, g.FeedTankIndices))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Mirrors <see cref="StepWithThruster"/>'s split-burn structure (kept as a separate method
    /// rather than further parameterizing <see cref="StepWithThruster"/>, so the flat-<c>AeroProfile</c>
    /// call path and this per-part-aero one stay textually independent — see the type's remarks on
    /// double-counting) but advances via <see cref="PhysicsIntegrator.StepWithAttitude"/> so attitude
    /// and per-part aero apply through both the burn and coast-remainder segments.
    /// </summary>
    private static (PhysicsState, ResourceInventory, Vec3, AttitudeState, Vec3, Vec3, Aero.VesselAeroResult) StepWithThrusterAttitude(
        PhysicsState state,
        ResourceInventory inventory,
        double mu,
        double deltaTime,
        SimpleThruster thruster,
        AttitudeState attitude,
        IReadOnlyList<CraftAssemblyPart> bodyFrameParts,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        PhysicsConfig vesselPhysics,
        double momentOfInertia,
        Vec3 controlTorque,
        AtmosphereSource? atmosphere,
        ResourceFlowMode flowMode,
        double throttle,
        Vec3? thrustDirectionOverride,
        double? rotationPeriodSeconds = null,
        IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        Vec3 extraWorldAcceleration = default,
        IReadOnlyList<ActiveEngines.ThrusterGroup>? thrusterGroups = null,
        Periapsis.Sim.Aero.VesselDragOcclusion? dragOcclusion = null,
        Vec3 gimbalTorque = default,
        int depth = 0)
    {
        // Per-group feed (plan 046 Phase B): drop dry groups and fly on the live ones' combined
        // thrust. An empty live list means every section is dry, so propMassAvailable is 0: coast.
        if (thrusterGroups is { Count: > 0 })
        {
            thrusterGroups = ActiveEngines.LiveGroups(thrusterGroups, inventory);
            if (thrusterGroups.Count > 0)
                thruster = CombineGroups(thrusterGroups);
        }

        // Mix-aware propellant availability check
        var hasPropellant = thrusterGroups is not null
            ? AnyGroupHasPropellant(thrusterGroups, inventory)
            : inventory.HasDrainablePropellant(thruster.PropellantMix, flowMode);
        if (!hasPropellant)
        {
            var mass = inventory.TotalMassKg;
            var (thrustAcc, aeroAcc) = SplitExtraVesselAero(
                state.Position, state.Velocity, mass, extraWorldAcceleration, attitude, atmosphere,
                bodyFrameParts, dragCubesByPartName, vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
                dragOcclusion: dragOcclusion);
            var aEmpty = thrustAcc + aeroAcc;
            var (coast, newAttitude, coastAero) = PhysicsIntegrator.StepWithAttitude(
                state, attitude, mu, deltaTime, mass, extraWorldAcceleration, controlTorque, momentOfInertia,
                vesselPhysics.AngularDragMultiplier, atmosphere, bodyFrameParts, dragCubesByPartName,
                vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
                dragOcclusion: dragOcclusion);
            return (coast, inventory, aEmpty, newAttitude, thrustAcc, aeroAcc, coastAero);
        }

        // Jet thrust scale (plan 091 [H]): per group when groups drive the step, else the one thruster. 1.0 for rockets.
        var jetScales = thrusterGroups is not null
            ? GroupJetScales(thrusterGroups, state.Position, state.Velocity, atmosphere, rotationPeriodSeconds)
            : null;
        var singleScale = thrusterGroups is null
            ? JetScaleOf(thruster, state.Position, state.Velocity, atmosphere, rotationPeriodSeconds)
            : 1.0;
        var mDot = thruster.PropellantMassFlowKgPerSec * throttle * singleScale;
        double tFire;
        if (thrusterGroups is not null)
        {
            // Per-group t_fire: minimum across groups using mix-aware burn time
            tFire = deltaTime;
            foreach (var group in thrusterGroups)
            {
                var groupMdot = group.Thruster.PropellantMassFlowKgPerSec * GroupFuelThrottle(group, throttle) * GroupScale(jetScales, group);
                if (groupMdot > 0)
                {
                    var groupTFire = inventory.MixBurnTimeAvailable(
                        group.Thruster.PropellantMix, groupMdot, group.FeedTankIndices);
                    tFire = System.Math.Min(tFire, groupTFire);
                }
            }
            tFire = System.Math.Min(tFire, deltaTime);
        }
        else
        {
            var burnTimeAvailable = inventory.MixBurnTimeAvailable(thruster.PropellantMix, mDot, flowMode);
            tFire = System.Math.Min(deltaTime, burnTimeAvailable);
        }

        // Pressure-dependent thrust
        var pressureAtm = SamplePressureAtm(state.Position, atmosphere);
        var thrustN = GroupsThrustN(thrusterGroups, jetScales, thruster, pressureAtm, throttle) * singleScale;

        var mass0 = inventory.TotalMassKg;
        var direction = thrustDirectionOverride ?? attitude.Orientation.Rotate(Vec3.UnitZ);
        var aThrust = direction * (thrustN / mass0);
        var aApplied = aThrust + extraWorldAcceleration;

        // Plan 1656: thrust whose line misses the centre of mass turns the craft. The force above acts at the engines,
        // not at the centre of mass, so its moment r x F (body frame, CoM-relative arms) joins the control torque for
        // the burn. Before this only a gimbal deflection gave thrust any moment, and an off-centre engine flew straight.
        // Plan 1896 (ported from 1890): the gimbal's own torque (the gimbal part of controlTorque) is the moment of this same thrust line
        // turned by the deflection, so it is taken out here before the line's moment goes in. Counting both doubled a
        // deflected engine's torque (a 2 degree deflection gave 0.83 MN m against 0.41 MN m of r x F). Without a thrust
        // line to carry it (no engine groups), the gimbal torque stays in controlTorque.
        var burnTorque = controlTorque;
        // Plan 2373 C: each engine's own moment r x F along its own axis (its part's pose, and the model's cant where the thrust transform has one). One
        // shared direction through one centre of thrust gave three tilted spin motors round a stage no roll at all: their tangential pushes cancel in the
        // sum of forces, not in the sum of moments.
        if (thrustN > 0 && ThrustMomentBody(thrusterGroups, bodyFrameParts, thrustN, attitude.Orientation.Inverse.Rotate(direction)) is { } moment)
        {
            burnTorque = controlTorque - gimbalTorque + moment;
        }

        var (thrustBurn, aeroBurn) = SplitExtraVesselAero(
            state.Position, state.Velocity, mass0, aApplied, attitude, atmosphere,
            bodyFrameParts, dragCubesByPartName, vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
            dragOcclusion: dragOcclusion);
        var aBurn = thrustBurn + aeroBurn;

        // Burn segment
        var (afterBurnState, attitudeAfterBurn, burnAero) = PhysicsIntegrator.StepWithAttitude(
            state, attitude, mu, tFire, mass0, aApplied, burnTorque, momentOfInertia,
            vesselPhysics.AngularDragMultiplier, atmosphere, bodyFrameParts, dragCubesByPartName,
            vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
            dragOcclusion: dragOcclusion);

        // Drain: per-group when groups available, otherwise vessel-wide — using the mix
        ResourceInventory invAfter;
        if (thrusterGroups is not null)
        {
            var drain = new ResourceInventory.DrainBatch(inventory);
            for (var gi = 0; gi < thrusterGroups.Count; gi++)
            {
                var group = thrusterGroups[gi];
                var groupMdot = group.Thruster.PropellantMassFlowKgPerSec * GroupFuelThrottle(group, throttle) * GroupScale(jetScales, group);
                var groupMassBurned = groupMdot * tFire;
                if (groupMassBurned > 0)
                    drain.DrainMix(group.Thruster.PropellantMix, groupMassBurned, group.FeedTankIndices);
            }
            invAfter = drain.Result;
        }
        else
        {
            var propMassBurned = mDot * tFire;
            invAfter = inventory.DrainMix(thruster.PropellantMix, propMassBurned, flowMode);
        }

        afterBurnState = afterBurnState with { Mass = invAfter.TotalMassKg };

        if (tFire >= deltaTime)
            return (afterBurnState, invAfter, aBurn, attitudeAfterBurn, thrustBurn, aeroBurn, burnAero);

        var coastDt = deltaTime - tFire;

        // Plan 153: one group ran dry mid-step; the others keep burning for the remainder. Step it again from the
        // post-burn state (the entry drops dry groups); report the time-weighted mean of the segments.
        if (thrusterGroups is { Count: > 0 } && depth < MaxGroupBurnoutDepth && coastDt >= MinBurnoutRemainderSeconds
            && ActiveEngines.LiveGroups(thrusterGroups, invAfter).Count > 0)
        {
            var rest = StepWithThrusterAttitude(
                afterBurnState, invAfter, mu, coastDt, thruster, attitudeAfterBurn, bodyFrameParts,
                dragCubesByPartName, vesselPhysics, momentOfInertia, controlTorque, atmosphere, flowMode, throttle,
                thrustDirectionOverride, rotationPeriodSeconds, liftingSurfacesByPartName, extraWorldAcceleration,
                thrusterGroups, dragOcclusion, gimbalTorque, depth + 1);
            var wBurn = tFire / deltaTime;
            var wRest = coastDt / deltaTime;
            var restAero = rest.Item7.NetForce.SqrMagnitude > 0 ? rest.Item7 : burnAero;
            return (rest.Item1, rest.Item2, aBurn * wBurn + rest.Item3 * wRest, rest.Item4,
                thrustBurn * wBurn + rest.Item5 * wRest, aeroBurn * wBurn + rest.Item6 * wRest, restAero);
        }

        // Coast remainder after empty
        var (thrustCoast, aeroCoast) = SplitExtraVesselAero(
            afterBurnState.Position, afterBurnState.Velocity, invAfter.TotalMassKg, extraWorldAcceleration,
            attitudeAfterBurn, atmosphere, bodyFrameParts, dragCubesByPartName, vesselPhysics, rotationPeriodSeconds,
            liftingSurfacesByPartName,
            dragOcclusion: dragOcclusion);
        var aCoast = thrustCoast + aeroCoast;
        var (afterCoastState, attitudeAfterCoast, coastPhaseAero) = PhysicsIntegrator.StepWithAttitude(
            afterBurnState, attitudeAfterBurn, mu, coastDt, invAfter.TotalMassKg, extraWorldAcceleration, controlTorque,
            momentOfInertia, vesselPhysics.AngularDragMultiplier, atmosphere, bodyFrameParts,
            dragCubesByPartName, vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
            dragOcclusion: dragOcclusion);
        afterCoastState = afterCoastState with { Mass = invAfter.TotalMassKg };
        // Burn phase first, coast phase second within one step. Report whichever actually sampled
        // aero: the coast phase's figure is the later one and normally the right answer, but a step
        // that was almost entirely burn leaves it zero, and reporting zero there would blink the
        // drag arrow off for that frame.
        var reportedAero = coastPhaseAero.NetForce.SqrMagnitude > 0 ? coastPhaseAero : burnAero;
        return (afterCoastState, invAfter, aCoast, attitudeAfterCoast, thrustCoast, aeroCoast, reportedAero);
    }

    /// <summary>
    /// Split <c>a_thrust</c> and <c>a_aero</c> (per-part <see cref="VesselAeroSampler"/>, not the flat
    /// <see cref="AeroProfile"/>) at a sample state. Returns (thrustAcceleration, aeroAcceleration) separately.
    /// <paramref name="velocity"/> is WORLD frame (<see cref="PhysicsState"/>'s own convention); see
    /// <see cref="PhysicsIntegrator.StepWithAttitude"/>'s remarks for why it must be rotated into BODY
    /// frame — and <see cref="VesselAeroSampler.Sample"/> called with <see cref="Quat.Identity"/>, not
    /// <paramref name="attitude"/>.<c>Orientation</c> — before it shares one frame with
    /// <paramref name="bodyFrameParts"/>.
    /// </summary>
    private static (Vec3 ThrustAcceleration, Vec3 AeroAcceleration) SplitExtraVesselAero(
        Vec3 position,
        Vec3 velocity,
        double mass,
        Vec3 thrustAcceleration,
        AttitudeState attitude,
        AtmosphereSource? atmosphere,
        IReadOnlyList<CraftAssemblyPart> bodyFrameParts,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        PhysicsConfig vesselPhysics,
        double? rotationPeriodSeconds = null,
        IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        Periapsis.Sim.Aero.VesselDragOcclusion? dragOcclusion = null)
    {
        var aeroAcceleration = Vec3.Zero;
        if (atmosphere is { } atm)
        {
            // Atmosphere co-rotation correction (plan 021a).
            var vAtm = velocity - Frames.BodyFixedFrame.SurfaceVelocity(position, rotationPeriodSeconds);
            var altitude = atm.Altitude(position.Magnitude);
            var density = atm.SampleAltitude(altitude).Density;
            var speed = vAtm.Magnitude;
            // plan 458: a spinning rotor works in still air too.
            if (density > 0 && (speed > 0 || dragOcclusion?.Rotors is not null))
            {
                var mach = PhysicsIntegrator.ComputeMach(atm, altitude, speed);
                var velocityBody = attitude.Orientation.Inverse.Rotate(vAtm);
                var result = VesselAeroSampler.Sample(
                    Quat.Identity, velocityBody, mach, density, bodyFrameParts, dragCubesByPartName, vesselPhysics,
                    liftingSurfacesByPartName: liftingSurfacesByPartName,
                    dragOcclusion: dragOcclusion, angularVelocityBody: attitude.AngularVelocity);
                aeroAcceleration = attitude.Orientation.Rotate(result.NetForce) / mass;
            }
        }

        return (thrustAcceleration, aeroAcceleration);
    }

    /// <summary>
    /// <c>a_thrust + a_aero</c> (per-part <see cref="VesselAeroSampler"/>, not the flat
    /// <see cref="AeroProfile"/>) at a sample state — the <see cref="StepWithAttitude"/> analogue of
    /// <see cref="SampleExtra"/>, for the same handoff/coast-reporting purpose. <paramref name="velocity"/>
    /// is WORLD frame (<see cref="PhysicsState"/>'s own convention); see
    /// <see cref="PhysicsIntegrator.StepWithAttitude"/>'s remarks for why it must be rotated into BODY
    /// frame — and <see cref="VesselAeroSampler.Sample"/> called with <see cref="Quat.Identity"/>, not
    /// <paramref name="attitude"/>.<c>Orientation</c> — before it shares one frame with
    /// <paramref name="bodyFrameParts"/>.
    /// </summary>
    private static Vec3 SampleExtraVesselAero(
        Vec3 position,
        Vec3 velocity,
        double mass,
        Vec3 thrustAcceleration,
        AttitudeState attitude,
        AtmosphereSource? atmosphere,
        IReadOnlyList<CraftAssemblyPart> bodyFrameParts,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        PhysicsConfig vesselPhysics,
        double? rotationPeriodSeconds = null,
        IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        Periapsis.Sim.Aero.VesselDragOcclusion? dragOcclusion = null)
    {
        var (thrust, aero) = SplitExtraVesselAero(
            position, velocity, mass, thrustAcceleration, attitude, atmosphere,
            bodyFrameParts, dragCubesByPartName, vesselPhysics, rotationPeriodSeconds, liftingSurfacesByPartName,
            dragOcclusion: dragOcclusion);
        return thrust + aero;
    }

    /// <summary><c>a_thrust + a_drag</c> at a sample state (handoff / coast reporting).</summary>
    internal static Vec3 SampleExtra(
        Vec3 position,
        Vec3 velocity,
        double mass,
        Vec3 thrustAcceleration,
        AtmosphereSource? atmosphere,
        AeroProfile? aeroProfile,
        double? rotationPeriodSeconds = null)
    {
        var a = thrustAcceleration;
        if (atmosphere is not null && aeroProfile is not null)
        {
            // Atmosphere co-rotation correction (plan 021a).
            var vAtm = velocity - Frames.BodyFixedFrame.SurfaceVelocity(position, rotationPeriodSeconds);
            a += DragForce.Acceleration(position, vAtm, mass, atmosphere.Value, aeroProfile.Value);
        }
        return a;
    }

    internal static void ValidateAeroPair(AtmosphereSource? atmosphere, AeroProfile? aeroProfile)
    {
        if (atmosphere is null != aeroProfile is null)
            throw new ArgumentException("Atmosphere and aero profile must both be set or both null.");
    }

    private static PhysicsState StepMotion(
        PhysicsState state,
        double mu,
        double dt,
        double mass,
        Vec3 thrustAcceleration,
        AtmosphereSource? atmosphere,
        AeroProfile? aeroProfile,
        double? rotationPeriodSeconds = null)
    {
        if (dt <= 0)
            return state with { Mass = mass };

        return PhysicsIntegrator.StepWithAero(
            state, mu, dt, mass, thrustAcceleration, atmosphere, aeroProfile, rotationPeriodSeconds);
    }
}
