// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 803: a plane floating in the sea keeps its draft, and does not jump, when a crew member goes outside, while it is not the controlled vessel, and when they board again.
/// </summary>
[Trait("Tier", "Install")]
public class EvaFloatingPlaneTests
{
    private readonly ITestOutputHelper _out;
    public EvaFloatingPlaneTests(ITestOutputHelper o) => _out = o;

    private static readonly Lazy<BodyElevationCatalog?> Shared = new(() => BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));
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

    /// <summary>Height of the craft's centre above the water plane (m): live for the controlled vessel, from its record otherwise.</summary>
    private static double HeightOf(DemoFreePlaySession s, BodyRecord body, int index)
    {
        if (index == DemoFreePlaySession.PrimaryVesselIndex && s.TryPrimaryPhys(out var live, out _))
            return live.Position.Magnitude - body.EquatorialRadius!.Value;
        var entry = s.World.Vessels[index];
        var position = entry.LandedBodyFixed is { } held ? held : entry.Vessel.RelativeState(body.Mu).Position;
        return position.Magnitude - body.EquatorialRadius!.Value;
    }

    [InstallFact]
    public void A_floating_plane_keeps_its_height_when_its_pilot_goes_outside_and_boards_again()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root),
            ElevationCatalog = Shared.Value,
            CraftPath = Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft"),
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
        s.SetPrimaryPhysics(phys);
        for (var i = 0; i < 20 * 50 && !s.IsSplashed; i++)
            s.Step(0.02);
        Assert.True(s.IsSplashed, "the plane never splashed down");
        for (var i = 0; i < 15 * 50; i++)
            s.Step(0.02);

        var before = HeightOf(s, body, DemoFreePlaySession.PrimaryVesselIndex);
        var volumeBefore = s.WaterSubmergedVolumeCubicMetres;
        _out.WriteLine($"floating: height {before:F3} m, displaced {volumeBefore:F2} m3");
        Assert.True(volumeBefore > 0, "the fixture plane is not floating");

        var crew = s.PrimaryCrew.Values.SelectMany(n => n).First();
        s.EvaStartsOnLadder = false;
        Assert.Null(s.GoEva(crew));
        var plane = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);
        var first = HeightOf(s, body, plane);
        _out.WriteLine($"after GoEva: held={s.World.Vessels[plane].LandedBodyFixed is not null} rails={s.World.Vessels[plane].OnRails}");
        _out.WriteLine($"right after EVA: height {first:F3} m (change {first - before:F3})");
        Assert.True(System.Math.Abs(first - before) < 0.05, $"the plane jumped {first - before:F3} m at the switch");
        var worst = 0.0;
        for (var i = 0; i < 10 * 50; i++)
        {
            s.Step(0.02);
            worst = System.Math.Max(worst, System.Math.Abs(HeightOf(s, body, plane) - before));
            if (i % 25 == 0)
                _out.WriteLine($"t={i * 0.02:F1} h={HeightOf(s, body, plane):F3} held={s.World.Vessels[plane].LandedBodyFixed is not null} rails={s.World.Vessels[plane].OnRails} prim={s.PrimaryKind}");
        }
        _out.WriteLine($"10 s outside: worst change {worst:F3} m");
        Assert.True(worst < 0.1 * System.Math.Max(System.Math.Abs(before), 0.5) + 0.05, $"the plane moved {worst:F3} m while not controlled");

        // Board again.
        var boarded = s.SwitchControlTo(plane);
        Assert.Null(boarded);
        var afterBoard = HeightOf(s, body, DemoFreePlaySession.PrimaryVesselIndex);
        _out.WriteLine($"after control back: height {afterBoard:F3} m (change {afterBoard - before:F3})");
        Assert.True(System.Math.Abs(afterBoard - before) < 0.05, $"the plane jumped {afterBoard - before:F3} m when control came back");
        var worstAfter = 0.0;
        for (var i = 0; i < 10 * 50; i++)
        {
            s.Step(0.02);
            worstAfter = System.Math.Max(worstAfter, System.Math.Abs(HeightOf(s, body, DemoFreePlaySession.PrimaryVesselIndex) - before));
        }
        _out.WriteLine($"10 s controlled again: worst change {worstAfter:F3} m, displaced {s.WaterSubmergedVolumeCubicMetres:F2} m3");
        Assert.True(worstAfter < 0.1 * System.Math.Max(System.Math.Abs(before), 0.5) + 0.05, $"the plane moved {worstAfter:F3} m after control came back");
    }
}
