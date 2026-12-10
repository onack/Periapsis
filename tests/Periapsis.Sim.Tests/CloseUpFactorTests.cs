// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

public class CloseUpFactorTests
{
    // Plan 013 uses a ~600 km home body as the nearby-radius example.
    const double HomeRadiusMetres = 600_000.0;

    [Fact]
    public void Close_craft_returns_ceiling()
    {
        var factor = CloseUpFactor.Compute(
            orbitMetres: 10.0,
            hasCraftFocus: true,
            nearbyBodyRadiusMetres: HomeRadiusMetres);

        Assert.Equal(CloseUpFactor.Ceiling, factor);
    }

    [Fact]
    public void Craft_at_or_beyond_two_radii_returns_floor()
    {
        var far = 2.0 * HomeRadiusMetres;
        var atFar = CloseUpFactor.Compute(far, hasCraftFocus: true, HomeRadiusMetres);
        var beyond = CloseUpFactor.Compute(far * 4.0, hasCraftFocus: true, HomeRadiusMetres);

        Assert.Equal(CloseUpFactor.Floor, atFar);
        Assert.Equal(CloseUpFactor.Floor, beyond);
        Assert.Equal(1.0 / 6000.0, atFar);
    }

    [Fact]
    public void Body_focus_at_ten_metres_returns_floor()
    {
        var factor = CloseUpFactor.Compute(
            orbitMetres: 10.0,
            hasCraftFocus: false,
            nearbyBodyRadiusMetres: HomeRadiusMetres);

        Assert.Equal(CloseUpFactor.Floor, factor);
    }

    [Fact]
    public void Mid_band_is_strictly_between_floor_and_ceiling()
    {
        var far = CloseUpFactor.FarEndMetres(HomeRadiusMetres);
        var mid = System.Math.Sqrt(CloseUpFactor.NearMetresDefault * far);
        var factor = CloseUpFactor.Compute(mid, hasCraftFocus: true, HomeRadiusMetres);

        Assert.True(factor > CloseUpFactor.Floor, $"expected above floor, got {factor}");
        Assert.True(factor < CloseUpFactor.Ceiling, $"expected below ceiling, got {factor}");
    }

    [Fact]
    public void Smaller_orbit_metres_yields_larger_or_equal_factor()
    {
        double[] orbits = [20.0, 100.0, 1_000.0, 10_000.0, 100_000.0, 1_200_000.0];
        var previous = double.PositiveInfinity;
        foreach (var orbit in orbits)
        {
            var factor = CloseUpFactor.Compute(orbit, hasCraftFocus: true, HomeRadiusMetres);
            Assert.True(
                factor <= previous,
                $"orbit {orbit} m → Factor {factor}, expected ≤ previous {previous}");
            previous = factor;
        }
    }

    [Fact]
    public void Zero_or_negative_orbit_metres_treated_as_near_end()
    {
        var zero = CloseUpFactor.Compute(0.0, hasCraftFocus: true, HomeRadiusMetres);
        var negative = CloseUpFactor.Compute(-50.0, hasCraftFocus: true, HomeRadiusMetres);
        var nan = CloseUpFactor.Compute(double.NaN, hasCraftFocus: true, HomeRadiusMetres);

        Assert.Equal(CloseUpFactor.Ceiling, zero);
        Assert.Equal(CloseUpFactor.Ceiling, negative);
        Assert.Equal(CloseUpFactor.Ceiling, nan);
    }

    [Fact]
    public void Output_never_leaves_floor_ceiling()
    {
        double[] orbits = [double.NegativeInfinity, -1.0, 0.0, 1.0, 20.0, 1e3, 1e6, 1e12, double.PositiveInfinity];
        foreach (var orbit in orbits)
        {
            foreach (var craft in new[] { true, false })
            {
                var factor = CloseUpFactor.Compute(orbit, craft, HomeRadiusMetres);
                Assert.InRange(factor, CloseUpFactor.Floor, CloseUpFactor.Ceiling);
            }
        }
    }

    [Fact]
    public void Far_end_is_two_radii_or_fallback_and_map_orbit_is_k_times_radius_with_floor()
    {
        Assert.Equal(2.0 * HomeRadiusMetres, CloseUpFactor.FarEndMetres(HomeRadiusMetres));
        Assert.Equal(CloseUpFactor.FallbackFarMetres, CloseUpFactor.FarEndMetres(0.0));
        Assert.Equal(CloseUpFactor.FallbackFarMetres, CloseUpFactor.FarEndMetres(-1.0));
        // Tiny body: far end is at least near × 2, not 2 × radius.
        Assert.Equal(CloseUpFactor.NearMetresDefault * 2.0, CloseUpFactor.FarEndMetres(1.0));

        Assert.Equal(2.5 * HomeRadiusMetres, CloseUpFactor.MapOrbitMetres(HomeRadiusMetres));
        Assert.Equal(CloseUpFactor.FallbackFarMetres, CloseUpFactor.MapOrbitMetres(0.0));
        Assert.Equal(CloseUpFactor.NearMetresDefault * 10.0, CloseUpFactor.MapOrbitMetres(5.0));
    }

    [Fact]
    public void Craft_scale_half_is_below_geometric_midpoint()
    {
        var far = CloseUpFactor.FarEndMetres(HomeRadiusMetres);
        var mid = System.Math.Sqrt(CloseUpFactor.NearMetresDefault * far);

        Assert.True(CloseUpFactor.IsCraftScaleHalf(20.0, HomeRadiusMetres));
        Assert.True(CloseUpFactor.IsCraftScaleHalf(mid * 0.5, HomeRadiusMetres));
        Assert.False(CloseUpFactor.IsCraftScaleHalf(mid, HomeRadiusMetres));
        Assert.False(CloseUpFactor.IsCraftScaleHalf(far, HomeRadiusMetres));
    }

    [Fact]
    public void Map_scale_is_near_the_floor()
    {
        Assert.True(CloseUpFactor.IsMapScale(CloseUpFactor.Floor));
        Assert.True(CloseUpFactor.IsMapScale(CloseUpFactor.Floor * 1.5));
        Assert.False(CloseUpFactor.IsMapScale(CloseUpFactor.Ceiling));
        Assert.False(CloseUpFactor.IsMapScale(CloseUpFactor.Floor * 2.0));
    }
}
