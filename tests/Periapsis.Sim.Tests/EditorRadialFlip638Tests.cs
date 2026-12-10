// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 638 (owner, 2026-10-24): the Radial twin is a TRUE REFLECTION of the primary, a flipped part, not a turned copy. Its entry carries the part's own axis its geometry is negated along
/// (<see cref="EditorAssemblyDraftEntry.MirrorAxis"/>; the craft file's <c>mir</c>), and with it any point of the part, in the part's own axes, lands on the reflection of where the primary's does,
/// exactly, in both buildings and at any rotation the player gave the part. Mirror is unchanged.
/// </summary>
public class EditorRadialFlip638Tests
{
    private readonly ITestOutputHelper _out;

    public EditorRadialFlip638Tests(ITestOutputHelper output) => _out = output;

    private static Vec3 Reflect(Vec3 p, Vec3 mid, Vec3 n) => p - n * (2.0 * Vec3.Dot(p - mid, n));

    private static Vec3 Negate(Vec3 p, int axis) => axis switch
    {
        0 => new Vec3(-p.X, p.Y, p.Z),
        1 => new Vec3(p.X, -p.Y, p.Z),
        2 => new Vec3(p.X, p.Y, -p.Z),
        _ => p,
    };

    private static readonly string[] Parts =
    {
        "GearFixed", "GearFree", "GearSmall", "GearMedium", "GearLarge", "roverWheel1", "structuralWing", "StandardCtrlSrf", "basicFin", "RCSBlock_v2", "radialDecoupler", "solarPanels1", "smallRadialEngine",
    };

    private static readonly Vec3[] Probes =
    {
        new(0.3, -0.8, 0.07), new(-0.5, 0.2, 0.4), new(0.9, 0.1, -0.6), new(0.0, 0.0, 0.25), new(0.0, 1.0, 0.0), new(0.7, 0.0, 0.0), new(-0.2, -0.6, -0.35),
    };

    private static PartCatalogue Catalogue() => InstallCache.PartCatalogueFrom(Path.Combine(KspCorpus.InstallRoot!, "GameData")).Catalogue;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Radial_twin_is_the_exact_reflection_of_the_primary_with_the_flip_axis_recorded()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var cat = Catalogue();
        var normals = new[] { new Vec3(1, 0, 0), new Vec3(1, -1, 0).Normalized, new Vec3(0.6, -0.8, 0.1).Normalized, new Vec3(0, -1, 0), new Vec3(-1, -0.3, 0.5).Normalized, new Vec3(1, 0, -1).Normalized };
        var tilts = new[] { Quat.Identity, Quat.FromAxisAngle(Vec3.UnitX, 25 * System.Math.PI / 180), Quat.FromAxisAngle(new Vec3(1, 2, 3).Normalized, 70 * System.Math.PI / 180) };
        var failures = new List<string>();
        var total = 0;
        foreach (var name in Parts)
        {
            if (!cat.ByName.TryGetValue(name, out var part) || !EditorPlacement.TryGetSurfaceNode(part.GetAttachmentNodes(), out var node))
                continue;
            foreach (var facility in new[] { EditorFacility.VAB, EditorFacility.SPH })
            foreach (var normal in normals)
            foreach (var roll in new[] { 0.0, 90.0, 180.0, 37.0 })
            foreach (var tilt in tilts)
            {
                var draft = new EditorAssemblyDraft(facility);
                var tank = draft.PlaceRoot("fuselage");
                draft.ToolMethod = EditorSymmetryMethod.Radial;
                draft.RadialCount = 2;
                var up = facility == EditorFacility.VAB ? Vec3.UnitY : EditorFacilityFrame.SphRoot.Inverse.Rotate(Vec3.UnitY);
                var hit = new EditorSurfaceHit(normal * 0.625 + new Vec3(0, 0.2, 0), normal);
                var primary = EditorSurfaceAttach.GhostPose(Pose.Identity, hit, node, null, roll, tilt);
                var copies = EditorSymmetryCopies.Collect(draft, tank, true, primary, up, null, EditorPlacement.KeepsForwardWhenMirrored(part), EditorPlacement.SurfaceNodeDirection(part), EditorPlacement.MirrorNegatedAxis(part));
                if (copies.Count == 0)
                    continue;
                total++;
                var twin = copies[0];
                var label = $"{name} {facility} n=({normal.X:F1},{normal.Y:F1},{normal.Z:F1}) roll {roll}";
                if (twin.FlipAxis is < 0 or > 2)
                {
                    failures.Add(label + ": the Radial twin carries no flip axis");
                    continue;
                }
                // Before and after: the twin's pose is the one the turned copy had (the flip only says how its geometry is drawn), so a wing is placed exactly where it was.
                var turned = EditorSymmetry.MirrorTwin(Pose.Identity, primary, up, EditorPlacement.KeepsForwardWhenMirrored(part), EditorPlacement.SurfaceNodeDirection(part), facility == EditorFacility.VAB, EditorPlacement.MirrorNegatedAxis(part));
                if ((turned.Position - twin.Pose.Position).Magnitude > 1e-12 || System.Math.Abs(turned.Rotation.X * twin.Pose.Rotation.X + turned.Rotation.Y * twin.Pose.Rotation.Y + turned.Rotation.Z * twin.Pose.Rotation.Z + turned.Rotation.W * twin.Pose.Rotation.W) < 1 - 1e-12)
                    failures.Add(label + ": the twin's pose differs from the turned copy's");
                var across = twin.Pose.Position - primary.Position;
                var plane = across.Normalized;
                var mid = (twin.Pose.Position + primary.Position) * 0.5;
                // The plane holds the craft axis (assembly Y here: the fuselage lies untouched at the identity).
                if (System.Math.Abs(Vec3.Dot(plane, Vec3.UnitY)) > 1e-9)
                    failures.Add(label + ": the mirror plane does not contain the craft axis");
                foreach (var p in Probes)
                {
                    var primaryPoint = primary.Position + primary.Rotation.Rotate(p);
                    var twinPoint = twin.Pose.Position + twin.Pose.Rotation.Rotate(Negate(p, twin.FlipAxis));
                    var err = (Reflect(primaryPoint, mid, plane) - twinPoint).Magnitude;
                    if (err > 1e-9)
                        failures.Add($"{label}: a probe point of the part is {err:E2} m from the reflection (flip axis {twin.FlipAxis})");
                }
            }
        }
        _out.WriteLine($"{failures.Count} of {total} cases fail");
        foreach (var f in failures.Take(20))
            _out.WriteLine(f);
        Assert.True(total > 500, "cases ran: " + total);
        Assert.Empty(failures);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Mirror_twin_is_not_flipped()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var cat = Catalogue();
        foreach (var name in new[] { "GearFixed", "roverWheel1", "structuralWing" })
        {
            var part = cat.ByName[name];
            Assert.True(EditorPlacement.TryGetSurfaceNode(part.GetAttachmentNodes(), out var node));
            foreach (var facility in new[] { EditorFacility.VAB, EditorFacility.SPH })
            {
                var draft = new EditorAssemblyDraft(facility);
                var tank = draft.PlaceRoot("fuselage");
                draft.ToolMethod = EditorSymmetryMethod.Mirror;
                draft.RadialCount = 2;
                var hit = new EditorSurfaceHit(new Vec3(1, 0, 0) * 0.625 + new Vec3(0, 0.2, 0), new Vec3(1, 0, 0));
                var primary = EditorSurfaceAttach.GhostPose(Pose.Identity, hit, node, null, 0.0, Quat.Identity);
                var copies = EditorSymmetryCopies.Collect(draft, tank, true, primary, Vec3.UnitY, null, EditorPlacement.KeepsForwardWhenMirrored(part), EditorPlacement.SurfaceNodeDirection(part), EditorPlacement.MirrorNegatedAxis(part));
                Assert.NotEmpty(copies);
                Assert.All(copies, c => Assert.Equal(-1, c.FlipAxis));
            }
        }
    }

    // Small parts written inline (rescaleFactor 1: node positions are metres): a tube with a surface node, and an asymmetric fin.
    private static PartDefinition Part(string name, string nodes, string rules = "1,1,1,1,0") =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n rescaleFactor = 1\n{nodes}\n attachRules = {rules}\n}}\n");

    private static readonly PartDefinition Tube = Part("tubeA", " node_stack_top = 0,1,0,0,1,0,1\n node_stack_bottom = 0,-1,0,0,-1,0,1\n node_attach = 0.625,0,0,1,0,0,1");
    private static readonly PartDefinition Fin = Part("finA", " node_attach = 0,0,0,1,0,0", "0,1,0,1,1");

    [Fact]
    public void Commit_stores_the_flip_axis_on_the_twin_only_and_groups_the_pair()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        var tubeId = draft.PlaceRoot("tubeA");
        draft.ToolMethod = EditorSymmetryMethod.Radial;
        draft.RadialCount = 2;
        var candidate = new EditorCandidate(tubeId, Tube.GetAttachmentNodes().First(n => n.Key == "node_attach"), Fin.GetAttachmentNodes().First(n => n.Key == "node_attach"), Surface: true);
        var result = EditorPlacement.Commit(draft, n => n == "tubeA" ? Tube : n == "finA" ? Fin : null, new EditorInHand(Fin), candidate, new Pose(new Vec3(0.625, 0.3, 0.2), Quat.Identity), null, Vec3.UnitY);
        Assert.Equal(2, result.LandedRoots.Count);
        Assert.True(draft.TryGetEntry(result.LandedRoots[0], out var primary));
        Assert.True(draft.TryGetEntry(result.LandedRoots[1], out var twin));
        Assert.Equal(-1, primary.MirrorAxis);
        Assert.InRange(twin.MirrorAxis, 0, 2);
        Assert.Equal(2, draft.GetGroupMembers(primary.EntryId).Count);
        // The snapshot (what flight and the harness read) carries it.
        var parts = draft.Snapshot().Parts;
        Assert.Equal(-1, parts.First(p => p.PartInstanceId == primary.EntryId).MirrorAxis);
        Assert.Equal(twin.MirrorAxis, parts.First(p => p.PartInstanceId == twin.EntryId).MirrorAxis);

        // A flipped part negates its own axis in the points the physics reads (the mass point), and an unflipped one does not.
        var part = new CraftAssemblyPart("a", "x", new Pose(new Vec3(1, 2, 3), Quat.Identity), 100.0, CoMOffset: new Vec3(0.2, 0.3, 0.4), MirrorAxis: 2);
        Assert.Equal(new Vec3(0.2, 0.3, -0.4), part.Flipped(new Vec3(0.2, 0.3, 0.4)));
        Assert.Equal(new Vec3(1.2, 2.3, 2.6), part.MassPoint);
        var plain = part with { MirrorAxis = -1 };
        Assert.Equal(new Vec3(1.2, 2.3, 3.4), plain.MassPoint);
    }

    [Fact]
    public void A_part_on_one_of_a_radial_pair_is_carried_to_the_other_as_the_exact_reflection()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        var rootId = draft.PlaceRoot("tubeA");
        draft.ToolMethod = EditorSymmetryMethod.Radial;
        draft.RadialCount = 2;
        Func<string, PartDefinition?> lookup = n => n == "tubeA" ? Tube : n == "finA" ? Fin : null;
        var surface = Tube.GetAttachmentNodes().First(n => n.Key == "node_attach");
        var wings = EditorPlacement.Commit(draft, lookup, new EditorInHand(Tube), new EditorCandidate(rootId, surface, surface, Surface: true), new Pose(new Vec3(0.625, 0.3, 0.2), Quat.Identity), null, Vec3.UnitY);
        Assert.Equal(2, wings.LandedRoots.Count);
        // A fin on the face of the first wing, off the wing's own centre, with Radial 2x: the second wing gets its mirror image.
        var finPose = new Pose(new Vec3(1.2, 0.5, 0.45), Quat.FromAxisAngle(Vec3.UnitZ, -System.Math.PI / 2.0));
        var fin = EditorPlacement.Commit(draft, lookup, new EditorInHand(Fin), new EditorCandidate(wings.LandedRoots[0], surface, Fin.GetAttachmentNodes().First(n => n.Key == "node_attach"), Surface: true), finPose, null, Vec3.UnitY);
        Assert.Equal(2, fin.LandedRoots.Count);
        Assert.True(draft.TryGetEntry(fin.LandedRoots[0], out var a));
        Assert.True(draft.TryGetEntry(fin.LandedRoots[1], out var b));
        Assert.Equal(-1, a.MirrorAxis);
        Assert.InRange(b.MirrorAxis, 0, 2);
        var plane = (b.AssemblyPose.Position - a.AssemblyPose.Position).Normalized;
        var mid = (b.AssemblyPose.Position + a.AssemblyPose.Position) * 0.5;
        foreach (var p in Probes)
        {
            var want = Reflect(a.AssemblyPose.Position + a.AssemblyPose.Rotation.Rotate(p), mid, plane);
            var got = b.AssemblyPose.Position + b.AssemblyPose.Rotation.Rotate(Negate(p, b.MirrorAxis));
            Assert.True((want - got).Magnitude < 1e-9, $"probe {p.X},{p.Y},{p.Z} is {(want - got).Magnitude:E2} m from the reflection");
        }
        // And the plane is the wings' own: it holds the fuselage's axis, as the pair's does.
        draft.TryGetEntry(wings.LandedRoots[0], out var w0);
        draft.TryGetEntry(wings.LandedRoots[1], out var w1);
        var pairPlane = (w1.AssemblyPose.Position - w0.AssemblyPose.Position).Normalized;
        Assert.True((plane - pairPlane).Magnitude < 1e-9 || (plane + pairPlane).Magnitude < 1e-9, "the fin's mirror plane is the wings' mirror plane");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Flip_axis_round_trips_through_the_craft_file_and_a_file_without_mir_loads_unflipped()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        var tubeId = draft.PlaceRoot("tubeA");
        draft.ToolMethod = EditorSymmetryMethod.Radial;
        draft.RadialCount = 2;
        var candidate = new EditorCandidate(tubeId, Tube.GetAttachmentNodes().First(n => n.Key == "node_attach"), Fin.GetAttachmentNodes().First(n => n.Key == "node_attach"), Surface: true);
        var result = EditorPlacement.Commit(draft, n => n == "tubeA" ? Tube : n == "finA" ? Fin : null, new EditorInHand(Fin), candidate, new Pose(new Vec3(0.625, 0.3, 0.2), Quat.Identity), null, Vec3.UnitY);
        draft.TryGetEntry(result.LandedRoots[1], out var twin);
        var catalogue = PartCatalogue.FromText(
            "PART\n{\n name = tubeA\n rescaleFactor = 1\n node_stack_top = 0,1,0,0,1,0,1\n node_stack_bottom = 0,-1,0,0,-1,0,1\n node_attach = 0.625,0,0,1,0,0,1\n attachRules = 1,1,1,1,0\n mass = 0.1\n}\n"
            + "PART\n{\n name = finA\n rescaleFactor = 1\n node_attach = 0,0,0,1,0,0\n attachRules = 0,1,0,1,1\n mass = 0.05\n}\n");
        var written = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "flip");
        // The file the player's save carries: each PART's own mir.
        var axes = written.Parts.Select(p => p.MirrorAxis).ToList();
        Assert.Equal(3, axes.Count);
        Assert.Equal(-1, axes[0]);
        Assert.Equal(-1, axes[1]);
        Assert.Equal(twin.MirrorAxis, axes[2]);
        Assert.Equal(new[] { "1,1,1", "1,1,1" }, written.Parts.Take(2).Select(p => p.GetFirst("mir")!));
        // A file whose parts all say 1,1,1 (or say nothing) is not flipped.
        Assert.Equal(-1, CraftDocument.Parse("ship = x\nPART\n{\n part = finA_1\n pos = 0,0,0\n rot = 0,0,0,1\n mir = 1,1,1\n}\nPART\n{\n part = finA_2\n pos = 0,0,0\n rot = 0,0,0,1\n}\n").Parts[0].MirrorAxis);
        Assert.Equal(-1, CraftDocument.Parse("ship = x\nPART\n{\n part = finA_2\n pos = 0,0,0\n rot = 0,0,0,1\n}\n").Parts[0].MirrorAxis);
        // Flight carries it: the part list built from the file names the flip.
        var assembly = CraftAssembly.Build(written, catalogue);
        Assert.Equal(twin.MirrorAxis, assembly.Parts[2].MirrorAxis);
    }

}
