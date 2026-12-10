// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 417 (career step 03): per-building levels, upgrades bought with funds, the limits each level imposes and the runway at any level. Every limit figure below is the test's own, written
/// in the fixture text under a heading that says so: the real figures are not recorded (owner observation needed), so no test claims one. Expected values are worked by hand from the fixture.
/// </summary>
public class Facilities417Tests : IDisposable
{
    // A fixture, not the original's figures.
    private const string Fixture = """
        # test fixture: invented figures to exercise the rules
        VehicleAssemblyBuilding 1 maxParts 2
        VehicleAssemblyBuilding 2 maxParts 20
        VehicleAssemblyBuilding 3 maxParts 40
        VehicleAssemblyBuilding 1 actionGroups no
        VehicleAssemblyBuilding 2 actionGroups yes
        VehicleAssemblyBuilding 3 actionGroups yes
        VehicleAssemblyBuilding 1 customActionGroups no
        VehicleAssemblyBuilding 2 customActionGroups no
        VehicleAssemblyBuilding 3 customActionGroups yes
        LaunchPad 1 maxMassTonnes 2.8
        LaunchPad 2 maxMassTonnes 12
        LaunchPad 1 maxHeightMetres 10
        LaunchPad 1 maxWidthMetres 3
        Runway 1 maxMassTonnes 8
        Runway 1 maxLengthMetres 15
        TrackingStation 1 patchedConics no
        TrackingStation 2 patchedConics yes
        MissionControl 1 flightPlanning no
        MissionControl 2 flightPlanning yes
        TrackingStation 1 dsnPower 2000000
        AstronautComplex 1 eva no
        AstronautComplex 2 eva yes
        AstronautComplex 1 evaFlags no
        AstronautComplex 2 evaFlags yes
        AstronautComplex 1 maxCrew 2
        AstronautComplex 2 maxCrew 5
        ResearchAndDevelopment 1 scienceLimit 45
        ResearchAndDevelopment 2 scienceLimit 300
        ResearchAndDevelopment 1 evaSurfaceSamples no
        MissionControl 1 maxContracts 2
        Administration 1 maxStrategies 1
        """;

    private static readonly FacilityLimitsTable Table = FacilityLimitsTable.Parse(Fixture, "[test fixture]", out _);

    private static readonly FacilityPrices Prices = FacilityPrices.Of(new Dictionary<string, double[]>
    {
        [FacilityBuildings.Vab] = new[] { 60000.0, 225000.0, 845000.0 },
        [FacilityBuildings.LaunchPad] = new[] { 9000.0, 50000.0, 282000.0 },
        [FacilityBuildings.AstronautComplex] = new[] { 20000.0, 75000.0, 282000.0 },
    });

    private readonly string _dir = Path.Combine(TestTemp.Root, "periapsis-fac417-" + Guid.NewGuid().ToString("N"));

    public Facilities417Tests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static (FacilityLevels Levels, CareerState State, FundsAccount Funds) Career(double funds, int[]? levels = null, FacilityLimitsTable? table = null, FacilityPrices? prices = null)
    {
        var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        state.Funds = funds;
        if (levels is not null)
        {
            for (var i = 0; i < FacilityBuildings.All.Count; i++)
                state.FacilityLevels![FacilityBuildings.All[i]] = levels[i];
        }
        var account = new FundsAccount(state, () => DifficultyPresets.ForMode("Career"));
        return (new FacilityLevels("Career", state, 3, prices ?? Prices, account, null, table ?? Table), state, account);
    }

    // ---- the table ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_default_table_has_a_row_for_every_stat_of_every_level_and_the_wiki_figures_are_labelled_P()
    {
        // Stats per building: 3 + 3 + 3 + 4 + 4 + 3 + 3 + 2 + 2 = 27 (the install's tags plus the custom-groups level), three levels each.
        var table = FacilityLimitsTable.Default;
        Assert.Equal(27 * 3, table.Rows.Count);
        Assert.All(table.Rows, r => Assert.True(r.Source == "[none]" || r.Source.StartsWith("[P] https://wiki.kerbalspaceprogram.com/wiki/", System.StringComparison.Ordinal), r.Source));
        // The stats the wiki does not give stay unrecorded: DSN power, the tracking station's own node stat (plan 772: the tracked object class carries the owner's level-3 figure).
        Assert.All(table.Rows.Where(r => r.Key is FacilityLimitKeys.ManeuverNodes), r => Assert.Equal("[none]", r.Source));
        Assert.Equal(30, table.For(FacilityBuildings.Vab, 1).MaxParts);
        Assert.Equal(255, table.For(FacilityBuildings.Sph, 2).MaxParts);
        Assert.Null(table.For(FacilityBuildings.Vab, 3).MaxParts);
        Assert.Equal(false, table.For(FacilityBuildings.Vab, 1).ActionGroups);
        Assert.Equal(true, table.For(FacilityBuildings.Vab, 2).ActionGroups);
        Assert.Equal(false, table.For(FacilityBuildings.Vab, 2).CustomActionGroups);
        Assert.Equal(true, table.For(FacilityBuildings.Sph, 3).CustomActionGroups);
        var pad = table.For(FacilityBuildings.LaunchPad, 1);
        Assert.Equal((18.0, 20.0, 21.2), (pad.MaxMassTonnes!.Value, pad.MaxHeightMetres!.Value, pad.MaxWidthMetres!.Value));
        Assert.Equal(39.6, table.For(FacilityBuildings.LaunchPad, 2).MaxWidthMetres);
        var runway = table.For(FacilityBuildings.Runway, 2);
        Assert.Equal((140.0, 36.0, 28.0, 28.0), (runway.MaxMassTonnes!.Value, runway.MaxLengthMetres!.Value, runway.MaxHeightMetres!.Value, runway.MaxWidthMetres!.Value));
        Assert.Equal(false, table.For(FacilityBuildings.TrackingStation, 1).PatchedConics);
        Assert.Equal(true, table.For(FacilityBuildings.TrackingStation, 2).PatchedConics);
        Assert.Equal(false, table.For(FacilityBuildings.MissionControl, 1).FlightPlanning);
        Assert.Equal(true, table.For(FacilityBuildings.MissionControl, 2).FlightPlanning);
        Assert.Equal(2, table.For(FacilityBuildings.MissionControl, 1).MaxContracts);
        Assert.Equal(7, table.For(FacilityBuildings.MissionControl, 2).MaxContracts);
        Assert.Null(table.For(FacilityBuildings.MissionControl, 3).MaxContracts);
        Assert.Equal(5, table.For(FacilityBuildings.AstronautComplex, 1).MaxCrew);
        Assert.Equal(12, table.For(FacilityBuildings.AstronautComplex, 2).MaxCrew);
        Assert.Equal(false, table.For(FacilityBuildings.AstronautComplex, 1).Eva);
        Assert.Equal(true, table.For(FacilityBuildings.AstronautComplex, 2).EvaFlags);
        Assert.Equal(100.0, table.For(FacilityBuildings.ResearchAndDevelopment, 1).ScienceLimit);
        Assert.Equal(500.0, table.For(FacilityBuildings.ResearchAndDevelopment, 2).ScienceLimit);
        Assert.Equal(false, table.For(FacilityBuildings.ResearchAndDevelopment, 1).EvaSurfaceSamples);
        Assert.Equal(true, table.For(FacilityBuildings.ResearchAndDevelopment, 2).ResourceTransfer);
        Assert.Equal(new int?[] { 1, 3, 5 }, new[] { 1, 2, 3 }.Select(l => table.For(FacilityBuildings.Administration, l).MaxStrategies).ToArray());
        Assert.Equal(new double?[] { 25.0, 60.0, 100.0 }, new[] { 1, 2, 3 }.Select(l => table.For(FacilityBuildings.Administration, l).MaxCommitmentPercent).ToArray());
        // The crawlerway follows the pad.
        Assert.Equal(FacilityBuildings.LaunchPad, FacilityBuildings.LevelSourceOf(FacilityBuildings.Crawlerway));
    }

    [Fact]
    public void An_upgrade_price_is_the_installs_float_times_the_funds_penalties_multiplier()
    {
        var multiplier = 1.0;
        var prices = FacilityPrices.Of(new Dictionary<string, double[]> { [FacilityBuildings.Vab] = new[] { 59_911.0, 225_000.0, 845_000.0 } });
        var (_, state, funds) = Career(0.0);
        var levels = new FacilityLevels("Career", state, 3, prices, funds, null, Table, () => multiplier);
        levels.SetLevel(FacilityBuildings.Vab, 1);
        Assert.Equal(225_000.0, levels.UpgradeBasePrice(FacilityBuildings.Vab));
        Assert.Equal(225_000.0, levels.UpgradeCost(FacilityBuildings.Vab));
        multiplier = 1.5;
        Assert.Equal(225_000.0, levels.UpgradeBasePrice(FacilityBuildings.Vab));
        Assert.Equal(337_500.0, levels.UpgradeCost(FacilityBuildings.Vab));
        levels.SetLevel(FacilityBuildings.Vab, 2);
        Assert.Equal(1_267_500.0, levels.UpgradeCost(FacilityBuildings.Vab));
    }

    [Fact]
    public void A_limits_text_reads_figures_by_building_level_and_key()
    {
        var table = FacilityLimitsTable.Parse("VehicleAssemblyBuilding 1 maxParts 30\nLaunchPad 2 maxMassTonnes 12.5\nTrackingStation 3 patchedConics yes\nTrackingStation 1 patchedConics no\nRunway 1 maxLengthMetres unlimited\n", "[owner record]", out var problems);
        Assert.Empty(problems);
        Assert.Equal(30, table.For(FacilityBuildings.Vab, 1).MaxParts);
        Assert.Equal(255, table.For(FacilityBuildings.Vab, 2).MaxParts); // what the text does not give is the default table's (plan 423)
        Assert.Equal(12.5, table.For(FacilityBuildings.LaunchPad, 2).MaxMassTonnes);
        Assert.True(table.For(FacilityBuildings.TrackingStation, 3).PatchedConics);
        Assert.False(table.For(FacilityBuildings.TrackingStation, 1).PatchedConics);
        Assert.Null(table.For(FacilityBuildings.Runway, 1).MaxLengthMetres);
        Assert.Equal(FacilityLimitsTable.Default.RecordedCount - 1, table.RecordedCount); // four figures replaced, one opened (unlimited)
        Assert.Equal("[owner record]", table.Rows.Single(r => r.Building == FacilityBuildings.LaunchPad && r.Level == 2 && r.Key == FacilityLimitKeys.MaxMassTonnes).Source);
        // A level out of range is clamped; an unknown building is unlimited.
        Assert.Equal(30, table.For(FacilityBuildings.Vab, 0).MaxParts);
        Assert.Equal(FacilityLimits.None, table.For("Nowhere", 1));
    }

    [Fact]
    public void Bad_lines_in_a_limits_text_are_listed_and_skipped()
    {
        FacilityLimitsTable.Parse("VAB 1 maxParts 30\nLaunchPad 2 maxMassTonnes abc\nVehicleAssemblyBuilding 1 maxParts\nVehicleAssemblyBuilding 4 maxParts 3\nLaunchPad 1 maxParts 3\n", "[x]", out var problems);
        // VAB is not a roster name, 'abc' is no number, three words, level 4, and the pad has no part limit: five lines, five problems.
        Assert.Equal(5, problems.Count);
    }

    // ---- levels per mode ----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Sandbox")]
    [InlineData("Science")]
    public void Sandbox_and_science_keep_one_level_for_every_building_and_limit_nothing(string mode)
    {
        var state = mode == "Science" ? CareerState.ForNewGame(mode, DifficultyPresets.ForMode(mode)) : null;
        var levels = new FacilityLevels(mode, state, 3, Prices, null, null, Table);
        Assert.False(levels.Leveled);
        foreach (var building in FacilityBuildings.All)
        {
            Assert.Equal(3, levels.LevelOf(building));
            Assert.Equal(FacilityLimits.None, levels.LimitsOf(building));
            Assert.Null(levels.UpgradeCost(building));
        }
        Assert.Equal("Buildings are not upgraded in this game mode.", levels.UpgradeRefusal(FacilityBuildings.Vab));
        Assert.Null(state?.FacilityLevels);
        // A game that stored a lower tier shows that tier everywhere (plan 310's option stays), still without limits.
        var low = new FacilityLevels(mode, state, 1, Prices, null, null, Table);
        Assert.Equal(1, low.LevelOf(FacilityBuildings.Runway));
        Assert.Equal(FacilityLimits.None, low.LimitsOf(FacilityBuildings.Runway));
        // The launch rule never refuses without levels.
        Assert.Null(FacilityLimitRules.LaunchRefusal(low, FacilityBuildings.Vab, FacilityBuildings.LaunchPad, new CraftLimitStats(500, 9999, (99, 99, 99))));
    }

    [Fact]
    public void A_new_career_game_starts_every_building_at_level_one_and_the_other_modes_keep_no_levels()
    {
        var career = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        Assert.NotNull(career.FacilityLevels);
        Assert.Equal(9, career.FacilityLevels!.Count);
        Assert.All(career.FacilityLevels.Values, v => Assert.Equal(1, v));
        Assert.Null(CareerState.ForNewGame("Science", DifficultyPresets.ForMode("Science")).FacilityLevels);
        Assert.Null(CareerState.ForNewGame("Sandbox", DifficultyPresets.ForMode("Sandbox")).FacilityLevels);
    }

    [Fact]
    public void A_career_game_with_no_stored_levels_reads_the_stored_tier_for_every_building_until_its_first_change()
    {
        var state = new CareerState { Funds = 1_000_000 };
        var account = new FundsAccount(state, () => DifficultyPresets.ForMode("Career"));
        var levels = new FacilityLevels("Career", state, 2, Prices, account, null, Table);
        Assert.All(FacilityBuildings.All, b => Assert.Equal(2, levels.LevelOf(b)));
        Assert.Null(state.FacilityLevels);
        // The first change writes every building's level, so the map exists from then on.
        Assert.Null(levels.TryUpgrade(FacilityBuildings.Vab));
        Assert.Equal(3, state.FacilityLevels![FacilityBuildings.Vab]);
        Assert.Equal(2, state.FacilityLevels[FacilityBuildings.Runway]);
    }

    [Fact]
    public void A_building_missing_from_a_stored_map_is_level_one_and_the_flag_pole_and_crawlerway_follow_the_pad()
    {
        var (levels, state, _) = Career(0);
        state.FacilityLevels!.Remove(FacilityBuildings.Runway);
        state.FacilityLevels[FacilityBuildings.LaunchPad] = 2;
        Assert.Equal(1, levels.LevelOf(FacilityBuildings.Runway));
        Assert.Equal(2, levels.LevelOf(FacilityBuildings.FlagPole));
        Assert.Equal(2, levels.LevelOf(FacilityBuildings.Crawlerway));
        Assert.Null(FacilityBuildings.LevelSourceOf("grounds_3sided"));
    }

    // ---- upgrades -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_upgrade_with_exactly_the_funds_goes_through_and_one_short_takes_nothing()
    {
        var (levels, state, funds) = Career(225_000.0 - 1.0);
        var changes = new List<(string, int)>();
        levels.Changed += (b, l) => changes.Add((b, l));
        var spent = new List<FundsChange>();
        funds.Changed += spent.Add;

        // One short of the price of level 2: refused, nothing taken, nothing changed.
        var refusal = levels.TryUpgrade(FacilityBuildings.Vab);
        Assert.StartsWith("Not enough funds to upgrade Vehicle Assembly Building: it costs 225,000 funds and 224,999 funds is in hand.", refusal);
        Assert.Equal(225_000.0 - 1.0, state.Funds, 9);
        Assert.Equal(1, levels.LevelOf(FacilityBuildings.Vab));
        Assert.Empty(changes);
        Assert.Empty(spent);

        // Exactly the price: spent, level 2, and the price of level 3 is next.
        state.Funds = 225_000.0;
        Assert.Null(levels.TryUpgrade(FacilityBuildings.Vab));
        Assert.Equal(0.0, state.Funds, 9);
        Assert.Equal(2, levels.LevelOf(FacilityBuildings.Vab));
        Assert.Equal(new[] { (FacilityBuildings.Vab, 2) }, changes);
        var change = Assert.Single(spent);
        Assert.Equal(FundsReason.Facility, change.Reason);
        Assert.Equal(-225_000.0, change.Amount, 9);
        Assert.Equal(845_000.0, levels.UpgradeCost(FacilityBuildings.Vab));
        // The other buildings did not move.
        Assert.Equal(1, levels.LevelOf(FacilityBuildings.LaunchPad));
    }

    [Fact]
    public void The_top_level_a_missing_price_and_no_funds_account_refuse_an_upgrade_with_a_reason()
    {
        var (levels, state, _) = Career(10_000_000.0, new[] { 3, 1, 1, 1, 1, 1, 1, 1, 1 });
        Assert.Equal("Vehicle Assembly Building is fully upgraded.", levels.UpgradeRefusal(FacilityBuildings.Vab));
        Assert.Null(levels.UpgradeCost(FacilityBuildings.Vab));
        // The spaceplane hangar has no price in this fixture's table.
        Assert.Equal("The price of this upgrade is not known.", levels.UpgradeRefusal(FacilityBuildings.Sph));
        Assert.Equal("FlagPole cannot be upgraded.", levels.UpgradeRefusal(FacilityBuildings.FlagPole));
        var noPurse = new FacilityLevels("Career", state, 3, Prices, null, null, Table);
        Assert.Equal("There are no funds to pay with.", noPurse.UpgradeRefusal(FacilityBuildings.LaunchPad));
        // Funds never go negative on a refused try.
        Assert.Equal(10_000_000.0, state.Funds, 9);
    }

    [Fact]
    public void Two_upgrades_in_a_row_reach_the_top_and_a_third_is_refused()
    {
        var (levels, state, _) = Career(1_000_000.0);
        Assert.Null(levels.TryUpgrade(FacilityBuildings.AstronautComplex)); // 75,000
        Assert.Null(levels.TryUpgrade(FacilityBuildings.AstronautComplex)); // 282,000
        Assert.Equal(3, levels.LevelOf(FacilityBuildings.AstronautComplex));
        Assert.Equal(1_000_000.0 - 75_000.0 - 282_000.0, state.Funds, 9);
        Assert.Equal("Astronaut Complex is fully upgraded.", levels.TryUpgrade(FacilityBuildings.AstronautComplex));
    }

    [Fact]
    public void Levels_and_the_funds_they_cost_survive_a_save_and_a_load_and_a_flight_revert_does_not_touch_them()
    {
        var (levels, state, funds) = Career(500_000.0);
        var save = () => CareerStore.Save(_dir, state);
        var saving = new FacilityLevels("Career", state, 3, Prices, funds, save, Table);
        Assert.Null(saving.TryUpgrade(FacilityBuildings.LaunchPad)); // 50,000
        Assert.Null(saving.TryUpgrade(FacilityBuildings.Vab)); // 225,000
        var loaded = CareerStore.Load(_dir);
        Assert.Equal(500_000.0 - 50_000.0 - 225_000.0, loaded.Funds, 9);
        Assert.Equal(2, loaded.FacilityLevels![FacilityBuildings.LaunchPad]);
        Assert.Equal(2, loaded.FacilityLevels[FacilityBuildings.Vab]);
        Assert.Equal(1, loaded.FacilityLevels[FacilityBuildings.Runway]);
        // The funds' launch mark and revert move the balance, never the levels.
        funds.MarkLaunchFree();
        funds.RestoreLaunch();
        funds.RefundLaunch();
        Assert.Equal(2, levels.LevelOf(FacilityBuildings.LaunchPad));
        // The file holds the levels under their own key.
        Assert.Contains("\"facilityLevels\"", File.ReadAllText(CareerStore.PathIn(_dir)));
    }

    [Fact]
    public void The_cheat_sets_levels_without_paying_and_a_sandbox_ignores_it()
    {
        var (levels, state, _) = Career(0);
        levels.SetLevel(FacilityBuildings.TrackingStation, 3);
        Assert.Equal(3, levels.LevelOf(FacilityBuildings.TrackingStation));
        Assert.Equal(0.0, state.Funds, 9);
        levels.SetLevel(FacilityBuildings.TrackingStation, 9); // clamped
        Assert.Equal(3, levels.LevelOf(FacilityBuildings.TrackingStation));
        levels.SetLevel("grounds_3sided", 2); // not a building
        var sandbox = new FacilityLevels("Sandbox", null, 3, Prices, null, null, Table);
        sandbox.SetLevel(FacilityBuildings.Vab, 1);
        Assert.Equal(3, sandbox.LevelOf(FacilityBuildings.Vab));
    }

    // ---- limits by level ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_limits_follow_the_level_and_the_next_level_is_listed()
    {
        var (levels, _, _) = Career(10_000_000.0);
        Assert.Equal(2, levels.LimitsOf(FacilityBuildings.Vab).MaxParts);
        Assert.Equal(20, levels.NextLimitsOf(FacilityBuildings.Vab)!.MaxParts);
        Assert.Null(levels.TryUpgrade(FacilityBuildings.Vab));
        Assert.Equal(20, levels.LimitsOf(FacilityBuildings.Vab).MaxParts);
        Assert.Null(levels.TryUpgrade(FacilityBuildings.Vab));
        Assert.Equal(40, levels.LimitsOf(FacilityBuildings.Vab).MaxParts);
        Assert.Null(levels.NextLimitsOf(FacilityBuildings.Vab));
        // A stat the table does not give at a level is not limited there.
        Assert.Equal(10.0, levels.LimitsOf(FacilityBuildings.LaunchPad).MaxHeightMetres);
        Assert.Null(levels.LimitsOf(FacilityBuildings.LaunchPad).MaxLengthMetres);
        Assert.Equal(new[] { "Max parts: 40", "Assigning actions to groups: yes", "Custom action groups: yes" }, levels.LimitsOf(FacilityBuildings.Vab).Lines(FacilityBuildings.Vab));
    }

    [Fact]
    public void A_stat_with_no_recorded_figure_is_listed_as_not_recorded_and_never_a_number()
    {
        var lines = FacilityLimits.None.Lines(FacilityBuildings.TrackingStation);
        Assert.Equal(4, lines.Count);
        Assert.All(lines, l => Assert.EndsWith("not recorded", l));
    }

    // ---- the craft against the limits ---------------------------------------------------------------------------------------------

    private const string CraftParts = """
        PART
        {
            name = demo.probeCore
            mass = 0.5
        }
        PART
        {
            name = demo.fuelTank
            mass = 2
            RESOURCE
            {
                name = LiquidFuel
                amount = 30
                maxAmount = 30
            }
            RESOURCE
            {
                name = LiquidFuel
                amount = 50
                maxAmount = 50
            }
        }
        """;

    private static readonly PartCatalogue Catalogue = PartCatalogue.FromText(CraftParts);
    private static readonly Dictionary<string, double> DensityKgPerUnit = new(StringComparer.Ordinal) { ["LiquidFuel"] = 5.0 };

    private static PartDefinition? Lookup(string name) => Catalogue.TryGet(name, out var d) ? d : null;

    [Fact]
    public void A_craft_files_stats_are_its_parts_and_its_launch_mass_with_the_tanks_as_filled()
    {
        // Two parts; 0.5 + 2 + (30 + 50) units x 5 kg = 0.4 t of fuel = 2.9 t.
        var stats = FacilityLimitRules.OfCraftText(TestCraftHelper.TestCraftText, Lookup, DensityKgPerUnit)!.Value;
        Assert.Equal(2, stats.Parts);
        Assert.Equal(2.9, stats.MassTonnes, 9);
        Assert.Null(stats.Size);
        // A half-filled tank is lighter: only the tank's instance RESOURCE changes (40 of 50 in the second node).
        var half = TestCraftHelper.TestCraftText.Replace("link = demo.probeCore_1\n}", "link = demo.probeCore_1\n    RESOURCE\n    {\n        name = LiquidFuel\n        amount = 40\n        maxAmount = 50\n    }\n}");
        Assert.Equal(2.5 + 40 * 5.0 / 1000.0, FacilityLimitRules.OfCraftText(half, Lookup, DensityKgPerUnit)!.Value.MassTonnes, 9);
        Assert.Null(FacilityLimitRules.OfCraftText("{\n not a craft at all\n}\n{\n", Lookup, DensityKgPerUnit));
    }

    [Fact]
    public void A_craft_just_inside_each_limit_launches_and_just_outside_is_refused_with_the_reason()
    {
        var (levels, _, _) = Career(0);
        var pad = FacilityBuildings.LaunchPad;
        var vab = FacilityBuildings.Vab;
        // The fixture at level 1: 2 parts, 2.8 t, 10 m high, 3 m wide.
        Assert.Null(FacilityLimitRules.LaunchRefusal(levels, vab, pad, new CraftLimitStats(2, 2.8, (3.0, 10.0, 99.0))));
        var parts = FacilityLimitRules.LaunchRefusal(levels, vab, pad, new CraftLimitStats(3, 1.0, null));
        Assert.Equal("Cannot launch: 3 parts: the Vehicle Assembly Building (level 1) supports 2. Upgrade the building to launch this craft.", parts);
        var mass = FacilityLimitRules.LaunchRefusal(levels, vab, pad, new CraftLimitStats(1, 2.81, null));
        Assert.Equal("Cannot launch: mass 2.81 t: the Launch Pad (level 1) lifts 2.8 t. Upgrade the building to launch this craft.", mass);
        var tall = FacilityLimitRules.LaunchRefusal(levels, vab, pad, new CraftLimitStats(1, 1.0, (3.0, 10.1, 5.0)));
        Assert.Equal("Cannot launch: height 10.1 m: the Launch Pad (level 1) takes 10 m. Upgrade the building to launch this craft.", tall);
        var wide = FacilityLimitRules.LaunchRefusal(levels, vab, pad, new CraftLimitStats(1, 1.0, (3.5, 8.0, 5.0)));
        Assert.Contains("width 3.5 m", wide);
        // Without a measured size nothing about size is asked; with one, a pad does not limit the length.
        Assert.Null(FacilityLimitRules.LaunchRefusal(levels, vab, pad, new CraftLimitStats(1, 1.0, (1.0, 1.0, 500.0))));
        // Every limit that is exceeded is listed, in the order parts, mass, size.
        var all = FacilityLimitRules.LaunchRefusal(levels, vab, pad, new CraftLimitStats(9, 50.0, (9.0, 90.0, 1.0)))!;
        Assert.True(all.IndexOf("9 parts", StringComparison.Ordinal) < all.IndexOf("mass 50", StringComparison.Ordinal));
        Assert.True(all.IndexOf("mass 50", StringComparison.Ordinal) < all.IndexOf("height 90", StringComparison.Ordinal));
        Assert.Equal(4, FacilityLimitRules.Violations(levels, vab, pad, new CraftLimitStats(9, 50.0, (9.0, 90.0, 1.0))).Count);
    }

    [Fact]
    public void The_runway_limits_mass_and_length_and_the_pad_does_not()
    {
        var (levels, _, _) = Career(0);
        var big = new CraftLimitStats(1, 7.9, (4.0, 3.0, 15.0));
        Assert.Null(FacilityLimitRules.LaunchRefusal(levels, FacilityBuildings.Sph, FacilityBuildings.Runway, big));
        var over = FacilityLimitRules.LaunchRefusal(levels, FacilityBuildings.Sph, FacilityBuildings.Runway, new CraftLimitStats(1, 8.1, (4.0, 3.0, 15.5)))!;
        Assert.Contains("mass 8.1 t: the Runway (level 1) lifts 8 t.", over);
        Assert.Contains("length 15.5 m: the Runway (level 1) takes 15 m.", over);
        Assert.Equal(FacilityBuildings.Runway, FacilityLimitRules.SiteBuildingOf(SpawnSite.Runway));
        Assert.Equal(FacilityBuildings.Runway, FacilityLimitRules.SiteBuildingOf(SpawnSite.IslandRunway));
        Assert.Equal(FacilityBuildings.LaunchPad, FacilityLimitRules.SiteBuildingOf(SpawnSite.CovePad));
        Assert.Equal(FacilityBuildings.Sph, FacilityLimitRules.EditorBuildingOf(CraftFacility.Sph));
    }

    [Fact]
    public void An_upgrade_lets_a_refused_craft_launch()
    {
        var (levels, _, _) = Career(10_000_000.0);
        var stats = new CraftLimitStats(15, 9.0, null);
        Assert.NotNull(FacilityLimitRules.LaunchRefusal(levels, FacilityBuildings.Vab, FacilityBuildings.LaunchPad, stats));
        Assert.Null(levels.TryUpgrade(FacilityBuildings.Vab));
        Assert.Contains("mass 9 t", FacilityLimitRules.LaunchRefusal(levels, FacilityBuildings.Vab, FacilityBuildings.LaunchPad, stats));
        Assert.Null(levels.TryUpgrade(FacilityBuildings.LaunchPad));
        Assert.Null(FacilityLimitRules.LaunchRefusal(levels, FacilityBuildings.Vab, FacilityBuildings.LaunchPad, stats));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)] // reaching the limit exactly: launches
    [InlineData(3, true)] // over it: built freely, refused at launch like the mass
    public void The_part_count_is_refused_at_launch_and_never_at_placement(int parts, bool refused)
    {
        var (levels, _, _) = Career(0);
        Assert.Equal(2, FacilityLimitRules.PartLimit(levels, FacilityBuildings.Vab));
        var refusal = FacilityLimitRules.LaunchRefusal(levels, FacilityBuildings.Vab, FacilityBuildings.LaunchPad, new CraftLimitStats(parts, 0.1, null));
        Assert.Equal(refused, refusal is not null);
        if (refused)
            Assert.Contains(parts + " parts: the Vehicle Assembly Building (level 1) supports 2.", refusal);
    }

    [Fact]
    public void A_draft_counts_its_placed_parts_and_their_mass_and_not_a_loose_part_floating_in_the_building()
    {
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("demo.probeCore", 0.5);
        var stats = FacilityLimitRules.OfDraft(draft, Lookup, DensityKgPerUnit);
        Assert.Equal(1, stats.Parts);
        Assert.Equal(0.5, stats.MassTonnes, 9);
        // A loose part floating in the building is not counted nor weighed.
        draft.PlaceFree("demo.probeCore", new Periapsis.Sim.Math.Pose(new Periapsis.Sim.Math.Vec3(5, 0, 0), Periapsis.Sim.Math.Quat.Identity), 0.5);
        Assert.Equal(2, draft.Entries.Count);
        stats = FacilityLimitRules.OfDraft(draft, Lookup, DensityKgPerUnit);
        Assert.Equal(1, stats.Parts);
        Assert.Equal(0.5, stats.MassTonnes, 9);
    }

    // ---- the panel's words --------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession Session(string mode, FacilityLevels? levels)
    {
        var session = TestCraftHelper.CreateSession();
        session.GameMode = mode;
        session.Facilities = levels;
        return session;
    }

    [Fact]
    public void The_info_panel_shows_the_level_what_it_allows_what_the_next_would_and_the_price()
    {
        var (levels, _, _) = Career(300_000.0);
        var session = Session("Career", levels);
        var info = FacilityInfoModel.Build(session, FacilityBuildings.Vab)!;
        Assert.Equal("Vehicle Assembly Building", info.Title);
        Assert.Equal("Level 1 of 3", info.LevelLine);
        Assert.Equal(new[] { "Max parts: 2", "Assigning actions to groups: no", "Custom action groups: no" }, info.NowLines);
        Assert.Equal(new[] { "Max parts: 20", "Assigning actions to groups: yes", "Custom action groups: no" }, info.NextLines);
        Assert.Equal("Upgrade cost: 225,000 funds", info.CostLine);
        Assert.True(info.CanUpgrade);
        Assert.True(info.ShowsUpgrade);
        // Not enough funds: the button is off and the reason is the one the rule gives.
        var poor = Session("Career", Career(1000.0).Levels);
        var broke = FacilityInfoModel.Build(poor, FacilityBuildings.Vab)!;
        Assert.False(broke.CanUpgrade);
        Assert.Equal("Not enough funds to upgrade Vehicle Assembly Building: it costs 225,000 funds and 1,000 funds is in hand.", broke.UpgradeRefusal);
        // At the top there is no next level and no cost.
        Assert.Null(levels.TryUpgrade(FacilityBuildings.Vab));
        var (rich, _, _) = Career(5_000_000.0, new[] { 3, 1, 1, 1, 1, 1, 1, 1, 1 });
        var top = FacilityInfoModel.Build(Session("Career", rich), FacilityBuildings.Vab)!;
        Assert.Equal("Fully upgraded", top.CostLine);
        Assert.Empty(top.NextLines);
        Assert.False(top.CanUpgrade);
        Assert.Null(FacilityInfoModel.Build(session, FacilityBuildings.FlagPole));
    }

    [Fact]
    public void The_hover_says_the_level_in_career_only_and_every_building_is_an_info_target_there()
    {
        var (levels, _, _) = Career(0);
        var career = Session("Career", levels);
        Assert.Equal("Level 1 of 3", FacilityInfoModel.HoverLevelLine(career, FacilityBuildings.Runway));
        Assert.Null(FacilityInfoModel.HoverLevelLine(career, FacilityBuildings.FlagPole));
        Assert.True(FacilityInfoModel.IsInfoTarget(career, FacilityBuildings.Administration));
        var sandbox = Session("Sandbox", new FacilityLevels("Sandbox", null, 3, Prices));
        Assert.Null(FacilityInfoModel.HoverLevelLine(sandbox, FacilityBuildings.Runway));
        Assert.False(FacilityInfoModel.IsInfoTarget(sandbox, FacilityBuildings.Administration));
        var plain = FacilityInfoModel.Build(sandbox, FacilityBuildings.Runway)!;
        Assert.False(plain.ShowsUpgrade);
        Assert.Equal("Level 3 of 3", plain.LevelLine);
    }

    // ---- what the levels gate in the session --------------------------------------------------------------------------------------

    [Fact]
    public void The_astronaut_complex_gates_going_outside_away_from_the_home_body_surface()
    {
        var (levels, _, _) = Career(10_000_000.0);
        var session = EvaSessionTests.CreatePodOnTheGround();
        session.GameMode = "Career";
        session.Facilities = levels;
        var name = session.PrimaryCrew.Values.Single().Single();

        // Plan 477: landed on the home body, level 1 still allows EVA and a flag.
        Assert.True(session.OnHomeBodySurface());
        Assert.Null(session.GoEva(name));
        for (var i = 0; i < 60; i++)
            session.Step(0.02);
        Assert.True(session.EvaOnGround);
        Assert.Null(session.PlantFlag("Test"));
    }

    [Fact]
    public void Level_one_refuses_EVA_in_space()
    {
        var (levels, _, _) = Career(10_000_000.0);
        var session = EvaSessionTests.CreatePodOnTheGround();
        session.GameMode = "Career";
        session.Facilities = levels;
        var name = session.PrimaryCrew.Values.Single().Single();
        var position = new Vec3(900_000, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(2, position, new Vec3(0, 2000, 0), session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        Assert.False(session.OnHomeBodySurface());
        Assert.Equal("Needs Astronaut Complex level 2", session.GoEva(name)); // plan 520: names the building and the level
        Assert.Equal("Needs Astronaut Complex level 2", session.EvaRefusal(name));
        Assert.Equal(VesselKind.Craft, session.PrimaryKind);
        Assert.Null(levels.TryUpgrade(FacilityBuildings.AstronautComplex)); // 75,000: level 2 allows EVA and flags in the fixture
        Assert.Null(session.GoEva(name));
    }

    [Fact]
    public void Part_window_EVA_action_is_disabled_with_the_facility_reason() // plan 535
    {
        var (levels, _, _) = Career(10_000_000.0);
        var session = EvaSessionTests.CreatePodOnTheGround();
        session.GameMode = "Career";
        session.Facilities = levels;
        var vi = DemoFreePlaySession.PrimaryVesselIndex;
        var crew = session.World.Vessels[vi].Crew!;
        var pod = crew.Keys.Single();
        var name = crew.Values.Single().Single();
        var id = DemoFreePlaySession.ActionGoEvaPrefix + name;

        var onGround = session.GetAvailableActions(vi, pod).Single(a => a.ActionId == id);
        Assert.True(onGround.Enabled);

        session.SetPrimaryPhysics(new PhysicsState(2, new Vec3(900_000, 0, 0), new Vec3(0, 2000, 0), session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        var inSpace = session.GetAvailableActions(vi, pod).Single(a => a.ActionId == id);
        Assert.False(inSpace.Enabled);
        Assert.Equal("Needs Astronaut Complex level 2", inSpace.DisabledReason);
        var row = new PartWindowActionRow(inSpace.ActionId, inSpace.Label, inSpace.Enabled, inSpace.DisabledReason);
        // Plan 539: the row keeps the short label; the reason is the tooltip's source (DisabledReason).
        Assert.Equal("Go EVA: " + name, inSpace.Label);
        Assert.Equal("Go EVA: " + name, row.Text);
        Assert.False(row.Enabled);
        Assert.Equal("Needs Astronaut Complex level 2", row.DisabledReason);
        Assert.Equal("Needs Astronaut Complex level 2", session.ExecuteAction(vi, pod, id));
    }

    [Fact]
    public void Flags_are_a_level_of_their_own()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        session.GameMode = "Career";
        // Level 1 of the fixture: no EVA at all, so open the complex one level with a table that allows EVA but not flags.
        var table = FacilityLimitsTable.Parse("AstronautComplex 1 eva yes\nAstronautComplex 1 evaFlags no\n", "[test fixture]", out _);
        var (levels, _, _) = Career(0, null, table);
        session.Facilities = levels;
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.Null(session.GoEva(name));
        for (var i = 0; i < 60; i++)
            session.Step(0.02);
        // Plan 477: the home body's ground is exempt from the flag level; the level's own refusal still names the building away from home.
        Assert.Null(session.FlagFacilityRefusal());
        Assert.Null(session.PlantFlag("Test"));
    }

    [Fact]
    public void The_tracking_station_gates_patched_conics_and_mission_control_gates_manoeuvre_nodes()
    {
        var (levels, _, _) = Career(10_000_000.0, null, null, FacilityPrices.Of(new Dictionary<string, double[]>
        {
            [FacilityBuildings.TrackingStation] = new[] { 1.0, 100.0, 200.0 },
            [FacilityBuildings.MissionControl] = new[] { 1.0, 100.0, 200.0 },
        }));
        var session = TestCraftHelper.CreateSession();
        session.GameMode = "Career";
        session.Facilities = levels;

        Assert.False(session.PatchedConicsAllowed);
        // Plan 1482: no standing line; the notice a click on a locked control posts names the buildings, their levels and the level that opens patched conics.
        var notice = session.MapLockNotice();
        Assert.NotNull(notice);
        Assert.Equal("Manoeuvre nodes need Tracking Station and Mission Control at level 2 (now 1 and 1).", notice!.Split('\n')[0]); // the toast shows this first line
        Assert.True(CareerToasts.Make(Periapsis.Sim.Messages.MessageSeverity.Warning, DemoFreePlaySession.MapLockTitle, notice).Text.EndsWith("(now 1 and 1).", System.StringComparison.Ordinal), "the toast keeps the whole first line");
        Assert.Contains("Until the Tracking Station reaches level 2, the map shows only the current orbit.", notice);
        Assert.Contains("Tracking Station", session.ManeuverFacilityRefusal());
        Assert.Contains("Mission Control", session.ManeuverFacilityRefusal());
        Assert.False(session.TryAddManoeuvreNodeAtUt(session.UniversalTime + 100.0, out var why));
        Assert.Equal(session.ManeuverFacilityRefusal(), why);
        Assert.False(session.TryAddManoeuvreNode(10.0, 0.0, 0.0, out var why2));
        Assert.Equal(session.ManeuverFacilityRefusal(), why2);
        Assert.Equal(2_000_000.0, session.DsnPower);

        Assert.Null(levels.TryUpgrade(FacilityBuildings.TrackingStation));
        Assert.False(session.ManeuverFacilityRefusal() is null, "mission control is still short");
        var shortOnly = session.MapLockNotice();
        Assert.NotNull(shortOnly);
        Assert.DoesNotContain("only the current orbit", shortOnly); // the tracking station is at level 2: patched conics are drawn, only the nodes stay locked
        Assert.Null(levels.TryUpgrade(FacilityBuildings.MissionControl));
        Assert.True(session.PatchedConicsAllowed);
        Assert.Null(session.MapLockNotice());
        Assert.Equal("Locked on the map", DemoFreePlaySession.MapLockTitle);
        Assert.False(string.IsNullOrEmpty(session.HomeBodyName));
        Assert.Null(session.ManeuverFacilityRefusal());
        Assert.True(session.TryAddManoeuvreNodeAtUt(session.UniversalTime + 100.0, out var none), none);
    }

    [Fact]
    public void A_sandbox_session_is_never_gated()
    {
        var session = TestCraftHelper.CreateSession();
        session.GameMode = "Sandbox";
        session.Facilities = new FacilityLevels("Sandbox", null, 1, Prices, null, null, Table);
        Assert.True(session.PatchedConicsAllowed);
        Assert.Null(session.ManeuverFacilityRefusal());
        Assert.Null(session.EvaFacilityRefusal());
        Assert.Null(session.FlagFacilityRefusal());
        Assert.Null(session.SurfaceSampleFacilityRefusal());
        Assert.True(session.ActionGroupsAllowed(CraftFacility.Vab));
        Assert.False(session.FacilityLimitsActive);
        Assert.Null(session.EffectiveCrewCapacity);
        Assert.Null(session.LaunchFacilityRefusal(new CraftLimitStats(900, 9999.0, (99, 99, 99)), CraftFacility.Vab, SpawnSite.Pad));
        // A session that was given no levels at all is the same.
        var bare = TestCraftHelper.CreateSession();
        Assert.True(bare.PatchedConicsAllowed);
        Assert.Null(bare.ActiveContractLimit);
    }

    [Fact]
    public void The_hooks_report_what_the_level_allows_for_later_steps()
    {
        var (levels, _, _) = Career(10_000_000.0);
        var session = TestCraftHelper.CreateSession();
        session.GameMode = "Career";
        session.Facilities = levels;
        Assert.Equal(2, session.ActiveContractLimit);
        Assert.Equal(1, session.ActiveStrategyLimit);
        Assert.Equal(45.0, session.ScienceLimit);
        Assert.Equal("Surface samples cannot be collected on foot yet: upgrade the Research and Development (it is at level 1).", session.SurfaceSampleFacilityRefusal());
        Assert.False(session.ActionGroupsAllowed(CraftFacility.Vab));
        Assert.False(session.ActionGroupsAllowed(CraftFacility.Sph)); // the hangar's level 1 is the default table's: no assigning
        Assert.True(session.TechOverResearchLimit(46.0));
        Assert.False(session.TechOverResearchLimit(45.0));
        session.UpgradeAllFacilities();
        Assert.All(FacilityBuildings.All, b => Assert.Equal(3, levels.LevelOf(b)));
        Assert.Null(session.ScienceLimit);
        Assert.Null(session.ActiveContractLimit);
    }

    [Fact]
    public void Action_groups_lock_by_building_level_with_an_upgrade_message()
    {
        var (levels, _, _) = Career(10_000_000.0);
        var session = TestCraftHelper.CreateSession();
        session.GameMode = "Career";
        session.Facilities = levels;
        var basic = session.ActionGroupRefusal(CraftFacility.Vab, ActionGroupFlags.Gear);
        Assert.NotNull(basic);
        Assert.Contains("upgrade the", basic);
        Assert.NotNull(session.ActionGroupRefusal(CraftFacility.Vab, ActionGroupFlags.Custom01));
        levels.SetLevel(FacilityBuildings.Vab, 2);
        Assert.Null(session.ActionGroupRefusal(CraftFacility.Vab, ActionGroupFlags.Gear));
        Assert.Contains("upgrade the", session.ActionGroupRefusal(CraftFacility.Vab, ActionGroupFlags.Custom01));
        levels.SetLevel(FacilityBuildings.Vab, 3);
        Assert.Null(session.ActionGroupRefusal(CraftFacility.Vab, ActionGroupFlags.Custom10));
        Assert.Null(FacilityLimitRules.ActionGroupRefusal(null, CraftFacility.Vab, ActionGroupFlags.Custom01));
    }

    [Fact]
    public void A_hire_is_refused_at_the_complex_capacity_and_an_explicit_capacity_still_counts()
    {
        var (levels, _, _) = Career(10_000_000.0);
        var session = EvaSessionTests.CreatePodOnTheGround();
        session.GameMode = "Career";
        session.Difficulty = DifficultyPresets.ForMode("Career");
        session.Facilities = levels;
        var crew = session.Roster.Members.Count(m => m.IsPlayerCrew);
        Assert.Equal(2, session.EffectiveCrewCapacity);
        // The default roster holds at least the capacity of level 1 (2), so the next hire is refused.
        Assert.True(crew >= 2);
        Assert.Equal("Astronaut Complex capacity reached", session.HireRefusal(0));
        Assert.Null(levels.TryUpgrade(FacilityBuildings.AstronautComplex)); // level 2 holds 5
        Assert.Equal(5, session.EffectiveCrewCapacity);
        session.CrewCapacity = 3;
        Assert.Equal(3, session.EffectiveCrewCapacity);
        session.CrewCapacity = 9;
        Assert.Equal(5, session.EffectiveCrewCapacity);
    }

    [Fact]
    public void The_research_building_caps_the_cost_of_a_technology_that_can_be_bought()
    {
        Assert.Equal(
            "This node costs more than the Research and Development building can research at its level: upgrade it.",
            TechRules.Words(ResearchResult.OverResearchLimit, null));
    }

    [Fact]
    public void A_launch_from_a_craft_file_is_refused_over_the_pad_limit_with_the_reason_and_the_check_lists_the_mass_and_sandbox_is_not_gated()
    {
        var path = Path.Combine(_dir, "ship.craft");
        File.WriteAllText(path, TestCraftHelper.TestCraftText);
        var (levels, _, _) = Career(0);
        var session = TestCraftHelper.CreateSession();
        session.GameMode = "Career";
        session.TechParts = Catalogue;
        session.ResourceDensitiesKgPerUnit = DensityKgPerUnit;
        session.Facilities = levels;
        // The craft is 2 parts and 2.9 t: the vessel assembly building (2 parts) takes it, the pad (2.8 t) does not.
        Assert.Equal(
            "Cannot launch: mass 2.9 t: the Launch Pad (level 1) lifts 2.8 t. Upgrade the building to launch this craft.",
            session.LaunchFacilityRefusalForCraftFile(path, CraftFacility.Vab, SpawnSite.Pad));
        // The runway's limit is 8 t: the same craft from the hangar passes (2 parts, and the hangar has no limit in the fixture).
        Assert.Null(session.LaunchFacilityRefusalForCraftFile(path, CraftFacility.Sph, SpawnSite.Runway));
        // A file that is not there is not this rule's to report.
        Assert.Null(session.LaunchFacilityRefusalForCraftFile(Path.Combine(_dir, "missing.craft"), CraftFacility.Vab, SpawnSite.Pad));
        // The launch check lists the failed mass with both numbers; a revert launches what was launched before, so the limits are not asked again.
        var failures = session.CheckLaunchForCraftFile(path, Catalogue, CraftFacility.Vab, SpawnSite.Pad);
        var mass = Assert.Single(failures, f => f.Kind == LaunchCheckKind.Mass);
        Assert.Equal(("2.9 t", "2.8 t"), (mass.CraftValue, mass.Limit));
        Assert.DoesNotContain(session.CheckLaunchForCraftFile(path, Catalogue, CraftFacility.Vab, SpawnSite.Pad, revert: true), f => f.Kind == LaunchCheckKind.Mass);
        Assert.DoesNotContain(session.CheckLaunchForCraftFile(path, Catalogue, CraftFacility.Sph, SpawnSite.Runway), f => f.Kind == LaunchCheckKind.Mass);
        Assert.Empty(session.CheckLaunchForCraftFile(Path.Combine(_dir, "missing.craft"), Catalogue, CraftFacility.Vab, SpawnSite.Pad));
        session.GameMode = "Sandbox";
        session.Facilities = new FacilityLevels("Sandbox", null, 1, Prices, null, null, Table);
        Assert.Null(session.LaunchFacilityRefusalForCraftFile(path, CraftFacility.Vab, SpawnSite.Pad));
        Assert.Empty(session.CheckLaunchForCraftFile(path, Catalogue, CraftFacility.Vab, SpawnSite.Pad));
    }

    // ---- the runway at any level --------------------------------------------------------------------------------------------------

    // The markers the install gives at each level (docs/17 section 7.1; read by FacilityLevels417Tests in the data tests): pad marker, End09, End27.
    private static readonly RunwaySiteMarkers Level3 = new((447.35504, 29.7, 0.0), (-1303.0336, 24.93959, 496.88083), (1124.7312, 24.861908, 496.69894));
    private static readonly RunwaySiteMarkers Level1 = new((447.3063, 24.835, 0.0), (-1153.096, 24.990492, 494.7388), (980.8052, 25.272636, 494.6993));
    private static readonly RunwaySiteMarkers Level2 = new((448.0314, 27.1034, 0.0), (-1184.5734, 24.968637, 498.2358), (1006.3987, 24.968582, 495.3088));

    private static Periapsis.Sim.Bodies.BodyRecord Home() =>
        new() { Id = 2, Name = "Kerbin", Mu = 3.5316e12, EquatorialRadius = 600000 };

    private static double HeadingDegrees(Vec3 pad, Vec3 direction)
    {
        var frame = Periapsis.Data.Scene.SpaceCentreSiteFrame.Create(new GVec(pad.X, pad.Y, pad.Z), (0, 0, 0));
        return frame.HeadingDegrees(new GVec(direction.X, direction.Y, direction.Z));
    }

    [Fact]
    public void At_the_top_level_the_strip_from_the_markers_is_the_strip_the_sim_measured()
    {
        var body = Home();
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(body);
        var strip = RunwayStripRules.Resolve(pad, Level3);
        var measured = DemoFreePlaySession.ResolveRunwayBodyFixedPosition(body);
        // The measured threshold sits RunwaySpawnClearance above the strip; the markers' strip is the surface itself (within the 2e-6 degrees of the measurement: about 3 m).
        var (spawn, nose) = RunwayStripRules.SpawnOf(strip, DemoFreePlaySession.RunwaySpawnClearanceMetres);
        Assert.True((spawn - measured).Magnitude < 3.0, $"threshold {(spawn - measured).Magnitude:F2} m from the measured one");
        var measuredNose = DemoFreePlaySession.ResolveRunwayNoseBodyFixed(measured);
        Assert.True(System.Math.Abs(HeadingDegrees(pad, nose) - HeadingDegrees(pad, measuredNose)) < 0.5);
        Assert.InRange(HeadingDegrees(pad, nose), 89.5, 90.5);
    }

    [Theory]
    [InlineData(1, -1153.096, 980.8052)]
    [InlineData(3, -1303.0336, 1124.7312)]
    public void The_strip_of_each_level_starts_and_ends_where_that_levels_markers_are(int level, double end09X, double end27X)
    {
        var body = Home();
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(body);
        var markers = level == 1 ? Level1 : level == 2 ? Level2 : Level3;
        var strip = RunwayStripRules.Resolve(pad, markers);
        var frame = Periapsis.Data.Scene.SpaceCentreSiteFrame.Create(new GVec(pad.X, pad.Y, pad.Z), markers.PadMarker);
        var a = frame.BodyFixedToLocal(new GVec(strip.Threshold.X, strip.Threshold.Y, strip.Threshold.Z));
        var b = frame.BodyFixedToLocal(new GVec(strip.FarEnd.X, strip.FarEnd.Y, strip.FarEnd.Z));
        Assert.Equal(end09X, a.X, 3);
        Assert.Equal(end27X, b.X, 3);
        // The strip's length is the markers' own (2,134 m at level 1, 2,191 m at level 2, 2,428 m at level 3, to the nearest metre).
        var expected = level == 1 ? 2133.9 : level == 2 ? 2190.97 : 2427.77;
        Assert.InRange((strip.FarEnd - strip.Threshold).Magnitude, expected - 3.0, expected + 3.0);
    }

    [Fact]
    public void A_lower_level_runway_is_a_different_strip_from_the_level_three_one_and_a_launch_starts_on_it()
    {
        var path = Path.Combine(_dir, "test-craft.craft");
        File.WriteAllText(path, TestCraftHelper.TestCraftText);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = Periapsis.Sim.Craft.CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        DemoFreePlaySession Live() => DemoFreePlaySession.Create(
            bodyId: 2, bodiesConfigText: TestCraftHelper.TestBodiesText, spawnOnPad: true, externalCraftPath: path, externalPartCatalogue: catalogue, externalResourceDensities: densities);

        var top = Live();
        Assert.True(top.TrySpawnCraftAtSite(path, catalogue, densities, SpawnSite.Runway).Spawned);
        var topPosition = top.PrimaryPhysics!.Value.Position;

        var low = Live();
        low.RunwayMarkers = Level1;
        Assert.True(low.TrySpawnCraftAtSite(path, catalogue, densities, SpawnSite.Runway).Spawned);
        var lowPosition = low.PrimaryPhysics!.Value.Position;

        // The same strip handed to the bootstrap's path (Create with the resolved point) puts the craft in the same place: both resolve through the one rule.
        var (spawn, nose) = RunwayStripRules.SpawnOf(RunwayStripRules.Resolve(low.PadBodyFixedPosition, Level1), DemoFreePlaySession.RunwaySpawnClearanceMetres);
        var viaCreate = DemoFreePlaySession.Create(
            bodyId: 2, bodiesConfigText: TestCraftHelper.TestBodiesText, spawnOnPad: true, externalCraftPath: path, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            surfaceSpawnBodyFixed: spawn, surfaceSpawnNoseBodyFixed: nose);
        var expected = viaCreate.PrimaryPhysics!.Value.Position;
        Assert.True((lowPosition - expected).Magnitude < 1e-6, $"the launch started {(lowPosition - expected).Magnitude} m from the level-1 strip's threshold");
        // The level-1 strip's west end is 150 m east of the level-3 one (x -1153 against -1303).
        var frame = Periapsis.Data.Scene.SpaceCentreSiteFrame.Create(new GVec(low.PadBodyFixedPosition.X, low.PadBodyFixedPosition.Y, low.PadBodyFixedPosition.Z), Level1.PadMarker);
        var onLow = frame.BodyFixedToLocal(new GVec(lowPosition.X, lowPosition.Y, lowPosition.Z));
        Assert.InRange(onLow.X, -1153.1 - 0.5, -1153.1 + 0.5);
        var onTop = frame.BodyFixedToLocal(new GVec(topPosition.X, topPosition.Y, topPosition.Z));
        Assert.True(onLow.X - onTop.X > 100.0, $"level 1 is {onLow.X - onTop.X:F1} m east of where the level-3 strip starts");
    }

    // ---- the map ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Without_patched_conics_the_map_draws_the_current_orbit_only()
    {
        // The planned transfer of plan 384's fixture: with patched conics the patch about the moon and its markers are there, without them they are not.
        var session = TestCraftHelper.CreateSession(bodyId: 20, altitudeAboveSurface: 100_000, bodiesConfigText: EncounterBodies, spawnOnPad: false);
        Assert.True(session.TryPlanHohmannTo(30, out var reason, out _, out _), reason);
        var home = session.World.Bodies.First(b => b.Id == 20);
        OrbitLineQuery Query(bool conics)
        {
            var q = OrbitLineQuery.Default;
            q.Origin = session.World.BodyPositions[20];
            q.FocusBodyId = 20;
            q.FocusBodyRadiusMetres = home.EquatorialRadius ?? 0.0;
            q.MapView = true;
            q.OrbitMetres = 4.0e7;
            q.VesselIndex = DemoFreePlaySession.PrimaryVesselIndex;
            q.Plan = session.ManoeuvrePlan;
            q.NoPatchedConics = !conics;
            return q;
        }

        var with = new OrbitLines().Sample(session.World, Query(true));
        Assert.Contains(with.Lines, l => l.Kind == OrbitLineKind.GhostPatch);
        Assert.Contains(with.PatchMarkers, m => m.Kind == OrbitMarkerKind.Encounter);

        var without = new OrbitLines().Sample(session.World, Query(false));
        Assert.DoesNotContain(without.Lines, l => l.Kind is OrbitLineKind.GhostPatch or OrbitLineKind.GhostPatchLater or OrbitLineKind.GhostTransfer);
        Assert.DoesNotContain(without.PatchMarkers, m => m.Kind == OrbitMarkerKind.Encounter);
        // The current orbit and the planned node are still drawn.
        Assert.Contains(without.Lines, l => l.Kind == OrbitLineKind.Vessel);
        Assert.Contains(without.Lines, l => l.Kind == OrbitLineKind.GhostCurrent);
    }

    private const string EncounterBodies = """
        BODY
        {
            id = 10
            name = Star
            mu = 1.17e18
            radius = 2.6e8
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 20
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 8.4e7
            parent = 10
            sma = 1.35e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        BODY
        {
            id = 30
            name = Moon
            mu = 6.5138e10
            radius = 200000
            soi = 2.43e6
            parent = 20
            sma = 1.2e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 1.7
            epoch = 0
        }
        """;
}
