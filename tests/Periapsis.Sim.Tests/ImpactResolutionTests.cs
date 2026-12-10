// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 062 Block 3: impact resolution cascade tests.
/// </summary>
public class ImpactResolutionTests
{
    private static CollisionSphere Sphere(string partId, Vec3 centre, double radius)
        => new(centre, radius, partId);

    private static Dictionary<string, double> Tolerances(params (string id, double tol)[] entries)
    {
        var dict = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (id, tol) in entries)
            dict[id] = tol;
        return dict;
    }

    /// <summary>
    /// Single layer, closing speed below tolerance → nothing breaks.
    /// </summary>
    [Fact]
    public void Single_layer_below_tolerance_nothing_breaks()
    {
        var spheres = new[]
        {
            Sphere("pod", new Vec3(0, 0, 0), 0.5),
        };
        var tolerances = Tolerances(("pod", 14.0));

        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(0, 0, -5),
            angularVelocity: Vec3.Zero,
            impactNormal: Vec3.UnitY,
            tolerances);

        Assert.Equal(ImpactVerdict.None, result.Verdict);
        Assert.Empty(result.Destroyed);

        AssertSeparatingVelocityBreaksNothing();
        AssertEmptySpheresNothingBreaks();
    }

    /// <summary>
    /// Single layer, closing speed above tolerance → total destruction.
    /// </summary>
    [Fact]
    public void Single_layer_above_tolerance_total()
    {
        var spheres = new[]
        {
            Sphere("pod", new Vec3(0, 0, 0), 0.5),
        };
        var tolerances = Tolerances(("pod", 14.0));

        // Velocity along -Y (into the surface), normal is +Y (away from surface).
        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(0, -20, 0),
            angularVelocity: Vec3.Zero,
            impactNormal: Vec3.UnitY,
            tolerances);

        Assert.Equal(ImpactVerdict.Total, result.Verdict);
        Assert.Single(result.Destroyed);
        Assert.Equal("pod", result.Destroyed[0].PartInstanceId);
    }

    /// <summary>
    /// Two-layer cascade: bottom layer destroyed, top layer survives.
    /// </summary>
    [Fact]
    public void Two_layer_cascade_bottom_breaks_top_survives()
    {
        // Engine at bottom (y=0), pod at top (y=5). Impact normal is +Y (up).
        // Height = dot(centre, normal) - radius.
        // Engine: dot((0,0,0), (0,1,0)) - 0.5 = -0.5
        // Pod:    dot((0,5,0), (0,1,0)) - 0.5 = 4.5
        // Layer band is 0.3, so they are in separate layers.
        var spheres = new[]
        {
            Sphere("engine", new Vec3(0, 0, 0), 0.5),
            Sphere("pod", new Vec3(0, 5, 0), 0.5),
        };
        var tolerances = Tolerances(("engine", 7.0), ("pod", 14.0));

        // Closing speed 10 m/s: engine (tol 7) breaks, pod (tol 14) survives.
        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(0, -10, 0),
            angularVelocity: Vec3.Zero,
            impactNormal: Vec3.UnitY,
            tolerances);

        Assert.Equal(ImpactVerdict.Partial, result.Verdict);
        Assert.Single(result.Destroyed);
        Assert.Equal("engine", result.Destroyed[0].PartInstanceId);

        AssertMixedLayerOneBreaksOneSurvivesCascadeStops();
    }

    /// <summary>
    /// Mixed layer: one part breaks, one survives → cascade stops.
    /// </summary>
    private static void AssertMixedLayerOneBreaksOneSurvivesCascadeStops()
    {
        // Two parts at the same height, different tolerances.
        var spheres = new[]
        {
            Sphere("weak", new Vec3(0, 0, 0), 0.5),
            Sphere("strong", new Vec3(1, 0, 0), 0.5),
        };
        var tolerances = Tolerances(("weak", 5.0), ("strong", 20.0));

        // Closing speed 10 m/s: weak (tol 5) breaks, strong (tol 20) survives.
        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(0, -10, 0),
            angularVelocity: Vec3.Zero,
            impactNormal: Vec3.UnitY,
            tolerances);

        Assert.Equal(ImpactVerdict.Partial, result.Verdict);
        Assert.Single(result.Destroyed);
        Assert.Equal("weak", result.Destroyed[0].PartInstanceId);
    }

    /// <summary>
    /// Spin raises one side's closing speed above tolerance.
    /// </summary>
    [Fact]
    public void Spin_raises_closing_speed_on_one_side()
    {
        // Part at +X from CoM. Angular velocity around Z: ω × r = (0,ω,0) × (1,0,0) = (0,0,ω).
        // With impact normal +Y, closing speed = -(v·n + (ω×r)·n) = -(v_y + 0) = -v_y.
        // Wait, ω × r for ω=(0,0,ω) and r=(1,0,0) is (0*0 - ω*0, ω*1 - 0*0, 0*0 - 0*1) = (0, ω, 0).
        // So closing speed = -(v·n + (ω×r)·n) = -((-5)*1 + ω*1) = 5 - ω.
        // For ω = -8: closing speed = 5 - (-8) = 13.
        var spheres = new[]
        {
            Sphere("part", new Vec3(1, 0, 0), 0.5),
        };
        var tolerances = Tolerances(("part", 12.0));

        // Linear speed -5 m/s along Y, angular velocity -8 rad/s around Z.
        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(0, -5, 0),
            angularVelocity: new Vec3(0, 0, -8),
            impactNormal: Vec3.UnitY,
            tolerances);

        // Closing speed = 5 + 8 = 13 > 12 tolerance → breaks.
        Assert.Equal(ImpactVerdict.Total, result.Verdict);
        Assert.Single(result.Destroyed);
    }

    /// <summary>
    /// A side contact orders layers along its own normal: the part furthest into the wall is hit
    /// first, whatever its height on the craft. (Replaces the first-hit-part start, which skipped
    /// the engine below a reported tank in the Editor roof drop.)
    /// </summary>
    [Fact]
    public void Side_contact_layers_along_the_contact_normal()
    {
        // Stack along Y; a wall on the +X side (normal pointing −X, into the craft). The tank is
        // offset towards the wall, so it touches first even though the engine is lowest in Y.
        var spheres = new[]
        {
            Sphere("engine", new Vec3(0, 0, 0), 0.5),
            Sphere("tank", new Vec3(1.0, 3, 0), 0.5),
            Sphere("pod", new Vec3(0, 6, 0), 0.5),
        };
        var tolerances = Tolerances(("engine", 7.0), ("tank", 6.0), ("pod", 14.0));

        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(8, 0, 0),
            angularVelocity: Vec3.Zero,
            impactNormal: new Vec3(-1, 0, 0),
            tolerances);

        // The tank is the first layer and breaks (8 > 6). Engine and pod share the next layer along
        // −X: the engine breaks (8 > 7), the pod survives (8 < 14), so the cascade stops there.
        Assert.Equal(ImpactVerdict.Partial, result.Verdict);
        Assert.Equal(new[] { "tank", "engine" }, result.Destroyed.Select(d => d.PartInstanceId).ToArray());

        AssertLowestPartAlongTheNormalIsTestedFirst();
    }

    /// <summary>
    /// A roof or ground contact starts at the lowest part, even when a higher part is larger.
    /// </summary>
    private static void AssertLowestPartAlongTheNormalIsTestedFirst()
    {
        var spheres = new[]
        {
            Sphere("engine", new Vec3(0, 0, 0), 0.5),
            Sphere("tank", new Vec3(0, 1.2, 0), 1.3),
            Sphere("pod", new Vec3(0, 3.5, 0), 0.5),
        };
        var tolerances = Tolerances(("engine", 7.0), ("tank", 6.0), ("pod", 14.0));

        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(0, -11, 0),
            angularVelocity: Vec3.Zero,
            impactNormal: Vec3.UnitY,
            tolerances);

        Assert.Equal(ImpactVerdict.Partial, result.Verdict);
        Assert.Equal(new[] { "engine", "tank" }, result.Destroyed.Select(d => d.PartInstanceId).ToArray());
    }

    /// <summary>
    /// Separating velocity (moving away from surface) → nothing breaks.
    /// </summary>
    private static void AssertSeparatingVelocityBreaksNothing()
    {
        var spheres = new[]
        {
            Sphere("pod", new Vec3(0, 0, 0), 0.5),
        };
        var tolerances = Tolerances(("pod", 14.0));

        // Moving away from the surface (positive dot with normal).
        var result = ImpactResolution.Resolve(
            spheres,
            surfaceRelativeVelocity: new Vec3(0, 5, 0),
            angularVelocity: Vec3.Zero,
            impactNormal: Vec3.UnitY,
            tolerances);

        Assert.Equal(ImpactVerdict.None, result.Verdict);
        Assert.Empty(result.Destroyed);
    }

    /// <summary>
    /// Empty sphere list → no verdict.
    /// </summary>
    private static void AssertEmptySpheresNothingBreaks()
    {
        var result = ImpactResolution.Resolve(
            Array.Empty<CollisionSphere>(),
            new Vec3(0, -10, 0),
            Vec3.Zero,
            Vec3.UnitY,
            new Dictionary<string, double>());

        Assert.Equal(ImpactVerdict.None, result.Verdict);
    }
}
