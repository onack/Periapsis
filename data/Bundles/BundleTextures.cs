// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Bundles;

/// <summary>
/// Plan 1625: a bundle texture's base level as RGBA bytes, rows bottom first (the engine's texture convention, which the stand-in <c>Texture2D</c> keeps).
/// The pixel bytes are the object's own <c>image data</c> or, when that is empty, the range its <c>m_StreamData</c> names in the bundle's resource blob.
/// Formats by the texture's <c>m_TextureFormat</c> number (docs/14's texture table; <c>Periapsis.Data.Scene.TextureFormat</c>): Alpha8 (1), RGB24 (3),
/// RGBA32 (4), ARGB32 (5), RGB565 (7), DXT1 (10), DXT5 (12), BGRA32 (14), DXT1/DXT5 crunched (28/29, through the data layer's
/// <c>CrunchDecoder</c>). DXT blocks follow the public S3TC block layout. Anything else returns null and is counted by the caller.
/// </summary>
public static class BundleTextures
{
    public sealed record Decoded(int Width, int Height, int Format, byte[] Rgba);

    /// <summary>The format number a texture object carries (-1 when it has none).</summary>
    public static int FormatOf(BundleObject o) => o.Fields.GetValueOrDefault("m_TextureFormat") is long f ? (int)f : -1;

    /// <summary>Decodes a <c>Texture2D</c> object's base level; null for an unhandled format or missing bytes.</summary>
    public static Decoded? Decode(BundleFile file, BundleObject o)
    {
        var w = (int)(o.Fields.GetValueOrDefault("m_Width") as long? ?? 0);
        var h = (int)(o.Fields.GetValueOrDefault("m_Height") as long? ?? 0);
        var format = FormatOf(o);
        if (w <= 0 || h <= 0)
            return null;
        var data = StoredBytes(file, o);
        if (data is null)
            return null;
        var rgba = Pixels(data, w, h, format);
        return rgba is null ? null : new Decoded(w, h, format, rgba);
    }

    /// <summary>
    /// Plan 1919: a <c>Texture2D</c> object's base level as the file stores it (compressed for a DXT format: the engine's raw data), or null when the
    /// object has no bytes. The inline image data, or the stream the object names.
    /// </summary>
    public static byte[]? StoredBytes(BundleFile file, BundleObject o)
    {
        // Plan 2282: the inline bytes are a view of the serialized file (see BundleFile's reader); the copy is made here, for the object being decoded only.
        var inline = o.Fields.GetValueOrDefault("image data") as ArraySegment<byte>?;
        var data = inline is { Count: > 0 } view ? view.ToArray() : null;
        if ((data is null || data.Length == 0) && o.Fields.GetValueOrDefault("m_StreamData") is Dictionary<string, object?> s)
        {
            var path = s.GetValueOrDefault("path") as string ?? "";
            var off = s.GetValueOrDefault("offset") switch { long l => l, ulong u => (long)u, _ => 0L };
            var size = s.GetValueOrDefault("size") switch { long l => l, ulong u => (long)u, _ => 0L };
            data = path.Length > 0 ? file.StreamBytes(path, off, size) : null;
        }
        return data is null || data.Length == 0 ? null : data;
    }

    /// <summary>The base level of <paramref name="data"/> (base level first) in <paramref name="format"/> as RGBA, rows as stored; null when unhandled.</summary>
    public static byte[]? Pixels(byte[] data, int w, int h, int format)
    {
        var n = w * h;
        var o = new byte[n * 4];
        switch (format)
        {
            case 1: // Alpha8: white with the byte as alpha [P]
                if (data.Length < n) return null;
                for (var i = 0; i < n; i++) { o[4 * i] = o[4 * i + 1] = o[4 * i + 2] = 255; o[4 * i + 3] = data[i]; }
                return o;
            case 3:
                if (data.Length < 3 * n) return null;
                // Plan 2291: a large image is converted in blocks on the thread pool (each pixel is written by one block, so the bytes are the serial loop's).
                if (n >= RgbParallelPixels)
                    System.Threading.Tasks.Parallel.For(0, (n + RgbBlockPixels - 1) / RgbBlockPixels, block =>
                        Rgb24ToRgba(data, o, block * RgbBlockPixels, Math.Min(n, (block + 1) * RgbBlockPixels)));
                else
                    Rgb24ToRgba(data, o, 0, n);
                return o;
            case 4:
                if (data.Length < 4 * n) return null;
                Buffer.BlockCopy(data, 0, o, 0, 4 * n);
                return o;
            case 5: // ARGB32
                if (data.Length < 4 * n) return null;
                for (var i = 0; i < n; i++) { o[4 * i] = data[4 * i + 1]; o[4 * i + 1] = data[4 * i + 2]; o[4 * i + 2] = data[4 * i + 3]; o[4 * i + 3] = data[4 * i]; }
                return o;
            case 14: // BGRA32
                if (data.Length < 4 * n) return null;
                for (var i = 0; i < n; i++) { o[4 * i] = data[4 * i + 2]; o[4 * i + 1] = data[4 * i + 1]; o[4 * i + 2] = data[4 * i]; o[4 * i + 3] = data[4 * i + 3]; }
                return o;
            case 7: // RGB565, little-endian 16-bit
                if (data.Length < 2 * n) return null;
                for (var i = 0; i < n; i++)
                {
                    var v = data[2 * i] | data[2 * i + 1] << 8;
                    Expand565(v, o, 4 * i);
                    o[4 * i + 3] = 255;
                }
                return o;
            case 63: // R8 (plan 1645: the outer planets pack's height maps): the byte as grey, opaque [P: the engine's single-channel format number]
                if (data.Length < n) return null;
                for (var i = 0; i < n; i++) { o[4 * i] = o[4 * i + 1] = o[4 * i + 2] = data[i]; o[4 * i + 3] = 255; }
                return o;
            case 10:
                return Dxt(data, 0, w, h, dxt5: false);
            case 12:
                return Dxt(data, 0, w, h, dxt5: true);
            case 28:
            case 29:
            {
                var c = Periapsis.Data.Scene.CrunchDecoder.TryDecode(data);
                return c is null || c.Width != w || c.Height != h ? null : Dxt(c.Blocks, 0, w, h, c.IsDxt5);
            }
            default:
                return null;
        }
    }

    /// <summary>Plan 2291: RGB24 images of this many pixels or more are converted on the thread pool, in blocks of <see cref="RgbBlockPixels"/>.</summary>
    internal const int RgbParallelPixels = 262144;

    internal const int RgbBlockPixels = 65536;

    /// <summary>RGB24 to RGBA for the pixels from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive); alpha 255.</summary>
    private static void Rgb24ToRgba(byte[] data, byte[] o, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            o[4 * i] = data[3 * i];
            o[4 * i + 1] = data[3 * i + 1];
            o[4 * i + 2] = data[3 * i + 2];
            o[4 * i + 3] = 255;
        }
    }

    private static void Expand565(int v, byte[] o, int at)
    {
        int r = v >> 11 & 31, g = v >> 5 & 63, b = v & 31;
        o[at] = (byte)(r << 3 | r >> 2);
        o[at + 1] = (byte)(g << 2 | g >> 4);
        o[at + 2] = (byte)(b << 3 | b >> 2);
    }

    /// <summary>S3TC blocks (4x4 pixels, row-major from the first stored row): DXT1 8 bytes a block, DXT5 16 (alpha block then a colour block).</summary>
    internal static byte[]? Dxt(byte[] data, int start, int w, int h, bool dxt5)
    {
        int bw = (w + 3) / 4, bh = (h + 3) / 4, size = dxt5 ? 16 : 8;
        if (data.Length - start < bw * bh * size)
            return null;
        var o = new byte[w * h * 4];
        var colours = new byte[16];
        var alphas = new byte[8];
        for (var by = 0; by < bh; by++)
            for (var bx = 0; bx < bw; bx++)
            {
                var p = start + (by * bw + bx) * size;
                ulong alphaBits = 0;
                if (dxt5)
                {
                    alphas[0] = data[p];
                    alphas[1] = data[p + 1];
                    if (alphas[0] > alphas[1])
                        for (var k = 1; k < 7; k++) alphas[k + 1] = (byte)(((7 - k) * alphas[0] + k * alphas[1]) / 7);
                    else
                    {
                        for (var k = 1; k < 5; k++) alphas[k + 1] = (byte)(((5 - k) * alphas[0] + k * alphas[1]) / 5);
                        alphas[6] = 0;
                        alphas[7] = 255;
                    }
                    for (var k = 0; k < 6; k++) alphaBits |= (ulong)data[p + 2 + k] << (8 * k);
                    p += 8;
                }
                int c0 = data[p] | data[p + 1] << 8, c1 = data[p + 2] | data[p + 3] << 8;
                Expand565(c0, colours, 0);
                Expand565(c1, colours, 4);
                colours[3] = colours[7] = 255;
                if (c0 > c1 || dxt5)
                {
                    for (var ch = 0; ch < 3; ch++)
                    {
                        colours[8 + ch] = (byte)((2 * colours[ch] + colours[4 + ch]) / 3);
                        colours[12 + ch] = (byte)((colours[ch] + 2 * colours[4 + ch]) / 3);
                    }
                    colours[11] = colours[15] = 255;
                }
                else
                {
                    for (var ch = 0; ch < 3; ch++)
                    {
                        colours[8 + ch] = (byte)((colours[ch] + colours[4 + ch]) / 2);
                        colours[12 + ch] = 0;
                    }
                    colours[11] = 255;
                    colours[15] = 0;
                }
                var bits = (uint)(data[p + 4] | data[p + 5] << 8 | data[p + 6] << 16 | data[p + 7] << 24);
                for (var py = 0; py < 4; py++)
                    for (var px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px, y = by * 4 + py;
                        if (x >= w || y >= h)
                            continue;
                        var idx = (int)(bits >> (2 * (py * 4 + px)) & 3);
                        var at = (y * w + x) * 4;
                        o[at] = colours[idx * 4];
                        o[at + 1] = colours[idx * 4 + 1];
                        o[at + 2] = colours[idx * 4 + 2];
                        o[at + 3] = dxt5 ? alphas[(int)(alphaBits >> (3 * (py * 4 + px)) & 7)] : colours[idx * 4 + 3];
                    }
            }
        return o;
    }
}
