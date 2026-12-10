// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1494: the physics tick follows what the flight needs. A session at 30 Hz high and 10 Hz low drops to 10 Hz in empty space after the 3 s hold, goes up at the very
/// frame a reason appears, and everything that is a feedback loop on the step (stability assist, a long burn) stays as good at the low rate as at a fixed 50 Hz.
/// Fixtures follow "Writing a flight test" (physics config, real fuel mass, one frame per call to <c>StepFrame</c>).
/// </summary>
public class DynamicPhysicsRateFlightTests
{
    private const double Fps = 60.0;

    private static DemoFreePlaySession OrbitSession(double highHz, double lowHz)
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        session.SetPhysicsRates(highHz, lowHz);
        return session;
    }

    private static void Frames(DemoFreePlaySession session, double seconds, double fps = Fps)
    {
        var frames = (int)System.Math.Round(seconds * fps);
        for (var i = 0; i < frames; i++)
            session.StepFrame(1.0 / fps, 1.0);
    }

    // ---- when the rate goes up and down ---------------------------------------------------------------------------------

    [Fact]
    public void A_craft_on_the_pad_keeps_the_high_rate_for_ever()
    {
        var session = FixedTickFlightTests.Session();
        session.SetPhysicsRates(30.0, 10.0);
        Frames(session, 8.0);
        Assert.True(session.IsLanded);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Assert.True(session.PhysicsRateReasons.HasFlag(PhysicsRateReason.Surface));
        Assert.Equal(0, session.PhysicsRateTransitionCount);
    }

    [Fact]
    public void Coasting_in_empty_space_drops_to_the_low_rate_after_three_seconds_and_input_brings_it_back_at_once()
    {
        var session = OrbitSession(30.0, 10.0);
        Frames(session, 2.8);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9); // inside the hold
        Frames(session, 0.5);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
        Assert.Equal(PhysicsRateReason.None, session.PhysicsRateReasons);
        Assert.Equal(0.1, session.PhysicsTickSeconds, 1e-9);
        var drop = session.PhysicsRateTransitions[^1];
        Assert.Equal(10.0, drop.Hz, 1e-9);

        // At the low rate a 16.7 ms frame is mostly without a tick: 6 ticks a second.
        var before = session.PhysicsTicksTotal;
        Frames(session, 2.0);
        Assert.InRange(session.PhysicsTicksTotal - before, 19, 21);

        // The first frame with a key held is already at the high rate (the tick length is chosen at the head of the frame).
        session.SetControls(session.CurrentControls with { PitchRate = 0.3 });
        session.StepFrame(1.0 / Fps, 1.0);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Assert.True(session.PhysicsRateReasons.HasFlag(PhysicsRateReason.Input));
        Assert.Equal(1.0 / 30.0, session.PhysicsTickSeconds, 1e-9);
        Assert.Equal(PhysicsRateReason.Input, session.PhysicsRateTransitions[^1].Reasons);

        // Releasing the key keeps it high for the hold, then it drops again.
        session.SetControls(session.CurrentControls with { PitchRate = 0.0 });
        Frames(session, 2.5);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Frames(session, 1.0);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
    }

    [Fact]
    public void A_stage_press_and_a_throttle_change_each_raise_the_rate()
    {
        var session = OrbitSession(30.0, 10.0);
        Frames(session, 4.0);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
        session.SetControls(session.CurrentControls with { Throttle = 0.5 });
        session.StepFrame(1.0 / Fps, 1.0);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Assert.True(session.PhysicsRateReasons.HasFlag(PhysicsRateReason.EngineSpool));
        // With the throttle left where it is, the reason ends (the engine here does not spool) and the hold runs out.
        // The throttle comes back to zero: the engine stops producing thrust (plan 1696: a burn is a reason of its own), the spool runs down, then the hold runs out.
        session.SetControls(session.CurrentControls with { Throttle = 0.0 });
        Frames(session, 10.0);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
        session.SetControls(session.CurrentControls with { StageRequested = true });
        session.StepFrame(1.0 / Fps, 1.0);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Assert.True(session.PhysicsRateReasons.HasFlag(PhysicsRateReason.Staging));
    }

    [Theory]
    [InlineData(40.0, true)]
    [InlineData(250.0, false)]
    [InlineData(1000.0, false)]
    public void A_docking_target_within_200_metres_keeps_the_high_rate_and_a_farther_one_does_not(double separation, bool high)
    {
        var session = TestCraftHelper.CreateSession(bodyId: 2, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-ratedock-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "dock.craft");
        System.IO.File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        Assert.True(session.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities, separationMetres: separation));
        session.SetPhysicsRates(30.0, 10.0);
        Frames(session, 8.0);
        Assert.Equal(high ? 30.0 : 10.0, session.PhysicsRateHz, 1e-9);
        Assert.Equal(high, session.PhysicsRateReasons.HasFlag(PhysicsRateReason.NearCraft));
    }

    [Fact]
    public void A_hinge_swinging_in_vacuum_keeps_the_high_rate_and_the_rate_drops_three_seconds_after_it_stops()
    {
        // Plan 1495: 200 km up on a circular orbit, no atmosphere, nothing near, no input: only the hinge is a reason.
        var session = ServoFlight432Tests.CreateSession(heightMetres: 200_000.0);
        var position = new Vec3(800_000.0, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(2, position, new Vec3(0, 0, System.Math.Sqrt(3.5316e12 / 800_000.0)), session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        session.SetPhysicsRates(30.0, 10.0);
        Frames(session, 4.0);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
        Assert.Equal(PhysicsRateReason.None, session.PhysicsRateReasons);

        // 90 degrees at 30 deg/s: about 3 s of travel. The rate is high from the frame after the first tick that moved the joint, and stays high.
        Assert.Null(session.ChangeServoSettings(ServoFlight432Tests.P, ServoFlight432Tests.Hinge, r => r with { Target = 90.0, Speed = 30.0 }));
        Frames(session, 0.4);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Assert.True(session.PhysicsRateReasons.HasFlag(PhysicsRateReason.Robotics));
        Assert.Equal(PhysicsRateReason.Robotics, session.PhysicsRateTransitions[^1].Reasons);
        Frames(session, 1.5);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Assert.True(session.GetServoInfo(ServoFlight432Tests.P, ServoFlight432Tests.Hinge)!.Value.Moving);

        // Let it reach the target, then follow the hold: still high 2.5 s after it stops, low after 3.5 s.
        while (session.GetServoInfo(ServoFlight432Tests.P, ServoFlight432Tests.Hinge)!.Value.Moving)
            Frames(session, 0.1);
        Frames(session, 0.5); // the last tick's flag clears with the first quiet tick
        Frames(session, 2.2);
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Frames(session, 1.5);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
        Assert.Equal(PhysicsRateReason.None, session.PhysicsRateReasons);
    }

    [Fact]
    public void Equal_rates_never_change_the_tick()
    {
        var session = OrbitSession(50.0, 50.0);
        Frames(session, 10.0);
        Assert.Equal(50.0, session.PhysicsRateHz, 1e-9);
        Assert.Equal(0, session.PhysicsRateTransitionCount);
        Assert.Equal(0.02, session.PhysicsTickSeconds, 1e-12);
    }

    [Fact]
    public void A_clock_reset_returns_to_the_high_rate()
    {
        var session = OrbitSession(30.0, 10.0);
        Frames(session, 4.0);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
        session.ResetPhysicsClock();
        Assert.Equal(30.0, session.PhysicsRateHz, 1e-9);
        Assert.Equal(1.0 / 30.0, session.PhysicsTickSeconds, 1e-9);
    }

    [Fact]
    public void The_stretched_and_slowed_flags_keep_their_meaning_at_the_low_rate()
    {
        var session = OrbitSession(30.0, 10.0);
        Frames(session, 4.0);
        Assert.Equal(10.0, session.PhysicsRateHz, 1e-9);
        // 1x at the low rate at 60 fps: neither flag, the actual rate is the target.
        Frames(session, 1.0);
        Assert.False(session.PhysicsTicksStretched);
        Assert.False(session.PhysicsTimeSlowed);
        Assert.Equal(1.0, session.PhysicsTargetRate, 1e-9);
        Assert.InRange(session.PhysicsActualRate, 0.9, 1.1);
        // A 0.5 s stall is dropped beyond the cap and shows as slowed.
        session.StepFrame(0.5, 1.0);
        Assert.True(session.PhysicsTimeSlowed);
    }

    // ---- accuracy at the low rate ------------------------------------------------------------------------------------

    private const string BurnPartsText = """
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

    private static DemoFreePlaySession BurnSession(double highHz, double lowHz)
    {
        var catalogue = PartCatalogue.FromText(BurnPartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-rate-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "burn.craft");
        System.IO.File.WriteAllText(craftPath, GimbalEndToEndTests.GimballedCraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 150000,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
        session.SetPhysicsRates(highHz, lowHz);
        return session;
    }

    private static (Vec3 Velocity, Vec3 Position, double Mass, double Ut, double MinHz) Burn(double highHz, double lowHz, double seconds)
    {
        var session = BurnSession(highHz, lowHz);
        session.StabilityAssistEnabled = true;
        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        var minHz = double.MaxValue;
        var frames = (int)System.Math.Round(seconds * Fps);
        for (var i = 0; i < frames; i++)
        {
            session.StepFrame(1.0 / Fps, 1.0);
            minHz = System.Math.Min(minHz, session.PhysicsRateHz);
        }
        var phys = session.PrimaryPhysics!.Value;
        return (phys.Velocity, phys.Position, phys.Mass, phys.UniversalTime, minHz);
    }

    [Fact]
    public void A_long_vacuum_burn_holds_the_high_rate_and_ends_within_ten_percent_of_a_fixed_50_hz_run()
    {
        var fixedRun = Burn(50.0, 50.0, 25.0);
        var dynamicRun = Burn(30.0, 10.0, 25.0);
        // Plan 1696: a steady burn is a reason for the high rate for its whole length (the thrust reason), so the dynamic run never drops to the low rate.
        Assert.Equal(30.0, dynamicRun.MinHz, 1e-9);
        Assert.Equal(50.0, fixedRun.MinHz, 1e-9);
        // The same real time gave the same sim time within one low tick.
        Assert.InRange(System.Math.Abs(fixedRun.Ut - dynamicRun.Ut), 0.0, 0.1 + 1e-6);
        var dv = (fixedRun.Velocity - dynamicRun.Velocity).Magnitude;
        var travelled = (fixedRun.Velocity - Vec3.Zero).Magnitude;
        Assert.True(travelled > 1000.0, "the fixture never burned, so the comparison says nothing");
        Assert.True(dv < 0.10 * travelled, $"velocity differs by {dv:F2} m/s of {travelled:F0}");
        var dp = (fixedRun.Position - dynamicRun.Position).Magnitude;
        _output.WriteLine($"burn 25 s: fixed 50 Hz speed {travelled:F2} m/s, 30/10 Hz differs by {dv:F3} m/s ({100.0 * dv / travelled:F4} %), position by {dp:F2} m of {25.0 * travelled:F0}, " +
            $"mass {fixedRun.Mass:F3} against {dynamicRun.Mass:F3} kg, sim time {fixedRun.Ut:F3} against {dynamicRun.Ut:F3} s");
        Assert.True(dp < 0.10 * 25.0 * travelled, $"position differs by {dp:F1} m");
        Assert.InRange(dynamicRun.Mass, fixedRun.Mass * 0.98, fixedRun.Mass * 1.02);
    }

    // ---- stability assist at the low rate ---------------------------------------------------------------------------

    /// <summary>
    /// The craft turned 40 degrees off prograde with the hold on, 120 s of sim time at 30 fps: the error at the start, its peak, the time it first fell under 1 degree, the largest
    /// error after that (a swing that grows is instability) and the error at the end.
    /// </summary>
    private (double Start, double Peak, double SettleSeconds, double AfterSettlePeak, double Final) HoldFlight(double highHz, double lowHz, double wheelKiloNewtonMetres, double tankTonnes)
    {
        var session = DemoFreePlayRotationTests.CreateSession(wheelKiloNewtonMetres, tankTonnes);
        session.SetPhysicsRates(highHz, lowHz);
        session.StabilityAssistEnabled = true;
        session.SasRuleEnforced = false;
        session.StabilityHoldMode = StabilityHoldMode.Prograde;
        Assert.True(session.AttitudeDynamicsAvailableForTests, "no attitude dynamics on this fixture, so there is no controller to test");
        // Let the hold settle on prograde, then turn the craft 40 degrees off it, at rest.
        for (var i = 0; i < 90; i++)
            session.StepFrame(1.0 / 30.0, 1.0);
        var turn = Quat.FromAxisAngle(Vec3.UnitX, 40.0 * System.Math.PI / 180.0);
        session.SetPrimaryAttitude(session.EffectiveAttitude * turn);

        var start = double.NaN;
        var peak = 0.0;
        var settle = double.NaN;
        var afterSettle = 0.0;
        const double Fps30 = 30.0;
        var frames = (int)(120.0 * Fps30);
        for (var i = 0; i < frames; i++)
        {
            session.StepFrame(1.0 / Fps30, 1.0);
            var error = session.HoldAttitudeErrorDegrees;
            if (double.IsNaN(start))
            {
                // The first frames after the turn can have no tick at a low rate (and so no hold yet): the start is the first error there is.
                if (error <= 0.0)
                    continue;
                start = error;
            }
            peak = System.Math.Max(peak, error);
            if (double.IsNaN(settle) && error < 1.0)
                settle = (i + 1) / Fps30;
            else if (!double.IsNaN(settle))
                afterSettle = System.Math.Max(afterSettle, error);
        }
        var final = session.HoldAttitudeErrorDegrees;
        _output.WriteLine($"hold {highHz}/{lowHz} Hz wheel {wheelKiloNewtonMetres} kN.m tank {tankTonnes} t: start {start:F1} deg, peak {peak:F1}, under 1 deg after {settle:F1} s, " +
            $"largest error after that {afterSettle:F2}, final {final:F3}, rate changes {session.PhysicsRateTransitionCount}");
        return (start, peak, settle, afterSettle, final);
    }

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public DynamicPhysicsRateFlightTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(50.0, 50.0)]
    [InlineData(10.0, 10.0)]
    [InlineData(5.0, 5.0)]
    public void The_strongest_reaction_wheel_holds_prograde_steadily_at_every_rate(double highHz, double lowHz)
    {
        // 40 kN.m is the strongest stock wheel (the Mk3 cockpit); a 4 kg tank makes the craft about as light as one can be.
        var result = HoldFlight(highHz, lowHz, 40.0, 0.004);
        Assert.InRange(result.Start, 30.0, 41.0); // the fixture really starts off target
        Assert.True(result.Peak < result.Start + 1.0, $"the error grew beyond its start: {result.Peak:F1} degrees at {highHz}/{lowHz} Hz");
        Assert.False(double.IsNaN(result.SettleSeconds), $"never came within 1 degree at {highHz}/{lowHz} Hz");
        Assert.True(result.AfterSettlePeak < 1.5, $"swung out again after settling ({result.AfterSettlePeak:F2} degrees) at {highHz}/{lowHz} Hz");
        Assert.True(result.Final < 1.0, $"still {result.Final:F2} degrees off after 120 s at {highHz}/{lowHz} Hz");
    }

    [Theory]
    [InlineData(50.0, 50.0)]
    [InlineData(5.0, 5.0)]
    public void A_heavy_craft_with_a_small_wheel_also_holds_at_every_rate(double highHz, double lowHz)
    {
        var result = HoldFlight(highHz, lowHz, 0.5, 2.0);
        Assert.InRange(result.Start, 30.0, 41.0);
        Assert.True(result.Peak < result.Start + 1.0, $"peak {result.Peak:F1} degrees at {highHz}/{lowHz} Hz");
        Assert.True(result.Final < 1.0, $"final {result.Final:F2} degrees at {highHz}/{lowHz} Hz");
    }
}
