// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Periapsis.Data.Content;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1737: a rover that leans on its tyres must not sink them into the ground. A tyre is about a metre across, so its low shoulder is off the wheel's
/// cast line: each shoulder is cast too, and the wheel rests on its deepest point. The fixture is built here in code, with the wheel's tyre rim given as
/// support points (the part's drawn model in the install): no save file and no install are read.
/// </summary>
public class TyreShoulderContactTests
{
    private const double BodyRadius = 600_000.0;
    private const double WheelRadius = 0.5;
    private const double TyreHalfWidth = 0.2;
    private const double LeanDegrees = 30.0;
    private const double TiltLimitDegrees = 53.3;
    private const double SagToleranceMetres = 0.01;

    private const string BodyText = """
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

    private const string PartsText = """
        PART
        {
            name = test.roverCore
            title = Test Rover Core
            category = Pods
            mass = 0.2
        }

        PART
        {
            name = test.wheel
            title = Test Wheel
            category = Wheel
            mass = 0.05
            MODULE
            {
                name = ModuleWheelBase
                wheelType = MOTORIZED
                radius = 0.5
                wheelTransformName = Wheel
            }
            MODULE
            {
                name = ModuleWheelSuspension
                springRatio = 28
                damperRatio = 2.0
                suspensionDistance = 0.2
                maximumLoad = 10.0
            }
            MODULE
            {
                name = ModuleWheelMotor
                wheelSpeedMax = 20
            }
            MODULE
            {
                name = ModuleWheelBrakes
                maxBrakeTorque = 2.0
            }
            MODULE
            {
                name = ModuleWheelSteering
                steeringRange = 25
            }
        }
        """;

    private const string CraftText = """
        ship = Test Rover
        version = periapsis-test
        type = VAB
        description = Synthetic four-wheeled test rover (not stock), for plan 1737.

        PART
        {
            part = test.roverCore_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.wheel_2
        }

        PART
        {
            part = test.wheel_2
            pos = 1,-0.5,1
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.wheel_3
            pos = -1,-0.5,1
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.wheel_4
            pos = 1,-0.5,-1
            rot = 0,0,0,1
            link = test.roverCore_1
        }

        PART
        {
            part = test.wheel_5
            pos = -1,-0.5,-1
            rot = 0,0,0,1
            link = test.roverCore_1
        }
        """;

    [Fact]
    public void LeaningRover_TyreShoulders_DoNotSinkPastUprightSagPlusOneCentimetre()
    {
        var session = CreateRoverSession();
        var wheels = WheelIndices(session);
        Assert.NotEmpty(wheels);

        // Upright and at rest: each wheel's centre penetration is its static sag.
        var sag = wheels.Select(i => Penetration(session, i, 0.0)).ToArray();
        Assert.All(sag, x => Assert.True(x > 0.0, $"Every upright wheel should carry its weight, got sag {x:F4}."));

        // Lean the rover about the first wheel's forward axis (the axis that tilts its tyres sideways), pivoting on that wheel's anchor so it keeps its
        // height. Its low shoulder is then deeper than its centre, off the cast line, and the contact must read the deepest point of the tyre.
        LeanAboutWheel(session, wheels[0], LeanDegrees);
        var deepest = wheels.Select(i => System.Math.Max(Penetration(session, i, 0.0),
            System.Math.Max(Penetration(session, i, -TyreHalfWidth), Penetration(session, i, TyreHalfWidth)))).ToArray();
        session.Step(0.02, warpRate: 1.0);
        for (var k = 0; k < wheels.Length; k++)
        {
            var readout = session.ContactReadouts[wheels[k]];
            var travel = session.PrimaryContactElements[wheels[k]].TravelMetres;
            if (deepest[k] <= 0.0)
            {
                Assert.False(readout.InContact, $"Wheel {k} is in contact with no tyre point in the ground.");
                continue;
            }
            Assert.True(readout.InContact,
                $"Wheel {k} is not in contact, but its tyre reaches {deepest[k]:F4} m into the ground.");
            var expected = System.Math.Clamp(deepest[k], 0.0, travel);
            Assert.True(System.Math.Abs(readout.CompressionMetres - expected) < 0.01,
                $"Wheel {k}: the contact reads {readout.CompressionMetres:F4} m, but its deepest tyre point is {expected:F4} m into the ground.");
        }

        // Then let the rover settle for 5 s; the worst shoulder of each wheel is taken over the last second.
        var worstShoulder = Enumerable.Repeat(double.NegativeInfinity, wheels.Length).ToArray();
        const int steps = 250;
        for (var step = 0; step < steps; step++)
        {
            session.Step(0.02, warpRate: 1.0);
            if (step < steps - 50)
                continue;
            for (var k = 0; k < wheels.Length; k++)
                worstShoulder[k] = System.Math.Max(worstShoulder[k], System.Math.Max(
                    Penetration(session, wheels[k], -TyreHalfWidth), Penetration(session, wheels[k], TyreHalfWidth)));
        }

        var tilt = TiltDegrees(session, wheels[0]);
        Assert.True(tilt < TiltLimitDegrees, $"The rover rests at {tilt:F1} degrees, not below {TiltLimitDegrees} degrees.");
        for (var k = 0; k < wheels.Length; k++)
        {
            Assert.True(worstShoulder[k] <= sag[k] + SagToleranceMetres,
                $"Wheel {k}: a tyre shoulder is {worstShoulder[k]:F4} m into the ground at rest, more than its upright sag {sag[k]:F4} m plus 1 cm.");
        }
    }

    /// <summary>
    /// Plan 1742 (owner bug): a rover released from a lean must never gain height. Its low shoulders carry the contact, so a switch between candidate
    /// points must not kick the wheel up. The gain is the highest altitude of the centre of mass over the start, over six seconds.
    /// </summary>
    [Theory]
    [InlineData(30.0)]
    public void ReleasedFromLean_NeverGainsHeight(double degrees)
    {
        var session = CreateRoverSession();
        var wheels = WheelIndices(session);
        LeanAboutWheel(session, wheels[0], degrees);
        session.TryPrimaryPhys(out var start, out _);
        var startAltitude = start.Position.Magnitude - BodyRadius;
        var maxGain = double.NegativeInfinity;
        for (var step = 0; step < 300; step++)
        {
            session.Step(0.02, warpRate: 1.0);
            session.TryPrimaryPhys(out var now, out _);
            maxGain = System.Math.Max(maxGain, now.Position.Magnitude - BodyRadius - startAltitude);
        }
        Assert.True(maxGain < 0.02, $"Released from {degrees} degrees, the centre of mass rose {maxGain:F4} m above its start.");
    }

    /// <summary>
    /// Plan 1742: a rover rolled on its side, upside down or on a steep lean has its wheels' tyres in the ground through nothing but the tyre body. Once it
    /// settles, no tyre point of any wheel may be more than 1 cm below the surface.
    /// </summary>
    [Theory]
    [InlineData(90.0)]
    [InlineData(180.0)]
    public void RolledRover_TyreBody_NoTyrePointDeeperThanOneCentimetre(double degrees)
    {
        var session = CreateRoverSession();
        var wheels = WheelIndices(session);
        LeanAboutWheel(session, wheels[0], degrees);
        for (var step = 0; step < 300; step++)
            session.Step(0.02, warpRate: 1.0);

        session.TryPrimaryPhys(out var phys, out _);
        var attitude = session.EffectiveAttitude;
        var points = session.TyreBodyPointsVesselFrame;
        Assert.NotEmpty(points);
        var deepest = points.Max(p => BodyRadius - (phys.Position + attitude.Rotate(p.Point)).Magnitude);
        Assert.True(deepest < SagToleranceMetres,
            $"Rolled {degrees} degrees: a tyre point is {deepest:F4} m below the surface.");
    }

    /// <summary>Plan 1742: a broken wheel keeps its tyre body, so it still has solid geometry on the ground.</summary>
    [Fact]
    public void BrokenWheel_KeepsItsTyreBody()
    {
        var session = CreateRoverSession();
        var wheels = WheelIndices(session);
        var id = session.PrimaryContactElements[wheels[0]].PartId;
        Assert.Contains(id, session.TyreBodyPointsVesselFrame.Select(p => p.WheelId));
        // BreakPart returns null when the part broke, or why it did not.
        var refused = session.BreakPart(DemoFreePlaySession.PrimaryVesselIndex, id, "test");
        Assert.Null(refused);
        for (var step = 0; step < 10; step++)
            session.Step(0.02, warpRate: 1.0);
        Assert.Contains(id, session.TyreBodyPointsVesselFrame.Select(p => p.WheelId));
    }

    /// <summary>Turns the rover about a wheel's forward axis by <paramref name="degrees"/>, keeping that wheel's anchor where it is.</summary>
    private static void LeanAboutWheel(DemoFreePlaySession session, int index, double degrees)
    {
        var element = session.PrimaryContactElements[index];
        session.TryPrimaryPhys(out var phys, out _);
        var before = session.EffectiveAttitude;
        var forward = element.ForwardVesselFrame.Normalized;
        var leaned = before * Quat.FromAxisAngle(forward, degrees * System.Math.PI / 180.0);
        var anchorWorld = phys.Position + before.Rotate(element.AnchorVesselFrame);
        var position = anchorWorld - leaned.Rotate(element.AnchorVesselFrame);
        session.SetPrimaryPhysics(new PhysicsState(2, position, phys.Velocity, session.UniversalTime, phys.Mass));
        session.SetPrimaryAttitude(leaned);
    }

    private static int[] WheelIndices(DemoFreePlaySession session) =>
        Enumerable.Range(0, session.PrimaryContactElements.Count).Where(i => session.PrimaryContactElements[i].Kind != WheelKind.Leg).ToArray();

    /// <summary>
    /// The depth a point at <paramref name="lateral"/> metres along the wheel's axle from its cast line penetrates the ground: the cast along the suspension
    /// line from that point, against the ground's tangent plane at the body's surface point, measured as the contact code measures a compression (before
    /// the clamp to the wheel's travel).
    /// </summary>
    private static double Penetration(DemoFreePlaySession session, int index, double lateral)
    {
        var element = session.PrimaryContactElements[index];
        session.TryPrimaryPhys(out var phys, out _);
        var attitude = session.EffectiveAttitude;
        var axis = attitude.Rotate(element.AxisVesselFrame);
        var axle = Vec3.Cross(element.AxisVesselFrame, element.ForwardVesselFrame).Normalized;
        var origin = phys.Position + attitude.Rotate(element.AnchorVesselFrame) + attitude.Rotate(axle) * lateral;
        var surfaceUp = phys.Position.Normalized;
        var height = Vec3.Dot(origin - surfaceUp * BodyRadius, surfaceUp);
        var downward = -Vec3.Dot(axis, surfaceUp);
        if (downward <= 1e-6)
            return double.NegativeInfinity;
        return element.TravelMetres + element.RadiusMetres - height / downward;
    }

    private static double TiltDegrees(DemoFreePlaySession session, int index)
    {
        session.TryPrimaryPhys(out var phys, out _);
        var element = session.PrimaryContactElements[index];
        var craftUp = session.EffectiveAttitude.Rotate(-element.AxisVesselFrame);
        var surfaceUp = phys.Position.Normalized;
        return System.Math.Acos(System.Math.Clamp(Vec3.Dot(craftUp, surfaceUp), -1.0, 1.0)) * 180.0 / System.Math.PI;
    }

    /// <summary>The rover of the driving tests, standing on its wheels, with the tyre rim of its wheels given as support points.</summary>
    private static DemoFreePlaySession CreateRoverSession()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "tyre-shoulder-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "tyre-shoulder.craft");
        File.WriteAllText(craftPath, CraftText);

        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities);
        InjectTyreRim(session);

        var position = new Vec3(BodyRadius, 0, 0);
        var restingVelocity = BodyFixedFrame.SurfaceVelocity(position, rotationPeriodSeconds: 21600);
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1.0;
        session.SetPrimaryPhysics(new PhysicsState(2, position, restingVelocity, session.UniversalTime, mass));
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        for (var i = 0; i < 100; i++)
            session.Step(0.02, warpRate: 1.0);
        return session;
    }

    /// <summary>
    /// The wheels' support points as their drawn model gives them: the tyre's rim at the wheel radius, on both faces (the spin axle is the part's X), and a
    /// bracket that overhangs the tyre but stays nearer the axle, which the rim filter must leave out.
    /// </summary>
    private static void InjectTyreRim(DemoFreePlaySession session)
    {
        var points = new List<Vec3d>();
        const int segments = 24;
        for (var k = 0; k < segments; k++)
        {
            var angle = 2.0 * System.Math.PI * k / segments;
            foreach (var x in new[] { -TyreHalfWidth, TyreHalfWidth })
                points.Add(new Vec3d(x, WheelRadius * System.Math.Cos(angle), WheelRadius * System.Math.Sin(angle)));
        }
        points.Add(new Vec3d(-0.6, 0.1, 0.0));
        points.Add(new Vec3d(0.6, 0.1, 0.0));
        points.Add(new Vec3d(0.0, 0.2, 0.0));
        var hull = points.ToArray();
        var table = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["test.wheel"] = hull, ["test_wheel"] = hull };
        typeof(DemoFreePlaySession)
            .GetField("_partHullPoints", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(session, table);
    }
}
