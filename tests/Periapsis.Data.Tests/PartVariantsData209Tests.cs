// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 209 M2: the <c>ModulePartVariants</c> reader (docs/26). Synthetic parts for the rules, the install for the numbers.</summary>
public class PartVariantsData209Tests
{
    private readonly ITestOutputHelper _out;
    public PartVariantsData209Tests(ITestOutputHelper o) => _out = o;

    private const string RcsText = """
        PART
        {
            name = demoRcs
            mass = 0.04
            MODULE
            {
                name = ModulePartVariants
                baseVariant = Angled
                VARIANT
                {
                    name = Angled
                    mass = 0
                    cost = 0
                }
                VARIANT
                {
                    name = 5Horn
                    mass = 0.01
                    cost = 7
                }
                VARIANT
                {
                    name = 2Horn
                    mass = -0.02
                    cost = -15
                    GAMEOBJECTS
                    {
                        HornA = true
                        HornB = false
                    }
                }
            }
        }
        PART
        {
            name = demoSkipper
            mass = 1
            MODULE
            {
                name = ModulePartVariants
                baseVariant = Full
                VARIANT
                {
                    name = Shroud
                }
                VARIANT
                {
                    name = TrussMount
                }
                VARIANT
                {
                    name = Bare
                }
            }
        }
        PART
        {
            name = demoPlain
            mass = 1
        }
        """;

    private static PartDefinition Def(string name) => PartCatalogue.FromText(RcsText).ByName[name];

    private static CraftPart CraftPartOf(string moduleBody)
    {
        var text = "ship = T\nversion = 1\ntype = VAB\n\nPART\n{\npart = demoRcs_1\npos = 0,0,0\nrot = 0,0,0,1\n"
            + moduleBody + "}\n";
        return CraftDocument.Parse(text).Parts[0];
    }

    [Fact]
    public void Reads_variants_in_order_with_deltas_and_gameobjects()
    {
        var e = PartVariantsData.ReadPart(Def("demoRcs"))!;
        Assert.Equal(new[] { "Angled", "5Horn", "2Horn" }, e.Variants.Select(v => v.Name));
        Assert.Equal(-0.02, e.Variants[2].MassDeltaTonnes, 12);
        Assert.Equal(-15.0, e.Variants[2].CostDelta, 12);
        Assert.Equal(0.0, PartVariantsData.ReadPart(Def("demoSkipper"))!.Variants[0].MassDeltaTonnes, 12);
        var go = e.Variants[2].GameObjects;
        Assert.Equal(new[] { new KeyValuePair<string, bool>("HornA", true), new KeyValuePair<string, bool>("HornB", false) }, go);
        Assert.Null(PartVariantsData.ReadPart(Def("demoPlain")));
        // Merged from Selection_falls_back_to_base_variant_then_the_first_variant.
        Assert.Equal(2, e.Resolve("2Horn"));
        Assert.Equal(0, e.Resolve(null));
        Assert.Equal(0, e.Resolve("NoSuchVariant"));
        // baseVariant naming a missing variant (engineLargeSkipper_v2 style): the first variant is the default.
        var skipper = PartVariantsData.ReadPart(Def("demoSkipper"))!;
        Assert.Equal(0, skipper.DefaultIndex);
        Assert.Equal(1, skipper.Resolve("TrussMount"));
    }

    [Fact]
    public void Selection_falls_back_to_base_variant_then_the_first_variant()
    {
        var rcs = PartVariantsData.ReadPart(Def("demoRcs"))!;
        Assert.Equal(2, rcs.Resolve("2Horn"));
        Assert.Equal(0, rcs.Resolve(null));
        Assert.Equal(0, rcs.Resolve("NoSuchVariant"));
        // baseVariant naming a missing variant (engineLargeSkipper_v2 style): the first variant is the default.
        var skipper = PartVariantsData.ReadPart(Def("demoSkipper"))!;
        Assert.Equal(0, skipper.DefaultIndex);
        Assert.Equal(1, skipper.Resolve("TrussMount"));
    }

    [Fact]
    public void Saved_selection_and_mass_flag_are_read_from_the_craft_block()
    {
        var rcs = PartVariantsData.ReadPart(Def("demoRcs"))!;
        var chosen = CraftPartOf("MODULE\n{\nname = ModulePartVariants\nuseVariantMass = True\nselectedVariant = 2Horn\n}\n");
        Assert.Equal("2Horn", PartVariantsData.SavedSelection(chosen));
        Assert.Equal(-0.02, PartVariantsData.MassDeltaTonnes(rcs, chosen), 12);

        var massOff = CraftPartOf("MODULE\n{\nname = ModulePartVariants\nuseVariantMass = False\nselectedVariant = 2Horn\n}\n");
        Assert.Equal(0.0, PartVariantsData.MassDeltaTonnes(rcs, massOff), 12);

        var noBlock = CraftPartOf("");
        Assert.Null(PartVariantsData.SavedSelection(noBlock));
        Assert.Equal(0.0, PartVariantsData.MassDeltaTonnes(rcs, noBlock), 12);
    }

    private static string? Root => KspCorpus.InstallRoot;

    private static PartCatalogue? InstallParts()
    {
        if (Root is null) return null;
        var dir = Path.Combine(Root, "GameData", "Squad", "Parts");
        return Directory.Exists(dir) ? InstallCache.PartCatalogueFrom(dir).Catalogue : null;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_variant_counts_default_fallbacks_and_the_rcs_block_two_horn_removes_twenty_kilograms()
    {
        var cat = InstallParts();
        Assert.NotNull(cat);
        // Merged from Install_rcs_block_two_horn_removes_twenty_kilograms.
        var rcs = PartVariantsData.ReadPart(cat.ByName["RCSBlock_v2"])!;
        Assert.Equal(5, rcs.Variants.Count);
        Assert.Equal(0.04, cat.ByName["RCSBlock_v2"].MassTonnes!.Value, 12);
        var two = rcs.Variants.Single(v => v.Name == "2Horn");
        Assert.Equal(-0.02, two.MassDeltaTonnes, 12);
        Assert.Equal(-15.0, two.CostDelta, 12);
        var byName = PartVariantsData.BuildByPartName(cat.Parts);
        Assert.Equal(78, byName.Count);
        Assert.Equal(200, byName.Values.Sum(v => v.Variants.Count));
        // baseVariant names no variant: the first variant is the default.
        Assert.Equal(0, byName["engineLargeSkipper_v2"].DefaultIndex);
        Assert.Equal(0, byName["liquidEngine2-2_v2"].DefaultIndex);
        // baseVariant naming a later variant.
        Assert.Equal(byName["RCSTank1-2"].IndexOf("YellowAndWhite"), byName["RCSTank1-2"].DefaultIndex);
        Assert.True(byName["RCSTank1-2"].DefaultIndex > 0);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_numeric_drag_labels_index_the_variant_order()
    {
        var cat = InstallParts();
        Assert.NotNull(cat);
        var cubes = DragCubeSet.ParseFile(Path.Combine(Root!, "PartDatabase.cfg"));
        var labelled = 0;
        foreach (var part in cat.Parts)
        {
            if (PartVariantsData.ReadPart(part) is not { } e) continue;
            var pc = cubes.Parts.FirstOrDefault(c => c.Url.EndsWith("/" + part.Name, StringComparison.Ordinal));
            if (pc is null) continue;
            for (var i = 0; i < e.Variants.Count; i++)
            {
                var label = e.DragLabel(i, pc.ByLabel);
                if (label is null) break;
                Assert.Equal(i.ToString(), label);
                if (i == 0) labelled++;
            }
        }
        Assert.Equal(14, labelled);
        var esa = PartVariantsData.ReadPart(cat.ByName["Rockomax32_BW"])!;
        var esaCubes = cubes.Parts.First(c => c.Url.EndsWith("/Rockomax32_BW", StringComparison.Ordinal));
        _out.WriteLine("Rockomax32_BW variants: " + string.Join(",", esa.Variants.Select(v => v.Name))
            + " ESA label " + esa.DragLabel(esa.IndexOf("ESA"), esaCubes.ByLabel));
        Assert.Equal(esa.IndexOf("ESA").ToString(), esa.DragLabel(esa.IndexOf("ESA"), esaCubes.ByLabel));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Print_stock_craft_with_a_non_default_variant_on_a_numeric_label_part()
    {
        var cat = InstallParts();
        Assert.NotNull(cat);
        var cubes = DragCubeSet.ParseFile(Path.Combine(Root!, "PartDatabase.cfg"));
        var found = 0;
        foreach (var dir in new[] { "VAB", "SPH" })
        {
            var d = Path.Combine(Root!, "Ships", dir);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.GetFiles(d, "*.craft"))
            {
                var doc = CraftDocument.Parse(File.ReadAllText(f));
                foreach (var cp in doc.Parts)
                {
                    if (!cat.ByName.TryGetValue(cp.GetPartName(), out var def)
                        || PartVariantsData.ReadPart(def) is not { } e) continue;
                    var pc = cubes.Parts.FirstOrDefault(c => c.Url.EndsWith("/" + def.Name, StringComparison.Ordinal));
                    if (pc is null || e.DragLabel(0, pc.ByLabel) is null) continue;
                    var i = e.Resolve(PartVariantsData.SavedSelection(cp));
                    if (i == e.DefaultIndex) continue;
                    found++;
                    _out.WriteLine($"{dir}/{Path.GetFileName(f)}: {cp.PartValue} variant {e.Variants[i].Name} -> label {i}");
                }
            }
        }
        _out.WriteLine("found " + found);
        Assert.True(found >= 8, "census: 8 non-default selections on numeric-cube parts");
    }
}
