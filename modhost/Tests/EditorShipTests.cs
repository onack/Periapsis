// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1626: the editor's craft as <c>EditorLogic.ship</c> (parts, their DLL modules and resources, parents), the part loader's list from the game
/// database, our facility levels, the tracking station and main menu scenes, and the resources of an unloaded vessel's saved parts.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class EditorShipTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public EditorShipTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static Periapsis.Data.Parts.PartCatalogue Catalogue() =>
        (_data = InstallDataCache.For(ModTier.RootRequired(Needs), r => BootstrapData.Fresh(r, parallel: false))).Parts.OrThrow().Value!;

    /// <summary>
    /// Plan 1961: the editor's ship parts do not outlive the editor. A craft built by <c>SupplyEditorCraft</c> with no scene start leaves the scene tracking
    /// empty; the flight's first part must still take the editor's parts away (their MechJeb core was dispatched OnGUI in flight).
    /// </summary>
    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void A_flight_part_takes_the_editor_ship_parts_away()
    {
        var p = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "DynamicBatteryStorage", "NearFutureElectrical" }, out var pluginRoot), pluginRoot);
        IExternalModuleProvider provider = p;
        p.EnterScene(ExternalScene.Editor);
        var catalogue = Catalogue();
        var defs = new[] { "mk1pod_v2", "batteryBankMini", "capacitor-0625" }
            .Select(n => catalogue.TryGet(n, out var d) ? d : null).Where(d => d is not null).ToList();
        Assert.NotEmpty(defs);
        provider.SupplyEditorCraft(new ExternalEditorCraft("Test Ship", false,
            defs.Select((d, i) => new ExternalEditorCraftPart("e" + i, d!, i - 1, null)).ToList()));
        var ship = EditorLogic.fetch!.ship;
        Assert.Equal(defs.Count, ship.parts.Count);
        Assert.Equal(defs.Count, p.EditorShipParts.Count);
        // A flight part is made from the first definition that the stand-ins give a module (a part with none is not made at all).
        IExternalPart? made = null;
        foreach (var def in defs)
            if ((made = provider.CreatePart(new ExternalPartRequest(def!, "f0", 1, null, false, null, null, null,
                    Array.Empty<Periapsis.Data.Science.ScienceExperimentModule>(), "flight", "Test Ship"))) is not null)
                break;
        Assert.NotNull(made);
        Assert.Empty(ship.parts);
        Assert.Empty(p.EditorShipParts);
        made!.Dispose();
    }

    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void The_editor_ship_holds_the_editor_craft()
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "DynamicBatteryStorage", "NearFutureElectrical" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(string.Join(" < ", t.Split('\n').Take(4).Select(l => l.Trim()))); },
        };
        IExternalModuleProvider provider = p;
        // The bodies, as the editor gives them (Dynamic Battery Storage's situation panel lists them when its window wakes).
        p.SupplySceneBodies(new[]
        {
            new ExternalBody("Star", null, 2.616e8, 1.1723328e18, 432000, false, 0, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0)),
            new ExternalBody("Homeworld", "Star", 600000, 3.5316e12, 21549.425, true, 70000, 13599840256, 0, 0, 0, 0, 3.14, 0, (13599840256, 0, 0)) { Home = true },
        });
        p.EnterScene(ExternalScene.Editor);
        var catalogue = Catalogue();
        var names = new[] { "mk1pod_v2", "batteryBankMini", "capacitor-0625" };
        var defs = names.Select(n => catalogue.TryGet(n, out var d) ? d : null).ToList();
        _out.WriteLine("definitions: " + string.Join(", ", names.Zip(defs, (n, d) => n + (d is null ? " (missing)" : ""))));
        var parts = new List<ExternalEditorCraftPart>();
        for (var i = 0; i < defs.Count; i++)
            if (defs[i] is { } d)
                parts.Add(new ExternalEditorCraftPart("e" + i, d, parts.Count - 1, null));
        Assert.True(parts.Count >= 2);
        var fired = 0;
        GameEvents.onEditorShipModified.Add(_ => fired++);
        provider.SupplyEditorCraft(new ExternalEditorCraft("Test Ship", false, parts));
        var ship = EditorLogic.fetch!.ship;
        _out.WriteLine($"ship '{ship.shipName}' {ship.shipFacility}: {ship.parts.Count} parts [{string.Join(", ", ship.parts.Select(x => x.partInfo.name + " " + x.Modules.Count + " modules, " + x.Resources.Count + " resources"))}], modified fired {fired}");
        Assert.Equal("Test Ship", ship.shipName);
        Assert.Equal(EditorFacility.VAB, ship.shipFacility);
        Assert.Equal(parts.Count, ship.parts.Count);
        Assert.Equal(1, fired);
        Assert.Same(ship.parts[0], ship.parts[1].parent);
        Assert.Same(ship.parts[0], EditorLogic.RootPart);
        var ec = ship.parts.Sum(x => x.Resources.Get("ElectricCharge")?.maxAmount ?? 0.0);
        _out.WriteLine($"EC capacity {ec}");
        Assert.True(ec > 0);
        // Plan 1627: a tank fill set in the editor is carried (the battery at 10 units; a fill above the capacity is clamped).
        var battery = parts.FindIndex(x => x.Definition.Name == "batteryBankMini");
        Assert.True(battery >= 0);
        var filled = parts.ToList();
        filled[battery] = filled[battery] with { ResourceFills = new Dictionary<string, double> { ["ElectricCharge"] = 10 } };
        provider.SupplyEditorCraft(new ExternalEditorCraft("Test Ship", false, filled));
        var batteryEc = ship.parts[battery].Resources.Get("ElectricCharge")!;
        _out.WriteLine($"battery EC after an editor fill of 10: {batteryEc.amount}/{batteryEc.maxAmount}");
        Assert.Equal(10.0, batteryEc.amount, 6);
        filled[battery] = filled[battery] with { ResourceFills = new Dictionary<string, double> { ["ElectricCharge"] = 1e9 } };
        provider.SupplyEditorCraft(new ExternalEditorCraft("Test Ship", false, filled));
        Assert.Equal(ship.parts[battery].Resources.Get("ElectricCharge")!.maxAmount, ship.parts[battery].Resources.Get("ElectricCharge")!.amount, 6);
        // A rebuild replaces the parts; null empties the ship.
        provider.SupplyEditorCraft(new ExternalEditorCraft("Test Ship", true, parts.Take(1).ToList()));
        Assert.Single(ship.parts);
        Assert.Equal(EditorFacility.SPH, ship.shipFacility);
        provider.SupplyEditorCraft(null);
        Assert.Empty(ship.parts);
        foreach (var e in exceptions)
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
    }

    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void The_part_loader_lists_the_database_parts_and_the_facility_levels_are_ours()
    {
        var p = CorpusCopy.Provider(new[] { "DynamicBatteryStorage" });
        IExternalModuleProvider provider = p;
        p.EnterScene(ExternalScene.SpaceCentre);
        var parts = PartLoader.LoadedPartsList;
        var catalogue = Catalogue();
        _out.WriteLine($"part loader {parts.Count} parts; our catalogue {catalogue.Parts.Count}");
        Assert.True(parts.Count > 100);
        var pod = PartLoader.getPartInfoByName("mk1pod_v2");
        Assert.NotNull(pod);
        Assert.NotEmpty(pod!.title);
        Assert.Contains(pod.moduleInfos, m => m.moduleName.Length > 0);
        Assert.Equal(1f, ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.VehicleAssemblyBuilding), 3);
        provider.SupplyFacilityLevels(new Dictionary<string, int> { ["VehicleAssemblyBuilding"] = 2, ["LaunchPad"] = 1 });
        Assert.Equal(0.5f, ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.VehicleAssemblyBuilding), 3);
        Assert.Equal(0f, ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.LaunchPad), 3);
        Assert.Equal(0.5f, ScenarioUpgradeableFacilities.GetFacilityLevel("SpaceCenter/VehicleAssemblyBuilding"), 3);
        Assert.Equal(1f, ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.Runway), 3); // not given: the top level
        Assert.True(PartResourceLibrary.Instance.resourceDefinitions.Count > 5);
        Assert.NotNull(PartResourceLibrary.Instance.resourceDefinitions["LiquidFuel"]);
    }

    /// <summary>
    /// Plan 1995: CommunityCategoryKit's <c>PartsFilter.CheckPart</c> reads <c>AvailablePart.tags</c> (a string) of every part in the list. The field must
    /// exist with that type, and the part loader must fill it from the PART node: a part with a <c>tags</c> value holds it in lower case, and the
    /// filter's own tag (<c>cck-*</c>, from the mod's patches) is found in it the way the mod tests it.
    /// </summary>
    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void The_part_loader_fills_the_search_tags_a_mod_filter_reads()
    {
        var field = typeof(AvailablePart).GetField("tags");
        Assert.NotNull(field);
        Assert.Equal(typeof(string), field!.FieldType);
        var p = CorpusCopy.Provider(new[] { "CommunityCategoryKit" });
        IExternalModuleProvider provider = p;
        p.EnterScene(ExternalScene.SpaceCentre);
        var parts = PartLoader.LoadedPartsList;
        var withTags = parts.Where(x => x.tags.Length > 0).ToList();
        _out.WriteLine($"part loader {parts.Count} parts, {withTags.Count} with search tags");
        Assert.True(withTags.Count > 100);
        Assert.All(withTags, x => Assert.Equal(x.tags.ToLowerInvariant(), x.tags));
        var pod = PartLoader.getPartInfoByName("mk1pod_v2");
        Assert.NotNull(pod);
        Assert.Equal((pod!.partConfig.GetValue("tags") ?? "").ToLowerInvariant(), pod.tags);
        Assert.NotEmpty(pod.tags);
        // Parts that a CCK filter lists carry its tag (KIS's patch adds "cck-*" tags to the PART nodes).
        Assert.Contains(withTags, x => x.tags.Contains("cck-", StringComparison.Ordinal));
    }

    /// <summary>
    /// Plan 2158: Community Category Kit adds its filters as subcategories of the function filter when the editor's toolbar is ready
    /// (<c>GameEvents.onGUIEditorToolbarReady</c>). The scene start must fire the event over a function category the mod finds by its display name, and the
    /// provider must hand the head each filter with its picture, its name and the parts its own test accepts: before, no event fired and nothing reached the head.
    /// </summary>
    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void A_category_kit_filter_reaches_the_head_with_its_parts_and_picture()
    {
        var p = CorpusCopy.Provider(new[] { "CommunityCategoryKit" });
        IExternalModuleProvider provider = p;
        try
        {
            p.EnterScene(ExternalScene.SpaceCentre);
            Assert.Empty(provider.PartFilters()); // no editor start yet: the mod has not added anything
            p.EnterScene(ExternalScene.Editor);
            var filters = provider.PartFilters();
            _out.WriteLine(string.Join("; ", filters.Select(f => $"{f.Group}/{f.Title} [{f.TextureName}] {f.Parts.Count} parts")));
            Assert.NotEmpty(filters);
            Assert.All(filters, f => Assert.NotEmpty(f.Parts)); // the mod skips a filter with no part (its own log line)
            Assert.All(filters, f => Assert.False(string.IsNullOrWhiteSpace(f.Title)));
            Assert.All(filters, f => Assert.False(string.IsNullOrWhiteSpace(f.Group))); // each sits under the function category the mod found
            // Plan 2165: every picture is readable on the head's dark button (the mods' normal icons are dark, their selected icons light).
            Assert.All(filters, f =>
            {
                Assert.True(ExternalTextures.TryGet(f.TextureName, out var px), "published picture: " + f.Title);
                double sum = 0, weight = 0;
                for (var i = 0; i + 3 < px.Rgba.Length; i += 4)
                {
                    var a = px.Rgba[i + 3] / 255.0;
                    sum += a * (0.2126 * px.Rgba[i] + 0.7152 * px.Rgba[i + 1] + 0.0722 * px.Rgba[i + 2]) / 255.0;
                    weight += a;
                }
                Assert.True(weight > 0 && sum / weight > 0.45, $"{f.Title}: the picture is too dark for the dark button ({sum / Math.Max(weight, 1e-9):F2})");
            });
            var parts = PartLoader.LoadedPartsList;
            var eva = filters.FirstOrDefault(f => f.TextureName.EndsWith("KIS/Textures/EVAItemsFilterIcon", StringComparison.Ordinal)); // a picture the host published: "external-texture:<n>:<name>"
            Assert.NotNull(eva);
            Assert.Equal("EVA Items", eva!.Title);
            Assert.NotNull(eva);
            // Every part the filter lists carries the filter's tag (the mod's test), and none that carries it is left out.
            var tag = parts.Where(x => eva!.Parts.Contains(x.name)).SelectMany(x => x.tags.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(t => t.StartsWith("cck-eva", StringComparison.Ordinal)).Distinct().ToList();
            Assert.Contains("cck-eva-items", tag);
            Assert.Equal(parts.Count(x => x.tags.Contains("cck-eva-items", StringComparison.Ordinal)), eva!.Parts.Count);
            // A second editor start does not add the filters again.
            p.EnterScene(ExternalScene.SpaceCentre);
            p.EnterScene(ExternalScene.Editor);
            Assert.Equal(filters.Count, provider.PartFilters().Count);
        }
        finally
        {
            KSP.UI.Screens.PartCategorizer.PeriapsisBeginEditor(); // the categorizer is process-wide: take this test's filters away
            KSP.UI.Screens.PartCategorizer.PeriapsisEndEditor();
        }
    }

    /// <summary>
    /// Plan 1626: the two scenes start and tick (Dynamic Battery Storage: no exception). Plan 1627: SCANsat too, from its start-up through all three scenes;
    /// plan 1631: its coverage save goes through the restricted binary-formatter stand-in, so no exception is left.
    /// </summary>
    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical", "SCANsat")]
    public void The_tracking_station_and_main_menu_scenes_start()
    {
        Scenes("DynamicBatteryStorage", assertClean: true);
        Scenes("SCANsat", assertClean: true);
    }

    private void Scenes(string folder, bool assertClean)
    {
        var exceptions = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(folder), CorpusCopy.Folders(new[] { folder }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(string.Join(" < ", t.Split('\n').Take(3).Select(l => l.Trim()))); },
        };
        // Plan 1627: the bodies as the head gives them in every scene (SCANsat's controller reads the home body at start).
        p.SupplySceneBodies(new[]
        {
            new ExternalBody("Star", null, 2.616e8, 1.1723328e18, 432000, false, 0, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0)),
            new ExternalBody("Homeworld", "Star", 600000, 3.5316e12, 21549.425, true, 70000, 13599840256, 0, 0, 0, 0, 3.14, 0, (13599840256, 0, 0)) { Home = true },
        });
        p.EnterScene(ExternalScene.SpaceCentre);
        p.EnterScene(ExternalScene.TrackingStation);
        Assert.Equal(GameScenes.TRACKSTATION, HighLogic.LoadedScene);
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        _out.WriteLine($"tracking station: addons {p.SceneAddons.Count}, buttons {p.ToolbarButtons().Count}");
        p.EnterScene(ExternalScene.MainMenu);
        Assert.Equal(GameScenes.MAINMENU, HighLogic.LoadedScene);
        Assert.False(HighLogic.LoadedSceneIsGame);
        for (var i = 0; i < 5; i++)
            p.SceneStep(0.02);
        _out.WriteLine($"{folder} main menu: addons {p.SceneAddons.Count}, buttons {p.ToolbarButtons().Count}, exceptions {exceptions.Count}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        if (assertClean)
            Assert.Empty(exceptions); // plan 1631: the binary formatter's lines are gone (restricted stand-in), so none is tolerated
        ExternalModules.Provider = null;
    }

    [ModFact("CommunityCategoryKit", "DynamicBatteryStorage", "NearFutureElectrical")]
    public void An_unloaded_vessels_saved_parts_carry_their_resources()
    {
        var p = CorpusCopy.Provider(new[] { "DynamicBatteryStorage" });
        IExternalModuleProvider provider = p;
        p.EnterScene(ExternalScene.SpaceCentre); // the world exists
        Assert.True(provider.WantsWholeVessels);
        var catalogue = Catalogue();
        Assert.True(catalogue.TryGet("batteryBankMini", out var battery));
        Assert.True(catalogue.TryGet("mk1pod_v2", out var pod));
        var parts = new[]
        {
            new ExternalUnloadedPart("a", pod!, null) { Resources = new[] { new ExternalResource("a", "ElectricCharge", 30, 50) } },
            new ExternalUnloadedPart("b", battery!, null) { Resources = new[] { new ExternalResource("b", "ElectricCharge", 75, 100) } },
        };
        provider.MirrorUnloaded(new[] { new ExternalUnloadedVessel("v1", "Far Away", "Homeworld", VesselSituation.Orbiting, 0, 0, 100000, parts) });
        var v = FlightGlobals.Vessels.Single(x => x.vesselName == "Far Away");
        var snaps = v.protoVessel.protoPartSnapshots;
        _out.WriteLine($"snapshots {snaps.Count}: {string.Join(", ", snaps.Select(s => s.partName + " " + string.Join("/", s.resources.Select(r => r.resourceName + " " + r.amount + "/" + r.maxAmount))))}");
        Assert.Equal(2, snaps.Count);
        Assert.Equal(105.0, snaps.Sum(s => s.resources.Sum(r => r.amount)), 6);
        // A later mirror moves the amounts without rebuilding the snapshots.
        parts[1] = parts[1] with { Resources = new[] { new ExternalResource("b", "ElectricCharge", 10, 100) } };
        provider.MirrorUnloaded(new[] { new ExternalUnloadedVessel("v1", "Far Away", "Homeworld", VesselSituation.Orbiting, 0, 0, 100000, parts) });
        Assert.Same(snaps[1], v.protoVessel.protoPartSnapshots[1]);
        Assert.Equal(10.0, v.protoVessel.protoPartSnapshots[1].resources[0].amount, 6);
    }
}
