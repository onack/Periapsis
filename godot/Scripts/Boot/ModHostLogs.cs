// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Godot;
using Periapsis.ModHost.Native;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2312: the native host's log lines go to the head's log. The provider is made at the start menu (so the New Game page can show the mods' settings
/// the first time), and the flight takes the same provider; both places attach the same lines.
/// </summary>
internal static class ModHostLogs
{
    public static void Attach(NativeModuleProvider provider)
    {
        provider.Log = (kind, text) =>
        {
            if (kind is "Exception" or "Error") GD.PushWarning("[modhost-native] " + (provider.LogLineIsFirstOfGroup ? text : text.Split('\n')[0])); // plan 1638: the whole trace of each type and site's first
            else if (kind is "Info" && NativeModuleProvider.ModInfoLines) GD.Print("[modhost-native] " + text); // plan 1815
            // Plan 2237: the camera diagnostic (PERIAPSIS_CAMERA_DIAG=1) is an Info line that the option above drops; it is printed on its own.
            else if (kind is "Info" && text.StartsWith("[camera-diag]", System.StringComparison.Ordinal)) GD.Print("[modhost-native] " + text);
        };
    }
}
