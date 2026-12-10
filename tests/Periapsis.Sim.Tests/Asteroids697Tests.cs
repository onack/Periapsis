// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Sim.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.SpaceObjects;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 697 (docs/41 §9): a rock can be touched, a grabbing unit grabs it as it grabs a vessel (range, speed, facing from the part config), the craft takes its mass, a release gives it back, a drill
/// mines it down to its threshold, and a held rock is saved and loaded both ways. Every expected figure is a literal of the install's data (docs/41) or arithmetic on the fixture.
/// </summary>
public class Asteroids697Tests
{
    private const int BodyId = 2;
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    private const string PartsText = """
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
            MODULE
            {
                name = ModuleCommand
                minimumCrew = 0
            }
            RESOURCE
            {
                name = Ore
                amount = 0
                maxAmount = 1000
                flowMode = ALL_VESSEL
            }
            RESOURCE
            {
                name = ElectricCharge
                amount = 500
                maxAmount = 1000
                flowMode = ALL_VESSEL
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
        }
        PART
        {
            name = test.drill
            title = Test Asteroid Drill
            mass = 0.05
            MODULE
            {
                name = ModuleAsteroidDrill
                UseSpecialistBonus = true
                SpecialistEfficiencyFactor = 0.2
                SpecialistBonusBase = 0.05
                ExperienceEffect = DrillSkill
                DirectAttach = false
                PowerConsumption = 0.3
                Efficiency = 1
                ImpactRange = 1.5
            }
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION
        {
            name = Ore
            density = 0.01
        }
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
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
        ship = Rock Craft
        version = periapsis-test
        type = VAB
        PART
        {
            part = test.tank_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.claw_2
            link = test.drill_3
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
        PART
        {
            part = test.drill_3
            pos = 0,-1.0,0
            rot = 0,0,0,1
            link = test.tank_1
        }
        """;

    private static DemoFreePlaySession CreateSession(string animTime = "1")
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-697-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "rock.craft");
        File.WriteAllText(craftPath, CraftText(animTime));
        var s = DemoFreePlaySession.Create(
            bodyId: BodyId, altitudeAboveSurface: 100_000, bodiesConfigText: BodyText,
            spawnOnPad: false, elevationSampler: null, externalCraftPath: craftPath,
            externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        // A tiny throttle keeps the primary in the physics step, which is what runs the contacts.
        s.SetControls(s.CurrentControls with { Throttle = 0.01 });
        return s;
    }

    private static string ClawId(DemoFreePlaySession s) => s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "test_claw").PartInstanceId;

    private static string DrillId(DemoFreePlaySession s) => s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "test_drill").PartInstanceId;

    private static void Run(DemoFreePlaySession s, int steps, double dt = 0.02)
    {
        for (var i = 0; i < steps; i++)
            s.Step(dt);
    }

    private static double Ore(DemoFreePlaySession s) => s.PrimaryInventory!.Tanks.Where(t => t.Definition.Name == "Ore").Sum(t => t.Amount);

    /// <summary>
    /// Adds a rock of <paramref name="size"/> whose surface overlaps the claw's open face by 5 cm, closing on it at <paramref name="closing"/> m/s along the claw's axis, and returns its vessel index.
    /// <paramref name="sideways"/> puts it beside the tank instead of ahead of the claw.
    /// </summary>
    private static int AddRock(DemoFreePlaySession s, int size, double closing, bool sideways = false, AsteroidState? given = null)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var attitude = s.EffectiveAttitude;
        var claw = s.World.Vessels[P].AssemblyParts!.First(p => p.PartName == "test_claw");
        var open = GrappleCapture.WorldOut(claw, attitude);
        var clawBox = s.PartBoxesOfControlled().First(b => b.PartInstanceId == claw.PartInstanceId).Box;
        var radius = given?.RadiusMetres ?? SpaceObjectRules.Radius(size);
        // Plan 711: the rock is its hull, not a sphere, so its surface along the line to the craft is the hull's radius there.
        var probe = given ?? AsteroidGenerator.GenerateAt(697, 1, s.UniversalTime, TwoBody.ElementsFromState(body.Mu, new StateVector(phys.Position, phys.Velocity), s.UniversalTime, body.Id), size);
        var hull = RockCollider.For(probe.ShapeSeed);
        Vec3 centre;
        Vec3 inward; // the direction the rock moves to close on the craft
        if (!sideways)
        {
            centre = phys.Position + clawBox.Centre + open * (0.15 + radius * hull.RadiusAlong(open * -1.0) - 0.05);
            inward = open * -1.0;
        }
        else
        {
            var side = Vec3.Cross(open, Vec3.UnitX).Normalized;
            if (side.SqrMagnitude < 0.5)
                side = Vec3.Cross(open, Vec3.UnitY).Normalized;
            centre = phys.Position + side * (0.625 + radius * hull.RadiusAlong(side * -1.0) - 0.05);
            inward = side * -1.0;
        }
        // The rock moves toward the craft at the closing speed, so the craft closes on it at that speed.
        var state = new StateVector(centre, phys.Velocity + inward * closing);
        var elements = TwoBody.ElementsFromState(body.Mu, state, s.UniversalTime, body.Id);
        var rock = given is null ? AsteroidGenerator.GenerateAt(697, 1, s.UniversalTime, elements, size) : Rebase(given, elements);
        return s.AddSpaceObject(rock);
    }

    private static AsteroidState Rebase(AsteroidState rock, OrbitalElements orbit) =>
        HeldAsteroid.ToAsteroid(HeldAsteroid.Hold(rock, 0.0) with { DiscoveryState = rock.DiscoveryState, LastObservedTime = rock.LastObservedTime }, orbit);

    /// <summary>A loaded rock of a chosen mass: <paramref name="tonnes"/>, an ore share of 0.85, its threshold the share's complement.</summary>
    private static AsteroidState LoadedRock(double tonnes, int size = 0)
    {
        var held = new HeldRock("Ast. TST-001", "00112233445566778899aabbccddeeff", 4242, size, 12345, "Procedural/PA_A",
            tonnes, tonnes * 0.15, 1.0, 0.85, SpaceObjectRules.StateUntracked, 0.0, 1_000_000.0, SpaceObjectRules.RefTimeSeconds);
        var orbit = OrbitalElements.FromSaveDegrees(7_000_000.0, 0.01, 0.5, 10, 20, 1.0, 0.0, BodyId);
        return HeldAsteroid.ToAsteroid(held, orbit);
    }

    // ---- the pure parts ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_held_rocks_part_carries_the_three_modules_and_reads_back()
    {
        var rock = LoadedRock(10.451, 2); // the mass of GNR-022 (docs/41 3.3)
        var held = HeldAsteroid.Hold(rock, 500.0);
        var part = HeldAsteroid.PartFor(held);
        Assert.Equal(SpaceObjectRules.PartName, part.PartName);
        Assert.Equal(10451.0, part.MassKg!.Value, 6);
        Assert.Equal(new[] { "ModuleAsteroid", "ModuleAsteroidInfo", "ModuleAsteroidResource" }, part.KeptModules!.Select(m => m.GetValues("name")[0]).ToArray());
        Assert.True(HeldAsteroid.TryRead(part, out var back));
        Assert.Equal(held, back);
        Assert.Equal(rock.Name, back.Name);
        Assert.Equal(2, back.SizeClass);
        Assert.Equal(SpaceObjectRules.StateTracked, back.DiscoveryState); // grabbing it makes it known
        Assert.Equal(500.0, back.LastObservedTime, 9);
    }

    [Fact]
    public void A_rock_never_loaded_gets_its_module_state_from_the_rules_with_the_saved_threshold_relation()
    {
        var generated = AsteroidGenerator.GenerateAt(697, 5, 0.0, OrbitalElements.FromSaveDegrees(7_000_000.0, 0.01, 0.5, 10, 20, 1.0, 0.0, BodyId), 4);
        Assert.Null(generated.Module);
        var held = HeldAsteroid.Hold(generated, 0.0);
        Assert.Equal(generated.MassTonnes, held.CurrentMassTonnes, 9);
        Assert.Equal(generated.MassTonnes * (1.0 - generated.OreFraction), held.MassThresholdTonnes, 9); // docs/41 3.3: threshold = mass x (1 - displayAbundance), 3 of 4 saved
        Assert.InRange(held.DisplayAbundance, 0.80, 0.95);
    }

    [Fact]
    public void An_asteroid_drill_reads_the_modules_keys_of_the_part()
    {
        var def = PartCatalogue.FromText(PartsText).ByName["test_drill"];
        var drill = AsteroidDrillData.ReadPart(def)!;
        Assert.Equal(1.0, drill.Efficiency);
        Assert.Equal(0.3, drill.PowerConsumption);
        Assert.Equal(1.5, drill.ImpactRangeMetres);
        Assert.False(drill.DirectAttach);
        Assert.Null(AsteroidDrillData.ReadPart(PartCatalogue.FromText(PartsText).ByName["test_tank"]));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_asteroid_drills_read_the_install_values()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        var mini = AsteroidDrillData.ReadPart(catalogue.ByName["MiniDrill"])!;
        var radial = AsteroidDrillData.ReadPart(catalogue.ByName["RadialDrill"])!;
        Assert.Equal((1.0, 0.3, 1.5, false), (mini.Efficiency, mini.PowerConsumption, mini.ImpactRangeMetres, mini.DirectAttach)); // docs/41 6.2
        Assert.Equal((5.0, 1.5, 5.0, false), (radial.Efficiency, radial.PowerConsumption, radial.ImpactRangeMetres, radial.DirectAttach));
    }

    private static ResourceInventory InventoryWithOre(double dryKg, double oreAmount, double oreMax, double charge)
    {
        var ore = new ResourceDefinition("Ore", 10.0); // 10 kg a unit (0.01 t)
        return new ResourceInventory(dryKg, new[]
        {
            new ResourceTank(ore, oreAmount, oreMax, 0, ResourceFlowMode.AllVessel, OwnerPartInstanceId: "t"),
            new ResourceTank(ResourceDefinition.ElectricCharge, charge, 1000.0, 0, ResourceFlowMode.AllVessel, OwnerPartInstanceId: "t"),
        }, 0);
    }

    [Fact]
    public void A_drill_step_moves_ore_into_the_tanks_and_is_limited_by_charge_room_and_an_ore_tank()
    {
        var rock = HeldAsteroid.Hold(LoadedRock(2.0), 0.0); // 2 t, ore share 0.85, threshold 0.3 t
        var drill = new AsteroidDrillEntry(1.0, 0.3, 1.5, false);
        var inv = InventoryWithOre(2000.0, 0.0, 1000.0, 100.0);
        var step = AsteroidDrillSystem.Step(inv, rock, drill, 10.0);

        Assert.Equal(1.0, step.Fraction);
        Assert.Null(step.Stop);
        Assert.Equal(8.5, step.OreUnits, 9);          // Efficiency 1 x ore share 0.85 x 10 s
        Assert.Equal(3.0, step.ChargeUnits, 9);        // PowerConsumption 0.3 x 10 s
        Assert.Equal(2.0 - 8.5 * 0.01, step.RockMassTonnes, 9); // 8.5 units x 10 kg
        Assert.Equal(8.5, step.Inventory.Tanks[0].Amount, 9);
        Assert.Equal(inv.TotalMassKg, step.Inventory.TotalMassKg, 6); // nothing is made or lost: the rock's mass is the ore's

        var noCharge = AsteroidDrillSystem.Step(InventoryWithOre(2000, 0, 1000, 0.0), rock, drill, 10.0);
        Assert.Equal(0.0, noCharge.Fraction);
        Assert.Equal(AsteroidDrillSystem.NoCharge, noCharge.Stop);
        var halfCharge = AsteroidDrillSystem.Step(InventoryWithOre(2000, 0, 1000, 1.5), rock, drill, 10.0); // 1.5 of the 3 units a step needs
        Assert.Equal(0.5, halfCharge.Fraction, 9);
        Assert.Equal(4.25, halfCharge.OreUnits, 9);
        var full = AsteroidDrillSystem.Step(InventoryWithOre(2000, 99, 100, 100), rock, drill, 10.0); // room for one unit
        Assert.Equal(1.0, full.OreUnits, 9);
        Assert.Equal(AsteroidDrillSystem.TanksFull, full.Stop);
        var none = AsteroidDrillSystem.Step(new ResourceInventory(2000, Array.Empty<ResourceTank>(), 0), rock, drill, 10.0);
        Assert.Equal(AsteroidDrillSystem.NoOreTank, none.Stop);
    }

    [Fact]
    public void A_drill_stops_at_the_mass_threshold_and_says_why()
    {
        var held = HeldAsteroid.Hold(LoadedRock(2.0), 0.0); // ore above the threshold: 2.0 - 0.3 = 1.7 t = 170 units
        var drill = new AsteroidDrillEntry(1.0, 0.3, 1.5, false);
        var inv = InventoryWithOre(2000.0, 0.0, 1000.0, 1000.0);
        var rock = held;
        var total = 0.0;
        for (var i = 0; i < 400; i++)
        {
            var step = AsteroidDrillSystem.Step(inv, rock, drill, 1.0);
            inv = step.Inventory;
            rock = rock with { CurrentMassTonnes = step.RockMassTonnes };
            total += step.OreUnits;
        }
        Assert.Equal(170.0, total, 6);
        Assert.Equal(held.MassThresholdTonnes, rock.CurrentMassTonnes, 9);
        var last = AsteroidDrillSystem.Step(inv, rock, drill, 1.0);
        Assert.Equal(0.0, last.Fraction);
        Assert.Equal(AsteroidDrillSystem.RockExhausted, last.Stop);
    }

    // ---- touching and grabbing -------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_rock_is_a_body_the_craft_cannot_fly_into()
    {
        var s = CreateSession("0"); // shielded: touching, never latching
        var rock = AddRock(s, 0, closing: 2.0);
        var before = s.TryPrimaryPhys(out var p0, out _);
        Assert.True(before);

        Run(s, 60);

        Assert.True(s.RockContactCount > 0);
        Assert.Equal(2, s.World.Vessels.Count); // not grabbed
        Assert.True(s.TryPrimaryPhys(out var p1, out var body));
        var state = TwoBody.StateFromElements(body.Mu, s.World.Vessels[rock].Vessel.Elements, p1.UniversalTime);
        // The craft's deepest part box is outside the rock sphere (within the contact's few centimetres), and it was pushed away: it is not moving into the rock any more.
        var clawId = ClawId(s);
        var clawBox = s.PartBoxesOfControlled().First(b => b.PartInstanceId == clawId).Box;
        var gap = (p1.Position + clawBox.Centre - state.Position).Magnitude;
        Assert.True(gap > SpaceObjectRules.Radius(0) - 0.3, "the claw is inside the rock: gap " + gap);
        Assert.True(Vec3.Dot(p1.Velocity - state.Velocity, (p1.Position - state.Position).Normalized) >= -0.05, "still closing on the rock");
    }

    [Fact]
    public void An_armed_claw_that_meets_a_rock_squarely_and_slowly_grabs_it_and_the_craft_takes_its_mass()
    {
        var s = CreateSession("1");
        var claw = ClawId(s);
        Assert.True(AnimateGenericDeploy.IsArmed(s.DeployStateOf(s.World.Vessels[P], claw)));
        var craftKg = s.PrimaryInventory!.TotalMassKg;
        var rock = AsteroidGenerator.GenerateAt(697, 1, s.UniversalTime, OrbitalElements.FromSaveDegrees(7_000_000, 0.01, 0, 0, 0, 0, 0, BodyId), 0);
        var rockKg = rock.MassTonnes * 1000.0;
        AddRock(s, 0, closing: 0.3);

        Run(s, 60);

        var v = Assert.Single(s.World.Vessels); // the rock is part of the vessel now
        Assert.Equal(1, s.GrappleLatchCount);
        Assert.Equal("grabbed an asteroid", s.LastGrappleEvent);
        Assert.True(s.IsGrappleLatched(P, claw));
        var heldPart = Assert.Single(HeldAsteroid.Rocks(v.AssemblyParts));
        Assert.Equal(claw, heldPart.ParentInstanceId);
        Assert.True(HeldAsteroid.TryRead(heldPart, out var held));
        Assert.Equal(rockKg, heldPart.MassKg!.Value, 6);
        Assert.Equal(held.CurrentMassTonnes * 1000.0, heldPart.MassKg!.Value, 6);
        Assert.Equal(craftKg + rockKg, v.Inventory!.TotalMassKg, 3);   // the pair weighs what the two weighed
        Assert.True(s.TryPrimaryPhys(out var phys, out _));
        Assert.Equal(craftKg + rockKg, phys.Mass, 3);
        Assert.InRange(s.LastGrappleClosingSpeed, 0.0, 1.0);
        Assert.True(s.LastGrappleFacingDot >= 0.733);
        // Joined where they touched: the rock's centre is a radius (plus the claw's half thickness, less the 5 cm overlap) from the claw's, not a time step's orbital travel away.
        var clawPose = v.AssemblyParts!.First(p => p.PartInstanceId == claw).LocalPose.Position;
        Assert.InRange((heldPart.LocalPose.Position - clawPose).Magnitude, SpaceObjectRules.Radius(0) - 0.3, SpaceObjectRules.Radius(0) + 0.8);
        var info = Assert.Single(s.HeldAsteroidsOf(P));
        Assert.Equal(heldPart.PartInstanceId, info.PartId);
        Assert.Equal(held.Name, info.Rock.Name);
    }

    [Fact]
    public void An_armed_claw_grabs_a_comet_and_a_release_gives_the_comet_back_with_its_type_and_radius()
    {
        var s = CreateSession("1");
        var claw = ClawId(s);
        var craftKg = s.PrimaryInventory!.TotalMassKg;
        var comet = CometGenerator.GenerateAt(1090, 1, s.UniversalTime, OrbitalElements.FromSaveDegrees(7_000_000, 0.01, 0, 0, 0, 0, 0, BodyId), "short", 4);
        Assert.True(comet.IsComet);
        AddRock(s, 4, closing: 0.3, given: comet);

        Run(s, 60);

        Assert.Equal(1, s.GrappleLatchCount);
        Assert.Equal("grabbed a comet", s.LastGrappleEvent);
        var v = Assert.Single(s.World.Vessels);
        var heldPart = Assert.Single(HeldAsteroid.Rocks(v.AssemblyParts));
        Assert.True(HeldAsteroid.TryRead(heldPart, out var held));
        Assert.True(held.IsComet);
        Assert.Equal("short", held.Comet!.Value.Type);
        Assert.Equal(CometRules.Radius(4), held.RadiusMetres, 9);
        Assert.Equal(craftKg + comet.MassTonnes * 1000.0, v.Inventory!.TotalMassKg, 3);

        Assert.Null(s.ExecuteAction(P, claw, DemoFreePlaySession.ActionGrappleRelease));

        var back = Assert.IsType<AsteroidState>(s.World.Vessels[1].SpaceObject);
        Assert.True(back.IsComet);
        Assert.Equal("short", back.Comet!.Value.Type);
        Assert.Equal(comet.Comet!.Value.Seed, back.Comet.Value.Seed);
        Assert.Equal(CometRules.Radius(4), back.RadiusMetres, 9);
        Assert.Equal(craftKg, s.PrimaryInventory!.TotalMassKg, 3);
    }

    [Fact]
    public void A_held_comet_that_breaks_up_leaves_the_craft_as_smaller_pieces_on_their_own_orbits()
    {
        var s = CreateSession("1");
        var craftKg = s.PrimaryInventory!.TotalMassKg;
        var comet = CometGenerator.GenerateAt(1091, 1, s.UniversalTime, OrbitalElements.FromSaveDegrees(7_000_000, 0.01, 0, 0, 0, 0, 0, BodyId), "long", 7);
        AddRock(s, 7, closing: 0.3, given: comet);
        Run(s, 60);
        var partId = Assert.Single(HeldAsteroid.Rocks(s.World.Vessels[P].AssemblyParts)).PartInstanceId;

        Assert.Null(s.BreakUpHeldComet(partId));

        Assert.Equal(1, s.CometBreakupCount);
        Assert.Empty(HeldAsteroid.Rocks(s.World.Vessels[P].AssemblyParts));
        Assert.Equal(craftKg, s.PrimaryInventory!.TotalMassKg, 3);
        var pieces = s.World.Vessels.Skip(1).Select(v => v.SpaceObject!).ToList();
        Assert.InRange(pieces.Count, CometBreakup.MinFragments, CometBreakup.MaxFragments);
        foreach (var piece in pieces)
        {
            Assert.InRange(piece.SizeClass, 7 - CometBreakup.StepMax, 7 - CometBreakup.StepMin);
            Assert.Equal(piece.SizeClass >= 4, piece.IsComet);
            Assert.True(piece.Orbit.SemiMajorAxis > 0.0);
        }
    }

    [Fact]
    public void Break_up_numbers_are_the_installs_and_the_safe_time_is_inside_its_range()
    {
        for (var seed = 0; seed < 50; seed++)
            Assert.InRange(CometBreakup.SafeTimeSeconds(seed * 7919), CometBreakup.SafeTimeMin, CometBreakup.SafeTimeMax);
        Assert.Equal(10.0, CometBreakup.PressureKPa, 9);
    }

    [Fact]
    public void A_rock_met_faster_than_the_capture_speed_bounces_the_craft_off()
    {
        var s = CreateSession("1");
        AddRock(s, 0, closing: 3.0); // the stock limit is 1 m/s

        Run(s, 40);

        Assert.Equal(2, s.World.Vessels.Count);
        Assert.Equal(0, s.GrappleLatchCount);
        Assert.True(s.RockContactCount > 0);
    }

    [Fact]
    public void A_shielded_claw_does_not_grab_a_rock()
    {
        var s = CreateSession("0");
        AddRock(s, 0, closing: 0.3);

        Run(s, 40);

        Assert.Equal(2, s.World.Vessels.Count);
        Assert.Equal(0, s.GrappleLatchCount);
        Assert.Empty(HeldAsteroid.Rocks(s.World.Vessels[P].AssemblyParts));
    }

    [Fact]
    public void A_rock_that_touches_the_tank_and_not_the_claw_is_not_grabbed()
    {
        var s = CreateSession("1");
        AddRock(s, 0, closing: 0.3, sideways: true);

        Run(s, 40);

        Assert.True(s.RockContactCount > 0);
        Assert.Equal(2, s.World.Vessels.Count);
        Assert.Equal(0, s.GrappleLatchCount);
    }

    [Fact]
    public void Release_gives_the_asteroid_back_as_its_own_vessel_with_what_the_drill_left_of_it()
    {
        var s = CreateSession("1");
        var claw = ClawId(s);
        var craftKg = s.PrimaryInventory!.TotalMassKg;
        var source = LoadedRock(5.0, 1);
        AddRock(s, 1, closing: 0.3, given: source);
        Run(s, 60);
        Assert.Equal(1, s.GrappleLatchCount);
        Assert.Equal(craftKg + 5000.0, s.PrimaryInventory!.TotalMassKg, 3);

        Assert.Null(s.ExecuteAction(P, claw, DemoFreePlaySession.ActionGrappleRelease));

        Assert.Equal(2, s.World.Vessels.Count);
        var back = Assert.IsType<AsteroidState>(s.World.Vessels[1].SpaceObject);
        Assert.Equal(VesselKind.SpaceObject, s.World.Vessels[1].Kind);
        Assert.Equal(source.Name, back.Name);
        Assert.Equal(source.Pid, back.Pid);
        Assert.Equal(1, back.SizeClass);
        Assert.Equal(5.0, back.MassTonnes, 9);
        Assert.NotNull(back.Module);
        Assert.Equal(source.Module!.Value.Seed, back.Module!.Value.Seed);
        Assert.True(back.IsTracked);
        Assert.Equal(BodyId, back.Orbit.BodyRefId);
        Assert.Equal(craftKg, s.PrimaryInventory!.TotalMassKg, 3); // the craft is itself again
        Assert.Empty(HeldAsteroid.Rocks(s.World.Vessels[P].AssemblyParts));
        Assert.False(s.IsGrappleLatched(P, claw));

        // The touch a release leaves behind does not grab it again at once.
        Run(s, 20);
        Assert.Equal(1, s.GrappleLatchCount);
    }

    // ---- drilling a held rock ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_drill_on_a_held_rock_fills_the_ore_tank_and_lowers_the_rocks_mass()
    {
        var s = CreateSession("1");
        var drillPart = DrillId(s);
        AddRock(s, 0, closing: 0.3, given: LoadedRock(2.0));
        Run(s, 60);
        Assert.Equal(1, s.GrappleLatchCount);
        var before = s.PrimaryInventory!.TotalMassKg;
        Assert.False(s.IsAsteroidDrillOn(P, drillPart));
        Assert.Null(s.SetAsteroidDrill(P, drillPart, true));
        Assert.True(s.IsAsteroidDrillOn(P, drillPart));

        Run(s, 250); // 5 s

        Assert.InRange(Ore(s), 0.208, 0.217);  // Efficiency 1 x ore share 0.85 x m 0.05 (no engineer aboard, plan 1385) x 5 s = 0.2125 units (a step is 0.02 s)
        var mass = Assert.Single(s.HeldAsteroidsOf(P)).Rock.MassTonnes;
        Assert.Equal(2.0 - Ore(s) * 0.01, mass, 4); // 10 kg a unit out of the rock
        Assert.Equal(before, s.PrimaryInventory!.TotalMassKg, 3);
        s.RefreshLiveMass(force: true);
        var heldPart = Assert.Single(HeldAsteroid.Rocks(s.World.Vessels[P].AssemblyParts));
        HeldAsteroid.TryRead(heldPart, out var read);
        Assert.Equal(mass, read.CurrentMassTonnes, 4);                 // the part's saved module follows
        Assert.Equal(mass * 1000.0, heldPart.MassKg!.Value, 1);
        var status = s.GetAsteroidDrillStatus(P, drillPart)!.Value;
        Assert.True(status.On && status.HoldsRock);
        Assert.InRange(status.OrePerSecond, 0.0420, 0.0430);
        Assert.Contains("running", PartWindowModel.AsteroidDrillText(status));
    }

    [Fact]
    public void A_drill_runs_a_held_rock_down_to_its_threshold_and_stops()
    {
        var s = CreateSession("1");
        var drillPart = DrillId(s);
        // 0.02 t with an ore share of 0.85: 0.017 t of ore above the 0.003 t threshold = 1.7 units, 40 s of digging at m 0.05 (no engineer aboard, plan 1385).
        AddRock(s, 0, closing: 0.3, given: LoadedRock(0.02));
        Run(s, 60);
        Assert.Equal(1, s.GrappleLatchCount);
        Assert.Null(s.SetAsteroidDrill(P, drillPart, true));

        Run(s, 3000); // 60 s

        Assert.Equal(1.7, Ore(s), 3);
        var info = Assert.Single(s.HeldAsteroidsOf(P)).Rock;
        Assert.Equal(0.003, info.MassTonnes, 6);
        Assert.Equal(0.003, info.ThresholdTonnes, 9);
        Assert.Equal(0.0, info.OreTonnes, 6);
        var status = s.GetAsteroidDrillStatus(P, drillPart)!.Value;
        Assert.Equal(0.0, status.OrePerSecond);
        Assert.Equal(AsteroidDrillSystem.RockExhausted, status.Stop);
    }

    [Fact]
    public void A_drill_with_no_rock_aboard_detects_none()
    {
        var s = CreateSession("1");
        var drillPart = DrillId(s);
        Assert.Null(s.SetAsteroidDrill(P, drillPart, true));
        Run(s, 50);
        Assert.Equal(0.0, Ore(s));
        var status = s.GetAsteroidDrillStatus(P, drillPart)!.Value;
        Assert.False(status.HoldsRock);
        Assert.Contains("no asteroid detected", PartWindowModel.AsteroidDrillText(status));
        Assert.Contains(s.GetAvailableActions(P, drillPart), a => a.ActionId == DemoFreePlaySession.ActionToggleAsteroidDrill);
        Assert.Equal("Stop asteroid harvester", s.GetAvailableActions(P, drillPart).Single(a => a.ActionId == DemoFreePlaySession.ActionToggleAsteroidDrill).Label);
    }

    // ---- saved and loaded -----------------------------------------------------------------------------------------------------------------

    private static readonly BodyRecord[] Bodies = { new(BodyId, 3.5316e12, 84_159_286.0, null, 600_000.0) };

    [Fact]
    public void A_held_rock_and_its_state_survive_a_save_and_a_load_and_a_release_after_it()
    {
        var s = CreateSession("1");
        var claw = ClawId(s);
        var drillPart = DrillId(s);
        var source = LoadedRock(3.0, 0);
        AddRock(s, 0, closing: 0.3, given: source);
        Run(s, 60);
        Assert.Equal(1, s.GrappleLatchCount);
        Assert.Null(s.SetAsteroidDrill(P, drillPart, true));
        Run(s, 100); // 2 s of digging
        s.RefreshLiveMass(force: true);
        var minedMass = Assert.Single(s.HeldAsteroidsOf(P)).Rock.MassTonnes;
        Assert.True(minedMass < 3.0);

        var text = s.World.ToFlightSaveText();
        var loaded = SimWorld.FromFlightSave(text, Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });

        var v = Assert.Single(loaded.Vessels);
        var part = Assert.Single(HeldAsteroid.Rocks(v.AssemblyParts));
        Assert.True(HeldAsteroid.TryRead(part, out var held));
        Assert.Equal(source.Name, held.Name);
        Assert.Equal(source.Pid, held.Pid);
        Assert.Equal(minedMass, held.CurrentMassTonnes, 6);                 // what the drill left, not what it was grabbed with
        Assert.Equal(source.Module!.Value.MassThresholdTonnes, held.MassThresholdTonnes, 9);
        Assert.Equal(minedMass * 1000.0, part.MassKg!.Value, 3);
        Assert.Equal(claw, part.ParentInstanceId);
        Assert.Equal(source.Name, v.DockedNames![part.PartInstanceId]);       // the joint a release cuts, and the name the piece gets back
        Assert.True(v.ConverterStates![ConverterKey.AsteroidDrill(drillPart)]); // the drill is still on

        // A release after the load: the piece is the rock alone, and it reads back as the asteroid it was.
        var names = new Dictionary<string, string> { [part.PartInstanceId] = v.DockedNames[part.PartInstanceId] };
        Assert.Equal(1, loaded.DecouplerSplit(0, new[] { part.PartInstanceId }, pieceNameByCutPartId: names));
        var piece = loaded.Vessels[1];
        Assert.Equal(source.Name, piece.Vessel.Name);
        var single = Assert.Single(piece.AssemblyParts!);
        Assert.True(HeldAsteroid.TryRead(single, out var heldAgain));
        var asteroid = HeldAsteroid.ToAsteroid(heldAgain, piece.Vessel.Elements);
        Assert.Equal(minedMass, asteroid.MassTonnes, 6);
        Assert.Equal(source.Name, asteroid.Name);
        Assert.Equal(source.SizeClass, asteroid.SizeClass);
    }

    [Fact]
    public void A_released_asteroid_is_written_and_read_back_as_the_same_vessel()
    {
        var s = CreateSession("1");
        AddRock(s, 0, closing: 0.3, given: LoadedRock(1.5));
        Run(s, 60);
        Assert.Null(s.ExecuteAction(P, ClawId(s), DemoFreePlaySession.ActionGrappleRelease));
        var rock = s.World.Vessels[1].SpaceObject!;

        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });

        var back = loaded.Vessels.Single(v => v.Kind == VesselKind.SpaceObject).SpaceObject!;
        Assert.True(ConfigTreeEquality.Equals(rock.Node, back.Node));
        Assert.Equal(rock.MassTonnes, back.MassTonnes, 9);
        Assert.Equal(rock.Name, back.Name);
    }

    [Fact]
    public void A_dock_between_two_craft_keeps_a_parts_unread_modules()
    {
        // The merge that makes a grab used to drop a part's kept module nodes (B9 subtypes, anything this build does not implement).
        var kept = new List<ConfigNode> { new("MODULE", new ConfigElement[] { new ConfigPair("name", "ModuleSomethingElse"), new ConfigPair("x", "1") }) };
        var w = new SimWorld(Bodies, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        RailsVessel Rails(string name, Vec3 pos) => new(BodyId,
            TwoBody.ElementsFromState(3.5316e12, new StateVector(pos, new Vec3(0, System.Math.Sqrt(3.5316e12 / 700_000.0), 0)), 0, BodyId), 0, name);
        var a = new[] { new CraftAssemblyPart("a.root", "x", new Pose(Vec3.Zero, Quat.Identity), 1.0) };
        var b = new[] { new CraftAssemblyPart("b.root", "y", new Pose(Vec3.Zero, Quat.Identity), 1.0, KeptModules: kept) };
        w.AddVessel(Rails("A", new Vec3(700_000, 0, 0)), partNames: new[] { "x" }, assemblyParts: a, attitude: Quat.Identity);
        w.AddVessel(Rails("B", new Vec3(700_000, 0, 2.0)), partNames: new[] { "y" }, assemblyParts: b, attitude: Quat.Identity);
        Assert.True(w.TryDock(0, 1, 20, 1e9, "a.root", "b.root").Success);
        var merged = Assert.Single(w.Vessels).AssemblyParts!.Single(p => p.PartInstanceId == "b.root");
        Assert.Same(kept, merged.KeptModules);
    }
}
