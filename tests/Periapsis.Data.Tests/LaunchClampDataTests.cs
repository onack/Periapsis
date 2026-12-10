// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Launch clamp module data (plan 078 Block A). Synthetic part configs only; the transform names are made up.
/// </summary>
public class LaunchClampDataTests
{
    private const string Parts = """
        PART
        {
            name = test.clampFull
            MODULE
            {
                name = LaunchClamp
                anim_decouple_name = testDecouple
                trf_towerPivot_name = testPivotA
                trf_towerStretch_name = testStretchA
                trf_anchor_name = testAnchorA
                trf_animationRoot_name = testRootA
            }
        }
        PART
        {
            name = test.clampSparse
            MODULE
            {
                name = LaunchClamp
                trf_anchor_name = testAnchorB
            }
        }
        PART
        {
            name = test.otherModule
            MODULE
            {
                name = ModuleWheelMotor
                anim_decouple_name = testDecoupleC
                trf_towerPivot_name = testPivotC
            }
        }
        PART
        {
            name = test.plainPart
            MODULE
            {
                name = ModuleDecouple
            }
        }
        """;

    [Fact]
    public void Reads_all_five_keys_when_present()
    {
        var byName = LaunchClampData.BuildByPartName(PartCatalogue.FromText(Parts).Parts);

        var entry = byName["test_clampFull"];
        Assert.Equal("testDecouple", entry.DecoupleAnimationName);
        Assert.Equal("testPivotA", entry.TowerPivotName);
        Assert.Equal("testStretchA", entry.TowerStretchName);
        Assert.Equal("testAnchorA", entry.AnchorName);
        Assert.Equal("testRootA", entry.AnimationRootName);
    }

    [Fact]
    public void Missing_keys_are_null()
    {
        var byName = LaunchClampData.BuildByPartName(PartCatalogue.FromText(Parts).Parts);

        var entry = byName["test_clampSparse"];
        Assert.Null(entry.DecoupleAnimationName);
        Assert.Null(entry.TowerPivotName);
        Assert.Null(entry.TowerStretchName);
        Assert.Equal("testAnchorB", entry.AnchorName);
        Assert.Null(entry.AnimationRootName);
    }

    [Fact]
    public void Parts_without_the_LaunchClamp_module_are_absent_and_other_modules_with_the_same_keys_are_ignored()
    {
        var byName = LaunchClampData.BuildByPartName(PartCatalogue.FromText(Parts).Parts);

        Assert.False(byName.ContainsKey("test_plainPart"));
        Assert.False(byName.ContainsKey("test_otherModule"));
        Assert.Equal(2, byName.Count);
    }
}
