// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1485: a flight is simulated in fixed physics ticks, so the same inputs end in the same state at any frame rate. The fixture follows "Writing a flight test":
/// a physics config, a pad launch, and tanks with real fuel mass (400000 units at 5 g/unit is 2 t, about 30 s of this engine).
/// </summary>
public class FixedTickFlightTests
{
    private const string PartsText = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
        }

        PART
        {
            name = test.engine
            title = Test Engine
            category = Engine
            mass = 1.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 200
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 0.9
                }
                atmosphereCurve
                {
                    key = 0 300
                }
            }
            RESOURCE
            {
                name = LiquidFuel
                amount = 400000
                maxAmount = 400000
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    internal static DemoFreePlaySession Session(double tickHz = 50.0)
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-tick-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "tick.craft");
        System.IO.File.WriteAllText(craftPath, GimbalEndToEndTests.GimballedCraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 0,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
        session.SetPhysicsTick(tickHz);
        return session;
    }

    private static (double X, double Y, double Z, double Vx, double Vy, double Vz, double Ut, double Mass) Fly(double fps, double throttle, double seconds = 5.0)
    {
        var session = Session();
        session.SetControls(session.CurrentControls with { Throttle = throttle });
        var frames = (int)System.Math.Round(seconds * fps);
        for (var i = 0; i < frames; i++)
            session.StepFrame(1.0 / fps, 1.0);
        Assert.Equal((int)System.Math.Round(seconds / session.PhysicsTickSeconds), session.PhysicsTicksTotal);
        var phys = session.PrimaryPhysics!.Value;
        return (phys.Position.X, phys.Position.Y, phys.Position.Z, phys.Velocity.X, phys.Velocity.Y, phys.Velocity.Z, phys.UniversalTime, phys.Mass);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.0)]
    public void The_same_flight_ends_in_the_same_state_at_every_frame_rate(double throttle)
    {
        var reference = Fly(60.0, throttle);
        foreach (var fps in new[] { 30.0, 144.0, 300.0 })
            Assert.Equal(reference, Fly(fps, throttle));
    }

    [Fact]
    public void A_powered_ascent_actually_leaves_the_pad()
    {
        var session = Session();
        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        var start = session.PrimaryPhysics!.Value.Position.Magnitude;
        for (var i = 0; i < 250; i++)
            session.StepFrame(0.02, 1.0);
        Assert.True(session.PrimaryPhysics!.Value.Position.Magnitude - start > 10.0, "the fixture never left the pad, so the comparison above says nothing");
    }

    [Fact]
    public void A_frame_with_no_tick_does_not_step_and_one_with_two_ticks_steps_twice()
    {
        var session = Session();
        session.StepFrame(0.02, 1.0); // seeds the clock
        var ut = session.UniversalTime;
        Assert.Equal(0, session.StepFrame(0.005, 1.0));
        Assert.Equal(ut, session.UniversalTime, 1e-12);
        Assert.Equal(2, session.StepFrame(0.045, 1.0));
        Assert.Equal(ut + 0.04, session.UniversalTime, 1e-9);
        // A reset after a hold gives no catch-up.
        session.StepFrame(0.015, 1.0);
        session.ResetPhysicsClock();
        var afterReset = session.UniversalTime;
        Assert.Equal(0, session.StepFrame(0.005, 1.0));
        Assert.Equal(afterReset, session.UniversalTime, 1e-12);
    }

    [Fact]
    public void A_stage_press_survives_a_frame_without_a_tick_and_fires_once_over_two_ticks()
    {
        var session = Session();
        session.StepFrame(0.02, 1.0);
        var serial = session.StagingSerial;
        session.SetControls(session.CurrentControls with { StageRequested = true });
        Assert.Equal(0, session.StepFrame(0.003, 1.0)); // no tick this frame
        // the next frame's controls say "not pressed": the press must not be erased
        session.SetControls(session.CurrentControls with { StageRequested = false });
        Assert.True(session.CurrentControls.StageRequested);
        Assert.Equal(2, session.StepFrame(0.04, 1.0)); // two ticks: consumed by the first
        Assert.False(session.CurrentControls.StageRequested);
        Assert.Equal(serial + 1, session.StagingSerial);
    }

    [Fact]
    public void Rails_warp_keeps_one_step_per_frame_and_does_not_use_the_accumulator()
    {
        var session = Session();
        session.StepFrame(0.02, 1.0);
        var ut = session.UniversalTime;
        Assert.Equal(1, session.StepFrame(0.005, 100.0));
        Assert.Equal(ut + 0.5, session.UniversalTime, 1e-6);
        Assert.Null(session.RenderBlendAlpha);
    }

    [Fact]
    public void Physics_warp_runs_n_base_ticks_and_exposes_stretch_and_slowdown()
    {
        var session = Session();
        // 60 fps at 5x: 83 ms of sim = 4.2 base ticks, no stretch.
        session.StepFrame(1.0 / 60.0, 5.0);
        Assert.False(session.PhysicsTicksStretched);
        Assert.False(session.PhysicsTimeSlowed);
        // 30 fps at 5x: 8.3 base ticks do not fit under the cap: five stretched ticks.
        session.StepFrame(1.0 / 30.0, 5.0);
        Assert.Equal(5, session.PhysicsTicksLastFrame);
        Assert.True(session.PhysicsTicksStretched);
        Assert.False(session.PhysicsTimeSlowed);
        // 10 fps at 5x: beyond the stretch, the rate drops.
        session.StepFrame(0.1, 5.0);
        Assert.True(session.PhysicsTimeSlowed);
        Assert.True(session.PhysicsActualRate < 5.0);
        Assert.Equal(5.0, session.PhysicsTargetRate, 1e-12);
    }

    [Theory]
    [InlineData(30.0)]
    [InlineData(100.0)]
    public void Other_tick_rates_agree_with_50_hz_within_a_physics_tolerance_at_10_seconds(double hz)
    {
        static (double Alt, double Speed) Run(double tickHz)
        {
            var s = Session(tickHz);
            s.SetControls(s.CurrentControls with { Throttle = 1.0 });
            var frames = (int)System.Math.Round(10.0 * 200.0);
            for (var i = 0; i < frames; i++)
                s.StepFrame(1.0 / 200.0, 1.0);
            var p = s.PrimaryPhysics!.Value;
            return (p.Position.Magnitude, p.Velocity.Magnitude);
        }
        var reference = Run(50.0);
        var other = Run(hz);
        Assert.Equal(reference.Alt, other.Alt, 3.0);
        Assert.Equal(reference.Speed, other.Speed, 1.0);
    }
}
