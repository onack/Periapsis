// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 753: a part with a ModuleDynamicNodes (the engine plates, the rotors) draws and offers only its chosen mount layout, from the install's own cfgs and models.</summary>
[Trait("Tier", "Install")]
public class DynamicNodes753Tests
{
    private readonly ITestOutputHelper _out;
    public DynamicNodes753Tests(ITestOutputHelper o) => _out = o;

    private static IReadOnlyList<PartDefinition>? Load(out string root)
    {
        root = KspCorpus.InstallRoot ?? "";
        if (root.Length == 0)
            return null;
        var parts = new List<PartDefinition>();
        foreach (var dir in new[] { "SquadExpansion/MakingHistory/Parts/Coupling", "SquadExpansion/Serenity/Parts/Robotics" })
        {
            var path = Path.Combine(root, "GameData", dir);
            if (!Directory.Exists(path))
                return null;
            parts.AddRange(InstallCache.PartCatalogueFrom(path).Catalogue.Parts);
        }
        var withSets = parts.Where(p => DynamicNodesData.ReadPart(p) is not null).ToList();
        DynamicNodesData.ResolvePoints(withSets, root);
        return withSets;
    }

    [InstallFact]
    public void Every_part_with_node_sets_offers_exactly_the_set_count_of_nodes_per_layout()
    {
        if (Load(out _) is not { } parts)
            return;
        _out.WriteLine("parts with ModuleDynamicNodes: " + parts.Count + " (" + string.Join(", ", parts.Select(p => p.Name)) + ")");
        Assert.Equal(13, parts.Count); // 5 engine plates, 6 rotors, 2 rotor engines
        foreach (var part in parts)
        {
            var entry = DynamicNodesData.ReadPart(part)!;
            Assert.NotNull(part.DynamicNodePoints);
            Assert.All(entry.Blocks, b => Assert.True(part.DynamicNodePoints!.ContainsKey(b.Name), part.Name + " " + b.Name + " has no point"));
            var own = part.GetAttachmentNodes().Count(n => !n.Key.StartsWith("node_stack_N", StringComparison.Ordinal) || !entry.Blocks.Any(b => "node_stack_" + b.Name == n.Key));
            for (var i = 0; i < entry.Sets.Count; i++)
            {
                var bound = part.WithNodeSet(i);
                var offered = bound.GetAttachmentNodes().Where(n => entry.Blocks.Any(b => "node_stack_" + b.Name == n.Key)).ToList();
                Assert.True(entry.Sets[i].SetCount == offered.Count, $"{part.Name} layout {i} ({entry.Sets[i].DisplayText}): SetCount {entry.Sets[i].SetCount}, offered {offered.Count}");
                Assert.All(offered, n => Assert.StartsWith("node_stack_" + entry.Sets[i].NodePrefix, n.Key));
                Assert.Equal(own, bound.GetAttachmentNodes().Count - offered.Count); // the part's own stack nodes stay in every layout
            }
        }
    }

    [InstallFact]
    public void An_engine_plate_draws_only_the_chosen_layout_mesh()
    {
        if (Load(out _) is not { } parts)
            return;
        foreach (var plate in parts.Where(p => p.Name.StartsWith("EnginePlate", StringComparison.Ordinal)))
        {
            var entry = DynamicNodesData.ReadPart(plate)!;
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 7, 9 }, entry.Sets.Select(s => s.SetCount).OrderBy(c => c)); // Single, Double, Triple, Quad, 4x1, 6x1, 8x1 (config order differs per plate)
            for (var i = 0; i < entry.Sets.Count; i++)
            {
                var bound = plate.WithNodeSet(i);
                var shown = entry.Sets.Select(s => s.MeshTransform).Where(n => PartVariantsData.IsObjectActive(bound, null, n)).ToList();
                Assert.Equal(new[] { entry.Sets[i].MeshTransform }, shown);
            }
            Assert.Equal(entry.Sets[0].MeshTransform, DynamicNodesData.ShownObject(plate)); // the default is the first layout
        }
    }

    [InstallFact]
    public void Engine_plate_mounts_point_down_and_node_positions_agree_with_the_ones_a_stock_craft_saved_for_the_plate()
    {
        if (Load(out _) is not { } parts)
            return;
        var mounts = parts.Where(p => p.Name.StartsWith("EnginePlate", StringComparison.Ordinal)).SelectMany(p => p.DynamicNodePoints!.Values).ToList();
        _out.WriteLine("engine plate mounts: " + mounts.Count);
        Assert.Equal(155, mounts.Count); // 5 plates x (1+2+3+4+5+7+9)
        Assert.All(mounts, m => Assert.InRange(m.DirY, -1.0001, -0.999));
        Assert.All(mounts, m => Assert.InRange(m.Y, -2e-3, 2e-3));

        // Acapello.craft: EnginePlate3 (model scale 1.5), attN lines name each node's position in the plate's frame.
        var plate = parts.First(p => p.Name == "EnginePlate3");
        var by = plate.DynamicNodePoints!;
        void Near(string name, double x, double z)
        {
            Assert.InRange(by[name].X, x - 2e-3, x + 2e-3);
            Assert.InRange(by[name].Y, -2e-3, 2e-3);
            Assert.InRange(by[name].Z, z - 2e-3, z + 2e-3);
            Assert.InRange(by[name].DirY, -1.0001, -0.999); // every mount points down
        }
        Near("N1_1", 0, 0);
        Near("N2_1", 0.9375, 0);
        Near("N2_2", -0.9375, 0);
        Near("N3_1", 0, 0.983702302);
        Near("N3_2", -0.851911187, -0.49185124);
        Near("N4_1", 0.755758286, -0.755758286);
        Near("N5_2", 0.84, -0.84);
    }
}
