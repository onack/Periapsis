// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Text;
using Xunit;
using Periapsis.Data.Cache;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

public class DecodedTextureCacheTests
{
    private readonly string _tempDir;

    public DecodedTextureCacheTests()
    {
        _tempDir = Path.Combine(TestTemp.Root, $"DecodedTextureCache_Test_{Guid.NewGuid()}");
        Directory.CreateDirectory(_tempDir);
    }

    private string GetTestFilePath(string name) => Path.Combine(_tempDir, name);

    #region Round-trip tests

    [Fact]
    public void RoundTrip_RawBlockData_and_RGBA32_PreserveAllFields()
    {
        // Arrange
        var rawData = new byte[] { 0xFF, 0x00, 0xAA, 0x55, 0x11, 0x22, 0x33, 0x44 };
        var rawTexture = new DecodedTexture(rawData, 512, 256, DecodedFormat.RawBlockData, 42);
        var rawPath = GetTestFilePath("test_raw.blob");

        var rgbaData = new byte[256 * 4]; // 256 RGBA32 pixels
        Random.Shared.NextBytes(rgbaData);
        var rgbaTexture = new DecodedTexture(rgbaData, 16, 16, DecodedFormat.RGBA32, 7);
        var rgbaPath = GetTestFilePath("test_rgba.blob");

        // Act
        var rawSaved = DecodedTextureCache.SaveTexture(rawPath, rawTexture);
        var rawLoaded = DecodedTextureCache.LoadTexture(rawPath);
        var rgbaSaved = DecodedTextureCache.SaveTexture(rgbaPath, rgbaTexture);
        var rgbaLoaded = DecodedTextureCache.LoadTexture(rgbaPath);

        // Assert
        Assert.True(rawSaved);
        Assert.NotNull(rawLoaded);
        Assert.Equal(512, rawLoaded.Width);
        Assert.Equal(256, rawLoaded.Height);
        Assert.Equal(DecodedFormat.RawBlockData, rawLoaded.Format);
        Assert.Equal(42, rawLoaded.SourceFormat);
        Assert.Equal(rawData, rawLoaded.PixelData);

        Assert.True(rgbaSaved);
        Assert.NotNull(rgbaLoaded);
        Assert.Equal(16, rgbaLoaded.Width);
        Assert.Equal(16, rgbaLoaded.Height);
        Assert.Equal(DecodedFormat.RGBA32, rgbaLoaded.Format);
        Assert.Equal(7, rgbaLoaded.SourceFormat);
        Assert.Equal(rgbaData, rgbaLoaded.PixelData);
    }

    [Fact]
    public void RoundTrip_LargePayload_PreservesData()
    {
        // Arrange
        var originalData = new byte[1024 * 1024]; // 1MB
        Random.Shared.NextBytes(originalData);
        var texture = new DecodedTexture(originalData, 1024, 1024, DecodedFormat.RawBlockData, 99);
        var cachePath = GetTestFilePath("test_large.blob");

        // Act
        var saved = DecodedTextureCache.SaveTexture(cachePath, texture);
        var loaded = DecodedTextureCache.LoadTexture(cachePath);

        // Assert
        Assert.True(saved);
        Assert.NotNull(loaded);
        Assert.Equal(originalData.Length, loaded.PixelData.Length);
        Assert.Equal(originalData, loaded.PixelData);
    }

    #endregion

    #region Mip count tests

    [Fact]
    public void RoundTrip_RGBA32_WithMips_PreservesMipCount()
    {
        // Arrange: create RGBA32 texture with multiple mip levels
        // 16x16 base, then 8x8, 4x4, 2x2, 1x1 = 256 + 64 + 16 + 4 + 1 = 341 pixels = 1364 bytes
        var baseSize = 16 * 16 * 4; // 1024 bytes
        var mip1Size = 8 * 8 * 4;   // 256 bytes
        var mip2Size = 4 * 4 * 4;   // 64 bytes
        var mip3Size = 2 * 2 * 4;   // 16 bytes
        var mip4Size = 1 * 1 * 4;   // 4 bytes
        var totalSize = baseSize + mip1Size + mip2Size + mip3Size + mip4Size;

        var originalData = new byte[totalSize];
        Random.Shared.NextBytes(originalData);
        var mipCount = 5;

        var texture = new DecodedTexture(originalData, 16, 16, DecodedFormat.RGBA32, 0, mipCount);
        var cachePath = Path.Combine(TestTemp.Root, $"test_mips_{Guid.NewGuid()}.blob");

        // Act
        var saved = DecodedTextureCache.SaveTexture(cachePath, texture);
        var loaded = DecodedTextureCache.LoadTexture(cachePath);

        // Assert
        Assert.True(saved);
        Assert.NotNull(loaded);
        Assert.Equal(mipCount, loaded.MipCount);
        Assert.Equal(originalData, loaded.PixelData);

        // Cleanup
        try { File.Delete(cachePath); } catch { }
    }

    [Fact]
    public void PayloadSizeMismatch_RGBA32_TreatsAsMiss()
    {
        // Arrange: write a blob with RGBA32 format and one mip count, but wrong payload size
        var cachePath = Path.Combine(TestTemp.Root, $"test_mismatch_{Guid.NewGuid()}.blob");
        var width = 16;
        var height = 16;
        var correctMipCount = 5;
        var wrongPayload = new byte[1000]; // Intentionally wrong size
        Random.Shared.NextBytes(wrongPayload);

        using (var stream = new FileStream(cachePath, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Magic
            writer.Write(2); // Revision 2 (with mip count)
            writer.Write(width);
            writer.Write(height);
            writer.Write(1); // DecodedFormat.RGBA32
            writer.Write(0); // Source format
            writer.Write(correctMipCount);
            writer.Write(wrongPayload.Length); // Wrong: says 1000 bytes
            writer.Write(wrongPayload);
        }

        // Act
        var loaded = DecodedTextureCache.LoadTexture(cachePath);

        // Assert
        Assert.Null(loaded); // Should treat size mismatch as cache miss

        // Cleanup
        try { File.Delete(cachePath); } catch { }
    }

    [Fact]
    public void PayloadSizeMatch_RGBA32_Succeeds()
    {
        // Arrange: write a blob with RGBA32 format and correct payload size for mip count
        var cachePath = Path.Combine(TestTemp.Root, $"test_correct_size_{Guid.NewGuid()}.blob");
        var width = 16;
        var height = 16;
        var mipCount = 5;
        var correctSize = (16*16 + 8*8 + 4*4 + 2*2 + 1*1) * 4;
        var payload = new byte[correctSize];
        Random.Shared.NextBytes(payload);

        using (var stream = new FileStream(cachePath, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Magic
            writer.Write(2); // Revision 2 (with mip count)
            writer.Write(width);
            writer.Write(height);
            writer.Write(1); // DecodedFormat.RGBA32
            writer.Write(0); // Source format
            writer.Write(mipCount);
            writer.Write(payload.Length); // Correct size
            writer.Write(payload);
        }

        // Act
        var loaded = DecodedTextureCache.LoadTexture(cachePath);

        // Assert
        Assert.NotNull(loaded);
        Assert.Equal(width, loaded.Width);
        Assert.Equal(height, loaded.Height);
        Assert.Equal(mipCount, loaded.MipCount);
        Assert.Equal(payload, loaded.PixelData);

        // Cleanup
        try { File.Delete(cachePath); } catch { }
    }

    #endregion

    #region Revision tests

    [Fact]
    public void RevisionMismatch_TreatsAsExpiredEntry()
    {
        // Arrange: manually write a blob with a different revision number
        var cachePath = GetTestFilePath("test_wrong_revision.blob");
        var width = 128;
        var height = 64;
        var payload = new byte[] { 1, 2, 3, 4, 5 };

        using (var stream = new FileStream(cachePath, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            // Write magic (correct)
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 });
            // Write wrong revision (assuming FormatRevision is 1)
            writer.Write(2);
            // Write valid data after wrong revision
            writer.Write(width);
            writer.Write(height);
            writer.Write(0); // DecodedFormat.RawBlockData
            writer.Write(10);
            writer.Write(payload.Length);
            writer.Write(payload);
        }

        // Act
        var loaded = DecodedTextureCache.LoadTexture(cachePath);

        // Assert
        Assert.Null(loaded); // Wrong revision is a miss
    }

    #endregion

    #region Corruption and truncation tests

    [Fact]
    public void BadMagic_InvalidFormat_and_TruncatedPayload_ReturnMiss()
    {
        // Wrong magic bytes
        var badMagic = GetTestFilePath("test_bad_magic.blob");
        using (var stream = new FileStream(badMagic, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0xBA, 0xDA, 0xBA, 0xDA }); // Wrong magic
        }
        Assert.Null(DecodedTextureCache.LoadTexture(badMagic));

        // Correct magic, invalid DecodedFormat enum value
        var invalidFormat = GetTestFilePath("test_invalid_format.blob");
        using (var stream = new FileStream(invalidFormat, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Correct magic
            writer.Write(1); // Correct revision
            writer.Write(128); // Width
            writer.Write(64);  // Height
            writer.Write(999); // Invalid DecodedFormat value
        }
        Assert.Null(DecodedTextureCache.LoadTexture(invalidFormat));

        // Payload length says 100 bytes, only 50 written
        var truncated = GetTestFilePath("test_truncated.blob");
        using (var stream = new FileStream(truncated, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Magic
            writer.Write(1); // Revision
            writer.Write(128); // Width
            writer.Write(64);  // Height
            writer.Write(0); // DecodedFormat.RawBlockData
            writer.Write(10); // Source format
            writer.Write(100); // Payload length (say 100 bytes)
            writer.Write(new byte[50]); // But only write 50 bytes (truncated)
        }
        Assert.Null(DecodedTextureCache.LoadTexture(truncated));
    }

    [Fact]
    public void Garbage_empty_nonexistent_or_null_path_files_ReturnMiss()
    {
        var garbagePath = GetTestFilePath("test_garbage.blob");
        var garbage = new byte[200];
        Random.Shared.NextBytes(garbage);
        File.WriteAllBytes(garbagePath, garbage);
        Assert.Null(DecodedTextureCache.LoadTexture(garbagePath));

        var emptyPath = GetTestFilePath("test_empty.blob");
        File.WriteAllText(emptyPath, string.Empty);
        Assert.Null(DecodedTextureCache.LoadTexture(emptyPath));

        Assert.Null(DecodedTextureCache.LoadTexture(GetTestFilePath("nonexistent.blob")));

        Assert.Null(DecodedTextureCache.LoadTexture(null!)); // deliberate null
    }

    #endregion

    #region Null and empty input tests

    [Fact]
    public void SaveTexture_NullTextureOrNullPath_ReturnsFalse()
    {
        Assert.False(DecodedTextureCache.SaveTexture(GetTestFilePath("test.blob"), null!)); // deliberate null: the test is about null handling

        var texture = new DecodedTexture(new byte[] { 1, 2, 3 }, 1, 1, DecodedFormat.RawBlockData, 0);
        Assert.False(DecodedTextureCache.SaveTexture(null!, texture)); // deliberate null
    }

    #endregion

    #region Dimension and payload validation tests

    [Fact]
    public void CorruptedBlob_ZeroOrNegativeDimensionsOrPayloadLength_ReturnMiss()
    {
        // Zero width
        var zeroWidth = GetTestFilePath("test_zero_width.blob");
        using (var stream = new FileStream(zeroWidth, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Magic
            writer.Write(1); // Revision
            writer.Write(0); // Width = 0 (invalid)
            writer.Write(64); // Height
        }
        Assert.Null(DecodedTextureCache.LoadTexture(zeroWidth));

        // Negative height
        var negativeHeight = GetTestFilePath("test_negative_height.blob");
        using (var stream = new FileStream(negativeHeight, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Magic
            writer.Write(1); // Revision
            writer.Write(128); // Width
            writer.Write(-64); // Height = negative (invalid)
        }
        Assert.Null(DecodedTextureCache.LoadTexture(negativeHeight));

        // Zero and negative payload length
        var zeroPayload = GetTestFilePath("test_zero_payload.blob");
        using (var stream = new FileStream(zeroPayload, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Magic
            writer.Write(1); // Revision
            writer.Write(128); // Width
            writer.Write(64);  // Height
            writer.Write(0); // DecodedFormat.RawBlockData
            writer.Write(10); // Source format
            writer.Write(0); // Payload length = 0 (invalid)
        }
        Assert.Null(DecodedTextureCache.LoadTexture(zeroPayload));

        var negativePayload = GetTestFilePath("test_negative_payload.blob");
        using (var stream = new FileStream(negativePayload, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new byte[] { 0x50, 0x58, 0x54, 0x43 }); // Magic
            writer.Write(1); // Revision
            writer.Write(128); // Width
            writer.Write(64);  // Height
            writer.Write(0); // DecodedFormat.RawBlockData
            writer.Write(10); // Source format
            writer.Write(-1); // Payload length = negative (invalid)
        }
        Assert.Null(DecodedTextureCache.LoadTexture(negativePayload));
    }

    #endregion
}
