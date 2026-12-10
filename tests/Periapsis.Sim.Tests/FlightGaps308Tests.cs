// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 308: the focus cycle, zoom keys and double-click pick (<see cref="MapCameraRules"/>) and the orbit, thrust and attitude readout texts (<see cref="HudText"/>).</summary>
public class FlightGaps308Tests
{
    private static readonly int[] Bodies = { 0, 1, 5 };

    [Fact]
    public void CycleFocus_WalksBodiesThenCraftThenNone_AndWraps()
    {
        // 3 bodies, 2 craft: slots body0 body1 body5 craft0 craft1 none.
        var f = MapCameraRules.CameraFocus.None;
        var seen = new List<MapCameraRules.CameraFocus>();
        for (var i = 0; i < 6; i++)
        {
            f = MapCameraRules.CycleFocus(f, +1, Bodies, 2);
            seen.Add(f);
        }
        Assert.Equal(MapCameraRules.CameraFocus.OnBody(0), seen[0]);
        Assert.Equal(MapCameraRules.CameraFocus.OnBody(1), seen[1]);
        Assert.Equal(MapCameraRules.CameraFocus.OnBody(5), seen[2]);
        Assert.Equal(MapCameraRules.CameraFocus.OnCraft(0), seen[3]);
        Assert.Equal(MapCameraRules.CameraFocus.OnCraft(1), seen[4]);
        Assert.Equal(MapCameraRules.CameraFocus.None, seen[5]);
        Assert.Equal(MapCameraRules.CameraFocus.OnBody(0), MapCameraRules.CycleFocus(f, +1, Bodies, 2));
    }

    [Fact]
    public void CycleFocus_BackwardFromCraftZero_LandsOnLastBody()
    {
        Assert.Equal(MapCameraRules.CameraFocus.OnBody(5), MapCameraRules.CycleFocus(MapCameraRules.CameraFocus.OnCraft(0), -1, Bodies, 2));
        Assert.Equal(MapCameraRules.CameraFocus.None, MapCameraRules.CycleFocus(MapCameraRules.CameraFocus.OnBody(0), -1, Bodies, 2));
        // Body 9 is not in the list: it is the none slot, so the next forward step is the first body.
        Assert.Equal(MapCameraRules.CameraFocus.OnBody(0), MapCameraRules.CycleFocus(MapCameraRules.CameraFocus.OnBody(9), +1, Bodies, 2));
    }

    [Fact]
    public void KeyboardZoom_CraftFullRate_BodySlowsUnderFiveDisplayUnits()
    {
        // 2.5 per second at 16 ms: 1 + 1 * 2.5 * 0.016 = 1.04 (out); in is 0.96.
        Assert.Equal(1.04, MapCameraRules.KeyboardZoomMultiplier(+1, 0.016, true, 1.0), 9);
        Assert.Equal(0.96, MapCameraRules.KeyboardZoomMultiplier(-1, 0.016, true, 1.0), 9);
        // A body at 2 display units runs at 2/5 of the rate: 1 - 2.5 * 0.016 * 0.4 = 0.984.
        Assert.Equal(0.984, MapCameraRules.KeyboardZoomMultiplier(-1, 0.016, false, 2.0), 9);
        // Far away the rate is capped at 1.
        Assert.Equal(0.96, MapCameraRules.KeyboardZoomMultiplier(-1, 0.016, false, 50.0), 9);
        Assert.Equal(1.0, MapCameraRules.KeyboardZoomMultiplier(0, 0.016, true, 1.0), 9);
    }

    [Fact]
    public void NearestFocusCandidate_PicksTheNearestWithinTolerance()
    {
        var c = new[]
        {
            new MapCameraRules.FocusCandidate(-1, 0, 100, 100),
            new MapCameraRules.FocusCandidate(0, -1, 130, 100),
            new MapCameraRules.FocusCandidate(-1, 5, 500, 500),
        };
        // Click at (120, 100): the craft is 10 px away, the body 20 px.
        Assert.Equal(0, MapCameraRules.NearestFocusCandidate(c, 120, 100, 40)!.Value.VesselIndex);
        // Click at (105, 100): the body is 5 px away, the craft 25.
        Assert.Equal(0, MapCameraRules.NearestFocusCandidate(c, 105, 100, 40)!.Value.BodyId);
        // 41 px from everything: nothing; exactly 40 px counts.
        Assert.Null(MapCameraRules.NearestFocusCandidate(c, 100, 141, 40));
        Assert.NotNull(MapCameraRules.NearestFocusCandidate(c, 100, 140, 40));
        Assert.Equal(5, MapCameraRules.NearestFocusCandidate(c, 480, 480, 40)!.Value.BodyId);
    }

    [Fact]
    public void Readouts_TextsFromASnapshot()
    {
        var orbit = new FlightHudSnapshot { ApoapsisAltitudeMetres = 123456.7, PeriapsisAltitudeMetres = 80.4, ThrustToWeightRatio = 1.4249, HeadingDegrees = 89.6, PitchDegrees = 12.2, RollDegrees = 3.6 };
        Assert.Equal("123.5 km", HudText.ApoapsisValue(orbit));
        Assert.Equal("80 m", HudText.PeriapsisValue(orbit));
        Assert.Equal("Ap 123457 m  Pe 80 m", HudText.ApsisLine(orbit));
        Assert.Equal("1.42", HudText.TwrValue(orbit));
        Assert.Equal("TWR 1.42", HudText.TwrLine(orbit));
        Assert.Equal("h 90\u00b0  p 12\u00b0  r 4\u00b0", HudText.AttitudeLine(orbit));

        var escaping = new FlightHudSnapshot { Escaping = true, ApoapsisAltitudeMetres = null, PeriapsisAltitudeMetres = 250000 };
        Assert.Equal("escape", HudText.ApoapsisValue(escaping));
        Assert.Equal("Ap escape  Pe 250000 m", HudText.ApsisLine(escaping));

        var none = new FlightHudSnapshot { Escaping = false, ApoapsisAltitudeMetres = null };
        Assert.Equal("\u2014", HudText.ApoapsisValue(none));
        Assert.Equal("", HudText.ApsisLine(none));
    }

    [Fact]
    public void AngleValue_NeverReadsNegativeZero()
    {
        Assert.Equal("0°", HudText.AngleValue(-1.27e-14));
        Assert.Equal("0°", HudText.AngleValue(-0.49));
        Assert.Equal("-1°", HudText.AngleValue(-0.51));
        Assert.Equal("360°", HudText.AngleValue(359.6));
    }

    [Fact]
    public void TotalDeltaV_TextsAndEmptyCase()
    {
        Assert.Equal("3421 m/s", HudText.TotalDeltaVValue(3420.6));
        Assert.Equal("12.3 km/s", HudText.TotalDeltaVValue(12345));
        Assert.Equal("\u2014", HudText.TotalDeltaVValue(0));
        Assert.Equal("\u03a3 3421 m/s", HudText.TotalDeltaVLine(3420.6));
        Assert.Equal("", HudText.TotalDeltaVLine(0));
    }
}
