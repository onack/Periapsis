// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Corpus-backed tests for <see cref="AtmosphereVisualReader"/> (docs/16 §9.1, §9.3; plan 240 block 1). They return
/// early when no install is located. Each count states its denominator.
/// </summary>
[Trait("Tier", "Install")]
public class AtmosphereVisualReaderTests
{
    private static IReadOnlyList<AtmosphereShellVisual>? Shells()
    {
        var dataDirectory = KspCorpus.KspDataDirectory;
        if (dataDirectory == null)
            return null;

        var sf = SerializedFile.Parse(File.ReadAllBytes(Path.Combine(dataDirectory, "sharedassets9.assets")));
        return AtmosphereVisualReader.ReadShells(sf);
    }

    /// <summary>
    /// 5 shells in the corpus, one per atmosphere-bearing body; none on the star or any airless body. Of the 5, 4 carry
    /// a non-zero triple (Kerbin is stored as zero, docs/16 §9.3) and the 4 lie in 0.3–0.9 µm.
    /// </summary>
    [InstallFact]
    public void ReadShells_FiveShellsNamingTheAtmosphereBodies_FourNonZeroTriplesInTheVisibleBand()
    {
        var shells = Shells();
        if (shells == null)
            return;

        Assert.Equal(5, shells.Count);
        Assert.All(shells, s => Assert.False(string.IsNullOrEmpty(s.BodyName)));

        var names = shells.Select(s => s.BodyName!).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "Duna", "Eve", "Jool", "Kerbin", "Laythe" }, names);

        var nonZero = shells.Where(s => !s.IsZeroTriple).ToList();
        Assert.Equal(4, nonZero.Count);

        foreach (var s in nonZero)
        {
            foreach (var channel in new[] { s.WavelengthRMicrometres, s.WavelengthGMicrometres, s.WavelengthBMicrometres })
            {
                Assert.True(channel >= 0.3f && channel <= 0.9f,
                    $"{s.BodyName}: channel {channel} µm is outside 0.3–0.9.");
            }
        }

        var kerbin = Assert.Single(shells, s => s.BodyName == "Kerbin");
        Assert.True(kerbin.IsZeroTriple);
    }
}
