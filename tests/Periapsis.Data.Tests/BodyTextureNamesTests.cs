// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for <see cref="BodyTextureNames"/> (plan 259). Expected names are written out by hand from docs/14 §7.12, not
/// derived from the table. The install-backed test returns early without the install.
/// </summary>
public class BodyTextureNamesTests
{
    [Fact]
    public void Star_has_no_entry_and_every_other_stock_body_has_one()
    {
        Assert.False(BodyTextureNames.TryGet(1, out _));
        for (var id = 2; id <= 17; id++)
            Assert.True(BodyTextureNames.TryGet(id, out var names), "body id " + id);
        Assert.False(BodyTextureNames.TryGet(18, out _));
        Assert.Equal(16, BodyTextureNames.All.Count);
    }

    [Fact]
    public void Ids_are_the_stock_body_ids()
    {
        foreach (var id in BodyTextureNames.All.Keys)
            Assert.Contains(id, StockBodyConfigGenerator.BodyIdByName.Values);
    }

    [Theory]
    [InlineData(2, "moho01", "moho02")]
    [InlineData(7, "NewMunSurfaceMap00", "NormalMap")]
    [InlineData(8, "Duna [Albedo]", "Duna5_01")]
    [InlineData(17, "snowydwarfplanet00", "snowydwarfplanet01")]
    public void Diffuse_and_normal_names_match_the_documented_scaled_space_textures(int id, string diffuse, string normal)
    {
        Assert.True(BodyTextureNames.TryGet(id, out var names));
        Assert.Equal(new[] { diffuse }, names.Diffuse);
        Assert.Equal(new[] { normal }, names.Normal);
    }

    [Theory]
    [InlineData(6, "NewMunSurfaceMapDiffuse")]
    [InlineData(9, "desertplanetmoon00")]
    public void Bodies_without_a_normal_map_have_an_empty_normal_list(int id, string diffuse)
    {
        Assert.True(BodyTextureNames.TryGet(id, out var names));
        Assert.Equal(new[] { diffuse }, names.Diffuse);
        Assert.Empty(names.Normal);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_listed_name_exists_in_the_install_texture_catalogue()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var catalogue = BodyTextureCatalog.Build(data);

        var missing = new System.Collections.Generic.List<string>();
        var checkedCount = 0;
        foreach (var (id, names) in BodyTextureNames.All)
        {
            foreach (var name in names.Diffuse.Concat(names.Normal))
            {
                checkedCount++;
                if (catalogue.FindFirst(name) is null)
                    missing.Add(id + ":" + name);
            }
        }

        Assert.True(missing.Count == 0, $"{missing.Count} of {checkedCount} names not in the catalogue: {string.Join(", ", missing)}");
    }
}
