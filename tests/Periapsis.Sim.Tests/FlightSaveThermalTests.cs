// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 070 Block 4: part temperatures round-trip through save/load, missing temperatures
/// in old saves load as null (ambient), and temperatures survive DecouplerSplit partitioning.
/// </summary>
public class FlightSaveThermalTests
{
    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);

    private static SimWorld MakeWorld() =>
        new(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });

    private static RailsVessel MakeRails() =>
        new(2, new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 0, 2), 0, "Thermal");

    private static CraftAssemblyPart[] Stack() => new[]
    {
        new CraftAssemblyPart("pod_1", "pod", new Pose(new Vec3(0, 6, 0), Quat.Identity), 1.0, ParentInstanceId: null),
        new CraftAssemblyPart("shieldTop_2", "heatShield", new Pose(new Vec3(0, 7, 0), Quat.Identity), 0.5, ParentInstanceId: "pod_1"),
        new CraftAssemblyPart("dec_3", "decoupler", new Pose(new Vec3(0, 4, 0), Quat.Identity), 0.5, ParentInstanceId: "pod_1"),
        new CraftAssemblyPart("tankLow_4", "fuelTank", new Pose(new Vec3(1, 2, 0), Quat.Identity), 2.0, ParentInstanceId: "dec_3"),
        new CraftAssemblyPart("eng_5", "engine", new Pose(new Vec3(0, 0, 0), Quat.Identity), 1.5, ParentInstanceId: "dec_3"),
    };

    private static SimWorld WorldWithStack()
    {
        var world = MakeWorld();
        var parts = Stack();
        world.AddVessel(MakeRails(), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        return world;
    }

    [Fact]
    public void Save_round_trip_preserves_part_temperatures_within_tolerance()
    {
        var world = WorldWithStack();
        var temps = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["pod_1"] = 300.0,
            ["shieldTop_2"] = 1200.5,
            ["dec_3"] = 450.75,
            ["tankLow_4"] = 350.125,
            ["eng_5"] = 650.9375,
        };
        world.SetPartTemperatures(0, temps);

        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { Body }).Vessels[0];

        Assert.NotNull(loaded.PartTemperatures);
        Assert.Equal(5, loaded.PartTemperatures.Count);

        foreach (var (partId, expectedTemp) in temps)
        {
            Assert.True(loaded.PartTemperatures.ContainsKey(partId));
            var loadedTemp = loaded.PartTemperatures[partId];
            Assert.True(System.Math.Abs(loadedTemp - expectedTemp) < 1e-9,
                $"Part {partId}: expected {expectedTemp}, got {loadedTemp}");
        }
    }

    [Fact]
    public void Save_without_temperatures_loads_with_null()
    {
        var world = WorldWithStack();
        // Don't set any temperatures

        var text = world.ToFlightSaveText();
        Assert.DoesNotContain("PERIAPSIS_PART_TEMPERATURES", text);

        var loaded = SimWorld.FromFlightSave(text, new[] { Body });

        Assert.Single(loaded.Vessels);
        Assert.Null(loaded.Vessels[0].PartTemperatures);
    }

    [Fact]
    public void Skin_temperatures_round_trip_exactly_beside_the_interior_ones_as_each_parts_tempExt_plan_579()
    {
        var world = WorldWithStack();
        var interior = new Dictionary<string, double>(StringComparer.Ordinal) { ["pod_1"] = 412.3456789012345, ["eng_5"] = 650.5 };
        var skin = new Dictionary<string, double>(StringComparer.Ordinal) { ["pod_1"] = 1387.123456789012, ["tankLow_4"] = 301.5 };
        world.SetPartTemperatures(0, interior);
        world.SetPartSkinTemperatures(0, skin);

        var text = world.ToFlightSaveText();
        Assert.Contains("tempExt", text);
        var loaded = SimWorld.FromFlightSave(text, new[] { Body }).Vessels[0];

        Assert.Equal(412.3456789012345, loaded.PartTemperatures!["pod_1"]);
        Assert.Equal(1387.123456789012, loaded.PartSkinTemperatures!["pod_1"]);
        Assert.Equal(301.5, loaded.PartSkinTemperatures["tankLow_4"]);
        Assert.Equal(2, loaded.PartSkinTemperatures.Count);
    }

    [Fact]
    public void Save_without_skin_temperatures_writes_no_tempExt_and_loads_with_null_plan_579()
    {
        var world = WorldWithStack();
        world.SetPartTemperatures(0, new Dictionary<string, double>(StringComparer.Ordinal) { ["pod_1"] = 500.0 });

        var text = world.ToFlightSaveText();
        Assert.DoesNotContain("tempExt", text);
        var loaded = SimWorld.FromFlightSave(text, new[] { Body }).Vessels[0];

        Assert.Null(loaded.PartSkinTemperatures);
        Assert.Equal(500.0, loaded.PartTemperatures!["pod_1"]);
    }

    [Fact]
    public void Staging_split_gives_each_piece_its_own_skin_temperatures_plan_579()
    {
        var world = WorldWithStack();
        world.SetPartSkinTemperatures(0, new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["pod_1"] = 900.0, ["tankLow_4"] = 800.0,
        });

        world.DecouplerSplit(0, new HashSet<string> { "dec_3" });

        Assert.Equal(900.0, world.Vessels[0].PartSkinTemperatures!["pod_1"]);
        Assert.Single(world.Vessels[0].PartSkinTemperatures!);
        Assert.Equal(800.0, world.Vessels[1].PartSkinTemperatures!["tankLow_4"]);
    }

    [Fact]
    public void Staging_split_gives_each_piece_its_own_temperatures()
    {
        var world = WorldWithStack();
        world.SetPartTemperatures(0, new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["pod_1"] = 300.0,
            ["shieldTop_2"] = 1200.0,
            ["dec_3"] = 400.0,
            ["tankLow_4"] = 450.0,
            ["eng_5"] = 500.0,
        });

        var debrisCount = world.DecouplerSplit(0, new HashSet<string> { "dec_3" });

        Assert.Equal(1, debrisCount);
        var primary = world.Vessels[0];
        var debris = world.Vessels[1];

        // Primary: pod and shield temperatures
        Assert.NotNull(primary.PartTemperatures);
        Assert.Equal(2, primary.PartTemperatures.Count);
        Assert.True(System.Math.Abs(primary.PartTemperatures["pod_1"] - 300.0) < 1e-9);
        Assert.True(System.Math.Abs(primary.PartTemperatures["shieldTop_2"] - 1200.0) < 1e-9);

        // Debris: decoupler, tank, and engine temperatures
        Assert.NotNull(debris.PartTemperatures);
        Assert.Equal(3, debris.PartTemperatures.Count);
        Assert.True(System.Math.Abs(debris.PartTemperatures["dec_3"] - 400.0) < 1e-9);
        Assert.True(System.Math.Abs(debris.PartTemperatures["tankLow_4"] - 450.0) < 1e-9);
        Assert.True(System.Math.Abs(debris.PartTemperatures["eng_5"] - 500.0) < 1e-9);

        // After split, round-trip both pieces
        var saveText = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { Body }).ToFlightSaveText();
        var reloaded = SimWorld.FromFlightSave(saveText, new[] { Body });

        Assert.Equal(2, reloaded.Vessels.Count);
        var reloadedPrimary = reloaded.Vessels[0];
        var reloadedDebris = reloaded.Vessels[1];

        Assert.NotNull(reloadedPrimary.PartTemperatures);
        Assert.True(System.Math.Abs(reloadedPrimary.PartTemperatures["pod_1"] - 300.0) < 1e-9);

        Assert.NotNull(reloadedDebris.PartTemperatures);
        Assert.True(System.Math.Abs(reloadedDebris.PartTemperatures["tankLow_4"] - 450.0) < 1e-9);
    }

    [Fact]
    public void Zero_and_very_large_temperatures_round_trip_correctly()
    {
        var world = WorldWithStack();
        var temps = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["pod_1"] = 0.0,
            ["shieldTop_2"] = 2100.0,
            ["dec_3"] = 1e-10,
            ["tankLow_4"] = 1e10,
            ["eng_5"] = 273.15,
        };
        world.SetPartTemperatures(0, temps);

        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { Body }).Vessels[0];

        Assert.NotNull(loaded.PartTemperatures);
        Assert.True(System.Math.Abs(loaded.PartTemperatures["pod_1"] - 0.0) < 1e-15);
        Assert.True(System.Math.Abs(loaded.PartTemperatures["shieldTop_2"] - 2100.0) < 1e-9);
        Assert.True(System.Math.Abs(loaded.PartTemperatures["dec_3"] - 1e-10) < 1e-18);
        Assert.True(System.Math.Abs(loaded.PartTemperatures["tankLow_4"] - 1e10) < 1e5);
        Assert.True(System.Math.Abs(loaded.PartTemperatures["eng_5"] - 273.15) < 1e-9);
    }
}
