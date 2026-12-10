// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1678: the scan map's hover readout says only what the scans covered.</summary>
public class ScanMapProbeTests
{
    [Fact]
    public void Unscanned_point_reads_only_its_position_and_a_scanned_point_adds_biome_then_altitude()
    {
        var unscanned = ScanMapProbeText.Lines(new ScanMapProbeInfo(-12.34, 45.67, null, null));
        Assert.Single(unscanned);
        Assert.Contains("-12.3", unscanned[0]);
        Assert.Contains("45.7", unscanned[0]);

        var lines = ScanMapProbeText.Lines(new ScanMapProbeInfo(0.0, 0.0, "Highlands", 1234.0));
        Assert.Equal(3, lines.Count);
        Assert.Contains("Highlands", lines[1]);
        Assert.Contains(HudText.FormatDistance(1234.0), lines[2]);
    }
}
