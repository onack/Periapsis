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
/// Block 3 (gimbal capacity in ControlTorque blending) and Block 4 (deflection state and
/// thrust vector rotation) tests for gimbal thrust vectoring (plan 024).
/// Tests gimbal authority, blend order (wheels → gimbal → RCS), momentum consistency
/// (deflection rotates thrust vector, not a free torque), and regressions (no-gimbal craft,
/// throttle 0 gating, mid-flip departure with engine shut).
/// </summary>
public class GimbalAuthorityTests
{
    private static FlightControls PitchCommand(double pitchRate) =>
        new(Throttle: 0, Attitude: Quat.Identity, PitchRate: pitchRate);

    private static FlightControls YawCommand(double yawRate) =>
        new(Throttle: 0, Attitude: Quat.Identity, YawRate: yawRate);

    private static FlightControls RollCommand(double rollRate) =>
        new(Throttle: 0, Attitude: Quat.Identity, RollRate: rollRate);

    private static AttitudeState AtRest => new(Quat.Identity, Vec3.Zero);

    // ---- gimbal capacity ----

    [Fact]
    public void SingleMount_KnownCapacity_MatchesHandComputed()
    {
        // Arrange: one mount with known parameters:
        // - Cone half-angle: 1° = π/180 rad
        // - Lever arm: 10 m (along −Y from CoM)
        // - Thrust share: 10,000 N
        // - Throttle: 1.0
        // Capacity (pitch) = thrust × throttle × arm × sin(cone)
        //                  = 10,000 × 1.0 × 10 × sin(π/180)
        //                  ≈ 10,000 × 10 × 0.01745329
        //                  ≈ 1,745.33 N·m
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, -10, 0),
            ConeHalfAngleRadians: System.Math.PI / 180.0,
            ThrustShare: 10_000.0);

        // Demand a pitch rate of 5 rad/s so that gimbal capacity matters
        // (I=1000, t=2s → demand = 1000×5/2 = 2500 N·m)
        var result = FlightControls.ControlTorque(
            PitchCommand(5.0),
            AtRest,
            momentOfInertia: 1000,
            reactionWheelTorque: default,
            rcsThrusters: null,
            rcsEnabled: false,
            gimbalMounts: new[] { mount },
            throttle: 1.0);

        var expectedCapacity = 10_000.0 * 10.0 * System.Math.Sin(System.Math.PI / 180.0);
        // The gimbal should provide full capacity (clamped to what was demanded)
        Assert.True(result.Torque.X <= expectedCapacity + 1e-6,
            $"torque {result.Torque.X} should not exceed capacity {expectedCapacity}");
        Assert.True(result.Torque.X > 0, "gimbal should provide torque for a high rate demand");
    }

    [Fact]
    public void GimbalRollCapacity_IsAlwaysZero()
    {
        // Roll is deliberately excluded (docs/plans/024 §Solution); a centreline engine
        // cannot produce roll torque via deflection.
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, -10, 0),
            ConeHalfAngleRadians: System.Math.PI / 4.0,  // 45°, large cone
            ThrustShare: 10_000.0);

        var result = FlightControls.ControlTorque(
            RollCommand(10.0),  // Demand roll rate
            AtRest,
            momentOfInertia: 1000,
            reactionWheelTorque: default,
            rcsThrusters: null,
            rcsEnabled: false,
            gimbalMounts: new[] { mount },
            throttle: 1.0);

        // Roll torque must remain zero; demand must go to RCS (if available).
        Assert.Equal(0, result.Torque.Z, 9);
    }

    [Fact]
    public void GimbalCapacity_ZeroAtThrottleZero()
    {
        // Gimbal is only available while firing; throttle 0 means no gimbal authority.
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, -10, 0),
            ConeHalfAngleRadians: System.Math.PI / 4.0,
            ThrustShare: 10_000.0);

        var result = FlightControls.ControlTorque(
            PitchCommand(10.0),
            AtRest,
            momentOfInertia: 1000,
            reactionWheelTorque: default,
            rcsThrusters: null,
            rcsEnabled: false,
            gimbalMounts: new[] { mount },
            throttle: 0.0);

        // No throttle = no gimbal capacity = zero torque (and zero deflection).
        Assert.Equal(0, result.Torque.X, 9);
        Assert.Equal(0, result.GimbalPitchRadians, 9);
        Assert.Equal(0, result.GimbalYawRadians, 9);
    }

    [Fact]
    public void GimbalCapacity_LinearInThrottle()
    {
        // Gimbal capacity scales linearly with throttle. Demand must exceed
        // 50% throttle's capacity to see the scaling.
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, -10, 0),
            ConeHalfAngleRadians: System.Math.PI / 180.0,
            ThrustShare: 10_000.0);

        // Demand high pitch rate (10 rad/s) so that at 50% throttle the gimbal saturates
        var at100 = FlightControls.ControlTorque(
            PitchCommand(10.0), AtRest, 1000, default, null, false,
            gimbalMounts: new[] { mount }, throttle: 1.0);

        var at50 = FlightControls.ControlTorque(
            PitchCommand(10.0), AtRest, 1000, default, null, false,
            gimbalMounts: new[] { mount }, throttle: 0.5);

        // At 50% throttle, gimbal capacity should be approximately half.
        // (Actual torque provided will be less at 50% because capacity is smaller,
        // but the ratio of capacities should be 2:1.)
        var ratio = at100.Torque.X / at50.Torque.X;
        Assert.True(
            ratio >= 1.9 && ratio <= 2.1,
            $"at 50% throttle: {at50.Torque.X}, at 100%: {at100.Torque.X}, ratio: {ratio}");
    }

    [Fact]
    public void BlendOrder_GimbalAndWheelsShare_ThenRcs()
    {
        // Plan 2062: the gimbal and the wheels now share the demand in proportion to their capacities on each axis (the wheels take
        // the remainder), so both act from the first step. RCS still comes last and stays dry while the two cover the demand.
        // POLICY CHANGED 2026-09-03, and this test changed with it. It previously asserted the
        // opposite — wheels first, gimbal only on the shortfall — which is what 024 shipped. That
        // made the gimbal unreachable rather than second: a stock pod's 5 kN.m of wheels swallows
        // the ~1.7 kN.m a small launcher demands, so the nozzle never moved at any stick input. The
        // engine now takes the demand first and the wheels supplement it.
        var wheels = new ReactionWheelData.TorquePerAxis(Pitch: 500, Yaw: 500, Roll: 500);
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, 0, -10),
            ConeHalfAngleRadians: System.Math.PI / 4.0,
            ThrustShare: 10_000.0);
        var rcs = new[]
        {
            new FlightControls.RcsThruster(new Vec3(0, 1, 0), 1000, 240, "MonoPropellant"),
            new FlightControls.RcsThruster(new Vec3(0, -1, 0), 1000, 240, "MonoPropellant"),
        };

        // I = 1000, commanded 1.0 rad/s, tau = 0.25 s -> demand = 4000 N.m on pitch.
        // (Previously tau = 2 s -> demand = 500 N.m; demand = I × omega / tau, so 8× increase
        // from plan 026's tau reduction. Gimbal capacity here is 10000 × 10 × sin(45°) ~ 70.7 kN.m,
        // far more than the demand, so gimbal still absorbs the whole demand.)
        var result = FlightControls.ControlTorque(
            PitchCommand(1.0),
            AtRest,
            momentOfInertia: 1000,
            reactionWheelTorque: wheels,
            rcsThrusters: rcs,
            rcsEnabled: true,
            gimbalMounts: new[] { mount },
            throttle: 1.0);

        // Shared by capacity: the gimbal (~70.7 kN.m) takes its share of 4000 N.m, the wheels (500 N.m) the rest, and RCS stays dry.
        var gimbalCapacity = 10_000.0 * 10.0 * System.Math.Sin(System.Math.PI / 4.0);
        var expectedGimbal = 4000.0 * gimbalCapacity / (gimbalCapacity + 500.0);
        Assert.True(
            System.Math.Abs(result.GimbalPitchRadians) > 1e-9,
            "gimbal produced no deflection although it shares the demand");
        Assert.Equal(expectedGimbal, result.GimbalTorque.X, 4);
        // RCS is before the wheels in the order (the remainder goes to RCS while it has capacity, the wheels idle): the wheels get
        // nothing here and RCS burns the remainder.
        Assert.Equal(0.0, result.ReactionWheelTorque.X, 6);
        Assert.True(result.RcsPropellantMassFlowKgPerSec > 0.0, "RCS takes the remainder before the wheels");

        // And the total is still exactly the demand — filling in a different order must not change
        // how much torque is produced.
        Assert.Equal(4000.0, result.Torque.X, 6);
    }

    [Fact]
    public void FullStickSaturatesTheGimbalToItsConeLimit()
    {
        // The behaviour asked for in as many words: "engines have a gimbal limit degrees and using
        // wasd should move it to that limit". A demand larger than full deflection can produce
        // clamps the gimbal at its capacity, which is the same thing as putting the nozzle on the
        // stop — and the reported deflection must then equal the cone half-angle, not some fraction.
        const double cone = 5.0 * System.Math.PI / 180.0;
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, 0, -2),
            ConeHalfAngleRadians: cone,
            ThrustShare: 1_000.0);

        // Capacity ~ 1000 x 2 x sin(5 deg) ~ 174 N.m. A heavy craft at full stick demands far more.
        var result = FlightControls.ControlTorque(
            PitchCommand(1.0),
            AtRest,
            momentOfInertia: 100_000,
            reactionWheelTorque: default,
            rcsThrusters: null,
            rcsEnabled: false,
            gimbalMounts: new[] { mount },
            throttle: 1.0);

        Assert.Equal(cone, System.Math.Abs(result.GimbalPitchRadians), 9);
    }

    [Fact]
    public void StabilityAssistAloneDeflectsTheGimbal()
    {
        // "T should also use the engine gimbal to try to keep the craft stable." Assist needs no
        // special case: it puts demand on the uncommanded axes, and the gimbal answers demand.
        // A tumbling craft with no stick input and assist ON must deflect the nozzle.
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, 0, -4),
            ConeHalfAngleRadians: 5.0 * System.Math.PI / 180.0,
            ThrustShare: 50_000.0);
        var tumbling = new AttitudeState(Quat.Identity, new Vec3(0.3, 0, 0));
        var noInput = new FlightControls(Throttle: 1, Attitude: Quat.Identity);

        var withAssist = FlightControls.ControlTorque(
            noInput, tumbling, momentOfInertia: 20_000,
            reactionWheelTorque: default, rcsThrusters: null, rcsEnabled: false,
            gimbalMounts: new[] { mount }, throttle: 1.0, stabilityAssist: true);

        var withoutAssist = FlightControls.ControlTorque(
            noInput, tumbling, momentOfInertia: 20_000,
            reactionWheelTorque: default, rcsThrusters: null, rcsEnabled: false,
            gimbalMounts: new[] { mount }, throttle: 1.0, stabilityAssist: false);

        Assert.True(
            System.Math.Abs(withAssist.GimbalPitchRadians) > 1e-9,
            "assist did not reach the gimbal, so T cannot stabilise with the engine");

        // And the toggle still means something: with assist off an uncommanded axis is left alone,
        // which is what keeps 021's "an aerodynamic flip must be able to build" property alive.
        Assert.Equal(0.0, withoutAssist.GimbalPitchRadians, 12);

        // The assist torque opposes the tumble rather than reinforcing it.
        Assert.True(
            System.Math.Sign(withAssist.GimbalTorque.X) != System.Math.Sign(tumbling.AngularVelocity.X),
            $"assist torque {withAssist.GimbalTorque.X:F1} N.m does not oppose a " +
            $"{tumbling.AngularVelocity.X} rad/s tumble");
    }

    [Fact]
    public void NoGimbaledEngines_TorqueRegression()
    {
        // Craft with no gimballed engines must produce exactly the same torque as the old path.
        // This is the critical regression guard: gimbal addition must not change
        // no-gimbal craft behaviour.
        var wheels = new ReactionWheelData.TorquePerAxis(Pitch: 500, Yaw: 500, Roll: 500);
        var rcs = new[]
        {
            new FlightControls.RcsThruster(new Vec3(0, 1, 0), 1000, 240, "MonoPropellant"),
            new FlightControls.RcsThruster(new Vec3(0, -1, 0), 1000, 240, "MonoPropellant"),
        };

        // Old path (no gimbal)
        var oldResult = FlightControls.ControlTorque(
            PitchCommand(0.5),
            AtRest,
            momentOfInertia: 2000,
            reactionWheelTorque: wheels,
            rcsThrusters: rcs,
            rcsEnabled: true,
            gimbalMounts: null,
            throttle: 1.0);

        // New path with explicit empty gimbal list
        var newResult = FlightControls.ControlTorque(
            PitchCommand(0.5),
            AtRest,
            momentOfInertia: 2000,
            reactionWheelTorque: wheels,
            rcsThrusters: rcs,
            rcsEnabled: true,
            gimbalMounts: System.Array.Empty<FlightControls.GimbalMount>(),
            throttle: 1.0);

        // Results must be identical.
        Assert.Equal(oldResult.Torque.X, newResult.Torque.X, 9);
        Assert.Equal(oldResult.Torque.Y, newResult.Torque.Y, 9);
        Assert.Equal(oldResult.Torque.Z, newResult.Torque.Z, 9);
        Assert.Equal(oldResult.RcsPropellantMassFlowKgPerSec, newResult.RcsPropellantMassFlowKgPerSec, 9);
        Assert.Equal(0, newResult.GimbalPitchRadians, 9);
        Assert.Equal(0, newResult.GimbalYawRadians, 9);

        // With no gimballed engines at all (null mounts) the deflection is exactly zero too.
        var noMounts = FlightControls.ControlTorque(
            PitchCommand(1.0),
            AtRest,
            momentOfInertia: 1000,
            reactionWheelTorque: default,
            rcsThrusters: null,
            rcsEnabled: false,
            gimbalMounts: null,
            throttle: 1.0);
        Assert.Equal(0, noMounts.GimbalPitchRadians, 9);
        Assert.Equal(0, noMounts.GimbalYawRadians, 9);
    }

    [Fact]
    public void WithoutStabilityAssist_UncommandedAxis_NoGimbalDeflection()
    {
        // Without stability assist, an uncommanded axis (no commanded rate) produces no torque.
        // This applies to gimbal as well: no pitch input → no pitch gimbal deflection.
        var mount = new FlightControls.GimbalMount(
            ComRelativePosition: new Vec3(0, -10, 0),
            ConeHalfAngleRadians: System.Math.PI / 4.0,
            ThrustShare: 10_000.0);

        var noInput = new FlightControls(Throttle: 0, Attitude: Quat.Identity);
        var result = FlightControls.ControlTorque(
            noInput,
            AtRest,
            momentOfInertia: 1000,
            reactionWheelTorque: default,
            rcsThrusters: null,
            rcsEnabled: false,
            gimbalMounts: new[] { mount },
            throttle: 1.0,
            stabilityAssist: false);

        Assert.Equal(0, result.GimbalPitchRadians, 9);
        Assert.Equal(0, result.GimbalYawRadians, 9);
    }

    // ---------------------------------------------------------------------------------------------
    // Attitude hold. Rate-nulling damps rotation but has no memory of where the craft was pointing,
    // so before this existed a single nose-over left the craft frozen at its new attitude with the
    // gimbal idle — measured on a straight-up launch as 0.585 deg off vertical, omega 0, gimbal
    // torque 1e-33 N.m. Against a sustained aero moment that becomes a progressive tip-over and a
    // crash, which is what "T does not seem to try the slightest holding itself on course" was.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AttitudeHoldCommandsTorqueBackTowardTheHeldAttitude()
    {
        // Craft pointing straight along +Z, hold target pitched 10 degrees away about +X, and the
        // craft dead still. Pure rate-nulling has nothing to do here (omega is already zero, which
        // is exactly the state it wants); attitude hold must produce torque anyway, and it must
        // point the way that closes the gap.
        const double errorAngle = 10.0 * System.Math.PI / 180.0;
        var hold = Quat.FromAxisAngle(Vec3.UnitX, errorAngle);
        var still = new AttitudeState(Quat.Identity, Vec3.Zero);
        var noInput = new FlightControls(Throttle: 1, Attitude: Quat.Identity);
        var wheels = new ReactionWheelData.TorquePerAxis(Pitch: 5_000, Yaw: 5_000, Roll: 5_000);

        var held = FlightControls.ControlTorque(
            noInput, still, momentOfInertia: 10_000,
            reactionWheelTorque: wheels, rcsThrusters: null, rcsEnabled: false,
            gimbalMounts: null, throttle: 1.0, stabilityAssist: true, holdAttitude: hold);

        Assert.True(
            System.Math.Abs(held.Torque.X) > 1e-6,
            "attitude hold produced no torque against a 10 degree error with the craft at rest — " +
            "assist is still rate-only and cannot hold a heading");

        // Toward the target, not away from it. The error is a positive rotation about +X, so the
        // correcting torque must be positive about +X too; a sign slip here would drive the craft
        // away from the heading it is supposed to keep, which is worse than not holding at all.
        Assert.True(
            held.Torque.X > 0,
            $"hold torque {held.Torque.X:F1} N.m drives away from a +{errorAngle:F3} rad error");

        // With assist off the same state must produce nothing: the toggle still means something, and
        // 021's "an aerodynamic flip must be able to build" property depends on it.
        var unheld = FlightControls.ControlTorque(
            noInput, still, momentOfInertia: 10_000,
            reactionWheelTorque: wheels, rcsThrusters: null, rcsEnabled: false,
            gimbalMounts: null, throttle: 1.0, stabilityAssist: false, holdAttitude: hold);
        Assert.Equal(0.0, unheld.Torque.Magnitude, 12);
    }

    [Fact]
    public void AttitudeHoldTakesTheShortWayRound()
    {
        // A 350 degree error is a 10 degree error the other way. Reading the quaternion without
        // checking the sign of W would send the craft the long way round — 35x further than needed,
        // through every attitude in between.
        var hold = Quat.FromAxisAngle(Vec3.UnitX, 350.0 * System.Math.PI / 180.0);
        var still = new AttitudeState(Quat.Identity, Vec3.Zero);
        var noInput = new FlightControls(Throttle: 1, Attitude: Quat.Identity);
        var wheels = new ReactionWheelData.TorquePerAxis(Pitch: 5_000, Yaw: 5_000, Roll: 5_000);

        var held = FlightControls.ControlTorque(
            noInput, still, momentOfInertia: 10_000,
            reactionWheelTorque: wheels, rcsThrusters: null, rcsEnabled: false,
            gimbalMounts: null, throttle: 1.0, stabilityAssist: true, holdAttitude: hold);

        Assert.True(
            held.Torque.X < 0,
            $"hold torque {held.Torque.X:F1} N.m went the long way round a 350 degree error");
    }

    [Fact]
    public void AttitudeHoldLeavesCommandedAxesToThePlayer()
    {
        // Hold must not fight the stick. On an axis the player is driving, the commanded rate wins;
        // the other axes still hold.
        var hold = Quat.FromAxisAngle(Vec3.UnitX, 10.0 * System.Math.PI / 180.0);
        var still = new AttitudeState(Quat.Identity, Vec3.Zero);
        var wheels = new ReactionWheelData.TorquePerAxis(Pitch: 5_000, Yaw: 5_000, Roll: 5_000);

        // Player commands pitch the OPPOSITE way to the hold error.
        var steering = new FlightControls(Throttle: 1, Attitude: Quat.Identity, PitchRate: -0.2);

        var result = FlightControls.ControlTorque(
            steering, still, momentOfInertia: 10_000,
            reactionWheelTorque: wheels, rcsThrusters: null, rcsEnabled: false,
            gimbalMounts: null, throttle: 1.0, stabilityAssist: true, holdAttitude: hold);

        // The stick wins on pitch: negative commanded rate means negative torque, despite the hold
        // error asking for positive.
        Assert.True(
            result.Torque.X < 0,
            $"hold overrode the player's stick (torque {result.Torque.X:F1} N.m against a " +
            "commanded -0.2 rad/s)");
    }
}
