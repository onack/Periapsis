// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Sim.Curves;

namespace Periapsis.Data.Physics;

/// <summary>
/// One named lifting-surface curve set from <c>LIFTING_SURFACE_CURVES</c> (docs/09
/// -simulation-core.md §1.4.3): a <c>LIFTING_SURFACE</c> node keyed by its <c>name</c> pair, holding
/// four child curve nodes. Confirmed directly against the reference install's <c>Physics.cfg</c>
/// (not inferred from the plan text): each <c>LIFTING_SURFACE</c> node has a flat <c>name = ...</c>
/// pair followed by four child curve nodes named <c>lift</c>, <c>liftMach</c>, <c>drag</c>,
/// <c>dragMach</c> — no further nesting.
/// </summary>
public sealed class LiftingSurfaceCurveSet
{
    public LiftingSurfaceCurveSet(
        string name,
        IReadOnlyList<Keyframe> lift,
        IReadOnlyList<Keyframe> liftMach,
        IReadOnlyList<Keyframe> drag,
        IReadOnlyList<Keyframe> dragMach)
    {
        Guard.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Lift = lift ?? throw new ArgumentNullException(nameof(lift));
        LiftMach = liftMach ?? throw new ArgumentNullException(nameof(liftMach));
        Drag = drag ?? throw new ArgumentNullException(nameof(drag));
        DragMach = dragMach ?? throw new ArgumentNullException(nameof(dragMach));
    }

    /// <summary>One of <c>Default</c>, <c>BodyLift</c>, <c>CapsuleBottom</c>, <c>SpeedBrake</c> in the
    /// reference install (docs/09 §1.4.3); a loader must not assume this closed set for mods.</summary>
    public string Name { get; }

    /// <summary>Converts Sin(AoA) into a lift coefficient (Cl); shipped-comment role summary.</summary>
    public IReadOnlyList<Keyframe> Lift { get; }

    /// <summary>Converts mach number into a multiplier to Cl.</summary>
    public IReadOnlyList<Keyframe> LiftMach { get; }

    /// <summary>Converts Sin(AoA) into a drag coefficient (Cd).</summary>
    public IReadOnlyList<Keyframe> Drag { get; }

    /// <summary>Converts mach number into a multiplier to Cd.</summary>
    public IReadOnlyList<Keyframe> DragMach { get; }
}

/// <summary>
/// Parsed <c>Physics.cfg</c> (docs/09-simulation-core.md §1.4). Global aero scalars are plain
/// top-level <c>key = value</c> pairs at file scope — not nested in any node — confirmed directly
/// against the reference install's <c>Physics.cfg</c>. The seven <c>DRAG_*</c> nodes are likewise
/// top-level nodes, each holding <c>key = mach value inTangent outTangent</c> lines (always 4-field
/// in the reference file; §1.4.2 documents the roles). <c>LIFTING_SURFACE_CURVES</c> is a single
/// top-level node containing exactly four <c>LIFTING_SURFACE</c> child nodes (§1.4.3).
/// </summary>
public sealed class PhysicsConfig
{
    public const string DragTipNode = "DRAG_TIP";
    public const string DragSurfaceNode = "DRAG_SURFACE";
    public const string DragTailNode = "DRAG_TAIL";
    public const string DragMultiplierNode = "DRAG_MULTIPLIER";
    public const string DragCdNode = "DRAG_CD";
    public const string DragCdPowerNode = "DRAG_CD_POWER";
    public const string DragPseudoReynoldsNode = "DRAG_PSEUDOREYNOLDS";
    public const string LiftingSurfaceCurvesNode = "LIFTING_SURFACE_CURVES";
    public const string LiftingSurfaceNode = "LIFTING_SURFACE";

    public PhysicsConfig(
        double dragMultiplier,
        double dragCubeMultiplier,
        double angularDragMultiplier,
        double liftMultiplier,
        double liftDragMultiplier,
        double bodyLiftMultiplier,
        double partRBMassMin,
        IReadOnlyList<Keyframe> dragTip,
        IReadOnlyList<Keyframe> dragSurface,
        IReadOnlyList<Keyframe> dragTail,
        IReadOnlyList<Keyframe> dragMultiplierCurve,
        IReadOnlyList<Keyframe> dragCd,
        IReadOnlyList<Keyframe> dragCdPower,
        IReadOnlyList<Keyframe> dragPseudoReynolds,
        IReadOnlyDictionary<string, LiftingSurfaceCurveSet> liftingSurfaceCurves,
        double machTemperatureScalar,
        double machTemperatureVelocityExponent,
        double thermalMaxIntegrationWarp,
        double analyticLerpRateSkin,
        double machTempLerpStartMach = 2.0,
        double machTempLerpEndMach = 5.0,
        double machTempLerpExponent = 1.0,
        double jointBreakForceFactor = DefaultJointBreakFactor,
        double jointBreakTorqueFactor = DefaultJointBreakFactor,
        double kerbalCrewMassTonnes = 0.0,
        double perSeatReductionTonnes = 0.0,
        double perCommandSeatReductionTonnes = 0.0)
    {
        KerbalCrewMassTonnes = kerbalCrewMassTonnes;
        PerSeatReductionTonnes = perSeatReductionTonnes;
        PerCommandSeatReductionTonnes = perCommandSeatReductionTonnes;
        JointBreakForceFactor = jointBreakForceFactor;
        JointBreakTorqueFactor = jointBreakTorqueFactor;
        DragMultiplier = dragMultiplier;
        DragCubeMultiplier = dragCubeMultiplier;
        AngularDragMultiplier = angularDragMultiplier;
        LiftMultiplier = liftMultiplier;
        LiftDragMultiplier = liftDragMultiplier;
        BodyLiftMultiplier = bodyLiftMultiplier;
        PartRBMassMin = partRBMassMin;
        DragTip = dragTip ?? throw new ArgumentNullException(nameof(dragTip));
        DragSurface = dragSurface ?? throw new ArgumentNullException(nameof(dragSurface));
        DragTail = dragTail ?? throw new ArgumentNullException(nameof(dragTail));
        DragMultiplierCurve = dragMultiplierCurve ?? throw new ArgumentNullException(nameof(dragMultiplierCurve));
        DragCd = dragCd ?? throw new ArgumentNullException(nameof(dragCd));
        DragCdPower = dragCdPower ?? throw new ArgumentNullException(nameof(dragCdPower));
        DragPseudoReynolds = dragPseudoReynolds ?? throw new ArgumentNullException(nameof(dragPseudoReynolds));
        LiftingSurfaceCurves = liftingSurfaceCurves ?? throw new ArgumentNullException(nameof(liftingSurfaceCurves));
        MachTemperatureScalar = machTemperatureScalar;
        MachTemperatureVelocityExponent = machTemperatureVelocityExponent;
        ThermalMaxIntegrationWarp = thermalMaxIntegrationWarp;
        AnalyticLerpRateSkin = analyticLerpRateSkin;
        MachTempLerpStartMach = machTempLerpStartMach;
        MachTempLerpEndMach = machTempLerpEndMach;
        MachTempLerpExponent = machTempLerpExponent;
    }

    /// <summary>
    /// <c>newtonianMachTempLerpStartMach</c> (plan 130): the Mach number where the shock temperature starts to take over
    /// from the low-Mach one. The key's own comment: "The mach number at which to begin lerping between the low-mach
    /// shock temperature and convective coefficient and the high-mach ones". Corpus value 2.
    /// </summary>
    public double MachTempLerpStartMach { get; }

    /// <summary><c>newtonianMachTempLerpEndMach</c> (plan 130): the Mach number by which only the high-Mach values are used. Corpus 5.</summary>
    public double MachTempLerpEndMach { get; }

    /// <summary>
    /// <c>newtonianMachTempLerpExponent</c> (plan 130): the exponent applied to the lerp fraction; per its comment "powers
    /// &gt;1 imply slow start fast finish". Corpus value 3. Absent from a config, 1 (linear) keeps plan 070's blend.
    /// </summary>
    public double MachTempLerpExponent { get; }

    /// <summary>
    /// <c>kerbalCrewMass</c> (plan 471, tonnes): "the mass of a kerbal when in a part (pod, lander can, etc). Independent of Kerbal EVA mass, not used on EVA" (the key's own comment).
    /// Every seated crew member adds this to the part. The install has 0.045 (45 kg); a config without the key (a fixture) has 0, so a person weighs nothing there.
    /// </summary>
    public double KerbalCrewMassTonnes { get; }

    /// <summary>
    /// <c>perSeatReduction</c> (plan 475, tonnes; install 0.045): "mass reduction for crewable parts to account for crew member mass ... per available seat and includes just the kerbal" (the key's comment) [C].
    /// That the original takes it off a crewable part's config mass for each seat, so a full part weighs its config mass, is [P]: the owner's Munsplorer reading of 6,820 m/s on the pad equals the
    /// config-mass number with its one seat filled. A config without the key has 0.
    /// </summary>
    public double PerSeatReductionTonnes { get; }

    /// <summary>
    /// <c>perCommandSeatReduction</c> (plan 475, tonnes; install 0.094): the same "per available seat" reduction, whose comment says it "includes the kerbal, parachute and jetpack" [C].
    /// Not applied to parts (plan 475: with it a Kerbal X pod would weigh 147 kg under its config); [H] that it is the EVA person's figure (the kerbal, its chute and pack, 94 kg).
    /// </summary>
    public double PerCommandSeatReductionTonnes { get; }

    /// <summary>The factor a config without the keys uses (a fixture; the install's own file says 50 for both, plan 447).</summary>
    public const double DefaultJointBreakFactor = 50.0;

    /// <summary><c>jointBreakForceFactor</c> (plan 447, robotics step 5): scales a servo part's <c>breakingForce</c> to the load its joint carries before it is overloaded. Read from the file; the install has 50.</summary>
    public double JointBreakForceFactor { get; }

    /// <summary><c>jointBreakTorqueFactor</c>: the same for <c>breakingTorque</c> (install: 50).</summary>
    public double JointBreakTorqueFactor { get; }

    // --- §1.4.1 aerodynamic force scalars ---------------------------------------------------

    /// <summary>Global multiplier to drag.</summary>
    public double DragMultiplier { get; }

    /// <summary>Multiplier to drag from drag cubes.</summary>
    public double DragCubeMultiplier { get; }

    /// <summary>Global multiplier to angular drag.</summary>
    public double AngularDragMultiplier { get; }

    /// <summary>Multiplier to lift from lifting/control surfaces.</summary>
    public double LiftMultiplier { get; }

    /// <summary>Multiplier to drag from lifting/control surfaces.</summary>
    public double LiftDragMultiplier { get; }

    /// <summary>Multiplier to lift from non-lifting/control-surface parts.</summary>
    public double BodyLiftMultiplier { get; }

    /// <summary>Minimum mass a part's RigidBody can have.</summary>
    public double PartRBMassMin { get; }

    // --- §1.4.2 mach-indexed drag curves -----------------------------------------------------

    /// <summary>Multiplier to dragcube drag when the face points towards the velocity vector.</summary>
    public IReadOnlyList<Keyframe> DragTip { get; }

    /// <summary>Multiplier to dragcube drag when the face points orthogonal to the velocity vector.</summary>
    public IReadOnlyList<Keyframe> DragSurface { get; }

    /// <summary>Multiplier to dragcube drag when the face points away from the velocity vector.</summary>
    public IReadOnlyList<Keyframe> DragTail { get; }

    /// <summary>Overall multiplier to drag based on mach.</summary>
    public IReadOnlyList<Keyframe> DragMultiplierCurve { get; }

    /// <summary>The final Cd of a given facing, evaluated on this curve.</summary>
    public IReadOnlyList<Keyframe> DragCd { get; }

    /// <summary>Power the final Cd of a given facing is raised to, indexed by mach.</summary>
    public IReadOnlyList<Keyframe> DragCdPower { get; }

    /// <summary>Converts a pseudo-Reynolds number (density * velocity) into a Cd multiplier.</summary>
    public IReadOnlyList<Keyframe> DragPseudoReynolds { get; }

    // --- §1.4.3 lifting-surface curve sets ---------------------------------------------------

    /// <summary>Keyed by <c>name</c> (<c>Default</c>, <c>BodyLift</c>, <c>CapsuleBottom</c>,
    /// <c>SpeedBrake</c> in the reference install).</summary>
    public IReadOnlyDictionary<string, LiftingSurfaceCurveSet> LiftingSurfaceCurves { get; }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LiftingSurfaceCurveSet?> _resolvedSurfaceSets =
        new(StringComparer.Ordinal);

    /// <summary>
    /// The curve set a surface evaluates (plan 215, <c>[P]</c>). A set name defined in <c>Physics.cfg</c> is used as is.
    /// A name it does not define (stock: <c>Custom</c>, on 9 blades) uses the module's inline curves for those it
    /// carries and the <c>Default</c> set for any it lacks. Null when the name is unknown and the module carries no
    /// inline curves, or when <c>Default</c> is missing: the surface then makes no lift. Built once per part and cached,
    /// so the curve cache keyed on the returned instance stays warm.
    /// </summary>
    public LiftingSurfaceCurveSet? ResolveSurfaceCurveSet(Periapsis.Data.Parts.LiftingSurfaceEntry entry)
    {
        if (LiftingSurfaceCurves.TryGetValue(entry.CurveSetName, out var named))
            return named;
        if (entry.InlineCurves is not { } inline)
            return null;
        return _resolvedSurfaceSets.GetOrAdd(entry.PartName + "|" + entry.CurveSetName, _ =>
        {
            if (!LiftingSurfaceCurves.TryGetValue(Periapsis.Data.Parts.LiftingSurfaceData.DefaultCurveSet, out var def))
                return null;
            return new LiftingSurfaceCurveSet(entry.CurveSetName,
                inline.Lift ?? def.Lift, inline.LiftMach ?? def.LiftMach,
                inline.Drag ?? def.Drag, inline.DragMach ?? def.DragMach);
        });
    }

    // --- §2.7 thermal configuration -----------------------------------------------------------

    /// <summary>Scalar coefficient for shock-temperature calculation. The effective recovery
    /// temperature at high speed is <c>machTemperatureScalar · v^machTemperatureVelocityExponent</c>
    /// (plan 070 §C). Labelled [C] — read from <c>Physics.cfg</c>.</summary>
    public double MachTemperatureScalar { get; }

    /// <summary>Exponent for shock-temperature calculation. The effective recovery
    /// temperature at high speed is <c>machTemperatureScalar · v^machTemperatureVelocityExponent</c>
    /// (plan 070 §C). Labelled [C] — read from <c>Physics.cfg</c>.</summary>
    public double MachTemperatureVelocityExponent { get; }

    /// <summary>Maximum integration step size in seconds for thermal calculations. Above this step
    /// size, the thermal step is substepped or analytic relaxation is used for accuracy (plan 070 §C/F).
    /// Labelled [C] — read from <c>Physics.cfg</c>.</summary>
    public double ThermalMaxIntegrationWarp { get; }

    /// <summary>Plan 572: multiplier on conduction between two parts whose shielded status differs (a part inside a closed bay
    /// or fairing and one outside it). Labelled [C]: <c>shieldedConductionFactor</c> in <c>Physics.cfg</c> (0.01 shipped).</summary>
    public double ShieldedConductionFactor { get; init; } = 0.01;

    /// <summary>Plan 668: the <c>kerbalG*</c> keys (crew g-load); the install's values when the file has none.</summary>
    public KerbalGSettings KerbalG { get; init; } = new();

    // Plan 578: the convective law's keys, [C] as config values (what they mean in watts is fitted, see ConvectionLaw in sim).

    /// <summary><c>newtonianConvectionFactorBase</c> (8.14): the low-Mach coefficient's base factor.</summary>
    public double NewtonianConvectionFactorBase { get; init; } = 8.14;

    /// <summary><c>newtonianConvectionFactorTotal</c> (4): the low-Mach coefficient's total multiplier.</summary>
    public double NewtonianConvectionFactorTotal { get; init; } = 4.0;

    /// <summary><c>newtonianDensityExponent</c> (0.5).</summary>
    public double NewtonianDensityExponent { get; init; } = 0.5;

    /// <summary><c>newtonianVelocityExponent</c> (1).</summary>
    public double NewtonianVelocityExponent { get; init; } = 1.0;

    /// <summary><c>machConvectionFactor</c> (7): the high-Mach coefficient's scalar.</summary>
    public double MachConvectionFactor { get; init; } = 7.0;

    /// <summary><c>machConvectionDensityExponent</c> (0.5).</summary>
    public double MachConvectionDensityExponent { get; init; } = 0.5;

    /// <summary><c>machConvectionVelocityExponent</c> (3).</summary>
    public double MachConvectionVelocityExponent { get; init; } = 3.0;

    /// <summary><c>turbulentConvectionStart</c> (100): pseudo-Reynolds number where the turbulent multiplier starts.</summary>
    public double TurbulentConvectionStart { get; init; } = 100.0;

    /// <summary><c>turbulentConvectionEnd</c> (200).</summary>
    public double TurbulentConvectionEnd { get; init; } = 200.0;

    /// <summary><c>turbulentConvectionMult</c> (50).</summary>
    public double TurbulentConvectionMult { get; init; } = 50.0;

    /// <summary><c>fullConvectionAreaMin</c> (0.2): the weight of the full wetted area left above the transonic band.</summary>
    public double FullConvectionAreaMin { get; init; } = 0.2;

    /// <summary><c>fullToCrossSectionLerpStart</c> (0.8): Mach where the area starts going from wetted to cross-section.</summary>
    public double FullToCrossSectionLerpStart { get; init; } = 0.8;

    /// <summary><c>fullToCrossSectionLerpEnd</c> (1.5).</summary>
    public double FullToCrossSectionLerpEnd { get; init; } = 1.5;

    /// <summary><c>conductionFactor</c> (120): multiplier to all conduction.</summary>
    public double ConductionFactor { get; init; } = 120.0;

    /// <summary><c>skinInternalConductionFactor</c> (0.005): multiplier to skin-to-interior conduction.</summary>
    public double SkinInternalConductionFactor { get; init; } = 0.005;

    /// <summary>Plan 610: <c>aeroFXStartThermalFX</c>, the Mach number where the air effect starts turning from white to orange.</summary>
    public double AeroFxStartThermalMach { get; init; } = 2.5;

    /// <summary><c>aeroFXFullThermalFX</c>: the Mach number where the air effect is fully orange.</summary>
    public double AeroFxFullThermalMach { get; init; } = 3.75;

    /// <summary><c>aeroFXVelocityExponent</c>: the exponent on speed in the effect's strength.</summary>
    public double AeroFxVelocityExponent { get; init; } = 3.5;

    /// <summary><c>aeroFXDensityScalar1</c> (s1 of the density term s1 * d^e1 + s2 * d^e2).</summary>
    public double AeroFxDensityScalar1 { get; init; } = 0.0091;

    /// <summary><c>aeroFXDensityExponent1</c> (e1).</summary>
    public double AeroFxDensityExponent1 { get; init; } = 0.5;

    /// <summary><c>aeroFXDensityScalar2</c> (s2).</summary>
    public double AeroFxDensityScalar2 { get; init; } = 0.09;

    /// <summary><c>aeroFXDensityExponent2</c> (e2).</summary>
    public double AeroFxDensityExponent2 { get; init; } = 2.0;

    /// <summary><c>aeroFXMachFXFadeStart</c>: the density (kg/m3) where the white condensation starts to fade out.</summary>
    public double AeroFxCondensationFadeStartDensity { get; init; } = 0.25;

    /// <summary><c>aeroFXMachFXFadeEnd</c>: the density where the white condensation is gone.</summary>
    public double AeroFxCondensationFadeEndDensity { get; init; } = 0.0875;

    /// <summary><c>aeroFXDensityFadeStart</c>: the density below which the whole effect fades faster, near the edge of the atmosphere.</summary>
    public double AeroFxDensityFadeStart { get; init; } = 0.0015;

    /// <summary>Relaxation rate for radiative cooling in vacuum (rails warp mode). A part's temperature
    /// exponentially approaches the ambient temperature with this rate constant (plan 070 §F).
    /// Labelled [C] — read from <c>Physics.cfg</c> as <c>analyticLerpRateSkin</c>.</summary>
    public double AnalyticLerpRateSkin { get; }

    /// <summary>Parse a raw <c>Physics.cfg</c> text via <see cref="ConfigParser"/>.</summary>
    public static PhysicsConfig Parse(string configText)
    {
        var result = ConfigParser.Parse(configText);
        if (!result.Success || result.File is null)
            throw new InvalidOperationException(
                "Physics.cfg parse failed: " + string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        return FromFile(result.File);
    }

    /// <summary>Parse <c>Physics.cfg</c> from disk via <see cref="ConfigParser.ParseFile"/>.</summary>
    public static PhysicsConfig ParseFile(string path)
    {
        Guard.ThrowIfNullOrWhiteSpace(path);
        var result = ConfigParser.ParseFile(path);
        if (!result.Success || result.File is null)
            throw new InvalidOperationException(
                $"Physics.cfg parse failed for '{path}': " +
                string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        return FromFile(result.File);
    }

    /// <summary>
    /// Plan 2359 (slice C): build a <see cref="PhysicsConfig"/> from a <c>PHYSICSGLOBALS</c> node (<see cref="ConfigDatabase.PhysicsGlobals"/>), whose children are the
    /// keys and nodes of <c>Physics.cfg</c> after the mods' patches ran. Read at the time of the call (the children are copied).
    /// </summary>
    public static PhysicsConfig FromNode(ConfigNode node)
    {
        Guard.ThrowIfNull(node);
        return FromFile(new ConfigFile(node.Children));
    }

    /// <summary>
    /// Build a <see cref="PhysicsConfig"/> from an already-parsed <see cref="ConfigFile"/>. The scalar
    /// keys and the seven <c>DRAG_*</c>/<c>LIFTING_SURFACE_CURVES</c> nodes are all file-scope
    /// (docs/09 §1.4), so this reads directly off <paramref name="file"/>'s pairs and nodes rather than
    /// searching a wrapping node.
    /// </summary>
    public static PhysicsConfig FromFile(ConfigFile file)
    {
        Guard.ThrowIfNull(file);

        var dragMultiplier = RequireDouble(file, "dragMultiplier");
        var dragCubeMultiplier = RequireDouble(file, "dragCubeMultiplier");
        var angularDragMultiplier = RequireDouble(file, "angularDragMultiplier");
        var liftMultiplier = RequireDouble(file, "liftMultiplier");
        var liftDragMultiplier = RequireDouble(file, "liftDragMultiplier");
        var bodyLiftMultiplier = RequireDouble(file, "bodyLiftMultiplier");
        var partRBMassMin = RequireDouble(file, "partRBMassMin");

        var dragTip = CurveNode.Parse(RequireNode(file, DragTipNode));
        var dragSurface = CurveNode.Parse(RequireNode(file, DragSurfaceNode));
        var dragTail = CurveNode.Parse(RequireNode(file, DragTailNode));
        var dragMultiplierCurve = CurveNode.Parse(RequireNode(file, DragMultiplierNode));
        var dragCd = CurveNode.Parse(RequireNode(file, DragCdNode));
        var dragCdPower = CurveNode.Parse(RequireNode(file, DragCdPowerNode));
        var dragPseudoReynolds = CurveNode.Parse(RequireNode(file, DragPseudoReynoldsNode));

        var liftingSurfaceCurves = ParseLiftingSurfaceCurves(RequireNode(file, LiftingSurfaceCurvesNode));

        var machTemperatureScalar = ReadDouble(file, "machTemperatureScalar", 21.0);
        var machTemperatureVelocityExponent = ReadDouble(file, "machTemperatureVelocityExponent", 0.75);
        var thermalMaxIntegrationWarp = ReadDouble(file, "thermalMaxIntegrationWarp", 100.0);
        var analyticLerpRateSkin = ReadDouble(file, "analyticLerpRateSkin", 0.003);
        var machTempLerpStart = ReadDouble(file, "newtonianMachTempLerpStartMach", 2.0);
        var machTempLerpEnd = ReadDouble(file, "newtonianMachTempLerpEndMach", 5.0);
        var machTempLerpExponent = ReadDouble(file, "newtonianMachTempLerpExponent", 1.0);

        return new PhysicsConfig(
            dragMultiplier,
            dragCubeMultiplier,
            angularDragMultiplier,
            liftMultiplier,
            liftDragMultiplier,
            bodyLiftMultiplier,
            partRBMassMin,
            dragTip,
            dragSurface,
            dragTail,
            dragMultiplierCurve,
            dragCd,
            dragCdPower,
            dragPseudoReynolds,
            liftingSurfaceCurves,
            machTemperatureScalar,
            machTemperatureVelocityExponent,
            thermalMaxIntegrationWarp,
            analyticLerpRateSkin,
            machTempLerpStart,
            machTempLerpEnd,
            machTempLerpExponent,
            ReadDouble(file, "jointBreakForceFactor", DefaultJointBreakFactor),
            ReadDouble(file, "jointBreakTorqueFactor", DefaultJointBreakFactor),
            ReadDouble(file, "kerbalCrewMass", 0.0),
            ReadDouble(file, "perSeatReduction", 0.0),
            ReadDouble(file, "perCommandSeatReduction", 0.0))
        {
            KerbalG = KerbalGSettings.FromReader((key, fallback) => ReadDouble(file, key, fallback),
                file.Pairs.FirstOrDefault(p => p.Key == "kerbalGClampGExperienced") is { } clampPair ? string.Equals(clampPair.Value?.Trim(), "True", StringComparison.OrdinalIgnoreCase) : null),
            ShieldedConductionFactor = ReadDouble(file, "shieldedConductionFactor", 0.01),
            NewtonianConvectionFactorBase = ReadDouble(file, "newtonianConvectionFactorBase", 8.14),
            NewtonianConvectionFactorTotal = ReadDouble(file, "newtonianConvectionFactorTotal", 4.0),
            NewtonianDensityExponent = ReadDouble(file, "newtonianDensityExponent", 0.5),
            NewtonianVelocityExponent = ReadDouble(file, "newtonianVelocityExponent", 1.0),
            MachConvectionFactor = ReadDouble(file, "machConvectionFactor", 7.0),
            MachConvectionDensityExponent = ReadDouble(file, "machConvectionDensityExponent", 0.5),
            MachConvectionVelocityExponent = ReadDouble(file, "machConvectionVelocityExponent", 3.0),
            TurbulentConvectionStart = ReadDouble(file, "turbulentConvectionStart", 100.0),
            TurbulentConvectionEnd = ReadDouble(file, "turbulentConvectionEnd", 200.0),
            TurbulentConvectionMult = ReadDouble(file, "turbulentConvectionMult", 50.0),
            FullConvectionAreaMin = ReadDouble(file, "fullConvectionAreaMin", 0.2),
            FullToCrossSectionLerpStart = ReadDouble(file, "fullToCrossSectionLerpStart", 0.8),
            FullToCrossSectionLerpEnd = ReadDouble(file, "fullToCrossSectionLerpEnd", 1.5),
            ConductionFactor = ReadDouble(file, "conductionFactor", 120.0),
            SkinInternalConductionFactor = ReadDouble(file, "skinInternalConductionFactor", 0.005),
            AeroFxStartThermalMach = ReadDouble(file, "aeroFXStartThermalFX", 2.5),
            AeroFxFullThermalMach = ReadDouble(file, "aeroFXFullThermalFX", 3.75),
            AeroFxVelocityExponent = ReadDouble(file, "aeroFXVelocityExponent", 3.5),
            AeroFxDensityScalar1 = ReadDouble(file, "aeroFXDensityScalar1", 0.0091),
            AeroFxDensityExponent1 = ReadDouble(file, "aeroFXDensityExponent1", 0.5),
            AeroFxDensityScalar2 = ReadDouble(file, "aeroFXDensityScalar2", 0.09),
            AeroFxDensityExponent2 = ReadDouble(file, "aeroFXDensityExponent2", 2.0),
            AeroFxCondensationFadeStartDensity = ReadDouble(file, "aeroFXMachFXFadeStart", 0.25),
            AeroFxCondensationFadeEndDensity = ReadDouble(file, "aeroFXMachFXFadeEnd", 0.0875),
            AeroFxDensityFadeStart = ReadDouble(file, "aeroFXDensityFadeStart", 0.0015),
        };
    }

    private static IReadOnlyDictionary<string, LiftingSurfaceCurveSet> ParseLiftingSurfaceCurves(ConfigNode node)
    {
        var sets = new Dictionary<string, LiftingSurfaceCurveSet>(StringComparer.Ordinal);
        foreach (var child in node.Nodes)
        {
            if (!string.Equals(child.Name, LiftingSurfaceNode, StringComparison.Ordinal))
                continue;

            var names = child.GetValues("name");
            if (names.Count == 0 || string.IsNullOrWhiteSpace(names[0]))
                throw new InvalidOperationException(
                    $"{LiftingSurfaceCurvesNode}/{LiftingSurfaceNode}: missing required 'name' key.");
            var name = names[0];

            var lift = CurveNode.Parse(RequireChildNode(child, "lift"));
            var liftMach = CurveNode.Parse(RequireChildNode(child, "liftMach"));
            var drag = CurveNode.Parse(RequireChildNode(child, "drag"));
            var dragMach = CurveNode.Parse(RequireChildNode(child, "dragMach"));

            if (!sets.TryAdd(name, new LiftingSurfaceCurveSet(name, lift, liftMach, drag, dragMach)))
                throw new InvalidOperationException(
                    $"{LiftingSurfaceCurvesNode}: duplicate {LiftingSurfaceNode} name '{name}'.");
        }

        return sets;
    }

    private static ConfigNode RequireChildNode(ConfigNode parent, string name)
    {
        var match = parent.Nodes.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.Ordinal));
        if (match is null)
            throw new InvalidOperationException($"{parent.Name}: missing required child node '{name}'.");
        return match;
    }

    private static ConfigNode RequireNode(ConfigFile file, string name)
    {
        var match = file.Nodes.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.Ordinal));
        if (match is null)
            throw new InvalidOperationException($"Physics.cfg: missing required top-level node '{name}'.");
        return match;
    }

    private static double RequireDouble(ConfigFile file, string key)
    {
        var values = file.Pairs.Where(p => p.Key == key).ToList();
        if (values.Count == 0)
            throw new InvalidOperationException($"Physics.cfg: missing required top-level key '{key}'.");
        var raw = values[0].Value;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new InvalidOperationException($"Physics.cfg key '{key}' is not a number: '{raw}'.");
        return value;
    }

    /// <summary>Read an optional double key from the file, returning the default if absent or unparseable.</summary>
    private static double ReadDouble(ConfigFile file, string key, double defaultValue)
    {
        var values = file.Pairs.Where(p => p.Key == key).ToList();
        if (values.Count == 0)
            return defaultValue;
        var raw = values[0].Value;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return value;
        return defaultValue;
    }
}
