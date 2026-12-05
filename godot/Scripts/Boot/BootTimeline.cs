// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Diagnostics;
using Godot;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2174: one log line for each stretch of the start-up (<c>[Periapsis.Godot] boot: &lt;step&gt; at N ms (process age M ms)</c>), so a log from a cold first start says where the time before
/// the first frame and the menu went. N counts from the engine's own clock; the process age counts from the operating system's start of the process, so the time before the engine's clock
/// exists (the runtime and the first read of the build's files) is in it. Cheap enough to stay on.
/// </summary>
public static class BootTimeline
{
    /// <summary>Prints the line for <paramref name="step"/> now (callable from any thread).</summary>
    public static void Mark(string step)
    {
        string age;
        try
        {
            age = ((long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            age = "?";
        }
        GD.Print($"[Periapsis.Godot] boot: {step} at {Time.GetTicksMsec()} ms (process age {age} ms)");
    }
}
