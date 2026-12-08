// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2160: the limit rows a host's building-levels mod answers (<see cref="FacilityLevels.ReplaceLimitRows"/>) take the place of the table's figures for the stats they
/// name, and nothing else changes; with no rows the stock table is in use.
/// </summary>
public sealed class FacilityHostLimitsTests
{
    private static FacilityLevels Career(int level)
    {
        var state = new CareerState { Funds = 1000 };
        var funds = new FundsAccount(state, () => DifficultyPresets.ForMode("Career"));
        var levels = new FacilityLevels("Career", state, 1, FacilityPrices.None, funds, null, FacilityLimitsTable.Default);
        foreach (var building in FacilityBuildings.All)
            levels.SetLevel(building, level);
        return levels;
    }

    private static FacilityLimitRow Row(string building, int level, string key, double? value) => new(building, level, key, value, "[test] host", "");

    private static IReadOnlyList<FacilityLimitRow> ModdedPartCount() => new[]
    {
        Row(FacilityBuildings.Vab, 1, FacilityLimitKeys.MaxParts, 12),
        Row(FacilityBuildings.Vab, 2, FacilityLimitKeys.MaxParts, 99),
        Row(FacilityBuildings.Vab, 3, FacilityLimitKeys.MaxParts, null),
    };

    [Fact]
    public void Without_host_rows_the_stock_part_count_limit_stands()
    {
        var levels = Career(1);
        Assert.Equal(30, levels.LimitsOf(FacilityBuildings.Vab).MaxParts);
        Assert.Null(levels.HostLimitRows);
    }

    [Fact]
    public void A_host_part_count_limit_refuses_a_craft_the_stock_limit_allows()
    {
        var stats = new CraftLimitStats(20, 1.0, null);
        var stock = Career(1);
        Assert.Null(FacilityLimitRules.LaunchRefusal(stock, FacilityBuildings.Vab, FacilityBuildings.LaunchPad, stats));

        var modded = Career(1);
        modded.ReplaceLimitRows(ModdedPartCount());
        Assert.Equal(12, modded.LimitsOf(FacilityBuildings.Vab).MaxParts);
        Assert.NotNull(FacilityLimitRules.LaunchRefusal(modded, FacilityBuildings.Vab, FacilityBuildings.LaunchPad, stats));
    }

    [Fact]
    public void A_host_row_with_no_value_is_no_limit_and_other_stats_keep_the_table()
    {
        var levels = Career(3);
        levels.ReplaceLimitRows(ModdedPartCount());
        Assert.Null(levels.LimitsOf(FacilityBuildings.Vab).MaxParts);
        // The action-group figures of the VAB and the pad's mass were not named, so they stay the stock ones.
        Assert.True(levels.LimitsOf(FacilityBuildings.Vab).CustomActionGroups);
        Assert.Null(levels.LimitsOf(FacilityBuildings.LaunchPad).MaxMassTonnes);
        var low = Career(1);
        low.ReplaceLimitRows(ModdedPartCount());
        Assert.Equal(18, low.LimitsOf(FacilityBuildings.LaunchPad).MaxMassTonnes);
    }

    /// <summary>
    /// Plan 2179: the original game's SPH launch dialog at level 1 reads the runway's Length 20, Span 15, Height 15 (the stock table agrees), and the
    /// level-1 pad reads Height 20 with its diagonal footprint width 21.2.
    /// </summary>
    [Fact]
    public void The_stock_runway_at_level_one_is_span_15_length_20_height_15()
    {
        var levels = Career(1);
        var runway = levels.LimitsOf(FacilityBuildings.Runway);
        Assert.Equal(15, runway.MaxWidthMetres);
        Assert.Equal(20, runway.MaxLengthMetres);
        Assert.Equal(15, runway.MaxHeightMetres);
        Assert.Equal(20, levels.LimitsOf(FacilityBuildings.LaunchPad).MaxHeightMetres);
    }

    [Fact]
    public void Putting_the_rows_back_restores_the_table()
    {
        var levels = Career(1);
        levels.ReplaceLimitRows(ModdedPartCount());
        levels.ReplaceLimitRows(null);
        Assert.Equal(30, levels.LimitsOf(FacilityBuildings.Vab).MaxParts);
    }
}
