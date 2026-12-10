// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1561 (docs/31 section 6): the install's planted-flag prefab, its deployment clip and the part's own numbers about it.</summary>
[Trait("Tier", "Install")]
public class FlagModelReaderTests
{
    private static IEnumerable<ObjectNode> All(ObjectNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var deeper in All(child))
                yield return deeper;
    }

    [InstallFact]
    public void Install_the_flag_prefab_has_a_pole_a_skinned_cloth_and_a_deployment_clip()
    {
        var data = Path.Combine(KspCorpus.InstallRootRequired, "KSP_x64_Data");
        var flag = FlagModelReader.Read(data);
        Assert.NotNull(flag);
        var nodes = All(flag!.Model.RootNode!).ToList();

        // The clip: one, named as the data names it, 102 curves, 10.375 s, played by the animation component on its own.
        Assert.Equal(FlagModelReader.PlantClipName, flag.PlantClip.Name);
        Assert.Equal(102, flag.PlantClip.Curves.Count);
        Assert.Equal(10.375, flag.PlantClip.Length, 3);
        Assert.True(flag.AnimationOwner.Animation!.PlayAutomatically);
        Assert.Same(flag.PlantClip, flag.AnimationOwner.Animation.DefaultClip);
        Assert.False(flag.AnimationOwner.Animation.Loops, "the deployment plays once");

        // Every curve names an object of the prefab below the animation's owner.
        var paths = new HashSet<string>(StringComparer.Ordinal);
        void Collect(ObjectNode node, string path)
        {
            foreach (var child in node.Children)
            {
                var p = path.Length == 0 ? child.Name : path + "/" + child.Name;
                paths.Add(p);
                Collect(child, p);
            }
        }
        Collect(flag.AnimationOwner, "");
        var unbound = flag.PlantClip.Curves.Count(c => !paths.Contains(c.Path));
        Assert.Equal(0, unbound);

        // The cloth is the skinned mesh_flag (24 bones); the pole pieces are meshes too.
        var cloth = nodes.Single(n => n.Name == "mesh_flag");
        Assert.NotNull(cloth.Meshes.Single().Skin);
        Assert.Equal(24, cloth.Meshes.Single().Skin!.BoneNames.Length);
        Assert.Contains(nodes, n => n.Name == "mesh_poleA" && n.Meshes.Count == 1);

        // One enabled collider: the pole's capsule, radius 0.1 m and height 1.0 m; the cloth's box is disabled.
        var capsule = nodes.Single(n => n.CapsuleCollider is not null).CapsuleCollider!.Value;
        Assert.True(capsule.Common.Enabled);
        Assert.Equal(0.1, capsule.Radius, 3);
        Assert.Equal(1.0, capsule.Height, 3);
        Assert.False(nodes.Single(n => n.BoxCollider is not null).BoxCollider!.Value.Common.Enabled);

        // The flag part names its cloth object and a one-second visibility delay.
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(KspCorpus.InstallRootRequired, "GameData")).Catalogue;
        var site = FlagSiteData.Read(catalogue);
        Assert.NotNull(site);
        Assert.Equal(1.0, site!.DeployVisibilityDelaySeconds, 6);
        Assert.Equal(new[] { "mesh_flag" }, site.ClothObjectNames);
    }
}
