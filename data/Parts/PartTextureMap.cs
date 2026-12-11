// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using Periapsis.Data.Config;
using Periapsis.Data.Texture;

namespace Periapsis.Data.Parts;

/// <summary>
/// The texture replacements a part's <c>MODEL</c> block names (plan 353): <c>texture = &lt;name&gt;, &lt;GameData-rooted path&gt;</c>, which says the model's texture called
/// <c>name</c> is the file at <c>path</c> instead. A part whose folder holds a stand-in of the same name (a 16 x 16 or 8 x 8 placeholder next to the model: 496 bytes for the
/// HECS2 probe core, which is why its texture looked tiny) is shown the replacement, not the stand-in; one with no file of that name beside the model is shown the replacement
/// instead of nothing. Without this rule the head resolves a model's texture beside the model alone. Corpus (the stock install): 12 <c>MODEL</c> blocks carry such lines, 19 lines;
/// 5 parts (the HECS2, the Octo2 probe core, the rover body, two nose cones with rotor blades; 9 of the 19 lines) had a placeholder where the real image sits, the other 10 lines name a file that is missing beside the model or the same file.
/// <para>One rule for every head: the replacement is a stem (the extension a config gives is not trusted, as for model references); it resolves by <see cref="TextureResolver"/>.</para>
/// </summary>
public static class PartTextureMap
{
    /// <summary>
    /// The replacements of the <c>MODEL</c> block that names the part's model (the first with a <c>model</c> key, or the first later one whose file exists, as <see cref="PartModelPathResolver"/> picks it, plan 2280), keyed by the model's
    /// texture name without extension (case-insensitive); the value is the replacement's absolute path without extension. Empty when there are none.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Read(PartDefinition definition, string gameDataPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var node = definition.SourceNode;
        if (node.Name != PartDefinition.NodeName)
            node = FirstPart(node) ?? node;
        if (node.GetValues("model").Count > 0)
            return map; // a part-level model key: no MODEL block applies
        var blocks = PartModelPathResolver.ModelBlocks(node);
        if (blocks.Count == 0)
            return map;
        // Plan 2280: the block that carries the model (the first, unless its file is missing; see PartModelPathResolver.PrimaryModelIndex).
        foreach (var line in blocks[PartModelPathResolver.PrimaryModelIndex(node, gameDataPath)].GetValues("texture"))
        {
            var comma = line.IndexOf(',');
            if (comma <= 0)
                continue;
            var name = Path.GetFileNameWithoutExtension(line.Substring(0, comma).Trim().Replace('\\', '/'));
            var path = line.Substring(comma + 1).Trim().Replace('\\', '/');
            if (name.Length == 0 || path.Length == 0)
                continue;
            map[name] = Path.Combine(gameDataPath, path.Replace('/', Path.DirectorySeparatorChar));
        }
        return map;
    }

    /// <summary>Resolves a model's texture reference: through <paramref name="map"/> when it names the texture, else beside <paramref name="modelDirectory"/> (<see cref="TextureResolver"/>).</summary>
    public static TextureResolveResult Resolve(string modelDirectory, string reference, IReadOnlyDictionary<string, string>? map)
    {
        if (map is { Count: > 0 } && map.TryGetValue(Path.GetFileNameWithoutExtension(reference.Replace('\\', '/')), out var replacement))
        {
            var found = TextureResolver.Resolve(Path.GetDirectoryName(replacement) ?? modelDirectory, Path.GetFileName(replacement));
            if (found.Success)
                return found;
        }
        return TextureResolver.Resolve(modelDirectory, reference);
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
