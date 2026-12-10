// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Scene;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 343: the biome blend lookup, the biome-to-surface table and the baked images, over hand-built maps (the install numbers are in the Sim tests).</summary>
public class BiomeBlend343Tests
{
    private static BiomeAttribute A(string name, byte r, byte g, byte b) => new(name, "#" + name, r, g, b, 0);

    // Two columns of biomes: the left half "Grasslands", the right half "Deserts" (the home body names, so the table has rules for them).
    private static BiomeMapData Halves(int width = 8, int height = 4)
    {
        var attrs = new[] { A("Grasslands", 10, 0, 0), A("Deserts", 0, 10, 0) };
        var payload = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                payload[(y * width + x) * 3 + (x < width / 2 ? 0 : 1)] = 10;
        return new BiomeMapData("m", "m", 1, width, height, payload, attrs);
    }

    [Fact]
    public void Texel_centre_is_that_biome_alone_and_border_splits_by_distance_with_weights_summing_to_one()
    {
        var map = Halves();
        // Texel (1, 1): u = 1.5 / 8, v = 1.5 / 4.
        var lon = (1.5 / 8.0) * 2 * Math.PI;
        var lat = (1.5 / 4.0 - 0.5) * Math.PI;
        var s = BiomeBlend.Sample(map, lat, lon)!.Value;
        Assert.Equal(1, s.Count);
        Assert.Equal(0, s.Dominant);
        Assert.Equal(1.0, s[0].Weight, 9);

        // On the border between x = 3 and x = 4 (u = 0.5): half and half; a quarter texel toward the left: 0.75 and 0.25.
        var mid = BiomeBlend.Sample(map, lat, 0.5 * 2 * Math.PI)!.Value;
        Assert.Equal(0.5, mid.WeightOf(0), 9);
        Assert.Equal(0.5, mid.WeightOf(1), 9);
        var left = BiomeBlend.Sample(map, lat, (0.5 - 0.25 / 8.0) * 2 * Math.PI)!.Value;
        Assert.Equal(0.75, left.WeightOf(0), 9);
        Assert.Equal(0.25, left.WeightOf(1), 9);
        Assert.Equal(0, left.Dominant);
        Assert.True(left[0].Weight >= left[1].Weight);
        var sum = 0.0;
        for (var i = 0; i < left.Count; i++) sum += left[i].Weight;
        Assert.Equal(1.0, sum, 9);
    }

    [Fact]
    public void Longitude_wraps_and_latitude_clamps()
    {
        var map = Halves();
        var lat = (1.5 / 4.0 - 0.5) * Math.PI;
        // The wrap seam (u = 0 = 1) is a border between x = 7 (deserts) and x = 0 (grasslands).
        var seam = BiomeBlend.Sample(map, lat, 0.0)!.Value;
        Assert.Equal(0.5, seam.WeightOf(0), 9);
        Assert.Equal(0.5, seam.WeightOf(1), 9);
        var again = BiomeBlend.Sample(map, lat, 2 * Math.PI)!.Value;
        Assert.Equal(0.5, again.WeightOf(0), 9);
        // The poles are clamped rows, not a wrap: at the pole a column of one biome stays that biome alone.
        var pole = BiomeBlend.Sample(map, Math.PI / 2, (1.5 / 8.0) * 2 * Math.PI)!.Value;
        Assert.Equal(1, pole.Count);
        Assert.Equal(0, pole.Dominant);
    }

    [Fact]
    public void Dominant_is_the_catalogue_nearest_texel_lookup()
    {
        var map = Halves(16, 8);
        var catalogue = BiomeCatalogue.FromMaps(new[] { (5, "Body", map) });
        var rng = new Random(343);
        for (var n = 0; n < 4000; n++)
        {
            var lat = (rng.NextDouble() - 0.5) * Math.PI;
            var lon = (rng.NextDouble() - 0.5) * 4 * Math.PI;
            var blend = catalogue.LookupBlend(5, lat, lon)!.Value;
            Assert.Equal(catalogue.Lookup(5, lat, lon)!.Value.AttributeIndex, blend.Dominant);
            Assert.True(blend.WeightOf(blend.Dominant) >= 0.25 - 1e-9);
        }
        Assert.Null(catalogue.LookupBlend(11, 0, 0));
    }

    [Fact]
    public void Surface_table_by_name()
    {
        var grass = BiomeSurfaceRules.Find(5, "Grasslands");
        var desert = BiomeSurfaceRules.Find(5, "Deserts");
        var ice = BiomeSurfaceRules.Find(5, "Ice Caps");
        Assert.True(grass.Grass > 0.9 && grass.Strength > 0.5);
        Assert.True(desert.Sand > 0.9);
        Assert.True(ice.Snow > 0.9);
        Assert.Equal(0.0, BiomeSurfaceRules.Find(5, "Water").Strength);
        // Home rules are not used on another body and the other way round.
        Assert.Equal(0.0, BiomeSurfaceRules.Find(6, "Grasslands").Strength);
        var low = BiomeSurfaceRules.Find(6, "Lowlands");
        var mid = BiomeSurfaceRules.Find(6, "Midlands");
        var high = BiomeSurfaceRules.Find(6, "Highlands");
        Assert.True(low.Tone < mid.Tone && mid.Tone < high.Tone);
        Assert.True(low.Crater < mid.Crater);
        Assert.True(BiomeSurfaceRules.Find(6, "Minor Craters").Crater > mid.Crater);
        Assert.True(BiomeSurfaceRules.Find(6, "Polar Lowlands").Tone < 1.0);
        Assert.True(BiomeSurfaceRules.Find(6, "Poles").Tone > 1.0);
        // A pole is ice on the bodies that have ice there and dust on the others.
        Assert.True(BiomeSurfaceRules.Find(8, "Poles").Snow > 0.5);
        Assert.Equal(0.0, BiomeSurfaceRules.Find(6, "Poles").Snow);
        // Case does not matter and an unknown name is neutral.
        Assert.Equal(low, BiomeSurfaceRules.Find(6, "lowlands"));
        Assert.Equal(BiomeSurface.Neutral, BiomeSurfaceRules.Find(6, "Zzz Unknown"));
        Assert.Equal(1.0, BiomeSurfaceRules.SoilScale(5));
        Assert.Equal(2.0, BiomeSurfaceRules.SoilScale(6));
    }

    [Fact]
    public void Baked_images_ramp_across_a_border_with_no_pixel_edge()
    {
        var map = Halves(64, 32);
        var images = BiomeSurfaceImages.Bake(map, 5, 64, 0.7);
        Assert.Equal((64, 32), (images.Width, images.Height));
        var y = 16;
        // The sand share (third family channel, premultiplied by the strength) rises from the grass side to the desert side.
        double Sand(int x) => images.Family[(y * 64 + x) * 4 + 2] / 255.0;
        double Strength(int x) => images.StrengthAt(x, y);
        Assert.True(Sand(8) < 0.01);
        Assert.True(Sand(56) > 0.7);
        for (var x = 1; x < 64; x++)
        {
            if (x is >= 26 and <= 38)
                Assert.True(Sand(x) >= Sand(x - 1) - 1e-3, $"x {x}");
            // No single step is more than 0.6 of the full jump (the GPU filter then ramps linearly between texel centres): a ramp over several texels, not a pixel edge.
            Assert.True(Math.Abs(Sand(x) - Sand(x - 1)) < 0.6 * Sand(56), $"x {x}");
        }
        Assert.True(Strength(8) > 0.8 && Strength(56) > 0.85);
        // The wrap seam (x = 63 to 0) is a border too: smooth, not a jump.
        Assert.True(Math.Abs(Sand(63) - Sand(0)) < 0.6 * Sand(56));
        Assert.True(Math.Abs(Sand(63) - Sand(62)) < 0.6 * Sand(56));
        // The ramp is at least three texels wide: the texels two either side of the border are neither side's value.
        Assert.True(Sand(30) > 0.004 * Sand(56) && Sand(30) < 0.35 * Sand(56) && Sand(33) > 0.65 * Sand(56) && Sand(33) < 0.996 * Sand(56));
    }

    [Fact]
    public void Baked_neutral_map_is_uniform_and_a_wide_map_is_averaged_down()
    {
        var attrs = new[] { A("Zzz", 7, 7, 7) };
        var payload = new byte[16 * 8 * 3];
        for (var i = 0; i < payload.Length; i++) payload[i] = 7;
        var map = new BiomeMapData("m", "m", 1, 16, 8, payload, attrs);
        var images = BiomeSurfaceImages.Bake(map, 6, 8, 0.7);
        Assert.Equal((8, 4), (images.Width, images.Height)); // 16 wide, capped at 8: averaged down by two
        for (var y = 0; y < images.Height; y++)
            for (var x = 0; x < images.Width; x++)
            {
                Assert.Equal(0.0, images.StrengthAt(x, y));
                Assert.Equal(1.0, images.ToneAt(x, y), 2);
            }
    }
}
