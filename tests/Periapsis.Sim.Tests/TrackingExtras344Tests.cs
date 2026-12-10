// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 344: renaming and retyping vessels, the game mode's rule for lost crew, and the type in the save.</summary>
public sealed class TrackingExtras344Tests
{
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
        var dir = Path.Combine(TestTemp.Root, "periapsis-344-" + System.Guid.NewGuid().ToString("N"));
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

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("Sandbox", true)]
    [InlineData("Career", false)]
    [InlineData("Scenario", false)]
    public void Only_sandbox_returns_lost_crew_at_once(string? mode, bool expected) =>
        Assert.Equal(expected, GameModeRules.CrewReturnsAtOnce(mode));

    [Fact]
    public void A_game_folder_reads_its_mode_and_a_missing_game_is_sandbox()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-344-modes-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var career = folder.CreateGame("Career run", "Career");
            var sandbox = folder.CreateGame("Free play");
            Assert.Equal("Career", folder.ReadMode(career));
            Assert.Equal("Sandbox", folder.ReadMode(sandbox));
            Assert.Equal("Sandbox", folder.ReadMode("no-such-game"));
            Assert.Equal("Sandbox", folder.ReadMode(null));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void In_sandbox_a_terminated_vessels_crew_are_available_at_once_and_in_career_they_go_missing()
    {
        foreach (var (mode, expected) in new[] { ("Sandbox", CrewStatus.Available), ("Career", CrewStatus.Missing), ("Science", CrewStatus.Missing) })
        {
            var rig = Create(mode);
            var victim = rig.Orbiting("Doomed");
            var jeb = rig.Seat(victim);

            Assert.Null(rig.S.RemoveVessel(victim, VesselRemoval.Terminate));

            var member = rig.S.World.Roster.Find(jeb)!;
            Assert.Equal(expected, member.Status);
            Assert.Equal(expected == CrewStatus.Missing, member.RespawnAtUt is not null);
            Assert.Equal(expected == CrewStatus.Available, rig.S.LastRemoval!.CrewReturnedAtOnce);
            Assert.Equal(expected == CrewStatus.Available, member.IsAssignable);
        }
    }

    [Fact]
    public void Crew_killed_in_a_crash_follow_the_same_rule()
    {
        foreach (var (mode, expected) in new[] { ("Sandbox", CrewStatus.Available), ("Career", CrewStatus.Missing) })
        {
            var rig = Create(mode);
            var victim = rig.Orbiting("Crashed");
            var jeb = rig.Seat(victim);

            var lost = rig.S.World.LoseAllCrew(victim);

            Assert.Equal(new[] { jeb }, lost);
            Assert.Equal(expected, rig.S.World.Roster.Find(jeb)!.Status);
            if (expected == CrewStatus.Missing)
            {
                Assert.Equal(rig.S.UniversalTime + CrewRoster.RespawnDelaySeconds, rig.S.World.Roster.Find(jeb)!.RespawnAtUt!.Value, 3);
                rig.S.Step(50000.0, 1000.0);
                Assert.Equal(CrewStatus.Available, rig.S.World.Roster.Find(jeb)!.Status);
            }
        }
    }

    [Fact]
    public void Rename_changes_the_name_everywhere_and_refuses_blank_names()
    {
        var rig = Create("Sandbox");
        var s = rig.S;
        var other = rig.Orbiting("Old name");

        Assert.Null(s.RenameVesselTo(other, "  Duna  Relay\n"));
        Assert.Equal("Duna  Relay", s.World.Vessels[other].Vessel.Name);
        Assert.Equal("Duna  Relay", s.VesselList().First(r => r.Index == other).Name);
        Assert.Equal("a vessel needs a name", s.RenameVesselTo(other, "   "));
        Assert.Equal("Duna  Relay", s.World.Vessels[other].Vessel.Name);
        Assert.Equal("no such vessel", s.RenameVesselTo(99, "X"));

        // The controlled vessel's name is the flight's too.
        Assert.Null(s.RenameVesselTo(DemoFreePlaySession.PrimaryVesselIndex, "Flagship"));
        Assert.Equal("Flagship", s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel.Name);
        Assert.Equal("Flagship", s.VesselList().First(r => r.IsControlled).Name);

        Assert.Null(s.RenameVesselTo(other, new string('x', 80)));
        Assert.Equal(VesselTypes.MaxNameLength, s.World.Vessels[other].Vessel.Name!.Length);
    }

    [Fact]
    public void Renaming_a_debris_piece_keeps_it_debris_and_retyping_moves_it_between_classes()
    {
        var rig = Create("Sandbox");
        var s = rig.S;
        var piece = rig.Orbiting("Stage-debris");
        Assert.Equal(TrackingClass.Debris, TrackingStationModel.ClassOf(s.VesselList().First(r => r.Index == piece)));

        Assert.Null(s.RenameVesselTo(piece, "Booster"));
        var row = s.VesselList().First(r => r.Index == piece);
        Assert.Equal("debris", TrackingStationModel.TypeText(row));
        Assert.Equal(TrackingClass.Debris, TrackingStationModel.ClassOf(row));

        Assert.Null(s.SetVesselTypeTo(piece, "Probe"));
        row = s.VesselList().First(r => r.Index == piece);
        Assert.Equal("probe", TrackingStationModel.TypeText(row));
        Assert.Equal(TrackingClass.Craft, TrackingStationModel.ClassOf(row));
        // The pad craft and the probe are craft, nothing is debris any more.
        Assert.Equal(new[] { 2, 2, 0, 0, 0, 0 }, TrackingStationModel.Counts(TrackingStationModel.Rows(s.VesselList())));

        Assert.Null(s.SetVesselTypeTo(piece, "debris"));
        Assert.Equal(TrackingClass.Debris, TrackingStationModel.ClassOf(s.VesselList().First(r => r.Index == piece)));
        Assert.Equal(new[] { 2, 1, 1, 0, 0, 0 }, TrackingStationModel.Counts(TrackingStationModel.Rows(s.VesselList())));
        Assert.Equal("not a vessel type", s.SetVesselTypeTo(piece, "Spaceship"));
    }

    [Fact]
    public void The_signature_changes_when_a_type_changes_and_the_rules_offer_edits_only_for_craft()
    {
        var rig = Create("Sandbox");
        var s = rig.S;
        var v = rig.Orbiting("Plain");
        var before = TrackingStationModel.Signature(TrackingStationModel.Rows(s.VesselList()));
        Assert.Null(s.SetVesselTypeTo(v, "Rover"));
        Assert.NotEqual(before, TrackingStationModel.Signature(TrackingStationModel.Rows(s.VesselList())));

        var craftRow = s.VesselList().First(r => r.Index == v);
        Assert.Null(TrackingStationRules.Rename(craftRow));
        Assert.Null(TrackingStationRules.Retype(craftRow));
        var person = craftRow with { Kind = VesselKind.Eva, TypeName = "EVA" };
        Assert.Null(TrackingStationRules.Rename(person)); // plan 627: every vessel can be renamed
        Assert.NotNull(TrackingStationRules.Retype(person));
        Assert.Equal("crew", TrackingStationModel.TypeText(person));
        Assert.Equal(new[] { "Ship", "Probe", "Rover", "Lander", "Station", "Base", "Plane", "Relay", "Debris" }, VesselTypes.Choices);
    }

    [Fact]
    public void A_vessels_type_and_name_are_in_the_save_and_read_back()
    {
        var rig = Create("Sandbox");
        var s = rig.S;
        var v = rig.Orbiting("Hauler");
        Assert.Null(s.SetVesselTypeTo(v, "Station"));
        Assert.Null(s.RenameVesselTo(v, "Hub One"));

        var root = Path.Combine(TestTemp.Root, "periapsis-344-save-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("types");
            var result = FlightSaveService.Autosave(folder, slug, createSandboxIfNone: false, skipWhenNoVessels: false, s, null);
            Assert.True(result.Saved);
            var text = folder.ReadSavePointSfs(slug, GameFolder.PersistentName)!;
            Assert.Contains("type = Station", text);

            var fresh = TestCraftHelper.CreateSession(spawnOnPad: false);
            FlightResume.Apply(fresh, text);
            var row = fresh.VesselList().First(r => r.Name == "Hub One");
            Assert.Equal("Station", row.TypeName);
            Assert.Equal("station", TrackingStationModel.TypeText(row));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void The_terminate_text_and_message_say_what_the_mode_does()
    {
        Assert.Contains("back in the roster at once", TrackingStationModel.TerminateText(2, true));
        Assert.Contains("go missing", TrackingStationModel.TerminateText(2, false));
        Assert.Equal("The vessel is removed from the game.", TrackingStationModel.TerminateText(0, true));
        var record = new VesselRemovalRecord(0, "X", VesselRemoval.Terminate, new[] { "Jeb" }, CrewReturnedAtOnce: true);
        Assert.Equal("X terminated, 1 crew back in the roster", TrackingStationModel.RemovalMessage(record));
        Assert.Equal("X terminated, 1 crew missing", TrackingStationModel.RemovalMessage(record with { CrewReturnedAtOnce = false }));
    }
}
