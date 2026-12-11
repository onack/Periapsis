// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Periapsis.Data.Config;

namespace Periapsis.Data.Parts;

/// <summary>A <c>MODEL</c> block's own placement in the part frame: position, Euler rotation in degrees (Unity order) and scale.</summary>
public readonly record struct PartPlacement((double X, double Y, double Z) Position, (double X, double Y, double Z) RotationDegrees, (double X, double Y, double Z) Scale)
{
    /// <summary>True when the block sits at the part's origin, unturned, at scale one.</summary>
    public bool IsIdentity => Position == (0, 0, 0) && RotationDegrees == (0, 0, 0) && Scale == (1, 1, 1);
}

/// <summary>One <c>MODEL</c> block of a part after the first (plan 990): the model file and the block's own placement in the part frame.</summary>
/// <param name="Path">The resolved <c>.mu</c> file (it exists).</param>
/// <param name="Reference">The block's raw <c>model</c> value.</param>
/// <param name="Position">The block's <c>position</c> line, zero without one.</param>
/// <param name="RotationDegrees">The block's <c>rotation</c> line (Euler degrees), zero without one.</param>
/// <param name="Scale">The block's <c>scale</c> line, one without one.</param>
public readonly record struct PartModelBlock(string Path, string Reference, (double X, double Y, double Z) Position, (double X, double Y, double Z) RotationDegrees, (double X, double Y, double Z) Scale);

/// <summary>
/// The <c>MODEL</c> blocks of a part beyond the one <see cref="PartModelPathResolver"/> chose (plan 990). A part with several blocks is one object made of all of them: the engine plates
/// carry the plate as the first block and five shrouds as later ones (the variants switch the shrouds), the fairing bases a truss. The head used to load the first block only, so a plate drew no
/// shroud at all. A part whose resolver picked a later block for its variant (the nose cones, plan 444) is left as it was: this returns nothing for it.
/// </summary>
public static class PartModelBlocks
{
    /// <summary>The blocks after the first that name a model which exists, in file order. Empty for a part with one block, a part-level <c>model</c> key or a variant-chosen model.</summary>
    public static IReadOnlyList<PartModelBlock> Extras(PartDefinition definition, string gameDataPath)
    {
        var node = definition.SourceNode;
        if (node.Name != PartDefinition.NodeName)
            node = FirstPart(node) ?? node;
        if (node.GetValues("model").Count > 0)
            return Array.Empty<PartModelBlock>();
        var blocks = PartModelPathResolver.ModelBlocks(node);
        if (blocks.Count < 2 || PartModelPathResolver.ChooseVariantModel(node, gameDataPath) is not null || OwnsItsModels(node))
            return Array.Empty<PartModelBlock>();
        // Plan 2280: every block but the one that carries the part's model (normally the first; a later one when the first's file is missing).
        var primary = PartModelPathResolver.PrimaryModelIndex(node, gameDataPath);
        var result = new List<PartModelBlock>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i == primary)
                continue;
            var reference = blocks[i].GetValues("model")[0].Trim();
            var path = ResolveReference(reference, gameDataPath);
            if (path is null)
                continue;
            result.Add(new PartModelBlock(path, reference, Vec(blocks[i], "position", 0), Vec(blocks[i], "rotation", 0), Vec(blocks[i], "scale", 1)));
        }
        return result;
    }

    /// <summary>
    /// Plan 1010: the placement lines of the part's first <c>MODEL</c> block (its model is the one <see cref="PartModelPathResolver"/> chose). Zero position and rotation, scale one, for a part with a
    /// part-level <c>model</c> key, no block, or a variant-chosen later block (plan 444: those keep the placement they always had, none).
    /// </summary>
    public static (PartPlacement Placement, bool Applies) FirstPlacement(PartDefinition definition, string gameDataPath)
    {
        var none = (new PartPlacement((0, 0, 0), (0, 0, 0), (1, 1, 1)), false);
        var node = definition.SourceNode;
        if (node.Name != PartDefinition.NodeName)
            node = FirstPart(node) ?? node;
        if (node.GetValues("model").Count > 0)
            return none;
        var blocks = PartModelPathResolver.ModelBlocks(node);
        if (blocks.Count == 0 || OwnsItsModels(node) || (blocks.Count > 1 && PartModelPathResolver.ChooseVariantModel(node, gameDataPath) is not null))
            return none;
        // Plan 2280: the block that carries the model (see PartModelPathResolver.PrimaryModelIndex).
        var first = blocks[PartModelPathResolver.PrimaryModelIndex(node, gameDataPath)];
        return (new PartPlacement(Vec(first, "position", 0), Vec(first, "rotation", 0), Vec(first, "scale", 1)), true);
    }

    /// <summary>
    /// A payload fairing base (<c>ModuleProceduralFairing</c>): its later <c>MODEL</c> block is the auto truss, a prefab the module clones into the interstages it builds, not an object of the base
    /// (drawn as part of the base it stood 3 to 12 m tall), and its first block's 180 degree turn belongs to the module's own base mesh handling. Such a part keeps the single model it always had.
    /// </summary>
    private static bool OwnsItsModels(ConfigNode partNode)
    {
        foreach (var child in partNode.Nodes)
            if (child.Name == "MODULE" && child.GetValues("name") is { Count: > 0 } names && string.Equals(names[0].Trim(), "ModuleProceduralFairing", StringComparison.Ordinal))
                return true;
        return false;
    }

    private static string? ResolveReference(string reference, string gameDataPath)
    {
        var model = System.IO.Path.Combine(gameDataPath, reference.Replace('/', System.IO.Path.DirectorySeparatorChar) + ".mu");
        if (File.Exists(model))
            return model;
        var folder = System.IO.Path.GetDirectoryName(model);
        if (folder is null)
            return null;
        var v2 = System.IO.Path.Combine(folder + "_v2", System.IO.Path.GetFileName(model));
        return File.Exists(v2) ? v2 : null;
    }

    private static (double X, double Y, double Z) Vec(ConfigNode block, string key, double fallback)
    {
        var lines = block.GetValues(key);
        if (lines.Count > 0)
        {
            var parts = lines[0].Split(',');
            if (parts.Length == 3
                && double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                && double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                && double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                return (x, y, z);
        }
        return (fallback, fallback, fallback);
    }

    private static ConfigNode? FirstPart(ConfigNode node)
    {
        if (node.Name == PartDefinition.NodeName)
            return node;
        foreach (var child in node.Nodes)
        {
            if (FirstPart(child) is { } found)
                return found;
        }
        return null;
    }
}
