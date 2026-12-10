// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 153: when one engine group runs dry partway through a step, the other groups keep burning for the remainder
/// (the step used to coast with every engine off, reporting zero thrust). Vacuum, no gravity, so the velocity gain is
/// exactly the sum of segment impulses with the mass each segment starts at.
/// </summary>
public class GroupBurnoutMidStep153Tests
{
    private const double Dt = 0.02;
    private const double DryKg = 1000.0;
    private const double MdotA = 20.0;
    private const double MdotB = 30.0;
    private const double TankBPlenty = 50_000;

    private static readonly Vec3 Direction = new(0, 0, 1);

    private static SimpleThruster EngineA() => new("LF", specificImpulseSeconds: 300, propellantMassFlowKgPerSec: MdotA);
    private static SimpleThruster EngineB() => new("LF", specificImpulseSeconds: 250, propellantMassFlowKgPerSec: MdotB);

    /// <summary>Group A feeds from tank 0, group B from tank 1 (1 kg per unit).</summary>
    private static (ResourceInventory Inv, List<ActiveEngines.ThrusterGroup> Groups) Fixture(double tankA, double tankB)
    {
        var def = new ResourceDefinition("LF", 1.0);
        var inv = new ResourceInventory(DryKg, new[]
        {
            new ResourceTank(def, tankA, 100_000),
            new ResourceTank(def, tankB, 100_000),
        });
        var groups = new List<ActiveEngines.ThrusterGroup>
        {
            new(EngineA(), new HashSet<int> { 0 }, new[] { 0 }),
            new(EngineB(), new HashSet<int> { 1 }, new[] { 1 }),
        };
        return (inv, groups);
    }

    private static PhysicsState Start(double mass) => new(1, new Vec3(600_000, 0, 0), Vec3.Zero, 0, mass);

    private static (double Expected, double Fa, double Fb) ExpectedGain(double tA, double m0, double tB = Dt)
    {
        var fa = EngineA().ThrustForceNewtonsAtPressure(0);
        var fb = EngineB().ThrustForceNewtonsAtPressure(0);
        // Segment 1: both burn for tA. Segment 2: only B burns for the rest, from the lighter mass.
        var gain = (fa + fb) / m0 * tA;
        var m1 = m0 - (MdotA + MdotB) * tA;
        gain += fb / m1 * (tB - tA);
        return (gain, fa, fb);
    }

    [Fact]
    public void AdvancePowered_SurvivorKeepsBurningAfterTheOtherGroupRunsDry_and_all_groups_dry_mid_step_coast_the_remainder()
    {
        var (inv, groups) = Fixture(MdotA * 0.01, TankBPlenty);
        var m0 = inv.TotalMassKg;
        var (state, invAfter, extra) = PoweredPhysics.Step(
            Start(m0), inv, 0, Dt, EngineB(), firing: true, throttle: 1.0,
            thrustDirectionOverride: Direction, thrusterGroups: groups);

        var (expected, _, _) = ExpectedGain(0.01, m0);
        Assert.True(System.Math.Abs(state.Velocity.Z - expected) < 1e-9 * expected);
        // B drained a full step of flow; A drained its 0.2 kg and no more.
        Assert.True(System.Math.Abs(invAfter.TotalMassKg - (m0 - MdotA * 0.01 - MdotB * Dt)) < 1e-9);
        Assert.True(extra.Z > 0);
        _ = state;

        var (dryInv, dryGroups) = Fixture(MdotA * 0.01, MdotB * 0.01);
        var dryM0 = dryInv.TotalMassKg;
        var (dryState, _, dryExtra) = PoweredPhysics.Step(
            Start(dryM0), dryInv, 0, Dt, EngineB(), firing: true, throttle: 1.0,
            thrustDirectionOverride: Direction, thrusterGroups: dryGroups);

        var fa = EngineA().ThrustForceNewtonsAtPressure(0);
        var fb = EngineB().ThrustForceNewtonsAtPressure(0);
        var dryExpected = (fa + fb) / dryM0 * 0.01;
        Assert.True(System.Math.Abs(dryState.Velocity.Z - dryExpected) < 1e-9 * dryExpected);
        Assert.True(System.Math.Abs(dryExtra.Z) < 1e-9);
    }

    private static (PhysicsState State, ResourceInventory Inv, Vec3 Extra, Vec3 Thrust) AttitudeStep(
        ResourceInventory inv, List<ActiveEngines.ThrusterGroup> groups)
    {
        var parts = new[]
        {
            new CraftAssemblyPart("p", "p", new Pose(Vec3.Zero, Quat.Identity), inv.TotalMassKg),
        };
        var (state, invAfter, extra, _, thrust, _, _) = PoweredPhysics.StepWithAttitude(
            Start(inv.TotalMassKg), inv, 0, Dt, new AttitudeState(Quat.Identity, Vec3.Zero),
            parts, new Dictionary<string, PartDragCubes>(), DragCubeSamplerTests.Fixture(),
            momentOfInertia: 1_000.0, controlTorque: Vec3.Zero,
            thruster: EngineB(), firing: true, atmosphere: null, throttle: 1.0, thrusterGroups: groups);
        return (state, invAfter, extra, thrust);
    }

    [Fact]
    public void AttitudePath_SurvivorKeepsBurningAfterTheOtherGroupRunsDry_and_all_groups_dry_mid_step_coast_the_remainder()
    {
        var (inv, groups) = Fixture(MdotA * 0.01, TankBPlenty);
        var m0 = inv.TotalMassKg;
        var (state, invAfter, extra, thrust) = AttitudeStep(inv, groups);

        var (expected, _, _) = ExpectedGain(0.01, m0);
        Assert.True(System.Math.Abs(state.Velocity.Z - expected) < 1e-9 * expected);
        Assert.True(System.Math.Abs(invAfter.TotalMassKg - (m0 - MdotA * 0.01 - MdotB * Dt)) < 1e-9);
        Assert.True(extra.Z > 0);
        Assert.True(thrust.Z > 0);

        var (dryInv, dryGroups) = Fixture(MdotA * 0.01, MdotB * 0.01);
        var dryM0 = dryInv.TotalMassKg;
        var (dryState, _, dryExtra, _) = AttitudeStep(dryInv, dryGroups);

        var fa = EngineA().ThrustForceNewtonsAtPressure(0);
        var fb = EngineB().ThrustForceNewtonsAtPressure(0);
        var dryExpected = (fa + fb) / dryM0 * 0.01;
        Assert.True(System.Math.Abs(dryState.Velocity.Z - dryExpected) < 1e-9 * dryExpected);
        Assert.True(System.Math.Abs(dryExtra.Z) < 1e-9);
    }
}
