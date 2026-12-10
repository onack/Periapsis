// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 532: the pause menu's "Save as": name cleaning, the file it writes, the list it joins and the round trip. Expected values are hand-written.</summary>
public class NamedSave532Tests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-532-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [Theory]
    [InlineData("Before the burn", "Before the burn")]
    [InlineData("  spaced   out  ", "spaced out")]
    [InlineData("a/b\\c", "a_b_c")]
    [InlineData("mun: orbit?", "mun_ orbit_")]
    [InlineData("..\\..\\evil", "_.._evil")]
    [InlineData("name...", "name")]
    [InlineData("con", "_con")]
    [InlineData("NUL.txt", "_NUL.txt")]
    [InlineData("", "")]
    [InlineData("///", "")]
    public void Sanitize_gives_a_safe_file_name(string typed, string expected) => Assert.Equal(expected, SavePointNames.Sanitize(typed));

    [Fact]
    public void Sanitize_caps_the_length_and_never_leaves_a_separator()
    {
        var name = SavePointNames.Sanitize(new string('x', 200) + "/y");
        Assert.Equal(SavePointNames.MaxLength, name.Length);
        Assert.True(name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    [Fact]
    public void A_named_save_is_its_own_sfs_in_the_games_folder_and_is_listed()
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Named");
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        var result = FlightSaveService.NamedSave(folder, slug, "Before: burn", session, null);
        Assert.True(result.Saved);
        Assert.Equal("Saved as Before_ burn", result.Message);
        Assert.True(File.Exists(Path.Combine(_root, slug, "Before_ burn.sfs")));
        Assert.True(SavePointNames.Exists(folder, slug, "Before_ burn"));
        Assert.Contains("Before_ burn", folder.ListSavePoints(slug).Select(p => p.Name));
        Assert.False(File.Exists(Path.Combine(_root, slug, "persistent.sfs")));

        // A named save after the flight has run round-trips the flight state.
        for (var i = 0; i < 3; i++)
            session.Step(1.0);
        Assert.True(FlightSaveService.NamedSave(folder, slug, "trip", session, null).Saved);
        var point = Assert.Single(folder.ListSavePoints(slug), p => p.Name == "trip");
        Assert.Equal(session.UniversalTime, point.Meta.UniversalTime, 6);
        var content = FlightSavePoint.Read(folder, slug, "trip");
        Assert.NotNull(content);
        Assert.Equal(session.World.ToFlightSaveText(), content!.SfsText);
    }

    [Fact]
    public void A_name_the_game_writes_itself_or_an_empty_one_is_refused_and_writes_nothing()
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Refuse");
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        Assert.Equal(FlightSaveOutcome.Failed, FlightSaveService.NamedSave(folder, slug, "Quicksave", session, null).Outcome);
        Assert.Equal(FlightSaveOutcome.Failed, FlightSaveService.NamedSave(folder, slug, "persistent", session, null).Outcome);
        Assert.Equal(FlightSaveOutcome.Failed, FlightSaveService.NamedSave(folder, slug, "  ", session, null).Outcome);
        Assert.Empty(folder.ListSavePoints(slug));

        // With no game or no session a named save is skipped.
        Assert.Equal(FlightSaveOutcome.Skipped, FlightSaveService.NamedSave(folder, null, "x", session, null).Outcome);
        Assert.Equal(FlightSaveOutcome.Skipped, FlightSaveService.NamedSave(folder, "g", "x", null, null).Outcome);
    }
}
