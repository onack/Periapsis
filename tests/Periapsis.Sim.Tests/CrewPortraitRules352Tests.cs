// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 352: the crew portrait's mood and clip table on hand values (no install).</summary>
public class CrewPortraitRules352Tests
{
    private static readonly string[] All =
    {
        "head_idle", "idle_animNull", "idle_animB", "idle_animC", "idle_animE", "idle_animG", "idle_animH", "idle_animI", "idle_animJ", "idle_animK", "idle_animA", "idle_animD", "idle_animF",
        "head_rotation_a", "head_rotation_b", "head_rotation_leanLeft", "head_rotation_leanRight", "head_rotation_longLookLeft", "head_rotation_longLookRight", "head_rotation_idleSwing",
        "head_rotation_longLookUp", "head_rotation_zigzagMotion", "head_rotation_staringUp",
        "head_rotation_panicLookingUp", "head_rotation_panicShakeFront", "head_rotation_panicShakeCircle",
        "facialExp_happy_a", "facialExp_happy_c", "facialExp_excited_a", "facialExp_excited_b",
        "head_faceExp_happy_smirkLeft", "head_faceExp_happy_smirkRight", "head_faceExp_happy_b", "head_faceExp_amazed_b", "head_faceExp_fun_ohAh",
        "head_faceExp_panic_smallAmount", "head_faceExp_panic_halfOpen", "head_faceExp_panic_extremeVar2",
    };

    private static Func<string, double> Lengths(IEnumerable<string> names, double length = 3.0)
    {
        var set = new HashSet<string>(names);
        return n => set.Contains(n) ? length : 0.0;
    }

    private static CrewPortraitController Controller(IEnumerable<string>? clips = null, int seed = 7) => new(Lengths(clips ?? All), seed);

    private static VesselForceSnapshot Forces(Vec3 thrust, Vec3 drag, Vec3 lift) =>
        new(thrust, Vec3.Zero, drag, Vec3.Zero, lift, Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero);

    [Fact]
    public void The_g_load_is_the_net_of_thrust_drag_and_lift_over_the_mass_in_g()
    {
        var g = CrewPortraitRules.GLoad(Forces(new Vec3(0, 0, 100_000), new Vec3(0, 0, -20_000), Vec3.Zero), 10_000);
        Assert.Equal(8.0 / CrewPortraitRules.StandardGravity, g, 1e-9);
        Assert.Equal(0.0, CrewPortraitRules.GLoad(VesselForceSnapshot.Zero, 10_000), 1e-12);
        Assert.Equal(0.0, CrewPortraitRules.GLoad(Forces(new Vec3(1, 0, 0), Vec3.Zero, Vec3.Zero), 0.0), 1e-12);
        // Thrust and lift at right angles add as vectors.
        var two = CrewPortraitRules.GLoad(Forces(new Vec3(30_000, 0, 0), Vec3.Zero, new Vec3(0, 40_000, 0)), 10_000);
        Assert.Equal(5.0 / CrewPortraitRules.StandardGravity, two, 1e-9);
    }

    [Theory]
    [InlineData(2.9, 0.9, CrewMood.Calm)]
    [InlineData(3.0, 0.0, CrewMood.Strained)]
    [InlineData(0.0, 1.0, CrewMood.Strained)]
    [InlineData(5.1, 0.0, CrewMood.Afraid)]
    [InlineData(0.0, 2.6, CrewMood.Afraid)]
    [InlineData(8.0, 0.0, CrewMood.Panicked)]
    public void A_mood_is_entered_at_its_threshold(double g, double spin, CrewMood expected) =>
        Assert.Equal(expected, CrewPortraitRules.NextMood(CrewMood.Calm, g, spin));

    [Fact]
    public void A_mood_is_left_only_below_eighty_percent_of_its_entry_value()
    {
        // Strained at 3 g: 2.5 g is still strained (3 x 0.8 = 2.4), 2.3 g is calm.
        Assert.Equal(CrewMood.Strained, CrewPortraitRules.NextMood(CrewMood.Strained, 2.5, 0.0));
        Assert.Equal(CrewMood.Calm, CrewPortraitRules.NextMood(CrewMood.Strained, 2.3, 0.0));
        // Panicked at 8 g falls to afraid, not to calm, when 6 g is left (above 5 x 0.8, below 8 x 0.8).
        Assert.Equal(CrewMood.Afraid, CrewPortraitRules.NextMood(CrewMood.Panicked, 6.0, 0.0));
        // A higher mood is taken at once.
        Assert.Equal(CrewMood.Panicked, CrewPortraitRules.NextMood(CrewMood.Calm, 9.0, 0.0));
    }

    [Fact]
    public void The_first_request_plays_the_idle_body_alone()
    {
        var c = Controller();
        var request = c.Update(0.02, CrewMood.Calm);
        Assert.Equal("head_idle", request.Body.Clip);
        Assert.True(request.Body.Loop);
        Assert.Equal(0.0, request.Body.FadeSeconds, 1e-12);
        Assert.Null(request.Head.Clip);
        Assert.Null(request.Face.Clip);
    }

    [Fact]
    public void A_figure_without_the_idle_body_uses_the_neutral_one_and_one_without_either_asks_for_nothing()
    {
        var c = Controller(All.Where(n => n != "head_idle"));
        Assert.Equal("idle_animNull", c.Update(0.02, CrewMood.Calm).Body.Clip);
        var none = Controller(Array.Empty<string>());
        var request = none.Update(0.02, CrewMood.Calm);
        Assert.Null(request.Body.Clip);
        Assert.Null(request.Head.Clip);
        Assert.Null(request.Face.Clip);
    }

    [Fact]
    public void A_calm_person_looks_around_makes_faces_and_fidgets_over_a_minute_and_each_one_ends()
    {
        var c = Controller();
        var heads = new HashSet<string>();
        var faces = new HashSet<string>();
        var bodies = new HashSet<string>();
        var headEnds = 0;
        var wasHead = false;
        for (var t = 0.0; t < 120.0; t += 0.05)
        {
            var r = c.Update(0.05, CrewMood.Calm);
            if (r.Head.Clip is { } h)
                heads.Add(h);
            if (r.Face.Clip is { } f)
                faces.Add(f);
            if (r.Body.Clip is { } b && b != "head_idle")
                bodies.Add(b);
            if (wasHead && r.Head.Clip is null)
                headEnds++;
            wasHead = r.Head.Clip is not null;
            if (r.Head.Clip is not null)
                Assert.False(r.Head.Loop);
        }
        Assert.True(heads.Count >= 4, $"{heads.Count} look-arounds");
        Assert.True(faces.Count >= 3, $"{faces.Count} faces");
        Assert.True(bodies.Count >= 3, $"{bodies.Count} body variants");
        Assert.True(headEnds >= 4);
        Assert.All(heads, h => Assert.Contains(h, CrewPortraitTable.LookArounds));
        Assert.All(faces, f => Assert.Contains(f, CrewPortraitTable.CalmFaces));
    }

    [Fact]
    public void A_one_shot_lasts_its_clips_length_then_the_layer_asks_for_nothing()
    {
        var c = new CrewPortraitController(Lengths(All, 2.0), 3);
        var started = -1.0;
        var ended = -1.0;
        for (var t = 0.0; t < 40.0 && ended < 0; t += 0.02)
        {
            var r = c.Update(0.02, CrewMood.Calm);
            if (started < 0 && r.Head.Clip is not null)
                started = t;
            else if (started >= 0 && r.Head.Clip is null)
                ended = t;
        }
        Assert.True(started >= 0 && ended > started);
        Assert.Equal(2.0, ended - started, 0.1);
    }

    [Theory]
    [InlineData(CrewMood.Strained, "head_rotation_panicLookingUp", "head_faceExp_panic_smallAmount")]
    [InlineData(CrewMood.Afraid, "head_rotation_panicShakeFront", "head_faceExp_panic_halfOpen")]
    [InlineData(CrewMood.Panicked, "head_rotation_panicShakeCircle", "head_faceExp_panic_extremeVar2")]
    public void Fear_holds_the_moods_head_and_face_clips_looped(CrewMood mood, string head, string face)
    {
        var c = Controller();
        c.Update(0.02, CrewMood.Calm);
        var r = c.Update(0.02, mood);
        Assert.Equal(head, r.Head.Clip);
        Assert.Equal(face, r.Face.Clip);
        Assert.True(r.Head.Loop);
        Assert.True(r.Face.Loop);
        Assert.Equal(mood, r.Mood);
        Assert.Equal("head_idle", r.Body.Clip);
        // Still the same a second later.
        for (var i = 0; i < 50; i++)
            r = c.Update(0.02, mood);
        Assert.Equal(head, r.Head.Clip);
        Assert.Equal(face, r.Face.Clip);
    }

    [Fact]
    public void The_female_rig_has_no_fear_face_and_shows_the_head_shakes_only()
    {
        var female = All.Where(n => !n.StartsWith("head_faceExp_", StringComparison.Ordinal));
        var c = Controller(female);
        c.Update(0.02, CrewMood.Calm);
        var r = c.Update(0.02, CrewMood.Panicked);
        Assert.Equal("head_rotation_panicShakeCircle", r.Head.Clip);
        Assert.Null(r.Face.Clip);
    }

    [Fact]
    public void Getting_calm_again_stops_the_fear_clips_and_the_look_arounds_resume()
    {
        var c = Controller();
        c.Update(0.02, CrewMood.Afraid);
        var r = c.Update(0.02, CrewMood.Calm);
        Assert.Null(r.Head.Clip);
        Assert.Null(r.Face.Clip);
        Assert.False(r.Head.Loop);
        var looked = false;
        for (var t = 0.0; t < 30.0 && !looked; t += 0.05)
            looked = c.Update(0.05, CrewMood.Calm).Head.Clip is not null;
        Assert.True(looked);
    }

    [Fact]
    public void The_body_keeps_to_its_base_while_afraid()
    {
        var c = Controller();
        for (var t = 0.0; t < 60.0; t += 0.05)
            Assert.Equal("head_idle", c.Update(0.05, CrewMood.Afraid).Body.Clip);
    }

    [Fact]
    public void The_same_seed_gives_the_same_requests_and_another_seed_does_not()
    {
        string Trace(int seed)
        {
            var c = Controller(seed: seed);
            var sb = new System.Text.StringBuilder();
            for (var t = 0.0; t < 90.0; t += 0.1)
            {
                var r = c.Update(0.1, CrewMood.Calm);
                sb.Append(r.Body.Clip).Append('|').Append(r.Head.Clip).Append('|').Append(r.Face.Clip).Append(';');
            }
            return sb.ToString();
        }
        Assert.Equal(Trace(11), Trace(11));
        Assert.NotEqual(Trace(11), Trace(12));
    }
}
