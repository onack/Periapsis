// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Scene;
using Periapsis.ModHost.Native.Bodies;
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2355 slice D: a planet pack's biome map is a loose uncompressed DDS under GameData, and a stock-named body (the realism pack's home body,
/// which keeps the internal name Kerbin) takes its own biome names from it. A missing map still warns.
/// </summary>
public sealed class KopernicusSurfacesBiomeTests
{
    private const string Config = """
        Kopernicus
        {
            Body
            {
                name = Kerbin
                Template
                {
                    name = Kerbin
                }
                Properties
                {
                    radius = 600000
                    biomeMap = Maps/Biomes.dds
                    Biomes
                    {
                        Biome
                        {
                            name = Sand
                            displayName = Dunes
                            color = 1,0.5,0
                        }
                        Biome
                        {
                            name = Ice
                            displayName = Frozen
                            color = 1,1,1
                        }
                    }
                }
            }
        }
        """;

    /// <summary>A 4 x 2 uncompressed 32-bit BGRA DDS: row 0 (the first in the file) orange, row 1 white.</summary>
    private static byte[] Dds4x2()
    {
        var bytes = new byte[128 + 4 * 4 * 2];
        void Put(int at, uint v) => BitConverter.GetBytes(v).CopyTo(bytes, at);
        bytes[0] = (byte)'D'; bytes[1] = (byte)'D'; bytes[2] = (byte)'S'; bytes[3] = (byte)' ';
        Put(4, 124);
        Put(8, 0x1007);
        Put(12, 2);
        Put(16, 4);
        Put(20, 16);
        Put(76, 32);
        Put(80, 0x41);
        Put(84, 0);
        Put(88, 32);
        Put(92, 0x00FF0000);
        Put(96, 0x0000FF00);
        Put(100, 0x000000FF);
        Put(104, 0xFF000000);
        Put(108, 0x1000);
        for (var i = 0; i < 8; i++)
        {
            var orange = i < 4;
            var pixel = orange
                ? (0xFFu << 24) | (255u << 16) | (128u << 8) | 0
                : (0xFFu << 24) | (255u << 16) | (255u << 8) | 255u;
            Put(128 + 4 * i, pixel);
        }
        return bytes;
    }

    private static string GameDataWith(string configText, byte[]? map)
    {
        var root = Path.Combine(TestTemp.Root, "p2355-biome-" + Guid.NewGuid().ToString("N"), "GameData");
        Directory.CreateDirectory(Path.Combine(root, "Pack"));
        Directory.CreateDirectory(Path.Combine(root, "Maps"));
        File.WriteAllText(Path.Combine(root, "Pack", "body.cfg"), configText);
        if (map is not null)
            File.WriteAllBytes(Path.Combine(root, "Maps", "Biomes.dds"), map);
        return root;
    }

    [Fact]
    public void A_stock_named_body_takes_the_pack_biome_map_with_its_own_names_south_row_first()
    {
        var root = GameDataWith(Config, Dds4x2());
        var database = ConfigDatabase.Build(root);
        var system = database.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
        var infos = new List<string>();
        var warnings = new List<string>();
        var surfaces = KopernicusSurfaces.Read(system, database, infos, warnings);

        var surface = Assert.Single(surfaces);
        Assert.Equal("Kerbin", surface.BodyName);
        var map = Assert.IsType<Periapsis.Data.Scene.BiomeMapData>(surface.Biomes);
        Assert.Equal(4, map.Width);
        Assert.Equal(2, map.Height);
        Assert.Equal("Sand", map.Attributes[map.AttributeIndexAtTexel(0, 0)].Name);
        Assert.Equal("Ice", map.Attributes[map.AttributeIndexAtTexel(3, 1)].Name);
        Assert.DoesNotContain(warnings, w => w.Contains("not read", StringComparison.Ordinal) || w.Contains("not found", StringComparison.Ordinal));
        Assert.Contains(infos, i => i.Contains("1 with biome maps", StringComparison.Ordinal));
    }

    [Fact]
    public void A_biome_map_that_is_not_there_is_reported_and_the_body_has_no_biomes()
    {
        var config = Config.Replace("Maps/Biomes.dds", "Maps/Missing.dds", StringComparison.Ordinal);
        var root = GameDataWith(config, map: null);
        var database = ConfigDatabase.Build(root);
        var system = database.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
        var warnings = new List<string>();
        var surfaces = KopernicusSurfaces.Read(system, database, new List<string>(), warnings);

        Assert.Empty(surfaces);
        Assert.Contains(warnings, w => w.Contains("Maps/Missing.dds", StringComparison.Ordinal));
    }

    /// <summary>
    /// Plan 2355 slice D (install tier, realism set): the realism home body reads its own biome map from the loose DDS (no "not read" warning), and the
    /// map has the pack's biome names with texels under them.
    /// CORRECTION (plan 2357): the earlier note here called the orientation and longitude origin "unresolved". That was wrong: the probe of plan 2355
    /// used another longitude rule than the game's lookup. Through <c>EquirectMap</c> at the sim's elevation longitude (90 - geodetic longitude) the
    /// map is south-first with the stock longitude convention and no offset (peak at 0 deg of a sweep; 17 of 18 home and 9 of 10 Mars points
    /// read right there), and the Sahara is Desert. The point check is
    /// <c>The_pack_biome_maps_read_the_right_biome_at_known_places</c> below.
    /// </summary>
    [Trait("Tier", "Install")]
    public sealed class RealismHomeBiomeTests
    {
        [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
        public void The_realism_home_body_reads_its_pack_biome_map_with_the_pack_names()
        {
            var corpus = RssCorpus.Root();
            if (corpus is null)
                return;
            var database = ConfigDatabase.Build(Path.Combine(corpus, "GameData"));
            var system = database.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
            var warnings = new List<string>();
            var surfaces = KopernicusSurfaces.Read(system, database, new List<string>(), warnings);

            var map = surfaces.Where(s => s.BodyName == "Kerbin").Select(s => s.Biomes).FirstOrDefault(b => b is not null);
            Assert.NotNull(map);
            Assert.DoesNotContain(warnings, w => w.Contains("biome map", StringComparison.Ordinal) && w.Contains("not read", StringComparison.Ordinal));
            var names = map!.Attributes.Select(a => a.Name).ToList();
            Assert.Contains("Desert", names);
            Assert.Contains("Water", names);
            var desert = names.IndexOf("Desert");
            var texels = 0;
            for (var y = 0; y < map.Height; y++)
                for (var x = 0; x < map.Width; x++)
                    if (map.AttributeIndexAtTexel(x, y) == desert)
                        texels++;
            Assert.True(texels > 0, "the pack's Desert biome has no texels on its map");
        }

        /// <summary>
        /// Plan 2357 (install tier, realism set): the pack's home and Mars biome maps read the right biome at 20 known places through
        /// <see cref="BiomeCatalogue.Lookup"/>, at the sim's elevation longitude (90 - geodetic longitude, as <c>BiomeLookup.AtGeodeticDegrees</c> does).
        /// The negative control shifts the Sahara by 180 degrees, which must not read Desert.
        /// </summary>
        [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
        public void The_pack_biome_maps_read_the_right_biome_at_known_places()
        {
            var corpus = RssCorpus.Root();
            if (corpus is null)
                return;
            var database = ConfigDatabase.Build(Path.Combine(corpus, "GameData"));
            var system = database.TopLevel(KopernicusBodies.SystemNodeName).Select(n => n.Node).First();
            var surfaces = KopernicusSurfaces.Read(system, database, new List<string>(), new List<string>());

            var home = surfaces.Where(s => s.BodyName == "Kerbin").Select(s => s.Biomes).FirstOrDefault(b => b is not null);
            var mars = surfaces.Where(s => s.BodyName == "Mars").Select(s => s.Biomes).FirstOrDefault(b => b is not null);
            Assert.NotNull(home);
            Assert.NotNull(mars);
            var catalogue = BiomeCatalogue.FromMaps(new[] { (0, "Kerbin", home!), (1, "Mars", mars!) });

            // Latitude and geodetic longitude in degrees; the lookup takes the elevation longitude, 90 - geodetic longitude.
            string? At(int id, double latDeg, double lonDeg) =>
                catalogue.Lookup(id, latDeg * Math.PI / 180, (90 - lonDeg) * Math.PI / 180)?.Name;

            const int Home = 0;
            const int MarsId = 1;
            var points = new (int Body, string Place, double Lat, double Lon, string[] Biomes)[]
            {
                (Home, "Sahara", 23, 13, new[] { "Desert" }),
                (Home, "Arabia", 23, 47, new[] { "Desert" }),
                (Home, "south pole continent", -80, 0, new[] { "Ice Caps" }),
                (Home, "Greenland", 75, -40, new[] { "Ice Caps" }),
                (Home, "Pacific", 0, -150, new[] { "Water" }),
                (Home, "Atlantic", 30, -40, new[] { "Water" }),
                (Home, "Indian Ocean", -20, 80, new[] { "Water" }),
                (Home, "Himalaya", 28.5, 86, new[] { "Mountains" }),
                (Home, "Amazon", -5, -62, new[] { "Tropics", "Forest" }),
                (Home, "Congo", 0, 22, new[] { "Tropics", "Forest" }),
                (Home, "Siberia", 62, 100, new[] { "Taiga", "Tundra" }),
                (Home, "Australia", -25, 133, new[] { "Desert", "Savanna" }),
                (Home, "Andes", -15, -70, new[] { "Mountains" }),
                (Home, "Kansas", 38.5, -98, new[] { "Grasslands" }),
                (MarsId, "Olympus Mons", 18.65, -133.8, new[] { "Olympus Mons" }),
                (MarsId, "Hellas", -42.4, 70.5, new[] { "Hellas Basin" }),
                (MarsId, "Argyre", -49.7, -42.9, new[] { "Argyre Basin" }),
                (MarsId, "Valles Marineris", -13.9, -59.2, new[] { "Valles Marineris" }),
                (MarsId, "Elysium Mons", 25.0, 147.2, new[] { "Elysium Mons" }),
                (MarsId, "north cap", 87, 0, new[] { "North Ice Cap" }),
            };
            Assert.Equal(20, points.Length);

            var misses = new List<string>();
            foreach (var p in points)
            {
                var got = At(p.Body, p.Lat, p.Lon);
                if (got is null || !p.Biomes.Contains(got))
                    misses.Add($"{(p.Body == Home ? "home" : "Mars")} {p.Place} ({p.Lat}, {p.Lon}): got {got ?? "none"}, expected {string.Join("/", p.Biomes)}");
            }
            Assert.True(misses.Count == 0, $"{misses.Count} of {points.Length} known points misread:\n" + string.Join("\n", misses));

            // Negative control: a 180-degree shift must move the Sahara off Desert, so the points above can fail.
            Assert.NotEqual("Desert", At(Home, 23, 13 + 180));
        }
    }
}
