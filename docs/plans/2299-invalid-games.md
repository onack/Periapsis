# Plan 2299: invalid games (a save with a part the install does not hold)

**Status:** implemented on branch `2299-invalid-games`, not merged.
**Builds on:** plans 2286 (a craft with a part not installed is marked and refused), 2293 (a save is refused on load), 2294 and 2296 (the revert, the contract and the orbital craft refuse too).

## Problem

After 2286 to 2296 a craft or a subassembly with a missing part is marked in its list and refused. A save is refused only when the player loads it: `FlightResume.Apply` throws and the player goes back to the menu. The load lists (the start menu's Load and Continue, the pause menu's Load and F9) gave no sign before that.

## Decision

Owner decision, 2026-12-11: "If parts are missing from a vessel/game, mark it as invalid. Easy as that." This is an owner design choice, not a reading of the original game.

How it reads in the lists (our interpretation of "game"; a save point is what loads):

- A **save point** (a row in any save list: the start menu's Load page, the pause menu's Load page, the quicksave row) whose save holds a vessel with a part the install does not hold is **invalid**: it carries the craft picker's warning icon (plan 2286, `UiKit.DrawWarning`, at the row's left edge), its tooltip is `#PERI_save_missing_parts_x` ("Parts not installed: <names>. This save cannot be loaded."), it is greyed and cannot be pressed.
- A **game** row (the Games column) carries the same mark when any of its save points is invalid. The game's name is greyed only when none of its save points can be loaded; otherwise the game still opens and its valid saves load.
- **Continue** passes over an invalid persistent save (`GameFolder.FindResumePoint` takes a filter) and takes the next game's valid one; with none, Continue is disabled.
- **Refusal** does not depend on the list: a start-menu load, a pause-menu load and an F9 quickload call `SaveValidity.MissingForNow` first and refuse with the message (the menu's message line or the HUD toast); the flight stays as it was.
- A save is **not judged** when the install's parts are not read yet (nothing is marked until they are), or when its game's mod list differs from the mods loaded now (its load asks for the mods first, plan 1449, and its parts may come with them). The load still refuses a save with a missing part whatever the list showed.

## Changes

- `sim/Save/SaveMissingParts.cs` (new): `SaveMissingParts.NamesMissing(sfsText, catalogue)` (the vessels' part names through `FlightSave.FindVessels`, the same names `FlightResume.Apply` checks; an unreadable text is not a missing part). `SaveMissingPartsCache`: per file, keyed by path and tied to the catalogue object; `TryKnown` reads only the file's time and length, `MissingPartsOf` reads the text (time and length are taken before the text, so a write during the read is read again).
- `sim/Save/GameFolder.cs`: `FindResumePoint(usable)` takes an optional filter (`(game, point) => bool`); the callers without one are unchanged.
- `godot/Scripts/Boot/SaveValidity.cs` (new, head): the catalogue (`Catalogue`, null until read), the mods check, `MissingFor` (never parses on the calling thread: an unknown answer is computed on a worker and `Settled` is raised, the lists are drawn again), `MissingForNow` (for a load's refusal).
- `godot/Scripts/Ui/SavePointList.cs`: `Fill` takes `missingOf`; an invalid row is marked (`AddMissingMark`), indented (`IndentForMark`, `MarkInset` 34 px) and disabled. The mark's tooltip is the message.
- `godot/Scripts/Boot/StartMenu.cs`: `Validity` (set by the boot flow; `RefreshSaves` lists again), the game rows' mark and grey, the Load page's rows, `FindContinue` with the filter. `_selectedSlug` remembers the game the Load page lists.
- `godot/Scripts/Boot/BootFlow.cs`, `BootFlow.Mods.cs`: the menu's `SaveValidity` and `LoadSaveCatalogue` (the install's parts read on a worker through `BootstrapData`, then `Settled` and the menu's refresh); `GameModsAsLoaded` (not judged before the mod scan is there); `StartMenuData` refreshes the saves when the mod scan lands; the Resume refusal with `MissingForNow`.
- `godot/Scripts/Hub/Boot.Hub.cs`, `godot/Scripts/Boot.cs`, `godot/Scripts/Ui/PauseMenu.cs`: the flight's `SaveValidityNow()` (catalogue of the flight, a `Settled` that redraws an open Load page through `PauseMenu.RefreshLoadPage`), the pause list's rows, `LoadFromPause` and `RequestEnter` (F9) refuse through `MissingForNow`; the HUD says why.
- `data/Strings/*.cfg` (seven languages): `#PERI_save_missing_parts_x`.
- `docs/plans/owner-test-list.md`: the two "Missing parts" items (2293, 2294) are removed: the owner has decided.
- `tests/Periapsis.Sim.Tests/SaveMissingPartsTests.cs` (new): the names of a save's missing parts, a whole save, an unreadable text, the cache (answers from the file and the catalogue, re-reads on a change, `TryKnown` before and after), Continue passing over an invalid game.
- `godot/Scripts/Harness/Boot/LoadListCheck.cs` (`loadlist`): adds a valid game, an invalid game and the largest save made (1200 parts in four vessels, 230 KB, all missing); checks the marks, the greying, what Continue picks, the save row's mark and disabled state, and the list's own cost on the main thread; writes `loadlist.png` and `loadlist-save.png`.

## Measured

- Harness `loadlist`, `--resolution 1920x1080 --max-fps 30 --audio-driver Dummy`, fresh temp `-saves`, `-content-settings`, `-game-settings`, no mods, the reference install read-only: passed (`harness-loadlist.json`). Continue picks "Valid game". The screenshots show the warning icon on the game rows and the save row, the greyed names, and the save row's text indented past the icon (`loadlist.png`, `loadlist-save.png`; the save row's time line reads "0 vessel(s)" because the harness writes that save's sidecar without a vessel count).
- The largest save made: 230,416 bytes, 1200 parts in 4 vessels. The check on a worker: 120 ms (parse 121 ms; `FlightSave.FindVessels` maps every vessel, so the parse is the cost). The list's call on the main thread: 0.5 ms (a stat and a queued worker). The check is off the main thread, so the Load page never waits for it.
- Targeted sim tests (`SaveMissingPartsTests`, `GameFolderTests`): 22 passed.
- Godot head build: 0 errors, 0 warnings.

## Open

- A save with a part the install does not hold is **not** checked on the Load page's first frame: the list shows it enabled for the short time the worker takes (about 0.1 s for a save this size), then marks it. A press in that window is refused by `MissingForNow` and says why.
- `FlightSave.FindVessels` parses every vessel's full mapping (120 ms for 1200 parts). A walk that reads only the PART names would be far cheaper; not done, since the check is off the main thread.
- Whether the original refuses a save and what it shows is not known (the owner's decision makes it irrelevant for the lists; the 2293 item was removed from the owner test list).
- The orbital spawns, the revert and the contract craft are as plans 2294 and 2296 left them.
