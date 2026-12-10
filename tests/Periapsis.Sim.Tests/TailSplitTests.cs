// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

public class TailSplitTests
{
    const string TestBodies = """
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

    private static SimWorld MakeWorld()
    {
        var body = new BodyRecord(2, 1e14, 1e12, null, 600_000);
        var positions = new Dictionary<int, Vec3> { [2] = Vec3.Zero };
        return new SimWorld(new[] { body }, positions);
    }

    private static RailsVessel MakeRails(int bodyId = 2)
    {
        var elements = new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, bodyId);
        return new RailsVessel(bodyId, elements, 0, "TestVessel");
    }

    [Fact]
    public void TailSplit_preserves_original_assembly_poses()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("core_1", "demo.probeCore", new Pose(Vec3.Zero, Quat.Identity), 1.0),
            new CraftAssemblyPart("tank_2", "demo.fuelTank", new Pose(new Vec3(0, 2, 0), Quat.Identity), 2.0),
        };
        world.AddVessel(MakeRails(),
            partNames: new[] { "demo.probeCore", "demo.fuelTank" },
            assemblyParts: parts);

        world.TailSplit(0, tailCount: 1);
        Assert.Equal(2, world.Vessels.Count);

        // Primary keeps the first part, debris gets the last one
        Assert.Single(world.Vessels[0].AssemblyParts!);
        Assert.Equal("demo.probeCore", world.Vessels[0].AssemblyParts![0].PartName);
        Assert.Single(world.Vessels[1].AssemblyParts!);
        Assert.Equal("demo.fuelTank", world.Vessels[1].AssemblyParts![0].PartName);

        // Poses preserved exactly (not rebased to origin)
        var primaryPos = world.Vessels[0].AssemblyParts![0].LocalPose.Position;
        Assert.Equal(0, primaryPos.X, precision: 6);
        Assert.Equal(0, primaryPos.Y, precision: 6);
        Assert.Equal(0, primaryPos.Z, precision: 6);

        var debrisPos = world.Vessels[1].AssemblyParts![0].LocalPose.Position;
        Assert.Equal(0, debrisPos.X, precision: 6);
        Assert.Equal(2, debrisPos.Y, precision: 6);
        Assert.Equal(0, debrisPos.Z, precision: 6);
    }

    [Fact]
    public void TailSplit_refuses_to_leave_zero_parts_on_primary()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("core_1", "demo.probeCore", new Pose(Vec3.Zero, Quat.Identity), 1.0),
        };
        world.AddVessel(MakeRails(),
            partNames: new[] { "demo.probeCore" },
            assemblyParts: parts);

        var result = world.TailSplit(0, tailCount: 1);
        Assert.False(result.Success);
        Assert.Single(world.Vessels); // unchanged
    }

    [Fact]
    public void TailSplit_splits_names_too()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("a_1", "partA", Pose.Identity, 1.0),
            new CraftAssemblyPart("b_2", "partB", new Pose(new Vec3(0, 1, 0), Quat.Identity), 1.0),
            new CraftAssemblyPart("c_3", "partC", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0),
        };
        world.AddVessel(MakeRails(),
            partNames: new[] { "partA", "partB", "partC" },
            assemblyParts: parts);

        var result = world.TailSplit(0, tailCount: 1);
        Assert.True(result.Success);

        Assert.Equal(2, world.Vessels[0].PartNames!.Count);
        Assert.Equal("partA", world.Vessels[0].PartNames![0]);
        Assert.Equal("partB", world.Vessels[0].PartNames![1]);

        Assert.Single(world.Vessels[1].PartNames!);
        Assert.Equal("partC", world.Vessels[1].PartNames![0]);
    }

    [Fact]
    public void TailSplit_debris_name_has_debris_suffix()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("a_1", "partA", Pose.Identity, 1.0),
            new CraftAssemblyPart("b_2", "partB", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0),
        };
        world.AddVessel(MakeRails(),
            partNames: new[] { "partA", "partB" },
            assemblyParts: parts);

        world.TailSplit(0, tailCount: 1);
        Assert.EndsWith("-debris", world.Vessels[1].Vessel.Name);
    }

    [Fact]
    public void FreePlay_StageRequested_no_split_without_decoupler()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true);

        // Verify two parts before staging
        var frameBefore = session.CaptureFrame();
        Assert.NotNull(frameBefore.Vessels[0].Parts);
        Assert.Equal(2, frameBefore.Vessels[0].Parts!.Count);
        Assert.Equal(1, session.VesselCount);

        // Stage — demo craft has no decouplers, so no split happens (plan 045)
        session.SetControls(session.CurrentControls with { StageRequested = true });
        session.Step(0.1);

        // Still one vessel (no decoupler → no split)
        Assert.Equal(1, session.VesselCount);
    }
}
