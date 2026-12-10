// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Texture;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 629 (phase 3 of plan 623): every part of a mod folder resolves its model, its textures and its shaders through the one resolver.</summary>
public class ModAssets629Tests
{
    private readonly ITestOutputHelper _out;

    public ModAssets629Tests(ITestOutputHelper output) => _out = output;

    private static bool IsStock(PartDefinition p) =>
        p.SourceNode.SourceFile is { } s && (s.StartsWith("Squad/", StringComparison.OrdinalIgnoreCase) || s.StartsWith("SquadExpansion/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The computed drag cube against the stock cubes (stock install): how close the silhouette areas and the coefficients come, as numbers with denominators.</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Computed_cube_against_the_stock_cubes()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(root, "GameData");
        var cubes = DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg"));
        var byKey = new Dictionary<string, PartDragCubes>(StringComparer.Ordinal);
        foreach (var p in cubes.Parts)
            byKey.TryAdd(p.Url[(p.Url.LastIndexOf('/') + 1)..].Replace('.', '_'), p);
        var catalogue = PartCatalogue.FromDatabase(ConfigDatabase.ForInstall(root)).Catalogue;
        var areaRatios = new List<double>();
        var stored = new List<double>();
        var mine = new List<double>();
        var parts = 0;
        foreach (var part in catalogue.Parts)
        {
            if (!byKey.TryGetValue(part.JoinKey, out var entry) || PartVariantsData.ReadPart(part) is not null)
                continue;
            var cube = entry.Cubes.FirstOrDefault(c => c.Label == "Default") ?? entry.Cubes[0];
            var resolution = PartModelPathResolver.Resolve(part, gameData);
            if (resolution is null || !File.Exists(resolution.Value.Path))
                continue;
            ModelExtract model;
            try { model = InstallCache.MuExtract(resolution.Value.Path); } catch { continue; }
            var computed = ComputedDragCube.FromModel(model, part.ModelScale);
            if (computed is null)
                continue;
            // Only parts whose stored box agrees with the mesh box (a stale or procedural entry would measure the table, not the method).
            var boxRatio = cube.Extent.Y > 0 ? computed.Extent.Y / cube.Extent.Y : 0;
            if (Math.Abs(boxRatio - 1) > 0.1)
                continue;
            parts++;
            for (var axis = 0; axis < 3; axis++)
            {
                var sa = (cube.Faces[axis * 2].Area + cube.Faces[axis * 2 + 1].Area) / 2;
                var ca = computed.Faces[axis * 2].Area;
                if (sa > 0.05)
                    areaRatios.Add(ca / sa);
                for (var s = 0; s < 2; s++)
                {
                    if (cube.Faces[axis * 2 + s].Area > 0.05)
                    {
                        stored.Add(cube.Faces[axis * 2 + s].Coefficient);
                        mine.Add(computed.Faces[axis * 2 + s].Coefficient);
                    }
                }
            }
        }
        areaRatios.Sort();
        double Pct(IList<double> v, double q) => v[(int)(q * (v.Count - 1))];
        var within10 = areaRatios.Count(r => Math.Abs(r - 1) <= 0.10);
        _out.WriteLine($"stock parts compared {parts}; area pairs {areaRatios.Count}: ratio computed/stored median {Pct(areaRatios, 0.5):0.000}, 10th pct {Pct(areaRatios, 0.1):0.000}, 90th pct {Pct(areaRatios, 0.9):0.000}, within 10 % {within10}/{areaRatios.Count}");
        // Linear fit stored = a + b * mine, and the same without the fit.
        var n = stored.Count;
        var mx = mine.Average();
        var my = stored.Average();
        var b = mine.Zip(stored, (x, y) => (x - mx) * (y - my)).Sum() / mine.Sum(x => (x - mx) * (x - mx));
        var a = my - b * mx;
        var r2 = 1 - stored.Zip(mine, (y, x) => Math.Pow(y - (a + b * x), 2)).Sum() / stored.Sum(y => (y - my) * (y - my));
        var rawErr = stored.Zip(mine, (y, x) => Math.Abs(y - x)).Average();
        var cur = stored.Zip(mine, (y, x) => Math.Abs(y - Math.Clamp(ComputedDragCube.CoefficientOffset + ComputedDragCube.CoefficientSlope * x, 0.05, 1))).Average();
        _out.WriteLine($"coefficients {n} faces: stored mean {my:0.000}, computed mean {mx:0.000}; fit stored = {a:0.000} + {b:0.000} * computed (R^2 {r2:0.000}); mean abs error raw {rawErr:0.000}, with the constants in the code {cur:0.000}");
        Assert.True(parts >= 250, $"{parts} stock parts compared");
        Assert.True(within10 >= areaRatios.Count * 0.9, $"{within10}/{areaRatios.Count} silhouette areas within 10 % of the stored ones");
        Assert.InRange(Pct(areaRatios, 0.5), 0.97, 1.03);
        Assert.True(cur < 0.10, $"mean abs error of the coefficient {cur:0.000}");
        Assert.InRange(mine.Average(), my - 0.03, my + 0.03);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Census_of_mod_part_assets()
    {
        var real = KspCorpus.RealInstallRoot;
        if (real == null || !ModFolderReport.HasModFolders(Path.Combine(real, "GameData")))
            return;
        var gameData = Path.Combine(real, "GameData");
        var database = ConfigDatabase.ForInstall(real);
        var catalogue = PartCatalogue.FromDatabase(database).Catalogue;
        foreach (var group in catalogue.Parts.Where(p => !IsStock(p)).GroupBy(p => p.SourceNode.SourceFile!.Split('/')[0]))
        {
            var noModel = new List<string>();
            var parseFail = new List<string>();
            var multi = 0;
            var textures = 0;
            var unresolved = new List<string>();
            var shaders = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var part in group)
            {
                if (part.SourceNode.Nodes.Count(n => n.Name == "MODEL") > 1)
                    multi++;
                var resolution = PartModelPathResolver.Resolve(part, gameData);
                if (resolution is null || !File.Exists(resolution.Value.Path))
                {
                    noModel.Add(part.Name + " <- " + resolution?.Reference);
                    continue;
                }
                try
                {
                    var model = InstallCache.MuExtract(resolution.Value.Path);
                    var map = PartTextureMap.Read(part, gameData);
                    var dir = Path.GetDirectoryName(resolution.Value.Path)!;
                    foreach (var reference in model.TextureRefs)
                    {
                        textures++;
                        if (!PartAssetResolver.ResolveTexture(dir, reference, map).Success)
                            unresolved.Add(part.Name + ":" + reference);
                    }
                    foreach (var m in model.Materials)
                    {
                        var s = m.ResolvedShaderName ?? "(none)";
                        shaders[s] = shaders.GetValueOrDefault(s) + 1;
                    }
                }
                catch (Exception ex)
                {
                    parseFail.Add(part.Name + ": " + ex.Message);
                }
            }
            _out.WriteLine($"{group.Key}: {group.Count()} parts, {multi} with several MODEL blocks, {noModel.Count} without a model file, {parseFail.Count} model parse failures, {textures} texture references, {unresolved.Count} unresolved");
            foreach (var s in noModel.Take(8)) _out.WriteLine("  no model: " + s);
            foreach (var s in parseFail.Take(8)) _out.WriteLine("  parse: " + s);
            foreach (var s in unresolved.Take(15)) _out.WriteLine("  unresolved: " + s);
            _out.WriteLine("  shaders: " + string.Join(", ", shaders.OrderByDescending(k => k.Value).Select(k => k.Key + " x" + k.Value)));
            // A shader name that is not one of the install's own ("KSP/...") is drawn by its family with the Standard fallback; none is expected from these packs.
            var foreign = shaders.Where(k => !k.Key.StartsWith("KSP/", StringComparison.Ordinal)).Sum(k => k.Value);
            _out.WriteLine($"  materials with a shader that is not the install's: {foreign}");
            Assert.Empty(noModel);
            Assert.Empty(parseFail);
            Assert.Empty(unresolved);
            Assert.Equal(0, foreign);
        }

        // Index 14 (plan 629): every old-format material that uses it, in every model of a third-party folder, decodes to a valid texture slot and a colour in [0, 1].
        var files = 0;
        var failed = new List<string>();
        var materials = new List<string>();
        foreach (var folder in Directory.EnumerateDirectories(gameData).Where(d => !Path.GetFileName(d).StartsWith("Squad", StringComparison.OrdinalIgnoreCase)))
            foreach (var path in Directory.EnumerateFiles(folder, "*.mu", SearchOption.AllDirectories))
            {
                files++;
                try
                {
                    var model = InstallCache.MuExtract(path);
                    foreach (var m in model.Materials.Where(m => m.ShaderIndex == 14))
                    {
                        var slot = m.Properties.First(p => p.Name == "_MainTex");
                        var colour = m.Properties.First(p => p.Name == "_TintColor").Floats!;
                        var valid = (slot.TextureIndex is null || (slot.TextureIndex >= 0 && slot.TextureIndex < model.TextureRefs.Count)) && colour.All(c => c is >= 0f and <= 1.0001f);
                        materials.Add($"{Path.GetFileName(path)}:{m.Name} tex {(slot.TextureIndex is int t ? model.TextureRefs[t] : "none")} tint {string.Join(",", colour.Select(c => c.ToString("0.##")))} fade {m.Properties.First(p => p.Name == "_InvFade").Floats![0]:0.##}");
                        if (!valid)
                            failed.Add(path);
                    }
                }
                catch (Exception ex)
                {
                    failed.Add(path + ": " + ex.Message);
                }
            }
        _out.WriteLine($"{files} third-party models read, {failed.Count} failed or implausible; index 14 materials: {materials.Count}");
        foreach (var line in materials)
            _out.WriteLine("  " + line);
        Assert.Empty(failed);
    }

    private static string Temp()
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-629-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[8]);
    }

    /// <summary>The resolver's rules on a hand-made GameData: beside, by URL, by stem in the model's own folder, by a unique stem, never for an ambiguous one, never for a stock model.</summary>
    [Fact]
    public void The_resolver_finds_a_texture_beside_by_url_and_by_stem_and_leaves_the_stock_folders_alone()
    {
        var root = Temp();
        var gameData = Path.Combine(root, "GameData");
        try
        {
            Touch(Path.Combine(gameData, "ModA", "Parts", "p1", "model.mu"));
            Touch(Path.Combine(gameData, "ModA", "Parts", "p1", "beside.png"));
            Touch(Path.Combine(gameData, "ModA", "Shared", "shared.DDS"));
            Touch(Path.Combine(gameData, "ModA", "Shared", "shared.png")); // .dds is tried first
            Touch(Path.Combine(gameData, "ModA", "Other", "uniq.jpg"));
            Touch(Path.Combine(gameData, "ModA", "X", "dup.png"));
            Touch(Path.Combine(gameData, "ModB", "Y", "dup.png"));
            Touch(Path.Combine(gameData, "ModB", "Y", "amb.png"));
            Touch(Path.Combine(gameData, "ModC", "Y", "amb.png"));
            Touch(Path.Combine(gameData, "ModB", "Y", "mine.png"));
            Touch(Path.Combine(gameData, "ModA", "Z", "mine.png"));
            Touch(Path.Combine(gameData, "Squad", "Parts", "s", "model.mu"));
            Touch(Path.Combine(gameData, "ModA", "Other", "stocklook.png"));
            var model = Path.Combine(gameData, "ModA", "Parts", "p1");
            string? Resolve(string dir, string reference, IReadOnlyDictionary<string, string>? map = null) => PartAssetResolver.ResolveTexture(dir, reference, map).ResolvedPath;

            Assert.Equal(Path.Combine(model, "beside.png"), Resolve(model, "beside.tga"));
            Assert.Equal(Path.Combine(gameData, "ModA", "Shared", "shared.DDS"), Resolve(model, "ModA/Shared/shared"));
            Assert.Equal(Path.Combine(gameData, "ModA", "Shared", "shared.DDS"), Resolve(model, "moda/shared/SHARED.png"));
            Assert.Equal(Path.Combine(gameData, "ModA", "Other", "uniq.jpg"), Resolve(model, "uniq.mbm")); // the one file of that name in GameData
            Assert.Equal(Path.Combine(gameData, "ModA", "X", "dup.png"), Resolve(model, "dup")); // the file in the model's own top folder wins over ModB's
            Assert.Null(Resolve(model, "amb")); // two files of one name in two other folders: not guessed
            Assert.Equal(Path.Combine(gameData, "ModA", "Z", "mine.png"), Resolve(model, "mine")); // the model's own folder wins over a same-named file elsewhere
            Assert.Null(Resolve(model, "nothing"));
            // A replacement the part names, kept in a shared folder.
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["old"] = Path.Combine(gameData, "ModA", "Shared", "shared") };
            Assert.Equal(Path.Combine(gameData, "ModA", "Shared", "shared.DDS"), Resolve(model, "old", map), ignoreCase: true); // the name's case is the file system's
            // A stock model keeps the beside-the-model rule alone.
            Assert.Null(Resolve(Path.Combine(gameData, "Squad", "Parts", "s"), "uniq"));
            Assert.Equal(gameData, PartAssetResolver.GameDataRootOf(model));
            Assert.Null(PartAssetResolver.GameDataRootOf(TestTemp.Root));
        }
        finally
        {
            PartAssetResolver.Reset();
            Directory.Delete(root, true);
        }
    }

    /// <summary>The computed cube measured against a box and a cylinder-like prism built by hand: area, extent and a flat end's coefficient.</summary>
    [Fact]
    public void The_computed_cube_of_a_box_has_the_silhouette_areas_and_a_flat_coefficient()
    {
        // A 1 x 2 x 3 box (x, y, z) as 12 triangles in one mesh at the model root.
        float[] p =
        {
            0, 0, 0, 1, 0, 0, 1, 2, 0, 0, 2, 0,
            0, 0, 3, 1, 0, 3, 1, 2, 3, 0, 2, 3,
        };
        var quads = new[] { new[] { 0, 1, 2, 3 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 3, 2, 6, 7 }, new[] { 0, 3, 7, 4 }, new[] { 1, 2, 6, 5 } };
        var indices = new List<int>();
        foreach (var q in quads)
            indices.AddRange(new[] { q[0], q[1], q[2], q[0], q[2], q[3] });
        var mesh = new MeshData(p, new[] { new SubmeshData(indices.ToArray()) });
        var root = new ObjectNode("model", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, new[] { mesh }, Array.Empty<ObjectNode>());
        var extract = new ModelExtract("box", 5, new[] { mesh }, Array.Empty<MaterialData>(), Array.Empty<string>(), rootObject: root);
        var cube = ComputedDragCube.FromModel(extract, 1.0);
        Assert.NotNull(cube);
        Assert.Equal(1.0, cube!.Extent.X, 6);
        Assert.Equal(2.0, cube.Extent.Y, 6);
        Assert.Equal(3.0, cube.Extent.Z, 6);
        // Silhouettes: along X the face is 2 x 3, along Y 3 x 1, along Z 1 x 2 (the pixel grid costs a few percent).
        Assert.InRange(cube.Faces[0].Area, 5.6, 6.4);
        Assert.InRange(cube.Faces[2].Area, 2.8, 3.2);
        Assert.InRange(cube.Faces[4].Area, 1.9, 2.1);
        Assert.Equal(cube.Faces[0].Area, cube.Faces[1].Area, 9);
        // Every face of a box is flat to the flow: the Newtonian value is 1, so the stored one is the fit's value at 1.
        var flat = Math.Clamp(ComputedDragCube.CoefficientOffset + ComputedDragCube.CoefficientSlope, 0.05, 1.0);
        Assert.All(cube.Faces, f => Assert.InRange(f.Coefficient, flat - 1e-6, flat + 1e-6));
        Assert.Equal("Default", cube.Label);
    }
}
