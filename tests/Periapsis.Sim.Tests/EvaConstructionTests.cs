// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1460, EVA construction: the part graph (attach and detach as pure rules and on a vessel in a session), the person's gates, placement from inventory and moving a part. Fixture parts are
/// invented (their numbers exercise the rules, not the install).
/// </summary>
public class EvaConstructionTests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    // A pod (root, one free node below), a tank with a node at each end, a small cell (the carried part: one stack node, storable) and a plain part with no nodes.
    private const string Parts = """
        PART { name = test.pod
            title = Test Pod
            mass = 0.8
            rescaleFactor = 1
            CrewCapacity = 1
            node_stack_top = 0,0.5,0,0,1,0,1
            node_stack_bottom = 0,-0.5,0,0,-1,0,1
            attachRules = 1,0,1,1,0
            DRAG_CUBE { cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,1,1 } }
        PART { name = test.tank
            title = Test Tank
            mass = 0.5
            rescaleFactor = 1
            node_stack_top = 0,1,0,0,1,0,1
            node_stack_bottom = 0,-1,0,0,-1,0,1
            attachRules = 1,0,1,1,0
            DRAG_CUBE { cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,2,1 }
            RESOURCE { name = LiquidFuel
                amount = 40
                maxAmount = 40 } }
        PART { name = test.cell
            title = Test Cell
            mass = 0.03
            rescaleFactor = 1
            node_stack_bottom = 0,-0.1,0,0,-1,0,0
            node_stack_top = 0,0.1,0,0,1,0,0
            attachRules = 1,0,1,1,0
            MODULE { name = ModuleCargoPart
                packedVolume = 10 } }
        PART { name = test.heavy
            title = Test Heavy
            mass = 0.4
            rescaleFactor = 1
            node_stack_bottom = 0,-0.1,0,0,-1,0,0
            attachRules = 1,0,1,1,0
            MODULE { name = ModuleCargoPart
                packedVolume = 10 } }
        PART { name = test.plain
            title = Test Plain
            mass = 0.01
            rescaleFactor = 1
            node_stack_bottom = 0,-0.1,0,0,-1,0,0
            attachRules = 1,0,1,1,0 }
        PART { name = test.patch
            title = Test Patch
            mass = 0.02
            rescaleFactor = 1
            node_attach = 0,0,0,0,-1,0,0
            attachRules = 0,1,0,0,0
            MODULE { name = ModuleCargoPart
                packedVolume = 10 } }
        PART { name = kerbalEVA
            mass = 0.094
            MODULE { name = ModuleInventoryPart
                InventorySlots = 4
                packedVolumeLimit = 100 } }
        """;

    // The pod holds the tank under it; the pod's top node is free.
    private const string Craft = """
        ship = Builder
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.tank_2
            attN = bottom,test.tank_2
        }
        PART
        {
            part = test.tank_2
            pos = 0,-1,0
            rot = 0,0,0,1
            attN = top,test.pod_1
        }
        """;

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(Parts);

    private static IReadOnlyList<CraftAssemblyPart> Built()
    {
        var pod = new CraftAssemblyPart("test.pod_1", "test.pod", Pose.Identity, 800, AttachLinks: new[] { new CraftAttachLink("node_stack_bottom", "test.tank_2", false) });
        var tank = new CraftAssemblyPart("test.tank_2", "test.tank", new Pose(new Vec3(0, -1.5, 0), Quat.Identity), 500, ParentInstanceId: "test.pod_1",
            AttachLinks: new[] { new CraftAttachLink("node_stack_top", "test.pod_1", false) });
        return new[] { pod, tank };
    }

    // ---- the pure rules ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_root_cannot_be_taken_off_and_neither_can_a_part_that_holds_another()
    {
        var parts = Built();
        Assert.Equal("the root part cannot be moved", PartAttach.DetachRefusal(parts, "test.pod_1"));
        // The tank is a leaf here; give it a child and it is refused.
        var withChild = PartAttach.Attach(parts, new CraftAssemblyPart("c", "test.cell", Pose.Identity, 30), "test.tank_2", "node_stack_bottom", "node_stack_top", false)!;
        Assert.Equal("it holds other parts", PartAttach.DetachRefusal(withChild, "test.tank_2"));
        Assert.Null(PartAttach.DetachRefusal(withChild, "c"));
        Assert.Equal("no such part", PartAttach.DetachRefusal(parts, "nothing"));
    }

    [Fact]
    public void Detach_returns_a_new_list_without_the_part_and_without_its_parents_link_and_leaves_the_input_alone()
    {
        var parts = Built();
        var fresh = PartAttach.Detach(parts, "test.tank_2", out var removed)!;
        Assert.NotSame(parts, fresh);
        Assert.Equal(2, parts.Count);
        Assert.Single(fresh);
        Assert.Equal("test.tank_2", removed.PartInstanceId);
        Assert.Null(fresh[0].AttachLinks);
        Assert.Single(parts[0].AttachLinks!);
    }

    [Fact]
    public void Attach_by_a_stack_node_puts_the_nodes_together_and_links_both_parts()
    {
        var parts = Built();
        var cat = Catalogue();
        Assert.True(cat.TryGet("test.pod", out var pod));
        Assert.True(cat.TryGet("test.cell", out var cell));
        Assert.Null(PartAttach.PlanStack(parts, "test.pod_1", pod!, "node_stack_top", cell!, Quat.Identity, out var pose, out var childNode));
        Assert.Equal("node_stack_bottom", childNode);
        // The pod's top node is at y = 0.5; the cell's bottom node is 0.1 below its origin.
        Assert.Equal(0.6, pose.Position.Y, 1e-9);
        var fresh = PartAttach.Attach(parts, new CraftAssemblyPart("cell_1", "test.cell", pose, 30), "test.pod_1", "node_stack_top", childNode, false)!;
        Assert.Equal(3, fresh.Count);
        Assert.Equal("test.pod_1", fresh[2].ParentInstanceId);
        Assert.Contains(fresh[0].AttachLinks!, l => l.NodeKey == "node_stack_top" && l.OtherInstanceId == "cell_1");
        Assert.Contains(fresh[2].AttachLinks!, l => l.OtherInstanceId == "test.pod_1");
        // The node is used now: a second part is refused there.
        Assert.Contains("occupied", PartAttach.PlanStack(fresh, "test.pod_1", pod!, "node_stack_top", cell!, Quat.Identity, out _, out _));
        // Both lists keep working: the old one is what it was.
        Assert.Equal(2, parts.Count);
    }

    [Fact]
    public void A_part_with_no_node_that_mates_is_refused()
    {
        var cat = Catalogue();
        Assert.True(cat.TryGet("test.pod", out var pod));
        Assert.True(cat.TryGet("kerbalEVA", out var eva));
        Assert.NotNull(PartAttach.PlanStack(Built(), "test.pod_1", pod!, "node_stack_top", eva!, Quat.Identity, out _, out _));
        Assert.Equal("no such node", PartAttach.PlanStack(Built(), "test.pod_1", pod!, "node_stack_nowhere", eva!, Quat.Identity, out _, out _));
    }

    [Fact]
    public void An_attached_part_added_to_a_list_in_blocks_keeps_the_order_and_the_ids_unique()
    {
        var parts = Built();
        var one = PartAttach.Attach(parts, new CraftAssemblyPart("x", "test.cell", Pose.Identity, 30), "test.pod_1", "node_stack_top", "node_stack_bottom", false)!;
        Assert.Null(PartAttach.Attach(one, new CraftAssemblyPart("x", "test.cell", Pose.Identity, 30), "test.pod_1", "node_stack_top", "node_stack_bottom", false));
        Assert.Null(PartAttach.Attach(one, new CraftAssemblyPart("y", "test.cell", Pose.Identity, 30), "missing", "node_stack_top", "node_stack_bottom", false));
        Assert.Equal(new[] { "test.pod_1", "test.tank_2", "x" }, one.Select(p => p.PartInstanceId));
    }

    // ---- on a vessel in a session -----------------------------------------------------------------------------------------------

    /// <summary>A career engineer outside beside the built craft (index returned), standing on a plane.</summary>
    internal static (DemoFreePlaySession S, int Craft) Outside(CrewRole role = CrewRole.Engineer, Action<DemoFreePlaySession>? beforeEva = null)
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var densities = Periapsis.Sim.Craft.CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-eva-construction-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "builder.craft");
        File.WriteAllText(craftPath, Craft);
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: PartBreakage430Tests.BodyText, spawnOnPad: false, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        s.TechParts = catalogue;
        var position = new Vec3(600_000.0 + 1.5, 0, 0);
        s.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600), s.UniversalTime, s.PrimaryInventory?.TotalMassKg ?? 800));
        s.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        s.GameMode = "Career";
        var name = s.PrimaryCrew.Values.Single().Single();
        s.World.Roster.Update(name, m => m with { Role = role });
        Run(s, 3.0);
        beforeEva?.Invoke(s);
        Assert.Null(s.GoEva(name));
        Run(s, 1.0);
        var craft = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);
        s.TryPrimaryPhys(out var standing, out var body);
        var bodyFixed = BodyFixedFrame.FromInertial(standing.Position, body.RotationAngleAt(standing.UniversalTime));
        var up = bodyFixed.Normalized;
        s.SetEvaGroundProbeOverride(new PlaneGroundProbe(bodyFixed - up * EvaMotion.RadiusMetres, up));
        Run(s, 1.0);
        return (s, craft);
    }

    internal static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static Vec3 Com(IReadOnlyList<CraftAssemblyPart> parts)
    {
        var sum = Vec3.Zero;
        var mass = 0.0;
        foreach (var p in parts)
        {
            sum += p.MassPoint * (p.MassKg ?? 0.0);
            mass += p.MassKg ?? 0.0;
        }
        return sum * (1.0 / mass);
    }

    private static double MassOf(DemoFreePlaySession s, int vessel) => s.World.Vessels[vessel].Inventory!.TotalMassKg;

    [Fact]
    public void A_part_attached_to_a_craft_adds_its_mass_and_tanks_and_taking_it_off_gives_them_back()
    {
        var (s, craft) = Outside();
        var before = MassOf(s, craft);
        var partsBefore = s.World.Vessels[craft].AssemblyParts!;
        Assert.Equal(2, partsBefore.Count);

        Assert.Null(s.AttachPart(craft, "test.tank", "test.pod_1", "node_stack_top", null, out var id));
        var after = s.World.Vessels[craft];
        Assert.Equal(3, after.AssemblyParts!.Count);
        Assert.NotSame(partsBefore, after.AssemblyParts);
        var fuel = after.Inventory!.Tanks.Where(t => t.OwnerPartInstanceId == id).Sum(t => t.ContentsMassKg);
        Assert.True(fuel > 0);
        Assert.Equal(before + 500 + fuel, after.Inventory.TotalMassKg, 1e-6);
        Assert.Contains(after.Inventory!.Tanks, t => t.OwnerPartInstanceId == id);
        Assert.Equal(3, after.PartNames!.Count);

        Assert.Null(s.DetachPart(craft, id, out var removed, out var tanks));
        Assert.Equal("test.tank", removed.PartName);
        Assert.Single(tanks);
        var back = s.World.Vessels[craft];
        Assert.Equal(2, back.AssemblyParts!.Count);
        Assert.Equal(before, back.Inventory!.TotalMassKg, 1e-6);
        Assert.DoesNotContain(back.Inventory.Tanks, t => t.OwnerPartInstanceId == id);
        Assert.Equal(1, s.ConstructionAttachCount);
        Assert.Equal(1, s.ConstructionDetachCount);
    }

    [Fact]
    public void The_root_and_a_part_that_holds_another_stay_when_asked_to_leave_and_nothing_changes()
    {
        var (s, craft) = Outside();
        var parts = s.World.Vessels[craft].AssemblyParts!;
        var mass = MassOf(s, craft);
        Assert.Equal("the root part cannot be moved", s.DetachPart(craft, "test.pod_1", out _, out _));
        // The tank is a leaf in this craft: put a part on it, then the tank holds something.
        Assert.Null(s.AttachPart(craft, "test.cell", "test.tank_2", "node_stack_bottom", null, out var cellId));
        var withCell = s.World.Vessels[craft].AssemblyParts!;
        Assert.Equal("it holds other parts", s.DetachPart(craft, "test.tank_2", out _, out _));
        Assert.Same(withCell, s.World.Vessels[craft].AssemblyParts);
        Assert.NotEqual(mass, MassOf(s, craft));
        Assert.Null(s.DetachPart(craft, cellId, out _, out _));
        Assert.Equal(mass, MassOf(s, craft), 1e-9);
        Assert.Equal(parts.Count, s.World.Vessels[craft].AssemblyParts!.Count);

        // Take-off refusals through the construction path: the root; a part too heavy on the surface (that gate comes first); a light part that is not storable.
        Assert.Equal("the root part cannot be moved", s.ConstructionTakeOff(craft, "test.pod_1"));
        Assert.StartsWith("too heavy to handle here", s.ConstructionTakeOff(craft, "test.tank_2"));
        Assert.Null(s.AttachPart(craft, "test.plain", "test.pod_1", "node_stack_top", null, out var plain));
        Assert.Equal("it cannot be carried, only moved", s.ConstructionTakeOff(craft, plain));
        Assert.Equal(3, s.World.Vessels[craft].AssemblyParts!.Count);
    }

    [Fact]
    public void A_craft_resting_on_the_ground_does_not_slide_when_a_part_changes_its_centre_of_mass()
    {
        var (s, craft) = Outside();
        // Where the pod is in the world: the craft's reference point (its centre of mass; the held ground point when it is held, else its rails record) plus the pod's offset from that centre, turned by the attitude.
        Vec3 PodInWorld()
        {
            s.TryPrimaryPhys(out _, out var body);
            var entry = s.World.Vessels[craft];
            var com = Com(entry.AssemblyParts!);
            var pod = entry.AssemblyParts![0].LocalPose.Position;
            var origin = entry.LandedBodyFixed is { } held
                ? BodyFixedFrame.ToInertial(held, body.RotationAngleAt(s.UniversalTime))
                : entry.Vessel.RelativeState(body.Mu).Position;
            return origin + (entry.Attitude ?? Quat.Identity).Rotate(Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(pod - com));
        }
        var before = PodInWorld();
        var comBefore = Com(s.World.Vessels[craft].AssemblyParts!);
        Assert.Null(s.AttachPart(craft, "test.tank", "test.pod_1", "node_stack_top", null, out _));
        var comAfter = Com(s.World.Vessels[craft].AssemblyParts!);
        Assert.True((comAfter - comBefore).Magnitude > 0.1);
        // Millimetres of slack: the rails record is re-elemented (the round trip through orbital elements at a 600 km radius is good to a fraction of a millimetre).
        Assert.True((PodInWorld() - before).Magnitude < 2e-3, $"the pod moved {(PodInWorld() - before).Magnitude} m");
    }

    // ---- the person's gates and placing from an inventory ------------------------------------------------------------------------

    private static string PersonPart(DemoFreePlaySession s) => s.World.Vessels[P].AssemblyParts![0].PartInstanceId;

    /// <summary>Puts one of an item in the person's slots.</summary>
    private static void Give(DemoFreePlaySession s, string item, int count = 1)
    {
        var person = PersonPart(s);
        var items = s.ItemCatalogue!;
        var def = s.PartDefinitionByName(DemoFreePlaySession.EvaPartName)!;
        string? text = null;
        s.World.Vessels[P].InventoryStates?.TryGetValue(person, out text);
        var holder = Periapsis.Sim.Inventory.EditorInventory.Open(def, text, items)!;
        Assert.True(holder.Items.TryAdd(items.Get(item)!.Value, count).Ok);
        var next = new Dictionary<string, string>(s.World.Vessels[P].InventoryStates ?? new Dictionary<string, string>()) { [person] = holder.ToText() };
        s.World.SetInventoryStates(P, next);
    }

    private static int Carried(DemoFreePlaySession s, string item) => s.CarriedCount(item) ?? 0;

    [Fact]
    public void An_engineer_places_a_carried_part_on_a_craft_and_the_slot_empties()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        var mass = MassOf(s, craft);
        Assert.Equal(1, Carried(s, "test.cell"));
        Assert.Null(s.ConstructionPlaceRefusal(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top"));
        Assert.Null(s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top", null, out var id));
        Assert.Equal(0, Carried(s, "test.cell"));
        Assert.Equal(3, s.World.Vessels[craft].AssemblyParts!.Count);
        Assert.Equal(mass + 30, MassOf(s, craft), 1e-6);
        Assert.Equal("test.pod_1", s.World.Vessels[craft].AssemblyParts![2].ParentInstanceId);
        Assert.Equal(id, s.World.Vessels[craft].AssemblyParts![2].PartInstanceId);
    }

    [Fact]
    public void Only_an_engineer_builds_and_nothing_changes_for_anyone_else()
    {
        var (s, craft) = Outside(CrewRole.Pilot);
        Give(s, "test.cell");
        var parts = s.World.Vessels[craft].AssemblyParts!;
        Assert.Equal("only an engineer can build", s.ConstructionRefusal());
        Assert.Equal("only an engineer can build", s.SetConstructionMode(true));
        Assert.False(s.ConstructionMode);
        Assert.Equal("only an engineer can build", s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top", null, out _));
        Assert.Same(parts, s.World.Vessels[craft].AssemblyParts);
        Assert.Equal(1, Carried(s, "test.cell"));
        // And the part menu offers no construction action to a pilot, even with the mode asked for.
        Assert.DoesNotContain(s.GetAvailableActions(craft, "test.pod_1"), a => a.ActionId.StartsWith(DemoFreePlaySession.ActionConstructPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void An_engineer_can_turn_the_mode_on_and_off()
    {
        var (s, _) = Outside();
        Assert.Null(s.SetConstructionMode(true));
        Assert.True(s.ConstructionMode);
        Assert.Null(s.SetConstructionMode(false));
        Assert.False(s.ConstructionMode);
    }

    [Fact]
    public void A_part_beyond_reach_is_refused_with_the_reach_text()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        s.TryPrimaryPhys(out var phys, out _);
        var far = phys.Position + new Vec3(0, 40, 0);
        s.SetPrimaryPhysics(phys with { Position = far });
        Assert.Equal("too far away", s.ConstructionPlaceRefusal(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top"));
        Assert.Equal(1, Carried(s, "test.cell"));
    }

    [Fact]
    public void The_mass_limit_is_sixty_kilograms_on_the_surface_and_a_heavier_part_is_refused_there_and_not_in_space()
    {
        var (s, craft) = Outside();
        Assert.Equal(60.0, s.ConstructionMassLimitKg(craft)!.Value, 0.05);
        Give(s, "test.heavy");
        var heavy = s.ConstructionPlaceRefusal(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top");
        Assert.StartsWith("too heavy to handle here: 400 kg, up to 60", heavy);
        // The same part in space: no limit (here: nothing under the person's feet, so they are not standing).
        s.TryPrimaryPhys(out var standing, out var body);
        var bodyFixed = BodyFixedFrame.FromInertial(standing.Position, body.RotationAngleAt(standing.UniversalTime));
        s.SetEvaGroundProbeOverride(new PlaneGroundProbe(bodyFixed - bodyFixed.Normalized * 2000.0, bodyFixed.Normalized));
        Run(s, 0.2);
        Assert.Null(s.ConstructionMassLimitKg(craft));
        Assert.Null(s.ConstructionPlaceRefusal(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top"));
    }

    [Fact]
    public void A_part_that_cannot_mate_there_is_refused_and_the_slot_and_the_craft_are_untouched()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        // The pod's bottom node is taken by the tank.
        var parts = s.World.Vessels[craft].AssemblyParts!;
        Assert.Contains("occupied", s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_bottom", null, out _));
        Assert.Same(parts, s.World.Vessels[craft].AssemblyParts);
        Assert.Equal(1, Carried(s, "test.cell"));
    }

    [Fact]
    public void A_carried_part_taken_off_a_craft_goes_into_the_slots_and_the_count_is_conserved()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        Assert.Null(s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top", null, out var id));
        var total = s.World.Vessels[craft].AssemblyParts!.Count + Carried(s, "test.cell");
        Assert.Null(s.ConstructionTakeOffRefusal(craft, id));
        Assert.Null(s.ConstructionTakeOff(craft, id));
        Assert.Equal(1, Carried(s, "test.cell"));
        Assert.Equal(2, s.World.Vessels[craft].AssemblyParts!.Count);
        Assert.Equal(total, s.World.Vessels[craft].AssemblyParts!.Count + Carried(s, "test.cell"));
    }

    [Fact]
    public void An_attached_part_survives_a_save_and_load_with_its_parent_and_its_links()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        Assert.Null(s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top", null, out var id));
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var parts = loaded.Vessels.First(v => v.Kind == VesselKind.Craft).AssemblyParts!;
        Assert.Equal(3, parts.Count);
        var cell = parts.Single(p => p.PartInstanceId == id);
        Assert.Equal("test.pod_1", cell.ParentInstanceId);
        Assert.Contains(cell.AttachLinks!, l => l.OtherInstanceId == "test.pod_1");
        Assert.Contains(parts[0].AttachLinks!, l => l.OtherInstanceId == id && l.NodeKey == "node_stack_top");
    }

    // ---- moving ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_part_moved_to_another_node_keeps_its_id_and_mass_and_frees_the_node_it_left()
    {
        var (s, craft) = Outside();
        Assert.Null(s.AttachPart(craft, "test.plain", "test.pod_1", "node_stack_top", null, out var id));
        var mass = MassOf(s, craft);
        var count = s.World.Vessels[craft].AssemblyParts!.Count;
        Assert.Null(s.ConstructionMoveRefusal(craft, id, craft, "test.tank_2", "node_stack_bottom"));
        Assert.Null(s.ConstructionMove(craft, id, craft, "test.tank_2", "node_stack_bottom", null, out var moved));
        Assert.Equal(id, moved);
        var parts = s.World.Vessels[craft].AssemblyParts!;
        Assert.Equal(count, parts.Count);
        Assert.Equal(mass, MassOf(s, craft), 1e-9);
        var part = parts.Single(p => p.PartInstanceId == id);
        Assert.Equal("test.tank_2", part.ParentInstanceId);
        Assert.Equal(-2.1, part.LocalPose.Position.Y, 1e-9); // the tank's bottom node is at y = -2, the part's node 0.1 from its centre
        Assert.DoesNotContain(parts[0].AttachLinks!, l => l.OtherInstanceId == id);
        Assert.Contains(parts.Single(p => p.PartInstanceId == "test.tank_2").AttachLinks!, l => l.NodeKey == "node_stack_bottom" && l.OtherInstanceId == id);
        // The node it left is free again, and the part may go back to it.
        Assert.Null(s.ConstructionMove(craft, id, craft, "test.pod_1", "node_stack_top", null, out _));
        Assert.Equal(2, s.ConstructionMoveCount);
    }

    [Fact]
    public void A_move_the_rules_refuse_changes_nothing()
    {
        var (s, craft) = Outside();
        Assert.Null(s.AttachPart(craft, "test.plain", "test.pod_1", "node_stack_top", null, out var id));
        var parts = s.World.Vessels[craft].AssemblyParts!;
        // The root; the heavy tank; a node that is taken (the pod's bottom holds the tank); a part that holds another.
        Assert.Equal("the root part cannot be moved", s.ConstructionMove(craft, "test.pod_1", craft, "test.tank_2", "node_stack_bottom", null, out _));
        Assert.StartsWith("too heavy", s.ConstructionMove(craft, "test.tank_2", craft, "test.pod_1", "node_stack_top", null, out _));
        Assert.Contains("occupied", s.ConstructionMove(craft, id, craft, "test.pod_1", "node_stack_bottom", null, out _));
        Assert.Equal("it cannot join itself", s.ConstructionMove(craft, id, craft, id, "node_stack_bottom", null, out _));
        Assert.Same(parts, s.World.Vessels[craft].AssemblyParts);
        Assert.Equal(0, s.ConstructionMoveCount);
    }

    [Fact]
    public void Only_an_engineer_in_reach_moves_a_part()
    {
        var (s, craft) = Outside(CrewRole.Scientist);
        Assert.Null(s.AttachPart(craft, "test.plain", "test.pod_1", "node_stack_top", null, out var id));
        Assert.Equal("only an engineer can build", s.ConstructionMove(craft, id, craft, "test.tank_2", "node_stack_bottom", null, out _));
        var (e, craftE) = Outside();
        Assert.Null(e.AttachPart(craftE, "test.plain", "test.pod_1", "node_stack_top", null, out var idE));
        e.TryPrimaryPhys(out var phys, out _);
        e.SetPrimaryPhysics(phys with { Position = phys.Position + new Vec3(0, 40, 0) });
        Assert.Equal("too far away", e.ConstructionMove(craftE, idE, craftE, "test.tank_2", "node_stack_bottom", null, out _));
    }

    [Fact]
    public void A_part_moved_onto_another_craft_changes_hands_and_the_total_is_conserved()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        Assert.Null(s.PlaceItem(0));
        var other = s.World.Vessels.Count - 1;
        Assert.True(s.IsWorldItem(other));
        Assert.Null(s.AttachPart(craft, "test.plain", "test.pod_1", "node_stack_top", null, out var id));
        var total = MassOf(s, craft) + MassOf(s, other);
        var cellId = s.World.Vessels[other].AssemblyParts![0].PartInstanceId;
        Assert.Null(s.ConstructionMove(craft, id, other, cellId, "node_stack_top", null, out var moved));
        Assert.Equal(2, s.World.Vessels[craft].AssemblyParts!.Count);
        Assert.Equal(2, s.World.Vessels[other].AssemblyParts!.Count);
        Assert.Equal(total, MassOf(s, craft) + MassOf(s, other), 1e-6);
        Assert.Equal("test.plain", s.World.Vessels[other].AssemblyParts![1].PartName);
        Assert.Equal(moved, s.World.Vessels[other].AssemblyParts![1].PartInstanceId);
    }

    // ---- the part menu ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_part_menu_offers_construction_only_in_the_mode_and_runs_attach_pick_and_put_down()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        Assert.DoesNotContain(s.GetAvailableActions(craft, "test.pod_1"), a => a.ActionId.StartsWith(DemoFreePlaySession.ActionConstructPrefix, StringComparison.Ordinal));
        Assert.Null(s.SetConstructionMode(true));
        var actions = s.GetAvailableActions(craft, "test.pod_1");
        var attach = actions.Single(a => a.ActionId == "construct.attach:0:node_stack_top");
        Assert.True(attach.Enabled);
        Assert.Equal("Attach Test Cell (top)", attach.Label);
        // The pod's bottom node is taken: no action for it.
        Assert.DoesNotContain(actions, a => a.ActionId.EndsWith("node_stack_bottom", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(craft, "test.pod_1", attach.ActionId));
        Assert.Equal(3, s.World.Vessels[craft].AssemblyParts!.Count);
        var cell = s.World.Vessels[craft].AssemblyParts![2].PartInstanceId;

        // Pick the cell up (nothing moves), then put it down on the tank's bottom node.
        Assert.Null(s.ExecuteAction(craft, cell, "construct.pick"));
        Assert.Equal((craft, cell), s.ConstructionHeld);
        Assert.Equal("test.pod_1", s.World.Vessels[craft].AssemblyParts![2].ParentInstanceId);
        Assert.Contains("holding Test Cell", s.ConstructionStatusText());
        var down = s.GetAvailableActions(craft, "test.tank_2").Single(a => a.ActionId == "construct.moveto:node_stack_bottom");
        Assert.True(down.Enabled);
        Assert.Null(s.ExecuteAction(craft, "test.tank_2", down.ActionId));
        Assert.Null(s.ConstructionHeld);
        Assert.Equal("test.tank_2", s.World.Vessels[craft].AssemblyParts!.Single(p => p.PartInstanceId == cell).ParentInstanceId);

        // Leaving the mode ends it and drops what was in hand.
        Assert.Null(s.SetConstructionMode(false));
        Assert.DoesNotContain(s.GetAvailableActions(craft, "test.pod_1"), a => a.ActionId.StartsWith(DemoFreePlaySession.ActionConstructPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void The_chosen_slot_narrows_the_attach_actions()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        Give(s, "test.cell"); // no stacking by default: a second slot
        Assert.Null(s.SetConstructionMode(true));
        Assert.Equal(2, s.GetAvailableActions(craft, "test.pod_1").Count(a => a.ActionId.StartsWith("construct.attach:", StringComparison.Ordinal)));
        s.SelectConstructionSlot(1);
        var only = s.GetAvailableActions(craft, "test.pod_1").Where(a => a.ActionId.StartsWith("construct.attach:", StringComparison.Ordinal)).ToList();
        Assert.Single(only);
        Assert.StartsWith("construct.attach:1:", only[0].ActionId);
    }

    [Fact]
    public void A_full_pack_refuses_the_take_off_and_the_part_stays_on_the_craft()
    {
        var (s, craft) = Outside();
        Give(s, "test.cell");
        Assert.Null(s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.pod_1", "node_stack_top", null, out var id));
        Give(s, "test.cell", 4); // four slots, each one cell: the volume (10 each of 100) is fine, the slots are full
        var parts = s.World.Vessels[craft].AssemblyParts!;
        Assert.NotNull(s.ConstructionTakeOffRefusal(craft, id));
        Assert.Same(parts, s.World.Vessels[craft].AssemblyParts);
    }

    // ---- the surface mount (plan 1463) ------------------------------------------------------------------------------------------

    private const string Surface = DemoFreePlaySession.ConstructionSurfaceKey;

    [Fact]
    public void A_surface_part_mounts_on_the_side_of_a_part_that_faces_the_person()
    {
        var (s, craft) = Outside();
        Give(s, "test.patch");
        var mass = MassOf(s, craft);
        Assert.Null(s.SurfaceHitTowardPerson(craft, "test.tank_2", out var hit));
        Assert.True(System.Math.Abs(hit.Normal.Magnitude - 1.0) < 1e-6, "the normal is a unit vector");
        Assert.Null(s.ConstructionPlaceRefusal(P, PersonPart(s), 0, craft, "test.tank_2", Surface));
        Assert.Null(s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.tank_2", Surface, null, out var id));
        var parts = s.World.Vessels[craft].AssemblyParts!;
        var patch = parts[^1];
        Assert.Equal(id, patch.PartInstanceId);
        Assert.Equal("test.tank_2", patch.ParentInstanceId);
        Assert.Contains(patch.AttachLinks!, l => l.IsSurface && l.OtherInstanceId == "test.tank_2");
        // It sits on the tank's hull (a box of 1 x 2 x 1 about (0,-1.5,0)): half a metre out sideways, within the tank's length.
        var tank = parts[1].LocalPose.Position;
        var rel = patch.LocalPose.Position - tank;
        Assert.True(System.Math.Max(System.Math.Abs(rel.X), System.Math.Abs(rel.Z)) is > 0.4 and < 0.6 || System.Math.Abs(rel.Y) is > 0.9 and < 1.1, $"offset from the tank's centre {rel.X:0.00},{rel.Y:0.00},{rel.Z:0.00}");
        Assert.Equal(mass + 20, MassOf(s, craft), 1e-6);
        Assert.Equal(0, Carried(s, "test.patch"));
    }

    [Fact]
    public void The_part_window_offers_the_surface_only_to_a_part_that_can_mount_on_one()
    {
        var (s, craft) = Outside();
        Give(s, "test.patch");
        Give(s, "test.cell");
        Assert.Null(s.SetConstructionMode(true));
        var actions = s.GetAvailableActions(craft, "test.tank_2").Where(a => a.ActionId.StartsWith("construct.attach:", StringComparison.Ordinal)).ToList();
        Assert.Contains(actions, a => a.ActionId == "construct.attach:0:" + Surface && a.Enabled);
        Assert.DoesNotContain(actions, a => a.ActionId == "construct.attach:1:" + Surface);
        // The action runs through the part menu.
        Assert.Null(s.ExecuteAction(craft, "test.tank_2", "construct.attach:0:" + Surface));
        Assert.Equal(3, s.World.Vessels[craft].AssemblyParts!.Count);
        // A part with no surface node is refused when asked for directly, and nothing changes.
        var before = s.World.Vessels[craft].AssemblyParts;
        Assert.NotNull(s.ConstructionPlaceRefusal(P, PersonPart(s), 1, craft, "test.tank_2", Surface));
        Assert.Same(before, s.World.Vessels[craft].AssemblyParts);
    }

    [Fact]
    public void A_picked_up_part_is_put_down_on_a_surface_and_keeps_its_id_within_the_craft()
    {
        var (s, craft) = Outside();
        Give(s, "test.patch");
        Assert.Null(s.ConstructionPlaceFromInventory(P, PersonPart(s), 0, craft, "test.pod_1", Surface, null, out var id));
        Assert.Null(s.SetConstructionMode(true));
        Assert.Null(s.ConstructionPick(craft, id));
        Assert.Contains(s.GetAvailableActions(craft, "test.tank_2"), a => a.ActionId == "construct.moveto:" + Surface && a.Enabled);
        Assert.Null(s.ConstructionMove(craft, id, craft, "test.tank_2", Surface, null, out var moved));
        Assert.Equal(id, moved);
        var patch = s.World.Vessels[craft].AssemblyParts!.Single(p => p.PartInstanceId == id);
        Assert.Equal("test.tank_2", patch.ParentInstanceId);
        Assert.Equal(3, s.World.Vessels[craft].AssemblyParts!.Count);
    }
}
