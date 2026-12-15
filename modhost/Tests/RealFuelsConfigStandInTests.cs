// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2367 slice C: the members RealFuels' engine configuration and ROUtils' curve loader read and call. Without <c>ModuleRCS.GetConsumedResources</c>
/// RealFuels' <c>ClearRCSPropellants</c> threw, and without <c>FloatCurve.delimiters</c> ROUtils' <c>HermiteCurve.Load</c> threw on each curve.
/// </summary>
[Collection("NativeWorld")]
public sealed class RealFuelsConfigStandInTests
{
    [Fact]
    public void Rcs_block_with_no_propellants_consumes_no_resources()
    {
        var rcs = new GameObject("RcsHost").AddComponent<ModuleRCS>();

        Assert.NotNull(rcs.GetConsumedResources());
        Assert.Empty(rcs.GetConsumedResources());
    }

    [Fact]
    public void Curve_delimiters_split_a_key_string_on_space_and_comma()
    {
        Assert.Contains(' ', FloatCurve.delimiters);
        Assert.Contains(',', FloatCurve.delimiters);
    }
}
