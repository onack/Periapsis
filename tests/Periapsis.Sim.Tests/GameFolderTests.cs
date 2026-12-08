// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Threading;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

public class GameFolderTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly GameFolder _folder;

    public GameFolderTests()
    {
        _tempRoot = Path.Combine(TestTemp.Root, "periapsis-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
        _folder = new GameFolder(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, true); } catch { }
    }

    [Fact]
    public void The_mod_list_of_a_game_is_stored_in_its_folder()
    {
        var slug = _folder.CreateGame("Modded");
        Assert.Null(_folder.ReadMods(slug));
        Assert.True(_folder.WriteMods(slug, new Periapsis.Data.Content.ModSet(new[] { "ModB", "ModA" })));
        Assert.Equal(new[] { "ModA", "ModB" }, _folder.ReadMods(slug)!.Folders);
        Assert.True(File.Exists(Path.Combine(_tempRoot, slug, "mods.txt")));
        Assert.False(_folder.WriteMods("no-such-game", new Periapsis.Data.Content.ModSet(Array.Empty<string>())));
        // The list is not a save point.
        Assert.Empty(_folder.ListSavePoints(slug));
    }

    [Fact]
    public void A_save_records_the_mods_loaded_now_so_a_load_with_them_is_not_asked_about()
    {
        // Plan 1704. Installed: ModAlpha, ModBeta, ModGamma. Set A = {Alpha, Beta}, set B = {Alpha, Gamma}.
        var installed = new[] { "ModAlpha", "ModBeta", "ModGamma" };
        var a = new Periapsis.Data.Content.ModSet(new[] { "ModAlpha", "ModBeta" });
        var b = new Periapsis.Data.Content.ModSet(new[] { "ModAlpha", "ModGamma" });
        var meta = new GameSave(10.0, 0, "Flight");
        var slug = _folder.CreateGame("Grows its mods");

        // Save with A loaded: the game's list is A, and loading with A is silent.
        _folder.WriteSavePoint(slug, "first", "sfs", meta, null, a);
        Assert.Equal(a, _folder.ReadMods(slug));
        Assert.True(Periapsis.Data.Content.ModSetDiff.Compare(_folder.ReadMods(slug), installed, a).IsEmpty);

        // Load with B (Load anyway), then save: the list becomes B, so loading with B is silent and loading with A is asked about.
        _folder.WriteSavePoint(slug, "second", "sfs", meta, null, b);
        Assert.Equal(b, _folder.ReadMods(slug));
        Assert.True(Periapsis.Data.Content.ModSetDiff.Compare(_folder.ReadMods(slug), installed, b).IsEmpty);
        Assert.False(Periapsis.Data.Content.ModSetDiff.Compare(_folder.ReadMods(slug), installed, a).IsEmpty);

        // A save that names no set leaves the list as it is.
        _folder.WriteSavePoint(slug, "third", "sfs", meta);
        Assert.Equal(b, _folder.ReadMods(slug));
    }

    [Fact]
    public void The_hidden_parts_of_a_game_are_stored_in_its_folder_and_do_not_reach_another_game()
    {
        var slug = _folder.CreateGame("Hides");
        var other = _folder.CreateGame("Shows");
        Assert.Empty(_folder.ReadHiddenParts(slug));
        Assert.True(_folder.WriteHiddenParts(slug, new[] { "partB", "partA", "partB" }));
        Assert.Equal(new[] { "partA", "partB" }, _folder.ReadHiddenParts(slug).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Empty(_folder.ReadHiddenParts(other));
        Assert.Equal("partA\npartB\n", File.ReadAllText(Path.Combine(_tempRoot, slug, "hidden-parts.txt")));
        Assert.Empty(_folder.ListSavePoints(slug));
        Assert.True(_folder.WriteHiddenParts(slug, Array.Empty<string>()));
        Assert.False(File.Exists(Path.Combine(_tempRoot, slug, "hidden-parts.txt")));
        Assert.False(_folder.WriteHiddenParts("no-such-game", new[] { "x" }));
        Assert.Equal(new[] { "a", "b" }, Periapsis.Data.Content.HiddenPartList.Parse("# note\n a \n\nb\r\n").OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void CreateGame_WritesGameJson_AndReturnsUniqueSlug()
    {
        var slug = _folder.CreateGame("My Game");

        Assert.Equal("my-game", slug);
        Assert.True(File.Exists(Path.Combine(_tempRoot, "my-game", "game.json")));

        var game = _folder.TryGetGame(slug);
        Assert.NotNull(game);
        Assert.Equal("My Game", game!.Info.Name);
    }

    [Fact]
    public void CreateGame_HandlesCollisionWithSuffix()
    {
        var slug1 = _folder.CreateGame("Test");
        var slug2 = _folder.CreateGame("Test");

        Assert.NotEqual(slug1, slug2);
        Assert.Equal("test", slug1);
        Assert.Equal("test-1", slug2);
    }

    [Fact]
    public void SavePoint_RoundTrips_SfsSidecarAndCamera()
    {
        var slug = _folder.CreateGame("Save Test");
        var meta = new GameSave(12345.0, 3, "Flight");
        var sfs = "FLIGHTSTATE { ut = 12345 }";
        var camera = "orbitMetres = 500000\npitch = 30\nyaw = 45\n";

        _folder.WriteSavePoint(slug, "persistent", sfs, meta, camera);

        var readSfs = _folder.ReadSavePointSfs(slug, "persistent");
        Assert.Equal(sfs, readSfs);

        var readCamera = _folder.ReadSavePointCamera(slug, "persistent");
        Assert.Equal(camera, readCamera);

        var savePoints = _folder.ListSavePoints(slug);
        Assert.Single(savePoints);
        Assert.Equal("persistent", savePoints[0].Name);
        Assert.Equal(12345.0, savePoints[0].Meta.UniversalTime);
        Assert.Equal(3, savePoints[0].Meta.VesselCount);
    }

    [Fact]
    public void ListSavePoints_OrderedNewestFirst()
    {
        var slug = _folder.CreateGame("Order Test");

        var meta1 = new GameSave(100, 1, "Flight");
        _folder.WriteSavePoint(slug, "save1", "sfs1", meta1);

        Thread.Sleep(50);

        var meta2 = new GameSave(200, 2, "Flight");
        _folder.WriteSavePoint(slug, "save2", "sfs2", meta2);

        var points = _folder.ListSavePoints(slug);
        Assert.Equal(2, points.Count);
        Assert.Equal("save2", points[0].Name);
        Assert.Equal("save1", points[1].Name);
    }

    [Fact]
    public void ListSavePoints_SkipsSidecarWithoutSfs()
    {
        var slug = _folder.CreateGame("No Sfs Test");
        var gameDir = _folder.GameDirectoryPath(slug);

        var meta = new GameSave(100, 1, "Flight");
        _folder.WriteSavePoint(slug, "orphan", "sfs", meta);

        // Delete the .sfs to simulate an incomplete save point
        File.Delete(Path.Combine(gameDir, "orphan.sfs"));

        var points = _folder.ListSavePoints(slug);
        Assert.Empty(points);
    }

    [Fact]
    public void IsReservedName_BlocksPersistentAndQuicksave()
    {
        Assert.True(GameFolder.IsReservedName("persistent"));
        Assert.True(GameFolder.IsReservedName("quicksave"));
        Assert.True(GameFolder.IsReservedName("Persistent"));
        Assert.False(GameFolder.IsReservedName("mysave"));
    }

    [Fact]
    public void ListCraft_PerFacility_NewestFirst()
    {
        var slug = _folder.CreateGame("Craft Test");

        var vabDir = _folder.ShipsVabPath(slug);
        Directory.CreateDirectory(vabDir);
        File.WriteAllText(Path.Combine(vabDir, "old.craft"), "old");
        Thread.Sleep(50);
        File.WriteAllText(Path.Combine(vabDir, "new.craft"), "new");

        var sphDir = _folder.ShipsSphPath(slug);
        Directory.CreateDirectory(sphDir);
        File.WriteAllText(Path.Combine(sphDir, "plane.craft"), "plane");

        var vabCraft = _folder.ListCraft(slug, "VAB");
        Assert.Equal(2, vabCraft.Count);
        Assert.Equal("new.craft", vabCraft[0].Name);
        Assert.Equal("old.craft", vabCraft[1].Name);

        var sphCraft = _folder.ListCraft(slug, "SPH");
        Assert.Single(sphCraft);
        Assert.Equal("plane.craft", sphCraft[0].Name);
    }

    [Fact]
    public void ListCraft_leaves_out_the_loose_parts_sidecar_of_a_craft()
    {
        // Plan 2189: <craft>.loose.craft holds a building's loose parts beside the craft; it is not a craft of its own.
        var slug = _folder.CreateGame("Sidecar Test");
        var vabDir = _folder.ShipsVabPath(slug);
        Directory.CreateDirectory(vabDir);
        File.WriteAllText(Path.Combine(vabDir, "Rocket.craft"), "craft");
        File.WriteAllText(Path.Combine(vabDir, "Rocket.loose.craft"), "loose");

        var listed = _folder.ListCraft(slug, "VAB");

        Assert.Single(listed);
        Assert.Equal("Rocket.craft", listed[0].Name);
    }

    [Fact]
    public void DeleteGame_RemovesOnlyThatGame()
    {
        var slug1 = _folder.CreateGame("Keep");
        var slug2 = _folder.CreateGame("Delete");

        _folder.DeleteGame(slug2);

        Assert.NotNull(_folder.TryGetGame(slug1));
        Assert.Null(_folder.TryGetGame(slug2));
        Assert.False(Directory.Exists(_folder.GameDirectoryPath(slug2)));
    }

    [Fact]
    public void SavePointThumbnail_IsBesideTheSfs_GoneWithTheSavePoint_AndStaleOnRewrite()
    {
        var slug = _folder.CreateGame("Thumb");
        var meta = new GameSave(100, 1, "Flight");
        _folder.WriteSavePoint(slug, "snap", "sfs", meta);
        var thumb = _folder.SavePointThumbnailPath(slug, "snap");
        Assert.Equal(Path.Combine(_folder.GameDirectoryPath(slug), "snap.png"), thumb);

        File.WriteAllBytes(thumb, new byte[] { 1, 2, 3 });
        // A save under the same name makes the old picture wrong (it shows another moment): the head writes the new one after the save.
        _folder.WriteSavePoint(slug, "snap", "sfs2", meta);
        Assert.False(File.Exists(thumb));

        File.WriteAllBytes(thumb, new byte[] { 1, 2, 3 });
        _folder.DeleteSavePoint(slug, "snap");
        Assert.False(File.Exists(thumb));
        Assert.Single(Directory.GetFiles(_folder.GameDirectoryPath(slug)), f => f.EndsWith("game.json", StringComparison.Ordinal));
    }

    [Fact]
    public void DeleteSavePoint_RemovesFilesNotGame()
    {
        var slug = _folder.CreateGame("SP Delete");
        var meta = new GameSave(100, 1, "Flight");
        _folder.WriteSavePoint(slug, "mysave", "sfs", meta, "camera");

        _folder.DeleteSavePoint(slug, "mysave");

        var gameDir = _folder.GameDirectoryPath(slug);
        Assert.False(File.Exists(Path.Combine(gameDir, "mysave.sfs")));
        Assert.False(File.Exists(Path.Combine(gameDir, "mysave.meta.json")));
        Assert.False(File.Exists(Path.Combine(gameDir, "mysave.camera.cfg")));

        // Game itself still exists
        Assert.NotNull(_folder.TryGetGame(slug));
    }

    [Fact]
    public void EnumerateGames_ReturnsAllGames()
    {
        _folder.CreateGame("Alpha");
        _folder.CreateGame("Beta");
        _folder.CreateGame("Gamma");

        var games = _folder.EnumerateGames();
        Assert.Equal(3, games.Count);
    }

    [Fact]
    public void WriteSavePoint_UpdatesGameJsonLastSavePoint()
    {
        var slug = _folder.CreateGame("Last Save");
        var meta = new GameSave(100, 1, "Flight");
        _folder.WriteSavePoint(slug, "persistent", "sfs", meta);

        var game = _folder.TryGetGame(slug);
        Assert.NotNull(game);
        Assert.Equal("persistent", game!.Info.LastSavePoint);
    }

    [Fact]
    public void Resume_enters_the_persistent_save_when_a_quicksave_is_newer()
    {
        // Plan 1741. The quicksave is the newest save point, so ListSavePoints()[0] is the quicksave; Resume must still pick the persistent save.
        var slug = _folder.CreateGame("Resume game");
        _folder.WriteSavePoint(slug, GameFolder.PersistentName, "persistent-sfs", new GameSave(100.0, 0, "Flight"));
        Thread.Sleep(50);
        _folder.WriteSavePoint(slug, GameFolder.QuicksaveName, "quicksave-sfs", new GameSave(200.0, 0, "Flight"));
        Assert.Equal(GameFolder.QuicksaveName, _folder.ListSavePoints(slug)[0].Name);

        var resume = _folder.FindResumePoint();
        Assert.NotNull(resume);
        Assert.Equal(slug, resume!.Value.Game.Slug);
        Assert.Equal(GameFolder.PersistentName, resume.Value.Point.Name);
    }

    [Fact]
    public void Resume_passes_over_a_game_with_only_manual_saves_and_gives_nothing_when_no_game_has_a_persistent_save()
    {
        // Plan 1741. The manual-only game was played most recently; Resume skips it and takes the older game's persistent save.
        var persistentSlug = _folder.CreateGame("Persistent game");
        _folder.WriteSavePoint(persistentSlug, GameFolder.PersistentName, "persistent-sfs", new GameSave(100.0, 0, "Flight"));
        Thread.Sleep(50);
        var manualSlug = _folder.CreateGame("Manual game");
        _folder.WriteSavePoint(manualSlug, GameFolder.QuicksaveName, "quicksave-sfs", new GameSave(200.0, 0, "Flight"));
        _folder.WriteSavePoint(manualSlug, "named-point", "named-sfs", new GameSave(300.0, 0, "Flight"));
        Thread.Sleep(50);
        _folder.TouchLastPlayed(manualSlug);

        var resume = _folder.FindResumePoint();
        Assert.NotNull(resume);
        Assert.Equal(persistentSlug, resume!.Value.Game.Slug);
        Assert.Equal(GameFolder.PersistentName, resume.Value.Point.Name);

        var manualOnly = new GameFolder(Path.Combine(_tempRoot, "manual-only"));
        var onlySlug = manualOnly.CreateGame("Only manual");
        manualOnly.WriteSavePoint(onlySlug, GameFolder.QuicksaveName, "quicksave-sfs", new GameSave(200.0, 0, "Flight"));
        Assert.Null(manualOnly.FindResumePoint());
    }
}
