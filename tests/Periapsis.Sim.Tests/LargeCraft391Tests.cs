// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Collision;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Diagnostics;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 391: the large-craft changes keep what they computed. The per-part work of a 600-part craft was made cheaper by caching what depends only on the part list (the feed graph,
/// the descendants, the fuel feed of a stage), by sampling the aero in fixed chunks in parallel, and by caching the bounds of a collision world; each is held to the answer the plain
/// computation gives.
/// </summary>
[Collection(SerialCollection.Name)] // the frame profiler's statics
public class LargeCraft391Tests
{
    private static readonly Pose Origin = new(Vec3.Zero, Quat.Identity);

    // --- the profiler -------------------------------------------------------------------------

    [Fact]
    public void FrameProfiler_records_scopes_and_laps_on_the_thread_that_enabled_it_and_nothing_when_off()
    {
        using (FrameProfiler.Begin("off-scope"))
        {
        }
        Assert.DoesNotContain("off-scope", FrameProfiler.Report().Keys);
        Assert.Equal(0, FrameProfiler.Mark());

        FrameProfiler.Enable();
        try
        {
            using (FrameProfiler.Begin("scope-a"))
            {
            }
            var mark = FrameProfiler.Mark();
            Assert.NotEqual(0, mark);
            FrameProfiler.Lap("lap-b", ref mark);
            FrameProfiler.Lap("lap-b", ref mark);
            // Another thread's work is not recorded (the totals are not thread-safe, and the main thread is what a frame is). A dedicated thread, joined
            // here: Task.Run may queue the work to the thread pool, where the thread that enabled the profiler picks it up after this test yields, so the
            // "other thread" would be the same thread (plan 2255).
            long workerMark = -1;
            var worker = new Thread(() =>
            {
                using (FrameProfiler.Begin("worker-scope"))
                {
                }
                workerMark = FrameProfiler.Mark();
            });
            worker.Start();
            worker.Join();
            Assert.Equal(0L, workerMark);
            FrameProfiler.EndFrame();

            var report = FrameProfiler.Report();
            Assert.Equal(1.0, report["scope-a"][1], 6);
            Assert.Equal(2.0, report["lap-b"][1], 6);
            Assert.DoesNotContain("worker-scope", report.Keys);
        }
        finally
        {
            FrameProfiler.Disable();
        }
        Assert.DoesNotContain("scope-a", FrameProfiler.Report().Keys);
    }

    // --- descendants --------------------------------------------------------------------------

    /// <summary>The scan-until-nothing-changes the walk used before plan 391.</summary>
    private static HashSet<string> ReferenceDescendants(string parentId, IReadOnlyList<CraftAssemblyPart> allParts)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        bool changed;
        do
        {
            changed = false;
            foreach (var p in allParts)
            {
                if (p.ParentInstanceId is string pid
                    && (string.Equals(pid, parentId, StringComparison.Ordinal) || result.Contains(pid))
                    && result.Add(p.PartInstanceId))
                    changed = true;
            }
        } while (changed);
        return result;
    }

    private static CraftAssemblyPart[] RandomTree(int seed, int count)
    {
        var random = new Random(seed);
        var parts = new CraftAssemblyPart[count];
        for (var i = 0; i < count; i++)
        {
            // Parents come from any other index (later ones too), so the list order is not the tree order; a part may have none.
            var parent = i == 0 || random.Next(10) == 0 ? null : $"p{random.Next(count)}";
            if (parent == $"p{i}")
                parent = null;
            parts[i] = new CraftAssemblyPart($"p{i}", "part", Origin, 1.0, ParentInstanceId: parent);
        }
        return parts;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void CollectDescendants_matches_the_repeated_scan_on_random_trees(int seed)
    {
        // Trees only: a random parent may point at a part that points back, so cycles are cut by keeping parents to lower indices for half the parts.
        var parts = RandomTree(seed, 240);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].ParentInstanceId is { } pid && int.Parse(pid[1..]) > i)
                parts[i] = parts[i] with { ParentInstanceId = $"p{i / 2}" };
        }
        for (var i = 0; i < parts.Length; i += 7)
        {
            var expected = ReferenceDescendants($"p{i}", parts);
            var actual = StageWalk.CollectDescendants($"p{i}", parts);
            Assert.True(expected.SetEquals(actual), $"descendants of p{i}: {expected.Count} against {actual.Count}");
        }
        Assert.Empty(StageWalk.CollectDescendants("nobody", parts));
    }

    // --- the feed graph -----------------------------------------------------------------------

    private const string FeedPartsText = """
        PART
        {
            name = eng
            title = Test Engine
            category = Engine
            mass = 0.001
            MODULE
            {
                name = ModuleEngines
                maxThrust = 250
                atmosphereCurve
                {
                    key = 0 350
                    key = 1 280
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1.0
                }
            }
        }
        PART
        {
            name = tank
            title = Test Tank
            category = FuelTank
            mass = 0.002
        }
        PART
        {
            name = dec
            title = Test Decoupler
            category = Structural
            mass = 0.001
        }
        """;

    private static readonly ResourceDefinition Lf = ResourceDefinition.Create("LiquidFuel", 5.0);

    [Fact]
    public void BuildThrusterGroups_cached_feed_graph_follows_the_decoupler_set_and_the_part_list()
    {
        // pod (tank pod) <- dec <- tankB <- engB: with the decoupler cutting, the engine drinks tankB only; with no cut it drinks both tanks.
        var parts = new[]
        {
            new CraftAssemblyPart("pod", "tank", Origin, 1.0),
            new CraftAssemblyPart("dec1", "dec", Origin, 1.0, Stage: 2, ParentInstanceId: "pod"),
            new CraftAssemblyPart("tankB", "tank", Origin, 1.0, ParentInstanceId: "dec1"),
            new CraftAssemblyPart("engB", "eng", Origin, 1.0, Stage: 1, ParentInstanceId: "tankB"),
        };
        var inventory = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 100, 100, stage: 5, ownerPartInstanceId: "pod"),
            ResourceTank.Create(Lf, 100, 100, stage: 3, ownerPartInstanceId: "tankB"),
        });
        var catalogue = PartCatalogue.FromText(FeedPartsText).ByName;
        var lit = new HashSet<string>(StringComparer.Ordinal) { "engB" };
        var cutting = new HashSet<string>(StringComparer.Ordinal) { "dec" };
        var notCutting = new HashSet<string>(StringComparer.Ordinal);

        var first = Assert.Single(ActiveEngines.BuildThrusterGroups(parts, lit, catalogue, cutting, inventory));
        Assert.True(first.FeedTankIndices.SetEquals(new[] { 1 }));

        // Same list, another decoupler set: the cached graph must not be reused.
        var uncut = Assert.Single(ActiveEngines.BuildThrusterGroups(parts, lit, catalogue, notCutting, inventory));
        Assert.True(uncut.FeedTankIndices.SetEquals(new[] { 0, 1 }));

        // And back: the first answer again, from a rebuilt graph.
        var again = Assert.Single(ActiveEngines.BuildThrusterGroups(parts, lit, catalogue, cutting, inventory));
        Assert.True(again.FeedTankIndices.SetEquals(first.FeedTankIndices));
        Assert.Equal(first.EnginePartIndices, again.EnginePartIndices);

        // A new list (the decoupler's lower piece after a split, here without the pod) is a new graph.
        var lower = new[] { parts[2] with { ParentInstanceId = null }, parts[3] };
        var lowerInventory = new ResourceInventory(1000, new[] { ResourceTank.Create(Lf, 100, 100, stage: 3, ownerPartInstanceId: "tankB") });
        var piece = Assert.Single(ActiveEngines.BuildThrusterGroups(lower, lit, catalogue, cutting, lowerInventory));
        Assert.True(piece.FeedTankIndices.SetEquals(new[] { 0 }));
    }

    [Fact]
    public void StageStack_fuel_fraction_follows_the_amounts_while_the_feed_is_cached()
    {
        var parts = new[]
        {
            new CraftAssemblyPart("pod", "tank", Origin, 1.0),
            new CraftAssemblyPart("tankA", "tank", Origin, 1.0, ParentInstanceId: "pod"),
            new CraftAssemblyPart("engA", "eng", Origin, 1.0, Stage: 1, ParentInstanceId: "tankA"),
        };
        var catalogue = PartCatalogue.FromText(FeedPartsText).ByName;
        var lit = new HashSet<string>(StringComparer.Ordinal) { "engA" };
        var noDecouplers = new HashSet<string>(StringComparer.Ordinal);
        var noChutes = new HashSet<string>(StringComparer.Ordinal);

        double FuelAt(double amount)
        {
            var inventory = new ResourceInventory(1000, new[] { ResourceTank.Create(Lf, amount, 100, stage: 3, ownerPartInstanceId: "tankA") });
            var rows = StageStack.BuildStageStack(parts, lit, null, catalogue, noDecouplers, noChutes, inventory, nextStageToFire: 1);
            return Assert.Single(rows).FeedFuelFraction;
        }

        Assert.Equal(0.8, FuelAt(80), 9);
        Assert.Equal(0.25, FuelAt(25), 9);
        Assert.Equal(1.0, FuelAt(100), 9);
        Assert.Equal(0.0, FuelAt(0), 9);
    }

    // --- the aero sample ----------------------------------------------------------------------

    private static (CraftAssemblyPart[] Parts, IReadOnlyDictionary<string, PartDragCubes> Cubes) BigCraft(int count)
    {
        var fixture = AeroFixture.Craft();
        var parts = new CraftAssemblyPart[count];
        var random = new Random(5);
        for (var i = 0; i < count; i++)
        {
            var source = fixture.Parts[i % fixture.Parts.Length];
            var position = new Vec3(random.NextDouble() * 6 - 3, random.NextDouble() * 6 - 3, random.NextDouble() * 20 - 10);
            parts[i] = source with { PartInstanceId = $"part{i}", LocalPose = new Pose(position, Quat.Identity) };
        }
        return (parts, fixture.DragCubes);
    }

    private static VesselAeroResult Sample(CraftAssemblyPart[] parts, IReadOnlyDictionary<string, PartDragCubes> cubes, bool sequential)
    {
        var velocity = new Vec3(14.0, 22.0, 180.0);
        var physics = AeroFixture.Physics;
        return sequential
            ? VesselAeroSampler.Sample(Quat.Identity, velocity, 0.6, 1.1, parts, cubes, physics, breakdown: new VesselAeroBreakdown(), angularVelocityBody: new Vec3(0.01, -0.02, 0.005))
            : VesselAeroSampler.Sample(Quat.Identity, velocity, 0.6, 1.1, parts, cubes, physics, angularVelocityBody: new Vec3(0.01, -0.02, 0.005));
    }

    private static void AssertClose(Vec3 expected, Vec3 actual, string what)
    {
        var scale = System.Math.Max(1.0, expected.Magnitude);
        Assert.True((expected - actual).Magnitude <= 1e-9 * scale, $"{what}: {expected} against {actual}");
    }

    [Fact]
    public void A_big_craft_sampled_in_parallel_chunks_matches_the_sequential_sample()
    {
        var (parts, cubes) = BigCraft(VesselAeroSampler.ParallelPartThreshold * 3 + 17);
        var plain = Sample(parts, cubes, sequential: true);
        var parallel = Sample(parts, cubes, sequential: false);

        AssertClose(plain.NetForce, parallel.NetForce, "net force");
        AssertClose(plain.NetTorque, parallel.NetTorque, "net torque");
        AssertClose(plain.DragForce, parallel.DragForce, "drag force");
        AssertClose(plain.DragTorque, parallel.DragTorque, "drag torque");
        AssertClose(plain.LiftForce, parallel.LiftForce, "lift force");
        AssertClose(plain.LiftTorque, parallel.LiftTorque, "lift torque");
        Assert.True(plain.NetForce.Magnitude > 1.0, "the fixture must make a force for this to mean anything");
    }

    [Fact]
    public void The_parallel_sample_is_the_same_bits_every_time()
    {
        var (parts, cubes) = BigCraft(500);
        var first = Sample(parts, cubes, sequential: false);
        for (var run = 0; run < 20; run++)
        {
            var next = Sample(parts, cubes, sequential: false);
            Assert.Equal(first, next);
        }
    }

    [Fact]
    public void A_craft_under_the_threshold_is_sampled_exactly_as_before()
    {
        var (parts, cubes) = BigCraft(VesselAeroSampler.ParallelPartThreshold - 1);
        // Both paths are the sequential one, so not a bit differs.
        Assert.Equal(Sample(parts, cubes, sequential: true), Sample(parts, cubes, sequential: false));
    }

    [Fact]
    public void Invalid_arguments_fail_the_same_way_for_a_big_craft()
    {
        var (parts, cubes) = BigCraft(VesselAeroSampler.ParallelPartThreshold + 5);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VesselAeroSampler.Sample(Quat.Identity, new Vec3(0, 0, 100), -1.0, 1.0, parts, cubes, AeroFixture.Physics));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VesselAeroSampler.Sample(Quat.Identity, new Vec3(0, 0, 100), 0.5, -1.0, parts, cubes, AeroFixture.Physics));
        Assert.Equal(VesselAeroResult.Zero, VesselAeroSampler.Sample(Quat.Identity, Vec3.Zero, 0.5, 1.0, parts, cubes, AeroFixture.Physics));
        Assert.Equal(VesselAeroResult.Zero, VesselAeroSampler.Sample(Quat.Identity, new Vec3(0, 0, 100), 0.5, 0.0, parts, cubes, AeroFixture.Physics));
    }

    // --- the collision world's bounds ---------------------------------------------------------

    [Fact]
    public void BoundingSphere_is_cached_but_grows_with_the_triangles()
    {
        var world = new FacilityCollisionWorld();
        world.AddMesh("a", false, -1, null, new[] { new Vec3(0, 0, 0), new Vec3(2, 0, 0), new Vec3(0, 2, 0) }, new[] { 0, 1, 2 });
        world.GetBoundingSphere(out var centre1, out var radius1);
        world.GetBoundingSphere(out var centre2, out var radius2);
        Assert.Equal(centre1, centre2);
        Assert.Equal(radius1, radius2);
        Assert.Equal(new Vec3(1, 1, 0), centre1);

        world.AddMesh("b", false, -1, null, new[] { new Vec3(10, 0, 0), new Vec3(12, 0, 0), new Vec3(10, 2, 0) }, new[] { 0, 1, 2 });
        world.GetBoundingSphere(out var centre3, out var radius3);
        Assert.Equal(new Vec3(6, 1, 0), centre3);
        Assert.True(radius3 > radius1);
    }
}
