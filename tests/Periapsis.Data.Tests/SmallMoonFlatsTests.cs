// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 1411: the small moon's flats biomes are level ground. Per biome of the moon, on a 0.5 degree grid: the share of points within 0.5 m of the datum and the largest height, from the project's
/// noise alone (the "before") and from the sampler (what is drawn and landed on). Corpus-gated.
/// </summary>
public class SmallMoonFlatsTests
{
    private const int SmallMoonBodyId = 7;
    private readonly ITestOutputHelper _out;
    public SmallMoonFlatsTests(ITestOutputHelper o) => _out = o;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Flats_biomes_are_level_in_the_sampler()
    {
        var catalogue = BodyElevationCatalog.Load(KspCorpus.InstallRootRequired);
        Assert.NotNull(catalogue);
        var sampler = catalogue!.Sampler;
        var noise = catalogue.ProceduralTerrains[SmallMoonBodyId];
        Assert.True(catalogue.Biomes!.TryGetMap(SmallMoonBodyId, out var map));
        var n = map.Attributes.Count;
        var total = new long[n]; var levelNoise = new long[n]; var levelSampler = new long[n];
        var sumNoise = new double[n]; var sumSampler = new double[n];
        var maxNoise = new double[n]; var maxSampler = new double[n];
        for (var lat = -89.75; lat < 90; lat += 0.5)
            for (var lon = -179.75; lon < 180; lon += 0.5)
            {
                var la = lat * Math.PI / 180.0; var lo = lon * Math.PI / 180.0;
                if (catalogue.Biomes.Lookup(SmallMoonBodyId, la, lo) is not { } s || !sampler.TryGetElevationMetres(SmallMoonBodyId, la, lo, out var h))
                    continue;
                var b = s.AttributeIndex;
                var hn = noise.ElevationMetres(la, lo);
                total[b]++; sumNoise[b] += hn; sumSampler[b] += h;
                if (Math.Abs(hn) < 0.5) levelNoise[b]++;
                if (Math.Abs(h) < 0.5) levelSampler[b]++;
                maxNoise[b] = Math.Max(maxNoise[b], hn); maxSampler[b] = Math.Max(maxSampler[b], h);
            }
        var flatsSeen = 0;
        for (var i = 0; i < n; i++)
        {
            var name = map.Attributes[i].Name;
            _out.WriteLine($"{name,-16} points {total[i],6}  level (noise only) {Share(levelNoise[i], total[i]):F3}  level (sampler) {Share(levelSampler[i], total[i]):F3}  mean noise {sumNoise[i] / Math.Max(total[i], 1):F0} m  mean sampler {sumSampler[i] / Math.Max(total[i], 1):F0} m  max noise {maxNoise[i]:F0} m  max sampler {maxSampler[i]:F0} m");
            // The thin flats ("Flats", "Lesser Flats") are narrower than the edge blend (about 3 degrees each side); the broad ones must be level.
            if (name is not ("Greater Flats" or "Great Flats") || total[i] == 0)
                continue;
            flatsSeen++;
            Assert.True(Share(levelSampler[i], total[i]) >= 0.55, $"{name}: {Share(levelSampler[i], total[i]):F3} level");
            Assert.True(sumSampler[i] / total[i] < 150.0, $"{name}: mean {sumSampler[i] / total[i]:F0} m");
        }
        Assert.True(flatsSeen > 0, "no flats biome found");
    }

    /// <summary>
    /// Plan 1564: the slope of the ground round the flats' edges. Coarse 0.5 degree grid of the sampler; every cell within 6 cells (about 3 km) of a level cell, itself not level, is read on a 0.1 degree
    /// grid (about 105 m) and its slope taken over 105 m (the angle of the steepest of the east and north steps). Returns the sorted slope angles in degrees.
    /// </summary>
    internal static List<double> EdgeSlopes(BodyElevationSampler sampler, out int zoneCells)
    {
        const double radius = 60_000.0;
        const int cols = 720, rows = 360, reach = 6;
        var coarse = new double[cols * rows];
        System.Threading.Tasks.Parallel.For(0, rows, r =>
        {
            for (var c = 0; c < cols; c++)
            {
                sampler.TryGetElevationMetres(SmallMoonBodyId, (-90.0 + (r + 0.5) * 0.5) * Math.PI / 180.0, (-180.0 + (c + 0.5) * 0.5) * Math.PI / 180.0, out var h);
                coarse[r * cols + c] = h;
            }
        });
        var zone = new List<int>();
        for (var r = 8; r < rows - 8; r++) // stay off the poles (cells there are very narrow)
            for (var c = 0; c < cols; c++)
            {
                if (coarse[r * cols + c] < 0.5) continue;
                var near = false;
                for (var dr = -reach; dr <= reach && !near; dr++)
                    for (var dc = -reach; dc <= reach && !near; dc++)
                        if (coarse[Math.Clamp(r + dr, 0, rows - 1) * cols + (c + dc + cols) % cols] < 0.5) near = true;
                if (near) zone.Add(r * cols + c);
            }
        zoneCells = zone.Count;
        var result = new System.Collections.Concurrent.ConcurrentBag<double>();
        System.Threading.Tasks.Parallel.ForEach(zone, idx =>
        {
            int r = idx / cols, c = idx % cols;
            for (var i = 0; i < 5; i++)
                for (var j = 0; j < 5; j++)
                {
                    var latD = -90.0 + r * 0.5 + (i + 0.5) * 0.1; var lonD = -180.0 + c * 0.5 + (j + 0.5) * 0.1;
                    var lat = latD * Math.PI / 180.0; var lon = lonD * Math.PI / 180.0;
                    var step = 105.0 / radius;
                    if (!sampler.TryGetElevationMetres(SmallMoonBodyId, lat, lon, out var h0)) continue;
                    sampler.TryGetElevationMetres(SmallMoonBodyId, lat, lon + step / Math.Cos(lat), out var he);
                    sampler.TryGetElevationMetres(SmallMoonBodyId, lat + step, lon, out var hn);
                    if (h0 < 5.0 && he < 5.0 && hn < 5.0) continue; // the level floor itself
                    var s = Math.Max(Math.Abs(he - h0), Math.Abs(hn - h0)) / 105.0;
                    result.Add(Math.Atan(s) * 180.0 / Math.PI);
                }
        });
        var list = result.ToList();
        list.Sort();
        return list;
    }

    /// <summary>
    /// Plan 1564: the slope of each side as a whole. From the centre of every level coarse cell that touches higher ground, eight compass rays of 50 m steps; a ray that leaves the level floor and reaches
    /// <paramref name="riseMetres"/> within 10 km gives atan(rise / run from its last point on the floor). Sorted angles in degrees; <paramref name="dropped"/> counts rays that did not reach the rise.
    /// </summary>
    internal static List<(double Deg, double Lat, double Lon, double Heading)> LastPlaces = new();

    internal static List<double> RampSlopes(BodyElevationSampler sampler, double riseMetres, out int dropped)
    {
        const double radius = 60_000.0;
        const int cols = 720, rows = 360;
        var level = new bool[cols * rows];
        System.Threading.Tasks.Parallel.For(0, rows, r =>
        {
            for (var c = 0; c < cols; c++)
            {
                sampler.TryGetElevationMetres(SmallMoonBodyId, (-90.0 + (r + 0.5) * 0.5) * Math.PI / 180.0, (-180.0 + (c + 0.5) * 0.5) * Math.PI / 180.0, out var h);
                level[r * cols + c] = h < 0.5;
            }
        });
        var starts = new List<int>();
        for (var r = 20; r < rows - 20; r++) // off the poles
            for (var c = 0; c < cols; c++)
            {
                if (!level[r * cols + c]) continue;
                var edge = false;
                for (var dr = -1; dr <= 1 && !edge; dr++)
                    for (var dc = -1; dc <= 1 && !edge; dc++)
                        if (!level[(r + dr) * cols + (c + dc + cols) % cols]) edge = true;
                if (edge) starts.Add(r * cols + c);
            }
        var result = new System.Collections.Concurrent.ConcurrentBag<double>();
        var places = new System.Collections.Concurrent.ConcurrentBag<(double Deg, double Lat, double Lon, double Heading)>();
        var dropCount = 0;
        System.Threading.Tasks.Parallel.ForEach(starts, idx =>
        {
            int r = idx / cols, c = idx % cols;
            var lat0 = (-90.0 + (r + 0.5) * 0.5) * Math.PI / 180.0; var lon0 = (-180.0 + (c + 0.5) * 0.5) * Math.PI / 180.0;
            for (var d = 0; d < 8; d++)
            {
                var th = d * Math.PI / 4;
                double foot = 0, reached = -1;
                for (var m = 0.0; m <= 10_000.0; m += 50.0)
                {
                    sampler.TryGetElevationMetres(SmallMoonBodyId, lat0 + m * Math.Sin(th) / radius, lon0 + m * Math.Cos(th) / (radius * Math.Cos(lat0)), out var h);
                    if (h < 1.0) { foot = m; continue; }
                    if (h >= riseMetres) { reached = m; break; }
                }
                if (reached < 0) { System.Threading.Interlocked.Increment(ref dropCount); continue; }
                if (foot == 0 && reached < 100) continue; // started on the side, not on the floor
                var deg = Math.Atan(riseMetres / Math.Max(reached - foot, 50.0)) * 180.0 / Math.PI;
                result.Add(deg);
                places.Add((deg, lat0 * 180.0 / Math.PI, lon0 * 180.0 / Math.PI, d * 45));
            }
        });
        dropped = dropCount;
        var list = result.ToList();
        list.Sort();
        LastPlaces = places.OrderBy(p => p.Deg).ToList();
        return list;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Flats_edge_sides_have_a_range_of_slopes()
    {
        var catalogue = BodyElevationCatalog.Load(KspCorpus.InstallRootRequired);
        Assert.NotNull(catalogue);
        var ramps = RampSlopes(catalogue!.Sampler, 800.0, out var dropped);
        double R(double q) => ramps[(int)Math.Min(ramps.Count - 1, q * ramps.Count)];
        _out.WriteLine($"ramps {ramps.Count} (dropped {dropped}); mean slope of the first 800 m of rise, deg: p05 {R(0.05):F1} p25 {R(0.25):F1} p50 {R(0.5):F1} p75 {R(0.75):F1} p90 {R(0.9):F1} p95 {R(0.95):F1} max {ramps[^1]:F1}; share over 30 deg {ramps.Count(s => s > 30) / (double)ramps.Count:F3}; share under 10 deg {ramps.Count(s => s < 10) / (double)ramps.Count:F3}");
        foreach (var q in new[] { 0.1, 0.5, 0.97 })
        {
            var p = LastPlaces[(int)(q * LastPlaces.Count)];
            _out.WriteLine($"example at p{q * 100:F0}: slope {p.Deg:F1} deg at lat {p.Lat:F2} lon {p.Lon:F2}, ray heading east-north-east index {p.Heading:F0} deg (0 = east, 90 = north)");
        }
        var planet = catalogue.ProceduralTerrains[SmallMoonBodyId].Terms.OfType<PlanetNoiseTerm>().Single();
        var rug = new List<double>();
        for (var la = -80.0; la <= 80.0; la += 0.5)
            for (var lo = -180.0; lo < 180.0; lo += 0.5)
            {
                var a = la * Math.PI / 180.0; var b = lo * Math.PI / 180.0;
                rug.Add(planet.RuggednessUnit(Math.Cos(a) * Math.Cos(b), Math.Cos(a) * Math.Sin(b), Math.Sin(a)));
            }
        rug.Sort();
        _out.WriteLine("ruggedness p05 " + rug[rug.Count / 20].ToString("F2") + " p25 " + rug[rug.Count / 4].ToString("F2") + " p50 " + rug[rug.Count / 2].ToString("F2") + " p75 " + rug[rug.Count * 3 / 4].ToString("F2") + " p95 " + rug[rug.Count * 19 / 20].ToString("F2")
            + "; ramp width km at p05/p25/p50/p75/p95: " + string.Join(" ", new[] { 0.05, 0.25, 0.5, 0.75, 0.95 }.Select(q => (FlatsEdgeProfile.WidthMetres(rug[(int)(q * rug.Count)]) / 1000).ToString("F1"))));
        var slopes = EdgeSlopes(catalogue!.Sampler, out var cells);
        double P(double q) => slopes[(int)Math.Min(slopes.Count - 1, q * slopes.Count)];
        var steep30 = slopes.Count(s => s > 30) / (double)slopes.Count;
        var gentle10 = slopes.Count(s => s < 10) / (double)slopes.Count;
        _out.WriteLine($"edge zone cells {cells}, points {slopes.Count}; slope deg p10 {P(0.1):F1} p25 {P(0.25):F1} p50 {P(0.5):F1} p75 {P(0.75):F1} p90 {P(0.9):F1} p99 {P(0.99):F1} max {slopes[^1]:F1}; share over 30 deg {steep30:F3}; share under 10 deg {gentle10:F3}");
        Assert.True(slopes.Count > 5000 && ramps.Count > 1000);
        // Plan 1564. Before: median 19.6, p25 14.7, p75 24.0, p95 27.3, max 32.6, share over 30 deg 0.006, share under 10 deg 0.108 (one width everywhere).
        Assert.True(R(0.5) < 15.0, $"most sides are gentler: median {R(0.5):F1} deg");
        Assert.True(R(0.75) - R(0.25) > 8.0, $"the slopes spread: p25 {R(0.25):F1}, p75 {R(0.75):F1}");
        Assert.True(ramps.Count(s => s > 30) / (double)ramps.Count > 0.02, "some sides are steeper than any before");
        Assert.True(ramps.Count(s => s < 10) / (double)ramps.Count > 0.25, "a good share of sides are gentle");
        // Plan 2218 merge: the continuity check (plan 1592) runs after this test's slope checks.
        Flats_edge_height_is_continuous_across_the_raster_cells();
    }

    private void Flats_edge_height_is_continuous_across_the_raster_cells()
    {
        // Plan 1592: no steps and no cell-sized pattern at the edge of a flat (the checkerboard the owner saw after plan 1564): over a 9 km square around a flat's side the height
        // changes by no more than the side's own slope between neighbours 25 m apart, and the slope's change from one 25 m step to the next stays small.
        var catalogue = BodyElevationCatalog.Load(KspCorpus.InstallRootRequired);
        Assert.NotNull(catalogue);
        var sampler = catalogue!.Sampler;
        const double radius = 60_000.0, step = 25.0;
        const int n = 360;
        var lat0 = 9.25 * Math.PI / 180.0; var lon0 = -97.75 * Math.PI / 180.0;
        var h = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                sampler.TryGetElevationMetres(SmallMoonBodyId, lat0 + (i - n / 2) * step / radius, lon0 + (j - n / 2) * step / (radius * Math.Cos(lat0)), out h[i, j]);
        double maxSlope = 0, maxCurv = 0;
        for (var i = 1; i < n - 1; i++)
            for (var j = 1; j < n - 1; j++)
            {
                maxSlope = Math.Max(maxSlope, Math.Max(Math.Abs(h[i + 1, j] - h[i, j]), Math.Abs(h[i, j + 1] - h[i, j])) / step);
                maxCurv = Math.Max(maxCurv, Math.Abs(h[i + 1, j] - 2 * h[i, j] + h[i - 1, j]) / step);
            }
        _out.WriteLine($"max slope {maxSlope:F2}, max second difference per step {maxCurv:F3}");
        Assert.True(maxSlope < 2.5, $"no steps: slope {maxSlope:F2}");
        Assert.True(maxCurv < 0.25, $"no cell pattern: second difference {maxCurv:F3}");
    }

    private static double Share(long part, long all) => all == 0 ? 0.0 : part / (double)all;
}
