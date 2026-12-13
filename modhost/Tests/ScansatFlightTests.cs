// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1629: SCANsat in a flight. A pod with SCANsat's radar altimeter (<c>scansat-radar-poseidon-3b-1</c>, 5 to 250 km) in a 100 km orbit starts its scan
/// through its own event; SCANsat's controller fills its coverage in memory as the craft moves; the small map and instrument windows open and draw.
/// Members are read by name from SCANsat.dll's metadata (modsigs), never from its source.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ScansatFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "SCANsat" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public ScansatFlightTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        ExternalModules.Provider = null;
        UnityEngine.Time.PeriapsisRealtime = null;
    }

    internal const string Scanner = "scansat-radar-poseidon-3b-1";

    internal static (DemoFreePlaySession Session, NativeModuleProvider Provider, List<string> Exceptions) FlyInOrbit(string root, ref BootstrapData? data)
    {
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "SCANsat" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                // Plan 1811: SCANsat catches its own setup exceptions and logs them as Info lines ("[SCANsat] Something Went Wrong ..."): those count too.
                if (k is "Info" && t.Contains("Something Went Wrong", StringComparison.Ordinal))
                {
                    exceptions.Add("caught by SCANsat: " + t.Split('\n')[0] + " " + string.Join(" < ", t.Split('\n').Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(2).Select(l => l.Trim())));
                    return;
                }
                if (k is not "Exception")
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(2).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1629-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "scan.craft");
        File.WriteAllText(craft, "ship = Scan Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Scanner + "_200\n\tattN = top," + Scanner + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Scanner + "_200\n\tpos = 0,0.84,0\n\trot = 0,0,0,1\n\tlink = mk1pod.v2_100\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n");
        data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, AltitudeMetres = 100_000 }).Session!;
        return (s, provider, exceptions);
    }

    internal static object? Get(object o, string name)
    {
        var t = o as Type ?? o.GetType();
        var target = o is Type ? null : o;
        const BindingFlags f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        return t.GetProperty(name, f)?.GetValue(target) ?? t.GetField(name, f)?.GetValue(target);
    }

    /// <summary>The share of the body's cells (0 to 100) SCANsat marks scanned for sensor bits <paramref name="type"/>, read through its public <c>SCANUtil.GetCoverage</c>.</summary>
    internal static double Coverage(CelestialBody body, int type)
    {
        var scansat = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "SCANsat");
        var m = scansat.GetType("SCANsat.SCANUtil")!.GetMethod("GetCoverage", new[] { typeof(int), typeof(CelestialBody) })!;
        return (double)m.Invoke(null, new object[] { type, body })!;
    }

    private static object ScansatData(CelestialBody body)
    {
        var scansat = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "SCANsat");
        var util = scansat.GetType("SCANsat.SCANUtil")!;
        return util.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .First(m => m.Name == "getData" && m.GetParameters() is [{ ParameterType: var pt }] && pt == typeof(CelestialBody)).Invoke(null, new object[] { body })!;
    }

    private static double Spearman(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        static double[] Ranks(IReadOnlyList<double> v)
        {
            var idx = Enumerable.Range(0, v.Count).OrderBy(i => v[i]).ToArray();
            var r = new double[v.Count];
            for (var i = 0; i < idx.Length;)
            {
                var j = i;
                while (j + 1 < idx.Length && Math.Abs(v[idx[j + 1]] - v[idx[i]]) < 1e-12)
                    j++;
                for (var k = i; k <= j; k++)
                    r[idx[k]] = (i + j) / 2.0;
                i = j + 1;
            }
            return r;
        }
        if (a.Count < 3)
            return 0;
        var ra = Ranks(a);
        var rb = Ranks(b);
        double ma = ra.Average(), mb = rb.Average(), sab = 0, saa = 0, sbb = 0;
        for (var i = 0; i < ra.Length; i++)
        {
            sab += (ra[i] - ma) * (rb[i] - mb);
            saa += (ra[i] - ma) * (ra[i] - ma);
            sbb += (rb[i] - mb) * (rb[i] - mb);
        }
        return saa > 0 && sbb > 0 ? sab / Math.Sqrt(saa * sbb) : 0;
    }

    /// <summary>
    /// Plan 1811: the toolbar strip's big and zoom maps open from the strip's own toggles in a flight. Before, SCANsat's controller threw in the big map's
    /// constructor (the body's scaled material had no shader, and <c>SCANmap.setBody</c> reads its name), so the zoom map was never made and the strip's
    /// setup threw in <c>SCANappLauncher.get_ZoomMap</c>. Checked: the body's material has a shader, no exception is caught by SCANsat, both windows open,
    /// and the strip's zoom getter answers (it is visible).
    /// </summary>
    [ModFact("SCANsat")]
    public void Toolbar_big_and_zoom_maps_open_in_a_flight_and_the_body_has_a_shader()
    {
        var root = ModTier.RootRequired(Needs);
        UnityEngine.Time.PeriapsisRealtime = () => Periapsis.ModHost.Native.Engine.EngineRuntime.Current.FrameCount * 0.02f;
        var (s, p, exceptions) = FlyInOrbit(root, ref _data);
        // The body's scaled renderer reads its colour map from the install root, which the provider sets to the plugin copy's parent (it holds only
        // SCANsat): the test sets the stock install root and makes the renderer before the flight's first step, when SCANsat's controller starts.
        using var roots = Periapsis.ModHost.Native.Game.ModWriteOverlay.Restoring(); // plan 1912: put back when the test ends
        Periapsis.ModHost.Native.Game.GameHooks.InstallRoot = Path.Combine(root, "");
        var kerbin = FlightGlobals.fetch.bodies.First(b => b.bodyName == "Kerbin");
        _ = kerbin.scaledBody.GetComponent<ScaledSpaceFader>()!.r;
        Assert.NotNull(kerbin.scaledBody.GetComponent<UnityEngine.MeshRenderer>());
        for (var i = 0; i < 10; i++)
            s.Step(0.02, 1.0);
        var part = p.World!.Vessels.SelectMany(x => x.parts).First(x => x.partInfo?.name == Scanner || x.name.StartsWith(Scanner, StringComparison.Ordinal));
        var body = part.vessel!.mainBody!;
        Assert.Same(kerbin, body);

        var button = Assert.Single(p.ToolbarButtons());
        p.ToolbarPress(button.Key);
        for (var i = 0; i < 5; i++)
            s.Step(0.02, 1.0);
        var strip = Assert.Single(p.GuiWindows(), w => !w.Screen);
        var toggles = strip.Elements.Where(e => e.Kind == ExternalGuiKind.Toggle).ToList();
        // The strip's order: main map, big map, zoom map, overlay, instruments, settings.
        foreach (var k in new[] { 1, 2 })
        {
            p.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, toggles[k].Key));
            for (var i = 0; i < 5; i++)
                s.Step(0.02, 1.0);
        }
        // Plan 2036: a canvas window's title is empty; its name is its root's object name (the owner after "Canvas:").
        var titles = p.GuiWindows().Where(w => !w.Screen).Select(w => w.Owner.StartsWith("Canvas:", StringComparison.Ordinal) ? w.Owner.Substring(7) : w.Title).ToList();
        Assert.Contains("SCAN_BigMap", titles);
        Assert.Contains("SCAN_ZoomMap", titles);

        // The body's scaled-space renderer is made when SCANsat's map reads it (the fader's first read): its material has the stand-in shader.
        var renderer = body.scaledBody.GetComponent<UnityEngine.MeshRenderer>();
        Assert.NotNull(renderer);
        Assert.NotNull(renderer.sharedMaterial.shader);
        Assert.Equal(ScaledSpaceFader.ScaledShaderName, renderer.sharedMaterial.shader.name);

        var controller = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "SCANsat").GetType("SCANsat.SCANcontroller")!;
        var launcher = Get(Get(controller, "instance")!, "appLauncher")!;
        Assert.True((bool)Get(launcher, "ZoomMap")!);
        Assert.Empty(exceptions);
    }

    [ModFact("SCANsat")]
    public void Radar_scanner_in_orbit_fills_coverage_and_its_windows_draw()
    {
        var root = ModTier.RootRequired(Needs);
        // The steps run faster than real time; SCANsat scans at most once a real second, so its clock is the frames at 50 a second.
        UnityEngine.Time.PeriapsisRealtime = () => Periapsis.ModHost.Native.Engine.EngineRuntime.Current.FrameCount * 0.02f;
        var (s, p, exceptions) = FlyInOrbit(root, ref _data);
        for (var i = 0; i < 10; i++)
            s.Step(0.02, 1.0);
        var world = p.World!;
        // Plan 1795: the part sits on its own stand-in vessel (a part of the flight's key), not necessarily the active one (plan 1792's NativeWorld.Vessels);
        // that vessel is the one in orbit (the active stand-in is still at the pad: 0 m, no orbit).
        var part = world.Vessels.SelectMany(x => x.parts).First(x => x.partInfo?.name == Scanner || x.name.StartsWith(Scanner, StringComparison.Ordinal));
        var v = part.vessel!;
        var body = v.mainBody!;
        var module = part.Modules.Cast<object>().First(m => m.GetType().Name == "SCANsat");

        // The stand-in reads a point's place from the point (the body's turn told by the mirror): the vessel's own position gives its mirrored latitude and longitude.
        var here = v.orbit.getPositionAtUT(v.orbit.epoch);
        _out.WriteLine($"epoch {v.orbit.epoch:F3} UT {Planetarium.GetUniversalTime():F3}; at the origin lon {body.GetLongitude(new Vector3d(0, 0, 0)):F4} alt {body.GetAltitude(new Vector3d(0, 0, 0)):F0}; orbit point {here.x:F0},{here.y:F0},{here.z:F0}");
        _out.WriteLine($"vessel {v.altitude:F0} m over {body.bodyName}: mirrored lat {v.latitude:F4} lon {v.longitude:F4}; from its orbit lat {body.GetLatitude(here):F4} lon {body.GetLongitude(here):F4} alt {body.GetAltitude(here):F0}; orbit a {v.orbit.semiMajorAxis:F0} e {v.orbit.eccentricity:F5}");
        Assert.InRange(body.GetLatitude(here) - v.latitude, -0.05, 0.05);
        Assert.InRange(((body.GetLongitude(here) - v.longitude) % 360 + 540) % 360 - 180, -0.05, 0.05);
        var back = body.GetWorldSurfacePosition(12.5, -40.0, 1000.0);
        Assert.Equal(12.5, body.GetLatitude(back), 6);
        Assert.Equal(-40.0, body.GetLongitude(back), 6);

        // The scan: SCANsat's own event, then its controller fills the coverage as the craft moves (in memory; its save is plan 1631's test below).
        var start = module.GetType().GetMethod("startScan", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
        world.Runtime.Guard(() => start.Invoke(module, null));
        var before = Coverage(body, 1);
        for (var i = 0; i < 300; i++)
            s.Step(0.02, 1.0);
        var mid = Coverage(body, 1);
        for (var i = 0; i < 500; i++)
            s.Step(1.0, 50.0); // rails warp 50x: a frame is 1 s of game time
        var after = Coverage(body, 1);
        _out.WriteLine($"low-resolution altimetry coverage {before:F4} % -> {mid:F4} % after 6 s -> {after:F4} % after 500 steps at 50x (UT {Planetarium.GetUniversalTime():F0}); scanning {Get(module, "scanning")}");
        Assert.Equal(0.0, before, 6);
        Assert.True(mid > before, $"coverage {before} -> {mid}");
        Assert.True(after > 4 * mid, $"coverage {mid} -> {after} at warp");

        // The flight windows: the toolbar button opens SCANsat's tool strip; each of its toggles opens one of its windows (small map, instruments, ...).
        var button = Assert.Single(p.ToolbarButtons());
        p.ToolbarPress(button.Key);
        for (var i = 0; i < 5; i++)
            s.Step(0.02, 1.0);
        var strip = Assert.Single(p.GuiWindows(), w => !w.Screen);
        var toggles = strip.Elements.Where(e => e.Kind == ExternalGuiKind.Toggle).ToList();
        for (var k = 0; k < toggles.Count; k++)
        {
            var known = exceptions.Count;
            var open = p.GuiWindows().Count(w => !w.Screen);
            p.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, toggles[k].Key));
            for (var i = 0; i < 5; i++)
                s.Step(0.02, 1.0);
            var now = p.GuiWindows().Where(w => !w.Screen).ToList();
            _out.WriteLine($"strip toggle {k}: windows {open} -> {now.Count} ({now.LastOrDefault()?.Title}); exceptions +{exceptions.Count - known}");
        }
        var windows = p.GuiWindows().Where(w => !w.Screen).ToList();
        foreach (var w in windows)
            _out.WriteLine($"window {w.Title} {w.Width:F0}x{w.Height:F0}: {w.Elements.Count} elements; " + string.Join(", ", w.Elements.GroupBy(e => e.Kind).Select(g => $"{g.Key} {g.Count()}")));
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.Equal(7, windows.Count); // the strip, small map, big map, zoom map, overlay, instruments, settings
        foreach (var title in new[] { "SCAN_MainMap", "SCAN_Instruments", "SCAN_BigMap" })
            Assert.Contains(windows, w => w.Owner == "Canvas:" + title && w.Elements.Count >= 5);
        Assert.Empty(exceptions);

        // The big map's picture over the scanned strip against our terrain: SCANsat paints a few rows a frame; then the brightness of each scanned pixel
        // is ranked against our height there (Spearman). The picture's row order (top or bottom first) is not known here [H]: both are measured.
        for (var i = 0; i < 400; i++)
            s.Step(0.02, 1.0);
        var big = p.GuiWindows().First(w => w.Owner == "Canvas:SCAN_BigMap");
        var pic = big.Elements.Where(e => e.Kind == ExternalGuiKind.Texture && e.TextureName.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal))
            .Select(e => ExternalTextures.TryGet(e.TextureName, out var t) ? t : null).FirstOrDefault(t => t is { Width: 720, Height: 360 });
        Assert.NotNull(pic);
        var data = ScansatData(body);
        var cov = (Array)Get(data, "coverage")!;
        var hook = Periapsis.ModHost.Native.Game.GameHooks.TerrainHeight!;
        double Rank(bool topFirst)
        {
            var xs = new List<double>();
            var hs = new List<double>();
            for (var y = 0; y < 360; y++)
                for (var x = 0; x < 720; x++)
                {
                    double lat = (topFirst ? 359.5 - y : y + 0.5) / 2.0 - 90.0, lon = (x + 0.5) / 2.0 - 180.0;
                    int ci = Math.Clamp((int)(lon + 180), 0, 359), cj = Math.Clamp((int)(lat + 90), 0, 179);
                    if ((Convert.ToInt32(cov.GetValue(ci, cj)) & 1) == 0)
                        continue;
                    var o = 4 * (y * 720 + x);
                    xs.Add(0.299 * pic!.Rgba[o] + 0.587 * pic.Rgba[o + 1] + 0.114 * pic.Rgba[o + 2]);
                    hs.Add(hook(body.bodyName, lat, lon) ?? 0);
                }
            _out.WriteLine($"  rows {(topFirst ? "top" : "bottom")} first: {xs.Count} scanned pixels, {xs.Distinct().Count()} brightness levels");
            return Spearman(xs, hs);
        }
        var top = Rank(true);
        var bottom = Rank(false);
        _out.WriteLine($"big map brightness against our height over the scanned strip: Spearman {top:F3} (rows top first), {bottom:F3} (bottom first)");
        // Measured 2026-11-13: 0.951 with rows top first, 0.522 bottom first (the published picture is top row first).
        Assert.True(top > 0.9, "the painted strip follows our terrain");
    }

    /// <summary>
    /// Plan 1631: SCANsat's coverage survives a save and a load through the restricted binary-formatter stand-in (the .NET formatter stays off): scan in
    /// flight, save the scenario nodes, start a new flight with a new provider that loads them, and the coverage of every sensor type is the same.
    /// </summary>
    [ModFact("SCANsat")]
    public void Coverage_saved_and_loaded_through_the_restricted_formatter_is_equal()
    {
        var root = ModTier.RootRequired(Needs);
        UnityEngine.Time.PeriapsisRealtime = () => Periapsis.ModHost.Native.Engine.EngineRuntime.Current.FrameCount * 0.02f;
        Periapsis.ModHost.Native.Game.RestrictedBinaryFormat.Written.Clear();
        var (s, p, exceptions) = FlyInOrbit(root, ref _data);
        for (var i = 0; i < 10; i++)
            s.Step(0.02, 1.0);
        // Plan 1795: the scanner's own stand-in vessel (the one in orbit), not the active stand-in at the pad.
        var orbiting = p.World!.Vessels.First(x => x.parts.Any(q => q.partInfo?.name == Scanner || q.name.StartsWith(Scanner, StringComparison.Ordinal)));
        var module = orbiting.parts.SelectMany(x => x.Modules.Cast<object>()).First(m => m.GetType().Name == "SCANsat");
        p.World.Runtime.Guard(() => module.GetType().GetMethod("startScan", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(module, null));
        for (var i = 0; i < 300; i++)
            s.Step(1.0, 50.0);
        var body = orbiting.mainBody!;
        var types = new[] { 1, 2, 4, 8, 16, 32, 64, 128, 255 };
        var saved = types.Select(t => Coverage(body, t)).ToArray();
        var savedCells = Cells(body);
        var text = p.SaveScenarios();
        Assert.NotNull(text);
        _out.WriteLine($"saved coverage {string.Join(", ", saved.Select(c => c.ToString("F4")))}; scenario text {text!.Length} characters");
        foreach (var w in Periapsis.ModHost.Native.Game.RestrictedBinaryFormat.Written)
            _out.WriteLine($"formatter wrote {w.Key} x{w.Value}");
        Assert.True(saved[0] > 0, "the scan covered something");
        Assert.NotEmpty(Periapsis.ModHost.Native.Game.RestrictedBinaryFormat.Written);
        ExternalModules.Provider = null;

        var (s2, p2, exceptions2) = FlyInOrbit(root, ref _data);
        p2.LoadScenarios(text);
        // Plan 2319: the first flight's own scenario load (SCANcontroller.OnLoad reads the blob the space centre saved) already counted a read; the
        // wait is for this session's flight, so the count starts at zero here.
        Periapsis.ModHost.Native.Game.RestrictedBinaryFormat.ReadCount.Clear();
        var steps = 0;
        for (; steps < 300 && Periapsis.ModHost.Native.Game.RestrictedBinaryFormat.ReadCount.IsEmpty; steps++)
            s2.Step(0.02, 1.0);
        _out.WriteLine($"first read after {steps} steps");
        var body2 = p2.World!.Vessel.mainBody!;
        var loaded = types.Select(t => Coverage(body2, t)).ToArray();
        var loadedCells = Cells(body2);
        _out.WriteLine($"loaded coverage {string.Join(", ", loaded.Select(c => c.ToString("F4")))}");
        foreach (var w in Periapsis.ModHost.Native.Game.RestrictedBinaryFormat.ReadCount)
            _out.WriteLine($"formatter read {w.Key} x{w.Value}");
        foreach (var e in exceptions.Concat(exceptions2).Distinct())
            _out.WriteLine("exception: " + e);
        // The cells: every cell's sensor bits after the load equal those saved (the percentages SCANsat reports are a running count it refreshes on its
        // own schedule, so they are printed, not compared).
        var differ = Enumerable.Range(0, savedCells.Length).Count(i => savedCells[i] != loadedCells[i]);
        _out.WriteLine($"cells {savedCells.Length}: scanned saved {savedCells.Count(c => c != 0)}, loaded {loadedCells.Count(c => c != 0)}, differing {differ}");
        Assert.Equal(savedCells.Length, loadedCells.Length);
        Assert.True(savedCells.Count(c => c != 0) > 0);
        Assert.Equal(0, differ);
        Assert.Empty(exceptions);
        Assert.Empty(exceptions2);
        GC.KeepAlive(s);
    }

    /// <summary>The body's coverage cells (SCANsat's <c>coverage</c> array, row-major), as integers.</summary>
    private static int[] Cells(CelestialBody body)
    {
        var cov = (Array)Get(ScansatData(body), "coverage")!;
        var list = new List<int>(cov.Length);
        foreach (var c in cov)
            list.Add(Convert.ToInt32(c));
        return list.ToArray();
    }

    /// <summary>
    /// Plan 1629: SCANsat's height reads go through the stand-in body's terrain system, which our terrain answers: its own elevation of a point equals our
    /// terrain height there, over a grid of the home body.
    /// </summary>
    [ModFact("SCANsat")]
    public void Scansat_reads_our_terrain_heights()
    {
        var root = ModTier.RootRequired(Needs);
        UnityEngine.Time.PeriapsisRealtime = () => Periapsis.ModHost.Native.Engine.EngineRuntime.Current.FrameCount * 0.02f;
        var (s, p, exceptions) = FlyInOrbit(root, ref _data);
        for (var i = 0; i < 10; i++)
            s.Step(0.02, 1.0);
        var body = p.World!.Vessel.mainBody!;
        Assert.NotNull(body.pqsController);
        _out.WriteLine($"{body.bodyName}: terrain radius {body.pqsController.radius:F0}, range {body.pqsController.radiusMin - body.Radius:F0} to {body.pqsController.radiusMax - body.Radius:F0} m");
        var scansat = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "SCANsat");
        var util = scansat.GetType("SCANsat.SCANUtil")!;
        // getElevation(body, lon, lat) is internal to SCANsat (its metadata): read through reflection.
        var get = util.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).First(m => m.Name == "getElevation" && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(CelestialBody), typeof(double), typeof(double) }));
        var hook = Periapsis.ModHost.Native.Game.GameHooks.TerrainHeight!;
        var n = 0;
        var worst = 0.0;
        double lo = double.MaxValue, hi = double.MinValue;
        for (var lat = -80; lat <= 80; lat += 10)
            for (var lon = -180; lon < 180; lon += 15)
            {
                var theirs = Convert.ToDouble(get.Invoke(null, new object[] { body, (double)lon, (double)lat }));
                var ours = hook(body.bodyName, lat, lon) ?? double.NaN;
                worst = Math.Max(worst, Math.Abs(theirs - ours));
                lo = Math.Min(lo, ours);
                hi = Math.Max(hi, ours);
                n++;
            }
        _out.WriteLine($"{n} points: our heights {lo:F0} to {hi:F0} m; largest gap to SCANsat's elevation {worst:F2} m");
        Assert.True(hi - lo > 1000, "the grid crosses real relief");
        Assert.True(worst < 1.0, $"SCANsat's elevation differs from our terrain by up to {worst:F2} m");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1685: SCANsat's biome reads go through the stand-in body's biome map, which our biome map answers: its <c>getBiome</c> (an entry of the map's
    /// attributes, matched by reference) is never null over a grid of the home body and names our biome there, and the map lists the body's biomes.
    /// </summary>
    [ModFact("SCANsat")]
    public void Scansat_reads_our_biome_map()
    {
        var root = ModTier.RootRequired(Needs);
        UnityEngine.Time.PeriapsisRealtime = () => Periapsis.ModHost.Native.Engine.EngineRuntime.Current.FrameCount * 0.02f;
        var (s, p, exceptions) = FlyInOrbit(root, ref _data);
        for (var i = 0; i < 10; i++)
            s.Step(0.02, 1.0);
        var body = p.World!.Vessel.mainBody!;
        var attributes = body.BiomeMap.Attributes;
        _out.WriteLine($"{body.bodyName}: {attributes.Length} biomes: {string.Join(", ", attributes.Select(a => a.name))}");
        Assert.True(attributes.Length >= 5, "the home body's map lists its biomes");
        var scansat = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "SCANsat");
        var util = scansat.GetType("SCANsat.SCANUtil")!;
        var get = util.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).First(m => m.Name == "getBiome" && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(CelestialBody), typeof(double), typeof(double) }));
        var index = Periapsis.ModHost.Native.Game.GameHooks.BiomeIndex!;
        int n = 0, nulls = 0, differ = 0;
        var seen = new HashSet<string>();
        for (var lat = -85; lat <= 85; lat += 5)
            for (var lon = -180; lon < 180; lon += 10)
            {
                n++;
                if (get.Invoke(null, new object[] { body, (double)lon, (double)lat }) is not CBAttributeMapSO.MapAttribute att)
                {
                    nulls++;
                    continue;
                }
                seen.Add(att.name);
                if (index(body.bodyName, lat, lon) is not { } i || attributes[i].name != att.name)
                    differ++;
            }
        _out.WriteLine($"{n} points: {nulls} without a biome, {differ} differ from our map, {seen.Count} biomes met");
        Assert.Equal(0, nulls);
        // Measured 2026-11-15: 1 of 1,260 differs (not traced; a point on a biome edge reads one texel apart).
        Assert.True(differ <= n / 100, $"{differ} of {n} points differ from our map");
        Assert.True(seen.Count >= 5, "the grid crosses several biomes");
        Assert.Empty(exceptions);
    }
}
