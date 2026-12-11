// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Periapsis.Data.Parts;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2299: which save points are invalid games (a vessel with a part the install does not hold), for the load lists and Continue. Owner decision,
/// 2026-12-11: "If parts are missing from a vessel/game, mark it as invalid."
/// <para>
/// The answers come from <see cref="SaveMissingPartsCache"/> (per file, by its time and length) against <see cref="Catalogue"/>, the install's parts (null until
/// they are read: then nothing is marked). A list draws with <see cref="MissingFor"/>, which never parses a save on the calling thread: an answer that is not
/// known yet is computed on a worker, and <see cref="Settled"/> is raised (on that worker) when it is there, so the list is drawn again. A load refuses with
/// <see cref="MissingForNow"/>, which does parse when it has to (a player's press, once).
/// </para>
/// </summary>
public sealed class SaveValidity
{
    private readonly SaveMissingPartsCache _cache = new();
    private readonly ConcurrentDictionary<string, byte> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, bool>? _modsAsLoaded;

    /// <param name="modsAsLoaded">
    /// The check of a game's mod list against the mods loaded now (<c>slug</c> to true when the game's mods are the loaded ones, or it has no list). A game
    /// whose mods differ is not judged: a load asks for its mods first (plan 1449), and its parts may come with them. Null judges every game.
    /// </param>
    public SaveValidity(Func<string, bool>? modsAsLoaded = null)
    {
        _modsAsLoaded = modsAsLoaded;
    }

    /// <summary>The install's parts the saves are checked against, or null while they are not read.</summary>
    public PartCatalogue? Catalogue { get; set; }

    /// <summary>Raised on a worker thread when a background check has an answer (a list is to be drawn again; the head marshals it to the main thread).</summary>
    public event Action? Settled;

    /// <summary>The background checks still running (a harness figure).</summary>
    public int Pending => _pending.Count;

    /// <summary>
    /// The part names the save file <paramref name="sfsPath"/> of the game <paramref name="slug"/> holds that the install does not; empty when it is valid. Never
    /// parses on the calling thread: an unknown answer is computed in the background (<see cref="Settled"/>) and counts as valid until then.
    /// </summary>
    public IReadOnlyList<string> MissingFor(string sfsPath, string slug)
    {
        if (Catalogue is not { } catalogue || string.IsNullOrEmpty(sfsPath) || !ModsJudged(slug))
            return Array.Empty<string>();
        if (_cache.TryKnown(sfsPath, catalogue, out var known))
            return known;
        if (_pending.TryAdd(sfsPath, 0))
        {
            Task.Run(() =>
            {
                try
                {
                    _cache.MissingPartsOf(sfsPath, catalogue);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A save that cannot be read now is not judged; loading it reports the read error.
                }
                finally
                {
                    _pending.TryRemove(sfsPath, out _);
                }
                Settled?.Invoke();
            });
        }
        return Array.Empty<string>();
    }

    /// <summary>The missing part names of the save named <paramref name="name"/> in the game <paramref name="slug"/> of <paramref name="folder"/> (see <see cref="MissingFor(string, string)"/>).</summary>
    public IReadOnlyList<string> MissingFor(GameFolder folder, string slug, string name) =>
        MissingFor(Path.Combine(folder.GameDirectoryPath(slug), name + ".sfs"), slug);

    /// <summary>
    /// The same answer as <see cref="MissingFor(string, string)"/>, computed now on the calling thread when it is not known yet. For a load, which must refuse a save
    /// with a missing part whatever the list showed.
    /// </summary>
    public IReadOnlyList<string> MissingForNow(string sfsPath, string slug)
    {
        if (Catalogue is not { } catalogue || string.IsNullOrEmpty(sfsPath) || !ModsJudged(slug))
            return Array.Empty<string>();
        try
        {
            return _cache.MissingPartsOf(sfsPath, catalogue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary><see cref="MissingForNow(string, string)"/> for the save named <paramref name="name"/> in the game <paramref name="slug"/> of <paramref name="folder"/>.</summary>
    public IReadOnlyList<string> MissingForNow(GameFolder folder, string slug, string name) =>
        MissingForNow(Path.Combine(folder.GameDirectoryPath(slug), name + ".sfs"), slug);

    private bool ModsJudged(string slug) => _modsAsLoaded is null || _modsAsLoaded(slug);
}
