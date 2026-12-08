// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Pure sim→render projection (ADR-001/002). No engine types.
/// </summary>
public static class SimPresentationAdapter
{
    /// <summary>
    /// Build a camera-local frame. Default camera origin = primary vessel inertial position
    /// (flight near-vessel policy, docs/10 §1.1).
    /// When <paramref name="primaryAttitude"/> is set, the primary vessel's camera-local
    /// forward/up are that attitude's +Z / +Y axes; otherwise the prograde placeholder remains.
    /// <paramref name="primaryGimbalPitchRadians"/> and <paramref name="primaryGimbalYawRadians"/>
    /// carry the last-applied engine gimbal deflection for the primary vessel (Block 5 of
    /// docs/plans/024-engine-gimbal-thrust-vectoring-task.md).
    /// <paramref name="primaryForceSnapshot"/> carries per-source force and torque vectors
    /// (Block 3 of docs/plans/025-force-vector-overlay-task.md).
    /// </summary>
    public static RenderFrameSnapshot Capture(
        SimWorld world,
        Vec3? cameraOriginInertial = null,
        int primaryVesselIndex = 0,
        Quat? primaryAttitude = null,
        double primaryGimbalPitchRadians = 0.0,
        double primaryGimbalYawRadians = 0.0,
        VesselForceSnapshot? primaryForceSnapshot = null,
        IReadOnlyDictionary<string, WheelState>? primaryWheelStatesByInstanceId = null,
        HashSet<string>? primaryBurningPartIds = null,
        IReadOnlyDictionary<string, double>? primaryControlSurfaceDeflections = null,
        Quat? primaryControlFrame = null,
        Func<int, IReadOnlyDictionary<string, Pose>?>? servoJointPosesOfVessel = null,
        Func<int, IReadOnlyList<CraftAssemblyPart>?>? renderPartsOfVessel = null,
        Func<int, IReadOnlyDictionary<string, WheelState>?>? wheelStatesOfVessel = null,
        Func<int, HashSet<string>?>? burningPartsOfVessel = null,
        Func<int, IReadOnlyDictionary<string, double>?>? moduleStatesOfVessel = null,
        PoseBlend? blend = null,
        double blendAlpha = 1.0,
        Func<int, IReadOnlyDictionary<string, string>?>? hiddenObjectsOfVessel = null) // plan 1763: the model objects a module turned off, by part (comma-separated names)
    {
        Guard.ThrowIfNull(world);

        // Plan 1485: a frame between two physics ticks shows the blend of the state before the last tick (blend) and the current one: alpha 0 is the earlier, 1 the current.
        // Only for the default camera origin (the primary vessel) and only when the sample is of this world and its primary; otherwise the current state is drawn as it is.
        var blending = blend is not null && blendAlpha < 1.0 - 1e-12 && cameraOriginInertial is null && blend.CanBlend(world, primaryVesselIndex);
        var alpha = blending ? System.Math.Max(0.0, blendAlpha) : 1.0;
        var frameUt = blending ? blend!.UniversalTime + alpha * (world.UniversalTime - blend.UniversalTime) : world.UniversalTime;
        var origin = cameraOriginInertial ?? ResolvePrimaryVesselOrigin(world, primaryVesselIndex);
        if (blending)
            origin = PoseBlend.Lerp(blend!.PreviousPosition(primaryVesselIndex), origin, alpha);
        var bodies = new List<RenderBodySnapshot>(world.Bodies.Count);
        for (var bodyIndex = 0; bodyIndex < world.Bodies.Count; bodyIndex++)
        {
            var body = world.Bodies[bodyIndex];
            if (!world.BodyPositions.TryGetValue(body.Id, out var centre))
                centre = Vec3.Zero;
            if (blending)
                centre = PoseBlend.Lerp(blend!.PreviousBodyCentre(bodyIndex), centre, alpha);

            var local = CameraProjection.ProjectToCameraLocal(centre, origin);
            var radius = body.EquatorialRadius is double r && r > 0 ? (float)r : 0f;
            var rotAngle = body.RotationAngleAt(frameUt);
            bodies.Add(new RenderBodySnapshot(body.Id, body.Name, local, radius, rotAngle, centre - origin) { MapColour = body.MapColour, DisplayName = body.DisplayName });
        }

        var vessels = new List<RenderVesselSnapshot>(world.Vessels.Count);
        for (var i = 0; i < world.Vessels.Count; i++)
        {
            var entry = world.Vessels[i];
            var inertial = VesselInertialPosition(world, entry.Vessel);
            Quat? blendedAttitude = null;
            if (blending && blend!.VesselMatches(world, i, inertial))
            {
                if (blend.TryPreviousAttitude(i, out var previousAttitude)
                    && (i == primaryVesselIndex && primaryAttitude is not null ? primaryAttitude : entry.Attitude) is Quat currentAttitude)
                    blendedAttitude = Quat.Slerp(previousAttitude, currentAttitude, alpha);
                inertial = PoseBlend.Lerp(blend.PreviousPosition(i), inertial, alpha);
            }
            var local = CameraProjection.ProjectToCameraLocal(inertial, origin);

            // Plan 688: an asteroid is a position and a name here (no airflow, sun or part work for a rock that is mostly nowhere near).
            if (entry.Kind == Periapsis.Sim.World.VesselKind.SpaceObject)
            {
                vessels.Add(BuildVesselSnapshot(i, entry.Vessel.Name, local, partNames: entry.PartNames, cameraLocalPositionExact: inertial - origin));
                continue;
            }

            Float3 forward;
            Float3 up;
            if (primaryAttitude is Quat attitude && i == primaryVesselIndex)
            {
                attitude = blendedAttitude ?? attitude;
                forward = CameraLocalDirection(inertial, attitude.Rotate(Vec3.UnitZ), origin);
                up = CameraLocalDirection(inertial, attitude.Rotate(Vec3.UnitY), origin);
            }
            else if (entry.Attitude is Quat stored)
            {
                stored = blendedAttitude ?? stored;
                forward = CameraLocalDirection(inertial, stored.Rotate(Vec3.UnitZ), origin);
                up = CameraLocalDirection(inertial, stored.Rotate(Vec3.UnitY), origin);
            }
            else
            {
                // Rails vessels with no stored attitude: prograde + radial-out. Camera-local +Y
                // was used for up and mixed frames — switching focus onto a second craft then
                // showed its belly because "up" was a camera axis, not the orbit radial.
                forward = PlaceholderForward(world, entry.Vessel, origin);
                up = PlaceholderRadialUp(world, entry.Vessel, origin);
            }

            var gimbalPitch = i == primaryVesselIndex ? primaryGimbalPitchRadians : 0.0;
            var gimbalYaw = i == primaryVesselIndex ? primaryGimbalYawRadians : 0.0;
            var forceSnapshot = i == primaryVesselIndex ? primaryForceSnapshot : null;
            // Plan 632: a craft control has left keeps its wheels as they were drawn (compressed on the ground), not at the model's rest pose.
            var wheelStates = i == primaryVesselIndex ? primaryWheelStatesByInstanceId : wheelStatesOfVessel?.Invoke(i);
            var airflow = SurfaceAirflow(world, entry.Vessel, origin, out var airspeed);
            var sunDir = CameraLocalSunDirection(world, inertial, origin);
            // plan 458: the parts as they are drawn: a spinning rotor's blades turned by its spin angle (the sim keeps them where they were built).
            vessels.Add(BuildVesselSnapshot(i, entry.Vessel.Name, local, forward, up, entry.PartNames,
                renderPartsOfVessel?.Invoke(i) ?? entry.AssemblyParts, gimbalPitch, gimbalYaw, forceSnapshot, wheelStates,
                // Plume = burning THIS step, not merely activated: an activated engine whose
                // section is dry, or one riding away on debris, must not show exhaust.
                i == primaryVesselIndex ? primaryBurningPartIds : burningPartsOfVessel?.Invoke(i), // plan 677: a loaded piece beside it burns too
                parachuteStatesByInstanceId: entry.ParachuteStates,
                deployStatesByInstanceId: entry.DeployStates,
                selectedVariantsByInstanceId: entry.SelectedVariants,
                cameraLocalAirflow: airflow,
                airspeedMetresPerSecond: airspeed,
                cameraLocalSunDirection: sunDir,
                controlSurfaceDeflectionsByInstanceId: i == primaryVesselIndex ? primaryControlSurfaceDeflections : null,
                controlFrame: i == primaryVesselIndex ? primaryControlFrame : null,
                cameraLocalPositionExact: inertial - origin,
                engineModesByInstanceId: entry.EngineModes,
                deployedPartIds: entry.ActivatedPartIds,
                brokenPartIds: entry.BrokenParts,
                servoJointPoses: servoJointPosesOfVessel?.Invoke(i),
                moduleStates: moduleStatesOfVessel?.Invoke(i),
                hiddenModelObjects: hiddenObjectsOfVessel?.Invoke(i)));
        }

        return new RenderFrameSnapshot(frameUt, origin, bodies, vessels);
    }

    /// <summary>
    /// Build one vessel's render snapshot from a bare list of assembly parts — no
    /// <see cref="SimWorld"/> required. Extracted from the <see cref="Capture"/> path
    /// (docs/plans/017-editor-catalogue-and-attach.md Solution §6) so the same
    /// <c>CraftAssemblyPart</c> → <c>RenderVesselSnapshot</c> mapping (assembly→body pose via
    /// <see cref="CraftAssembly.AssemblyToBodyPose"/>) serves both the rails/physics
    /// <see cref="Capture"/> path and a Unity-free editor preview path: <see cref="Capture"/>
    /// itself now calls into this method, so the math lives in exactly one place.
    /// </summary>
    /// <param name="index">Vessel index within the frame.</param>
    /// <param name="name">Vessel display name.</param>
    /// <param name="cameraLocalPosition">
    /// Camera-local position for this vessel. A caller with no camera (e.g. the vessel editor)
    /// passes the default (origin) — there is nothing to project against.
    /// </param>
    /// <param name="cameraLocalForward">
    /// Camera-local forward axis; defaults to the same +Z placeholder <see cref="Capture"/>
    /// uses when attitude is not yet authoritative.
    /// </param>
    /// <param name="cameraLocalUp">
    /// Camera-local up axis; defaults to the same +Y placeholder <see cref="Capture"/> uses.
    /// </param>
    /// <param name="partNames">
    /// Part names for the vessel; when null and <paramref name="assemblyParts"/> is supplied,
    /// derived from the assembly parts' own names.
    /// </param>
    /// <param name="assemblyParts">
    /// Assembly-frame parts (e.g. <c>CraftAssembly.Parts</c> or an
    /// <c>EditorAssemblyDraft.Snapshot()</c> result). Null → probe fallback (no per-part render
    /// data), matching the existing <see cref="Capture"/> behaviour.
    /// </param>
    /// <param name="gimbalPitchRadians">
    /// Last-applied engine gimbal pitch deflection in radians (Block 5 of
    /// docs/plans/024-engine-gimbal-thrust-vectoring-task.md). Defaults to zero.
    /// </param>
    /// <param name="gimbalYawRadians">
    /// Last-applied engine gimbal yaw deflection in radians. Defaults to zero.
    /// </param>
    /// <param name="forceSnapshot">
    /// Per-source force and torque vectors from the most recent physics step (Block 3 of
    /// docs/plans/025-force-vector-overlay-task.md). Null for non-physics vessels or when no
    /// step has been completed.
    /// </param>
    /// <param name="controlSurfaceDeflectionsByInstanceId">
    /// Plan 282: each control surface's live deflection (radians, <see cref="Aero.ControlSurfaceState"/>'s angle-of-attack sense), keyed
    /// by part instance id; a part not in it is at rest.
    /// </param>
    /// <param name="controlFrame">
    /// The vessel's control frame (<see cref="ControlFrames"/>); each part carries its nose, pitch and yaw axes in its own model-root frame (<see cref="PartControlAxes"/>).
    /// </param>
    public static RenderVesselSnapshot BuildVesselSnapshot(
        int index,
        string? name,
        Float3 cameraLocalPosition = default,
        Float3? cameraLocalForward = null,
        Float3? cameraLocalUp = null,
        IReadOnlyList<string>? partNames = null,
        IReadOnlyList<CraftAssemblyPart>? assemblyParts = null,
        double gimbalPitchRadians = 0.0,
        double gimbalYawRadians = 0.0,
        VesselForceSnapshot? forceSnapshot = null,
        IReadOnlyDictionary<string, WheelState>? wheelStatesByInstanceId = null,
        HashSet<string>? activatedPartIds = null,
        bool rebaseToCentreOfMass = true,
        IReadOnlyDictionary<string, Craft.ParachuteState>? parachuteStatesByInstanceId = null,
        IReadOnlyDictionary<string, Craft.DeployState>? deployStatesByInstanceId = null,
        IReadOnlyDictionary<string, string>? selectedVariantsByInstanceId = null,
        Float3? cameraLocalAirflow = null,
        double airspeedMetresPerSecond = 0.0,
        Float3? cameraLocalSunDirection = null,
        IReadOnlyDictionary<string, double>? controlSurfaceDeflectionsByInstanceId = null,
        Quat? controlFrame = null,
        Vec3? cameraLocalPositionExact = null,
        IReadOnlyDictionary<string, bool>? engineModesByInstanceId = null,
        HashSet<string>? deployedPartIds = null,
        IReadOnlyDictionary<string, bool>? brokenPartIds = null,
        IReadOnlyDictionary<string, Pose>? servoJointPoses = null,
        IReadOnlyDictionary<string, double>? moduleStates = null,
        IReadOnlyDictionary<string, string>? hiddenModelObjects = null)
    {
        var forward = cameraLocalForward ?? new Float3(0f, 0f, 1f);
        var up = cameraLocalUp ?? new Float3(0f, 1f, 0f);
        var names = partNames ?? DerivePartNames(assemblyParts);
        var renderParts = BuildRenderParts(assemblyParts, wheelStatesByInstanceId, activatedPartIds, rebaseToCentreOfMass, parachuteStatesByInstanceId, deployStatesByInstanceId, selectedVariantsByInstanceId, controlSurfaceDeflectionsByInstanceId, controlFrame, engineModesByInstanceId, deployedPartIds, brokenPartIds, servoJointPoses, moduleStates, hiddenModelObjects);
        return new RenderVesselSnapshot(
            index, name, cameraLocalPosition, forward, up, names, renderParts,
            gimbalPitchRadians, gimbalYawRadians, forceSnapshot, cameraLocalAirflow, airspeedMetresPerSecond,
            cameraLocalSunDirection, cameraLocalPositionExact);
    }

    private static IReadOnlyList<string>? DerivePartNames(IReadOnlyList<CraftAssemblyPart>? assemblyParts)
    {
        if (assemblyParts is null || assemblyParts.Count == 0)
            return null;

        var names = new List<string>(assemblyParts.Count);
        foreach (var p in assemblyParts)
            names.Add(p.PartName);
        return names;
    }

    public static Vec3 ResolvePrimaryVesselOrigin(SimWorld world, int primaryVesselIndex = 0)
    {
        Guard.ThrowIfNull(world);
        if (world.Vessels.Count == 0)
            return Vec3.Zero;
        var idx = primaryVesselIndex;
        if (idx < 0 || idx >= world.Vessels.Count)
            idx = 0;
        return VesselInertialPosition(world, world.Vessels[idx].Vessel);
    }

    public static Vec3 VesselInertialPosition(SimWorld world, RailsVessel vessel)
    {
        Guard.ThrowIfNull(world);
        Guard.ThrowIfNull(vessel);

        var body = FindBody(world, vessel.DominantBodyId);
        world.BodyPositions.TryGetValue(vessel.DominantBodyId, out var centre);
        var bodyVel = Vec3.Zero;
        if (world.BodyVelocities is not null)
            world.BodyVelocities.TryGetValue(vessel.DominantBodyId, out bodyVel);

        return vessel.InertialState(body.Mu, centre, bodyVel).Position;
    }

    /// <summary>
    /// Map assembly parts to vessel-body-frame render DTOs.
    /// Null assembly → null (probe fallback). Parts are first rebased to sit relative to the
    /// assembly's own centre of mass (still in assembly frame — <see cref="CraftAssembly.ComputeCom"/>
    /// and <see cref="CraftAssembly.RebaseToCentreOfMass"/> both operate before any change of
    /// basis), so the presentation root — what Unity actually rotates — sits at CoM rather than
    /// the craft file's own origin (Block 1, docs/plans/020-vessel-attitude-dynamics.md). Only
    /// then does the mapping apply the assembly→body change of basis.
    /// </summary>
    private sealed class StaticParts
    {
        public IReadOnlyList<CraftAssemblyPart> Rebased = System.Array.Empty<CraftAssemblyPart>();
        public Pose[] BodyPoses = System.Array.Empty<Pose>();
        public bool[] HasChildBelow = System.Array.Empty<bool>();

        /// <summary>Plan 1504: the last part list built from this list and what it was built from (guarded by a lock on this object).</summary>
        public RenderPartsMemo? Memo;
    }

    /// <summary>
    /// Plan 1504: the render parts of a vessel, kept with copies of every per-frame input they were built from. A 600-part craft's part snapshots are a 220 KB
    /// array (the large object heap) built again every frame, and almost none of the inputs change from one frame to the next (a burning stack with no wheel,
    /// chute or surface moving). The kept list is given again when every input is equal by value; the snapshot lists are never edited, so a frame that still holds
    /// the older one holds the same contents.
    /// </summary>
    private sealed class RenderPartsMemo
    {
        private readonly Dictionary<string, WheelState>? _wheels;
        private readonly HashSet<string>? _activated;
        private readonly Dictionary<string, Craft.ParachuteState>? _chutes;
        private readonly Dictionary<string, Craft.DeployState>? _deploys;
        private readonly Dictionary<string, string>? _variants;
        private readonly Dictionary<string, double>? _deflections;
        private readonly Quat? _controlFrame;
        private readonly Dictionary<string, bool>? _modes;
        private readonly HashSet<string>? _deployed;
        private readonly Dictionary<string, bool>? _broken;
        private readonly Dictionary<string, Pose>? _servo;
        private readonly Dictionary<string, double>? _moduleStates;
        private readonly Dictionary<string, string>? _hidden;
        public IReadOnlyList<RenderPartSnapshot> Result { get; }

        public RenderPartsMemo(
            IReadOnlyDictionary<string, WheelState>? wheels, HashSet<string>? activated, IReadOnlyDictionary<string, Craft.ParachuteState>? chutes,
            IReadOnlyDictionary<string, Craft.DeployState>? deploys, IReadOnlyDictionary<string, string>? variants,
            IReadOnlyDictionary<string, double>? deflections, Quat? controlFrame, IReadOnlyDictionary<string, bool>? modes,
            HashSet<string>? deployed, IReadOnlyDictionary<string, bool>? broken, IReadOnlyDictionary<string, Pose>? servo,
            IReadOnlyDictionary<string, double>? moduleStates, IReadOnlyDictionary<string, string>? hiddenModelObjects, IReadOnlyList<RenderPartSnapshot> result)
        {
            _wheels = CopyMap(wheels);
            _activated = CopySet(activated);
            _chutes = CopyMap(chutes);
            _deploys = CopyMap(deploys);
            _variants = CopyMap(variants);
            _deflections = CopyMap(deflections);
            _controlFrame = controlFrame;
            _modes = CopyMap(modes);
            _deployed = CopySet(deployed);
            _broken = CopyMap(broken);
            _servo = CopyMap(servo);
            _moduleStates = CopyMap(moduleStates);
            _hidden = CopyMap(hiddenModelObjects);
            Result = result;
        }

        public bool Matches(
            IReadOnlyDictionary<string, WheelState>? wheels, HashSet<string>? activated, IReadOnlyDictionary<string, Craft.ParachuteState>? chutes,
            IReadOnlyDictionary<string, Craft.DeployState>? deploys, IReadOnlyDictionary<string, string>? variants,
            IReadOnlyDictionary<string, double>? deflections, Quat? controlFrame, IReadOnlyDictionary<string, bool>? modes,
            HashSet<string>? deployed, IReadOnlyDictionary<string, bool>? broken, IReadOnlyDictionary<string, Pose>? servo,
            IReadOnlyDictionary<string, double>? moduleStates, IReadOnlyDictionary<string, string>? hiddenModelObjects) =>
            EqualityComparer<Quat?>.Default.Equals(_controlFrame, controlFrame)
            && SameSet(activated, _activated) && SameSet(deployed, _deployed)
            && SameMap(wheels, _wheels) && SameMap(chutes, _chutes) && SameMap(deploys, _deploys) && SameMap(variants, _variants)
            && SameMap(deflections, _deflections) && SameMap(modes, _modes) && SameMap(broken, _broken) && SameMap(servo, _servo)
            && SameMap(moduleStates, _moduleStates) && SameMap(hiddenModelObjects, _hidden);

        // A missing map and an empty one read the same in the build, so they are one state here.
        private static Dictionary<string, TV>? CopyMap<TV>(IReadOnlyDictionary<string, TV>? source)
        {
            if (source is null || source.Count == 0)
                return null;
            var copy = new Dictionary<string, TV>(source.Count, StringComparer.Ordinal);
            foreach (var pair in source)
                copy[pair.Key] = pair.Value;
            return copy;
        }

        private static HashSet<string>? CopySet(HashSet<string>? source) =>
            source is null || source.Count == 0 ? null : new HashSet<string>(source, StringComparer.Ordinal);

        private static bool SameMap<TV>(IReadOnlyDictionary<string, TV>? now, Dictionary<string, TV>? kept)
        {
            var nowCount = now?.Count ?? 0;
            if (nowCount != (kept?.Count ?? 0))
                return false;
            if (nowCount == 0)
                return true;
            var comparer = EqualityComparer<TV>.Default;
            foreach (var pair in now!)
            {
                if (!kept!.TryGetValue(pair.Key, out var value) || !comparer.Equals(value, pair.Value))
                    return false;
            }
            return true;
        }

        private static bool SameSet(HashSet<string>? now, HashSet<string>? kept)
        {
            var nowCount = now?.Count ?? 0;
            if (nowCount != (kept?.Count ?? 0))
                return false;
            if (nowCount == 0)
                return true;
            foreach (var id in now!)
            {
                if (!kept!.Contains(id))
                    return false;
            }
            return true;
        }
    }

    private sealed class StaticPartsPair
    {
        public StaticParts? Rebased;
        public StaticParts? Raw;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, StaticPartsPair> StaticPartsCache = new();

    private static StaticParts StaticPartsFor(IReadOnlyList<CraftAssemblyPart> assemblyParts, bool rebaseToCentreOfMass)
    {
        var pair = StaticPartsCache.GetOrCreateValue(assemblyParts);
        lock (pair)
        {
            var hit = rebaseToCentreOfMass ? pair.Rebased : pair.Raw;
            if (hit is not null)
                return hit;
            var centreOfMass = rebaseToCentreOfMass ? CraftAssembly.ComputeCom(assemblyParts) : Vec3.Zero;
            var rebased = rebaseToCentreOfMass ? CraftAssembly.RebaseToCentreOfMass(assemblyParts, centreOfMass) : assemblyParts;
            // Parts that have a stack child directly below them (engine shrouds, plan 046 follow-up).
            // Measured in the parent's own frame so a rotated parent still works: a child on the
            // parent's -Y axis (within 5 cm laterally) is mounted underneath; one off to the side is
            // surface-attached and does not count.
            var byId = new Dictionary<string, CraftAssemblyPart>(rebased.Count, StringComparer.Ordinal);
            foreach (var p in rebased)
                byId[p.PartInstanceId] = p;
            var hasChildBelow = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in rebased)
            {
                if (c.ParentInstanceId is not { } pid || !byId.TryGetValue(pid, out var parentPart))
                    continue;
                var local = parentPart.LocalPose.Rotation.Inverse.Rotate(c.LocalPose.Position - parentPart.LocalPose.Position);
                if (local.Y < -1e-3 && local.X * local.X + local.Z * local.Z < 0.05 * 0.05)
                    hasChildBelow.Add(pid);
            }
            var poses = new Pose[rebased.Count];
            var below = new bool[rebased.Count];
            for (var i = 0; i < rebased.Count; i++)
            {
                poses[i] = CraftAssembly.AssemblyToBodyPose(rebased[i].LocalPose);
                below[i] = hasChildBelow.Contains(rebased[i].PartInstanceId);
            }
            var made = new StaticParts { Rebased = rebased, BodyPoses = poses, HasChildBelow = below };
            if (rebaseToCentreOfMass)
                pair.Rebased = made;
            else
                pair.Raw = made;
            return made;
        }
    }

    private static IReadOnlyList<RenderPartSnapshot>? BuildRenderParts(
        IReadOnlyList<CraftAssemblyPart>? assemblyParts,
        IReadOnlyDictionary<string, WheelState>? wheelStatesByInstanceId = null,
        HashSet<string>? activatedPartIds = null,
        bool rebaseToCentreOfMass = true,
        IReadOnlyDictionary<string, Craft.ParachuteState>? parachuteStatesByInstanceId = null,
        IReadOnlyDictionary<string, Craft.DeployState>? deployStatesByInstanceId = null,
        IReadOnlyDictionary<string, string>? selectedVariantsByInstanceId = null,
        IReadOnlyDictionary<string, double>? controlSurfaceDeflectionsByInstanceId = null,
        Quat? controlFrame = null,
        IReadOnlyDictionary<string, bool>? engineModesByInstanceId = null,
        HashSet<string>? deployedPartIds = null,
        IReadOnlyDictionary<string, bool>? brokenPartIds = null,
        IReadOnlyDictionary<string, Pose>? servoJointPoses = null,
        IReadOnlyDictionary<string, double>? moduleStates = null,
        IReadOnlyDictionary<string, string>? hiddenModelObjects = null)
    {
        if (assemblyParts is null || assemblyParts.Count == 0)
        {
            return null;
        }

        // Plan 401: what depends on the part list alone (the rebased list, the body-frame poses, which parts have a stack child below) is
        // built once per list; a part list is replaced, never edited, when the craft changes.
        var cached = StaticPartsFor(assemblyParts, rebaseToCentreOfMass);
        var rebased = cached.Rebased;
        var bodyPoses = cached.BodyPoses;
        var hasChildBelowAt = cached.HasChildBelow;

        lock (cached)
        {
            if (cached.Memo is { } memo && memo.Matches(
                    wheelStatesByInstanceId, activatedPartIds, parachuteStatesByInstanceId, deployStatesByInstanceId, selectedVariantsByInstanceId,
                    controlSurfaceDeflectionsByInstanceId, controlFrame, engineModesByInstanceId, deployedPartIds, brokenPartIds, servoJointPoses, moduleStates, hiddenModelObjects))
                return memo.Result;
        }

        // The control axes in the assembly frame (plan 282): the control frame's nose, pitch (+X) and yaw (+Y) axes, through the craft-file reflection.
        var forwardAssembly = Vec3.Zero;
        var pitchAssembly = Vec3.Zero;
        var yawAssembly = Vec3.Zero;
        if (controlFrame is { } k)
        {
            forwardAssembly = CraftAssembly.BodyToAssemblyPosition(k.Rotate(Vec3.UnitZ));
            pitchAssembly = CraftAssembly.BodyToAssemblyPosition(k.Rotate(Vec3.UnitX));
            yawAssembly = CraftAssembly.BodyToAssemblyPosition(k.Rotate(Vec3.UnitY));
        }

        var render = new List<RenderPartSnapshot>(rebased.Count);
        for (var i = 0; i < rebased.Count; i++)
        {
            var p = rebased[i];
            var bodyPose = bodyPoses[i];

            var steering = 0.0;
            var spin = 0.0;
            var compression = 0.0;
            if (wheelStatesByInstanceId != null
                && wheelStatesByInstanceId.TryGetValue(p.PartInstanceId, out var wheelState))
            {
                steering = wheelState.SteeringAngleRadians;
                spin = wheelState.SpinAngleRadians;
                compression = wheelState.CompressionMetres;
            }

            // Plan 046 Phase C: per-part engine running flag for exhaust plumes.
            // A part is "running" when it is in the caller's burning set for this frame.
            var engineRunning = activatedPartIds is not null
                && activatedPartIds.Contains(p.PartInstanceId);

            Craft.ParachuteState? chute = null;
            if (parachuteStatesByInstanceId != null
                && parachuteStatesByInstanceId.TryGetValue(p.PartInstanceId, out var chuteState))
                chute = chuteState;

            // Plan 074 Block C: deploy fraction for animated deployables.
            double? deployFraction = null;
            if (deployStatesByInstanceId != null
                && deployStatesByInstanceId.TryGetValue(p.PartInstanceId, out var deployState))
                deployFraction = deployState.FractionTowardExtended;

            // Plan 697: a held asteroid has no model; the head draws its rock from the seed and the class radius.
            var rockSeed = -1;
            var rockRadius = 0.0;
            if (string.Equals(p.PartName, Periapsis.Sim.SpaceObjects.SpaceObjectRules.PartName, StringComparison.Ordinal)
                && Periapsis.Sim.SpaceObjects.HeldAsteroid.TryRead(p, out var heldRock))
            {
                rockSeed = heldRock.Seed;
                rockRadius = heldRock.RadiusMetres;
            }

            render.Add(new RenderPartSnapshot(p.PartName, bodyPose.Position, bodyPose.Rotation,
                steering, spin, compression, engineRunning, hasChildBelowAt[i], chute,
                p.PartInstanceId, deployFraction,
                selectedVariantsByInstanceId != null && selectedVariantsByInstanceId.TryGetValue(p.PartInstanceId, out var variantName)
                    ? variantName : null,
                p.LinkedMesh,
                controlSurfaceDeflectionsByInstanceId != null
                && controlSurfaceDeflectionsByInstanceId.TryGetValue(p.PartInstanceId, out var surfaceDeflection)
                    ? surfaceDeflection : 0.0,
                controlFrame is not null
                    ? new PartControlAxes(
                        p.LocalPose.Rotation.Inverse.Rotate(forwardAssembly),
                        p.LocalPose.Rotation.Inverse.Rotate(pitchAssembly),
                        p.LocalPose.Rotation.Inverse.Rotate(yawAssembly))
                    : default,
                p.Flag, p.FlagShown ?? true, p.FlagMirrored ?? false,
                engineModesByInstanceId is not null && engineModesByInstanceId.TryGetValue(p.PartInstanceId, out var secondaryMode) && secondaryMode,
                p.Fairing,
                p.Fairing is not null && deployedPartIds is not null && deployedPartIds.Contains(p.PartInstanceId),
                brokenPartIds is not null && brokenPartIds.TryGetValue(p.PartInstanceId, out var isBroken) && isBroken,
                servoJointPoses is not null && servoJointPoses.TryGetValue(p.PartInstanceId, out var servoJoint) ? servoJoint : null,
                p.MirrorAxis,
                Periapsis.Data.Parts.B9PartSwitch.ChoicesOf(p.KeptModules),
                rockSeed, rockRadius, p.ShroudHidden ?? false, p.CradleReleased ?? false, p.CradleOnly ?? false,
                moduleStates is not null && moduleStates.TryGetValue(p.PartInstanceId, out var moduleState) ? moduleState : 0.0,
                p.JettisonedObjects, p.JettisonOnly,
                hiddenModelObjects is not null && hiddenModelObjects.TryGetValue(p.PartInstanceId, out var hiddenObjects) ? hiddenObjects : null,
                p.ModelScale, p.EngineThrustFactor));
        }
        var made = new RenderPartsMemo(
            wheelStatesByInstanceId, activatedPartIds, parachuteStatesByInstanceId, deployStatesByInstanceId, selectedVariantsByInstanceId,
            controlSurfaceDeflectionsByInstanceId, controlFrame, engineModesByInstanceId, deployedPartIds, brokenPartIds, servoJointPoses, moduleStates, hiddenModelObjects, render);
        lock (cached)
            cached.Memo = made;
        return render;
    }

    private static Float3 PlaceholderRadialUp(SimWorld world, RailsVessel vessel, Vec3 origin)
    {
        world.BodyPositions.TryGetValue(vessel.DominantBodyId, out var centre);
        var inertial = VesselInertialPosition(world, vessel);
        var radial = inertial - centre;
        if (radial.SqrMagnitude < 1e-12)
            return new Float3(0f, 1f, 0f);
        return CameraLocalDirection(inertial, radial, origin);
    }

    /// <summary>
    /// Plan 054: direction the air moves past the vessel relative to the rotating surface
    /// (minus the surface-relative velocity), camera-local. Null when the vessel is at rest
    /// relative to the surface.
    /// </summary>
    private static Float3? SurfaceAirflow(SimWorld world, RailsVessel vessel, Vec3 origin, out double airspeed)
    {
        airspeed = 0.0;
        var body = FindBody(world, vessel.DominantBodyId);
        world.BodyPositions.TryGetValue(vessel.DominantBodyId, out var centre);
        var bodyVel = Vec3.Zero;
        if (world.BodyVelocities is not null)
            world.BodyVelocities.TryGetValue(vessel.DominantBodyId, out bodyVel);

        var st = vessel.InertialState(body.Mu, centre, bodyVel);
        var relative = st.Position - centre;
        var surfaceVelocity = st.Velocity - bodyVel - Frames.BodyFixedFrame.SurfaceVelocity(relative, body.RotationPeriod);
        airspeed = surfaceVelocity.Magnitude;
        if (airspeed < 1e-6)
            return null;
        return CameraLocalDirection(st.Position, -surfaceVelocity, origin);
    }

    private static Float3 PlaceholderForward(SimWorld world, RailsVessel vessel, Vec3 origin)
    {
        var body = FindBody(world, vessel.DominantBodyId);
        world.BodyPositions.TryGetValue(vessel.DominantBodyId, out var centre);
        var bodyVel = Vec3.Zero;
        if (world.BodyVelocities is not null)
            world.BodyVelocities.TryGetValue(vessel.DominantBodyId, out bodyVel);

        var st = vessel.InertialState(body.Mu, centre, bodyVel);
        var v = st.Velocity;
        if (v.SqrMagnitude < 1e-12)
            return new Float3(0f, 0f, 1f);

        return CameraLocalDirection(st.Position, v, origin);
    }

    /// <summary>
    /// Plan 074: camera-local unit direction from a vessel toward the sun (the root body, as
    /// <c>ElectricalSystem.ComputeSunDirectionBodyFrame</c> identifies it), or null when there is
    /// no sun or the vessel sits at its centre.
    /// </summary>
    public static Float3? CameraLocalSunDirection(SimWorld world, Vec3 vesselInertial, Vec3 origin)
    {
        var bodies = world.Bodies;
        for (var bodyIndex = 0; bodyIndex < bodies.Count; bodyIndex++)
        {
            var body = bodies[bodyIndex];
            if (body.ParentId is not null)
                continue;
            if (!world.BodyPositions.TryGetValue(body.Id, out var sunPos))
                return null;
            var toSun = sunPos - vesselInertial;
            if (toSun.SqrMagnitude < 1e-12)
                return null;
            return CameraLocalDirection(vesselInertial, toSun, origin);
        }
        return null;
    }

    private static Float3 CameraLocalDirection(Vec3 worldPosition, Vec3 worldDirection, Vec3 origin)
    {
        if (worldDirection.SqrMagnitude < 1e-12)
            return new Float3(0f, 0f, 1f);

        // Project a unit tip relative to origin so the direction is in camera-local space.
        var tip = CameraProjection.ProjectToCameraLocal(worldPosition + worldDirection.Normalized, origin);
        var basePos = CameraProjection.ProjectToCameraLocal(worldPosition, origin);
        var d = tip - basePos;
        var mag = d.Magnitude;
        if (mag < 1e-8f)
            return new Float3(0f, 0f, 1f);
        return new Float3(d.X / mag, d.Y / mag, d.Z / mag);
    }

    private static Bodies.BodyRecord FindBody(SimWorld world, int id)
    {
        var bodies = world.Bodies;
        for (var i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].Id == id)
                return bodies[i];
        }

        throw new InvalidOperationException($"Body id {id} not in world catalogue.");
    }
}
