# Plan 2286: a craft with parts that are not installed is refused, marked and not measured

**Status:** implemented on branch `2286-craft-missing-parts`, not merged.
**Fixes:** the known-bugs entry "The pad sweep counts mod craft whose parts are missing (plans 2266, 2270, 2272)".

## Problem

The original game refuses a craft that names a part the install does not hold, and says "parts missing" (owner, 2026-12-11). Our loads
dropped those parts silently (plan 663: the craft loaded without them, with a notice in the editor). The pad sweep then measured the
Mk2 Expansion craft (`M2X *`) with parts dropped, so the M2X ESTOC and Zephyr rests were wrong.

## Decision

Match the original for craft files:

- the craft list (the picker, in the hub and the editor) lists a craft with missing parts and marks it with a warning icon whose tooltip
  names the parts;
- the editor load refuses it and the status line names every missing part (the file is not touched);
- the hub launch refuses it through the launch check (`LaunchChecks`, the window and the log list the parts, the first failure);
- a subassembly with a missing part cannot be attached (its list entry names the parts).

Saves (`FlightResume`) and a direct flight start from a craft path (`TryAddCraftFromFile`, the harness and the bootstrap) still drop
the parts, as plan 663 made them. They are not the player's craft load; see Open.

## Changes

- `sim/Craft/CraftMissingParts.NamesMissing`: the distinct missing part names, ordinal order.
- `sim/Craft/EditorCraftFiles.Load`: refuses with an error naming the parts; the 663 `out MissingPartsReport` is gone.
- `sim/Craft/EditorAssemblyDraftCraftLoader.Load`: no longer strips (pass 1 already fails on a missing part).
- `sim/Career/LaunchChecks`: `LaunchCheckKind.MissingParts`, first in the list.
- `sim/Presentation/DemoFreePlaySession.Facilities`: the launch check includes the missing parts; `CraftFileMissingParts`.
- `data/Craft/CraftList`: `CraftListEntry.MissingParts` (filled by the head).
- `godot/Scripts/Hub/Boot.Hub.cs` `CraftFor`: fills the marks.
- `godot/Scripts/Ui/CraftPicker.cs`, `godot-modapi/Ui/UiKit.cs` (`DrawWarning`): the mark.
- `godot/Scripts/Editor/VesselEditor.cs`: the load note.
- `data/Strings/*.cfg` (seven languages): `#PERI_craft_missing_parts_x`, `#PERI_lc_missing`, `#PERI_lc_must_be_installed`,
  `#PERI_pick_missing_tip`; `#PERI_ed_warning_x_saving_without` removed (no user left).
- `tests/Periapsis.Sim.Tests/PadSettleSweepTests.cs`: skips a craft with a missing part; the denominator is "craft whose parts all exist".
- `tests/Periapsis.Sim.Tests/MissingPartsModules663Tests.cs`: refusal tests (fast) and the install-tier corpus test (refused by name).
- `godot/Scripts/Harness/Editor/EditorCheck.MissingParts.cs`: the `editor-missing-parts` scenario refuses the load and shows the mark.

## Outcome

- Sweep (`PadSettleSweepTests`, install tier, `PERIAPSIS_KSP_INSTALL` = the reference install): 50 stock craft in `Ships/VAB` and
  `Ships/SPH`; 7 skipped with parts not installed (all `M3X` craft from the Mk3 Expansion mod); "upright 39 of 43 craft whose parts all
  exist". The M2X craft are gone from the install (deleted at the owner's request), so the M2X rests cannot be re-measured here; the
  sweep now refuses any craft that would name a missing part.
- Quick tier: Data 1067 passed, Sim 5477 passed, ModHost.Native 694 passed (9 skipped), all three `Passed!` lines.
- Install-tier filter (`PadSettleSweep|CraftList|CraftLoad|MissingPartsModules663`): 38 passed, 0 failed, 1 skipped (the mod-pack corpus
  test, which needs a mod install).
- Godot build: 0 errors, 0 warnings.
- Harness `editor-missing-parts` (temp saves, `--max-fps 30`, `--audio-driver Dummy`, no mods): passed. The status line reads
  "Load failed: Cannot load: parts not installed: zzPackFuelTank."; the Load picker lists `missing-part-demo` on the Own tab with the
  warning icon at the row's left edge, its tooltip "Parts not installed: zzPackFuelTank. This craft cannot be loaded or launched.".
  Screenshot: `C:/Users/mariuse/AppData/Local/Temp/claude/s/167602395541/scratchpad/h2286-missing-085331/editor-missing-parts.png`.
  The row's right side (the date and trash icon) is clipped at this window width; that predates this plan.

## Open

- Saves (`FlightResume`) and a direct flight start from a craft path still drop missing parts with a notice (plan 663 behaviour).
  The original refuses a save too; not changed here.
- Subassembly files are refused on attach but still listed by `SubassemblyLibrary` with a note.
