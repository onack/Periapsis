// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Scene;
using Periapsis.ModHost.Native.Bodies;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1650: the visual enhancements mod's clouds and night lights read natively. Fixture tests of the cube bake and the colour rule; corpus tests
/// (<c>PERIAPSIS_MOD_CORPUS</c>) of the stock config pack: every layer read, and the cube orientation measured against the home body's land.
/// </summary>
[Collection("NativeWorld")]
public sealed class EveOverlayTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "BoulderCo" };

    private readonly ITestOutputHelper _out;

    public EveOverlayTests(ITestOutputHelper o) => _out = o;

    private static EveOverlays.CubeFaces SolidFaces()
    {
        // Face k is filled with red = 40 k + 10, so a sample names its face.
        var faces = new byte[6][];
        for (var k = 0; k < 6; k++)
        {
            faces[k] = new byte[4 * 4 * 4];
            for (var i = 0; i < faces[k].Length; i += 4)
            {
                faces[k][i] = (byte)(40 * k + 10);
                faces[k][i + 3] = 255;
            }
        }
        return new EveOverlays.CubeFaces(4, faces);
    }

    [Fact]
    public void Cube_bake_puts_the_poles_on_the_y_faces_and_the_equator_on_the_sides()
    {
        var image = EveOverlays.BakeCube(SolidFaces(), new EveOverlays.CubeOrientation(0, 1, false), 0, width: 64);
        Assert.Equal(64, image.Width);
        Assert.Equal(32, image.Height);
        byte At(int x, int y) => image.Rgba[(y * 64 + x) * 4 + 3];
        Assert.Equal(40 * 3 + 10, At(0, 0)); // row 0 is the south: -Y
        Assert.Equal(40 * 2 + 10, At(0, 31)); // north: +Y
        Assert.Equal(40 * 0 + 10, At(0, 16)); // longitude ~0: +X
        Assert.Equal(40 * 4 + 10, At(16, 16)); // 90 degrees: +Z
        Assert.Equal(40 * 1 + 10, At(32, 16)); // 180: -X
        Assert.Equal(40 * 5 + 10, At(48, 16)); // 270: -Z
        Assert.Equal(255, image.Rgba[(16 * 64 + 16) * 4]); // a mask: the colour is white, the channel is the coverage
    }

    [Fact]
    public void Colours_in_0_to_255_are_scaled_and_0_to_1_kept()
    {
        Assert.Equal(new[] { 0.4, 0.4, 0.6, 1.0 }, EveOverlays.Colour("102,102,153,255"));
        Assert.Equal(new[] { 0.5, 0.25, 1.0, 1.0 }, EveOverlays.Colour("0.5,0.25,1"));
    }

    private static string? CorpusGameData()
    {
        var corpus = ModTier.Root(Needs);
        return corpus is not null && Directory.Exists(Path.Combine(corpus, "GameData", "BoulderCo")) ? Path.Combine(corpus, "GameData") : null;
    }

    /// <summary>The stock config pack: 9 cloud layers on 5 bodies, night lights on the home body, 0 warnings.</summary>
    [Trait("Tier", "Install")]
    [ModFact("BoulderCo")]
    public void The_stock_config_pack_gives_every_layer()
    {
        if (CorpusGameData() is not { } gameData)
            return;
        var database = ConfigDatabase.Build(gameData);
        var infos = new List<string>();
        var warnings = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var source = new EveOverlays();
        var clouds = source.Clouds(database, infos, warnings)!;
        var lights = source.CityLights(database, infos, warnings)!;
        _out.WriteLine($"read in {clock.ElapsedMilliseconds} ms");
        foreach (var line in infos.Concat(warnings))
            _out.WriteLine(line);
        foreach (var c in clouds)
        {
            var covered = 0;
            for (var i = 3; i < c.Image.Rgba.Length; i += 4)
                if (c.Image.Rgba[i] > 64)
                    covered++;
            _out.WriteLine($"{c.Name}: {c.BodyName} at {c.AltitudeMetres} m, colour {string.Join(",", c.Colour.Select(v => v.ToString("F3")))}, speed {c.EquatorialSpeedMetresPerSecond} m/s, " +
                           $"{c.Image.Width}x{c.Image.Height}, cover > 25 %: {covered} of {c.Image.Width * c.Image.Height}");
            Assert.True(covered > 0, c.Name + " has no cloud");
        }
        Assert.Empty(warnings);
        Assert.Equal(9, clouds.Count);
        Assert.Equal(5, clouds.Select(c => c.BodyName).Distinct().Count());
        Assert.Equal(5, clouds.Count(c => c.BodyName == "Eve"));
        Assert.Contains(clouds, c => c.BodyName == "Kerbin" && System.Math.Abs(c.AltitudeMetres - 4000) < 1e-9);
        Assert.Single(lights);
        Assert.Equal("Kerbin", lights[0].BodyName);
        // Plan 1675: every layer names a detail texture, and the night lights a light detail; all are read.
        foreach (var c in clouds)
            _out.WriteLine($"{c.Name}: detail {c.Detail?.Width}x{c.Detail?.Height}, scale {c.DetailScale}, fade {c.DetailDistancePerMetre}");
        Assert.All(clouds, c => Assert.True(c.Detail is not null && c.DetailScale > 0 && c.DetailDistancePerMetre > 0, c.Name + " has no detail"));
        Assert.Contains(clouds, c => c.BodyName == "Kerbin" && System.Math.Abs(c.DetailScale - 30) < 1e-9 && System.Math.Abs(c.DetailDistancePerMetre - 2e-6) < 1e-15);
        Assert.NotNull(lights[0].LightDetail);
        var ld = lights[0].LightDetail!;
        var sums = new double[4];
        var mins = new[] { 255, 255, 255, 255 };
        for (var i = 0; i < ld.Rgba.Length; i++)
        {
            sums[i % 4] += ld.Rgba[i];
            mins[i % 4] = System.Math.Min(mins[i % 4], ld.Rgba[i]);
        }
        _out.WriteLine($"light detail {ld.Width}x{ld.Height}: mean RGBA {string.Join(",", sums.Select(s => (s / (ld.Rgba.Length / 4)).ToString("F1")))}, min {string.Join(",", mins)}");
    }

    /// <summary>
    /// The two-half texture (<c>TEX_CUBE_2</c>, the home body's cloud map): of the ways to lay the two square halves side by side (order, each mirrored
    /// across or not, each flipped up-down or not), the step across the two seams against the step between neighbouring columns inside a half.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("BoulderCo")]
    public void Two_half_layout_is_measured()
    {
        if (CorpusGameData() is not { } gameData)
            return;
        var database = ConfigDatabase.Build(gameData);
        var n = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairN")!;
        var p = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairP")!;
        int s = n.Width, h = n.Height;
        int V(BodyImage im, int x, int y, bool mx, bool my)
        {
            var i = ((my ? h - 1 - y : y) * s + (mx ? s - 1 - x : x)) * 4;
            return System.Math.Max(im.Rgba[i], System.Math.Max(im.Rgba[i + 1], im.Rgba[i + 2]));
        }
        double Step(BodyImage a, int xa, bool amx, bool amy, BodyImage b, int xb, bool bmx, bool bmy)
        {
            double sum = 0;
            for (var y = 0; y < h; y++)
                sum += System.Math.Abs(V(a, xa, y, amx, amy) - V(b, xb, y, bmx, bmy));
            return sum / h;
        }
        var inside = (Step(n, s / 2, false, false, n, s / 2 + 1, false, false) + Step(p, s / 2, false, false, p, s / 2 + 1, false, false)) / 2;
        _out.WriteLine($"step inside a half {inside:F2}");
        var results = new List<(string Name, double Seam)>();
        foreach (var swap in new[] { false, true })
            foreach (var amx in new[] { false, true })
                foreach (var amy in new[] { false, true })
                    foreach (var bmx in new[] { false, true })
                        foreach (var bmy in new[] { false, true })
                        {
                            var (a, b) = swap ? (p, n) : (n, p);
                            var seam = (Step(a, s - 1, amx, amy, b, 0, bmx, bmy) + Step(b, s - 1, bmx, bmy, a, 0, amx, amy)) / 2;
                            results.Add(($"{(swap ? "P|N" : "N|P")} a mx{amx} my{amy} b mx{bmx} my{bmy}", seam));
                        }
        foreach (var r in results.OrderBy(r => r.Seam).Take(6))
            _out.WriteLine($"{r.Name}: seam step {r.Seam:F2}");
        var plain = results.Single(r => r.Name == "N|P a mxFalse myFalse b mxFalse myFalse");
        _out.WriteLine($"as read (N|P, no mirror): seam step {plain.Seam:F2}");
    }

    [Fact]
    public void Two_half_bake_puts_P_north_and_N_south()
    {
        BodyImage Solid(byte r)
        {
            var px = new byte[8 * 8 * 4];
            for (var i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 3] = 255; }
            return new BodyImage(8, 8, px);
        }
        var image = EveOverlays.BakeTwoHalf(Solid(50), Solid(200), width: 32);
        Assert.Equal(200, image.Rgba[(15 * 32 + 3) * 4]);
        Assert.Equal(50, image.Rgba[(0 * 32 + 3) * 4]);
    }

    /// <summary>Plan 1653: the baked home-body map has no seam: the step across the equator row is like the step between neighbouring rows.</summary>
    [Trait("Tier", "Install")]
    [ModFact("BoulderCo")]
    public void Two_half_bake_has_no_equator_seam()
    {
        if (CorpusGameData() is not { } gameData)
            return;
        var database = ConfigDatabase.Build(gameData);
        var n = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairN")!;
        var p = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairP")!;
        var image = EveOverlays.BakeTwoHalf(n, p);
        int w = image.Width, h = image.Height;
        double RowStep(int y)
        {
            double sum = 0;
            for (var x = 0; x < w; x++)
                sum += System.Math.Abs(image.Rgba[(y * w + x) * 4 + 1] - image.Rgba[((y + 1) * w + x) * 4 + 1]);
            return sum / w;
        }
        var band = (int)(h * 10 / 180.0);
        var seam = Enumerable.Range(h / 2 - band, 2 * band).Max(RowStep);
        var near = (Enumerable.Range(h / 4 - band, 2 * band).Average(RowStep) + Enumerable.Range(3 * h / 4 - band, 2 * band).Average(RowStep)) / 2;
        // A seam step between columns (the old side-by-side read) shows as a jump at x = w/2 too: measure it.
        double col = 0;
        for (var y = 0; y < h; y++)
            col += System.Math.Abs(image.Rgba[(y * w + w / 2 - 1) * 4 + 1] - image.Rgba[(y * w + w / 2) * 4 + 1]);
        _out.WriteLine($"equator step {seam:F2}, neighbouring rows {near:F2}, centre column step {col / h:F2}");
        Assert.True(seam < 3 * near + 5, $"equator step {seam:F2} against {near:F2}");
    }

    /// <summary>
    /// Plan 1653: whether each half is one hemisphere whose square border is the equator (the halves look centred on a pole). For each of the 8
    /// symmetries of the square, the mean step between N's border texel and P's at the mapped place, against the same with P's border turned half a
    /// side along the perimeter (unrelated texels).
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("BoulderCo")]
    public void Two_half_border_match_is_measured()
    {
        if (CorpusGameData() is not { } gameData)
            return;
        var database = ConfigDatabase.Build(gameData);
        var n = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairN")!;
        var p = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairP")!;
        int s = n.Width;
        int V(BodyImage im, int x, int y)
        {
            var i = (y * s + x) * 4;
            return System.Math.Max(im.Rgba[i], System.Math.Max(im.Rgba[i + 1], im.Rgba[i + 2]));
        }
        var border = new List<(int X, int Y)>();
        for (var i = 0; i < s; i++) border.Add((i, 0));
        for (var i = 1; i < s; i++) border.Add((s - 1, i));
        for (var i = s - 2; i >= 0; i--) border.Add((i, s - 1));
        for (var i = s - 2; i > 0; i--) border.Add((0, i));
        (int, int) G(int g, int x, int y)
        {
            if ((g & 1) != 0) x = s - 1 - x;
            if ((g & 2) != 0) y = s - 1 - y;
            return (g & 4) != 0 ? (y, x) : (x, y);
        }
        for (var g = 0; g < 8; g++)
        {
            double same = 0, shifted = 0;
            for (var k = 0; k < border.Count; k++)
            {
                var (bx, by) = border[k];
                var (px, py) = G(g, bx, by);
                same += System.Math.Abs(V(n, bx, by) - V(p, px, py));
                var (sx, sy) = border[(k + s / 2) % border.Count];
                var (qx, qy) = G(g, sx, sy);
                shifted += System.Math.Abs(V(n, bx, by) - V(p, qx, qy));
            }
            _out.WriteLine($"symmetry {g}: border step {same / border.Count:F2}, shifted {shifted / border.Count:F2}");
        }
        // Inset from the border and shift along it, best of each symmetry.
        for (var g = 0; g < 8; g++)
        {
            var best = (Step: double.MaxValue, Inset: 0, Shift: 0);
            foreach (var inset in new[] { 0, 1, 2, 4, 8 })
                for (var shift = -s; shift <= s; shift += 8)
                {
                    double sum = 0;
                    var count = 0;
                    for (var k = 0; k < border.Count; k += 7)
                    {
                        var (bx, by) = border[k];
                        var (sx, sy) = border[((k + shift) % border.Count + border.Count) % border.Count];
                        var (px, py) = G(g, sx, sy);
                        int In(int c) => c == 0 ? inset : c == s - 1 ? s - 1 - inset : c;
                        sum += System.Math.Abs(V(n, In(bx), In(by)) - V(p, In(px), In(py)));
                        count++;
                    }
                    if (sum / count < best.Step)
                        best = (sum / count, inset, shift);
                }
            _out.WriteLine($"symmetry {g}: best border step {best.Step:F2} at inset {best.Inset}, shift {best.Shift}");
        }
        // The same on circles about the centre (an azimuthal map has its equator on a circle), radius as a fraction of half a side.
        foreach (var r in new[] { 0.5, 0.7, 0.8, 0.9, 0.95, 1.0, 1.1, 1.2, 1.3, 1.414 })
            for (var g = 0; g < 8; g++)
            {
                double same = 0, shifted = 0;
                var count = 0;
                const int m = 4096;
                for (var k = 0; k < m; k++)
                {
                    var a = 2 * System.Math.PI * k / m;
                    int X(double ang) => (int)(s / 2.0 + r * s / 2.0 * System.Math.Cos(ang));
                    int Y(double ang) => (int)(s / 2.0 + r * s / 2.0 * System.Math.Sin(ang));
                    int bx = X(a), by = Y(a), sx = X(a + 1.0), sy = Y(a + 1.0);
                    if (bx < 0 || by < 0 || bx >= s || by >= s || sx < 0 || sy < 0 || sx >= s || sy >= s)
                        continue;
                    var (px, py) = G(g, bx, by);
                    var (qx, qy) = G(g, sx, sy);
                    same += System.Math.Abs(V(n, bx, by) - V(p, px, py));
                    shifted += System.Math.Abs(V(n, bx, by) - V(p, qx, qy));
                    count++;
                }
                if (count > 0 && g == 4 || count > 0 && same / count < 0.6 * shifted / count)
                    _out.WriteLine($"circle r {r:F2} symmetry {g}: step {same / count:F2}, shifted {shifted / count:F2}, n {count}");
            }
    }

    /// <summary>
    /// The cube orientation: of the 16 candidates (four quarter turns, two longitude senses, rows flipped or not), the night-light mask's lit texels must
    /// lie over the home body's land (elevation above the datum) for the chosen one, far more than for any other.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("BoulderCo")]
    public void City_lights_orientation_is_measured()
    {
        if (CorpusGameData() is not { } gameData || StockInstall.Root is not { } install)
            return;
        var database = ConfigDatabase.Build(gameData);
        var cube = EveOverlays.ReadCube(database, "BoulderCo/Textures/cube");
        Assert.NotNull(cube);
        var catalogue = BodyElevationCatalog.Load(install);
        Assert.NotNull(catalogue);
        var home = StockBodyConfigGenerator.BodyIdByName["Kerbin"];
        const int w = 360;
        var land = new bool[w * (w / 2)];
        for (var y = 0; y < w / 2; y++)
            for (var x = 0; x < w; x++)
            {
                var lat = ((y + 0.5) / (w / 2) - 0.5) * System.Math.PI;
                var lon = (x + 0.5) / w * 2 * System.Math.PI;
                land[y * w + x] = catalogue!.Sampler.TryGetElevationMetres(home, lat, lon, out var h) && h > 0;
            }
        _out.WriteLine($"land share {land.Count(b => b) / (double)land.Length:F3}");
        var scores = new List<(EveOverlays.CubeOrientation O, double Share, int Lit)>();
        foreach (var turns in new[] { 0, 1, 2, 3 })
            foreach (var sign in new[] { 1, -1 })
                foreach (var flip in new[] { false, true })
                {
                    var o = new EveOverlays.CubeOrientation(turns, sign, flip);
                    var image = EveOverlays.BakeCube(cube!, o, 0, w);
                    int lit = 0, onLand = 0;
                    for (var i = 0; i < land.Length; i++)
                        if (image.Rgba[i * 4 + 3] > 32)
                        {
                            lit++;
                            if (land[i])
                                onLand++;
                        }
                    var share = lit > 0 ? onLand / (double)lit : 0;
                    scores.Add((o, share, lit));
                    _out.WriteLine($"{o}: lit {lit}, on land {share:F3}");
                }
        var best = scores.OrderByDescending(s => s.Share).ToList();
        Assert.Equal(EveOverlays.Orientation, best[0].O);
        Assert.True(best[0].Share > 0.8,$"best share {best[0].Share:F3}");
        Assert.True(best[1].Share < best[0].Share - 0.1, $"runner-up {best[1].O} {best[1].Share:F3}");
    }

    /// <summary>
    /// Plan 1661: which radial map inside a half makes the two hemispheres meet at the equator. For each candidate (hemi-octahedral; azimuthal
    /// equidistant, equal-area, stereographic and orthographic with the equator on the inscribed circle) and each placement of the south half (the 8
    /// symmetries of the square, then a turn about the pole for the circular maps), the mean step between the two halves 0.5 degrees either side of the
    /// equator, against the step between rows 1 degree apart at 30 degrees north inside one half.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact("BoulderCo")]
    public void Two_half_radial_map_is_measured()
    {
        if (CorpusGameData() is not { } gameData)
            return;
        var database = ConfigDatabase.Build(gameData);
        var n = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairN")!;
        var p = EveOverlays.ReadTexture(database, "BoulderCo/Atmosphere/Textures/fairP")!;
        var s = n.Width;
        var channel = 0;
        double V(BodyImage im, double x, double y)
        {
            var i = System.Math.Clamp((int)((x + 1) * 0.5 * s), 0, s - 1);
            var j = System.Math.Clamp((int)((y + 1) * 0.5 * s), 0, s - 1);
            var k = (j * s + i) * 4;
            return im.Rgba[k + channel];
        }
        var maps = new (string Name, bool Circular, System.Func<double, double, (double X, double Y)> F)[]
        {
            ("octahedral", false, (c, a) =>
            {
                double dx = System.Math.Sin(c) * System.Math.Cos(a), dy = System.Math.Sin(c) * System.Math.Sin(a), h = System.Math.Cos(c);
                var d = System.Math.Abs(dx) + System.Math.Abs(dy) + h;
                return (dx / d + dy / d, dx / d - dy / d);
            }),
            ("equidistant", true, (c, a) => (c / (System.Math.PI / 2) * System.Math.Cos(a), c / (System.Math.PI / 2) * System.Math.Sin(a))),
            ("equal-area", true, (c, a) => (System.Math.Sqrt(2) * System.Math.Sin(c / 2) * System.Math.Cos(a), System.Math.Sqrt(2) * System.Math.Sin(c / 2) * System.Math.Sin(a))),
            ("stereographic", true, (c, a) => (System.Math.Tan(c / 2) * System.Math.Cos(a), System.Math.Tan(c / 2) * System.Math.Sin(a))),
            ("orthographic", true, (c, a) => (System.Math.Sin(c) * System.Math.Cos(a), System.Math.Sin(c) * System.Math.Sin(a))),
        };
        (double, double) G(int g, (double X, double Y) q)
        {
            var (x, y) = q;
            if ((g & 1) != 0) x = -x;
            if ((g & 2) != 0) y = -y;
            return (g & 4) != 0 ? (y, x) : (x, y);
        }
        const int m = 1440;
        var e = 0.5 * System.Math.PI / 180;
        for (channel = 0; channel < 3; channel++)
        foreach (var (name, circular, f) in maps)
        {
            double inside = 0;
            for (var k = 0; k < m; k++)
            {
                var a = 2 * System.Math.PI * k / m;
                var (x1, y1) = f(System.Math.PI / 3 - e, a);
                var (x2, y2) = f(System.Math.PI / 3 + e, a);
                inside += System.Math.Abs(V(p, x1, y1) - V(p, x2, y2));
            }
            inside /= m;
            var best = (Step: double.MaxValue, G: 0, Turn: 0);
            double all = 0;
            var count = 0;
            for (var g = 0; g < 8; g++)
                for (var turn = 0; turn < (circular ? 360 : 1); turn += 1)
                {
                    double step = 0;
                    var t = turn * System.Math.PI / 180;
                    for (var k = 0; k < m; k += 4)
                    {
                        var a = 2 * System.Math.PI * k / m;
                        var (x1, y1) = f(System.Math.PI / 2 - e, a);
                        var (x2, y2) = G(g, f(System.Math.PI / 2 - e, a + t));
                        step += System.Math.Abs(V(p, x1, y1) - V(n, x2, y2));
                    }
                    step /= m / 4;
                    all += step;
                    count++;
                    if (step < best.Step)
                        best = (step, g, turn);
                }
            _out.WriteLine($"channel {channel} {name}: equator step {best.Step:F2} (symmetry {best.G}, turn {best.Turn}), mean of all placements {all / count:F2}, inside a half {inside:F2}");
        }
    }
}
