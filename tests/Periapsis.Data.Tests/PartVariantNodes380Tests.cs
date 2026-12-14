// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 380: the variant a part is bound to decides its attach nodes; the shared rule against the install's own craft.</summary>
public class PartVariantNodes380Tests
{
    private readonly ITestOutputHelper _out;
    public PartVariantNodes380Tests(ITestOutputHelper o) => _out = o;

    private static PartDefinition Part(string text)
    {
        var name = Regex.Match(text, @"name = (\w+)").Groups[1].Value;
        return PartCatalogue.FromText("PART\n{\n" + text + "\n}\n").ByName[name];
    }

    private const string Poodle = @"
name = poodleLike
rescaleFactor = 1
node_stack_top = 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 2
node_stack_bottom = 0.0, -1.5, 0.0, 0.0, -1.0, 0.0, 2
MODULE
{
  name = ModulePartVariants
  baseVariant = TwoBell
  VARIANT { name = DoubleBell
    displayName = Double
    GAMEOBJECTS { Shroud1 = true }
    NODES { node_stack_bottom = 0.0, -1.5, 0.0, 0.0, -1.0, 0.0, 2 } }
  VARIANT { name = SingleBell
    displayName = Single
    mass = 0.01
    cost = 7
    GAMEOBJECTS { Shroud1 = false }
    NODES { node_stack_bottom = 0.0, -2.67668, 0.0, 0.0, -1.0, 0.0, 2 } }
}";

    [Fact]
    public void The_bound_variant_moves_the_bottom_node_and_the_default_is_the_first()
    {
        var def = Part(Poodle);
        double Bottom(PartDefinition d) => d.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom").PosY;
        Assert.Equal(-1.5, Bottom(def), 9);
        Assert.Equal(-1.5, Bottom(def.WithVariant("DoubleBell")), 9);
        Assert.Equal(-2.67668, Bottom(def.WithVariant("SingleBell")), 9);
        Assert.Equal(-1.5, Bottom(def.WithVariant("NoSuchVariant")), 9);
        Assert.Same(def, def.WithVariant(null));
        // The top node is the part's own, in every variant.
        Assert.Equal(0.0, def.WithVariant("SingleBell").GetAttachmentNodes().First(n => n.Key == "node_stack_top").PosY, 9);
    }

    [Fact]
    public void The_nodes_of_a_definition_are_read_once_and_a_variant_bound_copy_has_its_own_plan_468()
    {
        var def = Part(Poodle);
        var first = def.GetAttachmentNodes();
        Assert.Same(first, def.GetAttachmentNodes());
        var single = def.WithVariant("SingleBell");
        Assert.NotSame(first, single.GetAttachmentNodes());
        Assert.Same(single.GetAttachmentNodes(), single.GetAttachmentNodes());
        // Binding a variant leaves the unbound definition's nodes as they were.
        Assert.Same(first, def.GetAttachmentNodes());
        Assert.Equal(-1.5, def.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom").PosY, 9);
        // Merged from Nodes_are_scaled_like_the_parts_own: the nodes are scaled like the part's own geometry.
        var scaledDef = Part(Poodle.Replace("rescaleFactor = 1", "rescaleFactor = 0.5"));
        Assert.Equal(-2.67668 * 0.5, scaledDef.WithVariant("SingleBell").GetAttachmentNodes().First(n => n.Key == "node_stack_bottom").PosY, 9);
    }

    [Fact]
    public void Parsed_variant_carries_the_display_name_textures_and_deltas()
    {
        var text = Poodle.Replace("GAMEOBJECTS { Shroud1 = false }", "GAMEOBJECTS { Shroud1 = false }\n    TEXTURE { mainTextureURL = Squad/Parts/X/tex\n _BumpMap = Squad/Parts/X/n\n shader = KSP/Bumped Specular }\n    EXTRA_INFO { FairingsTextureURL = a/b }");
        var e = Part(text).Variants!;
        var single = e.Variants[1];
        Assert.Equal("Single", single.DisplayName);
        Assert.Equal(0.01, single.MassDeltaTonnes, 9);
        Assert.Equal(7.0, single.CostDelta, 9);
        var tex = Assert.Single(single.TextureNodes);
        Assert.Equal("Squad/Parts/X/tex", tex.MainTextureUrl);
        Assert.Equal("Squad/Parts/X/n", tex.BumpMapUrl);
        Assert.Equal("KSP/Bumped Specular", tex.ShaderName);
        Assert.Null(tex.MaterialName);
        Assert.Equal("a/b", Assert.Single(single.ExtraInfo!).Value);
        Assert.Equal(7.0, PartVariantsData.CostDelta(e, "SingleBell"), 9);
        Assert.Equal(0.0, PartVariantsData.CostDelta(e, null), 9);
    }

    [Fact]
    public void A_part_with_a_base_display_name_and_no_base_variant_has_an_implicit_base_as_the_default()
    {
        var def = Part(@"
name = tankLike
MODULE
{
  name = ModulePartVariants
  baseDisplayName = Dark
  baseThemeName = Dark
  VARIANT { name = White
    TEXTURE { mainTextureURL = a/white } }
}");
        var e = def.Variants!;
        Assert.True(e.HasBase);
        Assert.Equal(-1, e.DefaultIndex);
        Assert.Equal(-1, e.Resolve(null));
        Assert.Equal(0, e.Resolve("White"));
        Assert.Equal(-1, e.Resolve(PartVariantsEntry.BaseName));
        Assert.True(e.Active(null).IsBase);
        Assert.Empty(e.Active(null).TextureNodes);
        Assert.Equal(new[] { PartVariantsEntry.BaseName, "White" }, e.Options.Select(o => o.Name));
        Assert.Null(e.SavedNameFor(PartVariantsEntry.BaseName));
        Assert.Equal("White", e.SavedNameFor("White"));
        Assert.Single(e.Variants);
    }

    [Fact]
    public void A_named_base_variant_is_the_default_and_there_is_no_implicit_base()
    {
        var def = Part(@"
name = coneLike
MODULE
{
  name = ModulePartVariants
  baseVariant = White
  baseDisplayName = Whatever
  VARIANT { name = Orange }
  VARIANT { name = White }
}");
        var e = def.Variants!;
        Assert.False(e.HasBase);
        Assert.Equal(1, e.DefaultIndex);
        Assert.Null(e.SavedNameFor("White"));
        Assert.Equal("Orange", e.SavedNameFor("Orange"));
        // Merged from Object_query_follows_the_active_variant: the object query on the Poodle part.
        var poodle = Part(Poodle);
        Assert.True(PartVariantsData.IsObjectActive(poodle, null, "Shroud1"));
        Assert.False(PartVariantsData.IsObjectActive(poodle, "SingleBell", "Shroud1"));
        Assert.True(PartVariantsData.IsObjectActive(poodle, "SingleBell", "NotListed"));
    }

    /// <summary>
    /// Falsification, over the install's craft: with each placed part bound to the variant its own file saved (the default when it saved none), every resolvable
    /// <c>attN</c> value agrees with the config node. Before plan 380 nine bottom nodes did not (docs/01 section 7.1). Denominator: resolvable joints.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_craft_attN_all_agree_once_the_saved_variant_is_bound()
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
        var selRx = new Regex(@"(?m)^\s*selectedVariant\s*=\s*(\S+)");
        int scored = 0, agree = 0;
        var misses = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ships, "*.craft", SearchOption.AllDirectories))
        {
            foreach (var block in partRx.Split(File.ReadAllText(file)).Skip(1))
            {
                var nm = nameRx.Match(block);
                if (!nm.Success) continue;
                var raw = nm.Groups[1].Value;
                var partName = raw.Substring(0, Math.Max(0, raw.LastIndexOf('_'))).Replace('.', '_');
                var sel = selRx.Match(block) is { Success: true } s ? s.Groups[1].Value : null;
                foreach (Match m in attRx.Matches(block))
                {
                    if (!byKey.TryGetValue(partName, out var def)) continue;
                    var key = m.Groups[1].Value == "srfAttach" ? "node_attach" : "node_stack_" + m.Groups[1].Value;
                    var node = def.WithVariant(sel).GetAttachmentNodes().Where(n => n.Key == key).Cast<AttachmentNode?>().FirstOrDefault();
                    if (node is null) continue;
                    scored++;
                    var saved = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (Math.Abs(node.Value.PosY - saved) <= 1e-3 + 1e-4 * Math.Abs(saved)) agree++;
                    else misses.Add($"{Path.GetFileName(file)} {def.Name} {key} variant={sel ?? "(default)"} saved={saved} config={node.Value.PosY}");
                }
            }
        }
        _out.WriteLine($"attN agreement with the saved variant bound: {agree} of {scored}");
        foreach (var x in misses) _out.WriteLine("  miss " + x);
        // 964 since 2026-12-11, when the owner took the M2X craft out of the install's Ships (plan 2339 cause 3); over 1,000 before.
        Assert.True(scored >= 960,$"only {scored} joints scored");
        Assert.Empty(misses);
    }
}
