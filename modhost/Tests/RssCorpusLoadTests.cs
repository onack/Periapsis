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
        Assert.Equal(Directory.GetFiles(gameData, "*.dll", SearchOption.AllDirectories).Length, rows.Count);
        foreach (var dll in new[] { "RealSolarSystem.dll", "RealFuels.dll", "RealismOverhaul.dll" })
            Assert.Contains(rows, r => r.Dll == dll);
    }
}
