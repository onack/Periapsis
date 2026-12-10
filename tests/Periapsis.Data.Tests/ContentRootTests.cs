// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;

namespace Periapsis.Data.Tests;

public class ContentRootTests
{
    [Fact]
    public void Temp_dir_without_GameData_fails_clearly_and_with_empty_GameData_physics_and_data_folder_validates_and_resolves()
    {
        var bare = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "periapsis-cr-" + Guid.NewGuid().ToString("N")));
        try
        {
            var result = InstallValidator.Validate(bare.FullName);
            Assert.False(result.IsValid);
            Assert.Equal(InstallValidationCode.MissingGameData, result.Code);
            Assert.Contains("GameData", result.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Exception", result.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { bare.Delete(recursive: true); } catch { /* best effort */ }
        }

        var temp = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "periapsis-cr-" + Guid.NewGuid().ToString("N")));
        try
        {
            InstallLayoutTests.MakeFakeInstall(temp.FullName, InstallLayout.WindowsDataFolderName);
            var gameData = new DirectoryInfo(Path.Combine(temp.FullName, "GameData"));
            var result = InstallValidator.Validate(temp.FullName);
            Assert.True(result.IsValid);
            Assert.Equal(InstallValidationCode.Ok, result.Code);
            Assert.Equal(Path.GetFullPath(temp.FullName), result.InstallRoot);
            Assert.Equal(Path.GetFullPath(gameData.FullName), result.GameDataPath);

            var resolved = ContentRootResolver.Resolve(ContentRootSettings.WithInstall(temp.FullName));
            Assert.Equal(ContentRootMode.InstallAndDemo, resolved.Mode);
            Assert.True(resolved.IsReady);
            Assert.True(resolved.InstallValidation!.IsValid);
            Assert.Contains("content-roots:", resolved.FormatSummary());
            Assert.Contains("read-only", resolved.FormatSummary());
        }
        finally
        {
            try { temp.Delete(recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void Null_or_empty_install_demo_only_mode_ok()
    {
        Assert.Equal(ContentRootMode.DemoOnly, ContentRootSettings.DemoOnly.Mode);
        Assert.Equal(ContentRootMode.DemoOnly, ContentRootSettings.WithInstall("").Mode);
        Assert.Equal(ContentRootMode.DemoOnly, ContentRootSettings.WithInstall("   ").Mode);

        var roots = ContentRootResolver.Resolve(ContentRootSettings.DemoOnly);
        Assert.Equal(ContentRootMode.DemoOnly, roots.Mode);
        Assert.Null(roots.InstallRoot);
        Assert.Null(roots.InstallValidation);
        Assert.True(roots.IsReady is false);

        var emptyValidate = InstallValidator.Validate(null);
        Assert.Equal(InstallValidationCode.PathEmpty, emptyValidate.Code);
        Assert.False(emptyValidate.IsValid);
    }

    [Fact]
    public void Path_not_found_and_not_directory_have_clear_codes()
    {
        var missing = Path.Combine(TestTemp.Root, "periapsis-no-such-" + Guid.NewGuid().ToString("N"));
        var missingResult = InstallValidator.Validate(missing);
        Assert.Equal(InstallValidationCode.PathNotFound, missingResult.Code);
        Assert.Contains(missing, missingResult.Message, StringComparison.OrdinalIgnoreCase);

        var file = Path.Combine(TestTemp.Root, "periapsis-file-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(file, "x");
        try
        {
            var notDir = InstallValidator.Validate(file);
            Assert.Equal(InstallValidationCode.NotADirectory, notDir.Code);
        }
        finally
        {
            try { File.Delete(file); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void Settings_save_reload_round_trip_to_temp_path()
    {
        var path = Path.Combine(TestTemp.Root, "periapsis-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var missing = ContentRootSettingsStore.Load(path);
            Assert.Equal(ContentRootMode.DemoOnly, missing.Mode);
            Assert.Null(missing.InstallPath);

            var installDir = Path.Combine(TestTemp.Root, "fake-install");
            var saved = ContentRootSettings.WithInstall(installDir);
            ContentRootSettingsStore.Save(saved, path);
            Assert.True(File.Exists(path));

            var loaded = ContentRootSettingsStore.Load(path);
            Assert.Equal(ContentRootMode.InstallAndDemo, loaded.Mode);
            Assert.Equal(installDir.Trim(), loaded.InstallPath);
            Assert.Equal(ContentRootSettings.CurrentSchemaVersion, loaded.SchemaVersion);

            Assert.True(ContentRootSettingsStore.Clear(path));
            Assert.False(File.Exists(path));
            Assert.Equal(ContentRootMode.DemoOnly, ContentRootSettingsStore.Load(path).Mode);
            Assert.False(ContentRootSettingsStore.Clear(path));
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void ResolveSettingsPath_prefers_explicit_over_default()
    {
        var explicitPath = Path.Combine(TestTemp.Root, "explicit-settings.json");
        var resolved = ContentRootSettingsStore.ResolveSettingsPath(explicitPath);
        Assert.Equal(Path.GetFullPath(explicitPath), resolved);
        Assert.Contains("Periapsis", ContentRootSettingsStore.DefaultSettingsPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("content-root.json", ContentRootSettingsStore.DefaultSettingsPath, StringComparison.OrdinalIgnoreCase);
    }
}
