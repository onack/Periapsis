// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Aero;

/// <summary>
/// The deflection of every control surface on the flying vessel (plan 112 M2): the one mutable carrier in an otherwise
/// immutable flight session. It holds each surface's current deflection between steps, because a surface moves toward
/// its target at the actuator speed and so remembers where it got to. The session owns one and hands it to
/// <c>FlightSession.AdvancePowered</c>, which advances it every sub-step and feeds it to the aero sampler as
/// <see cref="VesselDragOcclusion.ControlSurfaceDeflections"/>.
/// </summary>
public sealed class ControlSurfaceState
{
    private readonly Dictionary<string, double> _deflections = new(StringComparer.Ordinal);

    /// <summary>Part instance id → deflection, radians, in <see cref="VesselAeroSampler.SampleLiftingSurface"/>'s sense.</summary>
    public IReadOnlyDictionary<string, double> DeflectionsRadians => _deflections;

    /// <summary>
    /// The per-axis command the control law gave the surfaces in the last sub-step: pitch (X), yaw (Y), roll (Z), each in
    /// [-1, 1], in the CONTROL frame (plan 089). Zero when no surface took part.
    /// </summary>
    public Vec3 LastCommand { get; internal set; }

    /// <summary>
    /// The full-deflection torque authority the surfaces offered the control law in the last sub-step, N·m per control
    /// axis (pitch X, yaw Y, roll Z), non-negative. Zero without airspeed.
    /// </summary>
    public Vec3 LastAuthority { get; internal set; }

    /// <summary>
    /// plan 463: the steering command (pitch X, yaw Y, roll Z, each in [-1, 1], control frame) the control law gave the blades of the vessel's rotors in the last sub-step. The session's rotor step reads it for its own
    /// sample of the blades. Zero when no blade steers.
    /// </summary>
    public Vec3 RotorCommand { get; internal set; }

    /// <summary>plan 463: the full-command torque the rotors' steering blades offered the control law in the last sub-step (N m per control axis, non-negative); zero with no steering blade.</summary>
    public Vec3 RotorAuthority { get; internal set; }

    /// <summary>
    /// Plan 355: the stability-assist trim torque, N·m per control axis (pitch X, yaw Y, roll Z), accumulated by
    /// <see cref="Periapsis.Sim.Physics.FlightControls.AssistTrimIntegralSeconds"/>. It lives here, with the deflections, because it is carried between
    /// steps by the same owner and only aerodynamic-surface axes use it. Zero when assist is off or nothing flies.
    /// </summary>
    public Vec3 AssistTrim { get; private set; }

    /// <summary>Add one step of trim integration: <paramref name="integrand"/> (N·m) over <paramref name="deltaTime"/>, bounded to the surfaces' authority on each axis.</summary>
    internal void IntegrateTrim(Vec3 integrand, double deltaTime, Vec3 limit)
    {
        var next = AssistTrim + integrand * (deltaTime / Periapsis.Sim.Physics.FlightControls.AssistTrimIntegralSeconds);
        AssistTrim = new Vec3(
            System.Math.Clamp(next.X, -limit.X, limit.X),
            System.Math.Clamp(next.Y, -limit.Y, limit.Y),
            System.Math.Clamp(next.Z, -limit.Z, limit.Z));
    }

    /// <summary>
    /// Plan 1682: two copies of a hosted aerodynamics mod's control-surface lag (per control axis, a fraction of full command): <see cref="ExternalLeadSame"/>
    /// fed with the command of the step being flown, <see cref="ExternalLeadLate"/> with the command the mod's tick saw (the step before). Their difference
    /// times the mod's authority is the torque the mod's surfaces would have added had the command reached them in the same tick.
    /// </summary>
    public Vec3 ExternalLeadSame { get; private set; }

    /// <summary>Plan 1682: see <see cref="ExternalLeadSame"/>.</summary>
    public Vec3 ExternalLeadLate { get; private set; }

    /// <summary>
    /// Plan 1682: advances both lag copies by <paramref name="deltaTime"/> (time constant <paramref name="timeConstantSeconds"/>; 0 or less follows at once) and
    /// returns the control-frame torque (N m) the same-tick command adds over what the mod computed: <paramref name="authority"/> times the difference.
    /// </summary>
    internal Vec3 AdvanceExternalLead(Vec3 command, Vec3 commandSeen, Vec3 authority, double timeConstantSeconds, double deltaTime)
    {
        var f = timeConstantSeconds > 0 ? 1.0 - System.Math.Exp(-deltaTime / timeConstantSeconds) : 1.0;
        ExternalLeadSame += (command - ExternalLeadSame) * f;
        ExternalLeadLate += (commandSeen - ExternalLeadLate) * f;
        var d = ExternalLeadSame - ExternalLeadLate;
        return new Vec3(d.X * authority.X, d.Y * authority.Y, d.Z * authority.Z);
    }

    /// <summary>Plan 1682: forget the lag copies (no hosted load this step).</summary>
    internal void ResetExternalLead()
    {
        ExternalLeadSame = Vec3.Zero;
        ExternalLeadLate = Vec3.Zero;
    }

    /// <summary>Forget the trim (assist off, controls lost, no surfaces).</summary>
    internal void ResetTrim() => AssistTrim = Vec3.Zero;

    /// <summary>
    /// The authority record (surfaces, signs, per-surface responses) given to the last <see cref="ControlSurfaces.Advance"/>;
    /// null when there was none (no airflow, or nothing has advanced yet). A readout for the harness (plan 176).
    /// </summary>
    public ControlSurfaceAuthority? LastMeasured { get; internal set; }

    /// <summary>Deflection of one surface in radians; zero for an unknown id.</summary>
    public double DeflectionOf(string partInstanceId) =>
        _deflections.TryGetValue(partInstanceId, out var d) ? d : 0.0;

    private readonly Dictionary<string, double> _blends = new(StringComparer.Ordinal);

    /// <summary>
    /// Part instance id → signed drag-cube blend fraction <c>deflection / range</c> in [-1, 1] (plan 125): positive is the
    /// fraction toward <c>fullDeflectionPos</c>, negative toward <c>fullDeflectionNeg</c>. A readout; the cube itself is
    /// built from the deflection in <see cref="DragCubeBlend.ForDeflection"/>.
    /// </summary>
    public IReadOnlyDictionary<string, double> CubeBlendFractions => _blends;

    internal void Set(string partInstanceId, double radians, double rangeRadians)
    {
        _deflections[partInstanceId] = radians;
        _blends[partInstanceId] = rangeRadians > 0 ? System.Math.Clamp(radians / rangeRadians, -1.0, 1.0) : 0.0;
    }

    /// <summary>Forget every surface not in <paramref name="surfaces"/> (staged away, or a different vessel).</summary>
    internal void Retain(IReadOnlyList<ControlSurface> surfaces)
    {
        if (_deflections.Count == 0)
            return;
        List<string>? stale = null;
        foreach (var id in _deflections.Keys)
        {
            var found = false;
            for (var i = 0; i < surfaces.Count && !found; i++)
                found = string.Equals(surfaces[i].PartInstanceId, id, StringComparison.Ordinal);
            if (!found)
                (stale ??= new List<string>()).Add(id);
        }
        if (stale is not null)
            foreach (var id in stale)
            {
                _deflections.Remove(id);
                _blends.Remove(id);
            }
    }

    /// <summary>Back to neutral, nothing remembered (with <paramref name="keepTrim"/> the assist trim stays: plan 470, a vessel with steering rotor blades and no wing surface integrates it).</summary>
    public void Reset(bool keepTrim = false)
    {
        _deflections.Clear();
        _blends.Clear();
        LastCommand = Vec3.Zero;
        LastAuthority = Vec3.Zero;
        LastMeasured = null;
        if (!keepTrim)
            AssistTrim = Vec3.Zero;
    }
}

/// <summary>A part that can deflect: a lifting-surface entry with a control range (a control surface or, plan 125, an airbrake).</summary>
/// <param name="PartIndex">Index into the vessel's part list.</param>
/// <param name="PartInstanceId">The part's instance id (the key of <see cref="ControlSurfaceState"/>).</param>
/// <param name="Entry">The lifting-surface entry (area, curve set, normal axis, control fraction).</param>
/// <param name="RangeRadians">Maximum deflection either way, radians (<c>ctrlSurfaceRange</c>).</param>
/// <param name="SpeedRadiansPerSecond">Actuator speed, radians per second (<c>actuatorSpeed</c> is degrees per second [H]).</param>
/// <param name="B9Key">Plan 2194: the part's B9 key (carries its size when a DLL module rescaled it), which picks the drag cubes it deflects at that size.</param>
public readonly record struct ControlSurface(
    int PartIndex,
    string PartInstanceId,
    LiftingSurfaceEntry Entry,
    double RangeRadians,
    double SpeedRadiansPerSecond,
    string? B9Key = null);

/// <summary>
/// What the control surfaces can do right now (plan 112 M2): which control axes each takes part in and with which sign,
/// and the total full-deflection torque they offer on each axis. Measured from the lift the physics itself applies, not
/// derived from geometry.
/// </summary>
/// <param name="Surfaces">The surfaces, in part-list order.</param>
/// <param name="Signs">
/// Per surface, per CONTROL axis (pitch X, yaw Y, roll Z): +1 or −1 when the surface takes part in that axis (its
/// full positive deflection makes torque of that sign about it), 0 when it does not.
/// </param>
/// <param name="Responses">
/// Per surface, the torque change of a full positive deflection about the centre of mass, N·m, in the CONTROL frame.
/// </param>
/// <param name="Authority">Sum over surfaces of |response| on each axis the surface takes part in, N·m.</param>
public sealed record ControlSurfaceAuthority(
    IReadOnlyList<ControlSurface> Surfaces,
    IReadOnlyList<Vec3> Signs,
    IReadOnlyList<Vec3> Responses,
    Vec3 Authority);

/// <summary>
/// Control-surface deflection (plan 112 M2): which way each surface moves for pitch, yaw and roll, how much torque that
/// buys, and how a command becomes a deflection.
/// </summary>
/// <remarks>
/// <para>
/// <b>Signs come from measured torque response, not geometry.</b> A surface's response is the torque change about the
/// centre of mass of a full positive deflection (half of <see cref="VesselAeroSampler.SampleLiftingSurface"/> at +range
/// minus the same at -range, so the even deflection drag cancels; plan 176) at the current flight condition, expressed in the control frame. It takes part in an axis when
/// that axis holds at least <see cref="ParticipationShare"/> of the response's L1 norm (the three axes' absolute values
/// summed), with the sign of the response. An elevon on a wing therefore takes part in pitch and roll; a rudder in yaw
/// only; a canard in pitch.
/// </para>
/// <para>
/// <b>Physics stays physical.</b> Nothing here adds a torque. The deflection only changes what the aero sampler computes
/// (<see cref="VesselDragOcclusion.ControlSurfaceDeflections"/>); the torque comes out of the lift forces. The control
/// law is told the authority only so it can ask for a deflection instead of asking the wheels for the same torque
/// (plan 024's rule for the gimbal: no double counting).
/// </para>
/// <para>
/// The response is the odd part of the torque in the deflection and changes with the flight condition: it scales with dynamic pressure, and
/// beyond the stall angle of attack the lift curve falls, so a surface's sign on an axis can flip there. That is what a
/// stalled surface does; it is left as it falls out of the sampler.
/// </para>
/// </remarks>
public static class ControlSurfaces
{
    /// <summary>An axis takes part when it holds at least this share of a surface's response (L1 norm).</summary>
    public const double ParticipationShare = 0.10;

    /// <summary>
    /// Actuator speed assumed when a module gives none, degrees per second [H]. Every stock control surface carries
    /// <c>actuatorSpeed</c> (25–40); the unit is not established.
    /// </summary>
    public const double DefaultActuatorSpeedDegreesPerSecond = 30.0;

    private const double Epsilon = 1e-9;

    /// <summary>Plan 357 [H]: dynamic pressure (Pa) below which the surfaces get no command, and above which they get all of it (20 Pa is ~6 m/s at sea level).</summary>
    public const double FadeStartPascals = 20.0, FadeFullPascals = 100.0;

    /// <summary>Share of the surface command kept at this dynamic pressure: 0 up to <see cref="FadeStartPascals"/>, 1 from <see cref="FadeFullPascals"/>, linear between.</summary>
    public static double LowSpeedFade(double dynamicPressurePascals) =>
        System.Math.Clamp((dynamicPressurePascals - FadeStartPascals) / (FadeFullPascals - FadeStartPascals), 0.0, 1.0);

    /// <summary>
    /// The surfaces among <paramref name="parts"/>: parts with a lifting-surface entry that has a positive control range,
    /// skipping those whose lifting surface is disabled.
    /// </summary>
    public static IReadOnlyList<ControlSurface> Find(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName,
        IReadOnlyCollection<string>? disabledLiftingSurfaces = null)
    {
        Guard.ThrowIfNull(parts);
        if (liftingSurfacesByPartName is null)
            return System.Array.Empty<ControlSurface>();

        List<ControlSurface>? found = null;
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (!liftingSurfacesByPartName.TryGetValue(part.PartName, out var entry)
                || entry.ControlRangeDegrees is not { } range || range <= 0
                || disabledLiftingSurfaces?.Contains(part.PartInstanceId) == true)
                continue;
            var speedDegrees = entry.ActuatorSpeedDegreesPerSecond is { } s && s > 0
                ? s
                : DefaultActuatorSpeedDegreesPerSecond;
            (found ??= new List<ControlSurface>()).Add(new ControlSurface(
                i, part.PartInstanceId, entry, range * System.Math.PI / 180.0, speedDegrees * System.Math.PI / 180.0, part.B9Key));
        }
        return found ?? (IReadOnlyList<ControlSurface>)System.Array.Empty<ControlSurface>();
    }

    /// <summary>
    /// The torque change about the centre of mass (vessel frame, N·m) of a full positive deflection of
    /// <paramref name="surface"/> at the given flow: half of the torque at +range minus the torque at -range. Zero when
    /// the part has no curve set or the air does not move.
    /// <para>
    /// Antisymmetric on purpose (plan 176). The deflection drag (the cube blend and the induced-drag change) is even in the
    /// deflection: it adds drag whichever way the surface moves. Measured against neutral it acts at the surface's height
    /// and arm and could decide a surface's axes (a fin above the centre of mass joined pitch through it). The odd part,
    /// the lift change, is what steers; the even part cancels in the difference.
    /// </para>
    /// </summary>
    /// <param name="parts">CoM-relative vessel-frame parts, as <see cref="VesselAeroSampler.Sample"/> takes them.</param>
    /// <param name="velocityVessel">Velocity relative to the air, in the same frame as the parts.</param>
    public static Vec3 FullDeflectionResponse(
        ControlSurface surface,
        IReadOnlyList<CraftAssemblyPart> parts,
        Vec3 velocityVessel,
        double mach,
        double density,
        PhysicsConfig physics,
        IReadOnlyDictionary<string, Vec3>? centresOfLift = null,
        IReadOnlyDictionary<string, LinkMotion>? partLinks = null)
    {
        Guard.ThrowIfNull(parts);
        Guard.ThrowIfNull(physics);
        var speed = velocityVessel.Magnitude;
        if (speed <= 0 || density <= 0
            || physics.ResolveSurfaceCurveSet(surface.Entry) is not { } curveSet)
            return Vec3.Zero;

        var part = parts[surface.PartIndex];
        Vec3? col = centresOfLift is not null && centresOfLift.TryGetValue(surface.PartInstanceId, out var o) ? o : null;
        // plan 682: a surface on a moving hinge or piston is measured in the air its link moves it through, as the physics applies it.
        LinkMotion? link = partLinks is not null && partLinks.TryGetValue(surface.PartInstanceId, out var moving) ? moving with { MachPerSpeed = mach / speed } : null;
        var plus = VesselAeroSampler.SampleLiftingSurface(
            part, surface.Entry, curveSet, Quat.Identity, velocityVessel, speed, mach, density, physics, surface.RangeRadians, col, default, link);
        var minus = VesselAeroSampler.SampleLiftingSurface(
            part, surface.Entry, curveSet, Quat.Identity, velocityVessel, speed, mach, density, physics, -surface.RangeRadians, col, default, link);
        return 0.5 * (plus.Torque - minus.Torque);
    }

    /// <summary>
    /// Measure what <paramref name="surfaces"/> can do at this flow: each one's response, its axes and signs, and the total
    /// authority per control axis.
    /// </summary>
    /// <param name="parts">CoM-relative vessel-frame parts (the aero sampler's input).</param>
    /// <param name="controlFrame">
    /// The body-frame rotation <c>K</c> of the vessel's control part (plan 089); pitch, yaw and roll are about its X, Y, Z.
    /// </param>
    /// <param name="velocityVessel">Velocity relative to the air in the vessel (body) frame.</param>
    public static ControlSurfaceAuthority Measure(
        IReadOnlyList<ControlSurface> surfaces,
        IReadOnlyList<CraftAssemblyPart> parts,
        Quat controlFrame,
        Vec3 velocityVessel,
        double mach,
        double density,
        PhysicsConfig physics,
        IReadOnlyDictionary<string, Vec3>? centresOfLift = null,
        IReadOnlyDictionary<string, LinkMotion>? partLinks = null)
    {
        Guard.ThrowIfNull(surfaces);
        var kInv = controlFrame.Inverse;
        var signs = new Vec3[surfaces.Count];
        var responses = new Vec3[surfaces.Count];
        double authX = 0, authY = 0, authZ = 0;

        for (var i = 0; i < surfaces.Count; i++)
        {
            // An airbrake takes no part in steering (plan 125): zero response, no signs.
            if (surfaces[i].Entry.IsAirbrake)
                continue;

            // Body-frame torque, then into the control frame: the law's pitch is about the control frame's X.
            var response = kInv.Rotate(FullDeflectionResponse(surfaces[i], parts, velocityVessel, mach, density, physics, centresOfLift, partLinks));
            responses[i] = response;

            var ax = System.Math.Abs(response.X);
            var ay = System.Math.Abs(response.Y);
            var az = System.Math.Abs(response.Z);
            var total = ax + ay + az;
            if (total <= Epsilon)
                continue;

            double sx = 0, sy = 0, sz = 0;
            if (ax / total >= ParticipationShare) { sx = System.Math.Sign(response.X); authX += ax; }
            if (ay / total >= ParticipationShare) { sy = System.Math.Sign(response.Y); authY += ay; }
            if (az / total >= ParticipationShare) { sz = System.Math.Sign(response.Z); authZ += az; }
            signs[i] = new Vec3(sx, sy, sz);
        }

        return new ControlSurfaceAuthority(surfaces, signs, responses, new Vec3(authX, authY, authZ));
    }

    /// <summary>
    /// Move every surface toward its target for <paramref name="deltaTime"/> seconds. A surface's target is
    /// <c>range × clamp(Σ command_axis × sign_axis)</c>; a surface that takes part in no axis (or all of them when
    /// <paramref name="authority"/> is null, i.e. no airflow to measure) targets neutral. The deflection moves toward the
    /// target at most <c>actuatorSpeed × dt</c>.
    /// </summary>
    /// <param name="command">Per control axis (pitch X, yaw Y, roll Z), each in [-1, 1].</param>
    /// <param name="brake">
    /// The brake input (plan 125). An airbrake ignores the steering command and targets +range while this is on, neutral
    /// otherwise, whether or not there is airflow to measure; no other surface reads it.
    /// </param>
    public static void Advance(
        ControlSurfaceState state,
        IReadOnlyList<ControlSurface> surfaces,
        ControlSurfaceAuthority? authority,
        Vec3 command,
        double deltaTime,
        bool brake = false)
    {
        Guard.ThrowIfNull(state);
        Guard.ThrowIfNull(surfaces);
        for (var i = 0; i < surfaces.Count; i++)
        {
            var surface = surfaces[i];
            var target = 0.0;
            if (surface.Entry.IsAirbrake)
                target = brake ? surface.RangeRadians : 0.0;
            else if (authority is not null && i < authority.Signs.Count)
            {
                var sign = authority.Signs[i];
                var raw = command.X * sign.X + command.Y * sign.Y + command.Z * sign.Z;
                target = surface.RangeRadians * System.Math.Clamp(raw, -1.0, 1.0);
            }

            var current = state.DeflectionOf(surface.PartInstanceId);
            double next;
            if (surface.Entry.IsAirbrake)
            {
                // A brake panel sweeps its range at the actuator speed (plan 125).
                var step = surface.SpeedRadiansPerSecond * deltaTime;
                next = current + System.Math.Clamp(target - current, -step, step);
            }
            else
            {
                // Plan 355 [H]: a steering surface follows its command as a first-order lag whose rate is the module's
                // actuatorSpeed read as a 1/s constant, closing the fraction 1 - exp(-speed * dt) of the gap each step (a
                // lerp), not a slew of speed degrees per second. At 40 deg/s a full 25 degree stroke took 0.6 s and the
                // SAS braked a pitch-up 1 s late: 10.6 degrees past the release attitude, against 1.4 with the lag
                // (stock actuatorSpeed 25-40 gives time constants of 25-40 ms).
                var perSecond = surface.SpeedRadiansPerSecond * 180.0 / System.Math.PI;
                next = current + (target - current) * (1.0 - System.Math.Exp(-perSecond * deltaTime));
            }
            state.Set(surface.PartInstanceId, next, surface.RangeRadians);
        }
        state.LastCommand = command;
        state.LastAuthority = authority?.Authority ?? Vec3.Zero;
        state.LastMeasured = authority;
    }
}
