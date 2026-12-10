// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 494: a person who goes outside from a capsule that floats hatch-down must not change where the capsule floats. The capsule used to become a loose
/// piece that the ground rules put "down on the surface" (its lowest point on the water plane), shoving it up out of the sea.
/// </summary>
[Trait("Tier", "Install")]
public class EvaHatchDownWater494Tests
{
    private readonly ITestOutputHelper _out;
    public EvaHatchDownWater494Tests(ITestOutputHelper o) => _out = o;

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
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        """;

    private const int KerbinId = 5;

    private static Vec3 OceanPoint(BodyElevationSampler sampler, double R, double altitude)
    {
        var lat = -0.096910 * System.Math.PI / 180.0;
        var lonPad = (90.0 - DemoFreePlaySession.StockPadLongitudeDegrees) * System.Math.PI / 180.0;
        for (var d = 0.0; d < 60.0; d += 0.25)
        {
            var lon = lonPad - d * System.Math.PI / 180.0;
            if (sampler.TryGetElevationMetres(KerbinId, lat, lon, out var h) && h < -200.0)
            {
                lon -= 0.5 * System.Math.PI / 180.0;
                return BodyFixedFrame.FromElevationSpherical(lat, lon, R + altitude);
            }
        }
        throw new InvalidOperationException("no open sea found east of the pad");
    }

    /// <summary>The height of the capsule's centre above the water plane (m): live for the controlled vessel, from its record otherwise.</summary>
    private static double HeightOf(DemoFreePlaySession s, BodyRecord body, int index)
    {
        var entry = s.World.Vessels[index];
        var position = entry.LandedBodyFixed is { } held
            ? held
            : entry.Vessel.RelativeState(body.Mu).Position;
        return position.Magnitude - body.EquatorialRadius!.Value;
    }

    // One session each for the person leaving by the ladder and by the plain hatch exit.
    [InstallFact]
    public void Going_outside_from_a_capsule_floating_hatch_down_leaves_the_capsule_floating_where_it_was()
    {
        foreach (var ladder in new[] { true, false })
            LeaveFloating(ladder);
    }

    private void LeaveFloating(bool ladder)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dir = Path.Combine(TestTemp.Root, "periapsis-hatchdown494-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var craftPath = Path.Combine(dir, "w.craft");
            File.WriteAllText(craftPath, PodCraft);
            var result = FlightSessionBootstrap.Create(new FlightSessionRequest
            {
                InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root),
                ElevationCatalog = Shared.Value,
                CraftPath = craftPath,
                RequestRunway = false,
                SpawnOnPad = true,
            });
            var s = result.Session;
            for (var i = 0; i < 30; i++)
                s.Step(0.02);
            var body = s.World.Bodies.First(b => b.Id == s.PadBodyId);
            var R = body.EquatorialRadius!.Value;
            var mass = s.PrimaryInventory?.TotalMassKg ?? 1000.0;
            var phys = CraftSpawn.SurfacePhysicsState(body, s.UniversalTime, mass, bodyFixedPosition: OceanPoint(Shared.Value!.Sampler, R, 3.0));
            var up0 = phys.Position.Normalized;
            s.SetPrimaryPhysics(phys with { Velocity = phys.Velocity - up0 * 3.0 });
            for (var i = 0; i < 20 * 50 && !s.IsSplashed; i++)
                s.Step(0.02);
            Assert.True(s.IsSplashed, "the capsule never splashed down");
            for (var i = 0; i < 4 * 50; i++)
                s.Step(0.02);

            // Roll it so its hatch faces the water, and let it take that attitude for a moment.
            var pod = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First();
            s.TryPrimaryPhys(out var now, out _);
            var up = now.Position.Normalized;
            var hatch = s.HatchPoint(s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex], pod.PartInstanceId, s.EffectiveAttitude, now.Position);
            Assert.NotNull(hatch);
            var outward = hatch!.Value.Outward;
            var axis = Vec3.Cross(outward, up * -1);
            if (axis.SqrMagnitude > 1e-9)
            {
                var angle = System.Math.Acos(System.Math.Clamp(Vec3.Dot(outward, up * -1), -1.0, 1.0));
                s.SetPrimaryAttitude((Quat.FromAxisAngle(axis.Normalized, angle) * s.EffectiveAttitude).Normalized);
            }
            for (var i = 0; i < 10; i++)
                s.Step(0.02);
            s.TryPrimaryPhys(out now, out _);
            var facing = Vec3.Dot(s.HatchPoint(s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex], pod.PartInstanceId, s.EffectiveAttitude, now.Position)!.Value.Outward, now.Position.Normalized);
            _out.WriteLine($"hatch outward . up = {facing:F2} (negative: facing the water)");
            Assert.True(facing < -0.3, "the fixture did not leave the hatch facing down");

            var before = HeightOf(s, body, DemoFreePlaySession.PrimaryVesselIndex);
            var upSpeed0 = Vec3.Dot(now.Velocity, now.Position.Normalized);
            var crew = s.PrimaryCrew.Values.SelectMany(n => n).First();
            s.EvaStartsOnLadder = ladder;
            Assert.Null(s.GoEva(crew));
            var capsule = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);
            var worst = 0.0;
            var peak = 0.0;
            for (var i = 0; i < 4 * 50; i++)
            {
                s.Step(0.02);
                var h = HeightOf(s, body, capsule);
                worst = System.Math.Max(worst, System.Math.Abs(h - before));
                peak = System.Math.Max(peak, h - before);
            }
            _out.WriteLine($"ladder={ladder}: capsule height before {before:F3} m, worst change {worst:F3} m, highest rise {peak:F3} m, up speed before {upSpeed0:F3} m/s");
            Assert.True(peak < 0.25, $"the capsule rose {peak:F2} m out of the water when the person went outside");
            Assert.True(worst < 0.5, $"the capsule moved {worst:F2} m when the person went outside");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
