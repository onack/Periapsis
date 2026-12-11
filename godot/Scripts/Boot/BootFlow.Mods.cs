// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Data.Mods;
using Periapsis.Data.Settings;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 1449: per-game mod lists in the start flow. The mod set is read once per process (<see cref="ModSelection.Loaded"/>, from <c>-mods</c>); a game whose list differs gets the warning
/// (<see cref="ModChoiceDialog"/>) and, when the player wants the game's own mods, a restart that opens the game (<see cref="GameRelauncher"/>).
/// </summary>
public partial class BootFlow
{
    private ModMenuInfo? _modInfo;
    private string? _openedByRestart;
    private bool _openGameDone;

    /// <summary>Plan 1452 (harness): the game a restart named with <c>-open-game</c>, and whether this process then asked the start menu to open it.</summary>
    public string? RestartOpenedSlug { get; private set; }

    /// <summary>Plan 1452 (harness): true once <c>-open-game</c> made the start menu open its game.</summary>
    public bool RestartOpenRequested { get; private set; }

    /// <summary>Plan 1452 (harness): called when <c>-open-game</c> makes the start menu open its game, just before it does.</summary>
    public Action? RestartOpenHook { get; set; }

    /// <summary>The mod warning or restart question on screen now, or null (harness).</summary>
    public ModChoiceDialog? ModDialogNow => _modDialog is not null && IsInstanceValid(_modDialog) ? _modDialog : null;

    private ModChoiceDialog? _modDialog;

    /// <summary>
    /// Reads <c>-mods</c> (a restart's mod set) before anything reads <c>GameData</c>. Without it (a normal start) the set is the one the player left enabled
    /// (plan 1746, <see cref="EnabledModsSettings"/>); no saved set, or a mod not in it, means disabled.
    /// Plan 1941: <c>PERIAPSIS_MODHOST_NATIVE_MODS</c> is the set when <c>-mods</c> is absent (logged in <see cref="RecordLoadedMods"/>); when both
    /// name different mods the start is refused. Returns false when refused.
    /// </summary>
    private bool ApplyModsArgument()
    {
        // Plan 2029: the settings file of this run (a harness run's own, in its output folder) names the mods the player left on or off; both are read before any mod.
        var harness = ReadArg("-harness");
        var settingsPath = SettingsService.PathFor(ReadArg("-game-settings"), harness is null ? null : ReadArg("-out") ?? OS.GetUserDataDir());
        var settings = GameSettingsStore.Load(settingsPath);
        // Plan 2029, step 1: the bundled mods switched off: a harness's -bundled-disable list (a comma-joined set of ids), else the saved set (none saved: all bundled mods on).
        // Read before the first use of ModPlugins.Installed (plan 1808's enable gate, now BundledModsSettings).
        ModPlugins.SetDisabledBundled(ReadArg("-bundled-disable") is { } harnessOff
            ? BundledModsSettings.Parse(harnessOff)
            : BundledModsSettings.Read(settings));
        // Step 2: the install-folder mods and their order (plans 1941, 2008).
        var choice = ModSelectionSource.Choose(ReadArg(ModRelaunch.ModsArgument), Periapsis.ModHost.Native.NativeModuleProvider.FoldersOverride, () => EnabledModsSettings.StartSet(settings));
        if (choice.Error is not null)
        {
            GD.PushError("[Periapsis.Godot] " + choice.Error);
            return false;
        }
        ModSelection.Loaded = choice.Set;
        // Plan 2174: the order needs every installed mod's DLL headers (a never-scanned file costs milliseconds of anti-virus latency), so it is resolved by ResolveLoadOrder: in a player's start
        // behind the boot screen, in a scripted run right here in the boot, both before anything reads the order.
        _loadOrderSet = choice.Set;
        _loadOrderSettings = settings;
        ModSelectionSourceUsed = choice.Source;
        _openedByRestart = RestartOpenedSlug = ReadArg(ModRelaunch.OpenGameArgument);
        return true;
    }

    private ModSet? _loadOrderSet;
    private Periapsis.Data.Settings.GameSettingsFile? _loadOrderSettings;

    /// <summary>Plan 2174: resolves <see cref="ModSelection.LoadOrder"/> for the set <see cref="ApplyModsArgument"/> chose (reads the DLL headers; safe on a worker thread). Once.</summary>
    private void ResolveLoadOrder()
    {
        if (_loadOrderSet is null || _loadOrderSettings is null)
            return;
        var set = _loadOrderSet;
        var settings = _loadOrderSettings;
        _loadOrderSet = null;
        _loadOrderSettings = null;
        ModSelection.LoadOrder = LoadOrderOf(set, settings);
    }

    /// <summary>
    /// Plan 2008: the loaded set in load order. The installed folders come from the install the content-root settings name (this runs before the boot reads
    /// the install); the player's saved order and the default rules decide the rest (<see cref="ModLoadOrder"/>). Dependencies are read by the native host
    /// (slice 4); until then none are known.
    /// </summary>
    private IReadOnlyList<string> LoadOrderOf(ModSet loaded, Periapsis.Data.Settings.GameSettingsFile settings)
    {
        var installRoot = InstallValidator.Validate(ContentRootSettingsStore.Load(ReadArg("-content-settings")).InstallPath).InstallRoot;
        // No install known yet (a first run of a harness that writes its own content settings after this): the loaded set is the folders to order.
        var installed = installRoot is null ? loaded.Folders.ToList() : ModSet.InstalledFolders(Path.Combine(installRoot, "GameData"));
        var saved = ModLoadOrderSettings.Read(settings);
        ModSelection.SavedOrder = saved;
        // Plan 2174: the headers are kept between starts (a player's start only; a scripted run keeps nothing outside its own folders).
        if (ReadArg("-harness") is null || ReadArg("-cache") is not null)
            Periapsis.ModHost.Native.ModDependencies.UseCacheFile(Path.Combine(new GodotCachePath(ReadArg("-cache")).GetCacheRootPath(), "mod-dll-headers.txt"));
        var (dependsOn, names) = DependenciesOf(installRoot is null ? "" : Path.Combine(installRoot, "GameData"), installed);
        return ModLoadOrder.Resolve(installed, saved, ModLoadOrderDefaults.Default, dependsOn, names)
            .Where(loaded.Includes).ToList();
    }

    /// <summary>
    /// Plan 2008: the folders' dependencies and assembly names, read from their DLLs when the native host is on (the host is the only one that loads DLLs;
    /// without it there is nothing to read and the order uses the defaults and the saved order alone).
    /// </summary>
    private static (IReadOnlyDictionary<string, IReadOnlyList<string>> DependsOn, IReadOnlyDictionary<string, IReadOnlyList<string>> AssemblyNames) DependenciesOf(
        string gameData, IReadOnlyList<string> installed)
    {
        if (!Periapsis.ModHost.Native.NativeModules.Enabled || installed.Count == 0 || gameData.Length == 0)
            return (new Dictionary<string, IReadOnlyList<string>>(), new Dictionary<string, IReadOnlyList<string>>());
        return Periapsis.ModHost.Native.ModDependencies.Read(gameData, installed);
    }

    /// <summary>Plan 1941: where the loaded mod set came from (logged by <see cref="RecordLoadedMods"/>).</summary>
    private string ModSelectionSourceUsed = "the enabled set in the settings";

    /// <summary>The mod folders installed (part counts), the bundled mods, and the loaded set, read once per install.</summary>
    public ModMenuInfo ModInfo()
    {
        lock (_modInfoLock) // plan 2174: the menu's worker and a main-thread caller (a game's mod guard) ask for it, one scan
        {
            if (_modInfo is not null)
                return _modInfo;
            var gameData = Path.Combine(_installRoot, "GameData");
            var installed = ModFolderReport.ScanMods(gameData);
            // Plan 2029: the bundled mods on or off, as this process started with them (the page's ticks are the saved set, see StartMenu.SavedDisabledBundled).
            return _modInfo = new ModMenuInfo(installed, ModSelection.LoadedOf(installed.Select(i => i.Folder)), Path.GetFullPath(gameData), ModSelection.LoadOrder,
                ModPlugins.Bundled, ModPlugins.DisabledBundled.ToHashSet(StringComparer.OrdinalIgnoreCase));
        }
    }

    /// <summary>Plan 2008 (harness): the settings file this process holds (what the mods page saves into).</summary>
    public Periapsis.Data.Settings.GameSettingsFile SettingsNow => _settings.Current;

    /// <summary>
    /// Plan 2008: the mods page's order as the resolver makes it now (the saved order read from the settings this process holds, the default rules, and the
    /// dependencies it knows; none on the main branch).
    /// </summary>
    private ModOrderPlan ModOrderPlanOf(ModMenuInfo info)
    {
        var installed = info.Installed.Select(i => i.Folder).ToList();
        var (dependsOn, names) = DependenciesOf(info.GameDataPath, installed);
        var result = ModLoadOrder.Resolution(installed, ModLoadOrderSettings.Read(_settings.Current), ModLoadOrderDefaults.Default, dependsOn, names);
        return new ModOrderPlan(result.Order, result.Held);
    }

    /// <summary>The mod set this process has loaded.</summary>
    public ModSet LoadedMods => ModInfo().Loaded;

    /// <summary>Plan 1746: the main menu's mods page changed: the ticks become the set the next start loads.</summary>
    private void SaveEnabledMods(ModSet enabled) => _settings.Update(file => EnabledModsSettings.Write(file, enabled));

    /// <summary>Plan 2029: the mods page's bundled ticks become the saved switch the next start reads (<see cref="BundledModsSettings"/>); takes effect on that start.</summary>
    private void SaveBundledMods(IReadOnlySet<string> disabled) => _settings.Update(file => BundledModsSettings.Write(file, disabled));

    /// <summary>
    /// Plan 1805: the set this process loaded is saved as the enabled set. A restart with a game's mods (or from the New Game list) starts the new process with
    /// <c>-mods</c>; without this its set was never saved, and the next start loaded nothing again. A start that loads the saved set writes nothing.
    /// </summary>
    private void RecordLoadedMods()
    {
        var loaded = ModSelection.Loaded ?? ModSet.NoneOf;
        GD.Print("[Periapsis.Godot] Mods loaded: " + loaded + " in order " + string.Join(", ", ModSelection.LoadOrder) + " (from " + ModSelectionSourceUsed + ")");
        if (ReferenceEquals(EnabledModsSettings.RecordLoaded(_settings.Current, loaded), _settings.Current))
            return; // the file already holds this set: nothing is rewritten
        _settings.Update(file => EnabledModsSettings.RecordLoaded(file, loaded));
    }

    private ModChoiceDialog ShowModDialog(StartMenu menu, string title, List<string> lines, List<(string Name, string Text, Action Action)> choices)
    {
        // Plan 2079: a choice dialog waits for a player; a harness run with no flow check to answer it ends here.
        if (HarnessRunGuard.Active && _check?.AnswersDialogs != true)
            HarnessRunGuard.Fail($"a choice dialog is waiting for a player ({title}); the run has no flow check to answer it");
        _modDialog = new ModChoiceDialog(title, lines, choices);
        menu.AddChild(_modDialog);
        return _modDialog;
    }

    /// <summary>
    /// Enters <paramref name="proceed"/> (a load) when the game's mods are the loaded ones; otherwise shows the warning with Load anyway, Restart with this game's mods (when the sets differ) and
    /// Cancel. A game with no list yet is given the loaded set (it was made with what is loaded now) and loads without a question.
    /// </summary>
    /// <summary>
    /// Plan 2299: whether a game's mod list is the set loaded now (or it has none). A game whose mods differ is not judged for missing parts: its load asks for
    /// its mods first (<see cref="GuardGameMods"/>).
    /// </summary>
    private bool GameModsAsLoaded(GameFolder folder, string slug)
    {
        var saved = folder.ReadMods(slug);
        if (saved is null)
            return true;
        // The mod scan is read by the menu's worker (plan 2174): until it is there a game is not judged, and the menu lists again when it is (StartMenuData).
        bool scanned;
        lock (_modInfoLock)
            scanned = _modInfo is not null;
        if (!scanned)
            return false;
        var info = ModInfo();
        return ModSetDiff.Compare(saved, info.Installed.Select(i => i.Folder).ToList(), info.Loaded).IsEmpty;
    }

    private void GuardGameMods(StartMenu menu, GameFolder folder, string slug, string? point, Action proceed)
    {
        var saved = folder.ReadMods(slug);
        if (saved is null)
        {
            folder.WriteMods(slug, LoadedMods);
            proceed();
            return;
        }
        // A restart that came here for this game was told already; a mod still missing is not asked about again.
        if (string.Equals(_openedByRestart, slug, StringComparison.OrdinalIgnoreCase))
        {
            _openedByRestart = null;
            proceed();
            return;
        }
        var info = ModInfo();
        var diff = ModSetDiff.Compare(saved, info.Installed.Select(i => i.Folder).ToList(), info.Loaded);
        if (diff.IsEmpty)
        {
            proceed();
            return;
        }
        var name = folder.TryGetGame(slug)?.Info.Name ?? slug;
        GD.Print($"[Periapsis.Godot] mods of '{name}' differ: missing [{string.Join(", ", diff.Missing)}], not loaded [{string.Join(", ", diff.Disabled)}], not in the game [{string.Join(", ", diff.NotInSave)}]");
        var choices = new List<(string, string, Action)> { ("LoadAnyway", Txt.Get("#PERI_mod_load_anyway"), proceed) };
        if (diff.NeedsRestart)
            choices.Add(("Restart", Txt.Get("#PERI_mod_restart_with"), () => RestartWith(new ModSet(saved.Folders.Where(f => info.Installed.Any(i => string.Equals(i.Folder, f, StringComparison.OrdinalIgnoreCase)))), slug, point)));
        choices.Add(("Cancel", Txt.Get("#PERI_menu_cancel"), () => { }));
        ShowModDialog(menu, Txt.Get("#PERI_mod_dialog_title"), ModChoiceDialog.DiffLines(diff, name), choices);
    }

    /// <summary>Starts the game again loading <paramref name="mods"/> and opening <paramref name="slug"/> (null: the start menu), then quits this process. A scripted run only records the line.</summary>
    public void RestartWith(ModSet mods, string? slug, string? point)
    {
        var line = ModRelaunch.Arguments(GameRelauncher.CurrentArguments(), mods, slug, point);
        GD.Print($"[Periapsis.Godot] restarting with the mods [{mods}]{(slug is null ? "" : ", opening " + slug)}");
        if (!GameRelauncher.Start(line))
            return;
        if (ReadArg("-harness") is null)
            GetTree().Quit();
    }

    /// <summary>The New Game button when the chosen mods are not the loaded ones: the game needs a restart (owner, 2026-11-03), so it is created only on the player's word.</summary>
    private bool AskRestartForNewGame(StartMenu menu, GameFolder folder, string name, bool overwrite)
    {
        var chosen = menu.NewGameMods;
        if (chosen.Equals(LoadedMods))
            return false;
        var lines = new List<string>
        {
            Txt.Get("#PERI_mod_new_game_text1", name, chosen.Folders.Count == 0 ? Txt.Get("#PERI_mod_no_mods") : string.Join(", ", chosen.Folders), LoadedMods.Folders.Count == 0 ? Txt.Get("#PERI_mod_none") : string.Join(", ", LoadedMods.Folders)),
            Txt.Get("#PERI_mod_new_game_text2"),
        };
        ShowModDialog(menu, Txt.Get("#PERI_mod_restart_title"), lines, new List<(string, string, Action)>
        {
            ("Restart", Txt.Get("#PERI_mod_create_restart"), () =>
            {
                if (overwrite && folder.DeleteGameByName(name))
                    GD.Print($"[Periapsis.Godot] overwriting: the game '{name}' was deleted");
                var slug = folder.CreateGame(name, menu.NewGameMode, menu.NewGameDifficulty);
                if (folder.TryGetGame(slug) is { } created)
                {
                    created.Info.Flag = menu.NewGameFlag;
                    folder.WriteGameInfo(slug, created.Info);
                }
                folder.WriteMods(slug, chosen);
                folder.TouchLastPlayed(slug);
                RestartWith(chosen, slug, null);
            }),
            ("Cancel", Txt.Get("#PERI_menu_cancel"), () => { }),
        });
        return true;
    }

    /// <summary>After a restart: opens the game named by <c>-open-game</c> (its named or newest save point, or its space centre when it has none).</summary>
    private void OpenGameFromArguments(StartMenu menu, GameFolder folder)
    {
        if (_openGameDone || _openedByRestart is not { Length: > 0 } slug || folder.TryGetGame(slug) is null)
            return;
        _openGameDone = true;
        RestartOpenRequested = true;
        RestartOpenHook?.Invoke(); // before the game is entered: a game that cannot start must not take the report with it
        var point = ReadArg(ModRelaunch.OpenPointArgument);
        var points = folder.ListSavePoints(slug);
        if (string.IsNullOrEmpty(point) && points.Count > 0)
            point = points[0].Name;
        Callable.From(() =>
        {
            if (string.IsNullOrEmpty(point))
                menu.StartUnsaved(slug);
            else
                menu.Load(slug, point);
        }).CallDeferred();
    }
}
