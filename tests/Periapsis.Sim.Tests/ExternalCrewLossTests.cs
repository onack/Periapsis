// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2311 (slice B): a person a mod removes from a loaded craft is taken off the craft by <see cref="SimWorld.LoseCrewAboard"/>, under the same respawn rule
/// as a craft lost whole (<see cref="SimWorld.CrewReturnsAtOnce"/>, <see cref="SimWorld.MissingCrewsRespawn"/>), and the other people aboard stay.
/// </summary>
public class ExternalCrewLossTests
{
    private static SimWorld MakeWorld(bool returnsAtOnce, bool respawn, double delaySeconds)
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        world.CrewReturnsAtOnce = returnsAtOnce;
        world.MissingCrewsRespawn = respawn;
        world.CrewRespawnDelaySeconds = delaySeconds;
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Jeb", CrewRole.Pilot, CrewStatus.Assigned));
        roster.Add(new CrewMember("Val", CrewRole.Engineer, CrewStatus.Assigned));
        world.SetRoster(roster);
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "mk1pod", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0, ParentInstanceId: null),
            new CraftAssemblyPart("tank_1", "tank", new Pose(new Vec3(0, 1, 0), Quat.Identity), 1.0, ParentInstanceId: "pod_1"),
        };
        world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, "Test"), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["pod_1"] = new[] { "Jeb" },
            ["tank_1"] = new[] { "Val" },
        });
        return world;
    }

    [Fact]
    public void A_person_removed_from_the_craft_leaves_the_crew_and_the_other_people_stay()
    {
        var world = MakeWorld(returnsAtOnce: true, respawn: true, delaySeconds: 5400);
        Assert.True(world.LoseCrewAboard(0, "Jeb"));
        Assert.Equal(new[] { "Jeb" }, world.LastLostCrew);
        var crew = world.Vessels[0].Crew!;
        Assert.False(crew.ContainsKey("pod_1"));
        Assert.Equal(new[] { "Val" }, crew["tank_1"]);
        Assert.Equal(CrewStatus.Available, world.Roster.Find("Jeb")!.Status);
    }

    [Fact]
    public void With_missing_crews_returning_a_removed_person_goes_missing_until_the_respawn_timer()
    {
        var world = MakeWorld(returnsAtOnce: false, respawn: true, delaySeconds: 5400);
        Assert.True(world.LoseCrewAboard(0, "Val"));
        var member = world.Roster.Find("Val")!;
        Assert.Equal(CrewStatus.Missing, member.Status);
        Assert.Equal(world.UniversalTime + 5400.0, member.RespawnAtUt!.Value, 3);
        Assert.Equal(new[] { "Jeb" }, world.Vessels[0].Crew!["pod_1"]);
    }

    [Fact]
    public void With_missing_crews_not_respawning_a_removed_person_never_comes_back()
    {
        var world = MakeWorld(returnsAtOnce: false, respawn: false, delaySeconds: 5400);
        Assert.True(world.LoseCrewAboard(0, "Val"));
        var member = world.Roster.Find("Val")!;
        Assert.Equal(CrewStatus.Missing, member.Status);
        Assert.Null(member.RespawnAtUt);
    }

    [Fact]
    public void A_person_not_aboard_is_not_lost_and_the_crew_is_unchanged()
    {
        var world = MakeWorld(returnsAtOnce: true, respawn: true, delaySeconds: 5400);
        Assert.False(world.LoseCrewAboard(0, "Nobody"));
        Assert.Empty(world.LastLostCrew);
        Assert.Equal(new[] { "Jeb" }, world.Vessels[0].Crew!["pod_1"]);
        Assert.Equal(new[] { "Val" }, world.Vessels[0].Crew!["tank_1"]);
    }

    [Fact]
    public void The_last_person_aboard_clears_the_craft_crew()
    {
        var world = MakeWorld(returnsAtOnce: true, respawn: true, delaySeconds: 5400);
        Assert.True(world.LoseCrewAboard(0, "Jeb"));
        Assert.True(world.LoseCrewAboard(0, "Val"));
        Assert.Null(world.Vessels[0].Crew);
    }
}
