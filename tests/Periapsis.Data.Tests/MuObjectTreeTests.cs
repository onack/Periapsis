// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Model;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 079: the object tree the loader builds. Two chunk sizes that docs/02 retracted (tag-8 renderer with
/// <c>N == 0</c>, §8.8.1; tag-2 trailer, §8.10) used to swallow the next chunk tag, and when that tag was the
/// tag-1 close marker (§8.9.1) every later sibling was attached under the unclosed object.
/// Synthetic bytes are written from docs/02's layout, not through the reader's own helpers; the corpus tests
/// early-return when no install is present.
/// </summary>
public class MuObjectTreeTests
{
    private readonly ITestOutputHelper _out;
    public MuObjectTreeTests(ITestOutputHelper o) => _out = o;

    // ── Synthetic ──────────────────────────────────────────────────────────

    [Fact]
    public void Zero_material_renderer_is_twelve_bytes_so_the_next_sibling_attaches_to_the_parent()
    {
        // docs/02 §8.8.1: tag 8, six header bytes, N == 0 -> a 2-byte tail, chunk size 12. The word after it
        // is tag 1 (§8.9.1), which closes A. This variant does not occur in the corpus (every v1-5 renderer has
        // N >= 1); the 35 renderers once read as N == 0 are all version 0, which has its own layout (next test).
        var bytes = BuildFile(w =>
        {
            w.Write(0u); // tag 0: child A
            WriteObjectHeader(w, "A");
            WriteTriangleMesh(w);
            w.Write(8u);
            w.Write(new byte[] { 1, 1, 0, 0, 0, 0 }); // flags (1,1), N = 0, three padding bytes
            w.Write(new byte[] { 0, 0 });             // the 2-byte tail
            w.Write(1u);                              // close A

            w.Write(0u); // tag 0: child B
            WriteObjectHeader(w, "B");
            w.Write(1u); // close B
        });

        var extract = MuMeshExtractor.Extract(bytes);

        Assert.Equal(0, extract.RecoveredObjectHeaders);
        var root = extract.RootObject!;
        Assert.Equal("root", root.Name);
        Assert.Equal(new[] { "A", "B" }, root.Children.Select(c => c.Name).ToArray());
        var a = root.Children[0];
        Assert.Empty(a.Children);
        Assert.Single(a.Meshes);
        Assert.Null(a.MaterialIndices);
        Assert.Empty(root.Children[1].Children);

        var walk = MuReader.Read(bytes);
        Assert.True(walk.ByteExact, walk.Error);
        Assert.Equal(3, walk.ObjectCount);
    }

    [Fact]
    public void Version0_renderer_is_a_count_then_indices_and_binds_its_material()
    {
        // docs/02 §8.8.1, version 0: tag 8, uint32 count, then count x uint32 material indices (12 bytes for
        // count 1). Read with the v1-5 layout the index was skipped as padding and the object fell back to
        // material 0 (plan 079 review: the clamp truss).
        var bytes = BuildFile(w =>
        {
            w.Write(0u); // tag 0: child A
            WriteObjectHeader(w, "A");
            WriteTriangleMesh(w);
            w.Write(8u);
            w.Write(1u);                              // count
            w.Write(1u);                              // material index 1
            w.Write(1u);                              // close A

            w.Write(0u); // tag 0: child B
            WriteObjectHeader(w, "B");
            w.Write(1u); // close B
        }, version: 0);

        var extract = MuMeshExtractor.Extract(bytes);

        Assert.Equal(0, extract.RecoveredObjectHeaders);
        var root = extract.RootObject!;
        Assert.Equal(new[] { "A", "B" }, root.Children.Select(c => c.Name).ToArray());
        Assert.Equal(new[] { 1 }, root.Children[0].MaterialIndices);
        Assert.Empty(root.Children[0].Children);
    }

    [Fact]
    public void Animation_trailer_is_one_byte_so_the_next_sibling_attaches_to_the_parent()
    {
        // docs/02 §8.10: after the default clip name the trailer is a single byte. The word after it is
        // tag 1, which closes A. A's renderer is N == 1 here so only the tag-2 size is under test.
        var bytes = BuildFile(w =>
        {
            w.Write(0u); // tag 0: child A
            WriteObjectHeader(w, "A");
            WriteTriangleMesh(w);
            w.Write(8u);
            w.Write(new byte[] { 1, 1, 1, 0, 0, 0 }); // flags (1,1), N = 1, three padding bytes
            w.Write(0u);                              // material index 0

            w.Write(2u);                              // tag 2: animation
            w.Write(1u);                              // clipCount
            w.Write("clip");                          // clip name
            for (var i = 0; i < 7; i++) w.Write(0u);  // clip metadata
            w.Write(1u);                              // curveCount
            w.Write("");                              // target path: this object
            w.Write("localPosition.x");               // property
            w.Write(0u); w.Write(8u); w.Write(8u);    // kind, pre/post extrapolation
            w.Write(1u);                              // keyCount
            w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0u); // one key
            w.Write("clip");                          // default clip name
            w.Write((byte)0);                         // the 1-byte trailer
            w.Write(1u);                              // close A

            w.Write(0u); // tag 0: child B
            WriteObjectHeader(w, "B");
            w.Write(1u); // close B
        });

        var extract = MuMeshExtractor.Extract(bytes);

        Assert.Equal(0, extract.RecoveredObjectHeaders);
        var root = extract.RootObject!;
        Assert.Equal(new[] { "A", "B" }, root.Children.Select(c => c.Name).ToArray());
        Assert.Empty(root.Children[0].Children);
        Assert.Empty(root.Children[1].Children);
        var anim = Assert.Single(extract.Animations);
        Assert.Equal("root/A", anim.OwnerPath);
        Assert.Equal("clip", anim.DefaultClipName);

        var walk = MuReader.Read(bytes);
        Assert.True(walk.ByteExact, walk.Error);
        Assert.Equal(3, walk.ObjectCount);
    }

    // ── Corpus ─────────────────────────────────────────────────────────────

    [Trait("Tier", "Install")]
    [InstallFact]
    public void No_stock_model_needs_the_naked_header_fallback()
    {
        var root = KspCorpus.InstallRootRequired;

        var files = Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories);
        var offenders = new List<string>();
        var failures = new List<string>();
        var total = 0;
        foreach (var f in files)
        {
            ModelExtract extract;
            try { extract = InstallCache.MuExtract(f); }
            catch (Exception ex) { failures.Add($"{Path.GetFileName(f)}: {ex.Message}"); continue; }

            total += extract.RecoveredObjectHeaders;
            if (extract.RecoveredObjectHeaders != 0)
                offenders.Add($"{f}: {extract.RecoveredObjectHeaders}");
        }

        _out.WriteLine($"{files.Length} .mu files, {files.Length - failures.Count} extracted, "
            + $"fallback recoveries total {total} in {offenders.Count} files");
        Assert.True(failures.Count == 0, "extract failures: " + string.Join("; ", failures.Take(20)));
        Assert.True(offenders.Count == 0,
            $"fallback fired in {offenders.Count} files, first 20: " + string.Join("; ", offenders.Take(20)));
        Assert.Equal(0, total);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void LaunchClamp_tree_follows_the_close_markers_binds_the_truss_and_releases_direct_children()
    {
        var model = ExtractStock("Squad", "Parts", "Utility", "launchClamp1", "model.mu");
        Assert.NotNull(model);

        var root = model.RootObject!;
        Assert.Equal("launchClamp1", root.Name);
        var owner = Assert.Single(root.Children);
        Assert.Equal("launchclamp", owner.Name);

        Assert.Equal(
            new[] { "base", "clamp", "hose", "hosebonebase", "hosebonemid", "obj_ground", "obj_girdercap" },
            owner.Children.Select(c => c.Name).ToArray());
        Assert.Empty(Child(owner, "base").Children);
        Assert.Equal(
            new[] { "obj_girder", "obj_girdercap_mesh" },
            Child(owner, "obj_girdercap").Children.Select(c => c.Name).ToArray());
        Assert.Equal(0, model.RecoveredObjectHeaders);

        // The truss material binds: version 0, two materials, the girder and cap meshes bind the cutout truss.
        var m = model;
        Assert.Equal(0u, m.Version);
        Assert.Equal(2, m.Materials.Count);
        Assert.Equal("truss", m.Materials[1].Name);
        Assert.Equal(MaterialFamily.Cutout, m.Materials[1].Family);

        var lc = Child(m.RootObject!, "launchclamp");
        Assert.Equal(new[] { 0 }, Child(lc, "base").MaterialIndices);
        Assert.Equal(new[] { 0 }, Child(lc, "clamp").MaterialIndices);
        Assert.Equal(new[] { 0 }, Child(Child(lc, "obj_ground"), "obj_ground_mesh").MaterialIndices);
        var cap = Child(lc, "obj_girdercap");
        Assert.Equal(new[] { 1 }, Child(Child(cap, "obj_girder"), "obj_girder_mesh").MaterialIndices);
        Assert.Equal(new[] { 1 }, Child(cap, "obj_girdercap_mesh").MaterialIndices);

        // The release clip targets direct children of its owner.
        const string ownerPath = "launchClamp1/launchclamp";
        var anim = model.Animations.Single(a => a.OwnerPath == ownerPath);
        var clip = anim.FindClip("launchclamp");
        Assert.True(clip != null,
            "clip 'launchclamp' not found; clips on the owner: " + string.Join(", ", anim.Clips.Select(c => c.Name)));

        var releaseOwner = model.RootObject!.Children.Single(c => c.Name == "launchclamp");
        var paths = clip!.Curves
            .Where(c => c.Kind == AnimationCurveKind.Transform)
            .Select(c => c.TargetPath)
            .Distinct()
            .ToArray();
        _out.WriteLine($"clip 'launchclamp' on {ownerPath}: transform target paths = [{string.Join(", ", paths)}]");

        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            Assert.DoesNotContain('/', path); // a direct child, not a deeper descendant
            Assert.Contains(releaseOwner.Children, c => c.Name == path);
        }
        Assert.Contains("clamp", paths);
        Assert.Contains("hosebonemid", paths);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_version0_render_mesh_binds_one_material_inside_its_table()
    {
        var root = KspCorpus.InstallRootRequired;
        var files = Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories);
        int v0Files = 0, renderers = 0, inside = 0;
        var outside = new List<string>();
        foreach (var f in files)
        {
            var m = InstallCache.MuExtract(f);
            if (m.Version != 0) continue;
            v0Files++;
            void Walk(ObjectNode n)
            {
                if (n.MaterialIndices is { } idx)
                {
                    renderers++;
                    if (idx.Count == 1 && idx[0] >= 0 && idx[0] < m.Materials.Count) inside++;
                    else outside.Add($"{Path.GetFileName(Path.GetDirectoryName(f))}/{n.Name} [{string.Join(",", idx)}] of {m.Materials.Count}");
                }
                foreach (var c in n.Children) Walk(c);
            }
            Walk(m.RootObject!);
        }
        _out.WriteLine($"version-0 files {v0Files}, renderers {renderers}, one index inside the table {inside}");
        foreach (var o in outside) _out.WriteLine("  outside: " + o);
        Assert.Equal(6, v0Files);
        // Plan 103: decouplerRadialHDM now parses whole (tag 6 box collider, docs/02 §8.9), so its `base` renderer
        // and its material table are read and every version-0 renderer lands inside its table.
        Assert.Equal(36, renderers);
        Assert.Equal(36, inside);
        Assert.Empty(outside);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Poodle_and_Puff_thrust_transforms_point_down()
    {
        var model = ExtractStock("Squad", "Parts", "Engine", "liquidEnginePoodle_v2", "LqdEnginePoodle_v2.mu");
        Assert.NotNull(model);

        var axes = ComposedZ(model.RootObject!, "thrustTransform");
        _out.WriteLine($"Poodle thrustTransform count {axes.Count}: " + string.Join("; ", axes.Select(Fmt)));
        Assert.NotEmpty(axes);
        foreach (var z in axes)
            AssertVector(0, -1, 0, z);

        // The Puff's thrust transform points down with a small cant.
        var puff = ExtractStock("Squad", "Parts", "Engine", "OMSEngine", "Puff_v2.mu");
        Assert.NotNull(puff);

        var puffAxes = ComposedZ(puff.RootObject!, "thrustTransform");
        _out.WriteLine($"Puff thrustTransform count {puffAxes.Count}: " + string.Join("; ", puffAxes.Select(Fmt)));
        Assert.NotEmpty(puffAxes);
        foreach (var z in puffAxes)
            AssertVector(0, -0.985, -0.174, z);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private ModelExtract? ExtractStock(params string[] relativeUnderGameData)
    {
        var root = KspCorpus.InstallRoot;
        if (root == null) { _out.WriteLine("no install"); return null; }
        var path = Path.Combine(new[] { root, "GameData" }.Concat(relativeUnderGameData).ToArray());
        return InstallCache.MuExtract(path);
    }

    private static ObjectNode Child(ObjectNode parent, string name) => parent.Children.Single(c => c.Name == name);

    /// <summary>
    /// Composed local +Z of every object named <paramref name="name"/>, rotations multiplied parent x local from
    /// the model root (docs/18 §10.6). Quaternions are xyzw, Hamilton product; scale is ignored.
    /// </summary>
    private static List<double[]> ComposedZ(ObjectNode root, string name)
    {
        var result = new List<double[]>();
        void Walk(ObjectNode node, double[] parentRotation)
        {
            var q = Mul(parentRotation, node.Rotation.Select(f => (double)f).ToArray());
            if (node.Name == name)
                result.Add(Rotate(q, new double[] { 0, 0, 1 }));
            foreach (var child in node.Children)
                Walk(child, q);
        }
        Walk(root, new double[] { 0, 0, 0, 1 });
        return result;
    }

    private static double[] Mul(double[] a, double[] b) => new[]
    {
        a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
        a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
        a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3],
        a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2],
    };

    private static double[] Rotate(double[] q, double[] v)
    {
        var conj = new[] { -q[0], -q[1], -q[2], q[3] };
        var r = Mul(Mul(q, new[] { v[0], v[1], v[2], 0.0 }), conj);
        return new[] { r[0], r[1], r[2] };
    }

    private static void AssertVector(double x, double y, double z, double[] actual)
    {
        const double eps = 1e-3;
        Assert.True(
            Math.Abs(actual[0] - x) < eps && Math.Abs(actual[1] - y) < eps && Math.Abs(actual[2] - z) < eps,
            $"expected ({x}, {y}, {z}) within {eps}, got {Fmt(actual)}");
    }

    private static string Fmt(double[] v) => $"({v[0]:0.####}, {v[1]:0.####}, {v[2]:0.####})";

    /// <summary>
    /// Plan 1472: the models of one part pack (the ReStock Cheetah) write the per-vertex int32 array of docs/02 section 8.11 (all -1) <b>inside</b> the mesh, between the vertex arrays and the
    /// index marker, instead of as a chunk after it. The reader stopped there ("unknown sub-tag 32") and the engine drew the placeholder cube. The array is skipped (vertexCount x 4 bytes).
    /// </summary>
    [Fact]
    public void A_per_vertex_int_array_inside_the_mesh_stream_is_skipped()
    {
        var bytes = BuildFile(w =>
        {
            w.Write(0u); // tag 0: child A
            WriteObjectHeader(w, "A");
            w.Write(7u);
            w.Write(13u);
            w.Write(3u); // vertices
            w.Write(1u); // submeshes
            w.Write(14u);
            foreach (var f in new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f })
                w.Write(f);
            w.Write(32u);                       // sub-tag 32: one int32 per vertex
            w.Write(-1); w.Write(-1); w.Write(-1);
            w.Write(19u);
            w.Write(3u);
            w.Write(0u); w.Write(1u); w.Write(2u);
            w.Write(1u); // close A
        });

        var extract = MuMeshExtractor.Extract(bytes);

        var mesh = Assert.Single(extract.RootObject!.Children[0].Meshes);
        Assert.Equal(3, mesh.VertexCount);
        Assert.Equal(new[] { 0, 1, 2 }, Assert.Single(mesh.Submeshes).Indices);
        var walk = MuReader.Read(bytes);
        Assert.True(walk.ByteExact, walk.Error);
    }

    private static byte[] BuildFile(Action<BinaryWriter> writeRootChunks, uint version = 5)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuReader.Magic);
            w.Write(version);     // format version
            w.Write("T");         // model name
            WriteObjectHeader(w, "root");
            writeRootChunks(w);
            w.Write(10u);         // file-level material table, empty
            w.Write(0u);
        }
        return ms.ToArray();
    }

    /// <summary>Object record start (docs/02 §4): name, identity transform, then tag 24 (§5.1).</summary>
    private static void WriteObjectHeader(BinaryWriter w, string name)
    {
        w.Write(name);
        w.Write(new[] { 0f, 0f, 0f });     // position
        w.Write(new[] { 0f, 0f, 0f, 1f }); // rotation xyzw
        w.Write(new[] { 1f, 1f, 1f });     // scale
        w.Write(24u);
        w.Write("Untagged");
        w.Write(0u);                       // layer
    }

    /// <summary>Tag 7 + one triangle (docs/02 §8.2): [13][vertexCount][submeshCount] [14] floats [19] indices.</summary>
    private static void WriteTriangleMesh(BinaryWriter w)
    {
        w.Write(7u);
        w.Write(13u);
        w.Write(3u); // vertices
        w.Write(1u); // submeshes
        w.Write(14u);
        foreach (var f in new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f })
            w.Write(f);
        w.Write(19u);
        w.Write(3u); // index count
        w.Write(0u); w.Write(1u); w.Write(2u);
    }
}

internal static class MuObjectTreeWriterExtensions
{
    public static void Write(this BinaryWriter w, float[] values)
    {
        foreach (var v in values)
            w.Write(v);
    }
}
