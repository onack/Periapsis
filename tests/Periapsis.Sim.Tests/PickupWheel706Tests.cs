// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 706: a non-root part with a wheel attached keeps the wheel when it is picked up and put down again.</summary>
[Trait("Tier", "Install")]
public class PickupWheel706Tests
{
    private readonly ITestOutputHelper _out;

    public PickupWheel706Tests(ITestOutputHelper output) => _out = output;

    [InstallTheory]
    [InlineData("roverWheel1")]
    [InlineData("GearFree")]
    [InlineData("GearSmall")]
    [InlineData("GearLarge")]
    [InlineData("GearFixed")]
    public void Wheel_on_a_picked_up_pod_comes_along(string wheel)
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(KspCorpus.InstallRoot, "GameData")).Catalogue;
        var tank = cat.ByName["fuelTank"];
        var pod = cat.ByName["mk1pod_v2"];
        var wp = cat.ByName[wheel];
        var draft = new EditorAssemblyDraft(EditorFacility.VAB);
        var root = draft.PlaceRoot(tank.Name);
        var tankNode = tank.GetAttachmentNodes().First(n => !AttachmentNode.IsSurfaceKey(n.Key));
        var podNode = pod.GetAttachmentNodes().First(n => !AttachmentNode.IsSurfaceKey(n.Key));
        var podId = draft.AttachAt(root, tankNode, pod.Name, podNode, new Pose(new Vec3(0, 2, 0), Quat.Identity), null);
        Assert.True(EditorSurfaceAttach.EvaluateMount(wp, pod, out var wheelSrf, out var podSrf, out var why), why);
        draft.AttachAt(podId, podSrf, wp.Name, wheelSrf, new Pose(new Vec3(0.6, 2, 0), Quat.Identity), null);
        Assert.Equal(3, draft.Entries.Count);

        var subtree = draft.GetSubtree(podId).ToArray();
        Assert.Equal(2, subtree.Length);
        var taken = draft.DetachBranchBreakingSymmetry(podId);
        Assert.Equal(2, taken.Count);
        var restore = taken.ToArray();
        var result = EditorPlacement.Commit(draft, n => cat.ByName.TryGetValue(n, out var d) ? d : null, new EditorInHand(pod, subtree), null, new Pose(new Vec3(5, 0, 0), Quat.Identity), null, Vec3.UnitY);
        _out.WriteLine(string.Join("; ", result.Warnings));
        Assert.Equal(2, draft.Entries.Count - 1);
        Assert.Contains(draft.Entries, e => e.PartName == wheel);
        _ = restore;
    }
}
