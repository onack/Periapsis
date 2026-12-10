// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 097: a craft whose <c>ship</c> header is a localisation key flies under the dictionary's value, from the
/// first spawn, and a vessel already holding the key is renamed when the dictionary arrives.
/// </summary>
public sealed class CraftNames097Tests
{
    private const string Key = "#autoLOC_970001";
    private const string Display = "Toy Lander";

    private static readonly string DictionaryText = """
        Localization
        {
        	en-us
        	{
        		#autoLOC_970001 = Toy Lander
        	}
        }
        """;

    private readonly ITestOutputHelper _out;

    public CraftNames097Tests(ITestOutputHelper output) => _out = output;

    private static LocalizationDictionary Dictionary => LocalizationDictionary.Load(DictionaryText);

    // -- resolver ---------------------------------------------------------------------------------

    [Fact]
    public void Key_present_resolves_to_the_dictionary_value_and_a_missing_key_falls_back_to_the_file_name_without_extension()
    {
        Assert.Equal(Display, DemoFreePlaySession.ResolveVesselName(Key, Dictionary, "C:/x/some-craft.craft"));
        Assert.Equal("some-craft",
            DemoFreePlaySession.ResolveVesselName("#autoLOC_424242", Dictionary, "C:/x/some-craft.craft"));
    }

    /// <summary>With no dictionary, or a missing key without a file name, the key is kept (the file name is used when there is one).</summary>
    [Fact]
    public void Null_dictionary_uses_the_file_name_or_keeps_the_key_and_a_missing_key_without_a_file_name_keeps_the_key()
    {
        Assert.Equal("some-craft", DemoFreePlaySession.ResolveVesselName(Key, null, "C:/x/some-craft.craft"));
        Assert.Equal(Key, DemoFreePlaySession.ResolveVesselName(Key, null, null));
        Assert.Equal("#autoLOC_424242", DemoFreePlaySession.ResolveVesselName("#autoLOC_424242", Dictionary, null));
    }

    [Fact]
    public void Plain_name_is_unchanged()
    {
        Assert.Equal("Demo Probe", DemoFreePlaySession.ResolveVesselName("Demo Probe", Dictionary, "C:/x/some-craft.craft"));
        Assert.Equal("Demo Probe", DemoFreePlaySession.ResolveVesselName("Demo Probe", null, null));
    }

    // -- spawn --------------------------------------------------------------------------------------

    private static PartCatalogue ToyCatalogue => PartCatalogue.FromText(TestCraftHelper.TestPartsText);

    private static System.Collections.Generic.IReadOnlyDictionary<string, double> ToyDensities =>
        CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

    private static DemoFreePlaySession CreateWithKeyedCraft(
        bool spawnOnPad, LocalizationDictionary? dictionary, out string craftPath)
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-097-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        craftPath = Path.Combine(dir, "keyed-craft.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText.Replace("ship = Demo Probe", "ship = " + Key));

        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: spawnOnPad,
            externalCraftPath: craftPath,
            externalPartCatalogue: ToyCatalogue,
            externalResourceDensities: ToyDensities,
            localization: dictionary);
    }

    [Fact]
    public void Pad_and_orbital_spawns_name_the_vessel_by_the_dictionary_value()
    {
        var session = CreateWithKeyedCraft(spawnOnPad: true, Dictionary, out _);
        Assert.Equal(Display, session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name);
        Assert.NotNull(session.Localization);
        var orbital = CreateWithKeyedCraft(spawnOnPad: false, Dictionary, out _);
        Assert.Equal(Display, orbital.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name);
    }

    [Fact]
    public void Spawn_without_a_dictionary_uses_the_craft_file_name()
    {
        var session = CreateWithKeyedCraft(spawnOnPad: true, dictionary: null, out _);
        Assert.Equal("keyed-craft", session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name);
    }

    [Fact]
    public void Respawn_on_the_pad_resolves_the_name()
    {
        var session = CreateWithKeyedCraft(spawnOnPad: true, Dictionary, out var craftPath);
        Assert.True(session.TrySpawnCraftOnPad(craftPath, ToyCatalogue, ToyDensities));
        Assert.Equal(Display, session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name);
    }

    [Fact]
    public void Orbital_fixtures_resolve_the_name()
    {
        var session = CreateWithKeyedCraft(spawnOnPad: true, Dictionary, out var craftPath);
        Assert.True(session.TrySpawnSingleCraftOrbital(craftPath, ToyCatalogue, ToyDensities));
        Assert.Equal(Display, session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name);
        Assert.True(session.TrySpawnOrbitalDockingPair(craftPath, ToyCatalogue, ToyDensities));
        Assert.All(session.World.Vessels, v => Assert.Equal(Display, v.Vessel.Name));
    }

    [Fact]
    public void CraftSpawn_name_parameter_overrides_the_ship_header_and_defaults_to_it()
    {
        var craft = Periapsis.Data.Craft.CraftDocument.Parse(
            TestCraftHelper.TestCraftText.Replace("ship = Demo Probe", "ship = " + Key));
        var body = new Periapsis.Sim.Bodies.BodyRecord(2, 3.5316e12, 1e12, null, 600_000);
        var named = CraftSpawn.ToCircularOrbit(
            craft, ToyCatalogue, body, 100_000, 0, allowMissingParts: true, vesselName: "Chosen");
        var unnamed = CraftSpawn.ToCircularOrbit(craft, ToyCatalogue, body, 100_000, 0, allowMissingParts: true);
        var onPad = CraftSpawn.ToSurface(
            craft, ToyCatalogue, body, 0, allowMissingParts: true, vesselName: "Chosen");
        Assert.Equal("Chosen", named.Vessel.Name);
        Assert.Equal(Key, unnamed.Vessel.Name);
        Assert.Equal("Chosen", onPad.Vessel.Name);
    }

    // -- old saves ----------------------------------------------------------------------------------

    private static RailsVessel Rails(string name, double radius)
    {
        const double mu = 3.5316e12;
        var el = TwoBody.ElementsFromState(
            mu, new StateVector(new Vec3(radius, 0, 0), new Vec3(0, System.Math.Sqrt(mu / radius), 0)), 0, 2);
        return new RailsVessel(2, el, 0, name);
    }

    [Fact]
    public void Setting_the_dictionary_renames_key_named_vessels_and_keeps_the_debris_suffix()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        session.World.AddVessel(Rails(Key, 800_000));
        session.World.AddVessel(Rails(Key + "-debris", 810_000));
        session.World.AddVessel(Rails("Plain Name", 820_000));
        session.World.AddVessel(Rails("#autoLOC_424242", 830_000));
        var primaryBefore = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name;

        session.Localization = Dictionary;

        var names = session.World.Vessels.Select(v => v.Vessel.Name).ToArray();
        Assert.Equal(primaryBefore, names[DemoFreePlaySession.PrimaryVesselIndex]);
        Assert.Equal(Display, names[1]);
        Assert.Equal(Display + "-debris", names[2]);
        Assert.Equal("Plain Name", names[3]);
        Assert.Equal("#autoLOC_424242", names[4]);
    }

    // -- corpus -------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_stock_craft_with_the_install_dictionary_is_not_named_by_a_key()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var dictionaryPath = Path.Combine(root, "GameData", "Squad", "Localization", "dictionary.cfg");
        var vabDir = Path.Combine(root, "Ships", "VAB");
        if (!File.Exists(dictionaryPath) || !Directory.Exists(vabDir)) { _out.WriteLine("no dictionary or Ships/VAB"); return; }

        // Any stock craft whose header is a key; which one is not the test's business.
        var craftPath = Directory.GetFiles(vabDir, "*.craft").OrderBy(p => p, StringComparer.Ordinal)
            .FirstOrDefault(p => File.ReadLines(p).Any(l => l.StartsWith("ship = #autoLOC", StringComparison.Ordinal)));
        Assert.NotNull(craftPath);

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var dictionary = LocalizationDictionary.Load(File.ReadAllText(dictionaryPath));
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            localization: dictionary);

        var name = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name;
        _out.WriteLine("corpus ran; vessel name length " + (name?.Length ?? 0));
        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.False(name!.StartsWith("#", StringComparison.Ordinal), "vessel name is still a key");
    }
}
