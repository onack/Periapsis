// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 705: the planned path of a manoeuvre node stays as planned while the node is burned (the current path changes, the plan does not).
/// A heavy-fuelled craft with a strong engine burns a prograde node from a 100 km orbit about a home body with a moon.
/// </summary>
[Trait("Tier", "Slow")]
public class PlannedPathDuringBurn705Tests
{
    private readonly ITestOutputHelper _out;
    public PlannedPathDuringBurn705Tests(ITestOutputHelper output) => _out = output;

    private const string Bodies = """
        BODY
        {
            id = 10
            name = Star
            mu = 1.17e18
            radius = 2.6e8
            soi = 1e15
            parent = 0
        }
        BODY
        {
            id = 20
            name = Home
            mu = 3.5316e12
            radius = 600000
            soi = 8.4e7
            parent = 10
            sma = 1.35e10
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 0.0
            epoch = 0
        }
        BODY
        {
            id = 30
            name = Moon
            mu = 6.5138e10
            radius = 200000
            soi = 2.43e6
            parent = 20
            sma = 1.2e7
            ecc = 0.0
            inc = 0.0
            lpe = 0.0
            lan = 0.0
            mna = 1.7
            epoch = 0
        }
        """;

    private const string Parts = """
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
                maxThrust = 60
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
                amount = 4000
                maxAmount = 4000
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    private const string Craft = """
        ship = Burner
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
            pos = 0,-2,0
            rot = 0,0,0,1
            istg = 0
            link = test.pod_1
        }
        """;

    private const string Resources = """
        RESOURCE_DEFINITION
        {
            name = LiquidFuel
            density = 0.005
        }
        """;

    internal static DemoFreePlaySession Session()
    {
        var catalogue = Periapsis.Data.Parts.PartCatalogue.FromText(Parts);
        var densities = Periapsis.Sim.Craft.CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(Resources));
        var dir = System.IO.Path.Combine(TestTemp.Root, "periapsis-plan705-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var craftPath = System.IO.Path.Combine(dir, "burn.craft");
        System.IO.File.WriteAllText(craftPath, Craft);
        return DemoFreePlaySession.Create(
            bodyId: 20, altitudeAboveSurface: 100_000, bodiesConfigText: Bodies, spawnOnPad: false,
            elevationSampler: null, externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DragCubeSamplerTests.Fixture());
    }

    internal static OrbitLineQuery Query(DemoFreePlaySession s, bool burning, double now = 0, bool pinned = true)
    {
        var home = s.World.Bodies.First(b => b.Id == 20);
        var q = OrbitLineQuery.Default;
        q.Origin = s.World.BodyPositions[20];
        q.FocusBodyId = 20;
        q.FocusBodyRadiusMetres = home.EquatorialRadius ?? 0.0;
        q.MapView = true;
        q.OrbitMetres = 4.0e7;
        q.VesselIndex = DemoFreePlaySession.PrimaryVesselIndex;
        q.Plan = s.ManoeuvrePlan;
        q.NowSeconds = now;
        q.Burning = burning;
        q.PinnedFirstPostBurn = pinned ? s.PinnedBurnPlannedState : null;
        return q;
    }

    private static string Describe(OrbitLineSet set)
    {
        var parts = new List<string>();
        foreach (var m in set.PlannedMarkers) parts.Add($"{m.Kind}={m.AltitudeMetres / 1000.0:F1}km");
        foreach (var m in set.PatchMarkers) parts.Add($"patch{m.PatchIndex}:{m.Kind}={m.AltitudeMetres / 1000.0:F1}km");
        return string.Join(" ", parts);
    }

    /// <summary>The planned apoapsis (km altitude) at each sampled frame of a burn of an 820 m/s node 150 s ahead, burning from now (centred on the node).</summary>
    private static List<double> BurnAndRead(bool pinned, out int frames)
    {
        var s = Session();
        Assert.True(s.TryAddManoeuvreNodeAtUt(s.UniversalTime + 150, out var reason), reason);
        s.SetManoeuvreNodeDeltaV(820, 0, 0);
        s.TryPrimaryPhys(out var phys, out _);
        var dir = s.BuildFlightHudSnapshot()!.Value.NavReference.ManoeuvreDirection!.Value;
        s.SetPrimaryAttitude(Periapsis.Sim.Physics.FlightControls.LookRotation(dir, phys.Position));
        var lines = new OrbitLines();
        var apsides = new List<double>();
        var first = lines.Sample(s.World, Query(s, false, 0, pinned)).PlannedMarkers.First(m => m.Kind == OrbitMarkerKind.Apoapsis).AltitudeMetres / 1000.0;
        apsides.Add(first);
        frames = 0;
        for (var i = 0; i < 3800; i++)
        {
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = i == 0 });
            s.Step(0.05);
            if (s.ManoeuvrePlan.Count == 0)
                break;
            var set = lines.Sample(s.World, Query(s, s.IsThrusting, i * 0.05, pinned));
            if (set.PlannedMarkers.FirstOrDefault(m => m.Kind == OrbitMarkerKind.Apoapsis) is { } ap)
            {
                apsides.Add(ap.AltitudeMetres / 1000.0);
                frames++;
            }
        }
        return apsides;
    }

    [Fact]
    public void The_planned_apoapsis_stays_where_it_was_planned_while_the_node_is_burned()
    {
        var apsides = BurnAndRead(pinned: true, out var frames);
        Assert.True(frames > 3000, "the whole burn was sampled");
        var span = apsides.Max() - apsides.Min();
        Assert.True(span < 0.005 * apsides[0], $"the planned apoapsis moved {span:F1} km of {apsides[0]:F0}");
    }

    [Fact]
    public void Without_the_pin_the_plan_is_rebuilt_from_the_burning_vessel_and_drifts()
    {
        // The measurement behind plan 705: rebuilt from the vessel's changing state and the node's shrinking delta-v, a centred 820 m/s burn moved the planned apoapsis 13 %.
        var apsides = BurnAndRead(pinned: false, out _);
        Assert.True(apsides.Max() - apsides.Min() > 0.05 * apsides[0]);
    }

    /// <summary>Plan 710: reads <paramref name="read"/> at every fifth step of a burn of a node 150 s ahead, burning from now.</summary>
    private static List<double> BurnAndSample(double nodeProgradeDeltaV, System.Action<DemoFreePlaySession> setup, System.Func<DemoFreePlaySession, double?> read)
    {
        var s = Session();
        setup(s);
        Assert.True(s.TryAddManoeuvreNodeAtUt(s.UniversalTime + 150, out var reason), reason);
        s.SetManoeuvreNodeDeltaV(nodeProgradeDeltaV, 0, 0);
        s.TryPrimaryPhys(out var phys, out _);
        var dir = s.BuildFlightHudSnapshot()!.Value.NavReference.ManoeuvreDirection!.Value;
        s.SetPrimaryAttitude(Periapsis.Sim.Physics.FlightControls.LookRotation(dir, phys.Position));
        var values = new List<double>();
        if (read(s) is double first)
            values.Add(first);
        for (var i = 0; i < 3800; i++)
        {
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = i == 0 });
            s.Step(0.05);
            if (s.ManoeuvrePlan.Count == 0)
                break;
            if (i % 5 == 0 && read(s) is double v)
                values.Add(v);
        }
        return values;
    }

    [Fact]
    public void The_planned_landing_and_closest_approach_stay_where_they_were_planned_while_the_node_is_burned()
    {
        var times = BurnAndSample(-820, _ => { }, s => s.LandingAids.Nodes.Count > 0 && s.LandingAids.Nodes[0] is { } spot ? spot.UniversalTime : null);
        _out.WriteLine($"{times.Count} readings, {times.Min():F1}..{times.Max():F1}");
        Assert.True(times.Count > 500, "the node's landing was predicted through the burn");
        Assert.True(times.Max() - times.Min() < 2.0,$"the planned impact moved {times.Max() - times.Min():F1} s");

        var distances = BurnAndSample(780, s => Assert.Null(s.SetTargetBody(30)), // plan 1591: 820 sits on the edge of the crossing threshold (plan 1585), 780 is a clear case
            s => s.MapTargetApproaches.Count > 0 ? s.MapTargetApproaches[0].DistanceMetres : null);
        _out.WriteLine($"{distances.Count} readings, {distances.Min():F0}..{distances.Max():F0}");
        Assert.True(distances.Count > 100, "the node's approach was predicted through the burn");
        Assert.True(distances.Max() - distances.Min() < 0.001 * distances[0], $"the planned approach moved {distances.Max() - distances.Min():F0} m of {distances[0]:F0}");
    }
}
