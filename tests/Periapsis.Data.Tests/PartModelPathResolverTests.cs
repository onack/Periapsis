// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for <see cref="PartModelPathResolver"/> (plan 259). Install-backed tests return early without the install.
/// Their expected paths were written by hand from the stock folder listing and the part's config text, not produced by
/// the resolver. Stock has no part with a PART-level <c>model</c> key and none that needs the <c>_v2</c> fallback, so
/// those branches run on a throwaway GameData tree.
/// </summary>
public class PartModelPathResolverTests : IDisposable
{
    private readonly string _temp = Path.Combine(TestTemp.Root, "periapsis-model-path-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp))
            Directory.Delete(_temp, recursive: true);
    }

    private static ConfigNode Part(string body) =>
        ConfigParser.Parse("PART\n{\n" + body + "\n}\n").File!.Nodes.Single();

    private string Touch(params string[] segments)
    {
        var path = Path.Combine(new[] { _temp }.Concat(segments).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[] { 0 });
        return path;
    }

    private string GameData => Path.Combine(_temp, "GameData");

    // ----- Plan 2280: a first MODEL whose file the install lacks (the DMagic Universal Storage parts) -----

    [Fact]
    public void Missing_first_model_draws_the_first_later_block_whose_file_exists()
    {
        var own = Touch("GameData", "Dep", "Own", "modelOwn.mu");
        var part = Part("name = a\nMODEL\n{\nmodel = Missing/Wedge/model\n}\nMODEL\n{\nmodel = Dep/Own/modelOwn\nparent = Missing/Wedge/model\n}");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Dep"), GameData);

        Assert.Equal(own, r!.Value.Path);
        Assert.Equal("Dep/Own/modelOwn", r.Value.Reference);
        Assert.Equal(1, PartModelPathResolver.PrimaryModelIndex(part, GameData));
    }

    [Fact]
    public void Missing_first_model_with_no_present_block_keeps_the_named_path()
    {
        var part = Part("name = a\nMODEL\n{\nmodel = Missing/Wedge/model\n}\nMODEL\n{\nmodel = Dep/Gone/modelGone\n}");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Dep"), GameData);

        Assert.Equal(Path.Combine(GameData, "Missing", "Wedge", "model.mu"), r!.Value.Path);
        Assert.Equal("Missing/Wedge/model", r.Value.Reference);
        Assert.Equal(0, PartModelPathResolver.PrimaryModelIndex(part, GameData));
    }

    [Fact]
    public void Present_first_model_is_kept_even_when_a_later_block_exists()
    {
        var first = Touch("GameData", "Dep", "First", "modelFirst.mu");
        Touch("GameData", "Dep", "Second", "modelSecond.mu");
        var part = Part("name = a\nMODEL\n{\nmodel = Dep/First/modelFirst\n}\nMODEL\n{\nmodel = Dep/Second/modelSecond\n}");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Dep"), GameData);

        Assert.Equal(first, r!.Value.Path);
        Assert.Equal(0, PartModelPathResolver.PrimaryModelIndex(part, GameData));
    }

    // ----- Synthetic tree: branches stock does not exercise -----

    [Fact]
    public void Direct_model_key_is_gamedata_rooted_and_gets_mu_appended()
    {
        var expected = Touch("GameData", "Mod", "Parts", "Thing.mu");
        var part = Part("name = a\nmodel = Mod/Parts/Thing");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod"), GameData);

        Assert.Equal(expected, r!.Value.Path);
        Assert.Equal("Mod/Parts/Thing", r.Value.Reference);
        Assert.Equal(PartModelSource.Named, r.Value.Source);
    }

    [Fact]
    public void Direct_model_key_wins_over_MODEL_node_and_mesh()
    {
        var expected = Touch("GameData", "A", "direct.mu");
        Touch("GameData", "B", "inner.mu");
        Touch("GameData", "Mod", "legacy.mu");
        var part = Part("name = a\nmodel = A/direct\nMODEL\n{\nmodel = B/inner\n}\nmesh = legacy.mu");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod"), GameData);

        Assert.Equal(expected, r!.Value.Path);
    }

    [Fact]
    public void MODEL_node_wins_over_mesh_and_first_MODEL_with_a_model_key_is_used()
    {
        var expected = Touch("GameData", "B", "second.mu");
        Touch("GameData", "Mod", "legacy.mu");
        var part = Part("name = a\nMODEL\n{\nscale = 1,1,1\n}\nMODEL\n{\nmodel = B/second\n}\nMODEL\n{\nmodel = B/third\n}\nmesh = legacy.mu");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod"), GameData);

        Assert.Equal(expected, r!.Value.Path);
        Assert.Equal("B/second", r.Value.Reference);
    }

    [Fact]
    public void Mesh_key_is_relative_to_the_config_folder_and_gets_mu_appended_without_an_extension()
    {
        // Merged from Mesh_key_is_relative_to_the_config_folder and Mesh_key_without_extension_gets_mu_appended.
        var expected = Touch("GameData", "Mod", "Part", "shape.mu");
        var part = Part("name = a\nmesh = shape.mu");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod", "Part"), GameData);

        Assert.Equal(expected, r!.Value.Path);
        Assert.Equal(PartModelSource.Named, r.Value.Source);
        var bare = Part("name = a\nmesh = shape");
        Assert.Equal(expected, PartModelPathResolver.Resolve(bare, Path.Combine(GameData, "Mod", "Part"), GameData)!.Value.Path);
    }

    [Fact]
    public void Model_key_falls_back_to_v2_folder_and_file()
    {
        var expected = Touch("GameData", "Mod", "Cap_v2", "Cap_v2.mu");
        var part = Part("name = a\nMODEL\n{\nmodel = Mod/Cap/Cap\n}");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod"), GameData);

        Assert.Equal(expected, r!.Value.Path);
        Assert.Equal(PartModelSource.V2Fallback, r.Value.Source);
    }

    [Fact]
    public void Mesh_key_falls_back_to_v2_folder_and_file_keeping_the_extension()
    {
        var expected = Touch("GameData", "Mod", "Cap_v2", "body_v2.mu");
        var part = Part("name = a\nmesh = body.mu");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod", "Cap"), GameData);

        Assert.Equal(expected, r!.Value.Path);
        Assert.Equal(PartModelSource.V2Fallback, r.Value.Source);
    }

    [Fact]
    public void Mesh_key_falls_back_to_the_single_mu_in_the_config_folder_and_with_two_mu_files_keeps_the_named_path()
    {
        var expected = Touch("GameData", "Mod", "Part", "only.mu");
        Touch("GameData", "Mod", "Part", "texture.dds");
        var part = Part("name = a\nmesh = missing.mu");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod", "Part"), GameData);

        Assert.Equal(expected, r!.Value.Path);
        Assert.Equal(PartModelSource.SingleMuFallback, r.Value.Source);
        // Merged from Mesh_key_with_two_mu_files_and_no_match_returns_the_named_path (in its own folder).
        Touch("GameData", "Mod", "Part2", "one.mu");
        Touch("GameData", "Mod", "Part2", "two.mu");
        var two = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod", "Part2"), GameData);
        Assert.Equal(Path.Combine(GameData, "Mod", "Part2", "missing.mu"), two!.Value.Path);
        Assert.Equal(PartModelSource.Named, two.Value.Source);
    }

    [Fact]
    public void Model_key_with_nothing_on_disk_returns_the_named_path_and_a_part_without_a_model_reference_resolves_to_null()
    {
        Directory.CreateDirectory(GameData);
        var part = Part("name = a\nmodel = Mod/Gone");

        var r = PartModelPathResolver.Resolve(part, GameData, GameData);

        Assert.Equal(Path.Combine(GameData, "Mod", "Gone.mu"), r!.Value.Path);
        Assert.Equal(PartModelSource.Named, r.Value.Source);
        // Merged from Part_without_a_model_reference_resolves_to_null.
        Assert.Null(PartModelPathResolver.Resolve(Part("name = a\nMODEL\n{\nscale = 1,1,1\n}"), GameData, GameData));
    }

    [Fact]
    public void FindPartNode_searches_nested_nodes_by_name()
    {
        var file = ConfigParser.Parse("OUTER\n{\nPART\n{\nname = x\n}\nINNER\n{\nPART\n{\nname = y\nmesh = y.mu\n}\n}\n}\n").File!;

        var found = PartModelPathResolver.FindPartNode(file.Nodes, "y");

        Assert.Equal("y.mu", found!.GetValues("mesh")[0]);
        Assert.Null(PartModelPathResolver.FindPartNode(file.Nodes, "z"));
    }

    // ----- Real install: one stock part per branch, expected paths from the folder listing -----

    private static PartModelResolution? ResolveStock(string gameData, string cfgRelative, string partName)
    {
        var cfg = Path.Combine(gameData, cfgRelative);
        Assert.True(File.Exists(cfg), cfg);
        var file = ConfigParser.Parse(File.ReadAllText(cfg)).File!;
        var node = PartModelPathResolver.FindPartNode(file.Nodes, partName);
        Assert.NotNull(node);
        return PartModelPathResolver.Resolve(node!, Path.GetDirectoryName(cfg)!, gameData);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_MODEL_node_parts_resolve_to_the_listed_file_including_a_shared_assets_folder()
    {
        var root = KspCorpus.InstallRootRequired;
        var gd = Path.Combine(root, "GameData");

        // Squad/Parts/Command/mk1pod_v2/mk1Pod_v2.cfg: MODEL { model = Squad/Parts/Command/mk1pod_v2/Mk1Pod_v2 }
        var r = ResolveStock(gd, Path.Combine("Squad", "Parts", "Command", "mk1pod_v2", "mk1Pod_v2.cfg"), "mk1pod_v2");

        Assert.Equal(Path.Combine(gd, "Squad", "Parts", "Command", "mk1pod_v2", "Mk1Pod_v2.mu"), r!.Value.Path);
        Assert.Equal(PartModelSource.Named, r.Value.Source);
        Assert.True(File.Exists(r.Value.Path));
        // Merged from Stock_MODEL_node_part_with_a_shared_assets_folder_resolves_there.
        // Squad/Parts/Coupling/Decoupler_0.cfg: MODEL { model = Squad/Parts/Coupling/Assets/Decoupler_0 }
        var shared = ResolveStock(gd, Path.Combine("Squad", "Parts", "Coupling", "Decoupler_0.cfg"), "Decoupler_0");

        Assert.Equal(Path.Combine(gd, "Squad", "Parts", "Coupling", "Assets", "Decoupler_0.mu"), shared!.Value.Path);
        Assert.True(File.Exists(shared.Value.Path));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_mesh_key_parts_resolve_beside_their_config_or_to_the_single_mu_in_their_folder()
    {
        var root = KspCorpus.InstallRootRequired;
        var gd = Path.Combine(root, "GameData");

        // Squad/Parts/Aero/aerodynamicNoseCone/aerodynamicNoseCone.cfg: mesh = aerodynamicNoseCone.mu
        var r = ResolveStock(gd, Path.Combine("Squad", "Parts", "Aero", "aerodynamicNoseCone", "aerodynamicNoseCone.cfg"), "noseCone");

        Assert.Equal(Path.Combine(gd, "Squad", "Parts", "Aero", "aerodynamicNoseCone", "aerodynamicNoseCone.mu"), r!.Value.Path);
        Assert.Equal(PartModelSource.Named, r.Value.Source);
        // Merged from Stock_mesh_key_that_does_not_resolve_uses_the_single_mu_in_its_folder.
        // Squad/Parts/Command/MpoProbe/MpoProbe.cfg: mesh = MPO_Probe.mu, but the folder holds only MpoProbe.mu
        var single = ResolveStock(gd, Path.Combine("Squad", "Parts", "Command", "MpoProbe", "MpoProbe.cfg"), "MpoProbe");

        Assert.Equal(Path.Combine(gd, "Squad", "Parts", "Command", "MpoProbe", "MpoProbe.mu"), single!.Value.Path);
        Assert.Equal(PartModelSource.SingleMuFallback, single.Value.Source);
        Assert.Equal("MPO_Probe.mu", single.Value.Reference);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_prebuilt_part_without_a_model_resolves_to_null()
    {
        var root = KspCorpus.InstallRootRequired;
        var gd = Path.Combine(root, "GameData");

        Assert.Null(ResolveStock(gd, Path.Combine("Squad", "Parts", "Prebuilt", "flag.cfg"), "flag"));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_stock_part_that_names_a_model_resolves_to_an_existing_file_except_the_removed_v1_models()
    {
        var root = KspCorpus.InstallRootRequired;
        var gd = Path.Combine(root, "GameData");

        var total = 0;
        var noModel = 0;
        var existing = 0;
        var missing = new System.Collections.Generic.List<string>();
        foreach (var cfg in Directory.GetFiles(gd, "*.cfg", SearchOption.AllDirectories))
        {
            var file = ConfigParser.Parse(File.ReadAllText(cfg)).File;
            if (file is null) continue;
            foreach (var node in file.Nodes.Where(n => n.Name == PartDefinition.NodeName))
            {
                total++;
                var r = PartModelPathResolver.Resolve(node, Path.GetDirectoryName(cfg)!, gd);
                if (r is null) noModel++;
                else if (File.Exists(r.Value.Path)) existing++;
                else missing.Add(node.GetValues("name").FirstOrDefault() + " (" + Path.GetRelativePath(gd, cfg) + ")");
            }
        }

        // Measured on this install: 565 parts, 15 name no model (the EVA kerbals and the flag), 7 name a model the
        // install no longer holds (all under Squad/zDeprecated, the v1 parts), 543 resolve to an existing file.
        Assert.Equal(total, noModel + existing + missing.Count);
        Assert.All(missing, m => Assert.Contains("zDeprecated", m));
        Assert.Equal(15, noModel);
        Assert.Equal(7, missing.Count);
        Assert.Equal(543, existing);
    }

    // ----- Plan 444: several MODEL blocks and a base variant that shows only one model's objects -----

    private string WriteModel(string name, params string[] objectNames)
    {
        var path = Path.Combine(GameData, "Mod", name + ".mu");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new List<byte>();
        foreach (var o in objectNames)
        {
            bytes.Add((byte)o.Length);
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(o));
        }
        File.WriteAllBytes(path, bytes.ToArray());
        return path;
    }

    private const string TwoModelsWithVariants =
        "name = a\nMODEL\n{\nmodel = Mod/foam\n}\nMODEL\n{\nmodel = Mod/cover\n}\n"
        + "MODULE\n{\nname = ModulePartVariants\nbaseVariant = White\n"
        + "VARIANT\n{\nname = White\nGAMEOBJECTS\n{\nfoamCone = false\nnose = true\n}\n}\n"
        + "VARIANT\n{\nname = Orange\nGAMEOBJECTS\n{\nfoamCone = true\nnose = false\n}\n}\n}";

    [Fact]
    public void Base_variant_objects_pick_the_MODEL_that_holds_them_and_the_first_wins_when_both_or_neither_is_listed()
    {
        // Merged from Base_variant_objects_in_the_second_MODEL_select_it, Base_variant_objects_in_the_first_MODEL_keep_the_first and
        // A_first_MODEL_that_names_no_listed_object_is_kept_when_later_models_hold_the_shown_ones. Each step rewrites the two files.
        // The second MODEL holds the base variant's objects: it is the one picked.
        WriteModel("foam", "foamCone", "foamCol");
        var cover = WriteModel("cover", "nose", "collider");
        var r = PartModelPathResolver.Resolve(Part(TwoModelsWithVariants), Path.Combine(GameData, "Mod"), GameData);
        Assert.Equal(cover, r!.Value.Path);

        // The first MODEL holds them too: the first is kept.
        var first = WriteModel("foam", "nose", "foamCone");
        WriteModel("cover", "nose", "collider");
        r = PartModelPathResolver.Resolve(Part(TwoModelsWithVariants), Path.Combine(GameData, "Mod"), GameData);
        Assert.Equal(first, r!.Value.Path);

        // An engine plate: the plate is the first model, the shrouds the variants switch are the later ones.
        var plate = WriteModel("foam", "plateMesh");
        WriteModel("cover", "nose");
        r = PartModelPathResolver.Resolve(Part(TwoModelsWithVariants), Path.Combine(GameData, "Mod"), GameData);
        Assert.Equal(plate, r!.Value.Path);
    }

    [Fact]
    public void Several_MODELs_without_variants_still_use_the_first()
    {
        var first = WriteModel("foam", "foamCone");
        WriteModel("cover", "nose");
        var part = Part("name = a\nMODEL\n{\nmodel = Mod/foam\n}\nMODEL\n{\nmodel = Mod/cover\n}");

        var r = PartModelPathResolver.Resolve(part, Path.Combine(GameData, "Mod"), GameData);

        Assert.Equal(first, r!.Value.Path);
    }
}
