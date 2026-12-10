// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 1419: the small moon's topography by biome. Per biome on a 0.5 degree grid: mean/min/max height from the noise alone (before) and from the sampler (after), the level and plateau shares and the
/// global maximum. Optionally (env PERIAPSIS_TOPO_RGB, a raw 900x450 RGB dump of a community map; never in the repo) registers that map's longitude origin against the flats and reports the correlation.
/// </summary>
public class SmallMoonTopographyTests
{
    private const int Body = 7;
    private readonly ITestOutputHelper _out;
    public SmallMoonTopographyTests(ITestOutputHelper o) => _out = o;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Biome_bands_follow_the_public_description()
    {
        var cat = BodyElevationCatalog.Load(KspCorpus.InstallRootRequired)!;
        var sampler = cat.Sampler;
        var noise = cat.ProceduralTerrains[Body];
        Assert.True(cat.Biomes!.TryGetMap(Body, out var map));
        var n = map.Attributes.Count;
        var cnt = new long[n]; var sumB = new double[n]; var sumA = new double[n];
        var minA = new double[n]; var maxA = new double[n]; var maxB = new double[n]; var lvl = new long[n]; var plat = new long[n];
        Array.Fill(minA, double.MaxValue);
        double globalMax = 0; long all = 0, levelAll = 0, platAll = 0;
        for (var lat = -89.75; lat < 90; lat += 0.5)
            for (var lon = -179.75; lon < 180; lon += 0.5)
            {
                var la = lat * Math.PI / 180; var lo = lon * Math.PI / 180;
                if (cat.Biomes.Lookup(Body, la, lo) is not { } s || !sampler.TryGetElevationMetres(Body, la, lo, out var h)) continue;
                var b = s.AttributeIndex; var hb = noise.ElevationMetres(la, lo);
                cnt[b]++; sumB[b] += hb; sumA[b] += h; minA[b] = Math.Min(minA[b], h); maxA[b] = Math.Max(maxA[b], h); maxB[b] = Math.Max(maxB[b], hb);
                all++; globalMax = Math.Max(globalMax, h);
                if (Math.Abs(h) < 0.5) { lvl[b]++; levelAll++; }
                if (h > 4500) { plat[b]++; platAll++; }
            }
        // Spots for the landed pictures: the highest highland point well inside its biome, and a midland point near 2,300 m.
        foreach (var (name, want) in new[] { ("Highlands", 5400.0), ("Midlands", 2300.0) })
        {
            (double lat, double lon, double h, double err) pick = (0, 0, 0, double.MaxValue);
            for (var lat = -60.0; lat < 60; lat += 1)
                for (var lon = -179.5; lon < 180; lon += 1)
                {
                    var la = lat * Math.PI / 180; var lo = lon * Math.PI / 180;
                    if (cat.Biomes.Lookup(Body, la, lo) is not { } s || map.Attributes[s.AttributeIndex].Name != name) continue;
                    var ok = true;
                    foreach (var (dl, dn) in new[] { (-2, 0), (2, 0), (0, -2), (0, 2) })
                    {
                        var s2 = cat.Biomes.Lookup(Body, (lat + dl) * Math.PI / 180, (lon + dn) * Math.PI / 180);
                        ok &= s2 is { } q && q.AttributeIndex == s.AttributeIndex;
                    }
                    if (!ok || !sampler.TryGetElevationMetres(Body, la, lo, out var hh)) continue;
                    if (Math.Abs(hh - want) < pick.err) pick = (lat, lon, hh, Math.Abs(hh - want));
                }
            _out.WriteLine($"SPOT {name}: lat {pick.lat:F1} lon {pick.lon:F1} height {pick.h:F0} m");
        }
        var mean = new Dictionary<string, double>();
        for (var i = 0; i < n; i++)
        {
            var c = Math.Max(cnt[i], 1);
            mean[map.Attributes[i].Name] = sumA[i] / c;
            _out.WriteLine($"{map.Attributes[i].Name,-14} pts {cnt[i],6}  before mean {sumB[i] / c:F0} max {maxB[i]:F0}  after mean {sumA[i] / c:F0} min {minA[i]:F0} max {maxA[i]:F0}  level {lvl[i] / (double)c:F3}  >4500 m {plat[i] / (double)c:F3}");
        }
        _out.WriteLine($"global max {globalMax:F0} m; level share {levelAll / (double)all:F3}; above 4500 m share {platAll / (double)all:F3}");
        Assert.True(mean["Lowlands"] < mean["Midlands"] && mean["Midlands"] < mean["Highlands"]);
        Assert.InRange(mean["Midlands"], 1900, 2600);
        Assert.True(globalMax > 5700 && globalMax < 6000, $"{globalMax}");
        Assert.True(sampler.MaximumProceduralElevationMetres(Body) >= globalMax, "the mesh bound must cover the tallest mesa");
        Assert.True(maxA[Array.FindIndex(map.Attributes.ToArray(), a => a.Name == "Greater Flats")] < 3500);
        // Plan 2218 merge: the per-group slope report (plan 1419b) runs with the band check; it prints only.
        Slope_distribution_per_group();
    }

    /// <summary>Plan 1419b: slope (degrees, from heights 0.1 degree = about 105 m apart) at points 0.5 degrees apart, per biome group: p50 / p90 / p99.</summary>
    private void Slope_distribution_per_group()
    {
        var cat = BodyElevationCatalog.Load(KspCorpus.InstallRootRequired)!;
        var sampler = cat.Sampler;
        Assert.True(cat.Biomes!.TryGetMap(Body, out var map));
        const double step = 0.1, radius = 60000.0;
        var perGroup = new Dictionary<string, List<double>>();
        double H(double lat, double lon) { sampler.TryGetElevationMetres(Body, lat * Math.PI / 180, lon * Math.PI / 180, out var h); return h; }
        for (var lat = -80.0; lat < 80; lat += 0.5)
            for (var lon = -179.75; lon < 180; lon += 0.5)
            {
                if (cat.Biomes.Lookup(Body, lat * Math.PI / 180, lon * Math.PI / 180) is not { } s) continue;
                var name = map.Attributes[s.AttributeIndex].Name;
                var key = name.Contains("Flats") ? "Flats" : name;
                var dy = (H(lat + step, lon) - H(lat - step, lon)) / (2 * step * Math.PI / 180 * radius);
                var dx = (H(lat, lon + step) - H(lat, lon - step)) / (2 * step * Math.PI / 180 * radius * Math.Cos(lat * Math.PI / 180));
                var deg = Math.Atan(Math.Sqrt(dx * dx + dy * dy)) * 180 / Math.PI;
                if (!perGroup.TryGetValue(key, out var l)) perGroup[key] = l = new List<double>();
                l.Add(deg);
            }
        foreach (var (k, l) in perGroup)
        {
            l.Sort();
            _out.WriteLine($"SLOPE {k,-10} n {l.Count,6}  p50 {l[l.Count / 2]:F1}  p90 {l[l.Count * 9 / 10]:F1}  p99 {l[l.Count * 99 / 100]:F1} deg");
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Correlation_with_the_community_map()
    {
        var path = Environment.GetEnvironmentVariable("PERIAPSIS_TOPO_RGB");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        var rgb = File.ReadAllBytes(path); const int W = 900, H = 450;
        var cat = BodyElevationCatalog.Load(KspCorpus.InstallRootRequired)!;
        var sampler = cat.Sampler; var noise = cat.ProceduralTerrains[Body];
        Assert.True(cat.Biomes!.TryGetMap(Body, out var map));
        double Scalar(int x, int y)
        {
            double r = rgb[(y * W + x) * 3] / 255.0, g = rgb[(y * W + x) * 3 + 1] / 255.0, b = rgb[(y * W + x) * 3 + 2] / 255.0;
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn;
            if (mx < 0.35) return 0.0;
            if (mx > 0.8 && mx > 0 && d / mx < 0.45) return 1.0;
            double hue = d < 1e-9 ? 0 : mx == r ? 60 * (((g - b) / d + 6) % 6) : mx == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            return 0.1 + 0.8 * Math.Clamp((240 - hue) / 240, 0, 1);
        }
        double Img(double latDeg, double lonDeg, int shift, bool mirrorLon, bool mirrorLat)
        {
            var lo = mirrorLon ? -lonDeg : lonDeg; var la = mirrorLat ? -latDeg : latDeg;
            var x = (int)Math.Floor((((lo + shift + 180) % 360 + 360) % 360) / 360 * W) % W;
            var y = Math.Clamp((int)((90 - la) / 180 * H), 0, H - 1);
            return Scalar(x, y);
        }
        var pts = new List<(double lat, double lon, bool flats, double hn, double hs, int biome)>();
        for (var lat = -88.0; lat < 90; lat += 2)
            for (var lon = -179.0; lon < 180; lon += 2)
            {
                var la = lat * Math.PI / 180; var lo = lon * Math.PI / 180;
                if (cat.Biomes.Lookup(Body, la, lo) is not { } s || !sampler.TryGetElevationMetres(Body, la, lo, out var hs)) continue;
                pts.Add((lat, lon, map.Attributes[s.AttributeIndex].Name.Contains("Flats"), noise.ElevationMetres(la, lo), hs, s.AttributeIndex));
            }
        double best = -1; (int, bool, bool) bv = (0, false, false);
        foreach (var shift in Enumerable.Range(0, 24).Select(i => i * 15))
            foreach (var ml in new[] { false, true })
                foreach (var mt in new[] { false, true })
                {
                    double inter = 0, uni = 0;
                    foreach (var p in pts)
                    {
                        var dark = Img(p.lat, p.lon, shift, ml, mt) <= 0.05;
                        if (dark && p.flats) inter++; if (dark || p.flats) uni++;
                    }
                    var iou = inter / uni;
                    if (shift % 90 == 0) _out.WriteLine($"shift {shift} mirrorLon {ml} mirrorLat {mt}: flats overlap (IoU) {iou:F3}");
                    if (iou > best) { best = iou; bv = (shift, ml, mt); }
                }
        _out.WriteLine($"BEST shift {bv.Item1} mirrorLon {bv.Item2} mirrorLat {bv.Item3}: IoU {best:F3}");
        var img = pts.Select(p => Img(p.lat, p.lon, bv.Item1, bv.Item2, bv.Item3)).ToArray();
        _out.WriteLine($"Pearson noise {Pearson(pts.Select(p => p.hn).ToArray(), img):F3}  sampler {Pearson(pts.Select(p => p.hs).ToArray(), img):F3}");
        _out.WriteLine($"Spearman noise {Pearson(Ranks(pts.Select(p => p.hn).ToArray()), Ranks(img)):F3}  sampler {Pearson(Ranks(pts.Select(p => p.hs).ToArray()), Ranks(img)):F3}");
        Assert.True(Pearson(Ranks(pts.Select(p => p.hs).ToArray()), Ranks(img)) >= 0.48, "rank correlation with the community map");
        for (var i = 0; i < map.Attributes.Count; i++)
        {
            var sel = Enumerable.Range(0, pts.Count).Where(k => pts[k].biome == i).ToArray();
            if (sel.Length > 0) _out.WriteLine($"{map.Attributes[i].Name,-14} image mean {sel.Average(k => img[k]):F2}  image high (>0.75) share {sel.Count(k => img[k] > 0.75) / (double)sel.Length:F2}");
        }
        var red = Enumerable.Range(0, pts.Count).Where(k => img[k] > 0.75).ToArray();
        _out.WriteLine($"image red/white points {red.Length}: our sampler height > 4500 m on {red.Count(k => pts[k].hs > 4500) / (double)Math.Max(red.Length, 1):F2}, mean {red.Average(k => pts[k].hs):F0} m");
        var ours = Enumerable.Range(0, pts.Count).Where(k => pts[k].hs > 4500).ToArray();
        _out.WriteLine($"our >4500 m points {ours.Length}: image red/white on {ours.Count(k => img[k] > 0.75) / (double)Math.Max(ours.Length, 1):F2}");
    }

    private static double Pearson(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), sab = 0, sa = 0, sb = 0;
        for (var i = 0; i < a.Length; i++) { sab += (a[i] - ma) * (b[i] - mb); sa += (a[i] - ma) * (a[i] - ma); sb += (b[i] - mb) * (b[i] - mb); }
        return sab / Math.Sqrt(sa * sb);
    }

    private static double[] Ranks(double[] v)
    {
        var idx = Enumerable.Range(0, v.Length).OrderBy(i => v[i]).ToArray(); var r = new double[v.Length];
        for (var i = 0; i < idx.Length;)
        {
            var j = i; while (j + 1 < idx.Length && v[idx[j + 1]] == v[idx[i]]) j++;
            for (var k = i; k <= j; k++) r[idx[k]] = (i + j) / 2.0;
            i = j + 1;
        }
        return r;
    }
}
