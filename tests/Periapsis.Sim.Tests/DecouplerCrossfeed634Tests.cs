// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 634: a decoupler or pylon with crossfeed on lets fuel flow through it; the state is the file's, else the part config's default.</summary>
public class DecouplerCrossfeed634Tests
{
    private readonly ITestOutputHelper _out;
    public DecouplerCrossfeed634Tests(ITestOutputHelper o) => _out = o;

    private const string PartsText = """
        PART
        {
            name = tankA
            mass = 1
        }
        PART
        {
            name = decOn
            mass = 0.1
            fuelCrossFeed = False
            MODULE
            {
                name = ModuleDecouple
                ejectionForce = 100
            }
            MODULE
            {
                name = ModuleToggleCrossfeed
                crossfeedStatus = true
                toggleEditor = true
                toggleFlight = true
            }
        }
        PART
        {
            name = decOff
            mass = 0.1
            fuelCrossFeed = True
            MODULE
            {
                name = ModuleDecouple
                ejectionForce = 100
            }
            MODULE
            {
                name = ModuleToggleCrossfeed
                crossfeedStatus = false
                toggleEditor = true
                toggleFlight = true
            }
        }
        PART
        {
            name = decCut
            mass = 0.1
            fuelCrossFeed = False
            MODULE
            {
                name = ModuleDecouple
                ejectionForce = 100
            }
        }
        PART
        {
            name = decPlain
            mass = 0.1
            MODULE
            {
                name = ModuleDecouple
                ejectionForce = 100
            }
        }
        """;

    private static string CraftText(string partName, string? moduleStatus)
    {
        var module = moduleStatus is null ? "" : "MODULE\n{\n name = ModuleToggleCrossfeed\n crossfeedStatus = " + moduleStatus + "\n}\n";
        return "ship = T\nversion = 1.12.5\ntype = VAB\n"
            + "PART\n{\n part = tankA_1\n partName = Part\n pos = 0,0,0\n rot = 0,0,0,1\n istg = 0\n link = " + partName + "_2\n}\n"
            + "PART\n{\n part = " + partName + "_2\n partName = Part\n pos = 0,-1,0\n rot = 0,0,0,1\n istg = 0\n attN = top,tankA_1\n" + module + "}\n";
    }

    private static CraftAssemblyPart DecouplerOf(PartCatalogue catalogue, string partName, string? moduleStatus)
    {
        var asm = CraftAssembly.Build(CraftDocument.Parse(CraftText(partName, moduleStatus)), catalogue.ByName);
        return asm.Parts.Single(p => p.PartName == partName);
    }

    [Fact]
    public void A_file_that_says_nothing_takes_the_part_configs_default_and_a_stated_value_wins()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        Assert.True(DecouplerOf(catalogue, "decOn", null).CrossFeed);     // silent file, module crossfeedStatus = true (the part's fuelCrossFeed is not the default)
        Assert.False(DecouplerOf(catalogue, "decOff", null).CrossFeed);   // silent file, module false although fuelCrossFeed = True
        Assert.False(DecouplerOf(catalogue, "decOn", "False").CrossFeed); // the file says off
        Assert.True(DecouplerOf(catalogue, "decOff", "True").CrossFeed);  // the file says on
        Assert.Null(DecouplerOf(catalogue, "decCut", null).CrossFeed);    // no toggle, fuelCrossFeed = False: the plain rule, it cuts
        Assert.True(DecouplerOf(catalogue, "decPlain", null).CrossFeed);  // plan 930: no toggle, no fuelCrossFeed (an engine plate): fuel flows through
    }

    [Fact]
    public void Engines_under_a_plate_without_the_toggle_draw_the_tank_above_and_a_decoupler_with_crossfeed_on_does_not_cut_the_feed()
    {
        var plate = new HashSet<string>(StringComparer.Ordinal) { "decPlain" };
        var catalogue = PartCatalogue.FromText(PartsText);
        Assert.True(catalogue.TryGet("decPlain", out var def));
        CraftAssemblyPart Part(string id, string name, string? parent, bool? crossFeed) =>
            new(id, name, new Pose(Vec3.Zero, Quat.Identity), 100, ParentInstanceId: parent, CrossFeed: crossFeed);
        var feed = PartCrossfeed.EffectiveOf(def, null);
        var sections = ActiveEngines.BuildFeedTopology(new[] { Part("a", "tankA", null, null), Part("d", "decPlain", "a", feed), Part("b", "tankA", "d", null) }, plate)
            .SectionOfPart.Values.Distinct().Count();
        Assert.Equal(1, sections);

        // A decoupler with crossfeed on does not cut the feed; one with it off (or unset) does.
        var decouplers = new HashSet<string>(StringComparer.Ordinal) { "decOn" };
        int Sections(bool? crossFeed) =>
            ActiveEngines.BuildFeedTopology(new[] { Part("a", "tankA", null, null), Part("d", "decOn", "a", crossFeed), Part("b", "tankA", "d", null) }, decouplers)
                .SectionOfPart.Values.Distinct().Count();
        Assert.Equal(2, Sections(false));
        Assert.Equal(2, Sections(null));
        Assert.Equal(1, Sections(true));
    }

    [Fact]
    public void A_saved_vessel_part_with_no_state_takes_the_default_of_its_name()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var named = new PartCrossfeed.DecouplerNameSet(catalogue.Parts.Where(PartStagingEligibility.IsDecouplerOrClamp));
        Assert.Contains("decOn", named);
        Assert.Contains("decOn", named.CrossFeedByDefault);
        Assert.DoesNotContain("decOff", named.CrossFeedByDefault);
        Assert.Contains("decPlain", named.CrossFeedByDefault);
        Assert.DoesNotContain("decCut", named.CrossFeedByDefault);
        CraftAssemblyPart Part(string name, bool? cf) => new("x", name, new Pose(Vec3.Zero, Quat.Identity), 1, CrossFeed: cf);
        Assert.True(PartCrossfeed.FlowsThrough(Part("decOn", null), named));
        Assert.False(PartCrossfeed.FlowsThrough(Part("decOn", false), named));
        Assert.False(PartCrossfeed.FlowsThrough(Part("decOff", null), named));
        Assert.True(PartCrossfeed.FlowsThrough(Part("decOff", true), named));
    }

    [Fact]
    public void The_toggle_round_trips_through_the_craft_file_and_the_editor_action()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(
            EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(CraftText("decOff", null)), catalogue));
        var entry = load.Draft.Entries.Single(e => e.PartName == "decOff");
        Assert.Null(entry.LaunchSettings?.CrossFeed); // silent file: the default, not stored
        Assert.True(catalogue.TryGet("decOff", out var def));

        // The editor action turns it on, the written file says True, the reloaded draft keeps it.
        Assert.Null(PartWindowModel.ApplyEditor(load.Draft, entry.EntryId, def!, PartWindowModel.EditorActionCrossfeed));
        Assert.True(load.Draft.Entries.Single(e => e.PartName == "decOff").LaunchSettings?.CrossFeed);
        var text = EditorAssemblyDraftCraftWriter.Write(load.Draft, catalogue, "t").ToConfigString();
        var again = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(text), catalogue));
        Assert.True(again.Draft.Entries.Single(e => e.PartName == "decOff").LaunchSettings?.CrossFeed);
        Assert.True(DecouplerOf(catalogue, "decOff", "True").CrossFeed);
        Assert.True(CraftAssembly.Build(CraftDocument.Parse(text), catalogue.ByName).Parts.Single(p => p.PartName == "decOff").CrossFeed);

        // Toggled back to the default it is unset again, and the file says False.
        var againEntry = again.Draft.Entries.Single(e => e.PartName == "decOff");
        Assert.Null(PartWindowModel.ApplyEditor(again.Draft, againEntry.EntryId, def!, PartWindowModel.EditorActionCrossfeed));
        Assert.Null(again.Draft.Entries.Single(e => e.PartName == "decOff").LaunchSettings?.CrossFeed);
        var text2 = EditorAssemblyDraftCraftWriter.Write(again.Draft, catalogue, "t").ToConfigString();
        Assert.False(CraftAssembly.Build(CraftDocument.Parse(text2), catalogue.ByName).Parts.Single(p => p.PartName == "decOff").CrossFeed);

        // The editor's window offers the row, the snapshot the stage analysis reads carries the state.
        var model = PartWindowModel.BuildEditor(load.Draft, entry.EntryId, def!, "dec");
        Assert.Contains(model.Actions, a => a.Id ==PartWindowModel.EditorActionCrossfeed && a.Label == "Crossfeed: On");
        Assert.True(load.Draft.Snapshot(catalogue.ByName).Parts.Single(p => p.PartName == "decOff").CrossFeed);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Toggling_crossfeed_in_flight_changes_the_feed_and_the_stage_dv()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(InstallCache.BodiesFromInstall(dataDir), dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var session = DemoFreePlaySession.Create(
            bodyId: Periapsis.Data.Scene.StockBodyConfigGenerator.GetBodyId("Kerbin"),
            bodiesConfigText: bodiesText,
            spawnOnPad: true,
            externalCraftPath: Path.Combine(root, "Ships", "SPH", "Stratolauncher.craft"),
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: Periapsis.Data.Physics.PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
            dragCubes: Periapsis.Data.Parts.DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        double Total() => session.BuildFlightHudSnapshot()!.Value.StageStack!.Sum(r => r.DeltaVMetresPerSecond);

        var on = World_Primary(session).Where(p => session.CrossfeedOf(DemoFreePlaySession.PrimaryVesselIndex, p.PartInstanceId) == true).ToList();
        Assert.NotEmpty(on);
        var before = Total();
        foreach (var p in on)
            Assert.Null(session.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, p.PartInstanceId, DemoFreePlaySession.ActionToggleCrossfeed));
        Assert.All(on, p => Assert.False(session.CrossfeedOf(DemoFreePlaySession.PrimaryVesselIndex, p.PartInstanceId)));
        var off = Total();
        foreach (var p in on)
            Assert.Null(session.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, p.PartInstanceId, DemoFreePlaySession.ActionToggleCrossfeed));
        var again = Total();
        _out.WriteLine($"flight total dv: as loaded {before:F0}, every crossfeed toggled off {off:F0}, toggled back {again:F0}");
        Assert.True(before > off + 100);
        Assert.Equal(before, again, 1);
    }

    private static IReadOnlyList<CraftAssemblyPart> World_Primary(DemoFreePlaySession s) => s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_Stratolauncher_shows_its_real_delta_v_through_the_pylon()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var decouplers = new HashSet<string>(catalogue.Parts.Where(PartStagingEligibility.IsDecouplerOrClamp).Select(d => d.JoinKey), StringComparer.Ordinal);
        var doc = CraftDocument.Parse(File.ReadAllText(Path.Combine(root, "Ships", "SPH", "Stratolauncher.craft")));
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, catalogue));

        double[] Rows(EditorAssemblyDraft draft) => EditorStageAnalysis.Analyse(draft, catalogue.ByName, densities, 3.5316e12, 600000, decouplers, null, vacuumThrust: true)
            .OrderByDescending(r => r.Stage).Select(r => r.DeltaVMetresPerSecond).ToArray();

        var toggles = load.Draft.Entries.Where(e => catalogue.TryGet(e.PartName, out var d) && PartCrossfeed.HasToggle(d)).ToList();
        var on = toggles.Count(e => PartCrossfeed.EffectiveOf(catalogue.TryGet(e.PartName, out var d) ? d : null, e.LaunchSettings?.CrossFeed) == true);
        var asLoaded = Rows(load.Draft);

        // The same craft with every toggle forced off (what the build did before the toggle was read).
        var forcedOff = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, catalogue)).Draft;
        foreach (var e in toggles)
            forcedOff.SetLaunchSettings(e.EntryId, (forcedOff.Entries.Single(x => x.EntryId == e.EntryId).LaunchSettings ?? default).WithCrossFeed(false));
        var off = Rows(forcedOff);

        _out.WriteLine($"toggle parts {toggles.Count}, on in the file {on}");
        _out.WriteLine("stage dV as loaded: " + string.Join(", ", asLoaded.Select(v => v.ToString("F0"))) + " (total " + asLoaded.Sum().ToString("F0") + ")");
        _out.WriteLine("stage dV, every crossfeed off: " + string.Join(", ", off.Select(v => v.ToString("F0"))) + " (total " + off.Sum().ToString("F0") + ")");
        Assert.True(on > 0);
        Assert.True(asLoaded.Sum() > off.Sum() + 100, "the crossfeed the file turns on must give dV the cut feed did not");
    }
}
