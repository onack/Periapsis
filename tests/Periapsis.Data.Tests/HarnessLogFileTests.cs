// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.Data.Content;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1793: a harness run's log goes to the run's own folder through the engine's --log-file argument, never the shared one.</summary>
public class HarnessLogFileTests
{
    [Fact]
    public void Engine_log_file_is_the_argument_after_log_file_and_null_when_absent_or_empty()
    {
        Assert.Equal("C:/out/godot.log", BootRouting.EngineLogFile(new[] { "--path", "godot", "--log-file", "C:/out/godot.log" }));
        Assert.Equal("C:/out/godot.log", BootRouting.EngineLogFile(new[] { "--LOG-FILE", "C:/out/godot.log", "--path", "godot" }));
        Assert.Null(BootRouting.EngineLogFile(new[] { "--path", "godot" }));
        Assert.Null(BootRouting.EngineLogFile(new[] { "--log-file" }));
        Assert.Null(BootRouting.EngineLogFile(new[] { "--log-file", "" }));

        // A harness run without the engine's log-file argument is refused; one with it, or a non-harness run, is not.
        Assert.True(BootRouting.HarnessWithoutLogFile(new[] { "--path", "godot" }, new[] { "-harness", "selftest" }));
        Assert.False(BootRouting.HarnessWithoutLogFile(new[] { "--path", "godot", "--log-file", "C:/out/godot.log" }, new[] { "-harness", "selftest" }));
        Assert.False(BootRouting.HarnessWithoutLogFile(new[] { "--path", "godot" }, new[] { "-install", "C:/KSP" }));
        Assert.False(BootRouting.HarnessWithoutLogFile(new[] { "--path", "godot" }, Array.Empty<string>()));
    }
}
