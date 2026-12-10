// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 024's momentum-consistency property, tested on the force side — the half
/// <see cref="GimbalAuthorityTests"/> cannot reach, because it only exercises
/// <see cref="FlightControls.ControlTorque"/>.
/// <para>
/// A gimbal deflection is a <b>rotation of the thrust vector</b>. Three things must therefore hold
/// together, and asserting the torque alone catches none of them: axial thrust falls by
/// <c>cos θ</c>, a lateral component of <c>sin θ</c> appears, and total impulse is unchanged
/// because a rotation preserves magnitude. Take the torque without rotating the force and the
/// gimbal becomes a second reaction wheel manufacturing angular momentum — the failure mode 024's
/// Solution section names explicitly.
/// </para>
/// <para>
/// The sign is just as important and easier to miss: the deflection must follow the <i>signed</i>
/// torque. A magnitude-only derivation (an <c>Abs</c> in the wrong place) tilts the thrust the same
/// way for nose-up and nose-down, so one of the two commands pushes the craft laterally the wrong
/// way while its torque points correctly.
/// </para>
/// </summary>
public class GimbalThrustRotationTests
{
    private const double Mass = 1_000.0;

    // Vacuum, gravity-free, drag-free: PoweredPhysics documents mu = 0 as the free-space test mode,
    // so the only Δv in these steps is the thrust being measured.
    private static PhysicsState FreeSpace() => new(
        DominantBodyId: 1,
        Position: new Vec3(1_000_000, 0, 0),
        Velocity: Vec3.Zero,
        UniversalTime: 0,
        Mass: Mass);

    private static IReadOnlyList<CraftAssemblyPart> OnePart() => new[]
    {
        new CraftAssemblyPart("core", "core", new Pose(Vec3.Zero, Quat.Identity), Mass),
    };

    private static SimpleThruster Engine() =>
        new("LF", specificImpulseSeconds: 300, propellantMassFlowKgPerSec: 5);

    // A tank with far more propellant than one second of flow can drain, so mass change over the
    // measured step stays negligible against the direction terms being asserted.
    private static ResourceInventory Fuelled() =>
        new(Mass, new[] { new ResourceTank(new ResourceDefinition("LF", 1.0), 100_000, 100_000) });

    /// <summary>Δv over one step at a given gimbal deflection, in the body frame (identity attitude).</summary>
    private static Vec3 DeltaV(double gimbalPitchRadians, double gimbalYawRadians = 0)
    {
        var state = FreeSpace();
        var inventory = Fuelled();
        var attitude = new AttitudeState(Quat.Identity, Vec3.Zero);

        var (after, _, _, _, _, _, _) = PoweredPhysics.StepWithAttitude(
            state,
            inventory,
            mu: 0,
            deltaTime: 1.0,
            attitude,
            OnePart(),
            new Dictionary<string, PartDragCubes>(),
            DragCubeSamplerTests.Fixture(),
            momentOfInertia: 1_000.0,
            controlTorque: Vec3.Zero,
            thruster: Engine(),
            firing: true,
            atmosphere: null,
            flowMode: ResourceFlowMode.AllVessel,
            throttle: 1.0,
            thrustDirectionOverride: null,
            rotationPeriodSeconds: null,
            liftingSurfacesByPartName: null,
            gimbalPitchRadians: gimbalPitchRadians,
            gimbalYawRadians: gimbalYawRadians);

        return after.Velocity - state.Velocity;
    }

    [Fact]
    public void DeflectionRotatesTheThrustVectorRatherThanScalingIt_on_pitch_and_yaw_and_opposite_pitch_pushes_opposite_ways()
    {
        const double theta = 0.20; // ~11.5°, beyond any stock cone, so every term is unmistakable
        var straight = DeltaV(0);
        var deflected = DeltaV(theta);

        // Undeflected thrust is pure body +Z (the un-gimballed direction).
        Assert.True(System.Math.Abs(straight.X) < 1e-9, $"straight thrust has X component {straight.X:E3}");
        Assert.True(System.Math.Abs(straight.Y) < 1e-9, $"straight thrust has Y component {straight.Y:E3}");
        Assert.True(straight.Z > 0, $"straight thrust should be +Z, got {straight.Z:F6}");

        var full = straight.Magnitude;

        // A rotation preserves magnitude: total impulse unchanged, only its direction moved.
        Assert.Equal(full, deflected.Magnitude, 6);

        // Axial down by cos θ, lateral up to sin θ — hand-computed from the undeflected magnitude,
        // not read back from the implementation.
        Assert.Equal(full * System.Math.Cos(theta), deflected.Z, 6);
        Assert.Equal(full * System.Math.Sin(theta), System.Math.Abs(deflected.Y), 6);

        // Opposite pitch deflections push opposite ways, with the same axial loss either way.
        const double smaller = 0.15;
        var up = DeltaV(smaller);
        var down = DeltaV(-smaller);
        Assert.Equal(up.Z, down.Z, 6);
        Assert.Equal(-up.Y, down.Y, 6);
        Assert.True(System.Math.Abs(up.Y) > 1e-6, $"deflection produced no lateral component at all ({up.Y:E3})");

        // Yaw deflects the thrust on the other axis, with the same rotation properties.
        var yawed = DeltaV(0, smaller);
        Assert.Equal(full, DeltaV(0).Magnitude, 6);
        Assert.Equal(full, yawed.Magnitude, 6);
        Assert.Equal(full * System.Math.Cos(smaller), yawed.Z, 6);
        Assert.Equal(full * System.Math.Sin(smaller), System.Math.Abs(yawed.X), 6);
    }

    [Fact]
    public void CommandedTorqueAndThrustRotationAgreeInSign()
    {
        // The two halves of the gimbal must describe the same physical event. ControlTorque reports
        // a torque and the deflection that produced it; the deflection then rotates the thrust. For
        // an engine mounted aft (arm along body -Z) with thrust along body +Z, the lateral force
        // that rotation produces must generate a torque of the SAME sign as the one ControlTorque
        // asked for — otherwise the craft is told to pitch one way while the engine pushes it the
        // other, and only one of the two directions is wrong, so a single-sign test misses it.
        const double arm = 4.0;
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, 0, -arm),
            ConeHalfAngleRadians: 0.20,
            ThrustShare: 100_000.0);

        foreach (var commandedRate in new[] { 0.5, -0.5 })
        {
            var result = FlightControls.ControlTorque(
                new FlightControls(Throttle: 1, Attitude: Quat.Identity, PitchRate: commandedRate),
                new AttitudeState(Quat.Identity, Vec3.Zero),
                momentOfInertia: 50_000.0,
                reactionWheelTorque: default,
                rcsThrusters: null,
                rcsEnabled: false,
                gimbalMounts: new[] { mount },
                throttle: 1.0);

            Assert.True(
                System.Math.Abs(result.Torque.X) > 1e-9,
                $"no pitch torque produced for commanded rate {commandedRate}");

            // Torque the rotated thrust actually produces about the mount: tau = r x F.
            var thrust = new Vec3(0, 0, mount.ThrustShare);
            var deflected = Quat.FromAxisAngle(Vec3.UnitX, result.GimbalPitchRadians).Rotate(thrust);
            var physicalTorque = Vec3.Cross(mount.ComRelativePosition, deflected);

            Assert.True(
                System.Math.Sign(physicalTorque.X) == System.Math.Sign(result.Torque.X),
                $"commanded rate {commandedRate}: ControlTorque asked for pitch torque " +
                $"{result.Torque.X:F1} N·m, but the deflection it reported " +
                $"({result.GimbalPitchRadians:F4} rad) rotates the thrust into a torque of " +
                $"{physicalTorque.X:F1} N·m — opposite signs mean the engine pushes the craft the " +
                "wrong way");
        }
    }
}
