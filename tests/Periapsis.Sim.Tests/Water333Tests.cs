// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 333: a craft in the sea floats on buoyancy, splashes down through the impact cascade, and does not jump.</summary>
[Trait("Tier", "Install")]
public class Water333Tests
{
    private readonly ITestOutputHelper _out;
    public Water333Tests(ITestOutputHelper o) => _out = o;

    private static readonly Lazy<BodyElevationCatalog?> Shared = new(() => BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    private const string PodCraft = """
        ship = water pod
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = parachuteSingle_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = parachuteSingle_2
        	pos = 0,0.2,0
        	rot = 0,0,0,1
        	attN = node_stack_top,mk1pod_v2_1
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        """;

    private const int KerbinId = 5;

    /// <summary>A point of the open sea east of the space centre, body fixed, at <paramref name="altitude"/> above the water.</summary>
    private static Vec3 OceanPoint(BodyElevationSampler sampler, double R, double altitude)
    {
        var lat = -0.096910 * System.Math.PI / 180.0;
        var lonPad = (90.0 - DemoFreePlaySession.StockPadLongitudeDegrees) * System.Math.PI / 180.0;
        for (var d = 0.0; d < 60.0; d += 0.25)
        {
            var lon = lonPad - d * System.Math.PI / 180.0;
            if (sampler.TryGetElevationMetres(KerbinId, lat, lon, out var h) && h < -200.0)
            {
                // Be well inside the sea: 0.5 degree further.
                lon -= 0.5 * System.Math.PI / 180.0;
                return BodyFixedFrame.FromElevationSpherical(lat, lon, R + altitude);
            }
        }
        throw new InvalidOperationException("no open sea found east of the pad");
    }

    private sealed class Run : IDisposable
    {
        public required DemoFreePlaySession Session;
        public required BodyRecord Body;
        public required string Dir;
        public void Dispose() => Directory.Delete(Dir, recursive: true);
    }

    private static Run? Build(string craftText, double altitude, double downSpeed, Quat? attitude = null)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var dir = Path.Combine(TestTemp.Root, "periapsis-water-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "w.craft");
        File.WriteAllText(craftPath, craftText);
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root),
            ElevationCatalog = Shared.Value,
            CraftPath = craftPath,
            RequestRunway = false,
            SpawnOnPad = true,
        });
        var session = result.Session;
        for (var i = 0; i < 30; i++)
            session.Step(0.02);
        var body = session.World.Bodies.First(b => b.Id == session.PadBodyId);
        var R = body.EquatorialRadius!.Value;
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1000.0;
        var phys = CraftSpawn.SurfacePhysicsState(body, session.UniversalTime, mass, bodyFixedPosition: OceanPoint(Shared.Value!.Sampler, R, altitude));
        var up = phys.Position.Normalized;
        session.SetPrimaryPhysics(phys with { Velocity = phys.Velocity - up * downSpeed });
        if (attitude is { } a)
            session.SetPrimaryAttitude(a);
        return new Run { Session = session, Body = body, Dir = dir };
    }

    [InstallTheory]
    [InlineData(3.0)]
    [InlineData(20.0)]
    public void Pod_splashes_down_floats_and_does_not_jump(double impactSpeed)
    {
        using var run = Build(PodCraft, altitude: 3.0, downSpeed: impactSpeed);
        if (run is null)
            return;
        var s = run.Session;
        var R = run.Body.EquatorialRadius!.Value;
        var ci = CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        double maxHeight = -1e9, minHeight = 1e9, prevH = double.NaN;
        double maxRiseSpeed = 0;
        for (var i = 0; i < 60 * 50; i++)
        {
            s.Step(0.02);
            var t = (i + 1) * 0.02;
            var phys = s.PrimaryPhysics!.Value;
            var h = phys.Position.Magnitude - R;
            if (s.IsInWater)
            {
                minHeight = System.Math.Min(minHeight, h);
                if (t > 15) maxHeight = System.Math.Max(maxHeight, h);
                if (!double.IsNaN(prevH)) maxRiseSpeed = System.Math.Max(maxRiseSpeed, (h - prevH) / 0.02);
            }
            prevH = h;
            if (i % 25 == 0 && t < 12)
                sb.AppendLine(string.Format(ci, "t {0,5:F1}  CoM above water {1,7:F3} m  v {2,6:F2}  displaced {3,5:F2} m3  buoy {4,7:F0} N  water {5} landed {6} crashed {7} parts {8}",
                    t, h, phys.Velocity.Magnitude, s.WaterSubmergedVolumeCubicMetres, s.WaterBuoyancyNewtons, s.IsInWater, s.IsLanded, s.IsCrashed,
                    s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts?.Count));
        }
        _out.WriteLine(sb.ToString());
        _out.WriteLine($"impact {impactSpeed} m/s: lowest CoM {minHeight:F2} m, floating level after 15 s up to {maxHeight:F3} m, fastest rise {maxRiseSpeed:F2} m/s, impact {s.LastImpact?.Message()}");
        Assert.True(s.IsInWater);
        Assert.True(maxRiseSpeed < 8.0, $"jumped: rose at {maxRiseSpeed:F1} m/s");
    }

    [InstallFact]
    public void Heavy_rocket_sinks_without_jumping_to_the_surface()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craft = File.ReadAllText(Path.Combine(root, "Ships", "VAB", "Kerbal X.craft"));
        using var run = Build(craft, altitude: 2.0, downSpeed: 2.0);
        if (run is null)
            return;
        var s = run.Session;
        var R = run.Body.EquatorialRadius!.Value;
        var ci = CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        double prev = double.NaN, maxRise = 0, minH = 0;
        for (var i = 0; i < 60 * 40; i++)
        {
            s.Step(0.02);
            var phys = s.PrimaryPhysics!.Value;
            var h = phys.Position.Magnitude - R;
            if (!double.IsNaN(prev) && s.IsInWater)
                maxRise = System.Math.Max(maxRise, (h - prev) / 0.02);
            minH = System.Math.Min(minH, h);
            prev = h;
            if (i % 100 == 0)
                sb.AppendLine(string.Format(ci, "t {0,5:F1}  CoM {1,8:F2} m  displaced {2,6:F1} m3  buoy {3,8:F0} N  crashed {4}  parts {5}", (i + 1) * 0.02, h,
                    s.WaterSubmergedVolumeCubicMetres, s.WaterBuoyancyNewtons, s.IsCrashed, s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts?.Count));
        }
        _out.WriteLine(sb.ToString());
        _out.WriteLine($"fastest rise {maxRise:F2} m/s, lowest CoM {minH:F1} m");
        Assert.True(maxRise < 3.0, $"jumped up at {maxRise:F1} m/s");
    }
}

internal static class ImpactText
{
    public static string Message(this (double Time, double Speed, IReadOnlyList<ImpactDestroyedEntry> Destroyed, string FormattedMessage) i) =>
        $"{i.Speed:F1} m/s, {i.FormattedMessage}";
}
