// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Frames;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 776: the procedural relief (+240 m mean) faded in over only 150 m of map height above the shore, so where the map climbs steeply
/// from the sea the ground became a wall (the home body's east coast near -0.054, 176.588: slope 0.3 in the map, 1.0 drawn).
/// </summary>
public class CoastalWallTests
{
    private const double R = 600_000.0, D = System.Math.PI / 180;
    private readonly ITestOutputHelper _o;
    public CoastalWallTests(ITestOutputHelper o) => _o = o;

    private static (BodyElevationSampler plain, BodyElevationSampler relief) Samplers(string root)
    {
        var plain = BodyElevationCatalog.Load(root)!.Sampler;
        var relief = BodyElevationCatalog.Load(root)!.Sampler;
        relief.SetTerrainDetail(5, new TerrainDetail(256));
        return (plain, relief);
    }

    /// <summary>Steepest slope (rise over run, 100 m steps) along a line through (lat, lon) in the given direction, within +-4 km.</summary>
    private static double MaxSlope(BodyElevationSampler s, double lat0, double lon0, double dLat, double dLon)
    {
        double prev = 0, max = 0;
        for (int k = -40; k <= 40; k++)
        {
            double m = k * 100;
            s.TryGetElevationMetres(5, lat0 + dLat * m / R, lon0 + dLon * m / R / System.Math.Cos(lat0), out var h);
            if (k > -40) max = System.Math.Max(max, System.Math.Abs(h - prev) / 100.0);
            prev = h;
        }
        return max;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Coasts_keep_the_slope_of_their_map_and_the_reported_coast_is_not_steeper_than_its_map()
    {
        if (Periapsis.Data.Tests.KspCorpus.InstallRoot is not { } root) return;
        var (plain, relief) = Samplers(root);

        // Merged from The_reported_coast_is_not_steeper_than_its_map.
        var (lat0, lon0, _) = BodyFixedFrame.ToElevationSpherical(BodyFixedFrame.ToCartesian(-0.054 * D, 176.588 * D, 1.0));
        _o.WriteLine($"spot in the map convention: lat {lat0 / D:F4}, lon {lon0 / D:F4}; 1.5 km east of the shore: lon {(lon0 + 100.0 / R / System.Math.Cos(lat0)) / D:F4}");
        foreach (var (name, dLat, dLon) in new[] { ("E-W", 0.0, 1.0), ("N-S", 1.0, 0.0), ("diag", 0.7, 0.7) })
        {
            var a = MaxSlope(plain, lat0, lon0, dLat, dLon);
            var b = MaxSlope(relief, lat0, lon0, dLat, dLon);
            _o.WriteLine($"{name}: map {a:F2}, drawn {b:F2}");
            Assert.True(b <= a * 1.7 + 0.1, $"{name}: map slope {a:F2}, drawn {b:F2}");
        }

        int coasts = 0, worstLines = 0;
        double worst = 0, worstLat = 0, worstLon = 0;
        for (double lat = -60; lat <= 60; lat += 0.5)
            for (double lon = -180; lon < 180; lon += 0.5)
            {
                // A coast point: the map crosses 0..40 m here.
                plain.TryGetElevationMetres(5, lat * D, lon * D, out var h);
                if (h < 0 || h > 40) continue;
                coasts++;
                double a = MaxSlope(plain, lat * D, lon * D, 0, 1), b = MaxSlope(relief, lat * D, lon * D, 0, 1);
                double over = b - (a * 1.7 + 0.1);
                if (over > worst) { worst = over; worstLat = lat; worstLon = lon; }
                if (over > 0) worstLines++;
            }
        _o.WriteLine($"coasts {coasts}, over the bound {worstLines}, worst {worst:F2} at {worstLat}, {worstLon}");
        Assert.True(coasts > 300, $"coasts {coasts}");
        Assert.True(worstLines <= coasts / 50, $"coasts {coasts}, over the bound {worstLines}, worst {worst:F2} at {worstLat}, {worstLon}");
    }
}
