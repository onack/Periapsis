// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 673 (phase 7 of plan 623): the B9 part switch module, reimplemented from its configs and documentation. Fixtures are hand-written in the shape the pack's own
/// configs and a patched tank pack use (a tank type, a tank part whose base mass is cancelled by <c>addedMass</c>, a bay with hatch transforms); no plugin file is read.
/// </summary>
[Collection(SerialCollection.Name)] // sets the ambient localization
public class B9PartSwitch673Tests
{
    private const string Text = """
        B9_TANK_TYPE
        {
            name = LiquidFuel
            tankMass = 0.0001
            tankCost = 0.375
            RESOURCE { name = LiquidFuel
                unitsPerVolume = 1 }
        }
        B9_TANK_TYPE
        {
            name = LFO
            tankMass = 0.000125
            tankCost = 0.25
            RESOURCE
            {
                name = LiquidFuel
                unitsPerVolume = 0.45
            }
            RESOURCE
            {
                name = Oxidizer
                unitsPerVolume = 0.55
            }
        }
        B9_TANK_TYPE
        {
            name = HalfFilled
            tankMass = 0.0002
            tankCost = 1
            percentFilled = 50
            RESOURCE
            {
                name = MonoPropellant
                unitsPerVolume = 2
            }
        }
        PART
        {
            name = podPart
            mass = 0.8
            node_stack_top = 0,1,0, 0,1,0, 1
            node_stack_bottom = 0,-1,0, 0,-1,0, 1
            MODULE { name = ModuleCommand }
        }
        PART
        {
            name = b9Tank
            mass = 0.5
            cost = 100
            node_stack_top = 0,1,0, 0,1,0, 1
            node_stack_bottom = 0,-1,0, 0,-1,0, 1
            RESOURCE
            {
                name = LiquidFuel
                amount = 10
                maxAmount = 10
            }
            RESOURCE
            {
                name = ElectricCharge
                amount = 5
                maxAmount = 5
            }
            MODULE
            {
                name = ModuleB9PartSwitch
                moduleID = fuelSwitch
                switcherDescription = Tank Type
                baseVolume = 800
                SUBTYPE
                {
                    name = LF/O
                    tankType = LFO
                    addedMass = -0.5
                    addedCost = -100
                }
                SUBTYPE
                {
                    name = LiquidFuel
                    tankType = LiquidFuel
                    addedMass = -0.5
                }
                SUBTYPE
                {
                    name = Structural
                    percentFilled = 100
                }
                SUBTYPE
                {
                    name = Mono
                    tankType = HalfFilled
                    addedMass = -0.5
                }
            }
        }
        PART
        {
            name = b9Bay
            mass = 0.2
            node_stack_top = 0,1,0, 0,1,0, 1
            node_stack_bottom = 0,-1,0, 0,-1,0, 1
            MODULE
            {
                name = ModuleB9PartSwitch
                moduleID = Subtype
                SUBTYPE
                {
                    name = Short
                    transform = DHatchShort
                    transform = VHatchShort
                }
                SUBTYPE
                {
                    name = Long
                    transform = DHatchLong
                    transform = VHatchLong
                }
            }
            MODULE
            {
                name = ModuleB9PartSwitch
                moduleID = Lights
                SUBTYPE
                {
                    name = Off
                }
                SUBTYPE
                {
                    name = On
                    defaultSubtypePriority = 2
                    transform = VHatchLong
                    transform = LampGlow
                }
            }
        }
        PART
        {
            name = b9Parent
            mass = 1
            MODULE
            {
                name = ModuleB9PartSwitch
                moduleID = main
                baseVolume = 100
                tankType = LiquidFuel
                SUBTYPE { name = a }
            }
            MODULE
            {
                name = ModuleB9PartSwitch
                moduleID = extra
                parentID = main
                SUBTYPE
                {
                    name = small
                    volumeAddedToParent = 0
                }
                SUBTYPE
                {
                    name = large
                    volumeAddedToParent = 250
                    RESOURCE
                    {
                        name = ElectricCharge
                        unitsPerVolume = 0.1
                    }
                }
            }
        }
        """;

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(Text);

    private static PartDefinition Part(string name) => Catalogue().TryGet(name, out var d) ? d! : throw new InvalidOperationException(name);

    private static Dictionary<string, double> Resources(PartDefinition part) =>
        part.SourceNode.Nodes.Where(n => n.Name == "RESOURCE").ToDictionary(
            n => n.GetValues("name")[0], n => double.Parse(n.GetValues("maxAmount")[0], CultureInfo.InvariantCulture));

    private static IReadOnlyDictionary<string, string> Pick(string moduleId, string subtype) => new Dictionary<string, string> { [moduleId] = subtype };

    [Fact]
    public void The_default_subtype_sets_the_mass_cost_and_resources_of_a_part()
    {
        var tank = Part("b9Tank");

        // 800 volume of LF/O at 0.45/0.55 per volume; the part's own 0.5 t is cancelled by the subtype and the tank adds 800 x 0.000125 = 0.1 t.
        Assert.Equal(0.1, tank.MassTonnes!.Value, 9);
        Assert.Equal(100 - 100 + 800 * 0.25, tank.Cost!.Value, 9);
        var resources = Resources(tank);
        Assert.Equal(360.0, resources["LiquidFuel"], 9);
        Assert.Equal(440.0, resources["Oxidizer"], 9);
        // A resource no subtype manages stays as the part had it; the part's own LiquidFuel (10) was the switcher's to replace.
        Assert.Equal(5.0, resources["ElectricCharge"], 9);
        Assert.Equal(3, resources.Count);
        // Starting full.
        Assert.All(tank.SourceNode.Nodes.Where(n => n.Name == "RESOURCE" && n.GetValues("name")[0] != "ElectricCharge"),
            n => Assert.Equal(n.GetValues("maxAmount")[0], n.GetValues("amount")[0]));
    }

    [Fact]
    public void Another_subtype_changes_mass_and_resources_and_leaves_the_catalogue_definition_alone()
    {
        var tank = Part("b9Tank");

        var lf = tank.WithB9Choices(Pick("fuelSwitch", "LiquidFuel"));

        Assert.NotSame(tank, lf);
        Assert.Equal(800 * 0.0001, lf.MassTonnes!.Value, 9);
        var resources = Resources(lf);
        Assert.Equal(800.0, resources["LiquidFuel"], 9);
        Assert.False(resources.ContainsKey("Oxidizer"));
        Assert.Equal("LiquidFuel", lf.B9State!.Chosen["fuelSwitch"]);
        // The shared definition still describes the default subtype.
        Assert.Equal(0.1, tank.MassTonnes!.Value, 9);
        Assert.Equal(440.0, Resources(tank)["Oxidizer"], 9);
        // Choosing what is bound already, or an unknown name, or nothing, returns the same instance (an unknown name falls back to the default).
        Assert.Same(tank, tank.WithB9Choices(Pick("fuelSwitch", "LF/O")));
        Assert.Same(tank, tank.WithB9Choices(Pick("fuelSwitch", "NoSuchSubtype")));
        Assert.Same(tank, tank.WithB9Choices(null));
    }

    [Fact]
    public void A_structural_subtype_keeps_the_part_mass_and_drops_the_managed_resources()
    {
        var structural = Part("b9Tank").WithB9Choices(Pick("fuelSwitch", "Structural"));

        Assert.Equal(0.5, structural.MassTonnes!.Value, 9);
        Assert.Equal(100.0, structural.Cost!.Value, 9);
        var resources = Resources(structural);
        Assert.Equal(new[] { "ElectricCharge" }, resources.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void Percent_filled_of_the_tank_type_sets_the_starting_amount_below_the_capacity()
    {
        var mono = Part("b9Tank").WithB9Choices(Pick("fuelSwitch", "Mono"));

        var node = mono.SourceNode.Nodes.Single(n => n.Name == "RESOURCE" && n.GetValues("name")[0] == "MonoPropellant");
        Assert.Equal(1600.0, double.Parse(node.GetValues("maxAmount")[0], CultureInfo.InvariantCulture), 9);
        Assert.Equal(800.0, double.Parse(node.GetValues("amount")[0], CultureInfo.InvariantCulture), 9);
        Assert.Equal(800 * 0.0002, mono.MassTonnes!.Value, 9);
    }

    [Fact]
    public void Transforms_of_the_chosen_subtype_show_and_the_other_subtypes_are_hidden()
    {
        var bay = Part("b9Bay");

        // Default: Short (first), and the lights module's highest priority subtype (On, priority 2).
        var state = bay.B9State!;
        Assert.Equal(new[] { "DHatchShort", "LampGlow", "VHatchShort" }, state.ShownTransforms.OrderBy(t => t, StringComparer.Ordinal));
        Assert.Contains("DHatchShort", state.ShownTransforms);
        Assert.Contains("VHatchShort", state.ShownTransforms);
        Assert.Contains("DHatchLong", state.HiddenTransforms);
        // VHatchLong is managed by two modules and only the lights module shows it: it stays hidden until both agree.
        Assert.Contains("VHatchLong", state.HiddenTransforms);
        Assert.DoesNotContain("VHatchLong", state.ShownTransforms);
        Assert.False(PartVariantsData.IsObjectActive(bay, null, "DHatchLong"));
        Assert.True(PartVariantsData.IsObjectActive(bay, null, "DHatchShort"));
        Assert.True(PartVariantsData.IsObjectActive(bay, null, "NotManagedByAnySwitcher"));

        var longBay = bay.WithB9Choices(Pick("Subtype", "Long"));
        Assert.Contains("DHatchLong", longBay.B9State!.ShownTransforms);
        Assert.Contains("VHatchLong", longBay.B9State.ShownTransforms); // both modules now show it
        Assert.Contains("DHatchShort", longBay.B9State.HiddenTransforms);
        Assert.Contains("VHatchShort", longBay.B9State.HiddenTransforms);
        Assert.True(PartVariantsData.IsObjectActive(longBay, null, "DHatchLong"));
        Assert.False(PartVariantsData.IsObjectActive(longBay, null, "DHatchShort"));

        var lightsOff = longBay.WithB9Choices(new Dictionary<string, string> { ["Subtype"] = "Long", ["Lights"] = "Off" });
        Assert.Contains("LampGlow", lightsOff.B9State!.HiddenTransforms);
        Assert.Contains("VHatchLong", lightsOff.B9State.HiddenTransforms);
        // A mass a bay does not change.
        Assert.Equal(0.2, lightsOff.MassTonnes!.Value, 9);
    }

    [Fact]
    public void A_child_module_adds_its_volume_to_the_parent_and_a_subtype_resource_adds_a_resource()
    {
        var part = Part("b9Parent");

        // main: 100 volume of LiquidFuel; the child's default (first, "small") adds nothing.
        Assert.Equal(100.0, Resources(part)["LiquidFuel"], 9);
        Assert.Equal(1 + 100 * 0.0001, part.MassTonnes!.Value, 9);

        var large = part.WithB9Choices(Pick("extra", "large"));
        Assert.Equal(350.0, Resources(large)["LiquidFuel"], 9);
        Assert.Equal(1 + 350 * 0.0001, large.MassTonnes!.Value, 9);
        // The child has no volume of its own (0), so its own resource node holds 0 x 0.1.
        Assert.Equal(0.0, Resources(large)["ElectricCharge"], 9);
    }

    [Fact]
    public void The_module_is_known_and_kept_while_another_plugin_module_stays_inert()
    {
        var parts = Catalogue().Parts.ToList();
        foreach (var p in parts.Where(p => p.Name != "podPart"))
            p.SourceNode.SourceFile = "ModPack/Parts/" + p.Name + ".cfg";
        var other = PartCatalogue.FromText("PART { name = other\nmass = 1\nMODULE { name = ModuleMysteryX } }").Parts.Single();
        other.SourceNode.SourceFile = "ModPack/Parts/other.cfg";
        parts.Add(other);
        var catalogue = new PartCatalogue(parts, null, Catalogue().B9TankTypes);

        Assert.True(catalogue.Modules.IsKnown("ModuleB9PartSwitch"));
        Assert.True(catalogue.Modules.IsKnown("ModuleB9PartInfo"));
        Assert.Equal(new[] { "ModuleMysteryX" }, catalogue.Modules.Unsupported.Select(u => u.Name));
        Assert.Empty(catalogue.TryGet("b9Tank", out var tank) ? tank!.UnsupportedModules : null!);

        var nodes = ConfigParser.Parse("PART\n{\nMODULE\n{\nname = ModuleB9PartSwitch\nmoduleID = fuelSwitch\ncurrentSubtype = Structural\n}\nMODULE\n{\nname = ModuleMysteryX\n}\nMODULE\n{\nname = ModuleCommand\n}\n}").File!.Nodes.Single().Nodes.ToList();
        Assert.Single(catalogue.Modules.UnsupportedNodesOf(nodes)!);
        Assert.Equal(new[] { "ModuleB9PartSwitch", "ModuleMysteryX" }, catalogue.Modules.KeptNodesOf(nodes)!.Select(n => n.GetValues("name")[0]));
    }

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public B9PartSwitch673Tests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    /// <summary>
    /// The corpus (<c>PERIAPSIS_MOD_CORPUS</c>, the modded copy with the pack, FuelTanksPlus and Mk2Expansion): every part with a switcher resolves to its default subtype with a
    /// finite non-negative mass, and every <c>currentSubtype</c> the pack's own craft files saved names a subtype of that part's module (the saved name is the config's <c>name</c>).
    /// Skipped without the corpus.
    /// </summary>
    [ModFact]
    [Trait("Tier", "Install")]
    public void The_corpus_parts_resolve_and_the_saved_subtypes_of_its_crafts_name_real_subtypes()
    {
        var root = ModTier.RootRequired();
        var database = Periapsis.Data.Content.ConfigDatabase.ForInstall(root);
        var catalogue = PartCatalogue.FromDatabase(database).Catalogue;
        var previousAmbient = Periapsis.Data.Localization.LocalizationDictionary.Ambient;
        Periapsis.Data.Localization.LocalizationDictionary.Ambient = Periapsis.Data.Localization.LocalizationDictionary.FromDatabase(database);
        try { RunCorpus(root, catalogue); }
        finally { Periapsis.Data.Localization.LocalizationDictionary.Ambient = previousAmbient; }
    }

    private void RunCorpus(string root, PartCatalogue catalogue)
    {
        var switched = catalogue.Parts.Where(p => p.B9Modules.Count > 0).ToList();
        int withTank = 0, withResources = 0, withHidden = 0, withMultipleModules = 0;
        foreach (var p in switched)
        {
            Assert.NotNull(p.B9State);
            Assert.True(p.MassTonnes is null || (p.MassTonnes >= 0 && double.IsFinite(p.MassTonnes.Value)), p.Name);
            if (p.B9Modules.Any(m => m.Subtypes.Any(s => (s.TankType ?? m.TankType) is not null)))
                withTank++;
            if (Resources(p).Count > 0)
                withResources++;
            if (p.B9HiddenTransforms.Count > 0)
                withHidden++;
            if (p.B9Modules.Count > 1)
                withMultipleModules++;
            // A tank type a subtype names must exist in the data.
            foreach (var m in p.B9Modules)
                foreach (var s in m.Subtypes)
                    if ((s.TankType ?? m.TankType) is { } tn)
                        Assert.True(catalogue.B9TankTypes.ContainsKey(tn), p.Name + " names unknown tank type " + tn);
        }
        _output.WriteLine($"parts with a switcher {switched.Count}; with a tank {withTank}; holding resources by default {withResources}; hiding objects by default {withHidden}; with several switchers {withMultipleModules}; tank types {catalogue.B9TankTypes.Count}");
        Assert.NotEmpty(switched);

        int saved = 0, matched = 0;
        var misses = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "Ships"), "*.craft", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            var doc = CraftDocument.Parse(ConfigParser.ParseFile(file).File!);
            foreach (var part in doc.Parts)
            {
                if (!catalogue.TryGet(part.GetPartName(), out var def) || def!.B9Modules.Count == 0)
                    continue;
                foreach (var (id, name) in B9PartSwitch.SavedChoices(part.ChildNodes))
                {
                    saved++;
                    if (def.B9Modules.Any(m => m.ModuleId == id && m.Subtypes.Any(s => B9PartSwitch.Matches(s, name))))
                        matched++;
                    else
                        misses.Add($"{Path.GetFileName(file)}: {part.GetPartName()} {id}={name}");
                }
            }
        }
        _output.WriteLine($"saved subtypes in the corpus crafts {saved}; naming a subtype of the part's module {matched}" + (misses.Count > 0 ? "; misses: " + string.Join("; ", misses.Take(10)) : ""));
        Assert.Equal(saved, matched);
    }

    private static string Craft(string tankExtra) =>
        "ship = Probe\nversion = 1.0\ntype = VAB\n"
        + "PART\n{\n\tpart = podPart_1\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = b9Tank_2\n\tattN = bottom,b9Tank_2\n}\n"
        + "PART\n{\n\tpart = b9Tank_2\n\tpos = 0,-2,0\n\trot = 0,0,0,1\n\tattN = top,podPart_1\n" + tankExtra + "}\n";

    private const string SavedSwitch =
        "\tMODULE\n\t{\n\t\tname = ModuleB9PartSwitch\n\t\tisEnabled = True\n\t\tmoduleID = fuelSwitch\n\t\tcurrentSubtype = LiquidFuel\n\t\tEVENTS\n\t\t{\n\t\t}\n\t}\n";

    [Fact]
    public void A_saved_current_subtype_decides_the_mass_of_the_launched_part()
    {
        var catalogue = Catalogue();

        var def = CraftAssembly.Build(CraftDocument.Parse(Craft("")), catalogue.ByName);
        var saved = CraftAssembly.Build(CraftDocument.Parse(Craft(SavedSwitch)), catalogue.ByName);

        Assert.Equal(100.0, def.Parts.Single(p => p.PartName == "b9Tank").MassKg!.Value, 6); // the default subtype: 0.1 t
        Assert.Equal(80.0, saved.Parts.Single(p => p.PartName == "b9Tank").MassKg!.Value, 6); // 800 volume x 0.0001 t
    }

    [Fact]
    public void The_switch_module_node_goes_through_the_editor_and_back_to_a_craft_file_unchanged()
    {
        var catalogue = Catalogue();
        var loaded = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(Craft(SavedSwitch)), catalogue));
        var tank = loaded.Draft.Entries.Single(e => e.PartName == "b9Tank");
        Assert.Single(loaded.Draft.KeptModulesOf(tank.EntryId)!);

        var written = EditorAssemblyDraftCraftWriter.Write(loaded.Draft, catalogue, "Probe").ToConfigString();

        static string Switch(string craftText) => ConfigWriter.WriteToString(new ConfigFile(new ConfigElement[]
        {
            CraftDocument.Parse(craftText).Parts.Single(p => p.GetPartName() == "b9Tank").ChildNodes.Single(n => n.Name == "MODULE" && n.GetValues("name")[0] == "ModuleB9PartSwitch"),
        }));
        Assert.Equal(Switch(Craft(SavedSwitch)), Switch(written));
        Assert.Contains("currentSubtype = LiquidFuel", Switch(written));
    }
}
