// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Sim.Scanning;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1443: palettes, colour config, the hi-def region picture and the CSV of the scan map (pure sim part).</summary>
public sealed class ScanPalettesTests
{
    private const string PaletteText = @"SCAN_Palette_Config
{
	PaletteTypes
	{
		Item
		{
			name = Sequential
			PaletteGroups
			{
				Item
				{
					name = Test
					Palettes
					{
						Item
						{
							Colors = 0,0,0,255|100,100,100,255|200,200,200,255
						}
						Item
						{
							Colors = 0,0,0,255|255,255,255,255
						}
						Item
						{
							Colors = 1,2,x,255|9,9,9,255
						}
					}
				}
			}
		}
	}
}";

    private const string ColourText = @"SCAN_Color_Config
{
	defaultMinHeightRange = -1000
	defaultMaxHeightRange = 8000
	defaultPalette = Test
	SCANsat_Altimetry
	{
		Item
		{
			name = Flat
			minHeightRange = 0
			maxHeightRange = 1000
			clampHeight = 500
			paletteName = Test
			paletteSize = 3
			paletteReverse = True
			paletteDiscrete = False
		}
		Item
		{
			name = Free
			minHeightRange = -500
			maxHeightRange = 500
			clampHeight = Null
			paletteName = Default
			paletteSize = 7
			paletteReverse = False
			paletteDiscrete = True
		}
	}
	SCANsat_Resources
	{
		Item
		{
			name = Ore
			lowResourceColor = 0,0,1,1
			highResourceColor = 1,0,0,1
		}
	}
}";

    [Fact]
    public void PaletteParsingKeepsSizesAndSkipsMalformedPalettes()
    {
        var library = ScanPaletteLibrary.Parse(PaletteText);
        Assert.Equal(new[] { "Test" }, library.GroupNames);
        Assert.Equal(new[] { 2, 3 }, library.SizesOf("Test"));
        Assert.Equal(3, library.Find("test", 3)!.Length);
        Assert.Equal(2, library.Find("Test", 2)!.Length);
        Assert.Null(library.Find("Nope", 3));
    }

    [Fact]
    public void SamplingBlendsStepsAndReverses()
    {
        var p = ScanPaletteLibrary.ParseColours("0,0,0,255|100,100,100,255|200,200,200,255")!;
        Assert.Equal(new ScanRgb(50, 50, 50), ScanPaletteLibrary.Sample(p, 0.25, false, false));
        Assert.Equal(new ScanRgb(200, 200, 200), ScanPaletteLibrary.Sample(p, 0.0, true, false));
        Assert.Equal(new ScanRgb(100, 100, 100), ScanPaletteLibrary.Sample(p, 0.5, false, true));
        Assert.Equal(new ScanRgb(200, 200, 200), ScanPaletteLibrary.Sample(p, 1.0, false, true));
        Assert.Equal(new ScanRgb(0, 0, 0), ScanPaletteLibrary.Sample(p, -3.0, false, false));
        Assert.Null(ScanPaletteLibrary.ParseColours("1,2,x,255"));
    }

    [Fact]
    public void ColourConfigReadsBodiesClampAndResources()
    {
        var config = ScanColourConfig.Parse(ColourText);
        Assert.Equal("Test", config.DefaultPalette);
        var flat = config.Bodies["Flat"];
        Assert.Equal(500.0, flat.ClampHeight);
        Assert.True(flat.Reverse);
        Assert.Null(config.Bodies["Free"].ClampHeight);
        Assert.True(config.Bodies["Free"].Discrete);
        Assert.Equal(new ScanRgb(0, 0, 255), config.Resources["Ore"].Low);
        Assert.Equal(new ScanPaletteChoice("Test", 3, true, false), ScanPaletteChoice.For(config, "Flat"));
        Assert.Equal("Test", ScanPaletteChoice.For(config, "Unlisted").Group);

        // The style uses the body's own range and clamp.
        var library = ScanPaletteLibrary.Parse(PaletteText);
        var style = new ScanMapStyle(library, config, ScanPaletteChoice.For(config, "Flat"), "Flat");
        // Reversed, range 0..1000, clamp 500: a height of -300 reads as 500.
        Assert.Equal(style.Altitude(500, 0, 9999), style.Altitude(-300, 0, 9999));
        Assert.Equal(new ScanRgb(100, 100, 100), style.Altitude(0, 0, 9999));
        Assert.Equal(new ScanRgb(0, 0, 0), style.Altitude(1000, 0, 9999));
        // The built-in palette is the existing look.
        var builtin = new ScanMapStyle(library, config, ScanPaletteChoice.Builtin, "Flat");
        var (r, g, b) = ScanMapPalette.Altitude(300, 0, 1000);
        Assert.Equal(new ScanRgb(r, g, b), builtin.Altitude(300, 0, 1000));
        Assert.Equal(new ScanRgb(128, 0, 128), builtin.Resource("Ore", 0.5));
        Assert.Null(builtin.Resource("Unknown", 0.5));
    }

    private static bool IsDark(byte[] p, int i) => p[i] == ScanMapPalette.Unscanned.R && p[i + 1] == ScanMapPalette.Unscanned.G && p[i + 2] == ScanMapPalette.Unscanned.B;

    [Fact]
    public void RegionPictureShowsOnlyScannedCellsAtItsOwnResolution_and_a_palette_change_changes_the_picture_but_not_which_cells_show()
    {
        var sources = new ScanMapSources { Body = "Test", Radius = 600_000.0, HeightAt = (lat, lon) => lat * 1000.0 };
        var ground = ScanMapBase.Build(sources);
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.AltimetryHiRes, 100, 90);
        store.Mark("Test", ScanBits.AltimetryHiRes, 101, 100);
        var coverage = ScanMapCoverage.Snapshot(store, "Test");
        var library = ScanPaletteLibrary.Parse(PaletteText);
        var plain = ScanMapRenderer.Draw(ground, ScanMapLayer.Altimetry, null, coverage);
        var styled = ScanMapRenderer.Draw(ground, ScanMapLayer.Altimetry, null, coverage, 255, new ScanMapStyle(library, ScanColourConfig.Empty, new ScanPaletteChoice("Test", 3, false, false), "Test"));
        Assert.NotEqual(plain, styled);
        for (var i = 0; i < plain.Length; i += 4)
            Assert.Equal(IsDark(plain, i), IsDark(styled, i));

        // Elevation cell x = 100 is elevation longitude -80..-79, geodetic 90 - (-79.5) = 169.5; cell y = 90 is latitude 0 to 1.
        var region = new ScanMapRegion(165.0, 175.0, -5.0, 5.0);
        var pixels = ScanMapDetail.DrawRegion(sources, ground, ScanMapLayer.Altimetry, null, coverage, null, region, 100, 100);
        var lit = 0;
        for (var i = 0; i < pixels.Length; i += 4)
            if (!IsDark(pixels, i))
                lit++;
        Assert.InRange(lit, 100 - 12, 100 + 12); // one degree of ten across 100 pixels is 10 by 10
        var clear = ScanMapDetail.DrawRegion(sources, ground, ScanMapLayer.Altimetry, null, coverage, null, region, 100, 100, 160);
        Assert.Equal(0, clear[3]);
        Assert.Contains(Enumerable.Range(0, 10000).Select(i => clear[i * 4 + 3]), a => a == 160);
    }

    [Fact]
    public void CsvListsOnlyScannedCellsWithEmptyUnrevealedValues()
    {
        var sources = new ScanMapSources { Body = "Test", Radius = 600_000.0, HeightAt = (lat, lon) => 123.0, BiomeAt = (lat, lon) => ((byte)1, (byte)2, (byte)3) };
        var ground = ScanMapBase.Build(sources);
        var store = new ScanCoverageStore();
        store.Mark("Test", ScanBits.AltimetryLoRes, 100, 90);
        store.Mark("Test", ScanBits.Biome, 5, 5);
        var csv = ScanMapDetail.Csv(ground, ScanMapCoverage.Snapshot(store, "Test"), new[] { "Ore" });
        var lines = csv.TrimEnd('\n').Split('\n');
        Assert.Equal("latitude,longitude,altitude_m,slope_deg,biome,Ore_percent", lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.Contains(lines, l => l.StartsWith("0.5,169.5,123,,,", System.StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains(",,,010203,"));
    }
}
