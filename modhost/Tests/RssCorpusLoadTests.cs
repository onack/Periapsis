// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 (slice 0): the load census (<see cref="NativeLoadCensus"/>) over every DLL of the realism corpus (<c>PERIAPSIS_RSS_CORPUS</c>). The table
/// is written to the test output. The assertions are only that the three realism DLLs are counted: the numbers change as the stand-ins land.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class RssCorpusLoadTests
{
    private readonly ITestOutputHelper _out;

    public RssCorpusLoadTests(ITestOutputHelper output) => _out = output;

    [ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    public void Realism_census_counts_the_realism_dlls()
    {
        var gameData = Path.Combine(RssCorpus.Root()!, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        _out.WriteLine(NativeLoadCensus.Format(rows, missing, 60));
        foreach (var line in NativeLoadCensus.LastNotStarted)
            _out.WriteLine("NOT STARTED\t" + line);
        // Plan 2332 slice J: the burst mod's rewritten copies need a newer game and are left out, as the original's loader leaves them out.
        Assert.Equal(Directory.GetFiles(gameData, "*.dll", SearchOption.AllDirectories).Length, rows.Count + NativeLoadCensus.LastNotStarted.Count);
        Assert.Equal(4, NativeLoadCensus.LastNotStarted.Count(l => l.Contains(".zRetooled.dll", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(rows, r => r.Dll.Contains(".zRetooled.", StringComparison.OrdinalIgnoreCase) || (r.Error ?? "").Contains("FileLoadException", StringComparison.Ordinal));
        foreach (var dll in new[] { "RealSolarSystem.dll", "RealFuels.dll", "RealismOverhaul.dll", "KSPBurst.dll", "Kopernicus.dll", "KSPTextureLoader.dll" })
            Assert.Contains(rows, r => r.Dll == dll);
    }
}
