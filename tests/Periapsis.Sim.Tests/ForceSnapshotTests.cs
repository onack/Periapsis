// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Curves;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Validates that split force and torque components reconstruct the totals that the physics step produced,
/// ensuring the force overlay carries honest data (docs/plans/025-force-vector-overlay.md Block 5).
/// </summary>
public class ForceSnapshotTests
{
    // --- Shared fixtures ---

    private static PhysicsConfig Physics() => DragCubeSamplerTests.Fixture();

    /// <summary>A minimal drag cube with only the X faces active, scaled by amount.</summary>
    private static DragCube XOnlyCube(double scale) => new(
        "Default",
        new[]
        {
            new DragCubeFace(scale, 0.8, 0.5),
            new DragCubeFace(scale, 0.8, 0.5),
            new DragCubeFace(0, 0, 0),
            new DragCubeFace(0, 0, 0),
            new DragCubeFace(0, 0, 0),
            new DragCubeFace(0, 0, 0),
        },
        new Vec3d(0, 0, 0),
        new Vec3d(1, 1, 1));

    /// <summary>A lifting surface contribution that produces both lift and induced drag.</summary>
    private static LiftingSurfaceEntry LiftingSurfaceFixture() => new("testpart", 5.0, "Default");

    // --- Test: Drag and lift components sum to net force ---

    [Fact]
    public void AeroSample_drag_and_lift_components_sum_to_net_force_and_torque()
    {
        // Arrange: A vessel with both drag and lifting surfaces. The part sits off the centre so the
        // torque components are non-zero.
        var physics = Physics();
        var dragCubes = new PartDragCubes("test/part", new[] { XOnlyCube(1.0) });
        var byPartName = new Dictionary<string, PartDragCubes> { { "testpart", dragCubes } };

        var liftingSurfaces = new Dictionary<string, LiftingSurfaceEntry> { { "testpart", LiftingSurfaceFixture() } };

        var part = new CraftAssemblyPart("part0", "testpart", new Pose(new Vec3(1, 2, 3), Quat.Identity), 1000.0);
        var parts = new[] { part };

        var velocity = new Vec3(100, 0, 0); // +X airflow in vessel frame
        var orientation = Quat.Identity;
        var mach = 0.5;
        var density = 0.5;

        // Act: Sample aero with both drag and lift
        var result = VesselAeroSampler.Sample(
            orientation, velocity, mach, density, parts, byPartName, physics,
            liftingSurfacesByPartName: liftingSurfaces);

        // Assert: Components sum exactly to the net, for force and for torque
        var reconstructedForce = result.DragForce + result.LiftForce;
        Assert.Equal(result.NetForce.X, reconstructedForce.X, precision: 10);
        Assert.Equal(result.NetForce.Y, reconstructedForce.Y, precision: 10);
        Assert.Equal(result.NetForce.Z, reconstructedForce.Z, precision: 10);

        var reconstructedTorque = result.DragTorque + result.LiftTorque;
        Assert.Equal(result.NetTorque.X, reconstructedTorque.X, precision: 10);
        Assert.Equal(result.NetTorque.Y, reconstructedTorque.Y, precision: 10);
        Assert.Equal(result.NetTorque.Z, reconstructedTorque.Z, precision: 10);
    }

    [Fact]
    public void AeroSample_drag_is_zero_in_vacuum_and_nonzero_in_atmosphere_with_lift_zero_without_surfaces()
    {
        // Arrange: same craft twice, once in vacuum with lifting surfaces, once in air without them.
        var physics = Physics();
        var dragCubes = new PartDragCubes("test/part", new[] { XOnlyCube(1.0) });
        var byPartName = new Dictionary<string, PartDragCubes> { { "testpart", dragCubes } };

        var liftingSurfaces = new Dictionary<string, LiftingSurfaceEntry> { { "testpart", LiftingSurfaceFixture() } };

        var part = new CraftAssemblyPart("part0", "testpart", new Pose(Vec3.Zero, Quat.Identity), 1000.0);
        var parts = new[] { part };

        var velocity = new Vec3(100, 0, 0);
        var orientation = Quat.Identity;

        // Act: vacuum, with lifting surfaces present
        var vacuum = VesselAeroSampler.Sample(
            orientation, velocity, mach: 0.0, density: 0.0, parts, byPartName, physics,
            liftingSurfacesByPartName: liftingSurfaces);

        // Act: atmosphere, no lifting surfaces
        var air = VesselAeroSampler.Sample(
            orientation, velocity, mach: 0.5, density: 0.5, parts, byPartName, physics);

        // Assert: vacuum produces zero drag, lift, torque and net
        Assert.Equal(Vec3.Zero, vacuum.DragForce);
        Assert.Equal(Vec3.Zero, vacuum.LiftForce);
        Assert.Equal(Vec3.Zero, vacuum.DragTorque);
        Assert.Equal(Vec3.Zero, vacuum.LiftTorque);
        Assert.Equal(Vec3.Zero, vacuum.NetForce);
        Assert.Equal(Vec3.Zero, vacuum.NetTorque);

        // Assert: drag is non-zero in air, lift is zero without surfaces
        Assert.NotEqual(Vec3.Zero, air.DragForce);
        Assert.Equal(Vec3.Zero, air.LiftForce);
    }

    [Fact]
    public void ControlTorque_components_sum_to_total_torque()
    {
        // Arrange: A craft with reaction wheels, gimbal, and RCS.
        var controls = new FlightControls(1.0, Quat.Identity);
        var attitude = new AttitudeState(
            Quat.Identity,
            new Vec3(0.1, 0.05, 0.02)); // Some angular velocity

        var momentOfInertia = 1000.0;
        var reactionWheelTorque = new ReactionWheelData.TorquePerAxis(100, 100, 50);
        var rcsThrusters = new[]
        {
            new FlightControls.RcsThruster(new Vec3(1, 0, 0), 1000, 200, "RCS"),
            new FlightControls.RcsThruster(new Vec3(-1, 0, 0), 1000, 200, "RCS"),
        };
        var gimbalMounts = new[]
        {
            new FlightControls.GimbalMount(new Vec3(0, 0, -2), System.Math.PI / 6, 5000),
        };

        // Act
        var result = FlightControls.ControlTorque(
            controls, attitude, momentOfInertia, reactionWheelTorque,
            rcsThrusters, rcsEnabled: true, gimbalMounts: gimbalMounts, throttle: 1.0);

        // Assert: Components sum to total
        var reconstructed = result.ReactionWheelTorque + result.GimbalTorque + result.RcsTorque;
        Assert.Equal(result.Torque.X, reconstructed.X, precision: 10);
        Assert.Equal(result.Torque.Y, reconstructed.Y, precision: 10);
        Assert.Equal(result.Torque.Z, reconstructed.Z, precision: 10);
    }

    [Fact]
    public void ControlTorque_individual_components_are_separate()
    {
        // Arrange
        var controls = new FlightControls(1.0, Quat.Identity, 0.5);
        var attitude = new AttitudeState(Quat.Identity, Vec3.Zero);
        var momentOfInertia = 1000.0;
        var reactionWheelTorque = new ReactionWheelData.TorquePerAxis(100, 100, 50);

        // Act: With reaction wheels only
        var result = FlightControls.ControlTorque(
            controls, attitude, momentOfInertia, reactionWheelTorque,
            rcsThrusters: null, rcsEnabled: false, gimbalMounts: null);

        // Assert: Only reaction wheel component is non-zero
        Assert.NotEqual(Vec3.Zero, result.ReactionWheelTorque);
        Assert.Equal(Vec3.Zero, result.GimbalTorque);
        Assert.Equal(Vec3.Zero, result.RcsTorque);
        Assert.Equal(result.ReactionWheelTorque, result.Torque);
    }

    // ---------------------------------------------------------------------------------------------
    // The acceleration split. This is the third of Block 1's three splits and the one its author
    // reported as "invariant preserved" without a test.
    //
    // Note carefully what is NOT worth asserting here. `StepWithAttitude` now returns
    // `ExtraAcceleration` as literally `thrustAcceleration + aeroAcceleration`, so a
    // "parts sum to the whole" test would be true by construction and would prove nothing at all.
    // What can actually be wrong is ATTRIBUTION: thrust landing in the aero slot, aero counted in
    // both, or a residue appearing where there is no atmosphere. That is what these test.
    // ---------------------------------------------------------------------------------------------

    private const double SplitMass = 1_000.0;

    private static PhysicsState SplitState(Vec3 velocity) => new(
        DominantBodyId: 1,
        Position: new Vec3(HomeRadius + 5_000, 0, 0),
        Velocity: velocity,
        UniversalTime: 0,
        Mass: SplitMass);

    private const double HomeRadius = 600_000.0;

    private static IReadOnlyList<CraftAssemblyPart> SplitParts() => new[]
    {
        new CraftAssemblyPart("splitpart", "splitpart", new Pose(Vec3.Zero, Quat.Identity), SplitMass),
    };

    private static ResourceInventory SplitInventory() =>
        new(SplitMass, new[] { new ResourceTank(new ResourceDefinition("LF", 1.0), 50_000, 50_000) });

    private static SimpleThruster SplitEngine() =>
        new("LF", specificImpulseSeconds: 300, propellantMassFlowKgPerSec: 20);

    /// <summary>Stock-shaped atmosphere, same curve as <c>AttitudeDynamicsIntegrationTests</c>' fixture.</summary>
    private static AtmosphereSource SplitAtmosphere() => AtmosphereSource.FromStock(StockAtmosphere.Create(
        "Kerbin",
        seaLevelPressureKPa: 101.325,
        meanMolarMass: 0.0289644,
        adiabaticIndex: 1.4,
        temperatureCurve: new[]
        {
            Keyframe.Explicit(0f, 288.15f, 0f, -0.008125f),
            Keyframe.Explicit(8815.22f, 216.65f, -0.008096968f, 0f),
            Keyframe.Explicit(16050.39f, 216.65f, 0f, 0.001242164f),
        },
        atmosphereDepthMetres: 70_000,
        bodyRadius: HomeRadius));

    private static (Vec3 Extra, Vec3 Thrust, Vec3 Aero) StepSplit(
        bool firing, AtmosphereSource? atmosphere, Vec3 velocity)
    {
        var cubes = new Dictionary<string, PartDragCubes>
        {
            ["splitpart"] = new PartDragCubes("test://splitpart", new[] { XOnlyCube(4.0) }),
        };

        var (_, _, extra, _, thrust, aero, _) = PoweredPhysics.StepWithAttitude(
            SplitState(velocity),
            SplitInventory(),
            mu: 0,
            deltaTime: 0.05,
            new AttitudeState(Quat.Identity, Vec3.Zero),
            SplitParts(),
            cubes,
            Physics(),
            momentOfInertia: 1_000.0,
            controlTorque: Vec3.Zero,
            thruster: firing ? SplitEngine() : null,
            firing: firing,
            atmosphere: atmosphere,
            flowMode: ResourceFlowMode.AllVessel,
            throttle: 1.0);

        return (extra, thrust, aero);
    }

    [Fact]
    public void ThrustOnly_inVacuum_isAttributedEntirelyToThrust()
    {
        var (extra, thrust, aero) = StepSplit(firing: true, atmosphere: null, velocity: Vec3.Zero);

        Assert.True(thrust.Magnitude > 0, "a firing engine produced no thrust acceleration");
        Assert.Equal(0.0, aero.Magnitude, 12);
        // No atmosphere must mean exactly zero aero, not a small residue that would draw a
        // phantom drag arrow on a craft in vacuum.
        Assert.Equal(extra.X, thrust.X, 12);
        Assert.Equal(extra.Y, thrust.Y, 12);
        Assert.Equal(extra.Z, thrust.Z, 12);
    }

    [Fact]
    public void AeroOnly_unpowered_isAttributedEntirelyToAero()
    {
        // Moving fast through atmosphere with no engine: everything must land in the aero slot.
        var (extra, thrust, aero) = StepSplit(
            firing: false, atmosphere: SplitAtmosphere(), velocity: new Vec3(0, 900, 0));

        Assert.Equal(0.0, thrust.Magnitude, 12);
        Assert.True(aero.Magnitude > 0, "moving through atmosphere produced no aero acceleration");
        Assert.Equal(extra.X, aero.X, 12);
        Assert.Equal(extra.Y, aero.Y, 12);
        Assert.Equal(extra.Z, aero.Z, 12);
    }

    [Fact]
    public void ThrustAndAeroTogether_areNotDoubleCountedOrSwapped()
    {
        // The case that catches a swap or a double count: with both present, each component must
        // still equal what it was when it was the only one acting. If aero were also folded into
        // the thrust slot (or vice versa), the isolated values would not match.
        var velocity = new Vec3(0, 900, 0);
        var atmosphere = SplitAtmosphere();

        var (_, thrustAlone, _) = StepSplit(firing: true, atmosphere: null, velocity: velocity);
        var (_, _, aeroAlone) = StepSplit(firing: false, atmosphere: atmosphere, velocity: velocity);
        var (extra, thrust, aero) = StepSplit(firing: true, atmosphere: atmosphere, velocity: velocity);

        Assert.True(thrust.Magnitude > 0 && aero.Magnitude > 0, "expected both components present");

        Assert.Equal(thrustAlone.Magnitude, thrust.Magnitude, 9);
        Assert.Equal(aeroAlone.Magnitude, aero.Magnitude, 9);

        // And the reported total is those two and nothing else.
        var summed = thrust + aero;
        Assert.Equal(summed.X, extra.X, 12);
        Assert.Equal(summed.Y, extra.Y, 12);
        Assert.Equal(summed.Z, extra.Z, 12);
    }

    // ---------------------------------------------------------------------------------------------
    // Application points. The overlay anchors each force arrow at the point that reproduces the
    // moment the force actually made, so this inversion decides where every aero arrow is drawn.
    // The first implementation had it mirrored through the centre of mass — an arrow on the wrong
    // side of the craft, appearing to produce the opposite moment, which is exactly the kind of
    // wrong that looks right. None of the carry tests touched it.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ApplicationPointRoundTripsThroughTheMomentItProduces()
    {
        // Round trip, not a hand-computed constant: choose an r perpendicular to F, produce the
        // torque it makes, and require the inversion to hand back the same r. A mirrored sign
        // fails this on every axis at once.
        var force = new Vec3(0, 100, 0);
        foreach (var arm in new[]
                 {
                     new Vec3(0, 0, -4),   // engine-aft, the ordinary case
                     new Vec3(0, 0, 4),    // and its mirror, which a sign error maps onto the first
                     new Vec3(3, 0, 0),
                     new Vec3(-2.5, 0, 1.5),
                 })
        {
            var torque = Vec3.Cross(arm, force);
            var recovered = DemoFreePlaySession.ComputeApplicationPoint(force, torque);

            Assert.Equal(arm.X, recovered.X, 9);
            Assert.Equal(arm.Y, recovered.Y, 9);
            Assert.Equal(arm.Z, recovered.Z, 9);
        }
    }

    [Fact]
    public void ApplicationPointReproducesTheMomentEvenWhenTheArmIsNotRecoverable()
    {
        // An arm with a component ALONG the force is not recoverable — sliding a force along its
        // own line of action changes nothing about the moment — so the inversion cannot return the
        // original point and must not pretend to. What it must do is return a point that produces
        // the SAME torque. That is the property the overlay depends on.
        var force = new Vec3(0, 100, 0);
        var arm = new Vec3(0, 7, -4);            // 7 m of it lies along the force
        var torque = Vec3.Cross(arm, force);

        var recovered = DemoFreePlaySession.ComputeApplicationPoint(force, torque);

        Assert.NotEqual(arm.Y, recovered.Y, 6);  // the along-force component is gone, as expected
        var reproduced = Vec3.Cross(recovered, force);
        Assert.Equal(torque.X, reproduced.X, 9);
        Assert.Equal(torque.Y, reproduced.Y, 9);
        Assert.Equal(torque.Z, reproduced.Z, 9);

        // And it is the minimum-norm choice: no component left along the force.
        Assert.Equal(0.0, Vec3.Dot(recovered, force.Normalized), 9);
    }

    [Fact]
    public void ApplicationPointOfANegligibleForceIsTheCentreOfMass()
    {
        // Guards the divide. A force too small to have a meaningful line of action must anchor at
        // the CoM rather than dividing by ~zero and flinging the arrow to infinity.
        var recovered = DemoFreePlaySession.ComputeApplicationPoint(
            new Vec3(0, 1e-9, 0), new Vec3(1, 2, 3));

        Assert.Equal(0.0, recovered.Magnitude, 12);
    }
}
