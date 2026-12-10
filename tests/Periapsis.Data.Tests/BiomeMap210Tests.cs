// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Localization;
using Periapsis.Data.Scene;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 210 acceptance on the reference install (docs/14 §7.22) plus synthetic tests of the shared texel mapping
/// and the lookup. The corpus tests return early without an install.
/// </summary>
public class BiomeMap210Tests
{
    private readonly ITestOutputHelper _out;
    public BiomeMap210Tests(ITestOutputHelper o) => _out = o;

    private const int HomeBodyId = 5;

    private static SerializedFile? LoadSharedAssets9()
    {
        var root = KspCorpus.InstallRoot;
        if (root == null)
            return null;
        return SerializedFile.Parse(File.ReadAllBytes(Path.Combine(root, "KSP_x64_Data", "sharedassets9.assets")));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_maps_load_every_texel_resolves_and_every_map_is_bound_to_a_body()
    {
        var sf = LoadSharedAssets9();
        Assert.NotNull(sf);

        var maps = BiomeMapAsset.ReadAll(sf);
        long attributes = 0, texels = 0, resolved = 0;
        foreach (var map in maps)
        {
            attributes += map.Attributes.Count;
            var counts = new long[map.Attributes.Count];
            var p = map.Payload;
            for (int o = 0; o < p.Length; o += 3)
            {
                int i = map.AttributeIndexOfRgb(p[o], p[o + 1], p[o + 2]);
                texels++;
                if (i >= 0) { resolved++; counts[i]++; }
            }
        }

        _out.WriteLine($"maps {maps.Count} of 15, attributes {attributes} of 145, texels resolved {resolved:N0} of {texels:N0}");
        Assert.Equal(15, maps.Count);
        Assert.Equal(145, attributes);
        Assert.Equal(66_060_288L, texels);
        Assert.Equal(texels, resolved);

        // Every map is bound to a body by pptr, and the build calls back once per bound map, in binding order.
        var seen = new List<(string Body, BiomeMapData Map)>();
        var catalogue = BiomeCatalogue.Build(sf, (body, map) => seen.Add((body, map)));
        _out.WriteLine($"bindings {catalogue.Bindings.Count} of 15, unbound maps {catalogue.UnboundMapCount}");
        foreach (var b in catalogue.Bindings)
            _out.WriteLine($"  {b.BodyName} (id {b.BodyId}) <- {b.Map.Name} {b.Map.Width}x{b.Map.Height}, {b.Map.Attributes.Count} attrs, pptr {b.PPtrOffsetFromObjectEnd} before end");

        Assert.Equal(15, catalogue.Bindings.Count);
        Assert.Equal(0, catalogue.UnboundMapCount);
        Assert.Equal(15, catalogue.Bindings.Select(b => b.Map.PathId).Distinct().Count()); // one referrer each
        Assert.All(catalogue.Bindings, b => Assert.True(b.BodyId > 0));
        Assert.Equal(15, catalogue.Bindings.Select(b => b.BodyId).Distinct().Count());

        Assert.Equal(15, seen.Count);
        Assert.Equal(catalogue.Bindings.Count, seen.Count);
        Assert.Equal(15, seen.Select(s => s.Body).Distinct().Count());
        Assert.All(seen, s => Assert.NotEmpty(s.Map.Attributes));
        for (int i = 0; i < seen.Count; i++)
        {
            Assert.Equal(catalogue.Bindings[i].BodyName, seen[i].Body);
            Assert.Same(catalogue.Bindings[i].Map, seen[i].Map);
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_home_body_poles_and_duplicate_colour()
    {
        var sf = LoadSharedAssets9();
        Assert.NotNull(sf);

        var catalogue = BiomeCatalogue.Build(sf);
        Assert.True(catalogue.TryGetMap(HomeBodyId, out var home));

        for (int x = 0; x < home.Width; x++)
        {
            Assert.Equal("Southern Ice Shelf", home.Attributes[home.AttributeIndexAtTexel(x, 0)].Name);
            Assert.Equal("Northern Ice Shelf", home.Attributes[home.AttributeIndexAtTexel(x, home.Height - 1)].Name);
        }

        // The pole latitudes through the lookup reach the same rows.
        Assert.Equal("Southern Ice Shelf", catalogue.Lookup(HomeBodyId, -Math.PI / 2, 0.3)!.Value.Name);
        Assert.Equal("Northern Ice Shelf", catalogue.Lookup(HomeBodyId, Math.PI / 2, 0.3)!.Value.Name);

        // Exactly one body has a repeated colour; its shared colour resolves to the earlier attribute.
        var dup = Assert.Single(catalogue.Bindings, b => b.Map.DistinctColourCount < b.Map.Attributes.Count);
        var attrs = dup.Map.Attributes;
        int later = -1, earlier = -1;
        for (int i = 0; i < attrs.Count && later < 0; i++)
            for (int j = 0; j < i; j++)
                if (attrs[i].R == attrs[j].R && attrs[i].G == attrs[j].G && attrs[i].B == attrs[j].B)
                { later = i; earlier = j; break; }
        Assert.True(later > earlier && earlier >= 0);
        Assert.Equal(earlier, dup.Map.AttributeIndexOfRgb(attrs[later].R, attrs[later].G, attrs[later].B));
        _out.WriteLine($"duplicate colour on id {dup.BodyId}: attribute {later} resolves to {earlier}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_every_display_key_resolves()
    {
        var sf = LoadSharedAssets9();
        Assert.NotNull(sf);
        var dictPath = Path.Combine(KspCorpus.InstallRoot!, "GameData", "Squad", "Localization", "dictionary.cfg");
        Assert.True(File.Exists(dictPath), "missing in the install: " + dictPath);

        var dictionary = LocalizationDictionary.Load(File.ReadAllText(dictPath));
        var catalogue = BiomeCatalogue.Build(sf);
        int total = 0, resolved = 0;
        foreach (var b in catalogue.Bindings)
            foreach (var a in b.Map.Attributes)
            {
                total++;
                if (dictionary.KeyExists("en-us", a.DisplayKey) && !string.IsNullOrWhiteSpace(dictionary.Lookup("en-us", a.DisplayKey)))
                    resolved++;
            }
        _out.WriteLine($"display keys resolved {resolved} of {total}");
        Assert.Equal(145, total);
        Assert.Equal(145, resolved);
    }

    // ---- synthetic: the shared texel mapping and the lookup ----

    private static BiomeMapData Checker(int width, int height)
    {
        // Attribute 0 = (10,0,0), 1 = (0,10,0), 2 = (0,0,10); the texel (x, y) takes attribute (x + y) % 3.
        var attrs = new[]
        {
            new BiomeAttribute("Alpha Zone", "#a", 10, 0, 0, 0),
            new BiomeAttribute("Beta", "#b", 0, 10, 0, 0),
            new BiomeAttribute("Gamma", "#c", 0, 0, 10, 0),
        };
        var payload = new byte[width * height * 3];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int a = (x + y) % 3;
                payload[(y * width + x) * 3 + a] = 10;
            }
        return new BiomeMapData("m", "m", 1, width, height, payload, attrs);
    }

    [Fact]
    public void Key_drops_spaces()
    {
        Assert.Equal("AlphaZone", Checker(4, 2).Attributes[0].Key);
    }

    [Fact]
    public void Same_texel_at_equal_resolution_and_halved_at_half_resolution()
    {
        var rng = new Random(210);
        for (int n = 0; n < 5000; n++)
        {
            double lat = (rng.NextDouble() - 0.5) * Math.PI;
            double lon = (rng.NextDouble() - 0.5) * 4 * Math.PI;
            var (fx, fy) = EquirectMap.NearestTexel(lat, lon, 4096, 2048);
            // The texel the elevation sampler's own (u, v) falls in, taken from the shared WrappedUv.
            var (u, v) = EquirectMap.WrappedUv(lat, lon);
            var (ex, ey) = (Math.Min((int)Math.Floor(u * 4096), 4095), Math.Min((int)Math.Floor(v * 2048), 2047));
            Assert.Equal((fx, fy), (ex, ey));
            var (hx, hy) = EquirectMap.NearestTexel(lat, lon, 2048, 1024);
            Assert.Equal(fx / 2, hx);
            Assert.Equal(fy / 2, hy);
        }
    }

    [Fact]
    public void Texel_index_matches_the_uv_the_elevation_sampler_uses()
    {
        var (u, v) = EquirectMap.WrappedUv(0.3, 1.2);
        var (x, y) = EquirectMap.NearestTexel(0.3, 1.2, 1000, 500);
        Assert.Equal((int)Math.Floor(u * 1000), x);
        Assert.Equal((int)Math.Floor(v * 500), y);
    }

    [Fact]
    public void Longitude_seam_wraps_and_poles_clamp()
    {
        const int w = 8, h = 4;
        // u = 0 and u = 1 are the same column; just either side of the seam are the last and first columns.
        Assert.Equal(0, EquirectMap.NearestTexel(0, 0, w, h).X);
        Assert.Equal(0, EquirectMap.NearestTexel(0, 2 * Math.PI, w, h).X);
        Assert.Equal(w - 1, EquirectMap.NearestTexel(0, -1e-9, w, h).X);
        Assert.Equal(0, EquirectMap.NearestTexel(0, 2 * Math.PI + 1e-9, w, h).X);
        // Beyond +/-180 degrees wraps around.
        Assert.Equal(EquirectMap.NearestTexel(0, 1.0, w, h).X, EquirectMap.NearestTexel(0, 1.0 + 4 * Math.PI, w, h).X);
        // Texel edges: u just under and over the boundary between columns 0 and 1.
        double edge = 2 * Math.PI / w;
        Assert.Equal(0, EquirectMap.NearestTexel(0, edge - 1e-9, w, h).X);
        Assert.Equal(1, EquirectMap.NearestTexel(0, edge + 1e-9, w, h).X);
        // Poles: first and last row; beyond a pole clamps.
        Assert.Equal(0, EquirectMap.NearestTexel(-Math.PI / 2, 0, w, h).Y);
        Assert.Equal(h - 1, EquirectMap.NearestTexel(Math.PI / 2, 0, w, h).Y);
        Assert.Equal(h - 1, EquirectMap.NearestTexel(2.0, 0, w, h).Y);
        Assert.Equal(0, EquirectMap.NearestTexel(-2.0, 0, w, h).Y);
    }

    [Fact]
    public void Lookup_returns_the_attribute_at_the_nearest_texel_and_none_without_a_map()
    {
        var map = Checker(8, 4);
        var catalogue = BiomeCatalogue.FromMaps(new[] { (5, "Body", map) });

        double lon = 2 * Math.PI * 3.5 / 8; // centre of column 3
        double lat = -Math.PI / 2 + Math.PI * 1.5 / 4; // centre of row 1
        var sample = catalogue.Lookup(5, lat, lon);
        Assert.NotNull(sample);
        Assert.Equal(map.Attributes[(3 + 1) % 3].Name, sample!.Value.Name);

        Assert.Null(catalogue.Lookup(11, lat, lon)); // a body without a map
        Assert.False(catalogue.TryGetMap(11, out _));
    }

    [Fact]
    public void Colour_match_is_exact_and_first_attribute_wins_on_a_duplicate()
    {
        var attrs = new[]
        {
            new BiomeAttribute("First", "#1", 1, 2, 3, 0),
            new BiomeAttribute("Second", "#2", 1, 2, 3, 0),
            new BiomeAttribute("Other", "#3", 1, 2, 4, 0),
        };
        var map = new BiomeMapData("m", "m", 1, 1, 1, new byte[] { 1, 2, 3 }, attrs);
        Assert.Equal(0, map.AttributeIndexOfRgb(1, 2, 3));
        Assert.Equal(2, map.AttributeIndexOfRgb(1, 2, 4));
        Assert.Equal(-1, map.AttributeIndexOfRgb(1, 2, 5));
        Assert.Equal(2, map.DistinctColourCount);
    }
}
