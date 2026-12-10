// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class DemoFreePlaySessionFlightTests
{
    [Fact]
    public void Pad_spawn_uses_radial_camera_up_and_a_circular_orbit_spawn_does_not_and_the_pad_seeds_attitude_radial_out()
    {
        var pad = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.True(pad.PrimaryUsesRadialCameraUp());

        var orbit = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.False(orbit.PrimaryUsesRadialCameraUp());

        // The seeded attitude on the pad points radially out.
        var forward = pad.CurrentControls.Forward;
        var radial = pad.PadBodyFixedPosition.Normalized;
        var alignment = Vec3.Dot(forward.Normalized, radial);
        Assert.True(alignment > 0.99, $"forward should be radial-out, alignment={alignment}");
    }

    [Fact]
    public void View_mode_defaults_to_auto_and_cycles()
    {
        var pad = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.Equal(FlightViewMode.Auto, pad.ViewMode);
        Assert.Equal(FlightViewMode.Surface, pad.EffectiveViewMode);

        // Plan 1545: Auto shows Surface here, so a step must not list Surface again; no target and no rover, so Docking and Rover are skipped.
        pad.CycleViewMode();
        Assert.Equal(FlightViewMode.Orbit, pad.ViewMode);
        Assert.Equal(FlightViewMode.Orbit, pad.EffectiveViewMode);
        pad.CycleViewMode();
        Assert.Equal(FlightViewMode.Auto, pad.ViewMode);
        Assert.Equal(FlightViewMode.Surface, pad.EffectiveViewMode);
        // Backwards from Auto reaches Orbit as well, never a second Surface.
        pad.CycleViewMode(-1);
        Assert.Equal(FlightViewMode.Orbit, pad.EffectiveViewMode);

        var orbit = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.Equal(FlightViewMode.Orbit, orbit.EffectiveViewMode);
        orbit.SetViewMode(FlightViewMode.Surface);
        Assert.Equal(FlightViewMode.Surface, orbit.EffectiveViewMode);
    }

    [Fact]
    public void View_speed_is_surface_relative_in_surface_frame()
    {
        var session = RotatingDemoPadSession();
        Assert.True(session.TryGetPrimaryRelativeState(out var st, out _));
        Assert.True(st.Velocity.Magnitude > 100, "rotating pad has inertial spin");
        session.SetViewMode(FlightViewMode.Surface);
        Assert.True(session.TryGetPrimaryViewSpeed(out var srf, out _));
        Assert.True(srf < 1e-3, $"surface frame on the pad should be ~0, got {srf}");
        session.SetViewMode(FlightViewMode.Orbit);
        Assert.True(session.TryGetPrimaryViewSpeed(out var obt, out _));
        Assert.True(obt > 100, $"orbit frame should show ω×r, got {obt}");
    }

    [Fact]
    public void Default_Step_is_rails_only()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.Equal(FlightMode.Rails, session.FlightMode);

        var sma0 = session.World.Vessels[0].Vessel.Elements.SemiMajorAxis;
        var mass0 = session.PrimaryInventory!.TotalMassKg;

        session.Step(10.0);

        Assert.Equal(FlightMode.Rails, session.FlightMode);
        Assert.Equal(10.0, session.UniversalTime, precision: 6);
        Assert.Equal(sma0, session.World.Vessels[0].Vessel.Elements.SemiMajorAxis, precision: 6);
        Assert.Equal(mass0, session.PrimaryInventory.TotalMassKg, precision: 9);

        // Rails warp does not run the engine, even at full throttle.
        var burning = TestCraftHelper.CreateSession(bodyId: 2);
        var sma1 = burning.World.Vessels[0].Vessel.Elements.SemiMajorAxis;
        var mass1 = burning.PrimaryInventory!.TotalMassKg;
        burning.SetControls(burning.CurrentControls with { Throttle = 1 });
        burning.Step(10.0, warpRate: 10);

        Assert.Equal(FlightMode.Rails, burning.FlightMode);
        Assert.Equal(10.0, burning.UniversalTime, precision: 6);
        Assert.Equal(sma1, burning.World.Vessels[0].Vessel.Elements.SemiMajorAxis, precision: 6);
        Assert.Equal(mass1, burning.PrimaryInventory.TotalMassKg, precision: 9);
        Assert.Equal(1, burning.CurrentControls.Throttle, precision: 12);
    }

    [Fact]
    public void Throttle_one_prograde_raises_sma_and_drains()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        var sma0 = session.World.Vessels[0].Vessel.Elements.SemiMajorAxis;
        var mass0 = session.PrimaryInventory!.TotalMassKg;
        Assert.True(mass0 > 0);

        session.SetControls(session.CurrentControls with { Throttle = 1 });
        session.Step(5.0);

        var sma1 = session.World.Vessels[0].Vessel.Elements.SemiMajorAxis;
        var inv = session.World.Vessels[0].Inventory!;
        Assert.True(sma1 > sma0, $"SMA should rise: {sma0} → {sma1}");
        Assert.True(inv.TotalMassKg < mass0, $"wet mass should drop: {mass0} → {inv.TotalMassKg}");
        Assert.Equal(inv.TotalMassKg, session.PrimaryInventory!.TotalMassKg, precision: 12);
        Assert.Equal(session.UniversalTime, session.World.Vessels[0].Vessel.UniversalTime, precision: 9);
    }

    [Fact]
    public void Half_throttle_burns_less_propellant_than_full()
    {
        const double dt = 4.0;
        var full = TestCraftHelper.CreateSession(bodyId: 2);
        var half = TestCraftHelper.CreateSession(bodyId: 2);
        var mass0 = full.PrimaryInventory!.TotalMassKg;

        full.SetControls(full.CurrentControls with { Throttle = 1 });
        half.SetControls(half.CurrentControls with { Throttle = 0.5 });
        full.Step(dt);
        half.Step(dt);

        var burnedFull = mass0 - full.PrimaryInventory!.TotalMassKg;
        var burnedHalf = mass0 - half.PrimaryInventory!.TotalMassKg;
        Assert.True(burnedFull > 0, "full throttle should burn propellant");
        Assert.True(burnedHalf > 0, "half throttle should burn propellant");
        Assert.True(burnedHalf < burnedFull, $"half {burnedHalf} should be less than full {burnedFull}");
        Assert.Equal(0.5, burnedHalf / burnedFull, precision: 2);
    }

    [Fact]
    public void Physics_then_rails_warp_drops_engine_and_coasts()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        session.SetControls(session.CurrentControls with { Throttle = 1 });
        session.Step(2.0, warpRate: 1);
        Assert.Equal(FlightMode.Physics, session.FlightMode);

        var smaBurn = session.World.Vessels[0].Vessel.Elements.SemiMajorAxis;
        var massBurn = session.PrimaryInventory!.TotalMassKg;

        session.Step(20.0, warpRate: 100);
        Assert.Equal(FlightMode.Rails, session.FlightMode);
        Assert.Equal(22.0, session.UniversalTime, precision: 6);
        Assert.Equal(smaBurn, session.World.Vessels[0].Vessel.Elements.SemiMajorAxis, precision: 3);
        Assert.Equal(massBurn, session.PrimaryInventory.TotalMassKg, precision: 9);
    }

    [Fact]
    public void ResolvePad_uses_stock_level1_coordinate()
    {
        const double R = 600_000;
        var body = new BodyRecord(5, 3.5316e12, 8.4e7, null, EquatorialRadius: R);

        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(body);

        var lat = DemoFreePlaySession.StockPadLatitudeDegrees * System.Math.PI / 180.0;
        var lon = DemoFreePlaySession.StockPadLongitudeDegrees * System.Math.PI / 180.0;
        var expected = BodyFixedFrame.ToCartesian(
            lat, lon, R + DemoFreePlaySession.StockPadHeightAbovePlateauMetres);

        Assert.True((pad - expected).Magnitude < 1e-6, $"stock pad {pad} != {expected}");
        Assert.True(System.Math.Abs(pad.Y) > 1_000, "stock pad must not sit on +X");
    }

    [Fact]
    public void Pad_spawn_starts_stationary_in_physics()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.True(session.SpawnedOnPad);
        Assert.Equal(FlightMode.Physics, session.FlightMode);
        Assert.True(session.TryGetPrimaryRelativeState(out var state, out _));
        Assert.Equal(0, state.Velocity.Magnitude, precision: 12);
        Assert.True(state.Position.SqrMagnitude > 0);

        // Block 12 (Bug B): the live physics state starts at the SAME AftClearance-corrected pad
        // radius CraftSpawn.ToSurface's bodyFixedPosition branch (and now PinToPad/IsOnPadDeck)
        // use, not the raw PadBodyFixedPosition — direction unchanged, magnitude extended by
        // AftClearance along that direction. TestCraftHelper's synthetic two-part craft
        // (probeCore dry=1.5 kg at Y=0, fuelTank dry=4.0 kg + 80 units * 0.005 kg/unit = 0.4 kg
        // resources at Y=2, both from TestPartsText/TestResourcesText) gives
        // wet CoM.Y = (1.5*0 + 4.4*2) / 5.9 = 8.8/5.9 m, and AftClearance = CoM.Y - min(Y=0) =
        // 8.8/5.9 m ≈ 1.491525423728814 m — independently hand-computed here, not read back from
        // session.AftClearance, so this is a real check of the value, not a tautology.
        var expectedAftClearance = 8.8 / 5.9;
        Assert.Equal(expectedAftClearance, session.AftClearance, precision: 9);
        var expectedPosition = session.PadBodyFixedPosition.Normalized
            * (session.PadBodyFixedPosition.Magnitude + expectedAftClearance);
        Assert.Equal(
            expectedPosition.X, state.Position.X, precision: 6);
        Assert.Equal(
            expectedPosition.Y, state.Position.Y, precision: 6);
        Assert.Equal(
            expectedPosition.Z, state.Position.Z, precision: 6);
        Assert.Equal(
            Periapsis.Sim.Resources.SimpleThruster.StandardGravity * 250 * 0.059,
            session.ThrustForceNewtons,
            precision: 9);
    }

    [Fact]
    public void Pad_spawn_zero_throttle_stays_near_pad_and_rests_indefinitely()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.True(session.TryGetPrimaryRelativeState(out var before, out _));

        // A few physics frames, no throttle. Must not pick up the near-surface
        // circular-orbit speed AdvanceRails would have applied to the bookkeeping elements,
        // and — with no ground/collider model in sim/ at all — must not free-fall through
        // its own spawn point either; the pad-rest floor holds it exactly at the pad radius.
        for (var i = 0; i < 8; i++)
            session.Step(DemoFreePlaySession.PhysicsMaxStep);

        Assert.Equal(FlightMode.Physics, session.FlightMode);
        Assert.True(session.TryGetPrimaryRelativeState(out var after, out _));
        var moved = (after.Position - before.Position).Magnitude;
        Assert.True(moved < 0.01, $"pad rest should stay put, moved {moved} m");
        Assert.Equal(0, after.Velocity.Magnitude, precision: 9);

        // Same floor, exercised for much longer (10 s of sim time) — this is the regression
        // for "the craft visibly sinks into the ground before the player can react," which
        // only shows up once free-fall has had enough real time to accumulate.
        for (var i = 0; i < 200; i++)
            session.Step(DemoFreePlaySession.PhysicsMaxStep);

        Assert.True(session.TryGetPrimaryRelativeState(out var rested, out _));
        var movedLong = (rested.Position - before.Position).Magnitude;
        Assert.True(movedLong < 0.01, $"pad rest should hold indefinitely at zero throttle, moved {movedLong} m");
    }

    [Fact]
    public void Pad_spawn_burn_raises_altitude()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.True(session.TryGetPrimaryRelativeState(out var before, out var body));
        var r0 = before.Position.Magnitude;
        var alt0 = r0 - body.EquatorialRadius!.Value;

        session.SetControls(session.CurrentControls with { Throttle = 1 });
        session.Step(8.0);

        Assert.True(session.TryGetPrimaryRelativeState(out var after, out _));
        var alt1 = after.Position.Magnitude - body.EquatorialRadius!.Value;
        Assert.True(alt1 > alt0, $"burn should raise altitude: {alt0} → {alt1}");
        Assert.True(after.Velocity.Magnitude > before.Velocity.Magnitude);
    }

    [Fact]
    public void Rails_warp_on_pad_does_not_kepler_orbit()
    {
        const double day = 21600;
        var cfg = """
            BODY
            {
            	id = 2
            	name = Earth
            	mu = 3.5316e12
            	radius = 600000
            	soi = 84159286
            	parent = 0
            	rotPeriod = 21600
            }
            """;

        var session = TestCraftHelper.CreateSession(
            spawnOnPad: true,
            bodiesConfigText: cfg,
            bodyId: 2);
        Assert.True(session.TryGetPrimaryRelativeState(out var before, out _));
        var r0 = before.Position.Magnitude;

        // A quarter home-body day at rails warp. Kepler-propagating the pad's
        // circular bookkeeping would travel several surface orbits (period ~27 min).
        session.Step(day / 4.0, warpRate: 1000);

        Assert.Equal(FlightMode.Physics, session.FlightMode);
        Assert.True(session.IsRestingOnPad);
        Assert.True(session.TryGetPrimaryRelativeState(out var after, out _));
        var expectedV = BodyFixedFrame.SurfaceVelocity(after.Position, day);
        Assert.True(
            (after.Velocity - expectedV).Magnitude < 1e-3,
            $"parked velocity should be ω×r, got {after.Velocity}, expected {expectedV}");
        Assert.Equal(r0, after.Position.Magnitude, precision: 3);

        // Block 12 (Bug B): the resting position is the SAME AftClearance-corrected pad radius
        // PinToPad now pins to (see Pad_spawn_starts_stationary_in_physics for the independently
        // hand-worked AftClearance value for this same craft fixture), not the raw
        // PadBodyFixedPosition — correct the expectation the same way.
        var correctedPad = session.PadBodyFixedPosition.Normalized
            * (session.PadBodyFixedPosition.Magnitude + session.AftClearance);
        var expected = BodyFixedFrame.ToInertial(correctedPad, System.Math.PI / 2);
        Assert.True(
            (after.Position - expected).Magnitude < 1.0,
            $"pad should co-rotate a quarter turn, got {after.Position}, expected {expected}");

        // The expected forward is the pad body-fixed direction rotated to inertial
        var expectedFwd = BodyFixedFrame.ToInertial(session.PadBodyFixedPosition.Normalized, System.Math.PI / 2);
        var alignment = Vec3.Dot(session.CurrentControls.Forward.Normalized, expectedFwd.Normalized);
        Assert.True(alignment > 0.99, $"landed attitude should ride the spin, alignment={alignment}");
    }

    [Fact]
    public void Pad_radar_altitude_is_deck_height_not_sea_level()
    {
        const double R = 600_000;
        const double plateau = 115.0;
        var payload = new byte[] { 255, 255, 255, 255 };
        var binding = new Periapsis.Data.Scene.HeightBinding(
            new Periapsis.Data.Scene.SceneMapAssetData(
                "kerbin_height_new", "kerbin_height_new", 2, 2, 1, payload),
            a: plateau,
            b: 0);
        var sampler = Periapsis.Data.Scene.BodyElevationSampler.BuildFromBindings(new[] { binding });
        var body = new BodyRecord(5, 3.5316e12, 8.4e7, null, EquatorialRadius: R);
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(body, sampler);

        var asl = pad.Magnitude - R;
        var stockLat = DemoFreePlaySession.StockPadLatitudeDegrees * System.Math.PI / 180.0;
        var stockLon = DemoFreePlaySession.StockPadLongitudeDegrees * System.Math.PI / 180.0;
        var dir = BodyFixedFrame.ToCartesian(stockLat, stockLon, 1.0);
        var (elat, elon, _) = BodyFixedFrame.ToElevationSpherical(dir);
        var contact = SurfaceQuery.ContactRadius(body, sampler, elat, elon);
        var radar = pad.Magnitude - contact;

        Assert.True(asl > 100, $"sea-level alt should include the plateau, got {asl}");
        Assert.Equal(DemoFreePlaySession.StockPadHeightAbovePlateauMetres, radar, 1);
    }

    [Fact]
    public void ResolvePad_stock_samples_height_at_mesh_longitude()
    {
        // A longitude gradient: geodetic stock lon and the quadsphere/UV lon
        // under that same point are ~90° apart, so they must not share a height.
        const double R = 600_000;
        const int width = 32;
        const int height = 4;
        var payload = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
                payload[y * width + x] = (byte)(x * 255 / (width - 1));
        }

        var binding = new Periapsis.Data.Scene.HeightBinding(
            new Periapsis.Data.Scene.SceneMapAssetData(
                "kerbin_height_new", "kerbin_height_new", width, height, 1, payload),
            a: 1000.0,
            b: 0);
        var sampler = Periapsis.Data.Scene.BodyElevationSampler.BuildFromBindings(new[] { binding });
        var body = new BodyRecord(5, 3.5316e12, 8.4e7, null, EquatorialRadius: R);

        var lat = DemoFreePlaySession.StockPadLatitudeDegrees * System.Math.PI / 180.0;
        var lon = DemoFreePlaySession.StockPadLongitudeDegrees * System.Math.PI / 180.0;
        var dir = BodyFixedFrame.ToCartesian(lat, lon, 1.0);
        var (elat, elon, _) = BodyFixedFrame.ToElevationSpherical(dir);
        var groundMesh = SurfaceQuery.GroundRadius(body, sampler, elat, elon);
        var groundGeodetic = SurfaceQuery.GroundRadius(body, sampler, lat, lon);
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(body, sampler);
        var (padLat, padLon, padR) = BodyFixedFrame.ToSpherical(pad);

        Assert.True(
            System.Math.Abs(groundMesh - groundGeodetic) > 50.0,
            $"test map must separate mesh lon from geodetic lon: mesh={groundMesh} geodetic={groundGeodetic}");
        Assert.Equal(groundMesh + DemoFreePlaySession.StockPadHeightAbovePlateauMetres, padR, 1);
        Assert.Equal(lat, padLat, 6);
        Assert.Equal(lon, padLon, 6);
    }

    [Fact]
    public void ResolvePad_stock_follows_decal_ground_plus_deck()
    {
        const double R = 600_000;
        const double knob = 180.0;
        var globalPayload = new byte[] { 0, 0, 0, 0 };
        var global = new Periapsis.Data.Scene.HeightBinding(
            new Periapsis.Data.Scene.SceneMapAssetData(
                "kerbin_height_new", "kerbin_height_new", 2, 2, 1, globalPayload),
            a: 0, b: 0);

        // byte 0 = 0 everywhere: the blend weight clamps to 1, so the ground is the plateau (plan 066).
        var decalPayload = new byte[8];
        var centre = BodyFixedFrame.ToCartesian(
            DemoFreePlaySession.StockPadLatitudeDegrees * System.Math.PI / 180.0,
            DemoFreePlaySession.StockPadLongitudeDegrees * System.Math.PI / 180.0,
            R);
        var decal = new Periapsis.Data.Scene.LaunchSiteDecalBinding(
            Periapsis.Data.Scene.LaunchSiteDecalCatalog.HomeBodyId,
            new Periapsis.Data.Scene.SceneMapAssetData(
                "ksc_decal_heightMap", "ksc_decal_heightMap", 2, 2, 2, decalPayload),
            discRadiusMetres: 20_000,
            // The corpus vector is y-polar (docs/17 section 3.2): sim (X, Y, Z) is corpus (X, Z, Y).
            (float)centre.X, (float)centre.Z, (float)centre.Y,
            scaleCandidate48: 0, 0, 0,
            new Periapsis.Data.Scene.DecalCombine(0, false, PlateauMetres: knob));

        var sampler = Periapsis.Data.Scene.BodyElevationSampler.BuildFromBindings(
            new[] { global }, new[] { decal });
        var body = new BodyRecord(5, 3.5316e12, 8.4e7, null, EquatorialRadius: R);
        var pad = DemoFreePlaySession.ResolvePadBodyFixedPosition(body, sampler);

        var dir = BodyFixedFrame.ToCartesian(
            DemoFreePlaySession.StockPadLatitudeDegrees * System.Math.PI / 180.0,
            DemoFreePlaySession.StockPadLongitudeDegrees * System.Math.PI / 180.0,
            1.0);
        var (elat, elon, _) = BodyFixedFrame.ToElevationSpherical(dir);
        Assert.True(sampler.TryGetElevationMetres(5, elat, elon, out var groundElev));
        Assert.Equal(knob, groundElev, 1);
        Assert.Equal(R + groundElev + DemoFreePlaySession.StockPadHeightAbovePlateauMetres, pad.Magnitude, 1);
    }

    [Fact]
    public void Vertical_launch_keeps_surface_rotational_velocity()
    {
        const double day = 21600;
        var cfg = """
            BODY
            {
            	id = 2
            	name = Earth
            	mu = 3.5316e12
            	radius = 600000
            	soi = 84159286
            	parent = 0
            	rotPeriod = 21600
            }
            """;

        var session = TestCraftHelper.CreateSession(
            spawnOnPad: true,
            bodiesConfigText: cfg,
            bodyId: 2);
        Assert.True(session.TryGetPrimaryRelativeState(out var parked, out _));
        var vSpin = BodyFixedFrame.SurfaceVelocity(parked.Position, day);
        Assert.True(vSpin.Magnitude > 100, "rotating pad should have a real surface speed");
        Assert.True(
            (parked.Velocity - vSpin).Magnitude < 1e-6,
            $"pad spawn must start at ω×r, got {parked.Velocity}");

        session.SetControls(session.CurrentControls with { Throttle = 1 });
        session.Step(2.0);

        Assert.True(session.TryGetPrimaryRelativeState(out var flying, out _));
        Assert.True(flying.Position.Magnitude > parked.Position.Magnitude + 1.0, "should have left the deck");

        var radial = flying.Position.Normalized;
        var vTangential = flying.Velocity - radial * Vec3.Dot(flying.Velocity, radial);
        Assert.True(
            (vTangential - vSpin).Magnitude < 5.0,
            $"straight-up launch should keep surface ω×r; tangential {vTangential} vs pad {vSpin}");
    }

    [Fact]
    public void Soft_drop_parks_on_contact_with_surface_velocity()
    {
        const double day = 21600;
        var session = RotatingDemoPadSession();
        var body = session.World.Bodies[0];
        var R = body.EquatorialRadius!.Value;
        var pos = new Vec3(R + 40, 0, 0);
        var v = BodyFixedFrame.SurfaceVelocity(pos, day) + (-pos.Normalized * 5);
        session.SetPrimaryPhysics(new PhysicsState(body.Id, pos, v, 0, session.PrimaryInventory!.TotalMassKg));

        for (var i = 0; i < 200; i++)
            session.Step(DemoFreePlaySession.PhysicsMaxStep);

        Assert.True(session.IsLanded, "soft drop should land");
        Assert.False(session.IsCrashed);
        Assert.True(session.TryGetPrimaryRelativeState(out var st, out _));
        // Plan 065 contract change: the CoM rests at contact + the craft's own clearance below it
        // (lowest collision sphere), not origin-at-contact.
        Assert.True(session.LowestPointBelowComMetres(st.Position.Normalized) > 0.1, "test craft must have a clearance");
        Assert.Equal(R + session.LowestPointBelowComMetres(st.Position.Normalized), st.Position.Magnitude, precision: 1);
        var expectV = BodyFixedFrame.SurfaceVelocity(st.Position, day);
        Assert.True((st.Velocity - expectV).Magnitude < 1e-3, $"landed v {st.Velocity} vs {expectV}");
    }

    [Fact]
    public void Ocean_drop_parks_at_sea_level_not_seabed()
    {
        const double R = 600_000;
        var payload = new byte[] { 0, 0, 0, 0 };
        var binding = new Periapsis.Data.Scene.HeightBinding(
            new Periapsis.Data.Scene.SceneMapAssetData(
                "kerbin_height_new", "kerbin_height_new", 2, 2, 1, payload),
            a: 5000.0,
            b: -1500.0);
        var sampler = Periapsis.Data.Scene.BodyElevationSampler.BuildFromBindings(new[] { binding });
        var cfg = """
            BODY
            {
            	id = 5
            	name = Kerbin
            	mu = 3.5316e12
            	radius = 600000
            	soi = 84159286
            	parent = 0
            }
            """;
        var session = TestCraftHelper.CreateSession(
            spawnOnPad: false,
            bodyId: 5,
            altitudeAboveSurface: 5_000,
            bodiesConfigText: cfg,
            elevationSampler: sampler);
        var pos = new Vec3(R + 40, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(5, pos, -pos.Normalized * 5, 0, session.PrimaryInventory!.TotalMassKg));

        for (var i = 0; i < 200; i++)
            session.Step(DemoFreePlaySession.PhysicsMaxStep);

        Assert.True(session.IsLanded);
        Assert.False(session.IsCrashed);
        Assert.True(session.TryGetPrimaryRelativeState(out var st, out _));
        // Plan 065 contract change: the CoM rests at contact + the craft's own clearance below it
        // (lowest collision sphere), not origin-at-contact.
        Assert.True(session.LowestPointBelowComMetres(st.Position.Normalized) > 0.1, "test craft must have a clearance");
        Assert.Equal(R + session.LowestPointBelowComMetres(st.Position.Normalized), st.Position.Magnitude, precision: 1);
        Assert.True(st.Position.Magnitude > R - 100, "must not sink to the seabed");
    }

    [Fact]
    public void Fast_impact_crashes_at_contact()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.True(session.TryGetPrimaryRelativeState(out var parked, out var body));
        var R = body.EquatorialRadius!.Value;
        var pos = new Vec3(R + 30, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(
            body.Id, pos, -pos.Normalized * 200, 0, session.PrimaryInventory!.TotalMassKg));

        for (var i = 0; i < 20; i++)
        {
            session.Step(DemoFreePlaySession.PhysicsMaxStep);
            if (session.IsCrashed)
                break;
        }

        Assert.True(session.IsCrashed);
        Assert.False(session.IsLanded);
        Assert.True(session.TryGetPrimaryRelativeState(out var st, out _));
        // Plan 065 contract change: the CoM rests at contact + the craft's own clearance below it
        // (lowest collision sphere), not origin-at-contact.
        Assert.True(session.LowestPointBelowComMetres(st.Position.Normalized) > 0.1, "test craft must have a clearance");
        Assert.Equal(R + session.LowestPointBelowComMetres(st.Position.Normalized), st.Position.Magnitude, precision: 1);
        session.SetControls(session.CurrentControls with { Throttle = 1 });
        session.Step(1.0);
        Assert.True(session.IsCrashed);
        Assert.Equal(0, session.CurrentControls.Throttle);
    }

    [Fact]
    public void Powered_impact_still_crashes_at_contact()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.True(session.TryGetPrimaryRelativeState(out _, out var body));
        var R = body.EquatorialRadius!.Value;
        var pos = new Vec3(R + 30, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(
            body.Id, pos, -pos.Normalized * 200, 0, session.PrimaryInventory!.TotalMassKg));
        session.SetControls(session.CurrentControls with { Throttle = 1 });

        for (var i = 0; i < 20; i++)
        {
            session.Step(DemoFreePlaySession.PhysicsMaxStep);
            if (session.IsCrashed)
                break;
        }

        Assert.True(session.IsCrashed, "throttle must not skip a contact that is already below the surface");
        Assert.True(session.TryGetPrimaryRelativeState(out var st, out _));
        // Plan 065 contract change: the CoM rests at contact + the craft's own clearance below it
        // (lowest collision sphere), not origin-at-contact.
        Assert.True(session.LowestPointBelowComMetres(st.Position.Normalized) > 0.1, "test craft must have a clearance");
        Assert.Equal(R + session.LowestPointBelowComMetres(st.Position.Normalized), st.Position.Magnitude, precision: 1);
    }

    [Fact]
    public void Rails_warp_intercepts_suborbital_contact()
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2);
        var body = session.World.Bodies.First(b => b.Id == DemoFreePlaySession.DefaultBodyId);
        var R = body.EquatorialRadius!.Value;
        var rAp = R + 200_000;
        var rPe = R - 40_000;
        var a = 0.5 * (rAp + rPe);
        var e = (rAp - rPe) / (rAp + rPe);
        var el = new OrbitalElements(a, e, 0, 0, 0, System.Math.PI, 0, body.Id);
        session.World.ReplaceVessel(0, new RailsVessel(body.Id, el, 0, "Suborbital"));

        session.Step(2_000, warpRate: 100);

        Assert.True(session.IsLanded || session.IsCrashed, "suborbital warp must hit the surface");
        Assert.True(session.TryGetPrimaryRelativeState(out var st, out _));
        Assert.True(
            System.Math.Abs(st.Position.Magnitude - R) < 2_000,
            $"should be at contact, r={st.Position.Magnitude} R={R}");
    }

    [Fact]
    public void Stock_engine_part_uses_real_thrust_not_fallback()
    {
        // Parts: a stock engine (ModuleEngines with maxThrust + atmosphereCurve) and a fuel tank.
        // Catalogue names use dots (stock.engine) which normalize to underscores (stock_engine).
        // Craft part values use trailing _N instance ids which GetPartName strips.
        const string partsCfg = """
            PART
            {
                name = stock.engine
                title = Test Stock Engine
                category = Engine
                mass = 0.001
                MODULE
                {
                    name = ModuleEngines
                    maxThrust = 215
                    engineType = LiquidFuel
                    atmosphereCurve
                    {
                        key = 0 345
                        key = 1 310
                    }
                    PROPELLANT
                    {
                        name = LiquidFuel
                        ratio = 0.9
                    }
                    PROPELLANT
                    {
                        name = Oxidizer
                        ratio = 1.1
                    }
                }
            }

            PART
            {
                name = stock.tank
                title = Test Fuel Tank
                category = FuelTank
                mass = 0.004
                RESOURCE
                {
                    name = LiquidFuel
                    amount = 30
                    maxAmount = 30
                    flowMode = ALL_VESSEL
                    stage = 1
                }
                RESOURCE
                {
                    name = Oxidizer
                    amount = 50
                    maxAmount = 50
                    flowMode = ALL_VESSEL
                    stage = 0
                }
            }
            """;

        const string craftText = """
            ship = Stock Engine Test
            version = periapsis-demo
            type = VAB

            PART
            {
                part = stock.engine_1
                pos = 0,0,0
                rot = 0,0,0,1
                link = stock.tank_1
            }

            PART
            {
                part = stock.tank_1
                pos = 0,2,0
                rot = 0,0,0,1
                link = stock.engine_1
            }
            """;

        // The craft references parts by short name (after the last dot).
        // Build a catalogue from the parts cfg and verify the craft can resolve them.
        var catalogue = PartCatalogue.FromText(partsCfg);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        var dir = Path.Combine(TestTemp.Root, "periapsis-stock-eng-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "stock-engine-test.craft");
        File.WriteAllText(craftPath, craftText);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities);

        // Expected: mdot = 215000 / (345 * 9.80665) ≈ 63.548 kg/s
        // ThrustForceNewtons = 345 * 9.80665 * mdot = 215000 N
        var expectedThrust = 215_000.0;
        Assert.Equal(expectedThrust, session.ThrustForceNewtons, precision: 0);

        // Must NOT be the fallback (~61.3 N)
        var fallbackThrust = SimpleThruster.StandardGravity
            * DemoEngineModule.DefaultIspSeconds
            * DemoEngineModule.DefaultMassFlowKgPerSec;
        Assert.True(session.ThrustForceNewtons > fallbackThrust * 100,
            $"stock engine thrust {session.ThrustForceNewtons} should far exceed fallback {fallbackThrust}");
    }

    private static DemoFreePlaySession RotatingDemoPadSession()
    {
        const string cfg = """
            BODY
            {
            	id = 2
            	name = Earth
            	mu = 3.5316e12
            	radius = 600000
            	soi = 84159286
            	parent = 0
            	rotPeriod = 21600
            }
            """;
        return TestCraftHelper.CreateSession(spawnOnPad: true, bodiesConfigText: cfg, bodyId: 2);
    }

    // Stability assist defaults ON, unlike the original game. Pinned because it is a deliberate
    // divergence rather than an accident, and because it is exactly the kind of default someone
    // "restores" later while tidying: docs/09 records the reasoning and the trade it makes with
    // 021's deliberate "an aerodynamic flip must be able to build" property.
    [Fact]
    public void Stability_assist_is_on_at_spawn()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        Assert.True(session.StabilityAssistEnabled);

        // And it is still a toggle, not a fixed state — the original's behaviour is one press away.
        Assert.False(session.ToggleStabilityAssist());
        Assert.False(session.StabilityAssistEnabled);
        Assert.True(session.ToggleStabilityAssist());
    }
}
