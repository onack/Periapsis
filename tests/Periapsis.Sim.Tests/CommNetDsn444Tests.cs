// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Sim.Career;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 444: the deep space network's powers and the wiki's worked example (https://wiki.kerbalspaceprogram.com/wiki/CommNet, owner-approved secondary source, <c>[P]</c>): two 88-88 dishes
/// (100 Gm each, combinable, no stated exponent) make a vessel power of about 1.68e11, the level 3 deep space network (250 Gm) then reaches 2.05e11 m, and at 73.4 Gm the signal is about 71 %.
/// The antenna figures come from the install's part config at run time (install-backed test); the rest is arithmetic on hand-built antennas with the same figures.
/// </summary>
public class CommNetDsn444Tests
{
    private readonly ITestOutputHelper _out;

    public CommNetDsn444Tests(ITestOutputHelper output) => _out = output;

    private const double Dish88Metres = 1e11;
    private const double Level3Metres = 2.5e11;

    private static DataTransmitterModule Dish(string type = "DIRECT", double power = Dish88Metres) =>
        new(0, type, 0.35, 2, 18.0, "ElectricCharge", power, 0, true, null);

    private static VesselAntennaPart Part(string id, DataTransmitterModule module) => new(id, "part-" + id, new[] { module }, false, false);

    private static VesselAntennaSummary Summary(params VesselAntennaPart[] parts) => VesselAntennas.Summarise(parts);

    // ---- the wiki's worked example -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_level_3_network_reaches_2_05e11_metres_and_the_signal_at_73_4_gm_is_about_71_percent()
    {
        var vessel = Summary(Part("a", Dish()), Part("b", Dish())).BestCombinedMetres;
        var range = LinkMath.RangeMetres(Level3Metres, vessel);
        Assert.InRange(range, 2.04e11, 2.06e11);
        var strength = LinkMath.Strength(73.4e9, range, CommNetTuning.Default.StrengthCurve);
        _out.WriteLine($"vessel {vessel:E3} m, range {range:E3} m, signal at 73.4 Gm {strength:P1}");
        Assert.InRange(strength, 0.705, 0.710);
    }

    [Fact]
    public void The_whole_chain_through_the_solver_gives_the_same_signal()
    {
        var vessel = Summary(Part("a", Dish()), Part("b", Dish())).BestCombinedMetres;
        var solution = CommNetwork.Solve(new[]
        {
            CommNode.Station("home", "Home", true, Vec3.Zero, Level3Metres),
            CommNode.Vessel("probe", "Probe", new Vec3(73.4e9, 0, 0), vessel, 0.0),
        }, Array.Empty<CommOccluder>(), CommNetTuning.Default);
        var c = solution.Of("probe")!;
        Assert.True(c.Connected);
        Assert.InRange(c.SignalStrength, 0.705, 0.710);
        // Beyond the range there is no link.
        var far = CommNetwork.Solve(new[]
        {
            CommNode.Station("home", "Home", true, Vec3.Zero, Level3Metres),
            CommNode.Vessel("probe", "Probe", new Vec3(2.06e11, 0, 0), vessel, 0.0),
        }, Array.Empty<CommOccluder>(), CommNetTuning.Default);
        Assert.False(far.Of("probe")!.Connected);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_88_88_dishes_power_and_combination_come_from_the_part_config()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var parts = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData", "Squad", "Parts")).Item1.Parts;
        var dish = parts.Single(p => p.Name == "commDish");
        var module = ScienceStorageModules.ReadTransmitters(dish).Single();
        _out.WriteLine($"commDish: {module.AntennaType} {module.AntennaPower:E2} m, combinable {module.Combinable}, exponent {module.CombinableExponent?.ToString() ?? "not stated"}");
        Near(Dish88Metres, module.AntennaPower);
        Assert.True(module.Combinable);
        Assert.Null(module.CombinableExponent); // so the wiki's default of 0.75 applies
        var vessel = Summary(Part("a", module), Part("b", module)).BestCombinedMetres;
        Assert.InRange(vessel, 1.67e11, 1.69e11);
        Assert.InRange(LinkMath.RangeMetres(DsnPowerRules.AtLevel(FacilityLimitsTable.Default, 3)!.Value, vessel), 2.04e11, 2.06e11);
    }

    // ---- the DSN powers by level -----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_dsn_powers_by_level_are_the_wikis_and_the_dsn_modifier_scales_them()
    {
        var levels = DsnPowerRules.ByLevel(FacilityLimitsTable.Default);
        Assert.Equal(new double?[] { 2e9, 5e10, 2.5e11 }, levels);
        Near(2.5e11 * 0.5, DsnPowerRules.StationPower(levels[2], 0.5)!.Value);
        // Each level's reach with the two dishes grows with the level.
        var vessel = Summary(Part("a", Dish()), Part("b", Dish())).BestCombinedMetres;
        var ranges = levels.Select(p => LinkMath.RangeMetres(p!.Value, vessel)).ToArray();
        Assert.True(ranges[0] < ranges[1] && ranges[1] < ranges[2]);
    }

    // ---- the combination rule --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(2, 1.681792830507429)] // 2^0.75
    [InlineData(4, 2.8284271247461903)] // 4^0.75
    public void Identical_combinable_antennas_with_no_stated_exponent_scale_by_n_to_the_three_quarters(int count, double factor)
    {
        var parts = Enumerable.Range(0, count).Select(i => Part("p" + i, Dish())).ToArray();
        Near(Dish88Metres * factor, Summary(parts).BestCombinedMetres);
    }

    private static void Near(double expected, double actual) => Assert.True(System.Math.Abs(actual - expected) <= expected * 1e-9, $"expected {expected:E9}, got {actual:E9}");

    [Fact]
    public void A_stated_exponent_is_power_weighted_over_the_combinable_antennas()
    {
        // 100 (exponent 0.5) and 50 (exponent 1): P = 100, S = 150, e = (50 + 50) / 150, so 100 x 1.5^(2/3).
        var group = AntennaCombination.Combine(new[]
        {
            new AntennaDefinition(AntennaType.Direct, 100, true, 0.5, true, true, 2, 0.35, 18),
            new AntennaDefinition(AntennaType.Direct, 50, true, 1.0, true, true, 2, 0.35, 18),
        });
        Assert.Equal(100.0 * System.Math.Pow(1.5, 2.0 / 3.0), group.CombinedMetres, 9);
    }

    [Fact]
    public void A_relaying_vessel_counts_only_its_relay_antennas_and_its_own_link_counts_direct_and_relay()
    {
        // A relay dish of 1e10 and a direct dish of 1e10: the vessel's own link combines both (1e10 x 2^0.75); what it relays for others is the relay antenna alone.
        var summary = Summary(Part("r", Dish("RELAY", 1e10)), Part("d", Dish("DIRECT", 1e10)));
        Near(1e10 * System.Math.Pow(2.0, 0.75), summary.BestCombinedMetres);
        Near(1e10, summary.Relay.CombinedMetres);
        Assert.True(summary.HasRelay);
    }

    // ---- the strength curve and the path ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(0.25, 0.84375)] // x = 0.75: (3 - 1.5) x 0.5625
    [InlineData(1.0, 0.0)]
    public void The_default_signal_is_three_minus_two_x_times_x_squared(double distanceShare, double strength) =>
        Assert.Equal(strength, LinkMath.Strength(distanceShare * 1000.0, 1000.0, CommNetTuning.Default.StrengthCurve), 9);

    [Fact]
    public void A_multi_hop_path_multiplies_the_hops()
    {
        // Station at 0, relay at 100 km, probe at 150 km, every power 1e6 (range 1 Mm): the hops are 0.9 and 0.95 on the linear curve; on the default curve each is (3 - 2x) x^2.
        double Hop(double x) => (3 - 2 * x) * x * x;
        var solution = CommNetwork.Solve(new[]
        {
            CommNode.Station("S", "Home", true, Vec3.Zero, 1e6),
            CommNode.Vessel("R", "Relay", new Vec3(100_000, 0, 0), 1e6, 1e6),
            CommNode.Vessel("P", "Probe", new Vec3(150_000, 0, 0), 1e6, 0.0),
        }, Array.Empty<CommOccluder>(), CommNetTuning.Default);
        var c = solution.Of("P")!;
        Assert.Equal(Hop(0.9) * Hop(0.95), c.SignalStrength, 9);
    }

    // ---- the difficulty presets -------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Easy", false)]
    [InlineData("Normal", true)]
    [InlineData("Hard", true)]
    public void A_session_given_a_new_games_difficulty_has_the_network_on_except_for_easy(string preset, bool on)
    {
        var s = TestCraftHelper.CreateSession();
        s.Difficulty = DifficultyPresets.Create(preset);
        Assert.Equal(on, s.CommNetEnabled);
    }

    [Fact]
    public void A_session_without_a_difficulty_and_a_stored_game_without_the_block_keep_the_network_off()
    {
        Assert.False(TestCraftHelper.CreateSession().CommNetEnabled);
        Assert.False(DifficultyPresets.ForMode("Career").CommNet.Enabled);
    }
}
