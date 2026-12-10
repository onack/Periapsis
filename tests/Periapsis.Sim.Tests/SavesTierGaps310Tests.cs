// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 310: the autosave cadence, the flight-save orchestration, the revert rule, the facility tier read and the game-name rules both heads share. Expected values are hand-written.</summary>
public class SavesTierGaps310Tests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-310-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    // ---- autosave policy -------------------------------------------------------------------------------------------------------

    [Fact]
    public void Policy_is_due_at_exactly_the_interval_and_again_one_interval_later()
    {
        Assert.Equal(300.0, AutosavePolicy.DefaultIntervalSeconds);
        Assert.Equal(300.0, new AutosavePolicy().IntervalSeconds);
        var policy = new AutosavePolicy();
        var fired = new List<int>();
        for (var second = 1; second <= 650; second++)
        {
            if (policy.Tick(1.0))
                fired.Add(second);
        }
        Assert.Equal(new[] { 300, 600 }, fired);
        // Not due one tick before the interval.
        var early = new AutosavePolicy();
        Assert.False(early.Tick(299.0));
        Assert.True(early.Tick(1.0));
    }

    [Fact]
    public void Policy_with_a_zero_interval_never_fires_and_a_changed_interval_applies_at_once()
    {
        var policy = new AutosavePolicy(0.0);
        Assert.False(policy.Tick(10000.0));
        policy.IntervalSeconds = 5.0;
        Assert.False(policy.Tick(4.0));
        Assert.True(policy.Tick(1.0));
        // A negative step is ignored, and reset restarts the count.
        var counted = new AutosavePolicy(10.0);
        Assert.False(counted.Tick(-5.0));
        Assert.False(counted.Tick(9.0));
        counted.Reset();
        Assert.False(counted.Tick(9.0));
        Assert.True(counted.Tick(1.0));
    }

    // ---- flight save service ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Quicksave_without_an_active_game_writes_into_the_sandbox_game_and_says_so()
    {
        var folder = new GameFolder(_root);
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        var result = FlightSaveService.Quicksave(folder, null, session, null);
        Assert.True(result.Saved);
        Assert.Equal("sandbox", result.GameSlug);
        Assert.Equal("Quicksaved", result.Message);
        Assert.Equal(new[] { GameFolder.QuicksaveName }, folder.ListSavePoints("sandbox").Select(p => p.Name).ToArray());
        // With no session the quicksave is skipped silently and creates no game.
        var empty = new GameFolder(Path.Combine(_root, "no-session"));
        var skipped = FlightSaveService.Quicksave(empty, null, null, null);
        Assert.Equal(FlightSaveOutcome.Skipped, skipped.Outcome);
        Assert.Null(skipped.Message);
        Assert.Empty(empty.EnumerateGames());
    }

    [Fact]
    public void Quicksave_into_an_active_game_touches_only_that_game()
    {
        var folder = new GameFolder(_root);
        var mine = folder.CreateGame("Mine");
        var other = folder.CreateGame("Other");
        var result = FlightSaveService.Quicksave(folder, mine, TestCraftHelper.CreateSession(spawnOnPad: false), null);
        Assert.True(result.Saved);
        Assert.Equal(mine, result.GameSlug);
        Assert.Single(folder.ListSavePoints(mine));
        Assert.Empty(folder.ListSavePoints(other));
        Assert.Null(folder.TryGetGame("sandbox"));
    }

    [Fact]
    public void Quickload_says_no_quicksave_until_one_exists_then_names_the_game()
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Loadable");
        Assert.Equal(new QuickloadResult(false, null, "No quicksave yet"), FlightSaveService.Quickload(folder, null));
        Assert.Equal(new QuickloadResult(false, slug, "No quicksave yet"), FlightSaveService.Quickload(folder, slug));
        Assert.True(FlightSaveService.Quicksave(folder, slug, TestCraftHelper.CreateSession(spawnOnPad: false), null).Saved);
        Assert.Equal(new QuickloadResult(true, slug, "Quickloaded"), FlightSaveService.Quickload(folder, slug));
    }

    [Fact]
    public void Autosave_writes_the_persistent_save_point_with_the_sessions_ut_and_no_message()
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Auto");
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        for (var i = 0; i < 3; i++)
            session.Step(1.0);
        var result = FlightSaveService.Autosave(folder, slug, createSandboxIfNone: false, skipWhenNoVessels: false, session, null);
        Assert.True(result.Saved);
        Assert.Null(result.Message);
        var point = Assert.Single(folder.ListSavePoints(slug));
        Assert.Equal(GameFolder.PersistentName, point.Name);
        Assert.Equal(session.UniversalTime, point.Meta.UniversalTime, 6);
        // Without a game the autosave is skipped, or creates the sandbox when asked to.
        var none = new GameFolder(Path.Combine(_root, "auto-none"));
        Assert.Equal(FlightSaveOutcome.Skipped, FlightSaveService.Autosave(none, null, createSandboxIfNone: false, skipWhenNoVessels: false, session, null).Outcome);
        Assert.Empty(none.EnumerateGames());
        var made = FlightSaveService.Autosave(none, null, createSandboxIfNone: true, skipWhenNoVessels: false, session, null);
        Assert.True(made.Saved);
        Assert.Equal("sandbox", made.GameSlug);
        Assert.Single(none.ListSavePoints("sandbox"));
    }

    // ---- revert rule -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Runway", SpawnSite.Pad, SpawnSite.Runway)]
    [InlineData("Pad", SpawnSite.Runway, SpawnSite.Pad)]
    [InlineData(null, SpawnSite.Runway, SpawnSite.Runway)]
    [InlineData("", SpawnSite.Pad, SpawnSite.Pad)]
    [InlineData("Helipad", SpawnSite.Runway, SpawnSite.Runway)]
    public void Revert_site_is_the_saved_one_when_it_names_a_site_else_the_last_one(string? saved, SpawnSite last, SpawnSite expected) =>
        Assert.Equal(expected, RevertRule.ResolveSite(saved, last));

    [Fact]
    public void Revert_target_needs_a_craft_and_reports_why_not()
    {
        Assert.False(RevertRule.TryResolve(null, "Pad", SpawnSite.Pad, null, out _, out var reason));
        Assert.Equal("Cannot revert: the craft file is not known", reason);
        Assert.False(RevertRule.TryResolve("a.craft", "Pad", SpawnSite.Pad, _ => false, out _, out reason));
        Assert.Equal(RevertRule.NoCraftMessage, reason);

        Assert.True(RevertRule.TryResolve("a.craft", "Runway", SpawnSite.Pad, _ => true, out var target, out reason));
        Assert.Null(reason);
        Assert.Equal(new RevertTarget("a.craft", SpawnSite.Runway), target);
        Assert.True(RevertRule.TryResolve("b.craft", null, SpawnSite.Runway, null, out target, out _));
        Assert.Equal(new RevertTarget("b.craft", SpawnSite.Runway), target);
        Assert.True(RevertRule.FromRunway("Runway", SpawnSite.Pad));
        Assert.False(RevertRule.FromRunway(null, SpawnSite.Pad));
    }

    // ---- facility tier ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    [InlineData(9, 3)]
    public void Facility_tier_is_read_from_game_json_and_clamped_to_1_to_3(int stored, int expected)
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Tiered");
        var game = folder.TryGetGame(slug)!;
        game.Info.FacilityTier = stored;
        folder.WriteGameInfo(slug, game.Info);
        Assert.Equal(expected, folder.ReadFacilityTier(slug, 3, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void Facility_tier_falls_back_when_there_is_no_slug_or_no_such_game_and_reports_a_broken_file()
    {
        var folder = new GameFolder(_root);
        Assert.Equal(3, folder.ReadFacilityTier(null, 3, out _));
        Assert.Equal(2, folder.ReadFacilityTier("", 2, out _));
        Assert.Equal(2, folder.ReadFacilityTier("missing", 2, out var error));
        Assert.Null(error);
        var slug = folder.CreateGame("Broken");
        File.WriteAllText(Path.Combine(folder.GameDirectoryPath(slug), "game.json"), "{ not json");
        Assert.Equal(3, folder.ReadFacilityTier(slug, 3, out _));
    }

    // ---- game names ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Game_name_lookup_ignores_case_and_surrounding_spaces()
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Alpha Station");
        Assert.Equal(slug, folder.FindGameByName("  alpha STATION ")!.Slug);
        Assert.Null(folder.FindGameByName("Alpha"));
    }

    [Fact]
    public void Deleting_a_game_by_name_removes_only_that_games_folder()
    {
        var folder = new GameFolder(_root);
        var keep = folder.CreateGame("Keep");
        var drop = folder.CreateGame("Drop");
        folder.WriteSavePoint(drop, "p", "x", new GameSave(1.0, 1, "Flight"));
        folder.WriteSavePoint(keep, "p", "y", new GameSave(2.0, 1, "Flight"));

        Assert.True(folder.DeleteGameByName("drop"));
        Assert.False(Directory.Exists(folder.GameDirectoryPath(drop)));
        Assert.True(Directory.Exists(folder.GameDirectoryPath(keep)));
        Assert.Single(folder.ListSavePoints(keep));
        Assert.False(folder.DeleteGameByName("drop"));
        Assert.Equal(new[] { "Keep" }, folder.EnumerateGames().Select(g => g.Info.Name).ToArray());
    }
}
