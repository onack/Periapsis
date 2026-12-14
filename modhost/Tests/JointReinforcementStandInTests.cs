// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332: the stand-in members the joint mod (KerbalJointReinforcement) reinforces part joints through, the size-over-lifetime settings the smoke
/// mod reads, and the code-annotation attribute the realism set's chute mod carries (without it the aerodynamics mod's addon scan threw).
/// </summary>
[Collection("NativeWorld")]
public sealed class JointReinforcementStandInTests
{
    private static Part NewPart(string name)
    {
        var part = new GameObject(name).AddComponent<Part>();
        part.rb = part.gameObject.AddComponent<Rigidbody>();
        return part;
    }

    [Fact]
    public void Set_unbreakable_makes_the_joint_hold_and_gives_its_break_forces_back_when_cleared()
    {
        var joint = PartJoint.Create(NewPart("KjrHost"), NewPart("KjrTarget"), null!, null!, default);
        joint.SetBreakingForces(12f, 34f);
        var rigid = Assert.Single(joint.joints);
        Assert.Equal(12f, rigid.breakForce, 3);
        Assert.Equal(34f, rigid.breakTorque, 3);

        joint.SetUnbreakable(true, true);
        Assert.True(float.IsPositiveInfinity(rigid.breakForce));
        Assert.True(float.IsPositiveInfinity(rigid.breakTorque));
        Assert.True(joint.PeriapsisUnbreakable);

        joint.SetUnbreakable(false, false);
        Assert.Equal(12f, rigid.breakForce, 3);
        Assert.Equal(34f, rigid.breakTorque, 3);
    }

    [Fact]
    public void A_part_without_a_clamp_module_is_not_a_launch_clamp_and_the_joint_force_is_unlimited()
    {
        Assert.False(NewPart("KjrPlain").isLaunchClamp());
        Assert.True(float.IsPositiveInfinity(PhysicsGlobals.JointForce));
    }

    [Fact]
    public void Size_over_lifetime_is_off_by_default_and_keeps_what_is_set()
    {
        var system = new GameObject("KjrSmoke").AddComponent<ParticleSystem>();
        var module = system.sizeOverLifetime;
        Assert.False(module.enabled);
        module.enabled = true;
        module.size = new ParticleSystem.MinMaxCurve(0.5f, 2f);
        Assert.True(system.sizeOverLifetime.enabled);
        Assert.Equal(ParticleSystemCurveMode.TwoConstants, system.sizeOverLifetime.size.mode);
        Assert.Equal(2f, system.sizeOverLifetime.size.constantMax, 3);
        Assert.Equal(1f, system.sizeOverLifetime.size.curveMultiplier, 3);
    }

    [Fact]
    public void The_core_module_carries_the_public_api_annotation()
    {
        var type = typeof(Vector3).Assembly.GetType("JetBrains.Annotations.PublicAPIAttribute");
        Assert.NotNull(type);
        Assert.True(typeof(System.Attribute).IsAssignableFrom(type));
    }
}
