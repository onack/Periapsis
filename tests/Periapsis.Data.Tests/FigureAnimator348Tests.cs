// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Model;
using Periapsis.Data.Scene;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 348: the clip curves, the clip parser and the animator on hand-made figures and bytes (no install).</summary>
public class FigureAnimator348Tests
{
    private static FigureCurve Position(string path, float[] times, float[][] values, float[][]? inSlopes = null, float[][]? outSlopes = null)
    {
        var n = times.Length;
        var v = new float[n * 3];
        var i = new float[n * 3];
        var o = new float[n * 3];
        for (var k = 0; k < n; k++)
            for (var c = 0; c < 3; c++)
            {
                v[k * 3 + c] = values[k][c];
                i[k * 3 + c] = inSlopes?[k][c] ?? 0f;
                o[k * 3 + c] = outSlopes?[k][c] ?? 0f;
            }
        return new FigureCurve(path, FigureCurveKind.Position, 3, times, v, i, o);
    }

    [Fact]
    public void A_position_curve_is_hermite_between_keys_clamps_outside_them_and_holds_on_an_infinite_slope()
    {
        // Matching slopes of 1 (a straight line): 0 at t = 0 and 1 at t = 1.
        var line = Position("a", new[] { 0f, 1f }, new[] { new[] { 0f, 0f, 0f }, new[] { 1f, 2f, 3f } },
            new[] { new[] { 0f, 0f, 0f }, new[] { 1f, 2f, 3f } }, new[] { new[] { 1f, 2f, 3f }, new[] { 0f, 0f, 0f } });
        var result = new float[3];
        line.Evaluate(0.5f, result);
        Assert.Equal(0.5f, result[0], 1e-6);
        Assert.Equal(1f, result[1], 1e-6);
        Assert.Equal(1.5f, result[2], 1e-6);
        line.Evaluate(0.25f, result);
        Assert.Equal(0.25f, result[0], 1e-6);

        // Clamped before the first key and after the last; zero slopes give the smoothstep midpoint.
        var clamped = Position("a", new[] { 0.5f, 1.5f }, new[] { new[] { 2f, 0f, 0f }, new[] { 4f, 0f, 0f } });
        clamped.Evaluate(-3f, result);
        Assert.Equal(2f, result[0], 1e-6);
        clamped.Evaluate(99f, result);
        Assert.Equal(4f, result[0], 1e-6);
        clamped.Evaluate(1.0f, result);
        Assert.Equal(3f, result[0], 1e-6);

        // An infinite out-slope holds the earlier key.
        var inf = float.PositiveInfinity;
        var held = Position("a", new[] { 0f, 1f }, new[] { new[] { 1f, 0f, 0f }, new[] { 5f, 0f, 0f } }, null, new[] { new[] { inf, inf, inf }, new[] { 0f, 0f, 0f } });
        held.Evaluate(0.99f, result);
        Assert.Equal(1f, result[0], 1e-6);
        held.Evaluate(1f, result);
        Assert.Equal(5f, result[0], 1e-6);
    }

    [Fact]
    public void A_rotation_curve_comes_out_a_unit_quaternion()
    {
        var curve = new FigureCurve("a", FigureCurveKind.Rotation, 4, new[] { 0f, 1f },
            new[] { 0f, 0f, 0f, 1f, 0f, 0.7071068f, 0f, 0.7071068f }, new float[8], new float[8]);
        var q = new float[4];
        curve.Evaluate(0.5f, q);
        Assert.Equal(1f, MathF.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]), 1e-6);
        Assert.True(q[1] > 0.3f && q[1] < 0.5f);

        // A rotation crossfade takes the short arc: two clips whose rotations are the same orientation with opposite signs,
        // and the blend must stay that orientation.
        FigureClip Rot(string name, float w) => new(name, 24f, 0, new[]
        {
            new FigureCurve("a", FigureCurveKind.Rotation, 4, new[] { 0f }, new[] { 0f, 0f, 0f, w }, new float[4], new float[4]),
        });
        var blend = new FigureAnimator(Figure(Rot("pos", 1f), Rot("neg", -1f)));
        var blendPose = new FigurePose(blend.NodeCount);
        blend.Play("pos", true, 1f, 0f);
        blend.Play("neg", true, 1f, 1f);
        blend.Advance(0.5f);
        blend.Evaluate(blendPose);
        Assert.Equal(1f, MathF.Abs(blendPose.Rotation[1 * 4 + 3]), 1e-4);
    }

    // ---- the clip bytes ----

    private static byte[] ClipBytes(string name, float rate, int wrap, (string Path, float[] Times, float[][] Values)[] rotations, (string Path, float[] Times, float[][] Values)[] positions)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Str(string s)
        {
            var b = Encoding.ASCII.GetBytes(s);
            w.Write(b.Length);
            w.Write(b);
            while (ms.Position % 4 != 0)
                w.Write((byte)0);
        }
        void Curves((string Path, float[] Times, float[][] Values)[] curves, int dimension)
        {
            w.Write(curves.Length);
            foreach (var (path, times, values) in curves)
            {
                w.Write(times.Length);
                for (var k = 0; k < times.Length; k++)
                {
                    w.Write(times[k]);
                    foreach (var c in values[k]) w.Write(c);              // value
                    for (var c = 0; c < dimension; c++) w.Write(0f);      // in slope
                    for (var c = 0; c < dimension; c++) w.Write(0f);      // out slope
                    w.Write(0);                                           // weighted mode
                    for (var c = 0; c < dimension * 2; c++) w.Write(0f);  // weights
                }
                w.Write(0); w.Write(0); w.Write(0);                       // pre, post, rotation order
                Str(path);
            }
        }
        Str(name);
        w.Write((byte)1); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        Curves(rotations, 4);
        w.Write(0);                 // compressed rotation curves
        w.Write(0);                 // euler curves
        Curves(positions, 3);
        w.Write(0);                 // scale curves
        w.Write(0);                 // float curves
        w.Write(0);                 // object reference curves
        w.Write(rate);
        w.Write(wrap);
        w.Flush();
        return ms.ToArray();
    }

    [Fact]
    public void The_clip_parser_reads_name_rate_wrap_and_curves()
    {
        var bytes = ClipBytes("wave", 24f, 2,
            new[] { ("arm", new[] { 0f, 0.5f }, new[] { new[] { 0f, 0f, 0f, 1f }, new[] { 0f, 1f, 0f, 0f } }) },
            new[] { ("arm/hand", new[] { 0f, 1f, 2f }, new[] { new[] { 0f, 0f, 0f }, new[] { 1f, 0f, 0f }, new[] { 2f, 0f, 0f } }) });
        var clip = FigureClipParser.ParseClip(bytes);
        Assert.NotNull(clip);
        Assert.Equal("wave", clip!.Name);
        Assert.Equal(24f, clip.SampleRate);
        Assert.Equal(2, clip.WrapMode);
        Assert.Equal(2, clip.Curves.Count);
        Assert.Equal(FigureCurveKind.Rotation, clip.Curves[0].Kind);
        Assert.Equal("arm", clip.Curves[0].Path);
        Assert.Equal(2, clip.Curves[0].KeyCount);
        Assert.Equal(FigureCurveKind.Position, clip.Curves[1].Kind);
        Assert.Equal("arm/hand", clip.Curves[1].Path);
        Assert.Equal(2f, clip.Length, 1e-6);
        Assert.Equal(2f, clip.Curves[1].Values[6], 1e-6);

        // A truncated clip, or no bytes, reads as null.
        var empty = ClipBytes("wave", 24f, 2, Array.Empty<(string, float[], float[][])>(), Array.Empty<(string, float[], float[][])>());
        Assert.NotNull(FigureClipParser.ParseClip(empty));
        Assert.Null(FigureClipParser.ParseClip(empty[..(empty.Length - 6)]));
        Assert.Null(FigureClipParser.ParseClip(Array.Empty<byte>()));
    }

    [Fact]
    public void The_animation_component_lists_its_slots_in_order_with_null_slots()
    {
        // m_GameObject (12), enabled + align (4), default clip (12), count, slots, wrap, flags, culling.
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(0); w.Write(10L);
        w.Write(1);
        w.Write(0); w.Write(0L);
        w.Write(3);
        w.Write(0); w.Write(100L);
        w.Write(0); w.Write(0L);
        w.Write(0); w.Write(200L);
        w.Write(2); w.Write(0); w.Write(0);
        w.Flush();
        var bytes = ms.ToArray();
        Assert.Equal(44 + 12 * 3, bytes.Length);
        var slots = FigureClipParser.ParseAnimationClipSlots(bytes);
        Assert.Equal(new[] { (0, 100L), (0, 0L), (0, 200L) }, slots);
    }

    // ---- the animator ----

    private static CrewFigureModel Figure(params FigureClip[] clips)
    {
        var b = new ObjectNode("b", new[] { 0f, 0f, 0f }, new[] { 0f, 0f, 0f, 1f }, new[] { 1f, 1f, 1f }, Array.Empty<MeshData>(), Array.Empty<ObjectNode>());
        var a = new ObjectNode("a", new[] { 0f, 1f, 0f }, new[] { 0f, 0f, 0f, 1f }, new[] { 1f, 1f, 1f }, Array.Empty<MeshData>(), new[] { b });
        var root = new ObjectNode("root", new[] { 0f, 0f, 0f }, new[] { 0f, 0f, 0f, 1f }, new[] { 1f, 1f, 1f }, Array.Empty<MeshData>(), new[] { a });
        return new CrewFigureModel
        {
            Name = "root",
            Model = new FacilityModelResult { RootNode = root },
            Clips = clips.ToDictionary(c => c.Name, c => c),
            ClipOrder = clips.Select(c => c.Name).ToList(),
        };
    }

    private static FigureClip Moving(string name, string path, float from, float to, float length = 1f) =>
        new(name, 24f, 0, new[] { Position(path, new[] { 0f, length }, new[] { new[] { from, 0f, 0f }, new[] { to, 0f, 0f } }, new[] { new[] { 0f, 0f, 0f }, new[] { (to - from) / length, 0f, 0f } }, new[] { new[] { (to - from) / length, 0f, 0f }, new[] { 0f, 0f, 0f } }) });

    [Fact]
    public void An_unplayed_figure_is_at_its_rest_pose_and_a_playing_clip_moves_only_the_node_it_names()
    {
        var animator = new FigureAnimator(Figure(Moving("m", "a", 0f, 4f)));
        var pose = new FigurePose(animator.NodeCount);
        animator.Evaluate(pose);
        Assert.Equal(3, animator.NodeCount);
        Assert.Equal(1, animator.NodeIndex("a"));
        Assert.Equal(2, animator.NodeIndex("a/b"));
        Assert.Equal(-1, animator.NodeIndex("a/zzz"));
        Assert.Equal(1f, pose.Position[1 * 3 + 1], 1e-6);
        Assert.Equal(1f, pose.Rotation[1 * 4 + 3], 1e-6);

        Assert.True(animator.Play("m", true, 1f, 0f));
        animator.Advance(0.5f);
        animator.Evaluate(pose);
        Assert.Equal(2f, pose.Position[1 * 3], 1e-5);
        Assert.Equal(0f, pose.Position[2 * 3], 1e-6);
    }

    [Fact]
    public void A_looping_clip_wraps_and_a_one_shot_holds_its_last_pose_and_reports_finished()
    {
        var looping = new FigureAnimator(Figure(Moving("m", "a", 0f, 4f)));
        looping.Play("m", true, 1f, 0f);
        looping.Advance(1.25f);
        Assert.Equal(0.25f, looping.CurrentTime, 1e-5);
        Assert.False(looping.Finished);

        var once = new FigureAnimator(Figure(Moving("m", "a", 0f, 4f)));
        var pose = new FigurePose(once.NodeCount);
        once.Play("m", false, 1f, 0f);
        once.Advance(3f);
        once.Evaluate(pose);
        Assert.True(once.Finished);
        Assert.Equal(4f, pose.Position[3], 1e-6);
    }

    [Fact]
    public void Playback_speed_scales_the_clock_and_replaying_the_same_clip_does_not_restart_it()
    {
        var animator = new FigureAnimator(Figure(Moving("m", "a", 0f, 4f, 2f)));
        animator.Play("m", true, 2f, 0f);
        animator.Advance(0.25f);
        Assert.Equal(0.5f, animator.CurrentTime, 1e-6);
        animator.Play("m", true, 2f, 0.3f);
        Assert.Equal(0.5f, animator.CurrentTime, 1e-6);
        Assert.False(animator.Fading);
        animator.Play("m", true, 2f, 0.3f, restart: true);
        Assert.Equal(0f, animator.CurrentTime, 1e-6);
    }

    [Fact]
    public void A_crossfade_blends_the_two_clips_linearly_and_ends_on_the_new_one()
    {
        var animator = new FigureAnimator(Figure(Moving("one", "a", 1f, 1f), Moving("two", "a", 3f, 3f)));
        var pose = new FigurePose(animator.NodeCount);
        animator.Play("one", true, 1f, 0f);
        animator.Advance(0.1f);
        animator.Play("two", true, 1f, 0.4f);
        Assert.True(animator.Fading);
        Assert.Equal(0f, animator.FadeWeight, 1e-6);
        animator.Evaluate(pose);
        Assert.Equal(1f, pose.Position[3], 1e-5);
        animator.Advance(0.2f);
        animator.Evaluate(pose);
        Assert.Equal(2f, pose.Position[3], 1e-4);
        animator.Advance(0.2f);
        animator.Evaluate(pose);
        Assert.False(animator.Fading);
        Assert.Equal(3f, pose.Position[3], 1e-5);
    }

    [Fact]
    public void A_missing_clip_is_refused_and_a_curve_for_a_missing_node_is_ignored()
    {
        var animator = new FigureAnimator(Figure(Moving("ghost", "nowhere/here", 0f, 4f)));
        var pose = new FigurePose(animator.NodeCount);
        Assert.False(animator.Play("nope", true));
        Assert.True(animator.Play("ghost", true, 1f, 0f));
        animator.Advance(0.5f);
        animator.Evaluate(pose);
        Assert.Equal(1f, pose.Position[1 * 3 + 1], 1e-6);
        Assert.Equal(0f, pose.Position[1 * 3], 1e-6);
    }
}
