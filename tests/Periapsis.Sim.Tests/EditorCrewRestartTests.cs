// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1270: the crew chosen in a building survives a restart of the game (a file beside the autosave).</summary>
public sealed class EditorCrewRestartTests
{
    private static CrewRoster Roster(params string[] scientists)
    {
        var list = new System.Collections.Generic.List<CrewMember> { new("Ada", CrewRole.Pilot, CrewStatus.Available) };
        foreach (var s in scientists)
            list.Add(new CrewMember(s, CrewRole.Scientist, CrewStatus.Available));
        return new CrewRoster(list);
    }

    // A probe core (no seats) and a lab (two seats), as the owner's station craft.
    private static EditorAssemblyDraft StationDraft()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("hecs");
        draft.PlaceFree("lab", Pose.Identity);
        draft.PlaceFree("hitchhiker", Pose.Identity);
        return draft;
    }

    private static int Capacity(string name) => name == "lab" ? 2 : name == "hitchhiker" ? 4 : 0;

    [Fact]
    public void Empty_hitchhiker_seats_and_named_lab_scientists_both_survive()
    {
        var dir = TempDir();
        try
        {
            var draft = StationDraft();
            var before = new EditorCrewAssignment(Roster("Cy", "Di"));
            before.Set(1, 0, 2, "Cy");
            before.Set(1, 1, 2, "Di");
            for (var s = 0; s < 4; s++)
                before.Set(2, s, 4, EditorCrewAssignment.Empty);
            EditorCrewFile.Write(dir, EditorFacility.VAB, before.LaunchManifest(draft, Capacity));
            var after = new EditorCrewAssignment(Roster("Cy", "Di"));
            after.Restore(EditorCrewFile.Read(dir, EditorFacility.VAB), draft, Capacity);
            Assert.Equal(new[] { "Cy", "Di" }, after.SeatsOf(1, 2));
            Assert.Equal(new[] { "(empty)", "(empty)", "(empty)", "(empty)" }, after.SeatsOf(2, 4));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    private static string TempDir() => Path.Combine(TestTemp.Root, "periapsis-1270-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_scientist_who_is_gone_falls_back_to_the_default_fill()
    {
        var dir = TempDir();
        try
        {
            var draft = StationDraft();
            var before = new EditorCrewAssignment(Roster("Cy", "Di"));
            before.Set(1, 0, 2, "Cy");
            before.Set(1, 1, 2, "Di");
            EditorCrewFile.Write(dir, EditorFacility.VAB, before.LaunchManifest(draft, Capacity));
            var after = new EditorCrewAssignment(Roster("Di")); // Cy is no longer available
            after.Restore(EditorCrewFile.Read(dir, EditorFacility.VAB), draft, Capacity);
            Assert.Equal(new[] { EditorCrewAssignment.Auto, "Di" }, after.SeatsOf(1, 2));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Saved_identity_survives_the_restart_so_a_save_does_not_ask_but_a_cleared_or_other_craft_does()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            var craft = Path.Combine(dir, "Station.craft");
            File.WriteAllText(craft, "x");
            var other = Path.Combine(dir, "Other.craft");
            File.WriteAllText(other, "x");
            EditorCrewFile.Write(dir, EditorFacility.VAB, null, craft, "Station"); // no crew chosen: the identity alone keeps the file
            var saved = EditorCrewFile.ReadSaved(dir, EditorFacility.VAB);
            Assert.Equal((craft, "Station"), saved);
            Assert.False(EditorCraftFiles.SaveNeedsOverwriteConfirm(craft, saved!.Value.Path)); // after the restart: own file, no question
            Assert.True(EditorCraftFiles.SaveNeedsOverwriteConfirm(craft, null)); // after Clear: asks
            Assert.True(EditorCraftFiles.SaveNeedsOverwriteConfirm(other, saved.Value.Path)); // another craft over an existing name: asks
            Assert.False(EditorCraftFiles.SaveNeedsOverwriteConfirm(Path.Combine(dir, "New.craft"), null)); // a new name: no file, no question
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Back_to_the_default_fill_removes_the_file()
    {
        var dir = TempDir();
        try
        {
            EditorCrewFile.Write(dir, EditorFacility.VAB, new System.Collections.Generic.Dictionary<int, System.Collections.Generic.IReadOnlyList<string>> { [1] = new[] { "Cy", "(empty)" } });
            Assert.NotNull(EditorCrewFile.Read(dir, EditorFacility.VAB));
            EditorCrewFile.Write(dir, EditorFacility.VAB, null);
            Assert.Null(EditorCrewFile.Read(dir, EditorFacility.VAB));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}

/// <summary>Plan 1270: a crew choice alone is noticed as a change (the periodic autosave then writes the crew file).</summary>
public sealed class EditorChangeWatchTests
{
    [Fact]
    public void A_crew_choice_changes_the_stamp_and_is_seen_once()
    {
        var crew = new EditorCrewAssignment(new CrewRoster(new[] { new CrewMember("Ada", CrewRole.Pilot, CrewStatus.Available) }));
        var watch = new EditorChangeWatch();
        Assert.True(watch.Changed(crew.Version)); // the first look
        Assert.False(watch.Changed(crew.Version)); // nothing since
        Assert.True(crew.Set(0, 0, 1, EditorCrewAssignment.Empty));
        Assert.True(watch.Changed(crew.Version)); // a seat choice
        Assert.False(watch.Changed(crew.Version));
        crew.Reset();
        Assert.True(watch.Changed(crew.Version)); // back to the default fill
    }
}
