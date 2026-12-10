// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2008: which mod folders reference which. A folder depends on another folder when one of its DLLs references an assembly the other folder defines;
/// the load order keeps a dependent after its library (the resolver) and the native loader sorts a folder's DLLs the same way.
/// </summary>
public static class ModDependencies
{
    /// <summary>The assembly name a DLL defines and the assembly names it references, from its metadata (null name when unreadable or not an assembly).</summary>
    public static ModDependencyOrder.Item ItemOf(string path)
    {
        // Memoised by path, size and write time: the first read of a never-scanned file costs 5 to 50 ms (anti-virus on access), the boot reads every installed mod's DLLs, and the loader reads them again.
        long size = -1, ticks = -1;
        try
        {
            var info = new FileInfo(path);
            if (info.Exists)
            {
                size = info.Length;
                ticks = info.LastWriteTimeUtc.Ticks;
            }
        }
        catch (Exception)
        {
            // unreadable: ReadItem reports it as before
        }
        if (size >= 0 && Memo.TryGetValue(path, out var kept) && kept.Size == size && kept.Ticks == ticks)
            return kept.Item;
        var item = ReadItem(path);
        if (size >= 0)
        {
            Memo[path] = (size, ticks, item);
            Interlocked.Exchange(ref _dirty, 1);
        }
        return item;
    }

    /// <summary>Called by <see cref="Read"/> with (DLLs done, DLLs in all), from any thread; the boot screen's bar reads it.</summary>
    public static Action<int, int>? Progress { get; set; }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Size, long Ticks, ModDependencyOrder.Item Item)> Memo = new(StringComparer.OrdinalIgnoreCase);
    private static int _dirty;
    private static string? _cacheFile;

    /// <summary>How many DLLs <see cref="ItemOf"/> actually opened (not answered from the memo) in this process; a test reads it.</summary>
    public static int HeadersRead => Volatile.Read(ref _headersRead);

    private static int _headersRead;

    /// <summary>
    /// Names a file that keeps the memo between starts (one line a DLL: path, size, write time, assembly name, references). Loads it now; a missing or damaged file is ignored.
    /// <see cref="Read"/> writes it back when it read a header that the file did not hold.
    /// </summary>
    public static void UseCacheFile(string? path)
    {
        _cacheFile = path;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                var f = line.Split('\t');
                if (f.Length != 5 || !long.TryParse(f[1], out var size) || !long.TryParse(f[2], out var ticks))
                    continue;
                var refs = f[4].Length == 0 ? new List<string>() : f[4].Split(';').ToList();
                Memo[f[0]] = (size, ticks, new ModDependencyOrder.Item(f[0], f[3].Length == 0 ? null : f[3], refs));
            }
        }
        catch (Exception)
        {
            // a damaged cache is read again from the DLLs
        }
    }

    /// <summary>Forgets what the memo holds (a test).</summary>
    public static void ResetMemo()
    {
        Memo.Clear();
        _cacheFile = null;
        Interlocked.Exchange(ref _dirty, 0);
    }

    private static void SaveCache()
    {
        if (string.IsNullOrEmpty(_cacheFile) || Interlocked.Exchange(ref _dirty, 0) == 0)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_cacheFile))!);
            // A temp name of its own per write: two writers (two starts, or two tests) never share one file.
            var temp = _cacheFile + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                File.WriteAllLines(temp, Memo.Select(p => string.Join('\t', p.Key, p.Value.Size, p.Value.Ticks, p.Value.Item.Assembly ?? "", string.Join(';', p.Value.Item.References))));
                // The replace is refused while a reader holds the old file open (a start reading it): wait a little and try again.
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        File.Move(temp, _cacheFile, true);
                        break;
                    }
                    catch (IOException) when (attempt < 5)
                    {
                        Thread.Sleep(20 * attempt);
                    }
                }
            }
            finally
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                    // moved already, or still held: the next start overwrites nothing of it
                }
            }
        }
        catch (Exception)
        {
            // the cache is only a speed-up
        }
    }

    private static ModDependencyOrder.Item ReadItem(string path)
    {
        Interlocked.Increment(ref _headersRead);
        string? name = null;
        var references = new List<string>();
        try
        {
            using var pe = new PEReader(File.OpenRead(path));
            if (pe.HasMetadata)
            {
                var md = PEReaderExtensions.GetMetadataReader(pe);
                if (md.IsAssembly)
                    name = md.GetString(md.GetAssemblyDefinition().Name);
                foreach (var h in md.AssemblyReferences)
                    references.Add(md.GetString(md.GetAssemblyReference(h).Name));
            }
        }
        catch (Exception)
        {
            // unreadable: the load reports it
        }
        return new ModDependencyOrder.Item(path, name, references);
    }

    /// <summary>
    /// For each folder of <paramref name="folders"/> (a folder under <paramref name="gameData"/>, or a DLL file directly in it): the other folders of the list it
    /// needs, in list order; and the assembly names each folder defines (what a load-order rule may match by).
    /// </summary>
    public static (IReadOnlyDictionary<string, IReadOnlyList<string>> DependsOn, IReadOnlyDictionary<string, IReadOnlyList<string>> AssemblyNames)
        Read(string gameData, IReadOnlyList<string> folders)
    {
        var defines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var references = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        // The headers are read on every core (a never-scanned DLL costs tens of ms of anti-virus latency, which overlaps across threads); the resolution below stays in folder order.
        var dllsOf = folders.ToDictionary(f => f, f => NativeModLoader.PluginDlls(gameData, f), StringComparer.OrdinalIgnoreCase);
        var all = dllsOf.Values.SelectMany(d => d).ToList();
        Progress?.Invoke(0, all.Count);
        var done = 0;
        Parallel.ForEach(all, dll =>
        {
            ItemOf(dll);
            Progress?.Invoke(Interlocked.Increment(ref done), all.Count);
        });
        SaveCache();
        foreach (var folder in folders)
        {
            defines[folder] = new List<string>();
            references[folder] = new List<string>();
            foreach (var dll in dllsOf[folder])
            {
                var item = ItemOf(dll);
                if (item.Assembly is { } own)
                    defines[folder].Add(own);
                references[folder].AddRange(item.References);
            }
        }

        var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            foreach (var name in defines[folder])
                owner.TryAdd(name, folder);
        }

        var dependsOn = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            var needs = references[folder]
                .Where(r => owner.TryGetValue(r, out var o) && !string.Equals(o, folder, StringComparison.OrdinalIgnoreCase))
                .Select(r => owner[r])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            dependsOn[folder] = needs;
        }
        var names = defines.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.OrdinalIgnoreCase);
        return (dependsOn, names);
    }
}
