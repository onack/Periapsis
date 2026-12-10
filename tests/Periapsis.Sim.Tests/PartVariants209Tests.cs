// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 209: parts fly as the variant the craft chose (docs/26). The fixture mirrors three stock parts' config numbers:
/// an RCS block (mass 0.04 t, 2Horn = -0.02 t), a tank with numeric cubes (variants BlackAndWhite, Orange, ESA) and an engine
/// whose <c>baseVariant</c> names nothing (Shroud, TrussMount, Bare) and that also carries Fairing/Clean cubes.
/// </summary>
public class PartVariants209Tests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    private const string PartsText = """
        PART
        {
            name = demoRcs
            title = Rcs
            category = Control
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
                }
            }
        }
        PART
        {
            name = demoTank
            title = Tank
            category = FuelTank
            mass = 0.5
            node_stack_top = 0, 1, 0, 0, 1, 0, 2
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 2
            MODULE
            {
                name = ModulePartVariants
                baseVariant = BlackAndWhite
                VARIANT { name = BlackAndWhite }
                VARIANT { name = Orange }
                VARIANT { name = ESA }
            }
        }
        PART
        {
            name = demoSkipper
            title = Engine
            category = Propulsion
            mass = 3
            node_stack_top = 0, 1, 0, 0, 1, 0, 2
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 2
            MODULE
            {
                name = ModulePartVariants
                baseVariant = Full
                VARIANT { name = Shroud }
                VARIANT { name = TrussMount }
                VARIANT { name = Bare }
            }
        }
        PART
        {
            name = demoPlain
            title = Plain
            category = Structural
            mass = 1
            node_stack_top = 0, 1, 0, 0, 1, 0, 2
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 2
        }
        """;

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(PartsText);

    private static DragCube Cube(string label)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(1.0, 0.5, 0.5);
        return new DragCube(label, faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    private static IReadOnlyDictionary<string, PartDragCubes> Cubes() => new Dictionary<string, PartDragCubes>(StringComparer.Ordinal)
    {
        ["demoTank"] = new("url/demoTank", new[] { Cube("0"), Cube("1"), Cube("2") }),
        ["demoSkipper"] = new("url/demoSkipper", new[] { Cube("0"), Cube("1"), Cube("2"), Cube("Fairing"), Cube("Clean") }),
        ["demoPlain"] = new("url/demoPlain", new[] { Cube("Default") }),
    };

    private static CraftAssemblyPart Part(string id, string name, double y, params CraftAttachLink[] links) =>
        new(id, name, new Pose(new Vec3(0, y, 0), Quat.Identity), 1.0, AttachLinks: links.Length == 0 ? null : links);

    private static string Labels(string partName, string? variant, bool underFairingNode = false)
    {
        var cat = Catalogue().ByName;
        var parts = new List<CraftAssemblyPart> { Part("a", partName, 0) };
        if (underFairingNode)
        {
            // A plain part stacked on the bottom node, the fairing node of the engine.
            parts[0] = Part("a", partName, 0, new CraftAttachLink("node_stack_bottom", "b", false));
            parts.Add(Part("b", "demoPlain", -2, new CraftAttachLink("node_stack_top", "a", false)));
        }
        IReadOnlyDictionary<string, string>? selected = variant is null
            ? null
            : new Dictionary<string, string>(StringComparer.Ordinal) { ["a"] = variant };
        return DragOcclusion.Compute(parts, cat, Cubes(), "Default", null, selected).CubeLabels["a"];
    }

    // ── Drag ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_numeric_cube_part_flies_the_cube_indexed_by_its_variant_and_nothing_saved_or_unknown_flies_the_first()
    {
        Assert.Equal("2", Labels("demoTank", "ESA"));
        Assert.Equal("1", Labels("demoTank", "Orange"));
        Assert.Equal("0", Labels("demoTank", "BlackAndWhite"));
        Assert.Equal("0", Labels("demoTank", null));
        Assert.Equal("0", Labels("demoTank", "NoSuchVariant"));
    }

    [Fact]
    public void A_base_variant_that_names_nothing_falls_back_to_the_first_variant_and_the_fairing_rule_still_wins()
    {
        // engineLargeSkipper_v2 style: baseVariant = Full against Shroud/TrussMount/Bare.
        Assert.Equal("0", Labels("demoSkipper", null));
        Assert.Equal("1", Labels("demoSkipper", "TrussMount"));
        Assert.Equal("2", Labels("demoSkipper", "Bare"));
        Assert.Equal("Fairing", Labels("demoSkipper", "TrussMount", underFairingNode: true));
    }

    [Fact]
    public void A_default_only_cube_part_is_unchanged()
    {
        var cat = Catalogue().ByName;
        var occlusion = DragOcclusion.Compute(new[] { Part("a", "demoPlain", 0) }, cat, Cubes(), "Default");
        Assert.Equal("Default", occlusion.CubeLabels["a"]);
    }

    // ── Mass ──────────────────────────────────────────────────────────────────────

    private static CraftDocument CraftWith(string module, string part = "demoRcs")
    {
        var text = "ship = T\nversion = periapsis-test\ntype = VAB\n\nPART\n{\npart = " + part
            + "_1\npos = 0,0,0\nrot = 0,0,0,1\n" + module + "}\n";
        return CraftDocument.Parse(text);
    }

    private static string Block(string variant, string useMass = "True") =>
        "MODULE\n{\nname = ModulePartVariants\nuseVariantMass = " + useMass + "\n"
        + (variant.Length > 0 ? "selectedVariant = " + variant + "\n" : "") + "}\n";

    [Fact]
    public void The_two_horn_variant_removes_twenty_kilograms_in_the_assembly_and_the_dry_estimate_and_use_variant_mass_false_keeps_the_base()
    {
        var cat = Catalogue().ByName;
        // Part mass 0.04 t config, delta -0.02 t: 40 kg becomes 20 kg. 5Horn adds 10 kg. Default and no block stay 40 kg.
        Assert.Equal(20.0, CraftAssembly.Build(CraftWith(Block("2Horn")), cat).Parts[0].MassKg!.Value, 9);
        Assert.Equal(50.0, CraftAssembly.Build(CraftWith(Block("5Horn")), cat).Parts[0].MassKg!.Value, 9);
        Assert.Equal(40.0, CraftAssembly.Build(CraftWith(Block("Angled")), cat).Parts[0].MassKg!.Value, 9);
        Assert.Equal(40.0, CraftAssembly.Build(CraftWith(""), cat).Parts[0].MassKg!.Value, 9);
        Assert.Equal(0.02, CraftMassEstimate.EstimateDryMass(CraftWith(Block("2Horn")), cat).TotalMassTonnes, 12);
        Assert.Equal(40.0, CraftAssembly.Build(CraftWith(Block("2Horn", useMass: "False")), cat).Parts[0].MassKg!.Value, 9);
    }

    // ── Selection, save and partition ─────────────────────────────────────────────

    [Fact]
    public void Selection_resolves_per_part_with_the_fallbacks()
    {
        var cat = Catalogue().ByName;
        var text = "ship = T\nversion = periapsis-test\ntype = VAB\n"
            + "\nPART\n{\npart = demoTank_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demoSkipper_2\n" + Block("ESA") + "}\n"
            + "\nPART\n{\npart = demoSkipper_2\npos = 0,-2,0\nrot = 0,0,0,1\nlink = demoTank_1\n}\n"
            + "\nPART\n{\npart = demoPlain_3\npos = 0,-4,0\nrot = 0,0,0,1\n}\n";
        var selected = CraftDeployStates.ReadSelectedVariants(CraftDocument.Parse(text), cat);
        Assert.Equal("ESA", selected["demoTank_1"]);
        Assert.Equal("Shroud", selected["demoSkipper_2"]); // no block, baseVariant names nothing: the first
        Assert.False(selected.ContainsKey("demoPlain_3"));
    }

    private static DemoFreePlaySession Session(string craftText)
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-209-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "variants209.craft");
        File.WriteAllText(craftPath, craftText);
        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: Catalogue(),
            externalResourceDensities: new Dictionary<string, double>(StringComparer.Ordinal),
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    private static string TwoPartCraft() =>
        "ship = T\nversion = periapsis-test\ntype = VAB\n"
        + "\nPART\n{\npart = demoTank_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demoRcs_2\n" + Block("ESA") + "}\n"
        + "\nPART\n{\npart = demoRcs_2\npos = 0,-2,0\nrot = 0,0,0,1\nlink = demoTank_1\n" + Block("2Horn") + "}\n";

    [Fact]
    public void The_readout_reports_each_variant_part_with_its_config_mass_and_the_chosen_variants_survive_a_flight_save()
    {
        var s = Session(TwoPartCraft());
        var rcs = Assert.Single(s.PartVariantReadouts(P), r => r.PartName == "demoRcs");
        Assert.Equal("2Horn", rcs.Variant);
        Assert.Equal(2, rcs.VariantIndex);
        Assert.Equal(20.0, rcs.ConfigDryMassKg!.Value, 9);
        Assert.Equal(2, s.PartVariantReadouts(P).Count);
        Assert.Equal("ESA", s.SelectedVariantOf(P, "demoTank_1"));

        var v = s.World.Vessels[P].SelectedVariants!;
        Assert.Equal("ESA", v["demoTank_1"]);
        Assert.Equal("2Horn", v["demoRcs_2"]);

        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[P].SelectedVariants!;
        Assert.Equal("ESA", loaded["demoTank_1"]);
        Assert.Equal("2Horn", loaded["demoRcs_2"]);

        s.World.SetSelectedVariants(P, null);
        Assert.Null(SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[P].SelectedVariants);
    }

    [Fact]
    public void The_craft_writer_writes_the_choice_and_the_loader_reads_it_back()
    {
        var cat = Catalogue();
        var draft = new EditorAssemblyDraft();
        var id = draft.PlaceRoot("demoRcs", massTonnes: 0.04);
        draft.SetLaunchSettings(id, new PartLaunchSettings().WithSelectedVariant("2Horn"));

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, cat, "Variants");
        var module = Assert.Single(doc.Parts[0].ChildNodes, n => n.GetValues("name").FirstOrDefault() == "ModulePartVariants");
        Assert.Equal("2Horn", module.GetValues("selectedVariant")[0]);
        Assert.Equal("2Horn", PartVariantsData.SavedSelection(doc.Parts[0]));

        // The default writes nothing, and a part with no variants never gets the block.
        var offDraft = new EditorAssemblyDraft();
        offDraft.PlaceRoot("demoRcs", massTonnes: 0.04);
        Assert.DoesNotContain(EditorAssemblyDraftCraftWriter.Write(offDraft, cat, "V").Parts[0].ChildNodes,
            n => n.GetValues("name").FirstOrDefault() == "ModulePartVariants");
        var plain = new EditorAssemblyDraft();
        var plainId = plain.PlaceRoot("demoPlain", massTonnes: 1);
        plain.SetLaunchSettings(plainId, new PartLaunchSettings().WithSelectedVariant("Anything"));
        Assert.DoesNotContain(EditorAssemblyDraftCraftWriter.Write(plain, cat, "V").Parts[0].ChildNodes,
            n => n.GetValues("name").FirstOrDefault() == "ModulePartVariants");
    }
}
