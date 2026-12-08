// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Aero;

/// <summary>
/// Per-vessel drag inputs derived from the attachment graph (plan 048): per-part face area
/// reductions (occlusion) and the drag-cube label chosen for each part instance.
/// </summary>
/// <param name="FaceAreaReductions">Part instance id → double[6] area reductions, faces 0..5. Parts with none are absent.</param>
/// <param name="CubeLabels">Part instance id → chosen drag-cube label. Parts with no cubes are absent.</param>
/// <param name="DisabledLiftingSurfaces">
/// Part instance ids whose lifting surface is off because its required node is occupied (plan 049;
/// see <see cref="LiftingSurfaceEntry.RequiredFreeNodeKey"/>). Empty when none.
/// </param>
/// <param name="CubeOverrides">
/// Part instance id → override drag cube (plan 050). When present for a part, the override is used
/// in <see cref="VesselAeroSampler"/> before the label lookup. Allows dynamic cube selection based on
/// deployment state (e.g., parachutes during opening phases).
/// </param>
/// <param name="PackedOverrideParts">
/// Plan 2066: the parts whose override is their packed or retracted cube (a stowed or armed chute, a retracted deployable). Under a hosted aerodynamics mod
/// the mod's load already has their drag, so <see cref="VesselAeroSampler"/> does not add ours for them. Null when none.
/// </param>
/// <param name="CentreOfPressureOffsets">
/// Part instance id → the part's <c>CoPOffset</c> in its own axes (plan 070). The sampler applies
/// that part's drag there instead of at the part origin. Parts without the key are absent.
/// </param>
/// <param name="ControlSurfaceDeflections">
/// Part instance id → the control surface's current deflection, radians, in the lifting-surface sampler's
/// angle-of-attack sense (positive raises the deflected fraction's angle of attack; plan 112 M2). The sampler
/// reads it per part: the surface's <c>ControlAreaFraction</c> of its area then flies at angle of attack plus
/// the deflection. Parts without the key are neutral.
/// </param>
/// <param name="NoBodyLift">
/// Part instance ids that make no body lift (plan 120): compound parts, struts and fuel lines. Null when none.
/// </param>
/// <param name="Fairings">
/// Payload fairings of the vessel with the parts inside each (plan 131), from <see cref="FairingAero.FindEnclosures"/>. Null
/// when the vessel has none. Static per part list; <see cref="FairingAero.Apply"/> turns it into the two state fields below.
/// </param>
/// <param name="ShieldedParts">
/// Part instance ids inside a closed fairing (plan 131): they make no drag, lift, body lift or convective heat. Null when
/// none. Set per step by <see cref="FairingAero.Apply"/>.
/// </param>
/// <param name="ShellCubes">
/// Fairing instance id → the drag cube of its closed shell (plan 131). Read by the sampler before <c>CubeOverrides</c>.
/// Null when no fairing is closed. Set per step by <see cref="FairingAero.Apply"/>.
/// </param>
/// <param name="Bays">
/// Cargo and service bays of the vessel with the parts inside each (plan 194), from <see cref="CargoBayAero.FindEnclosures"/>. Null
/// when the vessel has none. Static per part list; <see cref="CargoBayAero.Apply"/> adds the parts of the closed ones to
/// <c>ShieldedParts</c> each step.
/// </param>
/// <param name="CentreOfLiftOffsets">
/// Part instance id → the part's <c>CoLOffset</c> in its own axes (plan 233). The sampler applies that part's lift,
/// induced drag and surface drag there instead of at the part origin. Parts without the key are absent.
/// </param>
/// <param name="FlowAlignedParts">
/// Part instance ids whose drag turns to face the airflow (plan 333: an opening or open canopy). The sampler evaluates such a part's
/// cube along its own axis and applies that drag straight against the velocity at the part, with no side-face force or torque
/// from the cube. Null when none.
/// </param>
/// <param name="StaticCubes">
/// Part instance id → a cube composed at assembly time (plan 396): a robotic servo at its launch position, or a variant with a
/// shroud on its fairing node. The sampler reads it after <c>CubeOverrides</c> and before the label. Null when none.
/// </param>
/// <param name="Rotors">
/// plan 458 (robotics step 6): the vessel's rotors for this step (spin, axis, pitch and their blade parts). Set per step by the session. The blades are sampled as a set by <see cref="RotorBladeAero"/>, with the air their rotor
/// moves them through, and skipped by the ordinary lifting-surface and drag-cube path. Null when the vessel has no rotor: nothing changes.
/// </param>
/// <param name="PartLinks">
/// plan 463: part instance id → the motion of the hinge or piston links the part hangs on, relative to the vessel (a part on two links has both in <see cref="LinkMotion.Outer"/>), CoM-relative body frame. The part's flow gets the link's velocity at its point
/// (the cube drag and the lifting-surface path). Set per step by the session while a joint has a rate; null otherwise: nothing changes.
/// </param>
/// <param name="BreakdownSink">
/// Opt-in per-part breakdown sink (plan 127). When set, <see cref="VesselAeroSampler.Sample"/> fills it on every call.
/// Diagnostic only; null in normal flight.
/// </param>
public sealed record VesselDragOcclusion(
    IReadOnlyDictionary<string, double[]> FaceAreaReductions,
    IReadOnlyDictionary<string, string> CubeLabels,
    IReadOnlyCollection<string>? DisabledLiftingSurfaces = null,
    IReadOnlyDictionary<string, DragCube>? CubeOverrides = null,
    IReadOnlyDictionary<string, Vec3>? CentreOfPressureOffsets = null,
    IReadOnlyDictionary<string, double>? ControlSurfaceDeflections = null,
    IReadOnlyCollection<string>? NoBodyLift = null,
    VesselAeroBreakdown? BreakdownSink = null,
    IReadOnlyList<FairingEnclosure>? Fairings = null,
    IReadOnlyCollection<string>? ShieldedParts = null,
    IReadOnlyDictionary<string, DragCube>? ShellCubes = null,
    IReadOnlyList<BayEnclosure>? Bays = null,
    IReadOnlyDictionary<string, Vec3>? CentreOfLiftOffsets = null,
    IReadOnlyCollection<string>? FlowAlignedParts = null,
    IReadOnlyDictionary<string, DragCube>? StaticCubes = null,
    RotorAeroSet? Rotors = null,
    IReadOnlyDictionary<string, LinkMotion>? PartLinks = null,
    ExternalAeroLoad? ExternalAero = null,
    PartLoadBody? PartLoad = null,
    IReadOnlyCollection<string>? PackedOverrideParts = null);

/// <summary>
/// Plan 1794: a load a hosted mod's bodies put on the vessel (a DLL engine's thrust): force (N) and torque (N m) about the centre of mass, in the CoM-relative
/// body frame, applied for the step as they are given (not scaled by the air: a thrust is not). <see cref="PoweredPhysics.StepWithAttitude"/> adds the force to
/// the acceleration and the torque to the attitude's torque; the air-free path applies it too.
/// </summary>
public sealed record PartLoadBody(Vec3 ForceBody, Vec3 TorqueBody);

/// <summary>
/// Plan 1673: a hosted aerodynamics mod's load on the vessel (<see cref="Periapsis.Sim.World.ExternalModules.ReplaceAerodynamics"/>): force and torque about the
/// centre of mass in the CoM-relative body frame, and the dynamic pressure (Pa) they were computed at. When set on a <see cref="VesselDragOcclusion"/>,
/// <see cref="VesselAeroSampler.Sample"/> returns it scaled by the sampled dynamic pressure over <paramref name="DynamicPressurePa"/> instead of our own
/// sample (the mod computed it at the start of the tick; the scale follows the airspeed through the substeps).
/// </summary>
public sealed record ExternalAeroLoad(Vec3 ForceBody, Vec3 TorqueBody, double DynamicPressurePa)
{
    /// <summary>
    /// Plan 1682: the mod's control-surface authority at <see cref="DynamicPressurePa"/>: torque (N m) of a full command per control axis (pitch X, yaw Y,
    /// roll Z of the control frame), or null when the mod reports none. The control law sizes its surface command by it instead of by our surfaces'.
    /// </summary>
    public Vec3? SurfaceAuthority { get; init; }

    /// <summary>Plan 1682: the time constant (s) of the mod's control surfaces' lag, 0 when not known.</summary>
    public double SurfaceTimeConstantSeconds { get; init; }

    /// <summary>
    /// Plan 2066: the mod's load on each part that has a drag-cube override (part instance id), in the CoM-relative body frame at
    /// <see cref="DynamicPressurePa"/>: the force, and the torque about the centre of mass. The sampler takes a part's share out of the mod's load when the
    /// part is one of ours (a deployed canopy), so its drag is counted once. Null or absent: the mod's load of that part is unknown, and nothing is taken out.
    /// </summary>
    public IReadOnlyDictionary<string, ExternalPartAeroLoad>? PartLoads { get; init; }
}

/// <summary>Plan 2066: one part's share of a hosted aerodynamics mod's load (<see cref="ExternalAeroLoad.PartLoads"/>), CoM-relative body frame, N and N m.</summary>
public readonly record struct ExternalPartAeroLoad(Vec3 ForceBody, Vec3 TorqueBody);

/// <summary>
/// Plan 474: a <see cref="VesselDragOcclusion"/> with what it was worked from, so <see cref="DragOcclusion.Update"/> can follow a servo that moved a few parts by measuring only the contacts and cubes at those parts.
/// One state belongs to one session; <see cref="DragOcclusion.Update"/> changes it in place and the earlier <see cref="Result"/> records stay as they were.
/// </summary>
public sealed class DragOcclusionState
{
    internal IReadOnlyList<CraftAssemblyPart> Parts;
    internal readonly (int A, int B, bool Surface, int SurfaceChild)[] Contacts;
    internal readonly int[][] ContactsOf;
    internal readonly DragCube?[] Cubes;
    internal readonly string?[] LabelOf;
    internal readonly DragOcclusion.Contribution[] Contributions;
    internal Dictionary<string, string> Labels;
    internal Dictionary<string, DragCube> StaticCubes;
    internal Dictionary<string, double[]> Reductions;
    internal HashSet<string> Disabled;
    internal IReadOnlyDictionary<string, double>? Fractions;
    internal Dictionary<string, int>? IndexById;

    /// <summary>True when some part is a fairing or a bay (names and definitions only): without one, a pose change measures no enclosure.</summary>
    internal bool HasEnclosureParts { get; set; } = true;

    /// <summary>The occlusion the state stands at.</summary>
    public VesselDragOcclusion Result { get; internal set; }

    internal DragOcclusionState(
        IReadOnlyList<CraftAssemblyPart> parts, (int A, int B, bool Surface, int SurfaceChild)[] contacts, int[][] contactsOf, DragCube?[] cubes, string?[] labelOf,
        DragOcclusion.Contribution[] contributions, Dictionary<string, string> labels, Dictionary<string, DragCube> staticCubes, Dictionary<string, double[]> reductions,
        HashSet<string> disabled, IReadOnlyDictionary<string, double>? fractions, VesselDragOcclusion result)
    {
        Parts = parts;
        Contacts = contacts;
        ContactsOf = contactsOf;
        Cubes = cubes;
        LabelOf = labelOf;
        Contributions = contributions;
        Labels = labels;
        StaticCubes = staticCubes;
        Reductions = reductions;
        Disabled = disabled;
        Fractions = fractions;
        Result = result;
    }
}

/// <summary>
/// Computes per-part drag-cube face area reductions from the vessel's attachment graph (plan 048).
/// A face that is covered by another part attached to it does not make full drag; the overlap area
/// is subtracted from that face's effective area before <see cref="DragCubeSampler"/> evaluates it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The occlusion rule is <c>[H]</c></b> — a design choice, not a decoded one. The shipped drag
/// cubes are per-part (no inter-part occlusion data), and the only information about what covers
/// what is the craft's attachment graph plus each part definition's attachment node directions.
/// </para>
/// <para>
/// The attach links (<see cref="CraftAssemblyPart.AttachLinks"/>) are collected into contacts, each
/// counted once however many of its two parts list it:
/// </para>
/// <list type="bullet">
///   <item><description>Stack contact: on each part, the face whose normal is closest to the
///   direction toward the other part's origin is reduced by <c>min(the two facing faces)</c>.
///   Several reductions on one face add; the sampler clamps the result at zero.</description></item>
///   <item><description>Surface contact (<c>srfN</c>): only the attaching part's face is reduced,
///   the face closest to its own <c>node_attach</c> direction, by <c>min(that face, the parent's
///   face toward it)</c>. The parent's large side face is left alone: a radial part covers only a
///   small patch of it.</description></item>
/// </list>
/// <para>
/// Why geometry and not the stack node key: the two craft writers disagree on what an
/// <c>attN</c> key means. Stock files list <c>own node,other part</c> on both parts; the Periapsis
/// assembly editor lists <c>parent's node,parent</c> on the child only. Measured on the editor's
/// <c>launch.craft</c>, reading the key as the part's own node occluded the tank's bottom face
/// instead of its top and the engine's tail instead of its top. The direction between the two
/// origins picks the right face under both conventions. <c>srfN</c> means the child's own attach
/// node in both writers, and a radial part near a tank's end has an origin-to-origin direction
/// that is mostly axial, so surface contacts use the node.
/// </para>
/// <para>
/// A link to a part no longer in the vessel (after staging or decoupling) is ignored, so the face
/// it used to cover is exposed again.
/// </para>
/// </remarks>
public static class DragOcclusion
{
    /// <summary>
    /// Plan 468: what <see cref="Compute"/> reads from a part definition, read once per definition (a stage press of a 600-part craft parsed every part's
    /// attachment nodes for every contact it measured, and scanned the modules of every part for a servo and a compound link: 6 to 13 ms).
    /// </summary>
    private sealed class DefinitionFacts
    {
        public IReadOnlyList<AttachmentNode> StackNodes = Array.Empty<AttachmentNode>();
        public Dictionary<string, Vec3> FirstDirectionByKey = new(StringComparer.Ordinal);
        public Vec3? CentreOfPressure, CentreOfLift;
        public bool Compound;
        public double? ServoInitialFraction;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartDefinition, DefinitionFacts> FactsByDefinition = new();

    private static DefinitionFacts FactsOf(PartDefinition definition) => FactsByDefinition.GetValue(definition, static def =>
    {
        var facts = new DefinitionFacts();
        var all = def.GetAttachmentNodes();
        var stack = new List<AttachmentNode>();
        foreach (var node in all)
        {
            if (AttachmentNode.IsStackKey(node.Key))
                stack.Add(node);
            if (!facts.FirstDirectionByKey.ContainsKey(node.Key))
                facts.FirstDirectionByKey[node.Key] = new Vec3(node.DirX, node.DirY, node.DirZ);
        }
        facts.StackNodes = stack;
        facts.CentreOfPressure = ReadCentreOfPressureOffset(def);
        facts.CentreOfLift = ReadCentreOfLiftOffset(def);
        facts.Compound = PartStagingEligibility.IsCompoundPart(def);
        facts.ServoInitialFraction = ServoDragCubes.InitialFraction(def);
        return facts;
    });

    /// <summary>
    /// Compute occlusion and per-instance cube labels for a vessel's parts (assembly frame).
    /// </summary>
    /// <param name="parts">The vessel's parts, with poses and attach links.</param>
    /// <param name="partDefinitionsByName">Part definitions keyed by part name (node directions, fairing node).</param>
    /// <param name="dragCubesByPartName">Drag cube data keyed by part name.</param>
    /// <param name="preferredLabel">The preferred cube label (normally <c>Default</c>).</param>
    /// <param name="selectedVariantByPartId">
    /// Part instance id → the variant it was built in (plan 209). A part whose cubes are labelled <c>0..n-1</c> for its n
    /// variants flies the cube indexed by its variant's position in <c>VARIANT</c> order, except that a
    /// <c>Fairing</c>/<c>Clean</c> part with something on its fairing node keeps <c>Fairing</c>. Null: the default variant.
    /// </param>
    // Plan 401: compiled fully optimised on its first call (a method run a few times in a game stays unoptimised for 30 calls, which was 10 ms for this one).
    [System.Runtime.CompilerServices.MethodImpl((System.Runtime.CompilerServices.MethodImplOptions)512)] // AggressiveOptimization (not named in netstandard2.1)
    public static VesselDragOcclusion Compute(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        string preferredLabel,
        IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        IReadOnlyDictionary<string, string>? selectedVariantByPartId = null,
        IReadOnlyDictionary<string, double>? servoFractionsByPartId = null)
        => ComputeState(parts, partDefinitionsByName, dragCubesByPartName, preferredLabel, liftingSurfacesByPartName, selectedVariantByPartId, servoFractionsByPartId).Result;

    /// <summary>
    /// <see cref="Compute"/> with what it worked from kept (plan 474), so a later <see cref="Update"/> can follow a pose change of a few parts without measuring every contact again.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl((System.Runtime.CompilerServices.MethodImplOptions)512)] // AggressiveOptimization (not named in netstandard2.1)
    public static DragOcclusionState ComputeState(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        string preferredLabel,
        IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        IReadOnlyDictionary<string, string>? selectedVariantByPartId = null,
        IReadOnlyDictionary<string, double>? servoFractionsByPartId = null)
    {
        Guard.ThrowIfNull(parts);
        Guard.ThrowIfNull(partDefinitionsByName);
        Guard.ThrowIfNull(dragCubesByPartName);
        Guard.ThrowIfNull(preferredLabel);

        var lapDo = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        var byInstanceId = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
            byInstanceId[parts[i].PartInstanceId] = i;

        // Contacts, deduplicated by instance-id pair. Surface wins over stack if the two ends
        // disagree (only the child lists srfN); the surface child is recorded.
        // Plan 468: keyed by the pair of list indices (instance ids are unique in a list), not by the two ids joined into text.
        var contacts = new Dictionary<long, (int A, int B, bool Surface, int SurfaceChild)>(parts.Count + parts.Count / 2);
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i].AttachLinks is not { } links)
                continue;
            foreach (var link in links)
            {
                if (!byInstanceId.TryGetValue(link.OtherInstanceId, out var j) || j == i)
                    continue;
                var (lo, hi) = i < j ? (i, j) : (j, i);
                var key = (long)lo * parts.Count + hi;
                if (contacts.TryGetValue(key, out var existing) && (existing.Surface || !link.IsSurface))
                    continue;
                contacts[key] = (lo, hi, link.IsSurface, link.IsSurface ? i : -1);
            }
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.contacts", ref lapDo);
        var contactArray = new (int A, int B, bool Surface, int SurfaceChild)[contacts.Count];
        contacts.Values.CopyTo(contactArray, 0);
        var contactsOf = ContactsOfParts(contactArray, parts.Count);

        // Labels next: face areas below must come from the cube the sampler will actually use. A
        // Fairing;Clean part is "occupied" when a stack contact lies along its fairing node.
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var cubes = new DragCube?[parts.Count];
        var labelOf = new string?[parts.Count];
        var staticCubes = new Dictionary<string, DragCube>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
        {
            var (label, cube, isStatic) = ChooseCube(i, parts, contactArray, contactsOf, partDefinitionsByName, dragCubesByPartName, preferredLabel, selectedVariantByPartId, servoFractionsByPartId);
            if (label is null || cube is null)
                continue;
            if (isStatic)
                staticCubes[parts[i].PartInstanceId] = cube;
            labels[parts[i].PartInstanceId] = label;
            labelOf[i] = label;
            cubes[i] = cube;
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.labels", ref lapDo);
        var contributions = new Contribution[contactArray.Length];
        for (var k = 0; k < contactArray.Length; k++)
            contributions[k] = ContributionOf(contactArray[k], parts, cubes, partDefinitionsByName);
        var reductions = AssembleReductions(parts, contributions);

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.reductions", ref lapDo);
        // Lifting surfaces that need a free node (capsule bottoms, heat shields): off when a stack
        // contact lies along that node, found the same way as the fairing node above.
        var disabled = new HashSet<string>(StringComparer.Ordinal);
        if (liftingSurfacesByPartName is not null)
        {
            for (var i = 0; i < parts.Count; i++)
            {
                if (StackContactAlong(i, parts, contactArray, contactsOf, partDefinitionsByName, liftingSurfacesByPartName))
                    disabled.Add(parts[i].PartInstanceId);
            }
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.lifting", ref lapDo);
        // Centre-of-pressure offsets (plan 070): where each part's drag acts, in its own axes.
        var centresOfPressure = new Dictionary<string, Vec3>(StringComparer.Ordinal);
        var centresOfLift = new Dictionary<string, Vec3>(StringComparer.Ordinal);
        var noBodyLift = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            if (!partDefinitionsByName.TryGetValue(part.PartName, out var def))
                continue;
            var defFacts = FactsOf(def);
            if (defFacts.CentreOfPressure is { } offset)
                centresOfPressure[part.PartInstanceId] = offset;
            if (defFacts.CentreOfLift is { } liftOffset)
                centresOfLift[part.PartInstanceId] = liftOffset;
            // Struts and fuel lines stretch between two points; their cube box says nothing about the body (plan 120).
            if (defFacts.Compound)
                noBodyLift.Add(part.PartInstanceId);
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.offsets", ref lapDo);
        // Payload fairings (plan 131): the parts inside each shell and the shell's own cube. The state (closed or
        // deployed) is applied per step by FairingAero.Apply; Compute returns it closed-agnostic.
        var fairings = FairingAero.FindEnclosures(parts, cubes);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.fairings", ref lapDo);
        // Cargo and service bays (plan 194): the parts inside each bay; open or closed is applied per step.
        var bays = CargoBayAero.FindEnclosures(parts, cubes, partDefinitionsByName, dragCubesByPartName);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.bays", ref lapDo);

        var result = new VesselDragOcclusion(reductions, labels, disabled,
            CentreOfPressureOffsets: centresOfPressure.Count > 0 ? centresOfPressure : null,
            NoBodyLift: noBodyLift.Count > 0 ? noBodyLift : null,
            Fairings: fairings.Count > 0 ? fairings : null,
            Bays: bays.Count > 0 ? bays : null,
            CentreOfLiftOffsets: centresOfLift.Count > 0 ? centresOfLift : null,
            StaticCubes: staticCubes.Count > 0 ? staticCubes : null);
        var hasEnclosureParts = fairings.Count > 0 || bays.Count > 0;
        if (!hasEnclosureParts)
        {
            // A fairing or bay with no cube of its own measures nothing today but would with another pose, so the craft is asked what it carries, not what it found.
            foreach (var p in parts)
                if (p.Fairing is not null)
                {
                    hasEnclosureParts = true;
                    break;
                }
            hasEnclosureParts |= CargoBayAero.AnyBay(parts, partDefinitionsByName, dragCubesByPartName);
        }
        return new DragOcclusionState(parts, contactArray, contactsOf, cubes, labelOf, contributions, labels, staticCubes, reductions, disabled, servoFractionsByPartId, result) { HasEnclosureParts = hasEnclosureParts };
    }

    /// <summary>What one contact takes from the faces of the two parts it joins (plan 474): the part (list index, -1 for none) and the face of each end, and the area both lose.</summary>
    internal readonly record struct Contribution(int PartA, int FaceA, int PartB, int FaceB, double Overlap);

    /// <summary>Per part, the indices (ascending, so the order of the contact list) of the contacts it is an end of.</summary>
    private static int[][] ContactsOfParts((int A, int B, bool Surface, int SurfaceChild)[] contacts, int partCount)
    {
        var counts = new int[partCount];
        foreach (var c in contacts)
        {
            counts[c.A]++;
            counts[c.B]++;
        }
        var result = new int[partCount][];
        for (var i = 0; i < partCount; i++)
            result[i] = counts[i] == 0 ? Array.Empty<int>() : new int[counts[i]];
        var fill = new int[partCount];
        for (var k = 0; k < contacts.Length; k++)
        {
            result[contacts[k].A][fill[contacts[k].A]++] = k;
            result[contacts[k].B][fill[contacts[k].B]++] = k;
        }
        return result;
    }

    /// <summary>
    /// The label, the cube and whether the cube is one composed for this part (a static cube, not the label's own) that part <paramref name="i"/> flies, from its definition, its stack contacts (the fairing node is occupied when one lies along it),
    /// its variant and, for a servo, its travel fraction. The cube is null (and the label null) for a part with no cubes.
    /// </summary>
    private static (string? Label, DragCube? Cube, bool IsStatic) ChooseCube(
        int i,
        IReadOnlyList<CraftAssemblyPart> parts,
        (int A, int B, bool Surface, int SurfaceChild)[] contacts,
        int[][] contactsOf,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        string preferredLabel,
        IReadOnlyDictionary<string, string>? selectedVariantByPartId,
        IReadOnlyDictionary<string, double>? servoFractionsByPartId)
    {
        var part = parts[i];
        // Plan 2194: a part drawn at another size flies the cubes of its size (its static, shell and label cubes too).
        if (!PartExtentKey.TryGetDragCubes(dragCubesByPartName, part.PartName, part.B9Key, out var partCubes))
            return (null, null, false);
        var occupied = false;
        if (partCubes.ByLabel.ContainsKey("Fairing"))
        {
            partDefinitionsByName.TryGetValue(part.PartName, out var def);
            var fairingDir = NodeDirection(part, DragCubeLabelChoice.FairingNodeKey(def), partDefinitionsByName);
            if (fairingDir.SqrMagnitude > 0)
            {
                foreach (var k in contactsOf[i])
                {
                    var c = contacts[k];
                    if (c.Surface)
                        continue;
                    var toOther = DirectionToOther(part, parts[c.A == i ? c.B : c.A]);
                    if (Vec3.Dot(toOther, fairingDir) > 0.5 * toOther.Magnitude * fairingDir.Magnitude)
                    {
                        occupied = true;
                        break;
                    }
                }
            }
        }
        var label = DragCubeLabelChoice.ChooseLabel(partCubes, preferredLabel, occupied);
        if (!(occupied && partCubes.ByLabel.ContainsKey("Fairing"))
            && partDefinitionsByName.TryGetValue(part.PartName, out var variantDef)
            && PartVariantsData.ReadPart(variantDef) is { } variants)
        {
            string? saved = null;
            selectedVariantByPartId?.TryGetValue(part.PartInstanceId, out saved);
            if (variants.DragLabel(variants.Resolve(saved), partCubes.ByLabel) is { } variantLabel)
                label = variantLabel;
        }
        if (label is null || !partCubes.ByLabel.TryGetValue(label, out var cube))
            return (null, null, false);
        // A variant with something on its fairing node (plan 396): the variant's body plus the shroud.
        if (occupied && partCubes.ByLabel.TryGetValue("Clean", out var cleanCube)
            && partCubes.ByLabel.TryGetValue("Fairing", out var fairingCube)
            && partDefinitionsByName.TryGetValue(part.PartName, out var shroudDef)
            && PartVariantsData.ReadPart(shroudDef) is { } shroudVariants)
        {
            string? savedShroud = null;
            selectedVariantByPartId?.TryGetValue(part.PartInstanceId, out savedShroud);
            if (shroudVariants.DragLabel(shroudVariants.Resolve(savedShroud), partCubes.ByLabel) is { } shroudLabel
                && partCubes.ByLabel.TryGetValue(shroudLabel, out var bodyCube)
                && !ReferenceEquals(bodyCube, cleanCube))
                cube = DragCubeBlend.WithShroud(bodyCube, cleanCube, fairingCube);
        }
        // A robotic servo flies the cube of its position (plan 396): the launch position, or (plan 432) the travel fraction of the coordinate its poses stand at now.
        if (partDefinitionsByName.TryGetValue(part.PartName, out var servoDef)
            && (servoFractionsByPartId is not null && servoFractionsByPartId.TryGetValue(part.PartInstanceId, out var liveFraction)
                ? liveFraction : FactsOf(servoDef).ServoInitialFraction) is { } servoFraction
            && ServoDragCubes.ForFraction(partCubes, servoFraction) is { } servoCube)
            cube = servoCube;
        return (label, cube, !ReferenceEquals(cube, partCubes.ByLabel[label]));
    }

    /// <summary>The faces one contact covers and by how much, from the two parts' poses and cubes (see the class remarks); <c>PartA = -1</c> for a contact that covers nothing.</summary>
    private static Contribution ContributionOf(
        (int A, int B, bool Surface, int SurfaceChild) c,
        IReadOnlyList<CraftAssemblyPart> parts,
        DragCube?[] cubes,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName)
    {
        var none = new Contribution(-1, 0, -1, 0, 0.0);
        if (cubes[c.A] is not { } cubeA || cubes[c.B] is not { } cubeB)
            return none;

        if (c.Surface)
        {
            var child = c.SurfaceChild;
            var parent = child == c.A ? c.B : c.A;
            var childDir = NodeDirection(parts[child], "node_attach", partDefinitionsByName);
            if (childDir.SqrMagnitude == 0)
                childDir = DirectionToOther(parts[child], parts[parent]);
            if (childDir.SqrMagnitude == 0)
                return none;
            var childFace = FindClosestFaceIndex(childDir);
            // Plan 653: a flipped part's own directions are drawn negated along its flip axis, so they go through the flip on the way to the world and back (the cube's faces stay in the unflipped numbers).
            var towardChild = parts[parent].Flipped(parts[parent].LocalPose.Rotation.Inverse.Rotate(
                parts[child].LocalPose.Rotation.Rotate(parts[child].Flipped(childDir)) * -1.0));
            var parentFace = FindClosestFaceIndex(towardChild);
            var childCube = child == c.A ? cubeA : cubeB;
            var parentCube = child == c.A ? cubeB : cubeA;
            var overlap = System.Math.Min(childCube.Faces[childFace].Area, parentCube.Faces[parentFace].Area);
            return overlap > 0 ? new Contribution(child, childFace, -1, 0, overlap) : none;
        }

        int faceA, faceB;
        if (MatchStackNodes(parts[c.A], parts[c.B], partDefinitionsByName) is { } matched)
            (faceA, faceB) = matched;
        else
        {
            var dirA = DirectionToOther(parts[c.A], parts[c.B]);
            var dirB = DirectionToOther(parts[c.B], parts[c.A]);
            if (dirA.SqrMagnitude == 0 || dirB.SqrMagnitude == 0)
                return none;
            faceA = FindClosestFaceIndex(dirA);
            faceB = FindClosestFaceIndex(dirB);
        }
        var stackOverlap = System.Math.Min(cubeA.Faces[faceA].Area, cubeB.Faces[faceB].Area);
        return stackOverlap > 0 ? new Contribution(c.A, faceA, c.B, faceB, stackOverlap) : none;
    }

    /// <summary>The face area reductions of every part from the contacts' contributions, added in the order of the contact list (so the sums round the way the one-pass build did).</summary>
    private static Dictionary<string, double[]> AssembleReductions(IReadOnlyList<CraftAssemblyPart> parts, Contribution[] contributions)
    {
        var reductions = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var c in contributions)
        {
            if (c.PartA >= 0)
                AddReduction(reductions, parts[c.PartA].PartInstanceId, c.FaceA, c.Overlap);
            if (c.PartB >= 0)
                AddReduction(reductions, parts[c.PartB].PartInstanceId, c.FaceB, c.Overlap);
        }
        return reductions;
    }

    /// <summary>True when part <paramref name="i"/> is a lifting surface that needs a free node and a stack contact lies along that node.</summary>
    private static bool StackContactAlong(
        int i,
        IReadOnlyList<CraftAssemblyPart> parts,
        (int A, int B, bool Surface, int SurfaceChild)[] contacts,
        int[][] contactsOf,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName,
        IReadOnlyDictionary<string, LiftingSurfaceEntry> liftingSurfacesByPartName)
    {
        if (!liftingSurfacesByPartName.TryGetValue(parts[i].PartName, out var surface) || surface.RequiredFreeNodeKey is not { } nodeKey)
            return false;
        var dir = NodeDirection(parts[i], nodeKey, partDefinitionsByName);
        if (dir.SqrMagnitude == 0)
            return false;
        foreach (var k in contactsOf[i])
        {
            var c = contacts[k];
            if (c.Surface)
                continue;
            var toOther = DirectionToOther(parts[i], parts[c.A == i ? c.B : c.A]);
            if (Vec3.Dot(toOther, dir) > 0.5 * toOther.Magnitude * dir.Magnitude)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Plan 474: <paramref name="state"/> (from <see cref="ComputeState"/> or an earlier update) brought to <paramref name="parts"/>, the same parts in the same order with other poses (a servo moved some of them), measuring only what a changed pose
    /// or a changed servo position can change: the cube of those parts and of their contact neighbours, the contacts at those parts, and the lifting-surface check of those parts. What does not read poses (the centre-of-pressure and lift offsets, the
    /// no-body-lift set) is kept. The result equals <see cref="Compute"/> of <paramref name="parts"/> (the test asserts it); the face area reductions are added up again in contact order when any contribution changed, so the sums round alike.
    /// Mutates and returns <paramref name="state"/>; null when <paramref name="parts"/> is not the state's list's twin (another count or other ids), when the caller must <see cref="ComputeState"/> afresh.
    /// </summary>
    /// <param name="posesChanged">The indices of the parts whose pose is not the one the state was made at.</param>
    public static DragOcclusionState? Update(
        DragOcclusionState state,
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyList<int> posesChanged,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName,
        IReadOnlyDictionary<string, PartDragCubes> dragCubesByPartName,
        string preferredLabel,
        IReadOnlyDictionary<string, LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        IReadOnlyDictionary<string, string>? selectedVariantByPartId = null,
        IReadOnlyDictionary<string, double>? servoFractionsByPartId = null)
    {
        Guard.ThrowIfNull(state);
        Guard.ThrowIfNull(parts);
        if (parts.Count != state.Parts.Count)
            return null;
        var count = parts.Count;
        var lapDo = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();

        // The parts whose own inputs changed: a new pose, or a servo at another position (its cube is its position's).
        var dirty = new bool[count];
        var dirtyList = new List<int>(posesChanged.Count + 8);
        void Mark(int i)
        {
            if (!dirty[i])
            {
                dirty[i] = true;
                dirtyList.Add(i);
            }
        }
        foreach (var i in posesChanged)
            Mark(i);
        MarkChangedFractions(state, parts, servoFractionsByPartId, Mark);

        // A part's label reads its contact neighbours' positions (the fairing node), so the neighbours of a dirty part choose again too.
        var choose = new List<int>(dirtyList.Count * 3);
        var chooseMark = new bool[count];
        foreach (var d in dirtyList)
        {
            if (!chooseMark[d])
            {
                chooseMark[d] = true;
                choose.Add(d);
            }
            foreach (var k in state.ContactsOf[d])
            {
                var c = state.Contacts[k];
                var other = c.A == d ? c.B : c.A;
                if (!chooseMark[other])
                {
                    chooseMark[other] = true;
                    choose.Add(other);
                }
            }
        }

        var cubeChanged = new List<int>();
        Dictionary<string, string>? labels = null;
        Dictionary<string, DragCube>? staticCubes = null;
        foreach (var i in choose)
        {
            var (label, cube, isStatic) = ChooseCube(i, parts, state.Contacts, state.ContactsOf, partDefinitionsByName, dragCubesByPartName, preferredLabel, selectedVariantByPartId, servoFractionsByPartId);
            var id = parts[i].PartInstanceId;
            if (!ReferenceEquals(cube, state.Cubes[i]))
            {
                state.Cubes[i] = cube;
                cubeChanged.Add(i);
            }
            if (!string.Equals(label, state.LabelOf[i], StringComparison.Ordinal))
            {
                state.LabelOf[i] = label;
                labels ??= new Dictionary<string, string>(state.Labels, StringComparer.Ordinal);
                if (label is null)
                    labels.Remove(id);
                else
                    labels[id] = label;
            }
            var wasStatic = state.StaticCubes.TryGetValue(id, out var oldStatic);
            var nowStatic = isStatic && cube is not null;
            if (nowStatic != wasStatic || (nowStatic && !ReferenceEquals(oldStatic, cube)))
            {
                staticCubes ??= new Dictionary<string, DragCube>(state.StaticCubes, StringComparer.Ordinal);
                if (nowStatic)
                    staticCubes[id] = cube!;
                else
                    staticCubes.Remove(id);
            }
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.upd-labels", ref lapDo);

        // The contacts at a part whose pose or cube changed.
        var contactMark = new HashSet<int>();
        foreach (var d in dirtyList)
            foreach (var k in state.ContactsOf[d])
                contactMark.Add(k);
        foreach (var d in cubeChanged)
            foreach (var k in state.ContactsOf[d])
                contactMark.Add(k);
        var contributionChanged = false;
        foreach (var k in contactMark)
        {
            var now = ContributionOf(state.Contacts[k], parts, state.Cubes, partDefinitionsByName);
            if (!now.Equals(state.Contributions[k]))
            {
                state.Contributions[k] = now;
                contributionChanged = true;
            }
        }
        var reductions = contributionChanged ? AssembleReductions(parts, state.Contributions) : state.Reductions;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.upd-reductions", ref lapDo);

        // Lifting surfaces that need a free node: only a part whose stack contacts' directions moved can change its answer.
        HashSet<string>? disabled = null;
        if (liftingSurfacesByPartName is not null)
        {
            foreach (var i in choose)
            {
                var id = parts[i].PartInstanceId;
                var off = StackContactAlong(i, parts, state.Contacts, state.ContactsOf, partDefinitionsByName, liftingSurfacesByPartName);
                if (off != state.Disabled.Contains(id))
                {
                    disabled ??= new HashSet<string>(state.Disabled, StringComparer.Ordinal);
                    if (off)
                        disabled.Add(id);
                    else
                        disabled.Remove(id);
                }
            }
        }

        // The enclosures of fairings and bays read every part's pose against the shell; they are measured again (a craft with none pays one pass over its parts).
        var fairings = state.HasEnclosureParts ? FairingAero.FindEnclosures(parts, state.Cubes) : Array.Empty<FairingEnclosure>();
        var bays = state.HasEnclosureParts ? CargoBayAero.FindEnclosures(parts, state.Cubes, partDefinitionsByName, dragCubesByPartName) : Array.Empty<BayEnclosure>();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("do.upd-enclosures", ref lapDo);

        state.Labels = labels ?? state.Labels;
        state.StaticCubes = staticCubes ?? state.StaticCubes;
        state.Reductions = reductions;
        state.Disabled = disabled ?? state.Disabled;
        state.Parts = parts;
        state.Fractions = servoFractionsByPartId;
        var previous = state.Result;
        state.Result = new VesselDragOcclusion(state.Reductions, state.Labels, state.Disabled,
            CentreOfPressureOffsets: previous.CentreOfPressureOffsets,
            NoBodyLift: previous.NoBodyLift,
            Fairings: fairings.Count > 0 ? fairings : null,
            Bays: bays.Count > 0 ? bays : null,
            CentreOfLiftOffsets: previous.CentreOfLiftOffsets,
            StaticCubes: state.StaticCubes.Count > 0 ? state.StaticCubes : null);
        return state;
    }

    /// <summary>Marks the parts whose servo position (the travel fraction their cube follows) is not the one the state was made with.</summary>
    private static void MarkChangedFractions(
        DragOcclusionState state, IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyDictionary<string, double>? now, Action<int> mark)
    {
        var before = state.Fractions;
        if (ReferenceEquals(before, now))
            return;
        if (state.IndexById is null)
        {
            var index = new Dictionary<string, int>(parts.Count, StringComparer.Ordinal);
            for (var i = 0; i < parts.Count; i++)
                index[parts[i].PartInstanceId] = i;
            state.IndexById = index;
        }
        if (now is not null)
        {
            foreach (var (id, fraction) in now)
            {
                // Identity of the stored number, not closeness: the same fraction gives the same cube.
                if (before is not null && before.TryGetValue(id, out var was) && was.Equals(fraction))
                    continue;
                if (state.IndexById.TryGetValue(id, out var i))
                    mark(i);
            }
        }
        if (before is not null)
        {
            foreach (var id in before.Keys)
            {
                if ((now is null || !now.ContainsKey(id)) && state.IndexById.TryGetValue(id, out var i))
                    mark(i);
            }
        }
    }

    /// <summary>
    /// The faces two stack-attached parts touch through, found from their definitions' stack nodes (plan 132): of every
    /// pair of one stack node on each part whose world directions oppose, the pair whose world positions lie closest
    /// together; each part's face is the one its node points along. Null when either part has no definition or no
    /// opposing pair exists (the caller then falls back to the direction between the two origins).
    /// <para>
    /// Why not the direction between origins: a node may sit at the part origin. The Poodle's top node is at 0|0|0, so a
    /// 0.6 m flat tank whose origin lies 0.18 m below that point is "below" it by origin, and the Poodle's bottom face
    /// was reduced instead of its top. Why not the craft's node key: the two craft writers disagree on what the key
    /// names (see the class remarks); node positions do not depend on that.
    /// </para>
    /// </summary>
    private static (int FaceA, int FaceB)? MatchStackNodes(CraftAssemblyPart a, CraftAssemblyPart b,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName)
    {
        if (!partDefinitionsByName.TryGetValue(a.PartName, out var defA)
            || !partDefinitionsByName.TryGetValue(b.PartName, out var defB))
            return null;
        var nodesA = FactsOf(defA).StackNodes;
        var nodesB = FactsOf(defB).StackNodes;
        var best = double.PositiveInfinity;
        (int, int)? result = null;
        var between = b.LocalPose.Position - a.LocalPose.Position;
        var towardB = between.SqrMagnitude > 0 ? between.Normalized : Vec3.Zero;
        foreach (var na in nodesA)
        {
            var dirA = new Vec3(na.DirX, na.DirY, na.DirZ);
            if (dirA.SqrMagnitude == 0)
                continue;
            var worldDirA = a.LocalPose.Rotation.Rotate(a.Flipped(dirA)).Normalized;
            var worldPosA = a.LocalPose.Position + a.LocalPose.Rotation.Rotate(a.Flipped(new Vec3(na.PosX, na.PosY, na.PosZ)));
            foreach (var nb in nodesB)
            {
                var dirB = new Vec3(nb.DirX, nb.DirY, nb.DirZ);
                if (dirB.SqrMagnitude == 0)
                    continue;
                var worldDirB = b.LocalPose.Rotation.Rotate(b.Flipped(dirB)).Normalized;
                if (Vec3.Dot(worldDirA, worldDirB) > -0.5)
                    continue;
                var worldPosB = b.LocalPose.Position + b.LocalPose.Rotation.Rotate(b.Flipped(new Vec3(nb.PosX, nb.PosY, nb.PosZ)));
                // Nodes at equal distances (a definition that puts every node at its origin) are told apart by which
                // pair faces the other part's origin, the old rule; the 1e-4 m weight lets it decide ties only.
                var distance = (worldPosA - worldPosB).Magnitude - 1e-4 * Vec3.Dot(worldDirA, towardB);
                if (distance < best)
                {
                    best = distance;
                    result = (FindClosestFaceIndex(dirA), FindClosestFaceIndex(dirB));
                }
            }
        }
        return result;
    }

    /// <summary>Direction from <paramref name="part"/>'s origin to <paramref name="other"/>'s, in <paramref name="part"/>'s frame.</summary>
    private static Vec3 DirectionToOther(CraftAssemblyPart part, CraftAssemblyPart other)
        => part.Flipped(part.LocalPose.Rotation.Inverse.Rotate(other.LocalPose.Position - part.LocalPose.Position));

    private static Vec3 NodeDirection(CraftAssemblyPart part, string nodeKey,
        IReadOnlyDictionary<string, PartDefinition> partDefinitionsByName)
    {
        if (!partDefinitionsByName.TryGetValue(part.PartName, out var def))
            return Vec3.Zero;
        return FactsOf(def).FirstDirectionByKey.TryGetValue(nodeKey, out var direction) ? direction : Vec3.Zero;
    }

    /// <summary>
    /// The face index (0..5) whose outward normal is closest to the given direction (dot product
    /// maximised), using <see cref="DragCubeSampler.FaceNormals"/>.
    /// </summary>
    private static int FindClosestFaceIndex(Vec3 directionPartFrame)
    {
        var bestIdx = 0;
        var bestDot = double.NegativeInfinity;
        for (var i = 0; i < DragCubeSampler.FaceNormals.Count; i++)
        {
            var dot = Vec3.Dot(DragCubeSampler.FaceNormals[i], directionPartFrame);
            if (dot > bestDot)
            {
                bestDot = dot;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private static void AddReduction(Dictionary<string, double[]> reductions, string partInstanceId, int faceIdx, double amount)
    {
        if (!reductions.TryGetValue(partInstanceId, out var arr))
        {
            arr = new double[6];
            reductions[partInstanceId] = arr;
        }
        arr[faceIdx] += amount;
    }

    /// <summary>
    /// A part's <c>CoPOffset = x, y, z</c> (plan 070), in the part's own axes (the frame its drag cube
    /// and attach nodes use, +Y the stack axis); null when absent, unparseable or zero. On 69 part
    /// files of the reference install; the heat shields put it toward the craft they protect
    /// (<c>HeatShield1</c>: 0, 1.0, 0), which is what makes a capsule fly shield first. Meaning
    /// "where this part's drag acts" is [P] — the key name, and the stability it produces.
    /// </summary>
    public static Vec3? ReadCentreOfPressureOffset(PartDefinition definition) => ReadOffset(definition, "CoPOffset");

    /// <summary>
    /// A part's <c>CoLOffset = x, y, z</c> (plan 233), in the part's own axes; null when absent, unparseable or zero.
    /// On 63 part files of the reference install (wings and control surfaces; values up to 1.2 m). Meaning "where
    /// this part's lift acts" is [P] — the key name, and the stability it produces against the owner's reference.
    /// </summary>
    public static Vec3? ReadCentreOfLiftOffset(PartDefinition definition) => ReadOffset(definition, "CoLOffset");

    /// <summary>
    /// A part's <c>CoMOffset = x, y, z</c> (plan 297), in the part's own axes; null when absent, unparseable or zero. On 79 part files of the reference
    /// install (every wing and control surface, equal to its <c>CoLOffset</c>). Meaning "where this part's mass sits" is [P]: the key name, and the
    /// fuel-independent pitch stability it produces on the stock plane.
    /// </summary>
    public static Vec3? ReadCentreOfMassOffset(PartDefinition definition) => ReadOffset(definition, "CoMOffset");

    private static Vec3? ReadOffset(PartDefinition definition, string key)
    {
        var values = definition.SourceNode.GetValues(key);
        if (values.Count == 0)
            return null;
        var fields = values[0].Split(',');
        if (fields.Length != 3)
            return null;
        var v = new double[3];
        for (var i = 0; i < 3; i++)
        {
            if (!double.TryParse(fields[i].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                return null;
        }
        var offset = new Vec3(v[0], v[1], v[2]);
        return offset.SqrMagnitude > 0 ? offset : null;
    }
}
