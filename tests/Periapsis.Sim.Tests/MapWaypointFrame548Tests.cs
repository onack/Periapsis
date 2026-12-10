// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 548: the camera distance that frames survey waypoints in the tracking station shows the farthest one inside the field of view.</summary>
public sealed class MapWaypointFrame548Tests
{
    private static readonly double HalfFov = 30.0 * System.Math.PI / 180.0;

    [Theory]
    [InlineData(0.02)]
    [InlineData(0.3)]
    [InlineData(1.0)]
    public void The_farthest_site_appears_inside_the_field_of_view_and_in_front_of_the_horizon(double spread)
    {
        var d = MapCameraRules.WaypointFrameRadii(spread, HalfFov, 1.12);
        var seenAngle = System.Math.Atan2(System.Math.Sin(spread), d - System.Math.Cos(spread));
        Assert.True(seenAngle <= HalfFov * MapCameraRules.WaypointFrameFillFraction + 1e-9, $"seen at {seenAngle} rad");
        Assert.True(d * System.Math.Cos(spread) > 1.0, "the site is on the near side of the globe");
    }

    [Fact]
    public void A_single_site_is_framed_at_the_nearest_distance_and_the_distance_grows_with_the_spread_and_stops_at_the_farthest()
    {
        Assert.Equal(1.12, MapCameraRules.WaypointFrameRadii(0.0, HalfFov, 1.12), 1e-9);
        Assert.True(MapCameraRules.WaypointFrameRadii(0.5, HalfFov, 1.12) > MapCameraRules.WaypointFrameRadii(0.2, HalfFov, 1.12));
        Assert.Equal(MapCameraRules.WaypointFrameFarthestRadii, MapCameraRules.WaypointFrameRadii(3.0, HalfFov, 1.12), 1e-9);
    }
}
