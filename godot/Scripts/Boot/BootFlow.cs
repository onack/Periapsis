// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Txt = Periapsis.Data.Localization.OwnText;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Data.Settings;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Career;
using Periapsis.Sim.Diagnostics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The main scene (plan 272): the boot flow. With no command line it routes by the shared <see cref="BootRouting"/> rule, no valid install to the
/// <see cref="PathPicker"/> (the folder is remembered in the shared content-root settings, the file the Unity head reads too), a valid one to the
/// <see cref="StartMenu"/>, and a menu choice to a <see cref="Boot"/> (flight) built from a <see cref="BootRequest"/>. Any launch argument
/// (<c>-install</c>, <c>-craft</c>, <c>-harness</c>, <c>-site</c>, <c>-shot</c>, <c>-run</c>) skips the menu and boots straight into flight as before, so the
/// harness scenarios keep working. <c>-harness boot</c> runs <see cref="BootCheck"/> over the flow itself. Plan 273: a new game enters the space-centre hub
/// (<see cref="BootRequest.SpaceCentre"/>), the flow opens the shared settings file (<see cref="SettingsService"/>) and applies its window options and UI scale,
/// <c>-harness hub</c>, <c>-harness editor</c> (plan 274) and <c>-harness settings</c> run <see cref="HubCheck"/> and <see cref="SettingsCheck"/> over the flow, and the hub's settings window can send the
/// player back to the install folder picker.
/// </summary>
/// <remarks>
/// <c>-saves &lt;dir&gt;</c> the saves root (default: the per-OS saves folder, or <c>PERIAPSIS_SAVES_ROOT</c>), <c>-game-settings &lt;file&gt;</c> the player-preferences
/// file (default: the per-user file, or <c>PERIAPSIS_GAME_SETTINGS</c>; a harness run with neither uses a file in its output folder) and <c>-cache &lt;dir&gt;</c> the derived cache
/// the settings window shows. Tests and harness runs always pass them so the player's own settings, games and cache are not touched; the flow checks refuse to run
/// without the first two.
/// </remarks>
public partial class BootFlow : Node
{
    private static readonly string[] DirectArguments = { "-install", "-craft", "-harness", "-site", "-shot", "-run" };

    private string[] _args = Array.Empty<string>();
    private string? _settingsPath;
    private string _savesRoot = "";
    private string _installRoot = "";
    private readonly CanvasLayer _layer = new() { Layer = 10 };
    private Control? _screen;
    private MenuScene? _menuScene;
    private Boot? _boot;
    private BootRequest? _pending;
    private bool _menuMode;
    private IBootFlowCheck? _check;
    private SettingsService _settings = null!;
    private GodotCachePath _cachePath = null!;
    private FpsCounter? _fps;
    private bool _frameCap;

    /// <summary>The frame-rate counter (plan 332), over every screen; hidden unless the player turned it on.</summary>
    public FpsCounter? Fps => _fps;

    private VersionLabel? _version;

    /// <summary>The version label (plan 641), over every screen.</summary>
    public VersionLabel? Version => _version;

    /// <summary>The screen shown now (the picker or the menu), or null in flight.</summary>
    public Control? Screen => _screen;

    /// <summary>The flight now running, or null while a screen is shown.</summary>
    public Boot? Flight => _boot;

    /// <summary>The saves root games are listed from and written to.</summary>
    public string SavesRoot => _savesRoot;

    /// <summary>The shared player-preferences file (plan 273).</summary>
    public SettingsService Settings => _settings;

    /// <summary>The install folder in use ("" before the picker was confirmed).</summary>
    public string InstallRoot => _installRoot;

    // Plan 700: the process is quitting; the statics' engine resources go before the servers do.
    // Plan 2279: the mods' quit (OnApplicationQuit, OnDisable, OnDestroy) is sent here, once, before the head's objects go: this root is the process,
    // so its exit is the quit. A session's Boot leaving the tree does not send it (it is replaced by the next session, and FAR's MainThread would
    // read the quit as its shutdown for the rest of the process).
    public override void _ExitTree()
    {
        if (Periapsis.Sim.World.ExternalModules.Provider is Periapsis.ModHost.Native.NativeModuleProvider native)
            native.QuitMods();
        ShutdownRelease.Run(this);
    }

    public override void _Ready()
    {
        // Plan 2079: a harness run's guard reads its arguments first; an exception that escapes the boot ends the run (logged, non-zero exit).
        HarnessRunGuard.Begin(OS.GetCmdlineUserArgs());
        if (HarnessRunGuard.Active)
            AddChild(new HarnessWatchdog());
        try
        {
            ReadyCore();
        }
        catch (Exception ex) when (HarnessRunGuard.Active)
        {
            HarnessRunGuard.Exception(ex, "boot");
        }
    }

    private void ReadyCore()
    {
        // Plan 641: the log is kept in memory from the first moment ("Report bug" reads its tail); its first line is the build's version and the machine.
        LogRing.Start();
        BootTimeline.Mark("start of the head's boot");
        WheelGuard.Install(GetTree());
        _args = OS.GetCmdlineUserArgs();
        // Plan 1541: -harness before the "--" separator is ignored by the engine; never show the menu for it: hide the window, say so, quit.
        if (BootRouting.HarnessBeforeSeparator(OS.GetCmdlineArgs(), _args))
        {
            BackgroundWindow.Apply(new[] { "-harness" });
            GD.PushError("-harness was given before the '--' separator, so the engine ignored it. Put Godot's own options first, then '--', then '-harness <scenario> ...'. Nothing was started.");
            GetTree().Quit(2);
            return;
        }
        // Plan 1793: a harness run keeps its log in its own folder; the engine's --log-file must name it (before the separator), or the log goes to the shared user log folder.
        // OS.GetCmdlineArgs() is empty of the engine's own options here (the process argv has them), so the engine's part is read from the process.
        var engineArgs = System.Environment.GetCommandLineArgs();
        if (BootRouting.HarnessWithoutLogFile(engineArgs, _args))
        {
            BackgroundWindow.Apply(new[] { "-harness" });
            GD.PushError("-harness needs Godot's --log-file before the '--' separator, e.g. --log-file <out>/godot.log, so its log stays in the run's folder. Nothing was started.");
            GetTree().Quit(2);
            return;
        }
        if (BootRouting.EngineLogFile(engineArgs) is { } harnessLog && ReadArg("-harness") is not null)
            GD.Print("[Periapsis.Godot] harness log file: " + harnessLog);
        // Plan 718: a copy of this build started by the updater only swaps the builds and quits: no window, no menu.
        if (Updates.UpdateApplyMode.TryRun(_args, out var applyExit))
        {
            GetTree().Quit(applyExit);
            return;
        }
        GD.Print($"[Periapsis.Godot] version {BuildInfo.DisplayWithChannel} | {OS.GetName()} {OS.GetVersion()} | {RenderingServer.GetVideoAdapterName()} | Godot {Engine.GetVersionInfo()["string"]}");
        // A scripted run opens no folder and no browser: the target is only logged.
        ExternalOpen.Stub = ReadArg("-harness") is not null;
        GameRelauncher.Stub = ReadArg("-harness") is not null; // plan 1449: a scripted run never restarts the game
        if (!ApplyModsArgument()) // plan 1449: the mod set of this run, before anything reads GameData; plan 1941: refused when the two lists disagree
        {
            GetTree().Quit(2);
            return;
        }
        // Plan 367: -perf-log <file> (or PERIAPSIS_PERF_LOG) writes every frame over 50 ms with what the main thread did in it.
        if ((ReadArg("-perf-log") ?? System.Environment.GetEnvironmentVariable("PERIAPSIS_PERF_LOG")) is { Length: > 0 } perfPath)
        {
            PerfLog.Start(perfPath);
            if (PerfLog.On)
                AddChild(new PerfLogNode());
        }
        // plan 391: per-scope means in the harness report; "alloc" measures the KiB allocated by each scope instead of the milliseconds
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_FRAME_PROF") is "1" or "alloc")
            PerfLog.StartProfiling(System.Environment.GetEnvironmentVariable("PERIAPSIS_FRAME_PROF") == "alloc");
        JitTrace.StartIfRequested(); // plan 456
        BackgroundWindow.Keep(this, BackgroundWindow.Apply(_args)); // plan 311: first thing, before any window work
        AddChild(_layer);
        Ui.UiFonts.Install(); // plan 1546: the bundled CJK fallback behind the default font
        Periapsis.Data.Localization.LocalizationDictionary.LanguageOverride = ReadArg("-language"); // plan 1461: a check's language; the install's own is the rule
        Periapsis.Data.Localization.LocalizationDictionary.SelectActiveLanguage(""); // the override or PERIAPSIS_LANGUAGE now, the picker included
        _settingsPath = ReadArg("-content-settings");
        _savesRoot = SavesLocation.ResolveForCurrentOs(ReadArg("-saves"));
        var harness = ReadArg("-harness");
        // Plan 273: the settings file, with the harness rule (a scripted run never reads or writes the player's own file), applied to the window now and on every change.
        _settings = SettingsService.Open(ReadArg("-game-settings"), harness is null ? null : ReadArg("-out") ?? OS.GetUserDataDir());
        BootTimeline.Mark("settings read");
        // Plan 718: the self-updater (a scripted run checks nothing unless it names a fake server).
        _updates = new Updates.UpdateService(_settings, Updates.UpdateEnvironment.Create(_args, _settings, harness is not null));
        _updates.OfferFound += OnUpdateOffer;
        AddChild(_updates);
        // Plan 345: a game that never chose a graphics quality starts on the preset the machine suits (Medium on an integrated GPU, High on a discrete one). A scripted run keeps the options it was given.
        // Plan 391: PERIAPSIS_QUALITY=0|1|2 sets the graphics preset (Low, Medium, High) for a run, harness included, so a CPU measurement can take the GPU out of it.
        if (int.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_QUALITY"), out var forcedQuality) && forcedQuality is >= 0 and <= 2)
            _settings.SetGraphics(_settings.Graphics.WithQuality(forcedQuality));
        else if (harness is null && _settings.Graphics.Quality < 0)
            _settings.SetGraphics(_settings.Graphics.WithQuality(DisplayApplier.DefaultQualityForThisMachine()));
        // Plan 473: PERIAPSIS_UPSCALER=0|1|2 and PERIAPSIS_RENDER_SCALE=0.5..1 set the upscaler and the render scale for a run (the upscaler comparison; after the preset, which sets a scale).
        if (int.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_UPSCALER"), out var forcedUpscaler))
            _settings.SetGraphics(_settings.Graphics.WithUpscaler(forcedUpscaler));
        if (double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_RENDER_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var forcedScale))
            _settings.SetGraphics(_settings.Graphics.WithRenderScale(forcedScale));
        // Plan 360: the frame cap is the player's; a scripted run keeps its own options (its timings) unless it asks for the cap with -frame-cap.
        _frameCap = harness is null || Array.Exists(_args, a => string.Equals(a, "-frame-cap", StringComparison.OrdinalIgnoreCase));
        _cachePath = new GodotCachePath(ReadArg("-cache"));
        _fps = new FpsCounter();
        AddChild(_fps);
        // Plan 641: the build's version in a corner of every screen, above the loading screen.
        _version = new VersionLabel();
        AddChild(_version);
        // Plan 1488: a player who never chose a UI scale starts at the one the display the window opens on suggests (a scripted run keeps 100 %). A stored choice is never touched.
        if (harness is null && !_settings.UiScaleChosen)
        {
            var screen = DisplayServer.WindowGetCurrentScreen();
            var osScale = (double)DisplayServer.ScreenGetScale(screen);
            var dpi = (double)DisplayServer.ScreenGetDpi(screen);
            _settings.AutoUiScale = Periapsis.Data.Settings.UiScaleDefaults.ForDisplay(osScale, dpi);
            GD.Print($"[Periapsis.Godot] display scale: OS factor {osScale:0.##}, {dpi:0} dpi -> default UI scale {_settings.AutoUiScale * 100.0:0} %");
        }
        ApplyDisplay();
        // Plan 482: FSR 2.2's pipelines are built at start-up (a tiny throwaway view), not on the first frame after the player picks it. PERIAPSIS_FSR2_WARMUP=off for comparison.
        if (_settings.Graphics.Upscaler != Periapsis.Data.Settings.GodotGraphicsSettings.UpscalerFsr2 && System.Environment.GetEnvironmentVariable("PERIAPSIS_FSR2_WARMUP") != "off")
            Callable.From(() => DisplayApplier.WarmFsr2(this)).CallDeferred();
        _settings.Changed += ApplyDisplay;
        DisplayApplier.SuspendedChanged += ApplyDisplay; // plan 473: the map view is drawn without the temporal upscaler
        // Plan 412 diagnostic: PERIAPSIS_WINDOW_SIZE=3440x1440 sizes the window beyond what --resolution is allowed (the ultrawide pictures on a smaller desktop).
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_WINDOW_SIZE")?.Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out var ww) && int.TryParse(wh[1], out var wHeight))
            Callable.From(() => { GetWindow().Borderless = true; GetWindow().Position = Vector2I.Zero; GetWindow().Size = new Vector2I(ww, wHeight); BackgroundWindow.Reapply(); }).CallDeferred();
        var bootHarness = IsFlowScenario(harness);
        // Plan 420: the loading screen is the player's; a scripted run loads in one go unless PERIAPSIS_LOADING=on.
        // (A flow scenario goes through the menu even with -install and -harness on the line; only the loading scenario shows the screen of the scenarios.)
        _loadingEnabled = LoadingScreen.EnabledFor(bootHarness ? !string.Equals(harness, LoadingCheck.Scenario, StringComparison.OrdinalIgnoreCase) : HasDirectArgument());
        // Plan 2174: a player's start (and the loading scenario) reads the mod libraries and opens the menu behind the boot screen, a step a frame; every other start does the same work here, in one go.
        var stagedBoot = _loadingEnabled && !LoadingMode.Legacy && (bootHarness || !HasDirectArgument());
        if (!stagedBoot)
        {
            ResolveLoadOrder();
            RecordLoadedMods(); // plan 1805: the set this start loaded is the one the next start loads
        }
        BootTimeline.Mark("display applied");
        // Plan 420: the methods of the sim, the data layer and this head are compiled on a background thread from the first moment (the start menu and the install picker are idle time for it); a load
        // used to start it, and the first frames of the scene then waited on the compiler.
        if (_loadingEnabled && !LoadingMode.Legacy)
            JitWarmup.Start();
        if (!bootHarness && HasDirectArgument())
        {
            // The command line decides, as before plan 272: straight into flight, no menu.
            // Plan 1647: -resume-game sandbox (the game F5 writes to when none is active) resumes that game's quicksave instead of launching a craft, so a
            // harness can check in a second launch what a first one saved.
            if (ReadArg("-resume-game") is { } resume && ReadArg("-install") is { } resumeInstall)
            {
                var resumeFolder = new Periapsis.Sim.Save.GameFolder(_savesRoot);
                var resumeSlug = string.Equals(resume, "sandbox", StringComparison.OrdinalIgnoreCase) ? resumeFolder.FindOrCreateSandbox() : resume;
                StartFlight(new BootRequest(resumeInstall, _savesRoot, resumeSlug, ReadArg("-resume-point") ?? Periapsis.Sim.Save.GameFolder.QuicksaveName, null));
                return;
            }
            StartFlight(null);
            return;
        }

        _menuMode = true;
        if (bootHarness && string.Equals(harness, ModsCheck.Scenario, StringComparison.OrdinalIgnoreCase))
        {
            // Plan 288: the moddability scenario needs no install, no game and no boot screen.
            var mods = ModsCheck.Create(_args);
            if (mods is null)
            {
                GetTree().Quit(2);
                return;
            }
            AddChild(mods);
            return;
        }
        if (bootHarness && string.Equals(harness, Updates.UpdateCheck.Scenario, StringComparison.OrdinalIgnoreCase))
        {
            // Plan 718: the updater scenario needs no install, no game and no boot screen.
            var update = Updates.UpdateCheck.Create(this, _args);
            if (update is null)
            {
                GetTree().Quit(2);
                return;
            }
            AddChild(update);
            return;
        }
        if (bootHarness)
        {
            var check = CreateCheck(harness!);
            if (check is null)
            {
                GetTree().Quit(2);
                return;
            }
            _check = (IBootFlowCheck)check;
            AddChild(check);
        }
        // Plan 2174: the first frame is drawn with the boot screen on it; the mod libraries, the install check and the menu follow as steps of it.
        GetTree().ProcessFrame += MarkFirstFrame;
        if (stagedBoot)
            BeginBoot();
        else
            Route();
    }

    private void MarkFirstFrame()
    {
        GetTree().ProcessFrame -= MarkFirstFrame;
        BootTimeline.Mark("first frame");
    }

    private int _bootLibrariesDone, _bootLibrariesTotal;
    private void BeginBoot()
    {
        var screen = LoadingScreen.Begin(this, "Periapsis", LoadingScreen.DimOpaque);
        screen.Drive(BootSteps(),
            () =>
            {
                screen.Finish();
                LoadTimeline.Complete();
                BootTimeline.Mark("boot screen done");
            },
            ex =>
            {
                // A failed step must not leave a screen nobody can leave: say so, and take the plain route to the menu or the picker.
                GD.PushError($"[Periapsis.Godot] the staged boot failed ({ex.GetType().Name}: {ex.Message}); continuing without it");
                screen.Finish();
                ResolveLoadOrder();
                RecordLoadedMods();
                Route();
            });
    }

    /// <summary>Plan 2174: what the start does behind the boot screen, one named step at a time.</summary>
    private IEnumerable<LoadStep> BootSteps()
    {
        yield return new LoadStep(0.05, Txt.Get("#PERI_boot_reading_settings"));
        // The mod libraries: every installed mod's DLL headers, on all cores, with the count on the screen.
        Periapsis.ModHost.Native.ModDependencies.Progress = (done, total) =>
        {
            System.Threading.Volatile.Write(ref _bootLibrariesTotal, total);
            System.Threading.Volatile.Write(ref _bootLibrariesDone, done);
        };
        var libraries = System.Threading.Tasks.Task.Run(ResolveLoadOrder);
        var lastTenth = -1;
        while (!libraries.IsCompleted)
        {
            var done = System.Threading.Volatile.Read(ref _bootLibrariesDone);
            var total = System.Threading.Volatile.Read(ref _bootLibrariesTotal);
            var tenth = total > 0 ? done * 10 / total : 0;
            if (total > 0 && tenth != lastTenth)
            {
                lastTenth = tenth;
                yield return new LoadStep(0.10 + 0.70 * done / total, Txt.Get("#PERI_boot_mod_libraries_x", done.ToString(System.Globalization.CultureInfo.InvariantCulture), total.ToString(System.Globalization.CultureInfo.InvariantCulture)), 0.80);
            }
            else
                yield return LoadStep.Wait;
        }
        Periapsis.ModHost.Native.ModDependencies.Progress = null;
        libraries.GetAwaiter().GetResult(); // a failure of the read is the boot's failure
        BootTimeline.Mark("mod libraries read");
        yield return new LoadStep(0.85, Txt.Get("#PERI_boot_opening_menu"));
        // Diagnostic: PERIAPSIS_BOOT_SHOT=<file.png> saves the picture on screen now (the screen has drawn the step "Opening the start menu"), for the owner to see the boot screen mid-way.
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_BOOT_SHOT") is { Length: > 0 } shotPath)
            GetViewport().GetTexture().GetImage().SavePng(shotPath);
        RecordLoadedMods(); // plan 1805: the set this start loaded is the one the next start loads
        Route();
        BootTimeline.Mark("menu built");
        yield return new LoadStep(1.0, null);
    }

    /// <summary>
    /// The routing decision at start-up and after the install folder changes: no valid install shows the picker, a valid one the menu.
    /// </summary>
    public void Route()
    {
        var settings = ContentRootSettingsStore.Load(_settingsPath);
        var destination = BootRouting.Decide(settings.InstallPath, BootEntry.None);
        if (destination == BootDestination.PathPicker)
        {
            ShowPicker(settings.InstallPath);
            return;
        }
        _installRoot = InstallValidator.Validate(settings.InstallPath).InstallRoot ?? settings.InstallPath!;
        _modInfo = null; // plan 1449: the install may have changed
        Periapsis.Data.Localization.LocalizationDictionary.SelectActiveLanguage(_installRoot); // plan 1461: the menu is drawn in the install's language
        // Plan 350: the New Game page shows flag images, so the library knows the install before the first flight.
        FlagLibrary.Configure(System.IO.Path.Combine(_installRoot, "GameData"), SavesLocation.UserFlagsFolder(_savesRoot), message => GD.Print(message));
        ShowMenu(null);
    }

    /// <summary>Enters flight from a request: the menu's choice or a quickload.</summary>
    public void StartFlight(BootRequest? request)
    {
        PerfLog.Scene = "boot-flight";
        PerfLog.Event("start flight " + (request?.SpaceCentre == true ? "(new game, hub)" : "(request)"));
        // Plan 420: a request from the menu or a quickload shows the loading screen over the menu's planet scene (kept alive for it) until the scene is ready; a scripted run, a direct launch or
        // PERIAPSIS_LOADING=off loads as before, in one go.
        var staged = _loadingEnabled && request is not null;
        ClearScreen(keepBackdrop: staged);
        // The planet scene goes above every screen the flight builds (they are all below layer 90), under the loading screen's own layer, so none of them shows through while it is up.
        if (staged && _backdropLayer is not null)
            _backdropLayer.Layer = LoadingScreen.LayerIndex - 1;
        if (_boot is not null)
        {
            RemoveChild(_boot);
            _boot.QueueFree();
        }
        FinishLoading(keepBackdrop: staged);
        // Plan 617: the menu's ambience bed fades out as a game starts to load.
        _menuMusic?.PlayAmbience(null);
        if (request is not null)
        {
            var title = LoadTitle(request);
            if (staged)
                _loading = LoadingScreen.Begin(this, title, _backdropLayer is null ? LoadingScreen.DimOpaque : LoadingScreen.DimOverBackdrop);
            else
                LoadTimeline.Start(title);
        }
        _modMenuHost?.Deactivate(); // plan 1626: the game's own scenes take over the mod layer
        _boot = new Boot
        {
            Request = request,
            Settings = _settings,
            CachePath = _cachePath,
            Loading = _loading,
            LoadingEnabled = _loadingEnabled,
            Ready = FinishLoading,
            ChangeInstall = _menuMode ? () => Callable.From(ChangeInstallFromFlight).CallDeferred() : null,
            EnterRequested = next =>
            {
                _pending = next;
                Callable.From(EnterPending).CallDeferred();
            },
            ReturnToMenu = _menuMode ? reason => Callable.From(() => BackToMenu(reason)).CallDeferred() : null,
            LoadFailed = _menuMode ? reason => Callable.From(() => RecoverFromFailedLoad(request, reason)).CallDeferred() : null,
            MainMenuRequested = _menuMode ? () => Callable.From(() => BackToMenu(null)).CallDeferred() : null,
        };
        AddChild(_boot);
    }

    /// <summary>
    /// Plan 1657: a load threw after the scene before it was gone. A game's load goes on to the game's persistent save, which enters the space centre (plan 1511) with the
    /// error posted there; a failure of that, or of a load with no game, goes to the start menu with the reason. Never a half-built scene.
    /// </summary>
    private void RecoverFromFailedLoad(BootRequest? failed, string reason)
    {
        LoadFailures++;
        if (failed is { GameSlug: { } slug, Fallback: false }
            && new GameFolder(failed.SavesRoot) is var folder && folder.TryGetGame(slug) is not null
            && File.Exists(Path.Combine(folder.GameDirectoryPath(slug), GameFolder.PersistentName + ".sfs")))
        {
            StartFlight(new BootRequest(failed.InstallRoot, failed.SavesRoot, slug, GameFolder.PersistentName, null, null, null, RewindCareer: true, Fallback: true, LoadError: reason));
            return;
        }
        BackToMenu(reason);
    }

    /// <summary>Plan 1657: how many loads failed and were recovered from in this run (the harness reads it).</summary>
    public int LoadFailures { get; private set; }

    private void EnterPending()
    {
        if (_pending is { } next)
        {
            _pending = null;
            StartFlight(next);
        }
    }

    private void ChangeInstallFromFlight()
    {
        if (_boot is not null)
        {
            RemoveChild(_boot);
            _boot.QueueFree();
            _boot = null;
        }
        FinishLoading();
        ShowPicker(_installRoot);
    }

    public override void _Process(double delta)
    {
        try
        {
            ProcessFrame(delta);
        }
        catch (Exception ex) when (HarnessRunGuard.Active)
        {
            HarnessRunGuard.Exception(ex, "boot frame"); // plan 2079: counted; the run fails when it repeats (HarnessRunGuard.RepeatLimit)
        }
    }

    private void ProcessFrame(double delta)
    {
        if (!_frameCap)
            return;
        // Static screens: the picker, the menu, a boot that has not built a flight yet, and a paused flight (the simulation is not stepping).
        var staticScreen = _boot is null || _boot.Paused;
        FrameCap.Apply(_settings.Graphics, staticScreen);
        FrameCap.Throttle();
    }

    private void ApplyDisplay()
    {
        DisplayApplier.Apply(GetWindow(), _settings.Graphics, _settings.UiScale);
        _fps?.Apply(_settings.Graphics);
        _version?.Refresh();
    }

    /// <summary>True for the scenarios that drive the boot flow itself (<c>boot</c>, <c>hub</c>, <c>settings</c>): the flight they start runs as a player's would.</summary>
    public static bool IsFlowScenario(string? harness) =>
        string.Equals(harness, BootCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, HubCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.StagingScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.GizmoScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.PlaneScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.NodesScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.CatalogueScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.LightScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.SymmetryScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.LinksScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.FlagsScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.FixesScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.ActionGroupsScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.VariantsScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.RoboticsScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.InventoryScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.StackScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.FairingScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.SeeThroughScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.AttachScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.AmbientScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.CameraScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.ToolsScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.TechScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.PerfScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.PartModsScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.MissingPartsScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.SubassemblyScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.LooseScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.ToolbarScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.RailPlacementScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, EditorCheck.UnsavedScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, SettingsCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, SettingsMenuCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, ModsCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, Updates.UpdateCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, PauseCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, VersionCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, RevertDropCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, ModesCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, LoadListCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, QuickloadCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, KasPickupCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, LoadedIdleCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, KisEquipCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, KisAttachCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, KisDropCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, ModListCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, ModWindowCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, ToolbarHoverCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, FundsCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, MissionControlCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, ConfigContractsCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, FacilitiesCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, LoadingCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, MenuSpinnerCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, StrategiesCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, CareerUiCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, WindowsCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, InboxCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, AlarmClockCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, DeployDebugCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, Tracking.TrackingCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, Tracking.TourCheck.Scenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, CameraInputCheck.CameraScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, CameraInputCheck.InputScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, CameraInputCheck.SwitchesScenario, StringComparison.OrdinalIgnoreCase)
        || string.Equals(harness, CameraInputCheck.DialogScenario, StringComparison.OrdinalIgnoreCase);

    private Node? CreateCheck(string harness)
    {
        if (string.Equals(harness, Tracking.TourCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return Tracking.TourCheck.Create(this, _args);
        return CreateCheckCore(harness);
    }

    private Node? CreateCheckCore(string harness)
    {
        if (string.Equals(harness, HubCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return HubCheck.Create(this, _args);
        if (string.Equals(harness, EditorCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args);
        if (string.Equals(harness, EditorCheck.StagingScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, staging: true);
        if (string.Equals(harness, EditorCheck.GizmoScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, gizmo: true);
        if (string.Equals(harness, EditorCheck.PlaneScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, plane: true);
        if (string.Equals(harness, EditorCheck.CatalogueScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, catalogue: true);
        if (string.Equals(harness, EditorCheck.LightScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, light: true);
        if (string.Equals(harness, EditorCheck.NodesScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, nodes: true);
        if (string.Equals(harness, EditorCheck.SymmetryScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, symmetry: true);
        if (string.Equals(harness, EditorCheck.LinksScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, links: true);
        if (string.Equals(harness, EditorCheck.FlagsScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, flags: true);
        if (string.Equals(harness, EditorCheck.FixesScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, fixes: true);
        if (string.Equals(harness, EditorCheck.ActionGroupsScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, actionGroups: true);
        if (string.Equals(harness, EditorCheck.VariantsScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, variants: true);
        if (string.Equals(harness, EditorCheck.RoboticsScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, robotics: true);
        if (string.Equals(harness, EditorCheck.InventoryScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, inventory: true);
        if (string.Equals(harness, EditorCheck.StackScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, stack: true);
        if (string.Equals(harness, EditorCheck.FairingScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, fairing: true);
        if (string.Equals(harness, EditorCheck.SeeThroughScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, seeThrough: true);
        if (string.Equals(harness, EditorCheck.AttachScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, attach: true);
        if (string.Equals(harness, EditorCheck.AmbientScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, ambient: true);
        if (string.Equals(harness, EditorCheck.CameraScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, camera: true);
        if (string.Equals(harness, EditorCheck.ToolsScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, tools: true);
        if (string.Equals(harness, EditorCheck.TechScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, tech: true);
        if (string.Equals(harness, EditorCheck.PerfScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, perf: true);
        if (string.Equals(harness, EditorCheck.PartModsScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, partMods: true);
        if (string.Equals(harness, EditorCheck.MissingPartsScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, missingParts: true);
        if (string.Equals(harness, EditorCheck.ToolbarScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, toolbar: true);
        if (string.Equals(harness, EditorCheck.RailPlacementScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, railPlacement: true);
        if (string.Equals(harness, EditorCheck.UnsavedScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, unsaved: true);
        if (string.Equals(harness, EditorCheck.SubassemblyScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, subassembly: true);
        if (string.Equals(harness, EditorCheck.LooseScenario, StringComparison.OrdinalIgnoreCase))
            return EditorCheck.Create(this, _args, looseParts: true);
        if (string.Equals(harness, SettingsCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return SettingsCheck.Create(this, _args);
        if (string.Equals(harness, SettingsMenuCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return SettingsMenuCheck.Create(this, _args);
        if (string.Equals(harness, PauseCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return PauseCheck.Create(this, _args);
        if (string.Equals(harness, VersionCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return VersionCheck.Create(this, _args);
        if (string.Equals(harness, RevertDropCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return RevertDropCheck.Create(this, _args);
        if (string.Equals(harness, LoadingCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return LoadingCheck.Create(this, _args);
        if (string.Equals(harness, MenuSpinnerCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return MenuSpinnerCheck.Create(this, _args);
        if (string.Equals(harness, MissionControlCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return MissionControlCheck.Create(this, _args);
        if (string.Equals(harness, ConfigContractsCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return ConfigContractsCheck.Create(this, _args);
        if (string.Equals(harness, FundsCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return FundsCheck.Create(this, _args);
        if (string.Equals(harness, FacilitiesCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return FacilitiesCheck.Create(this, _args);
        if (string.Equals(harness, StrategiesCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return StrategiesCheck.Create(this, _args);
        if (string.Equals(harness, CareerUiCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return CareerUiCheck.Create(this, _args);
        if (string.Equals(harness, LoadListCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return LoadListCheck.Create(this, _args);
        if (string.Equals(harness, QuickloadCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return QuickloadCheck.Create(this, _args);
        if (string.Equals(harness, KasPickupCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return KasPickupCheck.Create(this, _args);
        if (string.Equals(harness, LoadedIdleCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return LoadedIdleCheck.Create(this, _args);
        if (string.Equals(harness, KisEquipCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return KisEquipCheck.Create(this, _args);
        if (string.Equals(harness, KisDropCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return KisDropCheck.Create(this, _args);
        if (string.Equals(harness, KisAttachCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return KisAttachCheck.Create(this, _args);
        if (string.Equals(harness, ModListCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return ModListCheck.Create(this, _args);
        if (string.Equals(harness, ModWindowCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return ModWindowCheck.Create(this, _args);
        if (string.Equals(harness, ToolbarHoverCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return ToolbarHoverCheck.Create(this, _args);
        if (string.Equals(harness, ModesCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return ModesCheck.Create(this, _args);
        if (string.Equals(harness, WindowsCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return WindowsCheck.Create(this, _args);
        if (string.Equals(harness, InboxCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return InboxCheck.Create(this, _args);
        if (string.Equals(harness, AlarmClockCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return AlarmClockCheck.Create(this, _args);
        if (string.Equals(harness, DeployDebugCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return DeployDebugCheck.Create(this, _args);
        if (string.Equals(harness, Tracking.TrackingCheck.Scenario, StringComparison.OrdinalIgnoreCase))
            return Tracking.TrackingCheck.Create(this, _args);
        if (string.Equals(harness, CameraInputCheck.CameraScenario, StringComparison.OrdinalIgnoreCase)
            || string.Equals(harness, CameraInputCheck.InputScenario, StringComparison.OrdinalIgnoreCase)
            || string.Equals(harness, CameraInputCheck.SwitchesScenario, StringComparison.OrdinalIgnoreCase)
            || string.Equals(harness, CameraInputCheck.DialogScenario, StringComparison.OrdinalIgnoreCase))
            return CameraInputCheck.Create(this, _args, harness);
        return BootCheck.Create(this, _args);
    }

    /// <summary>The main menu, as the flight menu's Main Menu button leaves for it (the harness uses it).</summary>
    public void GoToMenu() => BackToMenu(null);

    private void BackToMenu(string? reason)
    {
        if (_boot is not null)
        {
            RemoveChild(_boot);
            _boot.QueueFree();
            _boot = null;
        }
        FinishLoading();
        ShowMenu(reason);
        EnterModMainMenu();
    }

    private void ShowPicker(string? current)
    {
        // Plan 2079: the install-folder picker waits for a click. A harness run with no flow check to drive it (BootCheck picks the folder itself) ends here.
        if (HarnessRunGuard.Active && _check?.PicksInstall != true)
        {
            HarnessRunGuard.Fail("the install-folder picker is waiting for a player: the run has no install folder. Pass -install <folder>, or give the -content-settings file an InstallPath that is a valid install.");
            return;
        }
        ClearScreen();
        GD.Print("[Periapsis.Godot] screen: install-folder picker"); // plan 650: the distributable build's start check reads it
        var picker = new PathPicker();
        picker.Confirmed += root =>
        {
            ContentRootSettingsStore.Save(ContentRootSettings.WithInstall(root), _settingsPath);
            GD.Print($"[Periapsis.Godot] install remembered: {root}");
            Route();
        };
        picker.ExitRequested += () => GetTree().Quit();
        _layer.AddChild(picker);
        _screen = picker;
        if (!string.IsNullOrWhiteSpace(current))
            Callable.From(() => picker.SetPath(current)).CallDeferred();
        _check?.OnScreen(picker);
    }

    private CareerTexts? _careerTexts;
    private string? _careerTextsRoot;

    /// <summary>Plan 402: the install's words for the mode cards and difficulty page, read once per install folder.</summary>
    private CareerTexts CareerTextsForInstall()
    {
        lock (_menuDataLock)
        {
            if (_careerTexts is null || !string.Equals(_careerTextsRoot, _installRoot, StringComparison.Ordinal))
            {
                string? error = null;
                _careerTexts = _installRoot is null ? new CareerTexts(null) : CareerTexts.Load(_installRoot, out error);
                _careerTextsRoot = _installRoot;
                if (error is not null)
                    GD.PushWarning("[Periapsis.Godot] the install's dictionary could not be read for the mode picker: " + error);
            }
            return _careerTexts;
        }
    }

    private readonly object _menuDataLock = new();
    private readonly object _modInfoLock = new();

    /// <summary>
    /// Plan 2174: reads the career words (they wait for the config database) and the mod scan on a worker and hands them to the menu on the main thread; the menu is on screen meanwhile.
    /// </summary>
    /// <summary>
    /// Plan 2299: the install's parts, read in the background and given to <paramref name="validity"/>; the menu lists the saves again when they are there. A save
    /// is not judged before (nothing is marked). Nothing happens without an install.
    /// </summary>
    private void LoadSaveCatalogue(StartMenu menu, SaveValidity validity)
    {
        if (string.IsNullOrEmpty(_installRoot))
            return;
        var installRoot = _installRoot;
        // A background check that has its answer draws the list again (on the main thread: CallDeferred from the worker).
        validity.Settled += () => Callable.From(() =>
        {
            if (IsInstanceValid(menu))
                menu.RefreshSaves();
        }).CallDeferred();
        System.Threading.Tasks.Task.Run(() => Periapsis.Sim.Presentation.BootstrapData.Preload(installRoot).Parts.Value)
            .ContinueWith(task => Callable.From(() =>
            {
                if (!IsInstanceValid(menu) || !task.IsCompletedSuccessfully || task.Result is not { } catalogue)
                    return;
                validity.Catalogue = catalogue;
                menu.RefreshSaves();
                BootTimeline.Mark("save validity (menu)");
            }).CallDeferred());
    }

    private void StartMenuData(StartMenu menu)
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            var texts = CareerTextsForInstall();
            BootTimeline.Mark("career texts read (menu data)");
            var info = ModInfo();
            BootTimeline.Mark("mod scan read (menu data)");
            return (texts, info);
        }).ContinueWith(task => Callable.From(() =>
        {
            if (!IsInstanceValid(menu))
                return;
            if (task.IsCompletedSuccessfully)
                menu.SetData(task.Result.texts, task.Result.info);
            else
            {
                GD.PushError($"[Periapsis.Godot] the menu's data could not be read in the background ({task.Exception?.GetBaseException().Message}); reading it here");
                menu.SetData(CareerTextsForInstall(), ModInfo());
            }
            menu.RefreshSaves(); // Plan 2299: the mod scan is there now, so the saves of the games can be judged
            BootTimeline.Mark("menu data in the menu");
        }).CallDeferred());
    }

    /// <summary>
    /// Plan 2256: what the start menu still waits for in the background, read by its loading spinner each frame: the install's data read ahead (<see cref="BootstrapData"/>), the
    /// height maps (<see cref="ElevationPrefetch"/>), the texture index (<see cref="SharedBodyTextures"/>), the crew figures' prefetch and the planet scene behind the menu. The
    /// JIT warm-up is not listed: it runs behind everything and holds nothing the player waits for.
    /// </summary>
    private bool MenuStillLoading() =>
        Periapsis.Sim.Presentation.BootstrapData.PreloadRunning
        || Periapsis.Sim.Presentation.ElevationPrefetch.Running
        || SharedBodyTextures.Running
        || CrewFigureLibrary.PrefetchBusy
        || _menuScene?.Reading == true;

    private MusicPlayer? _menuMusic;

    /// <summary>The start menu's ambience clip while the menu plays it (null when it does not; harness).</summary>
    public string? MenuAmbienceWanted => _menuMusic?.AmbienceWanted;

    /// <summary>The menu's music player (harness), or null before the menu was shown with an install.</summary>
    public MusicPlayer? MenuMusic => _menuMusic;

    private void ShowMenu(string? message)
    {
        PerfLog.Scene = "menu";
        GD.Print("[Periapsis.Godot] screen: start menu"); // plan 650: the distributable build's start check reads it
        GD.Print($"[Periapsis.Godot] start menu shown {Time.GetTicksMsec()} ms after the engine started"); // plan 1505: the first transition of the loading table
        // Plan 617: the install's menu ambience bed under the music volume while the start menu is up (it needs the install, which the menu is only shown with).
        if (!string.IsNullOrEmpty(_installRoot) && System.IO.Directory.Exists(Periapsis.Data.Content.InstallLayout.DataDirectory(_installRoot)))
        {
            if (_menuMusic is null || _menuMusic.InstallRoot != _installRoot)
            {
                _menuMusic?.QueueFree();
                _menuMusic = new MusicPlayer(_installRoot, _settings, GD.Print);
                AddChild(_menuMusic);
            }
            _menuMusic.PlayAmbience(SoundRules.AmbienceClip(SoundRules.AmbienceContext.Menu));
        }
        // Plan 367: the crew figures are read and their textures decoded from here on, in the background, while the player picks a game: by the time a craft is launched they are done.
        if (!string.IsNullOrEmpty(_installRoot) && System.IO.Directory.Exists(Periapsis.Data.Content.InstallLayout.DataDirectory(_installRoot)))
            CrewFigureLibrary.PrefetchEarly(Periapsis.Data.Content.InstallLayout.DataDirectory(_installRoot), new[] { false, true }, GD.Print);
        // Plan 420: the install-wide data a load reads (the bodies, parts, physics, drag cubes, definitions) and the height and biome maps of the next load are read on threads of their own from
        // here, while the player picks a game; the load then finds them done. A scripted run, or PERIAPSIS_LOADING=off, reads them in the load as before.
        if (_loadingEnabled && !LoadingMode.Legacy && !string.IsNullOrEmpty(_installRoot) && System.IO.Directory.Exists(System.IO.Path.Combine(_installRoot, "GameData")))
        {
            Periapsis.ModHost.Native.Bodies.NativeBodySources.InstallIfEnabled(ModSelection.Loaded?.Folders); // plan 1730: before the menu's preload reads the body catalogue; plan 1781: the enabled mods
            Periapsis.Sim.Presentation.BootstrapData.Log = GD.Print;
            Periapsis.Sim.Presentation.BootstrapData.Preload(_installRoot);
            Periapsis.Sim.Presentation.ElevationPrefetch.Start(_installRoot, GD.Print, GD.PushWarning);
            SharedBodyTextures.Preload(Periapsis.Data.Content.InstallLayout.DataDirectory(_installRoot));
        }
        ClearScreen();
        InstallMenuModProvider(); // plan 2312: the mods' settings pages exist before the menu is built
        var folder = new GameFolder(_savesRoot);
        // Plan 412: the home planet seen from space behind the menu. A scripted run has none (its timings and pictures are the menu's own) unless PERIAPSIS_MENU_SCENE=on asks for it.
        var sceneEnv = System.Environment.GetEnvironmentVariable("PERIAPSIS_MENU_SCENE");
        var scene = sceneEnv == "on" || (sceneEnv != "off" && ReadArg("-harness") is null && !string.IsNullOrEmpty(_installRoot) && Periapsis.Data.Content.InstallLayout.ResolveDataDirectory(_installRoot) is not null);
        if (scene)
            AddBackdrop();
        // Plan 1802: the mods page shows the enabled set as saved now (what the next start loads), read from the settings this menu was made with.
        // Plan 2029: the bundled mods' ticks start from the saved switch (what the next start loads), and a tick is saved at once.
        // Plan 2174: a player's menu is built at once and gets the career words and the mod scan when a worker has read them (a cold start waits tens of seconds for the config database);
        // a scripted run builds it with both, as before.
        var deferData = _loadingEnabled && !LoadingMode.Legacy;
        var menu = deferData
            ? new StartMenu(folder, null, deferData: true) { TransparentBackdrop = scene, SavedEnabledMods = EnabledModsSettings.Read(_settings.Current) ?? ModSet.NoneOf,
                SavedDisabledBundled = BundledModsSettings.Read(_settings.Current) }
            : new StartMenu(folder, CareerTextsForInstall()) { TransparentBackdrop = scene, ModInfo = ModInfo(), SavedEnabledMods = EnabledModsSettings.Read(_settings.Current) ?? ModSet.NoneOf,
                SavedDisabledBundled = BundledModsSettings.Read(_settings.Current) };
        menu.RestartWithModsRequested += mods => RestartWith(mods, null, null);
        menu.EnabledModsChanged += SaveEnabledMods; // plan 1746
        menu.BackgroundLoading = MenuStillLoading; // plan 2256: the loading spinner
        menu.OrderPlan = () => ModOrderPlanOf(ModInfo()); // plan 2008: the page's order, from the saved order and the defaults now
        menu.ModOrderChanged += order => _settings.Update(file => ModLoadOrderSettings.Write(file, order)); // plan 2008
        menu.ModOrderReset += () => _settings.Update(ModLoadOrderSettings.Clear); // plan 2008
        menu.BundledModsChanged += SaveBundledMods; // plan 2029
        menu.NewGameRequested += (name, overwrite) =>
        {
            // Plan 1449: a game made with other mods than the loaded ones needs a restart; it is created only when the player agrees.
            if (AskRestartForNewGame(menu, folder, name, overwrite))
                return;
            // Plan 310: the menu asked and the player agreed; the old game of that name goes first (only that folder).
            if (overwrite && folder.DeleteGameByName(name))
                GD.Print($"[Periapsis.Godot] overwriting: the game '{name}' was deleted");
            // Plan 402: the mode and (for science and career) the difficulty chosen on the New Game pages.
            var slug = folder.CreateGame(name, menu.NewGameMode, menu.NewGameDifficulty);
            // Plan 350: the agency flag chosen on the New Game page goes into the game's own file.
            if (folder.TryGetGame(slug) is { } created)
            {
                created.Info.Flag = menu.NewGameFlag;
                folder.WriteGameInfo(slug, created.Info);
            }
            folder.WriteMods(slug, menu.NewGameMods); // plan 1449: the game's own mod list
            // Plan 2312: the mods' settings as the New Game page left them are the new game's own (an older game's file is never read for it).
            if (Periapsis.Sim.World.ExternalModules.Provider is Periapsis.Sim.World.IExternalModSettings newGameSettings && newGameSettings.SaveSettings() is { } newGameText)
                folder.WriteExternalSettings(slug, newGameText);
            folder.TouchLastPlayed(slug);
            GD.Print($"[Periapsis.Godot] new game '{name}' created, slug {slug}");
            // Plan 273: a new game starts at the space-centre hub, where a craft is picked and launched.
            StartFlight(new BootRequest(_installRoot, _savesRoot, slug, null, null, SpaceCentre: true));
        };
        menu.DeleteGameConfirmed += slug =>
        {
            try
            {
                var name = folder.TryGetGame(slug)?.Info.Name ?? slug;
                folder.DeleteGame(slug);
                GD.Print($"[Periapsis.Godot] game '{name}' (slug {slug}) deleted");
                menu.RefreshGames();
                menu.ShowMessage($"Deleted the game '{name}'.", false);
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[Periapsis.Godot] could not delete game {slug}: {ex.Message}");
                menu.RefreshGames();
                menu.ShowMessage($"Could not delete the game: {ex.Message}", true);
            }
        };
        menu.StartUnsavedRequested += slug =>
        {
            // Plan 328: a game folder with no save (made before the hub saved on entry) opens as a new game at the hub, which then writes its save.
            GuardGameMods(menu, folder, slug, null, () =>
            {
                folder.TouchLastPlayed(slug);
                GD.Print($"[Periapsis.Godot] starting the unsaved game {slug}");
                StartFlight(new BootRequest(_installRoot, _savesRoot, slug, null, null, SpaceCentre: true));
            });
        };
        // Plan 2299: the saves are judged against the install's parts, read in the background (the menu lists without them until then).
        var validity = new SaveValidity(slug => GameModsAsLoaded(folder, slug));
        menu.Validity = validity;
        LoadSaveCatalogue(menu, validity);
        menu.ResumeRequested += (slug, point) =>
        {
            // Plan 2299: a save with a part the install does not hold is an invalid game: it is refused, and the menu says which parts.
            var missing = validity.MissingForNow(folder, slug, point);
            if (missing.Count > 0)
            {
                menu.ShowMessage(Txt.Get("#PERI_save_missing_parts_x", string.Join(", ", missing)), true);
                return;
            }
            GuardGameMods(menu, folder, slug, point, () =>
            {
                folder.TouchLastPlayed(slug);
                GD.Print($"[Periapsis.Godot] loading {slug}/{point}");
                StartFlight(new BootRequest(_installRoot, _savesRoot, slug, point, null));
            });
        };
        menu.SettingsRequested += OpenMenuSettings;
        menu.ChangeInstallRequested += () => ShowPicker(_installRoot);
        menu.ExitRequested += () => GetTree().Quit();
        _layer.AddChild(menu);
        _screen = menu;
        if (menu.DataPending || deferData)
            StartMenuData(menu);
        if (_menuScene is not null && System.Environment.GetEnvironmentVariable("PERIAPSIS_MENU_SHOT") is { Length: > 0 } shotPath)
            AddChild(new MenuShot(this, menu, _menuScene, shotPath, System.Environment.GetEnvironmentVariable("PERIAPSIS_MENU_SHOT_PAGE")));
        if (message is not null)
            Callable.From(() => menu.ShowMessage(message, true)).CallDeferred();
        _updates?.OnMenuShown(menu);
        _check?.OnScreen(menu);
        // Plan 1449: after a restart for a game's mods the start menu opens that game by itself.
        if (_openedByRestart is not null && message is null)
            OpenGameFromArguments(menu, folder);
    }

    private Updates.UpdateService? _updates;
    private Updates.UpdateDialog? _updateDialog;

    /// <summary>The self-updater (harness).</summary>
    public Updates.UpdateService? UpdateService => _updates;

    /// <summary>The update question on screen now, or null (harness).</summary>
    public Updates.UpdateDialog? UpdateDialogNow => _updateDialog is not null && IsInstanceValid(_updateDialog) ? _updateDialog : null;

    // Plan 718: a newer version was found: ask on the start menu (only there; a player who has gone on into a game is not interrupted, the Settings button stays).
    private void OnUpdateOffer(Periapsis.Sim.Updates.UpdateOffer offer)
    {
        if (_screen is not StartMenu menu || UpdateDialogNow is not null || _updates is null)
            return;
        _updateDialog = new Updates.UpdateDialog(_updates, offer, _updates.Environment.CurrentVersion);
        menu.AddChild(_updateDialog);
    }

    private void ClearScreen(bool keepBackdrop = false)
    {
        if (!keepBackdrop)
            RemoveBackdrop();
        // Plan 1787: the settings window opened over the menu belongs to that menu. A screen that replaces the menu (the install picker, the menu rebuilt after it)
        // closes it; otherwise the new screen is added after the window and drawn over it, and the window stays on screen behind it.
        CloseMenuSettings();
        if (_screen is null)
            return;
        _layer.RemoveChild(_screen);
        _screen.QueueFree();
        _screen = null;
    }

    // ---- the loading screen and the menu's backdrop (plan 420) ---------------------------------------------------------------------

    private LoadingScreen? _loading;
    private CanvasLayer? _backdropLayer;
    private bool _loadingEnabled;

    /// <summary>The loading screen shown now, or null (the harness reads it).</summary>
    public LoadingScreen? LoadingNow => _loading;

    /// <summary>The menu's planet scene, or null (the harness reads it).</summary>
    public MenuScene? MenuSceneNow => _menuScene;

    /// <summary>Whether a request from the menu shows the loading screen (not in a scripted run unless <c>PERIAPSIS_LOADING=on</c>).</summary>
    public bool LoadingEnabled => _loadingEnabled;

    /// <summary>
    /// The planet scene behind the menu, in a viewport of its own (plan 420): the loading screen keeps it on show while the flight's own scene is built in the main viewport, which the
    /// scene would otherwise share (two cameras, two skies, one set of lights). The viewport's container sits under the menu's layer and is taken away with <see cref="RemoveBackdrop"/>.
    /// </summary>
    private void AddBackdrop()
    {
        RemoveBackdrop();
        _backdropLayer = new CanvasLayer { Layer = 1, Name = "MenuBackdrop" };
        var container = new SubViewportContainer { Name = "Container", Stretch = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        container.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var viewport = new SubViewport
        {
            Name = "Viewport",
            OwnWorld3D = true,
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            Msaa3D = GetViewport().Msaa3D,
        };
        container.AddChild(viewport);
        _menuScene = new MenuScene(_installRoot, GD.Print);
        viewport.AddChild(_menuScene);
        _backdropLayer.AddChild(container);
        AddChild(_backdropLayer);
    }

    private void RemoveBackdrop()
    {
        _menuScene = null;
        if (_backdropLayer is null)
            return;
        RemoveChild(_backdropLayer);
        _backdropLayer.QueueFree();
        _backdropLayer = null;
    }

    /// <summary>The scene is ready (or the load was given up): the loading screen and the menu's backdrop go.</summary>
    private void FinishLoading() => FinishLoading(false);

    private void FinishLoading(bool keepBackdrop)
    {
        if (_loading is not null)
        {
            _loading.Finish();
            _loading = null;
        }
        if (!keepBackdrop)
            RemoveBackdrop();
    }

    /// <summary>The title line of the loading screen for a request: the game's name and what is being done.</summary>
    private string LoadTitle(BootRequest request)
    {
        var name = request.GameSlug is { } slug ? new GameFolder(request.SavesRoot).TryGetGame(slug)?.Info.Name ?? slug : null;
        if (request.StartMessage is not null && request.SavePointName is not null)
            return name is null ? Txt.Get("#PERI_boot_loading_the_quicksave") : Txt.Get("#PERI_boot_loading_x", name);
        if (request.SavePointName is not null)
            return name is null ? Txt.Get("#PERI_boot_loading_the_saved_game") : Txt.Get("#PERI_boot_loading_x", name);
        return name is null ? Txt.Get("#PERI_boot_starting") : Txt.Get("#PERI_boot_starting_x", name);
    }

    /// <summary>
    /// A default craft of the install (the harnesses that skip the picker use it): the install's <c>Ships/VAB/Kerbal X.craft</c>, else the first craft of that
    /// folder, else null (the boot's own default). A new game no longer launches it: since plan 273 it starts at the hub.
    /// </summary>
    public static string? DefaultNewGameCraft(string installRoot)
    {
        var vab = Path.Combine(installRoot, "Ships", "VAB");
        var preferred = Path.Combine(vab, "Kerbal X.craft");
        if (File.Exists(preferred))
            return preferred;
        if (!Directory.Exists(vab))
            return null;
        var crafts = Directory.GetFiles(vab, "*.craft").Where(f => !Periapsis.Sim.Craft.EditorLooseParts.IsSidecar(f)).ToArray(); // plan 2189: not a sidecar
        Array.Sort(crafts, StringComparer.OrdinalIgnoreCase);
        return crafts.Length > 0 ? crafts[0] : null;
    }

    private bool HasDirectArgument()
    {
        foreach (var name in DirectArguments)
        {
            foreach (var arg in _args)
            {
                if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Saves the viewport to <paramref name="path"/> (the boot check's screenshots).</summary>
    public void SaveShot(string path)
    {
        var error = GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print(error == Error.Ok
            ? $"[Periapsis.Godot] screenshot saved: {path}"
            : $"[Periapsis.Godot] screenshot failed ({error}): {path}");
    }

    /// <summary>The value after <paramref name="name"/> on the user command line, or null.</summary>
    public string? ReadArg(string name)
    {
        for (var i = 0; i < _args.Length - 1; i++)
        {
            if (string.Equals(_args[i], name, StringComparison.OrdinalIgnoreCase))
                return _args[i + 1];
        }
        return null;
    }

    /// <summary>The content-root settings file in use (null: the shared default).</summary>
    public string? SettingsPath => _settingsPath;

    private SettingsWindow? _menuSettings;

    /// <summary>Plan 1488: the settings window over the main menu while it is open (the harness reads it), or null.</summary>
    public SettingsWindow? MenuSettingsWindow => _menuSettings;

    /// <summary>
    /// Plan 1488: opens the same settings window as in the game over the main menu. It is the global settings only: the window-position reset, which belongs to a game's saved layout, is left out, and the
    /// debug button needs a running game, so it has none either.
    /// </summary>
    public void OpenMenuSettings()
    {
        if (_menuSettings is not null)
            return;
        _menuSettings = new SettingsWindow(_settings, _installRoot, () => ShowPicker(_installRoot), _cachePath, openDebug: null, showWindowReset: false);
        _menuSettings.CloseRequested += CloseMenuSettings;
        _layer.AddChild(_menuSettings);
    }

    /// <summary>Plan 1787: closes the settings window opened over the main menu, if one is open (its own close, or a screen that replaces the menu).</summary>
    private void CloseMenuSettings()
    {
        if (_menuSettings is null)
            return;
        _layer.RemoveChild(_menuSettings);
        _menuSettings.QueueFree();
        _menuSettings = null;
    }
}
