// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

public sealed class PartCradleTests
{
    private static PartDefinition Part(string module) =>
        PartCatalogue.FromText("PART { name = p\n MODULE { name = ModuleAnchoredDecoupler\n " + module + " } }").Parts.Single();

    [Fact]
    public void AnchoredDecouplerThatKeepsItsPartNamesTheCradle_and_a_radial_anchor_is_not_a_cradle()
    {
        // Merged from AnchoredDecouplerThatKeepsItsPartNamesTheCradle and RadialDecouplerAnchorIsNotACradle.
        Assert.Equal("Jettison", PartCradle.ObjectName(Part("anchorName = Jettison\n partDecoupled = false")));
        Assert.Null(PartCradle.ObjectName(Part("anchorName = anchor")));
        Assert.Null(PartCradle.ObjectName(Part("anchorName = anchor\n partDecoupled = true")));
    }

    [InstallFact]
    [Trait("Tier", "Install")]
    public void OnlyTheThreeKvCapsulesInTheInstallHaveACradle()
    {
        var root = KspCorpus.InstallRootRequired;
        var parts = new List<PartDefinition>();
        foreach (var sub in new[] { new[] { "Squad", "Parts" }, new[] { "SquadExpansion", "MakingHistory", "Parts" } })
            parts.AddRange(InstallCache.PartCatalogueFrom(Path.Combine(new[] { root, "GameData" }.Concat(sub).ToArray())).Item1.Parts);
        var names = parts.Where(p => PartCradle.ObjectName(p) is not null).Select(p => p.Name).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "kv1Pod", "kv2Pod", "kv3Pod" }, names);
    }
}
