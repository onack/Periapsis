// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Data.Parts;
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

/// <summary>Plan 411: a splashed vessel reads as splashed everywhere, its canopy collapses, it can be recovered, and a person in the sea swims.</summary>
[Trait("Tier", "Install")]
public class Splash411Tests
{
    private readonly ITestOutputHelper _out;
    public Splash411Tests(ITestOutputHelper o) => _out = o;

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

    private sealed class Run : IDisposable
    {
        public required DemoFreePlaySession Session;
        public required BodyRecord Body;
        public required string Dir;
        public void Dispose() => Directory.Delete(Dir, recursive: true);
    }

    private static Run? Build(double altitude, double downSpeed)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var dir = Path.Combine(TestTemp.Root, "periapsis-splash411-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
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
        var session = result.Session;
        for (var i = 0; i < 30; i++)
            session.Step(0.02);
        var body = session.World.Bodies.First(b => b.Id == session.PadBodyId);
        var R = body.EquatorialRadius!.Value;
        var mass = session.PrimaryInventory?.TotalMassKg ?? 1000.0;
        var phys = CraftSpawn.SurfacePhysicsState(body, session.UniversalTime, mass, bodyFixedPosition: OceanPoint(Shared.Value!.Sampler, R, altitude));
        var up = phys.Position.Normalized;
        session.SetPrimaryPhysics(phys with { Velocity = phys.Velocity - up * downSpeed });
        return new Run { Session = session, Body = body, Dir = dir };
    }

    [InstallFact]
    public void A_deployed_canopy_collapses_in_the_sea_when_slow_and_not_otherwise()
    {
        var module = new ParachuteEntry("parachuteSingle", 0.04, 1000, 0.5, 0.12, 0.5, 650, 1.0, 0.085);
        var open = new ParachuteState(ParachutePhase.Deployed, 1.0);
        Assert.Equal(ParachutePhase.Cut, ParachuteState.Step(open, module, true, 1.0, 0.0, false, 1.0, 0.02, isSplashed: true).Phase);
        Assert.Equal(ParachutePhase.Deployed, ParachuteState.Step(open, module, true, 1.0, 0.0, false, 5.0, 0.02, isSplashed: true).Phase);
        // On land (plan 419) the canopy collapses below 2 m/s, not before.
        Assert.Equal(ParachutePhase.Cut, ParachuteState.Step(open, module, true, 1.0, 0.0, true, 1.0, 0.02).Phase);
        Assert.Equal(ParachutePhase.Deployed, ParachuteState.Step(open, module, true, 1.0, 0.0, true, 3.0, 0.02).Phase);
        Assert.Equal(ParachutePhase.Deployed, ParachuteState.Step(open, module, true, 1.0, 0.0, false, 1.0, 0.02, isSplashed: false).Phase);
    }

    [InstallFact]
    public void Swim_step_holds_the_person_at_the_chest_and_swims_slowly()
    {
        const double R = 600000.0;
        var pos = new Vec3(R, 0, 0);
        var att = Quat.Identity;
        var step = EvaMotion.StepSwim(pos, att, R, new EvaInput(Forward: 1), 1.0);
        Assert.InRange(step.Position.Magnitude, R - EvaMotion.SwimCentreBelowSurfaceMetres - 1e-6, R - EvaMotion.SwimCentreBelowSurfaceMetres + 1e-6);
        Assert.InRange(step.Velocity.Magnitude, EvaMotion.SwimSpeedMetresPerSecond - 1e-9, EvaMotion.SwimSpeedMetresPerSecond + 1e-9);
        var diagonal = EvaMotion.StepSwim(pos, att, R, new EvaInput(Forward: 1, Right: 1), 1.0);
        Assert.True(diagonal.Velocity.Magnitude <= EvaMotion.SwimSpeedMetresPerSecond + 1e-9);
        Assert.True(EvaMotion.SwimSpeedMetresPerSecond < EvaMotion.WalkSpeedMetresPerSecond);
    }

    [InstallFact]
    public void Splashdown_reads_splashed_cuts_the_canopy_and_offers_recover_then_a_person_swims_and_boards()
    {
        using var run = Build(altitude: 300.0, downSpeed: 15.0);
        if (run is null)
            return;
        var s = run.Session;
        var chute = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName.StartsWith("parachuteSingle")).PartInstanceId;
        Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, chute, DemoFreePlaySession.ActionActivatePart));
        var splashedAt = -1.0;
        var cutAt = -1.0;
        for (var i = 0; i < 90 * 50; i++)
        {
            s.Step(0.02);
            var t = (i + 1) * 0.02;
            if (splashedAt < 0 && s.IsSplashed)
                splashedAt = t;
            if (cutAt < 0 && s.ParachuteStates is { } states && states.TryGetValue(chute, out var st) && st.Phase == ParachutePhase.Cut)
                cutAt = t;
        }
        _out.WriteLine($"splashed at {splashedAt:F1} s, canopy cut at {cutAt:F1} s");
        Assert.True(splashedAt > 0, "never splashed");
        Assert.True(cutAt > splashedAt, "the canopy was not cut after the splashdown");
        Assert.Equal(VesselSituation.Splashed, s.PrimarySituation());
        Assert.Contains("Splashed", HudText.SituationLine(s.PrimarySituation(), "Water"));
        Assert.Equal(Periapsis.Sim.Science.ScienceSituation.Splashed, s.CurrentScienceSituation());
        Assert.Null(s.ActiveRecoverRefusal());
        // The tracking station's rule and the pause menu's speed limit for a float (2 m/s, not 0.5).
        var row = s.VesselList().First(r => r.IsControlled);
        Assert.Equal(VesselSituation.Splashed, row.Situation);
        Assert.Null(TrackingStationRules.Recover(row, s.PadBodyId));
        Assert.Null(TrackingStationRules.RecoverInFlight(row, s.PadBodyId, 1.5));
        Assert.NotNull(TrackingStationRules.RecoverInFlight(row, s.PadBodyId, 3.0));
        // With the canopy collapsed the pod floats at its own depth (the centre of mass a little under the water plane), not held up.
        var floatHeight = s.PrimaryPhysics!.Value.Position.Magnitude - run.Body.EquatorialRadius!.Value;
        _out.WriteLine($"pod centre of mass {floatHeight:F2} m above the water plane after the canopy collapsed");
        Assert.InRange(floatHeight, -0.8, 0.15);

        // EVA into the sea: floating, treated as splashed, swim clip, moves with the stick, and boards again.
        var name = s.PrimaryCrew.Values.SelectMany(n => n).First();
        s.EvaStartsOnLadder = false; /* plan 420: these tests measure the plain exit and the fall, not a hold on the hatch ladder */ Assert.Null(s.GoEva(name));
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        _out.WriteLine($"eva: h={s.PrimaryPhysics!.Value.Position.Magnitude - run.Body.EquatorialRadius!.Value:F2} onGround={s.EvaOnGround} swim={s.EvaSwimming} clearance={s.LastEvaClearanceMetres} landed={s.IsLanded}");
        Assert.True(s.EvaSwimming);
        Assert.True(s.IsSplashed);
        Assert.True(s.CrewMotionOf(DemoFreePlaySession.PrimaryVesselIndex).InWater);
        Assert.False(s.IsLanded);
        var R = run.Body.EquatorialRadius!.Value;
        var h0 = s.PrimaryPhysics!.Value.Position.Magnitude - R;
        Assert.InRange(h0, -0.5, 0.0);
        Vec3 Fixed() { var q = s.PrimaryPhysics!.Value; return BodyFixedFrame.FromInertial(q.Position, run.Body.RotationAngleAt(q.UniversalTime)); }
        var p0 = Fixed();
        s.SetEvaInputOverride(new EvaInput(Forward: 1), 100);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        var moved = (Fixed() - p0).Magnitude;
        _out.WriteLine($"swam {moved:F2} m in 2 s, centre {h0:F2} m under the plane");
        Assert.InRange(moved, 1.0, 3.0);
        Assert.Null(s.Board());
    }
}
