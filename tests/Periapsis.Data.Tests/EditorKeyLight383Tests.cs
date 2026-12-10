// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

/// <summary>Plan 383: the editor's key lights (which lamp, the oblique spot, energies) and the shadow profile per graphics level, with hand-worked values.</summary>
public class EditorKeyLight383Tests
{
    private static EditorKeptLight Light(string name, int type, float intensity, float range, double x, double y, double z, double fx = 0, double fy = -1, double fz = 0, float spot = 60f)
    {
        var node = new ObjectNode(name, new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, Array.Empty<MeshData>(), Array.Empty<ObjectNode>(),
            light: new LightData { Type = type, Enabled = true, Intensity = intensity, Range = range, SpotAngle = spot });
        return new EditorKeptLight(node, false, x, y, z, fx, fy, fz);
    }

    private static void Near(double expected, double actual, double eps = 1e-6) =>
        Assert.True(Math.Abs(expected - actual) < eps, $"expected {expected}, got {actual}");

    [Fact]
    public void A_key_light_is_a_spot_above_the_build_aimed_down_at_it_within_reach_and_the_strongest_goes_first()
    {
        var lights = new[]
        {
            Light("point", 2, 9f, 50f, 0, 20, 0),                                  // not a spot
            Light("sideways", 0, 9f, 50f, 0, 20, 0, 1, 0, 0),                      // aimed across the room
            Light("below", 0, 9f, 50f, 0, 2, 0, 0, -1, 0),                         // under the anchor (8)
            Light("sun", 0, 9f, 1000f, 400, 450, 0, -0.6, -0.8, 0, 105f),          // 450 m up: not a lamp of the room
            Light("weak", 0, 1f, 60f, 0, 24, 0),                                   // 16 m up
            Light("strong", 0, 4f, 60f, 6, 24, 0),                                 // 16 m up, 6 m aside
            Light("narrow", 0, 9f, 60f, 0, 24, 0, 0, -1, 0, 10f),                // narrow 5 degree half cone, but straight above the centre
        };
        // The anchor is at 8 m; the narrow lamp stands straight above, so it still covers the centre and is the strongest.
        var picked = EditorLightRules.KeyLightIndices(lights, 8, 5).Select(i => lights[i].Node.Name).ToArray();
        Assert.Equal(new[] { "narrow" }, picked.Take(1).ToArray());
        Assert.DoesNotContain("point", picked);
        Assert.DoesNotContain("sideways", picked);
        Assert.DoesNotContain("below", picked);
        Assert.DoesNotContain("sun", picked);
        Assert.Contains("strong", picked);
    }

    [Fact]
    public void A_second_key_light_must_stand_apart_from_the_first_and_the_count_is_capped()
    {
        var lights = new[]
        {
            Light("a", 0, 4f, 60f, 0, 24, 0),
            Light("a-twin", 0, 3.9f, 60f, 1, 24, 0),   // 1 m from a: the same shadow, skipped
            Light("b", 0, 3f, 60f, 8, 24, 0),
        };
        Assert.Equal(new[] { "a", "b" }, EditorLightRules.KeyLightIndices(lights, 8, 2).Select(i => lights[i].Node.Name).ToArray());
        Assert.Equal(new[] { "a" }, EditorLightRules.KeyLightIndices(lights, 8, 1).Select(i => lights[i].Node.Name).ToArray());
        Assert.Empty(EditorLightRules.KeyLightIndices(Array.Empty<EditorKeptLight>(), 8, 2));
    }

    [Fact]
    public void A_key_lights_energy_is_a_quarter_of_the_authored_one_between_the_limits_and_the_ambient_was_lowered_so_the_key_lights_carry_the_form()
    {
        Near(0.875, EditorLightRules.KeyEnergy(3.5));
        Near(0.425, EditorLightRules.KeyEnergy(1.7));
        Near(EditorLightRules.KeyEnergyMin, EditorLightRules.KeyEnergy(0.2));
        Near(EditorLightRules.KeyEnergyMax, EditorLightRules.KeyEnergy(40.0));

        Assert.True(EditorLightRules.AmbientEnergy < 0.5, "plan 318's 0.75 filled every shadow");
        Assert.True(EditorLightRules.AmbientEnergy > 0.0);
        Assert.Equal(0.0, EditorLightRules.KeyAttenuation);
    }

    [Fact]
    public void The_oblique_key_stands_on_the_lamps_bearing_at_fifty_degrees_aimed_at_the_centre()
    {
        var volume = new BuildVolume { ExtentX = 3, ExtentY = 11, ExtentZ = 3 };
        // Bearing (-3, 4) normalised (-0.6, 0.8); distance 20 (inside 12..24); the reach is max(3, 3, 5.5) = 5.5.
        var key = EditorLightRules.ObliqueKey(volume, 46, -3, 4, 20)!;
        var horizontal = 20 * Math.Cos(50 * Math.PI / 180);
        Near(-0.6 * horizontal, key.X);
        Near(0.8 * horizontal, key.Z);
        Near(46 + 20 * Math.Sin(50 * Math.PI / 180), key.Y);
        Near(60, key.Range);
        Near(EditorLightRules.ObliqueKeyEnergy, key.Energy);
        Near(Math.Atan2(5.5 * 1.25, 20) * 180 / Math.PI, key.HalfAngle);
        Assert.Equal("KeyOblique", key.Name);
    }

    [Fact]
    public void The_oblique_key_keeps_its_distance_inside_the_halls_and_takes_a_default_bearing_over_an_overhead_lamp()
    {
        var volume = new BuildVolume { ExtentX = 3, ExtentY = 11, ExtentZ = 3 };
        Near(24 * 3, EditorLightRules.ObliqueKey(volume, 0, 1, 0, 90)!.Range);                  // capped at 24
        Near(12 * 3, EditorLightRules.ObliqueKey(volume, 0, 1, 0, 2)!.Range);                   // at least 12
        var wide = new BuildVolume { ExtentX = 20, ExtentY = 4, ExtentZ = 6 };
        Near(40 * 3, EditorLightRules.ObliqueKey(wide, 0, 1, 0, 12)!.Range);                    // never nearer than twice the reach
        var over = EditorLightRules.ObliqueKey(volume, 0, 0, 0, 20)!;                           // no horizontal offset: the default bearing
        Assert.True(over.X < 0 && over.Z > 0);
        Assert.Null(EditorLightRules.ObliqueKey(null, 0, 1, 0, 20));
    }

    [Fact]
    public void The_shadow_profile_follows_the_graphics_level_and_off_keeps_one_hard_key_shadow()
    {
        var off = EditorLightRules.ShadowProfile(GraphicsSettings.ShadowQualityOff);
        var low = EditorLightRules.ShadowProfile(GraphicsSettings.ShadowQualityLow);
        var medium = EditorLightRules.ShadowProfile(GraphicsSettings.ShadowQualityMedium);
        var high = EditorLightRules.ShadowProfile(GraphicsSettings.ShadowQualityHigh);
        Assert.Equal(low, off);
        Assert.Equal(new EditorShadowProfile(1, false, 1024), low);
        Assert.Equal(new EditorShadowProfile(2, true, 2048), medium);
        Assert.Equal(new EditorShadowProfile(2, true, EditorLightRules.MaxShadowMapTexels), high); // High's 4096 is capped
    }

}
