// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 831: navball marker names name the speed frame for prograde and retrograde only.</summary>
public sealed class NavMarkerNameTests
{
    [Theory]
    [InlineData("Prograde", FlightViewMode.Docking, "Prograde (target)")]
    [InlineData("Retrograde", FlightViewMode.Surface, "Retrograde (surface)")]
    [InlineData("Prograde", FlightViewMode.Orbit, "Prograde (orbit)")]
    [InlineData("Target", FlightViewMode.Docking, "Target")]
    public void Names(string name, FlightViewMode view, string expected) => Assert.Equal(expected, HudText.NavMarkerName(name, view));
}

/// <summary>Plan 831: hold target points the nose at the target vessel at any distance, and stays on while a target is set.</summary>
[Trait("Tier", "Install")]
public sealed class TargetHoldTests
{
    private const string BodiesText = """
        BODY
        {
            id = 2
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21549.425
        }
        """;

    // A pod with reaction wheels over a tank: unlike TestCraftHelper's toy craft this one has torque, so the nose really turns.
    private const string WheelPartsText = """
        PART
        {
            name = test.wheelpod
            title = Test Wheel Pod
            category = Pods
            mass = 0.5
            MODULE
            {
                name = ModuleCommand
            }
            MODULE
            {
                name = ModuleReactionWheel
                PitchTorque = 5
                YawTorque = 5
                RollTorque = 5
            }
        }

        PART
        {
            name = test.tank
            title = Test Tank
            category = FuelTank
            mass = 0.5
            RESOURCE
            {
                name = LiquidFuel
                amount = 100
                maxAmount = 100
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    private const string WheelCraftText = """
        ship = Wheel Probe
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.wheelpod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.tank_2
        }

        PART
        {
            part = test.tank_2
            pos = 0,-2,0
            rot = 0,0,0,1
            link = test.wheelpod_1
        }
        """;

    private readonly ITestOutputHelper _out;

    public TargetHoldTests(ITestOutputHelper output) => _out = output;

    private static Periapsis.Data.Physics.PhysicsConfig? InstallPhysics()
    {
        var dataDir = Periapsis.Data.Tests.KspCorpus.KspDataDirectory;
        foreach (var candidate in new[] { dataDir, System.IO.Path.GetDirectoryName(dataDir) })
        {
            if (string.IsNullOrEmpty(candidate))
                continue;
            var path = System.IO.Path.Combine(candidate!, "Physics.cfg");
            if (System.IO.File.Exists(path))
                return Periapsis.Data.Physics.PhysicsConfig.ParseFile(path);
        }
        return null;
    }

    private static double AngleDeg(Vec3 a, Vec3 b) =>
        System.Math.Acos(System.Math.Clamp(Vec3.Dot(a.Normalized, b.Normalized), -1.0, 1.0)) * 180.0 / System.Math.PI;

    /// <summary>Owner 2026-11-01: hold target failed with the target craft about 30 m away, a loaded (physics) vessel.</summary>
    [InstallFact]
    public void Hold_target_points_the_nose_at_a_loaded_target_30_m_away()
    {
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-holdtarget-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "dock.craft");
        System.IO.File.WriteAllText(craftPath, WheelCraftText);
        var catalogue = Periapsis.Data.Parts.PartCatalogue.FromText(WheelPartsText);
        var densities = Periapsis.Sim.Craft.CraftResourceBuilder.DensityMap(
            Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var session = Periapsis.Sim.Presentation.DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: BodiesText, spawnOnPad: false,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities, physicsConfig: InstallPhysics());
        Assert.True(session.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities, separationMetres: 30));
        session.StabilityAssistEnabled = true;
        session.SasRuleEnforced = false;
        session.StabilityHoldMode = StabilityHoldMode.Target;
        _out.WriteLine($"attitude dynamics available {session.AttitudeDynamicsAvailableForTests}");

        for (var i = 0; i < 600; i++)
        {
            session.Step(0.05, warpRate: 1.0);
            if (i % 100 == 0 || i == 599)
            {
                Assert.True(session.TryGetTargetRelativeMotion(out var d, out var dv));
                _out.WriteLine($"omega {session.AngularVelocity.Magnitude * 180 / System.Math.PI:F2} deg/s, holdErr {session.HoldAttitudeErrorDegrees:F2}, relV {dv.Magnitude:F2}, tangential {(dv - d.Normalized * Vec3.Dot(dv, d.Normalized)).Magnitude:F2}, los rate {(dv - d.Normalized * Vec3.Dot(dv, d.Normalized)).Magnitude / d.Magnitude * 180 / System.Math.PI:F2} deg/s");
                _out.WriteLine($"t={i * 0.05:F1}s mode {session.StabilityHoldMode} resolved {session.DirectionalHoldResolved} inPhysics {session.IsNearbyVesselInPhysics(1)} dist {d.Magnitude:F1} actual nose {AngleDeg(session.ControlAttitude.Rotate(Vec3.UnitZ), d):F2} deg off");
            }
        }

        Assert.True(session.TryGetTargetRelativeMotion(out var delta, out _));
        Assert.Equal(StabilityHoldMode.Target, session.StabilityHoldMode);
        Assert.True(session.DirectionalHoldResolved);
        Assert.True(AngleDeg(session.ControlAttitude.Rotate(Vec3.UnitZ), delta) < 1.0, "actual nose off the loaded target");
    }

    [InstallTheory]
    [InlineData(30.0)]
    [InlineData(20000.0)]
    public void Hold_target_points_the_nose_at_the_target_at_any_distance(double distance)
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, bodiesConfigText: BodiesText, physicsConfig: InstallPhysics());
        session.StabilityAssistEnabled = true;
        session.SasRuleEnforced = false;
        session.SetControls(new FlightControls(Throttle: 0, Attitude: session.EffectiveAttitude));
        if (!session.AttitudeDynamicsAvailableForTests)
            return;
        Assert.True(session.TryGetPrimaryRelativeState(out var self, out var body));
        var elements = TwoBody.ElementsFromState(body.Mu, new StateVector(self.Position + new Vec3(0.6, 0.5, -0.62).Normalized * distance, self.Velocity), session.UniversalTime, body.Id);
        session.World.AddVessel(new WorldVessel(new RailsVessel(body.Id, elements, session.UniversalTime, "Other"), null));
        Assert.Null(session.SetTarget(session.World.Vessels.Count - 1));
        session.StabilityHoldMode = StabilityHoldMode.Target;

        for (var i = 0; i < 600; i++)
            session.Step(0.05, warpRate: 1.0);

        Assert.Equal(StabilityHoldMode.Target, session.StabilityHoldMode);
        Assert.True(session.TryGetTargetRelativeMotion(out var delta, out _));
        // The test craft has no torque to speak of, so measure what the hold steers to: the nose of the held attitude.
        var nose = (session.HoldAttitude!.Value * session.ControlFrame).Rotate(Vec3.UnitZ);
        var error = AngleDeg(nose, delta);
        _out.WriteLine($"in physics {session.IsNearbyVesselInPhysics(session.World.Vessels.Count - 1)}, actual nose {AngleDeg(session.ControlAttitude.Rotate(Vec3.UnitZ), delta):F3} deg off");
        _out.WriteLine($"distance {distance} m: held nose {error:F3} deg off the target, hold resolved {session.DirectionalHoldResolved}");
        Assert.True(session.DirectionalHoldResolved);
        Assert.True(error < 1.0, $"nose {error:F2} deg off the target at {distance} m");
    }
}
