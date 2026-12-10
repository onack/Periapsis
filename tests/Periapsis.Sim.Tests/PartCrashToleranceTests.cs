// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 062 Block 1: crash tolerance reader tests.
/// </summary>
public class PartCrashToleranceTests
{
    private readonly ITestOutputHelper _out;

    public PartCrashToleranceTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Reads_crashTolerance_from_part_node()
    {
        var def = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                crashTolerance = 14
            }
            """);

        var tolerance = PartCrashTolerance.Read(def);
        Assert.Equal(14.0, tolerance);
    }

    [Fact]
    public void Missing_unparseable_or_null_definition_returns_fallback()
    {
        var missing = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
            }
            """);
        Assert.Equal(PartCrashTolerance.FallbackMetresPerSecond, PartCrashTolerance.Read(missing));

        var unparseable = PartDefinition.Parse("""
            PART
            {
                name = testPod
                mass = 0.8
                crashTolerance = abc
            }
            """);
        Assert.Equal(PartCrashTolerance.FallbackMetresPerSecond, PartCrashTolerance.Read(unparseable));

        Assert.Equal(PartCrashTolerance.FallbackMetresPerSecond, PartCrashTolerance.Read(null!));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Catalogue_denominator_reports_fallback_count()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));

        var total = catalogue.Parts.Count;
        var fallbackCount = 0;
        foreach (var part in catalogue.Parts)
        {
            if (System.Math.Abs(PartCrashTolerance.Read(part) - PartCrashTolerance.FallbackMetresPerSecond) < 1e-9)
                fallbackCount++;
        }

        _out.WriteLine($"crashTolerance fallback: {fallbackCount} of {total}");
        // The corpus has ~114 parts with the key out of ~121 PART files. The 7 without are
        // flags and EVA prefabs that no editor craft contains, so the denominator should be
        // small relative to the total.
        Assert.True(total > 0, "catalogue should not be empty");
    }
}
