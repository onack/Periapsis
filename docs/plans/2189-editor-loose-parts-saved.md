# 2189-editor-loose-parts-saved.md — loose parts survive quit, reopen and save under a name

**Status:** IMPLEMENTED on branch `2189-editor-loose-parts-saved` (2026-12-08). Committed on the branch, not merged.
**Branch:** `2189-editor-loose-parts-saved`
**Builds on:** plan 1716 (`1716-editor-loose-parts-survive-revert.md`), which kept loose parts in the launch record only.

## Problem

A part left loose in the VAB or SPH (not connected to the craft) survives a launch and a revert to the building (plan 1716).
The building's autosave (`autosave-VAB.craft`, written on Return, on quit and on Launch) and a craft saved under a name still
drop it: `EditorAssemblyDraftCraftWriter.Write` writes only `CopyConnectedToRoot`. So quitting the editor and reopening the
building, or saving the craft under a name and loading it, lost the loose parts. The craft file itself must not gain
parentless parts (the loader rejects them).

## Change

A sidecar file beside each craft file holds the loose parts. The craft file is unchanged, so no other reader of `.craft` files
sees a new shape.

- **Sidecar.** `<craft>.loose.craft` in the same folder (`autosave-VAB.loose.craft` for the autosave). It is one config file of
  `LOOSE` nodes, one per loose group (a loose part and what hangs under it), each holding that group's craft elements: poses,
  stages, settings and symmetry sets as they stand, the group's internal links kept.
  - `sim/Craft/EditorLooseParts.cs`: `WriteSidecar` (writes the sidecar, or deletes it when no part is loose, so a craft saved
    after its loose parts were removed does not bring them back), `RestoreSidecar` (reads it back as free entries through the
    existing `Restore`), `SidecarPathFor`, `IsSidecar`. `WriteGroups` keeps its texts for the launch record (plan 1716).
- **Written** with every craft write that has a building's draft: `EditorCraftFiles.Save`, `SaveTo`, `WriteAutosave`. A launch
  also writes the sidecar beside the autosave it copies from `launch.craft` (`VesselEditor.Launch`), so the building comes back
  with its loose parts after a launch. `launch.craft` and `revert.craft` get no sidecar (the launch record carries them).
- **Read** in `EditorCraftFiles.Load`, so every load of a craft into the editor brings its loose parts back: a Ships-list load
  (`VesselEditor.LoadFile`), the autosave on entering the building (`RestoreAutosave`, which goes through `LoadFile`). Problems
  reading the sidecar become warnings; the craft still loads.
- **Not listed as crafts.** `GameFolder.ListCraft` (the craft list and load dialog), `SubassemblyLibrary.List`, and the
  new-game default craft (`BootFlow.DefaultNewGameCraft`) skip `*.loose.craft`. A craft name cannot contain a dot (the file name
  is sanitised), so only sidecars match.

## Tests

- `EditorLoosePartsTests` (sim): a named save writes the sidecar beside the craft (the craft file names no loose part) and a
  load brings back the five entries (two connected, three loose) at their poses and stage; an autosave round trip
  (`WriteAutosave` / `LoadAutosave`) the same; a save of a draft with no loose part deletes the earlier sidecar; the sidecar name
  test.
- `GameFolderTests.ListCraft_leaves_out_the_loose_parts_sidecar_of_a_craft`: a craft list has the craft and not its sidecar.
- Harness `-harness editor-loose` (`godot/Scripts/Harness/Editor/EditorCheck.LooseParts.cs`), extended: after the two plan 1716
  reverts, the loose tank is saved under the name "Loose harness" (sidecar checked on disk), the draft is cleared and the craft
  loaded back (one loose tank, two connected, 0 m moved); then the autosave is written (sidecar checked), the draft cleared and
  `RestoreAutosave` run (the same check). The picture `editor-loose-autosave.png` was taken after the camera was framed on
  every entry and pulled back 3x: the loose tank is visible beside the craft.

## Outcome (2026-12-08)

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors. `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Targeted: `EditorLoosePartsTests`, `GameFolderTests`, `EditorGaps309Tests`: 35 of 35 passed.
- Quick tier (`dotnet test Periapsis.sln --no-build --filter "Tier!=Install&Tier!=Slow"`): Data 1399 of 1399 passed; Sim 6380 passed, 1 skipped (install-free skip), 0 failed; ModHost native 676 passed, 8 skipped, 0 failed.
- `-harness editor-loose` (background, `--max-fps 30`, `--audio-driver Dummy`, temp saves and settings): `"passed": true`, no failures, no engine errors. Run folder `C:/tmp/w2189-h3`; the picture `C:/tmp/w2189-h3/editor-loose-autosave.png`.
- Not checked: a draft whose every part is loose writes a craft file with no connected `PART` node (the writer's existing behaviour, unchanged here); the loader's reading of that file was not tested.

## Fixes

**Fixes:** `docs/plans/known-bugs.md`, "Editor loose parts are lost on quit, reopen and save under a name (plan 1716 left this)" (entry deleted).
