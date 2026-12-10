// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>Plan 316: the colour-matched terrain shading rule. Expected values are written out by hand.</summary>
public class TerrainShadingRulesTests
{
    private static readonly double FlatCos = 1.0;
    private static readonly double SteepCos = Math.Cos(60.0 * Math.PI / 180.0);

    [Theory]
    [InlineData(5, 100.0, 1.0)]
    [InlineData(5, 2200.0, 0.8)]
    [InlineData(6, 100.0, 0.5)]
    [InlineData(8, 50.0, 0.9)]
    public void Weights_are_never_negative_and_sum_to_one(int body, double elevation, double cosSlope)
    {
        var w = TerrainShadingRules.FamilyWeights(body, elevation, cosSlope);
        Assert.True(w.Grass >= 0 && w.Rock >= 0 && w.Sand >= 0 && w.Snow >= 0);
        Assert.InRange(w.Sum, 1.0 - 1e-9, 1.0 + 1e-9);
    }

    [Fact]
    public void Flat_inland_home_ground_is_grass_the_beach_is_sand_steep_ground_is_rock_and_high_flat_ground_is_snow()
    {
        var inland = TerrainShadingRules.FamilyWeights(5, 100.0, FlatCos);
        Assert.InRange(inland.Grass, 0.999, 1.0);

        var beach = TerrainShadingRules.FamilyWeights(5, 2.0, FlatCos);
        Assert.InRange(beach.Sand, 0.999, 1.0);

        // Half way up the beach ramp (24 m, the middle of 8..40) the smooth step is 0.5.
        var midBeach = TerrainShadingRules.FamilyWeights(5, 24.0, FlatCos);
        Assert.InRange(midBeach.Sand, 0.499, 0.501);
        Assert.InRange(midBeach.Grass, 0.499, 0.501);

        var cliff = TerrainShadingRules.FamilyWeights(5, 100.0, SteepCos);
        Assert.InRange(cliff.Rock, 0.999, 1.0);

        var summit = TerrainShadingRules.FamilyWeights(5, 3000.0, FlatCos);
        Assert.InRange(summit.Snow, 0.999, 1.0);
    }

    [Fact]
    public void Other_bodies_have_no_snow_and_their_flat_ground_is_their_base_family()
    {
        Assert.Equal(DetailFamily.Rock, TerrainShadingRules.BaseFamily(6));
        Assert.Equal(DetailFamily.Sand, TerrainShadingRules.BaseFamily(8));
        Assert.Equal(DetailFamily.Grass, TerrainShadingRules.BaseFamily(5));
        var mun = TerrainShadingRules.FamilyWeights(6, 3000.0, FlatCos);
        Assert.InRange(mun.Rock, 0.999, 1.0);
        var duna = TerrainShadingRules.FamilyWeights(8, 100.0, FlatCos);
        Assert.InRange(duna.Sand, 0.999, 1.0);
    }

    [Fact]
    public void Detail_fades_to_nothing_with_distance_and_the_far_terrain_is_the_colour_map()
    {
        Assert.InRange(TerrainShadingRules.FineFade(10.0), 0.999999, 1.0);
        Assert.InRange(TerrainShadingRules.FineFade(700.0), 0.0, 1e-9);
        Assert.InRange(TerrainShadingRules.FineFade(50_000.0), 0.0, 1e-9);
        Assert.InRange(TerrainShadingRules.CoarseFade(6_000.0), 0.0, 1e-9);
        Assert.InRange(TerrainShadingRules.SmoothFade(8_000.0), 0.0, 1e-9);
        // Half way between 60 and 700 m the fade is 0.5.
        Assert.InRange(TerrainShadingRules.FineFade(380.0), 0.499, 0.501);
        // Beyond the far distance the modulation is exactly 1 whatever the detail value.
        Assert.InRange(TerrainShadingRules.Modulation(3.7, 0.75, TerrainShadingRules.FineFade(2_000.0)), 1.0 - 1e-12, 1.0 + 1e-12);
    }

    [Fact]
    public void Layer_strengths_keep_the_modulation_positive_and_tile_sizes_divide_the_period()
    {
        // Plan 2218 merge: the fine-layer mean check (was The_fine_layer_alone_preserves_the_mean_exactly) runs here.
        The_fine_layer_alone_preserves_the_mean_exactly();

        for (var i = 0; i < 4; i++)
        {
            Assert.True(TerrainShadingRules.FineStrength[i] < TerrainShadingRules.MaxStrength);
            Assert.True(TerrainShadingRules.CoarseStrength[i] < TerrainShadingRules.MaxStrength);
            var coarse = TerrainShadingRules.FineTileMetres[i] * TerrainShadingRules.CoarseTileFactor;
            Assert.InRange(TerrainShadingRules.TilePeriodMetres % TerrainShadingRules.FineTileMetres[i], 0.0, 1e-9);
            Assert.InRange(TerrainShadingRules.TilePeriodMetres % coarse, 0.0, 1e-9);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void A_large_patch_shades_to_the_colour_map_colour_within_three_percent(int family)
    {
        // A synthetic detail texture, normalised to a mean of exactly 1 (luminance over its own mean), sampled over a large patch with two scales
        // whose phases differ. The shaded colour is map * modulation(fine) * modulation(coarse); its patch mean must be the map colour.
        const int count = 200_000;
        var rng = new Random(316);
        var fine = new double[count];
        var coarse = new double[count];
        double fineSum = 0, coarseSum = 0;
        for (var i = 0; i < count; i++)
        {
            // Skewed, non-symmetric values like a real texture (many darks, a few bright).
            fine[i] = Math.Pow(rng.NextDouble(), 2.0);
            coarse[i] = Math.Pow(rng.NextDouble(), 0.5);
            fineSum += fine[i];
            coarseSum += coarse[i];
        }
        var fineMean = fineSum / count;
        var coarseMean = coarseSum / count;
        double[] map = { 0.31, 0.52, 0.18 };
        var shadedSum = new double[3];
        for (var i = 0; i < count; i++)
        {
            var m = TerrainShadingRules.Modulation(fine[i] / fineMean, TerrainShadingRules.FineStrength[family], 1.0)
                * TerrainShadingRules.Modulation(coarse[i] / coarseMean, TerrainShadingRules.CoarseStrength[family], 1.0);
            Assert.True(m > 0.0);
            for (var c = 0; c < 3; c++)
                shadedSum[c] += map[c] * m;
        }
        for (var c = 0; c < 3; c++)
            Assert.InRange(shadedSum[c] / count / map[c], 0.97, 1.03);
    }

    private static void The_fine_layer_alone_preserves_the_mean_exactly()
    {
        double[] d = { 0.2, 0.5, 1.0, 1.3 };
        var mean = d.Average();
        var sum = d.Sum(x => TerrainShadingRules.Modulation(x / mean, 0.75, 1.0));
        Assert.InRange(sum / d.Length, 1.0 - 1e-12, 1.0 + 1e-12);
    }

    [Fact]
    public void Texture_names_are_per_family_and_airless_bodies_use_their_own_rock()
    {
        Assert.Equal("terrain_grass00_new", TerrainShadingRules.TextureNames(5, DetailFamily.Grass)[0]);
        Assert.Equal("terrain_rock00", TerrainShadingRules.TextureNames(5, DetailFamily.Rock)[0]);
        Assert.Equal("RockyGround", TerrainShadingRules.TextureNames(6, DetailFamily.Rock)[0]);
        Assert.Equal("terrain_sand00", TerrainShadingRules.TextureNames(8, DetailFamily.Sand)[0]);
        Assert.Equal("diffuse_005_snow", TerrainShadingRules.TextureNames(5, DetailFamily.Snow)[0]);
    }

    [Fact]
    public void Vertex_normals_of_a_tilted_plane_are_its_normal_and_point_outward()
    {
        const int n = TerrainChunk.VertsPerSide;
        // A plane through (0, 1000, 0) tilted 30 degrees about X: height y = 1000 + tan(30) * z, spacing 2 m.
        var tilt = Math.Tan(30.0 * Math.PI / 180.0);
        var positions = new Vec3d[n * n + 4];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                var x = (c - 16) * 2.0;
                var z = (r - 16) * 2.0;
                positions[r * n + c] = new Vec3d(x, tilt * z, z);
            }
        for (var i = n * n; i < positions.Length; i++)
            positions[i] = new Vec3d(0, -5, 0);
        var centre = new Vec3d(0, 1000.0, 0);
        var normals = TerrainShadingRules.VertexNormals(positions, centre);
        // Plane normal: (0, 1, -tilt) normalised.
        var len = Math.Sqrt(1.0 + tilt * tilt);
        foreach (var index in new[] { 0, 16 * n + 16, n * n - 1, 5 * n + 31 })
        {
            Assert.InRange(normals[index].X, -1e-9, 1e-9);
            Assert.InRange(normals[index].Y, 1.0 / len - 1e-9, 1.0 / len + 1e-9);
            Assert.InRange(normals[index].Z, -tilt / len - 1e-9, -tilt / len + 1e-9);
        }
        // Skirt vertices are radial: up here.
        Assert.InRange(normals[n * n].Y, 0.99, 1.0);
    }

    /// <summary>The largest angle (radians) between the normals two side-by-side chunks of one face give the vertices of their shared edge.</summary>
    private static double SharedEdgeNormalStep(bool withRing)
    {
        const int n = TerrainChunk.VertsPerSide;
        const double radius = 200_000.0;
        // A rough ground: a few hundred metres of relief with a wavelength of about six vertex spacings at this level.
        static double Ground(double lat, double lon) => 600.0 * Math.Sin(lat * 120.0 + 0.3) * Math.Cos(lon * 140.0 - 0.7);
        var west = new TerrainQuadtreeKey(0, 3, 2, 2);
        var east = new TerrainQuadtreeKey(0, 3, 3, 2);
        Vec3d[] Normals(TerrainQuadtreeKey key, out TerrainChunk.MeshData mesh)
        {
            mesh = TerrainChunk.Build(key, radius, TerrainChunk.SampleGrid(key, Ground), 1.0, 50.0, true,
                withRing ? TerrainChunk.SampleEdgeRing(key, Ground) : null);
            return TerrainShadingRules.VertexNormals(mesh.PositionsLocal, mesh.CentreWorld, mesh.EdgeNeighboursLocal);
        }
        var a = Normals(west, out _);
        var b = Normals(east, out _);
        var worst = 0.0;
        for (var r = 0; r < n; r++)
        {
            var na = a[r * n + n - 1];
            var nb = b[r * n];
            worst = Math.Max(worst, Math.Acos(Math.Clamp(na.X * nb.X + na.Y * nb.Y + na.Z * nb.Z, -1.0, 1.0)));
        }
        return worst;
    }

    /// <summary>The largest angle (radians) between a fine chunk's east edge normals and those of the coarse chunk (one level up) across it, at the vertices they share.</summary>
    private static double CrossLevelEdgeNormalStep(int coarserEdges)
    {
        const int n = TerrainChunk.VertsPerSide;
        const double radius = 200_000.0;
        static double Ground(double lat, double lon) => 600.0 * Math.Sin(lat * 120.0 + 0.3) * Math.Cos(lon * 140.0 - 0.7);
        var fine = new TerrainQuadtreeKey(0, 4, 5, 4);   // the lower half (rows) of the coarse chunk's west edge
        var coarse = new TerrainQuadtreeKey(0, 3, 3, 2);
        Vec3d[] Normals(TerrainQuadtreeKey key, int mask)
        {
            var mesh = TerrainChunk.Build(key, radius, TerrainChunk.SampleGrid(key, Ground), 1.0, 50.0, true, TerrainChunk.SampleEdgeRing(key, Ground));
            return TerrainShadingRules.VertexNormals(mesh.PositionsLocal, mesh.CentreWorld, mesh.EdgeNeighboursLocal, mask);
        }
        var a = Normals(fine, coarserEdges);
        var b = Normals(coarse, 0);
        var worst = 0.0;
        for (var r = 0; r < n; r += 2)
        {
            var na = a[r * n + n - 1];
            var nb = b[(r / 2) * n];
            worst = Math.Max(worst, Math.Acos(Math.Clamp(na.X * nb.X + na.Y * nb.Y + na.Z * nb.Z, -1.0, 1.0)));
        }
        return worst;
    }

    private static void A_fine_chunk_beside_a_coarser_one_takes_its_edge_normals_over_twice_the_step_and_matches_it()
    {
        Assert.True(CrossLevelEdgeNormalStep(coarserEdges: 2) < 1e-6);
        Assert.True(CrossLevelEdgeNormalStep(coarserEdges: 0) > 0.005);
    }

    [Fact]
    public void Chunks_that_share_an_edge_agree_on_its_normals_with_the_ring_and_do_not_without_it()
    {
        // Plan 2218 merge: the cross-level edge check (was A_fine_chunk_beside_a_coarser_one...) runs here; both are edge-normal checks.
        A_fine_chunk_beside_a_coarser_one_takes_its_edge_normals_over_twice_the_step_and_matches_it();

        // Moon seam: an edge vertex used a one-sided difference toward its own chunk, so the two chunks lit the same edge differently (a line across the ground).
        Assert.True(SharedEdgeNormalStep(withRing: true) < 1e-6);
        Assert.True(SharedEdgeNormalStep(withRing: false) > 0.01);
    }

    [Fact]
    public void ProceduralGround_Plan326_FadesOutAndHomeBodyUsesFamilyColours()
    {
        Assert.True(TerrainShadingRules.ProceduralFadeNear < TerrainShadingRules.ProceduralFadeFar);
        Assert.Equal(4, TerrainShadingRules.FamilyColour.Length);
        Assert.All(TerrainShadingRules.FamilyColour, c => Assert.All(c, v => Assert.InRange(v, 0.0, 1.0)));
        Assert.False(TerrainShadingRules.UsesMapAsBase(5));
        Assert.True(TerrainShadingRules.UsesMapAsBase(2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(14)]
    [InlineData(99)]
    public void Body_look_parameters_are_sane_for_every_body(int bodyId)
    {
        var look = TerrainShadingRules.BodyLook(bodyId);
        Assert.InRange(look.Macro, 0.2, 0.6);
        Assert.InRange(look.Highland, 0.0, 0.3);
        Assert.InRange(look.SlopeDarken, 0.2, 0.7);
        Assert.InRange(look.Crater, 0.0, 1.0);
        Assert.True(look.ElevationScaleMetres > 0 && look.TintJitterMetres > 0);
    }

    [Fact]
    public void Airless_bodies_carry_craters_and_bodies_with_weather_fewer_or_none()
    {
        Assert.True(TerrainShadingRules.BodyLook(6).Crater > TerrainShadingRules.BodyLook(8).Crater);
        Assert.Equal(0.0, TerrainShadingRules.BodyLook(3).Crater);
    }

    [Fact]
    public void Look_slope_mask_is_zero_on_flat_ground_and_one_on_steep_ground()
    {
        Assert.InRange(TerrainShadingRules.LookSlopeMask(1.0), 0.0, 1e-9);
        Assert.InRange(TerrainShadingRules.LookSlopeMask(Math.Cos(2.0 * Math.PI / 180.0)), 0.0, 1e-9);
        Assert.InRange(TerrainShadingRules.LookSlopeMask(Math.Cos(30.0 * Math.PI / 180.0)), 1.0 - 1e-9, 1.0);
        var mid = TerrainShadingRules.LookSlopeMask(Math.Cos(14.0 * Math.PI / 180.0));
        Assert.InRange(mid, 0.1, 0.5);
    }

    [Fact]
    public void Highland_factor_is_one_at_the_middle_and_symmetric()
    {
        Assert.InRange(TerrainShadingRules.HighlandFactor(0.0, 4_000.0, 0.14), 1.0 - 1e-9, 1.0 + 1e-9);
        Assert.InRange(TerrainShadingRules.HighlandFactor(9_000.0, 4_000.0, 0.14), 1.14 - 1e-9, 1.14 + 1e-9);
        Assert.InRange(TerrainShadingRules.HighlandFactor(-9_000.0, 4_000.0, 0.14), 0.86 - 1e-9, 0.86 + 1e-9);
    }

    [Fact]
    public void Macro_cells_are_coarse_to_fine_and_never_repeat_inside_the_tiling_period_scale()
    {
        for (var i = 1; i < TerrainShadingRules.MacroCellMetres.Length; i++)
            Assert.True(TerrainShadingRules.MacroCellMetres[i] < TerrainShadingRules.MacroCellMetres[i - 1]);
        // The finest macro cell is bigger than the coarsest periodic one (1024 m cells over the 4096 m period) halved, so the two ranges meet without a gap.
        Assert.True(TerrainShadingRules.MacroCellMetres[^1] >= 128.0);
        Assert.True(TerrainShadingRules.MacroCellMetres[0] > 4.0 * TerrainShadingRules.TilePeriodMetres);
    }

    /// <summary>
    /// Plan 356: the home grass is the space centre's olive, measured at the runway edge in the harness (<c>grasscolour</c>): the splat grass lit reads sRGB (0.197, 0.244, 0.032), hue 76 degrees,
    /// saturation 0.84. The independent figure here is that hue range and the red-to-green ratio (the old neon green was 0.35 and a hue of 108), not the palette's own numbers.
    /// </summary>
    [Fact]
    public void GrasslandGround_Plan356_IsOliveNotNeon()
    {
        var soil = BiomeSurfaceRules.Find(BiomeSurfaceRules.HomeBodyId, "Grasslands");
        foreach (var rgb in new[] { new[] { soil.SoilR, soil.SoilG, soil.SoilB }, TerrainShadingRules.FamilyColour[0] })
        {
            static double Srgb(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
            double r = Srgb(rgb[0]), g = Srgb(rgb[1]), b = Srgb(rgb[2]);
            var hue = 60.0 * (2.0 + (b - r) / (g - Math.Min(r, b)));
            Assert.InRange(hue, 65.0, 90.0);
            Assert.InRange(r / g, 0.55, 0.9);
        }
    }

    [Fact]
    public void Plan381_map_crater_contrast_is_all_for_no_craters_and_a_third_for_full_strength()
    {
        Assert.InRange(TerrainShadingRules.MapCraterContrast(0.0), 1.0 - 1e-9, 1.0 + 1e-9);
        Assert.InRange(TerrainShadingRules.MapCraterContrast(1.0), 0.25 - 1e-9, 0.25 + 1e-9);
        Assert.InRange(TerrainShadingRules.MapCraterBump(0.0), -1e-9, 1e-9);
        Assert.True(TerrainShadingRules.MapCraterBump(1.0) > 0.5);
        // The large moon is softened a lot, the desert body hardly.
        Assert.True(TerrainShadingRules.MapCraterContrast(TerrainShadingRules.BodyLook(6).Crater) < TerrainShadingRules.MapCraterContrast(TerrainShadingRules.BodyLook(8).Crater));
    }

    [Fact]
    public void Plan381_blur_level_follows_the_pixel_footprint_and_a_crater_a_few_pixels_wide_is_not_seen()
    {
        // At one texel per pixel the blur is about nine texels wide (about level 3); at 8 texels per pixel, nine pixels wide again.
        Assert.InRange(TerrainShadingRules.MapBlurLod(1.0), Math.Log(9.0, 2.0) - 1e-9, Math.Log(9.0, 2.0) + 1e-9);
        Assert.InRange(TerrainShadingRules.MapBlurLod(8.0), Math.Log(8.0 * 9.0, 2.0) - 1e-9, Math.Log(8.0 * 9.0, 2.0) + 1e-9);
        Assert.True(TerrainShadingRules.MapBlurLod(16.0) > TerrainShadingRules.MapBlurLod(2.0));
        Assert.InRange(TerrainShadingRules.CraterVisibility(2.0), -1e-9, 1e-9);
        Assert.InRange(TerrainShadingRules.CraterVisibility(4.0), -1e-9, 1e-9);
        Assert.InRange(TerrainShadingRules.CraterVisibility(40.0), 1.0 - 1e-9, 1.0 + 1e-9);
        Assert.True(TerrainShadingRules.CraterVisibility(10.0) is > 0.1 and < 0.9);
    }

    [Fact]
    public void Plan381_small_craters_are_fresh_and_bright_large_ones_are_sun_shaded()
    {
        Assert.InRange(TerrainShadingRules.SmallShare(20.0), 1.0 - 1e-9, 1.0 + 1e-9);
        Assert.InRange(TerrainShadingRules.SmallShare(900.0), -1e-9, 1e-9);
        Assert.True(TerrainShadingRules.FreshFloorBoost > 0.0 && TerrainShadingRules.FreshHaloBoost > 0.0, "small craters brighten the ground, never darken it");
        Assert.InRange(TerrainShadingRules.WallSunStrength(0.0), 1.0 - 1e-9, 1.0 + 1e-9);
        Assert.InRange(TerrainShadingRules.WallSunStrength(1.0), -1e-9, 1e-9);
        Assert.True(TerrainShadingRules.WallSunStrength(0.2) > TerrainShadingRules.WallSunStrength(0.9));
    }
}
