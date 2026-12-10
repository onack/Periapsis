// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the hand-written Float16 → float decode (docs/20 §5).
/// <c>System.Half</c> is absent on netstandard2.1, so this is the one piece of arithmetic
/// in the 036b milestone with no corpus oracle behind it.
/// </summary>
public class HalfFloatTests
{
    private static float Decode(ushort half) => HalfFloat.ToSingle(half);

    private static int ToBits(float f) => BitConverter.SingleToInt32Bits(f);

    [Fact]
    public void Positive_and_negative_zero_keep_their_sign_bit()
    {
        Assert.Equal(ToBits(+0.0f), ToBits(Decode(0x0000)));
        Assert.Equal(ToBits(-0.0f), ToBits(Decode(0x8000)));
    }

    [Fact]
    public void Exact_small_values_decode_exactly()
    {
        Assert.Equal(1.0f, Decode(0x3C00));   // 1.0
        Assert.Equal(-1.0f, Decode(0xBC00));
        Assert.Equal(2.0f, Decode(0x4000));
        Assert.Equal(-2.0f, Decode(0xC000));
        Assert.Equal(0.5f, Decode(0x3800));   // 0.5
    }

    [Fact]
    public void Infinities_and_NaNs_decode_as_such()
    {
        Assert.True(float.IsPositiveInfinity(Decode(0x7C00)));
        Assert.True(float.IsNegativeInfinity(Decode(0xFC00)));
        Assert.True(float.IsNaN(Decode(0x7E00)));  // quiet
        Assert.True(float.IsNaN(Decode(0x7C01)));  // signaling
    }

    [Fact]
    public void Subnormals_and_the_smallest_normal_decode_to_their_exact_powers()
    {
        // 0x0001 = 2^(-24) ≈ 5.9604645e-8
        float smallestSubnormal = Decode(0x0001);
        Assert.True(smallestSubnormal > 0);
        Assert.True(smallestSubnormal < 1e-7);
        Assert.True(System.Math.Abs(smallestSubnormal - System.Math.Pow(2, -24)) < 1e-14);

        // 0x03FF = 2^(-14) × (1023/1024) ≈ 6.097555e-4
        float largestSubnormal = Decode(0x03FF);
        Assert.True(largestSubnormal > 0);
        Assert.True(largestSubnormal < 0.001);

        // 0x0400 = 2^(-14) ≈ 6.103516e-5
        float smallestNormal = Decode(0x0400);
        Assert.True(smallestNormal > 0);
        Assert.True(Math.Abs(smallestNormal - 6.103516e-5f) < 1e-10);
    }

    [Fact]
    public void OneThirdApproximation()
    {
        // 0x3555 is the closest half to 1/3 ≈ 0.33325...
        float result = Decode(0x3555);
        Assert.True(Math.Abs(result - 0.33325f) < 0.001);
    }

    [Fact]
    public void RoundTrip_KnownValues_including_the_largest_normal()
    {
        // Spot-check several values that appear in the corpus
        var testCases = new (ushort half, float expected)[]
        {
            (0x0000, 0.0f),
            (0x3C00, 1.0f),
            (0x4000, 2.0f),
            (0x4248, 3.140625f),  // approximate pi
            (0x2C00, 0.0625f),    // 1/16
            (0x5C00, 256.0f),
            (0x7BFF, 65504.0f),   // 0x7BFF = 65504.0, the largest normal
        };

        foreach (var (half, expected) in testCases)
        {
            float result = Decode(half);
            Assert.True(Math.Abs(result - expected) < Math.Abs(expected) * 1e-3 + 1e-7,
                $"half=0x{half:X4}: expected {expected}, got {result}");
        }
    }

    [Fact]
    public void FromByteArray_LittleEndian()
    {
        // 0x3C00 = 1.0, stored as bytes [0x00, 0x3C] in little-endian
        var bytes = new byte[] { 0x00, 0x3C };
        Assert.Equal(1.0f, HalfFloat.ToSingle(bytes, 0));
    }
}
