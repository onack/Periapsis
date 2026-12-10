// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1536: where the first-person room's navball prop draws its marker symbols.</summary>
public class IvaNavballRulesTests
{
    private const double Tol = 1e-9;

    private static NavReferenceFrame Frame(Vec3? target = null, Vec3? node = null)
    {
        var f = NavReference.Compute(new Vec3(7e6, 0, 0), new Vec3(0, 7500, 0), Quat.Identity, FlightViewMode.Orbit);
        return f with { TargetDirection = target, ManoeuvreDirection = node };
    }

    private static NavballPose.NavballOrientation Nose(NavReferenceFrame frame, Vec3 noseWorld, Vec3 upWorld)
    {
        var f = NavReference.ToFrameLocal(noseWorld, frame.Right, frame.Up, frame.Forward);
        var u = NavReference.ToFrameLocal(upWorld, frame.Right, frame.Up, frame.Forward);
        Assert.True(NavballPose.TryOrientation(f, u, out var o));
        return o;
    }

    private static IvaNavballRules.Placement Of(IvaNavballRules.Marker marker, NavReferenceFrame frame, NavballPose.NavballOrientation o) =>
        IvaNavballRules.Place(o, frame).Single(p => p.Marker == marker);

    [Fact]
    public void Every_marker_is_placed_once_in_a_fixed_order()
    {
        var frame = Frame();
        var o = Nose(frame, frame.Prograde, frame.RadialOut);
        var places = IvaNavballRules.Place(o, frame);
        Assert.Equal(IvaNavballRules.All.ToArray(), places.Select(p => p.Marker).ToArray());
        Assert.Equal(9, places.Count);
    }

    [Fact]
    public void Prograde_under_the_nose_is_shown_and_retrograde_behind_is_not()
    {
        var frame = Frame();
        var o = Nose(frame, frame.Prograde, frame.RadialOut);
        var prograde = Of(IvaNavballRules.Marker.Prograde, frame, o);
        Assert.True(prograde.Shown);
        Assert.True(System.Math.Abs(prograde.Display.Z - 1.0) < Tol);
        var retrograde = Of(IvaNavballRules.Marker.Retrograde, frame, o);
        Assert.False(retrograde.Shown);
        Assert.True(retrograde.Display.Z < 0.0);
    }

    [Fact]
    public void Placement_is_the_flight_navballs_own()
    {
        var frame = Frame();
        var o = Nose(frame, frame.Prograde, frame.RadialOut);
        foreach (var place in IvaNavballRules.Place(o, frame).Where(p => IvaNavballRules.DirectionOf(frame, p.Marker) is not null))
        {
            var expected = NavballPose.MarkerDirection(o, frame, IvaNavballRules.DirectionOf(frame, place.Marker)!.Value);
            Assert.True((expected - place.Display).Magnitude < Tol, place.Marker.ToString());
        }
    }

    [Fact]
    public void Display_directions_are_unit_vectors()
    {
        var frame = Frame(new Vec3(0.3, 0.2, 0.9).Normalized, new Vec3(-0.5, 0.5, 0.1).Normalized);
        var o = Nose(frame, new Vec3(0.2, 0.9, 0.1).Normalized, frame.RadialOut);
        foreach (var place in IvaNavballRules.Place(o, frame).Where(p => p.Shown))
            Assert.True(System.Math.Abs(place.Display.Magnitude - 1.0) < Tol, place.Marker.ToString());

        AssertAMarkerStaysClearOfTheBallAndSmallerThanIt();
    }

    [Fact]
    public void Target_and_manoeuvre_markers_wait_for_a_target_and_a_node()
    {
        var bare = Frame();
        var o = Nose(bare, bare.Prograde, bare.RadialOut);
        Assert.False(Of(IvaNavballRules.Marker.Target, bare, o).Shown);
        Assert.False(Of(IvaNavballRules.Marker.AntiTarget, bare, o).Shown);
        Assert.False(Of(IvaNavballRules.Marker.Manoeuvre, bare, o).Shown);

        // A target dead ahead and a node dead behind: the target pair splits front and back, the node is hidden behind.
        var framed = Frame(bare.Prograde, -bare.Prograde);
        Assert.True(Of(IvaNavballRules.Marker.Target, framed, o).Shown);
        Assert.False(Of(IvaNavballRules.Marker.AntiTarget, framed, o).Shown);
        Assert.False(Of(IvaNavballRules.Marker.Manoeuvre, framed, o).Shown);
        var node = Frame(null, bare.Prograde);
        Assert.True(Of(IvaNavballRules.Marker.Manoeuvre, node, o).Shown);

        AssertDirectionOfAMissingTargetOrNodeIsNull();
    }

    [Fact]
    public void Anti_target_is_the_opposite_of_the_target_and_normals_are_opposite()
    {
        var target = new Vec3(0.1, 0.3, 0.9).Normalized;
        var frame = Frame(target);
        var o = Nose(frame, frame.Prograde, frame.RadialOut);
        var t = Of(IvaNavballRules.Marker.Target, frame, o).Display;
        var a = Of(IvaNavballRules.Marker.AntiTarget, frame, o).Display;
        Assert.True((t + a).Magnitude < Tol);
        var n = Of(IvaNavballRules.Marker.Normal, frame, o).Display;
        var an = Of(IvaNavballRules.Marker.AntiNormal, frame, o).Display;
        Assert.True((n + an).Magnitude < Tol);
    }

    // Marker placement constants (called from the unit-length test).
    private static void AssertAMarkerStaysClearOfTheBallAndSmallerThanIt()
    {
        Assert.InRange(IvaNavballRules.MarkerSideOfRadius, 0.2, 0.8);
        Assert.InRange(IvaNavballRules.MarkerLiftOfRadius, 0.005, 0.1);
    }

    // A missing target or node has no direction (called from the target-marker test).
    private static void AssertDirectionOfAMissingTargetOrNodeIsNull()
    {
        var frame = Frame();
        Assert.Null(IvaNavballRules.DirectionOf(frame, IvaNavballRules.Marker.Target));
        Assert.Null(IvaNavballRules.DirectionOf(frame, IvaNavballRules.Marker.AntiTarget));
        Assert.Null(IvaNavballRules.DirectionOf(frame, IvaNavballRules.Marker.Manoeuvre));
        Assert.NotNull(IvaNavballRules.DirectionOf(frame, IvaNavballRules.Marker.Prograde));
    }
}
