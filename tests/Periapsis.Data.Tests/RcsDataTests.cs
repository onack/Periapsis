// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Tests for plan 029: RCS transform name and model path parsing.</summary>
public class RcsDataTests
{
    [Fact]
    public void ThrusterTransformName_is_parsed_from_module()
    {
        var part = PartDefinition.Parse(@"
PART
{
    name = testRcs
    model = Squad/Parts/Utility/rcsBlockRV-105/model
    mass = 0.05
    MODULE
    {
        name = ModuleRCSFX
        thrusterPower = 1
        resourceName = MonoPropellant
        thrusterTransformName = thrusterTransform
        atmosphereCurve
        {
            key = 0 240
        }
    }
}");
        var map = RcsData.BuildByPartName(new[] { part });
        var entry = Assert.Single(map.Values);

        Assert.Equal("thrusterTransform", entry.ThrusterTransformName);
        Assert.Equal("Squad/Parts/Utility/rcsBlockRV-105/model", entry.ModelPath);
    }

    [Fact]
    public void Missing_thrusterTransformName_is_null()
    {
        var part = PartDefinition.Parse(@"
PART
{
    name = testRcs
    mass = 0.05
    MODULE
    {
        name = ModuleRCSFX
        thrusterPower = 1
        resourceName = MonoPropellant
        atmosphereCurve
        {
            key = 0 240
        }
    }
}");
        var map = RcsData.BuildByPartName(new[] { part });
        var entry = Assert.Single(map.Values);

        Assert.Null(entry.ThrusterTransformName);
        Assert.Null(entry.ModelPath);
        // Merged from ResolvedDirections_returns_empty_list_when_directions_null: no model, so no directions, and never null.
        Assert.NotNull(entry.ResolvedDirections);
        Assert.Empty(entry.ResolvedDirections);
    }

    [Fact]
    public void ResolveDirections_with_missing_model_returns_empty_directions()
    {
        var part = PartDefinition.Parse(@"
PART
{
    name = testRcs
    model = NonExistent/Path/model
    mass = 0.05
    MODULE
    {
        name = ModuleRCSFX
        thrusterPower = 1
        resourceName = MonoPropellant
        thrusterTransformName = someTransform
        atmosphereCurve
        {
            key = 0 240
        }
    }
}");
        var map = RcsData.BuildByPartName(new[] { part });

        // ResolveDirections should not throw even when the model doesn't exist.
        var resolved = RcsData.ResolveDirections(map, @"C:\nonexistent\install\root");
        var entry = Assert.Single(resolved.Values);

        // Directions should be empty (graceful fallback).
        Assert.Empty(entry.ResolvedDirections);
    }

    [Fact]
    public void BuildByPartName_reads_the_model_from_a_MODEL_child_node()
    {
        // Plan 144: current stock parts declare `MODEL { model = ... }`; reading only the PART key left 6 of 8 stock RCS
        // parts without a model and so without directions.
        var part = PartDefinition.Parse(@"
PART
{
    name = testRcs
    mass = 0.05
    MODEL
    {
        model = Some/Path/rcsModel
    }
    MODULE
    {
        name = ModuleRCSFX
        thrusterPower = 1
        resourceName = MonoPropellant
        thrusterTransformName = RCSthruster
        atmosphereCurve
        {
            key = 0 240
        }
    }
}");
        var entry = Assert.Single(RcsData.BuildByPartName(new[] { part }).Values);

        Assert.Equal("Some/Path/rcsModel", entry.ModelPath);
    }

    private const string LegacyMeshPart = @"
PART
{
    name = legacyRcs
    mesh = rcsBlock105.mu
    mass = 0.05
    MODULE
    {
        name = ModuleRCSFX
        thrusterPower = 1
        thrusterTransformName = RCSthruster
    }
}";

    [Fact]
    public void Legacy_mesh_key_without_a_config_directory_stays_unresolved()
    {
        // Plan 148: text-parsed parts have no directory to resolve `mesh` against.
        var part = PartDefinition.Parse(LegacyMeshPart);
        Assert.Null(part.ConfigDirectory);
        var entry = Assert.Single(RcsData.BuildByPartName(new[] { part }).Values);
        Assert.Null(entry.ModelPath);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Legacy_mesh_key_with_a_config_directory_becomes_an_absolute_model_path()
    {
        var dir = System.IO.Path.Combine(TestTemp.Root, "rcsparts148-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        PartDefinition part;
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "legacy.cfg"), LegacyMeshPart);
            var (catalogue, _) = InstallCache.PartCatalogueFrom(dir);
            part = Assert.Single(catalogue.Parts);
        }
        finally
        {
            System.IO.Directory.Delete(dir, true);
        }
        Assert.Equal(System.IO.Path.GetFullPath(dir), part.ConfigDirectory);
        var entry = Assert.Single(RcsData.BuildByPartName(new[] { part }).Values);
        Assert.NotNull(entry.ModelPath);
        Assert.True(System.IO.Path.IsPathRooted(entry.ModelPath!));
        Assert.EndsWith("rcsBlock105.mu", entry.ModelPath);
        Assert.Equal(System.IO.Path.Combine(dir, "rcsBlock105.mu"), entry.ModelPath);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_legacy_mesh_rcs_parts_resolve_directions_and_positions()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameData = System.IO.Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);

        var withDir = catalogue.Parts.Count(p => !string.IsNullOrEmpty(p.ConfigDirectory));
        System.Console.WriteLine($"ConfigDirectory set on {withDir} of {catalogue.Parts.Count} parts");
        Assert.Equal(catalogue.Parts.Count, withDir);

        var rcs = RcsData.ResolveDirections(RcsData.BuildByPartName(catalogue.Parts), root);
        var counts = new Dictionary<string, int>();
        foreach (var name in new[] { "RCSBlock_v2", "RCSblock_01_small", "RCSBlock" })
        {
            var entry = rcs[name];
            counts[name] = entry.ResolvedDirections.Count;
            System.Console.WriteLine($"{name}: {entry.ResolvedDirections.Count} directions, model {entry.ModelPath}");
            Assert.True(entry.ResolvedDirections.Count > 0, $"{name} resolved no directions");
            Assert.NotNull(entry.Positions);
            Assert.Equal(entry.ResolvedDirections.Count, entry.Positions!.Count);
            System.Console.WriteLine($"{name} positions: {string.Join("; ", entry.Positions.Select(p => $"({p.X:F3},{p.Y:F3},{p.Z:F3})"))}");
            foreach (var p in entry.Positions)
            {
                var mag = System.Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
                Assert.True(mag < 0.5, $"{name} nozzle offset {mag:F3} m from the part origin");
            }
        }
        Assert.Equal(counts["RCSBlock_v2"], counts["RCSblock_01_small"]);
        // Plan 148: every nozzle transform counts (observed: 9 on the v2 models, 4 on the deprecated block), not the first.
        Assert.Equal(9, counts["RCSBlock_v2"]);
        Assert.Equal(4, counts["RCSBlock"]);
        // Plan 148: a block nozzle pushes away from its own side of the block: cos < -0.7 with its offset from the
        // nozzle centroid (nozzles within 1 cm of the centroid are skipped).
        foreach (var name in new[] { "RCSBlock_v2", "RCSblock_01_small", "RCSBlock" })
        {
            var e = rcs[name];
            var pos = e.Positions!;
            double cx = pos.Average(p => p.X), cy = pos.Average(p => p.Y), cz = pos.Average(p => p.Z);
            var checkedCount = 0;
            for (var i = 0; i < pos.Count; i++)
            {
                double ox = pos[i].X - cx, oy = pos[i].Y - cy, oz = pos[i].Z - cz;
                var om = System.Math.Sqrt(ox * ox + oy * oy + oz * oz);
                if (om < 0.01) continue;
                var d = e.ResolvedDirections[i];
                var dm = System.Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
                var cos = (d.X * ox + d.Y * oy + d.Z * oz) / (om * dm);
                Assert.True(cos < -0.7, $"{name} nozzle {i}: cos {cos:F2} with its offset from the centroid");
                checkedCount++;
            }
            System.Console.WriteLine($"{name}: {checkedCount} of {pos.Count} nozzles checked against the centroid rule");
            Assert.True(checkedCount > 0);
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_single_nozzle_parts_drop_the_model_root_position()
    {
        // Plan 151: the loader zeroes the .mu root's own position; nozzle arms must too. With it included the
        // vernier's nozzle sat 2.58 m from the part origin and linearRcs's 0.36 m. Print every arm and the cosine
        // between push and offset (a port pushes away from the side its nozzle sits on).
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData"));
        var rcs = RcsData.ResolveDirections(RcsData.BuildByPartName(catalogue.Parts), root);
        foreach (var name in new[] { "linearRcs", "vernierEngine", "RCSLinearSmall" })
        {
            var e = rcs[name];
            Assert.NotNull(e.Positions);
            var p = e.Positions![0];
            var d = e.ResolvedDirections[0];
            var mag = System.Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
            var cos = mag < 1e-9 ? 0 : (p.X * d.X + p.Y * d.Y + p.Z * d.Z) / mag;
            System.Console.WriteLine($"{name}: nozzle ({p.X:F3},{p.Y:F3},{p.Z:F3}) |{mag:F3}| m, push ({d.X:F2},{d.Y:F2},{d.Z:F2}), cos {cos:F2}");
            Assert.True(mag < 0.5, $"{name} nozzle {mag:F3} m from the part origin");
        }
        // Merged from Corpus_linearRcs_nozzle_position_is_resolved_and_near_the_part_origin (plan 145): every linearRcs nozzle has a position near the origin.
        var linear = rcs["linearRcs"];
        Assert.NotNull(linear.Positions);
        Assert.Equal(linear.ResolvedDirections.Count, linear.Positions!.Count);
        foreach (var p in linear.Positions)
        {
            var mag = System.Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
            Assert.True(mag < 0.5, $"nozzle offset {mag:F3} m from the part origin");
        }
    }
}
