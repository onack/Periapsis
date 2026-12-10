// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Scene;

/// <summary>
/// Software decoders for block-compressed texture formats not natively supported by Unity at runtime.
/// All decoders produce RGBA32 output (4 bytes per pixel).
/// </summary>
public static class BlockDecoders
{
    #region BC7

    // Partition tables: which subset (0 or 1, or 0/1/2) each of the 16 pixels belongs to.
    // From the BC7 spec (BPTC). Pixel i = (i%4, i/4).
    private static readonly byte[] Bc7PartTable2 =
    {
        0,0,1,1, 0,0,1,1, 0,0,1,1, 0,0,1,1, // 0
        0,0,0,1, 0,0,0,1, 0,0,0,1, 0,0,0,1, // 1
        0,1,1,1, 0,1,1,1, 0,1,1,1, 0,1,1,1, // 2
        0,0,0,1, 0,0,1,1, 0,0,1,1, 0,1,1,1, // 3
        0,0,0,0, 0,0,0,1, 0,0,0,1, 0,0,1,1, // 4
        0,0,1,1, 0,1,1,1, 0,1,1,1, 1,1,1,1, // 5
        0,0,0,1, 0,0,1,1, 0,1,1,1, 1,1,1,1, // 6
        0,0,0,0, 0,0,0,1, 0,0,1,1, 0,1,1,1, // 7
        0,0,0,0, 0,0,0,0, 0,0,0,1, 0,0,1,1, // 8
        0,0,1,1, 0,1,1,1, 1,1,1,1, 1,1,1,1, // 9
        0,0,0,0, 0,0,0,1, 0,1,1,1, 1,1,1,1, // 10
        0,0,0,0, 0,0,0,0, 0,0,0,1, 0,1,1,1, // 11
        0,0,0,1, 0,1,1,1, 1,1,1,1, 1,1,1,1, // 12
        0,0,0,0, 0,0,0,0, 1,1,1,1, 1,1,1,1, // 13
        0,0,0,0, 1,1,1,1, 1,1,1,1, 1,1,1,1, // 14
        0,0,0,0, 0,0,0,0, 0,0,0,0, 1,1,1,1, // 15
        0,0,0,0, 1,0,0,0, 1,1,1,0, 1,1,1,1, // 16
        0,1,1,1, 0,0,0,1, 0,0,0,0, 0,0,0,0, // 17
        0,0,0,0, 0,0,0,0, 1,0,0,0, 1,1,1,0, // 18
        0,1,1,1, 0,0,1,1, 0,0,0,1, 0,0,0,0, // 19
        0,0,1,1, 0,0,0,1, 0,0,0,0, 0,0,0,0, // 20
        0,0,0,0, 1,0,0,0, 1,1,0,0, 1,1,1,0, // 21
        0,0,0,0, 0,0,0,0, 1,0,0,0, 1,1,0,0, // 22
        0,1,1,1, 0,0,1,1, 0,0,1,1, 0,0,0,1, // 23
        0,0,1,1, 0,0,0,1, 0,0,0,1, 0,0,0,0, // 24
        0,0,0,0, 1,0,0,0, 1,0,0,0, 1,1,0,0, // 25
        0,1,1,0, 0,1,1,0, 0,1,1,0, 0,1,1,0, // 26
        0,0,1,1, 0,1,1,0, 0,1,1,0, 1,1,0,0, // 27
        0,0,0,1, 0,1,1,1, 1,1,1,0, 1,0,0,0, // 28
        0,0,0,0, 1,1,1,1, 1,1,1,1, 0,0,0,0, // 29
        0,1,1,1, 0,0,0,1, 1,0,0,0, 1,1,1,0, // 30
        0,0,1,1, 1,0,0,1, 1,0,0,1, 1,1,0,0, // 31
        0,1,0,1, 0,1,0,1, 0,1,0,1, 0,1,0,1, // 32
        0,0,0,0, 1,1,1,1, 0,0,0,0, 1,1,1,1, // 33
        0,1,0,1, 1,0,1,0, 0,1,0,1, 1,0,1,0, // 34
        0,0,1,1, 0,0,1,1, 1,1,0,0, 1,1,0,0, // 35
        0,0,1,1, 1,1,0,0, 0,0,1,1, 1,1,0,0, // 36
        0,1,0,1, 0,1,0,1, 1,0,1,0, 1,0,1,0, // 37
        0,1,1,0, 1,0,0,1, 0,1,1,0, 1,0,0,1, // 38
        0,1,0,1, 1,0,1,0, 1,0,1,0, 0,1,0,1, // 39
        0,1,1,1, 0,0,1,1, 1,1,0,0, 1,1,1,0, // 40
        0,0,0,1, 0,0,1,1, 1,1,0,0, 1,0,0,0, // 41
        0,0,1,1, 0,0,1,0, 0,1,0,0, 1,1,0,0, // 42
        0,0,1,1, 1,0,1,1, 1,1,0,1, 1,1,0,0, // 43
        0,1,1,0, 1,0,0,1, 1,0,0,1, 0,1,1,0, // 44
        0,0,1,1, 1,1,0,0, 1,1,0,0, 0,0,1,1, // 45
        0,1,1,0, 0,1,1,0, 1,0,0,1, 1,0,0,1, // 46
        0,0,0,0, 0,1,1,0, 0,1,1,0, 0,0,0,0, // 47
        0,1,0,0, 1,1,1,0, 0,1,0,0, 0,0,0,0, // 48
        0,0,1,0, 0,1,1,1, 0,0,1,0, 0,0,0,0, // 49
        0,0,0,0, 0,0,1,0, 0,1,1,1, 0,0,1,0, // 50
        0,0,0,0, 0,1,0,0, 1,1,1,0, 0,1,0,0, // 51
        0,1,1,0, 1,1,0,0, 1,0,0,1, 0,0,1,1, // 52
        0,0,1,1, 0,1,1,0, 1,1,0,0, 1,0,0,1, // 53
        0,1,1,0, 0,0,1,1, 1,0,0,1, 1,1,0,0, // 54
        0,0,1,1, 1,0,0,1, 1,1,0,0, 0,1,1,0, // 55
        0,1,1,0, 1,1,0,0, 1,1,0,0, 1,0,0,1, // 56
        0,1,1,0, 0,0,1,1, 0,0,1,1, 1,0,0,1, // 57
        0,1,1,1, 1,1,1,0, 1,0,0,0, 0,0,0,1, // 58
        0,0,0,1, 1,0,0,0, 1,1,1,0, 0,1,1,1, // 59
        0,0,0,0, 1,1,1,1, 0,0,1,1, 0,0,1,1, // 60
        0,0,1,1, 0,0,1,1, 1,1,1,1, 0,0,0,0, // 61
        0,0,1,0, 0,0,1,0, 1,1,1,0, 1,1,1,0, // 62
        0,1,0,0, 0,1,0,0, 0,1,1,1, 0,1,1,1, // 63
    };

    private static readonly byte[] Bc7PartTable3 =
    {
        0,0,1,1, 0,0,1,1, 0,2,2,1, 2,2,2,2, // 0
        0,0,0,1, 0,0,1,1, 2,2,1,1, 2,2,2,1, // 1
        0,0,0,0, 2,0,0,1, 2,2,1,1, 2,2,1,1, // 2
        0,2,2,2, 0,0,2,2, 0,0,1,1, 0,1,1,1, // 3
        0,0,0,0, 0,0,0,0, 1,1,2,2, 1,1,2,2, // 4
        0,0,0,0, 0,0,0,0, 0,0,0,0, 1,1,1,1, // 5
        0,0,1,2, 0,0,1,2, 0,0,1,2, 0,0,1,2, // 6
        0,1,1,2, 0,1,1,2, 0,1,1,2, 0,1,1,2, // 7
        0,1,2,2, 0,1,2,2, 0,1,2,2, 0,1,2,2, // 8
        0,0,1,1, 0,1,1,2, 1,1,2,2, 1,2,2,2, // 9
        0,0,1,1, 2,0,0,1, 2,2,0,0, 2,2,2,0, // 10
        0,0,0,1, 0,0,1,1, 2,2,1,1, 2,2,2,1, // 11
        0,0,0,0, 0,0,0,1, 0,0,1,1, 0,1,1,1, // 12
        0,1,1,1, 0,0,1,1, 0,0,0,1, 0,0,0,0, // 13
        0,0,0,0, 1,0,0,0, 1,1,0,0, 1,1,1,0, // 14
        0,0,0,0, 0,0,0,0, 2,0,0,0, 2,2,0,0, // 15
        0,0,0,0, 0,0,0,0, 0,0,0,0, 2,2,2,0, // 16
        0,0,0,0, 0,0,0,0, 0,2,2,2, 0,2,2,2, // 17
        0,0,2,2, 0,0,2,2, 0,0,2,2, 0,0,0,0, // 18
        0,0,0,2, 0,0,0,2, 0,0,0,2, 0,0,0,0, // 19
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 20
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 21
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 22
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 23
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 24
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 25
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 26
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 27
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 28
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 29
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 30
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 31
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 32
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 33
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 34
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 35
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 36
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 37
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 38
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 39
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 40
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 41
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 42
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 43
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 44
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 45
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 46
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 47
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 48
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 49
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 50
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 51
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 52
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 53
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 54
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 55
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 56
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 57
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 58
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 59
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 60
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 61
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 62
        0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, // 63
    };

    // Anchor indices: for each (partition, subset) pair, which pixel is the anchor
    // (gets one fewer index bit). Subset 0 anchor is always pixel 0.
    private static readonly int[] Bc7Anchor2 =
    {
        15,15,15,15,15,15,15,15, 15,15,15,15,15,15,15,15,
        15, 2, 8, 2, 2, 8, 8,15,  2, 8, 2, 2, 8, 8, 2, 2,
        15,15, 6, 8, 2, 8,15,15,  2, 8, 2, 2, 2,15,15, 6,
         6, 2, 6, 8,15,15, 2, 2, 15,15,15,15,15, 2, 2,15,
    };

    private static readonly int[] Bc7Anchor3 =
    {
        15,15,15,15,15,15,15,15, 15,15,15,15,15,15,15,15,
        15,15,15,15,15,15,15,15, 15,15,15,15,15,15,15,15,
        15, 2,15,15, 2, 8, 2,15,  2, 8,15,15,15,15,15,15,
        15, 2, 2, 8, 8, 2, 2, 2,  2, 8, 2, 2, 2, 2, 2,15,
    };

    // BC7 mode table: [mode] = (subsets, partitionBits, rotationBits, indexSelBits,
    //   colorBits, alphaBits, pBits, hasAlpha, indexBits, modeBits)
    private static readonly (int subsets, int partBits, int rotBits, int idxSelBits,
        int colorBits, int alphaBits, int pBits, bool hasAlpha, int idxBits, int modeBits)[]
        Bc7Modes =
    {
        (2, 4, 0, 0, 4, 0, 1, false, 3, 1),  // mode 0
        (2, 6, 0, 0, 6, 0, 0, false, 3, 2),  // mode 1
        (3, 6, 0, 0, 5, 0, 0, false, 2, 3),  // mode 2
        (2, 6, 0, 0, 7, 0, 1, false, 2, 4),  // mode 3
        (1, 0, 2, 1, 5, 6, 0, true,  2, 5),  // mode 4
        (1, 0, 2, 0, 7, 8, 0, true,  2, 6),  // mode 5
        (1, 0, 0, 0, 7, 7, 1, true,  4, 7),  // mode 6
        (2, 6, 0, 0, 5, 5, 1, true,  2, 8),  // mode 7
    };

    /// <summary>
    /// Decode BC7 (BPTC, 16 bytes per 4×4 block) to RGBA32.
    /// Handles all 8 BC7 modes including partition patterns, endpoint unquantization,
    /// and optional alpha channel.
    /// </summary>
    public static byte[] DecodeBC7(byte[] src, int width, int height) => DecodeBC7(src, width, height, parallel: true);

    /// <summary>
    /// Plan 2238: a map at least this many blocks big (1,024 blocks, a 128 x 128 map) decodes its block rows on the thread pool. A block writes only its own
    /// 4 x 4 pixels and reads only its own 16 bytes, so the rows are independent and the result is the same bytes in any order.
    /// </summary>
    internal const int ParallelBlockThreshold = 1024;

    /// <summary>
    /// <see cref="DecodeBC7(byte[], int, int)"/>; <paramref name="parallel"/> false decodes the rows one after another (the tests compare the two).
    /// </summary>
    public static byte[] DecodeBC7(byte[] src, int width, int height, bool parallel)
    {
        Guard.ThrowIfNull(src);
        if (width <= 0 || height <= 0)
            throw new ArgumentException("width and height must be positive");

        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        int expectedBytes = blocksX * blocksY * 16;
        if (src.Length < expectedBytes)
            throw new ArgumentException(
                $"BC7 data too short: expected {expectedBytes} bytes for {blocksX}×{blocksY} blocks, got {src.Length}");

        var dst = new byte[width * height * 4];

        if (parallel && blocksY > 1 && blocksX * blocksY >= ParallelBlockThreshold)
            System.Threading.Tasks.Parallel.For(0, blocksY, by => DecodeBC7Row(src, dst, by, blocksX, width, height));
        else
            for (int by = 0; by < blocksY; by++)
                DecodeBC7Row(src, dst, by, blocksX, width, height);

        return dst;
    }

    private static void DecodeBC7Row(byte[] src, byte[] dst, int by, int blocksX, int width, int height)
    {
        for (int bx = 0; bx < blocksX; bx++)
        {
            int blockOffset = (by * blocksX + bx) * 16;
            DecodeBC7Block(src, blockOffset, dst, bx * 4, by * 4, width, height);
        }
    }

    private static void DecodeBC7Block(
        byte[] src, int srcOffset,
        byte[] dst, int pixelX, int pixelY,
        int width, int height)
    {
        // Read 16 bytes as a bit buffer
        Span<byte> block = stackalloc byte[16];
        for (int i = 0; i < 16; i++)
            block[i] = src[srcOffset + i];

        var br = new BC7BitReader(block);

        // Detect mode: find first set bit (modes 0-7)
        int mode = -1;
        for (int m = 0; m < 8; m++)
        {
            if (br.ReadBit() != 0) { mode = m; break; }
        }
        if (mode < 0) return; // empty block (all zeros) — leave as black

        var m_ = Bc7Modes[mode];

        // Read block-level fields
        int partition = m_.partBits > 0 ? br.Read(m_.partBits) : 0;
        int rotation = m_.rotBits > 0 ? br.Read(m_.rotBits) : 0;
        int indexSel = m_.idxSelBits > 0 ? br.Read(m_.idxSelBits) : 0;

        int numSubsets = m_.subsets;
        var partTable = numSubsets == 3 ? Bc7PartTable3 : Bc7PartTable2;

        // Read color endpoints: for each component, read all subset pairs
        // Order: all R0, all R1, all G0, all G1, all B0, all B1
        int[,] epC = new int[numSubsets, 6]; // [subset][0=R0, 1=R1, 2=G0, 3=G1, 4=B0, 5=B1]
        for (int ch = 0; ch < 6; ch++)
            for (int s = 0; s < numSubsets; s++)
                epC[s, ch] = br.Read(m_.colorBits);

        // Read alpha endpoints (for all modes with alpha channel)
        int[,] epA = new int[numSubsets, 2];
        if (m_.hasAlpha && m_.alphaBits > 0)
        {
            for (int s = 0; s < numSubsets; s++)
            {
                epA[s, 0] = br.Read(m_.alphaBits);
                epA[s, 1] = br.Read(m_.alphaBits);
            }
        }

        // Read p-bits
        int[] pBits = new int[numSubsets * 2];
        if (m_.pBits > 0)
        {
            int count = m_.pBits * numSubsets;
            for (int i = 0; i < count; i++)
                pBits[i] = br.Read(1);
        }

        // Finalize endpoints: apply p-bits and unquantize to 8-bit
        byte[] eR0 = new byte[numSubsets], eR1 = new byte[numSubsets];
        byte[] eG0 = new byte[numSubsets], eG1 = new byte[numSubsets];
        byte[] eB0 = new byte[numSubsets], eB1 = new byte[numSubsets];
        byte[] eA0 = new byte[numSubsets], eA1 = new byte[numSubsets];

        for (int s = 0; s < numSubsets; s++)
        {
            int cBits = m_.colorBits;
            int aBits = m_.hasAlpha ? (m_.alphaBits > 0 && m_.alphaBits != m_.colorBits ? m_.alphaBits : cBits) : 0;

            int r0 = epC[s, 0], r1 = epC[s, 1];
            int g0 = epC[s, 2], g1 = epC[s, 3];
            int b0 = epC[s, 4], b1 = epC[s, 5];

            if (m_.pBits > 0)
            {
                if (m_.pBits == 1)
                {
                    // Shared p-bit: append same bit to all endpoints
                    int p = pBits[s];
                    r0 = (r0 << 1) | p; r1 = (r1 << 1) | p;
                    g0 = (g0 << 1) | p; g1 = (g1 << 1) | p;
                    b0 = (b0 << 1) | p; b1 = (b1 << 1) | p;
                    cBits++;
                    if (aBits > 0) { eA0[s] = Bc7Unquant((epA[s, 0] << 1) | p, aBits + 1); eA1[s] = Bc7Unquant((epA[s, 1] << 1) | p, aBits + 1); }
                }
                else
                {
                    // Unique p-bits: one per endpoint
                    int p0 = pBits[s * 2], p1 = pBits[s * 2 + 1];
                    r0 = (r0 << 1) | p0; r1 = (r1 << 1) | p1;
                    g0 = (g0 << 1) | p0; g1 = (g1 << 1) | p1;
                    b0 = (b0 << 1) | p0; b1 = (b1 << 1) | p1;
                    cBits++;
                    if (aBits > 0) { eA0[s] = Bc7Unquant((epA[s, 0] << 1) | p0, aBits + 1); eA1[s] = Bc7Unquant((epA[s, 1] << 1) | p1, aBits + 1); }
                }
            }
            else if (aBits > 0 && m_.alphaBits > 0 && m_.alphaBits != m_.colorBits)
            {
                eA0[s] = Bc7Unquant(epA[s, 0], aBits);
                eA1[s] = Bc7Unquant(epA[s, 1], aBits);
            }

            eR0[s] = Bc7Unquant(r0, cBits);
            eR1[s] = Bc7Unquant(r1, cBits);
            eG0[s] = Bc7Unquant(g0, cBits);
            eG1[s] = Bc7Unquant(g1, cBits);
            eB0[s] = Bc7Unquant(b0, cBits);
            eB1[s] = Bc7Unquant(b1, cBits);

            if (aBits == 0) { eA0[s] = 255; eA1[s] = 255; }
        }

        // Read indices
        int cIdxBits = m_.idxBits;
        int aIdxBits = (m_.hasAlpha && m_.idxBits > 0) ? m_.idxBits : 0;

        // For modes with index_selection=1, the anchor bit assignment swaps:
        // color indices have no anchor reduction, alpha anchor gets reduced bits.
        bool swapAnchor = (indexSel == 1);

        int[] cIndices = new int[16];
        int[] aIndices = new int[16];

        // Color indices: 4 bits per pixel (3 for anchor of subset 0)
        for (int i = 0; i < 16; i++)
        {
            int subset = numSubsets > 1 ? partTable[partition * 16 + i] : 0;
            bool isAnchor = (subset == 0 && i == 0);
            int bits = (isAnchor && !swapAnchor) ? cIdxBits - 1 : cIdxBits;
            cIndices[i] = br.Read(bits);
        }

        // Alpha indices
        if (aIdxBits > 0)
        {
            for (int i = 0; i < 16; i++)
            {
                int subset = numSubsets > 1 ? partTable[partition * 16 + i] : 0;
                bool isAnchor = (subset == 0 && i == 0);
                int bits = (isAnchor && swapAnchor) ? aIdxBits - 1 : aIdxBits;
                aIndices[i] = br.Read(bits);
            }
        }

        // Decode pixels
        for (int i = 0; i < 16; i++)
        {
            int px = i % 4, py = i / 4;
            int dstX = pixelX + px, dstY = pixelY + py;
            if (dstX >= width || dstY >= height) continue;

            int subset = numSubsets > 1 ? partTable[partition * 16 + i] : 0;

            int ci = cIndices[i];
            int ai = aIdxBits > 0 ? aIndices[i] : 0;

            // When index_selection=1, swap color and alpha index roles
            if (swapAnchor) { (ci, ai) = (ai, ci); }

            byte r = Bc7Interp(eR0[subset], eR1[subset], ci, cIdxBits);
            byte g = Bc7Interp(eG0[subset], eG1[subset], ci, cIdxBits);
            byte b = Bc7Interp(eB0[subset], eB1[subset], ci, cIdxBits);
            byte a = aIdxBits > 0 ? Bc7Interp(eA0[subset], eA1[subset], ai, aIdxBits) : (byte)255;

            // Apply rotation: 1=R←A, 2=G←A, 3=B←A
            switch (rotation)
            {
                case 1: (a, r) = (r, a); break;
                case 2: (a, g) = (g, a); break;
                case 3: (a, b) = (b, a); break;
            }

            int off = (dstY * width + dstX) * 4;
            dst[off] = r; dst[off + 1] = g; dst[off + 2] = b; dst[off + 3] = a;
        }
    }

    private static byte Bc7Unquant(int v, int bits)
    {
        if (bits >= 8) return (byte)(v >> (bits - 8));
        // Replicate high bits into low bits to fill 8 bits
        return (byte)((v << (8 - bits)) | (v >> (2 * bits - 8)));
    }

    private static byte Bc7Interp(byte e0, byte e1, int index, int indexBits)
    {
        // BC7 interpolation weights for 2-bit indices (3-bit index values 0-7)
        Span<ushort> w2 = stackalloc ushort[] { 0, 21, 43, 64 };
        // Weights for 4-bit indices (values 0-15)
        Span<ushort> w4 = stackalloc ushort[]
        {
            0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64
        };

        ushort w = indexBits == 2 ? w2[index] : w4[index];
        int v = (64 - w) * e0 + w * e1 + 32;
        return (byte)(v >> 6);
    }

    private ref struct BC7BitReader
    {
        private readonly Span<byte> _data;
        private int _pos;

        public BC7BitReader(Span<byte> data) { _data = data; _pos = 0; }

        public int ReadBit()
        {
            if (_pos >= 128) return 0;
            int val = (_data[_pos >> 3] >> (_pos & 7)) & 1;
            _pos++;
            return val;
        }

        public int Read(int count)
        {
            int val = 0;
            for (int i = 0; i < count; i++)
                val |= ReadBit() << i;
            return val;
        }
    }

    #endregion

    /// <summary>
    /// Decode BC4 (single-channel, 8 bytes per 4×4 block) to RGBA32.
    /// The red channel value is replicated to R, G, B with A=255.
    /// Handles both the 8-value interpolation (red0 > red1) and 6-value mode.
    /// </summary>
    /// <param name="src">Raw BC4 block data.</param>
    /// <param name="width">Texture width in pixels.</param>
    /// <param name="height">Texture height in pixels.</param>
    /// <returns>RGBA32 pixel data (width × height × 4 bytes).</returns>
    public static byte[] DecodeBC4(byte[] src, int width, int height)
    {
        Guard.ThrowIfNull(src);
        if (width <= 0 || height <= 0)
            throw new ArgumentException("width and height must be positive");

        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        int expectedBytes = blocksX * blocksY * 8;
        if (src.Length < expectedBytes)
            throw new ArgumentException(
                $"BC4 data too short: expected {expectedBytes} bytes for {blocksX}×{blocksY} blocks, got {src.Length}");

        var dst = new byte[width * height * 4];

        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                int blockOffset = (by * blocksX + bx) * 8;
                DecodeBC4Block(src, blockOffset, dst, bx * 4, by * 4, width, height);
            }
        }

        return dst;
    }

    private static void DecodeBC4Block(
        byte[] src, int srcOffset,
        byte[] dst, int pixelX, int pixelY,
        int width, int height)
    {
        byte red0 = src[srcOffset];
        byte red1 = src[srcOffset + 1];

        // Build the 8-value lookup table
        Span<byte> values = stackalloc byte[8];
        values[0] = red0;
        values[1] = red1;

        if (red0 > red1)
        {
            // 8-value interpolation
            values[2] = (byte)((6 * red0 + 1 * red1 + 3) / 7);
            values[3] = (byte)((5 * red0 + 2 * red1 + 3) / 7);
            values[4] = (byte)((4 * red0 + 3 * red1 + 3) / 7);
            values[5] = (byte)((3 * red0 + 4 * red1 + 3) / 7);
            values[6] = (byte)((2 * red0 + 5 * red1 + 3) / 7);
            values[7] = (byte)((1 * red0 + 6 * red1 + 3) / 7);
        }
        else
        {
            // 6-value interpolation
            values[2] = (byte)((4 * red0 + 1 * red1 + 2) / 5);
            values[3] = (byte)((3 * red0 + 2 * red1 + 2) / 5);
            values[4] = (byte)((2 * red0 + 3 * red1 + 2) / 5);
            values[5] = (byte)((1 * red0 + 4 * red1 + 2) / 5);
            values[6] = 0;
            values[7] = 255;
        }

        // Read 48 bits of indices (3 bits per pixel, 16 pixels)
        // Packed as 6 bytes, LSB first
        ulong indexBits = 0;
        for (int i = 0; i < 6; i++)
            indexBits |= (ulong)src[srcOffset + 2 + i] << (i * 8);

        // Decode each pixel in the 4×4 block
        for (int py = 0; py < 4; py++)
        {
            for (int px = 0; px < 4; px++)
            {
                int pixelIndex = py * 4 + px;
                int code = (int)(indexBits >> (pixelIndex * 3)) & 0x7;
                byte red = values[code];

                int dstX = pixelX + px;
                int dstY = pixelY + py;
                if (dstX < width && dstY < height)
                {
                    int dstOffset = (dstY * width + dstX) * 4;
                    dst[dstOffset] = red;
                    dst[dstOffset + 1] = red;
                    dst[dstOffset + 2] = red;
                    dst[dstOffset + 3] = 255;
                }
            }
        }
    }
}
