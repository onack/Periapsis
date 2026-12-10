// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2247: a rope that joins the controlled craft to another vessel keeps both in physics while it holds. These are the pure rules behind that
/// (which links count, which vessels they join); the session's use of them is measured by <c>-harness kas-cable</c>.
/// </summary>
public class VesselLinkKeepPhysicsTests
{
    private static VesselLink Rope(string a, string? b) =>
        new(a, b, Vec3.Zero, new VesselTether(TetherKind.Rope, 4.19));

    [Fact]
    public void A_rope_between_two_vessels_joins_each_of_them()
    {
        var links = new List<VesselLink> { Rope("controlled", "port") };

        Assert.True(DemoFreePlaySession.VesselLinkJoinsAnyVessel(links, "controlled"));
        Assert.True(DemoFreePlaySession.VesselLinkJoinsAnyVessel(links, "port"));
    }

    [Fact]
    public void An_anchored_link_is_no_vessel_link()
    {
        var links = new List<VesselLink> { Rope("controlled", null) };

        Assert.False(DemoFreePlaySession.VesselLinkJoinsAnyVessel(links, "controlled"));
        Assert.False(DemoFreePlaySession.VesselLinkJoinsAnyVessel(links, "port"));
    }

    [Fact]
    public void No_links_join_no_vessel()
    {
        Assert.False(DemoFreePlaySession.VesselLinkJoinsAnyVessel(new List<VesselLink>(), "controlled"));
        Assert.False(DemoFreePlaySession.VesselLinkJoins(new List<VesselLink>(), "controlled", "port"));
    }

    [Fact]
    public void A_vessel_with_no_id_joins_nothing()
    {
        var links = new List<VesselLink> { Rope("", "port"), Rope("controlled", "") };

        Assert.False(DemoFreePlaySession.VesselLinkJoinsAnyVessel(links, null));
        Assert.False(DemoFreePlaySession.VesselLinkJoinsAnyVessel(links, ""));
        Assert.False(DemoFreePlaySession.VesselLinkJoins(links, null, "port"));
        Assert.False(DemoFreePlaySession.VesselLinkJoins(links, "controlled", ""));
    }

    [Fact]
    public void A_pair_is_joined_in_either_order_and_no_third_vessel_is()
    {
        var links = new List<VesselLink> { Rope("controlled", "port") };

        Assert.True(DemoFreePlaySession.VesselLinkJoins(links, "controlled", "port"));
        Assert.True(DemoFreePlaySession.VesselLinkJoins(links, "port", "controlled"));
        Assert.False(DemoFreePlaySession.VesselLinkJoins(links, "controlled", "other"));
        Assert.False(DemoFreePlaySession.VesselLinkJoins(links, "port", "other"));
    }

    [Fact]
    public void A_neighbour_on_an_anchored_link_is_not_joined_to_the_controlled_craft()
    {
        var links = new List<VesselLink> { Rope("port", null), Rope("controlled", "other") };

        Assert.False(DemoFreePlaySession.VesselLinkJoins(links, "controlled", "port"));
        Assert.True(DemoFreePlaySession.VesselLinkJoinsAnyVessel(links, "controlled"));
    }
}
