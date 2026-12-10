// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 476: the blocked centre of mass and inertia (<see cref="MassBlocks"/>), the pruned ground clearance and the part list in blocks (<see cref="PartBlockList"/>). A sum brought along by
/// <see cref="MassBlocks.Derive"/> must equal the one from scratch to the bit, the clearance must be the all-parts scan's, and a list built from another must read as the parts it was told to hold.
/// </summary>
public sealed class MassBlocks476Tests
{
    private static DragCube Cube(double x, double y, double z, double cx, double cy, double cz)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < faces.Length; i++)
            faces[i] = new DragCubeFace(1, 1, 1);
        return new DragCube("Default", faces, new Vec3d(cx, cy, cz), new Vec3d(x, y, z));
    }

    private static readonly Dictionary<string, DragCube> Cubes = new()
    {
        ["tank"] = Cube(1.25, 1.8, 1.25, 0, 0.1, 0),
        ["wing"] = Cube(0.3, 0.2, 2.0, 0.4, 0, 0),
        ["pod"] = Cube(1.2, 1.1, 1.2, 0, 0.05, 0),
    };

    private static Quat RandomRotation(Random random) =>
        Quat.FromAxisAngle(new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5), random.NextDouble() * 6.0);

    private static CraftAssemblyPart RandomPart(Random random, int i)
    {
        var names = new[] { "tank", "wing", "pod", "bare" };
        var pose = new Pose(new Vec3(random.NextDouble() * 10 - 5, random.NextDouble() * 20 - 10, random.NextDouble() * 10 - 5), RandomRotation(random));
        double? mass = random.Next(12) == 0 ? null : 50.0 + random.NextDouble() * 500.0;
        Vec3? offset = random.Next(3) == 0 ? new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) : null;
        return new CraftAssemblyPart("p" + i, names[random.Next(names.Length)], pose, mass, CoMOffset: offset);
    }

    private static List<CraftAssemblyPart> RandomCraft(Random random, int count) => Enumerable.Range(0, count).Select(i => RandomPart(random, i)).ToList();

    private static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(621)]
    public void A_sum_brought_along_by_block_updates_equals_the_one_from_scratch_to_the_bit(int count)
    {
        var random = new Random(476 + count);
        var parts = RandomCraft(random, count);
        var blocks = MassBlocks.Build(parts, Cubes);
        for (var round = 0; round < 60; round++)
        {
            var next = new List<CraftAssemblyPart>(parts);
            var changed = new List<int>();
            var edits = round % 7 == 0 ? 0 : 1 + random.Next(System.Math.Min(count, 25));
            for (var e = 0; e < edits; e++)
            {
                var i = random.Next(count);
                var p = next[i];
                next[i] = round % 3 == 0 ? p with { MassKg = 10.0 + random.NextDouble() * 900.0 } : p with { LocalPose = new Pose(p.LocalPose.Position + new Vec3(random.NextDouble(), random.NextDouble(), random.NextDouble()), RandomRotation(random)) };
                changed.Add(i);
            }
            changed.Sort();
            blocks = blocks.Derive(next, changed);
            parts = next;

            var scratch = MassBlocks.Build(parts, Cubes);
            var com = blocks.CentreOfMass();
            Assert.True(com.Equals(scratch.CentreOfMass()), $"round {round}: centre of mass differs from a rebuild");
            Assert.True(com.Equals(MassBlocks.CentreOfMassOf(parts)), $"round {round}: centre of mass differs from ComputeCom");
            Assert.True(Same(blocks.Inertia(com), scratch.Inertia(com)), $"round {round}: inertia differs from a rebuild");
            Assert.True(Same(blocks.Inertia(com), MomentOfInertia.Compute(parts, com, Cubes)), $"round {round}: inertia differs from MomentOfInertia.Compute");
        }
    }

    [Fact]
    public void The_inertia_is_the_direct_sum_up_to_rounding_and_the_centre_of_mass_is_the_weighted_mean()
    {
        var random = new Random(4760);
        var parts = RandomCraft(random, 321);
        var com = MassBlocks.CentreOfMassOf(parts);
        double mass = 0;
        var weighted = Vec3.Zero;
        double direct = 0;
        foreach (var p in parts)
        {
            if (p.MassKg is not double m)
                continue;
            if (m > 0)
            {
                mass += m;
                weighted += p.MassPoint * m;
            }
            direct += m * (p.MassPoint - com).SqrMagnitude;
            if (Cubes.TryGetValue(p.PartName, out var cube))
                direct += m * (cube.Extent.X * cube.Extent.X + cube.Extent.Y * cube.Extent.Y + cube.Extent.Z * cube.Extent.Z) / 18.0;
        }
        Assert.True((com - weighted / mass).Magnitude < 1e-9);
        Assert.Equal(direct, MomentOfInertia.Compute(parts, com, Cubes), direct * 1e-10);
    }

    [Fact]
    public void A_craft_with_no_positive_mass_centres_on_the_mean_position()
    {
        var parts = new List<CraftAssemblyPart>
        {
            new("a", "tank", new Pose(new Vec3(0, 0, 0), Quat.Identity), null),
            new("b", "tank", new Pose(new Vec3(2, 4, 6), Quat.Identity), 0.0),
        };
        Assert.True((MassBlocks.CentreOfMassOf(parts) - new Vec3(1, 2, 3)).Magnitude < 1e-12);
        Assert.True(MassBlocks.CentreOfMassOf(parts).Equals(MassBlocks.Build(parts, null).CentreOfMass()));
    }

    /// <summary>The rule before plan 476, written out again: the exact term of every counted part, the largest, floored at 0.</summary>
    private static double? AllPartsScan(IReadOnlyList<CraftAssemblyPart> parts, Quat attitude, Vec3 up, ISet<string>? excluded)
    {
        var com = MassBlocks.CentreOfMassOf(parts);
        Vec3 ToUp(Vec3 v) => attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(v));
        var anyCube = false;
        var clearance = 0.0;
        foreach (var p in parts)
        {
            if (excluded is not null && excluded.Contains(p.PartName))
                continue;
            var centre = Vec3.Dot(ToUp(p.LocalPose.Position - com), up);
            var reach = 0.0;
            if (Cubes.TryGetValue(p.PartName, out var cube))
            {
                anyCube = true;
                var rot = p.LocalPose.Rotation;
                centre = Vec3.Dot(ToUp(p.LocalPose.Position + rot.Rotate(new Vec3(cube.Centre.X, cube.Centre.Y, cube.Centre.Z)) - com), up);
                reach = System.Math.Abs(Vec3.Dot(ToUp(rot.Rotate(Vec3.UnitX)), up)) * cube.Extent.X * 0.5
                    + System.Math.Abs(Vec3.Dot(ToUp(rot.Rotate(Vec3.UnitY)), up)) * cube.Extent.Y * 0.5
                    + System.Math.Abs(Vec3.Dot(ToUp(rot.Rotate(Vec3.UnitZ)), up)) * cube.Extent.Z * 0.5;
            }
            var below = reach - centre;
            if (below > clearance)
                clearance = below;
        }
        return anyCube ? clearance : null;
    }

    [Fact]
    public void The_pruned_ground_clearance_is_the_all_parts_scan_to_the_bit()
    {
        var random = new Random(4761);
        var compared = 0;
        foreach (var count in new[] { 1, 2, 7, 33, 200, 621 })
        {
            for (var round = 0; round < 40; round++)
            {
                var parts = RandomCraft(random, count);
                var attitude = RandomRotation(random);
                var up = new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized;
                ISet<string>? excluded = round % 4 == 0 ? new HashSet<string> { "tank" } : round % 4 == 1 ? new HashSet<string> { "tank", "wing", "pod" } : null;
                var expected = AllPartsScan(parts, attitude, up, excluded);
                var actual = VesselCollisionShape.BoxClearanceBelowCentre(parts, Cubes, attitude, up, excluded);
                Assert.Equal(expected.HasValue, actual.HasValue);
                if (expected.HasValue)
                {
                    Assert.True(Same(expected.Value, actual!.Value), $"{count} parts, round {round}: {actual:R} against {expected:R}");
                    compared++;
                }
                // The centre of mass given by the caller is the one the scan takes.
                var given = VesselCollisionShape.BoxClearanceBelowCentre(parts, Cubes, attitude, up, excluded, MassBlocks.CentreOfMassOf(parts));
                Assert.Equal(actual, given);
            }
        }
        Assert.True(compared > 100, $"only {compared} clearances compared");
    }

    [Fact]
    public void A_part_list_in_blocks_reads_as_the_parts_it_was_made_from_and_shares_the_blocks_it_did_not_change()
    {
        var random = new Random(4762);
        var parts = RandomCraft(random, 100);
        var list = PartBlockList.From(parts);
        Assert.Equal(100, list.Count);
        for (var i = 0; i < 100; i++)
            Assert.Equal(parts[i], list[i]);
        Assert.Equal(parts, list.ToList());

        var builder = new PartBlockList.Builder(list);
        builder[40] = parts[40] with { MassKg = 1.0 };
        builder[41] = builder[41] with { MassKg = 2.0 };
        builder[99] = parts[99] with { MassKg = 3.0 };
        var made = builder.Build();
        for (var i = 0; i < 100; i++)
        {
            var expected = i == 40 ? parts[40] with { MassKg = 1.0 } : i == 41 ? parts[41] with { MassKg = 2.0 } : i == 99 ? parts[99] with { MassKg = 3.0 } : parts[i];
            Assert.Equal(expected, made[i]);
            Assert.Equal(parts[i], list[i]);
        }
        Assert.True(made.SharesBlock(list, 0));
        Assert.False(made.SharesBlock(list, 1));
        Assert.True(made.SharesBlock(list, 2));
        Assert.False(made.SharesBlock(list, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => made[100]);

        // Poses moved at 5, 40 and 70: the diff names exactly those, skipping the shared blocks, and equals the diff of the same lists read without sharing.
        var posed = new PartBlockList.Builder(list);
        foreach (var i in new[] { 5, 40, 70 })
            posed[i] = parts[i] with { LocalPose = new Pose(parts[i].LocalPose.Position + new Vec3(1, 0, 0), parts[i].LocalPose.Rotation) };
        var moved = posed.Build();
        Assert.Equal(new[] { 5, 40, 70 }, Presentation.DemoFreePlaySession.PoseChangedIndices(list, moved).ToArray());
        Assert.Equal(new[] { 5, 40, 70 }, Presentation.DemoFreePlaySession.PoseChangedIndices(parts, moved.ToList()).ToArray());
    }
}
