// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Periapsis.Sim.Messages;

namespace Periapsis.Sim.Save;

/// <summary>
/// Pure layout and I/O for one game folder. Works on a root directory given to it,
/// so tests run in temp directories. No Unity dependencies.
/// <para>
/// Layout (plan 060):
/// <c>SavesRoot/&lt;game-slug&gt;/game.json</c> plus save points
/// (<c>&lt;name&gt;.sfs</c> + <c>&lt;name&gt;.meta.json</c> + <c>&lt;name&gt;.camera.cfg</c>),
/// craft (<c>Ships/VAB/</c>, <c>Ships/SPH/</c>), and internal editor files (<c>Editor/</c>).
/// </para>
/// </summary>
public sealed class GameFolder
{
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        Formatting = Formatting.Indented,
        NullValueHandling = NullValueHandling.Ignore,
    };

    /// <summary>Save point name for the game's running state (autosave, space-centre save).</summary>
    public const string PersistentName = "persistent";

    /// <summary>Save point name for F5/F9 quicksave.</summary>
    public const string QuicksaveName = "quicksave";

    /// <summary>Plan 850: the second newest autosave (the previous <see cref="PersistentName"/>).</summary>
    public const string Autosave2Name = "autosave-1";

    /// <summary>Plan 850: the third newest autosave, the oldest kept.</summary>
    public const string Autosave3Name = "autosave-2";

    /// <summary>Plan 850: the autosaves, newest first (<see cref="PersistentName"/> is the newest).</summary>
    public static readonly IReadOnlyList<string> AutosaveNames = new[] { PersistentName, Autosave2Name, Autosave3Name };

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        PersistentName,
        QuicksaveName,
        Autosave2Name,
        Autosave3Name,
    };

    /// <summary>Plan 850: an autosave written within this many seconds of the previous one replaces it without shifting the older ones (a Save then an autosave must not push a good point out).</summary>
    public const double AutosaveRotateMinSeconds = 1.0;

    /// <summary>
    /// The extensions a save point is made of: its own files, the career and message copies, its thumbnail, and (plan 1808) one snapshot per save file a mod declares, so a save point is
    /// moved or removed with all of them.
    /// </summary>
    private static string[] PointExtensions
    {
        get
        {
            var all = new List<string> { ".sfs", ".meta.json", ".camera.cfg", CareerSnapshotExtension, MessagesSnapshotExtension, ThumbnailExtension };
            foreach (var file in Periapsis.Data.Mods.ModPlugins.SaveFileNames)
                all.Add(ModSnapshotExtension(file));
            return all.ToArray();
        }
    }

    /// <summary>
    /// Plan 850: keeps the last three autosaves. Moves <c>autosave-1</c> to <c>autosave-2</c> (the oldest is dropped) and <c>persistent</c> to <c>autosave-1</c>, every companion file of a
    /// point together; the caller then writes the new <c>persistent</c>. Nothing moves when there is no persistent save yet or it was written under
    /// <see cref="AutosaveRotateMinSeconds"/> ago. True when the points were shifted.
    /// </summary>
    public bool RotateAutosaves(string slug)
    {
        var gameDir = GameDirectoryPath(slug);
        var current = Path.Combine(gameDir, PersistentName + ".sfs");
        if (!File.Exists(current))
            return false;
        if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(current)).TotalSeconds < AutosaveRotateMinSeconds)
            return false;
        MovePoint(gameDir, Autosave2Name, Autosave3Name, keepSource: false);
        // A copy, not a move: a failed write of the new persistent save must leave the old one in place.
        MovePoint(gameDir, PersistentName, Autosave2Name, keepSource: true);
        return true;
    }

    private static void MovePoint(string gameDir, string from, string to, bool keepSource)
    {
        foreach (var extension in PointExtensions)
        {
            var source = Path.Combine(gameDir, from + extension);
            var target = Path.Combine(gameDir, to + extension);
            if (File.Exists(target))
                File.Delete(target);
            if (!File.Exists(source))
                continue;
            if (keepSource)
                File.Copy(source, target);
            else
                File.Move(source, target);
        }
    }

    private readonly string _savesRoot;

    public GameFolder(string savesRoot)
    {
        _savesRoot = savesRoot ?? throw new ArgumentNullException(nameof(savesRoot));
    }

    /// <summary>The saves root directory this folder operates on.</summary>
    public string SavesRoot => _savesRoot;

    // ===== Game-level operations =====

    /// <summary>Absolute path of a game folder by its slug.</summary>
    public string GameDirectoryPath(string slug) => Path.Combine(_savesRoot, slug);

    /// <summary>
    /// Create a new game. Returns the slug actually used (unique, may have a numeric suffix).
    /// Creates the directory and writes <c>game.json</c>; a science or career game also stores its difficulty (<paramref name="difficulty"/>, Normal's values when null) and gets its
    /// <c>career.json</c> with the starting values (plan 402). A sandbox game has neither.
    /// </summary>
    public string CreateGame(string displayName, string mode = "Sandbox", Periapsis.Sim.Career.GameDifficulty? difficulty = null)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = "Untitled";

        Directory.CreateDirectory(_savesRoot);

        var baseSlug = Slugify(displayName);
        var slug = baseSlug;
        var gameDir = Path.Combine(_savesRoot, slug);

        var attempt = 1;
        while (Directory.Exists(gameDir) && File.Exists(Path.Combine(gameDir, "game.json")))
        {
            slug = baseSlug + "-" + attempt;
            gameDir = Path.Combine(_savesRoot, slug);
            attempt++;
        }

        Directory.CreateDirectory(gameDir);

        var info = new GameInfo(displayName, GameModeRules.Canonical(mode) ?? mode);
        var withOptions = GameModeRules.HasDifficultyOptions(info.Mode);
        if (withOptions)
            info.Difficulty = (difficulty ?? Periapsis.Sim.Career.DifficultyPresets.ForMode(info.Mode)).Clone();
        WriteGameInfo(slug, info);
        if (withOptions)
            Periapsis.Sim.Career.CareerStore.Save(gameDir, Periapsis.Sim.Career.CareerState.ForNewGame(info.Mode, info.Difficulty!));

        return slug;
    }

    /// <summary>Display name of the game used when the world is reached without the start menu (the editor, a harness launch, a craft sent straight to flight).</summary>
    public const string SandboxName = "Sandbox";

    /// <summary>
    /// The slug of the existing "Sandbox" game (case-insensitive name match), or of a new one when there is none (plan 272, moved from the
    /// Unity <c>GameSaveService</c>). Reusing it keeps launches without the menu from leaving a new, usually empty, game behind each time.
    /// </summary>
    public string FindOrCreateSandbox()
    {
        foreach (var game in EnumerateGames())
        {
            if (string.Equals(game.Info.Name, SandboxName, StringComparison.OrdinalIgnoreCase))
                return game.Slug;
        }
        return CreateGame(SandboxName);
    }

    /// <summary>Enumerate all games (directories with a <c>game.json</c>), newest-last-played first.</summary>
    public IReadOnlyList<GameEntry> EnumerateGames()
    {
        if (!Directory.Exists(_savesRoot))
            return Array.Empty<GameEntry>();

        var games = new List<GameEntry>();
        foreach (var dir in Directory.GetDirectories(_savesRoot))
        {
            var game = TryLoadGame(dir);
            if (game != null)
                games.Add(game);
        }

        // Sort by last played, newest first. Same deliberate approach as the old slot sort:
        // precomputed keys for a total order, invariant-culture parse matching how we write.
        var keyed = new List<KeyValuePair<DateTime, GameEntry>>(games.Count);
        for (int i = 0; i < games.Count; i++)
            keyed.Add(new KeyValuePair<DateTime, GameEntry>(ParseTimestamp(games[i].Info.LastPlayed), games[i]));

        keyed.Sort((a, b) => b.Key.CompareTo(a.Key));

        var ordered = new List<GameEntry>(keyed.Count);
        for (int i = 0; i < keyed.Count; i++)
            ordered.Add(keyed[i].Value);

        return ordered;
    }

    /// <summary>Try to load a game from a directory. Returns null if no <c>game.json</c> or unreadable.</summary>
    public GameEntry? TryLoadGame(string gameDirectoryPath)
    {
        if (string.IsNullOrEmpty(gameDirectoryPath) || !Directory.Exists(gameDirectoryPath))
            return null;

        var infoPath = Path.Combine(gameDirectoryPath, "game.json");
        if (!File.Exists(infoPath))
            return null;

        GameInfo? info;
        try
        {
            var json = File.ReadAllText(infoPath);
            info = JsonConvert.DeserializeObject<GameInfo>(json, JsonSettings);
            if (info == null)
                return null;
        }
        catch
        {
            return null;
        }

        if (info.FormatVersion > GameInfo.CurrentFormatVersion)
            return null;

        var slug = Path.GetFileName(gameDirectoryPath);
        return new GameEntry(slug, gameDirectoryPath, info);
    }

    /// <summary>True when the game has at least one resumable save point (plan 328: a game without one is a new game that was never saved).</summary>
    public bool HasSave(string slug) => ListSavePoints(slug).Count > 0;

    /// <summary>Try to load a game by its slug.</summary>
    public GameEntry? TryGetGame(string slug)
    {
        return TryLoadGame(GameDirectoryPath(slug));
    }

    /// <summary>Write (or overwrite) the game.json for a game.</summary>
    public void WriteGameInfo(string slug, GameInfo info)
    {
        var gameDir = GameDirectoryPath(slug);
        Directory.CreateDirectory(gameDir);
        var infoPath = Path.Combine(gameDir, "game.json");
        var json = JsonConvert.SerializeObject(info, JsonSettings);
        WriteAtomic(infoPath, json);
    }

    /// <summary>The agency flag url of a game (plan 350), the default flag when the game or the key is missing.</summary>
    public string ReadFlag(string? slug)
    {
        var flag = string.IsNullOrEmpty(slug) ? null : TryGetGame(slug!)?.Info.Flag;
        return string.IsNullOrWhiteSpace(flag) ? Periapsis.Data.Scene.FlagCatalogue.DefaultUrl : flag!.Trim();
    }

    /// <summary>Writes the agency flag url into a game's <c>game.json</c> (plan 350). False when the game does not exist.</summary>
    public bool WriteFlag(string slug, string flagUrl)
    {
        var game = TryGetGame(slug);
        if (game is null)
            return false;
        game.Info.Flag = flagUrl;
        WriteGameInfo(slug, game.Info);
        return true;
    }

    /// <summary>Update the last-played timestamp on a game.</summary>
    public void TouchLastPlayed(string slug)
    {
        var game = TryGetGame(slug);
        if (game == null) return;
        game.Info.LastPlayed = DateTime.UtcNow.ToString("O");
        WriteGameInfo(slug, game.Info);
    }

    /// <summary>
    /// The game whose display name is <paramref name="displayName"/> (trimmed, case-insensitive), or null. Plan 310: the rule a new game's name is checked with
    /// before it replaces an existing one (moved from the Unity start menu).
    /// </summary>
    public GameEntry? FindGameByName(string displayName)
    {
        var wanted = displayName.Trim();
        foreach (var game in EnumerateGames())
        {
            if (string.Equals(game.Info.Name, wanted, StringComparison.OrdinalIgnoreCase))
                return game;
        }
        return null;
    }

    /// <summary>
    /// Deletes the game named <paramref name="displayName"/> (the first match, as <see cref="FindGameByName"/>), the step before a new game takes its name.
    /// False when there is none. Only that game's folder is touched.
    /// </summary>
    public bool DeleteGameByName(string displayName)
    {
        if (FindGameByName(displayName) is not { } game)
            return false;
        DeleteGame(game.Slug);
        return true;
    }

    /// <summary>
    /// The facility tier of the game <paramref name="slug"/> (plan 310, moved from the Unity <c>SpaceCenterController.ActiveGameFacilityTier</c>):
    /// <see cref="GameInfo.ClampedFacilityTier"/>, or <paramref name="fallback"/> when there is no slug or no readable game. <paramref name="error"/> says why a
    /// read threw (null otherwise).
    /// </summary>
    public int ReadFacilityTier(string? slug, int fallback, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(slug))
            return fallback;
        try
        {
            return TryGetGame(slug)?.Info.ClampedFacilityTier ?? fallback;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return fallback;
        }
    }

    /// <summary>Plan 1449: the mods the game was made with (<c>mods.txt</c>), or null when it has no list (a game from before the list existed, or one never opened since).</summary>
    public Periapsis.Data.Content.ModSet? ReadMods(string slug) => Periapsis.Data.Content.ModSet.Read(GameDirectoryPath(slug));

    /// <summary>Plan 1449: writes the game's mod list. False when the game does not exist.</summary>
    public bool WriteMods(string slug, Periapsis.Data.Content.ModSet mods)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        mods.Write(dir);
        return true;
    }

    /// <summary>Plan 1452: the parts the game hides from its editors (<c>hidden-parts.txt</c>); empty when it hides none.</summary>
    public HashSet<string> ReadHiddenParts(string slug) => Periapsis.Data.Content.HiddenPartList.Read(GameDirectoryPath(slug));

    /// <summary>Plan 1452: writes the game's hidden-parts list. False when the game does not exist.</summary>
    public bool WriteHiddenParts(string slug, IReadOnlyCollection<string> names)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        Periapsis.Data.Content.HiddenPartList.Write(dir, names);
        return true;
    }

    /// <summary>Plan 344: the game's mode (<see cref="GameInfo.Mode"/>), or <see cref="GameModeRules.Sandbox"/> when there is no slug or no readable game.</summary>
    public string ReadMode(string? slug)
    {
        if (string.IsNullOrEmpty(slug))
            return GameModeRules.Sandbox;
        try
        {
            return TryGetGame(slug)?.Info.Mode ?? GameModeRules.Sandbox;
        }
        catch (Exception)
        {
            return GameModeRules.Sandbox;
        }
    }

    /// <summary>
    /// Plan 402: the game's difficulty options, or the defaults (<see cref="Periapsis.Sim.Career.DifficultyPresets.ForMode"/>: every permission on) when there is no slug, no readable
    /// game, or the game stores none (sandbox, or a game written before the field existed).
    /// </summary>
    public Periapsis.Sim.Career.GameDifficulty ReadDifficulty(string? slug)
    {
        try
        {
            if (!string.IsNullOrEmpty(slug) && TryGetGame(slug!) is { } game)
                return game.Info.Difficulty?.Clone() ?? Periapsis.Sim.Career.DifficultyPresets.ForMode(game.Info.Mode);
        }
        catch (Exception)
        {
            // an unreadable game file reads as the defaults, like ReadMode
        }
        return Periapsis.Sim.Career.DifficultyPresets.ForMode(null);
    }

    /// <summary>Plan 402: the game's <c>career.json</c> state, an empty one when the game has none (sandbox) or the file cannot be read.</summary>
    public Periapsis.Sim.Career.CareerState ReadCareer(string? slug) =>
        string.IsNullOrEmpty(slug) ? Periapsis.Sim.Career.CareerState.Empty() : Periapsis.Sim.Career.CareerStore.Load(GameDirectoryPath(slug!));

    /// <summary>Plan 402: writes the game's <c>career.json</c>. False when the game does not exist.</summary>
    public bool WriteCareer(string slug, Periapsis.Sim.Career.CareerState state)
    {
        if (!Directory.Exists(GameDirectoryPath(slug)))
            return false;
        Periapsis.Sim.Career.CareerStore.Save(GameDirectoryPath(slug), state);
        return true;
    }

    /// <summary>Delete an entire game folder.</summary>
    public void DeleteGame(string slug)
    {
        var gameDir = GameDirectoryPath(slug);
        if (Directory.Exists(gameDir))
            Directory.Delete(gameDir, true);
    }

    // ===== Save-point operations =====

    /// <summary>
    /// List save points newest-first by sidecar write time. Only save points with an <c>.sfs</c>
    /// file are included (a sidecar without an .sfs is not resumable).
    /// </summary>
    public IReadOnlyList<SavePointEntry> ListSavePoints(string slug)
    {
        var gameDir = GameDirectoryPath(slug);
        if (!Directory.Exists(gameDir))
            return Array.Empty<SavePointEntry>();

        var entries = new List<SavePointEntry>();
        foreach (var metaFile in Directory.GetFiles(gameDir, "*.meta.json"))
        {
            var name = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(metaFile));
            var sfsPath = Path.Combine(gameDir, name + ".sfs");
            if (!File.Exists(sfsPath))
                continue;

            GameSave? meta;
            try
            {
                var json = File.ReadAllText(metaFile);
                meta = JsonConvert.DeserializeObject<GameSave>(json, JsonSettings);
            }
            catch
            {
                continue;
            }
            if (meta == null)
                continue;

            if (meta.FormatVersion > GameSave.CurrentFormatVersion)
                continue;

            entries.Add(new SavePointEntry(name, sfsPath, metaFile, meta));
        }

        // Sort newest first by write time, same precomputed-key approach.
        var keyed = new List<KeyValuePair<DateTime, SavePointEntry>>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
            keyed.Add(new KeyValuePair<DateTime, SavePointEntry>(ParseTimestamp(entries[i].Meta.WriteTime), entries[i]));

        keyed.Sort((a, b) => b.Key.CompareTo(a.Key));

        var ordered = new List<SavePointEntry>(keyed.Count);
        for (int i = 0; i < keyed.Count; i++)
            ordered.Add(keyed[i].Value);

        return ordered;
    }

    /// <summary>
    /// Plan 1741: the save point the start menu's Resume (Continue) enters. It is the persistent save (<see cref="PersistentName"/>, what the autosave
    /// writes) of the most recently played game that has one. Quicksaves and named manual saves are never resumed: they are loaded only on purpose
    /// (F9, the Load page). A game with no persistent save is passed over; null when no game has one.
    /// Plan 2299: <paramref name="usable"/> (null: every save is usable) passes over a persistent save it refuses, as an invalid game (a part not installed) is
    /// passed over by Continue; the next game's save is taken.
    /// </summary>
    public (GameEntry Game, SavePointEntry Point)? FindResumePoint(Func<GameEntry, SavePointEntry, bool>? usable = null)
    {
        foreach (var game in EnumerateGames())
        {
            foreach (var point in ListSavePoints(game.Slug))
            {
                if (point.Name == PersistentName && (usable is null || usable(game, point)))
                    return (game, point);
            }
        }
        return null;
    }

    /// <summary>
    /// Write a save point: the .sfs content, the sidecar metadata, and optionally the camera config. <paramref name="mods"/> (plan 1704), when given, becomes
    /// the game's mod list (<c>mods.txt</c>): the set loaded now, so loading the game again with the same mods is not asked about. Null leaves the list as it is.
    /// </summary>
    public void WriteSavePoint(string slug, string name, string sfsContent, GameSave meta, string? cameraCfg = null, Periapsis.Data.Content.ModSet? mods = null)
    {
        ValidateSavePointName(name);
        var gameDir = GameDirectoryPath(slug);
        Directory.CreateDirectory(gameDir);

        WriteAtomic(Path.Combine(gameDir, name + ".sfs"), sfsContent);

        var metaJson = JsonConvert.SerializeObject(meta, JsonSettings);
        WriteAtomic(Path.Combine(gameDir, name + ".meta.json"), metaJson);

        if (cameraCfg != null)
            WriteAtomic(Path.Combine(gameDir, name + ".camera.cfg"), cameraCfg);

        if (mods != null)
            mods.Write(gameDir);

        // Plan 814: the career state and the message log are per game, not per save point; a copy of each goes beside the save point so a load puts them back as they were.
        CopyIfExists(Path.Combine(gameDir, Periapsis.Sim.Career.CareerStore.FileName), Path.Combine(gameDir, name + CareerSnapshotExtension));
        CopyIfExists(Path.Combine(gameDir, MessagesFileName), Path.Combine(gameDir, name + MessagesSnapshotExtension));
        // Plan 1391 / 1808: each save file a mod declares (the alarm clock's alarms.cfg) is copied beside the save point, whether or not the mod is on: a file copy, never a read.
        foreach (var file in Periapsis.Data.Mods.ModPlugins.SaveFileNames)
            CopyIfExists(Path.Combine(gameDir, file), Path.Combine(gameDir, name + ModSnapshotExtension(file)));

        // Plan 649: the picture of the previous save under this name shows another moment; the head writes the new one after this call.
        var oldThumb = SavePointThumbnailPath(slug, name);
        if (File.Exists(oldThumb)) File.Delete(oldThumb);

        // Update game.json's last save point and last played.
        var game = TryGetGame(slug);
        if (game != null)
        {
            game.Info.LastSavePoint = name;
            game.Info.LastPlayed = DateTime.UtcNow.ToString("O");
            WriteGameInfo(slug, game.Info);
        }
    }

    /// <summary>Plan 814: the extension of a save point's copy of <c>career.json</c> (funds, science, reputation, contracts, strategies, building levels).</summary>
    public const string CareerSnapshotExtension = ".career.snap";

    /// <summary>Plan 814: the extension of a save point's copy of <c>messages.cfg</c>.</summary>
    public const string MessagesSnapshotExtension = ".messages.snap";

    /// <summary>
    /// Plan 1808: the extension of a save point's copy of one of a mod's save files: <c>.&lt;stem&gt;.snap</c>, the stem being the file name without its extension (<c>alarms.cfg</c> gives
    /// <c>.alarms.snap</c>, the extension the alarm clock always used, so existing save points keep matching).
    /// </summary>
    public static string ModSnapshotExtension(string fileName) => "." + Path.GetFileNameWithoutExtension(fileName) + ".snap";

    private static void CopyIfExists(string from, string to)
    {
        if (File.Exists(from))
            File.Copy(from, to, overwrite: true);
        else if (File.Exists(to))
            File.Delete(to);
    }

    /// <summary>
    /// Plan 814: puts the game's <c>career.json</c> and <c>messages.cfg</c> back as they were when the save point <paramref name="name"/> was written (a quickload restores the whole
    /// career state, as the original does). A save point written before this has no copy and leaves both files as they are. True when a career copy was restored.
    /// </summary>
    public bool RestoreSavePointCareer(string slug, string name)
    {
        ValidateSavePointName(name);
        var gameDir = GameDirectoryPath(slug);
        var restored = false;
        var career = Path.Combine(gameDir, name + CareerSnapshotExtension);
        if (File.Exists(career))
        {
            File.Copy(career, Path.Combine(gameDir, Periapsis.Sim.Career.CareerStore.FileName), overwrite: true);
            restored = true;
        }
        var messages = Path.Combine(gameDir, name + MessagesSnapshotExtension);
        if (File.Exists(messages))
            File.Copy(messages, Path.Combine(gameDir, MessagesFileName), overwrite: true);
        // Plan 1808: each of a mod's save files comes back as it was at the save point (a copy made before the mod existed leaves the file as it is).
        foreach (var file in Periapsis.Data.Mods.ModPlugins.SaveFileNames)
        {
            var snapshot = Path.Combine(gameDir, name + ModSnapshotExtension(file));
            if (File.Exists(snapshot))
                File.Copy(snapshot, Path.Combine(gameDir, file), overwrite: true);
        }
        return restored;
    }

    /// <summary>The file extension of a save point's thumbnail picture (plan 649).</summary>
    public const string ThumbnailExtension = ".png";

    /// <summary>Plan 649: where a save point's thumbnail is (<c>&lt;name&gt;.png</c> beside the <c>.sfs</c>); the file may not exist.</summary>
    public string SavePointThumbnailPath(string slug, string name)
    {
        ValidateSavePointName(name);
        return Path.Combine(GameDirectoryPath(slug), name + ThumbnailExtension);
    }

    /// <summary>Read the .sfs content of a save point. Returns null if missing.</summary>
    public string? ReadSavePointSfs(string slug, string name)
    {
        var path = Path.Combine(GameDirectoryPath(slug), name + ".sfs");
        if (!File.Exists(path))
            return null;
        return File.ReadAllText(path);
    }

    /// <summary>Plan 788: the world mode a save point was written in (its sidecar's <c>mode</c>); null when the sidecar is missing or unreadable.</summary>
    public string? ReadSavePointWorldMode(string slug, string name)
    {
        var path = Path.Combine(GameDirectoryPath(slug), name + ".meta.json");
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonConvert.DeserializeObject<GameSave>(File.ReadAllText(path), JsonSettings)?.WorldMode;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Read the camera config of a save point. Returns null if missing.</summary>
    public string? ReadSavePointCamera(string slug, string name)
    {
        var path = Path.Combine(GameDirectoryPath(slug), name + ".camera.cfg");
        if (!File.Exists(path))
            return null;
        return File.ReadAllText(path);
    }

    /// <summary>Plan 363: where the player left the movable windows of a game (<c>windows.cfg</c>); empty when the game or the file is missing.</summary>
    public WindowLayout ReadWindowLayout(string? slug)
    {
        if (string.IsNullOrEmpty(slug))
            return new WindowLayout();
        var path = Path.Combine(GameDirectoryPath(slug!), WindowLayoutFileName);
        return WindowLayout.Parse(File.Exists(path) ? File.ReadAllText(path) : null);
    }

    /// <summary>Plan 363: writes a game's window layout. False when the game's folder does not exist.</summary>
    public bool WriteWindowLayout(string slug, WindowLayout layout)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        WriteAtomic(Path.Combine(dir, WindowLayoutFileName), layout.ToCfg());
        return true;
    }

    /// <summary>The file a game keeps its window layout in.</summary>
    public const string WindowLayoutFileName = "windows.cfg";

    /// <summary>Plan 1426: the vessel kinds the lists and maps show (<c>vesseltypes.cfg</c>); every kind when the game or the file is missing.</summary>
    public Periapsis.Sim.Presentation.VesselTypeFilter ReadVesselTypeFilter(string? slug)
    {
        if (string.IsNullOrEmpty(slug))
            return new Periapsis.Sim.Presentation.VesselTypeFilter();
        var path = Path.Combine(GameDirectoryPath(slug!), VesselTypeFilterFileName);
        return Periapsis.Sim.Presentation.VesselTypeFilter.Parse(File.Exists(path) ? File.ReadAllText(path) : null);
    }

    /// <summary>Plan 1426: writes a game's vessel type filter. False when the game's folder does not exist.</summary>
    public bool WriteVesselTypeFilter(string slug, Periapsis.Sim.Presentation.VesselTypeFilter filter)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        WriteAtomic(Path.Combine(dir, VesselTypeFilterFileName), filter.ToCfg());
        return true;
    }

    /// <summary>The file a game keeps its vessel type filter in.</summary>
    public const string VesselTypeFilterFileName = "vesseltypes.cfg";

    /// <summary>Plan 364: the game's message log (<c>messages.cfg</c>, per game and not per save point, like the window layout); empty when the game or the file is missing.</summary>
    public MessageLog ReadMessages(string? slug)
    {
        if (string.IsNullOrEmpty(slug))
            return new MessageLog();
        var path = Path.Combine(GameDirectoryPath(slug!), MessagesFileName);
        try
        {
            return MessageLog.Parse(File.Exists(path) ? File.ReadAllText(path) : null);
        }
        catch (IOException)
        {
            return new MessageLog();
        }
    }

    /// <summary>Plan 364: writes a game's message log. False when the game's folder does not exist.</summary>
    public bool WriteMessages(string slug, MessageLog log)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        WriteAtomic(Path.Combine(dir, MessagesFileName), log.ToCfg());
        return true;
    }

    /// <summary>The file a game keeps its messages in.</summary>
    public const string MessagesFileName = "messages.cfg";

    /// <summary>
    /// Plan 1808: the text of one of a game's files by name (a mod's save file, such as <c>alarms.cfg</c>), or null when the game or the file is missing. The core does not parse it:
    /// the mod that owns the file does, through <c>ModGameFiles</c>.
    /// </summary>
    public string? ReadGameFile(string slug, string fileName)
    {
        if (string.IsNullOrEmpty(slug) || string.IsNullOrEmpty(fileName))
            return null;
        var path = Path.Combine(GameDirectoryPath(slug), fileName);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            // A file that cannot be read (locked by another process) reads as missing, as the alarm clock always did: the mod starts empty, the file stays.
            return null;
        }
    }

    /// <summary>Plan 1808: writes one of a game's files (atomically). False when the game's folder does not exist, so nothing is written.</summary>
    public bool WriteGameFile(string slug, string fileName, string text)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        WriteAtomic(Path.Combine(dir, fileName), text);
        return true;
    }

    /// <summary>
    /// Plan 1620 (ADR-020, experimental): the scenario modules of an external module provider (the native mod DLL layer), as the provider wrote them
    /// (<c>SCENARIO</c> nodes); null when the game or the file is missing.
    /// </summary>
    public string? ReadExternalScenarios(string? slug)
    {
        if (string.IsNullOrEmpty(slug))
            return null;
        var path = Path.Combine(GameDirectoryPath(slug!), ExternalScenariosFileName);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Plan 1620: writes the provider's scenario text. False when the game's folder does not exist.</summary>
    public bool WriteExternalScenarios(string slug, string text)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        WriteAtomic(Path.Combine(dir, ExternalScenariosFileName), text);
        return true;
    }

    /// <summary>Plan 1620: the file a game keeps external scenario modules in.</summary>
    public const string ExternalScenariosFileName = "modscenarios.cfg";

    /// <summary>Plan 2311 slice C: the file a game keeps its mods' settings pages in (beside <see cref="ExternalScenariosFileName"/>).</summary>
    public const string ExternalSettingsFileName = "modsettings.cfg";

    /// <summary>Plan 2311 slice C: the game's saved mod settings text, or null when the game or the file is missing.</summary>
    public string? ReadExternalSettings(string? slug)
    {
        if (string.IsNullOrEmpty(slug))
            return null;
        var path = Path.Combine(GameDirectoryPath(slug!), ExternalSettingsFileName);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Plan 2311 slice C: writes the mod settings text into the game's folder. False when the game's folder does not exist.</summary>
    public bool WriteExternalSettings(string slug, string text)
    {
        var dir = GameDirectoryPath(slug);
        if (!Directory.Exists(dir))
            return false;
        WriteAtomic(Path.Combine(dir, ExternalSettingsFileName), text);
        return true;
    }

    /// <summary>Delete a single save point (the .sfs, sidecar, and camera files).</summary>
    public void DeleteSavePoint(string slug, string name)
    {
        ValidateSavePointName(name);
        var gameDir = GameDirectoryPath(slug);
        var sfs = Path.Combine(gameDir, name + ".sfs");
        var meta = Path.Combine(gameDir, name + ".meta.json");
        var cam = Path.Combine(gameDir, name + ".camera.cfg");

        if (File.Exists(sfs)) File.Delete(sfs);
        if (File.Exists(meta)) File.Delete(meta);
        if (File.Exists(cam)) File.Delete(cam);
        var careerSnap = Path.Combine(gameDir, name + CareerSnapshotExtension);
        if (File.Exists(careerSnap)) File.Delete(careerSnap);
        var messagesSnap = Path.Combine(gameDir, name + MessagesSnapshotExtension);
        if (File.Exists(messagesSnap)) File.Delete(messagesSnap);
        // Plan 1808: each mod's snapshot of the save point goes with it.
        foreach (var file in Periapsis.Data.Mods.ModPlugins.SaveFileNames)
        {
            var modSnap = Path.Combine(gameDir, name + ModSnapshotExtension(file));
            if (File.Exists(modSnap)) File.Delete(modSnap);
        }
        var thumb = Path.Combine(gameDir, name + ThumbnailExtension);
        if (File.Exists(thumb)) File.Delete(thumb);
    }

    /// <summary>True if the given name is reserved (persistent, quicksave) and cannot be used for a named save.</summary>
    public static bool IsReservedName(string name) => ReservedNames.Contains(name);

    /// <summary>
    /// Validate that a save point name is safe to use in a file path. Throws if the name
    /// contains path separators, is empty, or is a reserved name.
    /// </summary>
    private static void ValidateSavePointName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Save point name cannot be empty.", nameof(name));
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"Save point name contains invalid characters: '{name}'", nameof(name));
        if (name.Contains('/') || name.Contains('\\'))
            throw new ArgumentException($"Save point name contains path separators: '{name}'", nameof(name));
    }

    // ===== Craft paths =====

    /// <summary><c>&lt;game&gt;/Ships/VAB/</c></summary>
    public string ShipsVabPath(string slug) => Path.Combine(GameDirectoryPath(slug), "Ships", "VAB");

    /// <summary><c>&lt;game&gt;/Ships/SPH/</c></summary>
    public string ShipsSphPath(string slug) => Path.Combine(GameDirectoryPath(slug), "Ships", "SPH");

    /// <summary><c>&lt;game&gt;/Subassemblies/</c> — the game's subassembly files, beside <c>Ships</c> as the original keeps them (plan 751, <see cref="Periapsis.Sim.Craft.SubassemblyLibrary"/>).</summary>
    public string SubassembliesPath(string slug) => Path.Combine(GameDirectoryPath(slug), Periapsis.Sim.Craft.SubassemblyLibrary.FolderName);

    /// <summary><c>&lt;game&gt;/Editor/</c> — internal files (launch.craft, autosave).</summary>
    public string EditorPath(string slug) => Path.Combine(GameDirectoryPath(slug), "Editor");

    /// <summary>List craft files in a facility directory, newest first.</summary>
    public IReadOnlyList<FileInfo> ListCraft(string slug, string facility)
    {
        var dir = facility.ToUpperInvariant() switch
        {
            "VAB" => ShipsVabPath(slug),
            "SPH" => ShipsSphPath(slug),
            _ => throw new ArgumentException($"Unknown facility: {facility}", nameof(facility)),
        };

        if (!Directory.Exists(dir))
            return Array.Empty<FileInfo>();

        // Plan 2189: a <craft>.loose.craft sidecar holds a building's loose parts, not a craft of its own.
        return Directory.GetFiles(dir, "*.craft")
            .Where(f => !Periapsis.Sim.Craft.EditorLooseParts.IsSidecar(f))
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ToList();
    }

    // ===== Helpers =====

    /// <summary>Write via a temp file and rename, so a crash mid-write never leaves a truncated file.</summary>
    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        if (File.Exists(path))
            File.Replace(tmp, path, null);
        else
            File.Move(tmp, path);
    }

    private static DateTime ParseTimestamp(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return DateTime.MinValue;

        if (DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        return DateTime.MinValue;
    }

    /// <summary>
    /// Slugify a display name: lowercase, non-alphanumerics become hyphens,
    /// collapse multiple hyphens into one, trim hyphens from ends.
    /// </summary>
    public static string Slugify(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "unnamed";

        var slug = Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "-");
        slug = Regex.Replace(slug, @"-+", "-");
        slug = slug.Trim('-');

        if (string.IsNullOrEmpty(slug))
            slug = "unnamed";

        return slug;
    }
}

/// <summary>A game entry: slug, directory path, and loaded metadata.</summary>
public sealed class GameEntry
{
    public string Slug { get; }
    public string DirectoryPath { get; }
    public GameInfo Info { get; }

    public GameEntry(string slug, string directoryPath, GameInfo info)
    {
        Slug = slug;
        DirectoryPath = directoryPath;
        Info = info;
    }
}

/// <summary>A save point entry: name, paths, and loaded sidecar metadata.</summary>
public sealed class SavePointEntry
{
    public string Name { get; }
    public string SfsPath { get; }
    public string MetaPath { get; }
    public GameSave Meta { get; }

    public SavePointEntry(string name, string sfsPath, string metaPath, GameSave meta)
    {
        Name = name;
        SfsPath = sfsPath;
        MetaPath = metaPath;
        Meta = meta;
    }
}
