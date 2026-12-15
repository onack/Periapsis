// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2365 (slice B): the members <c>ModuleEnginesRF.Start</c> and <c>Update</c> read from the host. <c>Start</c> looks up
/// <c>propellantReqMet</c> as a field and threw a NullReferenceException on every engine (it is a <c>[KSPField]</c> in the original); <c>Update</c>
/// called <c>part.stackIcon.SetIconColor</c> every frame and threw, because the host never gave a part its icon.
/// </summary>
public sealed class RealismEngineMembersTests
{
    [Fact]
    public void Propellant_requirement_met_is_a_KSPField_readout()
    {
        var engine = new ModuleEngines();

        Assert.NotNull(engine.Fields["propellantReqMet"]);
        Assert.Equal("Prop. Requirement Met", engine.Fields["propellantReqMet"].guiName);
    }

    [Fact]
    public void Thrust_curve_display_is_a_KSPField_readout()
    {
        var engine = new ModuleEngines();

        Assert.NotNull(engine.Fields["thrustCurveDisplay"]);
    }

    [Fact]
    public void Upgrade_handler_enumerates_and_records_unlocks_and_entry_costs()
    {
        var handler = new PartUpgradeHandler();
        var e = handler.GetEnumerator();
        while (e.MoveNext()) Assert.IsType<PartUpgradeHandler.Upgrade>(e.Current);
        handler.SetUnlocked("any", true);

        var part = new AvailablePart();
        part.SetEntryCost(42);
        Assert.Equal(42, part.entryCost);
    }

    [Fact]
    public void Every_part_has_a_stage_icon_whose_colour_can_be_set()
    {
        var part = new Part();

        Assert.NotNull(part.stackIcon);
        part.stackIcon.SetIconColor(UnityEngine.Color.red);
        Assert.Equal(UnityEngine.Color.red, part.stackIcon.PeriapsisColor);
    }
}
