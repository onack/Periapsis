# Plan 2235: the KIS backpack key (Tab) after the part sweep's Vessel properties press

**Status:** fixed in the harness flow; the product question of the rename dialog's keyboard hold is for the owner (`owner-test-list.md`). Branch `2235-kis-tab-key` (from `origin/main` 1f48b8fe).

## Goal

In `-mods-kis-gui` with the full part sweep, the backpack key (Tab) opens the kerbal's KIS window again, so the flow reaches its pick-back and put-down steps.

## Problem

Plan 2232 left one open failure: with the full sweep (`-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench`), the backpack key does not open the kerbal's window (`keys before Tab: showGui False`, `after Tab down and up: showGui False`), so the pick-back has no item. `-mods-skip-presses` passed, so one of the sweep's presses was the cause.

### Bisect

The head's keys reach the mods through `ExternalInputForwarder.Update` (`godot/Scripts/ExternalInputForwarder.cs`). Its `blocked` argument (`Boot.cs`, the `Update` call) is true while a head window has the keyboard: a settings window, a debug window, a loading hold, a mod's typing field, or `KeyBindings.TextInputHasFocus()`, which is true while the focus owner is a `LineEdit` or `TextEdit`. While blocked, the forwarder sends an empty key state, so no mod sees Tab.

A temporary log of the keyboard's focus owner after each sweep press (one run, the full sweep) showed the focus owner as `none` after `ControlFromHere`, `TransferResources` and `ToggleLight`, and as a `LineEdit` in `RenameDialog` from `RenameVessel` on, to the end of the sweep and into the GUI flow. The press is the pod's Vessel properties button (`RenameVessel`): `Boot.Vessels.cs` `OpenRenameVesselDialog` opens a `Ui/RenameDialog` on the modal layer, with its name field focused, and only OK, Cancel or Escape closes it. The sweep never answered it; `hud.Windows.CloseAll()` closes part windows, not this dialog.

## Root cause

The sweep's Vessel properties press leaves its rename dialog open with the keyboard. The head holds every mod key while a text field has the keyboard (the plan 762 rule, correct for typing into a field), so Tab never reached KIS for the rest of the flow. This is the state a player is in after pressing Vessel properties and not closing the dialog. The head behaves as designed; the harness left the dialog up.

Measured after the fix (full sweep, `-harness-wallclock 3600`): before the Tab the focus owner is `none`, the forwarder sends `[Tab]` on the Tab frame, and the window opens (`showGui True`, `ILC-18k Container` and `Tamon Glenton | Pilot` windows drawn). The pick-back and put-down pass (`pick back: [0=KIS_wrench]`), and the report says `passed: true`.

## Solution

- `EditorCheck.ModParts.cs`: after each sweep press has taken effect, if the keyboard's focus owner is inside a `RenameDialog`, the sweep presses that dialog's Cancel button, as a player does (Cancel changes nothing). The row `rename dialog | closed by Cancel` is written to the report.
- No product code changed. The head's text-input guard and the forwarder stay as they are.

The owner asked for the fix in the head or the native host rather than by reordering the harness. This is neither a reorder nor a change to the sweep's press order: the press is still made in place, and the dialog is closed by the same button a player uses. Whether a rename dialog should hold KIS's keys at all (the original's behaviour) is a product question and is listed for the owner; if the original lets the backpack key through while the dialog is open, the head's guard needs a narrower rule (letting keys that type nothing through), which is a separate change.

## File Changes Summary

| File | Change | Rationale |
|------|--------|-----------|
| `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs` | Modify | Closes the rename dialog a sweep press opens (Cancel), once the press has taken effect |
| `docs/plans/known-bugs.md` | Modify | The Tab sentence of the plan 2227 entry is solved: deleted (cause and fix here) |
| `docs/plans/owner-test-list.md` | Modify | One item: does the original let the backpack key through while the rename dialog is open |
| `docs/plans/2235-kis-tab-key.md`, `2235-kis-tab-key-task.md` | New | This plan and its task doc |

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Full sweep, the real configuration (run 2, `-harness-wallclock 3600`, fresh `-saves` and content-settings, `PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30`, `--audio-driver Dummy`, log under the run folder, against `C:/tmp/ksp-modtest-copy`): `passed: true`.
- Before the fix (run 1, the same command without the closing step): the sweep's log shows the focus owner in `RenameDialog` from the Vessel properties press to the end of the sweep.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1405 passed, ModHost.Native 682 passed (8 skipped), Sim 6384 passed (1 skipped), 0 failed. No `sim/`, `data/` or `modhost/` code changed.

## Outcome

- Bisect: one run with a focus-owner line after every sweep press identified `RenameVessel` as the press; the earlier presses left no focus owner.
- Fix verified in the full configuration: the backpack key opens the window (`showGui True`), the drop, the pick-back and the put-down pass; `passed: true`.
- Not attempted: the second item (a KIS container's window with the kerbal outside, plan 2232's open product question). No measurement was made in this plan; the mechanism is still unknown and stays in `known-bugs.md`.

## Future Enhancements

1. Decide whether KIS's keys should reach the mods while the rename dialog is open (the owner's answer, `owner-test-list.md`). If the original lets them through, narrow the head's text-input guard to keys that type nothing.
2. The sweep leaves other head dialogs open if a press opens one (only the rename dialog exists today among the presses measured); a generic "close any dialog a press opened" would cover a future one.
