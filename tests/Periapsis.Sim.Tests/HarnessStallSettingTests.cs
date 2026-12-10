// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Diagnostics;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1924: the editor harness stall limit comes from <c>-harness-stall</c>, then <c>PERIAPSIS_HARNESS_STALL_S</c>, then 90 s.</summary>
public sealed class HarnessStallSettingTests
{
    [Fact]
    public void ArgumentWinsOverEnvironment()
    {
        Assert.Equal(300.0, HarnessStallSetting.Resolve(new[] { "-harness-stall", "300" }, "120"), 9);
    }

    [Fact]
    public void EnvironmentUsedWhenNoArgument_and_a_bad_argument_falls_back_to_it()
    {
        Assert.Equal(240.5, HarnessStallSetting.Resolve(new[] { "-mods", "a,b" }, "240.5"), 9);
        Assert.Equal(120.0, HarnessStallSetting.Resolve(new[] { "-harness-stall", "x" }, "120"), 9);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void UnusableValuesFallThrough(string value)
    {
        Assert.Equal(90.0, HarnessStallSetting.Resolve(new[] { "-harness-stall", value }, value), 9);
    }

    [Fact]
    public void ArgumentNameIsCaseInsensitiveAndNeedsAValue()
    {
        Assert.Equal(300.0, HarnessStallSetting.Resolve(new[] { "-HARNESS-STALL", "300" }, null), 9);
        Assert.Equal(90.0, HarnessStallSetting.Resolve(new[] { "-harness-stall" }, null), 9);
        Assert.Equal(90.0, HarnessStallSetting.Resolve(new[] { "-harness", "editor" }, null), 9); // the default when nothing is set
    }
}
