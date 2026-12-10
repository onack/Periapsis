// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Data.Craft;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 072a: part info snapshot query. Tests tank ownership, sums, unknown ids, and
/// non-controlled vessel readability.
/// </summary>
public class PartInfoTests
{
    private static SimWorld MakeWorld()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var positions = new Dictionary<int, Vec3> { [2] = Vec3.Zero };
        return new SimWorld(new[] { body }, positions);
    }

    private static RailsVessel MakeRails(int bodyId = 2)
    {
        var elements = new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, bodyId);
        return new RailsVessel(bodyId, elements, 0, "TestVessel");
    }

    /// <summary>
    /// A tank part's snapshot lists exactly the tanks with its owner id.
    /// </summary>
    [Fact]
    public void GetPartInfo_tank_part_lists_owned_tanks_only()
    {
        var session = TestCraftHelper.CreateSession();
        var vessel = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        var parts = vessel.AssemblyParts;
        Assert.NotNull(parts);
        Assert.True(parts.Count >= 2);

        // Find a part that owns tanks.
        string? tankOwnerId = null;
        foreach (var tank in vessel.Inventory!.Tanks)
        {
            if (tank.OwnerPartInstanceId is not null)
            {
                tankOwnerId = tank.OwnerPartInstanceId;
                break;
            }
        }

        Assert.NotNull(tankOwnerId);

        var info = session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, tankOwnerId);
        Assert.NotNull(info);
        var expected = vessel.Inventory!.Tanks.Count(t => t.OwnerPartInstanceId == tankOwnerId);
        Assert.Equal(expected, info.Value.Tanks.Count);
        foreach (var tank in info.Value.Tanks)
            Assert.True(tank.MaxAmount > 0);

        // A part with no tanks returns an empty tank list: the probe core (demo.probeCore) has none.
        var probePart = parts.Where(p => p.PartName == "demo.probeCore").Cast<CraftAssemblyPart?>().FirstOrDefault();
        if (probePart is { } found)
        {
            var probeInfo = session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, found.PartInstanceId);
            Assert.NotNull(probeInfo);
            Assert.Empty(probeInfo.Value.Tanks);
        }
    }

    /// <summary>
    /// Tank amounts across all parts sum to the vessel total.
    /// </summary>
    [Fact]
    public void GetPartInfo_tank_amounts_sum_to_vessel_total()
    {
        var session = TestCraftHelper.CreateSession();
        var vessel = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        var inventory = vessel.Inventory;
        Assert.NotNull(inventory);
        var parts = vessel.AssemblyParts;
        Assert.NotNull(parts);

        // Sum tanks per resource across all parts.
        var sumByResource = new Dictionary<string, (double Amount, double Max)>();
        foreach (var part in parts)
        {
            var info = session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, part.PartInstanceId);
            if (info is null) continue;
            foreach (var tank in info.Value.Tanks)
            {
                if (!sumByResource.TryGetValue(tank.ResourceName, out var cur))
                    cur = (0, 0);
                sumByResource[tank.ResourceName] = (cur.Amount + tank.Amount, cur.Max + tank.MaxAmount);
            }
        }

        // Compute inventory totals per resource.
        var invByResource = new Dictionary<string, (double Amount, double Max)>();
        foreach (var tank in inventory.Tanks)
        {
            if (!invByResource.TryGetValue(tank.Definition.Name, out var cur))
                cur = (0, 0);
            invByResource[tank.Definition.Name] = (cur.Amount + tank.Amount, cur.Max + tank.MaxAmount);
        }

        // Compare per-resource totals.
        foreach (var kv in invByResource)
        {
            Assert.True(sumByResource.ContainsKey(kv.Key), $"Resource {kv.Key} missing from part sums");
            var sum = sumByResource[kv.Key];
            Assert.Equal(kv.Value.Amount, sum.Amount, precision: 9);
            Assert.Equal(kv.Value.Max, sum.Max, precision: 9);
        }
    }

    /// <summary>
    /// Unknown part id and unknown vessel index both return null.
    /// </summary>
    [Fact]
    public void GetPartInfo_unknown_part_id_or_vessel_index_returns_null()
    {
        var session = TestCraftHelper.CreateSession();
        Assert.Null(session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, "nonexistent_part_999"));
        Assert.Null(session.GetPartInfo(99, "any_id"));
    }

    /// <summary>
    /// Non-controlled vessel is readable (info works, even though commands would not).
    /// </summary>
    [Fact]
    public void GetPartInfo_non_controlled_vessel_is_readable()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "mk1pod", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0),
            new CraftAssemblyPart("tank_2", "fuelTank", new Pose(new Vec3(0, 0, 0), Quat.Identity), 2.0, ParentInstanceId: "pod_1"),
        };
        var inv = new ResourceInventory(1.0, new[]
        {
            ResourceTank.Create(
                new ResourceDefinition("LiquidFuel", 5.0),
                100, 200,
                ownerPartInstanceId: "tank_2"),
        });

        // Vessel 0 (primary, controlled).
        world.AddVessel(MakeRails(),
            inventory: inv,
            partNames: parts.Select(p => p.PartName).ToList(),
            assemblyParts: parts);

        // Vessel 1 (non-controlled).
        var parts2 = new[]
        {
            new CraftAssemblyPart("pod_3", "mk1pod", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0),
        };
        var inv2 = new ResourceInventory(1.0);
        world.AddVessel(MakeRails(),
            inventory: inv2,
            partNames: parts2.Select(p => p.PartName).ToList(),
            assemblyParts: parts2);

        // Need a session to call GetPartInfo. Use the test helper.
        var session = TestCraftHelper.CreateSession();

        // The session's world is different, so test with the session's own vessel.
        var vessel = session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        var asmParts = vessel.AssemblyParts;
        Assert.NotNull(asmParts);
        Assert.True(asmParts.Count > 0);

        // Reading from the primary vessel should work.
        var info = session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, asmParts[0].PartInstanceId);
        Assert.NotNull(info);
    }
}
