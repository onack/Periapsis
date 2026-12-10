// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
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

/// <summary>
/// Plan 260: resuming a save into a fresh session. The expected values are the ones written into the fixture, not read back
/// from the code under test.
/// </summary>
public class FlightResume260Tests
{
    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);

    private const double SavedUt = 54321.5;

    private static CraftAssemblyPart[] Stack() => new[]
    {
        new CraftAssemblyPart("pod_1", "pod", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: null),
        new CraftAssemblyPart("eng_2", "engine", new Pose(new Vec3(0, -2, 0), Quat.Identity), 1.0, ParentInstanceId: "pod_1"),
    };

    private static RailsVessel Rails(string name, double epoch, int bodyId = 2) =>
        new(bodyId, new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, epoch, bodyId), epoch, name);

    private static string TwoVesselSave(bool withUnknownBodyVessel)
    {
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var parts = Stack();
        world.AddVessel(Rails("Alpha", SavedUt), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.AddVessel(Rails("Beta", SavedUt));
        // The save writes every vessel at the world clock (EPH), so the clock is what fixes the saved UT.
        world.SetUniversalTime(SavedUt);
        world.SetActivatedPartIds(0, new HashSet<string>(StringComparer.Ordinal) { "eng_2" });
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Saved Alpha", CrewRole.Pilot, CrewStatus.Available));
        roster.Add(new CrewMember("Saved Beta", CrewRole.Engineer, CrewStatus.Available));
        world.SetRoster(roster);
        var text = world.ToFlightSaveText();
        if (!withUnknownBodyVessel)
            return text;
        // A third vessel around a body the session does not have, appended in the save's own syntax.
        var extra = """
            VESSEL
            {
            	name = Stray
            	sit = ORBITING
            	ORBIT
            	{
            		SMA = 9000000
            		ECC = 0
            		INC = 0
            		LPE = 0
            		LAN = 0
            		MNA = 0
            		EPH = 1
            		REF = 77
            	}
            }
            """;
        return text + "\n" + extra + "\n";
    }

    [Fact]
    public void Resume_sets_the_clock_to_the_saved_ut_not_the_fresh_ut_plus_it()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        // Let the fresh session's clock run, so a resume that added the save UT to it would read as the wrong time.
        for (var i = 0; i < 5; i++)
            session.Step(1.0);
        var freshUt = session.UniversalTime;
        Assert.True(freshUt > 1.0, $"fresh session clock {freshUt}");

        var result = FlightResume.Apply(session, TwoVesselSave(withUnknownBodyVessel: false));

        Assert.True(System.Math.Abs(result.UniversalTime - SavedUt) < 1e-6, $"UT {result.UniversalTime}");
        Assert.True(System.Math.Abs(session.UniversalTime - SavedUt) < 1e-6);
        Assert.True(System.Math.Abs(session.UniversalTime - (SavedUt + freshUt)) > 1.0);
        // The vessels still carry the epoch they were saved at: they were not advanced by the save UT.
        Assert.True(System.Math.Abs(session.World.Vessels[0].Vessel.UniversalTime - SavedUt) < 1e-6);
        Assert.True(System.Math.Abs(session.World.Vessels[1].Vessel.UniversalTime - SavedUt) < 1e-6);
    }

    [Fact]
    public void Resume_replaces_the_vessels_and_roster_and_reports_skipped_bodies()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        Assert.True(session.VesselCount >= 1);

        var result = FlightResume.Apply(session, TwoVesselSave(withUnknownBodyVessel: true));

        Assert.Equal(2, result.VesselCount);
        Assert.Equal(2, session.VesselCount);
        Assert.False(result.HoldsNoVessel);
        Assert.Equal(new[] { "Alpha", "Beta" }, session.World.Vessels.Select(v => v.Vessel.Name));
        Assert.Equal(new[] { "Stray" }, result.SkippedUnknownRef);
        Assert.Equal(new[] { "Saved Alpha", "Saved Beta" }, session.Roster.Members.Select(m => m.Name));
    }

    [Fact]
    public void Resume_restores_the_lit_engines()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);

        FlightResume.Apply(session, TwoVesselSave(withUnknownBodyVessel: false));

        Assert.Equal(new[] { "eng_2" }, session.World.Vessels[0].ActivatedPartIds!.ToArray());

        // A save with the lit-engine key stripped (a pre-051 save) resumes with no lit engines.
        var text = TwoVesselSave(withUnknownBodyVessel: false);
        Assert.Contains("PERIAPSIS_ACTIVATED_PART_IDS", text);
        var stripped = string.Join("\n", text.Split('\n').Where(l => !l.Contains("PERIAPSIS_ACTIVATED_PART_IDS")));
        var pre051 = TestCraftHelper.CreateSession(spawnOnPad: false);
        FlightResume.Apply(pre051, stripped);
        Assert.Null(pre051.World.Vessels[0].ActivatedPartIds);
    }

    [Fact]
    public void Resume_of_a_save_with_no_vessel_holds_no_vessel_and_keeps_the_roster()
    {
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Hub Only", CrewRole.Scientist, CrewStatus.Available));
        world.SetRoster(roster);
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);

        var result = FlightResume.Apply(session, world.ToFlightSaveText());

        Assert.True(result.HoldsNoVessel);
        Assert.Equal(0, result.VesselCount);
        Assert.Equal(0, session.VesselCount);
        Assert.Equal(new[] { "Hub Only" }, session.Roster.Members.Select(m => m.Name));
    }

    private static string SaveOf(params (string Name, Periapsis.Sim.World.VesselKind Kind)[] vessels)
    {
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        for (var i = 0; i < vessels.Length; i++)
        {
            world.AddVessel(Rails(vessels[i].Name, SavedUt));
            world.SetKind(i, vessels[i].Kind);
        }
        return world.ToFlightSaveText();
    }

    [Fact]
    public void Plan506_a_save_with_only_a_flag_has_no_active_vessel()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);

        var result = FlightResume.Apply(session, SaveOf(("Flag", Periapsis.Sim.World.VesselKind.Flag)));

        Assert.True(result.HoldsNoVessel);
        Assert.Equal(1, session.VesselCount);
        Assert.Equal(Periapsis.Sim.World.VesselKind.Flag, session.World.Vessels[0].Kind);
    }

    [Fact]
    public void Plan506_a_flag_saved_first_does_not_displace_the_craft_as_the_active_vessel()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);

        var result = FlightResume.Apply(session, SaveOf(
            ("Flag", Periapsis.Sim.World.VesselKind.Flag), ("Ship", Periapsis.Sim.World.VesselKind.Craft)));

        Assert.False(result.HoldsNoVessel);
        Assert.Equal("Ship", session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name);
        Assert.Equal("Flag", session.World.Vessels[1].Vessel.Name);
    }

    [Fact]
    public void Plan506_a_hub_save_with_a_flag_resumes_into_the_hub_and_saves_again_the_same()
    {
        var first = TestCraftHelper.CreateSession(spawnOnPad: false);
        FlightResume.Apply(first, SaveOf(("Flag", Periapsis.Sim.World.VesselKind.Flag)));

        var again = TestCraftHelper.CreateSession(spawnOnPad: false);
        var result = FlightResume.Apply(again, first.World.ToFlightSaveText());

        Assert.True(result.HoldsNoVessel);
        Assert.Equal(1, again.VesselCount);
        Assert.Equal(Periapsis.Sim.World.VesselKind.Flag, again.World.Vessels[0].Kind);
    }

    [Fact]
    public void Resume_needs_a_save_text()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        Assert.Throws<ArgumentException>(() => FlightResume.Apply(session, ""));
    }
}
