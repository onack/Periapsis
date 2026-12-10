// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1799: a mod's WheelCollider in its model becomes a wheel spec: its radius and travel, and its own down carried through the transforms.</summary>
public class WheelColliderSpecTests
{
    private static readonly float[] Identity = { 0f, 0f, 0f, 1f };

    private static SceneWheelCollider Collider(float radius = 0.55f, float travel = 0.055f) =>
        new(0.1f, radius, travel, 0f, 0f, 0f, 35000f, 4500f, 0.5f,
            new[] { 1f, 20000f, 2f, 10000f, 1f }, new[] { 1f, 20000f, 2f, 10000f, 1f });

    private static ObjectNode Node(string name, float[] rotation, IReadOnlyList<ObjectNode> children, SceneWheelCollider? wheel = null) =>
        new(name, new float[3], rotation, new float[] { 1, 1, 1 }, Array.Empty<MeshData>(), children) { WheelCollider = wheel };

    [Fact]
    public void Collider_gives_its_radius_travel_and_name()
    {
        var gear = Node("gear", Identity, Array.Empty<ObjectNode>(), Collider(0.55f, 0.055f));
        Assert.True(WheelColliderSpec.TryFind(new[] { gear }, out var found, out _, out var name));
        Assert.Equal("gear", name);
        var spec = WheelColliderSpec.Build(name, found, (0, -1, 0));
        Assert.Equal(0.55, spec.RadiusMetres, 6);
        Assert.Equal(0.055, spec.SuspensionDistanceMetres, 6);
        Assert.Equal(WheelKind.Motorized, spec.Kind);
        Assert.Equal((0.0, -1.0, 0.0), spec.SuspensionAxisLocal);

        // A missing radius or travel takes the fallbacks.
        var fallback = WheelColliderSpec.Build("w", Collider(radius: 0f, travel: 0f), (0, -1, 0));
        Assert.Equal(0.5, fallback.RadiusMetres, 6);
        Assert.Equal(WheelColliderSpec.FallbackTravelMetres, fallback.SuspensionDistanceMetres, 6);
    }

    [Fact]
    public void Down_is_carried_through_a_quarter_turn_about_x()
    {
        // A quarter turn about X (+90 degrees) takes the collider's own -Y to -Z: the biplane gear's down is the part's -Z.
        var s = 0.70710678f;
        var hub = Node("hub", new[] { s, 0f, 0f, s }, new[] { Node("wheelCollider", Identity, Array.Empty<ObjectNode>(), Collider()) });
        Assert.True(WheelColliderSpec.TryFind(new[] { hub }, out _, out var down, out _));
        Assert.Equal(0.0, down.X, 5);
        Assert.Equal(0.0, down.Y, 5);
        Assert.Equal(-1.0, down.Z, 5);
    }

    [Fact]
    public void A_model_without_a_collider_gives_none()
    {
        var plain = Node("plain", Identity, new[] { Node("child", Identity, Array.Empty<ObjectNode>()) });
        Assert.False(WheelColliderSpec.TryFind(new[] { plain }, out _, out _, out _));
    }
}
