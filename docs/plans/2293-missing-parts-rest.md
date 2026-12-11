# Plan 2293: missing parts, the rest (subassemblies, direct starts, saves, picker layout)

**Status:** implemented on branch `2293-missing-parts-rest`, not merged.
**Builds on:** plan 2286 (craft with parts not installed are refused, marked and not measured). This plan closes its three gaps.
**Fixes:** the 2286 Open items on saves and direct starts, and the subassembly list gap of 2286 (no known-bugs entry existed for them).

## Problem

Plan 2286 refused a craft with a part the install does not hold in the editor and the launch, and marked it in the picker. Three gaps stayed:

1. The subassembly list did not mark a subassembly with a missing part: its tile was only greyed, with the reason in the tooltip. Placing was already refused in the sim (`EditorSubassembly.Instantiate`), so the list and the refusal did not match.
2. A craft started directly (the `-craft` argument, a harness) and a save whose vessel holds a part not installed silently dropped the part (plan 663). The original game refuses both.
3. The craft picker's row clipped at 1600x900: the name and the source and date stood side by side with their full widths, and the date and the trash button fell outside the window.

## Decision

Match the original for all three, without a new behaviour:

- A subassembly with a missing part is marked the way a craft is (plan 2286): the warning icon at the tile's top-left, its tooltip is `#PERI_pick_missing_tip` (the same string). A press says why it cannot be placed (`#PERI_craft_missing_parts_x`, which names the parts). It cannot be picked up.
- A direct start (`DemoFreePlaySession.Create` with an external craft path) throws `CraftPartsMissingException` (its message is `#PERI_craft_missing_parts_x`). `Boot.cs` stops with that message, as it does for missing stock bodies. The hub's launch is refused earlier by its launch check, so it never reaches here.
- A save (`FlightResume.Apply` with a catalogue) is refused before anything changes: the exception names every missing part. The boot's resume catch already leaves to the menu with the message (`#PERI_boot_resume_failed`), so the player sees the parts named. The plan 663 drop path for saves is removed (`WithoutMissingParts`, the save notice).
- The picker's row: the name and the source-and-date line stack in one column that takes the free width; each line is clipped with an ellipsis. The thumbnail keeps its size (plan 731 doubled it on purpose).

What the original does for a save and for a subassembly is not known from here. The owner-test-list item `[Original + mods: any]` in "Missing parts" asks for the exact wording and the save's behaviour.

## Changes

- `sim/Craft/CraftMissingParts.cs`: `NamesMissing(IEnumerable<string>, catalogue)` (a save's vessels as well as a craft's); `ThrowIfMissing`; `CraftPartsMissingException` (`MissingNames`). The class summary says which paths refuse now and which still strip.
- `sim/Presentation/DemoFreePlaySession.cs` `Create`: the direct-start refusal, before the session is built.
- `sim/Presentation/FlightResume.cs` `Apply`: the save refusal before the session is touched; `WithoutMissingParts` removed; the vessel loop only applies the TweakScale sizing now.
- `sim/Presentation/DemoFreePlaySession.Messages.cs`: `NoteMissingPartsOfSave` removed (no caller).
- `sim/Craft/SubassemblyLibrary.cs`: `SubassemblyInfo.MissingParts` (the parts the install does not hold; empty when all exist).
- `godot/Scripts/Ui/CataloguePanel.cs` `BuildSubassemblyTile`: the warning mark (`MissingParts` child), its press reports the reason.
- `godot/Scripts/Ui/CraftPicker.cs` `EntryButton`: the stacked text column (`Text`, `Name`, `Meta`) and `ClipLine`.
- `godot/Scripts/Boot.cs`: `CraftPartsMissingException` caught at the session build, logged, quit with status 1.
- `godot/Scripts/Harness/Editor/EditorCheck.MissingParts.cs`: `editor-missing-parts` now also writes a subassembly with the missing part into the game's `Subassemblies` folder, checks its greyed tile and mark, presses it (nothing placed, the status line names the part), takes `editor-missing-subassembly.png`; the picker row is checked after layout: every child of the row ends inside the row.
- `tests/Periapsis.Sim.Tests/MissingPartsModules663Tests.cs`: the direct-start test and the save test now expect the refusal (and the save leaves the session unchanged); `ThrowIfMissing` and `NamesMissing` over several names.
- `tests/Periapsis.Sim.Tests/SubassemblyMissingPartsTests.cs` (new): the list marks the subassembly and names the part; `EditorSubassembly.Instantiate` refuses it and accepts a whole one.
- `docs/plans/owner-test-list.md`: "Missing parts" item `[Original + mods: any]`.
- `docs/plans/known-bugs.md`: one P3 entry for what stays open (see Open).

## Outcome

- Harness `editor-missing-parts` at `--resolution 1600x900`, then `1920x1080` (`--audio-driver Dummy`, `--max-fps 30`, a fresh `-saves`, `-content-settings` and `-game-settings`, no mods, the reference install read-only): both pass with no failures.
  - Before the layout change at 1600x900 the row's children ended at x = 37 to 201 of a row ending at 6 (the layout had not run when read); after the change, the row ends at 1051 and its children at 577 (mark), 781 (thumbnail), 1011 (text), 1051 (trash), in a button ending at 1060. At 1920x1080: the row ends at 1211, the trash at 1211, button at 1220.
  - Screenshots (copied to the scratchpad, see the report): `editor-missing-parts.png` at 1600x900 and 1920x1080 (the Load picker: the warning mark at the left edge, the name, source and date, the trash button inside the window), `editor-missing-subassembly.png` at 1920x1080 (the greyed tile with the warning mark and tooltip; the status line "Load failed: Cannot load: parts not installed: zzPackFuelTank.").
  - The press on the greyed subassembly placed nothing; the note names `zzPackFuelTank`.
- Godot head build: 0 errors, 0 warnings.
- Targeted sim tests: `MissingPartsModules663` and `SubassemblyMissingParts` (see the task doc for the counts).
- Quick tier: see the task doc.

## Open

- The revert to the launch (`DemoFreePlaySession.TryAddCraftFromFile` through the revert path) and the contract craft (`DemoFreePlaySession.ContractVessels.cs`) still strip a missing part and fly without it. Both are craft that passed the launch check earlier, so the case needs the install to change between a launch and a revert. Recorded in known-bugs.
- `CraftMissingParts.StripAssembly` now has no production caller (only the 663 test uses it). It can go with the revert/contract change.
- The harness README row for `editor-missing-parts` still says that saving writes the craft without the part (plan 2286 changed the load to a refusal). Not fixed here.
- Whether the original refuses a save, and its wording, is unverified (owner-test-list).
