// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// One celestial body in a camera-local presentation frame (docs/10 §1.1).
/// No engine types.
/// </summary>
public readonly struct RenderBodySnapshot
{
    public RenderBodySnapshot(int id, string? name, Float3 cameraLocalPosition, float radiusMetres, double rotationAngle = 0.0, Vec3? cameraLocalPositionExact = null)
    {
        _exact = cameraLocalPositionExact;
        Id = id;
        Name = name;
        CameraLocalPosition = cameraLocalPosition;
        RadiusMetres = radiusMetres;
        RotationAngle = rotationAngle;
    }

    public int Id { get; }
    public string? Name { get; }

    /// <summary>float32 position relative to the frame camera origin.</summary>
    public Float3 CameraLocalPosition { get; }

    private readonly Vec3? _exact;

    /// <summary>
    /// Plan 300: the same position as <see cref="CameraLocalPosition"/> before the float32 rounding (<c>world - origin</c> in float64). A head that renders
    /// in double precision reads this; Unity keeps <see cref="CameraLocalPosition"/>. A snapshot built without it (a test fixture) widens the float.
    /// </summary>
    public Vec3 CameraLocalPositionExact => _exact ?? new Vec3(CameraLocalPosition.X, CameraLocalPosition.Y, CameraLocalPosition.Z);

    /// <summary>
    /// Equatorial radius in metres when known; 0 if unknown.
    /// Presentation may apply a log/clamp scale for display.
    /// </summary>
    public float RadiusMetres { get; }

    /// <summary>
    /// Body rotation angle (radians) around the polar axis at the snapshot's UT.
    /// 0 when rotation is not defined for this body. Stored as double so callers can use it
    /// without precision loss — see plan 041.
    /// </summary>
    public double RotationAngle { get; }

    /// <summary>Plan 1641: <see cref="Periapsis.Sim.Bodies.BodyRecord.MapColour"/> (a planet pack's body), or null.</summary>
    public double[]? MapColour { get; init; }

    /// <summary>Plan 1645: <see cref="Periapsis.Sim.Bodies.BodyRecord.DisplayName"/>, or null.</summary>
    public string? DisplayName { get; init; }
}

/// <summary>
/// The vessel's control axes in one part's model-root frame (plan 282): the axes a part pose rule that works in the vessel's own directions needs, carried through the
/// part's rotation and the craft-file reflection (<c>q^-1 * BodyToAssemblyPosition(K * axis)</c>). Zero vectors when the snapshot carries none.
/// </summary>
/// <param name="Forward">The control frame's nose: the direction the air arrives from in forward flight (a control surface's flow).</param>
/// <param name="Pitch">The control frame's pitch axis (+X): what a gimbal's pitch deflection turns about.</param>
/// <param name="Yaw">The control frame's yaw axis (+Y): what a gimbal's yaw deflection turns about.</param>
public readonly record struct PartControlAxes(Vec3 Forward, Vec3 Pitch, Vec3 Yaw);

/// <summary>
/// One part in a vessel-body-local render frame (vessel-body axes: +Z forward, +Y up).
/// Position is in metres from the vessel origin (first part at local origin after rebase).
/// Orientation is the part's own rotation in the vessel body frame.
/// </summary>
public readonly struct RenderPartSnapshot
{
    public RenderPartSnapshot(
        string partName,
        Vec3 vesselBodyLocalPosition,
        Quat vesselBodyLocalRotation,
        double wheelSteeringAngleRadians = 0.0,
        double wheelSpinAngleRadians = 0.0,
        double wheelCompressionMetres = 0.0,
        bool engineRunning = false,
        bool hasStackChildBelow = false,
        Craft.ParachuteState? parachute = null,
        string? partInstanceId = null,
        double? deployFraction = null,
        string? variantName = null,
        Craft.LinkedMeshAttachment? linkedMesh = null,
        double controlSurfaceDeflectionRadians = 0.0,
        PartControlAxes controlAxes = default,
        string? flagUrl = null,
        bool flagShown = true,
        bool flagMirrored = false,
        bool engineSecondaryMode = false,
        Periapsis.Data.Craft.FairingShell? fairing = null,
        bool fairingDeployed = false,
        bool broken = false,
        Pose? servoJoint = null,
        int mirrorAxis = -1,
        IReadOnlyDictionary<string, string>? b9Choices = null,
        int rockSeed = -1,
        double rockRadiusMetres = 0.0,
        bool shroudHidden = false,
        bool cradleReleased = false,
        bool cradleOnly = false,
        double moduleState = 0.0,
        string? jettisonedObjects = null,
        string? jettisonOnly = null,
        string? hiddenModelObjects = null,
        double modelScale = 1.0,
        double engineThrustFactor = 1.0)
    {
        ModelScale = modelScale;
        EngineThrustFactor = engineThrustFactor;
        HiddenModelObjects = hiddenModelObjects;
        JettisonedObjects = jettisonedObjects;
        JettisonOnly = jettisonOnly;
        ModuleState = moduleState;
        CradleReleased = cradleReleased;
        CradleOnly = cradleOnly;
        ShroudHidden = shroudHidden;
        RockSeed = rockSeed;
        RockRadiusMetres = rockRadiusMetres;
        B9Choices = b9Choices;
        MirrorAxis = mirrorAxis;
        ServoJoint = servoJoint;
        Broken = broken;
        Fairing = fairing;
        FairingDeployed = fairingDeployed;
        EngineSecondaryMode = engineSecondaryMode;
        FlagUrl = flagUrl;
        FlagShown = flagShown;
        FlagMirrored = flagMirrored;
        ControlSurfaceDeflectionRadians = controlSurfaceDeflectionRadians;
        ControlAxes = controlAxes;
        LinkedMesh = linkedMesh;
        Parachute = parachute;
        PartName = partName;
        PartInstanceId = partInstanceId;
        VesselBodyLocalPosition = vesselBodyLocalPosition;
        VesselBodyLocalRotation = vesselBodyLocalRotation;
        WheelSteeringAngleRadians = wheelSteeringAngleRadians;
        WheelSpinAngleRadians = wheelSpinAngleRadians;
        WheelCompressionMetres = wheelCompressionMetres;
        EngineRunning = engineRunning;
        HasStackChildBelow = hasStackChildBelow;
        DeployFraction = deployFraction;
        VariantName = variantName;
    }

    /// <summary>
    /// True when another part is stack-attached directly beneath this one in the part tree: a
    /// child whose origin lies on this part's own stack axis, below it. Drives engine shroud
    /// visibility (shown only when something is mounted underneath, as in the editor). Surface
    /// children off to the side, such as radial decouplers, do not count.
    /// </summary>
    public bool HasStackChildBelow { get; }

    /// <summary>Plan 930: the player hid the part's shroud (its Shroud switch), so the head draws none whatever is mounted under it.</summary>
    public bool ShroudHidden { get; }

    /// <summary>Plan 1070: the part's cradle left as a debris vessel of its own, so the model's cradle object is not drawn on it.</summary>
    public bool CradleReleased { get; }

    /// <summary>Plan 1070: this part is that released cradle (the debris vessel's one part): the head draws only the model object the part's cradle names.</summary>
    public bool CradleOnly { get; }

    /// <summary>Plan 1534: comma separated names of the model objects a module of the part let go of as a debris vessel; the head does not draw them. Null: none.</summary>
    public string? JettisonedObjects { get; }

    /// <summary>
    /// Plan 1763: comma separated names of the model objects a module of the part changed from the model file: a name alone is one it turned off (the head does not
    /// draw it), a name with a leading <c>+</c> one it turned on (the head draws it). Null: none.
    /// </summary>
    public string? HiddenModelObjects { get; }

    /// <summary>
    /// Plan 2168: the factor the part's model is drawn at against the stock size (<see cref="Periapsis.Sim.Craft.CraftAssemblyPart.ModelScale"/>: a DLL module's rescale, TweakScale);
    /// 1 for a part no module resized. The head scales the part's model by it, as the editor does.
    /// </summary>
    public double ModelScale { get; }

    /// <summary>
    /// Plan 2184: the part's engine thrust factor (<see cref="Periapsis.Sim.Craft.CraftAssemblyPart.EngineThrustFactor"/>: a DLL module's rescale of a stock engine's thrust); 1 for a
    /// part no module resized. The head sizes the engine's plume (its length and width follow the thrust) by it.
    /// </summary>
    public double EngineThrustFactor { get; }

    /// <summary>Plan 1534: this part is the released objects (the debris vessel's one part): the head draws only the objects named here (comma separated). Null: a whole part.</summary>
    public string? JettisonOnly { get; }

    /// <summary>Plan 697: for a held asteroid (a part the craft carries, docs/41 §9) the seed its shape is made from; -1 for any other part. The head draws the rock, which has no model file.</summary>
    public int RockSeed { get; }

    /// <summary>Plan 697: for a held asteroid, its radius in metres (its class's); 0 for any other part.</summary>
    public double RockRadiusMetres { get; }

    /// <summary>Plan 678: the B9 part switch subtypes this part is set to (module id to the saved <c>currentSubtype</c>), or null for the defaults. Decides which model objects the head shows.</summary>
    public IReadOnlyDictionary<string, string>? B9Choices { get; }

    /// <summary>Plan 638: the part's own axis (0 to 2) its drawn model is negated along before the part's rotation turns it (a Radial twin is a true reflection); -1 for a part that is not flipped.</summary>
    public int MirrorAxis { get; }

    /// <summary>Plan 430: the part is a broken landing leg, wheel or solar panel; the head hides it until an engineer repairs it.</summary>
    public bool Broken { get; }

    /// <summary>
    /// Plan 432: for a hinge, piston or rotation servo, the pose of its own moving node (the model's servo transform, <c>TopJoint</c>) relative to the part frame, in the part's model axes
    /// (<see cref="Periapsis.Sim.Robotics.ServoPose.JointLocal"/>): identity at the pose the model is drawn in. Null for any other part.
    /// </summary>
    public Pose? ServoJoint { get; }

    /// <summary>A payload fairing part's shell profile (plan 378: the craft's cross-sections, panel count and ejection force), or null for any other part. The head draws the panels from it.</summary>
    public Periapsis.Data.Craft.FairingShell? Fairing { get; }

    /// <summary>True once the fairing has deployed (staged or its part action): the panels have left and the shell is gone. False for a closed shell and for any other part.</summary>
    public bool FairingDeployed { get; }

    /// <summary>The flag url this part draws on its flag decal (plan 350: the part's own, else the craft's <c>missionFlag</c>), or null for the agency flag.</summary>
    public string? FlagUrl { get; }

    /// <summary>Whether this part's flag decal is shown (<c>flagDisplayed</c>, plan 350).</summary>
    public bool FlagShown { get; }

    /// <summary>Whether this part's flag decal is drawn mirrored (<c>isMirrored</c>, plan 350).</summary>
    public bool FlagMirrored { get; }

    public string PartName { get; }

    /// <summary>Part instance id (plan 072), or null when unavailable.</summary>
    public string? PartInstanceId { get; }

    public Vec3 VesselBodyLocalPosition { get; }
    public Quat VesselBodyLocalRotation { get; }

    /// <summary>
    /// This part's own live wheel state (plan 039e), zero for a non-wheel part. Per-part, unlike
    /// <see cref="RenderVesselSnapshot.GimbalPitchRadians"/>/<see cref="RenderVesselSnapshot.GimbalYawRadians"/>,
    /// because a vessel's wheels genuinely differ from each other (steering angle, spin phase,
    /// suspension compression), where the project's existing gimbal scalars are a single
    /// vessel-wide value applied to every gimbal transform alike.
    /// </summary>
    public double WheelSteeringAngleRadians { get; }

    /// <summary>This part's own live wheel spin angle, radians. Zero for a non-wheel part.</summary>
    public double WheelSpinAngleRadians { get; }

    /// <summary>This part's own live suspension compression, metres. Zero for a non-wheel part.</summary>
    public double WheelCompressionMetres { get; }

    /// <summary>
    /// True when this part is an activated engine that is currently firing (plan 046 Phase C).
    /// The renderer uses this to control per-part exhaust plumes — only activated engines with
    /// fuel show exhaust, regardless of vessel-wide throttle.
    /// </summary>
    public bool EngineRunning { get; }

    /// <summary>Plan 357: a dual-mode engine runs its secondary mode (closed-cycle on the RAPIER); false for the primary mode and for a part with one mode.</summary>
    public bool EngineSecondaryMode { get; }

    /// <summary>
    /// Plan 1403: the part's module-state animation position 0..1 as the sim integrated it (a deployable engine's shroud clip: 0 closed, 1 open; the engines fire from the module's wait position).
    /// 0 for a part with no such module. A head passes it to <c>GlowInputs.ModuleState</c>.
    /// </summary>
    public double ModuleState { get; }

    /// <summary>
    /// This part's parachute state (plan 054), or null when the part has no chute or the vessel
    /// carries no chute states. Drives the canopy presenter.
    /// </summary>
    public Craft.ParachuteState? Parachute { get; }

    /// <summary>
    /// This part's deploy fraction toward extended (plan 074 Block C), or null when the part is
    /// not deployable. 0 = fully retracted, 1 = fully extended. Drives the deploy animation
    /// presenter. Filled by <see cref="SimPresentationAdapter"/> from the vessel's deploy states
    /// with 072c's defaults (legs and gear extended, panels and antennas retracted).
    /// </summary>
    public double? DeployFraction { get; }

    /// <summary>
    /// The part variant this part was built in (plan 209), or null for a part with none. Drives which of the model's child
    /// objects the renderer shows (<c>PartVariantsData</c> <c>GAMEOBJECTS</c>).
    /// </summary>
    public string? VariantName { get; }

    /// <summary>
    /// Where this fuel line or strut reaches (plan 237), in the part's own local frame, or null for any other part
    /// (and for a line not yet linked in the editor, which keeps the model's rest pose).
    /// </summary>
    public Craft.LinkedMeshAttachment? LinkedMesh { get; }

    /// <summary>
    /// This control surface's live deflection, radians (plan 282), in the angle-of-attack sense the aero sampler uses
    /// (<see cref="Aero.ControlSurfaceState"/>): positive moves the trailing edge toward the surface's lift normal, so the
    /// lift change and the picture agree. Already includes the control law's roll/pitch/yaw mixing and the surface's side, so
    /// a mirror pair of ailerons carries opposite signs for roll. Zero for a part that is not a control surface.
    /// <see cref="PartPoseRules.ControlSurface"/> turns it into the hinge rotation.
    /// </summary>
    public double ControlSurfaceDeflectionRadians { get; }

    /// <summary>The vessel's control axes in this part's model-root frame (plan 282); zero when the snapshot carries none.</summary>
    public PartControlAxes ControlAxes { get; }

    /// <summary>The vessel's forward direction in this part's model-root frame: which way the air arrives from, so which way a surface turns for a positive deflection.</summary>
    public Vec3 ControlSurfaceForwardPart => ControlAxes.Forward;
}

/// <summary>
/// One vessel in a camera-local presentation frame.
/// Orientation is a presentation placeholder (identity in body-inertial when unknown).
/// </summary>
public readonly struct RenderVesselSnapshot
{
    public RenderVesselSnapshot(
        int index,
        string? name,
        Float3 cameraLocalPosition,
        Float3 cameraLocalForward,
        Float3 cameraLocalUp,
        IReadOnlyList<string>? partNames = null,
        IReadOnlyList<RenderPartSnapshot>? parts = null,
        double gimbalPitchRadians = 0.0,
        double gimbalYawRadians = 0.0,
        VesselForceSnapshot? forceSnapshot = null,
        Float3? cameraLocalAirflow = null,
        double airspeedMetresPerSecond = 0.0,
        Float3? cameraLocalSunDirection = null,
        Vec3? cameraLocalPositionExact = null)
    {
        _exact = cameraLocalPositionExact;
        CameraLocalAirflow = cameraLocalAirflow;
        AirspeedMetresPerSecond = airspeedMetresPerSecond;
        Index = index;
        Name = name;
        CameraLocalPosition = cameraLocalPosition;
        CameraLocalForward = cameraLocalForward;
        CameraLocalUp = cameraLocalUp;
        PartNames = partNames;
        Parts = parts;
        GimbalPitchRadians = gimbalPitchRadians;
        GimbalYawRadians = gimbalYawRadians;
        ForceSnapshot = forceSnapshot;
        CameraLocalSunDirection = cameraLocalSunDirection;
    }

    public int Index { get; }
    public string? Name { get; }
    public Float3 CameraLocalPosition { get; }

    private readonly Vec3? _exact;

    /// <summary>Plan 300: <see cref="CameraLocalPosition"/> before the float32 rounding (see <see cref="RenderBodySnapshot.CameraLocalPositionExact"/>).</summary>
    public Vec3 CameraLocalPositionExact => _exact ?? new Vec3(CameraLocalPosition.X, CameraLocalPosition.Y, CameraLocalPosition.Z);

    /// <summary>Camera-local unit forward (placeholder prograde or +Z).</summary>
    public Float3 CameraLocalForward { get; }

    /// <summary>Camera-local unit up (placeholder +Y when attitude not modelled).</summary>
    public Float3 CameraLocalUp { get; }

    /// <summary>Part names for this vessel; null when unknown (e.g. probe fallback).</summary>
    public IReadOnlyList<string>? PartNames { get; }

    /// <summary>
    /// Per-part vessel-body-local poses (name + position + orientation).
    /// Null when no assembly was supplied (probe fallback). Empty list is not used —
    /// null means "no assembly data", a populated list means "draw these parts".
    /// </summary>
    public IReadOnlyList<RenderPartSnapshot>? Parts { get; }

    /// <summary>
    /// Last-applied engine gimbal deflection pitch, in radians (Block 5 of
    /// docs/plans/024-engine-gimbal-thrust-vectoring-task.md). Zero when no gimbal is active.
    /// </summary>
    public double GimbalPitchRadians { get; }

    /// <summary>
    /// Last-applied engine gimbal deflection yaw, in radians. Zero when no gimbal is active.
    /// </summary>
    public double GimbalYawRadians { get; }

    /// <summary>
    /// Per-source force and torque vectors from the most recent physics step (Block 3 of
    /// docs/plans/025-force-vector-overlay-task.md). Null when no physics step has been completed
    /// or when the vessel is on rails. Frames are documented on the snapshot type itself.
    /// </summary>
    public VesselForceSnapshot? ForceSnapshot { get; }

    /// <summary>
    /// Unit direction the surface-relative air moves past the vessel (minus the surface-relative
    /// velocity), camera-local (plan 054). Null when unknown. A deployed canopy trails along it.
    /// </summary>
    public Float3? CameraLocalAirflow { get; }

    /// <summary>Surface-relative speed, m/s, that <see cref="CameraLocalAirflow"/> came from.</summary>
    public double AirspeedMetresPerSecond { get; }

    /// <summary>
    /// Camera-local unit direction toward the sun (plan 074 Block D). Null when unknown.
    /// Used by deploy-animation presenters for sun tracking on panels and radiators.
    /// </summary>
    public Float3? CameraLocalSunDirection { get; }
}

/// <summary>
/// Full sim→render snapshot for one tick (docs/10 §1.1, ADR-001).
/// Camera origin is float64 world (inertial); all render positions are float32 local.
/// </summary>
public sealed class RenderFrameSnapshot
{
    public RenderFrameSnapshot(
        double universalTime,
        Vec3 cameraOriginInertial,
        IReadOnlyList<RenderBodySnapshot> bodies,
        IReadOnlyList<RenderVesselSnapshot> vessels)
    {
        UniversalTime = universalTime;
        CameraOriginInertial = cameraOriginInertial;
        Bodies = bodies ?? throw new ArgumentNullException(nameof(bodies));
        Vessels = vessels ?? throw new ArgumentNullException(nameof(vessels));
    }

    public double UniversalTime { get; }
    public Vec3 CameraOriginInertial { get; }
    public IReadOnlyList<RenderBodySnapshot> Bodies { get; }
    public IReadOnlyList<RenderVesselSnapshot> Vessels { get; }
}
