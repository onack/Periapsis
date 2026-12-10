// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>
/// Covers <see cref="DragCubeSet"/> against hand-built fixtures and, when the machine-local reference
/// install is present, against the whole real <c>PartDatabase.cfg</c> — the corpus-wide denominator
/// this project's standard requires (docs/09-simulation-core.md §1.5.1).
/// </summary>
public class DragCubeSetTests
{
    /// <summary>
    /// Path to the install's <c>PartDatabase.cfg</c>, derived from <see cref="KspCorpus"/>'s discovery
    /// (never hardcoded, per CLAUDE.md); <c>null</c> when no install is present on this machine.
    /// </summary>
    private static string? PartDatabasePath
    {
        get
        {
            var dataDir = KspCorpus.KspDataDirectory;
            if (dataDir is null)
                return null;

            // KspDataDirectory is either <install>/KSP_x64_Data or <install> itself.
            foreach (var candidate in new[] { dataDir, Path.GetDirectoryName(dataDir) })
            {
                if (string.IsNullOrEmpty(candidate))
                    continue;
                var path = Path.Combine(candidate!, "PartDatabase.cfg");
                if (File.Exists(path))
                    return path;
            }

            return null;
        }
    }

    [Fact]
    public void Parse_decodes_the_documented_outer_node_shape()
    {
        const string text = """
                            PART_DATABASE
                            {
                            }
                            PART
                            {
                            	url = Squad/Parts/Aero/aerodynamicNoseCone/aerodynamicNoseCone/noseCone
                            	DRAG_CUBE
                            	{
                            		cube = Default, 0.561,0.04118,0.7222, 0.561,0.5357,0.7222, 1.213,0.3225,0.7399, 1.213,0.04211,0.2387, 0.5609,0.04129,0.7222, 0.5609,0.5358,0.7222, 5.066E-07,0.3058,1.282E-06, 1.25,0.6694,1.25
                            	}
                            }
                            """;

        var set = DragCubeSet.Parse(text);

        Assert.Equal(1, set.TotalCubeLines);
        Assert.Equal(1, set.ParsedCubeLines);
        Assert.Empty(set.Rejections);

        var part = Assert.Single(set.Parts);
        Assert.Equal("Squad/Parts/Aero/aerodynamicNoseCone/aerodynamicNoseCone/noseCone", part.Url);

        var cube = part.ByLabel["Default"];
        Assert.Equal("Default", cube.Label);
        Assert.Equal(6, cube.Faces.Count);

        // Fields 0-2: first member of the X pair.
        Assert.Equal(0.561, cube.XA.Area, 6);
        Assert.Equal(0.04118, cube.XA.Coefficient, 6);
        Assert.Equal(0.7222, cube.XA.Length, 6);
        // Fields 3-5: second member of the X pair — same area, different coefficient (§1.5.1 Result 2).
        Assert.Equal(0.561, cube.XB.Area, 6);
        Assert.Equal(0.5357, cube.XB.Coefficient, 6);
        // Fields 21-23: the extent.
        Assert.Equal(1.25, cube.Extent.X, 6);
        Assert.Equal(0.6694, cube.Extent.Y, 6);
        Assert.Equal(1.25, cube.Extent.Z, 6);
        // Fields 18-20: the centre.
        Assert.Equal(0.3058, cube.Centre.Y, 6);
    }

    [Fact]
    public void Parse_keeps_every_label_of_a_multi_variant_part()
    {
        const string text = """
                            PART
                            {
                            	url = Squad/Parts/Aero/airbrake/Airbrake/airbrake1
                            	DRAG_CUBE
                            	{
                            		cube = neutral, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1,1
                            		cube = fullDeflectionPos, 2,1,1, 2,1,1, 2,1,1, 2,1,1, 2,1,1, 2,1,1, 0,0,0, 2,2,2
                            		cube = fullDeflectionNeg, 3,1,1, 3,1,1, 3,1,1, 3,1,1, 3,1,1, 3,1,1, 0,0,0, 3,3,3
                            	}
                            }
                            """;

        var set = DragCubeSet.Parse(text);
        var part = Assert.Single(set.Parts);

        Assert.Equal(3, part.Cubes.Count);
        Assert.Equal(3, part.ByLabel.Count);
        Assert.Equal(2.0, part.ByLabel["fullDeflectionPos"].Extent.X);
    }

    [Fact]
    public void Parse_rejects_and_counts_a_wrong_arity_or_non_numeric_line_without_throwing()
    {
        // 23 numbers, not 24.
        const string arity = """
                            PART
                            {
                            	url = Test/short
                            	DRAG_CUBE
                            	{
                            		cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1
                            	}
                            }
                            """;

        var set = DragCubeSet.Parse(arity);

        Assert.Equal(1, set.TotalCubeLines);
        Assert.Equal(0, set.ParsedCubeLines);
        Assert.Empty(set.Parts);
        Assert.Single(set.Rejections);
        Assert.Contains("24", set.Rejections[0]);

        // A non-numeric field is rejected the same way.
        const string nan = """
                            PART
                            {
                            	url = Test/nan
                            	DRAG_CUBE
                            	{
                            		cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1,x
                            	}
                            }
                            """;

        var nanSet = DragCubeSet.Parse(nan);

        Assert.Equal(1, nanSet.TotalCubeLines);
        Assert.Equal(0, nanSet.ParsedCubeLines);
        Assert.Single(nanSet.Rejections);
    }

    [Fact]
    public void Parse_tolerates_a_PART_with_no_DRAG_CUBE()
    {
        const string text = """
                            PART
                            {
                            	url = Test/nocube
                            }
                            """;

        var set = DragCubeSet.Parse(text);

        Assert.Equal(0, set.TotalCubeLines);
        Assert.Empty(set.Parts);
        Assert.Empty(set.Rejections);
    }

    [Fact]
    public void Parse_adopts_an_orphaned_DRAG_CUBE_into_the_preceding_url()
    {
        // Shape of the reference install's first malformation: the PART header and opening brace are
        // missing, so url and DRAG_CUBE land at file scope followed by a surplus '}'.
        const string text = """
                            PART
                            {
                            	url = Test/wellformed
                            	DRAG_CUBE
                            	{
                            		cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1,1
                            	}
                            }

                            	url = Test/orphan
                            	DRAG_CUBE
                            	{
                            		cube = RETRACTED, 2,1,1, 2,1,1, 2,1,1, 2,1,1, 2,1,1, 2,1,1, 0,0,0, 2,2,2
                            	}
                            }
                            """;

        var set = DragCubeSet.Parse(text);

        Assert.Equal(2, set.TotalCubeLines);
        Assert.Equal(2, set.ParsedCubeLines);
        Assert.Empty(set.Rejections);
        Assert.Equal(2.0, set.ByUrl["Test/orphan"].ByLabel["RETRACTED"].Extent.X);
    }

    [Fact]
    public void Parse_recovers_a_PART_nested_inside_another_by_a_missing_brace()
    {
        // Shape of the reference install's second malformation: the outer PART never closes, so the
        // next PART parses as its child.
        const string text = """
                            PART
                            {
                            	url = Test/outer
                            	DRAG_CUBE
                            	{
                            		cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1,1
                            	}
                            	PART
                            	{
                            		url = Test/swallowed
                            		DRAG_CUBE
                            		{
                            			cube = Default, 3,1,1, 3,1,1, 3,1,1, 3,1,1, 3,1,1, 3,1,1, 0,0,0, 3,3,3
                            		}
                            	}
                            }
                            """;

        var set = DragCubeSet.Parse(text);

        Assert.Equal(2, set.TotalCubeLines);
        Assert.Equal(2, set.ParsedCubeLines);
        Assert.Equal(1.0, set.ByUrl["Test/outer"].ByLabel["Default"].Extent.X);
        Assert.Equal(3.0, set.ByUrl["Test/swallowed"].ByLabel["Default"].Extent.X);
    }

    /// <summary>
    /// Corpus-wide run over the real <c>PartDatabase.cfg</c>. docs/09 §1.5.1 measured 787 <c>cube =</c>
    /// lines, all with exactly 24 numerics, across 497 parts; this asserts the loader reproduces that
    /// with zero rejections rather than sampling.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void ParseFile_real_PartDatabase_parses_every_cube_line()
    {
        var path = PartDatabasePath;
        if (path is null)
            return; // Reference install not present in this environment.

        var set = DragCubeSet.ParseFile(path);

        Assert.True(set.TotalCubeLines > 0, $"No 'cube =' lines found in '{path}'.");
        Assert.True(
            set.ParsedCubeLines == set.TotalCubeLines,
            $"Parsed {set.ParsedCubeLines} of {set.TotalCubeLines} 'cube =' lines; " +
            $"rejections: {string.Join(" | ", set.Rejections.Take(5))}");
        Assert.Empty(set.Rejections);

        // docs/09 §1.5.1's published census of this exact file: 787 cube lines across 497 parts.
        // Reaching 787 requires handling the file's two brace malformations (see DragCubeSet's
        // remarks); a naive PART→DRAG_CUBE walk finds 783.
        // The game rewrites this file whenever its installed parts change (plan 512: the reference install's copy of
        // 2026-10-18 holds 793 cube lines across 510 urls, because a mod or part pack was added since the census),
        // so the census numbers are a floor, not an exact count.
        Assert.True(set.TotalCubeLines >= 787, $"{set.TotalCubeLines} cube lines");

        // At least 497 *distinct* urls, matching §1.5.1's part count; one more entry than urls, because the part
        // recovered from the missing-brace malformation repeats a url that also appears well-formed elsewhere
        // (Squad/Parts/Command/MpoProbe/MpoProbe/MpoProbe — the file's only duplicated url in the census).
        Assert.True(set.ByUrl.Count >= 497, $"{set.ByUrl.Count} urls");
        Assert.True(set.Parts.Count >= set.ByUrl.Count, $"{set.Parts.Count} parts, {set.ByUrl.Count} urls");

        // Every decoded cube satisfies the invariants §1.5.1 establishes structurally.
        foreach (var part in set.Parts)
        {
            Assert.NotEmpty(part.Url);
            foreach (var cube in part.Cubes)
            {
                Assert.Equal(6, cube.Faces.Count);
                foreach (var face in cube.Faces)
                {
                    Assert.True(face.Area >= 0, $"{part.Url}/{cube.Label}: negative area.");
                    Assert.False(double.IsNaN(face.Coefficient));
                    Assert.False(double.IsNaN(face.Length));
                }

                Assert.True(
                    cube.Extent.X >= 0 && cube.Extent.Y >= 0 && cube.Extent.Z >= 0,
                    $"{part.Url}/{cube.Label}: negative extent.");
            }
        }
    }
}
