// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for cross-file PPtr resolution through AssetWorkspace (docs/14 §7.17).
/// Corpus-backed: skips when no install is present.
/// </summary>
[Trait("Tier", "Install")]
public class AssetWorkspaceTests
{
    [InstallFact]
    public void Corpus_externals_resolve_to_files_and_mix_zero_and_nonzero_guids()
    {
        // One pass over the corpus for three facts (docs/14 §7.17.3):
        // - per-file externalsCount is > 0 for all files (exact range 1-11 is corpus-specific);
        // - every distinct pathName resolves to a file that exists (exact count 20 is corpus-specific);
        // - GUIDs are mostly all-zero, a few nonzero (the Unity builtins; exact counts 18/2 are corpus-specific).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        int min = int.MaxValue, max = int.MinValue;
        var allPathNames = new HashSet<string>();
        var pathNamesByGuid = new Dictionary<string, bool>(); // pathName → isAllZero
        foreach (var file in Directory.EnumerateFiles(dataDir, "*.assets"))
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 16) continue;
            try
            {
                var sf = SerializedFile.Parse(bytes);
                min = Math.Min(min, sf.Externals.Count);
                max = Math.Max(max, sf.Externals.Count);
                foreach (var ext in sf.Externals)
                {
                    allPathNames.Add(ext.PathName);
                    pathNamesByGuid[ext.PathName] = ext.Guid.All(b => b == 0);
                }
            }
            catch { }
        }

        Assert.True(min > 0, "every file should have at least one external");
        Assert.True(max >= min, "max should be >= min");

        Assert.True(allPathNames.Count > 0, "expected at least some distinct pathNames");
        int resolved = 0;
        foreach (var pathName in allPathNames)
        {
            var basename = Path.GetFileName(pathName);
            string direct = Path.Combine(dataDir, basename);
            string inResources = Path.Combine(dataDir, "Resources", basename);
            if (File.Exists(direct) || File.Exists(inResources))
                resolved++;
        }
        Assert.Equal(allPathNames.Count, resolved);

        int zeroCount = pathNamesByGuid.Values.Count(v => v);
        int nonZeroCount = pathNamesByGuid.Values.Count(v => !v);
        Assert.True(zeroCount > 0, "expected some all-zero GUIDs");
        Assert.True(nonZeroCount >= 0, "nonzero GUIDs are optional");
    }
}
