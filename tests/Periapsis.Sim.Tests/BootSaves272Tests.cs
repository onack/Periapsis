// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 272: the save rules both heads share. Expected values are written into the fixtures, not read back from the code under test.
/// </summary>
[Collection(SerialCollection.Name)] // sets the saves-root environment variable
public class BootSaves272Tests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-272-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [Fact]
    public void Camera_pose_round_trips_through_the_cfg_text()
    {
        var pose = new FlightCameraPose(37.25, 0.3f, -1.5f);
        var text = pose.ToCfg();
        Assert.Contains("orbitMetres = 37.25", text);
        var back = FlightCameraPose.TryParse(text);
        Assert.NotNull(back);
        Assert.Equal(37.25, back!.Value.OrbitMetres, 9);
        Assert.Equal(0.3f, back.Value.Pitch, 6);
        Assert.Equal(-1.5f, back.Value.Yaw, 6);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nonsense")]
    [InlineData("orbitMetres = 0\npitch = 0\nyaw = 0\n")]
    [InlineData("orbitMetres = 5\npitch = 0\n")]
    public void Camera_pose_parse_gives_null_for_unusable_text(string? text) => Assert.Null(FlightCameraPose.TryParse(text));

    [Fact]
    public void Sandbox_rule_reuses_the_existing_game_and_new_game_naming_picks_the_next_free_slug()
    {
        var folder = new GameFolder(_root);
        var first = folder.FindOrCreateSandbox();
        Assert.Equal("sandbox", first);
        Assert.Equal(first, folder.FindOrCreateSandbox());
        Assert.Single(folder.EnumerateGames());

        // Merged from New_game_naming_picks_the_next_free_slug (after the single-game check above).
        Assert.Equal("my-game", folder.CreateGame("My Game"));
        Assert.Equal("my-game-1", folder.CreateGame("My Game"));
        Assert.Equal("my-game-2", folder.CreateGame("My Game"));
    }

    [Fact]
    public void Saves_root_override_wins_and_the_environment_variable_comes_second()
    {
        Assert.Equal(Path.GetFullPath(_root), SavesLocation.ResolveForCurrentOs(_root));
        var previous = Environment.GetEnvironmentVariable(SavesLocation.EnvSavesRoot);
        try
        {
            var viaEnv = Path.Combine(_root, "env");
            Environment.SetEnvironmentVariable(SavesLocation.EnvSavesRoot, viaEnv);
            Assert.Equal(Path.GetFullPath(viaEnv), SavesLocation.ResolveForCurrentOs());
            Assert.Equal(Path.GetFullPath(_root), SavesLocation.ResolveForCurrentOs(_root));
        }
        finally
        {
            Environment.SetEnvironmentVariable(SavesLocation.EnvSavesRoot, previous);
        }
    }

    [Fact]
    public void Save_point_written_then_read_gives_the_same_vessels_ut_and_camera()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        for (var i = 0; i < 3; i++)
            session.Step(1.0);
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Round trip");
        var camera = new FlightCameraPose(42.5, 0.25f, 1.75f);

        Assert.Null(FlightSavePoint.Write(folder, slug, GameFolder.QuicksaveName, session, "Flight", camera));

        var point = Assert.Single(folder.ListSavePoints(slug));
        Assert.Equal(GameFolder.QuicksaveName, point.Name);
        Assert.Equal(session.World.Vessels.Count, point.Meta.VesselCount);
        Assert.Equal(session.UniversalTime, point.Meta.UniversalTime, 6);
        Assert.Equal("Flight", point.Meta.WorldMode);

        var read = FlightSavePoint.Read(folder, slug, GameFolder.QuicksaveName);
        Assert.NotNull(read);
        Assert.Equal(camera, read!.Camera);

        var fresh = TestCraftHelper.CreateSession(spawnOnPad: false);
        var resumed = FlightResume.Apply(fresh, read.SfsText);
        Assert.Equal(session.World.Vessels.Count, resumed.VesselCount);
        Assert.Equal(session.UniversalTime, resumed.UniversalTime, 6);

        // Merged from Save_point_without_a_camera_writes_no_camera_file_and_reads_back_null.
        var bare = TestCraftHelper.CreateSession(spawnOnPad: false);
        var bareSlug = folder.CreateGame("No camera");
        Assert.Null(FlightSavePoint.Write(folder, bareSlug, "named", bare, "Flight", null));
        Assert.False(File.Exists(Path.Combine(folder.GameDirectoryPath(bareSlug), "named.camera.cfg")));
        Assert.Null(FlightSavePoint.Read(folder, bareSlug, "named")!.Camera);
        Assert.Null(FlightSavePoint.Read(folder, bareSlug, "missing"));
    }

    [Fact]
    public void Save_point_written_in_the_space_centre_with_a_craft_in_orbit_resumes_in_the_hub_and_one_from_flight_in_flight()
    {
        // Plan 788: the craft is in orbit in both saves; only the scene the game was saved in differs.
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        Assert.Single(session.World.Vessels);
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Hub resume");

        Assert.Null(FlightSavePoint.Write(folder, slug, "from-hub", session, FlightSavePoint.SpaceCentreMode, null));
        Assert.Null(FlightSavePoint.Write(folder, slug, "from-flight", session, FlightSavePoint.FlightMode, null));

        var hub = FlightSavePoint.Read(folder, slug, "from-hub")!;
        Assert.Equal("SpaceCenter", hub.WorldMode);
        Assert.True(hub.SavedInSpaceCentre);
        var flight = FlightSavePoint.Read(folder, slug, "from-flight")!;
        Assert.Equal("Flight", flight.WorldMode);
        Assert.False(flight.SavedInSpaceCentre);

        // The save still holds the craft (the hub keeps its vessels behind it); the resume has an active vessel to return to.
        var fresh = TestCraftHelper.CreateSession(spawnOnPad: false);
        Assert.Equal(1, FlightResume.Apply(fresh, hub.SfsText).VesselCount);
    }

    [Fact]
    public void Writing_without_a_slug_or_session_reports_a_reason_instead_of_throwing_and_a_save_point_with_no_sidecar_mode_does_not_count_as_saved_in_the_space_centre()
    {
        var folder = new GameFolder(_root);
        Assert.NotNull(FlightSavePoint.Write(folder, "", "x", null, "Flight", null));
        Assert.NotNull(FlightSavePoint.Write(folder, "g", "x", null, "Flight", null));

        // Merged from Save_point_with_no_sidecar_mode_does_not_count_as_saved_in_the_space_centre.
        var slug = folder.CreateGame("No mode");
        folder.WriteSavePoint(slug, "plain", "x", new GameSave(1.0, 0, "Flight"));
        File.Delete(Path.Combine(folder.GameDirectoryPath(slug), "plain.meta.json"));
        Assert.Null(folder.ReadSavePointWorldMode(slug, "plain"));
        Assert.False(new FlightSavePointContent("x", null, null).SavedInSpaceCentre);
    }
}
