// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 575: a person stepping out faces the camera's heading; the jetpack ramps up while a key is held.</summary>
public class EvaFacingRamp575Tests
{
    [Fact]
    public void FacingAlongCamera_TakesTheHorizontalPartOfTheCameraDirection()
    {
        var up = Vec3.UnitZ;
        var f = DemoFreePlaySession.FacingAlongCamera(up, new Vec3(0, 3, -4), new Vec3(1, 0, 0));
        Assert.InRange(Vec3.Dot(f, Vec3.UnitY), 1 - 1e-9, 1 + 1e-9);
        Assert.Equal(new Vec3(1, 0, 0), DemoFreePlaySession.FacingAlongCamera(up, null, new Vec3(1, 0, 0)));
        Assert.Equal(new Vec3(1, 0, 0), DemoFreePlaySession.FacingAlongCamera(up, new Vec3(0, 0, -1), new Vec3(1, 0, 0)));
    }

    [Theory]
    [InlineData(0.0, 1.0, 0.0)]
    [InlineData(0.7, 0.7, 0.1)]
    public void GoEva_PersonFacesTheCamera_OnTheGround(double cx, double cy, double cz)
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        session.EvaStartsOnLadder = false;
        var cam = new Vec3(cx, cy, cz).Normalized;
        session.EvaCameraForward = cam;
        Assert.Null(session.GoEva(name));
        session.TryPrimaryPhys(out var phys, out _);
        var up = phys.Position.Normalized;
        var want = (cam - up * Vec3.Dot(cam, up)).Normalized;
        var facing = session.EffectiveAttitude.Rotate(Vec3.UnitZ);
        Assert.InRange(Vec3.Dot(facing, want), 1 - 1e-6, 1 + 1e-6);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(180.0)]
    public void GoEva_InOrbit_HeadIsAlongTheCameraUp_HoweverTheCraftIsRolled(double rollDegrees)
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.True(session.DebugSetCircularOrbit(2, 100_000, out var message), message);
        for (var i = 0; i < 50; i++) session.Step(0.02);
        Assert.False(session.IsLanded);
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitZ, rollDegrees * System.Math.PI / 180.0));
        session.EvaStartsOnLadder = false;
        var camForward = new Vec3(0.3, 0.8, 0.1).Normalized;
        var camUp = (new Vec3(0.2, -0.1, 1.0) - camForward * Vec3.Dot(new Vec3(0.2, -0.1, 1.0), camForward)).Normalized;
        session.EvaCameraForward = camForward;
        session.EvaCameraUp = camUp;
        Assert.Null(session.GoEva(name));
        var att = session.EffectiveAttitude;
        Assert.True(Vec3.Dot(att.Rotate(Vec3.UnitY), camUp) > System.Math.Cos(3 * System.Math.PI / 180.0));
        Assert.True(Vec3.Dot(att.Rotate(Vec3.UnitZ), camForward) > System.Math.Cos(3 * System.Math.PI / 180.0));
    }

    [Fact]
    public void Ramp_TapIsSmall_HoldReachesFull_ReleaseDropsAtOnce()
    {
        var ramp = new EvaJetpackRamp();
        var tap = ramp.Apply(new EvaInput(Forward: 1), 0.02);
        Assert.InRange(tap.Forward, EvaJetpackRamp.StartFraction - 1e-9, EvaJetpackRamp.StartFraction + 1e-9);

        var ramp2 = new EvaJetpackRamp();
        var integral = 0.0;
        for (var i = 0; i < 5; i++) integral += ramp2.Apply(new EvaInput(Forward: 1), 0.02).Forward * 0.02; // 0.1 s tap
        Assert.True(integral < 0.1 * 0.4, "a 0.1 s tap gives well under half the full impulse");

        var ramp3 = new EvaJetpackRamp();
        var last = 0.0;
        for (var i = 0; i < 100; i++) last = ramp3.Apply(new EvaInput(Forward: 1), 0.02).Forward; // 2 s hold
        Assert.InRange(last, 1 - 1e-9, 1 + 1e-9);
        Assert.Equal(0.0, ramp3.Apply(EvaInput.None, 0.02).Forward);
        Assert.InRange(ramp3.Apply(new EvaInput(Forward: 1), 0.02).Forward, EvaJetpackRamp.StartFraction - 1e-9, EvaJetpackRamp.StartFraction + 1e-9);
        Assert.InRange(ramp3.Apply(new EvaInput(Forward: -1), 0.02).Forward, -EvaJetpackRamp.StartFraction - 1e-9, -EvaJetpackRamp.StartFraction + 1e-9);
    }
}
