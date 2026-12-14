// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2313: the one per-process cache of install data the modhost tests share. It is keyed by the install root AND the mod set this process reads
/// (<see cref="ModSelection.Loaded"/>): a catalogue read under one mod set is not valid under another, and a test that sets the set through
/// <see cref="ModSelectionScope"/> must not hand its catalogue to a later test that reads a different one (plan 2000, plan 2312's NearFutureReactorTests).
/// A cache keyed by the root alone served the stale catalogue. Callers take the value they get back into a local at once; a parallel test class
/// can replace the slot at any moment, but the object a caller holds stays valid.
/// </summary>
internal static class InstallDataCache
{
    private static readonly object Gate = new();
    private static BootstrapData? _data;
    private static string? _key;

    /// <summary>The data read for <paramref name="root"/> under the mod set now loaded; <paramref name="read"/> reads it when the key differs.</summary>
    public static BootstrapData For(string root, Func<string, BootstrapData>? read = null)
    {
        var key = root + "|" + (ModSelection.Loaded?.ToText() ?? "*");
        lock (Gate)
        {
            if (_data is null || _key != key)
            {
                _data = read is null ? InstallData.Read(root) : read(root);
                _key = key;
            }
            return _data;
        }
    }

    private static Periapsis.Data.Scene.BodyElevationCatalog? _elevation;
    private static string? _elevationKey;

    /// <summary>
    /// Plan 2343: the height and biome maps for <paramref name="root"/> under the mod set now loaded, read once and shared (the request's
    /// <c>ElevationCatalog</c>, as the head shares its own). Each session read them again otherwise, and a mod's own static (its singleton, in a load
    /// context that is never unloaded) keeps a test's world and so its maps: about 190 MB a test in KasFromDllTests.
    /// </summary>
    public static Periapsis.Data.Scene.BodyElevationCatalog? ElevationFor(string root)
    {
        var key = root + "|" + (ModSelection.Loaded?.ToText() ?? "*");
        lock (Gate)
        {
            if (_elevationKey != key)
            {
                _elevation = Periapsis.Data.Scene.BodyElevationCatalog.Load(root);
                _elevationKey = key;
            }
            return _elevation;
        }
    }
}
