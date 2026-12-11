// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Config;

namespace Periapsis.Data.Parts;

/// <summary>How <see cref="PartModelPathResolver"/> arrived at the file it returned.</summary>
public enum PartModelSource
{
    /// <summary>The path the config names (<c>model</c>, <c>MODEL { model }</c> or <c>mesh</c>), whether or not the file exists.</summary>
    Named,

    /// <summary>The named file was missing; the same name with <c>_v2</c> on the folder and the file exists.</summary>
    V2Fallback,

    /// <summary>A <c>mesh</c> key did not resolve; the part's folder holds exactly one <c>.mu</c> and that is used (docs/21 §2.3).</summary>
    SingleMuFallback,
}

/// <summary>The resolved model file of a part, the config text it came from, and which rule produced it.</summary>
/// <param name="Path">Absolute path. For <see cref="PartModelSource.Named"/> the file may not exist.</param>
/// <param name="Reference">The raw <c>model</c> / <c>mesh</c> value from the config.</param>
/// <param name="Source">The rule that produced <paramref name="Path"/>.</param>
public readonly record struct PartModelResolution(string Path, string Reference, PartModelSource Source);

/// <summary>
/// Which <c>.mu</c> file a part uses. One rule for every presentation head (plan 259); it used to be written twice.
/// Rule order, first hit wins:
/// <list type="number">
///   <item>a PART-level <c>model</c> key: GameData-rooted, forward slashes, no extension, <c>.mu</c> appended;</item>
///   <item>a <c>model</c> key inside the first <c>MODEL</c> child that has one: the same form;</item>
///   <item>the legacy <c>mesh</c> key: relative to the part's config folder, <c>.mu</c> appended when it has no extension.</item>
/// </list>
/// If the named file is missing, the folder and file are tried with <c>_v2</c> appended; a <c>mesh</c> key then falls
/// back to the part's folder if it holds exactly one <c>.mu</c>. When nothing exists the named path is returned anyway,
/// so the caller can report what it looked for. This type does no logging; <see cref="PartModelResolution.Source"/> and
/// <see cref="PartModelResolution.Reference"/> carry what a caller needs to log.
/// </summary>
public static class PartModelPathResolver
{
    /// <summary>Finds the PART node whose <c>name</c> equals <paramref name="partName"/>, searching nested nodes.</summary>
    public static ConfigNode? FindPartNode(IEnumerable<ConfigNode> nodes, string partName)
    {
        foreach (var node in nodes)
        {
            if (node.Name == PartDefinition.NodeName)
            {
                var names = node.GetValues("name");
                if (names.Count > 0 && names[0] == partName)
                    return node;
            }
            var found = FindPartNode(node.Nodes, partName);
            if (found is not null)
                return found;
        }
        return null;
    }

    /// <summary>
    /// Resolves from a parsed <see cref="PartDefinition"/>. A definition built from a file carries its
    /// <see cref="PartDefinition.ConfigDirectory"/>; one built from text does not, and a <c>mesh</c> key is then taken
    /// relative to the GameData root.
    /// </summary>
    public static PartModelResolution? Resolve(PartDefinition definition, string gameDataPath)
    {
        var node = definition.SourceNode;
        if (node.Name != PartDefinition.NodeName)
            node = FirstPartNode(node) ?? node;
        return Resolve(node, definition.ConfigDirectory ?? gameDataPath, gameDataPath);
    }

    /// <summary>Resolves from a PART node, the folder its config file sits in, and the GameData root. Null when the node names no model.</summary>
    public static PartModelResolution? Resolve(ConfigNode partNode, string configDirectory, string gameDataPath)
    {
        var (reference, isMesh) = ModelReference(partNode);
        if (!isMesh && partNode.GetValues("model").Count == 0)
            reference = ChooseVariantModel(partNode, gameDataPath) ?? PrimaryBlockReference(partNode, gameDataPath) ?? reference;
        if (string.IsNullOrEmpty(reference))
            return ImplicitModel(configDirectory);

        var relative = reference!.Replace('/', Path.DirectorySeparatorChar);
        if (isMesh)
        {
            var full = Path.Combine(configDirectory, relative);
            if (string.IsNullOrEmpty(Path.GetExtension(relative)))
                full += ".mu";
            if (File.Exists(full))
                return new PartModelResolution(full, reference, PartModelSource.Named);

            var v2 = V2Path(full, keepExtension: true);
            if (File.Exists(v2))
                return new PartModelResolution(v2, reference, PartModelSource.V2Fallback);

            var single = Directory.Exists(configDirectory) ? Directory.GetFiles(configDirectory, "*.mu") : Array.Empty<string>();
            return single.Length == 1
                ? new PartModelResolution(single[0], reference, PartModelSource.SingleMuFallback)
                : new PartModelResolution(full, reference, PartModelSource.Named);
        }

        var model = Path.Combine(gameDataPath, relative + ".mu");
        if (File.Exists(model))
            return new PartModelResolution(model, reference, PartModelSource.Named);
        var modelV2 = V2Path(model, keepExtension: false);
        return File.Exists(modelV2)
            ? new PartModelResolution(modelV2, reference, PartModelSource.V2Fallback)
            : new PartModelResolution(model, reference, PartModelSource.Named);
    }

    /// <summary>The <c>MODEL</c> children of a part that name a model (a non-empty <c>model</c> key), in file order.</summary>
    public static IReadOnlyList<ConfigNode> ModelBlocks(ConfigNode partNode)
    {
        var blocks = new List<ConfigNode>();
        foreach (var child in partNode.Nodes)
            if (child.Name == "MODEL" && child.GetValues("model") is { Count: > 0 } names && !string.IsNullOrEmpty(names[0]))
                blocks.Add(child);
        return blocks;
    }

    /// <summary>
    /// Plan 2280: the index, in <see cref="ModelBlocks"/>, of the block that carries the part's model. The first block, unless its file is missing and a later block's file exists:
    /// the DMagic Universal Storage parts name a wedge model of a mod the install lacks in their first <c>MODEL</c>, and their own model in the next block (its <c>parent</c> is that
    /// absent wedge). Such a part draws the block that exists, at its own placement and with its own texture lines; a part whose first block exists keeps it. 0 when no block exists.
    /// </summary>
    public static int PrimaryModelIndex(ConfigNode partNode, string gameDataPath)
    {
        var blocks = ModelBlocks(partNode);
        if (blocks.Count < 2 || ModelFileExists(blocks[0].GetValues("model")[0], gameDataPath))
            return 0;
        for (var i = 1; i < blocks.Count; i++)
            if (ModelFileExists(blocks[i].GetValues("model")[0], gameDataPath))
                return i;
        return 0;
    }

    /// <summary>The reference of the block <see cref="PrimaryModelIndex"/> picks, or null when the part has no <c>MODEL</c> block with a model.</summary>
    private static string? PrimaryBlockReference(ConfigNode partNode, string gameDataPath)
    {
        var blocks = ModelBlocks(partNode);
        return blocks.Count == 0 ? null : blocks[PrimaryModelIndex(partNode, gameDataPath)].GetValues("model")[0].Trim();
    }

    private static bool ModelFileExists(string reference, string gameDataPath)
    {
        var model = Path.Combine(gameDataPath, reference.Trim().Replace('/', Path.DirectorySeparatorChar) + ".mu");
        return File.Exists(model) || File.Exists(V2Path(model, keepExtension: false));
    }

    /// <summary>
    /// Plan 1472: a part that names no model at all (no <c>model</c>, <c>MODEL</c> or <c>mesh</c> key: the Firespitter oblong multi-tank) uses the legacy default, a model called
    /// <c>model</c> beside its config; failing that, the one <c>.mu</c> in that folder (the same fallback as for a <c>mesh</c> key that does not resolve). A folder with none or several
    /// is no model (the prebuilt figures and the flag).
    /// </summary>
    private static PartModelResolution? ImplicitModel(string configDirectory)
    {
        if (!Directory.Exists(configDirectory))
            return null;
        var named = Path.Combine(configDirectory, "model.mu");
        if (File.Exists(named))
            return new PartModelResolution(named, "model", PartModelSource.Named);
        var single = Directory.GetFiles(configDirectory, "*.mu");
        return single.Length == 1 ? new PartModelResolution(single[0], "model", PartModelSource.SingleMuFallback) : null;
    }

    private static (string? Reference, bool IsMesh) ModelReference(ConfigNode part)
    {
        var direct = part.GetValues("model");
        if (direct.Count > 0 && !string.IsNullOrEmpty(direct[0]))
            return (direct[0], false);

        foreach (var child in part.Nodes)
        {
            if (child.Name != "MODEL")
                continue;
            var inner = child.GetValues("model");
            if (inner.Count > 0 && !string.IsNullOrEmpty(inner[0]))
                return (inner[0], false);
        }

        var mesh = part.GetValues("mesh");
        if (mesh.Count > 0 && !string.IsNullOrEmpty(mesh[0]))
            return (mesh[0], true);
        return (null, false);
    }

    /// <summary>
    /// A part with several <c>MODEL</c> blocks and a <c>ModulePartVariants</c> shows, under its base variant, only the objects the
    /// variant's <c>GAMEOBJECTS</c> turn on (plan 444: the protective nose cones carry a foam cone model and a cover model, and the
    /// base variant shows the cover's objects only). When the first <c>MODEL</c> holds only objects the base variant hides, returns the
    /// first later <c>MODEL</c> that holds one it shows; null otherwise (one model, no variants, no object list, or the first model is
    /// not the hidden one: engine plates keep theirs, the shrouds are later models the variant switches).
    /// </summary>
    public static string? ChooseVariantModel(ConfigNode partNode, string gameDataPath)
    {
        var models = new List<string>();
        foreach (var child in partNode.Nodes)
        {
            if (child.Name != "MODEL")
                continue;
            var inner = child.GetValues("model");
            if (inner.Count > 0 && !string.IsNullOrEmpty(inner[0]))
                models.Add(inner[0]);
        }
        if (models.Count < 2)
            return null;

        ConfigNode? module = null;
        foreach (var child in partNode.Nodes)
        {
            if (child.Name != "MODULE")
                continue;
            var names = child.GetValues("name");
            if (names.Count > 0 && names[0] == "ModulePartVariants")
            {
                module = child;
                break;
            }
        }
        if (module is null)
            return null;

        var baseName = module.GetValues("baseVariant");
        ConfigNode? variant = null;
        foreach (var v in module.Nodes)
        {
            if (v.Name != "VARIANT")
                continue;
            var vn = v.GetValues("name");
            if (variant is null || (baseName.Count > 0 && vn.Count > 0 && vn[0] == baseName[0]))
                variant = v;
            if (baseName.Count > 0 && vn.Count > 0 && vn[0] == baseName[0])
                break;
        }
        var objects = new List<string>();
        var hidden = new List<string>();
        foreach (var go in variant?.Nodes ?? Enumerable.Empty<ConfigNode>())
        {
            if (go.Name != "GAMEOBJECTS")
                continue;
            foreach (var pair in go.Pairs)
            {
                if (pair.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
                    objects.Add(pair.Key);
                else
                    hidden.Add(pair.Key);
            }
        }
        if (objects.Count == 0)
            return null;

        byte[]? Load(string model)
        {
            var path = Path.Combine(gameDataPath, model.Replace('/', Path.DirectorySeparatorChar) + ".mu");
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        // Only when the first model is the one the variant hides: it holds a hidden object and none shown. A part whose first model
        // names none of the listed objects (an engine plate, its shrouds being the later models) keeps it.
        var firstBytes = Load(models[0]);
        if (firstBytes is null || objects.Any(n => ContainsName(firstBytes, n)) || !hidden.Any(n => ContainsName(firstBytes, n)))
            return null;

        for (var i = 1; i < models.Count; i++)
        {
            var bytes = Load(models[i]);
            if (bytes is not null && objects.Any(n => ContainsName(bytes, n)))
                return models[i];
        }
        return null;
    }

    private static bool ContainsName(byte[] bytes, string name)
    {
        if (name.Length == 0 || name.Length > 127)
            return false;
        var pattern = new byte[name.Length + 1];
        pattern[0] = (byte)name.Length;
        for (var i = 0; i < name.Length; i++)
            pattern[i + 1] = (byte)name[i];
        return bytes.AsSpan().IndexOf(pattern) >= 0;
    }

    /// <summary>The path with <c>_v2</c> appended to the folder and to the file name (before the extension).</summary>
    private static string V2Path(string path, bool keepExtension)
    {
        var dir = Path.GetDirectoryName(path) ?? string.Empty;
        var parent = Path.GetDirectoryName(dir) ?? string.Empty;
        var folder = Path.GetFileName(dir);
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = keepExtension ? Path.GetExtension(path) : ".mu";
        return Path.Combine(parent, folder + "_v2", name + "_v2" + ext);
    }

    private static ConfigNode? FirstPartNode(ConfigNode node)
    {
        if (node.Name == PartDefinition.NodeName)
            return node;
        foreach (var child in node.Nodes)
        {
            var found = FirstPartNode(child);
            if (found is not null)
                return found;
        }
        return null;
    }
}
