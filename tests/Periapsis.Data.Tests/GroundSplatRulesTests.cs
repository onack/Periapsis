// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>Plan 280: the ground splat family's shared rules. Expected values are written out by hand, not derived from the rules.</summary>
public class GroundSplatRulesTests
{
    private static MaterialProperty Scalar(string name, float value) => new(name, MaterialPropertyKind.Scalar, new[] { value });

    private static MaterialProperty Colour(string name, float r, float g, float b, float a) => new(name, MaterialPropertyKind.Color, new[] { r, g, b, a });

    [Fact]
    public void A_material_naming_a_blend_mask_texture_is_of_the_family_and_one_without_is_not()
    {
        var splat = new[] { new MaterialProperty("_BlendMaskTexture", MaterialPropertyKind.Texture, null, 0), Scalar("_Cutoff", 0.5f) };
        var plain = new[] { new MaterialProperty("_MainTex", MaterialPropertyKind.Texture, null, 0) };
        // The name alone is not enough: the same name as a scalar is another thing.
        var scalarOnly = new[] { Scalar("_BlendMaskTexture", 1f) };
        Assert.True(GroundSplatRules.IsSplat(splat));
        Assert.False(GroundSplatRules.IsSplat(plain));
        Assert.False(GroundSplatRules.IsSplat(scalarOnly));
    }

    [Fact]
    public void Read_takes_the_install_values_of_the_launch_pad_ground()
    {
        // The values the launch pad ground material carries in the install (plan 280 diagnosis).
        var p = GroundSplatRules.Read(new[]
        {
            Scalar("_Tiling", 0.3f), Scalar("_NearGrassTiling", 0.15f), Scalar("_FarGrassTiling", 0.0005f), Scalar("_Cutoff", 0.5f),
            Scalar("_FarGrassBlendDistance", 300f), Scalar("_steepPow", 5f),
            Colour("_Color", 0.64f, 0.73f, 0.17f, 0.73f), Colour("_GrassColor", 0.6f, 0.63f, 0.41f, 1f), Colour("_TarmacColor", 1f, 1f, 1f, 1f),
        });
        Assert.Equal(0.3f, p.Tiling, 1e-6f);
        Assert.Equal(0.15f, p.NearGrassTiling, 1e-6f);
        Assert.Equal(0.0005f, p.FarGrassTiling, 1e-7f);
        Assert.Equal(300f, p.FarGrassBlendDistance, 1e-4f);
        Assert.Equal(0.73f, p.Color[1], 1e-6f);
        Assert.Equal(0.41f, p.GrassColor[2], 1e-6f);
    }

    [Fact]
    public void A_missing_property_keeps_its_default()
    {
        var p = GroundSplatRules.Read(new MaterialProperty[0]);
        Assert.Equal(1f, p.Tiling, 1e-6f);
        Assert.Equal(0.5f, p.Cutoff, 1e-6f);
        Assert.Equal(125f, p.FarGrassBlendDistance, 1e-4f);
        Assert.Equal(1f, p.GrassColor[0], 1e-6f);
        Assert.Equal(1f, p.TarmacColor[3], 1e-6f);
    }

    [Theory]
    [InlineData(0.0f, 0.0f)]
    [InlineData(0.45f, 0.0f)]   // the lower edge of the soft band
    [InlineData(0.5f, 0.5f)]    // the cutoff itself: half way
    [InlineData(0.525f, 0.84375f)] // 3 t^2 - 2 t^3 at t = 0.75: 1.6875 - 0.84375
    [InlineData(0.55f, 1.0f)]   // the upper edge
    public void Split_is_a_smooth_step_across_the_cutoff(float mask, float expected) =>
        Assert.Equal(expected, GroundSplatRules.Split(mask, 0.5f), 1e-5f);

    [Theory]
    [InlineData(0f, 125f, 0f)]
    [InlineData(62.5f, 125f, 0.5f)]
    [InlineData(300f, 125f, 1f)]
    [InlineData(10f, 0f, 1f)] // a zero blend distance is guarded, not a division by zero
    public void The_far_grass_weight_rises_linearly_to_the_blend_distance(float distance, float blend, float expected) =>
        Assert.Equal(expected, GroundSplatRules.FarGrassWeight(distance, blend), 1e-5f);

    [Fact]
    public void Blend_tints_only_the_grass_with_the_terrain_colour()
    {
        // Pure grass (split 0), near only: 0.5 * 0.6 * 0.8 = 0.24. The terrain colour does not touch the tarmac:
        // pure tarmac (split 1): 0.7 * 0.9 = 0.63 whatever the terrain colour is.
        Assert.Equal(0.24f, GroundSplatRules.BlendChannel(0.5f, 0.1f, 0f, 0.7f, 0f, 0.6f, 0.8f, 0.9f), 1e-6f);
        Assert.Equal(0.63f, GroundSplatRules.BlendChannel(0.5f, 0.1f, 0f, 0.7f, 1f, 0.6f, 0.8f, 0.9f), 1e-6f);
        // Far weight 1 takes the far grass: 0.1 * 1 * 1 = 0.1. Split half way: halfway between 0.1 and 0.7.
        Assert.Equal(0.1f, GroundSplatRules.BlendChannel(0.5f, 0.1f, 1f, 0.7f, 0f, 1f, 1f, 1f), 1e-6f);
        Assert.Equal(0.4f, GroundSplatRules.BlendChannel(0.5f, 0.1f, 1f, 0.7f, 0.5f, 1f, 1f, 1f), 1e-6f);
    }
}
