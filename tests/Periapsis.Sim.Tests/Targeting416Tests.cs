// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 414, item 2: the target as a vessel, a planet or a moon. Its direction and motion against the controlled vessel (checked against the bodies' own positions), the target view of the ball
/// (automatic near a vessel, the velocity relative to it), the closest approach (against a brute-force scan), the HUD lines, the planner's use of it and the save round trip.
/// Synthetic bodies (a star, a home body with a moon of realistic proportions), no install needed.
/// </summary>
[Trait("Tier", "Slow")]
public sealed class Targeting414Tests
{
    private const int HomeId = 20;
    private const int MoonId = 30;
    private const double Mu = 3.5316e12;

    private const string BodiesText = """
        BODY
        {
            id = 10
            name = Star
            mu = 1.17e18
            radius = 2.6e8
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 20
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 8.4e7
            parent = 10
            sma = 1.35e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
            rotPeriod = 21600
        }
        BODY
        {
            id = 30
            name = Moon
            mu = 6.5138e10
            radius = 200000
            soi = 2.43e6
            parent = 20
            sma = 1.2e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 1.7
            epoch = 0
        }
        BODY
        {
            id = 40
            name = OtherMoon
            mu = 1e10
            radius = 100000
            soi = 1e6
            parent = 20
            sma = 3.0e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 4.0
            epoch = 0
        }
        """;

    private readonly ITestOutputHelper _out;

    public Targeting414Tests(ITestOutputHelper output) => _out = output;

    private static DemoFreePlaySession Session() =>
        TestCraftHelper.CreateSession(bodyId: HomeId, altitudeAboveSurface: 100_000, bodiesConfigText: BodiesText, spawnOnPad: false);

    private static double AngleDeg(Vec3 a, Vec3 b) =>
        System.Math.Acos(System.Math.Clamp(Vec3.Dot(a.Normalized, b.Normalized), -1.0, 1.0)) * 180.0 / System.Math.PI;

    /// <summary>A rails vessel at <paramref name="state"/> about body <paramref name="bodyId"/> now.</summary>
    private static RailsVessel RailsAt(DemoFreePlaySession session, int bodyId, StateVector state, string name)
    {
        var body = session.World.Bodies.First(b => b.Id == bodyId);
        var elements = TwoBody.ElementsFromState(body.Mu, state, session.UniversalTime, bodyId);
        return new RailsVessel(bodyId, elements, session.UniversalTime, name);
    }

    [Fact]
    public void A_body_target_replaces_a_vessel_target_and_clear_drops_either()
    {
        var session = Session();
        Assert.True(session.SpawnDockingTarget());
        Assert.Equal(TargetKind.Vessel, session.TargetKind);
        Assert.Null(session.SetTargetBody(MoonId));
        Assert.Equal(TargetKind.Body, session.TargetKind);
        Assert.Null(session.TargetVesselIndex);
        Assert.Equal("Moon", session.TargetName);
        Assert.NotNull(session.SetTargetBody(999));
        Assert.Equal(MoonId, session.TargetBodyId);

        Assert.Null(session.SetTarget(1));
        Assert.Equal(TargetKind.Vessel, session.TargetKind);
        Assert.Null(session.TargetBodyId);

        Assert.Null(session.SetTargetBody(HomeId));
        session.ClearTarget();
        Assert.Equal(TargetKind.None, session.TargetKind);
        Assert.Null(session.TargetName);
    }

    [Theory]
    [InlineData(MoonId)]
    [InlineData(HomeId)]
    [InlineData(40)]
    public void The_target_direction_and_distance_of_a_body_are_the_bodies_own_geometry(int targetBody)
    {
        var session = Session();
        Assert.Null(session.SetTargetBody(targetBody));
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out _));
        var positions = session.World.BodyPositions;
        var expected = positions[targetBody] - (positions[HomeId] + self.Position);
        var hud = session.BuildFlightHudSnapshot()!.Value;
        Assert.Equal(TargetKind.Body, hud.TargetKind);
        Assert.NotNull(hud.NavReference.TargetDirection);
        var off = AngleDeg(hud.NavReference.TargetDirection!.Value, expected);
        _out.WriteLine($"target {targetBody}: {hud.TargetDistanceMetres:F0} m, direction {off:E2} deg off, by hand {expected.Magnitude:F0} m");
        Assert.True(off < 1e-6, $"{off} deg");
        Assert.InRange(hud.TargetDistanceMetres!.Value / expected.Magnitude, 0.99999, 1.00001);
        Assert.False(hud.CanDock);
    }

    [Fact]
    public void A_body_about_another_body_is_found_through_the_common_ancestor()
    {
        // The craft about the moon, the home body as the target: the parent of the body the craft is about.
        var session = Session();
        Assert.True(session.DebugSetCircularOrbit(MoonId, 100_000, out var message, allowUnsafe: true), message);
        Assert.Null(session.SetTargetBody(HomeId));
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out var body));
        Assert.Equal(MoonId, body.Id);
        var positions = session.World.BodyPositions;
        var expected = positions[HomeId] - (positions[MoonId] + self.Position);
        var hud = session.BuildFlightHudSnapshot()!.Value;
        Assert.InRange(hud.TargetDistanceMetres!.Value / expected.Magnitude, 0.9999, 1.0001);
        Assert.True(AngleDeg(hud.NavReference.TargetDirection!.Value, expected) < 1e-4);

        // The sibling moon, from the craft about the first.
        Assert.Null(session.SetTargetBody(40));
        var expectedSibling = positions[40] - (positions[MoonId] + self.Position);
        hud = session.BuildFlightHudSnapshot()!.Value;
        Assert.InRange(hud.TargetDistanceMetres!.Value / expectedSibling.Magnitude, 0.9999, 1.0001);
        Assert.True(AngleDeg(hud.NavReference.TargetDirection!.Value, expectedSibling) < 1e-4);
    }

    [Fact]
    public void The_target_hold_points_the_nose_at_a_body_and_anti_target_away()
    {
        var session = Session();
        Assert.Null(session.SetTargetBody(MoonId));
        var hud = session.BuildFlightHudSnapshot()!.Value;
        var direction = hud.NavReference.TargetDirection!.Value;
        foreach (var (mode, expected) in new[] { (StabilityHoldMode.Target, direction), (StabilityHoldMode.AntiTarget, -direction) })
        {
            var hold = StabilityHold.TryResolve(mode, hud.NavReference, true, true, new Quat(0, 0, 0, 1), targetWorldDirection: hud.NavReference.TargetDirection);
            Assert.NotNull(hold);
            Assert.True(AngleDeg(hold!.Value.Rotate(Vec3.UnitZ), expected) < 1e-6, mode.ToString());
        }
        session.StabilityHoldMode = StabilityHoldMode.Target;
        Assert.True(session.BuildFlightHudSnapshot()!.Value.DirectionalHoldAvailable);
    }

    // ---- the ball's target view ---------------------------------------------------------------------------------------------------

    /// <summary>A vessel target <paramref name="offset"/> from the controlled one with a velocity <paramref name="relativeVelocity"/> against it.</summary>
    private static void AddTargetAt(DemoFreePlaySession session, Vec3 offset, Vec3 relativeVelocity)
    {
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out _));
        session.World.AddVessel(new WorldVessel(RailsAt(session, HomeId, new StateVector(self.Position + offset, self.Velocity + relativeVelocity), "Other"), null));
        Assert.Null(session.SetTarget(session.World.Vessels.Count - 1));
    }

    [Fact]
    public void The_auto_view_becomes_the_target_view_within_two_km_of_a_vessel_target_with_hysteresis()
    {
        var session = Session();
        AddTargetAt(session, new Vec3(0, 0, 5000), new Vec3(0, 0, 0));
        session.SetViewMode(FlightViewMode.Auto);
        Assert.NotEqual(FlightViewMode.Docking, session.EffectiveViewMode);

        // Move the target in: inside 2 km the ball goes to the target view.
        session.ClearTarget();
        AddTargetAt(session, new Vec3(0, 0, 1900), new Vec3(0, 0, 0));
        Assert.Equal(FlightViewMode.Docking, session.EffectiveViewMode);

        // 2.2 km is outside the entry distance but inside the exit one: it stays.
        session.ClearTarget();
        AddTargetAt(session, new Vec3(0, 0, 2200), new Vec3(0, 0, 0));
        Assert.NotEqual(FlightViewMode.Docking, session.EffectiveViewMode);
        session.ClearTarget();
        AddTargetAt(session, new Vec3(0, 0, 1900), new Vec3(0, 0, 0));
        Assert.Equal(FlightViewMode.Docking, session.EffectiveViewMode);
        // A drift to 2.2 km keeps it (the same target, the latch held).
        var target = session.World.Vessels.Count - 1;
        var self = session.World.Vessels[0].Vessel.RelativeState(Mu);
        session.World.ReplaceVessel(target, RailsAt(session, HomeId, new StateVector(self.Position + new Vec3(0, 0, 2200), self.Velocity), "Other"));
        Assert.Equal(FlightViewMode.Docking, session.EffectiveViewMode);
        session.World.ReplaceVessel(target, RailsAt(session, HomeId, new StateVector(self.Position + new Vec3(0, 0, 2600), self.Velocity), "Other"));
        Assert.NotEqual(FlightViewMode.Docking, session.EffectiveViewMode);

        // A body target never switches the view; a locked mode is left alone.
        session.ClearTarget();
        Assert.Null(session.SetTargetBody(MoonId));
        Assert.NotEqual(FlightViewMode.Docking, session.EffectiveViewMode);
        session.SetViewMode(FlightViewMode.Surface);
        Assert.Equal(FlightViewMode.Surface, session.EffectiveViewMode);
    }

    [Fact]
    public void Plan1515_a_burn_that_carries_the_target_past_the_leave_distance_keeps_the_target_view_until_the_throttle_is_idle()
    {
        var session = Session();
        AddTargetAt(session, new Vec3(0, 0, 1900), new Vec3(0, 0, 0));
        session.SetViewMode(FlightViewMode.Auto);
        Assert.Equal(FlightViewMode.Docking, session.EffectiveViewMode);
        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        var target = session.World.Vessels.Count - 1;
        var self = session.World.Vessels[0].Vessel.RelativeState(Mu);
        session.World.ReplaceVessel(target, RailsAt(session, HomeId, new StateVector(self.Position + new Vec3(0, 0, 3000), self.Velocity), "Other"));
        Assert.Equal(FlightViewMode.Docking, session.EffectiveViewMode);
        session.SetControls(session.CurrentControls with { Throttle = 0.0 });
        Assert.NotEqual(FlightViewMode.Docking, session.EffectiveViewMode);
    }

    [Fact]
    public void In_the_target_view_prograde_is_the_velocity_relative_to_the_target_and_retrograde_its_opposite()
    {
        var session = Session();
        var closing = new Vec3(-0.3, 0.1, -0.2); // the target moves this way against the craft's velocity
        AddTargetAt(session, new Vec3(0, 0, 800), closing);
        session.SetViewMode(FlightViewMode.Docking);
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out _));
        var hud = session.BuildFlightHudSnapshot()!.Value;
        var f = hud.NavReference;
        // The craft's velocity relative to the target is minus the target's relative velocity.
        var expected = closing * -1.0;
        Assert.True(AngleDeg(f.Prograde, expected) < 1e-6, $"{AngleDeg(f.Prograde, expected)} deg");
        Assert.True(AngleDeg(f.Retrograde, closing) < 1e-6);
        Assert.InRange(hud.TargetRelativeSpeedMetresPerSecond!.Value, closing.Magnitude * 0.99999, closing.Magnitude * 1.00001);
        // The target marker is where it is; normal and radial stay the orbit's.
        Assert.True(AngleDeg(f.TargetDirection!.Value, new Vec3(0, 0, 1)) < 1e-6);
        Assert.True(AngleDeg(f.RadialOut, self.Position) < 1e-9);
        Assert.True(AngleDeg(f.Normal, Vec3.Cross(self.Position, self.Velocity)) < 1e-6);

        // The retrograde hold points the nose to cancel the relative velocity.
        var hold = StabilityHold.TryResolve(StabilityHoldMode.Retrograde, f, true,
            NavReference.ProgradeDefined(self.Position, self.Velocity, FlightViewMode.Docking, 21600.0, targetRelativeVelocity: expected),
            new Quat(0, 0, 0, 1));
        Assert.NotNull(hold);
        Assert.True(AngleDeg(hold!.Value.Rotate(Vec3.UnitZ), closing) < 1e-6);

        // Prograde in the orbit view is still the orbit's.
        session.SetViewMode(FlightViewMode.Orbit);
        Assert.True(AngleDeg(session.BuildFlightHudSnapshot()!.Value.NavReference.Prograde, self.Velocity) < 1e-6);
    }

    [Fact]
    public void A_slow_closing_speed_still_shows_the_target_relative_markers()
    {
        // Docking closes at 0.02 m/s: the 0.1 m/s floor of the orbit frame would have shown the orbit's prograde.
        var session = Session();
        var slow = new Vec3(0, 0, -0.02);
        AddTargetAt(session, new Vec3(0, 0, 30), slow);
        session.SetViewMode(FlightViewMode.Docking);
        var f = session.BuildFlightHudSnapshot()!.Value.NavReference;
        Assert.True(AngleDeg(f.Retrograde, slow) < 1e-6);
    }

    // ---- the HUD ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_hud_names_the_target_and_gives_distance_speed_closing_and_the_next_closest_approach()
    {
        var session = Session();
        Assert.Null(session.BuildFlightHudSnapshot()!.Value.TargetName);
        Assert.Null(HudText.TargetReadout(session.BuildFlightHudSnapshot()!.Value));

        AddTargetAt(session, new Vec3(0, 0, 1000), new Vec3(0, 0, -5));
        var hud = session.BuildFlightHudSnapshot()!.Value;
        Assert.Equal(TargetKind.Vessel, hud.TargetKind);
        Assert.Equal("Other", hud.TargetName);
        Assert.InRange(hud.TargetClosingSpeedMetresPerSecond!.Value, 4.99, 5.01);
        var lines = HudText.TargetReadout(hud)!.Value;
        _out.WriteLine(lines.Name + " | " + lines.Detail + " | " + lines.Approach);
        Assert.Equal("TARGET  Other", lines.Name);
        Assert.Contains("1000 m", lines.Detail);
        Assert.Contains("rel 5.0 m/s", lines.Detail);
        Assert.Contains("closing 5.0 m/s", lines.Detail);

        session.ClearTarget();
        Assert.Null(session.SetTargetBody(MoonId));
        hud = session.BuildFlightHudSnapshot()!.Value;
        var body = HudText.TargetReadout(hud)!.Value;
        Assert.Equal("TARGET  Moon (body)", body.Name);
        Assert.NotNull(hud.TargetClosestApproachMetres);
        Assert.NotNull(body.Approach);
        Assert.StartsWith("CLOSEST ", body.Approach);

        // The mode chip of the docking view calls it the target, and its speed caption says so.
        Assert.Equal("target", HudText.ModeNameForDisplay(FlightViewMode.Docking));
        Assert.Equal("TARGET VELOCITY", HudText.SpeedCaption(FlightViewMode.Docking));
    }

    // ---- closest approach --------------------------------------------------------------------------------------------------------------

    private static (double Ut, double Distance) BruteForceBody(DemoFreePlaySession session, RailsVessel vessel, int bodyId, double horizon)
    {
        var best = (Ut: 0.0, Distance: double.MaxValue);
        var bodies = session.World.Bodies;
        const int n = 200_000;
        for (var i = 0; i <= n; i++)
        {
            var t = session.UniversalTime + horizon * i / n;
            var self = TwoBody.StateFromElements(Mu, vessel.Elements, t);
            var positions = BodyPropagator.ComputePositions(bodies, t);
            var d = (positions[bodyId] - (positions[HomeId] + self.Position)).Magnitude;
            if (d < best.Distance)
                best = (t, d);
        }
        return best;
    }

    [Theory]
    [InlineData(0.3)]
    [InlineData(3.0)]
    [InlineData(6.0)]
    public void The_closest_approach_to_a_moon_matches_a_brute_force_scan_of_the_orbit_from_any_point_on_it(double meanAnomaly)
    {
        var session = Session();
        // A transfer-like ellipse (periapsis 100 km up, apoapsis near the moon's distance), a revolution of 13 hours or so; the vessel at different points of it, so the closest point lies
        // ahead, behind (a revolution on) or at either end of the scan.
        var rp = 700_000.0;
        var ra = 11_000_000.0;
        var a = 0.5 * (rp + ra);
        var elements = new OrbitalElements(a, (ra - rp) / (ra + rp), 0.0, 0.0, 0.0, meanAnomaly, session.UniversalTime, HomeId);
        session.World.ReplaceVessel(0, new RailsVessel(HomeId, elements, session.UniversalTime, "Transfer"));
        Assert.Null(session.SetTargetBody(MoonId));
        var found = session.TargetApproaches;
        Assert.NotEmpty(found);
        var period = TwoBody.Period(Mu, a);
        var expected = BruteForceBody(session, session.World.Vessels[0].Vessel, MoonId, period);
        var best = found.OrderBy(x => x.DistanceMetres).First();
        _out.WriteLine($"M {meanAnomaly}: closest approach {best.DistanceMetres:F0} m at +{best.UniversalTime - session.UniversalTime:F0} s; brute force {expected.Distance:F0} m at +{expected.Ut - session.UniversalTime:F0} s; period {period:F0} s; {found.Count} found");
        Assert.InRange(best.DistanceMetres / expected.Distance, 0.9995, 1.0005);
        Assert.InRange(best.UniversalTime, expected.Ut - 5.0, expected.Ut + 5.0);
        // The reported positions are the two bodies' at that time, from the home body's centre.
        var positions = BodyPropagator.ComputePositions(session.World.Bodies, best.UniversalTime);
        Assert.True(((positions[MoonId] - positions[HomeId]) - best.TargetPosition).Magnitude < 1.0);
        Assert.InRange((best.VesselPosition - best.TargetPosition).Magnitude / best.DistanceMetres, 0.9999, 1.0001);
        Assert.All(found, x => Assert.True(x.UniversalTime >= session.UniversalTime));
        Assert.True(found.Count <= TargetApproach.MaxResults);
    }

    [Fact]
    public void The_closest_approach_to_a_vessel_matches_a_brute_force_scan()
    {
        var session = Session();
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out _));
        // A target on a higher, slightly eccentric orbit, 20 degrees ahead.
        var ahead = Quat.FromAxisAngle(Vec3.Cross(self.Position, self.Velocity).Normalized, 20.0 * System.Math.PI / 180.0);
        var pos = ahead.Rotate(self.Position) * 1.05;
        var vel = ahead.Rotate(self.Velocity) * 1.01;
        session.World.AddVessel(new WorldVessel(RailsAt(session, HomeId, new StateVector(pos, vel), "Higher"), null));
        Assert.Null(session.SetTarget(1));
        var found = session.TargetApproaches;
        Assert.NotEmpty(found);
        var own = session.World.Vessels[0].Vessel;
        var other = session.World.Vessels[1].Vessel;
        var period = TwoBody.Period(Mu, own.Elements.SemiMajorAxis);
        var bestBrute = double.MaxValue;
        for (var i = 0; i <= 100_000; i++)
        {
            var t = session.UniversalTime + period * i / 100_000.0;
            var d = (TwoBody.StateFromElements(Mu, own.Elements, t).Position - TwoBody.StateFromElements(Mu, other.Elements, t).Position).Magnitude;
            bestBrute = System.Math.Min(bestBrute, d);
        }
        var best = found.Min(x => x.DistanceMetres);
        _out.WriteLine($"vessel closest approach {best:F1} m, brute force {bestBrute:F1} m");
        Assert.InRange(best / bestBrute, 0.999, 1.001);
    }

    [Fact]
    public void An_open_orbit_has_no_closest_approach_and_a_target_about_another_body_none_for_a_vessel()
    {
        var session = Session();
        var escape = new OrbitalElements(-2_000_000.0, 1.5, 0.0, 0.0, 0.0, 0.0, session.UniversalTime, HomeId);
        session.World.ReplaceVessel(0, new RailsVessel(HomeId, escape, session.UniversalTime, "Leaving"));
        Assert.Null(session.SetTargetBody(MoonId));
        Assert.Empty(session.TargetApproaches);
    }

    // ---- saved with the vessel ---------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession Resume(DemoFreePlaySession flying)
    {
        flying.PrepareWorldForSave();
        var saveText = flying.World.ToFlightSaveText();
        var resumed = Session();
        var loaded = Periapsis.Sim.World.World.FromFlightSave(saveText, resumed.World.Bodies, resumed.World.BodyPositions, resumed.World.BodyVelocities);
        while (resumed.World.Vessels.Count > 0)
            resumed.World.RemoveVessel(resumed.World.Vessels.Count - 1);
        foreach (var v in loaded.Vessels)
            resumed.World.AddVessel(v);
        resumed.World.SetUniversalTime(loaded.UniversalTime);
        resumed.ApplyLoadedVesselState();
        return resumed;
    }

    [Fact]
    public void A_body_target_comes_back_with_the_vessel()
    {
        var session = Session();
        Assert.Null(session.SetTargetBody(MoonId));
        var resumed = Resume(session);
        Assert.Equal(TargetKind.Body, resumed.TargetKind);
        Assert.Equal(MoonId, resumed.TargetBodyId);
    }

    [Fact]
    public void A_vessel_target_comes_back_by_name_and_place_among_the_same_names()
    {
        var session = Session();
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out _));
        session.World.AddVessel(new WorldVessel(RailsAt(session, HomeId, new StateVector(self.Position + new Vec3(0, 0, 300), self.Velocity), "Twin"), null));
        session.World.AddVessel(new WorldVessel(RailsAt(session, HomeId, new StateVector(self.Position + new Vec3(0, 0, 900), self.Velocity), "Twin"), null));
        Assert.Null(session.SetTarget(2)); // the second Twin
        Assert.Equal("vessel:Twin#1", session.TargetKey);
        var resumed = Resume(session);
        Assert.Equal(TargetKind.Vessel, resumed.TargetKind);
        Assert.Equal(2, resumed.TargetVesselIndex);
        Assert.Equal("vessel:Twin#1", resumed.TargetKey);
    }

    [Fact]
    public void No_target_saves_no_key_and_a_stale_key_is_ignored()
    {
        var session = Session();
        Assert.Null(session.TargetKey);
        var resumed = Resume(session);
        Assert.False(resumed.HasTarget);
        Assert.False(resumed.ResolveTargetKey("vessel:Gone#0"));
        Assert.False(resumed.ResolveTargetKey("body:999"));
        Assert.False(resumed.ResolveTargetKey("rubbish"));
        Assert.False(resumed.HasTarget);
    }

    // ---- the transfer planner ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_transfer_planner_plans_to_the_target_body_and_the_target_stays_set()
    {
        var session = Session();
        Assert.Null(session.SetTargetBody(MoonId));
        Assert.Equal(MoonId, session.SuggestedTransferTarget());
        Assert.True(session.TryPlanHohmannTo(session.SuggestedTransferTarget()!.Value, out var reason, out _, out _), reason);
        Assert.Equal(MoonId, session.TargetBodyId);

        session.ClearTarget();
        Assert.Null(session.SuggestedTransferTarget());
        // A vessel target is not a transfer target.
        Assert.True(session.SpawnDockingTarget());
        Assert.Null(session.SuggestedTransferTarget());
        // The home body, the craft's own, is no transfer target either.
        Assert.Null(session.SetTargetBody(HomeId));
        Assert.Null(session.SuggestedTransferTarget());
    }
}
