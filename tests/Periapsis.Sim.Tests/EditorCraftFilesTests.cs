// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 274: the editor's craft files, on a temp folder and two inline parts.</summary>
public class EditorCraftFilesTests
{
    private const string Parts = @"
PART
{
 name = podA
 rescaleFactor = 1
 node_stack_bottom = 0,-0.5,0,0,-1,0,1
 attachRules = 1,0,1,1,0
}
PART
{
 name = tankA
 rescaleFactor = 1
 node_stack_top = 0,1,0,0,1,0,1
 node_stack_bottom = 0,-1,0,0,-1,0,1
 attachRules = 1,1,1,1,0
}
";

    [Theory]
    [InlineData("My Ship", "My Ship")]
    [InlineData("", "untitled")]
    [InlineData("../../evil", "evil")]
    [InlineData("a.b/c", "a_b_c")]
    [InlineData("...", "untitled")]
    public void Ship_names_become_safe_file_names(string name, string expected) =>
        Assert.Equal(expected, EditorCraftFiles.SanitiseFileName(name));

    [Fact]
    public void A_saved_draft_loads_back_with_the_same_entries_and_poses()
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var pod = catalogue.ByName["podA"];
        var tank = catalogue.ByName["tankA"];
        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot("podA");
        draft.Attach(podId, pod.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom"), "tankA", tank.GetAttachmentNodes().First(n => n.Key == "node_stack_top"));

        var directory = Path.Combine(TestTemp.Root, "periapsis-274-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = EditorCraftFiles.Save(draft, catalogue, "Round Trip", directory);
            Assert.Equal(Path.Combine(directory, "Round Trip.craft"), path);
            var loaded = EditorCraftFiles.Load(path, catalogue, out _, out var error);
            Assert.True(loaded is not null, error);
            Assert.Equal(2, loaded!.Entries.Count);
            Assert.Equal("podA", loaded.Entries[0].PartName);
            Assert.Equal("tankA", loaded.Entries[1].PartName);
            Assert.True(System.Math.Abs(loaded.Entries[1].AssemblyPose.Position.Y - -1.5) < 1e-9);
            Assert.Equal(loaded.Entries[0].EntryId, loaded.Entries[1].ParentEntryId);

            var launch = EditorCraftFiles.WriteLaunch(draft, catalogue, Path.Combine(directory, "Editor"));
            Assert.Equal("launch.craft", Path.GetFileName(launch));
            Assert.NotNull(EditorCraftFiles.Load(launch, catalogue, out _, out _));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void The_launch_file_carries_the_crafts_own_name_so_the_vessel_is_called_by_it()
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("podA");
        var directory = Path.Combine(TestTemp.Root, "periapsis-777-" + Guid.NewGuid().ToString("N"));
        try
        {
            var named = EditorCraftFiles.WriteLaunch(draft, catalogue, directory, "station2");
            Assert.Equal("station2", EditorCraftFiles.ShipNameOf(File.ReadAllText(named)));
            // A craft nobody named keeps the placeholder; a placeholder name does not become a vessel's.
            Assert.Equal(EditorCraftFiles.LaunchShipName, EditorCraftFiles.ShipNameOf(File.ReadAllText(EditorCraftFiles.WriteLaunch(draft, catalogue, directory, null))));
            Assert.Equal(EditorCraftFiles.LaunchShipName, EditorCraftFiles.ShipNameOf(File.ReadAllText(EditorCraftFiles.WriteLaunch(draft, catalogue, directory, EditorCraftFiles.UntitledShipName))));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_missing_or_broken_file_says_why()
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var directory = Path.Combine(TestTemp.Root, "periapsis-274-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var broken = Path.Combine(directory, "broken.craft");
            File.WriteAllText(broken, "PART\n{\n part = nothingHere_1\n}\n");
            // Plan 663: a craft that names only parts the catalogue lacks loads empty, with the notice, instead of failing.
            var empty = EditorCraftFiles.Load(broken, catalogue, out var warnings, out var error, out var missing);
            Assert.NotNull(empty);
            Assert.Empty(empty!.Entries);
            Assert.True(missing.Any);
            Assert.Contains("nothingHere", warnings[0]);
            Assert.Equal("", error);
            // A file that does not parse still says why (an orphan opening brace refuses the file; a block left open at its end is dropped instead, plan 1779).
            var garbage = Path.Combine(directory, "garbage.craft");
            File.WriteAllText(garbage, "PART\n{\n part = x\n}\n{\n part = y\n");
            Assert.Null(EditorCraftFiles.Load(garbage, catalogue, out _, out error));
            Assert.False(string.IsNullOrEmpty(error));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
