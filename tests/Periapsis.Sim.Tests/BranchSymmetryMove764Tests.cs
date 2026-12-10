// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 764: after a symmetric part with a symmetric child is picked up and placed again, the child's symmetry copies go to the other side's child.</summary>
public class BranchSymmetryMove764Tests
{
    private static PartDefinition Part(string name) =>
        PartDefinition.Parse($"PART\n{{\n name = {name}\n rescaleFactor = 1\n node_attach = 0.625,0,0,1,0,0,1\n attachRules = 0,1,0,1,1\n}}\n");

    private static readonly PartDefinition Tube = Part("tubeA");
    private static readonly PartDefinition Fin = Part("finA");
    private static readonly PartDefinition Elevon = Part("elevonA");

    private static PartDefinition? Lookup(string n) => n switch { "tubeA" => Tube, "finA" => Fin, "elevonA" => Elevon, _ => null };

    private static AttachmentNode Surface(PartDefinition p) => p.GetAttachmentNodes().First(n => n.Key == "node_attach");

    [Theory]
    [InlineData(EditorSymmetryMethod.Radial, 2)]
    [InlineData(EditorSymmetryMethod.Mirror, 2)]
    [InlineData(EditorSymmetryMethod.Mirror, 8)]
    public void Child_of_a_moved_symmetric_part_still_copies_to_the_other_side(EditorSymmetryMethod method, int count)
    {
        var draft = new EditorAssemblyDraft(EditorFacility.SPH);
        var rootId = draft.PlaceRoot("tubeA");
        draft.ToolMethod = method;
        draft.RadialCount = count;
        var wings = EditorPlacement.Commit(draft, Lookup, new EditorInHand(Tube), new EditorCandidate(rootId, Surface(Tube), Surface(Tube), Surface: true), new Pose(new Vec3(0.625, 0.3, 0.2), Quat.Identity), null, Vec3.UnitY);
        Assert.Equal(count, wings.LandedRoots.Count);
        var finPose = new Pose(new Vec3(1.2, 0.5, 0.45), Quat.FromAxisAngle(Vec3.UnitZ, -System.Math.PI / 2.0));
        var fins = EditorPlacement.Commit(draft, Lookup, new EditorInHand(Fin), new EditorCandidate(wings.LandedRoots[0], Surface(Tube), Surface(Fin), Surface: true), finPose, null, Vec3.UnitY);
        Assert.Equal(count, fins.LandedRoots.Count);

        // Pick up the inner wing (its twin and the twin's fin go), place it again a little off.
        var wing = wings.LandedRoots[0];
        Assert.True(draft.AdoptSymmetryOf(wing));
        var branch = draft.GetSubtree(wing);
        draft.DetachBranchBreakingSymmetry(wing);
        var moved = EditorPlacement.Commit(draft, Lookup, new EditorInHand(Tube, branch), new EditorCandidate(rootId, Surface(Tube), Surface(Tube), Surface: true), new Pose(new Vec3(0.625, 0.35, 0.25), Quat.Identity), null, Vec3.UnitY);
        Assert.Equal(count, moved.LandedRoots.Count);

        var newFins = draft.Entries.Where(e => e.PartName == "finA").ToList();
        Assert.Equal(count, newFins.Count);
        Assert.False(string.IsNullOrEmpty(newFins[0].SymmetryGroupId));
        Assert.Single(newFins.Select(f => f.SymmetryGroupId).Distinct());

        // An elevon on the outer fin: its copy lands on the other fin.
        var fin = newFins[0];
        var copies = EditorSymmetryCopies.Collect(draft, fin.EntryId, true, new Pose(fin.AssemblyPose.Position + new Vec3(0, 0.2, 0), fin.AssemblyPose.Rotation), Vec3.UnitY);
        Assert.Equal(count - 1, copies.Count);
        Assert.Equal(newFins.Skip(1).Select(f => f.EntryId).OrderBy(x => x), copies.Select(c => c.DestParentId).OrderBy(x => x));
    }
}
