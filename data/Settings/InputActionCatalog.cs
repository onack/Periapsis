// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Settings;

/// <summary>
/// Which controlled thing an action is read for (plan 323). A person outside and a craft are controlled one at a time, so two actions on one key never
/// apply at once when one is read only for the craft and the other only for the person (<c>B</c> brakes the craft and boards from outside).
/// </summary>
[Flags]
public enum ControlState
{
    /// <summary>Read while a craft is controlled.</summary>
    Craft = 1,

    /// <summary>Read while a person outside is controlled.</summary>
    Eva = 2,

    /// <summary>Read in both states (the default: warp, camera, and the flight axes a person's controls are built from).</summary>
    Both = Craft | Eva,
}

/// <summary>
/// One input action the game binds a key to.
/// </summary>
/// <remarks>
/// <para>
/// The action ID is namespaced by context (<c>flight.</c>, <c>camera.</c>, <c>editor.</c>, …) and
/// <see cref="Context"/> is derived from that prefix rather than stored separately, so the two cannot
/// disagree. Namespacing is what makes the cross-context key sharing safe: <c>G</c> is both
/// <c>debug.toggle_shrouds</c> and <c>flight.gear</c>, and because those are different
/// actions they can be remapped independently instead of colliding in one global table.
/// </para>
/// <para>
/// There is deliberately no trigger field (held vs edge). The same physical key is
/// <c>isPressed</c> in flight and <c>wasPressedThisFrame</c> in editor rotation, and the trigger must
/// stay at the call site that knows which it needs. Recording it here would invite someone to build a
/// lookup that returns "was pressed" and silently convert held axes into one-shot edges.
/// </para>
/// </remarks>
public sealed class InputActionDefinition
{
    internal InputActionDefinition(
        string id,
        string displayName,
        string defaultKeyName,
        bool remappable,
        string? notRemappableReason,
        bool isDeveloperAction,
        ControlState activeWhile = ControlState.Both)
    {
        ActiveWhile = activeWhile;
        Id = id;
        DisplayName = displayName;
        DefaultKeyName = defaultKeyName;
        Remappable = remappable;
        NotRemappableReason = notRemappableReason;
        IsDeveloperAction = isDeveloperAction;

        var dot = id.IndexOf('.');
        Context = dot > 0 ? id.Substring(0, dot) : string.Empty;
    }

    /// <summary>Stable, namespaced identifier, e.g. <c>flight.pitch_nose_down</c>.</summary>
    public string Id { get; }

    /// <summary>The namespace prefix of <see cref="Id"/>, e.g. <c>flight</c>.</summary>
    public string Context { get; }

    /// <summary>The controlled states the action is read in (plan 323); <see cref="ControlState.Both"/> unless it is only for a craft or only for a person.</summary>
    public ControlState ActiveWhile { get; }

    /// <summary>Player-facing label.</summary>
    public string DisplayName { get; }

    /// <summary>
    /// Default key, spelled as a <c>UnityEngine.InputSystem.Key</c> member name. Parsed on the Unity
    /// side; this assembly cannot validate it because it has no UnityEngine reference (ADR-002).
    /// </summary>
    public string DefaultKeyName { get; }

    /// <summary>Whether the settings pane offers a Remap button for this action.</summary>
    public bool Remappable { get; }

    /// <summary>Why a non-remappable action is frozen, shown to the player instead of a dead button.</summary>
    public string? NotRemappableReason { get; }

    /// <summary>
    /// True for developer fixtures and cheats. The pane groups these under their own heading so they
    /// are not presented as player controls.
    /// </summary>
    public bool IsDeveloperAction { get; }
}

/// <summary>
/// Every input action the game binds, with its default key. The authoritative catalog; player
/// overrides live separately in <see cref="ControlsSettings"/>.
/// </summary>
/// <remarks>
/// <para>
/// Defaults were read out of the source at the call sites, not copied from the previous draft of plan
/// 032d — that draft was wrong in nine places, including labelling <c>F5</c> "quickload" when
/// <c>DemoFreePlayHost.cs:548</c> binds it to <c>SpawnOrbitalDockingPair()</c>, a developer fixture.
/// Plan 056 replaced that fixture binding with <c>flight.quicksave</c> on F5 and added
/// <c>flight.quickload</c> on F9.
/// </para>
/// <para>
/// Direction words in the display names follow the sign convention stated in the source itself
/// (<c>DemoFreePlayHost.cs:697</c>: "W = nose down (positive pitch about +right)"), so a positive axis
/// is right/up/forward and a negative axis is left/down/back.
/// </para>
/// </remarks>
public static class InputActionCatalog
{
    public const string ContextFlight = "flight";
    public const string ContextCamera = "camera";
    public const string ContextFreeCamera = "freecam";
    public const string ContextCrew = "crew";
    public const string ContextEditor = "editor";
    public const string ContextDebug = "debug";
    public const string ContextUserInterface = "ui";

    /// <summary>Reason shown for bindings frozen because a modifier has no single Key value.</summary>
    public const string ReasonModifier = "Modifier — not remappable yet";

    /// <summary>Reason shown for the Escape bindings frozen to protect the frame-count handshake.</summary>
    public const string ReasonEscapeProtocol = "Shared cancel key — not remappable yet";

    /// <summary>Contexts in the order the settings pane should list them.</summary>
    public static IReadOnlyList<string> Contexts { get; } = new[]
    {
        ContextFlight,
        ContextCamera,
        ContextFreeCamera,
        ContextCrew,
        ContextEditor,
        ContextDebug,
        ContextUserInterface,
    };

    /// <summary>Every action, grouped in <see cref="Contexts"/> order.</summary>
    public static IReadOnlyList<InputActionDefinition> All { get; } = Build();

    private static readonly Dictionary<string, InputActionDefinition> ById = BuildIndex();

    /// <summary>Look an action up by ID. Null when the ID is unknown.</summary>
    public static InputActionDefinition? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        return ById.TryGetValue(id, out var definition) ? definition : null;
    }

    /// <summary>Contexts the flight scene reads at the same time (plan 323): a key shared by two actions of these, in states both are read in, is a real conflict.</summary>
    public static IReadOnlyList<string> FlightSceneContexts { get; } = new[] { ContextFlight, ContextCamera, ContextCrew };

    /// <summary>
    /// True when pressing one key could trigger both actions (plan 323): they are in the same context or both in the <see cref="FlightSceneContexts"/>, and there is a
    /// controlled state (craft or person outside) both are read in. <c>B</c> as the craft's brake and as boarding is not simultaneous: they never apply at once.
    /// </summary>
    public static bool AreSimultaneous(InputActionDefinition a, InputActionDefinition b)
    {
        var sameScene = a.Context == b.Context
            || (FlightSceneContexts.Contains(a.Context) && FlightSceneContexts.Contains(b.Context));
        return sameScene && (a.ActiveWhile & b.ActiveWhile) != 0;
    }

    /// <summary>The actions belonging to one context, in catalog order.</summary>
    public static IEnumerable<InputActionDefinition> ByContext(string context)
    {
        foreach (var definition in All)
        {
            if (definition.Context == context)
                yield return definition;
        }
    }

    /// <summary>
    /// The default key name for an action, or null when the ID is unknown. Callers that also consult
    /// <see cref="ControlsSettings"/> should prefer the override and fall back to this.
    /// </summary>
    public static string? DefaultKeyNameFor(string? id) => Find(id)?.DefaultKeyName;

    private static Dictionary<string, InputActionDefinition> BuildIndex()
    {
        var index = new Dictionary<string, InputActionDefinition>(StringComparer.Ordinal);
        foreach (var definition in All)
        {
            // A duplicate ID would make one action silently unremappable, so fail loudly at type
            // initialisation rather than let the last entry win.
            if (index.ContainsKey(definition.Id))
                throw new InvalidOperationException($"Duplicate input action id: {definition.Id}");
            index[definition.Id] = definition;
        }
        return index;
    }

    private static IReadOnlyList<InputActionDefinition> Build()
    {
        var list = new List<InputActionDefinition>();

        // ---- Flight (DemoFreePlayHost). Held axes are continuous; the rest are edge triggers. ----
        // The canBurn focus guard at DemoFreePlayHost.cs:673 gates all of these and must survive
        // migration, or flight keys start firing in hub and map view.
        list.Add(Action("flight.pitch_nose_down", "Pitch nose down", "W", ControlState.Craft));
        list.Add(Action("flight.pitch_nose_up", "Pitch nose up", "S", ControlState.Craft));
        list.Add(Action("flight.yaw_positive", "Yaw right (planes: roll right)", "D", ControlState.Craft));
        list.Add(Action("flight.yaw_negative", "Yaw left (planes: roll left)", "A", ControlState.Craft));
        list.Add(Action("flight.roll_positive", "Roll right (planes: yaw right)", "E", ControlState.Craft));
        list.Add(Action("flight.roll_negative", "Roll left (planes: yaw left)", "Q", ControlState.Craft));
        // Plan 358: with a person outside the I/K pair pitches and the J/L pair rolls them in free flight; the original has no such keys (ours).
        list.Add(Action("flight.translate_right_positive", "Translate right (outside: roll right)", "L"));
        list.Add(Action("flight.translate_right_negative", "Translate left (outside: roll left)", "J"));
        list.Add(Action("flight.translate_up_positive", "Translate up (outside: pitch)", "I"));
        list.Add(Action("flight.translate_up_negative", "Translate down (outside: pitch)", "K"));
        list.Add(Action("flight.translate_forward_positive", "Translate forward", "H", ControlState.Craft));
        list.Add(Action("flight.translate_forward_negative", "Translate backward", "N", ControlState.Craft));
        // Throttle up is a primary continuous action that happens to default to LeftShift, so unlike
        // the modifiers it IS remappable. Moving it off LeftShift leaves the Shift uses at :761
        // (target-clear qualifier) and in FreeCameraController untouched — separate call sites.
        list.Add(Action("flight.throttle_up", "Throttle up", "LeftShift", ControlState.Craft));
        list.Add(Action("flight.throttle_down", "Throttle down", "LeftCtrl", ControlState.Craft));
        list.Add(Action("flight.throttle_max", "Throttle to max", "Z", ControlState.Craft));
        list.Add(Action("flight.throttle_cut", "Throttle cut", "X", ControlState.Craft));
        list.Add(Action("flight.stage", "Stage", "Space", ControlState.Craft));
        // Plan 039f: wheel brake, while grounded and wheeled (039c). Stock's own default is a
        // dedicated key, not an overload of an existing flight or EVA binding — B is free in both.
        list.Add(Action("flight.brake", "Brake", "B", ControlState.Craft));
        list.Add(Action("flight.toggle_rcs", "Toggle RCS", "R", ControlState.Craft));
        list.Add(Action("flight.toggle_stability_assist", "Toggle stability assist", "T", ControlState.Craft));
        list.Add(Action("flight.cycle_target", "Cycle target", "Y", ControlState.Craft));
        // Plan 072c: toggle all landing legs (gear). G is free in flight context.
        list.Add(Action("flight.gear", "Toggle landing gear", "G", ControlState.Craft));
        // Plan 340: all lights on or off. U is also the EVA flag key; the two run in different control states.
        list.Add(Action("flight.lights", "Toggle lights", "U", ControlState.Craft));
        // Plan 375: the original's custom action groups (Qwerty.cfg CustomActionGroup1 to 10: the digit row, 0 last) and its abort key.
        for (var n = 1; n <= 10; n++)
            list.Add(Action("flight.action_group_" + n.ToString("00"), "Action group " + n.ToString("00"), n == 10 ? "Digit0" : "Digit" + n, ControlState.Craft));
        list.Add(Action("flight.abort", "Abort", "Backspace", ControlState.Craft));
        // Warp up and warp reset each accept two physical keys today (:799 and :801). A single-Key
        // lookup would have dropped the numpad alternatives silently, so each is its own action and
        // the call site keeps polling both with ||.
        list.Add(Action("flight.warp_faster", "Warp faster", "Period"));
        list.Add(Action("flight.warp_faster_alt", "Warp faster (numpad)", "NumpadPeriod"));
        list.Add(Action("flight.warp_slower", "Warp slower", "Comma"));
        list.Add(Action("flight.warp_reset", "Warp reset to 1x", "Slash"));
        list.Add(Action("flight.warp_reset_alt", "Warp reset (numpad)", "NumpadDivide"));
        // Plan 436 (as the original): physics warp (2x to 5x) is these warp keys with Alt held (not catalogued: the audited total counts remappable actions); the plain keys walk the on-rails rates only.
        list.Add(Action("flight.quicksave", "Quicksave", "F5"));
        list.Add(Action("flight.quickload", "Quickload", "F9"));
        list.Add(Dev("flight.dev_toggle_csv_log", "Toggle flight-data CSV log", "F6"));
        list.Add(Dev("flight.dev_dump_torque", "Dump torque balance to console", "F7"));
        list.Add(Dev("flight.dev_infinite_propellant", "Infinite propellant (cheat)", "F8"));

        // ---- Camera (SolarSystemCamera). Every one of these is read in LateUpdate, not Update. ----
        list.Add(Action("camera.cycle_focus", "Cycle focus", "Tab"));
        list.Add(Action("camera.cycle_craft_next", "Cycle craft next", "RightBracket"));
        list.Add(Action("camera.cycle_craft_previous", "Cycle craft previous", "LeftBracket"));
        // Plan 375: Backspace and 0 are the original's abort and custom group 10; these two have no counterpart there, so they moved to free keys.
        list.Add(Action("camera.clear_focus", "Clear focus", "Delete"));
        list.Add(Action("camera.focus_primary_craft", "Focus primary craft", "End"));
        list.Add(Action("camera.cycle_view_mode", "Cycle view mode", "V"));
        list.Add(Action("camera.toggle_map", "Toggle map view", "M"));
        // Plan 403: the original's C steps its camera modes; here it steps the external view, first person in each occupied seat, and back (editor.toggle_surface_snap is C in another scene).
        list.Add(Action("camera.cycle_iva", "Cycle first-person view", "C"));
        // Plan 323: the original's zoom keys (keypad plus and minus); PageUp and PageDown are its list-scroll keys.
        list.Add(Action("camera.zoom_in", "Zoom in", "NumpadPlus"));
        list.Add(Action("camera.zoom_out", "Zoom out", "NumpadMinus"));

        // ---- Free camera (FreeCameraController) ----
        list.Add(Action("freecam.move_forward", "Move forward", "W"));
        list.Add(Action("freecam.move_back", "Move back", "S"));
        list.Add(Action("freecam.move_right", "Move right", "D"));
        list.Add(Action("freecam.move_left", "Move left", "A"));
        list.Add(Action("freecam.move_up", "Move up", "E"));
        list.Add(Action("freecam.move_down", "Move down", "Q"));
        list.Add(Frozen("freecam.fast_move", "Fast move", "LeftShift", ReasonModifier));

        // ---- Crew (plan 071c: DemoFreePlayHost) ----
        // Our own choices. B is the craft brake in flight; boarding only reads it while a person outside
        // is controlled, when there is nothing to brake. G (the plan's pick for the flag) is flight.gear,
        // so the flag is U.
        list.Add(Action("crew.go_outside", "Go outside (first occupant)", "O", ControlState.Craft));
        // Plan 323: B again (the original's EVA board key). Braking reads B only with a craft controlled, boarding only with a person outside controlled.
        list.Add(Action("crew.board", "Board nearest free seat", "B", ControlState.Eva));
        // Plan 395: the flag moves to G (the original has no key for it, only the person's menu) so U can be the person's headlamp, as in the original (EVA_Lights).
        list.Add(Action("crew.plant_flag", "Plant flag", "G", ControlState.Eva));
        list.Add(Action("crew.eva_lamp", "Headlamp on/off (outside)", "U", ControlState.Eva));
        // Plan 358: the original's person controls (Qwerty.cfg EVA_*), by key position. While a person is outside these replace the craft's flight axes on the same keys.
        list.Add(Action("crew.eva_forward", "Walk forward / thrust forward", "W", ControlState.Eva));
        list.Add(Action("crew.eva_back", "Walk back / thrust back", "S", ControlState.Eva));
        // Plan 362 (owner): the turn and strafe pairs are swapped against the original's: A/D turn left and right, Q/E strafe left and right (the actions keep their ids, so a rebinding still works).
        list.Add(Action("crew.eva_left", "Strafe left / thrust left", "Q", ControlState.Eva));
        list.Add(Action("crew.eva_right", "Strafe right / thrust right", "E", ControlState.Eva));
        list.Add(Action("crew.eva_yaw_left", "Walk left on screen / turn left in flight", "A", ControlState.Eva));
        list.Add(Action("crew.eva_yaw_right", "Walk right on screen / turn right in flight", "D", ControlState.Eva));
        list.Add(Action("crew.eva_up", "Jetpack up", "LeftShift", ControlState.Eva));
        list.Add(Action("crew.eva_down", "Jetpack down", "LeftCtrl", ControlState.Eva));
        list.Add(Action("crew.eva_jump", "Jump", "Space", ControlState.Eva));
        list.Add(Action("crew.toggle_jetpack", "Toggle jetpack (outside)", "R", ControlState.Eva));
        // Plan 323: Home (P is the original's EVA parachute key, below). Our own action: the original switches vessels with the bracket keys.
        list.Add(Action("crew.take_control", "Take control of focused vessel", "Home"));
        // Plan 196: opens a stowed chute and cuts an open one while a person outside is controlled. C is only an editor key.
        list.Add(Action("crew.eva_chute", "Open or cut the parachute (outside)", "P", ControlState.Eva));
        // Plan 214: grabs a ladder within reach and lets go of one. F is also the engine viewer's fairing toggle (debug context,
        // a different scene); in flight nothing else reads it.
        list.Add(Action("crew.grab_ladder", "Grab or let go of a ladder (outside)", "F", ControlState.Eva));

        // ---- Vessel editor (PlacementController, SymmetryToolbar, EditorOffsetGizmo) ----
        // Rotation here is EDGE-triggered, unlike the held flight axes on the same physical keys.
        list.Add(Action("editor.rotate_x_positive", "Rotate +X", "W"));
        list.Add(Action("editor.rotate_x_negative", "Rotate -X", "S"));
        list.Add(Action("editor.rotate_z_positive", "Rotate +Z", "D"));
        list.Add(Action("editor.rotate_z_negative", "Rotate -Z", "A"));
        list.Add(Action("editor.rotate_y_positive", "Rotate +Y", "E"));
        list.Add(Action("editor.rotate_y_negative", "Rotate -Y", "Q"));
        list.Add(Action("editor.symmetry_cycle_count", "Cycle symmetry count", "X"));
        list.Add(Action("editor.symmetry_toggle_method", "Toggle symmetry method", "R"));
        list.Add(Action("editor.toggle_surface_snap", "Toggle surface snap", "C"));
        // Plan 1433: the original's local/absolute gizmo toggle (F), for the Move and Rotate handles.
        list.Add(Action("editor.toggle_gizmo_axes", "Toggle gizmo local/absolute axes", "F"));
        // Two of these are the same physical Escape polled twice in PlacementController, split by
        // _state (:234 Idle, :254 Placing). They stay separate actions so the display is honest about
        // both, but both are frozen: see ReasonEscapeProtocol.
        list.Add(Frozen("editor.clear_gizmo_selection", "Clear gizmo selection", "Escape", ReasonEscapeProtocol));
        list.Add(Frozen("editor.cancel_placement", "Cancel placement", "Escape", ReasonEscapeProtocol));
        list.Add(Frozen("editor.cancel_gizmo_drag", "Cancel gizmo drag", "Escape", ReasonEscapeProtocol));

        // ---- Debug and viewer toggles ----
        list.Add(Action("debug.toggle_fairings", "Toggle fairings", "F"));
        list.Add(Action("debug.toggle_shrouds", "Toggle shrouds", "G"));
        // Plan 323: F12 is the original's "toggle flight forces" key (F10 is its temperature gauges).
        list.Add(Action("debug.toggle_force_overlay", "Toggle force-vector overlay", "F12"));
        list.Add(Action("debug.load_random_part", "Load random part", "N"));

        // ---- UI. Frozen: CraftPickerUI sets EscapeConsumedFrame (:73) and SettingsUI yields on it
        // (:41). That handshake coordinates on frame count, not on the key, so remapping one side
        // desyncs it. Unfreezing needs the protocol made key-aware, which is its own change. ----
        list.Add(Frozen("ui.toggle_pause", "Toggle pause menu", "Escape", ReasonEscapeProtocol));
        list.Add(Frozen("ui.close_craft_picker", "Close craft picker", "Escape", ReasonEscapeProtocol));

        return list;
    }

    private static InputActionDefinition Action(string id, string displayName, string defaultKeyName, ControlState activeWhile = ControlState.Both) =>
        new(id, displayName, defaultKeyName, remappable: true, notRemappableReason: null, isDeveloperAction: false, activeWhile);

    private static InputActionDefinition Dev(string id, string displayName, string defaultKeyName) =>
        new(id, displayName, defaultKeyName, remappable: true, notRemappableReason: null, isDeveloperAction: true);

    private static InputActionDefinition Frozen(string id, string displayName, string defaultKeyName, string reason) =>
        new(id, displayName, defaultKeyName, remappable: false, notRemappableReason: reason, isDeveloperAction: false);
}
