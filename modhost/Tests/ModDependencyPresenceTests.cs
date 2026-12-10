// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2018 (issue 19): a mod whose dependency the host presents itself is not held back. ModuleManager is presented by the host (the patch step runs in
/// the host; the stand-in list answers it from the install's <c>ModuleManager*.dll</c>), so KSPCommunityFixes, and ROUtils and ProceduralParts through it,
/// load when the player's list does not name the patcher's file. ReStock's install check walks the root's first GameData child for its own folder.
/// </summary>
[Collection("NativeWorld")]
public sealed class ModDependencyPresenceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        OperatingSystem.IsWindows() ? @"C:\tmp\periapsis-tests" : Path.Combine(Path.GetTempPath(), "periapsis-tests"),
        "deppresence-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // a file still open elsewhere: the next run's folder is its own
        }
    }

    [Fact]
    public void No_ModuleManager_file_means_the_host_presents_no_name()
    {
        var gameData = Path.Combine(_root, "GameData");
        Touch(Path.Combine(gameData, "KSPCommunityFixes", "Plugins", "KSPCommunityFixes.dll"));

        Assert.Empty(NativeModLoader.PresentedAssemblyNames(gameData));
    }

    [Fact]
    public void A_ModuleManager_file_that_is_not_an_assembly_is_not_presented()
    {
        var gameData = Path.Combine(_root, "GameData");
        Touch(Path.Combine(gameData, "ModuleManager.4.2.3.dll"));

        Assert.Empty(NativeModLoader.PresentedAssemblyNames(gameData));
    }

    [Fact]
    public void The_root_GameData_child_of_the_database_lists_every_folder_so_a_mod_finds_its_own_url()
    {
        var gameData = Path.Combine(_root, "GameData");
        Touch(Path.Combine(gameData, "ReStock", "Plugins", "Restock.dll"));
        Touch(Path.Combine(gameData, "Squad", "Parts", "part.cfg"));
        var database = new UrlDir(null, gameData, UrlDir.DirectoryType.GameData);

        // ReStock takes the first child of the root typed GameData, then walks its url "ReStock/Plugins" from there.
        var gameDataChild = database.children.First(c => c.type == UrlDir.DirectoryType.GameData);
        Assert.NotNull(gameDataChild.GetDirectory("ReStock/Plugins"));
        Assert.NotNull(gameDataChild.GetDirectory("Squad"));
    }

    [Fact]
    public void A_mod_needing_ModuleManager_is_held_back_unless_the_host_presents_it()
    {
        var corpus = Environment.GetEnvironmentVariable("PERIAPSIS_MOD_CORPUS");
        if (string.IsNullOrWhiteSpace(corpus) || !Directory.Exists(Path.Combine(corpus, "GameData")))
            return; // the install is not named: nothing to read (the run reports the install as absent)
        var gameData = Path.Combine(corpus, "GameData");
        var dlls = NativeModLoader.PluginDlls(gameData, "KSPCommunityFixes");
        var community = dlls.FirstOrDefault(p => Path.GetFileName(p) == "KSPCommunityFixes.dll");
        if (community is null)
            return;

        var without = NativeModLoader.MissingDependencies(dlls);
        Assert.Contains(without, held => held.Path == community && held.Missing == "ModuleManager");

        var with = NativeModLoader.MissingDependencies(dlls, NativeModLoader.PresentedAssemblyNames(gameData));
        Assert.Empty(with);
    }

    private static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Array.Empty<byte>());
    }
}
