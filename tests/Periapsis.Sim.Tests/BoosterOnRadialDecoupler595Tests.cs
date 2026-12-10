// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 595: a booster on a radial decoupler has a twin on the other decoupler that stands the same way up (nozzle down), in the VAB with a vertical tank.</summary>
[Trait("Tier", "Install")]
public class BoosterOnRadialDecoupler595Tests
{
    private readonly ITestOutputHelper _out;

    public BoosterOnRadialDecoupler595Tests(ITestOutputHelper output) => _out = output;

    /// <summary>Every surface part mounted upright on the outside of a radial decoupler pair keeps its vertical in the VAB twin (numerically, not by eye).</summary>
    [InstallFact]
    public void Every_surface_part_on_a_decoupler_pair_keeps_its_vertical_in_the_vab_twin()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        var dec = cat.ByName["radialDecoupler"];
        Assert.True(EditorPlacement.TryGetSurfaceNode(dec.GetAttachmentNodes(), out var decNode));
        var up = Vec3.UnitY;
        var decPrimary = EditorSurfaceAttach.GhostPose(Pose.Identity, new EditorSurfaceHit(new Vec3(0.625, 0, 0), new Vec3(1, 0, 0)), decNode, null, 0, Quat.Identity);
        var decTwin = EditorSymmetry.OppositeTwin(Pose.Identity, decPrimary, up, true, EditorPlacement.SurfaceNodeDirection(dec), true, EditorPlacement.MirrorNegatedAxis(dec));
        var failures = new List<string>();
        var count = 0;
        foreach (var part in cat.ByName.Values)
        {
            if (EditorPlacement.SurfaceNodeDirection(part) is not { } dir || dir.SqrMagnitude < 1e-12 || !EditorPlacement.TryGetSurfaceNode(part.GetAttachmentNodes(), out var node))
                continue;
            if (part.Name.Contains("wheel", StringComparison.OrdinalIgnoreCase))
                continue;
            var primary = EditorSurfaceAttach.GhostPose(decPrimary, new EditorSurfaceHit(decPrimary.Position + new Vec3(0.3, 0, 0), new Vec3(1, 0, 0)), node, null, 0, Quat.Identity);
            var twin = EditorSymmetry.ReflectAcrossPair(decPrimary, decTwin, primary, up, dir, EditorPlacement.MirrorNegatedAxis(part), true);
            if (twin is not { } t)
                continue;
            count++;
            // The mount may lie along the vertical itself (a part hung on its side); only a part that is upright in the primary is held to it.
            var pUp = Vec3.Dot(primary.Rotation.Rotate(Vec3.UnitY), up);
            if (System.Math.Abs(pUp) < 0.9)
                continue;
            if (System.Math.Abs(Vec3.Dot(t.Rotation.Rotate(Vec3.UnitY), up) - pUp) > 1e-6)
                failures.Add(part.Name);
        }
        _out.WriteLine($"{count} parts, {failures.Count} flipped: {string.Join(", ", failures.Take(30))}");
        Assert.True(count > 100);
        Assert.Empty(failures);
    }

    /// <summary>Mirror 3x and 4x are rings about the vertical in the VAB: the decouplers' ring images (<c>ImagesAbout</c>) and the boosters carried onto them all stand nozzle down at one height.</summary>
    [InstallTheory]
    [InlineData("solidBooster1-1", 3)]
    [InlineData("Pollux", 4)]
    public void Ring_twins_of_a_booster_on_decouplers_stand_up(string booster, int count)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData")).Catalogue;
        var dec = cat.ByName["radialDecoupler"];
        var srb = cat.ByName[booster];
        Assert.True(EditorPlacement.TryGetSurfaceNode(dec.GetAttachmentNodes(), out var decNode));
        Assert.True(EditorPlacement.TryGetSurfaceNode(srb.GetAttachmentNodes(), out var srbNode));
        var up = Vec3.UnitY;
        var decPrimary = EditorSurfaceAttach.GhostPose(Pose.Identity, new EditorSurfaceHit(new Vec3(0.625, 0, 0), new Vec3(1, 0, 0)), decNode, null, 0, Quat.Identity);
        var primary = EditorSurfaceAttach.GhostPose(decPrimary, new EditorSurfaceHit(decPrimary.Position + new Vec3(0.3, 0, 0), new Vec3(1, 0, 0)), srbNode, null, 0, Quat.Identity);
        var decImages = EditorSymmetry.ImagesAbout(decPrimary, Pose.Identity, EditorSymmetryMethod.Mirror, count, up, true, EditorPlacement.SurfaceNodeDirection(dec), true, EditorPlacement.MirrorNegatedAxis(dec));
        Assert.Equal(count, decImages.Count);
        var pUp = Vec3.Dot(primary.Rotation.Rotate(Vec3.UnitY), up);
        for (var i = 1; i < count; i++)
        {
            var twin = EditorSymmetry.MapByParent(decPrimary, decImages[i], primary);
            _out.WriteLine($"{booster} x{count} #{i}: decoupler up {Vec3.Dot(decImages[i].Rotation.Rotate(Vec3.UnitY), up):F2}, booster up {Vec3.Dot(twin.Rotation.Rotate(Vec3.UnitY), up):F2}, height {twin.Position.Y:F2}");
            Assert.True(System.Math.Abs(Vec3.Dot(twin.Rotation.Rotate(Vec3.UnitY), up) - pUp) < 1e-6);
            Assert.True(System.Math.Abs(twin.Position.Y - primary.Position.Y) < 1e-6);
        }
    }

    [InstallTheory]
    [InlineData("solidBooster1-1", true)]
    [InlineData("MassiveBooster", true)]
    [InlineData("fuelTank", false)]
    public void Solid_boosters_are_radial_first(string name, bool expected)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData")).Catalogue;
        Assert.Equal(expected, EditorPlacement.IsRadialFirst(cat.ByName[name]));
    }

    [InstallTheory]
    [InlineData("solidBooster1-1")]
    [InlineData("Clydesdale")]
    public void The_twin_booster_on_the_opposite_decoupler_stands_up_like_the_primary(string booster)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        var dec = cat.ByName["radialDecoupler"];
        var srb = cat.ByName[booster];
        Assert.True(EditorPlacement.TryGetSurfaceNode(dec.GetAttachmentNodes(), out var decNode));
        Assert.True(EditorPlacement.TryGetSurfaceNode(srb.GetAttachmentNodes(), out var srbNode));
        var up = Vec3.UnitY;
        var tank = Pose.Identity;
        var decPrimary = EditorSurfaceAttach.GhostPose(tank, new EditorSurfaceHit(new Vec3(0.625, 0, 0), new Vec3(1, 0, 0)), decNode, null, 0, Quat.Identity);
        var decTwin = EditorSymmetry.OppositeTwin(tank, decPrimary, up, true, EditorPlacement.SurfaceNodeDirection(dec), true, EditorPlacement.MirrorNegatedAxis(dec));
        var outer = decPrimary.Position + new Vec3(0.3, 0, 0);
        var primary = EditorSurfaceAttach.GhostPose(decPrimary, new EditorSurfaceHit(outer, new Vec3(1, 0, 0)), srbNode, null, 0, Quat.Identity);
        var twin = EditorSymmetry.ReflectAcrossPair(decPrimary, decTwin, primary, up, EditorPlacement.SurfaceNodeDirection(srb)!.Value, EditorPlacement.MirrorNegatedAxis(srb), true);
        _out.WriteLine($"decoupler twin up {Vec3.Dot(decTwin.Rotation.Rotate(Vec3.UnitY), up):F2}, primary {Vec3.Dot(decPrimary.Rotation.Rotate(Vec3.UnitY), up):F2}");
        Assert.NotNull(twin);
        var pUp = Vec3.Dot(primary.Rotation.Rotate(Vec3.UnitY), up);
        var tUp = Vec3.Dot(twin!.Value.Rotation.Rotate(Vec3.UnitY), up);
        _out.WriteLine($"{booster}: primary up {pUp:F2}, twin up {tUp:F2}, heights {primary.Position.Y:F2} / {twin.Value.Position.Y:F2}");
        Assert.True(System.Math.Abs(pUp - tUp) < 1e-6);
        Assert.True(System.Math.Abs(primary.Position.Y - twin.Value.Position.Y) < 1e-6);
    }
}
