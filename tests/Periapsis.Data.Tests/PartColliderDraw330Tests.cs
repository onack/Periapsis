// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 330: collider objects carry a mesh but no renderer, and are not drawn (the Terrier's grey shell round the bell).</summary>
public class PartColliderDraw330Tests
{
    private readonly ITestOutputHelper _out;
    public PartColliderDraw330Tests(ITestOutputHelper o) => _out = o;

    private static MeshData Mesh(bool collision = false, int[]? own = null) =>
        new(new float[9], new[] { new SubmeshData(new[] { 0, 1, 2 }) }, materialIndices: own, isCollision: collision);

    [Theory]
    [InlineData("COL_BELL", true)]
    [InlineData("WingCOL2", true)]
    [InlineData("ColDoor 9", true)]
    [InlineData("COL 1", true)]
    [InlineData("collider_circle", true)]
    [InlineData("Seat_Left", true)]
    [InlineData("focus_W3", true)]
    [InlineData("Anchor", true)]
    [InlineData("Bell", false)]
    [InlineData("Toroid", false)]
    [InlineData("DrillBody", false)]
    public void Collider_names(string name, bool expected) => Assert.Equal(expected, PartMaterialRules.LooksLikeCollider(name));

    [Fact]
    public void Rules()
    {
        // A mesh next to a collision mesh with no renderer list: not drawn.
        var render = Mesh();
        Assert.False(PartMaterialRules.IsRendered("anything", null, new[] { Mesh(true), render }, render));
        // A name that says collider, no renderer list: not drawn.
        Assert.False(PartMaterialRules.IsRendered("COL_Toroid", null, new[] { render }, render));
        // A renderer list wins over the name.
        Assert.True(PartMaterialRules.IsRendered("COL_Toroid", new[] { 0 }, new[] { render }, render));
        // Plan 1472: an object with no renderer list draws nothing, whatever its name (a mesh filter alone: a gear's helper boxes); a flat mesh list with no object keeps the old rule.
        Assert.False(PartMaterialRules.IsRendered("DrillBody", null, new[] { render }, render));
        Assert.False(PartMaterialRules.IsRendered("Cube", null, new[] { render }, render));
        Assert.True(PartMaterialRules.IsRendered(null, null, new[] { render }, render));
        // The collision mesh itself never.
        Assert.False(PartMaterialRules.IsRendered("Bell", new[] { 0 }, new[] { Mesh(true) }, Mesh(true)));
        // Merged from A_plain_mesh_beside_a_skinned_one_with_no_material_list_is_not_drawn (plan 664: the large drill's
        // DrillBody has a skinned mesh and a plain mesh with no renderer; only the skinned one is drawn).
        var plain = Mesh();
        var skinned = new MeshData(new float[9], new[] { new SubmeshData(new[] { 0, 1, 2 }) }, isSkinned: true);
        var both = new[] { plain, skinned };
        Assert.False(PartMaterialRules.IsRendered("DrillBody", null, both, plain));
        Assert.True(PartMaterialRules.IsRendered("DrillBody", null, both, skinned));
        // With a renderer's material list of its own, the plain mesh is drawn as before.
        Assert.True(PartMaterialRules.IsRendered("DrillBody", new[] { 0 }, both, plain));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Terrier_draws_its_bell_and_not_its_colliders()
    {
        var root = KspCorpus.InstallRootRequired;
        var e = InstallCache.MuExtract(Path.Combine(root, "GameData/Squad/Parts/Engine/liquidEngineLV-909_v2/TerrierV2.mu"));
        var drawn = new List<string>();
        var stack = new Stack<ObjectNode>();
        stack.Push(e.RootObject!);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            foreach (var c in n.Children) stack.Push(c);
            foreach (var m in n.Meshes)
                if (PartMaterialRules.IsRendered(n.Name, n.MaterialIndices, n.Meshes, m))
                    drawn.Add(n.Name ?? "");
        }
        Assert.Contains("Bell", drawn);
        Assert.Contains("Engine", drawn);
        Assert.DoesNotContain("COL_BELL", drawn);
        Assert.DoesNotContain("COL_Toroid", drawn);
    }

    /// <summary>The editor and any craft with no saved selection pass no variant name; the default variant must then hide the tall shroud and the long truss (plan 330).</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Terrier_default_variant_hides_the_other_variants_objects()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var def = catalogue.ByName["liquidEngine3_v2"];
        var variants = PartVariantsData.ReadPart(def);
        Assert.NotNull(variants);
        var shrouds = new HashSet<string> { "ShortShroud", "TallShroud" };
        var visible = PartVariantsData.VisibleObjects(variants!, null, shrouds).ToDictionary(p => p.Key, p => p.Value);
        _out.WriteLine(string.Join(", ", visible.Select(p => p.Key + "=" + p.Value)));
        Assert.False(visible["TallShroud"]);
        Assert.False(visible["LgTruss"]);
        Assert.True(visible["Toroid"]);
        Assert.True(visible["SmTruss"]);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_census()
    {
        var root = KspCorpus.InstallRootRequired;
        int meshes = 0, hidden = 0, stillNoList = 0;
        foreach (var f in Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories))
        {
            ModelExtract e;
            try { e = InstallCache.MuExtract(f); } catch { continue; }
            if (e.RootObject == null) continue;
            var stack = new Stack<ObjectNode>();
            stack.Push(e.RootObject);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                foreach (var c in n.Children) stack.Push(c);
                foreach (var m in n.Meshes)
                {
                    if (m.IsCollision) continue;
                    meshes++;
                    var noList = !m.IsSkinned && (n.MaterialIndices == null || n.MaterialIndices.Count == 0) && m.MaterialIndices is not { Length: > 0 };
                    if (!PartMaterialRules.IsRendered(n.Name, n.MaterialIndices, n.Meshes, m)) hidden++;
                    else if (noList) stillNoList++;
                }
            }
        }
        _out.WriteLine($"render meshes {meshes}; now hidden {hidden}; renderer-less but still drawn {stillNoList}");
        Assert.True(hidden > 0);
        Assert.True(stillNoList <= 1, "at most one renderer-less mesh may stay drawn (plan 664 dropped DrillBody's plain mesh)");
    }
}
