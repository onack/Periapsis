// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>Plan 318: the editor interior's light selection, unit conversion and key rig, with hand-worked values.</summary>
public class EditorLightRulesTests
{
    private static EditorKeptLight Light(string name, int type, float intensity, float range, double x, double y, double z, double fx = 0, double fy = -1, double fz = 0, float spot = 60f)
    {
        var node = new ObjectNode(name, new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, Array.Empty<MeshData>(), Array.Empty<ObjectNode>(),
            light: new LightData { Type = type, Enabled = true, Intensity = intensity, Range = range, SpotAngle = spot });
        return new EditorKeptLight(node, false, x, y, z, fx, fy, fz);
    }

    private static void Near(double expected, double actual, double eps = 1e-9) =>
        Assert.True(Math.Abs(expected - actual) < eps, $"expected {expected}, got {actual}");

    [Fact]
    public void Units_are_converted_by_the_stated_factors_and_emission_is_a_fifth_of_the_authored_scalar_up_to_two()
    {
        Near(2.5, EditorLightRules.Energy(2.5));
        Near(0, EditorLightRules.Energy(-1));
        Near(10, EditorLightRules.RangeOf(0f));
        Near(22, EditorLightRules.RangeOf(22f));
        Near(41, EditorLightRules.SpotHalfAngle(82f));   // the file stores the full angle
        Near(15, EditorLightRules.SpotHalfAngle(0f));
        Near(89, EditorLightRules.SpotHalfAngle(400f));
        Near(1, EditorLightRules.SpotHalfAngle(0.5f));
        Assert.True(EditorLightRules.IsSpot(0));
        Assert.False(EditorLightRules.IsSpot(2));
        Assert.False(EditorLightRules.IsSpot(3));

        Near(1.0, EditorLightRules.EmissiveEnergy(5.0));
        Near(1.6, EditorLightRules.EmissiveEnergy(8.0));
        Near(2.0, EditorLightRules.EmissiveEnergy(40.0));
        Near(0, EditorLightRules.EmissiveEnergy(-3.0));
    }

    [Fact]
    public void Every_light_is_chosen_when_there_are_few_and_the_most_important_when_there_are_too_many()
    {
        var few = new[] { Light("a", 2, 1f, 10f, 0, 5, 0), Light("b", 2, 0f, 10f, 0, 5, 0), Light("c", 0, 2f, 20f, 0, 5, 0) };
        Assert.Equal(new[] { "a", "c" }, EditorLightRules.Select(few).Select(l => l.Node.Name).ToArray()); // a light of intensity 0 gives nothing
        var many = new List<EditorKeptLight>();
        for (var i = 0; i < 70; i++)
            many.Add(Light("l" + i, 2, 1f, 10f + i, 0, 5, 0)); // importance 1 x range^2 grows with i: the first six (ranges 10 to 15) go
        var chosen = EditorLightRules.Select(many);
        Assert.Equal(EditorLightRules.MaxLights, chosen.Count);
        Assert.Equal("l6", chosen[0].Node.Name);
        Assert.Equal("l69", chosen[^1].Node.Name);
    }

    [Fact]
    public void Strength_at_a_point_follows_intensity_and_the_squared_falloff_and_a_spot_must_aim_at_it()
    {
        // Point, 10 m up, range 20: 2 x (1 - 0.5)^2 = 0.5.
        Near(0.5, EditorLightRules.StrengthAt(new[] { Light("p", 2, 2f, 20f, 0, 10, 0) }, 0, 0, 0));
        // Out of range: nothing.
        Near(0, EditorLightRules.StrengthAt(new[] { Light("p", 2, 2f, 8f, 0, 10, 0) }, 0, 0, 0));
        // A spot aimed down at the point (cone 60 full, 30 half): counts; aimed sideways it does not.
        Near(0.5, EditorLightRules.StrengthAt(new[] { Light("s", 0, 2f, 20f, 0, 10, 0, 0, -1, 0) }, 0, 0, 0));
        Near(0, EditorLightRules.StrengthAt(new[] { Light("s", 0, 2f, 20f, 0, 10, 0, 1, 0, 0) }, 0, 0, 0));
    }

    [Fact]
    public void Side_strengths_credit_each_light_to_the_side_it_stands_on_by_how_horizontal_it_is()
    {
        // Centre (0, 8, 0). N: 10 m north, level, intensity 3, range 20: 3 x 0.5^2 = 0.75, all horizontal -> north 0.75.
        // E: at (6, 16, 0): distance 10, horizontal 6, the same 0.75 x 0.6 = 0.45 -> east. Overhead (0, 18, 0): 10 m straight up, no side.
        var lights = new[]
        {
            Light("n", 2, 3f, 20f, 0, 8, 10),
            Light("e", 2, 3f, 20f, 6, 16, 0),
            Light("top", 2, 3f, 20f, 0, 18, 0),
        };
        var sides = EditorLightRules.SideStrengths(lights, 8);
        Near(0.75, sides[0]); Near(0.45, sides[1]); Near(0, sides[2]); Near(0, sides[3]);
        // A light south-west but nearer south goes south; nearer west goes west.
        var diag = EditorLightRules.SideStrengths(new[] { Light("a", 2, 3f, 20f, -4, 8, -6), Light("b", 2, 3f, 20f, -6, 8, -4) }, 8);
        Assert.True(diag[2] > 0 && diag[3] > 0 && diag[0] == 0 && diag[1] == 0);
    }

    [Fact]
    public void The_key_rig_lights_the_sides_that_are_dark_and_stands_around_the_volume()
    {
        var volume = new BuildVolume { CentreY = 8, ExtentX = 6, ExtentY = 8, ExtentZ = 10 };
        // No lights: all four sides. Reach 10 (the wider half extent), height 8 + 4, range 30.
        var rig = EditorLightRules.KeyRig(Array.Empty<EditorKeptLight>(), volume, 8);
        Assert.Equal(new[] { "RigNorth", "RigEast", "RigSouth", "RigWest" }, rig.Select(r => r.Name).ToArray());
        Near(10, rig[0].Z); Near(0, rig[0].X); Near(12, rig[0].Y); Near(30, rig[0].Range);
        Near(10, rig[1].X); Near(-10, rig[2].Z); Near(-10, rig[3].X);
        Near(EditorLightRules.RigEnergy, rig[0].Energy);
        // North 0.75 and east 0.45 (the limit is 0.5): the east, south and west are dark. An overhead light changes nothing.
        var lit = new[] { Light("n", 2, 3f, 20f, 0, 8, 10), Light("e", 2, 3f, 20f, 6, 16, 0), Light("top", 2, 3f, 20f, 0, 18, 0) };
        Assert.Equal(new[] { "RigEast", "RigSouth", "RigWest" }, EditorLightRules.KeyRig(lit, volume, 8).Select(r => r.Name).ToArray());
        // All four sides at 0.75: no rig.
        var all = new[] { Light("n", 2, 3f, 20f, 0, 8, 10), Light("e", 2, 3f, 20f, 10, 8, 0), Light("s", 2, 3f, 20f, 0, 8, -10), Light("w", 2, 3f, 20f, -10, 8, 0) };
        Assert.Empty(EditorLightRules.KeyRig(all, volume, 8));
        // With no volume the reach is 4 and the height the centre.
        var bare = EditorLightRules.KeyRig(Array.Empty<EditorKeptLight>(), null, 0);
        Near(4, bare[0].Z); Near(0, bare[0].Y);
    }
}
