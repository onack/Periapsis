# Plan 2188: a typed number for a slider over an unlimited range

**Status:** done on branch `2188-unlimited-size-entry` (from `origin/main`), committed, not pushed, not merged.

## Problem

Plan 2110's known-bugs entry: a Procedural Parts size (diameter, length) on an unlimited range (sandbox, `UI_FloatEdit.maxValue` infinite) is drawn as a
slider that stops 20 units past its minimum (`NativeModuleProvider.FiniteSliderMax`). The original game lets the player type the number, so a size of 50 m
cannot be reached in the part window.

## Change

- `sim/World/ExternalModules.cs`: `ExternalField` gets `Unbounded` (default false): a slider whose range has no finite maximum.
- `modhost/Runtime/NativeModuleProvider.cs`:
  - the typed-number field sets `Unbounded` from `!double.IsFinite(maxValue)`;
  - `SnapFloatEdit` on an unbounded range keeps the typed value and clamps it to the minimum only
    (`ClampToUnboundedMinimum`). The 20-unit slider stop is the slider's own range (`FloatEditSliderOf` unchanged), and a finite range is unchanged.
- `sim/Presentation/PartWindowModel.cs` and `PartWindowModel.Editor.cs`: `PartWindowSliderRow.Unbounded` carries the flag to the window.
- `godot/Scripts/Ui/PartWindow.cs`: a slider row with `Unbounded` has a number entry beside the slider (`UnboundedLine`). Enter or leaving the field
  (`ApplyTyped`) reads the number (a comma or a dot), clamps it to the minimum, moves the slider as far as it draws, and sends the same action id the
  slider sends. A value that is not a number is put back. The entry follows the model's value unless it has focus.

Finite-range sliders are unchanged.

## Verification

- `modhost/Tests/TweakScaleSliderTests.cs`: three new facts: a typed 50 on an unlimited range stays 50 (clamped to the minimum only, no step); a typed
  number on a finite range still clamps to its maximum and snaps; an unlimited slider still draws 20 units past its minimum.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1399, ModHost.Native 679 (8 skipped), Sim 6375 (1 skipped), all passed.
- Harness `editor-part-mods -mods-procparts` against `KSP-modtest` with `PERIAPSIS_MODHOST_NATIVE_MODS=ROUtils,ProceduralParts` (ProceduralParts needs
  ROUtils in the set; without it the DLL is not loaded): see Outcome.

## Outcome

- The code change and the unit tests are in. The build and the quick tier are clean (above).
- No harness picture yet. The `-mods-procparts` run with `ROUtils,ProceduralParts` loaded the mods, then hung after the crew figures loaded
  (`godot.log` stopped at 22:03:37 for over nine minutes, before any scenario output, and no `harness-editor-part-mods.json` or PNG was written). The run was stopped.
  The first attempt, with only `ProceduralParts` in the set, failed at once ("needs ROUtils") and wrote its JSON and pictures. Not measured: whether the hang
  is in the mod load (ROUtils with ProceduralParts) or in this branch. A baseline run of `origin/main` with the same arguments would separate the two.
- So the typed entry is not yet seen in a picture. Next: that baseline run, then `editor-part-mods -mods-procparts` with a hang-free set, and a look at the part window PNG.

## Fixes

- `docs/plans/known-bugs.md`: the entry "Procedural Parts: the slider of an unlimited size stops 20 units past its minimum (plan 2110)" is deleted.
