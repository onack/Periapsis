// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

public class FlowModeDrainTests
{
    [Fact]
    public void NoFlow_tank_never_drains_when_firing()
    {
        var def = new ResourceDefinition("LF", DensityKgPerUnit: 1.0);
        var inv = new ResourceInventory(100, new[]
        {
            ResourceTank.Create(def, 50, 50, stage: 0, flowMode: ResourceFlowMode.NoFlow),
        });
        var thruster = new SimpleThruster("LF", 200, 5.0, Vec3.UnitX);
        var state = new PhysicsState(0, Vec3.Zero, Vec3.Zero, 0, inv.TotalMassKg);

        for (var i = 0; i < 10; i++)
            (state, inv, _) = PoweredPhysics.Step(state, inv, mu: 0, deltaTime: 0.1, thruster, firing: true);

        Assert.Equal(50, inv.Tanks[0].Amount, precision: 12);
        Assert.Equal(150, inv.TotalMassKg, precision: 9);
    }

    [Fact]
    public void AllVessel_drains_first_matching_tank_in_list()
    {
        var def = new ResourceDefinition("LF", 1.0);
        var inv = new ResourceInventory(100, new[]
        {
            new ResourceTank(def, 10, 10),
            new ResourceTank(def, 20, 20),
        });

        var (after, drained) = inv.Drain("LF", 5, ResourceFlowMode.AllVessel);
        Assert.Equal(5, drained, precision: 12);
        Assert.Equal(5, after.Tanks[0].Amount, precision: 12);
        Assert.Equal(20, after.Tanks[1].Amount, precision: 12);

        // A no-flow tank is skipped when an AllVessel tank has fuel.
        var skipped = new ResourceInventory(50, new[]
        {
            ResourceTank.Create(def, 40, 40, flowMode: ResourceFlowMode.NoFlow),
            ResourceTank.Create(def, 10, 10, flowMode: ResourceFlowMode.AllVessel),
        });
        var (afterSkip, drainedSkip) = skipped.Drain("LF", 5, ResourceFlowMode.AllVessel);
        Assert.Equal(5, drainedSkip, precision: 12);
        Assert.Equal(40, afterSkip.Tanks[0].Amount, precision: 12);
        Assert.Equal(5, afterSkip.Tanks[1].Amount, precision: 12);
    }

    [Fact]
    public void StagePriority_prefers_current_stage_tank_then_drains_lower_stages_after_it_is_empty()
    {
        var def = new ResourceDefinition("LF", 1.0);
        // List order: stage-0 first, stage-1 second — StagePriority at current=1 must drain stage-1 first
        var inv = new ResourceInventory(
            dryMassKg: 100,
            tanks: new[]
            {
                ResourceTank.Create(def, 30, 30, stage: 0),
                ResourceTank.Create(def, 30, 30, stage: 1),
            },
            currentStage: 1);

        var (after, drained) = inv.Drain("LF", 10, ResourceFlowMode.StagePriority);
        Assert.Equal(10, drained, precision: 12);
        Assert.Equal(30, after.Tanks[0].Amount, precision: 12); // stage 0 untouched
        Assert.Equal(20, after.Tanks[1].Amount, precision: 12); // stage 1 drained

        // Once the current stage is empty the remainder comes from the lower stage.
        var small = new ResourceInventory(
            100,
            new[]
            {
                ResourceTank.Create(def, 5, 5, stage: 0),
                ResourceTank.Create(def, 5, 5, stage: 1),
            },
            currentStage: 1);
        var (afterSmall, drainedSmall) = small.Drain("LF", 8, ResourceFlowMode.StagePriority);
        Assert.Equal(8, drainedSmall, precision: 12);
        Assert.Equal(0, afterSmall.Tanks[1].Amount, precision: 12); // stage 1 empty
        Assert.Equal(2, afterSmall.Tanks[0].Amount, precision: 12); // remainder from stage 0
    }

    [Fact]
    public void Default_thruster_mode_still_list_order()
    {
        var def = new ResourceDefinition("LF", 1.0);
        var inv = new ResourceInventory(100, new[]
        {
            new ResourceTank(def, 10, 10),
            new ResourceTank(def, 20, 20),
        });
        var thruster = new SimpleThruster("LF", 200, 5.0, Vec3.UnitX);
        var state = new PhysicsState(0, Vec3.Zero, Vec3.Zero, 0, inv.TotalMassKg);

        // 5 kg/s for 1 s → 5 units from first tank
        (state, inv, _) = PoweredPhysics.Step(state, inv, mu: 0, deltaTime: 1.0, thruster, firing: true);

        Assert.Equal(5, inv.Tanks[0].Amount, precision: 6);
        Assert.Equal(20, inv.Tanks[1].Amount, precision: 6);
    }

    [Theory]
    [InlineData("NO_FLOW", ResourceFlowMode.NoFlow)]
    [InlineData("STAGE_PRIORITY_FLOW", ResourceFlowMode.StagePriority)]
    [InlineData("unknown_token", ResourceFlowMode.AllVessel)]
    public void FlowMode_parser_maps_tokens(string token, ResourceFlowMode expected)
    {
        var mode = ResourceFlowModeParser.Parse(token, out var warning);
        Assert.Equal(expected, mode);
        if (token == "unknown_token")
            Assert.NotNull(warning);
        else
            Assert.Null(warning);
    }
}
