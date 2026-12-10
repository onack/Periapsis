// Pad and runway collision surface (Periapsis request REQ-2026-12-10, plan 2266). Instrument only.
// Part 1: every MeshCollider (classId 64) in sharedassets9: does its m_Mesh equal the m_Mesh of the
//         MeshFilter (33) on the same GameObject? Denominator printed.
// Part 2: per pad/runway tier prefab, every collider node (mesh or primitive) with its bounds in the prefab
//         frame, and the collision surface height sampled on a 1 m grid around each spawn marker.
//   dotnet run --project analysis-tools/decalfit -- <KSP_x64_Data> collide
using Periapsis.Data.Scene; using Periapsis.Data.Model;
using System.Text.RegularExpressions;

static class CollideMode
{
    public static void Run(string dir)
    {
        var full = Path.Combine(dir, "sharedassets9.assets");
        using var sf0 = SerializedFile.Open(full);
        var filterMesh = new Dictionary<long, (int, long)>();
        foreach (var (o, _) in sf0.EnumerateByClassId(33))
        {
            var b = sf0.ReadObjectBytes(o);
            filterMesh[BitConverter.ToInt64(b, 4)] = (BitConverter.ToInt32(b, 12), BitConverter.ToInt64(b, 16));
        }
        var tally = new SortedDictionary<string, int>();
        var sizes = new SortedDictionary<uint, int>();
        foreach (var (o, _) in sf0.EnumerateByClassId(64))
        {
            var b = sf0.ReadObjectBytes(o); sizes[o.ByteSize] = sizes.GetValueOrDefault(o.ByteSize) + 1;
            long go = BitConverter.ToInt64(b, 4);
            var m = (BitConverter.ToInt32(b, b.Length - 12), BitConverter.ToInt64(b, b.Length - 8));
            string k = !filterMesh.TryGetValue(go, out var fm) ? "no MeshFilter on GO" : fm == m ? "same mesh as MeshFilter" : m.Item2 == 0 ? "collider mesh null" : "DIFFERENT mesh";
            tally[k] = tally.GetValueOrDefault(k) + 1;
        }
        Console.WriteLine($"MeshCollider byteSizes: {string.Join(", ", sizes.Select(s => $"{s.Key}x{s.Value}"))}");
        foreach (var kv in tally) Console.WriteLine($"  {kv.Key}: {kv.Value} of {tally.Values.Sum()}");

        using var ws = new AssetWorkspace(dir); var sf = ws.OpenAndCache("sharedassets9.assets", full);
        var ex = new FacilityModelExtractor(dir, full, sf, ws); var h = SceneHierarchy.Build(sf);
        foreach (var go in h.FindGameObjectsByName(n => Regex.IsMatch(n, @"^(LaunchPad|Runway)Level[0-9]$")))
        {
            var root = ex.Extract(go.PathId).RootNode; if (root == null) continue;
            var tris = new List<(Vec3d a, Vec3d b, Vec3d c, string who)>();
            var spawns = new List<(string, Vec3d)>();
            Console.WriteLine($"\n{root.Name}:");
            void Walk(ObjectNode n, Quaterniond pr, Vec3d pp, Vec3d ps)
            {
                var q = new Quaterniond(n.Rotation[0], n.Rotation[1], n.Rotation[2], n.Rotation[3]);
                var wp = pp + pr.ApplyScaled(ps, new Vec3d(n.Position[0], n.Position[1], n.Position[2]));
                var wr = pr * q; var s2 = ps * new Vec3d(n.Scale[0], n.Scale[1], n.Scale[2]);
                Vec3d W(double x, double y, double z) => wp + wr.ApplyScaled(s2, new Vec3d(x, y, z));
                if (Regex.IsMatch(n.Name, "spawn", RegexOptions.IgnoreCase) && n.Meshes.Count == 0) spawns.Add((n.Name, wp));
                bool meshCol = n.HasMeshCollider || n.Meshes.Any(m => m.IsCollision);
                if (meshCol && n.IsActive)
                    foreach (var m in n.Meshes)
                    {
                        var P = Enumerable.Range(0, m.VertexCount).Select(i => W(m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2])).ToArray();
                        foreach (var sm in m.Submeshes) for (int i = 0; i + 2 < sm.Indices.Length; i += 3) tris.Add((P[sm.Indices[i]], P[sm.Indices[i + 1]], P[sm.Indices[i + 2]], n.Name));
                        Console.WriteLine($"  mesh  {n.Name,-44} verts {m.VertexCount,6} tris {m.IndexCount / 3,6}  x {P.Min(p => p.X),8:F1}..{P.Max(p => p.X),8:F1}  y {P.Min(p => p.Y),6:F2}..{P.Max(p => p.Y),6:F2}  z {P.Min(p => p.Z),8:F1}..{P.Max(p => p.Z),8:F1}{(n.Meshes.Any(x => x.IsCollision) ? " [collider-only]" : "")}");
                    }
                if (n.BoxCollider is { } bx && n.IsActive)
                {
                    var c = W(bx.CenterX, bx.CenterY, bx.CenterZ);
                    Console.WriteLine($"  box   {n.Name,-44} size ({bx.SizeX:F1},{bx.SizeY:F1},{bx.SizeZ:F1})x scale ({s2.X:F2},{s2.Y:F2},{s2.Z:F2}) centre ({c.X:F1},{c.Y:F2},{c.Z:F1}) {bx.Common}");
                }
                foreach (var ch in n.Children) Walk(ch, wr, wp, s2);
            }
            Walk(root, Quaterniond.Identity, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
            foreach (var (name, s) in spawns)
            {
                Console.WriteLine($"  spawn {name} at ({s.X:F2},{s.Y:F3},{s.Z:F2})");
                foreach (int R in new[] { 3, 6, 10, 20 })
                {
                    var hs = new List<double>(); var who = new Dictionary<string, int>(); int miss = 0;
                    for (int dx = -R; dx <= R; dx++) for (int dz = -R; dz <= R; dz++)
                    {
                        if (dx * dx + dz * dz > R * R) continue;
                        double x = s.X + dx, z = s.Z + dz, best = double.NegativeInfinity; string bw = "";
                        foreach (var t in tris)
                            if (HeightAt(t.a, t.b, t.c, x, z) is double y && y > best && y < s.Y + 30) { best = y; bw = t.who; }
                        if (double.IsNegativeInfinity(best)) { miss++; continue; }
                        hs.Add(best - s.Y); who[bw] = who.GetValueOrDefault(bw) + 1;
                    }
                    hs.Sort();
                    Console.WriteLine($"    r<={R,2} m: {hs.Count + miss} points, {miss} with no collider; top surface minus spawn y: min {hs.First():F3} median {hs[hs.Count / 2]:F3} max {hs.Last():F3}; within 5 cm of median {hs.Count(v => Math.Abs(v - hs[hs.Count / 2]) < 0.05)}; by node {string.Join(", ", who.Select(k => $"{k.Key}:{k.Value}"))}");
                }
            }
        }
    }

    static double? HeightAt(Vec3d a, Vec3d b, Vec3d c, double x, double z)
    {
        double d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
        if (Math.Abs(d) < 1e-12) return null;
        double l1 = ((b.Z - c.Z) * (x - c.X) + (c.X - b.X) * (z - c.Z)) / d;
        double l2 = ((c.Z - a.Z) * (x - c.X) + (a.X - c.X) * (z - c.Z)) / d, l3 = 1 - l1 - l2;
        if (l1 < -1e-9 || l2 < -1e-9 || l3 < -1e-9) return null;
        return l1 * a.Y + l2 * b.Y + l3 * c.Y;
    }
}
