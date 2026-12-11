// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2298: the stand-in's texture pixel copies (the decoded RGBA becomes Color32 pixels on first read; GetPixels32 hands out a copy) are bulk
/// copies now. Each result is compared with the per-pixel rule they replaced, on odd and even sizes, small and large (the large ones take the block
/// path), short and long byte arrays and several formats.
/// </summary>
public sealed class TexturePixelCopyTests
{
    /// <summary>The per-pixel rule the bulk copy replaced, kept here as the reference.</summary>
    private static Color32[] PerPixelReference(int w, int h, byte[] rgba)
    {
        var px = new Color32[Math.Max(0, w * h)];
        for (var k = 0; k < px.Length && 4 * k + 3 < rgba.Length; k++)
            px[k] = new Color32(rgba[4 * k], rgba[4 * k + 1], rgba[4 * k + 2], rgba[4 * k + 3]);
        return px;
    }

    private static void AssertSamePixels(Color32[] expected, Color32[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var k = 0; k < expected.Length; k++)
        {
            if (expected[k].r != actual[k].r || expected[k].g != actual[k].g || expected[k].b != actual[k].b || expected[k].a != actual[k].a)
                Assert.Fail($"pixel {k}: expected {expected[k].r},{expected[k].g},{expected[k].b},{expected[k].a} got {actual[k].r},{actual[k].g},{actual[k].b},{actual[k].a}");
        }
    }

    private static byte[] Pattern(int byteCount, int seed)
    {
        var b = new byte[byteCount];
        for (var i = 0; i < b.Length; i++)
            b[i] = (byte)(i * 31 + seed * 7 + (i >> 3));
        return b;
    }

    // Sizes: 0 and 1 pixel; odd widths and heights; a 360,000-pixel image (block path: 2 blocks of 65,536 plus a tail); a 523,775-pixel odd image.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(7, 5)]
    [InlineData(1, 1000)]
    [InlineData(513, 511)]
    [InlineData(600, 600)]
    [InlineData(511, 1025)]
    public void Adopted_pixels_equal_the_per_pixel_rule(int w, int h)
    {
        var rgba = Pattern(4 * w * h, w + h);
        var expected = PerPixelReference(w, h, rgba);
        var t = new Texture2D();
        t.PeriapsisAdoptLazy(w, h, TextureFormat.RGBA32, () => rgba);
        AssertSamePixels(expected, t.GetPixels32());
    }

    // Formats do not change the bytes a texture decodes to: each format gives the same pixels.
    [Theory]
    [InlineData(TextureFormat.RGBA32)]
    [InlineData(TextureFormat.ARGB32)]
    [InlineData(TextureFormat.RGB24)]
    [InlineData(TextureFormat.BGRA32)]
    [InlineData(TextureFormat.DXT5)]
    public void Adopted_pixels_equal_the_per_pixel_rule_for_each_format(TextureFormat format)
    {
        const int w = 9, h = 6;
        var rgba = Pattern(4 * w * h, 3);
        var t = new Texture2D();
        t.PeriapsisAdoptLazy(w, h, format, () => rgba);
        AssertSamePixels(PerPixelReference(w, h, rgba), t.GetPixels32());
        Assert.Equal(format, t.format);
    }

    // The byte array can be shorter (only whole pixels are taken, the rest stays clear), not a multiple of four (the partial pixel is dropped),
    // or longer (the extra bytes are ignored).
    [Theory]
    [InlineData(4 * 12 - 1)]
    [InlineData(4 * 12 - 4)]
    [InlineData(4 * 12 - 7)]
    [InlineData(4 * 12 + 5)]
    [InlineData(4 * 12 + 4)]
    [InlineData(0)]
    public void Byte_count_that_is_not_the_pixel_count_takes_whole_pixels_only(int byteCount)
    {
        const int w = 4, h = 3;
        var rgba = Pattern(byteCount, 5);
        var t = new Texture2D();
        t.PeriapsisAdoptLazy(w, h, TextureFormat.RGBA32, () => rgba);
        AssertSamePixels(PerPixelReference(w, h, rgba), t.GetPixels32());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(5, 3)]
    [InlineData(23, 11)]
    [InlineData(600, 600)]
    [InlineData(511, 1025)]
    [InlineData(1, 300000)]
    public void Get_pixels_copy_equals_the_pixels_and_is_a_fresh_array(int w, int h)
    {
        var rgba = Pattern(4 * w * h, 11);
        var t = new Texture2D();
        t.PeriapsisLoadRgba(w, h, rgba, TextureFormat.RGBA32);
        var expected = PerPixelReference(w, h, rgba);
        var first = t.GetPixels32();
        AssertSamePixels(expected, first);

        // A mod may change the copy; the texture keeps its own pixels, and the next copy is the same as the first.
        if (first.Length > 0)
        {
            first[0] = new Color32(9, 9, 9, 9);
            AssertSamePixels(expected, t.GetPixels32());
        }
    }

    [Fact]
    public void A_texture_made_from_code_reads_back_clear_pixels_in_bulk()
    {
        const int w = 600, h = 500;
        var t = new Texture2D(w, h);
        var px = t.GetPixels32();
        Assert.Equal(w * h, px.Length);
        foreach (var c in px)
            Assert.True(c.r == 0 && c.g == 0 && c.b == 0 && c.a == 0);
    }
}
