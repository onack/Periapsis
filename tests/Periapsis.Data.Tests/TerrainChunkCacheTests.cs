// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

[Trait("Tier", "Slow")]
public class TerrainChunkCacheTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-tcc-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static double[] SampleGrid(TerrainQuadtreeKey key) =>
        TerrainChunk.SampleGrid(key, (lat, lon) => 1234.5 * Math.Sin(lat * 7) + 300 * Math.Cos(lon * 13));

    [Fact]
    public void EncodeDecode_RoundTripIsBitExact()
    {
        var key = new TerrainQuadtreeKey(3, 7, 41, 99);
        var grid = SampleGrid(key);
        var bytes = TerrainChunkCache.Encode(key, grid);

        Assert.Equal(TerrainChunkCache.FileBytes, bytes.Length);
        Assert.True(TerrainChunkCache.TryDecode(bytes, key, out var decoded));
        for (int i = 0; i < grid.Length; i++)
            Assert.Equal((double)(float)grid[i], decoded[i]);
        Assert.Equal(bytes, TerrainChunkCache.Encode(key, decoded));
    }

    [Fact]
    public void Decode_RejectsTruncatedWrongKeyAndCorruptFiles()
    {
        var key = new TerrainQuadtreeKey(1, 4, 2, 9);
        var bytes = TerrainChunkCache.Encode(key, SampleGrid(key));

        Assert.False(TerrainChunkCache.TryDecode(bytes.Take(bytes.Length - 1).ToArray(), key, out _));
        Assert.False(TerrainChunkCache.TryDecode(Array.Empty<byte>(), key, out _));
        Assert.False(TerrainChunkCache.TryDecode(bytes, new TerrainQuadtreeKey(1, 4, 2, 10), out _));

        var corrupt = (byte[])bytes.Clone();
        corrupt[corrupt.Length / 2] ^= 0x40;
        Assert.False(TerrainChunkCache.TryDecode(corrupt, key, out _));
    }

    [Fact]
    public void InputsHash_ChangesWithEveryInput()
    {
        var a = TerrainChunkCache.InputsHash(new byte[] { 1, 2, 3 }, 5);
        Assert.Equal(a, TerrainChunkCache.InputsHash(new byte[] { 1, 2, 3 }, 5));
        Assert.NotEqual(a, TerrainChunkCache.InputsHash(new byte[] { 1, 2, 4 }, 5));
        Assert.NotEqual(a, TerrainChunkCache.InputsHash(new byte[] { 1, 2, 3 }, 6));
    }

    [Fact]
    public void StoreThenLoad_ReturnsGrid_AndCorruptFileIsAMissAndRemoved()
    {
        var dir = Path.Combine(_root, "h1");
        var cache = new TerrainChunkCache(dir);
        var key = new TerrainQuadtreeKey(0, 3, 5, 1);
        var grid = SampleGrid(key);

        Assert.False(cache.TryLoad(key, out _));
        cache.Store(key, grid);
        Assert.True(cache.TryLoad(key, out var loaded));
        Assert.Equal((double)(float)grid[17], loaded[17]);

        var file = Directory.GetFiles(dir, "*.chunk").Single();
        File.WriteAllBytes(file, new byte[10]);
        Assert.False(cache.TryLoad(key, out _));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Trim_EvictsOldestFirstAcrossHashDirectories()
    {
        var old = new TerrainChunkCache(Path.Combine(_root, "old"));
        var oldKey = new TerrainQuadtreeKey(0, 1, 0, 0);
        old.Store(oldKey, SampleGrid(oldKey));
        File.SetLastWriteTimeUtc(Directory.GetFiles(Path.Combine(_root, "old")).Single(), DateTime.UtcNow.AddDays(-3));

        var fresh = new TerrainChunkCache(Path.Combine(_root, "new"), capBytes: 8192L * 3 / 2); // 1.5 allocated chunks (plan 178)
        var freshKey = new TerrainQuadtreeKey(0, 1, 1, 0);
        fresh.Store(freshKey, SampleGrid(freshKey));
        fresh.Trim();

        Assert.False(old.Contains(oldKey));
        Assert.True(fresh.Contains(freshKey));
    }

    private void ApproxBytes_CountsAllocatedSizePerFile()
    {
        const int allocatedPerChunk = 8192; // FileBytes (4,392) rounds up to two 4 KiB units
        var cache = new TerrainChunkCache(Path.Combine(_root, "alloc"));
        for (int x = 0; x < 3; x++)
        {
            var key = new TerrainQuadtreeKey(0, 2, x, 0);
            cache.Store(key, SampleGrid(key));
        }

        Assert.Equal(3 * allocatedPerChunk, cache.ApproxBytes);
    }

    [Fact]
    public void Cap_IsEnforcedInAllocatedUnits_and_ApproxBytes_counts_allocated_size()
    {
        // Plan 2218 merge: the allocated-size count (was ApproxBytes_CountsAllocatedSizePerFile) runs first.
        ApproxBytes_CountsAllocatedSizePerFile();

        const int allocatedPerChunk = 8192;
        var dir = Path.Combine(_root, "cap");
        var cache = new TerrainChunkCache(dir, capBytes: 10L * allocatedPerChunk);
        for (int x = 0; x < 20; x++)
        {
            var key = new TerrainQuadtreeKey(0, 5, x, 0);
            cache.Store(key, SampleGrid(key));
        }
        cache.Trim();

        Assert.True(Directory.GetFiles(dir, "*.chunk").Length <= 10);
    }

    [Fact]
    public void Prebake_StoresEveryChunkToLevel_ThenSkipsThem()
    {
        var cache = new TerrainChunkCache(Path.Combine(_root, "bake"));
        Func<double, double, double> sampler = (lat, lon) => lat * 100;

        Assert.Equal(6 * (1 + 4), cache.Prebake(1, sampler, CancellationToken.None));
        Assert.Equal(0, cache.Prebake(1, sampler, CancellationToken.None));
        Assert.True(cache.TryLoad(new TerrainQuadtreeKey(5, 1, 1, 1), out _));
    }

    [Fact]
    public void BuildFromCachedGrid_MatchesGenerateWithinFloatRounding()
    {
        var key = new TerrainQuadtreeKey(2, 9, 300, 211);
        Func<double, double, double> sampler = (lat, lon) => 2000 * Math.Sin(lon * 50);
        var direct = TerrainChunk.Generate(key, 600_000, sampler, 1.0, 50);
        Assert.True(TerrainChunkCache.TryDecode(TerrainChunkCache.Encode(key, TerrainChunk.SampleGrid(key, sampler)), key, out var grid));
        var cached = TerrainChunk.Build(key, 600_000, grid, 1.0, 50);

        Assert.Same(direct.Triangles, cached.Triangles);
        for (int i = 0; i < direct.PositionsLocal.Length; i++)
            Assert.True((direct.PositionsLocal[i] - cached.PositionsLocal[i]).Length < 1e-3);
    }
}
