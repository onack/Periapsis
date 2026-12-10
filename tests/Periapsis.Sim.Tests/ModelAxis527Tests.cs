// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 527: the drawn model of the Mk2/Mk3 fuselage-like parts has its long axis along the line between its stack nodes (the Mk3 bays were drawn turned 90 degrees).</summary>
public class ModelAxis527Tests
{
    private readonly ITestOutputHelper _out;
    public ModelAxis527Tests(ITestOutputHelper output) { _out = output; }

    private static (PartCatalogue cat, string root)? Load()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        return root == null ? null : (InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue, root);
    }

    [Theory]
    [InlineData("mk3CargoBayS", 2.5)]
    [InlineData("mk3CargoBayL", 10.0)]
    public void An_Mk3_cargo_bay_is_as_long_along_Y_as_its_nodes_are_apart(string name, double length)
    {
        if (Load() is not { } l) return;
        var def = l.cat.ByName[name];
        var box = PartMeshBounds.BuildForPartsWithoutCube(new[] { def }, _ => false, l.root)[def.JoinKey];
        _out.WriteLine($"{name}: {box.Extent.X:F2} x {box.Extent.Y:F2} x {box.Extent.Z:F2}");
        Assert.InRange(box.Extent.Y, length - 0.05, length + 0.3);
        Assert.True(box.Extent.Z < 4.0 && box.Extent.X < 4.0);
    }

    [Fact]
    public void Mk2_and_Mk3_models_lie_along_their_node_axis()
    {
        if (Load() is not { } l) return;
        var bad = new System.Collections.Generic.List<string>();
        var n = 0;
        foreach (var def in l.cat.Parts)
        {
            var name = def.Name;
            if (!(name.StartsWith("mk3", System.StringComparison.OrdinalIgnoreCase) || name.StartsWith("mk2", System.StringComparison.OrdinalIgnoreCase)))
                continue;
            var stack = def.GetAttachmentNodes().Where(a => AttachmentNode.IsStackKey(a.Key)).ToList();
            if (stack.Count < 2) continue;
            var made = PartMeshBounds.BuildForPartsWithoutCube(new[] { def }, _ => false, l.root);
            if (!made.TryGetValue(def.JoinKey, out var box)) continue;
            double ax = 0, ay = 0, az = 0, best = -1;
            foreach (var a in stack)
                foreach (var b in stack)
                {
                    var dx = a.Position.X - b.Position.X;
                    var dy = a.Position.Y - b.Position.Y;
                    var dz = a.Position.Z - b.Position.Z;
                    var len = dx * dx + dy * dy + dz * dz;
                    if (len > best) { best = len; ax = System.Math.Abs(dx); ay = System.Math.Abs(dy); az = System.Math.Abs(dz); }
                }
            var nodeAxis = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;
            var e = new[] { box.Extent.X, box.Extent.Y, box.Extent.Z };
            var longest = e[0] >= e[1] && e[0] >= e[2] ? 0 : e[1] >= e[2] ? 1 : 2;
            n++;
            var line = $"{name}: nodeAxis {nodeAxis} meshExtent {e[0]:F2},{e[1]:F2},{e[2]:F2} longest {longest}";
            _out.WriteLine(line);
            // judged only when the node line is longer than 1 m and the mesh is clearly elongated (cabins, adapters and the ramp are not)
            if (best > 1 && nodeAxis == 1 && System.Math.Abs(e[1] - System.Math.Sqrt(best)) > 0.5)
                bad.Add(line);
        }
        _out.WriteLine($"judged {n}");
        Assert.True(n > 20);
        Assert.Empty(bad);
    }
}
