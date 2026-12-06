// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Diagnostics;
using System.IO;
using Godot;
using Periapsis.Sim.Updates;

namespace Periapsis.GodotHead.Updates;

/// <summary>
/// The game's own executable in its apply mode (plan 718, owner's choice): a copy of the running build, started headless as <c>--headless -- --apply-update &lt;request file&gt;</c> from outside the
/// install folder. It waits for the game to exit, swaps the builds, starts the new one and watches it start (<see cref="UpdateApplier"/>). It opens no window and loads nothing else.
/// </summary>
public static class UpdateApplyMode
{
    public const string Argument = "--apply-update";

    /// <summary>When the user arguments ask for the apply mode, does the work and returns true with the process exit code.</summary>
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        var i = Array.FindIndex(args, a => string.Equals(a, Argument, StringComparison.Ordinal));
        if (i < 0)
            return false;
        var requestFile = i + 1 < args.Length ? args[i + 1] : "";
        var request = File.Exists(requestFile) ? UpdateApplyRequest.Load(requestFile) : null;
        if (request is null || string.IsNullOrEmpty(request.InstallUnit) || string.IsNullOrEmpty(request.NewUnit))
        {
            GD.PushError("[Periapsis.Godot] apply-update: no usable request at '" + requestFile + "'");
            exitCode = 2;
            return true;
        }
        try
        {
            var result = UpdateApplier.Apply(request, Launch, log: text => GD.Print("[Periapsis.Godot] apply-update: " + text));
            GD.Print("[Periapsis.Godot] apply-update: " + result.Result + ": " + result.Message);
            exitCode = result.Result == UpdateResult.Failed ? 1 : 0;
        }
        catch (Exception ex)
        {
            // Plan 2175: whatever went wrong, the player's game is started again.
            GD.PushError("[Periapsis.Godot] apply-update: unexpected " + ex);
            exitCode = 1;
            var exe = UpdateInstaller.FindExecutable(request.InstallUnit, request.Platform);
            if (exe is not null)
                Launch(exe);
        }
        return true;
    }

    private static Process? Launch(string executable)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable)! });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            GD.PushError("[Periapsis.Godot] apply-update: could not start " + executable + ": " + ex.Message);
            return null;
        }
    }
}
