// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1696: the flight HUD's continuous readouts are drawn between the last two physics ticks, as the picture is.</summary>
public class FlightHudBlendTests
{
    private static FlightHudSnapshot Earlier() => new()
    {
        RadarAltitudeMetres = 1000.0,
        SeaLevelAltitudeMetres = 1200.0,
        AboveTerrainMetres = 990.0,
        SurfaceSpeedMetresPerSecond = 100.0,
        VerticalSpeedMetresPerSecond = 10.0,
        OrbitalSpeedMetresPerSecond = 2000.0,
        PeriapsisAltitudeMetres = 80_000.0,
        ApoapsisAltitudeMetres = 90_000.0,
        CraftTotalDeltaV = 3000.0,
        ManoeuvreNodeRemainingDeltaV = 50.0,
        BurnRemainingDeltaV = 40.0,
        BurnCountdownSeconds = 10.0,
        Throttle = 0.2,
        BurnActive = true,
        ManoeuvreNodeSelectedIndex = 0,
    };

    private static FlightHudSnapshot Later() => Earlier() with
    {
        RadarAltitudeMetres = 1010.0,
        SeaLevelAltitudeMetres = 1210.0,
        AboveTerrainMetres = 1000.0,
        SurfaceSpeedMetresPerSecond = 110.0,
        VerticalSpeedMetresPerSecond = 12.0,
        OrbitalSpeedMetresPerSecond = 2010.0,
        PeriapsisAltitudeMetres = 81_000.0,
        ApoapsisAltitudeMetres = 91_000.0,
        CraftTotalDeltaV = 2990.0,
        ManoeuvreNodeRemainingDeltaV = 48.0,
        BurnRemainingDeltaV = 38.0,
        BurnCountdownSeconds = 9.0,
        Throttle = 1.0,
    };

    [Fact]
    public void Half_way_is_the_middle_of_the_two_ticks_for_every_moving_readout()
    {
        var mid = FlightHudBlend.Blend(Earlier(), Later(), 0.5);
        Assert.Equal(1005.0, mid.RadarAltitudeMetres, 1e-9);
        Assert.Equal(1205.0, mid.SeaLevelAltitudeMetres, 1e-9);
        Assert.Equal(995.0, mid.AboveTerrainMetres, 1e-9);
        Assert.Equal(105.0, mid.SurfaceSpeedMetresPerSecond, 1e-9);
        Assert.Equal(11.0, mid.VerticalSpeedMetresPerSecond, 1e-9);
        Assert.Equal(2005.0, mid.OrbitalSpeedMetresPerSecond, 1e-9);
        Assert.Equal(80_500.0, mid.PeriapsisAltitudeMetres, 1e-9);
        Assert.Equal(90_500.0, mid.ApoapsisAltitudeMetres!.Value, 1e-9);
        Assert.Equal(2995.0, mid.CraftTotalDeltaV, 1e-9);
        Assert.Equal(49.0, mid.ManoeuvreNodeRemainingDeltaV!.Value, 1e-9);
        Assert.Equal(39.0, mid.BurnRemainingDeltaV!.Value, 1e-9);
        Assert.Equal(9.5, mid.BurnCountdownSeconds!.Value, 1e-9);
    }

    [Fact]
    public void Discrete_values_and_the_attitude_come_from_the_later_tick()
    {
        var later = Later() with { VesselForwardInFrame = new Periapsis.Sim.Math.Vec3(0, 0, 1), Throttle = 0.7 };
        var mid = FlightHudBlend.Blend(Earlier(), later, 0.5);
        Assert.Equal(0.7, mid.Throttle, 1e-12);
        Assert.Equal(later.VesselForwardInFrame, mid.VesselForwardInFrame);
    }

    [Fact]
    public void Alpha_one_or_no_blend_is_the_later_snapshot_exactly()
    {
        Assert.Equal(Later(), FlightHudBlend.Blend(Earlier(), Later(), 1.0));
        Assert.Equal(Later(), FlightHudBlend.Blend(Earlier(), Later(), 1.5));
        Assert.Equal(Later(), FlightHudBlend.Blend(Earlier(), Later(), double.NaN));
        // Alpha outside the interval is clamped to the earlier tick.
        Assert.Equal(1000.0, FlightHudBlend.Blend(Earlier(), Later(), -3.0).RadarAltitudeMetres, 1e-9);
    }

    [Fact]
    public void A_different_readout_is_not_blended()
    {
        // A burn that starts or stops between the ticks, a new node or a new situation: the later tick is shown whole.
        var stopped = Later() with { BurnActive = false };
        Assert.Equal(stopped, FlightHudBlend.Blend(Earlier(), stopped, 0.5));
        var newNode = Later() with { ManoeuvreNodeSelectedIndex = 1 };
        Assert.Equal(newNode, FlightHudBlend.Blend(Earlier(), newNode, 0.5));
        // Earlier() is on the ground (the enum's first value); a tick that is flying is another readout.
        Assert.False(FlightHudBlend.SameReadout(Earlier(), Later() with { Situation = VesselSituation.Flying }));
    }

    [Fact]
    public void A_readout_that_exists_on_one_tick_only_takes_the_later_value()
    {
        var earlier = Earlier() with { ApoapsisAltitudeMetres = null, BurnCountdownSeconds = null };
        var mid = FlightHudBlend.Blend(earlier, Later(), 0.5);
        Assert.Equal(91_000.0, mid.ApoapsisAltitudeMetres!.Value, 1e-9);
        Assert.Equal(9.0, mid.BurnCountdownSeconds!.Value, 1e-9);
        Assert.Null(FlightHudBlend.Blend(Later(), earlier, 0.5).ApoapsisAltitudeMetres);
    }

    [Fact]
    public void The_session_draws_the_readouts_between_the_last_two_ticks()
    {
        var session = FixedTickFlightTests.Session();
        session.InterpolateRender = true;
        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 100; i++)
            session.StepFrame(0.02, 1.0);

        // One tick and half a tick left over (the same frame as the picture's blend test): the state before the frame is the state before its one tick.
        var before = session.BuildFlightHudSnapshot()!.Value;
        var beforeUt = session.UniversalTime;
        Assert.Equal(1, session.StepFrame(0.03, 1.0));
        Assert.Equal(0.5, session.RenderBlendAlpha!.Value, 1e-6);
        var now = session.BuildFlightHudSnapshot()!.Value;
        var blended = session.BuildFlightHudSnapshotBlended()!.Value;

        Assert.Equal((before.RadarAltitudeMetres + now.RadarAltitudeMetres) * 0.5, blended.RadarAltitudeMetres, 1e-6);
        Assert.Equal((before.OrbitalSpeedMetresPerSecond + now.OrbitalSpeedMetresPerSecond) * 0.5, blended.OrbitalSpeedMetresPerSecond, 1e-6);
        Assert.Equal((beforeUt + session.UniversalTime) * 0.5, session.RenderUniversalTime, 1e-9);
        Assert.True(session.RenderUniversalTime < session.UniversalTime);
    }

    [Fact]
    public void Without_interpolation_the_session_draws_the_plain_snapshot()
    {
        var session = FixedTickFlightTests.Session();
        session.StepFrame(0.03, 1.0);
        Assert.Null(session.RenderBlendAlpha);
        Assert.Equal(session.BuildFlightHudSnapshot()!.Value.RadarAltitudeMetres, session.BuildFlightHudSnapshotBlended()!.Value.RadarAltitudeMetres, 1e-9);
        Assert.Equal(session.UniversalTime, session.RenderUniversalTime);
    }
}
