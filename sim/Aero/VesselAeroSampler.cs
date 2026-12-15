// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Aero;

/// <summary>
/// Net aerodynamic force and torque about a vessel's centre of mass, in newtons / N·m.
/// Includes separate reporting of drag and lift components.
/// </summary>
public readonly record struct VesselAeroResult(
    Vec3 NetForce,
    Vec3 NetTorque,
    Vec3 DragForce = default,
    Vec3 DragTorque = default,
    Vec3 LiftForce = default,
    Vec3 LiftTorque = default)
{
    /// <summary>The zero result — no parts contributed (e.g. zero airspeed or vacuum).</summary>
    public static VesselAeroResult Zero => new(Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero);
}

/// <summary>
/// Aggregates every part's <see cref="DragCubeSampler"/> contribution (docs/plans/019) into one
/// net vessel-level force and torque about the centre of mass (docs/plans/020 Block 3).
/// </summary>
/// <remarks>
/// <para>
/// <b>The part-name↔drag-cube-url join (the plan's flagged risk).</b>
/// <see cref="DragCubeSet"/>/<see cref="PartDragCubes"/> (<c>data/Parts/DragCubeSet.cs</c>) key parts by
/// the full catalogue <c>url</c> as written in <c>PartDatabase.cfg</c>, e.g.
/// <c>Squad/Parts/Command/mk1pod_v2/mk1Pod_v2/mk1pod_v2</c>. <see cref="CraftAssemblyPart.PartName"/>
/// (via <c>CraftDocument.GetPartName()</c>) is the short, instance-id-stripped, dot-normalized name from
/// the <c>.craft</c> file, e.g. <c>mk1pod_v2</c>. Nothing in the codebase already joins these two id
/// spaces — <c>019</c> never needed to, since <see cref="DragCubeSampler"/> takes an already-resolved
/// <see cref="DragCube"/> from its caller.
/// </para>
/// <para>
/// <b>The join this type adopts, confirmed against the reference install, not invented:</b> a
/// <c>PART</c> node's <c>url</c> value is a slash-separated path whose <i>last segment</i> is exactly
/// that part's own <c>name</c> key (the same id <see cref="PartCatalogue"/> and
/// <c>CraftDocument.GetPartName()</c> both key on). Checked directly against the reference install's
/// <c>PartDatabase.cfg</c> and the matching part <c>.cfg</c> files:
/// </para>
/// <list type="bullet">
///   <item><description><c>.../Command/mk1pod_v2/mk1Pod_v2/mk1pod_v2</c> → last segment
///   <c>mk1pod_v2</c>; <c>mk1Pod_v2.cfg</c> has <c>name = mk1pod_v2</c>.</description></item>
///   <item><description><c>.../10CSolarPanels/SP-10C/solarPanelSP10C</c> (the plan's own worked
///   example, including the file's brace-malformation recovery) → last segment
///   <c>solarPanelSP10C</c>; <c>SP-10C.cfg</c> has <c>name = solarPanelSP10C</c>.</description></item>
///   <item><description><c>.../aerodynamicNoseCone/aerodynamicNoseCone/noseCone</c> → last segment
///   <c>noseCone</c>; <c>aerodynamicNoseCone.cfg</c> has <c>name = noseCone</c> (the directory name and
///   the part's own <c>name</c> key are independent; only the url's <i>last</i> segment is the join
///   key).</description></item>
/// </list>
/// <para>
/// <see cref="ResolveByPartName"/> builds the join once (last <c>url</c> segment, dots normalized to
/// underscores the same way <see cref="PartCatalogue"/> and <c>GetPartName()</c> already do, so casing/
/// separator conventions agree on both sides) into a dictionary keyed exactly like
/// <see cref="CraftAssemblyPart.PartName"/>, so <see cref="Sample"/> itself is a plain dictionary lookup
/// per part rather than re-deriving the join every physics step. <c>VesselAeroSamplerTests</c> (in
/// <c>Periapsis.Sim.Tests</c>) asserts a nonzero matched/total count against the real
/// <c>PartDatabase.cfg</c>, per the project's denominator-reporting discipline.
/// </para>
/// <para>
/// <b>Frame convention.</b> This function is deliberately frame-agnostic: it requires only that
/// <paramref name="orientation"/> (the caller's <c>AttitudeState.Orientation"/>-equivalent),
/// <paramref name="velocityRelativeToAtmosphere"/>, and every <c>comRelativeParts</c> entry's
/// <c>LocalPose</c> already share <i>one</i> common reference frame (whichever frame the caller treats
/// as "vessel frame" — assembly frame or vessel-body frame; <c>CraftAssembly.RebaseToCentreOfMass</c>'s
/// own output is assembly frame and this type does not additionally apply
/// <c>CraftAssembly.AssemblyToBodyPose</c>). Composition order mirrors the codebase's established
/// convention for "compose a child-frame rotation onto a parent orientation"
/// (<c>FlightControls.Integrate</c>: <c>controls.Attitude * dq</c>, and <c>AttitudeState.Integrate</c>'s
/// own doc comment, which explicitly follows the same pattern): for a part whose own
/// <c>LocalPose.Rotation</c> maps a part-local vector into the frame each part pose is expressed in,
/// <c>orientation * part.LocalPose.Rotation</c> maps a part-local vector all the way into that same
/// "vessel frame" (apply the part's own rotation first, then the vessel's). This composed quaternion's
/// <see cref="Quat.Inverse"/> is therefore what maps the vessel-frame velocity into the part's own frame,
/// and the composed quaternion itself (not its inverse) is what maps the drag cube's returned
/// force/torque back out to vessel frame. Reconciling which concrete frame (assembly vs. body) the
/// vessel's true <c>AttitudeState.Orientation</c> is expressed in against this frame-agnostic contract is
/// Block 4's job (wiring into the integrator), not this block's — see the type's remarks in
/// <c>docs/plans/020-vessel-attitude-dynamics-task.md</c> Block 3 for why this pure aggregator is kept
/// testable in isolation from that decision.
/// </para>
/// <para>
/// <b>Lifting surfaces.</b> Parts carrying a <c>ModuleLiftingSurface</c>-equivalent module produce
/// lift and induced-drag via <see cref="LiftingSurfaceSampler"/>. The module data (area from
/// <c>deflectionLiftCoeff</c>, curve-set name) is parsed into <see cref="LiftingSurfaceData" /> once
/// at load time; callers thread the join through <see cref="Sample"/> alongside drag cubes. A part
/// with no entry in either the drag-cube or the lifting-surface join contributes nothing.
/// </para>
/// </remarks>
public static class VesselAeroSampler
{
    /// <summary>
    /// The drag-cube variant label used for every part, per the task doc's v1 simplification: real
    /// module state (deployed/retracted, control-surface deflection, …) would select a different label,
    /// but that mapping is <c>019</c>'s own open question, not this block's to solve.
    /// </summary>
    public const string DefaultDragCubeLabel = "Default";

    /// <summary>
    /// Switch for body lift (plan 120). Wings, control surfaces and drag are unaffected by it.
    /// <para><b>Off</b> (plan 120 outcome). Live, the stock plane could not hold a 15° climb with body lift on: at × 18
    /// it oscillated, and at × 0.648 it pitched up past its 92 kN·m elevator authority at Mach 0.77 and departed. The
    /// body-to-wing ratio cannot be set while the wing lift scale itself is open (known-bugs "Lifting-surface lift
    /// scale", plan 049). Turn this on when that is settled.</para>
    /// </summary>
    public static readonly bool BodyLiftEnabled = true;

    /// <summary>
    /// Plan 154: surfaces with <c>useInternalDragModel</c> skip their drag cube. A switch so the harness can A/B the
    /// rule in flight; true in play.
    /// </summary>
    public static bool InternalDragModelEnabled { get; set; } = true;

    /// <summary>
    /// Plan 239 <c>[H]</c>: body lift per side surface is <c>q  x  A  x  (K1 x sin a + (K2 x sqrt(L/D) + K3) x sin^2 a)  x  liftMach(M)/liftMach(M0)</c>,
    /// times <c>(1 - sin^4 a)</c> (<c>[H]</c> taper to zero when the flow meets a side face head on; under 0.5 % at 15 deg, never measured beyond it), times <c>bodyLiftMultiplier  x  liftMultiplier</c> (the constants are the fitted ones over the corpus value 0.648, so a changed multiplier still scales them). <c>A</c> is the
    /// mean face-pair area of the side axis, <c>L/D</c> the cube's stack-axis extent over the mean of its two side extents. Fitted by
    /// weighted least squares (weights 1/(lift x 15-deg lift), so low angles count too) to <c>OBS-2026-10-14-body-lift-aoa.csv</c> (five parts, AoA 3-15 deg, 100 m/s, 500 m); the fit is a
    /// linear term plus a cross-flow term that grows with slenderness (the booster's lift is 21x from 3 to 15 deg, the pod's 12.6x).
    /// Replaces plan 174's single <c>BodyLiftFitScale</c> 2.47 on an area-only curve, which fitted tanks at 7 deg only (nose cone -18 %,
    /// booster -11 %, and 2x too high at 3 deg). No Physics.cfg term was found, so these are fit constants.
    /// </summary>
    public const double BodyLiftK1 = 0.15089 / 0.648;

    /// <summary>Cross-flow constant of the plan 239 body-lift model (see <see cref="BodyLiftK1"/>).</summary>
    public const double BodyLiftK2 = 1.37622 / 0.648;

    /// <summary>Slenderness-independent cross-flow constant of the plan 239 body-lift model (see <see cref="BodyLiftK1"/>).</summary>
    public const double BodyLiftK3 = 0.37694 / 0.648;

    /// <summary>Mach number of the observation the plan 239 constants were fitted at (100 m/s, 500 m).</summary>
    public const double BodyLiftReferenceMach = 0.284;

    /// <summary>The <c>Physics.cfg</c> <c>LIFTING_SURFACE</c> curve set body lift reads.</summary>
    public const string BodyLiftCurveSetName = "BodyLift";

    /// <summary>
    /// Body lift of one part (plan 120 <c>[H]</c>): three flat surfaces, one per cube axis, each with that axis's mean
    /// face-pair area (after the same per-face occlusion the drag uses) and the axis as its normal. Each lifts as a
    /// wing does (<see cref="LiftingSurfaceSampler"/> with the <c>BodyLift</c> curve set) times
    /// <c>bodyLiftMultiplier</c> × <c>liftMultiplier</c> (18 × 0.036 = 0.648 in the corpus), perpendicular to the flow
    /// in the plane of flow and normal, acting at the cube centre. The curve's drag is zero, so there is no induced
    /// drag.
    /// <para>The scale is <c>[H]</c>. The plain × 18 made a body surface lift ~5.9× a wing per m², and live the stock
    /// plane could not hold a 15° climb (pitch swung 14–90°, airspeed 30–79 m/s). Plan 112 held it at 16.9–17.7°.
    /// Reading <c>bodyLiftMultiplier</c> as a factor on the global <c>liftMultiplier</c> ("lift from non-lifting
    /// parts", next to "lift from lifting/control surfaces") gives ~0.21× a wing per m².</para>
    /// </summary>
    /// <returns>Force (N) and torque (N·m) about the centre of mass, in the vessel frame.</returns>
    public static (Vec3 Force, Vec3 Torque) SampleBodyLift(
        CraftAssemblyPart part,
        DragCube cube,
        IReadOnlyList<double>? faceAreaReductions,
        LiftingSurfaceCurveSet curveSet,
        Quat orientation,
        Vec3 velocityRelativeToAtmosphere,
        double speed,
        double mach,
        double density,
        PhysicsConfig physics,
        Vec3 angularVelocityBody = default,
        LinkMotion? link = null)
    {
        if (speed <= 0 || density <= 0)
            return (Vec3.Zero, Vec3.Zero);

        var partToVessel = orientation * part.LocalPose.Rotation;

        // Plan 355: the flow at the cube centre includes the part's own turning speed (omega x r).
        var centre = part.Flipped(new Vec3(cube.Centre.X, cube.Centre.Y, cube.Centre.Z)); // plan 653: a flipped part's own numbers are read in its flipped frame
        var lever =part.LocalPose.Position + partToVessel.Rotate(Craft.CraftAssembly.AssemblyToBodyPosition(centre));
        var localFlow = LocalFlow(velocityRelativeToAtmosphere, angularVelocityBody, lever);
        // plan 682: and the air its own hinge or piston link moves it through (nothing without a link: bit for bit what it was).
        if (link is { } moving)
            localFlow += moving.VelocityAt(lever);
        var localSpeed = localFlow.Magnitude;
        if (localSpeed <= 0)
            return (Vec3.Zero, Vec3.Zero);
        mach = mach * localSpeed / speed;
        velocityRelativeToAtmosphere = localFlow;
        speed = localSpeed;
        var vHat = velocityRelativeToAtmosphere.Normalized;
        var force = Vec3.Zero;

        var ex = cube.Extent;
        var sideExtent = System.Math.Sqrt(System.Math.Max(ex.X * ex.Z, 1e-9));
        var slender = System.Math.Sqrt(System.Math.Max(ex.Y, 1e-9) / sideExtent);
        var q = 0.5 * density * speed * speed;
        var machFactor = LiftingSurfaceSampler.LiftMachFactor(curveSet, mach)
                         / System.Math.Max(LiftingSurfaceSampler.LiftMachFactor(curveSet, BodyLiftReferenceMach), 1e-9);
        var scale = physics.BodyLiftMultiplier * physics.LiftMultiplier;

        // Axis 1 is the stack axis: its faces are the part's ends, which produce no body lift in this model (plan 239).
        for (var axis = 0; axis < 3; axis += 2)
        {
            var area = 0.5 * (FaceArea(cube, faceAreaReductions, 2 * axis) + FaceArea(cube, faceAreaReductions, 2 * axis + 1));
            if (area <= 0)
                continue;

            var normal = partToVessel.Rotate(Craft.CraftAssembly.AssemblyToBodyPosition(axis == 0 ? Vec3.UnitX : Vec3.UnitZ));
            var sinAlpha = Vec3.Dot(vHat, normal);
            var absSin = System.Math.Abs(sinAlpha);
            if (absSin < 1e-9)
                continue;

            // Same sign convention as SampleLiftingSurface: lift opposes the flow's component along the normal.
            var magnitude = q * area * (BodyLiftK1 * absSin + (BodyLiftK2 * slender + BodyLiftK3) * absSin * absSin) * (1 - System.Math.Pow(absSin, 4)) * machFactor * scale;
            force += LiftingSurfaceSampler.LiftDirection(velocityRelativeToAtmosphere, normal)
                     * (sinAlpha > 0 ? -magnitude : magnitude);
        }

        return (force, Vec3.Cross(lever, force));

        static double FaceArea(DragCube c, IReadOnlyList<double>? reductions, int i)
        {
            var a = c.Faces[i].Area;
            if (reductions is not null && i < reductions.Count)
                a -= reductions[i];
            return a > 0 ? a : 0;
        }
    }

    /// <summary>
    /// Build the part-name-keyed join described in this type's remarks: every
    /// <see cref="PartDragCubes"/> in <paramref name="dragCubes"/>, keyed by the last <c>/</c>-separated
    /// segment of its <see cref="PartDragCubes.Url"/> (dots normalized to underscores, matching
    /// <see cref="PartCatalogue"/> and <c>CraftDocument.GetPartName()</c>'s own convention) instead of
    /// the full url. First occurrence wins on a duplicate derived key, the same policy
    /// <see cref="DragCubeSet.ByUrl"/> itself uses for duplicate urls.
    /// </summary>
    /// <remarks>
    /// Call this once per loaded <see cref="DragCubeSet"/> (e.g. at craft load) and reuse the result
    /// across physics steps — <see cref="Sample"/> takes the resolved dictionary directly rather than
    /// rebuilding this join every step, since the plan flags per-part aero evaluation as a real per-step
    /// cost already.
    /// </remarks>
    public static IReadOnlyDictionary<string, PartDragCubes> ResolveByPartName(DragCubeSet dragCubes)
    {
        Guard.ThrowIfNull(dragCubes);

        var byPartName = new Dictionary<string, PartDragCubes>(StringComparer.Ordinal);
        foreach (var part in dragCubes.Parts)
        {
            var key = UrlToPartName(part.Url);
            if (key.Length == 0)
                continue;
            byPartName.TryAdd(key, part);
        }

        return byPartName;
    }

    /// <summary>
    /// The join key this type derives from a <see cref="PartDragCubes.Url"/>: the last <c>/</c>-separated
    /// path segment, dots normalized to underscores. Exposed so tests and callers can measure the join
    /// independently of a full <see cref="Sample"/> call.
    /// </summary>
    public static string UrlToPartName(string url)
    {
        Guard.ThrowIfNull(url);
        var slash = url.LastIndexOf('/');
        var last = slash >= 0 ? url[(slash + 1)..] : url;
        return last.Replace('.', '_');
    }

    /// <summary>
    /// Sum every part's drag-cube force/torque into one net vessel-frame force and torque about the
    /// centre of mass. See the type's remarks for the frame convention and the part-name join.
    /// </summary>
    /// <param name="orientation">
    /// The vessel's current orientation, in whatever single frame <paramref name="comRelativeParts"/>'s
    /// poses and <paramref name="velocityRelativeToAtmosphere"/> also share (see remarks).
    /// </param>
    /// <param name="velocityRelativeToAtmosphere">
    /// The vessel's velocity relative to the local atmosphere, in the same frame as
    /// <paramref name="orientation"/>. Magnitude is used as the drag cube evaluator's <c>speed</c>;
    /// direction is rotated into each part's own frame.
    /// </param>
    /// <param name="mach">Mach number, shared by every part (uniform local atmosphere/airspeed).</param>
    /// <param name="density">Air density, kg/m³, shared by every part.</param>
    /// <param name="comRelativeParts">
    /// CoM-relative part poses — the output of <see cref="CraftAssembly.RebaseToCentreOfMass"/>, not the
    /// raw craft-frame list. A part's <see cref="CraftAssemblyPart.LocalPose"/>'s position is used
    /// directly as the CoM-relative lever arm (no further rebase needed).
    /// </param>
    /// <param name="dragCubesByPartName">
    /// The join built by <see cref="ResolveByPartName"/>, keyed like
    /// <see cref="CraftAssemblyPart.PartName"/>. A part with no entry, or whose entry has no
    /// <paramref name="dragCubeLabel"/> variant, contributes nothing — not an error.
    /// </param>
    /// <param name="physics">Global drag scalars/curves (docs/plans/019).</param>
    /// <param name="dragCubeLabel">
    /// The drag-cube variant label to evaluate for every part; defaults to
    /// <see cref="DefaultDragCubeLabel"/> per the v1 simplification.
    /// </param>
    /// <param name="liftingSurfacesByPartName">
    /// Lifting-surface data keyed by part name (built by <c>LiftingSurfaceData.Build</c>).
    /// A part with no entry contributes nothing — not an error. When null, the lifting-surface
    /// path is skipped entirely (identical behaviour to the pre-021b path).
    /// </param>
    /// <param name="dragOcclusion">
    /// Per-part face area reductions and chosen cube labels from <see cref="DragOcclusion.Compute"/>
    /// (plan 048), keyed by part instance id. A part's chosen label overrides
    /// <paramref name="dragCubeLabel"/>. When null or when a part has no entry, no occlusion is
    /// applied and the label falls back through <see cref="DragCubeLabelChoice"/>.
    /// </param>
    /// <summary>
    /// Per-part flow exposure for heating (plan 070 §C): for each part with a drag cube, the windward
    /// face area (each face's area after occlusion, weighted by the cosine of its normal with the flow,
    /// windward faces only) and the total face area (all six faces, no occlusion: the radiating area).
    /// Uses exactly the cube choice, occlusion and part-to-vessel frame <see cref="Sample"/> uses, so the
    /// part that leads into the flow for drag is the part that heats. Keyed by part instance id; parts
    /// without a cube are absent. <paramref name="velocityRelativeToAtmosphere"/> is in the same frame
    /// as <paramref name="orientation"/> maps the parts into (pass <see cref="Quat.Identity"/> and a
    /// body-frame velocity, as <c>PoweredPhysics</c> does for <see cref="Sample"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, (double ExposedArea, double TotalArea)> SampleExposure(
        Quat orientation,
        Vec3 velocityRelativeToAtmosphere,
        IReadOnlyList<CraftAssemblyPart> comRelativeParts,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        string dragCubeLabel = DefaultDragCubeLabel,
        VesselDragOcclusion? dragOcclusion = null)
    {
        Guard.ThrowIfNull(comRelativeParts);
        Guard.ThrowIfNull(dragCubesByPartName);
        var result = new Dictionary<string, (double, double)>(comRelativeParts.Count, StringComparer.Ordinal);
        var hasFlow = velocityRelativeToAtmosphere.SqrMagnitude > 0;
        foreach (var part in comRelativeParts)
        {
            if (TryPartExposure(part, orientation, velocityRelativeToAtmosphere, hasFlow, dragCubesByPartName, dragCubeLabel, dragOcclusion, out var exposed, out var total))
                result[part.PartInstanceId] = (exposed, total);
        }
        return result;
    }

    /// <summary>
    /// <see cref="SampleExposure"/> into arrays the caller owns (plan 500: a flight step makes no dictionary): entry i is the part at index i
    /// of <paramref name="comRelativeParts"/>. <paramref name="has"/>[i] is false for a part with no cube (its other two entries are left
    /// as they were); each value is <see cref="SampleExposure"/>'s, from the same code.
    /// </summary>
    public static void SampleExposureInto(
        Quat orientation,
        Vec3 velocityRelativeToAtmosphere,
        IReadOnlyList<CraftAssemblyPart> comRelativeParts,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        string dragCubeLabel,
        VesselDragOcclusion? dragOcclusion,
        double[] exposedArea,
        double[] totalArea,
        bool[] has,
        double[]? windwardArea = null)
    {
        Guard.ThrowIfNull(comRelativeParts);
        Guard.ThrowIfNull(dragCubesByPartName);
        var hasFlow = velocityRelativeToAtmosphere.SqrMagnitude > 0;
        for (var k = 0; k < comRelativeParts.Count; k++)
        {
            has[k] = TryPartExposure(comRelativeParts[k], orientation, velocityRelativeToAtmosphere, hasFlow, dragCubesByPartName, dragCubeLabel, dragOcclusion, out var exposed, out var total, out var windward);
            if (has[k])
            {
                exposedArea[k] = exposed;
                totalArea[k] = total;
                if (windwardArea is not null)
                    windwardArea[k] = windward;
            }
        }
    }

    private static bool TryPartExposure(CraftAssemblyPart part, Quat orientation, Vec3 velocityRelativeToAtmosphere, bool hasFlow,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName, string dragCubeLabel, VesselDragOcclusion? dragOcclusion,
        out double exposed, out double total)
        => TryPartExposure(part, orientation, velocityRelativeToAtmosphere, hasFlow, dragCubesByPartName, dragCubeLabel, dragOcclusion, out exposed, out total, out _);

    private static bool TryPartExposure(CraftAssemblyPart part, Quat orientation, Vec3 velocityRelativeToAtmosphere, bool hasFlow,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName, string dragCubeLabel, VesselDragOcclusion? dragOcclusion,
        out double exposed, out double total, out double windward)
    {
        exposed = 0;
        total = 0;
        windward = 0;
        if (ResolveCube(part, dragCubesByPartName, dragCubeLabel, dragOcclusion) is not { } cube)
            return false;
        double[]? reductions = null;
        dragOcclusion?.FaceAreaReductions.TryGetValue(part.PartInstanceId, out reductions);
        var vHat = hasFlow
            ? part.Flipped(Craft.CraftAssembly.BodyToAssemblyPosition(
                (orientation * part.LocalPose.Rotation).Inverse.Rotate(velocityRelativeToAtmosphere))).Normalized
            : Vec3.Zero;
        // Inside a closed fairing (plan 131): nothing faces the flow; the radiating area stays.
        var shielded = dragOcclusion?.ShieldedParts?.Contains(part.PartInstanceId) == true;
        for (var i = 0; i < 6; i++)
        {
            var area = cube.Faces[i].Area;
            total += System.Math.Max(area, 0);
            if (reductions is not null && i < reductions.Length)
                area -= reductions[i];
            var cos = Vec3.Dot(DragCubeSampler.FaceNormals[i], vHat);
            if (cos > 0)
                windward += System.Math.Max(cube.Faces[i].Area, 0) * cos;
            if (area > 0 && cos > 0 && !shielded)
                exposed += area * cos;
        }
        return true;
    }

    /// <summary>The cube <see cref="Sample"/> uses for a part: override, then chosen label, then the label fallback.</summary>
    private static DragCube? ResolveCube(CraftAssemblyPart part, IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        string dragCubeLabel, VesselDragOcclusion? dragOcclusion)
    {
        // Plan 679: the computed cube of the objects the part's saved B9 subtypes show is an entry of its own (<c>name~b9=hidden,objects</c>).
        PartDragCubes? partCubes = null;
        if (part.B9Key is { } b9 && dragCubesByPartName.TryGetValue(part.PartName + "~" + b9, out var b9Cubes))
            partCubes = b9Cubes;
        if (partCubes is null && !dragCubesByPartName.TryGetValue(part.PartName, out partCubes))
            return null;
        DragCube? cube = null;
        // A closed payload fairing flies its shell (plan 131), whatever else would override its cube.
        if (dragOcclusion?.ShellCubes is not null
            && dragOcclusion.ShellCubes.TryGetValue(part.PartInstanceId, out var shellCube))
            cube = shellCube;
        if (cube is null && dragOcclusion?.CubeOverrides is not null
            && dragOcclusion.CubeOverrides.TryGetValue(part.PartInstanceId, out var overrideCube))
            cube = overrideCube;
        if (cube is null && dragOcclusion?.StaticCubes is not null
            && dragOcclusion.StaticCubes.TryGetValue(part.PartInstanceId, out var staticCube))
            cube = staticCube;
        if (cube is null && dragOcclusion is not null
            && dragOcclusion.CubeLabels.TryGetValue(part.PartInstanceId, out var chosenLabel))
            partCubes.ByLabel.TryGetValue(chosenLabel, out cube);
        if (cube is null && !partCubes.ByLabel.TryGetValue(dragCubeLabel, out cube))
        {
            var fallbackLabel = DragCubeLabelChoice.ChooseLabel(partCubes, dragCubeLabel);
            if (fallbackLabel is not null)
                partCubes.ByLabel.TryGetValue(fallbackLabel, out cube);
        }
        return cube;
    }

    public static VesselAeroResult Sample(
        Quat orientation,
        Vec3 velocityRelativeToAtmosphere,
        double mach,
        double density,
        IReadOnlyList<CraftAssemblyPart> comRelativeParts,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        PhysicsConfig physics,
        string dragCubeLabel = DefaultDragCubeLabel,
        IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        VesselDragOcclusion? dragOcclusion = null,
        bool? bodyLift = null,
        VesselAeroBreakdown? breakdown = null,
        Vec3 angularVelocityBody = default)
    {
        using var scope = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("aero.sample");
        // Plan 1673: a hosted aerodynamics mod's load replaces our sample (no per-part forces for the stress pass then).
        if (dragOcclusion?.ExternalAero is { } external)
            return ReplacedWithOwnedParts(external, orientation, velocityRelativeToAtmosphere, mach, density, comRelativeParts, dragCubesByPartName, physics,
                dragCubeLabel, liftingSurfacesByPartName, dragOcclusion, angularVelocityBody);
        // Plan 1618: the per-part forces the structural stress pass reads, when the session asked for them on this thread (written in place, no allocation;
        // the vessel's sums below are unchanged by it).
        var partSink = AeroPartForces.Ambient;
        if (partSink is not null && !partSink.Prepare(comRelativeParts.Count))
            partSink = null;
        // Plan 391: a big craft's parts are sampled in fixed chunks, in parallel, and the chunk sums are added in chunk order. The chunk edges depend only on the part
        // count (never on the threads or the machine), so the result is the same everywhere; it differs from one sequential sum only in the last bits of the additions, and a
        // craft under ParallelPartThreshold parts (every stock craft but the very largest) takes the sequential path and is bit for bit what it was. The breakdown sink is
        // filled in part order as a side effect, so a call with one stays sequential.
        var core = comRelativeParts.Count >= ParallelPartThreshold && breakdown is null && dragOcclusion?.BreakdownSink is null
            ? SampleParallel(orientation, velocityRelativeToAtmosphere, mach, density, comRelativeParts, dragCubesByPartName, physics, dragCubeLabel,
                liftingSurfacesByPartName, dragOcclusion, bodyLift, angularVelocityBody, partSink)
            : SampleCore(orientation, velocityRelativeToAtmosphere, mach, density, comRelativeParts, dragCubesByPartName, physics, dragCubeLabel,
                liftingSurfacesByPartName, dragOcclusion, bodyLift, breakdown, angularVelocityBody, partSink);
        // plan 458: the blades of the vessel's rotors were left out of the sample above; they are sampled here, as one set, and they still work with no airspeed.
        if (dragOcclusion?.Rotors is not { } rotors || physics is null)
            return core;
        var blades = RotorBladeAero.Sample(rotors, comRelativeParts, velocityRelativeToAtmosphere, density, physics, liftingSurfacesByPartName, dragOcclusion, angularVelocityBody);
        if (blades.Readings.Count == 0)
            return core;
        // The blade force is lift and induced drag of lifting surfaces, so it goes in the lift sum as the ordinary surface path does.
        return new VesselAeroResult(
            core.NetForce + blades.Force, core.NetTorque + blades.Torque, core.DragForce, core.DragTorque, core.LiftForce + blades.Force, core.LiftTorque + blades.Torque);
    }

    /// <summary>
    /// Plan 2058: a hosted mod's load (<see cref="ExternalAeroLoad"/>) plus our own sample of the parts whose drag cube the sim overrides (a deployed
    /// canopy, a deployable: <see cref="VesselDragOcclusion.CubeOverrides"/>). The mod sees the parts' drawn meshes and not the sim's deploy state, so a
    /// canopy opened in the sim would add no drag without ours. The other parts are the mod's alone.
    /// </summary>
    private static VesselAeroResult ReplacedWithOwnedParts(
        ExternalAeroLoad external, Quat orientation, Vec3 velocityRelativeToAtmosphere, double mach, double density,
        IReadOnlyList<CraftAssemblyPart> comRelativeParts, IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName, PhysicsConfig physics,
        string dragCubeLabel, IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName, VesselDragOcclusion? dragOcclusion,
        Vec3 angularVelocityBody)
    {
        // Plan 2365: a load measured below MinExternalLoadDynamicPressurePa (the pad, near-vacuum) cannot be scaled to a q-ratio sanely; the whole vessel is
        // our own sample instead, the mod's load is not used at all.
        if (external.DynamicPressurePa < MinExternalLoadDynamicPressurePa)
            return Sample(orientation, velocityRelativeToAtmosphere, mach, density, comRelativeParts, dragCubesByPartName, physics, dragCubeLabel,
                liftingSurfacesByPartName, dragOcclusion is null ? null : dragOcclusion with { ExternalAero = null }, null, null, angularVelocityBody);
        var modded = External(external, orientation, velocityRelativeToAtmosphere, density);
        if (dragOcclusion?.CubeOverrides is not { Count: > 0 } overrides || density <= 0)
            return modded;
        // Plan 2066: a packed or retracted part (its override is the closed cube) keeps the mod's own load and gets none of ours. An open part (a semi-deployed
        // or deployed canopy) is ours: the mod's share of it is taken out, and our sample put in, so its drag is counted once.
        var packed = dragOcclusion.PackedOverrideParts;
        var owned = new List<CraftAssemblyPart>();
        foreach (var part in comRelativeParts)
            if (overrides.ContainsKey(part.PartInstanceId) && packed?.Contains(part.PartInstanceId) != true)
                owned.Add(part);
        if (owned.Count == 0)
            return modded;
        var modShare = VesselAeroResult.Zero;
        if (external.PartLoads is { Count: > 0 } partLoads)
        {
            var scale = ExternalScale(external, velocityRelativeToAtmosphere, density);
            foreach (var part in owned)
                if (partLoads.TryGetValue(part.PartInstanceId, out var share))
                    modShare = Sum(modShare, FromBody(share.ForceBody, share.TorqueBody, scale, orientation, velocityRelativeToAtmosphere));
        }
        var ours = SampleCore(orientation, velocityRelativeToAtmosphere, mach, density, owned, dragCubesByPartName, physics, dragCubeLabel,
            liftingSurfacesByPartName, dragOcclusion with { ExternalAero = null }, null, null, angularVelocityBody, null);
        return new VesselAeroResult(
            modded.NetForce - modShare.NetForce + ours.NetForce, modded.NetTorque - modShare.NetTorque + ours.NetTorque,
            modded.DragForce - modShare.DragForce + ours.DragForce, modded.DragTorque - modShare.DragTorque + ours.DragTorque,
            modded.LiftForce - modShare.LiftForce + ours.LiftForce, modded.LiftTorque - modShare.LiftTorque + ours.LiftTorque);
    }

    private static VesselAeroResult Sum(VesselAeroResult a, VesselAeroResult b) => new(
        a.NetForce + b.NetForce, a.NetTorque + b.NetTorque, a.DragForce + b.DragForce, a.DragTorque + b.DragTorque,
        a.LiftForce + b.LiftForce, a.LiftTorque + b.LiftTorque);

    /// <summary>
    /// Plan 1673: a hosted mod's load (<see cref="ExternalAeroLoad"/>) in place of our sample: scaled by this sample's dynamic pressure over the load's,
    /// turned by <paramref name="orientation"/> as our forces are, split into drag (along the airflow) and lift (the rest).
    /// </summary>
    private static VesselAeroResult External(ExternalAeroLoad load, Quat orientation, Vec3 velocityRelativeToAtmosphere, double density)
    {
        var speedSq = velocityRelativeToAtmosphere.SqrMagnitude;
        if (density <= 0 || speedSq <= 0 || load.DynamicPressurePa <= 0)
            return VesselAeroResult.Zero;
        return FromBody(load.ForceBody, load.TorqueBody, ExternalScale(load, velocityRelativeToAtmosphere, density), orientation, velocityRelativeToAtmosphere);
    }

    /// <summary>
    /// Plan 2365 (<c>[H]</c>): a hosted load recorded at a dynamic pressure below this is not scaled (see <see cref="ReplacedWithOwnedParts"/>). The
    /// first Two-Stage Lander flight scaled a 9.7e-12 Pa load by a q ratio of 1e9 in the integrator's intermediate stages, and the craft reached 1e31 m/s.
    /// </summary>
    public const double MinExternalLoadDynamicPressurePa = 1.0;

    /// <summary>
    /// Plan 2365 (<c>[H]</c>): the largest q ratio a hosted load is scaled by. A load recorded at 1 kPa sampled at ten times its speed is taken at 4x, not 100x.
    /// </summary>
    public const double MaxExternalLoadScale = 4.0;

    /// <summary>Plan 2066: the scale of a hosted load computed at its dynamic pressure, to the sampled one (0 when there is no air or no speed), capped at <see cref="MaxExternalLoadScale"/> (plan 2365).</summary>
    private static double ExternalScale(ExternalAeroLoad load, Vec3 velocityRelativeToAtmosphere, double density)
    {
        var speedSq = velocityRelativeToAtmosphere.SqrMagnitude;
        if (density <= 0 || speedSq <= 0 || load.DynamicPressurePa < MinExternalLoadDynamicPressurePa)
            return 0.0;
        return System.Math.Min(MaxExternalLoadScale,0.5 * density * speedSq / load.DynamicPressurePa);
    }

    /// <summary>Plan 2066: a load in the CoM-relative body frame turned into the world's frame, scaled, and split into drag (along the airflow) and lift.</summary>
    private static VesselAeroResult FromBody(Vec3 forceBody, Vec3 torqueBody, double scale, Quat orientation, Vec3 velocityRelativeToAtmosphere)
    {
        if (scale <= 0.0)
            return VesselAeroResult.Zero;
        var force = orientation.Rotate(forceBody) * scale;
        var torque = orientation.Rotate(torqueBody) * scale;
        var flow = orientation.Rotate(velocityRelativeToAtmosphere).Normalized;
        var drag = flow * Vec3.Dot(force, flow);
        return new VesselAeroResult(force, torque, drag, Vec3.Zero, force - drag, torque);
    }

    /// <summary>Crafts of at least this many parts are sampled in parallel chunks.</summary>
    public const int ParallelPartThreshold = 128;

    /// <summary>Parts per chunk of the parallel sample.</summary>
    public const int ParallelChunkParts = 48;

    private static VesselAeroResult SampleParallel(
        Quat orientation, Vec3 velocityRelativeToAtmosphere, double mach, double density,
        IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName, PhysicsConfig physics, string dragCubeLabel,
        IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName, VesselDragOcclusion? dragOcclusion, bool? bodyLift, Vec3 angularVelocityBody, AeroPartForces? partSink)
    {
        // The same checks and early exits as the sequential path, so an invalid call fails the same way.
        Guard.ThrowIfNull(dragCubesByPartName);
        Guard.ThrowIfNull(physics);
        Guard.ThrowIfNullOrWhiteSpace(dragCubeLabel);
        if (mach < 0)
            throw new ArgumentOutOfRangeException(nameof(mach));
        if (density < 0)
            throw new ArgumentOutOfRangeException(nameof(density));
        if (velocityRelativeToAtmosphere.Magnitude == 0 || density == 0)
            return VesselAeroResult.Zero;

        var chunks = (parts.Count + ParallelChunkParts - 1) / ParallelChunkParts;
        var results = new VesselAeroResult[chunks];
        System.Threading.Tasks.Parallel.For(0, chunks, chunk =>
        {
            var start = chunk * ParallelChunkParts;
            var slice = new PartSlice(parts, start, System.Math.Min(ParallelChunkParts, parts.Count - start));
            results[chunk] = SampleCore(orientation, velocityRelativeToAtmosphere, mach, density, slice, dragCubesByPartName, physics, dragCubeLabel,
                liftingSurfacesByPartName, dragOcclusion, bodyLift, null, angularVelocityBody, partSink, start);
        });

        var net = Vec3.Zero;
        var netTorque = Vec3.Zero;
        var drag = Vec3.Zero;
        var dragTorque = Vec3.Zero;
        var lift = Vec3.Zero;
        var liftTorque = Vec3.Zero;
        foreach (var r in results)
        {
            net += r.NetForce;
            netTorque += r.NetTorque;
            drag += r.DragForce;
            dragTorque += r.DragTorque;
            lift += r.LiftForce;
            liftTorque += r.LiftTorque;
        }
        return new VesselAeroResult(net, netTorque, drag, dragTorque, lift, liftTorque);
    }

    /// <summary>A window onto a part list (no copy).</summary>
    private sealed class PartSlice : IReadOnlyList<CraftAssemblyPart>
    {
        private readonly IReadOnlyList<CraftAssemblyPart> _parts;
        private readonly int _start;

        public PartSlice(IReadOnlyList<CraftAssemblyPart> parts, int start, int count)
        {
            _parts = parts;
            _start = start;
            Count = count;
        }

        public int Count { get; }

        public CraftAssemblyPart this[int index] => _parts[_start + index];

        public IEnumerator<CraftAssemblyPart> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
                yield return _parts[_start + i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static VesselAeroResult SampleCore(
        Quat orientation,
        Vec3 velocityRelativeToAtmosphere,
        double mach,
        double density,
        IReadOnlyList<CraftAssemblyPart> comRelativeParts,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        PhysicsConfig physics,
        string dragCubeLabel = DefaultDragCubeLabel,
        IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        VesselDragOcclusion? dragOcclusion = null,
        bool? bodyLift = null,
        VesselAeroBreakdown? breakdown = null,
        Vec3 angularVelocityBody = default,
        AeroPartForces? partSink = null,
        int partBase = 0)
    {
        Guard.ThrowIfNull(comRelativeParts);
        Guard.ThrowIfNull(dragCubesByPartName);
        Guard.ThrowIfNull(physics);
        Guard.ThrowIfNullOrWhiteSpace(dragCubeLabel);
        if (mach < 0)
            throw new ArgumentOutOfRangeException(nameof(mach));
        if (density < 0)
            throw new ArgumentOutOfRangeException(nameof(density));

        // Plan 127: opt-in per-part breakdown, explicit sink first, else the one riding on the occlusion record.
        var sink = breakdown ?? dragOcclusion?.BreakdownSink;
        sink?.Clear();

        var speed = velocityRelativeToAtmosphere.Magnitude;
        if (speed == 0 || density == 0)
            return VesselAeroResult.Zero;

        var netForce = Vec3.Zero;
        var netTorque = Vec3.Zero;
        var dragForce = Vec3.Zero;
        var dragTorque = Vec3.Zero;
        var liftForce = Vec3.Zero;
        var liftTorque = Vec3.Zero;

        // Indexed, not enumerated: the interface enumerator of a part list is an object made for every sample (plan 1556).
        for (var partIndex = 0; partIndex < comRelativeParts.Count; partIndex++)
        {
            var part = comRelativeParts[partIndex];
            // Plan 1618: the part's own share is what the vessel's sums gain over this iteration.
            var partForceBefore = netForce;
            var partTorqueBefore = netTorque;
            // Inside a closed payload fairing (plan 131): no drag, lift or body lift.
            if (dragOcclusion?.ShieldedParts?.Contains(part.PartInstanceId) == true)
                continue;

            bool hadDragCube = false;
            DragCube? partCube;

            // Plan 127 breakdown accumulators (used only when a sink is attached).
            var bkCubeForce = Vec3.Zero;
            var bkSurfaceForce = Vec3.Zero;
            var bkDragArea = 0.0;
            var bkFace = -1;
            double bkFaceArea = 0, bkFaceRaw = 0, bkShare = 0, bkProjected = 0;
            double bkLift = 0, bkInduced = 0, bkBodyLift = 0;
            var bkSurface = false;
            // Plan 155: per-part moments about the CoM, the same terms added to dragTorque / liftTorque.
            var bkCubeTorque = Vec3.Zero;
            var bkSurfaceTorque = Vec3.Zero;
            // Plan 154: internal drag model, only while the surface itself acts (not disabled, curve set known).
            // Plan 172: compound parts (fuel lines, struts) make no aerodynamic force at all: 0 N in the reference
            // (OBS-2026-10-11b), where they had been 2 x 897 N on the plane.
            var compoundPart = dragOcclusion?.NoBodyLift?.Contains(part.PartInstanceId) == true;
            // plan 458: a blade of a rotor takes its lift and drag from the rotor's own sample (RotorBladeAero), whatever the module's drag model says.
            var rotorBlade = dragOcclusion?.Rotors?.IsBlade(part.PartInstanceId) == true;
            var internalDrag = compoundPart || rotorBlade || InternalDragModelEnabled
                && liftingSurfacesByPartName is not null
                && liftingSurfacesByPartName.TryGetValue(part.PartName, out var internalSurf)
                && internalSurf.UseInternalDragModel
                && dragOcclusion?.DisabledLiftingSurfaces?.Contains(part.PartInstanceId) != true
                && physics.ResolveSurfaceCurveSet(internalSurf) is not null;
            {
                // Override cube first (plan 050); then label lookup (plan 048).
                var cube = ResolveCube(part, dragCubesByPartName, dragCubeLabel, dragOcclusion);
                partCube = cube;
                if (cube is not null)
                {
                    hadDragCube = true;

                    // Maps a part-local vector all the way into "vessel frame" — part's own rotation first,
                    // then the vessel's, matching FlightControls.Integrate / AttitudeState.Integrate's
                    // established child-then-parent composition order.
                    var partToVessel = orientation * part.LocalPose.Rotation;

                    // Body-frame part poses are conjugated into the body basis
                    // (CraftAssembly.AssemblyToBodyOrientation: q' = B q B^-1), so partToVessel's
                    // inverse leaves a vector in the part's axes *expressed in body basis*. The cube's
                    // faces are in the part's own axes, where +Y is the stack axis; B^-1 takes the
                    // last step. Without it, flight along the nose (body +Z) was scored as part +Z:
                    // every stack part met the air with a side face, and drag did not depend on the
                    // flow direction or on occlusion at all (plan 048 Editor flight, 3.3 m² either way).
                    // Plan 355: the air a part meets is the vessel's velocity plus the part's own turning speed about the
                    // CoM (omega x r), at the point the cube's force acts. At zero angular velocity this is the vessel's
                    // velocity exactly.
                    var cubeLever = part.LocalPose.Position;
                    if (dragOcclusion?.CentreOfPressureOffsets is { } copsForFlow
                        && copsForFlow.TryGetValue(part.PartInstanceId, out var copForFlow))
                        cubeLever += partToVessel.Rotate(Craft.CraftAssembly.AssemblyToBodyPosition(part.Flipped(copForFlow)));
                    var cubeFlow = LocalFlow(velocityRelativeToAtmosphere, angularVelocityBody, cubeLever);
                    // plan 463: and the air its own hinge or piston link moves it through.
                    if (dragOcclusion?.PartLinks is { } cubeLinks && cubeLinks.TryGetValue(part.PartInstanceId, out var cubeLink))
                        cubeFlow += cubeLink.VelocityAt(cubeLever);
                    var cubeSpeed = cubeFlow.Magnitude;
                    if (cubeSpeed <= 1e-9)
                    {
                        // A point turning exactly as fast as the vessel flies: no air moves past it; fall back to the vessel's flow.
                        cubeFlow = velocityRelativeToAtmosphere;
                        cubeSpeed = speed;
                    }
                    var cubeMach = speed > 0 ? mach * cubeSpeed / speed : mach;
                    // Plan 653: the cube is in the part's own axes; a flipped part (a Radial twin) is that geometry negated along its flip axis, so the flow, and below the force and torque, go through the flip.
                    var velocityPartFrame = part.Flipped(Craft.CraftAssembly.BodyToAssemblyPosition(
                        partToVessel.Inverse.Rotate(cubeFlow)));

                    // Look up per-part occlusion reductions (plan 048).
                    double[]? reductions = null;
                    dragOcclusion?.FaceAreaReductions.TryGetValue(part.PartInstanceId, out reductions);

                    var flowAligned = dragOcclusion?.FlowAlignedParts?.Contains(part.PartInstanceId) == true;
                    // Plan 333: a canopy that is opening or open turns to face the airflow, so its drag is the face-on drag, straight
                    // against the velocity (along the cube's axial direction, the sign of the flow along it). Evaluating the cube along
                    // that axis keeps the drag area, blending and Mach terms; the side faces then make no force and no torque.
                    var sampleVelocity = velocityPartFrame;
                    if (flowAligned)
                        sampleVelocity = new Vec3(0, speed, 0);
                    var sample = DragCubeSampler.Sample(cube, sampleVelocity, flowAligned ? speed : cubeSpeed, flowAligned ? mach : cubeMach, density,
                        physics, reductions);
                    if (flowAligned)
                    {
                        // The canopy faces the air whichever way the part points, so the larger axial face is the one that acts. Taking
                        // the sign of the flow along the axis instead flipped the drag the moment the flow crossed the side of the part.
                        var back = DragCubeSampler.Sample(cube, new Vec3(0, -speed, 0), speed, mach, density, physics, reductions);
                        if (back.Force.Magnitude > sample.Force.Magnitude)
                            sample = back;
                    }
                    if (flowAligned)
                    {
                        // The air at the canopy moves with respect to it at the vessel's velocity plus the point's own turning speed, which
                        // is what damps the swing.
                        var wind = velocityRelativeToAtmosphere + Vec3.Cross(angularVelocityBody, part.LocalPose.Position);
                        // plan 682: and the part's own link velocity at that point.
                        if (dragOcclusion?.PartLinks is { } windLinks && windLinks.TryGetValue(part.PartInstanceId, out var windLink))
                            wind += windLink.VelocityAt(part.LocalPose.Position);
                        if (wind.SqrMagnitude < 1e-12)
                            wind = velocityRelativeToAtmosphere;
                        sample = new DragCubeSample(
                            part.Flipped(Craft.CraftAssembly.BodyToAssemblyPosition(
                                partToVessel.Inverse.Rotate(-wind.Normalized))) * sample.Force.Magnitude,
                            Vec3.Zero, sample.DragArea, sample.DynamicPressure);
                    }

                    var forceVesselFrame = partToVessel.Rotate(Craft.CraftAssembly.AssemblyToBodyPosition(part.Flipped(sample.Force)));
                    if (sink is not null)
                    {
                        bkCubeForce = forceVesselFrame;
                        var dom = DragCubeSampler.DominantFace(cube, velocityPartFrame, cubeSpeed, cubeMach, density,
                            physics, reductions);
                        bkDragArea = sample.DragArea;
                        bkFace = dom.Face;
                        bkFaceArea = dom.Area;
                        bkFaceRaw = dom.RawArea;
                        bkShare = dom.Share;
                        bkProjected = dom.ProjectedArea;
                    }
                    // A torque is an axial vector: the reflection that flips the part turns it the other way round (the negation of the flipped components).
                    var torqueVesselFrame = partToVessel.Rotate(Craft.CraftAssembly.AssemblyAxialToBody(part.MirrorAxis >= 0 ? -part.Flipped(sample.Torque) : sample.Torque));

                    // Plan 154: a surface with useInternalDragModel takes its drag from the surface curves (added
                    // below), not from the cube. The cube is still sampled (occlusion, breakdown area/face).
                    if (internalDrag)
                        bkCubeForce = Vec3.Zero;
                    else
                    {
                        dragForce += forceVesselFrame;
                        netForce += forceVesselFrame;
                        // Lever arm is the part's already CoM-relative position (Block 1's rebase), moved to
                        // the part's centre of pressure when it declares one (plan 070: CoPOffset, in the
                        // part's own axes, through the same body basis and part rotation as the cube).
                        var leverArm = part.LocalPose.Position;
                        if (dragOcclusion?.CentreOfPressureOffsets is { } cops
                            && cops.TryGetValue(part.PartInstanceId, out var cop))
                            leverArm += partToVessel.Rotate(Craft.CraftAssembly.AssemblyToBodyPosition(part.Flipped(cop)));
                        var partTorque = Vec3.Cross(leverArm, forceVesselFrame) + torqueVesselFrame;
                        dragTorque += partTorque;
                        bkCubeTorque = partTorque;
                        netTorque += partTorque;
                    }
                }
            }

            // Lifting-surface contribution (plan 021b, frame fix: plan 049): parts with a
            // ModuleLiftingSurface module produce lift and induced drag via the per-part curve-set
            // evaluator. The surface normal is the part's own +Z axis [P] (58 of 66 lifting parts
            // have their broad face on Z; the remaining 8 are pods/heat shields with body lift),
            // composed through the body basis the same way the drag-cube path does (plan 048).
            // sin(α) = v̂ · n̂; the chord axis is not needed. The angle is negated so that lift
            // opposes the flow's component along the normal (pushes the surface back toward edge-on).
            if (liftingSurfacesByPartName is not null
                && !rotorBlade
                && liftingSurfacesByPartName.TryGetValue(part.PartName, out var surfData)
                && dragOcclusion?.DisabledLiftingSurfaces?.Contains(part.PartInstanceId) != true
                && physics.ResolveSurfaceCurveSet(surfData) is { } curveSet)
            {
                double deflection = 0;
                dragOcclusion?.ControlSurfaceDeflections?.TryGetValue(part.PartInstanceId, out deflection);
                Vec3? colOffset = null;
                if (dragOcclusion?.CentreOfLiftOffsets is { } cols && cols.TryGetValue(part.PartInstanceId, out var col))
                    colOffset = col;

                // plan 463: a part on a moving hinge or piston meets the air its link moves it through, as a rotor's blade does.
                LinkMotion? partLink = null;
                if (dragOcclusion?.PartLinks is { } partLinks && partLinks.TryGetValue(part.PartInstanceId, out var onLink))
                    partLink = speed > 0 ? onLink with { MachPerSpeed = mach / speed } : onLink;
                var (liftForceVessel, partLiftTorque) = SampleLiftingSurface(
                    part, surfData, curveSet, orientation, velocityRelativeToAtmosphere, speed, mach, density,
                    physics, deflection, colOffset, angularVelocityBody, partLink);

                liftForce += liftForceVessel;
                netForce += liftForceVessel;
                liftTorque += partLiftTorque;
                netTorque += partLiftTorque;
                bkSurfaceTorque += partLiftTorque;

                if (sink is not null)
                {
                    // The force is exactly lift·liftDir − induced·v̂, so the flow-aligned part is the induced drag
                    // and the rest is lift.
                    var vHatSurface = velocityRelativeToAtmosphere.Normalized;
                    var induced = -Vec3.Dot(liftForceVessel, vHatSurface);
                    bkInduced = induced;
                    bkLift = (liftForceVessel + vHatSurface * induced).Magnitude;
                    bkSurfaceForce += liftForceVessel;
                    bkSurface = true;
                }
            }

            // Body lift (plan 120 [H]): a part with a drag cube and no lifting-surface entry lifts when the flow
            // meets its side. Wings, fins and control surfaces have an entry and lift already; compound parts
            // (struts, fuel lines) are excluded.
            if ((bodyLift ?? BodyLiftEnabled)
                && partCube is not null
                && (liftingSurfacesByPartName is null || !liftingSurfacesByPartName.ContainsKey(part.PartName))
                && dragOcclusion?.NoBodyLift?.Contains(part.PartInstanceId) != true
                // Plan 333: an opening or open canopy turns to the air and only drags; its huge side faces made 50 kN m of body lift here.
                && dragOcclusion?.FlowAlignedParts?.Contains(part.PartInstanceId) != true
                && physics.LiftingSurfaceCurves.TryGetValue(BodyLiftCurveSetName, out var bodyCurves))
            {
                double[]? bodyReductions = null;
                dragOcclusion?.FaceAreaReductions.TryGetValue(part.PartInstanceId, out bodyReductions);
                LinkMotion? bodyLink = null;
                if (dragOcclusion?.PartLinks is { } bodyLinks && bodyLinks.TryGetValue(part.PartInstanceId, out var onBodyLink))
                    bodyLink = onBodyLink;
                var (bodyForce, bodyTorque) = SampleBodyLift(
                    part, partCube, bodyReductions, bodyCurves, orientation, velocityRelativeToAtmosphere, speed,
                    mach, density, physics, angularVelocityBody, bodyLink);
                liftForce += bodyForce;
                netForce += bodyForce;
                liftTorque += bodyTorque;
                netTorque += bodyTorque;
                bkSurfaceTorque += bodyTorque;
                bkBodyLift = bodyForce.Magnitude;
                bkSurfaceForce += bodyForce;
                bkSurface = true;
            }

            if (sink is not null && (hadDragCube || bkSurface))
                sink.Add(new PartAeroBreakdown(
                    part.PartInstanceId, part.PartName, bkCubeForce.Magnitude, bkCubeForce, bkDragArea,
                    bkFace, bkFaceArea, bkFaceRaw, bkShare, bkProjected, bkLift, bkInduced, bkBodyLift,
                    bkSurfaceForce, bkCubeTorque, bkSurfaceTorque));

            partSink?.Set(partBase + partIndex, netForce - partForceBefore, netTorque - partTorqueBefore);

            // If neither drag cube nor lifting surface resolved, skip this part.
            if (!hadDragCube && (liftingSurfacesByPartName is null
                || !liftingSurfacesByPartName.ContainsKey(part.PartName)))
                continue;
        }

        return new VesselAeroResult(netForce, netTorque, dragForce, dragTorque, liftForce, liftTorque);
    }


    /// <summary>
    /// One lifting or control surface's aerodynamic force and torque about the centre of mass, in the same frame as
    /// <paramref name="velocityRelativeToAtmosphere"/> and the part's pose (the vessel frame; see
    /// <see cref="Sample"/>). Extracted from <see cref="Sample"/> so the control-surface authority measurement
    /// (<see cref="ControlSurfaces"/>) samples exactly the surface the physics applies.
    /// </summary>
    /// <param name="deflectionRadians">
    /// Control-surface deflection (plan 112 M2 <c>[H]</c>), in the angle-of-attack sense of <see cref="LiftingSurfaceSampler"/>:
    /// positive raises the angle of attack of the deflected fraction. The entry's <c>ControlAreaFraction</c> of the
    /// area flies at <c>angle of attack + deflection</c>, the rest at the plain angle. Rotating the normal about
    /// <c>n × v̂</c> by the deflection changes <c>asin(v̂·n)</c> by exactly that angle, so the angle is added
    /// directly and no hinge geometry is needed. Ignored for a surface with no control range (a wing).
    /// </param>
    /// <returns>Force (N) and torque (N·m) in the vessel frame; the lever arm is the part's CoM-relative position plus its rotated centre-of-lift offset when given.</returns>
    public static (Vec3 Force, Vec3 Torque) SampleLiftingSurface(
        CraftAssemblyPart part,
        LiftingSurfaceEntry surfData,
        LiftingSurfaceCurveSet curveSet,
        Quat orientation,
        Vec3 velocityRelativeToAtmosphere,
        double speed,
        double mach,
        double density,
        PhysicsConfig physics,
        double deflectionRadians = 0,
        Vec3? centreOfLiftOffset = null,
        Vec3 angularVelocityBody = default,
        LinkMotion? link = null) =>
        SampleLiftingSurface(part.LocalPose, surfData, curveSet, orientation, velocityRelativeToAtmosphere, speed, mach, density, physics, deflectionRadians,
            centreOfLiftOffset is { } colLocal ? part.Flipped(colLocal) : null, // plan 653: the centre of lift is in the part's own axes, read in its flipped frame
            angularVelocityBody, link);

    /// <summary>plan 472:<see cref="SampleLiftingSurface(CraftAssemblyPart, LiftingSurfaceEntry, LiftingSurfaceCurveSet, Quat, Vec3, double, double, double, PhysicsConfig, double, Vec3?, Vec3, LinkMotion?)"/> for a pose alone (a rotor's blade turned about its axis needs no copy of the part record).</summary>
    public static (Vec3 Force, Vec3 Torque) SampleLiftingSurface(
        Pose pose,
        LiftingSurfaceEntry surfData,
        LiftingSurfaceCurveSet curveSet,
        Quat orientation,
        Vec3 velocityRelativeToAtmosphere,
        double speed,
        double mach,
        double density,
        PhysicsConfig physics,
        double deflectionRadians = 0,
        Vec3? centreOfLiftOffset = null,
        Vec3 angularVelocityBody = default,
        LinkMotion? link = null)
    {
        var partToVessel = orientation * pose.Rotation;

        // Lever arm: the part's CoM-relative position, moved to its centre of lift when it declares one (plan 233:
        // CoLOffset, in the part's own axes, through the same body basis and part rotation as the CoP path).
        var leverArm = pose.Position;
        if (centreOfLiftOffset is { } col)
            leverArm += partToVessel.Rotate(Craft.CraftAssembly.AssemblyToBodyPosition(col));

        // Plan 355: the air the surface meets is the vessel's velocity plus the surface's own turning speed about the CoM
        // (omega x r) at its centre of lift. This is what damps a pitch, roll or yaw rate: a tail that moves down meets
        // air moving up past it and lifts back.
        // plan 458: a part on a moving link (a rotor's blade) also meets the air its own link moves it through, relative to the vessel
        // (LinkMotion), and a hovering vessel has no airspeed, so the local Mach number comes from the link's 1 / speed of sound.
        if (angularVelocityBody.SqrMagnitude > 0 || link is not null)
        {
            var localFlow = LocalFlow(velocityRelativeToAtmosphere, angularVelocityBody, leverArm);
            if (link is { } moving)
                localFlow += moving.VelocityAt(moving.FlowPoint ?? leverArm);
            var localSpeed = localFlow.Magnitude;
            if (localSpeed > 0 && (speed > 0 || link is not null))
            {
                mach = link is { } linked ? linked.MachPerSpeed * localSpeed : mach * localSpeed / speed;
                speed = localSpeed;
                velocityRelativeToAtmosphere = localFlow;
            }
        }

        // Surface normal: the module's axis (transformDir/transformSign, default +Z) through
        // the body basis, then through partToVessel.
        var axisLocal = surfData.NormalAxis switch
        {
            'X' => Vec3.UnitX,
            'Y' => Vec3.UnitY,
            _ => Vec3.UnitZ,
        } * surfData.NormalSign;
        var surfaceNormalVessel = partToVessel.Rotate(Craft.CraftAssembly.AssemblyToBodyPosition(axisLocal));

        // sin(α) = v̂ · n̂. Negate so lift opposes the normal component of the flow.
        var vHat = velocityRelativeToAtmosphere.Normalized;
        var sinAlpha = Vec3.Dot(vHat, surfaceNormalVessel);
        var angleOfAttack = -System.Math.Asin(System.Math.Clamp(sinAlpha, -1.0, 1.0));

        Vec3 force;
        if (deflectionRadians != 0 && surfData.ControlRangeDegrees is not null)
        {
            // Split area (plan 112 M2): the fixed part at the plain angle, the deflecting fraction at angle + δ.
            // Both samples share the lift plane and flow direction, so their forces simply add.
            var movingFraction = System.Math.Clamp(surfData.ControlAreaFraction ?? 1.0, 0.0, 1.0);
            var fixedSample = LiftingSurfaceSampler.Sample(
                curveSet, angleOfAttack, speed, mach, density, surfData.Area * (1.0 - movingFraction), physics);
            var movingSample = LiftingSurfaceSampler.Sample(
                curveSet, angleOfAttack + deflectionRadians, speed, mach, density, surfData.Area * movingFraction, physics);
            force = LiftingSurfaceSampler.Force(fixedSample, velocityRelativeToAtmosphere, surfaceNormalVessel)
                + LiftingSurfaceSampler.Force(movingSample, velocityRelativeToAtmosphere, surfaceNormalVessel);
        }
        else
        {
            var liftSample = LiftingSurfaceSampler.Sample(
                curveSet, angleOfAttack, speed, mach, density, surfData.Area, physics);
            force = LiftingSurfaceSampler.Force(liftSample, velocityRelativeToAtmosphere, surfaceNormalVessel);
        }

        return (force, Vec3.Cross(leverArm, force));
    }

    /// <summary>
    /// The air velocity a point <paramref name="lever"/> (CoM-relative, vessel frame) meets: the vessel's velocity relative
    /// to the air plus the point's own velocity from turning, omega x r (plan 355). Both in the vessel frame.
    /// </summary>
    internal static Vec3 LocalFlow(Vec3 velocityRelativeToAtmosphere, Vec3 angularVelocityBody, Vec3 lever) =>
        angularVelocityBody.SqrMagnitude > 0
            ? velocityRelativeToAtmosphere + Vec3.Cross(angularVelocityBody, lever)
            : velocityRelativeToAtmosphere;

}
