// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1618: stock craft flown loosely keep every part; clearly abusive flying tears parts off. Each case holds the craft at a flight condition for a number of
/// physics ticks (placing it again before every tick, so the condition does not drift) and reads the worst joint's load over its limit.
/// </summary>
[Trait("Tier", "Install")]
public class AeroStressFlightTests
{
    private readonly ITestOutputHelper _out;
    public AeroStressFlightTests(ITestOutputHelper o) => _out = o;

    private const double Tick = 1.0 / 30.0;

    private static Quat FromTo(Vec3 a, Vec3 b) => Plane355.FromTo(a, b);

    private static DemoFreePlaySession? Rocket(double altitude)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var craftPath = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        return DemoFreePlaySession.Create(
            bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"),
            altitudeAboveSurface: altitude,
            bodiesConfigText: InstallCache.StockBodiesText(dataDir),
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData),
            physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
            dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
    }

    /// <summary>The rocket climbing at <paramref name="speed"/> along a path <paramref name="pathDegrees"/> above the horizon, its nose <paramref name="aoaDegrees"/> off the path.</summary>
    private static void PlaceRocket(DemoFreePlaySession s, double altitude, double speed, double pathDegrees, double aoaDegrees)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var up = phys.Position.Normalized;
        var position = up * (body.EquatorialRadius!.Value + altitude);
        var east = Vec3.Cross(Vec3.UnitZ, up);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.UnitX;
        var gamma = pathDegrees * System.Math.PI / 180.0;
        var direction = east * System.Math.Cos(gamma) + up * System.Math.Sin(gamma);
        var velocity = BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod) + direction * speed;
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        var side = Vec3.Cross(direction, up).Normalized;
        var nose = Quat.FromAxisAngle(side, -aoaDegrees * System.Math.PI / 180.0).Rotate(direction);
        var noseNow = s.ControlAttitude.Rotate(Vec3.UnitZ);
        s.SetPrimaryAttitude((FromTo(noseNow, nose) * s.EffectiveAttitude).Normalized);
    }

    private (double Peak, int Breaks, string? Part, double Q, double G) HoldRocket(double altitude, double speed, double pathDegrees, double aoaDegrees, double throttle, int ticks = 15, bool hold = true)
    {
        var s = Rocket(altitude)!;
        s.StabilityAssistEnabled = false;
        PlaceRocket(s, altitude, speed, pathDegrees, aoaDegrees);
        s.SetControls(s.CurrentControls with { Throttle = throttle, StageRequested = true });
        s.Step(Tick);
        s.ResetStressPeak();
        var q = 0.0;
        var g = 0.0;
        for (var i = 0; i < ticks; i++)
        {
            if (hold)
                PlaceRocket(s, altitude, speed, pathDegrees, aoaDegrees);
            s.SetControls(s.CurrentControls with { Throttle = throttle });
            s.Step(Tick);
            _rootMoment = System.Math.Max(_rootMoment, s.LastStressRootMoment);
            q = System.Math.Max(q, s.DynamicPressureKPa);
            g = System.Math.Max(g, s.FeltG);
        }
        return (s.StressPeakRatio, s.StressBreakCount, s.StressPeakPartName, q, g);
    }

    private (double Peak, int Breaks, string? Part, double Q, double G) HoldPlane(double altitude, double speed, double aoaDegrees, double betaDegrees = 0, int ticks = 15)
    {
        var s = Plane355.Make()!;
        s.StabilityAssistEnabled = false;
        s.ResetStressPeak();
        var q = 0.0;
        var g = 0.0;
        for (var i = 0; i < ticks; i++)
        {
            Plane355.PlaceSideslip(s, altitude, speed, aoaDegrees, betaDegrees);
            s.Step(Tick);
            q = System.Math.Max(q, s.DynamicPressureKPa);
            g = System.Math.Max(g, s.FeltG);
        }
        return (s.StressPeakRatio, s.StressBreakCount, s.StressPeakPartName, q, g);
    }

    private void Report(string name, (double Peak, int Breaks, string? Part, double Q, double G) r) =>
        _out.WriteLine($"{name}: peak {r.Peak * 100:F0} % ({r.Part}), breaks {r.Breaks}, q {r.Q:F1} kPa, {r.G:F1} g");

    // ---- sensible (and loosely flown) rocket ascents keep every part --------------------------------------------------------------

    [InstallTheory]
    [InlineData("max-Q, full throttle, on prograde", 9000, 380, 45, 0)]
    [InlineData("max-Q, full throttle, 15 deg off prograde", 9000, 380, 45, 15)]
    [InlineData("late, aggressive turn: low and fast, 15 deg off", 6000, 400, 30, 15)]
    public void A_stock_rocket_flown_loosely_keeps_every_part(string name, double altitude, double speed, double path, double aoa)
    {
        var r = HoldRocket(altitude, speed, path, aoa, 1.0);
        Report(name, r);
        Assert.Equal(0, r.Breaks);
        Assert.True(r.Peak < 0.5, $"{name}: peak {r.Peak:P0} leaves less than a 2x margin");
    }

    // Plan 2093: the pass charges a craft with the rotation its own loads give it. A rocket put 70 degrees off its path is not held there by anything: the air turns
    // it, and its joints carry what is left between the air's load and each part's own inertia. Before, this test placed the craft again every tick, the measured
    // change of rate was then about zero, and the pass charged the whole aerodynamic moment as if the craft were clamped at its root: 146 % and four breaks at
    // 74 kPa. Left to fly from the same start the old pass gave 79 % (no break), of which the part beyond 39 % was the difference between the physics' scalar
    // inertia and the frame's point masses, again charged to the root path. The load of the free craft is 39 % here, held or not.
    [InstallTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stock_rocket_turned_sideways_at_74_kPa_is_turned_by_the_air_and_keeps_its_parts(bool held)
    {
        var r = HoldRocket(4000, 450, 30, 70, 1.0, ticks: held ? 15 : 60, hold: held);
        Report(held ? "sideways at 74 kPa, placed every tick" : "sideways at 74 kPa, left to fly", r);
        Assert.Equal(0, r.Breaks);
        Assert.True(r.Peak > 0.30 && r.Peak < 0.48, $"peak {r.Peak:P0}: the free craft's load is 39 % here");
    }

    [InstallTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stock_rocket_broadside_at_very_high_dynamic_pressure_loses_parts(bool held)
    {
        // 90 degrees off the path at 1,000 m/s and 4 km (about 365 kPa): the winglets go (113 %). At 900 m/s (about 295 kPa) the peak is 96 % and nothing breaks.
        var r = HoldRocket(4000, 1000, 30, 90, 1.0, ticks: held ? 15 : 60, hold: held);
        Report(held ? "broadside at 365 kPa, placed every tick" : "broadside at 365 kPa, left to fly", r);
        Assert.True(r.Breaks > 0, "a rocket broadside to the air at 365 kPa must tear apart");
    }

    [InstallTheory]
    [InlineData(9000, 380, 45, 15)]
    [InlineData(4000, 450, 30, 70)]
    public void The_pass_of_a_flight_leaves_nothing_at_the_root(double altitude, double speed, double path, double aoa)
    {
        // The frame the flight hands the pass (thrust, the air on every part) against its own rotation: what is left at the root is rounding (the loads are 1e5 to 1e6 N m).
        _rootMoment = 0;
        var r = HoldRocket(altitude, speed, path, aoa, 1.0, ticks: 30, hold: false);
        Report($"free, {aoa} deg at {speed} m/s", r);
        Assert.True(_rootMoment < 1e-3, $"moment left at the root {_rootMoment:E2} N m");
    }

    private double _rootMoment;

    // ---- the stock plane ------------------------------------------------------------------------------------------------------------

    [InstallTheory]
    [InlineData("cruise", 5800, 300, 3)]
    [InlineData("hard pull at normal speed", 2000, 220, 12)]
    public void The_stock_plane_flown_hard_keeps_every_part(string name, double altitude, double speed, double aoa)
    {
        var r = HoldPlane(altitude, speed, aoa);
        Report(name, r);
        Assert.Equal(0, r.Breaks);
        Assert.True(r.Peak < 0.5, $"{name}: peak {r.Peak:P0} leaves less than a 2x margin");
    }

    [InstallTheory]
    [InlineData("30 deg at 400 m/s, 1000 m (about 90 kPa)", 1000, 400, 30)]
    public void The_stock_plane_pulled_hard_at_high_dynamic_pressure_tears_apart(string name, double altitude, double speed, double aoa)
    {
        var r = HoldPlane(altitude, speed, aoa);
        Report(name, r);
        Assert.True(r.Breaks > 0, $"{name} must tear the plane apart");
    }

    [InstallFact]
    public void Off_turns_the_check_off()
    {
        var s = Plane355.Make()!;
        s.StructuralStrengthOverride = 0;
        var passes = s.StressPassCount;
        var breaks = s.StressBreakCount;
        for (var i = 0; i < 15; i++)
        {
            Plane355.Place(s, 500, 450, 35);
            s.Step(Tick);
        }
        Assert.Equal(breaks, s.StressBreakCount);
        Assert.Equal(passes, s.StressPassCount);
    }

    [InstallFact]
    public void The_threaded_pass_gives_the_inline_result()
    {
        double[] Run(bool threaded)
        {
            var s = Plane355.Make()!;
            s.StressThreaded = threaded;
            for (var i = 0; i < 8; i++)
            {
                Plane355.Place(s, 2000, 250, 10);
                s.Step(Tick);
            }
            var list = new double[s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.Count];
            for (var i = 0; i < list.Length; i++)
                list[i] = s.LastStressRatios[i];
            return list;
        }
        var a = Run(false);
        var b = Run(true);
        Assert.Equal(a.Length, b.Length);
        Assert.Contains(a, x => x > 0);
        for (var i = 0; i < a.Length; i++)
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(a[i]), System.BitConverter.DoubleToInt64Bits(b[i]));
    }
}
