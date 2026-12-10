// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Settings;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Time;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 704: the plane/rocket layout is decided by the launch site, a modifier alone is no refused control, and the warp ladder reaches the install's top rate.</summary>
public sealed class FlightControlsWarp704Tests
{
    // Plan 708 replaced the launch-site/parts layout rule here; see SteeringByType708Tests.
    [Theory]
    [InlineData(false, false, false, false)] // AltGr alone: Ctrl+Alt
    [InlineData(false, true, false, true)]   // Ctrl alone is throttle down
    [InlineData(true, true, true, true)]
    public void A_modifier_chord_is_not_a_throttle_press(bool up, bool down, bool alt, bool expected) =>
        Assert.Equal(expected, ControlRules.RampKeyIsDeliberate(up, down, alt));

    [Fact]
    public void Warp_ladder_reaches_the_top_rate_and_the_session_grants_it_high_up()
    {
        Assert.Equal(100000.0, TimeWarp.Steps[^1]);
        var session = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, altitudeAboveSurface: 700_000, bodiesConfigText: """
            BODY
            {
                id = 2
                name = Homelike
                mu = 3.5316e12
                radius = 600000
                soi = 84159286
                parent = 0
                rotPeriod = 21600
                warpAltitudeLimits = 0 30000 30000 60000 120000 240000 480000 600000
            }
            """);
        Assert.Equal(100000.0, session.ClampWarpRate(100000.0));
        Assert.Equal(10000.0, session.ClampWarpRate(10000.0));
    }
}
