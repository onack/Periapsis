// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

public class SavesLocationTests
{
    private static string P(params string[] parts) => Path.Combine(parts);

    [Fact]
    public void Each_platform_keeps_its_saves_folder_and_Linux_prefers_XDG_data_home()
    {
        var windows = SavesLocation.Resolve(SavesPlatform.Windows, "ignored-home", P("c", "Users", "u", "AppData", "Local"), "ignored-xdg");
        Assert.Equal(P("c", "Users", "u", "AppData", "Local", "Periapsis", "Saves"), windows);

        var mac = SavesLocation.Resolve(SavesPlatform.MacOS, P("Users", "u"), "ignored", "ignored-xdg");
        Assert.Equal(P("Users", "u", "Library", "Application Support", "Periapsis", "Saves"), mac);

        var linux = SavesLocation.Resolve(SavesPlatform.Linux, P("home", "u"), "ignored", P("data", "xdg"));
        Assert.Equal(P("data", "xdg", "Periapsis", "Saves"), linux);
    }

    [Theory]
    [InlineData(null)]
    public void Linux_WithoutXdgDataHome_UsesDotLocalShare(string? xdg)
    {
        var path = SavesLocation.Resolve(SavesPlatform.Linux, P("home", "u"), "ignored", xdg);
        Assert.Equal(P("home", "u", ".local", "share", "Periapsis", "Saves"), path);
    }
}
