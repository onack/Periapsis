// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Physics;

/// <summary>
/// Dual-mode vessel façade: on-rails Kepler or point-mass RK4 physics with documented handoff
/// (docs/09 §2.4). Immutable updates — methods return a new session.
/// </summary>
public sealed class FlightSession
{
    /// <summary>Plan 2104: the share of our own measured surface authority below which a hosted aerodynamics mod's reported authority is not used to size the control law's command.</summary>
    public const double ExternalAuthorityFloorShare = 0.2;

    private FlightSession(
        FlightMode mode,
        RailsVessel? rails,
        PhysicsState? physicsState,
        HandoffPolicy policy,
        int consecutiveCoastSteps,
        string? name,
        AttitudeState? attitude = null,
        double lastGimbalPitchRadians = 0.0,
        double lastGimbalYawRadians = 0.0,
        Vec3 lastThrustAccelerationWorldFrame = default,
        Vec3 lastAeroAccelerationWorldFrame = default,
        Vec3 lastDragForceBodyFrame = default,
        Vec3 lastDragTorqueBodyFrame = default,
        Vec3 lastLiftForceBodyFrame = default,
        Vec3 lastLiftTorqueBodyFrame = default,
        Vec3 lastReactionWheelTorqueBodyFrame = default,
        Vec3 lastGimbalTorqueBodyFrame = default,
        Vec3 lastRcsTorqueBodyFrame = default,
        Vec3 lastThrustApplicationPointBodyFrame = default,
        double[]? lastRcsTranslationFiringThrusters = null,
        double[]? lastRcsTorqueFiringThrusters = null,
        int rejectedSteps = 0)
    {
        RejectedSteps = rejectedSteps;
        Mode = mode;
        Rails = rails;
        ActivePhysics = physicsState;
        Policy = policy;
        ConsecutiveCoastSteps = consecutiveCoastSteps;
        Name = name;
        Attitude = attitude;
        LastGimbalPitchRadians = lastGimbalPitchRadians;
        LastGimbalYawRadians = lastGimbalYawRadians;
        LastThrustAccelerationWorldFrame = lastThrustAccelerationWorldFrame;
        LastAeroAccelerationWorldFrame = lastAeroAccelerationWorldFrame;
        LastDragForceBodyFrame = lastDragForceBodyFrame;
        LastDragTorqueBodyFrame = lastDragTorqueBodyFrame;
        LastLiftForceBodyFrame = lastLiftForceBodyFrame;
        LastLiftTorqueBodyFrame = lastLiftTorqueBodyFrame;
        LastReactionWheelTorqueBodyFrame = lastReactionWheelTorqueBodyFrame;
        LastGimbalTorqueBodyFrame = lastGimbalTorqueBodyFrame;
        LastRcsTorqueBodyFrame = lastRcsTorqueBodyFrame;
        LastThrustApplicationPointBodyFrame = lastThrustApplicationPointBodyFrame;
        LastRcsTranslationFiringThrusters = lastRcsTranslationFiringThrusters;
        LastRcsTorqueFiringThrusters = lastRcsTorqueFiringThrusters;
    }

    public FlightMode Mode { get; }
    public RailsVessel? Rails { get; }
    /// <summary>Non-null when <see cref="Mode"/> is <see cref="FlightMode.Physics"/>.</summary>
    public PhysicsState? ActivePhysics { get; }
    public HandoffPolicy Policy { get; }
    public int ConsecutiveCoastSteps { get; }
    public string? Name { get; }

    /// <summary>
    /// Rotational state (docs/plans/020-vessel-attitude-dynamics-task.md Block 4), threaded through
    /// the session's step API the same way <see cref="ActivePhysics"/> already is: null for a
    /// session that never opted into attitude dynamics (every pre-020 caller), carried forward
    /// unchanged across mode transitions (rails↔physics) that don't themselves evolve it, and only
    /// advanced by the <c>AdvancePowered</c> overload that also takes a full attitude context
    /// (parts, drag cubes, physics config, moment of inertia).
    /// </summary>
    public AttitudeState? Attitude { get; }

    /// <summary>
    /// Last-applied gimbal deflection pitch, in radians, from the most recent <c>AdvancePowered</c>
    /// substep (Block 5 of docs/plans/024-engine-gimbal-thrust-vectoring-task.md).
    /// Zero when attitude dynamics are not active or gimbal mounts are not supplied.
    /// </summary>
    public double LastGimbalPitchRadians { get; }

    /// <summary>
    /// Last-applied gimbal deflection yaw, in radians, from the most recent <c>AdvancePowered</c>
    /// substep. Zero when attitude dynamics are not active or gimbal mounts are not supplied.
    /// </summary>
    public double LastGimbalYawRadians { get; }

    /// <summary>
    /// Last-applied thrust acceleration from the most recent <c>AdvancePowered</c> substep,
    /// in world frame (docs/plans/025-force-vector-overlay-task.md Block 3).
    /// Zero when no thruster is active or firing.
    /// </summary>
    public Vec3 LastThrustAccelerationWorldFrame { get; }

    /// <summary>
    /// Last-applied aerodynamic acceleration from the most recent <c>AdvancePowered</c> substep,
    /// in world frame. Zero in vacuum or when no airspeed.
    /// </summary>
    public Vec3 LastAeroAccelerationWorldFrame { get; }

    /// <summary>
    /// Last-applied drag force from the most recent <c>AdvancePowered</c> substep,
    /// in vessel body frame (relative to centre of mass).
    /// Zero in vacuum or at zero airspeed.
    /// </summary>
    public Vec3 LastDragForceBodyFrame { get; }

    /// <summary>
    /// Last-applied drag torque from the most recent <c>AdvancePowered</c> substep,
    /// in vessel body frame.
    /// </summary>
    public Vec3 LastDragTorqueBodyFrame { get; }

    /// <summary>
    /// Last-applied lift force from the most recent <c>AdvancePowered</c> substep,
    /// in vessel body frame (relative to centre of mass).
    /// Zero when no lifting surfaces or no lift production.
    /// </summary>
    public Vec3 LastLiftForceBodyFrame { get; }

    /// <summary>
    /// Last-applied lift torque from the most recent <c>AdvancePowered</c> substep,
    /// in vessel body frame.
    /// </summary>
    public Vec3 LastLiftTorqueBodyFrame { get; }

    /// <summary>
    /// Last-applied reaction-wheel control torque from the most recent <c>AdvancePowered</c> substep,
    /// in vessel body frame.
    /// Zero when no reaction wheels are active or available.
    /// </summary>
    public Vec3 LastReactionWheelTorqueBodyFrame { get; }

    /// <summary>
    /// Last-applied gimbal control torque (from engine deflection) from the most recent <c>AdvancePowered</c> substep,
    /// in vessel body frame.
    /// Zero when no gimbal mounts are active or the engine is not firing.
    /// </summary>
    public Vec3 LastGimbalTorqueBodyFrame { get; }

    /// <summary>
    /// Last-applied RCS control torque from the most recent <c>AdvancePowered</c> substep,
    /// in vessel body frame.
    /// Zero when RCS is disabled or no propellant available.
    /// </summary>
    public Vec3 LastRcsTorqueBodyFrame { get; }

    /// <summary>
    /// Last-applied engine mount position where thrust is applied,
    /// in vessel body frame relative to centre of mass.
    /// Zero vector when no gimbal mounts are defined.
    /// </summary>
    public Vec3 LastThrustApplicationPointBodyFrame { get; }

    /// <summary>
    /// Per-thruster duty cycle (0.0–1.0) from the most recent RCS translation computation (plan 029).
    /// Same length as the input RCS thruster list. Null when RCS translation was not computed.
    /// </summary>
    public double[]? LastRcsTranslationFiringThrusters { get; }

    /// <summary>
    /// Per-thruster duty cycle (0.0–1.0) from the most recent RCS torque computation (plan 029).
    /// Same length as the input RCS thruster list. Null when RCS torque was not computed.
    /// </summary>
    public double[]? LastRcsTorqueFiringThrusters { get; }

    /// <summary>
    /// Plan 2365: the substeps of this flight that <see cref="PhysicsStepGuard"/> refused (their state was put back). Zero on a flight that never
    /// produced an impossible step; the acceptance runs of plan 2365 must read zero.
    /// </summary>
    public int RejectedSteps { get; }

    /// <summary>
    /// This session with <paramref name="attitude"/> substituted and everything else carried over.
    /// Used to seed rotational state onto a session created before an attitude was known, and to
    /// re-attach it across the surface-pinning rebuilds that would otherwise drop it.
    /// </summary>
    public FlightSession WithAttitude(AttitudeState? attitude) =>
        new(Mode, Rails, ActivePhysics, Policy, ConsecutiveCoastSteps, Name, attitude,
            LastGimbalPitchRadians, LastGimbalYawRadians,
            LastThrustAccelerationWorldFrame, LastAeroAccelerationWorldFrame,
            LastDragForceBodyFrame, LastDragTorqueBodyFrame,
            LastLiftForceBodyFrame, LastLiftTorqueBodyFrame,
            LastReactionWheelTorqueBodyFrame, LastGimbalTorqueBodyFrame, LastRcsTorqueBodyFrame,
            LastThrustApplicationPointBodyFrame,
            LastRcsTranslationFiringThrusters, LastRcsTorqueFiringThrusters, RejectedSteps);

    /// <summary>
    /// This session with its physics state replaced and everything else (readouts, attitude, counters) carried over.
    /// A no-op on a rails session. Plan 232: the centre-of-mass shift moves the position without resetting the
    /// last-step thrust and aero readouts the way <see cref="FromPhysics"/> does.
    /// </summary>
    public FlightSession WithPhysics(PhysicsState physics) =>
        Mode != FlightMode.Physics ? this :
        new(Mode, Rails, physics, Policy, ConsecutiveCoastSteps, Name, Attitude,
            LastGimbalPitchRadians, LastGimbalYawRadians,
            LastThrustAccelerationWorldFrame, LastAeroAccelerationWorldFrame,
            LastDragForceBodyFrame, LastDragTorqueBodyFrame,
            LastLiftForceBodyFrame, LastLiftTorqueBodyFrame,
            LastReactionWheelTorqueBodyFrame, LastGimbalTorqueBodyFrame, LastRcsTorqueBodyFrame,
            LastThrustApplicationPointBodyFrame,
            LastRcsTranslationFiringThrusters, LastRcsTorqueFiringThrusters, RejectedSteps);

    /// <summary>
    /// This session under another vessel name (plan 097: a resumed save's key becomes the display name);
    /// everything else, including the rails vessel's own name, is carried over.
    /// </summary>
    public FlightSession WithName(string? name) =>
        new(Mode,
            Rails is null ? null : new RailsVessel(Rails.DominantBodyId, Rails.Elements, Rails.UniversalTime, name),
            ActivePhysics, Policy, ConsecutiveCoastSteps, name, Attitude,
            LastGimbalPitchRadians, LastGimbalYawRadians,
            LastThrustAccelerationWorldFrame, LastAeroAccelerationWorldFrame,
            LastDragForceBodyFrame, LastDragTorqueBodyFrame,
            LastLiftForceBodyFrame, LastLiftTorqueBodyFrame,
            LastReactionWheelTorqueBodyFrame, LastGimbalTorqueBodyFrame, LastRcsTorqueBodyFrame,
            LastThrustApplicationPointBodyFrame,
            LastRcsTranslationFiringThrusters, LastRcsTorqueFiringThrusters, RejectedSteps);

    public double UniversalTime => Mode == FlightMode.Rails
        ? Rails!.UniversalTime
        : ActivePhysics!.Value.UniversalTime;

    public int DominantBodyId => Mode == FlightMode.Rails
        ? Rails!.DominantBodyId
        : ActivePhysics!.Value.DominantBodyId;

    public static FlightSession FromRails(
        RailsVessel vessel,
        HandoffPolicy? policy = null,
        AttitudeState? attitude = null)
    {
        Guard.ThrowIfNull(vessel);
        return new FlightSession(
            FlightMode.Rails,
            vessel,
            physicsState: null,
            policy ?? HandoffPolicy.Default,
            consecutiveCoastSteps: 0,
            vessel.Name,
            attitude,
            lastGimbalPitchRadians: 0.0,
            lastGimbalYawRadians: 0.0,
            lastThrustAccelerationWorldFrame: default,
            lastAeroAccelerationWorldFrame: default,
            lastDragForceBodyFrame: default,
            lastDragTorqueBodyFrame: default,
            lastLiftForceBodyFrame: default,
            lastLiftTorqueBodyFrame: default,
            lastReactionWheelTorqueBodyFrame: default,
            lastGimbalTorqueBodyFrame: default,
            lastRcsTorqueBodyFrame: default,
            lastThrustApplicationPointBodyFrame: default,
            lastRcsTranslationFiringThrusters: null,
            lastRcsTorqueFiringThrusters: null);
    }

    /// <summary>
    /// Start already in physics with a continuous (r,v) state (e.g. free-play pad: v ≈ 0).
    /// </summary>
    public static FlightSession FromPhysics(
        PhysicsState physics,
        HandoffPolicy? policy = null,
        string? name = null,
        AttitudeState? attitude = null)
    {
        if (physics.Mass <= 0)
            throw new ArgumentOutOfRangeException(nameof(physics), "Mass must be positive.");
        return new FlightSession(
            FlightMode.Physics,
            rails: null,
            physics,
            policy ?? HandoffPolicy.Default,
            consecutiveCoastSteps: 0,
            name,
            attitude,
            lastGimbalPitchRadians: 0.0,
            lastGimbalYawRadians: 0.0,
            lastThrustAccelerationWorldFrame: default,
            lastAeroAccelerationWorldFrame: default,
            lastDragForceBodyFrame: default,
            lastDragTorqueBodyFrame: default,
            lastLiftForceBodyFrame: default,
            lastLiftTorqueBodyFrame: default,
            lastReactionWheelTorqueBodyFrame: default,
            lastGimbalTorqueBodyFrame: default,
            lastRcsTorqueBodyFrame: default,
            lastThrustApplicationPointBodyFrame: default,
            lastRcsTranslationFiringThrusters: null,
            lastRcsTorqueFiringThrusters: null);
    }

    /// <summary>
    /// Rails → Physics: sample continuous (r,v) at current UT. Call before continuous thrust.
    /// </summary>
    public FlightSession EnterPhysics(
        IReadOnlyList<BodyRecord> bodies,
        double mass = 1.0)
    {
        if (Mode == FlightMode.Physics)
            return this;

        var body = FindBody(bodies, Rails!.DominantBodyId);
        var phys = PhysicsState.FromRails(Rails, body.Mu, mass);
        return new FlightSession(
            FlightMode.Physics,
            rails: null,
            phys,
            Policy,
            consecutiveCoastSteps: 0,
            Name,
            Attitude,
            LastGimbalPitchRadians,
            LastGimbalYawRadians,
            LastThrustAccelerationWorldFrame,
            LastAeroAccelerationWorldFrame,
            LastDragForceBodyFrame,
            LastDragTorqueBodyFrame,
            LastLiftForceBodyFrame,
            LastLiftTorqueBodyFrame,
            LastReactionWheelTorqueBodyFrame,
            LastGimbalTorqueBodyFrame,
            LastRcsTorqueBodyFrame,
            LastThrustApplicationPointBodyFrame,
            LastRcsTranslationFiringThrusters,
            LastRcsTorqueFiringThrusters);
    }

    /// <summary>
    /// Physics → Rails when policy allows (coasting long enough and above min altitude).
    /// Returns same session if handoff denied.
    /// </summary>
    public FlightSession TryHandoffToRails(
        IReadOnlyList<BodyRecord> bodies,
        Vec3 extraAcceleration)
    {
        if (Mode != FlightMode.Physics)
            return this;

        if (!CanHandoffToRails(bodies, extraAcceleration))
            return this;

        var phys = ActivePhysics!.Value;
        var body = FindBody(bodies, phys.DominantBodyId);
        RailsVessel rails;
        try
        {
            rails = phys.ToRails(body.Mu, Name);
        }
        catch (ArgumentException)
        {
            // Radial / near-parabolic pad loft — stay in physics.
            return this;
        }

        return new FlightSession(
            FlightMode.Rails,
            rails,
            physicsState: null,
            Policy,
            consecutiveCoastSteps: 0,
            Name,
            Attitude,
            LastGimbalPitchRadians,
            LastGimbalYawRadians,
            LastThrustAccelerationWorldFrame,
            LastAeroAccelerationWorldFrame,
            LastDragForceBodyFrame,
            LastDragTorqueBodyFrame,
            LastLiftForceBodyFrame,
            LastLiftTorqueBodyFrame,
            LastReactionWheelTorqueBodyFrame,
            LastGimbalTorqueBodyFrame,
            LastRcsTorqueBodyFrame,
            LastThrustApplicationPointBodyFrame,
            LastRcsTranslationFiringThrusters,
            LastRcsTorqueFiringThrusters);
    }

    /// <summary>Force rails mode by re-elementising (ignores coast counters; still checks altitude if R set).</summary>
    public FlightSession ForceToRails(IReadOnlyList<BodyRecord> bodies)
    {
        if (Mode == FlightMode.Rails)
            return this;

        var phys = ActivePhysics!.Value;
        var body = FindBody(bodies, phys.DominantBodyId);
        if (!AltitudeOk(body, phys.Position))
            throw new InvalidOperationException("Cannot hand off to rails below MinAltitudeForRails.");

        var rails = phys.ToRails(body.Mu, Name);
        return new FlightSession(FlightMode.Rails, rails, null, Policy, 0, Name, Attitude,
            LastGimbalPitchRadians, LastGimbalYawRadians,
            LastThrustAccelerationWorldFrame, LastAeroAccelerationWorldFrame,
            LastDragForceBodyFrame, LastDragTorqueBodyFrame,
            LastLiftForceBodyFrame, LastLiftTorqueBodyFrame,
            LastReactionWheelTorqueBodyFrame, LastGimbalTorqueBodyFrame, LastRcsTorqueBodyFrame,
            LastThrustApplicationPointBodyFrame,
            LastRcsTranslationFiringThrusters, LastRcsTorqueFiringThrusters);
    }

    public bool CanHandoffToRails(IReadOnlyList<BodyRecord> bodies, Vec3 extraAcceleration)
    {
        if (Mode != FlightMode.Physics || ActivePhysics is null)
            return false;

        if (!Policy.IsCoasting(extraAcceleration.Magnitude))
            return false;

        if (ConsecutiveCoastSteps < Policy.CoastStepsRequired)
            return false;

        var phys = ActivePhysics.Value;
        // v = 0 or purely radial: ElementsFromState rejects h = 0.
        if (phys.Velocity.SqrMagnitude == 0 ||
            Vec3.Cross(phys.Position, phys.Velocity).SqrMagnitude == 0)
            return false;

        var body = FindBody(bodies, phys.DominantBodyId);
        return AltitudeOk(body, phys.Position);
    }

    /// <summary>
    /// Advance by <paramref name="deltaTime"/> seconds, dispatching on mode.
    /// Rails uses <see cref="RailsPropagator.Propagate"/>; physics uses fixed RK4 sub-steps ≤ maxStep.
    /// When <paramref name="extraAcceleration"/> is non-zero and mode is Rails, auto-enters physics first.
    /// When atmosphere + aero profile yield positive density at the current state, auto-enters physics.
    /// Per sub-step: <c>a_extra,total = a_user + a_drag</c> (drag re-evaluated each RK4 stage).
    /// SOI re-select runs each physics sub-step (fixed child bodies supported).
    /// </summary>
    public FlightSession Advance(
        double deltaTime,
        double maxStep,
        IReadOnlyList<BodyRecord> bodies,
        IReadOnlyDictionary<int, Vec3> bodyPositionsInertial,
        Vec3? extraAcceleration = null,
        IReadOnlyDictionary<int, Vec3>? bodyVelocitiesInertial = null,
        bool tryRailsHandoffWhenCoasting = true,
        AtmosphereSource? atmosphere = null,
        AeroProfile? aeroProfile = null)
    {
        Guard.ThrowIfNull(bodies);
        Guard.ThrowIfNull(bodyPositionsInertial);
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (maxStep <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxStep));
        PoweredPhysics.ValidateAeroPair(atmosphere, aeroProfile);

        var aUser = extraAcceleration ?? Vec3.Zero;
        var session = this;

        if (session.Mode == FlightMode.Rails)
        {
            var needPhysics = aUser.SqrMagnitude > 0;
            if (!needPhysics && atmosphere is not null && aeroProfile is not null)
            {
                var body = FindBody(bodies, session.Rails!.DominantBodyId);
                var rel = session.Rails.RelativeState(body.Mu);
                var rho = atmosphere.Value.SampleRadialDistance(rel.Position.Magnitude).Density;
                needPhysics = rho > 0;
            }

            if (needPhysics)
                session = session.EnterPhysics(bodies);
        }

        if (session.Mode == FlightMode.Rails)
        {
            var rails = RailsPropagator.Propagate(
                session.Rails!,
                bodies,
                bodyPositionsInertial,
                session.UniversalTime + deltaTime,
                maxStep,
                bodyVelocitiesInertial);
            return new FlightSession(
                FlightMode.Rails, rails, null, session.Policy, 0, session.Name, session.Attitude,
                session.LastGimbalPitchRadians, session.LastGimbalYawRadians,
                lastRcsTranslationFiringThrusters: null,
                lastRcsTorqueFiringThrusters: null);
        }

        var remaining = deltaTime;
        var phys = session.ActivePhysics!.Value;
        var coastSteps = session.ConsecutiveCoastSteps;
        var lastAExtra = aUser;

        while (remaining > 0)
        {
            var dt = remaining < maxStep ? remaining : maxStep;
            var body = FindBody(bodies, phys.DominantBodyId);
            var mass = phys.Mass > 0 ? phys.Mass : 1.0;
            lastAExtra = PoweredPhysics.SampleExtra(
                phys.Position, phys.Velocity, mass, aUser, atmosphere, aeroProfile, body.RotationPeriod);
            phys = PhysicsIntegrator.StepWithAero(
                phys, body.Mu, dt, mass, aUser, atmosphere, aeroProfile, body.RotationPeriod);
            phys = RebindSoi(phys, bodies, bodyPositionsInertial, bodyVelocitiesInertial);

            if (session.Policy.IsCoasting(lastAExtra.Magnitude))
                coastSteps++;
            else
                coastSteps = 0;

            remaining -= dt;
        }

        session = new FlightSession(
            FlightMode.Physics,
            rails: null,
            phys,
            session.Policy,
            coastSteps,
            session.Name,
            session.Attitude,
            lastRcsTranslationFiringThrusters: null,
            lastRcsTorqueFiringThrusters: null);

        if (tryRailsHandoffWhenCoasting && session.Policy.IsCoasting(lastAExtra.Magnitude))
            session = session.TryHandoffToRails(bodies, lastAExtra);

        return session;
    }

    /// <summary>
    /// Physics advance with optional local-tank thruster and optional synthetic drag.
    /// Returns updated inventory. When firing or density &gt; 0 under aero, auto-enters physics.
    /// Handoff coasting uses total extra acceleration <c>a_thrust + a_drag</c>.
    /// </summary>
    public (FlightSession Session, ResourceInventory Inventory) AdvancePowered(
        double deltaTime,
        double maxStep,
        IReadOnlyList<BodyRecord> bodies,
        IReadOnlyDictionary<int, Vec3> bodyPositionsInertial,
        ResourceInventory inventory,
        SimpleThruster? thruster,
        bool firing,
        IReadOnlyDictionary<int, Vec3>? bodyVelocitiesInertial = null,
        bool tryRailsHandoffWhenCoasting = true,
        AtmosphereSource? atmosphere = null,
        AeroProfile? aeroProfile = null,
        ResourceFlowMode flowMode = ResourceFlowMode.AllVessel)
        => AdvancePowered(
            deltaTime,
            maxStep,
            bodies,
            bodyPositionsInertial,
            inventory,
            thruster,
            firing ? 1.0 : 0.0,
            bodyVelocitiesInertial,
            tryRailsHandoffWhenCoasting,
            atmosphere,
            aeroProfile,
            flowMode);

    /// <summary>
    /// Physics advance with a throttle fraction in [0, 1]. <c>throttle == 0</c> is identical to
    /// <c>firing: false</c>. Optional <paramref name="thrustDirectionOverride"/> replaces the
    /// thruster's configured aim (prograde / radial-out / fixed-inertial) when set.
    /// </summary>
    /// <remarks>
    /// <b>Attitude dynamics (docs/plans/020-vessel-attitude-dynamics-task.md Block 4) are opt-in and
    /// additive.</b> When <paramref name="attitude"/>, <paramref name="bodyFrameParts"/>,
    /// <paramref name="dragCubesByPartName"/>, <paramref name="vesselPhysics"/> and
    /// <paramref name="momentOfInertia"/> are <b>all</b> supplied, each physics sub-step calls
    /// <see cref="PoweredPhysics.StepWithAttitude"/> instead of <see cref="PoweredPhysics.Step"/>:
    /// <see cref="Attitude"/> is advanced by real per-part aerodynamic torque plus a control-torque
    /// contribution from <paramref name="controls"/> (omit <paramref name="controls"/> for zero
    /// commanded rate, i.e. torque from aerodynamics/damping alone), and <paramref name="aeroProfile"/> must be
    /// null (the flat drag path and this per-part one are mutually exclusive — see
    /// <see cref="PoweredPhysics"/>'s own remarks). Omitting any one of the five attitude-context
    /// parameters falls back to the pre-020 <see cref="PoweredPhysics.Step"/> path unchanged, and
    /// <see cref="Attitude"/> is carried forward from this session without modification — every
    /// pre-020 caller (none of which passes these) is unaffected.
    ///
    /// <para><b>Control authority (021d/021e).</b> Supply <paramref name="reactionWheelTorque"/>
    /// and/or <paramref name="rcsThrusters"/> to use
    /// <see cref="FlightControls.ControlTorque(FlightControls, AttitudeState, double, Data.Parts.ReactionWheelData.TorquePerAxis, IReadOnlyList{FlightControls.RcsThruster}?, bool, double)"/>
    /// — real, capacity-bounded torque recomputed on every sub-step against that sub-step's own
    /// angular velocity, with RCS propellant drained from <paramref name="inventory"/> as it fires.
    /// Without them the legacy scalar <paramref name="controlGain"/> path is used instead. Note that
    /// passing <c>controlGain: momentOfInertia</c> on that legacy path cancels the vessel's inertia
    /// exactly and yields mass-independent rotation — see
    /// <see cref="FlightControls.ControlTorque(FlightControls, AttitudeState, double, Data.Parts.ReactionWheelData.TorquePerAxis, IReadOnlyList{FlightControls.RcsThruster}?, bool, double)"/>'s
    /// remarks.</para>
    ///
    /// <para><b>Control frame (plan 089).</b> <paramref name="controlFrame"/> is the body-frame rotation <c>K</c> of
    /// the vessel's control part (<see cref="ControlFrames"/>). The control law and RCS translation run in that frame
    /// through <c>ControlFrames.ControlTorqueInFrame</c>,
    /// and the gimbal angles it returns are applied about <c>K·X</c>/<c>K·Y</c> by
    /// <see cref="PoweredPhysics.StepWithAttitude"/>. Null is identity: today's body-frame behaviour.</para>
    /// </remarks>
    public (FlightSession Session, ResourceInventory Inventory) AdvancePowered(
        double deltaTime,
        double maxStep,
        IReadOnlyList<BodyRecord> bodies,
        IReadOnlyDictionary<int, Vec3> bodyPositionsInertial,
        ResourceInventory inventory,
        SimpleThruster? thruster,
        double throttle,
        IReadOnlyDictionary<int, Vec3>? bodyVelocitiesInertial = null,
        bool tryRailsHandoffWhenCoasting = true,
        AtmosphereSource? atmosphere = null,
        AeroProfile? aeroProfile = null,
        ResourceFlowMode flowMode = ResourceFlowMode.AllVessel,
        Vec3? thrustDirectionOverride = null,
        AttitudeState? attitude = null,
        IReadOnlyList<CraftAssemblyPart>? bodyFrameParts = null,
        IReadOnlyDictionary<string, PartDragCubes>? dragCubesByPartName = null,
        PhysicsConfig? vesselPhysics = null,
        double? momentOfInertia = null,
        FlightControls? controls = null,
        double controlGain = 1.0,
        IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        Data.Parts.ReactionWheelData.TorquePerAxis? reactionWheelTorque = null,
        IReadOnlyList<FlightControls.RcsThruster>? rcsThrusters = null,
        bool rcsEnabled = false,
        double controlResponseTimeSeconds = FlightControls.DefaultResponseTimeSeconds,
        bool stabilityAssist = false,
        IReadOnlyList<FlightControls.GimbalMount>? gimbalMounts = null,
        Quat? holdAttitude = null,
        bool isGroundedAndWheeled = false,
        IReadOnlyList<Craft.ActiveEngines.ThrusterGroup>? thrusterGroups = null,
        Periapsis.Sim.Aero.VesselDragOcclusion? dragOcclusion = null,
        Quat? controlFrame = null,
        Periapsis.Sim.Aero.ControlSurfaceState? controlSurfaces = null,
        ControlHandover? controlHandover = null)
    {
        Guard.ThrowIfNull(inventory);
        Guard.ThrowIfNull(bodies);
        Guard.ThrowIfNull(bodyPositionsInertial);
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (maxStep <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxStep));
        if (throttle < 0 || throttle > 1)
            throw new ArgumentOutOfRangeException(nameof(throttle), "Throttle must be in [0, 1].");

        // Build fallback drag cubes when none provided — enables attitude dynamics even without
        // per-part drag cube data (drag cubes live in PartDatabase.cfg inside sharedassets9.assets).
        var effectiveDragCubes = dragCubesByPartName;
        if (effectiveDragCubes is null && bodyFrameParts is not null && bodyFrameParts.Count > 0)
        {
            var fallback = new Dictionary<string, PartDragCubes>();
            foreach (var part in bodyFrameParts)
            {
                // Create a default drag cube with unit extent (1m cube) and neutral drag coefficients.
                var defaultCube = new PartDragCubes("fallback", new[] {
                    new Data.Parts.DragCube("Default", new[] {
                        new Data.Parts.DragCubeFace(0.5, 0.5, 0.5),  // +X
                        new Data.Parts.DragCubeFace(0.5, 0.5, 0.5),  // -X
                        new Data.Parts.DragCubeFace(0.5, 0.5, 0.5),  // +Y
                        new Data.Parts.DragCubeFace(0.5, 0.5, 0.5),  // -Y
                        new Data.Parts.DragCubeFace(0.5, 0.5, 0.5),  // +Z
                        new Data.Parts.DragCubeFace(0.5, 0.5, 0.5),  // -Z
                    }, new Data.Geometry.Vec3d(0, 0, 0), new Data.Geometry.Vec3d(1, 1, 1))
                });
                fallback[part.PartName] = defaultCube;
            }
            effectiveDragCubes = fallback;
        }

        var attitudeDynamicsActive = attitude is not null && bodyFrameParts is not null
            && effectiveDragCubes is not null && vesselPhysics is not null && momentOfInertia is not null;
        if (!attitudeDynamicsActive)
            PoweredPhysics.ValidateAeroPair(atmosphere, aeroProfile);
        else if (aeroProfile is not null)
            throw new ArgumentException(
                "aeroProfile must be null when attitude-dynamics parameters are supplied — the flat " +
                "AeroProfile path and the per-part VesselAeroSampler path are mutually exclusive " +
                "(see PoweredPhysics's remarks on double-counting).",
                nameof(aeroProfile));

        var firing = throttle > 0;
        var k = controlFrame ?? Quat.Identity;
        var session = this;
        if (session.Mode == FlightMode.Rails)
        {
            var needPhysics = firing;
            if (!needPhysics && atmosphere is not null && aeroProfile is not null)
            {
                var body = FindBody(bodies, session.Rails!.DominantBodyId);
                var rel = session.Rails.RelativeState(body.Mu);
                var rho = atmosphere.Value.SampleRadialDistance(rel.Position.Magnitude).Density;
                needPhysics = rho > 0;
            }

            if (needPhysics)
                session = session.EnterPhysics(bodies, inventory.TotalMassKg);
        }

        if (session.Mode == FlightMode.Rails)
        {
            var advanced = session.Advance(
                deltaTime, maxStep, bodies, bodyPositionsInertial,
                extraAcceleration: Vec3.Zero, bodyVelocitiesInertial, tryRailsHandoffWhenCoasting,
                atmosphere, aeroProfile);
            return (advanced, inventory);
        }

        var remaining = deltaTime;
        var phys = session.ActivePhysics!.Value with { Mass = inventory.TotalMassKg };
        var inv = inventory;
        var coastSteps = session.ConsecutiveCoastSteps;
        var rejectedSteps = session.RejectedSteps;
        var lastAExtra = Vec3.Zero;
        var currentAttitude = attitude ?? session.Attitude ?? default;
        var lastGimbalPitch = 0.0;
        var lastGimbalYaw = 0.0;
        var lastThrustAccelWorldFrame = Vec3.Zero;
        var lastAeroAccelWorldFrame = Vec3.Zero;
        var lastDragForceBodyFrame = Vec3.Zero;
        var lastDragTorqueBodyFrame = Vec3.Zero;
        var lastLiftForceBodyFrame = Vec3.Zero;
        var lastLiftTorqueBodyFrame = Vec3.Zero;
        var lastReactionWheelTorqueBodyFrame = Vec3.Zero;
        var lastGimbalTorqueBodyFrame = Vec3.Zero;
        var lastRcsTorqueBodyFrame = Vec3.Zero;
        var lastThrustApplicationPointBodyFrame = Vec3.Zero;
        double[]? lastRcsTranslationFiringThrusters = null;
        double[]? lastRcsTorqueFiringThrusters = null;

        // Control surfaces (plan 112 M2): the parts that deflect, found once per call. The surface state is the caller's;
        // it forgets surfaces that are gone (staged away) and, with none left, everything.
        IReadOnlyList<ControlSurface>? surfaceList = null;
        var lapS = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();

        // plan 463: a rotor's heli blades steer (their module ignores none of pitch, yaw and roll): the control law is told what they can do and gives them a command as it does the wings.
        var rotorSteerable = false;
        if (attitudeDynamicsActive && dragOcclusion?.Rotors is { } rotorSet && liftingSurfacesByPartName is not null && bodyFrameParts is not null)
        {
            for (var pi = 0; pi < bodyFrameParts.Count && !rotorSteerable; pi++)
                rotorSteerable = liftingSurfacesByPartName.TryGetValue(bodyFrameParts[pi].PartName, out var steerEntry) && rotorSet.BladeSteers(bodyFrameParts[pi].PartInstanceId, steerEntry);
        }

        if (attitudeDynamicsActive && controlSurfaces is not null)
        {
            var found = ControlSurfaces.Find(
                bodyFrameParts!, liftingSurfacesByPartName, dragOcclusion?.DisabledLiftingSurfaces);
            // plan 458: a blade on a rotor is pitched by the rotor's own setting, not steered with the control surfaces.
            if (dragOcclusion?.Rotors is { } rotorBlades && found.Count > 0)
                found = found.Where(s => !rotorBlades.IsBlade(s.PartInstanceId)).ToList();
            surfaceList = found.Count > 0 ? found : null;
            controlSurfaces.Retain(surfaceList ?? System.Array.Empty<ControlSurface>());
            // plan 470: the assist trim is the integral of the rotors' steering too; a helicopter has no wing surface, and forgetting the trim here every call (every frame) kept it at one frame's worth, so the hold drooped to a steady tilt.
            if (surfaceList is null)
                controlSurfaces.Reset(keepTrim: rotorSteerable);
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fs.surfaces-find", ref lapS);
        // Steering surfaces (not airbrakes) are what the control law may lean on instead of the wheels (plan 125).
        var hasSteeringSurfaces = false;
        if (surfaceList is not null)
            for (var si = 0; si < surfaceList.Count && !hasSteeringSurfaces; si++)
                hasSteeringSurfaces = !surfaceList[si].Entry.IsAirbrake;
        Dictionary<string, Data.Parts.DragCube>? deflectionCubes = null;
        // Plan 1682: a hosted aerodynamics mod's load, and the command its tick saw (the last one given before this call).
        var externalLoad = dragOcclusion?.ExternalAero;
        var externalCommandSeen = controlSurfaces?.LastCommand ?? Vec3.Zero;
        if (externalLoad?.SurfaceAuthority is null)
            controlSurfaces?.ResetExternalLead();

        while (remaining > 0)
        {
            var dt = remaining < maxStep ? remaining : maxStep;
            // Plan 2365 A3: the state a substep that PhysicsStepGuard refuses is put back to.
            var stepStart = (phys, inv, currentAttitude, lastAExtra);
            var body = FindBody(bodies, phys.DominantBodyId);
            if (attitudeDynamicsActive)
            {
                // What the surfaces can do in this sub-step's air, measured from the lift the physics applies. Zero
                // without air or airspeed, and then the surfaces relax to neutral (ControlSurfaces.Advance).
                ControlSurfaceAuthority? surfaceAuthority = null;
                var surfaceFade = 0.0;
                double stepDensity = 0, stepFlowSqr = 0; // plan 1682
                if (surfaceList is not null && atmosphere is { } surfaceAtmosphere
                    && PhysicsIntegrator.TryAirflowBody(
                        phys.Position, phys.Velocity, currentAttitude.Orientation, surfaceAtmosphere,
                        body.RotationPeriod, out var airflowBody, out var airflowMach, out var airflowDensity))
                {
                    // Plan 357: below ~20 Pa of dynamic pressure the surfaces have so little authority that any demand saturates them
                    // and the hold chatters (a plane at rest or creeping on the runway). The authority is left out there (the surfaces
                    // relax to neutral, the trim integral is reset) and the command fades in up to ~100 Pa.
                    stepDensity = airflowDensity;
                    stepFlowSqr = airflowBody.SqrMagnitude;
                    surfaceFade = ControlSurfaces.LowSpeedFade(0.5 * airflowDensity * airflowBody.SqrMagnitude);
                    if (surfaceFade > 0)
                        surfaceAuthority = ControlSurfaces.Measure(
                            surfaceList, bodyFrameParts!, k, airflowBody, airflowMach, airflowDensity, vesselPhysics!,
                            dragOcclusion?.CentreOfLiftOffsets, dragOcclusion?.PartLinks);
                }
                // plan 463: what the steering blades of the rotors offer, measured in the air they turn through (a hovering rotor has no airspeed, so the surfaces' airflow gate does not apply).
                var rotorAuthority = Vec3.Zero;
                var rotorFade = 0.0;
                if (rotorSteerable && atmosphere is { } rotorAtmosphere
                    && PhysicsIntegrator.TryAirflowBody(
                        phys.Position, phys.Velocity, currentAttitude.Orientation, rotorAtmosphere,
                        body.RotationPeriod, out var rotorFlow, out _, out var rotorDensity, allowStill: true))
                {
                    var spinning = false;
                    foreach (var rb in dragOcclusion!.Rotors!.Rotors)
                        spinning |= System.Math.Abs(rb.Omega) >= RotorAeroSet.StoppedOmega;
                    rotorFade = spinning ? 1.0 : ControlSurfaces.LowSpeedFade(0.5 * rotorDensity * rotorFlow.SqrMagnitude);
                    if (rotorFade > 0)
                        rotorAuthority = RotorBladeAero.SteeringAuthority(
                            dragOcclusion.Rotors.WithSteering(Vec3.Zero, k), bodyFrameParts!, rotorFlow, rotorDensity, vesselPhysics!, liftingSurfacesByPartName, dragOcclusion, currentAttitude.AngularVelocity);
                }
                var steerAuthority = (surfaceAuthority?.Authority ?? default) + rotorAuthority;
                // Plan 1682: on a hosted aerodynamics mod's load the surfaces that steer are the mod's: the law sizes its command by the mod's authority
                // (scaled from the load's dynamic pressure to this sub-step's), not by ours (about 4x the mod's for a stock plane under the aerodynamics mod).
                Vec3? externalAuthority = null;
                if (surfaceAuthority is not null && externalLoad?.SurfaceAuthority is { } modAuthority && externalLoad.DynamicPressurePa > 0)
                {
                    externalAuthority = modAuthority * (0.5 * stepDensity * stepFlowSqr / externalLoad.DynamicPressurePa);
                    // Plan 2104: the mod reports the torque its surfaces can add from where they are, and the figure swings with the deflection (a transonic plane
                    // under it read 11 kN m at neutral and 250 kN m a quarter of a second later; ours, 1.2 MN m, does not move). The law sizes its command as
                    // demand over authority, so a dip is a spike in the command and the loop rang bang-bang between the stops. The mod's figure is not used
                    // below a share of our own measure (about a quarter of it is what the mod reads at its fullest, plan 1682).
                    var ownAuthority = surfaceAuthority.Authority * ExternalAuthorityFloorShare;
                    externalAuthority = new Vec3(
                        System.Math.Max(externalAuthority.Value.X, ownAuthority.X),
                        System.Math.Max(externalAuthority.Value.Y, ownAuthority.Y),
                        System.Math.Max(externalAuthority.Value.Z, ownAuthority.Z));
                    steerAuthority = externalAuthority.Value + rotorAuthority;
                }
                var rotorCommand = Vec3.Zero;
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fs.surface-authority", ref lapS);
                var surfaceCommand = Vec3.Zero;

                var controlTorque = Vec3.Zero;
                var gimbalPitch = 0.0;
                var gimbalYaw = 0.0;
                var reactionWheelTorque_Captured = Vec3.Zero;
                var gimbalTorque_Captured = Vec3.Zero;
                var rcsTorque_Captured = Vec3.Zero;
                var rcsTranslationAccel = Vec3.Zero;
                if (controls is { } c)
                {
                    var useRealCapacity = reactionWheelTorque is not null || rcsThrusters is { Count: > 0 } || gimbalMounts is { Count: > 0 }
                        || hasSteeringSurfaces || steerAuthority.SqrMagnitude > 0;
                    var translation = ControlFrames.TranslationForceInFrame(
                        k, c, rcsThrusters, rcsEnabled, currentAttitude.Orientation);
                    lastRcsTranslationFiringThrusters = translation.FiringThrusters;
                    if (useRealCapacity)
                    {
                        // Recomputed per sub-step: the rate error shrinks as the vessel spins up, so
                        // a torque computed once for the whole frame would overshoot the commanded rate.
                        var result = ControlFrames.ControlTorqueInFrame(
                            k,
                            c,
                            currentAttitude,
                            momentOfInertia!.Value,
                            reactionWheelTorque ?? default,
                            rcsThrusters,
                            rcsEnabled,
                            controlResponseTimeSeconds,
                            stabilityAssist,
                            gimbalMounts,
                            throttle,
                            holdAttitude,
                            isGroundedAndWheeled,
                            steerAuthority,
                            controlSurfaces?.AssistTrim ?? default,
                            controlHandover,
                            dt);

                        // Plan 355: the trim follows the proportional demand while assist flies the aerodynamic surfaces.
                        if (controlSurfaces is not null)
                        {
                            if (stabilityAssist && (surfaceAuthority is not null || rotorAuthority.SqrMagnitude > 0))
                                controlSurfaces.IntegrateTrim(result.AssistIntegrand, dt, steerAuthority);
                            else
                                controlSurfaces.ResetTrim();
                        }

                        surfaceCommand = result.SurfaceCommand * surfaceFade;
                        rotorCommand = result.SurfaceCommand * rotorFade;
                        controlTorque = result.Torque;
                        // Plan 1682: the mod's load was computed in its tick with the command before this one; what the mod's surfaces would add with this
                        // step's command (through their own lag) is added here, so the command acts in the step it is given.
                        if (externalAuthority is { } leadAuthority && controlSurfaces is not null)
                            controlTorque += k.Rotate(controlSurfaces.AdvanceExternalLead(surfaceCommand, externalCommandSeen, leadAuthority,
                                externalLoad!.SurfaceTimeConstantSeconds, dt));
                        gimbalPitch = result.GimbalPitchRadians;
                        gimbalYaw = result.GimbalYawRadians;
                        lastGimbalPitch = gimbalPitch;
                        lastGimbalYaw = gimbalYaw;
                        reactionWheelTorque_Captured = result.ReactionWheelTorque;
                        gimbalTorque_Captured = result.GimbalTorque;
                        rcsTorque_Captured = result.RcsTorque;
                        lastRcsTorqueFiringThrusters = result.RcsFiringThrusters;

                        // Plan 029 coupling terms: off-CoM translation creates torque, and
                        // torque thrusters create residual translation. Both are body-frame.
                        // Include coupled torque in the captured RCS torque so the overlay
                        // shows the full picture (previously the coupled torque was invisible).
                        controlTorque = controlTorque + translation.CoupledTorque;
                        rcsTorque_Captured = rcsTorque_Captured + translation.CoupledTorque;

                        var residualWorldForce = currentAttitude.Orientation.Rotate(result.ResidualTranslationForce);

                        // Torque and translation share the same RCS parts. Sum the mass flows
                        // (plan 023c documented simplification) and scale both if the tank is short.
                        var rcsFlow = result.RcsPropellantMassFlowKgPerSec + translation.MassFlowKgPerSec;
                        var rcsName = result.RcsResourceName ?? translation.ResourceName;
                        var rcsScale = 1.0;
                        if (rcsFlow > 0 && rcsName is { } resource)
                        {
                            var (drained, scale) = DrainRcsPropellant(
                                inv, resource, rcsFlow * dt, flowMode);
                            inv = drained;
                            rcsScale = scale;
                            if (rcsScale < 1.0)
                                controlTorque *= rcsScale;
                        }

                        if (phys.Mass > 0)
                            rcsTranslationAccel = (translation.WorldForce + residualWorldForce) * (rcsScale / phys.Mass);
                    }
                    else
                    {
                        controlTorque = ControlFrames.ControlTorqueInFrame(k, c, currentAttitude, controlGain, isGroundedAndWheeled);
                        if (phys.Mass > 0)
                            rcsTranslationAccel = translation.WorldForce / phys.Mass;
                    }
                }

                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fs.control-torque", ref lapS);
                // Surfaces move toward the command at their actuator speed, then the aero below samples them at
                // that deflection: the torque they make comes out of the lift, never added here (plan 112 M2).
                var stepOcclusion = dragOcclusion;
                if (surfaceList is not null && controlSurfaces is not null)
                {
                    ControlSurfaces.Advance(
                        controlSurfaces, surfaceList, surfaceAuthority, surfaceCommand, dt,
                        brake: controls is { } brakeControls && brakeControls.Brake > 0.5);
                    if (externalAuthority is { } flownAuthority)
                        controlSurfaces.LastAuthority = flownAuthority; // plan 1682: the readout is the authority the law flew by

                    // Every deflected surface flies the cube of its deflection (plan 125). A surface at neutral keeps the
                    // ordinary label choice (the first label, which is "neutral" on all 16 stock parts), so nothing
                    // changes for a craft that is not deflecting.
                    deflectionCubes?.Clear();
                    foreach (var surface in surfaceList)
                    {
                        var deflection = controlSurfaces.DeflectionOf(surface.PartInstanceId);
                        if (System.Math.Abs(deflection) <= 1e-9
                            || effectiveDragCubes is null
                            || !Data.Parts.PartExtentKey.TryGetDragCubes(effectiveDragCubes, surface.Entry.PartName, surface.B9Key, out var surfaceCubes)
                            || Aero.DragCubeBlend.ForDeflection(surfaceCubes, deflection, surface.RangeRadians) is not { } deflected)
                            continue;
                        if (deflectionCubes is null)
                            deflectionCubes = new Dictionary<string, Data.Parts.DragCube>(StringComparer.Ordinal);
                        if (deflectionCubes.Count == 0 && dragOcclusion?.CubeOverrides is { } baseOverrides)
                            foreach (var (id, cube) in baseOverrides)
                                deflectionCubes[id] = cube;
                        deflectionCubes[surface.PartInstanceId] = deflected;
                    }
                    IReadOnlyDictionary<string, Data.Parts.DragCube>? stepCubeOverrides =
                        deflectionCubes is { Count: > 0 } ? deflectionCubes : dragOcclusion?.CubeOverrides;
                    stepOcclusion = dragOcclusion is not null
                        ? dragOcclusion with
                        {
                            ControlSurfaceDeflections = controlSurfaces.DeflectionsRadians,
                            CubeOverrides = stepCubeOverrides,
                        }
                        : new Aero.VesselDragOcclusion(
                            new Dictionary<string, double[]>(), new Dictionary<string, string>(),
                            CubeOverrides: stepCubeOverrides,
                            ControlSurfaceDeflections: controlSurfaces.DeflectionsRadians);
                }

                // plan 463: the steering blades of the rotors take the command this sub-step (the control frame says which way pitch, yaw and roll are).
                if (controlSurfaces is not null)
                {
                    controlSurfaces.RotorCommand = rotorCommand;
                    controlSurfaces.RotorAuthority = rotorAuthority;
                }
                if (rotorSteerable && stepOcclusion?.Rotors is { } stepRotors)
                    stepOcclusion = stepOcclusion with { Rotors = stepRotors.WithSteering(rotorCommand, k) };

                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fs.surfaces-advance", ref lapS);
                Aero.VesselAeroResult aeroBreakdown;
                (phys, inv, lastAExtra, currentAttitude, lastThrustAccelWorldFrame, lastAeroAccelWorldFrame, aeroBreakdown) = PoweredPhysics.StepWithAttitude(
                    phys, inv, body.Mu, dt, currentAttitude, bodyFrameParts!, effectiveDragCubes!,
                    vesselPhysics!, momentOfInertia!.Value, controlTorque, thruster, firing, atmosphere,
                    flowMode, throttle, thrustDirectionOverride, body.RotationPeriod, liftingSurfacesByPartName,
                    dragOcclusion: stepOcclusion,
                    gimbalPitchRadians: gimbalPitch, gimbalYawRadians: gimbalYaw,
                    extraWorldAcceleration: rcsTranslationAccel,
                    thrusterGroups: thrusterGroups,
                    gimbalAxes: k,
                    gimbalTorque: gimbalTorque_Captured);

                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("fs.step-with-attitude", ref lapS);
                // Capture the separated control torque components (body frame)
                lastReactionWheelTorqueBodyFrame = reactionWheelTorque_Captured;
                lastGimbalTorqueBodyFrame = gimbalTorque_Captured;
                lastRcsTorqueBodyFrame = rcsTorque_Captured;

                // Aero forces (drag/lift breakdown), plan 027 Block 1.
                //
                // These were previously left at Vec3.Zero here, with a comment saying the breakdown
                // "would be recalculated from VesselAeroSampler, but the computation is expensive"
                // and that the adapter would build it. The adapter never did, and nothing else wrote
                // them either — so drag and lift were reported as exactly zero at every speed, for
                // the whole life of the feature. The 025 overlay therefore drew no drag or lift arrow
                // ever, and its unrun in-Editor check was literally "drag growing with speed".
                //
                // Nothing is recomputed now: VesselAeroSampler already returns this breakdown, and
                // PhysicsIntegrator hands out the very sample whose NetTorque it applied. Reported
                // aero and applied aero are one number, which is the property AeroReportingTests
                // pins — a second, separately sampled figure could disagree with the force the craft
                // actually felt.
                lastDragForceBodyFrame = aeroBreakdown.DragForce;
                lastDragTorqueBodyFrame = aeroBreakdown.DragTorque;
                lastLiftForceBodyFrame = aeroBreakdown.LiftForce;
                lastLiftTorqueBodyFrame = aeroBreakdown.LiftTorque;

                // Thrust application point: the center of the gimbal mounts (or zero if none).
                // For now use the aggregate gimbal position if available.
                if (gimbalMounts is { Count: > 0 })
                {
                    var totalX = 0.0;
                    var totalY = 0.0;
                    var totalZ = 0.0;
                    foreach (var mount in gimbalMounts)
                    {
                        totalX += mount.ComRelativePosition.X;
                        totalY += mount.ComRelativePosition.Y;
                        totalZ += mount.ComRelativePosition.Z;
                    }
                    lastThrustApplicationPointBodyFrame = new Vec3(
                        totalX / gimbalMounts.Count,
                        totalY / gimbalMounts.Count,
                        totalZ / gimbalMounts.Count);
                }
            }
            else
            {
                (phys, inv, lastAExtra) = PoweredPhysics.Step(
                    phys, inv, body.Mu, dt, thruster, firing, atmosphere, aeroProfile, flowMode,
                    throttle, thrustDirectionOverride, null, body.RotationPeriod, thrusterGroups: thrusterGroups);
                // On the flat aero path, we don't have per-part breakdown, so leave forces/torques as zero.
                lastThrustAccelWorldFrame = Vec3.Zero;
                lastAeroAccelWorldFrame = Vec3.Zero;
                lastDragForceBodyFrame = Vec3.Zero;
                lastDragTorqueBodyFrame = Vec3.Zero;
                lastLiftForceBodyFrame = Vec3.Zero;
                lastLiftTorqueBodyFrame = Vec3.Zero;
                lastReactionWheelTorqueBodyFrame = Vec3.Zero;
                lastGimbalTorqueBodyFrame = Vec3.Zero;
                lastRcsTorqueBodyFrame = Vec3.Zero;
                lastThrustApplicationPointBodyFrame = Vec3.Zero;
            }

            if (PhysicsStepGuard.Rejection(stepStart.phys, phys) is { } rejection)
            {
                // Plan 2365 A3: the first refused substep of a flight says what it was (the mass and the external load's pressure), then only counts.
                if (rejectedSteps == 0)
                    Console.Error.WriteLine($"[Periapsis] physics step rejected: {rejection}; mass {stepStart.inv.TotalMassKg:G6} kg, "
                        + $"external load q {dragOcclusion?.ExternalAero?.DynamicPressurePa ?? 0:G3} Pa, the state of the substep is kept as it was");
                rejectedSteps++;
                (phys, inv, currentAttitude, lastAExtra) = stepStart;
            }

            phys = RebindSoi(phys, bodies, bodyPositionsInertial, bodyVelocitiesInertial);
            phys = phys with { Mass = inv.TotalMassKg };

            if (session.Policy.IsCoasting(lastAExtra.Magnitude))
                coastSteps++;
            else
                coastSteps = 0;

            remaining -= dt;
        }

        session = new FlightSession(
            FlightMode.Physics,
            rails: null,
            phys,
            session.Policy,
            coastSteps,
            session.Name,
            attitudeDynamicsActive ? currentAttitude : session.Attitude,
            lastGimbalPitch,
            lastGimbalYaw,
            lastThrustAccelWorldFrame,
            lastAeroAccelWorldFrame,
            lastDragForceBodyFrame,
            lastDragTorqueBodyFrame,
            lastLiftForceBodyFrame,
            lastLiftTorqueBodyFrame,
            lastReactionWheelTorqueBodyFrame,
            lastGimbalTorqueBodyFrame,
            lastRcsTorqueBodyFrame,
            lastThrustApplicationPointBodyFrame,
            lastRcsTranslationFiringThrusters,
            lastRcsTorqueFiringThrusters,
            rejectedSteps);

        if (tryRailsHandoffWhenCoasting && session.Policy.IsCoasting(lastAExtra.Magnitude))
            session = session.TryHandoffToRails(bodies, lastAExtra);

        return (session, inv);
    }

    /// <summary>
    /// Drain <paramref name="requestedMassKg"/> of RCS propellant, returning the updated inventory and
    /// the fraction of the request that was actually met — the factor the caller scales its RCS torque
    /// by, so a nearly-empty tank produces proportionally reduced authority and an empty one produces
    /// none. Mirrors <see cref="PoweredPhysics"/>'s existing mass-flow → resource-units conversion
    /// (mass ÷ tank density) rather than inventing a second one.
    /// </summary>
    /// <remarks>
    /// A vessel with no tank for <paramref name="resourceName"/> at all is not an error here (unlike
    /// the main-engine path, which throws): a craft can legitimately carry RCS thrusters and no
    /// monopropellant. It gets zero authority from RCS, silently, per 021d's plan.
    /// </remarks>
    private static (ResourceInventory Inventory, double SatisfiedFraction) DrainRcsPropellant(
        ResourceInventory inventory,
        string resourceName,
        double requestedMassKg,
        ResourceFlowMode flowMode)
    {
        if (requestedMassKg <= 0)
            return (inventory, 1.0);

        var tankIdx = inventory.IndexOf(resourceName);
        if (tankIdx < 0)
            return (inventory, 0.0);

        var density = inventory.Tanks[tankIdx].Definition.DensityKgPerUnit;
        if (density <= 0)
            return (inventory, 0.0);

        var requestedUnits = requestedMassKg / density;
        var (after, drainedUnits) = inventory.Drain(resourceName, requestedUnits, flowMode);
        if (drainedUnits <= 0)
            return (inventory, 0.0);

        return (after, System.Math.Min(1.0, drainedUnits / requestedUnits));
    }

    private static PhysicsState RebindSoi(
        PhysicsState phys,
        IReadOnlyList<BodyRecord> bodies,
        IReadOnlyDictionary<int, Vec3> bodyPositionsInertial,
        IReadOnlyDictionary<int, Vec3>? bodyVelocitiesInertial)
    {
        if (!bodyPositionsInertial.TryGetValue(phys.DominantBodyId, out var oldCentre))
            oldCentre = Vec3.Zero;
        var oldVel = GetVel(bodyVelocitiesInertial, phys.DominantBodyId);

        var inertialPos = phys.Position + oldCentre;
        var inertialVel = phys.Velocity + oldVel;

        var newId = SphereOfInfluence.SelectDominant(bodies, inertialPos, bodyPositionsInertial);
        if (newId == phys.DominantBodyId)
            return phys;

        if (!bodyPositionsInertial.TryGetValue(newId, out var newCentre))
            throw new ArgumentException($"Missing position for body {newId}.");
        var newVel = GetVel(bodyVelocitiesInertial, newId);

        return phys with
        {
            DominantBodyId = newId,
            Position = inertialPos - newCentre,
            Velocity = inertialVel - newVel,
        };
    }

    private bool AltitudeOk(BodyRecord body, Vec3 positionRelative)
    {
        if (body.EquatorialRadius is not double R)
            return true;
        var altitude = positionRelative.Magnitude - R;
        return altitude > Policy.MinAltitudeForRails;
    }

    private static BodyRecord FindBody(IReadOnlyList<BodyRecord> bodies, int id)
    {
        foreach (var b in bodies)
        {
            if (b.Id == id)
                return b;
        }

        throw new InvalidOperationException($"Unknown body id {id}.");
    }

    private static Vec3 GetVel(IReadOnlyDictionary<int, Vec3>? velocities, int id)
    {
        if (velocities is not null && velocities.TryGetValue(id, out var v))
            return v;
        return Vec3.Zero;
    }
}
