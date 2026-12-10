// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 351: the distance haze rules. The home body is 70 km of air with density scale 1 and scale height 8.4 km (0.12 of the depth). Expected values worked by hand.</summary>
public class AerialPerspectiveRules351Tests
{
    private static BodyAtmosphereVisual Home() => BodyAtmosphereVisual.Create(0, 0, 0, 70_000.0);

    private static double HomeDepth(double altitude, double sinElevation, double distance) =>
        AerialPerspectiveRules.OpticalDepth(AerialPerspectiveRules.SeaLevelExtinction(Home()), AerialPerspectiveRules.ScaleHeight(Home()), altitude, sinElevation, distance);

    [Fact]
    public void Level_view_at_sea_level_is_distance_times_extinction()
    {
        Assert.Equal(8_400.0, AerialPerspectiveRules.ScaleHeight(Home()), 6);
        // 10 km: tau 0.26, haze 1 - e^-0.26 = 0.2290. 40 km: tau 1.04, haze 0.6465.
        Assert.Equal(0.26, HomeDepth(0.0, 0.0, 10_000.0), 6);
        Assert.InRange(AerialPerspectiveRules.Opacity(HomeDepth(0.0, 0.0, 10_000.0)), 0.2285, 0.2295);
        Assert.InRange(AerialPerspectiveRules.Opacity(HomeDepth(0.0, 0.0, 40_000.0)), 0.6460, 0.6470);
        // The same 10 km level view at one scale height up has 1/e of the optical depth; at 5 scale heights, 0.7 %.
        Assert.Equal(0.26 * System.Math.Exp(-1.0), HomeDepth(8_400.0, 0.0, 10_000.0), 6);
        Assert.InRange(HomeDepth(42_000.0, 0.0, 10_000.0), 0.0, 0.26 * 0.0068);
        Assert.True(HomeDepth(0.0, 0.0, 10_000.0) > HomeDepth(3_000.0, 0.0, 10_000.0));
    }

    [Fact]
    public void Looking_straight_down_sees_the_whole_air_column_below()
    {
        // k0 H (1 - e^-(h/H)) for a camera at h over the ground: 20 km up, 2.6e-5 * 8400 * (1 - e^-2.381) = 0.1982.
        var expected = 2.6e-5 * 8_400.0 * (1.0 - System.Math.Exp(-20_000.0 / 8_400.0));
        Assert.Equal(expected, HomeDepth(20_000.0, -1.0, 20_000.0), 6);
    }

    [Fact]
    public void Airless_or_dense_bodies_scale_with_their_air()
    {
        Assert.Equal(0.0, AerialPerspectiveRules.SeaLevelExtinction(null));
        Assert.Equal(0.0, AerialPerspectiveRules.OpticalDepth(0.0, 8_400.0, 0.0, 0.0, 10_000.0));
        var dense = Home() with { DensityScale = 3.0 };
        Assert.Equal(3.0 * AerialPerspectiveRules.SeaLevelExtinctionPerMetre, AerialPerspectiveRules.SeaLevelExtinction(dense), 12);
    }

    [Fact]
    public void Opacity_never_passes_its_ceiling_and_a_grazing_ray_from_high_up_is_finite()
    {
        Assert.Equal(AerialPerspectiveRules.MaxOpacity, AerialPerspectiveRules.Opacity(50.0), 12);
        var grazing = HomeDepth(40_000.0, -0.18, 220_000.0);
        Assert.True(double.IsFinite(grazing) && grazing > 0.3);
        Assert.InRange(AerialPerspectiveRules.Opacity(grazing), 0.25, AerialPerspectiveRules.MaxOpacity);
    }

    [Fact]
    public void The_space_fraction_rises_between_a_quarter_of_the_air_and_its_top()
    {
        // Plan 389: it only moves the haze colour now (the opacity comes from the air path).
        Assert.Equal(0.0, AerialPerspectiveRules.SpaceFraction(0.0, 70_000.0), 12);
        Assert.Equal(0.0, AerialPerspectiveRules.SpaceFraction(17_500.0, 70_000.0), 12);
        Assert.Equal(0.5, AerialPerspectiveRules.SpaceFraction(43_750.0, 70_000.0), 9);
        Assert.Equal(1.0, AerialPerspectiveRules.SpaceFraction(70_000.0, 70_000.0), 12);
        Assert.Equal(1.0, AerialPerspectiveRules.SpaceFraction(200_000.0, 70_000.0), 12);
    }
}
