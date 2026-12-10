// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 086: tanks of one stage drain together, in proportion to what each holds.</summary>
public class EvenStageDrain086Tests
{
    private static readonly ResourceDefinition Lf = ResourceDefinition.Create("LiquidFuel", 5.0);
    private static readonly ResourceDefinition Ox = ResourceDefinition.Create("Oxidizer", 5.0);

    private static bool Near(double a, double b) => System.Math.Abs(a - b) < 1e-9;

    private static HashSet<int> All(int count) => new(Enumerable.Range(0, count));

    [Fact]
    public void Two_tanks_of_one_stage_drain_in_proportion_to_what_each_holds_and_empty_together()
    {
        // Equal tanks drain equally.
        var equal = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 400, 400, stage: 6),
            ResourceTank.Create(Lf, 400, 400, stage: 6),
        });

        var (equalAfter, equalDrained) = equal.Drain("LiquidFuel", 200, All(2));

        Assert.True(Near(equalDrained, 200));
        Assert.True(Near(equalAfter.Tanks[0].Amount, 300));
        Assert.True(Near(equalAfter.Tanks[1].Amount, 300));

        // Unequal tanks drain proportionally and empty together.
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 300, 400, stage: 6),
            ResourceTank.Create(Lf, 100, 400, stage: 6),
        });

        var (after, _) = inv.Drain("LiquidFuel", 200, All(2));
        Assert.True(Near(after.Tanks[0].Amount, 150));
        Assert.True(Near(after.Tanks[1].Amount, 50));

        var (empty, drained) = after.Drain("LiquidFuel", 200, All(2));
        Assert.True(Near(drained, 200));
        Assert.Equal(0.0, empty.Tanks[0].Amount);
        Assert.Equal(0.0, empty.Tanks[1].Amount);
    }

    [Fact]
    public void A_request_past_the_group_empties_it_exactly_and_the_rest_comes_from_the_next_stage()
    {
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 0.3, 400, stage: 6),
            ResourceTank.Create(Lf, 0.7, 400, stage: 6),
            ResourceTank.Create(Lf, 300, 400, stage: 5),
            ResourceTank.Create(Lf, 100, 400, stage: 5),
        });

        var (after, drained) = inv.Drain("LiquidFuel", 41, All(4));

        Assert.True(Near(drained, 41));
        Assert.Equal(0.0, after.Tanks[0].Amount);
        Assert.Equal(0.0, after.Tanks[1].Amount);
        Assert.True(Near(after.Tanks[2].Amount, 300 - 40 * 0.75));
        Assert.True(Near(after.Tanks[3].Amount, 100 - 40 * 0.25));
    }

    [Fact]
    public void NoFlow_tanks_and_other_resources_are_untouched_and_not_counted()
    {
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 100, 100, stage: 6),
            ResourceTank.Create(Lf, 100, 100, stage: 6, flowMode: ResourceFlowMode.NoFlow),
            ResourceTank.Create(Ox, 100, 100, stage: 6),
            ResourceTank.Create(Lf, 100, 100, stage: 6),
        });

        var (after, drained) = inv.Drain("LiquidFuel", 100, All(4));

        Assert.True(Near(drained, 100));
        Assert.True(Near(after.Tanks[0].Amount, 50));
        Assert.True(Near(after.Tanks[1].Amount, 100));
        Assert.True(Near(after.Tanks[2].Amount, 100));
        Assert.True(Near(after.Tanks[3].Amount, 50));
    }

    [Fact]
    public void A_lower_stage_is_untouched_while_a_higher_stage_holds_fuel()
    {
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(Lf, 100, 100, stage: 3),
            ResourceTank.Create(Lf, 100, 100, stage: 6),
            ResourceTank.Create(Lf, 100, 100, stage: 6),
        });

        var (after, _) = inv.Drain("LiquidFuel", 199, All(3));

        Assert.True(Near(after.Tanks[0].Amount, 100));
        Assert.True(Near(after.Tanks[1].Amount, 0.5));
        Assert.True(Near(after.Tanks[2].Amount, 0.5));
    }
}
