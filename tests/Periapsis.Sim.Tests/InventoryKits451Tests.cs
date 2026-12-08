// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Data.Scene;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Inventory;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Inventory roadmap steps 6 to 8 (plan 451): picking up and placing items outside, the EVA science kit and its crew-window experiment, and repair kits used up by the plan 430 repairs. The
/// synthetic fixtures use invented parts (their numbers exercise the rules, not the install); the science tests read the install's own experiment and the kit's cfg.
/// </summary>
public class InventoryKits451Tests
{
    private readonly ITestOutputHelper _out;
    public InventoryKits451Tests(ITestOutputHelper o) => _out = o;

    private const int P = DemoFreePlaySession.PrimaryVesselIndex;
    private const string Leg = "test.leg_2", Wheel = "test.wheel_3";

    // Test-only numbers: a person with four slots and 100 of volume, two cargo kits that stack to four.
    private const string ExtraParts = """
        PART { name = kerbalEVA
            mass = 0.094
            MODULE { name = ModuleInventoryPart
                InventorySlots = 4
                packedVolumeLimit = 100 } }
        PART { name = evaRepairKit
            category = Cargo
            mass = 0.005
            MODULE { name = ModuleCargoPart
                packedVolume = 5
                stackableQuantity = 4 } }
        PART { name = evaScienceKit
            category = Cargo
            mass = 0.015
            MODULE { name = ModuleCargoPart
                packedVolume = 5
                stackableQuantity = 4 } }
        """;

    private static DemoFreePlaySession CreateSession()
    {
        var catalogue = PartCatalogue.FromText(PartBreakage430Tests.Parts + ExtraParts);
        var densities = Periapsis.Sim.Craft.CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-451-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "breakers.craft");
        File.WriteAllText(craftPath, PartBreakage430Tests.Craft);
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: PartBreakage430Tests.BodyText, spawnOnPad: false, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        s.TechParts = catalogue;
        var position = new Vec3(600_000.0 + 1.5, 0, 0);
        s.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600), s.UniversalTime, s.PrimaryInventory?.TotalMassKg ?? 800));
        s.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        s.GameMode = "Career";
        var d = DifficultyPresets.ForMode("Career");
        d.EnableKerbalExperience = true;
        s.Difficulty = d;
        return s;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    /// <summary>A career engineer outside beside a craft whose leg and wheel are broken, carrying nothing.</summary>
    private static (DemoFreePlaySession S, int Craft, string Person) Outside(string extraXp = "64")
    {
        var s = CreateSession();
        var name = s.PrimaryCrew.Values.Single().Single();
        s.World.Roster.Update(name, m => (m with { Role = CrewRole.Engineer }).WithPair("extraXP", extraXp));
        Run(s, 3.0);
        Assert.Null(s.BreakPart(P, Leg, "test"));
        Assert.Null(s.BreakPart(P, Wheel, "test"));
        // This craft lies on its side with the hatch near the plane the fixture calls ground; plan 1488 refuses a hatch in the ground, so the ground is put far below for the step out.
        s.TryPrimaryPhys(out var before, out var beforeBody);
        var beforeFixed = BodyFixedFrame.FromInertial(before.Position, beforeBody.RotationAngleAt(before.UniversalTime));
        s.SetEvaGroundProbeOverride(new PlaneGroundProbe(beforeFixed - beforeFixed.Normalized * 100.0, beforeFixed.Normalized));
        Assert.Null(s.GoEva(name));
        var craft = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);
        // The ground: a plane under the person's feet (the headless session has no terrain under a person).
        s.TryPrimaryPhys(out var standing, out var body);
        var bodyFixed = BodyFixedFrame.FromInertial(standing.Position, body.RotationAngleAt(standing.UniversalTime));
        var up = bodyFixed.Normalized;
        s.SetEvaGroundProbeOverride(new PlaneGroundProbe(bodyFixed - up * EvaMotion.RadiusMetres, up));
        Run(s, 1.0);
        return (s, craft, s.World.Vessels[P].AssemblyParts![0].PartInstanceId);
    }

    private static string PersonPart(DemoFreePlaySession s) => s.World.Vessels[P].AssemblyParts![0].PartInstanceId;

    /// <summary>Puts <paramref name="count"/> of an item in the person's slots (what a pod's inventory or a pick-up would have done).</summary>
    private static void Give(DemoFreePlaySession s, string item, int count)
    {
        var person = PersonPart(s);
        var items = s.ItemCatalogue!;
        var def = s.PartDefinitionByName(DemoFreePlaySession.EvaPartName)!;
        string? text = null;
        s.World.Vessels[P].InventoryStates?.TryGetValue(person, out text);
        var holder = EditorInventory.Open(def, text, items)!;
        Assert.True(holder.Items.TryAdd(items.Get(item)!.Value, count).Ok);
        var next = new Dictionary<string, string>(s.World.Vessels[P].InventoryStates ?? new Dictionary<string, string>()) { [person] = holder.ToText() };
        s.World.SetInventoryStates(P, next);
    }

    // ---- step 8: repair kits ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_repair_with_no_kit_is_refused_and_nothing_is_repaired()
    {
        var (s, craft, _) = Outside();
        Assert.Equal(0, s.CarriedCount(DemoFreePlaySession.EvaRepairKitItem));
        Assert.Equal(Periapsis.Data.Localization.OwnText.Get("#PERI_rep_need_kits", "1", "0"), s.RepairRefusal(craft, Leg));
        var offered = s.GetAvailableActions(craft, Leg).Single(a => a.ActionId == DemoFreePlaySession.ActionRepairPart);
        Assert.False(offered.Enabled);
        Assert.Equal(Periapsis.Data.Localization.OwnText.Get("#PERI_rep_need_kits", "1", "0"), offered.DisabledReason);
        Assert.Equal(Periapsis.Data.Localization.OwnText.Get("#PERI_rep_need_kits", "1", "0"), s.ExecuteAction(craft, Leg, DemoFreePlaySession.ActionRepairPart));
        Assert.True(s.IsPartBroken(craft, Leg));
    }

    [Fact]
    public void A_stack_of_two_kits_and_a_cost_of_one_leaves_a_stack_of_one_and_the_part_repaired()
    {
        var (s, craft, _) = Outside();
        Give(s, DemoFreePlaySession.EvaRepairKitItem, 2);
        Assert.Null(s.RepairRefusal(craft, Leg));
        Assert.Null(s.ExecuteAction(craft, Leg, DemoFreePlaySession.ActionRepairPart));
        Assert.False(s.IsPartBroken(craft, Leg));
        Assert.Equal(1, s.CarriedCount(DemoFreePlaySession.EvaRepairKitItem));
        Assert.Equal("repair1", s.LastRepairEffect);
        // The one that is left does the second repair; the stack is gone with it, and its slot is free.
        Assert.Null(s.ExecuteAction(craft, Wheel, DemoFreePlaySession.ActionRepairPart));
        Assert.Equal(0, s.CarriedCount(DemoFreePlaySession.EvaRepairKitItem));
        Assert.Equal("repair2", s.LastRepairEffect);
        Assert.All(s.CarriedRow()!.Cells, c => Assert.Null(c.PartName));
    }

    [Fact]
    public void A_repair_that_needs_two_kits_with_one_held_is_refused_and_consumes_nothing()
    {
        var (s, craft, _) = Outside();
        s.RepairKitCost = _ => 2;
        Give(s, DemoFreePlaySession.EvaRepairKitItem, 1);
        Assert.Equal(Periapsis.Data.Localization.OwnText.Get("#PERI_rep_need_kits", "2", "1"),s.ExecuteAction(craft, Leg, DemoFreePlaySession.ActionRepairPart));
        Assert.Equal(1, s.CarriedCount(DemoFreePlaySession.EvaRepairKitItem));
        Assert.True(s.IsPartBroken(craft, Leg));
        Give(s, DemoFreePlaySession.EvaRepairKitItem, 1);
        Assert.Null(s.ExecuteAction(craft, Leg, DemoFreePlaySession.ActionRepairPart));
        Assert.Equal(0, s.CarriedCount(DemoFreePlaySession.EvaRepairKitItem));
    }

    [Fact]
    public void The_level_and_reach_refusals_come_before_the_kit_and_the_requirement_can_be_switched_off()
    {
        var (low, craftLow, _) = Outside(extraXp: "0");
        Assert.Equal("needs engineer level 2", low.RepairRefusal(craftLow, Leg)); // the level gate first, with no kit held
        var (s, craft, _) = Outside();
        s.SetEvaInputOverride(new EvaInput(Forward: -1), 250);
        Run(s, 6.0);
        Assert.Equal(ActionText.TooFar, s.RepairRefusal(craft, Leg)); // reach before the kit
        var (free, craftFree, _) = Outside();
        free.RepairKitsRequired = false;
        Assert.Null(free.ExecuteAction(craftFree, Leg, DemoFreePlaySession.ActionRepairPart)); // the [H] setting: no kits needed
        Assert.False(free.IsPartBroken(craftFree, Leg));
    }

    [Fact]
    public void The_harness_seam_puts_the_person_beside_a_part_within_reach_and_leaves_the_rest_alone()
    {
        var (s, craft, _) = Outside();
        s.SetEvaInputOverride(new EvaInput(Forward: -1), 250);
        Run(s, 6.0);
        Assert.Equal(ActionText.TooFar, s.RepairRefusal(craft, Leg)); // walked away: out of reach
        Assert.Null(s.PlaceEvaNearPart(craft, Leg, 0.4));
        Assert.InRange(s.EvaGapToPart(craft, Leg)!.Value, 0.39, 0.41);
        Assert.Equal(Periapsis.Data.Localization.OwnText.Get("#PERI_rep_need_kits", "1", "0"), s.RepairRefusal(craft, Leg)); // reach is met, so the kit is what is missing
        Assert.Equal("no such part", s.PlaceEvaNearPart(craft, "nonesuch"));
    }

    [Fact]
    public void Kits_left_after_a_repair_are_what_a_save_holds()
    {
        var (s, craft, person) = Outside();
        Give(s, DemoFreePlaySession.EvaRepairKitItem, 3);
        Assert.Null(s.ExecuteAction(craft, Leg, DemoFreePlaySession.ActionRepairPart));
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var eva = loaded.Vessels.First(v => v.Kind == VesselKind.Eva);
        var module = InventoryStateCodec.ReadModule(eva.InventoryStates![person])!;
        Assert.Equal(2, module.Stored.Where(i => i.PartName == DemoFreePlaySession.EvaRepairKitItem).Sum(i => i.Quantity));
    }

    // ---- step 6: pick up and place -----------------------------------------------------------------------------------------------------

    private static int ItemVessel(DemoFreePlaySession s) =>
        Enumerable.Range(1, s.World.Vessels.Count - 1).First(i => s.IsWorldItem(i));

    [Fact]
    public void Placing_an_item_leaves_one_world_item_resting_on_the_ground_and_taking_it_restores_the_inventory()
    {
        var (s, craft, _) = Outside();
        Assert.True(s.EvaOnGround, "the person stands on the ground");
        Give(s, DemoFreePlaySession.EvaScienceKitItem, 2);
        var slot = s.CarriedRow()!.Cells.First(c => c.PartName == DemoFreePlaySession.EvaScienceKitItem).Index;
        var vesselsBefore = s.World.Vessels.Count;
        var partsBefore = s.World.Vessels[craft].AssemblyParts!.Count;
        Assert.Null(s.PlaceItem(slot));
        Assert.Equal(vesselsBefore + 1, s.World.Vessels.Count);
        Assert.Equal(1, s.WorldItemCount);
        Assert.Equal(1, s.CarriedCount(DemoFreePlaySession.EvaScienceKitItem)); // one left in the slots, one on the ground: the count is conserved
        var item = ItemVessel(s);
        Run(s, 2.0);
        Assert.True(s.IsWorldItem(item));
        var fixedPos = s.World.Vessels[item].LandedBodyFixed!.Value;
        // On the ground the person stands on: not sunk into it, not floating above it (the fixture's ground is where the plane under their feet is).
        s.TryPrimaryPhys(out var standing, out _);
        var feet = standing.Position.Magnitude - EvaMotion.RadiusMetres;
        _out.WriteLine("item radius " + fixedPos.Magnitude + ", feet " + feet);
        Assert.InRange(fixedPos.Magnitude - feet, -0.05, DemoFreePlaySession.MaxItemClearanceMetres + 0.01);
        Assert.Equal("Debris", s.World.Vessels[item].TypeName);
        // The item is a craft of its own: it adds nothing to the craft beside it.
        Assert.Equal(partsBefore, s.World.Vessels[craft].AssemblyParts!.Count);
        Assert.DoesNotContain(s.World.Vessels[craft].AssemblyParts!, p => p.PartName == DemoFreePlaySession.EvaScienceKitItem);

        Assert.Null(s.TakeItemRefusal(item));
        Assert.Equal(new[] { "Take" }, s.GetAvailableActions(item, s.World.Vessels[item].AssemblyParts![0].PartInstanceId).Where(a => a.ActionId == DemoFreePlaySession.ActionTakeItem).Select(a => a.Label).ToArray());
        Assert.Null(s.ExecuteAction(item, s.World.Vessels[item].AssemblyParts![0].PartInstanceId, DemoFreePlaySession.ActionTakeItem));
        Assert.Equal(0, s.WorldItemCount);
        Assert.Equal(vesselsBefore, s.World.Vessels.Count);
        Assert.Equal(2, s.CarriedCount(DemoFreePlaySession.EvaScienceKitItem));
        Assert.Equal(1, s.CarriedRow()!.Cells.Count(c => c.PartName == DemoFreePlaySession.EvaScienceKitItem)); // the two kits stack in one slot again
    }

    [Fact]
    public void A_click_on_the_persons_own_cell_places_through_the_window_action()
    {
        var (s, _, person) = Outside();
        Give(s, DemoFreePlaySession.EvaRepairKitItem, 1);
        var row = s.CarriedRow()!;
        var model = PartWindowModel.Build(s, s.GetPartInfo(P, person)!.Value);
        Assert.True(model.Inventory!.Placeable);
        var slot = row.Cells.First(c => c.PartName is not null).Index;
        Assert.Null(s.ExecuteAction(P, person, DemoFreePlaySession.ActionInvPlace + "0:" + person + ":" + slot));
        Assert.Equal(1, s.WorldItemCount);
        Assert.Equal("only the person's own items can be placed", s.ExecuteAction(P, person, DemoFreePlaySession.ActionInvPlace + "1:" + person + ":0"));
    }

    [Fact]
    public void Taking_is_refused_out_of_reach_and_with_a_full_inventory_with_the_reason()
    {
        var (s, _, _) = Outside();
        Give(s, DemoFreePlaySession.EvaScienceKitItem, 1);
        var slot = s.CarriedRow()!.Cells.First(c => c.PartName == DemoFreePlaySession.EvaScienceKitItem).Index;
        Assert.Null(s.PlaceItem(slot));
        var item = ItemVessel(s);
        // Fill all four slots with repair kits (16 of them: 4 stacks of 4, volume 80 of 100): the item does not fit.
        Give(s, DemoFreePlaySession.EvaRepairKitItem, 16);
        Assert.Equal("no free slot", s.TakeItemRefusal(item));
        Assert.Equal("no free slot", s.TakeItem(item));
        Assert.Equal(1, s.WorldItemCount); // nothing changed
        Assert.Equal(16, s.CarriedCount(DemoFreePlaySession.EvaRepairKitItem));
        // Walk away: out of reach is said first.
        s.SetEvaInputOverride(new EvaInput(Forward: -1), 250);
        Run(s, 6.0);
        Assert.Equal(ActionText.TooFar, s.TakeItemRefusal(item));
    }

    [Fact]
    public void Placing_from_an_empty_slot_is_refused_and_changes_nothing()
    {
        var (s, _, _) = Outside();
        Assert.Equal("nothing there", s.PlaceItemRefusal(3));
        Assert.Equal("nothing there", s.PlaceItem(3));
        Give(s, DemoFreePlaySession.EvaRepairKitItem, 1);
        Assert.Null(s.PlaceItemRefusal(0));
        Assert.Equal(0, s.WorldItemCount);
    }

    [Fact]
    public void A_placed_item_is_saved_and_loaded_at_the_same_pose()
    {
        var (s, _, _) = Outside();
        Give(s, DemoFreePlaySession.EvaScienceKitItem, 1);
        Assert.Null(s.PlaceItem(s.CarriedRow()!.Cells.First(c => c.PartName is not null).Index));
        var item = ItemVessel(s);
        var before = s.World.Vessels[item];
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var back = loaded.Vessels.Where(v => v.Kind == VesselKind.Craft && v.AssemblyParts is { Count: 1 } p && p[0].PartName == DemoFreePlaySession.EvaScienceKitItem).ToList();
        Assert.Single(back);
        Assert.Equal("Debris", back[0].TypeName);
        Assert.NotNull(back[0].LandedBodyFixed);
        Assert.True((back[0].LandedBodyFixed!.Value - before.LandedBodyFixed!.Value).Magnitude < 1e-3, "same body-fixed place");
    }

    // ---- step 7: the EVA science kit (install) ----------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_kerbal_experiment_says_it_needs_an_inventory_part_and_the_outside_and_the_kit_item_is_a_cargo_part()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var modules = ScienceExperimentModules.ReadPart(catalogue.ByName["kerbalEVA"]);
        var eva = modules.Single(m => m.ExperimentId == "evaScience");
        Assert.True(eva.RequiresInventoryPart);
        Assert.True(eva.RequiresEvaSituation);
        Assert.True(eva.Rerunnable);
        Assert.False(modules.Where(m => m.ExperimentId != "evaScience").Any(m => m.RequiresInventoryPart), "the other person experiments need no kit");
        var kit = new InventoryCatalogue(catalogue.Parts).Get("evaScienceKit")!.Value;
        Assert.Equal(5.0, kit.PackedVolume, 9);
        Assert.Equal(4, kit.StackableQuantity);
    }

    private static DemoFreePlaySession? MunPerson(out string pod, out string person)
    {
        pod = person = "";
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "SPH", "Crater Crawler.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, RequestRunway = true,
        });
        var s = result.Session;
        var moon = s.DebugBodies().First(b => b.Name == "Mun");
        Assert.True(s.DebugLandOnSurface(moon.Id, 5, 5, out var landMessage), landMessage);
        Run(s, 3);
        pod = s.World.Vessels[0].AssemblyParts!.First(p => p.PartName.StartsWith("landerCabinSmall")).PartInstanceId;
        var crew = s.PrimaryCrew.Values.SelectMany(n => n).First();
        s.EvaStartsOnLadder = false;
        Assert.Null(s.GoEva(crew));
        s.TryPrimaryPhys(out var standing, out var evaBody);
        var bodyFixed = BodyFixedFrame.FromInertial(standing.Position, evaBody.RotationAngleAt(standing.UniversalTime));
        var up = bodyFixed.Normalized;
        s.SetEvaGroundProbeOverride(new PlaneGroundProbe(bodyFixed - up * EvaMotion.RadiusMetres, up));
        Run(s, 3);
        person = s.World.Vessels[0].AssemblyParts![0].PartInstanceId;
        // The person's two slots start full (chute and jetpack, 27 of 40): the jetpack makes room for the kit.
        Take(s, DemoFreePlaySession.EvaJetpackItem);
        return s;
    }

    private static void Take(DemoFreePlaySession s, string item)
    {
        var person = PersonPart(s);
        var states = new Dictionary<string, string>(s.World.Vessels[P].InventoryStates!);
        var holderText = states[person];
        var items = s.ItemCatalogue!;
        var holder = EditorInventory.Open(s.PartDefinitionByName(DemoFreePlaySession.EvaPartName)!, holderText, items)!;
        for (var i = 0; i < holder.Items.SlotCount; i++)
            if (holder.Items[i] is { } slot && slot.PartName == item)
                holder.Items.TryRemove(i, slot.Quantity, out _);
        states[person] = holder.ToText();
        s.World.SetInventoryStates(P, states);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_eva_science_button_needs_a_kit_runs_for_the_experiments_25_and_follows_the_kit_at_once()
    {
        var s = MunPerson(out _, out var person);
        Assert.NotNull(s);
        Assert.Equal(VesselKind.Eva, s.PrimaryKind);
        Assert.False(s.EvaExperimentAvailable(DemoFreePlaySession.EvaScienceExperimentId)); // plan 2177: no kit, no row
        Assert.Equal("needs an EVA science kit", s.EvaExperimentRefusal(DemoFreePlaySession.EvaScienceExperimentId)); // the refusal itself is unchanged
        Assert.Null(s.EvaExperimentRefusal(DemoFreePlaySession.EvaReportExperimentId)); // plan 438 unchanged

        Give(s, DemoFreePlaySession.EvaScienceKitItem, 1);
        Assert.True(s.EvaExperimentAvailable(DemoFreePlaySession.EvaScienceExperimentId)); // with a kit the row is there
        Assert.Null(s.EvaExperimentRefusal(DemoFreePlaySession.EvaScienceExperimentId));
        Take(s, DemoFreePlaySession.EvaScienceKitItem);
        Assert.False(s.EvaExperimentAvailable(DemoFreePlaySession.EvaScienceExperimentId)); // removed in flight: the row goes at once
        Assert.Equal("needs an EVA science kit", s.EvaExperimentRefusal(DemoFreePlaySession.EvaScienceExperimentId));
        Give(s, DemoFreePlaySession.EvaScienceKitItem, 1);

        var target = s.EvaExperimentTarget(DemoFreePlaySession.EvaScienceExperimentId)!.Value;
        Assert.Null(s.RunEvaExperiment(DemoFreePlaySession.EvaScienceExperimentId));
        var data = s.ScienceStateOf(target.Vessel, target.PartId).Module(target.Module).Data!;
        _out.WriteLine(data.SubjectId + " " + data.Amount);
        Assert.StartsWith("evaScience@MunSrfLanded", data.SubjectId);
        var def = s.ScienceExperiments!.Find("evaScience")!;
        Assert.Equal(25.0, def.BaseValue * def.DataScale, 9); // baseValue 25, dataScale 1 [C]
        Assert.Equal(25.0, data.Amount, 9);
        Assert.Equal(1, s.CarriedCount(DemoFreePlaySession.EvaScienceKitItem)); // the kit is not used up [H]
        // Inside a vessel there is no button: boarding takes the person out of the "outside" situation.
        Assert.Null(s.Board());
        Assert.False(s.EvaExperimentAvailable(DemoFreePlaySession.EvaScienceExperimentId));
    }

    /// <summary>
    /// Plan 2186: the person's own part window (its ACTIONS) lists "Perform EVA Science" only with a kit, and "Review stored data (0)" only while something is stored.
    /// Plan 2177 hid the crew window's row; the person's menu follows the same rule.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_persons_own_menu_hides_the_eva_science_run_and_the_empty_review_without_a_kit()
    {
        var s = MunPerson(out _, out var person);
        Assert.NotNull(s);
        var p = DemoFreePlaySession.PrimaryVesselIndex;
        var noKit = s.GetAvailableActions(p, person);
        Assert.DoesNotContain(noKit, a => a.Label.Contains("EVA Science", StringComparison.OrdinalIgnoreCase)
            && a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(noKit, a => a.ActionId == DemoFreePlaySession.ActionScienceContainerReview);

        Give(s, DemoFreePlaySession.EvaScienceKitItem, 1);
        var withKit = s.GetAvailableActions(p, person);
        var run = Assert.Single(withKit, a => a.Label.Contains("EVA Science", StringComparison.OrdinalIgnoreCase)
            && a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.True(run.Enabled, run.DisabledReason);
        // Nothing is stored, so the empty review row stays hidden even with the kit.
        Assert.DoesNotContain(withKit, a => a.ActionId == DemoFreePlaySession.ActionScienceContainerReview);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_kit_run_can_be_set_to_use_the_kit_up_in_the_one_place_the_rule_lives()
    {
        var s = MunPerson(out _, out _);
        Assert.NotNull(s);
        s.EvaScienceKitsUsedPerRun = 1;
        Give(s, DemoFreePlaySession.EvaScienceKitItem, 2);
        Assert.Null(s.RunEvaExperiment(DemoFreePlaySession.EvaScienceExperimentId));
        Assert.Equal(1, s.CarriedCount(DemoFreePlaySession.EvaScienceKitItem));
    }
}
