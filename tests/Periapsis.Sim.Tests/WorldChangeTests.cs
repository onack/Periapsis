// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2119 (slice 4): what a mod did to the world (KIS drops an item, moves a part lying on the ground, takes it into an inventory) reaches the sim as an
/// <see cref="ExternalWorldChange"/> the session carries out and answers; a change the sim cannot make is refused with a reason. The provider here is a recording
/// stand-in that hands out the changes; the stand-in world of the real provider is checked in the harness (<c>-mods-kis-gui</c>).
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class WorldChangeTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    // The suit's helmet limits are the install's KerbalEVA module values (the helmet tests ask the air).
    private const string KerbalPart = "\nPART\n{\n    name = kerbalEVA\n    mass = 0.1\n    MODULE\n    {\n        name = KerbalEVA\n"
        + "        walkSpeed = 0.8\n        strafeSpeed = 0.5\n        runSpeed = 2.2\n        helmetOffMinSafePressureAtm = 0.177\n        helmetOffMinSafeTempK = 223.0\n        helmetOffMaxSafeTempK = 333.0\n"
        + "        helmetOffMinSafePressureAtmMargin = 0.038\n        helmetOffMinSafeTempKMargin = 10.0\n        helmetOffMaxSafeTempKMargin = 10.0\n    }\n}\n";

    private const string ItemPart = "\nPART\n{\n    name = kisItem\n    mass = 0.05\n}\n";

    // The config names a part with an underscore (KAS_JS1); the running game's scene names it with a dot (KAS.JS1), which is the name a mod passes.
    private const string UnderscoredPart = "\nPART\n{\n    name = kis_item2\n    mass = 0.05\n}\n";

    private const string StackPart =
        "\nPART\n{\n    name = kisStack\n    mass = 0.05\n    node_stack_top = 0.0, 0.2, 0.0, 0.0, 1.0, 0.0, 1\n    node_stack_bottom = 0.0, -0.2, 0.0, 0.0, -1.0, 0.0, 1\n}\n";

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private sealed class Person
    {
        public DemoFreePlaySession Session { get; init; } = null!;

        public Provider Provider { get; init; } = null!;

        public string VesselKey { get; init; } = "";

        public string PartId { get; init; } = "";
    }

    /// <summary>A person outside on the ground, the provider stepping their vessel, and a name for what the provider hands out.</summary>
    private static Person PersonOutside()
    {
        var s = EvaSessionTests.CreatePodOnTheGround(extraParts: KerbalPart + ItemPart + StackPart + UnderscoredPart);
        var name = s.PrimaryCrew.Values.Single().Single();
        var provider = new Provider();
        ExternalModules.Provider = provider;
        Assert.Null(s.GoEva(name));
        Run(s, 0.5);
        var view = provider.LastViews.Single(v => v.Eva is not null);
        return new Person { Session = s, Provider = provider, VesselKey = view.VesselKey, PartId = view.Parts.Single().PartId };
    }

    private static (Vec3 Position, int Index) ItemOf(DemoFreePlaySession s, string key)
    {
        var index = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Pid == key || "#" + i == key);
        return (s.World.RelativeStateNow(index)!.Value.Position, index);
    }

    [Fact]
    public void A_dropped_part_becomes_a_vessel_of_the_sim_beside_the_person_and_the_provider_is_told_its_key()
    {
        var p = PersonOutside();
        var before = p.Session.World.Vessels.Count;
        p.Provider.Changes.Add(new ExternalPartDropped("c1", "kisItem", p.VesselKey, p.PartId, (0.0, 0.6, 0.0), null));
        Run(p.Session, 0.1);

        var answer = Assert.Single(p.Provider.Confirmed);
        Assert.Equal("c1", answer.Key);
        Assert.Null(answer.Refusal);
        Assert.NotNull(answer.VesselKey);
        Assert.Equal(before + 1, p.Session.World.Vessels.Count);
        Assert.True(p.Session.TryPrimaryPhys(out var person, out _));
        var (at, index) = ItemOf(p.Session, answer.VesselKey!);
        Assert.Equal("kisItem", p.Session.World.Vessels[index].AssemblyParts!.Single().PartName);
        // The item is beside the person, about the offset away (the ground may lift it by its own clearance).
        Assert.InRange((at - person.Position).Magnitude, 0.3, 2.0);
    }

    [Fact]
    public void A_dropped_part_the_sim_has_no_definition_of_is_refused_with_a_reason_and_makes_no_vessel()
    {
        var p = PersonOutside();
        var before = p.Session.World.Vessels.Count;
        p.Provider.Changes.Add(new ExternalPartDropped("c2", "noSuchPart", p.VesselKey, p.PartId, (0.0, 0.6, 0.0), null));
        Run(p.Session, 0.1);

        var answer = Assert.Single(p.Provider.Confirmed);
        Assert.Null(answer.VesselKey);
        Assert.Contains("noSuchPart", answer.Refusal);
        Assert.Equal(before, p.Session.World.Vessels.Count);
    }

    [Fact]
    public void A_dropped_part_from_a_vessel_that_is_gone_is_refused()
    {
        var p = PersonOutside();
        p.Provider.Changes.Add(new ExternalPartDropped("c3", "kisItem", "#nobody", p.PartId, (0.0, 0.6, 0.0), null));
        Run(p.Session, 0.1);
        Assert.Contains("gone", Assert.Single(p.Provider.Confirmed).Refusal);
    }

    [Fact]
    public void A_part_put_down_somewhere_else_moves_its_vessel_there_and_it_keeps_the_persons_velocity()
    {
        var p = PersonOutside();
        p.Provider.Changes.Add(new ExternalPartDropped("c4", "kisItem", p.VesselKey, p.PartId, (0.0, 0.6, 0.0), null));
        Run(p.Session, 0.1);
        var key = p.Provider.Confirmed.Single().VesselKey!;
        p.Provider.Confirmed.Clear();

        // Two metres to the side of the person, the provider's world has the person at the origin and swaps the second and third axes: the person's up is +X
        // here, so +Y in the sim's frame is +Z in the provider's.
        p.Provider.Changes.Add(new ExternalVesselPlaced("c5", key, (0.0, 2.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.02);

        var answer = Assert.Single(p.Provider.Confirmed);
        Assert.Null(answer.Refusal);
        Assert.Equal(key, answer.VesselKey);
        Assert.True(p.Session.TryPrimaryPhys(out var person, out _));
        var (at, _) = ItemOf(p.Session, key);
        var along = at - person.Position;
        // Horizontally (the person's up is +X inertial) the item is 2 m away along inertial Z (the provider's +Y).
        Assert.InRange(System.Math.Sqrt(along.Y * along.Y + along.Z * along.Z), 1.8, 2.3);
        Assert.InRange(along.Z, 1.8, 2.3);
    }

    /// <summary>
    /// KIS's attach of a carried base (a base with a part joined to it is a vessel of two parts) puts the whole vessel down where its pointer is. The move was refused for
    /// any vessel of several parts, so the base snapped back to where it lay and not where the pointer was. It must go to where the mod put its frame, as the provider
    /// shows the vessel after (the provider's frame of a vessel is its assembly origin, shifted by the two centres of mass).
    /// </summary>
    [Fact]
    public void A_vessel_of_several_parts_a_mod_put_down_goes_where_the_mod_put_its_frame()
    {
        var p = PersonOutside();
        var pod = PodOf(p);
        p.Provider.Changes.Add(new ExternalPartAttached("a1", "kisItem", null, pod.Key, pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);
        Assert.Equal(2, p.Session.World.Vessels[PodOf(p).Index].AssemblyParts!.Count);
        p.Provider.Confirmed.Clear();

        // Three metres from the person along the provider's +Z (the person's up is +X there), a metre up so the ground does not lift it.
        p.Provider.Changes.Add(new ExternalVesselPlaced("m1", pod.Key, (1.0, 0.0, 3.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.04);

        var answer = Assert.Single(p.Provider.Confirmed);
        Assert.Null(answer.Refusal);
        var person = p.Provider.LastViews.Single(v => v.Eva is not null);
        // The provider's frame of the vessel, as the mirror sets it (NativeModuleProvider): the vessel's state against the controlled vessel's, plus the controlled vessel's
        // centre of mass and minus the vessel's own, each turned to the world; the world has its second and third axes swapped. (The provider is shown only the controlled
        // vessel, so the other's side is read from the sim.)
        static (double X, double Y, double Z) ToProviderWorld((double X, double Y, double Z) v) => (v.X, v.Z, v.Y);
        var index = PodOf(p).Index;
        var entry = p.Session.World.Vessels[index];
        Assert.Equal(2, entry.AssemblyParts!.Count);
        var state = p.Session.World.RelativeStateNow(index)!.Value.Position;
        var massSum = entry.AssemblyParts.Sum(x => x.MassKg ?? 0.0);
        var com = entry.AssemblyParts.Aggregate(Vec3.Zero, (sum, x) => sum + x.LocalPose.Position * (x.MassKg ?? 0.0)) * (1.0 / massSum);
        var own = entry.Attitude!.Value.Rotate(Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(com));
        var a = person.AssemblyToInertial(person.PartsCentreOfMassAssembly!.Value);
        var frame = ToProviderWorld((state.X - person.BodyRelativePosition.X + a.X - own.X, state.Y - person.BodyRelativePosition.Y + a.Y - own.Y, state.Z - person.BodyRelativePosition.Z + a.Z - own.Z));
        // Across the person's up (the provider's Y and Z) the frame is where the mod put it; the ground may only lift it.
        Assert.True(System.Math.Abs(frame.Y) < 0.05 && System.Math.Abs(frame.Z - 3.0) < 0.05, $"the frame is at ({frame.X:0.000}, {frame.Y:0.000}, {frame.Z:0.000}) and the mod put it at (1, 0, 3)");
        Assert.InRange(frame.X, 0.95, 3.0);
    }

    [Fact]
    public void Moving_the_controlled_vessel_or_one_that_is_gone_is_refused()
    {
        var p = PersonOutside();
        p.Provider.Changes.Add(new ExternalVesselPlaced("c6", p.VesselKey, (0.0, 2.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        p.Provider.Changes.Add(new ExternalVesselPlaced("c7", "#nobody", (0.0, 2.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.02);
        Assert.Equal(2, p.Provider.Confirmed.Count);
        Assert.All(p.Provider.Confirmed, a => Assert.NotNull(a.Refusal));
    }

    [Fact]
    public void A_part_taken_into_an_inventory_takes_its_vessel_out_of_the_sim_and_one_on_a_craft_is_refused()
    {
        var p = PersonOutside();
        p.Provider.Changes.Add(new ExternalPartDropped("c8", "kisItem", p.VesselKey, p.PartId, (0.0, 0.6, 0.0), null));
        Run(p.Session, 0.1);
        var key = p.Provider.Confirmed.Single().VesselKey!;
        var partId = p.Session.World.Vessels.SelectMany(v => v.AssemblyParts ?? Array.Empty<Periapsis.Sim.Craft.CraftAssemblyPart>())
            .Select(a => a.PartInstanceId).Single(id => id.StartsWith("kisItem_dropped_", StringComparison.Ordinal));
        var withItem = p.Session.World.Vessels.Count;
        p.Provider.Confirmed.Clear();

        p.Provider.Changes.Add(new ExternalPartConsumed("c9", key, partId));
        p.Provider.Changes.Add(new ExternalPartConsumed("c10", p.VesselKey, p.PartId)); // the person's own part is not a part lying on the ground
        Run(p.Session, 0.02);

        var taken = p.Provider.Confirmed.Single(a => a.Key == "c9");
        Assert.Null(taken.Refusal);
        Assert.Equal(withItem - 1, p.Session.World.Vessels.Count);
        Assert.True(p.Session.VesselIndexOfPart(partId) < 0);
        Assert.NotNull(p.Provider.Confirmed.Single(a => a.Key == "c10").Refusal);
    }

    /// <summary>The craft the person left (the pod): its index in the world, the key the provider names it by and its one part.</summary>
    private static (int Index, string Key, string PartId) PodOf(Person p)
    {
        var index = Enumerable.Range(0, p.Session.World.Vessels.Count).First(i => p.Session.World.Vessels[i].Kind == VesselKind.Craft);
        var entry = p.Session.World.Vessels[index];
        return (index, entry.Pid is { Length: > 0 } pid ? pid : "#" + index, entry.AssemblyParts![0].PartInstanceId);
    }

    private static Periapsis.Sim.Craft.CraftAssemblyPart PartOf(DemoFreePlaySession s, string partId) =>
        s.World.Vessels.SelectMany(v => v.AssemblyParts ?? Array.Empty<Periapsis.Sim.Craft.CraftAssemblyPart>()).Single(a => a.PartInstanceId == partId);

    [Fact]
    public void A_part_a_mod_put_on_a_crafts_surface_joins_the_craft_where_the_mod_put_it_and_adds_its_mass()
    {
        var p = PersonOutside();
        var pod = PodOf(p);
        var massBefore = p.Session.World.Vessels[pod.Index].Inventory!.TotalMassKg;
        var vessels = p.Session.World.Vessels.Count;
        // 0.4 m beside the pod's part, turned a quarter turn about the part's own up.
        var turn = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2);
        p.Provider.Changes.Add(new ExternalPartAttached("a1", "kisItem", null, pod.Key, pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (turn.X, turn.Y, turn.Z, turn.W)));
        Run(p.Session, 0.1);

        var answer = Assert.Single(p.Provider.Confirmed);
        Assert.Null(answer.Refusal);
        Assert.Equal(pod.Key, answer.VesselKey);
        Assert.Equal(vessels, p.Session.World.Vessels.Count);
        var parts = p.Session.World.Vessels[PodOf(p).Index].AssemblyParts!;
        Assert.Equal(2, parts.Count);
        var added = parts[1];
        Assert.Equal("kisItem", added.PartName);
        Assert.Equal(pod.PartId, added.ParentInstanceId);
        Assert.True(added.AttachLinks!.Single().IsSurface);
        var root = PartOf(p.Session, pod.PartId);
        Assert.True((added.LocalPose.Position - (root.LocalPose.Position + new Vec3(0.4, 0, 0))).Magnitude < 1e-9);
        Assert.True((added.LocalPose.Rotation.Rotate(Vec3.UnitX) - (root.LocalPose.Rotation * turn).Rotate(Vec3.UnitX)).Magnitude < 1e-9);
        Assert.Equal(massBefore + 50.0, p.Session.World.Vessels[PodOf(p).Index].Inventory!.TotalMassKg, 3);
    }

    [Fact]
    public void A_part_a_mod_stacked_on_a_node_links_both_ways_and_a_node_that_is_taken_or_missing_is_refused()
    {
        var p = PersonOutside();
        var pod = PodOf(p);
        // A first part on the surface (its stack nodes are free), then a second on its bottom node by the id a mod names a node with (no node_stack_ prefix).
        p.Provider.Changes.Add(new ExternalPartAttached("s1", "kisStack", null, pod.Key, pod.PartId, "", "srfAttach", true, (0.5, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);
        var first = p.Session.World.Vessels[PodOf(p).Index].AssemblyParts![1];
        p.Provider.Confirmed.Clear();

        p.Provider.Changes.Add(new ExternalPartAttached("s2", "kisStack", null, pod.Key, first.PartInstanceId, "bottom", "top", false, (0.0, -0.4, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);
        Assert.Null(Assert.Single(p.Provider.Confirmed).Refusal);
        var parts = p.Session.World.Vessels[PodOf(p).Index].AssemblyParts!;
        Assert.Equal(3, parts.Count);
        var second = parts[2];
        Assert.Equal(first.PartInstanceId, second.ParentInstanceId);
        Assert.Equal("node_stack_top", second.AttachLinks!.Single().NodeKey);
        Assert.False(second.AttachLinks!.Single().IsSurface);
        // The parent holds the child on the node the mod named.
        Assert.Contains(PartOf(p.Session, first.PartInstanceId).AttachLinks!, l => l.NodeKey == "node_stack_bottom" && l.OtherInstanceId == second.PartInstanceId);
        p.Provider.Confirmed.Clear();

        // The same node again: taken. A node the part does not have: missing.
        p.Provider.Changes.Add(new ExternalPartAttached("s3", "kisStack", null, pod.Key, first.PartInstanceId, "bottom", "top", false, (0.0, -0.4, 0.0), (0.0, 0.0, 0.0, 1.0)));
        p.Provider.Changes.Add(new ExternalPartAttached("s4", "kisStack", null, pod.Key, first.PartInstanceId, "side", "top", false, (0.0, -0.4, 0.0), (0.0, 0.0, 0.0, 1.0)));
        p.Provider.Changes.Add(new ExternalPartAttached("s5", "kisStack", null, pod.Key, first.PartInstanceId, "top", "front", false, (0.0, 0.4, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);
        Assert.Contains("already holds", p.Provider.Confirmed.Single(a => a.Key == "s3").Refusal);
        Assert.Contains("no node side", p.Provider.Confirmed.Single(a => a.Key == "s4").Refusal);
        Assert.Contains("no node front", p.Provider.Confirmed.Single(a => a.Key == "s5").Refusal);
        Assert.Equal(3, p.Session.World.Vessels[PodOf(p).Index].AssemblyParts!.Count);
    }

    [Fact]
    public void A_part_that_lay_free_joins_the_craft_and_its_own_vessel_goes()
    {
        var p = PersonOutside();
        var pod = PodOf(p);
        p.Provider.Changes.Add(new ExternalPartDropped("f1", "kisItem", p.VesselKey, p.PartId, (0.0, 0.6, 0.0), null));
        Run(p.Session, 0.1);
        var freeKey = p.Provider.Confirmed.Single().VesselKey!;
        var withItem = p.Session.World.Vessels.Count;
        p.Provider.Confirmed.Clear();

        p.Provider.Changes.Add(new ExternalPartAttached("f2", "kisItem", freeKey, pod.Key, pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);

        var answer = Assert.Single(p.Provider.Confirmed);
        Assert.Null(answer.Refusal);
        Assert.Equal(pod.Key, answer.VesselKey);
        Assert.Equal(withItem - 1, p.Session.World.Vessels.Count);
        var parts = p.Session.World.Vessels[PodOf(p).Index].AssemblyParts!;
        Assert.Equal(2, parts.Count);
        Assert.Equal("kisItem", parts[1].PartName);
        Assert.DoesNotContain(p.Session.World.Vessels.SelectMany(v => v.AssemblyParts ?? Array.Empty<Periapsis.Sim.Craft.CraftAssemblyPart>()), a => a.PartInstanceId.StartsWith("kisItem_dropped_", StringComparison.Ordinal));
    }

    [Fact]
    public void A_free_part_a_mod_names_with_a_dot_where_its_config_has_an_underscore_still_joins_the_craft()
    {
        // The owner's KAS_JS1 put on a base with KIS: the mod says KAS.JS1, the craft and the catalogue say KAS_JS1. The sim refused it ("only a single free part is joined")
        // and the mod's own scene kept the part coupled: the part sat on the ground beside the base, which the game then drew inside it.
        var p = PersonOutside();
        var pod = PodOf(p);
        p.Provider.Changes.Add(new ExternalPartDropped("d1", "kis_item2", p.VesselKey, p.PartId, (0.0, 0.6, 0.0), null));
        Run(p.Session, 0.1);
        var freeKey = p.Provider.Confirmed.Single().VesselKey!;
        var withItem = p.Session.World.Vessels.Count;
        p.Provider.Confirmed.Clear();

        // Negative control: a name that is no part, dotted or not, is still refused and the free part stays where it lay.
        p.Provider.Changes.Add(new ExternalPartAttached("d2", "kis.nothing", freeKey, pod.Key, pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);
        Assert.NotNull(Assert.Single(p.Provider.Confirmed).Refusal);
        Assert.Equal(withItem, p.Session.World.Vessels.Count);
        p.Provider.Confirmed.Clear();

        p.Provider.Changes.Add(new ExternalPartAttached("d3", "kis.item2", freeKey, pod.Key, pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);

        var answer = Assert.Single(p.Provider.Confirmed);
        Assert.Null(answer.Refusal);
        Assert.Equal(pod.Key, answer.VesselKey);
        Assert.Equal(withItem - 1, p.Session.World.Vessels.Count);
        var parts = p.Session.World.Vessels[PodOf(p).Index].AssemblyParts!;
        Assert.Equal(2, parts.Count);
        Assert.Equal("kis_item2", parts[1].PartName);
        Assert.Equal(pod.PartId, parts[1].ParentInstanceId);
    }

    [Fact]
    public void An_attach_to_a_target_that_is_not_another_craft_or_a_part_that_is_not_there_is_refused_and_changes_nothing()
    {
        var p = PersonOutside();
        var pod = PodOf(p);
        var vessels = p.Session.World.Vessels.Count;
        p.Provider.Changes.Add(new ExternalPartAttached("r1", "kisItem", null, p.VesselKey, p.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        p.Provider.Changes.Add(new ExternalPartAttached("r2", "kisItem", null, pod.Key, "noSuchPart", "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        p.Provider.Changes.Add(new ExternalPartAttached("r3", "noSuchItem", null, pod.Key, pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        p.Provider.Changes.Add(new ExternalPartAttached("r4", "kisItem", null, "#nobody", pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        p.Provider.Changes.Add(new ExternalPartAttached("r5", "kisItem", "#nobody", pod.Key, pod.PartId, "", "srfAttach", true, (0.4, 0.0, 0.0), (0.0, 0.0, 0.0, 1.0)));
        Run(p.Session, 0.1);

        Assert.Equal(5, p.Provider.Confirmed.Count);
        Assert.All(p.Provider.Confirmed, a => Assert.NotNull(a.Refusal));
        Assert.Contains("not another craft", p.Provider.Confirmed.Single(a => a.Key == "r1").Refusal);
        Assert.Equal(vessels, p.Session.World.Vessels.Count);
        Assert.Single(p.Session.World.Vessels[PodOf(p).Index].AssemblyParts!);
    }

    [Fact]
    public void What_a_mods_backpack_holds_is_part_of_the_persons_mass_and_goes_with_it()
    {
        var p = PersonOutside();
        var bare = p.Session.PrimaryInventory!.TotalMassKg;

        p.Provider.Carried = 12.5;
        Run(p.Session, 0.1);
        Assert.Equal(bare + 12.5, p.Session.PrimaryInventory!.TotalMassKg, 6);

        p.Provider.Carried = 4.0;
        Run(p.Session, 0.1);
        Assert.Equal(bare + 4.0, p.Session.PrimaryInventory!.TotalMassKg, 6);

        p.Provider.Carried = 0.0;
        Run(p.Session, 0.1);
        Assert.Equal(bare, p.Session.PrimaryInventory!.TotalMassKg, 6);
    }

    [Fact]
    public void The_providers_turn_of_a_vessel_becomes_the_attitude_that_shows_the_same_forward_and_up_in_its_world()
    {
        foreach (var (ax, ay, az, angle) in new[] { (1.0, 0.0, 0.0, 0.7), (0.0, 1.0, 0.0, 2.3), (0.3, -0.5, 0.8, 1.1), (0.0, 0.0, 1.0, 3.0), (-0.6, 0.2, 0.1, 0.05) })
        {
            var axis = new Vec3(ax, ay, az).Normalized;
            var turn = Quat.FromAxisAngle(axis, angle);
            var attitude = ExternalWorldFrame.AttitudeFromWorldRotation((turn.X, turn.Y, turn.Z, turn.W));
            var (forward, up) = ExternalWorldFrame.WorldAxesOf(attitude);
            var wantForward = turn.Rotate(new Vec3(0, 0, 1));
            var wantUp = turn.Rotate(new Vec3(0, 1, 0));
            Assert.True((forward - wantForward).Magnitude < 1e-9, $"forward for {axis} at {angle}");
            Assert.True((up - wantUp).Magnitude < 1e-9, $"up for {axis} at {angle}");
        }
    }

    [Fact]
    public void A_mods_helmet_toggle_takes_the_persons_helmet_off_in_breathable_air_and_puts_it_back()
    {
        var p = PersonOutside();
        p.Session.SetEvaAirOverride(1.0, 288.0);
        Assert.True(p.Session.EvaHelmetOn);
        p.Provider.Changes.Add(new ExternalHelmetChanged("h1", p.VesselKey, false));
        Run(p.Session, 0.1);
        Assert.Null(Assert.Single(p.Provider.Confirmed).Refusal);
        Assert.False(p.Session.EvaHelmetOn);
        Assert.False(p.Session.CrewMotionOf(DemoFreePlaySession.PrimaryVesselIndex).HelmetOn); // what the head draws

        p.Provider.Changes.Add(new ExternalHelmetChanged("h2", p.VesselKey, true));
        Run(p.Session, 0.1);
        Assert.Null(p.Provider.Confirmed.Last().Refusal);
        Assert.True(p.Session.EvaHelmetOn);
    }

    [Fact]
    public void A_mods_helmet_toggle_is_refused_where_there_is_no_air_and_the_helmet_stays_on()
    {
        var p = PersonOutside();
        p.Session.SetEvaAirOverride(0.0, null);
        p.Provider.Changes.Add(new ExternalHelmetChanged("h1", p.VesselKey, false));
        Run(p.Session, 0.1);
        Assert.Equal("no air", Assert.Single(p.Provider.Confirmed).Refusal);
        Assert.True(p.Session.EvaHelmetOn);
    }

    [Fact]
    public void A_position_of_the_providers_world_is_the_inertial_one_with_two_axes_swapped()
    {
        var inertial = ExternalWorldFrame.ToInertial((1.0, 2.0, 3.0));
        Assert.Equal((1.0, 3.0, 2.0), (inertial.X, inertial.Y, inertial.Z));
    }

    private sealed class Provider : IExternalModuleProvider
    {
        public List<ExternalWorldChange> Changes { get; } = new();

        public List<(string Key, string? VesselKey, string? Refusal)> Confirmed { get; } = new();

        public IReadOnlyList<ExternalVesselState> LastViews { get; private set; } = Array.Empty<ExternalVesselState>();

        public IExternalPart? CreatePart(ExternalPartRequest request) =>
            request.Definition.Name == "kerbalEVA" ? new FakePart() : null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) => LastViews = vessels.ToList();

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;

        public IReadOnlyList<ExternalWorldChange> TakeWorldChanges()
        {
            var taken = Changes.ToList();
            Changes.Clear();
            return taken;
        }

        public void ConfirmWorldChange(string provisionalKey, string? vesselKey, string? refusal) => Confirmed.Add((provisionalKey, vesselKey, refusal));

        /// <summary>What the stand-in backpack of every person weighs, kilograms.</summary>
        public double Carried { get; set; }

        public double CarriedMassKg(string vesselKey) => Carried;
    }

    private sealed class FakePart : IExternalPart
    {
        public void Dispose()
        {
        }

        public bool OwnsExperiment(int module) => false;

        public int ExperimentCount => 0;

        public string? Run(int module) => null;

        public string? Reset(int module) => null;

        public IReadOnlyList<ExternalScienceResult> Held(int module) => Array.Empty<ExternalScienceResult>();

        public void Discard(int module, string subjectId)
        {
        }

        public bool Deployed(int module) => false;

        public string SaveState() => "";

        public IReadOnlyList<ExternalControl> Events(bool controlled) => Array.Empty<ExternalControl>();

        public IReadOnlyList<ExternalControl> Actions() => Array.Empty<ExternalControl>();

        public string? Invoke(string id, bool activate = true) => null;

        public bool ReplacesPortControls => false;

        public bool SuppliesModule(string moduleName) => false;

        public IReadOnlyList<ExternalResourceChange> TakeResourceChanges() => Array.Empty<ExternalResourceChange>();

        public IReadOnlyList<(string Label, string Value)> Readouts(bool controlled) => Array.Empty<(string, string)>();
    }
}
