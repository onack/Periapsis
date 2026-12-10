// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Settings;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 323: the default bindings are the original game's, read from the install's own key-binding file (<c>GameData/Squad/Controls/Qwerty.cfg</c>, the default
/// layout's file), by the position of the key (the names of <see cref="KeyNameCatalog"/> are US-layout key positions, so they are reachable on any layout).
/// </summary>
public sealed class OriginalDefaultKeys323Tests
{
    /// <summary>Catalogue action to the original's action name in <c>Qwerty.cfg</c>. Actions with no counterpart there are ours and are listed in the plan.</summary>
    private static readonly (string Action, string Original)[] FromOriginal =
    {
        ("flight.pitch_nose_down", "PITCH_DOWN"), ("flight.pitch_nose_up", "PITCH_UP"),
        ("flight.yaw_negative", "YAW_LEFT"), ("flight.yaw_positive", "YAW_RIGHT"),
        ("flight.roll_negative", "ROLL_LEFT"), ("flight.roll_positive", "ROLL_RIGHT"),
        ("flight.throttle_up", "THROTTLE_UP"), ("flight.throttle_down", "THROTTLE_DOWN"),
        ("flight.throttle_max", "THROTTLE_FULL"), ("flight.throttle_cut", "THROTTLE_CUTOFF"),
        ("flight.stage", "LAUNCH_STAGES"), ("flight.brake", "BRAKES"), ("flight.gear", "LANDING_GEAR"),
        ("flight.toggle_rcs", "RCS_TOGGLE"), ("flight.toggle_stability_assist", "SAS_TOGGLE"),
        // Plan 375: the custom action groups and the abort key.
        ("flight.action_group_01", "CustomActionGroup1"), ("flight.action_group_02", "CustomActionGroup2"), ("flight.action_group_03", "CustomActionGroup3"),
        ("flight.action_group_04", "CustomActionGroup4"), ("flight.action_group_05", "CustomActionGroup5"), ("flight.action_group_06", "CustomActionGroup6"),
        ("flight.action_group_07", "CustomActionGroup7"), ("flight.action_group_08", "CustomActionGroup8"), ("flight.action_group_09", "CustomActionGroup9"),
        ("flight.action_group_10", "CustomActionGroup10"), ("flight.abort", "AbortActionGroup"),
        // The original names the I/K pair by the opposite direction word; the letters are the same.
        ("flight.translate_up_positive", "TRANSLATE_DOWN"), ("flight.translate_up_negative", "TRANSLATE_UP"),
        ("flight.translate_right_positive", "TRANSLATE_RIGHT"), ("flight.translate_right_negative", "TRANSLATE_LEFT"),
        ("flight.translate_forward_positive", "TRANSLATE_FWD"), ("flight.translate_forward_negative", "TRANSLATE_BACK"),
        ("flight.warp_faster", "TIME_WARP_INCREASE"), ("flight.warp_slower", "TIME_WARP_DECREASE"), ("flight.warp_reset", "TIME_WARP_STOP"),
        ("flight.quicksave", "QUICKSAVE"), ("flight.quickload", "QUICKLOAD"),
        ("camera.cycle_view_mode", "CAMERA_NEXT"), ("camera.toggle_map", "MAP_VIEW_TOGGLE"),
        ("camera.cycle_craft_next", "FOCUS_NEXT_VESSEL"), ("camera.cycle_craft_previous", "FOCUS_PREV_VESSEL"),
        ("camera.zoom_in", "ZOOM_IN"), ("camera.zoom_out", "ZOOM_OUT"),
        ("crew.board", "EVA_Board"),
        // Plan 358: the person's own keys.
        // Plan 362: the owner swapped the person's turn and strafe pairs (A/D turn, Q/E strafe), so EVA_left/right and EVA_yaw_left/right are no longer compared; see Eva_turn_and_strafe_pairs_are_swapped.
        ("crew.eva_forward", "EVA_forward"), ("crew.eva_back", "EVA_back"), ("crew.eva_up", "EVA_Pack_up"), ("crew.eva_down", "EVA_Pack_down"),
        ("crew.eva_jump", "EVA_Jump"), ("crew.toggle_jetpack", "EVA_TogglePack"), ("crew.grab_ladder", "EVA_Use"), ("crew.eva_chute", "EVA_ChuteDeploy"),
        ("debug.toggle_force_overlay", "TOGGLE_FLIGHT_FORCES"),
        ("ui.toggle_pause", "PAUSE"),
    };

    private static string Neutral(string original) => original switch
    {
        "LeftControl" => "LeftCtrl",
        "KeypadPlus" => "NumpadPlus",
        "KeypadMinus" => "NumpadMinus",
        "BackQuote" => "Backquote",
        _ when original.StartsWith("Alpha", StringComparison.Ordinal) => "Digit" + original.Substring(5),
        _ => original,
    };

    private static Dictionary<string, string>? ReadOriginal()
    {
        var root = KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var text = File.ReadAllText(Path.Combine(root, "GameData", "Squad", "Controls", "Qwerty.cfg"));
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(text, @"^(?<name>[A-Za-z0-9_]+)\s*\{\s*primary\s*=\s*(?<key>\S+)", RegexOptions.Multiline))
            map.TryAdd(m.Groups["name"].Value, Neutral(m.Groups["key"].Value));
        return map;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_action_with_an_original_counterpart_defaults_to_the_original_key()
    {
        // Merged from Eva_turn_and_strafe_pairs_are_swapped_against_the_original_on_purpose (same file, same gating).
        Assert.Equal("A", InputActionCatalog.DefaultKeyNameFor("crew.eva_yaw_left"));
        Assert.Equal("D", InputActionCatalog.DefaultKeyNameFor("crew.eva_yaw_right"));
        Assert.Equal("Q", InputActionCatalog.DefaultKeyNameFor("crew.eva_left"));
        Assert.Equal("E", InputActionCatalog.DefaultKeyNameFor("crew.eva_right"));
        var original = ReadOriginal();
        if (original == null)
            return; // no install on this machine
        // The swap is a departure from the original's file: its A/D strafe and Q/E turn.
        Assert.Equal("A", original["EVA_left"]);
        Assert.Equal("Q", original["EVA_yaw_left"]);
        var wrong = new List<string>();
        foreach (var (action, name) in FromOriginal)
        {
            Assert.True(original.TryGetValue(name, out var key), $"{name} is not in Qwerty.cfg");
            var actual = InputActionCatalog.DefaultKeyNameFor(action);
            if (!string.Equals(actual, key, StringComparison.OrdinalIgnoreCase))
                wrong.Add($"{action}: {actual} but {name} is {key}");
        }
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    /// <summary>The key caps of a Nordic (ISO, Scandinavian) keyboard at the US positions whose characters differ from the US layout, for the plan's table.</summary>
    private static readonly Dictionary<string, string> NordicCapOfPosition = new()
    {
        ["Semicolon"] = "Ö", ["Quote"] = "Ä", ["LeftBracket"] = "Å", ["RightBracket"] = "¨ ^", ["Backslash"] = "' *",
        ["Backquote"] = "§ ½", ["Minus"] = "+ ?", ["Equals"] = "´ `", ["Slash"] = "- _",
    };

    [Fact]
    public void No_default_key_is_unreachable_on_a_Nordic_layout()
    {
        // Every default is a key position the Nordic ISO keyboard has: a letter, digit, function, editing, arrow, numpad or modifier key (the same position and cap), or one of the
        // nine punctuation positions whose cap differs (listed above). Because the head reads the physical position, none needs a Shift or AltGr chord or a cap that is missing.
        foreach (var action in InputActionCatalog.All)
        {
            var name = action.DefaultKeyName;
            Assert.True(KeyNameCatalog.IsKnown(name), $"{action.Id} default {name} is not a catalogue key position");
            var punctuation = name is "Semicolon" or "Quote" or "LeftBracket" or "RightBracket" or "Backslash" or "Backquote" or "Minus" or "Equals" or "Slash";
            Assert.True(!punctuation || NordicCapOfPosition.ContainsKey(name), $"{action.Id} default {name} has no known Nordic key cap");
        }
        // Merged from The_warp_reset_default_is_the_Slash_position_which_is_the_minus_key_on_a_Nordic_layout.
        Assert.Equal("Slash", InputActionCatalog.DefaultKeyNameFor("flight.warp_reset"));
        Assert.Equal("- _", NordicCapOfPosition["Slash"]);
    }
}
