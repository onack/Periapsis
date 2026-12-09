// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1959: a kerbal on EVA (the <c>kerbalEVA</c> part) gets the module KIS adds to it at load, <c>ModuleKISInventory</c>, although its config names
/// none; the provider then writes <c>invType</c> = 2 on that module before it starts. These are the rules that pick the kerbal, without a KIS install.
/// The KIS-backed check is <c>Kis_kerbal_stand_in_has_an_inventory_of_type_2_without_exceptions</c>.
/// </summary>
[Collection("NativeWorld")]
public sealed class KerbalStandInTests
{
    private static PartDefinition Kerbal() => PartDefinition.Parse("PART\n{\n    name = kerbalEVA\n    mass = 0.1\n}");

    private static PartDefinition Pod() => PartDefinition.Parse("PART\n{\n    name = mk1pod\n    mass = 1\n}");

    private static Type? KisLoaded(string name) => name == "ModuleKISInventory" ? typeof(KerbalStandInTests) : null;

    [Fact]
    public void A_kerbal_gets_the_inventory_module_node_when_kis_is_loaded()
    {
        var nodes = NativeModuleProvider.KerbalExtraModules(Kerbal(), KisLoaded);
        Assert.Single(nodes);
        Assert.Equal("MODULE", nodes[0].Name);
        Assert.Equal("ModuleKISInventory", nodes[0].GetValues("name")[0]);
    }

    [Fact]
    public void Without_kis_a_kerbal_gets_no_extra_module()
    {
        Assert.Empty(NativeModuleProvider.KerbalExtraModules(Kerbal(), _ => null));
    }

    [Fact]
    public void Another_part_gets_no_extra_module_even_with_kis_loaded()
    {
        Assert.Empty(NativeModuleProvider.KerbalExtraModules(Pod(), KisLoaded));
        Assert.Null(NativeModuleProvider.KerbalBeforeStart(Pod()));
    }

    [Fact]
    public void A_kerbal_has_a_start_hook_for_the_inventory_write()
    {
        Assert.NotNull(NativeModuleProvider.KerbalBeforeStart(Kerbal()));
    }

    /// <summary>
    /// Plan 2227: a person outside weighs the original's 94 kg when its config names no mass (the inventory window reads the part's mass), a config mass is kept,
    /// and any other part with no mass weighs nothing.
    /// </summary>
    [Fact]
    public void A_person_outside_weighs_the_originals_mass_when_its_config_names_none()
    {
        var bare = PartDefinition.Parse("PART\n{\n    name = kerbalEVA\n}");
        Assert.Equal(NativeModuleProvider.KerbalEvaMassTonnes, NativeModuleProvider.PartMassTonnes(bare), 9);
        Assert.Equal(0.094, NativeModuleProvider.PartMassTonnes(bare), 9);
        Assert.Equal(0.1, NativeModuleProvider.PartMassTonnes(Kerbal()), 9);
        Assert.Equal(0.0, NativeModuleProvider.PartMassTonnes(PartDefinition.Parse("PART\n{\n    name = mk1strut\n}")), 9);
    }

    private static Type? BothKisModules(string name) => name is "ModuleKISInventory" or "ModuleKISPickup" ? typeof(KerbalStandInTests) : null;

    private static IReadOnlyList<Periapsis.Data.Config.ConfigPair>? Settings(string node) => node switch
    {
        "EvaInventory" => new[] { new Periapsis.Data.Config.ConfigPair("slotsX", "2"), new Periapsis.Data.Config.ConfigPair("slotsY", "4"), new Periapsis.Data.Config.ConfigPair("maxVolume", "110") },
        "EvaPickup" => new[] { new Periapsis.Data.Config.ConfigPair("maxDistance", "3"), new Periapsis.Data.Config.ConfigPair("grabMaxMass", "1"), new Periapsis.Data.Config.ConfigPair("allowPartAttach", "false") },
        _ => null,
    };

    [Fact]
    public void A_kerbal_gets_the_pickup_module_after_the_inventory_each_with_its_settings_node()
    {
        var nodes = NativeModuleProvider.KerbalExtraModules(Kerbal(), BothKisModules, Settings);
        Assert.Equal(new[] { "ModuleKISInventory", "ModuleKISPickup" }, nodes.Select(n => n.GetValues("name")[0]).ToArray());
        Assert.Equal("110", nodes[0].GetValues("maxVolume")[0]);
        Assert.Equal("2", nodes[0].GetValues("slotsX")[0]);
        Assert.Equal("3", nodes[1].GetValues("maxDistance")[0]);
        Assert.Equal("1", nodes[1].GetValues("grabMaxMass")[0]);
        Assert.Equal("false", nodes[1].GetValues("allowPartAttach")[0]);
    }

    [Fact]
    public void A_kerbal_without_the_pickup_class_gets_only_the_inventory_and_without_settings_the_class_defaults()
    {
        Assert.Single(NativeModuleProvider.KerbalExtraModules(Kerbal(), KisLoaded, Settings));
        var bare = NativeModuleProvider.KerbalExtraModules(Kerbal(), BothKisModules);
        Assert.Equal(2, bare.Count);
        Assert.Empty(bare[1].GetValues("maxDistance"));
    }

    [Fact]
    public void Kis_settings_nodes_are_read_from_the_settings_file_and_a_missing_file_or_node_is_null()
    {
        var folder = Path.Combine(CorpusCopy.RunRoot, "kis-settings-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(folder, "KIS"));
        File.WriteAllText(Path.Combine(folder, "KIS", "settings.cfg"),
            "KISConfig\n{\n\tname = KISConfig\n\tEvaInventory\n\t{\n\t\tslotsX = 2 // two columns\n\t\tmaxVolume = 110\n\t}\n\tEvaPickup\n\t{\n\t\tmaxDistance = 3\n\t}\n}\n");
        var inventory = NativeModuleProvider.KisSettingsNode(folder, "EvaInventory");
        Assert.NotNull(inventory);
        Assert.Equal("2", inventory!.Single(p => p.Key == "slotsX").Value.Trim());
        Assert.Equal("3", NativeModuleProvider.KisSettingsNode(folder, "EvaPickup")!.Single().Value.Trim());
        Assert.Null(NativeModuleProvider.KisSettingsNode(folder, "NoSuchNode"));
        Assert.Null(NativeModuleProvider.KisSettingsNode(Path.Combine(folder, "missing"), "EvaPickup"));
    }

    [Fact]
    public void A_person_gets_a_crew_record_with_the_trait_a_seat_and_the_vessels_eva_flag_before_any_module_starts()
    {
        var vessel = new UnityEngine.GameObject("kerbal-vessel").AddComponent<Vessel>();
        var part = new UnityEngine.GameObject("kerbalEVA").AddComponent<Part>();
        part.vessel = vessel;
        var eva = new Periapsis.Sim.World.ExternalEvaState("Jebediah Kerman", "Engineer", OnLadder: false, JetpackOn: true, Fuel: 5.0);
        NativeModuleProvider.ApplyEvaState(part, eva);
        var crew = Assert.Single(part.protoModuleCrew);
        Assert.Equal("Jebediah Kerman", crew.name);
        Assert.Equal("Engineer", crew.experienceTrait.Title);
        Assert.Equal(0, crew.seatIdx);
        Assert.Contains(crew.experienceTrait.Effects, e => e.ToString() == "Experience.Effects.RepairSkill");
        Assert.True(vessel.isEVA);
        Assert.Equal(VesselType.EVA, vessel.vesselType);
        // A second call with the same person keeps the record (KIS holds it); another trait makes a new one.
        NativeModuleProvider.ApplyEvaState(part, eva);
        Assert.Same(crew, Assert.Single(part.protoModuleCrew));
        NativeModuleProvider.ApplyEvaState(part, eva with { Trait = "Scientist" });
        Assert.Contains(Assert.Single(part.protoModuleCrew).experienceTrait.Effects, e => e.ToString() == "Experience.Effects.ScienceResetSkill");
    }

    [Fact]
    public void The_kerbal_stub_module_follows_the_persons_ladder_jetpack_and_propellant()
    {
        var part = new UnityEngine.GameObject("kerbalEVA").AddComponent<Part>();
        try
        {
            var module = (KerbalEVA)part.AddModule(typeof(KerbalEVA), "KerbalEVA");
            var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Pilot", OnLadder: true, JetpackOn: true, Fuel: 12.5);
            NativeModuleProvider.ApplyEvaState(part, eva);
            Assert.True(module.OnALadder);
            Assert.True(module.JetpackDeployed);
            Assert.Equal(12.5f, module.Fuel, 3);
            NativeModuleProvider.ApplyEvaState(part, eva with { OnLadder = false, JetpackOn = false });
            Assert.False(module.OnALadder);
            Assert.False(module.JetpackDeployed);
        }
        finally
        {
            // The module is registered with the engine's runtime: an object left alive is ticked by the next test's world.
            UnityEngine.Object.DestroyImmediate(part.gameObject);
        }
    }

    /// <summary>
    /// Plan 2119 (slice 7): a person's stand-in part has the bones the alias table of a mod's settings names (flat under the part, at their rest poses) and the
    /// helmet transform the stock module reports, once however many times the state is applied; the head's bone poses move them by name and skip a name it has none of.
    /// </summary>
    [Fact]
    public void A_kerbal_part_has_the_bones_and_the_helmet_transform_and_the_heads_poses_move_them()
    {
        var part = new UnityEngine.GameObject("kerbalEVA").AddComponent<Part>();
        try
        {
            var module = (KerbalEVA)part.AddModule(typeof(KerbalEVA), "KerbalEVA");
            var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0);
            NativeModuleProvider.ApplyEvaState(part, eva);
            NativeModuleProvider.ApplyEvaState(part, eva);
            foreach (var name in new[] { "bn_r_mid_a01", "bn_l_mid_a01", "bn_r_elbow_a01", "bn_l_elbow_a01", "bn_jetpack01", "bn_helmet01", "bn_upperJaw01" })
                Assert.NotNull(part.transform.Find(name));
            Assert.Equal(7, Enumerable.Range(0, part.transform.childCount).Count(i => part.transform.GetChild(i).name.StartsWith("bn_", StringComparison.Ordinal)));
            Assert.NotNull(module.helmetTransform);
            Assert.Equal(1, module.helmetTransform.childCount);
            Assert.Same(part.transform.Find("bn_helmet01"), module.helmetTransform.parent);

            var moved = NativeModuleProvider.ApplyBonePoses(part, new[]
            {
                new Periapsis.Sim.World.ExternalBonePose("bn_r_mid_a01", (0.5, 0.25, 0.75), (0.0, 0.7071067811865476, 0.0, 0.7071067811865476)),
                new Periapsis.Sim.World.ExternalBonePose("no_such_bone", (1.0, 1.0, 1.0), (0.0, 0.0, 0.0, 1.0)),
            });
            Assert.Equal(1, moved);
            var hand = part.transform.Find("bn_r_mid_a01");
            Assert.Equal(0.5f, hand.localPosition.x, 4);
            Assert.Equal(0.75f, hand.localPosition.z, 4);
            Assert.Equal(1f, (hand.localRotation * UnityEngine.Vector3.forward).x, 4);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(part.gameObject);
        }
    }

    [Fact]
    public void Finding_a_child_part_by_name_looks_at_the_children_and_below_only_when_asked()
    {
        var root = new UnityEngine.GameObject("root").AddComponent<Part>();
        var child = new UnityEngine.GameObject("child").AddComponent<Part>();
        var grandchild = new UnityEngine.GameObject("grand").AddComponent<Part>();
        child.name = "childPart";
        grandchild.name = "deepPart";
        root.children.Add(child);
        child.children.Add(grandchild);
        Assert.Same(child, root.FindChildPart("childPart"));
        Assert.Null(root.FindChildPart("deepPart"));
        Assert.Same(grandchild, root.FindChildPart("deepPart", true));
        Assert.Null(root.FindChildPart("nothing", true));
    }
}
