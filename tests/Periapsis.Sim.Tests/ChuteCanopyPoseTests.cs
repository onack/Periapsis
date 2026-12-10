// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Model;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 054 Block 6: the phase → cap/canopy/clip table, and clip sampling.</summary>
public class ChuteCanopyPoseTests
{
    [Theory]
    [InlineData(ParachutePhase.Stowed, 0.0, true, false, ChuteCanopyClip.None, 0.0)]
    [InlineData(ParachutePhase.SemiDeploying, 0.4, false, true, ChuteCanopyClip.Semi, 0.4)]
    [InlineData(ParachutePhase.Deploying, 0.25, false, true, ChuteCanopyClip.Full, 0.25)]
    [InlineData(ParachutePhase.Deployed, 1.0, false, true, ChuteCanopyClip.Full, 1.0)]
    [InlineData(ParachutePhase.Cut, 0.0, false, false, ChuteCanopyClip.None, 0.0)]
    public void Phase_table_matches_the_plan(ParachutePhase phase, double fraction,
        bool cap, bool canopy, ChuteCanopyClip clip, double clipFraction)
    {
        var pose = ChuteCanopyPose.From(new ParachuteState(phase, fraction));
        Assert.Equal(cap, pose.CapVisible);
        Assert.Equal(canopy, pose.CanopyVisible);
        Assert.Equal(clip, pose.Clip);
        Assert.Equal(clipFraction, pose.ClipFraction, precision: 12);
    }

    [Fact]
    public void Settled_phases_sit_at_the_clip_end_whatever_the_fraction()
    {
        Assert.Equal(1.0, ChuteCanopyPose.From(new ParachuteState(ParachutePhase.SemiDeployed, 0.0)).ClipFraction);
        Assert.Equal(1.0, ChuteCanopyPose.From(new ParachuteState(ParachutePhase.Deployed, 0.0)).ClipFraction);
    }

    private static readonly AnimationClip Linear = new("grow", new[]
    {
        new AnimationCurve("canopy", ChuteCanopyPose.LocalScaleZ, new[]
        {
            new AnimationKeyframe(0f, 0f, 1f, 1f, 0),
            new AnimationKeyframe(2f, 2f, 1f, 1f, 0),
        }),
        new AnimationCurve("other", ChuteCanopyPose.LocalScaleX, new[]
        {
            new AnimationKeyframe(0f, 5f, 0f, 0f, 0),
            new AnimationKeyframe(2f, 5f, 0f, 0f, 0),
        }),
    });

    [Fact]
    public void Samples_the_target_and_keeps_rest_for_unanimated_components()
    {
        var s = ChuteCanopyPose.SampleScale(Linear, "canopy", 0.5, (0.001, 0.002, 0.003));
        Assert.Equal(0.001, s.X, precision: 12); // "other" targets a different transform
        Assert.Equal(0.002, s.Y, precision: 12);
        Assert.Equal(1.0, s.Z, precision: 9);    // half of a 2 s clip on a slope-1 line
    }

    [Fact]
    public void Nested_target_path_matches_by_last_segment()
    {
        var clip = new AnimationClip("c", new[]
        {
            new AnimationCurve("parachute/canopy", ChuteCanopyPose.LocalScaleY, new[]
            {
                new AnimationKeyframe(0f, 3f, 0f, 0f, 0),
                new AnimationKeyframe(1f, 3f, 0f, 0f, 0),
            }),
        });
        Assert.Equal(3.0, ChuteCanopyPose.SampleScale(clip, "canopy", 1.0, (0, 0, 0)).Y, precision: 12);
    }

    /// <summary>Real clip: the single chute's full-deploy clip ends at scale (0.1, 0.1, 0.1).</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Real_single_chute_full_clip_ends_at_its_last_keys()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var model = InstallCache.MuExtract(Path.Combine(root, "GameData", "Squad", "Parts", "Utility", "parachuteMk1", "model.mu"));
        AnimationClip? full = null;
        foreach (var a in model.Animations)
            full ??= a.FindClip("fullyDeploySmall");
        Assert.NotNull(full);
        var end = ChuteCanopyPose.SampleScale(full!, "canopy", 1.0, (0, 0, 0));
        var start = ChuteCanopyPose.SampleScale(full!, "canopy", 0.0, (0, 0, 0));
        Assert.InRange(end.X, 0.099, 0.101);
        Assert.InRange(end.Z, 0.099, 0.101);
        Assert.InRange(start.X, 0.0099, 0.0101);
    }
}
