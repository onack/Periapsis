// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using Xunit;
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

public class GameSettingsStoreTests
{
    private readonly string _dir;
    private readonly string _path;

    public GameSettingsStoreTests()
    {
        _dir = Path.Combine(
            TestTemp.Root,
            "PeriapsisTests",
            $"GameSettings_{Guid.NewGuid()}");
        _path = Path.Combine(_dir, "settings.json");
    }

    ~GameSettingsStoreTests()
    {
        if (Directory.Exists(_dir))
        {
            try
            {
                Directory.Delete(_dir, recursive: true);
            }
            catch
            {
                // Swallow errors during cleanup
            }
        }
    }

    #region Path resolution

    [Fact]
    public void ResolveSettingsPath_Folder_MeansTheFileInsideIt_AndSaveWorks()
    {
        // Plan 717: -game-settings given a folder crashed the boot (a save onto a folder threw).
        var folder = Path.Combine(_dir, "asfolder");
        Directory.CreateDirectory(folder);
        var expected = Path.Combine(Path.GetFullPath(folder), GameSettingsStore.FileName);

        Assert.Equal(expected, GameSettingsStore.ResolveSettingsPath(folder));
        Assert.Equal(expected, GameSettingsStore.ResolveSettingsPath(Path.Combine(_dir, "notyet") + Path.DirectorySeparatorChar)
            .Replace("notyet", "asfolder"));

        GameSettingsStore.Save(GameSettingsFile.Default, folder);
        Assert.True(File.Exists(expected));
    }

    [Fact]
    public void ResolveSettingsPath_ExplicitArgument_WinsOverEnvironment()
    {
        var previous = Environment.GetEnvironmentVariable(GameSettingsStore.EnvSettingsPath);
        try
        {
            Environment.SetEnvironmentVariable(GameSettingsStore.EnvSettingsPath, _path);

            var resolved = GameSettingsStore.ResolveSettingsPath(Path.Combine(_dir, "other.json"));

            Assert.Equal(Path.GetFullPath(Path.Combine(_dir, "other.json")), resolved);
        }
        finally
        {
            Environment.SetEnvironmentVariable(GameSettingsStore.EnvSettingsPath, previous);
        }
    }

    [Fact]
    public void DefaultSettingsPath_LivesUnderApplicationData_NotTheRepoOrInstall()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Periapsis",
            "settings.json");

        Assert.Equal(expected, GameSettingsStore.DefaultSettingsPath);
    }

    #endregion

    #region Load

    [Fact]
    public void Load_MissingFile_ReturnsDefaultsWithoutWriting()
    {
        var loaded = GameSettingsStore.Load(_path);

        Assert.NotNull(loaded);
        Assert.Null(loaded.Graphics);
        Assert.Equal(GameSettingsFile.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.False(File.Exists(_path), "Load must never create the file.");
    }

    [Fact]
    public void Load_CorruptOrEmptyFile_ReturnsDefaultsInsteadOfThrowing()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{ this is not json ]");

        var corrupt = GameSettingsStore.Load(_path);
        Assert.NotNull(corrupt);
        Assert.Null(corrupt.Graphics);

        File.WriteAllText(_path, string.Empty);

        var empty = GameSettingsStore.Load(_path);
        Assert.NotNull(empty);
        Assert.Null(empty.Graphics);
    }

    [Fact]
    public void Load_FileWrittenByAnOlderSchemaWithNoGraphics_StillReads()
    {
        Directory.CreateDirectory(_dir);
        // A hand-written file standing in for one left by an earlier version: schema key present,
        // graphics category absent. NullValueHandling.Ignore means the category must come back null
        // rather than as a defaulted object that looks like a deliberate player choice.
        File.WriteAllText(_path, "{ \"SchemaVersion\": 1 }");

        var loaded = GameSettingsStore.Load(_path);

        Assert.Null(loaded.Graphics);
    }

    #endregion

    #region Round trip

    [Fact]
    public void SaveThenLoad_PreservesEveryGraphicsField()
    {
        var graphics = new GraphicsSettings
        {
            ResolutionWidth = 2560,
            ResolutionHeight = 1440,
            FullscreenMode = 0,
            QualityLevel = 2,
            VSyncCount = 0,
        };

        GameSettingsStore.Save(GameSettingsFile.Default.WithGraphics(graphics), _path);
        var loaded = GameSettingsStore.Load(_path);

        Assert.NotNull(loaded.Graphics);
        Assert.Equal(2560, loaded.Graphics!.ResolutionWidth);
        Assert.Equal(1440, loaded.Graphics.ResolutionHeight);
        Assert.Equal(0, loaded.Graphics.FullscreenMode);
        Assert.Equal(2, loaded.Graphics.QualityLevel);
        Assert.Equal(0, loaded.Graphics.VSyncCount);
    }

    [Fact]
    public void SaveThenLoad_PreservesShadowSettings()
    {
        var graphics = new GraphicsSettings { ShadowQuality = GraphicsSettings.ShadowQualityHigh, ShadowDistanceMetres = 1500.0 };

        GameSettingsStore.Save(GameSettingsFile.Default.WithGraphics(graphics), _path);
        var loaded = GameSettingsStore.Load(_path);

        Assert.Equal(GraphicsSettings.ShadowQualityHigh, loaded.Graphics!.ShadowQuality);
        Assert.True(Math.Abs(loaded.Graphics.ShadowDistanceMetres - 1500.0) < 1e-9);
    }

    [Fact]
    public void ShadowSettings_Defaults_AndClamp()
    {
        var defaults = GraphicsSettings.CreateDefault();
        Assert.Equal(GraphicsSettings.ShadowQualityLow, defaults.ShadowQuality);
        Assert.True(defaults.Shadows);
        Assert.True(Math.Abs(defaults.ShadowDistanceMetres - 3000.0) < 1e-9);

        Assert.True(Math.Abs(new GraphicsSettings { ShadowDistanceMetres = 1.0 }.ShadowDistanceMetres - 500.0) < 1e-9);
        Assert.True(Math.Abs(new GraphicsSettings { ShadowDistanceMetres = 99999.0 }.ShadowDistanceMetres - 50000.0) < 1e-9);
        Assert.True(Math.Abs(new GraphicsSettings { ShadowDistanceMetres = double.NaN }.ShadowDistanceMetres - 3000.0) < 1e-9);

        // WithResolution keeps the shadow settings.
        var copy = new GraphicsSettings { ShadowQuality = GraphicsSettings.ShadowQualityOff, ShadowDistanceMetres = 1500.0 }.WithResolution(800, 600);
        Assert.False(copy.Shadows);
        Assert.Equal(GraphicsSettings.ShadowQualityOff, copy.ShadowQuality);
        Assert.True(Math.Abs(copy.ShadowDistanceMetres - 1500.0) < 1e-9);
    }

    [Fact]
    public void Load_FileWithoutShadowKeys_GetsShadowDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{ \"SchemaVersion\": 1, \"Graphics\": { \"ResolutionWidth\": 1280, \"ResolutionHeight\": 720 } }");

        var loaded = GameSettingsStore.Load(_path);

        Assert.Equal(GraphicsSettings.ShadowQualityLow, loaded.Graphics!.ShadowQuality);
        Assert.True(Math.Abs(loaded.Graphics.ShadowDistanceMetres - 3000.0) < 1e-9);
    }

    [Theory]
    [InlineData("\"Shadows\": false", GraphicsSettings.ShadowQualityOff)]
    [InlineData("\"Shadows\": true", GraphicsSettings.ShadowQualityLow)]
    [InlineData("\"Shadows\": false, \"ShadowQuality\": 3", GraphicsSettings.ShadowQualityHigh)]
    [InlineData("\"ShadowQuality\": 2", GraphicsSettings.ShadowQualityMedium)]
    public void Load_ShadowKeys_MigrateLegacyShadowsFlag(string keys, int expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{ \"SchemaVersion\": 1, \"Graphics\": { " + keys + " } }");

        Assert.Equal(expected, GameSettingsStore.Load(_path).Graphics!.ShadowQuality);
    }

    [Fact]
    public void SaveThenLoad_PreservesEveryShadowQualityLevel_AndNeverWritesLegacyKey()
    {
        for (int level = GraphicsSettings.ShadowQualityOff; level <= GraphicsSettings.ShadowQualityHigh; level++)
        {
            GameSettingsStore.Save(GameSettingsFile.Default.WithGraphics(new GraphicsSettings { ShadowQuality = level }), _path);
            Assert.Equal(level, GameSettingsStore.Load(_path).Graphics!.ShadowQuality);
        }

        Assert.DoesNotContain("\"Shadows\"", File.ReadAllText(_path));
        Assert.Equal(GraphicsSettings.ShadowQualityHigh, new GraphicsSettings { ShadowQuality = 99 }.ShadowQuality);
        Assert.Equal(GraphicsSettings.ShadowQualityOff, new GraphicsSettings { ShadowQuality = -4 }.ShadowQuality);
    }

    [Fact]
    public void SaveThenLoad_PreservesBoundaryValuesThatMustNotBeConfusedWithDefaults()
    {
        // Zero and negative-adjacent values matter: a store that coerced "0" to a default would
        // silently turn "vsync off" or "windowed" back on.
        var graphics = new GraphicsSettings
        {
            ResolutionWidth = 1280,
            ResolutionHeight = 720,
            FullscreenMode = 0,
            QualityLevel = 0,
            VSyncCount = 0,
        };

        GameSettingsStore.Save(GameSettingsFile.Default.WithGraphics(graphics), _path);
        var loaded = GameSettingsStore.Load(_path);

        Assert.Equal(0, loaded.Graphics!.FullscreenMode);
        Assert.Equal(0, loaded.Graphics.QualityLevel);
        Assert.Equal(0, loaded.Graphics.VSyncCount);
    }

    [Fact]
    public void Save_CreatesMissingParentDirectories()
    {
        Assert.False(Directory.Exists(_dir));

        GameSettingsStore.Save(GameSettingsFile.Default, _path);

        Assert.True(File.Exists(_path));
    }

    [Fact]
    public void Save_OverwritesAnExistingFileRatherThanAppending()
    {
        GameSettingsStore.Save(
            GameSettingsFile.Default.WithGraphics(new GraphicsSettings { ResolutionWidth = 800, ResolutionHeight = 600 }),
            _path);
        GameSettingsStore.Save(
            GameSettingsFile.Default.WithGraphics(new GraphicsSettings { ResolutionWidth = 1024, ResolutionHeight = 768 }),
            _path);

        var loaded = GameSettingsStore.Load(_path);

        Assert.Equal(1024, loaded.Graphics!.ResolutionWidth);
        Assert.Equal(768, loaded.Graphics.ResolutionHeight);
    }

    [Fact]
    public void Save_LeavesNoTempFileBehind()
    {
        GameSettingsStore.Save(GameSettingsFile.Default.WithGraphics(GraphicsSettings.CreateDefault()), _path);

        Assert.False(File.Exists(_path + ".tmp"), "The atomic write must consume its temp file.");
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Save_NullSettings_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => GameSettingsStore.Save(null!, _path));
    }

    #endregion

    #region Clear

    [Fact]
    public void Clear_RemovesTheFileAndReportsTrue()
    {
        GameSettingsStore.Save(GameSettingsFile.Default.WithGraphics(GraphicsSettings.CreateDefault()), _path);

        Assert.True(GameSettingsStore.Clear(_path));
        Assert.False(File.Exists(_path));
        Assert.Null(GameSettingsStore.Load(_path).Graphics);
    }

    [Fact]
    public void Clear_WhenNothingWasEverSaved_ReportsFalse()
    {
        Assert.False(GameSettingsStore.Clear(_path));
    }

    #endregion

    #region Cross-category persistence

    [Fact]
    public void WithGraphics_and_WithControls_EachCarryTheOtherCategoryAcross()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.pitch_up", "I");

        var withControlsFirst = GameSettingsFile.Default.WithControls(controls).WithGraphics(GraphicsSettings.CreateDefault());
        Assert.NotNull(withControlsFirst.Graphics);
        Assert.NotNull(withControlsFirst.Controls);
        Assert.Equal("I", Only(withControlsFirst.Controls!, "flight.pitch_up"));

        var graphics = GraphicsSettings.CreateDefault().WithResolution(1920, 1080);
        var withGraphicsFirst = GameSettingsFile.Default.WithGraphics(graphics).WithControls(ControlsSettings.Empty);
        Assert.Equal(1920, withGraphicsFirst.Graphics!.ResolutionWidth);
        Assert.NotNull(withGraphicsFirst.Controls);
    }

    [Fact]
    public void SavingGraphicsAfterControls_DoesNotEraseTheBindings()
    {
        // The seam this guards: Save writes the WHOLE file, so a caller that wraps its own category in
        // a fresh GameSettingsFile erases every other category. A player changing resolution would
        // lose all their keybindings. Saving via Load().WithGraphics(...) is the correct path and must
        // keep both.
        GameSettingsStore.Save(
            GameSettingsFile.Default.WithControls(ControlsSettings.Empty.WithBinding("flight.pitch_up", "I")),
            _path);

        GameSettingsStore.Save(
            GameSettingsStore.Load(_path).WithGraphics(GraphicsSettings.CreateDefault().WithResolution(2560, 1440)),
            _path);

        var loaded = GameSettingsStore.Load(_path);

        Assert.Equal(2560, loaded.Graphics!.ResolutionWidth);
        Assert.NotNull(loaded.Controls);
        Assert.Equal("I", Only(loaded.Controls!, "flight.pitch_up"));
    }

    [Fact]
    public void SavingControlsAfterGraphics_DoesNotEraseTheGraphicsSettings()
    {
        GameSettingsStore.Save(
            GameSettingsFile.Default.WithGraphics(GraphicsSettings.CreateDefault().WithResolution(2560, 1440)),
            _path);

        GameSettingsStore.Save(
            GameSettingsStore.Load(_path).WithControls(ControlsSettings.Empty.WithBinding("camera.toggle_map", "N")),
            _path);

        var loaded = GameSettingsStore.Load(_path);

        Assert.Equal(2560, loaded.Graphics!.ResolutionWidth);
        Assert.Equal("N", Only(loaded.Controls!, "camera.toggle_map"));
    }

    [Fact]
    public void SaveThenLoad_PreservesEveryBinding()
    {
        var controls = ControlsSettings.Empty
            .WithBinding("flight.pitch_up", "I")
            .WithBinding("flight.stage", "Space")
            .WithBinding("ui.toggle_pause", "Escape");

        GameSettingsStore.Save(GameSettingsFile.Default.WithControls(controls), _path);
        var loaded = GameSettingsStore.Load(_path);

        Assert.NotNull(loaded.Controls);
        Assert.Equal(3, loaded.Controls!.Count);
        Assert.Equal("I", Only(loaded.Controls, "flight.pitch_up"));
        Assert.Equal("Space", Only(loaded.Controls, "flight.stage"));
        Assert.Equal("Escape", Only(loaded.Controls, "ui.toggle_pause"));
    }

    [Fact]
    public void Load_FileWithNoControlsKey_ReportsNullControls()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{ \"SchemaVersion\": 1, \"Graphics\": { \"ResolutionWidth\": 1280, \"ResolutionHeight\": 720 } }");

        var loaded = GameSettingsStore.Load(_path);

        Assert.Null(loaded.Controls);
        Assert.Equal(1280, loaded.Graphics!.ResolutionWidth);
    }

    [Fact]
    public void EmptyControls_RoundTripsAsPresentButEmpty()
    {
        GameSettingsStore.Save(GameSettingsFile.Default.WithControls(ControlsSettings.Empty), _path);

        var loaded = GameSettingsStore.Load(_path);

        Assert.NotNull(loaded.Controls);
        Assert.True(loaded.Controls!.IsEmpty);
    }

    private static string Only(ControlsSettings controls, string actionId)
    {
        Assert.True(controls.TryGetKeyName(actionId, out var key), $"expected a saved override for {actionId}");
        return key;
    }

    #endregion

    #region Model defaults

    [Fact]
    public void GraphicsSettings_Defaults_MatchTheShippedProjectSettings_AndChooseNoResolution()
    {
        // Asserted against the figures the plan records as the compile-time shipped state:
        // borderless ("Full Screen Window"), Ultra quality, vsync on. Not against the constants
        // themselves, which would make the test a restatement of the code.
        var graphics = GraphicsSettings.CreateDefault();

        Assert.Equal(2, graphics.FullscreenMode);
        Assert.Equal(5, graphics.QualityLevel);
        Assert.Equal(1, graphics.VSyncCount);
        Assert.False(graphics.HasResolution);
        Assert.Equal(0, graphics.ResolutionWidth);
        Assert.Equal(0, graphics.ResolutionHeight);
    }

    [Fact]
    public void WithResolution_FillsInResolutionAndKeepsEverythingElse()
    {
        var graphics = new GraphicsSettings
        {
            FullscreenMode = 1,
            QualityLevel = 3,
            VSyncCount = 2,
        };

        var resolved = graphics.WithResolution(1920, 1080);

        Assert.True(resolved.HasResolution);
        Assert.Equal(1920, resolved.ResolutionWidth);
        Assert.Equal(1080, resolved.ResolutionHeight);
        Assert.Equal(1, resolved.FullscreenMode);
        Assert.Equal(3, resolved.QualityLevel);
        Assert.Equal(2, resolved.VSyncCount);

        // The original is untouched — these are init-only value objects, and a caller holding one
        // as "the settings before my change" (the resolution revert prompt does exactly that) must
        // not have it mutated underneath.
        Assert.False(graphics.HasResolution);
    }

    [Fact]
    public void GraphicsSettings_FullscreenModeCodes_BelongToThisFormatNotToUnitysEnum()
    {
        // These three integers ARE the persisted wire format. They must never be renumbered to match
        // UnityEngine.FullScreenMode, whose own values are ExclusiveFullScreen=0, FullScreenWindow=1,
        // MaximizedWindow=2, Windowed=3 — a cast would map "windowed" onto exclusive fullscreen.
        // GraphicsSettingsApplier maps between the two by name so neither side depends on the other's
        // numbering. This test is the guard on the data half of that agreement.
        Assert.Equal(0, GraphicsSettings.FullscreenModeWindowed);
        Assert.Equal(1, GraphicsSettings.FullscreenModeFullscreen);
        Assert.Equal(2, GraphicsSettings.FullscreenModeBorderless);
        Assert.Equal(GraphicsSettings.FullscreenModeBorderless, GraphicsSettings.DefaultFullscreenMode);
    }

    [Fact]
    public void WithGraphics_PreservesSchemaVersion()
    {
        var file = new GameSettingsFile { SchemaVersion = 7 }.WithGraphics(GraphicsSettings.CreateDefault());

        Assert.Equal(7, file.SchemaVersion);
        Assert.NotNull(file.Graphics);
    }

    [Fact]
    public void WithGraphics_ReplacesAnExistingCategoryRatherThanKeepingBoth()
    {
        var first = GraphicsSettings.CreateDefault().WithResolution(800, 600);
        var second = GraphicsSettings.CreateDefault().WithResolution(1920, 1080);

        var file = GameSettingsFile.Default.WithGraphics(first).WithGraphics(second);

        Assert.Equal(1920, file.Graphics!.ResolutionWidth);
    }

    #endregion

    #region Ui settings (plan 077)

    [Fact]
    public void Ui_round_trip_via_store()
    {
        var path = Path.Combine(TestTemp.Root, $"gs-ui-{Guid.NewGuid():N}.json");
        try
        {
            var settings = GameSettingsFile.Default.WithUi(new UiSettings
            {
                OpenFlightToolId = "resources",
            });
            GameSettingsStore.Save(settings, path);

            var loaded = GameSettingsStore.Load(path);
            Assert.NotNull(loaded.Ui);
            Assert.Equal("resources", loaded.Ui!.OpenFlightToolId);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Old_file_without_ui_loads_with_null_ui()
    {
        var path = Path.Combine(TestTemp.Root, $"gs-old-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"schemaVersion\":1,\"graphics\":{\"resolutionWidth\":1920}}");

            var loaded = GameSettingsStore.Load(path);
            Assert.Null(loaded.Ui);
            Assert.NotNull(loaded.Graphics);
            Assert.Equal(1920, loaded.Graphics!.ResolutionWidth);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    #endregion
}
