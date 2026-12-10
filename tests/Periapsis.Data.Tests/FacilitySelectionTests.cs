// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>Plan 262: node order, tier choice and the node-to-action table, which both heads share.</summary>
public class FacilitySelectionTests
{
    private static FacilityNode Node(string name, FacilityTierArray? tiers = null) => new()
    {
        Name = name,
        Tiers = tiers,
        LocalPosition = (1f, 2f, 3f),
        LocalRotation = SceneQuaternion.Identity,
        LocalScale = (1f, 1f, 1f),
    };

    private static FacilityTierArray Tiers() => new()
    {
        Tier1 = (0, 11),
        Tier2 = (0, 22),
        Tier3 = (0, 33),
    };

    [Fact]
    public void PadFirstOrder_PutsLaunchPadFirst_AndKeepsTheRestInOrder()
    {
        var nodes = new[] { Node("VehicleAssemblyBuilding"), Node("Runway"), Node("LaunchPad"), Node("Crawlerway") };
        var order = FacilitySelection.PadFirstOrder(nodes).Select(n => n.Name).ToArray();
        Assert.Equal(new[] { "LaunchPad", "VehicleAssemblyBuilding", "Runway", "Crawlerway" }, order);
    }

    [Fact]
    public void PadFirstOrder_WithoutAPad_IsTheCatalogueOrder()
    {
        var nodes = new[] { Node("B"), Node("A") };
        Assert.Equal(new[] { "B", "A" }, FacilitySelection.PadFirstOrder(nodes).Select(n => n.Name).ToArray());
        Assert.Empty(FacilitySelection.PadFirstOrder(Array.Empty<FacilityNode>()));
    }

    [Theory]
    [InlineData(1, 11)]
    [InlineData(2, 22)]
    [InlineData(0, 33)]
    [InlineData(9, 33)]
    public void ChosenTierRef_PicksTheTier_AndFallsBackToTheTopOne(int tier, long expectedPathId)
    {
        var node = Node("LaunchPad", Tiers());
        Assert.Equal((0, expectedPathId), FacilitySelection.ChosenTierRef(node, tier));
    }

    [Fact]
    public void ChosenTierRef_OnAConnector_Throws()
    {
        Assert.Throws<ArgumentException>(() => FacilitySelection.ChosenTierRef(Node("VAB_MC"), 3));
    }

    [Theory]
    [InlineData("VehicleAssemblyBuilding", FacilityAction.VesselEditor)]
    [InlineData("SpaceplaneHangar", FacilityAction.VesselEditor)]
    [InlineData("LaunchPad", FacilityAction.LaunchPad)]
    [InlineData("TrackingStation", FacilityAction.TrackingStation)]
    [InlineData("MissionControl", FacilityAction.MissionControl)]
    [InlineData("ResearchAndDevelopment", FacilityAction.ScienceArchive)]
    [InlineData("Administration", FacilityAction.Administration)]
    [InlineData("AstronautComplex", FacilityAction.AstronautComplex)]
    [InlineData("Runway", FacilityAction.Notice)]
    [InlineData("FlagPole", FacilityAction.None)]
    [InlineData("", FacilityAction.None)]
    public void ActionFor_IsTheNodeToActionTable(string name, FacilityAction expected)
    {
        Assert.Equal(expected, FacilitySelection.ActionFor(name));
    }

    [Fact]
    public void SpawnMarkerSiteOffset_ComposesTheNodePlacementWithTheMarker()
    {
        // The runway node: turned 90 degrees about y (x, z) -> (z, -x), at (-150, 24.8, 490.75). A marker (-6, 0.1, -1150) in the prefab
        // lands at (-1150 - 150, 24.9, 6 + 490.75).
        var s = (float)Math.Sqrt(0.5);
        var node = new FacilityNode
        {
            Name = "Runway",
            LocalPosition = (-150f, 24.8f, 490.75f),
            LocalRotation = new SceneQuaternion(0, s, 0, s),
            LocalScale = (1f, 1f, 1f),
        };
        var p = FacilitySelection.SpawnMarkerSiteOffset(node, (-6.0, 0.1, -1150.0));
        Assert.Equal(-1300.0, p.X, 0.01);
        Assert.Equal(24.9, p.Y, 0.01);
        Assert.Equal(496.75, p.Z, 0.01);
    }
}
