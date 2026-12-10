// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Headless;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class HandoffAndStagingTests
{
    const string TestBodies = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    [Fact]
    public void Headless_physics_burn_then_handoff_to_rails()
    {
        var session = TestCraftHelper.CreateHeadlessSession(
            physicsMode: true,
            burnSeconds: 2.0,
            enableHandoff: true);

        Assert.Equal(FlightMode.Physics, session.Mode);

        // Burn 2 s
        session.Step(1.0);
        session.Step(1.0);
        Assert.Equal(FlightMode.Physics, session.Mode);

        // Coast — default HandoffPolicy needs 1 coast step → rails
        session.Step(1.0);
        Assert.Equal(FlightMode.Rails, session.Mode);
        Assert.NotNull(session.Flight?.Rails);

        // Further steps stay on rails without thruster
        var ut0 = session.Flight!.UniversalTime;
        session.Step(2.0);
        Assert.Equal(FlightMode.Rails, session.Mode);
        Assert.Equal(ut0 + 2.0, session.Flight.UniversalTime, precision: 6);
        Assert.Contains("mode=Rails", session.FormatLine());
    }

    [Fact]
    public void Headless_no_handoff_stays_physics()
    {
        var session = TestCraftHelper.CreateHeadlessSession(
            physicsMode: true,
            burnSeconds: 1.0,
            enableHandoff: false);

        session.Step(1.0); // burn
        session.Step(3.0); // coast without handoff
        Assert.Equal(FlightMode.Physics, session.Mode);
    }

    [Fact]
    public void FlightSession_handoff_denied_while_thrusting()
    {
        const int id = 1;
        const double mu = 1e14;
        var body = new BodyRecord(id, mu, 1e12, null, EquatorialRadius: 6e6);
        var bodies = new[] { body };
        var positions = new Dictionary<int, Vec3> { [id] = Vec3.Zero };
        var rails = new RailsVessel(id, new OrbitalElements(8e6, 0, 0, 0, 0, 0, 0, id), 0);
        var session = FlightSession.FromRails(rails, HandoffPolicy.Default).EnterPhysics(bodies, mass: 100);

        var thrust = new Vec3(0, 0.5, 0);
        Assert.False(session.CanHandoffToRails(bodies, thrust));
        var after = session.TryHandoffToRails(bodies, thrust);
        Assert.Equal(FlightMode.Physics, after.Mode);

        // Zero extra accel after enough coast steps in Advance path
        session = session.Advance(1.0, maxStep: 1.0, bodies, positions, extraAcceleration: Vec3.Zero);
        Assert.Equal(FlightMode.Rails, session.Mode);
    }

    [Fact]
    public void Demo_staged_tanks_and_StagePriority_drain_order()
    {
        // Build inventory directly (no craft file needed)
        var lf = new Periapsis.Sim.Resources.ResourceDefinition("LiquidFuel", 0.005);
        var tanks = new[]
        {
            Periapsis.Sim.Resources.ResourceTank.Create(lf, 30, 30, stage: 1),
            Periapsis.Sim.Resources.ResourceTank.Create(lf, 50, 50, stage: 0),
        };
        var inv = new Periapsis.Sim.Resources.ResourceInventory(dryMassKg: 0.0055, tanks, currentStage: 1);
        Assert.Equal(1, inv.CurrentStage);
        Assert.Equal(2, inv.Tanks.Count);
        Assert.Equal(1, inv.Tanks[0].Stage);
        Assert.Equal(30, inv.Tanks[0].Amount, precision: 12);
        Assert.Equal(0, inv.Tanks[1].Stage);
        Assert.Equal(50, inv.Tanks[1].Amount, precision: 12);

        var (after, drained) = inv.Drain("LiquidFuel", 10, Periapsis.Sim.Resources.ResourceFlowMode.StagePriority);
        Assert.Equal(10, drained, precision: 12);
        Assert.Equal(20, after.Tanks[0].Amount, precision: 12); // stage 1
        Assert.Equal(50, after.Tanks[1].Amount, precision: 12); // stage 0 untouched
    }

    [Fact]
    public void Headless_StagePriority_burn_drains_stage1_first()
    {
        var session = TestCraftHelper.CreateHeadlessSession(
            physicsMode: true,
            burnSeconds: 2.0,
            enableHandoff: false,
            flowMode: ResourceFlowMode.StagePriority,
            currentStage: 1);

        var s1_0 = session.Inventory!.Tanks[0].Amount;
        var s0_0 = session.Inventory.Tanks[1].Amount;
        Assert.Equal(1, session.Inventory.Tanks[0].Stage);

        session.Step(1.0);
        session.Step(1.0);

        Assert.True(session.Inventory.Tanks[0].Amount < s1_0);
        Assert.Equal(s0_0, session.Inventory.Tanks[1].Amount, precision: 9);
    }

    [Fact]
    public void ActivateStage_drops_higher_stage_tanks()
    {
        var def = new ResourceDefinition("LiquidFuel", 0.005);
        var inv = new ResourceInventory(
            dryMassKg: 5.5,
            tanks: new[]
            {
                ResourceTank.Create(def, 30, 30, stage: 1),
                ResourceTank.Create(def, 50, 50, stage: 0),
            },
            currentStage: 1);

        // Drop stage-1 tanks + 0.5 kg dry (synthetic jettison mass)
        var after = Staging.ActivateStage(inv, droppedDryMass: 0.5);
        Assert.Equal(0, after.CurrentStage);
        Assert.Single(after.Tanks);
        Assert.Equal(0, after.Tanks[0].Stage);
        Assert.Equal(50, after.Tanks[0].Amount, precision: 12);
        Assert.Equal(5.0, after.DryMassKg, precision: 12);
        // prop mass only stage-0: 50 * 0.005 = 0.25; dry 5.0 → total 5.25
        Assert.Equal(5.25, after.TotalMassKg, precision: 12);

        // Default form: an owned tank above the new stage is dropped too.
        var owned = new ResourceInventory(
            dryMassKg: 5.5,
            tanks: new[] { ResourceTank.Create(def, 30, 30, stage: 1, ownerPartInstanceId: "tank_2") },
            currentStage: 1);
        Assert.Empty(Staging.ActivateStage(owned).Tanks);
    }

    [Fact]
    public void ActivateStage_owner_aware_keeps_owned_tanks_and_drops_unowned_ones()
    {
        var def = new ResourceDefinition("LiquidFuel", 0.005);
        var inv = new ResourceInventory(
            dryMassKg: 5.5,
            tanks: new[]
            {
                ResourceTank.Create(def, 30, 30, stage: 1, ownerPartInstanceId: "tank_2"),
                ResourceTank.Create(def, 40, 40, stage: 1),
                ResourceTank.Create(def, 50, 50, stage: 0, ownerPartInstanceId: "tank_3"),
            },
            currentStage: 1);

        var after = Staging.ActivateStage(inv, droppedDryMass: 0, onlyUnownedTanks: true);

        Assert.Equal(0, after.CurrentStage);
        Assert.Equal(2, after.Tanks.Count);
        Assert.Contains(after.Tanks, t => t.OwnerPartInstanceId == "tank_2" && System.Math.Abs(t.Amount - 30) < 1e-9);
        Assert.Contains(after.Tanks, t => t.OwnerPartInstanceId == "tank_3" && System.Math.Abs(t.Amount - 50) < 1e-9);
        Assert.DoesNotContain(after.Tanks, t => t.OwnerPartInstanceId is null);
    }

    [Fact]
    public void ActivateStage_at_zero_is_noop_in_both_forms()
    {
        var inv = new ResourceInventory(10, Array.Empty<ResourceTank>(), currentStage: 0);
        Assert.Same(inv, Staging.ActivateStage(inv, droppedDryMass: 1));
        Assert.Same(inv, Staging.ActivateStage(inv, droppedDryMass: 0, onlyUnownedTanks: true));
    }
}
