// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using SysMath = System.Math;
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 277: plume, smoke and RCS puff rules, checked against hand-computed values (plans 241, 242, 251, 253, 255).</summary>
public class ExhaustRulesTests
{
    private static void Near(double expected, double actual, double eps = 1e-9) =>
        Assert.True(SysMath.Abs(expected - actual) < eps, $"expected {expected} got {actual}");

    private static PartDefinition Engine(params string[] propellants)
    {
        var module = new System.Collections.Generic.List<ConfigElement>
        {
            new ConfigPair("name", "ModuleEngines"),
            new ConfigPair("thrustVectorTransformName", "thrustTransform"),
            new ConfigPair("maxThrust", "200"),
        };
        foreach (var p in propellants)
            module.Add(new ConfigNode("PROPELLANT", new ConfigElement[] { new ConfigPair("name", p) }));
        return new PartDefinition("eng", 1.0, "eng", "Parts", null,
            new ConfigNode("PART", new ConfigElement[] { new ConfigPair("name", "eng"), new ConfigNode("MODULE", module) }));
    }

    [Fact]
    public void Nozzle_radius_is_a_third_of_a_metre_at_200_kN_and_grows_with_the_square_root()
    {
        Near(0.3, ExhaustRules.NozzleRadiusMetres(200_000));
        Near(0.6, ExhaustRules.NozzleRadiusMetres(800_000));
        Near(0.05, ExhaustRules.NozzleRadiusMetres(10));     // clamped at the bottom
        Near(1.5, ExhaustRules.NozzleRadiusMetres(1e9));     // and the top
    }

    [Theory]
    [InlineData(0.31, PlumeRegime.Dense)]
    [InlineData(0.30, PlumeRegime.Bloom)]
    [InlineData(0.0, PlumeRegime.Bloom)]
    [InlineData(1.0, PlumeRegime.Dense)]
    public void Regime_switches_at_the_straight_column_pressure(double atm, PlumeRegime expected) =>
        Assert.Equal(expected, ExhaustRules.RegimeAt(atm));

    [Fact]
    public void Length_at_throttle_0_half_and_1_in_sea_level_air_is_24_radii_times_0_4_plus_0_6_throttle()
    {
        // Radius 0.3 m: 24 * 0.3 = 7.2 m at full throttle.
        Near(2.88, ExhaustRules.Evaluate(PlumeStyle.LiquidFuelOxidizer, 0.3, 0.0, true, 1.0).LengthMetres, 1e-9);
        Near(5.04, ExhaustRules.Evaluate(PlumeStyle.LiquidFuelOxidizer, 0.3, 0.5, true, 1.0).LengthMetres, 1e-9);
        Near(7.2, ExhaustRules.Evaluate(PlumeStyle.LiquidFuelOxidizer, 0.3, 1.0, true, 1.0).LengthMetres, 1e-9);
        // In vacuum the factor is 18 radii: 5.4 m at full throttle.
        Near(5.4, ExhaustRules.Evaluate(PlumeStyle.LiquidFuelOxidizer, 0.3, 1.0, true, 0.0).LengthMetres, 1e-9);

        // Plume length follows the square root of thrust, and the sea-level and vacuum factors (24 and 18 radii).
        // 200 kN: 0.3 m radius-equivalent, 24 per metre at sea level and 18 in vacuum.
        Near(7.2, ExhaustRules.LengthFromThrust(200_000, 1.0), 1e-9);
        Near(5.4, ExhaustRules.LengthFromThrust(200_000, 0.0), 1e-9);
        // Four times the thrust, twice the length.
        Near(14.4, ExhaustRules.LengthFromThrust(800_000, 1.0), 1e-9);
        // The throttle scales the thrust: a quarter of 800 kN is 200 kN.
        Near(7.2, ExhaustRules.EvaluateFromThrust(PlumeStyle.LiquidFuelOxidizer, 800_000, 0.25, true, 1.0).LengthMetres, 1e-9);
        Near(0.0, ExhaustRules.LengthFromThrust(0.0, 1.0));
        // Never shorter at more thrust, over a thrust ladder and both pressures.
        var last = -1.0;
        for (var kn = 1.0; kn < 4000.0; kn *= 1.37)
        {
            var len = ExhaustRules.LengthFromThrust(kn * 1000.0, 0.5);
            Assert.True(len > last);
            last = len;
        }
    }

    [Fact]
    public void Plume_is_visible_only_while_firing_with_the_throttle_up()
    {
        Assert.True(ExhaustRules.Evaluate(PlumeStyle.Solid, 0.3, 0.5, true, 1.0).Visible);
        Assert.False(ExhaustRules.Evaluate(PlumeStyle.Solid, 0.3, 0.5, false, 1.0).Visible);
        Assert.False(ExhaustRules.Evaluate(PlumeStyle.Solid, 0.3, 0.0, true, 1.0).Visible);
        Assert.False(ExhaustRules.Evaluate(PlumeStyle.Solid, 0.3, 0.0005, true, 1.0).Visible);
    }

    [Fact]
    public void Spread_diamonds_and_intensity_follow_the_three_regimes()
    {
        var sea = ExhaustRules.Evaluate(PlumeStyle.LiquidFuelOxidizer, 0.3, 1.0, true, 1.0);
        var straight = ExhaustRules.Evaluate(PlumeStyle.LiquidFuelOxidizer, 0.3, 1.0, true, 0.3);
        var vacuum = ExhaustRules.Evaluate(PlumeStyle.LiquidFuelOxidizer, 0.3, 1.0, true, 0.0);
        Near(1.08, sea.Spread); Near(1.08, straight.Spread); Near(3.5, vacuum.Spread);
        Near(1.5, sea.DiamondStrength); Near(0.0, straight.DiamondStrength); Near(0.0, vacuum.DiamondStrength);
        Near(0.22, sea.Intensity); Near(0.22 * 2.2, vacuum.Intensity);
        // A solid has no diamonds even at sea level.
        Near(0.0, ExhaustRules.Evaluate(PlumeStyle.Solid, 0.3, 1.0, true, 1.0).DiamondStrength);

        // The plume width does not depend on the throttle; the spread is a mild vacuum bloom that depends on the air alone (plan 322).
        var low = ExhaustRules.EvaluateFromThrust(PlumeStyle.LiquidFuelOxidizer, 200_000, 0.3, true, 0.0);
        var full = ExhaustRules.EvaluateFromThrust(PlumeStyle.LiquidFuelOxidizer, 200_000, 1.0, true, 0.0);
        Near(low.Spread, full.Spread);
        Near(1.2, full.Spread);
        Near(1.0, ExhaustRules.SpreadAt(0.3));
        Near(1.0, ExhaustRules.SpreadAt(1.0));
        Near(1.2, ExhaustRules.SpreadAt(0.0));
        Assert.Equal(PlumeRegime.Dense, ExhaustRules.EvaluateFromThrust(PlumeStyle.Solid, 1e5, 1.0, true, 1.0).Regime);
        Assert.Equal(PlumeRegime.Bloom, ExhaustRules.EvaluateFromThrust(PlumeStyle.Solid, 1e5, 1.0, true, 0.2).Regime);
        Assert.False(ExhaustRules.EvaluateFromThrust(PlumeStyle.Solid, 1e5, 0.0, true, 1.0).Visible);
    }

    [Fact]
    public void Ground_clip_is_the_distance_to_the_ground_when_shorter_than_the_plume_and_never_under_two_radii()
    {
        Near(7.2, ExhaustRules.ClipToGround(7.2, 0.3, double.PositiveInfinity));
        Near(7.2, ExhaustRules.ClipToGround(7.2, 0.3, 50.0));
        Near(1.0, ExhaustRules.ClipToGround(7.2, 0.3, 1.0));
        Near(0.6, ExhaustRules.ClipToGround(7.2, 0.3, 0.2)); // the stub of two radii
    }

    [Fact]
    public void Distance_to_flat_ground_along_the_axis_is_the_height_over_the_cosine()
    {
        Near(10.0, ExhaustRules.DistanceToGroundAlongAxis(10.0, 1.0));
        Near(20.0, ExhaustRules.DistanceToGroundAlongAxis(10.0, 0.5));
        Assert.True(double.IsPositiveInfinity(ExhaustRules.DistanceToGroundAlongAxis(10.0, 0.01)));
        Near(0.0, ExhaustRules.DistanceToGroundAlongAxis(-3.0, 1.0));
    }

    [Fact]
    public void Bell_exit_is_the_lowest_vertex_near_the_axis_and_the_widest_vertex_below_the_thrust_transform()
    {
        var vertices = new (double Below, double Lateral)[]
        {
            (0.5, 0.2), (1.0, 0.4), (0.9, 0.5), (0.2, 0.1),
            (1.4, 5.0),   // a tank far off the axis: ignored
            (0.1, 0.7),   // beyond the 0.6 m reach: ignored (a mount flange)
            (-0.3, 0.1),  // above the thrust transform: ignored
        };
        Assert.True(ExhaustRules.TryMeasureBellExit(vertices, 0.3, out var offset, out var radius));
        Near(1.0, offset);
        // Plan 694: the rim is the last 4 cm of the bell (the ring at 0.9 is 10 cm behind it, outside the window), within reach (0.6 m), not scaled.
        Near(0.4, radius);
        Assert.False(ExhaustRules.TryMeasureBellExit(new (double, double)[] { (-1.0, 0.2) }, 0.3, out _, out _));
        // A rim of 0.05 m under a 0.3 m thrust radius (under 40 percent) is not a bell: the caller falls back to the thrust radius.
        Assert.False(ExhaustRules.TryMeasureBellExit(new (double, double)[] { (0.4, 0.05) }, 0.3, out _, out _));
        Assert.True(ExhaustRules.TryMeasureBellExit(new (double, double)[] { (0.4, 0.13) }, 0.3, out _, out var small));
        Near(0.13, small);
    }


    [Fact]
    public void Style_comes_from_the_first_engines_propellants()
    {
        Assert.Equal(PlumeStyle.LiquidFuelOxidizer, ExhaustRules.StyleOf(Engine("LiquidFuel", "Oxidizer")));
        Assert.Equal(PlumeStyle.LiquidFuelOnly, ExhaustRules.StyleOf(Engine("LiquidFuel")));
        Assert.Equal(PlumeStyle.Solid, ExhaustRules.StyleOf(Engine("SolidFuel")));
        Assert.Equal(PlumeStyle.Ion, ExhaustRules.StyleOf(Engine("XenonGas")));
        Assert.Equal(PlumeStyle.Monopropellant, ExhaustRules.StyleOf(Engine("MonoPropellant")));
        Assert.Equal(PlumeStyle.AirBreathing, ExhaustRules.StyleOf(Engine("LiquidFuel", "IntakeAir")));
        Assert.True(ExhaustRules.HasEngineModule(Engine("SolidFuel")));
        Assert.Equal("thrustTransform", ExhaustRules.ThrustVectorTransformName(Engine("SolidFuel")));
        Near(200.0, ExhaustRules.MaxThrustKilonewtons(Engine("SolidFuel")));
    }

    [Fact]
    public void Smoke_emission_is_the_style_rate_times_throttle_times_air()
    {
        Near(25.0, SmokeRules.EmissionRate(PlumeStyle.LiquidFuelOxidizer, 1.0, 1.0));
        Near(140.0, SmokeRules.EmissionRate(PlumeStyle.Solid, 1.0, 0.3)); // plans 377 and 411: a booster trail is thick
        Near(6.25, SmokeRules.EmissionRate(PlumeStyle.LiquidFuelOxidizer, 0.5, 0.15)); // 25 * 0.5 * 0.5
        Near(0.0, SmokeRules.EmissionRate(PlumeStyle.LiquidFuelOxidizer, 1.0, 0.0));   // vacuum
        Near(0.0, SmokeRules.EmissionRate(PlumeStyle.Ion, 1.0, 1.0));                  // an ion engine leaves none
    }

    [Fact]
    public void Smoke_time_is_zero_when_paused_scaled_by_warp_and_capped_at_a_second()
    {
        Near(0.0, SmokeRules.StepSeconds(0.016, 4.0, paused: true));
        Near(0.064, SmokeRules.StepSeconds(0.016, 4.0, paused: false));
        Near(1.0, SmokeRules.StepSeconds(0.5, 100.0, paused: false));
        Near(0.0, SmokeRules.StepSeconds(0.016, 0.0, paused: false));
    }

    [Fact]
    public void Smoke_puffs_are_carried_between_frames_and_none_come_out_while_paused()
    {
        var carry = 0.0;
        Assert.Equal(2, SmokeRules.TakeWhole(ref carry, 25.0, 0.1));  // 2.5
        Near(0.5, carry);
        Assert.Equal(3, SmokeRules.TakeWhole(ref carry, 25.0, 0.1));  // 3.0
        Near(0.0, carry);
        carry = 0.7;
        Assert.Equal(0, SmokeRules.TakeWhole(ref carry, 25.0, 0.0));  // paused: nothing, the carry stays
        Near(0.7, carry);
    }

    [Fact]
    public void Launch_cloud_needs_the_ground_in_reach_and_grows_as_the_nozzle_comes_closer()
    {
        Near(40.0, SmokeRules.LaunchCloudRate(10.0, 30.0, 2.0)); // nearness 1 - 10/30, 30 * 2 * 2/3
        Near(0.0, SmokeRules.LaunchCloudRate(31.0, 30.0, 2.0));
        Near(0.0, SmokeRules.LaunchCloudRate(10.0, 30.0, 0.0));
        Near(45.0, SmokeRules.LaunchCloudReach(30.0));
        Near(2.0, SmokeRules.LaunchCloudStrength(PlumeStyle.Solid, 1.0, 0.5));                // 1 * max(0.5, 4) * 0.5
        Near(0.75, SmokeRules.LaunchCloudStrength(PlumeStyle.LiquidFuelOxidizer, 1.0, 0.3));  // 1 * max(0.5, 2.5) * 0.3
    }

    [Fact]
    public void Rcs_duty_takes_the_larger_of_translation_and_torque_and_tolerates_missing_arrays()
    {
        var combined = RcsPuffRules.CombineDuty(new[] { 0.2, 0.0, 1.0 }, new[] { 0.5, 0.0 }, 3);
        Assert.Equal(new[] { 0.5, 0.0, 1.0 }, combined);
        Assert.Equal(new[] { 0.0, 0.0 }, RcsPuffRules.CombineDuty(null, null, 2));
        Assert.True(RcsPuffRules.IsFiring(0.01));
        Assert.False(RcsPuffRules.IsFiring(0.001));
    }

    [Fact]
    public void Rcs_exhaust_leaves_opposite_the_push_and_fades_over_three_tenths_of_a_second()
    {
        var back = RcsPuffRules.ExhaustDirection(new Vec3(0, 0, 2));
        Near(0.0, back.X); Near(0.0, back.Y); Near(-1.0, back.Z);
        var omni = RcsPuffRules.ExhaustDirection(Vec3.Zero);
        Near(-1.0, omni.Y);
        Near(1.0, RcsPuffRules.Opacity(0.0));
        Near(0.5, RcsPuffRules.Opacity(0.15));
        Near(0.0, RcsPuffRules.Opacity(0.5));
    }
}
