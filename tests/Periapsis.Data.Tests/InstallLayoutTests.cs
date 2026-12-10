// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1637: the player data folder of each edition's install layout, and the validity check built on it.</summary>
public class InstallLayoutTests
{
    private const string MacData = "KSP.app/Contents/Resources/Data";
    private const string LauncherData = "KSPLauncher.app/Contents/Resources/Data";

    /// <summary>Makes a fake install under <paramref name="root"/>: <c>GameData</c>, <c>Physics.cfg</c>, and each given data folder (relative, '/'-separated).</summary>
    internal static void MakeFakeInstall(string root, params string[] dataFolders)
    {
        Directory.CreateDirectory(Path.Combine(root, "GameData"));
        File.WriteAllText(Path.Combine(root, "Physics.cfg"), "");
        foreach (var folder in dataFolders)
            Directory.CreateDirectory(Path.Combine(root, Path.Combine(folder.Split('/'))));
    }

    private static string NewRoot() => Path.Combine(TestTemp.Root, "periapsis-1637-" + Guid.NewGuid().ToString("N"));

    private static void WithInstall(Action<string> body, params string[] dataFolders)
    {
        var root = NewRoot();
        MakeFakeInstall(root, dataFolders);
        try { body(root); }
        finally { try { Directory.Delete(root, true); } catch { /* best effort */ } }
    }

    private static string Full(string root, string relative) => Path.GetFullPath(Path.Combine(root, Path.Combine(relative.Split('/'))));

    [Fact]
    public void Windows_layout_resolves_its_data_folder_and_validates() => WithInstall(root =>
    {
        Assert.Equal(Full(root, "KSP_x64_Data"), InstallLayout.ResolveDataDirectory(root));
        var result = InstallValidator.Validate(root);
        Assert.True(result.IsValid, result.Message);
        Assert.Equal(Full(root, "KSP_x64_Data"), result.DataDirectory);
    }, "KSP_x64_Data");

    [Fact]
    public void Mac_layout_resolves_the_game_bundle_not_the_launcher_and_validates() => WithInstall(root =>
    {
        Assert.Equal(Full(root, MacData), InstallLayout.ResolveDataDirectory(root));
        Assert.Equal(Full(root, MacData), InstallLayout.DataDirectoryOf(root));
        var result = InstallValidator.Validate(root);
        Assert.True(result.IsValid, result.Message);
        Assert.Equal(Full(root, MacData), result.DataDirectory);
        Assert.Equal(Path.GetFullPath(root), InstallLayout.InstallRootOfDataDirectory(Full(root, MacData)));
    }, LauncherData, MacData);

    [Fact]
    public void Data_folder_name_precedence_and_the_linux_player_name()
    {
        WithInstall(root =>
            Assert.Equal(Full(root, "KSP_Data"), InstallLayout.ResolveDataDirectory(root)), "KSP_Data");
        WithInstall(root =>
            Assert.Equal(Full(root, "KSP_x64_Data"), InstallLayout.ResolveDataDirectory(root)), MacData, "KSP_x64_Data");
    }

    [Fact]
    public void Missing_data_folder_fails_validation_and_a_launcher_only_bundle_is_not_a_data_folder()
    {
        WithInstall(root =>
        {
            Assert.Null(InstallLayout.ResolveDataDirectory(root));
            Assert.Equal(Path.Combine(root, "KSP_x64_Data"), InstallLayout.DataDirectoryOf(root));
            var result = InstallValidator.Validate(root);
            Assert.False(result.IsValid);
            Assert.Equal(InstallValidationCode.MissingDataFolder, result.Code);
        });
        WithInstall(root =>
        {
            Assert.Null(InstallLayout.ResolveDataDirectory(root));
            Assert.Equal(InstallValidationCode.MissingDataFolder, InstallValidator.Validate(root).Code);
            Assert.Null(InstallLayout.InstallRootOfDataDirectory(Full(root, LauncherData)));
        }, LauncherData);
    }

    [Fact]
    public void Missing_physics_config_fails_validation()
    {
        var root = NewRoot();
        MakeFakeInstall(root, MacData);
        File.Delete(Path.Combine(root, "Physics.cfg"));
        try
        {
            Assert.Equal(InstallValidationCode.MissingPhysicsConfig, InstallValidator.Validate(root).Code);
        }
        finally { try { Directory.Delete(root, true); } catch { /* best effort */ } }
    }

    [Fact]
    public void Windows_data_folder_maps_back_to_its_root()
    {
        var root = Path.GetFullPath(NewRoot());
        Assert.Equal(root, InstallLayout.InstallRootOfDataDirectory(Path.Combine(root, "KSP_x64_Data")));
        Assert.Null(InstallLayout.InstallRootOfDataDirectory(Path.Combine(root, "GameData")));
    }
}
