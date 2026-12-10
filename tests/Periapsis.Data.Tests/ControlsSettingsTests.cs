// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Xunit;
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

public class ControlsSettingsTests
{
    #region Empty / defaults

    [Fact]
    public void Empty_and_a_new_instance_have_no_overrides()
    {
        var controls = ControlsSettings.Empty;

        Assert.True(controls.IsEmpty);
        Assert.Equal(0, controls.Count);
        Assert.Empty(controls.Bindings);

        var fresh = new ControlsSettings();
        Assert.True(fresh.IsEmpty);
        Assert.False(fresh.TryGetKeyName("flight.pitch_up", out _));
    }

    [Fact]
    public void TryGetKeyName_AbsentAction_ReturnsFalse()
    {
        // Absent means "use the catalog default", not "unbound" — a saved file only ever holds
        // overrides, so an action added in a later build resolves to its default automatically.
        var controls = ControlsSettings.Empty.WithBinding("flight.pitch_up", "I");

        Assert.True(controls.TryGetKeyName("flight.pitch_up", out var key));
        Assert.Equal("I", key);
        Assert.False(controls.TryGetKeyName("flight.pitch_down", out _));
        Assert.True(controls.IsRemapped("flight.pitch_up"));
        Assert.False(controls.IsRemapped("flight.pitch_down"));
    }

    [Fact]
    public void TryGetKeyName_NullOrWhitespaceAction_ReturnsFalseRatherThanThrowing()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.pitch_up", "I");

        Assert.False(controls.TryGetKeyName(null!, out _));
        Assert.False(controls.TryGetKeyName("   ", out _));
    }

    #endregion

    #region WithBinding / WithoutBinding

    [Fact]
    public void WithBinding_DoesNotMutateTheOriginal()
    {
        var original = ControlsSettings.Empty;
        var rebound = original.WithBinding("flight.pitch_up", "I");

        Assert.True(original.IsEmpty);
        Assert.False(original.TryGetKeyName("flight.pitch_up", out _));
        Assert.Equal(1, rebound.Count);
    }

    [Fact]
    public void WithBinding_PreservesOtherOverrides()
    {
        var controls = ControlsSettings.Empty
            .WithBinding("flight.pitch_up", "I")
            .WithBinding("flight.pitch_down", "K")
            .WithBinding("camera.toggle_map", "N");

        Assert.Equal(3, controls.Count);
        Assert.Equal("I", Get(controls, "flight.pitch_up"));
        Assert.Equal("K", Get(controls, "flight.pitch_down"));
        Assert.Equal("N", Get(controls, "camera.toggle_map"));
    }

    [Fact]
    public void WithBinding_SameActionTwice_KeepsTheLastKey()
    {
        var controls = ControlsSettings.Empty
            .WithBinding("flight.pitch_up", "I")
            .WithBinding("flight.pitch_up", "ArrowUp");

        Assert.Equal(1, controls.Count);
        Assert.Equal("ArrowUp", Get(controls, "flight.pitch_up"));
    }

    [Fact]
    public void WithoutBinding_DropsOnlyThatAction()
    {
        var controls = ControlsSettings.Empty
            .WithBinding("flight.pitch_up", "I")
            .WithBinding("flight.pitch_down", "K");

        var after = controls.WithoutBinding("flight.pitch_up");

        // The original must be untouched — these are copy-on-write value objects, and the remap UI
        // holds one as "the bindings before my change".
        Assert.Equal(2, controls.Count);
        Assert.Equal(1, after.Count);
        Assert.False(after.TryGetKeyName("flight.pitch_up", out _));
        Assert.Equal("K", Get(after, "flight.pitch_down"));
    }

    [Fact]
    public void WithoutBinding_ActionThatWasNotOverridden_ReturnsSameInstance()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.pitch_up", "I");

        var after = controls.WithoutBinding("camera.toggle_map");

        Assert.Same(controls, after);
    }

    [Fact]
    public void WithoutBinding_LastOverride_ReturnsEmpty()
    {
        var controls = ControlsSettings.Empty.WithBinding("flight.pitch_up", "I");

        var after = controls.WithoutBinding("flight.pitch_up");

        Assert.True(after.IsEmpty);
        Assert.Same(ControlsSettings.Empty, after);
    }

    [Fact]
    public void ResetToDefaults_DropsEveryOverride()
    {
        var controls = ControlsSettings.Empty
            .WithBinding("flight.pitch_up", "I")
            .WithBinding("camera.toggle_map", "N");

        var reset = controls.ResetToDefaults();

        Assert.True(reset.IsEmpty);
        // The original must be untouched.
        Assert.Equal(2, controls.Count);
    }

    [Fact]
    public void WithBinding_RejectsNullOrWhitespace()
    {
        var controls = ControlsSettings.Empty;

        // Guard.ThrowIfNullOrWhiteSpace throws a plain ArgumentException for both the null and the
        // whitespace case, so neither is asserted as ArgumentNullException.
        Assert.Throws<ArgumentException>(() => controls.WithBinding(null!, "I"));
        Assert.Throws<ArgumentException>(() => controls.WithBinding("  ", "I"));
        Assert.Throws<ArgumentException>(() => controls.WithBinding("flight.pitch_up", null!));
        Assert.Throws<ArgumentException>(() => controls.WithBinding("flight.pitch_up", "  "));
    }

    #endregion

    #region FromBindings

    [Fact]
    public void FromBindings_Null_or_only_blank_entries_ReturnsEmpty()
    {
        Assert.Same(ControlsSettings.Empty, ControlsSettings.FromBindings(null));

        var source = new Dictionary<string, string> { [""] = "K", ["flight.stage"] = "" };
        Assert.Same(ControlsSettings.Empty, ControlsSettings.FromBindings(source));
    }

    [Fact]
    public void FromBindings_CopiesTheSourceSoLaterMutationCannotLeakIn()
    {
        var source = new Dictionary<string, string> { ["flight.pitch_up"] = "I" };

        var controls = ControlsSettings.FromBindings(source);
        source["flight.pitch_down"] = "K";
        source["flight.pitch_up"] = "CHANGED";

        Assert.Equal(1, controls.Count);
        Assert.Equal("I", Get(controls, "flight.pitch_up"));
        Assert.False(controls.TryGetKeyName("flight.pitch_down", out _));
    }

    [Fact]
    public void FromBindings_DropsBlankKeysAndValuesInsteadOfStoringThem()
    {
        // A hand-edited or damaged file can contain an entry whose key or value is blank. Storing it
        // would install a binding that resolves to nothing, which is worse than ignoring it.
        var source = new Dictionary<string, string>
        {
            ["flight.pitch_up"] = "I",
            [""] = "K",
            ["   "] = "L",
            ["flight.pitch_down"] = "",
            ["flight.stage"] = "   ",
        };

        var controls = ControlsSettings.FromBindings(source);

        Assert.Equal(1, controls.Count);
        Assert.Equal("I", Get(controls, "flight.pitch_up"));
    }

    [Fact]
    public void FromBindings_TrimsSurroundingWhitespace()
    {
        var source = new Dictionary<string, string> { ["  flight.pitch_up  "] = "  I  " };

        var controls = ControlsSettings.FromBindings(source);

        Assert.Equal("I", Get(controls, "flight.pitch_up"));
    }

    #endregion

    private static string Get(ControlsSettings controls, string actionId)
    {
        Assert.True(controls.TryGetKeyName(actionId, out var key), $"expected an override for {actionId}");
        return key;
    }
}
