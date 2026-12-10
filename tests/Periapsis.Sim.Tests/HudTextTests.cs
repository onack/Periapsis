// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Hand-value cases for the shared HUD text rules (plan 266).</summary>
public class HudTextTests
{
    [Theory]
    [InlineData(99_999.6, "100.0 km")]
    [InlineData(99_999.4, "99,999 m")]
    [InlineData(1_400_000.0, "1,400.0 km")]
    [InlineData(250.0, "250 m")]
    public void ApsisMarkers_UseOneUnitRule_ForBothApoapsisAndPeriapsis(double altitude, string expected)
    {
        Assert.Equal("Pe " + expected, OrbitLines.MarkerLabel(OrbitMarkerKind.Periapsis, altitude));
        Assert.Equal("Ap " + expected, OrbitLines.MarkerLabel(OrbitMarkerKind.Apoapsis, altitude));
    }

    [Fact]
    public void Speed_formatting()
    {
        Assert.Equal("1,850 m/s", HudText.FormatSpeed(1850));
        Assert.Equal("264 m/s", HudText.FormatSpeed(264.4));
        Assert.Equal("12.3 m/s", HudText.FormatSpeed(12.34));
        Assert.Equal("-5.0 m/s", HudText.FormatSpeed(-5.0));
        Assert.Equal("1,234,568 m/s", HudText.FormatSpeed(1234567.8));

        Assert.Equal("12,345 m", HudText.FormatDistance(12345.4));
        Assert.Equal("100.0 km", HudText.FormatDistance(100000));
        Assert.Equal("100.0 km", HudText.FormatDistance(99999.6));
        Assert.Equal("99,999 m", HudText.FormatDistance(99999.4));
        Assert.Equal("-100.0 km", HudText.FormatDistance(-99999.9));
        Assert.Equal("1,234.6 km", HudText.FormatDistance(1234567));
    }

    [Fact]
    public void Duration_by_hand()
    {
        Assert.Equal("0.0s", HudText.FormatDuration(-3));
        Assert.Equal("12.3s", HudText.FormatDuration(12.34));
        Assert.Equal("59.9s", HudText.FormatDuration(59.9));
        Assert.Equal("1m 00s", HudText.FormatDuration(60));
        Assert.Equal("2m 05s", HudText.FormatDuration(125.5));
        Assert.Equal("10m 03s", HudText.FormatDuration(603));
        Assert.Equal("21d 3h", HudText.FormatDuration(7775 * 60)); // plan 1678: was "7775:00.0"
    }

    [Fact]
    public void Situation_line()
    {
        Assert.Equal("Landed", HudText.SituationLine(VesselSituation.Landed, null));
        Assert.Equal("Landed, Grasslands", HudText.SituationLine(VesselSituation.Landed, "Grasslands"));
        Assert.Equal("Flying over Shores", HudText.SituationLine(VesselSituation.Flying, "Shores"));
        Assert.Equal("Sub-orbital", HudText.SituationLine(VesselSituation.SubOrbital, ""));
        Assert.Equal("Orbiting over Ocean", HudText.SituationLine(VesselSituation.Orbiting, "Ocean"));
        Assert.Equal("Escaping", HudText.SituationLine(VesselSituation.Escaping, null));

        // Ground cases and the biome fallback.
        Assert.Equal("Landed, Grasslands", HudText.SituationLine(new FlightHudSnapshot { ScienceSituationNow = Periapsis.Sim.Science.ScienceSituation.Landed, BiomeDisplayName = "Grasslands" }));
        Assert.Equal("Splashed, Water", HudText.SituationLine(new FlightHudSnapshot { ScienceSituationNow = Periapsis.Sim.Science.ScienceSituation.Splashed, BiomeDisplayName = "Water" }));
        Assert.Equal("Orbiting over Ocean", HudText.SituationLine(new FlightHudSnapshot { Situation = VesselSituation.Orbiting, BiomeDisplayName = "Ocean" }));
    }

    // Plan 600: the line is built from the science classifier's result; the thresholds are the home body's (atmosphere 70 km, flying 18 km, space 250 km)
    // and an airless moon's (space 60 km), the values docs/33 section 5 lists.
    [Theory]
    [InlineData(5_000.0, 70_000.0, 18_000.0, 250_000.0, "Home", "Mountains", "Flying low over Mountains")]
    [InlineData(30_000.0, 70_000.0, 18_000.0, 250_000.0, "Home", "Mountains", "Flying high over Mountains")]
    [InlineData(100_000.0, 70_000.0, 18_000.0, 250_000.0, "Home", "Oceans", "In space low over Oceans")]
    [InlineData(100_000.0, 70_000.0, 18_000.0, 250_000.0, "Home", null, "In space low over Home")]
    [InlineData(400_000.0, 70_000.0, 18_000.0, 250_000.0, "Home", "Oceans", "In space high over Home")]
    [InlineData(10_000.0, 0.0, 0.0, 60_000.0, "Moon", "Highlands", "In space low over Highlands")]
    [InlineData(80_000.0, 0.0, 0.0, 60_000.0, "Moon", "Highlands", "In space high over Moon")]
    public void Situation_line_follows_the_science_classifier(double altitude, double atmosphereTop, double flying, double space,
        string body, string? biome, string expected)
    {
        var input = new Periapsis.Sim.Science.ScienceSituationInput(altitude, false, false, atmosphereTop, flying, space);
        var snapshot = new FlightHudSnapshot
        {
            ScienceSituationNow = Periapsis.Sim.Science.ScienceSituations.Classify(input),
            BodyName = body,
            BiomeDisplayName = biome,
        };
        Assert.Equal(expected, HudText.SituationLine(snapshot));
    }

    [Fact]
    public void Mode_names_tags_captions_and_speed_for_mode_picks_the_frame()
    {
        Assert.Equal("surface", HudText.ModeNameForDisplay(FlightViewMode.Surface));
        Assert.Equal("rover", HudText.ModeNameForDisplay(FlightViewMode.Rover));
        Assert.Equal("target", HudText.ModeNameForDisplay(FlightViewMode.Docking));
        Assert.Equal("orbit", HudText.ModeNameForDisplay(FlightViewMode.Orbit));
        Assert.Equal("srf", HudText.SpeedTag(FlightViewMode.Rover));
        Assert.Equal("tgt", HudText.SpeedTag(FlightViewMode.Docking));
        Assert.Equal("obt", HudText.SpeedTag(FlightViewMode.Orbit));
        Assert.Equal("SURFACE VELOCITY", HudText.SpeedCaption(FlightViewMode.Surface));
        Assert.Equal("ORBITAL VELOCITY", HudText.SpeedCaption(FlightViewMode.Orbit));

        var s = new FlightHudSnapshot
        {
            SurfaceSpeedMetresPerSecond = 100, OrbitalSpeedMetresPerSecond = 2200, TargetRelativeSpeedMetresPerSecond = 3.5,
            EffectiveViewMode = FlightViewMode.Surface,
        };
        Assert.Equal(100, HudText.SpeedForMode(s));
        Assert.Equal("v 100.0 srf", HudText.SpeedLine(s));
        Assert.Equal(2200, HudText.SpeedForMode(s with { EffectiveViewMode = FlightViewMode.Orbit }));
        Assert.Equal(3.5, HudText.SpeedForMode(s with { EffectiveViewMode = FlightViewMode.Docking }));
        Assert.Equal(2200, HudText.SpeedForMode(s with { EffectiveViewMode = FlightViewMode.Docking, TargetRelativeSpeedMetresPerSecond = null }));
    }

    [Fact]
    public void Altitude_line_shows_both_only_when_they_differ()
    {
        var s = new FlightHudSnapshot { RadarAltitudeMetres = 120.4, SeaLevelAltitudeMetres = 133.2 };
        Assert.Equal("alt 120 m  asl 133 m", HudText.AltitudeLine(s));
        Assert.Equal("alt 13.71 m", HudText.AltitudeLine(new FlightHudSnapshot { RadarAltitudeMetres = 13.5, SeaLevelAltitudeMetres = 13.71 }));
    }

    [Fact]
    public void Hold_button_states()
    {
        var s = new FlightHudSnapshot { StabilityAssistEnabled = true, DirectionalHoldAvailable = true, ActiveHoldMode = StabilityHoldMode.Prograde };
        Assert.Equal(HudText.HoldButtonState.Active, HudText.HoldButton(StabilityHoldMode.Prograde, s));
        Assert.Equal(HudText.HoldButtonState.Idle, HudText.HoldButton(StabilityHoldMode.Normal, s));
        Assert.Equal(HudText.HoldButtonState.Idle, HudText.HoldButton(StabilityHoldMode.Current, s));
        Assert.Equal(HudText.HoldButtonState.Unavailable, HudText.HoldButton(StabilityHoldMode.Target, s));
        Assert.Equal(HudText.HoldButtonState.Unavailable, HudText.HoldButton(StabilityHoldMode.Manoeuvre, s));
        Assert.Equal(HudText.HoldButtonState.Idle, HudText.HoldButton(StabilityHoldMode.Target, s with { TargetDistanceMetres = 50 }));
        Assert.Equal(HudText.HoldButtonState.Idle, HudText.HoldButton(StabilityHoldMode.Manoeuvre, s with { ManoeuvreNodeCount = 1 }));
        Assert.Equal(HudText.HoldButtonState.Greyed, HudText.HoldButton(StabilityHoldMode.Normal, s with { DirectionalHoldAvailable = false }));
        Assert.Equal(HudText.HoldButtonState.Greyed, HudText.HoldButton(StabilityHoldMode.Normal, s with { StabilityAssistEnabled = false }));
        Assert.Equal(HudText.HoldButtonState.Active, HudText.HoldButton(StabilityHoldMode.Prograde, s with { StabilityAssistEnabled = false }));
    }
}
