// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 093: an attach node's position in metres is the config position x <c>scale</c> (absent 1) x
/// <c>rescaleFactor</c> (absent 1.25); directions are unscaled (docs/01 §7.1 "Units of a node position").
/// </summary>
public class PartScale093Tests
{
    private readonly ITestOutputHelper _out;
    public PartScale093Tests(ITestOutputHelper o) => _out = o;

    private static PartDefinition Part(string keys, string nodeLine) => PartDefinition.Parse($@"
PART
{{
    name = scaleTestPart
    mass = 1
{keys}
    {nodeLine}
}}");

    [Fact]
    public void Scale_key_without_rescaleFactor_gives_the_saved_node_of_a_tank_engine()
    {
        // The shape of the 1.25 m engines: scale = 0.1, no rescaleFactor, top node 7.21461 -> 0.9018.
        var p = Part("    scale = 0.1", "node_stack_top = 0, 7.21461, 0, 0, 1, 0, 2");
        Assert.Equal(0.1, p.ScaleKey, 9);
        Assert.Equal(1.25, p.RescaleFactor, 9);
        Assert.Equal(0.125, p.NodeScale, 9);
        Assert.Equal(1.25, p.ModelScale, 9);
        var n = Assert.Single(p.GetAttachmentNodes());
        Assert.Equal(0.9018, n.PosY, 4);
        Assert.Equal(1.0, n.DirY, 9);
        Assert.Equal(2, n.SizeClass);
        // Merged from Neither_key_means_1_25_and_junk_falls_back_to_the_absent_value.
        var neither = Part("", "node_stack_top = 0, 1, 0, 0, 1, 0");
        Assert.Equal(1.25, neither.NodeScale, 9);
        Assert.Equal(1.25, Assert.Single(neither.GetAttachmentNodes()).PosY, 9);
        var junk = Part("    scale = banana\n    rescaleFactor = ", "node_stack_top = 0, 1, 0, 0, 1, 0");
        Assert.Equal(1.0, junk.ScaleKey, 9);
        Assert.Equal(1.25, junk.RescaleFactor, 9);
    }

    [Fact]
    public void Unit_keys_leave_positions_unchanged_and_the_other_scale_keys_multiply_them()
    {
        // Merged from Both_keys_multiply_the_chute_node and RescaleFactor_half_scales_the_node_by_half.
        var p = Part("    scale = 1\n    rescaleFactor = 1", "node_stack_top = 0.1, 0.5, -0.2, 0, 1, 0, 1");
        Assert.Equal(1.0, p.NodeScale, 9);
        var n = Assert.Single(p.GetAttachmentNodes());
        Assert.Equal(0.1, n.PosX, 9);
        Assert.Equal(0.5, n.PosY, 9);
        Assert.Equal(-0.2, n.PosZ, 9);
        // scale = 0.1, rescaleFactor = 1: -0.020649 -> -0.0020649; the model is scaled by rescaleFactor alone.
        var chute = Part("    scale = 0.1\n    rescaleFactor = 1", "node_stack_bottom = 0, -0.020649, 0, 0, -1, 0, 0");
        Assert.Equal(0.1, chute.NodeScale, 9);
        Assert.Equal(1.0, chute.ModelScale, 9);
        Assert.Equal(-0.0020649, Assert.Single(chute.GetAttachmentNodes()).PosY, 9);
        var half = Part("    rescaleFactor = 0.5", "node_attach = 1, 2, 3, 1, 0, 0, 0");
        Assert.Equal(0.5, half.NodeScale, 9);
        var h = Assert.Single(half.GetAttachmentNodes());
        Assert.Equal(0.5, h.PosX, 9);
        Assert.Equal(1.0, h.PosY, 9);
        Assert.Equal(1.5, h.PosZ, 9);
        Assert.Equal(1.0, h.DirX, 9);
    }

    /// <summary>
    /// Over the install's craft: every <c>attN</c> value agrees with the scaled config node, except the
    /// variant-moved <c>bottom</c> nodes. Denominator: resolvable joints (1,037 on the reference install).
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_craft_attN_agree_with_scaled_nodes()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        var ships = Path.Combine(root, "Ships");
        if (!Directory.Exists(gameData) || !Directory.Exists(ships)) { _out.WriteLine("no GameData/Ships"); return; }

        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var byKey = new Dictionary<string, PartDefinition>();
        foreach (var part in catalogue.Parts)
            byKey.TryAdd(part.JoinKey, part);

        var partRx = new Regex(@"(?m)^PART\s*$");
        var nameRx = new Regex(@"(?m)^\s*part\s*=\s*(\S+)");
        var attRx = new Regex(@"(?m)^\s*attN\s*=\s*(\w+),[^|]*\|([-0-9.Ee]+)\|");
        int scored = 0, agree = 0, skipped = 0;
        var misses = new List<(string Part, string Node, bool Variants)>();
        foreach (var file in Directory.EnumerateFiles(ships, "*.craft", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (var block in partRx.Split(text).Skip(1))
            {
                var nm = nameRx.Match(block);
                if (!nm.Success) continue;
                var raw = nm.Groups[1].Value;
                var partName = raw.Substring(0, Math.Max(0, raw.LastIndexOf('_'))).Replace('.', '_');
                foreach (Match m in attRx.Matches(block))
                {
                    if (!byKey.TryGetValue(partName, out var def)) { skipped++; continue; }
                    // The census's node names drop the node_stack_ prefix.
                    var key = m.Groups[1].Value == "srfAttach" ? "node_attach" : "node_stack_" + m.Groups[1].Value;
                    var node = def.GetAttachmentNodes().Where(n => n.Key == key).Cast<AttachmentNode?>().FirstOrDefault();
                    if (node is null) { skipped++; continue; }
                    scored++;
                    var saved = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (Math.Abs(node.Value.PosY - saved) <= 1e-3 + 1e-4 * Math.Abs(saved)) agree++;
                    else misses.Add((def.Name, m.Groups[1].Value, def.SourceNode.Nodes.Any(n =>
                        n.GetValues("name") is { Count: > 0 } v && v[0] == "ModulePartVariants")));
                }
            }
        }

        _out.WriteLine($"attN agreement: {agree} of {scored} scored, {skipped} skipped, {misses.Count} misses");
        foreach (var x in misses) _out.WriteLine($"  miss {x.Part} {x.Node} variants={x.Variants}");

        // 1,028 agreed of 1,037 before 2026-12-11, when the owner took the Mk2 expansion's M2X craft out of the install's Ships
        // (plan 2339 cause 3): 960 of 964 since, the four misses all variant-moved bottom nodes.
        Assert.True(agree >= 960,$"only {agree} of {scored} attN values agree");
        Assert.All(misses, x =>
        {
            Assert.Equal("bottom", x.Node);
            Assert.True(x.Variants, $"{x.Part} {x.Node} misses and has no ModulePartVariants");
        });
    }
}
