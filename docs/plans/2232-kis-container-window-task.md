# Plan 2232 task: the KIS container window in `-mods-kis-gui`

Plan: `docs/plans/2232-kis-container-window.md`.

## Files

- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`: the part sweep's press list skips the pod's `GoEva` when `-mods-kis-gui` is given (the GUI flow makes it itself, after the container's window is open).
- `docs/plans/known-bugs.md`: the open harness entry about plan 2227 becomes an open product question (the container's window is not drawn with the person outside).
- `docs/plans/owner-test-list.md`: one item for the owner.
- `docs/plans/2232-kis-container-window.md`, this file.

## Check

- `-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-skip-presses -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -sun-elevation 70` against `C:/tmp/ksp-modtest-copy` (read only): `passed` true, `container window: 41 slot candidates`.
- The full sweep form (without `-mods-skip-presses`) reaches the drop and the put-down and fails at the backpack step: recorded as open, not a pass.
- Not part of the committed tests: the harness is the check (no quick-tier test covers the press list).
