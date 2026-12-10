// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// The boot reads every installed mod's DLL headers on all cores and keeps them between starts (size and write time decide when one is read again).
/// The memo and the cache file are process-wide, so this class is in the <c>NativeWorld</c> collection: no other test that loads mods runs beside it (plan 2242).
/// </summary>
[Collection("NativeWorld")]
public sealed class ModDependenciesCacheTests
{
    private static string MakeGameData(string root, out string[] dlls)
    {
        var gameData = Path.Combine(root, "GameData");
        Directory.CreateDirectory(Path.Combine(gameData, "ModA"));
        Directory.CreateDirectory(Path.Combine(gameData, "ModB"));
        var xunit = typeof(FactAttribute).Assembly.Location;
        var data = typeof(ConfigDatabase).Assembly.Location;
        var a = Path.Combine(gameData, "ModA", "A.dll");
        var b = Path.Combine(gameData, "ModB", "B.dll");
        File.Copy(xunit, a);
        File.Copy(data, b);
        dlls = new[] { a, b };
        return gameData;
    }

    private static string Describe(IReadOnlyDictionary<string, IReadOnlyList<string>> map) =>
        string.Join("|", map.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + string.Join(",", p.Value)));

    // The modhost test temp base (CorpusCopy.RunRoot: C:\tmp\periapsis-tests on Windows, one run folder per process), not the shared system temp folder.
    private static string NewRoot() => Path.Combine(CorpusCopy.RunRoot, "moddep-" + Guid.NewGuid().ToString("N")[..8]);

    [Fact]
    public void A_parallel_read_gives_what_reading_each_header_one_by_one_gives()
    {
        var root = NewRoot();
        try
        {
            var gameData = MakeGameData(root, out var dlls);
            ModDependencies.ResetMemo();
            var folders = new[] { "ModA", "ModB" };
            var (dependsOn, names) = ModDependencies.Read(gameData, folders);
            ModDependencies.ResetMemo();
            var serial = dlls.Select(ModDependencies.ItemOf).ToList();

            Assert.Equal(serial[0].Assembly, names["ModA"].Single());
            Assert.Equal(serial[1].Assembly, names["ModB"].Single());
            Assert.Equal(2, dependsOn.Count);
        }
        finally
        {
            ModDependencies.ResetMemo();
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_second_read_opens_no_header_and_a_changed_dll_is_read_again()
    {
        var root = NewRoot();
        try
        {
            var gameData = MakeGameData(root, out var dlls);
            var cache = Path.Combine(root, "cache", "deps.txt");
            ModDependencies.ResetMemo();
            ModDependencies.UseCacheFile(cache);
            var folders = new[] { "ModA", "ModB" };
            var first = ModDependencies.Read(gameData, folders);
            Assert.True(File.Exists(cache));

            // A new process: the memo is empty, the file holds the headers.
            ModDependencies.ResetMemo();
            ModDependencies.UseCacheFile(cache);
            var before = ModDependencies.HeadersRead;
            var second = ModDependencies.Read(gameData, folders);
            Assert.Equal(0, ModDependencies.HeadersRead - before);
            Assert.Equal(Describe(first.AssemblyNames), Describe(second.AssemblyNames));
            Assert.Equal(Describe(first.DependsOn), Describe(second.DependsOn));

            // One DLL changes (its write time): only that one is opened.
            File.SetLastWriteTimeUtc(dlls[0], File.GetLastWriteTimeUtc(dlls[0]).AddMinutes(5));
            before = ModDependencies.HeadersRead;
            ModDependencies.Read(gameData, folders);
            Assert.Equal(1, ModDependencies.HeadersRead - before);

            // A deleted cache file is rebuilt from the DLLs.
            File.Delete(cache);
            ModDependencies.ResetMemo();
            ModDependencies.UseCacheFile(cache);
            ModDependencies.Read(gameData, folders);
            Assert.True(File.Exists(cache));
        }
        finally
        {
            ModDependencies.ResetMemo();
            Directory.Delete(root, true);
        }
    }
}
