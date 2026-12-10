// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 305: the cosmetic leftovers of plan 240, each as a number on the shared rules. The sky colours are 0..1 (display value / 255); the poses are the ones the
/// leftovers were reported at (noon on the pad, a 4 degree sunset, the thin-air body's limb from orbit).
/// </summary>
public class AtmosphereRules305Tests
{
    private const double HomeRadius = 600_000.0;
    private const double Deg = System.Math.PI / 180.0;

    private static AtmosphereScatter Home() => AtmosphereRules.Settings(BodyAtmosphereVisual.Create(0, 0, 0, 70_000.0), HomeRadius);

    /// <summary>The thin-air body: decoded wavelengths (docs/16 section 9.3), 50 km of air, 6.9 kPa at the surface, 320 km radius.</summary>
    private static AtmosphereScatter ThinAir()
    {
        var visual = BodyAtmosphereVisual.Create(0.509466, 0.588403, 0.643137, 50_000.0)
            with { DensityScale = BodyAtmosphereVisual.DensityScaleFor(6.9, 50_000.0) };
        return AtmosphereRules.Settings(visual, 320_000.0);
    }

    /// <summary>Unit vector, y up: elevation above the horizontal, azimuth round it (0 is towards +x).</summary>
    private static Vec3 Dir(double elevationDegrees, double azimuthDegrees) =>
        new(System.Math.Cos(elevationDegrees * Deg) * System.Math.Cos(azimuthDegrees * Deg),
            System.Math.Sin(elevationDegrees * Deg),
            System.Math.Cos(elevationDegrees * Deg) * System.Math.Sin(azimuthDegrees * Deg));

    private static Vec3 OnTheGround(AtmosphereScatter s) => new(0, s.InnerR + 15.0 / (2.0 * HomeRadius), 0);

    private static double Mean(Vec3 c) => (c.X + c.Y + c.Z) / 3.0;

    [Fact]
    public void NoonHorizon_IsPaleBlue_NotTeal()
    {
        var s = Home();
        var sun = Dir(70, 0);
        // Looking 3 degrees above the horizon, away from the sun and towards it.
        foreach (var azimuth in new[] { 180.0, 0.0 })
        {
            var c = AtmosphereRules.SkyColour(OnTheGround(s), Dir(3, azimuth), sun, s);
            Assert.True(c.Y / c.Z < 0.92, $"azimuth {azimuth}: green {c.Y:F3} must stay under 0.92 of blue {c.Z:F3} (teal at 0.55 um green: 0.945)");
            Assert.True(c.X / c.Z > 0.55, $"azimuth {azimuth}: red {c.X:F3} keeps the horizon pale against blue {c.Z:F3}");
        }
    }

    [Fact]
    public void HighSunsetSky_IsNotOlive_AndTheLowSunIsOrange()
    {
        var s = Home();
        var sun = Dir(4, 0);
        var ground = OnTheGround(s);
        foreach (var view in new[] { Dir(60, 180), Dir(30, 0), Dir(45, 90) })
        {
            var c = AtmosphereRules.SkyColour(ground, view, sun, s);
            Assert.True(c.Y <= System.Math.Max(c.X, c.Z) * 1.02, $"green {c.Y:F3} must not lead red {c.X:F3} and blue {c.Z:F3} (olive)");
        }
        var light = AtmosphereRules.SunlightColour(ground, sun, s);
        Assert.Equal(1.0, light.X, 9);
        Assert.InRange(light.Y, 0.15, 0.5);
        Assert.True(light.Z < 0.05, $"a 4 degree sun has lost its blue: {light.Z:F3}");
    }

    [Fact]
    public void Absorption_OnlyRemovesGreen_AndOnlyFromThePaths()
    {
        var s = Home();
        Assert.Equal(AtmosphereRules.OzoneAbsorptionGreen, s.Absorption.Y, 12);
        Assert.Equal(0.0, s.Absorption.X, 12);
        Assert.Equal(0.0, s.Absorption.Z, 12);
        var ground = OnTheGround(s);
        var sun = Dir(4, 0);
        var without = AtmosphereRules.SunlightColour(ground, sun, s with { Absorption = Vec3.Zero });
        var with = AtmosphereRules.SunlightColour(ground, sun, s);
        Assert.True(with.Y < without.Y, "green is absorbed along the sun path");
        // Above the air the light is white whatever the absorption.
        var above = AtmosphereRules.SunlightColour(new Vec3(0, s.OuterR * 1.1, 0), sun, s);
        Assert.Equal(1.0, above.Y, 12);
        // The absorption scales with the body's density.
        Assert.Equal(AtmosphereRules.OzoneAbsorptionGreen * BodyAtmosphereVisual.MinDensityScale, ThinAir().Absorption.Y, 12);
    }

    [Fact]
    public void ThinAirBody_FloorIsRaised_AndItsLimbIsReadable()
    {
        Assert.Equal(0.15, BodyAtmosphereVisual.MinDensityScale, 12);
        Assert.Equal(BodyAtmosphereVisual.MinDensityScale, BodyAtmosphereVisual.DensityScaleFor(6.9, 50_000.0), 12);

        var home = LitLimbPeak(Home());
        var thin = LitLimbPeak(ThinAir());
        // Measured on the same pose with the CPU rules: 18 % of the home body's with the floor at 0.05, 44 % at 0.15.
        Assert.True(Mean(thin) > 0.3, $"the limb peaks at {Mean(thin):F3}");
        Assert.True(Mean(thin) > 0.4 * Mean(home), $"{Mean(thin):F3} against the home body's {Mean(home):F3}");
        Assert.True(Mean(thin) < 0.6 * Mean(home), "still a thin sky, not the home body's");
        Assert.True(thin.X > thin.Z, "the body's own tint (red-orange) shows, the limb is not white");
        Assert.True(Mean(thin) < 0.95, "and not saturated");
    }

    /// <summary>The brightest limb ray at right angles to the sun, from 2.2 outer radii, as the harness's limb view: the mean colour at the best impact distance.</summary>
    private static Vec3 LitLimbPeak(AtmosphereScatter s)
    {
        var camera = new Vec3(2.2 * s.OuterR, 0, 0);
        var best = Vec3.Zero;
        for (var i = 0; i <= 40; i++)
        {
            var impact = s.InnerR + (s.OuterR - s.InnerR) * i / 40.0;
            var c = AtmosphereRules.SkyColour(camera + new Vec3(0, impact, 0), new Vec3(-1, 0, 0), new Vec3(0, 1, 0), s);
            if (Mean(c) > Mean(best))
                best = c;
        }
        return best;
    }

    [Fact]
    public void Stars_AreGoneUnderAClearNoonSky_AtTheHeightsTheyWereFaint()
    {
        var s = Home();
        var sun = Dir(70, 0);
        foreach (var metres in new[] { 15.0, 2_000.0, 5_000.0, 10_000.0 })
        {
            var up = new Vec3(0, s.InnerR * (1.0 + metres / HomeRadius), 0);
            var z = AtmosphereRules.ZenithBrightness(up, sun, s);
            Assert.True(AtmosphereRules.StarExposure(z) < 0.03, $"{metres} m: zenith {z:F3} leaves stars at {AtmosphereRules.StarExposure(z):F3}");
        }
    }

    [Fact]
    public void Stars_ReturnWithHeight_AndAreFullInVacuum()
    {
        var s = Home();
        var sun = Dir(70, 0);
        double At(double metres) => AtmosphereRules.StarExposure(
            AtmosphereRules.ZenithBrightness(new Vec3(0, s.InnerR * (1.0 + metres / HomeRadius), 0), sun, s));
        Assert.True(At(20_000.0) > At(10_000.0));
        Assert.True(At(40_000.0) > At(20_000.0));
        Assert.True(At(40_000.0) > 0.9, $"40 km: {At(40_000.0):F3}");
        Assert.Equal(1.0, AtmosphereRules.StarExposure(0.0), 12);
        Assert.Equal(0.0, AtmosphereRules.StarExposure(0.1), 12);
    }

    [Fact]
    public void NightSideFromOrbit_IsBlackLookingDown_AndOnlyTheRimGlows()
    {
        var s = Home();
        // The camera on the night side, 2.2 outer radii out, the sun behind the planet.
        var camera = new Vec3(2.2 * s.OuterR, 0, 0);
        var sunBehind = new Vec3(-1, 0, 0);
        var centre = AtmosphereRules.SkyColour(camera, new Vec3(-1, 0, 0), sunBehind, s);
        Assert.Equal(0.0, Mean(centre), 12);
        // Down at the ground a little off the centre: the whole path is in the planet's shadow.
        var nearRim = AtmosphereRules.SkyColour(camera + new Vec3(0, 0.7 * s.InnerR, 0), new Vec3(-1, 0, 0), sunBehind, s);
        Assert.Equal(0.0, Mean(nearRim), 12);
        // The air above the shadow cylinder is lit and seen edge on: a thin rim, dimmer than the sunlit limb.
        var rim = LitLimbPeak(s);
        var back = AtmosphereRules.SkyColour(camera + new Vec3(0, s.InnerR * 1.002, 0), new Vec3(-1, 0, 0), sunBehind, s);
        Assert.True(Mean(back) < Mean(rim), "the backlit rim is not brighter than the side-lit one");
    }

    [Fact]
    public void LookingDownFromInsideTheShell_IsFiniteAndNotSaturated()
    {
        var s = Home();
        var sun = Dir(70, 0);
        foreach (var metres in new[] { 1_000.0, 5_000.0, 20_000.0, 60_000.0 })
        {
            var camera = new Vec3(0, s.InnerR * (1.0 + metres / HomeRadius), 0);
            var down = AtmosphereRules.SkyColour(camera, new Vec3(0, -1, 0), sun, s);
            var slanted = AtmosphereRules.SkyColour(camera, Dir(-10, 180), sun, s);
            var horizon = AtmosphereRules.SkyColour(camera, Dir(0, 180), sun, s);
            foreach (var c in new[] { down, slanted, horizon })
            {
                Assert.True(double.IsFinite(c.X + c.Y + c.Z));
                Assert.True(System.Math.Min(c.X, System.Math.Min(c.Y, c.Z)) >= 0.0);
                Assert.True(System.Math.Max(c.X, System.Math.Max(c.Y, c.Z)) <= 1.0);
            }
            // The air below the camera is denser than the air at the horizon of a high camera, so down can read brighter than level (0.273 against 0.230 at 20 km).
            Assert.True(Mean(down) > 0.0, $"{metres} m: the air below the camera still scatters");
            Assert.True(Mean(down) < 0.9 && Mean(horizon) < 0.9, $"{metres} m: down {Mean(down):F3}, horizon {Mean(horizon):F3} are not blown out");
        }
        // On the night side looking down there is no sunlight in the path at all.
        var nightCamera = new Vec3(0, s.InnerR * (1.0 + 20_000.0 / HomeRadius), 0);
        var night = AtmosphereRules.SkyColour(nightCamera, new Vec3(0, -1, 0), Dir(-40, 0), s);
        Assert.Equal(0.0, Mean(night), 12);
    }

    [Fact]
    public void SunDiscPosition_IsOnTheLightDirection_AtTheGivenDistance()
    {
        var camera = new Vec3(10, -20, 5);
        var toSun = new Vec3(3, 4, 12); // not a unit vector on purpose: the rule normalises
        var p = SunLightRules.SunDiscPosition(camera, toSun, 2_000.0);
        var offset = p - camera;
        Assert.Equal(2_000.0, offset.Magnitude, 6);
        var angleDegrees = System.Math.Acos(System.Math.Clamp(Vec3.Dot(offset.Normalized, toSun.Normalized), -1.0, 1.0)) / Deg;
        Assert.True(angleDegrees < 1e-6, $"{angleDegrees} degrees off the light");
    }
}
