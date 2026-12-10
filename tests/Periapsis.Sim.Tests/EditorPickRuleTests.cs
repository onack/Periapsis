// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1717: the editor's click rule. Alt-picking any connected part takes the whole craft, as the root does; the other cases keep their old meaning.</summary>
public class EditorPickRuleTests
{
    private static EditorClickPick Pick(bool place = true, bool gizmo = true, bool connected = true, bool root = false, bool shift = false, bool alt = false) =>
        EditorPickRule.ClickPick(place, gizmo, connected, root, shift, alt);

    [Fact]
    public void PlainClickOnTheRootTakesTheWholeCraft()
    {
        Assert.Equal(EditorClickPick.WholeCraft, Pick(root: true));
    }

    [Fact]
    public void PlainClickOnAnAttachedPartTakesItsBranch_and_AltClickOnItTakesTheWholeCraft()
    {
        Assert.Equal(EditorClickPick.Branch, Pick());
        Assert.Equal(EditorClickPick.WholeCraft, Pick(alt: true));
    }

    [Fact]
    public void AltClickOnAParkedPartTakesItsLooseAssemblyNotTheCraft()
    {
        Assert.Equal(EditorClickPick.Branch, Pick(connected: false, alt: true));
    }

    [Fact]
    public void ShiftIsStillTheCopyAndAltDoesNotChangeIt()
    {
        Assert.Equal(EditorClickPick.Copy, Pick(shift: true));
        Assert.Equal(EditorClickPick.Copy, Pick(shift: true, alt: true));
        Assert.Equal(EditorClickPick.Copy, Pick(shift: true, root: true));
    }

    [Fact]
    public void MoveAndRotateToolsSelectAConnectedPartWhetherOrNotAltIsHeld()
    {
        Assert.Equal(EditorClickPick.Select, Pick(place: false));
        Assert.Equal(EditorClickPick.Select, Pick(place: false, alt: true));
        Assert.Equal(EditorClickPick.Select, Pick(place: false, root: true));
    }

    [Fact]
    public void MoveToolWithoutGizmoPicksLikeThePlaceTool()
    {
        Assert.Equal(EditorClickPick.Branch, Pick(place: false, gizmo: false));
        Assert.Equal(EditorClickPick.WholeCraft, Pick(place: false, gizmo: false, alt: true));
        // The move tool picks a parked part as its loose assembly, alt or not.
        Assert.Equal(EditorClickPick.Branch, Pick(place: false, connected: false));
        Assert.Equal(EditorClickPick.Branch, Pick(place: false, connected: false, alt: true));
    }
}
