// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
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
/// Plan 071a crew persistence: crew occupants round-trip through save/load,
/// roster is preserved, vessel kinds are preserved, and version 3 saves load with default roster and no crew.
/// </summary>
public class CrewSaveTests
{
    private static SimWorld MakeWorld()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var positions = new Dictionary<int, Vec3> { [2] = Vec3.Zero };
        return new SimWorld(new[] { body }, positions);
    }

    private static RailsVessel MakeRails(int bodyId = 2, string name = "TestVessel")
    {
        var elements = new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, bodyId);
        return new RailsVessel(bodyId, elements, 0, name);
    }

    /// <summary>
    /// Round-trip: crew occupants and roster survive ToFlightSaveText → FromFlightSave.
    /// </summary>
    [Fact]
    public void CrewRoundTrip_preserves_roster_and_occupants()
    {
        var world = MakeWorld();
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Pilot_1", CrewRole.Pilot, CrewStatus.Assigned));
        roster.Add(new CrewMember("Engineer_1", CrewRole.Engineer, CrewStatus.Assigned));
        roster.Add(new CrewMember("Scientist_1", CrewRole.Scientist, CrewStatus.Available));
        world.SetRoster(roster);

        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "mk1pod", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: null),
        };
        world.AddVessel(MakeRails(name: "CrewCraft"),
            partNames: parts.Select(p => p.PartName).ToList(),
            assemblyParts: parts);

        world.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["pod_1"] = new[] { "Pilot_1", "Engineer_1" },
        });

        var saveText = world.ToFlightSaveText();

        // Load from save
        var bodies = new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) };
        var positions = new Dictionary<int, Vec3> { [2] = Vec3.Zero };
        var loaded = SimWorld.FromFlightSave(saveText, bodies, positions);

        // Verify crew
        Assert.Single(loaded.Vessels);
        var vessel = loaded.Vessels[0];
        Assert.NotNull(vessel.Crew);
        Assert.Single(vessel.Crew);
        Assert.True(vessel.Crew["pod_1"].SequenceEqual(new[] { "Pilot_1", "Engineer_1" }));

        // Verify roster
        Assert.Equal(3, loaded.Roster.Members.Count);
        Assert.Equal(CrewStatus.Assigned, loaded.Roster.Find("Pilot_1")?.Status);
        Assert.Equal(CrewStatus.Assigned, loaded.Roster.Find("Engineer_1")?.Status);
        Assert.Equal(CrewStatus.Available, loaded.Roster.Find("Scientist_1")?.Status);
    }

    /// <summary>
    /// Vessel kind (Craft/Eva/Flag) round-trips through save.
    /// </summary>
    [Fact]
    public void VesselKind_roundtrips_through_save()
    {
        var world = MakeWorld();

        // Add a Craft
        var craftParts = new[] { new CraftAssemblyPart("craft_1", "mk1pod", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: null) };
        world.AddVessel(MakeRails(name: "Craft"),
            partNames: craftParts.Select(p => p.PartName).ToList(),
            assemblyParts: craftParts);

        // Add an Eva vessel
        var evaParts = new[] { new CraftAssemblyPart("eva_1", "kerbalEVA", new Pose(Vec3.Zero, Quat.Identity), 0.09, ParentInstanceId: null) };
        world.AddVessel(new WorldVessel(
            MakeRails(name: "EVA"),
            Inventory: null,
            PartNames: evaParts.Select(p => p.PartName).ToList(),
            AssemblyParts: evaParts,
            Kind: VesselKind.Eva));

        // Add a Flag vessel
        var flagParts = new[] { new CraftAssemblyPart("flag_1", "flag", new Pose(Vec3.Zero, Quat.Identity), 0.01, ParentInstanceId: null) };
        world.AddVessel(new WorldVessel(
            MakeRails(name: "Flag"),
            Inventory: null,
            PartNames: flagParts.Select(p => p.PartName).ToList(),
            AssemblyParts: flagParts,
            Kind: VesselKind.Flag));

        var saveText = world.ToFlightSaveText();

        // Load from save
        var bodies = new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) };
        var positions = new Dictionary<int, Vec3> { [2] = Vec3.Zero };
        var loaded = SimWorld.FromFlightSave(saveText, bodies, positions);

        // Verify kinds
        Assert.Equal(3, loaded.Vessels.Count);
        Assert.Equal(VesselKind.Craft, loaded.Vessels[0].Kind);
        Assert.Equal(VesselKind.Eva, loaded.Vessels[1].Kind);
        Assert.Equal(VesselKind.Flag, loaded.Vessels[2].Kind);
    }

    /// <summary>
    /// A world created from a save without a ROSTER node loads with the default roster.
    /// </summary>
    [Fact]
    public void MissingRoster_loads_with_default()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "mk1pod", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: null),
        };
        world.AddVessel(MakeRails(name: "Uncrewed"),
            partNames: parts.Select(p => p.PartName).ToList(),
            assemblyParts: parts);

        var saveText = world.ToFlightSaveText();

        // Parse it back, simulating a save that was created by an older version without crew support
        // Remove the ROSTER node to simulate old format
        var saveWithoutRoster = saveText.Replace("ROSTER\n{", "ROSTER_DISABLED\n{");

        var bodies = new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) };
        var positions = new Dictionary<int, Vec3> { [2] = Vec3.Zero };
        var loaded = SimWorld.FromFlightSave(saveWithoutRoster, bodies, positions);

        // Should load with default roster (since no ROSTER node)
        Assert.Equal(CrewRoster.DefaultSize, loaded.Roster.Members.Count);

        // Vessel should have no crew
        Assert.Single(loaded.Vessels);
        Assert.Null(loaded.Vessels[0].Crew);
    }

    /// <summary>
    /// Crew in multiple parts of the same vessel round-trips correctly.
    /// </summary>
    [Fact]
    public void MultipartCrew_roundtrips()
    {
        var world = MakeWorld();
        var roster = new CrewRoster();
        roster.Add(new CrewMember("Pilot_1", CrewRole.Pilot, CrewStatus.Assigned));
        roster.Add(new CrewMember("Engineer_1", CrewRole.Engineer, CrewStatus.Assigned));
        roster.Add(new CrewMember("Scientist_1", CrewRole.Scientist, CrewStatus.Assigned));
        world.SetRoster(roster);

        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "mk1pod", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0, ParentInstanceId: null),
            new CraftAssemblyPart("lab_2", "scienceLab", new Pose(new Vec3(0, 0, 0), Quat.Identity), 2.0, ParentInstanceId: "pod_1"),
        };
        world.AddVessel(MakeRails(name: "Research"),
            partNames: parts.Select(p => p.PartName).ToList(),
            assemblyParts: parts);

        world.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["pod_1"] = new[] { "Pilot_1" },
            ["lab_2"] = new[] { "Engineer_1", "Scientist_1" },
        });

        var saveText = world.ToFlightSaveText();

        // Load from save
        var bodies = new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) };
        var positions = new Dictionary<int, Vec3> { [2] = Vec3.Zero };
        var loaded = SimWorld.FromFlightSave(saveText, bodies, positions);

        // Verify crew distribution
        Assert.Single(loaded.Vessels);
        var vessel = loaded.Vessels[0];
        Assert.NotNull(vessel.Crew);
        Assert.Equal(2, vessel.Crew.Count);
        Assert.True(vessel.Crew["pod_1"].SequenceEqual(new[] { "Pilot_1" }));
        Assert.True(vessel.Crew["lab_2"].SequenceEqual(new[] { "Engineer_1", "Scientist_1" }));
    }
}
