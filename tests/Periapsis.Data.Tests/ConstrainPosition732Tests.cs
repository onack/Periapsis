// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>Plan 732: <c>FXModuleConstrainPosition</c> is read into per-pair constraints.</summary>
public class ConstrainPosition732Tests
{
    [Fact]
    public void Position_only_block_gives_one_pair_and_a_rotation_block_gives_its_own_flags_while_parts_without_one_give_none()
    {
        var def = PartDefinition.Parse(@"
PART
{
    name = jet
    MODULE
    {
        name = FXModuleConstrainPosition
        matchRotation = false
        matchPosition = true
        CONSTRAINFX
        {
            targetName = NozzlePoint
            moversName = Nozzle
        }
    }
}");
        Assert.True(ConstrainPositionData.TryParse(def, out var specs));
        var spec = Assert.Single(specs);
        Assert.Equal("NozzlePoint", spec.TargetName);
        Assert.Equal("Nozzle", spec.MoverName);
        Assert.True(spec.MatchPosition);
        Assert.False(spec.MatchRotation);

        var gear = PartDefinition.Parse(@"
PART
{
    name = gear
    MODULE
    {
        name = FXModuleConstrainPosition
        matchRotation = true
        matchPosition = false
        CONSTRAINFX
        {
            targetName = SteeringPivot
            moversName = SteeringActuator
        }
    }
}");
        Assert.True(ConstrainPositionData.TryParse(gear, out var gearSpecs));
        Assert.False(gearSpecs[0].MatchPosition);
        Assert.True(gearSpecs[0].MatchRotation);
        var none = PartDefinition.Parse("PART\n{\n    name = x\n    MODULE\n    {\n        name = ModuleGimbal\n    }\n}");
        Assert.False(ConstrainPositionData.TryParse(none, out _));
    }
}
