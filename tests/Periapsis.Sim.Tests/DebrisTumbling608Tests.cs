// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit;
using Xunit.Abstractions;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 608: debris (staged-off parts, craft a decoupler let go) keeps the turning rate it had at separation, a decoupler's push off the
/// piece's axis spins it, in air it turns under aerodynamic torque, and the rate is saved.
/// </summary>
[Trait("Tier", "Install")]
public class DebrisTumbling608Tests
{
    private readonly ITestOutputHelper _out;
    public DebrisTumbling608Tests(ITestOutputHelper o) => _out = o;

    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);

    private static SimWorld MakeWorld() => new(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });

    private static RailsVessel MakeRails() => new(2, new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, "Spinner");

    [InstallFact]
    public void A_spinning_crafts_dropped_stage_keeps_the_spin_and_moves_on_the_turn()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "pod", new Pose(new Vec3(0, 4, 0), Quat.Identity), 2.0),
            new CraftAssemblyPart("dec_2", "Decoupler_1", new Pose(new Vec3(0, 2, 0), Quat.Identity), 0.5, ParentInstanceId: "pod_1"),
            new CraftAssemblyPart("tank_3", "tank", new Pose(new Vec3(0, 0, 0), Quat.Identity), 1.5, ParentInstanceId: "dec_2"),
        };
        world.AddVessel(MakeRails(), new Periapsis.Sim.Resources.ResourceInventory(4000), parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        var v0 = world.Vessels[0].Vessel.RelativeState(1e14).Velocity;
        var spin = new Vec3(0.2, 0.0, 0.5);

        world.DecouplerSplit(0, new HashSet<string> { "dec_2" }, angularVelocityBody: spin);

        var debris = world.Vessels[1];
        Assert.NotNull(debris.AngularVelocity);
        Assert.True((debris.AngularVelocity!.Value - spin).Magnitude < 1e-9, $"debris rate {debris.AngularVelocity}");
        // The stage is below the centre of mass: it also moves with the turn (v = omega x r), a speed of about |omega| x lever.
        var dv = world.Vessels[1].Vessel.RelativeState(1e14).Velocity - v0;
        Assert.True(dv.Magnitude > 0.1, $"tangential dv {dv.Magnitude}");
    }

    [InstallFact]
    public void A_decoupler_kick_off_the_pieces_axis_imparts_rotation_and_one_on_the_axis_does_not()
    {
        Vec3? Kick(Vec3 decouplerPos)
        {
            var world = MakeWorld();
            var parts = new[]
            {
                new CraftAssemblyPart("core_1", "core", new Pose(Vec3.Zero, Quat.Identity), 3000.0),
                new CraftAssemblyPart("dec_2", "radialDecoupler", new Pose(decouplerPos, Quat.Identity), 50.0, ParentInstanceId: "core_1"),
                new CraftAssemblyPart("boostA_3", "booster", new Pose(new Vec3(1.3, 0.5, 0), Quat.Identity), 1500.0, ParentInstanceId: "dec_2"),
                new CraftAssemblyPart("boostB_4", "booster", new Pose(new Vec3(1.3, -0.5, 0), Quat.Identity), 1500.0, ParentInstanceId: "boostA_3"),
            };
            world.AddVessel(MakeRails(), new Periapsis.Sim.Resources.ResourceInventory(6000), parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
            world.DecouplerSplit(0, new HashSet<string> { "dec_2" },
                ejectionImpulseByDecouplerId: new Dictionary<string, double> { ["dec_2"] = 1000 });
            return world.Vessels[1].AngularVelocity;
        }

        var off = Kick(new Vec3(0.6, 0.3, 0));
        Assert.NotNull(off);
        Assert.True(off!.Value.Magnitude > 1e-3, $"off-axis kick rate {off.Value.Magnitude}");
        _out.WriteLine($"off-axis kick: {off.Value.Magnitude:F4} rad/s");
        var on = Kick(new Vec3(0.6, 0, 0));
        Assert.True(on is null || on.Value.Magnitude < 1e-9, $"on-axis kick rate {on?.Magnitude}");
    }

    [InstallFact]
    public void The_turning_rate_round_trips_through_a_save()
    {
        var world = MakeWorld();
        var parts = new[] { new CraftAssemblyPart("a_1", "pod", new Pose(Vec3.Zero, Quat.Identity), 1.0) };
        world.AddVessel(MakeRails(), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts, attitude: Quat.Identity);
        world.SetAttitudeState(0, Quat.Identity, new Vec3(0.1, -0.25, 0.75));

        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { Body }).Vessels[0];

        Assert.NotNull(loaded.AngularVelocity);
        Assert.True((loaded.AngularVelocity!.Value - new Vec3(0.1, -0.25, 0.75)).Magnitude < 1e-9);
    }

    private static string StackCraft() => """
        ship = tumble608
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = Decoupler.1_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = Decoupler.1_2
        	pos = 0,-0.455,0
        	rot = 0,0,0,1
        	link = fuelTank_3
        	attN = top,mk1pod_v2_1
        	istg = 0
        	dstg = 1
        	sqor = 0
        }
        PART
        {
        	part = fuelTank_3
        	pos = 0,-1.4,0
        	rot = 0,0,0,1
        	link = fuelTank_4
        	attN = top,Decoupler.1_2
        	istg = -1
        	dstg = 1
        	sqor = -1
        }
        PART
        {
        	part = fuelTank_4
        	pos = 0,-3.275,0
        	rot = 0,0,0,1
        	link = liquidEngine2_6
        	attN = top,fuelTank_3
        	istg = -1
        	dstg = 1
        	sqor = -1
        }
        PART
        {
        	part = liquidEngine2_6
        	pos = 0,-5.15,0
        	rot = 0,0,0,1
        	attN = top,fuelTank_4
        	istg = -1
        	dstg = 1
        	sqor = -1
        }
        """;

    /// <summary>The stage dropped at 2 km (or 200 km) turns: in air under aerodynamic torque, in vacuum only with the spin it was given.</summary>
    private (double AngleDegrees, double AoAEndDegrees, double OmegaEnd, int Parts) StageFlight(double altitude, Vec3? spin, double seconds, bool sideways = false)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot!;
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var dir = Path.Combine(TestTemp.Root, "periapsis-tumble608-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var craftPath = Path.Combine(dir, "t.craft");
            File.WriteAllText(craftPath, StackCraft());
            var session = DemoFreePlaySession.Create(
                bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"), bodiesConfigText: bodiesText, spawnOnPad: true,
                externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
                physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
                dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
            Assert.True(session.TryPrimaryPhys(out var phys, out var body));
            var up = phys.Position.Normalized;
            var pos = up * (body.EquatorialRadius!.Value + altitude);
            // Sideways: the stack points up and the air meets it from the side, the worst case for the stage's attitude (AoA 90 deg).
            var side = Vec3.Cross(up, Vec3.UnitZ).Normalized;
            var vel = BodyFixedFrame.SurfaceVelocity(pos, body.RotationPeriod) + (sideways ? side * -200.0 : up * 200.0);
            session.SetPrimaryPhysics(phys with { Position = pos, Velocity = vel });
            session.SpawnedOnPad = false;
            if (spin is { } w)
                session.SetPrimaryAngularVelocity(w);
            session.SetControls(session.CurrentControls with { StageRequested = true });
            session.Step(0.02);
            Assert.Equal(2, session.VesselCount);
            var a0 = session.World.Vessels[1].Attitude ?? Quat.Identity;
            for (var s = 0; s < (int)(seconds / 0.02); s++)
                session.Step(0.02);
            var e = session.World.Vessels[1];
            var a1 = e.Attitude ?? Quat.Identity;
            var angle = AngleBetween(a0, a1);
            // Angle of attack of the stage's long axis against the air.
            var st = e.Vessel.RelativeState(body.Mu);
            var air = st.Velocity - BodyFixedFrame.SurfaceVelocity(st.Position, body.RotationPeriod);
            var axis = a1.Rotate(CraftAssembly.AssemblyToBodyPosition(Vec3.UnitY));
            var aoa = System.Math.Acos(System.Math.Clamp(Vec3.Dot(axis, air.Normalized), -1, 1)) * 180 / System.Math.PI;
            return (angle, aoa, e.AngularVelocity?.Magnitude ?? 0.0, e.AssemblyParts?.Count ?? 0);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static double AngleBetween(Quat a, Quat b)
    {
        var d = (b * a.Inverse).Normalized;
        return 2 * System.Math.Acos(System.Math.Clamp(System.Math.Abs(d.W), 0, 1)) * 180 / System.Math.PI;
    }

    [InstallFact]
    public void Atmospheric_debris_turns_under_aerodynamic_torque_and_a_vacuum_piece_without_spin_does_not_and_a_spun_up_stage_keeps_its_rate()
    {
        Assert.NotNull(Periapsis.Data.Tests.KspCorpus.InstallRoot);
        var air = StageFlight(2000, null, 12.0, sideways: true);
        _out.WriteLine($"2 km, sideways: turned {air.AngleDegrees:F1} deg in 12 s, axis-to-air {air.AoAEndDegrees:F1} deg, rate {air.OmegaEnd:F3} rad/s, {air.Parts} parts");
        Assert.True(air.AngleDegrees > 5.0, $"the stage in air turned only {air.AngleDegrees:F2} deg");
        // The stack axis (assembly +Y) runs from the engine up to the pod end; it ends pointing against the motion, so the heavy engine end leads.
        Assert.True(air.AoAEndDegrees > 120.0, $"axis-to-air {air.AoAEndDegrees:F1} deg: the heavy end did not turn forward");

        var vac = StageFlight(300_000, null, 12.0);
        _out.WriteLine($"300 km, no spin: turned {vac.AngleDegrees:F3} deg");
        Assert.True(vac.AngleDegrees < 1.0, $"a stage in vacuum with no spin turned {vac.AngleDegrees:F3} deg");

        // A spun-up stage in vacuum keeps turning at the rate it had.
        var spun = StageFlight(300_000, new Vec3(0, 0, 0.5), 10.0);
        _out.WriteLine($"300 km, spin 0.5 rad/s: turned {spun.AngleDegrees:F1} deg in 10 s, rate {spun.OmegaEnd:F3}");
        Assert.True(System.Math.Abs(spun.OmegaEnd - 0.5) < 0.05, $"rate {spun.OmegaEnd:F3}");
        Assert.True(spun.AngleDegrees > 20, $"turned {spun.AngleDegrees:F1}");
    }
}
