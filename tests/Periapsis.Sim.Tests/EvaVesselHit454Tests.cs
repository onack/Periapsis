// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 454: a vessel driven into a person outside throws them above the install's stumble speed and kills them above the fatal speed; a person carried along, on a ladder or standing on it is not struck.</summary>
public class EvaVesselHit454Tests
{
    private readonly ITestOutputHelper _output;

    public EvaVesselHit454Tests(ITestOutputHelper output) => _output = output;

    private static readonly EvaRagdoll.Settings Settings = EvaRagdoll.Settings.Default;
    private static readonly Vec3 Up = Vec3.UnitY;
    private static readonly Vec3 Toward = Vec3.UnitX; // vessel to person

    // ---- the rule ------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(2.0, EvaVesselHit.Outcome.None)]
    [InlineData(3.4, EvaVesselHit.Outcome.None)]
    [InlineData(3.6, EvaVesselHit.Outcome.Stumble)]
    [InlineData(12.1, EvaVesselHit.Outcome.Fatal)]
    public void The_closing_speed_picks_none_stumble_or_fatal(double speed, EvaVesselHit.Outcome expected) =>
        Assert.Equal(expected, EvaVesselHit.Classify(Toward * speed, Vec3.Zero, Toward, Up, Settings));

    [Fact]
    public void A_person_carried_along_standing_on_top_or_separating_is_not_struck()
    {
        // Both move at 30 m/s: no relative speed.
        Assert.Equal(EvaVesselHit.Outcome.None, EvaVesselHit.Classify(Toward * 30, Toward * 30, Toward, Up, Settings));
        // The person is faster than the vessel: they separate.
        Assert.Equal(EvaVesselHit.Outcome.None, EvaVesselHit.Classify(Toward * 5, Toward * 20, Toward, Up, Settings));
        // The vessel is below the person (the normal from the vessel points up): a roof, not a hit, however fast the roof moves under them.
        Assert.Equal(EvaVesselHit.Outcome.None, EvaVesselHit.Classify(Up * 9, Vec3.Zero, Up, Up, Settings));
    }

    [Fact]
    public void The_vessels_reaction_is_small_for_a_light_person_and_the_momentum_is_kept()
    {
        var (dvVessel, dvPerson) = EvaVesselHit.Impulse(2000.0, 94.0, Toward, 8.0);
        _output.WriteLine($"vessel {dvVessel.X:F3} m/s, person {dvPerson.X:F3} m/s");
        Assert.True(dvVessel.X < 0 && dvVessel.X > -0.5, "a two tonne vessel hardly notices");
        Assert.True(dvPerson.X > 8.0, "the person leaves faster than the vessel's speed");
        Assert.Equal(0.0, 2000.0 * dvVessel.X + 94.0 * dvPerson.X, 1e-6);
        Assert.Equal(Vec3.Zero, EvaVesselHit.Impulse(2000.0, 94.0, Toward, -1.0).Vessel);
    }

    // ---- in a session --------------------------------------------------------------------------------------------------------------------

    /// <summary>The pod is controlled and the person stands 5 m from it, held on the ground (so the person is vessel 1).</summary>
    internal static (DemoFreePlaySession S, Vec3 PersonBf, Vec3 Direction) PodControlledPersonStanding()
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        Assert.Null(s.GoEva(s.PrimaryCrew.Values.Single().Single()));
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        // Walk the person a few metres off so the pod and they are apart.
        s.SetEvaInputOverride(new EvaInput(Forward: 1), 150);
        for (var i = 0; i < 150; i++)
            s.Step(0.02);
        Assert.True(s.EvaOnGround);
        Assert.Null(s.SwitchControlTo(1));
        Assert.Equal(Periapsis.Sim.World.VesselKind.Craft, s.PrimaryKind);
        Assert.NotNull(s.World.Vessels[1].LandedBodyFixed);
        var personBf = s.World.Vessels[1].LandedBodyFixed!.Value;
        s.TryPrimaryPhys(out var pod, out var body);
        var podBf = BodyFixedFrame.FromInertial(pod.Position, body.RotationAngleAt(pod.UniversalTime));
        var offset = personBf - podBf;
        var up = personBf.Normalized;
        var direction = (offset - up * Vec3.Dot(offset, up)).Normalized;
        Assert.True(offset.Magnitude > 1.0);
        return (s, personBf, direction);
    }

    /// <summary>Flies the controlled pod at the standing person at <paramref name="speed"/> m/s from 4 m away, a little off the ground; steps until a result or 2 s.</summary>
    internal static void DriveAtThePerson(DemoFreePlaySession s, Vec3 personBf, Vec3 direction, double speed)
    {
        s.TryPrimaryPhys(out var pod, out var body);
        var th = body.RotationAngleAt(pod.UniversalTime);
        var up = personBf.Normalized;
        var restRadius = BodyFixedFrame.FromInertial(pod.Position, th).Magnitude;
        var startBf = ((personBf - direction * 3.0).Normalized * (restRadius + 0.35));
        var start = BodyFixedFrame.ToInertial(startBf, th);
        var velocity = BodyFixedFrame.SurfaceVelocity(start, body.RotationPeriod) + BodyFixedFrame.ToInertial(direction * speed, th);
        s.SetPrimaryPhysics(new PhysicsState(body.Id, start, velocity, pod.UniversalTime, pod.Mass));
        for (var i = 0; i < 100 && s.PersonsThrownByVessels + s.PersonsKilledByVessels == 0; i++)
            s.Step(0.02);
    }

    [Fact]
    public void A_vessel_driven_into_a_standing_person_above_the_stumble_speed_throws_them_and_barely_slows()
    {
        var (s, personBf, direction) = PodControlledPersonStanding();
        DriveAtThePerson(s, personBf, direction, 7.0);
        Assert.Equal(1, s.PersonsThrownByVessels);
        Assert.Equal(0, s.PersonsKilledByVessels);
        Assert.True(s.IsPersonThrown(1));
        Assert.True(s.CrewMotionOf(1).Limp);
        Assert.Null(s.World.Vessels[1].LandedBodyFixed); // let go of the ground
        s.TryPrimaryPhys(out var pod, out var body);
        var speedAfter = BodyFixedFrame.FromInertial(pod.Velocity - BodyFixedFrame.SurfaceVelocity(pod.Position, body.RotationPeriod), body.RotationAngleAt(pod.UniversalTime)).Magnitude;
        _output.WriteLine($"pod speed after {speedAfter:F2} m/s");
        Assert.True(speedAfter > 5.5, "a pod of tonnes is hardly slowed by a person");

        // The thrown person comes down, tumbles, lies still and stands up (plan 462), is held again and no longer drawn limp.
        for (var i = 0; i < 1500; i++)
            s.Step(0.02);
        Assert.False(s.IsPersonThrown(1));
        Assert.NotNull(s.World.Vessels[1].LandedBodyFixed);
    }

    [Fact]
    public void A_vessel_driven_into_a_standing_person_above_the_fatal_speed_kills_them()
    {
        var (s, personBf, direction) = PodControlledPersonStanding();
        var count = s.World.Vessels.Count;
        DriveAtThePerson(s, personBf, direction, 20.0);
        Assert.Equal(1, s.PersonsKilledByVessels);
        Assert.Equal(0, s.PersonsThrownByVessels);
        Assert.Equal(count - 1, s.World.Vessels.Count);
    }

    [Fact]
    public void A_slow_bump_does_not_throw_a_standing_person()
    {
        var (s, personBf, direction) = PodControlledPersonStanding();
        DriveAtThePerson(s, personBf, direction, 1.5);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        Assert.Equal(0, s.PersonsThrownByVessels);
        Assert.Equal(0, s.PersonsKilledByVessels);
        Assert.False(s.IsPersonThrown(1));
        Assert.NotNull(s.World.Vessels[1].LandedBodyFixed);
    }

    /// <summary>The person is controlled and the pod (vessel 1) is set flying at them: it is unpacked from its rails record.</summary>
    private static void PodFliesAtControlledPerson(DemoFreePlaySession s, double speed)
    {
        s.TryPrimaryPhys(out var person, out var body);
        var th = body.RotationAngleAt(person.UniversalTime);
        var personBf = BodyFixedFrame.FromInertial(person.Position, th);
        var up = personBf.Normalized;
        var reference = Vec3.Cross(up, Vec3.UnitZ).Normalized;
        var restRadius = s.World.Vessels[1].LandedBodyFixed!.Value.Magnitude;
        var startBf = (personBf - reference * 3.0).Normalized * (restRadius + 0.35);
        var start = BodyFixedFrame.ToInertial(startBf, th);
        var velocity = BodyFixedFrame.SurfaceVelocity(start, body.RotationPeriod) + BodyFixedFrame.ToInertial(reference * speed, th);
        var mass = s.World.Vessels[1].Inventory?.TotalMassKg ?? 800;
        s.World.SetLandedBodyFixed(1, null);
        s.World.ReplaceVessel(1, new PhysicsState(body.Id, start, velocity, person.UniversalTime, mass).ToRails(body.Mu, s.World.Vessels[1].Vessel.Name));
    }

    private static DemoFreePlaySession PersonControlled()
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        Assert.Null(s.GoEva(s.PrimaryCrew.Values.Single().Single()));
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        Assert.True(s.EvaOnGround);
        return s;
    }

    [Fact]
    public void A_vessel_running_into_the_controlled_person_above_the_stumble_speed_makes_them_limp()
    {
        var s = PersonControlled();
        PodFliesAtControlledPerson(s, 7.0);
        var limp = false;
        for (var i = 0; i < 100 && !limp; i++)
        {
            s.Step(0.02);
            limp = s.EvaLimp;
        }
        Assert.True(limp, "the person should be thrown");
        Assert.False(s.IsCrashed);
    }

    [Fact]
    public void A_vessel_running_into_the_controlled_person_above_the_fatal_speed_kills_them()
    {
        var s = PersonControlled();
        PodFliesAtControlledPerson(s, 20.0);
        for (var i = 0; i < 100 && !s.IsCrashed; i++)
            s.Step(0.02);
        Assert.True(s.IsCrashed);
    }

    [Fact]
    public void A_vessel_bumping_the_controlled_person_under_the_stumble_speed_does_not_throw_them()
    {
        var s = PersonControlled();
        PodFliesAtControlledPerson(s, 2.0);
        for (var i = 0; i < 200; i++)
        {
            s.Step(0.02);
            Assert.False(s.EvaLimp);
        }
    }
}
