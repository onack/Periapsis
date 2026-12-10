// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Config;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

public sealed class DockingTargetTests
{
    [Fact]
    public void Spawned_target_is_a_relative_hover()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.True(session.SpawnDockingTarget());
        Assert.Equal(1, session.TargetVesselIndex);

        var snapshot = session.BuildFlightHudSnapshot();
        Assert.NotNull(snapshot);
        Assert.NotNull(snapshot.Value.TargetDistanceMetres);
        Assert.InRange(snapshot.Value.TargetDistanceMetres!.Value, 25, 35);
        Assert.NotNull(snapshot.Value.TargetRelativeSpeedMetresPerSecond);
        Assert.True(
            snapshot.Value.TargetRelativeSpeedMetresPerSecond!.Value < 0.5,
            $"relative speed {snapshot.Value.TargetRelativeSpeedMetresPerSecond} should be a hover");
        Assert.False(snapshot.Value.CanDock);
        Assert.NotNull(snapshot.Value.NavReference.TargetDirection);
    }

    [Fact]
    public void TryDock_fails_outside_the_gate_and_succeeds_inside_it_and_clears_the_target()
    {
        var far = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.True(far.SpawnDockingTarget(offsetMetres: 30));
        Assert.False(far.TryDockWithTarget());
        Assert.NotNull(far.LastDockFailureReason);
        Assert.Equal(2, far.World.Vessels.Count);

        var session = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.True(session.SpawnDockingTarget(offsetMetres: 5));
        Assert.True(session.TryDockWithTarget(), session.LastDockFailureReason);
        Assert.Null(session.TargetVesselIndex);
        Assert.Single(session.World.Vessels);
    }

    [Fact]
    public void Orbital_docking_pair_is_close_and_targeted()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        var dir = Path.Combine(TestTemp.Root, "periapsis-dockpair-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "dock.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        Assert.True(session.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities));
        Assert.Equal(2, session.World.Vessels.Count);
        Assert.Equal(1, session.TargetVesselIndex);
        Assert.True(session.RcsEnabled);

        var snapshot = session.BuildFlightHudSnapshot();
        Assert.NotNull(snapshot);
        Assert.InRange(snapshot.Value.TargetDistanceMetres!.Value, 30, 50);
        Assert.InRange(snapshot.Value.TargetRelativeSpeedMetresPerSecond!.Value, 0.3, 1.5);
        Assert.False(snapshot.Value.CanDock);
        Assert.InRange(snapshot.Value.SeaLevelAltitudeMetres, 90_000, 110_000);

        var frame = session.CaptureFrame();
        Assert.Equal(2, frame.Vessels.Count);
        var self = frame.Vessels[0];
        var other = frame.Vessels[1];
        var toOther = new Periapsis.Sim.Math.Vec3(
            other.CameraLocalPosition.X - self.CameraLocalPosition.X,
            other.CameraLocalPosition.Y - self.CameraLocalPosition.Y,
            other.CameraLocalPosition.Z - self.CameraLocalPosition.Z);
        var selfFwd = new Periapsis.Sim.Math.Vec3(
            self.CameraLocalForward.X, self.CameraLocalForward.Y, self.CameraLocalForward.Z);
        Assert.True(
            Periapsis.Sim.Math.Vec3.Dot(selfFwd.Normalized, toOther.Normalized) > 0.9,
            "chaser nose should point at the target, not along-track at its engines");

        var otherFwd = new Periapsis.Sim.Math.Vec3(
            other.CameraLocalForward.X, other.CameraLocalForward.Y, other.CameraLocalForward.Z);
        var otherPos = new Periapsis.Sim.Math.Vec3(
            other.CameraLocalPosition.X, other.CameraLocalPosition.Y, other.CameraLocalPosition.Z);
        Assert.True(
            Periapsis.Sim.Math.Vec3.Dot(otherFwd.Normalized, (otherPos * -1.0).Normalized) > 0.9,
            "target nose should point at the chaser");

        session.Step(0.05);
        Assert.True(session.IsNearbyVesselInPhysics(1), "40 m is inside the 200 m orbit unpack bubble");
        Assert.Equal(FlightViewMode.Docking, session.ViewMode);
    }

    [Fact]
    public void Overlapping_vessels_are_pushed_apart()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        var dir = Path.Combine(TestTemp.Root, "periapsis-dockhit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "dock.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        Assert.True(session.TrySpawnOrbitalDockingPair(
            craftPath, catalogue, densities, separationMetres: 0.5));
        var before = session.BuildFlightHudSnapshot()!.Value.TargetDistanceMetres!.Value;
        for (var i = 0; i < 10; i++)
            session.Step(0.05);
        var after = session.BuildFlightHudSnapshot()!.Value.TargetDistanceMetres!.Value;
        Assert.True(
            after > before && after > 1.0,
            $"collision should separate overlapping crafts (before {before:F2} m, after {after:F2} m)");

        // A distant vessel stays on rails.
        var distantSession = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.True(distantSession.TrySpawnOrbitalDockingPair(
            craftPath, catalogue, densities, separationMetres: 1_000));
        distantSession.Step(0.05);
        Assert.False(distantSession.IsNearbyVesselInPhysics(1));
    }

}
