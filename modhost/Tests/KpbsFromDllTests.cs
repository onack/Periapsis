// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Kerbal Planetary Base Systems (KPBS, folder <c>PlanetaryBaseInc</c>, plugin <c>PlanetarySurfaceStructures.dll</c>) through the native DLL layer:
/// the load census of its one plugin, and the stand-in members it is blocked by. Skipped without a corpus that holds the mod
/// (<c>PERIAPSIS_MOD_CORPUS</c>, an install root with <c>GameData/PlanetaryBaseInc</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KpbsFromDllTests
{
    private const string Dll = "PlanetarySurfaceStructures.dll";
    private readonly ITestOutputHelper _out;

    public KpbsFromDllTests(ITestOutputHelper o) => _out = o;

    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "PlanetaryBaseInc" };

    /// <summary>The GameData folder of the KPBS copy the tests read (plan 2335: <see cref="ModTier.RootRequired"/> with <see cref="Needs"/>).</summary>
    internal static string KpbsGameData() => Path.Combine(ModTier.RootRequired(Needs), "GameData");

    [ModFact("PlanetaryBaseInc")]
    public void Kpbs_plugin_is_counted_and_its_gaps_are_listed()
    {
        var rows = NativeLoadCensus.Run(KpbsGameData()!, out var missing);
        var row = rows.Single(r => r.Dll == Dll);
        _out.WriteLine($"{row.Dll}: types {row.TypesDefined} (failed {row.TypesFailed}), methods {row.Methods} (failed {row.MethodsFailed}), " +
                       $"stand-in refs {row.StandInRefs} (missing {row.StandInMissing}), game refs {row.GameRefs} (missing {row.GameMissing}), error {row.Error ?? "none"}");
        foreach (var m in missing.Where(m => m.Dlls.Contains(Dll)))
            _out.WriteLine("missing: " + m.Member);
        foreach (var a in row.Addons.Concat(row.Scenarios))
            _out.WriteLine("addon/scenario: " + a);
        var path = Directory.GetFiles(KpbsGameData()!, Dll, SearchOption.AllDirectories).Single();
        foreach (var g in NativeLoadCensus.MethodGaps(path, out var methods))
            _out.WriteLine($"blocked ({methods} methods): {g.Method} <- {string.Join(" | ", g.Missing.Select(r => r.Key))}");
        Assert.Null(row.Error);
        Assert.Equal(0, row.TypesFailed);
        // Plan 1752: every method of the plugin compiles against the stand-ins (the 23 that were blocked by Part highlight and transfer, the editor
        // category filter, GameEvents and the save upgrader are bound now), and no stand-in member it references is missing.
        Assert.Equal(0, row.MethodsFailed);
        Assert.Equal(0, row.StandInMissing);
        Assert.DoesNotContain(missing, m => m.Dlls.Contains(Dll));
    }
}

