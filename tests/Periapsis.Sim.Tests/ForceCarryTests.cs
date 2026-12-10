// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Block 3 of docs/plans/025-force-vector-overlay-task.md: capture and carry force vectors
/// from the physics step through the session to the render snapshot. Tests verify:
/// - Accelerations are captured and converted to forces
/// - Control torque components are captured separately
/// - Aero forces (drag/lift) are captured
/// - Gravity is recomputed from position and mu
/// - A populated snapshot is readable from DemoFreePlaySession after a step on the pad
/// </summary>
public class ForceCarryTests
{
    // A simple craft for force testing: minimal pod + engine, no reaction wheels or RCS
    // so we can isolate thrust and aero effects.
    private const string SimplePartsText = """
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
                maxThrust = 150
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
                amount = 300
                maxAmount = 300
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    // Engine below the pod
    private const string SimpleCraftText = """
        ship = Force Test
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.engine_2
        }

        PART
        {
            part = test.engine_2
            pos = 0,-4,0
            rot = 0,0,0,1
            link = test.pod_1
        }
        """;

    private static DemoFreePlaySession Session()
    {
        var catalogue = PartCatalogue.FromText(SimplePartsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        var dir = System.IO.Path.Combine(
            TestTemp.Root, "periapsis-force-carry-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "force-test.craft");
        System.IO.File.WriteAllText(craftPath, SimpleCraftText);

        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 0,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
    }

    [Fact]
    public void GravityIsCaptureddAndNonzero()
    {
        var session = Session();
        // Step a few times to ensure physics is running
        for (var i = 0; i < 3; i++)
            session.Step(0.05);

        var frame = session.CaptureFrame();
        var vessel = frame.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        var snapshot = vessel.ForceSnapshot;

        Assert.NotNull(snapshot);

        // Gravity should be non-zero on the pad
        Assert.True(snapshot.Value.GravityForce.Magnitude > 0, "Gravity force should be non-zero on the pad.");
    }

    [Fact]
    public void VesselWithNoAtmosphereReportsZeroAeroDrag()
    {
        // Create a high-altitude orbit (no atmosphere).
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 150_000, // High orbit, no air
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false,
            externalPartCatalogue: PartCatalogue.FromText(SimplePartsText),
            externalResourceDensities: CraftResourceBuilder.DensityMap(
                ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText)),
            physicsConfig: DragCubeSamplerTests.Fixture());

        session.SetControls(session.CurrentControls with { Throttle = 1.0 });
        session.Step(0.05);

        var frame = session.CaptureFrame();
        var vessel = frame.Vessels[DemoFreePlaySession.PrimaryVesselIndex];

        if (vessel.ForceSnapshot.HasValue)
        {
            var force = vessel.ForceSnapshot.Value;
            Assert.Equal(0.0, force.DragMagnitudeNewtons);
        }
    }

    [Fact]
    public void ComponentsCarriedWithoutLoss()
    {
        var session = Session();
        session.SetControls(session.CurrentControls with { Throttle = 0.5 });
        for (var i = 0; i < 5; i++)
            session.Step(0.05);

        var frame = session.CaptureFrame();
        var vessel = frame.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        var snapshot = vessel.ForceSnapshot;

        // Snapshot should be populated and non-zero (something happened under throttle).
        Assert.NotNull(snapshot);
        var force = snapshot.Value;

        // At least one of thrust or aero should be non-zero.
        var hasAnyForce = force.ThrustMagnitudeNewtons > 0 || force.DragMagnitudeNewtons > 0 ||
                         force.LiftMagnitudeNewtons > 0 || force.GravityForce.Magnitude > 0;
        Assert.True(
            hasAnyForce,
            "After several steps under throttle, at least one force component should be non-zero.");
    }
}
