// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 348: the crew figure reader against the numbers of docs/30 (corpus tests, early-returning without an install). The reader is the product counterpart of
/// <c>analysis-tools/assetprobe</c>; the denominators here are the spec's: 28 figure prefabs, 831 skinned renderers, bone counts 76/67/64/58, 86 clips per walking figure.
/// </summary>
[Trait("Tier", "Install")]
public class CrewFigure348Tests
{
    /// <summary>The 28 figure prefab roots of docs/30 section 1.1.</summary>
    private static readonly string[] AllRoots =
    {
        "maleEVA", "femaleEVA", "kerbalEVA_SlimSuitMale", "kerbalEVA_SlimSuitFemale", "kerbalEVA_RD_Future", "kerbalEVA_RD_Exp", "kerbalEVA_female_Future", "kerbalEVA_female_Exp",
        "kerbalEVA", "slimSuitKerbalEVA", "femaleSlimSuitKerbalEVA", "slimSuitKerbalEVAPreview",
        "maleDefaultPreview", "femaleDefaultPreview", "maleVintagePreview", "femaleVintagePreview", "maleFuturePreview", "femaleFuturePreview", "FemaleSlimSuitKerbalEVAPreview",
        "kbEVAVintage", "kbEVAFuture", "kbEVAFemaleVintage", "kbEVAFemaleFuture", "kbFemale@idle",
        "kerbalMale", "kerbalFemale", "slimSuitIVAMale", "slimSuitIVAFemale",
    };

    private readonly ITestOutputHelper _out;

    public CrewFigure348Tests(ITestOutputHelper o) => _out = o;

    private static IEnumerable<(ObjectNode Node, string Path)> Walk(CrewFigureModel figure)
    {
        var stack = new Stack<(ObjectNode, string)>();
        stack.Push((figure.Model.RootNode!, ""));
        while (stack.Count > 0)
        {
            var (node, path) = stack.Pop();
            yield return (node, path);
            foreach (var child in node.Children)
                stack.Push((child, path.Length == 0 ? child.Name : path + "/" + child.Name));
        }
    }

    private static List<MeshData> SkinnedMeshes(CrewFigureModel figure) =>
        Walk(figure).SelectMany(n => n.Node.Meshes).Where(m => m.Skin is not null).ToList();

    private static HashSet<string> SkinBones(CrewFigureModel figure)
    {
        var bones = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mesh in SkinnedMeshes(figure))
            foreach (var bone in mesh.Skin!.BoneNames)
                bones.Add(bone);
        return bones;
    }

    [InstallFact]
    public void The_two_walking_figures_have_the_spec_nodes_clips_renderers_and_bones()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var male = CrewFigureReader.Read(data, CrewFigureReader.MaleName)!;
        var female = CrewFigureReader.Read(data, CrewFigureReader.FemaleName)!;
        Assert.NotNull(male);
        Assert.NotNull(female);
        Assert.Equal(237, male.NodePaths().Count);
        Assert.Equal(242, female.NodePaths().Count);
        Assert.Equal(86, male.Clips.Count);
        Assert.Equal(86, female.Clips.Count);
        Assert.Equal(0, male.UnreadableSlots);
        Assert.Equal(0, female.UnreadableSlots);
        Assert.Equal(2, male.ComponentWrapMode);
        Assert.Equal(2, female.ComponentWrapMode);
        Assert.Equal(42, SkinnedMeshes(male).Count);
        Assert.Equal(43, SkinnedMeshes(female).Count);
        Assert.Equal(76, SkinBones(male).Count);
        Assert.Equal(67, SkinBones(female).Count);
        Assert.Equal("maleEVA", CrewFigureReader.PrefabNameFor(false));
        Assert.Equal("femaleEVA", CrewFigureReader.PrefabNameFor(true));
    }

    /// <summary>Plan 1469: the slim-suit walking figures are the roots the reader names for a slim person, and both read (86 clips, no unreadable slot, the same renderer counts as a figure).</summary>
    [InstallFact]
    public void The_slim_suit_walking_figures_are_named_and_read()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        Assert.Equal("kerbalEVA_SlimSuitMale", CrewFigureReader.PrefabNameFor(false, slim: true));
        Assert.Equal("kerbalEVA_SlimSuitFemale", CrewFigureReader.PrefabNameFor(true, slim: true));
        Assert.Equal("maleEVA", CrewFigureReader.PrefabNameFor(false, slim: false));
        foreach (var female in new[] { false, true })
        {
            var figure = CrewFigureReader.Read(data, CrewFigureReader.PrefabNameFor(female, slim: true));
            Assert.NotNull(figure);
            Assert.Equal(86, figure!.Clips.Count);
            Assert.Equal(0, figure.UnreadableSlots);
            Assert.NotEmpty(SkinnedMeshes(figure));
        }
        // A root name the file does not have reads as null.
        Assert.Null(CrewFigureReader.Read(data, "noSuchFigure"));
    }

    /// <summary>
    /// docs/30 section 3 over every prefab: 831 skinned renderers, bones 76 / 67 / 64 / 58 for the male and female walking figures and the two in-cockpit figures, every bone index in range and
    /// every vertex's weights summing to 1 (the spec's skin oracle: 242,982 vertex visits, 0 failures).
    /// </summary>
    [InstallFact]
    public void All_28_prefabs_carry_831_skinned_renderers_whose_skins_pass_the_oracle()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var renderers = 0;
        long visits = 0, badIndex = 0, badSum = 0;
        var distinctBones = new Dictionary<string, int>();
        var present = 0;
        foreach (var root in AllRoots)
        {
            var figure = CrewFigureReader.Read(data, root);
            if (figure is null)
            {
                _out.WriteLine($"root '{root}' not found");
                continue;
            }
            present++;
            foreach (var mesh in SkinnedMeshes(figure))
            {
                renderers++;
                var skin = mesh.Skin!;
                Assert.Equal(skin.BoneNames.Length * 16, skin.BindPoses.Length);
                for (var v = 0; v < mesh.VertexCount; v++)
                {
                    visits++;
                    float sum = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        var weight = skin.Weights[v * 4 + k];
                        if (weight > 0f && (skin.BoneIndices[v * 4 + k] < 0 || skin.BoneIndices[v * 4 + k] >= skin.BoneNames.Length))
                            badIndex++;
                        sum += weight;
                    }
                    if (Math.Abs(sum - 1f) > 1e-3f)
                        badSum++;
                }
            }
            distinctBones[root] = SkinBones(figure).Count;
        }
        _out.WriteLine($"roots {present}/28, renderers {renderers}, vertex visits {visits}, bad indices {badIndex}, bad sums {badSum}");
        Assert.Equal(28, present);
        Assert.Equal(831, renderers);
        Assert.Equal(0, badIndex);
        Assert.Equal(0, badSum);
        Assert.Equal(242_982, visits);
        Assert.Equal(76, distinctBones["maleEVA"]);
        Assert.Equal(67, distinctBones["femaleEVA"]);
        Assert.Equal(64, distinctBones["kerbalMale"]);
        Assert.Equal(58, distinctBones["kerbalFemale"]);
    }

    // 4x4 row-major matrices of doubles: element (r, c) at 4 r + c, column vectors.
    private static double[] Mul(double[] a, double[] b)
    {
        var r = new double[16];
        for (var i = 0; i < 4; i++)
            for (var j = 0; j < 4; j++)
                for (var k = 0; k < 4; k++)
                    r[i * 4 + j] += a[i * 4 + k] * b[k * 4 + j];
        return r;
    }

    private static double[] Trs(float[] p, float[] q, float[] s)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        var n = Math.Sqrt(x * x + y * y + z * z + w * w);
        x /= n; y /= n; z /= n; w /= n;
        double[] rot =
        {
            1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w), 0,
            2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w), 0,
            2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y), 0,
            0, 0, 0, 1,
        };
        var m = new double[16];
        for (var r = 0; r < 3; r++)
            for (var c = 0; c < 3; c++)
                m[r * 4 + c] = rot[r * 4 + c] * s[c];
        m[3] = p[0]; m[7] = p[1]; m[11] = p[2]; m[15] = 1;
        return m;
    }

    /// <summary>
    /// docs/30 open question 2: the stored bind pose of bone b satisfies <c>world(b) · bind(b) = S · world(renderer)</c> for every bone of every skinned renderer of the male walking figure, with the
    /// bind pose read row-major (translation in the last column), S being the translation by the local position of <c>globalMove01</c> (the rest hierarchy holds that node 0.2614 m below where the
    /// bind poses were taken). Read column-major the product is far from it.
    /// </summary>
    [InstallFact]
    public void Bind_poses_are_row_major_and_agree_with_the_rest_hierarchy()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var figure = CrewFigureReader.Read(data, CrewFigureReader.MaleName)!;
        var world = new Dictionary<string, double[]>(StringComparer.Ordinal);
        var skinned = new List<(string Node, MeshData Mesh)>();
        float[]? globalMove = null;
        void Visit(ObjectNode n, double[] parent)
        {
            var w = Mul(parent, Trs(n.Position, n.Rotation, n.Scale));
            world.TryAdd(n.Name, w);
            if (n.Name == "globalMove01")
                globalMove = n.Position;
            foreach (var m in n.Meshes)
                if (m.Skin != null)
                    skinned.Add((n.Name, m));
            foreach (var c in n.Children)
                Visit(c, w);
        }
        Visit(figure.Model.RootNode!, new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 });
        Assert.NotNull(globalMove);

        // Bone_h . bind = S . renderer_h, where S is the translation by globalMove01's local position (everything under that node sits S below its bind-time place).
        var shift = new double[] { 1, 0, 0, 0, 0, 1, 0, globalMove![1], 0, 0, 1, 0, 0, 0, 0, 1 };
        double rowMajorWorst = 0, columnMajorWorst = 0;
        var bones = 0;
        foreach (var (node, mesh) in skinned)
        {
            var expected = Mul(shift, world[node]);
            for (var b = 0; b < mesh.Skin!.BoneNames.Length; b++)
            {
                var bind = new double[16];
                var transposed = new double[16];
                for (var r = 0; r < 4; r++)
                    for (var c = 0; c < 4; c++)
                    {
                        bind[r * 4 + c] = mesh.Skin.BindPoses[b * 16 + r * 4 + c];
                        transposed[r * 4 + c] = mesh.Skin.BindPoses[b * 16 + c * 4 + r];
                    }
                var product = Mul(world[mesh.Skin.BoneNames[b]], bind);
                var other = Mul(world[mesh.Skin.BoneNames[b]], transposed);
                for (var i = 0; i < 12; i++)
                {
                    rowMajorWorst = Math.Max(rowMajorWorst, Math.Abs(product[i] - expected[i]));
                    columnMajorWorst = Math.Max(columnMajorWorst, Math.Abs(other[i] - expected[i]));
                }
                bones++;
            }
        }
        _out.WriteLine($"bones {bones}, row-major worst deviation {rowMajorWorst:G3}, column-major worst deviation {columnMajorWorst:G3}");
        Assert.True(bones >= 76);
        Assert.True(rowMajorWorst < 1e-3, $"row-major deviation {rowMajorWorst}");
        Assert.True(columnMajorWorst > 0.1, "the column-major reading must not also fit");
    }

    /// <summary>Inverse of an affine 4x4 (rotation, scale, translation), by the general 3x3 inverse.</summary>
    private static double[] Invert(double[] m)
    {
        var a = m[0]; var b = m[1]; var c = m[2];
        var d = m[4]; var e = m[5]; var f = m[6];
        var g = m[8]; var h = m[9]; var i = m[10];
        var det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        var r = new double[16];
        r[0] = (e * i - f * h) / det; r[1] = (c * h - b * i) / det; r[2] = (b * f - c * e) / det;
        r[4] = (f * g - d * i) / det; r[5] = (a * i - c * g) / det; r[6] = (c * d - a * f) / det;
        r[8] = (d * h - e * g) / det; r[9] = (b * g - a * h) / det; r[10] = (a * e - b * d) / det;
        r[3] = -(r[0] * m[3] + r[1] * m[7] + r[2] * m[11]);
        r[7] = -(r[4] * m[3] + r[5] * m[7] + r[6] * m[11]);
        r[11] = -(r[8] * m[3] + r[9] * m[7] + r[10] * m[11]);
        r[15] = 1;
        return r;
    }

    /// <summary>docs/30 section 5.2 and 6.2: the clip wrap values over the 86 slots and the curve counts of named rows.</summary>
    [InstallFact]
    public void The_male_clip_table_matches_the_spec_rows()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var male = CrewFigureReader.Read(data, CrewFigureReader.MaleName)!;
        var wraps = male.Clips.Values.GroupBy(c => c.WrapMode).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(71, wraps[0]);
        Assert.Equal(8, wraps[2]);
        Assert.Equal(5, wraps[1]);
        Assert.Equal(2, wraps[8]);

        // (clip, rate, length, rotation / position / scale curves, distinct paths)
        var rows = new (string Name, float Rate, double Length, int Rot, int Pos, int Scale, int Paths)[]
        {
            ("idle", 24, 3.2917, 89, 89, 89, 89),
            ("wkC_forward", 24, 0.9583, 89, 89, 89, 89),
            ("wkC_run", 24, 0.625, 89, 89, 89, 89),
            ("swim_idle", 24, 1.9583, 76, 76, 76, 76),
            ("flag_plant", 24, 7.4583, 76, 76, 76, 76),
            ("chute_idle", 30, 2.4667, 120, 112, 77, 191),
            ("controlPanel_b", 30, 6.9667, 98, 89, 90, 98),
            ("golfSwing", 60, 13.9833, 89, 89, 89, 89),
        };
        foreach (var row in rows)
        {
            var clip = male.Clips[row.Name];
            Assert.Equal(row.Rate, clip.SampleRate);
            Assert.Equal(row.Length, clip.Length, 1e-3);
            Assert.Equal(row.Rot, clip.Curves.Count(c => c.Kind == FigureCurveKind.Rotation));
            Assert.Equal(row.Pos, clip.Curves.Count(c => c.Kind == FigureCurveKind.Position));
            Assert.Equal(row.Scale, clip.Curves.Count(c => c.Kind == FigureCurveKind.Scale));
            Assert.Equal(row.Paths, clip.Curves.Select(c => c.Path).Distinct().Count());
        }
        Assert.Equal(5, male.Clips["idle"].Curves.Max(c => c.KeyCount));
        Assert.Equal(23, male.Clips["wkC_forward"].Curves.Max(c => c.KeyCount));
        Assert.Equal(263, male.Clips["golfSwing"].Curves.Max(c => c.KeyCount));

        var female = CrewFigureReader.Read(data, CrewFigureReader.FemaleName)!;
        var femaleWraps = female.Clips.Values.GroupBy(c => c.WrapMode).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(80, femaleWraps[0]);
        Assert.Equal(5, femaleWraps[1]);
        Assert.Equal(1, femaleWraps[8]);
        Assert.False(female.Clips.ContainsKey("chute_declerate"));
        Assert.True(female.Clips.ContainsKey("chute_decelerate"));
        Assert.True(male.Clips.ContainsKey("chute_declerate"));
    }

    /// <summary>
    /// docs/30 section 6.3: of the 8,157 curve path instances the spec counts on the male figure (7,444 resolve), 8,151 (7,438 resolve; 206 distinct paths, 90 resolving) belong to the 86 clips of the
    /// root's own animation component. The other 6 instances, 1 distinct path, are the three parachute nodes' two clips each (one path, <c>canopyrot</c>, relative to the node that owns that
    /// animation, section 6.2 last paragraph), which the spec's probe resolved against the whole prefab. Every key time is ascending and finite.
    /// </summary>
    [InstallFact]
    public void Curve_paths_resolve_to_nodes_as_the_spec_counts()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var male = CrewFigureReader.Read(data, CrewFigureReader.MaleName)!;
        var animator = new FigureAnimator(male);
        var instances = 0;
        var resolved = 0;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        var distinctResolved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clip in male.Clips.Values)
        {
            foreach (var path in clip.Curves.Select(c => c.Path).Distinct())
            {
                instances++;
                distinct.Add(path);
                if (animator.NodeIndex(path) >= 0)
                {
                    resolved++;
                    distinctResolved.Add(path);
                }
            }
            foreach (var curve in clip.Curves)
            {
                for (var k = 0; k < curve.KeyCount; k++)
                {
                    Assert.True(float.IsFinite(curve.Times[k]));
                    if (k > 0)
                        Assert.True(curve.Times[k] >= curve.Times[k - 1]);
                }
                Assert.Equal(curve.KeyCount * curve.Dimension, curve.Values.Length);
            }
        }
        _out.WriteLine($"path instances {resolved} of {instances}; distinct {distinctResolved.Count} of {distinct.Count}");
        Assert.Equal(8157 - 6, instances);
        Assert.Equal(7444 - 6, resolved);
        Assert.Equal(207 - 1, distinct.Count);
        Assert.Equal(91 - 1, distinctResolved.Count);

        // The 76 skin bones are all animated by the idle clip (docs/30 section 6.3), so playing it moves every one of them.
        var paths = male.NodePaths();
        var animated = new HashSet<int>(male.Clips["idle"].Curves.Select(c => animator.NodeIndex(c.Path)).Where(i => i >= 0));
        foreach (var bone in SkinBones(male))
        {
            var index = Enumerable.Range(0, paths.Count).First(i => paths[i] == bone || paths[i].EndsWith("/" + bone, StringComparison.Ordinal));
            Assert.Contains(index, animated);
        }
    }

    [InstallFact]
    public void Playing_a_real_clip_moves_the_pose_and_a_crossfade_lands_on_the_new_clip()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var male = CrewFigureReader.Read(data, CrewFigureReader.MaleName)!;
        var animator = new FigureAnimator(male);
        var rest = new FigurePose(animator.NodeCount);
        var pose = new FigurePose(animator.NodeCount);
        animator.Evaluate(rest);
        Assert.True(animator.Play("wkC_run", true, 1f, 0f));
        animator.Advance(0.2f);
        animator.Evaluate(pose);
        Assert.NotEqual(rest.Rotation, pose.Rotation);

        // A crossfade to the idle clip: halfway it is neither pose, at the end it is the idle pose alone.
        var idleOnly = new FigureAnimator(male);
        idleOnly.Play("idle", true, 1f, 0f);
        idleOnly.Advance(0.5f);
        var idlePose = new FigurePose(animator.NodeCount);
        idleOnly.Evaluate(idlePose);
        animator.Play("idle", true, 1f, 0.4f, time: 0f);
        animator.Advance(0.2f);
        Assert.True(animator.Fading);
        animator.Advance(0.4f);
        Assert.False(animator.Fading);
        Assert.Equal("idle", animator.CurrentClip);
        Assert.False(animator.Play("noSuchClip", true));
    }

    /// <summary>
    /// docs/30 section 6.5: the ground speed a locomotion clip walks at, from the planted foot. The figure is posed by the animator at 48 times through the clip, the left foot's end node
    /// composed down the hierarchy, and the slide of its position along the figure's facing over the longest run of samples within 3 cm of its lowest point is the speed. The clips
    /// carry no root motion, so a player plays them at the figure's speed over this one (the constants of <c>CrewClipTable</c>).
    /// </summary>
    [InstallFact]
    public void Locomotion_clips_walk_at_the_speeds_the_table_plays_them_at()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var figure = CrewFigureReader.Read(data, CrewFigureReader.MaleName)!;
        var paths = figure.NodePaths();
        var parent = new int[paths.Count];
        var index = new Dictionary<string, int>();
        for (var i = 0; i < paths.Count; i++)
            index[paths[i]] = i;
        for (var i = 1; i < paths.Count; i++)
        {
            var slash = paths[i].LastIndexOf('/');
            parent[i] = slash < 0 ? 0 : index[paths[i][..slash]];
        }
        parent[0] = -1;
        var foot = Enumerable.Range(0, paths.Count).First(i => paths[i].EndsWith("be_l_footEnd01", StringComparison.Ordinal));
        var animator = new FigureAnimator(figure);
        var pose = new FigurePose(animator.NodeCount);

        double SlideSpeed(string name)
        {
            var clip = figure.Clips[name];
            const int N = 48;
            var samples = new (double t, double y, double z)[N + 1];
            for (var k = 0; k <= N; k++)
            {
                animator.Play(name, true, 1f, 0f, restart: true, time: clip.Length * k / N);
                animator.Evaluate(pose);
                var chain = new List<int>();
                for (var n = foot; n >= 0; n = parent[n]) chain.Add(n);
                chain.Reverse();
                var m = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
                foreach (var n in chain)
                    m = Mul(m, Trs(pose.Position.AsSpan(n * 3, 3).ToArray(), pose.Rotation.AsSpan(n * 4, 4).ToArray(), pose.Scale.AsSpan(n * 3, 3).ToArray()));
                samples[k] = (clip.Length * k / N, m[7], m[11]);
            }
            var minY = samples.Min(x => x.y);
            var best = (start: 0, count: 0);
            for (var a = 0; a < samples.Length; a++)
            {
                if (samples[a].y >= minY + 0.03) continue;
                var b = a;
                while (b + 1 < samples.Length && samples[b + 1].y < minY + 0.03) b++;
                if (b - a + 1 > best.count) best = (a, b - a + 1);
            }
            var first = samples[best.start];
            var last = samples[best.start + best.count - 1];
            return (last.z - first.z) / (last.t - first.t);
        }

        var walk = SlideSpeed("wkC_forward");
        var run = SlideSpeed("wkC_run");
        var back = SlideSpeed("wkC_backwards");
        _out.WriteLine($"stride: walk {walk:0.###}, run {run:0.###}, backwards {back:0.###} m/s");
        Assert.InRange(-walk, 0.58, 0.70);
        Assert.InRange(-run, 1.50, 1.74);
        Assert.InRange(back, 0.40, 0.52);
    }

    /// <summary>docs/30 section 6.5: the locomotion clips leave the spine where it is (at most 4 mm between the first and last key) and have no position curve on <c>globalMove01</c>.</summary>
    [InstallFact]
    public void Locomotion_clips_carry_no_root_motion()
    {
        var data = KspCorpus.KspDataDirectoryRequired;
        var figure = CrewFigureReader.Read(data, CrewFigureReader.MaleName)!;
        foreach (var name in new[] { "idle", "wkC_forward", "wkC_run", "wkC_backwards", "wkC_sideRight", "wkC_sideLeft", "wkC_loG_forward", "leftTurn", "rightTurn", "ladder_up", "ladder_down" })
        {
            var clip = figure.Clips[name];
            Assert.DoesNotContain(clip.Curves, c => c.Kind == FigureCurveKind.Position && c.Path == "globalMove01");
            var spine = clip.Curves.Single(c => c.Kind == FigureCurveKind.Position && c.Path == "globalMove01/joints01/bn_spA01");
            var a = new float[3];
            var b = new float[3];
            spine.Evaluate(0, a);
            spine.Evaluate(clip.Length, b);
            for (var c = 0; c < 3; c++)
                Assert.True(Math.Abs(a[c] - b[c]) <= 0.0045f, $"{name} spine moves {Math.Abs(a[c] - b[c])} on axis {c}");
        }
        // The one-shots do move it.
        var climb = figure.Clips["climb"].Curves.Single(c => c.Kind == FigureCurveKind.Position && c.Path == "globalMove01/joints01/bn_spA01");
        var c0 = new float[3];
        var c1 = new float[3];
        climb.Evaluate(0, c0);
        climb.Evaluate(figure.Clips["climb"].Length, c1);
        Assert.True(Math.Abs(c0[1] - c1[1]) > 0.05f);
    }
}
