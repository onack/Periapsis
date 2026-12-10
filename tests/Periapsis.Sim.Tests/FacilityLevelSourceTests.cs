// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Sim.Career;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1643: the core hook for building level prices and limits from a facility-level mod's config node (<see cref="FacilityLevelSources"/>). Plan 1728 removed the
/// building-levels mod's own reader (<c>mods/CustomBarnKit/Sim</c>) with the rest of the hand-written mod ports, so only the stock path and the hook with no source remain here.
/// </summary>
public sealed class FacilityLevelSourceTests
{
    /// <summary>Equal within 1e-9, both null counting as equal (no limit).</summary>
    private static void Near(double? expected, double? actual)
    {
        if (expected is null || actual is null)
            Assert.Equal(expected is null, actual is null);
        else
            Assert.True(System.Math.Abs(expected.Value - actual.Value) < 1e-9, $"{expected} vs {actual}");
    }

    /// <summary>Plan 1666: stock prices keep every building at three levels, and a career walks 1 to 3 and stops.</summary>
    [Fact]
    public void Stock_buildings_keep_three_levels()
    {
        var prices = FacilityPrices.Of(new Dictionary<string, double[]> { [FacilityBuildings.TrackingStation] = new[] { 0.0, 10.0, 20.0 } });
        var (levels, _) = Career(prices, FacilityLimitsTable.Default);
        levels.SetLevel(FacilityBuildings.TrackingStation, 1);
        Assert.Equal(3, levels.MaxLevelOf(FacilityBuildings.TrackingStation));
        Assert.Null(levels.TryUpgrade(FacilityBuildings.TrackingStation));
        Assert.Null(levels.TryUpgrade(FacilityBuildings.TrackingStation));
        Assert.Equal(3, levels.LevelOf(FacilityBuildings.TrackingStation));
        Assert.True(levels.IsMaxLevel(FacilityBuildings.TrackingStation));
        Assert.NotNull(levels.TryUpgrade(FacilityBuildings.TrackingStation));
        Assert.Equal(3, levels.StockLevelOf(FacilityBuildings.TrackingStation));
        Near(2.5e11, levels.LimitsOf(FacilityBuildings.TrackingStation).DsnPower);
    }

    /// <summary>A career game with 1,000 funds and every building at level 1.</summary>
    private static (FacilityLevels Levels, FundsAccount Funds) Career(FacilityPrices prices, FacilityLimitsTable limits)
    {
        var state = new CareerState { Funds = 1000 };
        var funds = new FundsAccount(state, () => DifficultyPresets.ForMode("Career"));
        return (new FacilityLevels("Career", state, 1, prices, funds, null, limits), funds);
    }

    /// <summary>Plan 2157: a host's mod prices (<see cref="FacilityPrices.WithCosts"/>, taken by <see cref="FacilityLevels.ReplacePrices"/>) set what an upgrade costs and how many levels a building has; other buildings keep the install's figures.</summary>
    [Fact]
    public void A_hosts_prices_replace_the_install_figures_and_level_counts_of_the_buildings_it_priced()
    {
        var stock = FacilityPrices.Of(new Dictionary<string, double[]>
        {
            [FacilityBuildings.Vab] = new[] { 0.0, 50.0, 100.0 },
            [FacilityBuildings.TrackingStation] = new[] { 0.0, 10.0, 20.0 },
        });
        var (levels, funds) = Career(stock, FacilityLimitsTable.Default);
        levels.SetLevel(FacilityBuildings.Vab, 1);
        levels.SetLevel(FacilityBuildings.TrackingStation, 1);
        Near(50.0, levels.UpgradeBasePrice(FacilityBuildings.Vab));

        levels.ReplacePrices(levels.Prices.WithCosts(new Dictionary<string, double[]>
        {
            [FacilityBuildings.Vab] = new[] { 56.0, 225.0, 845.0 },
            [FacilityBuildings.TrackingStation] = new[] { 38.0, 150.0, 563.0, 2185.0 },
        }));

        Near(225.0, levels.UpgradeBasePrice(FacilityBuildings.Vab));
        Assert.Equal(3, levels.MaxLevelOf(FacilityBuildings.Vab));
        Assert.Equal(4, levels.MaxLevelOf(FacilityBuildings.TrackingStation));
        // An upgrade charges the mod's price: 1,000 funds buy the station's level 2 (150) and 3 (563), then the fourth (2185) is refused.
        Assert.Null(levels.TryUpgrade(FacilityBuildings.TrackingStation));
        Assert.Null(levels.TryUpgrade(FacilityBuildings.TrackingStation));
        Near(1000 - 150 - 563, funds.Balance);
        Assert.False(levels.IsMaxLevel(FacilityBuildings.TrackingStation));
        Assert.NotNull(levels.TryUpgrade(FacilityBuildings.TrackingStation));
        Assert.Equal(3, levels.LevelOf(FacilityBuildings.TrackingStation));

        // Prices for no building leave the install figures and counts alone.
        var same = stock.WithCosts(new Dictionary<string, double[]>());
        Near(50.0, same.UpgradeCost(FacilityBuildings.Vab, 2));
        Assert.Equal(3, same.LevelCount(FacilityBuildings.Vab));
        Assert.Empty(same.LevelCounts);
    }

    [Fact]
    public void With_no_source_the_stock_figures_are_unchanged()
    {
        var empty = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "periapsis-1643-" + Guid.NewGuid().ToString("N")));
        var database = ConfigDatabase.Build(empty.FullName);
        var warnings = new List<string>();
        var stockPrices = FacilityPrices.Of(new Dictionary<string, double[]> { [FacilityBuildings.Vab] = new[] { 0.0, 7.0, 9.0 } });
        var (limits, prices) = FacilityLevelSources.Apply(FacilityLimitsTable.Default, stockPrices, database, warnings, Array.Empty<IFacilityLevelSource>());
        Assert.Same(FacilityLimitsTable.Default, limits);
        Assert.Same(stockPrices, prices);
        Assert.Empty(warnings);
    }
}
