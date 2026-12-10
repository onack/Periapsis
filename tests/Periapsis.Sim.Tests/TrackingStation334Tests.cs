// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 334: the tracking station's shared rules (classes, filters, rows, actions) with hand-worked values, the crew's respawn clock, and the session's remover.</summary>
public sealed class TrackingStation334Tests
{
    private const int Home = 2;

    private static VesselListEntry Row(int index, string name, VesselKind kind = VesselKind.Craft, int bodyId = Home, string bodyName = "Home",
        VesselSituation situation = VesselSituation.Orbiting, bool controlled = false, string? refusal = null, string? biome = null) =>
        new(index, name, kind, bodyId, bodyName, situation, null, controlled, false, !controlled && refusal is null, controlled ? "already controlled" : refusal, !controlled, biome);

    // ---- classes, filters and the list ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Kerbal X", false)]
    [InlineData("Kerbal X-debris", true)]
    [InlineData("-debris", true)]
    [InlineData(null, false)]
    public void Debris_is_a_name_ending_in_the_suffix_and_the_model_agrees_with_the_session(string? name, bool expected)
    {
        Assert.Equal(expected, DemoFreePlaySession.IsDebrisName(name));
        Assert.Equal(expected, TrackingStationModel.IsDebris(name));
    }

    [Fact]
    public void Classes_come_from_the_kind_and_the_debris_name_and_a_clamp_has_none()
    {
        Assert.Equal(TrackingClass.Craft, TrackingStationModel.ClassOf(Row(0, "Ship")));
        Assert.Equal(TrackingClass.Debris, TrackingStationModel.ClassOf(Row(1, "Ship-debris")));
        Assert.Equal(TrackingClass.Crew, TrackingStationModel.ClassOf(Row(2, "Val", VesselKind.Eva)));
        Assert.Equal(TrackingClass.Flag, TrackingStationModel.ClassOf(Row(3, "Here", VesselKind.Flag)));
        Assert.Null(TrackingStationModel.ClassOf(Row(4, "Clamp", VesselKind.GroundFixture)));
    }

    private static IReadOnlyList<VesselListEntry> Fixture() => new[]
    {
        Row(0, "Zeta", controlled: true),
        Row(1, "Zeta-debris"),
        Row(2, "Val", VesselKind.Eva, situation: VesselSituation.Landed),
        Row(3, "Lander", bodyId: 3, bodyName: "Moon", situation: VesselSituation.Landed),
        Row(4, "Here", VesselKind.Flag, situation: VesselSituation.Landed),
        Row(5, "Clamp", VesselKind.GroundFixture, situation: VesselSituation.Landed),
        Row(6, "alpha"),
    };

    [Fact]
    public void Rows_leave_out_clamps_and_sort_by_body_then_name_then_index_and_counts_and_filters_agree_and_the_denominators_add_up()
    {
        var rows = TrackingStationModel.Rows(Fixture());
        Assert.Equal(new[] { 6, 4, 2, 0, 1, 3 }, rows.Select(r => r.Index).ToArray());
        var counts = TrackingStationModel.Counts(rows);

        Assert.Equal(new[] { 6, 3, 1, 1, 1, 0 }, counts);
        foreach (TrackingFilter filter in System.Enum.GetValues(typeof(TrackingFilter)))
            Assert.Equal(counts[(int)filter], TrackingStationModel.Filter(rows, filter).Count);
        Assert.Equal(new[] { 0, 3, 6 }, TrackingStationModel.Filter(rows, TrackingFilter.Craft).Select(r => r.Index).OrderBy(i => i).ToArray());
        Assert.Equal("Craft 3", TrackingStationModel.FilterLabel(TrackingFilter.Craft, counts[1]));
        Assert.Equal("Flags 1", TrackingStationModel.FilterLabel(TrackingFilter.Flags, counts[4]));
    }

    [Fact]
    public void Row_words_and_keys_and_signature()
    {
        var rows = TrackingStationModel.Rows(Fixture());
        Assert.Equal("Moon, landed", TrackingStationModel.SubtitleText(rows.First(r => r.Index == 3)));
        Assert.Equal("Home, orbiting", TrackingStationModel.SubtitleText(rows.First(r => r.Index == 0)));

        // Two vessels with one name are told apart by their order, and a name alone is "#0".
        var twin = new[] { Row(0, "Pair"), Row(1, "Pair"), Row(2, "Solo") };
        var keys = TrackingStationModel.Keys(twin);
        Assert.Equal("Pair#0", keys[0]);
        Assert.Equal("Pair#1", keys[1]);
        Assert.Equal("Solo#0", keys[2]);

        // The signature follows what the list shows and not the distance, and a changed situation changes it.
        var before = TrackingStationModel.Signature(rows);
        var moved = TrackingStationModel.Rows(Fixture().Select(r => r.Index == 0 ? r with { Situation = VesselSituation.Escaping } : r).ToList());
        Assert.Equal(before, TrackingStationModel.Signature(TrackingStationModel.Rows(Fixture())));
        Assert.NotEqual(before, TrackingStationModel.Signature(moved));
    }

    [Theory]
    [InlineData(0.0, "Year 1, Day 1, 00:00:00")]
    [InlineData(3725.0, "Year 1, Day 1, 01:02:05")]
    [InlineData(21600.0 * 426, "Year 2, Day 1, 00:00:00")]
    [InlineData(-5.0, "Year 1, Day 1, 00:00:00")]
    public void Universal_time_reads_as_a_home_date(double ut, string expected) =>
        Assert.Equal(expected, TrackingStationModel.FormatUniversalTime(ut));

    [Fact]
    public void Info_rows_show_the_orbit_for_a_flying_vessel_and_the_altitude_for_a_landed_one()
    {
        var orbiting = new TrackingInfo(0, true, 150_000.0, 100_000.0, "Ap 150.0 km", "Pe 100.0 km", 2400.0, 0.0833, 12.345, 2200.0, 125_000.0, new[] { "Jeb", "Val" });
        var rows = TrackingStationModel.InfoRows(Row(0, "Ship", biome: null), orbiting).ToDictionary(r => r.Caption, r => r.Value);
        Assert.Equal("150.0 km", rows["Apoapsis"]);
        Assert.Equal("100.0 km", rows["Periapsis"]);
        Assert.Equal("40m 00s", rows["Period"]);
        Assert.Equal("0.0833", rows["Eccentricity"]);
        Assert.Equal("12.35°", rows["Inclination"]);
        Assert.Equal("2,200 m/s", rows["Speed"]);
        Assert.Equal("Jeb, Val", rows["Crew"]);
        Assert.False(rows.ContainsKey("Altitude"));

        var landed = new TrackingInfo(2, false, null, null, null, null, null, 0, 0, 0, 78.4, System.Array.Empty<string>());
        var land = TrackingStationModel.InfoRows(Row(2, "Val", VesselKind.Eva, situation: VesselSituation.Landed, biome: "Shores"), landed).ToDictionary(r => r.Caption, r => r.Value);
        Assert.Equal("78 m", land["Altitude"]);
        Assert.Equal("Shores", land["Biome"]);
        Assert.Equal("none", land["Crew"]);
        Assert.False(land.ContainsKey("Apoapsis"));
    }

    // ---- what a row offers ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Fly_allows_the_controlled_vessel_and_refuses_what_the_switch_refuses_and_terminate_is_offered_for_every_class_but_a_clamp()
    {
        Assert.Null(TrackingStationRules.Fly(Row(0, "Ship", controlled: true)));
        Assert.Null(TrackingStationRules.Fly(Row(1, "Other")));
        Assert.Equal("a flag cannot be controlled", TrackingStationRules.Fly(Row(2, "F", VesselKind.Flag, refusal: "a flag cannot be controlled")));
        Assert.NotNull(TrackingStationRules.Fly(Row(0, "F", VesselKind.Flag, controlled: true, refusal: "a flag cannot be controlled")));

        Assert.Null(TrackingStationRules.Terminate(Row(0, "Ship", controlled: true)));
        Assert.Null(TrackingStationRules.Terminate(Row(1, "Ship-debris")));
        Assert.Null(TrackingStationRules.Terminate(Row(2, "Val", VesselKind.Eva)));
        Assert.Null(TrackingStationRules.Terminate(Row(3, "Here", VesselKind.Flag)));
        Assert.NotNull(TrackingStationRules.Terminate(Row(4, "Clamp", VesselKind.GroundFixture)));
    }

    [Fact]
    public void Recover_only_for_a_craft_or_person_landed_on_the_home_body()
    {
        Assert.Null(TrackingStationRules.Recover(Row(0, "Ship", situation: VesselSituation.Landed), Home));
        Assert.Null(TrackingStationRules.Recover(Row(1, "Val", VesselKind.Eva, situation: VesselSituation.Landed), Home));
        Assert.NotNull(TrackingStationRules.Recover(Row(2, "Ship", situation: VesselSituation.Orbiting), Home));
        Assert.NotNull(TrackingStationRules.Recover(Row(3, "Ship", situation: VesselSituation.Flying), Home));
        Assert.Contains("home body", TrackingStationRules.Recover(Row(4, "Lander", bodyId: 3, bodyName: "Moon", situation: VesselSituation.Landed), Home));
        Assert.Contains("debris", TrackingStationRules.Recover(Row(5, "Ship-debris", situation: VesselSituation.Landed), Home));
        Assert.Contains("flag", TrackingStationRules.Recover(Row(6, "Here", VesselKind.Flag, situation: VesselSituation.Landed), Home));
        Assert.NotNull(TrackingStationRules.Recover(Row(7, "Clamp", VesselKind.GroundFixture, situation: VesselSituation.Landed), Home));
    }

    // ---- the crew's clock -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_missing_member_is_released_at_the_return_time_and_not_before()
    {
        var roster = new CrewRoster(new[]
        {
            new CrewMember("Jeb", CrewRole.Pilot, CrewStatus.Assigned),
            new CrewMember("Val", CrewRole.Engineer, CrewStatus.Assigned),
        });
        Assert.True(roster.SetMissing("Jeb", 1000.0));
        Assert.False(roster.SetMissing("Nobody", 1000.0));

        Assert.Empty(roster.ReleaseRespawned(999.9));
        Assert.Equal(CrewStatus.Missing, roster.Find("Jeb")!.Status);
        Assert.False(roster.Find("Jeb")!.IsAssignable);

        Assert.Equal(new[] { "Jeb" }, roster.ReleaseRespawned(1000.0));
        Assert.Equal(CrewStatus.Available, roster.Find("Jeb")!.Status);
        Assert.Null(roster.Find("Jeb")!.RespawnAtUt);
        Assert.True(roster.Find("Jeb")!.IsAssignable);
        Assert.Equal(CrewStatus.Assigned, roster.Find("Val")!.Status);
        Assert.Equal(7200.0, CrewRoster.RespawnDelaySeconds, 6);
    }

    [Fact]
    public void A_missing_members_return_time_survives_a_save_and_a_missing_one_without_a_time_stays_missing()
    {
        var roster = new CrewRoster(new[]
        {
            new CrewMember("Jeb", CrewRole.Pilot, CrewStatus.Assigned),
            new CrewMember("Old", CrewRole.Pilot, CrewStatus.Missing),
        });
        roster.SetMissing("Jeb", 123456.5);

        var back = CrewRosterConfig.Read(CrewRosterConfig.Write(roster));

        Assert.Equal(CrewStatus.Missing, back.Find("Jeb")!.Status);
        Assert.Equal(123456.5, back.Find("Jeb")!.RespawnAtUt);
        Assert.Equal(CrewStatus.Missing, back.Find("Old")!.Status);
        Assert.Null(back.Find("Old")!.RespawnAtUt);
        Assert.Equal(new[] { "Jeb" }, back.ReleaseRespawned(1e12));
        Assert.Equal(CrewStatus.Missing, back.Find("Old")!.Status);
    }

    // ---- the session's remover --------------------------------------------------------------------------------------------------------

    private const string RotatingBody = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    private sealed class Rig
    {
        public DemoFreePlaySession Session = null!;
        public string CraftPath = "";
        public PartCatalogue Catalogue = null!;
        public IReadOnlyDictionary<string, double> Densities = null!;
    }

    internal const string RotatingBodyText = RotatingBody;

    private static Rig Create(string mode = "Career")
    {
        var catalogue = PartCatalogue.FromText(GimbalEndToEndTests.GimballedPartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-334-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "gimbal-test.craft");
        File.WriteAllText(craftPath, GimbalEndToEndTests.GimballedCraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: Home, altitudeAboveSurface: 0, bodiesConfigText: RotatingBody, spawnOnPad: true, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
        session.GameMode = mode;
        return new Rig { Session = session, CraftPath = craftPath, Catalogue = catalogue, Densities = densities };
    }

    private static int AddOrbiting(Rig rig, string? name = null, double anomaly = 20)
    {
        var index = rig.Session.TryAddOrbitalVessel(rig.CraftPath, rig.Catalogue, rig.Densities, Home, 200_000, anomaly);
        Assert.True(index > 0);
        if (name is not null)
            rig.Session.World.RenameVessel(index, name);
        return index;
    }

    private static VesselListEntry RowOf(DemoFreePlaySession s, int index) => s.VesselList().First(r => r.Index == index);

    [Fact]
    public void Terminating_debris_removes_exactly_it_and_sends_its_crew_missing_with_a_return_time()
    {
        var rig = Create();
        var s = rig.Session;
        var debris = AddOrbiting(rig, "Stage-debris");
        var other = AddOrbiting(rig, "Other", 90);
        var roster = s.World.Roster;
        var jeb = roster.Members[0].Name;
        s.World.SetCrew(debris, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { jeb } });
        roster.SetStatus(jeb, CrewStatus.Assigned);
        var utBefore = s.UniversalTime;
        var countBefore = s.VesselCount;

        Assert.Null(s.RemoveVessel(debris, VesselRemoval.Terminate));

        Assert.Equal(countBefore - 1, s.VesselCount);
        Assert.DoesNotContain(s.World.Vessels, v => v.Vessel.Name == "Stage-debris");
        Assert.Contains(s.World.Vessels, v => v.Vessel.Name == "Other");
        Assert.Equal(CrewStatus.Missing, roster.Find(jeb)!.Status);
        Assert.Equal(utBefore + CrewRoster.RespawnDelaySeconds, roster.Find(jeb)!.RespawnAtUt!.Value, 3);
        Assert.Equal("Stage-debris", s.LastRemoval!.Name);
        Assert.Equal(VesselRemoval.Terminate, s.LastRemoval.How);
        Assert.Equal(new[] { jeb }, s.LastRemoval.Crew);
        Assert.Equal(1, s.RemovalCount);
        Assert.Equal(0, s.ControlSwitchCount);
        Assert.True(other > 0);
    }

    [Fact]
    public void Missing_crew_come_back_after_the_delay_when_the_clock_runs()
    {
        var rig = Create();
        var s = rig.Session;
        var victim = AddOrbiting(rig, "Doomed");
        var jeb = s.World.Roster.Members[0].Name;
        s.World.SetCrew(victim, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { jeb } });
        s.World.Roster.SetStatus(jeb, CrewStatus.Assigned);
        Assert.Null(s.RemoveVessel(victim, VesselRemoval.Terminate));
        s.Step(1.0);
        Assert.Equal(CrewStatus.Missing, s.World.Roster.Find(jeb)!.Status);

        // Rails warp past the return time: one step of 50000 s at the top rate is more than the 7200 s delay.
        s.Step(50000.0, 1000.0);

        Assert.True(s.UniversalTime > CrewRoster.RespawnDelaySeconds);
        Assert.Equal(CrewStatus.Available, s.World.Roster.Find(jeb)!.Status);
    }

    [Fact]
    public void Recover_is_refused_in_orbit_and_returns_the_crew_of_a_landed_vessel_available()
    {
        var rig = Create();
        var s = rig.Session;
        var orbiting = AddOrbiting(rig);
        var countBefore = s.VesselCount;

        var refusal = s.RemoveVessel(orbiting, VesselRemoval.Recover);
        Assert.Contains("landed", refusal);
        Assert.Equal(countBefore, s.VesselCount);
        Assert.Equal(0, s.RemovalCount);

        // The controlled vessel stands on the pad (landed, home body): Recover is allowed and the crew return to the roster.
        Assert.True(s.IsLanded);
        var jeb = s.World.Roster.Members[0].Name;
        s.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { jeb } });
        s.World.Roster.SetStatus(jeb, CrewStatus.Assigned);
        Assert.Null(TrackingStationRules.Recover(RowOf(s, 0), s.PadBodyId));

        Assert.Null(s.RemoveVessel(0, VesselRemoval.Recover));

        Assert.Equal(CrewStatus.Available, s.World.Roster.Find(jeb)!.Status);
        Assert.Equal(1, s.ControlSwitchCount);
        Assert.Equal(countBefore - 1, s.VesselCount);
        Assert.Equal(VesselRemoval.Recover, s.LastRemoval!.How);
    }

    [Fact]
    public void Terminating_the_controlled_vessel_moves_control_to_the_next_and_the_session_goes_on_stepping()
    {
        var rig = Create();
        var s = rig.Session;
        var other = AddOrbiting(rig, "Next");
        var nameBefore = s.World.Vessels[0].Vessel.Name;

        Assert.Null(s.RemoveVessel(0, VesselRemoval.Terminate));

        Assert.Equal(1, s.VesselCount);
        Assert.Equal("Next", s.World.Vessels[0].Vessel.Name);
        Assert.NotEqual(nameBefore, s.World.Vessels[0].Vessel.Name);
        Assert.Equal(1, s.ControlSwitchCount);
        Assert.True(RowOf(s, 0).IsControlled);
        var ut = s.UniversalTime;
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        Assert.True(s.UniversalTime > ut);
        Assert.True(other > 0);
    }

    [Fact]
    public void A_flag_can_be_terminated_and_the_indices_after_a_removed_vessel_shift_down()
    {
        var rig = Create();
        var s = rig.Session;
        var a = AddOrbiting(rig, "A");
        var flag = AddOrbiting(rig, "Marker", 120);
        var c = AddOrbiting(rig, "C", 200);
        s.World.SetKind(flag, VesselKind.Flag);
        s.SetTarget(c);

        Assert.Null(s.RemoveVessel(flag, VesselRemoval.Terminate));

        Assert.Equal(new[] { "A", "C" }, s.World.Vessels.Skip(1).Select(v => v.Vessel.Name).ToArray());
        Assert.Equal(c - 1, s.TargetVesselIndex);
        Assert.True(a > 0);
    }

    [Fact]
    public void A_released_clamp_cannot_be_removed_and_nothing_changes()
    {
        var rig = Create();
        var s = rig.Session;
        var clamp = AddOrbiting(rig, "Clamp");
        s.World.SetKind(clamp, VesselKind.GroundFixture);
        var before = s.VesselCount;

        Assert.NotNull(s.RemoveVessel(clamp, VesselRemoval.Terminate));
        Assert.Equal(before, s.VesselCount);
        Assert.Equal(0, s.RemovalCount);
    }

    [Fact]
    public void Tracking_info_matches_the_maps_apsis_labels_and_a_landed_vessel_has_no_orbit()
    {
        var rig = Create();
        var s = rig.Session;
        var orbiting = AddOrbiting(rig);

        var info = s.TrackingInfoFor(orbiting)!;
        Assert.True(info.HasOrbit);
        var vessel = s.World.Vessels[orbiting].Vessel;
        var body = s.World.Bodies.First(b => b.Id == Home);
        Periapsis.Sim.Presentation.OrbitLines.ApsisPositions(body.Mu, vessel.Elements, out var pe, out var ap);
        Assert.Equal(Periapsis.Sim.Presentation.OrbitLines.MarkerLabel(OrbitMarkerKind.Periapsis, pe.Magnitude - 600_000.0), info.PeriapsisLabel);
        Assert.Equal(Periapsis.Sim.Presentation.OrbitLines.MarkerLabel(OrbitMarkerKind.Apoapsis, ap!.Value.Magnitude - 600_000.0), info.ApoapsisLabel);
        Assert.InRange(info.ApoapsisAltitudeMetres!.Value, 199_000.0, 201_000.0);
        Assert.InRange(info.PeriodSeconds!.Value, 2000.0, 3000.0);

        var pad = s.TrackingInfoFor(0)!;
        Assert.False(pad.HasOrbit);
        Assert.InRange(pad.AltitudeMetres, -50.0, 200.0);
        Assert.Null(s.TrackingInfoFor(99));
    }

    [Fact]
    public void Orbit_lines_for_the_station_cover_every_flying_vessel_and_skip_landed_ones_and_clamps()
    {
        var rig = Create();
        var s = rig.Session;
        var a = AddOrbiting(rig, "A");
        var b = AddOrbiting(rig, "B", 100);
        var clamp = AddOrbiting(rig, "Clamp", 200);
        s.World.SetKind(clamp, VesselKind.GroundFixture);
        var lines = new OrbitLines();
        var query = OrbitLineQuery.Default;
        query.MapView = true;
        query.AllVessels = true;
        query.VesselIndex = 0;
        query.VesselLandedOrCrashed = s.IsLanded;
        query.OrbitMetres = 1e7;
        query.FocusBodyId = Home;
        query.FocusBodyRadiusMetres = 600_000;

        var set = lines.Sample(s.World, query);

        var owners = set.Lines.Where(l => l.Kind == OrbitLineKind.Vessel).Select(l => l.OwnerId).OrderBy(i => i).ToArray();
        Assert.Equal(new[] { a, b }, owners);
        var withMarkers = set.Markers.Select(m => m.VesselIndex).Distinct().OrderBy(i => i).ToArray();
        Assert.Equal(new[] { a, b }, withMarkers);
        Assert.Equal(2, set.Markers.Count(m => m.VesselIndex == a));
        Assert.Empty(set.NodeMarkers);

        // The selected vessel keeps the full resolution, the others are sampled coarsely.
        query.DetailVessel = a;
        query.OtherVesselSamples = 256;
        var coarse = new OrbitLines().Sample(s.World, query);
        var detail = coarse.Lines.First(l => l.Kind == OrbitLineKind.Vessel && l.OwnerId == a).Count;
        var other = coarse.Lines.First(l => l.Kind == OrbitLineKind.Vessel && l.OwnerId == b).Count;
        Assert.True(detail >= 1000, $"selected vessel line has {detail} points");
        Assert.InRange(other, 100, 300);
    }

    [Fact]
    public void A_session_with_its_only_vessel_terminated_saves_and_loads_empty_and_the_missing_crews_return_time_is_in_the_save()
    {
        var rig = Create();
        var s = rig.Session;
        var jeb = s.World.Roster.Members[0].Name;
        s.World.SetCrew(0, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { jeb } });
        s.World.Roster.SetStatus(jeb, CrewStatus.Assigned);
        Assert.Null(s.RemoveVessel(0, VesselRemoval.Terminate));
        Assert.Equal(0, s.VesselCount);

        // The empty session still lists nothing, still steps, and refuses a second removal.
        Assert.Empty(s.VesselList());
        var ut = s.UniversalTime;
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        s.Step(1.0, 100.0);
        Assert.True(s.UniversalTime > ut);
        Assert.Equal("no such vessel", s.RemoveVessel(0, VesselRemoval.Terminate));

        var root = Path.Combine(TestTemp.Root, "periapsis-334-save-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new Periapsis.Sim.Save.GameFolder(root);
            var slug = folder.CreateGame("terminate");
            var result = FlightSaveService.Autosave(folder, slug, createSandboxIfNone: false, skipWhenNoVessels: false, s, null);
            Assert.True(result.Saved);
            var text = folder.ReadSavePointSfs(slug, Periapsis.Sim.Save.GameFolder.PersistentName)!;
            Assert.Contains("inactiveTimeEnd", text);

            var fresh = TestCraftHelper.CreateSession(spawnOnPad: false);
            FlightResume.Apply(fresh, text);
            Assert.Equal(0, fresh.VesselCount);
            Assert.Equal(CrewStatus.Missing, fresh.World.Roster.Find(jeb)!.Status);
            Assert.Equal(s.World.Roster.Find(jeb)!.RespawnAtUt!.Value, fresh.World.Roster.Find(jeb)!.RespawnAtUt!.Value, 3);
            fresh.Step(0.02);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
