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
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 639: debris that is unloaded in an atmosphere is destroyed and never blocks hub warp; a booster pushed off by a radial decoupler turns at a plausible rate
/// (its own inertia, not a point mass); a dropped stage collides with the rocket it left.
/// </summary>
public sealed class DebrisWarpSpinCollision639Tests
{
    private readonly ITestOutputHelper _out;
    public DebrisWarpSpinCollision639Tests(ITestOutputHelper o) => _out = o;

    private const string BodiesText = """
        BODY
        {
            id = 2
            name = Homelike
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21549.425
            atmTop = 70000
            warpAltitudeLimits = 0 30000 30000 60000 120000 240000 480000 600000
        }
        """;

    // ---- warp ----------------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession SpaceSession() =>
        TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, altitudeAboveSurface: 100_000, bodiesConfigText: BodiesText);

    private static void AddDebris(DemoFreePlaySession session, double altitude, double speed, string name = "Stage-debris")
    {
        var mu = 3.5316e12;
        var state = new StateVector(new Vec3(600_000 + altitude, 0, 0), new Vec3(-30.0, speed, 0));
        var elements = TwoBody.ElementsFromState(mu, state, epoch: session.UniversalTime, bodyRefId: 2);
        session.World.AddVessel(new RailsVessel(2, elements, session.UniversalTime, name), partNames: new List<string> { "tank" });
    }

    [Fact]
    public void Debris_unloaded_in_the_air_on_a_falling_path_is_destroyed_when_flight_is_left()
    {
        var session = SpaceSession();
        AddDebris(session, 40_000, 300.0); // in the atmosphere, far below a circular speed
        AddDebris(session, 90_000, 300.0); // above the atmosphere: falls, but nothing is unloaded in air
        AddDebris(session, 40_000, 2_400.0); // in the air at orbital speed (circular there is 2,350 m/s): not on a falling path
        Assert.Equal(4, session.VesselCount);

        var destroyed = session.DestroyDoomedUnloadedVessels(leavingFlight: true);

        Assert.Equal(1, destroyed);
        Assert.Equal(3, session.VesselCount);
    }

    [Fact]
    public void Debris_left_as_the_session_vessel_after_a_recovery_does_not_block_hub_warp()
    {
        var session = SpaceSession();
        AddDebris(session, 40_000, 300.0);
        // The craft goes (a recovery or a termination): with nothing else controllable the debris is what the session loads as its vessel.
        Assert.Null(session.RemoveVessel(DemoFreePlaySession.PrimaryVesselIndex, VesselRemoval.Terminate));
        Assert.Equal(1, session.VesselCount);
        Assert.True(session.IsUncontrollableVessel(DemoFreePlaySession.PrimaryVesselIndex));
        session.Frozen = true; // the hub

        // Even before it is destroyed, debris never makes the hub refuse a rails rate...
        Assert.Equal(10_000.0, session.ClampWarpRate(10_000.0));
        // ...and leaving the flight destroys it.
        Assert.Equal(1, session.DestroyDoomedUnloadedVessels(leavingFlight: true));
        Assert.Equal(0, session.VesselCount);
        Assert.Equal(10_000.0, session.ClampWarpRate(10_000.0));

        // A craft (not debris) in the air still refuses a rails rate: the plan 631 rule for the active vessel is untouched.
        var craft = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, altitudeAboveSurface: 50_000, bodiesConfigText: BodiesText);
        craft.Frozen = true;
        Assert.Equal(1.0, craft.ClampWarpRate(100.0));
    }

    // ---- install-backed fixtures ---------------------------------------------------------------------------------------------

    private static string Craft(string name, string parts) => $"""
        ship = {name}
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        {parts}
        """;

    private const string PodAndCore = """
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = fuelTank_3
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = fuelTank_3
        	pos = 0,-1.4,0
        	rot = 0,0,0,1
        	link = radialDecoupler_4
        	attN = top,mk1pod_v2_1
        	istg = -1
        	dstg = 1
        	sqor = -1
        }
        """;

    /// <summary>A Thumper on a radial decoupler hung 0.3 m above the booster's centre, on a pod and a tank.</summary>
    private static string ThumperCraft() => Craft("thumper639", PodAndCore + """
        PART
        {
        	part = radialDecoupler_4
        	pos = 0.75,-1.1,0
        	rot = 0,0,0,1
        	link = solidBooster1-1_5
        	srfN = srfAttach,fuelTank_3
        	istg = 0
        	dstg = 1
        	sqor = 0
        }
        PART
        {
        	part = solidBooster1-1_5
        	pos = 1.45,-1.4,0
        	rot = 0,0,0,1
        	srfN = srfAttach,radialDecoupler_4
        	istg = -1
        	dstg = 1
        	sqor = -1
        }
        """);

    private static DemoFreePlaySession InstallSession(string craftText, string dir, out BodyRecord body)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot!;
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var craftPath = Path.Combine(dir, "t.craft");
        File.WriteAllText(craftPath, craftText);
        var session = DemoFreePlaySession.Create(
            bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"), bodiesConfigText: bodiesText, spawnOnPad: true,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
            dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        Assert.True(session.TryPrimaryPhys(out var phys, out body));
        // 300 km up, in vacuum, on the way round: nothing but the push and the collision acts.
        var up = phys.Position.Normalized;
        var pos = up * (body.EquatorialRadius!.Value + 300_000);
        var vel = Vec3.Cross(up, Vec3.UnitZ).Normalized * System.Math.Sqrt(body.Mu / pos.Magnitude);
        session.SetPrimaryPhysics(phys with { Position = pos, Velocity = vel });
        session.SpawnedOnPad = false;
        return session;
    }

    private static string NewDir()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-639-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_thumper_pushed_off_by_a_radial_decoupler_turns_at_a_plausible_rate()
    {
        Assert.NotNull(Periapsis.Data.Tests.KspCorpus.InstallRoot);
        var dir = NewDir();
        try
        {
            var session = InstallSession(ThumperCraft(), dir, out _);
            session.SetControls(session.CurrentControls with { StageRequested = true });
            session.Step(0.02);
            Assert.Equal(2, session.VesselCount);

            var piece = session.World.Vessels[1];
            var partsMassKg = piece.AssemblyParts!.Sum(p => p.MassKg ?? 0.0);
            var omega = piece.AngularVelocity?.Magnitude ?? 0.0;
            // The largest turn any push at the decoupler could give a rod of this mass and length (the lever at its end): omega = J (L/2) / (m L^2 / 12) = 6 J / (m L).
            // The Thumper's stack nodes are 3.92 m either side of its centre (L = 7.84 m); J is the decoupler's 250 kgf s.
            var impulse = 250.0 * DecouplerEjection.NewtonsPerKilogramForce;
            var bound = 6.0 * impulse / (partsMassKg * 7.84);
            _out.WriteLine($"Thumper piece {partsMassKg:F0} kg, {piece.AssemblyParts!.Count} parts: separation rate {omega:F4} rad/s, plausible bound {bound:F4} rad/s");
            Assert.True(partsMassKg > 5_000, $"mass {partsMassKg}: the piece should carry the Thumper's propellant");
            Assert.True(omega > 1e-4, $"rate {omega}: a decoupler off the booster's centre gives it some turn");
            Assert.True(omega < bound, $"rate {omega:F4} rad/s is over the plausible bound {bound:F4}");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static string StackCraft() => Craft("collide639", """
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
        	attN = top,fuelTank_3
        	istg = -1
        	dstg = 1
        	sqor = -1
        }
        """);

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_dropped_stage_that_is_driven_back_at_the_rocket_collides_with_it()
    {
        Assert.NotNull(Periapsis.Data.Tests.KspCorpus.InstallRoot);
        var dir = NewDir();
        try
        {
            var session = InstallSession(StackCraft(), dir, out var body);
            session.SetControls(session.CurrentControls with { StageRequested = true });
            session.Step(0.02);
            Assert.Equal(2, session.VesselCount);
            Assert.Equal(1, session.SeparatingPieceCount);
            session.SetControls(session.CurrentControls with { StageRequested = false });

            // The exemption lasts only while the part boxes touch at the joint (before plan 639: while the two bounding spheres overlapped, tens of metres
            // for a rocket): a few steps after the push the stage is a normal piece.
            for (var s = 0; s < 5; s++)
                session.Step(0.02);
            Assert.Equal(0, session.SeparatingPieceCount);

            // Drive the rocket back at the stage at 2 m/s along the line between them: it must meet the stage's hull and bounce, not pass through it.
            Assert.True(session.TryPrimaryPhys(out var primary, out _));
            var debris = session.World.Vessels[1].Vessel.RelativeState(body.Mu);
            var line = (debris.Position - primary.Position).Normalized;
            session.SetPrimaryPhysics(primary with { Velocity = primary.Velocity + line * 4.0 }); // the separation push has them moving apart at about 1.4 m/s
            Assert.True(session.TryPrimaryPhys(out var driven, out _));
            var closingBefore = -Vec3.Dot(debris.Velocity - driven.Velocity, line); // positive while they approach each other
            Assert.True(closingBefore > 1.5, $"closing speed before the touch {closingBefore:F2}");

            var minClosing = double.MaxValue;
            for (var s = 0; s < 300; s++)
            {
                session.Step(0.02);
                Assert.True(session.TryPrimaryPhys(out var p, out _));
                var d = session.World.Vessels[1].Vessel.RelativeState(body.Mu);
                minClosing = System.Math.Min(minClosing, -Vec3.Dot(d.Velocity - p.Velocity, line));
            }
            _out.WriteLine($"closing speed along the line: {closingBefore:F2} m/s before the touch, least {minClosing:F2} m/s after");
            Assert.True(minClosing < 0.2, $"the stage passed through the rocket: it was still closing at {minClosing:F2} m/s");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
