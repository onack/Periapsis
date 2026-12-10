// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 610: the look of the condensation and plasma sheath (<see cref="AeroFxRules"/>), on the shipped config values.</summary>
public class AeroFx610Tests
{
    [Fact]
    public void Nothing_below_mach_07_or_without_air()
    {
        Assert.True(AeroFxRules.Levels(null, 1.2, 200, 0.6).IsNone);
        Assert.True(AeroFxRules.Levels(null, 0, 3000, 9).IsNone);
        Assert.True(AeroFxRules.Levels(null, 1.2, 0, 0).IsNone);
    }

    [Fact]
    public void Transonic_in_thick_air_is_white_condensation_peaking_at_mach_one_and_fading_with_the_density_the_config_names()
    {
        var at1 = AeroFxRules.Levels(null, 0.9, 340, 1.0);
        var at14 = AeroFxRules.Levels(null, 0.9, 480, 1.4);
        var at08 = AeroFxRules.Levels(null, 0.9, 270, 0.8);
        Assert.True(at1.Condensation > 0.7);
        Assert.Equal(0.0, at1.Plasma, 6);
        Assert.Equal(0.0, at1.Orange, 6);
        Assert.True(at1.Condensation > at14.Condensation);
        Assert.True(at1.Condensation > at08.Condensation);
        var thick = AeroFxRules.Levels(null, 0.30, 340, 1.0).Condensation;
        var mid = AeroFxRules.Levels(null, 0.15, 340, 1.0).Condensation;
        var thin = AeroFxRules.Levels(null, 0.0875, 340, 1.0).Condensation;
        Assert.True(thick > mid && mid > thin);
        Assert.Equal(0.0, thin, 6);
    }

    [Fact]
    public void Reentry_is_orange_plasma_that_does_not_fade_with_thin_air()
    {
        var steep = AeroFxRules.Levels(null, 0.01, 5000, 16);
        Assert.Equal(1.0, steep.Orange, 6);
        Assert.True(steep.Plasma > 0.5);
        Assert.Equal(0.0, steep.Condensation, 6);
        // Near the edge of the atmosphere the whole effect thins out, with no jump at the fade start.
        var edge = AeroFxRules.Levels(null, 0.0001, 7000, 22);
        Assert.True(edge.Plasma < steep.Plasma);
    }

    [Fact]
    public void White_turns_orange_between_the_two_config_machs()
    {
        var a = AeroFxRules.Levels(null, 0.05, 3000, 2.5).Orange;
        var b = AeroFxRules.Levels(null, 0.05, 3000, 3.1).Orange;
        var c = AeroFxRules.Levels(null, 0.05, 3000, 3.75).Orange;
        Assert.Equal(0.0, a, 6);
        Assert.True(b > 0.2 && b < 0.9);
        Assert.Equal(1.0, c, 6);
    }

    [Fact]
    public void Collars_are_a_narrow_transonic_band_and_there_is_no_supersonic_white()
    {
        Assert.True(AeroFxRules.Levels(null, 0.9, 340, 1.0).Condensation > 0.9);
        Assert.True(AeroFxRules.Levels(null, 0.9, 340, 0.88).Condensation > 0.2);
        Assert.True(AeroFxRules.Levels(null, 0.9, 340, 1.3).Condensation < 0.02);
        Assert.True(AeroFxRules.Levels(null, 0.9, 340, 0.75).Condensation < 0.02);
        Assert.Equal(0.0, AeroFxRules.Levels(null, 0.9, 1000, 3.0).Condensation, 3);
    }

    [Fact]
    public void Plasma_is_clear_at_2500_ms_in_the_upper_air_and_its_colour_follows_the_density()
    {
        var capsule = AeroFxRules.Levels(null, 0.003, 2500, 8.0);
        Assert.True(capsule.Plasma > 0.3, "a capsule at 2.5 km/s and 40 km shows a clear sheet: " + capsule.Plasma);
        Assert.True(capsule.Plasma <= 1.0);
        // violet in thin air, orange deeper down, monotonic
        Assert.Equal(0.0, AeroFxRules.Warmth(0.0001), 6);
        Assert.Equal(1.0, AeroFxRules.Warmth(0.05), 6);
        Assert.True(AeroFxRules.Warmth(0.0003) < AeroFxRules.Warmth(0.0008));
        Assert.True(AeroFxRules.Warmth(0.0008) < AeroFxRules.Warmth(0.002));
        // none below the config's thermal Mach band
        Assert.Equal(0.0, AeroFxRules.Levels(null, 0.003, 800, 2.4).Plasma, 6);
    }

    [Fact]
    public void Plan657_a_climb_shows_no_plasma_and_a_low_orbit_reentry_does()
    {
        // Densities of the home planet read in the harness: about 2.1e-4 at 50 km, 5e-4 at 45 km, 7.4e-4 at 42 km, 1.5e-3 at 40 km.
        Assert.Equal(0.0, AeroFxRules.Levels(null, 2.1e-4, 1000, 2.9).Plasma, 6);   // the owner's case: 1,000 m/s at 50 km
        Assert.Equal(0.0, AeroFxRules.Levels(null, 2.1e-4, 1800, 5.0).Plasma, 6);   // a fast climb at 50 km
        Assert.True(AeroFxRules.Levels(null, 1.5e-3, 1500, 4.5).Plasma < 0.01);     // a fast climb at 40 km: a trace at most
        Assert.True(AeroFxRules.Levels(null, 5e-4, 2300, 7.5).Plasma > 0.15);        // low-orbit re-entry, 45 km
        Assert.True(AeroFxRules.Levels(null, 1.5e-3, 2300, 7.5).Plasma > 0.4);       // 40 km
        Assert.True(AeroFxRules.Levels(null, 2.1e-4, 2300, 7.5).Plasma < 0.1);       // 50 km: only a faint start
        Assert.True(AeroFxRules.Levels(null, 7.4e-4, 2500, 8.0).Plasma > 0.4);       // the plan 646 capsule
    }

    [Fact]
    public void Strength_grows_with_speed_and_density()
    {
        Assert.True(AeroFxRules.Strength(null, 4000, 0.01) > AeroFxRules.Strength(null, 2000, 0.01));
        Assert.True(AeroFxRules.Strength(null, 3000, 0.05) > AeroFxRules.Strength(null, 3000, 0.01));
    }
}
