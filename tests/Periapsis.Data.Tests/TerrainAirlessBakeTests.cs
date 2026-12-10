// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Numerics;
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 1524: the baked ground of a body whose colour map is the base. No engine and no install: a flat grey colour map stands in for the body's, the chunk attributes are made from <see cref="TerrainChunk"/>
/// the way the head makes them. The crater texture holds the sun-independent part and the wall direction, so the check that matters is that the two together reproduce <see cref="TerrainCraterLattice"/>
/// (the shader's crater arithmetic on the CPU) for any sun.
/// </summary>
public class TerrainAirlessBakeTests
{
    private const double Radius = 200_000.0;
    private const int MoonId = 6;
    private const int Size = 64;

    private static TerrainGroundBake.AirlessSurface Surface(int bodyId = MoonId)
    {
        var grey = new byte[8 * 4 * 4];
        for (var i = 0; i < grey.Length; i += 4)
        {
            grey[i] = 120;
            grey[i + 1] = 118;
            grey[i + 2] = 110;
            grey[i + 3] = 255;
        }
        return new TerrainGroundBake.AirlessSurface(Radius, bodyId, null, TerrainGroundBake.MapMip.FromRgba8(grey, 8, 4, 1), TerrainGroundBake.MapMip.FromRgba8(grey, 8, 4, 2));
    }

    private static double Mod(double value, double period) => value - Math.Floor(value / period) * period;

    private static TerrainGroundBake.ChunkAttributes Attributes(TerrainQuadtreeKey key, Func<double, double, double> elevation, int bodyId = MoonId, double snowShare = 0.0)
    {
        var data = TerrainChunk.Generate(key, Radius, elevation);
        var n = TerrainChunk.GridVertexCount;
        var u = new float[n];
        var v = new float[n];
        var e = new float[n];
        var c = new float[n];
        var fam = new float[n * 4];
        var tile = new float[n * 3];
        var centre = data.CentreWorld;
        for (var i = 0; i < n; i++)
        {
            u[i] = (float)data.Uvs[i].U;
            v[i] = (float)data.Uvs[i].V;
            e[i] = (float)data.ElevationsMetres[i];
            c[i] = 1.0f;
            var w = TerrainShadingRules.FamilyWeights(bodyId, data.ElevationsMetres[i], 1.0);
            fam[i * 4] = (float)w.Grass;
            fam[i * 4 + 1] = (float)(w.Rock * (1.0 - snowShare));
            fam[i * 4 + 2] = (float)w.Sand;
            fam[i * 4 + 3] = (float)snowShare;
            tile[i * 3] = (float)(Mod(centre.X, 4096.0) + data.PositionsLocal[i].X);
            tile[i * 3 + 1] = (float)(Mod(centre.Y, 4096.0) + data.PositionsLocal[i].Y);
            tile[i * 3 + 2] = (float)(Mod(centre.Z, 4096.0) + data.PositionsLocal[i].Z);
        }
        return new TerrainGroundBake.ChunkAttributes(u, v, e, c, fam, tile);
    }

    private static double Hill(double lat, double lon) => 300.0 + 40.0 * Math.Sin(lat * 900.0) * Math.Cos(lon * 700.0);

    [Fact]
    public void ABakeHoldsBothTexturesWithTheirWholeMipChainAndIsDeterministic()
    {
        var surface = Surface();
        var attributes = Attributes(new TerrainQuadtreeKey(2, 8, 100, 80), Hill);
        var first = TerrainGroundBake.BakeAirlessChunk(surface, attributes, Size, 1.5f, false);
        var second = TerrainGroundBake.BakeAirlessChunk(surface, attributes, Size, 1.5f, false);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(TerrainGroundBake.ByteCount(Size), first!.Ground.Length);
        Assert.NotNull(first.Snow);
        Assert.Equal(TerrainGroundBake.ByteCount(TerrainGroundBake.CraterSize), first.Snow!.Length);
        Assert.Equal(first.Ground, second!.Ground);
        Assert.Equal(first.Snow, second.Snow);
    }

    [Fact]
    public void ABodyWithoutCratersHasNoCraterTexture()
    {
        // Body 3 is dressed with no craters (its look strength is 0).
        var bake = TerrainGroundBake.BakeAirlessChunk(Surface(3), Attributes(new TerrainQuadtreeKey(2, 8, 100, 80), Hill, 3), Size, 1.5f, false);
        Assert.NotNull(bake);
        Assert.Null(bake!.Snow);
    }

    [Fact]
    public void AChunkWithSnowInItIsRefused()
    {
        var bake = TerrainGroundBake.BakeAirlessChunk(Surface(), Attributes(new TerrainQuadtreeKey(2, 8, 100, 80), Hill, MoonId, snowShare: 0.4), Size, 1.5f, false);
        Assert.Null(bake);
    }

    [Fact]
    public void TheBakedColourAndToneAreSensible()
    {
        var surface = Surface();
        var bytes = TerrainGroundBake.BakeAirlessChunk(surface, Attributes(new TerrainQuadtreeKey(2, 8, 100, 80), Hill), Size, 1.5f, false)!.Ground;
        int toneMin = 255, toneMax = 0;
        for (var p = 0; p < Size * Size; p++)
        {
            Assert.InRange(bytes[p * 4 + 1], 1, 255);
            toneMin = Math.Min(toneMin, bytes[p * 4 + 3]);
            toneMax = Math.Max(toneMax, bytes[p * 4 + 3]);
        }
        // The tone is about 1 (a code of about 0.4 x 255 over the tone scale) and the macro field moves it.
        Assert.InRange((toneMin + toneMax) / 2.0, 50.0, 150.0);
        Assert.True(toneMax - toneMin > 2, "the macro field varies the tone across the chunk");
    }

    [Fact]
    public void TheCraterTermsReproduceTheShadersCraterSumForAnySun_and_fade_out_with_a_far_footprint()
    {
        // Plan 2218 merge: the far-footprint fade check (was CratersFadeOutWithAFarFootprint) uses the same fixture; run here.
        CratersFadeOutWithAFarFootprint();

        // fresh + east x (sun . east) + north x (sun . north) is what the shader adds to 1 before its factor; TerrainCraterLattice.Sum is the same arithmetic made for one sun at a time.
        var surface = Surface();
        var attributes = Attributes(new TerrainQuadtreeKey(2, 10, 300, 250), Hill);
        var suns = new[] { Vector3.Normalize(new Vector3(0.7f, 0.2f, 0.5f)), Vector3.Normalize(new Vector3(-0.3f, 0.6f, -0.8f)), Vector3.Normalize(new Vector3(0.1f, -0.9f, 0.3f)) };
        var factor = (float)(surface.Look.Crater * TerrainShadingRules.CraterStrengthScale);
        var checkedPlaces = 0;
        var worst = 0.0f;
        for (var j = 0; j < TerrainGroundBake.Side - 1; j++)
        {
            for (var i = 0; i < TerrainGroundBake.Side - 1; i++)
            {
                var index = j * TerrainGroundBake.Side + i;
                var lon = (attributes.U[index] - 0.5f) * 6.2831853f;
                var lat = (0.5f - attributes.V[index]) * 3.14159265f;
                var position = new Vector3(MathF.Cos(lat) * MathF.Sin(lon), MathF.Sin(lat), -MathF.Cos(lat) * MathF.Cos(lon)) * (float)Radius;
                var east = new Vector3(MathF.Cos(lon), 0f, MathF.Sin(lon));
                var north = new Vector3(-MathF.Sin(lat) * MathF.Sin(lon), MathF.Cos(lat), MathF.Sin(lat) * MathF.Cos(lon));
                var (fresh, e, n) = TerrainGroundBake.CratersAt(surface, attributes, i, j, 0f, 0f, 0.5f, 1.5f, false);
                foreach (var sun in suns)
                {
                    var expected = factor * TerrainCraterLattice.Sum(position, sun, 0.5f, true);
                    var actual = fresh + e * Vector3.Dot(sun, east) + n * Vector3.Dot(sun, north);
                    worst = Math.Max(worst, Math.Abs(expected - actual));
                    if (MathF.Abs(expected) > 1e-4f)
                        checkedPlaces++;
                }
            }
        }
        Assert.True(checkedPlaces > 5, $"only {checkedPlaces} places had a crater under them: the test measures nothing");
        Assert.True(worst < 2e-3f, $"the baked terms differ from the lattice's sum by {worst}");
    }

    private static void CratersFadeOutWithAFarFootprint()
    {
        var surface = Surface();
        var attributes = Attributes(new TerrainQuadtreeKey(2, 10, 300, 250), Hill);
        var near = 0.0f;
        var far = 0.0f;
        for (var j = 0; j < TerrainGroundBake.Side - 1; j++)
        {
            for (var i = 0; i < TerrainGroundBake.Side - 1; i++)
            {
                var a = TerrainGroundBake.CratersAt(surface, attributes, i, j, 0f, 0f, 0.5f, 1.5f, false);
                var b = TerrainGroundBake.CratersAt(surface, attributes, i, j, 0f, 0f, 40.0f, 1.5f, false);
                near += MathF.Abs(a.Fresh) + MathF.Abs(a.East) + MathF.Abs(a.North);
                far += MathF.Abs(b.Fresh) + MathF.Abs(b.East) + MathF.Abs(b.North);
            }
        }
        Assert.True(near > 0.0f);
        Assert.Equal(0.0f, far);
    }
}
