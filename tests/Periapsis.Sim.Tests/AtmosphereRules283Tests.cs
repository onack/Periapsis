// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 283: the atmosphere and sky rules both heads share (<see cref="AtmosphereRules"/>), checked against values worked out by hand from the model.
/// </summary>
public class AtmosphereRules283Tests
{
    private const double Radius = 600_000.0;

    private static BodyAtmosphereVisual HomeVisual() => BodyAtmosphereVisual.Create(0, 0, 0, 70_000.0);

    private static AtmosphereScatter Home() => AtmosphereRules.Settings(HomeVisual(), Radius);

    [Fact]
    public void Settings_AreTheTunedConstantsInShellSpace()
    {
        var s = Home();
        // Surface 0.5, top of the air 0.5 * 670/600.
        Assert.Equal(0.5, s.InnerR, 12);
        Assert.Equal(0.5 * 670.0 / 600.0, s.OuterR, 12);
        // Kr 0.02, Km 0.0005, ESun 10, density scale 1 (a default visual).
        Assert.Equal(0.02 * 10.0, s.KrESun, 12);
        Assert.Equal(0.0005 * 10.0, s.KmESun, 12);
        Assert.Equal(0.02 * 4.0 * System.Math.PI, s.Kr4PI, 12);
        Assert.Equal(0.0005 * 4.0 * System.Math.PI, s.Km4PI, 12);
        // Fallback wavelengths 0.68 / 0.55 / 0.44 um: the blue channel scatters most.
        Assert.Equal(1.0 / System.Math.Pow(0.68, 4), s.InvWavelength4.X, 9);
        Assert.Equal(1.0 / System.Math.Pow(0.44, 4), s.InvWavelength4.Z, 9);
        Assert.True(s.InvWavelength4.Z > s.InvWavelength4.Y && s.InvWavelength4.Y > s.InvWavelength4.X);
        Assert.Equal(0.12, s.ScaleDepth, 12);
        Assert.Equal(1.2, s.Exposure, 12);
    }

    [Fact]
    public void ZenithBrightness_is_zero_above_the_air_at_the_centre_and_under_a_sun_below_the_ground()
    {
        var s = Home();
        var sun = new Vec3(0, 1, 0);
        Assert.Equal(0.0, AtmosphereRules.ZenithBrightness(new Vec3(0, s.OuterR * 1.5, 0), sun, s), 12);
        Assert.Equal(0.0, AtmosphereRules.ZenithBrightness(Vec3.Zero, sun, s), 12);
        // Every sample's sun ray runs into the planet: nothing is in-scattered.
        var b = AtmosphereRules.ZenithBrightness(new Vec3(0, s.InnerR + 1e-5, 0), new Vec3(0, -1, 0), s);
        Assert.Equal(0.0, b, 12);
    }

    [Fact]
    public void ZenithBrightness_NoonOnTheGround_IsABrightSky_AndFallsWithHeight()
    {
        var s = Home();
        var sun = new Vec3(0, 1, 0);
        var ground = AtmosphereRules.ZenithBrightness(new Vec3(0, s.InnerR + 1e-6, 0), sun, s);
        // 40 km up (in shell space: 40/600 of the radius), 70 km up (the top).
        var high = AtmosphereRules.ZenithBrightness(new Vec3(0, s.InnerR * (1.0 + 40_000.0 / Radius), 0), sun, s);
        var top = AtmosphereRules.ZenithBrightness(new Vec3(0, s.OuterR * 0.9999, 0), sun, s);
        Assert.InRange(ground, 0.2, 0.9);
        Assert.True(high < ground, $"40 km sky {high} should be darker than the ground sky {ground}");
        Assert.True(top < high, $"top of the air {top} should be darker than 40 km {high}");
        Assert.True(top < 0.01, $"just under the top of the air there is almost no air overhead: {top}");
    }

    [Fact]
    public void SunlightColour_AboveTheAir_IsWhite()
    {
        var s = Home();
        var c = AtmosphereRules.SunlightColour(new Vec3(0, s.OuterR * 1.01, 0), new Vec3(0, 1, 0), s);
        Assert.Equal(1.0, c.X, 12);
        Assert.Equal(1.0, c.Y, 12);
        Assert.Equal(1.0, c.Z, 12);
    }

    [Fact]
    public void SunlightColour_SunOverheadOnTheGround_MatchesTheHandMarch()
    {
        var s = Home();
        // The sun path is a 4-step march up the radial: samples at (j + 0.5) / 4 of the shell thickness, density exp(-h / (scaleDepth * thickness)).
        var depth = 0.0;
        for (var j = 0; j < 4; j++)
            depth += System.Math.Exp(-((j + 0.5) / 4.0) / s.ScaleDepth);
        depth *= 0.25; // step length over thickness
        var ext = new[]
        {
            s.InvWavelength4.X * s.Kr4PI + s.Km4PI,
            s.InvWavelength4.Y * s.Kr4PI + s.Km4PI + s.Absorption.Y,
            s.InvWavelength4.Z * s.Kr4PI + s.Km4PI,
        };
        var t = new[] { System.Math.Exp(-depth * ext[0]), System.Math.Exp(-depth * ext[1]), System.Math.Exp(-depth * ext[2]) };
        var max = System.Math.Max(t[0], System.Math.Max(t[1], t[2]));

        var c = AtmosphereRules.SunlightColour(new Vec3(0, s.InnerR, 0), new Vec3(0, 1, 0), s);

        Assert.Equal(t[0] / max, c.X, 9);
        Assert.Equal(t[1] / max, c.Y, 9);
        Assert.Equal(t[2] / max, c.Z, 9);
        Assert.Equal(1.0, c.X, 9); // red passes best, so it is the normalising channel
        Assert.True(c.Z < c.Y && c.Y < c.X);
    }

    [Fact]
    public void SunlightColour_LowSun_IsMoreOrangeThanHighSun()
    {
        var s = Home();
        var ground = new Vec3(0, s.InnerR, 0);
        var high = AtmosphereRules.SunlightColour(ground, new Vec3(0, 1, 0), s);
        var low = AtmosphereRules.SunlightColour(ground, new Vec3(0.999, 0.0447, 0).Normalized, s); // about 2.5 degrees up
        Assert.True(low.Z / low.X < high.Z / high.X, "a low sun loses relatively more blue");
    }

    [Fact]
    public void SunVisibility_fades_across_two_degrees_at_the_horizon_and_from_vectors_uses_the_horizon_dip()
    {
        const double deg = System.Math.PI / 180.0;
        Assert.Equal(0.5, AtmosphereRules.SunVisibility(0.0, 0.0), 12);
        Assert.Equal(1.0, AtmosphereRules.SunVisibility(1.0 * deg, 0.0), 12);
        Assert.Equal(1.0, AtmosphereRules.SunVisibility(45.0 * deg, 0.0), 12);
        Assert.Equal(0.0, AtmosphereRules.SunVisibility(-1.0 * deg, 0.0), 12);
        Assert.Equal(0.0, AtmosphereRules.SunVisibility(-30.0 * deg, 0.0), 12);
        Assert.Equal(0.25, AtmosphereRules.SunVisibility(-0.5 * deg, 0.0), 12);
        // The horizon dips as the craft climbs: a sun 1 degree below the level still shines when the horizon is 1 degree lower.
        Assert.Equal(0.5, AtmosphereRules.SunVisibility(-1.0 * deg, 1.0 * deg), 12);

        // On the ground (distance = radius, no dip), sun exactly on the horizon: half.
        var up = new Vec3(0, 0, 1);
        Assert.Equal(0.5, AtmosphereRules.SunVisibility(up, new Vec3(1, 0, 0), Radius, Radius), 12);
        // At twice the radius the horizon dips acos(0.5) = 60 degrees: a sun 30 degrees under the level still fully shines.
        var sun = new Vec3(System.Math.Cos(-30.0 * System.Math.PI / 180.0), 0, System.Math.Sin(-30.0 * System.Math.PI / 180.0));
        Assert.Equal(1.0, AtmosphereRules.SunVisibility(up, sun, Radius, 2.0 * Radius), 12);
        // Straight down from the ground: dark.
        Assert.Equal(0.0, AtmosphereRules.SunVisibility(up, new Vec3(0, 0, -1), Radius, Radius), 12);
    }

    [Fact]
    public void SunLightLevel_AroundTheStar_IsFullWhereAPlanetReadsDark()
    {
        // Plan 1576: a craft in orbit about the star has "up" pointing away from the sun (elevation -90): the horizon term read it as night side.
        var up = new Vec3(0, 0, 1);
        var towardsSun = new Vec3(0, 0, -1);
        const double StarRadius = 261_600_000.0;
        const double Distance = 4_000_000_000.0;
        Assert.Equal(0.0, AtmosphereRules.SunVisibility(up, towardsSun, StarRadius, Distance), 12);
        Assert.Equal(1.0, AtmosphereRules.SunLightLevel(true, up, towardsSun, StarRadius, Distance), 12);
        // A planet keeps its horizon rule.
        Assert.Equal(0.0, AtmosphereRules.SunLightLevel(false, up, towardsSun, Radius, Radius), 12);
        Assert.Equal(1.0, AtmosphereRules.SunLightLevel(false, up, new Vec3(0, 0, 1), Radius, Radius), 12);
    }

    [Fact]
    public void BodyShadow_AroundTheStar_StarIsNotItsOwnOccluderAndAPlanetStillEclipses()
    {
        var star = new Vec3(0, 0, 0);
        var planet = new SunExposure.Occluder(5, new Vec3(1.0e10, 0, 0), 600_000.0);
        var craft = new Vec3(1.0e10 + 2.0e6, 0, 0);
        // Craft just behind the planet (its disc covers the star's): eclipsed.
        Assert.True(SunExposure.Fraction(craft, star, 261_600_000.0, new[] { planet }) < 0.01);
        // Craft between the star and the planet, and one off to the side: lit; and with no other body the star alone never shadows.
        Assert.True(SunExposure.Fraction(new Vec3(5.0e9, 0, 0), star, 261_600_000.0, new[] { planet }) > 0.99);
        Assert.True(SunExposure.Fraction(new Vec3(1.0e10 + 2.0e6, 1.0e7, 0), star, 261_600_000.0, new[] { planet }) > 0.99);
        Assert.True(SunExposure.Fraction(craft, star, 261_600_000.0, System.Array.Empty<SunExposure.Occluder>()) > 0.99);
    }

    [Fact]
    public void StarExposure_FullInVacuum_GoneUnderABrightSky()
    {
        Assert.Equal(1.0, AtmosphereRules.StarExposure(0.0), 12);
        Assert.Equal(0.5, AtmosphereRules.StarExposure(0.05), 12); // plan 305: strength 10, was 4 (0.6 at 0.1)
        Assert.Equal(0.0, AtmosphereRules.StarExposure(0.1), 12);
        Assert.Equal(0.0, AtmosphereRules.StarExposure(0.25), 12);
        Assert.Equal(0.0, AtmosphereRules.StarExposure(1.0), 12);
        Assert.Equal(1.0, AtmosphereRules.StarExposure(-0.5), 12);
    }
}
