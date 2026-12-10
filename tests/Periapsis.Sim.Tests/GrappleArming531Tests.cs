// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 531: a grapple claw is shielded (disarmed) until armed; only an armed claw may latch. Arm / Disarm ride on the animate module.</summary>
public class GrappleArming531Tests
{
    private const string Parts = """
        PART
        {
            name = test.claw
            mass = 0.3
            MODULE
            {
                name = ModuleGrappleNode
                nodeTransformName = ArticulatedCap
            }
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Deploy
                startEventGUIName = Arm
                endEventGUIName = Disarm
                actionGUIName = Toggle Arming
            }
        }
        PART
        {
            name = test.bay
            mass = 0.5
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Open
            }
        }
        """;

    [Fact]
    public void A_claw_with_the_animate_module_is_armable_and_a_bay_is_not()
    {
        var cat = PartCatalogue.FromText(Parts);
        Assert.True(AnimateGenericDeploy.IsArmable(cat.ByName["test_claw"]));
        Assert.False(AnimateGenericDeploy.IsArmable(cat.ByName["test_bay"]));
        Assert.False(AnimateGenericDeploy.IsEditorOpenable(cat.ByName["test_claw"])); // plans 521/529 keep it out of the editor row
    }

    [Fact]
    public void The_button_reads_Arm_when_shielded_and_Disarm_when_armed()
    {
        var def = PartCatalogue.FromText(Parts).ByName["test_claw"];
        Assert.Equal("Arm", AnimateGenericDeploy.ButtonLabel(def, atFullTime: false));
        Assert.Equal("Disarm", AnimateGenericDeploy.ButtonLabel(def, atFullTime: true));
    }

    [Fact]
    public void A_shielded_claw_does_not_latch_and_an_armed_one_does()
    {
        Assert.False(AnimateGenericDeploy.IsArmed(AnimateGenericDeploy.StateForAnimTime(0.0, toggleable: true)));
        Assert.True(AnimateGenericDeploy.IsArmed(AnimateGenericDeploy.StateForAnimTime(1.0, toggleable: true)));
        Assert.False(AnimateGenericDeploy.IsArmed(new DeployState(DeployPhase.Extending, 0.4))); // still arming

        // The armed state is saved as the animation time and read back still armed.
        var armed = AnimateGenericDeploy.StateForAnimTime(1.0, toggleable: true);
        var back = AnimateGenericDeploy.StateForAnimTime(AnimateGenericDeploy.AnimTimeOf(armed), toggleable: true);
        Assert.True(AnimateGenericDeploy.IsArmed(back));
    }
}
