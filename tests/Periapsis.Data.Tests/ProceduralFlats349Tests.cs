// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 349: the level floor of the small moon's planet term (stored lowest band 0.001 of the amplitude wide).</summary>
[Trait("Tier", "Slow")]
public class ProceduralFlats349Tests
{
    private readonly ITestOutputHelper _out;
    public ProceduralFlats349Tests(ITestOutputHelper output) => _out = output;

    private const double Radius = 60_000;

    // The stored values of id 7 (docs/14 7.23.4).
    private static PlanetNoiseTerm Term() => new(100, 23123, 5000, 4, 0.4, 10, 0.4, 50, 0.5);

    private static double Metres(PlanetNoiseTerm t, double lat, double lon)
    {
        var cl = Math.Cos(lat);
        return t.Metres(cl * Math.Cos(lon), cl * Math.Sin(lon), Math.Sin(lat));
    }

    /// <summary>Largest deviation from the mean over a disc of the given radius (metres) round a point.</summary>
    private static double Deviation(PlanetNoiseTerm t, double latDeg, double lonDeg, double discMetres)
    {
        double min = double.MaxValue, max = double.MinValue;
        var lat0 = latDeg * Math.PI / 180; var lon0 = lonDeg * Math.PI / 180;
        for (int i = -20; i <= 20; i++)
            for (int j = -20; j <= 20; j++)
            {
                var dx = i / 20.0 * discMetres; var dy = j / 20.0 * discMetres;
                if (dx * dx + dy * dy > discMetres * discMetres) continue;
                var h = Metres(t, lat0 + dy / Radius, lon0 + dx / (Radius * Math.Cos(lat0)));
                min = Math.Min(min, h); max = Math.Max(max, h);
            }
        return max - min;
    }

    // The three checks below were separate facts; one fact runs them over one term (merged, Slow class).
    [Fact]
    public void Level_floor_is_flat_its_slopes_meet_it_smoothly_and_the_widest_flats_are_kilometres_across()
    {
        LevelFloor_IsFlatToCentimetresOverHundredsOfMetres_AndMeetsItsSlopesSmoothly();
        Slopes_StillReachTheStoredAmplitude_WithoutAStepAtTheFloor();
        WidestFlats_AreKilometresAcross();
    }

    private void LevelFloor_IsFlatToCentimetresOverHundredsOfMetres_AndMeetsItsSlopesSmoothly()
    {
        var t = Term();
        var devs = new List<double>();
        int flat = 0, n = 0;
        // Plan 759: every third degree (a 3 degree grid still puts about 5,000 points of the floor into the statistic); the 1 degree grid cost 3 to 10 s for the same claim.
        for (int la = -85; la <= 85; la += 3)
            for (int lo = -180; lo < 180; lo += 3)
            {
                n++;
                var latR = la * Math.PI / 180; var lonR = lo * Math.PI / 180;
                var h = Metres(t, latR, lonR);
                Assert.True(h >= 0);
                if (h > 0) continue;
                flat++;
                devs.Add(Deviation(t, la, lo, 300));
            }
        devs.Sort();
        var median = devs[devs.Count / 2];
        var p90 = devs[(int)(devs.Count * 0.9)];
        _out.WriteLine($"floor points {flat}/{n}; deviation over a 300 m disc: median {median:F4} p90 {p90:F4} max {devs[^1]:F3} m");
        Assert.True(flat > n / 10, "the floor is a good share of the sphere");
        Assert.True(median < 0.01, $"median deviation {median} m");
        Assert.True(p90 < 0.2, $"90th percentile deviation {p90} m");
    }

    private void Slopes_StillReachTheStoredAmplitude_WithoutAStepAtTheFloor()
    {
        var t = Term();
        double max = 0, maxStep = 0;
        for (int la = -85; la <= 85; la++)
            for (int lo = -180; lo < 180; lo++)
            {
                var h = Metres(t, la * Math.PI / 180, lo * Math.PI / 180);
                max = Math.Max(max, h);
                // 100 m east: no cliff next to a level floor.
                var h2 = Metres(t, la * Math.PI / 180, lo * Math.PI / 180 + 100.0 / (Radius * Math.Max(0.05, Math.Cos(la * Math.PI / 180))));
                if (Math.Min(h, h2) < 30) maxStep = Math.Max(maxStep, Math.Abs(h2 - h));
            }
        _out.WriteLine($"max {max:F0} m; largest change over 100 m at the foot (under 30 m) {maxStep:F1} m");
        Assert.InRange(max, 4000, 5750);
        Assert.True(maxStep < 40, $"{maxStep} m in 100 m");
    }

    private void WidestFlats_AreKilometresAcross()
    {
        var t = Term();
        var best = new List<(double Radius, int La, int Lo)>();
        for (int la = -60; la <= 60; la += 2)
            for (int lo = -180; lo < 180; lo += 2)
            {
                double r = 0;
                for (var m = 1000.0; m <= 12000.0; m += 1000.0)
                {
                    var ok = true;
                    for (int a = 0; a < 12 && ok; a++)
                    {
                        var th = a * Math.PI / 6;
                        ok = Metres(t, la * Math.PI / 180 + m * Math.Sin(th) / Radius, lo * Math.PI / 180 + m * Math.Cos(th) / (Radius * Math.Cos(la * Math.PI / 180))) <= 0;
                    }
                    if (!ok || Metres(t, la * Math.PI / 180, lo * Math.PI / 180) > 0) break;
                    r = m;
                }
                best.Add((r, la, lo));
            }
        best.Sort((a, b) => b.Radius.CompareTo(a.Radius));
        _out.WriteLine("widest flats (level radius m, lat, elevation-map lon): " + string.Join("; ", best.Take(6).Select(b => $"{b.Radius} {b.La} {b.Lo}")));
        Assert.True(best[0].Radius >= 5000, $"widest level radius {best[0].Radius} m");
    }
}
