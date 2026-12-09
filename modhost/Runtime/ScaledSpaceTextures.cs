// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Periapsis.Data.Bundles;
using Periapsis.Data.Content;
using Periapsis.Data.Scene;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 1798: a stock body's scaled-space colour map, read from the install's texture catalogue (the name <see cref="BodyTextureNames"/> gives the body's
/// diffuse map), as a stand-in texture with pixels. A mod reads a body's map through the scaled renderer of the body (SCANsat's visual map:
/// "GetVisualMapTexturesForBody returned a null material"); the stand-in body had none. The map is the largest mip no wider than
/// <see cref="MaxWidth"/> (the colour maps of the head are 2048 wide too), so a 8192 x 4096 map decodes a sixteenth of its blocks. The catalogue index is
/// built on a worker once; a body's map is decoded once and kept.
/// </summary>
public static class ScaledSpaceTextures
{
    /// <summary>The widest level decoded (the head's colour maps are 2048 wide).</summary>
    public const int MaxWidth = 2048;

    private static readonly object Gate = new();
    private static string? _directory;
    private static Task<BodyTextureCatalog?>? _catalog;
    // Plan 1811: keyed by the install's data folder too, so a null made for one install (a plugin copy that holds no textures) is not handed to another.
    private static readonly Dictionary<(string Directory, string Body), Texture2D?> Made = new();

    /// <summary>
    /// Plan 2230: a body's map decode, by the same key as <see cref="Made"/>. The decode is the slow part (a BC7 map of 2048 x 1024 in software, 0.2 to 4.8 s a
    /// body); the texture itself is made on the calling thread.
    /// </summary>
    private static readonly Dictionary<(string Directory, string Body), MapDecode> Decoding = new();

    /// <summary>
    /// Plan 2230: one body's decode. It runs once: on the warm-up worker (in mod-start order) or on the calling thread, whichever claims it first. A caller
    /// that finds the worker has not reached its body decodes it itself, so a mod start never waits behind the queue for a map it could make.
    /// </summary>
    private sealed class MapDecode
    {
        public MapDecode(BodyTextureNameSet names) => Names = names;

        public BodyTextureNameSet Names { get; }

        private int _claimed;

        public TaskCompletionSource<ColourMap?> Done { get; } = new();

        /// <summary>Decodes the map here if nothing has claimed it yet; otherwise leaves it to the claimer.</summary>
        public void RunUnclaimed(string installRoot)
        {
            if (Interlocked.Exchange(ref _claimed, 1) != 0)
                return;
            try
            {
                Done.SetResult(DecodeMap(installRoot, Names.Diffuse));
            }
            catch (Exception e)
            {
                Done.SetException(e); // the same exception the caller sees, whichever thread made the decode
            }
        }
    }

    /// <summary>Starts the catalogue index for <paramref name="installRoot"/> on a worker (nothing when the install has no data folder).</summary>
    public static void Preload(string installRoot)
    {
        try
        {
            Catalog(installRoot);
        }
        catch (ArgumentException)
        {
            // An install root with no data folder: the bodies keep no scaled texture.
        }
    }

    /// <summary>
    /// Plan 2230: starts the decode of every stock body's colour map on workers, so that a mod's start (the mods' scaled renderers, one per body, on the main
    /// thread: 0.2 to 4.8 s each on the loading screen's frames) finds the pixels made. Called when the mod host is installed, which is before the loading
    /// screen's bootstrap; nothing is waited for here. A body with no map, or an install with no data folder, starts nothing.
    /// </summary>
    public static void WarmStockMaps(string installRoot)
    {
        try
        {
            var directory = InstallLayout.DataDirectory(installRoot);
            var queue = new List<MapDecode>();
            lock (Gate)
            {
                // One worker decodes them one after another, in the order the mods' starts ask for them: the decodes share the cores with the
                // loading screen's bootstrap, and 17 at once made each of them late for its body (a wait on the main thread).
                foreach (var body in StockBodyConfigGenerator.BodyIdByName.Keys)
                {
                    var key = (directory, body);
                    if (!StockBodyConfigGenerator.BodyIdByName.TryGetValue(body, out var id) || !BodyTextureNames.TryGet(id, out var names) || Made.ContainsKey(key) || Decoding.ContainsKey(key))
                        continue;
                    var decode = new MapDecode(names);
                    Decoding[key] = decode;
                    queue.Add(decode);
                }
            }
            if (queue.Count == 0)
                return;
            Task.Run(() =>
            {
                foreach (var decode in queue)
                    decode.RunUnclaimed(installRoot);
            });
        }
        catch (ArgumentException)
        {
            // An install root with no data folder: the bodies keep no scaled texture.
        }
    }

    /// <summary>Plan 2099: true when <see cref="For"/> would look for a colour map of that body in the install (the work is a decode of a large texture, not a lookup).</summary>
    public static bool Covers(string bodyName, string? installRoot) =>
        installRoot is not null && StockBodyConfigGenerator.BodyIdByName.TryGetValue(bodyName, out var id) && BodyTextureNames.TryGet(id, out _);

    /// <summary>The scaled-space colour map of a stock body (the first diffuse name the install has), or null (no name, no entry, or no pixels).</summary>
    public static Texture2D? For(string bodyName, string? installRoot)
    {
        if (installRoot is null || !StockBodyConfigGenerator.BodyIdByName.TryGetValue(bodyName, out var id) || !BodyTextureNames.TryGet(id, out _))
            return null;
        var key = (InstallLayout.DataDirectory(installRoot), bodyName);
        lock (Gate)
        {
            if (Made.TryGetValue(key, out var known))
                return known;
        }
        ColourMap? map = null;
        if (DecodeFor(key, bodyName) is { } decode)
        {
            decode.RunUnclaimed(installRoot);
            map = decode.Done.Task.GetAwaiter().GetResult();
        }
        Texture2D? made = null;
        if (map is { } decoded)
        {
            made = new Texture2D(decoded.Width, decoded.Height, TextureFormat.RGBA32, false) { name = decoded.Name };
            made.SetPixels32(decoded.Colours);
            made.Apply();
        }
        lock (Gate)
        {
            Made[key] = made;
            Decoding.Remove(key);
        }
        return made;
    }

    /// <summary>Plan 2230: a decoded colour map, not yet a texture (the pixels are read by the calling thread when it makes the texture).</summary>
    private sealed record ColourMap(Color32[] Colours, int Width, int Height, string Name);

    /// <summary>
    /// Plan 2230: the decode of a body's map, the one the warm-up made for it or a new one, or null when the body has no colour map name. The entry stays in
    /// <see cref="Decoding"/> until <see cref="For"/> makes the texture.
    /// </summary>
    private static MapDecode? DecodeFor((string Directory, string Body) key, string bodyName)
    {
        if (!StockBodyConfigGenerator.BodyIdByName.TryGetValue(bodyName, out var id) || !BodyTextureNames.TryGet(id, out var names))
            return null;
        lock (Gate)
        {
            if (Decoding.TryGetValue(key, out var known))
                return known;
            var decode = new MapDecode(names);
            Decoding[key] = decode;
            return decode;
        }
    }

    /// <summary>The first diffuse name the install has, decoded to Color32 (the form a Unity texture takes); null when none is, or the file cannot be read.</summary>
    private static ColourMap? DecodeMap(string installRoot, IReadOnlyList<string> diffuse)
    {
        try
        {
            var catalog = Catalog(installRoot).GetAwaiter().GetResult();
            foreach (var name in diffuse)
            {
                var entry = catalog?.FindFirst(name);
                if (entry is null || catalog is null || Level(catalog, entry) is not { } level)
                    continue;
                var colours = new Color32[level.Width * level.Height];
                for (var i = 0; i < colours.Length; i++)
                    colours[i] = new Color32(level.Rgba[4 * i], level.Rgba[4 * i + 1], level.Rgba[4 * i + 2], level.Rgba[4 * i + 3]);
                return new ColourMap(colours, level.Width, level.Height, name);
            }
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.IOException)
        {
            return null; // an unreadable install file: the body keeps no scaled texture
        }
    }

    private readonly record struct Decoded(byte[] Rgba, int Width, int Height);

    /// <summary>
    /// The largest mip no wider than <see cref="MaxWidth"/> as RGBA32 rows in the stored order (the order a Unity texture holds them in), or the base
    /// level when the mip chain is not where its format says, or null when the format does not decode.
    /// </summary>
    private static Decoded? Level(BodyTextureCatalog catalog, TextureEntry entry)
    {
        var raw = catalog.ReadPixelBytes(entry);
        if (raw is null)
            return null;
        var format = entry.TextureFormat;
        var level = 0;
        var mips = Math.Max(1, entry.MipCount);
        while (level + 1 < mips && (entry.Width >> level) > MaxWidth)
            level++;
        var offset = 0L;
        for (var i = 0; i < level; i++)
            offset += LevelBytes(format, Math.Max(1, entry.Width >> i), Math.Max(1, entry.Height >> i));
        var width = Math.Max(1, entry.Width >> level);
        var height = Math.Max(1, entry.Height >> level);
        var size = LevelBytes(format, width, height);
        if (size < 0 || offset + size > raw.Length)
        {
            level = 0;
            width = entry.Width;
            height = entry.Height;
            offset = 0;
            size = raw.Length;
        }
        var slice = new byte[size];
        Array.Copy(raw, offset, slice, 0, size);
        byte[]? rgba = format == UnityTextureFormat.BC7
            ? BlockDecoders.DecodeBC7(slice, width, height)
            : BundleTextures.Pixels(slice, width, height, format);
        return rgba is null ? null : new Decoded(rgba, width, height);
    }

    /// <summary>The bytes one level of a Unity texture takes in its format, or -1 for a format this reader does not size.</summary>
    private static long LevelBytes(int format, int width, int height)
    {
        long blocksWide = (width + 3) / 4, blocksHigh = (height + 3) / 4;
        return format switch
        {
            1 => (long)width * height,            // Alpha8
            3 => 3L * width * height,             // RGB24
            4 or 5 or 14 => 4L * width * height,  // RGBA32, ARGB32, BGRA32
            10 => 8 * blocksWide * blocksHigh,    // DXT1
            12 or 25 => 16 * blocksWide * blocksHigh, // DXT5, BC7
            _ => -1,
        };
    }

    private static Task<BodyTextureCatalog?> Catalog(string installRoot)
    {
        var directory = InstallLayout.DataDirectory(installRoot);
        lock (Gate)
        {
            if (_catalog is null || !string.Equals(_directory, directory, StringComparison.OrdinalIgnoreCase))
            {
                _directory = directory;
                _catalog = Task.Run(() =>
                {
                    try
                    {
                        return BodyTextureCatalog.Build(directory);
                    }
                    catch (Exception)
                    {
                        return null;
                    }
                });
            }
            return _catalog;
        }
    }
}
