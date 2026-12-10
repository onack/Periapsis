// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Inventory;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2131: an item in a stock container (a 325 L pylon in a 650 L container) cannot go through a person's small backpack, and with a mod's backpack on the person (KIS) the stock slots
/// are not shown at all, so a person outside had no way to get it out. As in the original, a stack dragged out of the container's window and released over the world puts one item on the
/// ground in front of the person (the action the head's world drop runs). The fixture is a crewed pod over a container; the numbers are invented, they exercise the rules.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class ContainerTakeOutTests : IDisposable
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    public void Dispose() => ExternalModules.Provider = null;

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
        PART { name = test.vault
            title = Test Vault
            mass = 0.5
            rescaleFactor = 1
            node_stack_top = 0,1,0,0,1,0,1
            node_stack_bottom = 0,-1,0,0,-1,0,1
            attachRules = 1,0,1,1,0
            DRAG_CUBE { cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1,2,1 }
            MODULE { name = ModuleInventoryPart
                InventorySlots = 3
                packedVolumeLimit = 650 } }
        PART { name = test.big
            title = Test Pylon
            mass = 0.02
            rescaleFactor = 1
            attachRules = 1,0,1,1,0
            MODULE { name = ModuleCargoPart
                packedVolume = 325 } }
        PART { name = test.small
            title = Test Small
            mass = 0.01
            rescaleFactor = 1
            attachRules = 1,0,1,1,0
            MODULE { name = ModuleCargoPart
                packedVolume = 10 } }
        PART { name = test.heavy
            title = Test Heavy
            mass = 0.4
            rescaleFactor = 1
            attachRules = 1,0,1,1,0
            MODULE { name = ModuleCargoPart
                packedVolume = 10 } }
        PART { name = kerbalEVA
            mass = 0.094
            MODULE { name = ModuleInventoryPart
                InventorySlots = 4
                packedVolumeLimit = 40 } }
        """;

    private const string Craft = """
        ship = Vault
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.vault_2
            attN = bottom,test.vault_2
        }
        PART
        {
            part = test.vault_2
            pos = 0,-1,0
            rot = 0,0,0,1
            attN = top,test.pod_1
        }
        """;

    private sealed class KitProvider : IExternalModuleProvider
    {
        /// <summary>True: the mod's backpack is full, it takes nothing.</summary>
        public bool Full { get; set; }

        public List<string> Given { get; } = new();

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;

        public bool PersonInventoryLive(string vesselKey) => true;

        public bool GivePersonItem(string vesselKey, string partName)
        {
            if (Full)
                return false;
            Given.Add(partName);
            return true;
        }
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    /// <summary>An engineer outside beside the container (craft index and its part id returned), standing on a plane; the container holds the given items.</summary>
    private static (DemoFreePlaySession S, int Craft, string Vault) Outside(params string[] items)
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var densities = Periapsis.Sim.Craft.CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-container-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "vault.craft");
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
        s.World.Roster.Update(name, m => m with { Role = CrewRole.Engineer });
        Run(s, 3.0);
        Assert.Null(s.GoEva(name));
        Run(s, 1.0);
        var craft = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == VesselKind.Craft);
        s.TryPrimaryPhys(out var standing, out var body);
        var bodyFixed = BodyFixedFrame.FromInertial(standing.Position, body.RotationAngleAt(standing.UniversalTime));
        var up = bodyFixed.Normalized;
        s.SetEvaGroundProbeOverride(new PlaneGroundProbe(bodyFixed - up * EvaMotion.RadiusMetres, up));
        Run(s, 1.0);
        const string vault = "test.vault_2";
        var holder = EditorInventory.Open(s.PartDefinitionByName("test.vault")!, null, s.ItemCatalogue!)!;
        foreach (var item in items)
            Assert.True(holder.Items.TryAdd(s.ItemCatalogue!.Get(item)!.Value).Ok, item);
        s.World.SetInventoryStates(craft, new Dictionary<string, string>(StringComparer.Ordinal) { [vault] = holder.ToText() });
        return (s, craft, vault);
    }

    private static int Count(DemoFreePlaySession s, int craft, string vault, string item) =>
        s.InventoryRowOf(craft, vault)!.Cells.Where(c => c.PartName == item).Sum(c => c.Quantity);

    private static int SlotOf(DemoFreePlaySession s, int craft, string vault, string item) =>
        s.InventoryRowOf(craft, vault)!.Cells.First(c => c.PartName == item).Index;

    [Fact]
    public void A_325_item_does_not_fit_the_persons_slots_but_goes_from_the_container_to_the_ground()
    {
        var (s, craft, vault) = Outside("test.big");
        var person = s.World.Vessels[P].AssemblyParts![0].PartInstanceId;
        var slot = SlotOf(s, craft, vault, "test.big");
        // The stock way is closed for it: the person holds 40 L.
        Assert.NotNull(s.TransferItem(craft, vault, slot, P, person));
        Assert.Equal(1, Count(s, craft, vault, "test.big"));
        Assert.Equal(0, s.WorldItemCount);

        Assert.Null(s.PlaceContainerItemRefusal(craft, vault, slot));
        Assert.Null(s.ExecuteAction(craft, vault, DemoFreePlaySession.ActionInvPlace + craft + ":" + vault + ":" + slot));
        Assert.Equal(0, Count(s, craft, vault, "test.big"));
        Assert.Equal(1, s.WorldItemCount);
        var item = Enumerable.Range(1, s.World.Vessels.Count - 1).First(i => s.IsWorldItem(i));
        // The lying item carries the part's catalogue key (dots as underscores), so the stand-in a mod makes for a craft's part (keyed that way) exists for it; the container's stored name was dotted.
        Assert.Equal("test_big", s.World.Vessels[item].AssemblyParts![0].PartName);
    }

    [Fact]
    public void An_item_too_heavy_to_handle_stays_in_the_container_with_the_reason()
    {
        var (s, craft, vault) = Outside("test.heavy"); // 400 kg against the 60 kg of one engineer
        var slot = SlotOf(s, craft, vault, "test.heavy");
        var why = s.PlaceContainerItem(craft, vault, slot);
        Assert.NotNull(why);
        Assert.Contains("too heavy", why!);
        Assert.Equal(1, Count(s, craft, vault, "test.heavy"));
        Assert.Equal(0, s.WorldItemCount);
        // Negative control: the same call with a light item works.
        var (s2, craft2, vault2) = Outside("test.big");
        Assert.Null(s2.PlaceContainerItem(craft2, vault2, SlotOf(s2, craft2, vault2, "test.big")));
    }

    [Fact]
    public void Out_of_reach_and_empty_slots_and_the_persons_own_row_are_refused()
    {
        var (s, craft, vault) = Outside("test.big");
        var person = s.World.Vessels[P].AssemblyParts![0].PartInstanceId;
        Assert.Equal("nothing there", s.PlaceContainerItem(craft, vault, 2));
        Assert.Equal("only the person's own items can be placed", s.ExecuteAction(P, person, DemoFreePlaySession.ActionInvPlace + "1:" + person + ":0"));
        s.SetEvaInputOverride(new EvaInput(Forward: -1), 250);
        Run(s, 6.0);
        Assert.Equal(ActionText.TooFar, s.PlaceContainerItem(craft, vault, SlotOf(s, craft, vault, "test.big")));
        Assert.Equal(1, Count(s, craft, vault, "test.big"));
    }

    [Fact]
    public void A_person_with_a_mod_backpack_drops_the_pylon_out_of_the_container_the_same_way()
    {
        // The stock slots are not shown beside the container for such a person; the drag out to the world is the way (nothing goes to the mod's backpack).
        var provider = new KitProvider();
        ExternalModules.Provider = provider;
        var (s, craft, vault) = Outside("test.big", "test.small");
        Assert.True(s.PersonUsesExternalInventory);
        Assert.Null(s.CarriedRow());
        var slot = SlotOf(s, craft, vault, "test.big");
        Assert.Null(s.ExecuteAction(craft, vault, DemoFreePlaySession.ActionInvPlace + craft + ":" + vault + ":" + slot));
        Assert.Equal(0, Count(s, craft, vault, "test.big"));
        Assert.Equal(1, Count(s, craft, vault, "test.small"));
        Assert.Equal(1, s.WorldItemCount);
        Assert.Empty(provider.Given);
    }

    [Fact]
    public void The_persons_own_stock_cell_drops_to_the_world_too_and_the_window_ids_name_the_owner()
    {
        var (s, craft, vault) = Outside("test.small");
        var person = s.World.Vessels[P].AssemblyParts![0].PartInstanceId;
        // The test person's start slots hold nothing: put the item there by the window's own transfer, then drop it from the person's cell.
        Assert.Null(s.TransferItem(craft, vault, SlotOf(s, craft, vault, "test.small"), P, person));
        var cell = s.CarriedRow()!.Cells.First(c => c.PartName == "test.small");
        Assert.Equal(P, s.CarriedRow()!.OwnerVessel);
        Assert.Null(s.ExecuteAction(P, person, DemoFreePlaySession.ActionInvPlace + P + ":" + person + ":" + cell.Index));
        Assert.Equal(1, s.WorldItemCount);
        Assert.DoesNotContain(s.CarriedRow()!.Cells, c => c.PartName == "test.small");
    }
}
