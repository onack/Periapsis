// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Threading;
using Xunit;
using Newtonsoft.Json;
using Periapsis.Data.Cache;

namespace Periapsis.Data.Tests;

[Trait("Tier", "Slow")]
public class CacheManagerTests
{
    private class MockCachePathProvider : ICachePathProvider
    {
        private readonly string _rootPath;

        public MockCachePathProvider(string rootPath)
        {
            _rootPath = rootPath;
        }

        public string GetCacheRootPath() => _rootPath;
    }

    private string _testCacheRoot;
    private string _testSourceDir;

    public CacheManagerTests()
    {
        _testCacheRoot = Path.Combine(
            TestTemp.Root,
            "PeriapsisTests",
            $"CacheManager_{Guid.NewGuid()}");
        _testSourceDir = Path.Combine(
            TestTemp.Root,
            "PeriapsisTests",
            $"SourceDir_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testCacheRoot);
        Directory.CreateDirectory(_testSourceDir);
    }

    ~CacheManagerTests()
    {
        foreach (var dir in new[] { _testCacheRoot, _testSourceDir })
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    // Swallow errors during cleanup
                }
            }
        }
    }

    private string CreateTestSourceFile(string name)
    {
        var path = Path.Combine(_testSourceDir, name);
        File.WriteAllText(path, $"Test content for {name}");
        return path;
    }

    private string CreateTestContainerFile(string name)
    {
        var path = Path.Combine(_testSourceDir, name);
        File.WriteAllBytes(path, new byte[] { 0x50, 0x4B, 0x03, 0x04 }); // ZIP signature
        return path;
    }

    #region Container+name keying tests

    [Fact]
    public void GenerateCacheKeyForNamedEntry_DifferentNamesGiveDifferentKeys_SameNameGivesTheSameKey()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var containerPath = CreateTestContainerFile("textures.ksp");

        // Act
        var key1 = manager.GenerateCacheKeyForNamedEntry(containerPath, "texture_a");
        var key2 = manager.GenerateCacheKeyForNamedEntry(containerPath, "texture_b");
        var key1Again = manager.GenerateCacheKeyForNamedEntry(containerPath, "texture_a");

        // Assert
        Assert.NotEmpty(key1);
        Assert.NotEmpty(key2);
        Assert.NotEqual(key1, key2);
        Assert.Equal(key1, key1Again);
    }

    [Fact]
    public void GenerateCacheKeyForNamedEntry_ContainerMtimeChange_InvalidatesBothNames()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var containerPath = CreateTestContainerFile("textures.ksp");

        var key1Before = manager.GenerateCacheKeyForNamedEntry(containerPath, "texture_a");
        var key2Before = manager.GenerateCacheKeyForNamedEntry(containerPath, "texture_b");

        // Change the file's modification time
        Thread.Sleep(10); // Ensure time difference
        File.WriteAllBytes(containerPath, new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF });

        // Act
        var key1After = manager.GenerateCacheKeyForNamedEntry(containerPath, "texture_a");
        var key2After = manager.GenerateCacheKeyForNamedEntry(containerPath, "texture_b");

        // Assert: both keys should change when container's mtime changes
        Assert.NotEqual(key1Before, key1After);
        Assert.NotEqual(key2Before, key2After);
    }

    [Fact]
    public void GenerateCacheKeyForNamedEntry_NonexistentContainer_ReturnsEmpty()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var nonexistentPath = Path.Combine(_testSourceDir, "nonexistent.ksp");

        // Act
        var key = manager.GenerateCacheKeyForNamedEntry(nonexistentPath, "texture_a");

        // Assert
        Assert.Empty(key);
    }

    #endregion

    #region Body texture blob cache tests

    [Fact]
    public void Body_texture_blob_is_not_cached_until_registered_and_then_is_queryable()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var containerPath = CreateTestContainerFile("bodies.ksp");

        // Act
        var isCached = manager.IsBodyTextureBlobCached(containerPath, "body_texture", out var cachePath);

        // Assert
        Assert.False(isCached);
        Assert.Empty(cachePath);

        var key = manager.GenerateCacheKeyForNamedEntry(containerPath, "body_texture");
        var blobPath = manager.GetBodyTextureBlobCachePath(key);

        // Ensure the directory exists
        var dir = Path.GetDirectoryName(blobPath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(blobPath, "test blob content");

        // Act
        manager.RegisterBodyTextureBlob(containerPath, "body_texture", blobPath);
        isCached = manager.IsBodyTextureBlobCached(containerPath, "body_texture", out var returnedPath);

        // Assert
        Assert.True(isCached);
        Assert.NotEmpty(returnedPath);
        Assert.Equal(blobPath, returnedPath);
        Assert.True(File.Exists(returnedPath));
    }

    [Fact]
    public void IsBodyTextureBlobCached_MissingBlobFile_ReturnsFalse()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var containerPath = CreateTestContainerFile("bodies.ksp");
        var blobPath = Path.Combine(_testCacheRoot, "nonexistent.blob");

        // Act
        manager.RegisterBodyTextureBlob(containerPath, "body_texture", blobPath);
        var isCached = manager.IsBodyTextureBlobCached(containerPath, "body_texture", out _);

        // Assert
        Assert.False(isCached); // File doesn't exist, so it's not cached
    }

    #endregion

    #region Part texture blob cache tests

    [Fact]
    public void RegisterPartTextureBlob_RegistersAndCanBeQueried()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var texturePath = CreateTestSourceFile("texture.png");

        // Act
        var isCachedBefore = manager.IsPartTextureBlobCached(texturePath, out var missingPath);
        Assert.False(isCachedBefore);
        Assert.Empty(missingPath);

        var key = manager.GenerateCacheKey(texturePath);
        var blobPath = manager.GetPartTextureBlobCachePath(key);

        // Ensure the directory exists
        var dir = Path.GetDirectoryName(blobPath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(blobPath, "test part blob content");

        // Act
        manager.RegisterPartTextureBlob(texturePath, blobPath);
        var isCached = manager.IsPartTextureBlobCached(texturePath, out var returnedPath);

        // Assert
        Assert.True(isCached);
        Assert.NotEmpty(returnedPath);
        Assert.Equal(blobPath, returnedPath);
        Assert.True(File.Exists(returnedPath));
    }

    #endregion

    #region Facility texture blob cache tests

    /// <summary>
    /// The facility blob key is the .assets container path folded with the texture pathId, so a
    /// pathId is the natural "entry name" (mirrors GenerateCacheKeyForNamedEntry's body-texture
    /// usage, where the name came from the TextureEntry).
    /// </summary>
    [Fact]
    public void RegisterFacilityTextureBlob_RegistersAndCanBeQueried()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var containerPath = CreateTestContainerFile("sharedassets9.assets");

        // Act
        var isCachedBefore = manager.IsFacilityTextureBlobCached(containerPath, "123456789", out var missingPath);
        Assert.False(isCachedBefore);
        Assert.Empty(missingPath);

        var key = manager.GenerateCacheKeyForNamedEntry(containerPath, "123456789");
        var blobPath = manager.GetFacilityTextureBlobCachePath(key);

        // Ensure the directory exists
        var dir = Path.GetDirectoryName(blobPath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(blobPath, "test facility blob content");

        // Act
        manager.RegisterFacilityTextureBlob(containerPath, "123456789", blobPath);
        var isCached = manager.IsFacilityTextureBlobCached(containerPath, "123456789", out var returnedPath);

        // Assert
        Assert.True(isCached);
        Assert.NotEmpty(returnedPath);
        Assert.Equal(blobPath, returnedPath);
        Assert.True(File.Exists(returnedPath));
    }

    [Fact]
    public void RegisterFacilityTextureBlob_SamePathIdInDifferentContainers_ProducesDifferentBlobs()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var containerA = CreateTestContainerFile("sharedassets9.assets");
        var containerB = CreateTestContainerFile("sharedassets0.assets");

        // Act
        var keyA = manager.GenerateCacheKeyForNamedEntry(containerA, "42");
        var keyB = manager.GenerateCacheKeyForNamedEntry(containerB, "42");

        // Assert
        Assert.NotEqual(keyA, keyB);
    }

    #endregion

    #region Blob cache path generation tests

    [Fact]
    public void Body_part_and_facility_texture_blob_cache_paths_are_valid_blobs_in_their_folders()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);

        // Act and assert
        var bodyPath = manager.GetBodyTextureBlobCachePath("abc123def456");
        Assert.NotEmpty(bodyPath);
        Assert.Contains("bodies", bodyPath);
        Assert.EndsWith(".blob", bodyPath);

        var partPath = manager.GetPartTextureBlobCachePath("xyz789abc123");
        Assert.NotEmpty(partPath);
        Assert.Contains("parts", partPath);
        Assert.EndsWith(".blob", partPath);

        var facilityPath = manager.GetFacilityTextureBlobCachePath("def456abc789");
        Assert.NotEmpty(facilityPath);
        Assert.Contains("facilities", facilityPath);
        Assert.EndsWith(".blob", facilityPath);
    }

    #endregion

    #region GetStatistics tests

    /// <summary>
    /// Writes a file of exactly <paramref name="sizeBytes"/> bytes under the test cache root,
    /// creating parent directories as needed. Sizes are literals at the call site so the assertions
    /// below compare against quantities known independently of <c>GetStatistics</c>.
    /// </summary>
    private void WriteExactFile(string relativePath, int sizeBytes)
    {
        var path = Path.Combine(_testCacheRoot, relativePath);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, new byte[sizeBytes]);
    }

    [Fact]
    public void GetStatistics_CountsTextureBlobsInSubdirectories_NotJustTopLevelTextures()
    {
        // Regression guard. Texture blobs live in textures/bodies/ and textures/parts/; the previous
        // implementation scanned textures/ non-recursively, so it reported zero textures and missed
        // ~97% of a real cache (~1.07 GB of ~1.08 GB measured on a reference install).
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);

        WriteExactFile(Path.Combine("textures", "bodies", "body_a.blob"), 1000000);
        WriteExactFile(Path.Combine("textures", "bodies", "body_b.blob"), 2000);
        WriteExactFile(Path.Combine("textures", "parts", "part_a.blob"), 250);
        WriteExactFile(Path.Combine("textures", "facilities", "facility_a.blob"), 300);

        var stats = manager.GetStatistics();

        Assert.Equal(2, stats.BodyTextureCount);
        Assert.Equal(1002000, stats.BodyTextureSizeBytes);
        Assert.Equal(1, stats.PartTextureCount);
        Assert.Equal(250, stats.PartTextureSizeBytes);
        Assert.Equal(1, stats.FacilityTextureCount);
        Assert.Equal(300, stats.FacilityTextureSizeBytes);
        Assert.Equal(4, stats.TextureCount);
        Assert.Equal(1002550, stats.TextureSizeBytes);
    }

    [Fact]
    public void GetStatistics_ReportsEveryCategory_AndATotalCoveringTheWholeRoot()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);

        WriteExactFile(Path.Combine("meshes", "a.mesh.bin"), 1000);
        WriteExactFile(Path.Combine("meshes", "b.mesh.bin"), 500);
        WriteExactFile(Path.Combine("textures", "bodies", "x.blob"), 1000000);
        WriteExactFile(Path.Combine("textures", "parts", "y.blob"), 250);
        WriteExactFile(Path.Combine("textures", "loose.png"), 100);
        WriteExactFile(Path.Combine("previews", "p.png"), 64);
        WriteExactFile(Path.Combine("index", "i.bin"), 32);

        var stats = manager.GetStatistics();

        Assert.Equal(2, stats.MeshCount);
        Assert.Equal(1500, stats.MeshSizeBytes);
        Assert.Equal(1, stats.BodyTextureCount);
        Assert.Equal(1000000, stats.BodyTextureSizeBytes);
        Assert.Equal(1, stats.PartTextureCount);
        Assert.Equal(250, stats.PartTextureSizeBytes);
        Assert.Equal(1, stats.LooseTextureCount);
        Assert.Equal(100, stats.LooseTextureSizeBytes);
        Assert.Equal(1, stats.PreviewCount);
        Assert.Equal(64, stats.PreviewSizeBytes);
        Assert.Equal(1, stats.IndexCount);
        Assert.Equal(32, stats.IndexSizeBytes);

        // The total covers the whole root, which includes files this test did not write: CacheLayout
        // creates README.txt there on first access and may leave a manifest. Measure those here
        // rather than assuming them, so the total is checked against an independent enumeration
        // instead of against GetStatistics' own arithmetic.
        const long knownCategoryBytes = 1000 + 500 + 1000000 + 250 + 100 + 64 + 32;
        long rootFileBytes = 0;
        var rootFileCount = 0;
        foreach (var file in Directory.GetFiles(_testCacheRoot))
        {
            rootFileBytes += new FileInfo(file).Length;
            rootFileCount++;
        }

        Assert.Equal(knownCategoryBytes + rootFileBytes, stats.TotalSizeBytes);
        Assert.Equal(7 + rootFileCount, stats.TotalFileCount);
    }

    [Fact]
    public void GetStatistics_NamedRowsAndOtherAddUpToTheTotal_WithTerrainItsOwnRow()
    {
        // Plan 486: terrain chunk files were in no row (61,200 files in the owner's cache), so the rows did not add up to the total.
        var manager = new CacheManager(new MockCachePathProvider(_testCacheRoot));
        WriteExactFile(Path.Combine("meshes", "a.mesh.bin"), 1000);
        WriteExactFile(Path.Combine("textures", "bodies", "x.blob"), 2000);
        WriteExactFile(Path.Combine("textures", "loose.png"), 100);
        WriteExactFile(Path.Combine("terrain", "h1", "0_1_0_0.chunk"), 4392);
        WriteExactFile(Path.Combine("terrain", "h1", "0_1_0_1.chunk"), 4392);
        WriteExactFile(Path.Combine("shaders", "s.bin"), 77);

        var stats = manager.GetStatistics();

        Assert.Equal(2, stats.TerrainCount);
        Assert.Equal(8784, stats.TerrainSizeBytes);
        Assert.Equal(1, stats.MeshCount);
        var namedCount = stats.MeshCount + stats.TextureCount + stats.TerrainCount + stats.PreviewCount + stats.IndexCount + stats.OtherCount;
        var namedBytes = stats.MeshSizeBytes + stats.TextureSizeBytes + stats.TerrainSizeBytes + stats.PreviewSizeBytes + stats.IndexSizeBytes + stats.OtherSizeBytes;
        Assert.Equal(stats.TotalFileCount, namedCount);
        Assert.Equal(stats.TotalSizeBytes, namedBytes);
        Assert.True(stats.OtherSizeBytes >= 77);
    }

    [Fact]
    public void GetStatistics_AfterClearCache_ReportsZeroCategoryEntries()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);

        WriteExactFile(Path.Combine("meshes", "a.mesh.bin"), 1000);
        WriteExactFile(Path.Combine("textures", "bodies", "x.blob"), 1000000);
        WriteExactFile(Path.Combine("previews", "p.png"), 64);

        manager.ClearCache();
        var stats = manager.GetStatistics();

        Assert.Equal(0, stats.MeshCount);
        Assert.Equal(0, stats.BodyTextureCount);
        Assert.Equal(0, stats.PreviewCount);
        Assert.Equal(0, stats.TextureCount);

        // Deliberately not asserting TotalSizeBytes == 0. ClearAllCache spares README.txt and
        // ClearCache then rewrites cache.manifest.json into the root it just emptied, and the total
        // is defined as a walk of the whole root — so a small remainder is correct, not a leak.
        // What must hold is that the ~1 MB of written content is actually gone.
        Assert.True(
            stats.TotalSizeBytes < 1000000,
            $"Cleared cache should not still count the deleted blobs, got {stats.TotalSizeBytes} bytes.");
    }

    #endregion

    #region IDisposable tests

    [Fact]
    public void Dispose_FlushesPendingRegistrations_ToFile()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var sourcePath = CreateTestSourceFile("mesh.mu");
        var cacheKey = manager.GenerateCacheKey(sourcePath);
        var cachePath = manager.GetMeshCachePath(cacheKey);
        var dir = Path.GetDirectoryName(cachePath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        // Register a mesh (does not flush to disk)
        manager.RegisterMesh(sourcePath, cachePath);

        // Act
        manager.Dispose();

        // Assert: manifest file should exist and contain our registration
        var manifestPath = Path.Combine(_testCacheRoot, "cache.manifest.json");
        Assert.True(File.Exists(manifestPath), "Manifest file should exist after Dispose");

        var manifestJson = File.ReadAllText(manifestPath);
        var manifest = JsonConvert.DeserializeObject<CacheManifest>(manifestJson);
        Assert.NotNull(manifest);
        Assert.NotEmpty(manifest.Entries);

        // Verify our specific registration is in the manifest
        var entry = manifest.Entries.Find(e => e.Key == cacheKey);
        Assert.NotNull(entry);
        Assert.Equal(CacheEntryType.Mesh, entry.Type);
        Assert.Equal(sourcePath, entry.SourcePath);
    }

    [Fact]
    public void Dispose_MultipleTimesIsNoOp()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);
        var sourcePath = CreateTestSourceFile("mesh2.mu");
        var cacheKey = manager.GenerateCacheKey(sourcePath);
        var cachePath = manager.GetMeshCachePath(cacheKey);
        var dir = Path.GetDirectoryName(cachePath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        manager.RegisterMesh(sourcePath, cachePath);

        // Act & Assert
        // First dispose
        manager.Dispose();

        var manifestPath = Path.Combine(_testCacheRoot, "cache.manifest.json");
        Assert.True(File.Exists(manifestPath), "Manifest should exist after first Dispose");
        var firstManifestModTime = File.GetLastWriteTimeUtc(manifestPath);

        // Small delay to ensure different mtime if file were rewritten
        Thread.Sleep(50);

        // Second dispose should not throw and should not rewrite the file
        manager.Dispose();

        var secondManifestModTime = File.GetLastWriteTimeUtc(manifestPath);
        Assert.Equal(firstManifestModTime, secondManifestModTime);
    }

    #endregion
}
