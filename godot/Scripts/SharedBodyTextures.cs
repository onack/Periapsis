// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Threading.Tasks;
using Periapsis.Data.Scene;

namespace Periapsis.GodotHead;

/// <summary>
/// The index of the install's textures (<see cref="BodyTextureCatalog"/>: name, size, format and file of each one, 2,200 of them) built once per process on a thread of its own (plan 420). Every
/// <see cref="BodyNodes"/> used to scan the install's asset files for it on the main thread the first time it needed a colour map, 200 to 300 ms, once for the menu's planet and again for the flight's
/// bodies. The index is read-only after it is built (a texture's pixels are read from its file per call), so one serves them all; <see cref="Preload"/> at the start menu builds it while the player
/// picks a game.
/// </summary>
public static class SharedBodyTextures
{
    private static readonly object Gate = new();
    private static string? _directory;
    private static Task<BodyTextureCatalog?>? _task;

    /// <summary>Starts building the index of <paramref name="kspDataDirectory"/> unless it is built or being built.</summary>
    public static void Preload(string kspDataDirectory)
    {
        lock (Gate)
        {
            if (_task is not null && string.Equals(_directory, kspDataDirectory, StringComparison.OrdinalIgnoreCase))
                return;
            _directory = kspDataDirectory;
            _task = Task.Factory.StartNew(() =>
            {
                try
                {
                    return BodyTextureCatalog.Build(kspDataDirectory);
                }
                catch (Exception)
                {
                    return null;
                }
            }, TaskCreationOptions.LongRunning);
        }
    }

    /// <summary>Plan 2256: true while the index is still being built (the menu's loading spinner reads it).</summary>
    public static bool Running
    {
        get
        {
            lock (Gate)
                return _task is { IsCompleted: false };
        }
    }

    /// <summary>The index, waiting for the build when it is still running. Null when it could not be built.</summary>
    public static BodyTextureCatalog? Get(string kspDataDirectory)
    {
        Preload(kspDataDirectory);
        Task<BodyTextureCatalog?> task;
        lock (Gate)
            task = _task!;
        return task.GetAwaiter().GetResult();
    }
}
