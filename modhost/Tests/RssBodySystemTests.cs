// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Mods;
using Periapsis.Data.Patch.Dialect;
using Periapsis.Data.Scene;
using Periapsis.ModHost.Native.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 (slice A): the realism set's planet system node after the patches run in the original's file order (<see cref="ConfigDatabase"/>, the mods'
/// own mod-list names as the head builds it). Before slice A the settings file's <c>!Body,* {}</c> ran after the per-body files and left no body.
/// </summary>
[Trait("Tier", "Install")]
public sealed class RssBodySystemTests
{
    /// <summary>The patched database of the realism corpus with the realism mod set.</summary>
    internal static ConfigDatabase Patched()
    {
        var gameData = Path.Combine(RssCorpus.Root()!, "GameData");
        var savedSource = ModListAdditions.Source;
        ModListAdditions.Source = NativeModListNames.Names;
        try
        {
            return ConfigDatabase.Build(gameData, mods: new ModSet(RssCorpus.ModFolders()));
        }
        finally
        {
            ModListAdditions.Source = savedSource;
        }
    }

    /// <summary>
    /// The system node holds 33 direct <c>Body</c> children: the original's cache holds 33 at that depth (the other two <c>Body</c> nodes of the cache are
    /// asteroid spawn <c>Locations</c>, not planets). Kerbin is the home body, named Kerbin in the file and renamed to Earth for the player (<c>cbNameLater</c>).
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_patched_system_node_holds_the_33_system_bodies_with_kerbin_renamed_to_earth()
    {
        var db = Patched();
        var system = db.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).FirstOrDefault();
        Assert.NotNull(system);
        var bodies = system!.Nodes.Where(n => n.Name == "Body").ToList();
        Assert.True(bodies.Count == 33, $"{bodies.Count} bodies: {string.Join(",", bodies.Select(b => b.GetValues("name").FirstOrDefault()))}");
        var kerbin = Assert.Single(bodies, b => b.GetValues("name").FirstOrDefault() == "Kerbin");
        Assert.Equal("Earth", kerbin.GetValues("cbNameLater").Single());
    }

    /// <summary>The stock names the realism set deletes (<c>!Body,* {}</c>) and replaces; none may survive in the catalogue.</summary>
    private static readonly string[] StockOnlyNames =
    {
        "Mun", "Minmus", "Duna", "Ike", "Eve", "Moho", "Dres", "Jool", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo", "Gilly",
    };

    /// <summary>The game's body catalogue from the patched system node, read the way the head reads it (plan 2332 slice C).</summary>
    internal static Periapsis.Sim.Config.BodyCatalogue Catalogue()
    {
        var root = StockInstall.Root ?? throw new InvalidOperationException("PERIAPSIS_KSP_INSTALL is not set");
        var dataDirectory = Path.Combine(root, "KSP_x64_Data");
        var stock = StockBodyConfigGenerator.Generate(Periapsis.Data.Scene.BodyCatalogue.BuildFromInstall(dataDirectory), dataDirectory);
        var infos = new List<string>();
        var warnings = new List<string>();
        var text = new KopernicusBodies().Extend(stock, Patched(), infos, warnings);
        Assert.NotNull(text);
        return BodyCatalogueConfig.Parse(text!);
    }

    /// <summary>
    /// Plan 2332 slice C: the catalogue holds exactly the system node's bodies. The stock bodies the set deletes are dropped, not kept beside the real ones
    /// (the old "kept" branch left 15 stock bodies here); the home body keeps its internal name <c>Kerbin</c> (the stock data refers to it) and shows as Earth.
    /// </summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_catalogue_holds_the_33_system_bodies_and_no_stock_body_the_set_deletes()
    {
        var catalogue = Catalogue();
        var names = catalogue.Bodies.Values.Select(b => b.Name).ToList();
        Assert.Equal(33, names.Count);
        Assert.DoesNotContain(names, n => StockOnlyNames.Contains(n));
        Assert.Contains("Sun", names);
        Assert.Contains("Kerbin", names);
    }

    /// <summary>Slice C: the home body is the real Earth: radius 6,371,000 m within 1 km, gravitational parameter 3.986e14 within 0.1 %, shown as Earth.</summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_home_body_is_the_real_earth_in_size_and_gravity()
    {
        var catalogue = Catalogue();
        var earth = catalogue.Bodies.Values.Single(b => b.Name == "Kerbin");
        Assert.Equal("Earth", earth.DisplayName);
        Assert.True(Math.Abs(earth.EquatorialRadius!.Value - 6371000.0) < 1000.0, $"radius {earth.EquatorialRadius}");
        Assert.True(Math.Abs(earth.Mu / 3.986e14 - 1.0) < 0.001, $"mu {earth.Mu}");
    }

    /// <summary>Slice C: the Moon orbits Earth at 3.84e8 m (1 %), and Earth orbits the Sun at 1.496e11 m (1 %); Neptune is present at about 4.5e12 m.</summary>
    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void The_moon_and_earth_orbits_and_neptune_are_the_real_ones()
    {
        var catalogue = Catalogue();
        var byName = catalogue.Bodies.Values.ToDictionary(b => b.Name!, StringComparer.Ordinal);
        var earth = byName["Kerbin"];
        var moon = byName["Moon"];
        var sun = byName["Sun"];
        Assert.Equal(earth.Id, moon.ParentId);
        Assert.Equal(sun.Id, earth.ParentId);
        Assert.True(Math.Abs(moon.Ephemeris!.Value.Elements.SemiMajorAxis / 3.84e8 - 1.0) < 0.01, $"moon sma {moon.Ephemeris!.Value.Elements.SemiMajorAxis}");
        Assert.True(Math.Abs(earth.Ephemeris!.Value.Elements.SemiMajorAxis / 1.496e11 - 1.0) < 0.01, $"earth sma {earth.Ephemeris!.Value.Elements.SemiMajorAxis}");
        Assert.True(Math.Abs(byName["Neptune"].Ephemeris!.Value.Elements.SemiMajorAxis / 4.5e12 - 1.0) < 0.05, "neptune sma");
    }
}
