// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Docs;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>A test that runs only when <c>PERIAPSIS_MOD_CORPUS</c> names a mod test copy (a folder holding <c>GameData</c>); otherwise it reports Skipped.</summary>
public sealed class ModCorpusFactAttribute : FactAttribute
{
    public ModCorpusFactAttribute()
    {
        if (ModCompatibilityDocTests.CorpusRoot() is null)
            Skip = "PERIAPSIS_MOD_CORPUS does not name a mod test copy (a folder with GameData)";
    }
}

/// <summary>Plan 1477: docs/43-mod-compatibility.md. Fix a stale table with <c>tools/modding-doc.ps1 -Mods &lt;copy-root&gt; -Write</c>.</summary>
public class ModCompatibilityDocTests
{
    internal static string? CorpusRoot()
    {
        var root = Environment.GetEnvironmentVariable("PERIAPSIS_MOD_CORPUS");
        return root is not null && Directory.Exists(Path.Combine(root, "GameData")) ? root : null;
    }

    private static string DocPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Periapsis.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "docs", "43-mod-compatibility.md");
    }

    private static IReadOnlyList<ModCensusRow> SampleRows() => new[]
    {
        new ModCensusRow("ModAlpha", "Mod Alpha", "1.2.3", 5, 2, new[] { new KeyValuePair<string, int>("ModuleX", 2) }),
        new ModCensusRow("SoloLib", "SoloLib", "-", 0, 0, Array.Empty<KeyValuePair<string, int>>()),
    };

    [Fact]
    public void Every_note_uses_a_known_status()
    {
        foreach (var status in new[] { "Works", "Works with gaps", "Broken", "Not loaded" })
            Assert.Contains(status, ModCompatibilityNotes.Statuses);
        Assert.Equal(4, ModCompatibilityNotes.Statuses.Count);
    }

    [Fact]
    public void The_table_has_a_row_per_folder_a_header_and_a_totals_line_and_a_mod_with_no_note_makes_it_throw()
    {
        var tableRows = new[]
        {
            new ModCensusRow("SCANsat", "SCANsat", "21.1.0.0", 20, 0, Array.Empty<KeyValuePair<string, int>>()),
            new ModCensusRow("Firespitter", "Firespitter", "7.17.0", 83, 59, new[] { new KeyValuePair<string, int>("FSwing", 4) }),
        };
        var block = ModCompatibilityDoc.Block(tableRows);
        // Plan 1728: the notes' status words are the table's; SCANsat is "Works with gaps" (its notes row, plan 1795), Firespitter is "Works with gaps" too (plan 1810).
        Assert.Contains("| `SCANsat` | 21.1.0.0 | Works with gaps | 20 | 0 | none |", block);
        Assert.Contains("| `Firespitter` | 7.17.0 | Works with gaps | 83 | 59 | `FSwing` (4) |", block);
        Assert.Contains("2 mod folders: Works 0, Works with gaps 2, Broken 0, Not loaded 0. Parts 103, of which 59 declare a module with no behaviour.", block);
        Assert.Throws<InvalidOperationException>(() => ModCompatibilityDoc.Block(SampleRows()));
    }

    [Fact]
    public void Apply_is_idempotent_and_detects_a_stale_table()
    {
        var rows = new[] { new ModCensusRow("SCANsat", "SCANsat", "21.1.0.0", 20, 0, Array.Empty<KeyValuePair<string, int>>()) };
        var template = "intro\n\n" + ModCompatibilityDoc.Markers + "\n\nouttro\n";
        Assert.True(ModCompatibilityDoc.IsStale(template, rows));
        var once = ModCompatibilityDoc.Apply(template, rows);
        Assert.Equal(once, ModCompatibilityDoc.Apply(once, rows));
        Assert.False(ModCompatibilityDoc.IsStale(once, rows));
        Assert.StartsWith("intro", once);
        Assert.EndsWith("outtro\n", once);
        var changed = new[] { new ModCensusRow("SCANsat", "SCANsat", "21.1.0.0", 21, 0, Array.Empty<KeyValuePair<string, int>>()) };
        Assert.True(ModCompatibilityDoc.IsStale(once, changed));
        Assert.Throws<InvalidOperationException>(() => ModCompatibilityDoc.Apply("no markers here", Array.Empty<ModCensusRow>()));
    }

    /// <summary>The census of the owner's mod copy: the committed table equals what the copy gives, and no folder lacks a note.</summary>
    [Trait("Tier", "Install")] // plan 2218: reads the whole mod copy (20 s)
    [ModCorpusFact]
    public void The_committed_table_matches_the_census_of_the_mod_copy()
    {
        var rows = ModCompatibilityDoc.Census(CorpusRoot()!);
        Assert.NotEmpty(rows);
        Assert.True(!ModCompatibilityDoc.IsStale(File.ReadAllText(DocPath()), rows),
            "docs/43-mod-compatibility.md is stale; run tools/modding-doc.ps1 -Mods <copy-root> -Write");
    }
}
