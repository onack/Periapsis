// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Cache;

namespace Periapsis.Data.Tests;

public class CacheLayoutTests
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

    public CacheLayoutTests()
    {
        _testCacheRoot = Path.Combine(
            TestTemp.Root,
            "PeriapsisTests",
            Guid.NewGuid().ToString());
        Directory.CreateDirectory(_testCacheRoot);
    }

    ~CacheLayoutTests()
    {
        if (Directory.Exists(_testCacheRoot))
        {
            try
            {
                Directory.Delete(_testCacheRoot, recursive: true);
            }
            catch
            {
                // Swallow errors during cleanup
            }
        }
    }

    [Fact]
    public void Cache_root_is_created_on_first_access()
    {
        var testPath = Path.Combine(_testCacheRoot, Guid.NewGuid().ToString());
        var provider = new MockCachePathProvider(testPath);
        var layout = new CacheLayout(provider);

        Assert.False(Directory.Exists(testPath));

        var root = layout.GetCacheRootPath();

        Assert.True(Directory.Exists(root));
        Assert.Equal(testPath, root);
    }

    [Fact]
    public void README_txt_is_written_on_first_access()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        var readmePath = Path.Combine(_testCacheRoot, "README.txt");
        Assert.False(File.Exists(readmePath));

        layout.GetCacheRootPath();

        Assert.True(File.Exists(readmePath));
        var content = File.ReadAllText(readmePath);
        Assert.Contains("Periapsis Cache", content);
        Assert.Contains("meshes/", content);
        Assert.Contains("bodies/", content);
        Assert.Contains("parts/", content);
        Assert.Contains("safe to delete", content);
    }

    [Fact]
    public void README_txt_is_not_overwritten_on_subsequent_access()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        layout.GetCacheRootPath();
        var readmePath = Path.Combine(_testCacheRoot, "README.txt");
        var originalContent = File.ReadAllText(readmePath);
        var originalTime = File.GetLastWriteTimeUtc(readmePath);

        // Small delay to ensure timestamp would differ
        System.Threading.Thread.Sleep(10);

        layout.GetCacheRootPath();
        var newContent = File.ReadAllText(readmePath);
        var newTime = File.GetLastWriteTimeUtc(readmePath);

        Assert.Equal(originalContent, newContent);
        Assert.Equal(originalTime, newTime);
    }

    [Fact]
    public void Each_cache_path_is_under_its_named_subfolder_and_the_manifest_and_fingerprint_sit_at_the_root()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        var meshPath = layout.GetMeshCachePath("testhash");
        Assert.Contains("meshes", meshPath);
        Assert.StartsWith(_testCacheRoot, meshPath);
        Assert.EndsWith(".mesh.bin", meshPath);
        Assert.True(Directory.Exists(Path.GetDirectoryName(meshPath)));

        var texPath = layout.GetTextureCachePath("testhash");
        Assert.Contains("textures", texPath);
        Assert.StartsWith(_testCacheRoot, texPath);
        Assert.EndsWith(".png", texPath);
        Assert.True(Directory.Exists(Path.GetDirectoryName(texPath)));

        var bodyTexPath = layout.GetBodyTextureBlobPath("testhash");
        Assert.Contains("textures", bodyTexPath);
        Assert.Contains("bodies", bodyTexPath);
        Assert.StartsWith(_testCacheRoot, bodyTexPath);
        Assert.EndsWith(".blob", bodyTexPath);
        Assert.True(Directory.Exists(Path.GetDirectoryName(bodyTexPath)));

        var partTexPath = layout.GetPartTextureBlobPath("testhash");
        Assert.Contains("textures", partTexPath);
        Assert.Contains("parts", partTexPath);
        Assert.StartsWith(_testCacheRoot, partTexPath);
        Assert.EndsWith(".blob", partTexPath);
        Assert.True(Directory.Exists(Path.GetDirectoryName(partTexPath)));

        var manifestPath = layout.GetManifestPath();
        Assert.Equal(_testCacheRoot, Path.GetDirectoryName(manifestPath));
        Assert.Equal("cache.manifest.json", Path.GetFileName(manifestPath));

        var fingerprintPath = layout.GetFingerprintPath();
        Assert.Equal(_testCacheRoot, Path.GetDirectoryName(fingerprintPath));
        Assert.Equal("fingerprint.json", Path.GetFileName(fingerprintPath));

        var indexPath = layout.GetPartConfigIndexPath("fingerprintHash");
        Assert.Contains("index", indexPath);
        Assert.StartsWith(_testCacheRoot, indexPath);
        Assert.EndsWith(".index.json", indexPath);
        Assert.True(Directory.Exists(Path.GetDirectoryName(indexPath)));

        var previewPath = layout.GetPreviewCachePath("partName");
        Assert.Contains("previews", previewPath);
        Assert.StartsWith(_testCacheRoot, previewPath);
        Assert.EndsWith(".png", previewPath);
        Assert.True(Directory.Exists(Path.GetDirectoryName(previewPath)));
    }

    [Fact]
    public void Path_getters_are_io_free_after_initialization()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        // Resolve a path once to trigger initialization
        var initialPath = layout.GetMeshCachePath("hash1");
        Assert.True(Directory.Exists(Path.GetDirectoryName(initialPath)));

        // Delete the meshes subfolder
        var meshDir = Path.Combine(_testCacheRoot, "meshes");
        Directory.Delete(meshDir, recursive: true);
        Assert.False(Directory.Exists(meshDir));

        // Resolve another path; it should NOT recreate the deleted directory
        // because the getter does pure path composition with no I/O
        var secondPath = layout.GetMeshCachePath("hash2");
        Assert.False(
            Directory.Exists(meshDir),
            "Path getter performed I/O (Directory.CreateDirectory) when it should be pure path composition");

        // The path returned should still be correct
        Assert.Contains("meshes", secondPath);
        Assert.StartsWith(_testCacheRoot, secondPath);
    }

    [Fact]
    public void Hostile_path_segments_are_rejected_or_safe()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        var hostileInputs = new[]
        {
            "../../evil",
            "..\\..\\evil",
            "/etc/passwd",
            "a/b",
            "c\\d",
            "name:with:colons",  // Invalid on Windows
            "name|with|pipes",   // Invalid on Windows
            "name<with>angles"   // Invalid on Windows
        };

        foreach (var hostile in hostileInputs)
        {
            // Each should either throw or resolve strictly within its expected subfolder
            try
            {
                var path = layout.GetPreviewCachePath(hostile);

                // If it didn't throw, verify the path is genuinely safe
                var fullPath = Path.GetFullPath(path);
                var cacheRootFull = Path.GetFullPath(_testCacheRoot);

                Assert.True(
                    fullPath.StartsWith(cacheRootFull, StringComparison.OrdinalIgnoreCase),
                    $"Unsafe path resolution for input '{hostile}': '{fullPath}' escapes '{cacheRootFull}'");
            }
            catch (ArgumentException)
            {
                // Expected for invalid paths; this is the chosen behavior: reject with exception
            }
        }
    }

    [Fact]
    public void No_benign_path_escapes_the_cache_root()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        var paths = new[]
        {
            layout.GetCacheRootPath(),
            layout.GetMeshCachePath("hash1"),
            layout.GetTextureCachePath("hash2"),
            layout.GetBodyTextureBlobPath("hash3"),
            layout.GetPartTextureBlobPath("hash4"),
            layout.GetManifestPath(),
            layout.GetFingerprintPath(),
            layout.GetPartConfigIndexPath("hash5"),
            layout.GetPreviewCachePath("partName")
        };

        foreach (var path in paths)
        {
            Assert.True(
                path.StartsWith(_testCacheRoot, StringComparison.OrdinalIgnoreCase),
                $"Path '{path}' does not start with cache root '{_testCacheRoot}'");

            // Ensure the path doesn't escape via ".." traversal
            var fullPath = Path.GetFullPath(path);
            Assert.True(
                fullPath.StartsWith(
                    Path.GetFullPath(_testCacheRoot),
                    StringComparison.OrdinalIgnoreCase),
                $"Full path '{fullPath}' escapes cache root");
        }
    }

    [Fact]
    public void Clear_all_cache_removes_all_subfolders_and_files()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        // Create various cache files
        var meshPath = layout.GetMeshCachePath("hash1");
        var texPath = layout.GetTextureCachePath("hash2");
        var bodyTexPath = layout.GetBodyTextureBlobPath("hash3");
        var partTexPath = layout.GetPartTextureBlobPath("hash4");
        var indexPath = layout.GetPartConfigIndexPath("hash5");
        var previewPath = layout.GetPreviewCachePath("partName");

        // Write test files
        File.WriteAllText(meshPath, "mesh data");
        File.WriteAllText(texPath, "texture data");
        File.WriteAllText(bodyTexPath, "body texture data");
        File.WriteAllText(partTexPath, "part texture data");
        File.WriteAllText(indexPath, "index data");
        File.WriteAllText(previewPath, "preview data");
        File.WriteAllText(layout.GetManifestPath(), "manifest");
        File.WriteAllText(layout.GetFingerprintPath(), "fingerprint");

        Assert.True(File.Exists(meshPath));
        Assert.True(File.Exists(texPath));
        Assert.True(File.Exists(bodyTexPath));
        Assert.True(File.Exists(partTexPath));
        Assert.True(File.Exists(indexPath));
        Assert.True(File.Exists(previewPath));

        layout.ClearAllCache();

        Assert.False(File.Exists(meshPath), "Mesh cache file not deleted");
        Assert.False(File.Exists(texPath), "Texture cache file not deleted");
        Assert.False(File.Exists(bodyTexPath), "Body texture blob not deleted");
        Assert.False(File.Exists(partTexPath), "Part texture blob not deleted");
        Assert.False(File.Exists(indexPath), "Index file not deleted");
        Assert.False(File.Exists(previewPath), "Preview file not deleted");
        Assert.False(File.Exists(layout.GetManifestPath()), "Manifest not deleted");
        Assert.False(File.Exists(layout.GetFingerprintPath()), "Fingerprint not deleted");
    }

    [Fact]
    public void Re_initialization_after_clear_recreates_directory_structure()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        // First initialization
        var meshPath1 = layout.GetMeshCachePath("hash1");
        Assert.True(Directory.Exists(Path.GetDirectoryName(meshPath1)));

        // Clear everything
        layout.ClearAllCache();
        var meshDir = Path.GetDirectoryName(meshPath1);
        Assert.False(Directory.Exists(meshDir));

        // Resolve a path again; should re-initialize and recreate directories
        var meshPath2 = layout.GetMeshCachePath("hash2");
        Assert.True(
            Directory.Exists(Path.GetDirectoryName(meshPath2)),
            "Directory structure not recreated after ClearAllCache");
    }

    [Fact]
    public void Different_hashes_and_part_names_produce_different_mesh_and_preview_paths()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        var meshPath1 = layout.GetMeshCachePath("hash1");
        var meshPath2 = layout.GetMeshCachePath("hash2");
        Assert.NotEqual(meshPath1, meshPath2);
        Assert.All(new[] { meshPath1, meshPath2 }, p => Assert.Contains("meshes", p));

        var previewPath1 = layout.GetPreviewCachePath("part1");
        var previewPath2 = layout.GetPreviewCachePath("part2");
        Assert.NotEqual(previewPath1, previewPath2);
        Assert.All(new[] { previewPath1, previewPath2 }, p => Assert.Contains("previews", p));
    }

    [Fact]
    public void Previews_directory_path_returns_the_previews_folder()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        var previewsDir = layout.GetPreviewsDirectoryPath();

        Assert.Contains("previews", previewsDir);
        Assert.StartsWith(_testCacheRoot, previewsDir);
        Assert.True(Directory.Exists(previewsDir));
    }

    [Fact]
    public void GetTerrainChunkDirectory_is_under_terrain_and_rejects_path_segments()
    {
        var provider = new MockCachePathProvider(_testCacheRoot);
        var layout = new CacheLayout(provider);

        var dir = layout.GetTerrainChunkDirectory("10b12f0e61acf5ecdc63ccf1993c49a3");

        Assert.Equal(Path.Combine(_testCacheRoot, "terrain", "10b12f0e61acf5ecdc63ccf1993c49a3"), dir);
        Assert.True(Directory.Exists(Path.Combine(_testCacheRoot, "terrain")));
        Assert.ThrowsAny<ArgumentException>(() => layout.GetTerrainChunkDirectory("../escape"));
    }

}
