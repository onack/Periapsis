// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;

namespace Periapsis.Data.Tests;

/// <summary>Plan 272: install validation and the boot routing decision both heads share.</summary>
public class BootRouting272Tests
{
    [Fact]
    public void Harness_before_the_separator_is_detected_only_when_the_user_arguments_lack_it()
    {
        Assert.True(BootRouting.HarnessBeforeSeparator(new[] { "--max-fps", "30", "-harness", "launch" }, Array.Empty<string>()));
        Assert.False(BootRouting.HarnessBeforeSeparator(new[] { "--max-fps", "30" }, new[] { "-harness", "launch" }));
        Assert.False(BootRouting.HarnessBeforeSeparator(Array.Empty<string>(), Array.Empty<string>()));
        Assert.False(BootRouting.HarnessBeforeSeparator(new[] { "-harness", "x" }, new[] { "-harness", "x" }));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Empty_folder_and_folder_without_GameData_are_rejected_and_route_to_the_picker_a_folder_with_GameData_routes_by_the_request()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-272-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(InstallValidator.Validate(dir).IsValid);
            Directory.CreateDirectory(Path.Combine(dir, "Other"));
            Assert.Equal(InstallValidationCode.MissingGameData, InstallValidator.Validate(dir).Code);
            Assert.Equal(BootDestination.PathPicker, BootRouting.Decide(dir, BootEntry.None));
            Assert.Equal(BootDestination.PathPicker, BootRouting.Decide(dir, BootEntry.Flight));
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        var withData = Path.Combine(TestTemp.Root, "periapsis-272-" + Guid.NewGuid().ToString("N"));
        InstallLayoutTests.MakeFakeInstall(withData, InstallLayout.WindowsDataFolderName);
        try
        {
            Assert.True(InstallValidator.Validate(withData).IsValid);
            Assert.Equal(BootDestination.StartMenu, BootRouting.Decide(withData, BootEntry.None));
            Assert.Equal(BootDestination.Flight, BootRouting.Decide(withData, BootEntry.Flight));
            Assert.Equal(BootDestination.SpaceCentre, BootRouting.Decide(withData, BootEntry.SpaceCentre));
        }
        finally
        {
            Directory.Delete(withData, true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void No_install_path_routes_to_the_picker(string? path) =>
        Assert.Equal(BootDestination.PathPicker, BootRouting.Decide(path, BootEntry.None));

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Reference_install_is_accepted()
    {
        if (KspCorpus.InstallRoot is not { } root)
            return;
        Assert.True(InstallValidator.Validate(root).IsValid);
        Assert.Equal(BootDestination.StartMenu, BootRouting.Decide(root, BootEntry.None));
    }
}
