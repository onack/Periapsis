// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Maps an <see cref="EditorAssemblyDraft"/> to a <see cref="CraftDocument"/>,
/// implementing .craft header emission, per-part key emission, symmetry keys,
/// and the derived staging field math (dstg/sepI/sqor/sidx) per
/// docs/01-config-container-format.md §12.6 and docs/plans/018b-craft-writer.md.
/// The only module subtree emitted is legs' and gear's <c>ModuleWheelDeployment</c> state (plan 074
/// follow-up; otherwise the 018b scope cut stands), and size/missionFlag/vesselType
/// are stubs (placeholder/empty/fixed defaults) until future plans add real bounding-box
/// and mission-flag backing data.
/// </summary>
public static class EditorAssemblyDraftCraftWriter
{
    /// <summary>
    /// Periapsis version marker for the .craft <c>version</c> header pair
    /// (docs/01 §12.8 open question 2: whether to claim a stock version or a marker string).
    /// </summary>
    private const string VersionMarker = "Periapsis 0.1";

    /// <summary>
    /// Compute the craft's bounding box from the aggregate of all parts' drag-cube extents
    /// (each part's extent transformed by its pose in the assembly).
    /// </summary>
    private static string ComputeSize(
        EditorAssemblyDraft draft,
        PartCatalogue catalogue)
    {
        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        double minZ = double.MaxValue, maxZ = double.MinValue;

        foreach (var entry in draft.Entries)
        {
            if (!catalogue.TryGet(entry.PartName, out var partDef) || partDef is null)
                continue;

            var cubes = partDef.TryGetDragCubes();
            if (cubes is null || cubes.Count == 0)
                continue;

            var cube = cubes[0]; // Use the first (Default) cube
            var extentX = cube.Extent.X / 2.0;
            var extentY = cube.Extent.Y / 2.0;
            var extentZ = cube.Extent.Z / 2.0;

            // Transform the cube's bounds to assembly space
            var localCorners = new[]
            {
                new Vec3(-extentX, -extentY, -extentZ),
                new Vec3(-extentX, -extentY, extentZ),
                new Vec3(-extentX, extentY, -extentZ),
                new Vec3(-extentX, extentY, extentZ),
                new Vec3(extentX, -extentY, -extentZ),
                new Vec3(extentX, -extentY, extentZ),
                new Vec3(extentX, extentY, -extentZ),
                new Vec3(extentX, extentY, extentZ),
            };

            foreach (var corner in localCorners)
            {
                var worldCorner = EditorFacilityFrame.DraftToFile(draft.Facility, entry.AssemblyPose).TransformPoint(corner);
                minX = System.Math.Min(minX, worldCorner.X);
                maxX = System.Math.Max(maxX, worldCorner.X);
                minY = System.Math.Min(minY, worldCorner.Y);
                maxY = System.Math.Max(maxY, worldCorner.Y);
                minZ = System.Math.Min(minZ, worldCorner.Z);
                maxZ = System.Math.Max(maxZ, worldCorner.Z);
            }
        }

        if (double.IsInfinity(minX))
        {
            // No parts with drag cubes found, use default stub
            return "1,1,1";
        }

        var sizeX = maxX - minX;
        var sizeY = maxY - minY;
        var sizeZ = maxZ - minZ;

        return $"{ConfigWriter.FormatFloat(sizeX)},{ConfigWriter.FormatFloat(sizeY)},{ConfigWriter.FormatFloat(sizeZ)}";
    }

    /// <summary>
    /// Write an <see cref="EditorAssemblyDraft"/> to a <see cref="CraftDocument"/>
    /// suitable for round-trip through <see cref="CraftDocument.Parse"/> and
    /// <see cref="CraftDocument.ToConfigString"/>.
    /// </summary>
    /// <param name="draft">The draft to write. Throws <see cref="ArgumentNullException"/> if null.
    /// Throws <see cref="ArgumentException"/> if empty (no entries).</param>
    /// <param name="catalogue">Part catalogue for module classification. Throws <see cref="ArgumentNullException"/> if null.</param>
    /// <param name="shipName">Human-readable vessel name. Throws <see cref="ArgumentNullException"/> if null or whitespace.</param>
    /// <param name="description">Optional description text (empty string for none).</param>
    /// <param name="type">Vessel type. When null (the default), the draft's own
    /// <see cref="EditorAssemblyDraft.Facility"/> supplies it, so a caller cannot silently record the
    /// wrong building by forgetting to pass one — which is exactly what happened before 038c, when
    /// every craft was written as "VAB" regardless of origin. Pass a value only to override.</param>
    /// <returns>A <see cref="CraftDocument"/> with header pairs, parts in document order,
    /// and all staging fields computed.</returns>
    public static CraftDocument Write(
        EditorAssemblyDraft draft,
        PartCatalogue catalogue,
        string shipName,
        string description = "",
        string? type = null,
        string vesselType = "Ship")
    {
        if (draft is null)
            throw new ArgumentNullException(nameof(draft));
        if (catalogue is null)
            throw new ArgumentNullException(nameof(catalogue));
        if (string.IsNullOrWhiteSpace(shipName))
            throw new ArgumentNullException(nameof(shipName));
        if (draft.Entries.Count == 0)
            throw new ArgumentException("Cannot write an empty draft (no entries).", nameof(draft));

        // Free-placed parts are not part of the craft. Written, they became parentless PART nodes the
        // loader rejects, and a launch flew them along (051).
        draft = draft.CopyConnectedToRoot();

        // Generate IDs for header persistentId and per-part ids.
        var headerSeed = new Random().Next();
        var partSeed = new Random().Next();

        // Build header pairs in the order specified by §12.6.
        // CORRECTION (this call once read .Rotation.ToUnityHandedness()): rotations are written
        // RAW, exactly as PlacementController stored them from the hangar's Unity
        // Transform.rotation. The assembly frame IS the hangar's Unity frame — a stock .craft
        // stacks along assembly +Y with rot = 0,0,0,1 on every upright stack part, which is
        // precisely what an unrotated Unity Transform in the hangar produces. So the write
        // boundary needs no conversion at all, and any flip here makes editor-written files
        // disagree with stock files, which the loader cannot distinguish.
        // The earlier reasoning ("the render path flips on read, so flip once here") was wrong
        // twice over: the render-side flip was itself the bug (PartVesselRenderer.ReposeChildren
        // now composes with CraftAssembly.AssemblyToBodyBasis instead), and "fixing" it at the
        // write boundary would have corrupted the file format rather than the renderer.
        var headerPairs = new List<ConfigPair>
        {
            new("ship", shipName),
            new("version", VersionMarker),
            new("description", description ?? ""),
            new("type", type ?? FacilityTypeName(draft.Facility)),
            new("size", ComputeSize(draft, catalogue)),
            new("steamPublishedFileId", "0"),
            new("persistentId", ConfigWriter.FormatInt(headerSeed)),
            new("rot", QuaternionToString(EditorFacilityFrame.DraftToFile(draft.Facility, draft.Entries[0].AssemblyPose).Rotation)),
            new("missionFlag", draft.MissionFlag ?? ""),
            new("vesselType", vesselType),
        };

        // Build part id lookup (entry id → part value string).
        var partIds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < draft.Entries.Count; i++)
        {
            var entryId = draft.Entries[i].EntryId;
            var partValue = $"{draft.Entries[i].PartName}_{ConfigWriter.FormatInt(partSeed + i)}";
            partIds[entryId] = partValue;
        }

        // Build parent→children map for link emission and attN writing (stock convention).
        var childrenByParent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var entry in draft.Entries)
        {
            if (entry.ParentEntryId is not null)
            {
                if (!childrenByParent.TryGetValue(entry.ParentEntryId, out var children))
                {
                    children = new List<string>();
                    childrenByParent[entry.ParentEntryId] = children;
                }

                children.Add(entry.EntryId);
            }
        }

        // Classify parts and compute derived staging fields.
        var classification = ClassifyAllParts(draft, catalogue);
        var stagingFields = ComputeStagingFields(draft, classification, partIds);

        // plan 459: the parts a KAL's tracks drive are named in the file by persistentId, so those parts carry one (the numeric suffix of their part value).
        var kalTargets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in draft.Entries)
        {
            if (e.LaunchSettings?.Kal is { } kalProgram)
            {
                foreach (var track in kalProgram.Tracks)
                    kalTargets.Add(track.PartId);
            }
        }

        // Build PART nodes.
        var parts = new List<CraftPart>(draft.Entries.Count);
        foreach (var entry in draft.Entries)
        {
            var partValue = partIds[entry.EntryId];
            var pairs = BuildPartPairs(
                entry, partValue, partIds, childrenByParent, draft, classification, stagingFields);
            if (kalTargets.Contains(entry.EntryId))
                pairs.Insert(1, new ConfigPair("persistentId", PersistentIdOf(partValue)));
            var elements = new List<ConfigElement>(pairs);
            var nodes = new List<ConfigNode>();

            // Per-part launch settings (plan 075): deploy state, resource fills, thrust limit.
            BuildPartChildNodes(entry, catalogue, partIds, nodes, elements, draft);

            parts.Add(new CraftPart(partValue, pairs, nodes, elements));
        }

        return new CraftDocument(headerPairs, parts);
    }

    /// <summary>The persistentId a part gets in a written craft: the numeric suffix of its part value (unique within the craft).</summary>
    private static string PersistentIdOf(string partValue)
    {
        var us = partValue.LastIndexOf('_');
        return us >= 0 && us < partValue.Length - 1 ? partValue.Substring(us + 1) : partValue;
    }

    private static List<ConfigPair> BuildPartPairs(
        EditorAssemblyDraftEntry entry,
        string partValue,
        Dictionary<string, string> partIds,
        Dictionary<string, List<string>> childrenByParent,
        EditorAssemblyDraft draft,
        Dictionary<string, PartClassification> classification,
        Dictionary<string, StagingFields> stagingFields)
    {
        var pairs = new List<ConfigPair>();

        // Core fields: part, pos, rot
        pairs.Add(new ConfigPair("part", partValue));
        pairs.Add(new ConfigPair("pos", Vector3ToString(EditorFacilityFrame.DraftToFile(draft.Facility, entry.AssemblyPose).Position)));
        // Raw, no handedness flip — see the note on the header "rot" pair in Write().
        pairs.Add(new ConfigPair("rot", QuaternionToString(EditorFacilityFrame.DraftToFile(draft.Facility, entry.AssemblyPose).Rotation)));

        // link: child entries in order
        if (childrenByParent.TryGetValue(entry.EntryId, out var children))
        {
            foreach (var childId in children)
            {
                if (partIds.TryGetValue(childId, out var childPartValue))
                    pairs.Add(new ConfigPair("link", childPartValue));
            }
        }

        // attN / srfN: attachment to parent (stock convention: own node,other part on both parts).
        // Only non-root entries list their parent.
        if (entry.ParentEntryId is not null && entry.ParentNodeKey is not null)
        {
            if (AttachmentNode.IsSurfaceKey(entry.ParentNodeKey))
            {
                if (partIds.TryGetValue(entry.ParentEntryId, out var parentPartValue))
                    pairs.Add(new ConfigPair("srfN", $"srfAttach,{parentPartValue}"));
            }
            else
            {
                // Stock convention: write <own node>,<parent> using the child's own node
                if (partIds.TryGetValue(entry.ParentEntryId, out var parentPartValue)
                    && entry.ChildNodeKey is not null)
                {
                    var shortNodeKey = entry.ChildNodeKey.StartsWith("node_stack_", StringComparison.Ordinal)
                        ? entry.ChildNodeKey.Substring("node_stack_".Length)
                        : entry.ChildNodeKey;
                    pairs.Add(new ConfigPair("attN", $"{shortNodeKey},{parentPartValue}"));
                }
            }
        }

        // attN: attachment to children (stock convention: own node,other part on both parts).
        // Parent writes attN entries for each child that connects via a stack node.
        if (childrenByParent.TryGetValue(entry.EntryId, out var myChildren))
        {
            foreach (var childId in myChildren)
            {
                var childEntry = draft.Entries.FirstOrDefault(e => string.Equals(e.EntryId, childId, StringComparison.Ordinal));
                if (childEntry.ParentNodeKey is not null
                    && !AttachmentNode.IsSurfaceKey(childEntry.ParentNodeKey)
                    && partIds.TryGetValue(childId, out var childPartValue))
                {
                    var shortNodeKey = childEntry.ParentNodeKey.StartsWith("node_stack_", StringComparison.Ordinal)
                        ? childEntry.ParentNodeKey.Substring("node_stack_".Length)
                        : childEntry.ParentNodeKey;
                    pairs.Add(new ConfigPair("attN", $"{shortNodeKey},{childPartValue}"));
                }
            }
        }

        // symMethod and sym: symmetry
        var symMethod = entry.SymmetryGroupId is not null && draft.TryGetGroupSymmetryMethod(entry.SymmetryGroupId, out var method)
            ? method
            : draft.ToolMethod;
        pairs.Add(new ConfigPair("symMethod", symMethod.ToString()));

        if (entry.SymmetryGroupId is not null)
        {
            var groupMembers = draft.GetGroupMembers(entry.EntryId);
            foreach (var member in groupMembers)
            {
                if (!string.Equals(member.EntryId, entry.EntryId, StringComparison.Ordinal))
                {
                    if (partIds.TryGetValue(member.EntryId, out var memberPartValue))
                        pairs.Add(new ConfigPair("sym", memberPartValue));
                }
            }
        }

        // mir: 1,1,1, or -1 on the one axis the part's geometry is flipped along (plan 638, §12.6.1)
        pairs.Add(new ConfigPair("mir", entry.MirrorAxis switch { 0 => "-1,1,1", 1 => "1,-1,1", 2 => "1,1,-1", _ => "1,1,1" }));

        // Staging fields: istg, resPri, dstg, sidx, sqor, sepI, attm
        // (resPri is not part of this writer's scope per task doc; we emit 0)
        pairs.Add(new ConfigPair("istg", ConfigWriter.FormatInt(entry.Stage ?? -1)));
        pairs.Add(new ConfigPair("resPri", "0"));

        if (stagingFields.TryGetValue(entry.EntryId, out var fields))
        {
            pairs.Add(new ConfigPair("dstg", ConfigWriter.FormatInt(fields.Dstg)));
            pairs.Add(new ConfigPair("sidx", ConfigWriter.FormatInt(fields.Sidx)));
            pairs.Add(new ConfigPair("sqor", ConfigWriter.FormatInt(fields.Sqor)));
            pairs.Add(new ConfigPair("sepI", ConfigWriter.FormatInt(fields.SepI)));
        }

        // attm: 1 if surface attachment, 0 if node attachment (or root)
        var attm = entry.ParentEntryId is not null && entry.ParentNodeKey is not null
            && AttachmentNode.IsSurfaceKey(entry.ParentNodeKey)
            ? 1
            : 0;
        pairs.Add(new ConfigPair("attm", ConfigWriter.FormatInt(attm)));

        return pairs;
    }

    /// <summary>
    /// Build child MODULE and RESOURCE nodes for a part from its launch settings (plan 075).
    /// Emits only the keys measured by the Block A census (docs/01 §12.6.4).
    /// </summary>
    private static void BuildPartChildNodes(
        EditorAssemblyDraftEntry entry,
        PartCatalogue catalogue,
        Dictionary<string, string> partIds,
        List<ConfigNode> nodes,
        List<ConfigElement> elements,
        EditorAssemblyDraft draft)
    {
        // Fuel-line target (plan 084, docs/01 §12.6.5): `tgt` is the numeric id suffix of the target's
        // written part value. A target no longer in the written craft writes no `tgt`.
        var partDataPairs = new List<ConfigElement>();
        if (entry.LinkTargetEntryId is not null
            && partIds.TryGetValue(entry.LinkTargetEntryId, out var targetPartValue))
        {
            var us = targetPartValue.LastIndexOf('_');
            if (us >= 0 && us < targetPartValue.Length - 1)
                partDataPairs.Add(new ConfigPair("tgt", targetPartValue.Substring(us + 1)));
        }

        // Where a fuel line or strut reaches (plan 237): pos, rot and dir in the part's own frame, raw.
        if (entry.LinkedMesh is { } linked)
        {
            partDataPairs.Add(new ConfigPair("pos", Vector3ToString(linked.Position)));
            partDataPairs.Add(new ConfigPair("rot", QuaternionToString(linked.Rotation)));
            partDataPairs.Add(new ConfigPair("dir", Vector3ToString(linked.Direction)));
        }

        if (partDataPairs.Count > 0)
        {
            var partData = new ConfigNode("PARTDATA", partDataPairs.ToArray());
            nodes.Add(partData);
            elements.Add(partData);
        }

        var settings = entry.LaunchSettings;
        var hasSettings = settings.HasValue && !settings.Value.IsEmpty;

        // --- Deploy state MODULE block ---
        var deployChoice = settings?.Deploy ?? PartLaunchSettings.DeployChoice.Unset;
        var isWheel = false;
        bool wheelDeployed = false;
        Periapsis.Sim.World.ExternalPartScale? moduleResources = null; // Plan 1776: the resources a DLL module gives the part (written here, not from its kept RESOURCE nodes)

        if (catalogue.TryGet(entry.PartName, out var def) && def is not null)
        {
            def = def.WithSavedB9(entry.KeptModules); // plan 678: the resources a fill is written against are the saved subtypes'
            // Wheel deploy (legs/gear)
            if (WheelPartData.TryParseWheel(def, out var wheel) && CraftDeployStates.IsDeployableWheel(wheel))
            {
                isWheel = true;
                wheelDeployed = deployChoice != PartLaunchSettings.DeployChoice.Unset
                    ? deployChoice == PartLaunchSettings.DeployChoice.Extended
                    : CraftDeployStates.LaunchDefault(wheel).IsExtended;

                // Emit wheel deploy module: always for wheels (default or explicit)
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", CraftDeployStates.WheelDeploymentModule),
                    new ConfigPair("stateString", wheelDeployed ? "Deployed" : "Retracted"),
                    new ConfigPair("position", wheelDeployed ? "1" : "0"),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // Deployable panels, antennas, radiators — only when the player chose a state
            if (deployChoice != PartLaunchSettings.DeployChoice.Unset && !isWheel)
            {
                var deployModuleName = CraftDeployStates.DeployableModuleName(def);
                if (deployModuleName is not null)
                {
                    var stateStr = deployChoice == PartLaunchSettings.DeployChoice.Extended
                        ? "EXTENDED"
                        : "RETRACTED";
                    var module = new ConfigNode("MODULE", new ConfigElement[]
                    {
                        new ConfigPair("name", deployModuleName),
                        new ConfigPair("deployState", stateStr),
                    });
                    nodes.Add(module);
                    elements.Add(module);
                }
                else if (LadderData.IsRetractable(def))
                {
                    // Plan 643: a telescopic ladder's launch state.
                    var module = new ConfigNode("MODULE", new ConfigElement[]
                    {
                        new ConfigPair("name", LadderData.RetractableModuleName),
                        new ConfigPair(CraftDeployStates.LadderStateKey, deployChoice == PartLaunchSettings.DeployChoice.Extended ? "Extended" : "Retracted"),
                    });
                    nodes.Add(module);
                    elements.Add(module);
                }
                else if (AnimationGroupData.ReadPart(def) is { IsDrillDeploy: true })
                {
                    // Plan 643: a surface drill's launch state.
                    var module = new ConfigNode("MODULE", new ConfigElement[]
                    {
                        new ConfigPair("name", AnimationGroupData.ModuleName),
                        new ConfigPair("isDeployed", deployChoice == PartLaunchSettings.DeployChoice.Extended ? "True" : "False"),
                    });
                    nodes.Add(module);
                    elements.Add(module);
                }
                else if (AnimateGenericDeploy.HasModule(def))
                {
                    // Generic open/close animation (plan 193): the saved position, 1 open and 0 closed.
                    var module = new ConfigNode("MODULE", new ConfigElement[]
                    {
                        new ConfigPair("name", AnimateGenericDeploy.ModuleName),
                        new ConfigPair(AnimateGenericDeploy.AnimTimeKey,
                            deployChoice == PartLaunchSettings.DeployChoice.Extended ? "1" : "0"),
                    });
                    nodes.Add(module);
                    elements.Add(module);
                }
            }

            // --- Engine thrust limit MODULE block ---
            if (settings?.ThrustLimit is double limit)
            {
                var engineModuleName = GetEngineModuleName(def);
                if (engineModuleName is not null)
                {
                    var pct = System.Math.Round(System.Math.Clamp(limit, 0.0, 1.0) * 100.0, 4);
                    var module = new ConfigNode("MODULE", new ConfigElement[]
                    {
                        new ConfigPair("name", engineModuleName),
                        new ConfigPair("thrustPercentage", PartLaunchSettings.FormatDouble(pct)),
                    });
                    nodes.Add(module);
                    elements.Add(module);
                }
            }

            // --- Fuel cell launch state (plan 195): only a running one is written, off being the default ---
            if (settings?.ConverterOn == true && ResourceConverterData.ReadPart(def).Count > 0)
            {
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", CraftDeployStates.ConverterModuleName),
                    new ConfigPair("IsActivated", "True"),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Probe hibernation (plan 197): only a part that can hibernate, and only when a flag is on ---
            if (settings is { } hib && (hib.HibernationOn || hib.HibernateOnWarp)
                && CommandModuleData.ReadHibernation(def) is not null)
            {
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", CommandModuleData.ModuleName),
                    new ConfigPair("hibernation", hib.HibernationOn ? "True" : "False"),
                    new ConfigPair("hibernateOnWarp", hib.HibernateOnWarp ? "True" : "False"),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Payload fairing (plan 378): the shell's cross-sections, so the next load draws the same height and shape ---
            // Plan 485: a base with no shell built yet (null) is saved as its bare ring: the module with its stock panel count and force and no XSECTION.
            if (HasModule(def, Periapsis.Data.Craft.FairingShell.ModuleName))
            {
                var shell = settings?.Fairing;
                var elementsOfModule = new List<ConfigElement>
                {
                    new ConfigPair("name", Periapsis.Data.Craft.FairingShell.ModuleName),
                    new ConfigPair("nArcs", (shell?.ArcCount ?? Periapsis.Data.Craft.FairingShell.DefaultArcCount).ToString(CultureInfo.InvariantCulture)),
                    new ConfigPair("ejectionForce", PartLaunchSettings.FormatDouble(shell?.EjectionForce ?? Periapsis.Data.Craft.FairingShell.DefaultEjectionForce)),
                };
                foreach (var section in shell?.Profile ?? System.Array.Empty<Periapsis.Data.Craft.FairingSection>())
                {
                    elementsOfModule.Add(new ConfigNode(Periapsis.Data.Craft.FairingShell.SectionNodeName, new ConfigElement[]
                    {
                        new ConfigPair("h", PartLaunchSettings.FormatDouble(section.Height)),
                        new ConfigPair("r", PartLaunchSettings.FormatDouble(section.Radius)),
                    }));
                }
                var module = new ConfigNode("MODULE", elementsOfModule.ToArray());
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Servo or rotor (plan 432): the values the player set and what a loaded module held that we do not understand; nothing for a part left as its config ---
            if (def.Robotics?.Servo is { } roboticSpec
                && Periapsis.Sim.Robotics.RoboticModuleCodec.Write(roboticSpec, settings?.Robotics) is { } roboticModule)
            {
                nodes.Add(roboticModule);
                elements.Add(roboticModule);
            }

            // --- Rotor blade (plan 470): what a loaded craft saved on the blade's control surface over the part config (the steering flags, the authority, deployInvert) and its axis binding ---
            if (def.Robotics?.Servo is null && settings?.Robotics is { IsDefault: false } bladeSettings
                && Periapsis.Sim.Robotics.BladeControl.ConfigNodeOf(def) is not null
                && Periapsis.Sim.Robotics.BladeControl.ModuleOf(bladeSettings) is { } bladeModule)
            {
                nodes.Add(bladeModule);
                elements.Add(bladeModule);
            }

            // --- KAL controller (plan 459, robotics step 7): its program, each track's part as the part value the file gives it; a track whose part is not in the craft is not written ---
            if (def.Robotics?.Controller is not null
                && Periapsis.Sim.Robotics.KalCodec.WriteModule(
                    settings?.Kal,
                    id => partIds.TryGetValue(id, out var value) ? PersistentIdOf(value) : null,
                    track => Periapsis.Sim.Robotics.KalAxisNames.For(
                        track.Field,
                        draft.TryGetEntry(track.PartId, out var driven) && catalogue.TryGet(driven.PartName, out var drivenDef) ? drivenDef?.Robotics?.Servo?.Kind : null)) is { } kalModule)
            {
                nodes.Add(kalModule);
                elements.Add(kalModule);
            }

            // --- Part variant (plan 209): only a part that has variants, and only a saved choice ---
            if (settings?.SelectedVariant is { } variantName && PartVariantsData.ReadPart(def) is not null)
            {
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", PartVariantsData.ModuleName),
                    new ConfigPair("selectedVariant", variantName),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Inventory (plan 447, inventory step 4): what the player stored in the part's slots, the whole module kept as read; a part left at its own start writes nothing ---
            if (settings?.InventoryModule is { } inventoryText && Periapsis.Data.Parts.InventoryModuleData.TryRead(def) is not null
                && Periapsis.Sim.Inventory.InventoryStateCodec.ReadModule(inventoryText) is { } inventoryState)
            {
                var module = inventoryState.ToNode();
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Flag decal (plan 350): every part with a decal saves whether it is shown and mirrored, as the reference does ---
            if (Periapsis.Data.Parts.FlagDecalData.ReadPart(def) is not null)
            {
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", Periapsis.Data.Parts.FlagDecalData.ModuleName),
                    new ConfigPair("flagDisplayed", (settings?.FlagShown ?? true) ? "True" : "False"),
                    new ConfigPair("isMirrored", (settings?.FlagMirrored ?? false) ? "True" : "False"),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Crossfeed (plan 634): every part with the toggle saves its status, the player's choice else the part config's default ---
            if (PartCrossfeed.HasToggle(def))
            {
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", PartCrossfeed.ModuleName),
                    new ConfigPair("crossfeedStatus", (settings?.CrossFeed ?? PartCrossfeed.DefaultOf(def)) ? "True" : "False"),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Shroud (plan 930): a part with a shroud saves ModuleJettison shroudHideOverride where the player hid it (a shown shroud writes nothing) ---
            if (settings?.ShroudHidden is true && PartShroud.Has(def))
            {
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", PartShroud.ModuleName),
                    new ConfigPair(PartShroud.HideKey, "True"),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Wheel steering (plan 228): every steerable wheel saves its three fields, as the reference does ---
            if (WheelPartData.TryParseWheel(def, out var steerWheel) && WheelSteering.IsSteerable(steerWheel))
            {
                var module = new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", WheelSteering.ModuleName),
                    new ConfigPair(WheelSteering.AutoAdjustKey, (settings?.AutoSteeringAdjust ?? steerWheel.AutoSteeringAdjust) ? "True" : "False"),
                    new ConfigPair(WheelSteering.EnabledKey, (settings?.SteeringEnabled ?? draft.EffectiveSteeringEnabled(entry.EntryId, catalogue)) ? "True" : "False"),
                    new ConfigPair(WheelSteering.InvertKey, (settings?.SteeringInvert ?? false) ? "True" : "False"),
                });
                nodes.Add(module);
                elements.Add(module);
            }

            // --- Instance RESOURCE nodes (plan 1775: a resource a kept node already holds, with its capacity a mod left, is written from that node) ---
            if (settings?.ResourceFills is not null && HasConfigResources(def))
            {
                EmitResourceNodes(def, settings.Value.ResourceFills, nodes, elements, KeptResourceNames(entry.KeptModules));
            }
            else if (!HasConfigResources(def) && Periapsis.Sim.World.ExternalModules.PartScale(def, entry.KeptModules) is { ResourceMaxAmounts.Count: > 0 } moduleScale)
            {
                // Plan 1776: a part whose resources a DLL module makes (Procedural Parts' tank: its config names none) saves them as the module left them,
                // the player's fills overriding the amounts; its kept RESOURCE nodes (the capacities of the last save) are left out below.
                moduleResources = moduleScale;
                EmitModuleResourceNodes(moduleScale, settings?.ResourceFills, nodes, elements);
            }
        }

        // --- Modules this build does not implement (plan 663): the nodes the loaded craft had, written back as read ---
        if (entry.KeptModules is { } keptModules)
        {
            var fillsOfKept = settings?.ResourceFills;
            foreach (var kept in keptModules)
            {
                // Plan 1776: a module-made resource is written from the module's current capacity above, not from the kept node's last save.
                if (moduleResources is not null && kept.Name == "RESOURCE")
                    continue;
                // Plan 1616: a copy, because the action groups below add their ACTIONS into a MODULE of the same name, and the draft's node must stay as it is
                // (an external module's kept node gained one ACTIONS block per save).
                // Plan 1775: a kept RESOURCE node (a rescaled part's capacity) takes the fill of its resource, as EmitResourceNodes gives a config one.
                var copy = kept.Name == "RESOURCE" && fillsOfKept is not null && kept.GetValues("name") is { Count: > 0 } rn && fillsOfKept.TryGetValue(rn[0].Trim(), out var fill)
                    && kept.GetValues("maxAmount") is { Count: > 0 } rm
                    ? new ConfigNode("RESOURCE", new ConfigElement[]
                    {
                        new ConfigPair("name", rn[0].Trim()),
                        new ConfigPair("amount", PartLaunchSettings.FormatDouble(fill)),
                        new ConfigPair("maxAmount", rm[0]),
                    })
                    : new ConfigNode(kept.Name, kept.Children);
                nodes.Add(copy);
                elements.Add(copy);
            }
        }

        // --- Action groups (plan 375): inside the matching MODULE blocks, defaults included, unknown actions as read ---
        catalogue.TryGet(entry.PartName, out var actionDef);
        CraftActionGroups.Append(actionDef, settings?.Actions, nodes, elements);
    }

    /// <summary>
    /// Return the engine MODULE name for a part definition, or null if the part has no engine module.
    /// </summary>
    private static string? GetEngineModuleName(PartDefinition def)
    {
        // Plan 2361 (E): a DLL engine's module (the engine family, which the provider gives an editor state) is the module the limit is written to.
        var moduleIndex = -1;
        foreach (var node in def.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            moduleIndex++;
            var names = node.GetValues("name");
            if (names.Count == 0)
                continue;
            var name = names[0];
            if (string.Equals(name, "ModuleEngines", StringComparison.Ordinal)
                || string.Equals(name, "ModuleEnginesFX", StringComparison.Ordinal))
                return name;
            if (name.StartsWith(Periapsis.Sim.Craft.EngineModuleNames.FamilyPrefix, StringComparison.Ordinal)
                && Periapsis.Sim.World.ExternalModules.EditorEngineStateOf(def, moduleIndex) is not null)
                return name.Trim();
        }
        return null;
    }

    /// <summary>Plan 1776: whether the part's config names any RESOURCE node (a DLL module's resources are read from its stand-in instead).</summary>
    private static bool HasConfigResources(PartDefinition def) =>
        def.SourceNode.Nodes.Any(node => string.Equals(node.Name, "RESOURCE", StringComparison.Ordinal));

    /// <summary>
    /// Plan 1776: one RESOURCE node per resource a DLL module gave the part (name, capacity and amount as the module left it). The player's fill of a
    /// resource wins over the module's amount.
    /// </summary>
    private static void EmitModuleResourceNodes(
        Periapsis.Sim.World.ExternalPartScale scale,
        IReadOnlyDictionary<string, double>? fills,
        List<ConfigNode> nodes,
        List<ConfigElement> elements)
    {
        foreach (var (name, max) in scale.ResourceMaxAmounts)
        {
            var amount = fills is not null && fills.TryGetValue(name, out var fill) ? fill
                : scale.ResourceAmounts.TryGetValue(name, out var moduleAmount) ? moduleAmount
                : max;
            var resNode = new ConfigNode("RESOURCE", new ConfigElement[]
            {
                new ConfigPair("name", name),
                new ConfigPair("amount", PartLaunchSettings.FormatDouble(amount)),
                new ConfigPair("maxAmount", PartLaunchSettings.FormatDouble(max)),
            });
            nodes.Add(resNode);
            elements.Add(resNode);
        }
    }

    /// <summary>
    /// Plan 1775: the resource names a kept node list already holds RESOURCE nodes for (the part's saved capacities); those are written from the kept node.
    /// </summary>
    private static IReadOnlySet<string> KeptResourceNames(IReadOnlyList<ConfigNode>? kept)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (kept is null)
            return names;
        foreach (var node in kept)
            if (node.Name == "RESOURCE" && node.GetValues("name") is { Count: > 0 } n)
                names.Add(n[0].Trim());
        return names;
    }

    /// <summary>
    /// Emit instance RESOURCE nodes from the part definition, overriding amounts from the
    /// player's fill settings. Resources not in <paramref name="fills"/> use the definition's
    /// default amount.
    /// </summary>
    private static void EmitResourceNodes(
        PartDefinition def,
        IReadOnlyDictionary<string, double> fills,
        List<ConfigNode> nodes,
        List<ConfigElement> elements,
        IReadOnlySet<string> written)
    {
        foreach (var node in def.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "RESOURCE", StringComparison.Ordinal))
                continue;

            var nameValues = node.GetValues("name");
            var maxValues = node.GetValues("maxAmount");
            if (nameValues.Count == 0 || maxValues.Count == 0 || written.Contains(nameValues[0]))
                continue;

            var resName = nameValues[0];
            var maxAmount = maxValues[0];

            // Use the player's fill if set, otherwise the definition's default amount
            var amount = fills.TryGetValue(resName, out var fillAmount)
                ? PartLaunchSettings.FormatDouble(fillAmount)
                : (node.GetValues("amount").Count > 0 ? node.GetValues("amount")[0] : maxAmount);

            var resNode = new ConfigNode("RESOURCE", new ConfigElement[]
            {
                new ConfigPair("name", resName),
                new ConfigPair("amount", amount),
                new ConfigPair("maxAmount", maxAmount),
            });
            nodes.Add(resNode);
            elements.Add(resNode);
        }
    }

    private static Dictionary<string, PartClassification> ClassifyAllParts(
        EditorAssemblyDraft draft,
        PartCatalogue catalogue)
    {
        var result = new Dictionary<string, PartClassification>(StringComparer.Ordinal);

        foreach (var entry in draft.Entries)
        {
            if (!catalogue.TryGet(entry.PartName, out var def) || def is null)
            {
                result[entry.EntryId] = new PartClassification(false, false, false, false);
                continue;
            }

            var isDecoupler = IsDecoupler(def);
            var isStageAction = IsStageAction(def);
            var isDockingNode = IsDockingNode(def);
            var isLaunchClamp = IsLaunchClamp(def);

            result[entry.EntryId] = new PartClassification(isDecoupler, isStageAction, isDockingNode, isLaunchClamp);
        }

        return result;
    }

    private static bool IsDecoupler(PartDefinition def)
    {
        return HasModule(def, "ModuleDecouple")
            || HasModule(def, "ModuleAnchoredDecoupler")
            || HasModule(def, "ModuleProceduralFairing")
            || HasModule(def, "ModuleServiceModule");
    }

    private static bool IsStageAction(PartDefinition def)
    {
        // Plan 2361 (E): an engine the provider supplies (a DLL engine) is a stage action too, as the stager has it (PartStagingEligibility.IsEngine).
        return HasModule(def, "ModuleEngines")
            || HasModule(def, "ModuleEnginesFX")
            || HasModule(def, "MultiModeEngine")
            || Periapsis.Sim.Presentation.PartStagingEligibility.IsEngine(def)
            || HasModule(def, "ModuleDecouple")
            || HasModule(def, "ModuleAnchoredDecoupler")
            || IsLaunchClamp(def)
            || HasModule(def, "ModuleParachute")
            || HasModule(def, "ModuleProceduralFairing")
            || HasModule(def, "ModuleServiceModule");
    }

    private static bool IsDockingNode(PartDefinition def) =>
        HasModule(def, "ModuleDockingNode");

    private static bool IsLaunchClamp(PartDefinition def) =>
        Periapsis.Data.Parts.LaunchClampData.HasClamp(def);

    private static bool HasModule(PartDefinition def, string moduleName)
    {
        foreach (var moduleNode in def.SourceNode.Nodes)
        {
            if (!string.Equals(moduleNode.Name, "MODULE", StringComparison.Ordinal))
                continue;

            var names = moduleNode.GetValues("name");
            foreach (var name in names)
            {
                if (string.Equals(name, moduleName, StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    private static Dictionary<string, StagingFields> ComputeStagingFields(
        EditorAssemblyDraft draft,
        Dictionary<string, PartClassification> classification,
        Dictionary<string, string> partIds)
    {
        var result = new Dictionary<string, StagingFields>(StringComparer.Ordinal);

        // Build parent→child map for tree walk
        var childrenByParent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var entry in draft.Entries)
        {
            if (entry.ParentEntryId is not null)
            {
                if (!childrenByParent.TryGetValue(entry.ParentEntryId, out var children))
                {
                    children = new List<string>();
                    childrenByParent[entry.ParentEntryId] = children;
                }

                children.Add(entry.EntryId);
            }
        }

        // Compute dstg and sepI via tree walk from root.
        var rootId = draft.RootEntryId;
        if (rootId is not null)
        {
            var dstgByEntry = new Dictionary<string, int>(StringComparer.Ordinal);
            var sepiByEntry = new Dictionary<string, int>(StringComparer.Ordinal);

            // Root: dstg is 1 if decoupler, else 0; sepI is istg value
            var rootEntry = draft.Entries[0];
            var rootIsDecoupler = classification[rootId].IsDecoupler;
            dstgByEntry[rootId] = rootIsDecoupler ? 1 : 0;
            sepiByEntry[rootId] = rootEntry.Stage ?? -1;

            // BFS/DFS from root to compute dstg and sepI for all descendants
            WalkTreeComputeStagingFields(
                rootId, draft, classification, childrenByParent, dstgByEntry, sepiByEntry);

            // Compute sqor: istg if stage-action and istg >= 0, else -1
            // Compute sidx: group by istg, then by symmetry group
            var sqorByEntry = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in draft.Entries)
            {
                var isStageAction = classification[entry.EntryId].IsStageAction;
                var istg = entry.Stage ?? -1;
                sqorByEntry[entry.EntryId] = (isStageAction && istg >= 0) ? istg : -1;
            }

            // sidx: number symmetry groups acting in each stage
            var sidxByEntry = ComputeSidx(draft, sqorByEntry);

            // Build final result
            foreach (var entry in draft.Entries)
            {
                var dstg = dstgByEntry.TryGetValue(entry.EntryId, out var d) ? d : 0;
                var sepI = sepiByEntry.TryGetValue(entry.EntryId, out var s) ? s : -1;
                var sqor = sqorByEntry[entry.EntryId];
                var sidx = sidxByEntry.TryGetValue(entry.EntryId, out var si) ? si : -1;

                result[entry.EntryId] = new StagingFields(dstg, sepI, sqor, sidx);
            }
        }

        return result;
    }

    private static void WalkTreeComputeStagingFields(
        string entryId,
        EditorAssemblyDraft draft,
        Dictionary<string, PartClassification> classification,
        Dictionary<string, List<string>> childrenByParent,
        Dictionary<string, int> dstgByEntry,
        Dictionary<string, int> sepiByEntry)
    {
        if (!childrenByParent.TryGetValue(entryId, out var children))
            return;

        var parentDstg = dstgByEntry[entryId];
        var parentSepi = sepiByEntry[entryId];
        var parentIsDecoupler = classification[entryId].IsDecoupler;

        foreach (var childId in children)
        {
            var child = draft.Entries.First(e => e.EntryId == childId);
            var childIsDecoupler = classification[childId].IsDecoupler;
            var childIsLaunchClamp = classification[childId].IsLaunchClamp;
            var childIsDockingNode = classification[childId].IsDockingNode;

            // dstg: dstg(child) = dstg(parent) + [parent is decoupler] + [child is decoupler]
            var childDstg = parentDstg
                + (parentIsDecoupler ? 1 : 0)
                + (childIsDecoupler ? 1 : 0);
            dstgByEntry[childId] = childDstg;

            // sepI: apply the four-case rule (§12.6.2.8) — the reset case fires when
            // the CHILD itself is the decoupler/clamp (it anchors its own piece),
            // not when the parent is one.
            int childSepi;
            if (childIsDecoupler || childIsLaunchClamp)
            {
                // Reset: decoupler or clamp acts as an anchor
                childSepi = child.Stage ?? -1;
            }
            else if (childIsDockingNode)
            {
                // Docking: increment (docking opens a new piece)
                childSepi = parentSepi + 1;
            }
            else
            {
                // Inherit from parent
                childSepi = parentSepi;
            }

            sepiByEntry[childId] = childSepi;

            // Recursively walk children
            WalkTreeComputeStagingFields(
                childId, draft, classification, childrenByParent, dstgByEntry, sepiByEntry);
        }
    }

    private static Dictionary<string, int> ComputeSidx(
        EditorAssemblyDraft draft,
        Dictionary<string, int> sqorByEntry)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);

        // Group entries with sqor >= 0 by istg first (sidx is contiguous 0..k *within*
        // one (file, istg) group, §12.6.2.7 — not a file-wide counter), then by
        // symmetry group id within that stage. An ungrouped entry (null group id) is
        // its own singleton group: keying purely on SymmetryGroupId would otherwise
        // collapse every ungrouped part in the same stage onto index 0.
        var nextIndexByStage = new Dictionary<int, int>();
        var groupIndex = new Dictionary<(int Stage, string GroupKey), int>();

        foreach (var entry in draft.Entries)
        {
            var sqor = sqorByEntry[entry.EntryId];
            if (sqor == -1)
            {
                result[entry.EntryId] = -1;
                continue;
            }

            var groupKey = entry.SymmetryGroupId ?? ("__entry__" + entry.EntryId);
            var key = (sqor, groupKey);
            if (!groupIndex.TryGetValue(key, out var idx))
            {
                nextIndexByStage.TryGetValue(sqor, out idx);
                groupIndex[key] = idx;
                nextIndexByStage[sqor] = idx + 1;
            }

            result[entry.EntryId] = idx;
        }

        return result;
    }

    private static string Vector3ToString(Vec3 vec) =>
        $"{ConfigWriter.FormatFloat(vec.X)},{ConfigWriter.FormatFloat(vec.Y)},{ConfigWriter.FormatFloat(vec.Z)}";

    private static string QuaternionToString(Quat quat) =>
        $"{ConfigWriter.FormatFloat(quat.X)},{ConfigWriter.FormatFloat(quat.Y)},{ConfigWriter.FormatFloat(quat.Z)},{ConfigWriter.FormatFloat(quat.W)}";

    private readonly record struct PartClassification(
        bool IsDecoupler,
        bool IsStageAction,
        bool IsDockingNode,
        bool IsLaunchClamp);

    private readonly record struct StagingFields(
        int Dstg,
        int SepI,
        int Sqor,
        int Sidx);

    /// <summary>Craft-file <c>type</c> token for a facility. The two literals are the format's,
    /// not ours — they must byte-match what the reference install writes.</summary>
    private static string FacilityTypeName(EditorFacility facility) =>
        facility == EditorFacility.SPH ? "SPH" : "VAB";
}

