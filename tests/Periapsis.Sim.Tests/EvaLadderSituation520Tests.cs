// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 520: a person holding a ladder takes the situation of the craft they hold (floating: splashed, standing on the ground: landed);
/// a person on their own keeps the old rules (standing: landed, swimming: splashed).
/// </summary>
[Trait("Tier", "Install")]
public class EvaLadderSituation520Tests
{
    private static readonly Lazy<BodyElevationCatalog?> Shared = new(() => BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    private const string PodCraft = """
        ship = ladder pod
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

    private static Vec3 OceanPoint(BodyElevationSampler sampler, double R)
    {
        var lat = -0.096910 * System.Math.PI / 180.0;
        var lonPad = (90.0 - DemoFreePlaySession.StockPadLongitudeDegrees) * System.Math.PI / 180.0;
        for (var d = 0.0; d < 60.0; d += 0.25)
        {
            var lon = lonPad - d * System.Math.PI / 180.0;
            if (sampler.TryGetElevationMetres(5, lat, lon, out var h) && h < -200.0)
                return BodyFixedFrame.FromElevationSpherical(lat, lon - 0.5 * System.Math.PI / 180.0, R + 1.0);
        }
        throw new InvalidOperationException("no open sea found east of the pad");
    }

    private static DemoFreePlaySession? Build(bool sea, string dir)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var craftPath = Path.Combine(dir, "w.craft");
        File.WriteAllText(craftPath, PodCraft);
        var session = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Shared.Value, CraftPath = craftPath, RequestRunway = false, SpawnOnPad = true,
        }).Session;
        for (var i = 0; i < 30; i++)
            session.Step(0.02);
        if (sea)
        {
            var body = session.World.Bodies.First(b => b.Id == session.PadBodyId);
            var mass = session.PrimaryInventory?.TotalMassKg ?? 1000.0;
            session.SetPrimaryPhysics(CraftSpawn.SurfacePhysicsState(body, session.UniversalTime, mass, bodyFixedPosition: OceanPoint(Shared.Value!.Sampler, body.EquatorialRadius!.Value)));
            for (var i = 0; i < 6 * 50; i++)
                session.Step(0.02);
        }
        return session;
    }

    private static string TempDir()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-ladder520-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [InstallFact]
    public void A_person_on_the_ladder_of_a_floating_craft_is_splashed_and_one_swimming_alone_is_too()
    {
        var dir = TempDir();
        try
        {
            if (Build(sea: true, dir) is not { } s)
                return;
            Assert.True(s.IsSplashed);
            var name = s.PrimaryCrew.Values.SelectMany(n => n).First();
            s.EvaStartsOnLadder = true;
            Assert.Null(s.EvaRefusal(name));
            Assert.Equal("'nobody' is not aboard", s.EvaRefusal("nobody"));
            Assert.Null(s.GoEva(name));
            for (var i = 0; i < 25; i++)
                s.Step(0.02);
            Assert.True(s.EvaHeld, "the person did not start on the ladder");
            Assert.True(s.IsSplashed);
            Assert.Equal(VesselSituation.Splashed, s.PrimarySituation());
            Assert.Equal(Periapsis.Sim.Science.ScienceSituation.Splashed, s.CurrentScienceSituation());
            Assert.Equal(VesselSituation.Splashed, s.VesselList().First(r => r.IsControlled).Situation);

            // Letting go (the jump) puts them in the water on their own: still splashed, by their own float.
            s.SetEvaInputOverride(new EvaInput(Up: 1), 3);
            for (var i = 0; i < 150; i++)
                s.Step(0.02);
            Assert.False(s.EvaHeld);
            Assert.True(s.EvaSwimming);
            Assert.Equal(VesselSituation.Splashed, s.PrimarySituation());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Plan 1547: with <c>EvaCameraBeforeLadder</c> on and the head's camera known the person who steps out is aligned with it and not held to the rungs (which face another way). Plan 1549: the default is off, the person starts on the ladder.</summary>
    [InstallTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_person_stepping_out_with_a_camera_is_aligned_with_it_and_not_put_on_the_ladder(bool cameraBeforeLadder)
    {
        var dir = TempDir();
        try
        {
            if (Build(sea: false, dir) is not { } s)
                return;
            var name = s.PrimaryCrew.Values.SelectMany(n => n).First();
            s.TryPrimaryPhys(out var pod, out _);
            var up = pod.Position.Normalized;
            var east = Vec3.Cross(Vec3.UnitZ, up).Normalized;
            Assert.False(s.EvaCameraBeforeLadder, "plan 1549: the default is to start on the ladder");
            s.EvaStartsOnLadder = true;
            s.EvaCameraBeforeLadder = cameraBeforeLadder;
            s.EvaCameraForward = (east * 0.8 + up * 0.2).Normalized;
            s.EvaCameraUp = up;
            Assert.Null(s.GoEva(name));
            for (var i = 0; i < 25; i++)
                s.Step(0.02);
            Assert.Equal(!cameraBeforeLadder, s.EvaHeld);
            if (cameraBeforeLadder)
            {
                s.TryPrimaryPhys(out var person, out _);
                var personUp = person.Position.Normalized;
                var heading = (east - personUp * Vec3.Dot(east, personUp)).Normalized;
                var att = s.EffectiveAttitude;
                Assert.True(Vec3.Dot(att.Rotate(Vec3.UnitZ), heading) > System.Math.Cos(2 * System.Math.PI / 180.0));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [InstallFact]
    public void A_person_on_the_ladder_of_a_landed_craft_is_landed_and_not_flying_low()
    {
        var dir = TempDir();
        try
        {
            if (Build(sea: false, dir) is not { } s)
                return;
            var name = s.PrimaryCrew.Values.SelectMany(n => n).First();
            s.EvaStartsOnLadder = true;
            Assert.Null(s.GoEva(name));
            for (var i = 0; i < 25; i++)
                s.Step(0.02);
            Assert.True(s.EvaHeld, "the person did not start on the ladder");
            Assert.Equal(ActionText.OnlyFromCrewed, s.EvaRefusal(name));
            Assert.False(s.IsSplashed);
            Assert.Equal(VesselSituation.Landed, s.PrimarySituation());
            Assert.Equal(Periapsis.Sim.Science.ScienceSituation.Landed, s.CurrentScienceSituation());
            Assert.Equal(VesselSituation.Landed, s.VesselList().First(r => r.IsControlled).Situation);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
