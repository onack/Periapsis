// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Docs;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1446: the generated tables of docs/42-modding-surface.md equal what the registries say. Fix a failure with <c>tools/modding-doc.sh --write</c> (or <c>.ps1 -Write</c>).</summary>
public class ModdingSurfaceDocTests
{
    private static string DocPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Periapsis.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "docs", "42-modding-surface.md");
    }

    [Fact]
    public void GeneratedBlocksMatchTheRegistries_and_applying_the_generator_twice_changes_nothing()
    {
        var stale = ModdingSurfaceDoc.Stale(File.ReadAllText(DocPath()));
        Assert.True(stale.Count == 0, "stale blocks in docs/42-modding-surface.md: " + string.Join(", ", stale) + "; run tools/modding-doc.sh --write");
        var once = ModdingSurfaceDoc.Apply(File.ReadAllText(DocPath()));
        Assert.Equal(once, ModdingSurfaceDoc.Apply(once));
    }

    [Fact]
    public void EveryBlockHasANonEmptyTable()
    {
        // Plan 1728: the modules table is empty while no hand-written mod support is registered (its rows were the removed ports'); every other block keeps rows.
        foreach (var id in ModdingSurfaceDoc.BlockIds.Where(id => id != "modules"))
            Assert.True(ModdingSurfaceDoc.Block(id).Split('\n').Length > 4, id);
    }
}
