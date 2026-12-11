# Plan 2288: the Vessel properties box blocks all flight input

**Status:** built on branch `2288-rename-dialog-blocks-input` (from `origin/main` 08c7ee97). Not merged.

## Goal

The owner checked the original: while the Vessel properties (rename) box is open, it blocks all other input. The player cannot go EVA, stage, steer, warp, press Tab or use the HUD. Ours let the player go EVA while the box was open.

## Cause

The head's flight input gate (`Boot.cs`, `ProcessFrame`) closed only for the settings window, the debug typing and the loading hold. The rename box and the flag box are on the modal layer and did not appear in it. The mods' key forwarder (`ExternalInput.Update`, `blocked:`) did not list them either.

## Change

- `Boot.Vessels.cs`: `NamingDialogOpen` is true while the vessel's Rename box or the flag's Site Name box is open.
- `Boot.cs`: that flag joins the existing gates, the same ones the settings window uses: the flight's key reading (`_input.Apply`), the quicksave poll and the mods' `blocked` argument. No new lock mechanism.
- `Scripts/Harness/Hub/CameraInputCheck.cs` (the `input` topic file): scenario `input-dialog` (registered in `Boot/BootFlow.cs`). It opens the box on the pad, presses O (EVA), Space and Tab, clicks the RCS button under the box, asserts nothing changed, presses Escape (box closes, no pause menu), then presses O and asserts a person is outside.

Escape and the box's own buttons and text field keep working: the box's `_Input` runs first.

## Other modal boxes (what they do now)

| Box | Code | Keyboard in flight | Change |
|---|---|---|---|
| Vessel properties (rename) | `RenameDialog` | blocked | yes (this plan) |
| Flag Site Name box | `RenameDialog` | blocked | yes: same class, same modal layer, opened in flight |
| Tracking station rename | `RenameDialog` | no flight there | no |
| Revert question | `ConfirmDialog` (Boot.Vessels) | in the flight report, which already pauses the flight | no |
| Pause menu, flight report | `RunPausedFrame` | paused | no (already blocks) |
| Settings window | existing gate | blocked | no (the rule the new flag joins) |

## Harness result

`-harness input-dialog` (boot flow, fresh temp `-saves`, `-content-settings`, `-game-settings`, `--max-fps 30`, `--audio-driver Dummy`, no mods):

- With the change: `passed: true`. Before the keys the focus owner is `none`; with the box open the EVA key, Space, Tab and a click on the RCS button leave the craft (Craft, 1 vessel), stage (7), RCS (off), focus and pause unchanged; Escape closes the box with no pause menu; the EVA key then puts a person outside (`kindAfterClose: Eva`).
- Negative control (`NamingDialogOpen` forced to false, focus released as above): `passed: false`, four failures: the EVA key takes a person outside (2 vessels), Space stages (stage 7 to 0), Tab moves the camera focus. So the check is sensitive to the gate.
- Found on the way: a first run pressed the keys while the name field still had focus and passed even without the gate, because `KeyBindings.IsHeld` ignores keys while a text field has focus (plan 762). The scenario therefore releases the focus before the keys, as a player who has left the field does. A click on the dim layer does not release it.

## Not done

- The game does not pause while the box is open, and a held throttle or steer keeps its last value (the settings window does the same). Whether the original zeroes held controls is not checked.
- Focus is released by the scenario directly. Tab inside the box (focus between the name, OK and Cancel) is Godot's default and is not changed here.
