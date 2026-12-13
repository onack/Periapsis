// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 442: the person outside goes limp when they hit something at speed, tumbles with no control and stands up after lying still.</summary>
public class EvaRagdoll442Tests
{
    private readonly ITestOutputHelper _output;

    public EvaRagdoll442Tests(ITestOutputHelper output) => _output = output;

    private static readonly EvaRagdoll.Settings Settings = EvaRagdoll.Settings.Default;
    private static readonly Vec3 Up = Vec3.UnitY;
    private static readonly Vec3 Gravity = new(0, -9.81, 0);

    [Theory]
    [InlineData(3.4, false)]
    [InlineData(3.6, true)]
    [InlineData(11.9, true)]
    public void A_hit_above_the_stumble_speed_throws_them(double speed, bool limp) =>
        Assert.Equal(limp, EvaRagdoll.Triggers(speed, Settings));

    private static EvaRagdoll.Step Run(EvaRagdoll.State state, ref Vec3 position, ref Vec3 velocity, ref Quat attitude, double seconds, out bool recovered, out double recoveredAt)
    {
        var step = default(EvaRagdoll.Step);
        recovered = false;
        recoveredAt = -1;
        var ground = new Vec3(0, 0, 0);
        for (var i = 0; i < (int)(seconds / 0.02); i++)
        {
            step = EvaRagdoll.Advance(state, position, velocity, attitude, Gravity, ground, Up, 0.02, Settings);
            state = step.State;
            position = step.Position;
            velocity = step.Velocity;
            attitude = step.Attitude;
            if (step.Recovered && !recovered)
            {
                recovered = true;
                recoveredAt = (i + 1) * 0.02;
                break; // standing: the session stops calling the limp step
            }
        }
        return step;
    }

    [Fact]
    public void A_thrown_person_tumbles_comes_to_rest_and_stands_up_after_the_recover_time()
    {
        var position = new Vec3(0, EvaMotion.RadiusMetres + 0.2, 0);
        var velocity = new Vec3(6, -4, 0);
        var attitude = Quat.Identity;
        var state = EvaRagdoll.Begin(velocity, Up, Vec3.UnitZ);
        Assert.True(state.Limp);
        Assert.True(state.Spin.Magnitude >= EvaRagdoll.Tuning.MinSpin - 1e-9);

        var step = Run(state, ref position, ref velocity, ref attitude, 20.0, out var recovered, out var at);
        _output.WriteLine($"recovered at {at:F2} s, speed {velocity.Magnitude:F3}, height {position.Y:F3}");
        Assert.True(recovered);
        Assert.False(step.State.Limp);
        Assert.True(at > Settings.RecoverSeconds, "they lie still for the recover time first");
        Assert.True(at < 15.0);
        Assert.InRange(position.Y, EvaMotion.RadiusMetres - 0.01, EvaMotion.RadiusMetres + 0.01);
    }

    [Fact]
    public void The_recovery_clock_does_not_start_while_sliding_or_in_the_air_and_the_spin_goes_on_in_the_air()
    {
        // Still sliding on the ground: friction takes a few seconds to bring this under the rest speed.
        var position = new Vec3(0, EvaMotion.RadiusMetres, 0);
        var velocity = new Vec3(20, 0, 0);
        var state = EvaRagdoll.Begin(velocity, Up, Vec3.UnitZ);
        var step = EvaRagdoll.Advance(state, position, velocity, Quat.Identity, Gravity, new Vec3(0, 0, 0), Up, 0.02, Settings);
        Assert.True(step.State.Limp);
        Assert.Equal(0.0, step.State.RestSeconds, 1e-12);

        // In the air: no contact, no clock, and the spin goes on.
        var airborne = EvaRagdoll.Begin(new Vec3(1, 0, 0), Up, Vec3.UnitZ);
        var aloft = EvaRagdoll.Advance(airborne, new Vec3(0, 50, 0), Vec3.Zero, Quat.Identity, Gravity, null, null, 0.02, Settings);
        Assert.False(aloft.Touching);
        Assert.Equal(0.0, aloft.State.RestSeconds, 1e-12);
        Assert.Equal(airborne.Spin.Magnitude, aloft.State.Spin.Magnitude, 1e-9);
    }

    [Fact]
    public void The_suit_spec_reads_the_installs_keys_and_keeps_defaults_without_them()
    {
        var catalogue = PartCatalogue.FromText(@"
PART
{
    name = kerbalEVA
    MODULE
    {
        name = KerbalEVA
        walkSpeed = 0.8
        strafeSpeed = 0.5
        runSpeed = 2.2
        helmetOffMinSafePressureAtm = 0.177
        helmetOffMinSafeTempK = 223
        helmetOffMaxSafeTempK = 333
        helmetOffMinSafePressureAtmMargin = 0.038
        helmetOffMinSafeTempKMargin = 10
        helmetOffMaxSafeTempKMargin = 10
        stumbleThreshold = 4.5
        recoverTime = 5
    }
}");
        Assert.True(EvaSuitSpec.TryRead(catalogue.Parts, out var spec));
        Assert.Equal(4.5, spec.StumbleThreshold, 1e-9);
        Assert.Equal(5.0, spec.RecoverTime, 1e-9);
        Assert.Equal(0.6, spec.RecoverThreshold, 1e-9); // not in the config: the default

        // The ragdoll's own defaults are the install's numbers.
        Assert.Equal(3.5, Settings.StumbleSpeed, 1e-9);
        Assert.Equal(0.6, Settings.RestSpeed, 1e-9);
        Assert.Equal(3.0, Settings.RecoverSeconds, 1e-9);
    }

    // ---- In a session -------------------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession Outside()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        for (var i = 0; i < 50; i++)
            session.Step(0.02);
        Assert.True(session.EvaOnGround);
        return session;
    }

    private static void DropFrom(DemoFreePlaySession s, double metres)
    {
        s.TryPrimaryPhys(out var now, out var body);
        var bf = BodyFixedFrame.FromInertial(now.Position, body.RotationAngleAt(now.UniversalTime));
        var inertial = BodyFixedFrame.ToInertial(bf + bf.Normalized * metres, body.RotationAngleAt(now.UniversalTime));
        s.SetPrimaryPhysics(new PhysicsState(body.Id, inertial, BodyFixedFrame.SurfaceVelocity(inertial, body.RotationPeriod), now.UniversalTime, now.Mass));
    }

    [Fact]
    public void A_hard_landing_throws_the_person_ignores_the_keys_and_they_stand_up_again()
    {
        var s = Outside();
        DropFrom(s, 4.0); // about 8.9 m/s on landing: above the stumble speed over the factor, under the fatal one
        var wasLimp = false;
        var airborneWhileLimp = false;
        var t = 0.0;
        while (t < 40 && !(wasLimp && !s.EvaLimp))
        {
            if (s.EvaLimp)
                s.SetEvaInputOverride(new EvaInput(Forward: 1, Turn: 1, Jump: 1), 1); // ignored while limp
            s.Step(0.02);
            t += 0.02;
            if (s.EvaLimp)
            {
                wasLimp = true;
                airborneWhileLimp |= !s.EvaOnGround;
                Assert.False(s.IsCrashed);
            }
        }
        _output.WriteLine($"limp {wasLimp}, recovered after {t:F1} s, on ground {s.EvaOnGround}, crashed {s.IsCrashed}");
        Assert.True(wasLimp, "a hard landing should throw them");
        Assert.False(s.EvaLimp, "they should have stood up");
        Assert.True(airborneWhileLimp, "while limp they are not standing under control");
        Assert.False(s.IsCrashed);
        for (var i = 0; i < 50; i++)
            s.Step(0.02);
        Assert.True(s.EvaOnGround);
    }

    private static Vec3 BodyFixedOf(DemoFreePlaySession s)
    {
        s.TryPrimaryPhys(out var phys, out var body);
        return BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
    }

    [Fact]
    public void A_small_drop_is_not_a_fall()
    {
        var s = Outside();
        DropFrom(s, 1.0); // 4.4 m/s: above the stumble speed itself, under the landing's two times it
        for (var i = 0; i < 200; i++)
        {
            s.Step(0.02);
            Assert.False(s.EvaLimp);
        }
        Assert.True(s.EvaOnGround);
    }

    [Fact]
    public void A_fatal_landing_still_kills_and_does_not_tumble()
    {
        var s = Outside();
        DropFrom(s, 9.0); // about 13 m/s: over the crash speed
        for (var i = 0; i < 150; i++)
            s.Step(0.02);
        Assert.True(s.IsCrashed);
        Assert.False(s.EvaLimp);
    }

    /// <summary>
    /// Plan 2333: the kerbal who dies in the fatal landing was the only one aboard the EVA vessel. The crash stays as the step declared it; when control
    /// moves on from the dead kerbal the EVA vessel goes with it, and the craft takes control without the crash.
    /// </summary>
    [Fact]
    public void Leaving_the_kerbal_who_died_on_eva_removes_their_vessel_and_the_crash_goes_with_it()
    {
        var s = Outside();
        var count = s.World.Vessels.Count;
        DropFrom(s, 9.0);
        for (var i = 0; i < 150; i++)
            s.Step(0.02);
        Assert.True(s.IsCrashed);
        Assert.Null(s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Crew);
        var craft = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == Periapsis.Sim.World.VesselKind.Craft);
        Assert.Null(s.SwitchControlTo(craft));
        Assert.Equal(count - 1, s.World.Vessels.Count);
        Assert.DoesNotContain(s.World.Vessels, v => v.Kind == Periapsis.Sim.World.VesselKind.Eva);
        Assert.False(s.IsCrashed);
        Assert.Equal(Periapsis.Sim.World.VesselKind.Craft, s.PrimaryKind);
    }
}
