// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the docs/14 §7.13 map-asset reader. Builds synthetic instances by hand rather than a
/// full SerializedFile — the existing scene-reader tests avoid that plumbing too (see
/// SceneTextureTests's FullBodyDataTests). Each test targets one of the four corpus-validated
/// identities SceneMapAsset.Parse enforces as a hard failure, per docs/14 §7.13.1.
/// </summary>
public class SceneMapAssetTests
{
    /// <summary>
    /// Builds one instance's bytes starting at offset 0 (so customDataStart = 0 and all alignment
    /// is absolute), laid out exactly as docs/14 §7.13.1 specifies. Returns the full byte array;
    /// its length is objEnd.
    /// </summary>
    private static byte[] BuildInstance(string name, int width, int height, int bytesPerTexel,
        byte[] payload, int? formatVersionOverride = null, int? payloadLengthOverride = null,
        int? rowStrideOverride = null, bool truncate = false)
    {
        var bytes = new List<byte>();

        bytes.AddRange(BitConverter.GetBytes(formatVersionOverride ?? 1));

        var nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
        bytes.AddRange(BitConverter.GetBytes(nameBytes.Length));
        bytes.AddRange(nameBytes);
        while (bytes.Count % 4 != 0)
            bytes.Add(0);

        bytes.AddRange(BitConverter.GetBytes(width));
        bytes.AddRange(BitConverter.GetBytes(height));
        bytes.AddRange(BitConverter.GetBytes(bytesPerTexel));
        bytes.AddRange(BitConverter.GetBytes(payloadLengthOverride ?? payload.Length));
        bytes.AddRange(payload);
        bytes.AddRange(BitConverter.GetBytes(rowStrideOverride ?? width * bytesPerTexel));

        if (truncate)
            bytes.RemoveRange(bytes.Count - 4, 4); // drop the trailing rowStride int32

        return bytes.ToArray();
    }

    [Fact]
    public void WellFormed_ParsesAllFields_and_name_and_object_name_are_independent()
    {
        // Plan 2218 merge: the name/object-name independence (was NameAndObjectName_AreIndependent) runs here.
        NameAndObjectName_AreIndependent();

        var payload = new byte[] { 10, 20, 30, 40 }; // 2x2, bpp 1
        var data = BuildInstance("kerbin_height_new", 2, 2, 1, payload);

        var result = SceneMapAsset.Parse(data, 0, data.Length, "kerbin_height_new");

        Assert.NotNull(result);
        Assert.Equal("kerbin_height_new", result!.Name);
        Assert.Equal("kerbin_height_new", result.ObjectName);
        Assert.Equal(2, result.Width);
        Assert.Equal(2, result.Height);
        Assert.Equal(1, result.BytesPerTexel);
        Assert.Equal(payload, result.Payload);
    }

    private static void NameAndObjectName_AreIndependent()
    {
        // Mirrors the Duna case (docs/14 §7.13.2): inner name and m_Name genuinely disagree.
        var payload = new byte[] { 1, 2, 3, 4 };
        var data = BuildInstance("desertplanet_height2", 2, 2, 1, payload);

        var result = SceneMapAsset.Parse(data, 0, data.Length, "desertplanet_height");

        Assert.NotNull(result);
        Assert.Equal("desertplanet_height2", result!.Name);
        Assert.Equal("desertplanet_height", result.ObjectName);
    }

    [Fact]
    public void Malformed_instances_return_null_formatVersion_payloadLength_rowStride_and_truncation()
    {
        // Plan 2218 merge: four hard-failure identities, one instance each, all must reject.
        var payload = new byte[] { 1, 2, 3, 4 };
        // formatVersion other than 1.
        var version = BuildInstance("x", 2, 2, 1, payload, formatVersionOverride: 2);
        Assert.Null(SceneMapAsset.Parse(version, 0, version.Length, "x"));
        // Declares a payloadLength that doesn't equal width * height * bpp (2*2*1=4).
        var length = BuildInstance("x", 2, 2, 1, payload, payloadLengthOverride: 5);
        Assert.Null(SceneMapAsset.Parse(length, 0, length.Length, "x"));
        // width * bpp = 2, but the trailing int32 claims 99.
        var stride = BuildInstance("x", 2, 2, 1, payload, rowStrideOverride: 99);
        Assert.Null(SceneMapAsset.Parse(stride, 0, stride.Length, "x"));
        // Truncated: the trailing rowStride int32 is missing, so exact consumption fails.
        var truncated = BuildInstance("x", 2, 2, 1, payload, truncate: true);
        Assert.Null(SceneMapAsset.Parse(truncated, 0, truncated.Length, "x"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(5)]
    public void BytesPerTexelOutOfRange_ReturnsNull(int bpp)
    {
        var payload = new byte[8];
        // Build with bpp=1 layout but override the field directly via a custom instance,
        // since BuildInstance's payload sizing assumes a valid bpp — construct manually instead.
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes(1)); // formatVersion
        var nameBytes = System.Text.Encoding.ASCII.GetBytes("x");
        bytes.AddRange(BitConverter.GetBytes(nameBytes.Length));
        bytes.AddRange(nameBytes);
        while (bytes.Count % 4 != 0) bytes.Add(0);
        bytes.AddRange(BitConverter.GetBytes(2)); // width
        bytes.AddRange(BitConverter.GetBytes(2)); // height
        bytes.AddRange(BitConverter.GetBytes(bpp)); // bytesPerTexel (out of range)
        bytes.AddRange(BitConverter.GetBytes(0)); // payloadLength (irrelevant, should fail before this matters)

        Assert.Null(SceneMapAsset.Parse(bytes.ToArray(), 0, bytes.Count, "x"));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    public void NonPositiveDimensions_ReturnsNull(int width, int height)
    {
        var payload = Array.Empty<byte>();
        var data = BuildInstance("x", width, height, 1, payload, payloadLengthOverride: 0);

        Assert.Null(SceneMapAsset.Parse(data, 0, data.Length, "x"));
    }
}
