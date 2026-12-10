// Registers the island airfield's ground-mesh vertex heights (site frame, metres) against the
// island elevation decal's byte 1 (doc 14 SS7.14.6.1-2). Instrument only: prints fit parameters and
// correlations, never a decided rule. Reads shipped bytes via Periapsis.Data's clean-room readers.
//   dotnet run --project analysis-tools/decalfit -- <KSP_x64_Data-path> extent
//   dotnet run --project analysis-tools/decalfit -- <KSP_x64_Data-path> fit [noskirt]
using Periapsis.Data.Scene; using Periapsis.Data.Model;
if (args.Length < 2) { Console.Error.WriteLine("usage: decalfit <KSP_x64_Data> extent|fit [noskirt]"); return 1; }
var dir = args[0]; var mode = args[1];
if (mode == "collide") { CollideMode.Run(dir); return 0; }
if (mode == "points") { HeightsMode.Run(dir, args[2]); return 0; }
if (mode == "combine") { CombineMode.Run(dir, args[2], args.Length > 3 ? double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : 0, args.Contains("mirror")); return 0; } bool noSkirt = args.Contains("noskirt");
// Site selection (default: the island). "ksc" registers the space-centre decal instead.
bool ksc = args.Contains("ksc");
string siteName = ksc ? "KSC" : "IslandAirfield", decalName = ksc ? "ksc_decal_heightMap" : "island_runway_decal";
string meshFilter = args.FirstOrDefault(a => a.StartsWith("mesh="))?.Substring(5) ?? "_ground";
var full = Path.Combine(dir, "sharedassets9.assets");

var mem = SerializedFile.Parse(File.ReadAllBytes(full));
var decals = LaunchSiteDecalCatalog.ReadAll(mem);
foreach (var d in decals)
    Console.WriteLine($"decal {d.Map.Name} {d.Map.Width}x{d.Map.Height} +28={d.DiscRadiusMetres} +48={d.ScaleCandidate48} +64={d.ScaleCandidate64} +84={d.ScaleCandidate84}");
var dec = decals.First(d => d.Map.Name == decalName); int W = dec.Map.Width;

double Sample(int ch, double u, double v)
{
    int x = (int)Math.Floor(u), y = (int)Math.Floor(v);
    if (x < 0 || y < 0 || x >= W - 1 || y >= W - 1) return double.NaN;
    double fx = u - x, fy = v - y; double P(int a, int b) => dec.Map.Payload[2 * (b * W + a) + ch];
    return P(x, y) * (1 - fx) * (1 - fy) + P(x + 1, y) * fx * (1 - fy) + P(x, y + 1) * (1 - fx) * fy + P(x + 1, y + 1) * fx * fy;
}

// Ground-mesh vertices of IslandAirfield, composed into the site frame.
using var ws = new AssetWorkspace(dir); var sf = ws.OpenAndCache("sharedassets9.assets", full);
var ex = new FacilityModelExtractor(dir, full, sf, ws); var h = SceneHierarchy.Build(sf);
var pts = new List<(double x, double y, double z)>();
var meshTally = new Dictionary<string, (int n, double lo, double hi)>();
void Walk(ObjectNode n, Quaterniond pr, Vec3d pp, Vec3d ps)
{
    var q = new Quaterniond(n.Rotation[0], n.Rotation[1], n.Rotation[2], n.Rotation[3]);
    var wp = pp + pr.ApplyScaled(ps, new Vec3d(n.Position[0], n.Position[1], n.Position[2]));
    var wr = pr * q; var s2 = ps * new Vec3d(n.Scale[0], n.Scale[1], n.Scale[2]);
    foreach (var m in n.Meshes)
        for (int i = 0; i < m.VertexCount; i++)
        {
            var v = wp + wr.ApplyScaled(s2, new Vec3d(m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2]));
            var t0 = meshTally.TryGetValue(n.Name, out var tt) ? tt : (n: 0, lo: double.MaxValue, hi: double.MinValue);
            meshTally[n.Name] = (t0.n + 1, Math.Min(t0.lo, v.Y), Math.Max(t0.hi, v.Y));
            if (System.Text.RegularExpressions.Regex.IsMatch(n.Name, meshFilter)) pts.Add((v.X, v.Y, v.Z));
        }
    foreach (var c in n.Children) Walk(c, wr, wp, s2);
}
if (mode == "prefabs")
{
    // Every tier prefab root (name ends in "Level<N>"), with its meshes' vertex counts and height ranges.
    foreach (var go in h.FindGameObjectsByName(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"Level[0-9]$")))
    {
        meshTally.Clear();
        var root = ex.Extract(go.PathId).RootNode;
        if (root == null) continue;
        Walk(root, Quaterniond.Identity, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
        Console.WriteLine($"{root.Name} (pathId {go.PathId}):");
        foreach (var kv in meshTally.Where(k => System.Text.RegularExpressions.Regex.IsMatch(k.Key, meshFilter))
                     .OrderByDescending(k => k.Value.n).Take(6))
            Console.WriteLine($"    {kv.Key,-48} verts {kv.Value.n,7}  y {kv.Value.lo,9:F2}..{kv.Value.hi,9:F2}");
    }
    return 0;
}
if (ksc)
{
    // Space centre (doc 17 SS5.3): each facility node's top-tier prefab, composed at the node's
    // m_LocalPosition / m_LocalRotation. The prefab root's own residual transform is excluded, as in
    // 17 SS7.1, by walking its children from the facility frame. Facility y (24.8) is kept, so heights are
    // in the space-centre frame's datum.
    var facilities = new (string prefab, double x, double y, double z, bool rot90)[]
    {
        ("LaunchPadLevel4", 450, 24.8, 0, true), ("CrawlerwayLevel4", 100, 24.8, 0, false),
        ("VABLevel4", -200, 24.8, 0, false), ("MissionControlLevel3", -150.3268, 24.8, 230.1203, false),
        ("RunwayLevel2", -150, 24.8, 490.75, false), ("SPHLevel3", -350, 24.8, 259.81, false),
        ("RnDLevel4", -450, 24.8, -202.07, false), ("AstronautComplexLevel3", -500, 24.8, 57.74001, false),
        ("AdminLevel3", -639.3989, 24.8, 57.90413, false), ("TrackingStationLevel3", -50, 24.65583, -317.54, false),
    };
    foreach (var f in facilities)
    {
        var gos = h.FindGameObjectsByName(n => n == f.prefab).ToList();
        var root = gos.Count == 0 ? null : ex.Extract(gos[0].PathId).RootNode;
        if (root == null) { Console.WriteLine($"  {f.prefab}: not found"); continue; }
        var q = f.rot90 ? new Quaterniond(0, 0.70710678, 0, 0.70710678) : Quaterniond.Identity;
        int before = pts.Count;
        foreach (var c in root.Children) Walk(c, q, new Vec3d(f.x, f.y, f.z), new Vec3d(1, 1, 1));
        Console.WriteLine($"  {f.prefab}: {pts.Count - before} vertices matching mesh filter");
    }
}
else
    Walk(ex.Extract(h.FindGameObjectsByName(n => n == siteName).First().PathId).RootNode!,
         Quaterniond.Identity, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
Console.WriteLine($"ground vertices {pts.Count}; y histogram (10 m bins): " +
    string.Join(" ", pts.GroupBy(p => (int)Math.Floor(p.y / 10) * 10).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
if (mode == "list")
{
    foreach (var kv in meshTally.OrderByDescending(k => k.Value.hi - k.Value.lo))
        Console.WriteLine($"  {kv.Key,-48} verts {kv.Value.n,7}  y {kv.Value.lo,9:F2}..{kv.Value.hi,9:F2}");
    return 0;
}
if (noSkirt) pts = pts.Where(p => p.y >= 0).ToList();
Console.WriteLine($"using {pts.Count} vertices, y {pts.Min(p => p.y):F2}..{pts.Max(p => p.y):F2}");

if (mode == "extent")
{
    var tp = pts.Where(p => p.y >= 17.0).ToList();
    double bx = tp.Average(p => p.x), bz = tp.Average(p => p.z), sxx = 0, szz = 0, sxz = 0;
    foreach (var p in tp) { sxx += (p.x - bx) * (p.x - bx); szz += (p.z - bz) * (p.z - bz); sxz += (p.x - bx) * (p.z - bz); }
    Console.WriteLine($"flat top y>=17: n={tp.Count} x[{tp.Min(p => p.x):F0},{tp.Max(p => p.x):F0}] z[{tp.Min(p => p.z):F0},{tp.Max(p => p.z):F0}] " +
        $"centroid=({bx:F0},{bz:F0}) principal axis {0.5 * Math.Atan2(2 * sxz, sxx - szz) * 180 / Math.PI:F1} deg from +x");
    return 0;
}

if (mode == "contain")
{
    // Footprint containment (space centre): for each rotation and mirror, the best fraction of facility
    // ground vertices that land where byte 1 >= 250 (the saturated plateau, SS7.14.6.1), over scale and
    // offset. A rotation band that alone reaches ~100 % constrains orientation without any height rule.
    var P = pts.Where((p, i) => i % Math.Max(1, pts.Count / 300) == 0).ToArray();
    var mpps = args.FirstOrDefault(a => a.StartsWith("mpp="))?.Substring(4).Split(",").Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()
               ?? new[] { 7.0, 8.0, 9.0 };
    var rows = new (double frac, double mpp, int du, int dv)[2, 360];
    Parallel.For(0, 720, k =>
    {
        int mir = k / 360, deg = k % 360; double c = Math.Cos(deg * Math.PI / 180), s = Math.Sin(deg * Math.PI / 180);
        var bestRow = (frac: -1.0, mpp: 0.0, du: 0, dv: 0);
        foreach (var mpp in mpps)
            for (int du = -440; du <= 440; du += 8)
                for (int dv = -440; dv <= 440; dv += 8)
                {
                    int inside = 0;
                    foreach (var p in P)
                    {
                        double X = mir == 1 ? -p.x : p.x;
                        double u = W / 2 + du + (c * X - s * p.z) / mpp, v = W / 2 + dv + (s * X + c * p.z) / mpp;
                        var val = Sample(1, u, v);
                        if (!double.IsNaN(val) && val >= 250) inside++;
                    }
                    double fr = (double)inside / P.Length;
                    if (fr > bestRow.frac) bestRow = (fr, mpp, du, dv);
                }
        rows[mir, deg] = bestRow;
    });
    for (int mir = 0; mir < 2; mir++)
    {
        int nFull = 0;
        var line = new System.Text.StringBuilder();
        for (int deg = 0; deg < 360; deg++)
        {
            if (rows[mir, deg].frac >= 0.999) nFull++;
            if (deg % 5 == 0) line.Append($"{deg}:{rows[mir, deg].frac:F2} ");
        }
        Console.WriteLine($"mirror={mir}: rotations reaching 100% containment: {nFull} of 360 (m/px {string.Join(",", mpps)})");
        Console.WriteLine("  " + line);
        var fullDegs = Enumerable.Range(0, 360).Where(d => rows[mir, d].frac >= 0.999).ToList();
        if (fullDegs.Count > 0) Console.WriteLine("  full at: " + string.Join(",", fullDegs));
    }
    return 0;
}

// Pearson r between vertex height and bilinear byte `ch`, plus the least-squares line y = a + b*byte.
(double r, double a, double b) Score(double th, int mir, double mpp, double du, double dv, int ch, (double x, double y, double z)[] P)
{
    double c = Math.Cos(th), s = Math.Sin(th); int n = 0; double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
    foreach (var p in P)
    {
        double X = mir == 1 ? -p.x : p.x;
        double val = Sample(ch, W / 2 + du + (c * X - s * p.z) / mpp, W / 2 + dv + (s * X + c * p.z) / mpp);
        if (double.IsNaN(val)) continue;
        n++; sx += val; sy += p.y; sxx += val * val; syy += p.y * p.y; sxy += val * p.y;
    }
    if (n < P.Length * 0.8) return (-2, 0, 0);
    double cov = sxy / n - sx / n * sy / n, vx = sxx / n - sx * sx / n / n, vy = syy / n - sy * sy / n / n;
    if (vx < 1e-9) return (-2, 0, 0);
    double bb = cov / vx; return (cov / Math.Sqrt(vx * vy), sy / n - bb * sx / n, bb);
}

var sample = pts.Where((p, i) => i % (ksc ? Math.Max(1, pts.Count / 600) : 4) == 0).ToArray();
var coarse = new System.Collections.Concurrent.ConcurrentBag<(double r, int th, int mir, double mpp, int du, int dv)>();
int span = ksc ? 440 : 40, stepPx = ksc ? 8 : 2, stepDeg = ksc ? 4 : 3;
double mppLo = ksc ? 4 : 4, mppHi = ksc ? 16 : 16, mppStep = ksc ? 1 : 0.5;
Parallel.For(0, 360 / stepDeg, k =>
{
    int deg = k * stepDeg;
    foreach (int mir in new[] { 0, 1 })
        for (double mpp = mppLo; mpp <= mppHi; mpp += mppStep)
            for (int du = -span; du <= span; du += stepPx)
                for (int dv = -span; dv <= span; dv += stepPx)
                {
                    var sc = Score(deg * Math.PI / 180, mir, mpp, du, dv, 1, sample);
                    if (sc.r > 0.3) coarse.Add((sc.r, deg, mir, mpp, du, dv));
                }
});
foreach (var b in coarse.OrderByDescending(b => b.r).Take(8))
    Console.WriteLine($"coarse r={b.r:F4} th={b.th} mirror={b.mir} m/px={b.mpp} du={b.du} dv={b.dv}");
var t = coarse.OrderByDescending(b => b.r).First(); var best = (r: -2.0, th: 0.0, mpp: 0.0, du: 0.0, dv: 0.0);
double fr = ksc ? stepPx : 2, fs = ksc ? 0.5 : 0.25;
for (double th = t.th - stepDeg; th <= t.th + stepDeg; th += 0.25)
    for (double mpp = t.mpp - mppStep; mpp <= t.mpp + mppStep; mpp += 0.05)
        for (double du = t.du - fr; du <= t.du + fr; du += fs)
            for (double dv = t.dv - fr; dv <= t.dv + fr; dv += fs)
            {
                var sc = Score(th * Math.PI / 180, t.mir, mpp, du, dv, 1, sample);
                if (sc.r > best.r) best = (sc.r, th, mpp, du, dv);
            }
var all = pts.ToArray();
var f1 = Score(best.th * Math.PI / 180, t.mir, best.mpp, best.du, best.dv, 1, all);
var f0 = Score(best.th * Math.PI / 180, t.mir, best.mpp, best.du, best.dv, 0, all);
Console.WriteLine($"fine mirror={t.mir} th={best.th} m/px={best.mpp:F3} du={best.du} dv={best.dv} r(byte1, all {all.Length})={f1.r:F4} " +
    $"y = {f1.a:F2} + {f1.b:F4}*byte1; r(byte0)={f0.r:F4}");
return 0;
