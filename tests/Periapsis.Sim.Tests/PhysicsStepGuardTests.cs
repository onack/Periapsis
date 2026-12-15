// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2365 (slice A3): a powered substep whose result cannot be right is refused, and the state before it is kept. A guard, not a fix: the
/// acceptance runs must read zero refused steps.
/// </summary>
public sealed class PhysicsStepGuardTests
{
    private static PhysicsState State(Vec3 position, Vec3 velocity, double mass = 7141.0) =>
        new(1, position, velocity, 0.0, mass);

    [Fact]
    public void A_normal_step_is_taken()
    {
        var before = State(new Vec3(600_000, 0, 0), new Vec3(0, 0, 0.16));
        var after = State(new Vec3(600_000, 0, 0.005), new Vec3(0, 0, 0.33));

        Assert.Null(PhysicsStepGuard.Rejection(before, after));
    }

    [Fact]
    public void A_non_finite_position_or_velocity_is_refused()
    {
        var before = State(new Vec3(600_000, 0, 0), Vec3.Zero);

        Assert.NotNull(PhysicsStepGuard.Rejection(before, State(new Vec3(double.NaN, 0, 0), Vec3.Zero)));
        Assert.NotNull(PhysicsStepGuard.Rejection(before, State(new Vec3(600_000, 0, 0), new Vec3(0, double.PositiveInfinity, 0))));
    }

    [Fact]
    public void A_finite_speed_change_above_the_maximum_is_refused()
    {
        var before = State(new Vec3(600_000, 0, 0), Vec3.Zero);
        var after = State(new Vec3(600_000, 0, 0), new Vec3(0, 0, 2.0e4));

        Assert.NotNull(PhysicsStepGuard.Rejection(before, after));
    }

    /// <summary>
    /// A part load of 1e40 N on the flight's attitude path makes the substep's speed change astronomical: the session refuses it, keeps the state it had,
    /// and counts it.
    /// </summary>
    [Fact]
    public void A_flight_substep_that_diverges_is_put_back_and_counted()
    {
        const double radius = 600_000.0;
        var bodies = new[] { new BodyRecord(1, 3.5316e12, 1e12, null, EquatorialRadius: radius) };
        var positions = new Dictionary<int, Vec3> { [1] = Vec3.Zero };
        var state = State(new Vec3(radius + 1000, 0, 0), new Vec3(0, 0, 0), 1000.0);
        var attitude = new AttitudeState(Quat.Identity, Vec3.Zero);
        var session = FlightSession.FromPhysics(state, HandoffPolicy.Default, "guard", attitude);
        var inventory = new ResourceInventory(1000, Array.Empty<ResourceTank>());
        var occlusion = new VesselDragOcclusion(
            new Dictionary<string, double[]>(), new Dictionary<string, string>(),
            PartLoad: new PartLoadBody(new Vec3(0, 0, 1e40), Vec3.Zero));

        var (after, _) = session.AdvancePowered(
            0.05, 0.05, bodies, positions, inventory, thruster: null, throttle: 0,
            tryRailsHandoffWhenCoasting: false, attitude: attitude,
            bodyFrameParts: Array.Empty<Periapsis.Sim.Craft.CraftAssemblyPart>(),
            dragCubesByPartName: new Dictionary<string, PartDragCubes>(),
            vesselPhysics: DragCubeSamplerTests.Fixture(), momentOfInertia: 1000.0,
            dragOcclusion: occlusion);

        Assert.Equal(1, after.RejectedSteps);
        Assert.Equal(state.Position, after.ActivePhysics!.Value.Position);
        Assert.Equal(state.Velocity, after.ActivePhysics!.Value.Velocity);
    }
}
