// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 (slice 0): the realism corpus, a copy of an install with the realism mod set (<c>GameData/RealSolarSystem</c> and
/// <c>GameData/RealismOverhaul</c>), named by <c>PERIAPSIS_RSS_CORPUS</c>. It is a variable of its own, so one test run never reads the modtest
/// copy's mods as the realism set (<see cref="DMagicFromDllTests.ModRoot"/> is the modtest's). Read-only like the modtest corpus: <see cref="CorpusGuard"/>
/// snapshots it too.
/// </summary>
public static class RssCorpus
{
    /// <summary>The variable that names the realism corpus.</summary>
    public const string Variable = "PERIAPSIS_RSS_CORPUS";

    /// <summary>The corpus root, or null when the variable is unset or does not hold <c>GameData/RealSolarSystem</c> and <c>GameData/RealismOverhaul</c>.</summary>
    internal static string? Root()
    {
        var root = Environment.GetEnvironmentVariable(Variable);
        return !string.IsNullOrEmpty(root)
            && Directory.Exists(Path.Combine(root, "GameData", "RealSolarSystem"))
            && Directory.Exists(Path.Combine(root, "GameData", "RealismOverhaul"))
            ? root
            : null;
    }

    /// <summary>The mod folders of the realism corpus's <c>GameData</c>: every folder except the stock <c>Squad</c> and <c>SquadExpansion</c>, by name.</summary>
    public static IReadOnlyList<string> ModFolders()
    {
        var root = Root() ?? throw new InvalidOperationException("no realism corpus (" + Variable + ")");
        return Directory.GetDirectories(Path.Combine(root, "GameData"))
            .Select(Path.GetFileName)
            .Where(n => n is not null && !n.Equals("Squad", StringComparison.OrdinalIgnoreCase) && !n.Equals("SquadExpansion", StringComparison.OrdinalIgnoreCase))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>A test that needs the realism corpus (<c>PERIAPSIS_RSS_CORPUS</c>); skipped without it.</summary>
public sealed class RssCorpusFactAttribute : FactAttribute
{
    public RssCorpusFactAttribute()
    {
        if (RssCorpus.Root() is null)
            Skip = "no realism corpus (PERIAPSIS_RSS_CORPUS)";
    }
}

/// <summary>A theory that needs the realism corpus (<c>PERIAPSIS_RSS_CORPUS</c>); skipped without it.</summary>
public sealed class RssCorpusTheoryAttribute : TheoryAttribute
{
    public RssCorpusTheoryAttribute()
    {
        if (RssCorpus.Root() is null)
            Skip = "no realism corpus (PERIAPSIS_RSS_CORPUS)";
    }
}
