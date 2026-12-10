// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 070 found that stock craft append node geometry to the other part's id in <c>attN</c>/<c>srfN</c>
/// values, and the whole tail was kept as the id, so plan 048's occlusion never matched a stock link.
/// </summary>
public class CraftAttachLinkTests
{
    [Theory]
    [InlineData("HeatShield1_4294567862_0|-0.4050379|0", "HeatShield1_4294567862")]
    [InlineData("rcsTankMini_4294602058_0|0.5|0_0|1|0_0|0.5|0_0|1|0", "rcsTankMini_4294602058")]
    [InlineData("LiquidEngineKE-1_4293172702_-1.76777|-1.3|1.76777", "LiquidEngineKE-1_4293172702")]
    [InlineData("mk1pod.v2_4294611124", "mk1pod.v2_4294611124")]
    [InlineData("Null_0_0|-0.5|0_0|-1|0", "Null_0")]
    public void OtherInstanceId_StripsTheNodeGeometry(string text, string expected) =>
        Assert.Equal(expected, CraftAssembly.OtherInstanceId(text));
}
