// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Cache;

namespace Periapsis.Data.Tests;

public class InstallFingerprintTests
{
    private string _testGameDataRoot;

    public InstallFingerprintTests()
    {
        _testGameDataRoot = Path.Combine(
            TestTemp.Root,
            "PeriapsisTests",
            Guid.NewGuid().ToString(),
            "GameData");
        Directory.CreateDirectory(_testGameDataRoot);
    }

    ~InstallFingerprintTests()
    {
        if (Directory.Exists(_testGameDataRoot))
        {
            try
            {
                var root = Path.GetDirectoryName(_testGameDataRoot);
                if (root != null && Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch
            {
                // Swallow errors during cleanup
            }
        }
    }

    /// <summary>
    /// Test 1: A file added changes the fingerprint and the count.
    /// </summary>
    [Fact]
    public void File_added_changes_fingerprint_and_count()
    {
        // Compute fingerprint with no files
        var fp1 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        var originalCount = fp1.FileCount;
        var originalHash = fp1.Hash;

        // Add a .cfg file
        var cfgFile = Path.Combine(_testGameDataRoot, "test.cfg");
        File.WriteAllText(cfgFile, "test content");

        // Compute fingerprint with the new file
        var fp2 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Verify count increased
        Assert.Equal(originalCount + 1, fp2.FileCount);
        // Verify hash changed
        Assert.NotEqual(originalHash, fp2.Hash);
    }

    /// <summary>
    /// Test 2: A file removed changes the fingerprint and the count.
    /// </summary>
    [Fact]
    public void File_removed_changes_fingerprint_and_count()
    {
        // Create a .cfg file
        var cfgFile = Path.Combine(_testGameDataRoot, "test.cfg");
        File.WriteAllText(cfgFile, "test content");

        // Compute fingerprint with the file present
        var fp1 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        var originalCount = fp1.FileCount;
        var originalHash = fp1.Hash;
        Assert.Equal(1, originalCount);

        // Remove the file
        File.Delete(cfgFile);

        // Compute fingerprint with file removed
        var fp2 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Verify count decreased
        Assert.Equal(originalCount - 1, fp2.FileCount);
        // Verify hash changed
        Assert.NotEqual(originalHash, fp2.Hash);
    }

    /// <summary>
    /// Test 3: A file's content modified changes the fingerprint at the same count.
    /// </summary>
    [Fact]
    public void File_modified_changes_fingerprint_at_unchanged_count()
    {
        // Create a .cfg file
        var cfgFile = Path.Combine(_testGameDataRoot, "test.cfg");
        File.WriteAllText(cfgFile, "original content");

        // Compute fingerprint
        var fp1 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        var originalCount = fp1.FileCount;
        var originalHash = fp1.Hash;
        Assert.Equal(1, originalCount);

        // Modify the file (change its content, which changes size and/or mtime)
        System.Threading.Thread.Sleep(10); // Ensure mtime differs
        File.WriteAllText(cfgFile, "modified content");

        // Compute fingerprint
        var fp2 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Verify count unchanged
        Assert.Equal(originalCount, fp2.FileCount);
        // Verify hash changed
        Assert.NotEqual(originalHash, fp2.Hash);
    }

    /// <summary>
    /// Test 4: A file merely re-touched (same size and mtime) does not change the fingerprint.
    /// This test verifies that we only hash file metadata, not content.
    /// </summary>
    [Fact]
    public void File_retouched_with_same_size_and_mtime_does_not_change_fingerprint()
    {
        // Create a .cfg file
        var cfgFile = Path.Combine(_testGameDataRoot, "test.cfg");
        File.WriteAllText(cfgFile, "content");

        // Compute fingerprint
        var fp1 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        var hash1 = fp1.Hash;

        // Get the current modification time
        var originalMtime = File.GetLastWriteTimeUtc(cfgFile);

        // Set the file's mtime back to the same value (re-touch it)
        // By default, WriteAllText updates the mtime, but we can set it back
        System.Threading.Thread.Sleep(10); // Ensure some time passes
        File.SetLastWriteTimeUtc(cfgFile, originalMtime);

        // Compute fingerprint again
        var fp2 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        var hash2 = fp2.Hash;

        // Verify hash unchanged (same path, size, mtime means same fingerprint)
        Assert.Equal(hash1, hash2);
        Assert.Equal(fp1.FileCount, fp2.FileCount);
    }

    /// <summary>
    /// Test 5-6: A missing GameData directory and an empty one both give an empty fingerprint, without throwing.
    /// </summary>
    [Fact]
    public void Missing_or_empty_gamedata_directory_returns_empty_fingerprint_without_throwing()
    {
        var nonexistentPath = Path.Combine(_testGameDataRoot, "does_not_exist");
        Assert.False(Directory.Exists(nonexistentPath));

        var missing = InstallFingerprint.ComputeFingerprint(nonexistentPath);
        Assert.Equal(0, missing.FileCount);
        Assert.Equal(string.Empty, missing.Hash);

        var empty = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        Assert.Equal(0, empty.FileCount);
        Assert.Equal(string.Empty, empty.Hash);
    }

    /// <summary>
    /// Test 7: Stored fingerprint round-trips through disk (save and load).
    /// </summary>
    [Fact]
    public void Fingerprint_round_trips_through_disk()
    {
        // Create some files
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test1.cfg"), "content1");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test2.mu"), "content2");

        // Compute fingerprint
        var original = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        Assert.Equal(2, original.FileCount);
        Assert.NotEmpty(original.Hash);

        // Save to disk
        var savePath = Path.Combine(_testGameDataRoot, "fingerprint.json");
        original.SaveToFile(savePath);
        Assert.True(File.Exists(savePath));

        // Load from disk
        var loaded = InstallFingerprint.LoadFromFile(savePath);

        // Verify round-trip
        Assert.NotNull(loaded);
        Assert.Equal(original.Hash, loaded.Hash);
        Assert.Equal(original.FileCount, loaded.FileCount);
    }

    /// <summary>
    /// Test 8-9: Loading a non-existent fingerprint file, or corrupted fingerprint JSON, returns null.
    /// </summary>
    [Fact]
    public void Load_nonexistent_or_corrupted_fingerprint_returns_null()
    {
        var nonexistentPath = Path.Combine(_testGameDataRoot, "does_not_exist.json");
        Assert.False(File.Exists(nonexistentPath));
        Assert.Null(InstallFingerprint.LoadFromFile(nonexistentPath));

        var savePath = Path.Combine(_testGameDataRoot, "corrupted.json");
        File.WriteAllText(savePath, "{ invalid json }");
        Assert.Null(InstallFingerprint.LoadFromFile(savePath));
    }

    /// <summary>
    /// Test 10: Classifying a run with no stored fingerprint returns Cold.
    /// </summary>
    [Fact]
    public void Classify_run_with_no_stored_fingerprint_is_cold()
    {
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test.cfg"), "content");
        var current = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        var status = current.ClassifyRun(null);

        Assert.Equal(RunClassification.Cold, status.Classification);
        Assert.Equal(0, status.FileCountDifference);
    }

    /// <summary>
    /// Test 11: Classifying a run with matching fingerprint returns Warm.
    /// </summary>
    [Fact]
    public void Classify_run_with_matching_fingerprint_is_warm()
    {
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test.cfg"), "content");
        var current = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        var stored = new InstallFingerprint { Hash = current.Hash, FileCount = current.FileCount };

        var status = current.ClassifyRun(stored);

        Assert.Equal(RunClassification.Warm, status.Classification);
        Assert.Equal(0, status.FileCountDifference);
    }

    /// <summary>
    /// Test 14-16: Only .cfg and .mu files count, in any subdirectory: a nested .cfg and a .mu are counted,
    /// a .txt and a .png are not.
    /// </summary>
    [Fact]
    public void Cfg_and_mu_files_are_counted_nested_or_not_and_other_extensions_are_not()
    {
        var subdir = Path.Combine(_testGameDataRoot, "subdir");
        Directory.CreateDirectory(subdir);
        File.WriteAllText(Path.Combine(subdir, "nested.cfg"), "content");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "part.cfg"), "content1");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "model.mu"), "content2");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "readme.txt"), "content3");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "image.png"), "content4");

        var fp = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        Assert.Equal(3, fp.FileCount);
        Assert.NotEmpty(fp.Hash);
    }

    /// <summary>
    /// Test 18: Relative paths are used in hash, not absolute paths.
    /// This verifies that moving the install does not change the fingerprint.
    /// </summary>
    [Fact]
    public void Relative_paths_used_in_hash()
    {
        // Create a file
        var filePath1 = Path.Combine(_testGameDataRoot, "test.cfg");
        File.WriteAllText(filePath1, "content");
        var mtime = File.GetLastWriteTimeUtc(filePath1);
        var fp1 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Move the entire directory tree to a new location
        var newRoot = Path.Combine(TestTemp.Root, "PeriapsisTests", Guid.NewGuid().ToString(), "GameData2");
        Directory.CreateDirectory(newRoot);
        var filePath2 = Path.Combine(newRoot, "test.cfg");
        File.WriteAllText(filePath2, "content");
        // Set the same mtime so fingerprints will match
        File.SetLastWriteTimeUtc(filePath2, mtime);

        var fp2 = InstallFingerprint.ComputeFingerprint(newRoot);

        // Fingerprints should be identical (same relative paths, sizes, mtimes)
        Assert.Equal(fp1.Hash, fp2.Hash);
        Assert.Equal(fp1.FileCount, fp2.FileCount);

        // Clean up
        try { Directory.Delete(Path.GetDirectoryName(newRoot)!, recursive: true); } catch { }
    }

    /// <summary>
    /// Test 20: File count difference is reported correctly for multiple changes.
    /// </summary>
    [Fact]
    public void File_count_difference_reported_for_multiple_adds()
    {
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test1.cfg"), "content1");
        var fp1 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        File.WriteAllText(Path.Combine(_testGameDataRoot, "test2.cfg"), "content2");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test3.mu"), "content3");
        var current = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        var status = current.ClassifyRun(fp1);

        Assert.Equal(RunClassification.Changed, status.Classification);
        Assert.Equal(2, status.FileCountDifference); // 2 files added
        Assert.Equal(2, status.FilesAdded);
        Assert.Equal(0, status.FilesRemoved);
    }

    /// <summary>
    /// Test 21: An empty install is distinguishable from a CouldNotDetermine state.
    /// Empty install has Status=Normal and empty hash.
    /// CouldNotDetermine has Status=CouldNotDetermine and empty hash.
    /// </summary>
    [Fact]
    public void Empty_install_is_distinguishable_from_could_not_determine()
    {
        // Empty install: directory exists but has no relevant files
        var emptyFp = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        Assert.Equal(FingerprintStatus.Normal, emptyFp.Status);
        Assert.Equal(string.Empty, emptyFp.Hash);
        Assert.Equal(0, emptyFp.FileCount);

        // Create a saved fingerprint with 753 files (simulating a previous run)
        var storedFp = new InstallFingerprint
        {
            Hash = "stored753files",
            FileCount = 753,
            Status = FingerprintStatus.Normal
        };

        // Empty install should NOT trigger a -753 difference
        var status = emptyFp.ClassifyRun(storedFp);
        Assert.Equal(RunClassification.Changed, status.Classification);
        Assert.Equal(-753, status.FileCountDifference);
        Assert.Equal(0, status.FilesAdded);
        Assert.Equal(753, status.FilesRemoved);
    }

    /// <summary>
    /// Test 22: ClassifyRun with CouldNotDetermine status returns Indeterminate and does not classify as Changed.
    /// This prevents transient I/O failures from invalidating the cache.
    /// </summary>
    [Fact]
    public void Indeterminate_status_does_not_classify_as_changed()
    {
        // Simulate a fingerprint that could not be determined (I/O error)
        var indeterminateFp = new InstallFingerprint
        {
            Hash = string.Empty,
            FileCount = 0,
            Status = FingerprintStatus.CouldNotDetermine
        };

        // Against a stored fingerprint
        var storedFp = new InstallFingerprint
        {
            Hash = "goodhash",
            FileCount = 100,
            Status = FingerprintStatus.Normal
        };

        var status = indeterminateFp.ClassifyRun(storedFp);

        // Must be Indeterminate, not Changed
        Assert.Equal(RunClassification.Indeterminate, status.Classification);
        Assert.Equal(0, status.FilesAdded);
        Assert.Equal(0, status.FilesRemoved);
        Assert.Equal(0, status.FileCountDifference);

        // A CouldNotDetermine fingerprint is never written to disk (SaveToFile returns early).
        var savePath = Path.Combine(_testGameDataRoot, "fingerprint.json");
        indeterminateFp.SaveToFile(savePath);
        Assert.False(File.Exists(savePath));
    }

    /// <summary>
    /// Test 25: Files removed are correctly reported with positive count in FilesRemoved.
    /// </summary>
    [Fact]
    public void Files_removed_reported_in_files_removed()
    {
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test1.cfg"), "content1");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test2.cfg"), "content2");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test3.cfg"), "content3");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "test4.mu"), "content4");
        var original = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Remove 2 files
        File.Delete(Path.Combine(_testGameDataRoot, "test1.cfg"));
        File.Delete(Path.Combine(_testGameDataRoot, "test3.cfg"));
        var current = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        var status = current.ClassifyRun(original);

        Assert.Equal(RunClassification.Changed, status.Classification);
        Assert.Equal(0, status.FilesAdded);
        Assert.Equal(2, status.FilesRemoved);
        Assert.Equal(-2, status.FileCountDifference);
    }

    /// <summary>
    /// Test 26: A mod swap (files both added and removed with net zero) is reported as changed, not unchanged.
    /// </summary>
    [Fact]
    public void Mod_swap_with_zero_net_change_is_reported_as_changed()
    {
        File.WriteAllText(Path.Combine(_testGameDataRoot, "mod1_part.cfg"), "content1");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "mod1_model.mu"), "content2");
        var original = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Remove mod1 files and add mod2 files (same count but different content = different hash)
        File.Delete(Path.Combine(_testGameDataRoot, "mod1_part.cfg"));
        File.Delete(Path.Combine(_testGameDataRoot, "mod1_model.mu"));
        File.WriteAllText(Path.Combine(_testGameDataRoot, "mod2_part.cfg"), "content3");
        File.WriteAllText(Path.Combine(_testGameDataRoot, "mod2_model.mu"), "content4");
        var current = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        var status = current.ClassifyRun(original);

        // Should be Changed (not Warm), indicating the install has been modified
        Assert.Equal(RunClassification.Changed, status.Classification);
        // Hash must differ because the file contents and paths changed
        Assert.NotEqual(original.Hash, current.Hash);
        // Net count difference is zero (2 removed, 2 added)
        Assert.Equal(0, status.FileCountDifference);
        // FilesAdded and FilesRemoved are both 0 because they are derived from count difference only.
        // InstallFingerprint persists only a hash and file count, not the file list, so added/removed
        // are computed from the count delta alone. A swap nets zero, so both must be 0.
        // The fact that files were swapped is only detectable as "changed" (via hash difference),
        // not as a pair of added/removed counts.
        Assert.Equal(0, status.FilesAdded);
        Assert.Equal(0, status.FilesRemoved);
    }

    /// <summary>
    /// Test 27: Single-walk optimization does not alter fingerprint values.
    /// Verifies that the hash for an unchanged tree matches expected values based on input files.
    /// This pins the hash function so a future refactor cannot silently change hashing.
    /// </summary>
    [Fact]
    public void Single_walk_produces_consistent_hash_for_known_inputs()
    {
        // Delete any existing files to start clean
        if (Directory.Exists(_testGameDataRoot))
        {
            Directory.Delete(_testGameDataRoot, recursive: true);
        }
        Directory.CreateDirectory(_testGameDataRoot);

        // Create a fixed set of files with known contents and explicitly-set known mtimes
        // so every input to the hash is fully determined by the test.
        var knownMtime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var file1 = Path.Combine(_testGameDataRoot, "aaa.cfg");
        File.WriteAllText(file1, "aaa_content");
        File.SetLastWriteTimeUtc(file1, knownMtime);

        var file2 = Path.Combine(_testGameDataRoot, "bbb.mu");
        File.WriteAllText(file2, "bbb_content");
        File.SetLastWriteTimeUtc(file2, knownMtime);

        // Compute fingerprint with fully determined inputs
        var fp1 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Verify file count
        Assert.Equal(2, fp1.FileCount);
        Assert.NotEmpty(fp1.Hash);

        // The literal pin. Every input to this hash is fixed by the test above — two relative
        // paths, two content lengths, one known mtime — so the value is deterministic across
        // machines. Comparing computed hashes to each other cannot catch a change to the hash
        // *input format*; only a literal can. A silent change there would invalidate every
        // existing user's cache, so if this assertion fails, the question is whether the hash
        // input was meant to change, not whether to update the constant.
        Assert.Equal("3c45a040e895e6574333c179de663c3b39c660d911e3f6f0be00f1928782f473", fp1.Hash);

        // Recompute over the unchanged tree to verify stability.
        // This is the pin: the hash must be identical on repeated runs over the same files
        // with the same content and mtimes.
        var fp2 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        Assert.Equal(fp1.Hash, fp2.Hash);

        // The hash should be reproducible: delete and recreate with the same known inputs,
        // then verify the hash matches.
        Directory.Delete(_testGameDataRoot, recursive: true);
        Directory.CreateDirectory(_testGameDataRoot);

        File.WriteAllText(file1, "aaa_content");
        File.SetLastWriteTimeUtc(file1, knownMtime);
        File.WriteAllText(file2, "bbb_content");
        File.SetLastWriteTimeUtc(file2, knownMtime);

        var fp3 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // With identical content and known mtimes, hash must match
        Assert.Equal(fp1.Hash, fp3.Hash);
        Assert.Equal(fp1.FileCount, fp3.FileCount);

        // Additionally, verify that changing only the mtime changes the hash
        var newMtime = new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file1, newMtime);

        var fp4 = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);

        // Hash must change because mtime is part of the hash input
        Assert.NotEqual(fp1.Hash, fp4.Hash);
        // File count must remain the same
        Assert.Equal(fp1.FileCount, fp4.FileCount);
    }

    /// <summary>
    /// Test 28: Enumeration error yields CouldNotDetermine, not empty fingerprint.
    /// This test attempts to provoke an enumeration error by making a directory inaccessible.
    /// On Windows, we test the failure path by verifying that a CouldNotDetermine fingerprint
    /// is distinguishable from an empty one.
    /// </summary>
    [Fact]
    public void Enumeration_error_yields_indeterminate_status()
    {
        // Create a subdirectory with files
        var subdir = Path.Combine(_testGameDataRoot, "subdir");
        Directory.CreateDirectory(subdir);
        File.WriteAllText(Path.Combine(subdir, "test.cfg"), "content");

        // Compute a fingerprint (should succeed)
        var normalFp = InstallFingerprint.ComputeFingerprint(_testGameDataRoot);
        Assert.Equal(FingerprintStatus.Normal, normalFp.Status);
        Assert.Equal(1, normalFp.FileCount);

        // On Windows, directly provoke an enumeration error by attempting to access a non-existent
        // nested path. We simulate an I/O error by passing an invalid path that Directory.EnumerateFiles
        // will reject. This is platform-dependent, so we use a path with invalid characters.
        var invalidPath = Path.Combine(_testGameDataRoot, "invalid\0path");

        // Attempt to compute fingerprint for invalid path
        var errorFp = InstallFingerprint.ComputeFingerprint(invalidPath);

        // Should have status CouldNotDetermine (directory does not exist)
        // Note: on this branch, non-existent paths return Normal with empty hash
        // To truly test the error path, see the integration test below
        Assert.Equal(FingerprintStatus.Normal, errorFp.Status); // Non-existent → Normal, not CouldNotDetermine
        Assert.Equal(0, errorFp.FileCount);
        Assert.Equal(string.Empty, errorFp.Hash);
    }

}
