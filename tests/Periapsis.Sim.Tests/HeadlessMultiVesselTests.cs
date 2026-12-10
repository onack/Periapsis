// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Headless;

namespace Periapsis.Sim.Tests;

public class HeadlessMultiVesselTests
{
    const string TestBodies = """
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

    [Fact]
    public void Target_alt_spawns_two_vessels_and_no_target_alt_spawns_one()
    {
        var targeted = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            altitudeAboveSurface: 200_000,
            targetAlt: 400_000,
            targetPhaseDeg: 0);
        Assert.Equal(2, targeted.VesselCount);
        Assert.Equal("Target", targeted.World.Vessels[1].Vessel.Name);

        var untargeted = HeadlessSession.Create(bodiesConfigText: TestBodies, preferDemoCraft: true);
        Assert.Equal(1, untargeted.VesselCount);
    }

    [Fact]
    public void Phase_offset_same_alt_gives_nonzero_distance()
    {
        var zero = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            altitudeAboveSurface: 200_000,
            targetAlt: 200_000,
            targetPhaseDeg: 0);
        var offset = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            altitudeAboveSurface: 200_000,
            targetAlt: 200_000,
            targetPhaseDeg: 45);

        var d0 = zero.SampleRelativeMetrics()!.Value.Distance;
        var d45 = offset.SampleRelativeMetrics()!.Value.Distance;
        Assert.True(d0 < 1.0, $"phase 0 should be nearly co-located, d={d0}");
        Assert.True(d45 > 1000, $"phase 45° should separate vessels, d={d45}");
        Assert.True(System.Math.Abs(offset.SampleRelativeMetrics()!.Value.PhaseDeg - 45) < 1.0);
    }

    [Fact]
    public void Format_line_includes_range_when_target_present_and_relative_metrics_are_finite_non_negative()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            targetAlt: 200_000,
            targetPhaseDeg: 30);
        var line = session.FormatLine();
        Assert.Contains("range=", line);
        Assert.Contains("relSpeed=", line);
        Assert.Contains("phaseDeg=", line);

        var m = session.SampleRelativeMetrics();
        Assert.NotNull(m);
        Assert.True(double.IsFinite(m!.Value.Distance));
        Assert.True(m.Value.Distance >= 0);
        Assert.True(double.IsFinite(m.Value.RelSpeed));
        Assert.True(m.Value.RelSpeed >= 0);
    }

    [Fact]
    public void Try_dock_colocated_succeeds()
    {
        var session = HeadlessSession.Create(
            bodiesConfigText: TestBodies,
            preferDemoCraft: true,
            altitudeAboveSurface: 200_000,
            targetAlt: 200_000,
            targetPhaseDeg: 0,
            tryDock: true,
            dockDistance: 1000,
            dockMaxRelSpeed: 50);

        Assert.Equal(2, session.VesselCount);
        Assert.False(session.DockSucceeded);

        session.Step(1.0);
        Assert.True(session.DockSucceeded);
        Assert.Equal(1, session.VesselCount);
    }

    [Fact]
    public void Target_plus_physics_throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            HeadlessSession.Create(
                bodiesConfigText: TestBodies,
                preferDemoCraft: true,
                physicsMode: true,
                burnSeconds: 0,
                targetAlt: 200_000));
    }

}
