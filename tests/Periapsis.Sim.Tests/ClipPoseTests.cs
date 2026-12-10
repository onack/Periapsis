// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Model;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 074 Block C: generic clip sampler, deploy fraction, snapshot field.
/// </summary>
public class ClipPoseTests
{
    private static AnimationCurve Curve(string path, string prop, params AnimationKeyframe[] keys) =>
        new(path, prop, keys);

    private static AnimationCurve MaterialCurve(string path, string prop, params AnimationKeyframe[] keys) =>
        new(path, prop, keys, AnimationCurveKind.Material);

    private static AnimationCurve ComponentCurve(string path, string prop, params AnimationKeyframe[] keys) =>
        new(path, prop, keys, AnimationCurveKind.Component);

    private static AnimationKeyframe Key(float time, float value, float inSlope = 0, float outSlope = 0) =>
        new(time, value, inSlope, outSlope, 0);

    [Fact]
    public void SampleAll_position_from_clip()
    {
        var clip = new AnimationClip("test", new[]
        {
            Curve("pivot", ClipPose.LocalPositionX, Key(0, 0f), Key(1, 2.5f)),
            Curve("pivot", ClipPose.LocalPositionY, Key(0, 0f), Key(1, 0f)),
            Curve("pivot", ClipPose.LocalPositionZ, Key(0, 0f), Key(1, -1f)),
        });

        var result = ClipPose.SampleAll(clip, 0.5, null, out var skipped);
        Assert.Equal(0, skipped);
        Assert.True(result.ContainsKey("pivot"));
        var pose = result["pivot"];
        Assert.Equal(1.25, pose.Position.X, 3);
        Assert.Equal(0.0, pose.Position.Y, 3);
        Assert.Equal(-0.5, pose.Position.Z, 3);
    }

    [Fact]
    public void SampleAll_euler_channels_turn_the_target_and_an_undriven_axis_keeps_the_rest_angle()
    {
        var clip = new AnimationClip("test", new[]
        {
            Curve("arm", ClipPose.LocalEulerY, Key(0, 0f), Key(1, -90f)),
        });
        var rest = new Dictionary<string, ClipTransformPose>
        {
            ["arm"] = new(Vec3.Zero, ClipPose.FromEulerDegrees(0, 0, 30), new Vec3(1, 1, 1)),
        };

        var end = ClipPose.SampleAll(clip, 1.0, rest, out _)["arm"].Rotation;
        var (x, y, z) = ClipPose.ToEulerDegrees(end);
        Assert.Equal(0.0, x, 6);
        Assert.Equal(-90.0, y, 6);
        Assert.Equal(30.0, z, 6);

        // A quarter turn about Y alone is the quaternion (0, sin 45, 0, cos 45).
        var quarter = ClipPose.FromEulerDegrees(0, 90, 0);
        Assert.Equal(System.Math.Sqrt(0.5), quarter.Y, 9);
        Assert.Equal(System.Math.Sqrt(0.5), quarter.W, 9);
    }

    [Fact]
    public void Euler_degrees_round_trip_off_gimbal_lock()
    {
        foreach (var (a, b, c) in new[] { (10.0, 20.0, 30.0), (-40.0, 120.0, -75.0), (80.0, -170.0, 5.0) })
        {
            var (x, y, z) = ClipPose.ToEulerDegrees(ClipPose.FromEulerDegrees(a, b, c));
            Assert.Equal(a, x, 6);
            Assert.Equal(b, y, 6);
            Assert.Equal(c, z, 6);
        }
    }

    [Fact]
    public void SampleAll_rotation_normalised()
    {
        var clip = new AnimationClip("test", new[]
        {
            Curve("arm", ClipPose.LocalRotationX, Key(0, 0f), Key(1, 0f)),
            Curve("arm", ClipPose.LocalRotationY, Key(0, 0f), Key(1, 0.707f)),
            Curve("arm", ClipPose.LocalRotationZ, Key(0, 0f), Key(1, 0f)),
            Curve("arm", ClipPose.LocalRotationW, Key(0, 1f), Key(1, 0.707f)),
        });

        var result = ClipPose.SampleAll(clip, 1.0, null, out _);
        var pose = result["arm"];
        var mag = System.Math.Sqrt(
            pose.Rotation.X * pose.Rotation.X +
            pose.Rotation.Y * pose.Rotation.Y +
            pose.Rotation.Z * pose.Rotation.Z +
            pose.Rotation.W * pose.Rotation.W);
        Assert.Equal(1.0, mag, 6);
    }

    [Fact]
    public void SampleAll_untouched_components_keep_rest()
    {
        var clip = new AnimationClip("test", new[]
        {
            Curve("target", ClipPose.LocalPositionX, Key(0, 0f), Key(1, 5f)),
        });

        var rest = new Dictionary<string, ClipTransformPose>(StringComparer.Ordinal)
        {
            ["target"] = new ClipTransformPose(
                new Vec3(1, 2, 3),
                new Quat(0, 0, 0, 1),
                new Vec3(1, 1, 1)),
        };

        var result = ClipPose.SampleAll(clip, 0.5, rest, out _);
        var pose = result["target"];
        Assert.Equal(2.5, pose.Position.X, 3);
        Assert.Equal(2.0, pose.Position.Y, 3); // rest value
        Assert.Equal(3.0, pose.Position.Z, 3); // rest value
    }

    [Fact]
    public void SampleAll_skips_non_transform_curves()
    {
        var clip = new AnimationClip("test", new[]
        {
            Curve("target", ClipPose.LocalPositionX, Key(0, 0f), Key(1, 1f)),
            MaterialCurve("target", "_EmissiveColor.r", Key(0, 0f), Key(1, 1f)),
            ComponentCurve("target", "m_Intensity", Key(0, 0f), Key(1, 1f)),
        });

        var result = ClipPose.SampleAll(clip, 0.5, null, out var skipped);
        Assert.Equal(2, skipped);
        Assert.True(result.ContainsKey("target"));
    }

    [Fact]
    public void SampleAll_clip_time_zero_hits_first_key_and_time_past_duration_clamps_to_last_key()
    {
        var clip = new AnimationClip("test", new[]
        {
            Curve("x", ClipPose.LocalPositionX, Key(0, 10f), Key(1, 20f)),
        });

        var result = ClipPose.SampleAll(clip, 0.0, null, out _);
        Assert.Equal(10.0, result["x"].Position.X, 3);

        var late = ClipPose.SampleAll(clip, 5.0, null, out _);
        Assert.Equal(20.0, late["x"].Position.X, 3);
    }

    [Fact]
    public void DeployState_fraction_toward_extended()
    {
        Assert.Equal(0.0, new DeployState(DeployPhase.Retracted, 0.0).FractionTowardExtended);
        Assert.Equal(1.0, new DeployState(DeployPhase.Extended, 1.0).FractionTowardExtended);
        Assert.Equal(0.4, new DeployState(DeployPhase.Extending, 0.4).FractionTowardExtended);
        Assert.Equal(0.6, new DeployState(DeployPhase.Retracting, 0.4).FractionTowardExtended);
    }

    [Fact]
    public void RenderPartSnapshot_carries_deploy_fraction_and_is_null_for_non_deployable()
    {
        var snap = new RenderPartSnapshot("test", Vec3.Zero, Quat.Identity,
            deployFraction: 0.75);
        Assert.Equal(0.75, snap.DeployFraction);
        var plain = new RenderPartSnapshot("test", Vec3.Zero, Quat.Identity);
        Assert.Null(plain.DeployFraction);
    }
}
