// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Craft;

/// <summary>The building a craft file belongs to: the vehicle assembly building (pad launches) or the spaceplane hangar (runway launches).</summary>
public enum CraftFacility
{
    /// <summary>The <c>Ships/VAB</c> folder.</summary>
    Vab,

    /// <summary>The <c>Ships/SPH</c> folder.</summary>
    Sph,
}

/// <summary>Where a craft file lives: the active game's own folder, or the reference install's stock craft.</summary>
public enum CraftSource
{
    /// <summary>The active game's <c>Ships/</c> folder (what the player built or saved).</summary>
    Game,

    /// <summary>The reference install's <c>Ships/</c> folder (the stock craft).</summary>
    Install,
}

/// <summary>One craft the picker offers.</summary>
/// <param name="Name">The file name without the extension.</param>
/// <param name="Path">The absolute (or as-given) file path.</param>
/// <param name="Source">Whether it is the game's or the install's.</param>
/// <param name="Facility">The building folder it was found in.</param>
/// <param name="LastWriteUtc">The file's last write time (UTC).</param>
public sealed record CraftListEntry(string Name, string Path, CraftSource Source, CraftFacility Facility, DateTime LastWriteUtc)
{
    /// <summary>
    /// Plan 2286: the parts the craft names that are not installed (the head fills it from the part catalogue). A craft with any cannot be loaded or launched; the list marks it.
    /// Empty when all its parts exist, or when the head has not checked it.
    /// </summary>
    public IReadOnlyList<string> MissingParts { get; init; } = Array.Empty<string>();

    /// <summary>Plan 649: where this craft's thumbnail picture is (it may not exist), see <see cref="CraftThumbnails"/>.</summary>
    public string? ThumbnailPath => CraftThumbnails.PathFor(Path);
}

/// <summary>The four folders a craft list is read from. Any of them may be null or missing: it then holds nothing.</summary>
/// <param name="GameVab">The active game's <c>Ships/VAB</c>.</param>
/// <param name="GameSph">The active game's <c>Ships/SPH</c>.</param>
/// <param name="InstallVab">The install's <c>Ships/VAB</c>.</param>
/// <param name="InstallSph">The install's <c>Ships/SPH</c>.</param>
public sealed record CraftFolders(string? GameVab, string? GameSph, string? InstallVab, string? InstallSph)
{
    /// <summary>The folders of a game and an install, by the standard layout (<c>&lt;root&gt;/Ships/VAB</c> and <c>SPH</c>). Either root may be null.</summary>
    public static CraftFolders FromRoots(string? gameRoot, string? installRoot) => new(
        gameRoot is null ? null : System.IO.Path.Combine(gameRoot, "Ships", "VAB"),
        gameRoot is null ? null : System.IO.Path.Combine(gameRoot, "Ships", "SPH"),
        installRoot is null ? null : System.IO.Path.Combine(installRoot, "Ships", "VAB"),
        installRoot is null ? null : System.IO.Path.Combine(installRoot, "Ships", "SPH"));
}

/// <summary>
/// Which craft the craft picker lists, and in what order (plan 273). One rule for every head: the game's own craft first, newest first (what the player
/// just saved is at the top), then the install's stock craft by name; within each source the vehicle assembly building before the spaceplane hangar.
/// A craft the install also carries under the same name in the same building is shown once, the game's copy winning. Only <c>*.craft</c> files count.
/// </summary>
public static class CraftList
{
    /// <summary>The composed list: every craft of all four folders, de-duplicated, in the rule's order.</summary>
    public static IReadOnlyList<CraftListEntry> Compose(CraftFolders folders)
    {
        Guard.ThrowIfNull(folders);
        var game = new List<CraftListEntry>();
        game.AddRange(Read(folders.GameVab, CraftSource.Game, CraftFacility.Vab));
        game.AddRange(Read(folders.GameSph, CraftSource.Game, CraftFacility.Sph));
        var install = new List<CraftListEntry>();
        install.AddRange(Read(folders.InstallVab, CraftSource.Install, CraftFacility.Vab));
        install.AddRange(Read(folders.InstallSph, CraftSource.Install, CraftFacility.Sph));

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<CraftListEntry>();
        // Game craft: building order, then newest first (name breaks a tie, so the order is deterministic).
        foreach (var entry in game
                     .OrderBy(e => e.Facility)
                     .ThenByDescending(e => e.LastWriteUtc)
                     .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (taken.Add(Key(entry)))
                result.Add(entry);
        }
        foreach (var entry in install
                     .OrderBy(e => e.Facility)
                     .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (taken.Add(Key(entry)))
                result.Add(entry);
        }
        return result;
    }

    /// <summary>The entries of one building, in list order (the pad's picker shows the vehicle assembly building's craft, the runway's the hangar's).</summary>
    public static IReadOnlyList<CraftListEntry> ForFacility(IReadOnlyList<CraftListEntry> list, CraftFacility facility)
    {
        Guard.ThrowIfNull(list);
        var result = new List<CraftListEntry>();
        foreach (var entry in list)
        {
            if (entry.Facility == facility)
                result.Add(entry);
        }
        return result;
    }

    private static string Key(CraftListEntry entry) => (int)entry.Facility + "/" + entry.Name;

    private static IEnumerable<CraftListEntry> Read(string? folder, CraftSource source, CraftFacility facility)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            yield break;
        foreach (var file in Directory.GetFiles(folder, "*.craft"))
        {
            yield return new CraftListEntry(
                System.IO.Path.GetFileNameWithoutExtension(file), file, source, facility, File.GetLastWriteTimeUtc(file));
        }
    }
}
