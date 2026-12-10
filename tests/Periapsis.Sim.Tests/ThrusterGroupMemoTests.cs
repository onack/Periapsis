// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1504: <see cref="ActiveEngines.BuildThrusterGroups"/> gives the same answer again for equal inputs, and never an old one when an input changed.</summary>
public class ThrusterGroupMemoTests
{
    private const string Config = """
        PART
        {
            name = engineA
            mass = 0.001
            MODULE
            {
                name = ModuleEngines
                maxThrust = 250
                atmosphereCurve
                {
                    key = 0 350
                    key = 1 280
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 0.9
                }
                PROPELLANT
                {
                    name = Oxidizer
                    ratio = 1.1
                }
            }
        }

        PART
        {
            name = fuelTank
            mass = 0.002
        }
        """;

    private static readonly HashSet<string> Decouplers = new(StringComparer.Ordinal) { "dec" };
    private static readonly ResourceDefinition Lf = ResourceDefinition.Create("LiquidFuel", 5.0);
    private static readonly ResourceDefinition Ox = ResourceDefinition.Create("Oxidizer", 5.0);
    private static readonly PartCatalogue Catalogue = PartCatalogue.FromText(Config);

    private static CraftAssemblyPart[] Stack() => new[]
    {
        new CraftAssemblyPart("pod", "fuelTank", new Pose(Vec3.Zero, Quat.Identity), 1.0),
        new CraftAssemblyPart("tankU", "fuelTank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "pod"),
        new CraftAssemblyPart("engU", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, ParentInstanceId: "tankU"),
        new CraftAssemblyPart("dec", "dec", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, ParentInstanceId: "engU"),
        new CraftAssemblyPart("tankL", "fuelTank", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: "dec"),
        new CraftAssemblyPart("engL", "engineA", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 1, ParentInstanceId: "tankL"),
    };

    private static ResourceInventory Inventory(double upper, string lowerOwner = "tankL") => new(1000, new[]
    {
        ResourceTank.Create(Lf, upper, 100, ownerPartInstanceId: "tankU"),
        ResourceTank.Create(Ox, 100, 100, ownerPartInstanceId: "tankU"),
        ResourceTank.Create(Lf, 80, 100, ownerPartInstanceId: lowerOwner),
        ResourceTank.Create(Ox, 100, 100, ownerPartInstanceId: lowerOwner),
    });

    private static HashSet<string> Both() => new(StringComparer.Ordinal) { "engU", "engL" };

    private static void AssertSame(IReadOnlyList<ActiveEngines.ThrusterGroup> expected, IReadOnlyList<ActiveEngines.ThrusterGroup> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].EnginePartIndices, actual[i].EnginePartIndices);
            Assert.Equal(expected[i].FeedTankIndices.OrderBy(x => x), actual[i].FeedTankIndices.OrderBy(x => x));
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected[i].Thruster.ThrustForceNewtons), BitConverter.DoubleToInt64Bits(actual[i].Thruster.ThrustForceNewtons));
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected[i].Thruster.PropellantMassFlowKgPerSec), BitConverter.DoubleToInt64Bits(actual[i].Thruster.PropellantMassFlowKgPerSec));
        }
    }

    /// <summary>A build from a copy of the part list: another list, so never served from what was kept for the first.</summary>
    private static IReadOnlyList<ActiveEngines.ThrusterGroup> Fresh(
        CraftAssemblyPart[] parts, HashSet<string> activated, ResourceInventory inv,
        IReadOnlyDictionary<string, double>? limits = null, IReadOnlyDictionary<string, bool>? modes = null, ISet<string>? flamedOut = null) =>
        ActiveEngines.BuildThrusterGroups(parts.ToArray(), activated, Catalogue.ByName, Decouplers, inv, null, limits, modes, flamedOut);

    [Fact]
    public void Equal_inputs_give_the_kept_answer_and_a_changed_activated_set_gives_a_new_one()
    {
        var parts = Stack();
        var activated = Both();
        var first = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, Inventory(90));
        // The amounts changed every tick, the owners did not.
        var second = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, Inventory(40));
        Assert.Same(first, second);
        AssertSame(Fresh(parts, activated, Inventory(40)), second);

        Assert.Equal(2, first.Count);
        activated.Remove("engU");
        var third = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, Inventory(40));
        Assert.NotSame(first, third);
        Assert.Single(third);
        AssertSame(Fresh(parts, activated, Inventory(40)), third);
    }

    [Fact]
    public void A_changed_thrust_limit_gives_a_new_answer()
    {
        var parts = Stack();
        var activated = Both();
        var inv = Inventory(90);
        var limits = new Dictionary<string, double>(StringComparer.Ordinal);
        var first = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, inv, null, limits);
        limits["engL"] = 0.5;
        var second = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, inv, null, limits);
        Assert.NotSame(first, second);
        AssertSame(Fresh(parts, activated, inv, limits), second);
        var thrusts = second.Select(g => g.Thruster.ThrustForceNewtons).OrderBy(x => x).ToArray();
        Assert.Equal(thrusts[1] / 2, thrusts[0], precision: 3);
    }

    [Fact]
    public void A_changed_engine_mode_or_flame_out_gives_a_new_answer()
    {
        var parts = Stack();
        var activated = Both();
        var inv = Inventory(90);
        var modes = new Dictionary<string, bool>(StringComparer.Ordinal);
        var flamed = new HashSet<string>(StringComparer.Ordinal);
        var first = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, inv, null, null, modes, flamed);
        modes["engU"] = true;
        var second = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, inv, null, null, modes, flamed);
        Assert.NotSame(first, second);
        AssertSame(Fresh(parts, activated, inv, null, modes, flamed), second);
        flamed.Add("engL");
        var third = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, inv, null, null, modes, flamed);
        Assert.NotSame(second, third);
        AssertSame(Fresh(parts, activated, inv, null, modes, flamed), third);
    }

    [Fact]
    public void A_different_tank_owner_or_another_part_list_gives_a_new_answer()
    {
        var parts = Stack();
        var activated = Both();
        var first = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, Inventory(90));
        var moved = Inventory(90, lowerOwner: "tankU");
        var second = ActiveEngines.BuildThrusterGroups(parts, activated, Catalogue.ByName, Decouplers, moved);
        Assert.NotSame(first, second);
        AssertSame(Fresh(parts, activated, moved), second);

        var fewer = parts.Where(p => p.PartInstanceId != "engL").ToArray();
        var third = ActiveEngines.BuildThrusterGroups(fewer, activated, Catalogue.ByName, Decouplers, moved);
        Assert.NotSame(second, third);
        Assert.Single(third);
    }
}
