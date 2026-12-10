// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1496: a compound part (fuel duct, strut) is recognised by its linked-mesh module, the stock one or the one a part-replacement mod swaps in, with the mod's transform names.</summary>
public class ModdedCompoundPartTests
{
    private const string Stock = """
        PART
        {
            name = fuelLine
            module = CompoundPart
            node_attach = 0, 0, 0, 1, 0, 0
            MODULE
            {
                name = CModuleLinkedMesh
                lineObjName = obj_line
                mainAnchorName = obj_mainAnchor
                targetAnchorName = obj_targetAnchor
                anchorCapName = obj_anchorCap
                targetCapName = obj_targetCap
            }
            MODULE
            {
                name = CModuleFuelLine
            }
        }
        """;

    private const string Patched = """
        PART
        {
            name = fuelLine
            module = CompoundPart
            node_attach = 0, 0, 0, 1, 0, 0
            MODULE
            {
                name = ModuleRestockLinkedMesh
                lineObjName = line
                mainAnchorName = pipe_main_anchor
                targetAnchorName = pipe_target_anchor
                anchorCapName = pipe_main_cap
                targetCapName = pipe_target_cap
                stretchAxis = x
            }
            MODULE
            {
                name = CModuleFuelLine
            }
        }
        """;

    private const string Plain = """
        PART
        {
            name = plain
            MODULE
            {
                name = ModuleEngines
            }
        }
        """;

    private static PartDefinition One(string text) => PartCatalogue.FromText(text).Parts[0];

    [Theory]
    [InlineData(Stock, "obj_line", "obj_targetAnchor")]
    public void Recognised_by_module_with_its_own_transform_names(string text, string line, string target)
    {
        var def = One(text);
        Assert.True(LinkedMeshData.HasLinkedMesh(def));
        Assert.True(EditorCompoundLink.IsCompound(def));
        Assert.True(PartStagingEligibility.IsCompoundPart(def));
        Assert.True(LinkedMeshData.TryParse(def, out var spec));
        Assert.Equal(line, spec.LineName);
        Assert.Equal(target, spec.TargetAnchorName);
    }

    /// <summary>A part with no linked-mesh module is not compound, and neither is one whose module carries only a line name.</summary>
    [Fact]
    public void A_part_with_no_linked_mesh_module_is_not_compound()
    {
        Assert.False(EditorCompoundLink.IsCompound(One(Plain)));
        Assert.False(EditorCompoundLink.IsCompound(One("""
            PART
            {
                name = lineOnly
                MODULE
                {
                    name = SomeOtherModule
                    lineObjName = line
                }
            }
            """)));
    }

    /// <summary>
    /// Plan 2073: the ReStock linked-mesh name is no alias since plan 1728 removed the hand-written mod support, so the patched duct must be recognised by its transform keys.
    /// Otherwise it is not compound: no two-ended placement, no line pose in the editor (the static lump the owner saw).
    /// </summary>
    [Fact]
    public void A_mod_named_linked_mesh_is_compound_by_its_transform_keys()
    {
        var def = One(Patched);
        Assert.False(LinkedMeshData.IsLinkedMeshModule("ModuleRestockLinkedMesh"));
        Assert.True(EditorCompoundLink.IsCompound(def));
        Assert.True(PartStagingEligibility.IsCompoundPart(def));
        Assert.True(LinkedMeshData.TryParse(def, out var spec));
        Assert.Equal("line", spec.LineName);
        Assert.Equal("pipe_target_anchor", spec.TargetAnchorName);
        Assert.Equal("pipe_main_cap", spec.AnchorCapName);

        // Plan 2073: the patched duct still carries the fuel-line module, so the fuel graph reads its target as before.
        Assert.True(CraftAssembly.IsFuelLine(def, "fuelLine"));
    }
}
