// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the plan 006 §5 sim-facing elevation query. Uses BuildFromBindings to construct
/// SceneMapAssetData/HeightBinding directly (both have public constructors) rather than a full
/// SerializedFile — the container-level plumbing is BodyHeightMapCatalogTests's job, not this
/// class's; these tests target the sampling math (indexing, wrap, clamp, summing) in isolation.
/// </summary>
public class BodyElevationSamplerTests
{
    private static HeightBinding MakeBinding(string name, int width, int height, byte[] payload, double a, double b)
    {
        var map = new SceneMapAssetData(name, name, width, height, 1, payload);
        return new HeightBinding(map, a, b);
    }

    /// <summary>
    /// Inverse of SampleOne's own fractional-coordinate conversion (fx = u*width - 0.5, v =
    /// v*height - 0.5, where u = lon/2pi + 0.5 and v = 0.5 + lat/pi — matching
    /// Quadsphere.EquirectUv / SampleOne), so a test can ask "what lat/lon lands
    /// exactly at this fractional texel position".
    /// </summary>
    private static (double lat, double lon) LatLonFromTexelCoord(int width, int height, double fx, double fy)
    {
        double u = (fx + 0.5) / width;
        double v = (fy + 0.5) / height;
        double lon = (u - 0.5) * 2.0 * Math.PI;
        double lat = (v - 0.5) * Math.PI;
        return (lat, lon);
    }

    [Fact]
    public void Body_without_a_binding_returns_false()
    {
        var sampler = BodyElevationSampler.BuildFromBindings(Array.Empty<HeightBinding>());

        // Body id 4 = Gilly, which has no _Height instance (docs/14 §7.14.5).
        Assert.False(sampler.TryGetElevationMetres(4, 0, 0, out var elevation));
        Assert.Equal(0.0, elevation);
        // Kerbin (body id 5) is in the table, but no matching binding was supplied.
        Assert.False(sampler.TryGetElevationMetres(5, 0, 0, out _));
    }

    // SingleInstanceBody_SamplesCentreTexel used to live here: it asserted an exact
    // nearest-neighbour texel value at the sample point, which no longer holds now that
    // SampleOne blends a 4x4 neighbourhood (plan 008). Its indexing/wrap intent is now covered
    // by ConstantFieldMap_ReturnsSameValueAtEveryPoint and AntimeridianWrap_BlendsAcrossSeam
    // below, so it was deleted rather than patched with a hand-computed bicubic constant.

    // Plan 059 interim: a sea-level correction is added to that map's elevations only, and only
    // when the host sets one (the formula itself stays byte/255·A + B).
    [Fact]
    public void SeaLevelCorrection_AddsToThatMapOnly_WhenSet()
    {
        const int size = 8;
        var payload = new byte[size * size];
        Array.Fill(payload, (byte)200);
        var sampler = BodyElevationSampler.BuildFromBindings(new[] { MakeBinding("kerbin_height_new", size, size, payload, 1000.0, 50.0) });

        Assert.True(sampler.TryGetElevationMetres(5, 0.1, 0.2, out var before));
        sampler.SetSeaLevelCorrection("some_other_map", 999);
        Assert.True(sampler.TryGetElevationMetres(5, 0.1, 0.2, out var unaffected));
        sampler.SetSeaLevelCorrection("kerbin_height_new", 225.5);
        Assert.True(sampler.TryGetElevationMetres(5, 0.1, 0.2, out var after));

        Assert.Equal(before, unaffected, 9);
        Assert.Equal(before + 225.5, after, 9);
    }

    [Fact]
    public void ConstantFieldMap_ReturnsSameValueAtEveryPoint()
    {
        // 8x8 so there's a real multi-tap neighbourhood (not the degenerate 1x1 case) — every
        // texel is the same value, so partition-of-unity (weights always sum to 1) guarantees
        // the filter can't perturb it, no matter where or how the 4x4 taps land.
        const int size = 8;
        const byte texelValue = 200;
        const double a = 1000.0;
        const double b = 50.0;

        var payload = new byte[size * size];
        Array.Fill(payload, texelValue);
        var binding = MakeBinding("kerbin_height_new", size, size, payload, a, b);
        var sampler = BodyElevationSampler.BuildFromBindings(new[] { binding });

        double expected = texelValue / 255.0 * a + b;

        // Scattered lat/lon points, including some past the poles (clamp) and near the seam
        // (wrap) — a constant field must come back exactly the same everywhere regardless.
        (double lat, double lon)[] points =
        {
            (0.0, 0.0),
            (0.3, 1.0),
            (-0.5, -2.0),
            (0.7, 3.0),
            (-1.2, -3.0),
        };

        foreach (var (lat, lon) in points)
        {
            Assert.True(sampler.TryGetElevationMetres(5, lat, lon, out var elevation));
            Assert.Equal(expected, elevation, 6);
        }
    }

    [Fact]
    public void NoRinging_SpikeNeverOvershootsBackgroundOrSpikeValue()
    {
        // 8x8 background of 50 with a single spike texel of 200 at (row 4, col 4). Because the
        // B=1/C=0 kernel's weights are always >= 0 and always sum to 1 (MitchellNetravaliFilterTests),
        // any sampled value is a convex combination of the texels it touches — and every texel
        // here is either 50 or 200 — so the result can never fall outside [50, 200] once scaled.
        // A naive/incorrect bicubic implementation (e.g. mismatched sign somewhere) could easily
        // overshoot past the spike; the true kernel cannot.
        const int size = 8;
        const int spikeRow = 4;
        const int spikeCol = 4;
        const byte background = 50;
        const byte spike = 200;
        const double a = 1000.0;
        const double b = 0.0; // zero B, positive A: ordering background < spike is unambiguous.

        var payload = new byte[size * size];
        Array.Fill(payload, background);
        payload[spikeRow * size + spikeCol] = spike;
        var binding = MakeBinding("kerbin_height_new", size, size, payload, a, b);
        var sampler = BodyElevationSampler.BuildFromBindings(new[] { binding });

        double backgroundElevation = background / 255.0 * a + b;
        double spikeElevation = spike / 255.0 * a + b;

        // Fractional texel coordinates scattered around and on the spike, so its kernel support
        // (radius 2 texels) is actually exercised, plus one point far away that should come back
        // as pure background.
        (double fx, double fy)[] texelCoords =
        {
            (4.0, 4.0),
            (3.5, 4.0),
            (4.5, 3.5),
            (3.25, 4.75),
            (4.9, 3.1),
            (0.0, 0.0),
        };

        foreach (var (fx, fy) in texelCoords)
        {
            var (lat, lon) = LatLonFromTexelCoord(size, size, fx, fy);
            Assert.True(sampler.TryGetElevationMetres(5, lat, lon, out var elevation));
            Assert.InRange(elevation, backgroundElevation - 1e-6, spikeElevation + 1e-6);
        }
    }

    [Fact]
    public void AntimeridianWrap_BlendsAcrossSeamRatherThanJumping()
    {
        // 8 wide x 4 tall: column 0 is a clearly distinct value from the last column (7), with a
        // shared middle value everywhere else so only the seam-adjacent taps matter. Sampling at
        // longitudes just inside +pi and just inside -pi are, in real terms, almost the same
        // physical point (they straddle the wrap seam) and should therefore blend to nearly the
        // same result — this specifically exercises SampleOne's per-tap wrap (each of the four
        // x-taps wraps independently), not just the sample's own single wrapped u.
        const int width = 8;
        const int height = 4;
        var row = new byte[] { 255, 128, 128, 128, 128, 128, 128, 0 };
        var payload = new byte[width * height];
        for (int r = 0; r < height; r++)
            Array.Copy(row, 0, payload, r * width, width);

        var binding = MakeBinding("kerbin_height_new", width, height, payload, a: 1000.0, b: 0.0);
        var sampler = BodyElevationSampler.BuildFromBindings(new[] { binding });

        double justInsidePositivePi = Math.PI - 0.001;
        double justInsideNegativePi = -Math.PI + 0.001;

        Assert.True(sampler.TryGetElevationMetres(5, 0.0, justInsidePositivePi, out var atPositiveSide));
        Assert.True(sampler.TryGetElevationMetres(5, 0.0, justInsideNegativePi, out var atNegativeSide));

        // The two queries land on opposite sides of the same seam and pull from the same four
        // wrapped columns (6, 7, 0, 1) with only slightly different weights, so they should be
        // close — nowhere near the ~1000-unit jump a broken (non-per-tap) wrap would produce.
        Assert.True(Math.Abs(atPositiveSide - atNegativeSide) < 10.0,
            $"expected near-continuity across the seam, got {atPositiveSide} vs {atNegativeSide}");
    }

    [Fact]
    public void LatitudeClampsRatherThanWraps()
    {
        var payload = new byte[] { 1, 2, 3, 4 }; // 2x2
        var binding = MakeBinding("moho_height", 2, 2, payload, a: 100.0, b: 0.0);
        var sampler = BodyElevationSampler.BuildFromBindings(new[] { binding });

        // Latitudes beyond the valid range should clamp to the pole row, not throw or wrap.
        Assert.True(sampler.TryGetElevationMetres(2, Math.PI, 0, out var beyondNorthPole));
        Assert.True(sampler.TryGetElevationMetres(2, -Math.PI, 0, out var beyondSouthPole));
        Assert.True(double.IsFinite(beyondNorthPole));
        Assert.True(double.IsFinite(beyondSouthPole));
    }

    [Fact]
    public void VallStyleTwoInstances_SumBothMaps_OneMissingUsesOnlyTheOther()
    {
        // docs/14 §7.14.5: Vall (body id 13) carries two _Height instances.
        var map1 = MakeBinding("icemoon_mountains", 1, 1, new byte[] { 255 }, a: 2000.0, b: 0.0);
        var map2 = MakeBinding("genericoffset", 1, 1, new byte[] { 255 }, a: 1000.0, b: 0.0);
        var both = BodyElevationSampler.BuildFromBindings(new[] { map1, map2 });

        Assert.True(both.TryGetElevationMetres(13, 0, 0, out var elevation));
        // Both maps are 1x1 (texel=255 -> texel/255=1.0 exactly), so the sum is A1 + A2.
        Assert.Equal(2000.0 + 1000.0, elevation, 6);

        // Only one of Vall's two maps resolved: the sampler still reports a value from the one it has.
        var one = BodyElevationSampler.BuildFromBindings(new[] { map1 });
        Assert.True(one.TryGetElevationMetres(13, 0, 0, out var single));
        Assert.Equal(2000.0, single, 6);
    }

    [Fact]
    public void NonElevationBytesPerTexel_IsSkipped()
    {
        // A colour map (bpp 3) bound under an elevation map's name shouldn't happen in the real
        // corpus, but the sampler must not misinterpret it as elevation data if it did.
        var colourMap = new SceneMapAssetData("kerbin_height_new", "kerbin_height_new", 1, 1,
            bytesPerTexel: 3, new byte[] { 10, 20, 30 });
        var binding = new HeightBinding(colourMap, 1000.0, 0.0);
        var sampler = BodyElevationSampler.BuildFromBindings(new[] { binding });

        Assert.False(sampler.TryGetElevationMetres(5, 0, 0, out _));
    }

    // Corpus centre for elevation-convention (lat 0, lon 0): geodetic lon = 90 deg - elevation lon = 90 deg,
    // and the corpus vector is y-polar (docs/17 section 3.2), so the centre is (0, 0, R).
    private const float R = 600_000f;

    private static LaunchSiteDecalBinding MakeDecal(byte byte0, int size, double discRadius, DecalCombine? combine)
    {
        var payload = new byte[size * size * 2];
        for (int i = 0; i < payload.Length; i += 2)
            payload[i] = byte0;
        var map = new SceneMapAssetData("ksc_decal_heightMap", "ksc_decal_heightMap",
            size, size, bytesPerTexel: 2, payload);
        return new LaunchSiteDecalBinding(LaunchSiteDecalCatalog.HomeBodyId, map, discRadius,
            0, 0, R, 0, 0, 0, combine);
    }

    private static HeightBinding FlatGlobal(byte value) =>
        MakeBinding("kerbin_height_new", 8, 8, Enumerable.Repeat(value, 64).ToArray(), a: 1000.0, b: 50.0);

    [Fact]
    public void Decal_byte0_sets_the_blend_236_plateau_255_none_246_linear()
    {
        var without = BodyElevationSampler.BuildFromBindings(new[] { FlatGlobal(100) });
        Assert.True(without.TryGetElevationMetres(5, 0, 0, out var g));

        // byte 0 = 236: fully the plateau.
        var full = MakeDecal(236, 64, 10_000, new DecalCombine(0, false, PlateauMetres: 70.0));
        var sampler = BodyElevationSampler.BuildFromBindings(new[] { FlatGlobal(100) }, new[] { full });
        Assert.True(sampler.TryGetElevationMetres(5, 0, 0, out var inside));
        Assert.Equal(70.0, inside, 6);

        // byte 0 = 255: the global elevation is left alone.
        var none = MakeDecal(255, 64, 10_000, new DecalCombine(0, false, PlateauMetres: 70.0));
        var untouched = BodyElevationSampler.BuildFromBindings(new[] { FlatGlobal(100) }, new[] { none });
        Assert.True(untouched.TryGetElevationMetres(5, 0, 0, out var e255));
        Assert.Equal(g, e255, 9);

        // byte 0 = 246 gives alpha = 9/19: the blend is linear in byte 0.
        var part = MakeDecal(246, 64, 10_000, new DecalCombine(0, false, PlateauMetres: 70.0));
        var partial = BodyElevationSampler.BuildFromBindings(new[] { FlatGlobal(100) }, new[] { part });
        Assert.True(partial.TryGetElevationMetres(5, 0, 0, out var e246));
        Assert.Equal(g + 9.0 / 19.0 * (70.0 - g), e246, 4); // the weight is held as float32 since plan 337
    }

    [Fact]
    public void Decal_outside_the_disc_or_without_a_combine_changes_nothing()
    {
        var withCombine = MakeDecal(236, 64, 5_000, new DecalCombine(0, false, PlateauMetres: 70.0));
        var noCombine = MakeDecal(236, 64, 10_000, combine: null);
        var a = BodyElevationSampler.BuildFromBindings(new[] { FlatGlobal(80) }, new[] { withCombine });
        var b = BodyElevationSampler.BuildFromBindings(new[] { FlatGlobal(80) }, new[] { noCombine });
        var none = BodyElevationSampler.BuildFromBindings(new[] { FlatGlobal(80) });

        Assert.True(none.TryGetElevationMetres(5, 0.5, 1.0, out var far));
        Assert.True(a.TryGetElevationMetres(5, 0.5, 1.0, out var farA));
        Assert.Equal(far, farA);
        Assert.True(none.TryGetElevationMetres(5, 0, 0, out var centre));
        Assert.True(b.TryGetElevationMetres(5, 0, 0, out var centreB));
        Assert.Equal(centre, centreB);
    }

    [Fact]
    public void Decal_centre_is_read_y_polar()
    {
        // Plan 066 step 2: a y-polar centre at geodetic (0, 90 deg) is elevation (0, 0); before the fix
        // the z-polar dot product put it at a pole.
        var decal = MakeDecal(236, 64, 10_000, new DecalCombine(0, false, 70.0));
        Assert.Equal(1.0, decal.CoverageWeight(0, 0));
        Assert.Equal(0.0, decal.CoverageWeight(Math.PI / 2, 0));
        Assert.Equal(0.0, decal.CoverageWeight(0, Math.PI));
    }
}
