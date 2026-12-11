// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2307: the vessel-vessel pair test searches the box pairs once and works the push out of that contact. The original path searched
/// them twice (<see cref="VesselPartCollision.TryCompute"/> searches again after the caller's own search). The push must be the same to the bit,
/// on boxes that tie in depth (a symmetric craft's parts do), with and without docking skips.
/// </summary>
public class VesselPartContactSearchTests
{
    [Fact]
    public void PushFromOneSearchEqualsTheTwoSearchPathToTheBit()
    {
        var rng = new Random(2307);
        var pushes = 0;
        for (var trial = 0; trial < 400; trial++)
        {
            var boxesA = RandomBoxes(rng, "a", rng.Next(1, 40), Vec3.Zero);
            var boxesB = RandomBoxes(rng, "b", rng.Next(1, 40), new Vec3(rng.Next(-6, 7) * 0.5, rng.Next(-6, 7) * 0.5, rng.Next(-6, 7) * 0.5));
            var a = new PhysicsState(1, Vec3.Zero, RandomVelocity(rng), 0.0, 500.0 + rng.Next(0, 5000));
            var b = new PhysicsState(1, new Vec3(rng.Next(-4, 5) * 0.5, rng.Next(-4, 5) * 0.5, rng.Next(-4, 5) * 0.5), RandomVelocity(rng), 0.0,
                100.0 + rng.Next(0, 3000));
            var skipA = trial % 3 == 0 ? new HashSet<string>(StringComparer.Ordinal) { "a" + rng.Next(0, 40) } : null;
            var skipB = trial % 4 == 0 ? new HashSet<string>(StringComparer.Ordinal) { "b" + rng.Next(0, 40) } : null;

            // The original path: TryCompute searches the box pairs itself.
            var reference = VesselPartCollision.TryCompute(a, b, boxesA, boxesB, 1.0, 1.0, skipA, skipB,
                out var refPosA, out var refVelA, out var refPosB, out var refVelB);

            // The new path: one search, the push worked out from its contact.
            var contact = VesselPartCollision.DeepestContact(a, b, boxesA, boxesB, 1.0, 1.0, skipA, skipB);
            var once = VesselPartCollision.ComputeFromContact(a, b, contact,
                out var posA, out var velA, out var posB, out var velB);

            Assert.Equal(reference, once);
            AssertSameBits(refPosA, posA);
            AssertSameBits(refVelA, velA);
            AssertSameBits(refPosB, posB);
            AssertSameBits(refVelB, velB);
            if (reference)
                pushes++;
        }
        // The fixtures must actually touch, or the equality above proves nothing.
        Assert.True(pushes > 50, $"only {pushes} of 400 trials pushed");
    }

    private static Vec3 RandomVelocity(Random rng) => new(rng.Next(-20, 21) * 0.25, rng.Next(-20, 21) * 0.25, rng.Next(-20, 21) * 0.25);

    /// <summary>Boxes on a half-metre grid with half-metre extents, so equal depths (ties) are common.</summary>
    private static List<PartBox> RandomBoxes(Random rng, string prefix, int count, Vec3 offset)
    {
        var boxes = new List<PartBox>(count);
        for (var i = 0; i < count; i++)
        {
            var centre = offset + new Vec3(rng.Next(-4, 5) * 0.5, rng.Next(-4, 5) * 0.5, rng.Next(-4, 5) * 0.5);
            var half = new Vec3(rng.Next(1, 4) * 0.5, rng.Next(1, 4) * 0.5, rng.Next(1, 4) * 0.5);
            boxes.Add(new PartBox(prefix + i, new OrientedBox(centre, Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, half)));
        }
        return boxes;
    }

    private static void AssertSameBits(Vec3 expected, Vec3 actual)
    {
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.X), BitConverter.DoubleToInt64Bits(actual.X));
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.Y), BitConverter.DoubleToInt64Bits(actual.Y));
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.Z), BitConverter.DoubleToInt64Bits(actual.Z));
    }
}
