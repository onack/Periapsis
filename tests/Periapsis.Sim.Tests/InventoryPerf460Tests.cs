// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using System.IO;
using System.Text;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Inventory;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Inventory roadmap step 10 (plan 460): what the inventory costs per physics step and per UI refresh. The zero-work and cache checks are exact and always run (install-backed);
/// the timings print numbers and assert nothing, because a wall-clock budget is not a unit test. The 600-part reading needs the benchmark craft's path in
/// <c>PERIAPSIS_BENCH_CRAFT</c> (the file is never in the repository).
/// </summary>
[Trait("Tier", "Install")]
public class InventoryPerf460Tests
{
    private readonly ITestOutputHelper _out;
    public InventoryPerf460Tests(ITestOutputHelper o) => _out = o;

    private static readonly int BodyId = StockBodyConfigGenerator.GetBodyId("Kerbin");
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    /// <summary>A pod with <paramref name="containers"/> cargo containers stacked below it (each holds one repair kit when it launches).</summary>
    private static string ManyContainersCraft(int containers)
    {
        var sb = new StringBuilder("ship = many containers\nversion = Periapsis 0.1\ntype = VAB\nrot = 0,0,0,1\n");
        for (var i = 0; i <= containers; i++)
        {
            var name = i == 0 ? "mk1pod_v2_0" : "cargoContainer_" + i;
            sb.Append("PART\n{\n\tpart = ").Append(name).Append("\n\tpos = 0,").Append((-i * 0.5).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(",0\n\trot = 0,0,0,1\n\tistg = -1\n\tdstg = 0\n\tsqor = -1\n");
            if (i < containers)
            {
                var next = "cargoContainer_" + (i + 1);
                sb.Append("\tlink = ").Append(next).Append("\n\tattN = bottom,").Append(next).Append('\n');
            }
            if (i > 0)
                sb.Append("\tattN = top,").Append(i == 1 ? "mk1pod_v2_0" : "cargoContainer_" + (i - 1)).Append('\n');
            if (i > 0)
                sb.Append("\tMODULE\n\t{\n\t\tname = ModuleInventoryPart\n\t\tSTOREDPARTS\n\t\t{\n\t\t\tSTOREDPART\n\t\t\t{\n\t\t\t\tslotIndex = 0\n\t\t\t\tpartName = evaRepairKit\n\t\t\t\tquantity = 2\n\t\t\t\tstackCapacity = 4\n\t\t\t}\n\t\t}\n\t}\n");
            sb.Append("}\n");
        }
        return sb.ToString();
    }

    private sealed class Rig : IDisposable
    {
        public DemoFreePlaySession Session = null!;
        public string Name = "";
        public string Dir = "";
        public void Dispose() { if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true); }
    }

    private static Rig Launch(string root, string craftText = "", string? craftPath = null)
    {
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var rig = new Rig { Dir = Path.Combine(TestTemp.Root, "periapsis-460-" + Guid.NewGuid().ToString("N")) };
        Directory.CreateDirectory(rig.Dir);
        if (craftPath is null)
        {
            craftPath = Path.Combine(rig.Dir, "many.craft");
            File.WriteAllText(craftPath, craftText);
        }
        var s = DemoFreePlaySession.Create(
            bodyId: BodyId, bodiesConfigText: bodiesText, spawnOnPad: false, externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")), dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        s.TechParts = catalogue;
        rig.Session = s;
        var body = s.World.Bodies.First(b => b.Id == BodyId);
        var position = new Vec3(body.EquatorialRadius!.Value + 5000.0, 0, 0); // high enough that nothing lands during a reading
        s.SetPrimaryPhysics(new PhysicsState(BodyId, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), s.UniversalTime, s.PrimaryInventory?.TotalMassKg ?? 800));
        rig.Name = s.PrimaryCrew.Values.SelectMany(c => c).First();
        s.EvaStartsOnLadder = false;
        return rig;
    }

    [InstallFact]
    public void A_craft_without_inventory_content_adds_no_state_and_a_step_leaves_the_inventory_states_untouched()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var plain = Launch(root, ManyContainersCraft(0));
        Assert.Null(plain.Session.World.Vessels[P].InventoryStates);
        for (var i = 0; i < 100; i++)
            plain.Session.Step(0.02);
        Assert.Null(plain.Session.World.Vessels[P].InventoryStates);

        using var full = Launch(root, ManyContainersCraft(40));
        var before = full.Session.World.Vessels[P].InventoryStates;
        Assert.NotNull(before);
        Assert.Equal(40, before!.Count);
        for (var i = 0; i < 100; i++)
            full.Session.Step(0.02);
        Assert.Same(before, full.Session.World.Vessels[P].InventoryStates); // 100 steps rewrote nothing
    }

    [InstallFact]
    public void Stored_items_do_not_change_the_flight_of_a_craft_and_a_save_mid_outing_returns_every_container_and_the_persons_slots()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var full = Launch(root, ManyContainersCraft(12));
        using var bare = Launch(root, ManyContainersCraft(12));
        bare.Session.World.SetInventoryStates(P, null);
        for (var i = 0; i < 150; i++) { full.Session.Step(0.02); bare.Session.Step(0.02); }
        // The stored mass is not counted (owner observation 3 is still [H]), so the two flights are the same one.
        Assert.True(full.Session.TryPrimaryPhys(out var a, out _));
        Assert.True(bare.Session.TryPrimaryPhys(out var b, out _));
        Assert.True((a.Position - b.Position).Magnitude < 1e-9 && (a.Velocity - b.Velocity).Magnitude < 1e-9, $"{a.Position} vs {b.Position}");

        // Resume mid-outing: the person is outside with the pod and its 12 containers beside them; a save and a load return all of it.
        var s = full.Session;
        Assert.Null(s.GoEva(full.Name));
        for (var i = 0; i < 10; i++)
            s.Step(0.02);
        var loaded = Periapsis.Sim.World.World.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        Assert.Equal(s.World.Vessels.Count, loaded.Vessels.Count);
        for (var v = 0; v < s.World.Vessels.Count; v++)
        {
            var was = s.World.Vessels[v].InventoryStates;
            var now = loaded.Vessels[v].InventoryStates;
            Assert.Equal(was?.Count ?? 0, now?.Count ?? 0);
            if (was is null)
                continue;
            foreach (var (part, text) in was)
                Assert.Equal(Periapsis.Sim.Inventory.InventoryStateCodec.ReadModule(text)!.Stored.Select(i => (i.PartName, i.Quantity)),
                    Periapsis.Sim.Inventory.InventoryStateCodec.ReadModule(now![part])!.Stored.Select(i => (i.PartName, i.Quantity)));
        }
        Assert.Contains(s.World.Vessels, v => v.Kind == VesselKind.Eva && v.InventoryStates is { Count: 1 });
        Assert.Equal(12, s.World.Vessels.Where(v => v.Kind == VesselKind.Craft).Sum(v => v.InventoryStates?.Count ?? 0));
    }

    [InstallFact]
    public void The_persons_item_answers_follow_a_change_through_the_cache()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        using var rig = Launch(root, ManyContainersCraft(1));
        var s = rig.Session;
        Assert.Null(s.GoEva(rig.Name));
        var person = s.World.Vessels[P].AssemblyParts![0].PartInstanceId;
        Assert.True(s.EvaHasItem(DemoFreePlaySession.EvaJetpackItem));
        Assert.Equal(1, s.CarriedCount(DemoFreePlaySession.EvaJetpackItem)); // answered and cached
        Assert.Equal(0, s.CarriedCount(DemoFreePlaySession.EvaRepairKitItem));
        var holder = EditorInventory.Open(s.PartDefinitionByName(DemoFreePlaySession.EvaPartName)!, s.World.Vessels[P].InventoryStates![person], s.ItemCatalogue!)!;
        for (var i = 0; i < holder.Items.SlotCount; i++)
            holder.Items.TryRemove(i, holder.Items[i]?.Quantity ?? 0, out _);
        s.World.SetInventoryStates(P, new Dictionary<string, string> { [person] = holder.ToText() }); // the slots emptied: a new text
        Assert.False(s.EvaHasItem(DemoFreePlaySession.EvaJetpackItem));
        Assert.Equal(0, s.CarriedCount(DemoFreePlaySession.EvaJetpackItem));
    }

    // Plan 2218: the two cost printers (per step and per refresh, 120 containers and the 600-part craft) asserted nothing and are gone; measure with the harness.
}
