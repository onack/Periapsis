// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Periapsis.Data.Cache;
using Newtonsoft.Json;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for CacheManifest concurrency, durability, and serialization.
/// These are deterministic rather than timing-dependent.
/// </summary>
[Trait("Tier", "Slow")]
public class CacheManifestTests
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

    public CacheManifestTests()
    {
        _testCacheRoot = Path.Combine(
            TestTemp.Root,
            "PeriapsisTests",
            $"CacheManifest_{Guid.NewGuid()}");
        _testSourceDir = Path.Combine(
            TestTemp.Root,
            "PeriapsisTests",
            $"CacheManifestSource_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testCacheRoot);
        Directory.CreateDirectory(_testSourceDir);
    }

    ~CacheManifestTests()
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
                    // Swallow cleanup errors
                }
            }
        }
    }

    #region O(1) lookup tests

    [Fact]
    public void GetEntry_AfterAddOrUpdate_ReturnsEntry()
    {
        // Arrange
        var manifest = new CacheManifest();
        var entry = new CacheEntry { Key = "key1", SourcePath = "path1" };

        // Act
        manifest.AddOrUpdate(entry);
        var retrieved = manifest.GetEntry("key1");

        // Assert
        Assert.NotNull(retrieved);
        Assert.Equal("key1", retrieved.Key);
        Assert.Equal("path1", retrieved.SourcePath);
    }

    [Fact]
    public void GetEntry_ReturnsNull_for_an_unknown_key_or_a_removed_one()
    {
        // Arrange
        var manifest = new CacheManifest();
        Assert.Null(manifest.GetEntry("nonexistent"));

        var entry = new CacheEntry { Key = "key1", SourcePath = "path1" };
        manifest.AddOrUpdate(entry);

        // Act
        manifest.Remove("key1");
        var result = manifest.GetEntry("key1");

        // Assert
        Assert.Null(result);
    }

    #endregion

    #region Dirty flag tests

    [Fact]
    public void IsDirty_is_clean_when_new_then_dirty_after_an_add_then_clean_after_MarkClean()
    {
        // Arrange
        var manifest = new CacheManifest();

        // Assert: a fresh manifest is clean
        Assert.False(manifest.IsDirty);

        // Act and assert: an add makes it dirty
        manifest.AddOrUpdate(new CacheEntry { Key = "key1", SourcePath = "path1" });
        Assert.True(manifest.IsDirty);

        // MarkClean makes it clean again
        manifest.MarkClean();
        Assert.False(manifest.IsDirty);
    }

    #endregion

    #region Concurrent registration tests

    [Fact]
    public async Task ConcurrentRegistration_DistinctKeys_AllEntriesPresent()
    {
        // Arrange
        var manifest = new CacheManifest();
        var threadCount = 10;
        var entriesPerThread = 10;
        var totalExpected = threadCount * entriesPerThread;
        var tasks = new Task[threadCount];

        // Act: register entries concurrently from multiple threads
        for (int t = 0; t < threadCount; t++)
        {
            int threadNum = t;
            tasks[t] = Task.Run(() =>
            {
                for (int e = 0; e < entriesPerThread; e++)
                {
                    var key = $"key_thread{threadNum}_entry{e}";
                    var entry = new CacheEntry { Key = key, SourcePath = $"path_{key}" };
                    manifest.AddOrUpdate(entry);
                }
            });
        }

        await Task.WhenAll(tasks);

        // Assert: every entry is retrievable
        Assert.Equal(totalExpected, manifest.Entries.Count);
        for (int t = 0; t < threadCount; t++)
        {
            for (int e = 0; e < entriesPerThread; e++)
            {
                var key = $"key_thread{t}_entry{e}";
                var retrieved = manifest.GetEntry(key);
                Assert.NotNull(retrieved);
                Assert.Equal(key, retrieved.Key);
            }
        }
    }

    [Fact]
    public async Task ConcurrentRegistration_SameKey_OnlyOneEntryExists()
    {
        // Arrange
        var manifest = new CacheManifest();
        var threadCount = 10;
        var sharedKey = "shared_key";
        var tasks = new Task[threadCount];

        // Act: many threads update the same key concurrently
        for (int t = 0; t < threadCount; t++)
        {
            int threadNum = t;
            tasks[t] = Task.Run(() =>
            {
                var entry = new CacheEntry
                {
                    Key = sharedKey,
                    SourcePath = $"path_{threadNum}"
                };
                manifest.AddOrUpdate(entry);
            });
        }

        await Task.WhenAll(tasks);

        // Assert: only one entry exists
        Assert.Single(manifest.Entries);
        var retrieved = manifest.GetEntry(sharedKey);
        Assert.NotNull(retrieved);
        Assert.Equal(sharedKey, retrieved.Key);
    }

    [Fact]
    public async Task ConcurrentLookups_DuringRegistration_DoNotThrow()
    {
        // Arrange
        var manifest = new CacheManifest();
        Exception? exception = null;
        var tasks = new Task[20];
        var doneRegistering = new ManualResetEvent(false);

        // Pre-populate with some entries
        for (int i = 0; i < 10; i++)
        {
            manifest.AddOrUpdate(new CacheEntry { Key = $"key_{i}", SourcePath = $"path_{i}" });
        }
        manifest.MarkClean();

        // Act: 10 threads register, 10 threads lookup concurrently
        for (int t = 0; t < 20; t++)
        {
            int threadNum = t;
            if (threadNum < 10)
            {
                // Registerer threads
                tasks[t] = Task.Run(() =>
                {
                    try
                    {
                        for (int e = 0; e < 5; e++)
                        {
                            manifest.AddOrUpdate(
                                new CacheEntry { Key = $"key_reg_{threadNum}_{e}", SourcePath = $"path_reg_{threadNum}_{e}" });
                        }
                        doneRegistering.Set();
                    }
                    catch (Exception ex)
                    {
                        Interlocked.CompareExchange(ref exception, ex, null);
                    }
                });
            }
            else
            {
                // Lookup threads
                tasks[t] = Task.Run(() =>
                {
                    try
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            manifest.GetEntry($"key_{i % 10}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Interlocked.CompareExchange(ref exception, ex, null);
                    }
                });
            }
        }

        await Task.WhenAll(tasks);

        // Assert: no exception escaped
        Assert.Null(exception);
    }

    #endregion

    #region Serialization round-trip tests

    [Fact]
    public void RoundTrip_SingleEntry_PreservesList()
    {
        // Arrange
        var manifest = new CacheManifest { Version = 1, InstallPath = "/some/path" };
        var entry = new CacheEntry
        {
            Key = "test_key",
            SourcePath = "/source/path",
            SourceModTime = DateTime.UtcNow,
            CachePath = "/cache/path",
            Type = CacheEntryType.Mesh
        };
        manifest.AddOrUpdate(entry);

        // Act: serialize and deserialize
        var json = JsonConvert.SerializeObject(manifest, Formatting.Indented);
        var deserialized = JsonConvert.DeserializeObject<CacheManifest>(json);
        Assert.NotNull(deserialized);
        deserialized.RebuildIndex(); // Sync index after deserialization

        // Assert
        Assert.Single(deserialized.Entries);
        var retrieved = deserialized.GetEntry("test_key");
        Assert.NotNull(retrieved);
        Assert.Equal("test_key", retrieved.Key);
        Assert.Equal("/source/path", retrieved.SourcePath);
        Assert.Equal("/cache/path", retrieved.CachePath);
        Assert.Equal(CacheEntryType.Mesh, retrieved.Type);
    }

    [Fact]
    public void RoundTrip_MultipleEntries_PreservesAll()
    {
        // Arrange
        var manifest = new CacheManifest();
        for (int i = 0; i < 10; i++)
        {
            manifest.AddOrUpdate(new CacheEntry
            {
                Key = $"key_{i}",
                SourcePath = $"/source/path_{i}",
                CachePath = $"/cache/path_{i}",
                Type = (i % 2 == 0) ? CacheEntryType.Mesh : CacheEntryType.Texture
            });
        }

        // Act
        var json = JsonConvert.SerializeObject(manifest, Formatting.Indented);
        var deserialized = JsonConvert.DeserializeObject<CacheManifest>(json);
        Assert.NotNull(deserialized);
        deserialized.RebuildIndex();

        // Assert
        Assert.Equal(10, deserialized.Entries.Count);
        for (int i = 0; i < 10; i++)
        {
            var retrieved = deserialized.GetEntry($"key_{i}");
            Assert.NotNull(retrieved);
            Assert.Equal($"key_{i}", retrieved.Key);
            Assert.Equal($"/source/path_{i}", retrieved.SourcePath);
        }
    }

    #endregion

    #region Atomic write tests (via CacheManager integration)

    [Fact]
    public void AtomicWrite_ManifestSave_NoPartialFileObservable()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);

        // Create actual source files so GenerateCacheKey works
        for (int i = 0; i < 5; i++)
        {
            var filePath = Path.Combine(_testSourceDir, $"file_{i}.txt");
            File.WriteAllText(filePath, $"content {i}");
            manager.RegisterMesh(filePath, $"cache_{i}");
        }

        // Act: flush to disk
        manager.FlushManifest();

        // Assert: the target file exists and is valid JSON (not truncated)
        var manifestPath = Path.Combine(manager.GetCacheRootPath(), "cache.manifest.json");
        Assert.True(File.Exists(manifestPath));
        var json = File.ReadAllText(manifestPath);
        var parsed = JsonConvert.DeserializeObject(json);
        Assert.NotNull(parsed); // Valid JSON
        var manifest = JsonConvert.DeserializeObject<CacheManifest>(json);
        Assert.NotNull(manifest);
        Assert.True(manifest.Entries.Count >= 5);
    }

    [Fact]
    public void AtomicWrite_NoTempFileLeft()
    {
        // Arrange
        var provider = new MockCachePathProvider(_testCacheRoot);
        var manager = new CacheManager(provider);

        // Register and flush
        manager.RegisterMesh(Path.Combine(_testSourceDir, "file.txt"), "cache_path");
        manager.FlushManifest();

        // Assert: no temp file left behind
        var rootPath = manager.GetCacheRootPath();
        var tempFile = Path.Combine(rootPath, "cache.manifest.json.tmp");
        Assert.False(File.Exists(tempFile));
    }

    #endregion

    #region DecodedTextureCache atomic write tests

    [Fact]
    public void DecodedTextureCache_TruncatedFile_ReadAssMiss()
    {
        // Arrange: simulate a partial write by creating a truncated file
        var tempDir = Path.Combine(TestTemp.Root, $"DecodedCacheTest_{Guid.NewGuid()}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var cachePath = Path.Combine(tempDir, "test.blob");
            // Write a truncated blob (incomplete header)
            File.WriteAllBytes(cachePath, new byte[] { 0x50, 0x58, 0x54, 0x43, 0x01 }); // Magic + revision only, incomplete

            // Act
            var loaded = DecodedTextureCache.LoadTexture(cachePath);

            // Assert: truncated file is a miss
            Assert.Null(loaded);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DecodedTextureCache_SubsequentSaveReplacesPartial()
    {
        // Arrange: simulate a partial write, then save a good blob
        var tempDir = Path.Combine(TestTemp.Root, $"DecodedCacheReplace_{Guid.NewGuid()}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var cachePath = Path.Combine(tempDir, "test.blob");
            // First: write a truncated blob
            File.WriteAllBytes(cachePath, new byte[] { 0xFF, 0xFF }); // Garbage

            // Act: save a valid texture
            var texture = new Periapsis.Data.Scene.DecodedTexture(
                new byte[] { 1, 2, 3, 4 },
                2, 2,
                Periapsis.Data.Scene.DecodedFormat.RawBlockData,
                0);

            var saveSuccess = DecodedTextureCache.SaveTexture(cachePath, texture);
            var loaded = DecodedTextureCache.LoadTexture(cachePath);

            // Assert
            Assert.True(saveSuccess);
            Assert.NotNull(loaded);
            Assert.Equal(2, loaded.Width);
            Assert.Equal(2, loaded.Height);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, loaded.PixelData);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    #endregion
}
