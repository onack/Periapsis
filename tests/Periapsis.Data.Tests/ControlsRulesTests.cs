// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Data.Settings;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 273: the rebinding rules every head's settings screen shares.</summary>
public sealed class ControlsRulesTests
{
    [Fact]
    public void EffectiveKey_IsTheOverrideElseTheDefault()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.throttle_up", "Y");

        Assert.Equal("Y", ControlsRules.EffectiveKeyName(controls, "flight.throttle_up"));
        Assert.Equal("LeftCtrl", ControlsRules.EffectiveKeyName(controls, "flight.throttle_down"));
        Assert.Null(ControlsRules.EffectiveKeyName(controls, "flight.no_such_action"));
    }

    [Fact]
    public void RebindingToAKeyAnotherActionOfTheSameContextHolds_ReportsTheConflict()
    {
        // Stage is Space by default; binding throttle cut (X) to Space puts two flight actions on one key.
        var result = ControlsRules.Rebind(ControlsSettings.Empty, "flight.throttle_cut", "Space");

        Assert.Equal(RebindStatus.Applied, result.Status);
        Assert.NotNull(result.Conflict);
        Assert.Equal("flight.stage", result.Conflict!.Id);
        Assert.Equal("Space", result.Controls.Bindings["flight.throttle_cut"]);
        Assert.Equal("Space is also bound to Stage.", ControlsRules.ConflictMessage(result, "Space"));
    }

    [Fact]
    public void ConflictIsOnlyWithinTheContext()
    {
        // G is flight.gear and debug.toggle_shrouds, which run in different places; binding another flight action to a key a debug action holds is no conflict.
        var result = ControlsRules.Rebind(ControlsSettings.Empty, "flight.toggle_rcs", "F");

        Assert.Equal(RebindStatus.Applied, result.Status);
        Assert.Null(result.Conflict);
        // And G itself, already on both, is not a conflict for either of them as they stand.
        Assert.Null(ControlsRules.FindConflict(ControlsSettings.Empty, "flight.gear", "G"));
    }

    [Fact]
    public void ConflictSeesAnOverrideNotJustTheDefaults()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.throttle_cut", "Y");

        // Y is now throttle cut, so cycle target (Y by default, moved away) rebinding back to Y collides with it.
        var moved = ControlsRules.Rebind(controls.WithBinding("flight.cycle_target", "K"), "flight.cycle_target", "Y");

        Assert.Equal("flight.throttle_cut", moved.Conflict!.Id);
        // Throttle cut moved off its default X, so X is free; with the override dropped it is taken again.
        Assert.Null(ControlsRules.FindConflict(controls, "flight.toggle_rcs", "X"));
        Assert.Equal("flight.throttle_cut", ControlsRules.FindConflict(controls.WithoutBinding("flight.throttle_cut"), "flight.toggle_rcs", "X")!.Id);
    }

    [Fact]
    public void RebindingToTheDefaultKey_DropsTheOverride()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.throttle_up", "Y");

        var result = ControlsRules.Rebind(controls, "flight.throttle_up", "leftshift");

        Assert.Equal(RebindStatus.Applied, result.Status);
        Assert.Equal("LeftShift", result.KeyName);
        Assert.True(result.Controls.IsEmpty);
    }

    [Fact]
    public void Refusals_LeaveTheSettingsAlone()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.stage", "Enter");

        var unknownAction = ControlsRules.Rebind(controls, "flight.nope", "Y");
        var frozen = ControlsRules.Rebind(controls, "ui.toggle_pause", "P");
        var unknownKey = ControlsRules.Rebind(controls, "flight.stage", "OEM9000");
        var escape = ControlsRules.Rebind(controls, "flight.stage", "Escape");

        Assert.Equal(RebindStatus.UnknownAction, unknownAction.Status);
        Assert.Equal(RebindStatus.NotRemappable, frozen.Status);
        Assert.Equal(RebindStatus.UnknownKey, unknownKey.Status);
        Assert.Equal(RebindStatus.ReservedKey, escape.Status);
        foreach (var refused in new[] { unknownAction, frozen, unknownKey, escape })
            Assert.Same(controls, refused.Controls);
    }

    [Fact]
    public void KeyNameCatalog_HasNoDuplicatesAndCanonicalisesCase_AndEveryDefaultKeyIsKnown()
    {
        // The engines map neutral names to their own keys; a default outside the list is a binding no head could read.
        var unknown = InputActionCatalog.All.Where(a => !KeyNameCatalog.IsKnown(a.DefaultKeyName)).Select(a => a.Id + "=" + a.DefaultKeyName).ToArray();
        Assert.Empty(unknown);

        Assert.Equal(KeyNameCatalog.All.Count, KeyNameCatalog.All.Distinct(System.StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("LeftShift", KeyNameCatalog.Canonical("leftSHIFT"));
        Assert.Equal("Digit0", KeyNameCatalog.Canonical(" digit0 "));
        Assert.Null(KeyNameCatalog.Canonical("Hyper"));
        Assert.True(KeyNameCatalog.IsModifier("RightCtrl"));
        Assert.False(KeyNameCatalog.IsModifier("W"));
    }
}
