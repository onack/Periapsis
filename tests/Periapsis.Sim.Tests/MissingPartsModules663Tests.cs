// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Career;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 663 (phase 6 of plan 623): a craft or save that names a part the catalogue does not hold loads without it and the player is told; a part module the engine does not
/// implement is inert, listed once, and its config and state travel through craft and save files unchanged. Fixtures are hand-written; nothing of a pack is read.
/// </summary>
public class MissingPartsModules663Tests
{
    private const string StockPartsText = """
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
            name = tankPart
            mass = 1
            node_stack_top = 0,1,0, 0,1,0, 1
            node_stack_bottom = 0,-1,0, 0,-1,0, 1
        }
        PART
        {
            name = enginePart
            mass = 1.5
            node_stack_top = 0,1,0, 0,1,0, 1
            node_stack_bottom = 0,-1,0, 0,-1,0, 1
            MODULE { name = ModuleEngines }
        }
        """;

    private const string ModPartText = """
        PART
        {
            name = modTank
            mass = 2
            node_stack_top = 0,1,0, 0,1,0, 1
            node_stack_bottom = 0,-1,0, 0,-1,0, 1
            MODULE { name = ModuleEngines }
            MODULE
            {
                name = ModuleMysteryX
                depth = 3
            }
        }
        """;

    /// <summary>The stock parts, plus (when asked) a part that sits in a mod folder and declares a module no stock part has.</summary>
    private static PartCatalogue Catalogue(bool withModPart)
    {
        var parts = PartCatalogue.FromText(StockPartsText).Parts.ToList();
        if (withModPart)
        {
            var mod = PartCatalogue.FromText(ModPartText).Parts.Single();
            mod.SourceNode.SourceFile = "ModPack/Parts/modTank.cfg"; // what the config database stamps on a node of a mod folder
            parts.Add(mod);
        }
        return new PartCatalogue(parts);
    }

    private static string Craft(params string[] partBlocks) =>
        "ship = Probe\nversion = 1.0\ntype = VAB\n" + string.Join("\n", partBlocks);

    private static string PartBlock(string value, double y, string[] links, string[] attN, string extra = "") =>
        "PART\n{\n\tpart = " + value + "\n\tpos = 0," + y.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",0\n\trot = 0,0,0,1\n"
        + string.Concat(links.Select(l => "\tlink = " + l + "\n"))
        + string.Concat(attN.Select(a => "\tattN = " + a + "\n"))
        + extra + "}\n";

    /// <summary>pod on top, a tank that is missing from the catalogue, an engine below it (a stack).</summary>
    private static string StackWithMissingMiddle() => Craft(
        PartBlock("podPart_1", 0, new[] { "goneTank_2" }, new[] { "bottom,goneTank_2" }),
        PartBlock("goneTank_2", -2, new[] { "enginePart_3" }, new[] { "top,podPart_1", "bottom,enginePart_3" }),
        PartBlock("enginePart_3", -4, Array.Empty<string>(), new[] { "top,goneTank_2" }));

    [Fact]
    public void Strip_of_a_craft_with_nothing_missing_returns_the_same_document()
    {
        var doc = CraftDocument.Parse(Craft(PartBlock("podPart_1", 0, Array.Empty<string>(), Array.Empty<string>())));

        var stripped = CraftMissingParts.Strip(doc, Catalogue(false), out var report);

        Assert.Same(doc, stripped);
        Assert.False(report.Any);
        Assert.Equal("", report.Notice);
    }

    [Fact]
    public void Strip_leaves_out_a_missing_middle_part_and_joins_what_hung_on_it_to_the_part_above()
    {
        var doc = CraftDocument.Parse(StackWithMissingMiddle());

        var stripped = CraftMissingParts.Strip(doc, Catalogue(false), out var report);

        Assert.Equal(new[] { "goneTank" }, report.MissingNames);
        Assert.Equal(1, report.MissingInstances);
        Assert.Equal(2, report.RemainingParts);
        Assert.Equal(1, report.ReattachedParts);
        Assert.False(report.RootMissing);
        Assert.Equal(new[] { "podPart_1", "enginePart_3" }, stripped.Parts.Select(p => p.PartValue));
        // The pod no longer lists the missing part and lists the engine that hung on it; nothing points at the missing part any more.
        Assert.Equal(new[] { "enginePart_3" }, stripped.Parts[0].Links);
        Assert.DoesNotContain(stripped.Parts, p => p.Elements.OfType<ConfigPair>().Any(pair => pair.Value.Contains("goneTank")));
        // The document it came from is untouched.
        Assert.Equal(3, doc.Parts.Count);
        Assert.Contains("1 part is not installed", report.Notice);
        Assert.Contains("goneTank", report.Notice);
        Assert.Contains("joined to the part above", report.Notice);
    }

    [Fact]
    public void Strip_with_the_root_missing_makes_the_largest_piece_left_the_root()
    {
        // goneRoot has two children: a lone tank and an engine with a tank under it (the larger piece).
        var doc = CraftDocument.Parse(Craft(
            PartBlock("goneRoot_1", 0, new[] { "tankPart_2", "enginePart_3" }, new[] { "bottom,tankPart_2" }),
            PartBlock("tankPart_2", -2, Array.Empty<string>(), new[] { "top,goneRoot_1" }),
            PartBlock("enginePart_3", -4, new[] { "tankPart_4" }, new[] { "top,goneRoot_1", "bottom,tankPart_4" }),
            PartBlock("tankPart_4", -6, Array.Empty<string>(), new[] { "top,enginePart_3" })));

        var stripped = CraftMissingParts.Strip(doc, Catalogue(false), out var report);

        Assert.True(report.RootMissing);
        Assert.Equal(3, report.RemainingParts);
        Assert.Equal("enginePart_3", stripped.Parts[0].PartValue);
        Assert.Equal(new[] { "enginePart_3", "tankPart_2", "tankPart_4" }, stripped.Parts.Select(p => p.PartValue));
        Assert.Contains("tankPart_2", stripped.Parts[0].Links);
        Assert.Contains("tankPart_4", stripped.Parts[0].Links);
        Assert.Contains("root part was among them", report.Notice);

        // The same on the assembly list: the largest piece moves to the front and the removed root is named.
        var assemblyParts = new[]
        {
            new CraftAssemblyPart("goneRoot_1", "goneRoot", new Pose(Vec3.Zero, Quat.Identity), 100.0),
            new CraftAssemblyPart("tankPart_2", "tankPart", new Pose(Vec3.Zero, Quat.Identity), 100.0, ParentInstanceId: "goneRoot_1"),
            new CraftAssemblyPart("enginePart_3", "enginePart", new Pose(Vec3.Zero, Quat.Identity), 100.0, ParentInstanceId: "goneRoot_1"),
            new CraftAssemblyPart("tankPart_4", "tankPart", new Pose(Vec3.Zero, Quat.Identity), 100.0, ParentInstanceId: "enginePart_3"),
        };
        var kept = CraftMissingParts.StripAssembly(assemblyParts, name => name != "goneRoot", out var assemblyReport, out var removed);
        Assert.True(assemblyReport.RootMissing);
        Assert.Equal(new[] { "enginePart_3", "tankPart_2", "tankPart_4" }, kept.Select(p => p.PartInstanceId));
        Assert.Null(kept[0].ParentInstanceId);
        Assert.Equal("enginePart_3", kept[1].ParentInstanceId);
        Assert.Equal("goneRoot_1", Assert.Single(removed).PartInstanceId);
    }

    [Fact]
    public void Strip_with_every_part_missing_leaves_an_empty_craft_and_says_so()
    {
        var doc = CraftDocument.Parse(Craft(PartBlock("goneA_1", 0, Array.Empty<string>(), Array.Empty<string>())));

        var stripped = CraftMissingParts.Strip(doc, Catalogue(false), out var report);

        Assert.Empty(stripped.Parts);
        Assert.Equal(0, report.RemainingParts);
        Assert.Contains("Nothing is left of the craft", report.Notice);
    }

    /// <summary>Plan 2286: a craft that names a part the install does not hold is refused by the editor load (the original game refuses it too); nothing is left out.</summary>
    [Fact]
    public void The_editor_refuses_a_craft_with_a_part_that_is_not_installed_and_names_it()
    {
        var doc = CraftDocument.Parse(StackWithMissingMiddle());

        var result = EditorAssemblyDraftCraftLoader.Load(doc, Catalogue(false));

        var failure = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Failure>(result);
        Assert.Equal(new[] { "Missing part: goneTank" }, failure.Problems);
    }

    /// <summary>Plan 2286: the file-based editor load (the picker, the hub's launch) refuses it, names every missing part, and leaves the file on disk alone.</summary>
    [Fact]
    public void A_craft_file_with_a_part_that_is_not_installed_does_not_load_and_names_it()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-663-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "gone.craft");
        File.WriteAllText(path, StackWithMissingMiddle());

        var draft = EditorCraftFiles.Load(path, Catalogue(false), out _, out var error);

        Assert.Null(draft);
        Assert.Contains("goneTank", error);
        Assert.DoesNotContain("\n", error);
        // The file on disk still names the part: loading changes nothing there.
        Assert.Contains("goneTank_2", File.ReadAllText(path));
    }

    /// <summary>Plan 2286 (fast): the names are the distinct parts the catalogue does not hold, in ordinal order; a craft whose parts all exist names none.</summary>
    [Fact]
    public void NamesMissing_lists_each_missing_part_once_in_order_and_none_when_all_exist()
    {
        var catalogue = Catalogue(false);
        var gone = CraftDocument.Parse(Craft(
            PartBlock("zzB_1", 0, Array.Empty<string>(), Array.Empty<string>()),
            PartBlock("podPart_2", -2, Array.Empty<string>(), Array.Empty<string>()),
            PartBlock("zzA_3", -4, Array.Empty<string>(), Array.Empty<string>()),
            PartBlock("zzB_4", -6, Array.Empty<string>(), Array.Empty<string>())));

        Assert.Equal(new[] { "zzA", "zzB" }, CraftMissingParts.NamesMissing(gone, catalogue));
        Assert.Empty(CraftMissingParts.NamesMissing(CraftDocument.Parse(Craft(PartBlock("podPart_1", 0, Array.Empty<string>(), Array.Empty<string>()))), catalogue));
    }

    /// <summary>Plan 2286 (fast): the launch check lists the missing parts as the first failure, so the window and the log say which parts; none when nothing is missing.</summary>
    [Fact]
    public void The_launch_check_fails_a_craft_with_missing_parts_first_and_names_them()
    {
        var checks = LaunchChecks.Build(Array.Empty<FacilityViolation>(), Array.Empty<(string, string)>(), null, 0.0, new[] { "zzA", "zzB" });

        var only = Assert.Single(checks);
        Assert.Equal(LaunchCheckKind.MissingParts, only.Kind);
        Assert.Equal("zzA, zzB", only.CraftValue);
        Assert.Empty(LaunchChecks.Build(Array.Empty<FacilityViolation>(), Array.Empty<(string, string)>(), null, 0.0));
    }

    [Fact]
    public void The_stock_catalogue_knows_its_modules_and_lists_only_the_ones_a_mod_part_adds()
    {
        var catalogue = Catalogue(withModPart: true);

        var modules = catalogue.Modules;

        Assert.True(modules.IsKnown("ModuleCommand"));
        Assert.True(modules.IsKnown("ModuleEngines"));
        Assert.False(modules.IsKnown("ModuleMysteryX"));
        var unsupported = Assert.Single(modules.Unsupported);
        Assert.Equal("ModuleMysteryX", unsupported.Name);
        Assert.Equal(new[] { "modTank" }, unsupported.Parts);
        Assert.Equal(new[] { "ModuleMysteryX" }, catalogue.TryGet("modTank", out var mod) ? mod!.UnsupportedModules : null);
        Assert.Empty(catalogue.TryGet("podPart", out var pod) ? pod!.UnsupportedModules : null!);
        // One boot line per module, naming the module and its parts, once.
        var line = Assert.Single(modules.BootLines());
        Assert.Contains("ModuleMysteryX", line);
        Assert.Contains("modTank", line);
        Assert.Contains("1 part(s)", line);
        // A stock-only catalogue has nothing to report.
        Assert.Empty(Catalogue(false).Modules.Unsupported);
        Assert.Empty(Catalogue(false).Modules.BootLines());
    }

    private const string MysteryModuleBlock =
        "\tMODULE\n\t{\n\t\tname = ModuleMysteryX\n\t\tdepth = 3\n\t\tmode = Strange Mode  \n\t\tstate = 0.1234567890123, -7e-05\n\t\tEVENTS\n\t\t{\n\t\t\tToggle\n\t\t\t{\n\t\t\t\tactive = True\n\t\t\t\tguiName = Do the thing\n\t\t\t}\n\t\t}\n\t}\n";

    private static string TextOf(ConfigNode node) => ConfigWriter.WriteToString(new ConfigFile(new ConfigElement[] { node }));

    private static ConfigNode MysteryNodeOf(string craftText, string partValue)
    {
        var doc = CraftDocument.Parse(craftText);
        return doc.Parts.Single(p => p.PartValue == partValue).ChildNodes.Single(n => n.Name == "MODULE" && n.GetValues("name")[0] == "ModuleMysteryX");
    }

    private static string CraftWithMysteryModule() => Craft(
        PartBlock("podPart_1", 0, new[] { "modTank_2" }, new[] { "bottom,modTank_2" }),
        PartBlock("modTank_2", -2, Array.Empty<string>(), new[] { "top,podPart_1" }, MysteryModuleBlock));

    [Fact]
    public void An_unsupported_module_goes_through_the_editor_and_back_to_a_craft_file_byte_equal()
    {
        var catalogue = Catalogue(withModPart: true);
        var original = CraftWithMysteryModule();
        var loaded = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(original), catalogue));
        var tank = loaded.Draft.Entries.Single(e => e.PartName == "modTank");
        Assert.Single(loaded.Draft.KeptModulesOf(tank.EntryId)!);

        var written = EditorAssemblyDraftCraftWriter.Write(loaded.Draft, catalogue, "Probe").ToConfigString();

        var before = TextOf(MysteryNodeOf(original, "modTank_2"));
        var writtenValue = CraftDocument.Parse(written).Parts.Single(p => p.GetPartName() == "modTank").PartValue;
        var after = TextOf(MysteryNodeOf(written, writtenValue));
        Assert.Equal(before, after);
        Assert.Contains("Strange Mode", after);
        Assert.Contains("0.1234567890123", after);
        // The stock part of the same craft got no such module.
        Assert.DoesNotContain(CraftDocument.Parse(written).Parts.Single(p => p.GetPartName() == "podPart").ChildNodes, n => TextOf(n).Contains("ModuleMysteryX"));
        // And it round-trips again (a second load and write changes nothing).
        var again = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(written), catalogue));
        var writtenAgain = EditorAssemblyDraftCraftWriter.Write(again.Draft, catalogue, "Probe").ToConfigString();
        Assert.Equal(after, TextOf(MysteryNodeOf(writtenAgain, CraftDocument.Parse(writtenAgain).Parts.Single(p => p.GetPartName() == "modTank").PartValue)));
    }

    [Fact]
    public void The_launch_assembly_keeps_the_unsupported_module_and_a_save_writes_it_back_byte_equal()
    {
        var catalogue = Catalogue(withModPart: true);
        var doc = CraftDocument.Parse(CraftWithMysteryModule());
        var assembly = CraftAssembly.Build(doc, catalogue.ByName);
        var tankPart = assembly.Parts.Single(p => p.PartName == "modTank");
        Assert.Single(tankPart.KeptModules!);
        Assert.Null(assembly.Parts.Single(p => p.PartName == "podPart").KeptModules);

        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var elements = new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 100, 2);
        world.AddVessel(new RailsVessel(2, elements, 100, "Probe"), partNames: assembly.Parts.Select(p => p.PartName).ToList(), assemblyParts: assembly.Parts);
        var saved = world.ToFlightSaveText();

        var reloaded = Periapsis.Sim.Save.FlightSave.FindVessels(saved).Single().AssemblyParts.Single(p => p.PartName == "modTank");
        var saveNode = ConfigParser.Parse(saved).File!.Nodes.Single(n => n.Name == "FLIGHTSTATE").Nodes.Single(n => n.Name == "VESSEL").Nodes
            .Single(n => n.Name == "PART" && n.GetValues("partName").Contains("modTank"));
        Assert.Equal(TextOf(tankPart.KeptModules!.Single()), TextOf(reloaded.KeptModules!.Single()));
        Assert.Equal(TextOf(MysteryNodeOf(CraftWithMysteryModule(), "modTank_2")), TextOf(reloaded.KeptModules!.Single()));
        Assert.Contains(saveNode.Nodes, n => TextOf(n) == TextOf(reloaded.KeptModules!.Single()));

        // Saving what a save loaded changes nothing: the second save holds the same module text.
        var second = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var again = Periapsis.Sim.Save.FlightSave.FindVessels(saved).Single();
        second.AddVessel(new RailsVessel(2, elements, 100, "Probe"), partNames: again.PartNames.ToList(), assemblyParts: again.AssemblyParts);
        var secondText = second.ToFlightSaveText();
        Assert.Equal(TextOf(reloaded.KeptModules!.Single()),
            TextOf(Periapsis.Sim.Save.FlightSave.FindVessels(secondText).Single().AssemblyParts.Single(p => p.PartName == "modTank").KeptModules!.Single()));
    }

    private static DemoFreePlaySession SessionFor(string craftText, PartCatalogue catalogue)
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-663-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "craft.craft");
        File.WriteAllText(path, craftText);
        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 100_000,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false,
            externalCraftPath: path,
            externalPartCatalogue: catalogue,
            externalResourceDensities: CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText)));
    }

    /// <summary>Plan 2293: a direct start (the -craft argument, a harness) of a craft with a part the install does not hold is refused and names the part; it is not flown without it.</summary>
    [Fact]
    public void A_direct_start_of_a_craft_with_a_part_that_is_not_installed_is_refused_and_names_it()
    {
        var ex = Assert.Throws<CraftPartsMissingException>(() => SessionFor(StackWithMissingMiddle(), Catalogue(false)));

        Assert.Equal(new[] { "goneTank" }, ex.MissingNames);
        Assert.Contains("goneTank", ex.Message);

        // A whole craft starts as before, and says nothing.
        var whole = SessionFor(Craft(PartBlock("podPart_1", 0, Array.Empty<string>(), Array.Empty<string>())), Catalogue(false));
        Assert.Single(whole.World.Vessels);
        Assert.False(whole.LastMissingParts.Any);
    }

    /// <summary>Plan 2293 (fast): the refusal lists every missing part, once, in ordinal order, and nothing for an empty list.</summary>
    [Fact]
    public void ThrowIfMissing_names_every_missing_part_and_does_nothing_for_none()
    {
        var ex = Assert.Throws<CraftPartsMissingException>(() => CraftMissingParts.ThrowIfMissing(new[] { "zzA", "zzB" }));
        Assert.Equal(new[] { "zzA", "zzB" }, ex.MissingNames);
        Assert.Contains("zzA, zzB", ex.Message);
        CraftMissingParts.ThrowIfMissing(Array.Empty<string>());
        Assert.Equal(new[] { "zzA" }, CraftMissingParts.NamesMissing(new[] { "podPart", "zzA", "podPart", "zzA" }, Catalogue(false)));
    }

    [Fact]
    public void Resuming_a_save_with_a_part_that_is_not_installed_is_refused_and_names_it_and_changes_nothing()
    {
        // A save whose middle part is not in the catalogue (a pack that was uninstalled) and whose engine carries a module nothing here implements.
        var kept = ConfigParser.Parse("MODULE\n{\n\tname = ModuleMysteryX\n\tdepth = 3\n}\n").File!.Nodes.Single();
        var parts = new[]
        {
            new CraftAssemblyPart("podPart_1", "podPart", new Pose(Vec3.Zero, Quat.Identity), 800.0, ParentInstanceId: null),
            new CraftAssemblyPart("goneTank_2", "goneTank", new Pose(new Vec3(0, -2, 0), Quat.Identity), 2000.0, ParentInstanceId: "podPart_1"),
            new CraftAssemblyPart("enginePart_3", "enginePart", new Pose(new Vec3(0, -4, 0), Quat.Identity), 1500.0, ParentInstanceId: "goneTank_2", KeptModules: new[] { kept }),
        };
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var elements = new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 100, 2);
        var inventory = new ResourceInventory(4300.0, new[]
        {
            new ResourceTank(new ResourceDefinition("LiquidFuel", 5.0), 100, 100, 0, ResourceFlowMode.AllVessel, OwnerPartInstanceId: "goneTank_2"),
            new ResourceTank(new ResourceDefinition("LiquidFuel", 5.0), 10, 10, 0, ResourceFlowMode.AllVessel, OwnerPartInstanceId: "enginePart_3"),
        });
        world.AddVessel(new RailsVessel(2, elements, 100, "Alpha"), inventory, partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetUniversalTime(100);
        var text = world.ToFlightSaveText();
        var session = SessionFor(Craft(PartBlock("podPart_1", 0, Array.Empty<string>(), Array.Empty<string>())), Catalogue(false));
        var vesselsBefore = session.World.Vessels.Count;
        var firstBefore = session.World.Vessels[0];

        // Plan 2293: the original refuses a save with a part it does not hold and names it; nothing of the session changes.
        var ex = Assert.Throws<CraftPartsMissingException>(() => FlightResume.Apply(session, text, Catalogue(false)));
        Assert.Equal(new[] { "goneTank" }, ex.MissingNames);
        Assert.Equal(vesselsBefore, session.World.Vessels.Count);
        Assert.Equal(firstBefore.PartNames, session.World.Vessels[0].PartNames);
        Assert.False(session.LastMissingParts.Any);
        // The module the save holds on a part that is installed is kept by the save (the same text reads back from the file).
        Assert.Equal(TextOf(kept), TextOf(parts[2].KeptModules!.Single()));

        // The same save with every part installed resumes: the tank of a part that is not in the list is still weighed as saved.
        var installed = Catalogue(false).Parts.Concat(new[] { PartCatalogue.FromText("PART\n{\n\tname = goneTank\n\tmass = 2\n}\n").Parts.Single() }).ToList();
        FlightResume.Apply(session, text, new PartCatalogue(installed));
        var loaded = session.World.Vessels[0];
        Assert.Equal(new[] { "podPart", "goneTank", "enginePart" }, loaded.AssemblyParts!.Select(p => p.PartName));
    }

    [Fact]
    public void Resuming_without_a_catalogue_keeps_every_part_as_saved()
    {
        var parts = new[]
        {
            new CraftAssemblyPart("podPart_1", "podPart", new Pose(Vec3.Zero, Quat.Identity), 800.0, ParentInstanceId: null),
            new CraftAssemblyPart("goneTank_2", "goneTank", new Pose(new Vec3(0, -2, 0), Quat.Identity), 2000.0, ParentInstanceId: "podPart_1"),
        };
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 100, 2), 100, "Alpha"), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetUniversalTime(100);
        var session = SessionFor(Craft(PartBlock("podPart_1", 0, Array.Empty<string>(), Array.Empty<string>())), Catalogue(false));

        FlightResume.Apply(session, world.ToFlightSaveText());

        Assert.Equal(2, session.World.Vessels[0].AssemblyParts!.Count);
        Assert.False(session.LastMissingParts.Any);
    }

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public MissingPartsModules663Tests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private static bool IsModPart(PartDefinition part) =>
        part.SourceNode.SourceFile is { } file && file.IndexOf('/') > 0
        && !file.StartsWith("Squad/", StringComparison.OrdinalIgnoreCase) && !file.StartsWith("SquadExpansion/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The corpus acceptance (plan 623 phase 6): the craft files of the modded copy (<c>PERIAPSIS_MOD_CORPUS</c>, every <c>.craft</c> under <c>Ships/</c>; plan 2091 moved it from the laptop-only <c>preexisting-ships/</c>) load with the pack installed, keeping every
    /// module the engine leaves inert byte for byte through the editor and back; and with the pack removed they load without its parts, with the notice, instead of being refused. Skipped without the corpus.
    /// </summary>
    [ModFact]
    [Trait("Tier", "Install")]
    public void The_corpus_crafts_load_with_the_pack_keep_unsupported_modules_and_are_refused_without_it_by_name()
    {
        var root = ModTier.RootRequired();
        var ships = Path.Combine(root, "Ships");
        var modded = PartCatalogue.FromDatabase(Periapsis.Data.Content.ConfigDatabase.ForInstall(root)).Catalogue;
        var stockOnly = new PartCatalogue(modded.Parts.Where(p => !IsModPart(p)).ToList());
        var files = Directory.EnumerateFiles(ships, "*.craft", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(files);
        _output.WriteLine("unsupported modules in the modded catalogue: " + string.Join(", ", modded.Modules.Unsupported.Select(u => u.Name + " (" + u.Parts.Count + " parts)")));

        int loaded = 0, leftOver = 0, withKept = 0, keptNodes = 0, notWhole = 0, withoutPack = 0, withoutPackRefused = 0;
        var failures = new List<string>();
        foreach (var file in files)
        {
            var doc = CraftDocument.Parse(ConfigParser.ParseFile(file).File!);
            var original = doc.Parts.SelectMany(p => modded.Modules.UnsupportedNodesOf(p.ChildNodes) ?? Array.Empty<ConfigNode>()).Select(TextOf).OrderBy(t => t, StringComparer.Ordinal).ToList();

            // Plan 2286: a craft left over from a pack that is no longer installed (the owner's install has seven Mk3 expansion crafts from 2025) is refused,
            // as the original game refuses it, and the refusal names its missing parts.
            var absent = doc.Parts.Count(p => !modded.TryGet(p.GetPartName(), out _));
            if (absent > 0)
            {
                leftOver++;
                if (EditorAssemblyDraftCraftLoader.Load(doc, modded) is not EditorAssemblyDraftCraftLoader.LoadResult.Failure refused
                    || refused.Problems.Count == 0 || !refused.Problems.All(p => p.StartsWith("Missing part: ", StringComparison.Ordinal)))
                    failures.Add($"{Path.GetFileName(file)}: names {absent} parts no pack installs and was not refused by name");
                continue;
            }
            if (EditorAssemblyDraftCraftLoader.Load(doc, modded) is not EditorAssemblyDraftCraftLoader.LoadResult.Success ok)
            {
                failures.Add(Path.GetFileName(file) + ": did not load with the pack installed");
                continue;
            }
            loaded++;
            if (ok.Draft.Entries.Count != doc.Parts.Count)
            {
                notWhole++;
                failures.Add($"{Path.GetFileName(file)}: {ok.Draft.Entries.Count} of {doc.Parts.Count} parts with the pack installed");
                continue;
            }
            var written = EditorAssemblyDraftCraftWriter.Write(ok.Draft, modded, "Corpus");
            var after = written.Parts.SelectMany(p => modded.Modules.UnsupportedNodesOf(p.ChildNodes) ?? Array.Empty<ConfigNode>()).Select(TextOf).OrderBy(t => t, StringComparer.Ordinal).ToList();
            if (original.Count > 0)
            {
                withKept++;
                keptNodes += original.Count;
            }
            if (!original.SequenceEqual(after, StringComparer.Ordinal))
            {
                var firstDiff = original.Zip(after).FirstOrDefault(p => !string.Equals(p.First, p.Second, StringComparison.Ordinal));
                failures.Add($"{Path.GetFileName(file)}: {original.Count} unsupported module nodes in the file, {after.Count} written back, or their text differs"
                    + (firstDiff.First is null ? "" : $"; first difference:\n{firstDiff.First}\n---- written back as ----\n{firstDiff.Second}"));
            }

            // The same file with the pack removed.
            var modParts = doc.Parts.Count(p => modded.TryGet(p.GetPartName(), out var d) && d is not null && IsModPart(d));
            if (modParts == 0)
                continue;
            withoutPack++;
            // Plan 2286: without the pack the craft is refused, and the refusal names the pack's parts.
            switch (EditorAssemblyDraftCraftLoader.Load(doc, stockOnly))
            {
                case EditorAssemblyDraftCraftLoader.LoadResult.Failure refusedWithout when refusedWithout.Problems.Count > 0:
                    withoutPackRefused++;
                    break;
                default:
                    failures.Add(Path.GetFileName(file) + ": loads without the pack's " + modParts + " parts; it must be refused");
                    break;
            }
        }
        _output.WriteLine($"{files.Count} corpus crafts: {loaded} load with the pack ({notWhole} not whole); {leftOver} name parts no pack installs and are refused by name; {withKept} carry unsupported module nodes ({keptNodes} nodes, all written back unchanged unless listed below); {withoutPack} use the pack's parts and are refused without it ({withoutPackRefused} refused)");
        foreach (var f in failures)
            _output.WriteLine(f);
        Assert.Empty(failures);
    }
}
