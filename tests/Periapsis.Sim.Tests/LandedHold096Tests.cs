// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 096: stability assist holds an inertial attitude, and a landed or clamped craft co-rotates with the
/// body. If the hold is not carried with the craft it falls behind at the body's spin rate and the wheels
/// slowly lean the craft toward a stale target. Attitude here is measured in the body-fixed frame.
/// </summary>
public sealed class LandedHold096Tests
{
    private const double StepSeconds = 1.0 / 30.0;
    private const double MaxDriftDegrees = 0.01;

    // The shared test body does not rotate, which would hide the bug. 21,600 s is 0.0167 deg/s, the home body's spin.
    private const string SpinningBodyText = """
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

    private readonly ITestOutputHelper _out;

    public LandedHold096Tests(ITestOutputHelper output) => _out = output;

    private static Quat BodyFixedAttitude(DemoFreePlaySession session)
    {
        Assert.True(session.TryGetPrimaryRelativeState(out _, out var body));
        var theta = body.RotationAngleAt(session.UniversalTime);
        return (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * session.EffectiveAttitude).Normalized;
    }

    private static double AngleDegrees(Quat a, Quat b)
    {
        var error = (a.Inverse * b).Normalized;
        var w = System.Math.Min(1.0, System.Math.Abs(error.W));
        return 2.0 * System.Math.Acos(w) * 180.0 / System.Math.PI;
    }

    private static void Run(DemoFreePlaySession session, double seconds, double step = StepSeconds)
    {
        var steps = (int)System.Math.Round(seconds / step);
        for (var i = 0; i < steps; i++)
            session.Step(step);
    }

    // -- plan 221: a stock craft on the pad in a world that starts after UT 0 ------------------------

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData(0.0)]
    [InlineData(5400.0)]
    [InlineData(10900.0)]
    [InlineData(11701.0)]
    [InlineData(12500.0)]
    public void Corpus_stock_craft_stands_on_the_pad_whatever_the_start_time(double startUt)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craftPath = Path.Combine(root, "Ships", "VAB", "Kerbal 1.craft");
        var partDatabase = Path.Combine(root, "PartDatabase.cfg");
        if (!File.Exists(craftPath) || !File.Exists(partDatabase)) { _out.WriteLine("no craft or PartDatabase"); return; }
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var session = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: SpinningBodyText,
            spawnOnPad: true, elevationSampler: null, externalCraftPath: craftPath, externalPartCatalogue: catalogue,
            externalResourceDensities: densities, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics(),
            dragCubes: DragCubeSet.ParseFile(partDatabase), startUniversalTime: startUt);
        session.Step(StepSeconds);
        Assert.True(session.AngularVelocity.Magnitude < 0.1,
            $"UT {startUt}: spun at {session.AngularVelocity.Magnitude:F3} rad/s after the first step");
        Run(session, 2.0);
        Assert.False(session.IsCrashed, $"crashed at UT {startUt}: {session.LastContactDecision}");
    }

    // -- stock Kerbal X: held on its clamps, then released --------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_clamped_rocket_released_at_zero_throttle_keeps_its_body_fixed_attitude()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craftPath = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        var partDatabase = Path.Combine(root, "PartDatabase.cfg");
        if (!File.Exists(craftPath) || !File.Exists(partDatabase)) { _out.WriteLine("no Kerbal X or PartDatabase"); return; }

        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: SpinningBodyText,
            spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics(),
            dragCubes: DragCubeSet.ParseFile(partDatabase));

        Assert.True(session.IsClampAttached, "Kerbal X should carry launch clamps");
        session.StabilityAssistEnabled = true;
        session.SetControls(session.CurrentControls with { Throttle = 0 });

        // Hold 60 s on the clamps: the unfixed hold target falls about 1 degree behind the ground meanwhile.
        Run(session, 60);
        Assert.True(session.IsClampHeld);

        // Fire stages at zero throttle until the clamps let go.
        for (var i = 0; i < 8 && session.IsClampAttached; i++)
        {
            session.SetControls(session.CurrentControls with { Throttle = 0, StageRequested = true });
            session.Step(StepSeconds);
        }
        Assert.False(session.IsClampAttached, "no stage released the clamps");
        session.SetControls(session.CurrentControls with { Throttle = 0, StageRequested = false });

        var before = BodyFixedAttitude(session);
        _out.WriteLine($"hold error at release {session.HoldAttitudeErrorDegrees:F4} deg, hold null {session.HoldAttitude is null}");
        Run(session, 20, 0.02);
        _out.WriteLine($"hold error at end {session.HoldAttitudeErrorDegrees:F4} deg");
        Assert.True(session.AttitudeDynamicsActive, "fixture must run real attitude dynamics");
        var drift = AngleDegrees(before, BodyFixedAttitude(session));
        _out.WriteLine($"body-fixed attitude change over 20 s after release: {drift:F5} deg");
        Assert.True(drift < MaxDriftDegrees, $"attitude turned {drift:F4} deg relative to the ground after release");
    }

    // -- a landed craft, no clamps ----------------------------------------------------------------

    private const string PartsText = """
        PART
        {
            name = demo.probeCore
            title = Demo Probe Core
            category = Pods
            mass = 0.0015
        }

        PART
        {
            name = demo.wheel
            title = Demo Reaction Wheel
            category = Control
            mass = 0.0005
            MODULE
            {
                name = ModuleReactionWheel
                PitchTorque = 0.5
                YawTorque = 0.5
                RollTorque = 0.5
                RESOURCE
                {
                    name = ElectricCharge
                    rate = 0.5
                }
            }
        }

        PART
        {
            name = demo.fuelTank
            title = Demo Fuel Tank
            category = FuelTank
            mass = 0.004
            RESOURCE
            {
                name = ElectricCharge
                amount = 50
                maxAmount = 100
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    private const string CraftText = """
        ship = Landed Hold Test
        version = periapsis-demo
        type = VAB
        description = Synthetic craft for plan 096 (not stock).

        PART
        {
            part = demo.probeCore_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = demo.fuelTank_2
            link = demo.wheel_3
        }

        PART
        {
            part = demo.fuelTank_2
            pos = 0,2,0
            rot = 0,0,0,1
            attN = node_stack_top,demo.probeCore_1
        }

        PART
        {
            part = demo.wheel_3
            pos = 0,-0.5,0
            rot = 0,0,0,1
            attN = node_wheel,demo.probeCore_1
        }
        """;

    [Fact]
    public void Landed_craft_with_stability_assist_keeps_its_body_fixed_attitude()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-hold096-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "hold.craft");
        File.WriteAllText(craftPath, CraftText);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: SpinningBodyText,
            spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());

        Assert.False(session.IsClampAttached);
        session.StabilityAssistEnabled = true;
        session.SetControls(session.CurrentControls with { Throttle = 0 });
        Run(session, 1);
        Assert.True(session.IsLanded, "craft should be on the pad");
        Assert.True(session.AttitudeDynamicsActive, "fixture must run real attitude dynamics");

        var before = BodyFixedAttitude(session);
        _out.WriteLine($"hold error at start {session.HoldAttitudeErrorDegrees:F4} deg");
        Run(session, 120);
        _out.WriteLine($"hold error at end {session.HoldAttitudeErrorDegrees:F4} deg");
        Assert.True(session.IsLanded);
        Assert.True(session.AttitudeDynamicsActive);
        var drift = AngleDegrees(before, BodyFixedAttitude(session));
        _out.WriteLine($"body-fixed attitude change over 120 s landed: {drift:F5} deg");
        Assert.True(drift < MaxDriftDegrees, $"attitude turned {drift:F4} deg relative to the ground");
    }

    private DemoFreePlaySession PadSession()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-hold1489-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "hold.craft");
        File.WriteAllText(craftPath, CraftText);
        return DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: SpinningBodyText,
            spawnOnPad: true, elevationSampler: null, externalCraftPath: craftPath, externalPartCatalogue: catalogue,
            externalResourceDensities: densities, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    // Plan 1489: the stock rocket on its clamps, warped 15 min at 10x with assist on, then launched: it must lift off within 1 degree of the vertical.
    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData("Kerbal X")]
    [InlineData("Kerbal 1")]
    public void Corpus_rocket_warped_on_the_pad_with_assist_lifts_off_vertical(string craftName)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craftPath = Path.Combine(root, "Ships", "VAB", craftName + ".craft");
        var partDatabase = Path.Combine(root, "PartDatabase.cfg");
        if (!File.Exists(craftPath) || !File.Exists(partDatabase)) { _out.WriteLine("no craft or PartDatabase"); return; }
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        // Plan 2255: the session reads its part meshes, deployed hulls and panels from the install root it is
        // given. Without one (the environment fallback is unset in a test run) the pad seat is 0.24 m low and the craft
        // tips over on touchdown; the game passes its root the same way (FlightSessionBootstrap).
        var previousRoot = DemoFreePlaySession.InstallRootForCreate.Value;
        DemoFreePlaySession.InstallRootForCreate.Value = root;
        DemoFreePlaySession session;
        try
        {
            session = DemoFreePlaySession.Create(
                bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: SpinningBodyText,
                spawnOnPad: true, elevationSampler: null, externalCraftPath: craftPath, externalPartCatalogue: catalogue,
                externalResourceDensities: densities, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics(),
                dragCubes: DragCubeSet.ParseFile(partDatabase));
        }
        finally
        {
            DemoFreePlaySession.InstallRootForCreate.Value = previousRoot;
        }
        session.StabilityAssistEnabled = true;
        session.SetControls(session.CurrentControls with { Throttle = 0 });
        Run(session, 2);

        var warped = 0.0;
        while (warped < 900.0)
        {
            var granted = session.ClampWarpRate(10.0);
            Assert.True(granted >= 10.0 - 1e-9, "warp refused on the pad: " + session.WarpRefusalReason);
            session.Step(0.05 * granted, granted);
            warped += 0.05 * granted;
        }
        Run(session, 1);
        Assert.True(session.TryGetPrimaryRelativeState(out var rel, out var body));
        _out.WriteLine($"landed {session.IsLanded} clamp {session.IsClampHeld}; hold error {session.HoldAttitudeErrorDegrees:F3} deg");

        session.SetControls(session.CurrentControls with { Throttle = 1.0, StageRequested = true });
        session.Step(StepSeconds);
        session.SetControls(session.CurrentControls with { Throttle = 1.0, StageRequested = false });
        for (var i = 0; i < 8 && session.IsClampAttached; i++)
        {
            session.SetControls(session.CurrentControls with { Throttle = 1.0, StageRequested = true });
            session.Step(StepSeconds);
        }
        session.SetControls(session.CurrentControls with { Throttle = 1.0, StageRequested = false });
        Run(session, 8.0);
        Assert.True(session.TryGetPrimaryRelativeState(out rel, out body));
        var up = rel.Position.Normalized;
        var nose = session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized;
        var tilt = System.Math.Acos(System.Math.Clamp(Vec3.Dot(up, nose), -1.0, 1.0)) * 180.0 / System.Math.PI;
        _out.WriteLine($"altitude {rel.Position.Magnitude - 600000.0:F1} m, tilt {tilt:F2} deg");
        Assert.True(tilt < 1.0, $"nose {tilt:F2} deg off the vertical 8 s after lift-off");
    }

    // Plan 1489: owner report 2026-11-04: with assist on, ~13 min on the pad mostly at 10x, the rocket lifted off leaning ~20 degrees.
    [Theory]
    [InlineData(10.0)]
    [InlineData(100.0)]
    public void Landed_craft_with_stability_assist_keeps_its_body_fixed_attitude_through_a_rails_warp(double rate)
    {
        var session = PadSession();
        session.StabilityAssistEnabled = true;
        session.SetControls(session.CurrentControls with { Throttle = 0 });
        Run(session, 1);
        Assert.True(session.IsLanded);
        var before = BodyFixedAttitude(session);

        var warped = 0.0;
        while (warped < 900.0)
        {
            var granted = session.ClampWarpRate(rate);
            Assert.True(granted >= rate - 1e-9, "warp refused on the pad: " + session.WarpRefusalReason);
            session.Step(0.05 * granted, granted);
            warped += 0.05 * granted;
        }
        // Back to 1x for a second, as the owner did before the launch.
        Run(session, 2);
        Assert.True(session.IsLanded);
        var drift = AngleDegrees(before, BodyFixedAttitude(session));
        _out.WriteLine($"body-fixed attitude change after {warped:F0} s at {rate}x: {drift:F4} deg; hold error {session.HoldAttitudeErrorDegrees:F4} deg");
        Assert.True(drift < 0.1, $"attitude turned {drift:F4} deg relative to the ground over the warp");
        Assert.True(session.HoldAttitudeErrorDegrees < 0.1, $"hold is {session.HoldAttitudeErrorDegrees:F4} deg off the attitude after the warp");
    }
}
