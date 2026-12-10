// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 324: the revert record, its save round trip, the revert rule's labels and clock, and the craft text helpers. Expected values are hand-written.</summary>
public class Revert324Tests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-324-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    private const string CraftText = "ship = Test Rocket\nversion = 1.12.5\ntype = VAB\nPART\n{\n\tpart = mk1pod_1\n\tpos = 0,0,0\n}\n// a comment with = and braces and \u00fcn\u00efcode\n";

    private static RevertRecord Sample(string facility = "VAB", string site = "Pad") =>
        new("Test Rocket", "C:/somewhere/launch.craft", facility, site, 12345.678901234567, CraftText);

    private static SimWorld MakeWorld()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var rails = new RailsVessel(2, new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, "V");
        world.AddVessel(rails);
        return world;
    }

    private static SimWorld Reload(SimWorld world)
    {
        var bodies = new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) };
        return SimWorld.FromFlightSave(world.ToFlightSaveText(), bodies, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
    }

    // ---- the record --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Record_round_trips_through_its_node_with_every_field()
    {
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Pilot_1", CrewRole.Pilot, CrewStatus.Available));
        roster.Add(new CrewMember("Scientist_1", CrewRole.Scientist, CrewStatus.Available));
        var manifest = new Dictionary<int, IReadOnlyList<string>> { [0] = new[] { "Pilot_1", "Scientist_1" }, [3] = new[] { "Pilot_1" } };
        var record = Sample("SPH", "Runway") with { CrewManifest = manifest, RosterBefore = roster };

        var back = RevertRecord.FromNode(record.ToNode());

        Assert.NotNull(back);
        Assert.Equal("Test Rocket", back!.CraftName);
        Assert.Equal("C:/somewhere/launch.craft", back.CraftPath);
        Assert.Equal("SPH", back.Facility);
        Assert.Equal("Runway", back.Site);
        Assert.Equal(12345.678901234567, back.LaunchUt, 9);
        Assert.Equal(CraftText, back.CraftText);
        Assert.Equal(2, back.CrewManifest!.Count);
        Assert.Equal(new[] { "Pilot_1", "Scientist_1" }, back.CrewManifest[0]);
        Assert.Equal(new[] { "Pilot_1" }, back.CrewManifest[3]);
        Assert.Equal(2, back.RosterBefore!.Members.Count);
        Assert.Equal(CrewStatus.Available, back.RosterBefore.Find("Pilot_1")!.Status);
    }

    [Fact]
    public void Record_with_no_crew_or_roster_round_trips_as_none()
    {
        var back = RevertRecord.FromNode(Sample().ToNode())!;
        Assert.Null(back.CrewManifest);
        Assert.Null(back.RosterBefore);
    }

    [Theory]
    [InlineData("version", "2")]
    [InlineData("facility", "Pad")]
    [InlineData("site", "Orbit")]
    [InlineData("launchUt", "soon")]
    [InlineData("craft", "!!not base64!!")]
    [InlineData("craft", "")]
    public void A_record_that_cannot_revert_reads_as_none(string key, string value)
    {
        var kids = Sample().ToNode().Children.Select(c => c is ConfigPair p && p.Key == key ? new ConfigPair(key, value) : c).ToList();
        Assert.Null(RevertRecord.FromNode(new ConfigNode(RevertRecord.NodeName, kids)));
    }

    // ---- the save ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_record_survives_a_flight_save_and_load()
    {
        var world = MakeWorld();
        world.SetRevert(Sample());
        var text = world.ToFlightSaveText();
        Assert.Contains("PERIAPSIS_REVERT", text);

        var loaded = Reload(world);

        Assert.NotNull(loaded.Revert);
        Assert.Equal(CraftText, loaded.Revert!.CraftText);
        Assert.Equal("VAB", loaded.Revert.Facility);
        Assert.Equal("Pad", loaded.Revert.Site);
        Assert.Equal(12345.678901234567, loaded.Revert.LaunchUt, 9);
        Assert.Single(loaded.Vessels);
    }

    [Fact]
    public void A_save_written_before_the_record_existed_loads_with_no_revert()
    {
        var world = MakeWorld();
        var text = world.ToFlightSaveText();
        Assert.DoesNotContain("PERIAPSIS_REVERT", text);
        Assert.Null(Reload(world).Revert);
        Assert.Null(SimWorld.FromFlightSave("FLIGHTSTATE\n{\n\tUT = 5\n}\n", new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) }).Revert);
    }

    [Fact]
    public void The_roster_node_inside_the_record_is_not_read_as_the_games_roster()
    {
        var world = MakeWorld();
        var before = new CrewRoster();
        before.Add(new CrewMember("Only_Before", CrewRole.Pilot, CrewStatus.Available));
        world.SetRevert(Sample() with { RosterBefore = before });
        var live = new CrewRoster();
        live.Add(new CrewMember("Live_One", CrewRole.Pilot, CrewStatus.Assigned));
        world.SetRoster(live);

        var loaded = Reload(world);

        Assert.Equal(new[] { "Live_One" }, loaded.Roster.Members.Select(m => m.Name).ToArray());
        Assert.Equal(new[] { "Only_Before" }, loaded.Revert!.RosterBefore!.Members.Select(m => m.Name).ToArray());
    }

    [Fact]
    public void A_quicksave_point_on_disk_keeps_the_record_and_the_resume_hands_it_to_the_session()
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Revert game");
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        session.World.SetRevert(Sample());
        Assert.True(FlightSaveService.Quicksave(folder, slug, session, null).Saved);

        var fresh = TestCraftHelper.CreateSession(spawnOnPad: false);
        Assert.Null(fresh.Revert);
        FlightResume.Apply(fresh, folder.ReadSavePointSfs(slug, GameFolder.QuicksaveName)!);

        Assert.NotNull(fresh.Revert);
        Assert.Equal("Test Rocket", fresh.Revert!.CraftName);
        Assert.Equal(CraftText, fresh.Revert.CraftText);
    }

    [Fact]
    public void Resuming_a_save_with_no_record_clears_the_one_the_fresh_session_had()
    {
        var folder = new GameFolder(_root);
        var slug = folder.CreateGame("Old game");
        var old = TestCraftHelper.CreateSession(spawnOnPad: false);
        Assert.True(FlightSaveService.Quicksave(folder, slug, old, null).Saved);
        var fresh = TestCraftHelper.CreateSession(spawnOnPad: false);
        fresh.World.SetRevert(Sample());

        FlightResume.Apply(fresh, folder.ReadSavePointSfs(slug, GameFolder.QuicksaveName)!);

        Assert.Null(fresh.Revert);
    }

    // ---- the rule ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Labels_follow_the_building_and_nothing_reverts_without_a_record()
    {
        Assert.Equal("Revert to VAB", RevertRule.RevertToEditorLabel(Sample("VAB")));
        Assert.Equal("Revert to Hangar", RevertRule.RevertToEditorLabel(Sample("SPH", "Runway")));
        Assert.Equal("Revert to launch", RevertRule.RevertToLaunchLabel);
        Assert.True(RevertRule.CanRevert(Sample()));
        Assert.False(RevertRule.CanRevert(null));
    }

    [Fact]
    public void The_site_and_the_clock_are_the_records()
    {
        Assert.Equal(SpawnSite.Runway, RevertRule.SiteOf(Sample("SPH", "Runway")));
        Assert.Equal(SpawnSite.Pad, RevertRule.SiteOf(Sample()));
        Assert.Equal(12345.678901234567, RevertRule.UtAfterRevert(Sample()), 9);
    }

    // ---- the session -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Recording_a_launch_keeps_the_clock_the_site_and_the_roster_as_before_the_seating()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Pilot_1", CrewRole.Pilot, CrewStatus.Assigned));
        roster.Add(new CrewMember("Other_1", CrewRole.Engineer, CrewStatus.Available));
        session.World.SetRoster(roster);
        session.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { "Pilot_1" } });
        session.World.SetUniversalTime(500.0);

        var record = session.RecordLaunch("Test Rocket", "x.craft", CraftText, "VAB", SpawnSite.Pad, null);

        Assert.Same(record, session.Revert);
        Assert.Equal(500.0, record.LaunchUt, 9);
        Assert.Equal("Pad", record.Site);
        Assert.Equal(CrewStatus.Available, record.RosterBefore!.Find("Pilot_1")!.Status);
        // The session's own roster is untouched by the capture.
        Assert.Equal(CrewStatus.Assigned, session.Roster.Find("Pilot_1")!.Status);
    }

    [Fact]
    public void Reverting_to_the_editor_drops_the_flight_and_the_record_and_resets_the_clock()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        session.World.SetUniversalTime(500.0);
        var record = session.RecordLaunch("Test Rocket", "x.craft", CraftText, "VAB", SpawnSite.Pad, null);
        session.World.SetUniversalTime(9000.0);

        session.DiscardFlightForEditor(record);

        Assert.Equal(0, session.VesselCount);
        Assert.Equal(500.0, session.UniversalTime, 9);
        Assert.Null(session.Revert);
    }

    // ---- the craft text helpers --------------------------------------------------------------------------------------------------

    [Fact]
    public void Ship_name_is_read_from_craft_text_and_a_revert_file_holds_the_text_exactly()
    {
        Assert.Equal("Test Rocket", EditorCraftFiles.ShipNameOf(CraftText));
        Assert.Null(EditorCraftFiles.ShipNameOf("PART\n{\n"));
        var path = EditorCraftFiles.WriteRevertFile(CraftText, Path.Combine(_root, "Editor"));
        Assert.Equal("revert.craft", Path.GetFileName(path));
        Assert.Equal(CraftText, File.ReadAllText(path));
    }
}
