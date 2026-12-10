// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2274: what the native host must set up once, before any mod's code runs. The mods are compiled for the original engine's runtime, which had the
/// legacy code pages built in. .NET 8 has them only through the code-pages provider, so a mod that asks for code page 437 (a ZipStorer copy names it in a
/// static field) failed its type initialiser with "No data is available for encoding 437". The provider is part of the shared framework
/// (System.Text.Encoding.CodePages, .NET Core 3.0 and later): registering it needs no package.
/// </summary>
public static class NativeHostStartup
{
    private static readonly object Gate = new();
    private static bool _encodingsRegistered;

    /// <summary>Registers the code-page encodings once per process. Safe to call from every entry point (the provider's constructor and the install call).</summary>
    public static void Begin()
    {
        lock (Gate)
        {
            if (_encodingsRegistered)
                return;
            Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            _encodingsRegistered = true;
        }
    }
}
