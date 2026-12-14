// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 slice E3: the realism set's heating mod (<c>RealHeat.dll</c>) and the flight-integrator mod it hooks (<c>ModularFlightIntegrator.dll</c>) bind
/// whole against the stand-ins: the census finds no missing member for either, and every method each defines compiles. Load only; heating through the
/// flight-integrator mod is a later plan. Install tier: skipped without <c>PERIAPSIS_RSS_CORPUS</c>.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class RealHeatFromDllTests
{
    private readonly ITestOutputHelper _out;

    public RealHeatFromDllTests(ITestOutputHelper output) => _out = output;

    [ModTheory("RealSolarSystem", "RealismOverhaul", Set = "rss")]
    [InlineData("RealHeat.dll")]
    [InlineData("ModularFlightIntegrator.dll")]
    [InlineData("SolverEngines.dll")]
    public void The_plugin_binds_whole_against_the_stand_ins(string dll)
    {
        var root = RealFuelsFromDllTests.RssRoot()!;
        NativeModuleProvider.ProtectHarnessInstall(root);
        var gameData = Path.Combine(root, "GameData");
        var rows = NativeLoadCensus.Run(gameData, out var missing);
        var row = rows.Single(r => r.Dll == dll);
        _out.WriteLine($"{row.Dll}: types {row.TypesDefined} (failed {row.TypesFailed}), methods {row.Methods} (failed {row.MethodsFailed}), " +
                       $"stand-in refs {row.StandInRefs} (missing {row.StandInMissing}), error {row.Error ?? "none"}");
        var left = missing.Where(m => m.Dlls.Contains(dll)).Select(m => m.Member).ToArray();
        foreach (var m in left)
            _out.WriteLine("  still missing: " + m);
        var path = Directory.GetFiles(gameData, dll, SearchOption.AllDirectories).Single();
        var gaps = NativeLoadCensus.MethodGaps(path, out var methods).ToArray();
        foreach (var g in gaps)
            _out.WriteLine($"  blocked ({methods} methods): {g.Method} <- {string.Join(" | ", g.Missing.Select(r => r.Key))}");
        Assert.Null(row.Error);
        Assert.Equal(0, row.TypesFailed);
        Assert.Equal(0, row.MethodsFailed);
        Assert.Empty(gaps);
        Assert.Empty(left);
    }
}
