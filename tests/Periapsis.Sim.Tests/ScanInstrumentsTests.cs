// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Scanning;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1416: the arithmetic of the scan instruments (slope on a 3 by 3 grid, distance and bearing, nearest revealed anomaly).</summary>
public sealed class ScanInstrumentsTests
{
    private const double Radius = 600_000.0;

    [Theory]
    [InlineData(1.0)]
    public void NorthRisingRampHasTheSlopeOfItsGradient(double rise)
    {
        // Height grows by `rise` metres per metre going north: height = rise * lat * Radius.
        var slope = ScanInstrumentMath.SlopeDegrees((lat, lon) => rise * lat * Radius, 0.3, 1.0, Radius);
        Assert.NotNull(slope);
        Assert.True(System.Math.Abs(slope.Value - System.Math.Atan(rise) * 180.0 / System.Math.PI) < 1e-6);
        // A missing height gives no slope; flat ground has none.
        Assert.Null(ScanInstrumentMath.SlopeDegrees((lat, lon) => null, 0.0, 0.0, Radius));
        Assert.True(ScanInstrumentMath.SlopeDegrees((lat, lon) => 500.0, 0.3, 1.0, Radius) is { } flat && flat < 1e-9);
    }

    [Fact]
    public void EastRisingRampMeasuresTheSameOnAnyLatitude()
    {
        // 0.5 m per metre going east at latitude 60: the east step is shorter on the ground, so the grid must scale it.
        var latitude = 60.0 * System.Math.PI / 180.0;
        var slope = ScanInstrumentMath.SlopeDegrees((lat, lon) => 0.5 * lon * Radius * System.Math.Cos(latitude), latitude, 0.2, Radius);
        Assert.NotNull(slope);
        Assert.True(System.Math.Abs(slope.Value - System.Math.Atan(0.5) * 180.0 / System.Math.PI) < 1e-3);
        // Distance and bearing follow the great circle.
        var (d, b) = ScanInstrumentMath.DistanceAndBearing(0, 0, 0, 90, Radius);
        Assert.True(System.Math.Abs(d - Radius * System.Math.PI / 2.0) < 1e-6);
        Assert.True(System.Math.Abs(b - 90.0) < 1e-9);
        var (dn, bn) = ScanInstrumentMath.DistanceAndBearing(10, 20, 20, 20, Radius);
        Assert.True(System.Math.Abs(dn - Radius * 10.0 * System.Math.PI / 180.0) < 1e-6);
        Assert.True(System.Math.Abs(bn) < 1e-9 || System.Math.Abs(bn - 360.0) < 1e-9);
        var (_, bw) = ScanInstrumentMath.DistanceAndBearing(0, 0, 0, -30, Radius);
        Assert.True(System.Math.Abs(bw - 270.0) < 1e-9);
    }

    [Fact]
    public void NearestAnomalyIsTheNearestRevealedOneAndNamedOnlyWhenDetailed()
    {
        var near = new SurfaceAnomaly("T/Near", "Near", "T", 1, 0.0, 10.0, ScanMapBase.ElevationLongitudeOf(10.0), 0);
        var far = new SurfaceAnomaly("T/Far", "Far", "T", 1, 0.0, 60.0, ScanMapBase.ElevationLongitudeOf(60.0), 0);
        var hidden = new SurfaceAnomaly("T/Hidden", "Hidden", "T", 1, 0.0, 5.0, ScanMapBase.ElevationLongitudeOf(5.0), 0);
        var catalogue = new AnomalyCatalogue(new[] { near, far, hidden });
        var store = new ScanCoverageStore();
        foreach (var a in new[] { near, far })
        {
            store.Mark("T", AnomalyCatalogue.AnomalyBit, ScanCoverage.XOf(a.ElevationLongitudeDegrees), ScanCoverage.YOf(a.LatitudeDegrees));
        }
        // Known only: the name is hidden.
        var known = ScanInstrumentMath.NearestAnomaly(catalogue, store, "T", Radius, 0.0, 0.0);
        Assert.NotNull(known);
        Assert.Equal("?", known.Value.Name);
        Assert.False(known.Value.Detailed);
        Assert.True(System.Math.Abs(known.Value.DistanceMetres - Radius * 10.0 * System.Math.PI / 180.0) < 1.0);
        // Detail scan covers the near one: the name shows.
        store.Mark("T", AnomalyCatalogue.DetailBit, ScanCoverage.XOf(near.ElevationLongitudeDegrees), ScanCoverage.YOf(near.LatitudeDegrees));
        var detailed = ScanInstrumentMath.NearestAnomaly(catalogue, store, "T", Radius, 0.0, 0.0);
        Assert.Equal("Near", detailed!.Value.Name);
        Assert.True(detailed.Value.Detailed);
        // Nothing revealed on another body.
        Assert.Null(ScanInstrumentMath.NearestAnomaly(catalogue, store, "Other", Radius, 0.0, 0.0));
    }
}
