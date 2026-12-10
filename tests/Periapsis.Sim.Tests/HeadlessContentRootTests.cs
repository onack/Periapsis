// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Headless;

namespace Periapsis.Sim.Tests;

/// <summary>CLI wiring for content roots (U1). Uses temp settings path so AppData is never touched.</summary>
[Collection(SerialCollection.Name)] // redirects Console.Out / Console.Error
public class HeadlessContentRootTests
{
    private static readonly object ConsoleLock = new();

    private static (int ExitCode, string StdErr) RunMain(params string[] args)
    {
        lock (ConsoleLock)
        {
            var prevOut = Console.Out;
            var prevErr = Console.Error;
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            try
            {
                Console.SetOut(stdout);
                Console.SetError(stderr);
                var code = Program.Main(args);
                return (code, stderr.ToString());
            }
            finally
            {
                Console.SetOut(prevOut);
                Console.SetError(prevErr);
            }
        }
    }

    [Fact]
    public void Print_content_roots_demo_only_shows_demo_and_no_install()
    {
        var settings = Path.Combine(TestTemp.Root, "periapsis-hcr-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var (code, err) = RunMain(
                "--print-content-roots",
                "--demo-only",
                "--steps", "0",
                "--no-status",
                "--settings-path", settings);

            Assert.Equal(0, code);
            Assert.Contains("content-roots:", err);
            Assert.Contains("mode=DemoOnly", err);
            Assert.Contains("install=(none)", err);
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void Install_temp_with_GameData_validates_ok()
    {
        var settings = Path.Combine(TestTemp.Root, "periapsis-hcr-" + Guid.NewGuid().ToString("N") + ".json");
        var install = Directory.CreateDirectory(
            Path.Combine(TestTemp.Root, "periapsis-fake-install-" + Guid.NewGuid().ToString("N")));
        try
        {
            Directory.CreateDirectory(Path.Combine(install.FullName, "GameData"));
            File.WriteAllText(Path.Combine(install.FullName, "Physics.cfg"), ""); // plan 1637: an install also needs Physics.cfg and a data folder
            Directory.CreateDirectory(Path.Combine(install.FullName, "KSP_x64_Data"));

            var (code, err) = RunMain(
                "--install", install.FullName,
                "--print-content-roots",
                "--steps", "0",
                "--no-status",
                "--settings-path", settings);

            Assert.Equal(0, code);
            Assert.Contains("mode=InstallAndDemo", err);
            Assert.Contains("validation=ok", err);
            Assert.Contains("GameData", err);
            Assert.True(File.Exists(settings), "install should save settings by default");

            var loaded = ContentRootSettingsStore.Load(settings);
            Assert.Equal(ContentRootMode.InstallAndDemo, loaded.Mode);
            Assert.Equal(Path.GetFullPath(install.FullName), Path.GetFullPath(loaded.InstallPath!));
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
            try { install.Delete(recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void Invalid_install_fails_fast_nonzero()
    {
        var settings = Path.Combine(TestTemp.Root, "periapsis-hcr-" + Guid.NewGuid().ToString("N") + ".json");
        var empty = Directory.CreateDirectory(
            Path.Combine(TestTemp.Root, "periapsis-bad-install-" + Guid.NewGuid().ToString("N")));
        try
        {
            var (code, err) = RunMain(
                "--install", empty.FullName,
                "--steps", "0",
                "--no-status",
                "--settings-path", settings);

            Assert.NotEqual(0, code);
            Assert.Contains("invalid --install", err, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("GameData", err, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(settings), "failed install must not save settings");
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
            try { empty.Delete(recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void Existing_demo_run_without_new_flags_still_works()
    {
        var settings = Path.Combine(TestTemp.Root, "periapsis-hcr-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // Empty settings path → demo-only load; no install flags.
            var (code, _) = RunMain(
                "--steps", "2",
                "--dt", "1",
                "--no-status",
                "--settings-path", settings);
            Assert.Equal(0, code);
        }
        finally
        {
            try { if (File.Exists(settings)) File.Delete(settings); } catch { /* best effort */ }
        }
    }
}
