// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

public class FlightHudSnapshotTests
{
    [Fact]
    public void Snapshot_on_pad_is_valid()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        var snapshot = session.BuildFlightHudSnapshot();

        Assert.NotNull(snapshot);
        var s = snapshot.Value;

        Assert.False(double.IsNaN(s.RadarAltitudeMetres));
        Assert.False(double.IsNaN(s.SeaLevelAltitudeMetres));
        Assert.False(double.IsInfinity(s.RadarAltitudeMetres));
        Assert.False(double.IsInfinity(s.SeaLevelAltitudeMetres));
        Assert.True(s.RadarAltitudeMetres >= 0, "Radar altitude should be non-negative");
        Assert.True(s.SeaLevelAltitudeMetres >= 0, "Sea-level altitude should be non-negative");

        Assert.False(double.IsNaN(s.SurfaceSpeedMetresPerSecond));
        Assert.False(double.IsNaN(s.OrbitalSpeedMetresPerSecond));
        Assert.False(double.IsInfinity(s.SurfaceSpeedMetresPerSecond));
        Assert.False(double.IsInfinity(s.OrbitalSpeedMetresPerSecond));

        Assert.False(double.IsNaN(s.HeadingDegrees));
        Assert.False(double.IsNaN(s.PitchDegrees));
        Assert.False(double.IsNaN(s.RollDegrees));
        Assert.False(double.IsInfinity(s.HeadingDegrees));
        Assert.False(double.IsInfinity(s.PitchDegrees));
        Assert.False(double.IsInfinity(s.RollDegrees));

        Assert.False(double.IsNaN(s.Throttle));
        Assert.False(double.IsNaN(s.ThrustToWeightRatio));
        Assert.False(double.IsInfinity(s.ThrustToWeightRatio));

        Assert.False(double.IsNaN(s.PeriapsisAltitudeMetres));
        Assert.False(double.IsInfinity(s.PeriapsisAltitudeMetres));

        Assert.False(double.IsNaN(s.CurrentStageFuelFraction));
        Assert.False(double.IsInfinity(s.CurrentStageFuelFraction));
        Assert.True(s.CurrentStageFuelFraction >= 0 && s.CurrentStageFuelFraction <= 1, "Fuel fraction should be in [0, 1]");
    }

    [Fact]
    public void Snapshot_in_orbit_has_finite_apoapsis_and_periapsis()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2, altitudeAboveSurface: 200_000);
        var snapshot = session.BuildFlightHudSnapshot();

        Assert.NotNull(snapshot);
        var s = snapshot.Value;

        // In a stable circular orbit, should not be escaping.
        Assert.False(s.Escaping);
        Assert.NotNull(s.ApoapsisAltitudeMetres);
        Assert.False(double.IsNaN(s.ApoapsisAltitudeMetres.Value));
        Assert.False(double.IsInfinity(s.ApoapsisAltitudeMetres.Value));

        Assert.False(double.IsNaN(s.PeriapsisAltitudeMetres));
        Assert.False(double.IsInfinity(s.PeriapsisAltitudeMetres));

        // In a circular orbit, Ap and Pe should be approximately equal.
        Assert.True(System.Math.Abs(s.ApoapsisAltitudeMetres.Value - s.PeriapsisAltitudeMetres) < 1000,
            "Circular orbit should have Ap ≈ Pe");

        // Orbital speed should be positive.
        Assert.True(s.OrbitalSpeedMetresPerSecond > 0, "Orbital speed should be positive");
    }

    [Fact]
    public void Snapshot_orbital_speed_matches_velocity_magnitude()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2, altitudeAboveSurface: 200_000);
        session.TryGetPrimaryRelativeState(out var state, out _);
        var snapshot = session.BuildFlightHudSnapshot();

        Assert.NotNull(snapshot);
        var s = snapshot.Value;
        var expectedOrbitalSpeed = state.Velocity.Magnitude;
        Assert.Equal(expectedOrbitalSpeed, s.OrbitalSpeedMetresPerSecond, precision: 6);
    }

    [Fact]
    public void Snapshot_returns_null_when_no_primary_vessel()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);

        // Remove all vessels to simulate no primary vessel.
        while (session.World.Vessels.Count > 0)
        {
            session.World.RemoveVessel(session.World.Vessels.Count - 1);
        }

        var snapshot = session.BuildFlightHudSnapshot();
        Assert.Null(snapshot);
    }

    [Fact]
    public void Snapshot_probe_fallback_has_zero_stage_blocks()
    {
        // Create a session with suppressProbeFallback=false so a probe fallback is spawned.
        var session = TestCraftHelper.CreateSession(bodyId: 2, altitudeAboveSurface: 200_000);

        // If the session has a probe fallback (no craft), it will have no stages.
        // The test craft helper creates a real craft, so we manually create a probe-fallback session.
        var cat = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        var probeFallback = Periapsis.Sim.Presentation.DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: null, // No craft = probe fallback
            externalPartCatalogue: cat,
            externalResourceDensities: densities,
            suppressProbeFallback: false);

        var snapshot = probeFallback.BuildFlightHudSnapshot();
        Assert.NotNull(snapshot);
        var s = snapshot.Value;
        Assert.Equal(0, s.RemainingStageBlockCount);
    }

    [Fact]
    public void Snapshot_surface_and_orbit_frames_have_expected_markers()
    {
        // Surface frame: up is radial-out.
        var surface = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        surface.SetViewMode(FlightViewMode.Surface);
        var surfaceSnapshot = surface.BuildFlightHudSnapshot();
        Assert.NotNull(surfaceSnapshot);
        Assert.Equal(FlightViewMode.Surface, surfaceSnapshot!.Value.EffectiveViewMode);
        Assert.False(double.IsNaN(surfaceSnapshot.Value.NavReference.Up.X));
        Assert.False(double.IsNaN(surfaceSnapshot.Value.NavReference.Up.Y));
        Assert.False(double.IsNaN(surfaceSnapshot.Value.NavReference.Up.Z));

        // Orbit frame: up is radial, and the prograde marker is defined.
        var session = TestCraftHelper.CreateSession(bodyId: 2, altitudeAboveSurface: 200_000);
        session.SetViewMode(FlightViewMode.Orbit);
        var snapshot = session.BuildFlightHudSnapshot();
        Assert.NotNull(snapshot);
        var s = snapshot.Value;
        Assert.Equal(FlightViewMode.Orbit, s.EffectiveViewMode);
        var navRef = s.NavReference;
        Assert.False(double.IsNaN(navRef.Up.X));
        Assert.False(double.IsNaN(navRef.Up.Y));
        Assert.False(double.IsNaN(navRef.Up.Z));
        Assert.False(double.IsNaN(navRef.Prograde.X));
        Assert.False(double.IsNaN(navRef.Prograde.Y));
        Assert.False(double.IsNaN(navRef.Prograde.Z));
    }

    [Fact]
    public void Snapshot_apoapsis_periapsis_match_two_body_elements()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2, altitudeAboveSurface: 200_000);
        session.TryGetPrimaryRelativeState(out var state, out var body);

        var snapshot = session.BuildFlightHudSnapshot();
        Assert.NotNull(snapshot);
        var s = snapshot.Value;

        // Compute expected values using TwoBody.
        var el = TwoBody.ElementsFromState(body.Mu, state);
        var radius = body.EquatorialRadius ?? 0;
        var expectedPe = TwoBody.PeriapsisRadius(el.SemiMajorAxis, el.Eccentricity) - radius;
        var expectedAp = TwoBody.ApoapsisRadius(el.SemiMajorAxis, el.Eccentricity) - radius;

        Assert.Equal(expectedPe, s.PeriapsisAltitudeMetres, precision: 1);
        if (s.ApoapsisAltitudeMetres.HasValue)
            Assert.Equal(expectedAp, s.ApoapsisAltitudeMetres.Value, precision: 1);
    }

    [Fact]
    public void Snapshot_nav_reference_is_orthonormal()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        var snapshot = session.BuildFlightHudSnapshot();

        Assert.NotNull(snapshot);
        var s = snapshot.Value;
        var navRef = s.NavReference;

        // Right, Up, Forward should be orthonormal.
        var right = navRef.Right;
        var up = navRef.Up;
        var forward = navRef.Forward;

        // Check magnitudes are ~1.
        Assert.True(System.Math.Abs(right.Magnitude - 1.0) < 1e-6);
        Assert.True(System.Math.Abs(up.Magnitude - 1.0) < 1e-6);
        Assert.True(System.Math.Abs(forward.Magnitude - 1.0) < 1e-6);

        // Check orthogonality.
        Assert.True(System.Math.Abs(Vec3.Dot(right, up)) < 1e-6);
        Assert.True(System.Math.Abs(Vec3.Dot(up, forward)) < 1e-6);
        Assert.True(System.Math.Abs(Vec3.Dot(forward, right)) < 1e-6);

        // Plan 059: left-handed triad (right = east = Forward x Up), so right × up == -forward.
        var cross = Vec3.Cross(right, up);
        Assert.True(System.Math.Abs(cross.X + forward.X) < 1e-6);
        Assert.True(System.Math.Abs(cross.Y + forward.Y) < 1e-6);
        Assert.True(System.Math.Abs(cross.Z + forward.Z) < 1e-6);
    }

    [Fact]
    public void Snapshot_vertical_speed_is_zero_for_a_craft_standing_on_the_pad()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);

        var s = session.BuildFlightHudSnapshot()!.Value;

        Assert.InRange(s.VerticalSpeedMetresPerSecond, -0.01, 0.01);
    }

    [Fact]
    public void Snapshot_vertical_speed_is_the_radial_component_of_the_velocity_on_a_body_that_does_not_turn()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2, altitudeAboveSurface: 200_000);
        session.TryGetPrimaryRelativeState(out var state, out _);
        var radius = state.Position.Magnitude;

        // Radial direction (0.6, 0.8, 0) and velocity (10, 20, 5): 0.6 * 10 + 0.8 * 20 + 0 * 5 = 22 m/s up, written by hand.
        var position = new Vec3(0.6 * radius, 0.8 * radius, 0);
        session.SetPrimaryPhysics(new Periapsis.Sim.Physics.PhysicsState(2, position, new Vec3(10, 20, 5), session.UniversalTime, 1000));
        Assert.Null(session.World.Bodies.First(b => b.Id == 2).RotationPeriod);

        var s = session.BuildFlightHudSnapshot()!.Value;
        Assert.InRange(s.VerticalSpeedMetresPerSecond, 22.0 - 1e-6, 22.0 + 1e-6);

        // Pure descent: velocity straight at the centre.
        session.SetPrimaryPhysics(new Periapsis.Sim.Physics.PhysicsState(2, position, new Vec3(-6, -8, 0), session.UniversalTime, 1000));
        var falling = session.BuildFlightHudSnapshot()!.Value;
        Assert.InRange(falling.VerticalSpeedMetresPerSecond, -10.0 - 1e-6, -10.0 + 1e-6);
    }
}
