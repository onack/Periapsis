// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2367 slice B: ROLib's rotating tank adds a <see cref="HingeJoint"/> to its part and sets the base joint members on it. Without the type the
/// call threw a TypeLoad every physics step (the tank never sized itself; its dry mass read 2,569 kg for 48,446 kg wet).
/// </summary>
[Collection("NativeWorld")]
public sealed class HingeJointStandInTests
{
    [Fact]
    public void Hinge_joint_resolves_as_a_joint_and_takes_the_base_joint_members()
    {
        var host = new GameObject("HingeHost");
        var hinge = host.AddComponent<HingeJoint>();
        var body = host.AddComponent<Rigidbody>();

        hinge.connectedBody = body;
        hinge.anchor = new Vector3(0f, 1f, 0f);
        hinge.axis = Vector3.right;
        hinge.breakForce = float.PositiveInfinity;
        hinge.breakTorque = float.PositiveInfinity;

        Assert.IsAssignableFrom<Joint>(hinge);
        Assert.Same(body, hinge.connectedBody);
        Assert.Equal(1f, hinge.anchor.y, 3);
        Assert.True(float.IsPositiveInfinity(hinge.breakTorque));
    }
}
