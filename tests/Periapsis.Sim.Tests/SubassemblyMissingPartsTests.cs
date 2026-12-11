// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2293: a subassembly that holds a part the install does not hold is listed with the missing parts (the list marks its tile, as a craft is marked, plan 2286) and
/// cannot be picked up: the editor reads it through the same refusal a craft load gets. Fixtures are hand-written; the names are ones no install holds.
/// </summary>
public class SubassemblyMissingPartsTests
{
    private static PartCatalogue Catalogue() => PartCatalogue.FromText("""
        PART
        {
            name = podPart
            mass = 0.8
            node_stack_top = 0,1,0, 0,1,0, 1
            node_stack_bottom = 0,-1,0, 0,-1,0, 1
        }
        """);

    /// <summary>A subassembly of a pod and a part the catalogue does not hold, hung beneath it.</summary>
    private const string WithMissingPart = """
        ship = Sub With Gone
        version = 1.0
        type = VAB
        vesselType = Debris
        PART
        {
            part = podPart_1
            pos = 0,0,0
            rot = 0,0,0,1
        }
        PART
        {
            part = goneTank_2
            pos = 0,-2,0
            rot = 0,0,0,1
            attN = top,podPart_1
        }

        """;

    /// <summary>A subassembly of stock parts only.</summary>
    private const string Whole = """
        ship = Sub Whole
        version = 1.0
        type = VAB
        vesselType = Debris
        PART
        {
            part = podPart_1
            pos = 0,0,0
            rot = 0,0,0,1
        }

        """;

    private static string FolderWith(params (string File, string Text)[] files)
    {
        var folder = Path.Combine(TestTemp.Root, "periapsis-2293-sub-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach (var (file, text) in files)
            File.WriteAllText(Path.Combine(folder, file), text);
        return folder;
    }

    [Fact]
    public void The_list_marks_a_subassembly_with_a_part_not_installed_and_names_the_part()
    {
        var folder = FolderWith(("gone.craft", WithMissingPart), ("whole.craft", Whole));

        var list = SubassemblyLibrary.List(folder, Catalogue());

        var gone = Assert.Single(list, s => s.Path.EndsWith("gone.craft", StringComparison.Ordinal));
        Assert.Equal(new[] { "goneTank" }, gone.MissingParts);
        Assert.NotNull(gone.Problem);
        Assert.Contains("goneTank", gone.Problem);
        var whole = Assert.Single(list, s => s.Path.EndsWith("whole.craft", StringComparison.Ordinal));
        Assert.Empty(whole.MissingParts ?? Array.Empty<string>());
        Assert.Null(whole.Problem);
    }

    [Fact]
    public void A_subassembly_with_a_part_not_installed_is_refused_when_read_for_placing()
    {
        var folder = FolderWith(("gone.craft", WithMissingPart), ("whole.craft", Whole));

        Assert.Null(EditorSubassembly.Instantiate(Path.Combine(folder, "gone.craft"), Catalogue(), out var problem));
        Assert.Contains("goneTank", problem);

        var branch = EditorSubassembly.Instantiate(Path.Combine(folder, "whole.craft"), Catalogue(), out var none);
        Assert.NotNull(branch);
        Assert.Equal("", none);
        Assert.Equal("podPart", branch!.RootPartName);
    }
}
