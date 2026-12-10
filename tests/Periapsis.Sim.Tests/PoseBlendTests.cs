// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1485: the picture between two physics ticks is the blend of the last two.</summary>
public class PoseBlendTests
{
    private static DemoFreePlaySession Flying()
    {
        var session = FixedTickFlightTests.Session();
        session.InterpolateRender = true;
        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 100; i++)
            session.StepFrame(0.02, 1.0);
        return session;
    }

    private static Vec3 Home(RenderFrameSnapshot frame)
    {
        foreach (var body in frame.Bodies)
        {
            if (body.Id == 2)
                return body.CameraLocalPositionExact;
        }
        throw new Xunit.Sdk.XunitException("the home body is not in the frame");
    }

    [Fact]
    public void Slerp_goes_the_shorter_way_and_halves_the_angle()
    {
        var a = Quat.Identity;
        var b = Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2.0);
        var half = Quat.Slerp(a, b, 0.5);
        var expected = Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 4.0);
        Assert.Equal(expected.Z, half.Z, 1e-9);
        Assert.Equal(expected.W, half.W, 1e-9);
        // the same rotation written with the opposite sign must not spin the long way round
        var negated = new Quat(-b.X, -b.Y, -b.Z, -b.W);
        var viaNegated = Quat.Slerp(a, negated, 0.5);
        Assert.Equal(System.Math.Abs(expected.Z), System.Math.Abs(viaNegated.Z), 1e-9);
        Assert.Equal(1.0, System.Math.Sqrt(viaNegated.X * viaNegated.X + viaNegated.Y * viaNegated.Y + viaNegated.Z * viaNegated.Z + viaNegated.W * viaNegated.W), 1e-9);
        Assert.Equal(0.0, Quat.Slerp(a, a, 0.3).Z, 1e-12);
    }

    [Fact]
    public void Half_way_is_the_middle_of_the_earlier_and_the_current_state()
    {
        var session = Flying();
        Assert.Equal(1, session.StepFrame(0.03, 1.0)); // one tick, half a tick left over
        Assert.Equal(0.5, session.RenderBlendAlpha!.Value, 1e-6);

        var current = session.CaptureFrame();
        var earlier = session.CaptureFrame(blendAlpha: 0.0);
        var middle = session.CaptureFrame(blendAlpha: session.RenderBlendAlpha);

        Assert.Equal(current.UniversalTime - 0.02, earlier.UniversalTime, 1e-9);
        Assert.Equal(current.UniversalTime - 0.01, middle.UniversalTime, 1e-9);
        var c = Home(current);
        var e = Home(earlier);
        var m = Home(middle);
        Assert.True((c - e).Magnitude > 0.01, "the craft did not move between the two ticks, so the blend says nothing");
        var expected = (c + e) * 0.5;
        Assert.True((m - expected).Magnitude < 1e-6, $"blend {m} is not the middle {expected}");
    }

    [Fact]
    public void Alpha_one_no_alpha_and_a_teleport_are_the_current_state_exactly()
    {
        var session = Flying();
        session.StepFrame(0.03, 1.0);
        var current = session.CaptureFrame();
        Assert.Equal(Home(current), Home(session.CaptureFrame(blendAlpha: 1.0)));
        Assert.Equal(current.UniversalTime, session.CaptureFrame(blendAlpha: 1.0).UniversalTime, 1e-12);

        // A teleport of the primary is drawn at its new place, not swept across.
        var phys = session.PrimaryPhysics!.Value;
        session.SetPrimaryPhysics(phys with { Position = phys.Position + new Vec3(0, 0, 50_000.0) });
        var teleported = session.CaptureFrame();
        var asked = session.CaptureFrame(blendAlpha: 0.5);
        Assert.Equal(teleported.UniversalTime, asked.UniversalTime, 1e-12);
        Assert.Equal(Home(teleported), Home(asked));
    }

    [Fact]
    public void A_step_outside_the_clock_or_a_reset_clears_the_earlier_pose_and_rails_warp_draws_the_current_state()
    {
        var session = Flying();
        session.StepFrame(0.03, 1.0);
        session.Step(0.02); // a step by hand (a test, the hub): no earlier pose is kept for it
        var current = session.CaptureFrame();
        var asked = session.CaptureFrame(blendAlpha: 0.0);
        Assert.Equal(current.UniversalTime, asked.UniversalTime, 1e-12);
        Assert.Equal(Home(current), Home(asked));

        session.StepFrame(0.03, 1.0);
        session.ResetPhysicsClock();
        Assert.Equal(session.CaptureFrame().UniversalTime, session.CaptureFrame(blendAlpha: 0.0).UniversalTime, 1e-12);
        session.StepFrame(0.02, 100.0);
        Assert.Null(session.RenderBlendAlpha);
    }

    [Fact]
    public void Interpolation_is_off_unless_asked_for()
    {
        var session = FixedTickFlightTests.Session();
        session.StepFrame(0.03, 1.0);
        Assert.Null(session.RenderBlendAlpha);
    }
}
