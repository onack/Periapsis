// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 444: one install elevation catalogue for the whole test process. Loading it decodes every body's height
/// and biome map (hundreds of MB); about fifty tests used to load their own copy, which cost minutes of wall
/// time and held several GB in the test host. The catalogue is read-only after loading, so sharing is safe.
/// </summary>
internal static class SharedElevation
{
    private static readonly object Gate = new();
    private static string? _root;
    private static BootstrapData? _data;
    private static string? _dataRoot;

    /// <summary>
    /// The install-wide reads (part catalogue, densities, physics, drag cubes, localization, definitions) for
    /// <paramref name="root"/>, read once and shared by every session after. Plan 2218: read the way a head preloads them (parallel), which
    /// also reads the part models' ladder boxes, hatches and RCS directions once; a serial read leaves those to every session, 1.5 s each.
    /// </summary>
    public static BootstrapData Data(string root)
    {
        lock (Gate)
        {
            if (_data is null || !string.Equals(_dataRoot, root, StringComparison.Ordinal))
            {
                _data = BootstrapData.Fresh(root, parallel: true);
                _dataRoot = root;
            }
            return _data;
        }
    }

    private static BodyElevationCatalog? _catalogue;

    /// <summary>The catalogue for <paramref name="root"/>, loaded on first use and reused after.</summary>
    public static BodyElevationCatalog? Get(string root)
    {
        lock (Gate)
        {
            if (_catalogue is null || !string.Equals(_root, root, StringComparison.Ordinal))
            {
                _catalogue = BodyElevationCatalog.Load(root);
                _root = root;
            }
            return _catalogue;
        }
    }
}
