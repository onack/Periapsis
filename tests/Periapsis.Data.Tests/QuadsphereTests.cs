// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the plan 006 Milestone 2 mesh generator. Covers the invariants the class remarks
/// promise: undisplaced vertices sit exactly on the sphere, elevation displacement scales
/// correctly and dimensionlessly, every triangle is consistently front-facing after winding
/// self-correction, and UVs stay finite even across the per-triangle longitude unwrap.
/// </summary>
public class QuadsphereTests
{
    [Fact]
    public void InvalidSubdivisions_and_InvalidBaseRadius_Throw()
    {
        // Merged from InvalidSubdivisions_Throws and InvalidBaseRadius_Throws.
        Assert.Throws<ArgumentOutOfRangeException>(() => Quadsphere.Generate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Quadsphere.Generate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Quadsphere.Generate(4, baseRadius: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Quadsphere.Generate(4, baseRadius: -1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    public void VertexAndTriangleCounts_MatchFormula(int subdivisions)
    {
        var mesh = Quadsphere.Generate(subdivisions);

        int expectedTriangles = 6 * subdivisions * subdivisions * 2;
        int expectedVertices = expectedTriangles * 3;

        Assert.Equal(expectedVertices, mesh.Positions.Length);
        Assert.Equal(expectedVertices, mesh.Uvs.Length);
        Assert.Equal(expectedVertices, mesh.Triangles.Length);
        // Plan 009 Block A: ElevationsMetres is a fourth parallel array, same length as Positions
        Assert.Equal(expectedVertices, mesh.ElevationsMetres.Length);
    }

    [Fact]
    public void NoElevationSampler_EveryVertexOnSphere_and_every_ElevationsMetres_entry_is_zero()
    {
        // Merged from NoElevationSampler_AllElevationsAreZero (plan 009 Block A): with no sampler the elevation is 0 everywhere.
        const double radius = 0.5;
        var mesh = Quadsphere.Generate(8, baseRadius: radius);

        foreach (var p in mesh.Positions)
            Assert.Equal(radius, p.Length, 9);
        foreach (var elev in mesh.ElevationsMetres)
            Assert.Equal(0.0, elev);
    }

    [Fact]
    public void ConstantElevation_ScalesRadiusUniformly_and_ElevationsMetresHoldsTheRawValue()
    {
        const double radius = 0.5;
        const double trueBodyRadius = 1000.0;
        const double elevation = 500.0; // half the body's radius, everywhere

        var mesh = Quadsphere.Generate(6, baseRadius: radius,
            elevationMetresSampler: (_, _) => elevation,
            trueBodyRadiusMetres: trueBodyRadius, displacementScale: 1.0);

        double expectedRadius = radius * (1.0 + elevation / trueBodyRadius);
        foreach (var p in mesh.Positions)
            Assert.Equal(expectedRadius, p.Length, 9);
        // Merged from ConstantElevation_ElevationsMetresHoldsRawValue (plan 009 Block A): the raw, un-exaggerated value.
        foreach (var elev in mesh.ElevationsMetres)
            Assert.Equal(elevation, elev);
    }

    [Fact]
    public void DisplacementScale_ExaggeratesLinearly()
    {
        const double radius = 0.5;
        const double trueBodyRadius = 1000.0;
        const double elevation = 200.0;

        var meshAt1x = Quadsphere.Generate(4, baseRadius: radius,
            elevationMetresSampler: (_, _) => elevation,
            trueBodyRadiusMetres: trueBodyRadius, displacementScale: 1.0);
        var meshAt3x = Quadsphere.Generate(4, baseRadius: radius,
            elevationMetresSampler: (_, _) => elevation,
            trueBodyRadiusMetres: trueBodyRadius, displacementScale: 3.0);

        double bump1x = meshAt1x.Positions[0].Length - radius;
        double bump3x = meshAt3x.Positions[0].Length - radius;

        Assert.Equal(bump1x * 3.0, bump3x, 9);
    }

    [Fact]
    public void NegativeElevation_ShrinksBelowBaseRadius_and_a_negative_elevation_is_held_with_its_sign()
    {
        const double radius = 0.5;
        var mesh = Quadsphere.Generate(4, baseRadius: radius,
            elevationMetresSampler: (_, _) => -100.0,
            trueBodyRadiusMetres: 1000.0, displacementScale: 1.0);

        foreach (var p in mesh.Positions)
            Assert.True(p.Length < radius, $"expected radius < {radius}, got {p.Length}");
        // Merged from NegativeConstantElevation_ElevationsMetresHoldsNegativeValue (below sea level, plan 009 Block A).
        var below = Quadsphere.Generate(6, baseRadius: 0.5,
            elevationMetresSampler: (_, _) => -1500.0,
            trueBodyRadiusMetres: 1000.0, displacementScale: 1.0);
        foreach (var elev in below.ElevationsMetres)
            Assert.Equal(-1500.0, elev);
    }

    [Fact]
    public void EveryTriangle_IsConsistentlyWoundOutward()
    {
        var mesh = Quadsphere.Generate(10);

        for (int t = 0; t < mesh.Triangles.Length; t += 3)
        {
            var p0 = mesh.Positions[mesh.Triangles[t]];
            var p1 = mesh.Positions[mesh.Triangles[t + 1]];
            var p2 = mesh.Positions[mesh.Triangles[t + 2]];

            var outward = p0 + p1 + p2;
            var faceNormal = (p1 - p0).Cross(p2 - p0);

            // Post self-correction, every triangle must satisfy the same sidedness — this is
            // the invariant EmitTriangle's winding fix promises, checked over the whole mesh
            // rather than trusted from a single hand-traced example. Sign matches EmitTriangle's
            // corrected `< 0` condition (verified against a real Unity render — the original `> 0`
            // rendered every elevation-bearing body inside-out).
            Assert.True(faceNormal.Dot(outward) >= 0,
                $"triangle at index {t} is wound the wrong way (dot={faceNormal.Dot(outward)})");
        }
    }

    [Fact]
    public void Uvs_AreFiniteAndWithinSaneBounds()
    {
        var mesh = Quadsphere.Generate(12);

        foreach (var (u, v) in mesh.Uvs)
        {
            Assert.True(double.IsFinite(u), $"U was not finite: {u}");
            Assert.True(double.IsFinite(v), $"V was not finite: {v}");
            // V is exactly bounded ([0,1], derived from asin which is itself bounded).
            Assert.InRange(v, 0.0, 1.0);
            // U can fall slightly outside [0,1] at an unwrapped seam (by design — see class
            // remarks) but should never be wildly out of range.
            Assert.InRange(u, -1.5, 2.5);
        }
    }

    [Fact]
    public void NorthPoleVertices_HaveVNearOne()
    {
        // Sanity check on the lat/lon convention itself: points near +Y (this generator's chosen
        // north pole) should have V near 1, per EquirectUv's convention — verified against a real
        // Unity render (the opposite sign displayed every texture upside-down on the quadsphere
        // while the same textures were correct on the primitive-sphere mesh).
        var mesh = Quadsphere.Generate(8);

        bool foundNearPole = false;
        for (int i = 0; i < mesh.Positions.Length; i++)
        {
            var p = mesh.Positions[i].Normalized();
            if (p.Y > 0.99) // close to the +Y pole
            {
                foundNearPole = true;
                Assert.True(mesh.Uvs[i].V > 0.9, $"expected V near 1 at the north pole, got {mesh.Uvs[i].V}");
            }
        }
        Assert.True(foundNearPole, "test setup issue: no vertex was near the +Y pole");
    }

}
