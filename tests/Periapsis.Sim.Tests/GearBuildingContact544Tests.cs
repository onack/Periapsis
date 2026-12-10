// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Collision;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 544: a wheeled craft that brushes a building keeps its wheel support: it keeps its height and stays upright, with the real
/// facility probe attached (the owner's rover went through the ground and tipped after a gentle side contact).
/// </summary>
public sealed class GearBuildingContact544Tests
{
    private const double Radius = 600_000.0;

    // A gentle drive: the owner's contact was a brush, not a crash.
    private const double Throttle = 0.08;

    /// <summary>One box of a test building: its centre (along the heading, sideways, up from the terrain), half extents, heading skew.</summary>
    private readonly record struct Box(string Name, double Ahead, double Sideways, double Up, double HalfAlong, double HalfSide, double HalfUp, double SkewDegrees = 0);

    private static Vec3 BodyFixed(DemoFreePlaySession s)
    {
        s.TryPrimaryPhys(out var phys, out var body);
        return BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(s.UniversalTime));
    }

    private static DemoFreePlaySession Settled(FacilityCollisionWorld world)
    {
        var session = RoofWheels115Tests.CreateSlimBodyRover(0.6);
        session.AttachFacilityCollision(world);
        for (var i = 0; i < 150; i++)
            session.Step(0.02);
        return session;
    }

    /// <summary>Drives the rover gently at the boxes (placed relative to its settled spot); returns what happened as text, empty when it held.</summary>
    private static string Run(params Box[] boxes)
    {
        // Scout: the settled spot, and which way throttle drives (the world frame has no named heading).
        var scout = Settled(new FacilityCollisionWorld());
        Assert.True(scout.IsLanded);
        var start = BodyFixed(scout);
        var altStart = start.Magnitude - Radius;
        scout.SetControls(scout.CurrentControls with { PitchRate = Throttle });
        for (var i = 0; i < 100; i++)
            scout.Step(0.02);
        var up = start.Normalized;
        var moved = BodyFixed(scout) - start;
        var dir = (moved - up * Vec3.Dot(moved, up)).Normalized;
        var side = Vec3.Cross(up, dir).Normalized;

        var world = new FacilityCollisionWorld();
        foreach (var b in boxes)
        {
            var skew = b.SkewDegrees * System.Math.PI / 180.0;
            var d = dir * System.Math.Cos(skew) + side * System.Math.Sin(skew);
            var s = Vec3.Cross(up, d).Normalized;
            var centre = start + dir * b.Ahead + side * b.Sideways + up * (Radius + b.Up - start.Magnitude);
            world.AddBox(b.Name, false, 2, "Tower", centre, d, s, up, new Vec3(b.HalfAlong, b.HalfSide, b.HalfUp));
        }
        var session = Settled(world);
        session.SetControls(session.CurrentControls with { PitchRate = Throttle });

        var minAlt = double.MaxValue;
        var touched = false;
        var log = new System.Text.StringBuilder();
        for (var i = 0; i < 600; i++)
        {
            session.Step(0.02);
            var p = BodyFixed(session);
            minAlt = System.Math.Min(minAlt, p.Magnitude - Radius);
            var r = session.LastFacilityProbeResult;
            touched |= r?.Contacts.Count > 0;
            if (r is not null && (r.Contacts.Count > 0 || i % 100 == 0 || session.IsCrashed) && log.Length < 3000)
                log.AppendLine($"{i}: alt {p.Magnitude - Radius - altStart:F3} ahead {Vec3.Dot(p - start, dir):F2} contacts {r.Contacts.Count} " +
                    $"loaded {session.LastContactSummary.LoadedContactCount} crashed {session.IsCrashed} {session.LastContactDecision}");
            if (session.IsCrashed)
                break;
        }

        var end = BodyFixed(session);
        session.TryPrimaryPhys(out _, out var endBody);
        var theta = endBody.RotationAngleAt(session.UniversalTime);
        var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * session.EffectiveAttitude).Normalized;
        var tilt = Vec3.Dot(attitude.Rotate(Vec3.UnitZ), end.Normalized);
        var summary = $"{log}touched {touched}, minAlt {minAlt - altStart:F3} rel, end alt {end.Magnitude - Radius - altStart:F3}, nose.up {tilt:F3}, crashed {session.IsCrashed}, landed {session.IsLanded}";
        var held = touched && !session.IsCrashed && session.IsLanded && minAlt - altStart > -0.15 && tilt > 0.95;
        return held ? "" : summary;
    }

    private static void Hold(params Box[] boxes)
    {
        var result = Run(boxes);
        Assert.True(result == "", "\n" + result);
    }

    [Fact]
    public void Rover_driving_into_a_tall_wall_skewed_wall_or_off_centre_pillar_or_straddling_a_low_footing_keeps_its_height_and_stays_upright()
    {
        // A tall wall the rover drives into.
        Hold(new Box("wall", 5.0, 0, 0, 1.0, 200, 200));
        // The same wall turned 35 degrees to the heading.
        Hold(new Box("wall", 5.0, 0, 0, 1.0, 200, 200, 35));
        // A pillar off the centre line.
        Hold(new Box("pillar", 5.0, 1.1, 0, 1.0, 1.0, 200));
        // A building's footing 0.8 m high and 1 m wide between the wheel tracks (plan 737: the sweep tests the body by its own box, which clears a 0.55 m footing).
        Hold(new Box("footing", 5.0, 0, 0.4, 0.5, 0.5, 0.4));
    }

    [Fact]
    public void Rover_brushing_a_wall_with_a_low_plinth_keeps_its_height_and_stays_upright() =>
        Hold(new Box("wall", 5.0, 0, 0, 1.0, 200, 200), new Box("plinth", 3.5, 0, 0.15, 0.5, 200, 0.15));

    [Fact]
    public void A_support_report_of_a_surface_the_wheels_do_not_stand_on_does_not_take_the_wheels_off_the_ground()
    {
        // The probe's support cast under the body found a facility surface 0.8 m above the terrain (a footing beside the wheels, a ledge the
        // brushing fuselage hangs over). It is not a roof the wheels stand on: they still carry the craft, so the rigid hold must not take over
        // (it dropped the legs through the ground, which the wheels were standing on).
        var session = RoofWheels115Tests.CreateSlimBodyRover(0.6);
        for (var i = 0; i < 150; i++)
            session.Step(0.02);
        Assert.True(session.IsLanded);
        var rest = BodyFixed(session).Magnitude - Radius;
        for (var i = 0; i < 150; i++)
        {
            session.ReportSupportingSurface(Radius + 0.8);
            session.ReportFacilityContacts(Array.Empty<ObstacleContact>(), collisionReady: true);
            session.Step(0.02);
        }
        var alt = BodyFixed(session).Magnitude - Radius - rest;
        Assert.True(System.Math.Abs(alt) < 0.05, $"height changed by {alt:F3} m; {session.LastContactDecision}");
        Assert.Equal(4, session.LastContactSummary.LoadedContactCount);
        Assert.StartsWith("contact path", session.LastContactDecision);
    }

    [Fact]
    public void A_craft_resting_on_a_roof_by_its_body_alone_is_still_held_by_the_rigid_rest()
    {
        // The other side of the rule: no wheel carries the craft (legs retracted, wheel-less): a reported roof support is the rigid rest's, as before.
        var capsule = RoofWheels115Tests.CreateCapsule(20.9);
        for (var i = 0; i < 100; i++)
        {
            capsule.ReportSupportingSurface(Radius + 20.0);
            capsule.ReportFacilityContacts(Array.Empty<ObstacleContact>(), collisionReady: true);
            capsule.Step(0.02);
        }
        Assert.True(BodyFixed(capsule).Magnitude - Radius > 19.0, $"fell to {BodyFixed(capsule).Magnitude - Radius:F2} m");
    }
}
