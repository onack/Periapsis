// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Settings;

/// <summary>
/// The window-mode rule the head applies when the settings change (plan 2229). The settings' "windowed" mode means "not fullscreen", and a window the player
/// maximised with the window's own button is still windowed. Re-applying the settings (the map key does it, see <c>DisplayApplier.SetTemporalSuspended</c>)
/// must not restore such a window to its normal size.
/// </summary>
public static class WindowModeRules
{
    /// <summary>
    /// True when the window is maximised and the settings ask for the windowed mode: the head leaves the window maximised. A fullscreen or borderless choice is
    /// still applied, and a window that is not maximised is set as before.
    /// </summary>
    public static bool KeepsMaximised(bool isMaximised, int wantedWindowMode) =>
        isMaximised && wantedWindowMode == GodotGraphicsSettings.WindowModeWindowed;
}
