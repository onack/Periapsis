// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1698: the map's focus on a manoeuvre node or a point of an orbit line, the pure rules behind it.</summary>
public class MapFocusModelTests
{
    private const double Epsilon = 1e-6;

    private static bool Near(Vec3 a, Vec3 b, double epsilon = Epsilon) => (a - b).Magnitude < epsilon;

    [Fact]
    public void Point_offset_round_trips_through_the_attractor_centre()
    {
        var centre = new Vec3(1.5e11, -2.0e10, 3.0e9);
        var absolute = new Vec3(1.5e11 + 7.0e6, -2.0e10 + 1.0e5, 3.0e9 - 4.0e4);

        var offset = MapFocusModel.OffsetFromAttractor(absolute, centre);
        var point = new MapFocusPoint(3, offset, 100.0);

        Assert.True(Near(MapFocusModel.PointOrigin(point, centre), absolute, 1e-3));

        // A point on a moon's orbit line: when the moon moves, the focus moves by the same amount, so the point stays on the line.
        var before = new Vec3(4.0e8, 1.0e7, 0.0);
        var after = new Vec3(4.0e8 + 9.0e5, 1.0e7 - 2.0e5, 3.0e4);
        var moonPoint = new MapFocusPoint(7, new Vec3(1.2e5, -3.4e4, 5.0e2), 50.0);
        Assert.True(Near(MapFocusModel.PointOrigin(moonPoint, after) - MapFocusModel.PointOrigin(moonPoint, before), after - before));
    }

    [Fact]
    public void Absolute_adds_the_set_origin_to_a_relative_point()
    {
        var setOrigin = new Vec3(10.0, -20.0, 30.0);
        var relative = new Vec3(1.0, 2.0, -3.0);

        Assert.True(Near(MapFocusModel.Absolute(setOrigin, relative), new Vec3(11.0, -18.0, 27.0)));
    }

    [Theory]
    [InlineData(-1, 3, false)]
    [InlineData(0, 3, true)]
    [InlineData(3, 3, false)]
    [InlineData(0, 0, false)]
    public void Node_focus_holds_only_while_a_node_is_selected(int selected, int count, bool expected)
    {
        Assert.Equal(expected, MapFocusModel.NodeFocusHolds(selected, count));
    }

    [Theory]
    [InlineData(3, 2, true)]
    [InlineData(3, 3, false)]
    [InlineData(0, 0, false)]
    public void Removing_a_node_drops_the_node_focus(int previous, int current, bool expected)
    {
        Assert.Equal(expected, MapFocusModel.FocusLostToRemoval(previous, current));
    }

    [Fact]
    public void Node_origin_is_the_marker_of_that_node_made_inertial()
    {
        var setOrigin = new Vec3(5.0e9, 0.0, -1.0e9);
        var markers = new List<ManoeuvreNodeMarker>
        {
            new(0, false, new Vec3(100.0, 0.0, 0.0), null, 1.0),
            new(1, true, new Vec3(0.0, 250.0, -40.0), null, 2.0),
        };

        Assert.True(MapFocusModel.TryNodeOrigin(markers, 1, setOrigin, out var origin));
        Assert.True(Near(origin, new Vec3(5.0e9, 250.0, -1.0e9 - 40.0)));

        // A node the set does not draw is refused.
        var drawn = new List<ManoeuvreNodeMarker> { new(0, true, new Vec3(1.0, 2.0, 3.0), null, 1.0) };
        Assert.False(MapFocusModel.TryNodeOrigin(drawn, 4, Vec3.Zero, out _));
        Assert.False(MapFocusModel.TryNodeOrigin(new List<ManoeuvreNodeMarker>(), 0, Vec3.Zero, out _));

        // The node is retimed: its marker moves along the planned orbit and the set is rebuilt about the new origin. The absolute point stays where the node is.
        var nodeAbsolute = new Vec3(3.0e8, -4.0e7, 2.0e6);
        var oldOrigin = new Vec3(3.0e8 - 100.0, -4.0e7 + 20.0, 2.0e6);
        var oldMarkers = new List<ManoeuvreNodeMarker> { new(0, true, nodeAbsolute - oldOrigin, null, 1.0) };
        Assert.True(MapFocusModel.TryNodeOrigin(oldMarkers, 0, oldOrigin, out var before));
        var newMarkers = new List<ManoeuvreNodeMarker> { new(0, true, Vec3.Zero, null, 1.0) };
        Assert.True(MapFocusModel.TryNodeOrigin(newMarkers, 0, before, out var after));
        Assert.True(Near(before, nodeAbsolute, 1e-3));
        Assert.True(Near(after, before, 1e-3));
    }

}
