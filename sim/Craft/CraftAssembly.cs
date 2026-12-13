// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Craft;

/// <summary>
/// One part instance in a rigid craft assembly snapshot (editor/assembly space). <c>Flag</c> (plan 350) is the part's flag url: its own <c>flag</c> pair, else the craft's
/// <c>missionFlag</c>; null means the agency flag. <c>FlagShown</c> and <c>FlagMirrored</c> are the part's <c>FlagDecal</c> switches (<c>flagDisplayed</c>, <c>isMirrored</c>);
/// null is the default (shown, not mirrored). <c>CrewMassKg</c> (plan 471) is the part of <c>MassKg</c> that is the people seated in the part (each adds the config's <c>kerbalCrewMass</c>):
/// the session adds it when crew is seated or leaves, the live-mass refresh keeps it, and a save writes the mass without it.
/// </summary>
public readonly record struct CraftAssemblyPart(
    string PartInstanceId,
    string PartName,
    Pose LocalPose,
    double? MassKg,
    int? Stage = null,
    double? AftExtentBelowOrigin = null,
    string? ParentInstanceId = null,
    IReadOnlyList<CraftAttachLink>? AttachLinks = null,
    string? FuelLineTargetInstanceId = null,
    FairingShell? Fairing = null,
    LinkedMeshAttachment? LinkedMesh = null,
    Vec3? CoMOffset = null,
    string? StrutTargetInstanceId = null,
    string? Flag = null,
    bool? FlagShown = null,
    bool? FlagMirrored = null,
    double CrewMassKg = 0.0,
    string? Variant = null, // plan 514: the saved variant name (null: the default), for the variant's own extent box
    bool? CrossFeed = null, // plan 634: crossfeed through a decoupler or pylon (<c>ModuleToggleCrossfeed</c>): true lets fuel flow through it; null = the part has no toggle
    int MirrorAxis = -1, // plan 638: the part is a reflection: its geometry is negated along this local axis (0 to 2) before LocalPose turns it (craft file <c>mir</c> = 1,1,-1); -1: not flipped
    IReadOnlyList<Periapsis.Data.Config.ConfigNode>? KeptModules = null, // plan 663: the MODULE nodes of the craft or save this build does not implement, kept as read and written back as read (null: none)
    string? B9Key = null, // plan 679: the extent key suffix of the objects the part's saved B9 subtypes hide (PartDefinition.B9ExtentKey), for their own hull, box and drag cube; null: the default's
    bool? ShroudHidden = null, // plan 930: the player hid the part's shroud (ModuleJettison shroudHideOverride = True); null: shown
    bool? CradleReleased = null, // plan 1070: the part's cradle (PartCradle) left as its own debris vessel: its mass is gone from this part and its model object is not drawn; null: still on
    bool? CradleOnly = null, // plan 1070: this part IS that released cradle (the debris vessel's one part): it draws only the model object the part's cradle names; null: a whole part
    string? JettisonedObjects = null, // plan 1534: the model objects (comma separated names) a module of the part let go of as a debris vessel: their mass is gone from this part and they are not drawn; null: still on
    string? JettisonOnly = null, // plan 1534: this part IS those released objects (the debris vessel's one part): it draws only the objects named here; null: a whole part
    string? SymmetryGroupId = null, // plan 1732: the part's symmetry set (CraftSymmetryGroups), so a steering setting reaches its counterparts; null: no counterpart
    double EngineThrustFactor = 1.0, // plan 2055: the part's stock engine thrust as a DLL module's rescale left it, over the config's (1 = stock; thrust and fuel flow follow it)
    double ExternalMassKg = 0.0, // what a mod's module (KIS's inventory) added to or took from the part's mass in flight since the craft was built (signed); part of MassKg, kept by the live-mass refresh
    double ModelScale = 1.0) // plan 2168: the factor a DLL module's rescale (TweakScale) drew the part at against its stock size, as the editor draws it (1 = stock); the head scales the part's model by it
{
    /// <summary>
    /// A point or vector given in the part's own axes, with the part's flip applied (plan 638): the component along <see cref="MirrorAxis"/> negated. The identity for a part that is not flipped.
    /// Call it wherever a point of the part's own geometry (a hull corner, a box centre, a mass offset, a node position) is carried to the assembly frame, before <c>LocalPose.Rotation.Rotate</c>.
    /// </summary>
    public Vec3 Flipped(Vec3 local) => MirrorAxis switch
    {
        0 => new Vec3(-local.X, local.Y, local.Z),
        1 => new Vec3(local.X, -local.Y, local.Z),
        2 => new Vec3(local.X, local.Y, -local.Z),
        _ => local,
    };

    /// <summary>
    /// The catalogue's definition of this part bound to the part switch subtypes it is set to (plan 1390): its modules as the active subtypes' <c>MODULE { IDENTIFIER, DATA }</c> patches leave
    /// them. The part's own definition when it has no switcher or none of its choices differs from the default.
    /// </summary>
    public PartDefinition BoundDefinition(PartDefinition catalogueDefinition) => catalogueDefinition.WithSavedB9(KeptModules).WithSavedAttachNodes(KeptModules); // plan 1776

    /// <summary>
    /// The key a by-part-name table of data read from a bound definition files this part under (plan 1390): the part's name alone when it keeps no part switch choice, else the name and the choices.
    /// A table built for the default subtypes is looked up by <see cref="PartName"/>; one built for the subtypes parts are set to is looked up by this first.
    /// </summary>
    public string BoundName
    {
        get
        {
            if (PartName is null || B9PartSwitch.ChoicesOf(KeptModules) is not { } choices)
                return PartName ?? "";
            return PartName + "\u001d" + string.Join("\u001e", choices.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "\u001f" + p.Value));
        }
    }

    /// <summary>
    /// The part a compound part (fuel line or strut) reaches (plan 336): the fuel line's or the strut's target, whichever it carries, or null.
    /// Both draw the same way; only a fuel line moves fuel (<see cref="FuelLineTargetInstanceId"/>), only a strut is a rigid link (<see cref="StrutTargetInstanceId"/>).
    /// </summary>
    public string? LinkTargetInstanceId => FuelLineTargetInstanceId ?? StrutTargetInstanceId;

    /// <summary>
    /// Where this part's mass sits (plan 297, <c>[P]</c>): the part origin plus its config <c>CoMOffset</c> (part axes) carried through the part's
    /// rotation, in the same assembly frame as <see cref="LocalPose"/>. The centre of mass and the moment of inertia weight this point, not the origin.
    /// Wing parts declare an offset equal to their <c>CoLOffset</c> (up to 1.2 m), so their lift and their mass act at the same place.
    /// </summary>
    public Vec3 MassPoint => CoMOffset is { } o ? LocalPose.Position + LocalPose.Rotation.Rotate(Flipped(o)) : LocalPose.Position;

    /// <summary>
    /// The one place a part definition becomes the <see cref="CoMOffset"/> a <see cref="CraftAssemblyPart"/> carries (plan 303). Flight assembly
    /// (<see cref="CraftAssembly.Build"/>) and the editor snapshot (<see cref="EditorAssemblyDraft.Snapshot"/>) both call it, so the editor and
    /// flight centres of mass use the same mass-point rule (this offset through <see cref="MassPoint"/> and <see cref="CraftAssembly.ComputeCom"/>).
    /// </summary>
    public static Vec3? CoMOffsetOf(Periapsis.Data.Parts.PartDefinition? definition) =>
        definition is null ? null : Periapsis.Sim.Aero.DragOcclusion.ReadCentreOfMassOffset(definition);
}

/// <summary>
/// One occupied attachment node of a part (plan 048): which of this part's nodes touches which
/// other part. Read from the craft's <c>attN</c> (stack) and <c>srfN</c> (surface) values. A craft
/// writes node ids short (<c>bottom</c>, <c>srfAttach</c>); <see cref="NodeKey"/> holds the
/// part-definition key they name (<c>node_stack_bottom</c>, <c>node_attach</c>) so it can be looked
/// up in <see cref="PartDefinition.GetAttachmentNodes"/> directly.
/// </summary>
public readonly record struct CraftAttachLink(string NodeKey, string OtherInstanceId, bool IsSurface);

/// <summary>
/// Rigid bookkeeping snapshot of a craft: per-part poses from craft <c>pos</c>/<c>rot</c>
/// and mass-weighted centre of mass. No joint solver.
/// </summary>
public sealed class CraftAssembly
{
    public CraftAssembly(
        int rootIndex,
        IReadOnlyList<CraftAssemblyPart> parts,
        Vec3 centreOfMass,
        IReadOnlyList<string> unresolvedLinks)
    {
        RootIndex = rootIndex;
        Parts = parts ?? throw new ArgumentNullException(nameof(parts));
        CentreOfMass = centreOfMass;
        UnresolvedLinks = unresolvedLinks ?? Array.Empty<string>();
        AftClearance = AftClearanceFromCentreOfMass(Parts, CentreOfMass);
    }

    /// <summary>Index of the first PART (document order); treated as root for bookkeeping.</summary>
    public int RootIndex { get; }

    public IReadOnlyList<CraftAssemblyPart> Parts { get; }

    /// <summary>
    /// Mass-weighted CoM over parts with known positive catalogue mass.
    /// If no positive masses: average of part positions; if no parts: origin.
    /// </summary>
    public Vec3 CentreOfMass { get; }

    /// <summary>Link tokens that did not match any part instance id (warnings only).</summary>
    public IReadOnlyList<string> UnresolvedLinks { get; }

    /// <summary>
    /// Distance, along the assembly's own nose axis (assembly +Y, per
    /// <see cref="AssemblyToBodyBasis"/>), from <see cref="CentreOfMass"/> back to the aft-most
    /// (lowest-Y, engine-end) part origin. See <see cref="AftClearanceFromCentreOfMass"/> for the
    /// formula and the approximation it makes.
    /// </summary>
    public double AftClearance { get; }

    /// <summary>
    /// Build assembly from craft file poses. Catalogue optional (masses null when absent).
    /// Missing pos → origin; missing/invalid rot → identity (0,0,0,1).
    /// </summary>
    /// <param name="resourceDensities">
    /// Resource name → density (kg/unit), the same map already threaded through
    /// <c>CraftSpawn</c>/<c>DemoFreePlaySession</c>/<c>tools/Headless</c> and consumed by
    /// <c>CraftMassEstimate.EstimateWetMass</c>. When <c>null</c> (the default), every
    /// <see cref="CraftAssemblyPart.MassKg"/> is dry (catalogue) mass only — <b>byte-identical</b> to
    /// this method's behaviour before this parameter existed (docs/plans/020-vessel-attitude-
    /// dynamics-task.md, Block 7: this is a strictly additive, opt-in change).
    /// <para>
    /// When non-null (including an empty dictionary — see below), each part's weighted mass becomes
    /// <c>dry mass (as above) + Σ density × amount</c> over that part instance's resources, resolved
    /// via <see cref="CraftResourceBuilder.ResourcesForInstance"/> (instance <c>RESOURCE</c> nodes,
    /// falling back to the catalogue definition's). This fixes both <see cref="CentreOfMass"/> (dry-
    /// mass-only weighting pulls CoM toward dry-heavy parts like engines, away from mostly-fuel-mass
    /// tanks) and <c>MomentOfInertia.Compute</c>, which weights by the same <c>MassKg</c> field.
    /// </para>
    /// <para>
    /// A resource name absent from <paramref name="resourceDensities"/> is skipped (contributes 0),
    /// mirroring <c>CraftMassEstimate.EstimateWetMass</c> exactly — it does not fall back to
    /// <see cref="CraftResourceBuilder.DefaultUnknownDensity"/> (that default is a
    /// <c>CraftResourceBuilder.BuildInventory</c>-only convention, not shared here). An
    /// <b>empty</b> dictionary therefore treats every resource as unknown and contributes zero
    /// resource mass everywhere — i.e. it behaves exactly like dry-mass-only weighting for the
    /// resource term, which is why "null" and "empty" both collapse to the pre-Block-7 numbers.
    /// </para>
    /// <para>
    /// Edge case: a part whose catalogue mass is absent/non-positive (dry mass excluded, as today)
    /// but whose resources resolve to a positive mass now still <em>contributes</em> to the weighted
    /// sum, using resource mass alone — it is only excluded when its total resolvable mass (dry +
    /// resource) is exactly zero or entirely unresolvable, matching <see cref="ComputeCom"/>'s
    /// "positive total mass" test.
    /// </para>
    /// <para>
    /// This is the <em>spawn</em> mass distribution only: <c>MassKg</c> holds the initial propellant. Plan 232: once
    /// the vessel flies, <c>LiveMassRefresh</c> rewrites each owning part's mass as its dry mass plus the contents its
    /// tanks hold now, so the centre of mass and moment of inertia follow the propellant left. Do not add current
    /// contents to a part list that came from here.
    /// </para>
    /// </param>
    public static CraftAssembly Build(
        CraftDocument craft,
        IReadOnlyDictionary<string, PartDefinition>? catalogue = null,
        IReadOnlyDictionary<string, double>? resourceDensities = null)
    {
        Guard.ThrowIfNull(craft);
        if (craft.Parts.Count == 0)
            return new CraftAssembly(0, Array.Empty<CraftAssemblyPart>(), Vec3.Zero, Array.Empty<string>());

        var idSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in craft.Parts)
            idSet.Add(p.PartValue);

        // The parent is the part whose `link` lists this one. attN alone cannot say which occupied
        // node faces the parent: a root part lists its children there too (the stock Aeris 3A root
        // cockpit has `attN = bottom,<child>`), so reading attN[0] made a child the root's parent.
        // attN stays the fallback for documents that carry no `link` values; when links exist, a
        // part no one links to is a root.
        var parentByChild = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in craft.Parts)
        {
            foreach (var link in p.Links)
            {
                if (idSet.Contains(link) && !parentByChild.ContainsKey(link))
                    parentByChild[link] = p.PartValue;
            }
        }

        // A fuel line names its target by the numeric id suffix of the target's part value
        // (docs/01 §12.6.5), so index parts by that suffix.
        var instanceBySuffix = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in craft.Parts)
        {
            var us = p.PartValue.LastIndexOf('_');
            if (us >= 0 && us < p.PartValue.Length - 1)
                instanceBySuffix.TryAdd(p.PartValue.Substring(us + 1), p.PartValue);
        }

        var parts = new List<CraftAssemblyPart>(craft.Parts.Count);
        var unresolved = new List<string>();
        var unresolvedSet = new HashSet<string>(StringComparer.Ordinal);
        var symmetryGroups = CraftSymmetryGroups.Of(craft); // plan 1732

        for (var i = 0; i < craft.Parts.Count; i++)
        {
            var cp = craft.Parts[i];
            var pose = ReadPose(cp);

            PartDefinition? def = null;
            double? dryMassKg = null;
            if (catalogue is not null && catalogue.TryGetValue(cp.GetPartName(), out var foundDef))
            {
                // Plan 673: a B9 switcher's saved subtype (currentSubtype) decides the part's mass and resources; the catalogue's definition is the default subtype's.
                foundDef = foundDef.WithB9Choices(B9PartSwitch.SavedChoices(cp.ChildNodes));
                def = foundDef;
                // Plan 1778: a part a mod module sizes weighs what the module reports (the draft's mass, CraftModuleMass.Bind).
                if (CraftModuleMass.Bind(cp, foundDef, catalogue).MassTonnes is double m && m > 0)
                {
                    // Plan 209: the selected variant's mass delta (tonnes) rides on the part's own mass.
                    var variantDelta = PartVariantsData.ReadPart(foundDef) is { } variants
                        ? PartVariantsData.MassDeltaTonnes(variants, cp) : 0.0;
                    // Plan 378: a closed payload fairing carries its panels' mass until it deploys.
                    var shellTonnes = FairingShell.FromCraftPart(cp) is { } closedShell ? closedShell.ShellMassTonnes(FairingShell.UnitAreaMassOf(foundDef)) : 0.0;
                    dryMassKg = Units.MassUnits.TonnesToKg(System.Math.Max(0.0, m + variantDelta + shellTonnes));
                }
            }

            double? mass = dryMassKg;
            if (resourceDensities is not null)
            {
                var resourceMass = ResourceMassForPart(cp, def, resourceDensities, catalogue);
                var total = (dryMassKg ?? 0) + resourceMass;
                mass = total > 0 ? total : null;
            }

            var modelScale = catalogue is null ? 1.0 : CraftModuleMass.ModelScale(cp, def, catalogue); // plan 2168

            parts.Add(new CraftAssemblyPart(
                cp.PartValue, cp.GetPartName(), pose, mass, ReadStage(cp),
                AftExtentBelowOrigin(def?.WithVariant(PartVariantsData.SavedSelection(cp))) is { } stockAft ? stockAft * modelScale : null, // plan 380: the saved variant's nodes; plan 2184: at the part's size
                ParentInstanceId: parentByChild.TryGetValue(cp.PartValue, out var linkedParent)
                    ? linkedParent
                    : parentByChild.Count > 0 ? null : ReadParentInstanceId(cp),
                AttachLinks: ReadAttachLinks(cp, idSet),
                FuelLineTargetInstanceId: cp.FuelLineTarget is { } tgt
                    && IsFuelLine(def, cp.GetPartName())
                    && instanceBySuffix.TryGetValue(tgt, out var tgtInstance)
                    ? tgtInstance
                    : null,
                Fairing: FairingShell.FromCraftPart(cp),
                LinkedMesh: LinkedMeshAttachment.FromCraftPart(cp, def),
                CoMOffset: CraftAssemblyPart.CoMOffsetOf(def),
                StrutTargetInstanceId: cp.FuelLineTarget is { } strutTgt
                    && IsStrut(def, cp.GetPartName())
                    && instanceBySuffix.TryGetValue(strutTgt, out var strutInstance)
                    ? strutInstance
                    : null,
                Flag: cp.Flag ?? craft.MissionFlag,
                FlagShown: ReadDecalSwitch(cp, "flagDisplayed") is false ? false : null,
                FlagMirrored: ReadDecalSwitch(cp, "isMirrored") is true ? true : null,
                Variant: PartVariantsData.SavedSelection(cp),
                CrossFeed: PartCrossfeed.EffectiveOf(def, cp.CrossfeedStatus),
                MirrorAxis: cp.MirrorAxis,
                SymmetryGroupId: symmetryGroups[i],
                EngineThrustFactor: catalogue is null ? 1.0 : CraftModuleMass.EngineThrustFactor(cp, def, catalogue), // plan 2055: a rescaled engine's thrust
                ModelScale: modelScale, // plan 2168: a rescaled part is drawn at its size
                KeptModules: catalogue is null ? null : ModuleSupport.For(catalogue).KeptNodesOf(cp.ChildNodes),
                B9Key: Periapsis.Data.Parts.PartExtentKey.WithSize(def?.B9ExtentKey, modelScale), // plan 2168: a rescaled part's box and hull are its stock ones at its size
                ShroudHidden: ReadShroudHidden(cp) ? true : null));

            foreach (var link in cp.Links)
            {
                if (!idSet.Contains(link) && unresolvedSet.Add(link))
                    unresolved.Add(link);
            }
        }

        var com = ComputeCom(parts);
        return new CraftAssembly(rootIndex: 0, parts, com, unresolved);
    }

    /// <summary>True when the craft part's <c>ModuleJettison</c> says <c>shroudHideOverride = True</c> (plan 930).</summary>
    private static bool ReadShroudHidden(CraftPart part)
    {
        foreach (var node in part.ChildNodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = node.GetValues("name");
            if (names.Count > 0 && string.Equals(names[0].Trim(), PartShroud.ModuleName, StringComparison.Ordinal) && CraftDeployStates.TryReadBool(node, PartShroud.HideKey) is true)
                return true;
        }
        return false;
    }

    /// <summary>A switch of the part's <c>FlagDecal</c> module (plan 350), or null when the part has none or it does not say.</summary>
    private static bool? ReadDecalSwitch(CraftPart part, string key)
    {
        foreach (var node in part.ChildNodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = node.GetValues("name");
            if (names.Count > 0 && string.Equals(names[0].Trim(), FlagDecalData.ModuleName, StringComparison.Ordinal))
                return CraftDeployStates.TryReadBool(node, key);
        }
        return null;
    }

    public static CraftAssembly Build(
        CraftDocument craft,
        PartCatalogue catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities = null) =>
        Build(craft, catalogue.ByName, resourceDensities);

    /// <summary>
    /// Sum <c>density × amount</c> over a craft part instance's resources (instance <c>RESOURCE</c>
    /// nodes, falling back to <paramref name="definition"/>'s when absent — see
    /// <see cref="CraftResourceBuilder.ResourcesForInstance"/>). A resource name not present in
    /// <paramref name="resourceDensities"/> is skipped (contributes 0), mirroring
    /// <c>CraftMassEstimate.EstimateWetMass</c> exactly rather than
    /// <see cref="CraftResourceBuilder.DefaultUnknownDensity"/>.
    /// </summary>
    private static double ResourceMassForPart(
        CraftPart craftPart,
        PartDefinition? definition,
        IReadOnlyDictionary<string, double> resourceDensities,
        IReadOnlyDictionary<string, PartDefinition>? catalogue)
    {
        double resourceMass = 0;
        foreach (var spec in CraftResourceBuilder.ResourcesForSpawn(craftPart, definition, catalogue)) // plan 2332 (G): the spawn's tanks, as BuildInventory has them
        {
            if (resourceDensities.TryGetValue(spec.Name, out var density) && density > 0 && spec.Amount > 0)
                resourceMass += density * spec.Amount;
        }
        return resourceMass;
    }

    private static Pose ReadPose(CraftPart part)
    {
        var posArr = part.Position;
        var pos = posArr is { Length: 3 }
            ? new Vec3(posArr[0], posArr[1], posArr[2])
            : Vec3.Zero;

        var rotArr = part.Rotation;
        Quat rot;
        if (rotArr is { Length: 4 })
            rot = new Quat(rotArr[0], rotArr[1], rotArr[2], rotArr[3]);
        else
            rot = Quat.Identity;

        return new Pose(pos, rot);
    }

    /// <summary>
    /// Rebase a part list so every <see cref="CraftAssemblyPart.LocalPose"/> position is
    /// expressed relative to <paramref name="centreOfMass"/>, in ASSEMBLY FRAME.
    /// </summary>
    /// <remarks>
    /// <paramref name="centreOfMass"/> (typically <see cref="CentreOfMass"/>, via
    /// <see cref="ComputeCom"/>) is computed from raw assembly-frame
    /// <see cref="CraftAssemblyPart.LocalPose"/> positions, before any change of basis. This
    /// method must run on that same assembly-frame data — subtracting a position expressed in
    /// one frame from a CoM expressed in another produces a plausible-looking but wrong pivot,
    /// with no runtime error to catch it. Callers that need vessel-body-frame output (e.g.
    /// <c>Periapsis.Sim.Presentation.SimPresentationAdapter.BuildRenderParts</c>) must call this
    /// method first and apply <see cref="AssemblyToBodyPose"/> to the rebased list afterwards,
    /// not the reverse.
    /// Only the position component changes; <see cref="Pose.Rotation"/> is untouched — a part's
    /// orientation does not depend on where the assembly's origin sits.
    /// </remarks>
    /// <param name="parts">Assembly-frame parts (e.g. <see cref="Parts"/>).</param>
    /// <param name="centreOfMass">Assembly-frame centre of mass to rebase against.</param>
    /// <returns>A new list with each part's position shifted by <c>-centreOfMass</c>.</returns>
    /// <summary>
    /// How far a part's geometry reaches <b>below its own origin</b>, in metres (never negative),
    /// taken as the lowest of its <c>node_stack_*</c> attachment points. Null when there is no
    /// definition for the part or it declares no node below the origin.
    /// <para>
    /// This exists because a part's origin is not its bottom. The stock LV-T45's origin <i>is</i> its
    /// top attach node (<c>node_stack_top = 0,0,0</c>) and its bell reaches to
    /// <c>node_stack_bottom = 0,-1.63,0</c> — so treating the origin as the aft end of the craft put
    /// the whole engine 1.63 m below the pad. Attachment nodes are the geometry information the part
    /// configs actually carry; there is no bounding box in the part data to use instead.
    /// </para>
    /// </summary>
    internal static double? AftExtentBelowOrigin(PartDefinition? definition)
    {
        if (definition is null)
            return null;

        var lowest = 0.0;
        foreach (var node in definition.GetAttachmentNodes())
        {
            // Only stack nodes describe the fore/aft extent of the stack; surface nodes are radial
            // attachment points and say nothing about how far down the part reaches.
            if (!AttachmentNode.IsStackKey(node.Key))
                continue;
            if (node.PosY < lowest)
                lowest = node.PosY;
        }

        return lowest < 0 ? -lowest : (double?)null;
    }

    /// <summary>
    /// The stock part name of a fuel line, a data literal: the craft writes it as the part value's name
    /// (<c>fuelLine_&lt;id&gt;</c>).
    /// </summary>
    public const string FuelLinePartName = "fuelLine";

    /// <summary>
    /// True when a part is a fuel line (plan 084): its definition carries the <c>CModuleFuelLine</c> module, or,
    /// with no definition at hand, it has the stock fuel line's part name. <c>PARTDATA tgt</c> is also written by
    /// struts, which carry no fuel, so the target is only read from parts this accepts (docs/01 §12.6.5).
    /// </summary>
    public static bool IsFuelLine(PartDefinition? definition, string partName)
    {
        if (definition is null)
            return string.Equals(partName, FuelLinePartName, StringComparison.Ordinal);

        foreach (var node in definition.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = node.GetValues("name");
            if (names.Count > 0 && string.Equals(names[0], "CModuleFuelLine", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>The stock strut's part name, a data literal (plan 336).</summary>
    public const string StrutPartName = "strutConnector";

    /// <summary>
    /// True when a part is a strut (plan 336): its definition carries the <c>CModuleStrut</c> module, or, with no definition at hand, it has the stock
    /// strut's part name. A strut's <c>PARTDATA tgt</c> is read as <see cref="CraftAssemblyPart.StrutTargetInstanceId"/>.
    /// </summary>
    public static bool IsStrut(PartDefinition? definition, string partName)
    {
        if (definition is null)
            return string.Equals(partName, StrutPartName, StringComparison.Ordinal);

        foreach (var node in definition.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = node.GetValues("name");
            if (names.Count > 0 && string.Equals(names[0], "CModuleStrut", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Stage index (<c>istg</c>) of one craft part instance, or <c>null</c> when the key is absent or
    /// negative. <c>istg = -1</c> is the <c>.craft</c> convention for an unstaged part, so only
    /// non-negative values count — the same validation
    /// <see cref="EditorAssemblyDraftCraftLoader"/>'s <c>ReconstructStages</c> applies, kept in one
    /// place so the assembly, the resource builder, and spawn cannot drift apart on it.
    /// </summary>
    internal static int? ReadStage(CraftPart craftPart)
    {
        Guard.ThrowIfNull(craftPart);
        var raw = craftPart.GetFirst("istg");
        if (raw is null)
            return null;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var istg))
            return null;
        return istg >= 0 ? istg : (int?)null;
    }

    /// <summary>
    /// Read the parent part instance id from the <c>attN</c> field.
    /// Format: <c>node_name,parent_instance_id</c> (e.g. <c>node_stack_bottom,fuelTankSmall_123</c>).
    /// The root part has no <c>attN</c> and returns null.
    /// </summary>
    internal static string? ReadParentInstanceId(CraftPart craftPart)
    {
        Guard.ThrowIfNull(craftPart);
        // Stack parts name their parent in attN. Surface-attached parts (radial decouplers, the
        // boosters on them) name it in srfN instead, with the same "node,parentId" shape. Reading
        // only attN left every surface part parentless, so a radial decoupler had no edge to cut
        // and staging it separated nothing.
        var attNValues = craftPart.AttachmentNodes;
        if (attNValues.Count == 0)
            attNValues = craftPart.GetValues("srfN");
        if (attNValues.Count == 0)
            return null;
        var raw = attNValues[0];
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var comma = raw.IndexOf(',');
        if (comma < 0 || comma >= raw.Length - 1)
            return null;
        var parentId = raw.Substring(comma + 1).Trim();
        return string.IsNullOrEmpty(parentId) ? null : parentId;
    }

    /// <summary>
    /// Read every occupied attachment node from <c>attN</c> (stack) and <c>srfN</c> (surface), each
    /// <c>node,otherInstanceId</c>. Entries whose other id is empty or <c>Null</c> are skipped. Null
    /// when the part has none.
    /// </summary>
    internal static IReadOnlyList<CraftAttachLink>? ReadAttachLinks(CraftPart craftPart, ISet<string>? knownIds = null)
    {
        Guard.ThrowIfNull(craftPart);
        List<CraftAttachLink>? links = null;
        void Add(IReadOnlyList<string> values, bool surface)
        {
            foreach (var raw in values)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                var comma = raw.IndexOf(',');
                if (comma <= 0 || comma >= raw.Length - 1)
                    continue;
                var node = raw.Substring(0, comma).Trim();
                var other = OtherInstanceId(raw.Substring(comma + 1).Trim(), knownIds);
                if (node.Length == 0 || other.Length == 0 || string.Equals(other, "Null", StringComparison.Ordinal)
                    || other.StartsWith("Null_", StringComparison.Ordinal))
                    continue;
                (links ??= new List<CraftAttachLink>()).Add(
                    new CraftAttachLink(ToDefinitionNodeKey(node, surface), other, surface));
            }
        }
        Add(craftPart.AttachmentNodes, surface: false);
        Add(craftPart.GetValues("srfN"), surface: true);
        return links;
    }

    /// <summary>
    /// The other part's instance id from the text after the comma of an <c>attN</c>/<c>srfN</c> value.
    /// Stock craft append the node geometry: <c>HeatShield1_4294567862_0|-0.405|0</c>, or
    /// <c>LiquidEngineKE-1_4293172702_-1.77|-1.3|1.77</c> — 8,540 of the 8,900 <c>attN</c> values in the
    /// reference install's craft carry a <c>|</c>. The id is the part name and the first all-digit
    /// <c>_</c>-separated token after it (craft part names carry no <c>_</c>; they write <c>.</c>).
    /// Plan 070 found this: the whole tail was being kept as the id, so no stock craft link matched
    /// a part and plan 048's occlusion never applied to stock craft.
    /// </summary>
    public static string OtherInstanceId(string text)
    {
        var match = OtherIdPattern.Match(text);
        return match.Success ? match.Groups[1].Value : text;
    }

    /// <summary>
    /// As <see cref="OtherInstanceId(string)"/>, but when <paramref name="knownIds"/> (the document's own part
    /// values) is given, the longest known id that the text equals or starts with (followed by <c>_</c> or
    /// <c>|</c>) wins. Plan 134: the pattern alone cannot tell the part <c>Decoupler_1_758808388</c> (a name
    /// with a <c>_1</c> in it, as the project's own writer emits for a catalogue name like <c>Decoupler_1</c>)
    /// from <c>HeatShield1_4294567862_0|...</c> (an id plus a geometry tail), and read the first as
    /// <c>Decoupler_1</c>, which names no part. Falls back to the pattern when no known id fits.
    /// </summary>
    public static string OtherInstanceId(string text, ISet<string>? knownIds)
    {
        if (knownIds is not null && knownIds.Count > 0)
        {
            if (knownIds.Contains(text))
                return text;
            for (var i = text.Length - 1; i > 0; i--)
            {
                if ((text[i] == '_' || text[i] == '|') && knownIds.Contains(text.Substring(0, i)))
                    return text.Substring(0, i);
            }
        }
        return OtherInstanceId(text);
    }

    private static readonly System.Text.RegularExpressions.Regex OtherIdPattern =
        new(@"^(.+?_\d+)(?:_|\||$)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Map a craft-file node id to the part-definition key it names: <c>srfAttach</c> (and any
    /// <c>srfN</c> entry) → <c>node_attach</c>; <c>bottom</c> → <c>node_stack_bottom</c>; a value
    /// already carrying the <c>node_</c> prefix is kept.
    /// </summary>
    public static string ToDefinitionNodeKey(string craftNodeId, bool surface)
    {
        Guard.ThrowIfNull(craftNodeId);
        if (surface || string.Equals(craftNodeId, "srfAttach", StringComparison.Ordinal))
            return "node_attach";
        return craftNodeId.StartsWith("node_", StringComparison.Ordinal)
            ? craftNodeId
            : "node_stack_" + craftNodeId;
    }

    public static IReadOnlyList<CraftAssemblyPart> RebaseToCentreOfMass(
        IReadOnlyList<CraftAssemblyPart> parts,
        Vec3 centreOfMass)
    {
        Guard.ThrowIfNull(parts);

        var rebased = new List<CraftAssemblyPart>(parts.Count);
        foreach (var p in parts)
        {
            var rebasedPose = new Pose(p.LocalPose.Position - centreOfMass, p.LocalPose.Rotation);
            // `with` keeps every other field, including ParentInstanceId: a positional copy
            // silently dropped it, so nothing downstream of a rebase could see the part tree.
            rebased.Add(p with { LocalPose = rebasedPose });
        }
        return rebased;
    }

    /// <summary>
    /// Distance, along the assembly's own nose axis (assembly +Y, per
    /// <see cref="AssemblyToBodyBasis"/>), from <paramref name="centreOfMass"/> back to the
    /// aft-most (lowest-Y, engine-end) part origin. Used by <c>CraftSpawn.ToSurface</c>
    /// (docs/plans/020-vessel-attitude-dynamics-task.md, Block 6) to correct pad placement so the
    /// craft's aft end — not its centre of mass — sits at the intended ground-clearance point.
    /// </summary>
    /// <remarks>
    /// Point-mass-origin approximation: this uses each <see cref="CraftAssemblyPart.LocalPose"/>
    /// position, not real mesh/collider bounds — <c>sim</c>/<c>data</c> has no mesh geometry to
    /// measure against, unlike Unity's renderer-bounds-based ground offset
    /// (<c>PartVesselRenderer.ComputeGroundOffset</c>). This is a deliberate, documented
    /// simplification, in the same spirit as <c>MomentOfInertia</c>'s point-mass moment-of-inertia
    /// approximation — not a precision claim.
    /// Computed in ASSEMBLY frame (the same frame <see cref="ComputeCom"/> operates in) — do NOT
    /// convert to body frame first; the caller only ever consumes this as a scalar length along an
    /// already-established world direction, so no frame conversion is needed downstream either.
    /// </remarks>
    /// <param name="parts">Assembly-frame parts (e.g. <see cref="Parts"/>).</param>
    /// <param name="centreOfMass">Assembly-frame centre of mass (e.g. <see cref="CentreOfMass"/>).</param>
    /// <returns>
    /// <c>centreOfMass.Y - min(part.LocalPose.Position.Y)</c> over all parts; 0 when
    /// <paramref name="parts"/> is empty.
    /// </returns>
    public static double AftClearanceFromCentreOfMass(
        IReadOnlyList<CraftAssemblyPart> parts,
        Vec3 centreOfMass)
    {
        Guard.ThrowIfNull(parts);
        if (parts.Count == 0)
            return 0;

        // The aft end of the craft, not the lowest part *origin*: a part's origin is frequently its
        // top attach node, so its geometry hangs below it (see AftExtentBelowOrigin). Measuring to
        // origins under-reports the clearance and spawns the craft partly inside the pad.
        var minY = double.PositiveInfinity;
        foreach (var p in parts)
        {
            var aft = p.LocalPose.Position.Y - (p.AftExtentBelowOrigin ?? 0.0);
            if (aft < minY)
                minY = aft;
        }

        return centreOfMass.Y - minY;
    }

    // --- Assembly frame → vessel body frame mapping (plan 281) ---
    // The craft file's numbers are the original game's LEFT-handed ones: file +X is the craft's right as built (the side the editor draws a part on).
    // The sim runs in a RIGHT-handed frame, in which the pilot's right is nose x up, which is body -X. A craft is therefore the file's numbers with X
    // negated, then turned so assembly +Y (the stack / nose) is body +Z:
    //     body = B . M . file      M = negate X (a reflection), B = 90 degrees about +X (the stack-axis change of basis, docs/09 section 1.1.1)
    // B and M commute (M acts on X only, B turns Y and Z), so the order does not matter. The map is a reflection (determinant -1): it is applied to a
    // part's POSITION and to every DIRECTION already carried through the part's rotation (q.Rotate(v) for a model/config vector v). A part's ORIENTATION
    // is conjugated by the same map (q' = T q T^-1, a rotation again; the axis components are negated by M as for any axial vector).
    // Everything the sim computes from part geometry (centre of mass, lever arms, thrust and RCS directions, wing and drag samples) then acts on the
    // craft as it was built, and the displays draw the body frame as it is (docs/23).

    /// <summary>
    /// The change-of-basis rotation B: assembly +Y becomes body +Z (90 degrees about +X). Only the stack axis is pinned by corpus evidence; the other two
    /// follow from it (assembly +Z to body -Y, +X to +X). This is the <b>rotation part</b> of the map only: the reflection <see cref="Mirror"/> is separate,
    /// so a vector must go through <see cref="AssemblyToBodyPosition"/> (or <see cref="PartAxisToBody"/>), never through <c>B.Rotate</c> alone.
    /// </summary>
    public static Quat AssemblyToBodyBasis { get; } =
        Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2.0);

    /// <summary>The reflection M: file (left-handed) numbers to the sim's right-handed frame, X negated. Its own inverse.</summary>
    public static Vec3 Mirror(Vec3 v) => new(-v.X, v.Y, v.Z);

    /// <summary>
    /// The reflection M applied to a rotation: the same turn seen in the mirrored frame, <c>M q M</c> (the X component of the axis kept, the Y and Z components
    /// negated; the angle is unchanged). A reflection reverses the sense of a turn about an axis it does not lie along, and a quaternion's axis is an axial vector.
    /// </summary>
    public static Quat MirrorRotation(Quat q) => new(q.X, -q.Y, -q.Z, q.W);

    /// <summary>
    /// Map an assembly-frame (craft file) position or direction to the vessel body frame: <c>B . M</c> (plan 281). The result is the craft as built, in
    /// the sim's right-handed frame. Apply it to a position (a part's offset from the centre of mass), or to a direction that is already in the assembly
    /// frame (<c>part.LocalPose.Rotation.Rotate(modelAxis)</c>).
    /// </summary>
    public static Vec3 AssemblyToBodyPosition(Vec3 assemblyPos) =>
        AssemblyToBodyBasis.Rotate(Mirror(assemblyPos));

    /// <summary>
    /// A part's own model or configuration axis <paramref name="modelAxis"/> (its +Y thrust axis, a nozzle direction, a wheel axle) as a body-frame direction:
    /// <c>AssemblyToBodyPosition(q.Rotate(modelAxis))</c>. Use it instead of composing <c>AssemblyToBodyBasis * q</c> (a plain rotation, which would miss the
    /// reflection).
    /// </summary>
    public static Vec3 PartAxisToBody(Quat assemblyRotation, Vec3 modelAxis) =>
        AssemblyToBodyPosition(assemblyRotation.Rotate(modelAxis));

    /// <summary>
    /// An AXIAL vector (a torque, an angular velocity, a rotation axis) given in the assembly frame, as a body-frame vector. A reflection reverses an axial
    /// vector relative to a polar one: the torque <c>r x F</c> of a mirrored craft is <c>-(T (r x F))</c>, not <c>T (r x F)</c>. A model-frame torque (a drag
    /// cube's) goes through this; a force or an offset goes through <see cref="AssemblyToBodyPosition"/>.
    /// </summary>
    public static Vec3 AssemblyAxialToBody(Vec3 assemblyAxial) =>
        AssemblyToBodyBasis.Rotate(new Vec3(assemblyAxial.X, -assemblyAxial.Y, -assemblyAxial.Z));

    /// <summary>
    /// Inverse of <see cref="AssemblyToBodyPosition"/>: vessel-body frame back to assembly frame.
    /// </summary>
    public static Vec3 BodyToAssemblyPosition(Vec3 bodyPos) =>
        Mirror(AssemblyToBodyBasis.Inverse.Rotate(bodyPos));

    /// <summary>
    /// Map an assembly-frame orientation to the vessel body frame by conjugation with the map of <see cref="AssemblyToBodyPosition"/>
    /// (<c>q' = B (M q M) B^-1</c>), not composition. Identity in, identity out. It is the rotation to apply to a vector that is already in the body frame
    /// (a direction taken through <see cref="AssemblyToBodyPosition"/> from the part's own frame).
    /// </summary>
    public static Quat AssemblyToBodyOrientation(Quat assemblyRot) =>
        (AssemblyToBodyBasis * MirrorRotation(assemblyRot) * AssemblyToBodyBasis.Inverse).Normalized;

    /// <summary>Map a full assembly-frame pose to vessel-body frame.</summary>
    public static Pose AssemblyToBodyPose(Pose assemblyPose) =>
        new(AssemblyToBodyPosition(assemblyPose.Position),
            AssemblyToBodyOrientation(assemblyPose.Rotation));

    /// <summary>
    /// Inverse of <see cref="AssemblyToBodyOrientation"/> (<c>q = M (B^-1 q' B) M</c>).
    /// Needed because attach-node mating done directly against a placed part's *rendered* (body)
    /// transform — using each node's raw, un-B-converted local vectors — does not survive a
    /// forward re-conversion of the resulting pose back through <c>AssemblyToBodyPose</c> for a
    /// second part related to it by geometry rather than by an authored <c>.craft</c> value: a
    /// node's local position/direction are not themselves reinterpreted through <c>B</c>, so
    /// <c>AssemblyToBodyOrientation</c>'s conjugation only preserves a node-to-node "touching"
    /// relationship when both sides are already expressed in the same frame it was computed in.
    /// Computing the attach pose directly in body space (matching the parent's actual rendered
    /// transform) and converting *that* back to assembly space with this method — rather than
    /// mating in assembly space and converting forward — keeps the two frames from disagreeing
    /// about where the node ends up.
    /// </summary>
    public static Quat BodyToAssemblyOrientation(Quat bodyRot) =>
        MirrorRotation((AssemblyToBodyBasis.Inverse * bodyRot * AssemblyToBodyBasis).Normalized);

    /// <summary>Map a full vessel-body-frame pose back to assembly frame.</summary>
    public static Pose BodyToAssemblyPose(Pose bodyPose) =>
        new(BodyToAssemblyPosition(bodyPose.Position),
            BodyToAssemblyOrientation(bodyPose.Rotation));

    /// <summary>
    /// The thrust centre in the assembly frame (plan 309): the mean of the engine parts' origins, each weighted by its max thrust (<paramref name="maxThrustByPartName"/>,
    /// keyed by the parts' names, as flight's <see cref="DemoEngineModule.BuildMaxThrustByPartName"/> table is). Null when no part is an engine. The flight thrust arrow's anchor
    /// (<c>DemoFreePlaySession</c>) and the editor's thrust-centre marker both read it. It uses part origins, not nozzle transforms.
    /// </summary>
    public static Vec3? ThrustCentre(IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyDictionary<string, double> maxThrustByPartName)
    {
        var weighted = Vec3.Zero;
        var totalThrust = 0.0;
        foreach (var part in parts)
        {
            if (part.PartName is null
                || !maxThrustByPartName.TryGetValue(part.PartName, out var thrust)
                || thrust <= 0)
                continue;
            weighted += part.LocalPose.Position * thrust;
            totalThrust += thrust;
        }
        return totalThrust > 0 ? weighted / totalThrust : (Vec3?)null;
    }

    /// <summary>
    /// Mass-weighted CoM rule shared with <c>EditorAssemblyDraft.Snapshot</c>
    /// (docs/plans/017-editor-catalogue-and-attach.md Block 2) — <c>internal</c>, not
    /// <c>private</c>, purely so that in-assembly reuse does not need a second copy of this
    /// formula. Not part of the public surface.
    /// </summary>
    internal static Vec3 ComputeCom(IReadOnlyList<CraftAssemblyPart> parts) =>
        // Plan 476: summed in blocks of 32 parts (no known positive mass: the average of the positions), so a cache that keeps the blocks of an unchanged part range gives the same bits (Physics/MassBlocks.cs).
        Periapsis.Sim.Physics.MassBlocks.CentreOfMassOf(parts);
}
