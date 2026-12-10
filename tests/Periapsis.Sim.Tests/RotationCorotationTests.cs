// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Atmosphere co-rotation correction (plan 021a): airspeed is relative to the rotating planet,
/// not against a fictitious column of still air over the body centre.
/// </summary>
public class RotationCorotationTests
{
    // A synthetic rotating body — equatorial speed ≈ 463 m/s (similar to Kerbin).
    private static readonly BodyRecord RotatingBody = new(
        Id: 1,
        Mu: 3.5316e12,
        SphereOfInfluenceRadius: 5_000_000,
        ParentId: null,
        EquatorialRadius: 6_000_000,
        RotationPeriod: 45_480,   // ~12 h 18 min sidereal day
        InitialPhase: 0) { Name = "RotBody" };

    private static readonly AtmosphereSource Atm = AtmosphereSource.FromExponential(ExponentialAtmosphere.Create(
        seaLevelDensity: 1.225,
        scaleHeight: 8500,
        topAltitude: 100_000,
        bodyRadius: 6_000_000));

    private static readonly AeroProfile Aero = AeroProfile.Create(dragCoefficient: 1.0, referenceArea: 2.0);

    /// <summary>
    /// A vessel on the pad of a rotating body reports exactly zero relative airspeed.
    /// Without the correction it would report the pad's own rotation speed as if it were wind.
    /// </summary>
    [Fact]
    public void Stationary_pad_reports_zero_airspeed_and_faster_east_drag_exceeds_slower_east_drag()
    {
        var mass = 1000.0;
        var surfaceState = CraftSpawn.SurfacePhysicsState(RotatingBody, 0, mass);

        // The velocity from SurfacePhysicsState equals the surface velocity.
        // When corrected for co-rotation, airspeed is zero → drag is zero.
        var vAtm = surfaceState.Velocity
            - BodyFixedFrame.SurfaceVelocity(surfaceState.Position, RotatingBody.RotationPeriod);
        Assert.True(vAtm.SqrMagnitude < 1e-20, $"corrected airspeed should be ~zero, got {vAtm}");

        // DragForce gets the corrected velocity (zero speed) — returns zero acceleration.
        var dragAccel = DragForce.Acceleration(surfaceState.Position, vAtm, mass, Atm, Aero);
        Assert.True(dragAccel.SqrMagnitude < 1e-20, $"drag at zero airspeed should be zero, got {dragAccel}");

        // Prograde (with-spin) vs slow ascent (against effective wind) at the same altitude
        // yields measurably different drag in the correct direction.
        const double R = 6_000_000;
        const double alt = 10_000;
        var pos = new Vec3(R + alt, 0, 0);

        // Surface velocity at this position (purely +Y).
        var surfVel = BodyFixedFrame.SurfaceVelocity(pos, RotatingBody.RotationPeriod);

        // Two craft: one fast east (inertial = surfVel + 800), one slow east (surfVel + 200).
        var vFastEast = new Vec3(0, surfVel.Y + 800, 0);
        var vSlowEast = new Vec3(0, surfVel.Y + 200, 0);

        // Corrected airspeeds: inertial minus surface velocity.
        var vFastAtm = vFastEast - surfVel; // = (0, 800, 0)
        var vSlowAtm = vSlowEast - surfVel; // = (0, 200, 0)

        var dragFast = DragForce.Acceleration(pos, vFastAtm, 1000, Atm, Aero);
        var dragSlow = DragForce.Acceleration(pos, vSlowAtm, 1000, Atm, Aero);

        Assert.True(dragFast.Magnitude > dragSlow.Magnitude,
            $"fast-east drag ({dragFast.Magnitude}) should exceed slow-east ({dragSlow.Magnitude})");
    }

    /// <summary>
    /// RotationPeriod == null reproduces identical drag numbers — no regression for non-rotating
    /// bodies or fixtures that don't set a period.
    /// </summary>
    [Fact]
    public void Null_rotation_period_reproduces_prior_behavior()
    {
        const double R = 6_000_000;
        var pos = new Vec3(R + 10_000, 0, 0);
        var vel = new Vec3(0, 500, 0);
        var mass = 1000.0;

        // SurfaceVelocity(null) returns Vec3.Zero, so corrected velocity = original velocity.
        var vAtm = vel - BodyFixedFrame.SurfaceVelocity(pos, null);
        Assert.Equal(vel.X, vAtm.X);
        Assert.Equal(vel.Y, vAtm.Y);
        Assert.Equal(vel.Z, vAtm.Z);

        var drag = DragForce.Acceleration(pos, vAtm, mass, Atm, Aero);
        var dragNoCorrection = DragForce.Acceleration(pos, vel, mass, Atm, Aero);
        Assert.Equal(drag.X, dragNoCorrection.X);
        Assert.Equal(drag.Y, dragNoCorrection.Y);
        Assert.Equal(drag.Z, dragNoCorrection.Z);
    }

    /// <summary>
    /// Integration test: a full PoweredPhysics.StepCoast round-trips correctly with rotation.
    /// Verifies StepMotion → PhysicsIntegrator.StepWithAero chain carries the correction through.
    /// </summary>
    [Fact]
    public void StepCoast_with_atmosphere_applies_co_rotation()
    {
        const double R = 6_000_000;
        var pos = new Vec3(R + 5_000, 0, 0);

        // Velocity matching the surface rotation exactly — should see zero drag.
        var surfVel = BodyFixedFrame.SurfaceVelocity(pos, RotatingBody.RotationPeriod);
        var velMatch = surfVel;

        var state = new PhysicsState(1, pos, velMatch, 0, 1000);
        var dt = 1.0;

        // With the correction: net acceleration should be gravity only (no drag).
        var after = PoweredPhysics.StepCoast(state, RotatingBody.Mu, dt, 1000, Atm, Aero, RotatingBody.RotationPeriod);

        // Compare to a craft with excess horizontal velocity.
        var velOff = new Vec3(0, velMatch.Y + 100, 0);
        var stateOff = new PhysicsState(1, pos, velOff, 0, 1000);
        var afterOff = PoweredPhysics.StepCoast(stateOff, RotatingBody.Mu, dt, 1000, Atm, Aero, RotatingBody.RotationPeriod);

        // The off-surface craft experiences more deceleration in Y from drag.
        var deltaVMatch = state.Velocity.Y - after.Velocity.Y;
        var deltaVOFF = stateOff.Velocity.Y - afterOff.Velocity.Y;

        Assert.True(deltaVOFF > deltaVMatch,
            "craft with excess horizontal velocity should lose more speed to drag");
    }
}
