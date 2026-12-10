// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 719: a part held at any symmetry count over a member of a symmetry group goes onto every member of the group.</summary>
public class EditorGroupCount719Tests
{
    [Theory]
    [InlineData(EditorSymmetryMethod.Mirror, EditorSymmetryMethod.Mirror, 4)]
    [InlineData(EditorSymmetryMethod.Mirror, EditorSymmetryMethod.Mirror, 2)]
    [InlineData(EditorSymmetryMethod.Mirror, EditorSymmetryMethod.Radial, 2)]
    public void A_held_part_takes_the_groups_count_whatever_the_tool_holds(EditorSymmetryMethod groupMethod, EditorSymmetryMethod toolMethod, int toolCount)
    {
        var draft = new EditorAssemblyDraft(EditorFacility.VAB);
        draft.PlaceRoot("tankA");
        var a = draft.PlaceFree("tankA", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var b = draft.PlaceFree("tankA", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { a, b }, groupMethod);
        draft.ToolMethod = toolMethod;
        draft.RadialCount = toolCount;
        var copies = EditorSymmetryCopies.Collect(draft, a, true, new Pose(new Vec3(1, 1, 0), Quat.Identity), Vec3.UnitY, null, true, new Vec3(1, 0, 0));
        var copy = Assert.Single(copies);
        Assert.Equal(b, copy.DestParentId);
    }

    [Fact]
    public void One_x_over_a_group_member_places_a_single_part()
    {
        var draft = new EditorAssemblyDraft(EditorFacility.VAB);
        draft.PlaceRoot("tankA");
        var a = draft.PlaceFree("tankA", new Pose(new Vec3(1, 0, 0), Quat.Identity));
        var b = draft.PlaceFree("tankA", new Pose(new Vec3(-1, 0, 0), Quat.Identity));
        draft.FormGroup(new[] { a, b }, EditorSymmetryMethod.Mirror);
        draft.ToolMethod = EditorSymmetryMethod.Mirror;
        draft.RadialCount = 1;
        Assert.Empty(EditorSymmetryCopies.Collect(draft, a, true, new Pose(new Vec3(1, 1, 0), Quat.Identity), Vec3.UnitY, null, true, new Vec3(1, 0, 0)));
    }
}
