// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1350: a docking port of another vessel as the target: its position and axis feed every consumer, it is saved, and it falls back to the vessel when the port is gone.</summary>
public sealed class TargetDockingPortTests
{
    private const int HomeId = 2;

    private static DemoFreePlaySession Session() =>
        TestCraftHelper.CreateSession(bodyId: HomeId, altitudeAboveSurface: 100_000, spawnOnPad: false);

    private static CraftAssemblyPart[] Stack() =>
    [
        new CraftAssemblyPart("t.core", "mk1pod", new Pose(Vec3.Zero, Quat.Identity), 1.0),
        new CraftAssemblyPart("t.port", "dockingPort3", new Pose(new Vec3(0, 6, 0), Quat.Identity), 1.0),
    ];

    /// <summary>Adds a two-part vessel (a pod and a docking port 6 m up) 100 m ahead of the controlled vessel, at the same velocity. Returns its index.</summary>
    private static int AddNeighbour(DemoFreePlaySession session, string name = "Neighbour")
    {
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out var body));
        var state = new StateVector(self.Position + new Vec3(0, 0, 100), self.Velocity);
        var elements = TwoBody.ElementsFromState(body.Mu, state, session.UniversalTime, body.Id);
        session.World.AddVessel(new WorldVessel(new RailsVessel(body.Id, elements, session.UniversalTime, name), null, AssemblyParts: Stack(), Attitude: Quat.Identity));
        return session.World.Vessels.Count - 1;
    }

    private static Vec3 PortOffset(DemoFreePlaySession session, int index)
    {
        var port = DockingMagnet.PortsOn(session.World.Vessels[index].AssemblyParts).Single();
        return (session.World.Vessels[index].Attitude ?? Quat.Identity).Rotate(port.BodyPosition);
    }

    [Fact]
    public void A_port_target_aims_at_the_port_not_the_vessel_centre()
    {
        var session = Session();
        var index = AddNeighbour(session);
        Assert.Null(session.SetTarget(index));
        Assert.True(session.TryGetTargetRelativeMotion(out var vesselPosition, out var vesselVelocity));

        Assert.Null(session.SetTargetPort(index, "t.port"));
        Assert.Equal(TargetKind.Vessel, session.TargetKind);
        Assert.Equal(index, session.TargetVesselIndex);
        Assert.Equal("t.port", session.TargetPortPartId);
        Assert.True(session.TryGetTargetRelativeMotion(out var portPosition, out var portVelocity));

        var offset = PortOffset(session, index);
        Assert.True(offset.Magnitude > 1.0, "the port is metres from the centre of mass");
        Assert.True((portPosition - (vesselPosition + offset)).Magnitude < 1e-6);
        Assert.True((portVelocity - vesselVelocity).Magnitude < 1e-9);
        Assert.Contains("docking port", session.TargetName);

        var hud = session.BuildFlightHudSnapshot()!.Value;
        Assert.InRange(hud.TargetDistanceMetres!.Value, portPosition.Magnitude - 1e-3, portPosition.Magnitude + 1e-3);
        var direction = hud.NavReference.TargetDirection!.Value;
        Assert.True(Vec3.Dot(direction.Normalized, portPosition.Normalized) > 1 - 1e-9);
    }

    [Fact]
    public void The_port_axis_is_the_docking_axis_and_alignment_is_measured_against_it()
    {
        var session = Session();
        var index = AddNeighbour(session);
        Assert.Null(session.SetTargetPort(index, "t.port"));
        var geometry = session.TargetPortGeometry();
        Assert.NotNull(geometry);
        Assert.True(System.Math.Abs(geometry!.Value.Axis.Magnitude - 1.0) < 1e-9);
        // The neighbour is not turned to face the controlled vessel, so the controlled vessel has no port of its own: no alignment.
        Assert.Null(session.TargetPortAlignmentDegrees());
    }

    [Fact]
    public void A_whole_vessel_target_and_clear_drop_the_port()
    {
        var session = Session();
        var index = AddNeighbour(session);
        Assert.Null(session.SetTargetPort(index, "t.port"));
        Assert.Null(session.SetTarget(index));
        Assert.Null(session.TargetPortPartId);
        Assert.Equal("Neighbour", session.TargetName);

        Assert.Null(session.SetTargetPort(index, "t.port"));
        session.ClearTarget();
        Assert.Null(session.TargetPortPartId);
        Assert.False(session.HasTarget);

        // Cycling the target also drops the port.
        Assert.Null(session.SetTargetPort(index, "t.port"));
        session.CycleTarget();
        Assert.Null(session.TargetPortPartId);
    }

    [Fact]
    public void Only_a_docking_port_of_another_vessel_can_be_targeted()
    {
        var session = Session();
        var index = AddNeighbour(session);
        Assert.Equal("not a docking port", session.SetTargetPort(index, "t.core"));
        Assert.Equal("not a docking port", session.SetTargetPort(index, "nothing"));
        Assert.True(session.TargetVesselIndex == index && session.TargetPortPartId is null, "the vessel was still targeted");
        Assert.NotNull(session.SetTargetPort(DemoFreePlaySession.PrimaryVesselIndex, "t.port"));
        Assert.True(session.IsTargetablePort(index, "t.port"));
        Assert.False(session.IsTargetablePort(index, "t.core"));
        Assert.False(session.IsTargetablePort(DemoFreePlaySession.PrimaryVesselIndex, "t.port"));
    }

    [Fact]
    public void The_target_falls_back_to_the_vessel_when_the_port_is_gone()
    {
        var session = Session();
        var index = AddNeighbour(session);
        Assert.Null(session.SetTargetPort(index, "t.port"));
        session.World.ReplaceAssemblyParts(index, [Stack()[0]]); // decoupled or shot off
        Assert.Null(session.TargetPortPartId);
        Assert.Equal(index, session.TargetVesselIndex);
        Assert.Equal(TargetKind.Vessel, session.TargetKind);
        Assert.Equal("Neighbour", session.TargetName);
        Assert.True(session.TryGetTargetRelativeMotion(out var position, out _));
        Assert.True(System.Math.Abs(position.Magnitude - 100.0) < 5.0);
    }

    [Fact]
    public void The_port_target_has_a_key_that_resolves_back_and_a_gone_port_leaves_the_vessel()
    {
        var session = Session();
        var index = AddNeighbour(session);
        Assert.Null(session.SetTargetPort(index, "t.port"));
        var key = session.TargetKey;
        Assert.Equal("vessel:Neighbour#0|port:t.port", key);

        session.ClearTarget();
        Assert.True(session.ResolveTargetKey(key!));
        Assert.Equal("t.port", session.TargetPortPartId);

        session.ClearTarget();
        Assert.True(session.ResolveTargetKey("vessel:Neighbour#0|port:gone"));
        Assert.Equal(index, session.TargetVesselIndex);
        Assert.Null(session.TargetPortPartId);
        Assert.Equal("vessel:Neighbour#0", session.TargetKey);
    }

}
