// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 559: the level-3 editor rooms' extraction. A renderer's material list is indexed by submesh and keeps a repeated material in each slot (the hangar's walls were drawn with the railings' cut-out
/// material), the mesh cache tells two files' meshes of one path id apart (the assembly building's elevator truck was a 58 by 72 m strip pattern), and a scene object carries its own materials.
/// Corpus-backed: skips when no install is present.
/// </summary>
[Trait("Tier", "Install")]
public class EditorRooms559Tests
{
    private static ObjectNode? Find(ObjectNode node, string name)
    {
        if (node.Name == name)
            return node;
        foreach (var child in node.Children)
        {
            if (Find(child, name) is { } found)
                return found;
        }
        return null;
    }

    [InstallFact]
    public void The_level3_hangars_main_mesh_has_a_material_for_every_submesh()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;
        var result = EditorInteriorCatalogue.ExtractInterior(dataDir, EditorFacility.SPH, 3);
        var main = Find(result.RootNode!, "model_sph_interior_main_v16");
        Assert.NotNull(main);
        var submeshes = main!.Meshes.Sum(m => m.Submeshes.Count);
        Assert.Equal(9, submeshes);
        // Nine slots for nine submeshes: six different materials, three of them in a second slot.
        Assert.NotNull(main.MaterialEntries);
        Assert.Equal(submeshes, main.MaterialEntries!.Count);
        Assert.Equal(6, main.MaterialEntries.Distinct().Count());
    }

    [InstallFact]
    public void The_assembly_buildings_elevator_truck_is_a_truck_not_a_strip_pattern()
    {
        var dataDir = KspCorpus.KspDataDirectoryRequired;
        var result = EditorInteriorCatalogue.ExtractInterior(dataDir, EditorFacility.VAB, 3);
        var truck = Find(result.RootNode!, "model_vab_prop_truck_01");
        Assert.NotNull(truck);
        var mesh = Assert.Single(truck!.Children, c => c.Name == "Mesh1").Meshes.Single();
        Assert.Equal(693, mesh.VertexCount);
        // Metres: a truck, not a lattice of 58 by 72.
        var p = mesh.Positions;
        float lo = float.MaxValue, hi = float.MinValue;
        for (var i = 0; i < p.Length; i++)
        {
            lo = Math.Min(lo, p[i]);
            hi = Math.Max(hi, p[i]);
        }
        Assert.True(hi - lo < 20f, $"the truck's mesh spans {hi - lo} m");

        // Many objects of the assembly building are called Mesh1; the by-name map merges their materials (the elevator truck's mesh took the first Mesh1's), each object has its own.
        var truckObject = Find(result.RootNode!, "model_vab_prop_truck_01")!.Children.Single(c => c.Name == "Mesh1");
        var platform = Find(result.RootNode!, "elevator_platform1")!.Children.Single(c => c.Name == "Mesh1");
        Assert.NotNull(truckObject.MaterialEntries);
        Assert.NotNull(platform.MaterialEntries);
        Assert.True(result.MaterialsByGoName["Mesh1"].Length > truckObject.MaterialEntries!.Count, "the by-name list is longer than one object's");
    }
}
