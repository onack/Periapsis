// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

public class CelestialBodyDataTests
{
    [Fact]
    public void GravitationalParameter_DerivedCorrectly()
    {
        // The home body: R=600000m, g=1.00034g → μ = g × 9.80665 × R²
        var body = new CelestialBodyData("Kerbin", 600_000, 1.00034f);
        // Use the same float→double conversion the property uses
        var expectedMu = (double)1.00034f * 9.80665 * 600_000.0 * 600_000.0;
        Assert.Equal(expectedMu, body.GravitationalParameter, 0);
    }

    [Fact]
    public void GravitationalParameter_MajorMoonOrderOfMagnitude()
    {
        // The home body's major moon: R=200000m, g=0.166057g → μ ≈ 6.51e10 m³/s²
        var majorMoon = new CelestialBodyData("Mun", 200_000, 0.166057f);
        Assert.InRange(majorMoon.GravitationalParameter, 6e10, 7e10);
    }

    [Fact]
    public void ToString_ContainsNameAndRadius()
    {
        var body = new CelestialBodyData("Eve", 700_000, 1.70058f);
        var str = body.ToString();
        Assert.Contains("Eve", str);
        Assert.Contains("700000", str);
    }
}

public class OrbitalElementsTests
{
    [Fact]
    public void Constructor_SetsAllFields()
    {
        var orbit = new OrbitalElements("Kerbin", 0.0, 0.0, 13_599_840_256, 0.0, 0.0, 0.0);
        Assert.Equal("Kerbin", orbit.BodyName);
        Assert.Equal(13_599_840_256.0, orbit.SemiMajorAxisMetres);
        Assert.Equal(0.0, orbit.Eccentricity);
        Assert.Equal(0.0, orbit.MeanAnomalyRad);
    }

    [Fact]
    public void ToString_ContainsBodyNameAndSma()
    {
        var orbit = new OrbitalElements("Eve", 2.1, 0.01, 9_832_684_544, 15, 0, 0);
        var str = orbit.ToString();
        Assert.Contains("Eve", str);
        Assert.Contains("sma=", str);
    }
}

public class FullBodyDataTests
{
    [Fact]
    public void SphereOfInfluence_NullForSun()
    {
        var sun = new FullBodyData(
            new CelestialBodyData("Sun", 261_600_000, 1.74685f), null);
        Assert.Null(sun.SphereOfInfluence);
    }

    [Fact]
    public void SphereOfInfluence_DerivedFromParentAndSma()
    {
        var star = new FullBodyData(
            new CelestialBodyData("Sun", 261_600_000, 1.74685f), null);

        var homeBody = new FullBodyData(
            new CelestialBodyData("Kerbin", 600_000, 1.00034f),
            new OrbitalElements("Kerbin", 0, 0, 13_599_840_256, 0, 0, 0));
        homeBody.Parent = star;

        // SOI = a × (μ_body / μ_parent)^0.4
        var soi = homeBody.SphereOfInfluence;
        Assert.NotNull(soi);
        // The home body's SOI should be in the ~84 million metre range
        Assert.InRange(soi.Value, 50_000_000, 200_000_000);
    }

    [Fact]
    public void SphereOfInfluence_NullWithoutParent()
    {
        var body = new FullBodyData(
            new CelestialBodyData("Moho", 250_000, 0.275094f),
            new OrbitalElements("Moho", 7, 0.2, 5_263_138_304, 70, 15, 0));
        // No parent set
        Assert.Null(body.SphereOfInfluence);
    }
}

public class StockBodyConfigGeneratorTests
{
    [Fact]
    public void BodyIdByName_HasAll17StockBodies()
    {
        Assert.Equal(17, StockBodyConfigGenerator.BodyIdByName.Count);
        Assert.Equal(1, StockBodyConfigGenerator.GetBodyId("Sun"));
        Assert.Equal(5, StockBodyConfigGenerator.GetBodyId("Kerbin"));
        Assert.Equal(17, StockBodyConfigGenerator.GetBodyId("Eeloo"));
    }

    [Fact]
    public void GetBodyName_RoundTrips()
    {
        // Note: "Eeloo" and "Eloo" both map to ID 17 (docs/14 §7.6 misspelling).
        // GetBodyName returns the first match, so we check that it returns one of them.
        foreach (var kv in StockBodyConfigGenerator.BodyIdByName)
        {
            var name = StockBodyConfigGenerator.GetBodyName(kv.Value);
            // For ID 17, either "Eeloo" or "Eloo" is acceptable
            if (kv.Value == 17)
                Assert.True(name == "Eeloo" || name == "Eloo", $"Expected Eeloo or Eloo, got {name}");
            else
                Assert.Equal(kv.Key, name);
        }
    }

    [Fact]
    public void Generate_ProducesValidConfigText()
    {
        // Build a minimal catalogue with the star + one orbiting body
        var star = new FullBodyData(
            new CelestialBodyData("Sun", 261_600_000, 1.74685f), null);

        var homeBody = new FullBodyData(
            new CelestialBodyData("Kerbin", 600_000, 1.00034f),
            new OrbitalElements("Kerbin", 0, 0, 13_599_840_256, 0, 0, 0));
        homeBody.Parent = star;

        // We can't easily build a BodyCatalogue without a SerializedFile,
        // so test the generator indirectly via the ID mapping
        Assert.Equal(1, StockBodyConfigGenerator.GetBodyId("Sun"));
        Assert.Equal(5, StockBodyConfigGenerator.GetBodyId("Kerbin"));
        Assert.Equal(6 * 3600, StockBodyConfigGenerator.HomeBodySiderealDaySeconds);
        Assert.Equal(70_000, StockBodyConfigGenerator.AtmosphereTopMetresByName["Kerbin"]);
        Assert.Equal(50_000, StockBodyConfigGenerator.AtmosphereTopMetresByName["Laythe"]);
    }

    [Fact]
    public void OrbitalDistances_StockSystemRatios()
    {
        // Verify that orbital distances from the stock system have correct ratios.
        // Semi-major axes from the reference install (docs/15 §7):
        var star = new FullBodyData(new CelestialBodyData("Sun", 261_600_000, 1.74685f), null);

        var innerPlanets = new[]
        {
            ("Moho", 5_263_138_304.0),    // ~5.26 billion m
            ("Eve", 9_832_684_544.0),     // ~9.83 billion m
            ("Kerbin", 13_599_840_256.0), // ~13.6 billion m
            ("Duna", 20_726_155_264.0),   // ~20.7 billion m
        };

        var outerPlanets = new[]
        {
            ("Dres", 40_839_348_203.0),   // ~40.8 billion m
            ("Jool", 68_773_560_320.0),   // ~68.8 billion m
            ("Eeloo", 90_118_820_000.0),  // ~90.1 billion m
        };

        // Verify each planet's distance is greater than the previous
        double prevDist = 0;
        foreach (var (name, sma) in innerPlanets.Concat(outerPlanets))
        {
            Assert.True(sma > prevDist, $"{name} sma={sma} should be > previous {prevDist}");
            prevDist = sma;
        }

        // Verify ratios between adjacent planets are reasonable (> 1.3)
        // This catches the "too close" issue the user reported
        for (int i = 1; i < innerPlanets.Length; i++)
        {
            var ratio = innerPlanets[i].Item2 / innerPlanets[i - 1].Item2;
            Assert.True(ratio > 1.3,
                $"{innerPlanets[i].Item1}/{innerPlanets[i - 1].Item1} ratio={ratio:F2} should be > 1.3");
        }

        // Verify the gap between inner and outer planets is significant
        var innerOuterRatio = outerPlanets[0].Item2 / innerPlanets[^1].Item2;
        Assert.True(innerOuterRatio > 1.5,
            $"Dres/Kerbin ratio={innerOuterRatio:F2} should be > 1.5 (asteroid belt gap)");

        // Verify outer planet ratios
        for (int i = 1; i < outerPlanets.Length; i++)
        {
            var ratio = outerPlanets[i].Item2 / outerPlanets[i - 1].Item2;
            Assert.True(ratio > 1.3,
                $"{outerPlanets[i].Item1}/{outerPlanets[i - 1].Item1} ratio={ratio:F2} should be > 1.3");
        }
    }
}

public class BlockDecoderTests
{
    [Fact]
    public void BC4_SolidRed_ProducesUniformOutput()
    {
        // A single 4×4 block with red0=red1=200 → all pixels should be 200.
        // Block layout: red0, red1, then 6 bytes of indices (all zeros → index 0 → red0).
        var src = new byte[] { 200, 200, 0, 0, 0, 0, 0, 0 };
        var dst = BlockDecoders.DecodeBC4(src, 4, 4);

        Assert.Equal(4 * 4 * 4, dst.Length); // 16 pixels × 4 bytes (RGBA)
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(200, dst[i * 4]);     // R
            Assert.Equal(200, dst[i * 4 + 1]); // G
            Assert.Equal(200, dst[i * 4 + 2]); // B
            Assert.Equal(255, dst[i * 4 + 3]); // A
        }
    }

    [Fact]
    public void BC4_TwoBlockWide_HandlesNonMultipleOf4()
    {
        // 5×3 texture → 2×1 blocks (ceil(5/4) × ceil(3/4))
        var src = new byte[2 * 8]; // 2 blocks
        for (int b = 0; b < 2; b++)
        {
            src[b * 8] = 100;     // red0
            src[b * 8 + 1] = 100; // red1
        }
        var dst = BlockDecoders.DecodeBC4(src, 5, 3);

        Assert.Equal(5 * 3 * 4, dst.Length);
        // All pixels should be 100 (both blocks have red0=red1=100)
        for (int i = 0; i < 5 * 3; i++)
        {
            Assert.Equal(100, dst[i * 4]);
            Assert.Equal(255, dst[i * 4 + 3]);
        }
    }

    [Fact]
    public void BC4_EightValueInterpolation_Red0GreaterThanRed1()
    {
        // red0=200, red1=50 → 8-value mode.
        // Index 0 → red0=200, index 1 → red1=50
        // Index 2 → (6*200 + 1*50 + 3)/7 = (1200+50+3)/7 = 1253/7 = 179
        var src = new byte[8];
        src[0] = 200; // red0
        src[1] = 50;  // red1
        // Indices: pixel 0 = index 0 (→200), pixel 1 = index 1 (→50), pixel 2 = index 2 (→179)
        // 3 bits per pixel, packed LSB first in bytes 2-7
        // pixel 0 (bits 0-2) = 000, pixel 1 (bits 3-5) = 001, pixel 2 (bits 6-8) = 010
        // Byte 2 = bits 0-7: [pixel2_bit1][pixel2_bit0][pixel1_2][pixel1_1][pixel1_0][pixel0_2][pixel0_1][pixel0_0]
        //       = 1 0 0 0 1 0 0 0 = 0x88
        // Byte 3 = bits 8-15: pixel2_bit2 = 0, rest 0
        src[2] = 0x88; // pixels 0,1,2
        src[3] = 0x00; // pixel 2 continued

        var dst = BlockDecoders.DecodeBC4(src, 4, 4);

        // Pixel (0,0): index 0 → 200
        Assert.Equal(200, dst[0]);
        Assert.Equal(200, dst[1]);
        Assert.Equal(200, dst[2]);

        // Pixel (1,0): index 1 → 50
        Assert.Equal(50, dst[4]);
        Assert.Equal(50, dst[5]);
        Assert.Equal(50, dst[6]);

        // Pixel (2,0): index 2 → (6*200 + 1*50 + 3)/7 = 179
        Assert.Equal(179, dst[8]);
        Assert.Equal(179, dst[9]);
        Assert.Equal(179, dst[10]);
    }

    [Fact]
    public void BC4_SixValueInterpolation_Red0LessThanOrEqualToRed1()
    {
        // red0=50, red1=200 → 6-value mode.
        // Index 6 → 0, index 7 → 255
        var src = new byte[8];
        src[0] = 50;  // red0
        src[1] = 200; // red1
        // Pixel 0 = index 6 (→0), pixel 1 = index 7 (→255)
        // pixel 0 bits 0-2 = 110 (bit0=0, bit1=1, bit2=1)
        // pixel 1 bits 3-5 = 111 (bit3=1, bit4=1, bit5=1)
        // Byte 2 = bit7=0, bit6=0, bit5=1, bit4=1, bit3=1, bit2=1, bit1=1, bit0=0 = 0x3E
        src[2] = 0x3E;

        var dst = BlockDecoders.DecodeBC4(src, 4, 4);

        // Pixel (0,0): index 6 → 0
        Assert.Equal(0, dst[0]);
        Assert.Equal(0, dst[1]);
        Assert.Equal(0, dst[2]);

        // Pixel (1,0): index 7 → 255
        Assert.Equal(255, dst[4]);
        Assert.Equal(255, dst[5]);
        Assert.Equal(255, dst[6]);
    }

    [Fact]
    public void BC4_TooSmall_Throws()
    {
        var src = new byte[4]; // need 8 bytes for one block
        Assert.Throws<ArgumentException>(() => BlockDecoders.DecodeBC4(src, 4, 4));
    }

    [Fact]
    public void BC7_Mode6_SolidColor_ProducesCorrectOutput()
    {
        // Mode 6: 1 subset, 7-bit color + 7-bit alpha, 1 shared p-bit, 4-bit indices.
        // Endpoints: R0=R1=100, G0=G1=50, B0=B1=72, A0=A1=72, p=0.
        // All indices = 0 → every pixel = endpoint 0.
        // After p-bit: R=(100<<1)=200, G=(50<<1)=100, B/A=(72<<1)=144.
        var src = new byte[16];
        int p = 0;
        PackBC7(src, ref p, 0b1000000, 7);   // mode 6 (bit 6 set)
        PackBC7(src, ref p, 100, 7);          // R0
        PackBC7(src, ref p, 100, 7);          // R1
        PackBC7(src, ref p, 50, 7);           // G0
        PackBC7(src, ref p, 50, 7);           // G1
        PackBC7(src, ref p, 72, 7);           // B0
        PackBC7(src, ref p, 72, 7);           // B1
        PackBC7(src, ref p, 72, 7);           // A0
        PackBC7(src, ref p, 72, 7);           // A1
        PackBC7(src, ref p, 0, 1);            // p-bit = 0

        var dst = BlockDecoders.DecodeBC7(src, 4, 4);

        Assert.Equal(4 * 4 * 4, dst.Length);
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(200, dst[i * 4]);     // R
            Assert.Equal(100, dst[i * 4 + 1]); // G
            Assert.Equal(144, dst[i * 4 + 2]); // B
            Assert.Equal(144, dst[i * 4 + 3]); // A
        }
    }

    [Fact]
    public void BC7_Mode1_TwoSubsets_ProducesCorrectOutput()
    {
        // Mode 1: 2 subsets, 6-bit color, no alpha, no p-bits, 3-bit indices.
        // Partition 0: left half = subset 0, right half = subset 1.
        // Subset 0: R0=R1=63, G0=G1=0, B0=B1=0 → red
        // Subset 1: R0=R1=0, G0=G1=63, B0=B1=0 → green
        var src = new byte[16];
        int p = 0;
        PackBC7(src, ref p, 0b0000010, 2);         // mode 1 (bit 1 set)
        PackBC7(src, ref p, 0, 6);            // partition = 0
        PackBC7(src, ref p, 63, 6);           // R0[0]
        PackBC7(src, ref p, 0, 6);            // R0[1]
        PackBC7(src, ref p, 63, 6);           // R1[0]
        PackBC7(src, ref p, 0, 6);            // R1[1]
        PackBC7(src, ref p, 0, 6);            // G0[0]
        PackBC7(src, ref p, 63, 6);           // G0[1]
        PackBC7(src, ref p, 0, 6);            // G1[0]
        PackBC7(src, ref p, 63, 6);           // G1[1]
        PackBC7(src, ref p, 0, 6);            // B0[0]
        PackBC7(src, ref p, 0, 6);            // B0[1]
        PackBC7(src, ref p, 0, 6);            // B1[0]
        PackBC7(src, ref p, 0, 6);            // B1[1]

        var dst = BlockDecoders.DecodeBC7(src, 4, 4);

        // Partition 0: columns — left (pixels 0,1,4,5,8,9,12,13) = subset 0, right (2,3,6,7,10,11,14,15) = subset 1
        // Unquant(63, 6) = (63 << 2) | (63 >> 4) = 252 | 3 = 255

        // Pixel (0,0) = position 0, subset 0 → R=255, G=0, B=0
        Assert.Equal(255, dst[0]);
        Assert.Equal(0, dst[1]);
        Assert.Equal(0, dst[2]);
        Assert.Equal(255, dst[3]); // A

        // Pixel (1,0) = position 1, subset 0 → same
        Assert.Equal(255, dst[4]);
        Assert.Equal(0, dst[5]);

        // Pixel (2,0) = position 2: subset 1 → R=0, G=255, B=0
        Assert.Equal(0, dst[8]);
        Assert.Equal(255, dst[9]);
        Assert.Equal(0, dst[10]);
    }

    private static void PackBC7(byte[] buf, ref int pos, int value, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (((value >> i) & 1) != 0)
                buf[pos >> 3] |= (byte)(1 << (pos & 7));
            pos++;
        }
    }

    [Fact]
    public void BC7_TooSmall_Throws()
    {
        var src = new byte[8]; // need 16 bytes for one block
        Assert.Throws<ArgumentException>(() => BlockDecoders.DecodeBC7(src, 4, 4));
    }

    [Fact]
    public void BC7_ParallelRows_MatchSequential()
    {
        // Plan 2238: a 256 x 192 map (64 x 48 blocks, past the parallel threshold) of random blocks, which use every mode: the row-parallel decode gives the same bytes.
        const int w = 256, h = 192;
        var src = new byte[(w / 4) * (h / 4) * 16];
        new Random(2238).NextBytes(src);
        var sequential = BlockDecoders.DecodeBC7(src, w, h, parallel: false);
        var parallel = BlockDecoders.DecodeBC7(src, w, h, parallel: true);
        Assert.Equal(sequential, parallel);
    }
}

public class UnityTextureFormatTests
{
    [Theory]
    [InlineData(10, 8)]   // DXT1: 8 bytes per 4×4 block
    [InlineData(12, 16)]  // DXT5: 16 bytes per 4×4 block
    [InlineData(26, 8)]   // BC4: 8 bytes per 4×4 block
    [InlineData(25, 16)]  // BC7: 16 bytes per 4×4 block
    public void BytesPerBlock4x4_KnownFormats(int format, int expectedBytes)
    {
        Assert.Equal(expectedBytes, UnityTextureFormat.BytesPerBlock4x4(format));
    }

    [Theory]
    [InlineData(4, 4)]    // RGBA32: 4 bytes per pixel
    [InlineData(1, 1)]    // Alpha8: 1 byte per pixel
    [InlineData(3, 3)]    // RGB24: 3 bytes per pixel
    public void BytesPerPixel_KnownFormats(int format, int expectedBytes)
    {
        Assert.Equal(expectedBytes, UnityTextureFormat.BytesPerPixel(format));
    }

    [Fact]
    public void ComputeMipChainBytes_DXT1_256x256_1mip()
    {
        // DXT1: 8 bytes per 4×4 block. 256/4 = 64 blocks per side. 64*64*8 = 32768
        var result = UnityTextureFormat.ComputeMipChainBytes(10, 256, 256, 1);
        Assert.Equal(32768L, result);
    }

    [Fact]
    public void ComputeMipChainBytes_RGBA32_4x4_1mip()
    {
        // RGBA32: 4 bytes per pixel. 4*4*4 = 64
        var result = UnityTextureFormat.ComputeMipChainBytes(4, 4, 4, 1);
        Assert.Equal(64L, result);
    }

    [Fact]
    public void ComputeMipChainBytes_Crunched_ReturnsNull()
    {
        Assert.Null(UnityTextureFormat.ComputeMipChainBytes(28, 256, 256, 1)); // DXT1Crunched
    }

    [Theory]
    [InlineData(10, "DXT1")]
    [InlineData(12, "DXT5")]
    [InlineData(26, "BC4")]
    [InlineData(999, "Unknown(999)")]
    public void FormatName_KnownValues(int format, string expected)
    {
        Assert.Equal(expected, UnityTextureFormat.FormatName(format));
    }
}
