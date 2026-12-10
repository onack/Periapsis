# Plan 2235 task: the KIS backpack key after the part sweep

Read `docs/plans/2235-kis-tab-key.md` for the cause and the reasoning.

## Blocks

1. `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`, the part sweep's settle step (after each press has taken effect): when the keyboard's focus owner is inside a `RenameDialog` (`Periapsis.GodotHead.Ui`), press that dialog's `CancelButton` once and write a report row. Nothing else in the sweep changes; the press order and the GUI flow stay as they are.
2. `docs/plans/known-bugs.md`: delete the sentence about the backpack key (Tab) in the plan 2227 entry (it is solved; the cause and fix are in plan 2235).
3. `docs/plans/owner-test-list.md`: one item (the original's backpack key with the Vessel properties dialog open).
4. `docs/plans/2235-kis-tab-key.md` and this file.

## Acceptance

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- `-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench` with `PERIAPSIS_MODHOST_NATIVE=1` against `C:/tmp/ksp-modtest-copy`, fresh `-saves` and content-settings, `--max-fps 30`, `--audio-driver Dummy`, `--log-file <out>/godot.log`, `-harness-wallclock 3600`: `passed` true; the report has `after Tab down and up: showGui True`.
- No temporary diagnostics left in the code (no `DIAG` or focus-owner prints in `EditorCheck.ModParts.cs`).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): both `Passed!` lines, no failures (nothing in `sim/`, `data/` or `modhost/` changed).

## Notes

- A harness run takes 30 to 45 minutes on this machine. The sweep stays at its press count for minutes between presses: it is not stalled.
- Do not reorder the sweep's presses to avoid the dialog; the close happens after the press.
- Use only `C:/tmp/ksp-modtest-copy`. Do not commit `godot/.nuget-local/.nuget-local/` (the copied packages).
