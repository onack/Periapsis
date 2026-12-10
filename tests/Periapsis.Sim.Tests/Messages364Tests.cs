// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 364: the message log, its file, what the session posts for vessels and crew, and the craft left flying after a bail-out (kept when landed or splashed, a message when it is lost).</summary>
public sealed class Messages364Tests
{
    private readonly ITestOutputHelper _out;
    public Messages364Tests(ITestOutputHelper o) => _out = o;

    // ---- the log -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Posts_are_newest_first_unread_and_counted_then_read_delete_and_clear_change_the_count_and_say_whether_the_message_existed()
    {
        var log = new MessageLog();
        var changes = 0;
        log.Changed += () => changes++;
        var a = log.Post(10, MessageCategory.Vessel, MessageSeverity.Good, "A", "first");
        var b = log.Post(20, MessageCategory.Crew, MessageSeverity.Critical, "B");
        var c = log.Post(30, MessageCategory.Contract, MessageSeverity.Info, "C", "third");

        Assert.Equal(new[] { c.Id, b.Id, a.Id }, log.NewestFirst().Select(m => m.Id).ToArray());
        Assert.Equal(3, log.Count);
        Assert.Equal(3, log.UnreadCount);
        Assert.All(log.NewestFirst(), m => Assert.False(m.Read));
        Assert.Equal("", b.Body);
        Assert.True(a.Id < b.Id && b.Id < c.Id);
        Assert.Equal(3, changes);

        Assert.True(log.SetRead(b.Id));
        Assert.Equal(2, log.UnreadCount);
        Assert.True(log.Find(b.Id)!.Read);
        Assert.Equal(4, changes);
        Assert.True(log.SetRead(b.Id));
        Assert.Equal(4, changes);
        Assert.False(log.SetRead(999));

        Assert.True(log.Delete(c.Id));
        Assert.Equal(new[] { b.Id, a.Id }, log.NewestFirst().Select(m => m.Id).ToArray());
        Assert.Equal(1, log.UnreadCount);
        Assert.False(log.Delete(c.Id));

        Assert.Equal(1, log.MarkAllRead());
        Assert.Equal(0, log.UnreadCount);
        Assert.Equal(0, log.MarkAllRead());

        log.Clear();
        Assert.Equal(0, log.Count);
        // A cleared log goes on counting: a stale handle never names a later message.
        var d = log.Post(4, MessageCategory.General, MessageSeverity.Info, "D");
        Assert.True(d.Id > c.Id);
        Assert.False(log.Delete(a.Id));
    }

    [Fact]
    public void The_oldest_message_goes_past_the_capacity()
    {
        var log = new MessageLog();
        for (var i = 0; i < MessageLog.Capacity + 5; i++)
            log.Post(i, MessageCategory.General, MessageSeverity.Info, "m" + i);

        Assert.Equal(MessageLog.Capacity, log.Count);
        Assert.Equal("m" + (MessageLog.Capacity + 4), log.NewestFirst()[0].Title);
        Assert.Equal("m5", log.NewestFirst()[^1].Title);
    }

    [Fact]
    public void The_file_round_trips_and_survives_bars_backslashes_and_line_breaks()
    {
        var log = new MessageLog();
        var first = log.Post(1234.5, MessageCategory.Vessel, MessageSeverity.Warning, "Lost | Kerbal X", "line one\nline two with a \\ and a | bar");
        log.Post(99999.123456789, MessageCategory.Science, MessageSeverity.Good, "Result", "");
        log.SetRead(first.Id);

        var loaded = MessageLog.Parse(log.ToCfg());

        Assert.Equal(log.NewestFirst(), loaded.NewestFirst());
        Assert.Equal(1, loaded.UnreadCount);
        // The next id goes on from the file's highest.
        Assert.Equal(3, loaded.Post(5, MessageCategory.General, MessageSeverity.Info, "x").Id);
    }

    [Fact]
    public void A_file_with_bad_lines_loads_the_good_ones()
    {
        var text = "1|10|Vessel|Good|0|Fine|body\n"
            + "garbage\n"
            + "2|x|Vessel|Good|0|Bad time|b\n"
            + "3|20|Nowhere|Good|0|Bad category|b\n"
            + "4|30|Crew|99|0|Bad severity|b\n"
            + "1|40|Crew|Good|0|Duplicate id|b\n"
            + "7|50|Crew|Critical|1|Later|\r\n";

        var log = MessageLog.Parse(text);

        Assert.Equal(new[] { 7L, 1L }, log.NewestFirst().Select(m => m.Id).ToArray());
        Assert.Equal("Fine", log.Find(1)!.Title);
        Assert.True(log.Find(7)!.Read);
        Assert.Equal(8, log.Post(60, MessageCategory.General, MessageSeverity.Info, "n").Id);
        Assert.Equal(0, MessageLog.Parse(null).Count);
        Assert.Equal(0, MessageLog.Parse("").Count);
    }

    [Fact]
    public void A_game_folder_keeps_the_log_in_the_game_and_a_missing_game_has_none()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-364-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Message run");
            var log = new MessageLog();
            log.Post(5, MessageCategory.Crew, MessageSeverity.Good, "Back", "body");

            Assert.True(folder.WriteMessages(slug, log));

            Assert.True(File.Exists(Path.Combine(folder.GameDirectoryPath(slug), GameFolder.MessagesFileName)));
            Assert.Equal(log.NewestFirst(), folder.ReadMessages(slug).NewestFirst());
            Assert.Equal(0, folder.ReadMessages("no-such-game").Count);
            Assert.Equal(0, folder.ReadMessages(null).Count);
            Assert.False(folder.WriteMessages("no-such-game", log));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void The_texts_are_the_ones_written_here()
    {
        var one = new[] { "Jeb" };
        var three = new[] { "Jeb", "Bill", "Bob" };
        Assert.Equal("Jeb", MessageTexts.Names(one));
        Assert.Equal("Jeb, Bill and Bob", MessageTexts.Names(three));
        Assert.Equal("Recovered: Ship", MessageTexts.RecoveredTitle("Ship"));
        Assert.Equal("Ship was recovered at the space centre. Jeb is back in the roster.", MessageTexts.RecoveredBody("Ship", one));
        Assert.Equal("Ship was recovered at the space centre. Nobody was aboard.", MessageTexts.RecoveredBody("Ship", Array.Empty<string>()));
        Assert.Equal("Ship was terminated in the tracking station. Jeb, Bill and Bob are missing, back in the roster on Year 1, Day 3, 00:00:00.",
            MessageTexts.TerminatedBody("Ship", three, false, "Year 1, Day 3, 00:00:00"));
        Assert.Equal("Ship was terminated in the tracking station. Jeb is back in the roster.", MessageTexts.TerminatedBody("Ship", one, true, "x"));
        Assert.Equal("Ship hit the ground at 42 m/s while unattended and was destroyed.", MessageTexts.HitGroundBody("Ship", 42.4));
        Assert.Equal("Ship came down through the atmosphere while unattended and was destroyed at the ground.", MessageTexts.CameDownBody("Ship", true));
        Assert.Equal("Crew lost: Jeb and Bill (Ship)", MessageTexts.CrewLostTitle(new[] { "Jeb", "Bill" }, "Ship"));
        Assert.Equal("Jeb and Bill were lost with Ship. Back in the roster at once.", MessageTexts.CrewLostBody(new[] { "Jeb", "Bill" }, "Ship", true, "d"));
        Assert.Equal("Jeb was lost with Ship. Missing until Year 1, Day 3, 00:00:00.", MessageTexts.CrewLostBody(one, "Ship", false, "Year 1, Day 3, 00:00:00"));
        Assert.Equal("Back in the roster: Jeb", MessageTexts.CrewBackTitle(one));
        Assert.Equal("Jeb is available for a flight again.", MessageTexts.CrewBackBody(one));
    }

    // ---- what the session posts --------------------------------------------------------------------------------------------------

    private const int Home = 2;

    private sealed class Rig
    {
        public DemoFreePlaySession S = null!;
        public string Craft = "";
        public PartCatalogue Catalogue = null!;
        public IReadOnlyDictionary<string, double> Densities = null!;

        public int Orbiting(string name)
        {
            var index = S.TryAddOrbitalVessel(Craft, Catalogue, Densities, Home, 200_000, 20);
            Assert.True(index > 0);
            S.World.RenameVessel(index, name);
            return index;
        }

        public string Seat(int vessel)
        {
            var jeb = S.World.Roster.Members[0].Name;
            S.World.SetCrew(vessel, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { jeb } });
            S.World.Roster.SetStatus(jeb, CrewStatus.Assigned);
            return jeb;
        }
    }

    private static Rig Create(string mode)
    {
        var catalogue = PartCatalogue.FromText(GimbalEndToEndTests.GimballedPartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-364-s-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "gimbal-test.craft");
        File.WriteAllText(craftPath, GimbalEndToEndTests.GimballedCraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: Home, altitudeAboveSurface: 0, bodiesConfigText: TrackingStation334Tests.RotatingBodyText, spawnOnPad: true, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
        session.GameMode = mode;
        return new Rig { S = session, Craft = craftPath, Catalogue = catalogue, Densities = densities };
    }

    [Fact]
    public void Recovering_a_vessel_posts_a_good_message_with_the_crew_returned()
    {
        var rig = Create("Sandbox");
        var vessel = rig.Orbiting("Homecoming");
        var jeb = rig.Seat(vessel);
        // A recover needs a craft landed on the home body: put it on the ground at the pad.
        var padVessel = DemoFreePlaySession.PrimaryVesselIndex;
        rig.S.World.SetCrew(padVessel, new Dictionary<string, IReadOnlyList<string>> { ["p"] = new[] { jeb } });
        rig.S.World.Roster.SetStatus(jeb, CrewStatus.Assigned);
        for (var i = 0; i < 30; i++)
            rig.S.Step(0.02);
        Assert.Null(rig.S.RemoveVessel(vessel, VesselRemoval.Terminate));
        rig.S.Messages.Clear();

        Assert.Null(rig.S.RemoveVessel(padVessel, VesselRemoval.Recover));

        var message = Assert.Single(rig.S.Messages.NewestFirst());
        Assert.Equal(MessageCategory.Vessel, message.Category);
        Assert.Equal(MessageSeverity.Good, message.Severity);
        Assert.StartsWith("Recovered: ", message.Title);
        Assert.Contains(jeb + " is back in the roster", message.Body);
        Assert.False(message.Read);
        Assert.Equal(rig.S.UniversalTime, message.UniversalTime, 3);
    }

    [Theory]
    [InlineData("Sandbox", true)]
    [InlineData("Career", false)]
    public void Terminating_a_vessel_says_what_became_of_the_crew_by_the_mode(string mode, bool atOnce)
    {
        var rig = Create(mode);
        var victim = rig.Orbiting("Doomed");
        var jeb = rig.Seat(victim);

        Assert.Null(rig.S.RemoveVessel(victim, VesselRemoval.Terminate));

        var message = Assert.Single(rig.S.Messages.NewestFirst());
        Assert.Equal("Terminated: Doomed", message.Title);
        Assert.Equal(MessageSeverity.Warning, message.Severity);
        var returnDate = TrackingStationModel.FormatUniversalTime(rig.S.UniversalTime + CrewRoster.RespawnDelaySeconds);
        Assert.Equal(MessageTexts.TerminatedBody("Doomed", new[] { jeb }, atOnce, returnDate), message.Body);
        Assert.Equal(atOnce, message.Body.Contains("is back in the roster"));
        Assert.Equal(!atOnce, message.Body.Contains("is missing, back in the roster on " + returnDate));
    }

    [Theory]
    [InlineData("Sandbox", true)]
    [InlineData("Career", false)]
    public void A_crash_posts_the_crew_lost_by_the_mode_and_a_career_return_posts_them_back(string mode, bool atOnce)
    {
        var rig = Create(mode);
        var victim = rig.Orbiting("Crashed");
        var jeb = rig.Seat(victim);

        // Crew killed with an unattended vessel, through the path the ground uses.
        var removeDebris = typeof(DemoFreePlaySession).GetMethod("RemoveDebrisVessel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        removeDebris.Invoke(rig.S, new object?[] { victim, "Stage debris destroyed", 30.0 });

        var messages = rig.S.Messages.NewestFirst();
        Assert.Equal(2, messages.Count);
        var crew = messages.Single(m => m.Category == MessageCategory.Crew);
        Assert.Equal(MessageSeverity.Critical, crew.Severity);
        Assert.Equal($"Crew lost: {jeb} (Crashed)", crew.Title);
        Assert.Equal(atOnce, crew.Body.EndsWith("Back in the roster at once."));
        var vessel = messages.Single(m => m.Category == MessageCategory.Vessel);
        Assert.Equal("Lost: Crashed", vessel.Title);
        Assert.Equal("Crashed hit the ground at 30 m/s while unattended and was destroyed.", vessel.Body);
        Assert.Equal(MessageSeverity.Warning, vessel.Severity);

        if (!atOnce)
        {
            rig.S.Step(50000.0, 1000.0);
            var back = rig.S.Messages.NewestFirst()[0];
            Assert.Equal(MessageCategory.Crew, back.Category);
            Assert.Equal(MessageSeverity.Good, back.Severity);
            Assert.Equal("Back in the roster: " + jeb, back.Title);
            Assert.Equal(3, rig.S.Messages.Count);
        }
    }

    [Fact]
    public void A_dropped_stage_that_the_ground_destroys_says_nothing_and_the_hooks_post_like_any_message()
    {
        var rig = Create("Sandbox");
        var piece = rig.Orbiting("Stage-debris");
        var removeDebris = typeof(DemoFreePlaySession).GetMethod("RemoveDebrisVessel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        removeDebris.Invoke(rig.S, new object?[] { piece, "Stage debris destroyed", null });

        Assert.Equal(0, rig.S.Messages.Count);
        var contract = rig.S.PostMessage(MessageCategory.Contract, MessageSeverity.Good, "Contract complete", "Reach 70 km.");
        var science = rig.S.PostMessage(MessageCategory.Science, MessageSeverity.Info, "Result", "");
        Assert.Equal(new[] { science.Id, contract.Id }, rig.S.Messages.NewestFirst().Select(m => m.Id).ToArray());
        Assert.Equal(rig.S.UniversalTime, contract.UniversalTime, 3);
    }

    // ---- the craft left flying after a bail-out (reads the install: Kerbal X) ---------------------------------------------------------

    private static DemoFreePlaySession? KerbalX(double altitudeMetres, double eastMetresPerSecond)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value,
            CraftPath = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft"), SpawnOnPad = true,
        });
        var s = r.Session;
        for (var i = 0; i < 30; i++)
            s.Step(1.0 / 60);
        if (altitudeMetres <= 0)
            return s;
        s.TryPrimaryPhys(out var phys, out var body);
        var theta = body.RotationAngleAt(s.UniversalTime);
        var up = BodyFixedFrame.FromInertial(phys.Position, theta).Normalized;
        var north = (Vec3.UnitZ - up * Vec3.Dot(Vec3.UnitZ, up)).Normalized;
        var east = Vec3.Cross(north, up).Normalized;
        var position = BodyFixedFrame.ToInertial(up * (body.EquatorialRadius!.Value + altitudeMetres), theta);
        var velocity = BodyFixedFrame.ToInertial(east * eastMetresPerSecond, theta) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        return s;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_craft_left_falling_after_a_bail_out_is_removed_with_a_message_saying_why_and_the_crew_still_aboard_are_told()
    {
        var s = KerbalX(3000, 150);
        if (s is null)
            return;
        var aboard = s.PrimaryCrew.Values.SelectMany(x => x).ToList();
        var jumper = aboard[0];
        s.EvaStartsOnLadder = false; /* plan 420: these tests measure the plain exit and the fall, not a hold on the hatch ladder */ Assert.Null(s.GoEva(jumper));
        s.Messages.Clear();

        var seconds = 0;
        for (; seconds < 180 && s.VesselCount >= 2; seconds++)
        {
            for (var k = 0; k < 60; k++)
                s.Step(1.0 / 60);
        }

        _out.WriteLine($"Kerbal X was removed {seconds} s after the bail-out");
        Assert.Equal(1, s.VesselCount);
        Assert.Equal(VesselKind.Eva, s.PrimaryKind);
        var messages = s.Messages.NewestFirst();
        foreach (var m in messages)
            _out.WriteLine($"{m.Category} {m.Severity} | {m.Title} | {m.Body}");
        var lost = messages.Single(m => m.Category == MessageCategory.Vessel);
        Assert.Equal("Lost: Kerbal X", lost.Title);
        Assert.True(lost.Body.StartsWith("Kerbal X hit the ground at ") || lost.Body.StartsWith("Kerbal X came down through the atmosphere"), lost.Body);
        Assert.Contains("unattended", lost.Body);
        var crew = messages.Single(m => m.Category == MessageCategory.Crew);
        Assert.Equal($"Crew lost: {aboard[1]} and {aboard[2]} (Kerbal X)", crew.Title);
        Assert.Equal(CrewStatus.Available, s.World.Roster.Find(aboard[1])!.Status);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_craft_left_on_the_ground_after_the_crew_goes_outside_is_kept_and_nothing_is_posted()
    {
        var s = KerbalX(0, 0);
        if (s is null)
            return;
        var jumper = s.PrimaryCrew.Values.SelectMany(x => x).First();
        s.EvaStartsOnLadder = false; /* plan 420: these tests measure the plain exit and the fall, not a hold on the hatch ladder */ Assert.Null(s.GoEva(jumper));
        s.Messages.Clear();

        for (var k = 0; k < 60 * 120; k++)
            s.Step(1.0 / 60);
        s.Step(3600.0, 1000.0);

        Assert.Equal(2, s.VesselCount);
        var craft = s.VesselList().Single(r => r.Kind == VesselKind.Craft);
        Assert.Equal("Kerbal X", craft.Name);
        Assert.Equal(VesselSituation.Landed, craft.Situation);
        Assert.DoesNotContain(s.Messages.NewestFirst(), m => m.Category == MessageCategory.Vessel);
    }

    private const string FloatingPod = """
        ship = floating pod
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = parachuteSingle_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = parachuteSingle_2
        	pos = 0,0.2,0
        	rot = 0,0,0,1
        	attN = node_stack_top,mk1pod_v2_1
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        """;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_craft_left_floating_in_the_sea_after_the_crew_goes_outside_is_kept()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dir = Path.Combine(TestTemp.Root, "periapsis-364-sea-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var craftPath = Path.Combine(dir, "pod.craft");
            File.WriteAllText(craftPath, FloatingPod);
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest
            {
                InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craftPath, RequestRunway = false, SpawnOnPad = true,
            }).Session;
            for (var i = 0; i < 30; i++)
                s.Step(0.02);
            var body = s.World.Bodies.First(b => b.Id == s.PadBodyId);
            var radius = body.EquatorialRadius!.Value;
            var sampler = Plane355.SharedElevation.Value!.Sampler;
            var lat = -0.096910 * System.Math.PI / 180.0;
            var lonPad = (90.0 - DemoFreePlaySession.StockPadLongitudeDegrees) * System.Math.PI / 180.0;
            Vec3? sea = null;
            for (var d = 0.0; d < 60.0 && sea is null; d += 0.25)
            {
                var lon = lonPad - d * System.Math.PI / 180.0;
                if (sampler.TryGetElevationMetres(s.PadBodyId, lat, lon, out var h) && h < -200.0)
                    sea = BodyFixedFrame.FromElevationSpherical(lat, lon - 0.5 * System.Math.PI / 180.0, radius + 3.0);
            }
            Assert.NotNull(sea);
            var phys = CraftSpawn.SurfacePhysicsState(body, s.UniversalTime, s.PrimaryInventory?.TotalMassKg ?? 1000.0, bodyFixedPosition: sea!.Value);
            s.SetPrimaryPhysics(phys);
            for (var k = 0; k < 60 * 12; k++)
                s.Step(0.02 * 2.5);
            Assert.True(s.IsInWater);

            var jumper = s.PrimaryCrew.Values.SelectMany(x => x).First();
            s.EvaStartsOnLadder = false; /* plan 420: these tests measure the plain exit and the fall, not a hold on the hatch ladder */ Assert.Null(s.GoEva(jumper));
            s.Messages.Clear();
            for (var k = 0; k < 60 * 120; k++)
                s.Step(1.0 / 60);

            _out.WriteLine(string.Join(" | ", s.World.Vessels.Select(v => v.Vessel.Name + ":" + v.Kind)));
            Assert.Equal(2, s.VesselCount);
            Assert.DoesNotContain(s.Messages.NewestFirst(), m => m.Category == MessageCategory.Vessel);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
