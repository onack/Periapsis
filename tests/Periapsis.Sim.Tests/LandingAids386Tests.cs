// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 386, item 2: the landing aids as the session serves them (the synthetic lander of plan 068 on a bare airless sphere), their text, and the atmosphere rule.</summary>
public sealed class LandingAids386Tests
{
    private readonly ITestOutputHelper _out;

    public LandingAids386Tests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void A_fall_onto_an_airless_body_predicts_the_landing_and_the_suicide_burn()
    {
        var session = GroundContactSessionTests.CreateLander(heightAboveSurface: 3000.0, verticalSpeed: 50.0);
        for (var i = 0; i < 10; i++)
            session.Step(0.02);
        var aids = session.LandingAids;
        Assert.NotNull(aids.Current);
        var spot = aids.Current!.Value;
        var seconds = spot.UniversalTime - session.UniversalTime;
        // By hand: 3000 m at 50 m/s down under 9.81 m/s squared (the body's own pull at that radius), a body that barely turns.
        var g = 3.5316e12 / (600_000.0 * 600_000.0);
        var expected = (-50.0 + System.Math.Sqrt(50.0 * 50.0 + 2.0 * g * 3000.0)) / g;
        var expectedSpeed = System.Math.Sqrt(50.0 * 50.0 + 2.0 * g * 3000.0);
        _out.WriteLine($"landing in {seconds:F2} s (by hand {expected:F2}), at {spot.ImpactSpeed:F1} m/s (by hand {expectedSpeed:F1})");
        Assert.InRange(seconds / expected, 0.97, 1.03);
        Assert.InRange(spot.ImpactSpeed / expectedSpeed, 0.97, 1.03);
        Assert.False(spot.InPatch);
        Assert.Equal(600_000.0, spot.ContactRadius, 3);
        Assert.Empty(aids.Nodes);

        Assert.NotNull(aids.Burn);
        var snapshot = session.BuildFlightHudSnapshot()!.Value;
        Assert.NotNull(snapshot.SuicideBurn);
        var lines = HudText.SuicideBurnLines(snapshot);
        _out.WriteLine($"{lines?.Main} / {lines?.Detail}");
        Assert.NotNull(lines);
        Assert.StartsWith("LANDING T-", lines!.Value.Detail);
        Assert.True(aids.Burn!.Value.SecondsUntilStart < seconds, "the burn starts before the landing");
    }

    [Fact]
    public void A_vessel_on_the_ground_has_no_landing_aids()
    {
        var session = GroundContactSessionTests.CreateLander();
        for (var i = 0; i < 200; i++)
            session.Step(0.02);
        Assert.True(session.IsLanded);
        Assert.Null(session.LandingAids.Current);
        Assert.Null(session.LandingAids.Burn);
        Assert.Null(session.BuildFlightHudSnapshot()!.Value.SuicideBurn);
    }

    [Fact]
    public void A_planned_nodes_path_that_reaches_the_surface_is_predicted_while_the_present_orbit_is_not()
    {
        var session = GroundContactSessionTests.CreateLander(heightAboveSurface: 200_000.0, verticalSpeed: 0.0);
        session.TryPrimaryPhys(out var phys, out var body);
        var speed = System.Math.Sqrt(body.Mu / phys.Position.Magnitude);
        session.SetPrimaryPhysics(phys with { Velocity = new Vec3(0, speed, 0) });
        for (var i = 0; i < 5; i++)
            session.Step(0.02);
        Assert.Null(session.LandingAids.Current);

        session.TryGetPrimaryRelativeState(out var state, out _);
        var elements = TwoBody.ElementsFromState(body.Mu, state, session.UniversalTime, body.Id);
        Assert.True(session.ManoeuvrePlan.TryAddNode(session.UniversalTime + 60.0, -700.0, 0.0, 0.0, session.UniversalTime, elements, out var reason), reason);
        var aids = session.LandingAids;
        Assert.Single(aids.Nodes);
        Assert.NotNull(aids.Nodes[0]);
        Assert.Null(aids.Current);
        var spot = aids.Nodes[0]!.Value;
        _out.WriteLine($"the node's path lands at t+{spot.UniversalTime - session.UniversalTime:F0} s at {spot.ImpactSpeed:F0} m/s");
        Assert.True(spot.UniversalTime > session.UniversalTime + 60.0, "after the node's burn");
        Assert.Equal(600_000.0, spot.BodyFixed.Magnitude, 3);

        // A node that changes nothing does not land.
        Assert.True(session.ManoeuvrePlan.TryAddNode(session.UniversalTime + 90.0, 0.0, 0.0, 0.0, session.UniversalTime, elements, out _));
        Assert.Equal(2, session.LandingAids.Nodes.Count);
    }

    private static readonly Lazy<Periapsis.Data.Scene.BodyElevationCatalog?> SharedElevation =
        new(() => Periapsis.Data.Scene.BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    /// <summary>
    /// The whole chain against the real flight: a craft on a path that meets the airless moon is predicted, then the session flies it down (rails, then physics) and the
    /// point where it first touches the ground is compared with the prediction. The body turns under it during the fall and the ground is the drawn terrain.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_predicted_landing_is_where_the_craft_comes_down()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craft = System.IO.Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        if (!System.IO.File.Exists(craft)) return;
        var moonId = Periapsis.Data.Scene.StockBodyConfigGenerator.GetBodyId("Mun");
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root),
            ElevationCatalog = SharedElevation.Value,
            CraftPath = craft,
            BodyId = moonId,
            AltitudeMetres = 25_000,
        });
        var session = result.Session;
        for (var i = 0; i < 10; i++)
            session.Step(1.0 / 60.0);
        session.TryPrimaryPhys(out var phys, out var body);
        // Half the circular speed, thrown a little off the horizontal: the path meets the ground a few minutes on.
        session.SetPrimaryPhysics(phys with { Velocity = phys.Velocity * 0.45 });
        for (var i = 0; i < 5; i++)
            session.Step(1.0 / 60.0);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var aids = session.LandingAids;
        _out.WriteLine($"one recomputation with every body: {clock.Elapsed.TotalMilliseconds:F1} ms");
        Assert.NotNull(aids.Current);
        var spot = aids.Current!.Value;
        _out.WriteLine($"predicted: t+{spot.UniversalTime - session.UniversalTime:F1} s, terrain {spot.ContactRadius - body.EquatorialRadius!.Value:F1} m over the datum, speed {spot.ImpactSpeed:F1} m/s");
        Assert.Equal(moonId, spot.BodyId);

        // Fly it: on rails (warped) to a minute before, then physics steps until the first ground contact.
        var arrivalUt = spot.UniversalTime;
        var guard = 0;
        while (session.UniversalTime < arrivalUt - 60.0 && guard++ < 200_000 && !session.IsCrashed && !session.IsLanded)
            session.Step(0.02, 100.0);
        Assert.True(session.UniversalTime >= arrivalUt - 70.0, "reached the minute before");
        var best = double.MaxValue;
        Vec3 touch = default;
        var touchUt = 0.0;
        var steps = 0;
        while (steps++ < 60_000)
        {
            session.Step(1.0 / 60.0);
            session.TryPrimaryPhys(out var now, out var b);
            var fixedPos = Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(now.Position, b.RotationAngleAt(session.UniversalTime));
            var (lat, lon, _) = Periapsis.Sim.Frames.BodyFixedFrame.ToElevationSpherical(fixedPos);
            var ground = SurfaceQuery.ContactRadius(b, SharedElevation.Value!.Sampler, lat, lon);
            var height = now.Position.Magnitude - ground;
            if (height < best)
            {
                best = height;
                touch = fixedPos;
                touchUt = session.UniversalTime;
            }
            if (session.IsCrashed || session.IsLanded || height < -5.0)
                break;
        }
        var off = (touch.Normalized * spot.BodyFixed.Magnitude - spot.BodyFixed).Magnitude;
        _out.WriteLine($"touched at t={touchUt:F1} (predicted {arrivalUt:F1}), {off:F1} m from the predicted spot; lowest height reached {best:F2} m; crashed {session.IsCrashed}");
        Assert.True(System.Math.Abs(touchUt - arrivalUt) < 5.0, $"the touchdown time agrees within 5 s ({touchUt:F1} against {arrivalUt:F1})");
        Assert.True(off < 600.0, $"the touchdown is within 600 m of the predicted spot; it was {off:F1} m away");
    }

    [Fact]
    public void A_body_with_an_atmosphere_hides_the_aids()
    {
        var airless = new BodyRecord(6, 6.5e10, 2.4e6, 5, 200_000.0);
        var air = airless with { AtmosphereTopAltitude = 70_000.0 };
        Assert.False(LandingPrediction.HasAtmosphere(airless));
        Assert.True(LandingPrediction.HasAtmosphere(air));
    }

    [Fact]
    public void A_fall_through_the_air_onto_the_body_needs_no_look_for_a_spot_the_atmosphere_rule_would_drop()
    {
        // Plan 2169: the look is skipped only where its answer is certainly a spot on this body (air shows none).
        var air = new BodyRecord(1, 3.5316e12, 8.4e7, 0, 600_000.0) { AtmosphereTopAltitude = 70_000.0 };
        var airless = air with { AtmosphereTopAltitude = null };
        OrbitalElements ElementsOf(StateVector state) => TwoBody.ElementsFromState(air.Mu, state, 0.0, air.Id);
        var radius = 600_000.0;

        // A pod 2.5 km up falling at 80 m/s: inside the air, moving down, a path into the ground.
        var falling = new StateVector(new Vec3(radius + 2500.0, 0, 0), new Vec3(-80.0, 10.0, 0.0)); // a little sideways: the ground turns under it (a straight radial fall has no orbit)
        Assert.True(DemoFreePlaySession.FallingThroughAirOntoItsBody(air, falling, ElementsOf(falling)));
        Assert.False(DemoFreePlaySession.FallingThroughAirOntoItsBody(airless, falling, ElementsOf(falling)));

        // Moving up: the path may leave the air for another body, so it is looked at.
        var rising = new StateVector(falling.Position, new Vec3(80.0, 10.0, 0.0));
        Assert.False(DemoFreePlaySession.FallingThroughAirOntoItsBody(air, rising, ElementsOf(rising)));

        // Over the air (a descent from orbit before the air begins): looked at.
        var high = new StateVector(new Vec3(radius + 90_000.0, 0, 0), new Vec3(-80.0, 10.0, 0.0));
        Assert.False(DemoFreePlaySession.FallingThroughAirOntoItsBody(air, high, ElementsOf(high)));

        // In the air and going down on an orbit whose periapsis is over the ground (a skimming pass): the path goes on round, so it is looked at.
        var speed = System.Math.Sqrt(air.Mu / (radius + 60_000.0));
        var skimming = new StateVector(new Vec3(radius + 60_000.0, 0, 0), new Vec3(-5.0, speed, 0.0));
        Assert.False(DemoFreePlaySession.FallingThroughAirOntoItsBody(air, skimming, ElementsOf(skimming)));
    }

    [Fact]
    public void The_readout_texts()
    {
        var snapshot = new FlightHudSnapshot
        {
            SuicideBurn = new SuicideBurnTiming(12.34, false, false, 55.0, 12.0),
            LandingSeconds = 45.0,
        };
        var lines = HudText.SuicideBurnLines(snapshot)!.Value;
        Assert.Equal("SUICIDE BURN T-12.3s", lines.Main);
        Assert.Equal("LANDING T-45.0s  55.0 m/s", lines.Detail);
        Assert.Equal("BURN NOW", HudText.SuicideBurnLines(snapshot with { SuicideBurn = new SuicideBurnTiming(0, true, false, 55.0, 12.0) })!.Value.Main);
        Assert.Equal("THRUST UNDER GRAVITY", HudText.SuicideBurnLines(snapshot with { SuicideBurn = new SuicideBurnTiming(0, true, true, 55.0, -1.0) })!.Value.Main);
        Assert.Null(HudText.SuicideBurnLines(new FlightHudSnapshot()));

        // The tick on the navball's burn arc: 0 a minute out, 1 at the start, nothing beyond a minute or when the stage is too weak.
        Assert.Equal(1.0 - 12.34 / 60.0, HudText.SuicideBurnTickFraction(snapshot)!.Value, 9);
        Assert.Equal(1.0, HudText.SuicideBurnTickFraction(snapshot with { SuicideBurn = new SuicideBurnTiming(0, true, false, 1, 1) })!.Value);
        Assert.Null(HudText.SuicideBurnTickFraction(snapshot with { SuicideBurn = new SuicideBurnTiming(90, false, false, 1, 1) }));
        Assert.Null(HudText.SuicideBurnTickFraction(snapshot with { SuicideBurn = new SuicideBurnTiming(5, true, true, 1, 1) }));
    }

    [Fact]
    public void The_navball_box_cycles_radar_sea_level_heading_and_remembers_it()
    {
        var snapshot = new FlightHudSnapshot { RadarAltitudeMetres = 1234.5, SeaLevelAltitudeMetres = -3.26, HeadingDegrees = 89.6 };
        Assert.Equal("1,235 m", HudText.HeadingBoxValue(HudText.HeadingBoxMode.RadarAltitude, snapshot));
        Assert.Equal("-3.3 m", HudText.HeadingBoxValue(HudText.HeadingBoxMode.SeaLevelAltitude, snapshot));
        Assert.Equal("090°", HudText.HeadingBoxValue(HudText.HeadingBoxMode.Heading, snapshot));
        Assert.Equal("12.5 m", HudText.HeadingBoxValue(HudText.HeadingBoxMode.RadarAltitude, snapshot with { RadarAltitudeMetres = 12.46 }));
        Assert.Equal("123.5 km", HudText.HeadingBoxValue(HudText.HeadingBoxMode.SeaLevelAltitude, snapshot with { SeaLevelAltitudeMetres = 123_456 }));
        Assert.Equal("000°", HudText.HeadingBoxValue(HudText.HeadingBoxMode.Heading, snapshot with { HeadingDegrees = 359.6 }));

        var mode = HudText.HeadingBoxMode.RadarAltitude;
        mode = HudText.NextHeadingBoxMode(mode);
        Assert.Equal(HudText.HeadingBoxMode.Heading, mode);
        mode = HudText.NextHeadingBoxMode(mode);
        Assert.Equal(HudText.HeadingBoxMode.GForce, mode);
        mode = HudText.NextHeadingBoxMode(mode);
        Assert.Equal(HudText.HeadingBoxMode.SeaLevelAltitude, mode);
        Assert.Equal(HudText.HeadingBoxMode.RadarAltitude, HudText.NextHeadingBoxMode(mode));

        // The settings: radar by default, the choice round-trips, a stray number reads as radar.
        var settings = Periapsis.Data.Settings.GodotGraphicsSettings.CreateDefault();
        Assert.Equal(0, settings.HeadingBoxMode);
        Assert.Equal(0, Periapsis.Data.Settings.GodotGraphicsSettings.FromHead(null).HeadingBoxMode);
        var back = Periapsis.Data.Settings.GodotGraphicsSettings.FromHead(settings.WithHeadingBoxMode(2).WithShowFps(true).ToHead(null));
        Assert.Equal(2, back.HeadingBoxMode);
        Assert.True(back.ShowFps);
        Assert.Equal(HudText.HeadingBoxMode.Heading, HudText.HeadingBoxModeFromNumber(back.HeadingBoxMode));
        Assert.Equal(HudText.HeadingBoxMode.RadarAltitude, HudText.HeadingBoxModeFromNumber(9));
        Assert.Equal(0, settings.WithHeadingBoxMode(7).HeadingBoxMode);
    }
}
