// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>Plan 280: the part material rule. Expected values are written out by hand.</summary>
public class PartMaterialRulesTests
{
    private static MaterialData Material(MaterialFamily family, params MaterialProperty[] properties) =>
        new("m", "shader", properties, null, family);

    private static MaterialProperty Colour(string name, float r, float g, float b, float a) => new(name, MaterialPropertyKind.Color, new[] { r, g, b, a });

    [Theory]
    [InlineData(MaterialFamily.Opaque, PartSurfaceMode.Opaque)]
    [InlineData(MaterialFamily.Cutout, PartSurfaceMode.AlphaScissor)]
    [InlineData(MaterialFamily.Transparent, PartSurfaceMode.AlphaBlend)]
    [InlineData(MaterialFamily.Additive, PartSurfaceMode.Additive)]
    [InlineData(MaterialFamily.Unlit, PartSurfaceMode.Unlit)]
    [InlineData(MaterialFamily.DepthMask, PartSurfaceMode.DepthMask)]
    public void The_family_picks_the_mode(MaterialFamily family, PartSurfaceMode expected) =>
        Assert.Equal(expected, PartMaterialRules.Describe(Material(family)).Mode);

    [Fact]
    public void A_light_flare_is_additive_with_the_tint_it_names_and_an_additive_surface_without_one_is_half_grey()
    {
        // The landing gear flare: family Additive, a _TintColor and no _Color.
        var surface = PartMaterialRules.Describe(Material(MaterialFamily.Additive, Colour("_TintColor", 1f, 0.9f, 0.8f, 0.5f)));
        Assert.Equal(PartSurfaceMode.Additive, surface.Mode);
        Assert.Equal(0.9f, surface.Tint[1], 1e-6f);
        Assert.Equal(0.5f, surface.Tint[3], 1e-6f);
        // Merged from An_additive_surface_without_a_tint_takes_the_particle_default_of_half_grey.
        var untinted = PartMaterialRules.Describe(Material(MaterialFamily.Additive));
        Assert.All(untinted.Tint, v => Assert.Equal(0.5f, v, 1e-6f));
    }

    [Fact]
    public void An_unlit_surface_takes_the_emissive_colour_when_it_has_no_tint()
    {
        var surface = PartMaterialRules.Describe(Material(MaterialFamily.Unlit, Colour("_EmissiveColor", 0.2f, 0.3f, 0.4f, 1f)));
        Assert.Equal(0.3f, surface.Tint[1], 1e-6f);
    }

    [Fact]
    public void The_emissive_colour_applies_only_with_an_emissive_texture_to_mask_it_and_the_cutoff_is_read_with_a_half_default()
    {
        // Merged from The_cutoff_is_read_and_defaults_to_one_half.
        Assert.Equal(0.5f, PartMaterialRules.Describe(Material(MaterialFamily.Cutout)).Cutoff, 1e-6f);
        var set = PartMaterialRules.Describe(Material(MaterialFamily.Cutout, new MaterialProperty("_Cutoff", MaterialPropertyKind.Scalar, new[] { 0.25f })));
        Assert.Equal(0.25f, set.Cutoff, 1e-6f);

        var colour = Colour("_EmissiveColor", 1f, 0f, 0f, 1f);
        Assert.Null(PartMaterialRules.Describe(Material(MaterialFamily.Opaque, colour)).EmissiveColor);
        var masked = PartMaterialRules.Describe(Material(MaterialFamily.Opaque, colour, new MaterialProperty("_Emissive", MaterialPropertyKind.Texture, null, 2)));
        Assert.NotNull(masked.EmissiveColor);
        Assert.Equal(1f, masked.EmissiveColor![0], 1e-6f);
    }
}
