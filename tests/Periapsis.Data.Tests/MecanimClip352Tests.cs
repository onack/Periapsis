// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Scene;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 352: the non-legacy clip reader. Hand-built bytes (no install) check the layout, the cubic and the CRC-32; install-backed tests check the numbers of docs/30 sections 5.4 and 5.5:
/// 167 non-legacy clips, the curve count equal to the delta array and the binding widths, each curve's first and last value equal to the clip's own delta, and 127 of the 132 clips of the
/// player file bound by path hash to an Animator's hierarchy.
/// </summary>
public class MecanimClip352Tests
{
    private readonly ITestOutputHelper _out;

    public MecanimClip352Tests(ITestOutputHelper o) => _out = o;

    private static void String(BinaryWriter w, string s)
    {
        w.Write(s.Length);
        w.Write(Encoding.ASCII.GetBytes(s));
        while (w.BaseStream.Position % 4 != 0)
            w.Write((byte)0);
    }

    /// <summary>Hand-built non-legacy clip: one transform binding (position of node "a/b") of three constants, one streamed cubic curve per rotation component is not used; position x streamed, y dense, z constant.</summary>
    private static byte[] BuildClip(bool legacy = false)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        String(w, "test_clip");
        w.Write((byte)(legacy ? 1 : 0));
        w.Write((byte)0);
        w.Write((byte)0);
        while (ms.Position % 4 != 0)
            w.Write((byte)0);
        for (var i = 0; i < 7; i++)
            w.Write(0); // rotation, compressed rotation, euler, position, scale, float, pptr curves
        w.Write(24f);
        w.Write(0); // wrap
        for (var i = 0; i < 6; i++)
            w.Write(0f); // bounds
        var sizePosition = ms.Position;
        w.Write(0u);
        var start = ms.Position;
        for (var i = 0; i < 68; i++)
            w.Write((byte)0); // root xform, look-at position and weight
        w.Write(0); // goals
        for (var hand = 0; hand < 2; hand++)
        {
            for (var i = 0; i < 40; i++)
                w.Write((byte)0);
            w.Write(0);
            for (var i = 0; i < 16; i++)
                w.Write((byte)0);
        }
        w.Write(0); // DoF
        w.Write(0); // TDoF
        for (var i = 0; i < 172; i++)
            w.Write((byte)0);
        // Streamed: x(t) = 1 + 2 dt + 3 dt^2 + 4 dt^3 from t = 0 to 1; sentinel frames either side.
        var words = new List<uint>();
        void Frame(float t, params (uint Curve, float K0, float K1, float K2, float K3)[] keys)
        {
            words.Add((uint)BitConverter.SingleToInt32Bits(t));
            words.Add((uint)keys.Length);
            foreach (var k in keys)
            {
                words.Add(k.Curve);
                foreach (var f in new[] { k.K0, k.K1, k.K2, k.K3 })
                    words.Add((uint)BitConverter.SingleToInt32Bits(f));
            }
        }
        Frame(-float.MaxValue, (0, 0, 0, 0, 1f));
        Frame(0f, (0, 4f, 3f, 2f, 1f));
        Frame(1f, (0, 0, 0, 0, 10f));
        Frame(float.PositiveInfinity, (0, 0, 0, 0, 10f));
        w.Write(words.Count);
        foreach (var word in words)
            w.Write(word);
        w.Write(1u); // streamed curves
        w.Write(3); // dense frames
        w.Write(1u); // dense curves
        w.Write(2f); // dense rate
        w.Write(0f);
        w.Write(3);
        w.Write(0f);
        w.Write(2f);
        w.Write(4f);
        w.Write(1); // constants
        w.Write(7f);
        w.Write(0f); // start
        w.Write(1f); // stop
        for (var i = 0; i < 4; i++)
            w.Write(0f);
        w.Write(0); // index array
        w.Write(3); // delta
        w.Write(1f); w.Write(10f);
        w.Write(0f); w.Write(4f);
        w.Write(7f); w.Write(7f);
        w.Write(0); // reference pose
        w.Write((byte)0);
        w.Write((byte)1); // loop time
        w.Write((byte)0);
        for (var i = 0; i < 8; i++)
            w.Write((byte)0);
        while (ms.Position % 4 != 0)
            w.Write((byte)0);
        var end = ms.Position;
        w.Write(1); // one binding
        w.Write(PathHash.Crc32("a/b"));
        w.Write(1u); // position
        w.Write(new byte[12]);
        w.Write(4);
        w.Write(new byte[4]);
        w.Write(0); // pptr mapping
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write((short)0);
        w.Write(0); // events
        var back = ms.Position;
        ms.Position = sizePosition;
        w.Write((uint)(end - start));
        ms.Position = back;
        return ms.ToArray();
    }

    [Fact]
    public void A_hand_built_clip_reads_its_blocks_and_bindings_and_the_path_hash_is_the_standard_crc32()
    {
        Assert.Equal(0xCBF43926u, PathHash.Crc32("123456789"));
        Assert.Equal(0u, PathHash.Crc32(""));
        var clip = FigureClipParser.ParseNonLegacy(BuildClip());
        Assert.NotNull(clip);
        Assert.Equal("test_clip", clip!.Name);
        Assert.True(clip.LoopTime);
        Assert.Equal(1f, clip.Length, 1e-6);
        Assert.Equal(1, clip.StreamedCurves);
        Assert.Equal(1, clip.DenseCurves);
        Assert.Equal(3, clip.CurveCount);
        Assert.Equal(3, clip.BindingWidth);
        var b = Assert.Single(clip.Bindings);
        Assert.Equal(PathHash.Crc32("a/b"), b.PathHash);
        Assert.True(b.IsTransform);
        // Streamed cubic: 1 + 2 dt + 3 dt^2 + 4 dt^3 at dt = 0.5.
        Assert.Equal(1f + 2f * 0.5f + 3f * 0.25f + 4f * 0.125f, clip.Evaluate(0, 0.5f), 1e-5);
        Assert.Equal(1f, clip.Evaluate(0, 0f), 1e-6);
        Assert.Equal(10f, clip.Evaluate(0, 1f), 1e-6);
        // Dense: 0, 2, 4 at 2 per second.
        Assert.Equal(0f, clip.Evaluate(1, 0f), 1e-6);
        Assert.Equal(2f, clip.Evaluate(1, 0.5f), 1e-6);
        Assert.Equal(3f, clip.Evaluate(1, 0.75f), 1e-6);
        Assert.Equal(7f, clip.Evaluate(2, 0.3f), 1e-6);
        // The oracle: first and last values equal the stored delta.
        for (var c = 0; c < clip.CurveCount; c++)
        {
            Assert.Equal(clip.ValueDelta[c].Start, clip.Evaluate(c, clip.StartTime), 1e-5);
            Assert.Equal(clip.ValueDelta[c].Stop, clip.Evaluate(c, clip.StopTime), 1e-5);
        }
    }

    [Fact]
    public void A_legacy_clip_or_bytes_that_do_not_fit_read_as_null()
    {
        Assert.Null(FigureClipParser.ParseNonLegacy(BuildClip(legacy: true)));
        var padded = BuildClip().Concat(new byte[] { 0, 0, 0, 0 }).ToArray();
        Assert.Null(FigureClipParser.ParseNonLegacy(padded));
        Assert.Null(FigureClipParser.ParseNonLegacy(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void Binding_a_clip_to_a_figure_reproduces_the_cubic_and_ignores_unresolved_hashes()
    {
        var clip = FigureClipParser.ParseNonLegacy(BuildClip())!;
        var figure = clip.ToFigureClip(new[] { "", "a", "a/b" });
        var curve = Assert.Single(figure.Curves);
        Assert.Equal("a/b", curve.Path);
        Assert.Equal(FigureCurveKind.Position, curve.Kind);
        Assert.Equal(1f, figure.Length, 1e-6);
        Assert.True(figure.LoopFlag);
        var v = new float[3];
        foreach (var t in new[] { 0f, 0.1f, 0.37f, 0.5f, 0.9f, 1f })
        {
            curve.Evaluate(t, v);
            Assert.Equal(clip.Evaluate(0, t), v[0], 2e-3);
            Assert.Equal(clip.Evaluate(1, t), v[1], 2e-3);
            Assert.Equal(7f, v[2], 1e-6);
        }
        // A path the figure does not have: the curve is dropped.
        Assert.Empty(clip.ToFigureClip(new[] { "", "a" }).Curves);
    }

    // ---- install-backed, docs/30 sections 5.4 and 5.5 ------------------------------------------------------------------

    private static IEnumerable<string> PlayerFiles(string data) =>
        Directory.GetFiles(data, "sharedassets*.assets").OrderBy(f => f, StringComparer.Ordinal);

    [Trait("Tier", "Install")]
    [InstallFact]
    public void All_167_non_legacy_clips_parse_and_their_first_and_last_values_match_the_stored_deltas()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        int total = 0, legacy = 0, nonLegacy = 0, widthOk = 0, countOk = 0, valuesOk = 0;
        long curves = 0, curveFail = 0;
        var worst = 0.0;
        foreach (var path in PlayerFiles(data))
        {
            using var file = SerializedFile.Open(path);
            foreach (var (obj, _) in file.EnumerateByClassId(FigureClipParser.AnimationClipClassId))
            {
                total++;
                var bytes = file.ReadObjectBytes(obj);
                var clip = FigureClipParser.ParseNonLegacy(bytes);
                if (clip is null)
                {
                    Assert.NotNull(FigureClipParser.ParseClip(bytes));
                    legacy++;
                    continue;
                }
                nonLegacy++;
                if (clip.StreamedCurves + clip.DenseCurves + clip.Constants.Length == clip.ValueDelta.Length)
                    countOk++;
                if (clip.BindingWidth == clip.CurveCount)
                    widthOk++;
                var ok = true;
                for (var c = 0; c < clip.CurveCount; c++)
                {
                    curves++;
                    var first = clip.Evaluate(c, clip.StartTime);
                    var last = clip.Evaluate(c, clip.StopTime);
                    var df = Math.Abs(first - clip.ValueDelta[c].Start) / Math.Max(1.0, Math.Abs(clip.ValueDelta[c].Start));
                    var dl = Math.Abs(last - clip.ValueDelta[c].Stop) / Math.Max(1.0, Math.Abs(clip.ValueDelta[c].Stop));
                    worst = Math.Max(worst, Math.Max(df, dl));
                    if (df > 1e-3 || dl > 1e-3)
                    {
                        curveFail++;
                        ok = false;
                    }
                }
                if (ok)
                    valuesOk++;
                else
                    _out.WriteLine($"first/last mismatch: {clip.Name}");
            }
        }
        _out.WriteLine($"clips {total}: legacy {legacy}, non-legacy {nonLegacy}; S+D+K = delta count {countOk}; binding widths = curve count {widthOk}; first and last values match on {valuesOk} clips ({curves} curves, {curveFail} failing, worst relative {worst:0.#####e+0})");
        Assert.Equal(474, total);
        Assert.Equal(307, legacy);
        Assert.Equal(167, nonLegacy);
        Assert.Equal(167, countOk);
        Assert.Equal(167, widthOk);
        Assert.Equal(167, valuesOk);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Of_the_132_non_legacy_clips_127_bind_to_an_animator_hierarchy()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        using var file = SerializedFile.Open(Path.Combine(data, CrewFigureReader.FileName));
        var hierarchy = SceneHierarchy.Build(file);
        var transformOfGo = new Dictionary<long, long>();
        foreach (var (id, t) in hierarchy.TransformsByPathId)
            transformOfGo[t.GameObject.PathId] = id;

        // Every Animator's hierarchy as a set of path hashes (the Animator's own node is the empty path).
        var animators = new List<HashSet<uint>>();
        foreach (var (obj, _) in file.EnumerateByClassId(95))
        {
            var bytes = file.ReadObjectBytes(obj);
            var go = BitConverter.ToInt64(bytes, 4);
            if (!transformOfGo.TryGetValue(go, out var root))
                continue;
            var set = new HashSet<uint>();
            void Walk(long id, string path)
            {
                set.Add(PathHash.Crc32(path));
                if (!hierarchy.TransformsByPathId.TryGetValue(id, out var t))
                    return;
                foreach (var (fileId, childId) in t.Children)
                {
                    if (fileId != 0 || !hierarchy.TransformsByPathId.TryGetValue(childId, out var child)
                        || !hierarchy.GameObjectsByPathId.TryGetValue(child.GameObject.PathId, out var childGo))
                        continue;
                    Walk(childId, path.Length == 0 ? childGo.Name : path + "/" + childGo.Name);
                }
            }
            Walk(root, "");
            animators.Add(set);
        }

        int clips = 0, bound = 0;
        long transformBindings = 0;
        foreach (var (obj, _) in file.EnumerateByClassId(FigureClipParser.AnimationClipClassId))
        {
            var clip = FigureClipParser.ParseNonLegacy(file.ReadObjectBytes(obj));
            if (clip is null)
                continue;
            clips++;
            if (animators.Any(set => clip.Bindings.Count > 0 && clip.Bindings.All(b => set.Contains(b.PathHash))))
            {
                bound++;
                transformBindings += clip.Bindings.Count(b => b.IsTransform);
            }
        }
        _out.WriteLine($"{animators.Count} animators; {clips} non-legacy clips in the player file; {bound} bind fully ({transformBindings} transform bindings)");
        Assert.Equal(27, animators.Count);
        Assert.Equal(132, clips);
        Assert.Equal(127, bound);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_in_cockpit_figures_get_their_non_legacy_clips_through_the_reader()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        foreach (var root in new[] { "kerbalMale", "kerbalFemale" })
        {
            var figure = CrewFigureReader.Read(data, root, includeNonLegacy: true)!;
            Assert.NotNull(figure);
            _out.WriteLine($"{root}: {figure.NodePaths().Count} nodes, {figure.Clips.Count} clips of {figure.NonLegacyClipsSeen}");
            foreach (var c in figure.Clips.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
                _out.WriteLine($"  {c.Name} {c.Length:0.00}s loop={c.LoopFlag} curves={c.Curves.Count}");
            Assert.Contains("head_idle", figure.Clips.Keys);
            Assert.Contains(figure.Clips.Keys, k => k.StartsWith("head_faceExp_", StringComparison.Ordinal) || k.StartsWith("facialExp_", StringComparison.Ordinal));
            Assert.DoesNotContain(figure.Clips.Keys, k => k.StartsWith("anim_", StringComparison.Ordinal));
            Assert.Contains(figure.Clips.Keys, k => k.StartsWith("idle_anim", StringComparison.Ordinal));
        }
    }
}
