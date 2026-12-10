// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;

namespace Periapsis.Sim.Tests;

public sealed class DockingMagnetTests
{
    [Fact]
    public void Overlapping_facing_ports_still_qualify_for_capture()
    {
        var portsA = new[] { new DockingMagnet.Port(Vec3.Zero, Vec3.UnitZ) };
        var portsB = new[] { new DockingMagnet.Port(Vec3.Zero, Vec3.UnitZ * -1.0) };
        Assert.True(DockingMagnet.TryBestPair(
            portsA, Quat.Identity, Vec3.Zero,
            portsB, Quat.Identity, Vec3.Zero,
            out _, out var dist));
        Assert.True(dist <= DockingMagnet.CaptureRangeMetres);
    }

    [Fact]
    public void Facing_ports_within_range_attract()
    {
        var portsA = new[] { new DockingMagnet.Port(Vec3.Zero, Vec3.UnitZ) };
        var portsB = new[] { new DockingMagnet.Port(Vec3.Zero, Vec3.UnitZ * -1.0) };
        var att = Quat.Identity;
        Assert.True(DockingMagnet.TryBestPair(
            portsA, att, Vec3.Zero,
            portsB, att, new Vec3(0, 0, 2),
            out var fromAtoB, out var dist));
        Assert.Equal(2.0, dist, 6);
        var force = DockingMagnet.AttractiveForceOnA(fromAtoB, dist);
        Assert.True(force.Z > 0, "A should be pulled toward +Z, where B sits");
    }

    [Fact]
    public void Ports_pointing_away_do_not_attract()
    {
        var portsA = new[] { new DockingMagnet.Port(Vec3.Zero, Vec3.UnitZ * -1.0) };
        var portsB = new[] { new DockingMagnet.Port(Vec3.Zero, Vec3.UnitZ) };
        Assert.False(DockingMagnet.TryBestPair(
            portsA, Quat.Identity, Vec3.Zero,
            portsB, Quat.Identity, new Vec3(0, 0, 2),
            out _, out _));
    }

    [Fact]
    public void Latch_needs_faces_nearly_straight_and_slow_closing()
    {
        var spec = DockingMagnet.LatchSpec.Default;
        var outA = Vec3.UnitZ;
        var straight = Vec3.UnitZ * -1.0;
        Assert.True(DockingMagnet.CanLatch(spec, 0.5, outA, straight, new Vec3(0, 0, -0.3)));
        var d = 30.0 * System.Math.PI / 180.0;
        var tilted30 = new Vec3(System.Math.Sin(d), 0, -System.Math.Cos(d));
        Assert.False(DockingMagnet.CanLatch(spec, 0.5, outA, tilted30, new Vec3(0, 0, -0.3)));
        var d4 = 4.0 * System.Math.PI / 180.0;
        Assert.True(DockingMagnet.CanLatch(spec, 0.5, outA, new Vec3(System.Math.Sin(d4), 0, -System.Math.Cos(d4)), Vec3.Zero));
        Assert.False(DockingMagnet.CanLatch(spec, 0.5, outA, straight, new Vec3(0, 0, -3.0)));
        Assert.False(DockingMagnet.CanLatch(spec, 1.5, outA, straight, Vec3.Zero));
    }

    [Fact]
    public void DockingPort_name_matches_stock_jr()
    {
        Assert.True(DockingMagnet.IsDockingPort("dockingPort3"));
        Assert.True(DockingMagnet.IsDockingPort("mk2DockingPort"));
        Assert.False(DockingMagnet.IsDockingPort("mk1pod_v2"));
    }

    [Fact]
    public void Merge_snaps_facing_ports_instead_of_overlaying_even_when_rails_are_far()
    {
        var host = TwoPartStack("host");
        var target = TwoPartStack("target");
        var attHost = Quat.Identity;
        var attTarget = Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI);
        var hostCom = new Vec3(700_000, 0, 0);
        // Ports sit 1 m forward of each CoM in body +Z. Facing 180° about +Y puts the
        // target's port at the same world point when the target CoM is 2 m along +Z.
        var targetCom = new Vec3(700_000, 0, 2);

        var merged = DockingMagnet.MergeTargetIntoHost(
            host, attHost, hostCom, target, attTarget, targetCom);
        Assert.NotNull(merged);
        Assert.Equal(4, merged!.Count);

        var hostPortY = host[1].LocalPose.Position.Y;
        var targetPort = merged.First(p => p.PartInstanceId.Contains("port", StringComparison.Ordinal)
            && p.PartInstanceId.StartsWith("target", StringComparison.Ordinal));
        var targetCore = merged.First(p => p.PartInstanceId.Contains("core", StringComparison.Ordinal)
            && p.PartInstanceId.StartsWith("target", StringComparison.Ordinal));

        Assert.Equal(hostPortY, targetPort.LocalPose.Position.Y, precision: 6);
        Assert.True(
            targetCore.LocalPose.Position.Y > hostPortY + 1.5,
            $"target core should sit past the joint (y={targetCore.LocalPose.Position.Y}, port={hostPortY})");
        Assert.True(
            System.Math.Abs(targetCore.LocalPose.Position.Y - host[0].LocalPose.Position.Y) > 1.5,
            "target must not overlay the host stack");

        // 13 m along +Z: a typical stale-rails gap, outside magnet acquire (2.5 m) but inside the 20 m dock gate.
        var far = DockingMagnet.MergeTargetIntoHost(
            host, attHost, hostCom, target, attTarget, new Vec3(700_000, 0, 13));
        Assert.NotNull(far);
        var farPort = far!.First(p => p.PartInstanceId.StartsWith("target", StringComparison.Ordinal)
            && p.PartInstanceId.Contains("port", StringComparison.Ordinal));
        Assert.Equal(hostPortY, farPort.LocalPose.Position.Y, precision: 5);
        var span = far.Max(p => p.LocalPose.Position.Y) - far.Min(p => p.LocalPose.Position.Y);
        Assert.True(span < 6.0, $"snapped stack should be compact, span={span:F2} m");
    }

    private static CraftAssemblyPart[] TwoPartStack(string prefix) =>
    [
        new CraftAssemblyPart(prefix + ".core", "mk1pod", new Pose(Vec3.Zero, Quat.Identity), 1.0),
        new CraftAssemblyPart(prefix + ".port", "dockingPort3", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0),
    ];
}
