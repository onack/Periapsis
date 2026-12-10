// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 606: an armed grabbing unit latches onto what it touches (a vessel by a dock-style union, the ground by a saved marker), and Release, Decouple and
/// Free Pivot work and survive a save. The capture numbers come from the part config (stock: range 0.1 m, facing 0.733, closing speed 1 m/s).
/// </summary>
public class GrappleCapture606Tests
{
    private const int BodyId = 2;
    private const double Mu = 1e14;
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    private const string ClawModules = """
            MODULE
            {
                name = ModuleGrappleNode
                nodeTransformName = ArticulatedCap
                captureRange = 0.1
                captureMinFwdDot = 0.733
                captureMaxRvel = 1
            }
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Deploy
                startEventGUIName = Arm
                endEventGUIName = Disarm
                actionGUIName = Toggle Arming
            }
        """;

    private const string Parts = $$"""
        PART
        {
            name = test.tank
            title = Test Tank
            category = FuelTank
            mass = 0.1
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,2,1.25
            }
        }
        PART
        {
            name = test.claw
            title = Test Claw
            category = Coupling
            mass = 0.075
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,0.3,1.25
            }
        {{ClawModules}}
        }
        PART
        {
            name = test.probe
            title = Test Probe
            category = Pods
            mass = 0.01
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1,1
            }
        }
        """;

    private const string BodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    private static string CraftText(string animTime) => $$"""
        ship = Claw Craft
        version = periapsis-test
        type = VAB
        PART
        {
            part = test.tank_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.claw_2
        }
        PART
        {
            part = test.claw_2
            pos = 0,1.15,0
            rot = 0,0,0,1
            MODULE
            {
                name = ModuleAnimateGeneric
                animTime = {{animTime}}
            }
        }
        """;

    private static DemoFreePlaySession CreateSession(string animTime)
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0, ["ElectricCharge"] = 0.0 };
        var dir = Path.Combine(TestTemp.Root, "periapsis-606-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "claw.craft");
        File.WriteAllText(craftPath, CraftText(animTime));
        var s = DemoFreePlaySession.Create(
            bodyId: BodyId, altitudeAboveSurface: 100_000, bodiesConfigText: BodyText,
            spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        // A tiny throttle keeps the primary in the physics step, which is what unpacks a neighbour into the bubble.
        s.SetControls(s.CurrentControls with { Throttle = 0.01 });
        return s;
    }

    /// <summary>A one-part probe <paramref name="offsetBody"/> metres from the primary (body frame), moving <paramref name="relativeVelocityBody"/> relative to it.</summary>
    private static int AddProbe(DemoFreePlaySession s, Vec3 offsetBody, Vec3 relativeVelocityBody)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var attitude = s.EffectiveAttitude;
        var state = new StateVector(phys.Position + attitude.Rotate(offsetBody), phys.Velocity + attitude.Rotate(relativeVelocityBody));
        var elements = TwoBody.ElementsFromState(body.Mu, state, s.UniversalTime, body.Id);
        s.World.AddVessel(
            new RailsVessel(body.Id, elements, s.UniversalTime, name: "Probe"),
            partNames: new[] { "test_probe" },
            assemblyParts: new[] { new CraftAssemblyPart("probe_root", "test_probe", new Pose(Vec3.Zero, Quat.Identity), 10.0) },
            attitude: attitude);
        return s.World.Vessels.Count - 1;
    }

    private static string ClawId(DemoFreePlaySession s) =>
        s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "test_claw").PartInstanceId;

    /// <summary>The probe overlaps the claw's top face by 5 cm, straight ahead of its open axis.</summary>
    private static readonly Vec3 AheadOfClaw = new(0, 0, 1.25);

    private static void Run(DemoFreePlaySession s, int steps)
    {
        for (var i = 0; i < steps; i++)
            s.Step(0.02);
    }

    // ── The numbers ──

    [Fact]
    public void Capture_numbers_are_read_from_the_part_config()
    {
        var def = PartCatalogue.FromText(Parts).ByName["test_claw"];
        Assert.Equal(new GrappleSpec(0.1, 0.733, 1.0), GrappleCapture.SpecOf(def));
        Assert.Null(GrappleCapture.SpecOf(PartCatalogue.FromText(Parts).ByName["test_tank"]));
        var other = PartCatalogue.FromText(Parts.Replace("captureMaxRvel = 1", "captureMaxRvel = 2.5")).ByName["test_claw"];
        Assert.Equal(2.5, GrappleCapture.SpecOf(other)!.Value.MaxRelativeSpeed, 12);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Both_stock_grabbing_units_carry_the_numbers_the_rule_uses()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        foreach (var name in new[] { "GrapplingDevice", "smallClaw" })
        {
            var spec = GrappleCapture.SpecOf(catalogue.ByName[name]);
            Assert.NotNull(spec);
            Assert.Equal(GrappleSpec.Stock, spec!.Value);
        }
    }

    [Fact]
    public void The_latch_test_needs_arming_a_square_facing_and_a_low_closing_speed()
    {
        var spec = GrappleSpec.Stock;
        Assert.True(GrappleCapture.CanLatch(spec, armed: true, gapMetres: 0, forwardDot: 0.9, closingSpeed: 0.5));
        Assert.False(GrappleCapture.CanLatch(spec, armed: false, 0, 0.9, 0.5)); // shielded
        Assert.False(GrappleCapture.CanLatch(spec, true, 0, 0.5, 0.5));        // facing away
        Assert.False(GrappleCapture.CanLatch(spec, true, 0, 0.9, 1.5));        // too fast
        Assert.False(GrappleCapture.CanLatch(spec, true, 0.5, 0.9, 0.5));      // out of reach
        Assert.True(GrappleCapture.CanLatch(spec, true, 0.1, 0.733, 1.0));     // the edges are inside
    }

    // ── A union at the contact ──

    private static CraftAssemblyPart Part(string id, string name, Vec3 pos, string? parent) =>
        new(id, name, new Pose(pos, Quat.Identity), 1.0, ParentInstanceId: parent);

    private static readonly BodyRecord[] Bodies = { new(BodyId, Mu, 1e12, null, 600_000) };

    private static SimWorld TwoVessels(out string clawId)
    {
        var w = new SimWorld(Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        RailsVessel Rails(string name, Vec3 pos) => new(BodyId,
            TwoBody.ElementsFromState(Mu, new StateVector(pos, new Vec3(0, System.Math.Sqrt(Mu / 700_000.0), 0)), 0, BodyId), 0, name);
        var a = new[] { Part("a.tank", "test_tank", Vec3.Zero, null), Part("a.claw", "test_claw", new Vec3(0, 1.2, 0), "a.tank") };
        var b = new[] { Part("b.hull", "test_tank", Vec3.Zero, null), Part("b.tail", "test_probe", new Vec3(0, -1.2, 0), "b.hull") };
        w.AddVessel(Rails("Alpha", new Vec3(700_000, 0, 0)), partNames: a.Select(p => p.PartName).ToList(), assemblyParts: a, attitude: Quat.Identity);
        w.AddVessel(Rails("Asteroid", new Vec3(700_000, 0, 2.5)), partNames: b.Select(p => p.PartName).ToList(), assemblyParts: b, attitude: Quat.Identity);
        clawId = "a.claw";
        return w;
    }

    [Fact]
    public void A_latch_joins_the_two_vessels_at_the_named_parts_without_moving_either()
    {
        var w = TwoVessels(out var claw);
        var before = w.Vessels[1].Vessel.RelativeState(Mu).Position - w.Vessels[0].Vessel.RelativeState(Mu).Position;
        var r = w.TryDock(0, 1, 20, 1e9, claw, "b.hull");
        Assert.True(r.Success, r.Reason);

        var v = Assert.Single(w.Vessels);
        Assert.Equal(4, v.AssemblyParts!.Count);
        Assert.Equal("Alpha", v.DockedNames![claw]);
        Assert.Equal("Asteroid", v.DockedNames["b.hull"]);
        Assert.Equal("b.hull", GrappleCapture.LatchCutId(v.AssemblyParts, v.DockedNames, claw));
        // Nothing was re-posed: the held vessel's hull sits where it was, relative to the claw (assembly frame, tank half 1 below the origin y=0 of the held centre).
        var held = v.AssemblyParts.Single(p => p.PartInstanceId == "b.hull");
        Assert.Equal(claw, held.ParentInstanceId);
        Assert.True(before.Magnitude > 0);
        var clawPose = v.AssemblyParts.Single(p => p.PartInstanceId == claw).LocalPose.Position;
        var gap = (held.LocalPose.Position - clawPose).Magnitude;
        Assert.InRange(gap, 2.4, 2.6); // 2.5 m apart along the body Z, as the two centres were
    }

    [Fact]
    public void Release_cuts_the_latch_and_each_piece_gets_its_name_back()
    {
        var w = TwoVessels(out var claw);
        Assert.True(w.TryDock(0, 1, 20, 1e9, claw, "b.hull").Success);
        var v = w.Vessels[0];
        var cut = GrappleCapture.LatchCutId(v.AssemblyParts, v.DockedNames, claw)!;
        var names = new Dictionary<string, string> { [cut] = v.DockedNames![cut] };

        Assert.Equal(1, w.DecouplerSplit(0, new[] { cut }, pieceNameByCutPartId: names));
        Assert.Equal(2, w.Vessels.Count);
        Assert.Equal("Alpha", w.Vessels[0].Vessel.Name);
        Assert.Equal("Asteroid", w.Vessels[1].Vessel.Name);
        Assert.Contains(w.Vessels[0].AssemblyParts!, p => p.PartInstanceId == claw);
        Assert.Null(w.Vessels[0].DockedNames);
        Assert.Null(w.Vessels[1].DockedNames);
        Assert.Null(GrappleCapture.LatchCutId(w.Vessels[0].AssemblyParts, w.Vessels[0].DockedNames, claw));
    }

    [Fact]
    public void A_claw_on_the_captured_side_hangs_under_the_part_it_holds_and_release_still_cuts_that_edge()
    {
        var w = TwoVessels(out _);
        // The claw is on the second vessel (a.claw is just a part here); the first is the survivor and its tank is what the claw touches.
        // Make b's tail the claw by building the pair afresh.
        var wb = new SimWorld(Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        RailsVessel Rails(string name, Vec3 pos) => new(BodyId,
            TwoBody.ElementsFromState(Mu, new StateVector(pos, new Vec3(0, System.Math.Sqrt(Mu / 700_000.0), 0)), 0, BodyId), 0, name);
        var a = new[] { Part("a.tank", "test_tank", Vec3.Zero, null) };
        var b = new[] { Part("b.tank", "test_tank", Vec3.Zero, null), Part("b.claw", "test_claw", new Vec3(0, 1.2, 0), "b.tank") };
        wb.AddVessel(Rails("Station", new Vec3(700_000, 0, 0)), partNames: new[] { "test_tank" }, assemblyParts: a, attitude: Quat.Identity);
        wb.AddVessel(Rails("Visitor", new Vec3(700_000, 0, 2.5)), partNames: new[] { "test_tank", "test_claw" }, assemblyParts: b, attitude: Quat.Identity);
        Assert.True(wb.TryDock(0, 1, 20, 1e9, "a.tank", "b.claw").Success);

        var v = Assert.Single(wb.Vessels);
        Assert.Equal("a.tank", v.AssemblyParts!.Single(p => p.PartInstanceId == "b.claw").ParentInstanceId);
        Assert.Equal("b.claw", GrappleCapture.LatchCutId(v.AssemblyParts, v.DockedNames, "b.claw"));
        var names = new Dictionary<string, string> { ["b.claw"] = v.DockedNames!["b.claw"] };
        Assert.Equal(1, wb.DecouplerSplit(0, new[] { "b.claw" }, pieceNameByCutPartId: names));
        Assert.Equal("Visitor", wb.Vessels[1].Vessel.Name);
        Assert.Equal("Station", wb.Vessels[0].Vessel.Name);
        Assert.Null(w.Vessels[0].DockedNames);
    }

    [Fact]
    public void The_surface_marker_and_free_pivot_survive_a_save_and_load()
    {
        var w = TwoVessels(out var claw);
        w.SetDockedName(0, claw, GrappleCapture.SurfaceMarker);
        w.SetGrappleFreePivot(0, new Dictionary<string, bool> { [claw] = true });

        var loaded = SimWorld.FromFlightSave(w.ToFlightSaveText(), Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        var v = loaded.Vessels[0];
        Assert.True(GrappleCapture.HoldsSurface(v.DockedNames, claw));
        Assert.True(v.GrappleFreePivot![claw]);
        Assert.Null(loaded.Vessels[1].GrappleFreePivot);

        loaded.SetDockedName(0, claw, null);
        Assert.Null(loaded.Vessels[0].DockedNames);
    }

    [Fact]
    public void A_latched_pair_and_its_free_pivot_survive_a_save_and_a_release_after_the_load()
    {
        var w = TwoVessels(out var claw);
        Assert.True(w.TryDock(0, 1, 20, 1e9, claw, "b.hull").Success);
        w.SetGrappleFreePivot(0, new Dictionary<string, bool> { [claw] = true });

        var loaded = SimWorld.FromFlightSave(w.ToFlightSaveText(), Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        var v = Assert.Single(loaded.Vessels);
        Assert.Equal("b.hull", GrappleCapture.LatchCutId(v.AssemblyParts, v.DockedNames, claw));
        Assert.True(v.GrappleFreePivot![claw]);

        var names = new Dictionary<string, string> { ["b.hull"] = v.DockedNames!["b.hull"] };
        Assert.Equal(1, loaded.DecouplerSplit(0, new[] { "b.hull" }, pieceNameByCutPartId: names));
        Assert.Equal("Asteroid", loaded.Vessels[1].Vessel.Name);
        Assert.True(loaded.Vessels[0].GrappleFreePivot![claw]); // the claw's choice stays with the claw
    }

    // ── In a flight ──

    [Fact]
    public void A_shielded_claw_does_not_latch_and_a_claw_hit_faster_than_its_capture_speed_bounces_instead()
    {
        var shielded = CreateSession("0");
        var shieldedClaw = ClawId(shielded);
        Assert.False(AnimateGenericDeploy.IsArmed(shielded.DeployStateOf(shielded.World.Vessels[P], shieldedClaw)));
        AddProbe(shielded, AheadOfClaw, Vec3.Zero);
        Run(shielded, 40);
        Assert.Equal(2, shielded.World.Vessels.Count);
        Assert.Equal(0, shielded.GrappleLatchCount);
        Assert.False(shielded.IsGrappleLatched(P, shieldedClaw));

        // Armed, but the probe comes in at 3 m/s; the stock limit is 1 m/s, so it bounces.
        var fast = CreateSession("1");
        AddProbe(fast, AheadOfClaw, new Vec3(0, 0, -3.0));
        Run(fast, 40);
        Assert.Equal(2, fast.World.Vessels.Count);
        Assert.Equal(0, fast.GrappleLatchCount);
    }

    [Fact]
    public void The_part_menu_offers_Release_Decouple_and_Free_Pivot_and_Release_lets_go()
    {
        var s = CreateSession("1");
        var claw = ClawId(s);
        var before = s.GetAvailableActions(P, claw);
        Assert.False(before.Single(a => a.ActionId == DemoFreePlaySession.ActionGrappleRelease).Enabled); // holding nothing
        Assert.True(before.Single(a => a.ActionId == DemoFreePlaySession.ActionGrappleDecouple).Enabled);
        Assert.Equal("Free pivot", before.Single(a => a.ActionId == DemoFreePlaySession.ActionGrappleFreePivot).Label);

        Assert.True(AnimateGenericDeploy.IsArmed(s.DeployStateOf(s.World.Vessels[P], claw)));
        AddProbe(s, AheadOfClaw, Vec3.Zero);
        Run(s, 40);
        var joined = Assert.Single(s.World.Vessels);
        Assert.Equal(1, s.GrappleLatchCount);
        Assert.NotNull(GrappleCapture.LatchCutId(joined.AssemblyParts, joined.DockedNames, claw));
        Assert.Contains(joined.AssemblyParts!, p => p.PartInstanceId == "probe_root");
        Assert.True(s.IsGrappleLatched(P, claw));
        Assert.True(s.GetAvailableActions(P, claw).Single(a => a.ActionId == DemoFreePlaySession.ActionGrappleRelease).Enabled);

        Assert.Null(s.ExecuteAction(P, claw, DemoFreePlaySession.ActionGrappleRelease));
        Assert.Equal(2, s.World.Vessels.Count);
        Assert.Equal("Probe", s.World.Vessels[1].Vessel.Name);
        Assert.False(s.IsGrappleLatched(P, claw));
        Assert.True(AnimateGenericDeploy.IsArmed(s.DeployStateOf(s.World.Vessels[P], claw))); // still armed

        // The touch a release leaves behind does not latch again at once.
        Run(s, 20);
        Assert.Equal(1, s.GrappleLatchCount);
    }

    // ── The ground ──

    /// <summary>The claw hangs under the tank, open axis down (a half turn about Z), so it is what stands on the pad.</summary>
    private static string BottomClawCraft(string animTime) => $$"""
        ship = Claw Pad
        version = periapsis-test
        type = VAB
        PART
        {
            part = test.tank_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.claw_2
        }
        PART
        {
            part = test.claw_2
            pos = 0,-1.15,0
            rot = 0,0,1,0
            MODULE
            {
                name = ModuleAnimateGeneric
                animTime = {{animTime}}
            }
        }
        """;

    private static DemoFreePlaySession CreatePadSession(string animTime)
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0, ["ElectricCharge"] = 0.0 };
        var dir = Path.Combine(TestTemp.Root, "periapsis-606p-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "clawpad.craft");
        File.WriteAllText(craftPath, BottomClawCraft(animTime));
        return DemoFreePlaySession.Create(
            bodyId: BodyId, altitudeAboveSurface: 0, bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    [Fact]
    public void An_armed_claw_standing_on_the_ground_latches_onto_the_surface_and_release_lets_go()
    {
        var s = CreatePadSession("1");
        var claw = ClawId(s);
        Run(s, 60);
        Assert.True(s.IsLanded);
        Assert.True(s.IsGrappleHoldingSurface(P, claw));
        Assert.True(s.IsGrappleLatched(P, claw));
        Assert.Equal(1, s.GrappleLatchCount);

        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), new[] { new BodyRecord(BodyId, 3.5316e12, 84159286, null, 600_000) },
            new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        Assert.True(GrappleCapture.HoldsSurface(loaded.Vessels[0].DockedNames, claw));

        Assert.Null(s.ExecuteAction(P, claw, DemoFreePlaySession.ActionGrappleRelease));
        Assert.False(s.IsGrappleHoldingSurface(P, claw));
        Run(s, 20); // inside the cooldown it does not latch again
        Assert.False(s.IsGrappleHoldingSurface(P, claw));
    }

    [Fact]
    public void A_shielded_claw_on_the_ground_holds_nothing()
    {
        var s = CreatePadSession("0");
        Run(s, 60);
        Assert.True(s.IsLanded);
        Assert.False(s.IsGrappleHoldingSurface(P, ClawId(s)));
        Assert.Equal(0, s.GrappleLatchCount);
    }

    [Fact]
    public void Decouple_cuts_the_unit_off_its_mount_and_Free_Pivot_toggles_and_is_saved()
    {
        var s = CreateSession("1");
        var claw = ClawId(s);
        Assert.Null(s.ExecuteAction(P, claw, DemoFreePlaySession.ActionGrappleFreePivot));
        Assert.True(s.GrappleFreePivotOf(P, claw));
        Assert.Equal("Lock pivot", s.GetAvailableActions(P, claw).Single(a => a.ActionId == DemoFreePlaySession.ActionGrappleFreePivot).Label);

        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), new[] { new BodyRecord(BodyId, 3.5316e12, 84159286, null, 600_000) },
            new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        Assert.True(loaded.Vessels[0].GrappleFreePivot![claw]);

        Assert.Null(s.ExecuteAction(P, claw, DemoFreePlaySession.ActionGrappleFreePivot));
        Assert.False(s.GrappleFreePivotOf(P, claw));

        Assert.Null(s.ExecuteAction(P, claw, DemoFreePlaySession.ActionGrappleDecouple));
        Assert.Equal(2, s.World.Vessels.Count);
        Assert.Contains(s.World.Vessels[1].AssemblyParts!, p => p.PartInstanceId == claw);
    }
}
