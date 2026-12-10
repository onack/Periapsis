// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Scanning;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1404: the big scan map's picture (pure sim part).</summary>
public sealed class ScanBigMapTests
{
    private static ScanMapSources Flat(double slopeMetresPerDegreeLat = 0.0) => new()
    {
        Body = "Test",
        Radius = 600_000.0,
        HeightAt = (lat, lon) => 1000.0 + lat * 180.0 / System.Math.PI * slopeMetresPerDegreeLat,
        BiomeAt = (lat, lon) => ((byte)10, (byte)20, (byte)30),
    };

    [Fact]
    public void GeodeticAndElevationLongitudesAreTheSameFormula()
    {
        foreach (var g in new[] { -170.0, -90.0, 0.0, 45.0, 179.0 })
            Assert.True(System.Math.Abs(ScanMapBase.GeodeticLongitudeOf(ScanMapBase.ElevationLongitudeOf(g)) - g) < 1e-9);
    }

    [Fact]
    public void UnscannedCellsAreDarkAndScannedCellsShowTheGround()
    {
        var ground = ScanMapBase.Build(Flat());
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.AltimetryHiRes, 100, 90);
        var pixels = ScanMapRenderer.Draw(ground, ScanMapLayer.Altimetry, null, ScanMapCoverage.Snapshot(store, "Test"));
        var lit = 0;
        for (var i = 0; i < pixels.Length; i += 4)
            if (pixels[i] != ScanMapPalette.Unscanned.R || pixels[i + 1] != ScanMapPalette.Unscanned.G || pixels[i + 2] != ScanMapPalette.Unscanned.B)
                lit++;
        Assert.Equal(4, lit); // one scan cell is 2 by 2 pixels
    }

    [Fact]
    public void LowResolutionAltimetryIsGreyAndHighIsColour()
    {
        var ground = ScanMapBase.Build(new ScanMapSources { Body = "Test", Radius = 600_000.0, HeightAt = (lat, lon) => lat * 1000.0 });
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.AltimetryLoRes, 0, 0);
        store.Mark("Test", ScanBits.AltimetryHiRes, 10, 10);
        var coverage = ScanMapCoverage.Snapshot(store, "Test");
        var pixels = ScanMapRenderer.Draw(ground, ScanMapLayer.Altimetry, null, coverage);
        var grey = 0;
        var colour = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] == pixels[i + 1] && pixels[i + 1] == pixels[i + 2] && pixels[i] != ScanMapPalette.Unscanned.R)
                grey++;
            else if (pixels[i] != ScanMapPalette.Unscanned.R || pixels[i + 1] != ScanMapPalette.Unscanned.G)
                colour++;
        }
        Assert.Equal(4, grey);
        Assert.Equal(4, colour);
    }

    [Fact]
    public void SlopeOfAPlaneIsItsAngle()
    {
        // Height rising 1 m per metre northwards: 45 degrees (a degree of latitude on a 600 km body is about 10 472 m).
        var metresPerDegree = 600_000.0 * System.Math.PI / 180.0;
        var ground = ScanMapBase.Build(Flat(metresPerDegree));
        Assert.NotNull(ground.Slopes);
        var middle = ground.Slopes![ScanMapBase.Height / 2 * ScanMapBase.Width + 10];
        Assert.InRange(middle, 44.0, 46.0);
    }

    [Fact]
    public void SignatureChangesWhenACellIsCoveredAndNotOtherwise_for_biome_and_for_the_imager()
    {
        var store = new ScanCoverageStore();
        var a = ScanMapCoverage.Signature(store, "Test");
        store.Mark("Test", ScanBits.Biome, 5, 5);
        var b = ScanMapCoverage.Signature(store, "Test");
        store.Mark("Test", ScanBits.Biome, 5, 5);
        Assert.NotEqual(a, b);
        Assert.Equal(b, ScanMapCoverage.Signature(store, "Test"));

        // Imager coverage changes the rebuild signature too.
        var imaged = new ScanCoverageStore();
        var before = ScanMapCoverage.Signature(imaged, "Test");
        imaged.Mark("Test", ScanBits.VisualHiRes, 3, 4);
        Assert.True(ScanMapCoverage.Signature(imaged, "Test") > before);
    }

    [Fact]
    public void ASnapshotIsNotChangedByLaterScanning()
    {
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.Biome, 5, 5);
        var snapshot = ScanMapCoverage.Snapshot(store, "Test");
        store.Mark("Test", ScanBits.Biome, 6, 6);
        Assert.Equal(1, snapshot.Biome!.Count);
        Assert.Equal(2, store.Find("Test", ScanBits.Biome)!.Count);
    }

    [Fact]
    public void OverlayLeavesUnscannedCellsClear()
    {
        var ground = ScanMapBase.Build(Flat());
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.Biome, 100, 90);
        var pixels = ScanMapRenderer.Draw(ground, ScanMapLayer.Biome, null, ScanMapCoverage.Snapshot(store, "Test"), 200);
        var shown = 0;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            Assert.True(pixels[i] == 0 || pixels[i] == 200);
            shown += pixels[i] == 200 ? 1 : 0;
        }
        Assert.Equal(4, shown);
    }

    [Fact]
    public void SphereLayoutPutsACellWhereTheBodyColourMapDoes()
    {
        // Cell (x, y) is elevation longitude x - 180 and latitude y - 90 (degrees). On the sphere picture row 0 is the south and column u is the elevation longitude over 360 degrees.
        var ground = ScanMapBase.Build(Flat());
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.Biome, 100, 20);
        var pixels = ScanMapRenderer.DrawOnSphere(ground, ScanMapLayer.Biome, null, ScanMapCoverage.Snapshot(store, "Test"), 200);
        var w = ScanMapBase.Width;
        for (var ye = 0; ye < ScanMapBase.Height; ye++)
            for (var xe = 0; xe < w; xe++)
            {
                var lat = (ye + 0.5) / ScanMapBase.Height * 180.0 - 90.0;
                var lon = ScanMapBase.WrapDegrees((xe + 0.5) * 360.0 / w);
                var expected = ScanCoverage.XOf(lon) == 100 && ScanCoverage.YOf(lat) == 20;
                Assert.Equal(expected, pixels[(ye * w + xe) * 4 + 3] == 200);
            }
    }

    [Fact]
    public void FullCoverageCoversEveryCell()
    {
        var full = ScanMapRenderer.FullCoverage();
        Assert.Equal(ScanCoverage.Width * ScanCoverage.Height, full.Count);
    }

    [Fact]
    public void ImagerLayerIsOneFlatColourOnItsCoveredCellsOnly()
    {
        // Plan 1699: coverage only, never a picture of the ground. One cell is two by two pixels.
        var ground = ScanMapBase.Build(Flat());
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.VisualHiRes, 100, 90);
        var pixels = ScanMapRenderer.Draw(ground, ScanMapLayer.Imager, null, ScanMapCoverage.Snapshot(store, "Test"));
        var lit = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var colour = (pixels[i], pixels[i + 1], pixels[i + 2]);
            if (colour == ScanMapPalette.Imaged)
                lit++;
            else
                Assert.Equal(ScanMapPalette.Unscanned, colour);
        }
        Assert.Equal(4, lit);
    }
}
