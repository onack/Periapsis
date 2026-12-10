// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 462: a person nobody controls goes through plan 442's ragdoll too: thrown or fallen hard they tumble, lie still, stand up after the recover time and are held as an idle person is.</summary>
public class EvaUncontrolledTumble462Tests
{
    private readonly ITestOutputHelper _output;

    public EvaUncontrolledTumble462Tests(ITestOutputHelper output) => _output = output;

    /// <summary>Steps until the person (vessel 1) is no longer limp; returns the seconds they were limp (-1 when they never stood within <paramref name="maxSeconds"/>).</summary>
    private static double LimpSeconds(DemoFreePlaySession s, double maxSeconds)
    {
        var limp = 0.0;
        var dt = 0.02;
        for (var t = 0.0; t < maxSeconds; t += dt)
        {
            s.Step(dt);
            if (s.IsPersonThrown(1))
                limp += dt;
            else if (limp > 0)
                return limp;
        }
        return -1;
    }

    [Fact]
    public void A_person_thrown_by_a_vessel_tumbles_then_stands_up_after_the_recover_time_and_is_held()
    {
        var (s, personBf, direction) = EvaVesselHit454Tests.PodControlledPersonStanding();
        EvaVesselHit454Tests.DriveAtThePerson(s, personBf, direction, 7.0);
        Assert.True(s.IsPersonThrown(1));
        var limp = LimpSeconds(s, 60);
        _output.WriteLine($"limp for {limp:F2} s");
        Assert.True(limp >= s.EvaRagdollSettings.RecoverSeconds, "they lie at rest for the recover time at least before they stand");
        Assert.False(s.IsPersonThrown(1));
        Assert.False(s.CrewMotionOf(1).Limp);
        Assert.NotNull(s.World.Vessels[1].LandedBodyFixed);

        // Once they have stood up they hold their position, and stand upright.
        var held = s.World.Vessels[1].LandedBodyFixed!.Value;
        for (var i = 0; i < 500; i++)
            s.Step(0.02);
        Assert.NotNull(s.World.Vessels[1].LandedBodyFixed);
        Assert.True((s.World.Vessels[1].LandedBodyFixed!.Value - held).Magnitude < 1e-6, "an idle person does not drift");
        s.TryPrimaryPhys(out _, out var body);
        var theta = body.RotationAngleAt(s.UniversalTime);
        var attitudeBf = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * s.World.Vessels[1].Attitude!.Value).Normalized;
        var upDot = Vec3.Dot(attitudeBf.Rotate(Vec3.UnitY), held.Normalized);
        Assert.True(upDot > 0.99, $"their head is up (dot {upDot:F3})");
    }

    [Fact]
    public void A_person_nobody_controls_who_falls_hard_goes_limp_and_stands_up()
    {
        var (s, personBf, _) = EvaVesselHit454Tests.PodControlledPersonStanding();
        DropPerson(s, personBf, 1.5, 8.0);
        var limpSeen = false;
        for (var i = 0; i < 100 && !limpSeen; i++)
        {
            s.Step(0.02);
            limpSeen = s.IsPersonThrown(1);
        }
        Assert.True(limpSeen, "about 9.6 m/s on landing is above twice the stumble speed");
        Assert.True(LimpSeconds(s, 60) >= s.EvaRagdollSettings.RecoverSeconds);
        Assert.NotNull(s.World.Vessels[1].LandedBodyFixed);
    }

    [Fact]
    public void A_person_nobody_controls_who_lands_softly_is_held_at_once()
    {
        var (s, personBf, _) = EvaVesselHit454Tests.PodControlledPersonStanding();
        DropPerson(s, personBf, 1.0, 2.0);
        for (var i = 0; i < 200; i++)
        {
            s.Step(0.02);
            Assert.False(s.IsPersonThrown(1));
        }
        Assert.NotNull(s.World.Vessels[1].LandedBodyFixed);
    }

    [Fact]
    public void Standing_persons_cost_no_ragdoll_state_and_only_the_limp_one_is_tracked()
    {
        var (s, personBf, direction) = EvaVesselHit454Tests.PodControlledPersonStanding();
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        Assert.False(s.IsPersonThrown(1));
        EvaVesselHit454Tests.DriveAtThePerson(s, personBf, direction, 7.0);
        Assert.True(s.IsPersonThrown(1));
        Assert.False(s.IsPersonThrown(0), "the controlled craft is not a person in the limp table");
    }

    /// <summary>Lets person 1 go <paramref name="height"/> m above where they stand, moving down at <paramref name="speed"/> m/s (relative to the ground).</summary>
    private static void DropPerson(DemoFreePlaySession s, Vec3 personBf, double height, double speed)
    {
        s.TryPrimaryPhys(out var pod, out var body);
        var th = body.RotationAngleAt(pod.UniversalTime);
        var up = personBf.Normalized;
        var startBf = personBf + up * height;
        var start = BodyFixedFrame.ToInertial(startBf, th);
        var velocity = BodyFixedFrame.SurfaceVelocity(start, body.RotationPeriod) + BodyFixedFrame.ToInertial(up * -speed, th);
        s.World.SetLandedBodyFixed(1, null);
        s.World.ReplaceVessel(1, new PhysicsState(body.Id, start, velocity, pod.UniversalTime, 94.0).ToRails(body.Mu, s.World.Vessels[1].Vessel.Name));
    }
}
