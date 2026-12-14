// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
#nullable enable
using System.Linq;
namespace Periapsis.ModHost.Native.Game;

/// <summary>
/// Plan 1912: a mod's writes never land in the mod corpus. When the install a head or a test names is the protected corpus
/// (<c>PERIAPSIS_MOD_CORPUS</c>), the root the mods see (<see cref="ModsRoot"/>: <c>KSPUtil.ApplicationRootPath</c>, the GameDatabase folder,
/// the loader's own URL) is a per-run overlay. The overlay holds a copy of the non-content files of each mod folder a provider names (its
/// configs, DLLs, settings, text; copied from the corpus when first named), and everything a mod writes after that. The mods' plugin DLLs load
/// from the overlay, so the files a mod writes beside them (PluginData, logs, settings) are in the overlay too.
/// Content (models, textures, sounds) is read from the corpus through <see cref="GameHooks.InstallRoot"/>, which stays the corpus, and the
/// copy leaves those files out. Mods read with System.IO, so the copy is the only place a mod's read and write meet: a mod reads its settings
/// back from the overlay after it wrote them there. Lives in the stubs project with <see cref="GameHooks"/>, which the stubs read.
/// </summary>
public static class ModWriteOverlay
{
    /// <summary>The protected corpus: an install root no write may reach.</summary>
    public const string CorpusVariable = "PERIAPSIS_MOD_CORPUS";

    /// <summary>Extensions the content side reads from the corpus (models, textures, sounds); the overlay does not copy them.</summary>
    private static readonly string[] ContentOnly = { ".mu", ".dds", ".mbm", ".wav", ".ogg", ".tga" };

    private static readonly System.Collections.Generic.HashSet<string> Seeded = new(System.StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static string? _overlay;

    /// <summary>
    /// Where this run's overlay goes. A head sets it to a folder beside its saves (<c>-saves</c> with <c>-mod-overlay</c> after it); a test host
    /// sets it to a folder of its own run. Unset, the overlay is a folder of this process under the temp path. Read once, at the first overlay.
    /// </summary>
    public static string? RootOverride { get; set; }

    /// <summary>The root the mods see, with a trailing separator; null when the mods see the install (<see cref="GameHooks.InstallRoot"/>).</summary>
    public static string? ModsRoot { get; private set; }

    /// <summary>The install <see cref="ModsRoot"/> was made for (full path, null when none): a root made for another install is never used.</summary>
    private static string? _modsRootInstall;

    /// <summary>
    /// Restores <see cref="GameHooks.InstallRoot"/>, <see cref="ModsRoot"/> and the install it was made for when disposed. A test that sets any of them
    /// wraps the setting in this (<c>using var _ = ModWriteOverlay.Restoring();</c>), so the next test in the process never starts on a stale root.
    /// </summary>
    public static System.IDisposable Restoring()
    {
        var install = GameHooks.InstallRoot;
        var mods = ModsRoot;
        var modsInstall = _modsRootInstall;
        return new Restore(() =>
        {
            GameHooks.InstallRoot = install;
            ModsRoot = mods;
            _modsRootInstall = modsInstall;
        });
    }

    private sealed class Restore : System.IDisposable
    {
        private readonly System.Action _action;
        private bool _done;

        public Restore(System.Action action) => _action = action;

        public void Dispose()
        {
            if (_done)
                return;
            _done = true;
            _action();
        }
    }

    /// <summary>
    /// Plan 1925: the installs a harness run was given, protected for the whole process whatever <see cref="CorpusVariable"/> names. A variable
    /// set to another corpus (a shell that names the reference install) must not leave the harness's own install writable.
    /// </summary>
    private static readonly System.Collections.Generic.HashSet<string> HarnessInstalls = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="installRoot"/> is the protected corpus (<see cref="CorpusVariable"/>, or a harness install), compared by full path.</summary>
    public static bool IsProtected(string? installRoot)
    {
        if (string.IsNullOrWhiteSpace(installRoot))
            return false;
        var full = Full(installRoot);
        lock (HarnessInstalls)
        {
            if (HarnessInstalls.Contains(full))
                return true;
        }
        var corpus = System.Environment.GetEnvironmentVariable(CorpusVariable);
        return !string.IsNullOrWhiteSpace(corpus) && string.Equals(Full(corpus), full, System.StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Plan 1920: a harness run never writes into the install it was given. When <see cref="CorpusVariable"/> is unset, it names
    /// <paramref name="installRoot"/>, so every mod write against that install goes to the run's overlay: Kopernicus's Logs folder
    /// (<c>KSPUtil.ApplicationRootPath</c> + <c>Logs/Kopernicus</c>, cleared by its logger's static constructor) and its mesh cache included.
    /// Without this, two runs on one install share that folder and the second one's clear hits the first one's open log (IOException).
    /// A variable already set is kept. Returns the protected corpus the process names, null when there is none.
    /// Plan 1925: the install is also protected for this process whatever the variable names (<see cref="HarnessInstalls"/>), so the
    /// head calls this before its first mod provider is built (the start menu's body sources build one).
    /// </summary>
    public static string? ProtectHarnessInstall(string? installRoot)
    {
        if (!string.IsNullOrWhiteSpace(installRoot))
            lock (HarnessInstalls)
                HarnessInstalls.Add(Full(installRoot));
        var current = System.Environment.GetEnvironmentVariable(CorpusVariable);
        if (!string.IsNullOrWhiteSpace(current))
            return current;
        if (string.IsNullOrWhiteSpace(installRoot))
            return null;
        var install = Full(installRoot);
        System.Environment.SetEnvironmentVariable(CorpusVariable, install);
        return install;
    }

    /// <summary>The overlay of this run, created on first use, with a trailing separator.</summary>
    public static string Overlay()
    {
        lock (Gate)
        {
            if (_overlay is null)
            {
                var root = RootOverride ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "periapsis-mod-overlay", "run-" + System.Environment.ProcessId + "-" + System.Guid.NewGuid().ToString("N")[..8]);
                System.IO.Directory.CreateDirectory(root);
                _overlay = Full(root) + System.IO.Path.DirectorySeparatorChar;
            }
            return _overlay;
        }
    }

    /// <summary>The install each overlay was made for (full path to overlay root); the first install asked for gets <see cref="Overlay()"/>.</summary>
    private static readonly System.Collections.Generic.Dictionary<string, string> OverlayByInstall = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The overlay of <paramref name="install"/>, with a trailing separator. One process may protect two corpora (a test run with the modtest and the
    /// realism sets): each gets its own overlay, or a folder of one set seeded first would stand for the same-named folder of the other and the other
    /// set's folders would show in its GameData. The first install keeps <see cref="Overlay()"/> (a head has one install); the next one a sibling folder.
    /// </summary>
    public static string Overlay(string install)
    {
        var key = KeyOf(install);
        var primary = Overlay();
        lock (Gate)
        {
            if (OverlayByInstall.TryGetValue(key, out var known))
                return known;
            string root;
            if (OverlayByInstall.Count == 0)
                root = primary;
            else
            {
                root = System.IO.Path.TrimEndingDirectorySeparator(primary) + "-" + OverlayByInstall.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + System.IO.Path.DirectorySeparatorChar;
                System.IO.Directory.CreateDirectory(root);
            }
            OverlayByInstall[key] = root;
            return root;
        }
    }

    /// <summary>
    /// Plan 2159: <c>Application.dataPath</c>, the engine's data folder: <c>&lt;root the mods see&gt;/KSP_x64_Data</c> with forward slashes (the
    /// player's own form), empty when no install is set. The root is <see cref="ModsRootOr"/>, so for the protected corpus a path a mod builds from it
    /// (KSPBurst's generated library and logs) is in the overlay, never the install. The folder itself is not made: a mod that writes there makes it.
    /// </summary>
    public static string DataPath()
    {
        var root = ModsRootOr(GameHooks.InstallRoot);
        return string.IsNullOrWhiteSpace(root) ? "" : Full(System.IO.Path.Combine(root, "KSP_x64_Data")).Replace('\\', '/');
    }

    /// <summary>
    /// Sets <see cref="ModsRoot"/> for a provider or world over <paramref name="installRoot"/>: <paramref name="pluginRoot"/> when given (a copy, as the
    /// tests make), else the overlay with <paramref name="folders"/> copied into it when the install is the protected corpus. Neither: nothing changes
    /// (a world made without an install must not reset the root another provider set, the leak that sent writes to the corpus). Returns <see cref="ModsRoot"/>.
    /// </summary>
    public static string? ModsRootFor(string? installRoot, string? pluginRoot, System.Collections.Generic.IEnumerable<string>? folders)
    {
        string? root = null;
        // A plugin root that is the protected corpus itself (a test passing the corpus as both roots) is not a copy: it gets the overlay too.
        if (pluginRoot is not null && !IsProtected(pluginRoot))
            root = pluginRoot;
        else if (IsProtected(installRoot) || IsProtected(pluginRoot))
            root = Seed(IsProtected(installRoot) ? installRoot! : pluginRoot!, folders ?? System.Array.Empty<string>());
        if (root is not null)
        {
            ModsRoot = Full(root) + System.IO.Path.DirectorySeparatorChar;
            _modsRootInstall = KeyOf(installRoot);
        }
        return ModsRoot;
    }

    private static string KeyOf(string? install) => string.IsNullOrWhiteSpace(install) ? "" : Full(install);

    /// <summary>
    /// The root the mods see for <paramref name="install"/> (<see cref="GameHooks.InstallRoot"/>): <see cref="ModsRoot"/> when it was made for that
    /// install; else, for the protected corpus, the run's overlay (never the corpus); else the install itself.
    /// </summary>
    public static string? ModsRootOr(string? install)
    {
        if (ModsRoot is not null && _modsRootInstall is not null && string.Equals(_modsRootInstall, KeyOf(install), System.StringComparison.OrdinalIgnoreCase))
            return ModsRoot;
        return IsProtected(install) ? Overlay(install!) : install;
    }

    /// <summary>
    /// Plan 1930: the path a stand-in hands a mod for one install file (the game's own assembly, whose <c>Assembly.Location</c> ModuleManager reads with
    /// <c>FileVersionInfo</c>). A mod's <c>System.IO</c> reads cannot be intercepted one by one, so this is the one place a read is redirected: under the
    /// run's overlay the file is the install's own bytes, copied in the first time it is asked for (the install is only read, never written). Once the
    /// overlay holds it, it is an ordinary overlay file. Without a protected install (or when the mods see the install), the install's own path.
    /// Plan 2001: the overlay's copy is one per relative path, not per install, so a copy made for another install (a test's stand-in file, or the
    /// corpus's own file made by an earlier test) is replaced when its length differs from this install's file. A copy of the same length is kept.
    /// </summary>
    public static string ReadThrough(string install, string relativePath)
    {
        var source = System.IO.Path.Combine(install, relativePath);
        var mods = ModsRootOr(install);
        if (mods is null || string.Equals(Full(mods), Full(install), System.StringComparison.OrdinalIgnoreCase))
            return source;
        var target = System.IO.Path.Combine(mods, relativePath);
        lock (Gate)
        {
            if (System.IO.File.Exists(source) && IsStale(source, target))
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                try
                {
                    System.IO.File.Copy(source, target, overwrite: true);
                    // Plan 2063: the stamp of the install file this copy was made from (see IsStale).
                    System.IO.File.WriteAllText(SeedMarker(target), SeedStamp(source));
                }
                catch (System.IO.IOException)
                {
                    // A reader holds the copy open: it stays as it is (the next call tries again).
                }
            }
        }
        return target;
    }

    /// <summary>
    /// Plan 2001: true when <paramref name="target"/> is missing or is not the length of <paramref name="source"/>. Plan 2063: a copy that a mod has
    /// written since (its length changed) is kept while its install file is the one it was copied from. The copy records that file's stamp (length
    /// and write time) beside it; a copy with no record (made before this rule) keeps the length test.
    /// </summary>
    private static bool IsStale(string source, string target)
    {
        if (!System.IO.File.Exists(target))
            return true;
        var marker = SeedMarker(target);
        if (System.IO.File.Exists(marker))
            return System.IO.File.ReadAllText(marker) != SeedStamp(source);
        return new System.IO.FileInfo(target).Length != new System.IO.FileInfo(source).Length;
    }

    private static string SeedMarker(string target) => target + ".seed";

    private static string SeedStamp(string source)
    {
        var info = new System.IO.FileInfo(source);
        return info.Length + ":" + info.LastWriteTimeUtc.Ticks;
    }

    /// <summary>
    /// The GameData folder a mod DLL is read from when only the stock GameData is known: the corpus's GameData when it is not the protected one, else
    /// a copy of its entries in the run's overlay (the DLLs' writes beside them then stay out of the corpus). Null when <paramref name="gameData"/> is null.
    /// </summary>
    public static string? ReadGameData(string? gameData)
    {
        if (gameData is null || !System.IO.Directory.Exists(gameData))
            return gameData;
        var install = System.IO.Path.GetDirectoryName(Full(gameData));
        if (install is null || !IsProtected(install))
            return gameData;
        var names = System.IO.Directory.GetFileSystemEntries(gameData).Select(System.IO.Path.GetFileName).Where(n => n is not null).Select(n => n!);
        return System.IO.Path.Combine(Seed(install, names), "GameData");
    }

    /// <summary>
    /// Copies the non-content files of each named folder (a folder under the corpus's GameData, or a top-level file) into the overlay, and
    /// <c>Physics.cfg</c> and <c>Squad/Resources</c>, once per process per name. Returns the overlay root.
    /// </summary>
    public static string Seed(string corpusRoot, System.Collections.Generic.IEnumerable<string> folders)
    {
        var overlay = Overlay(corpusRoot);
        var corpusGameData = System.IO.Path.Combine(corpusRoot, "GameData");
        var overlayGameData = System.IO.Path.Combine(overlay, "GameData");
        lock (Gate)
        {
            foreach (var name in System.Linq.Enumerable.Append(folders, System.IO.Path.Combine("Squad", "Resources")))
            {
                // Per overlay, not per name: the same folder name of another corpus goes to that corpus's own overlay.
                if (!Seeded.Add(overlay + "|" + name))
                    continue;
                var src = System.IO.Path.Combine(corpusGameData, name);
                var dst = System.IO.Path.Combine(overlayGameData, name);
                if (System.IO.File.Exists(src))
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dst)!);
                    CopyIfNewer(src, dst);
                }
                else
                {
                    CopyTree(src, dst);
                }
            }
            var physics = System.IO.Path.Combine(corpusRoot, "Physics.cfg");
            if (System.IO.File.Exists(physics) && Seeded.Add(overlay + "|Physics.cfg"))
                CopyIfNewer(physics, System.IO.Path.Combine(overlay, "Physics.cfg"));
        }
        return overlay;
    }

    /// <summary>
    /// Plan 2024: a corpus file goes into the overlay when the overlay has none or the corpus copy is newer. The overlay outlives a run now (a head's
    /// <c>-saves</c> with <c>-mod-overlay</c>), so a mod's settings written there are kept on the next start instead of being copied over again. The copy
    /// takes the corpus file's write time, so a mod's own later write is what makes the overlay copy newer.
    /// </summary>
    private static void CopyIfNewer(string src, string dst)
    {
        if (System.IO.File.Exists(dst) && System.IO.File.GetLastWriteTimeUtc(dst) >= System.IO.File.GetLastWriteTimeUtc(src))
            return;
        System.IO.File.Copy(src, dst, overwrite: true);
        System.IO.File.SetLastWriteTimeUtc(dst, System.IO.File.GetLastWriteTimeUtc(src));
    }

    private static void CopyTree(string from, string to)
    {
        if (!System.IO.Directory.Exists(from))
            return;
        System.IO.Directory.CreateDirectory(to);
        foreach (var file in System.IO.Directory.GetFiles(from))
            if (!System.Linq.Enumerable.Contains(ContentOnly, System.IO.Path.GetExtension(file), System.StringComparer.OrdinalIgnoreCase))
                CopyIfNewer(file, System.IO.Path.Combine(to, System.IO.Path.GetFileName(file)));
        foreach (var dir in System.IO.Directory.GetDirectories(from))
            CopyTree(dir, System.IO.Path.Combine(to, System.IO.Path.GetFileName(dir)));
    }

    private static string Full(string path) => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
}
