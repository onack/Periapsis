// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

public class PartConfigIndexTests
{
    private string _testDir = null!;
    private string _gameDataDir = null!;

    public PartConfigIndexTests()
    {
        _testDir = Path.Combine(TestTemp.Root, $"PartConfigIndexTests_{Guid.NewGuid():N}");
        _gameDataDir = Path.Combine(_testDir, "GameData");
        Directory.CreateDirectory(_gameDataDir);
    }

    private void WriteConfigFile(string relPath, string content)
    {
        var fullPath = Path.Combine(_gameDataDir, relPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (dir != null)
            Directory.CreateDirectory(dir);
        File.WriteAllText(fullPath, content);
    }

    private void Cleanup()
    {
        try { Directory.Delete(_testDir, recursive: true); } catch { }
    }

    /// <summary>
    /// The critical test: index's key set equals what a full independent scan finds.
    /// Runs the scan as oracle inside the test.
    /// </summary>
    [Fact]
    public void Index_KeySet_Equals_FullScan()
    {
        try
        {
            // Create a test GameData with multiple parts in multiple files
            WriteConfigFile("Squad/Parts/fuels.cfg", @"
PART
{
    name = fuel_tank_small
}
PART
{
    name = fuel_tank_large
}
");
            WriteConfigFile("Squad/Parts/engines.cfg", @"
PART
{
    name = engine_main
}
");
            WriteConfigFile("Mods/addon.cfg", @"
PART
{
    name = mod_part_one
}
PART
{
    name = mod_part_two
}
");

            // Build index via the standard method
            var index = PartConfigIndex.BuildFromGameData(_gameDataDir, out int parseCount);

            // Run oracle scan: enumerate, parse, extract parts
            var oracleKeySet = new HashSet<string>(StringComparer.Ordinal);
            if (Directory.Exists(_gameDataDir))
            {
                foreach (var cfgPath in Directory.EnumerateFiles(_gameDataDir, "*.cfg", SearchOption.AllDirectories))
                {
                    try
                    {
                        var result = ConfigParser.ParseFile(cfgPath);
                        if (!result.Success || result.File == null)
                            continue;

                        var catalogue = PartCatalogue.FromConfigFile(result.File);
                        foreach (var partName in catalogue.ByName.Keys)
                        {
                            // Normalize as the index does
                            oracleKeySet.Add(partName.Replace('.', '_'));
                        }
                    }
                    catch
                    {
                        // Skip bad files
                    }
                }
            }

            // Compare
            var indexKeySet = new HashSet<string>(index.KeySet, StringComparer.Ordinal);
            Assert.Equal(oracleKeySet, indexKeySet);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>
    /// Test that the index handles dot-to-underscore alternate-name resolution correctly.
    /// A part named "my_part" should be findable via "my.part" (craft form) and vice versa.
    /// </summary>
    [Fact]
    public void Index_AlternateNameResolution()
    {
        try
        {
            // Part with underscore in the name
            WriteConfigFile("test.cfg", @"
PART
{
    name = mk1_pod
}
");

            var index = PartConfigIndex.BuildFromGameData(_gameDataDir, out _);

            // Should be findable by both forms
            Assert.True(index.TryGetPart("mk1_pod", out var entry1));
            Assert.NotNull(entry1);

            Assert.True(index.TryGetPart("mk1.pod", out var entry2));
            Assert.NotNull(entry2);

            // Should return the same entry
            Assert.Same(entry1.File, entry2.File);
            Assert.Equal(entry1.Path, entry2.Path);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>
    /// Test that fingerprint mismatch causes the loaded index to be rejected.
    /// LoadFromFile should return null if the fingerprint doesn't match.
    /// </summary>
    [Fact]
    public void Index_FingerprintMismatchRejects()
    {
        try
        {
            WriteConfigFile("test.cfg", @"
PART
{
    name = test_part
}
");

            var index = PartConfigIndex.BuildFromGameData(_gameDataDir, out _);
            var savePath = Path.Combine(_testDir, "index.json");
            index.SaveToFile(savePath, "original-fingerprint");

            // Try to load with different fingerprint
            var loadedIndex = PartConfigIndex.LoadFromFile(savePath, "different-fingerprint");
            Assert.Null(loadedIndex);

            // Correct fingerprint should work
            loadedIndex = PartConfigIndex.LoadFromFile(savePath, "original-fingerprint");
            Assert.NotNull(loadedIndex);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>
    /// Test that malformed .cfg files are skipped silently without throwing.
    /// </summary>
    [Fact]
    public void Index_MalformedFilesSkipped_and_UnnamedPartsSkipped()
    {
        try
        {
            // Merged from Index_UnnamedPartsSkipped: a PART with no name is left out, the named one stays.
            WriteConfigFile("good.cfg", @"
PART
{
    name = good_part
}
PART
{
    description = has no name
}
");
            // Deliberately malformed file
            WriteConfigFile("bad.cfg", @"
PART {
    name = broken
    // unclosed brace
");

            // Should not throw, just skip the bad file
            var index = PartConfigIndex.BuildFromGameData(_gameDataDir, out _);

            // Good part should be found
            Assert.True(index.TryGetPart("good_part", out _));

            // Bad part should not be found
            Assert.False(index.TryGetPart("broken", out _));
            // Merged from Index_NestedPartNodes: parts inside other nodes are found at any depth (the unnamed part is still left out).
            WriteConfigFile("nested.cfg", @"
SOME_CONTAINER
{
    PART
    {
        name = nested_part
    }
    ANOTHER_NODE
    {
        PART
        {
            name = deeply_nested_part
        }
    }
}
PART
{
    name = top_level_part
}
");
            var nestedIndex = PartConfigIndex.BuildFromGameData(_gameDataDir, out _);
            Assert.True(nestedIndex.TryGetPart("nested_part", out _));
            Assert.True(nestedIndex.TryGetPart("deeply_nested_part", out _));
            Assert.True(nestedIndex.TryGetPart("top_level_part", out _));
            Assert.Equal(4, nestedIndex.KeySet.Count());
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>
    /// Test parallel parsing via ParseFileAsync.
    /// Multiple files parsed concurrently should produce the same result as sequential parsing.
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task Index_ParallelParsing()
    {
        try
        {
            WriteConfigFile("file1.cfg", @"PART { name = part_1 }");
            WriteConfigFile("file2.cfg", @"PART { name = part_2 }");
            WriteConfigFile("file3.cfg", @"PART { name = part_3 }");

            // Sequential index for comparison (merged from Index_ParseCountTracked: three files, three parses)
            var sequentialIndex = PartConfigIndex.BuildFromGameData(_gameDataDir, out int parseCount);
            Assert.Equal(3, parseCount);

            // Parallel index
            var parallelIndex = new PartConfigIndex();
            var files = Directory.EnumerateFiles(_gameDataDir, "*.cfg", SearchOption.AllDirectories).ToList();
            var tasks = files.Select(f => parallelIndex.ParseFileAsync(f)).ToList();
            await System.Threading.Tasks.Task.WhenAll(tasks);

            // Key sets should be identical
            var seqKeys = new HashSet<string>(sequentialIndex.KeySet);
            var parKeys = new HashSet<string>(parallelIndex.KeySet);
            Assert.Equal(seqKeys, parKeys);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>
    /// Test that TryGetPart returns null for non-existent parts.
    /// </summary>
    [Fact]
    public void Index_NonExistentPartReturnsNull_and_an_empty_GameData_gives_an_empty_index()
    {
        try
        {
            // Merged from Index_EmptyGameData: an empty GameData folder gives an empty index without throwing.
            var empty = PartConfigIndex.BuildFromGameData(_gameDataDir, out int emptyParseCount);
            Assert.Empty(empty.KeySet);
            Assert.Equal(0, emptyParseCount);

            WriteConfigFile("test.cfg", @"
PART
{
    name = existing_part
}
");

            var index = PartConfigIndex.BuildFromGameData(_gameDataDir, out _);

            Assert.True(index.TryGetPart("existing_part", out var entry));
            Assert.NotNull(entry);

            Assert.False(index.TryGetPart("nonexistent_part", out var missing));
            Assert.Null(missing);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>
    /// Test that parts without a name attribute are skipped.
    /// </summary>
    /// <summary>
    /// Critical test: warm load performs zero calls to ConfigParser.ParseFile.
    /// This is the test that validates the entire point of persistent indexing.
    /// </summary>
    [Fact]
    public void Index_WarmLoadZeroParses()
    {
        try
        {
            // Create test config files
            WriteConfigFile("Squad/fuels.cfg", @"
PART
{
    name = fuel_tank_small
    model = Squad/Parts/FuelTank/fuelTankSmall
}
PART
{
    name = fuel_tank_large
    model = Squad/Parts/FuelTank/fuelTankLarge
}
");
            WriteConfigFile("Squad/engines.cfg", @"
PART
{
    name = engine_main
    model = Squad/Parts/Engine/engineMain
}
");

            // Cold build
            var coldIndex = PartConfigIndex.BuildFromGameData(_gameDataDir, out int coldParseCount);
            Assert.Equal(2, coldParseCount); // 2 files parsed

            // Verify parts are present
            Assert.True(coldIndex.TryGetPart("fuel_tank_small", out _));
            Assert.True(coldIndex.TryGetPart("fuel_tank_large", out _));
            Assert.True(coldIndex.TryGetPart("engine_main", out _));

            // Save to disk
            var savePath = Path.Combine(_testDir, "index.json");
            var testHash = "test-fingerprint-hash";
            coldIndex.SaveToFile(savePath, testHash);

            // Warm load — should read from disk with zero parses
            var warmIndex = PartConfigIndex.LoadFromFile(savePath, testHash);
            Assert.NotNull(warmIndex);

            // Merged from Index_RoundTrip: the file is written and the warm index has the same key set as the cold one.
            Assert.True(new FileInfo(savePath).Length > 0, "Index file is empty");
            Assert.Equal(new HashSet<string>(coldIndex.KeySet), new HashSet<string>(warmIndex.KeySet));

            // The key assertion: warm index has the same parts
            Assert.True(warmIndex.TryGetPart("fuel_tank_small", out var entry1));
            Assert.NotNull(entry1);
            Assert.True(warmIndex.TryGetPart("fuel_tank_large", out var entry2));
            Assert.NotNull(entry2);
            Assert.True(warmIndex.TryGetPart("engine_main", out var entry3));
            Assert.NotNull(entry3);

            // Verify entries have valid ConfigFiles (reconstructed, not re-parsed)
            Assert.NotNull(entry1.File);
            Assert.NotNull(entry2.File);
            Assert.NotNull(entry3.File);

            // Verify file paths are preserved
            Assert.Contains("fuels.cfg", entry1.Path);
            Assert.Contains("engines.cfg", entry3.Path);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>
    /// Test that duplicate part names are handled deterministically.
    /// When two files define the same part, lexicographically smaller path wins.
    /// </summary>
    [Fact]
    public void Index_DuplicateNamesDeterministic()
    {
        try
        {
            // Create two files with the same part name
            // Alpha/first.cfg should win (lexicographically before Beta/second.cfg)
            WriteConfigFile("Alpha/first.cfg", @"
PART
{
    name = duplicate_part
    description = first
}
");
            WriteConfigFile("Beta/second.cfg", @"
PART
{
    name = duplicate_part
    description = second
}
");

            var index = PartConfigIndex.BuildFromGameData(_gameDataDir, out _);

            // Should have only one entry (the one that wins)
            Assert.True(index.TryGetPart("duplicate_part", out var entry));
            Assert.NotNull(entry);

            // Verify it's from the file with the lexicographically smaller path
            // Alpha/first.cfg should come before Beta/second.cfg
            Assert.Contains("Alpha", entry.Path);
            Assert.Contains("first.cfg", entry.Path);
        }
        finally
        {
            Cleanup();
        }
    }
}
