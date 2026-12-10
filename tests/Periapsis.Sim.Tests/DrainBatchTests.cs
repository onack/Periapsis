// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1504: draining many thruster groups on one copy of the tanks gives the inventory the fold of single drains gives, to the bit.</summary>
public class DrainBatchTests
{
    private static readonly ResourceDefinition Lf = ResourceDefinition.Create("LiquidFuel", 5);
    private static readonly ResourceDefinition Ox = ResourceDefinition.Create("Oxidizer", 5);

    private static ResourceInventory MakeInventory(Random rng, int tanks)
    {
        var list = new List<ResourceTank>();
        for (var i = 0; i < tanks; i++)
        {
            var def = i % 2 == 0 ? Lf : Ox;
            var max = 50 + rng.Next(200);
            var amount = rng.Next(4) == 0 ? 0 : rng.NextDouble() * max;
            list.Add(ResourceTank.Create(def, amount, max, stage: rng.Next(4), ownerPartInstanceId: "p" + i));
        }
        return new ResourceInventory(800, list);
    }

    private static List<FeedTankSet> MakeFeeds(Random rng, int groups, int tanks)
    {
        var feeds = new List<FeedTankSet>();
        for (var g = 0; g < groups; g++)
        {
            var set = new FeedTankSet();
            for (var t = 0; t < tanks; t++)
            {
                if (rng.Next(3) != 0)
                    continue;
                set.Add(t);
                set.SetDropStage(t, rng.Next(5) - 1);
            }
            feeds.Add(set);
        }
        return feeds;
    }

    [Fact]
    public void BatchEqualsFoldOfSingleDrains()
    {
        var rng = new Random(1504);
        for (var round = 0; round < 25; round++)
        {
            var inventory = MakeInventory(rng, 30 + round);
            var feeds = MakeFeeds(rng, 12, inventory.Tanks.Count);
            var mixes = new[]
            {
                new[] { new PropellantMixEntry("LiquidFuel", 0.45), new PropellantMixEntry("Oxidizer", 0.55) },
                new[] { new PropellantMixEntry("LiquidFuel", 1.0) },
                new[] { new PropellantMixEntry("MonoPropellant", 1.0) },
            };

            var folded = inventory;
            var batch = new ResourceInventory.DrainBatch(inventory);
            for (var g = 0; g < feeds.Count; g++)
            {
                var mix = mixes[g % mixes.Length];
                var burned = rng.NextDouble() * 120;
                folded = folded.DrainMix(mix, burned, feeds[g]);
                batch.DrainMix(mix, burned, feeds[g]);
            }

            var result = batch.Result;
            Assert.Equal(folded.Tanks.Count, result.Tanks.Count);
            for (var i = 0; i < folded.Tanks.Count; i++)
                Assert.Equal(BitConverter.DoubleToInt64Bits(folded.Tanks[i].Amount), BitConverter.DoubleToInt64Bits(result.Tanks[i].Amount));
            Assert.Equal(BitConverter.DoubleToInt64Bits(folded.TotalMassKg), BitConverter.DoubleToInt64Bits(result.TotalMassKg));
        }
    }

    [Fact]
    public void BatchThatTookNothingReturnsTheSourceInventory()
    {
        var inventory = MakeInventory(new Random(7), 10);
        var batch = new ResourceInventory.DrainBatch(inventory);
        batch.DrainMix(new[] { new PropellantMixEntry("MonoPropellant", 1.0) }, 10, new FeedTankSet { 0, 1 });
        batch.DrainMix(new[] { new PropellantMixEntry("LiquidFuel", 1.0) }, 0, new FeedTankSet { 0, 1 });
        Assert.Same(inventory, batch.Result);

        // A batch that does take fuel does not change the source inventory.
        var source = MakeInventory(new Random(9), 10);
        var before = source.Tanks.Select(t => t.Amount).ToArray();
        var drained = new ResourceInventory.DrainBatch(source);
        drained.DrainMix(new[] { new PropellantMixEntry("LiquidFuel", 1.0) }, 20, new FeedTankSet { 0, 2, 4, 6 });
        _ = drained.Result;
        Assert.Equal(before, source.Tanks.Select(t => t.Amount).ToArray());
    }
}
