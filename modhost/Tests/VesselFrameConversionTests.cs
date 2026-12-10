// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2251: the host's vessel frame (the transform the stand-in parts are posed from) against the sim's. A vessel's transform is <c>R</c> from
/// <c>Quaternion.LookRotation(ToWorld(a(ez)), ToWorld(a(ey)))</c> and its position is <c>ToWorld(origin - floating origin)</c>, where <c>a</c> is the
/// assembly-to-inertial map of <c>ExternalVesselState.AssemblyToInertial</c> and <c>origin</c> the assembly origin (the sim's position less the rotated
/// centre of mass). A part's world point must then be the world image of the sim's point, for any attitude; a vessel's origin separation must be the
/// world image of the sim's origin separation (the plan 2120 shift). Both hold for every attitude below, so the orbit port's refusal (plan 2249) is not a
/// frame fault of the host.
/// </summary>
public sealed class VesselFrameConversionTests
{
    private static Vec3 AssemblyToInertial(Quat attitude, Vec3 v) => attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(v));

    private static Vector3 ToWorld(Vec3 v) => NativeWorld.ToWorld(v.X, v.Y, v.Z);

    private static Vector3 Image(Quat attitude, Vec3 v) => ToWorld(AssemblyToInertial(attitude, v));

    private static Quaternion HostRotation(Quat attitude) =>
        Quaternion.LookRotation(Image(attitude, new Vec3(0, 0, 1)), Image(attitude, new Vec3(0, 1, 0)));

    private static Quat[] Attitudes() =>
    [
        Quat.Identity,
        Quat.FromAxisAngle(Vec3.UnitX, 0.7),
        Quat.FromAxisAngle(Vec3.UnitY, -1.1),
        Quat.FromAxisAngle(new Vec3(1, 2, 3).Normalized, 2.3),
        new Quat(0.5, 0.5, 0.5, -0.5),
        new Quat(-0.49916991572432134, -0.5008287084780324, -0.49916991572432134, 0.5008287084780325),
    ];

    private static Vec3[] Points() =>
    [
        new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1), new Vec3(0.3, -0.7, 1.9), new Vec3(-1.2, 0.4, -0.05),
    ];

    [Fact]
    public void A_part_point_drawn_through_the_host_rotation_is_the_world_image_of_the_sim_point_for_every_attitude()
    {
        foreach (var q in Attitudes())
        {
            var r = HostRotation(q);
            foreach (var p in Points())
            {
                var drawn = r * new Vector3((float)p.X, (float)p.Y, (float)p.Z);
                var expected = Image(q, p);
                Assert.True((drawn - expected).magnitude < 1e-4f, $"attitude {q}: point {p} drawn {drawn}, sim image {expected}");
            }
        }
    }

    [Fact]
    public void Two_vessels_origin_separation_is_the_world_image_of_the_sim_origin_separation()
    {
        // The sim's positions are the centres of mass. The host's frame of a vessel is its origin (position less its rotated centre of mass), placed
        // the same way for every vessel (plan 2120 shifts the other vessel by the difference of the two centres of mass).
        var qa = Quat.FromAxisAngle(new Vec3(1, 2, 3).Normalized, 0.9);
        var qp = Quat.FromAxisAngle(Vec3.UnitY, -0.4);
        var comA = new Vec3(0.1, -0.53, 0.02);
        var comP = new Vec3(0.0003, -0.1026, 0.0);
        var posA = new Vec3(0, 0, 0);
        var posP = new Vec3(-0.0045, 1.3, 0);

        var originA = posA - AssemblyToInertial(qa, comA);
        var originP = posP - AssemblyToInertial(qp, comP);
        var simOriginSeparation = ToWorld(originP - originA);

        // The host: the active frame at its position (floating origin), the other one at its position plus the centres' difference.
        var hostA = ToWorld(posA);
        var hostP = ToWorld(posP) + ToWorld(AssemblyToInertial(qa, comA)) - ToWorld(AssemblyToInertial(qp, comP));
        var hostSeparation = hostP - hostA;

        Assert.True((hostSeparation - simOriginSeparation).magnitude < 1e-4f, $"host {hostSeparation}, sim origins {simOriginSeparation}");
    }
}
