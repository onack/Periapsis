// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Ground probe tests (plan 068 Block 2): terrain and pad deck queries in body-fixed frame.
/// Most tests use PlaneGroundProbe for deterministic unit testing; TerrainGroundProbe tests
/// use null sampler (defaults to equatorial radius) for predictable behaviour.
/// </summary>
public class GroundProbeTests
{
    private readonly ITestOutputHelper _output;

    public GroundProbeTests(ITestOutputHelper output)
    {
        _output = output;
    }
    [Fact]
    public void PlaneProbe_LevelPlane_HitsAtExpectedDistance()
    {
        // Test plane at origin, normal pointing up (+Z)
        var planePoint = new Vec3(0, 0, 600_000);
        var planeNormal = new Vec3(0, 0, 1);
        var probe = new PlaneGroundProbe(planePoint, planeNormal);

        var origin = new Vec3(0, 0, 600_100);
        var direction = new Vec3(0, 0, -1);

        Assert.True(probe.TryCast(origin, direction, 200, out var hit));
        Assert.Equal(100, hit.Distance, 1e-6);
        Assert.Equal(planePoint, hit.Point, new Vec3EqualityComparer(1e-6));
        Assert.Equal(planeNormal, hit.Normal, new Vec3EqualityComparer(1e-9));
    }

    [Fact]
    public void PlaneProbe_TiltedPlane_HitsAndReturnsCorrectNormal()
    {
        // Plane tilted 30 degrees around X axis
        var angle = System.Math.PI / 6; // 30 degrees
        var planePoint = new Vec3(0, 0, 1000);
        var planeNormal = new Vec3(0, -System.Math.Sin(angle), System.Math.Cos(angle));

        var probe = new PlaneGroundProbe(planePoint, planeNormal);
        var origin = new Vec3(0, 0, 2000);
        var direction = new Vec3(0, -System.Math.Sin(angle), -System.Math.Cos(angle)).Normalized;

        Assert.True(probe.TryCast(origin, direction, 2000, out var hit));
        Assert.True(hit.Distance > 0 && hit.Distance < 2000);
        Assert.Equal(planeNormal, hit.Normal, new Vec3EqualityComparer(1e-6));
    }

    [Fact]
    public void PlaneProbe_misses_when_parallel_behind_or_beyond_reach_and_combined_misses_when_all_planes_miss()
    {
        var planePoint = new Vec3(0, 0, 600_000);
        var planeNormal = new Vec3(0, 0, 1);
        var probe = new PlaneGroundProbe(planePoint, planeNormal);

        // Parallel to the plane
        Assert.False(probe.TryCast(new Vec3(100, 0, 600_500), new Vec3(1, 0, 0), 200, out _));
        // Away from the plane
        Assert.False(probe.TryCast(new Vec3(0, 0, 600_100), new Vec3(0, 0, 1), 200, out _));
        // Distance to plane is 100 m, but maxLength is 50
        Assert.False(probe.TryCast(new Vec3(0, 0, 600_100), new Vec3(0, 0, -1), 50, out _));

        // Two planes, both behind the ray's direction
        var plane1 = new PlaneGroundProbe(new Vec3(0, 0, 600_000), new Vec3(0, 0, 1));
        var plane2 = new PlaneGroundProbe(new Vec3(0, 0, 600_100), new Vec3(0, 0, 1));
        var combined = new CombinedGroundProbe(plane1, plane2);
        Assert.False(combined.TryCast(new Vec3(0, 0, 600_200), new Vec3(0, 0, 1), 300, out _)); // away from both planes
    }

    [Fact]
    public void PlaneProbe_LevelPlane_HitsAtExpectedDistance_and_an_origin_on_the_plane_hits_at_zero()
    {
        // Test plane at origin, normal pointing up (+Z)
        var planePoint = new Vec3(0, 0, 600_000);
        var planeNormal = new Vec3(0, 0, 1);
        var probe = new PlaneGroundProbe(planePoint, planeNormal);

        var origin = new Vec3(0, 0, 600_100);
        var direction = new Vec3(0, 0, -1);

        Assert.True(probe.TryCast(origin, direction, 200, out var hit));
        Assert.Equal(100, hit.Distance, 1e-6);
        Assert.Equal(planePoint, hit.Point, new Vec3EqualityComparer(1e-6));
        Assert.Equal(planeNormal, hit.Normal, new Vec3EqualityComparer(1e-9));

        Assert.True(probe.TryCast(new Vec3(0, 0, 600_000), new Vec3(0, 0, 1), 100, out var onPlane));
        Assert.Equal(0, onPlane.Distance, 1e-9);
    }

    [Fact]
    public void CombinedProbe_returns_the_nearest_hit_of_two_planes_and_a_deck_inside_its_footprint_wins_while_terrain_wins_outside_it()
    {
        // Two planes at different distances: plane2 (at 600_100) is 100 m away, plane1 (at 600_050) is 150 m away.
        var plane1 = new PlaneGroundProbe(new Vec3(0, 0, 600_050), new Vec3(0, 0, 1));
        var plane2 = new PlaneGroundProbe(new Vec3(0, 0, 600_100), new Vec3(0, 0, 1));
        var combined = new CombinedGroundProbe(plane1, plane2);
        Assert.True(combined.TryCast(new Vec3(0, 0, 600_200), new Vec3(0, 0, -1), 300, out var hit));
        Assert.Equal(100, hit.Distance, 1e-6);

        // Terrain at 600_000, deck at 600_050 within its footprint: the deck is closer (150 m away), so it wins.
        var terrain = new PlaneGroundProbe(new Vec3(0, 0, 600_000), new Vec3(0, 0, 1));
        var deck = new PadDeckGroundProbe(new Vec3(0, 0, 600_050), 600_050, 1000);
        var withDeck = new CombinedGroundProbe(terrain, deck);
        Assert.True(withDeck.TryCast(new Vec3(0, 0, 600_200), new Vec3(0, 0, -1), 300, out var deckHit));
        Assert.Equal(150, deckHit.Distance, 1e-3);

        // The same deck with a small footprint: a ray from outside it misses the deck, so the terrain wins.
        var smallDeck = new PadDeckGroundProbe(new Vec3(0, 0, 600_050), 600_050, 500);
        var outside = new CombinedGroundProbe(terrain, smallDeck);
        Assert.True(outside.TryCast(new Vec3(2000, 0, 600_200), new Vec3(0, 0, -1), 500, out var terrainHit));
        Assert.Equal(600_000, terrainHit.Point.Z, 1e-3);
        Assert.Equal(new Vec3(0, 0, 1), terrainHit.Normal, new Vec3EqualityComparer(1e-6));
    }

    [Fact]
    public void TerrainProbe_DownwardRayFromAbove_HitsAtExpectedHeight()
    {
        // Create a test body with flat terrain (no actual sampler needed for this test design)
        var body = new BodyRecord(
            Id: 5,
            Mu: 3.5e14,
            SphereOfInfluenceRadius: 8.4e7,
            ParentId: null,
            EquatorialRadius: 600_000,
            RotationPeriod: 21_600);

        // For a proper test we'd need to mock the sampler. For now, test with null sampler
        // (terrain defaults to equatorial radius)
        var probe = new TerrainGroundProbe(body, null);

        var origin = new Vec3(0, 0, 600_100);
        var direction = new Vec3(0, 0, -1);

        Assert.True(probe.TryCast(origin, direction, 500, out var hit));
        // With null sampler, should hit at radius 600_000, so distance is 100
        Assert.Equal(100, hit.Distance, 1e-3);
    }

    [Fact]
    public void TerrainProbe_HitInTheLastSegment_IsNeverMissed()
    {
        // Plan 068 regression: the march accumulated `dist += step` and could round past the last
        // sample, missing a hit in the final segment (a lightly loaded leg flickered in and out).
        var body = new BodyRecord(Id: 5, Mu: 3.5e14, SphereOfInfluenceRadius: 8.4e7, ParentId: null,
            EquatorialRadius: 600_000, RotationPeriod: 21_600);
        var probe = new TerrainGroundProbe(body, null);
        const double reach = 1.07;
        var misses = 0;
        var cases = 0;
        for (var d = reach - 0.12; d <= reach - 1e-6; d += 0.0007)
        {
            cases++;
            if (!probe.TryCast(new Vec3(0, 0, 600_000 + d), new Vec3(0, 0, -1), reach, out var hit)
                || System.Math.Abs(hit.Distance - d) > 1e-6)
                misses++;
        }

        Assert.True(misses == 0, $"{misses} of {cases} hits in the last 0.12 m missed or misplaced");
    }

    [Fact]
    public void TerrainProbe_BeyondMaxLength_ReturnsNoHit()
    {
        var body = new BodyRecord(
            Id: 5,
            Mu: 3.5e14,
            SphereOfInfluenceRadius: 8.4e7,
            ParentId: null,
            EquatorialRadius: 600_000,
            RotationPeriod: 21_600);

        var probe = new TerrainGroundProbe(body, null);

        var origin = new Vec3(0, 0, 600_100);
        var direction = new Vec3(0, 0, -1);

        // Distance to radius is 100, maxLength is 50
        Assert.False(probe.TryCast(origin, direction, 50, out _));
    }

    [Fact]
    public void PadDeckProbe_RayWithinFootprint_Hits_and_outside_it_misses()
    {
        var padCenter = new Vec3(0, 0, 600_000);
        var deckRadius = 600_000;
        var footprintRadius = 500; // 500 m radius

        var probe = new PadDeckGroundProbe(padCenter, deckRadius, footprintRadius);

        // Ray from directly above, within footprint
        var origin = new Vec3(0, 0, 600_100);
        var direction = new Vec3(0, 0, -1);

        Assert.True(probe.TryCast(origin, direction, 200, out var hit));
        Assert.Equal(100, hit.Distance, 1e-3);
        Assert.Equal(new Vec3(0, 0, 1), hit.Normal, new Vec3EqualityComparer(1e-6));

        // Ray from far away, outside footprint
        var outside = new Vec3(2000, 0, 600_100);
        Assert.False(probe.TryCast(outside, direction, 200, out _));
    }

    [Fact]
    public void CombinedProbe_DeckInsideFootprint_WinsOverTerrain()
    {
        // Terrain at 600_000, deck at 600_050, both within footprint
        var terrain = new PlaneGroundProbe(new Vec3(0, 0, 600_000), new Vec3(0, 0, 1));
        var deck = new PadDeckGroundProbe(new Vec3(0, 0, 600_050), 600_050, 1000);
        var combined = new CombinedGroundProbe(terrain, deck);

        var origin = new Vec3(0, 0, 600_200);
        var direction = new Vec3(0, 0, -1);

        Assert.True(combined.TryCast(origin, direction, 300, out var hit));
        // Deck is closer (150 m away), so it wins
        Assert.Equal(150, hit.Distance, 1e-3);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(45, 0)]
    [InlineData(0, -45)]
    public void PlaneProbe_VariousAngles_ProducesCorrectNormal(double tiltDegX, double tiltDegY)
    {
        var tiltRadX = tiltDegX * System.Math.PI / 180;
        var tiltRadY = tiltDegY * System.Math.PI / 180;

        // Build a normal rotated by these angles
        var cosX = System.Math.Cos(tiltRadX);
        var sinX = System.Math.Sin(tiltRadX);
        var cosY = System.Math.Cos(tiltRadY);
        var sinY = System.Math.Sin(tiltRadY);

        // Rotate (0, 0, 1) by X then Y
        var normal = new Vec3(
            sinY,
            -sinX * cosY,
            cosX * cosY).Normalized;

        var planePoint = new Vec3(0, 0, 600_000);
        var probe = new PlaneGroundProbe(planePoint, normal);

        var origin = new Vec3(0, 0, 600_100);
        var direction = (-normal).Normalized;

        Assert.True(probe.TryCast(origin, direction, 200, out var hit));
        Assert.Equal(normal, hit.Normal, new Vec3EqualityComparer(1e-6));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void TerrainProbe_WithRealSampler_HitsWithinAccuracy()
    {
        // Skip test if the reference install is not available
        var dataDir = Periapsis.Data.Tests.KspCorpus.KspDataDirectory;
        if (dataDir == null)
        {
            _output.WriteLine("SKIP: Reference install not found");
            return;
        }

        // Load height bindings from sharedassets9.assets
        var sceneAssets = Path.Combine(dataDir, "sharedassets9.assets");
        if (!System.IO.File.Exists(sceneAssets))
        {
            _output.WriteLine("SKIP: sharedassets9.assets not found");
            return;
        }

        var sf = Periapsis.Data.Scene.SerializedFile.Parse(System.IO.File.ReadAllBytes(sceneAssets));
        var heightBindings = Periapsis.Data.Scene.BodyHeightMapCatalog.ReadAll(sf);

        if (heightBindings.Count == 0)
        {
            _output.WriteLine("SKIP: No height bindings found in corpus");
            return;
        }

        // Build sampler from real corpus bindings
        var sampler = BodyElevationSampler.BuildFromBindings(heightBindings.ToArray());
        _output.WriteLine($"TEST_RUNNING: Loaded sampler with {heightBindings.Count} height bindings from corpus");

        // Home body (id 5). Several footprints, land and sea, so the sea-level clamp in
        // ContactRadius is exercised as well as real relief.
        const double homeRadius = 600_000.0;
        var body = new BodyRecord(
            Id: 5,
            Mu: 3.5316e12,
            SphereOfInfluenceRadius: 8.4e7,
            ParentId: null,
            EquatorialRadius: homeRadius,
            RotationPeriod: 21_600);
        var probe = new TerrainGroundProbe(body, sampler);

        var cases = new (double LatDeg, double LonDeg)[]
        {
            (0, 0), (-0.1, -74.6), (5, 30), (-20, 120), (40, -60), (12.3, 170.4), (-45, -150),
        };
        var worst = 0.0;
        foreach (var (latDeg, lonDeg) in cases)
        {
            var lat = latDeg * System.Math.PI / 180.0;
            var lon = lonDeg * System.Math.PI / 180.0;
            var top = SurfaceQuery.ContactRadius(body, sampler, lat, lon) + 2000;
            var rayOrigin = BodyFixedFrame.FromElevationSpherical(lat, lon, top);
            // A slanted ray, so the hit footprint differs from the origin footprint.
            var slant = (BodyFixedFrame.FromElevationSpherical(lat + 1e-4, lon + 1e-4, top - 2500) - rayOrigin).Normalized;

            Assert.True(probe.TryCast(rayOrigin, slant, 4000, out var hit),
                $"no hit at ({latDeg}, {lonDeg})");

            var (hitLat, hitLon, hitRadius) = BodyFixedFrame.ToElevationSpherical(hit.Point);
            var expected = SurfaceQuery.ContactRadius(body, sampler, hitLat, hitLon);
            var radiusError = System.Math.Abs(hitRadius - expected);
            worst = System.Math.Max(worst, radiusError);
            Assert.True(radiusError <= 0.01,
                $"hit radius off by {radiusError:F4} m at ({latDeg}, {lonDeg})");

            var normalDiff = (hit.Normal - SurfaceQuery.SurfaceNormal(body, sampler, hitLat, hitLon)).Magnitude;
            Assert.True(normalDiff <= 1e-6, $"normal off by {normalDiff:E3} at ({latDeg}, {lonDeg})");
        }
        _output.WriteLine($"TEST_PASSED: {cases.Length} of {cases.Length} footprints, worst radius error {worst * 1000:F2} mm");
    }

    [Fact]
    public void CombinedProbe_PointOutsidePadFootprint_TerrainWins()
    {
        // Terrain at 600_000, deck at 600_050 with small footprint (500 m radius)
        var terrain = new PlaneGroundProbe(new Vec3(0, 0, 600_000), new Vec3(0, 0, 1));
        var deck = new PadDeckGroundProbe(new Vec3(0, 0, 600_050), 600_050, 500);
        var combined = new CombinedGroundProbe(terrain, deck);

        // Ray from outside the pad footprint (far off to the side)
        var origin = new Vec3(2000, 0, 600_200);
        var direction = new Vec3(0, 0, -1);

        Assert.True(combined.TryCast(origin, direction, 500, out var hit));
        // Terrain is at distance ~200 m, deck would miss because of footprint.
        // So terrain should win.
        Assert.Equal(600_000, hit.Point.Z, 1e-3);
        Assert.Equal(new Vec3(0, 0, 1), hit.Normal, new Vec3EqualityComparer(1e-6));
    }

    [Fact]
    public void PlaneAndDeckAndTerrain_OriginBelowSurface_HitAtDistanceZero()
    {
        // Plan 068: a contact pushed through the surface must still see it, or a bottomed-out leg
        // on the pad would fall to the terrain below.
        var body = new BodyRecord(Id: 5, Mu: 3.5e14, SphereOfInfluenceRadius: 8.4e7, ParentId: null,
            EquatorialRadius: 600_000, RotationPeriod: 21_600);
        var terrain = new TerrainGroundProbe(body, null);
        Assert.True(terrain.TryCast(new Vec3(0, 0, 599_000), new Vec3(0, 0, 1), 1000, out var terrainHit));
        Assert.Equal(0, terrainHit.Distance, 1e-9);

        var plane = new PlaneGroundProbe(Vec3.Zero, Vec3.UnitY);
        Assert.True(plane.TryCast(new Vec3(0, -0.2, 0), new Vec3(0, -1, 0), 0.5, out var hit));
        Assert.Equal(0.0, hit.Distance, 12);
        Assert.False(plane.TryCast(new Vec3(0, -0.8, 0), new Vec3(0, -1, 0), 0.5, out _));

        var centre = new Vec3(0, 0, 600_000);
        var deck = new PadDeckGroundProbe(centre, 600_000, 10);
        Assert.True(deck.TryCast(new Vec3(1, 0, 599_999.8), new Vec3(0, 0, -1), 0.5, out var deckHit));
        Assert.Equal(0.0, deckHit.Distance, 12);
        Assert.False(deck.TryCast(new Vec3(50, 0, 599_999.8), new Vec3(0, 0, -1), 0.5, out _));
    }
}

/// <summary>Helper for comparing Vec3 with epsilon tolerance.</summary>
internal class Vec3EqualityComparer : System.Collections.Generic.IEqualityComparer<Vec3>
{
    private readonly double _epsilon;

    public Vec3EqualityComparer(double epsilon)
    {
        _epsilon = epsilon;
    }

    public bool Equals(Vec3 a, Vec3 b)
    {
        return (a - b).Magnitude <= _epsilon;
    }

    public int GetHashCode(Vec3 v) => v.GetHashCode();
}
