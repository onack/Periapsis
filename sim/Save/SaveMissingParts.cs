// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Concurrent;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Save;

/// <summary>
/// Plan 2299: the part names a save point holds that the install does not (a vessel with a part the catalogue lacks). Owner decision, 2026-12-11: "If parts
/// are missing from a vessel/game, mark it as invalid." A save point with any such part is an invalid game: the load lists mark it, grey it out and refuse
/// to load it, and Continue does not pick it. The names are the ones <see cref="CraftMissingParts.NamesMissing"/> gives for a loaded save, so the list and
/// the load refuse the same parts.
/// </summary>
public static class SaveMissingParts
{
    /// <summary>
    /// The distinct part names of the vessels in the save text <paramref name="sfsText"/> that <paramref name="catalogue"/> does not hold, in ordinal order;
    /// empty when every part exists. A save text that cannot be read is not reported here: it is not a missing part, and loading it says why it fails.
    /// </summary>
    public static IReadOnlyList<string> NamesMissing(string sfsText, PartCatalogue catalogue)
    {
        Guard.ThrowIfNull(catalogue);
        if (string.IsNullOrEmpty(sfsText))
            return Array.Empty<string>();
        IReadOnlyList<FlightVesselSnapshot> vessels;
        try
        {
            vessels = FlightSave.FindVessels(sfsText);
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
        var names = vessels.SelectMany(v => v.AssemblyParts).Select(p => p.PartName);
        return CraftMissingParts.NamesMissing(names, catalogue);
    }
}

/// <summary>
/// Plan 2299: <see cref="SaveMissingParts.NamesMissing"/> per save file, kept by path and by the file's write time and length, so a list that is drawn
/// again (every visit to the Load page, every frame of a menu that rebuilds it) does not parse a save twice. The entry is also tied to the catalogue it was
/// read against: another catalogue (the same saves after a mod was installed) is read again. Safe to call from several threads.
/// </summary>
public sealed class SaveMissingPartsCache
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Entry(DateTime WriteUtc, long Length, PartCatalogue Catalogue, IReadOnlyList<string> Missing);

    /// <summary>Number of save files the cache holds an answer for (a test and a harness figure).</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// The missing part names of the save file <paramref name="sfsPath"/> against <paramref name="catalogue"/>; empty when the file does not exist or holds
    /// no missing part. The file's time and length are read before its text, so a save written while it is read is read again next time.
    /// </summary>
    public IReadOnlyList<string> MissingPartsOf(string sfsPath, PartCatalogue catalogue)
    {
        Guard.ThrowIfNull(catalogue);
        if (TryKnown(sfsPath, catalogue, out var known))
            return known;
        // The time and length are read before the text: a write during the read leaves an older stamp, so the next call reads the file again.
        var info = new FileInfo(sfsPath);
        var write = info.LastWriteTimeUtc;
        var length = info.Length;
        var missing = SaveMissingParts.NamesMissing(File.ReadAllText(sfsPath), catalogue);
        _entries[sfsPath] = new Entry(write, length, catalogue, missing);
        return missing;
    }

    /// <summary>
    /// Plan 2299: the answer already held for <paramref name="sfsPath"/> against <paramref name="catalogue"/>, when the file has not changed since (only a file's
    /// time and length are read, never its text). True when there is one; a file that does not exist is known to have no missing part.
    /// </summary>
    public bool TryKnown(string sfsPath, PartCatalogue catalogue, out IReadOnlyList<string> missing)
    {
        Guard.ThrowIfNull(catalogue);
        var info = new FileInfo(sfsPath);
        if (!info.Exists)
        {
            _entries.TryRemove(sfsPath, out _);
            missing = Array.Empty<string>();
            return true;
        }
        if (_entries.TryGetValue(sfsPath, out var known) && known.WriteUtc == info.LastWriteTimeUtc && known.Length == info.Length && ReferenceEquals(known.Catalogue, catalogue))
        {
            missing = known.Missing;
            return true;
        }
        missing = Array.Empty<string>();
        return false;
    }

    /// <summary>Forgets every answer (a test; the head never needs it, the file times say when an answer is stale).</summary>
    public void Clear() => _entries.Clear();
}
