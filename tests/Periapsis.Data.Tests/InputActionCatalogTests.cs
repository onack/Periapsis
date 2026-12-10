// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

public class InputActionCatalogTests
{
    #region Structure

    [Fact]
    public void All_IsNotEmpty_AndMatchesTheAuditedTotal()
    {
        // Pinned deliberately. The catalog was built from a line-by-line audit of every input poll site
        // in unity/Assets (plan 032d), so a change in this number means an action was added or dropped
        // and that should be a conscious edit to this test, not a silent drift. 72 -> 72: plan 056
        // added flight.quicksave + flight.quickload, removed flight.dev_spawn_docking_pair +
        // debug.toggle_com_markers — net zero. 72 -> 76: plan 071c added the crew context
        // (crew.go_outside, crew.board, crew.plant_flag, crew.take_control).
        // 76 -> 77: plan 072c added flight.gear.
        // 77 -> 71: the debug surface mode (plan 007) was removed with its six eva.* actions.
        // 71 -> 72: plan 196 added crew.eva_chute.
        // 72 -> 73: plan 214 added crew.grab_ladder.
        // 73 -> 74: plan 340 added flight.lights.
        // 74 -> 84: plan 358 added the person's own keys (crew.eva_forward/back/left/right/yaw_left/yaw_right/up/down/jump) and crew.toggle_jetpack.
        // 84 -> 95: plan 375 added flight.action_group_01..10 and flight.abort.
        // 95 -> 96: plan 395 added crew.eva_lamp (U) and moved crew.plant_flag to G.
        // 96 -> 97: plan 403 added camera.cycle_iva (C).
        // 98 -> 97 (later counts: see the catalog): plan 1451 removed flight.dock_with_target.
        Assert.Equal(97, InputActionCatalog.All.Count);
    }

    [Fact]
    public void EveryId_IsUnique()
    {
        var ids = InputActionCatalog.All.Select(a => a.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryId_IsNamespacedByItsContext()
    {
        foreach (var action in InputActionCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(action.Id), "action with empty id");
            Assert.Contains(".", action.Id);
            Assert.StartsWith(action.Context + ".", action.Id, StringComparison.Ordinal);
            Assert.Contains(action.Context, InputActionCatalog.Contexts);
        }
    }

    [Fact]
    public void EveryContextIsUsed_AndContextsAreDeclaredOnce()
    {
        Assert.Equal(
            InputActionCatalog.Contexts.Count,
            InputActionCatalog.Contexts.Distinct(StringComparer.Ordinal).Count());

        foreach (var context in InputActionCatalog.Contexts)
        {
            Assert.True(
                InputActionCatalog.ByContext(context).Any(),
                $"context '{context}' is declared but has no actions");
        }

        // And nothing lives outside the declared contexts.
        var undeclared = InputActionCatalog.All
            .Select(a => a.Context)
            .Distinct(StringComparer.Ordinal)
            .Except(InputActionCatalog.Contexts)
            .ToList();
        Assert.Empty(undeclared);
    }

    [Fact]
    public void ByContext_PartitionsAll_WithNoOverlapOrOmission()
    {
        var partitioned = InputActionCatalog.Contexts
            .SelectMany(c => InputActionCatalog.ByContext(c))
            .Select(a => a.Id)
            .ToList();

        Assert.Equal(InputActionCatalog.All.Count, partitioned.Count);
        Assert.Equal(
            InputActionCatalog.All.Select(a => a.Id).OrderBy(x => x, StringComparer.Ordinal),
            partitioned.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryEntry_HasADisplayNameAndADefaultKey()
    {
        foreach (var action in InputActionCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(action.DisplayName), $"{action.Id} has no display name");
            Assert.False(string.IsNullOrWhiteSpace(action.DefaultKeyName), $"{action.Id} has no default key");
        }
    }

    [Fact]
    public void NoRemappableAction_DefaultsToNone()
    {
        // Key.None is a real enum member (value 0). An action defaulting to it would be unbindable in
        // practice and the facade must never hand it to a call site.
        foreach (var action in InputActionCatalog.All.Where(a => a.Remappable))
        {
            Assert.NotEqual("None", action.DefaultKeyName);
        }
    }

    #endregion

    #region Frozen bindings

    [Fact]
    public void OnlyTheSixAuditedBindings_AreFrozen()
    {
        // Anything frozen shows in the pane as a greyed row with a reason, so freezing something new is
        // a player-visible reduction in what can be remapped. This must be a deliberate edit.
        var frozen = InputActionCatalog.All.Where(a => !a.Remappable).Select(a => a.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();

        var expected = new[]
        {
            "editor.cancel_gizmo_drag",
            "editor.cancel_placement",
            "editor.clear_gizmo_selection",
            "freecam.fast_move",
            "ui.close_craft_picker",
            "ui.toggle_pause",
        };

        Assert.Equal(expected, frozen);
    }

    [Fact]
    public void EveryFrozenBinding_CarriesAReasonToShowThePlayer()
    {
        foreach (var action in InputActionCatalog.All.Where(a => !a.Remappable))
        {
            Assert.False(
                string.IsNullOrWhiteSpace(action.NotRemappableReason),
                $"{action.Id} is frozen but gives no reason to display");
        }
    }

    [Fact]
    public void EveryRemappableBinding_HasNoReason()
    {
        foreach (var action in InputActionCatalog.All.Where(a => a.Remappable))
        {
            Assert.Null(action.NotRemappableReason);
        }
    }

    [Fact]
    public void ThrottleUp_IsRemappable_EvenThoughItDefaultsToAShiftKey()
    {
        // The one deliberate exception among shift-defaulting actions: it is a primary continuous
        // action, not a qualifier. If someone freezes it because "LeftShift is a modifier", this fails.
        var throttleUp = InputActionCatalog.Find("flight.throttle_up");

        Assert.NotNull(throttleUp);
        Assert.Equal("LeftShift", throttleUp!.DefaultKeyName);
        Assert.True(throttleUp.Remappable);
    }

    #endregion

    #region Cross-context key sharing

    /// <summary>
    /// The keys that two or three different scripts bind today. They are safe ONLY because the action IDs
    /// are namespaced per context. If someone ever collapses the contexts into one flat namespace these
    /// become live conflicts, so this test asserts the sharing exists rather than asserting it away —
    /// it is the guard on the decision, not a restatement of the data.
    /// </summary>
    [Theory]
    [InlineData("G", "debug.toggle_shrouds", "flight.gear", "crew.plant_flag")]
    [InlineData("R", "flight.toggle_rcs", "editor.symmetry_toggle_method", "crew.toggle_jetpack")]
    [InlineData("X", "flight.throttle_cut", "editor.symmetry_cycle_count", null)]
    public void SharedKeys_AreBoundByDifferentContexts(string keyName, string idA, string idB, string? idC)
    {
        var a = InputActionCatalog.Find(idA);
        var b = InputActionCatalog.Find(idB);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(keyName, a!.DefaultKeyName);
        Assert.Equal(keyName, b!.DefaultKeyName);
        Assert.NotEqual(a.Context, b.Context);

        var expected = new List<string> { idA, idB };
        if (idC is not null)
        {
            var c = InputActionCatalog.Find(idC);
            Assert.NotNull(c);
            Assert.Equal(keyName, c!.DefaultKeyName);
            Assert.NotEqual(a.Context, c.Context);
            Assert.NotEqual(b.Context, c.Context);
            expected.Add(idC);
        }

        // And every action that defaults to this key is accounted for by the expected set.
        var allWithKey = InputActionCatalog.All
            .Where(x => x.DefaultKeyName == keyName)
            .Select(x => x.Id)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(expected.OrderBy(x => x, StringComparer.Ordinal), allWithKey);
    }

    [Fact]
    public void WithinAContext_AKeyMayRepeatOnlyWhenEveryBindingOfItIsFrozen()
    {
        // Sharing a key ACROSS contexts is intended and is what the namespacing buys. Sharing one
        // WITHIN a context is only safe when none of the sharers can be remapped, because two
        // remappable actions on one key would fire together and the player could not separate them.
        //
        // The sanctioned cases are all the frozen Escape bindings: PlacementController polls Escape
        // twice and disambiguates on _state (:234 Idle, :254 Placing), EditorOffsetGizmo only reads it
        // while dragging (:134), and SettingsUI/CraftPickerUI coordinate through EscapeConsumedFrame.
        foreach (var context in InputActionCatalog.Contexts)
        {
            var shared = InputActionCatalog.ByContext(context)
                .GroupBy(a => a.DefaultKeyName, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var group in shared)
            {
                Assert.True(
                    group.All(a => !a.Remappable),
                    $"context '{context}' binds {group.Key} to {group.Count()} actions and at least one is remappable: " +
                    string.Join(", ", group.Where(a => a.Remappable).Select(a => a.Id)));
            }
        }
    }

    [Fact]
    public void TheOnlyRepeatedKeysWithinAContext_AreTheFrozenEscapes()
    {
        // Pins the actual shape so a new same-context duplicate is a deliberate edit, not a drift.
        var repeated = InputActionCatalog.Contexts
            .SelectMany(c => InputActionCatalog.ByContext(c)
                .GroupBy(a => a.DefaultKeyName, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => c + ":" + g.Key))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(new[] { "editor:Escape", "ui:Escape" }, repeated);
    }

    #endregion

    #region Multi-key actions

    [Theory]
    [InlineData("flight.warp_faster", "flight.warp_faster_alt", "Period", "NumpadPeriod")]
    [InlineData("flight.warp_reset", "flight.warp_reset_alt", "Slash", "NumpadDivide")]
    public void WarpActions_KeepBothTheirPhysicalKeys(
        string primaryId, string alternateId, string primaryKey, string alternateKey)
    {
        // DemoFreePlayHost.cs:799 and :801 each accept two keys. A single-Key lookup would have dropped
        // the numpad alternative silently, so both are catalogued and the call site keeps polling both.
        var primary = InputActionCatalog.Find(primaryId);
        var alternate = InputActionCatalog.Find(alternateId);

        Assert.NotNull(primary);
        Assert.NotNull(alternate);
        Assert.Equal(primaryKey, primary!.DefaultKeyName);
        Assert.Equal(alternateKey, alternate!.DefaultKeyName);
        Assert.Equal(primary.Context, alternate.Context);
        Assert.True(primary.Remappable);
        Assert.True(alternate.Remappable);
    }

    #endregion

    #region Developer actions

    [Fact]
    public void DeveloperActions_AreExactlyTheAuditedFixturesAndCheats()
    {
        var dev = InputActionCatalog.All.Where(a => a.IsDeveloperAction).Select(a => a.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();

        Assert.Equal(
            new[]
            {
                "flight.dev_infinite_propellant",
                "flight.dev_dump_torque",
                "flight.dev_toggle_csv_log",
            }.OrderBy(x => x, StringComparer.Ordinal),
            dev);
    }

    [Fact]
    public void QuicksaveAndQuickload_AreFlightActions_OnF5AndF9()
    {
        var quicksave = InputActionCatalog.Find("flight.quicksave");
        var quickload = InputActionCatalog.Find("flight.quickload");

        Assert.NotNull(quicksave);
        Assert.NotNull(quickload);
        Assert.Equal("F5", quicksave!.DefaultKeyName);
        Assert.Equal("F9", quickload!.DefaultKeyName);
        Assert.Equal("flight", quicksave.Context);
        Assert.Equal("flight", quickload.Context);
        Assert.False(quicksave.IsDeveloperAction);
        Assert.False(quickload.IsDeveloperAction);
    }

    #endregion

    #region Lookup

    [Fact]
    public void Find_ReturnsNullForUnknownAndBlankIds()
    {
        Assert.Null(InputActionCatalog.Find(null));
        Assert.Null(InputActionCatalog.Find(""));
        Assert.Null(InputActionCatalog.Find("   "));
        Assert.Null(InputActionCatalog.Find("flight.does_not_exist"));
        Assert.Null(InputActionCatalog.DefaultKeyNameFor("flight.does_not_exist"));
    }

    [Fact]
    public void Find_IsCaseSensitive()
    {
        // IDs are matched ordinally. A settings file whose key casing drifted must fall back to the
        // catalog default rather than half-match.
        Assert.NotNull(InputActionCatalog.Find("flight.stage"));
        Assert.Null(InputActionCatalog.Find("Flight.Stage"));
    }

    [Fact]
    public void DefaultKeyNameFor_MatchesTheEntry()
    {
        foreach (var action in InputActionCatalog.All)
        {
            Assert.Equal(action.DefaultKeyName, InputActionCatalog.DefaultKeyNameFor(action.Id));
        }
    }

    #endregion
}
