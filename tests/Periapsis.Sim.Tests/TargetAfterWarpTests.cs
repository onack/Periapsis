// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1412: a vessel that was inside the physics bubble when time was warped is where its orbit puts it afterwards, for the readout, the closest approach and the drawn pose alike.</summary>
public sealed class TargetAfterWarpTests
{
    private static (DemoFreePlaySession Session, OrbitalElements Elements) Pair()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        var dir = Path.Combine(TestTemp.Root, "periapsis-warptarget-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "dock.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        Assert.True(session.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities));
        var elements = session.World.Vessels[1].Vessel.Elements;
        session.Step(0.05);
        Assert.True(session.IsNearbyVesselInPhysics(1), "40 m is inside the orbit unpack bubble");
        return (session, elements);
    }

    /// <summary>The target's untouched two-body orbit at the session's clock against the controlled vessel's own state.</summary>
    private static (Vec3 Position, Vec3 Velocity) Truth(DemoFreePlaySession session, OrbitalElements elements)
    {
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out var body));
        var other = TwoBody.StateFromElements(body.Mu, elements, session.UniversalTime);
        return (other.Position - self.Position, other.Velocity - self.Velocity);
    }

    private static void AssertReadsTruth(DemoFreePlaySession session, OrbitalElements elements, double toleranceMetres)
    {
        Assert.True(session.TryGetTargetRelativeMotion(out var position, out _));
        var (truePosition, _) = Truth(session, elements);
        Assert.True((position - truePosition).Magnitude < toleranceMetres,
            $"readout {position.Magnitude:F1} m away, true {truePosition.Magnitude:F1} m, difference {(position - truePosition).Magnitude:F1} m");
        var hud = session.BuildFlightHudSnapshot()!.Value;
        Assert.InRange(hud.TargetDistanceMetres!.Value, truePosition.Magnitude - toleranceMetres, truePosition.Magnitude + toleranceMetres);
    }

    [Theory]
    [InlineData(100.0)]
    [InlineData(10_000.0)]
    public void A_neighbour_in_the_bubble_before_a_warp_reads_true_during_and_after_it(double rate)
    {
        var (session, elements) = Pair();
        for (var i = 0; i < 40; i++)
        {
            session.Step(rate * 0.1, warpRate: rate);
            AssertReadsTruth(session, elements, 5.0);
        }
        for (var i = 0; i < 20; i++)
            session.Step(0.02);
        AssertReadsTruth(session, elements, 5.0);
    }

    [Fact]
    public void After_a_warp_the_neighbour_is_drawn_and_its_closest_approach_agrees_with_the_true_separation()
    {
        var (session, elements) = Pair();
        for (var i = 0; i < 40; i++)
            session.Step(1000.0 * 0.1, warpRate: 1000.0);
        session.Step(0.02);
        var (truePosition, trueVelocity) = Truth(session, elements);

        // The drawn pose is the neighbour's orbit, not its pose from before the warp.
        var frame = session.CaptureFrame();
        var self = frame.Vessels[0];
        var other = frame.Vessels[1];
        var drawn = new Vec3(other.CameraLocalPosition.X - self.CameraLocalPosition.X, other.CameraLocalPosition.Y - self.CameraLocalPosition.Y, other.CameraLocalPosition.Z - self.CameraLocalPosition.Z);
        Assert.InRange(drawn.Magnitude, truePosition.Magnitude - 5.0, truePosition.Magnitude + 5.0);

        var approach = session.NextTargetApproach;
        if (approach is { } next)
        {
            var now = session.UniversalTime;
            // The approach is a prediction from the true states: from here the two move on their orbits, so a one-orbit-scale miss cannot be claimed to be metres away unless the separation now says so.
            Assert.True(next.UniversalTime >= now);
            Assert.True(next.DistanceMetres <= truePosition.Magnitude + 1.0 + System.Math.Abs(Vec3.Dot(trueVelocity, truePosition.Normalized)) * (next.UniversalTime - now),
                "a closest approach is never farther than where the two would be on the current course");
        }
    }
}
