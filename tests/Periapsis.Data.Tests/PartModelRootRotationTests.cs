// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 1588: a part model's own root rotation is not part of the part's frame (the part's MODEL block places the model). A booster tank whose root was turned 90 degrees about Z lay on its
/// side with its nodes 7 m from its ends; an adapter turned 180 degrees about X had its wide end under its wide node.
/// </summary>
public class PartModelRootRotationTests
{
    private readonly ITestOutputHelper _out;
    public PartModelRootRotationTests(ITestOutputHelper output) => _out = output;

    private static readonly float[] Origin = { 0, 0, 0 };
    private static readonly float[] NoTurn = { 0, 0, 0, 1 };
    private static readonly float[] One = { 1, 1, 1 };
    private static readonly float S = (float)Math.Sqrt(0.5);

    /// <summary>A bar 1 wide, 4 tall, 1 deep around the origin.</summary>
    private static MeshData Bar()
    {
        var p = new List<float>();
        foreach (var x in new[] { -0.5f, 0.5f })
            foreach (var y in new[] { -2f, 2f })
                foreach (var z in new[] { -0.5f, 0.5f })
                    p.AddRange(new[] { x, y, z });
        return new MeshData(p.ToArray(), new[] { new SubmeshData(new[] { 0, 1, 2, 1, 2, 3, 4, 5, 6, 5, 6, 7 }) });
    }

    private static ModelExtract Model(float[] rootRotation)
    {
        var root = new ObjectNode("root", Origin, rootRotation, One, new[] { Bar() }, Array.Empty<ObjectNode>());
        return new ModelExtract("m", 4, new[] { Bar() }, Array.Empty<MaterialData>(), Array.Empty<string>(), One, rootRotation, root);
    }

    [Fact]
    public void A_root_turned_about_Z_lies_the_bar_down_until_the_rotation_is_taken_out()
    {
        var turned = Model(new[] { 0, 0, S, S });
        Assert.InRange(PartMeshBounds.FromModel(turned, 1.0)!.Extent.X, 3.99, 4.01); // the old reading: on its side
        var part = turned.WithoutRootRotation();
        var box = PartMeshBounds.FromModel(part, 1.0)!;
        Assert.InRange(box.Extent.Y, 3.99, 4.01);
        Assert.InRange(box.Extent.X, 0.99, 1.01);
        Assert.Equal(new float[] { 0, 0, 0, 1 }, part.RootRotation);
        Assert.Equal(new float[] { 0, 0, 0, 1 }, part.RootObject!.Rotation);
        // Merged from A_root_with_no_turn_is_returned_as_it_is: a root with no turn is returned as it is.
        var plain = Model(NoTurn);
        Assert.Same(plain, plain.WithoutRootRotation());
    }

    private static string? ModsRoot => Environment.GetEnvironmentVariable("PERIAPSIS_KSP_MODTEST");

    private static (double Min, double Max) BoxY(PartDefinition part, string install)
    {
        var path = PartMeshBounds.ModelPath(part, install)!;
        var box = PartMeshBounds.FromModel(ModelExtractCache.ExtractFile(path), part, null, install)!;
        return (box.Centre.Y - box.Extent.Y * 0.5, box.Centre.Y + box.Extent.Y * 0.5);
    }

    /// <summary>The expansion tank drawn with the stock model: its bottom node is the mesh's bottom (to 0.1 m), and nothing says it is anything but stock.</summary>
    [InstallFact]
    [Trait("Tier", "Install")]
    public void Reference_install_booster_tank_nodes_sit_at_the_mesh_ends()
    {
        if (KspCorpus.InstallRoot is not { Length: > 0 } root)
            return;
        var catalogue = PartCatalogue.FromDatabase(ConfigDatabase.ForInstall(root)).Catalogue;
        var tank = catalogue.ByName["Size1p5_Tank_05"];
        Assert.Equal(ModOrigin.StockLabel, tank.Origin);
        Assert.Null(tank.ModelOrigin);
        var bottom = tank.GetAttachmentNodes().Single(n => n.Key == "node_stack_bottom").PosY;
        Assert.InRange(BoxY(tank, root).Min - bottom, -0.1, 0.1);
    }

    /// <summary>
    /// The modded copy (<c>PERIAPSIS_KSP_MODTEST</c>): the same tank drawn with ReStock's model keeps its stock origin and says whose art it is, its bottom node is the mesh bottom, and the adapter whose
    /// root was turned 180 degrees about X has its wide end at its size-2 top node. Counts how many models in the copy have a root turn (the denominator for the plan's census).
    /// </summary>
    [InstallFact]
    [Trait("Tier", "Install")]
    public void Mods_install_restyled_parts_sit_right_and_say_whose_art_they_are()
    {
        if (ModsRoot is not { Length: > 0 } root || !Directory.Exists(root))
            return;
        var catalogue = PartCatalogue.FromDatabase(ConfigDatabase.ForInstall(root)).Catalogue;
        var tank = catalogue.ByName["Size1p5_Tank_05"];
        Assert.Equal(ModOrigin.StockLabel, tank.Origin);
        Assert.NotNull(tank.ModelOrigin);
        _out.WriteLine("model origin: " + tank.ModelOrigin);
        var bottom = tank.GetAttachmentNodes().Single(n => n.Key == "node_stack_bottom").PosY;
        var (min, max) = BoxY(tank, root);
        _out.WriteLine($"tank mesh y {min:F2}..{max:F2}, bottom node {bottom:F2}");
        Assert.InRange(min - bottom, -0.1, 0.1);
        Assert.InRange(max - min, 7.0, 8.0);

        var adapter = catalogue.ByName["largeAdapter2"];
        var wide = adapter.GetAttachmentNodes().Single(n => n.Key == "node_stack_top");
        Assert.Equal(2, wide.SizeClass);
        var extract = ModelExtractCache.ExtractFile(PartMeshBounds.ModelPath(adapter, root)!);
        double topRadius = 0, bottomRadius = 0;
        PartMeshBounds.ForEachVertex(extract, null, (x, y, z) =>
        {
            var r = Math.Sqrt(x * x + z * z);
            if (y > 0.15) topRadius = Math.Max(topRadius, r);
            if (y < -0.15) bottomRadius = Math.Max(bottomRadius, r);
        });
        Assert.True(topRadius > bottomRadius, $"adapter wide end must be at the top: radius at top {topRadius:F2}, at bottom {bottomRadius:F2}");

        int models = 0, turned = 0;
        foreach (var part in catalogue.Parts)
        {
            if (PartMeshBounds.ModelPath(part, root) is not { } path || !File.Exists(path))
                continue;
            ModelExtract raw;
            try { raw = Periapsis.Data.Model.MuMeshExtractor.ExtractFile(path); }
            catch { continue; }
            models++;
            if (!ReferenceEquals(raw, raw.WithoutRootRotation()))
                turned++;
        }
        _out.WriteLine($"{turned} of {models} part models in the copy have a root rotation taken out");
        Assert.True(turned > 0);
    }

    [Fact]
    public void The_card_of_a_stock_part_with_a_mod_model_names_the_mod()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-1588-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Squad", "Parts"));
            Directory.CreateDirectory(Path.Combine(root, "Art", "Assets"));
            File.WriteAllText(Path.Combine(root, "Squad", "Parts", "a.cfg"), "PART\n{\n\tname = redrawn\n\tmass = 1\n\tMODEL\n\t{\n\t\tmodel = Art/Assets/tank\n\t}\n}\nPART\n{\n\tname = plain\n\tmass = 1\n\tMODEL\n\t{\n\t\tmodel = Squad/Assets/tank\n\t}\n}\n");
            var (catalogue, _) = PartCatalogue.FromDirectory(root);
            Assert.Equal("Art", catalogue.ByName["redrawn"].ModelOrigin);
            Assert.Equal(ModOrigin.StockLabel, catalogue.ByName["redrawn"].Origin);
            Assert.Null(catalogue.ByName["plain"].ModelOrigin);
            Assert.Contains("Art", PartInfoLines.Card(catalogue.ByName["redrawn"], "T").Origin);
            Assert.DoesNotContain("Art", PartInfoLines.Card(catalogue.ByName["plain"], "T").Origin);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
